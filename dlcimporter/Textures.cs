using System;
using System.Collections.Generic;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// PSP textures (GIM) to the 360's (GBIX + PVRT in a TMLB part), added 2026-11-14: "Textures: lets the model viewer and Map Viewer show PSP pictures".
    ///
    /// GIM ("MIG.00.1PSP"): blocks {u16 id, u16, u32 size, u32 next, u32 data offset}: 2 file, 3 picture (their children follow at the data offset),
    /// 4 image, 5 palette, FF info. An image or palette's data: +4 u16 format (0 RGBA5650, 1 RGBA5551, 2 RGBA4444, 3 RGBA8888, 4 index 4-bit,
    /// 5 index 8-bit, 6 index 16, 7 index 32), +6 u16 order (1: the PSP's tiles of 16 bytes x 8 rows), +8 width, +A height, +1C u32 pixels' start
    /// from the data. Colours are packed red first (red in the low bits). Only the first level is read. The PSP's in this game (2026-11-14 count):
    /// 13,387 index 4-bit, 4,756 index 8-bit, 4,347 RGBA5650, 50 RGBA8888; palettes 8888 (17,964), 5551 (123), 4444 (56); 940 not a power of two.
    ///
    /// The 360's (the beta's own 12,000+ textures, 2026-11-14): entry sub = GBIX (16 bytes) + PVRT {"PVRT", u32 data size + 0x28, u8 format, u8 type,
    /// u16 0, u16 width, u16 height}; formats 2 ARGB1555, 4 ARGB4444, 5 RGB565 (16-bit, little-endian), 6 ARGB8888 (bytes B, G, R, A); type 0x70 one
    /// level. In the body each texture is a 0x20-byte header {01 00 84 00, 0, 0, 2A, format, log2 width << 4 | levels, log2 height, 0, 1, 0,
    /// u32 data size} then its pixels in Z (Morton) order, a square of the shorter side after another (as viewer/Model.cs reads them).
    /// Sizes that are not a power of two are padded up to one with clear pixels (the picture keeps its place at the top left).
    /// </summary>
    static class Textures
    {
        public sealed class Picture { public int W, H, Kind; public int[] Argb; }      // Kind: the 360 format that keeps it best (2, 4, 5 or 6)

        static ushort U16(byte[] d, int o) => BitConverter.ToUInt16(d, o);
        static int I32(byte[] d, int o) => BitConverter.ToInt32(d, o);

        public static bool IsGim(byte[] d, int at) => at + 16 <= d.Length && Encoding.ASCII.GetString(d, at, 11) == "MIG.00.1PSP";

        /// <summary>The first picture of the GIM at d[at, at+len).</summary>
        public static Picture ReadGim(byte[] d, int at, int len)
        {
            int end = at + len, o = at + 0x10, img = -1, pal = -1;
            for (int guard = 0; o + 0x10 <= end && guard < 64; guard++)
            {
                int id = U16(d, o), size = I32(d, o + 4), data = I32(d, o + 12);
                if (size < 0x10 || (id != 2 && id != 3 && id != 4 && id != 5 && id != 0xFF)) break;
                if (id == 4 && img < 0) img = o + data;
                if (id == 5 && pal < 0) pal = o + data;
                if (id == 0xFF) break;
                o = id == 2 || id == 3 ? o + data : o + size;
            }
            if (img < 0) throw new Exception("no image block");
            int fmt = U16(d, img + 4), w = U16(d, img + 8), h = U16(d, img + 10);
            if (w == 0 || h == 0 || w > 4096 || h > 4096) throw new Exception("size " + w + "x" + h);
            var lin = Linear(d, img, end, fmt, w, h);
            int bpp = Bpp(fmt);
            int pitch = Align(w * bpp / 8 + (w * bpp % 8 != 0 ? 1 : 0), 16);
            var p = new Picture { W = w, H = h, Argb = new int[w * h] };
            if (fmt <= 3)
            {
                p.Kind = fmt == 0 ? 5 : fmt == 1 ? 2 : fmt == 2 ? 4 : 6;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        p.Argb[y * w + x] = Colour(lin, y * pitch + x * bpp / 8, fmt);
                return p;
            }
            if (pal < 0) throw new Exception("an indexed picture with no palette");
            int pf = U16(d, pal + 4), pn = U16(d, pal + 8) * Math.Max(1, (int)U16(d, pal + 10));
            var pl = Linear(d, pal, end, pf, U16(d, pal + 8), Math.Max(1, (int)U16(d, pal + 10)));
            var colours = new int[Math.Max(pn, 1)];
            for (int i = 0; i < colours.Length && i * Bpp(pf) / 8 + Bpp(pf) / 8 <= pl.Length; i++) colours[i] = Colour(pl, i * Bpp(pf) / 8, pf);
            p.Kind = pf == 0 ? 5 : pf == 1 ? 2 : pf == 2 ? 4 : 6;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int k, row = y * pitch;
                    if (fmt == 4) { int b = lin[row + x / 2]; k = (x & 1) != 0 ? b >> 4 : b & 15; }
                    else if (fmt == 5) k = lin[row + x];
                    else if (fmt == 6) k = U16(lin, row + 2 * x);
                    else k = I32(lin, row + 4 * x);
                    p.Argb[y * w + x] = k >= 0 && k < colours.Length ? colours[k] : 0;
                }
            return p;
        }

        public static bool IsUvr(byte[] d, int at) => at + 16 <= d.Length && Encoding.ASCII.GetString(d, at, 4) == "UVRT";

        /// <summary>A PSPI picture (UVRT, added 2026-12-19; 34,674 on the disc, each after a 16-byte GBIX): {"UVRT", u32 size after these 8 bytes,
        /// u8 colours (0 RGBA5551, 1 RGBA5650, 2 RGBA4444, 3 RGBA8888: not the GIM's order), u8 kind, u16 0, u16 width, u16 height}, then the palette
        /// (16 or 256 colours) and the pixels in the PSP's tiles (16 bytes x 8 rows). Kind 0x80 + {0 colours, 1 colours with smaller levels after,
        /// 6/7 index 4-bit with a 16-bit palette (7 with levels), 8/9 the same with a 32-bit palette, A/B index 8-bit 16-bit palette, C/D 32-bit};
        /// the 2026-12-19 count: 0x86 11,963, 0x88 5,508, 0x81 323, 0x8A 126, 0x80 39, 0x8C 15. Only the first level is read.</summary>
        public static Picture ReadUvr(byte[] d, int at, int len)
        {
            int cf = d[at + 8], kind = d[at + 9] & 0x7F, w = U16(d, at + 12), h = U16(d, at + 14);
            if (cf > 3 || w == 0 || h == 0 || w > 4096 || h > 4096 || kind > 0xD || kind >= 2 && kind <= 5) throw new Exception("UVRT kind " + d[at + 8] + "/" + d[at + 9].ToString("x2") + " " + w + "x" + h);
            int fmt = cf == 0 ? 1 : cf == 1 ? 0 : cf;                 // as the GIM numbers them, for Colour
            int cb = fmt == 3 ? 4 : 2, idx = kind < 2 ? 0 : kind < 0xA ? 4 : 8, pals = idx == 4 ? 16 : idx == 8 ? 256 : 0;
            int bpp = idx == 0 ? cb * 8 : idx, end = at + len, o = at + 16;
            var colours = new int[pals];
            for (int i = 0; i < pals; i++) colours[i] = Colour(d, o + i * cb, fmt);
            o += pals * cb;
            // untile: rows of pitch bytes (at least one 16-byte tile across), in tiles of 16 bytes x 8 rows
            int pitch = Math.Max(16, w * bpp / 8), across = pitch / 16, rows = Align(h, 8);
            var lin = new byte[pitch * rows];
            for (int y = 0; y < rows; y++)
                for (int bx = 0; bx < across; bx++)
                {
                    int s = o + ((y / 8 * across + bx) * 8 + y % 8) * 16;
                    if (s + 16 <= end) Array.Copy(d, s, lin, y * pitch + bx * 16, 16);
                }
            var p = new Picture { W = w, H = h, Argb = new int[w * h], Kind = fmt == 0 ? 5 : fmt == 1 ? 2 : fmt == 2 ? 4 : 6 };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int row = y * pitch;
                    if (idx == 0) { p.Argb[y * w + x] = Colour(lin, row + x * cb, fmt); continue; }
                    int k = idx == 4 ? ((x & 1) != 0 ? lin[row + x / 2] >> 4 : lin[row + x / 2] & 15) : lin[row + x];
                    p.Argb[y * w + x] = colours[k];
                }
            return p;
        }

        static int Bpp(int fmt) => fmt <= 2 || fmt == 6 ? 16 : fmt == 3 || fmt == 7 ? 32 : fmt == 4 ? 4 : 8;
        static int Align(int v, int a) => (v + a - 1) / a * a;

        /// <summary>An image or palette's pixels in rows (pitch aligned to 16 bytes), untiled when stored in the PSP's tiles.</summary>
        static byte[] Linear(byte[] d, int hdr, int end, int fmt, int w, int h)
        {
            int order = U16(d, hdr + 6), start = hdr + I32(d, hdr + 0x1C);
            int bpp = Bpp(fmt), pitch = Align((w * bpp + 7) / 8, 16), rows = order == 1 ? Align(h, 8) : h;
            var lin = new byte[pitch * rows];
            if (order != 1)
            {
                int rowBytes = (w * bpp + 7) / 8, srcPitch = h == 1 ? rowBytes : Align(rowBytes, 16);      // a palette is one row
                for (int y = 0; y < h; y++)
                {
                    int s = start + y * srcPitch, n = Math.Min(rowBytes, end - s);
                    if (n > 0) Array.Copy(d, s, lin, y * pitch, n);
                }
                return lin;
            }
            int across = pitch / 16;
            for (int y = 0; y < rows; y++)
                for (int bx = 0; bx < across; bx++)
                {
                    int s = start + ((y / 8 * across + bx) * 8 + y % 8) * 16;
                    if (s + 16 <= end) Array.Copy(d, s, lin, y * pitch + bx * 16, 16);
                }
            return lin;
        }

        static int Colour(byte[] b, int o, int fmt)
        {
            if (o + (fmt == 3 ? 4 : 2) > b.Length) return 0;
            if (fmt == 3) return b[o + 3] << 24 | b[o] << 16 | b[o + 1] << 8 | b[o + 2];
            int v = U16(b, o), r, g, bl, a;
            if (fmt == 0) { r = (v & 31) * 255 / 31; g = (v >> 5 & 63) * 255 / 63; bl = (v >> 11 & 31) * 255 / 31; a = 255; }
            else if (fmt == 1) { r = (v & 31) * 255 / 31; g = (v >> 5 & 31) * 255 / 31; bl = (v >> 10 & 31) * 255 / 31; a = (v >> 15) != 0 ? 255 : 0; }
            else { r = (v & 15) * 17; g = (v >> 4 & 15) * 17; bl = (v >> 8 & 15) * 17; a = (v >> 12 & 15) * 17; }
            return a << 24 | r << 16 | g << 8 | bl;
        }

        static int Pow2(int v) { int p = 1; while (p < v) p <<= 1; return p; }
        static int Log2(int v) { int l = 0; while ((1 << l) < v) l++; return l; }

        static int Morton(int x, int y)
        {
            int r = 0;
            for (int i = 0; i < 11; i++) r |= ((x >> i) & 1) << (2 * i) | ((y >> i) & 1) << (2 * i + 1);
            return r;
        }

        /// <summary>The picture as the 360 keeps it: the 0x20-byte body header plus pixels, the entry's sub (GBIX kept from the PSP), and its size.</summary>
        public static byte[] WritePvrt(Picture p, byte[] psSub, out byte[] sub)
        {
            int W = Pow2(p.W), H = Pow2(p.H), fmt = p.Kind, bpp = fmt == 6 ? 4 : 2, side = Math.Min(W, H);
            int bytes = W * H * bpp;
            var o = new byte[0x20 + bytes];
            o[0] = 1; o[2] = 0x84; o[0x0C] = 0x2A; o[0x0D] = (byte)fmt; o[0x0E] = (byte)(Log2(W) << 4 | 1); o[0x0F] = (byte)Log2(H); o[0x14] = 1;
            BitConverter.GetBytes(bytes).CopyTo(o, 0x1C);
            for (int y = 0; y < p.H; y++)
                for (int x = 0; x < p.W; x++)
                {
                    int c = p.Argb[y * p.W + x];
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
            if (psSub != null && psSub.Length >= 16 && Encoding.ASCII.GetString(psSub, 0, 4) == "GBIX") Array.Copy(psSub, sub, 16);
            else { Encoding.ASCII.GetBytes("GBIX").CopyTo(sub, 0); sub[4] = 8; }
            Encoding.ASCII.GetBytes("PVRT").CopyTo(sub, 16);
            BitConverter.GetBytes(bytes + 0x28).CopyTo(sub, 20);
            sub[24] = (byte)fmt; sub[25] = 0x70;
            BitConverter.GetBytes((ushort)W).CopyTo(sub, 28); BitConverter.GetBytes((ushort)H).CopyTo(sub, 30);
            return o;
        }

        /// <summary>Within a channel's rounding (4-bit colour: 17 apart), the viewer reads back what was written.</summary>
        /// <summary>An effect picture (eff_*) is read by the viewer with its brightness baked into its alpha (viewer/Model.cs IsEffect), so its alpha
        /// is not compared (added 2026-12-19: PSPI's 1,859 eff_ pictures in 8888, 4444 and 5551).</summary>
        public static bool Same(Picture p, Texture t)
        {
            bool skipAlpha = t.IsEffect;
            if (t.W != Pow2(p.W) || t.H != Pow2(p.H)) return false;
            int tol = p.Kind == 6 ? 0 : p.Kind == 4 ? 9 : 5;
            for (int y = 0; y < p.H; y++)
                for (int x = 0; x < p.W; x++)
                {
                    int a = p.Argb[y * p.W + x], b = t.Argb[y * t.W + x];
                    for (int s = 0; s < 32; s += 8)
                    {
                        int ca = (a >> s) & 255, cb = (b >> s) & 255;
                        if (s == 24 && skipAlpha) continue;
                        if (s == 24 && p.Kind == 2) { if ((ca >= 128) != (cb >= 128)) return false; continue; }
                        if (s == 24 && p.Kind == 5) continue;
                        if (Math.Abs(ca - cb) > (s == 8 && p.Kind == 5 ? tol / 2 + 1 : tol)) return false;
                    }
                }
            return true;
        }
    }
}
