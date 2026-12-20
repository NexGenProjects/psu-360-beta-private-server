using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GameLauncher.Generated;

namespace GameLauncher
{
    /// <summary>
    /// Writes the chosen settings into the player's own files: the emulator's config, the emulated console's settings,
    /// the launcher's game patch and the controller remap. A setting left at "As it is now" is not touched.
    /// </summary>
    public static class Apply
    {
        public const string Hash = "723BE9A611E5EC09";
        // 822171D4: the CharacterDetails handler's last copy of the server's 24 option bytes into the save (+0x5200): bl 82639F90 (memcpy)
        // Cave: the stores for the chosen options, 8 bytes each and a branch (moved 2026-12-19 from 82700230, where two or more options ran into the
        // run's code at 82700240; 8270F000 is free space in the range the mag and roll code run from, room for all 24)
        const uint OptionCopyCall = 0x822171D4, Memcpy = 0x82639F90, Cave = 0x8270F000, OptionsInPacket = 0x538;

        public static List<string> All(Store store, bool emulatorRunning)
        {
            var notes = new List<string>();
            Xenia(store, notes);
            if (emulatorRunning) notes.Add("The game is open: the resolution and widescreen settings apply the next time it starts.");
            else ConsoleFile(store, notes);
            GamePatch(store, notes);
            Controller(store, notes);
            return notes;
        }

        static IEnumerable<(Setting row, string value)> Chosen(Store store, string target)
        {
            foreach (var r in LauncherSettings.Rows.Where(r => r.Target == target))
            {
                string v = store.Get(r.Id);
                if (v != null && r.Values.Any(x => x[1] == v)) yield return (r, v);
            }
        }

        static void Xenia(Store store, List<string> notes)
        {
            if (!File.Exists(Paths.XeniaConfig)) { notes.Add("The emulator's settings file is missing; it is made the first time the game starts."); return; }
            string text = File.ReadAllText(Paths.XeniaConfig);
            string before = text;
            foreach (var (row, value) in Chosen(store, "xenia"))
            {
                var keys = row.Key.Split(',');
                var vals = keys.Length > 1 ? value.Split(',') : new[] { value };
                for (int i = 0; i < keys.Length; i++) text = SetKey(text, keys[i].Trim(), vals[i].Trim());
            }
            text = Hid(store, text);
            if (text != before) File.WriteAllText(Paths.XeniaConfig, text);
        }

        static string SetKey(string text, string key, string value)
        {
            var re = new Regex("^(" + Regex.Escape(key) + @"\s*=\s*)(""[^""]*""|[^\s#]+)", RegexOptions.Multiline);
            return re.IsMatch(text) ? re.Replace(text, m => m.Groups[1].Value + value, 1) : text;
        }

        static string GetKey(string text, string key)
        {
            var m = new Regex("^" + Regex.Escape(key) + @"\s*=\s*(""[^""]*""|[^\s#]+)", RegexOptions.Multiline).Match(text);
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>The remap needs the emulator's XInput reader (it loads our xinput1_4.dll); without a remap the emulator's own choice comes back.</summary>
        static string Hid(Store store, string text)
        {
            string now = GetKey(text, "hid");
            if (now == null) return text;
            if (RemapActive(store))
            {
                if (now != "\"xinput\"")
                {
                    store.HidBefore = now;
                    store.Save();
                    text = SetKey(text, "hid", "\"xinput\"");
                }
            }
            else if (!string.IsNullOrEmpty(store.HidBefore))
            {
                text = SetKey(text, "hid", store.HidBefore);
                store.HidBefore = "";
                store.Save();
            }
            return text;
        }

        // xenia src/xenia/kernel/xconfig.h: the user block starts at 0x8E6 in xconfig.settings; video_flags +0x30 (Widescreen 0x10000), av_pack_hdmi_sz +0x15C, av_pack_component_sz +0x160
        const int UserBlock = 0x8E6;
        static readonly Dictionary<string, int> ConsoleFields = new Dictionary<string, int>
        {
            { "av_pack_hdmi_sz", 0x15C }, { "av_pack_component_sz", 0x160 }, { "video_flags_widescreen", 0x30 },
        };

        static void ConsoleFile(Store store, List<string> notes)
        {
            var chosen = Chosen(store, "xconfig").ToList();
            if (chosen.Count == 0) return;
            if (!File.Exists(Paths.ConsoleSettings)) { notes.Add("The console settings file is missing; it is made the first time the game starts."); return; }
            var d = File.ReadAllBytes(Paths.ConsoleSettings);
            foreach (var (row, value) in chosen)
            {
                var keys = row.Key.Split(',');
                var vals = value.Split(',');
                for (int i = 0; i < keys.Length && i < vals.Length; i++)
                {
                    if (!ConsoleFields.TryGetValue(keys[i].Trim(), out int off) || UserBlock + off + 4 > d.Length) continue;
                    int at = UserBlock + off;
                    uint v = Convert.ToUInt32(vals[i].Trim(), vals[i].Trim().StartsWith("0x") ? 16 : 10);
                    if (keys[i].Trim() == "video_flags_widescreen")
                    {
                        uint flags = BE(d, at);
                        v = v != 0 ? flags | 0x10000u : flags & ~0x10000u;
                    }
                    d[at] = (byte)(v >> 24); d[at + 1] = (byte)(v >> 16); d[at + 2] = (byte)(v >> 8); d[at + 3] = (byte)v;
                }
            }
            File.WriteAllBytes(Paths.ConsoleSettings, d);
        }

        static uint BE(byte[] d, int at) => (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]);

        /// <summary>The launcher's own Xenia patch: the game options it sets as each character loads, and the radar and detail words.</summary>
        static void GamePatch(Store store, List<string> notes)
        {
            var words = new List<(uint addr, uint value, string why)>();
            var options = Chosen(store, "game_option").ToList();
            if (options.Count > 0)
            {
                // the server's option bytes are overwritten in the arrived packet (r31 + 0x538), then the game's own copy runs
                uint at = Cave;
                foreach (var (row, value) in options)
                {
                    int b = int.Parse(row.Key);
                    words.Add((at, 0x38000000u | byte.Parse(value), row.Label + ": li r0," + value));
                    words.Add((at + 4, 0x981F0000u | (uint)(OptionsInPacket + b), row.Label + ": stb r0,0x" + (OptionsInPacket + b).ToString("X") + "(r31)"));
                    at += 8;
                }
                words.Add((at, 0x48000000u | ((Memcpy - at) & 0x03FFFFFCu), "then the game's own copy (b 82639F90)"));
                words.Add((OptionCopyCall, 0x48000001u | ((Cave - OptionCopyCall) & 0x03FFFFFCu), "the option copy goes through the launcher's settings first (bl 82700230)"));
            }
            words.AddRange(CodeWords(store, "game_code"));
            WritePatch(Paths.PatchFile, words, "PSU Game Launcher settings", "Game options, radar size and detail level from Game Launcher.exe");
            // words that must win over the main patch's own (the roll button, added 2026-12-19): their own file, applied after it
            WritePatch(Paths.LatePatchFile, CodeWords(store, "game_code_late").ToList(), "PSU Game Launcher roll button", "The roll button chosen in Game Launcher.exe");
        }

        static IEnumerable<(uint addr, uint value, string why)> CodeWords(Store store, string target)
        {
            foreach (var (row, value) in Chosen(store, target))
                foreach (var w in value.Split(';'))
                {
                    var p = w.Split('=');
                    yield return (Convert.ToUInt32(p[0], 16), Convert.ToUInt32(p[1], 16), row.Label + ": " + row.Values.First(x => x[1] == value)[0]);
                }
        }

        /// <summary>One launcher patch file with these words; with none the file is taken away.</summary>
        static void WritePatch(string file, List<(uint addr, uint value, string why)> words, string name, string desc)
        {
            if (words.Count == 0)
            {
                if (File.Exists(file)) File.Delete(file);
                return;
            }
            var sb = new StringBuilder();
            sb.Append("# PSU Game Launcher: the settings chosen in the launcher (rewritten each time they are saved)\n");
            sb.Append("title_name = \"Phantasy Star Universe (online beta)\"\ntitle_id = \"534507E9\"\nhash = \"" + Hash + "\"\n\n");
            sb.Append("[[patch]]\n    name = \"" + name + "\"\n    desc = \"" + desc + "\"\n");
            sb.Append("    author = \"PSU 360 Beta Private Server\"\n    is_enabled = true\n");
            foreach (var w in words)
                sb.Append("\n    # " + w.why.Replace("\n", " ") + "\n    [[patch.be32]]\n        address = 0x" + w.addr.ToString("X8") + "\n        value = 0x" + w.value.ToString("X8") + "\n");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, sb.ToString().Replace("\n", "\r\n"));
        }

        public static bool RemapActive(Store store)
        {
            return LauncherSettings.Rows.Where(r => r.Target == "remap").Any(r => { var v = store.Get(r.Id); return v != null && v != r.Key; });
        }

        /// <summary>controller.ini, read by the xinput1_4.dll beside the emulator: one line per button, "button = what it does" (none = nothing).</summary>
        static void Controller(Store store, List<string> notes)
        {
            if (!RemapActive(store))
            {
                if (File.Exists(Paths.ControllerIni)) File.Delete(Paths.ControllerIni);
                return;
            }
            var sb = new StringBuilder("# PSU Game Launcher: controller buttons (button = what pressing it does in the game; none = nothing)\r\n");
            foreach (var r in LauncherSettings.Rows.Where(r => r.Target == "remap"))
                sb.Append(r.Key).Append(" = ").Append(store.Get(r.Id) ?? r.Key).Append("\r\n");
            Directory.CreateDirectory(Path.GetDirectoryName(Paths.ControllerIni));
            File.WriteAllText(Paths.ControllerIni, sb.ToString());
            if (!File.Exists(Path.Combine(Paths.GameDir, "xinput1_4.dll")))
                notes.Add("The controller remap file (xinput1_4.dll) is missing from the game folder, so the buttons stay as they are.");
        }
    }
}
