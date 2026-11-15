using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// A shape's bones (creator 2026-11-15: animation playback, "the best proof the animations work"). Nodes: the shape's root +40 count, +48 list,
    /// 0x90 bytes each: {type, s16 matrix number, parent, child, sibling, translation xyz, rotation xyz (32-bit angles, 65536 a turn), scale xyz,
    /// the inverse of its starting matrix (16 floats), centre, radius, ...}.
    /// </summary>
    sealed class Skeleton
    {
        public int N;
        public int[] Parent, Mtx;
        public uint[] Type;
        public float[][] T, S, R;          // R in radians
        public float[][] Inv;              // 4x4, rows (column vectors: p' = M p)
        public int Order = 0;              // rotation order, see Mat.Rot
        public int[] NodeOfMtx;

        public static Skeleton Read(Model m)
        {
            var b = m.Shape; bool le = m.ShapeLe; int B = m.ShapeBase;
            uint U(int o) => le ? BitConverter.ToUInt32(b, o) : Bin.Be32(b, o);
            float F(int o) => le ? BitConverter.ToSingle(b, o) : Bin.BeF(b, o);
            short S16(int o) => le ? BitConverter.ToInt16(b, o) : (short)Bin.Be16(b, o);
            int root = (int)U(8);
            var s = new Skeleton { N = (int)U(root + 40) };
            int pn = (int)U(root + 48) - B;
            if (s.N <= 0 || s.N > 1024 || pn < 0 || pn + 0x90L * s.N > b.Length) { s.N = 0; pn = 0; }
            s.Parent = new int[s.N]; s.Mtx = new int[s.N]; s.Type = new uint[s.N];
            s.T = new float[s.N][]; s.S = new float[s.N][]; s.R = new float[s.N][]; s.Inv = new float[s.N][];
            for (int i = 0; i < s.N; i++)
            {
                int o = pn + 0x90 * i;
                s.Type[i] = U(o); s.Mtx[i] = S16(o + 4); s.Parent[i] = S16(o + 6);
                s.T[i] = new[] { F(o + 12), F(o + 16), F(o + 20) };
                s.R[i] = new[] { Mat.Angle((int)U(o + 24)), Mat.Angle((int)U(o + 28)), Mat.Angle((int)U(o + 32)) };
                s.S[i] = new[] { F(o + 36), F(o + 40), F(o + 44) };
                var inv = new float[16];
                for (int k = 0; k < 16; k++) inv[k] = F(o + 48 + 4 * k);
                s.Inv[i] = inv;
            }
            int maxM = s.Mtx.Length > 0 ? Math.Max(0, s.Mtx.Max()) : 0;
            s.NodeOfMtx = Enumerable.Repeat(-1, maxM + 1).ToArray();
            for (int i = 0; i < s.N; i++) if (s.Mtx[i] >= 0) s.NodeOfMtx[s.Mtx[i]] = i;
            s.Fit();
            return s;
        }

        /// <summary>The stored inverse matrices' layout and the rotation order: the ones that make each node's starting matrix times its inverse the
        /// identity (checked on every model loaded, so the 360's and the converted PSP's are read the same way).</summary>
        public double Fit()
        {
            double best = double.MaxValue; int bestOrder = 0; bool bestT = false;
            for (int t = 0; t < 2; t++)
                for (int order = 0; order < 6; order++)
                {
                    Order = order;
                    var w = World(null, 0, t == 1);
                    double err = 0;
                    for (int i = 0; i < N; i++)
                    {
                        var inv = t == 1 ? Mat.Transpose(Inv[i]) : Inv[i];
                        var id = Mat.Mul(w[i], inv);
                        for (int k = 0; k < 16; k++) err += Math.Abs(id[k] - (k % 5 == 0 ? 1 : 0));
                    }
                    if (err < best) { best = err; bestOrder = order; bestT = t == 1; }
                }
            Order = bestOrder;
            if (bestT) for (int i = 0; i < N; i++) Inv[i] = Mat.Transpose(Inv[i]);
            Residual = N > 0 ? best / N : 0;
            return Residual;
        }
        public double Residual;

        /// <summary>Every node's matrix in the model's space at that frame of the motion (null: the starting pose).</summary>
        public float[][] World(Motion mo, float frame, bool unused = false)
        {
            var w = new float[N][];
            for (int i = 0; i < N; i++)
            {
                var t = (float[])T[i].Clone(); var r = (float[])R[i].Clone(); var s = (float[])S[i].Clone();
                if (mo != null) mo.Apply(i, frame, t, r, s);
                var local = Mat.Mul(Mat.Translate(t), Mat.Mul(Mat.Rot(r, Order), Mat.Scale(s)));
                int p = Parent[i];
                w[i] = p >= 0 && p < i ? Mat.Mul(w[p], local) : local;
            }
            return w;
        }

        /// <summary>The model at that frame: each corner moved by its bones (its three weights, the fourth bone the rest), or by its meshset's node.</summary>
        public Model Pose(Model bind, Motion mo, float frame, bool inPlace = false)
        {
            var w = World(mo, frame);
            if (inPlace && N > 0 && mo != null)
            {
                // the whole body's walk across the ground taken off (the root's move on x and z), so it walks on the spot
                var w0 = World(null, 0);
                float dx = w[0][3] - w0[0][3], dz = w[0][11] - w0[0][11];
                for (int i = 0; i < N; i++) { w[i] = (float[])w[i].Clone(); w[i][3] -= dx; w[i][11] -= dz; }
            }
            var skin = new float[N][];
            for (int i = 0; i < N; i++) skin[i] = Mat.Mul(w[i], Inv[i]);
            var cache = new Dictionary<long, Vtx>();
            Vtx Move(int l, int k, int node, Vtx v)
            {
                long key = (long)l << 40 | (long)(node + 1) << 20 | (uint)k;
                if (cache.TryGetValue(key, out var hit)) return hit;
                var list = bind.Lists[l];
                float x = 0, y = 0, z = 0;
                if (list.W != null && list.Mtx.Length > 0)
                {
                    float rest = 1;
                    for (int j = 0; j < list.Mtx.Length && j < 4; j++)
                    {
                        float wt = j < 3 && j < list.Mtx.Length - 1 ? list.W[k * 3 + j] : rest;
                        rest -= wt;
                        int mi = list.Mtx[j], ni = mi >= 0 && mi < NodeOfMtx.Length ? NodeOfMtx[mi] : -1;
                        var M = ni >= 0 ? skin[ni] : Mat.Identity;
                        x += wt * (M[0] * v.X + M[1] * v.Y + M[2] * v.Z + M[3]);
                        y += wt * (M[4] * v.X + M[5] * v.Y + M[6] * v.Z + M[7]);
                        z += wt * (M[8] * v.X + M[9] * v.Y + M[10] * v.Z + M[11]);
                    }
                }
                else if (node >= 0 && node < N)
                {
                    var M = skin[node];
                    x = M[0] * v.X + M[1] * v.Y + M[2] * v.Z + M[3]; y = M[4] * v.X + M[5] * v.Y + M[6] * v.Z + M[7]; z = M[8] * v.X + M[9] * v.Y + M[10] * v.Z + M[11];
                }
                else { x = v.X; y = v.Y; z = v.Z; }
                var o = v; o.X = x; o.Y = y; o.Z = z;
                cache[key] = o;
                return o;
            }
            var m = new Model { Textures = bind.Textures, Cx = bind.Cx, Cy = bind.Cy, Cz = bind.Cz, Radius = bind.Radius };
            foreach (var t in bind.Tris)
            {
                if (t.L < 0) { m.Tris.Add(t); continue; }
                // a part with no weights follows its meshset's matrix (the bone it hangs on), else its meshset's node
                int nd = t.Mtx >= 0 && t.Mtx < NodeOfMtx.Length && NodeOfMtx[t.Mtx] >= 0 ? NodeOfMtx[t.Mtx] : t.Node;
                m.Tris.Add(new Tri { A = Move(t.L, t.Ia, nd, t.A), B = Move(t.L, t.Ib, nd, t.B), C = Move(t.L, t.Ic, nd, t.C), Tex = t.Tex });
            }
            return m;
        }
    }

    /// <summary>
    /// A motion (.ynm "NYMO", big-endian; the PSP's converted ones are the same): root {type, start frame, end frame, track count, tracks, frames a
    /// second}; track (0x28) {type, interpolation, node, start, end, key start, key end, key count, key size, keys}. Track type: 0x01 float frames,
    /// 0x02 16-bit frames, 0x08 32-bit angles, 0x10 16-bit angles (65536 a turn); what it moves: 0x100/0x200/0x400 position x/y/z, 0x800/0x1000/0x2000
    /// rotation x/y/z, 0x8000/0x10000/0x20000 scale x/y/z (one value each, in that order). Keys: the frame, then the values (after the frame's
    /// padding when the frame is 16-bit and the values 32-bit); spline keys carry tangents after them, which this reads past (straight lines between keys).
    /// </summary>
    sealed class Motion
    {
        public string Name;
        public float Start, End, Rate = 30;
        public int MaxNode = -1;
        readonly List<Track> tracks = new List<Track>();
        readonly Dictionary<int, List<Track>> byNode = new Dictionary<int, List<Track>>();
        public HashSet<uint> Types = new HashSet<uint>();

        sealed class Track { public uint Type; public int Node; public float[] Frames; public float[][] Values; public int[] Slots; }

        static readonly uint[] Bits = { 0x100, 0x200, 0x400, 0x800, 0x1000, 0x2000, 0x8000, 0x10000, 0x20000 };

        public static Motion Read(Nbl nbl, NblEntry e)
        {
            var b = new byte[e.Size];
            Array.Copy(nbl.Body, e.Pos, b, 0, e.Size);
            string id = Encoding.ASCII.GetString(b, 0, 4);
            if (id != "NYMO") throw new Exception("not a 360 motion (" + id + ")");
            int B = e.Pos;
            uint U(int o) => Bin.Be32(b, o);
            float F(int o) => Bin.BeF(b, o);
            int root = (int)U(8);
            var m = new Motion { Name = e.Name, Start = F(root + 4), End = F(root + 8) };
            float rate = F(root + 20);
            if (rate > 1 && rate < 1000) m.Rate = rate;
            int n = (int)U(root + 12), subs = (int)U(root + 16) - B;
            for (int k = 0; k < n; k++)
            {
                int s = subs + 0x28 * k;
                if (s < 0 || s + 0x28 > b.Length) break;
                uint type = U(s);
                int node = (int)U(s + 8), nKey = (int)U(s + 28), size = (int)U(s + 32), keys = (int)U(s + 36) - B;
                m.Types.Add(type);
                if (nKey <= 0 || size <= 0 || keys < 0 || keys + (long)nKey * size > b.Length) continue;
                var slots = new List<int>();
                for (int j = 0; j < Bits.Length; j++) if ((type & Bits[j]) != 0) slots.Add(j);
                if (slots.Count == 0) continue;
                bool f16 = (type & 2) != 0, a16 = (type & 0x10) != 0, a32 = (type & 8) != 0;
                int first = f16 ? (a16 ? 2 : 4) : 4, step = a16 ? 2 : 4;
                if (first + step * slots.Count > size) continue;
                var t = new Track { Type = type, Node = node, Frames = new float[nKey], Values = new float[nKey][], Slots = slots.ToArray() };
                for (int j = 0; j < nKey; j++)
                {
                    int at = keys + j * size;
                    t.Frames[j] = f16 ? (short)Bin.Be16(b, at) : F(at);
                    var v = new float[slots.Count];
                    for (int c = 0; c < slots.Count; c++)
                    {
                        int o = at + first + step * c;
                        bool rot = slots[c] >= 3 && slots[c] <= 5;
                        v[c] = a16 ? (rot ? Mat.Angle((short)Bin.Be16(b, o)) : (short)Bin.Be16(b, o))
                             : a32 && rot ? Mat.Angle((int)U(o)) : F(o);
                    }
                    t.Values[j] = v;
                }
                m.tracks.Add(t);
                if (!m.byNode.TryGetValue(node, out var list)) m.byNode[node] = list = new List<Track>();
                list.Add(t);
                m.MaxNode = Math.Max(m.MaxNode, node);
            }
            if (m.End <= m.Start) m.End = m.tracks.Count > 0 ? m.tracks.Max(x => x.Frames[x.Frames.Length - 1]) : m.Start + 1;
            return m;
        }

        /// <summary>Every motion in an archive.</summary>
        public static List<Motion> ReadAll(Nbl nbl)
        {
            var list = new List<Motion>();
            foreach (var e in nbl.Files.Where(f => f.Name.EndsWith(".ynm")))
                try { list.Add(Read(nbl, e)); } catch (Exception) { }
            return list;
        }

        public string Describe(int node) => byNode.TryGetValue(node, out var l) ? string.Join(" ", l.Select(x => x.Type.ToString("x") + "x" + x.Frames.Length)) : "";

        public void Apply(int node, float frame, float[] t, float[] r, float[] s)
        {
            if (!byNode.TryGetValue(node, out var list)) return;
            foreach (var tr in list)
            {
                var f = tr.Frames;
                int hi = 0;
                while (hi < f.Length && f[hi] < frame) hi++;
                float[] v;
                if (hi == 0) v = tr.Values[0];
                else if (hi >= f.Length) v = tr.Values[f.Length - 1];
                else
                {
                    float a = (frame - f[hi - 1]) / Math.Max(1e-6f, f[hi] - f[hi - 1]);
                    var v0 = tr.Values[hi - 1]; var v1 = tr.Values[hi];
                    v = new float[v0.Length];
                    bool a16 = (tr.Type & 0x10) != 0;
                    for (int c = 0; c < v.Length; c++)
                    {
                        float d = v1[c] - v0[c];
                        // 16-bit angles wrap at half a turn: go the short way round (what the 16-bit number means)
                        if (a16 && tr.Slots[c] >= 3 && tr.Slots[c] <= 5) { while (d > Math.PI) d -= (float)(2 * Math.PI); while (d < -Math.PI) d += (float)(2 * Math.PI); }
                        v[c] = v0[c] + d * a;
                    }
                }
                for (int c = 0; c < tr.Slots.Length; c++)
                {
                    int slot = tr.Slots[c];
                    if (slot < 3) t[slot] = v[c]; else if (slot < 6) r[slot - 3] = v[c]; else s[slot - 6] = v[c];
                }
            }
        }
    }

    /// <summary>4x4 matrices as 16 floats, rows (p' = M p).</summary>
    static class Mat
    {
        public static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
        public static float Angle(int v) => (float)(v * Math.PI * 2 / 65536.0);
        public static float[] Mul(float[] a, float[] b)
        {
            var r = new float[16];
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                    r[i * 4 + j] = a[i * 4] * b[j] + a[i * 4 + 1] * b[4 + j] + a[i * 4 + 2] * b[8 + j] + a[i * 4 + 3] * b[12 + j];
            return r;
        }
        public static float[] Transpose(float[] a) { var r = new float[16]; for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) r[i * 4 + j] = a[j * 4 + i]; return r; }
        public static float[] Translate(float[] t) => new[] { 1, 0, 0, t[0], 0, 1, 0, t[1], 0, 0, 1, t[2], 0, 0, 0, 1f };
        public static float[] Scale(float[] s) => new[] { s[0], 0, 0, 0, 0, s[1], 0, 0, 0, 0, s[2], 0, 0, 0, 0, 1f };
        static float[] Rx(float a) { float c = (float)Math.Cos(a), s = (float)Math.Sin(a); return new[] { 1, 0, 0, 0, 0, c, -s, 0, 0, s, c, 0, 0, 0, 0, 1f }; }
        static float[] Ry(float a) { float c = (float)Math.Cos(a), s = (float)Math.Sin(a); return new[] { c, 0, s, 0, 0, 1, 0, 0, -s, 0, c, 0, 0, 0, 0, 1f }; }
        static float[] Rz(float a) { float c = (float)Math.Cos(a), s = (float)Math.Sin(a); return new[] { c, -s, 0, 0, s, c, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1f }; }
        /// <summary>order 0: z y x (x turns first), 1: y z x, 2: z x y, 3: x z y, 4: y x z, 5: x y z.</summary>
        public static float[] Rot(float[] r, int order)
        {
            var x = Rx(r[0]); var y = Ry(r[1]); var z = Rz(r[2]);
            switch (order)
            {
                case 0: return Mul(z, Mul(y, x));
                case 1: return Mul(y, Mul(z, x));
                case 2: return Mul(z, Mul(x, y));
                case 3: return Mul(x, Mul(z, y));
                case 4: return Mul(y, Mul(x, z));
                default: return Mul(x, Mul(y, z));
            }
        }
    }
}
