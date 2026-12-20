using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using NpcViewer;
using PsuServer.Data;

namespace ItemManager
{
    /// <summary>
    /// The PSP's player moves into the game (added 2026-12-06: 'when we import the weapons it also imports the animation from the other game as well
    /// same for photon arts too', 'theres a dlc called PSP do that one only for right now'). Moves belong to a weapon type: the game's are
    /// DATA/xf_PlyMotActDat.afs (NN_..._M / _W / _C, .ynm), the PSP DLC's are DATA/DLC-PSP/594_01_DK_SWORD_M/NN_*.nbl, .nom, which nothing converted.
    ///
    /// NOM (little-endian), worked out against the 711 moves both games share (the same animations): +2 u16 the motion type's high half (0x1002),
    /// +6 u16 end frame, +8 f32 frames a second, +0xC node count, +0x10..+0x1C where each table's keys start, +0x20..+0x2C four tables of one u32 a node
    /// (0 = no track): rotations, then position x, y, z. A key is u8 frame, u8 flags, then 16-bit numbers: sign, 5-bit exponent, 10-bit fraction
    /// ((1 + f/1024) x 2^(e - 31) for rotations, 2^(e - 16) for positions). Rotation keys: flags 0x00 a quaternion x, y, z, w; 0x40 a turn about one axis
    /// (0x10 x, 0x20 y, 0x30 z: that part, then w); 0x80 no numbers (the previous key's); 0x08 the last key. Position keys: 0x00 the value; 0x40 the
    /// value and two tangents; 0x80 none; 0x20 the last. The game's .ynm: rotations as 16-bit angles x, y, z (65536 a turn) applied y, then z, then x
    /// (type 0x3812, interpolation 0x20200), positions as float keys (0x701, 0x20002). Rotations come out within 0.0005 of the game's own; the PSP's
    /// own x-axis keys are rounded by it (0.04).
    /// </summary>
    static class Moves
    {
        public const string MovesAfs = "xf_PlyMotActDat.afs";

        /// <summary>A PSP .nom as the game's .ynm (big-endian NYMO, its pointer fields listed for the archive): NomConvert.Convert.</summary>
        public static NblFile Convert(string name, byte[] nom)
        {
            var (data, ptrs) = NomConvert.Convert(nom);
            return new NblFile { Name = Path.ChangeExtension(name, ".ynm"), Data = data, Pointers = ptrs };
        }

        // ---- which archives pair up

        /// <summary>The PSP DLC's move archives (the catalog's .../NN_*_M|W|C.nbl in its 594 group), by file name.</summary>
        public static Dictionary<string, string> PspArchives(string game)
        {
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string catalog = Items.PspCatalog(game);
            if (catalog == null) return found;
            var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(catalog));
            foreach (Dictionary<string, object> f in (object[])root["files"])
            {
                string rel = System.Convert.ToString(f["path"]), name = rel.Substring(rel.LastIndexOf('/') + 1);
                if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^\d\d_(DK|MK|DG|SG|DT|MT)_.*\.nbl$")) continue;
                if (!(f.TryGetValue("inside", out var ins) && ins is object[] inside && inside.Any(x => System.Convert.ToString(x).EndsWith(".nom")))) continue;
                string path = Path.Combine(Path.GetDirectoryName(catalog), rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(path)) found[name] = path;
            }
            return found;
        }

        /// <summary>The game's move archives of a weapon type (their AFS entries) paired with the PSP DLC's (M with M, W with W; the AFS cuts names at 32 letters).</summary>
        public static List<(int Entry, string Game, string Psp)> Pairs(string game, string data, int type)
        {
            var afs = Afs.Read(File.ReadAllBytes(Path.Combine(data, MovesAfs)));
            var psp = PspArchives(game).Where(kv => kv.Key.StartsWith(type.ToString("00") + "_")).OrderBy(kv => kv.Key).ToList();
            var mine = afs.Select((e, i) => (i, e.Name)).Where(e => e.Name.StartsWith("xf_PlyMotActDat_" + type.ToString("00") + "_")).ToList();
            var pairs = new List<(int, string, string)>();
            for (int k = 0; k < mine.Count; k++)
            {
                string stem = mine[k].Name.Substring(16); int dot = stem.IndexOf('.'); if (dot >= 0) stem = stem.Substring(0, dot);
                var exact = psp.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p.Key).Equals(stem, StringComparison.OrdinalIgnoreCase));
                var hit = exact.Key != null ? exact : psp.Where(p => Path.GetFileNameWithoutExtension(p.Key).StartsWith(stem, StringComparison.OrdinalIgnoreCase)).Skip(mine.Take(k).Count(m => m.Name == mine[k].Name)).FirstOrDefault();
                if (hit.Key != null) pairs.Add((mine[k].i, mine[k].Name, hit.Value));
            }
            return pairs;
        }

        /// <summary>The PSP DLC's moves of a weapon type the game lacks (by name), optionally only one photon art's set ("act3_").</summary>
        public static List<(int Entry, string Name)> Missing(string game, string data, int type, string only = null)
        {
            var afsBytes = File.ReadAllBytes(Path.Combine(data, MovesAfs)); var afs = Afs.Read(afsBytes);
            var list = new List<(int, string)>();
            foreach (var (entry, _, psp) in Pairs(game, data, type))
            {
                var e = afs[entry]; var b = new byte[e.Size]; Array.Copy(afsBytes, e.Off, b, 0, b.Length);
                var have = new HashSet<string>(NpcViewer.Nbl.Read(b, 0, null, true, true).Files.Select(f => Path.GetFileNameWithoutExtension(f.Name)), StringComparer.OrdinalIgnoreCase);
                var pspHead = File.ReadAllBytes(psp);
                foreach (var f in NpcViewer.Nbl.Read(pspHead, 0, null, true, true).Files.Where(f => f.Name.EndsWith(".nom")))
                    if (!have.Contains(Path.GetFileNameWithoutExtension(f.Name)) && (only == null || f.Name.Contains(only))) list.Add((entry, f.Name));
            }
            return list;
        }

        /// <summary>Adds the PSP DLC's moves the game lacks for a weapon type (converted) to its move archives (xf_PlyMotActDat.afs backed up first).</summary>
        public static string ImportMissing(string game, int type, string only = null)
        {
            string data = Importer.Data(game) ?? throw new Exception("the game's DATA folder wasn't found");
            var missing = Missing(game, data, type, only);
            if (missing.Count == 0) return "no moves to add (the PSP DLC has none the game lacks" + (only != null ? " for that photon art" : "") + ")";
            Importer.BackupFile(data, MovesAfs);
            var afsBytes = File.ReadAllBytes(Path.Combine(data, MovesAfs));
            foreach (var (entry, _, psp) in Pairs(game, data, type))
            {
                var wanted = missing.Where(m => m.Entry == entry).Select(m => m.Name).ToList();
                if (wanted.Count == 0) continue;
                var afs = Afs.Read(afsBytes); var e = afs[entry]; var b = new byte[e.Size]; Array.Copy(afsBytes, e.Off, b, 0, b.Length);
                var files = Importer.ReadNbl(b);
                var pspFiles = Importer.ReadNbl(File.ReadAllBytes(psp));
                foreach (var n in wanted) files.Add(Convert(n, pspFiles.First(f => f.Name == n).Data));
                afsBytes = Importer.ReplaceAfsEntry(afsBytes, entry, PsuServer.Data.Nbl.Pack(files));
            }
            File.WriteAllBytes(Path.Combine(data, MovesAfs), afsBytes);
            return missing.Count + " move(s) added from the PSP DLC: " + string.Join(", ", missing.Select(m => Path.GetFileNameWithoutExtension(m.Name)).Distinct().Take(8)) + (missing.Count > 8 ? " ..." : "");
        }
    }
}
