using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NpcViewer
{
    /// <summary>
    /// Which archives hold animations, and which models have the same bones (added 2026-11-15: animation playback for the 360's and the imported
    /// PSP's enemies). An enemy's moves sit in a "share" archive with the family's bone names (.yna); its body sits in its own archive with the same
    /// names beside its .ynj, so models and animations are matched by their bone-name lists. Built once a folder and kept in
    /// %LOCALAPPDATA%\PSUPrivateServer\animation-index.json (a file is read again only when its size or date changes).
    /// </summary>
    sealed class AnimIndex
    {
        public sealed class Shape { public string Name; public int Size; public string Bones; }
        public sealed class Archive
        {
            public string Path; public long Length; public long Time;
            public int Motions; public string FirstMotion;
            public List<Shape> Shapes = new List<Shape>();
            public List<string> Bones = new List<string>();      // the archive's bone-name lists
            public List<string> Textures = new List<string>();   // the textures in its TMLB part
            public List<string> TexLists = new List<string>();   // its texture lists (.ynt)
        }
        public List<Archive> Archives = new List<Archive>();

        static string CacheFile => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "animation-index-4.json");

        public static AnimIndex Build(IEnumerable<string> roots, Action<string> progress)
        {
            var old = new Dictionary<string, Archive>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(CacheFile))
                    foreach (var a in new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<AnimIndex>(File.ReadAllText(CacheFile)).Archives) old[a.Path] = a;
            }
            catch (Exception) { }
            var files = new List<string>();
            foreach (var r in roots)
                if (Directory.Exists(r))
                    files.AddRange(Directory.EnumerateFiles(r, "*.nbl", SearchOption.AllDirectories));
            var result = new Archive[files.Count];
            int done = 0;
            System.Threading.Tasks.Parallel.For(0, files.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
            {
                var fi = new FileInfo(files[i]);
                if (old.TryGetValue(fi.FullName, out var was) && was.Length == fi.Length && was.Time == fi.LastWriteTimeUtc.Ticks) result[i] = was;
                else
                    try { result[i] = Read(fi); } catch (Exception) { result[i] = new Archive { Path = fi.FullName, Length = fi.Length, Time = fi.LastWriteTimeUtc.Ticks }; }
                int n = System.Threading.Interlocked.Increment(ref done);
                if (n % 500 == 0) progress?.Invoke("Looking for animations: " + n + " of " + files.Count + " files");
            });
            var idx = new AnimIndex { Archives = result.ToList() };
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CacheFile));
                var all = new Dictionary<string, Archive>(old, StringComparer.OrdinalIgnoreCase);
                foreach (var a in result) all[a.Path] = a;
                File.WriteAllText(CacheFile, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(new AnimIndex { Archives = all.Values.ToList() }));
            }
            catch (Exception) { }
            return idx;
        }

        static Archive Read(FileInfo fi)
        {
            var a = new Archive { Path = fi.FullName, Length = fi.Length, Time = fi.LastWriteTimeUtc.Ticks };
            byte[] head;
            using (var f = fi.OpenRead())
            {
                var h = new byte[0x40];
                if (f.Read(h, 0, h.Length) < h.Length) return a;
                string magic = Encoding.ASCII.GetString(h, 0, 4);
                if (magic != "NMLB" && magic != "NMLL") return a;
                long hdr = magic == "NMLB" ? Bin.Be32(h, 8) : BitConverter.ToUInt32(h, 8);
                head = new byte[Math.Min(fi.Length, hdr + 0x800)];
                f.Position = 0;
                f.Read(head, 0, head.Length);
            }
            var names = Nbl.Read(head, 0, null, true, true).Files.Select(x => x.Name).ToList();
            a.Textures = TextureNames(fi, head);
            a.TexLists = names.Where(x => x.EndsWith(".ynt")).ToList();
            a.Motions = names.Count(x => x.EndsWith(".ynm"));
            a.FirstMotion = names.FirstOrDefault(x => x.EndsWith(".ynm"));
            if (!names.Any(x => x.EndsWith(".ynj"))) return a;
            if (a.Motions == 0 && !names.Any(x => x.EndsWith(".yna"))) { foreach (var n in names.Where(Model.IsShape)) a.Shapes.Add(new Shape { Name = n }); return a; }
            var nbl = Nbl.Read(File.ReadAllBytes(fi.FullName));
            var lists = new Dictionary<string, string>();
            foreach (var e in nbl.Files.Where(x => x.Name.EndsWith(".yna")))
            {
                string key = BoneNames(nbl, e);
                if (key == null) continue;
                lists[e.Name.Substring(0, e.Name.Length - 4)] = key;
                if (!a.Bones.Contains(key)) a.Bones.Add(key);
            }
            foreach (var e in nbl.Files.Where(x => Model.IsShape(x.Name)))
            {
                string stem = e.Name.Substring(0, e.Name.Length - 4);
                lists.TryGetValue(stem, out string key);
                if (key == null && lists.Count == 1) key = lists.Values.First();
                a.Shapes.Add(new Shape { Name = e.Name, Size = e.Size, Bones = key });
            }
            return a;
        }

        /// <summary>The names in the archive's TMLB part, which starts on the 0x800 bytes after the model part's pointer table
        /// (header +8 header size, +16/+20 body size, +24 pointer table size, +28 key: the texture entries use the model part's key).</summary>
        static List<string> TextureNames(FileInfo fi, byte[] head)
        {
            var list = new List<string>();
            try
            {
                bool be = head[0] == (byte)'N' && head[3] == (byte)'B';
                uint U(int o) => be ? Bin.Be32(head, o) : BitConverter.ToUInt32(head, o);
                long hdr = U(8), unc = U(16), comp = U(20), ptrlen = U(24); uint key = U(28);
                long dataAt = (hdr + 0x7FF) & ~0x7FFL, size = comp != 0 ? comp : unc;
                long ptrAt = (dataAt + size + 0x7FF) & ~0x7FFL;
                long t = (ptrAt + ptrlen + 0x7FF) & ~0x7FFL;
                if (t + 0x20 > fi.Length) return list;
                using (var f = fi.OpenRead())
                {
                    var h = new byte[0x20];
                    f.Position = t; f.Read(h, 0, h.Length);
                    string magic = Encoding.ASCII.GetString(h, 0, 4);
                    if (magic != "TMLB" && magic != "TMLL") return list;
                    long n = magic == "TMLB" ? Bin.Be32(h, 12) : BitConverter.ToUInt32(h, 12);
                    if (n <= 0 || n > 4096) return list;
                    var part = new byte[0x20 + 0x60 * n + 0x800];
                    f.Position = t; f.Read(part, 0, part.Length);
                    list.AddRange(Nbl.Read(part, 0, key, false, true).Files.Select(x => x.Name));
                }
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>Where a texture is: an archive with that name in its TMLB part, the one nearest the model first (its own folder, then the same game).</summary>
        public Texture FindTexture(string name, string modelPath, Dictionary<string, List<Texture>> loaded)
        {
            string want = name + ".xvr";
            string dir = System.IO.Path.GetDirectoryName(modelPath);
            string psp = DlcOf(modelPath);
            var where = Archives.Where(x => x.Textures != null && x.Textures.Contains(want) && x.Path != modelPath)
                .OrderByDescending(x => System.IO.Path.GetDirectoryName(x.Path) == dir ? 2 : DlcOf(x.Path) == psp ? 1 : 0).Take(3);
            foreach (var x in where)
            {
                try
                {
                    if (!loaded.TryGetValue(x.Path, out var texs))
                    {
                        var bytes = File.ReadAllBytes(x.Path);
                        texs = Model.LoadTextures(bytes, Nbl.Read(bytes, 0, null, true, true).Key);
                        loaded[x.Path] = texs;
                    }
                    var t = texs.FirstOrDefault(y => y.Name == want);
                    if (t != null) return t;
                }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>A shape's texture list kept in another archive (stem.ynt), the nearest first.</summary>
        public List<string> FindList(string shape, string modelPath)
        {
            string want = shape.Substring(0, shape.Length - 4) + ".ynt", dir = System.IO.Path.GetDirectoryName(modelPath);
            string psp = DlcOf(modelPath);
            foreach (var x in Archives.Where(x => x.TexLists != null && x.TexLists.Contains(want) && x.Path != modelPath)
                .OrderByDescending(x => System.IO.Path.GetDirectoryName(x.Path) == dir ? 2 : DlcOf(x.Path) == psp ? 1 : 0).Take(3))
                try
                {
                    var nbl = Nbl.Read(File.ReadAllBytes(x.Path));
                    var e = nbl.Files.First(f => f.Name == want);
                    var names = Model.TexNames(nbl.Body, e.Pos, e.Size);
                    if (names.Count > 0) return names;
                }
                catch (Exception) { }
            return null;
        }

        /// <summary>A .yna ("NYNN": root {type, count, list}; list {index, name}) as one string of its names in order.</summary>
        static string BoneNames(Nbl nbl, NblEntry e)
        {
            var b = nbl.Body; int B = e.Pos;
            if (e.Size < 16 || Encoding.ASCII.GetString(b, B, 4) != "NYNN") return null;
            int root = B + (int)Bin.Be32(b, B + 8);
            int n = (int)Bin.Be32(b, root + 4), list = (int)Bin.Be32(b, root + 8);
            if (n <= 0 || n > 1024) return null;
            var names = new List<string>();
            for (int k = 0; k < n; k++)
            {
                int at = (int)Bin.Be32(b, list + 8 * k + 4);
                if (at <= 0 || at >= b.Length) return null;
                int z = at; while (z < b.Length && b[z] != 0) z++;
                names.Add(Encoding.ASCII.GetString(b, at, z - at));
            }
            // the first name is the model's own ("1ndin" in Ageeta's, "md_a" in its family's animations), and so is "<it>_mdl": the rest are the bones
            string own = names[0];
            var bones = names.Where(x => x != own && !x.StartsWith(own + "_")).ToList();
            return bones.Count > 0 ? string.Join("|", bones) : own;
        }

        public static bool IsPsp(string path) => DlcOf(path) != null;

        /// <summary>The imported game a file is from: "DLC-PSP", "DLC-PSPI" (Phantasy Star Portable 2 Infinity, added 2026-12-19), or null for the beta's own.</summary>
        static readonly string[] DlcFolders = { "DLC-PSP", "DLC-PSPI" };      // as viewer/PspMaps.cs Folders (the Item Manager builds this file without it)
        public static string DlcOf(string path) => DlcFolders.FirstOrDefault(f => path.IndexOf("\\" + f + "\\", StringComparison.OrdinalIgnoreCase) >= 0);

        /// <summary>The models that can play an archive's animations: those with the same bone names (the biggest first: an enemy's body before the
        /// small stand-ins kept with the animations), then the archive's own.</summary>
        public List<(Archive A, Shape S)> ModelsFor(Archive a)
        {
            var hits = new List<(Archive, Shape)>();
            var bones = a.Bones;
            if (bones.Count == 0 && (a.FirstMotion ?? "").StartsWith("pm"))      // a player's moves (xf_PlyMotActDat, no .yna): the player's bones, as ga_PlyCommon's pl_mua / pl_wua
                bones = Archives.FirstOrDefault(x => x.Shapes.Any(s => s.Name.StartsWith("pl_mua_") && s.Bones != null))?.Shapes.Where(s => s.Name.StartsWith("pl_") && s.Bones != null).Select(s => s.Bones).Distinct().ToList() ?? bones;
            if (bones.Count > 0)
                foreach (var x in Archives)
                    foreach (var s in x.Shapes)
                        if (s.Bones != null && bones.Contains(s.Bones)) hits.Add((x, s));
            foreach (var s in a.Shapes) if (!hits.Any(h => h.Item1 == a && h.Item2 == s)) hits.Add((a, s));
            string psp = DlcOf(a.Path);
            return hits.OrderByDescending(h => DlcOf(h.Item1.Path) == psp ? 1 : 0).ThenByDescending(h => h.Item2.Size).ToList();
        }
    }

    /// <summary>The animation window: an archive with animations, a model with the same bones, and its moves played.</summary>
    sealed class AnimForm : Form
    {
        readonly ComboBox source = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly TextBox search = new TextBox { Dock = DockStyle.Top };
        readonly ListBox archives = new ListBox { Dock = DockStyle.Fill, Font = new Font("Consolas", 9f), IntegralHeight = false };
        readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 36 };
        readonly ComboBox models = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ListBox moves = new ListBox { Dock = DockStyle.Fill, Font = new Font("Consolas", 9f), IntegralHeight = false };
        readonly PictureBox view = new PictureBox { Dock = DockStyle.Fill, BackColor = Color.FromArgb(60, 60, 70) };
        readonly Button play = new Button { Text = "Pause", Width = 80, Dock = DockStyle.Left };
        readonly TrackBar scrub = new TrackBar { Dock = DockStyle.Fill, Minimum = 0, Maximum = 1000, TickStyle = TickStyle.None };
        readonly ComboBox speed = new ComboBox { Width = 70, Dock = DockStyle.Right, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly CheckBox inPlace = new CheckBox { Text = "In place", Width = 80, Dock = DockStyle.Right, Checked = true };
        readonly Label frameText = new Label { Width = 110, Dock = DockStyle.Right, TextAlign = ContentAlignment.MiddleCenter };
        readonly Timer timer = new Timer { Interval = 33 };
        readonly string dataDir;
        AnimIndex index;
        readonly Dictionary<string, List<Texture>> textureFiles = new Dictionary<string, List<Texture>>();
        AnimIndex.Archive shownArchive;
        List<(AnimIndex.Archive A, AnimIndex.Shape S)> fits = new List<(AnimIndex.Archive, AnimIndex.Shape)>();
        List<Motion> motions = new List<Motion>();
        Model bind; Skeleton skel; Motion motion;
        float frame, yaw = 0.6f, pitch = 0.15f, zoom = 1f;
        DateTime last = DateTime.Now;
        Point drag; bool dragging, scrubbing;
        public string Shot;               // --anim ... <out.png>: a picture of the window, for checking
        public bool Ready;                // the index is in and the lists are filled
        public string StatusText => status.Text;

        /// <summary>--anim-button: both lists, a few files of each played a little, as a player clicking would.</summary>
        public List<string> TryLists()
        {
            var log = new List<string>();
            for (int src = source.Items.Count - 1; src >= 0; src--)
            {
                source.SelectedIndex = src;
                log.Add("list " + source.SelectedItem + ": " + archives.Items.Count + " files");
                for (int i = 0; i < Math.Min(8, archives.Items.Count); i++)
                {
                    archives.SelectedIndex = i;
                    for (int t = 0; t < 10; t++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                    log.Add("  " + archives.SelectedItem + ": " + models.Items.Count + " models, " + moves.Items.Count + " animations; " + status.Text);
                }
            }
            return log;
        }

        public string WalkLog;            // --anim-walk <out.txt>: every file of both lists, its models and animations, each failure written down (dev check)

        readonly string[] extraRoots;      // more folders to look through (the Item Manager's player moves, taken out of xf_PlyMotActDat.afs)

        public AnimForm(string dataDir, string pick = null, string move = null, string[] extraRoots = null)
        {
            this.dataDir = dataDir;
            this.extraRoots = extraRoots ?? new string[0];
            Text = "Animations: Xbox 360 beta and imported PSP enemies";
            Width = 1200; Height = 760;
            StartPosition = FormStartPosition.CenterScreen;
            source.Items.AddRange(new object[] { "Xbox 360 beta (DATA)", "Phantasy Star Portable (DLC-PSP)", "Phantasy Star Portable 2 Infinity (DLC-PSPI)" });
            foreach (var s in new[] { "0.25x", "0.5x", "1x", "2x" }) speed.Items.Add(s);
            speed.SelectedIndex = 2;
            var left = new Panel { Dock = DockStyle.Left, Width = 340 };
            left.Controls.Add(archives);
            left.Controls.Add(search);
            left.Controls.Add(new Label { Text = "Search (ageeta, dragon, boss...):", Dock = DockStyle.Top, Height = 20 });
            left.Controls.Add(source);
            left.Controls.Add(new Label { Text = "Game files:", Dock = DockStyle.Top, Height = 20 });
            left.Controls.Add(status);
            var right = new Panel { Dock = DockStyle.Right, Width = 300 };
            right.Controls.Add(moves);
            right.Controls.Add(new Label { Text = "Animations:", Dock = DockStyle.Top, Height = 20 });
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 34 };
            bar.Controls.Add(scrub); bar.Controls.Add(play); bar.Controls.Add(frameText); bar.Controls.Add(inPlace); bar.Controls.Add(speed);
            var mid = new Panel { Dock = DockStyle.Fill };
            mid.Controls.Add(view);
            mid.Controls.Add(bar);
            mid.Controls.Add(models);
            mid.Controls.Add(new Label { Text = "Model (the ones with the same bones):", Dock = DockStyle.Top, Height = 20 });
            Controls.Add(mid);
            Controls.Add(right);
            Controls.Add(left);

            source.SelectedIndexChanged += (s, e) => Fill();
            search.TextChanged += (s, e) => Fill();
            archives.SelectedIndexChanged += (s, e) => ShowArchive((archives.SelectedItem as Row)?.A);
            models.SelectedIndexChanged += (s, e) => ShowModel();
            moves.SelectedIndexChanged += (s, e) => { motion = moves.SelectedIndex >= 0 && moves.SelectedIndex < motions.Count ? motions[moves.SelectedIndex] : null; frame = motion?.Start ?? 0; Draw(); };
            play.Click += (s, e) => { timer.Enabled = !timer.Enabled; play.Text = timer.Enabled ? "Pause" : "Play"; last = DateTime.Now; };
            scrub.MouseDown += (s, e) => scrubbing = true;
            scrub.MouseUp += (s, e) => scrubbing = false;
            scrub.Scroll += (s, e) => { if (motion != null) { frame = motion.Start + (motion.End - motion.Start) * scrub.Value / 1000f; Draw(); } };
            inPlace.CheckedChanged += (s, e) => Draw();
            timer.Tick += (s, e) => Tick();
            view.Resize += (s, e) => Draw();
            view.MouseDown += (s, e) => { dragging = true; drag = e.Location; };
            view.MouseUp += (s, e) => dragging = false;
            view.MouseMove += (s, e) =>
            {
                if (!dragging) return;
                yaw += (e.X - drag.X) * 0.01f;
                pitch = Math.Max(-1.4f, Math.Min(1.4f, pitch + (e.Y - drag.Y) * 0.01f));
                drag = e.Location;
                if (!timer.Enabled) Draw();
            };
            view.MouseWheel += (s, e) => { zoom = Math.Max(0.3f, Math.Min(6f, zoom * (e.Delta > 0 ? 1.15f : 1 / 1.15f))); if (!timer.Enabled) Draw(); };
            view.DoubleClick += (s, e) => { yaw = 0.6f; pitch = 0.15f; zoom = 1; Draw(); };
            Shown += (s, e) => Start(pick, move);
        }

        sealed class Row
        {
            public AnimIndex.Archive A; public string Text;
            public override string ToString() => Text;
        }

        async void Start(string pick, string move)
        {
            status.Text = "Looking for animations (the first time takes a minute or two)...";
            var roots = new[] { dataDir }.Concat(extraRoots).ToArray();
            try { index = await System.Threading.Tasks.Task.Run(() => AnimIndex.Build(roots, t => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => status.Text = t)); } catch (Exception) { } })); }
            catch (Exception ex) { if (!IsDisposed) status.Text = "Couldn't look through the game files: " + ex.Message; return; }
            if (IsDisposed) return;     // closed while it was looking
            int all = index.Archives.Count(a => a.Motions > 0);
            status.Text = all + " files with animations. Drag to turn the model, wheel to zoom, double-click to reset.";
            source.SelectedIndex = pick == null ? 0 : pick.IndexOf("DLC-PSPI", StringComparison.OrdinalIgnoreCase) >= 0 ? 2 : pick.IndexOf("DLC-PSP", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0;
            if (pick != null)
            {
                if (extraRoots.Length > 0) search.Text = Path.GetFileNameWithoutExtension(pick);      // the Item Manager's pick: its weapon's moves only
                var row = archives.Items.Cast<Row>().FirstOrDefault(r => r.A.Path.EndsWith(pick.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase) || Path.GetFileName(r.A.Path) == pick);
                if (row != null) archives.SelectedItem = row;
            }
            else if (archives.Items.Count > 0) archives.SelectedIndex = 0;
            if (move != null)
            {
                int k = motions.FindIndex(m => m.Name == move + ".ynm" || m.Name.Contains(move));
                if (k >= 0) moves.SelectedIndex = k;
            }
            if (WalkLog != null) { Walk(); Close(); return; }
            timer.Enabled = true;
            Ready = true;
            if (Shot != null)
            {
                if (motion != null) frame = motion.Start + (motion.End - motion.Start) * 0.4f;
                timer.Enabled = false; Draw(); Application.DoEvents();
                using (var bmp = new Bitmap(Width, Height)) { DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height)); bmp.Save(Shot, System.Drawing.Imaging.ImageFormat.Png); }
                Close();
            }
        }

        void Walk()
        {
            var log = new List<string>();
            int files = 0, fails = 0;
            for (int src = 0; src < source.Items.Count; src++)
            {
                try { source.SelectedIndex = src; } catch (Exception ex) { log.Add("list " + src + ": " + ex); fails++; continue; }
                foreach (Row row in archives.Items.Cast<Row>().ToList())
                {
                    files++;
                    string where = row.A.Path;
                    try
                    {
                        where = row.A.Path + " (open)"; ShowArchive(row.A);
                        for (int i = 0; i < Math.Min(3, models.Items.Count); i++)
                        {
                            where = row.A.Path + " model " + i; models.SelectedIndex = i;
                            for (int k = 0; k < Math.Min(4, moves.Items.Count); k++)
                            {
                                where = row.A.Path + " model " + i + " animation " + k; moves.SelectedIndex = k;
                                if (motion != null) frame = motion.Start + (motion.End - motion.Start) * 0.5f;
                                Draw(); Tick();
                            }
                        }
                    }
                    catch (Exception ex) { fails++; log.Add(where + ": " + ex.GetType().Name + ": " + ex.Message + " | " + (ex.StackTrace ?? "").Replace(Environment.NewLine, " / ")); }
                }
            }
            log.Insert(0, files + " files, " + fails + " failures");
            File.WriteAllLines(WalkLog, log);
        }

        void Fill()
        {
            if (index == null) return;
            string want = source.SelectedIndex == 1 ? "DLC-PSP" : source.SelectedIndex == 2 ? "DLC-PSPI" : null;
            string q = search.Text.Trim().ToLowerInvariant();
            archives.BeginUpdate();
            archives.Items.Clear();
            foreach (var a in index.Archives.Where(x => x.Motions > 0).OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
            {
                string dlc = AnimIndex.DlcOf(a.Path);
                if (dlc != want || a.Path.IndexOf("\\DLC-", StringComparison.OrdinalIgnoreCase) >= 0 && dlc == null) continue;
                string name = Path.GetFileNameWithoutExtension(a.Path);
                string family = a.FirstMotion != null ? a.FirstMotion.Replace(".ynm", "") : "";
                string text = name + "  (" + a.Motions + ")";
                string hay = (a.Path + " " + family + " " + string.Join(" ", a.Shapes.Select(x => x.Name))).ToLowerInvariant();
                if (q.Length > 0 && !q.Split(' ').All(w => hay.Contains(w))) continue;
                archives.Items.Add(new Row { A = a, Text = text });
            }
            archives.EndUpdate();
        }

        void ShowArchive(AnimIndex.Archive a)
        {
            if (a == null) return;
            shownArchive = a;
            motions = new List<Motion>();
            try { motions = Motion.ReadAll(Nbl.Read(File.ReadAllBytes(a.Path))); } catch (Exception ex) { status.Text = "Can't read it: " + ex.Message; }
            moves.BeginUpdate();
            moves.Items.Clear();
            foreach (var m in motions) moves.Items.Add(m.Name.Replace(".ynm", "") + "  " + Math.Round((m.End - m.Start) / m.Rate, 1) + "s");
            moves.EndUpdate();
            fits = index.ModelsFor(a);
            models.BeginUpdate();
            models.Items.Clear();
            foreach (var f in fits) models.Items.Add(f.S.Name + "   in " + Path.GetFileName(f.A.Path));
            models.EndUpdate();
            if (models.Items.Count > 0) models.SelectedIndex = 0; else { bind = null; skel = null; Draw(); }
            int first = motions.FindIndex(m => m.Name.Contains("walk") && !m.Name.Contains("bk"));
            if (first < 0) first = motions.FindIndex(m => m.Name.Contains("stay") || m.Name.Contains("standby") || m.Name.Contains("wait") || m.Name.Contains("taiki"));
            if (moves.Items.Count > 0) moves.SelectedIndex = Math.Max(0, first);
        }

        void ShowModel()
        {
            int i = models.SelectedIndex;
            if (i < 0 || i >= fits.Count) return;
            var (a, s) = fits[i];
            try
            {
                var bytes = File.ReadAllBytes(a.Path);
                var nbl = Nbl.Read(bytes);
                var fj = nbl.Files.First(f => f.Name == s.Name);
                bind = Model.LoadShape(nbl, fj, Model.TexList(nbl, fj.Name), Model.LoadTextures(bytes, nbl.Key));
                skel = Skeleton.Read(bind);
                if (bind.NeedsList) { var list = index.FindList(s.Name, a.Path); if (list != null) bind.UseList(list); }
                int missing = bind.Missing.Count, got = missing > 0 ? bind.FillTextures(n => index.FindTexture(n, a.Path, textureFiles)) : 0;
                status.Text = missing == 0 ? "" : got == missing ? "Textures: " + got + " found in other files." : "Textures: " + got + " of " + missing + " found in other files; the rest are not in these game files.";
                yaw = 0.6f; pitch = 0.15f; zoom = 1;
            }
            catch (Exception ex) { bind = null; skel = null; status.Text = "Can't draw that model: " + ex.Message; }
            Draw();
        }

        void Tick()
        {
            try { TickNow(); }
            catch (Exception ex) { timer.Enabled = false; play.Text = "Play"; status.Text = "That animation can't play: " + ex.Message; }
        }

        void TickNow()
        {
            var now = DateTime.Now;
            float dt = (float)(now - last).TotalSeconds;
            last = now;
            if (motion != null && !scrubbing)
            {
                float sp = new[] { 0.25f, 0.5f, 1f, 2f }[Math.Max(0, speed.SelectedIndex)];
                frame += Math.Min(dt, 0.2f) * motion.Rate * sp;
                float len = Math.Max(1, motion.End - motion.Start);
                if (frame > motion.End) frame = motion.Start + (frame - motion.End) % len;
                scrub.Value = Math.Max(0, Math.Min(1000, (int)((frame - motion.Start) / len * 1000)));
            }
            Draw();
        }

        void Draw()
        {
            try { DrawNow(); }
            catch (Exception ex) { status.Text = "Can't draw that: " + ex.Message; }
        }

        // ---- a weapon in the hands (the Item Manager's; creator 2026-12-06): each piece is drawn at its weapon bone (R_weapon / L_weapon), posed with the body

        Model weaponRight, weaponLeft;

        /// <summary>Weapon pieces for the hands (xf_ItemWeaponAll.afs IW___ archives: wp_..._r.ynj right, _l.ynj left), in their own bind pose; null for none.</summary>
        public void SetWeapon(Model right, Model left)
        {
            weaponRight = right == null ? null : Posed(right);
            weaponLeft = left == null ? null : Posed(left);
            if (IsHandleCreated) Draw();
        }

        static Model Posed(Model m)
        {
            try { var k = Skeleton.Read(m); return k.N > 0 ? k.Pose(m, null, 0) : m; } catch (Exception) { return m; }
        }

        /// <summary>The body's node for a bone name, from the matched shape's bone list (its own name first, so the list is one short of the nodes).</summary>
        int NodeOf(string bone)
        {
            int i = models.SelectedIndex;
            if (skel == null || i < 0 || i >= fits.Count || fits[i].S.Bones == null) return -1;
            var names = fits[i].S.Bones.Split('|').ToList();
            int k = names.IndexOf(bone);
            return k < 0 ? -1 : k + Math.Max(0, skel.N - names.Count);
        }

        Model WithWeapons(Model body)
        {
            if (body == null || skel == null || weaponRight == null && weaponLeft == null) return body;
            var w = skel.World(motion, frame);
            if (inPlace.Checked && skel.N > 0 && motion != null)
            {
                var w0 = skel.World(null, 0);
                float dx = w[0][3] - w0[0][3], dz = w[0][11] - w0[0][11];
                for (int i = 0; i < w.Length; i++) { w[i] = (float[])w[i].Clone(); w[i][3] -= dx; w[i][11] -= dz; }
            }
            var all = new Model { Textures = new List<Texture>(body.Textures), Cx = body.Cx, Cy = body.Cy, Cz = body.Cz, Radius = body.Radius };
            all.Tris.AddRange(body.Tris);
            void Add(Model piece, string bone)
            {
                int node = NodeOf(bone);
                if (piece == null || node < 0 || node >= w.Length) return;
                var M = w[node];
                Vtx Move(Vtx v) { var o = v; o.X = M[0] * v.X + M[1] * v.Y + M[2] * v.Z + M[3]; o.Y = M[4] * v.X + M[5] * v.Y + M[6] * v.Z + M[7]; o.Z = M[8] * v.X + M[9] * v.Y + M[10] * v.Z + M[11]; return o; }
                int at = all.Textures.Count;
                all.Textures.AddRange(piece.Textures);
                foreach (var t in piece.Tris) all.Tris.Add(new Tri { A = Move(t.A), B = Move(t.B), C = Move(t.C), Tex = t.Tex >= 0 ? t.Tex + at : -1 });
            }
            Add(weaponRight, "R_weapon");
            Add(weaponLeft, "L_weapon");
            return all;
        }

        void DrawNow()
        {
            int W = Math.Max(1, view.ClientSize.Width), H = Math.Max(1, view.ClientSize.Height);
            Model posed = null;
            if (bind != null && skel != null)
                try { posed = WithWeapons(skel.Pose(bind, motion, frame, inPlace.Checked)); } catch (Exception) { posed = bind; }
            var bmp = Render.Picture(posed, W, H, yaw, pitch, zoom);
            var old = view.Image;
            view.Image = bmp;
            old?.Dispose();
            frameText.Text = motion != null ? "frame " + (int)frame + " / " + (int)motion.End : "";
        }
    }
}
