using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NpcViewer
{
    /// <summary>A PSP player move (.nom) as the beta's .ynm: the converter the Item Manager's move import uses (itemmanager/MoveImport.cs, its format notes
    /// there), on its own so the DLC Importer can use it too (moved here 2026-12-19 for Phantasy Star Portable 2 Infinity's roll).</summary>
    static class NomConvert
    {
        static float Half(ushort v, int bias)
        {
            if ((v & 0x7FFF) == 0) return 0;
            float x = (1 + (v & 0x3FF) / 1024f) * (float)Math.Pow(2, ((v >> 10) & 0x1F) - bias);
            return (v & 0x8000) != 0 ? -x : x;
        }

        static ushort U16(byte[] d, int o) => (ushort)(d[o] | d[o + 1] << 8);
        static int I32(byte[] d, int o) => BitConverter.ToInt32(d, o);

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
        public static (byte[] Data, List<int> Pointers) Convert(byte[] nom)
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
            return (data, ptrs);
        }
    }
}
