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
        public string TextureProblem;   // why a picture that is there couldn't be used (added 2026-12-24)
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
        /// <summary>Metres for one unit of the file, when the file says so (FBX: UnitScaleFactor, centimetres a unit); 0: it doesn't. Added 2026-12-24.</summary>
        public double UnitMetres;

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
        public const string Filter = "3D models (*.obj;*.3ds;*.fbx)|*.obj;*.3ds;*.fbx|Wavefront OBJ (*.obj)|*.obj|3D Studio (*.3ds)|*.3ds|FBX (*.fbx)|*.fbx|All files (*.*)|*.*";
        /// <summary>Whether a file is of a kind Load reads. Added 2026-12-24.</summary>
        public static bool Reads(string path) { string e = ExtOf(path ?? "").ToLowerInvariant(); return e == ".obj" || e == ".3ds" || e == ".fbx"; }
        static readonly string[] PictureKinds = { ".png", ".jpg", ".jpeg", ".tga", ".dds", ".bmp", ".gif" };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static ImportedModel Load(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            ImportedModel m = ext == ".obj" ? LoadObj(path) : ext == ".3ds" ? Load3ds(path) : ext == ".fbx" ? LoadFbx(path) : throw new Exception(OtherKind(ext));
            if (m.Verts.Any(v => !Finite(v.X) || !Finite(v.Y) || !Finite(v.Z)))      // a broken corner would put the whole model nowhere (added 2026-12-24)
            {
                m.Tris = m.Tris.Where(t => new[] { t.A, t.B, t.C }.All(i => i < 0 || i >= m.Verts.Count || Finite(m.Verts[i].X) && Finite(m.Verts[i].Y) && Finite(m.Verts[i].Z))).ToList();
                m.Notes.Add("some corners have no real position in the file: their triangles were left out");
            }
            DropUnused(m);
            foreach (var mat in m.Materials) if (!(mat.Alpha > 0.02f)) mat.Alpha = 1;      // some programs write 0 for "not set": the model would be invisible (added 2026-12-24)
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
                m.Notes.Add(mat.TextureProblem != null ? mat.TextureProblem + " (material " + mat.Name + ")"
                    : "picture not found: " + mat.TextureWanted + " (material " + mat.Name + "): put it beside the model file and import again, or go on with the material's colour");
            return m;
        }

        static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        /// <summary>What to do with a file of another kind, in plain words (added 2026-12-24).</summary>
        static string OtherKind(string ext)
        {
            string how = ext == ".blend" ? "it is a Blender project. In Blender: File > Export > FBX (.fbx)"
                : ext == ".max" ? "it is a 3ds Max project. In 3ds Max: File > Export > FBX"
                : ext == ".ma" || ext == ".mb" ? "it is a Maya project. In Maya: File > Export All > FBX"
                : ext == ".c4d" ? "it is a Cinema 4D project. In Cinema 4D: File > Export > FBX"
                : ext == ".glb" || ext == ".gltf" || ext == ".dae" || ext == ".stl" || ext == ".ply" ? "the editor doesn't read " + ext + " files. Open it in a 3D program such as Blender (File > Import) and export it as .fbx"
                : "it isn't a .fbx, .obj or .3ds file. Export the model as one of those";
            return how + ", then import that file.";
        }

        /// <summary>Vertices no triangle uses are dropped: they would count in the model's size and centre (added 2026-12-24).</summary>
        static void DropUnused(ImportedModel m)
        {
            var map = new int[m.Verts.Count];
            foreach (var t in m.Tris) foreach (int i in new[] { t.A, t.B, t.C }) if (i >= 0 && i < map.Length) map[i] = 1;
            if (map.All(x => x == 1)) return;
            var keep = new List<MVert>();
            for (int i = 0; i < map.Length; i++) if (map[i] == 1) { map[i] = keep.Count; keep.Add(m.Verts[i]); } else map[i] = -1;
            int At(int i) => i >= 0 && i < map.Length ? map[i] : -1;
            m.Tris = m.Tris.Select(t => new MTri { A = At(t.A), B = At(t.B), C = At(t.C), Mat = t.Mat }).ToList();
            m.Verts = keep;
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

        static void TryTexture(MMat mat, string dir, string wanted, byte[] embedded = null) => TryTexture(mat, dir, new[] { wanted }, embedded);

        /// <summary>The material's picture: each name the file gives in turn (its relative one, its full path), then the copy inside the file. Several names since 2026-12-24.</summary>
        static void TryTexture(MMat mat, string dir, IList<string> names, byte[] embedded)
        {
            names = names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
            mat.TextureWanted = names.FirstOrDefault() ?? (embedded != null ? "(in the file)" : null);
            foreach (var p in names.Select(n => FindTexture(dir, n)).Where(p => p != null).Distinct())
                try { mat.Texture = LoadTexture(p); mat.TexturePath = p; return; }
                catch (Exception) { mat.TextureProblem = "the picture " + Path.GetFileName(p) + " is of a kind the editor doesn't read: save it as .png under the same name and import again"; }
            if (embedded == null || embedded.Length <= 16) return;
            try { mat.Texture = LoadTexture(embedded, names.Select(ExtOf).FirstOrDefault() ?? ""); }
            catch (Exception) { mat.TextureProblem = "the picture inside the file (" + mat.TextureWanted + ") is of a kind the editor doesn't read: export the model again with .png pictures"; }
        }

        static string ExtOf(string name) { try { return Path.GetExtension(name); } catch (ArgumentException) { return ""; } }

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
            if (d.Length == 0) throw new Exception("the file is empty. Copy or export it again.");
            bool binary = d.Length > 27 && Encoding.ASCII.GetString(d, 0, 18) == "Kaydara FBX Binary";
            FbxNode root;
            if (binary)
            {
                try { root = FbxBinary(d); }
                catch (Exception x) when (x is IndexOutOfRangeException || x is ArgumentException || x is OverflowException || x is InvalidDataException || x is OutOfMemoryException)
                { throw new Exception("the FBX file is damaged or cut short. Copy or export it again."); }
            }
            else
            {
                string text;
                try { text = new UTF8Encoding(false, true).GetString(d); } catch (DecoderFallbackException) { text = Encoding.Default.GetString(d); }
                root = FbxText(text);
                if (root["Objects"] == null && root["FBXHeaderExtension"] == null) throw new Exception("it is named .fbx, but what is inside is not an FBX file. Export it again as FBX.");
            }
            return FbxScene(root, path);
        }

        /// <summary>
        /// A big-endian FBX (byte 22 of its header is 1: saved by the FBX tools of older Macs) turned little-endian in place, record by record. Added 2026-12-24.
        /// </summary>
        static void FbxToLittle(byte[] d)
        {
            void Swap(long at, int size, long count = 1) { if (at < 0 || at + size * count > d.Length) throw new InvalidDataException(); if (size > 1) for (long i = 0; i < count; i++) Array.Reverse(d, (int)(at + i * size), size); }
            Swap(23, 4);
            bool wide = BitConverter.ToInt32(d, 23) >= 7500;
            int n = wide ? 8 : 4, hl = 3 * n + 1;
            void Records(long o, long stop)
            {
                while (o + hl <= stop)
                {
                    Swap(o, n, 3);
                    long end = wide ? BitConverter.ToInt64(d, (int)o) : BitConverter.ToUInt32(d, (int)o), props = wide ? BitConverter.ToInt64(d, (int)o + n) : BitConverter.ToUInt32(d, (int)o + n), bytes = wide ? BitConverter.ToInt64(d, (int)o + 2 * n) : BitConverter.ToUInt32(d, (int)o + 2 * n);
                    if (end == 0) return;
                    if (end < o + hl || end > d.Length) throw new InvalidDataException();
                    long p = o + hl + d[o + hl - 1], after = p + bytes;
                    for (long i = 0; i < props && p < after; i++)
                    {
                        char t = (char)d[p];
                        int size = t == 'Y' ? 2 : t == 'I' || t == 'F' ? 4 : t == 'D' || t == 'L' ? 8 : t == 'C' || t == 'B' ? 1 : 0;
                        if (size > 0) { Swap(p + 1, size); p += 1 + size; }
                        else if (t == 'S' || t == 'R') { Swap(p + 1, 4); p += 5 + BitConverter.ToUInt32(d, (int)p + 1); }
                        else if ("fdlibc".IndexOf(t) >= 0)
                        {
                            Swap(p + 1, 4, 3);
                            if (BitConverter.ToInt32(d, (int)p + 5) == 0) Swap(p + 13, t == 'd' || t == 'l' ? 8 : t == 'b' || t == 'c' ? 1 : 4, BitConverter.ToUInt32(d, (int)p + 1));
                            p += 13 + BitConverter.ToUInt32(d, (int)p + 9);
                        }
                        else break;
                    }
                    if (after < end) Records(after, end);
                    o = end;
                }
            }
            Records(27, d.Length);
        }

        static FbxNode FbxBinary(byte[] d)
        {
            if (d[22] == 1) FbxToLittle(d);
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
            if (root["Objects"] == null) throw new InvalidDataException();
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
            if (end < o + hl || end > d.Length) throw new InvalidDataException();
            long propBytes = wide ? (long)BitConverter.ToUInt64(d, (int)o + 16) : BitConverter.ToUInt32(d, (int)o + 8);
            var n = new FbxNode { Name = Encoding.ASCII.GetString(d, (int)o + hl, nameLen) };
            long p = o + hl + nameLen;
            long propEnd = p + propBytes;
            for (long i = 0; i < nProps && p < propEnd; i++)
            {
                var v = FbxProp(d, ref p, out bool known);
                if (!known) break;            // a kind this doesn't know: the rest of this record's values are passed over, not the whole file (2026-12-24)
                n.Props.Add(v);
            }
            p = propEnd;
            while (p < end)
            {
                var k = FbxRecord(d, ref p, wide);
                if (k == null) break;
                n.Kids.Add(k);
            }
            o = end;
            return n;
        }

        static object FbxProp(byte[] d, ref long p, out bool known)
        {
            known = true;
            int at = (int)p;
            char t = (char)d[at];
            switch (t)
            {
                case 'Y': p += 3; return (double)BitConverter.ToInt16(d, at + 1);
                case 'C': case 'B': p += 2; return (double)d[at + 1];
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
                case 'f': case 'd': case 'l': case 'i': case 'b': case 'c':
                    {
                        int count = BitConverter.ToInt32(d, at + 1), enc = BitConverter.ToInt32(d, at + 5), clen = BitConverter.ToInt32(d, at + 9);
                        p += 13 + clen;
                        int size = t == 'd' || t == 'l' ? 8 : t == 'b' || t == 'c' ? 1 : 4;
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
                default: known = false; return null;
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
            if (s.Length > 0 && s[0] == '\uFEFF') i = 1;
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
                    if (i < s.Length && s[i] == ',') { i++; Skip(); continue; }       // an empty first value ("Content: ,")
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
                        if (tok.Length > 15 && long.TryParse(tok, NumberStyles.AllowLeadingSign, Inv, out var lv)) node.Props.Add(lv);       // an id longer than a double holds exactly
                        else if (double.TryParse(tok, NumberStyles.Float, Inv, out var dv)) node.Props.Add(dv); else if (tok.Length > 0) node.Props.Add(tok);
                        i = e;
                    }
                    // the comma may stand at the start of the next line: FBX 6.1 wraps its long lists that way (only the first line was read before 2026-12-24)
                    int ahead = i;
                    while (ahead < s.Length && char.IsWhiteSpace(s[ahead])) ahead++;
                    if (ahead < s.Length && s[ahead] == ',') { i = ahead + 1; Skip(); continue; }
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

        static ImportedModel FbxScene(FbxNode root, string path)
        {
            string dir = Path.GetDirectoryName(path);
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

            List<FbxNode> Parents(object id, string kind) => parentsOf.TryGetValue(id, out var l) ? l.Select(x => byId.TryGetValue(x.Parent, out var n) ? n : null).Where(n => n != null && n.Name == kind).Distinct().ToList() : new List<FbxNode>();

            // up axis and units (GlobalSettings)
            var gs = root["GlobalSettings"] != null ? P70(root["GlobalSettings"]) : new Dictionary<string, double[]>();
            int up = gs.TryGetValue("UpAxis", out var ua) && ua.Length > 0 ? (int)ua[ua.Length - 1] : 1;
            int upSign = gs.TryGetValue("UpAxisSign", out var us) && us.Length > 0 && us[us.Length - 1] < 0 ? -1 : 1;
            b.M.UnitMetres = gs.TryGetValue("UnitScaleFactor", out var usf) && usf.Length > 0 && usf[usf.Length - 1] > 0 ? usf[usf.Length - 1] / 100 : 0.01;       // centimetres a unit

            // a material's pictures, the one for its colour first: straight on it, or in a layered texture; bump, shine and the like are not its colour
            int Rank(string prop)
            {
                string q = (prop ?? "").ToLowerInvariant();
                if (q.StartsWith("diffuse")) return 0;
                if (q.Contains("normal") || q.Contains("bump") || q.Contains("spec") || q.Contains("rough") || q.Contains("metal") || q.Contains("gloss") || q.Contains("shini") || q.Contains("reflec") || q.Contains("transp")
                    || q.Contains("opacity") || q.Contains("displace") || q.Contains("height") || q.Contains("ambient") || q.Contains("occlusion") || q == "ao" || q.EndsWith("_ao") || q.Contains("factor")) return 9;
                return q.Contains("emi") ? 5 : q.Contains("color") || q.Contains("colour") || q.Contains("albedo") || q.Contains("diff") ? 1 : 3;
            }
            var videos = objects.Kids.Where(k => k.Name == "Video").ToList();
            byte[] ContentOf(FbxNode video)
            {
                var c = video?["Content"];
                if (c == null) return null;
                if (c.Props.OfType<byte[]>().FirstOrDefault(x => x.Length > 16) is byte[] raw) return raw;
                var text = string.Concat(c.Props.OfType<string>());        // the text form keeps it in base64
                if (text.Length < 24) return null;
                try { return Convert.FromBase64String(new string(text.Where(ch => !char.IsWhiteSpace(ch)).ToArray())); } catch (FormatException) { return null; }
            }
            string LastName(string f) => (f ?? "").Replace('/', '\\').Split('\\').Last().ToLowerInvariant();
            void Paint(MMat mm, FbxNode tex)
            {
                var names = new List<string> { Str(tex["RelativeFilename"]), Str(tex["FileName"]), Str(tex["Filename"]), P70Str(tex, "Path") ?? "" };
                var video = Kids(IdOf(tex), "Video").FirstOrDefault();
                if (video != null) names.AddRange(new[] { Str(video["RelativeFilename"]), Str(video["Filename"]), Str(video["FileName"]) });
                var content = ContentOf(video);
                foreach (var f in names.Where(x => x.Length > 0).Select(LastName).Distinct().ToList())
                {
                    if (content == null) content = videos.Where(v => LastName(Str(v["RelativeFilename"])) == f || LastName(Str(v["Filename"])) == f).Select(ContentOf).FirstOrDefault(c => c != null);
                    names.Add(Path.GetFileNameWithoutExtension(path) + ".fbm\\" + f);       // where the FBX tools unpack a file's own pictures
                }
                TryTexture(mm, dir, names, content);
            }

            IEnumerable<FbxNode> TexturesOf(object id) => (childrenOf.TryGetValue(id, out var tl) ? tl : new List<(object Child, string Prop)>())
                .Where(x => byId.TryGetValue(x.Child, out var n) && (n.Name == "Texture" || n.Name == "LayeredTexture") && Rank(x.Prop) < 9).OrderBy(x => Rank(x.Prop))
                .SelectMany(x => byId[x.Child].Name == "Texture" ? new List<FbxNode> { byId[x.Child] } : Kids(x.Child, "Texture"));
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
                foreach (var tex in TexturesOf(IdOf(mat)))
                {
                    Paint(mm, tex);
                    if (mm.Texture != null) break;
                }
                b.M.Materials.Add(mm);
                return matCache[mat] = b.M.Materials.Count - 1;
            }

            var geoms = objects.Kids.Where(k => k.Name == "Geometry" && k["Vertices"] != null).ToList();
            var oldStyle = objects.Kids.Where(k => k.Name == "Model" && k["Vertices"] != null).ToList();       // 6.x: the mesh inside its model
            // every object a mesh is in: copies share one mesh (only the first was read before 2026-12-24)
            var placed = geoms.SelectMany(g => { var ms = Parents(IdOf(g), "Model"); return ms.Count > 0 ? ms.Select(m => (Mesh: g, Model: m)) : new[] { (Mesh: g, Model: (FbxNode)null) }; }).Concat(oldStyle.Select(g => (Mesh: g, Model: g))).ToList();
            // what a game engine keeps beside a model and never shows: collision shapes, and every level of detail after the first
            string NameOf(FbxNode m) => m == null ? "" : (IdOf(m) is string ? Str(m) : Str(m, 1)).Split('\0')[0].Replace("Model::", "");
            bool Collision(FbxNode m) => new[] { "UCX_", "UBX_", "UCP_", "USP_" }.Any(x => NameOf(m).StartsWith(x, StringComparison.OrdinalIgnoreCase));
            bool LesserDetail(FbxNode m)
            {
                int guard = 0;
                for (var n = m; n != null && guard++ < 64; n = Parent(IdOf(n), "Model"))
                {
                    var up1 = Parent(IdOf(n), "Model");
                    if (up1 != null && (Str(up1, 2) == "LodGroup" || Kids(IdOf(up1), "NodeAttribute").Any(a => Str(a, 2) == "LodGroup")) && Kids(IdOf(up1), "Model").FirstOrDefault() != n) return true;
                }
                return false;
            }
            var shown = placed.Where(x => !Collision(x.Model) && !LesserDetail(x.Model)).ToList();
            if (shown.Count > 0 && shown.Count < placed.Count) { b.M.Notes.Add((placed.Count - shown.Count) + " collision or lower-detail mesh(es) in the file left out"); placed = shown; }
            foreach (var (g, model) in placed)
            {
                var mats = model != null ? Kids(IdOf(model), "Material") : new List<FbxNode>();
                var xf = model != null ? WorldOf(model, Parent) : Mat4.Identity;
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
                    if (cp < 0 || 3 * cp + 2 >= v.Length) { corners.Clear(); if (endPoly) { poly++; pvStart = k + 1; } continue; }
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
                    else if (up == 0) { float t = x; x = -y * upSign; y = t * upSign; }
                    corners.Add(b.Corner(x, y, z, u, 1 - vv));
                    if (endPoly)
                    {
                        int mi = 0;
                        if (mIdx.Length > 0) mi = (int)(mMap == "AllSame" ? mIdx[0] : poly < mIdx.Length ? mIdx[poly] : 0);
                        int mat = MatOf(mi >= 0 && mi < mats.Count ? mats[mi] : mats.FirstOrDefault());
                        if (g.Name == "Model" && b.M.Materials[mat].Texture == null && b.M.Materials[mat].TextureWanted == null)       // 6.x ties the pictures to the model, not to its material
                            foreach (var tex in TexturesOf(IdOf(model))) { Paint(b.M.Materials[mat], tex); if (b.M.Materials[mat].Texture != null) break; }
                        if (xf.Flips) corners.Reverse();
                        b.Polygon(corners, mat);
                        corners = new List<int>();
                        poly++; pvStart = k + 1;
                    }
                }
            }
            if (b.M.Tris.Count == 0)
            {
                bool curves = objects.Kids.Any(k => k.Name == "Geometry" && (Str(k, 2).StartsWith("Nurbs") || Str(k, 2).StartsWith("Patch"))), bones = objects.Kids.Any(k => k.Name == "Model" && (Str(k, 2) == "LimbNode" || Str(k, 1) == "Limb"));
                throw new Exception(curves ? "the FBX file holds curves or patches, not a mesh. In the program it was made in, convert them to a mesh (polygons) and export again."
                    : bones ? "the FBX file has only bones or an animation, no mesh. Export it again with the mesh (the model itself) included." : "the FBX file has no mesh in it. Export it again with the model selected, or without 'selected only'.");
            }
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
            /// <summary>FBX's Euler orders: 0 XYZ (the default: x first, then y, then z), 1 XZY, 2 YZX, 3 YXZ, 4 ZXY, 5 ZYX.</summary>
            public static Mat4 R(double xd, double yd, double zd, int order = 0)
            {
                double a = xd * Math.PI / 180, b = yd * Math.PI / 180, c = zd * Math.PI / 180;
                var rx = Identity; rx.M[5] = Math.Cos(a); rx.M[6] = Math.Sin(a); rx.M[9] = -Math.Sin(a); rx.M[10] = Math.Cos(a);
                var ry = Identity; ry.M[0] = Math.Cos(b); ry.M[2] = -Math.Sin(b); ry.M[8] = Math.Sin(b); ry.M[10] = Math.Cos(b);
                var rz = Identity; rz.M[0] = Math.Cos(c); rz.M[1] = Math.Sin(c); rz.M[4] = -Math.Sin(c); rz.M[5] = Math.Cos(c);
                return order == 1 ? rx * rz * ry : order == 2 ? ry * rz * rx : order == 3 ? ry * rx * rz : order == 4 ? rz * rx * ry : order == 5 ? rz * ry * rx : rx * ry * rz;
            }
            /// <summary>A turn undone (a rotation's transpose).</summary>
            public Mat4 Undo() { var t = Identity; for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) t.M[i * 4 + j] = M[j * 4 + i]; return t; }
        }

        /// <summary>
        /// A model's place in the scene: geometric offset, then FBX's whole chain (scale about its pivot, rotation in its order with pre and post rotation about
        /// its pivot, translation; 3ds Max and Maya use the pivots), then its parents'. Pivots, orders and 6.x parents added 2026-12-24.
        /// </summary>
        static Mat4 WorldOf(FbxNode model, Func<object, string, FbxNode> parent)
        {
            var m = Mat4.Identity;
            int guard = 0;
            for (var n = model; n != null && guard++ < 64; n = parent(IdOf(n), "Model"))
            {
                var p = P70(n);
                double[] V(string k, double d0) { if (p.TryGetValue(k, out var a) && a.Length >= 3) return a.Skip(a.Length - 3).ToArray(); return new[] { d0, d0, d0 }; }
                Mat4 Move(string k, double sign = 1) { var a = V(k, 0); return Mat4.T(a[0] * sign, a[1] * sign, a[2] * sign); }
                var r = V("Lcl Rotation", 0); var s = V("Lcl Scaling", 1); var pre = V("PreRotation", 0); var post = V("PostRotation", 0);
                int order = p.TryGetValue("RotationOrder", out var ro) && ro.Length > 0 ? (int)ro[ro.Length - 1] : 0;
                var local = Move("ScalingPivot", -1) * Mat4.S(s[0], s[1], s[2]) * Move("ScalingPivot") * Move("ScalingOffset")
                    * Move("RotationPivot", -1) * Mat4.R(post[0], post[1], post[2]).Undo() * Mat4.R(r[0], r[1], r[2], order) * Mat4.R(pre[0], pre[1], pre[2]) * Move("RotationPivot") * Move("RotationOffset")
                    * Move("Lcl Translation");
                if (n == model) { var gt = V("GeometricTranslation", 0); var gr = V("GeometricRotation", 0); var gsc = V("GeometricScaling", 1); local = Mat4.S(gsc[0], gsc[1], gsc[2]) * Mat4.R(gr[0], gr[1], gr[2]) * Mat4.T(gt[0], gt[1], gt[2]) * local; }
                m = m * local;
            }
            return m;
        }
    }
}
