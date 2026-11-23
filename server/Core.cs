using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace PsuServer
{
    /// <summary>server.log in the data folder, plus an optional listener (the launcher window).</summary>
    public static class Log
    {
        static readonly object gate = new object();
        static StreamWriter file;
        public static event Action<string> Line;
        public static bool Verbose = true;
        /// <summary>Set while the server handles a message from one of the launcher's simulated players: its INFO and DBG lines are left out (WARN stays).</summary>
        [ThreadStatic] public static bool QuietHere;

        public static void Open(string path)
        {
            Flush();
            lock (gate)
            {
                file?.Dispose();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                KeepOld(path, KeepServerLogs);
                file = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false), 1 << 16);
            }
            StartWriter();
        }

        public const int KeepServerLogs = 20, KeepXeniaLogs = 5;

        /// <summary>A log from an earlier run moves to logs\<name>-<when it ended>.log instead of being written over; only the newest few of each are kept.</summary>
        public static void KeepOld(string path, int keep)
        {
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length == 0) return;
                string dir = Path.Combine(Path.GetDirectoryName(path), "logs"), name = Path.GetFileNameWithoutExtension(path);
                Directory.CreateDirectory(dir);
                File.Move(path, Path.Combine(dir, name + "-" + File.GetLastWriteTime(path).ToString("yyyyMMdd-HHmmss") + Path.GetExtension(path)));
                foreach (var old in new DirectoryInfo(dir).GetFiles(name + "-*" + Path.GetExtension(path)).OrderByDescending(f => f.Name).Skip(keep)) old.Delete();
            }
            catch (IOException) { }     // another copy has it open: it is written over, as before
            catch (UnauthorizedAccessException) { }
        }

        public static void Info(string msg) { if (!QuietHere) Write("INFO", msg); }
        public static void Warn(string msg) { Write("WARN", msg); }
        public static void Debug(string msg) { if (Verbose && !QuietHere) Write("DBG ", msg, false); }
        /// <summary>Would a Debug line be written on this thread now (so a costly line, like a message's hex dump, is only built then).</summary>
        public static bool Wants => Verbose && !QuietHere;

        /// <summary>
        /// Lines wait here and a background thread writes them every LogFlushMs (net_rules.json log-flush; creator 2026-11-23: a line used to be
        /// written and flushed to disk under one lock as it happened, so every connection waited its turn). A WARN line, and the server stopping, write at once.
        /// </summary>
        static readonly Queue<string> waiting = new Queue<string>();
        static readonly object queueGate = new object();
        static Thread writer;

        static void Write(string level, string msg, bool show = true)
        {
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + level + " " + msg;
            lock (queueGate) waiting.Enqueue(line);
            if (level == "WARN") Flush();
            if (show) Line?.Invoke(line);
        }

        /// <summary>Writes every waiting line now.</summary>
        public static void Flush()
        {
            string[] lines;
            if (file == null) return;           // before Open: the lines wait for the file
            lock (queueGate)
            {
                if (waiting.Count == 0) return;
                lines = waiting.ToArray();
                waiting.Clear();
            }
            lock (gate)
            {
                if (file == null) return;
                try
                {
                    foreach (var l in lines) file.WriteLine(l);
                    file.Flush();
                }
                catch (IOException) { }
            }
        }

        static void StartWriter()
        {
            if (writer != null) return;
            writer = new Thread(() => { while (true) { Thread.Sleep(Generated.Systems.LogFlushMs); Flush(); } }) { IsBackground = true, Name = "log writer" };
            writer.Start();
            AppDomain.CurrentDomain.ProcessExit += (o, e) => Flush();
            AppDomain.CurrentDomain.UnhandledException += (o, e) => Flush();
        }

        static readonly HashSet<string> brief = new HashSet<string>(Generated.Systems.LogBrief);

        /// <summary>A message for the log: a full dump, or for the frequent ones (net_rules.json log-brief) one line with +0x2C..+0x50 in hex.</summary>
        public static string Message(string who, string way, byte[] p, int dump)
        {
            string cmd = Net.R.Cmd(p);
            if (!brief.Contains(cmd)) return who + " " + way + " " + cmd + " (" + p.Length + " bytes)\n" + Net.Hex.Dump(p, dump);
            const int From = 0x2C, To = 0x50;
            int end = Math.Min(p.Length, To);
            return who + " " + way + " " + cmd + " (" + p.Length + " bytes) brief " + (end > From ? BitConverter.ToString(p, From, end - From).Replace("-", "") : "");
        }
    }

    /// <summary>Folders and settings. The data folder is MELTY_NET_DIR when Melty sets it, else %LOCALAPPDATA%\PSUPrivateServer.</summary>
    public sealed class Settings
    {
        public string DataDir;
        public string GameDir;          // the Xenia PSU Private EMU folder (parent of this program's folder)
        public int ApiPort = Generated.Systems.XeniaApiPort;
        public int PatchPort = Generated.Systems.PatchPort;
        public int LoginPort = Generated.Systems.LoginPort;
        public int GamePort = Generated.Systems.GamePort;
        public int MaxPlayers = 12;
        public string MongoUri = "mongodb://localhost:27017";     // used when something answers there, json files otherwise
        public string MongoDb = "PSU";
        public string MongoCollection = "PSU";
        public string Motd = "Welcome to the PSU Private Server!\nGuardians Colony is open.";
        public string LastServer = "";
        public string XeniaArgs = "";    // extra emulator flags (dev.ini / server.ini), e.g. --log_level=3
        public bool DebugOverlay;        // debug_overlay = 1 in dev.ini: spawner notes in the chat, for working on maps
        public bool DebugMarkers;        // debug_markers = 1 in dev.ini: a solid marker at each spawner; off by default, since the lock-on picks them (blue, out of reach) over the creatures near them
        public string SheetsDir = "";    // sheets_dir in dev.ini: drops are read from these sheets at every kill, so the flow chart's edits count at once

        public static Settings Load(string[] args = null)
        {
            var s = new Settings();
            string melty = Environment.GetEnvironmentVariable("MELTY_NET_DIR");
            s.DataDir = !string.IsNullOrEmpty(melty) ? melty
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer");
            Directory.CreateDirectory(s.DataDir);
            string exeDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            s.GameDir = Directory.GetParent(exeDir).FullName;
            string ini = Path.Combine(s.DataDir, "server.ini");
            string dev = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "dev.ini");
            var lines = new List<string>();
            if (File.Exists(ini)) lines.AddRange(File.ReadAllLines(ini));
            if (File.Exists(dev)) lines.AddRange(File.ReadAllLines(dev));
            if (lines.Count > 0)
            {
                foreach (var raw in lines)
                {
                    var line = raw.Trim();
                    if (line.StartsWith("#") || !line.Contains("=")) continue;
                    var k = line.Substring(0, line.IndexOf('=')).Trim().ToLowerInvariant();
                    var v = line.Substring(line.IndexOf('=') + 1).Trim();
                    int n;
                    switch (k)
                    {
                        case "api_port": if (int.TryParse(v, out n)) s.ApiPort = n; break;
                        case "patch_port": if (int.TryParse(v, out n)) s.PatchPort = n; break;
                        case "login_port": if (int.TryParse(v, out n)) s.LoginPort = n; break;
                        case "game_port": if (int.TryParse(v, out n)) s.GamePort = n; break;
                        case "max_players": if (int.TryParse(v, out n)) s.MaxPlayers = Math.Max(2, n); break;
                        case "mongo_uri": s.MongoUri = v; break;
                        case "mongo_db": s.MongoDb = v; break;
                        case "mongo_collection": s.MongoCollection = v; break;
                        case "motd": s.Motd = v.Replace("\\n", "\n"); break;
                        case "last_server": s.LastServer = v; break;
                        case "game_dir": if (Directory.Exists(v)) s.GameDir = v; break;
                        case "xenia_args": s.XeniaArgs = v; break;
                        case "debug_overlay": s.DebugOverlay = v == "1"; break;
                        case "debug_markers": s.DebugMarkers = v == "1"; break;
                        case "sheets_dir": s.SheetsDir = v; break;
                    }
                }
            }
            if (args != null)
            {
                int gi = Array.IndexOf(args, "--game-dir");
                if (gi >= 0 && gi + 1 < args.Length && Directory.Exists(args[gi + 1])) s.GameDir = Path.GetFullPath(args[gi + 1]);
            }
            if (!File.Exists(ini))
            {
                File.WriteAllText(ini, string.Join("\r\n", new[] {
                    "# PSU Private Server settings (delete this file to reset)",
                    "max_players = 12",
                    "# player data goes to this MongoDB when one answers there, json files otherwise",
                    "# mongo_uri = mongodb://localhost:27017",
                    "# mongo_db = PSU",
                    "# mongo_collection = PSU",
                    "motd = Welcome to the PSU Private Server!\\nGuardians Colony is open.",
                    "" }));
            }
            return s;
        }

        public void SaveLastServer(string server)
        {
            string ini = Path.Combine(DataDir, "server.ini");
            var lines = File.Exists(ini) ? File.ReadAllLines(ini).Where(l => !l.Trim().StartsWith("last_server")).ToList() : new List<string>();
            lines.Add("last_server = " + server);
            File.WriteAllLines(ini, lines);
            LastServer = server;
        }
    }

    /// <summary>Melty's contract: melty.properties (join=, written by Melty), melty.log (lines Melty reads), test-mode checks.</summary>
    public static class Melty
    {
        public const string Slug = "psu-360-beta-private-server";
        static string logPath;
        static string checksPath;
        static readonly HashSet<string> reported = new HashSet<string>();
        public static bool TestMode { get; private set; }
        public static Dictionary<string, string> Props = new Dictionary<string, string>();

        public static void Init(string dataDir)
        {
            logPath = Path.Combine(dataDir, "melty.log");
            File.WriteAllText(logPath, "");
            string props = Path.Combine(dataDir, "melty.properties");
            if (File.Exists(props))
            {
                foreach (var raw in File.ReadAllLines(props))
                {
                    int i = raw.IndexOf('=');
                    if (i > 0) Props[raw.Substring(0, i).Trim()] = raw.Substring(i + 1).Trim();
                }
            }
            string test = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Melty", "test", Slug + ".json");
            if (File.Exists(test))
            {
                try
                {
                    var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(test));
                    if (d != null && d.TryGetValue("checks", out var c) && c is string cp && cp.Length > 0)
                    {
                        checksPath = cp;
                        TestMode = true;
                        Log.Info("Melty test mode: checks go to " + cp);
                    }
                }
                catch (Exception e) { Log.Warn("test file unreadable: " + e.Message); }
            }
        }

        public static string Join { get { return Props.TryGetValue("join", out var j) ? j : ""; } }

        public static void WriteLine(string line)
        {
            Log.Info(line);
            try { File.AppendAllText(logPath, line + "\r\n"); } catch { }
        }

        public static void Pass(string check)
        {
            lock (reported)
            {
                if (!TestMode || !reported.Add(check)) return;
                try { File.AppendAllText(checksPath, "pass " + check + "\n"); } catch { }
                Log.Info("test check passed: " + check);
            }
        }

        public static void Fail(string check, string why)
        {
            lock (reported)
            {
                if (!TestMode || !reported.Add(check)) return;
                try { File.AppendAllText(checksPath, "fail " + check + ": " + why + "\n"); } catch { }
                Log.Warn("test check failed: " + check + ": " + why);
            }
        }
    }

    public static class NetUtil
    {
        /// <summary>The address friends should use: a VPN (Tailscale/Radmin/ZeroTier/Hamachi) address first, then LAN.</summary>
        public static string BestHostAddress()
        {
            var vpn = new List<string>();
            var lan = new List<string>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                string name = (ni.Name + " " + ni.Description).ToLowerInvariant();
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var b = ua.Address.GetAddressBytes();
                    if (b[0] == 169 && b[1] == 254) continue;
                    bool isVpn = name.Contains("tailscale") || name.Contains("radmin") || name.Contains("zerotier") || name.Contains("hamachi") || b[0] == 100 && (b[1] & 0xC0) == 64;
                    (isVpn ? vpn : lan).Add(ua.Address.ToString());
                }
            }
            return vpn.Concat(lan).FirstOrDefault() ?? "127.0.0.1";
        }

        public static List<string> AllAddresses()
        {
            var all = new List<string>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork) all.Add(ua.Address.ToString());
            }
            return all;
        }

        public static string Resolve(string host)
        {
            if (IPAddress.TryParse(host, out var ip)) return ip.ToString();
            try { return Dns.GetHostAddresses(host).First(a => a.AddressFamily == AddressFamily.InterNetwork).ToString(); }
            catch { return host; }
        }
    }
}
