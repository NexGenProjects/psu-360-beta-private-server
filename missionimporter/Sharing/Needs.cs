using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using NpcViewer;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// What a shared mission needs besides what travels with it (added 2026-12-24: 'share the actual required dependency for the map and anything it needs ...
    /// kinda like a community halo forge'). A pack carries everything its maker made: the mission, its picture and its imported models. Maps, enemies and music
    /// that belong to another Phantasy Star game are Sega's, so they are named, with the game they come from, and added from the player's own copy of that game
    /// by the DLC Importer (sheets/dlc_import.json); they are never in a pack.
    /// </summary>
    public static class Needs
    {
        /// <summary>A game the DLC Importer takes maps from: its id there, the folder under DATA with its maps.json, and where the player's own copy goes.</summary>
        public sealed class Game { public string Id, Out, Name, Put; }
        public static readonly Game[] Games =
        {
            new Game { Id = "xbox360-full", Out = "DLC-Base-360", Name = "Phantasy Star Universe (Xbox 360)", Put = @"DLC Importer\Full Game Files To Import\PSU XBOX 360 Files To Import\PSU Original\XEX\DATA" },
            new Game { Id = "aoti-360", Out = "DLC-AOTI-360", Name = "Ambition of the Illuminus (Xbox 360)", Put = @"DLC Importer\Full Game Files To Import\PSU AOTI Files To Import" },
            new Game { Id = "psp", Out = "DLC-PSP", Name = "Phantasy Star Portable", Put = @"DLC Importer\Demo Files To Import\PSP Files To Import\Phantasy Star Portable DLC" },
            new Game { Id = "pspi", Out = "DLC-PSPI", Name = "Phantasy Star Portable 2 Infinity", Put = @"DLC Importer\Full Game Files To Import\PSPI Files To Import" },
            new Game { Id = "clementine", Out = "DLC-Clementine", Name = "Phantasy Star Universe (PC)", Put = null },
        };
        public static Game GameOf(string id) => Games.FirstOrDefault(g => g.Id == id);

        public sealed class Need { public string Kind, Name; public Game From; public bool Have; public string Says => Name + (From != null ? " (from " + From.Name + ")" : ""); }

        static readonly object sync = new object();
        static string readFrom;
        static Dictionary<string, string> sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static HashSet<string> here = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The maps on this PC and the games they came from, read again: after the DLC Importer ran.</summary>
        public static void Reread() { lock (sync) readFrom = null; }

        static void Read(string data)
        {
            lock (sync)
            {
                if (readFrom == data) return;
                var from = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var maps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var g in Games)
                    try
                    {
                        string f = Path.Combine(data, g.Out, "maps.json");
                        if (!File.Exists(f)) continue;
                        var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(f));
                        foreach (Dictionary<string, object> m in (object[])root["maps"]) from[m["name"].ToString()] = g.Id;
                    }
                    catch { }
                foreach (var s in new[] { "Scene", "Scene2" }) try { foreach (var f in Directory.EnumerateFiles(Path.Combine(data, s), "*.nbl")) maps.Add(Path.GetFileNameWithoutExtension(f)); } catch { }
                sources = from; here = maps; readFrom = data;
            }
        }

        /// <summary>The game a map on this PC was imported from (its DLC Importer id), or null: the beta's own.</summary>
        public static string SourceOf(string data, string map) { if (data == null || map == null) return null; Read(data); lock (sync) return sources.TryGetValue(map, out var s) ? s : null; }

        /// <summary>What a mission uses that isn't in its pack, for the manifest: its enemies, and its music files.</summary>
        public static void Note(Mission m, MissionPack.Manifest man)
        {
            man.enemies = m.Enemies.SelectMany(g => g.Enemies).Select(e => e.Enemy).Where(e => !string.IsNullOrEmpty(e)).Distinct().OrderBy(e => e).ToList();
            man.music = m.Blocks.Where(b => b.Music >= 0).Select(b => PsuServer.Generated.Zones.MusicTracks.FirstOrDefault(t => t.Track == b.Music)?.File).Where(f => f != null).Distinct().OrderBy(f => f).ToList();
        }

        /// <summary>Everything a pack names, and whether this PC has it.</summary>
        public static List<Need> Of(MissionPack.Manifest man, string data, Dictionary<string, PspMaps.Installed> psp)
        {
            var list = new List<Need>();
            if (data != null) Read(data);
            foreach (var m in man.maps ?? new List<MissionFile.MapRef>())
            {
                bool isPsp = !string.IsNullOrEmpty(m.Psp);
                string id = m.Source ?? (isPsp ? m.Psp.StartsWith("DLC-PSPI/", StringComparison.OrdinalIgnoreCase) ? "pspi" : "psp" : null);
                bool have; lock (sync) have = data != null && (isPsp ? psp.ContainsKey(m.Psp) : here.Contains(m.File ?? ""));
                list.Add(new Need { Kind = "map", Name = string.IsNullOrEmpty(m.Label) ? m.File : m.File + ", " + m.Label, From = GameOf(id), Have = have });
            }
            if (MissionData.Enemies.Count > 0)
                foreach (var e in man.enemies ?? new List<string>())
                {
                    var known = MissionData.Enemies.FirstOrDefault(x => x.Id == e);
                    list.Add(new Need { Kind = "enemy", Name = known.Name ?? e, Have = known.Id != null });
                }
            foreach (var f in man.music ?? new List<string>())
                if (System.Text.RegularExpressions.Regex.IsMatch(f ?? "", @"^xa_\w{1,60}\.adx$")) list.Add(new Need { Kind = "music", Name = f, Have = data != null && File.Exists(Path.Combine(data, f)) });
            return list;
        }

        /// <summary>One line for the list: ready, or what is missing.</summary>
        public static string Line(List<Need> needs, out bool ready)
        {
            var maps = needs.Where(n => n.Kind == "map" && !n.Have).ToList(); int foes = needs.Count(n => n.Kind == "enemy" && !n.Have);
            ready = maps.Count == 0 && foes == 0;
            if (ready) return needs.Any(n => !n.Have) ? "Ready to play (some music missing)" : "Ready to play: this PC has all it needs";
            var from = maps.Where(m => m.From != null).Select(m => m.From.Name).Distinct().ToList();
            return "Needs " + string.Join(" and ", new[] { maps.Count == 0 ? null : maps.Count + " map" + (maps.Count == 1 ? "" : "s") + (from.Count > 0 ? " from " + string.Join(", ", from) : " this PC lacks"), foes == 0 ? null : "a newer Level Editor (enemies)" }.Where(x => x != null));
        }

        // ---------------- models converted by themselves
        /// <summary>
        /// Converts every imported model that isn't yet (or was converted at another size), as Convert to low poly does with its own settings, so sharing takes them
        /// along without a step before it. One whose file is gone keeps the package it has. Returns what was done; throws, naming it, for one that can't be.
        /// </summary>
        public static List<string> ConvertModels(Mission m, string data) => ConvertModels(m.Models, data);

        /// <summary>The same for these models only (Import model converts the one it placed; added 2026-12-24).</summary>
        public static List<string> ConvertModels(IEnumerable<ModelSpot> models, string data)
        {
            var said = new List<string>();
            foreach (var same in models.Where(s => !s.IsConverted).GroupBy(s => (s.Source ?? "").ToLowerInvariant() + "|" + s.Size.ToString("R")).ToList())
            {
                var s = same.First();
                if (string.IsNullOrEmpty(s.Source) || !File.Exists(s.Source))
                {
                    if (same.All(x => !string.IsNullOrEmpty(x.Package) && File.Exists(x.Package))) { said.Add(s.Id + ": its model file is gone, so it goes as it was converted before."); continue; }
                    throw new InvalidOperationException("The model " + s.Id + " can't be converted: its file " + Path.GetFileName(s.Source ?? "") + " isn't on this PC any more. Import it again, or remove it from the mission.");
                }
                var src = ModelImport.Load(s.Source);
                src.ScaleAndStand(s.Size);
                var opt = new LowPolyOptions();
                var low = LowPoly.Reduce(src, opt.MaxTriangles, opt.MaxVertices);
                string dir = Path.Combine(data ?? Path.GetDirectoryName(s.Source), "Custom Models"), stem = LowPoly.GameName(Path.GetFileNameWithoutExtension(s.Source)), name = stem, path = Path.Combine(dir, name + ".nbl");
                var pkg = LowPoly.WritePackage(low, name, opt, out _);
                // a name another model has gets a number; the same model converted again keeps its file. The stem is cut to make room for the number: a long name was
                // cut back to itself and this never ended (2026-12-24)
                for (int i = 2; File.Exists(path) && !same.Any(x => path.Equals(x.Package, StringComparison.OrdinalIgnoreCase)) && !File.ReadAllBytes(path).SequenceEqual(pkg); i++)
                {
                    string end = "_" + i;
                    name = stem.Substring(0, Math.Min(stem.Length, 22 - end.Length)).TrimEnd('_') + end; path = Path.Combine(dir, name + ".nbl");
                    pkg = LowPoly.WritePackage(low, name, opt, out _);
                }
                LowPoly.ReadBack(pkg, out _);      // throws when the game's reader couldn't take it
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(path, pkg);
                ModelCache.Forget(path);
                foreach (var x in same) { x.Package = path; x.GameName = name; x.Triangles = low.Tris.Count; x.ConvertedSize = x.Size; }
                said.Add(Path.GetFileName(s.Source) + " converted (" + low.Tris.Count + " triangles)");
            }
            return said;
        }
    }

    /// <summary>What a mission still needs, and a button a game to add it from the player's own copy with the DLC Importer (added 2026-12-24).</summary>
    public sealed class NeedsForm : Form
    {
        static readonly Color Bg = Color.FromArgb(24, 25, 31), Fore = Color.FromArgb(228, 228, 236), Muted = Color.FromArgb(150, 152, 168), Warn = Color.FromArgb(240, 190, 80);
        readonly Func<List<Needs.Need>> look; readonly string data;
        readonly FlowLayoutPanel body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(14, 12, 14, 8) };
        bool running;

        /// <summary>DialogResult.OK: everything is here now, or the player wants it anyway.</summary>
        public NeedsForm(string mission, string data, Func<List<Needs.Need>> look)
        {
            this.look = look; this.data = data;
            Text = "What " + mission + " needs"; Width = 640; Height = 470; MinimumSize = new Size(480, 320); StartPosition = FormStartPosition.CenterParent; MinimizeBox = false;
            BackColor = Bg; ForeColor = Fore; Font = new Font("Segoe UI", 9f);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
            bottom.Controls.Add(Button("Cancel", (s, e) => { DialogResult = DialogResult.Cancel; }));
            bottom.Controls.Add(Button("Set it up anyway", (s, e) => { DialogResult = DialogResult.OK; }));
            Controls.Add(body); Controls.Add(bottom);
            FormClosing += (s, e) => { if (running) { e.Cancel = true; MessageBox.Show(this, "The DLC Importer is still working: wait until its window closes.", Text); } };
            Fill();
        }

        Button Button(string t, EventHandler click)
        {
            var b = new Button { Text = t, AutoSize = true, Height = 28, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(48, 50, 62), ForeColor = Fore, Margin = new Padding(0, 0, 8, 4) };
            b.FlatAppearance.BorderColor = Color.FromArgb(80, 82, 100); b.Click += click; return b;
        }
        void Line(string t, Color c, bool bold = false) => body.Controls.Add(new Label { Text = t, AutoSize = true, MaximumSize = new Size(570, 0), ForeColor = c, Font = bold ? new Font(Font, FontStyle.Bold) : Font, Margin = new Padding(0, 0, 0, 6) });

        void Fill()
        {
            body.Controls.Clear();
            var miss = look().Where(n => !n.Have).ToList();
            if (!miss.Any(n => n.Kind != "music")) { DialogResult = DialogResult.OK; return; }
            Line("The mission and its models are here. These parts come from other Phantasy Star games, so they are added from your own copy of the game:", Fore);
            foreach (var g in miss.Where(n => n.Kind == "map").GroupBy(n => n.From?.Id))
            {
                var game = g.First().From;
                Line(game == null ? "Maps this PC doesn't have" : game.Name, Warn, true);
                Line(string.Join("\n", g.Take(8).Select(n => n.Name)) + (g.Count() > 8 ? "\nand " + (g.Count() - 8) + " more" : ""), Muted);
                if (game == null) { Line("The pack doesn't say which game they are from (it was made with an older Level Editor).", Muted); continue; }
                var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 10) };
                string put = game.Put == null || data == null ? null : Path.Combine(Path.GetDirectoryName(data.TrimEnd('\\', '/')), game.Put), exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DLC Importer.exe");
                if (File.Exists(exe)) row.Controls.Add(Button("Add them from my copy", async (s, e) => await Run(exe, game)));
                if (put != null) row.Controls.Add(Button("Open the folder my copy goes in", (s, e) => { try { Directory.CreateDirectory(put); Process.Start(put); } catch (Exception x) { MessageBox.Show(this, x.Message, Text); } }));
                body.Controls.Add(row);
            }
            var foes = miss.Where(n => n.Kind == "enemy").ToList();
            if (foes.Count > 0) { Line("Enemies this Level Editor doesn't know", Warn, true); Line(string.Join(", ", foes.Select(f => f.Name)) + ". Update the Level Editor and the server to get them.", Muted); }
            var music = miss.Where(n => n.Kind == "music").ToList();
            if (music.Count > 0) Line("Music missing (the mission still plays): " + string.Join(", ", music.Select(f => f.Name)), Muted);
        }

        async Task Run(string exe, Needs.Game game)
        {
            if (running) return;
            running = true; Enabled = false;
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(exe, game.Id) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) })) await Task.Run(() => p.WaitForExit());
                Needs.Reread();
            }
            catch (Exception e) { MessageBox.Show(this, "The DLC Importer couldn't run: " + e.Message, Text); }
            running = false; Enabled = true;
            int was = look().Count(n => !n.Have);
            Fill();
            if (DialogResult == DialogResult.None && was > 0) MessageBox.Show(this, "Some are still missing. Is your copy of " + game.Name + " in its folder? Open the folder my copy goes in shows where.", Text);
        }
    }

    /// <summary>Which missions in the list came from which creator's pack, so a newer pack by the same creator updates the mission instead of doubling it (added 2026-12-24).</summary>
    public static class Taken
    {
        public sealed class Row { public string Mission { get; set; } public string Shared { get; set; } public string Fingerprint { get; set; } public string Id { get; set; } public string Created { get; set; } }
        static readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public static string PathOf => Path.Combine(Environment.GetEnvironmentVariable("PSU_SHARE_CHECK") is string c && c.Length > 0 ? c : Path.GetDirectoryName(ShareSettings.PathOf), "shared-missions-taken.json");
        public static List<Row> Load() { try { if (File.Exists(PathOf)) return js.Deserialize<List<Row>>(File.ReadAllText(PathOf)) ?? new List<Row>(); } catch { } return new List<Row>(); }
        /// <summary>The missions here that came from somebody else's pack, by their name here, and whose they are (added 2026-12-25: sharing all of one's missions had theirs ticked too).</summary>
        public static Dictionary<string, string> FromOthers()
        {
            var who = new Dictionary<string, Trust.Row>();
            foreach (var t in Trust.Load()) if (t.Fingerprint != null) who[t.Fingerprint] = t;
            var from = new Dictionary<string, string>();
            foreach (var r in Load())
            {
                Trust.Row t = null;
                if (r.Mission == null || r.Fingerprint != null && who.TryGetValue(r.Fingerprint, out t) && t.Mine) continue;
                from[r.Mission] = t?.Name ?? "another player";
            }
            return from;
        }
        /// <summary>The mission made of this creator's pack of that name, when there is one.</summary>
        public static Row Of(string shared, string fingerprint) => Load().FirstOrDefault(r => r.Shared == shared && r.Fingerprint == fingerprint);
        /// <summary>Whether a pack, or any version or part of it, was set up on this PC (rows: Load; added 2026-12-26: only then can it be rated).</summary>
        public static bool Has(List<Row> rows, SharedPack p)
        {
            var parts = MissionSet.Is(p.Manifest) ? new HashSet<string>(p.Manifest.missions) : null;
            return rows.Any(r => r.Fingerprint == p.Fingerprint && (r.Id == p.Id || (parts?.Contains(r.Shared) ?? r.Shared == p.Manifest.name)));
        }
        public static void Note(string mission, MissionPack.Manifest man, string id)
        {
            var l = Load(); l.RemoveAll(r => r.Mission == mission || r.Shared == man.name && r.Fingerprint == man.creator.fingerprint);
            l.Add(new Row { Mission = mission, Shared = man.name, Fingerprint = man.creator.fingerprint, Id = id, Created = man.created });
            try { File.WriteAllText(PathOf, js.Serialize(l)); } catch { }
        }
        /// <summary>The same for many missions of one set (MissionSet, added 2026-12-25), written once. Each: its name here, its name in the set.</summary>
        public static void Note(IEnumerable<(string Mission, string Shared)> taken, MissionPack.Manifest man, string id)
        {
            var l = Load();
            foreach (var (mission, shared) in taken)
            {
                l.RemoveAll(r => r.Mission == mission || r.Shared == shared && r.Fingerprint == man.creator.fingerprint);
                l.Add(new Row { Mission = mission, Shared = shared, Fingerprint = man.creator.fingerprint, Id = id, Created = man.created });
            }
            try { File.WriteAllText(PathOf, js.Serialize(l)); } catch { }
        }
    }
}
