using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// Sega's own doors, laser fences, keys, terminals, floor switches, event spots, invisible walls, scenery, turrets, traps and bad ground of a mission's blocks, whole, as its quest file has them
    /// (added 2026-12-25). MongoDB "&lt;mongo_db&gt;-Missions", list "&lt;mission&gt; - Set", one row a block (tools/psuteam/mission_sets.py writes it): _id, block, map (it counts only
    /// while the block still plays on it), source, flags (map flags on from the start), objects [[class, type, x, y, z, rx, ry, rz, settings in hex in the 360's order, a name board's words]].
    /// A block's objects go out like a story block's own play (StoryScripts.PlaysAt), which has the server's half of them (LobbyScenes), only without routines; the same for each of
    /// the block's random layouts. What fights, boxes, pads and ways on raise and wait for stands in their own rows. A mission without the list plays as before.
    /// </summary>
    public static class MissionSets
    {
        public const string List = " - Set";
        const int FloorSwitch = 5, EventSpot = 9, Wall = 10, Fence = 17, Door = 20, Terminal = 22, Key = 31, Turret = 43, Burst = 44, ScanSpot = 51, SeedFlower = 52, SeedCore = 54;

        static readonly Dictionary<string, StoryScripts.Scene> sets = new Dictionary<string, StoryScripts.Scene>();      // block's place -> its objects
        static readonly Dictionary<string, List<int>> starts = new Dictionary<string, List<int>>();                       // place -> flags on from the start

        /// <summary>A block's own set, by its place (not a layout's); null: none.</summary>
        public static StoryScripts.Scene At(string home) => home != null && sets.TryGetValue(home, out var s) ? s : null;
        public static bool Holds(string home, Zones.LobbyObject o) => At(home)?.Objects.Contains(o) ?? false;
        /// <summary>The map flags that are on as the block loads, for it and its layouts.</summary>
        public static List<int> FlagsAt(string home) => home != null && starts.TryGetValue(home, out var f) ? f : new List<int>();
        /// <summary>The tool everybody is lent while they are in the block's mission (the row's loan: an item code in hex; 0: none): the photon eraser for SEED cores. Added 2026-12-25.</summary>
        public static uint LoanAt(string home) => home != null && loans.TryGetValue(home, out uint code) ? code : 0;
        static readonly Dictionary<string, uint> loans = new Dictionary<string, uint>();
        /// <summary>The name boards of a set that have words (their slot is the settings' +0x10).</summary>
        public static IEnumerable<Zones.LobbyObject> CaptionsAt(string home) => At(home)?.Objects.Where(o => !string.IsNullOrEmpty(o.Caption) && o.Params.Length > 0x10) ?? Enumerable.Empty<Zones.LobbyObject>();

        static float F(object v) => Convert.ToSingle(v, CultureInfo.InvariantCulture);
        static byte[] Hex(string h) => Enumerable.Range(0, h.Length / 2).Select(i => Convert.ToByte(h.Substring(i * 2, 2), 16)).ToArray();

        /// <summary>Reads a mission's list once its rows are on the server's tables.</summary>
        public static void Load(string name, List<Zones.Map> maps, MongoLite db)
        {
            foreach (var row in db.All(name + List))
            {
                string id = ImportedMissions.Text(row, "_id");
                try
                {
                    int block = ImportedMissions.I(row, "block");
                    if (block < 1 || block > maps.Count || maps[block - 1].File != ImportedMissions.Text(row, "map")) throw new Exception("the block is not on map " + ImportedMissions.Text(row, "map") + " any more");
                    var map = maps[block - 1];
                    var scene = new StoryScripts.Scene { Id = map.Id + "-set", Quest = map.Quest, Area = map.Area, MapId = map.MapId, Cast = new int[0], Routines = new StoryScripts.Routine[0], Texts = new Dictionary<int, string>(), Objects = new List<Zones.LobbyObject>() };
                    foreach (var o in ((List<object>)row["objects"]).Select(x => (List<object>)x))
                        scene.Objects.Add(new Zones.LobbyObject { Id = scene.Id + "-" + scene.Objects.Count, Place = "", Class = (int)F(o[0]), Type = (int)F(o[1]), X = F(o[2]), Y = F(o[3]), Z = F(o[4]), Rx = F(o[5]), Ry = F(o[6]), Rz = F(o[7]),
                            Params = Hex((string)o[8]), Caption = o.Count > 9 ? (string)o[9] : "", Talk = -1, Lines = new string[0] });
                    sets[map.Id] = scene;
                    if (uint.TryParse(ImportedMissions.Text(row, "loan"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint tool)) loans[map.Id] = tool;
                    if (row.TryGetValue("flags", out var f) && f is List<object> on) starts[map.Id] = on.Select(x => (int)F(x)).Where(x => x > 0 && x < 0x100).Distinct().ToList();
                }
                catch (Exception e) { Log.Warn("mission sets: " + name + ": " + id + " left out: " + e.Message); }
            }
        }

        // ---- no lock without a hand to open it ----

        sealed class Step { public List<int> Waits; public bool All; public List<int> Raises; public bool Done; }

        static int Be16(byte[] b, int at) => at + 1 < b.Length ? b[at] << 8 | b[at + 1] : 0xFFFF;
        static List<int> ListAt(byte[] b, int at, int n = 8) => Enumerable.Range(0, n).Select(i => Be16(b, at + 2 * i)).Where(f => f != 0xFFFF).ToList();
        static bool Met(List<int> list, bool all, HashSet<int> on)
        {
            bool Is(int f) => f < 0x1000 ? on.Contains(f) : !on.Contains(f & 0xFFF);
            return list.Count == 0 || (all ? list.All(Is) : list.Any(Is));
        }

        /// <summary>
        /// The last safeguard (added 2026-12-25): a block whose fights, boxes, pads, ways on, doors or fences wait for a flag that nothing left in it can raise (a fight taken out in the
        /// Level Editor, a mission saved under another name without its "Set" list) has that flag on from the start, so nobody stands before a lock that can't open. Only for missions
        /// with such flags in their rows; the stories' and the Infinity control room's flags are raised by scripts and by the server, so theirs are left alone.
        /// </summary>
        public static void OpenTheRest(string name, List<Zones.Map> maps)
        {
            if (name.EndsWith("(Infinity)") || ImportedMissions.CategoryOf(name) == "story" || maps.Any(m => Zones.StoryScenes.Any(r => r.Place == m.Id))) return;
            foreach (var map in maps)
            {
                string at = map.Id + "|";
                var one = new Func<int, List<int>>(f => new List<int> { f });
                var steps = new List<Step>();
                // a turret or trap raises its flags once it is broken (or a mine walked into), so once it is there; one that can't be hit, as a flag comes on that takes it away; or never (added 2026-12-25)
                void TrapStep(byte[] p, int raises, bool byHand, int waits, int waitMode, int gone, int off)
                {
                    var away = ListAt(p, gone).Concat(ListAt(p, off)).ToList();
                    if (ListAt(p, raises).Count > 0 && (byHand || away.Count > 0)) steps.Add(new Step { Waits = byHand ? ListAt(p, waits) : away, All = byHand && p[waitMode] == 1, Raises = ListAt(p, raises) });
                }
                var locks = new List<(List<int> Waits, bool All)>();
                bool ours = sets.ContainsKey(map.Id);
                foreach (var s in Zones.Spawns.Where(x => x.Place == map.Id))
                {
                    var step = new Step { Waits = ImportedMissions.SpawnFlags.TryGetValue(s.Id, out int w) ? one(w) : new List<int>(), Raises = ImportedMissions.FightFlags.TryGetValue(s.Id, out int r) ? one(r) : new List<int>() };
                    if (step.Waits.Count > 0) ours = true;
                    steps.Add(step);
                }
                foreach (var b in ZoneFiles.BoxesAt(map.Id))
                {
                    var step = new Step { Waits = new List<int>(), All = true, Raises = ImportedMissions.BoxFlags.TryGetValue(at + b.Id, out int r) ? one(r) : new List<int>() };
                    if (ImportedMissions.BoxWaits.Contains(at + b.Id)) { step.Waits.Add(b.ShowFlag); ours = true; }
                    if (ImportedMissions.BoxOpens.TryGetValue(at + b.Id, out int o)) { step.Waits.Add(o); ours = true; }
                    if (ImportedMissions.BoxMore.TryGetValue(at + b.Id, out var more)) step.Raises.AddRange(more);
                    steps.Add(step);
                }
                foreach (var p in Zones.Teleporters.Where(x => x.Place == map.Id))
                {
                    var step = new Step { Waits = p.ShowFlag < 0x100 ? one(p.ShowFlag) : new List<int>(), All = true, Raises = ImportedMissions.PadFlags.TryGetValue(p.Id, out int r) ? one(r) : new List<int>() };
                    if (ImportedMissions.PadWorks.TryGetValue(p.Id, out int works)) step.Waits.Add(works);
                    if (step.Waits.Count > 0) ours = true;
                    steps.Add(step);
                }
                foreach (var d in Zones.BlockDoors.Where(x => x.Place == map.Id))
                    if (ImportedMissions.GoalsWait.TryGetValue(d.Id, out var w)) { locks.Add((w, !ImportedMissions.GoalsAny.Contains(d.Id))); ours = true; }
                foreach (var o in At(map.Id)?.Objects ?? new List<Zones.LobbyObject>())
                {
                    var p = o.Params;
                    if (o.Type == Door && p.Length > 0x1B && p[4] != 1) { locks.Add((ListAt(p, 0xC), p[5] == 1)); continue; }
                    if (o.Type == Fence && p.Length > 0x3B) { locks.Add((ListAt(p, 0xC), p[8] == 1)); continue; }
                    if (o.Type == Wall && p.Length > 0x33) { var until = ListAt(p, 0x14).Where(f => f >= 0x1000).Select(f => f & 0xFFF).ToList(); locks.Add((until, true)); continue; }
                    if (o.Type == FloorSwitch) steps.Add(new Step { Waits = ListAt(p, 0x1C), All = p[0x19] == 1, Raises = ListAt(p, 0x2C) });
                    if (o.Type == EventSpot) steps.Add(new Step { Waits = ListAt(p, 0x2C), All = p[0x1C] == 1, Raises = ListAt(p, 0x3C, 4) });
                    if (o.Type == Terminal) steps.Add(new Step { Waits = ListAt(p, 0xC), All = true, Raises = ListAt(p, 0x1C).Concat(p[2] < 13 ? one(243 + p[2]) : new List<int>()).ToList() });
                    if (o.Type == Key) steps.Add(new Step { Waits = ListAt(p, 8), All = p[2] == 1, Raises = ListAt(p, 6, 1) });
                    if (o.Type == Turret && p.Length > 0x6F) TrapStep(p, 0x40, p[0xF] < 0x80, 0x20, 0x1C, 0x30, 0x60);
                    if (o.Type == Burst && p.Length > 0x77) TrapStep(p, 0x48, p[0x1B] < 0x80 || p[2] == 0, 0x28, 0x24, 0x38, 0x38);
                    // a SEED core can be made pure by whoever has the tool, its flower broken once all its cores are (LobbySeed.cs, added 2026-12-25)
                    if (o.Type == SeedCore && loans.ContainsKey(map.Id)) steps.Add(new Step { Waits = ListAt(p, 0xC), All = p[0xA] == 1, Raises = ListAt(p, 0x4C) });
                    if (o.Type == SeedFlower) steps.Add(new Step { Waits = ListAt(p, 0x2C, 12), All = true, Raises = ListAt(p, 0x44, 4) });
                    if (o.Type == ScanSpot) steps.Add(new Step { Waits = ListAt(p, 0xC), All = p[0] == 1, Raises = ListAt(p, 0x1C) });
                }
                if (!ours) continue;
                var on = new HashSet<int>(FlagsAt(map.Id));
                foreach (var boss in Zones.Bosses.Where(b => b.Place == map.Id)) { on.Add(boss.FlagDefeat); on.Add(boss.FlagEnd); }
                var opened = new List<int>();
                for (int round = 0; round < 64; round++)
                {
                    for (bool more = true; more;)
                    {
                        more = false;
                        foreach (var s in steps.Where(s => !s.Done && Met(s.Waits, s.All, on))) { s.Done = more = true; foreach (int f in s.Raises.Where(f => f >> 12 != 1)) on.Add(f & 0xFFF); }
                    }
                    var stuck = steps.Where(s => !s.Done).Select(s => (s.Waits, s.All)).Concat(locks).Where(l => !Met(l.Waits, l.All, on)).ToList();
                    var need = stuck.SelectMany(l => l.All ? l.Waits.Where(f => f < 0x1000 && !on.Contains(f)) : l.Waits.Where(f => f < 0x1000).Take(1)).Distinct().ToList();
                    if (need.Count == 0) break;
                    var roots = need.Where(f => !steps.Any(s => !s.Done && s.Raises.Any(x => (x & 0xFFF) == f && x >> 12 != 1))).ToList();
                    foreach (int f in roots.Count > 0 ? roots : need.Take(1).ToList()) { on.Add(f); opened.Add(f); }
                }
                if (opened.Count == 0) continue;
                Log.Warn("mission sets: " + map.Id + ": nothing there can raise flag " + string.Join(", ", opened) + ", so it is on from the start");
                starts[map.Id] = FlagsAt(map.Id).Concat(opened).ToList();
            }
        }
    }
}
