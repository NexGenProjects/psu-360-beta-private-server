using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using NpcViewer;

namespace MissionImporter
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 6 && args[0] == "--draft") { Environment.Exit(Draft(args)); return; }
            if (args.Length >= 4 && (args[0] == "--save-over" || args[0] == "--restore")) { Environment.Exit(SaveOver(args)); return; }
            if (args.Length >= 4 && (args[0] == "--export" || args[0] == "--import-check")) { Environment.Exit(FileCheck(args)); return; }
            if (args.Length >= 2 && args[0] == "--lobby-check") { Environment.Exit(LobbyCheck(args)); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var f = new MainForm(args.Length > 0 && !args[0].StartsWith("--") ? args[0] : null);
            if (args.Length >= 2 && args[0] == "--shot")       // --shot <out.png> [mission] [block] [tab]: the window drawn off screen, for checking
            {
                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-4000, -4000); f.ShowInTaskbar = false;
                f.Shot = args[1]; f.ShotMission = args.Length > 2 ? args[2] : null; f.ShotBlock = args.Length > 3 ? int.Parse(args[3]) : 1; f.ShotTab = args.Length > 4 ? int.Parse(args[4]) : 0;
            }
            Application.Run(f);
        }

        /// <summary>
        /// --draft &lt;dev folder&gt; &lt;mongo db&gt; &lt;mission name&gt; &lt;counter&gt; &lt;finish lobby&gt; &lt;map&gt; [map...]: a whole mission from a list of maps in one go,
        /// every block auto-filled (spawn, doors, enemies, boxes), checked and saved into MongoDB. For importing many missions at once; open it in the window after.
        /// </summary>
        /// <summary>
        /// Dev check: --save-over &lt;dev folder&gt; &lt;database&gt; &lt;server mission&gt; [change...] saves one of the server's own missions over it as Save does
        /// (changes: move-enemy, level=N, add-box, drop-box, lobby=&lt;place&gt;, add-key, box-key, box-enemies, add-fence); --restore &lt;dev folder&gt; &lt;database&gt; &lt;name&gt; is Restore server's original.
        /// </summary>
        /// <summary>Dev check of mission files: --export &lt;game folder&gt; &lt;mission&gt; &lt;out.psumission&gt; (the mission as MongoDB has it, or the server's own);
        /// --import-check &lt;game folder&gt; &lt;file&gt; &lt;out.json&gt;: what Import mission would put in the list (nothing is saved).</summary>
        /// <summary>
        /// Dev check of the Lobby editor: --lobby-check &lt;dev folder&gt; [add] loads every lobby (dev/Missions.json and MongoDB, as the window does) and
        /// lists them; with add it places a test NPC and counter in the first lobby with a counter, moves that counter and a clerk, saves, reads it
        /// all back and lists again. Use it on a test database (MELTY_NET_DIR's server.ini), never the real one.
        /// </summary>
        static int LobbyCheck(string[] a)
        {
            try
            {
                MissionData.LoadReference(a[1]);
                MissionData.ReadServerSettings();
                Console.WriteLine("database " + MissionData.MongoDb);
                var missions = MissionData.LoadImported().Concat(MissionData.BuiltIn).ToList();
                LobbyData.LoadSheets();
                LobbyData.Load(missions);
                void List()
                {
                    foreach (var l in LobbyData.Lobbies)
                    {
                        var here = LobbyData.In(l.Id).ToList();
                        if (here.Count > 0) Console.WriteLine(l.Id + ": " + string.Join("; ", here.Select(t => t.Label + " at " + t.X.ToString("0") + "," + t.Y.ToString("0") + "," + t.Z.ToString("0") + " facing " + t.Facing.ToString("0"))));
                    }
                }
                List();
                if (a.Length > 2 && a[2] == "add")
                {
                    var sc = LobbyData.Things.OfType<ServerCounter>().First();
                    LobbyData.Things.Add(new LobbyNpc { Id = LobbyData.NewId("npc-"), Name = "test", Place = sc.Place, Model = 5, X = sc.X - 30, Y = sc.Y, Z = sc.Z + 20, Facing = 90 });
                    int n = LobbyData.FreeNumber(missions);
                    LobbyData.Things.Add(new LobbyCounter { Id = LobbyData.NewId("counter-"), Place = sc.Place, Number = n, ListsMissionsOf = n, City = sc.City, Name = "Test Counter", Text = "A test.", X = sc.X - 60, Y = sc.Y, Z = sc.Z, Facing = 45 });
                    sc.Z += 10; sc.Name = sc.Name + " (moved)";
                    var ck = LobbyData.Things.OfType<ShopClerk>().FirstOrDefault();
                    if (ck != null) { ck.Facing += 15; ck.Model = ck.Model == 80 ? 81 : 80; }
                    var we = LobbyData.Things.OfType<WarpExit>().First(); we.X += 5; we.Radius += 5; we.ArriveFacing += 30;
                    var cu = LobbyData.Things.OfType<TransporterCube>().FirstOrDefault(); if (cu != null) { cu.Facing += 45; cu.Z += 3; }
                    var nw = new WarpExit { Id = LobbyData.NewId("warp-"), Place = sc.Place, X = sc.X - 90, Y = sc.Y, Z = sc.Z, Radius = 25, LowestHeight = sc.Y - 10 };
                    nw.Arrival = new WarpArrival { Exit = nw, Place = "colony-1", X = 0, Y = 0, Z = -325, Facing = 0 };
                    LobbyData.Things.Add(nw); LobbyData.Things.Add(nw.Arrival);
                    LobbyData.Things.Add(new TransporterCube { Id = LobbyData.NewId("cube-"), Place = sc.Place, X = sc.X - 120, Y = sc.Y, Z = sc.Z, Facing = 90 });
                    LobbyData.Things.Add(new GrinderStation { Id = LobbyData.NewId("grinder-"), Place = sc.Place, X = sc.X - 150, Y = sc.Y, Z = sc.Z, Facing = 180, Model = 81, Greeting = 2 });
                    var problems = LobbyData.Check(missions);
                    Console.WriteLine("check: " + (problems.Count == 0 ? "clean" : string.Join(" | ", problems)));
                    Console.WriteLine("saved: " + LobbyData.Save());
                    LobbyData.Load(missions);
                    Console.WriteLine("-- read back");
                    List();
                }
                return 0;
            }
            catch (Exception e) { Console.WriteLine("failed: " + e); return 1; }
        }

        static int FileCheck(string[] a)
        {
            try
            {
                string data = MainForm.FindData(a[1], a[1]) ?? throw new Exception("no DATA folder in " + a[1]);
                string dev = Path.Combine(a[1], "dev");
                MissionData.LoadReference(dev);
                MissionData.ReadServerSettings();
                var psp = PspMaps.InstalledMaps(data);
                if (a[0] == "--export")
                {
                    var m = MissionData.LoadImported().FirstOrDefault(x => x.Name == a[2]) ?? MissionData.BuiltIn.First(x => x.Name == a[2]);
                    MissionFile.Export(m, a[3], data, psp, "check");
                    Console.WriteLine("exported " + m.Name + ": " + m.Blocks.Count + " blocks, " + m.Enemies.Count + " groups, " + m.Boxes.Count + " boxes, " + m.Doors.Count + " doors, " + m.Keys.Count + " keys, " + m.Drops.Count + " drops");
                }
                else
                {
                    var m = MissionFile.Import(a[2], data, psp, out var notes);
                    File.WriteAllText(a[3], new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(m));
                    Console.WriteLine("read " + m.Name + ": " + m.Blocks.Count + " blocks (" + string.Join(", ", m.Blocks.Select(b => b.Map)) + "), " + m.Enemies.Count + " groups, " + m.Boxes.Count + " boxes, " + m.Doors.Count + " doors, " + m.Keys.Count + " keys, " + m.Drops.Count + " drops");
                    foreach (var n in notes) Console.WriteLine("  " + n);
                }
                return 0;
            }
            catch (Exception e) { Console.WriteLine("failed: " + e.Message); return 1; }
        }

        static int SaveOver(string[] a)
        {
            try
            {
                MissionData.LoadReference(a[1]);
                MissionData.ReadServerSettings();
                MissionData.MongoDb = a[2];
                if (a[0] == "--restore")
                {
                    var was = MissionData.LoadImported().FirstOrDefault(x => x.Name == a[3]);
                    MissionData.Delete(a[3], true, was?.HadOwnDrops ?? false, was?.City ?? "Clyez City");
                    Console.WriteLine("restored " + a[3]);
                    return 0;
                }
                var m = MissionData.LoadImported().FirstOrDefault(x => x.Name == a[3] && x.ServerOwn) ?? MissionData.BuiltIn.First(x => x.Name == a[3]);
                foreach (var c in a.Skip(4))
                {
                    if (c == "move-enemy") m.Enemies[0].X += 50;
                    else if (c.StartsWith("level=")) m.Ranks.First(r => r.Rank == "C").RequiredLevel = int.Parse(c.Substring(6));
                    else if (c == "add-box") { var b = m.Boxes.First(); m.Boxes.Add(new BoxSpot { Id = "test-box", Block = b.Block, X = b.X + 30, Y = b.Y, Z = b.Z, Model = b.Model, Slot = 0, ShowFlag = b.ShowFlag }); }
                    else if (c == "drop-box") m.Boxes.RemoveAt(m.Boxes.Count - 1);
                    else if (c.StartsWith("lobby=")) m.FinishTo = c.Substring(6);
                    else if (c.StartsWith("map=")) m.Blocks[int.Parse(c.Substring(4, 1)) - 1].Map = c.Substring(6);
                    else if (c.StartsWith("drop-door=")) m.Doors.RemoveAll(d => d.Id == c.Substring(10));
                    else if (c == "no-keys") m.Keys.Clear();
                    else if (c.StartsWith("c-boost=")) { var r = m.Ranks.First(x => x.Rank == "C"); r.EnemyHpPercent = r.EnemyDamagePercent = r.EnemyExpPercent = int.Parse(c.Substring(8)); }
                    else if (c == "add-key")
                    {
                        var d = m.Doors.First(o => o.Block == 1 && o.Kind == "door"); d.OpensWithKey = 0;
                        var g = m.Enemies.First(o => o.Block == 1);
                        m.Keys.Add(new KeySpot { Id = "test-key", Block = 1, X = g.X, Y = g.Y, Z = g.Z, Number = 0, Appears = KeyAppears.WhenItsFightIsDefeated, Fight = g.Id });
                    }
                    else if (c == "box-key")
                    {
                        var d = m.Doors.Where(o => o.Block == 1 && o.Kind == "door").Skip(1).First(); d.OpensWithKey = 1;
                        var b = m.Boxes.First(o => o.Block == 1);
                        m.Keys.Add(new KeySpot { Id = "box-key", Block = 1, X = b.X + 10, Y = b.Y, Z = b.Z, Number = 1, Appears = KeyAppears.WhenItsBoxBreaks, Box = b.Id });
                    }
                    else if (c == "box-enemies") { var b = m.Boxes.First(o => o.Block == 1); m.Enemies.First(o => o.Block == 1).FromBox = b.Id; }
                    else if (c == "sequence") m.Enemies.First(o => o.Block == 1).Sequencing = true;
                    else if (c == "story") m.GuardiansList = MissionCategory.Story;
                    else if (c == "add-fence")
                    {
                        // a laser fence across block 1's first door, its key 2 lying at (0, 0) from the start and its terminal beside it (where importbot steps)
                        var b = m.Blocks[0]; var d = m.Doors.FirstOrDefault(o => o.Block == 1) ?? new DoorSpot { X = b.X, Y = b.Y, Z = b.Z + 100 };
                        var f = new FenceSpot { Id = "test-fence", Block = 1, X = d.X - 40, Y = d.Y, Z = d.Z + 20, EndX = d.X + 40, EndY = d.Y, EndZ = d.Z + 20, OpensWithKey = 2 };
                        f.Terminal.Block = 1; f.Terminal.X = 10; f.Terminal.Y = b.Y; f.Terminal.Z = 0;      // by (0, 0): where importbot steps
                        m.Fences.Add(f);
                        m.Keys.Add(new KeySpot { Id = "fence-key", Block = 1, X = 0, Y = b.Y, Z = 0, Number = 2, Appears = KeyAppears.FromTheStart });
                    }
                    else throw new Exception("change " + c);
                }
                var problems = MissionData.Check(m, MissionData.LoadImported()).Where(p => !p.Contains("fine if you want that")).ToList();
                foreach (var p in problems) Console.WriteLine("problem: " + p);
                MissionData.Save(m, null);
                var back = MissionData.LoadImported().First(x => x.Name == m.Name);
                Console.WriteLine("saved over " + m.Name + ": " + back.Blocks.Count + " blocks, " + back.Enemies.Count + " groups, " + back.Boxes.Count + " boxes, " + back.Doors.Count + " doors, " + back.Rewards.Count + " rewards, server's own " + back.ServerOwn);
                return problems.Count(p => !p.Contains("fine if")) == 0 ? 0 : 2;
            }
            catch (Exception e) { Console.WriteLine("failed: " + e); return 1; }
        }

        static int Draft(string[] a)
        {
            try
            {
                var notes = MissionData.LoadReference(a[1]);
                MissionData.ReadServerSettings();
                MissionData.MongoDb = a[2];
                string data = MainForm.FindData(null, AppDomain.CurrentDomain.BaseDirectory);
                var files = new[] { "Scene", "Scene2" }.Select(f => System.IO.Path.Combine(data ?? "", f)).Where(System.IO.Directory.Exists)
                    .SelectMany(d => System.IO.Directory.GetFiles(d, "xf_sn_*.nbl")).ToList();
                var imported = MissionData.LoadImported();
                var m = new Mission { Name = a[3], Counter = int.Parse(a[4]), FinishTo = a[5], CancelTo = a[5], Quest = MissionData.NextQuest(imported) };
                m.City = MissionData.Counters.FirstOrDefault(c => c.Number == m.Counter).City ?? "Clyez City";
                var like = MissionData.BuiltIn.FirstOrDefault(b => b.Name == "Unsafe Passage");
                foreach (var r in MissionData.Ranks) m.Ranks.Add(like?.Ranks.FirstOrDefault(x => x.Rank == r) ?? RankRow.For(r));
                var mapsOf = new List<MapData>();
                foreach (var map in a.Skip(6))
                {
                    string path = files.FirstOrDefault(f => System.IO.Path.GetFileNameWithoutExtension(f) == map) ?? throw new Exception("no map " + map + " in the game's DATA folder");
                    var md = MapData.Load(path);
                    var b = new Block { Map = map, Title = "Block " + (m.Blocks.Count + 1), Music = like?.Blocks.FirstOrDefault()?.Music ?? -1 };
                    if (MissionData.MapSpawns.TryGetValue(map, out var sp)) { b.X = sp.X; b.Y = sp.Y; b.Z = sp.Z; b.Facing = sp.Facing; b.SpawnFrom = "found: " + sp.Name + " starts players here"; }
                    else b.SpawnFrom = "not found in the map file";
                    m.Blocks.Add(b);
                    mapsOf.Add(md);
                }
                m.Location = MissionData.MapNames.TryGetValue(m.Blocks[0].Map, out var nm) ? nm : m.Name;
                for (int i = 0; i < m.Blocks.Count; i++) Console.WriteLine(Auto.FillBlock(m, i + 1, mapsOf[i], 200, 200));
                var problems = MissionData.Check(m, imported).Where(p => !p.Contains("fine if you want that")).ToList();
                foreach (var p in problems) Console.WriteLine("problem: " + p);
                if (problems.Count > 0) return 2;
                MissionData.Save(m, null);
                Console.WriteLine("saved " + m.Name + " quest " + m.Quest + " into " + MissionData.MongoDb + "-Missions: " + m.Blocks.Count + " blocks, " + m.Enemies.Count + " enemy groups, " + m.Boxes.Count + " boxes, " + m.Doors.Count + " doors");
                return 0;
            }
            catch (Exception e) { Console.WriteLine("failed: " + e); return 1; }
        }
    }

    /// <summary>
    /// The Mission Importer (creator 2026-11-13): every map of the player's own game, a mission made of them block by block, seen from above, with
    /// its player spawns, enemy groups (wake and walk distances), boxes, doors between blocks, warps, drops, rewards, ranks and levels, music,
    /// and its counter with NPCs; saved into MongoDB's "&lt;db&gt;-Missions", which the server reads as it starts (server/Data/ImportedMissions.cs).
    /// </summary>
    public sealed partial class MainForm : Form
    {
        public string Shot, ShotMission; public int ShotBlock = 1, ShotTab;
        readonly ListBox missions = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Segoe UI", 9.5f) };
        readonly TreeView maps = new TreeView { Dock = DockStyle.Fill, Font = new Font("Consolas", 9f), HideSelection = false, ShowLines = true };
        readonly TextBox search = new TextBox { Dock = DockStyle.Top };
        readonly Label mapInfo = new Label { Dock = DockStyle.Bottom, Height = 54, ForeColor = Color.DimGray };
        readonly SkyView sky = new SkyView { Dock = DockStyle.Fill };
        readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
        readonly PropertyGrid missionGrid = new PropertyGrid { Dock = DockStyle.Fill, HelpVisible = true, ToolbarVisible = false, PropertySort = PropertySort.Categorized };
        readonly DataGridView ranks = Grid();
        readonly ListBox blocks = new ListBox { Dock = DockStyle.Top, Height = 150, IntegralHeight = false };
        readonly PropertyGrid blockGrid = new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false };
        readonly ComboBox music = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ListBox things = new ListBox { Dock = DockStyle.Top, Height = 170, IntegralHeight = false };
        readonly PropertyGrid thingGrid = new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false };
        readonly DataGridView kinds = Grid();
        readonly CheckBox sequencing = new CheckBox { Text = "Sequencing", AutoSize = true, Enabled = false, Padding = new Padding(2, 2, 0, 0) };
        readonly DataGridView drops = Grid(), rewards = Grid();
        readonly CheckBox useCounter = new CheckBox { Text = "This mission gets a counter of its own (a door in a lobby)", Dock = DockStyle.Top, Height = 26 };
        readonly PropertyGrid counterGrid = new PropertyGrid { Dock = DockStyle.Top, Height = 230, ToolbarVisible = false };
        readonly ComboBox counterPick = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ListBox npcs = new ListBox { Dock = DockStyle.Top, Height = 80, IntegralHeight = false };
        readonly PropertyGrid npcGrid = new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false };
        readonly ComboBox lobbyPick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        readonly ToolStripStatusLabel status = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        readonly NumericUpDown wake = new NumericUpDown { Minimum = 20, Maximum = 2000, Value = 200, Width = 60 }, walk = new NumericUpDown { Minimum = 0, Maximum = 2000, Value = 200, Width = 60 };
        readonly Dictionary<string, RadioButton> toolButtons = new Dictionary<string, RadioButton>();
        readonly List<(string Path, string File, string Folder)> mapFiles = new List<(string, string, string)>();
        List<Mission> imported = new List<Mission>();
        Mission current;
        bool mongoOk, filling;

        static DataGridView Grid() => new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = true, AllowUserToDeleteRows = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersWidth = 24, BackgroundColor = SystemColors.Window, EditMode = DataGridViewEditMode.EditOnEnter };

        public MainForm(string gameArg)
        {
            Text = "PSU Level Editor";
            Width = 1600; Height = 940;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);
            KeyPreview = true;

            // ---- tool bar
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 64, Padding = new Padding(4), WrapContents = true };
            Button B(string t, Action a) { var b = new Button { Text = t, AutoSize = true, Height = 26 }; b.Click += (s, e) => a(); bar.Controls.Add(b); return b; }
            // creator 2026-11-21: the mission buttons go under two menus at the top left, File and Server; the rest stay on the bar as they were
            var menu = new MenuStrip { Dock = DockStyle.Top };
            ToolStripMenuItem Menu(string t, params (string, Action)[] items)
            {
                var m = new ToolStripMenuItem(t);
                foreach (var (label, act) in items) m.DropDownItems.Add(label, null, (s, e) => act());
                menu.Items.Add(m);
                return m;
            }
            var file = Menu("File", ("New mission", NewMission), ("Copy as new mission", CopyMission), ("Export mission", ExportMission), ("Import mission", ImportMission),
                ("Restore server's original", () => { if (lobbyMode) RestoreLobbyThing(); else RestoreOriginal(); }));
            missionOnlyItems.AddRange(file.DropDownItems.Cast<ToolStripItem>().Take(4));      // New, Copy, Export, Import: missions only
            Menu("Server", ("Save to MongoDB", () => { if (lobbyMode) SaveLobbies(); else Save(); }), ("Delete from MongoDB", () => { if (lobbyMode) DeleteLobbyChanges(); else DeleteMission(); }));
            // creator 2026-11-21: Change mode, Mission editor (as before) or Lobby editor (NPCs, counters and shop clerks of the server's lobbies)
            var mapMenu = Menu("Map", ("This map's objects...", ShowMapObjects));
            missionOnlyItems.Add(mapMenu.DropDownItems[0]);
            var mode = Menu("Change mode", ("Mission editor", () => SetMode(false)), ("Lobby editor", () => SetMode(true)));
            missionModeItem = (ToolStripMenuItem)mode.DropDownItems[0]; lobbyModeItem = (ToolStripMenuItem)mode.DropDownItems[1];
            missionModeItem.Checked = true;
            MainMenuStrip = menu;
            B("Check", () => { if (lobbyMode) CheckLobbies(true); else ShowProblems(true); });
            bar.Controls.Add(new Label { Text = "   Place:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            foreach (var (id, label) in new[] { ("select", "Select / move"), ("spawn", "Player spawn"), ("enemies", "Enemy group"), ("box", "Box"), ("debris", "Debris"), ("key", "Key"), ("fence", "Laser fence (drag)"), ("checkpoint", "Checkpoint"), ("heal", "Healing pad"), ("pp", "PP refill"), ("thing", "Scenery"), ("next", "Next door"), ("back", "Back door"),
                ("start", "Start (way out)"), ("end", "End (finish)"), ("door", "Door"), ("warp", "Warp pad"), ("arrive", "Warp arrival"), ("counter", "Counter"), ("npc", "NPC") })
            {
                var r = new RadioButton { Text = label, Appearance = Appearance.Button, AutoSize = true, Height = 26, Checked = id == "select" };
                r.CheckedChanged += (s, e) => { if (r.Checked) { sky.Tool = id; sky.Invalidate(); } };
                toolButtons[id] = r;
                bar.Controls.Add(r);
            }
            foreach (var (id, label) in new[] { ("lwarp", "Warp zone"), ("lcube", "Transporter cube"), ("lgrinder", "Grinder") })      // the Lobby editor's (creator 2026-11-21)
            {
                var r = new RadioButton { Text = label, Appearance = Appearance.Button, AutoSize = true, Height = 26, Visible = false };
                r.CheckedChanged += (s, e) => { if (r.Checked) { sky.Tool = id; sky.Invalidate(); } };
                toolButtons[id] = r;
                bar.Controls.Add(r);
                lobbyOnlyTools.Add(r);
            }
            bar.Controls.Add(new Label { Text = "  Wake:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            bar.Controls.Add(wake);
            bar.Controls.Add(new Label { Text = "Walk:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            bar.Controls.Add(walk);
            B("Auto-fill block", AutoFill);
            B("Auto boxes", AutoBoxes);
            B("Auto doors", AutoDoors);
            var route = new CheckBox { Text = "Routes", Checked = true, AutoSize = true, Padding = new Padding(0, 4, 0, 0) };
            route.CheckedChanged += (s, e) => { sky.ShowRoute = route.Checked; sky.Invalidate(); };
            bar.Controls.Add(route);
            B("Fit", () => sky.Fit());
            var lobbyKeeps = new HashSet<Control>(bar.Controls.Cast<Control>().Where(c => c.Text == "Check" || c.Text == "   Place:" || c.Text == "Routes" || c.Text == "Fit"));
            foreach (var id in new[] { "select", "npc", "counter" }) lobbyKeeps.Add(toolButtons[id]);
            lobbyKeeps.UnionWith(lobbyOnlyTools);
            missionOnlyTools.AddRange(bar.Controls.Cast<Control>().Where(c => !lobbyKeeps.Contains(c)));

            // ---- left: missions and maps
            var left = new Panel { Dock = DockStyle.Left, Width = 330 };
            var missionsBox = new GroupBox { Text = "Missions (yours and the server's own: all can be changed and saved)", Dock = DockStyle.Top, Height = 250 };
            missionsBox.Controls.Add(missions);
            var mapsBox = new GroupBox { Text = "Maps in your game (double-click or Add block)", Dock = DockStyle.Fill };
            var addBlock = new Button { Text = "Add the selected map as the next block", Dock = DockStyle.Bottom, Height = 28 };
            mapsBox.Controls.Add(maps);
            mapsBox.Controls.Add(search);
            mapsBox.Controls.Add(mapInfo);
            mapsBox.Controls.Add(addBlock);
            left.Controls.Add(mapsBox);
            left.Controls.Add(missionsBox);

            // ---- right: tabs
            var right = new Panel { Dock = DockStyle.Right, Width = 470 };
            right.Controls.Add(tabs);
            var tMission = new TabPage("Mission");
            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 430 };
            split.Panel1.Controls.Add(missionGrid);
            split.Panel2.Controls.Add(ranks);
            split.Panel2.Controls.Add(new Label { Text = "Ranks (C up to the mission's Max rank): the levels each rank is for, its enemies' level and the Meseta reward", Dock = DockStyle.Top, Height = 32 });
            tMission.Controls.Add(split);

            var tBlocks = new TabPage("Blocks");
            var blockButtons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32 };
            void BB(string t, Action a) { var b = new Button { Text = t, AutoSize = true }; b.Click += (s, e) => a(); blockButtons.Controls.Add(b); }
            BB("Up", () => MoveBlock(-1)); BB("Down", () => MoveBlock(1)); BB("Remove", RemoveBlock);
            tBlocks.Controls.Add(blockGrid);
            tBlocks.Controls.Add(music);
            tBlocks.Controls.Add(new Label { Text = "Music this block plays (the server tells the game):", Dock = DockStyle.Top, Height = 18 });
            tBlocks.Controls.Add(blockButtons);
            tBlocks.Controls.Add(blocks);

            var tThings = new TabPage("In this block");
            var kindsBox = new GroupBox { Text = "Enemies in the selected group (at most 10)", Dock = DockStyle.Bottom, Height = 228 };
            kindsBox.Controls.Add(kinds);
            // creator 2026-11-21: Sequencing, with its explanation in a tooltip on the (?) to its right
            var seqRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 26, WrapContents = false };
            var seqHelp = new Label { Text = "(?)", AutoSize = true, ForeColor = Color.RoyalBlue, Cursor = Cursors.Help, Padding = new Padding(0, 5, 0, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            const string seqTip = "Sequencing: this group's enemies come out one at a time.\nThe first one appears; when it is killed the second appears, then the third, and so on,\nuntil the whole group (in the order of the list below) has been beaten.\nOff: they all come out together when a player walks into the group's wake circle.";
            var tip = new ToolTip { AutoPopDelay = 20000, InitialDelay = 100, ReshowDelay = 100, ShowAlways = true };
            tip.SetToolTip(seqHelp, seqTip);
            tip.SetToolTip(sequencing, seqTip);
            seqRow.Controls.Add(sequencing);
            seqRow.Controls.Add(seqHelp);
            kindsBox.Controls.Add(seqRow);
            var thingButtons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32 };
            var del = new Button { Text = "Delete selected", AutoSize = true };
            del.Click += (s, e) => DeleteSelected();
            thingButtons.Controls.Add(del);
            tThings.Controls.Add(thingGrid);
            tThings.Controls.Add(kindsBox);
            tThings.Controls.Add(thingButtons);
            tThings.Controls.Add(things);

            var tDrops = new TabPage("Drops and rewards");
            var dsplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 420 };
            dsplit.Panel1.Controls.Add(drops);
            dsplit.Panel1.Controls.Add(new Label { Text = "Drops: from = an enemy (or * for all of the mission's) or a box type (0 or 1). Meseta is in the item list: Amount is how much, and Up to makes it a random pile from Amount up to that. Empty = the server's usual drops.", Dock = DockStyle.Top, Height = 34 });
            dsplit.Panel2.Controls.Add(rewards);
            dsplit.Panel2.Controls.Add(new Label { Text = "Rewards for clearing it, by rank:", Dock = DockStyle.Top, Height = 18 });
            tDrops.Controls.Add(dsplit);

            var tCounter = new TabPage("Counter and NPCs");
            var showLobby = new Button { Text = "Show this lobby on the map (to place the counter and NPCs)", Dock = DockStyle.Top, Height = 28 };
            var lobbyRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32 };
            lobbyRow.Controls.Add(new Label { Text = "Lobby:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            lobbyRow.Controls.Add(lobbyPick);
            var addNpc = new Button { Text = "Remove NPC", AutoSize = true };
            addNpc.Click += (s, e) => { if (npcs.SelectedItem is Npc n) { current.Npcs.Remove(n); FillNpcs(); sky.Invalidate(); } };
            lobbyRow.Controls.Add(addNpc);
            tCounter.Controls.Add(npcGrid);
            tCounter.Controls.Add(npcs);
            tCounter.Controls.Add(new Label { Text = "NPCs (Place: NPC, then click the lobby map):", Dock = DockStyle.Top, Height = 18 });
            tCounter.Controls.Add(counterGrid);
            tCounter.Controls.Add(useCounter);
            tCounter.Controls.Add(counterPick);
            tCounter.Controls.Add(new Label { Text = "Which counter lists it (one of the server's):", Dock = DockStyle.Top, Height = 18 });
            tCounter.Controls.Add(showLobby);
            tCounter.Controls.Add(lobbyRow);
            tabs.TabPages.AddRange(new[] { tMission, tBlocks, tThings, tDrops, tCounter });
            BuildLobbyPanels(left, right);

            var foot = new StatusStrip { Dock = DockStyle.Bottom };
            foot.Items.Add(status);

            Controls.Add(sky);
            Controls.Add(new Splitter { Dock = DockStyle.Right });
            Controls.Add(right);
            Controls.Add(new Splitter { Dock = DockStyle.Left });
            Controls.Add(left);
            Controls.Add(bar);
            Controls.Add(menu);
            Controls.Add(foot);

            // ---- events
            search.TextChanged += (s, e) => FillMaps();
            maps.AfterSelect += (s, e) => PreviewMap();
            maps.NodeMouseDoubleClick += (s, e) => { if (e.Node.Tag is MapItem) AddBlock(); };
            addBlock.Click += (s, e) => AddBlock();
            missions.SelectedIndexChanged += (s, e) => { if (!filling) Open(missions.SelectedItem as Mission); };
            blocks.SelectedIndexChanged += (s, e) => { if (!filling) ShowBlock(blocks.SelectedIndex + 1); };
            blockGrid.PropertyValueChanged += (s, e) => { RefreshBlocks(); sky.Invalidate(); };
            missionGrid.PropertyValueChanged += (s, e) => { if (e.ChangedItem.Label == "MaxRank") FillRanks(); };
            music.SelectedIndexChanged += (s, e) =>
            {
                if (filling || current == null || blocks.SelectedIndex < 0) return;
                current.Blocks[blocks.SelectedIndex].Music = music.SelectedIndex <= 0 ? -1 : MissionData.Music[music.SelectedIndex - 1].Track;
                blockGrid.Refresh();
            };
            things.SelectedIndexChanged += (s, e) => { if (!filling) Select(things.SelectedItem); };
            thingGrid.PropertyValueChanged += (s, e) =>
            {
                if (e.ChangedItem?.PropertyDescriptor?.Name == "Kind" && thingGrid.SelectedObject is ThingSpot ts)       // a new kind: that kind's first model on this map
                {
                    var have = MapData.Shown?.ModelsOf(ts.Kind) ?? new List<int>();
                    if (have.Count > 0 && !have.Contains(ts.Model)) ts.Model = have[0];
                    thingGrid.Refresh();
                }
                FillThings(); sky.Invalidate();
            };
            kinds.CellValueChanged += (s, e) => ReadKinds();
            sequencing.CheckedChanged += (s, e) => { if (!filling && thingGrid.SelectedObject is EnemyGroup sg) { sg.Sequencing = sequencing.Checked; FillThings(); sky.Invalidate(); } };
            kinds.UserDeletedRow += (s, e) => ReadKinds();
            sky.Placed += PlaceAt;
            sky.FenceDrawn += AddFence;
            sky.Picked += o => { if (lobbyMode) SelectLobbyThing(o); else Select(o); };
            sky.Moved += () => { thingGrid.Refresh(); blockGrid.Refresh(); counterGrid.Refresh(); npcGrid.Refresh(); if (lobbyMode) { if (sky.Selected is WarpExit we) we.LowestHeight = we.Y - 10; LobbyData.Changed = true; lobbyGrid.Refresh(); FillLobbyThings(); } };
            useCounter.CheckedChanged += (s, e) => { if (current != null && !filling) { current.NewCounter.Use = useCounter.Checked; counterGrid.Enabled = useCounter.Checked; } };
            counterPick.SelectedIndexChanged += (s, e) => { if (current != null && !filling && counterPick.SelectedIndex >= 0) current.Counter = MissionData.Counters[counterPick.SelectedIndex].Number; missionGrid.Refresh(); };
            npcs.SelectedIndexChanged += (s, e) => npcGrid.SelectedObject = npcs.SelectedItem;
            npcGrid.PropertyValueChanged += (s, e) => { FillNpcs(); sky.Invalidate(); };
            showLobby.Click += (s, e) => ShowLobby();
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete && sky.Focused) { DeleteSelected(); e.Handled = true; } };
            Shown += (s, e) => Start(gameArg);
        }

        void Say(string s) { status.Text = s; }

        // ---------------- start ----------------

        void Start(string gameArg)
        {
            string here = AppDomain.CurrentDomain.BaseDirectory;
            string data = FindData(gameArg, here);
            if (data == null)
            {
                MessageBox.Show(this, "The game's map files (DATA\\Scene) weren't found. The Level Editor belongs in the dev folder of the game folder.", Text);
                using (var pick = new FolderBrowserDialog { Description = "Pick the game folder (Xenia PSU Private EMU)" })
                    if (pick.ShowDialog(this) == DialogResult.OK) data = FindData(pick.SelectedPath, pick.SelectedPath);
                if (data == null) { Close(); return; }
            }
            foreach (var folder in new[] { "Scene", "Scene2" })
            {
                string dir = Path.Combine(data, folder);
                if (!Directory.Exists(dir)) continue;
                foreach (var p in Directory.GetFiles(dir, "xf_sn_*.nbl").OrderBy(x => x)) mapFiles.Add((p, Path.GetFileNameWithoutExtension(p), folder));
            }
            pspMaps = PspMaps.List(data);
            pspInstalled = PspMaps.InstalledMaps(data);
            dataDir = data;
            var copies = new HashSet<string>(pspInstalled.Values.Select(v => v.Path), StringComparer.OrdinalIgnoreCase);
            mapFiles.RemoveAll(f => copies.Contains(f.Path));      // the PSP maps the DLC Importer put in Scene/Scene2: listed under PSP DLC Maps
            string devDir = Directory.Exists(Path.Combine(here, "..", "dev")) && !File.Exists(Path.Combine(here, "Missions.json")) ? Path.Combine(here, "..", "dev") : here;
            if (!File.Exists(Path.Combine(devDir, "Missions.json")) && Directory.Exists(Path.Combine(Path.GetDirectoryName(data.TrimEnd('\\')) ?? "", "dev"))) devDir = here;
            var notes = MissionData.LoadReference(devDir);
            music.Items.Add("(the map's own)");
            foreach (var m in MissionData.Music) music.Items.Add(m.Track + "  " + m.Name);
            foreach (var c in MissionData.Counters) counterPick.Items.Add(c.Number + "  " + c.Name + (c.Place.Length > 0 ? "  (" + c.Place + ")" : ""));
            foreach (var l in MissionData.Lobbies) lobbyPick.Items.Add(l.Id + "  " + l.Name);
            if (lobbyPick.Items.Count > 0) lobbyPick.SelectedIndex = 0;
            SetupGrids();
            FillMaps();
            MissionData.ReadServerSettings();
            try { imported = MissionData.LoadImported(); mongoOk = true; }
            catch (Exception e) { notes.Add("MongoDB (" + MissionData.MongoHost + ":" + MissionData.MongoPort + ") didn't answer, so missions can't be saved yet: " + e.Message); }
            FillMissions();
            Say((mongoOk ? "MongoDB " + MissionData.MongoDb + "-Missions: " + imported.Count + " imported missions. " : "") + mapFiles.Count + " maps. " + string.Join(" ", notes));
            var first = (Shot != null && ShotMission != null ? AllMissions().FirstOrDefault(m => m.Name == ShotMission) : null) ?? AllMissions().FirstOrDefault();
            if (first != null) missions.SelectedItem = first;
            if (Shot != null)
            {
                if (current != null && ShotBlock >= 1 && ShotBlock <= current.Blocks.Count) { blocks.SelectedIndex = ShotBlock - 1; }
                tabs.SelectedIndex = Math.Min(ShotTab, tabs.TabCount - 1);
                if (ShotTab == 2 && current != null && current.Enemies.Any(g => g.Block == Block)) Select(current.Enemies.First(g => g.Block == Block));     // a group's settings and enemies showing
                // dev pictures only, nothing saved: MI_SHOT_FENCE draws a sample laser fence across the way to the block's first door;
                // MI_SHOT_MAP=<text> searches the map list and opens the first PSP DLC map it finds
                if (Environment.GetEnvironmentVariable("MI_SHOT_FENCE") != null && current != null && current.Blocks.Count > 0)
                {
                    var bl = current.Blocks[Block - 1];
                    var dr = current.Doors.Where(o => o.Block == Block && o.Kind != "start" && o.Kind != "back").OrderBy(o => (o.X - bl.X) * (o.X - bl.X) + (o.Z - bl.Z) * (o.Z - bl.Z)).FirstOrDefault();
                    if (dr != null)
                    {
                        float dx = dr.X - bl.X, dz = dr.Z - bl.Z, l = (float)Math.Sqrt(dx * dx + dz * dz); dx /= l; dz /= l;
                        float cxm = dr.X - dx * 60, czm = dr.Z - dz * 60;
                        AddFence(cxm - dz * 45, bl.Y, czm + dx * 45, cxm + dz * 45, bl.Y, czm - dx * 45);
                    }
                }
                string lobbyShot = Environment.GetEnvironmentVariable("MI_SHOT_LOBBY");      // the Lobby editor on that lobby (a place id)
                if (lobbyShot != null) { SetMode(true); var li = LobbyData.Lobbies.FindIndex(l => l.Id == lobbyShot); if (li >= 0) lobbyList.SelectedIndex = li; }
                string mapShot = Environment.GetEnvironmentVariable("MI_SHOT_MAP");
                if (mapShot != null)
                {
                    search.Text = mapShot;
                    var hit = maps.Nodes.Count > 1 ? maps.Nodes[1].Nodes.Cast<TreeNode>().FirstOrDefault() : null;
                    if (hit != null) maps.SelectedNode = hit;
                }
                Application.DoEvents();
                sky.Fit();
                Application.DoEvents();
                using (var bmp = new Bitmap(Width, Height)) { DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height)); bmp.Save(Shot); }
                Close();
            }
        }

        internal static string FindData(string given, string here)
        {
            var roots = new List<string>();
            if (!string.IsNullOrEmpty(given)) roots.Add(given);
            var dir = new DirectoryInfo(here);
            if (dir.Parent != null) roots.Add(dir.Parent.FullName);
            roots.Add(@"E:\Emulators\Xbox 360\Xenia PSU Private EMU");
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

        void SetupGrids()
        {
            ranks.AllowUserToAddRows = ranks.AllowUserToDeleteRows = false;
            ranks.AutoGenerateColumns = true;
            var enemyCol = new DataGridViewComboBoxColumn { HeaderText = "Enemy", DataPropertyName = "Enemy", Name = "Enemy", FlatStyle = FlatStyle.Flat };
            foreach (var e in MissionData.Enemies) enemyCol.Items.Add(e.Id);
            kinds.Columns.Add(enemyCol);
            kinds.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Count", Name = "Count", FillWeight = 30 });
            DataGridViewComboBoxColumn ItemCol() { var c = new DataGridViewComboBoxColumn { HeaderText = "Item", Name = "Item", FillWeight = 220, FlatStyle = FlatStyle.Flat, DisplayStyleForCurrentCellOnly = true };
                foreach (var i in MissionData.Items) c.Items.Add(i.Code + "  " + i.Name); return c; }
            drops.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "Kind", Name = "Kind", FillWeight = 50, Items = { "enemy", "box" }, FlatStyle = FlatStyle.Flat });
            var from = new DataGridViewComboBoxColumn { HeaderText = "From", Name = "From", FillWeight = 80, FlatStyle = FlatStyle.Flat };
            from.Items.Add("*"); from.Items.Add("0"); from.Items.Add("1");
            foreach (var e in MissionData.Enemies) from.Items.Add(e.Id);
            drops.Columns.Add(from);
            drops.Columns.Add(ItemCol());
            drops.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "%", Name = "Percent", FillWeight = 30 });
            drops.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Amount", Name = "Amount", FillWeight = 35, ToolTipText = "How many land (for Meseta, how much)" });
            drops.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Up to", Name = "AmountMax", FillWeight = 35, ToolTipText = "A number above Amount: each drop is a random amount from Amount up to this (a pile of Meseta). Empty or 0 = always Amount." });
            var rk = new DataGridViewComboBoxColumn { HeaderText = "Rank", Name = "Rank", FillWeight = 40, FlatStyle = FlatStyle.Flat };
            rk.Items.Add("All"); foreach (var r in MissionData.Ranks) rk.Items.Add(r);
            drops.Columns.Add(rk);
            var rk2 = new DataGridViewComboBoxColumn { HeaderText = "Rank", Name = "Rank", FillWeight = 40, FlatStyle = FlatStyle.Flat };
            foreach (var r in MissionData.Ranks) rk2.Items.Add(r);
            rewards.Columns.Add(rk2);
            rewards.Columns.Add(ItemCol());
            foreach (var g in new[] { drops, rewards, kinds }) g.DataError += (s, e) => e.ThrowException = false;
        }

        // ---------------- maps ----------------

        /// <summary>
        /// The map list in two folders (creator 2026-11-15): "PSU Demo Base Game", the beta's own maps (DATA\Scene, Scene2), and "PSP DLC Maps",
        /// the Phantasy Star Portable maps the DLC Importer brought into DATA\DLC-PSP. A search opens both folders on what it finds.
        /// </summary>
        void FillMaps()
        {
            string q = search.Text.Trim().ToLowerInvariant();
            string keep = (maps.SelectedNode?.Tag as MapItem)?.Path;
            var open = maps.Nodes.Cast<TreeNode>().Where(n => n.IsExpanded).Select(n => n.Text).ToList();
            maps.BeginUpdate();
            maps.Nodes.Clear();
            var game = new TreeNode(BaseFolder);
            foreach (var m in mapFiles)
            {
                string code = m.File.Substring(6, 2), label = m.File.Replace("xf_sn_", "").Replace("_00", "") + "  " + (MissionData.MapNames.TryGetValue(m.File, out var n) ? n : AreaName(code));
                if (q.Length > 0 && !label.ToLowerInvariant().Contains(q)) continue;
                game.Nodes.Add(new TreeNode(label) { Tag = new MapItem { Path = m.Path, File = m.File, Text = label } });
            }
            var psp = new TreeNode(PspFolder);
            foreach (var m in pspMaps)
            {
                bool inGame = pspInstalled.TryGetValue(m.Rel, out var inst);
                string label = inGame ? inst.Name.Replace("xf_sn_", "").Replace("_00", "") + "  " + m.Label : m.Label + "  (" + Path.GetFileNameWithoutExtension(m.File) + ", not in the game's map folder)";
                if (q.Length > 0 && !label.ToLowerInvariant().Contains(q)) continue;
                psp.Nodes.Add(new TreeNode(label) { Tag = inGame ? new MapItem { Path = inst.Path, File = inst.Name, Text = label, Psp = true, InGame = true, Area = m.Area }
                    : new MapItem { Path = m.Path, File = Path.GetFileNameWithoutExtension(m.File), Text = label, Psp = true, Area = m.Area } });
            }
            game.Text = BaseFolder + " (" + game.Nodes.Count + ")";
            psp.Text = PspFolder + " (" + psp.Nodes.Count + ")";
            maps.Nodes.Add(game);
            maps.Nodes.Add(psp);
            foreach (TreeNode f in maps.Nodes)
            {
                if (q.Length > 0 || open.Any(o => o.StartsWith(f.Text.Substring(0, f.Text.IndexOf(" (")))) || open.Count == 0 && f == game) f.Expand();
                foreach (TreeNode c in f.Nodes) if (keep != null && ((MapItem)c.Tag).Path == keep) maps.SelectedNode = c;
            }
            maps.EndUpdate();
        }

        const string BaseFolder = "PSU Demo Base Game", PspFolder = "PSP DLC Maps";
        List<PspMaps.Entry> pspMaps = new List<PspMaps.Entry>();
        Dictionary<string, PspMaps.Installed> pspInstalled = new Dictionary<string, PspMaps.Installed>();
        string dataDir;

        /// <summary>The chosen mission as a .psumission file (MissionFile.cs): no MongoDB needed, for sharing with a server's host.</summary>
        void ExportMission()
        {
            if (current == null) { Say("Pick a mission or press New mission first."); return; }
            Validate();
            foreach (var g in new[] { ranks, kinds, drops, rewards }) g.EndEdit();
            ReadKinds(); ReadDrops();
            string safe = new string(current.Name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch).ToArray());
            using (var d = new SaveFileDialog { Title = "Export mission", FileName = safe + MissionFile.Extension, Filter = "Mission files (*" + MissionFile.Extension + ")|*" + MissionFile.Extension,
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    MissionFile.Export(current, d.FileName, dataDir, pspInstalled, Application.ProductVersion);
                    Say("Exported " + current.Name + " to " + d.FileName + ". Send it to the server's host: they press Import mission, then Save to MongoDB.");
                }
                catch (Exception e) { MessageBox.Show(this, "The mission couldn't be written: " + e.Message, "Export mission"); }
            }
        }

        /// <summary>A .psumission file into the list (unsaved): Save to MongoDB puts it on this server.</summary>
        void ImportMission()
        {
            using (var d = new OpenFileDialog { Title = "Import mission", Filter = "Mission files (*" + MissionFile.Extension + ")|*" + MissionFile.Extension + "|All files (*.*)|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                Mission m; List<string> notes;
                try { m = MissionFile.Import(d.FileName, dataDir, pspInstalled, out notes); }
                catch (Exception e) { MessageBox.Show(this, "That file couldn't be read as a mission: " + e.Message, "Import mission"); return; }
                bool own = MissionData.BuiltIn.Any(b => b.Name == m.Name);
                if (!own && AllMissions().Any(x => x.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    var r = MessageBox.Show(this, "There is already a mission called \"" + m.Name + "\" here.\n\nYes: import it as \"" + m.Name + " (imported)\".\nNo: import it under the same name (saving then asks to replace the one here).",
                        "Import mission", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                    if (r == DialogResult.Cancel) return;
                    if (r == DialogResult.Yes) m.Name = m.Name + " (imported)";
                }
                m.ServerOwn = own; m.Changed = false;
                if (!own && (m.Quest == 0 || imported.Any(x => x.Quest == m.Quest) || MissionData.UsedQuests.Contains(m.Quest))) m.Quest = MissionData.NextQuest(imported);
                MissionData.NumberBoxes(m);
                imported.Add(m);
                FillMissions();
                missions.SelectedItem = m;
                string text = "Imported " + m.Name + " (" + m.Blocks.Count + " blocks, " + m.Enemies.Count + " enemy groups, " + m.Boxes.Count + " boxes).";
                if (notes.Count > 0) text += "\n\n" + string.Join("\n\n", notes);
                if (MessageBox.Show(this, text + "\n\nSave it to MongoDB now, so the server plays it?", "Import mission", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) Save();
                else Say("Imported " + m.Name + ". It isn't saved yet: press Save to MongoDB when it's ready.");
            }
        }

        /// <summary>A map in the list. Psp: a PSP DLC map; InGame: the DLC Importer put it in the game's map folder (xf_sn_&lt;area&gt;&lt;number&gt;_00), so it can be a block.</summary>
        sealed class MapItem { public string Path, File, Text, Area; public bool Psp, InGame; public override string ToString() => Text; }

        static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        static string AreaName(string code)
        {
            switch (code)
            {
                case "cg": return "Guardians Colony"; case "cx": return "Parum city"; case "cy": return "Neudaiz city"; case "cm": return "rooms";
                case "sn": return "corridors (Linear Line)"; case "sf": return "Raffon Meadow fields"; case "sk": return "Neudaiz forest"; case "sr": return "relics";
                case "bs": return "boss arena"; default: return "area " + code;
            }
        }

        MapData MapFor(string file)
        {
            var hit = mapFiles.FirstOrDefault(m => m.File == file);
            if (hit.Path == null)
            {
                var inGame = pspInstalled.Values.FirstOrDefault(v => v.Name == file);
                if (inGame != null) return MapData.Load(inGame.Path);
                var psp = pspMaps.FirstOrDefault(m => Path.GetFileNameWithoutExtension(m.File) == file);
                return psp == null ? null : MapData.Load(psp.Path);
            }
            return MapData.Load(hit.Path);
        }

        void PreviewMap()
        {
            if (!(maps.SelectedNode?.Tag is MapItem mi)) { mapInfo.Text = ""; return; }
            var md = MapData.Load(mi.Path);
            mapInfo.Text = mi.File + ": " + (md.Problem.Length > 0 ? md.Problem : md.Tris.Count + " floor and wall pieces, " + md.Route.Count + " route points") + "\nObjects it has: " + md.ObjectNote() +
                "\nPlayer spawn: " + (MissionData.MapSpawns.TryGetValue(mi.File, out var sp) ? "found (" + sp.Name + " uses " + sp.X.ToString("0") + ", " + sp.Y.ToString("0") + ", " + sp.Z.ToString("0") + ")" : "not found in the map file");
            if (current == null || current.Blocks.Count == 0 || tabs.SelectedIndex != 1)
            {
                sky.Map = md; sky.BlockNumber = -1; sky.Fit();
            }
        }

        // ---------------- missions ----------------

        /// <summary>The imported missions, then the server's own (each as its saved version when it has one).</summary>
        IEnumerable<Mission> AllMissions() => imported.Concat(MissionData.BuiltIn.Where(b => !imported.Any(i => i.ServerOwn && i.Name == b.Name)));

        void FillMissions()
        {
            filling = true;
            var keep = current;
            missions.Items.Clear();
            foreach (var m in AllMissions()) missions.Items.Add(m);
            if (keep != null && missions.Items.Contains(keep)) missions.SelectedItem = keep;
            filling = false;
        }

        void NewMission()
        {
            var m = new Mission { Name = "New Mission " + (imported.Count + 1), Quest = MissionData.NextQuest(imported) };
            var like = MissionData.BuiltIn.FirstOrDefault(b => b.Name == "Unsafe Passage");
            foreach (var r in MissionData.Ranks)
            {
                var have = like?.Ranks.FirstOrDefault(x => x.Rank == r);
                m.Ranks.Add(have != null ? new RankRow { Rank = r, RequiredLevel = have.RequiredLevel, EnemyLevel = have.EnemyLevel, Reward = have.Reward, PartyMin = have.PartyMin, PartyMax = have.PartyMax, EnemyHpPercent = have.EnemyHpPercent, EnemyDamagePercent = have.EnemyDamagePercent, EnemyExpPercent = have.EnemyExpPercent } : RankRow.For(r));
            }
            if (MissionData.Counters.Count > 0) m.Counter = MissionData.Counters[0].Number;
            m.FinishTo = m.CancelTo = MissionData.Counters.FirstOrDefault().Place is string p && p.Length > 0 ? p : "colony-4";
            imported.Add(m);
            FillMissions();
            missions.SelectedItem = m;
            Say("New mission: add its blocks from the map list, then place its spawn, enemies, boxes and doors.");
        }

        void CopyMission()
        {
            if (current == null) return;
            var m = MissionData.Copy(current, current.Name + " (copy)");
            m.Quest = MissionData.NextQuest(imported);
            imported.Add(m);
            FillMissions();
            missions.SelectedItem = m;
            Say("Copied. Give it a new name; it saves as a mission of its own (the original is not changed).");
        }

        void Open(Mission m)
        {
            current = m;
            if (m == null) return;
            missionGrid.SelectedObject = m;
            missionGrid.Enabled = true;
            FillRanks();
            RefreshBlocks();
            filling = true;
            useCounter.Checked = m.NewCounter.Use;
            counterGrid.SelectedObject = m.NewCounter;
            counterGrid.Enabled = m.NewCounter.Use;
            counterPick.SelectedIndex = MissionData.Counters.FindIndex(c => c.Number == m.Counter);
            filling = false;
            FillNpcs();
            FillDrops();
            if (m.Blocks.Count > 0) { blocks.SelectedIndex = 0; ShowBlock(1); }
            else { sky.Mission = m; sky.Map = null; sky.Invalidate(); }
            var off = FloorNotes(false);
            if (off.Count > 0) Say(off.Count + " things in " + m.Name + " stand off the floor players walk on (first: " + off[0] + "). Save offers to put them on the floor.");
            else if (m.ServerOwn) Say(m.Name + " is one of the server's own missions" + (m.Changed ? ", as your saved version" : "") + ". Change it and Save: the server plays your version in place of its own from its next start. Restore server's original puts its own back.");
        }

        void FillRanks()
        {
            if (current == null) return;
            int top = Array.IndexOf(MissionData.Ranks, current.MaxRank);
            foreach (var r in MissionData.Ranks.Take(top + 1)) if (!current.Ranks.Any(x => x.Rank == r)) current.Ranks.Add(RankRow.For(r));
            current.Ranks = current.Ranks.OrderBy(r => Array.IndexOf(MissionData.Ranks, r.Rank)).ToList();
            ranks.DataSource = new BindingList<RankRow>(current.Ranks.Where(r => Array.IndexOf(MissionData.Ranks, r.Rank) <= top).ToList());
            ranks.ReadOnly = false;
        }

        // ---------------- blocks ----------------

        void RefreshBlocks()
        {
            filling = true;
            int keep = blocks.SelectedIndex;
            blocks.Items.Clear();
            if (current != null) for (int i = 0; i < current.Blocks.Count; i++) blocks.Items.Add((i + 1) + ".  " + current.Blocks[i]);
            if (keep >= 0 && keep < blocks.Items.Count) blocks.SelectedIndex = keep;
            filling = false;
        }

        void AddBlock()
        {
            if (current == null) NewMission();
            if (!(maps.SelectedNode?.Tag is MapItem mi)) return;
            if (mi.Psp && !mi.InGame) { Say("This PSP map isn't in the game's map folder yet: run the DLC Importer (dev folder) once, and it puts every PSP map there."); return; }
            var b = new Block { Map = mi.File, Title = "Block " + (current.Blocks.Count + 1) };
            if (MissionData.MapSpawns.TryGetValue(mi.File, out var sp)) { b.X = sp.X; b.Y = sp.Y; b.Z = sp.Z; b.Facing = sp.Facing; b.SpawnFrom = "found: " + sp.Name + " starts players here"; }
            else b.SpawnFrom = "not found in the map file: click Player spawn, then the map";
            var prev = current.Blocks.LastOrDefault();
            if (prev != null) b.Music = prev.Music;
            if (string.IsNullOrEmpty(current.Location)) current.Location = MissionData.MapNames.TryGetValue(mi.File, out var n) ? n : mi.Psp ? Capital(PspMaps.AreaName(mi.Area ?? "") ?? "PSP area") : AreaName(mi.File.Substring(6, 2));
            current.Blocks.Add(b);
            RefreshBlocks();
            blocks.SelectedIndex = current.Blocks.Count - 1;
            tabs.SelectedIndex = 1;
            ShowBlock(current.Blocks.Count);
            Say("Block " + current.Blocks.Count + " is " + mi.File + ". Player spawn: " + b.SpawnFrom + ".");
        }

        void MoveBlock(int by)
        {
            int i = blocks.SelectedIndex, j = i + by;
            if (current == null || i < 0 || j < 0 || j >= current.Blocks.Count) return;
            var b = current.Blocks[i]; current.Blocks[i] = current.Blocks[j]; current.Blocks[j] = b;
            foreach (var p in current.Enemies.Cast<Placed>().Concat(current.Boxes).Concat(current.Doors)) p.Block = p.Block == i + 1 ? j + 1 : p.Block == j + 1 ? i + 1 : p.Block;
            RefreshBlocks();
            blocks.SelectedIndex = j;
        }

        void RemoveBlock()
        {
            int i = blocks.SelectedIndex;
            if (current == null || i < 0) return;
            if (MessageBox.Show(this, "Remove block " + (i + 1) + " and everything placed in it?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            current.Blocks.RemoveAt(i);
            current.Enemies.RemoveAll(p => p.Block == i + 1); current.Boxes.RemoveAll(p => p.Block == i + 1); current.Doors.RemoveAll(p => p.Block == i + 1);
            foreach (var p in current.Enemies.Cast<Placed>().Concat(current.Boxes).Concat(current.Doors)) if (p.Block > i + 1) p.Block--;
            RefreshBlocks();
            ShowBlock(Math.Min(i + 1, current.Blocks.Count));
        }

        void ShowBlock(int n)
        {
            if (current == null || n < 1 || n > current.Blocks.Count) return;
            var b = current.Blocks[n - 1];
            blockGrid.SelectedObject = b;
            blockGrid.Enabled = true;
            filling = true;
            int at = MissionData.Music.FindIndex(m => m.Track == b.Music);
            music.SelectedIndex = at < 0 ? 0 : at + 1;
            filling = false;
            var md = MapFor(b.Map);
            sky.Mission = current; sky.Map = md; sky.BlockNumber = n; sky.Selected = null;
            sky.Fit();
            FillThings();
        }

        int Block => Math.Max(1, blocks.SelectedIndex + 1);

        // ---------------- things in a block ----------------

        void FillThings()
        {
            if (current == null) return;
            filling = true;
            var keep = things.SelectedItem;
            things.Items.Clear();
            foreach (var t in current.Enemies.Where(x => x.Block == Block)) things.Items.Add(t);
            foreach (var t in current.Boxes.Where(x => x.Block == Block)) things.Items.Add(t);
            foreach (var t in current.Doors.Where(x => x.Block == Block)) things.Items.Add(t);
            foreach (var t in current.Keys.Where(x => x.Block == Block)) things.Items.Add(t);
            foreach (var t in current.Fences.Where(x => x.Block == Block)) { things.Items.Add(t); things.Items.Add(t.Terminal); }
            foreach (var t in current.Things.Where(x => x.Block == Block)) things.Items.Add(t);
            if (keep != null && things.Items.Contains(keep)) things.SelectedItem = keep;
            filling = false;
        }

        void Select(object o)
        {
            sky.Selected = o;
            sky.Invalidate();
            if (o is Block b) { tabs.SelectedIndex = 1; blockGrid.SelectedObject = b; return; }
            if (o is NewCounter) { tabs.SelectedIndex = 4; return; }
            if (o is Npc n) { tabs.SelectedIndex = 4; npcs.SelectedItem = n; return; }
            if (o == null) return;
            tabs.SelectedIndex = 2;
            var shown = o is FenceEnd fe ? fe.Fence : o;          // post B: its fence's settings
            filling = true; things.SelectedItem = shown; filling = false;
            MapData.Shown = MapFor(current.Blocks[Math.Max(0, Math.Min(current.Blocks.Count, (shown as Placed)?.Block ?? Block) - 1)].Map);       // its pick-lists are that map's own models
            thingGrid.SelectedObject = shown;
            thingGrid.Enabled = true;
            FillKinds(o as EnemyGroup);
        }

        void FillKinds(EnemyGroup g)
        {
            filling = true;
            kinds.Rows.Clear();
            kinds.Enabled = g != null;
            sequencing.Enabled = g != null;
            sequencing.Checked = g?.Sequencing ?? false;
            if (g != null) foreach (var k in g.Enemies) kinds.Rows.Add(MissionData.Enemies.Any(e => e.Id == k.Enemy) ? k.Enemy : null, k.Count);
            filling = false;
        }

        void ReadKinds()
        {
            if (filling || !(thingGrid.SelectedObject is EnemyGroup g)) return;
            g.Enemies = kinds.Rows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow && r.Cells[0].Value != null)
                .Select(r => new EnemyKind { Enemy = (string)r.Cells[0].Value, Count = int.TryParse(Convert.ToString(r.Cells[1].Value), out int c) ? Math.Max(1, c) : 1 }).ToList();
            thingGrid.Refresh(); FillThings(); sky.Invalidate();
        }

        string NextId(string stem, IEnumerable<string> have)
        {
            var set = new HashSet<string>(have);
            for (int i = 1; ; i++) if (!set.Contains(stem + i)) return stem + i;
        }

        /// <summary>
        /// The Laser fence tool (creator 2026-11-15): a fence from where the drag started to where it ended, and its terminal beside the middle of it on
        /// the side the block's player spawn is (where players come from), facing the fence. It opens with the first key of this block no other fence
        /// or door uses, or key 0.
        /// </summary>
        void AddFence(float ax, float ay, float az, float bx, float by, float bz)
        {
            if (current == null || current.Blocks.Count == 0 || sky.BlockNumber <= 0) { Say("Pick a block of the mission first (Blocks tab)."); return; }
            float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            if (len < 10) { Say("Press where the laser fence starts, drag to where it ends and let go."); return; }
            var md = CurrentMap();
            // creator 2026-11-23: each map's own fence (Neudaiz's Mizuraki maps: posts 3-5, walls 0, 1, 3, terminal 1), read from its objects (MapData.Things)
            var posts = md?.ModelsOf("fence") ?? new List<int>(); var walls = md?.ModelsOf("wall") ?? new List<int>(); var terminals = md?.ModelsOf("terminal") ?? new List<int>();
            bool known = md != null && md.Things.Count > 0;
            if (known && (posts.Count == 0 || walls.Count == 0 || terminals.Count == 0))
            {
                Say("This map has no laser fence and terminal of its own (" + md.File + "): Map > This map's objects shows what it has.");
                return;
            }
            if (!known && md != null && md.ObjRows.Count > 0 && !(md.ObjRows.Contains(800) && md.ObjRows.Contains(850) && md.ObjRows.Contains(700)))
            {
                Say("This map has no laser fence and terminal of its own (" + md.File + "). The Linear Line corridor maps (sn...) have them: use one of those for a block with a laser fence.");
                return;
            }
            if (current.Fences.Count(f => f.Block == Block) >= 16) { Say("At most 16 laser fences a block."); return; }
            var b = current.Blocks[Block - 1];
            float mx = (ax + bx) / 2, mz = (az + bz) / 2, nx = -(bz - az) / len, nz = (bx - ax) / len;
            if ((b.X - mx) * nx + (b.Z - mz) * nz < 0) { nx = -nx; nz = -nz; }        // the spawn's side
            float tx = mx + nx * 40, tz = mz + nz * 40;
            int key = Enumerable.Range(0, 3).FirstOrDefault(n => !current.Fences.Any(f => f.Block == Block && f.OpensWithKey == n) && !current.Doors.Any(d => d.Block == Block && d.OpensWithKey == n));
            var fs = new FenceSpot { Id = NextId("b" + Block + "-fence-", current.Fences.Select(o => o.Id)), Block = Block, X = ax, Y = ay, Z = az, EndX = bx, EndY = by, EndZ = bz, OpensWithKey = key,
                Model = known ? posts[0] : 0, Wall = known ? walls[0] : 0 };
            fs.Terminal.Model = known ? terminals[0] : 0;
            fs.Terminal.Block = Block; fs.Terminal.X = tx; fs.Terminal.Z = tz; fs.Terminal.Y = md?.Ground(tx, tz, ay) ?? ay;
            fs.Terminal.Facing = (float)(Math.Atan2(mx - tx, mz - tz) * 180 / Math.PI);
            current.Fences.Add(fs);
            FillThings(); Select(fs);
            bool hasKey = current.Keys.Any(k => k.Block == Block && k.Number == key);
            Say(fs.Label + " placed (" + len.ToString("0") + " long), its terminal beside it. Drag the terminal or post B with Select / move. " +
                (hasKey ? "Key " + key + " of this block opens it." : "Now place key " + key + " with Key: a player who takes it opens the fence at the terminal."));
        }

        void PlaceAt(float x, float y, float z)
        {
            if (lobbyMode) { PlaceInLobby(x, y, z); return; }
            if (current == null) return;
            string tool = sky.Tool;
            if (sky.BlockNumber <= 0 && tool != "counter" && tool != "npc") { Say("Pick a block of the mission first (Blocks tab)."); return; }
            if (sky.BlockNumber > 0 && (tool == "counter" || tool == "npc")) { Say("Counters and NPCs stand in a lobby: pick one on the Counter tab and press Show this lobby."); return; }
            Placed made = null;
            switch (tool)
            {
                case "spawn":
                    var b = current.Blocks[Block - 1];
                    b.X = x; b.Y = y; b.Z = z; b.SpawnFrom = "set on the sky view";
                    blockGrid.Refresh(); sky.Invalidate();
                    Say("Block " + Block + "'s player spawn is at " + x.ToString("0") + ", " + y.ToString("0") + ", " + z.ToString("0") + ".");
                    return;
                case "enemies":
                    var first = MissionData.Enemies.FirstOrDefault().Id ?? "pannon";
                    made = new EnemyGroup { Id = NextId("b" + Block + "-fight-", current.Enemies.Select(e => e.Id)), Wake = (float)wake.Value, Walk = (float)walk.Value,
                        Enemies = new List<EnemyKind> { new EnemyKind { Enemy = first, Count = 3 } } };
                    current.Enemies.Add((EnemyGroup)made);
                    break;
                case "box":
                    var models = MissionData.BoxModels(current.Blocks[Block - 1].Map);
                    var inBlock = current.Boxes.Where(o => o.Block == Block).ToList();
                    made = new BoxSpot { Id = NextId("b" + Block + "-box-", current.Boxes.Select(o => o.Id)), Model = models.FirstOrDefault(mm => mm != 0 && mm < 30), Slot = NextSlot(inBlock),
                        DropType = inBlock.Count % 2 };
                    current.Boxes.Add((BoxSpot)made);
                    break;
                case "debris":
                    if (!MissionData.BoxModels(current.Blocks[Block - 1].Map).Contains(0)) { Say("This map has no debris (rubble) model: its boxes are " + string.Join(", ", MissionData.BoxModels(current.Blocks[Block - 1].Map).Select(MissionData.BoxModelName)) + "."); return; }
                    var here = current.Boxes.Where(o => o.Block == Block).ToList();
                    made = new BoxSpot { Id = NextId("b" + Block + "-debris-", current.Boxes.Select(o => o.Id)), Model = 0, Hits = 1, Slot = NextSlot(here) };
                    current.Boxes.Add((BoxSpot)made);
                    break;
                case "thing": case "checkpoint": case "heal": case "pp":
                    {
                        // creator 2026-11-23/24: the block map's own checkpoints, healing pads, PP refills (each its own button) and scenery (sheets/map_objects.json tool 'object')
                        var md = CurrentMap();
                        MapData.Shown = md;
                        string kind = tool == "thing" ? "scenery" : tool;
                        var k = PsuServer.Generated.Zones.MapObjectKinds.First(x => x.Id == kind);
                        var have = md?.ModelsOf(kind) ?? new List<int>();
                        if (have.Count == 0) { Say("This map has no " + k.Label.ToLowerInvariant() + " of its own" + (md != null && !md.Beta ? " (PSP maps aren't read)" : "") + ": Map > This map's objects shows what it has."); return; }
                        var last = current.Things.LastOrDefault(o => o.Block == Block && o.Kind == kind);
                        int model = last != null && have.Contains(last.Model) ? last.Model : have[0];
                        var t = new ThingSpot { Id = NextId("b" + Block + "-" + kind + "-", current.Things.Select(o => o.Id)), Kind = kind, Model = model };
                        current.Things.Add(t);
                        made = t;
                        Say(t.Label + " placed: this map's own " + k.Label.ToLowerInvariant() + (have.Count > 1 ? " (its other looks are in Model on the right)" : "") + ".");
                    }
                    break;
                case "key":
                    {
                        int number = Enumerable.Range(0, 3).FirstOrDefault(n => !current.Keys.Any(o => o.Block == Block && o.Number == n));
                        var fight = current.Enemies.Where(o => o.Block == Block).OrderBy(o => (o.X - x) * (o.X - x) + (o.Z - z) * (o.Z - z)).FirstOrDefault();
                        var box = current.Boxes.Where(o => o.Block == Block).OrderBy(o => (o.X - x) * (o.X - x) + (o.Z - z) * (o.Z - z)).FirstOrDefault();
                        bool byBox = box != null && (box.X - x) * (box.X - x) + (box.Z - z) * (box.Z - z) < 40 * 40;
                        var k = new KeySpot { Id = NextId("b" + Block + "-key-", current.Keys.Select(o => o.Id)), Number = number,
                            Appears = byBox ? KeyAppears.WhenItsBoxBreaks : fight != null ? KeyAppears.WhenItsFightIsDefeated : KeyAppears.FromTheStart, Fight = fight?.Id ?? "", Box = byBox ? box.Id : "" };
                        current.Keys.Add(k);
                        made = k;
                        Say(k.Label + " placed. Set when it shows on the right (after a fight, from the start, or from a box), and give a door of this block Opens with key " + number + ".");
                    }
                    break;
                case "next": case "back": case "start": case "end": case "door": case "warp":
                    made = new DoorSpot { Id = NextId("b" + Block + "-" + tool + "-", current.Doors.Select(o => o.Id)), Kind = tool,
                        Model = tool == "door" ? (CurrentMap()?.ModelsOf("door").DefaultIfEmpty(0).First() ?? 0) : 0 };      // the map's own door (Mizuraki: 4, sk0_door01)
                    current.Doors.Add((DoorSpot)made);
                    break;
                case "arrive":
                    if (sky.Selected is DoorSpot w && w.Kind == "warp" || sky.Selected is DoorSpot w2 && (w2.Kind == "next" || w2.Kind == "back"))
                    {
                        var d = (DoorSpot)sky.Selected;
                        d.ArriveX = x; d.ArriveY = y; d.ArriveZ = z;
                        thingGrid.Refresh(); sky.Invalidate();
                        Say(d.Id + " now sends players to " + x.ToString("0") + ", " + y.ToString("0") + ", " + z.ToString("0") + ".");
                    }
                    else Say("Select a warp pad first (Select / move, then click it), then Warp arrival and click where it sends players.");
                    return;
                case "counter":
                    current.NewCounter.Use = true; current.NewCounter.Place = sky.LobbyPlace; current.NewCounter.X = x; current.NewCounter.Y = y; current.NewCounter.Z = z;
                    filling = true; useCounter.Checked = true; filling = false; counterGrid.Enabled = true; counterGrid.Refresh(); sky.Invalidate();
                    Say("The counter's door stands at " + x.ToString("0") + ", " + y.ToString("0") + ", " + z.ToString("0") + " in " + sky.LobbyPlace + ". Set the way it faces on the Counter tab.");
                    return;
                case "npc":
                    var n = new Npc { Place = sky.LobbyPlace, Block = 0, X = x, Y = y, Z = z, Model = MissionData.NpcModels.FirstOrDefault().Model };
                    current.Npcs.Add(n);
                    FillNpcs(); npcs.SelectedItem = n; sky.Invalidate();
                    return;
            }
            if (made == null) return;
            made.Block = Block; made.X = x; made.Y = y; made.Z = z;
            FillThings();
            Select(made);
            if (!(made is KeySpot)) Say(made.Label + " placed in block " + Block + ".");
        }

        static int NextSlot(List<BoxSpot> inBlock)
        {
            var used = new HashSet<int>(inBlock.Select(b => b.Slot));
            for (int s = 768; s <= 1023; s++) if (!used.Contains(s)) return s;
            return 1023;
        }

        void DeleteSelected()
        {
            if (lobbyMode) { DeleteLobbyThing(); return; }
            if (current == null) return;
            switch (sky.Selected ?? things.SelectedItem)
            {
                case EnemyGroup g: current.Enemies.Remove(g); break;
                case BoxSpot b: current.Boxes.Remove(b); break;
                case DoorSpot d: current.Doors.Remove(d); break;
                case KeySpot k: current.Keys.Remove(k); break;
                case FenceSpot f: current.Fences.Remove(f); break;
                case TerminalSpot t: current.Fences.Remove(t.Fence); break;        // a fence and its terminal go together
                case FenceEnd fe: current.Fences.Remove(fe.Fence); break;
                case ThingSpot th: current.Things.Remove(th); break;
                case Npc n: current.Npcs.Remove(n); FillNpcs(); break;
                default: return;
            }
            sky.Selected = null; thingGrid.SelectedObject = null;
            FillThings(); sky.Invalidate();
        }

        MapData CurrentMap() => current == null || current.Blocks.Count == 0 ? null : MapFor(current.Blocks[Block - 1].Map);
        bool CanChange() { if (current == null || current.Blocks.Count == 0) return false; return true; }

        void AutoBoxes()
        {
            var md = CurrentMap();
            if (!CanChange() || md == null || md.Tris.Count == 0) return;
            int n = Auto.Boxes(current, Block, md).Count;
            FillThings(); sky.Invalidate();
            Say(n + " boxes placed on open ground by the enemy groups of block " + Block + ". Move or delete any you don't want.");
        }

        void AutoDoors()
        {
            var md = CurrentMap();
            if (!CanChange() || md == null) return;
            if (md.Route.Count == 0) { Say("This map has no walking routes to put doors on: place them by hand."); return; }
            var add = Auto.Doors(current, Block, md);
            FillThings(); sky.Invalidate();
            Say(add.Count == 0 ? "Block " + Block + " already has its doors." : add.Count + " doors placed at the ends of block " + Block + "'s routes (" + string.Join(", ", add.Select(a => a.Kind)) + "). Move them to the real doorways.");
        }

        void AutoFill()
        {
            var md = CurrentMap();
            if (!CanChange() || md == null) return;
            string said = Auto.FillBlock(current, Block, md, (float)wake.Value, (float)walk.Value);
            blockGrid.Refresh(); FillThings(); sky.Invalidate();
            Say("Auto-fill " + said + ". These are suggestions from the map's routes and floor: check them on the sky view.");
        }

        // ---------------- counter and NPCs ----------------

        void FillNpcs()
        {
            npcs.Items.Clear();
            if (current != null) foreach (var n in current.Npcs) npcs.Items.Add(n);
        }

        void ShowLobby()
        {
            if (current == null || lobbyPick.SelectedIndex < 0) return;
            var l = MissionData.Lobbies[lobbyPick.SelectedIndex];
            var file = MissionData.MapSpawns.FirstOrDefault(kv => kv.Value.Name == l.Name).Key;
            var md = file != null ? MapFor(file) : null;
            if (md == null) { Say("The map of " + l.Name + " wasn't found."); return; }
            sky.Mission = current; sky.Map = md; sky.BlockNumber = 0; sky.LobbyPlace = l.Id; sky.Fit();
            Say("Lobby " + l.Name + ": Place Counter or NPC, then click. Blocks tab takes you back to the mission's blocks.");
        }

        // ---------------- drops and rewards ----------------

        void FillDrops()
        {
            drops.Rows.Clear(); rewards.Rows.Clear();
            if (current == null) return;
            string ItemText(string code) { var i = MissionData.Items.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase)); return i.Code == null ? null : i.Code + "  " + i.Name; }
            foreach (var d in current.Drops) drops.Rows.Add(d.Kind, d.From, ItemText(d.Item), d.Percent, d.Amount, d.AmountMax > 0 ? (object)d.AmountMax : null, d.Rank);
            foreach (var r in current.Rewards) rewards.Rows.Add(r.Rank, ItemText(r.Item));
            drops.ReadOnly = rewards.ReadOnly = false;
        }

        void ReadDrops()
        {
            if (current == null) return;
            (string Code, string Name) Item(object v) { var s = Convert.ToString(v) ?? ""; int sp = s.IndexOf("  "); return sp < 0 ? (s, s) : (s.Substring(0, sp), s.Substring(sp + 2)); }
            current.Drops = drops.Rows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow && r.Cells["Item"].Value != null).Select(r =>
            {
                var it = Item(r.Cells["Item"].Value);
                return new DropRow { Kind = Convert.ToString(r.Cells["Kind"].Value ?? "enemy"), From = Convert.ToString(r.Cells["From"].Value ?? "*"), Item = it.Code, Name = it.Name,
                    Percent = double.TryParse(Convert.ToString(r.Cells["Percent"].Value), out double p) ? p : 10, Amount = int.TryParse(Convert.ToString(r.Cells["Amount"].Value), out int a) ? a : 1,
                    AmountMax = int.TryParse(Convert.ToString(r.Cells["AmountMax"].Value), out int am) ? am : 0,
                    Rank = Convert.ToString(r.Cells["Rank"].Value ?? "All") };
            }).ToList();
            current.Rewards = rewards.Rows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow && r.Cells[1].Value != null).Select(r =>
            {
                var it = Item(r.Cells[1].Value);
                return new RewardRow { Rank = Convert.ToString(r.Cells[0].Value ?? "C"), Item = it.Code, Name = it.Name };
            }).ToList();
        }

        // ---------------- check, save, delete ----------------

        /// <summary>Boxes, doors, fences and terminals asking for a model their block's beta map doesn't carry (it would show nothing there).</summary>
        List<string> ModelNotes()
        {
            var notes = new List<string>();
            if (current == null) return notes;
            MapData MapOf(int block) => block >= 1 && block <= current.Blocks.Count ? MapFor(current.Blocks[block - 1].Map) : null;
            void Need(string what, int block, string kind, int model)
            {
                var md = MapOf(block);
                if (md == null || md.Things.Count == 0) return;
                var have = md.ModelsOf(kind);
                if (!have.Contains(model))
                    notes.Add(what + " in block " + block + " uses " + kind + " model " + model + ", which " + md.File + " doesn't have: it would show nothing. This map has " + (have.Count == 0 ? "none" : string.Join(", ", have.Select(n => n + " (" + md.NameOf(kind, n) + ")"))) + ".");
            }
            foreach (var b in current.Boxes) Need("Box " + b.Id, b.Block, "box", b.Model);
            foreach (var d in current.Doors.Where(d => d.Kind == "door")) Need("Door " + d.Id, d.Block, "door", d.Model);
            foreach (var t in current.Things) Need("Map object " + t.Id, t.Block, t.Kind, t.Model);
            foreach (var f in current.Fences) { Need("Laser fence " + f.Id, f.Block, "fence", f.Model); Need("Laser fence " + f.Id + "'s wall", f.Block, "wall", f.Wall); Need("Laser fence " + f.Id + "'s terminal", f.Block, "terminal", f.Terminal.Model); }
            return notes;
        }

        /// <summary>
        /// Map > This map's objects (creator 2026-11-23): what the shown block's beta map carries ready to place, from its own object list (MapData.Things,
        /// grouped by sheets/map_objects.json): the number to give a box, door, fence, wall or terminal, its model, its row in the map's list.
        /// </summary>
        void ShowMapObjects()
        {
            var md = lobbyMode ? null : CurrentMap();
            if (md == null) { Say("Pick a mission and a block first (Blocks tab): this lists the objects of that block's map."); return; }
            if (!md.Beta) { Say(md.File + " is a PSP map: this list reads the beta's own map files only."); return; }
            if (md.Things.Count == 0) { Say(md.File + " carries no objects of its own."); return; }
            var f = new Form { Text = "Objects in " + md.File + " (block " + Block + ")", Width = 820, Height = 640, StartPosition = FormStartPosition.CenterParent, Font = Font };
            var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true };
            list.Columns.Add("Kind", 210); list.Columns.Add("Number to use", 110); list.Columns.Add("Model", 330); list.Columns.Add("Row", 70);
            foreach (var t in md.Things.OrderBy(t => t.Row))
            {
                var k = MapData.KindOf(t.Row);
                string use = k == null || k.ModelBase < 0 ? "(the server places it)" : (t.Row - k.ModelBase) + (k.Tool == "object" ? "   (" + (k.Id == "scenery" ? "Scenery" : k.Label) + " tool)" : k.Tool == "fence" ? "   (Laser fence tool)" : k.Tool == "door" ? "   (Door tool)" : k.Tool == "box" ? "   (Box tool)" : "");
                var item = new ListViewItem(new[] { k?.Label ?? "Other", use, t.Name == "" ? "(no model of its own)" : t.Name, t.Row.ToString() });
                if (k == null || k.ModelBase < 0) item.ForeColor = SystemColors.GrayText;
                list.Items.Add(item);
            }
            var note = new Label { Dock = DockStyle.Top, Height = 54, Padding = new Padding(6),
                Text = "What this map carries ready to place. \"Number to use\" is what that object's Model takes, and the tool that places it: Box, Door, Laser fence (posts, walls, terminal) or " +
                       "Checkpoint, Healing pad, PP refill or Scenery. Grey rows are placed by the server itself (warps, save point) or not placeable yet (switches, cannons and traps)." };
            f.Controls.Add(list); f.Controls.Add(note);
            f.ShowDialog(this);
        }

        bool ShowProblems(bool always)
        {
            if (current == null) return false;
            ReadDrops();
            var p = MissionData.Check(current, imported);
            p.AddRange(ModelNotes());
            var hard = p.Where(x => !x.Contains("fine if you want that")).ToList();
            if (p.Count == 0) { if (always) MessageBox.Show(this, current.Name + " is ready: nothing in the way.", "Check"); return true; }
            MessageBox.Show(this, string.Join("\n\n", p), hard.Count == 0 ? "Check: only notes" : "Check: " + hard.Count + " to fix before it can play", MessageBoxButtons.OK, hard.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            return hard.Count == 0;
        }

        /// <summary>
        /// Save: asks before replacing a mission already saved under this name (or a renamed one), saves even with problems when asked to (the server
        /// leaves such a mission out and its log says why, until they are fixed), then reads it back from MongoDB to show what is there.
        /// </summary>
        void Save()
        {
            if (current == null) { Say("Pick a mission or press New mission first."); return; }
            Validate();                     // the box being typed in counts too
            foreach (var g in new[] { ranks, kinds, drops, rewards }) g.EndEdit();
            ReadKinds();
            var off = FloorNotes(false);
            if (off.Count > 0)
            {
                var put = MessageBox.Show(this, off.Count + " things stand well above or below the floor players walk on, so players can't reach them (a door or way out up there never opens):\n\n" +
                    string.Join("\n", off.Take(12)) + (off.Count > 12 ? "\n..." : "") + "\n\nPut them on the floor now?", "Save", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (put == DialogResult.Cancel) return;
                if (put == DialogResult.Yes) { FloorNotes(true); blockGrid.Refresh(); thingGrid.Refresh(); sky.Invalidate(); }
            }
            if (current.ServerOwn && MessageBox.Show(this, "Save over the server's own " + current.Name + "?\n\nFrom the server's next start, players get your version in place of the server's. " +
                    "Restore server's original puts the server's own back any time.", "Save over the server's mission", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (!mongoOk)
            {
                try { var have = MissionData.LoadImported(); imported = have.Concat(imported.Where(m => !have.Any(h => h.Name == m.Name))).ToList(); mongoOk = true; FillMissions(); }
                catch (Exception e) { MessageBox.Show(this, "MongoDB doesn't answer at " + MissionData.MongoHost + ":" + MissionData.MongoPort + ", so nothing was saved (" + e.Message + ").", "Save"); return; }
            }
            ReadDrops();
            var problems = MissionData.Check(current, imported);
            var hard = problems.Where(x => !x.Contains("fine if you want that")).ToList();
            if (hard.Count > 0 && MessageBox.Show(this, string.Join("\n\n", hard) + "\n\nSave it anyway? It is kept in MongoDB, but the server leaves it out (and its log says why) until these are fixed.",
                    "Save: " + hard.Count + " to fix", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            bool exists;
            try { exists = MissionData.Saved(current.Name); }
            catch (Exception e) { MessageBox.Show(this, "MongoDB couldn't be read, so nothing was saved: " + e.Message, "Save"); return; }
            var twin = imported.FirstOrDefault(m => m != current && m.Name.Equals(current.Name, StringComparison.OrdinalIgnoreCase));
            string savedName = current.SavedAs, old = savedName;
            if (exists && !current.ServerOwn)
            {
                if (MessageBox.Show(this, "\"" + current.Name + "\" is already saved in MongoDB. Replace it with what you have here now?", "Save and replace",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                old = null;
            }
            else if (!current.ServerOwn && savedName != null && savedName != current.Name)
            {
                var r = MessageBox.Show(this, "This mission was saved as \"" + savedName + "\". Rename it to \"" + current.Name + "\"?\n\nYes: rename (the old name is removed).\nNo: keep both (save a new mission).",
                    "Save", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return;
                if (r == DialogResult.No) { old = null; current.Quest = 0; }
            }
            if (twin != null && twin.Quest != 0) current.Quest = twin.Quest;     // replacing it: it keeps its quest number
            if (current.ServerOwn) old = null;                                     // the server's own mission: its name and quest numbers stay the server's
            else if (current.Quest == 0 || imported.Any(m => m != current && m != twin && m.Quest == current.Quest)) current.Quest = MissionData.NextQuest(imported.Where(m => m != current && m != twin));
            try
            {
                MissionData.Save(current, old);
                if (twin != null) imported.Remove(twin);
                if (!imported.Contains(current)) imported.Add(current);
                current.SavedAs = current.Name;
                current.Changed = current.ServerOwn;
                current.HadOwnDrops = current.Drops.Count > 0;
                var back = MissionData.LoadImported().FirstOrDefault(m => m.Name == current.Name);
                FillMissions();
                missionGrid.Refresh(); thingGrid.Refresh();
                if (back == null) { MessageBox.Show(this, "MongoDB took the save, but reading " + current.Name + " back found nothing. Check MongoDB (" + MissionData.MongoDb + "-Missions).", "Save"); return; }
                string what = back.Blocks.Count + " blocks, " + back.Enemies.Count + " enemy groups, " + back.Boxes.Count + " boxes, " + back.Doors.Count + " doors, " + back.Rewards.Count + " rewards" +
                    (back.Drops.Count > 0 ? ", " + back.Drops.Count + " drops" : "");
                bool same = back.Blocks.Count == current.Blocks.Count && back.Enemies.Count == current.Enemies.Count && back.Boxes.Count == current.Boxes.Count && back.Doors.Count == current.Doors.Count;
                Say((same ? "Saved and read back from MongoDB: " : "Saved, but MongoDB reads back differently: ") + current.Name + " (" + what + ")" +
                    (hard.Count > 0 ? (current.ServerOwn ? ". Until the check's problems are fixed the server plays its own." : ". The server leaves it out until the check's problems are fixed.")
                        : current.ServerOwn ? ". The server plays your version in place of its own from its next start." : ". The server plays it from its next start."));
                MessageBox.Show(this, (same ? "Saved in MongoDB (" + MissionData.MongoDb + "-Missions) and read back: " : "Saved, but reading it back from MongoDB gives: ") + what + "." +
                    (hard.Count > 0 ? (current.ServerOwn ? "\n\nUntil the check's problems are fixed the server plays its own " + current.Name + "." : "\n\nThe server leaves it out until the check's problems are fixed.")
                        : current.ServerOwn ? "\n\nThe server plays your version of " + current.Name + " in place of its own from its next start." : "\n\nThe server plays it from its next start."), "Saved");
                FillMissions();
                missions.SelectedItem = current;
            }
            catch (Exception e) { MessageBox.Show(this, "Saving failed: " + e.Message, "Save", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        /// <summary>A server mission's saved version taken out of MongoDB: the server plays its own again from its next start.</summary>
        void RestoreOriginal()
        {
            if (current == null || !current.ServerOwn) { Say("Pick one of the server's own missions (Unsafe Passage, Mad Creatures, Plains Overlord): only they have an original to restore."); return; }
            if (!current.Changed && current.SavedAs == null) { Say(current.Name + " is still the server's own: there is nothing to restore."); return; }
            if (MessageBox.Show(this, "Put the server's own " + current.Name + " back?\n\nYour saved version is taken out of MongoDB, and its boxes go back to what they were before your first save over it. " +
                    "The server plays its own from its next start.", "Restore server's original", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { MissionData.Delete(current.Name, true, current.HadOwnDrops, current.City); }
            catch (Exception e) { MessageBox.Show(this, "Restoring failed: " + e.Message, Text); return; }
            string name = current.Name;
            imported.Remove(current);
            current = null;
            FillMissions();
            var own = MissionData.BuiltIn.FirstOrDefault(b => b.Name == name);
            if (own != null) missions.SelectedItem = own;
            Say("Restored: the server plays its own " + name + " from its next start." + (own != null && own.Changed ? " (This list shows the server's own once the server has started again.)" : ""));
        }

        readonly Dictionary<string, MapData> floorMaps = new Dictionary<string, MapData>();

        /// <summary>
        /// Spawns, enemy groups, boxes and doors standing more than 30 above or below the floor players walk on (MapData.Ground), so out of reach:
        /// a door up on a corridor's roof never opens (creator 2026-11-13: Unsafe Passage's way out and end door). With put, each is set on that floor.
        /// </summary>
        List<string> FloorNotes(bool put)
        {
            var notes = new List<string>();
            if (current == null) return notes;
            for (int i = 0; i < current.Blocks.Count; i++)
            {
                var b = current.Blocks[i];
                if (!floorMaps.TryGetValue(b.Map, out var md)) floorMaps[b.Map] = md = MapFor(b.Map);
                if (md == null) continue;
                var g = md.Ground(b.X, b.Z, b.Y);
                if (g.HasValue && Math.Abs(g.Value - b.Y) > 30) { notes.Add("Block " + (i + 1) + "'s player spawn is " + Math.Abs(b.Y - g.Value).ToString("0") + (b.Y > g.Value ? " up" : " down")); if (put) b.Y = g.Value; }
                foreach (var p in current.Enemies.Cast<Placed>().Concat(current.Boxes).Concat(current.Doors).Concat(current.Keys).Where(p => p.Block == i + 1))
                {
                    var f = md.Ground(p.X, p.Z, p.Y);
                    if (!f.HasValue || Math.Abs(f.Value - p.Y) <= 30) continue;
                    notes.Add("block " + (i + 1) + ": " + p.Label + " is " + Math.Abs(p.Y - f.Value).ToString("0") + (p.Y > f.Value ? " up" : " down"));
                    if (put) p.Y = f.Value;
                }
            }
            return notes;
        }

        void DeleteMission()
        {
            if (current != null && current.ServerOwn) { RestoreOriginal(); return; }
            if (current == null) return;
            if (MessageBox.Show(this, "Delete " + current.Name + " from MongoDB (its blocks, enemies, doors, boxes, drops and rewards)?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            try { if (current.SavedAs != null) MissionData.Delete(current.SavedAs); }
            catch (Exception e) { MessageBox.Show(this, "Deleting failed: " + e.Message, Text); return; }
            imported.Remove(current);
            current = null;
            FillMissions();
            Say("Deleted.");
        }
    }
}
