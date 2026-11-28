using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using PsuServer.Generated;

namespace GameLauncher
{
    /// <summary>
    /// The run speed box (sheets/speed_meter.json, creator 2026-11-27): a small grey box at the bottom left of this PC's game window with how fast its
    /// player moves. The launcher reads its own game's player position (player +0x114 x, +0x11C z, read only, as the palette recorder reads) every
    /// read_ms and works the speed out itself; the server takes no part. Shown only while the game window is in front; never takes a click or the focus.
    /// </summary>
    public sealed class SpeedMeter : Form
    {
        const long Membase = 0x100000000;       // Xenia's guest memory starts here in the emulator's process
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadProcessMemory(IntPtr h, IntPtr at, byte[] into, IntPtr size, out IntPtr got);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out Rect r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Pt p);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }

        readonly Process launched;
        readonly Label text;
        readonly System.Windows.Forms.Timer place;
        readonly Thread reader;
        volatile bool stop;
        volatile string shown = Format(0);
        volatile Process emu;
        IntPtr handle;
        readonly Queue<Tuple<DateTime, float, float>> reads = new Queue<Tuple<DateTime, float, float>>();
        uint lastPlayer;

        public static SpeedMeter Start(Process game)
        {
            if (!Systems.SmEnabled || !Environment.Is64BitProcess || game == null) return null;
            var m = new SpeedMeter(game);
            m.Show();
            return m;
        }

        SpeedMeter(Process game)
        {
            launched = game;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = ColorTranslator.FromHtml(Systems.SmBackColor);
            Opacity = Systems.SmOpacity;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(5, 2, 5, 2);
            text = new Label
            {
                AutoSize = true,
                ForeColor = ColorTranslator.FromHtml(Systems.SmTextColor),
                BackColor = BackColor,
                Font = new Font("Segoe UI", (float)Systems.SmFontSize, FontStyle.Bold),
                Text = shown
            };
            Controls.Add(text);
            Location = new Point(-2000, -2000);
            place = new System.Windows.Forms.Timer { Interval = 100 };
            place.Tick += (o, e) => Follow();
            place.Start();
            reader = new Thread(Run) { IsBackground = true, Name = "speed meter" };
            reader.Start();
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

        static string Format(double mps) => string.Format(System.Globalization.CultureInfo.InvariantCulture, Systems.SmTextFormat, Math.Round(mps, 1));

        /// <summary>The emulator this launcher started (or the one running, when the launch went through a helper).</summary>
        Process Emulator()
        {
            try { if (launched != null && !launched.HasExited && launched.ProcessName.StartsWith("xenia", StringComparison.OrdinalIgnoreCase)) return launched; } catch { }
            return Process.GetProcessesByName("xenia_canary_netplay").FirstOrDefault();
        }

        void Run()
        {
            while (!stop)
            {
                try
                {
                    if (handle == IntPtr.Zero || emu == null || emu.HasExited)
                    {
                        if (handle != IntPtr.Zero) { CloseHandle(handle); handle = IntPtr.Zero; }
                        emu = Emulator();
                        if (emu != null) handle = OpenProcess(0x0010 | 0x0400, false, emu.Id);
                    }
                    if (handle != IntPtr.Zero) Measure();
                }
                catch { }
                Thread.Sleep(Systems.SmReadMs);
            }
            if (handle != IntPtr.Zero) CloseHandle(handle);
        }

        /// <summary>One read of the player's position; the speed is the distance over the last few reads, game units a second / units_per_meter.</summary>
        void Measure()
        {
            uint player = U32(Systems.SmPlayer);
            var b = player == 0 ? null : Bytes(player + (uint)Systems.SmPositionAt, 12);
            var now = DateTime.UtcNow;
            if (b == null || player != lastPlayer)      // loading, or a new player object (a new place)
            {
                reads.Clear();
                lastPlayer = player;
                shown = Format(0);
                if (b == null) return;
            }
            float x = F(b, 0), z = F(b, 8);
            if (float.IsNaN(x) || float.IsNaN(z) || float.IsInfinity(x) || float.IsInfinity(z)) return;
            reads.Enqueue(Tuple.Create(now, x, z));
            while (reads.Count > Systems.SmSmoothSamples) reads.Dequeue();
            var first = reads.Peek();
            double seconds = (now - first.Item1).TotalSeconds;
            if (reads.Count < 2 || seconds <= 0) { shown = Format(0); return; }
            double dx = x - first.Item2, dz = z - first.Item3;
            double mps = Math.Sqrt(dx * dx + dz * dz) / seconds / Systems.SmUnitsPerMeter;
            if (mps > Systems.SmMaxMps) { reads.Clear(); reads.Enqueue(Tuple.Create(now, x, z)); return; }      // a warp: start again from here
            shown = Format(mps);
        }

        byte[] Bytes(uint at, int n)
        {
            if (at == 0 || (ulong)at + (ulong)n > 0x100000000UL) return null;
            var b = new byte[n];
            return ReadProcessMemory(handle, new IntPtr(Membase + at), b, new IntPtr(n), out var got) && got.ToInt64() == n ? b : null;
        }

        uint U32(uint at)
        {
            var b = Bytes(at, 4);
            return b == null ? 0 : (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
        }

        static float F(byte[] b, int at) => BitConverter.ToSingle(new[] { b[at + 3], b[at + 2], b[at + 1], b[at] }, 0);      // the game's floats are big-endian

        /// <summary>Sits at the bottom left of the game window's picture, and hides when the game isn't the window in front.</summary>
        void Follow()
        {
            var e = emu;
            IntPtr h;
            try
            {
                if (e == null || e.HasExited) { if (Visible) Hide(); return; }
                e.Refresh();
                h = e.MainWindowHandle;
            }
            catch { return; }
            bool front = h != IntPtr.Zero && GetForegroundWindow() == h && !IsIconic(h);
            if (!front) { if (Visible) Hide(); return; }
            if (text.Text != shown) text.Text = shown;
            if (!GetClientRect(h, out var c)) return;
            var corner = new Pt { X = c.Left, Y = c.Bottom };
            if (!ClientToScreen(h, ref corner)) return;
            var at = new Point(corner.X + Systems.SmLeftPx, corner.Y - Height - Systems.SmBottomPx);
            if (Location != at) Location = at;
            if (!Visible) Show();
        }

        public void Stop()
        {
            stop = true;
            try { place.Stop(); } catch { }
            if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => { try { Close(); Dispose(); } catch { } }));
        }
    }
}
