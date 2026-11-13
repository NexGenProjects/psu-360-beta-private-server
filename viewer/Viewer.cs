using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NpcViewer
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 9 && args[0] == "--room")      // --room <.nbl> <out.png> <names,...> <x> <y> <z> <yaw deg> <pitch deg>: standing in a scene, looking (dev checks)
            {
                var m = Model.Load(File.ReadAllBytes(args[1]), args[3].Split(','));
                float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
                Render.Eye(m, 800, 450, F(4), F(5), F(6), F(7), F(8)).Save(args[2], ImageFormat.Png);
                return;
            }
            if (args.Length >= 3 && args[0] == "--file")      // --file <any .nbl> <out.png> [yaw] [pitch] [zoom] [names,...] [ceiling]: a picture of the archive's first 3D shape (dev checks)
            {
                var m = Model.Load(File.ReadAllBytes(args[1]), args.Length > 6 ? args[6].Split(',') : new string[0]);
                float F(int i, float d) => args.Length > i ? float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture) : d;
                if (args.Length > 7) { float top = F(7, 1e9f); m.Tris.RemoveAll(t => Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y)) > top); }     // [ceiling]: leave out what is above, to see in
                Render.Picture(m, 700, 700, F(3, 0), F(4, 0.08f), F(5, 1)).Save(args[2], ImageFormat.Png);
                Console.WriteLine(m.Tris.Count + " triangles, " + m.Textures.Count + " textures, centre " + m.Cx + " " + m.Cy + " " + m.Cz + " radius " + m.Radius);
                return;
            }
            if (args.Length >= 3 && args[0] == "--png")       // NPC Model Viewer.exe --png <model> <out.png> [game folder]: a picture without the window
            {
                string file = ViewerForm.FindNpcArchive(args.Length > 3 ? args[3] : null, AppDomain.CurrentDomain.BaseDirectory);
                var afs = File.ReadAllBytes(file);
                var e = Afs.Read(afs).First(x => x.Name.StartsWith("ob_" + int.Parse(args[1]).ToString("000") + "_"));
                var bytes = new byte[e.Size];
                Array.Copy(afs, e.Off, bytes, 0, e.Size);
                if (args.Length > 5) Model.Mode16 = int.Parse(args[5]);
                var m = Model.Load(bytes);
                Render.Picture(m, 400, 400, args.Length > 4 ? float.Parse(args[4]) : 0, 0.08f, 1).Save(args[2], ImageFormat.Png);
                Console.WriteLine(m.Tris.Count + " triangles, " + m.Textures.Count + " textures");
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length >= 2 && args[0] == "--shot")      // --shot <out.png> [model] [game folder]: the whole window, drawn off screen, for checking
            {
                var f = new ViewerForm(args.Length > 3 ? args[3] : null) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false };
                f.Shot = args[1];
                f.ShotModel = args.Length > 2 ? int.Parse(args[2]) : -1;
                Application.Run(f);
                return;
            }
            Application.Run(new ViewerForm(args.Length > 0 && !args[0].StartsWith("--") ? args[0] : null));
        }
    }

    /// <summary>One NPC in the list: the model number a shop counter takes, and what dev/NPCs.json says about it.</summary>
    sealed class NpcRow
    {
        public int Model, Entry;
        public string File = "", Folder = "", Type = "", Cap = "", Hair = "", Outfit = "";
        public bool ShopMoves;
        public List<int> LookAlikes = new List<int>();
        public List<string> UsedBy = new List<string>();

        public override string ToString()
        {
            return Model.ToString().PadLeft(3) + "  " + (Type.StartsWith(Folder) ? Type : (Folder + " " + Type).Trim()) + (ShopMoves ? "  [clerk]" : "") + (UsedBy.Count > 0 ? "  (in use)" : "");
        }
    }

    /// <summary>
    /// The NPC model viewer (creator 2026-11-11): a list of every NPC model in the player's own game, what it looks like, and the number to put
    /// in a shop counter's "model" in MongoDB's "Shop Counters". It lives in the game folder's dev folder, beside NPCs.json, and reads the models
    /// from the game's own Object/xf_obj_npc.afs. Drag the picture to turn the NPC, scroll to zoom, double-click to face it again.
    /// </summary>
    sealed class ViewerForm : Form
    {
        readonly ListBox list = new ListBox { Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f), IntegralHeight = false };
        readonly TextBox search = new TextBox { Dock = DockStyle.Top };
        readonly CheckBox clerksOnly = new CheckBox { Text = "Only clerk models (shop animations)", Dock = DockStyle.Top, Height = 24 };
        readonly PictureBox view = new PictureBox { Dock = DockStyle.Fill, BackColor = Color.FromArgb(60, 60, 70) };
        readonly TextBox info = new TextBox { Dock = DockStyle.Bottom, Height = 150, Multiline = true, ReadOnly = true, Font = new Font("Segoe UI", 9.5f), ScrollBars = ScrollBars.Vertical };
        readonly Button copy = new Button { Text = "Copy model number", Dock = DockStyle.Bottom, Height = 32 };
        readonly List<NpcRow> rows = new List<NpcRow>();
        byte[] afs;
        List<(int Off, int Size, string Name)> entries;
        Model model;
        NpcRow shown;
        float yaw, pitch = 0.08f, zoom = 1f;
        Point drag;
        bool dragging;
        public string Shot;
        public int ShotModel = -1;

        public ViewerForm(string dataArg)
        {
            Text = "NPC Model Viewer";
            Width = 980; Height = 700;
            StartPosition = FormStartPosition.CenterScreen;
            var left = new Panel { Dock = DockStyle.Left, Width = 360 };
            left.Controls.Add(list);
            left.Controls.Add(clerksOnly);
            left.Controls.Add(search);
            left.Controls.Add(new Label { Text = "Search (number, female, CAST, blue...):", Dock = DockStyle.Top, Height = 20 });
            var right = new Panel { Dock = DockStyle.Fill };
            right.Controls.Add(view);
            right.Controls.Add(copy);
            right.Controls.Add(info);
            Controls.Add(right);
            Controls.Add(new Splitter { Dock = DockStyle.Left });
            Controls.Add(left);

            search.TextChanged += (s, e) => Fill();
            clerksOnly.CheckedChanged += (s, e) => Fill();
            list.SelectedIndexChanged += (s, e) => ShowNpc(list.SelectedItem as NpcRow);
            copy.Click += (s, e) => { if (shown != null) { Clipboard.SetText(shown.Model.ToString()); copy.Text = "Copied " + shown.Model + " - paste it as the counter's model"; } };
            view.Resize += (s, e) => Draw();
            view.MouseDown += (s, e) => { dragging = true; drag = e.Location; };
            view.MouseUp += (s, e) => dragging = false;
            view.MouseMove += (s, e) =>
            {
                if (!dragging) return;
                yaw += (e.X - drag.X) * 0.01f;
                pitch = Math.Max(-1.4f, Math.Min(1.4f, pitch + (e.Y - drag.Y) * 0.01f));
                drag = e.Location;
                Draw();
            };
            view.MouseWheel += (s, e) => { zoom = Math.Max(0.3f, Math.Min(6f, zoom * (e.Delta > 0 ? 1.15f : 1 / 1.15f))); Draw(); };
            view.DoubleClick += (s, e) => { yaw = 0; pitch = 0.08f; zoom = 1; Draw(); };
            Shown += (s, e) => Start(dataArg);
        }

        void Start(string dataArg)
        {
            string here = AppDomain.CurrentDomain.BaseDirectory;
            string file = FindNpcArchive(dataArg, here);
            if (file == null)
            {
                MessageBox.Show(this, "The game's NPC models (Object\\xf_obj_npc.afs) weren't found. This viewer belongs in the dev folder of the game folder.", Text);
                using (var pick = new FolderBrowserDialog { Description = "Pick the game folder (Xenia PSU Private EMU)" })
                    if (pick.ShowDialog(this) == DialogResult.OK) file = FindNpcArchive(pick.SelectedPath, pick.SelectedPath);
                if (file == null) { Close(); return; }
            }
            afs = File.ReadAllBytes(file);
            entries = Afs.Read(afs);
            var known = ReadNpcsJson(Path.Combine(here, "NPCs.json"));
            for (int i = 0; i < entries.Count; i++)
            {
                var m = System.Text.RegularExpressions.Regex.Match(entries[i].Name, @"^ob_(\d+)_+[a-z]+_\d+\.nbl$");
                if (!m.Success || entries[i].Name.Contains("dummy")) continue;
                int n = int.Parse(m.Groups[1].Value);
                var row = known.TryGetValue(n, out var k) ? k : new NpcRow { Model = n };
                row.Entry = i;
                row.File = entries[i].Name;
                rows.Add(row);
            }
            if (known.Count == 0) info.Text = "NPCs.json wasn't found beside the viewer, so only the model numbers are listed. Start the server once to write it.";
            Fill();
            var first = rows.FirstOrDefault(r => r.Model == ShotModel);
            if (first != null) list.SelectedItem = first;
            else if (list.Items.Count > 0) list.SelectedIndex = 0;
            if (Shot != null)
            {
                Application.DoEvents();
                using (var bmp = new Bitmap(Width, Height))
                {
                    DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                    bmp.Save(Shot, ImageFormat.Png);
                }
                Close();
            }
        }

        /// <summary>The game's Object/xf_obj_npc.afs: under the given folder, or the game folder around this dev folder (content/.../DATA/Object).</summary>
        public static string FindNpcArchive(string given, string here)
        {
            var roots = new List<string>();
            if (!string.IsNullOrEmpty(given)) roots.Add(given);
            var dir = new DirectoryInfo(here);
            if (dir.Parent != null) roots.Add(dir.Parent.FullName);
            roots.Add(here);
            foreach (var r in roots)
            {
                if (!Directory.Exists(r)) continue;
                string direct = Path.Combine(r, "Object", "xf_obj_npc.afs");
                if (File.Exists(direct)) return direct;
                foreach (var sub in new[] { "content", "DATA", "" })
                {
                    string start = Path.Combine(r, sub);
                    if (!Directory.Exists(start)) continue;
                    try
                    {
                        var hit = Directory.EnumerateFiles(start, "xf_obj_npc.afs", SearchOption.AllDirectories).FirstOrDefault();
                        if (hit != null) return hit;
                    }
                    catch (Exception) { }
                }
            }
            return null;
        }

        static Dictionary<int, NpcRow> ReadNpcsJson(string path)
        {
            var map = new Dictionary<int, NpcRow>();
            if (!File.Exists(path)) return map;
            try
            {
                var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                foreach (var o in js.Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(path)))
                {
                    string S(string k) => o.TryGetValue(k, out var v) && v != null ? v.ToString() : "";
                    var row = new NpcRow { Model = Convert.ToInt32(o["model"]), Folder = S("folder"), Type = S("type"), Cap = S("cap"), Hair = S("hair"), Outfit = S("outfit"),
                        ShopMoves = o.TryGetValue("shopMoves", out var sm) && sm is bool bb && bb };
                    if (o.TryGetValue("lookAlikes", out var la) && la is System.Collections.ArrayList al) row.LookAlikes = al.Cast<object>().Select(Convert.ToInt32).ToList();
                    if (o.TryGetValue("usedBy", out var ub) && ub is System.Collections.ArrayList ul) row.UsedBy = ul.Cast<object>().Select(x => x.ToString()).ToList();
                    map[row.Model] = row;
                }
            }
            catch (Exception) { }
            return map;
        }

        void Fill()
        {
            string q = search.Text.Trim().ToLowerInvariant();
            var keep = shown;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var r in rows)
            {
                if (clerksOnly.Checked && !r.ShopMoves) continue;
                string hay = (r.Model + " " + r.File + " " + r.Folder + " " + r.Type + " cap " + r.Cap + " hair " + r.Hair + " outfit " + r.Outfit + (r.ShopMoves ? " clerk" : "") + " " + string.Join(" ", r.UsedBy)).ToLowerInvariant();
                if (q.Length > 0 && !q.Split(' ').All(w => hay.Contains(w))) continue;
                list.Items.Add(r);
            }
            list.EndUpdate();
            if (keep != null && list.Items.Contains(keep)) list.SelectedItem = keep;
        }

        void ShowNpc(NpcRow r)
        {
            if (r == null) return;
            shown = r;
            copy.Text = "Copy model number (" + r.Model + ")";
            string problem = "";
            try
            {
                var e = entries[r.Entry];
                var bytes = new byte[e.Size];
                Array.Copy(afs, e.Off, bytes, 0, e.Size);
                model = Model.Load(bytes);
            }
            catch (Exception ex) { model = null; problem = "\r\nCan't draw this one: " + ex.Message; }
            yaw = 0; pitch = 0.08f; zoom = 1;
            info.Text = "Model " + r.Model + "   (" + r.File + ")\r\n"
                + (r.Folder.Length > 0 ? r.Folder + " " + r.Type + "\r\n" : "")
                + (r.Cap.Length > 0 ? "Cap: " + r.Cap + "    Hair: " + r.Hair + "    Outfit: " + r.Outfit + "\r\n" : "")
                + "Shop clerk animations: " + (r.ShopMoves ? "yes" : "no") + "\r\n"
                + (r.LookAlikes.Count > 0 ? "Looks the same as: " + string.Join(", ", r.LookAlikes) + "\r\n" : "")
                + (r.UsedBy.Count > 0 ? "Used by: " + string.Join("; ", r.UsedBy) + "\r\n" : "Not used by any clerk yet\r\n")
                + "To put it on a shop counter: set \"model\" to " + r.Model + " in MongoDB's \"Shop Counters\"." + problem;
            Draw();
        }

        void Draw()
        {
            int W = Math.Max(1, view.ClientSize.Width), H = Math.Max(1, view.ClientSize.Height);
            var bmp = Render.Picture(model, W, H, yaw, pitch, zoom);
            var old = view.Image;
            view.Image = bmp;
            old?.Dispose();
        }
    }
}
