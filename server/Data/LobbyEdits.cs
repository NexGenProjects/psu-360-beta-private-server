using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// The Level Editor's Lobby editor (creator 2026-11-21: "allows us to make npcs, counters, move them and so on in the server and save to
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
        public const string Database = "-Lobbies", NpcList = "NPCs", CounterList = "Counters", WarpList = "Warps";
        public const int LowestNumber = 1, HighestNumber = 255;     // counter numbers a new counter may take (115 is the type counter's)

        /// <summary>The sheets' counters and clerks as they were before anything moved them, for dev/Missions.json (the editor's "server's original").</summary>
        public static readonly List<(Zones.Door Door, Counters.Row Row)> SheetCounters = new List<(Zones.Door, Counters.Row)>();
        public static readonly List<Shops.Row> SheetClerks = new List<Shops.Row>();
        static readonly List<Shops.Row> npcs = new List<Shops.Row>();
        public static int NpcCount => npcs.Count;
        public static int CounterCount { get; private set; }
        public static int WarpCount { get; private set; }

        /// <summary>The lobby editor's people in a place.</summary>
        public static List<Shops.Row> NpcsAt(string place) => npcs.Where(n => n.Place == place).ToList();

        static bool IsLobby(string place) => Zones.Maps.Any(m => m.Id == place && m.Kind == "lobby");

        /// <summary>Remembers the sheets' lobby counters and clerks. Call before anything changes Zones.Doors or Counters.Rows.</summary>
        public static void TakeSheet()
        {
            if (SheetCounters.Count > 0 || SheetClerks.Count > 0) return;
            foreach (var d in Zones.Doors.Where(d => IsLobby(d.Place)))
            {
                var row = Counters.Rows.FirstOrDefault(c => c.Number == d.Counter && c.List == "missions");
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
                npcs.Add(new Shops.Row { Id = "lobby-npc-" + id, Place = place, Model = model, Npc = model, X = F(n, "x"), Y = F(n, "y"), Z = F(n, "z"), Ry = F(n, "facing") });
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
                    int r = rows.FindIndex(q => q.Number == was.Counter && q.List == "missions");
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
            var exits = Zones.Exits;         // the generated arrays are fixed in size: their rows are swapped in place
            var objects = Zones.Objects;
            foreach (var w in db.All(WarpList))
            {
                string id = Text(w, "_id"), kind = Text(w, "kind");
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
                    objects[at] = new Zones.Obj { Id = o.Id, Place = o.Place, Kind = o.Kind, Class = o.Class, Type = o.Type, I = o.I, Entry = o.Entry,
                        X = F(w, "x", o.X), Y = F(w, "y", o.Y), Z = F(w, "z", o.Z), Rx = o.Rx, Ry = F(w, "facing", o.Ry), Rz = o.Rz };
                    WarpCount++;
                }
            }
            if (npcs.Count + CounterCount + WarpCount > 0) Log.Info("lobbies: " + npcs.Count + " NPCs, " + CounterCount + " counters and " + WarpCount + " warps from the Level Editor");
        }

        static int Clamp(int v, int lo, int hi, int otherwise) => v < lo || v > hi ? otherwise : v;

        static Zones.Door Copy(Zones.Door d) => new Zones.Door { Id = d.Id, Place = d.Place, Only = d.Only, Counter = d.Counter, Entry = d.Entry, Anim = d.Anim, X = d.X, Y = d.Y, Z = d.Z,
            Rx = d.Rx, Ry = d.Ry, Rz = d.Rz, BackX = d.BackX, BackY = d.BackY, BackZ = d.BackZ, BackDir = d.BackDir, Box = d.Box, Move = d.Move, CameraBox = d.CameraBox, CameraMove = d.CameraMove };

        static Counters.Row Copy(Counters.Row r) => new Counters.Row { Id = r.Id, City = r.City, Name = r.Name, Text = r.Text, List = r.List, Number = r.Number, MissionsFrom = r.MissionsFrom,
            Background = r.Background, CursorX = r.CursorX, CursorY = r.CursorY };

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
