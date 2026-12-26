using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// PSP models (.unj, NUOB) and texture lists (.unt, NUTL) to the 360's (.ynj NYOB, .ynt NYTL), added 2026-11-15 ("Models next").
    /// Read from the PSP's files and checked against the 368 models both versions share (Ageeta's en_xxx_1ndin: the same bones, the same box to 0.001).
    ///
    /// Both: a 16-byte header {id, size after 8, root offset, version}, pointers are the package body's offsets (listed in its pointer table).
    /// Root: centre xyz, radius, {nMaterial, pMaterial}, {nVertexList, pVertexList}, {nPrimitiveList, pPrimitiveList}, {nNode, depth, pNode},
    /// {nMatrixPalette, nSubobject, pSubobject}, u32 at +0x40 (0x44 bytes on the 360; the PSP adds a count and a box).
    /// Nodes (0x90 each) and subobjects {type, nMeshset, pMeshset, nTexture, pTexture} are the same in both, the 360's big-endian.
    /// Meshsets: centre, radius, flags, matrix, material, vertex list, primitive list (0x24 on the PSP; the 360 adds a u32, its place in the subobject).
    ///
    /// The PSP's own parts:
    ///  - vertex list info {+0 flags, +4 the PSP chip's vertex type, +8 bytes of weights, uv, colour, normal, +C position, stride, strip count,
    ///    +10 strip lengths (u32), +14 data, +18 bone list (u32), +1C bone count, +20 vertex count, +2C scale for 8/16-bit positions}. Vertex type: uv
    ///    bits 0-1, colour 2-4 (4 RGB565, 5 RGBA5551, 6 RGBA4444, 7 RGBA8888), normal 5-6, position 7-8, weights 9-10 (1 8-bit, 2 16-bit, 3 float),
    ///    weight count 14-16 (+1); each part aligned to its own size. 8-bit numbers are /128 (positions and normals /127), 16-bit /32768, positions
    ///    then times the scale. The vertices are one triangle strip a list; the primitive lists are empty.
    ///  - material info {+0 u32 (low 16 bits: the 360's flags bits 1-4), +4, +8, then the chip's command words (8-bit command, 24-bit value) up
    ///    to RET (0x0B), then the texture's number (-1: none)}. Used: 54 emissive, 55 ambient, 56 diffuse, 57 specular (0xBBGGRR), 58 alpha,
    ///    5B specular power (24-bit float), 21 blend on, 22 alpha test on, 23 depth test on, DB alpha test, DE depth test, DF blend mode, E0/E1 fixed
    ///    colours, E7 depth writes off, 48/49/4A/4B uv scale and offset.
    /// The 360's: vertex list info {format 0x10000 | 1 | 2 normal | 8 colour | 0x7000 weights, layout (2 position, 8 three weights, 0x10 normal, 0x40
    /// colour ARGB, 0x100 uv), stride, count, data, bone count, bone list}; floats, in that order. Primitive list info {0x4810, index count, strip
    /// count, strip lengths (u16), indices (u16)}. Material {type 0x11 textured / 0, info {flags, 0, colours, render states, texture}}: colours
    /// 0x50 bytes (diffuse, ambient, specular, emissive RGBA, power), render states 0x40 (blend on, source, destination, 0, operation, 0, alpha
    /// test on, function, reference, depth test on, function, depth write; OpenGL numbers), texture {0x400C0101, number, 0x80000000, 0, 1.0, 0,
    /// 0x00040001, 0}.
    /// </summary>
    static class Models
    {
        /// <summary>A file inside a package: its bytes and its pointer fields (offset in the file -> offset in the file it points at).</summary>
        public sealed class Inner
        {
            public string Name;
            public byte[] Lead, Sub, Bytes;
            public List<KeyValuePair<int, int>> Ptrs = new List<KeyValuePair<int, int>>();
            public bool BigEndian;
        }

        // ------------------------------------------------------------ reading the PSP's (pointers already made file-relative)

        sealed class R
        {
            public byte[] D;
            public R(byte[] d) { D = d; }
            public uint U(int o) => o >= 0 && o + 4 <= D.Length ? BitConverter.ToUInt32(D, o) : 0;
            public int I(int o) => (int)U(o);
            public float F(int o) => o >= 0 && o + 4 <= D.Length ? BitConverter.ToSingle(D, o) : 0;
            public short S(int o) => BitConverter.ToInt16(D, o);
        }

        // ------------------------------------------------------------ writing the 360's

        sealed class W
        {
            readonly List<byte> b = new List<byte>();
            public readonly List<KeyValuePair<int, int>> Ptrs = new List<KeyValuePair<int, int>>();
            public int Pos => b.Count;
            public void Align(int a = 16) { while (b.Count % a != 0) b.Add(0); }
            public int U(uint v) { int at = b.Count; b.Add((byte)(v >> 24)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 8)); b.Add((byte)v); return at; }
            public int I(int v) => U((uint)v);
            public int F(float f) => U(BitConverter.ToUInt32(BitConverter.GetBytes(f), 0));
            public void H(int v) { b.Add((byte)(v >> 8)); b.Add((byte)v); }
            public int P(int target) { int at = U(target < 0 ? 0 : (uint)target); if (target >= 0) Ptrs.Add(new KeyValuePair<int, int>(at, target)); return at; }
            public void SetF(int at, float f) => Set(at, BitConverter.ToUInt32(BitConverter.GetBytes(f), 0));
            public void Set(int at, uint v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }
            public void SetP(int at, int target) { Set(at, (uint)target); Ptrs.Add(new KeyValuePair<int, int>(at, target)); }
            public void Raw(byte[] d) { b.AddRange(d); }
            public byte[] Bytes() => b.ToArray();
        }

        sealed class Vert { public float X, Y, Z, Nx, Ny, Nz, U, V; public uint Argb; public float[] W; }

        static float F24(uint v) => BitConverter.ToSingle(BitConverter.GetBytes((v & 0xFFFFFF) << 8), 0);

        /// <summary>A PSP .unj as the 360's .ynj (and its pointer fields). Throws when the file is not one this reads.</summary>
        public static byte[] Ynj(Inner f, out List<KeyValuePair<int, int>> ptrs)
        {
            var d = (byte[])f.Bytes.Clone();
            foreach (var p in f.Ptrs) BitConverter.GetBytes(p.Value).CopyTo(d, p.Key);      // pointers as offsets in this file
            var r = new R(d);
            if (Encoding.ASCII.GetString(d, 0, 4) != "NUOB") throw new Exception("not a NUOB");
            int root = r.I(8);
            int nMat = r.I(root + 16), pMat = r.I(root + 20), nV = r.I(root + 24), pV = r.I(root + 28);
            int nNode = r.I(root + 40), depth = r.I(root + 44), pNode = r.I(root + 48), nPal = r.I(root + 52), nSub = r.I(root + 56), pSub = r.I(root + 60);
            uint root40 = r.U(root + 0x40);
            var w = new W();
            for (int i = 0; i < 4; i++) w.U(0);          // header, filled in last

            // nodes: 0x90 each, the same fields; two pairs of 16-bit numbers at +4 and +8
            w.Align();
            int nodesAt = w.Pos;
            for (int k = 0; k < nNode; k++)
            {
                int n = pNode + 0x90 * k;
                w.U(r.U(n));
                w.H(r.S(n + 4)); w.H(r.S(n + 6)); w.H(r.S(n + 8)); w.H(r.S(n + 10));
                for (int o = 12; o < 0x90; o += 4) w.U(r.U(n + o));
            }

            // materials
            var matInfo = new int[nMat];
            var matTex = new int[nMat];
            var matUv = new float[nMat][];      // the GE's texture scale and offset (48 U scale, 49 V scale, 4A U offset, 4B V offset): uv * scale + offset
            for (int i = 0; i < nMat; i++)
            {
                int info = r.I(pMat + 8 * i + 4);
                uint head = r.U(info);
                uint amb = 0xFFFFFF, dif = 0xFFFFFF, spe = 0, emi = 0, alpha = 0xFF;
                float power = 8;
                bool blend = false, atest = false, ztest = true, zwrite = true;
                uint blendMode = 0x32, fixA = 0, fixB = 0xFFFFFF, atestV = 0xFF0006, ztestV = 6;
                int tex = -1;
                float us = 1, vs = 1, uo = 0, vo = 0;
                for (int o = info + 0xC; o + 4 <= d.Length && o < info + 0x400; o += 4)
                {
                    uint c = r.U(o), cmd = c >> 24, v = c & 0xFFFFFF;
                    if (cmd == 0x0B) { tex = LayerTexture(r, d, info, o, head); break; }
                    switch (cmd)
                    {
                        case 0x54: emi = v; break;
                        case 0x55: amb = v; break;
                        case 0x56: dif = v; break;
                        case 0x57: spe = v; break;
                        case 0x58: alpha = v & 0xFF; break;
                        case 0x5B: power = F24(v); break;
                        case 0x21: blend = (v & 1) != 0; break;
                        case 0x22: atest = (v & 1) != 0; break;
                        case 0x23: ztest = (v & 1) != 0; break;
                        case 0xDB: atestV = v; break;
                        case 0xDE: ztestV = v; break;
                        case 0xDF: blendMode = v; break;
                        case 0xE0: fixA = v; break;
                        case 0xE1: fixB = v; break;
                        case 0xE7: zwrite = (v & 1) == 0; break;
                        case 0x48: us = F24(v); break;
                        case 0x49: vs = F24(v); break;
                        case 0x4A: uo = F24(v); break;
                        case 0x4B: vo = F24(v); break;
                    }
                }
                matTex[i] = tex;
                matUv[i] = new[] { us, vs, uo, vo };
                w.Align();
                int col = w.Pos;
                void Rgba(uint bgr, float a) { w.F((bgr & 0xFF) / 255f); w.F((bgr >> 8 & 0xFF) / 255f); w.F((bgr >> 16 & 0xFF) / 255f); w.F(a); }
                Rgba(dif, alpha / 255f); Rgba(amb, 1); Rgba(spe, 1); Rgba(emi, 0);
                w.F(power); w.U(0); w.U(0); w.U(0);
                int rs = w.Pos;
                w.U(blend ? 1u : 0u); w.U(BlendFactor(blendMode & 0xF, fixA, true)); w.U(BlendFactor(blendMode >> 4 & 0xF, fixB, false)); w.U(0);
                w.U(BlendOp(blendMode >> 8 & 0xF)); w.U(0);
                w.U(atest ? 1u : 0u); w.U(0x200 + Compare(atestV & 7, false)); w.U(atestV >> 8 & 0xFF);
                w.U(ztest ? 1u : 0u); w.U(0x200 + Compare(ztestV & 7, true)); w.U(zwrite ? 1u : 0u);
                w.U(0); w.U(0); w.U(0); w.U(0);
                int td = -1;
                if (tex >= 0)
                {
                    td = w.Pos;
                    w.U(0x400C0101); w.I(tex); w.U(0x80000000); w.U(0); w.F(1); w.U(0); w.U(0x00040001); w.U(0);
                }
                matInfo[i] = w.Pos;
                // flags: 0x20 | the PSP head's low bits << 1, and 0x10 on a material with a texture: the beta's own maps set it on almost every textured
                // material (cg0001/cx0001: 0x34/0x3C/0x3E = ours 0x24/0x2C/0x2E + 0x10); without it the game drew PSP maps in their material colour,
                // grey (creator 2026-11-20: 'The textures for the map are ... grey. In the actual map its supposed to be red and grey')
                w.U(0x20u | (head & 0xF) << 1 | (tex >= 0 ? TexturedFlag : 0u)); w.U(0); w.P(col); w.P(rs); w.P(td); w.U(0); w.U(0); w.U(0);
            }
            w.Align();
            int matArray = w.Pos;
            for (int i = 0; i < nMat; i++) { w.U(matTex[i] >= 0 ? 0x11u : 0u); w.P(matInfo[i]); }

            // The PSP keeps uvs in 0..1 and tiles a texture with the material's GE scale and offset; the 360 has no such setting, so the scale goes into
            // the uvs (2026-11-20, creator: Plant Recovery's walls in smooth colour: one texture stretched over a whole wall). A vertex list takes the
            // transform of the first meshset's material that draws it (beta sn1200's own sn_xxx_dvn_0id00_d1 has uvs up to 6.0).
            var listUv = new float[nV][];
            for (int s = 0; s < nSub; s++)
            {
                int so = pSub + 20 * s, nMs = r.I(so + 4), pMs = r.I(so + 8);
                for (int k = 0; k < nMs; k++)
                {
                    int m = pMs + 0x24 * k, mat = r.I(m + 24), vl = r.I(m + 28);
                    if (vl >= 0 && vl < nV && listUv[vl] == null && mat >= 0 && mat < nMat) listUv[vl] = matUv[mat];
                }
            }
            // vertex lists, and a primitive list each (one strip)
            var vInfo = new int[nV];
            var pInfo = new int[nV];
            for (int i = 0; i < nV; i++)
            {
                int info = r.I(pV + 8 * i + 4);
                var verts = ReadVerts(r, info, out bool hasN, out bool hasC, out bool hasUv, out int nW, out int nStrips, out List<int> strips);
                int nb = r.I(info + 0x1C), pb = r.I(info + 0x18);
                bool skin = nW > 0 && nb > 0;
                uint layout = 2u | (skin ? 8u : 0) | (hasN ? 0x10u : 0) | (hasC ? 0x40u : 0) | (hasUv ? 0x100u : 0);
                int stride = 12 + (skin ? 12 : 0) + (hasN ? 12 : 0) + (hasC ? 4 : 0) + (hasUv ? 8 : 0);
                uint format = 0x10001u | (hasN ? 2u : 0) | (hasC ? 8u : 0) | (skin ? 0x7000u : 0);
                w.Align();
                int data = w.Pos;
                foreach (var v in verts)
                {
                    w.F(v.X); w.F(v.Y); w.F(v.Z);
                    if (skin) { w.F(v.W[0]); w.F(v.W.Length > 1 ? v.W[1] : 0); w.F(v.W.Length > 2 ? v.W[2] : 0); }
                    if (hasN) { w.F(v.Nx); w.F(v.Ny); w.F(v.Nz); }
                    if (hasC) w.U(v.Argb);
                    if (hasUv) { var t = listUv[i]; if (t == null) { w.F(v.U); w.F(v.V); } else { w.F(v.U * t[0] + t[2]); w.F(v.V * t[1] + t[3]); } }
                }
                int bones = -1;
                if (skin) { bones = w.Pos; for (int k = 0; k < nb; k++) w.U(r.U(pb + 4 * k)); }
                w.Align();
                vInfo[i] = w.Pos;
                w.U(format); w.U(layout); w.I(stride); w.I(verts.Count); w.P(data); w.I(skin ? nb : 0); w.P(bones);
                for (int k = 0; k < 5; k++) w.U(0);
                // the strips, as indices into this list
                int lens = w.Pos;
                foreach (var s in strips) w.H(s);
                w.Align(4);
                int idx = w.Pos;
                for (int k = 0; k < verts.Count; k++) w.H(k);
                w.Align(4);
                pInfo[i] = w.Pos;
                w.U(0x4810); w.I(verts.Count); w.I(strips.Count); w.P(lens); w.P(idx); w.U(0); w.U(0); w.U(0);      // eight words: the game writes its own into the sixth and seventh (825C6954)
            }
            w.Align();
            int vArray = w.Pos;
            for (int i = 0; i < nV; i++) { w.U(1); w.P(vInfo[i]); }
            int pArray = w.Pos;
            for (int i = 0; i < nV; i++) { w.U(1); w.P(pInfo[i]); }

            // subobjects and their meshsets (the primitive list is the vertex list's own)
            var msAt = new int[nSub];
            var texAt = new int[nSub];
            for (int s = 0; s < nSub; s++)
            {
                int so = pSub + 20 * s, nMs = r.I(so + 4), pMs = r.I(so + 8), nT = r.I(so + 12), pT = r.I(so + 16);
                w.Align();
                msAt[s] = w.Pos;
                for (int k = 0; k < nMs; k++)
                {
                    int m = pMs + 0x24 * k;
                    for (int o = 0; o < 16; o += 4) w.U(r.U(m + o));
                    w.U(r.U(m + 16)); w.U(r.U(m + 20)); w.U(r.U(m + 24)); w.U(r.U(m + 28)); w.U(r.U(m + 28)); w.I(k);
                }
                texAt[s] = -1;
                if (nT > 0 && pT > 0) { texAt[s] = w.Pos; for (int k = 0; k < nT; k++) w.U(r.U(pT + 4 * k)); }
            }
            w.Align();
            int subArray = w.Pos;
            for (int s = 0; s < nSub; s++)
            {
                int so = pSub + 20 * s;
                w.U(r.U(so)); w.I(r.I(so + 4)); w.P(msAt[s]); w.I(texAt[s] >= 0 ? r.I(so + 12) : 0); w.P(texAt[s]);
            }

            // the root
            w.Align();
            int rootAt = w.Pos;
            for (int o = 0; o < 16; o += 4) w.U(r.U(root + o));
            w.I(nMat); w.P(matArray); w.I(nV); w.P(vArray); w.I(nV); w.P(pArray);
            w.I(nNode); w.I(depth); w.P(nodesAt); w.I(nPal); w.I(nSub); w.P(subArray); w.U(root40);
            w.Align();
            var outBytes = w.Bytes();
            Encoding.ASCII.GetBytes("NYOB").CopyTo(outBytes, 0);
            uint size = (uint)(outBytes.Length - 8);
            outBytes[4] = (byte)(size >> 24); outBytes[5] = (byte)(size >> 16); outBytes[6] = (byte)(size >> 8); outBytes[7] = (byte)size;
            outBytes[8] = (byte)(rootAt >> 24); outBytes[9] = (byte)(rootAt >> 16); outBytes[10] = (byte)(rootAt >> 8); outBytes[11] = (byte)rootAt;
            ptrs = w.Ptrs;
            return outBytes;
        }

        /// <summary>
        /// Several converted shapes (Ynj's layout) as one (Rooms.cs: a PSP map's rooms as the beta's single 0000.ynj): every shape's materials,
        /// vertex lists and primitive lists one after another, the meshsets of each kind of subobject (0x101, 0x102, 0x104 ...) together, their
        /// material, vertex and primitive numbers moved on, and every texture number through its shape's remap (into the joined texture list).
        /// The first shape's node (a map room has one; its place isn't used to draw, the vertices are where they are in the map) stands for all;
        /// the centre and radius take in every shape's. matStart: each shape's first material in the joined list.
        /// </summary>
        public static byte[] JoinShapes(List<byte[]> shapes, List<int[]> texRemap, out List<KeyValuePair<int, int>> ptrs, out int[] matStart, out int verts)
        {
            uint U(byte[] d, int o) => Bin.Be32(d, o);
            var w = new W();
            for (int i = 0; i < 4; i++) w.U(0);
            matStart = new int[shapes.Count];
            verts = 0;
            var d0 = shapes[0];
            int r0 = (int)U(d0, 8);
            int nNode = (int)U(d0, r0 + 40), depth = (int)U(d0, r0 + 44), pNode0 = (int)U(d0, r0 + 48);
            if (nNode < 1) throw new Exception("a room with no node");
            w.Align();
            int nodesAt = w.Pos;
            for (int o = 0; o < 0x90 * nNode; o += 4) w.U(U(d0, pNode0 + o));

            var matInfo = new List<int>(); var matType = new List<uint>();
            var vInfo = new List<int>(); var pInfo = new List<int>();
            var vStart = new int[shapes.Count]; var pStart = new int[shapes.Count];
            int nPal = 0;
            float lox = float.MaxValue, loy = float.MaxValue, loz = float.MaxValue, hix = float.MinValue, hiy = float.MinValue, hiz = float.MinValue;
            var spheres = new List<float[]>();
            float vx0 = float.MaxValue, vy0 = float.MaxValue, vz0 = float.MaxValue, vx1 = float.MinValue, vy1 = float.MinValue, vz1 = float.MinValue;
            for (int s = 0; s < shapes.Count; s++)
            {
                var d = shapes[s];
                int root = (int)U(d, 8);
                if ((int)U(d, root + 40) != nNode) throw new Exception("rooms with different node counts");
                int nMat = (int)U(d, root + 16), pMat = (int)U(d, root + 20), nV = (int)U(d, root + 24), pV = (int)U(d, root + 28), nP = (int)U(d, root + 32), pP = (int)U(d, root + 36);
                nPal = Math.Max(nPal, (int)U(d, root + 52));
                var c = new[] { Bin.BeF(d, root), Bin.BeF(d, root + 4), Bin.BeF(d, root + 8), Bin.BeF(d, root + 12) };
                spheres.Add(c);
                lox = Math.Min(lox, c[0] - c[3]); loy = Math.Min(loy, c[1] - c[3]); loz = Math.Min(loz, c[2] - c[3]);
                hix = Math.Max(hix, c[0] + c[3]); hiy = Math.Max(hiy, c[1] + c[3]); hiz = Math.Max(hiz, c[2] + c[3]);
                matStart[s] = matInfo.Count; vStart[s] = vInfo.Count; pStart[s] = pInfo.Count;
                // materials {type, info}; info {flags, 0, colours (0x50), render states (0x40), texture (0x20: +4 its number), 0, 0, 0}
                for (int i = 0; i < nMat; i++)
                {
                    uint type = U(d, pMat + 8 * i);
                    int info = (int)U(d, pMat + 8 * i + 4), col = (int)U(d, info + 8), rs = (int)U(d, info + 12), td = (int)U(d, info + 16);
                    w.Align();
                    int colAt = w.Pos; for (int o = 0; o < 0x50; o += 4) w.U(U(d, col + o));
                    int rsAt = w.Pos; for (int o = 0; o < 0x40; o += 4) w.U(U(d, rs + o));
                    int tdAt = -1;
                    if (td > 0)
                    {
                        tdAt = w.Pos;
                        for (int o = 0; o < 0x20; o += 4)
                        {
                            uint v = U(d, td + o);
                            if (o == 4) { int t = (int)v; v = (uint)(t >= 0 && t < texRemap[s].Length ? texRemap[s][t] : t); }
                            w.U(v);
                        }
                    }
                    matInfo.Add(w.Pos); matType.Add(type);
                    w.U(U(d, info)); w.U(U(d, info + 4)); w.P(colAt); w.P(rsAt); w.P(tdAt); w.U(U(d, info + 20)); w.U(U(d, info + 24)); w.U(U(d, info + 28));
                }
                // vertex lists {format, layout, stride, count, data, bone count, bones, 5 x 0}
                for (int i = 0; i < nV; i++)
                {
                    int info = (int)U(d, pV + 8 * i + 4);
                    int stride = (int)U(d, info + 8), count = (int)U(d, info + 12), data = (int)U(d, info + 16), nb = (int)U(d, info + 20), pb = (int)U(d, info + 24);
                    verts += count;
                    for (int k = 0; k < count; k++)
                    {
                        float x = Bin.BeF(d, data + stride * k), y = Bin.BeF(d, data + stride * k + 4), z = Bin.BeF(d, data + stride * k + 8);
                        vx0 = Math.Min(vx0, x); vy0 = Math.Min(vy0, y); vz0 = Math.Min(vz0, z); vx1 = Math.Max(vx1, x); vy1 = Math.Max(vy1, y); vz1 = Math.Max(vz1, z);
                    }
                    w.Align();
                    int dataAt = w.Pos; w.Raw(d.Skip(data).Take(stride * count).ToArray());
                    int bonesAt = -1;
                    if (nb > 0 && pb > 0) { bonesAt = w.Pos; for (int k = 0; k < nb; k++) w.U(U(d, pb + 4 * k)); }
                    w.Align();
                    vInfo.Add(w.Pos);
                    w.U(U(d, info)); w.U(U(d, info + 4)); w.I(stride); w.I(count); w.P(dataAt); w.I(nb); w.P(bonesAt);
                    for (int k = 0; k < 5; k++) w.U(U(d, info + 28 + 4 * k));
                }
                // primitive lists {0x4810, index count, strip count, strip lengths (u16), indices (u16), 0, 0, 0}: 0x20 bytes, the last three words are the game's own
                for (int i = 0; i < nP; i++)
                {
                    int info = (int)U(d, pP + 8 * i + 4);
                    int nIdx = (int)U(d, info + 4), nStrip = (int)U(d, info + 8), pLen = (int)U(d, info + 12), pIdx = (int)U(d, info + 16);
                    w.Align(4);
                    int lens = w.Pos; w.Raw(d.Skip(pLen).Take(2 * nStrip).ToArray()); w.Align(4);
                    int idx = w.Pos; w.Raw(d.Skip(pIdx).Take(2 * nIdx).ToArray()); w.Align(4);
                    pInfo.Add(w.Pos);
                    w.U(U(d, info)); w.I(nIdx); w.I(nStrip); w.P(lens); w.P(idx); w.U(0); w.U(0); w.U(0);
                }
            }
            w.Align();
            int matArray = w.Pos;
            for (int i = 0; i < matInfo.Count; i++) { w.U(matType[i]); w.P(matInfo[i]); }
            w.Align();
            int vArray = w.Pos;
            for (int i = 0; i < vInfo.Count; i++) { w.U(1); w.P(vInfo[i]); }
            w.Align();
            int pArray = w.Pos;
            for (int i = 0; i < pInfo.Count; i++) { w.U(1); w.P(pInfo[i]); }

            // subobjects {type, nMeshset, meshsets, nTexture, textures}, one of each kind, in the order the kinds first come; meshsets (0x28)
            // {centre, radius, flags, node, matrix, material, vertex list, primitive list, place in the subobject}
            var kinds = new List<uint>();
            var sets = new Dictionary<uint, List<uint[]>>();
            var texs = new Dictionary<uint, List<uint>>();
            for (int s = 0; s < shapes.Count; s++)
            {
                var d = shapes[s];
                int root = (int)U(d, 8), nSub = (int)U(d, root + 56), pSub = (int)U(d, root + 60);
                for (int k = 0; k < nSub; k++)
                {
                    int so = pSub + 20 * k;
                    uint kind = U(d, so);
                    int nMs = (int)U(d, so + 4), pMs = (int)U(d, so + 8), nT = (int)U(d, so + 12), pT = (int)U(d, so + 16);
                    if (!sets.ContainsKey(kind)) { kinds.Add(kind); sets[kind] = new List<uint[]>(); texs[kind] = new List<uint>(); }
                    for (int m = 0; m < nMs; m++)
                    {
                        int ms = pMs + 0x28 * m;
                        var row = new uint[10];
                        for (int o = 0; o < 10; o++) row[o] = U(d, ms + 4 * o);
                        row[6] = (uint)((int)row[6] + matStart[s]);
                        row[7] = (uint)((int)row[7] + vStart[s]);
                        row[8] = (uint)((int)row[8] + pStart[s]);
                        sets[kind].Add(row);
                    }
                    for (int t = 0; t < nT && pT > 0; t++)
                    {
                        int n = (int)U(d, pT + 4 * t);
                        uint v = (uint)(n >= 0 && n < texRemap[s].Length ? texRemap[s][n] : n);
                        if (!texs[kind].Contains(v)) texs[kind].Add(v);
                    }
                }
            }
            var msAt = new Dictionary<uint, int>(); var texAt = new Dictionary<uint, int>();
            foreach (var kind in kinds)
            {
                w.Align();
                msAt[kind] = w.Pos;
                var rows = sets[kind];
                for (int m = 0; m < rows.Count; m++) { for (int o = 0; o < 9; o++) w.U(rows[m][o]); w.I(m); }
                texAt[kind] = -1;
                if (texs[kind].Count > 0) { texAt[kind] = w.Pos; foreach (var v in texs[kind]) w.U(v); }
            }
            w.Align();
            int subArray = w.Pos;
            foreach (var kind in kinds) { w.U(kind); w.I(sets[kind].Count); w.P(msAt[kind]); w.I(texs[kind].Count); w.P(texAt[kind]); }

            // the root: a sphere round every room's
            float cx = (lox + hix) / 2, cy = (loy + hiy) / 2, cz = (loz + hiz) / 2, rad = 0;
            foreach (var c in spheres) rad = Math.Max(rad, (float)Math.Sqrt((c[0] - cx) * (c[0] - cx) + (c[1] - cy) * (c[1] - cy) + (c[2] - cz) * (c[2] - cz)) + c[3]);
            // the node's own box (+0x70 centre from the node's place, +0x7C radius, +0x84 half sizes): the game draws the shape only while this is in
            // view (beta sn1200: node at 179.6,0,-19.6 + -474,79,381.4 = its root's centre -294.4,79,361.8, radius 1427.1). The first room's
            // covered only that room (sn7005: 0504's, r 154): the whole joined map went when the player looked away from it (creator 2026-11-20,
            // 0.6.177: 'When players go to look at back the starting door the map disappears', 'Same issue happens when looking at the end doors')
            if (vx1 >= vx0)
            {
                float bx = (vx0 + vx1) / 2, by = (vy0 + vy1) / 2, bz = (vz0 + vz1) / 2, hx = (vx1 - vx0) / 2, hy = (vy1 - vy0) / 2, hz = (vz1 - vz0) / 2;
                cx = bx; cy = by; cz = bz; rad = (float)Math.Sqrt(hx * hx + hy * hy + hz * hz);
                float nx = Bin.BeF(d0, pNode0 + 12), ny = Bin.BeF(d0, pNode0 + 16), nz = Bin.BeF(d0, pNode0 + 20);
                w.SetF(nodesAt + 0x70, cx - nx); w.SetF(nodesAt + 0x74, cy - ny); w.SetF(nodesAt + 0x78, cz - nz); w.SetF(nodesAt + 0x7C, rad);
                w.SetF(nodesAt + 0x84, hx); w.SetF(nodesAt + 0x88, hy); w.SetF(nodesAt + 0x8C, hz);
            }
            w.Align();
            int rootAt = w.Pos;
            w.F(cx); w.F(cy); w.F(cz); w.F(rad);
            w.I(matInfo.Count); w.P(matArray); w.I(vInfo.Count); w.P(vArray); w.I(pInfo.Count); w.P(pArray);
            w.I(nNode); w.I(depth); w.P(nodesAt); w.I(nPal); w.I(kinds.Count); w.P(subArray); w.U(U(d0, r0 + 0x40));
            w.Align();
            var outBytes = w.Bytes();
            Encoding.ASCII.GetBytes("NYOB").CopyTo(outBytes, 0);
            uint size = (uint)(outBytes.Length - 8);
            outBytes[4] = (byte)(size >> 24); outBytes[5] = (byte)(size >> 16); outBytes[6] = (byte)(size >> 8); outBytes[7] = (byte)size;
            outBytes[8] = (byte)(rootAt >> 24); outBytes[9] = (byte)(rootAt >> 16); outBytes[10] = (byte)(rootAt >> 8); outBytes[11] = (byte)rootAt;
            ptrs = w.Ptrs;
            return outBytes;
        }

        /// <summary>A texture list (NYTL, Ynt's layout) of these names, each entry's other words {+0, +8, +12, +16} given.</summary>
        public static byte[] TextureList(List<string> names, List<uint[]> words, out List<KeyValuePair<int, int>> ptrs)
        {
            var w = new W();
            for (int i = 0; i < 4; i++) w.U(0);
            int entries = w.Pos;
            for (int k = 0; k < names.Count; k++) { w.U(0); w.U(0); w.U(0); w.U(0); w.U(0); }
            int rootAt = w.Pos;
            w.I(names.Count); w.P(entries);
            var at = new int[names.Count];
            for (int k = 0; k < names.Count; k++) { at[k] = w.Pos; w.Raw(Encoding.ASCII.GetBytes(names[k] + "\0")); }
            w.Align();
            for (int k = 0; k < names.Count; k++)
            {
                int e = entries + 20 * k;
                w.Set(e, words[k][0]); w.SetP(e + 4, at[k]); w.Set(e + 8, words[k][1]); w.Set(e + 12, words[k][2]); w.Set(e + 16, words[k][3]);
            }
            var outBytes = w.Bytes();
            Encoding.ASCII.GetBytes("NYTL").CopyTo(outBytes, 0);
            uint size = (uint)(outBytes.Length - 8);
            outBytes[4] = (byte)(size >> 24); outBytes[5] = (byte)(size >> 16); outBytes[6] = (byte)(size >> 8); outBytes[7] = (byte)size;
            outBytes[8] = (byte)(rootAt >> 24); outBytes[9] = (byte)(rootAt >> 16); outBytes[10] = (byte)(rootAt >> 8); outBytes[11] = (byte)rootAt;
            ptrs = w.Ptrs;
            return outBytes;
        }

        static uint BlendFactor(uint f, uint fix, bool src)
        {
            // the PSP chip's factors -> OpenGL's (the 360 files' numbers); its fixed colours are only black or white here
            switch (f)
            {
                case 0: return src ? 0x306u : 0x300u;      // destination colour / source colour
                case 1: return src ? 0x307u : 0x301u;
                case 2: return 0x302;
                case 3: return 0x303;
                case 4: return 0x304;
                case 5: return 0x305;
                case 6: return 0x302;                        // doubled alphas: plain ones
                case 7: return 0x303;
                case 8: return 0x304;
                case 9: return 0x305;
                default: return (fix & 0xFFFFFF) == 0 ? 0u : 1u;
            }
        }

        static uint BlendOp(uint op) => op == 1 ? 0x800Au : op == 2 ? 0x800Bu : op == 3 ? 0x8007u : op == 4 ? 0x8008u : 0x8006u;

        /// <summary>The PSP chip's comparison (0 never, 1 always, 2 equal, 3 not equal, 4 less, 5 less or equal, 6 greater, 7 greater or equal) as
        /// OpenGL's minus 0x200. Depth on the PSP runs the other way, so its depth tests turn round (the 360's own files use less-or-equal).</summary>
        static uint Compare(uint c, bool depth)
        {
            if (depth) c = c == 4 ? 6u : c == 5 ? 7u : c == 6 ? 5u : c == 7 ? 5u : c;
            switch (c) { case 0: return 0; case 1: return 7; case 2: return 2; case 3: return 5; case 4: return 1; case 5: return 3; case 6: return 4; default: return 6; }
        }

        static int Al(int o, int a) => (o + a - 1) / a * a;

        static List<Vert> ReadVerts(R r, int info, out bool hasN, out bool hasC, out bool hasUv, out int nW, out int nStrips, out List<int> strips)
        {
            var d = r.D;
            uint vt = r.U(info + 4);
            int stride = d[info + 0xD], nS = d[info + 0xE], pS = r.I(info + 0x10), data = r.I(info + 0x14), count = r.I(info + 0x20);
            float scale = r.F(info + 0x2C);
            int tf = (int)(vt & 3), cf = (int)(vt >> 2 & 7), nf = (int)(vt >> 5 & 3), pf = (int)(vt >> 7 & 3), wf = (int)(vt >> 9 & 3), wc = (int)(vt >> 14 & 7) + 1;
            if (pf == 0) throw new Exception("a vertex list with no positions");
            if ((vt >> 11 & 3) != 0) throw new Exception("indexed vertices");
            int Sz(int f) => f == 1 ? 1 : f == 2 ? 2 : 4;
            int o = 0, wo = 0, uo = 0, co = 0, no = 0, po;
            if (wf != 0) { wo = 0; o = Sz(wf) * wc; }
            if (tf != 0) { o = Al(o, Sz(tf)); uo = o; o += 2 * Sz(tf); }
            if (cf != 0) { int cs = cf == 7 ? 4 : 2; o = Al(o, cs); co = o; o += cs; }
            if (nf != 0) { o = Al(o, Sz(nf)); no = o; o += 3 * Sz(nf); }
            o = Al(o, Sz(pf)); po = o; o += 3 * Sz(pf);
            int max = Math.Max(Math.Max(wf != 0 ? Sz(wf) : 1, tf != 0 ? Sz(tf) : 1), Math.Max(cf != 0 ? (cf == 7 ? 4 : 2) : 1, Math.Max(nf != 0 ? Sz(nf) : 1, Sz(pf))));
            if (Al(o, max) != stride) throw new Exception("vertex type " + vt.ToString("x") + ": size " + Al(o, max) + ", the list says " + stride);
            if (data + (long)count * stride > d.Length) throw new Exception("vertices past the end");
            float N(int f, int at) => f == 1 ? (sbyte)d[at] / 127f : f == 2 ? BitConverter.ToInt16(d, at) / 32767f : BitConverter.ToSingle(d, at);
            float T(int f, int at) => f == 1 ? d[at] / 128f : f == 2 ? BitConverter.ToUInt16(d, at) / 32768f : BitConverter.ToSingle(d, at);
            float Pz(int f, int at) => f == 1 ? (sbyte)d[at] / 127f * scale : f == 2 ? BitConverter.ToInt16(d, at) / 32768f * scale : BitConverter.ToSingle(d, at);
            float Wt(int f, int at) => f == 1 ? d[at] / 128f : f == 2 ? BitConverter.ToUInt16(d, at) / 32768f : BitConverter.ToSingle(d, at);
            var list = new List<Vert>(count);
            for (int k = 0; k < count; k++)
            {
                int q = data + k * stride;
                var v = new Vert { X = Pz(pf, q + po), Y = Pz(pf, q + po + Sz(pf)), Z = Pz(pf, q + po + 2 * Sz(pf)), Argb = 0xFFFFFFFF };
                if (nf != 0) { v.Nx = N(nf, q + no); v.Ny = N(nf, q + no + Sz(nf)); v.Nz = N(nf, q + no + 2 * Sz(nf)); }
                if (tf != 0) { v.U = T(tf, q + uo); v.V = T(tf, q + uo + Sz(tf)); }
                if (cf != 0) v.Argb = Colour(d, q + co, cf);
                if (wf != 0)
                {
                    var ws = new float[wc];
                    float sum = 0;
                    for (int j = 0; j < wc; j++) { ws[j] = Wt(wf, q + wo + j * Sz(wf)); sum += ws[j]; }
                    if (sum > 0) for (int j = 0; j < wc; j++) ws[j] /= sum;
                    v.W = ws;
                }
                list.Add(v);
            }
            hasN = nf != 0; hasC = cf != 0; hasUv = tf != 0; nW = wf != 0 ? wc : 0; nStrips = Math.Max(1, nS);
            strips = new List<int>();
            int left = count;
            for (int k = 0; k < nS && pS > 0; k++) { int n = r.I(pS + 4 * k); if (n <= 0 || n > left) break; strips.Add(n); left -= n; }
            if (strips.Count == 0 || left != 0) strips = new List<int> { count };
            return list;
        }

        const uint TexturedFlag = 0x10;

        static uint Colour(byte[] d, int at, int cf)
        {
            if (cf == 7) return (uint)(d[at + 3] << 24 | d[at] << 16 | d[at + 1] << 8 | d[at + 2]);
            int v = BitConverter.ToUInt16(d, at), r, g, b, a;
            if (cf == 4) { r = (v & 31) * 255 / 31; g = (v >> 5 & 63) * 255 / 63; b = (v >> 11 & 31) * 255 / 31; a = 255; }
            else if (cf == 5) { r = (v & 31) * 255 / 31; g = (v >> 5 & 31) * 255 / 31; b = (v >> 10 & 31) * 255 / 31; a = (v >> 15) != 0 ? 255 : 0; }
            else { r = (v & 15) * 17; g = (v >> 4 & 15) * 17; b = (v >> 8 & 15) * 17; a = (v >> 12 & 15) * 17; }
            return (uint)(a << 24 | r << 16 | g << 8 | b);
        }

        /// <summary>A PSP .unt (NUTL) as the 360's .ynt (NYTL): the same list, big-endian, the names .xvr.</summary>
        public static byte[] Ynt(Inner f, out List<KeyValuePair<int, int>> ptrs)
        {
            var d = (byte[])f.Bytes.Clone();
            foreach (var p in f.Ptrs) BitConverter.GetBytes(p.Value).CopyTo(d, p.Key);
            var r = new R(d);
            if (Encoding.ASCII.GetString(d, 0, 4) != "NUTL") throw new Exception("not a NUTL");
            int root = r.I(8), n = r.I(root), list = r.I(root + 4);
            var w = new W();
            for (int i = 0; i < 4; i++) w.U(0);
            var names = new int[n];
            var entries = w.Pos;
            for (int k = 0; k < n; k++) { w.U(0); w.U(0); w.U(0); w.U(0); w.U(0); }
            int rootAt = w.Pos;
            w.I(n); w.P(entries);
            for (int k = 0; k < n; k++)
            {
                int e = list + 20 * k, pn = r.I(e + 4);
                string s = "";
                if (pn > 0) { int z = pn; while (z < d.Length && d[z] != 0) z++; s = Encoding.ASCII.GetString(d, pn, z - pn); }
                if (s.EndsWith(".gim", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".uvr", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4) + ".xvr";
                names[k] = w.Pos;
                w.Raw(Encoding.ASCII.GetBytes(s + "\0"));
            }
            w.Align();
            var o = w.Bytes();
            var w2 = new W();
            w2.Raw(o);
            for (int k = 0; k < n; k++)
            {
                int e = list + 20 * k, at = entries + 20 * k;
                w2.Set(at, r.U(e));
                w2.SetP(at + 4, names[k]);
                w2.Set(at + 8, (uint)((ushort)r.S(e + 8) << 16 | (ushort)r.S(e + 10)));
                w2.Set(at + 12, r.U(e + 12)); w2.Set(at + 16, r.U(e + 16));
            }
            w2.Set(rootAt + 4, (uint)entries);
            var outBytes = w2.Bytes();
            Encoding.ASCII.GetBytes("NYTL").CopyTo(outBytes, 0);
            uint size = (uint)(outBytes.Length - 8);
            outBytes[4] = (byte)(size >> 24); outBytes[5] = (byte)(size >> 16); outBytes[6] = (byte)(size >> 8); outBytes[7] = (byte)size;
            outBytes[8] = (byte)(rootAt >> 24); outBytes[9] = (byte)(rootAt >> 16); outBytes[10] = (byte)(rootAt >> 8); outBytes[11] = (byte)rootAt;
            ptrs = new List<KeyValuePair<int, int>>(w.Ptrs);          // the root's list pointer
            ptrs.AddRange(w2.Ptrs);                                  // the names
            return outBytes;
        }

        /// <summary>
        /// The material's base texture number. The header {head, 0, one flag word a layer} says how many texture layers it has: (head >> 16) / 2
        /// (0x2xxxx one, 0x4xxxx two: a colour texture and an effect layer such as a reflection). Each layer is a GE list ending in RET (0x0B); the
        /// layers' texture numbers follow the last RET, the base one first (then a float each). The settings are read from the first layer.
        /// </summary>
        static int LayerTexture(R r, byte[] d, int info, int firstRet, uint head)
        {
            int layers = Math.Max(1, (int)(head >> 16) / 2), o = firstRet;
            for (int k = 1; k < layers; k++)
            {
                o += 4;
                while (o + 4 <= d.Length && o < info + 0x800 && r.U(o) >> 24 != 0x0B) o += 4;
            }
            return o + 8 <= d.Length ? r.I(o + 4) : -1;
        }

        /// <summary>The 0x20-byte "sub" of a converted file: the NN info chunk the 360 keeps there (NYIF, its size little-endian, the rest big-endian).</summary>
        public static byte[] InfoSub(byte[] pspSub, string id, int size, int nPtrs)
        {
            var s = new byte[0x20];
            Encoding.ASCII.GetBytes(id).CopyTo(s, 0);
            s[4] = 0x18;
            void Be(int o, uint v) { s[o] = (byte)(v >> 24); s[o + 1] = (byte)(v >> 16); s[o + 2] = (byte)(v >> 8); s[o + 3] = (byte)v; }
            Be(8, 1); Be(12, 0x20); Be(16, (uint)size); Be(20, (uint)(0x20 + size)); Be(24, (uint)((nPtrs * 4 + 0x10 + 15) & ~15)); Be(28, 1);   // the pointer chunk (header, count, pointers) on 16 bytes; version 1 (every 360 file)
            return s;
        }
    }
}
