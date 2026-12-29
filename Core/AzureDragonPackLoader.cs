using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PBAnimStudio.Core;

public sealed class WavClipInfo
{
    public string Name { get; set; } = string.Empty;
    public ushort AudioFormat { get; set; }
    public ushort Channels { get; set; }
    public uint SampleRate { get; set; }
    public uint ByteRate { get; set; }
    public ushort BlockAlign { get; set; }
    public ushort BitsPerSample { get; set; }
    public int DataOffset { get; set; }
    public int DataSize { get; set; }
    public float DurationSeconds => ByteRate > 0 ? (float)DataSize / ByteRate : 0f;
    public byte[] Pcm16Data { get; set; } = Array.Empty<byte>();
}

public sealed class WavAudioPlayer : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(out IntPtr hWaveOut, uint uDeviceID, ref WAVEFORMATEX lpFormat, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);
    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(IntPtr hWaveOut, ref WAVEHDR lpWaveOutHdr, int uSize);
    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(IntPtr hWaveOut, ref WAVEHDR lpWaveOutHdr, int uSize);
    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(IntPtr hWaveOut, ref WAVEHDR lpWaveOutHdr, int uSize);
    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr hWaveOut);
    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr hWaveOut);
    [DllImport("winmm.dll")]
    private static extern int waveOutSetVolume(IntPtr hWaveOut, uint dwVolume);

    private const uint WAVE_MAPPER = 0xFFFFFFFF;

    private readonly object _lock = new();
    private IntPtr _hWaveOut = IntPtr.Zero;
    private GCHandle _bufHandle;
    private WAVEHDR _header;
    private bool _prepared;
    private float _volume = 0.85f;
    private bool _muted;

    public WavClipInfo? CurrentClip { get; private set; }
    public bool IsPlaying { get; private set; }

    public float Volume
    {
        get => _volume;
        set { _volume = Math.Clamp(value, 0f, 1f); ApplyVolume(); }
    }

    public bool Muted
    {
        get => _muted;
        set { _muted = value; ApplyVolume(); }
    }

    public static WavClipInfo ParseWav(byte[] wavBytes, string name = "")
    {
        if (wavBytes.Length < 44 ||
            Encoding.ASCII.GetString(wavBytes, 0, 4) != "RIFF" ||
            Encoding.ASCII.GetString(wavBytes, 8, 4) != "WAVE")
            throw new InvalidDataException("Format WAV tidak valid.");

        ushort fmt = 0, ch = 0, align = 0, bps = 0;
        uint rate = 0, byteRate = 0;
        int dataOff = -1, dataSz = 0;

        int p = 12;
        while (p + 8 <= wavBytes.Length)
        {
            string cid = Encoding.ASCII.GetString(wavBytes, p, 4);
            int csz = BitConverter.ToInt32(wavBytes, p + 4);
            if (csz < 0 || p + 8 + csz > wavBytes.Length) break;
            if (cid == "fmt " && csz >= 16)
            {
                fmt = BitConverter.ToUInt16(wavBytes, p + 8);
                ch = BitConverter.ToUInt16(wavBytes, p + 10);
                rate = BitConverter.ToUInt32(wavBytes, p + 12);
                byteRate = BitConverter.ToUInt32(wavBytes, p + 16);
                align = BitConverter.ToUInt16(wavBytes, p + 20);
                bps = BitConverter.ToUInt16(wavBytes, p + 22);
            }
            else if (cid == "data")
            {
                dataOff = p + 8;
                dataSz = csz;
                break;
            }
            p += 8 + csz + (csz & 1);
        }

        if (dataOff < 0 || dataSz <= 0 || rate == 0 || ch == 0)
            throw new InvalidDataException("Chunk data WAV tidak ditemukan.");

        byte[] rawPcm = wavBytes[dataOff..(dataOff + dataSz)];
        byte[] pcm16 = bps switch
        {
            16 => rawPcm,
            8 => Convert8To16(rawPcm),
            24 => Convert24To16(rawPcm),
            _ => rawPcm
        };

        return new WavClipInfo
        {
            Name = name,
            AudioFormat = fmt,
            Channels = ch,
            SampleRate = rate,
            ByteRate = byteRate,
            BlockAlign = align,
            BitsPerSample = bps,
            DataOffset = dataOff,
            DataSize = dataSz,
            Pcm16Data = pcm16
        };
    }

    public void LoadWav(byte[] wavBytes, string name = "")
    {
        Stop();
        CurrentClip = ParseWav(wavBytes, name);
    }

    public void PlayFrom(float startSec)
    {
        lock (_lock)
        {
            if (CurrentClip == null || CurrentClip.Pcm16Data.Length == 0) return;
            StopInternal();

            uint sampleRate = CurrentClip.SampleRate;
            ushort ch = CurrentClip.Channels;
            int bytesPerFrame = Math.Max(2, ch * 2);
            int startByte = Math.Clamp((int)(Math.Max(0f, startSec) * sampleRate) * bytesPerFrame, 0, Math.Max(0, CurrentClip.Pcm16Data.Length - bytesPerFrame));
            int len = CurrentClip.Pcm16Data.Length - startByte;
            if (len <= 0) return;

            var fmt = new WAVEFORMATEX
            {
                wFormatTag = 1,
                nChannels = ch,
                nSamplesPerSec = sampleRate,
                nAvgBytesPerSec = sampleRate * (uint)bytesPerFrame,
                nBlockAlign = (ushort)bytesPerFrame,
                wBitsPerSample = 16,
                cbSize = 0
            };

            if (waveOutOpen(out _hWaveOut, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            {
                _hWaveOut = IntPtr.Zero;
                return;
            }

            byte[] slice = new byte[len];
            Buffer.BlockCopy(CurrentClip.Pcm16Data, startByte, slice, 0, len);
            _bufHandle = GCHandle.Alloc(slice, GCHandleType.Pinned);
            _header = new WAVEHDR
            {
                lpData = _bufHandle.AddrOfPinnedObject(),
                dwBufferLength = (uint)len,
                dwLoops = 0
            };

            waveOutPrepareHeader(_hWaveOut, ref _header, Marshal.SizeOf<WAVEHDR>());
            _prepared = true;
            ApplyVolume();
            waveOutWrite(_hWaveOut, ref _header, Marshal.SizeOf<WAVEHDR>());
            IsPlaying = true;
        }
    }

    public void Stop()
    {
        lock (_lock) StopInternal();
    }

    private void StopInternal()
    {
        IsPlaying = false;
        if (_hWaveOut != IntPtr.Zero)
        {
            waveOutReset(_hWaveOut);
            if (_prepared)
            {
                waveOutUnprepareHeader(_hWaveOut, ref _header, Marshal.SizeOf<WAVEHDR>());
                _prepared = false;
            }
            waveOutClose(_hWaveOut);
            _hWaveOut = IntPtr.Zero;
        }
        if (_bufHandle.IsAllocated) _bufHandle.Free();
    }

    private void ApplyVolume()
    {
        if (_hWaveOut == IntPtr.Zero) return;
        ushort v = _muted ? (ushort)0 : (ushort)(_volume * 0xFFFF);
        uint packed = ((uint)v << 16) | v;
        waveOutSetVolume(_hWaveOut, packed);
    }

    private static byte[] Convert8To16(byte[] src)
    {
        var dst = new byte[src.Length * 2];
        for (int i = 0; i < src.Length; i++)
        {
            short s = (short)((src[i] - 128) << 8);
            BitConverter.GetBytes(s).CopyTo(dst, i * 2);
        }
        return dst;
    }

    private static byte[] Convert24To16(byte[] src)
    {
        int samples = src.Length / 3;
        var dst = new byte[samples * 2];
        for (int i = 0; i < samples; i++)
        {
            int v = src[i * 3] | (src[i * 3 + 1] << 8) | ((sbyte)src[i * 3 + 2] << 16);
            short s = (short)(v >> 8);
            BitConverter.GetBytes(s).CopyTo(dst, i * 2);
        }
        return dst;
    }

    public void Dispose() => Stop();
}

public sealed class AzureDragonPartMesh
{
    public string Name { get; init; } = string.Empty;
    public Vector3[] Positions { get; init; } = Array.Empty<Vector3>();
    public Vector3[] Normals { get; init; } = Array.Empty<Vector3>();
    public Vector2[] Uvs { get; init; } = Array.Empty<Vector2>();
    public int[] Triangles { get; init; } = Array.Empty<int>();
    public bool IsDragon { get; init; }
    public bool IsMagazine { get; init; }
}

public sealed class AzureDragonAssetBundle
{
    public List<AzureDragonPartMesh> Parts { get; } = new();
    public BitmapSource? BodyDiffuse { get; set; }
    public BitmapSource? DragonDiffuse { get; set; }
    public Dictionary<string, byte[]> WavFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Extracts and decodes M4A1 Azure Dragon 3D mesh (LOD0), decrypted I3IB textures, and WAV audio
/// from Point Blank's Weapon_M4_AzureDragon.i3Pack and Sound_Weapon_AssaultRifle_M4_AzureDragon.i3Pack.
/// </summary>
public static class AzureDragonPackLoader
{
    private const int Pfn3EntrySize = 0x5C;
    private const uint FlagEncrypted = 0x08000000u;
    private const int KeyTableSize = 4096 * 3;
    private static readonly byte[] V95Base =
    {
        0x01, 0x11, 0x21, 0x31, 0x41, 0x51, 0x61, 0x71,
        0x81, 0x91, 0xA1, 0xB1, 0xC1, 0xD1, 0xE1, 0xF1
    };

    public static AzureDragonAssetBundle? Load(string packDir, string workDir)
    {
        string wpnPack = Path.Combine(packDir, "Weapon_M4_AzureDragon.i3Pack");
        if (!File.Exists(wpnPack)) return null;

        byte[]? keyTable = LoadKeyTable(workDir);
        var entries = ExtractPfn3Files(wpnPack, keyTable);
        if (entries.Count == 0) return null;

        var bundle = new AzureDragonAssetBundle();
        if (entries.TryGetValue("M4_AzureDragon_Diff.i3i", out byte[]? bodyDiff))
            bundle.BodyDiffuse = I3TextureDecoder.DecodeI3iToBitmap(bodyDiff);
        if (entries.TryGetValue("M4_AzureDragon_Dragon_Diff.i3i", out byte[]? dragonDiff))
            bundle.DragonDiffuse = I3TextureDecoder.DecodeI3iToBitmap(dragonDiff);

        if (entries.TryGetValue("M4_AzureDragon.I3S", out byte[]? i3s))
            ParseAzureLod0Meshes(i3s, bundle.Parts);

        string sndPack = Path.Combine(packDir, "Sound_Weapon_AssaultRifle_M4_AzureDragon.i3Pack");
        if (File.Exists(sndPack))
        {
            foreach (var kv in ExtractPfn3Files(sndPack, keyTable))
            {
                if (kv.Key.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                    bundle.WavFiles[kv.Key] = kv.Value;
            }
        }

        return bundle;
    }

    private static byte[]? LoadKeyTable(string workDir)
    {
        string[] candidates =
        {
            Path.Combine(AppContext.BaseDirectory, "Resources", "i3pack_keys.bin"),
            @"D:\PointBlank Lotus\Tools\I3PackStringTool\Resources\i3pack_keys.bin",
            Path.Combine(workDir, "emote_phase2", "pfn3_keytable.bin")
        };
        foreach (string c in candidates)
        {
            if (!File.Exists(c)) continue;
            byte[] b = File.ReadAllBytes(c);
            if (b.Length == KeyTableSize) return b;
        }
        return null;
    }

    private static Dictionary<string, byte[]> ExtractPfn3Files(string packPath, byte[]? keyTable)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        byte[] pb = File.ReadAllBytes(packPath);
        if (pb.Length < 64) return result;

        uint dirCnt = BitConverter.ToUInt32(pb, 32);
        ulong dirOff = BitConverter.ToUInt64(pb, 36);

        for (int n = 0; n < dirCnt; n++)
        {
            int eo = (int)dirOff + n * 28;
            if (eo + 28 > pb.Length) break;
            ulong nodeOff = BitConverter.ToUInt64(pb, eo + 12);
            ulong nodeSz = BitConverter.ToUInt64(pb, eo + 20);
            if (nodeOff + nodeSz > (ulong)pb.Length || nodeSz < 16) continue;

            byte[] node = pb[(int)nodeOff..(int)(nodeOff + nodeSz)];
            int mpos = IndexOfSignature(node, 0x98713282u);
            if (mpos < 0 || mpos + 10 > node.Length) continue;

            byte[] hdrDec = RorBuf(node.AsSpan(mpos, 8), 3);
            uint fileCnt = BitConverter.ToUInt32(hdrDec, 4);
            ushort mask16 = BitConverter.ToUInt16(node, mpos + 8);
            int tblOff = mpos + 10;
            if (tblOff + (long)fileCnt * Pfn3EntrySize > node.Length) continue;

            for (int f = 0; f < fileCnt; f++)
            {
                byte[] ent = DecryptChunk(node.AsSpan(tblOff + f * Pfn3EntrySize, Pfn3EntrySize), mask16, keyTable);
                int z = Array.IndexOf(ent, (byte)0, 0, 64);
                string fname = Encoding.ASCII.GetString(ent, 0, z >= 0 ? z : 64);
                uint attr = BitConverter.ToUInt32(ent, 64);
                uint v12 = BitConverter.ToUInt32(ent, 68);
                uint v13 = BitConverter.ToUInt32(ent, 72);
                uint v15 = BitConverter.ToUInt32(ent, 80);

                uint fsize = (v12 >> 16) | ((v13 >> 16) << 16);
                uint foff = (v15 & 0xFFFF) | ((v13 & 0xFFFF) << 16);
                if (foff + (ulong)fsize > (ulong)pb.Length) continue;

                byte[] raw = pb[(int)foff..(int)(foff + fsize)];
                byte[] dec = DecryptPayload(raw, attr, keyTable);
                result[fname] = dec;
            }
        }
        return result;
    }

    private static void ParseAzureLod0Meshes(byte[] i3s, List<AzureDragonPartMesh> parts)
    {
        if (i3s.Length < 60 || Encoding.ASCII.GetString(i3s, 0, 4) != "I3R2") return;
        ulong strOff = BitConverter.ToUInt64(i3s, 16);
        ulong strSz = BitConverter.ToUInt64(i3s, 24);
        uint objCnt = BitConverter.ToUInt32(i3s, 32);
        ulong objOff = BitConverter.ToUInt64(i3s, 36);

        string[] strs = Encoding.ASCII.GetString(i3s, (int)strOff, (int)strSz).Split("\r\n");
        var objs = new Dictionary<uint, (string cn, int off, int sz)>();
        var order = new List<(uint oid, string cn, int off, int sz)>();

        for (int i = 0; i < objCnt; i++)
        {
            int eo = (int)objOff + i * 28;
            uint tidx = BitConverter.ToUInt32(i3s, eo);
            uint oid = BitConverter.ToUInt32(i3s, eo + 4);
            int off = (int)BitConverter.ToUInt64(i3s, eo + 12);
            int sz = (int)BitConverter.ToUInt64(i3s, eo + 20);
            string cn = tidx < strs.Length ? strs[tidx] : string.Empty;
            objs[oid] = (cn, off, sz);
            order.Add((oid, cn, off, sz));
        }

        string currentGeomName = string.Empty;
        for (int i = 0; i < order.Count; i++)
        {
            var (_, cn, off, sz) = order[i];
            if (cn == "i3Geometry" && sz > 2)
            {
                byte nlen = i3s[off];
                if (off + 1 + nlen <= i3s.Length)
                    currentGeomName = Encoding.ASCII.GetString(i3s, off + 1, nlen);
            }
            else if (cn == "i3GeometryAttr" && sz >= 21 && currentGeomName.Contains("LOD0", StringComparison.OrdinalIgnoreCase))
            {
                byte primType = i3s[off + 4];
                if (primType != 4) continue;
                uint primCnt = BitConverter.ToUInt32(i3s, off + 5);
                uint startIdx = BitConverter.ToUInt32(i3s, off + 9);
                uint vaId = BitConverter.ToUInt32(i3s, off + 13);
                uint iaId = BitConverter.ToUInt32(i3s, off + 17);
                if (!objs.TryGetValue(vaId, out var va)) continue;
                objs.TryGetValue(iaId, out var ia);

                var part = ParseVaIa(i3s, va, ia, (int)primCnt, (int)startIdx, currentGeomName);
                if (part != null) parts.Add(part);
            }
        }
    }

    private static AzureDragonPartMesh? ParseVaIa(
        byte[] i3s,
        (string cn, int off, int sz) va,
        (string cn, int off, int sz) ia,
        int primCnt,
        int startIdx,
        string name)
    {
        if (va.off + 40 > i3s.Length || Encoding.ASCII.GetString(i3s, va.off, 4) != "VA30") return null;
        int vcnt = (int)BitConverter.ToUInt32(i3s, va.off + 8);
        if (vcnt <= 0 || primCnt <= 0) return null;
        int stride = (va.sz - 40) / vcnt;
        if (stride < 32) return null;

        var pos = new Vector3[vcnt];
        var nrm = new Vector3[vcnt];
        var uvs = new Vector2[vcnt];

        for (int v = 0; v < vcnt; v++)
        {
            int vo = va.off + 40 + v * stride;
            pos[v] = new Vector3(
                BitConverter.ToSingle(i3s, vo),
                BitConverter.ToSingle(i3s, vo + 4),
                BitConverter.ToSingle(i3s, vo + 8));
            nrm[v] = new Vector3(
                BitConverter.ToSingle(i3s, vo + 12),
                BitConverter.ToSingle(i3s, vo + 16),
                BitConverter.ToSingle(i3s, vo + 20));
            float u = BitConverter.ToSingle(i3s, vo + 24);
            float tv = BitConverter.ToSingle(i3s, vo + 28);
            if (float.IsNaN(u) || float.IsInfinity(u)) u = 0f;
            if (float.IsNaN(tv) || float.IsInfinity(tv)) tv = 0f;
            uvs[v] = new Vector2(u, tv);
        }

        int idxCount = primCnt * 3;
        var tris = new int[idxCount];
        bool hasIa = ia.sz >= 32 && ia.off + 32 <= i3s.Length && Encoding.ASCII.GetString(i3s, ia.off, 4) == "IIA2";
        int iaTotal = hasIa ? (int)BitConverter.ToUInt32(i3s, ia.off + 4) : 0;

        for (int i = 0; i < idxCount; i++)
        {
            int src = startIdx + i;
            int vi = hasIa && src < iaTotal ? BitConverter.ToUInt16(i3s, ia.off + 32 + src * 2) : src;
            tris[i] = vi < vcnt ? vi : 0;
        }

        return new AzureDragonPartMesh
        {
            Name = name,
            Positions = pos,
            Normals = nrm,
            Uvs = uvs,
            Triangles = tris,
            IsDragon = name.Contains("Dragon_LOD0", StringComparison.OrdinalIgnoreCase),
            IsMagazine = name.Contains("Magazine", StringComparison.OrdinalIgnoreCase)
        };
    }

    private static byte[] DecryptPayload(byte[] raw, uint attr, byte[]? keyTable)
    {
        if ((attr & FlagEncrypted) == 0 || keyTable == null) return (byte[])raw.Clone();
        ushort seed = (ushort)(attr & 0xFFFF);
        int chunkSize = seed != 0 ? 0x10000 : 2048;
        var output = new byte[raw.Length];
        int pos = 0;
        while (pos < raw.Length)
        {
            int len = Math.Min(chunkSize, raw.Length - pos);
            byte[] dec = DecryptChunk(raw.AsSpan(pos, len), seed, keyTable);
            Buffer.BlockCopy(dec, 0, output, pos, len);
            pos += len;
        }
        return output;
    }

    private static byte[] DecryptChunk(ReadOnlySpan<byte> src, ushort mask16, byte[]? keyTable)
    {
        if (mask16 == 0 || keyTable == null) return RorBuf(src, 3);
        int grp = (mask16 >> 8) & 0xFF;
        int idx = mask16 & 0xFF;
        if (grp is < 1 or > 3) return src.ToArray();

        int koff = 4096 * (grp - 1) + 16 * idx;
        ReadOnlySpan<byte> k = keyTable.AsSpan(koff, 16);
        int n = src.Length;
        byte v93 = (byte)(n & 0xFF);

        byte[] v20 = new byte[16], v21 = new byte[16], v26 = new byte[16], v31 = new byte[16], v32 = new byte[16];
        byte[] v40 = new byte[16], v41 = new byte[16], v42 = new byte[16], v47 = new byte[16], v52 = new byte[16];
        byte[] v58 = new byte[16], v65 = new byte[16], v66 = new byte[16], v68 = new byte[16], v71 = new byte[16];
        byte[] v73 = new byte[16], v80 = new byte[16], v80n = new byte[16];
        for (int c = 0; c < 16; c++)
        {
            byte b95 = V95Base[c];
            v20[c] = (byte)(b95 + 1); v21[c] = (byte)(v20[c] + 1);
            v26[c] = (byte)(v93 - v21[c]); v31[c] = (byte)(v21[c] + 1);
            v32[c] = (byte)(v31[c] + 1); v40[c] = (byte)(v32[c] + 1);
            v41[c] = (byte)(v40[c] + 1); v42[c] = (byte)(v41[c] + 1);
            v47[c] = (byte)(v42[c] + 1); v52[c] = (byte)(v47[c] + 1);
            v58[c] = (byte)(v52[c] + 1); v65[c] = (byte)(v58[c] ^ v93);
            v66[c] = (byte)(v58[c] + 1); v68[c] = (byte)(v66[c] + 1);
            v71[c] = (byte)(v68[c] + v93); v73[c] = (byte)(v68[c] + 1);
            v80[c] = (byte)(v73[c] + 1); v80n[c] = (byte)(v80[c] + 1);
        }

        byte[] output = new byte[n];
        byte[] buf = new byte[256];
        byte[] mat = new byte[256];
        byte[] dst = new byte[256];
        int pos = 0;
        while (pos < n)
        {
            int blk = Math.Min(256, n - pos);
            Array.Clear(buf);
            src.Slice(pos, blk).CopyTo(buf);

            for (int r = 0; r < 16; r++)
                for (int c = 0; c < 16; c++)
                    mat[c * 16 + r] = buf[r * 16 + c];

            for (int c = 0; c < 16; c++)
            {
                mat[0 * 16 + c] = (byte)((byte)(mat[0 * 16 + c] - k[0]) ^ V95Base[c]);
                mat[1 * 16 + c] = (byte)((byte)(mat[1 * 16 + c] - k[1] - V95Base[c]) ^ v20[c]);
                mat[2 * 16 + c] = (byte)((byte)(mat[2 * 16 + c] - k[2] + v20[c]) ^ v21[c]);
                mat[3 * 16 + c] = (byte)((byte)(mat[3 * 16 + c] - k[3] - v26[c]) ^ v31[c]);
                mat[4 * 16 + c] = (byte)((byte)(mat[4 * 16 + c] - k[4] + (byte)(v93 - v31[c])) ^ v32[c]);
                mat[5 * 16 + c] = (byte)((byte)(mat[5 * 16 + c] - k[5] - v93) ^ v40[c]);
                mat[6 * 16 + c] = (byte)((byte)(mat[6 * 16 + c] - k[6] + v93) ^ v41[c]);
                mat[7 * 16 + c] = (byte)((byte)((mat[7 * 16 + c] ^ v93) - k[7]) ^ v42[c]);
                mat[8 * 16 + c] = (byte)((byte)((mat[8 * 16 + c] ^ v42[c]) - k[8]) ^ v47[c]);
                mat[9 * 16 + c] = (byte)((byte)((mat[9 * 16 + c] ^ (byte)(v93 - v47[c])) - k[9]) ^ v52[c]);
                mat[10 * 16 + c] = (byte)((byte)(mat[10 * 16 + c] - k[10] - (byte)(v52[c] ^ v93)) ^ v58[c]);
                mat[11 * 16 + c] = (byte)((byte)(mat[11 * 16 + c] - k[11] + v65[c]) ^ v66[c]);
                mat[12 * 16 + c] = (byte)((byte)((mat[12 * 16 + c] ^ (byte)(v66[c] ^ v93)) - k[12]) ^ v68[c]);
                mat[13 * 16 + c] = (byte)((byte)(mat[13 * 16 + c] - k[13] - v71[c]) ^ v73[c]);
                mat[14 * 16 + c] = (byte)((byte)(mat[14 * 16 + c] - k[14] + (byte)(v73[c] + v93)) ^ v80[c]);
                mat[15 * 16 + c] = (byte)((byte)(((byte)(v80[c] + v93) ^ mat[15 * 16 + c]) - k[15]) ^ v80n[c]);
            }

            for (int r = 0; r < 16; r++)
                for (int c = 0; c < 16; c++)
                    dst[r * 16 + c] = mat[c * 16 + r];

            Buffer.BlockCopy(dst, 0, output, pos, blk);
            pos += blk;
        }
        return output;
    }

    private static byte[] RorBuf(ReadOnlySpan<byte> src, int shift)
    {
        int n = src.Length;
        if (n == 0) return Array.Empty<byte>();
        byte[] dst = new byte[n];
        byte last = src[n - 1];
        int inv = 8 - shift;
        for (int i = n - 1; i > 0; i--)
            dst[i] = (byte)((src[i] >> shift) | (src[i - 1] << inv));
        dst[0] = (byte)((src[0] >> shift) | (last << inv));
        return dst;
    }

    private static int IndexOfSignature(byte[] buf, uint sig)
    {
        byte[] pat = BitConverter.GetBytes(sig);
        for (int i = 0; i <= buf.Length - 4; i++)
            if (buf[i] == pat[0] && buf[i + 1] == pat[1] && buf[i + 2] == pat[2] && buf[i + 3] == pat[3])
                return i;
        return -1;
    }
}
