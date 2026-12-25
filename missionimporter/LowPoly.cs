using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;

namespace MissionImporter
{
    /// <summary>What "Convert to low poly" aims for. Added 2026-12-22.</summary>
    public sealed class LowPolyOptions
    {
        /// <summary>At most this many triangles in the whole model (the beta's own props: barrel 166, savepoint about 400, a gate about 900).</summary>
        public int MaxTriangles = 1500;
        /// <summary>At most this many vertices (each vertex list keeps 16-bit indices, so never more than 65535 in one).</summary>
        public int MaxVertices = 3000;
        /// <summary>The longest side of a picture: a power of two, 64 to 512 (the beta's own map pictures are 64 to 256, a few 512).</summary>
        public int MaxTexture = 256;
        /// <summary>Pictures in 32-bit colour (ARGB8888) instead of 16-bit (RGB565, ARGB1555 or ARGB4444, as most of the beta's).</summary>
        public bool FullColour;
    }

    /// <summary>
    /// "Convert to low poly" (added 2026-12-22): cuts an imported model down with quadric edge collapses (Garland and Heckbert's error
    /// quadrics, the threshold sweep of Fast Quadric Mesh Simplification), fits its pictures to power-of-two sizes, and writes it as the 360's
    /// own map-object files in one package: an NMLB holding ob_*.ynt (NYTL) and ob_*.ynj (NYOB), then a TMLB holding its *.xvr pictures.
    ///
    /// The layout copies the beta's own props (Xbox 360 map objects such as ob_uxx_sd0_barrel01 in xf_sn_cg9012_00.nbl, read 2026-12-22):
    ///  - NYOB {"NYOB", u32 size after these 8 bytes little-endian, root offset, 0}; the rest big-endian, pointers as offsets in the package body.
    ///    Root {centre xyz, radius, nMaterial, pMaterial, nVertexList, pVertexList, nPrimitiveList, pPrimitiveList, nNode 1, depth 1, pNode,
    ///    nMatrix 1, nSubobject, pSubobject, texture count}. One node (0x90): type 0x2001CF, matrix 0, parent/child/sibling -1, no move, turn
    ///    or size, identity inverse matrix, centre, radius, 0, half sizes. Materials {0x11 textured / 0, info {0x34, 0, colours 0x50, render
    ///    states 0x40, texture 0x20, 0, 0, 0}}: colours diffuse, ambient, specular 0 0 0 1, emissive 0 0 0 1, power 8; render states {blend 1,
    ///    0x302, 0x303, 0, 0x8006, 0, alpha test 1, 0x204, 0, depth test 1, 0x203, depth write 1}; texture {0x400C0101, number, 0x80000000, 0,
    ///    1.0, 0, 0x00040001, 0}. Vertex lists {0x10009, layout 0x142 (position, ARGB colour, uv), stride 24, count, data, 0, 0, 5 x 0}, the
    ///    colour being baked light (the beta's reach 0xFF); primitive lists {0x4810, index count, 1 strip, its length, u16 indices, 0}, a strip
    ///    whose even triangles turn counter-clockwise seen from outside. Subobjects {0x101 opaque / 0x102 see-through, nMeshset, meshsets,
    ///    nTexture, textures}; meshsets {centre, radius, node 0, matrix 0, material, vertex list, primitive list, place}.
    ///  - NYTL {"NYTL", size LE, root, 0}, 20-byte entries {0, name, 0x10001, 0, 0}, root {count, entries}, then the names (with .xvr).
    ///  - An .xvr: entry sub GBIX {"GBIX", 8, u32 number, 0} + PVRT {"PVRT", u32 bytes + 0x28, format (5 RGB565, 2 ARGB1555, 4 ARGB4444,
    ///    6 ARGB8888), 0x70, 0, u16 width, u16 height} (little-endian), body {01 00 84 00, 0, 0, 2A, format, log2 w << 4 | 1, log2 h, 0, 1, 0,
    ///    u32 bytes} then the pixels in Z order, a square of the shorter side after another (dlcimporter/Textures.cs WritePvrt).
    ///  - Package: NMLB {"NMLB", 02 01, name bytes, header size, count, body size, 0, pointer bytes, key 0, TMLB header size, TMLB body size,
    ///    0, picture count}, 0x60-byte entries {"YNT\0"/"YNJ\0", 0x60 (0 for the last), name (0x20), body place, size, pointer start, pointer
    ///    bytes, NYIF sub}, body on 0x800, pointer table on 0x800; then the TMLB {"TMLB", 02 01, 0, header size, count, body size, 0, 0, 0},
    ///    entries {"NNVR", 0x60, name, place, size, 0, 0, GBIX+PVRT}, its body on 0x800. Nothing encrypted or compressed (server/Data/Nbl.cs).
    /// </summary>
    public static class LowPoly
    {
        // ============================================================ quadric edge collapse

        sealed class Q
        {
            public readonly double[] M = new double[10];
            public Q() { }
            public Q(double a, double b, double c, double d) { M[0] = a * a; M[1] = a * b; M[2] = a * c; M[3] = a * d; M[4] = b * b; M[5] = b * c; M[6] = b * d; M[7] = c * c; M[8] = c * d; M[9] = d * d; }
            public void Add(Q o) { for (int i = 0; i < 10; i++) M[i] += o.M[i]; }
            public static Q Sum(Q a, Q b) { var r = new Q(); for (int i = 0; i < 10; i++) r.M[i] = a.M[i] + b.M[i]; return r; }
            public double Det(int a11, int a12, int a13, int a21, int a22, int a23, int a31, int a32, int a33) =>
                M[a11] * M[a22] * M[a33] + M[a13] * M[a21] * M[a32] + M[a12] * M[a23] * M[a31] - M[a13] * M[a22] * M[a31] - M[a11] * M[a23] * M[a32] - M[a12] * M[a21] * M[a33];
            public double Error(double x, double y, double z) =>
                M[0] * x * x + 2 * M[1] * x * y + 2 * M[2] * x * z + 2 * M[3] * x + M[4] * y * y + 2 * M[5] * y * z + 2 * M[6] * y + M[7] * z * z + 2 * M[8] * z + M[9];
        }

        sealed class DV { public double X, Y, Z; public float U, V; public int Start, Count; public Q Q = new Q(); public bool Border; }
        sealed class DT { public int[] V = new int[3]; public double[] Err = new double[4]; public bool Deleted, Dirty; public double Nx, Ny, Nz; public int Mat; }
        struct Ref { public int T, K; }

        /// <summary>
        /// The model cut down to at most maxTris triangles (and maxVerts vertices). Seams (a place with two texture places) and open edges
        /// stay where they are while anything else can go; only when that is not enough do they collapse too (noted in Notes).
        /// </summary>
        public static ImportedModel Reduce(ImportedModel src, int maxTris, int maxVerts)
        {
            maxTris = Math.Max(4, maxTris);
            maxVerts = Math.Max(8, Math.Min(65535, maxVerts));
            var m = Copy(src);
            if (m.Tris.Count <= maxTris && m.Verts.Count <= maxVerts) return m;
            int target = maxTris;
            for (int round = 0; round < 6; round++)
            {
                m = Simplify(m, target);
                if (m.Verts.Count <= maxVerts && m.Tris.Count <= maxTris) break;
                target = Math.Max(4, Math.Min(target, (int)(m.Tris.Count * Math.Min(0.95, (double)maxVerts / Math.Max(1, m.Verts.Count)))));
            }
            m.SmoothNormals();
            return m;
        }

        static ImportedModel Copy(ImportedModel s) => new ImportedModel { Name = s.Name, SourcePath = s.SourcePath, Verts = new List<MVert>(s.Verts), Tris = new List<MTri>(s.Tris), Materials = s.Materials, Notes = new List<string>(s.Notes) };

        static ImportedModel Simplify(ImportedModel m, int target)
        {
            // work at unit size, so the error thresholds mean the same for a model in metres or in centimetres
            m.Bounds(out var x0, out var y0, out var z0, out var x1, out var y1, out var z1);
            double scale = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0) + (z1 - z0) * (z1 - z0));
            if (scale <= 0) scale = 1;
            var vs = m.Verts.Select(v => new DV { X = (v.X - x0) / scale, Y = (v.Y - y0) / scale, Z = (v.Z - z0) / scale, U = v.U, V = v.V }).ToList();
            var ts = m.Tris.Select(t => new DT { V = new[] { t.A, t.B, t.C }, Mat = t.Mat }).ToList();
            var refs = new List<Ref>();
            int deleted = 0;
            bool lockBorders = true;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int it = 0; it < 100; it++)
                {
                    if (ts.Count - deleted <= target) break;
                    if (it % 5 == 0) { Update(vs, ref ts, refs, it == 0 && pass == 0, ref deleted); }
                    foreach (var t in ts) t.Dirty = false;
                    double threshold = 1e-9 * Math.Pow(it + 3, 7);
                    var del0 = new List<bool>(); var del1 = new List<bool>();
                    for (int ti = 0; ti < ts.Count; ti++)
                    {
                        var t = ts[ti];
                        if (t.Err[3] > threshold || t.Deleted || t.Dirty) continue;
                        for (int j = 0; j < 3; j++)
                        {
                            if (t.Err[j] >= threshold) continue;
                            int i0 = t.V[j], i1 = t.V[(j + 1) % 3];
                            DV v0 = vs[i0], v1 = vs[i1];
                            if (v0.Border != v1.Border) continue;
                            if (lockBorders && v0.Border) continue;
                            Err(vs, i0, i1, out double px, out double py, out double pz);
                            Fill(del0, v0.Count); Fill(del1, v1.Count);
                            if (Flipped(vs, ts, refs, px, py, pz, i0, i1, v0, del0)) continue;
                            if (Flipped(vs, ts, refs, px, py, pz, i1, i0, v1, del1)) continue;
                            // the texture place moves along the edge with the corner
                            double ex = v1.X - v0.X, ey = v1.Y - v0.Y, ez = v1.Z - v0.Z, el = ex * ex + ey * ey + ez * ez;
                            double f = el > 0 ? Math.Max(0, Math.Min(1, ((px - v0.X) * ex + (py - v0.Y) * ey + (pz - v0.Z) * ez) / el)) : 0;
                            v0.U = (float)(v0.U + (v1.U - v0.U) * f); v0.V = (float)(v0.V + (v1.V - v0.V) * f);
                            v0.X = px; v0.Y = py; v0.Z = pz;
                            v0.Q.Add(v1.Q);
                            int start = refs.Count;
                            UpdateTris(vs, ts, refs, i0, v0, del0, ref deleted);
                            UpdateTris(vs, ts, refs, i0, v1, del1, ref deleted);
                            int count = refs.Count - start;
                            if (count <= v0.Count) { for (int k = 0; k < count; k++) refs[v0.Start + k] = refs[start + k]; refs.RemoveRange(start, count); }
                            else v0.Start = start;
                            v0.Count = count;
                            break;
                        }
                        if (ts.Count - deleted <= target) break;
                    }
                }
                if (ts.Count - deleted <= target * 1.25 || !lockBorders) break;
                lockBorders = false;      // still too many: seams and open edges may go too
                m.Notes.Add("the triangle count needed seams to collapse: a few small gaps may show along texture seams");
                Update(vs, ref ts, refs, false, ref deleted);
            }
            // compact: live triangles, the vertices they use
            var live = ts.Where(t => !t.Deleted).ToList();
            var map = new int[vs.Count];
            for (int i = 0; i < map.Length; i++) map[i] = -1;
            var outV = new List<MVert>();
            var outT = new List<MTri>();
            foreach (var t in live)
            {
                var c = new int[3];
                for (int j = 0; j < 3; j++)
                {
                    int vi = t.V[j];
                    if (map[vi] < 0) { var v = vs[vi]; map[vi] = outV.Count; outV.Add(new MVert { X = (float)(v.X * scale + x0), Y = (float)(v.Y * scale + y0), Z = (float)(v.Z * scale + z0), U = v.U, V = v.V, Ny = 1 }); }
                    c[j] = map[vi];
                }
                if (c[0] != c[1] && c[1] != c[2] && c[0] != c[2]) outT.Add(new MTri { A = c[0], B = c[1], C = c[2], Mat = t.Mat });
            }
            return new ImportedModel { Name = m.Name, SourcePath = m.SourcePath, Verts = outV, Tris = outT, Materials = m.Materials, Notes = m.Notes };
        }

        static void Fill(List<bool> l, int n) { l.Clear(); for (int i = 0; i < n; i++) l.Add(false); }

        static double Err(List<DV> vs, int a, int b, out double px, out double py, out double pz)
        {
            var q = Q.Sum(vs[a].Q, vs[b].Q);
            bool border = vs[a].Border && vs[b].Border;
            double det = q.Det(0, 1, 2, 1, 4, 5, 2, 5, 7);
            if (Math.Abs(det) > 1e-15 && !border)
            {
                px = -1 / det * q.Det(1, 2, 3, 4, 5, 6, 5, 7, 8);
                py = 1 / det * q.Det(0, 2, 3, 1, 5, 6, 2, 7, 8);
                pz = -1 / det * q.Det(0, 1, 3, 1, 4, 6, 2, 5, 8);
                // a far point means a near-flat quadric: keep to the edge instead
                double ex = vs[b].X - vs[a].X, ey = vs[b].Y - vs[a].Y, ez = vs[b].Z - vs[a].Z, el = Math.Sqrt(ex * ex + ey * ey + ez * ez);
                double mx = (vs[a].X + vs[b].X) / 2, my = (vs[a].Y + vs[b].Y) / 2, mz = (vs[a].Z + vs[b].Z) / 2;
                if (Math.Sqrt((px - mx) * (px - mx) + (py - my) * (py - my) + (pz - mz) * (pz - mz)) <= el * 2 + 1e-9) return q.Error(px, py, pz);
            }
            DV A = vs[a], B = vs[b];
            double e1 = q.Error(A.X, A.Y, A.Z), e2 = q.Error(B.X, B.Y, B.Z), cx = (A.X + B.X) / 2, cy = (A.Y + B.Y) / 2, cz = (A.Z + B.Z) / 2, e3 = q.Error(cx, cy, cz);
            double e = Math.Min(e1, Math.Min(e2, e3));
            if (e == e1) { px = A.X; py = A.Y; pz = A.Z; } else if (e == e2) { px = B.X; py = B.Y; pz = B.Z; } else { px = cx; py = cy; pz = cz; }
            return e;
        }

        static bool Flipped(List<DV> vs, List<DT> ts, List<Ref> refs, double px, double py, double pz, int i0, int i1, DV v0, List<bool> del)
        {
            for (int k = 0; k < v0.Count; k++)
            {
                var r = refs[v0.Start + k];
                var t = ts[r.T];
                if (t.Deleted) continue;
                int id1 = t.V[(r.K + 1) % 3], id2 = t.V[(r.K + 2) % 3];
                if (id1 == i1 || id2 == i1) { del[k] = true; continue; }
                double ax = vs[id1].X - px, ay = vs[id1].Y - py, az = vs[id1].Z - pz, bx = vs[id2].X - px, by = vs[id2].Y - py, bz = vs[id2].Z - pz;
                double la = Math.Sqrt(ax * ax + ay * ay + az * az), lb = Math.Sqrt(bx * bx + by * by + bz * bz);
                if (la <= 0 || lb <= 0) return true;
                ax /= la; ay /= la; az /= la; bx /= lb; by /= lb; bz /= lb;
                if (Math.Abs(ax * bx + ay * by + az * bz) > 0.999) return true;
                double nx = ay * bz - az * by, ny = az * bx - ax * bz, nz = ax * by - ay * bx, ln = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (ln <= 0) return true;
                del[k] = false;
                if ((nx * t.Nx + ny * t.Ny + nz * t.Nz) / ln < 0.2) return true;
            }
            return false;
        }

        static void UpdateTris(List<DV> vs, List<DT> ts, List<Ref> refs, int i0, DV v, List<bool> del, ref int deleted)
        {
            for (int k = 0; k < v.Count; k++)
            {
                var r = refs[v.Start + k];
                var t = ts[r.T];
                if (t.Deleted) continue;
                if (del[k]) { t.Deleted = true; deleted++; continue; }
                t.V[r.K] = i0;
                t.Dirty = true;
                t.Err[0] = Err(vs, t.V[0], t.V[1], out _, out _, out _);
                t.Err[1] = Err(vs, t.V[1], t.V[2], out _, out _, out _);
                t.Err[2] = Err(vs, t.V[2], t.V[0], out _, out _, out _);
                t.Err[3] = Math.Min(t.Err[0], Math.Min(t.Err[1], t.Err[2]));
                refs.Add(r);
            }
        }

        /// <summary>Drops deleted triangles, and rebuilds each vertex's triangle list; the first time also the quadrics, edge errors and borders.</summary>
        static void Update(List<DV> vs, ref List<DT> ts, List<Ref> refs, bool first, ref int deleted)
        {
            ts = ts.Where(t => !t.Deleted).ToList();
            deleted = 0;
            var tl = ts;
            void Refs()
            {
                foreach (var v in vs) { v.Start = 0; v.Count = 0; }
                foreach (var t in tl) foreach (int i in t.V) vs[i].Count++;
                int s = 0; foreach (var v in vs) { v.Start = s; s += v.Count; v.Count = 0; }
                refs.Clear();
                for (int i = 0; i < s; i++) refs.Add(default(Ref));
                for (int ti = 0; ti < tl.Count; ti++) for (int k = 0; k < 3; k++) { var v = vs[tl[ti].V[k]]; refs[v.Start + v.Count] = new Ref { T = ti, K = k }; v.Count++; }
            }
            Refs();
            if (!first) return;
            // borders: an edge only one triangle has
            foreach (var v in vs) v.Border = false;
            for (int i = 0; i < vs.Count; i++)
            {
                var v = vs[i];
                var seen = new Dictionary<int, int>();
                for (int k = 0; k < v.Count; k++)
                {
                    var t = ts[refs[v.Start + k].T];
                    foreach (int id in t.V) { if (id == i) continue; seen.TryGetValue(id, out int c); seen[id] = c + 1; }
                }
                foreach (var kv in seen) if (kv.Value == 1) { v.Border = true; vs[kv.Key].Border = true; }
            }
            foreach (var v in vs) v.Q = new Q();
            foreach (var t in ts)
            {
                DV a = vs[t.V[0]], b = vs[t.V[1]], c = vs[t.V[2]];
                double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, wx = c.X - a.X, wy = c.Y - a.Y, wz = c.Z - a.Z;
                double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx, l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (l > 0) { nx /= l; ny /= l; nz /= l; }
                t.Nx = nx; t.Ny = ny; t.Nz = nz;
                var q = new Q(nx, ny, nz, -(nx * a.X + ny * a.Y + nz * a.Z));
                foreach (int i in t.V) vs[i].Q.Add(q);
            }
            foreach (var t in ts)
            {
                for (int j = 0; j < 3; j++) t.Err[j] = Err(vs, t.V[j], t.V[(j + 1) % 3], out _, out _, out _);
                t.Err[3] = Math.Min(t.Err[0], Math.Min(t.Err[1], t.Err[2]));
            }
        }

        // ============================================================ pictures

        static int Pow2Near(int v, int max)
        {
            int p = 8;
            while (p * 2 <= v) p *= 2;
            if (v >= p * 3 / 2 && p * 2 <= max) p *= 2;        // nearer the next size up
            return Math.Max(8, Math.Min(max, p));
        }

        /// <summary>The picture at power-of-two sides no longer than maxSide (high-quality resampling, edges tiled so they do not go dark).</summary>
        public static Bitmap FitTexture(Bitmap src, int maxSide)
        {
            int w = Pow2Near(src.Width, maxSide), h = Pow2Near(src.Height, maxSide);
            var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b))
            using (var ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.Tile);
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            }
            return b;
        }

        static int Log2(int v) { int l = 0; while ((1 << l) < v) l++; return l; }

        static int Morton(int x, int y)
        {
            int r = 0;
            for (int i = 0; i < 11; i++) r |= ((x >> i) & 1) << (2 * i) | ((y >> i) & 1) << (2 * i + 1);
            return r;
        }

        /// <summary>The 360 format that keeps a picture best: RGB565 with no see-through, ARGB1555 with only full or none, else ARGB4444 (or 8888).</summary>
        static int KindOf(int[] px, bool full)
        {
            bool any = false, soft = false;
            foreach (int c in px) { int a = (c >> 24) & 255; if (a < 250) { any = true; if (a > 8) soft = true; } }
            return full ? 6 : !any ? 5 : !soft ? 2 : 4;
        }

        /// <summary>An .xvr's body (0x20-byte header + Z-order pixels) and its entry sub (GBIX + PVRT), as dlcimporter/Textures.cs WritePvrt.</summary>
        static byte[] Xvr(int W, int H, int[] px, int fmt, uint number, out byte[] sub)
        {
            int bpp = fmt == 6 ? 4 : 2, side = Math.Min(W, H), bytes = W * H * bpp;
            var o = new byte[0x20 + bytes];
            o[0] = 1; o[2] = 0x84; o[0x0C] = 0x2A; o[0x0D] = (byte)fmt; o[0x0E] = (byte)(Log2(W) << 4 | 1); o[0x0F] = (byte)Log2(H); o[0x14] = 1;
            BitConverter.GetBytes(bytes).CopyTo(o, 0x1C);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int c = px[y * W + x];
                    int block = W >= H ? x / side : y / side;
                    int k = 0x20 + (block * side * side + Morton(x % side, y % side)) * bpp;
                    int a = (c >> 24) & 255, r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255;
                    if (bpp == 4) { o[k] = (byte)b; o[k + 1] = (byte)g; o[k + 2] = (byte)r; o[k + 3] = (byte)a; continue; }
                    int v = fmt == 5 ? (r * 31 + 127) / 255 << 11 | (g * 63 + 127) / 255 << 5 | (b * 31 + 127) / 255
                        : fmt == 4 ? (a * 15 + 127) / 255 << 12 | (r * 15 + 127) / 255 << 8 | (g * 15 + 127) / 255 << 4 | (b * 15 + 127) / 255
                        : (a >= 128 ? 1 : 0) << 15 | (r * 31 + 127) / 255 << 10 | (g * 31 + 127) / 255 << 5 | (b * 31 + 127) / 255;
                    o[k] = (byte)v; o[k + 1] = (byte)(v >> 8);
                }
            sub = new byte[0x20];
            Encoding.ASCII.GetBytes("GBIX").CopyTo(sub, 0); sub[4] = 8;
            BitConverter.GetBytes(number).CopyTo(sub, 8);
            Encoding.ASCII.GetBytes("PVRT").CopyTo(sub, 16);
            BitConverter.GetBytes(bytes + 0x28).CopyTo(sub, 20);
            sub[24] = (byte)fmt; sub[25] = 0x70;
            BitConverter.GetBytes((ushort)W).CopyTo(sub, 28); BitConverter.GetBytes((ushort)H).CopyTo(sub, 30);
            return o;
        }

        // ============================================================ writing the 360's files

        sealed class W
        {
            readonly List<byte> b = new List<byte>();
            public readonly List<int> Ptrs = new List<int>();
            public int Pos => b.Count;
            public void Align(int a = 16) { while (b.Count % a != 0) b.Add(0); }
            public void U(uint v) { b.Add((byte)(v >> 24)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 8)); b.Add((byte)v); }
            public void I(int v) => U((uint)v);
            public void F(float f) => U(BitConverter.ToUInt32(BitConverter.GetBytes(f), 0));
            public void H(int v) { b.Add((byte)(v >> 8)); b.Add((byte)v); }
            /// <summary>A pointer field (an offset in this file until the package moves it to the body's); -1 writes 0 and no pointer.</summary>
            public void P(int target) { if (target >= 0) Ptrs.Add(b.Count); U(target < 0 ? 0 : (uint)target); }
            public void Set(int at, uint v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }
            public void SetP(int at, int target) { Set(at, (uint)target); Ptrs.Add(at); }
            public void Raw(byte[] d) => b.AddRange(d);
            /// <summary>The file: its 4-letter id, size after 8 bytes little-endian (as the beta's), the root's offset.</summary>
            public byte[] Finish(string id, int root)
            {
                Align();
                var o = b.ToArray();
                Encoding.ASCII.GetBytes(id).CopyTo(o, 0);
                BitConverter.GetBytes(o.Length - 8).CopyTo(o, 4);
                o[8] = (byte)(root >> 24); o[9] = (byte)(root >> 16); o[10] = (byte)(root >> 8); o[11] = (byte)root;
                return o;
            }
        }

        /// <summary>A model file name the game takes: ob_cus_ + lowercase letters, digits and _, short enough for ".ynj" in a 31-character entry.</summary>
        public static string GameName(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in (name ?? "").ToLowerInvariant()) sb.Append(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' ? c : '_');
            var s = sb.ToString().Trim('_');
            while (s.Contains("__")) s = s.Replace("__", "_");
            if (s.Length == 0) s = "model";
            if (!s.StartsWith("ob_cus_")) s = "ob_cus_" + s;      // a name that has it already (a package's own file name) keeps one, added 2026-12-22
            return s.Length > 22 ? s.Substring(0, 22).TrimEnd('_') : s;       // + "_t9.xvr" fits 31 too
        }

        /// <summary>
        /// The model as the game's package (see the class note). Writes the package's bytes; report says what went in.
        /// Materials: one vertex list, strip and meshset each; pictures fitted to opt.MaxTexture.
        /// </summary>
        public static byte[] WritePackage(ImportedModel m, string gameName, LowPolyOptions opt, out string report)
        {
            if (m.Tris.Count == 0) throw new Exception("the model has no triangles");
            m.SmoothNormals();
            var rep = new StringBuilder();
            // the materials used, in order; each picture once
            var used = m.Tris.Select(t => t.Mat).Distinct().OrderBy(x => x).ToList();
            var pics = new List<(string Name, byte[] Body, byte[] Sub, int W, int H, int Fmt)>();
            var picOf = new Dictionary<Bitmap, int>();
            var matPic = new Dictionary<int, int>();
            var matSoft = new Dictionary<int, bool>();
            foreach (int mi in used)
            {
                var mat = m.Materials[mi];
                matSoft[mi] = mat.Alpha < 0.98f;
                if (mat.Texture == null) { matPic[mi] = -1; continue; }
                if (!picOf.TryGetValue(mat.Texture, out int pi))
                {
                    using (var fit = FitTexture(mat.Texture, opt.MaxTexture))
                    {
                        var px = ModelImport.Pixels(fit);
                        int fmt = KindOf(px, opt.FullColour);
                        string pname = gameName + "_t" + pics.Count;
                        uint number = 0x7C000000u | (uint)(Hash(pname) & 0xFFFFFF);         // GBIX number: kept clear of the game's own small ones
                        var body = Xvr(fit.Width, fit.Height, px, fmt, number, out var sub);
                        pics.Add((pname + ".xvr", body, sub, fit.Width, fit.Height, fmt));
                        rep.AppendLine("picture " + pname + ".xvr: " + fit.Width + "x" + fit.Height + " " + (fmt == 5 ? "RGB565" : fmt == 2 ? "ARGB1555" : fmt == 4 ? "ARGB4444" : "ARGB8888")
                            + " (from " + mat.Texture.Width + "x" + mat.Texture.Height + ")");
                        if (fmt == 4) matSoft[mi] = true;
                    }
                    pi = picOf[mat.Texture] = pics.Count - 1;
                }
                matPic[mi] = pi;
            }

            // ---------------------------------------------------------------- NYOB
            var w = new W();
            for (int i = 0; i < 4; i++) w.U(0);
            m.Bounds(out var x0, out var y0, out var z0, out var x1, out var y1, out var z1);
            float cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, cz = (z0 + z1) / 2, hx = (x1 - x0) / 2, hy = (y1 - y0) / 2, hz = (z1 - z0) / 2;
            float rad = (float)Math.Sqrt(hx * hx + hy * hy + hz * hz);
            // the node
            w.Align();
            int nodeAt = w.Pos;
            w.U(0x2001CF); w.U(0x0000FFFF); w.U(0xFFFFFFFF);
            w.F(0); w.F(0); w.F(0); w.U(0); w.U(0); w.U(0); w.F(1); w.F(1); w.F(1);
            for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) w.F(r == c ? 1 : 0);
            w.F(cx); w.F(cy); w.F(cz); w.F(rad); w.U(0); w.F(hx); w.F(hy); w.F(hz);
            // materials
            var matInfo = new List<int>();
            foreach (int mi in used)
            {
                var mat = m.Materials[mi];
                bool tex = matPic[mi] >= 0, soft = matSoft[mi];
                w.Align();
                int col = w.Pos;
                float dr = tex ? 1 : mat.Colour.R / 255f, dg = tex ? 1 : mat.Colour.G / 255f, db = tex ? 1 : mat.Colour.B / 255f, da = Math.Max(0, Math.Min(1, mat.Alpha));
                w.F(dr); w.F(dg); w.F(db); w.F(da); w.F(dr); w.F(dg); w.F(db); w.F(1); w.F(0); w.F(0); w.F(0); w.F(1); w.F(0); w.F(0); w.F(0); w.F(1);
                w.F(8); w.U(0); w.U(0); w.U(0);
                int rs = w.Pos;
                w.U(1); w.U(0x302); w.U(0x303); w.U(0); w.U(0x8006); w.U(0); w.U(1); w.U(0x204); w.U(0); w.U(1); w.U(0x203); w.U(soft ? 0u : 1u); w.U(0); w.U(0); w.U(0); w.U(0);
                int td = -1;
                if (tex) { td = w.Pos; w.U(0x400C0101); w.I(matPic[mi]); w.U(0x80000000); w.U(0); w.F(1); w.U(0); w.U(0x00040001); w.U(0); }
                matInfo.Add(w.Pos);
                w.U(soft ? 0x3Cu : 0x34u); w.U(0); w.P(col); w.P(rs); w.P(td); w.U(0); w.U(0); w.U(0);
            }
            w.Align();
            int matArray = w.Pos;
            for (int k = 0; k < used.Count; k++) { w.U(matPic[used[k]] >= 0 ? 0x11u : 0u); w.P(matInfo[k]); }

            // a vertex list and a strip for each material
            var vInfo = new List<int>(); var pInfo = new List<int>();
            var sets = new List<(float Cx, float Cy, float Cz, float R, int Mat, bool Soft)>();
            int totalVerts = 0, totalIdx = 0;
            for (int k = 0; k < used.Count; k++)
            {
                int mi = used[k];
                var tris = m.Tris.Where(t => t.Mat == mi).ToList();
                var map = new Dictionary<int, int>();
                var verts = new List<MVert>();
                var local = new List<int[]>();
                foreach (var t in tris)
                {
                    var c = new int[3]; int j = 0;
                    foreach (int vi in new[] { t.A, t.B, t.C }) { if (!map.TryGetValue(vi, out int li)) { li = map[vi] = verts.Count; verts.Add(m.Verts[vi]); } c[j++] = li; }
                    local.Add(c);
                }
                if (verts.Count > 65535) throw new Exception("material " + m.Materials[mi].Name + " has " + verts.Count + " vertices: at most 65535 fit one list (convert with a lower vertex limit)");
                totalVerts += verts.Count;
                var strip = Strip(local);
                totalIdx += strip.Count;
                w.Align();
                int data = w.Pos;
                float vx0 = float.MaxValue, vy0 = float.MaxValue, vz0 = float.MaxValue, vx1 = float.MinValue, vy1 = float.MinValue, vz1 = float.MinValue;
                foreach (var v in verts)
                {
                    w.F(v.X); w.F(v.Y); w.F(v.Z);
                    w.U(Light(v));
                    w.F(v.U); w.F(v.V);
                    vx0 = Math.Min(vx0, v.X); vy0 = Math.Min(vy0, v.Y); vz0 = Math.Min(vz0, v.Z); vx1 = Math.Max(vx1, v.X); vy1 = Math.Max(vy1, v.Y); vz1 = Math.Max(vz1, v.Z);
                }
                w.Align();
                vInfo.Add(w.Pos);
                w.U(0x10009); w.U(0x142); w.I(24); w.I(verts.Count); w.P(data); w.I(0); w.P(-1);
                for (int z = 0; z < 5; z++) w.U(0);
                w.Align(4);
                int lens = w.Pos; w.H(strip.Count); w.Align(4);
                int idx = w.Pos; foreach (int i in strip) w.H(i); w.Align(4);
                pInfo.Add(w.Pos);
                w.U(0x4810); w.I(strip.Count); w.I(1); w.P(lens); w.P(idx); w.U(0);
                float scx = (vx0 + vx1) / 2, scy = (vy0 + vy1) / 2, scz = (vz0 + vz1) / 2;
                float sr = (float)Math.Sqrt((vx1 - scx) * (vx1 - scx) + (vy1 - scy) * (vy1 - scy) + (vz1 - scz) * (vz1 - scz));
                sets.Add((scx, scy, scz, sr, k, matSoft[mi]));
            }
            w.Align();
            int vArray = w.Pos;
            foreach (int at in vInfo) { w.U(1); w.P(at); }
            int pArray = w.Pos;
            foreach (int at in pInfo) { w.U(1); w.P(at); }

            // subobjects: opaque (0x101) first, then see-through (0x102)
            var subs = new List<(uint Type, int Ms, int N, int Tex, int NT)>();
            foreach (bool soft in new[] { false, true })
            {
                var mine = sets.Where(s => s.Soft == soft).ToList();
                if (mine.Count == 0) continue;
                w.Align();
                int msAt = w.Pos;
                for (int k = 0; k < mine.Count; k++)
                {
                    var s = mine[k];
                    w.F(s.Cx); w.F(s.Cy); w.F(s.Cz); w.F(s.R); w.I(0); w.I(0); w.I(s.Mat); w.I(s.Mat); w.I(s.Mat); w.I(k);
                }
                var texs = mine.Select(s => matPic[used[s.Mat]]).Where(p => p >= 0).Distinct().ToList();
                int texAt = -1;
                if (texs.Count > 0) { texAt = w.Pos; foreach (int t in texs) w.I(t); }
                subs.Add((soft ? 0x102u : 0x101u, msAt, mine.Count, texAt, texs.Count));
            }
            w.Align();
            int subArray = w.Pos;
            foreach (var s in subs) { w.U(s.Type); w.I(s.N); w.P(s.Ms); w.I(s.NT); w.P(s.Tex); }
            w.Align();
            int rootAt = w.Pos;
            w.F(cx); w.F(cy); w.F(cz); w.F(rad);
            w.I(used.Count); w.P(matArray); w.I(vInfo.Count); w.P(vArray); w.I(pInfo.Count); w.P(pArray);
            w.I(1); w.I(1); w.P(nodeAt); w.I(1); w.I(subs.Count); w.P(subArray); w.I(pics.Count);
            var ynj = w.Finish("NYOB", rootAt);
            var ynjPtrs = new List<int>(w.Ptrs);

            // ---------------------------------------------------------------- NYTL
            var t2 = new W();
            for (int i = 0; i < 4; i++) t2.U(0);
            int entries = t2.Pos;
            for (int k = 0; k < pics.Count; k++) { t2.U(0); t2.U(0); t2.U(0x10001); t2.U(0); t2.U(0); }
            int tRoot = t2.Pos;
            t2.I(pics.Count); t2.P(pics.Count > 0 ? entries : -1);
            for (int k = 0; k < pics.Count; k++) { t2.SetP(entries + 20 * k + 4, t2.Pos); t2.Raw(Encoding.ASCII.GetBytes(pics[k].Name + "\0")); }
            var ynt = t2.Finish("NYTL", tRoot);
            var yntPtrs = new List<int>(t2.Ptrs);

            var pkg = Package(new List<(string, byte[], List<int>, string)> { (gameName + ".ynt", ynt, yntPtrs, "YNT\0"), (gameName + ".ynj", ynj, ynjPtrs, "YNJ\0") }, pics.Select(p => (p.Name, p.Body, p.Sub)).ToList());
            rep.Insert(0, gameName + ".ynj: " + m.Tris.Count + " triangles, " + totalVerts + " vertices, " + used.Count + " material(s), " + totalIdx + " strip indices, size "
                + (x1 - x0).ToString("0.#") + " x " + (y1 - y0).ToString("0.#") + " x " + (z1 - z0).ToString("0.#") + "\r\n");
            rep.AppendLine("package: " + pkg.Length.ToString("N0") + " bytes");
            report = rep.ToString();
            return pkg;
        }

        static uint Hash(string s) { uint h = 2166136261; foreach (char c in s) { h ^= c; h *= 16777619; } return h; }

        /// <summary>Baked light like the beta's own vertex colours (0xFF at full): a soft light from above and in front, never below half.</summary>
        static uint Light(MVert v)
        {
            double lx = 0.3, ly = 0.85, lz = 0.42, l = Math.Sqrt(lx * lx + ly * ly + lz * lz);
            double d = (v.Nx * lx + v.Ny * ly + v.Nz * lz) / l;
            int c = (int)Math.Round(255 * (0.62 + 0.38 * Math.Max(0, d)));
            c = Math.Max(0, Math.Min(255, c));
            return 0xFF000000u | (uint)(c << 16 | c << 8 | c);
        }

        /// <summary>
        /// The triangles as one strip: greedy runs along shared edges (each kept turning its own way: even places as they are, odd ones
        /// swapped), joined by repeated indices so every run starts on an even place (the game skips the empty triangles between).
        /// </summary>
        static List<int> Strip(List<int[]> tris)
        {
            var edge = new Dictionary<(int, int), List<int>>();
            for (int i = 0; i < tris.Count; i++)
                for (int j = 0; j < 3; j++)
                {
                    int a = tris[i][j], b = tris[i][(j + 1) % 3];
                    var key = a < b ? (a, b) : (b, a);
                    if (!edge.TryGetValue(key, out var l)) edge[key] = l = new List<int>();
                    l.Add(i);
                }
            var done = new bool[tris.Count];
            bool Same(int[] t, int a, int b, int c) { for (int r = 0; r < 3; r++) if (t[r] == a && t[(r + 1) % 3] == b && t[(r + 2) % 3] == c) return true; return false; }
            var all = new List<int>();
            for (int s = 0; s < tris.Count; s++)
            {
                if (done[s]) continue;
                done[s] = true;
                var run = new List<int> { tris[s][0], tris[s][1], tris[s][2] };
                while (true)
                {
                    int p = run[run.Count - 2], q = run[run.Count - 1];
                    int place = run.Count - 2;     // the next triangle's place in the run: (p, q, x) turned its own way when even
                    var key = p < q ? (p, q) : (q, p);
                    int next = -1, x = -1;
                    if (edge.TryGetValue(key, out var cand))
                        foreach (int c in cand)
                        {
                            if (done[c]) continue;
                            var t = tris[c];
                            int w3 = t[0] != p && t[0] != q ? t[0] : t[1] != p && t[1] != q ? t[1] : t[2];
                            bool ok = place % 2 == 0 ? Same(t, p, q, w3) : Same(t, q, p, w3);
                            if (ok) { next = c; x = w3; break; }
                        }
                    if (next < 0) break;
                    done[next] = true;
                    run.Add(x);
                }
                if (all.Count > 0)
                {
                    all.Add(all[all.Count - 1]);
                    all.Add(run[0]);
                    if (all.Count % 2 == 1) all.Add(run[0]);      // the run must start on an even place
                }
                all.AddRange(run);
            }
            return all;
        }

        static int Up(int v, int a) => (v + a - 1) & ~(a - 1);
        static void Be(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        /// <summary>The NMLB (model files, their pointers moved to body offsets) and the TMLB of pictures after it, plain (see the class note).</summary>
        static byte[] Package(List<(string Name, byte[] Data, List<int> Ptrs, string Tag)> files, List<(string Name, byte[] Body, byte[] Sub)> pics)
        {
            foreach (var n in files.Select(f => f.Name).Concat(pics.Select(p => p.Name)))
                if (n.Length > 0x1F) throw new Exception("the name " + n + " is longer than the 31 characters an entry holds");
            // the picture part first (its sizes go in the NMLB's header)
            int tHdr = 0x20 + 0x60 * pics.Count;
            int tBodySize = 0;
            var tPos = new int[pics.Count];
            for (int i = 0; i < pics.Count; i++) { tPos[i] = tBodySize; tBodySize = Up(tBodySize + pics[i].Body.Length, 0x20); }
            var tm = new byte[Up(tHdr, 0x800) + Up(tBodySize, 0x800)];
            Encoding.ASCII.GetBytes("TMLB").CopyTo(tm, 0); tm[4] = 2; tm[5] = 1;
            Be(tm, 8, (uint)tHdr); Be(tm, 12, (uint)pics.Count); Be(tm, 16, (uint)tBodySize);
            for (int i = 0; i < pics.Count; i++)
            {
                int e = 0x20 + 0x60 * i;
                Encoding.ASCII.GetBytes("NNVR").CopyTo(tm, e);
                if (i + 1 < pics.Count) tm[e + 4] = 0x60;
                Encoding.ASCII.GetBytes(pics[i].Name).CopyTo(tm, e + 0x10);
                Be(tm, e + 0x30, (uint)tPos[i]); Be(tm, e + 0x34, (uint)pics[i].Body.Length);
                Array.Copy(pics[i].Sub, 0, tm, e + 0x40, 0x20);
                Array.Copy(pics[i].Body, 0, tm, Up(tHdr, 0x800) + tPos[i], pics[i].Body.Length);
            }

            int hdr = 0x30 + 0x60 * files.Count;
            int bodySize = 0, nameBytes = 0;
            var pos = new int[files.Count];
            for (int i = 0; i < files.Count; i++) { pos[i] = bodySize; bodySize = Up(bodySize + files[i].Data.Length, 0x20); nameBytes += files[i].Name.Length + 1; }
            var body = new byte[bodySize];
            var ptrs = new List<uint>();
            var head = new byte[hdr];
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                Array.Copy(f.Data, 0, body, pos[i], f.Data.Length);
                int ptrStart = ptrs.Count * 4;
                foreach (int at in f.Ptrs)
                {
                    uint v = (uint)(body[pos[i] + at] << 24 | body[pos[i] + at + 1] << 16 | body[pos[i] + at + 2] << 8 | body[pos[i] + at + 3]);
                    Be(body, pos[i] + at, v + (uint)pos[i]);
                    ptrs.Add((uint)(pos[i] + at));
                }
                int e = 0x30 + 0x60 * i;
                Encoding.ASCII.GetBytes(f.Tag).CopyTo(head, e);
                if (i + 1 < files.Count) head[e + 4] = 0x60;
                Encoding.ASCII.GetBytes(f.Name).CopyTo(head, e + 0x10);
                Be(head, e + 0x30, (uint)pos[i]); Be(head, e + 0x34, (uint)f.Data.Length); Be(head, e + 0x38, (uint)ptrStart); Be(head, e + 0x3C, (uint)(f.Ptrs.Count * 4));
                int s = e + 0x40;
                Encoding.ASCII.GetBytes("NYIF").CopyTo(head, s); head[s + 4] = 0x18;
                Be(head, s + 8, 1); Be(head, s + 12, 0x20); Be(head, s + 16, (uint)f.Data.Length); Be(head, s + 20, (uint)f.Data.Length + 0x20);
                Be(head, s + 24, (uint)Up(f.Ptrs.Count * 4 + 0x10, 0x10)); Be(head, s + 28, 1);
            }
            Encoding.ASCII.GetBytes("NMLB").CopyTo(head, 0); head[4] = 2; head[5] = 1;
            head[6] = (byte)(nameBytes >> 8); head[7] = (byte)nameBytes;
            Be(head, 8, (uint)hdr); Be(head, 12, (uint)files.Count); Be(head, 16, (uint)bodySize); Be(head, 24, (uint)(ptrs.Count * 4));
            Be(head, 0x20, (uint)tHdr); Be(head, 0x24, (uint)tBodySize); Be(head, 0x2C, (uint)pics.Count);
            int bodyAt = Up(hdr, 0x800), ptrAt = Up(bodyAt + bodySize, 0x800), end = Up(ptrAt + ptrs.Count * 4, 0x800);
            var o = new byte[end + (pics.Count > 0 ? tm.Length : 0)];
            Array.Copy(head, o, hdr);
            Array.Copy(body, 0, o, bodyAt, bodySize);
            for (int i = 0; i < ptrs.Count; i++) Be(o, ptrAt + 4 * i, ptrs[i]);
            if (pics.Count > 0) Array.Copy(tm, 0, o, end, tm.Length);
            return o;
        }

        // ============================================================ reading it back

        /// <summary>
        /// A package read back with the Map Viewer's own reader (viewer/Model.cs, Model.Load: the archive, its .ynt, .ynj and TMLB pictures),
        /// as the editor's view shows it. Throws when that reader cannot read it.
        /// </summary>
        public static ImportedModel ReadBack(byte[] pkg, out string check)
        {
            var nm = NpcViewer.Model.Load(pkg);
            var m = new ImportedModel { Name = "converted" };
            var mats = new Dictionary<int, int>();
            var seen = new Dictionary<(float, float, float, float, float, int), int>();
            int V(NpcViewer.Vtx v, int mat)
            {
                var k = (v.X, v.Y, v.Z, v.U, v.V, mat);
                if (seen.TryGetValue(k, out int i)) return i;
                m.Verts.Add(new MVert { X = v.X, Y = v.Y, Z = v.Z, U = v.U, V = v.V, Ny = 1 });
                return seen[k] = m.Verts.Count - 1;
            }
            // a material with no picture shows its own colour: the reader gives none, so it is read here from the shape (white before 2026-12-24). In our packages
            // list i of the corners is material i's, so a triangle's material is the list all its corners are in.
            var plain = new List<(HashSet<(float, float, float, float, float)> Corners, Color Colour)>();
            uint U(int o) => (uint)(nm.Shape[o] << 24 | nm.Shape[o + 1] << 16 | nm.Shape[o + 2] << 8 | nm.Shape[o + 3]);
            float F(int o) => BitConverter.ToSingle(BitConverter.GetBytes(U(o)), 0);
            int At(uint p) => (int)p - nm.ShapeBase;
            int root = (int)U(8), nMat = (int)U(root + 16);
            if (nMat == nm.Lists.Count)
                for (int i = 0; i < nMat; i++)
                {
                    int info = At(U(At(U(root + 20)) + i * 8 + 4));
                    if (U(info + 16) != 0) continue;
                    int col = At(U(info + 8));
                    int C(int k) => Math.Max(0, Math.Min(255, (int)Math.Round(F(col + 4 * k) * 255)));
                    plain.Add((new HashSet<(float, float, float, float, float)>(nm.Lists[i].V.Select(v => (v.X, v.Y, v.Z, v.U, v.V))), Color.FromArgb(C(0), C(1), C(2))));
                }
            foreach (var t in nm.Tris)
            {
                if (t.Tex < 0 && plain.Count > 0)
                {
                    int own = plain.FindIndex(x => new[] { t.A, t.B, t.C }.All(v => x.Corners.Contains((v.X, v.Y, v.Z, v.U, v.V))));
                    if (own >= 0)
                    {
                        if (!mats.TryGetValue(-2 - own, out int ci)) { m.Materials.Add(new MMat { Name = "colour", Colour = plain[own].Colour }); ci = mats[-2 - own] = m.Materials.Count - 1; }
                        m.Tris.Add(new MTri { A = V(t.A, ci), B = V(t.B, ci), C = V(t.C, ci), Mat = ci });
                        continue;
                    }
                }
                if (!mats.TryGetValue(t.Tex, out int mi))
                {
                    var mat = new MMat { Name = t.Tex >= 0 ? nm.Textures[t.Tex].Name : "colour" };
                    if (t.Tex >= 0 && t.Tex < nm.Textures.Count) mat.Texture = ModelImport.FromArgb(nm.Textures[t.Tex].W, nm.Textures[t.Tex].H, nm.Textures[t.Tex].Argb);
                    m.Materials.Add(mat);
                    mi = mats[t.Tex] = m.Materials.Count - 1;
                }
                m.Tris.Add(new MTri { A = V(t.A, mi), B = V(t.B, mi), C = V(t.C, mi), Mat = mi });
            }
            m.SmoothNormals();
            check = "read back with the Map Viewer's reader: " + nm.Tris.Count + " triangles, " + nm.Textures.Count + " picture(s)" + (nm.Missing.Count > 0 ? ", " + nm.Missing.Count + " picture(s) missing" : "") + ", radius " + nm.Radius.ToString("0.#");
            return m;
        }
    }
}
