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

        static float Half(ushort v, int bias)
        {
            if ((v & 0x7FFF) == 0) return 0;
            float x = (1 + (v & 0x3FF) / 1024f) * (float)Math.Pow(2, ((v >> 10) & 0x1F) - bias);
            return (v & 0x8000) != 0 ? -x : x;
        }

        static ushort U16(byte[] d, int o) => (ushort)(d[o] | d[o + 1] << 8);
        static int I32(byte[] d, int o) => BitConverter.ToInt32(d, o);

        static List<(int Frame, double[] Q)> RotationKeys(byte[] d, int s)
        {
            var keys = new List<(int, double[])>(); double[] prev = null; int o = s;
            if (o < 0) return keys;
            while (o + 2 <= d.Length)
            {
                int fr = d[o], fl = d[o + 1]; o += 2;
                double[] q;
                if ((fl & 0x80) != 0) q = prev;
                else if ((fl & 0x40) != 0)
                {
                    if (o + 4 > d.Length) break;
                    q = new double[] { 0, 0, 0, Half(U16(d, o + 2), 31) };
                    q[(fl & 0x30) == 0x20 ? 1 : (fl & 0x30) == 0x30 ? 2 : 0] = Half(U16(d, o), 31);
                    o += 4;
                }
                else
                {
                    if (o + 8 > d.Length) break;
                    q = new double[] { Half(U16(d, o), 31), Half(U16(d, o + 2), 31), Half(U16(d, o + 4), 31), Half(U16(d, o + 6), 31) };
                    o += 8;
                }
                if (q != null) { keys.Add((fr, q)); prev = q; }
                if ((fl & 0x08) != 0) break;
            }
            return keys;
        }

        static List<(int Frame, float V)> PositionKeys(byte[] d, int s)
        {
            var keys = new List<(int, float)>(); float? prev = null; int o = s;
            if (o < 0) return keys;
            while (o + 2 <= d.Length)
            {
                int fr = d[o], fl = d[o + 1]; o += 2;
                float? v = null;
                if ((fl & 0x80) != 0) v = prev;
                else
                {
                    int need = (fl & 0x40) != 0 ? 6 : 2;
                    if (o + need > d.Length) break;
                    v = Half(U16(d, o), 16);
                    o += need;
                }
                if (v != null) { keys.Add((fr, v.Value)); prev = v; }
                if ((fl & 0x20) != 0) break;
            }
            return keys;
        }

        static float At(List<(int Frame, float V)> keys, int frame)
        {
            if (keys.Count == 0) return 0;
            if (frame <= keys[0].Frame) return keys[0].V;
            for (int i = 1; i < keys.Count; i++)
                if (frame <= keys[i].Frame) { var a = keys[i - 1]; var b = keys[i]; return a.V + (b.V - a.V) * (frame - a.Frame) / Math.Max(1, b.Frame - a.Frame); }
            return keys[keys.Count - 1].V;
        }

        /// <summary>A quaternion as the game's three 16-bit angles (q = y . z . x).</summary>
        static short[] Angles(double[] q)
        {
            double n = Math.Sqrt(q.Sum(v => v * v)); if (n == 0) n = 1;
            double x = q[0] / n, y = q[1] / n, z = q[2] / n, w = q[3] / n;
            double m00 = 1 - 2 * (y * y + z * z), m10 = 2 * (x * y + z * w), m11 = 1 - 2 * (x * x + z * z), m12 = 2 * (y * z - x * w), m20 = 2 * (x * z - y * w);
            double az = Math.Asin(Math.Max(-1, Math.Min(1, m10))), ax = Math.Atan2(-m12, m11), ay = Math.Atan2(-m20, m00);
            short A(double r) => unchecked((short)(int)Math.Round(r / (2 * Math.PI) * 65536));
            return new[] { A(ax), A(ay), A(az) };
        }

        /// <summary>A PSP .nom as the game's .ynm (big-endian NYMO, its pointer fields listed for the archive).</summary>
        public static NblFile Convert(string name, byte[] nom)
        {
            int typeHigh = U16(nom, 2), end = U16(nom, 6), nodes = I32(nom, 0xC);
            float fps = BitConverter.ToSingle(nom, 8);
            var tables = Enumerable.Range(0, 4).Select(t => I32(nom, 0x20 + 4 * t)).ToArray();
            var ms = new MemoryStream(); var ptrs = new List<int>();
            void B32(uint v) { ms.WriteByte((byte)(v >> 24)); ms.WriteByte((byte)(v >> 16)); ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
            void F32(float v) => B32(BitConverter.ToUInt32(BitConverter.GetBytes(v), 0));
            void B16(int v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
            ms.Write(Encoding.ASCII.GetBytes("NYMO"), 0, 4); ms.Write(new byte[12], 0, 12);
            var tracks = new List<(uint Type, uint Ip, int Node, int First, int Last, int Count, int Size, int At)>();
            for (int n = 0; n < nodes; n++)
            {
                var axes = Enumerable.Range(1, 3).Select(t => { int s = I32(nom, tables[t] + 4 * n); return s == 0 ? null : PositionKeys(nom, s); }).ToArray();
                if (axes.Any(a => a != null && a.Count > 0))
                {
                    var frames = axes.Where(a => a != null).SelectMany(a => a.Select(k => k.Frame)).Distinct().OrderBy(f => f).ToList();
                    int at = (int)ms.Length;
                    foreach (int f in frames) { F32(f); for (int a = 0; a < 3; a++) F32(axes[a] == null ? 0 : At(axes[a], f)); }
                    tracks.Add((0x701, 0x20002, n, frames.First(), frames.Last(), frames.Count, 16, at));
                }
                int rs = I32(nom, tables[0] + 4 * n);
                if (rs != 0)
                {
                    var keys = RotationKeys(nom, rs);
                    if (keys.Count == 0) continue;
                    int at = (int)ms.Length;
                    foreach (var k in keys) { B16(k.Frame); foreach (short a in Angles(k.Q)) B16(a); }
                    tracks.Add((0x3812, 0x20200, n, keys.First().Frame, keys.Last().Frame, keys.Count, 8, at));
                }
            }
            while (ms.Length % 4 != 0) ms.WriteByte(0);
            int trackAt = (int)ms.Length;
            foreach (var t in tracks.OrderBy(t => t.Node).ThenBy(t => t.Type == 0x701 ? 0 : 1))
            {
                B32(t.Type); B32(t.Ip); B32((uint)t.Node); F32(0); F32(end); F32(t.First); F32(t.Last); B32((uint)t.Count); B32((uint)t.Size);
                ptrs.Add((int)ms.Length); B32((uint)t.At);
            }
            int root = (int)ms.Length;
            B32((uint)(typeHigh << 16 | 1)); F32(0); F32(end); B32((uint)tracks.Count); ptrs.Add((int)ms.Length); B32((uint)trackAt); F32(fps); B32(0); B32(0);
            var data = ms.ToArray();
            BitConverter.GetBytes(data.Length - 8).CopyTo(data, 4);
            data[8] = (byte)(root >> 24); data[9] = (byte)(root >> 16); data[10] = (byte)(root >> 8); data[11] = (byte)root;
            return new NblFile { Name = Path.ChangeExtension(name, ".ynm"), Data = data, Pointers = ptrs };
        }

        // ---- which archives pair up

        /// <summary>
        /// The PSP DLC's move archives (NN_*_M|W|C.nbl containing .nom files), by file name.
        /// Scans DATA/DLC-PSP first, then DATA/DLC-PSP2 (Portable 2 / Infinity) if present so newer PA move sets override/extend PSP1.
        /// </summary>
        public static Dictionary<string, string> PspArchives(string game)
        {
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var catalogs = new List<string>();
            string psp1 = Items.PspCatalog(game);
            if (psp1 != null) catalogs.Add(psp1);
            string dataDir = Importer.Data(game);
            if (dataDir != null)
            {
                string psp2 = Path.Combine(dataDir, "DLC-PSP2", "catalog.json");
                if (File.Exists(psp2) && !catalogs.Contains(psp2)) catalogs.Add(psp2);
            }
            foreach (string catalog in catalogs)
            {
                var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(catalog));
                foreach (Dictionary<string, object> f in (object[])root["files"])
                {
                    string rel = System.Convert.ToString(f["path"]), name = rel.Substring(rel.LastIndexOf('/') + 1);
                    if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^\d\d_(DK|MK|DG|SG|DT|MT)_.*\.nbl$")) continue;
                    if (!(f.TryGetValue("inside", out var ins) && ins is object[] inside && inside.Any(x => System.Convert.ToString(x).EndsWith(".nom")))) continue;
                    string path = Path.Combine(Path.GetDirectoryName(catalog), rel.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(path)) found[name] = path;
                }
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
                afsBytes = Importer.ReplaceAfsEntry(afsBytes, entry, PsuServer.Data.Nbl.Pack(files, compress: true));
            }
            File.WriteAllBytes(Path.Combine(data, MovesAfs), afsBytes);
            return missing.Count + " move(s) added from the PSP DLC: " + string.Join(", ", missing.Select(m => Path.GetFileNameWithoutExtension(m.Name)).Distinct().Take(8)) + (missing.Count > 8 ? " ..." : "");
        }
    }
}
