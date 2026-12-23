using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// Phantasy Star Portable 2 Infinity's player moves (.nom, the PSP's little-endian form) as the beta's .ynm, bone by bone (added 2026-12-19,
    /// for PSPI's roll, pm00M/pm00W_pl_nm_00_mv_roll_f.nom). NomConvert.Convert in the same style, with three differences:
    ///  - a node map (PSPI node -> beta node, -1 or missing = dropped). The two player skeletons are the same 28 nodes (pl_mua_la_000 /
    ///    pl_wua_la_000 .yna names, .ynj parents and rest poses equal in ga_PlyCommon.nbl and PSPI's MotTbl_00_COMMON_M.nbl), so Identity() is the
    ///    map for player moves; ByName() builds one from two .yna name lists for anything else.
    ///  - a template (a beta .ynm, e.g. pm00M_pl_nm_00_mv_step_f.ynm): every node/kind (position, rotation) it animates and the mapped PSPI move
    ///    does not gets the template's track held at its first key (one key, interpolation 0x20004, as the beta's own holds). For the roll that is
    ///    node 0 x/z (held at 0, so no root travel: the roll's push is code) and Neck_root, L_breast, R_breast, Belly (held at their rest pose).
    ///    The output then animates the same 25 nodes as every beta player move (0-26 but the weapon nodes 18 and 23).
    ///  - position axes PSPI keys alone get one track an axis (0x101/0x201/0x401, float frame + value, as the beta's own); NomConvert writes one
    ///    0x701 track with 0 for the missing axes. A node with all three keyed still gets 0x701.
    /// Angles: at |z| = 90 deg x and y are not separate; NomConvert's two atan2 calls can then come out 180 deg off (PSPI's step_f Neck_root),
    /// so there x = 0 and y comes from m02/m22. Elsewhere the angles are NomConvert's, to the bit.
    /// </summary>
    static class Retarget
    {
        /// <summary>The beta's player nodes (pl_mua_la_000.yna, node 0 named after the model; body.yna calls it Root and 27 Body).
        /// PSPI's are the same list in the same order.</summary>
        public static readonly string[] BetaNodes =
        {
            "Root", "Navel", "Pelvis", "L_thigh", "L_calf", "L_foot", "R_thigh", "R_calf", "R_foot", "Spine", "Spine1", "Neck_root", "Neck", "Head",
            "L_clavicle", "L_upperarm", "L_forearm", "L_hand", "L_weapon", "R_clavicle", "R_upperarm", "R_forearm", "R_hand", "R_weapon",
            "L_breast", "R_breast", "Belly", "Body",
        };
        public static readonly string[] PspiNodes = (string[])BetaNodes.Clone();

        /// <summary>Node i to node i (the player skeletons of both games).</summary>
        public static Dictionary<int, int> Identity(int nodes = 28) => Enumerable.Range(0, nodes).ToDictionary(i => i, i => i);

        /// <summary>PSPI node -> beta node by name (case-insensitive); names the beta lacks are left out.</summary>
        public static Dictionary<int, int> ByName(IList<string> from, IList<string> to)
        {
            var map = new Dictionary<int, int>();
            for (int i = 0; i < from.Count; i++)
            {
                int j = to.Select((n, k) => (n, k)).Where(x => string.Equals(x.n, from[i], StringComparison.OrdinalIgnoreCase)).Select(x => x.k).DefaultIfEmpty(-1).First();
                if (j >= 0) map[i] = j;
            }
            return map;
        }

        // ---- the .nom's keys (as NomConvert)

        static float Half(ushort v, int bias)
        {
            if ((v & 0x7FFF) == 0) return 0;
            float x = (1 + (v & 0x3FF) / 1024f) * (float)Math.Pow(2, ((v >> 10) & 0x1F) - bias);
            return (v & 0x8000) != 0 ? -x : x;
        }

        static ushort U16(byte[] d, int o) => (ushort)(d[o] | d[o + 1] << 8);
        static int I32(byte[] d, int o) => BitConverter.ToInt32(d, o);
        static uint Be32(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);

        // Bounds checks (added 2026-12-22, from KurayamiAkari's e330b1f "Harden NOM parsing"): a key list that starts outside the file, a key whose
        // numbers run past its end, or a list that ends without its last-key flag is a bad .nom, an InvalidDataException saying where, not an
        // IndexOutOfRange. e330b1f stops reading there (break); here it throws, as the callers (MoveImport, Roll) report errors by exception.
        static void Need(byte[] d, int o, int n, string what)
        {
            if (o < 0 || (long)o + n > d.Length)
                throw new InvalidDataException("bad .nom: " + what + " at " + (o < 0 ? o.ToString() : "0x" + o.ToString("X")) + " needs " + n + " bytes, the file is 0x" + d.Length.ToString("X"));
        }

        static List<(int Frame, double[] Q)> RotationKeys(byte[] d, int s)
        {
            var keys = new List<(int, double[])>(); double[] prev = null; int o = s;
            Need(d, o, 2, "a rotation key list");                                                    // added 2026-12-22, from KurayamiAkari's e330b1f
            while (true)
            {
                Need(d, o, 2, "a rotation key (no last-key flag before the end)");                   // added 2026-12-22, from KurayamiAkari's e330b1f
                int fr = d[o], fl = d[o + 1]; o += 2;
                double[] q;
                if ((fl & 0x80) != 0) q = prev;
                else if ((fl & 0x40) != 0)
                {
                    Need(d, o, 4, "a one-axis rotation key");                                        // added 2026-12-22, from KurayamiAkari's e330b1f
                    q = new double[] { 0, 0, 0, Half(U16(d, o + 2), 31) };
                    q[(fl & 0x30) == 0x20 ? 1 : (fl & 0x30) == 0x30 ? 2 : 0] = Half(U16(d, o), 31);
                    o += 4;
                }
                else
                {
                    Need(d, o, 8, "a quaternion rotation key");                                      // added 2026-12-22, from KurayamiAkari's e330b1f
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
            Need(d, o, 2, "a position key list");                                                    // added 2026-12-22, from KurayamiAkari's e330b1f
            while (true)
            {
                Need(d, o, 2, "a position key (no last-key flag before the end)");                   // added 2026-12-22, from KurayamiAkari's e330b1f
                int fr = d[o], fl = d[o + 1]; o += 2;
                float? v = null;
                if ((fl & 0x80) != 0) v = prev;
                else
                {
                    int need = (fl & 0x40) != 0 ? 6 : 2;
                    Need(d, o, need, "a position key");                                              // added 2026-12-22, from KurayamiAkari's e330b1f
                    v = Half(U16(d, o), 16); o += need;
                }
                if (v != null) { keys.Add((fr, v.Value)); prev = v; }
                if ((fl & 0x20) != 0) break;
            }
            return keys;
        }

        static double At(List<(int Frame, float V)> keys, int frame)
        {
            if (frame <= keys[0].Frame) return keys[0].V;
            for (int i = 1; i < keys.Count; i++)
                if (frame <= keys[i].Frame) { var a = keys[i - 1]; var b = keys[i]; return a.V + ((double)b.V - a.V) * (frame - a.Frame) / Math.Max(1, b.Frame - a.Frame); }
            return keys[keys.Count - 1].V;
        }

        /// <summary>A quaternion as the game's three 16-bit angles x, y, z (M = Ry . Rz . Rx, the order of both the .ynm keys and the .ynj rest
        /// pose). At cos z under 0.001 (gimbal lock) x = 0 and y = atan2(m02, m22).</summary>
        static short[] Angles(double[] q)
        {
            double n = Math.Sqrt(q.Sum(v => v * v)); if (n == 0) n = 1;
            double x = q[0] / n, y = q[1] / n, z = q[2] / n, w = q[3] / n;
            double m00 = 1 - 2 * (y * y + z * z), m10 = 2 * (x * y + z * w), m11 = 1 - 2 * (x * x + z * z), m12 = 2 * (y * z - x * w), m20 = 2 * (x * z - y * w);
            double m02 = 2 * (x * z + y * w), m22 = 1 - 2 * (x * x + y * y);
            double az = Math.Asin(Math.Max(-1, Math.Min(1, m10))), ax, ay;
            if (Math.Sqrt(m00 * m00 + m20 * m20) < 1e-3) { ax = 0; ay = Math.Atan2(m02, m22); }
            else { ax = Math.Atan2(-m12, m11); ay = Math.Atan2(-m20, m00); }
            short A(double r) => unchecked((short)(int)Math.Round(r / (2 * Math.PI) * 65536));
            return new[] { A(ax), A(ay), A(az) };
        }

        static readonly uint[] AxisBits = { 0x100, 0x200, 0x400 };

        /// <summary>A PSPI .nom as the beta's .ynm (big-endian NYMO, its pointer fields listed for the archive, file-relative as NomConvert's),
        /// its nodes moved by the map, and the template's (a beta .ynm, may be null) other nodes held at their first key.</summary>
        public static (byte[] Data, List<int> Pointers) Convert(byte[] nom, IDictionary<int, int> map, byte[] template = null)
        {
            // the header, the node count and the four node tables inside the file (added 2026-12-22, from KurayamiAkari's e330b1f)
            if (nom == null || nom.Length < 0x30) throw new InvalidDataException("bad .nom: " + (nom == null ? "no data" : "0x" + nom.Length.ToString("X") + " bytes, the header is 0x30"));
            int typeHigh = U16(nom, 2), end = U16(nom, 6), nodes = I32(nom, 0xC);
            float fps = BitConverter.ToSingle(nom, 8);
            var tables = Enumerable.Range(0, 4).Select(t => I32(nom, 0x20 + 4 * t)).ToArray();
            if (nodes < 0) throw new InvalidDataException("bad .nom: node count " + nodes);
            for (int t = 0; t < 4; t++) Need(nom, tables[t], (int)Math.Min(int.MaxValue, 4L * nodes), "node table " + t + " (" + nodes + " nodes)");
            var ms = new MemoryStream(); var ptrs = new List<int>();
            void B32(uint v) { ms.WriteByte((byte)(v >> 24)); ms.WriteByte((byte)(v >> 16)); ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
            void F32(float v) => B32(BitConverter.ToUInt32(BitConverter.GetBytes(v), 0));
            void B16(int v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
            ms.Write(Encoding.ASCII.GetBytes("NYMO"), 0, 4); ms.Write(new byte[12], 0, 12);
            var tracks = new List<(int Node, int Order, uint Type, uint Ip, float First, float Last, int Count, int Size, int At)>();
            var got = new HashSet<(int Node, bool Pos)>();
            for (int n = 0; n < nodes; n++)
            {
                if (!map.TryGetValue(n, out int bn) || bn < 0) continue;
                var axes = Enumerable.Range(1, 3).Select(t => { int s = I32(nom, tables[t] + 4 * n); var k = s == 0 ? null : PositionKeys(nom, s); return k != null && k.Count > 0 ? k : null; }).ToArray();
                var have = Enumerable.Range(0, 3).Where(a => axes[a] != null).ToList();
                if (have.Count == 3)
                {
                    var frames = axes.SelectMany(a => a.Select(k => k.Frame)).Distinct().OrderBy(f => f).ToList();
                    int at = (int)ms.Length;
                    foreach (int f in frames) { F32(f); for (int a = 0; a < 3; a++) F32((float)At(axes[a], f)); }
                    tracks.Add((bn, 0, 0x701, 0x20002, frames.First(), frames.Last(), frames.Count, 16, at));
                }
                else
                    foreach (int a in have)
                    {
                        // one track an axis; the axes PSPI leaves alone keep the beta model's rest values
                        int at = (int)ms.Length;
                        foreach (var k in axes[a]) { F32(k.Frame); F32(k.V); }
                        tracks.Add((bn, a, AxisBits[a] | 1, 0x20002, axes[a].First().Frame, axes[a].Last().Frame, axes[a].Count, 8, at));
                    }
                if (have.Count > 0) got.Add((bn, true));
                int rs = I32(nom, tables[0] + 4 * n);
                if (rs != 0)
                {
                    var keys = RotationKeys(nom, rs);
                    if (keys.Count == 0) continue;
                    int at = (int)ms.Length;
                    foreach (var k in keys) { B16(k.Frame); foreach (short a in Angles(k.Q)) B16(a); }
                    tracks.Add((bn, 3, 0x3812, 0x20200, keys.First().Frame, keys.Last().Frame, keys.Count, 8, at));
                    got.Add((bn, false));
                }
            }
            if (template != null)
            {
                // the beta move's tracks (its pointers count from its archive body; its track table sits right before its root)
                int root = (int)Be32(template, 8), count = (int)Be32(template, root + 12), table = root - count * 0x28;
                int bodyBase = (int)Be32(template, root + 16) - table;
                for (int k = 0; k < count; k++)
                {
                    int s = table + 0x28 * k;
                    uint type = Be32(template, s); int node = (int)Be32(template, s + 8), size = (int)Be32(template, s + 32), keys = (int)Be32(template, s + 36) - bodyBase;
                    bool pos = (type & 0x700) != 0;
                    if (got.Contains((node, pos))) continue;
                    int at = (int)ms.Length;
                    ms.Write(template, keys, size);                   // its first key, at frame 0
                    ms.Position = at; if ((type & 2) != 0) B16(0); else F32(0); ms.Position = ms.Length;
                    int order = pos ? Array.FindIndex(AxisBits, b => (type & b) != 0) : 3 + k;
                    tracks.Add((node, order, type, 0x20004, 0, 0, 1, size, at));
                }
            }
            while (ms.Length % 4 != 0) ms.WriteByte(0);
            int trackAt = (int)ms.Length;
            foreach (var t in tracks.OrderBy(t => t.Node).ThenBy(t => t.Order))
            {
                B32(t.Type); B32(t.Ip); B32((uint)t.Node); F32(0); F32(end); F32(t.First); F32(t.Last); B32((uint)t.Count); B32((uint)t.Size);
                ptrs.Add((int)ms.Length); B32((uint)t.At);
            }
            int rootAt = (int)ms.Length;
            B32((uint)(typeHigh << 16 | 1)); F32(0); F32(end); B32((uint)tracks.Count); ptrs.Add((int)ms.Length); B32((uint)trackAt); F32(fps); B32(0); B32(0);
            var data = ms.ToArray();
            BitConverter.GetBytes(data.Length - 8).CopyTo(data, 4);
            data[8] = (byte)(rootAt >> 24); data[9] = (byte)(rootAt >> 16); data[10] = (byte)(rootAt >> 8); data[11] = (byte)rootAt;
            return (data, ptrs);
        }

        /// <summary>
        /// A .ynm already in the 360's form (e.g. a PSPI NPC move the DLC Importer converted, en_nm_hg_mv_roll_l.ynm; added 2026-12-19 for the side
        /// rolls) laid out again as a beta player move: its pointers (archive-body-relative where it came from; its track table sits right before
        /// its root) made file-relative and listed, nodes moved by the map, and the template's other nodes held at their first key as in Convert.
        /// dropRootTravel: node 0's position tracks left out (the template's node 0 holds take their place), so the move is in place and code moves
        /// the player, as with the forward roll. heightOffset: added to node 1's (Navel) height keys (float position keys only), to stand the
        /// NPC's pose at the player's height.
        /// </summary>
        public static (byte[] Data, List<int> Pointers) FromYnm(byte[] ynm, IDictionary<int, int> map, byte[] template = null, bool dropRootTravel = true, float heightOffset = 0)
        {
            if (Encoding.ASCII.GetString(ynm, 0, 4) != "NYMO") throw new Exception("not a 360 motion");
            int sroot = (int)Be32(ynm, 8), scount = (int)Be32(ynm, sroot + 12), stable = sroot - scount * 0x28;
            int sbase = (int)Be32(ynm, sroot + 16) - stable;
            uint rootType = Be32(ynm, sroot); float end = BitConverter.ToSingle(BitConverter.GetBytes(Be32(ynm, sroot + 8)), 0), fps = BitConverter.ToSingle(BitConverter.GetBytes(Be32(ynm, sroot + 20)), 0);
            var ms = new MemoryStream(); var ptrs = new List<int>();
            void B32(uint v) { ms.WriteByte((byte)(v >> 24)); ms.WriteByte((byte)(v >> 16)); ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
            void F32(float v) => B32(BitConverter.ToUInt32(BitConverter.GetBytes(v), 0));
            void B16(int v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
            ms.Write(Encoding.ASCII.GetBytes("NYMO"), 0, 4); ms.Write(new byte[12], 0, 12);
            var tracks = new List<(int Node, int Order, uint Type, uint Ip, float First, float Last, int Count, int Size, int At)>();
            var got = new HashSet<(int Node, bool Pos)>();
            void Copy(byte[] src, int table, int bodyBase, bool fromTemplate, int count)
            {
                for (int k = 0; k < count; k++)
                {
                    int s = table + 0x28 * k;
                    uint type = Be32(src, s), ip = Be32(src, s + 4); int node = (int)Be32(src, s + 8);
                    int nKey = (int)Be32(src, s + 28), size = (int)Be32(src, s + 32), keys = (int)Be32(src, s + 36) - bodyBase;
                    float first = BitConverter.ToSingle(BitConverter.GetBytes(Be32(src, s + 20)), 0), last = BitConverter.ToSingle(BitConverter.GetBytes(Be32(src, s + 24)), 0);
                    bool pos = (type & 0x700) != 0;
                    int order = pos ? Array.FindIndex(AxisBits, b => (type & b) != 0) : 3 + k;
                    int at = (int)ms.Length;
                    if (fromTemplate)
                    {
                        if (got.Contains((node, pos))) continue;
                        ms.Write(src, keys, size);
                        ms.Position = at; if ((type & 2) != 0) B16(0); else F32(0); ms.Position = ms.Length;
                        tracks.Add((node, order, type, 0x20004, 0, 0, 1, size, at));
                        continue;
                    }
                    if (!map.TryGetValue(node, out int bn) || bn < 0) continue;
                    if (pos && bn == 0 && dropRootTravel) continue;
                    ms.Write(src, keys, nKey * size);
                    if (pos && bn == 1 && heightOffset != 0 && (type & 0x200) != 0 && (type & 2) == 0)
                    {
                        // float frame then one float an axis: y is after the x when the track has x
                        int yAt = 4 + ((type & 0x100) != 0 ? 4 : 0);
                        var d = ms.GetBuffer();
                        for (int j = 0; j < nKey; j++)
                        {
                            int o = at + j * size + yAt;
                            float v = BitConverter.ToSingle(BitConverter.GetBytes(Be32(d, o)), 0) + heightOffset;
                            uint u = BitConverter.ToUInt32(BitConverter.GetBytes(v), 0);
                            d[o] = (byte)(u >> 24); d[o + 1] = (byte)(u >> 16); d[o + 2] = (byte)(u >> 8); d[o + 3] = (byte)u;
                        }
                    }
                    tracks.Add((bn, order, type, ip, first, last, nKey, size, at));
                    got.Add((bn, pos));
                }
            }
            Copy(ynm, stable, sbase, false, scount);
            if (template != null)
            {
                int root = (int)Be32(template, 8), count = (int)Be32(template, root + 12), table = root - count * 0x28;
                Copy(template, table, (int)Be32(template, root + 16) - table, true, count);
            }
            while (ms.Length % 4 != 0) ms.WriteByte(0);
            int trackAt = (int)ms.Length;
            foreach (var t in tracks.OrderBy(t => t.Node).ThenBy(t => t.Order))
            {
                B32(t.Type); B32(t.Ip); B32((uint)t.Node); F32(0); F32(end); F32(t.First); F32(t.Last); B32((uint)t.Count); B32((uint)t.Size);
                ptrs.Add((int)ms.Length); B32((uint)t.At);
            }
            int rootAt = (int)ms.Length;
            B32(rootType); F32(0); F32(end); B32((uint)tracks.Count); ptrs.Add((int)ms.Length); B32((uint)trackAt); F32(fps); B32(0); B32(0);
            var data = ms.ToArray();
            BitConverter.GetBytes(data.Length - 8).CopyTo(data, 4);
            data[8] = (byte)(rootAt >> 24); data[9] = (byte)(rootAt >> 16); data[10] = (byte)(rootAt >> 8); data[11] = (byte)rootAt;
            return (data, ptrs);
        }
    }
}
