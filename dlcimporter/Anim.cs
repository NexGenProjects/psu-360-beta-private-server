using System;
using System.Collections.Generic;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// PSP animations and bone names to the 360's (added 2026-11-15: "animations next"): .unm (NUMO, bone motions) -> .ynm, .unv (NUMA, material and
    /// uv motions) -> .ynv, .una (NUNN, bone names) -> .yna. Learned from the 2,770 motions both versions share (Ageeta's walk: the same size and links,
    /// each number byte-reversed): the 360's are the PSP's with every 32-bit number reversed, except
    ///  - the chunk header's size (bytes 4-7), little-endian in both (the NN chunk rule);
    ///  - text (the bone names), kept as it is;
    ///  - motion keys of tracks whose type has bit 0x02 (16-bit frame) and 0x10 (16-bit values): 16-bit numbers, each reversed on its own
    ///    (0x1012, 0x2012, 0x812, 0x3812 in the shared motions: 18,169 tracks with 16-bit units, every other type 32-bit).
    /// Motion: root {type, start, end, nSubmotion, pSubmotion, frame rate, ...}; submotion (0x28) {type, interpolation, id, start, end, key start,
    /// key end, nKey, key size, pKey}. Bone names: root {type, n, pList}; list {index, pName}.
    /// </summary>
    static class Anim
    {
        static void Swap4(byte[] b, int o) { byte t = b[o]; b[o] = b[o + 3]; b[o + 3] = t; t = b[o + 1]; b[o + 1] = b[o + 2]; b[o + 2] = t; }
        static void Swap2(byte[] b, int o) { byte t = b[o]; b[o] = b[o + 1]; b[o + 1] = t; }
        static int I(byte[] d, int o) => o >= 0 && o + 4 <= d.Length ? BitConverter.ToInt32(d, o) : 0;

        /// <summary>A PSP NUMO/NUMA/NUNN file as the 360's, with its pointer fields (the same as the PSP's).</summary>
        public static byte[] Convert(Models.Inner f, out List<KeyValuePair<int, int>> ptrs)
        {
            var d = (byte[])f.Bytes.Clone();
            foreach (var p in f.Ptrs) BitConverter.GetBytes(p.Value).CopyTo(d, p.Key);         // pointers as offsets in this file
            string id = Encoding.ASCII.GetString(d, 0, 4);
            bool pc = id[1] == 'X';
            if (id == "NXMO" || id == "NXMA" || id == "NXNN") id = "NU" + id.Substring(2);      // the PC's: the same layouts (Pc.cs, added 2026-12-22)
            if (id != "NUMO" && id != "NUMA" && id != "NUNN") throw new Exception("not a motion or name list (" + id + ")");
            int n4 = d.Length / 4;
            var how = new byte[n4];                  // 0: reverse the 32-bit number; 1: leave; 2: two 16-bit numbers
            how[1] = 1;                              // the size, little-endian on the 360 too
            int root = I(d, 8);
            if (id == "NUNN")
            {
                int n = I(d, root + 4), list = I(d, root + 8);
                for (int k = 0; k < n; k++)
                {
                    int name = I(d, list + 8 * k + 4);
                    if (name <= 0 || name >= d.Length) continue;
                    int z = name; while (z < d.Length && d[z] != 0) z++;
                    for (int w = name / 4; w <= z / 4 && w < n4; w++) how[w] = 1;
                }
            }
            else
            {
                int n = I(d, root + 12), subs = I(d, root + 16);
                for (int k = 0; k < n; k++)
                {
                    int s = subs + 0x28 * k;
                    uint type = (uint)I(d, s);
                    // a material motion's track names its material as two 16-bit numbers {material, layer}: the beta's own sn1200 0000.ynv has 00 15 00 00
                    // (material 21 of 39), where reversing the PSP's word as one number gave 00 00 00 0d (material 0; 2026-11-20, sn7005 0504.ynv)
                    // the PC's (NXMA): {material, layer} only on texture-layer tracks (type bits 0x1C00000), else one 32-bit number, as the 360's (added 2026-12-22)
                    if (id == "NUMA" && (!pc || (type & 0x1C00000) != 0)) Mark(how, s + 8, 2);
                    int nKey = I(d, s + 28), size = I(d, s + 32), keys = I(d, s + 36);
                    bool frame16 = (type & 2) != 0, value16 = (type & 0x10) != 0;
                    if (!frame16 && !value16) continue;
                    if (keys <= 0 || size <= 0 || keys + (long)nKey * size > d.Length) throw new Exception("keys past the end");
                    // 16-bit keys: every 16-bit number on its own; a 16-bit frame before 32-bit values: the frame and its padding
                    for (int j = 0; j < nKey; j++)
                    {
                        int at = keys + j * size;
                        if (value16) { for (int o = 0; o + 2 <= size; o += 2) Mark(how, at + o, 2); }
                        else { Mark(how, at, 2); }
                    }
                }
            }
            for (int w = 0; w < n4; w++)
            {
                int o = 4 * w;
                if (w == 0 || how[w] == 1) continue;
                if (how[w] == 2) { Swap2(d, o); Swap2(d, o + 2); }
                else Swap4(d, o);
            }
            Encoding.ASCII.GetBytes("NY").CopyTo(d, 0);
            ptrs = f.Ptrs;                         // the same fields; their values are written big-endian when the package is laid out
            return d;
        }

        static uint Be(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);
        static float BeF(byte[] d, int o) => BitConverter.ToSingle(BitConverter.GetBytes(Be(d, o)), 0);

        /// <summary>A converted motion read the 360's way: every track's keys inside the file, its frames in order and inside the motion
        /// (16-bit or float frames), its float values finite (tracks with bit 0x08 hold whole-number angles, as the 360's own do). Throws when not; a bone name list: every name inside the file.</summary>
        public static void Check(byte[] d, List<KeyValuePair<int, int>> ptrs)
        {
            int root = (int)Be(d, 8);
            if (d[3] == (byte)'N')
            {
                int n = (int)Be(d, root + 4), list = (int)Be(d, root + 8);
                for (int k = 0; k < n; k++) { int at = (int)Be(d, list + 8 * k + 4); if (at <= 0 || at >= d.Length) throw new Exception("a bone name outside the file"); }
                return;
            }
            float mStart = BeF(d, root + 4), mEnd = BeF(d, root + 8);
            int ns = (int)Be(d, root + 12), subs = (int)Be(d, root + 16);
            if (ns < 0 || subs < 0 || subs + 0x28L * ns > d.Length) throw new Exception("tracks outside the file");
            for (int k = 0; k < ns; k++)
            {
                int s = subs + 0x28 * k;
                uint type = Be(d, s);
                int nKey = (int)Be(d, s + 28), size = (int)Be(d, s + 32), keys = (int)Be(d, s + 36);
                if (nKey == 0) continue;
                if (nKey < 0 || size <= 0 || size > 0x100 || keys <= 0 || keys + (long)nKey * size > d.Length) throw new Exception("keys outside the file");
                bool frame16 = (type & 2) != 0, value16 = (type & 0x10) != 0;
                float last = float.MinValue;
                for (int j = 0; j < nKey; j++)
                {
                    int at = keys + j * size;
                    float f = frame16 ? (d[at] << 8 | d[at + 1]) : BeF(d, at);
                    if (float.IsNaN(f) || float.IsInfinity(f) || f < last) throw new Exception("frames out of order");
                    last = f;
                    if (!value16 && (type & 8) == 0) for (int o = 4; o + 4 <= size; o += 4) { float v = BeF(d, at + o); if (float.IsNaN(v) || float.IsInfinity(v)) throw new Exception("a value that is not a number (type " + type.ToString("x") + ", key " + size + ", " + Encoding.ASCII.GetString(d, 0, 4) + ")"); }
                }
            }
        }

        static void Mark(byte[] how, int at, int unit) { int w = at / 4; if (w < how.Length) how[w] = 2; }
    }
}
