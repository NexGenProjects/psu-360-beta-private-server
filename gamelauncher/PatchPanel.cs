using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace GameLauncher
{
    /// <summary>
    /// The patch window in the launcher (added 2026-12-26): while a joining player's PC takes the host's files, it says in big words that a patch is
    /// downloading, why (without it the game could crash), how far it is and how long it still takes; if a file didn't arrive, it asks instead of
    /// starting a game that doesn't match the host's. It lies over the buttons, which do nothing in that time.
    /// </summary>
    public sealed class PatchPanel : Panel
    {
        readonly Label title = new Label(), why = new Label(), left = new Label(), right = new Label(), foot = new Label();
        readonly Bar bar = new Bar();
        readonly Button first, second, stop;
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 250 };
        HostContent.Progress p;
        DateTime began, speedAt; long speedFrom; double speed;
        Action onFirst, onSecond, onStop;

        public PatchPanel(Func<string, Rectangle, Color, Button> flat)
        {
            Visible = false;
            BackColor = MainForm.Panel; ForeColor = MainForm.Text1;
            title.SetBounds(20, 14, 600, 34); title.Font = new Font("Segoe UI", 16f, FontStyle.Bold);
            why.SetBounds(22, 50, 596, 42); why.Font = new Font("Segoe UI", 10f); why.ForeColor = Color.FromArgb(200, 206, 218);
            bar.SetBounds(22, 98, 596, 22);
            left.SetBounds(20, 124, 380, 24); left.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            right.SetBounds(400, 124, 220, 24); right.Font = new Font("Segoe UI", 10f, FontStyle.Bold); right.TextAlign = ContentAlignment.TopRight;
            foot.SetBounds(22, 156, 470, 40); foot.Font = new Font("Segoe UI", 9f); foot.ForeColor = MainForm.Text2;
            stop = flat("Cancel", new Rectangle(518, 156, 100, 36), Color.FromArgb(150, 60, 60));
            second = flat("Start anyway", new Rectangle(372, 156, 136, 36), Color.FromArgb(70, 78, 98));
            first = flat("Try again", new Rectangle(226, 156, 136, 36), MainForm.Accent);
            first.Click += (o, e) => onFirst?.Invoke(); second.Click += (o, e) => onSecond?.Invoke(); stop.Click += (o, e) => onStop?.Invoke();
            Controls.AddRange(new Control[] { title, why, bar, left, right, first, second, stop, foot });
            tick.Tick += (o, e) => Show(DateTime.UtcNow);
        }

        /// <summary>From now on it shows this download.</summary>
        public void Begin(HostContent.Progress progress, Action cancel)
        {
            p = progress; onStop = cancel; began = speedAt = DateTime.UtcNow; speedFrom = 0; speed = 0;
            first.Visible = second.Visible = false; stop.Visible = stop.Enabled = true; bar.Visible = foot.Visible = true;
            title.ForeColor = MainForm.Text1;
            Show(began);
            Visible = true; BringToFront(); tick.Start();
        }

        public void End() { tick.Stop(); Visible = false; }

        /// <summary>The patch isn't complete: the player decides.</summary>
        public void Ask(string head, string text, Action again, Action anyway, Action cancel)
        {
            tick.Stop(); onFirst = again; onSecond = anyway; onStop = cancel;
            title.Text = head; title.ForeColor = Color.FromArgb(255, 190, 90); why.Text = text; left.Text = right.Text = ""; bar.Visible = foot.Visible = false;
            first.Visible = second.Visible = stop.Visible = stop.Enabled = true;
            Visible = true; BringToFront(); first.Focus();
        }

        static string Mb(long b) => (b / 1048576.0).ToString(b < 10 * 1048576 ? "0.0" : "0");

        public static string Time(double seconds) => seconds < 50 ? "less than a minute left" : seconds < 90 ? "about 1 minute left" : seconds < 5400 ? "about " + Math.Round(seconds / 60) + " minutes left" : "about " + Math.Round(seconds / 3600, 1) + " hours left";

        public void Show(DateTime now)
        {
            if (p == null) return;
            if (p.Cancel) { title.Text = "Stopping the patch…"; stop.Enabled = false; return; }
            if (p.Checking)
            {
                title.Text = "Checking your game files";
                why.Text = "Comparing them with the host's, so that both games match and nothing crashes.";
                bar.Part = p.ToCheck == 0 ? 0 : (double)p.Checked / p.ToCheck;
                left.Text = p.ToCheck == 0 ? "Asking the host…" : "File " + p.Checked + " of " + p.ToCheck; right.Text = "";
                foot.Text = "If something is missing, it is downloaded next.";
                return;
            }
            long done = Interlocked.Read(ref p.Done), total = Math.Max(p.Total, 1);
            double since = (now - speedAt).TotalSeconds;
            if (since >= 1)      // a calm number: a third new, two thirds old
            {
                double s = Math.Max(0, done - speedFrom) / since;
                speed = speed == 0 ? s : speed * 2 / 3 + s / 3; speedAt = now; speedFrom = done;
            }
            title.Text = "Downloading the game patch";
            why.Text = "Your game needs the same files as the host's. Without this patch it could crash, so the game waits until it is complete.";
            bar.Part = Math.Min(1, (double)done / total);
            left.Text = "File " + p.File + " of " + p.Files + "   ·   " + Mb(done) + " of " + Mb(p.Total) + " MB";
            right.Text = speed < 1024 ? (now - began).TotalSeconds < 4 ? "" : "waiting for the host…" : Time((total - done) / speed);
            foot.Text = "Please keep this window open. The game starts by itself when the patch is done. Next time only what has changed is downloaded.";
        }

        /// <summary>A bar in the launcher's colours, with its percent.</summary>
        sealed class Bar : Control
        {
            double part;
            public double Part { set { if (Math.Abs(value - part) < 0.0005) return; part = value; Invalidate(); } }
            public Bar() { DoubleBuffered = true; }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(Color.FromArgb(16, 18, 26));
                int w = (int)(Width * part);
                if (w > 0) using (var b = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Color.FromArgb(40, 110, 190), MainForm.Accent, 0f)) g.FillRectangle(b, 0, 0, w, Height);
                TextRenderer.DrawText(g, (int)(part * 100) + "%", new Font("Segoe UI", 9f, FontStyle.Bold), ClientRectangle, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }
}
