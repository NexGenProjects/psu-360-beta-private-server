using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using NpcViewer;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// Mission Explorer Online (added 2026-12-22: 'a list of shared missions with a map image and the creator's 360 profile name'): every
    /// mission pack this PC has or another Level Editor lists, as a grid of map images. Each shows its name, its creator and what they are to
    /// this PC (yours / seen before / new / name clash / blocked: Trust), its size, how many editors have it, and the maps it needs with
    /// whether this PC has them. Download takes it from those editors (checked chunk by chunk, then whole); Import puts a pack on this PC
    /// into the mission list as Import mission does; Block creator stops their packs being listed, downloaded, imported or shared on; Share
    /// my mission packs the mission open in the editor (signed as the Xbox 360 profile Xenia signs in). The peer service keeps running when
    /// this window is closed, until the Level Editor closes.
    /// </summary>
    public sealed class MissionExplorer : Form
    {
        static readonly Color Bg = Color.FromArgb(24, 25, 31), Card = Color.FromArgb(36, 37, 46), CardSel = Color.FromArgb(52, 60, 86), Text1 = Color.FromArgb(228, 228, 236),
            Muted = Color.FromArgb(150, 152, 168), Good = Color.FromArgb(110, 210, 130), Warn = Color.FromArgb(240, 190, 80), Bad = Color.FromArgb(240, 95, 85), Info = Color.FromArgb(120, 180, 250);

        public sealed class Item
        {
            public SharedPack Pack; public bool Local; public int Holders; public Trust.Status Status; public string Ready; public bool IsReady, Newer;
            public List<(string Text, bool Have)> Maps = new List<(string, bool)>();
        }

        readonly PeerService svc;
        readonly ShareSettings settings;
        readonly string data;
        readonly Dictionary<string, PspMaps.Installed> psp;
        readonly Func<Mission> current;
        readonly Action<string> import;
        readonly Func<string, SharedPack, string> setUp;
        readonly FlowLayoutPanel grid = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Bg, Padding = new Padding(8) };
        readonly Label status = new Label { Dock = DockStyle.Fill, ForeColor = Text1, Font = new Font("Segoe UI", 9f), Padding = new Padding(6, 6, 6, 0) };
        readonly Label progress = new Label { AutoSize = true, ForeColor = Muted, Padding = new Padding(8, 8, 0, 0) };
        readonly CheckBox internet = new CheckBox { Text = "Share and find missions over the internet too", AutoSize = true, ForeColor = Text1, Padding = new Padding(0, 4, 0, 0) };
        readonly NumericUpDown cap = new NumericUpDown { Minimum = 16, Maximum = 65536, Increment = 64, Width = 70 };
        readonly TextBox find = new TextBox { Width = 160, BackColor = Color.FromArgb(30, 31, 38), ForeColor = Text1, BorderStyle = BorderStyle.FixedSingle };
        readonly Button play, view, download, importBtn, block, share, shareAll, remove;
        /// <summary>Every mission the player may share, for Share all my missions (added 2026-12-25).</summary>
        public Func<List<Mission>> AllMine;
        readonly Dictionary<string, Tile> tiles = new Dictionary<string, Tile>();
        readonly Dictionary<string, Image> images = new Dictionary<string, Image>();
        readonly Timer timer = new Timer { Interval = 1000 };
        volatile bool dirty = true;
        string selected;
        bool busy;

        public MissionExplorer(PeerService svc, ShareSettings settings, string data, Dictionary<string, PspMaps.Installed> psp, Func<Mission> current, Action<string> import, Func<string, SharedPack, string> setUp = null)
        {
            this.setUp = setUp;
            this.svc = svc; this.settings = settings; this.data = data; this.psp = psp ?? new Dictionary<string, PspMaps.Installed>(); this.current = current; this.import = import;
            Text = "Mission Explorer Online";
            Width = 1180; Height = 800; MinimumSize = new Size(700, 420);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Bg; ForeColor = Text1; Font = new Font("Segoe UI", 9f);

            var top = new Panel { Dock = DockStyle.Top, Height = 104, BackColor = Color.FromArgb(30, 31, 38) };
            var opts = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 430, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(4, 6, 4, 0), BackColor = top.BackColor };
            opts.Controls.Add(internet);
            var capRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            capRow.Controls.Add(new Label { Text = "Share up to", AutoSize = true, ForeColor = Text1, Padding = new Padding(0, 4, 0, 0) });
            capRow.Controls.Add(cap);
            capRow.Controls.Add(new Label { Text = "MB    Find:", AutoSize = true, ForeColor = Text1, Padding = new Padding(0, 4, 0, 0) });
            capRow.Controls.Add(find);
            opts.Controls.Add(capRow);
            top.Controls.Add(status);
            top.Controls.Add(opts);

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(6), BackColor = top.BackColor };
            Button B(string t, Action a, string tip)
            {
                var b = new Button { Text = t, AutoSize = true, Height = 30, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(48, 50, 62), ForeColor = Text1, Margin = new Padding(0, 0, 6, 0) };
                b.FlatAppearance.BorderColor = Color.FromArgb(80, 82, 100);
                b.Click += (s, e) => a();
                new ToolTip().SetToolTip(b, tip);
                bottom.Controls.Add(b);
                return b;
            }
            play = B("Get && set up", Play, "One press: downloads the mission with its models, adds what else it needs, puts it in your missions and saves it, so your server plays it from its next start.");
            play.BackColor = Color.FromArgb(44, 92, 62);
            view = B("View map", ViewMap, "See the selected mission's maps large, block by block, with its enemies, boxes and doors, before importing it. One that isn't on this PC yet is downloaded first (it is not imported).");
            download = B("Download", Download, "Download the selected mission from the editors that have it (each piece is checked, then the whole pack and its signature).");
            importBtn = B("Import", Import, "Put the selected mission (downloaded or yours) into the Level Editor's mission list, as Import mission does.");
            block = B("Block creator", Block, "Stop listing, downloading, importing and sharing on this creator's missions (their key, not just the name).");
            share = B("Share my mission...", Share, "Pack the mission open in the Level Editor, signed as your Xbox 360 profile, and share it.");
            shareAll = B("Share all my missions...", ShareAll, "Put your whole mission list, or the part you tick, in one pack, signed as your Xbox 360 profile, and share it. Others get them all with one press.");
            remove = B("Remove from this PC", Remove, "Delete the selected pack from this PC: it stops being shared from here.");
            bottom.Controls.Add(progress);

            Controls.Add(grid);
            Controls.Add(top);
            Controls.Add(bottom);

            cap.Value = Math.Max(cap.Minimum, Math.Min(cap.Maximum, settings.CapMB));
            cap.ValueChanged += (s, e) => { settings.CapMB = (int)cap.Value; svc.Library.CapBytes = (long)settings.CapMB << 20; settings.Save(); dirty = true; };
            internet.Checked = svc.Internet;
            internet.CheckedChanged += (s, e) => Internet();
            find.TextChanged += (s, e) => dirty = true;
            svc.Changed += OnChanged;
            timer.Tick += (s, e) => { if (dirty) Rebuild(); };
            timer.Start();
            FormClosed += (s, e) => { svc.Changed -= OnChanged; timer.Stop(); foreach (var i in images.Values) i?.Dispose(); };
            Rebuild();
        }

        void OnChanged() => dirty = true;

        void Internet()
        {
            if (internet.Checked == svc.Internet) return;
            if (internet.Checked && !settings.Internet)
            {
                var r = MessageBox.Show(this, "Over the internet, other Level Editors find yours through BitTorrent's public DHT. That shows this PC's internet " +
                    "address and the sharing port (" + svc.Port + ") to anyone who looks, as any BitTorrent program does. Nothing else about you is sent: " +
                    "the missions' listings carry only what each pack says (its name, maps, and its creator's profile name and key).\n\nThe Level Editor also asks your router " +
                    "to open that port while it's open, a new one picked at random each time it starts.\n\nShare over the internet?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (r != DialogResult.Yes) { internet.Checked = false; return; }
            }
            settings.Internet = internet.Checked;
            settings.Save();
            svc.SetInternet(internet.Checked);
            dirty = true;
        }

        // ---------------- the list
        List<Item> Items()
        {
            var list = new Dictionary<string, Item>();
            foreach (var p in svc.Library.All) list[p.Id] = new Item { Pack = p, Local = true };
            foreach (var (p, n) in svc.Listed())
            {
                if (list.TryGetValue(p.Id, out var have)) have.Holders = n;
                else list[p.Id] = new Item { Pack = p, Holders = n };
            }
            var trust = Trust.Load();
            var taken = Taken.Load();
            foreach (var it in list.Values)
            {
                it.Status = Trust.Of(it.Pack.Creator, it.Pack.Fingerprint);
                var needs = Needs.Of(it.Pack.Manifest, data, psp);      // maps, enemies and music, and the game each map is from (added 2026-12-24)
                it.Ready = Needs.Line(needs, out it.IsReady);
                foreach (var n in needs.Where(n => n.Kind == "map" || !n.Have)) it.Maps.Add((n.Says, n.Have));
                var mine = taken.FirstOrDefault(r => r.Shared == it.Pack.Manifest.name && r.Fingerprint == it.Pack.Fingerprint);
                it.Newer = mine != null && mine.Id != it.Pack.Id && string.CompareOrdinal(it.Pack.Manifest.created, mine.Created) > 0;
            }
            string q = find.Text.Trim();
            return list.Values.Where(i => q.Length == 0 || (i.Pack.Manifest.name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (i.Pack.Creator ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(i => i.Status == Trust.Status.Blocked).ThenByDescending(i => i.Pack.Manifest.created).ToList();
        }

        Image ImageOf(SharedPack p)
        {
            string sha = p.ImageSha;
            if (sha == null) return null;
            if (images.TryGetValue(sha, out var img) && img != null) return img;
            var b = svc.Library.Image(p);
            if (b == null) return null;
            try { using (var ms = new MemoryStream(b)) img = new Bitmap(Image.FromStream(ms)); } catch { img = null; }
            images[sha] = img;
            return img;
        }

        void Rebuild()
        {
            dirty = false;
            var items = Items();
            grid.SuspendLayout();
            foreach (var id in tiles.Keys.Where(k => !items.Any(i => i.Pack.Id == k)).ToList()) { grid.Controls.Remove(tiles[id]); tiles[id].Dispose(); tiles.Remove(id); }
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (!tiles.TryGetValue(it.Pack.Id, out var t))
                {
                    t = new Tile();
                    t.Click += (s, e) => Pick(((Tile)s).Item.Pack.Id);
                    t.DoubleClick += (s, e) => { Pick(((Tile)s).Item.Pack.Id); if (((Tile)s).Item.Local) Import(); else Download(); };
                    tiles[it.Pack.Id] = t;
                    grid.Controls.Add(t);
                }
                t.Item = it; t.Picture = ImageOf(it.Pack); t.Selected = it.Pack.Id == selected;
                grid.Controls.SetChildIndex(t, i);
                t.Invalidate();
            }
            grid.ResumeLayout();
            if (items.Count == 0 && !grid.Controls.OfType<Label>().Any())
                grid.Controls.Add(new Label { Text = "No missions yet. Press Share my mission to share the one open in the Level Editor; missions other editors share show here as they are found.", AutoSize = true, ForeColor = Muted, Padding = new Padding(8) });
            if (items.Count > 0) foreach (var l in grid.Controls.OfType<Label>().ToList()) grid.Controls.Remove(l);
            if (selected != null && !tiles.ContainsKey(selected)) selected = null;
            var prof = data == null ? null : XeniaProfile.Current(XeniaProfile.GameRoot(data));
            int lan = svc.Peers.Count(p => p.Lan), net = svc.Peers.Count(p => !p.Lan), shared = svc.Library.Offered().Sum(p => MissionSet.Is(p.Manifest) ? p.Manifest.missions.Count : 1);
            string lanWay = svc.Lan ? "This network: working, " + lan + " editor" + (lan == 1 ? "" : "s") + " found."
                : svc.LanProblem != null ? "This network: NOT WORKING (" + svc.LanProblem + "). Editors met before are still asked." : "This network: off.";
            string dhtWay;
            switch (svc.DhtState)
            {
                case PeerService.DhtStates.Off: dhtWay = "Internet (BitTorrent DHT): off. Tick the box to share and find missions beyond this network."; break;
                case PeerService.DhtStates.Joining: dhtWay = "Internet (BitTorrent DHT): joining... this network works meanwhile."; break;
                case PeerService.DhtStates.Working: dhtWay = "Internet (BitTorrent DHT): working, " + (svc.Dht?.NodeCount ?? 0) + " nodes, " + net + " editor" + (net == 1 ? "" : "s") + " found" + ((svc.Punch?.Count.Calling ?? 0) is int c && c > 0 ? ", trying " + c + " more address" + (c == 1 ? "" : "es") : "") + ". " + svc.RouterStatus; break;
                default: dhtWay = "Internet (BitTorrent DHT): CAN'T BE REACHED. Only this network and editors met before are in use (" + net + " answering); the DHT is tried again every 2 minutes."; break;
            }
            status.Text = "This PC shares " + shared + " mission" + (shared == 1 ? "" : "s") + " (" + Mb(svc.Library.TotalBytes) + " of " + settings.CapMB + " MB) on port " + svc.Port + ".\n" +
                lanWay + "\n" + dhtWay + "\n" + (prof == null ? Trust.NoProfile : "Your missions are signed as " + prof.Gamertag + ".");
            UpdateButtons();
        }

        static string Mb(long b) => b < 1 << 20 ? (b / 1024.0).ToString("0.#") + " KB" : (b / 1048576.0).ToString("0.##") + " MB";

        void Pick(string id)
        {
            selected = id;
            foreach (var t in tiles.Values) { bool s = t.Item.Pack.Id == id; if (t.Selected != s) { t.Selected = s; t.Invalidate(); } }
            UpdateButtons();
        }

        Item Sel => selected != null && tiles.TryGetValue(selected, out var t) ? t.Item : null;

        void UpdateButtons()
        {
            var s = Sel;
            bool blocked = s?.Status == Trust.Status.Blocked;
            play.Enabled = !busy && s != null && !blocked && setUp != null && (s.Local || s.Holders > 0);
            view.Enabled = !busy && s != null && !blocked && (s.Local || s.Holders > 0);
            download.Enabled = !busy && s != null && !s.Local && !blocked && s.Holders > 0;
            importBtn.Enabled = !busy && s != null && s.Local && !blocked && import != null;
            block.Enabled = s != null && s.Status != Trust.Status.Mine;
            block.Text = blocked ? "Unblock creator" : "Block creator";
            share.Enabled = !busy && current != null;
            shareAll.Enabled = !busy && AllMine != null;
            remove.Enabled = !busy && s != null && s.Local;
        }

        // ---------------- buttons
        /// <summary>One press from the list to a mission the server plays (added 2026-12-24): fetched, what it needs added, imported and saved.</summary>
        async void Play()
        {
            var s = Sel;
            if (s == null || busy || setUp == null) return;
            string id = s.Pack.Id;
            if (!s.Local) { await Fetch(); s = Sel; if (IsDisposed || s == null || s.Pack.Id != id || !s.Local) return; }
            else if (s.Status == Trust.Status.NameClash && MessageBox.Show(this, "Another key has used the name " + s.Pack.Creator + " before: this may not be the player you know.\n\nSet it up anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            List<Needs.Need> Look()
            {
                if (data != null) { var now = PspMaps.InstalledMaps(data); psp.Clear(); foreach (var kv in now) psp[kv.Key] = kv.Value; }      // the editor's own list too: it is the same one
                return Needs.Of(s.Pack.Manifest, data, psp);
            }
            Needs.Reread();
            if (Look().Any(n => !n.Have && n.Kind != "music"))
                using (var f = new NeedsForm(s.Pack.Manifest.name, data, Look)) if (f.ShowDialog(this) != DialogResult.OK) { progress.Text = "Downloaded, not set up."; Rebuild(); return; }
            busy = true; UpdateButtons();
            try { progress.Text = setUp(s.Pack.Path, s.Pack); }
            catch (Exception e) { progress.Text = "It couldn't be set up: " + e.Message; }
            busy = false; dirty = true; UpdateButtons();
        }

        /// <summary>The selected mission's maps seen large (MapOverview.cs, added 2026-12-24); downloaded first when it isn't here, never imported.</summary>
        async void ViewMap()
        {
            var s = Sel;
            if (s == null || busy) return;
            string id = s.Pack.Id;
            if (!s.Local) { await Fetch(); s = Sel; if (s == null || s.Pack.Id != id || !s.Local) return; }
            string file = s.Pack.Path, creator = s.Pack.Creator, only = null;
            if (MissionSet.Is(s.Pack.Manifest))
                using (var c = new MissionChooser("View map", "Which mission of this pack do you want to see?", "View map", s.Pack.Manifest.missions.Select(n => (n, "", false)), one: true))
                { if (c.ShowDialog(this) != DialogResult.OK) return; only = c.Chosen.FirstOrDefault(); if (only == null) return; }
            busy = true; UpdateButtons();
            Mission m = null;
            try { m = await Task.Run(() => only != null ? MissionSet.Missions(file, data, psp, new[] { only }, null, lookOnly: true).First() : MissionPack.ImportMission(file, data, psp, out _, lookOnly: true)); }
            catch (Exception e) { progress.Text = "Its maps can't be shown: " + e.Message; }
            busy = false;
            if (IsDisposed) return;
            UpdateButtons();
            if (m == null) return;
            using (var f = new MapOverview(m, creator, data, import == null ? (Action)null : () => { Pick(id); Import(); })) f.ShowDialog(this);
        }

        async void Download() => await Fetch();

        async Task Fetch()
        {
            var s = Sel;
            if (s == null || s.Local || busy) return;
            if (s.Status == Trust.Status.NameClash &&
                MessageBox.Show(this, "Another key has used the name " + s.Pack.Creator + " before: this may not be the player you know.\n\nDownload it anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            busy = true; UpdateButtons();
            progress.Text = "Downloading " + s.Pack.Manifest.name + "...";
            try
            {
                var name = s.Pack.Manifest.name;
                await Task.Run(() => svc.Download(s.Pack.Id, (d, all) => { if (!IsDisposed) BeginInvoke((Action)(() => progress.Text = "Downloading " + name + ": " + (100 * d / Math.Max(1, all)) + "%")); }));
                progress.Text = "Downloaded " + name + " and checked it. Press Import to put it in your missions.";
            }
            catch (Exception e) { progress.Text = "Download failed: " + e.Message; }
            busy = false;
            if (!IsDisposed) Rebuild();
        }

        void Import()
        {
            var s = Sel;
            if (s == null || !s.Local || import == null) return;
            if (s.Status == Trust.Status.NameClash &&
                MessageBox.Show(this, "Another key has used the name " + s.Pack.Creator + " before: this may not be the player you know.\n\nImport it anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            import(s.Pack.Path);
            dirty = true;
        }

        void Block()
        {
            var s = Sel;
            if (s == null || s.Status == Trust.Status.Mine) return;
            if (s.Status == Trust.Status.Blocked) { Trust.Block(s.Pack.Fingerprint, false); progress.Text = "Unblocked " + s.Pack.Creator + "."; }
            else
            {
                if (MessageBox.Show(this, "Block " + s.Pack.Creator + " (key " + s.Pack.Fingerprint + ")?\n\nTheir missions are then not downloaded, imported or shared on from this PC. " +
                    "A blocked key stays blocked whatever name it uses.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Trust.Block(s.Pack.Fingerprint);
                progress.Text = "Blocked " + s.Pack.Creator + ".";
            }
            Rebuild();
        }

        void Share()
        {
            var m = current?.Invoke();
            if (m == null) { MessageBox.Show(this, "Open the mission to share in the Level Editor first.", Text); return; }
            var prof = data == null ? null : XeniaProfile.Current(XeniaProfile.GameRoot(data));
            if (prof == null) { MessageBox.Show(this, Trust.NoProfile, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            var r = MessageBox.Show(this, "Share \"" + m.Name + "\" as " + prof.Gamertag + "?\n\nYes: with a map image drawn from the mission.\nNo: pick a picture of your own for its map image.",
                Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return;
            try
            {
                Cursor = Cursors.WaitCursor;
                var models = Needs.ConvertModels(m, data);      // imported models go along by themselves (added 2026-12-24)
                Cursor = Cursors.Default;
                byte[] image;
                if (r == DialogResult.No)
                {
                    using (var d = new OpenFileDialog { Title = "Map image for " + m.Name, Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif" })
                    {
                        if (d.ShowDialog(this) != DialogResult.OK) return;
                        image = MapImage.FromPicture(d.FileName);
                    }
                }
                else image = MapImage.Make(m, data);
                string dir = Path.Combine(svc.Library.Folder, "incoming");
                Directory.CreateDirectory(dir);
                string tmp = Path.Combine(dir, "new-" + Guid.NewGuid().ToString("N") + ".psumission");
                MissionPack.Write(m, tmp, data, psp, Application.ProductVersion, image, prof);
                MissionPack.Open(tmp);
                var p = svc.Library.Add(tmp);
                if (svc.Library.TotalBytes > svc.Library.CapBytes) progress.Text = "Shared, but this PC now shares more than " + settings.CapMB + " MB: raise the limit or remove a mission.";
                else progress.Text = "Sharing " + m.Name + " (" + Mb(p.Size) + ")" + (models.Count > 0 ? ": " + string.Join(", ", models) : "") + ".";
                selected = p.Id;
                Rebuild();
            }
            catch (Exception e) { Cursor = Cursors.Default; MessageBox.Show(this, "The mission couldn't be shared: " + e.Message, Text); }
        }

        /// <summary>The whole mission list as one pack (MissionSet, added 2026-12-25); the player can untick some. The one shared before under that name is taken off, so only the newest is listed.</summary>
        async void ShareAll()
        {
            if (busy || AllMine == null) return;
            var prof = data == null ? null : XeniaProfile.Current(XeniaProfile.GameRoot(data));
            if (prof == null) { MessageBox.Show(this, Trust.NoProfile, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            var all = AllMine();
            if (all.Count == 0) { MessageBox.Show(this, "There is no mission of yours in the list yet. The server's own missions aren't shared: everybody has them.", Text); return; }
            List<Mission> chosen;
            var others = Taken.FromOthers();
            using (var c = new MissionChooser("Share all my missions", "These go into one pack, shared as " + prof.Gamertag + ". Untick what you want to keep to yourself. Missions you got from other players are left unticked: they share them already.",
                "Share them", all.Select(m => (m.Name, m.Blocks.Count + " block" + (m.Blocks.Count == 1 ? "" : "s") + (m.Enabled ? "" : ", switched off") + (others.TryGetValue(m.Name, out var by) ? ", from " + by : ""), !others.ContainsKey(m.Name)))))
            {
                if (c.ShowDialog(this) != DialogResult.OK) return;
                var on = new HashSet<string>(c.Chosen); chosen = all.Where(m => on.Contains(m.Name)).ToList();
            }
            busy = true; UpdateButtons();
            string name = "All missions of " + prof.Gamertag;
            try
            {
                string dir = Path.Combine(svc.Library.Folder, "incoming"); Directory.CreateDirectory(dir);
                string tmp = Path.Combine(dir, "new-" + Guid.NewGuid().ToString("N") + ".psumission");
                var left = new List<string>();
                await Task.Run(() =>
                {
                    MissionSet.Write(name, chosen, tmp, data, psp, Application.ProductVersion, prof, left, (i, n) => { if (!IsDisposed && (i % 10 == 0 || i == n)) BeginInvoke((Action)(() => progress.Text = "Packing mission " + i + " of " + n + "...")); });
                    MissionPack.Open(tmp);
                });
                var p = svc.Library.Add(tmp);
                foreach (var was in svc.Library.All.Where(x => x.Id != p.Id && x.Fingerprint == p.Fingerprint && MissionSet.Is(x.Manifest) && x.Manifest.name == name).ToList()) svc.Library.Remove(was.Id);
                progress.Text = "Sharing " + p.Manifest.missions.Count + " missions in one pack (" + Mb(p.Size) + ")." + (svc.Library.TotalBytes > svc.Library.CapBytes ? " This PC now shares more than " + settings.CapMB + " MB: raise the limit or remove a mission." : "");
                selected = p.Id;
                if (left.Count > 0) MessageBox.Show(this, left.Count + " mission" + (left.Count == 1 ? "" : "s") + " couldn't go in:\n\n" + string.Join("\n", left.Take(15)) + (left.Count > 15 ? "\nand " + (left.Count - 15) + " more" : ""), Text);
            }
            catch (Exception e) { if (!IsDisposed) MessageBox.Show(this, "The missions couldn't be shared: " + e.Message, Text); }
            busy = false;
            if (!IsDisposed) Rebuild();
        }

        void Remove()
        {
            var s = Sel;
            if (s == null || !s.Local) return;
            if (MessageBox.Show(this, "Remove " + s.Pack.Manifest.name + " from this PC? It stops being shared from here (missions already imported stay in your list).", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            if (!svc.Library.Remove(s.Pack.Id)) progress.Text = "It couldn't be removed (is it open somewhere?).";
            Rebuild();
        }

        /// <summary>Draws the window to a picture, for checking (--share-shot).</summary>
        public void Shot(string path)
        {
            Rebuild();
            if (tiles.Count > 0) Pick(tiles.Keys.First());
            Application.DoEvents();
            using (var bmp = new Bitmap(Width, Height)) { DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height)); bmp.Save(path); }
        }

        // ---------------- one mission
        sealed class Tile : Control
        {
            public Item Item; public Image Picture; public bool Selected;
            static readonly Font Mono = new Font("Consolas", 8f);
            public Tile()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Size = new Size(300, 318); Margin = new Padding(6); Cursor = Cursors.Hand;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                g.Clear(Bg);
                using (var b = new SolidBrush(Selected ? CardSel : Card)) g.FillRectangle(b, 0, 0, Width, Height);
                if (Selected) using (var pen = new Pen(Info, 2)) g.DrawRectangle(pen, 1, 1, Width - 2, Height - 2);
                if (Item == null) return;
                var p = Item.Pack;
                var pic = new Rectangle(6, 6, 288, 162);
                if (Picture != null) g.DrawImage(Picture, pic);
                else
                {
                    using (var b = new SolidBrush(Color.FromArgb(20, 22, 30))) g.FillRectangle(b, pic);
                    TextRenderer.DrawText(g, "map image coming", Font, pic, Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                if (Item.Status == Trust.Status.Blocked) using (var b = new SolidBrush(Color.FromArgb(170, 20, 20, 24))) g.FillRectangle(b, pic);
                int y = 172;
                using (var f = new Font("Segoe UI", 10.5f, FontStyle.Bold))
                    TextRenderer.DrawText(g, p.Manifest.name, f, new Rectangle(6, y, 288, 20), Text1, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += 21;
                Color tc = Item.Status == Trust.Status.Mine ? Good : Item.Status == Trust.Status.Known ? Info : Item.Status == Trust.Status.New ? Warn : Bad;
                string who = Item.Status == Trust.Status.Mine ? "yours" : Item.Status == Trust.Status.Known ? "seen before" : Item.Status == Trust.Status.New ? "new creator"
                    : Item.Status == Trust.Status.NameClash ? "NAME CLASH: another key used this name" : "blocked";
                TextRenderer.DrawText(g, "by " + p.Creator + "  ", Font, new Point(6, y), Text1, TextFormatFlags.NoPrefix);
                int w = TextRenderer.MeasureText(g, "by " + p.Creator + "  ", Font, Size.Empty, TextFormatFlags.NoPrefix).Width;
                TextRenderer.DrawText(g, who, Font, new Rectangle(6 + w, y, 288 - w, 18), tc, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += 18;
                TextRenderer.DrawText(g, "key " + p.Fingerprint, Mono, new Point(6, y), Muted, TextFormatFlags.NoPrefix);
                y += 16;
                int models = p.Manifest.entries.Count(x => x.name.StartsWith("models/"));
                string where = Item.Local ? "on this PC" + (Item.Holders > 0 ? ", " + Item.Holders + " other editor" + (Item.Holders == 1 ? "" : "s") : "") : Item.Holders + " editor" + (Item.Holders == 1 ? " has" : "s have") + " it";
                TextRenderer.DrawText(g, Mb(p.Size) + "  ·  " + (MissionSet.Is(p.Manifest) ? p.Manifest.missions.Count + " missions" : p.Manifest.blocks + " block" + (p.Manifest.blocks == 1 ? "" : "s")) + (models > 0 ? ", " + models + " model" + (models == 1 ? "" : "s") : "") + "  ·  " + where,
                    Font, new Rectangle(6, y, 288, 18), Item.Local ? Good : Text1, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += 19;
                int miss = Item.Maps.Count(m => !m.Have);
                TextRenderer.DrawText(g, (Item.Newer ? "NEW VERSION.  " : "") + Item.Ready, Font, new Rectangle(6, y, 290, 18), Item.Newer ? Info : Item.IsReady ? Good : Warn, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += 17;
                using (var small = new Font("Segoe UI", 7.5f))
                {
                    // the missing ones first
                    var shown = Item.Maps.OrderBy(m => m.Have).Take(miss == 0 ? 2 : 3).ToList();
                    foreach (var m in shown)
                    {
                        TextRenderer.DrawText(g, (m.Have ? "✓ " : "✗ ") + m.Text, small, new Rectangle(12, y, 282, 14), m.Have ? Muted : Warn, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        y += 14;
                    }
                    if (Item.Maps.Count > shown.Count) TextRenderer.DrawText(g, "and " + (Item.Maps.Count - shown.Count) + " more", small, new Point(12, y), Muted, TextFormatFlags.NoPrefix);
                }
            }
        }
    }
}
