using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace GameLauncher
{
    /// <summary>Cel shading for the game's own models (added 2026-12-23): makes DATA\Module\Shader\cmcels.csb from the player's own cmpsdr.csb beside it,
    /// so none of the game's shaders are shipped. The C# port of tools/celshade.py, which explains each step; the two must write the same bytes.
    /// The game's own file is only read.</summary>
    static class CelShaders
    {
        // the look: keep these the same as in tools/celshade.py
        const double T1 = 0.10, T2 = 0.50, SOFT = 30.0, EPS = 1e-4, MID = 0.50, SPEC_T = 0.30, SPEC_S = 20.0;
        const double LINE_K = 0.0028, LINE_M = 0.30, LINE_BACK = 2.0, LINE_NEAR = 7.0;
        static readonly double[] LineColour = { 0.03, 0.025, 0.05, 1.0 };

        public const string SourceName = "cmpsdr.csb", ResultName = "cmcels.csb";
        /// <summary>The only source file this works on (the game the launcher installs), and what must come out of it.</summary>
        public const string SourceSha1 = "392ab482258f758b2188ee71b3b3100e68a967cd", ResultSha1 = "66285c0e1e4f8b0a4c1fdf6da94fc662c0c4a93e";

        /// <summary>Makes cmcels.csb in that Shader folder unless the right one is there already. True = it is in place. Nothing is changed when
        /// the source is missing or another version, and a half-written file never gets the real name.</summary>
        public static bool Ensure(string shaderFolder, out string note)
        {
            string from = Path.Combine(shaderFolder, SourceName), to = Path.Combine(shaderFolder, ResultName), temp = to + ".tmp";
            try
            {
                if (File.Exists(to) && Sha1(File.ReadAllBytes(to)) == ResultSha1) { note = ResultName + " is already there"; return true; }
                if (!File.Exists(from)) { note = SourceName + " was not found"; return false; }
                var source = File.ReadAllBytes(from);
                if (Sha1(source) != SourceSha1) { note = SourceName + " is another version than the one cel shading is made for"; return false; }
                var made = Build(source);
                if (Sha1(made) != ResultSha1) { note = "the new shader file did not come out right"; return false; }
                File.WriteAllBytes(temp, made);
                if (File.Exists(to)) File.Replace(temp, to, null); else File.Move(temp, to);
                note = ResultName + " made";
                return true;
            }
            catch (Exception e)
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
                note = ResultName + " could not be made: " + e.Message;
                return false;
            }
        }

        public static string Sha1(byte[] d)
        {
            using (var h = SHA1.Create()) return string.Concat(h.ComputeHash(d).Select(b => b.ToString("x2")));
        }

        // ---- the bundle
        sealed class Shader { public bool Vs; public ulong Key; public byte[] Data; }
        static bool Lit(ulong k) { return ((k >> 14) & 0x1FFFFF) == 0x125000; }

        public static byte[] Build(byte[] d)
        {
            Need(d.Length > 8 && Be(d, 0) == 0x53444346);
            int n = (int)Be(d, 4), at = 8 + 16 * n;
            var all = new List<Shader>();
            for (int i = 0; i < n; i++)
            {
                int e = 8 + 16 * i, size = (int)Be(d, e + 4);
                all.Add(new Shader { Vs = d[e] == 'V', Key = (ulong)Be(d, e + 8) << 32 | Be(d, e + 12), Data = Part(d, at, size) });
                at += size;
            }
            Need(at == d.Length && all.All(s => (s.Key & 3) == 0));
            var made = all.Select(s => s.Vs && Lit(s.Key) ? New(s, 0, CelVs(s.Data)) : s).ToList();
            foreach (var s in all.Where(s => !s.Vs)) { made.Add(New(s, 1, CelPs(s.Data))); made.Add(New(s, 2, LinePs(s.Data))); }
            foreach (var s in all.Where(s => s.Vs && Lit(s.Key))) made.Add(New(s, 1, LineVs(s.Data)));
            for (ulong m = 0; m < 4; m++)
            {
                ulong key = m << 62 | 0x400000C00;
                var s = all.First(x => x.Vs && x.Key == key);
                made.Add(New(s, 1, NoneVs(s.Data)));
            }
            using (var o = new MemoryStream())
            {
                Put(o, 0x53444346); Put(o, (uint)made.Count);
                foreach (var s in made)
                {
                    o.WriteByte((byte)(s.Vs ? 'V' : 'P')); o.WriteByte((byte)'S'); o.WriteByte(0); o.WriteByte(0);
                    Put(o, (uint)s.Data.Length); Put(o, (uint)(s.Key >> 32)); Put(o, (uint)s.Key);
                }
                foreach (var s in made) o.Write(s.Data, 0, s.Data.Length);
                return o.ToArray();
            }
        }
        static Shader New(Shader s, ulong add, byte[] data) { return new Shader { Vs = s.Vs, Key = s.Key | add, Data = data }; }

        // ---- microcode: instructions (three words) in clauses
        sealed class Ins { public uint A, B, C; public int Seq; public int Old = -1; }
        sealed class Clause { public ulong V; public List<Ins> Ins; public int Op { get { return (int)(V >> 44); } } }
        const int NewExport = 0xFFE;
        static bool IsExec(int op) { return op >= 1 && op <= 6 || op == 13 || op == 14; }

        static List<Clause> Parse(byte[] code)
        {
            var cf = new List<Clause>();
            int first = code.Length / 4;
            for (int i = 0; i * 3 < first; i++)
            {
                uint a = Be(code, i * 12), b = Be(code, i * 12 + 4), c = Be(code, i * 12 + 8);
                foreach (ulong v in new[] { a | (ulong)(b & 0xFFFF) << 32, b >> 16 | (ulong)c << 16 })
                {
                    var x = new Clause { V = v };
                    cf.Add(x);
                    if (!IsExec(x.Op)) continue;
                    int ad = (int)(v & 0xFFF), ct = (int)(v >> 12 & 7), sq = (int)(v >> 16 & 0xFFF);
                    if (ct > 0) first = Math.Min(first, ad * 3);
                    x.Ins = Enumerable.Range(0, ct).Select(k => new Ins { A = Be(code, (ad + k) * 12), B = Be(code, (ad + k) * 12 + 4), C = Be(code, (ad + k) * 12 + 8), Seq = sq >> 2 * k & 3, Old = ad + k }).ToList();
                }
            }
            return cf;
        }

        static byte[] Assemble(List<Clause> cf, Dictionary<int, int> moved)
        {
            var list = new List<KeyValuePair<ulong, List<Ins>>>();
            var place = new int[cf.Count];
            for (int i = 0; i < cf.Count; i++)
            {
                var c = cf[i];
                place[i] = list.Count;
                if (c.Ins == null || c.Ins.Count <= 6) { list.Add(new KeyValuePair<ulong, List<Ins>>(c.V, c.Ins)); continue; }
                for (int k = 0; k < c.Ins.Count; k += 6)
                {
                    int op = c.Op;
                    if (k + 6 < c.Ins.Count) op = op == 2 ? 1 : op == 4 ? 3 : op == 6 ? 5 : op == 14 ? 13 : op;      // only the last piece ends the shader
                    list.Add(new KeyValuePair<ulong, List<Ins>>(c.V & ~(15UL << 44) | (ulong)op << 44, c.Ins.Skip(k).Take(6).ToList()));
                }
            }
            Func<int, bool> empty = i => list[i].Key == 0 && list[i].Value == null;
            if ((list.Count & 1) == 1) { if (empty(list.Count - 1)) list.RemoveAt(list.Count - 1); else list.Add(new KeyValuePair<ulong, List<Ins>>(0, null)); }
            if (list.Count >= 2 && list[list.Count - 1].Key == 0 && list[list.Count - 2].Key == 0) list.RemoveRange(list.Count - 2, 2);
            int start = list.Count / 2;
            var ins = new List<Ins>();
            var vs = new List<ulong>();
            foreach (var p in list)
            {
                ulong v = p.Key;
                int op = (int)(v >> 44);
                if (p.Value != null)
                {
                    ulong sq = 0;
                    for (int k = 0; k < p.Value.Count; k++)
                    {
                        sq |= (ulong)p.Value[k].Seq << 2 * k;
                        if (p.Value[k].Old >= 0) moved[p.Value[k].Old] = start + ins.Count + k;
                    }
                    v = v & ~0xFFFFFFFUL | (p.Value.Count > 0 ? (ulong)(start + ins.Count) : v & 0xFFF) | (ulong)p.Value.Count << 12 | v & 0x8000 | sq << 16;
                    ins.AddRange(p.Value);
                }
                else if (op == 7 || op == 8 || op == 9 || op == 11) v = v & ~0x1FFFUL | (uint)place[(int)(v & 0x1FFF)];
                vs.Add(v);
            }
            using (var o = new MemoryStream())
            {
                for (int k = 0; k < vs.Count; k += 2)
                {
                    ulong a = vs[k], b = vs[k + 1];
                    Put(o, (uint)a); Put(o, (uint)(a >> 32 & 0xFFFF | (b & 0xFFFF) << 16)); Put(o, (uint)(b >> 16));
                }
                foreach (var t in ins) { Put(o, t.A); Put(o, t.B); Put(o, t.C); }
                return o.ToArray();
            }
        }

        // ---- one instruction: reading it and making it
        struct Src { public bool Reg; public int I; public string S; public bool Neg; }
        static Src R(int i, string s = "xyzw", bool neg = false) { return new Src { Reg = true, I = i, S = s, Neg = neg }; }
        static Src K(int i, string s = "xyzw", bool neg = false) { return new Src { I = i, S = s, Neg = neg }; }
        static bool SrcReg(Ins t, int n) { return (t.C >> 29 + 3 - n & 1) == 1; }
        static int SrcAt(Ins t, int n) { return (int)(t.C >> 8 * (3 - n) & 255); }
        static int SrcSw(Ins t, int n) { return (int)(t.B >> 8 * (3 - n) & 255); }
        static bool Const(Ins t, int n, int c) { return !SrcReg(t, n) && SrcAt(t, n) == c; }
        static int VOp(Ins t) { return (int)(t.C >> 24 & 31); }
        static int VDst(Ins t) { return (int)(t.A & 63); }
        static int VMask(Ins t) { return (int)(t.A >> 16 & 15); }
        static bool IsExport(Ins t) { return (t.A >> 15 & 1) == 1; }
        const int ADD = 0, MUL = 1, MAX = 2, MIN = 3, SGT = 5, MAD = 11, DP3 = 16;
        const int ADDS = 0, RCPC = 17, RETAIN = 50;

        static uint Swizzle(string s)
        {
            uint v = 0;
            for (int i = 0; i < 4; i++) v |= (uint)("xyzw".IndexOf(s[i]) - i & 3) << 2 * i;
            return v;
        }
        static uint Mask(string m) { return (uint)m.Sum(c => 1 << "xyzw".IndexOf(c)); }
        /// <summary>A vector step d.m = op(a, b, c); with sop also a scalar step sd.sm = sop(c), which shares the third source.</summary>
        static Ins Alu(int op, int d, string m, Src a, Src b, Src? c = null, bool sat = false, bool export = false, int sop = RETAIN, int sd = 0, string sm = "")
        {
            Src x = c ?? R(0);
            return new Ins
            {
                A = (uint)d | (uint)sd << 8 | (export ? 1u << 15 : 0) | Mask(m) << 16 | Mask(sm) << 20 | (sat ? 1u << 24 : 0) | (uint)sop << 26,
                B = Swizzle(x.S) | Swizzle(b.S) << 8 | Swizzle(a.S) << 16 | (x.Neg ? 1u << 24 : 0) | (b.Neg ? 1u << 25 : 0) | (a.Neg ? 1u << 26 : 0),
                C = (uint)x.I | (uint)b.I << 8 | (uint)a.I << 16 | (uint)op << 24 | (x.Reg ? 1u << 29 : 0) | (b.Reg ? 1u << 30 : 0) | (a.Reg ? 1u << 31 : 0)
            };
        }
        static Ins Scalar(int sop, int sd, string sm, Src c) { return Alu(MAX, 0, "", R(0), R(0), c, sop: sop, sd: sd, sm: sm); }
        /// <summary>A new vector step whose first two sources are those of step t (its sources one and two).</summary>
        static Ins Like(int op, int d, string m, Ins t, int one, int two, bool sat = false)
        {
            var w = Alu(op, d, m, R(0), R(0), R(0), sat);
            int[] from = { one, two };
            for (int i = 0; i < 2; i++)
            {
                int k = 2 - i, j = 3 - from[i];
                w.B = w.B & ~(255u << 8 * k) & ~(1u << 24 + k) | (t.B >> 8 * j & 255) << 8 * k | (t.B >> 24 + j & 1) << 24 + k;
                w.C = w.C & ~(255u << 8 * k) & ~(1u << 29 + k) | (t.C >> 8 * j & 255) << 8 * k | (t.C >> 29 + j & 1) << 29 + k;
            }
            return w;
        }

        // ---- one shader's container
        sealed class Con
        {
            public uint[] H; public bool Vs; public int LitAt, Sh, N; public byte[] Head, Pre, Table;
            public List<uint> Rec; public List<Clause> Cf;
            public List<uint> Six, In, Out, Adr, Ent;
            public Con(byte[] c)
            {
                H = Enumerable.Range(0, 9).Select(i => Be(c, 4 * i)).ToArray();
                Vs = (H[0] & 1) == 1; LitAt = (int)H[5]; Sh = (int)H[6];
                int v = (int)H[1];
                Need((LitAt == 0 || LitAt < Sh) && Sh < v && H[2] == c.Length - v);
                Head = Part(c, 0, Sh);
                Rec = Enumerable.Range(0, (v - Sh) / 4).Select(i => Be(c, Sh + 4 * i)).ToList();
                int pre = (int)Rec[0], size = (int)Rec[1];
                Pre = Part(c, v, pre);
                Need(v + pre + size == c.Length && c.Skip(c.Length - 12).All(b => b == 0));
                Cf = Parse(Part(c, v + pre, size - 12));
                if (Vs)
                {
                    int n6 = (int)Rec[6], ni = (int)Rec[7], no = (int)Rec[8];
                    Six = Rec.GetRange(9, n6); In = Rec.GetRange(9 + n6, ni); Out = Rec.GetRange(9 + n6 + ni, no); Adr = Rec.Skip(9 + n6 + ni + no).ToList();
                    Need(Adr.Count == no && Adr.All(a => (a & 0x1000) != 0) && Out.Select((o, i) => o >> 16 == i && (o >> 8 & 15) == i).All(b => b));
                    Need(ni == Cf.Where(x => x.Ins != null).Sum(x => x.Ins.Count(t => (t.Seq & 1) == 1)));
                }
                else { N = (int)(Rec[5] & 31); Ent = Rec.Skip(8).ToList(); Need(Ent.Count == N && LitAt == 0 && Pre.Length == 0); }
            }
            public int Regs
            {
                get { return (int)(Vs ? Rec[2] & 255 : Rec[2] >> 8 & 255); }
                set { Need(value < 64); Rec[2] = Vs ? Rec[2] & ~255u | (uint)value : Rec[2] & ~0xFF00u | (uint)value << 8; }
            }
            public byte[] Pack()
            {
                var moved = new Dictionary<int, int>();
                var code = Assemble(Cf, moved).Concat(new byte[12]).ToArray();
                var r = Rec.Take(Vs ? 9 : 8).ToList();
                if (Vs)
                {
                    r[8] = (uint)Out.Count;
                    r.AddRange(Six); r.AddRange(In.Select(x => x & ~0xFFFu | (uint)moved[(int)(x & 0xFFF)])); r.AddRange(Out);
                    r.AddRange(Adr.Select(a => 0x1000u | (uint)moved[(int)(a & 0xFFF)]));
                }
                else r.AddRange(Ent);
                r[0] = (uint)Pre.Length; r[1] = (uint)code.Length;
                var h = (uint[])H.Clone();
                int end = Sh + 4 * r.Count, pad = 0;
                if (Table != null) { pad = -end & 7; h[5] = (uint)(end + pad); }
                h[1] = (uint)(end + pad + (Table == null ? 0 : Table.Length)); h[2] = (uint)(Pre.Length + code.Length);
                using (var o = new MemoryStream())
                {
                    foreach (uint x in h) Put(o, x);
                    o.Write(Head, 36, Head.Length - 36);
                    foreach (uint x in r) Put(o, x);
                    if (Table != null) { o.Write(new byte[pad], 0, pad); o.Write(Table, 0, Table.Length); }
                    o.Write(Pre, 0, Pre.Length); o.Write(code, 0, code.Length);
                    return o.ToArray();
                }
            }
            /// <summary>The one calculating step that fits: which clause, which place in it.</summary>
            public Ins One(Func<Ins, bool> f, out Clause c, out int k)
            {
                Clause fc = null; int fk = -1, n = 0;
                foreach (var x in Cf) if (x.Ins != null) for (int i = 0; i < x.Ins.Count; i++) if ((x.Ins[i].Seq & 1) == 0 && f(x.Ins[i])) { fc = x; fk = i; n++; }
                Need(n == 1);
                c = fc; k = fk;
                return fc.Ins[fk];
            }
            public Clause AfterPosition { get { return Cf[Cf.FindIndex(x => x.Op == 12 && (x.V >> 41 & 3) == 1) + 1]; } }
            public Ins NormalDot(int light, out Clause c, out int k) { return One(t => VOp(t) == DP3 && VMask(t) != 0 && !IsExport(t) && Const(t, 2, light), out c, out k); }
            public int Entry(int semantic) { int i = Ent.FindIndex(e => (e & 255) == semantic); return i < 0 ? -1 : (int)(Ent[i] >> 8 & 15); }
            public void Front(List<Ins> code)
            {
                Cf.Insert(0, new Clause { V = 1UL << 44 | 1UL << 41, Ins = code });
                foreach (var x in Cf) if (x.Op == 7 || x.Op == 8 || x.Op == 9 || x.Op == 11) x.V++;
            }
        }

        // ---- the new shaders
        static byte[] CelVs(byte[] c)
        {
            var s = new Con(c);
            int T = s.Regs + 1, E = s.Regs + 2, k, k2;
            Clause a, b;
            s.Regs = E;
            var sum = s.One(t => VMask(t) == 7 && !IsExport(t) && VOp(t) == MAD && (Const(t, 1, 170) || Const(t, 1, 177) || Const(t, 2, 170) || Const(t, 2, 177)), out a, out k);
            int L = VDst(sum);
            Ins use = null; Clause at = null; bool past = false;
            foreach (var x in s.Cf)
            {
                if (use != null) break;
                if (x.Ins != null) foreach (var t in x.Ins)
                {
                    if (!past) { past = t == sum; continue; }
                    if (VMask(t) != 0 && VOp(t) == MAD && SrcReg(t, 1) && SrcAt(t, 1) == L) { use = t; at = x; break; }
                    Need(!(!IsExport(t) && VDst(t) == L && (VMask(t) & 7) != 0));
                }
            }
            Need(use != null && VMask(use) == 7 && SrcReg(use, 3) && (SrcSw(use, 1) & 63) == 0 && (SrcSw(use, 2) & 63) == 0);
            at.Ins.Insert(at.Ins.IndexOf(use), Like(MUL, E, "xyz", use, 1, 2));
            Ins d0 = s.NormalDot(174, out a, out k), d1 = s.NormalDot(181, out b, out k2);
            a.Ins.Insert(a.Ins.IndexOf(d0) + 1, Like(DP3, T, "x", d0, 1, 2, true));
            b.Ins.Insert(b.Ins.IndexOf(d1) + 1, Like(DP3, T, "y", d1, 1, 2, true));
            int pos = s.Out.FindIndex(o => (o & 255) > 0x55);
            foreach (var x in s.Cf) if (x.Ins != null) foreach (var t in x.Ins) if ((t.Seq & 1) == 0 && IsExport(t) && VDst(t) >= pos && VDst(t) < 16) t.A++;
            var e = s.AfterPosition.Ins;
            e.InsertRange(0, new[] { Alu(DP3, T, "z", K(170), K(170)), Alu(DP3, T, "w", K(177), K(177)), Alu(MUL, T, "xy", R(T), R(T, "zwzw")),
                Alu(MAX, T, "z", R(T, "zzzz"), R(T, "wwww"), R(T, "yxyx"), sop: ADDS, sd: E, sm: "w"), Scalar(RCPC, T, "z", R(T, "zzzz")), Alu(MUL, E, "w", R(E, "wwww"), R(T, "zzzz")) });
            var export = Alu(MAX, pos, "xyzw", R(E), R(E), export: true);
            export.Old = NewExport;
            e.Add(export);
            for (int i = pos; i < s.Out.Count; i++) s.Out[i] += 0x10100;
            s.Out.Insert(pos, (uint)(pos << 16 | 0xF << 12 | pos << 8 | 0x55));
            s.Adr.Insert(pos, 0x1000 | NewExport);
            s.Rec[5] += 0x21 + (4 << 10);
            s.Rec[2] += 1 << 20;
            return s.Pack();
        }

        /// <summary>The 16 numbers in front of a pixel shader's code go to its constants 252-255.</summary>
        static void Numbers(Con s, params double[] v)
        {
            using (var o = new MemoryStream())
            {
                foreach (uint x in new uint[] { 0, 1, 0, 0, 0x14, 0x01FC0010, 0, 0, 0, 0 }) Put(o, x);
                s.Table = o.ToArray();
            }
            s.Pre = Floats(v);
        }

        static byte[] CelPs(byte[] c)
        {
            var s = new Con(c);
            int C = s.Entry(0xA0), S = s.Entry(0xA1), E = s.N, T = E + 1, U = E + 2;
            Need(C >= 0);
            s.Regs = Math.Max(s.Regs, U);
            var code = new List<Ins> { Alu(ADD, T, "xy", R(E, "wwww"), K(255, "xyzw", true)), Alu(MUL, T, "xy", R(T), K(255, "zzzz"), sat: true), Alu(MUL, T, "xy", R(T), K(254)),
                Alu(MAX, U, "x", R(E, "wwww"), K(255, "wwww")), Scalar(ADDS, T, "x", R(T, "yxyx")), Alu(ADD, C, "xyz", R(C), R(E, "xyzw", true), R(U, "xxxx"), sop: RCPC, sd: U, sm: "x"),
                Alu(MUL, T, "x", R(T), R(U)), Alu(MAD, C, "xyz", R(E), R(T, "xxxx"), R(C)) };
            if (S >= 0) code.AddRange(new[] { Alu(DP3, T, "z", R(S), K(253, "xxxx")), Alu(MAD, T, "z", R(T, "zzzz"), K(253, "yyyy"), K(253, "zzzz"), sat: true), Alu(MUL, S, "xyz", R(S), R(T, "zzzz")) });
            s.Front(code);
            int i = s.Ent.FindIndex(x => (x & 255) > 0x55);
            s.Ent.Insert(i < 0 ? s.Ent.Count : i, (uint)(0xF << 12 | E << 8 | 0x55));
            s.Rec[5] += 0x21 + (4 << 10);
            s.Rec[6] |= 1u << s.N;
            Numbers(s, 0, 0, 0, 0, 1.0 / 3, SPEC_S, -SPEC_T * SPEC_S, 0, MID, 1 - MID, 0, 1, T1, T2, SOFT, EPS);
            return s.Pack();
        }

        static byte[] LineVs(byte[] c)
        {
            var s = new Con(c);
            int T = s.Regs + 1, U = T + 1, k;
            Clause a;
            s.Regs = U;
            var dot = s.NormalDot(174, out a, out k);
            Func<string, int, Ins> across = (m, con) =>
            {
                var w = Like(DP3, T, m, dot, 1, 1);
                w.C = w.C & ~(255u << 8) & ~(1u << 30) | (uint)con << 8;
                w.B = w.B & ~(255u << 8) & ~(1u << 25);
                return w;
            };
            a.Ins.InsertRange(k + 1, new[] { across("x", 8), across("y", 9) });
            int P = SrcAt(s.One(t => IsExport(t) && VDst(t) == 62, out a, out k), 1);
            int A = s.Head[s.LitAt + 0x14] << 8 | s.Head[s.LitAt + 0x15];
            Need(A == 0xF8 || A == 0xFC);
            Need(!s.Cf.Any(x => x.Ins != null && x.Ins.Any(t => (t.Seq & 1) == 0 && t.Old >= 0 && (Const(t, 1, A) || Const(t, 2, A) || Const(t, 3, A)))));
            s.Pre = Floats(LINE_K, LINE_M, LINE_BACK, LINE_NEAR).Concat(s.Pre.Skip(16)).ToArray();
            s.AfterPosition.Ins.InsertRange(0, new[] { Alu(MUL, T, "z", R(P, "wwww"), K(A, "xxxx")), Alu(MIN, T, "z", R(T, "zzzz"), K(A, "yyyy")),
                Alu(MUL, T, "w", R(T, "zzzz"), K(A, "zzzz"), R(P, "wwww"), sop: RCPC, sd: U, sm: "x"), Alu(MUL, T, "w", R(T, "wwww"), R(U, "xxxx")),
                Alu(MAD, P, "z", R(T, "wwww"), K(10, "wwww", true), R(P)), Alu(MAD, P, "xy", R(T), R(T, "zzzz"), R(P)),
                Alu(SGT, U, "x", K(A, "wwww"), R(P, "wwww")), Alu(MAD, P, "z", R(U, "xxxx"), R(P, "wwww"), R(P)) });      // too near the eye: behind the far plane
            return s.Pack();
        }

        static byte[] NoneVs(byte[] c)
        {
            var s = new Con(c);
            Clause a; int k;
            int P = SrcAt(s.One(t => IsExport(t) && VDst(t) == 62, out a, out k), 1);
            s.AfterPosition.Ins.Insert(0, Alu(ADD, P, "xy", R(P), R(P, "xyzw", true)));
            return s.Pack();
        }

        static byte[] LinePs(byte[] c)
        {
            var s = new Con(c);
            int G = s.Entry(0x54), L = Math.Max(s.Regs, s.N - 1) + 1, T = L + 1, X = L + 2, k;
            s.Regs = X;
            var code = new List<Ins> { Alu(MAX, L, "xyzw", K(254), K(254)) };
            if (G >= 0) code.AddRange(new[] { Alu(ADD, T, "x", R(G, "xxxx", true), K(1, "yyyy")), Alu(ADD, T, "y", K(1, "yyyy"), K(1, "xxxx", true)), Scalar(RCPC, T, "y", R(T, "yyyy")),
                Alu(MUL, T, "x", R(T), R(T, "yyyy"), sat: true), Alu(ADD, L, "xyz", R(L), K(0, "xyzw", true)), Alu(MAD, L, "xyz", R(T, "xxxx"), R(L), K(0)) });
            Clause a;
            var t = s.One(IsExport, out a, out k);
            Need(VDst(t) == 0 && VMask(t) == 15 && (t.A >> 20 & 15) == 0 && t.A >> 26 == RETAIN);
            t.A = t.A & ~0x3Fu & ~(1u << 15) | (uint)X;
            a.Ins.InsertRange(k + 1, new[] { Alu(MAX, X, "xyz", R(L), R(L)), Alu(MAX, 0, "xyzw", R(X), R(X), export: true) });
            s.Front(code);
            Numbers(s, 0, 0, 0, 0, 0, 0, 0, 0, LineColour[0], LineColour[1], LineColour[2], LineColour[3], 0, 0, 0, 0);
            return s.Pack();
        }

        // ---- bytes (the console's order: high byte first)
        static void Need(bool ok) { if (!ok) throw new InvalidDataException("a shader is not built the way cel shading expects"); }
        static byte[] Part(byte[] d, int at, int n) { var o = new byte[n]; Buffer.BlockCopy(d, at, o, 0, n); return o; }
        static uint Be(byte[] d, int at) { return (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]); }
        static void Put(Stream o, uint v) { o.WriteByte((byte)(v >> 24)); o.WriteByte((byte)(v >> 16)); o.WriteByte((byte)(v >> 8)); o.WriteByte((byte)v); }
        static byte[] Floats(params double[] v) { return v.SelectMany(x => BitConverter.GetBytes((float)x).Reverse()).ToArray(); }
    }
}
