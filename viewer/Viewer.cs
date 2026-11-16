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
        public static bool Quiet;      // dev checks: errors only go to the log

        [STAThread]
        static void Main(string[] args)
        {
            // a problem in one window (a file the viewer can't read) shows a message instead of closing the whole program (creator 2026-11-15: the animations window crashed it)
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (o, e) =>
            {
                try { File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "viewer-errors.log"), DateTime.Now + " " + e.Exception + Environment.NewLine); } catch (Exception) { }
                if (!Quiet) MessageBox.Show("Something in the viewer went wrong, so that step was skipped: " + e.Exception.Message, "NPC Model Viewer");
            };
            if (args.Length >= 9 && args[0] == "--room")      // --room <.nbl> <out.png> <names,...> <x> <y> <z> <yaw deg> <pitch deg>: standing in a scene, looking (dev checks)
            {
                var m = Model.Load(File.ReadAllBytes(args[1]), args[3].Split(','));
                float F(int i) => float.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
                Render.Eye(m, 800, 450, F(4), F(5), F(6), F(7), F(8)).Save(args[2], ImageFormat.Png);
                return;
            }
            if (args.Length >= 2 && args[0] == "--anim-button")      // --anim-button <out.txt>: the model viewer, its Animations button, then the PSP list (dev check of the creator's path)
            {
                Quiet = true;
                var vf = new ViewerForm(Environment.GetEnvironmentVariable("PSU_GAME_DIR")) { ButtonCheck = args[1], StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false };
                Application.Run(vf);
                return;
            }
            if (args.Length >= 2 && args[0] == "--anim-walk")      // --anim-walk <out.txt>: the animation window walked through every file (dev check)
            {
                string afsFile = ViewerForm.FindNpcArchive(Environment.GetEnvironmentVariable("PSU_GAME_DIR"), AppDomain.CurrentDomain.BaseDirectory);
                var af = new AnimForm(Path.GetDirectoryName(Path.GetDirectoryName(afsFile))) { WalkLog = args[1], StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false };
                Application.Run(af);
                return;
            }
            if (args.Length >= 1 && args[0] == "--anim")      // --anim [archive name] [animation] [out.png]: the animation window (with out.png: a picture of it, for checking)
            {
                string afsFile = ViewerForm.FindNpcArchive(Environment.GetEnvironmentVariable("PSU_GAME_DIR"), AppDomain.CurrentDomain.BaseDirectory);       // PSU_GAME_DIR: dev checks from the build folder
                if (afsFile == null) { MessageBox.Show("The game's DATA folder wasn't found. The viewer belongs in the dev folder of the game folder."); return; }
                var af = new AnimForm(Path.GetDirectoryName(Path.GetDirectoryName(afsFile)), args.Length > 1 ? args[1] : null, args.Length > 2 ? args[2] : null);
                if (args.Length > 3) { af.Shot = args[3]; af.StartPosition = FormStartPosition.Manual; af.Location = new Point(-4000, -4000); af.ShowInTaskbar = false; }
                Application.Run(af);
                return;
            }
            if (args.Length >= 1 && args[0] == "--texsurvey")      // --texsurvey: textures the models name but their archives lack, and whether other archives have them (dev checks)
            {
                string dataDir = Environment.GetEnvironmentVariable("PSU_GAME_DIR");
                var idx = AnimIndex.Build(new[] { dataDir }, Console.WriteLine);
                var has = new Dictionary<string, int>();
                foreach (var a in idx.Archives) if (a.Textures != null) foreach (var t in a.Textures) has[t] = has.TryGetValue(t, out int c) ? c + 1 : 1;
                var lists = new HashSet<string>(idx.Archives.Where(a => a.TexLists != null).SelectMany(a => a.TexLists));
                int needList = 0, listElsewhere = 0;
                int models = 0, withMissing = 0, namesMissing = 0, namesFound = 0, listOk = 0, listBad = 0, fixedAll = 0;
                var notFound = new Dictionary<string, int>();
                object gate = new object();
                System.Threading.Tasks.Parallel.ForEach(idx.Archives.Where(a => a.Shapes.Count > 0), a =>
                {
                    try
                    {
                        var bytes = File.ReadAllBytes(a.Path);
                        var nbl = Nbl.Read(bytes);
                        var tm = Model.LoadTextures(bytes, nbl.Key);
                        bool same = tm.Select(t => t.Name).SequenceEqual(a.Textures ?? new List<string>());
                        foreach (var fj in nbl.Files.Where(f => Model.IsShape(f.Name)))
                        {
                            Model m;
                            try { m = Model.LoadShape(nbl, fj, Model.TexList(nbl, fj.Name), tm); } catch (Exception) { continue; }
                            int miss = m.Missing.Count, found = m.Missing.Count(i => has.ContainsKey(m.Wanted[i] + ".xvr"));
                            lock (gate)
                            {
                                models++;
                                if (m.NeedsList) { needList++; if (lists.Contains(fj.Name.Substring(0, fj.Name.Length - 4) + ".ynt")) listElsewhere++; }
                                if (miss > 0) { withMissing++; if (found == miss) fixedAll++; }
                                namesMissing += miss; namesFound += found;
                                foreach (int i in m.Missing) if (!has.ContainsKey(m.Wanted[i] + ".xvr")) notFound[m.Wanted[i]] = notFound.TryGetValue(m.Wanted[i], out int c) ? c + 1 : 1;
                            }
                        }
                        lock (gate) { if (same) listOk++; else listBad++; }
                    }
                    catch (Exception) { }
                });
                Console.WriteLine("index texture lists read the same as the viewer's: " + listOk + ", differ: " + listBad);
                Console.WriteLine(models + " models; " + withMissing + " name textures their archive lacks; all of them found elsewhere for " + fixedAll + "; names " + namesFound + " of " + namesMissing + " found");
                Console.WriteLine(needList + " models have no texture list in their archive; another archive has it for " + listElsewhere);
                Console.WriteLine("not found anywhere (most used): " + string.Join(", ", notFound.OrderByDescending(x => x.Value).Take(15).Select(x => x.Key + " x" + x.Value)));
                return;
            }
            if (args.Length >= 3 && args[0] == "--pose")      // --pose <model .nbl> <out.png> [motion .nbl] [motion name] [frame, or "strip"] [yaw]: a posed model (dev checks)
            {
                string mfile = args[1], shape = null;
                int colon = mfile.IndexOf('|');
                if (colon > 0) { shape = mfile.Substring(colon + 1); mfile = mfile.Substring(0, colon); }
                var nbl = Nbl.Read(File.ReadAllBytes(mfile));
                var fj = nbl.Files.First(f => Model.IsShape(f.Name) && (shape == null || f.Name == shape));
                var bind = Model.LoadShape(nbl, fj, Model.TexList(nbl, fj.Name), Model.LoadTextures(File.ReadAllBytes(mfile), nbl.Key));
                var sk = Skeleton.Read(bind);
                Console.WriteLine(fj.Name + ": " + sk.N + " nodes, order " + sk.Order + ", residual " + sk.Residual.ToString("0.0000"));
                if (Environment.GetEnvironmentVariable("POSE_DEBUG") != null)
                    Console.WriteLine("  textures " + bind.Textures.Count + " [" + string.Join(",", bind.Textures.Select(t => t.Name)) + "], triangles " + bind.Tris.Count + ", textured " + bind.Tris.Count(t => t.Tex >= 0) + ", by texture " + string.Join(" ", bind.Tris.GroupBy(t => t.Tex).Select(g => g.Key + ":" + g.Count())));
                if (Environment.GetEnvironmentVariable("POSE_DEBUG") != null)
                    for (int l = 0; l < bind.Lists.Count; l++)
                        Console.WriteLine("  list " + l + ": " + bind.Lists[l].V.Length + " corners, weights " + (bind.Lists[l].W != null) + ", bones " + string.Join(",", bind.Lists[l].Mtx)
                            + ", meshset nodes " + string.Join(",", bind.Tris.Where(t => t.L == l).Select(t => t.Node + "/" + t.Mtx).Distinct())
                            + (bind.Lists[l].W != null ? ", weights seen " + string.Join(" ", Enumerable.Range(0, Math.Min(4, bind.Lists[l].V.Length)).Select(k => bind.Lists[l].W[k * 3].ToString("0.00") + "/" + bind.Lists[l].W[k * 3 + 1].ToString("0.00") + "/" + bind.Lists[l].W[k * 3 + 2].ToString("0.00"))) : ""));
                if (Environment.GetEnvironmentVariable("POSE_DEBUG") != null)
                    for (int i = 0; i < sk.N; i++) Console.WriteLine("  node " + i + " type " + sk.Type[i].ToString("x") + " mtx " + sk.Mtx[i] + " parent " + sk.Parent[i] + " t " + string.Join(",", sk.T[i].Select(x => x.ToString("0.00"))) + " r " + string.Join(",", sk.R[i].Select(x => (x * 180 / Math.PI).ToString("0"))) + " s " + string.Join(",", sk.S[i].Select(x => x.ToString("0.00"))));
                var mnbl = args.Length > 3 ? Nbl.Read(File.ReadAllBytes(args[3])) : nbl;
                var mos = Motion.ReadAll(mnbl);
                Console.WriteLine(mos.Count + " motions; track types " + string.Join(" ", mos.SelectMany(x => x.Types).Distinct().OrderBy(x => x).Select(x => x.ToString("x"))));
                var mo = args.Length > 4 ? mos.FirstOrDefault(x => x.Name == args[4] + ".ynm") ?? mos.FirstOrDefault(x => x.Name.Contains(args[4])) : null;
                float yawArg = args.Length > 6 ? float.Parse(args[6], System.Globalization.CultureInfo.InvariantCulture) : 0.6f;
                if (mo != null) Console.WriteLine(mo.Name + ": frames " + mo.Start + "-" + mo.End + " at " + mo.Rate + "/s, nodes up to " + mo.MaxNode);
                if (mo != null && Environment.GetEnvironmentVariable("POSE_DEBUG") != null)
                    for (int i = 0; i < sk.N; i++)
                    {
                        var t = (float[])sk.T[i].Clone(); var r = (float[])sk.R[i].Clone(); var sc = (float[])sk.S[i].Clone();
                        mo.Apply(i, 0, t, r, sc);
                        Console.WriteLine("  at 0: node " + i + " t " + string.Join(",", t.Select(x => x.ToString("0.00"))) + " r " + string.Join(",", r.Select(x => (x * 180 / Math.PI).ToString("0"))) + " s " + string.Join(",", sc.Select(x => x.ToString("0.00"))) + " " + mo.Describe(i));
                    }
                if (args.Length > 5 && args[5] == "strip" && mo != null)
                {
                    using (var strip = new Bitmap(6 * 300, 300))
                    {
                        using (var g = Graphics.FromImage(strip))
                            for (int i = 0; i < 6; i++)
                                using (var pic = Render.Picture(sk.Pose(bind, mo, mo.Start + (mo.End - mo.Start) * i / 6f), 300, 300, yawArg, 0.15f, 1.1f)) g.DrawImage(pic, i * 300, 0);
                        strip.Save(args[2], ImageFormat.Png);
                    }
                    return;
                }
                if (args.Length > 7 && args[5] == "frames" && mo != null)       // ... frames <yaw> <folder>: every frame as a picture (for clips)
                {
                    Directory.CreateDirectory(args[7]);
                    int k = 0;
                    for (float f = mo.Start; f <= mo.End; f += 1, k++)
                        using (var pic = Render.Picture(sk.Pose(bind, mo, f, true), 480, 480, yawArg, 0.15f, 1.05f)) pic.Save(Path.Combine(args[7], k.ToString("0000") + ".png"), ImageFormat.Png);
                    return;
                }
                if (args.Length > 5 && args[5] == "time" && mo != null)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    for (int i = 0; i < 30; i++) using (Render.Picture(sk.Pose(bind, mo, mo.Start + i, true), 800, 650, yawArg, 0.15f, 1f)) { }
                    Console.WriteLine("30 frames at 800x650: " + sw.ElapsedMilliseconds + " ms");
                    return;
                }
                float fr = args.Length > 5 ? float.Parse(args[5], System.Globalization.CultureInfo.InvariantCulture) : 0;
                Render.Picture(mo != null ? sk.Pose(bind, mo, fr) : sk.Pose(bind, null, 0), 500, 500, yawArg, 0.15f, 1.1f).Save(args[2], ImageFormat.Png);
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
        readonly Button anims = new Button { Text = "Animations: watch Xbox 360 and imported PSP enemies move...", Dock = DockStyle.Bottom, Height = 32 };
        string npcArchive;
        readonly List<NpcRow> rows = new List<NpcRow>();
        byte[] afs;
        List<(int Off, int Size, string Name)> entries;
        Model model;
        NpcRow shown;
        float yaw, pitch = 0.08f, zoom = 1f;
        Point drag;
        bool dragging;
        public string Shot;
        public string ButtonCheck;      // --anim-button: press Animations, switch to the PSP list, play a little, write what happened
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
            right.Controls.Add(anims);
            right.Controls.Add(info);
            Controls.Add(right);
            Controls.Add(new Splitter { Dock = DockStyle.Left });
            Controls.Add(left);

            search.TextChanged += (s, e) => Fill();
            clerksOnly.CheckedChanged += (s, e) => Fill();
            list.SelectedIndexChanged += (s, e) => ShowNpc(list.SelectedItem as NpcRow);
            copy.Click += (s, e) => { if (shown != null) { Clipboard.SetText(shown.Model.ToString()); copy.Text = "Copied " + shown.Model + " - paste it as the counter's model"; } };
            view.Resize += (s, e) => Draw();
            anims.Click += (s, e) =>
            {
                if (npcArchive == null) return;
                new AnimForm(Path.GetDirectoryName(Path.GetDirectoryName(npcArchive))).Show(this);
            };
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
            if (file == null && Program.Quiet) { if (ButtonCheck != null) File.WriteAllText(ButtonCheck, "no game files found"); Close(); return; }
            if (file == null)
            {
                MessageBox.Show(this, "The game's NPC models (Object\\xf_obj_npc.afs) weren't found. This viewer belongs in the dev folder of the game folder.", Text);
                using (var pick = new FolderBrowserDialog { Description = "Pick the game folder (Xenia PSU Private EMU)" })
                    if (pick.ShowDialog(this) == DialogResult.OK) file = FindNpcArchive(pick.SelectedPath, pick.SelectedPath);
                if (file == null) { Close(); return; }
            }
            npcArchive = file;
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
            if (ButtonCheck != null)
            {
                var log = new List<string>();
                try
                {
                    anims.PerformClick();
                    var af = OwnedForms.OfType<AnimForm>().FirstOrDefault();
                    log.Add("animation window: " + (af != null ? "open" : "missing"));
                    var t0 = DateTime.Now;
                    while (af != null && !af.IsDisposed && !af.Ready && (DateTime.Now - t0).TotalMinutes < 10) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                    log.Add("loaded: " + (af?.Ready ?? false) + " after " + (int)(DateTime.Now - t0).TotalSeconds + " s; " + af?.StatusText);
                    if (af != null && af.Ready) log.AddRange(af.TryLists());
                }
                catch (Exception ex) { log.Add("FAILED: " + ex); }
                File.WriteAllLines(ButtonCheck, log);
                Close();
                return;
            }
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
