using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NpcViewer
{
    /// <summary>A texture, unswizzled into rows of ARGB pixels. A in the high byte; 0 = fully transparent.</summary>
    sealed class Texture
    {
        public int W, H;
        public int[] Argb;
        public string Name;
        /// <summary>True if any texel has A &lt; 255 (8888 / 4444 / 1555).</summary>
        public bool HasAlpha;
        /// <summary>
        /// True if the card is opaque-format (usually RGB565) with a black field and a glow.
        /// Render.Shade chroma-keys luma &lt; 28. This is why the fountain spikes and pillar holos
        /// still drew as black: Shade already skipped A &lt; 60, but those texels are A=255 RGB=0.
        /// </summary>
        public bool PunchBlack;
        /// <summary>Filename starts with "eff_" sprites, fog, particles. Black field is chroma-keyed; luma becomes alpha.</summary>
        public bool IsEffect;
        /// <summary>Straight (non-premultiplied) blend of src over dst using src alpha.</summary>
        public static int Blend(int dst, int src, int a)
        {
            int ia = 255 - a;
            int dr = (dst >> 16) & 255, dg = (dst >> 8) & 255, db = dst & 255;
            int sr = (src >> 16) & 255, sg = (src >> 8) & 255, sb = src & 255;
            int r = (sr * a + dr * ia) / 255;
            int g = (sg * a + dg * ia) / 255;
            int b = (sb * a + db * ia) / 255;
            return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
        }
    }
    struct Vtx { public float X, Y, Z, U, V; public int Color; }     // Color: the baked light, ARGB (white when the shape has none)
    sealed class Tri
    {
        public Vtx A, B, C;
        public int Tex = -1;          // into Model.Textures
        public int Want = -1;         // into Model.Wanted: the texture its material names
        public int L = -1, Ia, Ib, Ic, Node = -1, Mtx = -1;     // where the corners came from (vertex list, index in it), the meshset's node and matrix, for posing (Motion.cs)
    }
    /// <summary>
    /// One NPC model (ob_&lt;n&gt;_*.nbl in Object/xf_obj_npc.afs), read from the player's own copy of the game:
    ///  - the .ynj is a Ninja object ("NYOB", big-endian). +8: where the object sits in the file; the object's pointers count from the archive's
    ///    body start (subtract the .ynj's own position). Object: centre xyz, radius, then {nMaterial, pMaterial}, {nVtxList, pVtxList},
    ///    {nPrimList, pPrimList}, {nNode, depth, pNode}, {nMtxPal, nSubobj, pSubobj}.
    ///  - vertex lists: {type, info}; info {format, layout, stride, count, data}. layout bits: 0x2 position (12 bytes), 0x8 weights (12), 0x10 normal (12),
    ///    0x40 colour (4, ARGB: a map's baked light), 0x80 a second colour (4), 0x100 one uv set (8), 0x200 two (16); in that order. Positions are in the model's own space (bind pose).
    ///  - primitive lists: {type, info}; info {format 0x4810, index count, strip count, strip lengths (u16), indices (u16)}: triangle strips.
    ///  - sub-objects (20 bytes: type, meshset count, meshsets, ...); meshset 0x28 bytes: centre, radius, node, matrix, material, vertex list, primitive list.
    ///  - materials: {type, info}; info +0x10 the texture description, whose +4 is the texture's place in the .ynt's name list.
    ///  - textures: TMLB/TMLL. e.Sub is GBIX+PVRT; pixels are in tm.Body at e.Pos after the 0x20 XVR envelope, largest mip first,
    ///    Morton/Z-order. 32-bit pixels are B, G, R, A. A=0 must be skipped in the rasterizer (Texture.Write) or the fountain/holos draw as black cards.
    /// </summary>
    sealed class Model
    {
        public List<Tri> Tris = new List<Tri>();
        public List<Texture> Textures = new List<Texture>();
        public float Cx, Cy, Cz, Radius;
        /// <summary>For posing (Motion.cs): each vertex list's corners, its three weights a corner (or null) and its bone list (matrix numbers);
        /// the shape's own bytes (its nodes are read from them).</summary>
        public List<(Vtx[] V, float[] W, int[] Mtx)> Lists = new List<(Vtx[] V, float[] W, int[] Mtx)>();
        public byte[] Shape;
        public int ShapeBase;
        /// <summary>The textures the shape's .ynt names, and which of them its own archive lacks (FillTextures finds those in other archives).</summary>
        public List<string> Wanted = new List<string>();
        public HashSet<int> Missing = new HashSet<int>();
        /// <summary>Textures the shape names but its archive doesn't have, from wherever find gets them (an enemy's textures are often in its own
        /// texture archive). Returns how many were found.</summary>
        public bool NeedsList => Wanted.Count == 0 && Tris.Any(t => t.Want >= 0);
        /// <summary>A texture list from another archive, for a shape whose own archive has none.</summary>
        public void UseList(List<string> names)
        {
            Wanted = names;
            Missing = new HashSet<int>(Enumerable.Range(0, names.Count));
        }
        public int FillTextures(Func<string, Texture> find)
        {
            int found = 0;
            foreach (int i in Missing.ToList())
            {
                if (i < 0 || i >= Wanted.Count) continue;
                var t = find(Wanted[i]);
                if (t == null) continue;
                Textures = new List<Texture>(Textures) { t };
                int at = Textures.Count - 1;
                foreach (var tri in Tris) if (tri.Want == i) tri.Tex = at;
                Missing.Remove(i);
                found++;
            }
            return found;
        }
        public bool ShapeLe;
        /// <summary>An NPC model: the archive's one .ynj. With names, every .ynj whose name holds one of them, drawn together (a scene's rooms, for checks).</summary>
        public static Model Load(byte[] archive, params string[] names)
        {
            var nbl = Nbl.Read(archive);
            var tmlb = LoadTextures(archive, nbl.Key);
            var shapes = names.Length == 0 ? nbl.Files.Where(f => IsShape(f.Name)).Take(1).ToList()
                : nbl.Files.Where(f => IsShape(f.Name) && names.Any(n => f.Name.Contains(n))).ToList();
            if (shapes.Count == 0) throw new Exception("this model has no 3D shape (.ynj)");
            Model all = null;
            foreach (var fj in shapes)
            {
                var ft = TexList(nbl, fj.Name);
                var one = LoadShape(nbl, fj, ft, tmlb);
                if (all == null) all = one;
                else all.Tris.AddRange(one.Tris);
            }
            if (shapes.Count > 1)
            {
                float x0 = all.Tris.Min(t => Math.Min(t.A.X, Math.Min(t.B.X, t.C.X))), x1 = all.Tris.Max(t => Math.Max(t.A.X, Math.Max(t.B.X, t.C.X)));
                float y0 = all.Tris.Min(t => Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y))), y1 = all.Tris.Max(t => Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y)));
                float z0 = all.Tris.Min(t => Math.Min(t.A.Z, Math.Min(t.B.Z, t.C.Z))), z1 = all.Tris.Max(t => Math.Max(t.A.Z, Math.Max(t.B.Z, t.C.Z)));
                all.Cx = (x0 + x1) / 2; all.Cy = (y0 + y1) / 2; all.Cz = (z0 + z1) / 2;
                all.Radius = (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0) + (z1 - z0) * (z1 - z0)) / 2;
            }
            return all;
        }
        /// <summary>A 3D shape: .ynj on the 360, .xnj in the PC version's archives.</summary>
        public static bool IsShape(string name) { return name.EndsWith(".ynj") || name.EndsWith(".xnj"); }
        /// <summary>The texture list (.ynt / .xnt) of that shape, or the archive's first.</summary>
        public static NblEntry TexList(Nbl nbl, string shape)
        {
            string want = shape.Substring(0, shape.Length - 1) + "t";
            return nbl.Files.FirstOrDefault(f => f.Name == want) ?? nbl.Files.FirstOrDefault(f => f.Name.EndsWith(".ynt") || f.Name.EndsWith(".xnt"));
        }
        internal static Model LoadShape(Nbl nbl, NblEntry fj, NblEntry ft, List<Texture> tmlb)
        {
            var m = new Model();
            var texNames = new List<string>();
            if (ft != null)
            {
                texNames = TexNames(nbl.Body, ft.Pos, ft.Size);
                if (texNames.Count == 0)
                {
                    string s = Encoding.ASCII.GetString(nbl.Body, ft.Pos, ft.Size);
                    foreach (Match x in Regex.Matches(s, @"([a-z0-9_]+)\.xvr")) texNames.Add(x.Groups[1].Value);
                }
            }
            var b = new byte[fj.Size];
            Array.Copy(nbl.Body, fj.Pos, b, 0, fj.Size);
            int B = fj.Pos;
            string kind = Encoding.ASCII.GetString(b, 0, 4);
            if (kind != "NYOB" && kind != "NXOB") throw new Exception("not a Ninja model");
            bool le = kind == "NXOB";           // the PC version's shapes: the same layout, little-endian
            uint U(int o) => le ? BitConverter.ToUInt32(b, o) : Bin.Be32(b, o);
            float F(int o) => le ? BitConverter.ToSingle(b, o) : Bin.BeF(b, o);
            ushort H(int o) => le ? BitConverter.ToUInt16(b, o) : Bin.Be16(b, o);
            int Ptr(uint p) => (int)p - B;
            m.Shape = b; m.ShapeBase = B; m.ShapeLe = le;
            int obj = (int)U(8);
            m.Cx = F(obj); m.Cy = F(obj + 4); m.Cz = F(obj + 8); m.Radius = F(obj + 12);
            int nMat = (int)U(obj + 16), pMat = Ptr(U(obj + 20)), nVtx = (int)U(obj + 24), pVtx = Ptr(U(obj + 28)), nPrim = (int)U(obj + 32), pPrim = Ptr(U(obj + 36));
            int nSub = (int)U(obj + 56), pSub = Ptr(U(obj + 60));
            var vlists = new List<Vtx[]>();
            for (int i = 0; i < nVtx; i++)
            {
                int info = Ptr(U(pVtx + i * 8 + 4));
                uint layout = U(info + 4);
                int stride = (int)U(info + 8), count = (int)U(info + 12), data = Ptr(U(info + 16));
                int colAt = 12 + ((layout & 0x8) != 0 ? 12 : 0) + ((layout & 0x10) != 0 ? 12 : 0);
                int uvAt = colAt + ((layout & 0x40) != 0 ? 4 : 0) + ((layout & 0x80) != 0 ? 4 : 0);
                bool hasUv = (layout & 0x300) != 0, hasCol = (layout & 0x40) != 0;
                var vs = new Vtx[count];
                for (int k = 0; k < count; k++)
                {
                    int q = data + k * stride;
                    vs[k] = new Vtx { X = F(q), Y = F(q + 4), Z = F(q + 8),
                        U = hasUv ? F(q + uvAt) : 0, V = hasUv ? F(q + uvAt + 4) : 0,
                        Color = hasCol ? (int)U(q + colAt) : -1 };
                }
                vlists.Add(vs);
                float[] wts = null;
                int[] mtx = new int[0];
                if ((layout & 0x8) != 0)
                {
                    wts = new float[count * 3];
                    for (int k = 0; k < count; k++) for (int j = 0; j < 3; j++) wts[k * 3 + j] = F(data + k * stride + 12 + 4 * j);
                    int nb = (int)U(info + 20); uint pb = U(info + 24);
                    if (nb > 0 && nb <= 64 && pb != 0) { mtx = new int[nb]; for (int k = 0; k < nb; k++) mtx[k] = (int)U(Ptr(pb) + 4 * k); }
                }
                m.Lists.Add((vs, wts, mtx));
            }
            var prims = new List<(ushort[] Lens, ushort[] Idx)>();
            for (int i = 0; i < nPrim; i++)
            {
                int info = Ptr(U(pPrim + i * 8 + 4));
                int nIdx = (int)U(info + 4), nStrip = (int)U(info + 8), pLen = Ptr(U(info + 12)), pIdx = Ptr(U(info + 16));
                var lens = new ushort[nStrip];
                for (int k = 0; k < nStrip; k++) lens[k] = H(pLen + 2 * k);
                var idx = new ushort[nIdx];
                for (int k = 0; k < nIdx; k++) idx[k] = H(pIdx + 2 * k);
                prims.Add((lens, idx));
            }
            var matTex = new List<int>();
            for (int i = 0; i < nMat; i++)
            {
                int info = Ptr(U(pMat + i * 8 + 4));
                uint desc = U(info + 16);
                matTex.Add(desc != 0 ? (int)U(Ptr(desc) + 4) : -1);
            }
            // a material names a texture by its place in the .ynt list; the TMLB part has the same textures, possibly in another order
            var byYnt = texNames.Select(n => Best(tmlb, n)).ToList();
            m.Wanted = texNames;
            for (int i = 0; i < texNames.Count; i++) if (tmlb.FindIndex(t => t.Name == texNames[i] + ".xvr") < 0) m.Missing.Add(i);
            if (Environment.GetEnvironmentVariable("POSE_DEBUG") != null)
            {
                Console.WriteLine("  ynt names [" + string.Join(",", texNames) + "] -> [" + string.Join(",", byYnt) + "], material textures [" + string.Join(",", matTex) + "]");
                for (int si = 0; si < nSub; si++)
                {
                    int nMs = (int)U(pSub + si * 20 + 4), pMs = Ptr(U(pSub + si * 20 + 8));
                    Console.WriteLine("  sub " + si + " type " + U(pSub + si * 20).ToString("x") + ": " + string.Join(" ", Enumerable.Range(0, nMs).Select(k => "m" + U(pMs + k * 0x28 + 24) + "/v" + U(pMs + k * 0x28 + 28) + "/p" + U(pMs + k * 0x28 + 32))));
                }
            }
            m.Textures = tmlb;
            for (int si = 0; si < nSub; si++)
            {
                int nMs = (int)U(pSub + si * 20 + 4), pMs = Ptr(U(pSub + si * 20 + 8));
                for (int k = 0; k < nMs; k++)
                {
                    int ms = pMs + k * 0x28;
                    int mat = (int)U(ms + 24), vl = (int)U(ms + 28), pl = (int)U(ms + 32), node = (int)U(ms + 16), msMtx = (int)U(ms + 20);
                    if (vl >= vlists.Count || pl >= prims.Count) continue;
                    var verts = vlists[vl];
                    var (lens, idx) = prims[pl];
                    int ti = mat < matTex.Count ? matTex[mat] : -1;
                    int tex = ti >= 0 && ti < byYnt.Count ? byYnt[ti] : -1;
                    int want = ti;
                    int at = 0;
                    foreach (var len in lens)
                    {
                        for (int j = 0; j + 2 < len; j++)
                        {
                            int a = idx[at + j], c = idx[at + j + 1], d = idx[at + j + 2];
                            if (a == c || c == d || a == d || a >= verts.Length || c >= verts.Length || d >= verts.Length) continue;
                            m.Tris.Add(new Tri { A = verts[a], B = verts[c], C = verts[d], Tex = tex, Want = want, L = vl, Ia = a, Ib = c, Ic = d, Node = node, Mtx = msMtx });
                        }
                        at += len;
                    }
                }
            }
            return m;
        }
        /// <summary>A texture list (.ynt "NYTL", big-endian; .xnt little-endian): root {count, entries}, each entry with the name's place at +4 (the
        /// entry's size found from the names: 0x14 to 0x20). Pointers count from the archive's body; names lose their ".xvr".</summary>
        public static List<string> TexNames(byte[] body, int pos, int size)
        {
            var names = new List<string>();
            if (size < 16) return names;
            bool le = body[pos + 1] == (byte)'X';
            uint U(int o) => le ? BitConverter.ToUInt32(body, o) : Bin.Be32(body, o);
            int root = pos + (int)U(pos + 8) - (le ? 0 : 0);
            if (root < pos || root + 8 > pos + size) root = (int)U(pos + 8);
            if (root < 0 || root + 8 > body.Length) return names;
            int n = (int)U(root), list = (int)U(root + 4);
            if (n <= 0 || n > 1024 || list <= 0 || list >= body.Length) return names;
            foreach (int step in new[] { 0x14, 0x18, 0x1C, 0x20, 0x10, 0x0C })
            {
                var got = new List<string>();
                for (int k = 0; k < n; k++)
                {
                    int e = list + step * k;
                    if (e + 8 > body.Length) break;
                    int at = (int)U(e + 4);
                    if (at <= 0 || at >= body.Length) break;
                    int z = at; while (z < body.Length && body[z] != 0 && z - at < 64) z++;
                    string nm = Encoding.ASCII.GetString(body, at, z - at);
                    if (!nm.EndsWith(".xvr") && !nm.EndsWith(".gim") && !nm.EndsWith(".dds")) break;
                    got.Add(nm.Substring(0, nm.Length - 4));
                }
                if (got.Count == n) return got;
            }
            return names;
        }
        /// <summary>The TMLB texture of that name (or, failing that, the one whose name ends most like it).</summary>
        static int Best(List<Texture> list, string name)
        {
            int exact = list.FindIndex(t => t.Name == name + ".xvr");
            if (exact >= 0) return exact;
            int best = -1, score = -1;
            for (int i = 0; i < list.Count; i++)
            {
                string a = Regex.Replace(list[i].Name.Replace(".xvr", ""), "[^a-z0-9_]", ""), x = name;
                int s = 0;
                while (s < a.Length && s < x.Length && a[a.Length - 1 - s] == x[x.Length - 1 - s]) s++;
                if (s > score) { score = s; best = i; }
            }
            return best;
        }
        // LoadTextures: decode every XVR in the archive's TMLB part (TMLL on PC).
        // e.Pos/e.Size locate each entry in tm.Body; e.Sub is its GBIX+PVRT header.
        // Pixel data follows a 0x20-byte in-body XVR prefix at e.Pos, with mip 0
        // (full size) first and any smaller mip levels after it.
        // 32-bit / 4444 / 1555 already carry A in Argb. Render.cs must call Texture.Write
        // instead of assigning the colour blindly, or A=0 becomes a black card.
        internal static List<Texture> LoadTextures(byte[] archive, uint key)
        {
            var list = new List<Texture>();
            int t = Find(archive, "TMLB");
            if (t < 0) t = Find(archive, "TMLL");
            if (t < 0) return list;
            var tm = Nbl.Read(archive, t, key, false);
            foreach (var e in tm.Files)
            {
                int g = Find(e.Sub, "PVRT");              // e.Sub: 0x20-byte GBIX+PVRT header from the header table, not from tm.Body
                if (g < 0) continue;
                int fmt = e.Sub[g + 8];        // pixel format: 0x06=ARGB8888, 0x05=RGB565, 0x04=ARGB4444, 0x02=ARGB1555
                int dfmt = e.Sub[g + 9];       // data format: 0x70=raster without mipmaps, 0x71=raster with mipmaps, 0x73+=DXT (not handled here)
                int w = BitConverter.ToUInt16(e.Sub, g + 12);
                int h = BitConverter.ToUInt16(e.Sub, g + 14);
                if (w <= 0 || h <= 0) continue;
                // Take bytes-per-pixel from the format byte. The old size test
                // (bytes >= w*h*4) can misclassify mipmapped 16-bit textures.
                int bpp = fmt == 0x06 ? 4 : 2;
                // Position this entry independently from e.Pos. The old sequential
                // cursor started at 0 and drifted because it ignored e.Pos and the
                // alignment padding between entries in the body.
                int pixelStart = e.Pos + 0x20; // skip the 0x20-byte in-body XVR prefix (not the GBIX+PVRT header, which is in e.Sub)
                // Archive Explorer (XvrImageParameters): entries whose in-body prefix
                // starts 0x00084001 and has zero at +0x14 keep their pixels at +0x7E0.
                if (e.Pos + 0x18 <= tm.Body.Length &&
                    BitConverter.ToInt32(tm.Body, e.Pos) == 0x00084001 &&
                    BitConverter.ToInt32(tm.Body, e.Pos + 0x14) == 0)
                    pixelStart = e.Pos + 0x7E0;
                int pixelBytes = e.Size - (pixelStart - e.Pos); // pixel payload from pixelStart to the end of this entry, including any mip chain
                int imageBytes = w * h * bpp;                   // mip 0 only
                if (imageBytes > pixelBytes) continue;          // truncated entry: no room for a full mip 0
                // Mip levels are stored largest first, so mip 0 starts at pixelStart.
                // (Archive Explorer's decoder reads w x h first, then w/2 x h/2, etc.)
                // Starting at pixelBytes - imageBytes would land inside mip 0 and
                // scramble its Morton blocks; do not offset for 0x71.
                if (Environment.GetEnvironmentVariable("TEXTURE_DEBUG") != null)
                    Console.WriteLine("  " + e.Name + ": Pos=0x" + e.Pos.ToString("X") + " Size=0x" + e.Size.ToString("X") + " fmt=0x" + fmt.ToString("X2") + " dfmt=0x" + dfmt.ToString("X2") + " " + w + "x" + h + " pixelStart=0x" + pixelStart.ToString("X"));
                int dataStart = pixelStart;
                var tex = new Texture { W = w, H = h, Argb = new int[w * h], Name = e.Name };
                int side = Math.Min(w, h);
                bool hasA = false;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int block = w >= h ? x / side : y / side;
                        int k = dataStart + (block * side * side + Morton(x % side, y % side)) * bpp;
                        if (k + bpp > tm.Body.Length) continue;
                        int c;
                        if (bpp == 4)
                            c = tm.Body[k + 3] << 24 | tm.Body[k + 2] << 16 | tm.Body[k + 1] << 8 | tm.Body[k];
                        else
                        {
                            int v = tm.Body[k] | tm.Body[k + 1] << 8;
                            c = Pixel16(v, fmt == 4 ? 1 : fmt == 2 ? 2 : Mode16);
                        }
                        tex.Argb[y * w + x] = c;
                        if (((uint)c >> 24) < 255) hasA = true;
                    }
                int dark = 0, lit = 0;
                for (int i = 0; i < tex.Argb.Length; i++)
                {
                    int luma = Math.Max((tex.Argb[i] >> 16) & 255, Math.Max((tex.Argb[i] >> 8) & 255, tex.Argb[i] & 255));
                    if (luma < 18) dark++;
                    else if (luma > 90) lit++;
                }
                tex.HasAlpha = hasA;
                // RGB565 (A always 255) glow cards: black field + a bright centre → chroma-key in Shade.
                if (!hasA && dark * 3 > tex.Argb.Length && lit > 8)
                    tex.PunchBlack = true;
                // eff_* = particles / fog / sprites (16×16 … 4096×4096). Always treat the black
                // backdrop as transparent: bake luma into A so Shade/Blend see a real alpha channel.
                string nm = e.Name ?? "";
                int slash = Math.Max(nm.LastIndexOf('/'), nm.LastIndexOf('\\'));
                if (slash >= 0) nm = nm.Substring(slash + 1);
                if (nm.StartsWith("eff_", StringComparison.OrdinalIgnoreCase))
                {
                    tex.IsEffect = true;
                    tex.PunchBlack = true;
                    tex.HasAlpha = true;
                    for (int i = 0; i < tex.Argb.Length; i++)
                    {
                        int c = tex.Argb[i];
                        int r8 = (c >> 16) & 255, g8 = (c >> 8) & 255, b8 = c & 255;
                        int luma = r8 > g8 ? (r8 > b8 ? r8 : b8) : (g8 > b8 ? g8 : b8);
                        int a8 = luma < 8 ? 0 : luma;   // black → A=0; fire/fog brightness → opacity
                        tex.Argb[i] = (a8 << 24) | (r8 << 16) | (g8 << 8) | b8;
                    }
                }
                list.Add(tex);
            }
            return list;
        }
        public static int Mode16 = 0;
        /// <summary>A 16-bit pixel: 0 RGB 565 (opaque), 1 ARGB 4444, 2 ARGB 1555.</summary>
        static int Pixel16(int v, int mode)
        {
            if (mode == 1) return ((v >> 12) & 15) * 17 << 24 | ((v >> 8) & 15) * 17 << 16 | ((v >> 4) & 15) * 17 << 8 | (v & 15) * 17;
            if (mode == 2) return ((v >> 15) != 0 ? 255 : 0) << 24 | ((v >> 10) & 31) * 255 / 31 << 16 | ((v >> 5) & 31) * 255 / 31 << 8 | (v & 31) * 255 / 31;
            return 255 << 24 | ((v >> 11) & 31) * 255 / 31 << 16 | ((v >> 5) & 63) * 255 / 63 << 8 | (v & 31) * 255 / 31;
        }
        static int Morton(int x, int y)
        {
            int r = 0;
            for (int i = 0; i < 11; i++) r |= ((x >> i) & 1) << (2 * i) | ((y >> i) & 1) << (2 * i + 1);
            return r;
        }
        static int Find(byte[] d, string s)
        {
            var p = Encoding.ASCII.GetBytes(s);
            for (int i = 0; i + p.Length <= d.Length; i++)
            {
                int k = 0;
                while (k < p.Length && d[i + k] == p[k]) k++;
                if (k == p.Length) return i;
            }
            return -1;
        }
    }
}
