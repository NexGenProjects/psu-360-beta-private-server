using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace NpcViewer
{
    /// <summary>How translucent / effect texels are composited. Toggle from the viewer; does not recode textures.</summary>
    public enum TexBlend { Default, Alpha, Additive, Lighten, Darken }
    public enum TexFilter { Default, Ps2Bilinear, Xbox360Msaa }

    /// <summary>The viewers' software renderer: textured triangles with a depth buffer, the baked light of a map, see-through texels left out.</summary>
    static class Render
    {
        /// <summary>Default = existing punch-through. Alpha = straight blend. Additive = glow (fire, god rays, eff_*).</summary>
        public static TexBlend BlendMode = TexBlend.Default;
        /// <summary>0..2. Scales Alpha / Additive / Lighten / Darken contribution. 1 = 100%.</summary>
        public static float BlendBright = 1f;
        public static float Bright = 1.6f;
        /// <summary>Test the depth buffer before shading (early-Z). Off = shade first, then test.</summary>
        public static bool ZEarly = true;
        /// <summary>Write accepted pixels into the depth buffer. Off = colour only, like a glass pass.</summary>
        public static bool ZWrite = true;
        /// <summary>Default = nearest. Ps2Bilinear = 4-tap GS-style. Xbox360Msaa = 2×2 framebuffer supersample.</summary>
        public static TexFilter Filter = TexFilter.Default;
        /// <summary>When true, blend modes apply to every texture, not only eff_ / punch-black cards.</summary>
        public static bool BlendAll = false;
        /// <summary>Draw triangle edges only. ZEarly / ZWrite still apply along the lines.</summary>
        public static bool Wireframe = false;
        /// <summary>When false, Shade uses vertex light / grey and ignores texture samples.</summary>
        public static bool ShowTextures = true;

        /// <summary>
        /// A pixel's colour: the texture's (or plain grey without one) times the corners' baked light.
        /// Skip rules depend on BlendMode so Default stays conservative and Alpha/Additive are not baked in.
        /// </summary>
        static int Shade(Tri t, Texture tex, float l1, float l2, float l3, float u, float v, out bool skip)
        {
            skip = false;
            int col = unchecked((int)0xFFC8C8C8);
            int srcA = 255;
            if (ShowTextures && tex != null && tex.W > 0 && tex.H > 0)
            {
                col = Sample(tex, u, v);
                srcA = (col >> 24) & 255;
                int luma = Math.Max((col >> 16) & 255, Math.Max((col >> 8) & 255, col & 255));
                if (BlendMode == TexBlend.Additive || BlendMode == TexBlend.Lighten || BlendMode == TexBlend.Darken)
                {
                    if (tex.IsEffect || tex.PunchBlack) srcA = luma;
                    if (luma < 4) { skip = true; return 0; }
                }
                else if (BlendMode == TexBlend.Alpha)
                {
                    if (tex.IsEffect || tex.PunchBlack) srcA = luma;
                    if (srcA < 8 || luma < 8) { skip = true; return 0; }
                }
                else if (tex.IsEffect)
                {
                    if (luma < 8) { skip = true; return 0; }
                    srcA = luma < srcA ? luma : srcA;
                    if (srcA < 8) { skip = true; return 0; }
                }
                else if (srcA < 60 || (tex.PunchBlack && luma < 28)) { skip = true; return 0; }
            }
            if (t.A.Color == -1 && t.B.Color == -1 && t.C.Color == -1)
                return (srcA << 24) | (col & 0x00FFFFFF);
            float r = l1 * ((t.A.Color >> 16) & 255) + l2 * ((t.B.Color >> 16) & 255) + l3 * ((t.C.Color >> 16) & 255);
            float g = l1 * ((t.A.Color >> 8) & 255) + l2 * ((t.B.Color >> 8) & 255) + l3 * ((t.C.Color >> 8) & 255);
            float b = l1 * (t.A.Color & 255) + l2 * (t.B.Color & 255) + l3 * (t.C.Color & 255);
            int R = Math.Min(255, (int)(((col >> 16) & 255) * r / 255 * Bright)), G = Math.Min(255, (int)(((col >> 8) & 255) * g / 255 * Bright)), B = Math.Min(255, (int)((col & 255) * b / 255 * Bright));
            return (srcA << 24) | R << 16 | G << 8 | B;
        }

        static int Wrap(int t, int s) { t %= s; if (t < 0) t += s; return t; }

        static int Lerp8(int a, int b, float t) { return (int)(a + (b - a) * t); }

        static int Mix(int c00, int c10, int c01, int c11, float fx, float fy)
        {
            int a00 = (c00 >> 24) & 255, r00 = (c00 >> 16) & 255, g00 = (c00 >> 8) & 255, b00 = c00 & 255;
            int a10 = (c10 >> 24) & 255, r10 = (c10 >> 16) & 255, g10 = (c10 >> 8) & 255, b10 = c10 & 255;
            int a01 = (c01 >> 24) & 255, r01 = (c01 >> 16) & 255, g01 = (c01 >> 8) & 255, b01 = c01 & 255;
            int a11 = (c11 >> 24) & 255, r11 = (c11 >> 16) & 255, g11 = (c11 >> 8) & 255, b11 = c11 & 255;
            int a0 = Lerp8(a00, a10, fx), r0 = Lerp8(r00, r10, fx), g0 = Lerp8(g00, g10, fx), b0 = Lerp8(b00, b10, fx);
            int a1 = Lerp8(a01, a11, fx), r1 = Lerp8(r01, r11, fx), g1 = Lerp8(g01, g11, fx), b1 = Lerp8(b01, b11, fx);
            return (Lerp8(a0, a1, fy) << 24) | (Lerp8(r0, r1, fy) << 16) | (Lerp8(g0, g1, fy) << 8) | Lerp8(b0, b1, fy);
        }

        /// <summary>Nearest, or PS2 4-tap bilinear (half-texel, wrap).</summary>
        static int Sample(Texture tex, float u, float v)
        {
            if (Filter == TexFilter.Ps2Bilinear && tex.W >= 2 && tex.H >= 2)
            {
                float fu = u * tex.W - 0.5f, fv = v * tex.H - 0.5f;
                int x0 = (int)Math.Floor(fu), y0 = (int)Math.Floor(fv);
                float fx = fu - x0, fy = fv - y0;
                int x1 = Wrap(x0 + 1, tex.W), y1 = Wrap(y0 + 1, tex.H);
                x0 = Wrap(x0, tex.W); y0 = Wrap(y0, tex.H);
                return Mix(tex.Argb[y0 * tex.W + x0], tex.Argb[y0 * tex.W + x1], tex.Argb[y1 * tex.W + x0], tex.Argb[y1 * tex.W + x1], fx, fy);
            }
            int tx = (int)Math.Floor(u * tex.W) % tex.W, ty = (int)Math.Floor(v * tex.H) % tex.H;
            if (tx < 0) tx += tex.W;
            if (ty < 0) ty += tex.H;
            return tex.Argb[ty * tex.W + tx];
        }

        static int[] Downsample2x(int[] hi, int ww, int hh)
        {
            int W = ww / 2, H = hh / 2;
            var lo = new int[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int i0 = (y * 2) * ww + (x * 2);
                    int c0 = hi[i0], c1 = hi[i0 + 1], c2 = hi[i0 + ww], c3 = hi[i0 + ww + 1];
                    int r = (((c0 >> 16) & 255) + ((c1 >> 16) & 255) + ((c2 >> 16) & 255) + ((c3 >> 16) & 255)) >> 2;
                    int g = (((c0 >> 8) & 255) + ((c1 >> 8) & 255) + ((c2 >> 8) & 255) + ((c3 >> 8) & 255)) >> 2;
                    int b = ((c0 & 255) + (c1 & 255) + (c2 & 255) + (c3 & 255)) >> 2;
                    lo[y * W + x] = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
                }
            return lo;
        }

        static int Composite(int dst, int src, Texture tex)
        {
            int a = (src >> 24) & 255;
            bool fx = BlendAll || (tex != null && (tex.IsEffect || tex.PunchBlack || tex.HasAlpha));
            float k = BlendBright; if (k < 0) k = 0; if (k > 2) k = 2;
            int dr = (dst >> 16) & 255, dg = (dst >> 8) & 255, db = dst & 255;
            int sr = (src >> 16) & 255, sg = (src >> 8) & 255, sb = src & 255;
            // Special modes only wrap effect/cutout cards. Opaque world geometry always overwrites,
            // otherwise Additive stacks every wall into white.
            if (fx && BlendMode == TexBlend.Additive)
            {
                int r = dr + (int)(sr * a / 255f * k); if (r > 255) r = 255;
                int g = dg + (int)(sg * a / 255f * k); if (g > 255) g = 255;
                int b = db + (int)(sb * a / 255f * k); if (b > 255) b = 255;
                return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
            }
            if (fx && BlendMode == TexBlend.Lighten)
            {
                int r = Math.Max(dr, (int)(sr * a / 255f * k)); if (r > 255) r = 255;
                int g = Math.Max(dg, (int)(sg * a / 255f * k)); if (g > 255) g = 255;
                int b = Math.Max(db, (int)(sb * a / 255f * k)); if (b > 255) b = 255;
                return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
            }
            if (fx && BlendMode == TexBlend.Darken)
            {
                int r = Math.Min(dr, 255 - (int)((255 - sr) * a / 255f * k)); if (r < 0) r = 0;
                int g = Math.Min(dg, 255 - (int)((255 - sg) * a / 255f * k)); if (g < 0) g = 0;
                int b = Math.Min(db, 255 - (int)((255 - sb) * a / 255f * k)); if (b < 0) b = 0;
                return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
            }
            if (BlendMode == TexBlend.Alpha || (a > 0 && a < 255))
            {
                int aa = (int)(a * k); if (aa < 0) aa = 0; if (aa > 255) aa = 255;
                if (aa <= 0) return dst;
                return Texture.Blend(dst, src, aa);
            }
            return unchecked((int)0xFF000000) | (src & 0x00FFFFFF);
        }

        static bool WriteDepth(Texture tex, int a8)
        {
            // Opaque world must always write depth. Skipping it (old Additive path) drew
            // backfaces on top of front faces and looked like flipped normals.
            if (tex != null && tex.IsEffect) return false;
            if (tex != null && (tex.HasAlpha || tex.PunchBlack) && a8 < 128) return false;
            return true;
        }

        /// <summary>
        /// A perspective view from a point: yaw 0 looks along -z, 90 along -x; pitch up is positive; fov degrees across. Triangles are clipped at the
        /// near plane (each corner keeps its weights in the original triangle, so textures and light stay right), so walls and floors close by stay whole.
        /// </summary>
        public static Bitmap Eye(Model model, int W, int H, float ex, float ey, float ez, float yawDeg, float pitchDeg, float fov = 70)
        {
            bool msaa = Filter == TexFilter.Xbox360Msaa && !Wireframe;
            int outW = W, outH = H;
            if (msaa) { W *= 2; H *= 2; }
            var px = new int[W * H];
            var depth = new float[W * H];
            for (int i = 0; i < px.Length; i++) { px[i] = unchecked((int)0xFF202028); depth[i] = float.MaxValue; }
            if (model == null)
            {
                if (msaa) { W = outW; H = outH; px = new int[W * H]; for (int i = 0; i < px.Length; i++) px[i] = unchecked((int)0xFF202028); }
                return Stamp(ToBitmap(px, W, H));
            }
            double yw = yawDeg * Math.PI / 180, pt = pitchDeg * Math.PI / 180;
            float cy = (float)Math.Cos(yw), sy = (float)Math.Sin(yw), cp = (float)Math.Cos(pt), sp = (float)Math.Sin(pt);
            float f = (W / 2f) / (float)Math.Tan(fov / 2 * Math.PI / 180);
            const float Near = 0.5f;
            var cam = new (float X, float Y, float Z, float B1, float B2, float B3)[3];
            var poly = new List<(float X, float Y, float Z, float B1, float B2, float B3)>(6);
            var clip = new List<(float X, float Y, float Z, float B1, float B2, float B3)>(6);
            (float, float, float) Cam(Vtx v)
            {
                float x = v.X - ex, y = v.Y - ey, z = v.Z - ez;
                float x1 = x * cy - z * sy, z1 = x * sy + z * cy;
                float y2 = y * cp + z1 * sp, z2 = -y * sp + z1 * cp;
                return (x1, y2, -z2);
            }
            DrawPass(false);
            DrawPass(true);
            if (msaa) { px = Downsample2x(px, W, H); W = outW; H = outH; }
            return Stamp(ToBitmap(px, W, H));

            void DrawPass(bool alphaPass)
            {
                foreach (var t in model.Tris)
                {
                    var tex = t.Tex >= 0 && t.Tex < model.Textures.Count ? model.Textures[t.Tex] : null;
                    bool cut = tex != null && (tex.HasAlpha || tex.PunchBlack || tex.IsEffect);
                    if (cut != alphaPass) continue;
                    var (ax, ay, az) = Cam(t.A); var (bx, by, bz) = Cam(t.B); var (cx, cyy, cz) = Cam(t.C);
                    if (az < Near && bz < Near && cz < Near) continue;
                    cam[0] = (ax, ay, az, 1, 0, 0); cam[1] = (bx, by, bz, 0, 1, 0); cam[2] = (cx, cyy, cz, 0, 0, 1);
                    poly.Clear();
                    if (az >= Near && bz >= Near && cz >= Near) poly.AddRange(cam);
                    else
                    {
                        clip.Clear(); clip.AddRange(cam);
                        for (int i = 0; i < 3; i++)
                        {
                            var p = clip[i]; var q = clip[(i + 1) % 3];
                            if (p.Z >= Near) poly.Add(p);
                            if ((p.Z >= Near) != (q.Z >= Near))
                            {
                                float k = (Near - p.Z) / (q.Z - p.Z);
                                poly.Add((p.X + (q.X - p.X) * k, p.Y + (q.Y - p.Y) * k, Near, p.B1 + (q.B1 - p.B1) * k, p.B2 + (q.B2 - p.B2) * k, p.B3 + (q.B3 - p.B3) * k));
                            }
                        }
                    }
                    for (int k = 1; k + 1 < poly.Count; k++)
                        Fill(px, depth, W, H, f, t, tex, poly[0], poly[k], poly[k + 1]);
                }
            }
        }
        static void Fill(int[] px, float[] depth, int W, int H, float f, Tri t, Texture tex,
            (float X, float Y, float Z, float B1, float B2, float B3) a, (float X, float Y, float Z, float B1, float B2, float B3) b, (float X, float Y, float Z, float B1, float B2, float B3) c)
        {
            float AX = W / 2f + f * a.X / a.Z, AY = H / 2f - f * a.Y / a.Z, BX = W / 2f + f * b.X / b.Z, BY = H / 2f - f * b.Y / b.Z, CX = W / 2f + f * c.X / c.Z, CY = H / 2f - f * c.Y / c.Z;
            if (Wireframe)
            {
                int col = Shade(t, tex, 1f / 3, 1f / 3, 1f / 3, (t.A.U + t.B.U + t.C.U) / 3, (t.A.V + t.B.V + t.C.V) / 3, out bool skip);
                if (skip) col = unchecked((int)0xFF66CCFF);
                Edge(px, depth, W, H, AX, AY, a.Z, BX, BY, b.Z, col);
                Edge(px, depth, W, H, BX, BY, b.Z, CX, CY, c.Z, col);
                Edge(px, depth, W, H, CX, CY, c.Z, AX, AY, a.Z, col);
                return;
            }
            float den = (BY - CY) * (AX - CX) + (CX - BX) * (AY - CY);
            if (Math.Abs(den) < 1e-6f) return;
            int x0 = Math.Max(0, (int)Math.Min(AX, Math.Min(BX, CX))), x1 = Math.Min(W - 1, (int)Math.Max(AX, Math.Max(BX, CX)) + 1);
            int y0 = Math.Max(0, (int)Math.Min(AY, Math.Min(BY, CY))), y1 = Math.Min(H - 1, (int)Math.Max(AY, Math.Max(BY, CY)) + 1);
            float inv = 1f / den, ia = 1 / a.Z, ib = 1 / b.Z, ic = 1 / c.Z;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float l1 = ((BY - CY) * (x - CX) + (CX - BX) * (y - CY)) * inv, l2 = ((CY - AY) * (x - CX) + (AX - CX) * (y - CY)) * inv, l3 = 1 - l1 - l2;
                    if (l1 < 0 || l2 < 0 || l3 < 0) continue;
                    float w1 = l1 * ia, w2 = l2 * ib, w3 = l3 * ic, ws = w1 + w2 + w3;
                    float z = 1 / ws;
                    int at = y * W + x;
                    if (ZEarly && z >= depth[at]) continue;
                    float b1 = (w1 * a.B1 + w2 * b.B1 + w3 * c.B1) * z, b2 = (w1 * a.B2 + w2 * b.B2 + w3 * c.B2) * z, b3 = 1 - b1 - b2;
                    int col = Shade(t, tex, b1, b2, b3, b1 * t.A.U + b2 * t.B.U + b3 * t.C.U, b1 * t.A.V + b2 * t.B.V + b3 * t.C.V, out bool skip);
                    if (skip) continue;
                    if (!ZEarly && z >= depth[at]) continue;
                    int a8 = (col >> 24) & 255;
                    px[at] = Composite(px[at], col, tex);
                    if (ZWrite && WriteDepth(tex, a8)) depth[at] = z;
                }
        }
        static bool ClipT(float p, float q, ref float t0, ref float t1)
        {
            if (Math.Abs(p) < 1e-8f) return q >= 0;
            float r = q / p;
            if (p < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }
        static bool ClipLine(ref float x0, ref float y0, ref float z0, ref float x1, ref float y1, ref float z1, int W, int H)
        {
            float dx = x1 - x0, dy = y1 - y0, dz = z1 - z0, t0 = 0, t1 = 1;
            if (!ClipT(-dx, x0, ref t0, ref t1)) return false;
            if (!ClipT(dx, W - 1 - x0, ref t0, ref t1)) return false;
            if (!ClipT(-dy, y0, ref t0, ref t1)) return false;
            if (!ClipT(dy, H - 1 - y0, ref t0, ref t1)) return false;
            if (t1 < 1) { x1 = x0 + t1 * dx; y1 = y0 + t1 * dy; z1 = z0 + t1 * dz; }
            if (t0 > 0) { x0 = x0 + t0 * dx; y0 = y0 + t0 * dy; z0 = z0 + t0 * dz; }
            return true;
        }
        static void Edge(int[] px, float[] depth, int W, int H, float x0f, float y0f, float z0, float x1f, float y1f, float z1, int col)
        {
            if (!ClipLine(ref x0f, ref y0f, ref z0, ref x1f, ref y1f, ref z1, W, H)) return;
            int x0 = (int)Math.Round(x0f), y0 = (int)Math.Round(y0f), x1 = (int)Math.Round(x1f), y1 = (int)Math.Round(y1f);
            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy, steps = Math.Max(dx, -dy);
            if (steps > W + H + 2) return;
            int i = 0;
            for (;;)
            {
                if ((uint)x0 < (uint)W && (uint)y0 < (uint)H)
                {
                    float z = steps <= 0 ? z0 : z0 + (z1 - z0) * i / steps;
                    int at = y0 * W + x0;
                    if (!ZEarly || z < depth[at])
                    {
                        px[at] = unchecked((int)0xFF000000) | (col & 0x00FFFFFF);
                        if (ZWrite) depth[at] = z;
                    }
                }
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
                i++;
            }
        }
        static Bitmap ToBitmap(int[] px, int W, int H)
        {
            var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(px, 0, data.Scan0, px.Length);
            bmp.UnlockBits(data);
            return bmp;
        }
        static Bitmap Stamp(Bitmap bmp)
        {
            string s = BlendMode + "  " + (int)(BlendBright * 100 + 0.5f) + "%  " + Filter + (BlendAll ? "  BlendAll" : "") + (ShowTextures ? "" : "  NOTEX") + (Wireframe ? "  WIRE" : "") + "  ZEarly=" + (ZEarly ? "on" : "off") + " ZWrite=" + (ZWrite ? "on" : "off");
            using (var g = Graphics.FromImage(bmp))
            using (var font = new Font(FontFamily.GenericMonospace, 10, FontStyle.Bold))
            {
                g.DrawString(s, font, Brushes.Black, 9, 9);
                g.DrawString(s, font, Brushes.Aqua, 8, 8);
            }
            return bmp;
        }
        /// <summary>A small software renderer: textured triangles with a depth buffer, lit from the front, the model centred and fitted to the window.</summary>
        public static Bitmap Picture(Model model, int W, int H, float yaw, float pitch, float zoom)
        {
            bool msaa = Filter == TexFilter.Xbox360Msaa && !Wireframe;
            int outW = W, outH = H;
            if (msaa) { W *= 2; H *= 2; }
            var px = new int[W * H];
            var depth = new float[W * H];
            int bg = unchecked((int)0xFF3C3C46);
            for (int i = 0; i < px.Length; i++) { px[i] = bg; depth[i] = float.MaxValue; }
            if (model != null && model.Tris.Count > 0)
            {
                float cy = (float)Math.Cos(yaw), sy = (float)Math.Sin(yaw), cp = (float)Math.Cos(pitch), sp = (float)Math.Sin(pitch);
                float scale = Math.Min(W, H) / (Math.Max(model.Radius, 0.01f) * 2.3f) * zoom;
                (float X, float Y, float Z) P(Vtx v)
                {
                    float x = v.X - model.Cx, y = v.Y - model.Cy, z = v.Z - model.Cz;
                    float x1 = x * cy + z * sy, z1 = -x * sy + z * cy;
                    float y2 = y * cp - z1 * sp, z2 = y * sp + z1 * cp;
                    return (W / 2f + x1 * scale, H / 2f - y2 * scale, -z2 * scale);
                }
                void Pass(bool alphaPass)
                {
                    foreach (var t in model.Tris)
                    {
                        var tex = t.Tex >= 0 && t.Tex < model.Textures.Count ? model.Textures[t.Tex] : null;
                        bool cut = tex != null && (tex.HasAlpha || tex.PunchBlack || tex.IsEffect);
                        if (cut != alphaPass) continue;
                        var a = P(t.A); var b = P(t.B); var c = P(t.C);
                        if (Wireframe)
                        {
                            int wcol = Shade(t, tex, 1f / 3, 1f / 3, 1f / 3, (t.A.U + t.B.U + t.C.U) / 3, (t.A.V + t.B.V + t.C.V) / 3, out bool wskip);
                            if (wskip) wcol = unchecked((int)0xFF66CCFF);
                            Edge(px, depth, W, H, a.X, a.Y, a.Z, b.X, b.Y, b.Z, wcol);
                            Edge(px, depth, W, H, b.X, b.Y, b.Z, c.X, c.Y, c.Z, wcol);
                            Edge(px, depth, W, H, c.X, c.Y, c.Z, a.X, a.Y, a.Z, wcol);
                            continue;
                        }
                        float den = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
                        if (Math.Abs(den) < 1e-6f) continue;
                        float ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
                        float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                        float nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                        float light = nl > 0 ? 0.62f + 0.38f * Math.Abs(nz) / nl : 1f;
                        int x0 = Math.Max(0, (int)Math.Min(a.X, Math.Min(b.X, c.X))), x1 = Math.Min(W - 1, (int)Math.Max(a.X, Math.Max(b.X, c.X)) + 1);
                        int y0 = Math.Max(0, (int)Math.Min(a.Y, Math.Min(b.Y, c.Y))), y1 = Math.Min(H - 1, (int)Math.Max(a.Y, Math.Max(b.Y, c.Y)) + 1);
                        float inv = 1f / den;
                        for (int y = y0; y <= y1; y++)
                            for (int x = x0; x <= x1; x++)
                            {
                                float l1 = ((b.Y - c.Y) * (x - c.X) + (c.X - b.X) * (y - c.Y)) * inv;
                                float l2 = ((c.Y - a.Y) * (x - c.X) + (a.X - c.X) * (y - c.Y)) * inv;
                                float l3 = 1 - l1 - l2;
                                if (l1 < 0 || l2 < 0 || l3 < 0) continue;
                                float z = l1 * a.Z + l2 * b.Z + l3 * c.Z;
                                int at = y * W + x;
                                if (ZEarly && z >= depth[at]) continue;
                                int col = Shade(t, tex, l1, l2, l3, l1 * t.A.U + l2 * t.B.U + l3 * t.C.U, l1 * t.A.V + l2 * t.B.V + l3 * t.C.V, out bool skip);
                                if (skip) continue;
                                if (!ZEarly && z >= depth[at]) continue;
                                int a8 = (col >> 24) & 255;
                                int r = (int)(((col >> 16) & 255) * light), g = (int)(((col >> 8) & 255) * light), bl = (int)((col & 255) * light);
                                int lit = (a8 << 24) | r << 16 | g << 8 | bl;
                                px[at] = Composite(px[at], lit, tex);
                                if (ZWrite && WriteDepth(tex, a8)) depth[at] = z;
                            }
                    }
                }
                Pass(false);
                Pass(true);
            }
            if (msaa) { px = Downsample2x(px, W, H); W = outW; H = outH; }
            return Stamp(ToBitmap(px, W, H));
        }
    }
}
