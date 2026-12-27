using System;
using System.Collections.Generic;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// A PSP map's particle files (.dat, "YPD0") as the 360's (added 2026-12-25). Up to then those the beta has no copy of were left in the PSP's byte order, and
    /// the game stopped when it made one: breaking a box in Undersea Ruins (Infinity) (bx5_sf0_contena01.dat, read at 45DDA3C0 as 0x07000000 places instead of 7).
    /// Every 32-bit word is turned but the magic and two lists of names from +0x10 on: {count n, n places, length L, L bytes of names}, the bones' and the
    /// pictures'. In the names the endings become the 360's (maps name their pictures .gim, enemies .uvr). Tried on the 137 effects both Portable 2 Infinity and the beta have: 20 come out byte for byte as
    /// Sega's, the others differ only in numbers Sega changed (tools/pspi_enemies.py effect()).
    /// </summary>
    public static class Particles
    {
        static readonly Dictionary<string, string> Ends = new Dictionary<string, string> { [".uvr"] = ".xvr", [".gim"] = ".xvr", [".unv"] = ".ynv", [".unj"] = ".ynj", [".unm"] = ".ynm", [".unt"] = ".ynt", [".una"] = ".yna" };

        /// <summary>A particle file still in the PSP's order: the word behind the magic is 20 00 00 00.</summary>
        public static bool IsPsp(byte[] b) => b.Length >= 0x20 && b[0] == 'Y' && b[1] == 'P' && b[2] == 'D' && b[3] == '0' && b[4] == 0x20 && b[5] == 0 && b[6] == 0 && b[7] == 0;

        public static byte[] Convert(byte[] b)
        {
            if (!IsPsp(b)) throw new Exception("not a PSP particle file");
            var o = (byte[])b.Clone();
            void Turn(int from, int to) { for (int i = from; i + 4 <= to; i += 4) { o[i] = b[i + 3]; o[i + 1] = b[i + 2]; o[i + 2] = b[i + 1]; o[i + 3] = b[i]; } }
            int at = 0x10;
            Turn(4, at);
            for (int list = 0; list < 2; list++)
            {
                int n = BitConverter.ToInt32(b, at);
                if (n < 0 || n > 64 || at + 8 + 4 * n > b.Length) throw new Exception("a particle file with other names");
                int names = at + 8 + 4 * n, len = BitConverter.ToInt32(b, names - 4);
                if (len < 0 || names + len > b.Length) throw new Exception("a particle file with other names");
                Turn(at, names);
                for (int i = names; i + 4 <= names + len; i++)
                    if (b[i] == '.' && (i + 4 == names + len || b[i + 4] == 0) && Ends.TryGetValue(Encoding.ASCII.GetString(b, i, 4), out string to)) Encoding.ASCII.GetBytes(to).CopyTo(o, i);
                at = names + ((len + 3) & ~3);
            }
            Turn(at, b.Length);
            return o;
        }

        /// <summary>A file in the 360's order gone through as the game does when it loads one (82623B78): throws when a count or a length leads out of it.</summary>
        public static void Walk(byte[] b)
        {
            int U(int o) => o >= 0 && o + 4 <= b.Length ? b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3] : throw new Exception("a particle file whose lists lead out of it");
            int n = 8 + (U(4) > 0x1A ? 4 : 0) + (U(4) > 0x13 ? 4 : 0);
            for (int k = 0; k < 2; k++) { int c = U(n); if (c < 0 || c > b.Length / 4) throw new Exception("a particle file with " + c + " names"); n += 4 + 4 * c; int l = U(n); if (l < 0 || l > b.Length) throw new Exception("a particle file with a name list of " + l + " bytes"); n += 4 + l; }
            for (int k = 0; k < 2; k++) { int c = U(n); if (c < 0 || c > b.Length / 8) throw new Exception("a particle file with " + c + " parts"); n += 4; for (int i = 0; i < c; i++) { int l = U(n + 4); if (l < 0 || l > b.Length) throw new Exception("a particle file with a part of " + l + " bytes"); n += 8 + l; } }
            U(n);
        }

        /// <summary>One picture series of a particle file that some emitter or key asks for by a number.</summary>
        public sealed class Row { public string Picture; public int At, Cell, Last; }

        /// <summary>
        /// The picture series of a file in the 360's order that are asked for by a number (82624EE0: a number below 0 = the whole picture, the cell doesn't matter):
        /// the picture's name without its ending, where the cell's size stands, that size, and the last cell asked for. The same in Python: tools/pspi_enemies.py series().
        /// </summary>
        public static List<Row> Series(byte[] b)
        {
            int U(int o) => o >= 0 && o + 4 <= b.Length ? b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3] : throw new Exception("a particle file cut short");
            string S(int o) { int e = Array.IndexOf(b, (byte)0, o); string t = Encoding.ASCII.GetString(b, o, e - o); int dot = t.LastIndexOf('.'); return dot > 0 ? t.Substring(0, dot) : t; }
            int n = 8 + (U(4) > 0x1A ? 4 : 0) + (U(4) > 0x13 ? 4 : 0); var pictures = new List<string>();      // older files have shorter heads
            for (int k = 0; k < 2; k++)
            {
                int c = U(n), len = n + 4 + 4 * c, q = len + 4;
                if (c < 0 || c > 64) throw new Exception("a particle file with other names");
                if (k == 1) for (int i = 0; i < c; i++) pictures.Add(S(q + U(n + 4 + 4 * i)));
                n = q + U(len);
            }
            var parts = new List<int[]>[2];
            for (int k = 0; k < 2; k++) { int c = U(n); n += 4; parts[k] = new List<int[]>(); for (int i = 0; i < c; i++) { parts[k].Add(new[] { U(n), n + 8 }); n += 8 + U(n + 4); } }
            var asked = new Dictionary<int, HashSet<int>>();
            foreach (var e in parts[1])
            {
                if (e[0] != 0) continue;
                int o = e[1], keys = U(o + 0x9C), sheet = U(o + 0x1C);
                for (int k = -1; k < keys; k++) { int v = U(k < 0 ? o + 0x20 : o + 0xB8 + 0x7C * k + 0x74); if (v >= 0) { if (!asked.TryGetValue(sheet, out var l)) asked[sheet] = l = new HashSet<int>(); l.Add(v); } }
            }
            var rows = new List<Row>();
            for (int i = 0; i < parts[0].Count; i++)
            {
                int o = parts[0][i][1]; if (parts[0][i][0] != 0 || !asked.TryGetValue(i, out var l)) continue;
                int last = -1; foreach (int j in l) if (j < U(o + 8)) last = Math.Max(last, U(o + 0x10 + 16 * j));
                if (last >= 0) rows.Add(new Row { Picture = pictures[U(o)], At = o + 4, Cell = U(o + 4), Last = last });
            }
            return rows;
        }

        /// <summary>The columns of the picture series Sega shares, as its own 360 maps use them. Only those the PSP maps need (tried on 10,687 series of 1,683 maps
        /// against Sega's own files, 2026-12-26: every decision the same).</summary>
        static readonly Dictionary<string, int> Columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) {
            ["eff_kem"] = 8, ["eff_foietail_render"] = 8, ["eff_aula"] = 8, ["eff_explosion_render"] = 8, ["eff_exp32anim"] = 8, ["eff_fog_fuka"] = 4, ["eff_Afire"] = 4, ["eff_lightning_s02"] = 4 };

        /// <summary>
        /// The cells of a file in the 360's order that don't suit the picture that gets loaded: {place, cell now, cell needed}. The size stands in points of the picture
        /// (82624A00: columns = its width / the cell), and a PSP map brings its own small pictures beside particle files that count in the 360's large ones, or the other way
        /// round: the game then shows square tiles, or reads behind its table. size: the picture the game takes (the map's own, else the shared one), null = none.
        /// </summary>
        public static List<int[]> Cells(byte[] b, Func<string, int[]> size)
        {
            var o = new List<int[]>();
            foreach (var r in Series(b))
            {
                var z = size(r.Picture); if (z == null) continue;
                int c = r.Cell;
                if (Columns.TryGetValue(r.Picture, out int n)) c = z[0] / n; else while (c > 1 && !Fits(z, c, r.Last)) c /= 2;
                if (!Fits(z, c, r.Last)) throw new Exception("cell " + r.Last + " of " + r.Picture + " is not in its picture");
                if (c != r.Cell) o.Add(new[] { r.At, r.Cell, c });
            }
            return o;
        }

        public static bool Fits(int[] size, int cell, int last) => cell > 0 && (size[0] / cell) * (size[1] / cell) > last;
    }
}
