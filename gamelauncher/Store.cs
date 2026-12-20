using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace GameLauncher
{
    /// <summary>Where things are: the game folder (this exe's folder), the server beside it, and the launcher's own saved choices.</summary>
    public static class Paths
    {
        public static readonly string GameDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
        public static string ServerExe => Path.Combine(GameDir, "psu-private-server", "PSUPrivateServer.exe");
        public static string XeniaExe => Path.Combine(GameDir, "xenia_canary_netplay.exe");
        public static string XeniaConfig => Path.Combine(GameDir, "xenia-canary-netplay.config.toml");
        public static string ConsoleSettings => Path.Combine(GameDir, "xconfig.settings");
        public static string PatchFile => Path.Combine(GameDir, "patches", "534507E9 - Game Launcher.patch.toml");
        /// <summary>The launcher's words that must win over the main patch (game_code_late, added 2026-12-19: the roll button): Xenia applies the patch files
        /// in name order (FindFirstFile, NTFS: alphabetical), so this name sorts after "534507E9 - PSU Private Server.patch.toml".</summary>
        public static string LatePatchFile => Path.Combine(GameDir, "patches", "534507E9 - Roll Button.patch.toml");
        public static string DataDir
        {
            get
            {
                string melty = Environment.GetEnvironmentVariable("MELTY_NET_DIR");
                string d = !string.IsNullOrEmpty(melty) ? melty
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer");
                Directory.CreateDirectory(d);
                return d;
            }
        }
        public static string ControllerIni => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "controller.ini");
        public static string StoreFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "launcher.json");

        /// <summary>The beta's default.xex under content\...\534507E9.</summary>
        public static string FindGame()
        {
            string root = Path.Combine(GameDir, "content");
            if (!Directory.Exists(root)) return null;
            return Directory.EnumerateFiles(root, "default.xex", SearchOption.AllDirectories)
                .FirstOrDefault(f => f.IndexOf("\\534507E9\\", StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }

    /// <summary>The ports and extra emulator arguments, read the same way the server reads them (server.ini, then this PC's dev.ini).</summary>
    public static class Ports
    {
        public static int Api = PsuServer.Generated.Systems.XeniaApiPort;
        public static int Patch = PsuServer.Generated.Systems.PatchPort;
        public static string XeniaArgs = "";

        public static void Load()
        {
            var files = new[] { Path.Combine(Paths.DataDir, "server.ini"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "dev.ini") };
            foreach (var f in files)
            {
                if (!File.Exists(f)) continue;
                foreach (var raw in File.ReadAllLines(f))
                {
                    var line = raw.Trim().TrimStart('﻿');
                    if (line.StartsWith("#") || !line.Contains("=")) continue;
                    var k = line.Substring(0, line.IndexOf('=')).Trim().ToLowerInvariant();
                    var v = line.Substring(line.IndexOf('=') + 1).Trim();
                    if (k == "api_port" && int.TryParse(v, out int a)) Api = a;
                    if (k == "patch_port" && int.TryParse(v, out int p)) Patch = p;
                    if (k == "xenia_args") XeniaArgs = v;
                }
            }
        }
    }

    /// <summary>The launcher's own saved state: the last server typed, and each setting's choice (by its value, so the sheet can be reordered).</summary>
    public sealed class Store
    {
        public string LastServer = "";
        /// <summary>The Simulate players box (added 2026-11-16: off unless ticked) and how many.</summary>
        public bool SimulatePlayers = false;
        public int SimulateCount = 3;
        public Dictionary<string, string> Choices = new Dictionary<string, string>();
        /// <summary>The emulator's input setting before the launcher switched it to "xinput" for the controller remap, to put back when the remap is cleared.</summary>
        public string HidBefore = "";
        [ScriptIgnore] public string FilePath = Paths.StoreFile;

        public static Store Load(string path = null)
        {
            path = path ?? Paths.StoreFile;
            Store s = null;
            try
            {
                if (File.Exists(path)) s = new JavaScriptSerializer().Deserialize<Store>(File.ReadAllText(path));
            }
            catch { }
            s = s ?? new Store();
            s.Choices = s.Choices ?? new Dictionary<string, string>();
            s.FilePath = path;
            return s;
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this));
        }

        public string Get(string id) => Choices.TryGetValue(id, out var v) ? v : null;
    }
}
