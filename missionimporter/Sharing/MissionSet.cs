using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using NpcViewer;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// Many missions as one pack (added 2026-12-25: "make it where I can share my entire mission list as a pack so that way I can easily mass share all missions with
    /// people"). The same signed file a single mission travels in, container version 3: its manifest names every mission (missions), and in place of mission.json it
    /// holds missions/1.json, 2.json, ... each a list of mission files' contents. Models are in it once however many missions use them; the game's own maps never are.
    /// Level Editors from before this don't list it (its entries' names aren't theirs), and still list everything else.
    /// </summary>
    public static class MissionSet
    {
        const int PartSize = 8 << 20;
        static readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public static bool Is(MissionPack.Manifest man) => man?.missions != null && man.missions.Count > 0;

        /// <summary>
        /// Packs the missions under one name. One that can't go in is left out and named in left, with why; the others still go. progress: missions done, of all.
        /// </summary>
        public static string Write(string name, IList<Mission> missions, string path, string data, Dictionary<string, PspMaps.Installed> psp, string tool, XeniaProfile profile, List<string> left, Action<int, int> progress = null)
        {
            if (profile == null) throw new InvalidOperationException(Trust.NoProfile);
            var models = new Dictionary<string, (string InPack, byte[] Bytes)>(StringComparer.OrdinalIgnoreCase);
            var files = new List<(string Name, byte[] Bytes)>();
            var maps = new Dictionary<string, MissionFile.MapRef>(StringComparer.OrdinalIgnoreCase);
            var enemies = new SortedSet<string>(StringComparer.Ordinal); var music = new SortedSet<string>(StringComparer.Ordinal); var names = new List<string>();
            var part = new StringBuilder("["); int parts = 0, blocks = 0;
            void Close()
            {
                if (part.Length <= 1) return;
                files.Add(("missions/" + ++parts + ".json", new UTF8Encoding(false).GetBytes(part.Append(']').ToString())));
                part = new StringBuilder("[");
            }
            for (int i = 0; i < missions.Count; i++)
            {
                var m = missions[i];
                try
                {
                    if (string.IsNullOrWhiteSpace(m.Name) || names.Contains(m.Name)) throw new InvalidOperationException("its name is empty or used twice");
                    Needs.ConvertModels(m, data);
                    var c = MissionPack.ContentOf(m, data, psp, tool, models);
                    string one = js.Serialize(c);
                    var needs = new MissionPack.Manifest(); Needs.Note(m, needs);
                    if (part.Length > 1 && part.Length + one.Length > PartSize) Close();
                    if (part.Length > 1) part.Append(',');
                    part.Append(one);
                    names.Add(m.Name); blocks += m.Blocks.Count;
                    enemies.UnionWith(needs.enemies); music.UnionWith(needs.music);
                    foreach (var r in c.maps) if (r.File != null && !maps.ContainsKey(r.File)) maps[r.File] = new MissionFile.MapRef { File = r.File, Psp = r.Psp, Label = r.Label, Source = r.Source };
                }
                catch (Exception e) { left?.Add(m.Name + ": " + e.Message); }
                progress?.Invoke(i + 1, missions.Count);
            }
            Close();
            if (names.Count == 0) throw new InvalidOperationException("none of these missions could be packed" + (left?.Count > 0 ? ": " + left[0] : "."));
            files.Insert(0, ("map.jpg", Cover(name, names, profile.Gamertag)));
            foreach (var x in models.Values.GroupBy(x => x.InPack)) files.Add((x.Key, x.First().Bytes));
            return MissionPack.Sign(new MissionPack.Manifest
            {
                version = MissionPack.SetVersion, tool = tool, name = name, location = names.Count + " missions", maxRank = "S2", blocks = blocks, missions = names,
                maps = maps.Values.ToList(), enemies = enemies.ToList(), music = music.ToList(),
            }, files, path, profile);
        }

        /// <summary>The missions of a pack that was opened, only (names: these of them; null: all). lookOnly: nothing is written on this PC.</summary>
        public static List<Mission> Missions(string path, string data, Dictionary<string, PspMaps.Installed> psp, ICollection<string> names, List<string> notes, bool lookOnly = false)
        {
            var o = MissionPack.Open(path);
            if (o.Status == Trust.Status.Blocked) throw new InvalidOperationException("you blocked this pack's creator (" + o.Manifest.creator.name + ")");
            MissionPack.KeepModels(o, lookOnly);
            var list = new List<Mission>();
            foreach (var f in o.Files.Where(f => f.Key.StartsWith("missions/")).OrderBy(f => int.Parse(Path.GetFileNameWithoutExtension(f.Key))))
                foreach (var c in js.Deserialize<List<MissionFile.Content>>(Encoding.UTF8.GetString(f.Value)))
                {
                    if (c?.mission == null || c.format != MissionFile.Format || names != null && !names.Contains(c.mission.Name)) continue;
                    MissionPack.PlaceModels(c);
                    var said = new List<string>();
                    list.Add(MissionFile.Take(c, data, psp, said));
                    if (notes != null && said.Count > 0) notes.Add(c.mission.Name + ": " + said[0]);
                }
            if (!lookOnly) Trust.Note(o.Manifest.creator.name, o.Manifest.creator.xuid, o.Manifest.creator.fingerprint);
            return list;
        }

        /// <summary>The set's picture: how many missions, by whom, and some of their names.</summary>
        static byte[] Cover(string name, List<string> names, string by)
        {
            using (var bmp = new Bitmap(MapImage.Width, MapImage.Height))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (var bg = new LinearGradientBrush(new Rectangle(0, 0, MapImage.Width, MapImage.Height), Color.FromArgb(24, 44, 86), Color.FromArgb(6, 10, 22), 60f)) g.FillRectangle(bg, 0, 0, MapImage.Width, MapImage.Height);
                MapImage.Text(g, names.Count + " mission" + (names.Count == 1 ? "" : "s"), new RectangleF(12, 10, 360, 44), 26, Color.White, true);
                MapImage.Text(g, "in one pack by " + by, new RectangleF(14, 52, 360, 20), 10, Color.FromArgb(255, 180, 90), true);
                int step = Math.Max(1, names.Count / 16), row = 0;
                foreach (var n in names.Where((x, i) => i % step == 0).Take(16)) { MapImage.Text(g, n, new RectangleF(14 + row % 2 * 184, 80 + row / 2 * 13, 178, 13), 7.5f, Color.FromArgb(190, 206, 232)); row++; }
                using (var bar = new SolidBrush(Color.FromArgb(200, 0, 0, 0))) g.FillRectangle(bar, 0, MapImage.Height - 24, MapImage.Width, 24);
                MapImage.Text(g, name, new RectangleF(6, MapImage.Height - 23, MapImage.Width - 12, 22), 10, Color.White, true);
                return MapImage.Jpeg(bmp);
            }
        }
    }

    /// <summary>A list of missions with a tick each and a search box: which go in a pack, and which of a pack are set up (added 2026-12-25). one: pick a single one.</summary>
    public sealed class MissionChooser : Form
    {
        readonly ListView list = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, HideSelection = false };
        readonly TextBox find = new TextBox { Dock = DockStyle.Fill };
        readonly Label count = new Label { AutoSize = true, Padding = new Padding(4, 8, 8, 0) };
        readonly HashSet<string> on = new HashSet<string>();
        readonly List<(string Name, string Note)> all;
        readonly bool one; bool filling; Button ok;
        public string NoteText;
        public List<string> Chosen => one ? list.SelectedItems.Cast<ListViewItem>().Select(i => i.Text).ToList() : all.Select(a => a.Name).Where(on.Contains).ToList();

        public MissionChooser(string title, string say, string button, IEnumerable<(string Name, string Note, bool On)> missions, bool one = false)
        {
            this.one = one;
            var given = missions.ToList(); all = given.Select(g => (g.Name, g.Note)).ToList(); foreach (var g in given.Where(g => g.On)) on.Add(g.Name);
            Text = title; Width = 640; Height = 640; MinimumSize = new Size(440, 360); StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false; Font = new Font("Segoe UI", 9f);
            list.CheckBoxes = !one; list.MultiSelect = false; list.Columns.Add("Mission", 360); list.Columns.Add("", 230);
            var head = new Label { Text = say, Dock = DockStyle.Top, AutoSize = false, Height = 58, Padding = new Padding(8, 8, 8, 0) };
            var search = new TableLayoutPanel { Dock = DockStyle.Top, Height = 30, ColumnCount = 2 };
            search.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60)); search.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            search.Controls.Add(new Label { Text = "Find:", AutoSize = true, Padding = new Padding(6, 6, 0, 0) }, 0, 0); search.Controls.Add(find, 1, 0);
            var foot = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(6) };
            Button B(string t, Action a) { var b = new Button { Text = t, AutoSize = true, Height = 28 }; b.Click += (s, e) => a(); foot.Controls.Add(b); return b; }
            ok = B(button, () => { DialogResult = DialogResult.OK; Close(); }); AcceptButton = ok;
            CancelButton = B("Cancel", () => { DialogResult = DialogResult.Cancel; Close(); });
            if (!one) { B("Tick all shown", () => Tick(true)); B("Untick all shown", () => Tick(false)); }
            foot.Controls.Add(count);
            Controls.Add(list); Controls.Add(search); Controls.Add(head); Controls.Add(foot);
            find.TextChanged += (s, e) => Fill();
            list.ItemChecked += (s, e) => { if (filling) return; if (e.Item.Checked) on.Add(e.Item.Text); else on.Remove(e.Item.Text); Say(); };
            list.SelectedIndexChanged += (s, e) => Say();
            if (one) list.DoubleClick += (s, e) => { if (list.SelectedItems.Count > 0) { DialogResult = DialogResult.OK; Close(); } };
            Fill();
        }

        void Fill()
        {
            filling = true; list.BeginUpdate(); list.Items.Clear();
            string q = find.Text.Trim();
            list.Items.AddRange(all.Where(a => q.Length == 0 || a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).Select(a => new ListViewItem(new[] { a.Name, a.Note ?? "" }) { Checked = !one && on.Contains(a.Name) }).ToArray());
            list.EndUpdate(); filling = false; Say();
        }
        void Tick(bool yes)
        {
            filling = true; foreach (ListViewItem i in list.Items) { i.Checked = yes; if (yes) on.Add(i.Text); else on.Remove(i.Text); }
            filling = false; Say();
        }
        void Say() { count.Text = one ? all.Count + " missions" : on.Count + " of " + all.Count + " ticked"; if (ok != null) ok.Enabled = one ? list.SelectedItems.Count > 0 : on.Count > 0; }
    }
}
