using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NpcViewer
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var f = new MapForm(args.Length > 0 && !args[0].StartsWith("--") ? args[0] : null);
            if (args.Length >= 2 && args[0] == "--shot")      // --shot <out.png> [map file] [game folder]: the whole window, drawn off screen, for checking
            {
                f = new MapForm(args.Length > 3 ? args[3] : null) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false };
                f.Shot = args[1];
                f.ShotMap = args.Length > 2 ? args[2] : null;
                f.ShotTop = args.Length > 4 && args[4] == "top";        // [top]: from above
                if (args.Length > 4 && args[4].StartsWith("at="))       // [at=x,y,z,facing]: a player's eye standing there (facing as a mission's spots)
                {
                    var v = args[4].Substring(3).Split(',').Select(t => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    f.ShotAt = (v[0], v[1], v[2], v.Length > 3 ? v[3] : 0);
                }
            }
            Application.Run(f);
        }
    }
    /// <summary>One map file of the game (DATA/Scene or Scene2), and what dev/Maps.json says uses it.</summary>
    sealed class MapRow
    {
        public string Path, File, Folder;
        public List<(string Name, string Kind, float X, float Y, float Z, float Facing)> Places = new List<(string, string, float, float, float, float)>();
        public List<string> Missions = new List<string>();
        public bool Decor => Folder == "Object";          // a festival or holiday decoration set (Object/xf_ob_*.nbl), not a map
        public bool Pc;                                   // a PC version map file found in the dev folder (the PC's names are scrambled: Label says what it holds)
        public string Label = "";
        public bool Psp;                                  // a Phantasy Star Portable map the DLC Importer put in DATA/DLC-PSP (creator 2026-11-15)
        public string Code => Psp ? "psp" : Pc ? "pc" : Decor ? "ob" : File.Length > 8 ? File.Substring(6, 2) : "";
        public override string ToString()
        {
            string used = Places.Count > 0 ? string.Join(", ", Places.Select(p => p.Name).Distinct()) : Missions.Count > 0 ? Missions[0] : "";
            if (Decor) return "decor    " + File.Replace("xf_ob_", "") + " (event decorations)";
            if (Psp) return "psp      " + Label + "  (" + File.Replace(".nbl", "") + ")";
            if (Pc) return "pc       " + Label + "  (" + Folder + ", " + File.Substring(0, Math.Min(8, File.Length)) + ")";
            return File.Replace("xf_sn_", "").Replace("_00", "").PadRight(8) + " " + (used.Length > 0 ? used : "(" + MapForm.AreaName(Code) + ")");
        }
    }
    /// <summary>
    /// The Map Viewer (creator 2026-11-11): every map and mission map in the player's own game, the names of the parts inside each file (rooms,
    /// floors, props: the .ynj shapes), which of the server's places and mission blocks use it, a view to walk or fly through, the camera's
    /// position to copy, and a notes box per map saved in dev/MapNotes.json, for the creator to say what each area is.
    /// Keys: W A S D or arrows move, Q / E down and up, Shift faster; drag to look; the wheel changes speed. Top view shows the whole map from above.
    /// 1 / 2 / 3 switch Default / BLEND ALPHA / BLEND ADDITIVE.
    /// </summary>
    sealed partial class MapForm : Form
    {
        readonly TextBox search = new TextBox { Dock = DockStyle.Top };
        readonly ListBox maps = new ListBox { Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f), IntegralHeight = false };
        readonly CheckedListBox parts = new CheckedListBox { Dock = DockStyle.Bottom, Height = 200, Font = new Font("Consolas", 8.5f), CheckOnClick = true, IntegralHeight = false };
        readonly PictureBox view = new PictureBox { Dock = DockStyle.Fill, BackColor = Color.FromArgb(32, 32, 40) };
        readonly TextBox info = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, Font = new Font("Segoe UI", 9f), ScrollBars = ScrollBars.Vertical };
        readonly TextBox notes = new TextBox { Dock = DockStyle.Fill, Multiline = true, Font = new Font("Segoe UI", 9.5f), ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
        readonly ComboBox places = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly CheckBox top = new CheckBox { Text = "Top view", AutoSize = true };
        readonly ComboBox blend = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
        readonly TrackBar blendBright = new TrackBar { Minimum = 0, Maximum = 200, Value = 100, TickFrequency = 25, AutoSize = false, Width = 120, Height = 24 };
        readonly Label blendBrightLbl = new Label { Text = "100%", AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        readonly CheckBox blendAll = new CheckBox { Text = "Blend all", AutoSize = true };
        readonly ComboBox filter = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
        readonly CheckBox zEarly = new CheckBox { Text = "ZEarly", AutoSize = true, Checked = true };
        readonly CheckBox zWrite = new CheckBox { Text = "ZWrite", AutoSize = true, Checked = true };
        readonly CheckBox wire = new CheckBox { Text = "Wireframe", AutoSize = true };
		readonly CheckBox showTex = new CheckBox { Text = "Textures", AutoSize = true, Checked = true };
		readonly ComboBox resScale = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
		// 0=1x (default), 1=Auto, 2=2x, 3=3x, 4=4x, 5=8x
		int resMode = 0;
		readonly Button copyPos = new Button { Text = "Copy position", AutoSize = true };
        readonly Label where = new Label { AutoSize = true, ForeColor = Color.White, BackColor = Color.FromArgb(32, 32, 40), Font = new Font("Consolas", 9.5f) };
        readonly Timer tick = new Timer { Interval = 33 };
        readonly HashSet<Keys> held = new HashSet<Keys>();
        readonly List<MapRow> rows = new List<MapRow>();
        Dictionary<string, string> notesByMap = new Dictionary<string, string>();
        string devDir, notesFile;
        MapRow shown;
        byte[] archive;
        Nbl nbl;
        List<Texture> textures;
        readonly Dictionary<string, Model> shapeCache = new Dictionary<string, Model>();
        Model model, flat;
        float flatAt = float.NaN;
        float cx, cy, cz, yaw, pitch, speed = 4, zoom = 1;
        Point drag;
        bool dragging, dirty = true, sharpen, loadingNotes;
        public string Shot, ShotMap;
        public (float X, float Y, float Z, float Facing)? ShotAt;
        public bool ShotTop;
        public MapForm(string gameArg)
        {
            Text = "Map Viewer";
            Width = 1280; Height = 800;
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            var left = new Panel { Dock = DockStyle.Left, Width = 380 };
            left.Controls.Add(maps);
            left.Controls.Add(new Label { Text = "Parts in this map (the names in its file; untick to hide):", Dock = DockStyle.Bottom, Height = 18 });
            left.Controls.Add(parts);
            left.Controls.Add(search);
            left.Controls.Add(new Label { Text = "Search (cg0002, Colony, Raffon, block, notes...):", Dock = DockStyle.Top, Height = 18 });
            left.Controls.Add(FolderBar());          // Open folder... / Open file... (MapViewer.Folders.cs, added 2026-12-20)
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(2) };
            bar.Controls.Add(top);
            blend.Items.AddRange(new object[] { "Default", "BLEND ALPHA", "BLEND ADDITIVE", "BLEND LIGHTEN", "BLEND DARKEN" });
            blend.SelectedIndex = 0;
            bar.Controls.Add(blend);
            bar.Controls.Add(blendAll);
            filter.Items.AddRange(new object[] { "Default", "PS2 Bilinear", "Xbox 360 MSAA" });
            filter.SelectedIndex = 0;
            bar.Controls.Add(filter);
            bar.Controls.Add(new Label { Text = "Bright", AutoSize = true, Padding = new Padding(8, 6, 0, 0) });
            bar.Controls.Add(blendBright);
            bar.Controls.Add(blendBrightLbl);
            bar.Controls.Add(zEarly);
            bar.Controls.Add(zWrite);
			bar.Controls.Add(wire);
			bar.Controls.Add(showTex);
			resScale.Items.AddRange(new object[] { "1x (fastest)", "Auto", "2x", "3x", "4x", "8x (full)" });
			resScale.SelectedIndex = 0;   // 1x default
			bar.Controls.Add(new Label { Text = "Res:", AutoSize = true, Padding = new Padding(4, 6, 0, 0) });
			bar.Controls.Add(resScale);
			bar.Controls.Add(copyPos);
            bar.Controls.Add(new Label { Text = "  Go to:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            places.Dock = DockStyle.None; places.Width = 260;
            bar.Controls.Add(places);
            bar.Controls.Add(new Label { Text = "  WASD move, Q/E up/down, Shift fast, drag look, wheel = speed", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 170, ColumnCount = 2 };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            var notesBox = new Panel { Dock = DockStyle.Fill };
            notesBox.Controls.Add(notes);
            notesBox.Controls.Add(new Label { Text = "Your notes on this map (what each area is). Saved by itself:", Dock = DockStyle.Top, Height = 18 });
            bottom.Controls.Add(info, 0, 0);
            bottom.Controls.Add(notesBox, 1, 0);
            var right = new Panel { Dock = DockStyle.Fill };
            right.Controls.Add(view);
            right.Controls.Add(bottom);
            right.Controls.Add(bar);
            view.Controls.Add(where);
            where.Location = new Point(6, 6);
            Controls.Add(right);
            Controls.Add(new Splitter { Dock = DockStyle.Left });
            Controls.Add(left);
            search.TextChanged += (s, e) => Fill();
            maps.SelectedIndexChanged += (s, e) => Open(maps.SelectedItem as MapRow);
            parts.ItemCheck += (s, e) => BeginInvoke((Action)(() => { Rebuild(); dirty = true; }));
            top.CheckedChanged += (s, e) => { dirty = true; ActiveControl = null; };
            blend.SelectedIndexChanged += (s, e) =>
            {
                switch (blend.SelectedIndex)
                {
                    case 1: Render.BlendMode = TexBlend.Alpha; break;
                    case 2: Render.BlendMode = TexBlend.Additive; break;
                    case 3: Render.BlendMode = TexBlend.Lighten; break;
                    case 4: Render.BlendMode = TexBlend.Darken; break;
                    default: Render.BlendMode = TexBlend.Default; break;
                }
                dirty = true; ActiveControl = null;
            };
            blendBright.ValueChanged += (s, e) =>
            {
                Render.BlendBright = blendBright.Value / 100f;
                blendBrightLbl.Text = blendBright.Value + "%";
                dirty = true;
            };
            blendAll.CheckedChanged += (s, e) => { Render.BlendAll = blendAll.Checked; dirty = true; ActiveControl = null; };
            filter.SelectedIndexChanged += (s, e) =>
            {
                Render.Filter = filter.SelectedIndex == 1 ? TexFilter.Ps2Bilinear : filter.SelectedIndex == 2 ? TexFilter.Xbox360Msaa : TexFilter.Default;
                dirty = true; ActiveControl = null;
            };
            zEarly.CheckedChanged += (s, e) => { Render.ZEarly = zEarly.Checked; dirty = true; ActiveControl = null; };
            zWrite.CheckedChanged += (s, e) => { Render.ZWrite = zWrite.Checked; dirty = true; ActiveControl = null; };
            wire.CheckedChanged += (s, e) => { Render.Wireframe = wire.Checked; dirty = true; ActiveControl = null; };
			showTex.CheckedChanged += (s, e) => { Render.ShowTextures = showTex.Checked; dirty = true; ActiveControl = null; };
			resScale.SelectedIndexChanged += (s, e) =>
			{
				resMode = resScale.SelectedIndex;
				dirty = true;
				ActiveControl = null;
			};
			places.SelectedIndexChanged += (s, e) => { if (shown != null && places.SelectedIndex > 0) { GoTo(shown.Places[places.SelectedIndex - 1]); ActiveControl = null; } };
            copyPos.Click += (s, e) => Clipboard.SetText(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} at x {1:0.0}, y {2:0.0}, z {3:0.0}, facing {4:0}", shown?.File, cx, cy, cz, Facing()));
            notes.TextChanged += (s, e) => { if (!loadingNotes && shown != null) { notesByMap[shown.File] = notes.Text; SaveNotes(); } };
            view.MouseDown += (s, e) => { dragging = true; drag = e.Location; ActiveControl = null; };
            view.MouseUp += (s, e) => dragging = false;
            view.MouseMove += (s, e) =>
            {
                if (!dragging) return;
                if (top.Checked) { cx -= (e.X - drag.X) * 2 / zoom; cz -= (e.Y - drag.Y) * 2 / zoom; }
                else { yaw -= (e.X - drag.X) * 0.3f; pitch = Math.Max(-85, Math.Min(85, pitch - (e.Y - drag.Y) * 0.3f)); }
                drag = e.Location;
                dirty = true;
            };
            view.MouseWheel += (s, e) =>
            {
                if (top.Checked) zoom = Math.Max(0.05f, Math.Min(40f, zoom * (e.Delta > 0 ? 1.2f : 1 / 1.2f)));
                else speed = Math.Max(0.5f, Math.Min(200f, speed * (e.Delta > 0 ? 1.3f : 1 / 1.3f)));
                dirty = true;
            };
            view.Resize += (s, e) => dirty = true;
            KeyDown += (s, e) =>
            {
                if (ActiveControl != null) return;
                held.Add(e.KeyCode); e.Handled = true;
            };
            KeyUp += (s, e) => held.Remove(e.KeyCode);
            Deactivate += (s, e) => held.Clear();
			tick.Tick += (s, e) => Step();
			Shown += (s, e) => Start(gameArg);
			ApplyDarkTheme(this);
        }
        public static string AreaName(string code)
        {
            switch (code)
            {
                case "cg": return "Guardians Colony";
                case "cx": return "Parum city";
                case "cy": return "Neudaiz city";
                case "sn": return "space and ship missions";
                case "bs": return "boss arena";
                case "cm": return "My Room";
                case "sf": return "Parum field (Raffon)";
                case "sk": return "Neudaiz field";
                case "sr": return "ruins";
                case "ob": return "event decorations";
                case "pc": return "PC version map";
                case "psp": return "Phantasy Star Portable map";
                default: return "other";
            }
        }
        void Start(string gameArg)
        {
            string here = AppDomain.CurrentDomain.BaseDirectory;
            devDir = here;
            string data = FindData(gameArg, here);
            if (data == null)
            {
                MessageBox.Show(this, "The game's map files (DATA\\Scene) weren't found. This viewer belongs in the dev folder of the game folder.", Text);
                using (var pick = new FolderBrowserDialog { Description = "Pick the game folder (Xenia PSU Private EMU)" })
                    if (pick.ShowDialog(this) == DialogResult.OK) data = FindData(pick.SelectedPath, pick.SelectedPath);
                if (data == null) { Close(); return; }
            }
            notesFile = Path.Combine(here, "MapNotes.json");
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            try { if (File.Exists(notesFile)) notesByMap = js.Deserialize<Dictionary<string, string>>(File.ReadAllText(notesFile)) ?? notesByMap; } catch (Exception) { }
            var used = new Dictionary<string, Dictionary<string, object>>();
            try
            {
                string mapsJson = Path.Combine(here, "Maps.json");
                if (File.Exists(mapsJson))
                    foreach (var o in js.Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(mapsJson))) used[o["file"].ToString()] = o;
            }
            catch (Exception) { }
            var copies = new HashSet<string>(PspMaps.InstalledMaps(data).Values.Select(v => v.Path), StringComparer.OrdinalIgnoreCase);    // PSP maps the DLC Importer put in Scene/Scene2: shown in the PSP group
            foreach (var folder in new[] { "Scene", "Scene2", "Object" })
            {
                string dir = Path.Combine(data, folder);
                if (!Directory.Exists(dir)) continue;
                foreach (var path in Directory.GetFiles(dir, folder == "Object" ? "xf_ob_*.nbl" : "xf_sn_*.nbl").OrderBy(p => p))
                {
                    if (copies.Contains(path)) continue;
                    var row = new MapRow { Path = path, File = Path.GetFileNameWithoutExtension(path), Folder = folder };
                    if (used.TryGetValue(row.File, out var u))
                    {
                        if (u.TryGetValue("places", out var pl) && pl is System.Collections.ArrayList pls)
                            foreach (Dictionary<string, object> p in pls)
                            {
                                var sp = (p["spawn"] as System.Collections.ArrayList)?.Cast<object>().Select(Convert.ToSingle).ToArray() ?? new float[3];
                                row.Places.Add((p["name"].ToString(), p["kind"].ToString(), sp[0], sp[1], sp[2], Convert.ToSingle(p["facing"])));
                            }
                        if (u.TryGetValue("missions", out var mi) && mi is System.Collections.ArrayList mis) row.Missions = mis.Cast<object>().Select(x => x.ToString()).ToList();
                    }
                    rows.Add(row);
                }
            }
            AddPcMaps(here, rows);
            AddPspMaps(data, rows);
            AddPickedFolders(rows);         // the folders picked with Open folder... before (added 2026-12-20)
            if (used.Count == 0) info.Text = "Maps.json wasn't found beside the viewer, so places and missions aren't named. Start the server once to write it.";
            Fill();
            var first = rows.FirstOrDefault(r => r.File == ShotMap) ?? rows.FirstOrDefault(r => r.Places.Count > 0) ?? rows.FirstOrDefault();
            if (first != null) maps.SelectedItem = first;
            tick.Start();
            if (Shot != null)
            {
                if (Shot.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) && nbl != null)       // --shot <out.txt> <map>: each part's triangles and where they lie, for checking
                {
                    string ext = nbl.Files.Any(f => f.Name.EndsWith(".xnj")) ? ".xnj" : ".ynj";
                    var lines = new List<string>();
                    for (int i = 0; i < parts.Items.Count; i++)
                    {
                        Model m;
                        try { var fj = nbl.Files.First(f => f.Name == parts.Items[i] + ext); m = Model.LoadShape(nbl, fj, Model.TexList(nbl, fj.Name), textures); }
                        catch (Exception e) { lines.Add(parts.Items[i] + " unreadable: " + e.Message); continue; }
                        if (m.Tris.Count == 0) { lines.Add(parts.Items[i] + " 0 triangles"); continue; }
                        var v = m.Tris.SelectMany(t => new[] { t.A, t.B, t.C }).ToList();
                        lines.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} {1} triangles x {2:0} {3:0} y {4:0} {5:0} z {6:0} {7:0} sphere {8:0} {9:0} {10:0} r {11:0}", parts.Items[i], m.Tris.Count,
                            v.Min(p => p.X), v.Max(p => p.X), v.Min(p => p.Y), v.Max(p => p.Y), v.Min(p => p.Z), v.Max(p => p.Z), m.Cx, m.Cy, m.Cz, m.Radius));
                    }
                    File.WriteAllLines(Shot, lines);
                    Close();
                    return;
                }
                if (ShotTop) top.Checked = true;
                if (ShotAt.HasValue) GoTo(("shot", "", ShotAt.Value.X, ShotAt.Value.Y, ShotAt.Value.Z, ShotAt.Value.Facing));
                Step();
                Application.DoEvents();
                using (var bmp = new Bitmap(Width, Height))
                {
                    DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                    bmp.Save(Shot, ImageFormat.Png);
                }
                Close();
            }
        }
        /// <summary>
        /// PC version map files the creator put in the dev folder (e.g. dev/Moatoob Patch: the PC's Moatoob city, which the 360 beta's disc
        /// doesn't have). The PC names its files by a hash, so any file in a folder under dev that is an NBL archive holding a scene
        /// (nbl_scene_filelist.rel) is listed, labelled by the place its shapes' names point to.
        /// </summary>
        static void AddPcMaps(string devDir, List<MapRow> rows)
        {
            foreach (var dir in Directory.GetDirectories(devDir))
            {
                IEnumerable<string> files;
                try { files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(p => p); } catch (Exception) { continue; }
                foreach (var path in files)
                {
                    try
                    {
                        var fi = new FileInfo(path);
                        if (fi.Length < 0x800 || fi.Length > 400 << 20) continue;
                        var head = new byte[4];
                        using (var fs = fi.OpenRead()) fs.Read(head, 0, 4);
                        string magic = System.Text.Encoding.ASCII.GetString(head);
                        if (magic != "NMLL" && magic != "NMLB") continue;
                        var nbl = Nbl.Read(File.ReadAllBytes(path));
                        if (!nbl.Files.Any(f => f.Name == "nbl_scene_filelist.rel")) continue;
                        var shapes = nbl.Files.Where(f => Model.IsShape(f.Name)).Select(f => f.Name.Substring(0, f.Name.Length - 4)).ToList();
                        if (shapes.Count == 0) continue;
                        rows.Add(new MapRow { Path = path, File = Path.GetFileName(path), Folder = Path.GetFileName(dir), Pc = true, Label = PcLabel(shapes) });
                    }
                    catch (Exception) { }
                }
            }
        }
        /// <summary>
        /// The PSP's maps the DLC Importer brought into DATA/DLC-PSP (models and textures in the 360's form): the files its catalog.json lists with a
        /// scene list (nbl_scene_filelist.rel) and shapes. Labelled by the area its backdrop's name gives (sf_..._dvn_: Raffon plains...).
        /// </summary>
        static void AddPspMaps(string data, List<MapRow> rows)
        {
            var inGame = PspMaps.InstalledMaps(data);
            foreach (var e in PspMaps.List(data))
                rows.Add(new MapRow { Path = e.Path, File = inGame.TryGetValue(e.Rel, out var v) ? v.Name : e.File, Folder = "DLC-PSP", Psp = true, Label = e.Label });
        }
        /// <summary>What a PC map holds, from its shapes' names (the PC version's own words for its rooms).</summary>
        static string PcLabel(List<string> shapes)
        {
            bool Has(string s) => shapes.Any(n => n.Contains(s));
            if (Has("_tenora")) return "Tenora shop";
            if (Has("_zs_wear") || Has("_zs_parts") || Has("_zs_mix")) return "clothes, parts and synthesis shops";
            if (Has("_mm_bar")) return "bar";
            if (Has("_mtmt_heya")) return "room";
            if (Has("_m_tatemono") || Has("_m_iwa")) return "Moatoob city: rock canyon and buildings";
            if (Has("_lgx_")) return "cave field: rock tunnels and exits";
            int tiles = shapes.Count(n => System.Text.RegularExpressions.Regex.IsMatch(n, @"^\d{4}$"));      // a field built from numbered blocks (0101, 0202...)
            if (Has("counter") || Has("shop_contena")) return "area with a shop counter (" + tiles + " blocks)";
            if (tiles > 0) return "field of " + tiles + " blocks";
            var main = shapes.FirstOrDefault(n => n.StartsWith("sn_") || n.StartsWith("sv_") || n.StartsWith("sl_") || n.StartsWith("sr_")) ?? shapes[0];
            return main;
        }
        /// <summary>The game's DATA folder: under the given folder, or the game folder around this dev folder (content/.../DATA).</summary>
        static string FindData(string given, string here)
        {
            var roots = new List<string>();
            if (!string.IsNullOrEmpty(given)) roots.Add(given);
            var dir = new DirectoryInfo(here);
            if (dir.Parent != null) roots.Add(dir.Parent.FullName);
            foreach (var r in roots)
            {
                if (!Directory.Exists(r)) continue;
                if (Directory.Exists(Path.Combine(r, "Scene"))) return r;
                try
                {
                    var hit = Directory.EnumerateFiles(r, "xf_sn_cg0001_00.nbl", SearchOption.AllDirectories).FirstOrDefault();
                    if (hit != null) return Path.GetDirectoryName(Path.GetDirectoryName(hit));
                }
                catch (Exception) { }
            }
            return null;
        }
        void Fill()
        {
            string q = search.Text.Trim().ToLowerInvariant();
            var keep = shown;
            maps.BeginUpdate();
            maps.Items.Clear();
            foreach (var r in rows)
            {
                string hay = (r.File + " " + r.Folder + " " + r.Label + " " + (r.Psp ? "psp portable " : "") + AreaName(r.Code) + " " + string.Join(" ", r.Places.Select(p => p.Name + " " + p.Kind)) + " " + string.Join(" ", r.Missions)
                    + " " + (notesByMap.TryGetValue(r.File, out var n) ? n : "")).ToLowerInvariant();
                if (q.Length > 0 && !q.Split(' ').All(w => hay.Contains(w))) continue;
                maps.Items.Add(r);
            }
            maps.EndUpdate();
            if (keep != null && maps.Items.Contains(keep)) maps.SelectedItem = keep;
        }
        void Open(MapRow r)
        {
            if (r == null || r == shown) return;
            shown = r;
            shapeCache.Clear();
            model = null;
            string problem = "";
            try
            {
                archive = File.ReadAllBytes(r.Path);
                nbl = Nbl.Read(archive);
                textures = Model.LoadTextures(archive, nbl.Key);
            }
            catch (Exception ex) { nbl = null; problem = "\r\nCan't read this map: " + ex.Message; }
            parts.BeginUpdate();
            parts.Items.Clear();
            if (nbl != null)
                foreach (var f in nbl.Files.Where(f => Model.IsShape(f.Name)))
                {
                    string n = f.Name;
                    // shadows, effects and separate props (placed by the zone's object list, not where the file puts them) start hidden
                    bool on = r.Decor ? !n.Contains("kage") : !(n.Contains("kage") || n.StartsWith("eff_") || n.StartsWith("ob_") || n.StartsWith("np_") || n.StartsWith("xx_rad"));     // xx_rad_radar: the minimap's own flat shape
                    if (r.Psp && (Sky(n) || n.EndsWith("_cl.ynj"))) on = false;      // ..._cl: helper shapes set apart from the map        // the PSP's backdrops (sky domes and far rings, ..._dvn_...) are huge and close the view in: hidden at first
                    parts.Items.Add(n.Substring(0, n.Length - 4), on);
                }
            parts.EndUpdate();
            Rebuild();
            places.Items.Clear();
            places.Items.Add("(where the map's middle is)");
            foreach (var p in r.Places) places.Items.Add(p.Name + " (" + p.Kind + ") - where players appear");
            places.SelectedIndex = 0;
            if (r.Places.Count > 0) GoTo(r.Places[0]); else Centre();
            loadingNotes = true;
            notes.Text = notesByMap.TryGetValue(r.File, out var nt) ? nt : "";
            loadingNotes = false;
            info.Text = (r.Psp ? r.File : r.File + ".nbl") + "   (" + r.Folder + ", " + AreaName(r.Code) + ")\r\n"
                + (r.Psp ? "A Phantasy Star Portable map, brought in by the DLC Importer (models, textures and animations in the 360's form). The game doesn't load it yet\r\n"
                    : r.Pc ? "A PC version map from the dev folder's " + r.Folder + " folder (the 360 beta's disc doesn't have it). Its file name is the PC's scrambled one\r\n"
                    : r.Decor ? "Decorations the game can put up in a city for an event. The pieces stand in a row here (in a city, the event places them)\r\n"
                    : r.Places.Count > 0 ? "Places: " + string.Join("; ", r.Places.Select(p => p.Name + " (" + p.Kind + ")")) + "\r\n" : "Not used by any place yet\r\n")
                + (r.Missions.Count > 0 ? "Missions: " + string.Join("; ", r.Missions) + "\r\n" : "")
                + (model != null ? model.Tris.Count + " triangles in the ticked parts, " + (textures?.Count ?? 0) + " textures\r\n" : "")
                + "Parts: " + parts.Items.Count + " (the names this map's file gives them; untick one to see what it is)" + problem;
            dirty = true;
        }
        void Rebuild()
        {
            if (nbl == null) { model = null; return; }
            var all = new Model();
            var chosen = new List<string>();
            string ext = nbl.Files.Any(f => f.Name.EndsWith(".xnj")) ? ".xnj" : ".ynj";
            for (int i = 0; i < parts.Items.Count; i++) if (parts.GetItemChecked(i)) chosen.Add(parts.Items[i] + ext);
            var core = new List<Tri>();
            float row = 0;          // a decoration set's pieces each sit at the middle of their own file, so they go side by side along x
            foreach (var name in chosen)
            {
                if (!shapeCache.TryGetValue(name, out var m))
                {
                    var fj = nbl.Files.First(f => f.Name == name);
                    var ft = Model.TexList(nbl, name);
                    try { m = Model.LoadShape(nbl, fj, ft, textures); } catch (Exception) { m = new Model(); }
                    shapeCache[name] = m;
                }
                if (shown != null && shown.Decor && m.Tris.Count > 0)
                {
                    float lo = m.Tris.Min(t => Math.Min(t.A.X, Math.Min(t.B.X, t.C.X))), hi = m.Tris.Max(t => Math.Max(t.A.X, Math.Max(t.B.X, t.C.X)));
                    float dx = row - lo;
                    Vtx Move(Vtx v) { v.X += dx; return v; }
                    foreach (var t in m.Tris) all.Tris.Add(new Tri { A = Move(t.A), B = Move(t.B), C = Move(t.C), Tex = t.Tex });
                    row += (hi - lo) + Math.Max(2f, (hi - lo) * 0.25f);
                }
                else all.Tris.AddRange(m.Tris);
                if (!Sky(name)) core.AddRange(m.Tris);
            }
            all.Textures = textures ?? new List<Texture>();
            var box = core.Count > 0 ? core : all.Tris;      // the middle and size of the map itself, not of the sky dome around it
            if (box.Count > 0)
            {
                float x0 = box.Min(t => Math.Min(t.A.X, Math.Min(t.B.X, t.C.X))), x1 = box.Max(t => Math.Max(t.A.X, Math.Max(t.B.X, t.C.X)));
                float y0 = box.Min(t => Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y))), y1 = box.Max(t => Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y)));
                float z0 = box.Min(t => Math.Min(t.A.Z, Math.Min(t.B.Z, t.C.Z))), z1 = box.Max(t => Math.Max(t.A.Z, Math.Max(t.B.Z, t.C.Z)));
                if (shown != null && shown.Psp && box.Count > 50)
                {
                    // where most of the map is (a stray far point in a PSP block would put the view miles away): the 2nd to 98th in a hundred
                    float Q(Func<Tri, float> f, double at) { var v = box.Select(f).OrderBy(x => x).ToList(); return v[(int)(at * (v.Count - 1))]; }
                    x0 = Q(t => t.A.X, 0.02); x1 = Q(t => t.A.X, 0.98); y0 = Q(t => t.A.Y, 0.02); y1 = Q(t => t.A.Y, 0.98); z0 = Q(t => t.A.Z, 0.02); z1 = Q(t => t.A.Z, 0.98);
                }
                all.Cx = (x0 + x1) / 2; all.Cy = (y0 + y1) / 2; all.Cz = (z0 + z1) / 2;
                all.Radius = (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)) / 2;
            }
            model = all;
            flat = null;
        }
        void GoTo((string Name, string Kind, float X, float Y, float Z, float Facing) p)
        {
            cx = p.X; cy = p.Y + 16; cz = p.Z;          // eye height of a player standing there
            yaw = 180 - p.Facing;                       // a place faces +z at 0; the view looks along -z at 0
            pitch = -5;
            dirty = true;
        }
        /// <summary>The sky dome and far scenery around a map (the PC's Sphere01, sky and sv_ far-view shapes): left out of where the map's middle is.</summary>
        static bool Sky(string name)
        {
            string n = name.ToLowerInvariant();
            return n.Contains("sphere") || n.Contains("sky") || n.Contains("_dvn_") || n.StartsWith("xx_rad");      // _dvn_: the sky domes and backdrops (sa_, sl_, sv_, sr_ ..._dvn_...), on the 360 too
        }
        void Centre()
        {
            if (model == null || model.Tris.Count == 0) return;
            cx = model.Cx; cy = model.Cy + 16; cz = model.Cz + model.Radius * 0.6f;
            yaw = 0; pitch = -10;
            if (shown != null && (shown.Pc || shown.Psp))              // the PC maps are big (Moatoob is thousands of units across): look down at it from above its edge, and move faster
            {
                cy = model.Cy + model.Radius * 0.35f; cz = model.Cz + model.Radius * 0.9f; pitch = -22;
                speed = Math.Max(speed, Math.Min(200f, model.Radius / 120f));
                if (shown.Psp) { cy = model.Cy + model.Radius * 0.8f; cz = model.Cz + model.Radius * 0.55f; pitch = -50; }      // the PSP's fields: from high up and steeper, so long thin ones are in view too
            }
            dirty = true;
        }
        float Facing() { float f = (180 - yaw) % 360; return f < 0 ? f + 360 : f; }
        void Step()
        {
            if (!top.Checked && held.Count > 0)
            {
                float v = speed * (held.Contains(Keys.ShiftKey) || ModifierKeys.HasFlag(Keys.Shift) ? 4 : 1);
                double r = yaw * Math.PI / 180;
                float fx = -(float)Math.Sin(r), fz = -(float)Math.Cos(r), sx = (float)Math.Cos(r), sz = -(float)Math.Sin(r);
                if (held.Contains(Keys.W) || held.Contains(Keys.Up)) { cx += fx * v; cz += fz * v; }
                if (held.Contains(Keys.S) || held.Contains(Keys.Down)) { cx -= fx * v; cz -= fz * v; }
                if (held.Contains(Keys.D) || held.Contains(Keys.Right)) { cx += sx * v; cz += sz * v; }
                if (held.Contains(Keys.A) || held.Contains(Keys.Left)) { cx -= sx * v; cz -= sz * v; }
                if (held.Contains(Keys.E)) cy += v;
                if (held.Contains(Keys.Q)) cy -= v;
                dirty = true;
            }
			bool moving = held.Count > 0 || dragging;
			if (!dirty && !(sharpen && !moving)) return;
			if (!dirty) sharpen = false;
			else sharpen = resMode == 1 && moving;   // Auto only: re-sharpen when movement stops
			dirty = false;
			int viewW = Math.Max(1, view.ClientSize.Width);
			int viewH = Math.Max(1, view.ClientSize.Height);
			int W, H;
			// Internal res as N/8 of the window (1x=1/8 ... 8x=full). Auto keeps the original half-while-moving path.
			switch (resMode)
			{
				case 1: // Auto: original behaviour
					{
						int div = moving ? 2 : 1;
						W = Math.Max(1, viewW / div);
						H = Math.Max(1, viewH / div);
						break;
					}
				case 2: W = Math.Max(1, viewW * 2 / 8); H = Math.Max(1, viewH * 2 / 8); break; // 2x
				case 3: W = Math.Max(1, viewW * 3 / 8); H = Math.Max(1, viewH * 3 / 8); break; // 3x
				case 4: W = Math.Max(1, viewW * 4 / 8); H = Math.Max(1, viewH * 4 / 8); break; // 4x
				case 5: W = viewW; H = viewH; break;                                           // 8x full
				default: W = Math.Max(1, viewW / 8); H = Math.Max(1, viewH / 8); break;        // 1x default
			}
			Bitmap bmp;
			if (top.Checked && model != null && model.Tris.Count > 0)
			{
				// from above, without what is over the camera's floor (roofs and ceilings), centred on the camera
				if (flat == null || flatAt != cy) { flat = new Model { Textures = model.Textures, Radius = model.Radius, Cy = cy }; flat.Tris.AddRange(model.Tris.Where(t => Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y)) < cy + 25)); flatAt = cy; }
				flat.Cx = cx; flat.Cz = cz;
				bmp = Render.Picture(flat, W, H, 0, (float)(Math.PI / 2), zoom);
			}
			else bmp = Render.Eye(model, W, H, cx, cy, cz, yaw, pitch);
			if (W < viewW || H < viewH)
			{
				var big = new Bitmap(viewW, viewH);
				using (var g = Graphics.FromImage(big))
				{
					g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
					g.DrawImage(bmp, 0, 0, viewW, viewH);
				}
				bmp.Dispose();
				bmp = big;
            }
            var old = view.Image;
            view.Image = bmp;
            old?.Dispose();
            where.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, " x {0:0.0}   y {1:0.0}   z {2:0.0}   facing {3:0}   speed {4:0.#} ", cx, cy, cz, Facing(), speed)
                + (top.Checked ? "  (top view: drag to move, wheel to zoom)" : "");
        }
		/// <summary>Dark UI: panels, lists, text boxes, combos, buttons, checkboxes, labels.</summary>
		static void ApplyDarkTheme(Control root)
		{
			Color bg = Color.FromArgb(32, 32, 40);
			Color surface = Color.FromArgb(40, 40, 48);
			Color input = Color.FromArgb(28, 28, 34);
			Color text = Color.FromArgb(220, 220, 230);
			Color muted = Color.FromArgb(160, 160, 175);
			Color accent = Color.FromArgb(55, 55, 68);

			void Paint(Control c)
			{
				if (c is Form || c is Panel || c is FlowLayoutPanel || c is TableLayoutPanel || c is Splitter)
				{
					c.BackColor = bg;
					c.ForeColor = text;
				}
				else if (c is ListBox || c is CheckedListBox)
				{
					c.BackColor = input;
					c.ForeColor = text;
				}
				else if (c is TextBox tb)
				{
					tb.BackColor = input;
					tb.ForeColor = text;
					tb.BorderStyle = BorderStyle.FixedSingle;
				}
				else if (c is ComboBox cb)
				{
					cb.BackColor = input;
					cb.ForeColor = text;
					cb.FlatStyle = FlatStyle.Flat;
				}
				else if (c is Button btn)
				{
					btn.BackColor = accent;
					btn.ForeColor = text;
					btn.FlatStyle = FlatStyle.Flat;
					btn.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 85);
					btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(70, 70, 90);
				}
				else if (c is CheckBox chk)
				{
					chk.BackColor = bg;
					chk.ForeColor = text;
					chk.FlatStyle = FlatStyle.Flat;
				}
				else if (c is Label lbl)
				{
					lbl.BackColor = Color.Transparent;
					lbl.ForeColor = muted;
				}
				else if (c is TrackBar tr)
				{
					tr.BackColor = bg;
				}
				else if (c is PictureBox pb)
				{
					pb.BackColor = Color.FromArgb(24, 24, 30);
				}
				foreach (Control child in c.Controls) Paint(child);
			}
			Paint(root);
		}
        void SaveNotes()
        {
            try
            {
                var js = new JavaScriptSerializer();
                var lines = notesByMap.Where(k => k.Value.Trim().Length > 0).OrderBy(k => k.Key).Select(k => "  " + js.Serialize(k.Key) + ": " + js.Serialize(k.Value));
                File.WriteAllText(notesFile, "{\n" + string.Join(",\n", lines) + "\n}\n");
            }
            catch (Exception) { }
        }
    }
}
