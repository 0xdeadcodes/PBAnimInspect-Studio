using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PBAnimStudio.Core;
using PBAnimStudio.UI;
using NumQuat = System.Numerics.Quaternion;

namespace PBAnimStudio.Rendering;

public partial class InspectStudioWindow : Window
{
    private const string GameDir = @"D:\PointBlank Lotus";
    private const string WorkDir = @"D:\PointBlank Lotus\_work";
    private const string RefDir = @"D:\PointBlank Lotus\_work\PB Inspect Loader Anim Weapon";

    private readonly Model3DGroup _sceneRoot = new();
    private readonly Model3DGroup _gunGroup = new();
    private readonly Model3DGroup _magGroup = new();
    private readonly Model3DGroup _dragonGroup = new();
    private readonly Model3DGroup _dualGunGroup = new();

    private readonly AxisAngleRotation3D _spinRot = new(new Vector3D(0, 1, 0), 0);
    private readonly AxisAngleRotation3D _inspectPitchRot = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _magDropRot = new(new Vector3D(0, 0, 1), 0);
    private readonly TranslateTransform3D _magDropOffset = new();
    private readonly ScaleTransform3D _azureGlowScale = new(1, 1, 1);

    private readonly PerspectiveCamera _camera;
    private readonly DispatcherTimer _animTimer;
    private readonly WavAudioPlayer _audio = new();

    private AzureDragonAssetBundle? _bundle;
    private PbAnimFile? _pbanim;
    private int _clipCount = 65;

    private bool _soundEnabled = true;
    private float _speed = 1.0f;
    private int _speedIndex = 3;
    private static readonly float[] SpeedPresets = { 0.25f, 0.5f, 0.75f, 1.0f, 1.5f, 2.0f };

    private bool _inspecting;
    private bool _magChecking;
    private bool _dualSide;
    private bool _azureMode = true;
    private double _animPhase;

    private double _yaw = -1.35;
    private double _pitch = 0.14;
    private double _distance = 1.25;
    private Point3D _target = new(0, 0.03, 0);

    private Point _lastMouse;
    private bool _dragging;

    public InspectStudioWindow()
    {
        InitializeComponent();

        _camera = new PerspectiveCamera
        {
            FieldOfView = 40,
            NearPlaneDistance = 0.02,
            FarPlaneDistance = 50,
            UpDirection = new Vector3D(0, 1, 0)
        };
        AzureViewport.Camera = _camera;

        var gunTransform = new Transform3DGroup();
        gunTransform.Children.Add(new RotateTransform3D(_inspectPitchRot));
        gunTransform.Children.Add(new RotateTransform3D(_spinRot));
        _gunGroup.Transform = gunTransform;

        var magTransform = new Transform3DGroup();
        magTransform.Children.Add(new RotateTransform3D(_magDropRot));
        magTransform.Children.Add(_magDropOffset);
        _magGroup.Transform = magTransform;

        _dragonGroup.Transform = _azureGlowScale;

        _gunGroup.Children.Add(_magGroup);
        _gunGroup.Children.Add(_dragonGroup);
        _sceneRoot.Children.Add(_gunGroup);
        _sceneRoot.Children.Add(_dualGunGroup);

        SetupLights();
        AzureViewport.Children.Clear();
        AzureViewport.Children.Add(new ModelVisual3D { Content = _sceneRoot });

        AttachInput();
        LoadAssets();
        UpdateCamera();

        _animTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _animTimer.Tick += AnimTimer_Tick;
        _animTimer.Start();

        Closed += (_, _) =>
        {
            _animTimer.Stop();
            _audio.Dispose();
        };
    }

    private void LoadAssets()
    {
        try
        {
            string animPath = Path.Combine(RefDir, "cs2_inspect.pbanim");
            if (File.Exists(animPath))
            {
                _pbanim = PbAnimFile.Load(animPath);
                _clipCount = _pbanim.Clips.Count;
            }
            BtnCollection.Content = $"Koleksi  {_clipCount + 1}";
        }
        catch { }

        _bundle = AzureDragonPackLoader.Load(Path.Combine(GameDir, "Pack"), WorkDir);
        if (_bundle != null && _bundle.Parts.Count > 0)
        {
            BuildAzureMeshes(_bundle);
            ShowToast($"M4A1 Azure Dragon dimuat ({_bundle.Parts.Count} submesh LOD0, {_bundle.WavFiles.Count} WAV)");
        }
        else
        {
            BuildFallbackWeapon();
            ShowToast("Memakai model fallback (pack M4_AzureDragon tidak ditemukan)");
        }
    }

    private void BuildAzureMeshes(AzureDragonAssetBundle bundle)
    {
        _gunGroup.Children.Clear();
        _magGroup.Children.Clear();
        _dragonGroup.Children.Clear();
        _dualGunGroup.Children.Clear();

        _gunGroup.Children.Add(_magGroup);
        _gunGroup.Children.Add(_dragonGroup);

        var bodyMat = CreateMaterial(bundle.BodyDiffuse, Color.FromRgb(0x1E, 0x2B, 0x3C), emissive: false);
        var dragonMat = CreateMaterial(bundle.DragonDiffuse, Color.FromRgb(0x2E, 0x8B, 0x67), emissive: _azureMode);
        var azureGlowMat = new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(0x28, 0x22, 0xD3, 0xEE)));

        // Compute bounds across LOD0 body/dragon parts to normalize scale & center
        var allPts = bundle.Parts.Where(p => !p.IsMagazine).SelectMany(p => p.Positions).ToList();
        if (allPts.Count == 0) allPts = bundle.Parts.SelectMany(p => p.Positions).ToList();
        if (allPts.Count == 0) { BuildFallbackWeapon(); return; }

        Vector3 min = allPts[0], max = allPts[0];
        foreach (var v in allPts) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
        float span = Math.Max(0.001f, (max - min).Length());
        float scale = 1.15f / span;
        Vector3 center = (min + max) * 0.5f;

        foreach (var part in bundle.Parts)
        {
            var mesh = new MeshGeometry3D();
            foreach (var v in part.Positions)
            {
                // PB Z-Up -> WPF Y-Up
                var p = (v - center) * scale;
                mesh.Positions.Add(new Point3D(p.X, p.Z, -p.Y));
            }
            for (int i = 0; i + 2 < part.Triangles.Length; i += 3)
            {
                mesh.TriangleIndices.Add(part.Triangles[i]);
                mesh.TriangleIndices.Add(part.Triangles[i + 1]);
                mesh.TriangleIndices.Add(part.Triangles[i + 2]);
            }
            for (int i = 0; i < part.Uvs.Length; i++)
            {
                var uv = part.Uvs[i];
                mesh.TextureCoordinates.Add(new Point(uv.X, 1.0 - uv.Y));
            }

            Material mat = part.IsDragon ? dragonMat : bodyMat;
            var model = new GeometryModel3D(mesh, mat) { BackMaterial = mat };

            if (part.IsMagazine)
                _magGroup.Children.Add(model);
            else if (part.IsDragon)
            {
                _dragonGroup.Children.Add(model);
                if (_azureMode)
                    _dragonGroup.Children.Add(new GeometryModel3D(mesh, azureGlowMat));
            }
            else
                _gunGroup.Children.Add(model);
        }

        // Clone for N ("Dua sisi") mode
        foreach (var ch in _gunGroup.Children)
        {
            if (ch is GeometryModel3D gm)
                _dualGunGroup.Children.Add(new GeometryModel3D(gm.Geometry, gm.Material) { BackMaterial = gm.BackMaterial });
        }
        _dualGunGroup.Transform = new TranslateTransform3D(0, -0.22, -0.35);
        _dualGunGroup.Children.Add(new GeometryModel3D());
        _dualGunGroup.Children.Clear();
        var mirror = new Model3DGroup { Transform = new Transform3DGroup() };
        var tg = (Transform3DGroup)mirror.Transform;
        tg.Children.Add(new ScaleTransform3D(-0.85, 0.85, 0.85));
        tg.Children.Add(new TranslateTransform3D(-0.28, -0.18, -0.25));
        foreach (var ch in _gunGroup.Children)
        {
            if (ch is GeometryModel3D gm)
                mirror.Children.Add(new GeometryModel3D(gm.Geometry, gm.Material) { BackMaterial = gm.BackMaterial });
        }
        _dualGunGroup.Children.Add(mirror);
        SetDualVisible(false);
    }

    private void BuildFallbackWeapon()
    {
        var bodyMat = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x1E, 0x2B, 0x3C)));
        var accentMat = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0xEA, 0xB3, 0x08)));
        var dragonMat = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x2E, 0x8B, 0x67)));
        AddBox(_gunGroup, new Point3D(0, 0, 0), new Vector3D(0.08, 0.14, 0.92), bodyMat);
        AddBox(_gunGroup, new Point3D(0, 0.04, -0.52), new Vector3D(0.035, 0.035, 0.24), accentMat);
        AddBox(_magGroup, new Point3D(0, -0.18, -0.12), new Vector3D(0.06, 0.24, 0.11), bodyMat);
        AddBox(_dragonGroup, new Point3D(0, 0.06, -0.05), new Vector3D(0.14, 0.12, 0.65), dragonMat);
    }

    private static Material CreateMaterial(BitmapSource? tex, Color fallback, bool emissive)
    {
        var brush = tex != null ? (Brush)new ImageBrush(tex) : new SolidColorBrush(fallback);
        var diff = new DiffuseMaterial(brush);
        if (!emissive) return diff;
        var grp = new MaterialGroup();
        grp.Children.Add(diff);
        grp.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(0x38, 0x34, 0xD3, 0x99))));
        return grp;
    }

    private static void AddBox(Model3DGroup g, Point3D c, Vector3D s, Material m)
    {
        double hx = s.X * 0.5, hy = s.Y * 0.5, hz = s.Z * 0.5;
        var pts = new[]
        {
            new Point3D(c.X - hx, c.Y - hy, c.Z - hz), new Point3D(c.X + hx, c.Y - hy, c.Z - hz),
            new Point3D(c.X + hx, c.Y + hy, c.Z - hz), new Point3D(c.X - hx, c.Y + hy, c.Z - hz),
            new Point3D(c.X - hx, c.Y - hy, c.Z + hz), new Point3D(c.X + hx, c.Y - hy, c.Z + hz),
            new Point3D(c.X + hx, c.Y + hy, c.Z + hz), new Point3D(c.X - hx, c.Y + hy, c.Z + hz)
        };
        var mesh = new MeshGeometry3D();
        foreach (var p in pts) mesh.Positions.Add(p);
        int[] tris = { 0,2,1, 0,3,2, 4,5,6, 4,6,7, 0,1,5, 0,5,4, 2,3,7, 2,7,6, 0,4,7, 0,7,3, 1,2,6, 1,6,5 };
        foreach (int t in tris) mesh.TriangleIndices.Add(t);
        g.Children.Add(new GeometryModel3D(mesh, m) { BackMaterial = m });
    }

    private void SetupLights()
    {
        _sceneRoot.Children.Add(new AmbientLight(Color.FromRgb(0x70, 0x86, 0x9A)));
        _sceneRoot.Children.Add(new DirectionalLight(Color.FromRgb(0xE2, 0xF1, 0xFF), new Vector3D(-0.5, -0.8, -0.6)));
        _sceneRoot.Children.Add(new DirectionalLight(Color.FromRgb(0x38, 0xBD, 0xF8), new Vector3D(0.7, 0.4, 0.5)));
    }

    private void SetDualVisible(bool show)
    {
        foreach (var ch in _dualGunGroup.Children)
            if (ch is GeometryModel3D gm)
                gm.Transform = show ? Transform3D.Identity : new ScaleTransform3D(0, 0, 0);
    }

    private void AnimTimer_Tick(object? sender, EventArgs e)
    {
        double dt = 0.016 * _speed;
        _animPhase += dt;

        if (_inspecting)
        {
            double u = Math.Clamp(_animPhase / 3.2, 0.0, 1.0);
            double wave = Math.Sin(u * Math.PI);
            _spinRot.Angle = wave * 360.0;
            _inspectPitchRot.Angle = Math.Sin(u * Math.PI * 2.0) * 14.0;
            if (u >= 1.0) { _inspecting = false; _spinRot.Angle = 0; _inspectPitchRot.Angle = 0; }
        }

        if (_magChecking)
        {
            double u = Math.Clamp(_animPhase / 2.2, 0.0, 1.0);
            double pull = Math.Pow(Math.Sin(u * Math.PI), 1.2);
            _magDropOffset.OffsetY = -0.26 * pull;
            _magDropOffset.OffsetX = -0.04 * pull;
            _magDropRot.Angle = -28.0 * pull;
            if (u >= 1.0) { _magChecking = false; _magDropOffset.OffsetX = _magDropOffset.OffsetY = 0; _magDropRot.Angle = 0; }
        }

        if (_azureMode)
        {
            double pulse = 1.0 + Math.Sin(_animPhase * 3.0) * 0.018;
            _azureGlowScale.ScaleX = _azureGlowScale.ScaleY = _azureGlowScale.ScaleZ = pulse;
        }
        else
        {
            _azureGlowScale.ScaleX = _azureGlowScale.ScaleY = _azureGlowScale.ScaleZ = 1.0;
        }
    }

    private void PlayWeaponWav(string preferredName)
    {
        if (!_soundEnabled || _bundle == null || _bundle.WavFiles.Count == 0) return;
        byte[]? bytes = null;
        foreach (var kv in _bundle.WavFiles)
        {
            if (kv.Key.Contains(preferredName, StringComparison.OrdinalIgnoreCase))
            {
                bytes = kv.Value;
                break;
            }
        }
        bytes ??= _bundle.WavFiles.Values.FirstOrDefault();
        if (bytes == null) return;
        try
        {
            _audio.LoadWav(bytes, preferredName);
            _audio.PlayFrom(0f);
        }
        catch { }
    }

    private void ShowToast(string msg)
    {
        TxtToast.Text = msg;
        ToastBorder.Visibility = Visibility.Visible;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        t.Tick += (_, _) => { ToastBorder.Visibility = Visibility.Collapsed; t.Stop(); };
        t.Start();
    }

    private void AttachInput()
    {
        ViewportSurface.MouseDown += (_, e) =>
        {
            _lastMouse = e.GetPosition(ViewportSurface);
            _dragging = true;
            ViewportSurface.CaptureMouse();
        };
        ViewportSurface.MouseUp += (_, _) =>
        {
            if (_dragging) { _dragging = false; ViewportSurface.ReleaseMouseCapture(); }
        };
        ViewportSurface.MouseMove += (_, e) =>
        {
            if (!_dragging) return;
            Point cur = e.GetPosition(ViewportSurface);
            double dx = cur.X - _lastMouse.X;
            double dy = cur.Y - _lastMouse.Y;
            _lastMouse = cur;
            _yaw -= dx * 0.008;
            _pitch = Math.Clamp(_pitch + dy * 0.008, -1.2, 1.2);
            UpdateCamera();
        };
        ViewportSurface.MouseWheel += (_, e) =>
        {
            _distance = Math.Clamp(_distance * (e.Delta > 0 ? 0.9 : 1.11), 0.45, 3.5);
            UpdateCamera();
            int pct = (int)Math.Round(1.25 / _distance * 100.0);
            TxtZoom.Text = $"{pct}%";
        };
    }

    private void UpdateCamera()
    {
        double cp = Math.Cos(_pitch);
        double x = _target.X + _distance * cp * Math.Sin(_yaw);
        double y = _target.Y + _distance * Math.Sin(_pitch);
        double z = _target.Z + _distance * cp * Math.Cos(_yaw);
        _camera.Position = new Point3D(x, y, z);
        _camera.LookDirection = _target - _camera.Position;
    }

    private void ResetCamera()
    {
        _yaw = -1.35;
        _pitch = 0.14;
        _distance = 1.25;
        _target = new Point3D(0, 0.03, 0);
        TxtZoom.Text = "100%";
        UpdateCamera();
    }

    private void BtnSound_Click(object sender, RoutedEventArgs e)
    {
        _soundEnabled = !_soundEnabled;
        BtnSound.Content = _soundEnabled ? "Suara aktif" : "Suara mati";
        if (!_soundEnabled) _audio.Stop();
        ShowToast(_soundEnabled ? "Audio senjata aktif" : "Audio senjata dimatikan");
    }

    private void BtnSpeed_Click(object sender, RoutedEventArgs e)
    {
        _speedIndex = (_speedIndex + 1) % SpeedPresets.Length;
        _speed = SpeedPresets[_speedIndex];
        BtnSpeed.Content = $"{_speed:0.0}x";
        ShowToast($"Kecepatan pratinjau: {_speed:0.0}x");
    }

    private void BtnCollection_Click(object sender, RoutedEventArgs e)
    {
        var studio = new MainWindow();
        studio.Show();
    }

    private void BtnHelp_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            "Inspect Studio - M4A1 Azure Dragon\n\n" +
            "V : Inspeksi / 360° Showcase\n" +
            "B : Cek Magazin (lepas & pasang)\n" +
            "N : Toggle Dua sisi (dual preview)\n" +
            "H : Toggle Azure Dragon glow\n" +
            "R : Reset kamera\n\n" +
            "Klik 'Koleksi' di header untuk membuka PBAnim Studio penuh (editor .pbanim, INI/Log, Validator, Bones, Blender Live :9876).",
            "Panduan Inspect Studio",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void BtnKeyV_Click(object sender, RoutedEventArgs e)
    {
        _inspecting = true;
        _animPhase = 0;
        TxtWeaponTitle.Text = "Azure Ascension";
        PlayWeaponWav("Change");
        ShowToast("Inspeksi 360° (V)");
    }

    private void BtnKeyB_Click(object sender, RoutedEventArgs e)
    {
        _magChecking = true;
        _animPhase = 0;
        TxtWeaponTitle.Text = "Magazine Check";
        PlayWeaponWav("Reload");
        ShowToast("Cek Magazin (B)");
    }

    private void BtnKeyN_Click(object sender, RoutedEventArgs e)
    {
        _dualSide = !_dualSide;
        SetDualVisible(_dualSide);
        TxtWeaponTitle.Text = _dualSide ? "Dual Side View" : "Azure Ascension";
        PlayWeaponWav("Remove");
        ShowToast(_dualSide ? "Mode Dua sisi aktif (N)" : "Mode tunggal aktif (N)");
    }

    private void BtnKeyH_Click(object sender, RoutedEventArgs e)
    {
        _azureMode = !_azureMode;
        if (_bundle != null) BuildAzureMeshes(_bundle);
        TxtWeaponTitle.Text = _azureMode ? "Azure Ascension" : "Azure Standard";
        ShowToast(_azureMode ? "Azure Dragon glow aktif (H)" : "Azure Dragon glow nonaktif (H)");
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.V: BtnKeyV_Click(this, new RoutedEventArgs()); e.Handled = true; break;
            case Key.B: BtnKeyB_Click(this, new RoutedEventArgs()); e.Handled = true; break;
            case Key.N: BtnKeyN_Click(this, new RoutedEventArgs()); e.Handled = true; break;
            case Key.H: BtnKeyH_Click(this, new RoutedEventArgs()); e.Handled = true; break;
            case Key.R: ResetCamera(); ShowToast("Kamera direset (R)"); e.Handled = true; break;
        }
    }
}
