using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using PBAnimStudio.Core;
using NumQuat = System.Numerics.Quaternion;

namespace PBAnimStudio.Rendering;

/// <summary>
/// Hardware-accelerated WPF Viewport3D renderer for PBInspect v5.6 animations.
/// Uses Y-Up right-handed coordinates (+X right, +Y up, -Z forward) so weapon
/// showcase frames align with 1PV camera space and mouse orbit controls.
/// </summary>
public sealed class InspectViewport3D
{
    private readonly Viewport3D _viewport;
    private readonly PerspectiveCamera _camera;
    private readonly Model3DGroup _root = new();
    private readonly Model3DGroup _gridGroup = new();
    private readonly Model3DGroup _pbRigGroup = new();
    private readonly Model3DGroup _primaryWeaponGroup = new();
    private readonly Model3DGroup _secondaryWeaponGroup = new();
    private readonly Model3DGroup _rigGroup = new();

    private readonly MatrixTransform3D _primaryTransform = new();
    private readonly MatrixTransform3D _secondaryTransform = new();
    private readonly TranslateTransform3D _magOffsetPrimary = new();
    private readonly RotateTransform3D _magRotatePrimary = new();

    private readonly AxisAngleRotation3D _bfBladeRot = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _bfRearRot = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _bfLatchRot = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _bf2BladeRot = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _bf2RearRot = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _bf2LatchRot = new(new Vector3D(1, 0, 0), 0);

    private readonly DiffuseMaterial _weaponFillMat = new(new SolidColorBrush(Color.FromRgb(0x20, 0x2B, 0x3D)));
    private readonly DiffuseMaterial _weaponAccentMat = new(new SolidColorBrush(Color.FromRgb(0x2B, 0x3A, 0x52)));
    private readonly EmissiveMaterial _wireEdgeMat = new(new SolidColorBrush(Color.FromRgb(0x6E, 0x86, 0xA6)));
    private readonly EmissiveMaterial _magMat = new(new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)));
    private readonly EmissiveMaterial _rightArmMat = new(new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)));
    private readonly EmissiveMaterial _leftArmMat = new(new SolidColorBrush(Color.FromRgb(0xF5, 0xA6, 0x23)));
    private readonly EmissiveMaterial _fingerMat = new(new SolidColorBrush(Color.FromRgb(0xC8, 0xE6, 0xFA)));
    private readonly EmissiveMaterial _pbBoneMat = new(new SolidColorBrush(Color.FromArgb(0x99, 0x34, 0xD3, 0x99)));

    private int _builtCategory = -1;
    private bool _builtDual;
    private bool _builtButterfly;
    private List<PbBoneNode> _pb1pvBones = new();

    private bool _isOrbitMode = true;
    private double _yaw = 0.0;
    private double _pitch = 0.06;
    private double _distance = 0.72;
    private Point3D _target = new(0.0, -0.02, -0.10);

    private Point _lastMouse;
    private bool _dragging;
    private bool _panning;

    public bool IsOrbitMode
    {
        get => _isOrbitMode;
        set
        {
            _isOrbitMode = value;
            if (!value)
            {
                _yaw = 0.0;
                _pitch = 0.04;
                _distance = 0.56;
                _target = new Point3D(0.0, 0.00, -0.12);
            }
            UpdateCamera();
        }
    }

    public bool ShowSkeletonRig { get; set; } = true;
    public bool ShowSupportArm { get; set; } = true;
    public bool ShowPb56Bones { get; set; }
    public bool MagCheckPreview { get; set; }

    public InspectViewport3D(Viewport3D viewport)
    {
        _viewport = viewport;
        _camera = new PerspectiveCamera
        {
            FieldOfView = 52,
            NearPlaneDistance = 0.01,
            FarPlaneDistance = 50.0,
            UpDirection = new Vector3D(0, 1, 0)
        };
        _viewport.Camera = _camera;

        _primaryWeaponGroup.Transform = _primaryTransform;
        _secondaryWeaponGroup.Transform = _secondaryTransform;

        SetupLights();
        BuildDepthGrid();

        _root.Children.Add(_gridGroup);
        _root.Children.Add(_pbRigGroup);
        _root.Children.Add(_primaryWeaponGroup);
        _root.Children.Add(_secondaryWeaponGroup);
        _root.Children.Add(_rigGroup);

        _viewport.Children.Clear();
        _viewport.Children.Add(new ModelVisual3D { Content = _root });

        UpdateCamera();
    }

    public void AttachInputHandlers(UIElement surface)
    {
        surface.MouseDown += (_, e) =>
        {
            _lastMouse = e.GetPosition(surface);
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                _dragging = true;
                _panning = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
                surface.CaptureMouse();
            }
            else if (e.RightButton == MouseButtonState.Pressed || e.MiddleButton == MouseButtonState.Pressed)
            {
                _dragging = true;
                _panning = true;
                surface.CaptureMouse();
            }
        };

        surface.MouseUp += (_, _) =>
        {
            if (_dragging)
            {
                _dragging = false;
                _panning = false;
                surface.ReleaseMouseCapture();
            }
        };

        surface.MouseMove += (_, e) =>
        {
            if (!_dragging) return;
            Point cur = e.GetPosition(surface);
            double dx = cur.X - _lastMouse.X;
            double dy = cur.Y - _lastMouse.Y;
            _lastMouse = cur;

            if (_panning || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                double panScale = _distance * 0.0016;
                var forward = new Vector3D(-Math.Sin(_yaw) * Math.Cos(_pitch), -Math.Sin(_pitch), -Math.Cos(_yaw) * Math.Cos(_pitch));
                var right = Vector3D.CrossProduct(forward, new Vector3D(0, 1, 0));
                if (right.LengthSquared > 1e-8) right.Normalize();
                var up = Vector3D.CrossProduct(right, forward);
                if (up.LengthSquared > 1e-8) up.Normalize();
                _target -= right * (dx * panScale);
                _target += up * (dy * panScale);
                UpdateCamera();
            }
            else if (_isOrbitMode)
            {
                _yaw -= dx * 0.008;
                _pitch = Math.Clamp(_pitch + dy * 0.008, -1.25, 1.25);
                UpdateCamera();
            }
        };

        surface.MouseWheel += (_, e) =>
        {
            double factor = e.Delta > 0 ? 0.90 : 1.11;
            _distance = Math.Clamp(_distance * factor, 0.22, 3.2);
            UpdateCamera();
        };
    }

    public void ResetView()
    {
        if (_isOrbitMode)
        {
            _yaw = 0.0;
            _pitch = 0.06;
            _distance = 0.72;
            _target = new Point3D(0.0, -0.02, -0.10);
        }
        else
        {
            _yaw = 0.0;
            _pitch = 0.04;
            _distance = 0.56;
            _target = new Point3D(0.0, 0.00, -0.12);
        }
        UpdateCamera();
    }

    public void SetPb56Skeleton(List<PbBoneNode> bones)
    {
        _pb1pvBones = bones;
        RebuildPb56Overlay();
    }

    public void UpdateFrame(PbAnimClip clip, EvaluatedPose pose, float normTime)
    {
        var prof = PbInspectCategories.Get(clip.Category);
        bool isDual = prof.IsDual || clip.DualSync;
        bool isButterfly = clip.ButterflyHinge;

        if (_builtCategory != clip.Category || _builtDual != isDual || _builtButterfly != isButterfly)
        {
            RebuildWeapons(clip.Category, isDual, isButterfly);
        }

        // Convert PANM frame coordinates into 1PV display frame centered near origin
        Vector3 rBase = isDual ? new Vector3(0.11f, -0.04f, -0.05f) : new Vector3(0.04f, -0.02f, -0.05f);
        Vector3 rWorldPos = rBase + new Vector3(pose.RightPos.X, pose.RightPos.Z * 0.55f + pose.RightPos.Y * 0.25f, -pose.RightPos.Y * 0.85f);
        NumQuat rCombined = NumQuat.Normalize(pose.RightQuat * pose.SpinRightQuat);
        _primaryTransform.Matrix = BuildMatrix(rCombined, rWorldPos);

        if (isDual)
        {
            Vector3 lBase = new Vector3(-0.11f, -0.04f, -0.05f);
            Vector3 lWorldPos = lBase + new Vector3(pose.LeftPos.X, pose.LeftPos.Z * 0.55f + pose.LeftPos.Y * 0.25f, -pose.LeftPos.Y * 0.85f);
            NumQuat lCombined = NumQuat.Normalize(pose.LeftQuat * pose.SpinLeftQuat);
            _secondaryTransform.Matrix = BuildMatrix(lCombined, lWorldPos);
        }

        // Apply Butterfly knife hinges when active
        if (isButterfly)
        {
            _bfBladeRot.Angle = pose.BladeDeg;
            _bfRearRot.Angle = pose.RearDeg;
            _bfLatchRot.Angle = pose.LatchDeg;
            if (isDual)
            {
                _bf2BladeRot.Angle = pose.BladeDeg;
                _bf2RearRot.Angle = pose.RearDeg;
                _bf2LatchRot.Angle = pose.LatchDeg;
            }
        }

        // Bonus preview: Magazine Check [J] detachable mag cycle
        if (MagCheckPreview)
        {
            float cyc = MathF.Sin(normTime * MathF.PI);
            float pull = MathF.Pow(Math.Clamp(cyc, 0f, 1f), 1.3f);
            _magOffsetPrimary.OffsetY = -0.14 * pull;
            _magOffsetPrimary.OffsetX = -0.04 * pull;
            _magOffsetPrimary.OffsetZ = 0.05 * pull;
            _magRotatePrimary.Rotation = new AxisAngleRotation3D(new Vector3D(0, 0, 1), -38.0 * pull);
        }
        else
        {
            _magOffsetPrimary.OffsetX = 0;
            _magOffsetPrimary.OffsetY = 0;
            _magOffsetPrimary.OffsetZ = 0;
            _magRotatePrimary.Rotation = new AxisAngleRotation3D(new Vector3D(0, 0, 1), 0);
        }

        // Rebuild dynamic arms + fingers skeleton lines
        _rigGroup.Children.Clear();
        if (ShowSkeletonRig)
        {
            // Right arm (cyan/blue line entering from bottom-right to grip)
            var rAnchor = ToPt(Vector3.Transform(new Vector3(0.01f, -0.05f, 0.03f), BuildNumMatrix(rCombined, rWorldPos)));
            var rShoulder = new Point3D(0.28, -0.46, 0.42);
            AddCylinderLine(_rigGroup, rShoulder, rAnchor, 0.0045, _rightArmMat);
            AddFingerFan(_rigGroup, rAnchor, rCombined, pose.RightFingers, isRight: true);

            // Left / Support arm (amber/orange line entering from bottom-left to forend or dual weapon)
            if (ShowSupportArm)
            {
                Point3D lAnchor;
                NumQuat lFingerRot;
                if (isDual)
                {
                    Vector3 lBase = new Vector3(-0.11f, -0.04f, -0.05f);
                    Vector3 lWorldPos = lBase + new Vector3(pose.LeftPos.X, pose.LeftPos.Z * 0.55f + pose.LeftPos.Y * 0.25f, -pose.LeftPos.Y * 0.85f);
                    lFingerRot = NumQuat.Normalize(pose.LeftQuat * pose.SpinLeftQuat);
                    lAnchor = ToPt(Vector3.Transform(new Vector3(-0.01f, -0.05f, 0.03f), BuildNumMatrix(lFingerRot, lWorldPos)));
                }
                else
                {
                    Vector3 forendLocal = clip.Category is 0 or 1 or 2 or 3 or 4 or 12
                        ? new Vector3(-0.02f, -0.03f, -0.17f)
                        : new Vector3(-0.04f, -0.05f, -0.02f);
                    if (pose.SupportArmLowered)
                        forendLocal += new Vector3(-0.16f, -0.32f, 0.06f);
                    lFingerRot = rCombined;
                    lAnchor = ToPt(Vector3.Transform(forendLocal, BuildNumMatrix(rCombined, rWorldPos)));
                }

                var lShoulder = new Point3D(-0.28, -0.46, 0.42);
                AddCylinderLine(_rigGroup, lShoulder, lAnchor, 0.0045, _leftArmMat);
                AddFingerFan(_rigGroup, lAnchor, lFingerRot, pose.LeftFingers, isRight: false);
            }
        }

        _pbRigGroup.Children.Clear();
        if (ShowPb56Bones && _pb1pvBones.Count > 0)
        {
            RebuildPb56Overlay();
        }
    }

    private void RebuildPb56Overlay()
    {
        _pbRigGroup.Children.Clear();
        if (!ShowPb56Bones || _pb1pvBones.Count == 0) return;

        // Convert Point Blank Z-Up meters to viewport Y-Up space, positioned behind camera slightly
        foreach (var b in _pb1pvBones)
        {
            if (b.Parent < 0 || b.Parent >= _pb1pvBones.Count) continue;
            var p = _pb1pvBones[b.Parent];
            var p0 = new Point3D(p.WorldMatrix.M41 * 0.45, (p.WorldMatrix.M43 - 1.35) * 0.45, -p.WorldMatrix.M42 * 0.45 - 0.15);
            var p1 = new Point3D(b.WorldMatrix.M41 * 0.45, (b.WorldMatrix.M43 - 1.35) * 0.45, -b.WorldMatrix.M42 * 0.45 - 0.15);
            if ((p1 - p0).Length > 0.002)
                AddCylinderLine(_pbRigGroup, p0, p1, 0.0018, _pbBoneMat);
        }
    }

    private void RebuildWeapons(int category, bool isDual, bool isButterfly)
    {
        _primaryWeaponGroup.Children.Clear();
        _secondaryWeaponGroup.Children.Clear();
        _builtCategory = category;
        _builtDual = isDual;
        _builtButterfly = isButterfly;

        BuildWeaponGeometry(_primaryWeaponGroup, category, isButterfly, primary: true);
        if (isDual)
        {
            BuildWeaponGeometry(_secondaryWeaponGroup, category, isButterfly, primary: false);
        }
    }

    private void BuildWeaponGeometry(Model3DGroup g, int category, bool isButterfly, bool primary)
    {
        Transform3D magTransform = new Transform3DGroup();
        if (primary)
        {
            ((Transform3DGroup)magTransform).Children.Add(_magRotatePrimary);
            ((Transform3DGroup)magTransform).Children.Add(_magOffsetPrimary);
        }

        if (isButterfly || (category == 8 && isButterfly))
        {
            var bladeRot = primary ? _bfBladeRot : _bf2BladeRot;
            var rearRot = primary ? _bfRearRot : _bf2RearRot;
            var latchRot = primary ? _bfLatchRot : _bf2LatchRot;

            // Safe handle (base)
            AddWireBox(g, new Point3D(0.012, 0, 0), new Vector3D(0.014, 0.022, 0.13), _weaponFillMat);
            // Blade pivoted at tip
            var bladeGrp = new Model3DGroup { Transform = new RotateTransform3D(bladeRot, new Point3D(0, 0, -0.065)) };
            AddWireBox(bladeGrp, new Point3D(0, 0, -0.13), new Vector3D(0.006, 0.024, 0.13), _weaponAccentMat);
            g.Children.Add(bladeGrp);
            // Bite / Rear handle pivoted
            var rearGrp = new Model3DGroup { Transform = new RotateTransform3D(rearRot, new Point3D(-0.012, 0, -0.065)) };
            AddWireBox(rearGrp, new Point3D(-0.012, 0, 0), new Vector3D(0.014, 0.022, 0.13), _weaponFillMat);
            var latchGrp = new Model3DGroup { Transform = new RotateTransform3D(latchRot, new Point3D(-0.012, 0, 0.065)) };
            AddWireBox(latchGrp, new Point3D(-0.004, 0, 0.08), new Vector3D(0.008, 0.010, 0.03), _magMat);
            rearGrp.Children.Add(latchGrp);
            g.Children.Add(rearGrp);
            return;
        }

        switch (category)
        {
            case 0: // AssaultRifle
            case 12: // BowCrossbow (reference screenshot AUG Precision style + crossbow limbs)
                AddWireBox(g, new Point3D(0, 0.012, -0.06), new Vector3D(0.044, 0.064, 0.34), _weaponFillMat);
                AddWireBox(g, new Point3D(0, 0.022, -0.26), new Vector3D(0.018, 0.018, 0.12), _weaponAccentMat);
                AddWireBox(g, new Point3D(0, -0.065, 0.02), new Vector3D(0.026, 0.095, 0.046), _weaponFillMat); // Grip
                var mag0 = new Model3DGroup { Transform = magTransform };
                AddWireBox(mag0, new Point3D(0, -0.075, -0.09), new Vector3D(0.024, 0.115, 0.048), _weaponAccentMat);
                g.Children.Add(mag0);
                AddWireBox(g, new Point3D(0, 0.062, -0.05), new Vector3D(0.030, 0.036, 0.14), _weaponAccentMat); // Optic rail
                if (category == 12)
                {
                    AddWireBox(g, new Point3D(-0.14, 0.012, -0.21), new Vector3D(0.24, 0.016, 0.028), _weaponAccentMat);
                    AddWireBox(g, new Point3D(0.14, 0.012, -0.21), new Vector3D(0.24, 0.016, 0.028), _weaponAccentMat);
                }
                else
                {
                    AddWireBox(g, new Point3D(0, 0.008, 0.15), new Vector3D(0.036, 0.078, 0.14), _weaponFillMat); // Stock
                }
                break;

            case 1: // SMG
                AddWireBox(g, new Point3D(0, 0.010, -0.04), new Vector3D(0.042, 0.058, 0.24), _weaponFillMat);
                AddWireBox(g, new Point3D(0, 0.018, -0.20), new Vector3D(0.016, 0.016, 0.08), _weaponAccentMat);
                AddWireBox(g, new Point3D(0, -0.055, 0.03), new Vector3D(0.024, 0.085, 0.040), _weaponFillMat);
                var mag1 = new Model3DGroup { Transform = magTransform };
                AddWireBox(mag1, new Point3D(0, -0.065, -0.06), new Vector3D(0.020, 0.105, 0.036), _weaponAccentMat);
                g.Children.Add(mag1);
                AddWireBox(g, new Point3D(0, 0.048, -0.03), new Vector3D(0.022, 0.022, 0.08), _weaponAccentMat);
                break;

            case 2: // SniperRifle
                AddWireBox(g, new Point3D(0, 0.010, -0.06), new Vector3D(0.044, 0.058, 0.38), _weaponFillMat);
                AddWireBox(g, new Point3D(0, 0.020, -0.35), new Vector3D(0.016, 0.016, 0.26), _weaponAccentMat);
                AddWireBox(g, new Point3D(0, 0.072, -0.07), new Vector3D(0.034, 0.034, 0.20), _weaponAccentMat); // Scope
                AddWireBox(g, new Point3D(0, -0.060, 0.04), new Vector3D(0.026, 0.088, 0.044), _weaponFillMat);
                var mag2 = new Model3DGroup { Transform = magTransform };
                AddWireBox(mag2, new Point3D(0, -0.065, -0.08), new Vector3D(0.028, 0.085, 0.065), _weaponAccentMat);
                g.Children.Add(mag2);
                AddWireBox(g, new Point3D(0, 0.005, 0.19), new Vector3D(0.036, 0.076, 0.17), _weaponFillMat);
                break;

            case 3: // ShotGun
                AddWireBox(g, new Point3D(0, 0.010, -0.05), new Vector3D(0.046, 0.058, 0.30), _weaponFillMat);
                AddWireBox(g, new Point3D(0, 0.020, -0.28), new Vector3D(0.022, 0.022, 0.22), _weaponAccentMat);
                AddWireBox(g, new Point3D(0, -0.014, -0.21), new Vector3D(0.036, 0.034, 0.11), _weaponAccentMat); // Pump
                AddWireBox(g, new Point3D(0, -0.055, 0.05), new Vector3D(0.028, 0.085, 0.048), _weaponFillMat);
                AddWireBox(g, new Point3D(0, 0.005, 0.16), new Vector3D(0.038, 0.078, 0.15), _weaponFillMat);
                break;

            case 4: // MachineGun
                AddWireBox(g, new Point3D(0, 0.014, -0.05), new Vector3D(0.064, 0.078, 0.34), _weaponFillMat);
                AddWireBox(g, new Point3D(0, 0.022, -0.30), new Vector3D(0.020, 0.020, 0.20), _weaponAccentMat);
                var mag4 = new Model3DGroup { Transform = magTransform };
                AddWireBox(mag4, new Point3D(0, -0.075, -0.07), new Vector3D(0.072, 0.095, 0.085), _weaponAccentMat);
                g.Children.Add(mag4);
                AddWireBox(g, new Point3D(0, -0.055, 0.05), new Vector3D(0.028, 0.085, 0.046), _weaponFillMat);
                AddWireBox(g, new Point3D(0, 0.006, 0.18), new Vector3D(0.044, 0.082, 0.15), _weaponFillMat);
                break;

            case 5: // HandGun
            case 6: // DualHandGun
                AddWireBox(g, new Point3D(0, 0.018, -0.04), new Vector3D(0.028, 0.036, 0.16), _weaponAccentMat);
                AddWireBox(g, new Point3D(0, -0.004, -0.03), new Vector3D(0.024, 0.020, 0.14), _weaponFillMat);
                AddWireBox(g, new Point3D(0, -0.055, 0.02), new Vector3D(0.024, 0.088, 0.036), _weaponFillMat);
                var mag5 = new Model3DGroup { Transform = magTransform };
                AddWireBox(mag5, new Point3D(0, -0.062, 0.02), new Vector3D(0.019, 0.078, 0.028), _weaponAccentMat);
                g.Children.Add(mag5);
                break;

            case 7: // Karambit
                AddWireBox(g, new Point3D(0, 0.00, 0.02), new Vector3D(0.016, 0.026, 0.10), _weaponFillMat);
                AddWireBox(g, new Point3D(0, 0.00, 0.085), new Vector3D(0.014, 0.032, 0.032), _weaponAccentMat); // Ring
                AddWireBox(g, new Point3D(0, -0.024, -0.055), new Vector3D(0.007, 0.026, 0.08), _weaponAccentMat);
                AddWireBox(g, new Point3D(0, -0.058, -0.095), new Vector3D(0.005, 0.022, 0.065), _weaponAccentMat);
                break;

            case 8: // Knife
            case 9: // KatanaLongBlade
            case 10: // DualMelee
                double bladeLen = category == 9 ? 0.36 : 0.17;
                AddWireBox(g, new Point3D(0, 0, 0.04), new Vector3D(0.018, 0.028, 0.11), _weaponFillMat);
                AddWireBox(g, new Point3D(0, 0, -0.02), new Vector3D(0.026, 0.048, 0.014), _weaponAccentMat); // Guard
                AddWireBox(g, new Point3D(0, 0.004, -0.025 - bladeLen * 0.5), new Vector3D(0.006, 0.028, bladeLen), _weaponAccentMat);
                break;

            case 11: // ThrowableGadget
                AddWireBox(g, new Point3D(0, 0.00, 0.00), new Vector3D(0.062, 0.082, 0.062), _weaponFillMat);
                AddWireBox(g, new Point3D(0, 0.055, 0.00), new Vector3D(0.030, 0.028, 0.030), _weaponAccentMat);
                AddWireBox(g, new Point3D(0.032, 0.020, 0.00), new Vector3D(0.010, 0.072, 0.018), _weaponAccentMat);
                break;

            default: // ShieldNovelty
                AddWireBox(g, new Point3D(0, 0.00, -0.06), new Vector3D(0.28, 0.42, 0.022), _weaponFillMat);
                AddWireBox(g, new Point3D(0, 0.11, -0.062), new Vector3D(0.18, 0.06, 0.026), _weaponAccentMat);
                break;
        }
    }

    private void AddFingerFan(Model3DGroup g, Point3D palm, NumQuat rot, float[] curlsDeg, bool isRight)
    {
        float side = isRight ? 1f : -1f;
        for (int i = 0; i < 5; i++)
        {
            float spread = (i - 2) * 0.014f * side;
            float curlRad = Math.Clamp(curlsDeg[i], -25f, 95f) * (MathF.PI / 180f);
            float len = 0.032f + (i == 2 ? 0.006f : 0f);
            var localDir = new Vector3(spread, MathF.Sin(curlRad) * len * 0.7f + 0.012f, -MathF.Cos(curlRad) * len);
            var worldOffset = Vector3.Transform(localDir, rot);
            var tip = new Point3D(palm.X + worldOffset.X, palm.Y + worldOffset.Y, palm.Z + worldOffset.Z);
            AddCylinderLine(g, palm, tip, 0.0022, _fingerMat);
        }
    }

    private void AddWireBox(Model3DGroup g, Point3D center, Vector3D size, Material fill)
    {
        double hx = size.X * 0.5, hy = size.Y * 0.5, hz = size.Z * 0.5;
        var p = new Point3D[]
        {
            new(center.X - hx, center.Y - hy, center.Z - hz),
            new(center.X + hx, center.Y - hy, center.Z - hz),
            new(center.X + hx, center.Y + hy, center.Z - hz),
            new(center.X - hx, center.Y + hy, center.Z - hz),
            new(center.X - hx, center.Y - hy, center.Z + hz),
            new(center.X + hx, center.Y - hy, center.Z + hz),
            new(center.X + hx, center.Y + hy, center.Z + hz),
            new(center.X - hx, center.Y + hy, center.Z + hz)
        };

        var mesh = new MeshGeometry3D();
        foreach (var pt in p) mesh.Positions.Add(pt);
        int[] tris =
        {
            0,2,1, 0,3,2, // -Z
            4,5,6, 4,6,7, // +Z
            0,1,5, 0,5,4, // -Y
            2,3,7, 2,7,6, // +Y
            0,4,7, 0,7,3, // -X
            1,2,6, 1,6,5  // +X
        };
        foreach (int idx in tris) mesh.TriangleIndices.Add(idx);
        g.Children.Add(new GeometryModel3D(mesh, fill) { BackMaterial = fill });

        // Crisp subtle wireframe edges matching reference style
        int[,] edges =
        {
            {0,1},{1,2},{2,3},{3,0},
            {4,5},{5,6},{6,7},{7,4},
            {0,4},{1,5},{2,6},{3,7}
        };
        for (int i = 0; i < 12; i++)
        {
            AddCylinderLine(g, p[edges[i, 0]], p[edges[i, 1]], 0.0009, _wireEdgeMat);
        }
    }

    private void AddCylinderLine(Model3DGroup g, Point3D a, Point3D b, double radius, Material mat)
    {
        Vector3D d = b - a;
        double len = d.Length;
        if (len < 1e-5) return;

        d /= len;
        Vector3D up = Math.Abs(d.Y) < 0.9 ? new Vector3D(0, 1, 0) : new Vector3D(1, 0, 0);
        Vector3D u = Vector3D.CrossProduct(d, up); u.Normalize();
        Vector3D v = Vector3D.CrossProduct(d, u); v.Normalize();

        var mesh = new MeshGeometry3D();
        const int segs = 4;
        for (int s = 0; s < segs; s++)
        {
            double ang = s * (Math.PI * 2.0 / segs);
            Vector3D off = (u * Math.Cos(ang) + v * Math.Sin(ang)) * radius;
            mesh.Positions.Add(a + off);
            mesh.Positions.Add(b + off);
        }
        for (int s = 0; s < segs; s++)
        {
            int n = (s + 1) % segs;
            int i0 = s * 2, i1 = s * 2 + 1, i2 = n * 2, i3 = n * 2 + 1;
            mesh.TriangleIndices.Add(i0); mesh.TriangleIndices.Add(i2); mesh.TriangleIndices.Add(i1);
            mesh.TriangleIndices.Add(i1); mesh.TriangleIndices.Add(i2); mesh.TriangleIndices.Add(i3);
        }
        g.Children.Add(new GeometryModel3D(mesh, mat) { BackMaterial = mat });
    }

    private void BuildDepthGrid()
    {
        // Matches subtle horizontal receding depth bars in the dark viewport
        var lineMat = new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(0x55, 0x33, 0x41, 0x55)));
        for (int i = 0; i < 6; i++)
        {
            double z = -0.15 - i * 0.22;
            double y = -0.22;
            double halfW = 0.65 - i * 0.04;
            AddCylinderLine(_gridGroup, new Point3D(-halfW, y, z), new Point3D(halfW, y, z), 0.0012, lineMat);
        }
    }

    private void SetupLights()
    {
        _root.Children.Add(new AmbientLight(Color.FromRgb(0x45, 0x52, 0x6A)));
        _root.Children.Add(new DirectionalLight(Color.FromRgb(0xCB, 0xD5, 0xE1), new Vector3D(-0.4, -0.7, -0.8)));
        _root.Children.Add(new DirectionalLight(Color.FromRgb(0x60, 0xA5, 0xFA), new Vector3D(0.6, 0.3, 0.5)));
    }

    private void UpdateCamera()
    {
        double cosP = Math.Cos(_pitch);
        double x = _target.X + _distance * cosP * Math.Sin(_yaw);
        double y = _target.Y + _distance * Math.Sin(_pitch);
        double z = _target.Z + _distance * cosP * Math.Cos(_yaw);
        _camera.Position = new Point3D(x, y, z);
        _camera.LookDirection = _target - _camera.Position;
    }

    private static Matrix4x4 BuildNumMatrix(NumQuat q, Vector3 t)
    {
        var m = Matrix4x4.CreateFromQuaternion(q);
        m.Translation = t;
        return m;
    }

    private static Matrix3D BuildMatrix(NumQuat q, Vector3 t)
    {
        var m = BuildNumMatrix(q, t);
        return new Matrix3D(
            m.M11, m.M12, m.M13, 0,
            m.M21, m.M22, m.M23, 0,
            m.M31, m.M32, m.M33, 0,
            m.M41, m.M42, m.M43, 1);
    }

    private static Point3D ToPt(Vector3 v) => new(v.X, v.Y, v.Z);
}
