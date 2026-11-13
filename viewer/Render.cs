using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace NpcViewer
{
    /// <summary>The viewers' software renderer: textured triangles with a depth buffer, the baked light of a map, see-through texels left out.</summary>
    static class Render
    {
        /// <summary>A pixel's colour: the texture's (or plain grey without one) times the corners' baked light.</summary>
        static int Shade(Tri t, Texture tex, float l1, float l2, float l3, float u, float v, out bool skip)
        {
            skip = false;
            int col = unchecked((int)0xFFC8C8C8);
            if (tex != null)
            {
                int tx = (int)Math.Floor(u * tex.W) % tex.W, ty = (int)Math.Floor(v * tex.H) % tex.H;
                if (tx < 0) tx += tex.W;
                if (ty < 0) ty += tex.H;
                col = tex.Argb[ty * tex.W + tx];
                if (((col >> 24) & 255) < 60) { skip = true; return 0; }
            }
            if (t.A.Color == -1 && t.B.Color == -1 && t.C.Color == -1) return col;
            float r = l1 * ((t.A.Color >> 16) & 255) + l2 * ((t.B.Color >> 16) & 255) + l3 * ((t.C.Color >> 16) & 255);
            float g = l1 * ((t.A.Color >> 8) & 255) + l2 * ((t.B.Color >> 8) & 255) + l3 * ((t.C.Color >> 8) & 255);
            float b = l1 * (t.A.Color & 255) + l2 * (t.B.Color & 255) + l3 * (t.C.Color & 255);
            int R = Math.Min(255, (int)(((col >> 16) & 255) * r / 255 * Bright)), G = Math.Min(255, (int)(((col >> 8) & 255) * g / 255 * Bright)), B = Math.Min(255, (int)((col & 255) * b / 255 * Bright));
            return unchecked((int)0xFF000000) | R << 16 | G << 8 | B;
        }

        public static float Bright = 1.6f;      // baked light reads dark without the game's own lighting

        /// <summary>
        /// A perspective view from a point: yaw 0 looks along -z, 90 along -x; pitch up is positive; fov degrees across. Triangles are clipped at the
        /// near plane (each corner keeps its weights in the original triangle, so textures and light stay right), so walls and floors close by stay whole.
        /// </summary>
        public static Bitmap Eye(Model model, int W, int H, float ex, float ey, float ez, float yawDeg, float pitchDeg, float fov = 70)
        {
            var px = new int[W * H];
            var depth = new float[W * H];
            for (int i = 0; i < px.Length; i++) { px[i] = unchecked((int)0xFF202028); depth[i] = float.MaxValue; }
            if (model == null) return ToBitmap(px, W, H);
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
            foreach (var t in model.Tris)
            {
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
                var tex = t.Tex >= 0 && t.Tex < model.Textures.Count ? model.Textures[t.Tex] : null;
                for (int k = 1; k + 1 < poly.Count; k++)
                    Fill(px, depth, W, H, f, t, tex, poly[0], poly[k], poly[k + 1]);
            }
            return ToBitmap(px, W, H);
        }

        static void Fill(int[] px, float[] depth, int W, int H, float f, Tri t, Texture tex,
            (float X, float Y, float Z, float B1, float B2, float B3) a, (float X, float Y, float Z, float B1, float B2, float B3) b, (float X, float Y, float Z, float B1, float B2, float B3) c)
        {
            float AX = W / 2f + f * a.X / a.Z, AY = H / 2f - f * a.Y / a.Z, BX = W / 2f + f * b.X / b.Z, BY = H / 2f - f * b.Y / b.Z, CX = W / 2f + f * c.X / c.Z, CY = H / 2f - f * c.Y / c.Z;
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
                    if (z >= depth[at]) continue;
                    float b1 = (w1 * a.B1 + w2 * b.B1 + w3 * c.B1) * z, b2 = (w1 * a.B2 + w2 * b.B2 + w3 * c.B2) * z, b3 = 1 - b1 - b2;
                    int col = Shade(t, tex, b1, b2, b3, b1 * t.A.U + b2 * t.B.U + b3 * t.C.U, b1 * t.A.V + b2 * t.B.V + b3 * t.C.V, out bool skip);
                    if (skip) continue;
                    px[at] = col;
                    depth[at] = z;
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

        /// <summary>A small software renderer: textured triangles with a depth buffer, lit from the front, the model centred and fitted to the window.</summary>
        public static Bitmap Picture(Model model, int W, int H, float yaw, float pitch, float zoom)
        {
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
                foreach (var t in model.Tris)
                {
                    var a = P(t.A); var b = P(t.B); var c = P(t.C);
                    float den = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
                    if (Math.Abs(den) < 1e-6f) continue;
                    // light: the triangle's facing towards the viewer, so the shape reads without the game's shaders
                    float ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
                    float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                    float nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    float light = nl > 0 ? 0.62f + 0.38f * Math.Abs(nz) / nl : 1f;
                    var tex = t.Tex >= 0 && t.Tex < model.Textures.Count ? model.Textures[t.Tex] : null;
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
                            if (z >= depth[at]) continue;
                            int col = Shade(t, tex, l1, l2, l3, l1 * t.A.U + l2 * t.B.U + l3 * t.C.U, l1 * t.A.V + l2 * t.B.V + l3 * t.C.V, out bool skip);
                            if (skip) continue;       // see-through parts (hair ends, lashes)
                            int r = (int)(((col >> 16) & 255) * light), g = (int)(((col >> 8) & 255) * light), bl = (int)((col & 255) * light);
                            px[at] = unchecked((int)0xFF000000) | r << 16 | g << 8 | bl;
                            depth[at] = z;
                        }
                }
            }
            var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(px, 0, data.Scan0, px.Length);
            bmp.UnlockBits(data);
            return bmp;
        }
    }
}
