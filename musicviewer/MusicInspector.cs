using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NpcViewer
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--list")      // --list <out.txt> [game folder]: every sound's group, name and length (dev checks)
            {
                var all = SoundLibrary.Load(SoundLibrary.FindData(args.Length > 2 ? args[2] : null, AppDomain.CurrentDomain.BaseDirectory), AppDomain.CurrentDomain.BaseDirectory);
                File.WriteAllLines(args[1], all.Select(s => s.Group + "\t" + s.Name + "\t" + (s.Track > 0 ? s.Track.ToString() : "-") + "\t" + MusicForm.Time(s.Frames, s.Rate) + "\t" + string.Join(",", s.Cues)));
                return 0;
            }
            if (args.Length >= 3 && args[0] == "--wav")       // --wav <sound name> <out.wav> [game folder]: one sound decoded (dev checks)
            {
                var all = SoundLibrary.Load(SoundLibrary.FindData(args.Length > 3 ? args[3] : null, AppDomain.CurrentDomain.BaseDirectory), AppDomain.CurrentDomain.BaseDirectory);
                var s = all.First(x => x.Name == args[1] || x.File == args[1]);
                var p = s.Load();
                File.WriteAllBytes(args[2], Adx.Wav(p));
                Console.WriteLine(s.Name + ": " + p.Frames + " frames, " + p.Channels + " ch, " + p.Rate + " Hz, loop " + p.LoopStart + "-" + p.LoopEnd);
                return 0;
            }
            if (args.Length >= 3 && args[0] == "--playtest")  // --playtest <sound name> <out.txt> [game folder] [start frame]: plays it at volume 0 for 2 s, writing where it is every 0.2 s (dev checks)
            {
                var all = SoundLibrary.Load(SoundLibrary.FindData(args.Length > 3 ? args[3] : null, AppDomain.CurrentDomain.BaseDirectory), AppDomain.CurrentDomain.BaseDirectory);
                var p = all.First(x => x.Name == args[1]).Load();
                var lines = new List<string> { "frames " + p.Frames + " loop " + p.LoopStart + "-" + p.LoopEnd };
                using (var pl = new Player { Volume = 0 })
                {
                    pl.Play(p, args.Length > 4 ? int.Parse(args[4]) : 0, true);
                    for (int i = 0; i < 10; i++) { System.Threading.Thread.Sleep(200); lines.Add(pl.Playing + " " + pl.Position()); }
                    pl.Stop();
                    pl.Play(p, 0, false);
                    for (int i = 0; i < 10; i++) { System.Threading.Thread.Sleep(200); lines.Add("once " + pl.Playing + " " + pl.Position()); }
                }
                File.WriteAllLines(args[2], lines);
                return 0;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            MusicForm f;
            if (args.Length >= 2 && args[0] == "--shot")      // --shot <out.png> [sound name] [game folder]: the whole window, drawn off screen, for checking
                f = new MusicForm(args.Length > 3 ? args[3] : null) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false, Shot = args[1], ShotSound = args.Length > 2 ? args[2] : null };
            else f = new MusicForm(args.Length > 0 && !args[0].StartsWith("--") ? args[0] : null);
            Application.Run(f);
            return 0;
        }
    }

    /// <summary>One sound of the game: a music track, a jingle, or a sound effect or voice in a sound set.</summary>
    sealed class Sound
    {
        public string Group, Set = "", Name, File = "", Folder = "";
        public int Track = -1, Frames, Rate, Channels;
        public bool Loops;
        public List<string> PlaysIn = new List<string>(), Cues = new List<string>();
        public Func<Pcm> Load;
        public string Key => Group + "|" + Set + "|" + Name;
    }

    static class SoundLibrary
    {
        public const string Music = "Music you can set for a place or mission", OtherMusic = "Other music on the disc (no track number)",
            Jingles = "Jingles (short tunes the game plays by itself)", Sounds = "Sound effects and voices",
            Psp = "Phantasy Star Portable (imported into DLC-PSP)", PspI = "Phantasy Star Portable 2 Infinity (imported into DLC-PSPI)";

        /// <summary>The game's DATA folder: under the given folder, or the game folder around this dev folder (content/.../DATA).</summary>
        public static string FindData(string given, string here)
        {
            var roots = new List<string>();
            if (!string.IsNullOrEmpty(given)) roots.Add(given);
            var dir = new DirectoryInfo(here);
            if (dir.Parent != null) roots.Add(dir.Parent.FullName);
            foreach (var r in roots)
            {
                if (!Directory.Exists(r)) continue;
                if (System.IO.File.Exists(Path.Combine(r, "xa_SoundData.afs"))) return r;
                try
                {
                    var hit = Directory.EnumerateFiles(r, "xa_SoundData.afs", SearchOption.AllDirectories).FirstOrDefault();
                    if (hit != null) return Path.GetDirectoryName(hit);
                }
                catch (Exception) { }
            }
            return null;
        }

        static string Pretty(string file)
        {
            string s = Path.GetFileNameWithoutExtension(file);
            if (s.StartsWith("xa_")) s = s.Substring(3);
            return s.Replace('_', ' ');
        }

        /// <summary>Every sound in the DATA folder: its loose .adx music, the jingles in xa_SoundAdx.afs and the sound sets in xa_SoundData.afs.
        /// dev/Music.json (written by the server) gives each track's number, name and where it plays now.</summary>
        public static List<Sound> Load(string data, string devDir)
        {
            var list = new List<Sound>();
            if (data == null) return list;
            var tracks = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string mj = Path.Combine(devDir, "Music.json");
                if (System.IO.File.Exists(mj))
                    foreach (var o in new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Dictionary<string, object>>>(System.IO.File.ReadAllText(mj)))
                        if (o.TryGetValue("file", out var f) && f is string fs && !tracks.ContainsKey(fs)) tracks[fs] = o;
            }
            catch (Exception) { }
            var head = new byte[0x40];
            foreach (var path in Directory.GetFiles(data, "*.adx").OrderBy(p => p))
            {
                string file = Path.GetFileName(path);
                var s = new Sound { File = file, Name = Pretty(file), Group = OtherMusic, Load = () => { var b = System.IO.File.ReadAllBytes(path); return Adx.Decode(b, 0, b.Length); } };
                if (tracks.TryGetValue(file, out var t))
                {
                    s.Group = Music;
                    s.Track = Convert.ToInt32(t["track"]);
                    if (t.TryGetValue("name", out var n) && n is string ns && ns.Length > 0) s.Name = ns;
                    if (t.TryGetValue("playsIn", out var pi) && pi is System.Collections.ArrayList pl) s.PlaysIn = pl.Cast<object>().Select(x => x.ToString()).ToList();
                }
                try
                {
                    using (var fs = System.IO.File.OpenRead(path)) fs.Read(head, 0, head.Length);
                    var i = Adx.Info(head, 0);
                    s.Frames = i.Frames; s.Rate = i.Rate; s.Channels = i.Channels; s.Loops = i.Loops;
                }
                catch (Exception) { }
                list.Add(s);
            }
            // the PSP's sounds the DLC Importer turned into ADX (creator 2026-11-15), by the folder it put them in
            // and Phantasy Star Portable 2 Infinity's, in DLC-PSPI (added 2026-12-19)
            foreach (var (dlc, group) in new[] { ("DLC-PSP", Psp), ("DLC-PSPI", PspI) })
            {
            string psp = Path.Combine(data, dlc);
            if (Directory.Exists(psp))
                foreach (var path in Directory.EnumerateFiles(psp, "*.adx", SearchOption.AllDirectories).OrderBy(p => p))
                {
                    string file = Path.GetFileName(path), folder = Path.GetFileName(Path.GetDirectoryName(path));
                    var s = new Sound { File = file, Name = Pretty(file), Group = group, Set = folder, Folder = folder, Load = () => { var b = System.IO.File.ReadAllBytes(path); return Adx.Decode(b, 0, b.Length); } };
                    try
                    {
                        using (var fs = System.IO.File.OpenRead(path)) fs.Read(head, 0, head.Length);
                        var i = Adx.Info(head, 0);
                        s.Frames = i.Frames; s.Rate = i.Rate; s.Channels = i.Channels; s.Loops = i.Loops;
                    }
                    catch (Exception) { }
                    list.Add(s);
                }
            }
            string jingles = Path.Combine(data, "xa_SoundAdx.afs");
            if (System.IO.File.Exists(jingles))
            {
                var d = System.IO.File.ReadAllBytes(jingles);
                foreach (var e in Afs.Read(d))
                {
                    if (e.Size <= 0 || e.Name == "xa_dummy.adx" || !Adx.Is(d, e.Off)) continue;
                    var (off, size) = (e.Off, e.Size);
                    var i = Adx.Info(d, off);
                    list.Add(new Sound { Group = Jingles, Name = Pretty(e.Name), File = e.Name, Set = "xa_SoundAdx.afs", Frames = i.Frames, Rate = i.Rate, Channels = i.Channels, Loops = i.Loops,
                        Load = () => Adx.Decode(d, off, size) });
                }
            }
            string sets = Path.Combine(data, "xa_SoundData.afs");
            if (System.IO.File.Exists(sets))
            {
                var afs = System.IO.File.ReadAllBytes(sets);
                foreach (var e in Afs.Read(afs))
                {
                    if (!e.Name.EndsWith(".nbl")) continue;
                    Nbl nbl;
                    try { nbl = Nbl.Read(afs, e.Off); } catch (Exception) { continue; }
                    var body = nbl.Body;
                    foreach (var f in nbl.Files.Where(x => x.Name.EndsWith(".csb")))
                    {
                        string set = f.Name.Substring(0, f.Name.Length - 4);
                        List<Csb.Element> els;
                        try { els = Csb.Read(body, f.Pos); } catch (Exception) { continue; }
                        foreach (var el in els)
                        {
                            var one = el;
                            list.Add(new Sound { Group = Sounds, Set = set, Name = el.Name, File = f.Name, Folder = el.Folder, Cues = el.Cues, Frames = Csb.Frames(body, el), Rate = el.Rate, Channels = el.Channels,
                                Load = Loads(body, one) });
                        }
                    }
                }
            }
            return list;
        }

        static Func<Pcm> Loads(byte[] body, Csb.Element el) { return () => Csb.Decode(body, el); }
    }

    /// <summary>
    /// The Music Inspector (added 2026-11-12): every music track, jingle, sound effect and voice in the player's own copy of the game, by the
    /// names the game gives them, played in the window, with each track's number (what a place's or mission block's music in MongoDB takes) and
    /// where it plays now (dev/Music.json, written by the server at every start). Notes per sound save to dev/MusicNotes.json.
    /// </summary>
    sealed class MusicForm : Form
    {
        public string Shot, ShotSound;
        readonly string gameArg;
        readonly TextBox search = new TextBox { Dock = DockStyle.Top };
        readonly TreeView tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false, Font = new Font("Consolas", 9.5f) };
        readonly Label title = new Label { Dock = DockStyle.Top, Height = 40, Font = new Font("Segoe UI", 15f, FontStyle.Bold), Text = "Pick a sound on the left", AutoEllipsis = true };
        readonly Button play = new Button { Text = "Play", Width = 80, Height = 30 }, stop = new Button { Text = "Stop", Width = 80, Height = 30 },
            copy = new Button { Text = "Copy track number", Width = 140, Height = 30 }, save = new Button { Text = "Save as .wav", Width = 110, Height = 30 };
        readonly CheckBox loop = new CheckBox { Text = "Loop", Checked = true, AutoSize = true, Margin = new Padding(12, 8, 3, 3) },
            auto = new CheckBox { Text = "Play when picked", Checked = true, AutoSize = true, Margin = new Padding(12, 8, 3, 3) };
        readonly TrackBar seek = new TrackBar { Dock = DockStyle.Fill, Maximum = 1000, TickStyle = TickStyle.None };
        readonly Label time = new Label { Dock = DockStyle.Right, Width = 120, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Consolas", 10f), Text = "0:00 / 0:00" };
        readonly TrackBar volume = new TrackBar { Width = 160, AutoSize = false, Height = 30, Maximum = 100, Value = 80, TickStyle = TickStyle.None };
        readonly TextBox info = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Segoe UI", 10f) };
        readonly TextBox notes = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Segoe UI", 10f) };
        readonly Timer tick = new Timer { Interval = 50 };
        readonly Player player = new Player();
        List<Sound> sounds = new List<Sound>();
        Sound shown;
        Pcm pcm;
        bool seeking, loadingNotes;
        string notesFile;
        Dictionary<string, string> notesBy = new Dictionary<string, string>();

        public MusicForm(string game)
        {
            gameArg = game;
            Text = "Music Inspector";
            Size = new Size(1280, 800);
            Font = new Font("Segoe UI", 9f);
            var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 470, FixedPanel = FixedPanel.Panel1 };
            Controls.Add(split);
            split.SplitterDistance = 470;
            split.Panel1.Controls.Add(tree);
            split.Panel1.Controls.Add(search);
            split.Panel1.Controls.Add(new Label { Dock = DockStyle.Top, Height = 18, Text = "Search (a name, a track number, Foie, Colony, block, your notes...):" });

            var right = split.Panel2;
            right.Padding = new Padding(10, 6, 10, 10);
            var notesBox = new Panel { Dock = DockStyle.Bottom, Height = 170 };
            notesBox.Controls.Add(notes);
            notesBox.Controls.Add(new Label { Dock = DockStyle.Top, Height = 20, Text = "Your notes on this sound (saved by itself):" });
            var infoBox = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 6) };
            infoBox.Controls.Add(info);
            var seekRow = new Panel { Dock = DockStyle.Top, Height = 36 };
            seekRow.Controls.Add(seek);
            seekRow.Controls.Add(time);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, WrapContents = false };
            buttons.Controls.AddRange(new Control[] { play, stop, loop, auto, copy, save, new Label { Text = "Volume", AutoSize = true, Margin = new Padding(16, 9, 0, 0) }, volume });
            right.Controls.Add(infoBox);
            right.Controls.Add(notesBox);
            right.Controls.Add(seekRow);
            right.Controls.Add(buttons);
            right.Controls.Add(title);

            play.Click += (s, e) => PlayFrom(SeekFrame());
            stop.Click += (s, e) => { player.Stop(); seek.Value = 0; ShowTime(0); };
            loop.CheckedChanged += (s, e) => { if (player.Playing) PlayFrom(Math.Max(0, player.Position())); };
            volume.ValueChanged += (s, e) => player.SetVolume(volume.Value / 100f);
            copy.Click += (s, e) =>
            {
                if (shown == null) return;
                Clipboard.SetText(shown.Track > 0 ? shown.Track.ToString() : shown.Cues.FirstOrDefault() ?? shown.Name);
            };
            save.Click += (s, e) => SaveWav();
            seek.MouseDown += (s, e) => seeking = true;
            seek.MouseUp += (s, e) => { seeking = false; if (player.Playing) PlayFrom(SeekFrame()); };
            seek.Scroll += (s, e) => ShowTime(SeekFrame());
            tree.AfterSelect += (s, e) => Pick(e.Node?.Tag as Sound, auto.Checked && Shot == null);
            tree.NodeMouseDoubleClick += (s, e) => { if (e.Node?.Tag is Sound) PlayFrom(0); };
            tree.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { if (player.Playing) player.Stop(); else PlayFrom(SeekFrame()); e.Handled = e.SuppressKeyPress = true; } };
            search.TextChanged += (s, e) => Fill();
            notes.TextChanged += (s, e) => { if (!loadingNotes && shown != null) { notesBy[shown.Key] = notes.Text; SaveNotes(); } };
            tick.Tick += (s, e) => Step();
            FormClosed += (s, e) => player.Dispose();
            Shown += (s, e) => Start();
        }

        void Start()
        {
            string here = AppDomain.CurrentDomain.BaseDirectory;
            Cursor = Cursors.WaitCursor;
            string data = SoundLibrary.FindData(gameArg, here);
            if (data == null)
            {
                Cursor = Cursors.Default;
                if (Shot == null) MessageBox.Show(this, "The game's DATA folder wasn't found. Keep Music Inspector.exe in the game's dev folder, or start it with the game folder as its argument.", "Music Inspector");
                Close();
                return;
            }
            notesFile = Path.Combine(here, "MusicNotes.json");
            try { if (File.Exists(notesFile)) notesBy = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(notesFile)) ?? notesBy; } catch (Exception) { }
            try { sounds = SoundLibrary.Load(data, here); }
            catch (Exception ex) { info.Text = "Couldn't read the game's sounds: " + ex.Message; }
            Cursor = Cursors.Default;
            if (!File.Exists(Path.Combine(here, "Music.json"))) info.Text = "Music.json wasn't found beside the tool, so tracks have no numbers or places. Start the server once to write it.";
            Fill();
            var first = sounds.FirstOrDefault(x => x.Name == ShotSound || x.File == ShotSound) ?? sounds.FirstOrDefault(x => x.Group == SoundLibrary.Music);
            if (first != null) Select(first);
            tick.Start();
            if (Shot != null)
            {
                if (first != null) { pcm = first.Load(); seek.Value = 300; ShowTime(SeekFrame()); }
                Application.DoEvents();
                using (var bmp = new Bitmap(Width, Height))
                {
                    DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                    bmp.Save(Shot, ImageFormat.Png);
                }
                Close();
            }
        }

        void Select(Sound s)
        {
            foreach (TreeNode g in tree.Nodes)
                foreach (TreeNode n in g.Nodes)
                {
                    if (n.Tag == s) { tree.SelectedNode = n; return; }
                    foreach (TreeNode m in n.Nodes) if (m.Tag == s) { n.Expand(); tree.SelectedNode = m; return; }
                }
        }

        string Line(Sound s)
        {
            string len = Time(s.Frames, s.Rate).PadLeft(5);
            if (s.Group == SoundLibrary.Music) return s.Track.ToString().PadLeft(3) + "  " + s.Name + "  (" + len.Trim() + ")" + (s.PlaysIn.Count > 0 ? "  - plays in " + s.PlaysIn.Count + (s.PlaysIn.Count == 1 ? " place" : " places") : "");
            if (s.Group == SoundLibrary.Sounds) return s.Name + "  (" + len.Trim() + ")";
            return s.Name + "  (" + len.Trim() + ")";
        }

        void Fill()
        {
            string q = search.Text.Trim().ToLowerInvariant();
            var words = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bool Hit(Sound s)
            {
                if (words.Length == 0) return true;
                string hay = (s.Name + " " + s.File + " " + s.Set + " " + s.Folder + " " + string.Join(" ", s.Cues) + " " + string.Join(" ", s.PlaysIn) + " " + s.Group + " "
                    + (s.Track > 0 ? "track " + s.Track + " #" + s.Track : "") + " " + (notesBy.TryGetValue(s.Key, out var n) ? n : "")).ToLowerInvariant();
                return words.All(w => w.All(char.IsDigit) && s.Track > 0 ? s.Track.ToString() == w || hay.Contains(w) : hay.Contains(w));
            }
            var keep = shown;
            tree.BeginUpdate();
            tree.Nodes.Clear();
            foreach (var g in new[] { SoundLibrary.Music, SoundLibrary.OtherMusic, SoundLibrary.Jingles, SoundLibrary.Sounds, SoundLibrary.Psp, SoundLibrary.PspI })
            {
                var mine = sounds.Where(s => s.Group == g && Hit(s)).ToList();
                if (mine.Count == 0) continue;
                var gn = tree.Nodes.Add(g + "  [" + mine.Count + "]");
                gn.NodeFont = new Font(tree.Font, FontStyle.Bold);
                if (g == SoundLibrary.Sounds || g == SoundLibrary.Psp || g == SoundLibrary.PspI)
                {
                    foreach (var set in mine.GroupBy(s => s.Set).OrderBy(x => x.Key))
                    {
                        var sn = gn.Nodes.Add(set.Key + "  [" + set.Count() + "]");
                        foreach (var s in set.OrderBy(x => x.Name)) sn.Nodes.Add(new TreeNode(Line(s)) { Tag = s });
                        if (words.Length > 0) sn.Expand();
                    }
                }
                else foreach (var s in (g == SoundLibrary.Music ? mine.OrderBy(x => x.Track) : mine.OrderBy(x => x.Name))) gn.Nodes.Add(new TreeNode(Line(s)) { Tag = s });
                if (g != SoundLibrary.Sounds && g != SoundLibrary.Psp && g != SoundLibrary.PspI || words.Length > 0) gn.Expand();
            }
            tree.EndUpdate();
            if (keep != null) Select(keep);
            if (tree.Nodes.Count > 0) tree.Nodes[0].EnsureVisible();
        }

        void Pick(Sound s, bool start)
        {
            if (s == null || s == shown) return;
            player.Stop();
            shown = s;
            pcm = null;
            title.Text = s.Group == SoundLibrary.Music ? "Track " + s.Track + ":  " + s.Name : s.Name;
            copy.Text = s.Track > 0 ? "Copy track number" : "Copy name";
            loop.Enabled = s.Loops || s.Group != SoundLibrary.Sounds;
            seek.Value = 0;
            ShowTime(0);
            loadingNotes = true;
            notes.Text = notesBy.TryGetValue(s.Key, out var nt) ? nt : "";
            loadingNotes = false;
            info.Text = Describe(s, null);
            if (start) PlayFrom(0);
        }

        string Describe(Sound s, string problem)
        {
            var t = new List<string>();
            if (s.Group == SoundLibrary.Music)
            {
                t.Add("Track number: " + s.Track + ". Put this number as the track in a place's or a mission block's music in MongoDB, and it plays there from the next time it starts.");
                t.Add(s.PlaysIn.Count > 0 ? "Plays in now: " + string.Join("; ", s.PlaysIn) : "Plays nowhere yet.");
            }
            else if (s.Group == SoundLibrary.OtherMusic) t.Add("Music on the disc that the game's track list doesn't name, so it has no track number and a place or mission can't be set to it.");
            else if (s.Group == SoundLibrary.Psp) t.Add("From Phantasy Star Portable, turned from ATRAC3plus into ADX by the DLC Importer. It is in DATA\\DLC-PSP\\" + s.Folder + "; the game doesn't play it anywhere yet.");
            else if (s.Group == SoundLibrary.PspI) t.Add("From Phantasy Star Portable 2 Infinity, turned from ATRAC3plus into ADX by the DLC Importer. It is in DATA\\DLC-PSPI\\" + s.Folder + "; the game doesn't play it anywhere yet.");
            else if (s.Group == SoundLibrary.Jingles) t.Add("A jingle: the game plays it by itself (joining a party, levelling up, a mission's signal...). It has no track number, so a place or mission can't be set to it.");
            else
            {
                t.Add("Sound set: " + s.Set + (s.Folder.Length > 0 ? "   (" + s.Folder.Replace('/', ' ').Replace("_PC", "") + ")" : ""));
                t.Add(s.Cues.Count > 0 ? "The game plays it by the name: " + string.Join(", ", s.Cues) : "No cue in its set plays it by name.");
            }
            t.Add("");
            if (s.Group != SoundLibrary.Psp && s.Group != SoundLibrary.PspI) t.Add("File: " + s.File + (s.Set.Length > 0 && s.Group != SoundLibrary.Sounds ? " in " + s.Set : s.Group == SoundLibrary.Sounds ? " in xa_SoundData.afs" : ""));
            t.Add("Length: " + Time(s.Frames, s.Rate) + "   " + (s.Channels == 2 ? "stereo" : s.Channels == 1 ? "mono" : s.Channels + " channels") + ", " + s.Rate + " Hz");
            var p = pcm;
            if (p != null && p.LoopStart >= 0) t.Add("Loops: from " + Time(p.LoopStart, p.Rate) + " back to its end at " + Time(p.LoopEnd, p.Rate) + (loop.Checked ? " (Loop is on: it keeps playing until Stop)" : ""));
            else if (p != null) t.Add("Plays once (no loop).");
            else if (s.Loops) t.Add("Loops (the game repeats it).");
            if (problem != null) t.Add("\r\nCan't play this sound: " + problem);
            return string.Join("\r\n", t);
        }

        bool Ensure()
        {
            if (shown == null) return false;
            if (pcm != null) return true;
            Cursor = Cursors.WaitCursor;
            try { pcm = shown.Load(); info.Text = Describe(shown, null); return true; }
            catch (Exception ex) { info.Text = Describe(shown, ex.Message); return false; }
            finally { Cursor = Cursors.Default; }
        }

        int SeekFrame() { return pcm == null ? 0 : (int)((long)seek.Value * pcm.Frames / 1000); }

        void PlayFrom(int frame)
        {
            if (!Ensure()) return;
            try { player.Play(pcm, Math.Max(0, Math.Min(frame, pcm.Frames - 1)), loop.Checked && loop.Enabled); }
            catch (Exception ex) { info.Text = Describe(shown, ex.Message); }
        }

        void Step()
        {
            if (!player.Playing || seeking || pcm == null) return;
            int f = player.Position();
            if (f < 0) { seek.Value = 0; ShowTime(0); return; }
            seek.Value = Math.Max(0, Math.Min(1000, (int)((long)f * 1000 / Math.Max(1, pcm.Frames))));
            ShowTime(f);
        }

        void ShowTime(int frame)
        {
            int total = pcm?.Frames ?? shown?.Frames ?? 0, rate = pcm?.Rate ?? shown?.Rate ?? 0;
            time.Text = Time(frame, rate) + " / " + Time(total, rate);
        }

        public static string Time(int frames, int rate)
        {
            if (rate <= 0) return "0:00";
            if ((long)frames < 10L * rate) return ((double)frames / rate).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s";     // a short sound: tenths of a second
            int sec = (int)((long)frames / rate);
            return sec / 60 + ":" + (sec % 60).ToString("00");
        }

        void SaveWav()
        {
            if (!Ensure()) return;
            using (var dlg = new SaveFileDialog { Filter = "Wave sound (*.wav)|*.wav", FileName = string.Concat((shown.Track > 0 ? shown.Track + " " : "") + shown.Name).Replace('/', ' ').Replace(':', ' ') + ".wav" })
                if (dlg.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(dlg.FileName, Adx.Wav(pcm));
        }

        void SaveNotes()
        {
            try
            {
                var js = new JavaScriptSerializer();
                var lines = notesBy.Where(kv => kv.Value.Trim().Length > 0).OrderBy(kv => kv.Key).Select(kv => "  " + js.Serialize(kv.Key) + ": " + js.Serialize(kv.Value));
                File.WriteAllText(notesFile, "{\n" + string.Join(",\n", lines) + "\n}\n");
            }
            catch (Exception) { }
        }
    }
}
