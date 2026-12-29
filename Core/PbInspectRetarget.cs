using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;

namespace PBAnimStudio.Core;

public sealed class CategoryRetargetProfile
{
    public byte Index { get; init; }
    public string Name { get; init; } = string.Empty;
    public bool OneHanded { get; init; }
    public bool TwoHandRetarget { get; init; }
    public bool IsDual { get; init; }
    public float RotScale { get; init; }
    public float MaxRotDeg { get; init; }
    public Vector3 PosMin { get; init; }
    public Vector3 PosMax { get; init; }
    public Vector3 PosScale { get; init; }
}

/// <summary>
/// Exact 14-category profile table dumped from PBInspect.dll (0x1000C0A0 / 0x1004EA30).
/// </summary>
public static class PbInspectCategories
{
    public const int Count = 14;

    public static readonly IReadOnlyList<CategoryRetargetProfile> Profiles = new List<CategoryRetargetProfile>
    {
        new() { Index = 0,  Name = "AssaultRifle",    OneHanded = false, TwoHandRetarget = true,  IsDual = false, RotScale = 1.00f, MaxRotDeg = 77.0f, PosMin = new(-0.095f, -0.025f, -0.085f), PosMax = new(0.085f, 0.075f, 0.140f), PosScale = new(0.72f, 0.72f, 0.68f) },
        new() { Index = 1,  Name = "SMG",             OneHanded = false, TwoHandRetarget = true,  IsDual = false, RotScale = 1.04f, MaxRotDeg = 76.0f, PosMin = new(-0.105f, -0.025f, -0.090f), PosMax = new(0.090f, 0.080f, 0.120f), PosScale = new(0.75f, 0.75f, 0.70f) },
        new() { Index = 2,  Name = "SniperRifle",     OneHanded = false, TwoHandRetarget = true,  IsDual = false, RotScale = 1.07f, MaxRotDeg = 65.0f, PosMin = new(-0.085f, -0.020f, -0.065f), PosMax = new(0.080f, 0.065f, 0.130f), PosScale = new(0.68f, 0.68f, 0.62f) },
        new() { Index = 3,  Name = "ShotGun",         OneHanded = false, TwoHandRetarget = true,  IsDual = false, RotScale = 0.97f, MaxRotDeg = 72.0f, PosMin = new(-0.095f, -0.025f, -0.075f), PosMax = new(0.085f, 0.075f, 0.125f), PosScale = new(0.72f, 0.72f, 0.66f) },
        new() { Index = 4,  Name = "MachineGun",      OneHanded = false, TwoHandRetarget = true,  IsDual = false, RotScale = 0.96f, MaxRotDeg = 65.0f, PosMin = new(-0.075f, -0.020f, -0.060f), PosMax = new(0.075f, 0.060f, 0.115f), PosScale = new(0.62f, 0.62f, 0.58f) },
        new() { Index = 5,  Name = "HandGun",         OneHanded = true,  TwoHandRetarget = false, IsDual = false, RotScale = 0.74f, MaxRotDeg = 66.0f, PosMin = new(-0.130f, -0.015f, -0.085f), PosMax = new(0.045f, 0.095f, 0.050f), PosScale = new(0.72f, 0.72f, 0.68f) },
        new() { Index = 6,  Name = "DualHandGun",     OneHanded = true,  TwoHandRetarget = false, IsDual = true,  RotScale = 0.72f, MaxRotDeg = 64.0f, PosMin = new(-0.055f, -0.015f, -0.080f), PosMax = new(0.075f, 0.090f, 0.050f), PosScale = new(0.68f, 0.70f, 0.65f) },
        new() { Index = 7,  Name = "Karambit",        OneHanded = true,  TwoHandRetarget = false, IsDual = false, RotScale = 0.74f, MaxRotDeg = 68.0f, PosMin = new(-0.135f, -0.015f, -0.085f), PosMax = new(0.050f, 0.100f, 0.050f), PosScale = new(0.72f, 0.74f, 0.68f) },
        new() { Index = 8,  Name = "Knife",           OneHanded = true,  TwoHandRetarget = false, IsDual = false, RotScale = 0.74f, MaxRotDeg = 68.0f, PosMin = new(-0.135f, -0.015f, -0.085f), PosMax = new(0.050f, 0.100f, 0.050f), PosScale = new(0.72f, 0.74f, 0.68f) },
        new() { Index = 9,  Name = "KatanaLongBlade", OneHanded = true,  TwoHandRetarget = false, IsDual = false, RotScale = 0.70f, MaxRotDeg = 64.0f, PosMin = new(-0.115f, -0.020f, -0.070f), PosMax = new(0.060f, 0.085f, 0.050f), PosScale = new(0.70f, 0.70f, 0.65f) },
        new() { Index = 10, Name = "DualMelee",       OneHanded = true,  TwoHandRetarget = false, IsDual = true,  RotScale = 0.72f, MaxRotDeg = 64.0f, PosMin = new(-0.055f, -0.015f, -0.080f), PosMax = new(0.075f, 0.095f, 0.050f), PosScale = new(0.68f, 0.70f, 0.65f) },
        new() { Index = 11, Name = "ThrowableGadget", OneHanded = true,  TwoHandRetarget = false, IsDual = false, RotScale = 0.74f, MaxRotDeg = 64.0f, PosMin = new(-0.120f, -0.020f, -0.080f), PosMax = new(0.055f, 0.090f, 0.050f), PosScale = new(0.72f, 0.72f, 0.68f) },
        new() { Index = 12, Name = "BowCrossbow",     OneHanded = false, TwoHandRetarget = true,  IsDual = false, RotScale = 1.00f, MaxRotDeg = 68.0f, PosMin = new(-0.090f, -0.020f, -0.070f), PosMax = new(0.080f, 0.070f, 0.125f), PosScale = new(0.68f, 0.68f, 0.64f) },
        new() { Index = 13, Name = "ShieldNovelty",   OneHanded = true,  TwoHandRetarget = false, IsDual = false, RotScale = 0.70f, MaxRotDeg = 60.0f, PosMin = new(-0.115f, -0.020f, -0.075f), PosMax = new(0.060f, 0.085f, 0.050f), PosScale = new(0.70f, 0.70f, 0.65f) },
    };

    public static CategoryRetargetProfile Get(int index) =>
        Profiles[Math.Clamp(index, 0, Count - 1)];

    public static string GetName(int index) => Get(index).Name;
}

public readonly struct EvaluatedPose
{
    public Quaternion RightQuat { get; init; }
    public Vector3 RightPos { get; init; }
    public Quaternion LeftQuat { get; init; }
    public Vector3 LeftPos { get; init; }
    public float GripWeight { get; init; }
    public Quaternion SpinRightQuat { get; init; }
    public Vector3 SpinRightPivot { get; init; }
    public Quaternion SpinLeftQuat { get; init; }
    public Vector3 SpinLeftPivot { get; init; }
    public float[] RightFingers { get; init; }
    public float[] LeftFingers { get; init; }
    public float BladeDeg { get; init; }
    public float RearDeg { get; init; }
    public float LatchDeg { get; init; }
    public bool SupportArmLowered { get; init; }
    public Vector3 RightEulerDeg { get; init; }
    public Vector3 LeftEulerDeg { get; init; }
    public float RightSpinDeg { get; init; }
    public float LeftSpinDeg { get; init; }
}

/// <summary>
/// Evaluates a PANM v2 frame with optional PBInspect v5.6 retargeting matching 0x10015C30.
/// </summary>
public static class PbInspectRetarget
{
    public static EvaluatedPose Evaluate(
        PbAnimClip clip,
        PbAnimFrame frame,
        float normTime,
        bool enableRetarget,
        bool enableSpin,
        bool lowerSupportArm,
        float intensityScale = 1.0f)
    {
        var prof = PbInspectCategories.Get(clip.Category);
        bool isDual = prof.IsDual || clip.DualSync;
        bool hideLeft = !isDual && (lowerSupportArm || (!prof.TwoHandRetarget && !clip.TwoHanded));

        Quaternion rQuat = SafeNorm(frame.RightQuat);
        Quaternion lQuat = SafeNorm(frame.LeftQuat);
        Vector3 rPos = frame.RightPos;
        Vector3 lPos = frame.LeftPos;
        float grip = Math.Clamp(frame.GripWeight, 0f, 1f);
        Quaternion spinR = enableSpin ? SafeNorm(frame.SpinRightQuat) : Quaternion.Identity;
        Quaternion spinL = enableSpin ? SafeNorm(frame.SpinLeftQuat) : Quaternion.Identity;

        if (enableRetarget)
        {
            float sway = 0f;
            if (clip.LoopStart > 0f && normTime > clip.LoopStart && normTime < clip.LoopEnd && clip.LoopEnd > clip.LoopStart)
            {
                float u = (normTime - clip.LoopStart) / (clip.LoopEnd - clip.LoopStart);
                sway = (1f - MathF.Cos(u * MathF.Tau)) * 1.25f;
            }

            if (prof.TwoHandRetarget)
            {
                // Exact PBInspect.dll 0x100139E0 + 0x100161B8..0x10016589 retarget math:
                Vector3 rawEul = QuaternionToEulerDeg(rQuat);
                float yaw = SoftClamp(
                    (rawEul.Y * prof.RotScale + sway) * intensityScale,
                    prof.MaxRotDeg * 0.72f,
                    prof.MaxRotDeg);
                float roll = SoftClamp(
                    (rawEul.Z - 0.5f * sway) * intensityScale,
                    23.04f,
                    32.0f);
                float pitch = SoftClamp(
                    (rawEul.X * 0.85f + 1.40f * sway) * intensityScale,
                    41.04f,
                    57.0f);
                rQuat = EulerDegToQuaternion(pitch, yaw, roll);

                var rm = Matrix4x4.CreateFromQuaternion(rQuat);
                float liftY = MathF.Abs(rm.M31) * 0.05f + sway * 0.0025f;

                float rx = ClampAxis(rPos.X * intensityScale * prof.PosScale.X, prof.PosMin.X, prof.PosMax.X);
                float ry = ClampAxis((rPos.Y + liftY) * intensityScale * prof.PosScale.Y, prof.PosMin.Y, prof.PosMax.Y);
                float rz = ClampAxis(rPos.Z * intensityScale * prof.PosScale.Z, prof.PosMin.Z, prof.PosMax.Z);
                rPos = new Vector3(rx, ry, rz);

                // In PBInspect.dll 0x10015C30, two-handed categories leave LeftPos/LeftQuat at zero/identity (IK-driven)
                lQuat = Quaternion.Identity;
                lPos = Vector3.Zero;
                grip = lowerSupportArm ? 0.0f : 1.0f;
            }
            else
            {
                float effScale = intensityScale * prof.RotScale;
                rQuat = ClampQuaternionAngle(PbAnimFile.ScaleQuaternion(rQuat, effScale), prof.MaxRotDeg);
                lQuat = ClampQuaternionAngle(PbAnimFile.ScaleQuaternion(lQuat, effScale), prof.MaxRotDeg);

                rPos = new Vector3(
                    ClampAxis(rPos.X * intensityScale * prof.PosScale.X, prof.PosMin.X, prof.PosMax.X),
                    ClampAxis(rPos.Y * intensityScale * prof.PosScale.Y, prof.PosMin.Y, prof.PosMax.Y),
                    ClampAxis(rPos.Z * intensityScale * prof.PosScale.Z, prof.PosMin.Z, prof.PosMax.Z));
                lPos = new Vector3(
                    ClampAxis(lPos.X * intensityScale * prof.PosScale.X, -prof.PosMax.X, -prof.PosMin.X),
                    ClampAxis(lPos.Y * intensityScale * prof.PosScale.Y, prof.PosMin.Y, prof.PosMax.Y),
                    ClampAxis(lPos.Z * intensityScale * prof.PosScale.Z, prof.PosMin.Z, prof.PosMax.Z));
                if (hideLeft) grip = 0.0f;
            }
        }
        else if (hideLeft)
        {
            grip = 0.0f;
        }

        if (hideLeft && !prof.TwoHandRetarget)
        {
            lPos = new Vector3(lPos.X - 0.14f, lPos.Y - 0.30f, lPos.Z - 0.05f);
        }

        var rf = new float[5];
        var lf = new float[5];
        for (int i = 0; i < 5; i++)
        {
            rf[i] = frame.RightFingers[i];
            lf[i] = frame.LeftFingers[i];
        }

        return new EvaluatedPose
        {
            RightQuat = rQuat,
            RightPos = rPos,
            LeftQuat = lQuat,
            LeftPos = lPos,
            GripWeight = grip,
            SpinRightQuat = spinR,
            SpinRightPivot = frame.SpinRightPivot,
            SpinLeftQuat = spinL,
            SpinLeftPivot = frame.SpinLeftPivot,
            RightFingers = rf,
            LeftFingers = lf,
            BladeDeg = frame.BladeDeg,
            RearDeg = frame.RearDeg,
            LatchDeg = frame.LatchDeg,
            SupportArmLowered = hideLeft,
            RightEulerDeg = QuaternionToEulerDeg(rQuat),
            LeftEulerDeg = QuaternionToEulerDeg(lQuat),
            RightSpinDeg = QuaternionAngleDeg(spinR),
            LeftSpinDeg = QuaternionAngleDeg(spinL)
        };
    }

    public static Vector3 QuaternionToEulerDeg(Quaternion q)
    {
        q = SafeNorm(q);
        // Exact PBInspect.dll (0x10014E30 + 0x100139E0) row-major D3DX YXZ extraction:
        //   pitch = -asin(M32), yaw = atan2(M31, M33), roll = atan2(M12, M22)
        var m = Matrix4x4.CreateFromQuaternion(q);
        float pitch = -MathF.Asin(Math.Clamp(m.M32, -1f, 1f));
        float yaw = MathF.Atan2(m.M31, m.M33);
        float roll = MathF.Atan2(m.M12, m.M22);
        const float rad2Deg = 180f / MathF.PI;
        return new Vector3(pitch * rad2Deg, yaw * rad2Deg, roll * rad2Deg);
    }

    public static Quaternion EulerDegToQuaternion(float pitchDeg, float yawDeg, float rollDeg)
    {
        const float deg2Rad = MathF.PI / 180f;
        return SafeNorm(Quaternion.CreateFromYawPitchRoll(yawDeg * deg2Rad, pitchDeg * deg2Rad, rollDeg * deg2Rad));
    }

    private static float SoftClamp(float value, float limit, float maxVal)
    {
        float abs = MathF.Abs(value);
        if (abs <= limit || maxVal <= limit) return value;
        float span = maxVal - limit;
        float clamped = limit + span * MathF.Tanh((abs - limit) / span);
        return MathF.CopySign(clamped, value);
    }

    public static float QuaternionAngleDeg(Quaternion q)
    {
        q = SafeNorm(q);
        float w = Math.Clamp(MathF.Abs(q.W), 0f, 1f);
        return 2f * MathF.Acos(w) * (180f / MathF.PI);
    }

    private static Quaternion ClampQuaternionAngle(Quaternion q, float maxDeg)
    {
        q = SafeNorm(q);
        if (q.W < 0f) q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
        float angleDeg = 2f * MathF.Acos(Math.Clamp(q.W, 0f, 1f)) * (180f / MathF.PI);
        if (angleDeg <= maxDeg || angleDeg < 1e-4f) return q;
        return PbAnimFile.ScaleQuaternion(q, maxDeg / angleDeg);
    }

    private static Quaternion SafeNorm(Quaternion q)
    {
        float ls = q.LengthSquared();
        if (float.IsNaN(ls) || float.IsInfinity(ls) || ls < 1e-8f) return Quaternion.Identity;
        return Quaternion.Normalize(q);
    }

    private static float ClampAxis(float v, float min, float max) =>
        min < max ? Math.Clamp(v, min, max) : v;
}

public sealed class PbInspectIniConfig
{
    public string InspectKey { get; set; } = "V";
    public string CycleStyleKey { get; set; } = "N";
    public string MagazineCheckKey { get; set; } = "J";
    public bool LowerSupportArm { get; set; }
    public bool AllowWhileMoving { get; set; } = true;
    public bool UseCS2Clips { get; set; } = true;
    public bool EnableWeaponSpin { get; set; } = true;
    public float SpeedScale { get; set; } = 1.0f;
    public float IntensityScale { get; set; } = 1.0f;
    public bool InvertPitch { get; set; }
    public bool InvertYaw { get; set; }
    public bool InvertRoll { get; set; }
    public bool DebugLog { get; set; } = true;
    public bool DebugTelemetry { get; set; }

    public static PbInspectIniConfig Load(string path)
    {
        var cfg = new PbInspectIniConfig();
        if (!File.Exists(path)) return cfg;

        foreach (string rawLine in File.ReadAllLines(path))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#') || line.StartsWith('['))
                continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string val = line[(eq + 1)..].Trim();

            switch (key)
            {
                case "InspectKey": cfg.InspectKey = val; break;
                case "CycleStyleKey": cfg.CycleStyleKey = val; break;
                case "MagazineCheckKey": cfg.MagazineCheckKey = val; break;
                case "LowerSupportArm": cfg.LowerSupportArm = val == "1"; break;
                case "AllowWhileMoving": cfg.AllowWhileMoving = val == "1"; break;
                case "UseCS2Clips": cfg.UseCS2Clips = val == "1"; break;
                case "EnableWeaponSpin": cfg.EnableWeaponSpin = val == "1"; break;
                case "SpeedScale":
                    if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float sp))
                        cfg.SpeedScale = Math.Clamp(sp, 0.25f, 3.0f);
                    break;
                case "IntensityScale":
                    if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float it))
                        cfg.IntensityScale = Math.Clamp(it, 0.20f, 2.0f);
                    break;
                case "InvertPitch": cfg.InvertPitch = val == "1"; break;
                case "InvertYaw": cfg.InvertYaw = val == "1"; break;
                case "InvertRoll": cfg.InvertRoll = val == "1"; break;
                case "DebugLog": cfg.DebugLog = val == "1"; break;
                case "DebugTelemetry": cfg.DebugTelemetry = val == "1"; break;
            }
        }
        return cfg;
    }

    public void Save(string path)
    {
        if (File.Exists(path))
        {
            string bak = path + ".bak";
            if (!File.Exists(bak)) File.Copy(path, bak, overwrite: false);
        }

        var sb = new StringBuilder();
        sb.AppendLine("[PBInspect]");
        sb.AppendLine($"InspectKey={InspectKey}");
        sb.AppendLine($"CycleStyleKey={CycleStyleKey}");
        sb.AppendLine($"LowerSupportArm={(LowerSupportArm ? 1 : 0)}");
        sb.AppendLine($"MagazineCheckKey={MagazineCheckKey}");
        sb.AppendLine($"AllowWhileMoving={(AllowWhileMoving ? 1 : 0)}");
        sb.AppendLine($"UseCS2Clips={(UseCS2Clips ? 1 : 0)}");
        sb.AppendLine($"EnableWeaponSpin={(EnableWeaponSpin ? 1 : 0)}");
        sb.AppendLine($"SpeedScale={SpeedScale.ToString("0.00", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"IntensityScale={IntensityScale.ToString("0.00", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"InvertPitch={(InvertPitch ? 1 : 0)}");
        sb.AppendLine($"InvertYaw={(InvertYaw ? 1 : 0)}");
        sb.AppendLine($"InvertRoll={(InvertRoll ? 1 : 0)}");
        sb.AppendLine($"DebugLog={(DebugLog ? 1 : 0)}");
        sb.AppendLine($"DebugTelemetry={(DebugTelemetry ? 1 : 0)}");

        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }
}
