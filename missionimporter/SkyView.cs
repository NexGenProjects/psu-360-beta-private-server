using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MissionImporter
{
    /// <summary>
    /// The 2D sky view: a block's map from above, its player spawn, enemy groups (with their wake and walk circles), boxes, doors, warps and NPCs.
    /// Left click places what the tool bar picked (or picks and drags a thing in Select; Laser fence: press at one end, drag, let go at the other);
    /// right drag or the middle button moves the view; the wheel zooms.
    /// </summary>
    public sealed class SkyView : Control
    {
        public MapData Map;
        public Mission Mission;
        public int BlockNumber = 1;          // 0 = a lobby (the counter and NPCs)
        public string LobbyPlace;
        /// <summary>The Lobby editor's lobby (a place id), or null in the Mission editor.</summary>
        public string LobbyEdit;
        public string Tool = "select";
        public bool ShowRoute = true;
        public object Selected;
        public event Action<float, float, float> Placed;      // x, y, z on the floor
        public event Action<object> Picked;
        public event Action Moved;
        /// <summary>A laser fence drawn with the Laser fence tool: post A (pressed) and post B (let go), each on the floor.</summary>
        public event Action<float, float, float, float, float, float> FenceDrawn;
        PointF? fenceFrom;       // world x, z where a Laser fence drag started
        Point fenceTo;

        float cx, cz, zoom = 0.5f;
        Point last;
        bool panning, dragging;

        readonly Button zoomIn = new Button { Text = "+", Size = new Size(34, 34), Font = new Font("Segoe UI", 13f, FontStyle.Bold), TabStop = false, Cursor = Cursors.Hand };
        readonly Button zoomOut = new Button { Text = "-", Size = new Size(34, 34), Font = new Font("Segoe UI", 13f, FontStyle.Bold), TabStop = false, Cursor = Cursors.Hand };

        public SkyView()
        {
            DoubleBuffered = true;
            BackColor = Color.FromArgb(18, 20, 26);
            SetStyle(ControlStyles.Selectable, true);
            // creator 2026-11-21: + and - at the bottom right corner zoom in and out (round the middle of the view)
            foreach (var b in new[] { zoomIn, zoomOut }) { b.BackColor = Color.FromArgb(235, 235, 240); b.UseVisualStyleBackColor = false; Controls.Add(b); }
            new ToolTip().SetToolTip(zoomIn, "Zoom in");
            new ToolTip().SetToolTip(zoomOut, "Zoom out");
            zoomIn.Click += (s, e) => ZoomBy(1.25f);
            zoomOut.Click += (s, e) => ZoomBy(1 / 1.25f);
            PlaceZoomButtons();
        }

        public void ZoomBy(float f) { zoom = Math.Max(0.02f, Math.Min(20f, zoom * f)); Invalidate(); }

        void PlaceZoomButtons()
        {
            zoomOut.Location = new Point(Width - zoomOut.Width - 10, Height - zoomOut.Height - 28);
            zoomIn.Location = new Point(zoomOut.Left, zoomOut.Top - zoomIn.Height - 4);
        }

        public void Fit()
        {
            if (Map == null || Map.MinX == float.MaxValue) return;
            cx = (Map.MinX + Map.MaxX) / 2; cz = (Map.MinZ + Map.MaxZ) / 2;
            zoom = Math.Min(Width / Math.Max(1, Map.MaxX - Map.MinX), Height / Math.Max(1, Map.MaxZ - Map.MinZ)) * 0.92f;
            Invalidate();
        }

        public void CenterOn(float x, float z) { cx = x; cz = z; Invalidate(); }

        PointF Screen(float x, float z) => new PointF(Width / 2f + (x - cx) * zoom, Height / 2f + (z - cz) * zoom);
        (float X, float Z) World(Point p) => (cx + (p.X - Width / 2f) / zoom, cz + (p.Y - Height / 2f) / zoom);

        IEnumerable<Placed> Things()
        {
            if (LobbyEdit != null) { foreach (var t in LobbyData.In(LobbyEdit)) yield return t; yield break; }
            if (Mission == null) yield break;
            if (BlockNumber > 0)
            {
                foreach (var g in Mission.Enemies.Where(x => x.Block == BlockNumber)) yield return g;
                foreach (var b in Mission.Boxes.Where(x => x.Block == BlockNumber)) yield return b;
                foreach (var d in Mission.Doors.Where(x => x.Block == BlockNumber)) yield return d;
                foreach (var k in Mission.Keys.Where(x => x.Block == BlockNumber)) yield return k;
                foreach (var f in Mission.Fences.Where(x => x.Block == BlockNumber)) { yield return f; yield return f.Terminal; }
                foreach (var t in Mission.Things.Where(x => x.Block == BlockNumber)) yield return t;
            }
            else foreach (var n in Mission.Npcs.Where(x => x.Place == LobbyPlace)) yield return n;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (Map == null) { TextOut(g, "Pick a block (or a map) to see it from above.", 12, 12); return; }
            if (Map.Tris.Count == 0) { TextOut(g, Map.File + ": " + (Map.Problem.Length > 0 ? Map.Problem : "nothing to draw"), 12, 12); return; }
            var bmp = Map.Sky(out float s, out float ox, out float oz);
            var tl = Screen(ox, oz);
            g.InterpolationMode = zoom > s * 1.5f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
            g.DrawImage(bmp, tl.X, tl.Y, bmp.Width / s * zoom, bmp.Height / s * zoom);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (ShowRoute)
                using (var rb = new SolidBrush(Color.FromArgb(110, 255, 255, 255)))
                    foreach (var n in Map.Route) { var p = Screen(n.X, n.Z); g.FillEllipse(rb, p.X - 1.5f, p.Y - 1.5f, 3, 3); }

            if (Mission != null && BlockNumber > 0 && BlockNumber <= Mission.Blocks.Count)
            {
                var b = Mission.Blocks[BlockNumber - 1];
                if (!(b.X == 0 && b.Y == 0 && b.Z == 0 && b.SpawnFrom.StartsWith("not found")))
                    Marker(g, b.X, b.Z, b.Facing, Color.FromArgb(80, 220, 255), "Player spawn", b == Selected, 9);
            }
            if (Mission != null && BlockNumber == 0 && Mission.NewCounter.Use && Mission.NewCounter.Place == LobbyPlace)
                Marker(g, Mission.NewCounter.X, Mission.NewCounter.Z, Mission.NewCounter.Facing, Color.FromArgb(255, 160, 60), "Counter " + Mission.NewCounter.Number, Selected == Mission.NewCounter, 9);

            foreach (var t in Things())
            {
                bool sel = t == Selected;
                switch (t)
                {
                    case EnemyGroup eg:
                        var c = Screen(eg.X, eg.Z);
                        using (var wake = new Pen(Color.FromArgb(150, 255, 80, 80), 1.5f) { DashStyle = DashStyle.Dash })
                            g.DrawEllipse(wake, c.X - eg.Wake * zoom, c.Y - eg.Wake * zoom, eg.Wake * 2 * zoom, eg.Wake * 2 * zoom);
                        using (var walk = new Pen(Color.FromArgb(110, 255, 200, 80), 1f))
                            g.DrawEllipse(walk, c.X - eg.Walk * zoom, c.Y - eg.Walk * zoom, eg.Walk * 2 * zoom, eg.Walk * 2 * zoom);
                        Marker(g, eg.X, eg.Z, eg.Facing, Color.FromArgb(240, 70, 70), eg.Id + " (" + eg.Enemies.Sum(x => x.Count) + (eg.Sequencing ? ", one at a time" : "") + ")" + (eg.FromBox.Length > 0 ? " from box " + eg.FromBox : ""), sel, 8);
                        var from = Mission.Boxes.FirstOrDefault(b => b.Block == eg.Block && b.Id == eg.FromBox);
                        if (from != null) using (var pen = new Pen(Color.FromArgb(200, 240, 70, 70), 1.5f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, Screen(from.X, from.Z), c);
                        break;
                    case BoxSpot bx:
                        var p = Screen(bx.X, bx.Z);
                        using (var br = new SolidBrush(Color.FromArgb(230, 190, 80))) g.FillRectangle(br, p.X - 5, p.Y - 5, 10, 10);
                        if (sel) g.DrawRectangle(Pens.White, p.X - 7, p.Y - 7, 14, 14);
                        if (zoom > 0.6f) TextOut(g, bx.Id, p.X + 7, p.Y - 7, 7.5f);
                        break;
                    case DoorSpot d:
                        var col = d.Kind == "next" ? Color.FromArgb(90, 230, 120) : d.Kind == "back" ? Color.FromArgb(150, 200, 150) : d.Kind == "end" ? Color.FromArgb(80, 255, 200)
                            : d.Kind == "start" ? Color.FromArgb(200, 200, 90) : d.Kind == "warp" ? Color.FromArgb(240, 220, 60) : Color.FromArgb(200, 140, 255);
                        Marker(g, d.X, d.Z, d.Facing, col, d.Label, sel, 8, square: true);
                        if (d.Kind == "warp" && !(d.ArriveX == 0 && d.ArriveZ == 0))
                        {
                            var a = Screen(d.ArriveX, d.ArriveZ); var f = Screen(d.X, d.Z);
                            using (var pen = new Pen(col, 1.5f) { CustomEndCap = new AdjustableArrowCap(4, 5) }) g.DrawLine(pen, f, a);
                        }
                        break;
                    case KeySpot k:
                        var kc = k.Number == 0 ? Color.FromArgb(255, 70, 70) : k.Number == 1 ? Color.FromArgb(80, 160, 255) : Color.FromArgb(255, 220, 60);
                        var kp = Screen(k.X, k.Z);
                        using (var br = new SolidBrush(kc)) g.FillPolygon(br, new[] { new PointF(kp.X, kp.Y - 9), new PointF(kp.X + 7, kp.Y), new PointF(kp.X, kp.Y + 9), new PointF(kp.X - 7, kp.Y) });
                        if (sel) using (var pen = new Pen(Color.White, 2)) g.DrawEllipse(pen, kp.X - 12, kp.Y - 12, 24, 24);
                        TextOut(g, k.Label, kp.X + 10, kp.Y - 7, 8f);
                        Placed link = k.Appears == KeyAppears.WhenItsFightIsDefeated ? (Placed)Mission.Enemies.FirstOrDefault(o => o.Block == k.Block && o.Id == k.Fight)
                            : k.Appears == KeyAppears.WhenItsBoxBreaks ? Mission.Boxes.FirstOrDefault(o => o.Block == k.Block && o.Id == k.Box) : null;
                        if (link != null) using (var pen = new Pen(kc, 1.5f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, Screen(link.X, link.Z), kp);
                        foreach (var d in Mission.Doors.Where(o => o.Block == k.Block && o.Kind == "door" && o.OpensWithKey == k.Number))
                            using (var pen = new Pen(kc, 1f) { DashStyle = DashStyle.Dash }) g.DrawLine(pen, kp, Screen(d.X, d.Z));
                        foreach (var f in Mission.Fences.Where(o => o.Block == k.Block && o.OpensWithKey == k.Number))
                            using (var pen = new Pen(kc, 1f) { DashStyle = DashStyle.Dash }) g.DrawLine(pen, kp, Screen(f.Terminal.X, f.Terminal.Z));
                        break;
                    case Npc n:
                        Marker(g, n.X, n.Z, n.Facing, Color.FromArgb(255, 130, 200), "NPC " + n.Model, sel, 8);
                        break;
                    case LobbyNpc ln:
                        Marker(g, ln.X, ln.Z, ln.Facing, Color.FromArgb(255, 130, 200), ln.Label, sel, 8);
                        break;
                    case LobbyCounter lc:
                        Marker(g, lc.X, lc.Z, lc.Facing, Color.FromArgb(255, 160, 60), lc.Label, sel, 9, square: true);
                        break;
                    case ServerCounter sc:
                        Marker(g, sc.X, sc.Z, sc.Facing, Color.FromArgb(230, 120, 40), sc.Label, sel, 9, square: true);
                        break;
                    case ShopClerk ck:
                        Marker(g, ck.X, ck.Z, ck.Facing, Color.FromArgb(90, 200, 255), ck.Label, sel, 8);
                        break;
                    case WarpExit we:
                        {
                            var wc = Screen(we.X, we.Z);
                            using (var pen = new Pen(Color.FromArgb(200, 255, 220, 60), 2f) { DashStyle = DashStyle.Dash })
                                g.DrawEllipse(pen, wc.X - we.Radius * zoom, wc.Y - we.Radius * zoom, we.Radius * 2 * zoom, we.Radius * 2 * zoom);
                            Marker(g, we.X, we.Z, 0, Color.FromArgb(255, 220, 60), we.Label, sel, 7, square: true);
                            if (we.Arrival.Place == we.Place) using (var pen = new Pen(Color.FromArgb(160, 120, 255, 120), 1.5f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, wc, Screen(we.Arrival.X, we.Arrival.Z));
                        }
                        break;
                    case WarpArrival wa:
                        Marker(g, wa.X, wa.Z, wa.Facing, Color.FromArgb(120, 255, 120), wa.Label, sel, 7);
                        break;
                    case TransporterCube tc:
                        Marker(g, tc.X, tc.Z, tc.Facing, Color.FromArgb(60, 220, 200), tc.Label, sel, 8, square: true);
                        break;
                    case GrinderStation gs:
                        {
                            Marker(g, gs.X, gs.Z, gs.Facing, Color.FromArgb(190, 120, 255), gs.Label, sel, 8);
                            double ga = gs.Facing * Math.PI / 180;       // its counter, 30 in front
                            var gp = Screen(gs.X + 30 * (float)Math.Sin(ga), gs.Z + 30 * (float)Math.Cos(ga));
                            using (var br = new SolidBrush(Color.FromArgb(150, 190, 120, 255))) g.FillRectangle(br, gp.X - 6, gp.Y - 3, 12, 6);
                        }
                        break;
                    case MissionMark mm:
                        Marker(g, mm.X, mm.Z, mm.Facing, Color.FromArgb(150, 150, 150), mm.Label, sel, 7, square: mm.What.StartsWith("Counter"));
                        break;
                    case FenceSpot fs:
                        {
                            var a = Screen(fs.X, fs.Z); var b = Screen(fs.EndX, fs.EndZ);
                            using (var glow = new Pen(Color.FromArgb(90, 255, 40, 40), 7f)) g.DrawLine(glow, a, b);
                            using (var beam = new Pen(Color.FromArgb(255, 90, 90), 2f)) g.DrawLine(beam, a, b);
                            foreach (var post in new[] { a, b }) { g.FillRectangle(Brushes.Gainsboro, post.X - 4, post.Y - 4, 8, 8); g.DrawRectangle(Pens.Black, post.X - 4, post.Y - 4, 8, 8); }
                            if (sel || Selected == fs.End || Selected == fs.Terminal) using (var pen = new Pen(Color.White, 2)) { g.DrawEllipse(pen, a.X - 9, a.Y - 9, 18, 18); g.DrawEllipse(pen, b.X - 9, b.Y - 9, 18, 18); }
                            TextOut(g, fs.Label, (a.X + b.X) / 2 + 6, (a.Y + b.Y) / 2 + 4, 8f);
                            var fc = fs.OpensWithKey == 0 ? Color.FromArgb(255, 70, 70) : fs.OpensWithKey == 1 ? Color.FromArgb(80, 160, 255) : Color.FromArgb(255, 220, 60);
                            using (var pen = new Pen(fc, 1.5f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, Screen(fs.Terminal.X, fs.Terminal.Z), new PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2));
                        }
                        break;
                    case TerminalSpot ts:
                        Marker(g, ts.X, ts.Z, ts.Facing, Color.FromArgb(120, 220, 255), ts.Label, sel, 7, square: true);
                        break;
                    case ThingSpot th:
                        var thc = th.Kind == "checkpoint" ? Color.FromArgb(255, 160, 40) : th.Kind == "heal" ? Color.FromArgb(90, 230, 120) : th.Kind == "pp" ? Color.FromArgb(90, 200, 255) : Color.FromArgb(150, 200, 120);
                        Marker(g, th.X, th.Z, th.Facing, thc, th.Label, sel, th.Kind == "scenery" ? 5 : 7, square: th.Kind != "scenery");
                        break;
                }
            }
            if (fenceFrom is PointF ff)
            {
                var a = Screen(ff.X, ff.Y);
                using (var pen = new Pen(Color.FromArgb(255, 90, 90), 2f) { DashStyle = DashStyle.Dash }) g.DrawLine(pen, a, fenceTo);
                TextOut(g, "let go where the fence ends", fenceTo.X + 8, fenceTo.Y - 7, 8f);
            }
            TextOut(g, Map.File + "   " + (LobbyEdit != null ? "lobby " + LobbyEdit : BlockNumber > 0 ? "block " + BlockNumber : "lobby " + LobbyPlace) + "   tool: " + Tool + "   (+X right, +Z down)", 8, Height - 20, 8.5f);
        }

        void Marker(Graphics g, float x, float z, float facing, Color col, string label, bool sel, float r, bool square = false)
        {
            var p = Screen(x, z);
            using (var b = new SolidBrush(col))
            {
                if (square) g.FillRectangle(b, p.X - r, p.Y - r, r * 2, r * 2); else g.FillEllipse(b, p.X - r, p.Y - r, r * 2, r * 2);
            }
            double a = facing * Math.PI / 180;
            using (var pen = new Pen(Color.Black, 2)) g.DrawLine(pen, p.X, p.Y, p.X + (float)Math.Sin(a) * r * 1.6f, p.Y + (float)Math.Cos(a) * r * 1.6f);
            if (sel) using (var pen = new Pen(Color.White, 2)) g.DrawEllipse(pen, p.X - r - 3, p.Y - r - 3, r * 2 + 6, r * 2 + 6);
            TextOut(g, label, p.X + r + 3, p.Y - 7, 8f);
        }

        static void TextOut(Graphics g, string s, float x, float y, float size = 9.5f)
        {
            using (var f = new Font("Segoe UI", size))
            {
                g.DrawString(s, f, Brushes.Black, x + 1, y + 1);
                g.DrawString(s, f, Brushes.White, x, y);
            }
        }

        object HitTest(Point p)
        {
            object best = null; float bestD = 14;
            void Try(object o, float x, float z)
            {
                var s = Screen(x, z);
                float d = (float)Math.Sqrt((s.X - p.X) * (s.X - p.X) + (s.Y - p.Y) * (s.Y - p.Y));
                if (d < bestD) { bestD = d; best = o; }
            }
            foreach (var t in Things()) Try(t, t.X, t.Z);
            if (Mission != null && BlockNumber > 0) foreach (var f in Mission.Fences.Where(x => x.Block == BlockNumber)) Try(f.End, f.EndX, f.EndZ);
            if (Mission != null && BlockNumber > 0 && BlockNumber <= Mission.Blocks.Count) { var b = Mission.Blocks[BlockNumber - 1]; Try(b, b.X, b.Z); }
            if (Mission != null && BlockNumber == 0 && Mission.NewCounter.Use && Mission.NewCounter.Place == LobbyPlace) Try(Mission.NewCounter, Mission.NewCounter.X, Mission.NewCounter.Z);
            return best;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            last = e.Location;
            if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle) { panning = true; return; }
            if (e.Button != MouseButtons.Left || Map == null) return;
            if (Tool == "select")
            {
                Selected = HitTest(e.Location);
                dragging = Selected != null && !(Selected is LobbyThing lt && lt.Fixed);       // a mission's own counter or NPC moves in the Mission editor
                Picked?.Invoke(Selected);
                Invalidate();
                return;
            }
            var w = World(e.Location);
            if (Tool == "fence") { fenceFrom = new PointF(w.X, w.Z); fenceTo = e.Location; Invalidate(); return; }      // drag to post B
            float? near = Mission != null && BlockNumber > 0 && BlockNumber <= Mission.Blocks.Count ? Mission.Blocks[BlockNumber - 1].Y : (float?)null;
            float y = Map.Ground(w.X, w.Z, near) ?? near ?? 0;

            Placed?.Invoke(w.X, y, w.Z);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (panning) { cx -= (e.X - last.X) / zoom; cz -= (e.Y - last.Y) / zoom; last = e.Location; Invalidate(); return; }
            if (fenceFrom != null) { fenceTo = e.Location; Invalidate(); return; }
            if (dragging && Selected != null && Map != null)
            {
                var w = World(e.Location);
                switch (Selected)
                {
                    case Placed p: p.X = w.X; p.Z = w.Z; p.Y = Map.Ground(w.X, w.Z, p.Y) ?? p.Y; break;
                    case Block b: b.X = w.X; b.Z = w.Z; b.Y = Map.Ground(w.X, w.Z, b.Y) ?? b.Y; b.SpawnFrom = "set on the sky view"; break;
                    case NewCounter c: c.X = w.X; c.Z = w.Z; c.Y = Map.Ground(w.X, w.Z, c.Y) ?? c.Y; break;
                    case FenceEnd fe: fe.Fence.EndX = w.X; fe.Fence.EndZ = w.Z; fe.Fence.EndY = Map.Ground(w.X, w.Z, fe.Fence.EndY) ?? fe.Fence.EndY; break;
                }
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging) Moved?.Invoke();
            if (fenceFrom is PointF ff && Map != null)
            {
                fenceFrom = null;
                var w = World(e.Location);
                float? near = Mission != null && BlockNumber > 0 && BlockNumber <= Mission.Blocks.Count ? Mission.Blocks[BlockNumber - 1].Y : (float?)null;
                float ya = Map.Ground(ff.X, ff.Y, near) ?? near ?? 0, yb = Map.Ground(w.X, w.Z, ya) ?? ya;
                FenceDrawn?.Invoke(ff.X, ya, ff.Y, w.X, yb, w.Z);
                Invalidate();
            }
            panning = dragging = false;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var before = World(e.Location);
            zoom = Math.Max(0.02f, Math.Min(20f, zoom * (e.Delta > 0 ? 1.2f : 1 / 1.2f)));
            var after = World(e.Location);
            cx += before.X - after.X; cz += before.Z - after.Z;
            Invalidate();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceZoomButtons(); Invalidate(); }
    }
}
