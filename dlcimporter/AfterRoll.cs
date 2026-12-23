using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace NpcViewer
{
    /// <summary>
    /// After the roll (added 2026-12-22): Roll.Install writes ga_PlyCommon.nbl and ga_tbl.nbl again from the game's own packs in
    /// DATA/DLC-PSPI/backup (and copies ga_window.nbl / ga_window_w.nbl back with the PSPI bar off), so what other tools added to them since
    /// (clothes and CAST pieces, faces, skill art and whip moves, mag icons) is gone. This runs
    /// tools/reapply_after_roll.py from the source checkout after every roll that was not --dry, which puts those back (backup first, every step
    /// twice to show it is idempotent; it adds only what is missing, so a roll that changed nothing costs only the time).
    /// The checkout is found through PSU_REAPPLY_AFTER_ROLL (the script's path) or dev.ini's sheets_dir (%LOCALAPPDATA%\PSUPrivateServer\dev.ini,
    /// its parent's tools folder). Without either, or with --no-reapply, it only says what to run. Python on PATH ("python", else "py -3").
    /// </summary>
    static class AfterRoll
    {
        static readonly string[] Packs = { "ga_PlyCommon.nbl", "ga_tbl.nbl", "ga_window.nbl", "ga_window_w.nbl" };
        const string Script = "reapply_after_roll.py";

        /// <summary>SHA-256 of the four packs the roll can write ("" for a missing one).</summary>
        public static Dictionary<string, string> Hashes(string data)
        {
            var h = new Dictionary<string, string>();
            using (var sha = SHA256.Create())
                foreach (var p in Packs)
                {
                    string path = Path.Combine(data, p);
                    h[p] = File.Exists(path) ? BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "") : "";
                }
            return h;
        }

        static string FindScript()
        {
            string env = Environment.GetEnvironmentVariable("PSU_REAPPLY_AFTER_ROLL");
            if (!string.IsNullOrEmpty(env)) return File.Exists(env) ? env : null;
            string ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "dev.ini");
            if (!File.Exists(ini)) return null;
            foreach (var line in File.ReadAllLines(ini))
            {
                int eq = line.IndexOf('=');
                if (eq < 0 || line.Substring(0, eq).Trim().TrimStart('\uFEFF') != "sheets_dir") continue;
                string sheets = line.Substring(eq + 1).Trim();
                if (sheets.Length == 0) return null;
                string path = Path.GetFullPath(Path.Combine(sheets, "..", "tools", Script));
                return File.Exists(path) ? path : null;
            }
            return null;
        }

        static int Python(string script, string data)
        {
            foreach (var (exe, first) in new[] { ("python", ""), ("py", "-3 ") })
            {
                try
                {
                    var psi = new ProcessStartInfo(exe, first + "-I \"" + script + "\" --data \"" + data + "\"") { UseShellExecute = false };
                    using (var p = Process.Start(psi)) { p.WaitForExit(); return p.ExitCode; }
                }
                catch (System.ComponentModel.Win32Exception) { }      // not on PATH: the next one
            }
            return -1;
        }

        /// <summary>What the roll changed and what was done about it.</summary>
        public static Dictionary<string, object> Run(string game, Dictionary<string, string> before, bool dry, string[] args)
        {
            string data = Path.Combine(game, "DATA");
            var after = Hashes(data);
            var changed = Packs.Where(p => before[p] != after[p]).ToArray();
            var said = new Dictionary<string, object> { ["packs the roll wrote"] = changed };
            if (dry) { said["reapply"] = "dry run: nothing written"; return said; }
            // run even when no pack changed: an earlier roll (--no-reapply, or a stopped re-apply) may have left the imports out; every step adds only what is missing
            string packs = changed.Length > 0 ? string.Join(", ", changed) : "ga_PlyCommon.nbl, ga_tbl.nbl, ga_window.nbl, ga_window_w.nbl (unchanged by this roll)";
            string script = FindScript();
            string how = "python -I tools/" + Script + " --data \"" + data + "\" (in the source checkout)";
            if (args.Contains("--no-reapply")) { said["reapply"] = "skipped (--no-reapply): the imports in " + packs + " stay out until you run " + how; return said; }
            if (script == null) { said["reapply"] = "WARNING: the roll writes " + packs + " from DLC-PSPI/backup, so the imports in them are gone; no " + Script + " found (dev.ini sheets_dir or PSU_REAPPLY_AFTER_ROLL): run " + how; return said; }
            Console.WriteLine("After the roll (" + packs + "): putting this PC's imports back with " + script);
            int code = Python(script, data);
            said["reapply"] = code == 0 ? "done (" + script + ")" : code == -1 ? "WARNING: no python on PATH: run " + how : "WARNING: " + Script + " stopped (exit " + code + "): see above, then run " + how;
            return said;
        }
    }
}
