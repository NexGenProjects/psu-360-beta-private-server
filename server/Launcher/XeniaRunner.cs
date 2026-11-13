using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using PsuServer.Generated;

namespace PsuServer.Launcher
{
    /// <summary>Writes the game patch for the chosen server and starts Xenia with our command-line settings.</summary>
    public static class XeniaRunner
    {
        public const string ExeName = "xenia_canary_netplay.exe";
        public const string PatchFileName = "534507E9 - PSU Private Server.patch.toml";

        public static string FindExe(string gameDir)
        {
            string p = Path.Combine(gameDir, ExeName);
            return File.Exists(p) ? p : null;
        }

        /// <summary>The beta's default.xex inside the emulator's content folder (title 534507E9, demo/beta package).</summary>
        public static string FindGame(string gameDir)
        {
            string root = Path.Combine(gameDir, "content");
            if (!Directory.Exists(root)) return null;
            return Directory.EnumerateFiles(root, "default.xex", SearchOption.AllDirectories)
                .FirstOrDefault(f => f.IndexOf("\\534507E9\\", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static string Fill(string v, string server, Settings s)
        {
            return v.Replace("{server}", server).Replace("{patch_port}", s.PatchPort.ToString())
                    .Replace("{login_port}", s.LoginPort.ToString()).Replace("{api_port}", s.ApiPort.ToString());
        }

        /// <summary>Melty installs the game patch (patches/534507E9 - PSU Private Server.patch.toml); say so if it is missing.</summary>
        public static void CheckPatchInstalled(string gameDir)
        {
            string path = Path.Combine(gameDir, "patches", PatchFileName);
            if (!File.Exists(path)) Log.Warn("the game patch is missing (" + path + "): the beta will try SEGA's old patch server");
        }

        public static Process Start(string gameDir, string server, Settings s)
        {
            string exe = FindExe(gameDir) ?? throw new FileNotFoundException(ExeName + " is not in " + gameDir);
            string xex = FindGame(gameDir) ?? throw new FileNotFoundException("The PSU beta (default.xex under content\\...\\534507E9) is not in " + gameDir);
            Log.KeepOld(Path.Combine(s.DataDir, "xenia.log"), Log.KeepXeniaLogs);
            var args = new StringBuilder();
            foreach (var f in XeniaLaunch.Flags) args.Append("--").Append(f[0]).Append('=').Append(Fill(f[1], server, s)).Append(' ');
            args.Append("--log_file=\"").Append(Path.Combine(s.DataDir, "xenia.log")).Append("\" ");
            if (s.XeniaArgs.Length > 0) args.Append(s.XeniaArgs).Append(' ');
            args.Append('"').Append(xex).Append('"');
            var psi = new ProcessStartInfo(exe, args.ToString()) { WorkingDirectory = gameDir, UseShellExecute = false };
            Log.Info("starting " + exe + " " + args);
            var p = Process.Start(psi);
            Job.Attach(p);
            return p;
        }
    }

    /// <summary>Ties the emulator we start to this program: if this program is closed, that emulator closes too (and only that one).</summary>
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
            catch (Exception e) { Log.Warn("could not tie the emulator to the launcher: " + e.Message); }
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
