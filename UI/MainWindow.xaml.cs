using System.Globalization;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using PBAnimStudio.Core;
using PBAnimStudio.Rendering;
using Path = System.IO.Path;

namespace PBAnimStudio.UI;

public partial class MainWindow : Window
{
    private const string DefaultFinalDir = @"D:\PointBlank Lotus\_work\audit_pbinspect\File final";
    private const string DefaultGameDir = @"D:\PointBlank Lotus";

    private sealed class ClipListItem
    {
        public int Index { get; init; }
        public string TitleLine { get; init; } = string.Empty;
        public string MetaLine { get; init; } = string.Empty;
        public bool IsApf3 { get; init; }
        public Apf3ClipSummary? Apf3Ref { get; init; }
    }

    private sealed class ValidationItemVm
    {
        public string Header { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public int ClipIndex { get; init; }
        public Brush Brush { get; init; } = Brushes.LightGray;
    }

    private sealed class BoneItemVm
    {
        public string FileName { get; init; } = string.Empty;
        public string Detail { get; init; } = string.Empty;
    }

    private sealed class SliderBinding
    {
        public string Label { get; init; } = string.Empty;
        public Slider Slider { get; init; } = null!;
        public TextBlock ValueText { get; init; } = null!;
        public bool IsHinge { get; init; }
    }

    private readonly InspectViewport3D _viewport;
    private readonly DispatcherTimer _timer;
    private readonly List<SliderBinding> _sliders = new();

    private PbAnimFile? _animFile;
    private PbAnimClip? _selectedClip;
    private int _selectedClipIndex = -1;
    private int _currentFrame;
    private float _playbackCursor;
    private bool _isPlaying;
    private float _speed = 1.0f;
    private bool _suppressUiEvents;
    private bool _dirty;

    // Undo / Redo per selected clip
    private readonly Stack<PbAnimClip> _undoStack = new();
    private readonly Stack<PbAnimClip> _redoStack = new();
    private PbAnimFrame? _copiedPose;

    // Curve dragging mode: 0=none, 1=scrub, 2=loopStart, 3=loopEnd
    private int _curveDragMode;

    // Cached PB client assets
    private List<Apf3ClipSummary> _apf3Clips = new();
    private bool _apf3Loaded;
    private string _activeIniPath = Path.Combine(DefaultFinalDir, "PBInspect.ini");
    private string _activeLogPath = Path.Combine(DefaultFinalDir, "PBInspect.log");

    public MainWindow()
    {
        InitializeComponent();

        _viewport = new InspectViewport3D(MainViewport);
        _viewport.AttachInputHandlers(ViewportHost);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += PlaybackTimer_Tick;

        BuildCategoryDropdowns();
        BuildInteractiveSliders();
        LoadDefaultAssets();
    }

    private void BuildCategoryDropdowns()
    {
        _suppressUiEvents = true;
        CmbCategoryFilter.Items.Clear();
        CmbCategoryFilter.Items.Add(new ComboBoxItem { Content = $"Semua Kategori ({PbInspectCategories.Count})", Tag = -1, IsSelected = true });
        CmbClipCategory.Items.Clear();
        foreach (var p in PbInspectCategories.Profiles)
        {
            CmbCategoryFilter.Items.Add(new ComboBoxItem { Content = $"{p.Index}: {p.Name}", Tag = (int)p.Index });
            CmbClipCategory.Items.Add(new ComboBoxItem { Content = p.Name, Tag = (int)p.Index });
        }
        _suppressUiEvents = false;
    }

    private void BuildInteractiveSliders()
    {
        PanelSliders.Children.Clear();
        _sliders.Clear();

        string[] fingerNames = { "R-Thm", "R-Idx", "R-Mid", "R-Rng", "R-Lit", "L-Thm", "L-Idx", "L-Mid", "L-Rng", "L-Lit" };
        for (int i = 0; i < fingerNames.Length; i++)
        {
            int idx = i;
            AddSliderRow(fingerNames[i], -25, 85, 1, isHinge: false,
                val =>
                {
                    if (_suppressUiEvents || _selectedClip == null) return;
                    var fr = GetActiveFrame();
                    if (fr == null) return;
                    sbyte v = (sbyte)Math.Clamp(MathF.Round((float)val), -25, 85);
                    if (idx < 5) fr.RightFingers[idx] = v;
                    else fr.LeftFingers[idx - 5] = v;
                    _sliders[idx].ValueText.Text = $"{v}°";
                    MarkDirty();
                    RenderCurrentFrame();
                });
        }

        string[] hingeNames = { "Blade", "Rear", "Latch" };
        for (int h = 0; h < hingeNames.Length; h++)
        {
            int hIdx = h;
            AddSliderRow(hingeNames[h], -50, 210, 0.1, isHinge: true,
                val =>
                {
                    if (_suppressUiEvents || _selectedClip == null) return;
                    var fr = GetActiveFrame();
                    if (fr == null) return;
                    float deg = (float)val;
                    if (hIdx == 0) fr.BladeDeg = deg;
                    else if (hIdx == 1) fr.RearDeg = deg;
                    else fr.LatchDeg = deg;
                    _sliders[10 + hIdx].ValueText.Text = $"{deg:0.0}°";
                    MarkDirty();
                    RenderCurrentFrame();
                });
        }
    }

    private void AddSliderRow(string label, double min, double max, double step, bool isHinge, Action<double> onChanged)
    {
        var grid = new Grid { Margin = new Thickness(0, 1, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });

        var lbl = new TextBlock
        {
            Text = label,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10.5,
            Foreground = (Brush)FindResource("TextSecondary"),
            VerticalAlignment = VerticalAlignment.Center
        };

        var slider = new Slider
        {
            Style = (Style)FindResource("CompactSlider"),
            Minimum = min,
            Maximum = max,
            SmallChange = step,
            LargeChange = isHinge ? 5.0 : 5.0,
            TickFrequency = step,
            IsSnapToTickEnabled = !isHinge,
            VerticalAlignment = VerticalAlignment.Center
        };

        var valTxt = new TextBlock
        {
            Text = isHinge ? "0.0°" : "0°",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10.5,
            Foreground = (Brush)FindResource("TextPrimary"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };

        slider.PreviewMouseLeftButtonDown += (_, _) => PushUndoSnapshot();
        slider.ValueChanged += (_, e) => onChanged(e.NewValue);

        Grid.SetColumn(lbl, 0);
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(valTxt, 2);
        grid.Children.Add(lbl);
        grid.Children.Add(slider);
        grid.Children.Add(valTxt);

        PanelSliders.Children.Add(grid);
        _sliders.Add(new SliderBinding { Label = label, Slider = slider, ValueText = valTxt, IsHinge = isHinge });
    }

    private void LoadDefaultAssets()
    {
        string defaultAnim = Path.Combine(DefaultFinalDir, "cs2_inspect.pbanim");
        if (File.Exists(defaultAnim))
        {
            LoadPbAnimFile(defaultAnim);
        }
        else
        {
            ShowViewportNotice("Tidak menemukan cs2_inspect.pbanim default. Klik 'Buka .pbanim...' untuk memilih file.");
        }

        string malePack = Path.Combine(DefaultGameDir, @"Pack\Chara_SWAT_Male.i3Pack");
        if (File.Exists(malePack))
        {
            try
            {
                var bones = PbClientAssetLoader.LoadSkeletonFromCharaPack(malePack, 56);
                _viewport.SetPb56Skeleton(bones);
            }
            catch
            {
                // Skeleton overlay is optional; keep startup clean if pack is unavailable.
            }
        }

        LoadIniFromDisk();
        RefreshLogViewer();
    }

    private void LoadPbAnimFile(string path)
    {
        try
        {
            ViewportNotice.Visibility = Visibility.Collapsed;
            _animFile = PbAnimFile.Load(path);
            _dirty = false;
            _undoStack.Clear();
            _redoStack.Clear();
            UpdateUndoButtons();

            string dir = Path.GetDirectoryName(path) ?? DefaultFinalDir;
            _activeIniPath = Path.Combine(dir, "PBInspect.ini");
            _activeLogPath = Path.Combine(dir, "PBInspect.log");

            UpdateHeaderStatus();
            RefreshClipList();

            // Select #61 AUG Precision LookAt if present so initial preview mirrors the reference
            int initialIdx = _animFile.Clips.FindIndex(c => c.Name.Contains("AUG Precision", StringComparison.OrdinalIgnoreCase));
            if (initialIdx < 0 && _animFile.Clips.Count > 0) initialIdx = 0;

            if (initialIdx >= 0)
            {
                SelectClipByIndex(initialIdx);
                if (_selectedClip != null && _selectedClip.FrameCount > 50 && _selectedClip.Name.Contains("AUG Precision", StringComparison.OrdinalIgnoreCase))
                {
                    SetCurrentFrame(50);
                }
            }
        }
        catch (Exception ex)
        {
            _animFile = null;
            _selectedClip = null;
            _selectedClipIndex = -1;
            ShowViewportNotice($"Gagal membaca .pbanim: {ex.Message}");
            RefreshClipList();
        }
    }

    private void ShowViewportNotice(string message)
    {
        TxtViewportNotice.Text = message;
        ViewportNotice.Visibility = Visibility.Visible;
    }

    private void UpdateHeaderStatus()
    {
        if (_animFile == null)
        {
            TxtHeaderPath.Text = "Belum ada file .pbanim dimuat";
            return;
        }
        string mark = _dirty ? " *" : string.Empty;
        TxtHeaderPath.Text = $"{_animFile.SourcePath}{mark}  ({_animFile.Clips.Count} klip, {_animFile.TotalFrames:N0} frame)";
    }

    private void MarkDirty()
    {
        if (!_dirty)
        {
            _dirty = true;
            UpdateHeaderStatus();
        }
    }

    private bool IsApf3Source() => CmbSource.SelectedIndex == 1;

    private void RefreshClipList()
    {
        _suppressUiEvents = true;
        LstClips.Items.Clear();
        string query = TxtSearch.Text?.Trim() ?? string.Empty;
        TxtSearchPlaceholder.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        int catFilter = -1;
        if (CmbCategoryFilter.SelectedItem is ComboBoxItem cbi && cbi.Tag is int tg)
            catFilter = tg;

        if (IsApf3Source())
        {
            if (!_apf3Loaded)
            {
                _apf3Clips = PbClientAssetLoader.ListApf3Clips(Path.Combine(DefaultGameDir, @"Chara\SWAT_Male"), string.Empty, 40);
                _apf3Loaded = true;
            }
            var filtered = _apf3Clips
                .Where(c => query.Length == 0 || c.ClipName.Contains(query, StringComparison.OrdinalIgnoreCase) || c.PackName.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();
            TxtClipLibraryTitle.Text = $"PB 1PV APF3 ({filtered.Count})";
            for (int i = 0; i < filtered.Count; i++)
            {
                var c = filtered[i];
                LstClips.Items.Add(new ClipListItem
                {
                    Index = i,
                    TitleLine = c.ClipName,
                    MetaLine = c.PackName,
                    IsApf3 = true,
                    Apf3Ref = c
                });
            }
            TxtEmptyClips.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _suppressUiEvents = false;
            return;
        }

        if (_animFile == null)
        {
            TxtClipLibraryTitle.Text = "Clip Library (0)";
            TxtEmptyClips.Text = "Belum ada file .pbanim dimuat.";
            TxtEmptyClips.Visibility = Visibility.Visible;
            _suppressUiEvents = false;
            return;
        }

        int shown = 0;
        for (int i = 0; i < _animFile.Clips.Count; i++)
        {
            var clip = _animFile.Clips[i];
            if (catFilter >= 0 && clip.Category != catFilter) continue;
            if (query.Length > 0 && !clip.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !PbInspectCategories.GetName(clip.Category).Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;

            var flags = new List<string> { PbInspectCategories.GetName(clip.Category) };
            if (clip.TwoHanded) flags.Add("2H");
            if (clip.IsRare) flags.Add("RARE");
            if (clip.DualSync) flags.Add("DUAL");
            if (clip.ButterflyHinge) flags.Add("BF");

            LstClips.Items.Add(new ClipListItem
            {
                Index = i,
                TitleLine = $"#{i} {clip.Name}",
                MetaLine = $"{string.Join(" | ", flags)} | {clip.Duration:0.00}s ({clip.FrameCount} fr)",
                IsApf3 = false
            });
            shown++;
        }

        TxtClipLibraryTitle.Text = $"Clip Library ({_animFile.Clips.Count})";
        TxtEmptyClips.Text = "Tidak ada klip yang cocok dengan filter.";
        TxtEmptyClips.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Re-select current clip if visible
        foreach (ClipListItem item in LstClips.Items)
        {
            if (item.Index == _selectedClipIndex)
            {
                LstClips.SelectedItem = item;
                break;
            }
        }
        _suppressUiEvents = false;
    }

    private void SelectClipByIndex(int clipIndex)
    {
        if (_animFile == null || clipIndex < 0 || clipIndex >= _animFile.Clips.Count)
            return;

        _selectedClipIndex = clipIndex;
        _selectedClip = _animFile.Clips[clipIndex];
        _undoStack.Clear();
        _redoStack.Clear();
        UpdateUndoButtons();

        _suppressUiEvents = true;
        TxtClipName.Text = _selectedClip.Name;
        CmbClipCategory.SelectedIndex = Math.Clamp((int)_selectedClip.Category, 0, PbInspectCategories.Count - 1);
        TxtDuration.Text = _selectedClip.Duration.ToString("0.000", CultureInfo.CurrentCulture);
        TxtLoopStart.Text = _selectedClip.LoopStart.ToString("0.000", CultureInfo.CurrentCulture);
        TxtLoopEnd.Text = _selectedClip.LoopEnd.ToString("0.000", CultureInfo.CurrentCulture);
        ChkFlagRare.IsChecked = _selectedClip.IsRare;
        ChkFlag2H.IsChecked = _selectedClip.TwoHanded;
        ChkFlagDual.IsChecked = _selectedClip.DualSync;
        ChkFlagButterfly.IsChecked = _selectedClip.ButterflyHinge;

        SldTimeline.Minimum = 0;
        SldTimeline.Maximum = Math.Max(0, _selectedClip.FrameCount - 1);
        _currentFrame = 0;
        _playbackCursor = 0f;
        SldTimeline.Value = 0;

        foreach (ClipListItem item in LstClips.Items)
        {
            if (!item.IsApf3 && item.Index == clipIndex)
            {
                LstClips.SelectedItem = item;
                LstClips.ScrollIntoView(item);
                break;
            }
        }
        _suppressUiEvents = false;

        RenderCurrentFrame();
        DrawCurves();
    }

    private PbAnimFrame? GetActiveFrame()
    {
        if (_selectedClip == null || _selectedClip.Frames.Count == 0) return null;
        return _selectedClip.Frames[Math.Clamp(_currentFrame, 0, _selectedClip.Frames.Count - 1)];
    }

    private void SetCurrentFrame(int frameIndex)
    {
        if (_selectedClip == null || _selectedClip.Frames.Count == 0) return;
        _currentFrame = Math.Clamp(frameIndex, 0, _selectedClip.Frames.Count - 1);
        _playbackCursor = _currentFrame;

        _suppressUiEvents = true;
        SldTimeline.Value = _currentFrame;
        _suppressUiEvents = false;

        RenderCurrentFrame();
    }

    private void RenderCurrentFrame()
    {
        if (_selectedClip == null || _selectedClip.Frames.Count == 0) return;

        int maxIdx = Math.Max(1, _selectedClip.Frames.Count - 1);
        float normTime = _currentFrame / (float)maxIdx;
        var fr = _selectedClip.Frames[_currentFrame];

        _viewport.ShowSkeletonRig = ChkSkeletonRig.IsChecked == true;
        _viewport.ShowSupportArm = ChkSupportArm.IsChecked == true;
        _viewport.ShowPb56Bones = ChkPb56Bones.IsChecked == true;
        _viewport.MagCheckPreview = ChkMagCheck.IsChecked == true;

        var pose = PbInspectRetarget.Evaluate(
            _selectedClip,
            fr,
            normTime,
            enableRetarget: ChkRetarget.IsChecked == true,
            enableSpin: ChkWeaponSpin.IsChecked == true,
            lowerSupportArm: ChkLowerSupportArm.IsChecked == true);

        _viewport.UpdateFrame(_selectedClip, pose, normTime);

        string catName = PbInspectCategories.GetName(_selectedClip.Category);
        TxtHudTitle.Text = $"{_selectedClip.Name}  [{catName}]";
        TxtHudLine1.Text = $"R-Euler: P={pose.RightEulerDeg.X:0.0}° Y={pose.RightEulerDeg.Y:0.0}° R={pose.RightEulerDeg.Z:0.0}°  |  Grip={pose.GripWeight:0.00}";
        TxtHudLine2.Text = $"Spin R={pose.RightSpinDeg:0.0}°  |  Spin L={pose.LeftSpinDeg:0.0}°";

        float sec = normTime * _selectedClip.Duration;
        int pct = (int)MathF.Round(normTime * 100f);
        TxtFrameReadout.Text = $"Frame {_currentFrame} / {maxIdx}  |  {sec:0.000}s ({pct}%)";

        TxtTelemetry.Text =
            $"R Pos  : ({pose.RightPos.X:0.000}, {pose.RightPos.Y:0.000}, {pose.RightPos.Z:0.000})\n" +
            $"R EUL  : ({pose.RightEulerDeg.X:0.0}°, {pose.RightEulerDeg.Y:0.0}°, {pose.RightEulerDeg.Z:0.0}°)\n" +
            $"L Pos  : ({pose.LeftPos.X:0.000}, {pose.LeftPos.Y:0.000}, {pose.LeftPos.Z:0.000})\n" +
            $"L EUL  : ({pose.LeftEulerDeg.X:0.0}°, {pose.LeftEulerDeg.Y:0.0}°, {pose.LeftEulerDeg.Z:0.0}°)\n" +
            $"R Spin : {pose.RightSpinDeg:0.0}° | L Spin: {pose.LeftSpinDeg:0.0}°";

        _suppressUiEvents = true;
        for (int i = 0; i < 5; i++)
        {
            _sliders[i].Slider.Value = fr.RightFingers[i];
            _sliders[i].ValueText.Text = $"{fr.RightFingers[i]}°";
            _sliders[5 + i].Slider.Value = fr.LeftFingers[i];
            _sliders[5 + i].ValueText.Text = $"{fr.LeftFingers[i]}°";
        }
        _sliders[10].Slider.Value = fr.BladeDeg;
        _sliders[10].ValueText.Text = $"{fr.BladeDeg:0.0}°";
        _sliders[11].Slider.Value = fr.RearDeg;
        _sliders[11].ValueText.Text = $"{fr.RearDeg:0.0}°";
        _sliders[12].Slider.Value = fr.LatchDeg;
        _sliders[12].ValueText.Text = $"{fr.LatchDeg:0.0}°";
        _suppressUiEvents = false;

        DrawPlayheadOnly();
    }

    private void DrawCurves()
    {
        CurveCanvas.Children.Clear();
        if (_selectedClip == null || _selectedClip.Frames.Count < 2) return;

        double w = CurveCanvas.ActualWidth;
        double h = CurveCanvas.ActualHeight;
        if (w < 10 || h < 10) return;

        // Horizontal center zero guideline
        CurveCanvas.Children.Add(new Line
        {
            X1 = 0, Y1 = h * 0.5, X2 = w, Y2 = h * 0.5,
            Stroke = new SolidColorBrush(Color.FromArgb(0x40, 0x64, 0x74, 0x8B)),
            StrokeThickness = 1
        });

        // Translucent loop window highlight band (matching reference screenshot)
        double lsX = Math.Clamp(_selectedClip.LoopStart, 0f, 1f) * w;
        double leX = Math.Clamp(_selectedClip.LoopEnd, 0f, 1f) * w;
        if (leX > lsX)
        {
            var band = new Rectangle
            {
                Width = leX - lsX,
                Height = h,
                Fill = new SolidColorBrush(Color.FromArgb(0x24, 0x38, 0xBD, 0xF8)),
                Stroke = new SolidColorBrush(Color.FromArgb(0x66, 0x38, 0xBD, 0xF8)),
                StrokeThickness = 1
            };
            Canvas.SetLeft(band, lsX);
            Canvas.SetTop(band, 0);
            CurveCanvas.Children.Add(band);
        }

        int n = _selectedClip.Frames.Count;
        var pLine = new Polyline { Stroke = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71)), StrokeThickness = 1.4 };
        var yLine = new Polyline { Stroke = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99)), StrokeThickness = 1.4 };
        var rLine = new Polyline { Stroke = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)), StrokeThickness = 1.4 };
        var sLine = new Polyline { Stroke = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)), StrokeThickness = 1.2 };
        var gLine = new Polyline { Stroke = new SolidColorBrush(Color.FromRgb(0xC0, 0x84, 0xFC)), StrokeThickness = 1.2 };

        for (int i = 0; i < n; i++)
        {
            double x = i / (double)(n - 1) * w;
            var fr = _selectedClip.Frames[i];
            var eul = PbInspectRetarget.QuaternionToEulerDeg(fr.RightQuat);
            double spinDeg = PbInspectRetarget.QuaternionAngleDeg(fr.SpinRightQuat);

            pLine.Points.Add(new Point(x, h * 0.5 - Math.Clamp(eul.X / 90.0, -1, 1) * (h * 0.42)));
            yLine.Points.Add(new Point(x, h * 0.5 - Math.Clamp(eul.Y / 90.0, -1, 1) * (h * 0.42)));
            rLine.Points.Add(new Point(x, h * 0.5 - Math.Clamp(eul.Z / 90.0, -1, 1) * (h * 0.42)));
            sLine.Points.Add(new Point(x, h - 6 - Math.Clamp(spinDeg / 180.0, 0, 1) * (h - 12)));
            gLine.Points.Add(new Point(x, h - 6 - Math.Clamp(fr.GripWeight, 0f, 1f) * (h - 12)));
        }

        CurveCanvas.Children.Add(pLine);
        CurveCanvas.Children.Add(yLine);
        CurveCanvas.Children.Add(rLine);
        CurveCanvas.Children.Add(sLine);
        CurveCanvas.Children.Add(gLine);

        var playhead = new Line
        {
            Name = "PlayheadLine",
            X1 = 0, Y1 = 0, X2 = 0, Y2 = h,
            Stroke = Brushes.White,
            StrokeThickness = 1.5
        };
        CurveCanvas.Children.Add(playhead);
        DrawPlayheadOnly();
    }

    private void DrawPlayheadOnly()
    {
        if (_selectedClip == null || _selectedClip.Frames.Count < 2) return;
        double w = CurveCanvas.ActualWidth;
        if (w < 10) return;

        double x = _currentFrame / (double)(_selectedClip.Frames.Count - 1) * w;
        foreach (var child in CurveCanvas.Children)
        {
            if (child is Line line && line.Name == "PlayheadLine")
            {
                line.X1 = x;
                line.X2 = x;
                line.Y2 = CurveCanvas.ActualHeight;
                break;
            }
        }
    }

    private void PushUndoSnapshot()
    {
        if (_selectedClip == null) return;
        _undoStack.Push(_selectedClip.Clone());
        if (_undoStack.Count > 30)
        {
            var keep = _undoStack.Take(30).Reverse().ToList();
            _undoStack.Clear();
            foreach (var c in keep) _undoStack.Push(c);
        }
        _redoStack.Clear();
        UpdateUndoButtons();
    }

    private void UpdateUndoButtons()
    {
        BtnUndoTransform.IsEnabled = _undoStack.Count > 0;
        BtnRedo.IsEnabled = _redoStack.Count > 0;
    }

    private void PlaybackTimer_Tick(object? sender, EventArgs e)
    {
        if (!_isPlaying || _selectedClip == null || _selectedClip.Frames.Count < 2) return;

        float fps = Math.Max(1f, (_selectedClip.FrameCount - 1) / Math.Max(0.1f, _selectedClip.Duration));
        float step = 0.033f * fps * _speed;
        _playbackCursor += step;

        int maxIdx = _selectedClip.FrameCount - 1;
        if (ChkLoopWindow.IsChecked == true && _selectedClip.LoopEnd > _selectedClip.LoopStart)
        {
            float startF = _selectedClip.LoopStart * maxIdx;
            float endF = _selectedClip.LoopEnd * maxIdx;
            if (_playbackCursor < startF || _playbackCursor > endF)
                _playbackCursor = startF;
        }
        else if (_playbackCursor > maxIdx)
        {
            _playbackCursor = 0f;
        }

        _currentFrame = Math.Clamp((int)MathF.Round(_playbackCursor), 0, maxIdx);
        _suppressUiEvents = true;
        SldTimeline.Value = _currentFrame;
        _suppressUiEvents = false;
        RenderCurrentFrame();
    }

    private void TogglePlayback()
    {
        _isPlaying = !_isPlaying;
        BtnPlayPause.Content = _isPlaying ? "Pause" : "Play";
        if (_isPlaying) _timer.Start();
        else _timer.Stop();
    }

    private void BtnPlayPause_Click(object sender, RoutedEventArgs e) => TogglePlayback();

    private void BtnStepPrev_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlaying) TogglePlayback();
        SetCurrentFrame(_currentFrame - 1);
    }

    private void BtnStepNext_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlaying) TogglePlayback();
        SetCurrentFrame(_currentFrame + 1);
    }

    private void ChkLoopWindow_Changed(object sender, RoutedEventArgs e)
    {
        if (_selectedClip != null && ChkLoopWindow.IsChecked == true)
        {
            int startF = (int)MathF.Round(_selectedClip.LoopStart * Math.Max(1, _selectedClip.FrameCount - 1));
            if (_currentFrame < startF) SetCurrentFrame(startF);
        }
    }

    private void CmbSpeed_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbSpeed.SelectedItem is ComboBoxItem cbi &&
            float.TryParse(cbi.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float sp))
        {
            _speed = sp;
        }
    }

    private void SldTimeline_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _selectedClip == null) return;
        SetCurrentFrame((int)Math.Round(e.NewValue));
    }

    private void CurveCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => DrawCurves();

    private void CurveCanvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_selectedClip == null || _selectedClip.Frames.Count < 2) return;
        double w = CurveCanvas.ActualWidth;
        if (w < 10) return;

        double x = e.GetPosition(CurveCanvas).X;
        double lsX = _selectedClip.LoopStart * w;
        double leX = _selectedClip.LoopEnd * w;

        if (Math.Abs(x - lsX) <= 8)
        {
            _curveDragMode = 2;
            PushUndoSnapshot();
        }
        else if (Math.Abs(x - leX) <= 8)
        {
            _curveDragMode = 3;
            PushUndoSnapshot();
        }
        else
        {
            _curveDragMode = 1;
            ScrubCurveAt(x, w);
        }
        CurveCanvas.CaptureMouse();
    }

    private void CurveCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_curveDragMode == 0 || _selectedClip == null || _selectedClip.Frames.Count < 2) return;
        double w = CurveCanvas.ActualWidth;
        if (w < 10) return;
        double x = Math.Clamp(e.GetPosition(CurveCanvas).X, 0, w);
        float norm = (float)(x / w);

        if (_curveDragMode == 1)
        {
            ScrubCurveAt(x, w);
        }
        else if (_curveDragMode == 2)
        {
            _selectedClip.LoopStart = Math.Clamp(norm, 0f, _selectedClip.LoopEnd - 0.02f);
            TxtLoopStart.Text = _selectedClip.LoopStart.ToString("0.000", CultureInfo.CurrentCulture);
            MarkDirty();
            DrawCurves();
        }
        else if (_curveDragMode == 3)
        {
            _selectedClip.LoopEnd = Math.Clamp(norm, _selectedClip.LoopStart + 0.02f, 1f);
            TxtLoopEnd.Text = _selectedClip.LoopEnd.ToString("0.000", CultureInfo.CurrentCulture);
            MarkDirty();
            DrawCurves();
        }
    }

    private void CurveCanvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_curveDragMode != 0)
        {
            _curveDragMode = 0;
            CurveCanvas.ReleaseMouseCapture();
        }
    }

    private void ScrubCurveAt(double x, double w)
    {
        if (_selectedClip == null) return;
        int idx = (int)Math.Round(Math.Clamp(x / w, 0, 1) * (_selectedClip.Frames.Count - 1));
        SetCurrentFrame(idx);
    }

    private void BtnCam1pv_Click(object sender, RoutedEventArgs e)
    {
        _viewport.IsOrbitMode = false;
        BtnCam1pv.Style = (Style)FindResource("PrimaryButton");
        BtnCamOrbit.Style = (Style)FindResource("StudioButton");
    }

    private void BtnCamOrbit_Click(object sender, RoutedEventArgs e)
    {
        _viewport.IsOrbitMode = true;
        BtnCamOrbit.Style = (Style)FindResource("PrimaryButton");
        BtnCam1pv.Style = (Style)FindResource("StudioButton");
    }

    private void BtnResetView_Click(object sender, RoutedEventArgs e) => _viewport.ResetView();

    private void ViewportToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_selectedClip == null) return;
        RenderCurrentFrame();
    }

    private void BtnOpenFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Pilih File .pbanim",
            Filter = "PBInspect Animation (*.pbanim)|*.pbanim|All Files (*.*)|*.*",
            InitialDirectory = Directory.Exists(DefaultFinalDir) ? DefaultFinalDir : DefaultGameDir
        };
        if (dlg.ShowDialog() == true)
        {
            LoadPbAnimFile(dlg.FileName);
        }
    }

    private void BtnReload_Click(object sender, RoutedEventArgs e)
    {
        if (_animFile == null || string.IsNullOrEmpty(_animFile.SourcePath)) return;
        LoadPbAnimFile(_animFile.SourcePath);
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        if (_animFile == null) return;
        try
        {
            string target = _animFile.SourcePath;
            if (string.IsNullOrEmpty(target))
            {
                var dlg = new SaveFileDialog
                {
                    Filter = "PBInspect Animation (*.pbanim)|*.pbanim",
                    FileName = "cs2_inspect.pbanim"
                };
                if (dlg.ShowDialog() != true) return;
                target = dlg.FileName;
                _animFile.SourcePath = target;
            }

            _animFile.Save(target, createBackup: true);

            if (ChkSyncFinal.IsChecked == true && Directory.Exists(DefaultFinalDir))
            {
                string finalCopy = Path.Combine(DefaultFinalDir, Path.GetFileName(target));
                if (!Path.GetFullPath(finalCopy).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                {
                    _animFile.Save(finalCopy, createBackup: true);
                }
            }

            _dirty = false;
            UpdateHeaderStatus();
            MessageBox.Show($"Berhasil disimpan ({_animFile.Clips.Count} klip, {_animFile.TotalFrames:N0} frame).\nBackup .bak dipertahankan otomatis.", "Simpan .pbanim", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Gagal menyimpan .pbanim:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CmbSource_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || LstClips == null) return;
        RefreshClipList();
    }

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        RefreshClipList();
    }

    private void CmbCategoryFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        RefreshClipList();
    }

    private void LstClips_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || LstClips.SelectedItem is not ClipListItem item) return;
        if (item.IsApf3 && item.Apf3Ref != null)
        {
            TxtHudTitle.Text = $"{item.Apf3Ref.ClipName} [APF3]";
            TxtHudLine1.Text = $"Pack: {item.Apf3Ref.PackName}.i3AnimPack";
            TxtHudLine2.Text = "Mode browser referensi 1PV PB asli (pilih sumber CS2 .pbanim untuk edit)";
            return;
        }
        SelectClipByIndex(item.Index);
    }

    private void BtnDuplicate_Click(object sender, RoutedEventArgs e)
    {
        if (_animFile == null || _selectedClip == null) return;
        var clone = _selectedClip.Clone(_selectedClip.Name + " (Copy)");
        if (clone.Name.Length >= 63) clone.Name = clone.Name[..62];
        _animFile.Clips.Add(clone);
        MarkDirty();
        RefreshClipList();
        SelectClipByIndex(_animFile.Clips.Count - 1);
    }

    private void BtnImportJson_Click(object sender, RoutedEventArgs e)
    {
        if (_animFile == null) return;
        var dlg = new OpenFileDialog
        {
            Title = "Import Klip JSON",
            Filter = "JSON Clip (*.json)|*.json|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var clip = PbAnimFile.ImportClipJson(File.ReadAllText(dlg.FileName));
            _animFile.Clips.Add(clip);
            MarkDirty();
            RefreshClipList();
            SelectClipByIndex(_animFile.Clips.Count - 1);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Import JSON gagal:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnExportJson_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedClip == null) return;
        var dlg = new SaveFileDialog
        {
            Title = "Export Klip JSON",
            Filter = "JSON Clip (*.json)|*.json",
            FileName = SanitizeFileName(_selectedClip.Name) + ".json"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            File.WriteAllText(dlg.FileName, PbAnimFile.ExportClipJson(_selectedClip));
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Export JSON gagal:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_animFile == null || _selectedClip == null || _animFile.Clips.Count <= 1) return;
        var res = MessageBox.Show($"Hapus klip #{_selectedClipIndex} '{_selectedClip.Name}'?", "Konfirmasi Hapus", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (res != MessageBoxResult.Yes) return;

        int removeIdx = _selectedClipIndex;
        _animFile.Clips.RemoveAt(removeIdx);
        MarkDirty();
        RefreshClipList();
        SelectClipByIndex(Math.Min(removeIdx, _animFile.Clips.Count - 1));
    }

    private void BtnApplyMeta_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedClip == null) return;
        PushUndoSnapshot();

        string newName = TxtClipName.Text.Trim();
        if (newName.Length > 0) _selectedClip.Name = newName.Length >= 63 ? newName[..62] : newName;
        if (CmbClipCategory.SelectedIndex >= 0) _selectedClip.Category = (byte)CmbClipCategory.SelectedIndex;
        if (TryParseFlexibleFloat(TxtDuration.Text, out float dur) && dur > 0.05f) _selectedClip.Duration = dur;
        if (TryParseFlexibleFloat(TxtLoopStart.Text, out float ls)) _selectedClip.LoopStart = Math.Clamp(ls, 0f, 0.98f);
        if (TryParseFlexibleFloat(TxtLoopEnd.Text, out float le)) _selectedClip.LoopEnd = Math.Clamp(le, _selectedClip.LoopStart + 0.01f, 1f);

        _selectedClip.IsRare = ChkFlagRare.IsChecked == true;
        _selectedClip.TwoHanded = ChkFlag2H.IsChecked == true;
        _selectedClip.DualSync = ChkFlagDual.IsChecked == true;
        _selectedClip.ButterflyHinge = ChkFlagButterfly.IsChecked == true;

        MarkDirty();
        RefreshClipList();
        RenderCurrentFrame();
        DrawCurves();
    }

    private void BtnApplyTransform_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedClip == null) return;
        TryParseFlexibleFloat(TxtRotScale.Text, out float rotScale, 1.0f);
        TryParseFlexibleFloat(TxtPosScale.Text, out float posScale, 1.0f);
        int.TryParse(TxtFingerDelta.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fingerDelta);

        PushUndoSnapshot();
        PbAnimFile.ApplyDspTransform(
            _selectedClip,
            Math.Clamp(rotScale, 0.1f, 3.0f),
            Math.Clamp(posScale, 0.1f, 3.0f),
            Math.Clamp(fingerDelta, -90, 90),
            ChkMirrorX.IsChecked == true,
            ChkSmoothEase.IsChecked == true);

        MarkDirty();
        RenderCurrentFrame();
        DrawCurves();
    }

    private void BtnUndoTransform_Click(object sender, RoutedEventArgs e)
    {
        if (_animFile == null || _selectedClipIndex < 0 || _undoStack.Count == 0) return;
        _redoStack.Push(_selectedClip!.Clone());
        var restored = _undoStack.Pop();
        _animFile.Clips[_selectedClipIndex] = restored;
        _selectedClip = restored;
        UpdateUndoButtons();
        MarkDirty();
        RenderCurrentFrame();
        DrawCurves();
    }

    private void BtnRedo_Click(object sender, RoutedEventArgs e)
    {
        if (_animFile == null || _selectedClipIndex < 0 || _redoStack.Count == 0) return;
        _undoStack.Push(_selectedClip!.Clone());
        var restored = _redoStack.Pop();
        _animFile.Clips[_selectedClipIndex] = restored;
        _selectedClip = restored;
        UpdateUndoButtons();
        MarkDirty();
        RenderCurrentFrame();
        DrawCurves();
    }

    private void BtnCopyPose_Click(object sender, RoutedEventArgs e)
    {
        var fr = GetActiveFrame();
        if (fr != null) _copiedPose = fr.Clone();
    }

    private void BtnPastePose_Click(object sender, RoutedEventArgs e)
    {
        if (_copiedPose == null || _selectedClip == null || _selectedClip.Frames.Count == 0) return;
        PushUndoSnapshot();
        _selectedClip.Frames[_currentFrame] = _copiedPose.Clone();
        MarkDirty();
        RenderCurrentFrame();
        DrawCurves();
    }

    private async void BtnBlenderPing_Click(object sender, RoutedEventArgs e)
    {
        TxtBlenderStatus.Text = "Menghubungkan...";
        BtnBlenderPing.IsEnabled = false;
        try
        {
            var (ok, resp) = await BlenderBridge.PingAsync();
            TxtBlenderStatus.Text = ok ? "Terhubung (:9876)" : "Offline";
            if (!ok)
            {
                MessageBox.Show($"Tidak terhubung ke Blender socket 127.0.0.1:9876:\n{resp}", "Blender Live", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            BtnBlenderPing.IsEnabled = true;
        }
    }

    private async void BtnBlenderSend_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedClip == null) return;
        TxtBlenderStatus.Text = "Mengirim...";
        BtnBlenderSend.IsEnabled = false;
        try
        {
            var (ok, msg) = await BlenderBridge.SendClipAsync(_selectedClip);
            TxtBlenderStatus.Text = ok ? "Terkirim" : "Gagal";
            if (!ok)
            {
                MessageBox.Show($"Gagal mengirim klip ke Blender:\n{msg}", "Blender Live", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            BtnBlenderSend.IsEnabled = true;
        }
    }

    private async void BtnBlenderPull_Click(object sender, RoutedEventArgs e)
    {
        if (_animFile == null || _selectedClip == null || _selectedClipIndex < 0) return;
        TxtBlenderStatus.Text = "Menarik...";
        BtnBlenderPull.IsEnabled = false;
        try
        {
            var (ok, pulled, msg) = await BlenderBridge.PullClipAsync(_selectedClip);
            if (!ok || pulled == null)
            {
                TxtBlenderStatus.Text = "Gagal";
                MessageBox.Show($"Gagal menarik klip dari Blender:\n{msg}", "Blender Live", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            PushUndoSnapshot();
            _animFile.Clips[_selectedClipIndex] = pulled;
            _selectedClip = pulled;
            SldTimeline.Maximum = Math.Max(0, pulled.FrameCount - 1);
            if (_currentFrame >= pulled.FrameCount) _currentFrame = pulled.FrameCount - 1;
            MarkDirty();
            RenderCurrentFrame();
            DrawCurves();
            TxtBlenderStatus.Text = $"{pulled.FrameCount} fr ditarik";
        }
        finally
        {
            BtnBlenderPull.IsEnabled = true;
        }
    }

    private void RightTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || !int.TryParse(btn.Tag?.ToString(), out int tab)) return;
        var active = (Style)FindResource("PrimaryButton");
        var idle = (Style)FindResource("StudioButton");

        Button[] tabs = { TabBtnInspector, TabBtnIni, TabBtnValidator, TabBtnBones };
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].Style = i == tab ? active : idle;
            if (i != tab) tabs[i].Background = Brushes.Transparent;
        }

        PanelInspector.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
        PanelIni.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;
        PanelValidator.Visibility = tab == 2 ? Visibility.Visible : Visibility.Collapsed;
        PanelBones.Visibility = tab == 3 ? Visibility.Visible : Visibility.Collapsed;

        if (tab == 1) RefreshLogViewer();
    }

    private void LoadIniFromDisk()
    {
        var cfg = PbInspectIniConfig.Load(_activeIniPath);
        TxtIniInspectKey.Text = cfg.InspectKey;
        TxtIniCycleKey.Text = cfg.CycleStyleKey;
        TxtIniMagKey.Text = cfg.MagazineCheckKey;
        TxtIniSpeed.Text = cfg.SpeedScale.ToString("0.00", CultureInfo.InvariantCulture);
        TxtIniIntensity.Text = cfg.IntensityScale.ToString("0.00", CultureInfo.InvariantCulture);
        ChkIniAllowMove.IsChecked = cfg.AllowWhileMoving;
        ChkIniUseCS2.IsChecked = cfg.UseCS2Clips;
        ChkIniSpin.IsChecked = cfg.EnableWeaponSpin;
        ChkIniLowerArm.IsChecked = cfg.LowerSupportArm;
        ChkIniInvP.IsChecked = cfg.InvertPitch;
        ChkIniInvY.IsChecked = cfg.InvertYaw;
        ChkIniInvR.IsChecked = cfg.InvertRoll;
        ChkIniDebugLog.IsChecked = cfg.DebugLog;
    }

    private void BtnLoadIni_Click(object sender, RoutedEventArgs e) => LoadIniFromDisk();

    private void BtnSaveIni_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            TryParseFlexibleFloat(TxtIniSpeed.Text, out float sp, 1.0f);
            TryParseFlexibleFloat(TxtIniIntensity.Text, out float it, 1.0f);
            var cfg = new PbInspectIniConfig
            {
                InspectKey = TxtIniInspectKey.Text.Trim(),
                CycleStyleKey = TxtIniCycleKey.Text.Trim(),
                MagazineCheckKey = TxtIniMagKey.Text.Trim(),
                SpeedScale = Math.Clamp(sp, 0.25f, 3.0f),
                IntensityScale = Math.Clamp(it, 0.20f, 2.0f),
                AllowWhileMoving = ChkIniAllowMove.IsChecked == true,
                UseCS2Clips = ChkIniUseCS2.IsChecked == true,
                EnableWeaponSpin = ChkIniSpin.IsChecked == true,
                LowerSupportArm = ChkIniLowerArm.IsChecked == true,
                InvertPitch = ChkIniInvP.IsChecked == true,
                InvertYaw = ChkIniInvY.IsChecked == true,
                InvertRoll = ChkIniInvR.IsChecked == true,
                DebugLog = ChkIniDebugLog.IsChecked == true
            };
            cfg.Save(_activeIniPath);
            MessageBox.Show($"Tersimpan ke {_activeIniPath}.\nTekan F10 di dalam game untuk reload.", "Simpan PBInspect.ini", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Gagal menyimpan INI:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnRefreshLog_Click(object sender, RoutedEventArgs e) => RefreshLogViewer();

    private void RefreshLogViewer()
    {
        if (!File.Exists(_activeLogPath))
        {
            TxtLogViewer.Text = $"Belum ada log di:\n{_activeLogPath}";
            return;
        }
        try
        {
            var lines = File.ReadAllLines(_activeLogPath);
            TxtLogViewer.Text = string.Join(Environment.NewLine, lines.TakeLast(120));
            TxtLogViewer.ScrollToEnd();
        }
        catch (Exception ex)
        {
            TxtLogViewer.Text = $"Gagal membaca log: {ex.Message}";
        }
    }

    private void BtnRunValidate_Click(object sender, RoutedEventArgs e)
    {
        LstValidation.Items.Clear();
        if (_animFile == null)
        {
            TxtValidatorSummary.Text = "Belum ada file .pbanim dimuat.";
            return;
        }
        var issues = _animFile.Validate();
        int err = issues.Count(i => i.Severity == "ERROR");
        int warn = issues.Count(i => i.Severity == "WARN");
        int info = issues.Count(i => i.Severity == "INFO");
        TxtValidatorSummary.Text = $"Hasil: {err} ERROR, {warn} WARN, {info} INFO dari {_animFile.Clips.Count} klip (double-click untuk buka klip).";

        foreach (var iss in issues)
        {
            Brush br = iss.Severity switch
            {
                "ERROR" => new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71)),
                "WARN" => new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)),
                _ => new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8))
            };
            LstValidation.Items.Add(new ValidationItemVm
            {
                ClipIndex = iss.ClipIndex,
                Header = $"[{iss.Severity}] #{iss.ClipIndex} {iss.ClipName}",
                Message = iss.Message,
                Brush = br
            });
        }
    }

    private void LstValidation_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LstValidation.SelectedItem is ValidationItemVm vm && !IsApf3Source())
        {
            SelectClipByIndex(vm.ClipIndex);
        }
    }

    private void BtnVerifySha_Click(object sender, RoutedEventArgs e)
    {
        if (_animFile == null || string.IsNullOrEmpty(_animFile.SourcePath) || !File.Exists(_animFile.SourcePath))
        {
            TxtValidatorSummary.Text = "Tidak ada file sumber di disk untuk diverifikasi.";
            return;
        }
        try
        {
            var (match, orig, rebuilt, bytes) = PbAnimFile.VerifyRoundTrip(_animFile.SourcePath);
            TxtValidatorSummary.Text = match
                ? $"PASS ({bytes:N0} B)\nSHA-256: {orig[..24]}..."
                : $"DIFF ({bytes:N0} B)\nOrig: {orig[..16]}...\nNew : {rebuilt[..16]}...";
        }
        catch (Exception ex)
        {
            TxtValidatorSummary.Text = $"Gagal verifikasi: {ex.Message}";
        }
    }

    private void BtnScanBones_Click(object sender, RoutedEventArgs e)
    {
        string packDir = Path.Combine(DefaultGameDir, "Pack");
        if (!Directory.Exists(packDir))
        {
            TxtBoneSummary.Text = $"Folder Pack tidak ditemukan: {packDir}";
            return;
        }
        var reports = PbClientAssetLoader.ScanWeaponPacks(packDir, TxtBoneSearch.Text, maxResults: 150);
        LstWeaponBones.Items.Clear();
        int magOk = reports.Count(r => !string.IsNullOrEmpty(r.MagazineBone));
        int bf = reports.Count(r => r.IsButterfly);
        TxtBoneSummary.Text = $"Ditemukan {reports.Count} pack ({magOk} punya Mag Bone, {bf} Butterfly Hinge).";

        foreach (var r in reports)
        {
            string tags = r.HasRawBma2
                ? $"{r.BoneCount} bones | {r.MagCheckStatus}" + (r.IsButterfly ? " | Butterfly" : string.Empty) + (r.IsBowOrCrossbow ? " | Bow/Arrow" : string.Empty)
                : "Tanpa blok BMA2 mentah (terenkripsi/embedded)";
            LstWeaponBones.Items.Add(new BoneItemVm { FileName = r.FileName, Detail = tags });
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;

        if (e.Key == Key.Space)
        {
            TogglePlayback();
            e.Handled = true;
        }
        else if (e.Key == Key.Left)
        {
            if (_isPlaying) TogglePlayback();
            SetCurrentFrame(_currentFrame - 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Right)
        {
            if (_isPlaying) TogglePlayback();
            SetCurrentFrame(_currentFrame + 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control)
        {
            BtnUndoTransform_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Y && Keyboard.Modifiers == ModifierKeys.Control)
        {
            BtnRedo_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            BtnSave_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private static bool TryParseFlexibleFloat(string? raw, out float result) =>
        TryParseFlexibleFloat(raw, out result, 0f);

    private static bool TryParseFlexibleFloat(string? raw, out float result, float fallback)
    {
        string s = (raw ?? string.Empty).Trim().Replace(',', '.');
        if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
        {
            result = v;
            return true;
        }
        result = fallback;
        return false;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
    }
}
