using System;                              // Core CLR types (Math, StringComparison)
using System.Collections.Generic;          // List<T>, Dictionary<K,V>, HashSet<T> for lobby entities and dirty tracking
using System.ComponentModel;               // PropertyGrid attributes ([Category], [Description], TypeConverter)
using System.Globalization;                // CultureInfo.InvariantCulture for parsing coordinates and MongoDB fields
using System.IO;                           // File path helpers for server settings and reference sheets
using System.Linq;                         // LINQ queries for filtering lobby items, warps, counters, and clerks
using System.Web.Script.Serialization;     // JavaScriptSerializer for serializing lobby edits and Talk rows
using PsuServer.Data;                      // Shared MongoDB wrapper (MongoLite)

namespace MissionImporter
{
    // The Lobby editor (2026-11-21): the people, mission counters and shop clerks of the server's lobbies. NPCs and counters go into
    // MongoDB's "<db>-Lobbies" (server/Data/LobbyEdits.cs reads them as it starts); clerks into the shops' database's "Shop Counters".
    /// <summary>Something standing in a lobby: the sky view draws and moves these like a block's things.</summary>
    public abstract class LobbyThing : Placed
    {
        [Browsable(false)] public new int Block { get; set; }
        [Category("Where"), ReadOnly(true), Description("The lobby it stands in.")] public string Place { get; set; } = "";
        /// <summary>A mission's own (shown, changed in the Mission editor).</summary>
        [Browsable(false)] public virtual bool Fixed => false;
        [Browsable(false)] public virtual bool CanDelete => true;
    }
    /// <summary>A custom non-player character placed in a lobby via the Lobby Editor.</summary>
    public sealed class LobbyNpc : LobbyThing
    {
        [Category("NPC"), Description("A name for it here (only the editor shows it).")] public string Name { get; set; } = "";
        [Category("NPC"), Description("Its look: a model number from dev/NPCs.json (0-229).")] public int Model { get; set; }
        [Category("NPC"), Description("How that model looks (dev/NPCs.json).")] public string Looks => LobbyData.LookOf(Model);
        [Browsable(false)] public string Id { get; set; } = "";
        public override string Label => "NPC " + (Name.Length > 0 ? Name : Id) + " (model " + Model + ")";
    }
    /// <summary>PropertyGrid dropdown restricting counter city names to Clyez City, Parum, or Neudaiz.</summary>
    public sealed class CityConverter : StringConverter
    {
        public override bool GetStandardValuesSupported(ITypeDescriptorContext c) => true;
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext c) => true;
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext c) => new StandardValuesCollection(new[] { "Clyez City", "Parum", "Neudaiz" });
    }
    /// <summary>A mission counter the Lobby editor made: a door in the lobby that opens its list.</summary>
    public sealed class LobbyCounter : LobbyThing
    {
        [Category("Counter"), Description("Its number. Missions pick it by this number (the Mission tab's Counter), so each counter has its own: 1-255, not one the server or a mission already has.")] public int Number { get; set; }
        [Category("Counter"), Description("Which city's missions it lists. Saving a mission at this counter sets the mission's city to this one.")] [TypeConverter(typeof(CityConverter))] public string City { get; set; } = "Clyez City";
        [Category("Counter"), Description("Its title in the counter's window. Two lines fit (press Enter between them).")] [Editor(typeof(System.ComponentModel.Design.MultilineStringEditor), typeof(System.Drawing.Design.UITypeEditor))] public string Name { get; set; } = "Mission Counter";
        [Category("Counter"), Description("Its words under the title (four short lines fit).")] [Editor(typeof(System.ComponentModel.Design.MultilineStringEditor), typeof(System.Drawing.Design.UITypeEditor))] public string Text { get; set; } = "";
        [Category("Counter"), Description("The picture behind its list: 0 the Colony, 1 Parum, 2 Moatoob, 3 Neudaiz; 4-7 a logo.")] public int Background { get; set; }
        [Category("Counter"), Description("The counter whose missions it lists. Its own number (the usual), or another counter's to be a second way into that list.")] public int ListsMissionsOf { get; set; }
        [Browsable(false)] public string Id { get; set; } = "";
        public override string Label => "Counter " + Number + " " + Name.Replace("\n", " ").Replace("\r", "");
    }
    /// <summary>One of the server's own mission counters: it can be moved, turned and renamed; Restore puts it back.</summary>
    public sealed class ServerCounter : LobbyThing
    {
        [Category("Counter"), ReadOnly(true), Description("The server's counter number (missions name it by this).")] public int Number { get; set; }
        [Category("Counter"), ReadOnly(true)] public string City { get; set; } = "";
        [Category("Counter"), Description("Its title in the counter's window. Two lines fit (press Enter between them).")] [Editor(typeof(System.ComponentModel.Design.MultilineStringEditor), typeof(System.Drawing.Design.UITypeEditor))] public string Name { get; set; } = "";
        [Category("Counter"), Description("Its words under the title.")] [Editor(typeof(System.ComponentModel.Design.MultilineStringEditor), typeof(System.Drawing.Design.UITypeEditor))] public string Text { get; set; } = "";
        [Category("Counter"), Description("The picture behind its list: 0 the Colony, 1 Parum, 2 Moatoob, 3 Neudaiz; 4-7 a logo.")] public int Background { get; set; }
        [Browsable(false)] public string Id { get; set; } = "";
        [Browsable(false)] public ServerCounter Original { get; set; }
        [Browsable(false)] public override bool CanDelete => false;
        public override string Label => "Counter " + Number + " " + Name.Replace("\n", " ").Replace("\r", "") + " (the server's)";
        public bool SameAs(ServerCounter o) => Near(X, o.X) && Near(Y, o.Y) && Near(Z, o.Z) && Near(Facing, o.Facing) && Name == o.Name && Text == o.Text && Background == o.Background;
        internal static bool Near(float a, float b) => Math.Abs(a - b) < 0.05f;
    }
    /// <summary>A shop clerk (the server's shops): moved, turned, another look or greeting. The counter in front moves with them.</summary>
    public sealed class ShopClerk : LobbyThing
    {
        [Category("Clerk"), ReadOnly(true), Description("The shop.")] public string Shop { get; set; } = "";
        [Category("Clerk"), Description("Its look: a model number from dev/NPCs.json. Clerks with the shop moves look right behind a counter.")] public int Model { get; set; }
        [Category("Clerk"), Description("How that model looks (dev/NPCs.json).")] public string Looks => LobbyData.LookOf(Model);
        [Category("Clerk"), Description("Which of the game's 10 greetings it says (0-9).")] public int Greeting { get; set; }
        [Browsable(false)] public string Id { get; set; } = "";
        [Browsable(false)] public ShopClerk Original { get; set; }      // the sheet's (Restore)
        [Browsable(false)] public ShopClerk Loaded { get; set; }        // as the database had it (only changes are written)
        [Browsable(false)] public override bool CanDelete => false;
        public override string Label => "Clerk " + Shop;
        public bool SameAs(ShopClerk o) => ServerCounter.Near(X, o.X) && ServerCounter.Near(Y, o.Y) && ServerCounter.Near(Z, o.Z) && ServerCounter.Near(Facing, o.Facing) && Model == o.Model && Greeting == o.Greeting;
    }
    /// <summary>PropertyGrid dropdown listing all valid non-mission lobby/room place IDs for warp destinations.</summary>
    public sealed class PlaceConverter : StringConverter
    {
        public override bool GetStandardValuesSupported(ITypeDescriptorContext c) => true;
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext c) => true;
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext c) =>
            new StandardValuesCollection(PsuServer.Generated.Zones.Maps.Where(m => m.Kind != "mission").Select(m => m.Id).Distinct().ToArray());
    }
    /// <summary>
    /// A warp zone (sheets/exits.json): walking into its circle sends the player to another place, where they arrive at its arrival spot.
    /// The server's own: moved, made bigger or smaller, sent elsewhere; Put back undoes it.
    /// </summary>
    public sealed class WarpExit : LobbyThing
    {
        [Browsable(false)] public new float Facing { get => base.Facing; set => base.Facing = value; }
        [Browsable(false)] public new float Y { get => base.Y; set => base.Y = value; }
        [Category("Warp zone"), ReadOnly(true)] public string Id { get; set; } = "";
        [Category("Warp zone"), Description("How far from its middle a player is in it.")] public float Radius { get; set; }
        [Category("Warp zone"), Description("The lowest height it counts from: a player below this (on a floor under it) isn't in it. Dragging it sets this a little under the floor there.")] public float LowestHeight { get; set; }
        [Category("Arrival"), Description("Where it sends them (a place id).")] [TypeConverter(typeof(PlaceConverter))] public string GoesTo { get => Arrival.Place; set => Arrival.Place = value; }
        [Category("Arrival"), Description("Where they arrive. In a lobby you can also drag its green arrow there.")] public float ArriveX { get => Arrival.X; set => Arrival.X = value; }
        [Category("Arrival")] public float ArriveY { get => Arrival.Y; set => Arrival.Y = value; }
        [Category("Arrival")] public float ArriveZ { get => Arrival.Z; set => Arrival.Z = value; }
        [Category("Arrival"), Description("The way they face as they arrive, in degrees (0 = toward +Z).")] public float ArriveFacing { get => Arrival.Facing; set => Arrival.Facing = value; }
        [Browsable(false)] public WarpArrival Arrival { get; set; }
        [Browsable(false)] public WarpExit Original { get; set; }
        [Browsable(false)] public bool IsNew => Original == null;
        [Browsable(false)] public override bool CanDelete => IsNew;
        public override string Label => (IsNew ? "New warp" : "Warp") + " to " + GoesTo + " (" + Id + ")";
        public bool SameAs(WarpExit o) => o != null && ServerCounter.Near(X, o.X) && ServerCounter.Near(Z, o.Z) && ServerCounter.Near(Radius, o.Radius) && ServerCounter.Near(LowestHeight, o.LowestHeight) && GoesTo == o.GoesTo
            && ServerCounter.Near(ArriveX, o.ArriveX) && ServerCounter.Near(ArriveY, o.ArriveY) && ServerCounter.Near(ArriveZ, o.ArriveZ) && ServerCounter.Near(ArriveFacing, o.ArriveFacing);
    }
    /// <summary>Where a warp zone's players arrive: shown (and dragged) in the place it sends them to.</summary>
    public sealed class WarpArrival : LobbyThing
    {
        [Category("Arrival"), ReadOnly(true), Description("The warp zone that sends players here.")] public string From => Exit?.Id + " in " + Exit?.Place;
        [Browsable(false)] public WarpExit Exit { get; set; }
        [Browsable(false)] public override bool CanDelete => false;
        public override string Label => "Arrival from " + Exit?.Place + " (" + Exit?.Id + ")";
    }
    /// <summary>A transporter cube (sheets/objects.json uni-cube): using it opens the game's "where do you want to go" list.</summary>
    public sealed class TransporterCube : LobbyThing
    {
        [Category("Cube"), ReadOnly(true)] public string Id { get; set; } = "";
        /// <summary>Off: the game draws no cube (its first setting 255), but players can still use it. Added 2026-12-21.</summary>
        [Category("Cube"), Description("Off: the cube is invisible in the game, but players can still walk up and use it.")] public bool Visible { get; set; } = true;
        /// <summary>A Colony lift button (sheets/lifts.json): its list is the other floors. Copies stay lift buttons. Added 2026-12-21.</summary>
        [Category("Cube"), ReadOnly(true), Description("A lift button: its list is the Colony's other floors (sheets/lifts.json).")] public bool Lift { get; set; }
        [Browsable(false)] public TransporterCube Original { get; set; }
        [Browsable(false)] public bool IsNew => Original == null;
        [Browsable(false)] public override bool CanDelete => IsNew;
        public override string Label => (IsNew ? "New " : "") + (Lift ? "lift button" : "transporter cube") + (Visible ? "" : ", invisible") + " (" + Id + ")";
        public bool SameAs(TransporterCube o) => o != null && ServerCounter.Near(X, o.X) && ServerCounter.Near(Y, o.Y) && ServerCounter.Near(Z, o.Z) && ServerCounter.Near(Facing, o.Facing) && Visible == o.Visible;
    }
    /// <summary>Where a Colony lift button's players arrive on its floor (sheets/lifts.json arrive), dragged like a warp's arrival. Added 2026-12-21.</summary>
    public sealed class LiftArrival : LobbyThing
    {
        [Category("Arrival"), ReadOnly(true), Description("The lift stop (sheets/lifts.json) whose players arrive here, from any other floor's lift.")] public string Lift { get; set; } = "";
        [Browsable(false)] public LiftArrival Original { get; set; }
        [Browsable(false)] public override bool CanDelete => false;
        public override string Label => "Lift arrival (" + Lift + ")";
        public bool SameAs(LiftArrival o) => o != null && ServerCounter.Near(X, o.X) && ServerCounter.Near(Y, o.Y) && ServerCounter.Near(Z, o.Z) && ServerCounter.Near(Facing, o.Facing);
    }
    /// <summary>A weapon grinding station the Lobby editor made: a clerk and the grind counter in front, as the Grinder Room's.</summary>
    public sealed class GrinderStation : LobbyThing
    {
        [Category("Grinder"), Description("Its name here (and in the server's log when someone uses it).")] public string Name { get; set; } = "Weapon Grinding";
        [Category("Grinder"), Description("The clerk's look: a model number from dev/NPCs.json. 80 and 81 are the blue-capped clerks of the Grinder Room, with the shop moves.")] public int Model { get; set; } = 80;
        [Category("Grinder"), Description("How that model looks (dev/NPCs.json).")] public string Looks => LobbyData.LookOf(Model);
        [Category("Grinder"), Description("Which of the game's 10 greetings the clerk says (0-9).")] public int Greeting { get; set; }
        [Browsable(false)] public string Id { get; set; } = "";
        public override string Label => "Grinder " + Name + " (" + Id + ")";
    }
    /// <summary>A saved mission's own counter or NPC: shown so nothing is placed on top of it; changed in the Mission editor.</summary>
    public sealed class MissionMark : LobbyThing
    {
        [Category("From a mission"), ReadOnly(true)] public string Mission { get; set; } = "";
        [Category("From a mission"), ReadOnly(true)] public string What { get; set; } = "";
        [Browsable(false)] public override bool Fixed => true;
        [Browsable(false)] public override bool CanDelete => false;
        public override string Label => What + " of " + Mission + " (Mission editor)";
    }
    /// <summary>Where the server looks for them: the same names as server/Data/LobbyEdits.cs.</summary>
    static class LobbyEdits { public const string Database = "-Lobbies", NpcList = "NPCs", CounterList = "Counters", WarpList = "Warps", GrinderList = "Grinders", TalkList = "Talk"; }
    /// <summary>Summary metadata and default entrance transform for a lobby map listed in the Lobby Editor.</summary>
    public sealed class LobbyInfo
    {
        public string Id, Name, File;
        public float X, Y, Z, Facing;
        public override string ToString() => Name + "   (" + Id + ")";
    }
    /// <summary>Loads, validates, restores, and saves all lobby edits (NPCs, counters, warps, cubes, grinders, clerks, and talk) to MongoDB.</summary>
    public static class LobbyData
    {
        public static List<LobbyInfo> Lobbies = new List<LobbyInfo>();
        public static List<LobbyThing> Things = new List<LobbyThing>();
        static readonly List<ServerCounter> sheetCounters = new List<ServerCounter>();
        static readonly List<ShopClerk> sheetClerks = new List<ShopClerk>();
        static readonly List<WarpExit> sheetExits = new List<WarpExit>();
        static readonly List<TransporterCube> sheetCubes = new List<TransporterCube>();
        static readonly List<LiftArrival> sheetLiftArrivals = new List<LiftArrival>();      // sheets/lifts.json arrive spots (added 2026-12-21)
        static HashSet<string> savedWarps = new HashSet<string>(), savedGrinders = new HashSet<string>();
        static HashSet<string> savedNpcs = new HashSet<string>(), savedCounters = new HashSet<string>();
        static HashSet<int> loadedNumbers = new HashSet<int>();         // the lobby counters' numbers as MongoDB had them (dev/Missions.json lists them as counters too)
        public static bool Changed;
        /// <summary>What each talking NPC says (talk_npcs.json id): as MongoDB's "Talk" has it, else the sheets'. TalkEditor.cs.</summary>
        public static Dictionary<string, TalkSetup> Talk = new Dictionary<string, TalkSetup>();
        static HashSet<string> savedTalk = new HashSet<string>();
        const string ShopsDatabase = "-Shops", ShopCounters = "Shop Counters";
        const string NpcHowTo = "One row a person standing in a lobby (made with the Level Editor's Lobby editor): place = the lobby's id, model = a number from dev/NPCs.json, x y z facing = where they stand and the way they face (degrees). The server reads this as it starts.";
        const string CounterHowTo = "One row a mission counter in a lobby (Level Editor, Lobby editor). server true: one of the server's own counters (its _id the server's door), moved or renamed; delete the row to put it back. " +
            "Otherwise a new counter: number = the one missions pick (1-255, its own), city = whose missions it lists, missionsFrom = the counter whose list it shows (its own number unless it is a second way into another's), name and text its window's words, background 0-7. The server reads this as it starts.";
        static readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static List<object> Arr(object o) => (o as System.Collections.ArrayList)?.Cast<object>().ToList() ?? (o as object[])?.ToList() ?? new List<object>();
        static Dictionary<string, object> Obj(object o) => o as Dictionary<string, object> ?? new Dictionary<string, object>();
        static string S(Dictionary<string, object> d, string k, string otherwise = "") => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : otherwise;
        static float Fl(object o) { try { return Convert.ToSingle(o, CultureInfo.InvariantCulture); } catch { return 0; } }
        static float Fl(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Fl(v) : 0;
        static int In(Dictionary<string, object> d, string k, int otherwise = 0) => d.TryGetValue(k, out var v) && v != null ? (int)Math.Round(Fl(v)) : otherwise;
        static bool Bo(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null && S(d, k).Equals("True", StringComparison.OrdinalIgnoreCase);
        static (float, float, float) At(Dictionary<string, object> d) { var a = Arr(d.TryGetValue("at", out var v) ? v : null); return a.Count == 3 ? (Fl(a[0]), Fl(a[1]), Fl(a[2])) : (0, 0, 0); }
        /// <summary>Resolves a numeric NPC model ID to its descriptive look string from dev/NPCs.json.</summary>
        public static string LookOf(int model) { var m = MissionData.NpcModels.FirstOrDefault(n => n.Model == model); return m.Look ?? "not a model in dev/NPCs.json"; }
        /// <summary>The lobbies and what the server puts in them, from its sheets (compiled in, the same tables the server has): the "as the server has it".</summary>
        public static void LoadSheets()
        {
            Lobbies.Clear(); sheetCounters.Clear(); sheetClerks.Clear(); sheetExits.Clear(); sheetCubes.Clear(); sheetLiftArrivals.Clear();
            var G = PsuServer.Generated.Zones.Maps;
            bool IsLobby(string place) => G.Any(m => m.Id == place && m.Kind == "lobby");
            foreach (var m in G.Where(m => m.Kind == "lobby").GroupBy(m => m.Id).Select(g => g.First()))
                Lobbies.Add(new LobbyInfo { Id = m.Id, Name = string.IsNullOrEmpty(m.Title) ? m.Name : m.Title, File = m.File, X = m.X, Y = m.Y, Z = m.Z, Facing = m.Dir });
            foreach (var d in PsuServer.Generated.Zones.Doors.Where(d => IsLobby(d.Place)))
            {
                var r = PsuServer.Generated.Counters.Rows.FirstOrDefault(c => c.Number == d.Counter && (c.List == "missions" || c.List == "guardians"));
                if (r != null) sheetCounters.Add(new ServerCounter { Id = d.Id, Place = d.Place, Number = d.Counter, City = r.City, Name = r.Name, Text = r.Text, Background = r.Background, X = d.X, Y = d.Y, Z = d.Z, Facing = d.Ry });
            }
            foreach (var r in PsuServer.Generated.Shops.Rows.Where(r => IsLobby(r.Place)))
                sheetClerks.Add(new ShopClerk { Id = r.Id, Place = r.Place, Shop = r.Name, Model = r.Model, Greeting = r.Clerk, X = r.X, Y = r.Y, Z = r.Z, Facing = r.Ry });
            foreach (var e in PsuServer.Generated.Zones.Exits.Where(e => IsLobby(e.Place)))
            {
                var w = new WarpExit { Id = e.Id, Place = e.Place, X = e.X, Y = e.Low + 10, Z = e.Z, Radius = e.Radius, LowestHeight = e.Low };
                w.Arrival = new WarpArrival { Exit = w, Place = e.To, X = e.ToX, Y = e.ToY, Z = e.ToZ, Facing = e.ToDir };
                sheetExits.Add(w);
            }
            foreach (var o in PsuServer.Generated.Zones.Objects.Where(o => IsLobby(o.Place) && (o.Kind == "uni-cube" || o.Kind == "lift")))      // lift buttons too (lifts.json, added 2026-12-21)
                sheetCubes.Add(new TransporterCube { Id = o.Id, Place = o.Place, X = o.X, Y = o.Y, Z = o.Z, Facing = o.Ry, Visible = o.I >= 0 && o.I <= 9, Lift = o.Kind == "lift" });
            foreach (var l in PsuServer.Generated.Zones.Lifts.Where(l => IsLobby(l.Place)))
                sheetLiftArrivals.Add(new LiftArrival { Lift = l.Id, Place = l.Place, X = l.ArriveX, Y = l.ArriveY, Z = l.ArriveZ, Facing = l.ArriveDir });
        }
        static WarpExit Clone(WarpExit w)
        {
            var c = new WarpExit { Id = w.Id, Place = w.Place, X = w.X, Y = w.Y, Z = w.Z, Radius = w.Radius, LowestHeight = w.LowestHeight, Locked = w.Locked };
            c.Arrival = new WarpArrival { Exit = c, Place = w.Arrival.Place, X = w.Arrival.X, Y = w.Arrival.Y, Z = w.Arrival.Z, Facing = w.Arrival.Facing, Locked = w.Arrival.Locked };
            return c;
        }
        static TransporterCube Clone(TransporterCube t) => new TransporterCube { Id = t.Id, Place = t.Place, X = t.X, Y = t.Y, Z = t.Z, Facing = t.Facing, Locked = t.Locked, Visible = t.Visible, Lift = t.Lift };
        static ServerCounter Clone(ServerCounter c) => new ServerCounter { Id = c.Id, Place = c.Place, Number = c.Number, City = c.City, Name = c.Name, Text = c.Text, Background = c.Background, X = c.X, Y = c.Y, Z = c.Z, Facing = c.Facing, Locked = c.Locked };
        static ShopClerk Clone(ShopClerk c) => new ShopClerk { Id = c.Id, Place = c.Place, Shop = c.Shop, Model = c.Model, Greeting = c.Greeting, X = c.X, Y = c.Y, Z = c.Z, Facing = c.Facing, Locked = c.Locked };
        /// <summary>Everything in the lobbies: the server's counters and clerks with MongoDB's changes, the Lobby editor's NPCs and counters, and the saved missions' own.</summary>
        public static void Load(IEnumerable<Mission> missions)
        {
            Things.Clear(); savedNpcs.Clear(); savedCounters.Clear(); loadedNumbers.Clear();
            List<Dictionary<string, object>> npcRows, counterRows, clerkRows;
            List<Dictionary<string, object>> warpRows;
            List<Dictionary<string, object>> grinderRows;
            List<Dictionary<string, object>> talkRows;
            using (var db = MissionData.Db(LobbyEdits.Database)) { npcRows = db.All(LobbyEdits.NpcList); counterRows = db.All(LobbyEdits.CounterList); warpRows = db.All(LobbyEdits.WarpList); grinderRows = db.All(LobbyEdits.GrinderList); talkRows = db.All(LobbyEdits.TalkList); }
            Talk.Clear(); savedTalk.Clear();
            foreach (var n in PsuServer.Generated.Counters.TalkNpcs)
            {
                var row = talkRows.FirstOrDefault(r => S(r, "_id") == n.Id);
                Talk[n.Id] = row != null ? TalkSetup.FromRow(n, row) : TalkSetup.FromSheets(n);
                if (row != null) savedTalk.Add(n.Id);
            }
            savedWarps.Clear(); savedGrinders.Clear();
            using (var shops = MissionData.Db(ShopsDatabase)) clerkRows = shops.All(ShopCounters);
            foreach (var o in sheetCounters)
            {
                var c = Clone(o); c.Original = o;
                var row = counterRows.FirstOrDefault(r => S(r, "_id") == o.Id && S(r, "server") == "True");
                if (row != null)
                {
                    c.X = Fl(row, "x"); c.Y = Fl(row, "y"); c.Z = Fl(row, "z"); c.Facing = Fl(row, "facing"); c.Locked = Bo(row, "locked");
                    c.Name = S(row, "name", c.Name); c.Text = S(row, "text", c.Text); c.Background = In(row, "background", c.Background);
                    savedCounters.Add(o.Id);
                }
                Things.Add(c);
            }
            foreach (var r in counterRows.Where(r => S(r, "server") != "True"))
            {
                var c = new LobbyCounter { Id = S(r, "_id"), Place = S(r, "place"), Number = In(r, "number"), City = S(r, "city", "Clyez City"), Name = S(r, "name"), Text = S(r, "text"),
                    Background = In(r, "background"), X = Fl(r, "x"), Y = Fl(r, "y"), Z = Fl(r, "z"), Facing = Fl(r, "facing"), Locked = Bo(r, "locked") };
                c.ListsMissionsOf = In(r, "missionsFrom", c.Number);
                savedCounters.Add(c.Id); loadedNumbers.Add(c.Number);
                Things.Add(c);
            }
            foreach (var r in npcRows)
            {
                Things.Add(new LobbyNpc { Id = S(r, "_id"), Name = S(r, "name"), Place = S(r, "place"), Model = In(r, "model"), X = Fl(r, "x"), Y = Fl(r, "y"), Z = Fl(r, "z"), Facing = Fl(r, "facing"), Locked = Bo(r, "locked") });
                savedNpcs.Add(S(r, "_id"));
            }
            foreach (var o in sheetClerks)
            {
                var c = Clone(o); c.Original = o;
                var row = clerkRows.FirstOrDefault(r => S(r, "_id") == o.Id);
                if (row != null)
                {
                    c.X = row.ContainsKey("x") ? Fl(row, "x") : c.X; c.Y = row.ContainsKey("y") ? Fl(row, "y") : c.Y; c.Z = row.ContainsKey("z") ? Fl(row, "z") : c.Z;
                    c.Facing = row.ContainsKey("facing") ? Fl(row, "facing") : c.Facing; c.Locked = Bo(row, "locked"); c.Model = In(row, "model", c.Model); c.Greeting = In(row, "greeting", c.Greeting);
                }
                c.Loaded = Clone(c);
                Things.Add(c);
            }
            foreach (var o in sheetExits)
            {
                var w = Clone(o); w.Original = o;
                var row = warpRows.FirstOrDefault(r => S(r, "_id") == o.Id && S(r, "kind") == "exit");
                if (row != null)
                {
                    w.X = Fl(row, "x"); w.Z = Fl(row, "z"); w.Radius = Fl(row, "radius"); w.LowestHeight = Fl(row, "low"); w.Y = w.LowestHeight + 10; w.Locked = Bo(row, "locked");
                    w.GoesTo = S(row, "to", w.GoesTo); w.ArriveX = Fl(row, "arriveX"); w.ArriveY = Fl(row, "arriveY"); w.ArriveZ = Fl(row, "arriveZ"); w.ArriveFacing = Fl(row, "arriveFacing");
                    w.Arrival.Locked = Bo(row, "arriveLocked");
                    savedWarps.Add(o.Id);
                }
                Things.Add(w); Things.Add(w.Arrival);
            }
            foreach (var o in sheetCubes)
            {
                var c = Clone(o); c.Original = o;
                var row = warpRows.FirstOrDefault(r => S(r, "_id") == o.Id && S(r, "kind") == "cube");
                if (row != null) { c.X = Fl(row, "x"); c.Y = Fl(row, "y"); c.Z = Fl(row, "z"); c.Facing = Fl(row, "facing"); c.Locked = Bo(row, "locked"); if (row.ContainsKey("hidden")) c.Visible = !Bo(row, "hidden"); savedWarps.Add(o.Id); }
                Things.Add(c);
            }
            foreach (var o in sheetLiftArrivals)       // a lift's arrival: its own row, else moved with its button as the server does (LobbyEdits), added 2026-12-21
            {
                var a = new LiftArrival { Lift = o.Lift, Place = o.Place, X = o.X, Y = o.Y, Z = o.Z, Facing = o.Facing, Original = o };
                var row = warpRows.FirstOrDefault(r => S(r, "_id") == ArrivalId(o.Lift) && S(r, "kind") == "liftArrive");
                var cubeRow = warpRows.FirstOrDefault(r => S(r, "_id") == o.Lift && S(r, "kind") == "cube");
                var cube = sheetCubes.FirstOrDefault(q => q.Id == o.Lift);
                if (row != null) { a.X = Fl(row, "x"); a.Y = Fl(row, "y"); a.Z = Fl(row, "z"); a.Facing = Fl(row, "facing"); a.Locked = Bo(row, "locked"); savedWarps.Add(ArrivalId(o.Lift)); }
                else if (cubeRow != null && cube != null) { a.X += Fl(cubeRow, "x") - cube.X; a.Y += Fl(cubeRow, "y") - cube.Y; a.Z += Fl(cubeRow, "z") - cube.Z; }
                Things.Add(a);
            }
            foreach (var r in warpRows.Where(r => S(r, "new") == "True"))
            {
                if (S(r, "kind") == "exit")
                {
                    var w = new WarpExit { Id = S(r, "_id"), Place = S(r, "place"), X = Fl(r, "x"), Z = Fl(r, "z"), Radius = Fl(r, "radius"), LowestHeight = Fl(r, "low"), Locked = Bo(r, "locked") };
                    w.Y = w.LowestHeight + 10;
                    w.Arrival = new WarpArrival { Exit = w, Place = S(r, "to"), X = Fl(r, "arriveX"), Y = Fl(r, "arriveY"), Z = Fl(r, "arriveZ"), Facing = Fl(r, "arriveFacing"), Locked = Bo(r, "arriveLocked") };
                    Things.Add(w); Things.Add(w.Arrival);
                }
                else if (S(r, "kind") == "cube")
                    Things.Add(new TransporterCube { Id = S(r, "_id"), Place = S(r, "place"), X = Fl(r, "x"), Y = Fl(r, "y"), Z = Fl(r, "z"), Facing = Fl(r, "facing"), Locked = Bo(r, "locked"), Visible = !Bo(r, "hidden"), Lift = Bo(r, "lift") });
                savedWarps.Add(S(r, "_id"));
            }
            foreach (var r in grinderRows)
            {
                Things.Add(new GrinderStation { Id = S(r, "_id"), Place = S(r, "place"), Name = S(r, "name", "Weapon Grinding"), Model = In(r, "model", 80), Greeting = In(r, "greeting"), X = Fl(r, "x"), Y = Fl(r, "y"), Z = Fl(r, "z"), Facing = Fl(r, "facing"), Locked = Bo(r, "locked") });
                savedGrinders.Add(S(r, "_id"));
            }
            foreach (var m in missions)
            {
                if (m.NewCounter.Use)
                    Things.Add(new MissionMark { Mission = m.Name, What = "Counter " + m.NewCounter.Number, Place = m.NewCounter.Place, X = m.NewCounter.X, Y = m.NewCounter.Y, Z = m.NewCounter.Z, Facing = m.NewCounter.Facing, Locked = m.NewCounter.Locked });
                foreach (var n in m.Npcs) Things.Add(new MissionMark { Mission = m.Name, What = "NPC model " + n.Model, Place = n.Place, X = n.X, Y = n.Y, Z = n.Z, Facing = n.Facing, Locked = n.Locked });
            }
            Changed = false;
        }
        /// <summary>Captures a deep snapshot of <see cref="Things"/> (preserving WarpExit/Arrival links and server Original refs) for 32-step Undo.</summary>
        public static List<LobbyThing> SnapshotThings()
        {
            var copy = new List<LobbyThing>(Things.Count);
            var warpMap = new Dictionary<WarpExit, WarpExit>();
            foreach (var t in Things)
            {
                switch (t)
                {
                    case LobbyNpc n:
                        copy.Add(new LobbyNpc { Id = n.Id, Name = n.Name, Place = n.Place, Model = n.Model, X = n.X, Y = n.Y, Z = n.Z, Facing = n.Facing, Locked = n.Locked });
                        break;
                    case LobbyCounter c:
                        copy.Add(new LobbyCounter { Id = c.Id, Place = c.Place, Number = c.Number, City = c.City, Name = c.Name, Text = c.Text, Background = c.Background, ListsMissionsOf = c.ListsMissionsOf, X = c.X, Y = c.Y, Z = c.Z, Facing = c.Facing, Locked = c.Locked });
                        break;
                    case ServerCounter sc:
                        copy.Add(new ServerCounter { Id = sc.Id, Place = sc.Place, Number = sc.Number, City = sc.City, Name = sc.Name, Text = sc.Text, Background = sc.Background, X = sc.X, Y = sc.Y, Z = sc.Z, Facing = sc.Facing, Locked = sc.Locked, Original = sc.Original });
                        break;
                    case ShopClerk sk:
                        copy.Add(new ShopClerk { Id = sk.Id, Place = sk.Place, Shop = sk.Shop, Model = sk.Model, Greeting = sk.Greeting, X = sk.X, Y = sk.Y, Z = sk.Z, Facing = sk.Facing, Locked = sk.Locked, Original = sk.Original, Loaded = sk.Loaded });
                        break;
                    case WarpExit we:
                    {
                        var nw = new WarpExit { Id = we.Id, Place = we.Place, X = we.X, Y = we.Y, Z = we.Z, Radius = we.Radius, LowestHeight = we.LowestHeight, Locked = we.Locked, Original = we.Original };
                        if (we.Arrival != null)
                            nw.Arrival = new WarpArrival { Exit = nw, Place = we.Arrival.Place, X = we.Arrival.X, Y = we.Arrival.Y, Z = we.Arrival.Z, Facing = we.Arrival.Facing, Locked = we.Arrival.Locked };
                        warpMap[we] = nw;
                        copy.Add(nw);
                        break;
                    }
                    case WarpArrival _:
                        break; // Re-added below via warpMap to keep WarpExit <-> WarpArrival linked
                    case TransporterCube tc:
                        copy.Add(new TransporterCube { Id = tc.Id, Place = tc.Place, X = tc.X, Y = tc.Y, Z = tc.Z, Facing = tc.Facing, Locked = tc.Locked, Original = tc.Original, Visible = tc.Visible, Lift = tc.Lift });
                        break;
                    case GrinderStation gs:
                        copy.Add(new GrinderStation { Id = gs.Id, Place = gs.Place, Name = gs.Name, Model = gs.Model, Greeting = gs.Greeting, X = gs.X, Y = gs.Y, Z = gs.Z, Facing = gs.Facing, Locked = gs.Locked });
                        break;
                    case LiftArrival la:
                        copy.Add(new LiftArrival { Lift = la.Lift, Place = la.Place, X = la.X, Y = la.Y, Z = la.Z, Facing = la.Facing, Locked = la.Locked, Original = la.Original });
                        break;
                    case MissionMark mm:
                        copy.Add(new MissionMark { Mission = mm.Mission, What = mm.What, Place = mm.Place, X = mm.X, Y = mm.Y, Z = mm.Z, Facing = mm.Facing, Locked = mm.Locked });
                        break;
                }
            }
            foreach (var nw in warpMap.Values) if (nw.Arrival != null) copy.Add(nw.Arrival);
            return copy;
        }
        /// <summary>Restores <see cref="Things"/> and dirty state from an Undo snapshot.</summary>
        public static void RestoreSnapshot(List<LobbyThing> snap, bool changed)
        {
            Things.Clear();
            Things.AddRange(snap);
            Changed = changed;
        }
        /// <summary>Returns all lobby entities currently placed inside the specified lobby place ID.</summary>
        public static IEnumerable<LobbyThing> In(string place) => Things.Where(t => t.Place == place);
        /// <summary>The MongoDB row id of a lift's arrival (Warps, kind liftArrive). Added 2026-12-21.</summary>
        public static string ArrivalId(string lift) => lift + "-arrive";
        static string IdOf(LobbyThing t) => t is LobbyNpc n ? n.Id : t is LobbyCounter c ? c.Id : t is WarpExit w ? w.Id : t is TransporterCube q ? q.Id : t is GrinderStation g ? g.Id : null;
        /// <summary>Generates a unique lobby entity _id using the given prefix without colliding with saved MongoDB IDs.</summary>
        public static string NewId(string stem)
        {
            var taken = new HashSet<string>(Things.Select(IdOf).Where(x => x != null).Concat(savedNpcs).Concat(savedCounters).Concat(savedWarps).Concat(savedGrinders));
            for (int i = 1; ; i++) if (!taken.Contains(stem + i)) return stem + i;
        }
        /// <summary>The numbers taken by others: the server's counters, the missions' own, and what dev/Missions.json lists (less the Lobby editor's own, which it lists too).</summary>
        static HashSet<int> TakenNumbers(IEnumerable<Mission> missions)
        {
            var taken = new HashSet<int>(MissionData.Counters.Select(c => c.Number).Where(n => !loadedNumbers.Contains(n)));
            taken.UnionWith(sheetCounters.Select(c => c.Number));
            taken.UnionWith(missions.Where(m => m.NewCounter.Use).Select(m => m.NewCounter.Number));
            taken.Add(115);
            return taken;
        }
        /// <summary>Finds the lowest unused mission counter number (5-255, skipping reserved 115) for a new lobby counter.</summary>
        public static int FreeNumber(IEnumerable<Mission> missions)
        {
            var taken = TakenNumbers(missions);
            taken.UnionWith(Things.OfType<LobbyCounter>().Select(c => c.Number));
            for (int n = 5; n <= 255; n++) if (!taken.Contains(n)) return n;
            return 255;
        }
        /// <summary>What would stop the server taking the lobbies as they are.</summary>
        public static List<string> Check(IEnumerable<Mission> missions)
        {
            var p = new List<string>();
            var taken = TakenNumbers(missions);
            var lobbies = new HashSet<string>(Lobbies.Select(l => l.Id));
            foreach (var c in Things.OfType<LobbyCounter>())
            {
                if (c.Number < 1 || c.Number > 255 || c.Number == 115) p.Add(c.Label + ": its number must be 1-255 (not 115, the type counter).");
                else if (taken.Contains(c.Number)) p.Add(c.Label + ": number " + c.Number + " is already a counter (the server's or a mission's): pick another.");
                if (Things.OfType<LobbyCounter>().Count(o => o.Number == c.Number) > 1) p.Add(c.Label + ": two new counters share number " + c.Number + ".");
                if (!lobbies.Contains(c.Place)) p.Add(c.Label + ": \"" + c.Place + "\" is not a lobby.");
                if (c.Background < 0 || c.Background > 7) p.Add(c.Label + ": background is 0-7.");
                bool listsKnown = c.ListsMissionsOf == c.Number || sheetCounters.Any(s => s.Number == c.ListsMissionsOf) || MissionData.Counters.Any(k => k.Number == c.ListsMissionsOf) || Things.OfType<LobbyCounter>().Any(o => o.Number == c.ListsMissionsOf);
                if (!listsKnown) p.Add(c.Label + ": it lists the missions of counter " + c.ListsMissionsOf + ", which isn't a counter.");
            }
            foreach (var c in Things.OfType<ServerCounter>().Where(c => c.Background < 0 || c.Background > 7)) p.Add(c.Label + ": background is 0-7.");
            foreach (var w in Things.OfType<WarpExit>())
            {
                if (w.Radius < 5 || w.Radius > 500) p.Add(w.Label + ": its radius should be 5-500.");
                if (!PsuServer.Generated.Zones.Maps.Any(m => m.Id == w.GoesTo && m.Kind != "mission")) p.Add(w.Label + ": \"" + w.GoesTo + "\" isn't a lobby or room.");
            }
            foreach (var g in Things.OfType<GrinderStation>())
            {
                if (MissionData.NpcModels.Count > 0 && !MissionData.NpcModels.Any(m => m.Model == g.Model)) p.Add(g.Label + ": model " + g.Model + " is not in dev/NPCs.json.");
                if (g.Greeting < 0 || g.Greeting > 9) p.Add(g.Label + ": greeting is 0-9.");
            }
            foreach (var n in Things.OfType<LobbyNpc>())
                if (MissionData.NpcModels.Count > 0 && !MissionData.NpcModels.Any(m => m.Model == n.Model)) p.Add(n.Label + ": model " + n.Model + " is not in dev/NPCs.json.");
            foreach (var c in Things.OfType<ShopClerk>())
            {
                if (MissionData.NpcModels.Count > 0 && !MissionData.NpcModels.Any(m => m.Model == c.Model)) p.Add(c.Label + ": model " + c.Model + " is not in dev/NPCs.json.");
                if (c.Greeting < 0 || c.Greeting > 9) p.Add(c.Label + ": greeting is 0-9.");
            }
            return p;
        }
        static Dictionary<string, object> D(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1] is float f ? (double)f : kv[i + 1];
            return d;
        }
        /// <summary>Writes every lobby's NPCs and counters into MongoDB (rows taken out are deleted), and the clerks that changed into the shops' database.</summary>
        public static string Save()
        {
            int npcs = 0, counters = 0, clerks = 0, warps = 0, grinders = 0, talks = 0;
            using (var db = MissionData.Db(LobbyEdits.Database))
            {
                var keepNpcs = new HashSet<string>();
                foreach (var n in Things.OfType<LobbyNpc>())
                {
                    db.Replace(LobbyEdits.NpcList, n.Id, D("_id", n.Id, "name", n.Name, "place", n.Place, "model", n.Model, "x", n.X, "y", n.Y, "z", n.Z, "facing", n.Facing, "locked", n.Locked, "howTo", NpcHowTo));
                    keepNpcs.Add(n.Id); npcs++;
                }
                foreach (var gone in savedNpcs.Where(id => !keepNpcs.Contains(id)).ToList()) db.Delete(LobbyEdits.NpcList, gone);
                savedNpcs = keepNpcs;
                var keepCounters = new HashSet<string>();
                foreach (var c in Things.OfType<ServerCounter>().Where(c => !c.SameAs(c.Original)))
                {
                    db.Replace(LobbyEdits.CounterList, c.Id, D("_id", c.Id, "server", true, "place", c.Place, "number", c.Number, "x", c.X, "y", c.Y, "z", c.Z, "facing", c.Facing, "locked", c.Locked,
                        "name", c.Name.Replace("\r", ""), "text", c.Text.Replace("\r", ""), "background", c.Background, "howTo", CounterHowTo));
                    keepCounters.Add(c.Id); counters++;
                }
                foreach (var c in Things.OfType<LobbyCounter>())
                {
                    db.Replace(LobbyEdits.CounterList, c.Id, D("_id", c.Id, "server", false, "place", c.Place, "number", c.Number, "city", c.City, "missionsFrom", c.ListsMissionsOf,
                        "x", c.X, "y", c.Y, "z", c.Z, "facing", c.Facing, "locked", c.Locked, "name", c.Name.Replace("\r", ""), "text", c.Text.Replace("\r", ""), "background", c.Background, "howTo", CounterHowTo));
                    keepCounters.Add(c.Id); counters++;
                }
                foreach (var gone in savedCounters.Where(id => !keepCounters.Contains(id)).ToList()) db.Delete(LobbyEdits.CounterList, gone);
                const string WarpHowTo = "One row a warp zone (kind exit, sheets/exits.json) or transporter cube (kind cube, objects.json) of the server's, moved with the Level Editor's Lobby editor; _id is the server's. Delete the row to put it back. The server reads this as it starts.";
                var keepWarps = new HashSet<string>();
                foreach (var w in Things.OfType<WarpExit>().Where(w => w.IsNew || !w.SameAs(w.Original)))
                {
                    db.Replace(LobbyEdits.WarpList, w.Id, D("_id", w.Id, "kind", "exit", "new", w.IsNew, "place", w.Place, "x", w.X, "z", w.Z, "radius", w.Radius, "low", w.LowestHeight, "locked", w.Locked, "to", w.GoesTo,
                        "arriveX", w.ArriveX, "arriveY", w.ArriveY, "arriveZ", w.ArriveZ, "arriveFacing", w.ArriveFacing, "arriveLocked", w.Arrival.Locked, "howTo", WarpHowTo));
                    keepWarps.Add(w.Id); warps++;
                }
                foreach (var c in Things.OfType<TransporterCube>().Where(c => c.IsNew || !c.SameAs(c.Original)))
                {
                    db.Replace(LobbyEdits.WarpList, c.Id, D("_id", c.Id, "kind", "cube", "new", c.IsNew, "place", c.Place, "x", c.X, "y", c.Y, "z", c.Z, "facing", c.Facing, "locked", c.Locked, "hidden", !c.Visible, "lift", c.Lift, "howTo", WarpHowTo));
                    keepWarps.Add(c.Id); warps++;
                }
                foreach (var a in Things.OfType<LiftArrival>())      // a lift's arrival: kept as shown when it or its button moved (added 2026-12-21)
                {
                    var cube = Things.OfType<TransporterCube>().FirstOrDefault(q => q.Id == a.Lift);
                    if (a.SameAs(a.Original) && (cube == null || cube.SameAs(cube.Original))) continue;
                    db.Replace(LobbyEdits.WarpList, ArrivalId(a.Lift), D("_id", ArrivalId(a.Lift), "kind", "liftArrive", "lift", a.Lift, "place", a.Place, "x", a.X, "y", a.Y, "z", a.Z, "facing", a.Facing, "locked", a.Locked, "howTo", WarpHowTo));
                    keepWarps.Add(ArrivalId(a.Lift)); warps++;
                }
                foreach (var gone in savedWarps.Where(id => !keepWarps.Contains(id)).ToList()) db.Delete(LobbyEdits.WarpList, gone);
                savedWarps = keepWarps;
                const string GrinderHowTo = "One row a weapon grinding station (Level Editor, Lobby editor): a clerk (model from dev/NPCs.json, greeting 0-9) at x y z facing, with the grind counter in front of them as in the Grinder Room. The server reads this as it starts.";
                var keepGrinders = new HashSet<string>();
                foreach (var g in Things.OfType<GrinderStation>())
                {
                    db.Replace(LobbyEdits.GrinderList, g.Id, D("_id", g.Id, "place", g.Place, "name", g.Name, "model", g.Model, "greeting", g.Greeting, "x", g.X, "y", g.Y, "z", g.Z, "facing", g.Facing, "locked", g.Locked, "howTo", GrinderHowTo));
                    keepGrinders.Add(g.Id); grinders++;
                }
                foreach (var gone in savedGrinders.Where(id => !keepGrinders.Contains(id)).ToList()) db.Delete(LobbyEdits.GrinderList, gone);
                savedGrinders = keepGrinders;
                var keepTalk = new HashSet<string>();
                foreach (var kv in Talk)
                {
                    var sheet = TalkSetup.FromSheets(PsuServer.Generated.Counters.TalkNpcs.First(n => n.Id == kv.Key));
                    if (kv.Value.Key() == sheet.Key()) continue;            // as the server has it: no row
                    db.Replace(LobbyEdits.TalkList, kv.Key, kv.Value.ToRow());
                    keepTalk.Add(kv.Key); talks++;
                }
                foreach (var gone in savedTalk.Where(id => !keepTalk.Contains(id)).ToList()) db.Delete(LobbyEdits.TalkList, gone);
                savedTalk = keepTalk;
                savedCounters = keepCounters;
                loadedNumbers = new HashSet<int>(Things.OfType<LobbyCounter>().Select(c => c.Number));
            }
            using (var shops = MissionData.Db(ShopsDatabase))
                foreach (var c in Things.OfType<ShopClerk>().Where(c => !c.SameAs(c.Loaded)))
                {
                    shops.Set(ShopCounters, c.Id, D("x", c.X, "y", c.Y, "z", c.Z, "facing", c.Facing, "locked", c.Locked, "model", c.Model, "greeting", c.Greeting));
                    c.Loaded = Clone(c); clerks++;
                }
            Changed = false;
            return npcs + " NPCs, " + counters + " counters" + (warps > 0 ? ", " + warps + " warps and cubes" : "") + (grinders > 0 ? ", " + grinders + " grinders" : "") + (talks > 0 ? ", what " + talks + " talking NPC" + (talks == 1 ? "" : "s") + " say" : "") + (clerks > 0 ? ", " + clerks + " clerks changed" : "");
        }
        /// <summary>Puts one of the server's counters or clerks back as the server has it.</summary>
        public static bool Restore(LobbyThing t)
        {
            if (t is ServerCounter c) { var o = c.Original; c.X = o.X; c.Y = o.Y; c.Z = o.Z; c.Facing = o.Facing; c.Name = o.Name; c.Text = o.Text; c.Background = o.Background; return true; }
            if (t is WarpArrival a) t = a.Exit;
            if (t is LiftArrival la && la.Original != null) { var o = la.Original; la.X = o.X; la.Y = o.Y; la.Z = o.Z; la.Facing = o.Facing; return true; }
            if (t is WarpExit w && w.Original != null) { var o = w.Original; w.X = o.X; w.Y = o.Y; w.Z = o.Z; w.Radius = o.Radius; w.LowestHeight = o.LowestHeight; w.GoesTo = o.GoesTo; w.ArriveX = o.ArriveX; w.ArriveY = o.ArriveY; w.ArriveZ = o.ArriveZ; w.ArriveFacing = o.ArriveFacing; return true; }
            if (t is TransporterCube q && q.Original != null) { var o = q.Original; q.X = o.X; q.Y = o.Y; q.Z = o.Z; q.Facing = o.Facing; q.Visible = o.Visible; return true; }
            if (t is ShopClerk k) { var o = k.Original; k.X = o.X; k.Y = o.Y; k.Z = o.Z; k.Facing = o.Facing; k.Model = o.Model; k.Greeting = o.Greeting; return true; }
            return false;
        }
        /// <summary>Missions that list at a counter number (so deleting that counter leaves them nowhere).</summary>
        public static List<string> MissionsAt(int number, IEnumerable<Mission> missions) => missions.Where(m => !m.NewCounter.Use && m.Counter == number).Select(m => m.Name).Distinct().ToList();
    }
}
