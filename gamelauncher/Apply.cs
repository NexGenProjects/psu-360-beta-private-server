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
            MapCopies(notes);
            Songs(notes);
            CelShading(store, notes);
            GameFiles(store, notes, emulatorRunning);
            return notes;
        }

        /// <summary>
        /// The cel shading setting's shader file (added 2026-12-23), made from this PC's own copy of the game's file by CelShaders, only when the setting
        /// is on. The original is never changed; without the made file the game loads the original and looks as before.
        /// </summary>
        static void CelShading(Store store, List<string> notes)
        {
            string value = store.Get("cel-shading");
            if (value == null || !value.Contains("0x825F1C00=") || value.Contains("0x825F1C00=0x4BFD3A21")) return;      // not chosen, or Off: the game's own call
            string xex = Paths.FindGame();
            if (xex == null) return;
            if (!CelShaders.Ensure(Path.Combine(Path.GetDirectoryName(xex), "DATA", "Module", "Shader"), out var note)) notes.Add("Cel shading could not be set up, the game will look as before: " + note);
        }

        /// <summary>Where GameFiles keeps the game's own copies, in the game's DATA folder (added 2026-12-22).</summary>
        public const string GameFileBackup = "Game Launcher backup";

        /// <summary>
        /// Optional sets of game files (launcher_settings target game_file, added 2026-12-22: the AOTI title subtitle). The key names a folder in
        /// the game's DATA holding ready-made copies of DATA files (e.g. "AOTI title": ga_title*.nbl with "Ambition of the Illuminus" for
        /// "World Premiere"). "on" puts each copy in place, keeping the game's own once in DATA\Game Launcher backup\&lt;key&gt;; "off" puts the kept
        /// copy back. A file that is neither the copy nor the kept one (changed since by something else) is left alone and named. Not while the
        /// game is open (it has the files loaded).
        /// </summary>
        static void GameFiles(Store store, List<string> notes, bool emulatorRunning)
        {
            var chosen = Chosen(store, "game_file").ToList();
            if (chosen.Count == 0) return;
            string xex = Paths.FindGame();
            if (xex == null) return;
            string data = Path.Combine(Path.GetDirectoryName(xex), "DATA");
            foreach (var (row, value) in chosen)
            {
                string set = Path.Combine(data, row.Key), keep = Path.Combine(data, GameFileBackup, row.Key);
                if (!Directory.Exists(set)) { notes.Add(row.Label + ": the folder DATA\\" + row.Key + " isn't there, so the game's files stay as they are."); continue; }
                int changed = 0;
                foreach (string copy in Directory.GetFiles(set))
                {
                    string name = Path.GetFileName(copy), live = Path.Combine(data, name), own = Path.Combine(keep, name);
                    try
                    {
                        if (!File.Exists(live)) continue;
                        bool isCopy = SameBytes(live, copy);
                        bool want = value == "on" ? !isCopy : isCopy && File.Exists(own);
                        if (!want) continue;
                        if (emulatorRunning) { notes.Add(row.Label + ": close the game first; its files change the next time the settings are saved."); break; }
                        if (value == "on")
                        {
                            if (File.Exists(own) && !SameBytes(live, own)) { notes.Add(row.Label + ": " + name + " has changed since its copy was kept, so it was left alone."); continue; }
                            if (!File.Exists(own)) { Directory.CreateDirectory(keep); File.Copy(live, own); }
                            File.Copy(copy, live, true);
                        }
                        else File.Copy(own, live, true);
                        changed++;
                    }
                    catch (Exception ex) { notes.Add(row.Label + ": couldn't change " + name + " (" + ex.Message + ")."); }
                }
                if (changed > 0) notes.Add(row.Label + ": " + (value == "on" ? "put in place " : "put the game's own back in ") + changed + " file(s).");
            }
        }

        /// <summary>Two files with the same bytes (the length first). Added 2026-12-22.</summary>
        static bool SameBytes(string a, string b)
        {
            if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
            return File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
        }

        /// <summary>
        /// Disc maps the server loads under another area's code (zones.json copy_of, e.g. Clad 6: PSPI's full lobby xf_sn_sn8256_00 as xf_sn_cg8116_00,
        /// a town where weapons stay away): made beside the original in DATA\Scene (or Scene2) by the DLC Importer's merge (with Clad 6's doors) when
        /// dev\DLC Importer.exe is there, else copied; made again when its source changes (dst + ".from"). Added 2026-12-20, the source check 2026-12-21.
        /// </summary>
        static void MapCopies(List<string> notes)
        {
            string xex = Paths.FindGame();
            if (xex == null) return;
            string data = Path.Combine(Path.GetDirectoryName(xex), "DATA");
            foreach (var c in LauncherSettings.MapCopies)
            {
                try
                {
                    string src = new[] { "Scene", "Scene2" }.Select(f => Path.Combine(data, f, c[0] + ".nbl")).FirstOrDefault(File.Exists);
                    if (src == null) { notes.Add("The map " + c[0] + " isn't in the game's files, so " + c[1] + " can't be made."); continue; }
                    string dst = Path.Combine(Path.GetDirectoryName(src), c[1] + ".nbl");
                    string mark = dst + ".from", had = File.Exists(mark) ? File.ReadAllText(mark).Trim() : null;
                    string importer = Path.Combine(Paths.GameDir, "dev", "DLC Importer.exe");
                    string made = c.Length > 2 && c[2] != "" ? c[0] + " " + c[2] : c[0];                   // the source and the stamp of its merge rows
                    if (File.Exists(dst) && had == made) continue;                                          // made from this source by the DLC Importer's merge as it is now
                    if (File.Exists(dst) && had == "copy " + c[0] && !File.Exists(importer)) continue;      // a plain copy, and no importer to do better
                    if (File.Exists(importer) && Merge(importer, Path.GetDirectoryName(data), dst))
                    {
                        File.WriteAllText(mark, made);
                        notes.Add("Made " + c[1] + ".nbl from " + c[0] + ".nbl with the DLC Importer (its doors added).");
                        continue;
                    }
                    if (c[1].StartsWith("xf_sn_cm")) { notes.Add(c[1] + ".nbl needs the DLC Importer, so Your Room stays the beta's."); continue; }      // a plain copy would be a room without an exit (added 2026-12-25)
                    File.Copy(src, dst, true);
                    File.WriteAllText(mark, "copy " + c[0]);
                    notes.Add("Made " + c[1] + ".nbl from " + c[0] + ".nbl.");
                }
                catch (Exception ex) { notes.Add("Couldn't make " + c[1] + ".nbl: " + ex.Message); }
            }
        }

        /// <summary>
        /// Runs the DLC Importer's map merges (dlc_import.json map_merges) on the game's content folder, hidden, up to two minutes; true when it
        /// wrote dst. A copy is remembered in dst + ".from" (the source's name and gen.py's stamp of its dlc_import.json map_merges rows), so a changed source or merge row makes it again. Added 2026-12-21.
        /// </summary>
        static bool Merge(string importer, string content, string dst) => Import(importer, content, dst, "pspi", "--map-merges");

        /// <summary>
        /// Songs from the player's own PSP disc (sheets/dlc_import.json songs, e.g. Clad 6's), made in DATA by the DLC Importer's --songs when one is
        /// missing (about 20 seconds, once). Without the importer or the disc the place is silent. Added 2026-12-24.
        /// </summary>
        static void Songs(List<string> notes)
        {
            string xex = Paths.FindGame();
            if (xex == null) return;
            string content = Path.GetDirectoryName(xex), importer = Path.Combine(Paths.GameDir, "dev", "DLC Importer.exe");
            foreach (var s in LauncherSettings.Songs)
            {
                string dst = Path.Combine(content, "DATA", s[0]);
                if (File.Exists(dst)) continue;
                if (File.Exists(importer) && Import(importer, content, dst, s[1], "--songs")) notes.Add("Made the song " + s[0] + " from your own disc with the DLC Importer.");
                else notes.Add("The song " + s[0] + " isn't in the game's files and couldn't be made (it needs dev\\DLC Importer.exe and the disc in its folder), so its place is silent.");
            }
        }

        /// <summary>Runs one step of the DLC Importer, hidden, up to two minutes; true when it wrote dst.</summary>
        static bool Import(string importer, string content, string dst, string source, string step)
        {
            try
            {
                var start = DateTime.UtcNow.AddSeconds(-2);
                var psi = new System.Diagnostics.ProcessStartInfo(importer, source + " \"" + content + "\" " + step)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true,
                    WorkingDirectory = Path.GetDirectoryName(importer)
                };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    p.StandardInput.Close();
                    p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(120000)) { try { p.Kill(); } catch { } return false; }
                }
                return File.Exists(dst) && File.GetLastWriteTimeUtc(dst) >= start;
            }
            catch { return false; }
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
