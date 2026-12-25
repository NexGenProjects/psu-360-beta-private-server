using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// The Level Editor's Lobby editor (added 2026-11-21: "allows us to make npcs, counters, move them and so on in the server and save to
    /// mongo"), kept in MongoDB's "&lt;mongo_db&gt;-Lobbies" database:
    ///   "NPCs": one row a person standing in a lobby {_id, place, model, x, y, z, facing, name}: a TObjNpc with no shop, as a mission's NPCs.
    ///   "Counters": one row a mission counter {_id, place, number, x, y, z, facing, name, text, city, background, missionsFrom, server}.
    ///   A row with server true is one of the server's own counters (doors.json, its _id the door's id), moved or renamed; the others are new
    ///   counters, each a door in the lobby (doors.json's way: the game runs the player in and sends 0811 with its number) and a counters row,
    ///   listing the missions whose counter is missionsFrom (its own number unless set). Shop clerks are moved in the shops' database
    ///   ("Shop Counters", Storage.ShopCountersAt), which the editor writes directly.
    /// Read once as the server starts, before the imported missions (so a mission can name a lobby counter). A row that doesn't fit is left
    /// out with a line in the log; the rest still load.
    /// </summary>
    public static class LobbyEdits
    {
        public const string Database = "-Lobbies", NpcList = "NPCs", CounterList = "Counters", WarpList = "Warps", GrinderList = "Grinders";
        public const int LowestNumber = 1, HighestNumber = 255;     // counter numbers a new counter may take (115 is the type counter's)

        /// <summary>The sheets' counters and clerks as they were before anything moved them, for dev/Missions.json (the editor's "server's original").</summary>
        public static readonly List<(Zones.Door Door, Counters.Row Row)> SheetCounters = new List<(Zones.Door, Counters.Row)>();
        public static readonly List<Shops.Row> SheetClerks = new List<Shops.Row>();
        static readonly List<Shops.Row> npcs = new List<Shops.Row>();
        public static int NpcCount => npcs.Count;
        public static int CounterCount { get; private set; }
        public static int WarpCount { get; private set; }
        public static int GrinderCount { get; private set; }
        /// <summary>The Lobby editor's grinder stations are shops.json rows of their own: no row of theirs goes into the shops' database (Storage.SeedShopCounters), so the editor's place is the one that counts.</summary>
        public static bool Made(string id) => id.StartsWith("lobby-");

        /// <summary>The server's name for the Lobby editor's NPC with this _id.</summary>
        public static string NpcId(string id) => "lobby-npc-" + id;

        /// <summary>The lobby editor's people in a place.</summary>
        public static List<Shops.Row> NpcsAt(string place) => npcs.Where(n => n.Place == place).ToList();

        static bool IsLobby(string place) => Zones.Maps.Any(m => m.Id == place && m.Kind == "lobby");

        /// <summary>Remembers the sheets' lobby counters and clerks. Call before anything changes Zones.Doors or Counters.Rows.</summary>
        public static void TakeSheet()
        {
            if (SheetCounters.Count > 0 || SheetClerks.Count > 0) return;
            foreach (var d in Zones.Doors.Where(d => IsLobby(d.Place)))
            {
                var row = Counters.Rows.FirstOrDefault(c => c.Number == d.Counter && (c.List == "missions" || c.List == "guardians"));
                if (row != null) SheetCounters.Add((Copy(d), Copy(row)));
            }
            SheetClerks.AddRange(Shops.Rows.Where(r => IsLobby(r.Place)));
        }

        public static void Load(MongoLite db)
        {
            TakeSheet();
            npcs.Clear();
            foreach (var n in db.All(NpcList))
            {
                string id = Text(n, "_id"), place = Text(n, "place");
                int model = I(n, "model", -1);
                if (!IsLobby(place)) { Log.Warn("lobbies: NPC " + id + " left out: \"" + place + "\" is not a lobby"); continue; }
                if (model < 0 || model > 0xFFFF || Shops.NpcModels.Length > 0 && !Shops.NpcModels.Any(x => x.Model == model)) { Log.Warn("lobbies: NPC " + id + " left out: model " + model + " is not in dev/NPCs.json"); continue; }
                npcs.Add(new Shops.Row { Id = NpcId(id), Place = place, Model = model, Npc = model, X = F(n, "x"), Y = F(n, "y"), Z = F(n, "z"), Ry = F(n, "facing") });
            }

            CounterCount = 0;
            var doors = Zones.Doors.ToList();
            var rows = Counters.Rows.ToList();
            foreach (var c in db.All(CounterList).OrderBy(c => Text(c, "server") == "True" ? 0 : 1))
            {
                string id = Text(c, "_id"), place = Text(c, "place");
                float x = F(c, "x"), y = F(c, "y"), z = F(c, "z"), ry = F(c, "facing");
                if (Text(c, "server") == "True")
                {
                    int at = doors.FindIndex(d => d.Id == id);
                    if (at < 0 || !IsLobby(doors[at].Place)) { Log.Warn("lobbies: counter " + id + " left out: the server has no lobby counter by that name"); continue; }
                    var was = doors[at];
                    var door = Copy(was);
                    double turn = (ry - was.Ry) * Math.PI / 180, dx = was.BackX - was.X, dz = was.BackZ - was.Z;      // where a player leaving stands turns with the door
                    door.X = x; door.Y = y; door.Z = z; door.Ry = ry;
                    door.BackX = x + (float)(dx * Math.Cos(turn) + dz * Math.Sin(turn)); door.BackY = y + (was.BackY - was.Y); door.BackZ = z + (float)(-dx * Math.Sin(turn) + dz * Math.Cos(turn));
                    door.BackDir = ((was.BackDir + ry - was.Ry) % 360 + 360) % 360;
                    doors[at] = door;
                    int r = rows.FindIndex(q => q.Number == was.Counter && (q.List == "missions" || q.List == "guardians"));
                    if (r >= 0)
                    {
                        var row = Copy(rows[r]);
                        row.Name = Text(c, "name", row.Name); row.Text = Text(c, "text", row.Text); row.Background = Clamp(I(c, "background", row.Background), 0, 7, row.Background);
                        rows[r] = row;
                    }
                    CounterCount++;
                    continue;
                }
                int number = I(c, "number", -1), from = I(c, "missionsFrom", number);
                string city = Text(c, "city", "Clyez City");
                if (!IsLobby(place)) { Log.Warn("lobbies: counter " + id + " left out: \"" + place + "\" is not a lobby"); continue; }
                if (number < LowestNumber || number > HighestNumber || number == 115) { Log.Warn("lobbies: counter " + id + " left out: number " + number + " (use " + LowestNumber + "-" + HighestNumber + ", not 115)"); continue; }
                if (rows.Any(q => q.Number == number)) { Log.Warn("lobbies: counter " + id + " left out: number " + number + " is already a counter"); continue; }
                if (city != "Clyez City" && city != "Parum" && city != "Neudaiz") { Log.Warn("lobbies: counter " + id + " left out: city \"" + city + "\" (Clyez City, Parum or Neudaiz)"); continue; }
                int entry = 1 + doors.Where(d => d.Place == place).Select(d => d.Entry).Concat(Zones.Objects.Where(o => o.Place == place).Select(o => o.Entry)).DefaultIfEmpty(0).Max();
                if (entry > 0xFF) { Log.Warn("lobbies: counter " + id + " left out: " + place + " has no door numbers left"); continue; }
                rows.Add(new Counters.Row { Id = "lobby-counter-" + id, City = city, Name = Text(c, "name", "Mission Counter"), Text = Text(c, "text", ""), List = "missions",
                    Number = number, MissionsFrom = from, Background = Clamp(I(c, "background"), 0, 7, 0), CursorX = 640, CursorY = 425 });
                double rad = ry * Math.PI / 180;
                doors.Add(new Zones.Door { Id = "lobby-counter-door-" + id, Place = place, Only = "always", Counter = number, Entry = entry, Anim = 2, X = x, Y = y, Z = z, Ry = ry,
                    BackX = x - 40 * (float)Math.Sin(rad), BackY = y, BackZ = z - 40 * (float)Math.Cos(rad), BackDir = (ry + 180) % 360,
                    Box = new[] { 10f, 80f, 20f, 20f }, Move = new[] { 15f, 0f, 100f }, CameraBox = new[] { 0f, 150f, 20f, 150f }, CameraMove = new[] { 0f, 30f, -150f } });
                CounterCount++;
            }
            Zones.Doors = doors.ToArray();
            Counters.Rows = rows.ToArray();

            // "Warps": the server's warp zones (exits.json, kind exit) and transporter cubes (objects.json, kind cube), moved; _id is the server's
            WarpCount = 0;
            var exits = Zones.Exits;         // the server's rows are swapped in place; new ones are added after
            var objects = Zones.Objects;
            var newExits = new List<Zones.Exit>();
            var newObjects = new List<Zones.Obj>();
            foreach (var w in db.All(WarpList))
            {
                string id = Text(w, "_id"), kind = Text(w, "kind"), place = Text(w, "place");
                if (Text(w, "new") == "True")
                {
                    if (!IsLobby(place)) { Log.Warn("lobbies: new " + kind + " " + id + " left out: \"" + place + "\" is not a lobby"); continue; }
                    if (kind == "exit")
                    {
                        string to = Text(w, "to");
                        if (!Zones.Maps.Any(m => m.Id == to && m.Kind != "mission")) { Log.Warn("lobbies: new warp " + id + " left out: \"" + to + "\" is not a lobby or room"); continue; }
                        float radius = F(w, "radius", 25);
                        newExits.Add(new Zones.Exit { Id = "lobby-warp-" + id, Place = place, To = to, X = F(w, "x"), Z = F(w, "z"), Radius = radius < 1 || radius > 1000 ? 25 : radius, Low = F(w, "low"),
                            ToX = F(w, "arriveX"), ToY = F(w, "arriveY"), ToZ = F(w, "arriveZ"), ToDir = F(w, "arriveFacing") });
                        WarpCount++;
                    }
                    else if (kind == "cube")
                    {
                        // a transporter cube as the Colony's: class 0 type 60 (TObjServerTransporter), i 0, entry 0 as Raffon Field Base's; its list is the server's (021E)
                        // hidden: first setting 255, no model (8211B000 takes 0-9 as model 1561 + it); lift: a lift button of this place (lifts.json), added 2026-12-21
                        bool lift = Text(w, "lift") == "True" && Zones.Lifts.Any(l => l.Place == place);
                        newObjects.Add(new Zones.Obj { Id = "lobby-cube-" + id, Place = place, Kind = lift ? "lift" : "uni-cube", Class = 0, Type = 60, I = Text(w, "hidden") == "True" ? 255 : 0, Entry = lift ? Zones.LiftEntry : 0,
                            X = F(w, "x"), Y = F(w, "y"), Z = F(w, "z"), Ry = F(w, "facing") });
                        WarpCount++;
                    }
                    continue;
                }
                if (kind == "exit")
                {
                    int at = Array.FindIndex(exits, e => e.Id == id);
                    if (at < 0 || !IsLobby(exits[at].Place)) { Log.Warn("lobbies: warp " + id + " left out: the server has no lobby warp zone by that name"); continue; }
                    var was = exits[at];
                    string to = Text(w, "to", was.To);
                    if (!Zones.Maps.Any(m => m.Id == to && m.Kind != "mission")) { Log.Warn("lobbies: warp " + id + " left out: \"" + to + "\" is not a lobby or room"); continue; }
                    float radius = F(w, "radius", was.Radius);
                    if (radius < 1 || radius > 1000) radius = was.Radius;
                    exits[at] = new Zones.Exit { Id = was.Id, Place = was.Place, To = to, X = F(w, "x", was.X), Z = F(w, "z", was.Z), Radius = radius, Low = F(w, "low", was.Low),
                        ToX = F(w, "arriveX", was.ToX), ToY = F(w, "arriveY", was.ToY), ToZ = F(w, "arriveZ", was.ToZ), ToDir = F(w, "arriveFacing", was.ToDir) };
                    WarpCount++;
                }
                else if (kind == "cube")
                {
                    int at = Array.FindIndex(objects, o => o.Id == id);
                    if (at < 0 || !IsLobby(objects[at].Place)) { Log.Warn("lobbies: cube " + id + " left out: the server has no lobby cube by that name"); continue; }
                    var o = objects[at];
                    string hidden = Text(w, "hidden");      // the Level Editor's Visible switch (added 2026-12-21): 255 = no model
                    int look = hidden == "True" ? 255 : hidden == "False" ? (o.I >= 0 && o.I <= 9 ? o.I : 0) : o.I;
                    objects[at] = new Zones.Obj { Id = o.Id, Place = o.Place, Kind = o.Kind, Class = o.Class, Type = o.Type, I = look, Entry = o.Entry,
                        X = F(w, "x", o.X), Y = F(w, "y", o.Y), Z = F(w, "z", o.Z), Rx = o.Rx, Ry = F(w, "facing", o.Ry), Rz = o.Rz };
                    var lift = o.Kind == "lift" ? Zones.Lifts.FirstOrDefault(l => l.Id == o.Id) : null;
                    if (lift != null)       // a lift button moved: its floor's arrival moves with it (added 2026-12-21)
                    {
                        float dx = objects[at].X - lift.X, dy = objects[at].Y - lift.Y, dz = objects[at].Z - lift.Z;
                        lift.X += dx; lift.Y += dy; lift.Z += dz; lift.ArriveX += dx; lift.ArriveY += dy; lift.ArriveZ += dz;
                    }
                    WarpCount++;
                }
            }
            foreach (var w in db.All(WarpList).Where(w => Text(w, "kind") == "liftArrive"))      // the Level Editor's lift arrivals, absolute, after any button move (added 2026-12-21)
            {
                var lift = Zones.Lifts.FirstOrDefault(l => l.Id == Text(w, "lift"));
                if (lift == null) { Log.Warn("lobbies: lift arrival " + Text(w, "_id") + " left out: no lift " + Text(w, "lift") + " in lifts.json"); continue; }
                lift.ArriveX = F(w, "x", lift.ArriveX); lift.ArriveY = F(w, "y", lift.ArriveY); lift.ArriveZ = F(w, "z", lift.ArriveZ); lift.ArriveDir = F(w, "facing", lift.ArriveDir);
                WarpCount++;
            }
            if (newExits.Count > 0) Zones.Exits = exits.Concat(newExits).ToArray();
            if (newObjects.Count > 0) Zones.Objects = objects.Concat(newObjects).ToArray();

            // "Grinders": weapon grinding stations, a clerk and a grind counter (shops.json menu 5) as the Grinder Room's
            GrinderCount = 0;
            var template = Shops.Rows.FirstOrDefault(r => r.Menu == 5);
            var shopRows = Shops.Rows.ToList();
            if (template != null)
                foreach (var g in db.All(GrinderList))
                {
                    string id = Text(g, "_id"), place = Text(g, "place");
                    if (!IsLobby(place)) { Log.Warn("lobbies: grinder " + id + " left out: \"" + place + "\" is not a lobby"); continue; }
                    int model = I(g, "model", template.Model), greeting = I(g, "greeting", 0);
                    if (Shops.NpcModels.Length > 0 && !Shops.NpcModels.Any(x => x.Model == model)) model = template.Model;
                    if (greeting < 0 || greeting > 9) greeting = 0;
                    int shop = 50;
                    while (shopRows.Any(r => r.Place == place && r.Shop == shop)) shop++;       // the number the game sends back (1A01): its own in the place
                    float x = F(g, "x"), y = F(g, "y"), z = F(g, "z"), ry = F(g, "facing");
                    double rad = ry * Math.PI / 180, ahead = template.AtZ - template.Z;      // the counter stands in front of the clerk, as in the Grinder Room
                    var city = place.StartsWith("parum") || place.StartsWith("raffon") ? "Parum" : place.StartsWith("neudaiz") ? "Neudaiz" : "Clyez City";
                    shopRows.Add(new Shops.Row { Id = "lobby-grinder-" + id, Place = place, City = city, Name = Text(g, "name", "Weapon Grinding"), Shop = shop, Category = template.Category, Menu = template.Menu,
                        Clerk = greeting, Npc = model, Model = model, X = x, Y = y, Z = z, Ry = ry, AtX = x + (float)(ahead * Math.Sin(rad)), AtY = y + (template.AtY - template.Y), AtZ = z + (float)(ahead * Math.Cos(rad)),
                        Radius = template.Radius, Camera = template.Camera });
                    GrinderCount++;
                }
            Shops.Rows = shopRows.ToArray();
            if (npcs.Count + CounterCount + WarpCount + GrinderCount > 0) Log.Info("lobbies: " + npcs.Count + " NPCs, " + CounterCount + " counters, " + WarpCount + " warps and " + GrinderCount + " grinders from the Level Editor");
        }

        static int Clamp(int v, int lo, int hi, int otherwise) => v < lo || v > hi ? otherwise : v;

        static Zones.Door Copy(Zones.Door d) => new Zones.Door { Id = d.Id, Place = d.Place, Only = d.Only, Counter = d.Counter, Entry = d.Entry, Anim = d.Anim, X = d.X, Y = d.Y, Z = d.Z,
            Rx = d.Rx, Ry = d.Ry, Rz = d.Rz, BackX = d.BackX, BackY = d.BackY, BackZ = d.BackZ, BackDir = d.BackDir, Box = d.Box, Move = d.Move, CameraBox = d.CameraBox, CameraMove = d.CameraMove, Button = d.Button };

        static Counters.Row Copy(Counters.Row r) => new Counters.Row { Id = r.Id, City = r.City, Name = r.Name, Text = r.Text, List = r.List, Number = r.Number, MissionsFrom = r.MissionsFrom, MovedTo = r.MovedTo, Missions = r.Missions,
            Background = r.Background, CursorX = r.CursorX, CursorY = r.CursorY, BackHere = r.BackHere, InOrder = r.InOrder };

        static string Text(Dictionary<string, object> d, string k, string otherwise = "") => d != null && d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : otherwise;
        static double Num(Dictionary<string, object> d, string k, double otherwise)
        {
            if (d == null || !d.TryGetValue(k, out var v) || v == null) return otherwise;
            try { double n = Convert.ToDouble(v, CultureInfo.InvariantCulture); return double.IsNaN(n) || double.IsInfinity(n) || Math.Abs(n) > 100000 ? otherwise : n; }
            catch (Exception) { return otherwise; }
        }
        static float F(Dictionary<string, object> d, string k, double otherwise = 0) => (float)Num(d, k, otherwise);
        static int I(Dictionary<string, object> d, string k, int otherwise = 0) => (int)Math.Round(Num(d, k, otherwise));
    }
}
