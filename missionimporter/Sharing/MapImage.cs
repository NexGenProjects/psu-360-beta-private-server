using System;
using NpcViewer;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// The picture a shared mission shows in Mission Explorer Online (added 2026-12-22: 'a kind of custom map image of the mission as well to be
    /// seen in the level editor'). 384x216 JPEG, at most 96 KB. Make draws it from the mission itself: each block's map floors seen from above
    /// (MapData.Tris, shaded by height), side by side, with the player spawn, enemy groups, boxes, doors and imported models marked, and the
    /// mission's name across the bottom. FromPicture fits a picture the player picked (a screenshot, art) to the same size instead.
    /// </summary>
    public static class MapImage
    {
        public const int Width = 384, Height = 216;
        const long MaxBytes = 96 * 1024;

        public static byte[] Make(Mission m, string data)
        {
            using (var bmp = new Bitmap(Width, Height))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var bg = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Color.FromArgb(14, 22, 40), Color.FromArgb(4, 8, 18), 90f)) g.FillRectangle(bg, 0, 0, Width, Height);
                var blocks = m.Blocks.Select((b, i) => (b, i + 1)).Where(x => !string.IsNullOrEmpty(x.b.Map)).Take(4).ToList();
                int n = Math.Max(1, blocks.Count), cellW = (Width - 8) / n, cellH = Height - 30;
                for (int k = 0; k < blocks.Count; k++)
                {
                    var (b, no) = blocks[k];
                    string p = MissionFile.MapPath(data, b.Map, out _);
                    var map = p == null ? null : MapData.Load(p);
                    var cell = new RectangleF(4 + k * cellW + 2, 4, cellW - 4, cellH);
                    if (map == null || map.Tris.Count == 0) { Text(g, b.Map, cell, 8, Color.Gray); continue; }
                    var part = Frame(map, m, no, out _);
                    float w = part.Width, h = part.Height, s = Math.Min(cell.Width / w, cell.Height / h);
                    g.SetClip(cell);
                    float ox = cell.X + (cell.Width - w * s) / 2, oz = cell.Y + (cell.Height - h * s) / 2;
                    PointF P(float x, float z) => new PointF(ox + (x - part.X) * s, oz + (z - part.Y) * s);
                    float lo = map.MinY, span = Math.Max(1, map.MaxY - map.MinY);
                    foreach (var t in map.Tris.Where(t => t.Floor).OrderBy(t => t.A.Y + t.B.Y + t.C.Y))
                    {
                        float y = ((t.A.Y + t.B.Y + t.C.Y) / 3 - lo) / span;
                        int c = 60 + (int)(Math.Max(0, Math.Min(1, y)) * 120);
                        using (var br = new SolidBrush(Color.FromArgb(c / 3, c * 2 / 3, c))) g.FillPolygon(br, new[] { P(t.A.X, t.A.Z), P(t.B.X, t.B.Z), P(t.C.X, t.C.Z) });
                    }
                    void Dot(float x, float z, Color col, float r) { var q = P(x, z); using (var br = new SolidBrush(col)) g.FillEllipse(br, q.X - r, q.Y - r, 2 * r, 2 * r); }
                    foreach (var d in m.Doors.Where(x => x.Block == no)) Dot(d.X, d.Z, Color.FromArgb(240, 200, 60), 2.5f);
                    foreach (var x in m.Boxes.Where(x => x.Block == no)) Dot(x.X, x.Z, Color.FromArgb(90, 220, 120), 2f);
                    foreach (var x in m.Models.Where(x => x.Block == no)) Dot(x.X, x.Z, Color.FromArgb(200, 120, 255), 3f);
                    foreach (var x in m.Enemies.Where(x => x.Block == no)) Dot(x.X, x.Z, Color.FromArgb(240, 70, 70), 3f);
                    Dot(b.X, b.Z, Color.White, 3.5f);
                    g.ResetClip();
                    Text(g, "Block " + no, new RectangleF(cell.X, cell.Bottom - 12, cell.Width, 12), 7, Color.FromArgb(170, 190, 220));
                }
                using (var bar = new SolidBrush(Color.FromArgb(200, 0, 0, 0))) g.FillRectangle(bar, 0, Height - 24, Width, 24);
                Text(g, m.Name, new RectangleF(6, Height - 23, Width - 12, 22), 10, Color.White, true);
                return Jpeg(bmp);
            }
        }

        /// <summary>
        /// The part of a block's map worth showing (added 2026-12-24): its floors, without the sea or ground discs some outdoor maps have under them, whose few
        /// giant triangles made the played part a speck; and everything the mission put in the block.
        /// </summary>
        internal static RectangleF Frame(MapData map, Mission m, int block, out float bigEdge)
        {
            var at = new List<PointF> { new PointF(m.Blocks[block - 1].X, m.Blocks[block - 1].Z) };
            at.AddRange(m.Enemies.Where(x => x.Block == block).Select(x => new PointF(x.X, x.Z)));
            at.AddRange(m.Boxes.Where(x => x.Block == block).Select(x => new PointF(x.X, x.Z)));
            at.AddRange(m.Doors.Where(x => x.Block == block).Select(x => new PointF(x.X, x.Z)));
            float span = Math.Max(map.MaxX - map.MinX, map.MaxZ - map.MinZ), limit = Math.Max(400, span / 5);
            bigEdge = limit;
            float Edge((MapData.Vector3 A, MapData.Vector3 B, MapData.Vector3 C, bool Floor) t) => Math.Max(Math.Abs(t.A.X - t.B.X) + Math.Abs(t.A.Z - t.B.Z), Math.Max(Math.Abs(t.B.X - t.C.X) + Math.Abs(t.B.Z - t.C.Z), Math.Abs(t.C.X - t.A.X) + Math.Abs(t.C.Z - t.A.Z)));
            var near = map.Tris.Where(t => t.Floor && Edge(t) <= limit).ToList();
            foreach (var t in near) { at.Add(new PointF(t.A.X, t.A.Z)); at.Add(new PointF(t.B.X, t.B.Z)); at.Add(new PointF(t.C.X, t.C.Z)); }
            if (near.Count < 8 && at.Count < 3) return new RectangleF(map.MinX, map.MinZ, Math.Max(1, map.MaxX - map.MinX), Math.Max(1, map.MaxZ - map.MinZ));
            float x0 = at.Min(p => p.X), x1 = at.Max(p => p.X), z0 = at.Min(p => p.Y), z1 = at.Max(p => p.Y), room = Math.Max(20, Math.Max(x1 - x0, z1 - z0) * .04f);
            return new RectangleF(x0 - room, z0 - room, x1 - x0 + 2 * room, z1 - z0 + 2 * room);
        }

        /// <summary>A picture the player picked, cropped to 16:9 from its middle and fitted to 384x216.</summary>
        public static byte[] FromPicture(string path)
        {
            if (new FileInfo(path).Length > 32L << 20) throw new InvalidDataException("that picture is too big (32 MB at most)");
            using (var src = Image.FromFile(path))
            using (var bmp = new Bitmap(Width, Height))
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                float want = (float)Width / Height, have = (float)src.Width / src.Height;
                var from = have > want ? new RectangleF((src.Width - src.Height * want) / 2, 0, src.Height * want, src.Height)
                                       : new RectangleF(0, (src.Height - src.Width / want) / 2, src.Width, src.Width / want);
                g.DrawImage(src, new RectangleF(0, 0, Width, Height), from, GraphicsUnit.Pixel);
                return Jpeg(bmp);
            }
        }

        internal static void Text(Graphics g, string s, RectangleF r, float size, Color c, bool bold = false)
        {
            using (var f = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point))
            using (var br = new SolidBrush(c))
                g.DrawString(s ?? "", f, br, r, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
        }

        internal static byte[] Jpeg(Bitmap bmp)
        {
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            for (long q = 85; ; q -= 15)
                using (var o = new MemoryStream())
                using (var ps = new EncoderParameters(1))
                {
                    ps.Param[0] = new EncoderParameter(Encoder.Quality, q);
                    bmp.Save(o, codec, ps);
                    if (o.Length <= MaxBytes || q <= 25) return o.ToArray();
                }
        }
    }
}
