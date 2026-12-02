using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// Missions made with the Mission Importer (creator 2026-11-13: "mass import missions"), kept in MongoDB's "&lt;mongo_db&gt;-Missions" database and
    /// added to the server's own tables as it starts, so they play by the same rules as the sheets' missions (Unsafe Passage, Mad Creatures,
    /// Plains Overlord): each block is a zone of the C rank's quest, the other ranks play its blocks, enemies wake and roam as their rows say,
    /// boxes come from the boxes' database, drops from the drops' database. The sheets' missions are never changed here.
    ///
    /// Collections: "Missions" (one row a mission), and per mission "&lt;name&gt; - Blocks", "&lt;name&gt; - Enemies", "&lt;name&gt; - Doors",
    /// "&lt;name&gt; - Rewards". Its boxes are the boxes' database list "&lt;name&gt;", its drops the drops' lists "&lt;name&gt; - C" and so on.
    /// </summary>
    public static class ImportedMissions
    {
        public const string Database = "-Missions", MissionList = "Missions";
        /// <summary>
        /// The gateway a group needs (spawns.json size): 10 (type 23) holds only 9, as the game numbers a gateway's enemies from the one after its own
        /// number and the next gateway (or the block's first box) starts 10 on, so a 10th enemy shares that number and a hit's Dead never reaches it
        /// (creator 2026-11-21: one enemy in Unsafe Passage can't die; b1-fight-2's 10th, 0x414, hit at 0 in five runs). Types 23/24/25 are one
        /// class (factory 82346190, params 0x64 in the table at 8203F5E0), only their numbers differ, so a wave (or multi-wave total) over 9 takes size 30 (type 24).
        /// </summary>
        public static int SpawnSize(IEnumerable<Zones.Wave> waves) =>
            waves.Any(w => w.Enemies.Sum(x => x.Count) > 9) || waves.Sum(w => w.Enemies.Sum(x => x.Count)) > 9 ? 30 : 10;
        public static readonly string[] Ranks = { "C", "B", "A", "S", "S2" };
        public static readonly List<string> Loaded = new List<string>();
        /// <summary>Imported missions whose drop lists the importer wrote: the server leaves them as they are (no rows added from the sheets).</summary>
        public static readonly HashSet<string> OwnDrops = new HashSet<string>();
        /// <summary>The server's own missions the importer saved over (creator 2026-11-13: "allow me to save over the server's own"), and their place slugs.</summary>
        public static readonly HashSet<string> Replaced = new HashSet<string>(), ReplacedSlugs = new HashSet<string>();
        static readonly Dictionary<string, string> boxLists = new Dictionary<string, string>();
        /// <summary>The place id a mission's block gets: "ruins-run-2".</summary>
        public static string Slug(string name)
        {
            var s = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
            while (s.Contains("--")) s = s.Replace("--", "-");
            return s.Trim('-');
        }
        static string Text(Dictionary<string, object> d, string k, string otherwise = "") => d != null && d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : otherwise;
        static double Num(Dictionary<string, object> d, string k, double otherwise = 0)
        {
            if (d == null || !d.TryGetValue(k, out var v) || v == null) return otherwise;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return otherwise; }
        }
        static float F(Dictionary<string, object> d, string k, double otherwise = 0) => (float)Num(d, k, otherwise);
        static int I(Dictionary<string, object> d, string k, int otherwise = 0) => (int)Math.Round(Num(d, k, otherwise));
        static List<Dictionary<string, object>> List(Dictionary<string, object> d, string k) =>
            d != null && d.TryGetValue(k, out var v) && v is List<object> l ? l.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
        /// <summary>Reads every enabled mission of the database and adds its rows. A mission with a problem is left out whole, and the log says why.</summary>
        public static void Load(MongoLite db, MongoLite boxes)
        {
            List<Dictionary<string, object>> missions;
            try { missions = db.All(MissionList); }
            catch (Exception e) { Log.Warn("imported missions: " + MissionList + " unreadable (" + e.Message + ")"); return; }
            foreach (var m in missions.OrderBy(m => Text(m, "_id")))
            {
                string name = Text(m, "_id");
                if (name.Length == 0 || Text(m, "enabled", "True").Equals("False", StringComparison.OrdinalIgnoreCase)) continue;
                string category = Text(m, "category").ToLowerInvariant();
                if (category == "story" || category == "event" || category == "trade-in") categories[name] = category;
                if (Text(m, "replaces").Equals("True", StringComparison.OrdinalIgnoreCase))
                {
                    try { Over(m, db, boxes); }
                    catch (Exception e) { Log.Warn("imported missions: your version of " + name + " left out, the server's own plays: " + e.Message); }
                    continue;
                }
                try
                {
                    var rows = Build(m, db, boxes);
                    Add(rows);
                    Loaded.Add(name);
                    if (Text(m, "ownDrops").Equals("True", StringComparison.OrdinalIgnoreCase)) OwnDrops.Add(name);
                    Log.Info("imported missions: " + name + " (" + rows.Maps.Count + " blocks, " + rows.Missions.Count + " ranks, " + rows.Spawns.Count + " enemy groups, " + rows.Boxes.Count + " boxes)");
                }
                catch (Exception e) { Log.Warn("imported missions: " + name + " left out: " + e.Message); }
            }
        }
        public sealed class Rows
        {
            public List<Zones.Map> Maps = new List<Zones.Map>();
            public List<Counters.Mission> Missions = new List<Counters.Mission>();
            public List<Zones.Spawn> Spawns = new List<Zones.Spawn>();
            public List<Zones.Box> Boxes = new List<Zones.Box>();
            public List<Zones.BlockDoor> BlockDoors = new List<Zones.BlockDoor>();
            public List<Zones.MapDoor> MapDoors = new List<Zones.MapDoor>();
            public List<Zones.Teleporter> Teleporters = new List<Zones.Teleporter>();
            public List<Zones.Reward> Rewards = new List<Zones.Reward>();
            public List<Counters.Row> CounterRows = new List<Counters.Row>();
            public List<Zones.Door> Doors = new List<Zones.Door>();
            public List<Shops.Row> Npcs = new List<Shops.Row>();
            public List<Zones.Key> Keys = new List<Zones.Key>();
            public List<Zones.Fence> Fences = new List<Zones.Fence>();
            public List<Zones.Thing> Things = new List<Zones.Thing>();
            /// <summary>Each enemy group as saved: its block, its id in the importer, its id in the server, the box that lets it out.</summary>
            public List<(int Block, string Raw, string Id, string FromBox)> Groups = new List<(int, string, string, string)>();
            public Dictionary<string, int> BoxFlags = new Dictionary<string, int>(), SpawnFlags = new Dictionary<string, int>();
            public HashSet<string> Sequenced = new HashSet<string>();
            public Dictionary<string, string> KeyBoxes = new Dictionary<string, string>();
            public Dictionary<string, string> PadsAfter = new Dictionary<string, string>();
        }
        /// <summary>A box's flag when it breaks ("place|box id"), the flag an enemy group waits on (spawn id), the box a key comes out of (key id).</summary>
        public static readonly Dictionary<string, int> BoxFlags = new Dictionary<string, int>(), SpawnFlags = new Dictionary<string, int>();
        /// <summary>
        /// Groups with Sequencing one at a time (saved "sequencing"): ZoneFiles.EnemyYnr writes their waves' "most out at once" (+6) as 1, so the gateway lets
        /// the next enemy out only when the last has fallen. Sequencing in waves (saved "waveSequencing") is ReadEnemyWaves: one native wave a row instead.
        /// Both kept at the creator's word, 2026-12-01: 'we do want a wave system and we want a 1 by 1 system both'.
        /// </summary>
        public static readonly HashSet<string> Sequenced = new HashSet<string>();
        /// <summary>Builds the native wave list for a saved enemy group: reads explicit "waves" when present, or splits "enemies" into one wave per row when Sequencing is enabled.</summary>
        static List<Zones.Wave> ReadEnemyWaves(Dictionary<string, object> e)
        {
            bool waveSeq = On(e, "waveSequencing");      // "sequencing" alone is one at a time (Sequenced), not waves (creator 2026-12-01: both)
            var rawWaves = List(e, "waves");
            if (rawWaves.Count == 0)
            {
                var flat = List(e, "enemies");
                rawWaves = waveSeq
                    ? flat.Select(x => new Dictionary<string, object> { { "enemies", new List<object> { x } } }).ToList()
                    : new List<Dictionary<string, object>> { new Dictionary<string, object> { { "enemies", flat.Cast<object>().ToList() } } };
            }
            var built = new List<Zones.Wave>();
            foreach (var w in rawWaves)
            {
                var list = new List<Zones.WaveEnemy>();
                foreach (var x in List(w, "enemies"))
                {
                    string id = Text(x, "enemy");
                    var row = Zones.Enemies.FirstOrDefault(z => z.Id == id) ?? throw new Exception("enemy group " + Text(e, "_id") + ": no enemy \"" + id + "\" in enemies.json");
                    list.Add(new Zones.WaveEnemy { Enemy = id, Row = row.Row, Count = Math.Max(1, I(x, "count", 1)) });
                }
                if (list.Count > 0) built.Add(new Zones.Wave { Formation = I(w, "formation"), Delay = I(w, "delay"), Enemies = list.ToArray() });
            }
            if (built.Count == 0) throw new Exception("enemy group " + Text(e, "_id") + " has no enemies");
            if (built.Any(w => w.Enemies.Sum(x => x.Count) > 10)) throw new Exception("enemy group " + Text(e, "_id") + ": at most 10 enemies a wave");
            return built;
        }
        /// <summary>The Level Editor's category of each mission (its Missions row's category: story, event, trade-in, or none), for the GUARDIANS counter.</summary>
        static readonly Dictionary<string, string> categories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static string CategoryOf(string mission) => mission != null && categories.TryGetValue(mission, out var c) ? c : "";
        static bool On(Dictionary<string, object> d, string k) => Text(d, k).Equals("True", StringComparison.OrdinalIgnoreCase);
        public static readonly Dictionary<string, string> KeyBoxes = new Dictionary<string, string>();
        /// <summary>A finish pad (an end door's "after fight") and the enemy group whose fall brings it out (pad id -> spawn id).</summary>
        public static readonly Dictionary<string, string> PadsAfter = new Dictionary<string, string>();
        /// <summary>The flag a finish pad waits on (between the keys' 64-79 and 81-95 show flags, under the boxes' 96-127 break flags); how far above its place the end door's own goal goes, out of reach on foot.</summary>
        public const int FinishPadFlag = 80;
        const float HiddenGoalLift = 100;
        const int FirstBreakFlag = 96, LastBreakFlag = 127, FirstKeyShowFlag = 64, LastKeyShowFlag = 95;
        /// <summary>PSU's key table (8203C250) holds 13 key kinds (0-12): 0-4 (1-piece), 5-8 (2-piece), 9-12 (3-4 piece), up to 4 pieces per key.</summary>
        public const int MaxKeyNumber = 12, MaxKeyKinds = 13;
        const int MaxKeyPieces = 4;
        /// <summary>The game's preferred key kind for a key number and piece count: 1 piece kinds 0-4, 2 pieces 5-8, 3 or 4 pieces 9-12.</summary>
        public static int KindFor(int number, int pieces) =>
            pieces <= 1 ? (number >= 0 && number <= 4 ? number : Math.Max(0, Math.Min(MaxKeyNumber, number)))
            : pieces == 2 ? (number >= 5 && number <= 8 ? number : 5 + Math.Max(0, Math.Min(3, number)))
            : (number >= 9 && number <= 12 ? number : 9 + Math.Max(0, Math.Min(3, number)));
        /// <summary>The base key index (0-4 for 1-piece, 0-3 for multi-piece) of a game key kind (0-12).</summary>
        public static int NumberOf(int kind) => kind < 5 ? kind : kind < 9 ? kind - 5 : kind - 9;
        /// <summary>How many pieces a key kind has (the table at 8203C250 +0).</summary>
        public static int PiecesOf(int kind) => kind < 5 ? 1 : kind < 9 ? 2 : 4;
        /// <summary>A piece's flag, from the table at 8203C250 (+6 on): kinds 0-4 0xD6 + kind, 5-8 0xDB on two each, 9-12 0xE3 on four each.</summary>
        public static int PieceFlag(int kind, int piece) => kind < 5 ? 0xD6 + kind : kind < 9 ? 0xDB + (kind - 5) * 2 + piece : 0xE3 + (kind - 9) * 4 + piece;
        static readonly float[] DoorBox = { 10, 48, 30, 20 }, DoorMove = { 0, 0, 40 }, CameraBox = { 0, 150, 20, 150 }, CameraMove = { 0, 30, -150 };
        /// <summary>A map file's area and number: xf_sn_sn1200_00 is area "sn" (6 in the game's table at 8271AC18), map 1200.</summary>
        public static readonly string[] Areas = { "99", "00", "cg", "cx", "cy", "cz", "sn", "sp", "ss", "sb", "mf", "sf", "sc", "mc", "sl", "sk", "si", "st", "sm", "sv", "sd", "sr", "cm", "bs" };
        public static Rows Build(Dictionary<string, object> m, MongoLite db, MongoLite boxes)
        {
            string name = Text(m, "_id"), slug = Slug(name), city = Text(m, "city", "Clyez City");
            int quest = I(m, "quest");
            if (quest < 1000000) throw new Exception("quest number " + quest + " (the importer gives each mission one from 1030000 up)");
            if (Zones.Maps.Any(x => x.Quest == quest) || Generated.Counters.Missions.Any(x => x.Quest / 10 == quest / 10))
                throw new Exception("quest number " + quest + " is already used");
            if (Generated.Counters.Missions.Any(x => x.Group == name)) throw new Exception("a mission named " + name + " already exists");
            var r = new Rows();
            // blocks: one zone each, in order; the last block is the mission's end
            var blocks = db.All(name + " - Blocks").OrderBy(b => I(b, "block")).ToList();
            if (blocks.Count == 0) throw new Exception("it has no blocks (" + name + " - Blocks)");
            for (int i = 0; i < blocks.Count; i++)
            {
                var b = blocks[i];
                string file = Text(b, "map");
                if (file.Length < 13 || !file.StartsWith("xf_sn_")) throw new Exception("block " + (i + 1) + ": map \"" + file + "\" is not a map file name like xf_sn_sn1200_00");
                int area = Array.IndexOf(Areas, file.Substring(6, 2));
                if (area < 0 || !int.TryParse(file.Substring(8, 4), out int mapId)) throw new Exception("block " + (i + 1) + ": map " + file + " has no area in the game's table");
                r.Maps.Add(new Zones.Map {
                    Id = slug + "-" + (i + 1), Quest = quest, Zone = i, Area = area, MapId = mapId, Entry = 0, File = file, Name = Text(m, "location", name), Kind = ZoneFiles.MissionKind,
                    Menu = Clip(Text(m, "location", name), 15), Title = Text(b, "title", "Block " + (i + 1)), Music = I(b, "music", -1),
                    X = F(b, "x"), Y = F(b, "y"), Z = F(b, "z"), Dir = F(b, "facing"), Init = new uint[] { 0x50006, 0x1, 0x400, 0x100, 0x1400 } });
            }
            string Place(int block) => block >= 1 && block <= r.Maps.Count ? r.Maps[block - 1].Id : throw new Exception("block " + block + " is not one of its " + r.Maps.Count + " blocks");
            // ranks: C is the quest itself, B +1, A +2, S +3, S2 +4, as the sheets' missions
            var ranks = List(m, "ranks");
            if (ranks.Count == 0) throw new Exception("it has no ranks");
            foreach (var k in ranks)
            {
                string rank = Text(k, "rank");
                int at = Array.IndexOf(Ranks, rank);
                if (at < 0) throw new Exception("rank \"" + rank + "\" (C, B, A, S or S2)");
                r.Missions.Add(new Counters.Mission {
                    Id = slug + "-" + rank.ToLowerInvariant(), City = city, Group = name, Rank = rank, Title = name + " " + rank, Location = Text(m, "location", name),
                    Orders = Text(m, "orders", "Clear the area."), ClearText = Text(m, "clearText", "Mission cleared!"), Counter = I(m, "counter"), Order = Ranks.Length - 1 - at,
                    Quest = quest + at, RequiredLevel = I(k, "requiredLevel"), EnemyLevel = Math.Max(1, I(k, "enemyLevel", 1)), Difficulty = at, PartyMin = Math.Max(1, I(k, "partyMin", 1)),
                    PartyMax = Math.Min(6, Math.Max(1, I(k, "partyMax", 6))), Reward = I(k, "reward"), HpPercent = Boost(k, "hpPercent", at), DamagePercent = Boost(k, "damagePercent", at), ExpPercent = Math.Max(1, I(k, "expPercent", 100)) });
            }
            if (!r.Missions.Any(x => x.Rank == "C")) throw new Exception("it needs a C rank (its blocks are the C rank's)");
            // enemies: groups numbered in each block from 1, their hit slots 16 + 48 a group, as spawns.json
            foreach (var g in db.All(name + " - Enemies").GroupBy(e => I(e, "block")))
            {
                int group = 0;
                foreach (var e in g.OrderBy(x => Text(x, "_id")))
                {
                    group++;
                    var built = ReadEnemyWaves(e);
                    r.Spawns.Add(new Zones.Spawn {
                        Id = slug + "-" + Text(e, "_id"), Place = Place(g.Key), Size = SpawnSize(built), Group = group, Slot = 16 + 48 * (group - 1),
                        X = F(e, "x"), Y = F(e, "y"), Z = F(e, "z"), Ry = F(e, "facing"), Trigger = F(e, "wake", 200), Roam = F(e, "walk", 200), Waves = built.ToArray() });
                    r.Groups.Add((g.Key, Text(e, "_id"), r.Spawns.Last().Id, Text(e, "fromBox")));
                    if (On(e, "sequencing")) r.Sequenced.Add(r.Spawns.Last().Id);      // one at a time (creator 2026-12-01: both)
                }
            }
            // doors: next / back between blocks, start (back to the lobby, cancels), end (finishes), door (opens as players come near), warp (a pad)
            string finishTo = Text(m, "finishTo", "colony-1"), cancelTo = Text(m, "cancelTo", finishTo);
            var finishMap = Zones.Maps.FirstOrDefault(x => x.Id == finishTo) ?? throw new Exception("finishTo \"" + finishTo + "\" is not a lobby");
            var cancelMap = Zones.Maps.FirstOrDefault(x => x.Id == cancelTo) ?? throw new Exception("cancelTo \"" + cancelTo + "\" is not a lobby");
            foreach (var d in db.All(name + " - Doors"))
            {
                int block = I(d, "block");
                string kind = Text(d, "kind"), id = slug + "-" + Text(d, "_id"), place = Place(block);
                Zones.BlockDoor Gate(string to, string ends, int number, int entry, float ax, float ay, float az, float adir) => new Zones.BlockDoor {
                    Id = id, Place = place, To = to, Ends = ends, Number = number, Entry = entry, Anim = 2, X = F(d, "x"), Y = F(d, "y"), Z = F(d, "z"), Ry = F(d, "facing"),
                    ArriveX = ax, ArriveY = ay, ArriveZ = az, ArriveDir = adir, Box = DoorBox, Move = DoorMove, CameraBox = CameraBox, CameraMove = CameraMove };
                switch (kind)
                {
                    case "next":
                        if (block >= r.Maps.Count) throw new Exception("door " + id + ": block " + block + " is the last, it has no next block (use an end door)");
                        var next = r.Maps[block];
                        if (Unset(d)) r.BlockDoors.Add(Gate(next.Id, "none", 1, 0, next.X, next.Y, next.Z, next.Dir));
                        else r.BlockDoors.Add(Gate(next.Id, "none", 1, 0, F(d, "arriveX", next.X), F(d, "arriveY", next.Y), F(d, "arriveZ", next.Z), F(d, "arriveFacing", next.Dir)));
                        break;
                    case "back":
                        if (block <= 1) throw new Exception("door " + id + ": block 1 has no block before it (use a start door)");
                        var back = r.Maps[block - 2];
                        if (Unset(d)) r.BlockDoors.Add(Gate(back.Id, "none", 2, 1, back.X, back.Y, back.Z, back.Dir));
                        else r.BlockDoors.Add(Gate(back.Id, "none", 2, 1, F(d, "arriveX", back.X), F(d, "arriveY", back.Y), F(d, "arriveZ", back.Z), F(d, "arriveFacing", back.Dir)));
                        break;
                    case "start":
                        r.BlockDoors.Add(Gate(cancelMap.Id, "cancel", 2, 0, cancelMap.X, cancelMap.Y, cancelMap.Z, cancelMap.Dir));
                        break;
                    case "end":
                        r.BlockDoors.Add(Gate(finishMap.Id, "finish", 1, 0, finishMap.X, finishMap.Y, finishMap.Z, finishMap.Dir));
                        break;
                    case "door":
                        r.MapDoors.Add(new Zones.MapDoor { Id = id, Place = place, Model = I(d, "model"), Locked = 0, Key = DoorKey(d, 255), ClearFlag = 0, X = F(d, "x"), Y = F(d, "y"), Z = F(d, "z"), Ry = F(d, "facing") });
                        break;
                    case "warp":
                        r.Teleporters.Add(new Zones.Teleporter { Id = id, Place = place, X = F(d, "x"), Y = F(d, "y"), Z = F(d, "z"), Ry = F(d, "facing"),
                            ToX = F(d, "arriveX"), ToY = F(d, "arriveY"), ToZ = F(d, "arriveZ"), ToDir = F(d, "arriveFacing"), Radius = F(d, "radius", 20), Warp = true, ShowFlag = 0xFFFF });
                        break;
                    default: throw new Exception("door " + id + ": kind \"" + kind + "\" (next, back, start, end, door or warp)");
                }
            }
            if (!r.BlockDoors.Any(x => x.Ends == "finish" && x.Place == r.Maps.Last().Id)) throw new Exception("its last block has no end door, so it could never be finished");
            for (int i = 0; i < r.Maps.Count - 1; i++)
                if (!r.BlockDoors.Any(x => x.Place == r.Maps[i].Id && x.To == r.Maps[i + 1].Id)) throw new Exception("block " + (i + 1) + " has no next door to block " + (i + 2));
            // boxes: the boxes' database list named for the mission; one stand-in row per block so the server reads that list (Storage.BoxesAt)
            if (boxes != null)
            {
                foreach (var b in boxes.All(name))
                {
                    string place = Text(b, "place");
                    if (!r.Maps.Any(x => x.Id == place)) continue;
                    r.Boxes.Add(new Zones.Box { Id = Text(b, "_id"), Place = place, MongoList = name, X = F(b, "x"), Y = F(b, "y"), Z = F(b, "z"), Ry = F(b, "facing"),
                        Model = I(b, "model"), Hits = Math.Max(1, I(b, "hits", 1)), Table = I(b, "dropTable"), Type = I(b, "dropType"), ShowFlag = I(b, "showFlag", 32), Slot = I(b, "id") });
                }
            }
            foreach (var w in db.All(name + " - Rewards"))
            {
                string item = Text(w, "item");
                if (!uint.TryParse(item, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint code)) throw new Exception("reward " + Text(w, "_id") + ": item \"" + item + "\" is not an item code");
                r.Rewards.Add(new Zones.Reward { Mission = slug, Rank = Text(w, "rank"), Code = code, Name = Text(w, "name") });
            }
            FinishAfterFights(db.All(name + " - Doors"), r);
            KeysAndReleases(m, r, slug, null, new HashSet<string>());
            CounterAndPeople(m, r, name, slug, city);
            return r;
        }
        /// <summary>Each rank's enemy health and damage percent when a mission doesn't give them (creator 2026-11-13): C 100, B 125, A 150, S 200, S2 250.</summary>
        public static readonly int[] DefaultBoost = { 100, 125, 150, 200, 250 };
        static int Boost(Dictionary<string, object> k, string key, int rank) => Math.Max(1, I(k, key, DefaultBoost[rank]));
        /// <summary>A door's key: 255 none, 0-12 the key of that number in its block opens it (the importer's "Opens with key").</summary>
        static int DoorKey(Dictionary<string, object> d, int otherwise)
        {
            int k = I(d, "key", otherwise);
            return k >= 0 && k <= MaxKeyNumber ? k : 255;
        }
        /// <summary>
        /// End doors that come out after a fight (creator 2026-11-14: "after he's killed it can spawn the finish zone for the mission on top of you"):
        /// the door's "afterFight" names an enemy group of its block. A goal can't wait on a flag, so the end door's goal goes up out of reach and a
        /// yellow pad, hidden until the group's last enemy falls (FinishPadFlag), appears where the group stood and sends the player into the goal,
        /// which finishes the mission as Plains Overlord's pad onto po-4-end does (creator's run 2026-11-13: the area change came 1.2 s after the pad).
        /// </summary>
        static void FinishAfterFights(IEnumerable<Dictionary<string, object>> doors, Rows r)
        {
            foreach (var d in doors.Where(x => Text(x, "kind") == "end" && Text(x, "afterFight").Length > 0))
            {
                int block = I(d, "block");
                string fight = Text(d, "afterFight"), place = block >= 1 && block <= r.Maps.Count ? r.Maps[block - 1].Id : null;
                var g = r.Groups.FirstOrDefault(x => x.Block == block && x.Raw == fight);
                var spawn = g.Id == null ? null : r.Spawns.FirstOrDefault(s => s.Id == g.Id);
                if (spawn == null)
                {
                    Log.Warn("imported missions: end door " + Text(d, "_id") + " comes out after fight \"" + fight + "\", which block " + block + " doesn't have: it is there from the start");
                    continue;
                }
                float x = F(d, "x"), z = F(d, "z");
                var goal = r.BlockDoors.Where(b => b.Place == place && b.Ends == "finish").OrderBy(b => (b.X - x) * (b.X - x) + (b.Z - z) * (b.Z - z)).First();
                goal.Y += HiddenGoalLift;
                var pad = new Zones.Teleporter { Id = goal.Id + "-pad", Place = place, X = spawn.X, Y = spawn.Y, Z = spawn.Z, Ry = 0, ToX = goal.X, ToY = goal.Y, ToZ = goal.Z, ToDir = goal.Ry,
                    Radius = 20, Warp = true, ShowFlag = FinishPadFlag };
                r.Teleporters.Add(pad);
                r.PadsAfter[pad.Id] = spawn.Id;
            }
        }
        /// <summary>
        /// A mission's keys (the Missions row's "keys": id, block, x, y, z, kind 0-2, appears fight / start / box, fight, box, reach, openReach) and
        /// what its boxes let out (an enemy group's fromBox, a key from a box): each such box gets a flag of its block (96-127) it sets as it
        /// breaks, which the key shows on and the group waits on. A key needs a door of its number in its block. A server mission saved before
        /// keys were in the importer (no "keys") keeps the server's keys whose door and fight are still there; the others are left out (logged).
        /// </summary>
        static void KeysAndReleases(Dictionary<string, object> m, Rows r, string slug, List<Zones.Key> oldKeys, HashSet<string> oldPlaces)
        {
            string PlaceOf(int block) => block >= 1 && block <= r.Maps.Count ? r.Maps[block - 1].Id : throw new Exception("block " + block + " is not one of its " + r.Maps.Count + " blocks");
            int FlagFor(int block, string box)
            {
                string place = PlaceOf(block), at = place + "|" + box;
                if (r.BoxFlags.TryGetValue(at, out int f)) return f;
                if (!r.Boxes.Any(b => b.Place == place && b.Id == box)) throw new Exception("block " + block + " has no box \"" + box + "\" to break");
                f = FirstBreakFlag + r.BoxFlags.Keys.Count(k => k.StartsWith(place + "|"));
                if (f > LastBreakFlag) throw new Exception("block " + block + ": at most " + (LastBreakFlag - FirstBreakFlag + 1) + " boxes that let something out");
                return r.BoxFlags[at] = f;
            }
            foreach (var g in r.Groups.Where(x => !string.IsNullOrEmpty(x.FromBox))) r.SpawnFlags[g.Id] = FlagFor(g.Block, g.FromBox);
            LaserFences(m, r, slug, PlaceOf);
            MapThings(m, r, slug, PlaceOf);
            if (m.ContainsKey("keys"))
            {
                var rows = List(m, "keys").ToList();
                // Snapshot each door's and fence's original key number before remapping to engine key kinds (0-12) so keys never steal each other's doors
                var doorNumbers = r.MapDoors.ToDictionary(d => d, d => d.Key);
                var fenceNumbers = r.Fences.ToDictionary(f => f, f => f.Key);
                var pieceCount = rows.GroupBy(k => (I(k, "block", 1), I(k, "kind"))).ToDictionary(g => g.Key, g => g.Count());
                // Validate key numbers (0-12) and pre-allocate PSU engine key kinds (8203C250: 0-4 1-piece, 5-8 2-piece, 9-12 3-4 piece) per block most-constrained first
                var kindByKey = new Dictionary<(int Block, int Number), int>();
                foreach (var blk in pieceCount.Keys.GroupBy(x => x.Item1))
                {
                    int block = blk.Key;
                    string place = PlaceOf(block);
                    var usedKinds = new HashSet<int>();
                    int TakeFrom(int preferred, params int[] ranges)
                    {
                        if (preferred >= 0 && preferred < MaxKeyKinds && usedKinds.Add(preferred)) return preferred;
                        for (int ri = 0; ri + 1 < ranges.Length; ri += 2)
                            for (int cand = ranges[ri]; cand <= ranges[ri + 1]; cand++)
                                if (usedKinds.Add(cand)) return cand;
                        return -1;
                    }
                    var active = new List<(int Number, int Pieces)>();
                    foreach (var pair in blk.OrderBy(x => x.Item2))
                    {
                        int num = pair.Item2, pcs = pieceCount[pair];
                        if (num < 0 || num > MaxKeyNumber) throw new Exception("block " + block + " key " + num + ": its number must be 0-" + MaxKeyNumber);
                        if (pcs > MaxKeyPieces) throw new Exception("block " + block + " has " + pcs + " keys numbered " + num + ": at most " + MaxKeyPieces + " to one door");
                        bool hasTarget = r.MapDoors.Any(d => d.Place == place && doorNumbers[d] == num) || r.Fences.Any(f => f.Place == place && fenceNumbers[f] == num);
                        if (hasTarget) active.Add((num, pcs));
                    }
                    // 1) 3-4 piece keys require kinds 9-12; 2) 2-piece keys prefer 5-8 then 9-12; 3) 1-piece keys prefer 0-4 then 5-12
                    foreach (var item in active.OrderByDescending(x => x.Pieces).ThenBy(x => x.Number))
                    {
                        int pref = item.Pieces >= 3 ? (item.Number >= 9 && item.Number <= 12 ? item.Number : item.Number <= 3 ? 9 + item.Number : -1)
                            : item.Pieces == 2 ? (item.Number >= 5 && item.Number <= 8 ? item.Number : item.Number <= 3 ? 5 + item.Number : -1)
                            : (item.Number >= 0 && item.Number <= 4 ? item.Number : -1);
                        int kind = item.Pieces >= 3 ? TakeFrom(pref, 9, 12)
                            : item.Pieces == 2 ? TakeFrom(pref, 5, 8, 9, 12)
                            : TakeFrom(pref, 0, 4, 5, 8, 9, 12);
                        if (kind < 0)
                            throw new Exception("block " + block + ": too many " + (item.Pieces >= 3 ? "3-4 piece" : item.Pieces == 2 ? "multi-piece" : "") + " keys for the game's 13-key table (0-12)");
                        kindByKey[(block, item.Number)] = kind;
                    }
                }
                var nextShow = new Dictionary<string, int>();
                int NextShowFlag(string place)
                {
                    int f = nextShow.TryGetValue(place, out int cur) ? cur : FirstKeyShowFlag;
                    if (f == FinishPadFlag) f++;        // never collide with FinishPadFlag (80)
                    if (f > LastKeyShowFlag) throw new Exception(place + ": at most 31 non-box key pickups per block (show flags 64-95)");
                    nextShow[place] = f + 1;
                    return f;
                }
                var piecesSoFar = new Dictionary<(int, int), int>();
                foreach (var k in rows)
                {
                    int block = I(k, "block", 1), number = I(k, "kind");
                    string place = PlaceOf(block), raw = Text(k, "id"), appears = Text(k, "appears", "fight");
                    if (number < 0 || number > MaxKeyNumber) throw new Exception("key " + raw + ": its number must be 0-" + MaxKeyNumber);
                    var doors = r.MapDoors.Where(d => d.Place == place && doorNumbers[d] == number).ToList();
                    var fences = r.Fences.Where(f => f.Place == place && fenceNumbers[f] == number).ToList();
                    if (doors.Count == 0 && fences.Count == 0)
                    {
                        // a key with no door of its number (Fight For Food's block 3): left out alone, the rest of the mission plays
                        Log.Warn("imported missions: " + slug + " key " + raw + " left out: no door in block " + block + " opens with key " + number + " (give one Opens with key " + number + " in the Level Editor)");
                        continue;
                    }
                    int kind = kindByKey[(block, number)], piece = piecesSoFar.TryGetValue((block, number), out int n) ? n : 0;
                    piecesSoFar[(block, number)] = piece + 1;
                    int show = appears == "box" ? 0 : NextShowFlag(place);
                    var was = oldKeys?.FirstOrDefault(x => x.Id == raw && x.Place == place && x.Kind == kind && x.Piece == piece);
                    var key = was != null ? Clone(was) : new Zones.Key { Id = Zones.Keys.Any(x => x.Id == raw && !oldPlaces.Contains(x.Place)) ? slug + "-" + raw : raw, Kind = kind, Piece = piece,
                        IconFlag = 0xC9 + kind, PieceFlag = PieceFlag(kind, piece), DoorFlag = 0xF3 + kind, ShowFlag = show, Reach = 15, OpenReach = 70 };
                    key.Place = place;
                    key.X = Keep(key.X, F(k, "x")); key.Y = Keep(key.Y, F(k, "y")); key.Z = Keep(key.Z, F(k, "z"));
                    key.Reach = Keep(key.Reach, F(k, "reach", key.Reach)); key.OpenReach = Keep(key.OpenReach, F(k, "openReach", key.OpenReach));
                    switch (appears)
                    {
                        case "fight":
                            string fight = Text(k, "fight");
                            var g = r.Groups.FirstOrDefault(x => x.Block == block && x.Raw == fight);
                            if (g.Id == null) throw new Exception("key " + raw + " comes out after fight \"" + fight + "\", which block " + block + " doesn't have");
                            key.After = g.Id;
                            if (was == null || key.ShowFlag >= FirstBreakFlag) key.ShowFlag = show;
                            break;
                        case "start":
                            key.After = "";
                            if (key.ShowFlag >= FirstBreakFlag) key.ShowFlag = show;
                            break;
                        case "box":
                            key.After = "";
                            key.ShowFlag = FlagFor(block, Text(k, "box"));
                            r.KeyBoxes[key.Id] = Text(k, "box");
                            break;
                        default: throw new Exception("key " + raw + ": appears \"" + appears + "\" (fight, start or box)");
                    }
                    foreach (var d in doors) d.Key = kind;      // the door reads the allocated key kind's own door flag
                    foreach (var f in fences) f.Key = kind;     // the terminal asks for the allocated key kind's own pieces
                    r.Keys.Add(key);
                }
            }
            else if (oldKeys != null)
                foreach (var k in oldKeys)
                {
                    bool door = r.MapDoors.Any(d => d.Place == k.Place && d.Key == k.Kind) || r.Fences.Any(f => f.Place == k.Place && f.Key == k.Kind), fight = string.IsNullOrEmpty(k.After) || r.Spawns.Any(s => s.Id == k.After && s.Place == k.Place);
                    if (r.Maps.Any(x => x.Id == k.Place) && door && fight) r.Keys.Add(Clone(k));
                    else Log.Warn("imported missions: " + k.Id + " left out: " + (!door ? "its door is no longer in its block" : !fight ? "its fight " + k.After + " is no longer in its block" : "its block is gone"));
                }
        }
        /// <summary>
        /// The mission's laser fences (Mission Importer's Laser fence tool, MongoDB 'fences': [{id, block, x,y,z (post A), x2,y2,z2 (post B), model, wall, key,
        /// terminal: {x, y, z, facing, model}, reach}]; sheets/laser_fences.json says what each is). Each gets switch 48 + its number in its block; a key of its
        /// number opens it at its terminal. Read before the keys, so a key with a fence and no door stays in.
        /// </summary>
        static void LaserFences(Dictionary<string, object> m, Rows r, string slug, Func<int, string> placeOf)
        {
            if (!m.ContainsKey("fences")) return;
            var count = new Dictionary<string, int>();
            foreach (var f in List(m, "fences"))
            {
                int block = I(f, "block", 1), key = I(f, "key");
                string place = placeOf(block), raw = Text(f, "id");
                if (key < 0 || key > MaxKeyNumber) throw new Exception("laser fence " + raw + ": its key must be 0-" + MaxKeyNumber);
                int n = count.TryGetValue(place, out int c) ? c : 0;
                if (n >= FenceFlags) throw new Exception("block " + block + ": at most " + FenceFlags + " laser fences");
                count[place] = n + 1;
                var t = f.TryGetValue("terminal", out var to) ? to as Dictionary<string, object> : null;
                if (t == null) throw new Exception("laser fence " + raw + " has no terminal");
                r.Fences.Add(new Zones.Fence { Id = slug + "-" + raw, Place = place, Model = I(f, "model"), Wall = I(f, "wall"), Key = key, Flag = FirstFenceFlag + n, TerminalModel = I(t, "model"),
                    AX = F(f, "x"), AY = F(f, "y"), AZ = F(f, "z"), BX = F(f, "x2"), BY = F(f, "y2"), BZ = F(f, "z2"),
                    TX = F(t, "x"), TY = F(t, "y"), TZ = F(t, "z"), TRy = F(t, "facing"), Reach = F(f, "reach", 30) });
            }
        }
        /// <summary>
        /// The Level Editor's Map objects (creator 2026-11-23: checkpoints, healing pads, PP refills, scenery of the block's own map): kinds with tool
        /// 'object' in sheets/map_objects.json; ZoneFiles writes them into the block's set_r0.
        /// </summary>
        static void MapThings(Dictionary<string, object> m, Rows r, string slug, Func<int, string> placeOf)
        {
            if (!m.ContainsKey("objects")) return;
            foreach (var o in List(m, "objects"))
            {
                string kind = Text(o, "kind"), raw = Text(o, "id");
                var k = Zones.MapObjectKinds.FirstOrDefault(x => x.Id == kind && x.Tool == "object");
                if (k == null) throw new Exception("map object " + raw + ": '" + kind + "' isn't a kind the Map object tool places");
                int model = I(o, "model");
                if (model < 0 || k.ModelBase + model > k.Last) throw new Exception("map object " + raw + ": model " + model + " is past the " + k.Label + " rows");
                r.Things.Add(new Zones.Thing { Id = slug + "-" + raw, Place = placeOf(I(o, "block", 1)), Kind = kind, Model = model,
                    X = F(o, "x"), Y = F(o, "y"), Z = F(o, "z"), Ry = F(o, "facing"), Scale = F(o, "scale", 1) });
            }
        }
        /// <summary>Laser fences' switches (sheets/laser_fences.json): 48 up, under the keys' show flags.</summary>
        const int FirstFenceFlag = 48, FenceFlags = 16;
        /// <summary>A mission's counter of its own (a door in a lobby) and the people standing by it.</summary>
        static void CounterAndPeople(Dictionary<string, object> m, Rows r, string name, string slug, string city)
        {
            // a counter of its own: a door in a lobby that opens this mission's list
            var counter = m.TryGetValue("newCounter", out var nc) ? nc as Dictionary<string, object> : null;
            int number = I(m, "counter");
            if (counter != null)
            {
                string place = Text(counter, "place");
                if (!Zones.Maps.Any(x => x.Id == place && x.Kind == "lobby")) throw new Exception("its counter's place \"" + place + "\" is not a lobby");
                if (Generated.Counters.Rows.Any(x => x.Number == number)) throw new Exception("counter " + number + " is already one of the server's counters");
                int entry = 1 + Zones.Doors.Where(x => x.Place == place).Select(x => x.Entry).Concat(Zones.Objects.Where(x => x.Place == place).Select(x => x.Entry)).DefaultIfEmpty(0).Max();
                r.CounterRows.Add(new Counters.Row { Id = slug + "-counter", City = city, Name = Text(counter, "name", name), Text = Text(counter, "text", Text(m, "orders")), List = "missions",
                    Number = number, MissionsFrom = number, Background = I(counter, "background"), CursorX = 640, CursorY = 425 });
                float ry = F(counter, "facing"), rad = ry * (float)Math.PI / 180f;
                r.Doors.Add(new Zones.Door { Id = slug + "-counter-door", Place = place, Only = "always", Counter = number, Entry = entry, Anim = 2,
                    X = F(counter, "x"), Y = F(counter, "y"), Z = F(counter, "z"), Ry = ry, BackX = F(counter, "x") - 40 * (float)Math.Sin(rad), BackY = F(counter, "y"),
                    BackZ = F(counter, "z") - 40 * (float)Math.Cos(rad), BackDir = (ry + 180) % 360, Box = new[] { 10f, 80f, 20f, 20f }, Move = new[] { 15f, 0f, 100f }, CameraBox = CameraBox, CameraMove = CameraMove });
            }
            else if (!Generated.Counters.Rows.Any(x => x.Number == number && x.List == "missions")) throw new Exception("counter " + number + " is not a mission counter");
            // people standing by its counter (a model number from dev/NPCs.json), in a lobby
            foreach (var n in List(m, "npcs"))
            {
                string place = Text(n, "place");
                if (!Zones.Maps.Any(x => x.Id == place && x.Kind == "lobby")) throw new Exception("an NPC's place \"" + place + "\" is not a lobby");
                int model = I(n, "model");
                if (model < 0 || model > 0xFFFF) throw new Exception("an NPC's model " + model);
                r.Npcs.Add(new Shops.Row { Id = slug + "-npc-" + r.Npcs.Count, Place = place, Model = model, X = F(n, "x"), Y = F(n, "y"), Z = F(n, "z"), Ry = F(n, "facing") });
            }
        }
        /// <summary>A door left arriving at 0, 0, 0: players arrive at the block's player spawn (the importer's rule).</summary>
        static bool Unset(Dictionary<string, object> d) => F(d, "arriveX") == 0 && F(d, "arriveY") == 0 && F(d, "arriveZ") == 0;
        static readonly System.Reflection.MethodInfo memberwise = typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        static T Clone<T>(T o) => (T)memberwise.Invoke(o, null);
        /// <summary>The server's value when the saved one is the same but for the guide's rounding (dev/Missions.json gives positions to 0.1).</summary>
        static float Keep(float was, float now) => Math.Abs(was - now) < 0.06f ? was : now;
        static string KindOf(Zones.BlockDoor d) => d.Ends == "finish" ? "end" : d.Ends == "cancel" ? "start" : d.Number == 1 ? "next" : "back";
        /// <summary>
        /// One of the server's own missions (the sheets': Unsafe Passage, Mad Creatures, Plains Overlord) as the importer saved it over the server's
        /// (a "Missions" row with replaces = true and the server mission's name). It keeps the mission's quest numbers and place ids, so its boss, the
        /// boss's boxes, exits and everything the importer doesn't show stay as they are. Each row the importer shows that is still the server's (same id,
        /// same block) is the server's own row with only what was changed set, so a save with nothing changed plays exactly as before; rows it adds are
        /// made the way imported missions' are; rows taken out are gone. Nothing is changed until the whole mission checks out.
        /// </summary>
        public static void Over(Dictionary<string, object> m, MongoLite db, MongoLite boxes)
        {
            string name = Text(m, "_id"), slug = Slug(name);
            var own = Counters.Missions.Where(x => x.Group == name).ToList();
            if (own.Count == 0) throw new Exception("the server has no mission named " + name);
            var c = own.FirstOrDefault(x => x.Rank == "C") ?? own.OrderBy(x => x.Quest).First();
            int quest = c.Quest;
            string city = c.City;
            var oldMaps = Zones.Maps.Where(x => x.Quest == quest).OrderBy(x => x.Zone).ToList();
            var oldPlaces = new HashSet<string>(oldMaps.Select(x => x.Id));
            var r = new Rows();
            var blocks = db.All(name + " - Blocks").OrderBy(b => I(b, "block")).ToList();
            if (blocks.Count == 0) throw new Exception("it has no blocks (" + name + " - Blocks)");
            for (int i = 0; i < blocks.Count; i++)
            {
                var b = blocks[i];
                string file = Text(b, "map");
                if (file.Length < 13 || !file.StartsWith("xf_sn_")) throw new Exception("block " + (i + 1) + ": map \"" + file + "\" is not a map file name like xf_sn_sn1200_00");
                int area = Array.IndexOf(Areas, file.Substring(6, 2));
                if (area < 0 || !int.TryParse(file.Substring(8, 4), out int mapId)) throw new Exception("block " + (i + 1) + ": map " + file + " has no area in the game's table");
                Zones.Map map;
                if (i < oldMaps.Count) map = Clone(oldMaps[i]);
                else
                {
                    string id = slug + "-" + (i + 1);
                    if (Zones.Maps.Any(x => x.Id == id && !oldPlaces.Contains(x.Id))) throw new Exception("block " + (i + 1) + ": place " + id + " is already one of the server's places");
                    map = new Zones.Map { Id = id, Quest = quest, Entry = 0, Kind = ZoneFiles.MissionKind, Name = oldMaps.Count > 0 ? oldMaps[0].Name : name,
                        Menu = oldMaps.Count > 0 ? oldMaps[0].Menu : Clip(name, 15), Init = new uint[] { 0x50006, 0x1, 0x400, 0x100, 0x1400 }, File = "" };
                }
                map.Zone = i;
                if (map.File != file) { map.File = file; map.Area = area; map.MapId = mapId; }
                map.Title = Text(b, "title", map.Title ?? "Block " + (i + 1));
                map.Music = I(b, "music", map.Music);
                map.X = Keep(map.X, F(b, "x")); map.Y = Keep(map.Y, F(b, "y")); map.Z = Keep(map.Z, F(b, "z")); map.Dir = Keep(map.Dir, F(b, "facing"));
                r.Maps.Add(map);
            }
            var places = new HashSet<string>(r.Maps.Select(x => x.Id));
            string Place(int block) => block >= 1 && block <= r.Maps.Count ? r.Maps[block - 1].Id : throw new Exception("block " + block + " is not one of its " + r.Maps.Count + " blocks");
            foreach (var k in List(m, "ranks"))
            {
                string rank = Text(k, "rank");
                int at = Array.IndexOf(Ranks, rank);
                if (at < 0) throw new Exception("rank \"" + rank + "\" (C, B, A, S or S2)");
                var was = own.FirstOrDefault(x => x.Rank == rank);
                var row = was != null ? Clone(was) : new Counters.Mission { Id = slug + "-" + rank.ToLowerInvariant(), City = city, Group = name, Rank = rank, Title = name + " " + rank,
                    Order = Ranks.Length - 1 - at, Quest = quest + at, Difficulty = at, Location = c.Location, Orders = c.Orders, ClearText = c.ClearText, Counter = c.Counter };
                row.Location = Text(m, "location", row.Location); row.Orders = Text(m, "orders", row.Orders); row.ClearText = Text(m, "clearText", row.ClearText);
                row.Counter = I(m, "counter", row.Counter);
                row.RequiredLevel = I(k, "requiredLevel", row.RequiredLevel); row.EnemyLevel = Math.Max(1, I(k, "enemyLevel", row.EnemyLevel));
                row.PartyMin = Math.Max(1, I(k, "partyMin", row.PartyMin)); row.PartyMax = Math.Min(6, Math.Max(1, I(k, "partyMax", row.PartyMax))); row.Reward = I(k, "reward", row.Reward);
                row.HpPercent = I(k, "hpPercent", row.HpPercent > 0 ? row.HpPercent : DefaultBoost[at]); row.DamagePercent = I(k, "damagePercent", row.DamagePercent > 0 ? row.DamagePercent : DefaultBoost[at]);
                row.ExpPercent = Math.Max(1, I(k, "expPercent", row.ExpPercent > 0 ? row.ExpPercent : 100));
                r.Missions.Add(row);
            }
            if (!r.Missions.Any(x => x.Rank == "C")) throw new Exception("it needs a C rank (its blocks are the C rank's)");
            // enemies: the server's groups keep their numbers (and so their hit slots) while none is taken out; new ones come after them
            var oldSpawns = Zones.Spawns.Where(x => oldPlaces.Contains(x.Place)).ToList();
            foreach (var g in db.All(name + " - Enemies").GroupBy(e => I(e, "block")))
            {
                string place = Place(g.Key);
                if (Zones.Bosses.Any(x => x.Place == place)) throw new Exception("block " + g.Key + " has a boss, so enemy groups can't be placed in it yet");
                Zones.Spawn WasOf(Dictionary<string, object> e) => oldSpawns.FirstOrDefault(x => x.Id == Text(e, "_id") && x.Place == place);
                int group = 0;
                foreach (var e in g.OrderBy(x => WasOf(x)?.Group ?? 1000).ThenBy(x => Text(x, "_id")))
                {
                    group++;
                    var builtWaves = ReadEnemyWaves(e);
                    var was = WasOf(e);
                    string raw = Text(e, "_id");
                    var s = was != null ? Clone(was) : new Zones.Spawn { Id = Zones.Spawns.Any(x => x.Id == raw && !oldPlaces.Contains(x.Place)) ? slug + "-" + raw : raw, Size = 10 };
                    s.Place = place; s.Group = group; s.Slot = 16 + 48 * (group - 1);
                    s.X = Keep(s.X, F(e, "x")); s.Y = Keep(s.Y, F(e, "y")); s.Z = Keep(s.Z, F(e, "z")); s.Ry = Keep(s.Ry, F(e, "facing"));
                    s.Trigger = Keep(s.Trigger, F(e, "wake", 200)); s.Roam = Keep(s.Roam, F(e, "walk", 200));
                    bool same = was != null && was.Waves.Length == builtWaves.Count
                        && was.Waves.Zip(builtWaves, (wa, wb) => wa.Enemies.Length == wb.Enemies.Length
                            && wa.Enemies.Zip(wb.Enemies, (a, b2) => a.Enemy == b2.Enemy && a.Count == b2.Count).All(eq => eq)).All(eq => eq);
                    if (!same)
                    {
                        for (int wi = 0; wi < builtWaves.Count; wi++)
                        {
                            if (was != null && wi < was.Waves.Length)
                            {
                                if (builtWaves[wi].Formation == 0) builtWaves[wi].Formation = was.Waves[wi].Formation;
                                if (builtWaves[wi].Delay == 0) builtWaves[wi].Delay = was.Waves[wi].Delay;
                            }
                        }
                        s.Waves = builtWaves.ToArray();
                    }
                    s.Size = Math.Max(s.Size, SpawnSize(s.Waves));
                    r.Spawns.Add(s);
                    r.Groups.Add((g.Key, raw, s.Id, Text(e, "fromBox")));
                    if (On(e, "sequencing")) r.Sequenced.Add(s.Id);      // one at a time (creator 2026-12-01: both)
                }
            }
            // doors: the server's keep where they lead (lobby, arrival, door boxes) unless the block they lead to or their lobby changed
            string finishTo = Text(m, "finishTo"), cancelTo = Text(m, "cancelTo");
            var oldBlockDoors = Zones.BlockDoors.Where(x => oldPlaces.Contains(x.Place)).ToList();
            var oldMapDoors = Zones.MapDoors.Where(x => oldPlaces.Contains(x.Place)).ToList();
            var oldPads = Zones.Teleporters.Where(x => oldPlaces.Contains(x.Place)).ToList();
            foreach (var d in db.All(name + " - Doors"))
            {
                int block = I(d, "block");
                string kind = Text(d, "kind"), raw = Text(d, "_id"), place = Place(block);
                string NewId(IEnumerable<string> taken) => taken.Contains(raw) ? slug + "-" + raw : raw;
                float x = F(d, "x"), y = F(d, "y"), z = F(d, "z"), ry = F(d, "facing");
                switch (kind)
                {
                    case "next": case "back": case "start": case "end":
                    {
                        Zones.Map to = null;
                        if (kind == "next") { if (block >= r.Maps.Count) throw new Exception("door " + raw + ": block " + block + " is the last, it has no next block (use an end door)"); to = r.Maps[block]; }
                        if (kind == "back") { if (block <= 1) throw new Exception("door " + raw + ": block 1 has no block before it (use a start door)"); to = r.Maps[block - 2]; }
                        string lobby = kind == "end" ? finishTo : kind == "start" ? cancelTo : null;
                        Zones.Map lobbyMap = null;
                        if (!string.IsNullOrEmpty(lobby)) lobbyMap = Zones.Maps.FirstOrDefault(q => q.Id == lobby && q.Kind == "lobby") ?? throw new Exception("door " + raw + ": \"" + lobby + "\" is not a lobby");
                        var was = oldBlockDoors.FirstOrDefault(q => q.Id == raw && q.Place == place && KindOf(q) == kind);
                        Zones.BlockDoor door;
                        if (was != null) door = Clone(was);
                        else
                        {
                            if (to == null && lobbyMap == null) lobbyMap = Zones.Maps.First(q => q.Kind == "lobby");
                            door = new Zones.BlockDoor { Id = NewId(Zones.BlockDoors.Where(q => !oldPlaces.Contains(q.Place)).Select(q => q.Id)), Number = kind == "next" || kind == "end" ? 1 : 2,
                                Entry = kind == "back" ? 1 : 0, Ends = kind == "end" ? "finish" : kind == "start" ? "cancel" : "none", Anim = 2, Box = DoorBox, Move = DoorMove, CameraBox = CameraBox, CameraMove = CameraMove };
                        }
                        door.Place = place;
                        door.X = Keep(door.X, x); door.Y = Keep(door.Y, y); door.Z = Keep(door.Z, z); door.Ry = Keep(door.Ry, ry);
                        if (to != null)
                        {
                            if (was == null || door.To != to.Id) { door.ArriveX = to.X; door.ArriveY = to.Y; door.ArriveZ = to.Z; door.ArriveDir = to.Dir; }
                            if (!Unset(d)) { door.ArriveX = Keep(door.ArriveX, F(d, "arriveX")); door.ArriveY = Keep(door.ArriveY, F(d, "arriveY")); door.ArriveZ = Keep(door.ArriveZ, F(d, "arriveZ")); door.ArriveDir = Keep(door.ArriveDir, F(d, "arriveFacing")); }
                            door.To = to.Id;
                        }
                        else if (lobbyMap != null && (was == null || door.To != lobbyMap.Id))
                        {
                            door.To = lobbyMap.Id; door.ArriveX = lobbyMap.X; door.ArriveY = lobbyMap.Y; door.ArriveZ = lobbyMap.Z; door.ArriveDir = lobbyMap.Dir;
                        }
                        r.BlockDoors.Add(door);
                        break;
                    }
                    case "door":
                    {
                        var was = oldMapDoors.FirstOrDefault(q => q.Id == raw && q.Place == place);
                        var door = was != null ? Clone(was) : new Zones.MapDoor { Id = NewId(Zones.MapDoors.Where(q => !oldPlaces.Contains(q.Place)).Select(q => q.Id)), Locked = 0, Key = 255, ClearFlag = 0 };
                        door.Place = place; door.Model = I(d, "model", door.Model); door.Key = DoorKey(d, was != null ? door.Key : 255);
                        door.X = Keep(door.X, x); door.Y = Keep(door.Y, y); door.Z = Keep(door.Z, z); door.Ry = Keep(door.Ry, ry);
                        r.MapDoors.Add(door);
                        break;
                    }
                    case "warp":
                    {
                        var was = oldPads.FirstOrDefault(q => q.Id == raw && q.Place == place);
                        var pad = was != null ? Clone(was) : new Zones.Teleporter { Id = NewId(Zones.Teleporters.Where(q => !oldPlaces.Contains(q.Place)).Select(q => q.Id)), Warp = true, ShowFlag = 0xFFFF };
                        pad.Place = place;
                        pad.X = Keep(pad.X, x); pad.Y = Keep(pad.Y, y); pad.Z = Keep(pad.Z, z); pad.Ry = Keep(pad.Ry, ry);
                        pad.ToX = Keep(pad.ToX, F(d, "arriveX")); pad.ToY = Keep(pad.ToY, F(d, "arriveY")); pad.ToZ = Keep(pad.ToZ, F(d, "arriveZ")); pad.ToDir = Keep(pad.ToDir, F(d, "arriveFacing"));
                        pad.Radius = Keep(pad.Radius, F(d, "radius", 20));
                        r.Teleporters.Add(pad);
                        break;
                    }
                    default: throw new Exception("door " + raw + ": kind \"" + kind + "\" (next, back, start, end, door or warp)");
                }
            }
            if (!r.BlockDoors.Any(x => x.Ends == "finish" && x.Place == r.Maps.Last().Id))
                throw new Exception("its last block has no end door, so it could never be finished");
            for (int i = 0; i < r.Maps.Count - 1; i++)
                if (!r.BlockDoors.Any(x => x.Place == r.Maps[i].Id && x.To == r.Maps[i + 1].Id)) throw new Exception("block " + (i + 1) + " has no next door to block " + (i + 2));
            // boxes: the mission's list in the boxes' database (the importer writes the list the server already reads), one stand-in row per box
            if (boxes != null)
                foreach (var b in boxes.All(name))
                {
                    string place = Text(b, "place");
                    if (!places.Contains(place)) continue;
                    r.Boxes.Add(new Zones.Box { Id = Text(b, "_id"), Place = place, MongoList = name, X = F(b, "x"), Y = F(b, "y"), Z = F(b, "z"), Ry = F(b, "facing"),
                        Model = I(b, "model"), Hits = Math.Max(1, I(b, "hits", 1)), Table = I(b, "dropTable"), Type = I(b, "dropType"), ShowFlag = I(b, "showFlag", 32), Slot = I(b, "id") });
                }
            foreach (var w in db.All(name + " - Rewards"))
            {
                string item = Text(w, "item");
                if (!uint.TryParse(item, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint code)) throw new Exception("reward " + Text(w, "_id") + ": item \"" + item + "\" is not an item code");
                r.Rewards.Add(new Zones.Reward { Mission = slug, Rank = Text(w, "rank"), Code = code, Name = Text(w, "name") });
            }
            FinishAfterFights(db.All(name + " - Doors"), r);
            KeysAndReleases(m, r, slug, Zones.Keys.Where(x => oldPlaces.Contains(x.Place)).ToList(), oldPlaces);
            CounterAndPeople(m, r, name, slug, city);
            // all of it checked: the server's rows for this mission make way for these
            Zones.Maps = Zones.Maps.Where(x => !oldPlaces.Contains(x.Id)).ToArray();
            Counters.Missions = Counters.Missions.Where(x => x.Group != name).ToArray();
            Zones.Spawns = Zones.Spawns.Where(x => !oldPlaces.Contains(x.Place)).ToArray();
            Zones.Boxes = Zones.Boxes.Where(x => !oldPlaces.Contains(x.Place)).ToArray();
            Zones.BlockDoors = Zones.BlockDoors.Where(x => !oldPlaces.Contains(x.Place)).ToArray();
            Zones.MapDoors = Zones.MapDoors.Where(x => !oldPlaces.Contains(x.Place)).ToArray();
            Zones.Teleporters = Zones.Teleporters.Where(x => !oldPlaces.Contains(x.Place)).ToArray();
            Zones.Rewards = Zones.Rewards.Where(x => x.Mission != slug).ToArray();
            Zones.Keys = Zones.Keys.Where(x => !oldPlaces.Contains(x.Place)).ToArray();
            Zones.Fences = Zones.Fences.Where(x => !oldPlaces.Contains(x.Place)).ToArray();
            Zones.Things = Zones.Things.Where(x => !oldPlaces.Contains(x.Place)).ToArray();
            Add(r);
            Replaced.Add(name);
            ReplacedSlugs.Add(slug);
            if (Text(m, "ownDrops").Equals("True", StringComparison.OrdinalIgnoreCase)) OwnDrops.Add(name);
            Log.Info("imported missions: your version of " + name + " plays in place of the server's (" + r.Maps.Count + " blocks, " + r.Missions.Count + " ranks, " + r.Spawns.Count + " enemy groups, " + r.Boxes.Count + " boxes)");
        }
        static string Clip(string s, int n) => s.Length <= n ? s : s.Substring(0, n);
        static void Add(Rows r)
        {
            Zones.Maps = Zones.Maps.Concat(r.Maps).ToArray();
            Counters.Missions = Counters.Missions.Concat(r.Missions).ToArray();
            Zones.Spawns = Zones.Spawns.Concat(r.Spawns).ToArray();
            Zones.Boxes = Zones.Boxes.Concat(r.Boxes).ToArray();
            Zones.BlockDoors = Zones.BlockDoors.Concat(r.BlockDoors).ToArray();
            Zones.MapDoors = Zones.MapDoors.Concat(r.MapDoors).ToArray();
            Zones.Teleporters = Zones.Teleporters.Concat(r.Teleporters).ToArray();
            Zones.Rewards = Zones.Rewards.Concat(r.Rewards).ToArray();
            Counters.Rows = Counters.Rows.Concat(r.CounterRows).ToArray();
            Zones.Doors = Zones.Doors.Concat(r.Doors).ToArray();
            Zones.Keys = Zones.Keys.Concat(r.Keys).ToArray();
            Zones.Fences = Zones.Fences.Concat(r.Fences).ToArray();
            Zones.Things = Zones.Things.Concat(r.Things).ToArray();
            foreach (var kv in r.BoxFlags) BoxFlags[kv.Key] = kv.Value;
            foreach (var kv in r.SpawnFlags) SpawnFlags[kv.Key] = kv.Value;
            Sequenced.UnionWith(r.Sequenced);
            foreach (var kv in r.KeyBoxes) KeyBoxes[kv.Key] = kv.Value;
            foreach (var kv in r.PadsAfter) PadsAfter[kv.Key] = kv.Value;
            ImportedRewards.AddRange(r.Rewards);
            npcs.AddRange(r.Npcs);
        }
        static readonly List<Shops.Row> npcs = new List<Shops.Row>();
        /// <summary>The imported missions' people in a place (none for every place the sheets know, so their zone files are as before).</summary>
        public static List<Shops.Row> NpcsAt(string place) => npcs.Where(n => n.Place == place).ToList();
        /// <summary>The imported missions' rewards, which Loot.RewardRows adds to the sheet's (the sheet is read again on a dev PC).</summary>
        public static readonly List<Zones.Reward> ImportedRewards = new List<Zones.Reward>();
    }
}
