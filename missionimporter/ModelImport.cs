using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace MissionImporter
{
    /// <summary>One corner of an imported model: where it is, its normal and its texture place (v from the top, as the 360's textures). Added 2026-12-22.</summary>
    public struct MVert { public float X, Y, Z, Nx, Ny, Nz, U, V; }

    /// <summary>One triangle of an imported model: three corners (counter-clockwise seen from outside) and its material. Added 2026-12-22.</summary>
    public struct MTri { public int A, B, C, Mat; }

    /// <summary>A material of an imported model: its colour, and the picture it is painted with (null: colour only). Added 2026-12-22.</summary>
    public sealed class MMat
    {
        public string Name = "";
        public Color Colour = Color.White;
        public float Alpha = 1;
        public string TexturePath;      // where the picture was found (null: none, or embedded in the file)
        public string TextureWanted;    // the name the model file gives
        public Bitmap Texture;          // 32-bit ARGB
    }

    /// <summary>
    /// A 3D model read from a .obj (+ .mtl), .3ds or .fbx file, in the game's way round: Y up, counter-clockwise triangles facing out
    /// (the beta's own map objects, ob_uxx_sd0_barrel01: 122 of 166 strip triangles face out counter-clockwise). Corners that share a place
    /// and a texture place are one vertex; normals are smoothed over each place. Added 2026-12-22.
    /// </summary>
    public sealed class ImportedModel
    {
        public string Name = "", SourcePath = "";
        public List<MVert> Verts = new List<MVert>();
        public List<MTri> Tris = new List<MTri>();
        public List<MMat> Materials = new List<MMat>();
        public List<string> Notes = new List<string>();

        public void Bounds(out float x0, out float y0, out float z0, out float x1, out float y1, out float z1)
        {
            x0 = y0 = z0 = float.MaxValue; x1 = y1 = z1 = float.MinValue;
            foreach (var v in Verts) { x0 = Math.Min(x0, v.X); y0 = Math.Min(y0, v.Y); z0 = Math.Min(z0, v.Z); x1 = Math.Max(x1, v.X); y1 = Math.Max(y1, v.Y); z1 = Math.Max(z1, v.Z); }
            if (Verts.Count == 0) x0 = y0 = z0 = x1 = y1 = z1 = 0;
        }

        /// <summary>Sizes the model by s and stands it on y = 0, centred on x and z (its place in the block is the spot's).</summary>
        public void ScaleAndStand(float s)
        {
            Bounds(out var x0, out var y0, out var z0, out var x1, out var y1, out var z1);
            float cx = (x0 + x1) / 2, cz = (z0 + z1) / 2;
            for (int i = 0; i < Verts.Count; i++) { var v = Verts[i]; v.X = (v.X - cx) * s; v.Y = (v.Y - y0) * s; v.Z = (v.Z - cz) * s; Verts[i] = v; }
        }

        /// <summary>Smooth normals: each vertex gets the area-weighted mean of the faces round every vertex at its place.</summary>
        public void SmoothNormals()
        {
            var acc = new Dictionary<(float, float, float), (double X, double Y, double Z)>();
            var face = new List<(double, double, double)>();
            foreach (var t in Tris)
            {
                MVert a = Verts[t.A], b = Verts[t.B], c = Verts[t.C];
                double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, wx = c.X - a.X, wy = c.Y - a.Y, wz = c.Z - a.Z;
                var n = (uy * wz - uz * wy, uz * wx - ux * wz, ux * wy - uy * wx);
                face.Add(n);
                foreach (var v in new[] { a, b, c })
                {
                    var k = (v.X, v.Y, v.Z);
                    acc.TryGetValue(k, out var s);
                    acc[k] = (s.X + n.Item1, s.Y + n.Item2, s.Z + n.Item3);
                }
            }
            for (int i = 0; i < Verts.Count; i++)
            {
                var v = Verts[i];
                if (!acc.TryGetValue((v.X, v.Y, v.Z), out var n)) continue;
                double l = Math.Sqrt(n.X * n.X + n.Y * n.Y + n.Z * n.Z);
                if (l > 0) { v.Nx = (float)(n.X / l); v.Ny = (float)(n.Y / l); v.Nz = (float)(n.Z / l); } else { v.Nx = 0; v.Ny = 1; v.Nz = 0; }
                Verts[i] = v;
            }
        }

        public int TextureCount => Materials.Count(m => m.Texture != null);
    }

    /// <summary>
    /// Reads .obj (+ .mtl), .3ds and .fbx (binary and ASCII, 6.x and 7.x) models and their pictures (.png, .jpg, .bmp, .gif, .tga, .dds),
    /// with no library: the Level Editor's "Import model" (added 2026-12-22).
    /// </summary>
    public static class ModelImport
    {
        public const string Filter = "3D models (*.obj;*.3ds;*.fbx)|*.obj;*.3ds;*.fbx|Wavefront OBJ (*.obj)|*.obj|3D Studio (*.3ds)|*.3ds|FBX (*.fbx)|*.fbx";
        static readonly string[] PictureKinds = { ".png", ".jpg", ".jpeg", ".tga", ".dds", ".bmp", ".gif" };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static ImportedModel Load(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            ImportedModel m = ext == ".obj" ? LoadObj(path) : ext == ".3ds" ? Load3ds(path) : ext == ".fbx" ? LoadFbx(path) : throw new Exception("not a .obj, .3ds or .fbx file");
            m.SourcePath = path;
            m.Name = Path.GetFileNameWithoutExtension(path);
            // drop triangles with a corner out of range or two corners at one place
            m.Tris = m.Tris.Where(t => t.A >= 0 && t.B >= 0 && t.C >= 0 && t.A < m.Verts.Count && t.B < m.Verts.Count && t.C < m.Verts.Count && t.A != t.B && t.B != t.C && t.A != t.C).ToList();
            // and triangles with no area (corners at one place under different texture places, as at a sphere's poles): they would only use up the budget
            m.Bounds(out var bx0, out var by0, out var bz0, out var bx1, out var by1, out var bz1);
            double tiny = Math.Pow(Math.Max(1e-12, Math.Max(bx1 - bx0, Math.Max(by1 - by0, bz1 - bz0))), 2) * 1e-12;
            m.Tris = m.Tris.Where(t =>
            {
                MVert a = m.Verts[t.A], b = m.Verts[t.B], c = m.Verts[t.C];
                double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, wx = c.X - a.X, wy = c.Y - a.Y, wz = c.Z - a.Z;
                double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                return nx * nx + ny * ny + nz * nz > tiny * tiny;
            }).ToList();
            if (m.Tris.Count == 0) throw new Exception("the file has no triangles this reader understands");
            if (m.Materials.Count == 0) m.Materials.Add(new MMat { Name = "default" });
            for (int i = 0; i < m.Tris.Count; i++) { var t = m.Tris[i]; if (t.Mat < 0 || t.Mat >= m.Materials.Count) { t.Mat = 0; m.Tris[i] = t; } }
            m.SmoothNormals();
            foreach (var mat in m.Materials.Where(x => x.Texture == null && !string.IsNullOrEmpty(x.TextureWanted)))
                m.Notes.Add("picture not found: " + mat.TextureWanted + " (material " + mat.Name + ")");
            return m;
        }

        // ------------------------------------------------------------ building: corners welded by place and texture place

        sealed class Builder
        {
            public readonly ImportedModel M = new ImportedModel();
            readonly Dictionary<(float, float, float, float, float), int> seen = new Dictionary<(float, float, float, float, float), int>();
            public int Corner(float x, float y, float z, float u, float v)
            {
                var k = (x, y, z, u, v);
                if (seen.TryGetValue(k, out int i)) return i;
                M.Verts.Add(new MVert { X = x, Y = y, Z = z, U = u, V = v, Ny = 1 });
                return seen[k] = M.Verts.Count - 1;
            }
            public void Polygon(List<int> c, int mat)
            {
                for (int k = 1; k + 1 < c.Count; k++) M.Tris.Add(new MTri { A = c[0], B = c[k], C = c[k + 1], Mat = mat });
            }
        }

        // ------------------------------------------------------------ pictures

        /// <summary>The picture a model names, looked for as given, beside the model, in its textures folder, and under the other picture kinds.</summary>
        public static string FindTexture(string modelDir, string given)
        {
            if (string.IsNullOrWhiteSpace(given)) return null;
            given = given.Trim().Trim('"').Replace('/', Path.DirectorySeparatorChar);
            string file;
            try { file = Path.GetFileName(given); } catch (ArgumentException) { return null; }
            var places = new List<string>();
            try { if (Path.IsPathRooted(given)) places.Add(given); else places.Add(Path.Combine(modelDir, given)); } catch (ArgumentException) { }
            foreach (var sub in new[] { "", "textures", "Textures", "texture", "tex", "maps", "images", Path.Combine("..", "textures") })
                places.Add(Path.Combine(modelDir, sub, file));
            foreach (var p in places)
            {
                if (File.Exists(p)) return Path.GetFullPath(p);
                foreach (var e in PictureKinds) { var q = Path.ChangeExtension(p, e); if (File.Exists(q)) return Path.GetFullPath(q); }
            }
            return null;
        }

        /// <summary>A picture file as a 32-bit ARGB bitmap: .tga and .dds read here, the rest through GDI+.</summary>
        public static Bitmap LoadTexture(string path) => LoadTexture(File.ReadAllBytes(path), Path.GetExtension(path));

        public static Bitmap LoadTexture(byte[] d, string ext)
        {
            ext = (ext ?? "").ToLowerInvariant();
            if (d.Length >= 4 && d[0] == 'D' && d[1] == 'D' && d[2] == 'S' && d[3] == ' ') return ReadDds(d);
            bool gdi = d.Length > 4 && ((d[0] == 0x89 && d[1] == 'P') || (d[0] == 0xFF && d[1] == 0xD8) || (d[0] == 'B' && d[1] == 'M') || (d[0] == 'G' && d[1] == 'I'));
            if (!gdi && (ext == ".tga" || ext == "")) return ReadTga(d);
            using (var ms = new MemoryStream(d))
            using (var img = Image.FromStream(ms))
            {
                var b = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(b)) g.DrawImage(img, 0, 0, img.Width, img.Height);
                return b;
            }
        }

        public static Bitmap FromArgb(int w, int h, int[] argb)
        {
            var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var bd = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            for (int y = 0; y < h; y++) Marshal.Copy(argb, y * w, bd.Scan0 + y * bd.Stride, w);
            b.UnlockBits(bd);
            return b;
        }

        public static int[] Pixels(Bitmap b)
        {
            var p = new int[b.Width * b.Height];
            var bd = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            for (int y = 0; y < b.Height; y++) Marshal.Copy(bd.Scan0 + y * bd.Stride, p, y * b.Width, b.Width);
            b.UnlockBits(bd);
            return p;
        }

        /// <summary>Truevision TGA: types 1/9 (palette), 2/10 (colour, 15/16/24/32-bit), 3/11 (grey), RLE or not, either origin.</summary>
        static Bitmap ReadTga(byte[] d)
        {
            if (d.Length < 18) throw new Exception("not a TGA picture");
            int idLen = d[0], cmType = d[1], type = d[2], cmFirst = BitConverter.ToUInt16(d, 3), cmLen = BitConverter.ToUInt16(d, 5), cmBits = d[7];
            int w = BitConverter.ToUInt16(d, 12), h = BitConverter.ToUInt16(d, 14), bpp = d[16], desc = d[17];
            if (w == 0 || h == 0 || !(type == 1 || type == 2 || type == 3 || type == 9 || type == 10 || type == 11)) throw new Exception("a TGA picture of a kind this does not read (type " + type + ")");
            int at = 18 + idLen;
            var pal = new int[cmType == 1 ? cmFirst + cmLen : 0];
            int cmBytes = (cmBits + 7) / 8;
            if (cmType == 1) { for (int i = 0; i < cmLen; i++) pal[cmFirst + i] = Px(d, at + i * cmBytes, cmBits, false); at += cmLen * cmBytes; }
            int pb = (bpp + 7) / 8;
            var px = new int[w * h];
            bool rle = type >= 9;
            int n = 0;
            int Read(int o) => type == 1 || type == 9 ? (d[o] < pal.Length ? pal[d[o]] : 0) : Px(d, o, bpp, type == 3 || type == 11);
            while (n < px.Length && at < d.Length)
            {
                if (!rle) { px[n++] = Read(at); at += pb; continue; }
                int c = d[at++], count = (c & 0x7F) + 1;
                if ((c & 0x80) != 0) { int v = Read(at); at += pb; for (int k = 0; k < count && n < px.Length; k++) px[n++] = v; }
                else for (int k = 0; k < count && n < px.Length; k++) { px[n++] = Read(at); at += pb; }
            }
            var o2 = new int[w * h];
            bool top = (desc & 0x20) != 0, right = (desc & 0x10) != 0;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                    o2[y * w + x] = px[(top ? y : h - 1 - y) * w + (right ? w - 1 - x : x)];
            return FromArgb(w, h, o2);
        }

        static int Px(byte[] d, int o, int bits, bool grey)
        {
            if (o + (bits + 7) / 8 > d.Length) return 0;
            if (grey) { int g = d[o]; return unchecked((int)0xFF000000) | g << 16 | g << 8 | g; }
            if (bits == 32) return d[o + 3] << 24 | d[o + 2] << 16 | d[o + 1] << 8 | d[o];
            if (bits == 24) return unchecked((int)0xFF000000) | d[o + 2] << 16 | d[o + 1] << 8 | d[o];
            if (bits == 15 || bits == 16) { int v = BitConverter.ToUInt16(d, o); int r = (v >> 10 & 31) * 255 / 31, g = (v >> 5 & 31) * 255 / 31, b = (v & 31) * 255 / 31; return unchecked((int)0xFF000000) | r << 16 | g << 8 | b; }
            return d[o] * 0x010101 | unchecked((int)0xFF000000);
        }

        /// <summary>DirectDraw Surface, the first level: DXT1, DXT3, DXT5 (also as DX10 BC1-3) and plain 32/24-bit colour with masks.</summary>
        static Bitmap ReadDds(byte[] d)
        {
            int h = BitConverter.ToInt32(d, 12), w = BitConverter.ToInt32(d, 16), pfFlags = BitConverter.ToInt32(d, 80);
            string four = Encoding.ASCII.GetString(d, 84, 4);
            int bits = BitConverter.ToInt32(d, 88);
            uint rm = BitConverter.ToUInt32(d, 92), gm = BitConverter.ToUInt32(d, 96), bm = BitConverter.ToUInt32(d, 100), am = BitConverter.ToUInt32(d, 104);
            int at = 128;
            if (four == "DX10")
            {
                int dxgi = BitConverter.ToInt32(d, 128);
                at += 20;
                four = dxgi == 70 || dxgi == 71 || dxgi == 72 ? "DXT1" : dxgi == 73 || dxgi == 74 || dxgi == 75 ? "DXT3" : dxgi == 76 || dxgi == 77 || dxgi == 78 ? "DXT5" : null;
                if (four == null)
                {
                    if (dxgi == 28 || dxgi == 29) { bits = 32; rm = 0xFF; gm = 0xFF00; bm = 0xFF0000; am = 0xFF000000; }
                    else if (dxgi == 87 || dxgi == 91) { bits = 32; rm = 0xFF0000; gm = 0xFF00; bm = 0xFF; am = 0xFF000000; }
                    else throw new Exception("a DDS picture of a kind this does not read (DXGI " + dxgi + ")");
                    pfFlags = 0x41;
                }
            }
            var px = new int[w * h];
            if ((pfFlags & 4) != 0 || four == "DXT1" || four == "DXT3" || four == "DXT5")
            {
                if (four != "DXT1" && four != "DXT3" && four != "DXT5") throw new Exception("a DDS picture of a kind this does not read (" + four + ")");
                int bs = four == "DXT1" ? 8 : 16;
                for (int by = 0; by < (h + 3) / 4; by++)
                    for (int bx = 0; bx < (w + 3) / 4; bx++, at += bs)
                    {
                        if (at + bs > d.Length) break;
                        int c = four == "DXT1" ? at : at + 8;
                        ushort c0 = BitConverter.ToUInt16(d, c), c1 = BitConverter.ToUInt16(d, c + 2);
                        var col = new int[4];
                        int R(ushort v) => (v >> 11 & 31) * 255 / 31; int G(ushort v) => (v >> 5 & 63) * 255 / 63; int B(ushort v) => (v & 31) * 255 / 31;
                        int Mk(int a, int r, int g, int b) => a << 24 | r << 16 | g << 8 | b;
                        col[0] = Mk(255, R(c0), G(c0), B(c0)); col[1] = Mk(255, R(c1), G(c1), B(c1));
                        if (c0 > c1 || four != "DXT1")
                        {
                            col[2] = Mk(255, (2 * R(c0) + R(c1)) / 3, (2 * G(c0) + G(c1)) / 3, (2 * B(c0) + B(c1)) / 3);
                            col[3] = Mk(255, (R(c0) + 2 * R(c1)) / 3, (G(c0) + 2 * G(c1)) / 3, (B(c0) + 2 * B(c1)) / 3);
                        }
                        else { col[2] = Mk(255, (R(c0) + R(c1)) / 2, (G(c0) + G(c1)) / 2, (B(c0) + B(c1)) / 2); col[3] = 0; }
                        uint idx = BitConverter.ToUInt32(d, c + 4);
                        var alpha = new int[16];
                        if (four == "DXT3") { ulong a = BitConverter.ToUInt64(d, at); for (int i = 0; i < 16; i++) alpha[i] = (int)(a >> (4 * i) & 15) * 17; }
                        else if (four == "DXT5")
                        {
                            int a0 = d[at], a1 = d[at + 1];
                            ulong ab = 0; for (int i = 0; i < 6; i++) ab |= (ulong)d[at + 2 + i] << (8 * i);
                            var av = new int[8]; av[0] = a0; av[1] = a1;
                            if (a0 > a1) for (int i = 1; i < 7; i++) av[i + 1] = ((7 - i) * a0 + i * a1) / 7;
                            else { for (int i = 1; i < 5; i++) av[i + 1] = ((5 - i) * a0 + i * a1) / 5; av[6] = 0; av[7] = 255; }
                            for (int i = 0; i < 16; i++) alpha[i] = av[(int)(ab >> (3 * i) & 7)];
                        }
                        for (int i = 0; i < 16; i++)
                        {
                            int x = bx * 4 + (i & 3), y = by * 4 + (i >> 2);
                            if (x >= w || y >= h) continue;
                            int v = col[idx >> (2 * i) & 3];
                            if (four != "DXT1") v = (v & 0xFFFFFF) | alpha[i] << 24;
                            px[y * w + x] = v;
                        }
                    }
            }
            else
            {
                int pb = bits / 8;
                int Ch(uint v, uint mask) { if (mask == 0) return -1; int sh = 0; while ((mask >> sh & 1) == 0) sh++; uint mx = mask >> sh; return (int)((v & mask) >> sh) * 255 / (int)Math.Max(1, mx); }
                for (int i = 0; i < w * h && at + pb <= d.Length; i++, at += pb)
                {
                    uint v = 0; for (int k = 0; k < pb; k++) v |= (uint)d[at + k] << (8 * k);
                    int a = (pfFlags & 1) != 0 ? Ch(v, am) : 255;
                    px[i] = (a < 0 ? 255 : a) << 24 | Math.Max(0, Ch(v, rm)) << 16 | Math.Max(0, Ch(v, gm)) << 8 | Math.Max(0, Ch(v, bm));
                }
            }
            return FromArgb(w, h, px);
        }

        static void TryTexture(MMat mat, string dir, string wanted, byte[] embedded = null)
        {
            mat.TextureWanted = wanted;
            var p = FindTexture(dir, wanted);
            try
            {
                if (p != null) { mat.Texture = LoadTexture(p); mat.TexturePath = p; }
                else if (embedded != null && embedded.Length > 16) mat.Texture = LoadTexture(embedded, Path.GetExtension(wanted ?? ""));
            }
            catch (Exception) { mat.Texture = null; }
        }

        // ------------------------------------------------------------ Wavefront OBJ (+ MTL)

        static float Fl(string s) => float.TryParse(s, NumberStyles.Float, Inv, out var f) ? f : 0;

        static ImportedModel LoadObj(string path)
        {
            string dir = Path.GetDirectoryName(path);
            var b = new Builder();
            var pos = new List<(float, float, float)>();
            var uv = new List<(float, float)>();
            var mats = new Dictionary<string, int>(StringComparer.Ordinal);
            int cur = -1;
            int Mat(string name)
            {
                if (mats.TryGetValue(name, out int i)) return i;
                b.M.Materials.Add(new MMat { Name = name });
                return mats[name] = b.M.Materials.Count - 1;
            }
            var corners = new List<int>();
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var t = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                switch (t[0])
                {
                    case "v": if (t.Length >= 4) pos.Add((Fl(t[1]), Fl(t[2]), Fl(t[3]))); break;
                    case "vt": uv.Add((t.Length > 1 ? Fl(t[1]) : 0, t.Length > 2 ? Fl(t[2]) : 0)); break;
                    case "usemtl": cur = Mat(t.Length > 1 ? line.Substring(line.IndexOf(t[1], 6, StringComparison.Ordinal)).Trim() : "default"); break;
                    case "mtllib":
                        {
                            string lib = line.Substring(6).Trim();
                            string lp = FindFile(dir, lib);
                            if (lp != null) ReadMtl(lp, b.M, Mat);
                            else b.M.Notes.Add("material file not found: " + lib);
                        }
                        break;
                    case "f":
                        corners.Clear();
                        for (int k = 1; k < t.Length; k++)
                        {
                            var p = t[k].Split('/');
                            int vi = Idx(p[0], pos.Count), ti = p.Length > 1 && p[1].Length > 0 ? Idx(p[1], uv.Count) : -1;
                            if (vi < 0 || vi >= pos.Count) continue;
                            var (x, y, z) = pos[vi];
                            var (u, v) = ti >= 0 && ti < uv.Count ? uv[ti] : (0f, 0f);
                            corners.Add(b.Corner(x, y, z, u, 1 - v));
                        }
                        if (cur < 0) cur = Mat("default");
                        b.Polygon(corners, cur);
                        break;
                }
            }
            return b.M;
        }

        static int Idx(string s, int count) { if (!int.TryParse(s, NumberStyles.Integer, Inv, out int i)) return -1; return i < 0 ? count + i : i - 1; }

        static string FindFile(string dir, string name)
        {
            name = name.Trim().Trim('"');
            foreach (var p in new[] { Path.Combine(dir, name), Path.Combine(dir, Path.GetFileName(name)) }) if (File.Exists(p)) return p;
            return null;
        }

        static void ReadMtl(string path, ImportedModel m, Func<string, int> mat)
        {
            string dir = Path.GetDirectoryName(path);
            MMat cur = null;
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var t = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                string key = t[0].ToLowerInvariant();
                if (key == "newmtl") { cur = m.Materials[mat(line.Substring(6).Trim())]; continue; }
                if (cur == null) continue;
                if (key == "kd" && t.Length >= 4) cur.Colour = Color.FromArgb(255, C255(Fl(t[1])), C255(Fl(t[2])), C255(Fl(t[3])));
                else if (key == "d" && t.Length >= 2) cur.Alpha = Fl(t[1]);
                else if (key == "tr" && t.Length >= 2) cur.Alpha = 1 - Fl(t[1]);
                else if (key == "map_kd" && cur.Texture == null)
                {
                    // options (-s 1 1 1, -o ..., -bm 1 ...) come before the file name, which may hold spaces
                    int k = 1;
                    while (k < t.Length && t[k].StartsWith("-")) { k++; while (k < t.Length && float.TryParse(t[k], NumberStyles.Float, Inv, out _)) k++; if (k < t.Length && (t[k] == "on" || t[k] == "off")) k++; }
                    if (k < t.Length) TryTexture(cur, dir, string.Join(" ", t.Skip(k)));
                }
            }
        }

        static int C255(float f) => Math.Max(0, Math.Min(255, (int)Math.Round(f * 255)));

        // ------------------------------------------------------------ 3D Studio (.3ds): chunks {u16 id, u32 length with the header}

        static ImportedModel Load3ds(string path)
        {
            var d = File.ReadAllBytes(path);
            if (d.Length < 6 || BitConverter.ToUInt16(d, 0) != 0x4D4D) throw new Exception("not a 3D Studio file");
            string dir = Path.GetDirectoryName(path);
            var b = new Builder();
            var matIndex = new Dictionary<string, int>();
            var meshes = new List<(List<(float, float, float)> P, List<(float, float)> T, List<int[]> F, List<(string Mat, List<int> Faces)> M)>();
            string Cstr(ref int o, int end) { int s = o; while (o < end && d[o] != 0) o++; var r = Encoding.ASCII.GetString(d, s, o - s); o++; return r; }
            Color ColourIn(int o, int end)
            {
                while (o + 6 <= end)
                {
                    int id = BitConverter.ToUInt16(d, o), len = BitConverter.ToInt32(d, o + 2);
                    if (len < 6) break;
                    if (id == 0x0011 || id == 0x0012) return Color.FromArgb(d[o + 6], d[o + 7], d[o + 8]);
                    if (id == 0x0010 || id == 0x0013) return Color.FromArgb(C255(BitConverter.ToSingle(d, o + 6)), C255(BitConverter.ToSingle(d, o + 10)), C255(BitConverter.ToSingle(d, o + 14)));
                    o += len;
                }
                return Color.White;
            }
            float PercentIn(int o, int end)
            {
                if (o + 8 > end) return 0;
                int id = BitConverter.ToUInt16(d, o);
                return id == 0x0030 ? BitConverter.ToUInt16(d, o + 6) / 100f : id == 0x0031 ? BitConverter.ToSingle(d, o + 6) / 100f : 0;
            }
            void Walk(int o, int end, int parent)
            {
                while (o + 6 <= end)
                {
                    int id = BitConverter.ToUInt16(d, o), len = BitConverter.ToInt32(d, o + 2);
                    if (len < 6 || o + len > end) break;
                    int body = o + 6, stop = o + len;
                    switch (id)
                    {
                        case 0x3D3D: Walk(body, stop, id); break;                                   // the editor's scene
                        case 0x4000: { int q = body; Cstr(ref q, stop); Walk(q, stop, id); break; } // a named object
                        case 0x4100: meshes.Add((new List<(float, float, float)>(), new List<(float, float)>(), new List<int[]>(), new List<(string, List<int>)>())); Walk(body, stop, id); break;
                        case 0x4110:
                            { var me = meshes[meshes.Count - 1]; int n = BitConverter.ToUInt16(d, body); for (int i = 0; i < n && body + 2 + 12 * i + 12 <= stop; i++) me.P.Add((BitConverter.ToSingle(d, body + 2 + 12 * i), BitConverter.ToSingle(d, body + 6 + 12 * i), BitConverter.ToSingle(d, body + 10 + 12 * i))); }
                            break;
                        case 0x4140:
                            { var me = meshes[meshes.Count - 1]; int n = BitConverter.ToUInt16(d, body); for (int i = 0; i < n && body + 2 + 8 * i + 8 <= stop; i++) me.T.Add((BitConverter.ToSingle(d, body + 2 + 8 * i), BitConverter.ToSingle(d, body + 6 + 8 * i))); }
                            break;
                        case 0x4120:
                            {
                                var me = meshes[meshes.Count - 1]; int n = BitConverter.ToUInt16(d, body);
                                for (int i = 0; i < n && body + 2 + 8 * i + 8 <= stop; i++) me.F.Add(new int[] { BitConverter.ToUInt16(d, body + 2 + 8 * i), BitConverter.ToUInt16(d, body + 4 + 8 * i), BitConverter.ToUInt16(d, body + 6 + 8 * i) });
                                Walk(body + 2 + 8 * n, stop, id);
                            }
                            break;
                        case 0x4130:
                            {
                                var me = meshes[meshes.Count - 1]; int q = body; string mn = Cstr(ref q, stop); int n = BitConverter.ToUInt16(d, q);
                                var list = new List<int>(); for (int i = 0; i < n && q + 2 + 2 * i + 2 <= stop; i++) list.Add(BitConverter.ToUInt16(d, q + 2 + 2 * i));
                                me.M.Add((mn, list));
                            }
                            break;
                        case 0xAFFF: b.M.Materials.Add(new MMat()); Walk(body, stop, id); break;
                        case 0xA000: { int q = body; var mm = b.M.Materials[b.M.Materials.Count - 1]; mm.Name = Cstr(ref q, stop); matIndex[mm.Name] = b.M.Materials.Count - 1; } break;
                        case 0xA020: b.M.Materials[b.M.Materials.Count - 1].Colour = ColourIn(body, stop); break;
                        case 0xA050: b.M.Materials[b.M.Materials.Count - 1].Alpha = 1 - PercentIn(body, stop); break;
                        case 0xA200: Walk(body, stop, id); break;
                        case 0xA300: if (parent == 0xA200) { int q = body; TryTexture(b.M.Materials[b.M.Materials.Count - 1], dir, Cstr(ref q, stop)); } break;
                    }
                    o += len;
                }
            }
            Walk(6, Math.Min(d.Length, BitConverter.ToInt32(d, 2)), 0x4D4D);
            if (b.M.Materials.Count == 0) b.M.Materials.Add(new MMat { Name = "default" });
            foreach (var me in meshes)
            {
                var faceMat = new int[me.F.Count];
                foreach (var (mn, faces) in me.M) { int mi = matIndex.TryGetValue(mn, out var x) ? x : 0; foreach (var f in faces) if (f < faceMat.Length) faceMat[f] = mi; }
                for (int i = 0; i < me.F.Count; i++)
                {
                    var c = new List<int>();
                    foreach (int vi in me.F[i])
                    {
                        if (vi >= me.P.Count) { c.Clear(); break; }
                        var (x, y, z) = me.P[vi];
                        var (u, v) = vi < me.T.Count ? me.T[vi] : (0f, 0f);
                        c.Add(b.Corner(x, z, -y, u, 1 - v));       // 3D Studio is Z up
                    }
                    if (c.Count == 3) b.Polygon(c, faceMat[i]);
                }
            }
            return b.M;
        }

        // ------------------------------------------------------------ FBX: a tree of nodes {name, properties, children}, binary or text

        sealed class FbxNode
        {
            public string Name;
            public List<object> Props = new List<object>();
            public List<FbxNode> Kids = new List<FbxNode>();
            public FbxNode this[string n] => Kids.FirstOrDefault(k => k.Name == n);
            public IEnumerable<FbxNode> All(string n) => Kids.Where(k => k.Name == n);
            public object P(int i) => i < Props.Count ? Props[i] : null;
        }

        static ImportedModel LoadFbx(string path)
        {
            var d = File.ReadAllBytes(path);
            var root = d.Length > 27 && Encoding.ASCII.GetString(d, 0, 18) == "Kaydara FBX Binary" ? FbxBinary(d) : FbxText(Encoding.UTF8.GetString(d));
            return FbxScene(root, Path.GetDirectoryName(path));
        }

        static FbxNode FbxBinary(byte[] d)
        {
            int version = BitConverter.ToInt32(d, 23);
            bool wide = version >= 7500;
            var root = new FbxNode { Name = "" };
            long o = 27;
            while (o < d.Length)
            {
                var n = FbxRecord(d, ref o, wide);
                if (n == null) break;
                root.Kids.Add(n);
            }
            return root;
        }

        static FbxNode FbxRecord(byte[] d, ref long o, bool wide)
        {
            int hl = wide ? 25 : 13;
            if (o + hl > d.Length) return null;
            long end = wide ? (long)BitConverter.ToUInt64(d, (int)o) : BitConverter.ToUInt32(d, (int)o);
            long nProps = wide ? (long)BitConverter.ToUInt64(d, (int)o + 8) : BitConverter.ToUInt32(d, (int)o + 4);
            int nameLen = d[o + (wide ? 24 : 12)];
            if (end == 0) { o += hl; return null; }
            var n = new FbxNode { Name = Encoding.ASCII.GetString(d, (int)o + hl, nameLen) };
            long p = o + hl + nameLen;
            for (long i = 0; i < nProps; i++) n.Props.Add(FbxProp(d, ref p));
            while (p < end)
            {
                var k = FbxRecord(d, ref p, wide);
                if (k == null) break;
                n.Kids.Add(k);
            }
            o = end;
            return n;
        }

        static object FbxProp(byte[] d, ref long p)
        {
            int at = (int)p;
            char t = (char)d[at];
            switch (t)
            {
                case 'Y': p += 3; return (double)BitConverter.ToInt16(d, at + 1);
                case 'C': p += 2; return (double)d[at + 1];
                case 'I': p += 5; return (double)BitConverter.ToInt32(d, at + 1);
                case 'F': p += 5; return (double)BitConverter.ToSingle(d, at + 1);
                case 'D': p += 9; return BitConverter.ToDouble(d, at + 1);
                case 'L': p += 9; return BitConverter.ToInt64(d, at + 1);
                case 'S': case 'R':
                    {
                        int len = BitConverter.ToInt32(d, at + 1);
                        p += 5 + len;
                        if (t == 'R') { var raw = new byte[len]; Array.Copy(d, at + 5, raw, 0, len); return raw; }
                        return Encoding.UTF8.GetString(d, at + 5, len);
                    }
                case 'f': case 'd': case 'l': case 'i': case 'b':
                    {
                        int count = BitConverter.ToInt32(d, at + 1), enc = BitConverter.ToInt32(d, at + 5), clen = BitConverter.ToInt32(d, at + 9);
                        p += 13 + clen;
                        int size = t == 'd' || t == 'l' ? 8 : t == 'b' ? 1 : 4;
                        byte[] raw;
                        if (enc == 1)
                        {
                            raw = new byte[count * size];
                            using (var z = new DeflateStream(new MemoryStream(d, at + 13 + 2, clen - 2), CompressionMode.Decompress))      // zlib: 2 bytes of header first
                            { int got = 0; while (got < raw.Length) { int r = z.Read(raw, got, raw.Length - got); if (r <= 0) break; got += r; } }
                        }
                        else { raw = new byte[count * size]; Array.Copy(d, at + 13, raw, 0, Math.Min(raw.Length, d.Length - at - 13)); }
                        var v = new double[count];
                        for (int i = 0; i < count; i++)
                            v[i] = t == 'f' ? BitConverter.ToSingle(raw, 4 * i) : t == 'd' ? BitConverter.ToDouble(raw, 8 * i) : t == 'l' ? BitConverter.ToInt64(raw, 8 * i) : t == 'i' ? BitConverter.ToInt32(raw, 4 * i) : raw[i];
                        return v;
                    }
                default: throw new Exception("FBX: a property of unknown type '" + t + "'");
            }
        }

        /// <summary>The text form: Name: prop, prop, ... { children }; ; starts a comment; arrays as *N { a: 1,2,3 }.</summary>
        static FbxNode FbxText(string s)
        {
            int i = 0;
            var root = new FbxNode { Name = "" };
            var stack = new Stack<FbxNode>();
            stack.Push(root);
            FbxNode last = null;
            void Skip()
            {
                while (i < s.Length)
                {
                    if (char.IsWhiteSpace(s[i])) { i++; continue; }
                    if (s[i] == ';') { while (i < s.Length && s[i] != '\n') i++; continue; }
                    break;
                }
            }
            while (true)
            {
                Skip();
                if (i >= s.Length) break;
                char c = s[i];
                if (c == '}') { i++; if (stack.Count > 1) stack.Pop(); last = null; continue; }
                if (c == '{') { i++; if (last != null) stack.Push(last); else stack.Push(new FbxNode()); last = null; continue; }
                // a name followed by ':'
                int st = i;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_' || s[i] == '|')) i++;
                if (i == st || i >= s.Length || s[i] != ':') { i = st + 1; continue; }
                var node = new FbxNode { Name = s.Substring(st, i - st) };
                i++;
                // properties up to the end of the line (a value list may run over lines after a comma)
                while (true)
                {
                    while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r')) i++;
                    if (i >= s.Length || s[i] == '\n' || s[i] == '{' || s[i] == '}' || s[i] == ';') break;
                    if (s[i] == '"')
                    {
                        int e = s.IndexOf('"', i + 1); if (e < 0) e = s.Length;
                        node.Props.Add(s.Substring(i + 1, e - i - 1)); i = e + 1;
                    }
                    else if (s[i] == '*') { i++; while (i < s.Length && char.IsDigit(s[i])) i++; }    // an array's length: the values come in 'a:'
                    else
                    {
                        int e = i; while (e < s.Length && s[e] != ',' && s[e] != '\n' && s[e] != '{' && s[e] != '}' && s[e] != '\r') e++;
                        string tok = s.Substring(i, e - i).Trim();
                        if (double.TryParse(tok, NumberStyles.Float, Inv, out var dv)) node.Props.Add(dv); else if (tok.Length > 0) node.Props.Add(tok);
                        i = e;
                    }
                    while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r')) i++;
                    if (i < s.Length && s[i] == ',') { i++; Skip(); continue; }
                    break;
                }
                stack.Peek().Kids.Add(node);
                last = node;
            }
            // an array node keeps its values in a child 'a': move them up
            void Up(FbxNode n) { foreach (var k in n.Kids) Up(k); var a = n["a"]; if (a != null && n.Props.Count == 0) { n.Props.Add(a.Props.Select(x => x is double v ? v : 0).ToArray()); n.Kids.Remove(a); } }
            Up(root);
            return root;
        }

        static double[] Nums(FbxNode n)
        {
            if (n == null) return new double[0];
            if (n.Props.Count == 1 && n.Props[0] is double[] arr) return arr;
            return n.Props.Where(x => x is double).Select(x => (double)x).ToArray();
        }

        static string Str(FbxNode n, int i = 0) => n?.P(i) as string ?? "";

        /// <summary>An object's id: a number (7.x) or its name (6.x connects objects by name).</summary>
        static object IdOf(FbxNode n) { var p = n.P(0); return p is double dd ? (object)(long)dd : p is long l ? (object)l : p as string ?? ""; }

        static Dictionary<string, double[]> P70(FbxNode n)
        {
            var r = new Dictionary<string, double[]>();
            var props = n["Properties70"] ?? n["Properties60"];
            if (props == null) return r;
            foreach (var p in props.Kids.Where(k => k.Name == "P" || k.Name == "Property"))
            {
                string name = Str(p);
                r[name] = p.Props.Skip(1).Where(x => x is double).Select(x => (double)x).ToArray();
            }
            return r;
        }

        static string P70Str(FbxNode n, string name)
        {
            var props = n["Properties70"] ?? n["Properties60"];
            var p = props?.Kids.FirstOrDefault(k => (k.Name == "P" || k.Name == "Property") && Str(k) == name);
            return p?.Props.Skip(1).OfType<string>().LastOrDefault();
        }

        static ImportedModel FbxScene(FbxNode root, string dir)
        {
            var b = new Builder();
            var objects = root["Objects"] ?? new FbxNode();
            var byId = new Dictionary<object, FbxNode>();
            foreach (var o in objects.Kids) { var id = IdOf(o); if (!byId.ContainsKey(id)) byId[id] = o; }
            var parentsOf = new Dictionary<object, List<(object Parent, string Prop)>>();
            var childrenOf = new Dictionary<object, List<(object Child, string Prop)>>();
            foreach (var c in (root["Connections"] ?? new FbxNode()).Kids.Where(k => k.Name == "C" || k.Name == "Connect"))
            {
                object Id(object x) => x is double dd ? (object)(long)dd : x is long l ? (object)l : x as string ?? "";
                var child = Id(c.P(1)); var parent = Id(c.P(2)); string prop = c.P(3) as string;
                if (!parentsOf.TryGetValue(child, out var pl)) parentsOf[child] = pl = new List<(object, string)>();
                pl.Add((parent, prop));
                if (!childrenOf.TryGetValue(parent, out var cl)) childrenOf[parent] = cl = new List<(object, string)>();
                cl.Add((child, prop));
            }
            List<FbxNode> Kids(object id, string kind) => childrenOf.TryGetValue(id, out var l) ? l.Select(x => byId.TryGetValue(x.Child, out var n) ? n : null).Where(n => n != null && n.Name == kind).ToList() : new List<FbxNode>();
            FbxNode Parent(object id, string kind) => parentsOf.TryGetValue(id, out var l) ? l.Select(x => byId.TryGetValue(x.Parent, out var n) ? n : null).FirstOrDefault(n => n != null && n.Name == kind) : null;

            // up axis and units (GlobalSettings)
            var gs = root["GlobalSettings"] != null ? P70(root["GlobalSettings"]) : new Dictionary<string, double[]>();
            int up = gs.TryGetValue("UpAxis", out var ua) && ua.Length > 0 ? (int)ua[ua.Length - 1] : 1;
            int upSign = gs.TryGetValue("UpAxisSign", out var us) && us.Length > 0 && us[us.Length - 1] < 0 ? -1 : 1;

            var matCache = new Dictionary<FbxNode, int>();
            int MatOf(FbxNode mat)
            {
                if (mat == null) { if (b.M.Materials.Count == 0) b.M.Materials.Add(new MMat { Name = "default" }); return 0; }
                if (matCache.TryGetValue(mat, out int i)) return i;
                var mm = new MMat { Name = Str(mat, 1).Split('\0')[0].Replace("Material::", "") };
                var p = P70(mat);
                if ((p.TryGetValue("DiffuseColor", out var dc) || p.TryGetValue("Diffuse", out dc)) && dc.Length >= 3) mm.Colour = Color.FromArgb(C255((float)dc[dc.Length - 3]), C255((float)dc[dc.Length - 2]), C255((float)dc[dc.Length - 1]));
                if (p.TryGetValue("Opacity", out var op) && op.Length > 0) mm.Alpha = (float)op[op.Length - 1];
                else if (p.TryGetValue("TransparencyFactor", out var tf) && tf.Length > 0 && tf[tf.Length - 1] > 0 && tf[tf.Length - 1] < 1) mm.Alpha = 1 - (float)tf[tf.Length - 1];
                var tex = childrenOf.TryGetValue(IdOf(mat), out var tl)
                    ? tl.Where(x => byId.TryGetValue(x.Child, out var n) && n.Name == "Texture").OrderBy(x => x.Prop != null && x.Prop.StartsWith("Diffuse") ? 0 : 1).Select(x => byId[x.Child]).FirstOrDefault() : null;
                if (tex != null)
                {
                    string file = Str(tex["RelativeFilename"]); if (file.Length == 0) file = Str(tex["FileName"]); if (file.Length == 0) file = Str(tex["Filename"]);
                    if (file.Length == 0) file = P70Str(tex, "Path") ?? "";
                    var video = Kids(IdOf(tex), "Video").FirstOrDefault();
                    byte[] content = video?["Content"]?.P(0) as byte[];
                    if (file.Length == 0 && video != null) { file = Str(video["RelativeFilename"]); if (file.Length == 0) file = Str(video["Filename"]); }
                    TryTexture(mm, dir, file, content);
                }
                b.M.Materials.Add(mm);
                return matCache[mat] = b.M.Materials.Count - 1;
            }

            var geoms = objects.Kids.Where(k => k.Name == "Geometry" && k["Vertices"] != null).ToList();
            var oldStyle = objects.Kids.Where(k => k.Name == "Model" && k["Vertices"] != null).ToList();       // 6.x: the mesh inside its model
            foreach (var g in geoms.Concat(oldStyle))
            {
                var model = g.Name == "Model" ? g : Parent(IdOf(g), "Model");
                var mats = model != null ? Kids(IdOf(model), "Material") : new List<FbxNode>();
                var xf = model != null ? WorldOf(model, Parent, oldStyle.Contains(g)) : Mat4.Identity;
                var v = Nums(g["Vertices"]);
                var pvi = Nums(g["PolygonVertexIndex"]);
                var uvL = g["LayerElementUV"];
                double[] uvs = Nums(uvL?["UV"]), uvIdx = Nums(uvL?["UVIndex"]);
                if (uvIdx.Length == 0) uvIdx = Nums(uvL?["UVIndices"]);
                string uvMap = Str(uvL?["MappingInformationType"]), uvRef = Str(uvL?["ReferenceInformationType"]);
                var mL = g["LayerElementMaterial"];
                double[] mIdx = Nums(mL?["Materials"]);
                string mMap = Str(mL?["MappingInformationType"]);
                var corners = new List<int>();
                int poly = 0, pvStart = 0;
                for (int k = 0; k < pvi.Length; k++)
                {
                    int raw = (int)pvi[k];
                    bool endPoly = raw < 0;
                    int cp = endPoly ? ~raw : raw;
                    if (3 * cp + 2 >= v.Length) { corners.Clear(); continue; }
                    var pt = xf.Apply(v[3 * cp], v[3 * cp + 1], v[3 * cp + 2]);
                    float u = 0, vv = 0;
                    if (uvs.Length > 0)
                    {
                        int ui = uvMap.StartsWith("ByPolygonVertex") ? k : uvMap.StartsWith("ByPolygon") ? poly : cp;
                        if (uvRef.StartsWith("IndexToDirect") || uvRef == "Index") ui = ui < uvIdx.Length ? (int)uvIdx[ui] : -1;
                        if (ui >= 0 && 2 * ui + 1 < uvs.Length) { u = (float)uvs[2 * ui]; vv = (float)uvs[2 * ui + 1]; }
                    }
                    // the game's Y up: FBX files saved Z up (UpAxis 2) turn like a .3ds
                    float x = (float)pt.X, y = (float)pt.Y, z = (float)pt.Z;
                    if (up == 2) { float t = y; y = z * upSign; z = -t * upSign; }
                    corners.Add(b.Corner(x, y, z, u, 1 - vv));
                    if (endPoly)
                    {
                        int mi = 0;
                        if (mIdx.Length > 0) mi = (int)(mMap == "AllSame" ? mIdx[0] : poly < mIdx.Length ? mIdx[poly] : 0);
                        int mat = MatOf(mi >= 0 && mi < mats.Count ? mats[mi] : mats.FirstOrDefault());
                        if (xf.Flips) corners.Reverse();
                        b.Polygon(corners, mat);
                        corners = new List<int>();
                        poly++; pvStart = k + 1;
                    }
                }
            }
            if (geoms.Count + oldStyle.Count == 0) throw new Exception("the FBX file has no mesh");
            return b.M;
        }

        /// <summary>A 4x4 transform (row vectors: p' = p * M) for FBX models.</summary>
        struct Mat4
        {
            public double[] M;
            public static Mat4 Identity => new Mat4 { M = new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 } };
            public static Mat4 operator *(Mat4 a, Mat4 b)
            {
                var r = new double[16];
                for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) { double s = 0; for (int k = 0; k < 4; k++) s += a.M[i * 4 + k] * b.M[k * 4 + j]; r[i * 4 + j] = s; }
                return new Mat4 { M = r };
            }
            public (double X, double Y, double Z) Apply(double x, double y, double z) =>
                (x * M[0] + y * M[4] + z * M[8] + M[12], x * M[1] + y * M[5] + z * M[9] + M[13], x * M[2] + y * M[6] + z * M[10] + M[14]);
            public bool Flips => M[0] * (M[5] * M[10] - M[6] * M[9]) - M[1] * (M[4] * M[10] - M[6] * M[8]) + M[2] * (M[4] * M[9] - M[5] * M[8]) < 0;
            public static Mat4 T(double x, double y, double z) { var m = Identity; m.M[12] = x; m.M[13] = y; m.M[14] = z; return m; }
            public static Mat4 S(double x, double y, double z) { var m = Identity; m.M[0] = x; m.M[5] = y; m.M[10] = z; return m; }
            /// <summary>FBX's default Euler order XYZ: x first, then y, then z.</summary>
            public static Mat4 R(double xd, double yd, double zd)
            {
                double a = xd * Math.PI / 180, b = yd * Math.PI / 180, c = zd * Math.PI / 180;
                var rx = Identity; rx.M[5] = Math.Cos(a); rx.M[6] = Math.Sin(a); rx.M[9] = -Math.Sin(a); rx.M[10] = Math.Cos(a);
                var ry = Identity; ry.M[0] = Math.Cos(b); ry.M[2] = -Math.Sin(b); ry.M[8] = Math.Sin(b); ry.M[10] = Math.Cos(b);
                var rz = Identity; rz.M[0] = Math.Cos(c); rz.M[1] = Math.Sin(c); rz.M[4] = -Math.Sin(c); rz.M[5] = Math.Cos(c);
                return rx * ry * rz;
            }
        }

        /// <summary>A model's place in the scene: geometric offset, scale, rotation, pre-rotation, translation, then its parents'.</summary>
        static Mat4 WorldOf(FbxNode model, Func<object, string, FbxNode> parent, bool sixStyle)
        {
            var m = Mat4.Identity;
            int guard = 0;
            for (var n = model; n != null && guard++ < 64; n = sixStyle ? null : parent(IdOf(n), "Model"))
            {
                var p = P70(n);
                double[] V(string k, double d0) { if (p.TryGetValue(k, out var a) && a.Length >= 3) return a.Skip(a.Length - 3).ToArray(); return new[] { d0, d0, d0 }; }
                var t = V("Lcl Translation", 0); var r = V("Lcl Rotation", 0); var s = V("Lcl Scaling", 1); var pre = V("PreRotation", 0);
                var local = Mat4.S(s[0], s[1], s[2]) * Mat4.R(r[0], r[1], r[2]) * Mat4.R(pre[0], pre[1], pre[2]) * Mat4.T(t[0], t[1], t[2]);
                if (n == model) { var gt = V("GeometricTranslation", 0); var gr = V("GeometricRotation", 0); var gsc = V("GeometricScaling", 1); local = Mat4.S(gsc[0], gsc[1], gsc[2]) * Mat4.R(gr[0], gr[1], gr[2]) * Mat4.T(gt[0], gt[1], gt[2]) * local; }
                m = m * local;
            }
            return m;
        }
    }
}
