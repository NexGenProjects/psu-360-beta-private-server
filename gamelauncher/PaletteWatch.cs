using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using PsuServer.Generated;

namespace GameLauncher
{
    /// <summary>
    /// The palette recorder and bag check (sheets/palette_watch.json, 0.6.168, 0.6.171; added 2026-11-16: the other player's palette weapons disappear). While this PC's
    /// game runs, reads its palette from the game's memory every PwReadMs, read only: the player, each item's state (3 in hand), bag number and
    /// palette rows, and the bag image's palette healers. Each change is a line with this PC's clock; every PwSendSeconds the lines go to the
    /// server's psu/palette-watch, which keeps them in logs\palette-&lt;name&gt;.log. Nothing in the game is changed.
    /// </summary>
    public sealed class PaletteWatch
    {
        const long Membase = 0x100000000;       // Xenia's guest memory starts here in the emulator's process
        const int VmRead = 0x0010, QueryInfo = 0x0400;

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadProcessMemory(IntPtr h, IntPtr at, byte[] into, IntPtr size, out IntPtr got);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        readonly Process game;
        readonly string server;
        readonly List<string> lines = new List<string>();
        Thread reader;
        Timer sender;
        volatile bool stop;
        IntPtr handle;
        string last;
        List<uint> heldIds = new List<uint>();      // the item ids the game's player holds, from the last read
        string lastReported = "";
        DateTime reportedAt = DateTime.MinValue;
        int reporting;

        PaletteWatch(Process game, string server) { this.game = game; this.server = server; }
        int failed;

        /// <summary>Starts recording the game's palette; null when this launcher can't read it (a 32-bit launcher can't reach Xenia's memory).</summary>
        public static PaletteWatch Start(Process game, string server)
        {
            if (!Environment.Is64BitProcess || game == null) return null;
            var w = new PaletteWatch(game, server);
            w.reader = new Thread(w.Run) { IsBackground = true, Name = "palette watch" };
            w.reader.Start();
            int every = Systems.PwSendSeconds * 1000;
            w.sender = new Timer(_ => w.Send(), null, every, every);
            return w;
        }

        /// <summary>Stops and sends what's left.</summary>
        public void Stop()
        {
            stop = true;
            sender?.Dispose();
            reader?.Join(1000);
            Send();
        }

        void Note(string text)
        {
            lock (lines) lines.Add(DateTime.Now.ToString("HH:mm:ss.fff") + " " + text);
        }

        void Run()
        {
            Note("recorder started on this PC");
            while (!stop)
            {
                try
                {
                    if (handle == IntPtr.Zero)
                    {
                        // the emulator this launcher started (0.6.299's test read a leftover one: 'no player' for the whole run), else any
                        var emu = game != null && !game.HasExited ? game : Process.GetProcessesByName("xenia_canary_netplay").FirstOrDefault(p => !p.HasExited);
                        if (emu != null) handle = OpenProcess(VmRead | QueryInfo, false, emu.Id);
                        failed = 0;
                    }
                    if (handle != IntPtr.Zero)
                    {
                        string now = Read();
                        if (now.StartsWith("no player") && ++failed > 300 / Math.Max(1, Systems.PwReadMs / 100)) { CloseHandle(handle); handle = IntPtr.Zero; }      // ~30 s of nothing: open it again
                        if (now != last) { Note(now); last = now; }
                        Report();
                    }
                }
                catch (Exception e) { Note("read failed: " + e.Message); }
                Thread.Sleep(Systems.PwReadMs);
            }
            if (handle != IntPtr.Zero) CloseHandle(handle);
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

        static uint Be(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);

        /// <summary>One line: player, then each item as id:state/bag number/palette rows (state 3 = in hand), then the palette healers.</summary>
        string Read()
        {
            uint player = U32(Systems.PwLocalPlayer);
            if (player == 0) { heldIds = new List<uint>(); return "no player (loading)"; }
            uint box = U32(player + Systems.PwContainer), list = box != 0 ? U32(box + 8) : 0;
            uint count = list != 0 ? U32(list + (uint)Systems.PwListCount) : 0;
            var sb = new StringBuilder();
            var ids = new List<uint>();
            sb.AppendFormat("player {0:x8} items {1} [", player, count);
            if (count <= 60)
            {
                var pairs = Bytes(list + 4, (int)count * 8) ?? new byte[0];
                for (int i = 0; i + 8 <= pairs.Length; i += 8)
                {
                    uint id = Be(pairs, i), item = Be(pairs, i + 4);
                    ids.Add(id);
                    var body = item >= 0x30000000 && item < 0xA0000000 ? Bytes(item, 0x24) : null;
                    if (i > 0) sb.Append(' ');
                    if (body == null) sb.AppendFormat("{0:x}:?", id);
                    else sb.AppendFormat("{0:x}:{1}/{2:x2}/{3:x2}", id, body[Systems.PwItemState], body[Systems.PwItemSlot], body[Systems.PwItemRows]);
                }
            }
            heldIds = ids;
            sb.Append("] ");
            var mag = Bytes(Systems.MagGlobals, 0x78);      // the R-Mag code's counters (sheets/mag_auto.json; 0x54..0x77 added 2026-12-10)
            uint hook = U32(Systems.MagFactoryHook), code = U32(Systems.MagCode);
            if (mag != null)
                sb.AppendFormat("mag [hook {0:x8} code {1:x8} factory {2} made {3} updates {4} local {5} listed {6} searches {7} targets {8} shots {9} items {10:x8}/{11:x8} aim {12} yaw {13} pitch {14} facing {15} forward {16} sign {17} made-bullets {18} from {19:0.0},{20:0.0},{21:0.0}] ",
                    hook, code, Be(mag, 0x10), Be(mag, 0x14), Be(mag, 0x18), Be(mag, 0x1C), Be(mag, 0x20), Be(mag, 0x24), Be(mag, 0x28), Be(mag, 0x2C), Be(mag, 0x30), Be(mag, 0x34), Be(mag, 0), (int)Be(mag, 8), (int)Be(mag, 0xC), (int)Be(mag, 0x38), (int)Be(mag, 0x3C), (int)Be(mag, 0x40), Be(mag, 0x50),
                    BitConverter.ToSingle(BitConverter.GetBytes(Be(mag, 0x44)), 0), BitConverter.ToSingle(BitConverter.GetBytes(Be(mag, 0x48)), 0), BitConverter.ToSingle(BitConverter.GetBytes(Be(mag, 0x4C)), 0));
            if (mag != null)      // added 2026-12-10: bullets the aim hook took, the mag's model record (pointer, state 2 = loaded, shape instance), its PP, the last mag bullet's class and start
                sb.AppendFormat("mag2 [aimed {0} model {1:x8} state {2} shape {3:x8} pp {4} bullet {5:x8} at {6:0.0},{7:0.0},{8:0.0}] ",
                    Be(mag, 0x54), Be(mag, 0x58), (int)Be(mag, 0x5C), Be(mag, 0x60), Be(mag, 0x64), Be(mag, 0x68),
                    BitConverter.ToSingle(BitConverter.GetBytes(Be(mag, 0x6C)), 0), BitConverter.ToSingle(BitConverter.GetBytes(Be(mag, 0x70)), 0), BitConverter.ToSingle(BitConverter.GetBytes(Be(mag, 0x74)), 0));
            sb.Append("healers [");
            uint holder = U32(Systems.PwBagHolder), bag = holder != 0 ? U32(holder + (uint)Systems.PwBagImage) : 0;
            var codes = bag != 0 ? Bytes(bag + (uint)Systems.PwBagPaletteItems, 24) : null;
            if (codes != null) sb.Append(string.Join(" ", Enumerable.Range(0, 6).Select(r => Be(codes, r * 4).ToString("x8"))));
            return sb.Append(']').ToString();
        }

        /// <summary>
        /// psu/bag-check (palette_watch.json bag-check-every): the item ids the game holds, at once when they change and every PwBagCheckSeconds,
        /// so the server can put back in a mission what the game dropped at a block load. Nothing while loading. One request at a time.
        /// </summary>
        void Report()
        {
            var ids = heldIds;
            if (ids.Count == 0) return;
            string body = string.Join(" ", ids.Select(i => i.ToString("x")));
            if (body == lastReported && (DateTime.UtcNow - reportedAt).TotalSeconds < Systems.PwBagCheckSeconds) return;
            if (Interlocked.CompareExchange(ref reporting, 1, 0) != 0) return;
            lastReported = body;
            reportedAt = DateTime.UtcNow;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var bytes = Encoding.UTF8.GetBytes(body);
                    var req = (HttpWebRequest)WebRequest.Create("http://" + server + ":" + Ports.Api + "/psu/bag-check");
                    req.Method = "POST"; req.ContentType = "text/plain"; req.ContentLength = bytes.Length;
                    req.Timeout = 4000; req.ReadWriteTimeout = 4000;
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                    using (req.GetResponse()) { }
                }
                catch { }
                finally { Interlocked.Exchange(ref reporting, 0); }
            });
        }

        void Send()
        {
            string body;
            lock (lines)
            {
                if (lines.Count == 0) return;
                body = string.Join("\n", lines) + "\n";
                lines.Clear();
            }
            try
            {
                var bytes = Encoding.UTF8.GetBytes(body);
                var req = (HttpWebRequest)WebRequest.Create("http://" + server + ":" + Ports.Api + "/psu/palette-watch");
                req.Method = "POST"; req.ContentType = "text/plain"; req.ContentLength = bytes.Length;
                req.Timeout = 4000; req.ReadWriteTimeout = 4000;
                using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                using (req.GetResponse()) { }
            }
            catch { }      // the server may be gone already; the notes are only for finding the palette bug
        }
    }
}
