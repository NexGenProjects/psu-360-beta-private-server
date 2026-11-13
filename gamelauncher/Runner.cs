using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GameLauncher
{
    /// <summary>Starts the server and the emulator. Only what this launcher started is ever stopped.</summary>
    public static class Runner
    {
        public static Process StartServer()
        {
            if (!File.Exists(Paths.ServerExe)) throw new FileNotFoundException("The server (psu-private-server\\PSUPrivateServer.exe) is not in the game folder.");
            var psi = new ProcessStartInfo(Paths.ServerExe, "--server --game-dir \"" + Paths.GameDir + "\"")
            { WorkingDirectory = Path.GetDirectoryName(Paths.ServerExe), UseShellExecute = false, CreateNoWindow = true };
            var p = Process.Start(psi);
            Job.Attach(p);
            return p;
        }

        public static Process StartGame(string server)
        {
            if (!File.Exists(Paths.XeniaExe)) throw new FileNotFoundException("xenia_canary_netplay.exe is not in the game folder.");
            string xex = Paths.FindGame() ?? throw new FileNotFoundException("The PSU beta (content\\...\\534507E9\\default.xex) is not in the game folder.");
            string log = Path.Combine(Paths.DataDir, "xenia.log");
            KeepOld(log);
            var args = new StringBuilder();
            foreach (var f in PsuServer.Generated.XeniaLaunch.Flags)
                args.Append("--").Append(f[0]).Append('=').Append(f[1].Replace("{server}", server).Replace("{api_port}", Ports.Api.ToString())
                    .Replace("{patch_port}", Ports.Patch.ToString())).Append(' ');
            args.Append("--log_file=\"").Append(log).Append("\" ");
            if (Ports.XeniaArgs.Length > 0) args.Append(Ports.XeniaArgs).Append(' ');
            args.Append('"').Append(xex).Append('"');
            var p = Process.Start(new ProcessStartInfo(Paths.XeniaExe, args.ToString()) { WorkingDirectory = Paths.GameDir, UseShellExecute = false });
            Job.Attach(p);
            return p;
        }

        /// <summary>The last run's emulator log goes to logs\ (ten kept), as the server does.</summary>
        static void KeepOld(string log)
        {
            try
            {
                if (!File.Exists(log)) return;
                string dir = Path.Combine(Paths.DataDir, "logs");
                Directory.CreateDirectory(dir);
                File.Move(log, Path.Combine(dir, "xenia-" + File.GetLastWriteTime(log).ToString("yyyyMMdd-HHmmss") + ".log"));
                foreach (var old in new DirectoryInfo(dir).GetFiles("xenia-*.log").OrderByDescending(f => f.Name).Skip(10)) old.Delete();
            }
            catch { }
        }

        /// <summary>A server address typed by the player: an IPv4 address, or a name looked up to one.</summary>
        public static string Resolve(string typed)
        {
            string host = typed.Trim();
            if (host.StartsWith("http://")) host = host.Substring(7);
            host = host.TrimEnd('/');
            if (host.Contains(":")) host = host.Substring(0, host.IndexOf(':'));
            if (IPAddress.TryParse(host, out var ip)) return ip.ToString();
            var found = Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            return found?.ToString() ?? throw new Exception("No address found for " + host);
        }

        public static bool EmulatorRunning() => Process.GetProcessesByName("xenia_canary_netplay").Length > 0;
        public static bool PortAnswers(int port)
        {
            try { using (var c = new TcpClient()) { return c.ConnectAsync(IPAddress.Loopback, port).Wait(300) && c.Connected; } }
            catch { return false; }
        }
    }

    /// <summary>
    /// The game's start-up update check always goes to this PC (the game patch points it at 127.0.0.1). When joining someone else's
    /// server, the launcher answers it here: hello, then "nothing to update" and "done", the same packets the server sends.
    /// </summary>
    public sealed class LocalUpdateCheck
    {
        TcpListener listener;
        volatile bool running;

        public bool Start(int port)
        {
            try
            {
                listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
                listener.Start();
            }
            catch { listener = null; return false; }   // a server on this PC already answers it
            running = true;
            new Thread(Accept) { IsBackground = true, Name = "update check" }.Start();
            return true;
        }

        public void Stop() { running = false; try { listener?.Stop(); } catch { } }

        void Accept()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch { return; }
                new Thread(() => Serve(c)) { IsBackground = true }.Start();
            }
        }

        static byte[] Packet(int size, byte category, params (int off, uint value)[] words)
        {
            var p = new byte[size];
            p[0] = (byte)size; p[1] = (byte)(size >> 8); p[4] = category;
            foreach (var w in words) { p[w.off] = (byte)(w.value >> 24); p[w.off + 1] = (byte)(w.value >> 16); p[w.off + 2] = (byte)(w.value >> 8); p[w.off + 3] = (byte)w.value; }
            return p;
        }

        static void Serve(TcpClient c)
        {
            try
            {
                using (c)
                {
                    var s = c.GetStream();
                    var hello = Packet(40, 0x01, (8, 0xFA2D9F8B));
                    s.Write(hello, 0, hello.Length);
                    var buf = new byte[0x10000];
                    int have = 0;
                    while (true)
                    {
                        int n = s.Read(buf, have, buf.Length - have);
                        if (n <= 0) return;
                        have += n;
                        while (have >= 8)
                        {
                            int size = buf[0] | buf[1] << 8 | buf[2] << 16 | buf[3] << 24;
                            if (size < 8 || size > buf.Length) return;
                            if (have < size) break;
                            if (buf[4] == 0x02)
                            {
                                var info = Packet(16, 0x0F);
                                var done = Packet(8, 0x13);
                                s.Write(info, 0, info.Length);
                                s.Write(done, 0, done.Length);
                            }
                            Buffer.BlockCopy(buf, size, buf, 0, have - size);
                            have -= size;
                        }
                    }
                }
            }
            catch { }
        }
    }

    /// <summary>Ties what the launcher starts to the launcher: closing it closes them (and only them).</summary>
    static class Job
    {
        static IntPtr handle;

        public static void Attach(Process p)
        {
            try
            {
                if (handle == IntPtr.Zero)
                {
                    handle = CreateJobObject(IntPtr.Zero, null);
                    var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                    info.BasicLimitInformation.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                    int len = Marshal.SizeOf(info);
                    IntPtr ptr = Marshal.AllocHGlobal(len);
                    Marshal.StructureToPtr(info, ptr, false);
                    SetInformationJobObject(handle, 9, ptr, (uint)len);
                    Marshal.FreeHGlobal(ptr);
                }
                AssignProcessToJobObject(handle, p.Handle);
            }
            catch { }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IO_COUNTERS { public ulong a, b, c, d, e, f; }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint len);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    }
}
