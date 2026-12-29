using System.IO;
using System.Numerics;
using System.Text;

namespace PBAnimStudio.Core;

public sealed class PbBoneNode
{
    public int Index { get; init; }
    public string Name { get; init; } = string.Empty;
    public int Parent { get; init; }
    public Matrix4x4 LocalMatrix { get; init; }
    public Matrix4x4 WorldMatrix { get; init; }
}

public sealed class WeaponBoneReport
{
    public string FileName { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public int BoneCount { get; init; }
    public string[] BoneNames { get; init; } = Array.Empty<string>();
    public string MagazineBone { get; init; } = string.Empty;
    public string HandleBone { get; init; } = string.Empty;
    public bool IsButterfly { get; init; }
    public bool IsBowOrCrossbow { get; init; }
    public bool HasRawBma2 { get; init; }
    public string MagCheckStatus => !string.IsNullOrEmpty(MagazineBone) ? $"OK ({MagazineBone})" : "No Mag Bone";
}

public sealed class Apf3ClipSummary
{
    public string PackName { get; init; } = string.Empty;
    public string PackPath { get; init; } = string.Empty;
    public string ClipName { get; init; } = string.Empty;
    public int TrackCount { get; init; }
    public float Duration { get; init; }
}

/// <summary>
/// Loads Point Blank 3.123 1PV skeletons (56-bone BMA2), scans Weapon_*.i3Pack bone hierarchies
/// (handling Zepetto's 5 magazine naming conventions including 'MagazineAnimatonDummy'), and lists APF3 packs.
/// </summary>
public static class PbClientAssetLoader
{
    private static readonly string[] MagazineBonePatterns =
    {
        "MagazineAnimatonDummy", // Original Zepetto typo (AUG, P90, Kriss)
        "MagazineAnimationDummy",
        "MagazineAniDummy",
        "Ani_Magazine",
        "Anim_Bone_Magazine",
        "Vol_Magazine_Dummy"
    };

    private static readonly string[] HandleBonePatterns =
    {
        "HandleAnimationDummy",
        "HandleAnimationDummy01",
        "HandleAniDummy",
        "Ani_BoltHandle",
        "Ani_Bolt",
        "Anim_Bone_Handle",
        "Handle_Dummy"
    };

    public static List<PbBoneNode> LoadSkeletonFromCharaPack(string packPath, int preferredBoneCount = 56)
    {
        if (!File.Exists(packPath)) return new List<PbBoneNode>();
        byte[] data = File.ReadAllBytes(packPath);
        int bestOff = -1;
        int bestCnt = 0;

        for (int i = 0; i <= data.Length - 0x30; i++)
        {
            if (data[i] != 'B' || data[i + 1] != 'M' || data[i + 2] != 'A' || data[i + 3] != '2')
                continue;
            uint cnt = BitConverter.ToUInt32(data, i + 4);
            if (cnt == 0 || cnt > 200) continue;
            if (i + 0x30L + cnt * 128L > data.Length) continue;

            if (cnt == preferredBoneCount)
            {
                bestOff = i;
                bestCnt = (int)cnt;
                break;
            }
            if (cnt > bestCnt)
            {
                bestOff = i;
                bestCnt = (int)cnt;
            }
        }

        if (bestOff < 0) return new List<PbBoneNode>();
        return ParseBma2(data, bestOff, bestCnt);
    }

    public static List<WeaponBoneReport> ScanWeaponPacks(string packDir, string filter = "", int maxResults = 300)
    {
        var results = new List<WeaponBoneReport>();
        if (!Directory.Exists(packDir)) return results;

        var files = Directory.EnumerateFiles(packDir, "Weapon_*.i3Pack")
            .Where(f => !Path.GetFileName(f).Equals("Weapon_Weapon.i3Pack", StringComparison.OrdinalIgnoreCase) &&
                        !Path.GetFileName(f).Equals("Weapon_WeaponAnimPack.i3Pack", StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(filter))
        {
            string q = filter.Trim();
            files = files.Where(f => Path.GetFileName(f).Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        foreach (string path in files.OrderBy(Path.GetFileName).Take(maxResults))
        {
            results.Add(InspectWeaponPack(path));
        }
        return results;
    }

    public static WeaponBoneReport InspectWeaponPack(string path)
    {
        string fname = Path.GetFileName(path);
        byte[] data = File.ReadAllBytes(path);
        var boneNames = Array.Empty<string>();
        bool hasBma2 = false;

        int pos = 0;
        while (pos <= data.Length - 0x30)
        {
            int idx = FindAscii(data, "BMA2", pos);
            if (idx < 0) break;
            uint cnt = BitConverter.ToUInt32(data, idx + 4);
            if (cnt is >= 1 and <= 64 && idx + 0x30L + cnt * 128L <= data.Length)
            {
                var names = new string[cnt];
                for (int k = 0; k < cnt; k++)
                {
                    int eo = idx + 0x30 + k * 128;
                    int z = Array.IndexOf(data, (byte)0, eo, 32);
                    names[k] = Encoding.ASCII.GetString(data, eo, z >= 0 ? z - eo : 32);
                }
                boneNames = names;
                hasBma2 = true;
                break;
            }
            pos = idx + 4;
        }

        string mag = boneNames.FirstOrDefault(n => MagazineBonePatterns.Any(p => n.Equals(p, StringComparison.OrdinalIgnoreCase)))
                     ?? boneNames.FirstOrDefault(n => n.Contains("Magaz", StringComparison.OrdinalIgnoreCase))
                     ?? string.Empty;

        string handle = boneNames.FirstOrDefault(n => HandleBonePatterns.Any(p => n.Equals(p, StringComparison.OrdinalIgnoreCase)))
                        ?? boneNames.FirstOrDefault(n => n.Contains("Handle", StringComparison.OrdinalIgnoreCase) || n.Contains("Bolt", StringComparison.OrdinalIgnoreCase))
                        ?? string.Empty;

        bool isButterfly = boneNames.Any(n => n.Equals("Latch", StringComparison.OrdinalIgnoreCase)) ||
                           boneNames.Any(n => n.StartsWith("PivotPins", StringComparison.OrdinalIgnoreCase));

        bool isBow = boneNames.Any(n => n.Contains("Arrow", StringComparison.OrdinalIgnoreCase) || n.Contains("String", StringComparison.OrdinalIgnoreCase));

        return new WeaponBoneReport
        {
            FileName = fname,
            FullPath = path,
            BoneCount = boneNames.Length,
            BoneNames = boneNames,
            MagazineBone = mag,
            HandleBone = handle,
            IsButterfly = isButterfly,
            IsBowOrCrossbow = isBow,
            HasRawBma2 = hasBma2
        };
    }

    public static List<Apf3ClipSummary> ListApf3Clips(string animDir, string filter = "", int maxPacks = 25)
    {
        var results = new List<Apf3ClipSummary>();
        if (!Directory.Exists(animDir)) return results;

        IEnumerable<string> packs = Directory.EnumerateFiles(animDir, "*.i3AnimPack").OrderBy(Path.GetFileName);
        if (!string.IsNullOrWhiteSpace(filter))
        {
            string q = filter.Trim();
            packs = packs.Where(p => Path.GetFileName(p).Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        foreach (string p in packs.Take(maxPacks))
        {
            string pname = Path.GetFileNameWithoutExtension(p);
            byte[] data = File.ReadAllBytes(p);
            if (data.Length < 0xA4 || data[0] != 'A' || data[1] != 'P' || data[2] != 'F' || data[3] != '3')
                continue;

            // Scan embedded .i3a path strings inside APF3 for fast lightweight catalog browsing
            int count = 0;
            for (int i = 0; i < data.Length - 8 && count < 120; i++)
            {
                if (data[i] == '.' && data[i + 1] == 'i' && data[i + 2] == '3' && data[i + 3] == 'a')
                {
                    int start = i;
                    while (start > 0 && i - start < 140 && data[start - 1] >= 32 && data[start - 1] < 127)
                        start--;
                    string s = Encoding.ASCII.GetString(data, start, i + 4 - start).Replace('\\', '/');
                    if (s.Contains("/1PV/", StringComparison.OrdinalIgnoreCase))
                    {
                        string shortName = s[(s.IndexOf("/1PV/", StringComparison.OrdinalIgnoreCase) + 5)..];
                        if (shortName.EndsWith(".i3a", StringComparison.OrdinalIgnoreCase))
                            shortName = shortName[..^4];
                        results.Add(new Apf3ClipSummary
                        {
                            PackName = pname,
                            PackPath = p,
                            ClipName = shortName,
                            TrackCount = 0,
                            Duration = 0f
                        });
                        count++;
                    }
                    i += 4;
                }
            }
        }
        return results;
    }

    private static List<PbBoneNode> ParseBma2(byte[] data, int bmaOff, int boneCount)
    {
        var nodes = new List<PbBoneNode>(boneCount);
        var worlds = new Matrix4x4[boneCount];
        for (int k = 0; k < boneCount; k++)
        {
            int eo = bmaOff + 0x30 + k * 128;
            int z = Array.IndexOf(data, (byte)0, eo, 32);
            string name = Encoding.ASCII.GetString(data, eo, z >= 0 ? z - eo : 32);
            int parent = BitConverter.ToInt32(data, eo + 32);
            Matrix4x4 local = ReadRowMajorMatrix(data, eo + 48);
            Matrix4x4 world = parent >= 0 && parent < k ? local * worlds[parent] : local;
            worlds[k] = world;
            nodes.Add(new PbBoneNode
            {
                Index = k,
                Name = name,
                Parent = parent,
                LocalMatrix = local,
                WorldMatrix = world
            });
        }
        return nodes;
    }

    private static Matrix4x4 ReadRowMajorMatrix(byte[] b, int o) => new(
        BitConverter.ToSingle(b, o + 0),  BitConverter.ToSingle(b, o + 4),  BitConverter.ToSingle(b, o + 8),  BitConverter.ToSingle(b, o + 12),
        BitConverter.ToSingle(b, o + 16), BitConverter.ToSingle(b, o + 20), BitConverter.ToSingle(b, o + 24), BitConverter.ToSingle(b, o + 28),
        BitConverter.ToSingle(b, o + 32), BitConverter.ToSingle(b, o + 36), BitConverter.ToSingle(b, o + 40), BitConverter.ToSingle(b, o + 44),
        BitConverter.ToSingle(b, o + 48), BitConverter.ToSingle(b, o + 52), BitConverter.ToSingle(b, o + 56), BitConverter.ToSingle(b, o + 60));

    private static int FindAscii(byte[] haystack, string needle, int start)
    {
        byte[] pat = Encoding.ASCII.GetBytes(needle);
        for (int i = start; i <= haystack.Length - pat.Length; i++)
        {
            bool ok = true;
            for (int j = 0; j < pat.Length; j++)
            {
                if (haystack[i + j] != pat[j]) { ok = false; break; }
            }
            if (ok) return i;
        }
        return -1;
    }
}
