using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// PSP map tables to the 360's (added 2026-11-15: "convert the maps' data tables ... checked against areas that exist in both versions").
    /// A map package holds ten kinds (sheets/dlc_import.json "maps"): NUR chunks (little-endian) that the 360 keeps as NYR chunks with the same
    /// layout, sizes and pointer fields, each number byte-reversed, except
    ///  - the chunk size (bytes 4-7), little-endian in both (the NN chunk rule, as models and motions);
    ///  - text (file names, "qua"), kept as it is; file names of converted files get the 360's extension (.unj -> .ynj ...);
    ///  - 16-bit numbers, each reversed on its own: LndBlock entries +0x0C..+0x1F (angles, block links), LndRoute nodes +0x90,
    ///    collision triangles +0..+7 (corners), grid nodes +4..+0xB (children), grid cells (count, start) and the triangle index list;
    ///  - single bytes, left as they are: collision grid node flags +0..+3, obj_param group 1 (8 bytes an entry) and group 4's two counts.
    /// Learned from the 360's own map tables beside the PSP's: LndCommon, and every LndEffect, LndEnemyLight and obj_particle_info that both
    /// versions share, come out byte for byte the 360's; the 16-bit and byte fields line up with the 360's values (0x7FFF angles, 0xFFFF links).
    /// </summary>
    static class Tables
    {
        /// <summary>The map tables this converts (by name), and their 360 names.</summary>
        public static readonly Dictionary<string, string> Known = new Dictionary<string, string>
        {
            ["LndBlock.rel"] = "LndBlock.rel", ["LndCommon.rel"] = "LndCommon.rel", ["LndEffect.rel"] = "LndEffect.rel", ["LndEnemyLight.rel"] = "LndEnemyLight.rel",
            ["LndRoute.rel"] = "LndRoute.rel", ["nbl_scene_filelist.rel"] = "nbl_scene_filelist.rel", ["nbl_obj_unit_filelist.rel"] = "nbl_obj_unit_filelist.rel",
            ["collision.unr"] = "collision.ynr", ["obj_param.unr"] = "obj_param.ynr", ["obj_particle_info.unr"] = "obj_particle_info.ynr",
        };

        /// <summary>Set while a PC map's table (NXR, its names .xnj ...) is converted (Pc.cs, added 2026-12-22).</summary>
        [ThreadStatic] public static bool Pc;

        const byte Num32 = 0, Bytes = 1, Num16 = 2;       // what each 2-byte half of the file is

        static int I(byte[] d, int o) => o >= 0 && o + 4 <= d.Length ? BitConverter.ToInt32(d, o) : 0;

        sealed class Kinds
        {
            public readonly byte[] H;
            public Kinds(int n) { H = new byte[(n + 1) / 2]; }
            public void Set(int at, int bytes, byte k) { for (int o = at; o < at + bytes; o += 2) if (o >= 0 && o / 2 < H.Length) H[o / 2] = k; }
        }

        /// <summary>A PSP map table as the 360's, with its pointer fields (the same as the PSP's).</summary>
        public static byte[] Convert(Models.Inner f, out List<KeyValuePair<int, int>> ptrs)
        {
            var d = (byte[])f.Bytes.Clone();
            if (d.Length < 0x10 || (Encoding.ASCII.GetString(d, 0, 4) != "NUR\0" && !(Pc && Encoding.ASCII.GetString(d, 0, 4) == "NXR\0"))) throw new Exception("not a PSP table (" + Encoding.ASCII.GetString(d, 0, Math.Min(4, d.Length)) + ")");
            foreach (var p in f.Ptrs) BitConverter.GetBytes(p.Value).CopyTo(d, p.Key);            // pointers as offsets in this file
            var k = new Kinds(d.Length);
            k.Set(0, 8, Bytes);                                                                     // "NUR\0" and the size (little-endian on the 360 too)
            var fields = new HashSet<int>(f.Ptrs.Select(p => p.Key));

            // text the pointers point at (3 letters or more, ending in a zero), up to the next 4 bytes
            foreach (var p in f.Ptrs)
            {
                int t = p.Value;
                if (t < 0x10 || t >= d.Length || fields.Contains(t & ~3)) continue;
                int e = t;
                while (e < d.Length && d[e] >= 32 && d[e] < 127) e++;
                if (e - t < 3 || e >= d.Length || d[e] != 0) continue;
                k.Set(t & ~1, ((e + 4) & ~3) - (t & ~1), Bytes);
                Rename(d, t, e);
            }

            int root = I(d, 8);
            switch (f.Name)
            {
                case "LndBlock.rel":
                    foreach (int list in new[] { I(d, root), I(d, root + 4) })
                    {
                        if (list <= 0) continue;
                        int n = I(d, list), at = I(d, list + 4);
                        for (int i = 0; i < n; i++) k.Set(at + 0x30 * i + 0x0C, 0x14, Num16);
                    }
                    break;
                case "LndRoute.rel":
                    for (int o = root; o + 0x94 <= d.Length; o += 0x94) k.Set(o + 0x90, 4, Num16);
                    break;
                case "collision.unr":
                    {
                        // the corner points are numbers, also when the first one's bytes read as letters (sn8028: "#[TC" = 212.356; added 2026-12-23)
                        k.Set(I(d, root + 4), 12 * I(d, root), Num32);
                        int nt = I(d, root + 8), pt = I(d, root + 12);
                        for (int i = 0; i < nt; i++) k.Set(pt + 16 * i, 8, Num16);
                        int ng = I(d, root + 0x28), pl = I(d, root + 0x2C);
                        for (int i = 0; i < ng; i++)
                        {
                            int q = I(d, pl + 8 * i + 4);
                            if (q <= 0) continue;
                            int g = I(d, q + 4);
                            if (g <= 0) continue;
                            int nn = I(d, g), nc = I(d, g + 4), pn = I(d, g + 8), pc = I(d, g + 12), ni = I(d, g + 16), pi = I(d, g + 20);
                            for (int j = 0; j < nn; j++) { k.Set(pn + 0x1C * j, 4, Bytes); k.Set(pn + 0x1C * j + 4, 8, Num16); }
                            k.Set(pc, 4 * nc, Num16);
                            k.Set(pi, 2 * ni, Num16);
                        }
                    }
                    break;
                case "obj_param.unr":
                    {
                        int n = I(d, root), toc = I(d, root + 4);
                        for (int i = 0; i < n; i++)
                        {
                            int obj = I(d, toc + 8 * i + 4);
                            if (obj <= 0) continue;
                            int g1 = I(d, obj), g4 = I(d, obj + 12);
                            if (g1 > 0) k.Set(I(d, g1 + 4), 8 * I(d, g1), Bytes);
                            if (g4 > 0) { k.Set(g4 + 8, 2, Bytes); k.Set(g4 + 10, 2, Num16); }
                            int g2 = Pc ? I(d, obj + 4) : 0;
                            if (g2 > 0) k.Set(g2 + 32, 4, Num16);       // the PC's second group: +0x20 two 16-bit numbers (added 2026-12-22)
                            // the PC's fifth group {8, pointer, entries of 0x30 up to the next thing a pointer points at}: +0x14 two 16-bit numbers,
                            // +0x2C one 16-bit number and two bytes (added 2026-12-22)
                            int g5 = Pc ? I(d, obj + 16) : 0;
                            if (g5 > 0)
                            {
                                int end = f.Ptrs.Select(p => p.Value).Where(v => v > g5 + 8).DefaultIfEmpty(d.Length).Min();
                                for (int at = g5 + 8; at + 0x30 <= end && at + 0x30 <= d.Length; at += 0x30)
                                { k.Set(at + 0x14, 4, Num16); k.Set(at + 0x2C, 2, Num16); k.Set(at + 0x2E, 2, Bytes); }
                            }
                        }
                    }
                    break;
            }

            for (int o = 8; o + 4 <= d.Length; o += 4)
            {
                byte a = k.H[o / 2], b = k.H[o / 2 + 1];
                if (a == Num32 && b == Num32) { Swap(d, o, 4); continue; }
                if (a == Num16 || a == Num32) Swap(d, o, 2);
                if (b == Num16 || b == Num32) Swap(d, o + 2, 2);
            }
            Encoding.ASCII.GetBytes("NYR").CopyTo(d, 0);
            ptrs = f.Ptrs;                           // the same fields; their values are written big-endian when the package is laid out
            return d;
        }

        static void Swap(byte[] b, int o, int n) { Array.Reverse(b, o, n); }

        /// <summary>A file name of a converted PSP file, given the 360's extension (the same length, so in place).</summary>
        static void Rename(byte[] d, int start, int end)
        {
            if (end - start < 5 || d[end - 4] != (byte)'.') return;
            string ext = Encoding.ASCII.GetString(d, end - 4, 4);
            if (Pc) ext = ext == ".xnj" ? ".unj" : ext == ".xnt" ? ".unt" : ext == ".xnm" ? ".unm" : ext == ".xnv" ? ".unv" : ext == ".xna" ? ".una" : ext == ".xnr" ? ".unr" : ext;      // a PC map's names (added 2026-12-22)
            string to = ext == ".unj" ? ".ynj" : ext == ".unt" ? ".ynt" : ext == ".unm" ? ".ynm" : ext == ".unv" ? ".ynv" : ext == ".una" ? ".yna" : ext == ".unr" ? ".ynr" : ext == ".gim" || ext == ".uvr" ? ".xvr" : null;      // .uvr: PSPI's pictures (2026-12-19)
            if (to != null) Encoding.ASCII.GetBytes(to).CopyTo(d, end - 4);
        }

        static uint Be(byte[] d, int o) => o >= 0 && o + 4 <= d.Length ? (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]) : 0;
        static int Be16(byte[] d, int o) => d[o] << 8 | d[o + 1];
        static float BeF(byte[] d, int o) => BitConverter.ToSingle(BitConverter.GetBytes(Be(d, o)), 0);
        static void Fail(string name, string why) => throw new Exception(name + ": " + why);

        /// <summary>
        /// A converted table read the 360's way, as the game does: every pointer inside the file, every name ending in a zero, and per kind:
        /// LndBlock's block links inside its blocks; LndRoute's links inside its nodes and positions finite; collision's triangle corners
        /// inside its vertices, its vertices finite, its grid's children and cells inside it. Throws when not.
        /// </summary>
        public static void Check(string name, byte[] d, List<KeyValuePair<int, int>> ptrs)
        {
            foreach (var p in ptrs) if (p.Value < 0 || p.Value > d.Length) Fail(name, "a pointer outside the file");   // LndCommon points at the end (its float in the padding, as the 360's own)
            int root = (int)Be(d, 8);
            if (root < 0x10 || root >= d.Length) Fail(name, "its root outside the file");
            switch (name)
            {
                case "LndBlock.rel":
                    {
                        int n = (int)Be(d, (int)Be(d, root + 4)), at = (int)Be(d, (int)Be(d, root + 4) + 4);
                        if (n < 0 || at + 0x30L * n > d.Length) Fail(name, "blocks outside the file");
                        for (int i = 0; i < n; i++)
                        {
                            int e = at + 0x30 * i;
                            for (int c = 0; c < 3; c++) { float v = BeF(d, e + 4 * c); if (float.IsNaN(v) || float.IsInfinity(v)) Fail(name, "a block position that is not a number"); }
                            int self = Be16(d, e + 0x12);
                            if (self != 0xFFFF && (self & 0x3FFF) >= 0x1000) Fail(name, "a block number out of range (" + self + ")");     // bit 0x4000: a flag some PSP blocks carry
                        }
                    }
                    break;
                case "LndRoute.rel":
                    {
                        int n = (d.Length - root) / 0x94;
                        for (int i = 0; i < n; i++)
                        {
                            int e = root + 0x94 * i;
                            for (int c = 0; c < 16; c++) { int l = (int)Be(d, e + 4 + 4 * c); if (l != -1 && (l < 0 || l >= n)) Fail(name, "a route link outside its " + n + " nodes (" + l + ")"); }
                            for (int c = 0; c < 3; c++) { float v = BeF(d, e + 0x84 + 4 * c); if (float.IsNaN(v) || float.IsInfinity(v) || Math.Abs(v) > 1e6) Fail(name, "a route position that is not a place"); }
                        }
                    }
                    break;
                case "collision.ynr":
                    {
                        int nv = (int)Be(d, root), pv = (int)Be(d, root + 4), nt = (int)Be(d, root + 8), pt = (int)Be(d, root + 12);
                        if (nv < 0 || nt < 0 || pv + 12L * nv > d.Length || pt + 16L * nt > d.Length) Fail(name, "vertices or triangles outside the file");
                        for (int i = 0; i < 3 * nv; i++) { float v = BeF(d, pv + 4 * i); if (float.IsNaN(v) || float.IsInfinity(v) || Math.Abs(v) > 1e6) Fail(name, "a vertex that is not a place"); }
                        for (int i = 0; i < nt; i++) for (int c = 0; c < 3; c++) if (Be16(d, pt + 16 * i + 2 * c) >= nv) Fail(name, "a triangle corner outside its " + nv + " vertices");
                        int ng = (int)Be(d, root + 0x28), pl = (int)Be(d, root + 0x2C);
                        for (int i = 0; i < ng; i++)
                        {
                            int q = (int)Be(d, pl + 8 * i + 4), g = (int)Be(d, q + 4);
                            int nn = (int)Be(d, g), nc = (int)Be(d, g + 4), pn = (int)Be(d, g + 8), pc = (int)Be(d, g + 12), ni = (int)Be(d, g + 16), pi = (int)Be(d, g + 20);
                            if (pn + 0x1CL * nn > d.Length || pc + 4L * nc > d.Length || pi + 2L * ni > d.Length) Fail(name, "its grid outside the file");
                            for (int j = 0; j < nn; j++)
                                for (int c = 0; c < 4; c++)
                                {
                                    int child = Be16(d, pn + 0x1C * j + 4 + 2 * c);
                                    if (d[pn + 0x1C * j + c] == 1 ? child >= nn : child >= nc) Fail(name, "a grid child outside the grid");
                                }
                            for (int j = 0; j < nc; j++) if (Be16(d, pc + 4 * j) + Be16(d, pc + 4 * j + 2) > ni) Fail(name, "a grid cell outside its triangle list");
                            for (int j = 0; j < ni; j++) if (Be16(d, pi + 2 * j) >= nt) Fail(name, "a grid triangle outside its " + nt + " triangles");
                        }
                    }
                    break;
            }
        }
    }
}
