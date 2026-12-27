using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MissionImporter.Sharing
{
    /// <summary>Five stars drawn, filled up to a value (added 2026-12-26).</summary>
    static class StarArt
    {
        public static readonly Color On = Color.FromArgb(250, 198, 72), Off = Color.FromArgb(72, 74, 92), Hot = Color.FromArgb(255, 226, 150);

        static PointF[] Star(float x, float y, float size)
        {
            var p = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5, r = size / 2 * (i % 2 == 0 ? 1 : .42);
                p[i] = new PointF((float)(x + size / 2 + r * Math.Cos(a)), (float)(y + size * .53 + r * Math.Sin(a)));
            }
            return p;
        }

        public static int WidthOf(int size, int gap = 2) => 5 * size + 4 * gap;

        public static void Draw(Graphics g, int x, int y, int size, double value, Color on, int gap = 2)
        {
            var was = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var full = new SolidBrush(on)) using (var none = new SolidBrush(Off))
                for (int i = 0; i < 5; i++)
                {
                    float at = x + i * (size + gap), part = (float)Math.Max(0, Math.Min(1, value - i));
                    var star = Star(at, y, size);
                    g.FillPolygon(none, star);
                    if (part <= 0) continue;
                    var state = g.Save();
                    g.SetClip(new RectangleF(at, y - 1, size * part + (part >= 1 ? 1 : 0), size + 2), CombineMode.Intersect);
                    g.FillPolygon(full, star);
                    g.Restore(state);
                }
            g.SmoothingMode = was;
        }
    }

    /// <summary>The stars a player clicks to rate a mission; by keyboard 1 to 5, or the arrows and Enter (added 2026-12-26).</summary>
    sealed class StarBar : Control
    {
        const int Star = 30, Gap = 6;
        int value, hot;
        public event Action<int> Picked = n => { };
        public int Value { get => value; set { if (this.value != value) { this.value = value; Invalidate(); } } }

        public StarBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            Size = new Size(StarArt.WidthOf(Star, Gap) + 8, Star + 8); TabStop = true; Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.Slider; AccessibleName = "Your rating, 1 to 5 stars";
        }

        int At(int x) => Math.Max(1, Math.Min(5, (x - 4) / (Star + Gap) + 1));
        void Heat(int n) { if (hot != n) { hot = n; Invalidate(); } }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Heat(At(e.X)); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Heat(0); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { Focus(); Picked(At(e.X)); } }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Heat(0); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); hot = 0; Invalidate(); }
        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || k == Keys.Enter || base.IsInputKey(k);
        public static int Digit(Keys k) => k >= Keys.D1 && k <= Keys.D5 ? k - Keys.D0 : k >= Keys.NumPad1 && k <= Keys.NumPad5 ? k - Keys.NumPad0 : 0;

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int n = Digit(e.KeyCode);
            if (e.Modifiers != Keys.None) return;
            if (n > 0) Picked(n);
            else if (e.KeyCode == Keys.Right) Heat(Math.Min(5, (hot > 0 ? hot : value) + 1));
            else if (e.KeyCode == Keys.Left) Heat(Math.Max(1, (hot > 0 ? hot : value) - 1));
            else if ((e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) && hot > 0) Picked(hot);
            else return;
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            StarArt.Draw(e.Graphics, 4, 4, Star, Enabled ? hot > 0 ? hot : value : 0, hot > 0 ? StarArt.Hot : StarArt.On, Gap);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle, Color.White, BackColor);
        }
    }

    /// <summary>
    /// The right side of Mission Explorer Online (added 2026-12-26): the selected mission's stars and downloads, how the stars are spread, which
    /// version they were for, the newest ratings by players who show their name, and the stars to click.
    /// </summary>
    sealed class RatingPanel : Panel
    {
        static readonly Color Bg = Color.FromArgb(30, 31, 38), Text1 = Color.FromArgb(228, 228, 236), Muted = Color.FromArgb(150, 152, 168), Info = Color.FromArgb(120, 180, 250);
        readonly Label name, by, line, versions, fresh, yours, hint, names;
        readonly Paper stars, spread;
        readonly TableLayoutPanel rows = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, BackColor = Bg };
        readonly LinkLabel back, what;
        public readonly StarBar Bar = new StarBar { BackColor = Bg, Margin = new Padding(0, 2, 0, 2) };
        public event Action TakeBack = () => { }, Choices = () => { };
        Votes.Tally tally = new Votes.Tally();

        sealed class Paper : Control
        {
            public Action<Graphics, Size> Draw;
            public Paper() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); TabStop = false; }
            protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(BackColor); e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; Draw?.Invoke(e.Graphics, ClientSize); }
        }

        public RatingPanel()
        {
            Dock = DockStyle.Right; Width = 272; AutoScroll = true; BackColor = Bg; ForeColor = Text1; Padding = new Padding(12, 8, 4, 8);
            Label L(Color c, Font f = null, int below = 4) { var l = new Label { AutoSize = true, ForeColor = c, UseMnemonic = false, Margin = new Padding(0, 0, 0, below) }; if (f != null) l.Font = f; rows.Controls.Add(l); return l; }
            name = L(Text1, new Font("Segoe UI", 11f, FontStyle.Bold), 0);
            by = L(Muted, null, 8);
            stars = new Paper { BackColor = Bg, Size = new Size(200, 26), Margin = new Padding(0) }; rows.Controls.Add(stars);
            stars.Draw = (g, s) =>
            {
                StarArt.Draw(g, 0, 1, 22, tally.Average, StarArt.On, 3);
                if (tally.Count > 0) using (var f = new Font("Segoe UI", 12f, FontStyle.Bold)) TextRenderer.DrawText(g, tally.Average.ToString("0.0"), f, new Point(StarArt.WidthOf(22, 3) + 8, 1), Text1);
            };
            line = L(Text1, null, 8);
            yours = L(Text1, new Font("Segoe UI", 9.5f, FontStyle.Bold), 0); yours.Margin = new Padding(0, 6, 0, 0); yours.Text = "Your rating";
            rows.Controls.Add(Bar);
            hint = L(Muted);
            LinkLabel K(string t, Action a) { var l = new LinkLabel { Text = t, AutoSize = true, LinkColor = Info, ActiveLinkColor = Text1, Margin = new Padding(0, 0, 0, 4) }; l.LinkClicked += (s, e) => a(); rows.Controls.Add(l); return l; }
            back = K("Take my rating back", () => TakeBack());
            spread = new Paper { BackColor = Bg, Size = new Size(230, 5 * 17 + 4), Margin = new Padding(0, 0, 0, 4) }; rows.Controls.Add(spread);
            spread.Draw = (g, s) =>
            {
                int most = Math.Max(1, tally.Spread.Max()), left = 26, right = 38;
                using (var none = new SolidBrush(Color.FromArgb(44, 46, 58))) using (var on = new SolidBrush(StarArt.On))
                    for (int i = 0; i < 5; i++)
                    {
                        int n = tally.Spread[4 - i], y = i * 17, w = s.Width - left - right;
                        TextRenderer.DrawText(g, (5 - i).ToString(), Font, new Point(0, y), Muted);
                        StarArt.Draw(g, 11, y + 2, 11, 1, StarArt.On);      // one star of the row; the others lie under the bar's ground
                        g.FillRectangle(new SolidBrush(Bg), 23, y, s.Width - 23, 17);
                        g.FillRectangle(none, left, y + 4, w, 9);
                        if (n > 0) g.FillRectangle(on, left, y + 4, Math.Max(2, w * n / most), 9);
                        TextRenderer.DrawText(g, n.ToString(), Font, new Rectangle(s.Width - right, y, right, 16), n > 0 ? Text1 : Muted, TextFormatFlags.Right);
                    }
            };
            versions = L(Muted); fresh = L(Muted);
            what = K("What others see of me...", () => Choices());
            names = L(Muted); names.Margin = new Padding(0, 6, 0, 0);
            Bar.Picked += n => Picked(n);
            int row = 0; foreach (Control c in rows.Controls.Cast<Control>().ToList()) { rows.RowStyles.Add(new RowStyle(SizeType.AutoSize)); rows.SetCellPosition(c, new TableLayoutPanelCellPosition(0, row++)); }      // fixed rows: hiding one must not shuffle the others
            rows.RowCount = row; Controls.Add(rows);
            Fit();
            Show(null, null, false, null, null);
        }
        public event Action<int> Picked = n => { };

        protected override void OnClientSizeChanged(EventArgs e) { base.OnClientSizeChanged(e); Fit(); }
        void Fit()
        {
            if (what == null) return;
            int w = Math.Max(120, Width - Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 6);
            foreach (Control c in rows.Controls) if (c is Label) c.MaximumSize = new Size(w, 0);
            spread.Width = w; stars.Width = w;
        }

        static void Say(Label l, string t) { if (l.Text != t) l.Text = t; l.Visible = t.Length > 0; }
        public static string Many(int n, string one, bool full = false) => n + (full ? "+" : "") + " " + one + (n == 1 && !full ? "" : "s");

        /// <summary>Shows a mission's numbers. whyNot: why the player can't rate it, null when they can. standing: what a voter's name is to this PC.</summary>
        public void Show(SharedPack p, Votes.Tally t, bool setUp, string whyNot, Func<Vote, bool> clash)
        {
            rows.SuspendLayout();
            tally = t ?? new Votes.Tally();
            bool any = p != null;
            Say(name, any ? p.Manifest.name : "Stars and downloads");
            Say(by, any ? "by " + p.Creator + (DateTime.TryParse(p.Manifest.created, out var at) ? ", shared " + at.ToString("yyyy-MM-dd") : "") : "Pick a mission to see what players think of it, and to rate it.");
            stars.Visible = spread.Visible = yours.Visible = Bar.Visible = any;
            Say(line, !any ? "" : (tally.Count == 0 ? "Not rated yet" : "from " + Many(tally.Count, "rating", tally.Full)) + "\n" + Many(tally.Downloads, "download", tally.Full));
            int here = any ? tally.Rated.Count(v => v.Version == p.Id) : 0;
            Say(versions, tally.Count == 0 || here == tally.Count ? "" : here == 0 ? "All of them for other versions of it." : here + " for this version, " + (tally.Count - here) + " for other versions.");
            Say(fresh, tally.NewVoters < 5 ? "" : (tally.NewVoters == tally.Count ? "All" : tally.NewVoters.ToString()) + " of them from players this editor didn't know two weeks ago.");
            bool can = any && whyNot == null;
            if (Bar.Enabled != can) Bar.Enabled = can;
            int own = tally.Mine?.Stars ?? 0;
            Bar.Value = own;
            Say(hint, !any ? "" : whyNot ?? (own > 0 ? "Click other stars to change it." + (tally.Mine.Version != p.Id ? " You rated another version." : "") : "Played it? Click the stars, or press 1 to 5."));
            back.Visible = can && own > 0;
            var said = tally.Rated.Where(v => v.Name != null).Take(8).ToList();
            Say(names, said.Count == 0 ? "" : "Newest ratings with a name\n" + string.Join("\n", said.Select(v => v.Stars + (v.Stars == 1 ? " star, " : " stars, ") + v.Name + (clash != null && clash(v) ? " (another key used this name)" : "") + ", " + v.At.ToLocalTime().ToString("yyyy-MM-dd"))));
            stars.Invalidate(); spread.Invalidate();
            rows.ResumeLayout();
        }
    }

    /// <summary>
    /// What a rating tells others, asked once, before the first one is signed, and changeable later (added 2026-12-26). OK: the choices count.
    /// </summary>
    sealed class RatingAsk : Form
    {
        readonly CheckBox count = new CheckBox { Text = "Count me in the downloads of missions I get", AutoSize = true }, name = new CheckBox { AutoSize = true, UseMnemonic = false };
        public bool CountMe => count.Checked;
        public bool ShowName => name.Checked;

        public RatingAsk(string profile, bool countMe, bool showName, bool first)
        {
            var bg = Color.FromArgb(24, 25, 31); var fore = Color.FromArgb(228, 228, 236);
            Text = "Stars and downloads"; ClientSize = new Size(500, 318); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; BackColor = bg; ForeColor = fore; Font = new Font("Segoe UI", 9f);
            count.Checked = countMe; name.Checked = showName; name.Text = "Show my profile name (" + profile + ") beside my stars";
            var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16, 14, 16, 0) };
            void Line(string t, Color c) => body.Controls.Add(new Label { Text = t, AutoSize = true, MaximumSize = new Size(464, 0), ForeColor = c, UseMnemonic = false, Margin = new Padding(0, 0, 0, 10) });
            Line("Players pick missions by their stars and by how many others got them. Your part travels from Level Editor to Level Editor, signed with your profile's key so nobody can change it.", fore);
            body.Controls.Add(count); name.Margin = new Padding(3, 3, 3, 12); body.Controls.Add(name);
            Line("Others can see: the mission and its version, your stars, the date, your public key, and your profile name if you tick it. Nothing else is in it.", fore);
            Line("Good to know: your key is also on missions you share. If you share some, a player who looks closely can tell the ratings are yours, with the name shown or not. " +
                "Copies are on other players' PCs, so a rating can be changed or taken back, but not wiped everywhere at once.", Color.FromArgb(150, 152, 168));
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
            Button B(string t, DialogResult r)
            {
                var b = new Button { Text = t, AutoSize = true, Height = 28, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(48, 50, 62), ForeColor = fore, DialogResult = r, Margin = new Padding(0, 0, 8, 0) };
                b.FlatAppearance.BorderColor = Color.FromArgb(80, 82, 100); bottom.Controls.Add(b); return b;
            }
            CancelButton = B(first ? "Not now" : "Cancel", DialogResult.Cancel);
            AcceptButton = B("OK", DialogResult.OK);
            Controls.Add(body); Controls.Add(bottom);
        }
    }
}
