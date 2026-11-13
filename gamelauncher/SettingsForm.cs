using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using GameLauncher.Generated;

namespace GameLauncher
{
    /// <summary>The gear: one tab per sheet tab. A choice or slider starts at "As it is now" (the launcher leaves it alone).</summary>
    public sealed class SettingsForm : Form
    {
        const string AsIs = "As it is now";
        readonly Store store;
        readonly Dictionary<string, Func<string>> readers = new Dictionary<string, Func<string>>();

        public SettingsForm(Store s)
        {
            store = s;
            Text = "Settings";
            ClientSize = new Size(900, 640);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = MainForm.Back;
            ForeColor = MainForm.Text1;
            Font = new Font("Segoe UI", 9.5f);

            var tabs = new TabControl { Bounds = new Rectangle(10, 10, 880, 568) };
            foreach (var tab in LauncherSettings.Rows.Select(r => r.Tab).Distinct())
            {
                var page = new TabPage(tab) { BackColor = MainForm.Panel, ForeColor = MainForm.Text1, AutoScroll = true };
                var rows = LauncherSettings.Rows.Where(r => r.Tab == tab).ToList();
                if (rows.All(r => r.Kind == "button")) { page.AutoScroll = false; page.Controls.Add(new ControllerPanel(rows, store, readers) { Location = new Point(0, 0) }); }
                else Fill(page, rows);
                tabs.TabPages.Add(page);
            }

            var note = new Label { Text = "Settings apply the next time the game starts. Game options are set as your character loads.", ForeColor = MainForm.Text2,
                Bounds = new Rectangle(14, 590, 560, 40) };
            var reset = Button("Reset all", new Rectangle(580, 592, 96, 34), MainForm.Panel);
            var save = Button("Save", new Rectangle(686, 592, 96, 34), MainForm.Accent);
            var cancel = Button("Cancel", new Rectangle(792, 592, 96, 34), MainForm.Panel);
            Controls.AddRange(new Control[] { tabs, note, reset, save, cancel });
            save.Click += (o, e) => Save();
            cancel.Click += (o, e) => Close();
            reset.Click += (o, e) =>
            {
                if (MessageBox.Show(this, "Put every setting back to \"As it is now\" and every controller button back to itself?", "Settings", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                store.Choices.Clear();
                Save();
            };
        }

        static Button Button(string text, Rectangle r, Color back)
        {
            var b = new Button { Text = text, Bounds = r, FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = MainForm.Text1 };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        void Fill(TabPage page, List<Setting> rows)
        {
            int y = 16;
            foreach (var r in rows)
            {
                var label = new Label { Text = r.Label, Bounds = new Rectangle(18, y + 4, 230, 22), Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
                var help = new Label { Text = r.Purpose, ForeColor = MainForm.Text2, Font = new Font("Segoe UI", 8.25f), Bounds = new Rectangle(18, y + 28, 820, 18) };
                page.Controls.Add(label);
                page.Controls.Add(help);
                string chosen = store.Get(r.Id);
                if (r.Kind == "slider")
                {
                    var bar = new TrackBar { Minimum = 0, Maximum = r.Values.Length, TickFrequency = 1, Bounds = new Rectangle(260, y, 420, 30), BackColor = MainForm.Panel };
                    var shown = new Label { Bounds = new Rectangle(690, y + 4, 170, 22) };
                    int at = Array.FindIndex(r.Values, v => v[1] == chosen);
                    bar.Value = at < 0 ? 0 : at + 1;
                    Action show = () => shown.Text = bar.Value == 0 ? AsIs : r.Values[bar.Value - 1][0];
                    show();
                    bar.ValueChanged += (o, e) => show();
                    page.Controls.Add(bar);
                    page.Controls.Add(shown);
                    readers[r.Id] = () => bar.Value == 0 ? null : r.Values[bar.Value - 1][1];
                }
                else
                {
                    var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(260, y, 420, 26), BackColor = MainForm.Back, ForeColor = MainForm.Text1, FlatStyle = FlatStyle.Flat };
                    box.Items.Add(AsIs);
                    foreach (var v in r.Values) box.Items.Add(v[0]);
                    int at = Array.FindIndex(r.Values, v => v[1] == chosen);
                    box.SelectedIndex = at < 0 ? 0 : at + 1;
                    page.Controls.Add(box);
                    readers[r.Id] = () => box.SelectedIndex <= 0 ? null : r.Values[box.SelectedIndex - 1][1];
                }
                y += 58;
            }
        }

        void Save()
        {
            foreach (var kv in readers)
            {
                string v = kv.Value();
                if (v == null) store.Choices.Remove(kv.Key); else store.Choices[kv.Key] = v;
            }
            store.Save();
            List<string> notes;
            try { notes = Apply.All(store, Runner.EmulatorRunning()); }
            catch (Exception e) { MessageBox.Show(this, "Could not save the settings: " + e.Message, "Settings"); return; }
            if (notes.Count > 0) MessageBox.Show(this, string.Join("\n\n", notes), "Settings saved");
            Close();
        }
    }

    /// <summary>A drawn Xbox 360 controller with an arrow from each button to its box. Each box says what pressing that button does in the game.</summary>
    public sealed class ControllerPanel : Panel
    {
        // where each button sits on the drawn pad (pad drawn at 250..610 x 120..380), and which side its box goes on
        static readonly Dictionary<string, (PointF at, bool left, int row)> Spots = new Dictionary<string, (PointF, bool, int)>
        {
            { "lt", (new PointF(318, 118), true, 0) }, { "lb", (new PointF(326, 142), true, 1) }, { "back", (new PointF(398, 214), true, 2) },
            { "ls", (new PointF(330, 210), true, 3) }, { "up", (new PointF(380, 262), true, 4) }, { "left", (new PointF(362, 280), true, 5) },
            { "down", (new PointF(380, 298), true, 6) }, { "right", (new PointF(398, 280), true, 7) },
            { "rt", (new PointF(542, 118), false, 0) }, { "rb", (new PointF(534, 142), false, 1) }, { "start", (new PointF(462, 214), false, 2) },
            { "y", (new PointF(530, 186), false, 3) }, { "x", (new PointF(506, 210), false, 4) }, { "b", (new PointF(554, 210), false, 5) },
            { "a", (new PointF(530, 234), false, 6) }, { "rs", (new PointF(482, 280), false, 7) },
        };
        static readonly Dictionary<string, Color> Face = new Dictionary<string, Color>
        {
            { "a", Color.FromArgb(96, 176, 64) }, { "b", Color.FromArgb(214, 60, 52) }, { "x", Color.FromArgb(52, 112, 214) }, { "y", Color.FromArgb(230, 186, 40) },
        };
        readonly Dictionary<string, Rectangle> boxes = new Dictionary<string, Rectangle>();

        public ControllerPanel(List<Setting> rows, Store store, Dictionary<string, Func<string>> readers)
        {
            Size = new Size(852, 498);
            DoubleBuffered = true;
            BackColor = MainForm.Panel;
            var title = new Label { Text = "Pick what each button does in the game. (blank) turns a button off.", ForeColor = MainForm.Text2, Bounds = new Rectangle(14, 8, 700, 20) };
            Controls.Add(title);
            foreach (var r in rows)
            {
                if (!Spots.TryGetValue(r.Key, out var spot)) continue;
                var rect = new Rectangle(spot.left ? 10 : 646, 46 + spot.row * 56, 196, 26);
                boxes[r.Key] = rect;
                var name = new Label { Text = r.Label, Bounds = new Rectangle(rect.X, rect.Y - 18, rect.Width, 18), Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) };
                var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = rect, BackColor = MainForm.Back, ForeColor = MainForm.Text1, FlatStyle = FlatStyle.Flat };
                foreach (var v in r.Values) box.Items.Add(v[0]);
                string chosen = store.Get(r.Id) ?? r.Key;
                int at = Array.FindIndex(r.Values, v => v[1] == chosen);
                box.SelectedIndex = at < 0 ? 0 : at;
                box.SelectedIndexChanged += (o, e) => Invalidate();
                Controls.Add(name);
                Controls.Add(box);
                var row = r;
                readers[r.Id] = () => { string v = row.Values[box.SelectedIndex][1]; return v == row.Key ? null : v; };
            }
            var defaults = new Button { Text = "Default buttons", Bounds = new Rectangle(362, 456, 130, 30), FlatStyle = FlatStyle.Flat, BackColor = MainForm.Back, ForeColor = MainForm.Text1 };
            defaults.Click += (o, e) =>
            {
                foreach (var cb in Controls.OfType<ComboBox>())
                {
                    var r = rows.FirstOrDefault(x => boxes.TryGetValue(x.Key, out var b) && b == cb.Bounds);
                    if (r != null) cb.SelectedIndex = Array.FindIndex(r.Values, v => v[1] == r.Key);
                }
            };
            Controls.Add(defaults);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            DrawPad(g);
            using (var pen = new Pen(Color.FromArgb(200, 120, 190, 255), 1.6f) { CustomEndCap = new System.Drawing.Drawing2D.AdjustableArrowCap(4, 5) })
                foreach (var kv in boxes)
                {
                    var spot = Spots[kv.Key];
                    var from = new PointF(spot.left ? kv.Value.Right + 4 : kv.Value.Left - 4, kv.Value.Top + kv.Value.Height / 2f);
                    g.DrawLine(pen, from, spot.at);
                }
        }

        static void DrawPad(Graphics g)
        {
            var body = new System.Drawing.Drawing2D.GraphicsPath();
            body.AddBezier(300, 150, 360, 128, 500, 128, 560, 150);
            body.AddBezier(560, 150, 640, 170, 650, 330, 610, 370);
            body.AddBezier(610, 370, 580, 400, 545, 380, 520, 330);
            body.AddLine(520, 330, 340, 330);
            body.AddBezier(340, 330, 315, 380, 280, 400, 250, 370);
            body.AddBezier(250, 370, 210, 330, 220, 170, 300, 150);
            body.CloseFigure();
            using (var fill = new SolidBrush(Color.FromArgb(236, 238, 242))) g.FillPath(fill, body);
            using (var edge = new Pen(Color.FromArgb(120, 126, 140), 2)) g.DrawPath(edge, body);
            using (var dark = new SolidBrush(Color.FromArgb(70, 74, 84)))
            using (var mid = new SolidBrush(Color.FromArgb(190, 194, 202)))
            {
                // bumpers and triggers
                g.FillRectangle(mid, 300, 136, 54, 10); g.FillRectangle(mid, 506, 136, 54, 10);
                g.FillRectangle(dark, 306, 112, 28, 16); g.FillRectangle(dark, 526, 112, 28, 16);
                // sticks
                g.FillEllipse(dark, 312, 192, 36, 36); g.FillEllipse(mid, 318, 198, 24, 24);
                g.FillEllipse(dark, 464, 262, 36, 36); g.FillEllipse(mid, 470, 268, 24, 24);
                // d-pad
                g.FillRectangle(dark, 372, 254, 16, 52); g.FillRectangle(dark, 354, 272, 52, 16);
                // back, guide, start
                g.FillEllipse(dark, 391, 207, 14, 14); g.FillEllipse(dark, 455, 207, 14, 14);
                using (var guide = new SolidBrush(Color.FromArgb(96, 176, 64))) g.FillEllipse(guide, 416, 184, 28, 28);
            }
            foreach (var kv in Face)
            {
                var at = Spots[kv.Key].at;
                using (var b = new SolidBrush(kv.Value)) g.FillEllipse(b, at.X - 11, at.Y - 11, 22, 22);
                using (var f = new Font("Segoe UI", 8.5f, FontStyle.Bold))
                using (var w = new SolidBrush(Color.White))
                {
                    var size = g.MeasureString(kv.Key.ToUpper(), f);
                    g.DrawString(kv.Key.ToUpper(), f, w, at.X - size.Width / 2, at.Y - size.Height / 2);
                }
            }
        }
    }
}
