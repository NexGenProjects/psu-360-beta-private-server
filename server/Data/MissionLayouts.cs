using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// A mission's other layouts (added 2026-12-23): the online quests hold up to four layouts of each zone, set_r0-r3.rel and
    /// enemy&lt;zone&gt;_&lt;map&gt;_r0-r3, with weights in the quest's zone row (+0x10). Offline the game picks one as it loads the zone (82308610: a random
    /// number over the weights, 823E3F70); online it takes the number the server's 020F names, so the choice is the server's and one for the whole party.
    /// Here each zone of the original quest is rolled once a run, all its blocks together, and the pick is written as the zone's r0, so the game needs nothing new.
    ///
    /// Data: MongoDB "&lt;mongo_db&gt;-Missions", "&lt;mission&gt; - Layouts", one row a zone and layout (tools/mission_layouts.py writes them):
    /// _id, zone, layout, weights {rank: chance in 100}, blocks [{block, map, groups [{id, enemies, waves, waveSequencing}]}]. In every quest the PC patch has,
    /// the layouts of an imported block differ only in who is in its enemy groups: the same groups on the same spots, the same doors, boxes and keys. So a row
    /// names the mission's own groups (their _id) and who they hold in this layout; where they stand and what they open stays the mission's, moved or not
    /// in the Level Editor. What the weights leave of 100 is the mission's own layout (r0). A mission with no such list, or with randomLayouts false in
    /// its row, plays as before.
    ///
    /// How it plays: the mission is built again with the layout's rows in place of the block's own, under a name of its own ("... layout r1"), and only the
    /// rows of those blocks are kept, on places no list of blocks holds. CopyOf (GameProtocolServer) then makes the block from that place's rows.
    /// </summary>
    public static class MissionLayouts
    {
        public const string List = " - Layouts";
        /// <summary>Practice servers only: PSU_TEST_LAYOUT=1 makes every zone that has layout r1 play it (0: always the mission's own).</summary>
        static readonly string forced = Environment.GetEnvironmentVariable("PSU_TEST_LAYOUT") ?? "";

        internal sealed class Layout
        {
            public int Number;
            public Dictionary<string, int> Weights = new Dictionary<string, int>();
            public Dictionary<string, string> Places = new Dictionary<string, string>();     // the block's place -> the place that holds this layout's rows
        }

        static readonly Dictionary<string, string> zoneOf = new Dictionary<string, string>();                 // place -> its zone of the original quest
        static readonly Dictionary<string, List<Layout>> layouts = new Dictionary<string, List<Layout>>();    // that zone's layouts
        static readonly HashSet<string> places = new HashSet<string>();
        static readonly Dictionary<string, Dictionary<string, Layout>> rolled = new Dictionary<string, Dictionary<string, Layout>>();      // instance -> zone -> pick (null: the mission's own)
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Zones.Map, Zones.Map> homes = new System.Runtime.CompilerServices.ConditionalWeakTable<Zones.Map, Zones.Map>();
        static readonly Random dice = new Random();

        /// <summary>The block a map stands for: itself, or for another layout of a block that block.</summary>
        public static Zones.Map Home(Zones.Map map) => map != null && homes.TryGetValue(map, out var home) ? home : map;
        public static bool IsLayout(string place) => places.Contains(place);
        /// <summary>A block's other layouts' places, for what is counted over a whole mission (its drop lists).</summary>
        public static IEnumerable<string> PlacesOf(string place) =>
            zoneOf.TryGetValue(place, out var zone) ? layouts[zone].Where(l => l.Places.ContainsKey(place)).Select(l => l.Places[place]) : Enumerable.Empty<string>();

        /// <summary>A zone's maps with the one being played (at) as it is laid out this run.</summary>
        public static List<Zones.Map> In(List<Zones.Map> maps, Zones.Map at)
        {
            var home = Home(at);
            return home == at ? maps : maps.Select(m => m.Id == home.Id ? at : m).ToList();
        }

        /// <summary>The block as this run has it: the first call for its zone rolls, the others get the same.</summary>
        public static Zones.Map Pick(Zones.Map map, string instance, string rank)
        {
            if (map == null || string.IsNullOrEmpty(instance) || !zoneOf.TryGetValue(map.Id, out var zone)) return map;
            Layout pick;
            lock (rolled)
            {
                if (!rolled.TryGetValue(instance, out var run)) rolled[instance] = run = new Dictionary<string, Layout>();
                if (!run.TryGetValue(zone, out pick))
                {
                    run[zone] = pick = Roll(layouts[zone], rank);
                    Log.Info("layout: " + zone + " plays " + (pick == null ? "its own (r0)" : "r" + pick.Number) + " this run (" + instance + ")");
                }
            }
            if (pick == null || !pick.Places.TryGetValue(map.Id, out var place)) return map;
            var laid = new Zones.Map { Id = place, File = map.File, Name = map.Name, Kind = map.Kind, Menu = map.Menu, Title = map.Title, Quest = map.Quest, Zone = map.Zone, Area = map.Area,
                MapId = map.MapId, Entry = map.Entry, Music = map.Music, X = map.X, Y = map.Y, Z = map.Z, Dir = map.Dir, Init = map.Init };
            homes.Add(laid, map);
            return laid;
        }

        static Layout Roll(List<Layout> from, string rank)
        {
            if (forced.Length > 0) return from.FirstOrDefault(l => l.Number.ToString() == forced);
            double at = 0, roll = dice.NextDouble() * 100;
            foreach (var l in from)
            {
                at += l.Weights.TryGetValue(rank ?? "", out int w) || l.Weights.TryGetValue("C", out w) ? w : 0;
                if (roll < at) return l;
            }
            return null;
        }

        /// <summary>A run is over: its picks go.</summary>
        public static void Forget(string instance) { lock (rolled) rolled.Remove(instance ?? ""); }

        /// <summary>A saved mission's rows with some blocks' own rows replaced, answered the way MongoDB answers (ImportedMissions.Build reads it).</summary>
        sealed class Rows : MongoLite
        {
            readonly Dictionary<string, List<Dictionary<string, object>>> lists;
            readonly string mission;
            public Rows(string mission, Dictionary<string, List<Dictionary<string, object>>> lists) { this.mission = mission; this.lists = lists; }
            public override List<Dictionary<string, object>> All(string other, string inDb = null) =>
                other.StartsWith(mission) && lists.TryGetValue(other.Substring(mission.Length), out var l) ? l : new List<Dictionary<string, object>>();
        }

        /// <summary>Another layout's rows of one mission, built and checked; Add puts them on the server's tables.</summary>
        public sealed class Built
        {
            internal List<(string Zone, Layout Layout)> Layouts = new List<(string, Layout)>();
            public List<ImportedMissions.Rows> Rows = new List<ImportedMissions.Rows>();
        }

        /// <summary>
        /// A mission's other layouts, built before its own rows are added (both use its quest number). One that can't be built is left out with a
        /// warning and its share goes to the mission's own layout; the mission itself is never held back by them.
        /// </summary>
        public static Built Build(Dictionary<string, object> m, ImportedMissions.Rows own, MongoLite db, MongoLite boxes)
        {
            var built = new Built();
            string name = ImportedMissions.Text(m, "_id"), slug = ImportedMissions.Slug(name);
            if (ImportedMissions.Text(m, "randomLayouts").Equals("False", StringComparison.OrdinalIgnoreCase)) return built;
            var rows = db.All(name + List);
            if (rows.Count == 0) return built;
            var lists = new[] { " - Blocks", " - Enemies", " - Doors" }.ToDictionary(p => p, p => db.All(name + p));
            var ownBoxes = boxes?.All(name) ?? new List<Dictionary<string, object>>();
            // the mission's name for its other layouts gives the places and ids of their own; its boxes are the same, in those places
            foreach (var row in rows.OrderBy(r => ImportedMissions.Text(r, "_id")))
            {
                string id = ImportedMissions.Text(row, "_id");
                try
                {
                    int number = ImportedMissions.I(row, "layout"), zone = ImportedMissions.I(row, "zone");
                    var blocks = ImportedMissions.List(row, "blocks");
                    var layout = new Layout { Number = number };
                    if (row.TryGetValue("weights", out var wo) && wo is Dictionary<string, object> weights)
                        foreach (var k in weights.Keys) layout.Weights[k] = ImportedMissions.I(weights, k);
                    string as_ = name + " layout z" + zone + " r" + number, slugAs = ImportedMissions.Slug(as_);
                    var laid = lists.ToDictionary(x => x.Key, x => x.Value);
                    var laidBoxes = ownBoxes.Select(b => new Dictionary<string, object>(b)).ToList();
                    foreach (var b in laidBoxes)
                    {
                        string p = ImportedMissions.Text(b, "place");
                        if (p.StartsWith(slug + "-")) b["place"] = slugAs + p.Substring(slug.Length);
                    }
                    var numbers = new HashSet<int>();
                    foreach (var b in blocks)
                    {
                        int n = ImportedMissions.I(b, "block");
                        if (n < 1 || n > own.Maps.Count || own.Maps[n - 1].File != ImportedMissions.Text(b, "map"))
                            throw new Exception("block " + n + " is not on map " + ImportedMissions.Text(b, "map") + " any more");
                        string place = own.Maps[n - 1].Id;
                        if (Zones.Bosses.Any(x => x.Place == place)) throw new Exception("block " + n + " has a boss");
                        numbers.Add(n);
                        var held = ImportedMissions.List(b, "groups").ToDictionary(g => ImportedMissions.Text(g, "id"));
                        if (!laid[" - Enemies"].Any(e => ImportedMissions.I(e, "block") == n && held.ContainsKey(ImportedMissions.Text(e, "_id"))))
                            throw new Exception("block " + n + " has none of its enemy groups any more");
                        laid[" - Enemies"] = laid[" - Enemies"].Select(e =>
                        {
                            if (ImportedMissions.I(e, "block") != n || !held.TryGetValue(ImportedMissions.Text(e, "_id"), out var g)) return e;
                            var with = new Dictionary<string, object>(e) { ["sequencing"] = false };
                            foreach (var k in g.Keys.Where(k => k != "id")) with[k] = g[k];
                            return with;
                        }).ToList();
                    }
                    var copy = new Dictionary<string, object>(m) { ["_id"] = as_, ["npcs"] = new List<object>() };
                    copy.Remove("newCounter");
                    if (m.ContainsKey("keys"))      // the keys' ids are the server's: this layout's need their own
                        copy["keys"] = ImportedMissions.List(m, "keys").Select(k => (object)new Dictionary<string, object>(k) { ["id"] = "z" + zone + "r" + number + "-" + ImportedMissions.Text(k, "id") }).ToList();
                    var made = ImportedMissions.Build(copy, new Rows(as_, laid), new Rows(as_, new Dictionary<string, List<Dictionary<string, object>>> { { "", laidBoxes } }));
                    var kinds = numbers.FirstOrDefault(n => made.Spawns.Where(s => s.Place == made.Maps[n - 1].Id).SelectMany(s => s.Waves).SelectMany(w => w.Enemies).Select(e => e.Row).Distinct().Count() > 4);
                    if (kinds > 0) throw new Exception("block " + kinds + " has more than 4 kinds of enemies");
                    foreach (int n in numbers) layout.Places[own.Maps[n - 1].Id] = made.Maps[n - 1].Id;
                    Trim(made, new HashSet<string>(layout.Places.Values), slugAs, slug);
                    built.Rows.Add(made);
                    built.Layouts.Add((slug + " zone " + zone, layout));
                }
                catch (Exception e) { Log.Warn("imported missions: " + name + ": layout " + id + " left out, its share of the runs plays the mission's own: " + e.Message); }
            }
            return built;
        }

        /// <summary>Only the rows of the blocks this layout changes; its ways to other blocks lead to the mission's own places.</summary>
        static void Trim(ImportedMissions.Rows r, HashSet<string> keep, string slugAs, string slug)
        {
            r.Maps.Clear(); r.Missions.Clear(); r.Rewards.Clear(); r.CounterRows.Clear(); r.Doors.Clear(); r.Npcs.Clear();
            r.Spawns.RemoveAll(x => !keep.Contains(x.Place)); r.Boxes.RemoveAll(x => !keep.Contains(x.Place)); r.BlockDoors.RemoveAll(x => !keep.Contains(x.Place));
            r.MapDoors.RemoveAll(x => !keep.Contains(x.Place)); r.Teleporters.RemoveAll(x => !keep.Contains(x.Place)); r.Keys.RemoveAll(x => !keep.Contains(x.Place));
            r.Fences.RemoveAll(x => !keep.Contains(x.Place)); r.Things.RemoveAll(x => !keep.Contains(x.Place));
            foreach (var b in r.Boxes) b.MongoList = "none";      // read from here, not from the boxes' database by place (Storage.BoxesAt)
            foreach (var d in r.BlockDoors.Where(d => d.To.StartsWith(slugAs + "-"))) d.To = slug + d.To.Substring(slugAs.Length);
        }

        public static void Add(Built built, Action<ImportedMissions.Rows> add)
        {
            foreach (var r in built.Rows) add(r);
            foreach (var (zone, layout) in built.Layouts)
            {
                if (!layouts.TryGetValue(zone, out var l)) layouts[zone] = l = new List<Layout>();
                l.Add(layout);
                foreach (var kv in layout.Places) { zoneOf[kv.Key] = zone; places.Add(kv.Value); }
            }
        }

        /// <summary>
        /// Practice servers only (PSU_TEST_MISSIONS = a json file {"lists": {"Missions": [rows], "name - Blocks": [rows]}, "boxes": {"name": [rows]}}, which
        /// tools/mission_layouts.py test writes): saved missions without a MongoDB.
        /// </summary>
        public static void LoadTest()
        {
            string file = Environment.GetEnvironmentVariable("PSU_TEST_MISSIONS");
            if (string.IsNullOrEmpty(file)) return;
            object Plain(object o) => o is Dictionary<string, object> d ? d.ToDictionary(k => k.Key, k => Plain(k.Value)) : o is object[] a ? a.Select(Plain).ToList() : o;
            var doc = (Dictionary<string, object>)Plain(new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(file)));
            Dictionary<string, List<Dictionary<string, object>>> Lists(string key) => ((Dictionary<string, object>)doc[key]).ToDictionary(k => k.Key, k => ((List<object>)k.Value).Cast<Dictionary<string, object>>().ToList());
            ImportedMissions.Load(new Rows("", Lists("lists")), new Rows("", Lists("boxes")));
        }
    }
}
