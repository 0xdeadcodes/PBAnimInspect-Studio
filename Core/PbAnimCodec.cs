using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PBAnimStudio.Core;

[Flags]
public enum PbAnimClipFlags : byte
{
    None = 0,
    DualSync = 1 << 0,
    ButterflyHinge = 1 << 1
}

/// <summary>
/// Byte-exact representation of one 136-byte PANM v2 animation frame.
/// Offsets verified against PBInspect.dll (0x1001813E) and cs2_inspect.pbanim:
///   +0x00 RightQuat(16B), +0x10 RightPos(12B),
///   +0x1C LeftQuat(16B),  +0x2C LeftPos(12B),
///   +0x38 GripWeight(4B),
///   +0x3C SpinRightQuat(16B), +0x4C SpinRightPivot(12B),
///   +0x58 SpinLeftQuat(16B),  +0x68 SpinLeftPivot(12B),
///   +0x74 RightFingers(5 x sbyte), +0x79 LeftFingers(5 x sbyte), +0x7E Pad0(2B),
///   +0x80 ButterflyHingesDegX10(3 x short: Blade, Rear, Latch), +0x86 Pad1(2B).
/// </summary>
public sealed class PbAnimFrame
{
    public const int ByteSize = 136;

    public Quaternion RightQuat { get; set; } = Quaternion.Identity;
    public Vector3 RightPos { get; set; }
    public Quaternion LeftQuat { get; set; } = Quaternion.Identity;
    public Vector3 LeftPos { get; set; }
    public float GripWeight { get; set; }
    public Quaternion SpinRightQuat { get; set; } = Quaternion.Identity;
    public Vector3 SpinRightPivot { get; set; }
    public Quaternion SpinLeftQuat { get; set; } = Quaternion.Identity;
    public Vector3 SpinLeftPivot { get; set; }
    public sbyte[] RightFingers { get; set; } = new sbyte[5];
    public sbyte[] LeftFingers { get; set; } = new sbyte[5];
    public ushort Pad0 { get; set; }
    public short BladeHingeX10 { get; set; }
    public short RearHingeX10 { get; set; }
    public short LatchHingeX10 { get; set; }
    public ushort Pad1 { get; set; }

    public float BladeDeg
    {
        get => BladeHingeX10 * 0.1f;
        set => BladeHingeX10 = (short)Math.Clamp(MathF.Round(value * 10f), short.MinValue, short.MaxValue);
    }

    public float RearDeg
    {
        get => RearHingeX10 * 0.1f;
        set => RearHingeX10 = (short)Math.Clamp(MathF.Round(value * 10f), short.MinValue, short.MaxValue);
    }

    public float LatchDeg
    {
        get => LatchHingeX10 * 0.1f;
        set => LatchHingeX10 = (short)Math.Clamp(MathF.Round(value * 10f), short.MinValue, short.MaxValue);
    }

    public PbAnimFrame Clone() => new()
    {
        RightQuat = RightQuat,
        RightPos = RightPos,
        LeftQuat = LeftQuat,
        LeftPos = LeftPos,
        GripWeight = GripWeight,
        SpinRightQuat = SpinRightQuat,
        SpinRightPivot = SpinRightPivot,
        SpinLeftQuat = SpinLeftQuat,
        SpinLeftPivot = SpinLeftPivot,
        RightFingers = (sbyte[])RightFingers.Clone(),
        LeftFingers = (sbyte[])LeftFingers.Clone(),
        Pad0 = Pad0,
        BladeHingeX10 = BladeHingeX10,
        RearHingeX10 = RearHingeX10,
        LatchHingeX10 = LatchHingeX10,
        Pad1 = Pad1
    };

    public static PbAnimFrame Lerp(PbAnimFrame a, PbAnimFrame b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        var rf = new sbyte[5];
        var lf = new sbyte[5];
        for (int i = 0; i < 5; i++)
        {
            rf[i] = (sbyte)Math.Clamp(MathF.Round(a.RightFingers[i] + (b.RightFingers[i] - a.RightFingers[i]) * t), -128, 127);
            lf[i] = (sbyte)Math.Clamp(MathF.Round(a.LeftFingers[i] + (b.LeftFingers[i] - a.LeftFingers[i]) * t), -128, 127);
        }
        return new PbAnimFrame
        {
            RightQuat = SafeSlerp(a.RightQuat, b.RightQuat, t),
            RightPos = Vector3.Lerp(a.RightPos, b.RightPos, t),
            LeftQuat = SafeSlerp(a.LeftQuat, b.LeftQuat, t),
            LeftPos = Vector3.Lerp(a.LeftPos, b.LeftPos, t),
            GripWeight = a.GripWeight + (b.GripWeight - a.GripWeight) * t,
            SpinRightQuat = SafeSlerp(a.SpinRightQuat, b.SpinRightQuat, t),
            SpinRightPivot = Vector3.Lerp(a.SpinRightPivot, b.SpinRightPivot, t),
            SpinLeftQuat = SafeSlerp(a.SpinLeftQuat, b.SpinLeftQuat, t),
            SpinLeftPivot = Vector3.Lerp(a.SpinLeftPivot, b.SpinLeftPivot, t),
            RightFingers = rf,
            LeftFingers = lf,
            BladeHingeX10 = (short)MathF.Round(a.BladeHingeX10 + (b.BladeHingeX10 - a.BladeHingeX10) * t),
            RearHingeX10 = (short)MathF.Round(a.RearHingeX10 + (b.RearHingeX10 - a.RearHingeX10) * t),
            LatchHingeX10 = (short)MathF.Round(a.LatchHingeX10 + (b.LatchHingeX10 - a.LatchHingeX10) * t)
        };
    }

    public static Quaternion SafeSlerp(Quaternion a, Quaternion b, float t)
    {
        if (a.LengthSquared() < 1e-8f) a = Quaternion.Identity;
        else a = Quaternion.Normalize(a);
        if (b.LengthSquared() < 1e-8f) b = Quaternion.Identity;
        else b = Quaternion.Normalize(b);
        return Quaternion.Slerp(a, b, t);
    }
}

/// <summary>
/// One clip entry from the 88-byte PANM v2 TOC plus its owned frames.
/// </summary>
public sealed class PbAnimClip
{
    public const int TocEntrySize = 88;
    public const int NameFieldBytes = 64;

    public string Name { get; set; } = "New Clip";
    public byte Category { get; set; }
    public bool IsRare { get; set; }
    public bool TwoHanded { get; set; }
    public PbAnimClipFlags Flags { get; set; }
    public float Duration { get; set; } = 3.0f;
    public float LoopStart { get; set; } = 0.2f;
    public float LoopEnd { get; set; } = 0.7f;
    public List<PbAnimFrame> Frames { get; set; } = new();

    public bool DualSync
    {
        get => (Flags & PbAnimClipFlags.DualSync) != 0;
        set => Flags = value ? (Flags | PbAnimClipFlags.DualSync) : (Flags & ~PbAnimClipFlags.DualSync);
    }

    public bool ButterflyHinge
    {
        get => (Flags & PbAnimClipFlags.ButterflyHinge) != 0;
        set => Flags = value ? (Flags | PbAnimClipFlags.ButterflyHinge) : (Flags & ~PbAnimClipFlags.ButterflyHinge);
    }

    public int FrameCount => Frames.Count;

    public PbAnimClip Clone(string? newName = null)
    {
        var copy = new PbAnimClip
        {
            Name = newName ?? Name,
            Category = Category,
            IsRare = IsRare,
            TwoHanded = TwoHanded,
            Flags = Flags,
            Duration = Duration,
            LoopStart = LoopStart,
            LoopEnd = LoopEnd,
            Frames = new List<PbAnimFrame>(Frames.Count)
        };
        foreach (var f in Frames) copy.Frames.Add(f.Clone());
        return copy;
    }

    public PbAnimFrame SampleAtNormalized(float normTime)
    {
        if (Frames.Count == 0) return new PbAnimFrame();
        if (Frames.Count == 1) return Frames[0].Clone();
        float fIdx = Math.Clamp(normTime, 0f, 1f) * (Frames.Count - 1);
        int i0 = (int)MathF.Floor(fIdx);
        int i1 = Math.Min(i0 + 1, Frames.Count - 1);
        float frac = fIdx - i0;
        return PbAnimFrame.Lerp(Frames[i0], Frames[i1], frac);
    }
}

public sealed class PbAnimValidationIssue
{
    public string Severity { get; init; } = "WARN";
    public int ClipIndex { get; init; }
    public string ClipName { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}

public sealed class PbAnimFile
{
    public const uint MagicPanm = 0x4D4E4150; // "PANM"
    public const uint FormatVersion = 2;
    public const int MaxClips = 1024;
    public const int MaxTotalFrames = 500_000;

    public List<PbAnimClip> Clips { get; set; } = new();
    public string SourcePath { get; set; } = string.Empty;

    public int TotalFrames => Clips.Sum(c => c.Frames.Count);

    public static PbAnimFile Load(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        var file = Parse(bytes);
        file.SourcePath = path;
        return file;
    }

    public static PbAnimFile Parse(byte[] bytes)
    {
        if (bytes.Length < 16)
            throw new InvalidDataException("File terlalu kecil untuk header PANM v2.");

        using var ms = new MemoryStream(bytes, writable: false);
        using var br = new BinaryReader(ms, Encoding.ASCII);

        uint magic = br.ReadUInt32();
        uint ver = br.ReadUInt32();
        uint clipCount = br.ReadUInt32();
        uint totalFrames = br.ReadUInt32();

        if (magic != MagicPanm)
            throw new InvalidDataException($"Magic tidak valid: 0x{magic:X8} (diharapkan PANM).");
        if (ver != FormatVersion)
            throw new InvalidDataException($"Versi PANM tidak didukung: {ver} (diharapkan 2).");
        if (clipCount == 0 || clipCount > MaxClips)
            throw new InvalidDataException($"Jumlah klip di luar batas PBInspect.dll: {clipCount} (1..{MaxClips}).");
        if (totalFrames == 0 || totalFrames > MaxTotalFrames)
            throw new InvalidDataException($"Total frame di luar batas PBInspect.dll: {totalFrames} (1..{MaxTotalFrames}).");

        long expectedLen = 16L + clipCount * PbAnimClip.TocEntrySize + (long)totalFrames * PbAnimFrame.ByteSize;
        if (bytes.Length < expectedLen)
            throw new InvalidDataException($"Ukuran file terpotong: {bytes.Length}B < {expectedLen}B.");

        var toc = new List<(PbAnimClip clip, uint frameCount, uint startFrame)>((int)clipCount);
        for (int i = 0; i < clipCount; i++)
        {
            byte[] nameBuf = br.ReadBytes(PbAnimClip.NameFieldBytes);
            int nul = Array.IndexOf(nameBuf, (byte)0);
            string name = Encoding.ASCII.GetString(nameBuf, 0, nul >= 0 ? nul : nameBuf.Length);
            byte cat = br.ReadByte();
            byte isRare = br.ReadByte();
            byte twoHanded = br.ReadByte();
            byte flags = br.ReadByte();
            float duration = br.ReadSingle();
            float loopStart = br.ReadSingle();
            float loopEnd = br.ReadSingle();
            uint fc = br.ReadUInt32();
            uint sf = br.ReadUInt32();

            var clip = new PbAnimClip
            {
                Name = name,
                Category = cat,
                IsRare = isRare != 0,
                TwoHanded = twoHanded != 0,
                Flags = (PbAnimClipFlags)flags,
                Duration = duration,
                LoopStart = loopStart,
                LoopEnd = loopEnd,
                Frames = new List<PbAnimFrame>((int)fc)
            };
            toc.Add((clip, fc, sf));
        }

        long framesBase = ms.Position;
        var file = new PbAnimFile();
        foreach (var (clip, fc, sf) in toc)
        {
            if ((long)sf + fc > totalFrames)
                throw new InvalidDataException($"Klip '{clip.Name}' melampaui batas frame ({sf}+{fc} > {totalFrames}).");

            ms.Position = framesBase + (long)sf * PbAnimFrame.ByteSize;
            for (int f = 0; f < fc; f++)
            {
                var fr = new PbAnimFrame
                {
                    RightQuat = new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
                    RightPos = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
                    LeftQuat = new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
                    LeftPos = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
                    GripWeight = br.ReadSingle(),
                    SpinRightQuat = new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
                    SpinRightPivot = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
                    SpinLeftQuat = new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
                    SpinLeftPivot = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle())
                };
                for (int k = 0; k < 5; k++) fr.RightFingers[k] = br.ReadSByte();
                for (int k = 0; k < 5; k++) fr.LeftFingers[k] = br.ReadSByte();
                fr.Pad0 = br.ReadUInt16();
                fr.BladeHingeX10 = br.ReadInt16();
                fr.RearHingeX10 = br.ReadInt16();
                fr.LatchHingeX10 = br.ReadInt16();
                fr.Pad1 = br.ReadUInt16();
                clip.Frames.Add(fr);
            }
            file.Clips.Add(clip);
        }
        return file;
    }

    public byte[] Serialize()
    {
        int totalFrames = TotalFrames;
        if (Clips.Count == 0 || Clips.Count > MaxClips)
            throw new InvalidOperationException($"Jumlah klip harus antara 1..{MaxClips}.");
        if (totalFrames == 0 || totalFrames > MaxTotalFrames)
            throw new InvalidOperationException($"Total frame harus antara 1..{MaxTotalFrames}.");

        using var ms = new MemoryStream(16 + Clips.Count * PbAnimClip.TocEntrySize + totalFrames * PbAnimFrame.ByteSize);
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

        bw.Write(MagicPanm);
        bw.Write(FormatVersion);
        bw.Write((uint)Clips.Count);
        bw.Write((uint)totalFrames);

        uint cursor = 0;
        foreach (var clip in Clips)
        {
            byte[] nameBuf = new byte[PbAnimClip.NameFieldBytes];
            byte[] ascii = Encoding.ASCII.GetBytes(clip.Name ?? "Unnamed");
            int copyLen = Math.Min(ascii.Length, PbAnimClip.NameFieldBytes - 1);
            Array.Copy(ascii, nameBuf, copyLen);
            bw.Write(nameBuf);

            bw.Write(clip.Category);
            bw.Write((byte)(clip.IsRare ? 1 : 0));
            bw.Write((byte)(clip.TwoHanded ? 1 : 0));
            bw.Write((byte)clip.Flags);
            bw.Write(clip.Duration);
            bw.Write(clip.LoopStart);
            bw.Write(clip.LoopEnd);
            bw.Write((uint)clip.Frames.Count);
            bw.Write(cursor);
            cursor += (uint)clip.Frames.Count;
        }

        foreach (var clip in Clips)
        {
            foreach (var fr in clip.Frames)
            {
                bw.Write(fr.RightQuat.X); bw.Write(fr.RightQuat.Y); bw.Write(fr.RightQuat.Z); bw.Write(fr.RightQuat.W);
                bw.Write(fr.RightPos.X); bw.Write(fr.RightPos.Y); bw.Write(fr.RightPos.Z);
                bw.Write(fr.LeftQuat.X); bw.Write(fr.LeftQuat.Y); bw.Write(fr.LeftQuat.Z); bw.Write(fr.LeftQuat.W);
                bw.Write(fr.LeftPos.X); bw.Write(fr.LeftPos.Y); bw.Write(fr.LeftPos.Z);
                bw.Write(fr.GripWeight);
                bw.Write(fr.SpinRightQuat.X); bw.Write(fr.SpinRightQuat.Y); bw.Write(fr.SpinRightQuat.Z); bw.Write(fr.SpinRightQuat.W);
                bw.Write(fr.SpinRightPivot.X); bw.Write(fr.SpinRightPivot.Y); bw.Write(fr.SpinRightPivot.Z);
                bw.Write(fr.SpinLeftQuat.X); bw.Write(fr.SpinLeftQuat.Y); bw.Write(fr.SpinLeftQuat.Z); bw.Write(fr.SpinLeftQuat.W);
                bw.Write(fr.SpinLeftPivot.X); bw.Write(fr.SpinLeftPivot.Y); bw.Write(fr.SpinLeftPivot.Z);
                for (int k = 0; k < 5; k++) bw.Write(fr.RightFingers[k]);
                for (int k = 0; k < 5; k++) bw.Write(fr.LeftFingers[k]);
                bw.Write(fr.Pad0);
                bw.Write(fr.BladeHingeX10);
                bw.Write(fr.RearHingeX10);
                bw.Write(fr.LatchHingeX10);
                bw.Write(fr.Pad1);
            }
        }
        bw.Flush();
        return ms.ToArray();
    }

    public void Save(string path, bool createBackup = true)
    {
        byte[] data = Serialize();
        if (createBackup && File.Exists(path))
        {
            string bak = path + ".bak";
            if (!File.Exists(bak)) File.Copy(path, bak, overwrite: false);
        }
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, data);
    }

    public static (bool Match, string OrigSha256, string RebuiltSha256, int ByteCount) VerifyRoundTrip(string path)
    {
        byte[] orig = File.ReadAllBytes(path);
        var parsed = Parse(orig);
        byte[] rebuilt = parsed.Serialize();
        string h1 = Convert.ToHexString(SHA256.HashData(orig));
        string h2 = Convert.ToHexString(SHA256.HashData(rebuilt));
        return (h1 == h2 && orig.Length == rebuilt.Length, h1, h2, rebuilt.Length);
    }

    public List<PbAnimValidationIssue> Validate()
    {
        var issues = new List<PbAnimValidationIssue>();
        var nameToIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < Clips.Count; i++)
        {
            var c = Clips[i];
            if (string.IsNullOrWhiteSpace(c.Name))
                issues.Add(new() { Severity = "ERROR", ClipIndex = i, ClipName = "(kosong)", Message = "Nama klip kosong (ditolak loader PBInspect.dll)." });
            if (c.Name.Length >= PbAnimClip.NameFieldBytes)
                issues.Add(new() { Severity = "ERROR", ClipIndex = i, ClipName = c.Name, Message = "Nama klip melebihi 63 karakter ASCII." });
            if (c.Category >= PbInspectCategories.Count)
                issues.Add(new() { Severity = "ERROR", ClipIndex = i, ClipName = c.Name, Message = $"Category {c.Category} di luar rentang 0..13." });
            if (c.Duration <= 0.01f)
                issues.Add(new() { Severity = "ERROR", ClipIndex = i, ClipName = c.Name, Message = $"Duration tidak valid ({c.Duration:F3}s)." });
            if (c.LoopStart < 0f || c.LoopEnd > 1f || c.LoopStart >= c.LoopEnd)
                issues.Add(new() { Severity = "WARN", ClipIndex = i, ClipName = c.Name, Message = $"LoopWindow terbalik atau di luar 0..1 ({c.LoopStart:F3}..{c.LoopEnd:F3})." });
            if (c.Frames.Count < 2)
                issues.Add(new() { Severity = "ERROR", ClipIndex = i, ClipName = c.Name, Message = $"Jumlah frame terlalu sedikit ({c.Frames.Count})." });

            if (nameToIdx.TryGetValue(c.Name, out int prev))
                issues.Add(new() { Severity = "INFO", ClipIndex = i, ClipName = c.Name, Message = $"Nama duplikat dengan klip #{prev} (Cat {Clips[prev].Category} vs Cat {c.Category})." });
            else
                nameToIdx[c.Name] = i;

            if ((c.Category == 6 || c.Category == 10) && !c.DualSync)
                issues.Add(new() { Severity = "WARN", ClipIndex = i, ClipName = c.Name, Message = "Kategori Dual tetapi flag DualSync belum aktif." });

            bool anyGrip = false;
            bool anyHinge = false;
            int badQuats = 0;
            foreach (var fr in c.Frames)
            {
                if (fr.GripWeight > 0.01f) anyGrip = true;
                if (fr.BladeHingeX10 != 0 || fr.RearHingeX10 != 0 || fr.LatchHingeX10 != 0) anyHinge = true;
                if (!IsValidUnitQuat(fr.RightQuat) || !IsValidUnitQuat(fr.LeftQuat) || !IsValidUnitQuat(fr.SpinRightQuat) || !IsValidUnitQuat(fr.SpinLeftQuat))
                    badQuats++;
            }
            if (badQuats > 0)
                issues.Add(new() { Severity = "WARN", ClipIndex = i, ClipName = c.Name, Message = $"{badQuats} frame memiliki quaternion tidak ter-normalisasi atau NaN." });
            if (c.TwoHanded && !anyGrip)
                issues.Add(new() { Severity = "INFO", ClipIndex = i, ClipName = c.Name, Message = "Flag 2-Handed aktif tetapi GripWeight=0 di seluruh frame (akan di-override oleh v5.6 Retarget)." });
            if (c.ButterflyHinge && !anyHinge)
                issues.Add(new() { Severity = "WARN", ClipIndex = i, ClipName = c.Name, Message = "Flag ButterflyHinge aktif tetapi semua sudut Blade/Rear/Latch = 0." });
        }
        return issues;
    }

    private static bool IsValidUnitQuat(Quaternion q)
    {
        float lenSq = q.LengthSquared();
        return !float.IsNaN(lenSq) && !float.IsInfinity(lenSq) && MathF.Abs(lenSq - 1f) < 0.05f;
    }

    // DSP frame transformation matching PBAnim Studio right panel controls
    public static void ApplyDspTransform(PbAnimClip clip, float rotScale, float posScale, int fingerDelta, bool mirrorX, bool smoothEaseInOut)
    {
        int n = clip.Frames.Count;
        if (n == 0) return;

        for (int i = 0; i < n; i++)
        {
            var fr = clip.Frames[i];
            float env = 1f;
            if (smoothEaseInOut && n > 4)
            {
                float u = i / (float)(n - 1);
                float edge = MathF.Min(u, 1f - u) / 0.15f;
                float t = Math.Clamp(edge, 0f, 1f);
                env = t * t * t * (t * (6f * t - 15f) + 10f);
            }

            float rScale = 1f + (rotScale - 1f) * env;
            float pScale = 1f + (posScale - 1f) * env;

            if (MathF.Abs(rScale - 1f) > 1e-4f)
            {
                fr.RightQuat = ScaleQuaternion(fr.RightQuat, rScale);
                fr.LeftQuat = ScaleQuaternion(fr.LeftQuat, rScale);
                fr.SpinRightQuat = ScaleQuaternion(fr.SpinRightQuat, rScale);
                fr.SpinLeftQuat = ScaleQuaternion(fr.SpinLeftQuat, rScale);
            }

            if (MathF.Abs(pScale - 1f) > 1e-4f)
            {
                fr.RightPos *= pScale;
                fr.LeftPos *= pScale;
            }

            if (mirrorX)
            {
                fr.RightPos = new Vector3(-fr.RightPos.X, fr.RightPos.Y, fr.RightPos.Z);
                fr.LeftPos = new Vector3(-fr.LeftPos.X, fr.LeftPos.Y, fr.LeftPos.Z);
                fr.RightQuat = Quaternion.Normalize(new Quaternion(fr.RightQuat.X, -fr.RightQuat.Y, -fr.RightQuat.Z, fr.RightQuat.W));
                fr.LeftQuat = Quaternion.Normalize(new Quaternion(fr.LeftQuat.X, -fr.LeftQuat.Y, -fr.LeftQuat.Z, fr.LeftQuat.W));
                fr.SpinRightQuat = Quaternion.Normalize(new Quaternion(fr.SpinRightQuat.X, -fr.SpinRightQuat.Y, -fr.SpinRightQuat.Z, fr.SpinRightQuat.W));
                fr.SpinLeftQuat = Quaternion.Normalize(new Quaternion(fr.SpinLeftQuat.X, -fr.SpinLeftQuat.Y, -fr.SpinLeftQuat.Z, fr.SpinLeftQuat.W));
            }

            if (fingerDelta != 0)
            {
                int delta = (int)MathF.Round(fingerDelta * env);
                for (int k = 0; k < 5; k++)
                {
                    fr.RightFingers[k] = (sbyte)Math.Clamp(fr.RightFingers[k] + delta, -25, 85);
                    fr.LeftFingers[k] = (sbyte)Math.Clamp(fr.LeftFingers[k] + delta, -25, 85);
                }
            }
        }
    }

    public static Quaternion ScaleQuaternion(Quaternion q, float scale)
    {
        if (q.LengthSquared() < 1e-8f) return Quaternion.Identity;
        q = Quaternion.Normalize(q);
        if (q.W < 0f) q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
        float halfAngle = MathF.Acos(Math.Clamp(q.W, -1f, 1f));
        if (halfAngle < 1e-5f) return Quaternion.Identity;
        float sinHalf = MathF.Sin(halfAngle);
        float newHalf = halfAngle * scale;
        float ratio = MathF.Sin(newHalf) / sinHalf;
        return Quaternion.Normalize(new Quaternion(q.X * ratio, q.Y * ratio, q.Z * ratio, MathF.Cos(newHalf)));
    }

    public static string ExportClipJson(PbAnimClip clip)
    {
        var dto = new ClipJsonDto
        {
            Format = "pbanim_clip_v2",
            Name = clip.Name,
            Category = clip.Category,
            CategoryName = PbInspectCategories.GetName(clip.Category),
            IsRare = clip.IsRare,
            TwoHanded = clip.TwoHanded,
            DualSync = clip.DualSync,
            ButterflyHinge = clip.ButterflyHinge,
            Duration = clip.Duration,
            LoopStart = clip.LoopStart,
            LoopEnd = clip.LoopEnd,
            Frames = clip.Frames.Select(f => new FrameJsonDto
            {
                RightQuat = new[] { f.RightQuat.X, f.RightQuat.Y, f.RightQuat.Z, f.RightQuat.W },
                RightPos = new[] { f.RightPos.X, f.RightPos.Y, f.RightPos.Z },
                LeftQuat = new[] { f.LeftQuat.X, f.LeftQuat.Y, f.LeftQuat.Z, f.LeftQuat.W },
                LeftPos = new[] { f.LeftPos.X, f.LeftPos.Y, f.LeftPos.Z },
                GripWeight = f.GripWeight,
                SpinRightQuat = new[] { f.SpinRightQuat.X, f.SpinRightQuat.Y, f.SpinRightQuat.Z, f.SpinRightQuat.W },
                SpinRightPivot = new[] { f.SpinRightPivot.X, f.SpinRightPivot.Y, f.SpinRightPivot.Z },
                SpinLeftQuat = new[] { f.SpinLeftQuat.X, f.SpinLeftQuat.Y, f.SpinLeftQuat.Z, f.SpinLeftQuat.W },
                SpinLeftPivot = new[] { f.SpinLeftPivot.X, f.SpinLeftPivot.Y, f.SpinLeftPivot.Z },
                RightFingers = f.RightFingers.Select(x => (int)x).ToArray(),
                LeftFingers = f.LeftFingers.Select(x => (int)x).ToArray(),
                BladeDeg = f.BladeDeg,
                RearDeg = f.RearDeg,
                LatchDeg = f.LatchDeg
            }).ToList()
        };
        return JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
    }

    public static PbAnimClip ImportClipJson(string json)
    {
        var dto = JsonSerializer.Deserialize<ClipJsonDto>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("JSON klip kosong atau tidak valid.");
        var clip = new PbAnimClip
        {
            Name = string.IsNullOrWhiteSpace(dto.Name) ? "Imported Clip" : dto.Name.Trim(),
            Category = (byte)Math.Clamp(dto.Category, 0, PbInspectCategories.Count - 1),
            IsRare = dto.IsRare,
            TwoHanded = dto.TwoHanded,
            DualSync = dto.DualSync,
            ButterflyHinge = dto.ButterflyHinge,
            Duration = dto.Duration > 0.05f ? dto.Duration : 3.0f,
            LoopStart = Math.Clamp(dto.LoopStart, 0f, 0.99f),
            LoopEnd = Math.Clamp(dto.LoopEnd, 0.01f, 1f)
        };
        if (dto.Frames != null)
        {
            foreach (var f in dto.Frames)
            {
                var fr = new PbAnimFrame
                {
                    RightQuat = ArrToQuat(f.RightQuat),
                    RightPos = ArrToVec(f.RightPos),
                    LeftQuat = ArrToQuat(f.LeftQuat),
                    LeftPos = ArrToVec(f.LeftPos),
                    GripWeight = f.GripWeight,
                    SpinRightQuat = ArrToQuat(f.SpinRightQuat),
                    SpinRightPivot = ArrToVec(f.SpinRightPivot),
                    SpinLeftQuat = ArrToQuat(f.SpinLeftQuat),
                    SpinLeftPivot = ArrToVec(f.SpinLeftPivot),
                    BladeDeg = f.BladeDeg,
                    RearDeg = f.RearDeg,
                    LatchDeg = f.LatchDeg
                };
                if (f.RightFingers != null)
                    for (int k = 0; k < Math.Min(5, f.RightFingers.Length); k++)
                        fr.RightFingers[k] = (sbyte)Math.Clamp(f.RightFingers[k], -128, 127);
                if (f.LeftFingers != null)
                    for (int k = 0; k < Math.Min(5, f.LeftFingers.Length); k++)
                        fr.LeftFingers[k] = (sbyte)Math.Clamp(f.LeftFingers[k], -128, 127);
                clip.Frames.Add(fr);
            }
        }
        if (clip.Frames.Count == 0) clip.Frames.Add(new PbAnimFrame());
        return clip;
    }

    private static Quaternion ArrToQuat(float[]? a) =>
        a != null && a.Length >= 4 ? Quaternion.Normalize(new Quaternion(a[0], a[1], a[2], a[3])) : Quaternion.Identity;

    private static Vector3 ArrToVec(float[]? a) =>
        a != null && a.Length >= 3 ? new Vector3(a[0], a[1], a[2]) : Vector3.Zero;

    private sealed class ClipJsonDto
    {
        public string Format { get; set; } = "pbanim_clip_v2";
        public string Name { get; set; } = string.Empty;
        public int Category { get; set; }
        public string CategoryName { get; set; } = string.Empty;
        public bool IsRare { get; set; }
        public bool TwoHanded { get; set; }
        public bool DualSync { get; set; }
        public bool ButterflyHinge { get; set; }
        public float Duration { get; set; }
        public float LoopStart { get; set; }
        public float LoopEnd { get; set; }
        public List<FrameJsonDto> Frames { get; set; } = new();
    }

    private sealed class FrameJsonDto
    {
        public float[]? RightQuat { get; set; }
        public float[]? RightPos { get; set; }
        public float[]? LeftQuat { get; set; }
        public float[]? LeftPos { get; set; }
        public float GripWeight { get; set; }
        public float[]? SpinRightQuat { get; set; }
        public float[]? SpinRightPivot { get; set; }
        public float[]? SpinLeftQuat { get; set; }
        public float[]? SpinLeftPivot { get; set; }
        public int[]? RightFingers { get; set; }
        public int[]? LeftFingers { get; set; }
        public float BladeDeg { get; set; }
        public float RearDeg { get; set; }
        public float LatchDeg { get; set; }
    }
}
