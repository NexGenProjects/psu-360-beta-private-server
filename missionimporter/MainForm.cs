using System;                              // Core CLR types (STAThread, Action, Environment, Math)
using System.Collections.Generic;          // List<T>, Dictionary<K,V>, HashSet<T> for caches, controls, and slot allocation
using System.ComponentModel;               // CancelEventArgs and PropertyGrid binding support
using System.Drawing;                      // GDI+ colors, fonts, Point, Size, and dark-theme palette constants
using System.IO;                           // File/Directory discovery for DATA\Scene, Scene2, and .psumission files
using System.Linq;                         // LINQ queries over missions, blocks, placed objects, and map catalogs
using System.Windows.Forms;                // WinForms Form, MenuStrip, TabControl, DataGridView, and PropertyGrid
using NpcViewer;                           // Shared NBL archive reader and PSU map/NPC helpers

namespace MissionImporter
{
    /// <summary>Application entry point supporting GUI launch plus CLI automation flags (--draft, --save-over, --export, --lobby-check, --shot).</summary>
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 6 && args[0] == "--draft") { Environment.Exit(Draft(args)); return; }
            if (args.Length >= 5 && args[0] == "--import-missions") { Environment.Exit(PspiMissions.Run(args)); return; }      // Phantasy Star Portable 2 Infinity's missions (PspiMissions.cs)
            if (args.Length >= 4 && (args[0] == "--save-over" || args[0] == "--restore")) { Environment.Exit(SaveOver(args)); return; }
            if (args.Length >= 4 && (args[0] == "--export" || args[0] == "--import-check")) { Environment.Exit(FileCheck(args)); return; }
            if (args.Length >= 2 && (args[0] == "--profile" || args[0] == "--pack" && args.Length >= 4 || (args[0] == "--pack-all" || args[0] == "--pack-set") && args.Length >= 3 || args[0] == "--open-pack" && args.Length >= 3)) { Environment.Exit(Sharing.PackCommand.Run(args)); return; }      // mission packs to share (Sharing/, added 2026-12-22)
            if (args.Length >= 1 && Sharing.ShareCommand.Handles(args[0])) { Environment.Exit(Sharing.ShareCommand.Run(args)); return; }      // mission sharing checks (Sharing/ShareCommand.cs, added 2026-12-22)
            if (args.Length >= 2 && args[0] == "--lobby-check") { Environment.Exit(LobbyCheck(args)); return; }
            if (args.Length >= 3 && args[0] == "--convert-model") { Environment.Exit(MainForm.ConvertModelCli(args)); return; }      // ModelSpots.cs (added 2026-12-22)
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
        /// <summary>CLI helper for --export and --import-check verification without launching the GUI.</summary>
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
        /// <summary>CLI test helper (--save-over / --restore) for scripted MongoDB mission overrides.</summary>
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
                    else if (c == "sequence-waves") { var sg = m.Enemies.First(o => o.Block == 1); sg.Sequencing = true; sg.SequenceMode = SequencingMode.Waves; }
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
        /// <summary>CLI batch helper (--draft) that auto-builds and saves a multi-block mission from a list of map IDs.</summary>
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
    /// The Mission Importer (2026-11-13): every map of the player's own game, a mission made of them block by block, seen from above, with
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
        // 2026-12-01: 'when you check the box for sequencing it asks which one you want next to it ... we do want a wave system and we want a 1 by 1 system both'
        readonly ComboBox sequenceMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Visible = false, Items = { "One at a time", "In waves (row by row)" } };
        readonly DataGridView drops = Grid(), rewards = Grid();
        readonly CheckBox useCounter = new CheckBox { Text = "This mission gets a counter of its own (a door in a lobby)", Dock = DockStyle.Top, Height = 26 };
        readonly PropertyGrid counterGrid = new PropertyGrid { Dock = DockStyle.Top, Height = 210, ToolbarVisible = false };
        readonly CounterPicker counterPick = new CounterPicker { Dock = DockStyle.Top };      // CounterPick.cs (added 2026-12-23)
        readonly ListBox npcs = new ListBox { Dock = DockStyle.Top, Height = 80, IntegralHeight = false };
        readonly PropertyGrid npcGrid = new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false };
        readonly ComboBox lobbyPick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        readonly ToolStripStatusLabel status = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        readonly NumericUpDown wake = new NumericUpDown { Minimum = 20, Maximum = 2000, Value = 200, Width = 60 }, walk = new NumericUpDown { Minimum = 0, Maximum = 2000, Value = 200, Width = 60 };
        readonly Dictionary<string, RadioButton> toolButtons = new Dictionary<string, RadioButton>();
        readonly List<(string Path, string File, string Folder)> mapFiles = new List<(string, string, string)>();
        List<Mission> imported = new List<Mission>();
        Mission current;
        bool mongoOk, filling, syncingLock;
        // 32-step Undo history + Ctrl+Z global keyboard filter (works in both Mission & Lobby mode and via MainForm.Aero.cs Quick Access Undo)
        const int MaxUndoSteps = 32;
        sealed class UndoEntry { public bool LobbyMode; public Mission TargetMission; public Mission MissionSnap; public int BlockIndex; public List<LobbyThing> LobbySnap; public bool LobbyChanged; public string LobbyId; }
        readonly List<UndoEntry> undoStack = new List<UndoEntry>(MaxUndoSteps);
        UndoKeyFilter undoKeyFilter;
        // QoL controls and Features: Height Detection, Floor/Wall Collision, Route Shape, 3D View, Door Models, Rotate Y, Snapping, Snap Height, Normalize Height, Lock/Unlock XYZ, OS Text Fallback, Reset Height/XYZ, and colored XYZ + Orange Rot Y readouts
        Button thingLockBtn, spawnLockBtn, counterLockBtn, npcLockBtn;
        Button toolbarResetHeightBtn, toolbarResetXyzBtn, thingResetHeightBtn, thingResetXyzBtn, boxModelPickBtn;
        CheckBox floorCollisionBtn, wallCollisionBtn, routeShapeBtn, heightDetectionBtn, view3DBtn, doorModelsBtn, boxModelsBtn, rotateYBtn, snappingBtn, snapHeightBtn, normalizeHeightBtn, toolbarLockBtn, lockAllBtn, textFallbackBtn;
        Label toolbarCoordTarget, toolbarCoordX, toolbarCoordY, toolbarCoordZ, toolbarCoordRot;
        Label thingCoordX, thingCoordY, thingCoordZ, thingCoordRot;
        Label blockCoordX, blockCoordY, blockCoordZ, blockCoordRot;
        Label counterCoordX, counterCoordY, counterCoordZ, counterCoordRot;
        static DataGridView Grid() => new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = true, AllowUserToDeleteRows = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersWidth = 24, BackgroundColor = SystemColors.Window, EditMode = DataGridViewEditMode.EditOnEnter };
        /// <summary>Builds the WinForms PSU Level Editor window, toolbars, left mission/map lists, SkyView, and right property tabs.</summary>
        public MainForm(string gameArg)
        {
            Text = "PSU Level Editor";
            Width = 1600; Height = 940;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);
            KeyPreview = true;
            // ---- tool bar
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 64, Padding = new Padding(4), WrapContents = true };
            Button B(string t, Action a) { var b = new Button { Text = t, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" }; b.Click += (s, e) => a(); bar.Controls.Add(b); return b; }
            // 2026-11-21: the mission buttons go under two menus at the top left, File and Server; the rest stay on the bar as they were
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
            missionOnlyItems.Add(ShareItem(file));      // Mission Explorer Online (Sharing/MainForm.Share.cs, added 2026-12-23)
            Menu("Edit", ("Undo (Ctrl+Z)", Undo));
            Menu("Server", ("Save to MongoDB", () => { if (lobbyMode) SaveLobbies(); else Save(); }), ("Delete from MongoDB", () => { if (lobbyMode) DeleteLobbyChanges(); else DeleteMission(); }));
            // 2026-11-21: Change mode, Mission editor (as before) or Lobby editor (NPCs, counters and shop clerks of the server's lobbies)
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
                var r = new RadioButton { Text = label, Appearance = Appearance.Button, AutoSize = true, Height = 26, Checked = id == "select", UseVisualStyleBackColor = true, Tag = "aero" };
                r.CheckedChanged += (s, e) => { if (r.Checked) { sky.Tool = id; sky.Invalidate(); } };
                toolButtons[id] = r;
                bar.Controls.Add(r);
            }
            foreach (var (id, label) in new[] { ("lwarp", "Warp zone"), ("lcube", "Transporter cube"), ("lgrinder", "Grinder") })      // the Lobby editor's (2026-11-21)
            {
                var r = new RadioButton { Text = label, Appearance = Appearance.Button, AutoSize = true, Height = 26, Visible = false, UseVisualStyleBackColor = true, Tag = "aero" };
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
            B("Import model...", ImportModel);      // on the Home tab too, beside Fit (ModelSpots.cs, added 2026-12-23)
            var lobbyKeeps = new HashSet<Control>(bar.Controls.Cast<Control>().Where(c => c.Text == "Check" || c.Text == "   Place:" || c.Text == "Routes" || c.Text == "Fit"));
            foreach (var id in new[] { "select", "npc", "counter" }) lobbyKeeps.Add(toolButtons[id]);
            lobbyKeeps.UnionWith(lobbyOnlyTools);
            missionOnlyTools.AddRange(bar.Controls.Cast<Control>().Where(c => !lobbyKeeps.Contains(c)));
            // ---- QoL and Features bar (always visible in both Mission editor and Lobby editor)
            var qolBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(4, 3, 4, 3), BackColor = DarkBg, Tag = "keep-bg" };
            floorCollisionBtn = new CheckBox { Text = "Floor Collision", Appearance = Appearance.Button, Checked = true, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            wallCollisionBtn = new CheckBox { Text = "Wall Collision", Appearance = Appearance.Button, Checked = false, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            routeShapeBtn = new CheckBox { Text = "Route Shape", Appearance = Appearance.Button, Checked = false, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            heightDetectionBtn = new CheckBox { Text = "Height Detection", Appearance = Appearance.Button, Checked = false, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            view3DBtn = new CheckBox { Text = "3D View", Appearance = Appearance.Button, Checked = false, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            floorCollisionBtn.CheckedChanged += (s, e) => { sky.ShowFloorCollision = floorCollisionBtn.Checked; sky.Invalidate(); };
            wallCollisionBtn.CheckedChanged += (s, e) => { sky.ShowWallCollision = wallCollisionBtn.Checked; sky.Invalidate(); };
            routeShapeBtn.CheckedChanged += (s, e) =>
            {
                sky.ShowRouteShape = routeShapeBtn.Checked;
                sky.Invalidate();
                if (sky.ShowRouteShape && sky.Map != null)
                {
                    if (sky.Map.Route.Count < 2) Say("Route Shape ON, but " + sky.Map.File + " has no walking route nodes (LndRoute.rel) to trace.");
                    else { var rs = sky.Map.GetRouteShape(); Say("Route Shape ON: traced and filled " + rs.Tris.Count + " triangles and " + (rs.Outline.Count + rs.Connectors.Count) + " outline edges from " + sky.Map.Route.Count + " LndRoute.rel nodes."); }
                }
            };
            heightDetectionBtn.CheckedChanged += (s, e) => { sky.HeightDetection = heightDetectionBtn.Checked; sky.Invalidate(); };
            view3DBtn.CheckedChanged += (s, e) =>
            {
                sky.SetView3D(view3DBtn.Checked);
                Say(view3DBtn.Checked
                    ? "3D View ON: drag to orbit around LndRoute.rel, Route Shape, Floor/Wall Collision and placed objects (Middle or Shift+drag: pan, Wheel: zoom, WASD/QE: move)."
                    : "2D Sky View restored.");
            };
            lockTip.SetToolTip(floorCollisionBtn, "Show or hide Floor Collision (ON by default, matching PSU's in-game minimap).");
            lockTip.SetToolTip(wallCollisionBtn, "Show or hide Wall Collision barriers separately from the floor (OFF by default).");
            lockTip.SetToolTip(routeShapeBtn, "Trace and fill a concave shape from the map's walking route dots (LndRoute.rel). Completely separate from Floor and Wall Collision.");
            lockTip.SetToolTip(heightDetectionBtn, "Height Detection heat map: Y = 0 is Green, lower (-Y) fades to Red, higher (+Y) fades to Blue. Off = PSU #7F9191 minimap color.");
            lockTip.SetToolTip(view3DBtn, "Toggle 3D perspective orbit view to inspect LndRoute.rel, Route Shape, Floor/Wall Collision, and placed objects in 3D.");
            toolbarLockBtn = new CheckBox { Text = FormatLockIcon(false), Appearance = Appearance.Button, Font = LockButtonFont(), AutoSize = true, Height = 26, Enabled = false, UseVisualStyleBackColor = true, Tag = "aero" };
            toolbarLockBtn.CheckedChanged += (s, e) => { if (!syncingLock) ToggleActiveLock(); };
            lockAllBtn = new CheckBox { Text = FormatLockIcon(false) + " All", Appearance = Appearance.Button, Font = LockButtonFont(), Checked = false, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            lockAllBtn.CheckedChanged += (s, e) =>
            {
                sky.LockAll = lockAllBtn.Checked;
                RefreshAllLockTexts();
                sky.Invalidate();
                Say(sky.LockAll ? "All XYZ coordinates locked (" + FormatLockIcon(true) + ")." : "Global XYZ lock off (" + FormatLockIcon(false) + ").");
            };
            lockTip.SetToolTip(lockAllBtn, "Lock or unlock XYZ movement for every object in the map at once.");
            textFallbackBtn = new CheckBox { Text = "OS Text Fallback", Appearance = Appearance.Button, Checked = useTextFallback, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            textFallbackBtn.CheckedChanged += (s, e) =>
            {
                useTextFallback = textFallbackBtn.Checked;
                sky.UseTextFallback = useTextFallback;
                RefreshAllLockTexts();
                sky.Invalidate();
                Say(useTextFallback ? "OS Text Fallback ON: displaying Lock / Unlock text instead of lock icons." : "OS Text Fallback OFF: displaying lock icons.");
            };
            lockTip.SetToolTip(textFallbackBtn, "Switch Lock/Unlock buttons and map badges to plain Lock / Unlock text if lock emoji icons do not display cleanly on this OS.");
            toolbarResetHeightBtn = new Button { Text = "Reset Height", AutoSize = true, Height = 26, Enabled = false, UseVisualStyleBackColor = true, Tag = "aero" };
            toolbarResetHeightBtn.Click += (s, e) => ResetSelectedHeight();
            lockTip.SetToolTip(toolbarResetHeightBtn, "Reset the selected object's Y height coordinate to 0.");
            toolbarResetXyzBtn = new Button { Text = "Reset XYZ", AutoSize = true, Height = 26, Enabled = false, UseVisualStyleBackColor = true, Tag = "aero" };
            toolbarResetXyzBtn.Click += (s, e) => ResetSelectedXYZ();
            lockTip.SetToolTip(toolbarResetXyzBtn, "Reset the selected object's X, Y, and Z coordinates to 0, 0, 0.");
            snappingBtn = new CheckBox { Text = "Snapping", Appearance = Appearance.Button, Checked = false, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            snappingBtn.CheckedChanged += (s, e) =>
            {
                sky.SetSnapping(snappingBtn.Checked);
                Say(snappingBtn.Checked
                    ? "Snapping ON: drag the selected object or click any highlighted floor/vertex line to center X and Z on the exact middle of the line (Y stays unchanged unless Snap Height is ON)."
                    : "Snapping OFF.");
            };
            lockTip.SetToolTip(snappingBtn, "Snap the selected object's X and Z onto the exact center of any floor vertex or vertical line (without changing Y unless Snap Height is ON).");
            snapHeightBtn = new CheckBox { Text = "Snap Height", Appearance = Appearance.Button, Checked = false, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            snapHeightBtn.CheckedChanged += (s, e) =>
            {
                sky.SnapHeight = snapHeightBtn.Checked;
                sky.Invalidate();
                Say(snapHeightBtn.Checked
                    ? "Snap Height ON: Snapping will also set the selected object's Y coordinate to the snapped line's center height."
                    : "Snap Height OFF: Snapping centers X and Z without changing Y.");
            };
            lockTip.SetToolTip(snapHeightBtn, "Allow Snapping to also change the selected object's Y coordinate to the snapped line's center height.");
            normalizeHeightBtn = new CheckBox { Text = "Normalize Height", Appearance = Appearance.Button, Checked = MapData.NormalizeHeight, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            normalizeHeightBtn.CheckedChanged += (s, e) =>
            {
                MapData.NormalizeHeight = normalizeHeightBtn.Checked;
                sky.Invalidate();
                Say(MapData.NormalizeHeight
                    ? "Normalize Height ON: near-zero floor heights (e.g. 4.87E-13) round cleanly to 0 while preserving real floor elevations."
                    : "Normalize Height OFF: raw legacy PSU barycentric floor heights preserved (e.g. 4.87E-13) for transferred coordinate compatibility.");
            };
            lockTip.SetToolTip(normalizeHeightBtn, "ON: round near-zero floor heights (< 1e-4) to 0 while keeping actual map floor elevations for fences and objects. OFF: preserve raw legacy barycentric floor heights.");
            doorModelsBtn = new CheckBox { Text = "Door Models", Appearance = Appearance.Button, Checked = true, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            doorModelsBtn.CheckedChanged += (s, e) =>
            {
                sky.ShowDoorModels = doorModelsBtn.Checked;
                sky.Invalidate();
                if (sky.ShowDoorModels && sky.Map != null)
                {
                    var dm = sky.Map.GetDoorMesh(0);
                    Say("Door Models ON (" + dm.SourceName + ", " + dm.Tris.Count + " tris).");
                }
                else Say("Door Models OFF.");
            };
            lockTip.SetToolTip(doorModelsBtn, "Show or hide each mission map's 3D door model variant (loaded from the map's .ynj/.xnj archive, ON by default).");
            boxModelsBtn = new CheckBox { Text = "Box Models", Appearance = Appearance.Button, Checked = true, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            boxModelsBtn.CheckedChanged += (s, e) =>
            {
                sky.ShowBoxModels = boxModelsBtn.Checked;
                sky.Invalidate();
                if (sky.ShowBoxModels && sky.Map != null)
                {
                    var bm = sky.Map.GetBoxMesh(10);
                    Say("Box Models ON (" + bm.SourceName + ", " + bm.Tris.Count + " tris).");
                }
                else Say("Box Models OFF.");
            };
            lockTip.SetToolTip(boxModelsBtn, "Show or hide each mission map's 3D container/box model variant (loaded from the map's .ynj/.xnj archive, ON by default).");
            boxModelPickBtn = new Button { Text = "Switch Box Model", AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            boxModelPickBtn.Click += (s, e) => ShowBoxModelPicker();
            lockTip.SetToolTip(boxModelPickBtn, "Visually switch the 3D container/box model shown for this map in the editor only (does not change the in-game model).");
            rotateYBtn = new CheckBox { Text = "Rotate Y", Appearance = Appearance.Button, Checked = false, AutoSize = true, Height = 26, UseVisualStyleBackColor = true, Tag = "aero" };
            rotateYBtn.CheckedChanged += (s, e) =>
            {
                sky.RotateMode = rotateYBtn.Checked;
                sky.Cursor = sky.RotateMode ? Cursors.SizeWE : Cursors.Default;
                sky.Invalidate();
                Say(sky.RotateMode
                    ? "Rotate Y ON (Orange): drag to rotate the selected object around the vertical Y height axis without changing XYZ (hold Shift or enable Snapping for 15° steps)."
                    : "Rotate Y mode OFF.");
            };
            lockTip.SetToolTip(rotateYBtn, "Rotate the selected object horizontally around the vertical Y height axis (Orange gizmo) without changing XYZ coordinates.");
            var toolbarCoords = new FlowLayoutPanel { AutoSize = true, Height = 26, BackColor = DarkInput, BorderStyle = BorderStyle.FixedSingle, Padding = new Padding(8, 3, 8, 2), Margin = new Padding(8, 1, 0, 0), WrapContents = false, Tag = "keep-bg" };
            var coordMono = new Font("Consolas", 9.5f, FontStyle.Bold);
            toolbarCoordTarget = new Label { Text = "XYZ:", ForeColor = DarkMuted, Font = new Font("Segoe UI", 8.5f), AutoSize = true, Margin = new Padding(0, 1, 8, 0), Tag = "keep-color" };
            toolbarCoordX = new Label { Text = "X: --", ForeColor = CoordColorX, Font = coordMono, AutoSize = true, Margin = new Padding(0, 0, 10, 0), Tag = "keep-color" };
            toolbarCoordY = new Label { Text = "Y: --", ForeColor = CoordColorY, Font = coordMono, AutoSize = true, Margin = new Padding(0, 0, 10, 0), Tag = "keep-color" };
            toolbarCoordZ = new Label { Text = "Z: --", ForeColor = CoordColorZ, Font = coordMono, AutoSize = true, Margin = new Padding(0, 0, 10, 0), Tag = "keep-color" };
            toolbarCoordRot = new Label { Text = "Rot Y: --", ForeColor = CoordColorRot, Font = coordMono, AutoSize = true, Margin = new Padding(0, 0, 0, 0), Tag = "keep-color" };
            toolbarCoords.Controls.AddRange(new Control[] { toolbarCoordTarget, toolbarCoordX, toolbarCoordY, toolbarCoordZ, toolbarCoordRot });
            qolBar.Controls.AddRange(new Control[] { floorCollisionBtn, wallCollisionBtn, routeShapeBtn, heightDetectionBtn, view3DBtn, doorModelsBtn, boxModelsBtn, boxModelPickBtn, rotateYBtn, toolbarLockBtn, lockAllBtn, textFallbackBtn, toolbarResetHeightBtn, toolbarResetXyzBtn, snappingBtn, snapHeightBtn, normalizeHeightBtn, toolbarCoords });
            // ---- left: missions and maps
            var left = new Panel { Dock = DockStyle.Left, Width = 330 };
            var missionsBox = new GroupBox { Text = "Missions (yours and the server's own: all can be changed and saved)", Dock = DockStyle.Top, Height = 250 };
            missionsBox.Controls.Add(missions);
            missionsBox.Controls.Add(ShareButton());      // Mission Explorer Online: shared missions (Sharing/MainForm.Share.cs, added 2026-12-22)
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
            var blockButtons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34 };
            void BB(string t, Action a) { var b = new Button { Text = t, AutoSize = true }; b.Click += (s, e) => a(); blockButtons.Controls.Add(b); }
            BB("Up", () => MoveBlock(-1)); BB("Down", () => MoveBlock(1)); BB("Remove", RemoveBlock);
            spawnLockBtn = new Button { Text = FormatLockIcon(false) + " Spawn", Font = LockButtonFont(), AutoSize = true, Enabled = false };
            spawnLockBtn.Click += (s, e) => { if (current != null && blocks.SelectedIndex >= 0) ToggleLockOn(current.Blocks[blocks.SelectedIndex]); };
            blockButtons.Controls.Add(spawnLockBtn);
            var blockCoordBar = BuildCoordStrip(out blockCoordX, out blockCoordY, out blockCoordZ, out blockCoordRot);
            tBlocks.Controls.Add(blockGrid);
            tBlocks.Controls.Add(blockCoordBar);
            tBlocks.Controls.Add(music);
            tBlocks.Controls.Add(new Label { Text = "Music this block plays (the server tells the game):", Dock = DockStyle.Top, Height = 18 });
            tBlocks.Controls.Add(blockButtons);
            tBlocks.Controls.Add(blocks);
            var tThings = new TabPage("In this block");
            var kindsBox = new GroupBox { Text = "Enemies in the selected group (at most 10; in waves, 10 a row)", Dock = DockStyle.Bottom, Height = 228 };
            kindsBox.Controls.Add(kinds);
            // 2026-11-21: Sequencing, with its explanation in a tooltip on the (?) to its right
            var seqRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 26, WrapContents = false };
            var seqHelp = new Label { Text = "(?)", AutoSize = true, ForeColor = DarkText, Cursor = Cursors.Help, Padding = new Padding(0, 5, 0, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold), Tag = "keep-color" };
            const string seqTip = "Sequencing: this group's enemies come out a few at a time instead of all together. Pick how in the box to the right:\n"
                + "One at a time: the first enemy appears; when it is killed the second appears, then the third, and so on,\nuntil the whole group (in the order of the list below) has been beaten. At most 10 in the group.\n"
                + "In waves (row by row): each row of the list below is a wave. All of row 1 appears at once (say 3 pannon);\nwhen every one of them is down, row 2 appears, and so on. At most 10 in a row, 30 in all.\n"
                + "Off: they all come out together when a player walks into the group's wake circle.";
            var tip = new ToolTip { AutoPopDelay = 20000, InitialDelay = 100, ReshowDelay = 100, ShowAlways = true };
            tip.SetToolTip(seqHelp, seqTip);
            tip.SetToolTip(sequencing, seqTip);
            tip.SetToolTip(sequenceMode, seqTip);
            seqRow.Controls.Add(sequencing);
            seqRow.Controls.Add(seqHelp);
            seqRow.Controls.Add(sequenceMode);
            kindsBox.Controls.Add(seqRow);
            var thingButtons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
            var del = new Button { Text = "Delete selected", AutoSize = true };
            del.Click += (s, e) => DeleteSelected();
            thingLockBtn = new Button { Text = FormatLockIcon(false), Font = LockButtonFont(), AutoSize = true, Enabled = false };
            thingLockBtn.Click += (s, e) => { var target = sky.Selected ?? things.SelectedItem; if (target != null) ToggleLockOn(target); };
            thingResetHeightBtn = new Button { Text = "Reset Height", AutoSize = true, Enabled = false };
            thingResetHeightBtn.Click += (s, e) => ResetSelectedHeight();
            thingResetXyzBtn = new Button { Text = "Reset XYZ", AutoSize = true, Enabled = false };
            thingResetXyzBtn.Click += (s, e) => ResetSelectedXYZ();
            thingButtons.Controls.Add(del);
            thingButtons.Controls.Add(thingLockBtn);
            thingButtons.Controls.Add(thingResetHeightBtn);
            thingButtons.Controls.Add(thingResetXyzBtn);
            HookModelButtons(thingButtons);      // Import model / Convert to low poly (ModelSpots.cs, added 2026-12-22)
            var thingCoordBar = BuildCoordStrip(out thingCoordX, out thingCoordY, out thingCoordZ, out thingCoordRot);
            tThings.Controls.Add(thingGrid);
            tThings.Controls.Add(thingCoordBar);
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
            addNpc.Click += (s, e) => { if (npcs.SelectedItem is Npc n) { current.Npcs.Remove(n); FillNpcs(); RefreshMissionLockAndCoords(); sky.Invalidate(); } };
            lobbyRow.Controls.Add(addNpc);
            var counterLockRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32 };
            counterLockBtn = new Button { Text = FormatLockIcon(false) + " Counter", Font = LockButtonFont(), AutoSize = true, Enabled = false };
            counterLockBtn.Click += (s, e) => { if (current != null && current.NewCounter.Use) ToggleLockOn(current.NewCounter); };
            npcLockBtn = new Button { Text = FormatLockIcon(false) + " NPC", Font = LockButtonFont(), AutoSize = true, Enabled = false };
            npcLockBtn.Click += (s, e) => { if (npcs.SelectedItem is Npc n) ToggleLockOn(n); };
            counterLockRow.Controls.Add(counterLockBtn);
            counterLockRow.Controls.Add(npcLockBtn);
            var counterCoordBar = BuildCoordStrip(out counterCoordX, out counterCoordY, out counterCoordZ, out counterCoordRot);
            tCounter.Controls.Add(npcGrid);
            tCounter.Controls.Add(npcs);
            tCounter.Controls.Add(new Label { Text = "NPCs (Place: NPC, then click the lobby map):", Dock = DockStyle.Top, Height = 18 });
            tCounter.Controls.Add(counterGrid);
            tCounter.Controls.Add(counterCoordBar);
            tCounter.Controls.Add(useCounter);
            tCounter.Controls.Add(counterPick);
            tCounter.Controls.Add(new Label { Text = "Which counter lists it (one of the server's):", Dock = DockStyle.Top, Height = 18 });
            tCounter.Controls.Add(counterLockRow);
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
            Controls.Add(qolBar);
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
            blockGrid.PropertyValueChanged += (s, e) =>
            {
                if (blockGrid.SelectedObject is Block lb && (lb.SpawnLocked || sky.LockAll) && IsCoordProp(e.ChangedItem?.PropertyDescriptor?.Name))
                {
                    e.ChangedItem.PropertyDescriptor.SetValue(blockGrid.SelectedObject, e.OldValue);
                    blockGrid.Refresh();
                    Say("Block " + Block + " player spawn XYZ coordinates are locked (" + FormatLockIcon(true) + "). Unlock it before moving.");
                    return;
                }
                CaptureGridUndo(blockGrid, e);
                RefreshBlocks(); RefreshMissionLockAndCoords(); sky.Invalidate();
            };
            missionGrid.PropertyValueChanged += (s, e) =>
            {
                CaptureGridUndo(missionGrid, e);
                if (e.ChangedItem.Label == "MaxRank") FillRanks();
            };
            music.SelectedIndexChanged += (s, e) =>
            {
                if (filling || current == null || blocks.SelectedIndex < 0) return;
                PushMissionUndo();
                current.Blocks[blocks.SelectedIndex].Music = music.SelectedIndex <= 0 ? -1 : MissionData.Music[music.SelectedIndex - 1].Track;
                blockGrid.Refresh();
            };
            things.SelectedIndexChanged += (s, e) => { if (!filling) Select(things.SelectedItem); };
            thingGrid.PropertyValueChanged += (s, e) =>
            {
                if (thingGrid.SelectedObject is Placed lp && (lp.Locked || sky.LockAll) && IsCoordProp(e.ChangedItem?.PropertyDescriptor?.Name))
                {
                    e.ChangedItem.PropertyDescriptor.SetValue(thingGrid.SelectedObject, e.OldValue);
                    thingGrid.Refresh();
                    Say(lp.Label + " XYZ coordinates are locked (" + FormatLockIcon(true) + "). Unlock it before moving.");
                    return;
                }
                if (e.ChangedItem?.PropertyDescriptor?.Name == "Kind" && thingGrid.SelectedObject is ThingSpot ts)       // a new kind: that kind's first model on this map
                {
                    var have = MapData.Shown?.ModelsOf(ts.Kind) ?? new List<int>();
                    if (have.Count > 0 && !have.Contains(ts.Model)) ts.Model = have[0];
                    thingGrid.Refresh();
                }
                CaptureGridUndo(thingGrid, e);
                FillThings(); RefreshMissionLockAndCoords(); sky.Invalidate();
            };
            kinds.CellValueChanged += (s, e) => { if (!filling) { PushMissionUndo(); ReadKinds(); } };
            sequencing.CheckedChanged += (s, e) =>
            {
                sequenceMode.Visible = sequencing.Checked;
                if (!filling && thingGrid.SelectedObject is EnemyGroup sg) { PushMissionUndo(); sg.Sequencing = sequencing.Checked; FillThings(); sky.Invalidate(); }
            };
            sequenceMode.SelectedIndexChanged += (s, e) =>
            {
                if (!filling && thingGrid.SelectedObject is EnemyGroup sg) { PushMissionUndo(); sg.SequenceMode = sequenceMode.SelectedIndex == 1 ? SequencingMode.Waves : SequencingMode.OneAtATime; FillThings(); sky.Invalidate(); }
            };
            kinds.UserDeletedRow += (s, e) => { if (!filling) { PushMissionUndo(); ReadKinds(); } };
            sky.BeforeEdit += () => { if (lobbyMode) PushLobbyUndo(); else PushMissionUndo(); };
            sky.Placed += PlaceAt;
            sky.FenceDrawn += AddFence;
            sky.Picked += o => { if (lobbyMode) SelectLobbyThing(o); else Select(o); };
            sky.Moving += () => { if (lobbyMode) RefreshLobbyLockAndCoords(); else RefreshMissionLockAndCoords(); };
            sky.Moved += () =>
            {
                thingGrid.Refresh(); blockGrid.Refresh(); counterGrid.Refresh(); npcGrid.Refresh();
                if (lobbyMode) { if (sky.Selected is WarpExit we && (!sky.Snapping || sky.SnapHeight)) we.LowestHeight = we.Y - 10; LobbyData.Changed = true; lobbyGrid.Refresh(); FillLobbyThings(); RefreshLobbyLockAndCoords(); }
                else RefreshMissionLockAndCoords();
            };
            sky.Snapped += msg => Say(msg);
            sky.LockedAttempt += o => Say(DescribeLockTarget(o) + " XYZ coordinates are locked (" + FormatLockIcon(true) + "). Click Unlock to move it again.");
            sky.CursorMoved += (hx, hy, hz) =>
            {
                if (ActiveLockTarget() == null)
                {
                    toolbarCoordTarget.Text = "Cursor:";
                    SetCoordLabels(toolbarCoordX, toolbarCoordY, toolbarCoordZ, toolbarCoordRot, hx, hy, hz, null);
                }
            };
            tabs.SelectedIndexChanged += (s, e) => { if (!lobbyMode) RefreshMissionLockAndCoords(); };
            useCounter.CheckedChanged += (s, e) => { if (current != null && !filling) { current.NewCounter.Use = useCounter.Checked; counterGrid.Enabled = useCounter.Checked; RefreshMissionLockAndCoords(); } };
            counterGrid.PropertyValueChanged += (s, e) =>
            {
                if (counterGrid.SelectedObject is NewCounter nc && (nc.Locked || sky.LockAll) && IsCoordProp(e.ChangedItem?.PropertyDescriptor?.Name))
                {
                    e.ChangedItem.PropertyDescriptor.SetValue(counterGrid.SelectedObject, e.OldValue);
                    counterGrid.Refresh();
                    Say("Counter " + nc.Number + " XYZ coordinates are locked (" + FormatLockIcon(true) + "). Unlock it before moving.");
                    return;
                }
                CaptureGridUndo(counterGrid, e);
                RefreshMissionLockAndCoords(); sky.Invalidate();
            };
            counterPick.SelectedIndexChanged += (s, e) => { if (current != null && !filling && counterPick.SelectedIndex >= 0) { PushMissionUndo(); current.Counter = MissionData.Counters[counterPick.SelectedIndex].Number; } missionGrid.Refresh(); };
            npcs.SelectedIndexChanged += (s, e) => { npcGrid.SelectedObject = npcs.SelectedItem; RefreshMissionLockAndCoords(); };
            npcGrid.PropertyValueChanged += (s, e) =>
            {
                if (npcGrid.SelectedObject is Npc ln && (ln.Locked || sky.LockAll) && IsCoordProp(e.ChangedItem?.PropertyDescriptor?.Name))
                {
                    e.ChangedItem.PropertyDescriptor.SetValue(npcGrid.SelectedObject, e.OldValue);
                    npcGrid.Refresh();
                    Say(ln.Label + " XYZ coordinates are locked (" + FormatLockIcon(true) + "). Unlock it before moving.");
                    return;
                }
                CaptureGridUndo(npcGrid, e);
                FillNpcs(); RefreshMissionLockAndCoords(); sky.Invalidate();
            };
            showLobby.Click += (s, e) => ShowLobby();
            HookCubeClipboard();      // Ctrl+C / Ctrl+V for transporter cubes in the Lobby editor (MainForm.Clipboard.cs, added 2026-12-21)
            HookCounterPick();        // the counter list: click and type (CounterPick.cs, added 2026-12-23)
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete && sky.Focused) { DeleteSelected(); e.Handled = true; }
                else if (e.Control && e.KeyCode == Keys.Z) { Undo(); e.Handled = true; e.SuppressKeyPress = true; }
            };
            undoKeyFilter = new UndoKeyFilter(this);
            Application.AddMessageFilter(undoKeyFilter);
            FormClosed += (s, e) => { if (undoKeyFilter != null) { Application.RemoveMessageFilter(undoKeyFilter); undoKeyFilter = null; } };
            ApplyDarkTheme(this);
            RefreshAllLockTexts();
            Shown += (s, e) => Start(gameArg);
        }
        static bool IsCoordProp(string name) =>
            name == "X" || name == "Y" || name == "Z" || name == "EndX" || name == "EndY" || name == "EndZ" || name == "ArriveX" || name == "ArriveY" || name == "ArriveZ";
        /// <summary>Returns a short human-readable label for the object targeted by Lock/Reset Height/Reset XYZ.</summary>
        static string DescribeLockTarget(object o)
        {
            switch (o)
            {
                case Placed p: return p.Label;
                case Block b: return b.Title + " player spawn";
                case NewCounter c: return "Counter " + c.Number;
                case FenceEnd fe: return fe.Fence != null ? fe.Fence.Label : "Laser fence";
                default: return "Selected object";
            }
        }
        static bool TryTargetCoords(object o, out float x, out float y, out float z)
        {
            switch (o)
            {
                case Placed p: x = p.X; y = p.Y; z = p.Z; return true;
                case Block b: x = b.X; y = b.Y; z = b.Z; return true;
                case NewCounter c: x = c.X; y = c.Y; z = c.Z; return true;
                case FenceEnd fe when fe.Fence != null: x = fe.Fence.EndX; y = fe.Fence.EndY; z = fe.Fence.EndZ; return true;
                default: x = y = z = 0; return false;
            }
        }
        /// <summary>Resolves the currently active editable target from the SkyView selection or right-hand inspector tab.</summary>
        object ActiveLockTarget()
        {
            if (lobbyMode)
            {
                var lt = (sky.Selected ?? lobbyThings.SelectedItem) as LobbyThing;
                return lt != null && !lt.Fixed ? lt : null;
            }
            if (sky.Selected != null) return sky.Selected;
            if (current == null) return null;
            if (tabs.SelectedIndex == 2 && things.SelectedItem != null) return things.SelectedItem;
            if (tabs.SelectedIndex == 1 && blocks.SelectedIndex >= 0 && blocks.SelectedIndex < current.Blocks.Count) return current.Blocks[blocks.SelectedIndex];
            if (tabs.SelectedIndex == 4)
            {
                if (npcs.SelectedItem is Npc sn) return sn;
                if (current.NewCounter.Use) return current.NewCounter;
            }
            return null;
        }
        /// <summary>Toggles XYZ movement locking on the currently active target.</summary>
        void ToggleActiveLock()
        {
            if (lobbyMode) { ToggleLobbyLock(); return; }
            var target = ActiveLockTarget();
            if (target != null) ToggleLockOn(target);
        }
        void ToggleLockOn(object target)
        {
            bool nowLocked;
            switch (target)
            {
                case Placed p: p.Locked = !p.Locked; nowLocked = p.Locked; break;
                case FenceEnd fe when fe.Fence != null: fe.Fence.Locked = !fe.Fence.Locked; nowLocked = fe.Fence.Locked; break;
                case Block b: b.SpawnLocked = !b.SpawnLocked; nowLocked = b.SpawnLocked; break;
                case NewCounter c: c.Locked = !c.Locked; nowLocked = c.Locked; break;
                default: return;
            }
            thingGrid.Refresh(); blockGrid.Refresh(); counterGrid.Refresh(); npcGrid.Refresh();
            RefreshMissionLockAndCoords();
            sky.Invalidate();
            Say(DescribeLockTarget(target) + " XYZ coordinates " + (nowLocked ? "locked (" + FormatLockIcon(true) + ")." : "unlocked (" + FormatLockIcon(false) + ")."));
        }
        /// <summary>Resets the selected object's Y elevation (including Post B EndY for laser fences) to 0.</summary>
        void ResetSelectedHeight()
        {
            var target = ActiveLockTarget();
            if (target == null) { Say("Select a box or object first to reset its height."); return; }
            if (sky.IsItemLocked(target)) { Say(DescribeLockTarget(target) + " XYZ coordinates are locked (" + FormatLockIcon(true) + "). Unlock it before resetting height."); return; }
            if (lobbyMode) PushLobbyUndo(); else PushMissionUndo();
            switch (target)
            {
                case FenceSpot fs: fs.Y = 0f; fs.EndY = 0f; break;
                case WarpExit we: we.Y = 0f; we.LowestHeight = -10f; break;
                case Placed p: p.Y = 0f; break;
                case FenceEnd fe when fe.Fence != null: fe.Fence.EndY = 0f; break;
                case Block b: b.Y = 0f; break;
                case NewCounter c: c.Y = 0f; break;
                default: return;
            }
            if (lobbyMode) { LobbyData.Changed = true; lobbyGrid.Refresh(); FillLobbyThings(); RefreshLobbyLockAndCoords(); }
            else { thingGrid.Refresh(); blockGrid.Refresh(); counterGrid.Refresh(); npcGrid.Refresh(); RefreshMissionLockAndCoords(); }
            sky.Invalidate();
            Say("Reset Height: " + DescribeLockTarget(target) + " Y set to 0.");
        }
        /// <summary>Resets the selected object's X, Y, and Z coordinates to (0, 0, 0).</summary>
        void ResetSelectedXYZ()
        {
            var target = ActiveLockTarget();
            if (target == null) { Say("Select a box or object first to reset its XYZ coordinates."); return; }
            if (sky.IsItemLocked(target)) { Say(DescribeLockTarget(target) + " XYZ coordinates are locked (" + FormatLockIcon(true) + "). Unlock it before resetting XYZ."); return; }
            if (lobbyMode) PushLobbyUndo(); else PushMissionUndo();
            switch (target)
            {
                case WarpExit we: we.X = 0f; we.Y = 0f; we.Z = 0f; we.LowestHeight = -10f; break;
                case Placed p: p.X = 0f; p.Y = 0f; p.Z = 0f; break;
                case FenceEnd fe when fe.Fence != null: fe.Fence.EndX = 0f; fe.Fence.EndY = 0f; fe.Fence.EndZ = 0f; break;
                case Block b: b.X = 0f; b.Y = 0f; b.Z = 0f; break;
                case NewCounter c: c.X = 0f; c.Y = 0f; c.Z = 0f; break;
                default: return;
            }
            if (lobbyMode) { LobbyData.Changed = true; lobbyGrid.Refresh(); FillLobbyThings(); RefreshLobbyLockAndCoords(); }
            else { thingGrid.Refresh(); blockGrid.Refresh(); counterGrid.Refresh(); npcGrid.Refresh(); RefreshMissionLockAndCoords(); }
            sky.Invalidate();
            Say("Reset XYZ: " + DescribeLockTarget(target) + " coordinates set to 0, 0, 0.");
        }
        // Dark UI palette (matches Map Viewer's ApplyDarkTheme exactly.
        internal static readonly Color DarkBg = Color.FromArgb(32, 32, 40);
        internal static readonly Color DarkSurface = Color.FromArgb(40, 40, 48);
        internal static readonly Color DarkInput = Color.FromArgb(28, 28, 34);
        internal static readonly Color DarkText = Color.FromArgb(220, 220, 230);
        internal static readonly Color DarkMuted = Color.FromArgb(160, 160, 175);
        internal static readonly Color DarkAccent = Color.FromArgb(55, 55, 68);
        internal static readonly Color DarkBorder = Color.FromArgb(70, 70, 85);
        internal static readonly Color DarkHover = Color.FromArgb(70, 70, 90);
        internal static readonly Color DarkChecked = Color.FromArgb(80, 80, 100);
        internal static readonly Color DarkCheckedBorder = Color.FromArgb(115, 115, 135);
        sealed class DarkColorTable : ProfessionalColorTable
        {
            public override Color MenuStripGradientBegin => DarkBg;
            public override Color MenuStripGradientEnd => DarkBg;
            public override Color ToolStripDropDownBackground => DarkInput;
            public override Color ImageMarginGradientBegin => DarkInput;
            public override Color ImageMarginGradientMiddle => DarkInput;
            public override Color ImageMarginGradientEnd => DarkInput;
            public override Color MenuBorder => DarkBorder;
            public override Color MenuItemBorder => DarkBorder;
            public override Color MenuItemSelected => DarkHover;
            public override Color MenuItemSelectedGradientBegin => DarkHover;
            public override Color MenuItemSelectedGradientEnd => DarkHover;
            public override Color MenuItemPressedGradientBegin => DarkAccent;
            public override Color MenuItemPressedGradientEnd => DarkAccent;
            public override Color SeparatorDark => DarkBorder;
            public override Color SeparatorLight => DarkSurface;
            public override Color CheckBackground => DarkChecked;
            public override Color CheckSelectedBackground => DarkHover;
            public override Color StatusStripGradientBegin => DarkBg;
            public override Color StatusStripGradientEnd => DarkBg;
        }
        static readonly ToolStripProfessionalRenderer darkRenderer = new ToolStripProfessionalRenderer(new DarkColorTable()) { RoundedEdges = false };
        /// <summary>Dark UI: panels, lists, text boxes, combos, buttons, checkboxes, labels.</summary>
        internal static void ApplyDarkTheme(Control root)
        {
            Color bg = DarkBg;
            Color surface = DarkSurface;
            Color input = DarkInput;
            Color text = DarkText;
            Color muted = DarkMuted;
            Color accent = DarkAccent;
            void ThemeMenuItems(ToolStripItemCollection items)
            {
                foreach (ToolStripItem item in items)
                {
                    item.ForeColor = text;
                    item.BackColor = bg;
                    if (item is ToolStripDropDownItem dd) ThemeMenuItems(dd.DropDownItems);
                }
            }
            void Paint(Control c)
            {
                if (c is SkyView) return;
                if (Equals(c.Tag, "aero"))
                {
                    c.ForeColor = SystemColors.ControlText;
                    if (c is ButtonBase bb)
                    {
                        bb.FlatStyle = FlatStyle.Standard;
                        bb.UseVisualStyleBackColor = true;
                    }
                    return;
                }
                bool keepBg = Equals(c.Tag, "keep-bg");
                bool keepColor = Equals(c.Tag, "keep-color");
                if (c is MenuStrip ms)
                {
                    ms.BackColor = bg;
                    ms.ForeColor = text;
                    ms.Renderer = darkRenderer;
                    ThemeMenuItems(ms.Items);
                }
                else if (c is StatusStrip ss)
                {
                    ss.BackColor = bg;
                    ss.ForeColor = text;
                    ss.Renderer = darkRenderer;
                    foreach (ToolStripItem item in ss.Items) item.ForeColor = text;
                }
                else if (c is SplitContainer sc)
                {
                    sc.BackColor = bg;
                    sc.ForeColor = text;
                }
                else if (c is TabControl tc)
                {
                    tc.DrawMode = TabDrawMode.Normal;
                    tc.ForeColor = SystemColors.ControlText;
                }
                else if (c is TabPage tp)
                {
                    tp.BackColor = bg;
                    tp.ForeColor = text;
                    tp.UseVisualStyleBackColor = false;
                }
                else if (c is GroupBox gb)
                {
                    gb.BackColor = bg;
                    gb.ForeColor = muted;
                }
                else if (c is Form || c is Panel || c is FlowLayoutPanel || c is TableLayoutPanel || c is Splitter)
                {
                    if (!keepBg) c.BackColor = bg;
                    c.ForeColor = text;
                }
                else if (c is ListBox || c is CheckedListBox)
                {
                    c.BackColor = input;
                    c.ForeColor = text;
                }
                else if (c is TreeView tv)
                {
                    tv.BackColor = input;
                    tv.ForeColor = text;
                    tv.LineColor = DarkBorder;
                }
                else if (c is ListView lv)
                {
                    lv.BackColor = input;
                    lv.ForeColor = text;
                }
                else if (c is TextBox tb)
                {
                    tb.BackColor = input;
                    tb.ForeColor = text;
                    tb.BorderStyle = BorderStyle.FixedSingle;
                }
                else if (c is NumericUpDown nud)
                {
                    nud.BackColor = input;
                    nud.ForeColor = text;
                    nud.BorderStyle = BorderStyle.FixedSingle;
                }
                else if (c is ComboBox cb)
                {
                    cb.BackColor = input;
                    cb.ForeColor = text;
                    cb.FlatStyle = FlatStyle.Flat;
                }
                else if (c is PropertyGrid pg)
                {
                    pg.BackColor = bg;
                    pg.ForeColor = text;
                    pg.ViewBackColor = input;
                    pg.ViewForeColor = text;
                    pg.ViewBorderColor = DarkBorder;
                    pg.LineColor = surface;
                    pg.CategoryForeColor = text;
                    pg.CategorySplitterColor = DarkBorder;
                    pg.HelpBackColor = input;
                    pg.HelpForeColor = muted;
                    pg.HelpBorderColor = DarkBorder;
                    pg.CommandsBackColor = surface;
                    pg.CommandsForeColor = text;
                    return;
                }
                else if (c is DataGridView dgv)
                {
                    dgv.BackgroundColor = input;
                    dgv.GridColor = DarkBorder;
                    dgv.BorderStyle = BorderStyle.FixedSingle;
                    dgv.EnableHeadersVisualStyles = false;
                    dgv.DefaultCellStyle.BackColor = input;
                    dgv.DefaultCellStyle.ForeColor = text;
                    dgv.ColumnHeadersDefaultCellStyle.BackColor = surface;
                    dgv.ColumnHeadersDefaultCellStyle.ForeColor = text;
                    dgv.RowHeadersDefaultCellStyle.BackColor = surface;
                    dgv.RowHeadersDefaultCellStyle.ForeColor = muted;
                    return;
                }
                else if (c is Button btn)
                {
                    btn.BackColor = accent;
                    btn.ForeColor = text;
                    btn.FlatStyle = FlatStyle.Flat;
                    btn.UseVisualStyleBackColor = false;
                    btn.FlatAppearance.BorderColor = DarkBorder;
                    btn.FlatAppearance.MouseOverBackColor = DarkHover;
                }
                else if (c is RadioButton rb)
                {
                    rb.FlatStyle = FlatStyle.Flat;
                    rb.UseVisualStyleBackColor = false;
                    rb.ForeColor = text;
                    if (rb.Appearance == Appearance.Button)
                    {
                        rb.BackColor = accent;
                        rb.FlatAppearance.BorderColor = DarkBorder;
                        rb.FlatAppearance.MouseOverBackColor = DarkHover;
                        rb.FlatAppearance.CheckedBackColor = DarkChecked;
                    }
                    else
                    {
                        rb.BackColor = bg;
                    }
                }
                else if (c is CheckBox chk)
                {
                    chk.FlatStyle = FlatStyle.Flat;
                    chk.UseVisualStyleBackColor = false;
                    chk.ForeColor = text;
                    if (chk.Appearance == Appearance.Button)
                    {
                        chk.BackColor = accent;
                        chk.FlatAppearance.BorderColor = DarkBorder;
                        chk.FlatAppearance.MouseOverBackColor = DarkHover;
                        chk.FlatAppearance.CheckedBackColor = DarkChecked;
                    }
                    else
                    {
                        chk.BackColor = bg;
                    }
                }
                else if (c is Label lbl)
                {
                    lbl.BackColor = Color.Transparent;
                    if (!keepColor) lbl.ForeColor = muted;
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
        void StyleLockButton(Button btn, bool enabled, bool locked, string suffix, string tipText)
        {
            if (btn == null) return;
            btn.Enabled = enabled;
            btn.Font = LockButtonFont();
            btn.Text = FormatLockIcon(locked) + (string.IsNullOrEmpty(suffix) ? "" : " " + suffix);
            btn.FlatStyle = FlatStyle.Flat;
            btn.UseVisualStyleBackColor = false;
            btn.BackColor = enabled && locked ? DarkChecked : DarkAccent;
            btn.ForeColor = enabled && locked ? Color.White : (enabled ? DarkText : DarkMuted);
            btn.FlatAppearance.BorderColor = enabled && locked ? DarkCheckedBorder : DarkBorder;
            btn.FlatAppearance.MouseOverBackColor = DarkHover;
            lockTip.SetToolTip(btn, tipText);
        }
        /// <summary>Updates all Lock/Unlock button captions and tooltips across toolbar, inspector tabs, and Lobby mode.</summary>
        void RefreshAllLockTexts()
        {
            if (lockAllBtn != null)
            {
                lockAllBtn.Font = LockButtonFont();
                lockAllBtn.Text = FormatLockIcon(sky.LockAll) + " All";
            }
            RefreshMissionLockAndCoords();
            RefreshLobbyLockAndCoords();
        }
        void RefreshToolbarLockAndCoords()
        {
            var target = ActiveLockTarget();
            bool hasTarget = target != null;
            bool locked = hasTarget && sky.IsItemLocked(target);
            if (toolbarLockBtn != null)
            {
                syncingLock = true;
                toolbarLockBtn.Enabled = hasTarget;
                toolbarLockBtn.Checked = locked;
                toolbarLockBtn.Font = LockButtonFont();
                toolbarLockBtn.Text = FormatLockIcon(locked);
                syncingLock = false;
                lockTip.SetToolTip(toolbarLockBtn,
                    !hasTarget
                        ? "Select an object (Door, Warp pad, Counter, NPC, Box, Enemy, Spawn...) to Lock/Unlock its XYZ coordinates."
                        : locked
                            ? DescribeLockTarget(target) + " XYZ coordinates are LOCKED. Click to Unlock and move it again."
                            : DescribeLockTarget(target) + " XYZ coordinates are UNLOCKED. Click to Lock against accidental moves.");
            }
            if (toolbarResetHeightBtn != null) toolbarResetHeightBtn.Enabled = hasTarget;
            if (toolbarResetXyzBtn != null) toolbarResetXyzBtn.Enabled = hasTarget;
            if (toolbarCoordX != null)
            {
                if (hasTarget && TryTargetCoords(target, out float x, out float y, out float z))
                {
                    string name = DescribeLockTarget(target);
                    toolbarCoordTarget.Text = (name.Length > 22 ? name.Substring(0, 22) + "..." : name) + ":";
                    SetCoordLabels(toolbarCoordX, toolbarCoordY, toolbarCoordZ, toolbarCoordRot, x, y, z, SkyView.TryFacingOf(target, out float tr) ? tr : (float?)null);
                }
                else
                {
                    toolbarCoordTarget.Text = "XYZ:";
                    SetCoordLabels(toolbarCoordX, toolbarCoordY, toolbarCoordZ, toolbarCoordRot, null, null, null, null);
                }
            }
        }
        /// <summary>Synchronizes lock button states and colored X/Y/Z/Rot Y labels across all Mission Editor inspector panels.</summary>
        void RefreshMissionLockAndCoords()
        {
            var thingTarget = sky.Selected is Placed || sky.Selected is FenceEnd ? sky.Selected : things.SelectedItem;
            bool hasThing = thingTarget != null;
            bool thingLocked = hasThing && sky.IsItemLocked(thingTarget);
            StyleLockButton(thingLockBtn, hasThing, thingLocked, "",
                !hasThing ? "Select an object in this block to lock or unlock its XYZ coordinates."
                    : thingLocked ? "Locked: click to unlock XYZ coordinates so you can move this object again."
                    : "Unlocked: click to lock XYZ coordinates against accidental movement.");
            if (thingResetHeightBtn != null) thingResetHeightBtn.Enabled = hasThing;
            if (thingResetXyzBtn != null) thingResetXyzBtn.Enabled = hasThing;
            if (thingCoordX != null)
            {
                if (hasThing && TryTargetCoords(thingTarget, out float tx, out float ty, out float tz))
                    SetCoordLabels(thingCoordX, thingCoordY, thingCoordZ, thingCoordRot, tx, ty, tz, SkyView.TryFacingOf(thingTarget, out float tf) ? tf : (float?)null);
                else SetCoordLabels(thingCoordX, thingCoordY, thingCoordZ, thingCoordRot, null, null, null, null);
            }
            Block bk = current != null && blocks.SelectedIndex >= 0 && blocks.SelectedIndex < current.Blocks.Count ? current.Blocks[blocks.SelectedIndex] : null;
            StyleLockButton(spawnLockBtn, bk != null, bk != null && sky.IsItemLocked(bk), "Spawn",
                bk == null ? "Select a block to lock or unlock its Player spawn XYZ coordinates." : "Lock or unlock this block's Player spawn XYZ coordinates.");
            if (blockCoordX != null)
            {
                if (bk != null) SetCoordLabels(blockCoordX, blockCoordY, blockCoordZ, blockCoordRot, bk.X, bk.Y, bk.Z, bk.Facing);
                else SetCoordLabels(blockCoordX, blockCoordY, blockCoordZ, blockCoordRot, null, null, null, null);
            }
            bool hasCounter = current != null && current.NewCounter.Use;
            StyleLockButton(counterLockBtn, hasCounter, hasCounter && sky.IsItemLocked(current.NewCounter), "Counter",
                "Lock or unlock this mission's new counter XYZ coordinates.");
            var npcSel = npcs.SelectedItem as Npc;
            StyleLockButton(npcLockBtn, npcSel != null, npcSel != null && sky.IsItemLocked(npcSel), "NPC",
                "Lock or unlock the selected NPC's XYZ coordinates.");
            if (counterCoordX != null)
            {
                if (npcSel != null) SetCoordLabels(counterCoordX, counterCoordY, counterCoordZ, counterCoordRot, npcSel.X, npcSel.Y, npcSel.Z, npcSel.Facing);
                else if (hasCounter) SetCoordLabels(counterCoordX, counterCoordY, counterCoordZ, counterCoordRot, current.NewCounter.X, current.NewCounter.Y, current.NewCounter.Z, current.NewCounter.Facing);
                else SetCoordLabels(counterCoordX, counterCoordY, counterCoordZ, counterCoordRot, null, null, null, null);
            }
            RefreshToolbarLockAndCoords();
        }
        void Say(string s) { status.Text = s; }
        // ---------------- start ----------------
        /// <summary>Locates the PSU DATA folder, loads reference sheets, reads MongoDB missions/lobbies, and populates UI lists.</summary>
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
            CounterChoice.AddFromSheets();      // counters newer than the server's last start; Open fills the picker (added 2026-12-23)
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
        /// <summary>Configures columns and edit handlers for the Ranks, Enemy Kinds, Drops, and Rewards DataGridViews.</summary>
        void SetupGrids()
        {
            ranks.AllowUserToAddRows = ranks.AllowUserToDeleteRows = false;
            ranks.AutoGenerateColumns = true;
            var enemyCol = new DataGridViewComboBoxColumn { HeaderText = "Enemy", DataPropertyName = "Enemy", Name = "Enemy", FlatStyle = FlatStyle.Flat };
            foreach (var e in MissionData.Enemies) enemyCol.Items.Add(e.Id);
            kinds.Columns.Add(enemyCol);
            kinds.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Count", Name = "Count", FillWeight = 30 });
            // the enemy's colour and level (added 2026-12-23): an element it has no skin for plays as its own
            var elementCol = new DataGridViewComboBoxColumn { HeaderText = "Element", Name = "Element", FillWeight = 45, FlatStyle = FlatStyle.Flat, ToolTipText = "The same enemy in another element's colour. Empty: its own." };
            elementCol.Items.Add(""); foreach (var el in MissionData.ElementNames) elementCol.Items.Add(el);
            kinds.Columns.Add(elementCol);
            kinds.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Level +", Name = "Level", FillWeight = 34, ToolTipText = "Added to the rank's creature level for these enemies (may be below 0). Empty: the rank's own." });
            kinds.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Same wave", Name = "With", FillWeight = 34, ToolTipText = "In waves: this row comes out with the row above." });
            kinds.CellToolTipTextNeeded += (s, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 2 || !(kinds.Rows[e.RowIndex].Cells[0].Value is string who)) return;
                var skins = MissionData.SkinsOf(who, Math.Max(1, current?.Ranks.FirstOrDefault()?.EnemyLevel ?? 1));
                e.ToolTipText = skins.Count == 0 ? who + " has no other colours" : who + " also comes as " + string.Join(", ", skins);
            };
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
            drops.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Roll", Name = "Roll", FillWeight = 30, ToolTipText = "Rows with the same roll number share one roll: at most one of them drops. Empty = a roll of its own." });      // added 2026-12-22
            drops.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Table", Name = "Table", FillWeight = 30, ToolTipText = "Box rows: the box's drop table (list)." });
            var rk2 = new DataGridViewComboBoxColumn { HeaderText = "Rank", Name = "Rank", FillWeight = 40, FlatStyle = FlatStyle.Flat };
            foreach (var r in MissionData.Ranks) rk2.Items.Add(r);
            rewards.Columns.Add(rk2);
            rewards.Columns.Add(ItemCol());
            foreach (var g in new[] { drops, rewards, kinds }) g.DataError += (s, e) => e.ThrowException = false;
        }
        // ---------------- maps ----------------
        /// <summary>
        /// The map list in two folders (2026-11-15): "PSU Demo Base Game", the beta's own maps (DATA\Scene, Scene2), and "PSP DLC Maps",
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
                if (ModelImport.Reads(d.FileName)) { ImportModel(d.FileName); return; }      // a 3D model picked here comes in as Import model does (added 2026-12-24)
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
        /// <summary>Looks up and caches the parsed <see cref="MapData"/> for a map filename (e.g. "xf_sn_sn7005_00").</summary>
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
        /// <summary>Opens a dropdown menu to visually switch the 3D box/container model used for the active map in the editor without affecting in-game data.</summary>
        void ShowBoxModelPicker()
        {
            var md = sky.Map ?? CurrentMap();
            if (md == null) { Say("Select a map or mission block first to switch its visual box model."); return; }
            var cms = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new DarkColorTable()) };
            var autoItem = new ToolStripMenuItem("Auto (by each box's Model ID)") { Checked = md.BoxVisualIndex < 0 };
            autoItem.Click += (s, e) =>
            {
                md.BoxVisualIndex = -1;
                if (!sky.ShowBoxModels) { sky.ShowBoxModels = true; if (boxModelsBtn != null) boxModelsBtn.Checked = true; }
                sky.Invalidate();
                Say("Editor box model for " + md.File + ": Auto (by each box's Model ID; in-game models unchanged).");
            };
            cms.Items.Add(autoItem);
            cms.Items.Add(new ToolStripSeparator());
            var choices = md.GetBoxMeshChoices();
            for (int i = 0; i < choices.Count; i++)
            {
                int idx = i;
                var ch = choices[i];
                var item = new ToolStripMenuItem(ch.Label) { Checked = md.BoxVisualIndex == idx };
                item.Click += (s, e) =>
                {
                    md.BoxVisualIndex = idx;
                    if (!sky.ShowBoxModels) { sky.ShowBoxModels = true; if (boxModelsBtn != null) boxModelsBtn.Checked = true; }
                    sky.Invalidate();
                    Say("Editor visual box model for " + md.File + ": " + ch.Label + " (visual only; in-game models unchanged).");
                };
                cms.Items.Add(item);
            }
            cms.Show(boxModelPickBtn, new Point(0, boxModelPickBtn.Height));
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
        /// <summary>Creates a blank editable mission with default C-S2 rank rows and opens it in the editor.</summary>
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
        /// <summary>Duplicates the currently open mission under a new name for safe customization.</summary>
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
        /// <summary>Binds a <see cref="Mission"/> to all UI tabs, loads Block 1 into SkyView, and refreshes property grids.</summary>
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
            counterPick.ShowCounter(m.Counter);
            filling = false;
            FillNpcs();
            FillDrops();
            if (m.Blocks.Count > 0) { blocks.SelectedIndex = 0; ShowBlock(1); }
            else { sky.Mission = m; sky.Map = null; sky.Invalidate(); RefreshMissionLockAndCoords(); }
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
        /// <summary>Appends the map selected in the left tree as the next block of the active mission.</summary>
        void AddBlock()
        {
            if (current == null) NewMission();
            if (!(maps.SelectedNode?.Tag is MapItem mi)) return;
            if (mi.Psp && !mi.InGame) { Say("This PSP map isn't in the game's map folder yet: run the DLC Importer (dev folder) once, and it puts every PSP map there."); return; }
            PushMissionUndo();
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
        /// <summary>Moves the active block earlier (-1) or later (+1) in the mission's block sequence.</summary>
        void MoveBlock(int by)
        {
            int i = blocks.SelectedIndex, j = i + by;
            if (current == null || i < 0 || j < 0 || j >= current.Blocks.Count) return;
            PushMissionUndo();
            var b = current.Blocks[i]; current.Blocks[i] = current.Blocks[j]; current.Blocks[j] = b;
            foreach (var p in current.Enemies.Cast<Placed>().Concat(current.Boxes).Concat(current.Doors)) p.Block = p.Block == i + 1 ? j + 1 : p.Block == j + 1 ? i + 1 : p.Block;
            foreach (var p in current.Models) p.Block = p.Block == i + 1 ? j + 1 : p.Block == j + 1 ? i + 1 : p.Block;      // imported models go with their block (added 2026-12-24)
            RefreshBlocks();
            blocks.SelectedIndex = j;
        }
        /// <summary>Removes the current block from the mission and renumbers subsequent blocks and objects.</summary>
        void RemoveBlock()
        {
            int i = blocks.SelectedIndex;
            if (current == null || i < 0) return;
            if (MessageBox.Show(this, "Remove block " + (i + 1) + " and everything placed in it?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            PushMissionUndo();
            current.Blocks.RemoveAt(i);
            current.Enemies.RemoveAll(p => p.Block == i + 1); current.Boxes.RemoveAll(p => p.Block == i + 1); current.Doors.RemoveAll(p => p.Block == i + 1);
            foreach (var p in current.Enemies.Cast<Placed>().Concat(current.Boxes).Concat(current.Doors)) if (p.Block > i + 1) p.Block--;
            current.Models.RemoveAll(p => p.Block == i + 1); foreach (var p in current.Models) if (p.Block > i + 1) p.Block--;      // and its imported models (added 2026-12-24)
            RefreshBlocks();
            ShowBlock(Math.Min(i + 1, current.Blocks.Count));
        }
        /// <summary>Switches SkyView and the inspector to block number <paramref name="n"/> (1-based).</summary>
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
            RefreshMissionLockAndCoords();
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
            foreach (var t in current.Models.Where(x => x.Block == Block)) things.Items.Add(t);      // imported models (added 2026-12-22)
            if (keep != null && things.Items.Contains(keep)) things.SelectedItem = keep;
            filling = false;
        }
        void Select(object o)
        {
            sky.Selected = o;
            sky.Invalidate();
            if (o is Block b) { tabs.SelectedIndex = 1; blockGrid.SelectedObject = b; RefreshMissionLockAndCoords(); return; }
            if (o is NewCounter) { tabs.SelectedIndex = 4; RefreshMissionLockAndCoords(); return; }
            if (o is Npc n) { tabs.SelectedIndex = 4; npcs.SelectedItem = n; RefreshMissionLockAndCoords(); return; }
            if (o == null) { RefreshMissionLockAndCoords(); return; }
            tabs.SelectedIndex = 2;
            var shown = o is FenceEnd fe ? fe.Fence : o;          // post B: its fence's settings
            filling = true; things.SelectedItem = shown; filling = false;
            MapData.Shown = MapFor(current.Blocks[Math.Max(0, Math.Min(current.Blocks.Count, (shown as Placed)?.Block ?? Block) - 1)].Map);       // its pick-lists are that map's own models
            thingGrid.SelectedObject = shown;
            thingGrid.Enabled = true;
            FillKinds(o as EnemyGroup);
            RefreshMissionLockAndCoords();
        }
        void FillKinds(EnemyGroup g)
        {
            filling = true;
            kinds.Rows.Clear();
            kinds.Enabled = g != null;
            sequencing.Enabled = g != null;
            sequencing.Checked = g?.Sequencing ?? false;
            sequenceMode.SelectedIndex = g?.SequenceMode == SequencingMode.Waves ? 1 : 0;
            sequenceMode.Visible = sequencing.Checked;
            if (g != null) foreach (var k in g.Enemies) kinds.Rows.Add(MissionData.Enemies.Any(e => e.Id == k.Enemy) ? k.Enemy : null, k.Count, k.Element ?? "", k.Level != 0 ? (object)k.Level : null, k.With);
            filling = false;
        }
        void ReadKinds()
        {
            if (filling || !(thingGrid.SelectedObject is EnemyGroup g)) return;
            g.Enemies = kinds.Rows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow && r.Cells[0].Value != null)
                .Select(r => new EnemyKind { Enemy = (string)r.Cells[0].Value, Count = int.TryParse(Convert.ToString(r.Cells[1].Value), out int c) ? Math.Max(1, c) : 1, Element = r.Cells[2].Value as string ?? "",
                    Level = int.TryParse(Convert.ToString(r.Cells[3].Value), out int lv) ? Math.Max(-200, Math.Min(200, lv)) : 0, With = r.Cells[4].Value is bool same && same }).ToList();
            thingGrid.Refresh(); FillThings(); sky.Invalidate();
        }
        string NextId(string stem, IEnumerable<string> have)
        {
            var set = new HashSet<string>(have);
            for (int i = 1; ; i++) if (!set.Contains(stem + i)) return stem + i;
        }
        /// <summary>
        /// The Laser fence tool (2026-11-15): a fence from where the drag started to where it ended, and its terminal beside the middle of it on
        /// the side the block's player spawn is (where players come from), facing the fence. It opens with the first key of this block no other fence
        /// or door uses, or key 0.
        /// </summary>
        void AddFence(float ax, float ay, float az, float bx, float by, float bz)
        {
            if (current == null || current.Blocks.Count == 0 || sky.BlockNumber <= 0) { Say("Pick a block of the mission first (Blocks tab)."); return; }
            float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            if (len < 10) { Say("Press where the laser fence starts, drag to where it ends and let go."); return; }
            var md = CurrentMap();
            // 2026-11-23: each map's own fence (Neudaiz's Mizuraki maps: posts 3-5, walls 0, 1, 3, terminal 1), read from its objects (MapData.Things)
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
            PushMissionUndo();
            var b = current.Blocks[Block - 1];
            float mx = (ax + bx) / 2, mz = (az + bz) / 2, nx = -(bz - az) / len, nz = (bx - ax) / len;
            if ((b.X - mx) * nx + (b.Z - mz) * nz < 0) { nx = -nx; nz = -nz; }        // the spawn's side
            float tx = mx + nx * 40, tz = mz + nz * 40;
            int key = Enumerable.Range(0, MissionData.MaxKeyNumber + 1)
                .Where(n => !current.Fences.Any(f => f.Block == Block && f.OpensWithKey == n) && !current.Doors.Any(d => d.Block == Block && d.OpensWithKey == n))
                .DefaultIfEmpty(-1).First();
            if (key < 0)
            {
                key = current.Keys.Where(k => k.Block == Block && k.Number >= 0 && k.Number <= MissionData.MaxKeyNumber)
                    .Select(k => k.Number).OrderBy(n => n).DefaultIfEmpty(-1).First();
                if (key < 0) { Say("All 13 key numbers are assigned to doors or fences. Place a matching key before adding another fence."); return; }
            }
            float faY = MapData.NormalizeY(ay), fbY = MapData.NormalizeY(by);
            var fs = new FenceSpot { Id = NextId("b" + Block + "-fence-", current.Fences.Select(o => o.Id)), Block = Block, X = ax, Y = faY, Z = az, EndX = bx, EndY = fbY, EndZ = bz, OpensWithKey = key,
                Model = known ? posts[0] : 0, Wall = known ? walls[0] : 0 };
            fs.Terminal.Model = known ? terminals[0] : 0;
            fs.Terminal.Block = Block; fs.Terminal.X = tx; fs.Terminal.Z = tz; fs.Terminal.Y = MapData.NormalizeY(md?.Ground(tx, tz, ay) ?? ay);
            fs.Terminal.Facing = (float)(Math.Atan2(mx - tx, mz - tz) * 180 / Math.PI);
            current.Fences.Add(fs);
            FillThings(); Select(fs);
            bool hasKey = current.Keys.Any(k => k.Block == Block && k.Number == key);
            Say(fs.Label + " placed (" + len.ToString("0") + " long), its terminal beside it. Drag the terminal or post B with Select / move. " +
                (hasKey ? "Key " + key + " of this block opens it." : "Now place key " + key + " with Key: a player who takes it opens the fence at the terminal."));
        }
        /// <summary>Creates or moves a placed mission object (spawn, enemies, box, key, door, warp, scenery, counter, NPC) at world (x, y, z).</summary>
        void PlaceAt(float x, float y, float z)
        {
            y = MapData.NormalizeY(y);                 // Normalize Height ON: clean near-zero floor noise (< 1e-4) to 0 while keeping elevated floor Y
            if (lobbyMode) { PlaceInLobby(x, y, z); return; }
            if (current == null) return;
            PushMissionUndo();
            string tool = sky.Tool;
            if (sky.BlockNumber <= 0 && tool != "counter" && tool != "npc") { Say("Pick a block of the mission first (Blocks tab)."); return; }
            if (sky.BlockNumber > 0 && (tool == "counter" || tool == "npc")) { Say("Counters and NPCs stand in a lobby: pick one on the Counter tab and press Show this lobby."); return; }
            Placed made = null;
            switch (tool)
            {
                case "spawn":
                    var b = current.Blocks[Block - 1];
                    if (sky.IsItemLocked(b)) { Say("Block " + Block + " player spawn XYZ coordinates are locked (" + FormatLockIcon(true) + "). Unlock it before moving."); return; }
                    b.X = x; b.Y = y; b.Z = z; b.SpawnFrom = "set on the sky view";
                    blockGrid.Refresh(); RefreshMissionLockAndCoords(); sky.Invalidate();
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
                        // 2026-11-23/24: the block map's own checkpoints, healing pads, PP refills (each its own button) and scenery (sheets/map_objects.json tool 'object')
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
                        int number = Enumerable.Range(0, MissionData.MaxKeyNumber + 1)
                            .Where(n => !current.Keys.Any(o => o.Block == Block && o.Number == n)).DefaultIfEmpty(-1).First();
                        if (number < 0)
                        {
                            if (!(thingGrid.SelectedObject is KeySpot selected) || selected.Block != Block
                                || selected.Number < 0 || selected.Number > MissionData.MaxKeyNumber
                                || current.Keys.Count(o => o.Block == Block && o.Number == selected.Number) >= PsuServer.Generated.Zones.MaxPiecesPerKey)
                            {
                                Say("All 13 key numbers are used. Select a key with fewer than four pieces to place another piece.");
                                return;
                            }
                            number = selected.Number;
                        }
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
                        if (sky.IsItemLocked(d)) { Say(d.Label + " XYZ coordinates are locked (" + FormatLockIcon(true) + "). Unlock it before changing arrival."); return; }
                        d.ArriveX = x; d.ArriveY = y; d.ArriveZ = z;
                        thingGrid.Refresh(); RefreshMissionLockAndCoords(); sky.Invalidate();
                        Say(d.Id + " now sends players to " + x.ToString("0") + ", " + y.ToString("0") + ", " + z.ToString("0") + ".");
                    }
                    else Say("Select a warp pad first (Select / move, then click it), then Warp arrival and click where it sends players.");
                    return;
                case "counter":
                    if (sky.IsItemLocked(current.NewCounter)) { Say("Counter " + current.NewCounter.Number + " XYZ coordinates are locked (" + FormatLockIcon(true) + "). Unlock it before moving."); return; }
                    current.NewCounter.Use = true; current.NewCounter.Place = sky.LobbyPlace; current.NewCounter.X = x; current.NewCounter.Y = y; current.NewCounter.Z = z;
                    filling = true; useCounter.Checked = true; filling = false; counterGrid.Enabled = true; counterGrid.Refresh(); RefreshMissionLockAndCoords(); sky.Invalidate();
                    Say("The counter's door stands at " + x.ToString("0") + ", " + y.ToString("0") + ", " + z.ToString("0") + " in " + sky.LobbyPlace + ". Set the way it faces on the Counter tab.");
                    return;
                case "npc":
                    var n = new Npc { Place = sky.LobbyPlace, Block = 0, X = x, Y = y, Z = z, Model = MissionData.NpcModels.FirstOrDefault().Model };
                    current.Npcs.Add(n);
                    FillNpcs(); npcs.SelectedItem = n; RefreshMissionLockAndCoords(); sky.Invalidate();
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
            var target = sky.Selected ?? things.SelectedItem;
            if (target == null) return;
            PushMissionUndo();
            switch (target)
            {
                case EnemyGroup g: current.Enemies.Remove(g); break;
                case BoxSpot b: current.Boxes.Remove(b); break;
                case DoorSpot d: current.Doors.Remove(d); break;
                case KeySpot k: current.Keys.Remove(k); break;
                case FenceSpot f: current.Fences.Remove(f); break;
                case TerminalSpot t: current.Fences.Remove(t.Fence); break;        // a fence and its terminal go together
                case FenceEnd fe: current.Fences.Remove(fe.Fence); break;
                case ThingSpot th: current.Things.Remove(th); break;
                case ModelSpot mo: current.Models.Remove(mo); break;      // an imported model (added 2026-12-22)
                case Npc n: current.Npcs.Remove(n); FillNpcs(); break;
                default: return;
            }
            sky.Selected = null; thingGrid.SelectedObject = null;
            FillThings(); RefreshMissionLockAndCoords(); sky.Invalidate();
        }
        MapData CurrentMap() => current == null || current.Blocks.Count == 0 ? null : MapFor(current.Blocks[Block - 1].Map);
        bool CanChange() { if (current == null || current.Blocks.Count == 0) return false; return true; }
        /// <summary>Runs <see cref="Auto.Boxes"/> to suggest breakable containers near enemy groups in the active block.</summary>
        void AutoBoxes()
        {
            var md = CurrentMap();
            if (!CanChange() || md == null || md.Tris.Count == 0) return;
            PushMissionUndo();
            int n = Auto.Boxes(current, Block, md).Count;
            FillThings(); sky.Invalidate();
            Say(n + " boxes placed on open ground by the enemy groups of block " + Block + ". Move or delete any you don't want.");
        }
        /// <summary>Runs <see cref="Auto.Doors"/> to place entry/exit doors at the ends of the block's walking routes.</summary>
        void AutoDoors()
        {
            var md = CurrentMap();
            if (!CanChange() || md == null) return;
            if (md.Route.Count == 0) { Say("This map has no walking routes to put doors on: place them by hand."); return; }
            PushMissionUndo();
            var add = Auto.Doors(current, Block, md);
            FillThings(); sky.Invalidate();
            Say(add.Count == 0 ? "Block " + Block + " already has its doors." : add.Count + " doors placed at the ends of block " + Block + "'s routes (" + string.Join(", ", add.Select(a => a.Kind)) + "). Move them to the real doorways.");
        }
        /// <summary>Runs <see cref="Auto.FillBlock"/> to populate missing spawn, doors, enemies, and boxes in the active block.</summary>
        void AutoFill()
        {
            var md = CurrentMap();
            if (!CanChange() || md == null) return;
            PushMissionUndo();
            string said = Auto.FillBlock(current, Block, md, (float)wake.Value, (float)walk.Value);
            blockGrid.Refresh(); FillThings(); RefreshMissionLockAndCoords(); sky.Invalidate();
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
            RefreshMissionLockAndCoords();
            Say("Lobby " + l.Name + ": Place Counter or NPC, then click. Blocks tab takes you back to the mission's blocks.");
        }
        // ---------------- drops and rewards ----------------
        void FillDrops()
        {
            drops.Rows.Clear(); rewards.Rows.Clear();
            if (current == null) return;
            string ItemText(string code) { var i = MissionData.Items.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase)); return i.Code == null ? null : i.Code + "  " + i.Name; }
            var fromCol = (DataGridViewComboBoxColumn)drops.Columns["From"];
            foreach (var f in current.Drops.Select(d => d.From).Distinct()) if (!fromCol.Items.Contains(f)) fromCol.Items.Add(f);      // a box entry past 0 and 1 (added 2026-12-22)
            foreach (var d in current.Drops) drops.Rows.Add(d.Kind, d.From, ItemText(d.Item), d.Percent, d.Amount, d.AmountMax > 0 ? (object)d.AmountMax : null, d.Rank,
                d.Roll > 0 ? (object)d.Roll : null, d.Kind == "box" ? (object)d.Table : null);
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
                    Rank = Convert.ToString(r.Cells["Rank"].Value ?? "All"),
                    Roll = int.TryParse(Convert.ToString(r.Cells["Roll"].Value), out int ro) ? ro : 0, Table = int.TryParse(Convert.ToString(r.Cells["Table"].Value), out int tb) ? tb : 0 };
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
        /// Map > This map's objects (2026-11-23): what the shown block's beta map carries ready to place, from its own object list (MapData.Things,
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
                if (k == null || k.ModelBase < 0) item.ForeColor = DarkMuted;
                list.Items.Add(item);
            }
            var note = new Label { Dock = DockStyle.Top, Height = 54, Padding = new Padding(6),
                Text = "What this map carries ready to place. \"Number to use\" is what that object's Model takes, and the tool that places it: Box, Door, Laser fence (posts, walls, terminal) or " +
                       "Checkpoint, Healing pad, PP refill or Scenery. Grey rows are placed by the server itself (warps, save point) or not placeable yet (switches, cannons and traps)." };
            f.Controls.Add(list); f.Controls.Add(note);
            ApplyDarkTheme(f);
            f.ShowDialog(this);
        }
        /// <summary>Runs <see cref="MissionData.Check"/> and displays blocking errors or warnings found in the current mission.</summary>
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
            if (!ModelsReady()) return;      // imported models converted for the game (ModelSpots.cs, added 2026-12-24)
            foreach (var g in new[] { ranks, kinds, drops, rewards }) g.EndEdit();
            ReadKinds();
            var off = FloorNotes(false);
            if (off.Count > 0)
            {
                var put = MessageBox.Show(this, off.Count + " things stand well above or below the floor players walk on, so players can't reach them (a door or way out up there never opens):\n\n" +
                    string.Join("\n", off.Take(12)) + (off.Count > 12 ? "\n..." : "") + "\n\nPut them on the floor now?", "Save", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (put == DialogResult.Cancel) return;
                if (put == DialogResult.Yes) { FloorNotes(true); blockGrid.Refresh(); thingGrid.Refresh(); RefreshMissionLockAndCoords(); sky.Invalidate(); }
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
        /// <summary>Shows a Critical red Yes/No confirmation before restoring original data so unsaved or saved progress is not lost by mistake.</summary>
        bool ConfirmRestoreOriginal() =>
            MessageBox.Show(
                this,
                "Would you like to restore original? This will delete your progress and restore the previously saved original state.",
                "Restore server's original",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Error,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        /// <summary>A server mission's saved version taken out of MongoDB: the server plays its own again from its next start.</summary>
        void RestoreOriginal()
        {
            if (current == null || !current.ServerOwn) { Say("Pick one of the server's own missions (Unsafe Passage, Mad Creatures, Plains Overlord): only they have an original to restore."); return; }
            bool hasUndo = undoStack.Any(u => !u.LobbyMode && u.TargetMission == current);
            if (!current.Changed && current.SavedAs == null && !hasUndo) { Say(current.Name + " is still the server's own: there is nothing to restore."); return; }
            if (!ConfirmRestoreOriginal()) return;
            if (current.Changed || current.SavedAs != null)
            {
                try { MissionData.Delete(current.Name, true, current.HadOwnDrops, current.City); }
                catch (Exception e) { MessageBox.Show(this, "Restoring failed: " + e.Message, Text); return; }
            }
            string name = current.Name;
            undoStack.RemoveAll(u => !u.LobbyMode && u.TargetMission == current);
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
        /// a door up on a corridor's roof never opens (2026-11-13: Unsafe Passage's way out and end door). With put, each is set on that floor.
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
                foreach (var p in current.Enemies.Cast<Placed>().Concat(current.Boxes).Concat(current.Doors).Concat(current.Keys).Concat(current.Fences).Concat(current.Fences.Select(f => (Placed)f.Terminal)).Where(p => p.Block == i + 1))
                {
                    var f = md.Ground(p.X, p.Z, p.Y);
                    if (!f.HasValue || Math.Abs(f.Value - p.Y) <= 30) continue;
                    notes.Add("block " + (i + 1) + ": " + p.Label + " is " + Math.Abs(p.Y - f.Value).ToString("0") + (p.Y > f.Value ? " up" : " down"));
                    if (put) p.Y = MapData.NormalizeY(f.Value);
                }
                foreach (var fn in current.Fences.Where(fn => fn.Block == i + 1))
                {
                    var f = md.Ground(fn.EndX, fn.EndZ, fn.EndY);
                    if (!f.HasValue || Math.Abs(f.Value - fn.EndY) <= 30) continue;
                    notes.Add("block " + (i + 1) + ": Post B of " + fn.Id + " is " + Math.Abs(fn.EndY - f.Value).ToString("0") + (fn.EndY > f.Value ? " up" : " down"));
                    if (put) fn.EndY = MapData.NormalizeY(f.Value);
                }
            }
            return notes;
        }
        /// <summary>Deletes a custom mission from MongoDB (or restores a server-owned mission back to its original).</summary>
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

        // ---------------- 32-step Undo & Ctrl+Z support ----------------
        /// <summary>Global Win32 keyboard filter so Ctrl+Z triggers <see cref="Undo"/> even when SkyView, PropertyGrid, or DataGridView holds focus.</summary>
        sealed class UndoKeyFilter : IMessageFilter
        {
            readonly MainForm owner;
            public UndoKeyFilter(MainForm owner) { this.owner = owner; }
            public bool PreFilterMessage(ref Message m)
            {
                const int WM_KEYDOWN = 0x0100;
                if (m.Msg != WM_KEYDOWN || Form.ActiveForm != owner) return false;
                if ((Control.ModifierKeys & Keys.Control) != Keys.Control || (Control.ModifierKeys & Keys.Alt) != 0) return false;
                if ((Keys)(int)m.WParam != Keys.Z) return false;
                var focused = Control.FromHandle(m.HWnd);
                if (focused is TextBoxBase tb && tb.CanUndo) return false; // Preserve native text undo while editing text inside an active TextBox
                owner.Undo();
                return true;
            }
        }
        /// <summary>Captures an Undo snapshot before a PropertyGrid edit by briefly reverting to OldValue, pushing, and re-applying the new value.</summary>
        void CaptureGridUndo(PropertyGrid grid, PropertyValueChangedEventArgs e)
        {
            var prop = e.ChangedItem?.PropertyDescriptor;
            if (prop == null || grid.SelectedObject == null) { if (lobbyMode) PushLobbyUndo(); else PushMissionUndo(); return; }
            var newVal = prop.GetValue(grid.SelectedObject);
            try
            {
                prop.SetValue(grid.SelectedObject, e.OldValue);
                if (lobbyMode) PushLobbyUndo(); else PushMissionUndo();
                prop.SetValue(grid.SelectedObject, newVal);
            }
            catch { if (lobbyMode) PushLobbyUndo(); else PushMissionUndo(); }
        }
        /// <summary>Pushes an entry onto the 32-step Undo stack, evicting the oldest entry if the cap is exceeded.</summary>
        void PushUndoEntry(UndoEntry entry)
        {
            undoStack.Add(entry);
            while (undoStack.Count > MaxUndoSteps) undoStack.RemoveAt(0);
        }
        /// <summary>Captures the active Mission's current state onto the 32-step Undo stack before a mutation.</summary>
        void PushMissionUndo()
        {
            if (filling || current == null) return;
            PushUndoEntry(new UndoEntry { LobbyMode = false, TargetMission = current, MissionSnap = CloneMission(current), BlockIndex = blocks.SelectedIndex });
        }
        /// <summary>Captures the active Lobby Editor state onto the 32-step Undo stack before a mutation.</summary>
        void PushLobbyUndo()
        {
            if (filling) return;
            PushUndoEntry(new UndoEntry { LobbyMode = true, LobbySnap = LobbyData.SnapshotThings(), LobbyChanged = LobbyData.Changed, LobbyId = Lobby?.Id });
        }
        /// <summary>Restores the most recent state from the 32-step Undo stack (invoked by Ctrl+Z, Edit > Undo, and MainForm.Aero.cs Quick Access Undo).</summary>
        public void Undo()
        {
            for (int i = undoStack.Count - 1; i >= 0; i--)
            {
                if (undoStack[i].LobbyMode != lobbyMode) continue;
                var entry = undoStack[i];
                undoStack.RemoveAt(i);
                if (entry.LobbyMode)
                {
                    LobbyData.RestoreSnapshot(entry.LobbySnap, entry.LobbyChanged);
                    if (!string.IsNullOrEmpty(entry.LobbyId))
                    {
                        int idx = LobbyData.Lobbies.FindIndex(l => l.Id == entry.LobbyId);
                        if (idx >= 0 && lobbyList.SelectedIndex != idx) lobbyList.SelectedIndex = idx;
                    }
                    sky.Selected = null;
                    lobbyGrid.SelectedObject = null;
                    FillLobbyThings();
                    RefreshLobbyLockAndCoords();
                    sky.Invalidate();
                    int leftLobby = undoStack.Count(u => u.LobbyMode);
                    Say("Undone lobby change (" + leftLobby + " / " + MaxUndoSteps + " undo steps remaining).");
                    return;
                }
                if (entry.TargetMission == null) return;
                CopyMissionState(entry.MissionSnap, entry.TargetMission);
                current = entry.TargetMission;
                if (missions.SelectedItem != current && missions.Items.Contains(current))
                {
                    filling = true;
                    missions.SelectedItem = current;
                    filling = false;
                }
                Open(current);
                if (entry.BlockIndex >= 0 && entry.BlockIndex < current.Blocks.Count)
                {
                    blocks.SelectedIndex = entry.BlockIndex;
                    ShowBlock(entry.BlockIndex + 1);
                }
                int leftMission = undoStack.Count(u => !u.LobbyMode);
                Say("Undone (" + leftMission + " / " + MaxUndoSteps + " undo steps remaining).");
                return;
            }
            Say("Nothing left to undo (up to " + MaxUndoSteps + " steps tracked).");
        }
        /// <summary>Creates a deep clone of a <see cref="Mission"/> without circular-reference issues on FenceSpot.Terminal/End.</summary>
        static Mission CloneMission(Mission src)
        {
            var dst = new Mission();
            CopyMissionState(src, dst);
            return dst;
        }
        /// <summary>Copies all editable fields and collections from <paramref name="src"/> into <paramref name="dst"/> for Undo restoration.</summary>
        static void CopyMissionState(Mission src, Mission dst)
        {
            dst.Name = src.Name; dst.City = src.City; dst.Counter = src.Counter; dst.Location = src.Location;
            dst.Orders = src.Orders; dst.ClearText = src.ClearText; dst.Quest = src.Quest; dst.MaxRank = src.MaxRank;
            dst.FinishTo = src.FinishTo; dst.CancelTo = src.CancelTo; dst.Enabled = src.Enabled; dst.GuardiansList = src.GuardiansList;
            dst.ServerOwn = src.ServerOwn; dst.Changed = src.Changed; dst.HadOwnDrops = src.HadOwnDrops; dst.SavedAs = src.SavedAs; dst.RandomLayouts = src.RandomLayouts; dst.Layouts = src.Layouts;
            dst.NewCounter = new NewCounter
            {
                Use = src.NewCounter.Use, Number = src.NewCounter.Number, Place = src.NewCounter.Place,
                X = src.NewCounter.X, Y = src.NewCounter.Y, Z = src.NewCounter.Z, Facing = src.NewCounter.Facing, Locked = src.NewCounter.Locked,
                Name = src.NewCounter.Name, Text = src.NewCounter.Text, Background = src.NewCounter.Background
            };
            dst.Ranks = src.Ranks.Select(r => new RankRow
            {
                Rank = r.Rank, RequiredLevel = r.RequiredLevel, EnemyLevel = r.EnemyLevel, Reward = r.Reward,
                PartyMin = r.PartyMin, PartyMax = r.PartyMax, EnemyHpPercent = r.EnemyHpPercent, EnemyDamagePercent = r.EnemyDamagePercent, EnemyExpPercent = r.EnemyExpPercent
            }).ToList();
            dst.Blocks = src.Blocks.Select(b => new Block
            {
                Map = b.Map, Title = b.Title, Music = b.Music, X = b.X, Y = b.Y, Z = b.Z, Facing = b.Facing,
                SpawnLocked = b.SpawnLocked, SpawnFrom = b.SpawnFrom, Boss = b.Boss
            }).ToList();
            dst.Enemies = src.Enemies.Select(g => new EnemyGroup
            {
                Id = g.Id, Block = g.Block, X = g.X, Y = g.Y, Z = g.Z, Facing = g.Facing, Locked = g.Locked,
                Wake = g.Wake, Walk = g.Walk, FromBox = g.FromBox, Sequencing = g.Sequencing, SequenceMode = g.SequenceMode,
                Enemies = g.Enemies.Select(e => e.Copy()).ToList()
            }).ToList();
            dst.Boxes = src.Boxes.Select(b => new BoxSpot
            {
                Id = b.Id, Block = b.Block, X = b.X, Y = b.Y, Z = b.Z, Facing = b.Facing, Locked = b.Locked,
                Model = b.Model, Hits = b.Hits, DropTable = b.DropTable, DropType = b.DropType, Slot = b.Slot, ShowFlag = b.ShowFlag
            }).ToList();
            dst.Doors = src.Doors.Select(d => new DoorSpot
            {
                Id = d.Id, Block = d.Block, X = d.X, Y = d.Y, Z = d.Z, Facing = d.Facing, Locked = d.Locked,
                Kind = d.Kind, Model = d.Model, ArriveX = d.ArriveX, ArriveY = d.ArriveY, ArriveZ = d.ArriveZ, ArriveFacing = d.ArriveFacing,
                Radius = d.Radius, AfterFight = d.AfterFight, OpensWithKey = d.OpensWithKey
            }).ToList();
            dst.Keys = src.Keys.Select(k => new KeySpot
            {
                Id = k.Id, Block = k.Block, X = k.X, Y = k.Y, Z = k.Z, Facing = k.Facing, Locked = k.Locked,
                Number = k.Number, Appears = k.Appears, Fight = k.Fight, Box = k.Box, Reach = k.Reach, OpenReach = k.OpenReach
            }).ToList();
            dst.Things = src.Things.Select(t => new ThingSpot
            {
                Id = t.Id, Block = t.Block, X = t.X, Y = t.Y, Z = t.Z, Facing = t.Facing, Locked = t.Locked,
                Kind = t.Kind, Model = t.Model, Scale = t.Scale
            }).ToList();
            dst.Fences = src.Fences.Select(f =>
            {
                var nf = new FenceSpot
                {
                    Id = f.Id, Block = f.Block, X = f.X, Y = f.Y, Z = f.Z, Facing = f.Facing, Locked = f.Locked,
                    OpensWithKey = f.OpensWithKey, Model = f.Model, Wall = f.Wall, Reach = f.Reach, EndX = f.EndX, EndY = f.EndY, EndZ = f.EndZ
                };
                nf.Terminal.Block = f.Terminal.Block; nf.Terminal.X = f.Terminal.X; nf.Terminal.Y = f.Terminal.Y; nf.Terminal.Z = f.Terminal.Z;
                nf.Terminal.Facing = f.Terminal.Facing; nf.Terminal.Locked = f.Terminal.Locked; nf.Terminal.Model = f.Terminal.Model;
                return nf;
            }).ToList();
            dst.Drops = src.Drops.Select(d => new DropRow
            {
                From = d.From, Kind = d.Kind, Item = d.Item, Name = d.Name, Percent = d.Percent, Amount = d.Amount, AmountMax = d.AmountMax, Rank = d.Rank, Roll = d.Roll, Table = d.Table
            }).ToList();
            dst.Rewards = src.Rewards.Select(r => new RewardRow { Rank = r.Rank, Item = r.Item, Name = r.Name }).ToList();
            dst.Npcs = src.Npcs.Select(n => new Npc
            {
                Place = n.Place, Block = n.Block, X = n.X, Y = n.Y, Z = n.Z, Facing = n.Facing, Locked = n.Locked, Model = n.Model
            }).ToList();
        }
    }
}
