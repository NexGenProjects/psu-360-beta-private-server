using System;
using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using PsuServer.Generated;

namespace GameLauncher
{
    /// <summary>
    /// The run speed box (sheets/speed_meter.json, creator 2026-11-27: 'at the bottom right ... shows the current run speed ... 5M/S'): a small box at
    /// the bottom right of this PC's game window with its player's speed, which the server measures from the positions the game sends (GET psu/speed).
    /// Shown only while the game window is in front; it never takes a click or the focus.
    /// </summary>
    public sealed class SpeedMeter : Form
    {
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out Rect r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Pt p);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }

        readonly Process game;
        readonly string server;
        readonly Label text;
        readonly System.Windows.Forms.Timer place;
        readonly System.Threading.Timer ask;
        volatile string shown = string.Format(Systems.SmTextFormat, 0.0);
        int asking;

        public static SpeedMeter Start(Process game, string server)
        {
            if (!Systems.SmEnabled || game == null) return null;
            var m = new SpeedMeter(game, server);
            m.Show();
            return m;
        }

        SpeedMeter(Process game, string server)
        {
            this.game = game;
            this.server = server;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            Opacity = 0.8;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(8, 4, 8, 4);
            text = new Label { AutoSize = true, ForeColor = Color.White, BackColor = Color.Black, Font = new Font("Segoe UI", (float)Systems.SmFontSize, FontStyle.Bold), Text = shown };
            Controls.Add(text);
            Location = new Point(-2000, -2000);
            place = new System.Windows.Forms.Timer { Interval = Math.Max(50, Systems.SmPollMs / 2) };
            place.Tick += (o, e) => Follow();
            place.Start();
            ask = new System.Threading.Timer(_ => Ask(), null, 0, Systems.SmPollMs);
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000;      // layered, click-through, tool window (no Alt-Tab), never activated
                return cp;
            }
        }

        /// <summary>The server's answer for this PC's player, written the way the sheet says.</summary>
        void Ask()
        {
            if (Interlocked.CompareExchange(ref asking, 1, 0) != 0) return;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://" + server + ":" + Ports.Api + "/psu/speed");
                req.Timeout = 2000; req.ReadWriteTimeout = 2000;
                using (var r = req.GetResponse())
                using (var sr = new System.IO.StreamReader(r.GetResponseStream()))
                {
                    string body = sr.ReadToEnd();
                    int at = body.IndexOf(':');
                    if (at > 0 && double.TryParse(body.Substring(at + 1).Trim(' ', '}'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double mps))
                        shown = string.Format(System.Globalization.CultureInfo.InvariantCulture, Systems.SmTextFormat, mps);
                }
            }
            catch { }      // the server may be starting or gone: keep the last number
            finally { Interlocked.Exchange(ref asking, 0); }
        }

        /// <summary>Sits at the bottom right of the game window's picture, and hides when the game isn't the window in front.</summary>
        void Follow()
        {
            IntPtr h;
            try { if (game.HasExited) { Stop(); return; } game.Refresh(); h = game.MainWindowHandle; }
            catch { return; }
            bool front = h != IntPtr.Zero && GetForegroundWindow() == h && !IsIconic(h);
            if (!front) { if (Visible) Hide(); return; }
            if (text.Text != shown) text.Text = shown;
            if (!GetClientRect(h, out var c)) return;
            var corner = new Pt { X = c.Right, Y = c.Bottom };
            if (!ClientToScreen(h, ref corner)) return;
            var at = new Point(corner.X - Width - Systems.SmRightPx, corner.Y - Height - Systems.SmBottomPx);
            if (Location != at) Location = at;
            if (!Visible) Show();
        }

        public void Stop()
        {
            try { ask.Dispose(); } catch { }
            try { place.Stop(); } catch { }
            if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => { try { Close(); Dispose(); } catch { } }));
        }
    }
}
