using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// A shared mission's maps seen large, before anything is imported (added 2026-12-24: 'click on a button that says view map before importing and seeing an
    /// overview of the map'): one block at a time from above, with the player's start, enemy groups, boxes, ways on, keys and models marked, and what is in it.
    /// The wheel zooms where the pointer is, dragging moves, a double click fits the map again; the pointer on a mark says what it is. Nothing is saved.
    /// </summary>
    public sealed class MapOverview : Form
    {
        static readonly Color Bg = Color.FromArgb(24, 25, 31), Side = Color.FromArgb(30, 31, 38), Fore = Color.FromArgb(228, 228, 236), Muted = Color.FromArgb(150, 152, 168);
        static readonly (string Name, Color Colour)[] Kinds =
        {
            ("Start", Color.White), ("Enemies", Color.FromArgb(240, 70, 70)), ("Boxes", Color.FromArgb(90, 220, 120)), ("Ways on, doors", Color.FromArgb(240, 200, 60)),
            ("Keys, fences", Color.FromArgb(90, 190, 255)), ("Models, objects", Color.FromArgb(200, 120, 255)),
        };
        sealed class Mark { public float X, Z; public int Kind; public string Says; }
        sealed class Seen { public Bitmap Picture; public float MinX, MinZ, Scale; public string Problem; public List<Mark> Marks = new List<Mark>(); }

        readonly Mission m; readonly string data;
        readonly Dictionary<int, Seen> seen = new Dictionary<int, Seen>();
        readonly ListBox blocks = new ListBox { Dock = DockStyle.Left, Width = 250, BackColor = Side, ForeColor = Fore, BorderStyle = BorderStyle.None, IntegralHeight = false, ItemHeight = 34, DrawMode = DrawMode.OwnerDrawFixed };
        readonly Canvas canvas = new Canvas { Dock = DockStyle.Fill, BackColor = Color.FromArgb(10, 14, 26) };
        readonly Label about = new Label { Dock = DockStyle.Bottom, Height = 66, BackColor = Side, ForeColor = Fore, Padding = new Padding(10, 8, 10, 4) };
        float zoom = 1; PointF move; Point drag; bool dragging; Mark over;
        int Now => blocks.SelectedIndex + 1;

        sealed class Canvas : Panel { public Canvas() { DoubleBuffered = true; ResizeRedraw = true; SetStyle(ControlStyles.Selectable, true); } }

        public MapOverview(Mission m, string creator, string data, Action import)
        {
            this.m = m; this.data = data;
            Text = "View map: " + m.Name; Width = 1120; Height = 760; MinimumSize = new Size(640, 420); StartPosition = FormStartPosition.CenterParent;
            BackColor = Bg; ForeColor = Fore; Font = new Font("Segoe UI", 9f);
            var top = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Side };
            top.Controls.Add(new Label { Text = m.Name + (string.IsNullOrEmpty(creator) ? "" : "   by " + creator), AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 12f, FontStyle.Bold), Padding = new Padding(10, 0, 0, 0), AutoEllipsis = true });
            if (import != null)
            {
                var b = new Button { Text = "Import this mission", Dock = DockStyle.Right, Width = 150, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(48, 50, 62), ForeColor = Fore };
                b.FlatAppearance.BorderColor = Color.FromArgb(80, 82, 100);
                b.Click += (s, e) => { Close(); import(); };
                top.Controls.Add(b);
            }
            Controls.Add(canvas); Controls.Add(about); Controls.Add(blocks); Controls.Add(top);
            for (int i = 0; i < m.Blocks.Count; i++) blocks.Items.Add("Block " + (i + 1));
            blocks.DrawItem += DrawBlock;
            blocks.SelectedIndexChanged += (s, e) => { Fit(); Look(); };
            canvas.Paint += (s, e) => Draw(e.Graphics);
            canvas.MouseWheel += (s, e) => Zoom(e.Delta > 0 ? 1.25f : .8f, e.Location);
            canvas.MouseEnter += (s, e) => canvas.Focus();
            canvas.MouseDown += (s, e) => { dragging = e.Button == MouseButtons.Left; drag = e.Location; };
            canvas.MouseUp += (s, e) => dragging = false;
            canvas.MouseMove += (s, e) =>
            {
                if (dragging) { move = new PointF(move.X + e.X - drag.X, move.Y + e.Y - drag.Y); drag = e.Location; canvas.Invalidate(); return; }
                var was = over; over = At(e.Location);
                if (was != over) canvas.Invalidate();
            };
            canvas.DoubleClick += (s, e) => { Fit(); canvas.Invalidate(); };
            FormClosed += (s, e) => { foreach (var x in seen.Values) x.Picture?.Dispose(); };
            if (blocks.Items.Count > 0) blocks.SelectedIndex = 0; else about.Text = "This mission has no blocks.";
        }

        void Fit() { zoom = 1; move = PointF.Empty; over = null; }

        void DrawBlock(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var b = m.Blocks[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var br = new SolidBrush(sel ? Color.FromArgb(52, 60, 86) : Side)) e.Graphics.FillRectangle(br, e.Bounds);
            TextRenderer.DrawText(e.Graphics, "Block " + (e.Index + 1), Font, new Point(e.Bounds.X + 10, e.Bounds.Y + 2), Fore);
            using (var f = new Font("Segoe UI", 7.5f)) TextRenderer.DrawText(e.Graphics, b.Map ?? "", f, new Point(e.Bounds.X + 10, e.Bounds.Y + 17), Muted);
        }

        // ---------------- a block's picture, drawn once off the window's thread
        async void Look()
        {
            int n = Now;
            if (n < 1) return;
            var b = m.Blocks[n - 1];
            var foes = m.Enemies.Where(x => x.Block == n).SelectMany(x => x.Enemies).GroupBy(x => x.Enemy).Select(g => g.Sum(x => x.Count) + " " + g.Key).ToList();
            int boxes = m.Boxes.Count(x => x.Block == n);
            about.Text = "Block " + n + " of " + m.Blocks.Count + ": " + b.Map + ".   Enemies: " + (foes.Count == 0 ? "none" : string.Join(", ", foes)) + ".   Boxes: " + boxes + ".\n" +
                "Wheel: zoom.   Drag: move.   Double click: whole map.   Point at a mark to see what it is.";
            if (!seen.ContainsKey(n))
            {
                canvas.Invalidate();
                Seen s;
                try { s = await Task.Run(() => Make(n)); } catch (Exception e) { s = new Seen { Problem = "This map couldn't be drawn: " + e.Message }; }
                if (IsDisposed) { s.Picture?.Dispose(); return; }
                if (seen.ContainsKey(n)) s.Picture?.Dispose(); else seen[n] = s;
            }
            canvas.Invalidate();
        }

        Seen Make(int n)
        {
            var b = m.Blocks[n - 1];
            var s = new Seen();
            string p = data == null ? null : MissionFile.MapPath(data, b.Map, out _);
            var map = p == null ? null : MapData.Load(p);
            if (map == null || map.Tris.Count == 0) { s.Problem = "This PC doesn't have the map " + b.Map + ", so it can't be shown."; return s; }
            var part = MapImage.Frame(map, m, n, out float big);
            float w = part.Width, h = part.Height;
            s.Scale = 1800f / Math.Max(w, h); s.MinX = part.X - 20 / s.Scale; s.MinZ = part.Y - 20 / s.Scale;
            s.Picture = new Bitmap((int)(w * s.Scale) + 40, (int)(h * s.Scale) + 40);
            PointF P(float x, float z) => new PointF((x - s.MinX) * s.Scale, (z - s.MinZ) * s.Scale);
            using (var g = Graphics.FromImage(s.Picture))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var floors = map.Tris.Where(t => t.Floor).ToList();
                bool Huge((MapData.Vector3 A, MapData.Vector3 B, MapData.Vector3 C, bool Floor) t) => Math.Abs(t.A.X - t.B.X) + Math.Abs(t.A.Z - t.B.Z) > big || Math.Abs(t.B.X - t.C.X) + Math.Abs(t.B.Z - t.C.Z) > big || Math.Abs(t.C.X - t.A.X) + Math.Abs(t.C.Z - t.A.Z) > big;
                var small = floors.Where(t => !Huge(t)).ToList();
                if (small.Count >= 8)      // the sea under an island: one dark colour behind it
                {
                    using (var sea = new SolidBrush(Color.FromArgb(16, 26, 46))) foreach (var t in floors.Where(Huge)) g.FillPolygon(sea, new[] { P(t.A.X, t.A.Z), P(t.B.X, t.B.Z), P(t.C.X, t.C.Z) });
                    floors = small;
                }
                float lo = floors.Min(t => Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y))), span = Math.Max(1, floors.Max(t => Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y))) - lo);
                foreach (var t in floors.OrderBy(t => t.A.Y + t.B.Y + t.C.Y))
                {
                    int c = 70 + (int)(Math.Max(0, Math.Min(1, ((t.A.Y + t.B.Y + t.C.Y) / 3 - lo) / span)) * 120);
                    var tri = new[] { P(t.A.X, t.A.Z), P(t.B.X, t.B.Z), P(t.C.X, t.C.Z) };
                    using (var br = new SolidBrush(Color.FromArgb(c / 3, c * 2 / 3, c))) g.FillPolygon(br, tri);
                    using (var pen = new Pen(Color.FromArgb(40, 120, 170, 230), 1)) g.DrawPolygon(pen, tri);
                }
            }
            void Add(float x, float z, int kind, string says) => s.Marks.Add(new Mark { X = x, Z = z, Kind = kind, Says = says });
            foreach (var x in m.Things.Where(x => x.Block == n)) Add(x.X, x.Z, 5, x.Label);
            foreach (var x in m.Models.Where(x => x.Block == n)) Add(x.X, x.Z, 5, x.Label);
            foreach (var x in m.Boxes.Where(x => x.Block == n)) Add(x.X, x.Z, 2, x.Label);
            foreach (var x in m.Keys.Where(x => x.Block == n)) Add(x.X, x.Z, 4, x.Label);
            foreach (var x in m.Fences.Where(x => x.Block == n)) Add(x.X, x.Z, 4, x.Label);
            foreach (var x in m.Doors.Where(x => x.Block == n)) Add(x.X, x.Z, 3, x.Label);
            foreach (var x in m.Enemies.Where(x => x.Block == n)) Add(x.X, x.Z, 1, x.Label);
            Add(b.X, b.Z, 0, "The players start here");
            return s;
        }

        // ---------------- the view
        (float Scale, float X, float Y) View(Seen s)
        {
            float fit = Math.Min((canvas.Width - 20f) / s.Picture.Width, (canvas.Height - 44f) / s.Picture.Height) * zoom;
            return (fit, (canvas.Width - s.Picture.Width * fit) / 2 + move.X, (canvas.Height - 24 - s.Picture.Height * fit) / 2 + move.Y);
        }
        PointF Spot(Seen s, Mark k) { var (f, x, y) = View(s); return new PointF(x + (k.X - s.MinX) * s.Scale * f, y + (k.Z - s.MinZ) * s.Scale * f); }

        void Zoom(float by, Point at)
        {
            if (!seen.TryGetValue(Now, out var s) || s.Picture == null) return;
            float to = Math.Max(.5f, Math.Min(20, zoom * by));
            var (f, x, y) = View(s);
            float k = to / zoom;
            zoom = to;
            var (f2, x2, y2) = View(s);
            move = new PointF(move.X + at.X - (at.X - x) * k - x2, move.Y + at.Y - (at.Y - y) * k - y2);      // the spot under the pointer stays under it
            canvas.Invalidate();
        }

        Mark At(Point p)
        {
            if (!seen.TryGetValue(Now, out var s) || s.Picture == null) return null;
            return s.Marks.Select(k => (k, d: Spot(s, k))).Select(q => (q.k, d: (q.d.X - p.X) * (q.d.X - p.X) + (q.d.Y - p.Y) * (q.d.Y - p.Y))).Where(q => q.d < 100).OrderBy(q => q.d).Select(q => q.k).FirstOrDefault();
        }

        void Draw(Graphics g)
        {
            var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            seen.TryGetValue(Now, out var s);
            using (var br = new SolidBrush(Muted))
                if (s == null || s.Problem != null) { g.DrawString(s?.Problem ?? "Drawing the map...", Font, br, canvas.ClientRectangle, mid); return; }
            g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.SmoothingMode = SmoothingMode.AntiAlias;
            var (f, x, y) = View(s);
            g.DrawImage(s.Picture, x, y, s.Picture.Width * f, s.Picture.Height * f);
            foreach (var k in s.Marks)
            {
                var at = Spot(s, k); float r = k.Kind == 0 ? 7 : k.Kind == 1 ? 6 : 4.5f;
                using (var br = new SolidBrush(Kinds[k.Kind].Colour)) g.FillEllipse(br, at.X - r, at.Y - r, 2 * r, 2 * r);
                using (var pen = new Pen(k == over ? Color.White : Color.FromArgb(160, 0, 0, 0), k == over ? 2.5f : 1.2f)) g.DrawEllipse(pen, at.X - r, at.Y - r, 2 * r, 2 * r);
            }
            float lx = 12;
            using (var fore = new SolidBrush(Fore))
            using (var bar = new SolidBrush(Color.FromArgb(170, 10, 12, 20)))
            {
                g.FillRectangle(bar, 0, canvas.Height - 24, canvas.Width, 24);
                foreach (var (name, col) in Kinds)
                {
                    using (var br = new SolidBrush(col)) g.FillEllipse(br, lx, canvas.Height - 17, 9, 9);
                    g.DrawString(name, Font, fore, lx + 13, canvas.Height - 21); lx += 24 + g.MeasureString(name, Font).Width;
                }
                if (over != null)
                {
                    var at = Spot(s, over); var size = g.MeasureString(over.Says, Font, 380);
                    var box = new RectangleF(Math.Max(4, Math.Min(canvas.Width - size.Width - 14, at.X + 12)), Math.Max(4, at.Y - size.Height - 14), size.Width + 10, size.Height + 6);
                    using (var tip = new SolidBrush(Color.FromArgb(235, 40, 42, 54))) g.FillRectangle(tip, box);
                    g.DrawString(over.Says, Font, fore, new RectangleF(box.X + 5, box.Y + 3, size.Width + 2, size.Height + 2));
                }
            }
        }

        /// <summary>Draws the window to a picture, for checking (--view-map).</summary>
        public void Shot(string path, int block)
        {
            if (block > 0 && block <= blocks.Items.Count) blocks.SelectedIndex = block - 1;
            for (int i = 0; i < 200 && !seen.ContainsKey(Now); i++) { System.Threading.Thread.Sleep(50); Application.DoEvents(); }
            if (seen.TryGetValue(Now, out var s)) over = s.Marks.FirstOrDefault(k => k.Kind == 1);
            Application.DoEvents();
            using (var b = new Bitmap(ClientSize.Width, ClientSize.Height)) { DrawToBitmap(b, new Rectangle(Point.Empty, ClientSize)); b.Save(path); }
        }
    }
}
