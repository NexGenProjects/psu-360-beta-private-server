using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// Missions made with the Mission Importer (added 2026-11-13: "mass import missions"), kept in MongoDB's "&lt;mongo_db&gt;-Missions" database and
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
        /// (added 2026-11-21: one enemy in Unsafe Passage can't die; b1-fight-2's 10th, 0x414, hit at 0 in five runs). Types 23/24/25 are one
        /// class (factory 82346190, params 0x64 in the table at 8203F5E0), only their numbers differ, so a wave of 10 takes size 30 (type 24).
        /// </summary>
        public static int SpawnSize(IEnumerable<Zones.Wave> waves) => waves.Any(w => w.Enemies.Sum(x => x.Count) > 9) ? 30 : 10;
        public static readonly string[] Ranks = { "C", "B", "A", "S", "S2" };
        public static readonly List<string> Loaded = new List<string>();
        /// <summary>Imported missions whose drop lists the importer wrote: the server leaves them as they are (no rows added from the sheets).</summary>
        public static readonly HashSet<string> OwnDrops = new HashSet<string>();

        /// <summary>The server's own missions the importer saved over (added 2026-11-13: "allow me to save over the server's own"), and their place slugs.</summary>
        public static readonly HashSet<string> Replaced = new HashSet<string>(), ReplacedSlugs = new HashSet<string>();

        static readonly Dictionary<string, string> boxLists = new Dictionary<string, string>();

        /// <summary>The place id a mission's block gets: "ruins-run-2".</summary>
        public static string Slug(string name)
        {
            var s = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
            while (s.Contains("--")) s = s.Replace("--", "-");
            return s.Trim('-');
        }

        internal static string Text(Dictionary<string, object> d, string k, string otherwise = "") => d != null && d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : otherwise;
        static double Num(Dictionary<string, object> d, string k, double otherwise = 0)
        {
            if (d == null || !d.TryGetValue(k, out var v) || v == null) return otherwise;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return otherwise; }
        }
        static float F(Dictionary<string, object> d, string k, double otherwise = 0) => (float)Num(d, k, otherwise);
        internal static int I(Dictionary<string, object> d, string k, int otherwise = 0) => (int)Math.Round(Num(d, k, otherwise));
        internal static List<Dictionary<string, object>> List(Dictionary<string, object> d, string k) =>
            d != null && d.TryGetValue(k, out var v) && v is List<object> l ? l.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();

        /// <summary>Reads every enabled mission of the database and adds its rows. A mission with a problem is left out whole, and the log says why.</summary>
        public static void Load(MongoLite db, MongoLite boxes)
        {
            List<Dictionary<string, object>> missions;
            try { missions = db.All(MissionList); }
            catch (Exception e) { Log.Warn("imported missions: " + MissionList + " unreadable (" + e.Message + ")"); return; }
            sharedCounters.Clear();
            CustomModelMaps.BeginLoad();
            foreach (var m in missions)
                if (!Text(m, "enabled", "True").Equals("False", StringComparison.OrdinalIgnoreCase) && m.TryGetValue("newCounter", out var nc0) && nc0 is Dictionary<string, object>) sharedCounters.Add(I(m, "counter"));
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
                    var others = MissionLayouts.Build(m, rows, db, boxes);      // its random layouts (added 2026-12-23)
                    Add(rows);
                    MissionLayouts.Add(others, Add);
                    MissionSets.Load(name, rows.Maps, db);      // Sega's own doors, fences, keys and switches of its blocks (added 2026-12-25)
                    MissionSets.OpenTheRest(name, rows.Maps);
                    Loaded.Add(name);
                    if (Text(m, "ownDrops").Equals("True", StringComparison.OrdinalIgnoreCase)) OwnDrops.Add(name);
                    Log.Info("imported missions: " + name + " (" + rows.Maps.Count + " blocks, " + rows.Missions.Count + " ranks, " + rows.Spawns.Count + " enemy groups, " + rows.Boxes.Count + " boxes" + (others.Rows.Count > 0 ? ", " + others.Rows.Count + " other layouts" : "") + ")");
                }
                catch (Exception e) { Log.Warn("imported missions: " + name + " left out: " + e.Message); }
            }
            try { CustomModelMaps.Prune(DataDir); } catch (Exception e) { Log.Warn("custom models: " + e.Message); }      // copies no mission uses any more (added 2026-12-22)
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
            public Dictionary<string, int> BoxFlags = new Dictionary<string, int>(), SpawnFlags = new Dictionary<string, int>(), BoxOpens = new Dictionary<string, int>();
            public HashSet<string> BoxWaits = new HashSet<string>();
            public HashSet<string> Sequenced = new HashSet<string>(), WaveSequenced = new HashSet<string>();
            public Dictionary<string, string> KeyBoxes = new Dictionary<string, string>();
            public Dictionary<Zones.Key, int> KeyNumbers = new Dictionary<Zones.Key, int>();
            public Dictionary<Zones.MapDoor, int> DoorNumbers = new Dictionary<Zones.MapDoor, int>();
            public Dictionary<Zones.Fence, int> FenceNumbers = new Dictionary<Zones.Fence, int>();
            public HashSet<Zones.MapDoor> ScriptedDoors = new HashSet<Zones.MapDoor>();
            public Dictionary<string, string> GoalsAfter = new Dictionary<string, string>();
            public Dictionary<string, int> GoalFlags = new Dictionary<string, int>();
            public Dictionary<string, int> GoesOn = new Dictionary<string, int>(), FightFlags = new Dictionary<string, int>(), EndFlags = new Dictionary<string, int>(), PadFlags = new Dictionary<string, int>(), PadWorks = new Dictionary<string, int>();
            public Dictionary<string, List<int>> GoalsWait = new Dictionary<string, List<int>>();
            public HashSet<string> GoalsAny = new HashSet<string>();
            public Dictionary<string, int> BoxesAfter = new Dictionary<string, int>();
            public Dictionary<string, string> DoorsAfter = new Dictionary<string, string>();
            public Dictionary<string, string> FencesAfter = new Dictionary<string, string>();      // fight fence -> the spawn whose group opens it (added 2026-12-21)      // fight door -> the spawn whose group opens it (added 2026-12-21)
        }

        /// <summary>A box's flag when it breaks ("place|box id"), the flag an enemy group waits on (spawn id), the box a key comes out of (key id).</summary>
        public static readonly Dictionary<string, int> BoxFlags = new Dictionary<string, int>(), SpawnFlags = new Dictionary<string, int>();
        /// <summary>
        /// A box's own flags, by "place|box id", as Sega's boxes carry them (added 2026-12-24): its row's raisesFlag as it breaks (BoxFlags), waitsFlag before it
        /// is there (BoxWaits; its show flag, which the server then doesn't raise as the block loads) and breakableAt before it can be broken (BoxOpens, +0x40).
        /// </summary>
        public static readonly HashSet<string> BoxWaits = new HashSet<string>();
        /// <summary>The rest of a box's flags (its row's alsoFlags), as Lobby.WorkFlag takes them.</summary>
        public static readonly Dictionary<string, List<int>> BoxMore = new Dictionary<string, List<int>>();
        public static readonly Dictionary<string, int> BoxOpens = new Dictionary<string, int>();
        static int? Flag(Dictionary<string, object> row, string key) { int f = I(row, key); return f > 0 && f < 0x100 ? f : (int?)null; }
        static void BoxFlagsOf(Dictionary<string, object> b, string place, Dictionary<string, int> raises, HashSet<string> waits, Dictionary<string, int> opens)
        {
            string at = place + "|" + Text(b, "_id");
            if (Flag(b, "raisesFlag") is int f) raises[at] = f;
            if (b.TryGetValue("alsoFlags", out var v) && v is System.Collections.IEnumerable more && !(v is string)) lock (BoxMore) BoxMore[at] = more.Cast<object>().Select(x => (int)Convert.ToDouble(x, CultureInfo.InvariantCulture)).ToList();
            if (Flag(b, "waitsFlag") != null) waits.Add(at);
            if (Flag(b, "breakableAt") is int o) opens[at] = o;
        }
        /// <summary>
        /// Enemy groups with Sequencing on (Level Editor, added 2026-11-21: "the player has to kill the first enemy to then see the 2nd enemy
        /// spawn and 3rd ... and so on"): their waves go out with "most out at once" 1 (wave +6, ZoneFiles.EnemyYnr), so the gateway lets the
        /// next one out only when the last has fallen. One wave, so the enemies keep the numbers they have (slot + 1 on).
        /// </summary>
        public static readonly HashSet<string> Sequenced = new HashSet<string>();
        /// <summary>
        /// Enemy groups with Sequencing in waves (Level Editor's "In waves (row by row)", Akari's design from her Debug branch, both kept as requested
        /// 2026-12-01: 'we do want a wave system and we want a 1 by 1 system both'): each row of the group is its own wave (saved "waveSequencing" with one wave a
        /// row), and the game lets out the next wave when every enemy of the last is down. The gateway numbers every wave's enemies one after another, so its
        /// size counts them all (WaveSize).
        /// </summary>
        public static readonly HashSet<string> WaveSequenced = new HashSet<string>();
        const int MostInAWave = 10, MostInAllWaves = 30, RoomInAGateway = 29;

        /// <summary>A group's waves when Sequencing is in waves: its saved "waves", or one wave a row of its "enemies" (as Akari's editor reads them).</summary>
        static List<Zones.Wave> WavesOf(Dictionary<string, object> e)
        {
            var raw = List(e, "waves");
            if (raw.Count == 0) raw = List(e, "enemies").Select(x => new Dictionary<string, object> { { "enemies", new List<object> { x } } }).ToList();
            var built = new List<Zones.Wave>();
            foreach (var w in raw)
            {
                var list = new List<Zones.WaveEnemy>();
                foreach (var x in List(w, "enemies"))
                {
                    string id = Text(x, "enemy");
                    var row = Zones.Enemies.FirstOrDefault(z => z.Id == id) ?? throw new Exception("enemy group " + Text(e, "_id") + ": no enemy \"" + id + "\" in enemies.json");
                    list.Add(new Zones.WaveEnemy { Enemy = id, Row = row.Row, Count = Math.Max(1, I(x, "count", 1)), Element = SpawnFields.ElementOf(x), Level = SpawnFields.LevelOf(x) });
                }
                if (list.Count > 0) built.Add(new Zones.Wave { Formation = I(w, "formation"), Delay = I(w, "delay"), Enemies = list.ToArray() });
            }
            if (built.Count == 0) throw new Exception("enemy group " + Text(e, "_id") + " has no enemies");
            if (built.Any(w => w.Enemies.Sum(x => x.Count) > MostInAWave)) throw new Exception("enemy group " + Text(e, "_id") + ": at most " + MostInAWave + " enemies a wave");
            if (built.Sum(w => w.Enemies.Sum(x => x.Count)) > MostInAllWaves) throw new Exception("enemy group " + Text(e, "_id") + ": at most " + MostInAllWaves + " enemies in all its waves");
            // the big gateway has 30 numbers and is one of them itself: a 30th enemy took the number of the block's first box, which then couldn't be broken (Beach Bum
            // Beast, 2026-12-25). Sega's own fights stay under it (9 in a small one, 24 in a big one)
            while (built.Sum(w => w.Enemies.Sum(x => x.Count)) > RoomInAGateway) built.Last().Enemies.OrderByDescending(x => x.Count).First().Count--;
            return built;
        }

        static readonly string[] StartKeys = { "at0A", "at0C", "at0E", "at1A", "at1C", "at1E" };

        /// <summary>
        /// A group's "sega" (added 2026-12-25: "I dont think the enemys correct"): what the online game's own enemy file says beside who and how many. Its waves
        /// {delay, formation, atOnce} and its starts, one per row of all the waves (the entry's +0x0A to +0x1E, ZoneFiles.EnemyYnr). It counts only while the
        /// group still has as many waves and rows as it was made for, so a group changed in the Level Editor plays as the editor shows it.
        /// </summary>
        static void SegaWaves(Dictionary<string, object> e, List<Zones.Wave> built)
        {
            if (!Zones.SpawnSegaWaves || !e.TryGetValue("sega", out var v) || !(v is Dictionary<string, object> sega)) return;
            var waves = List(sega, "waves"); var starts = List(sega, "starts"); var rows = built.SelectMany(w => w.Enemies).ToList();
            if (waves.Count != built.Count || starts.Count != rows.Count) return;
            for (int i = 0; i < built.Count; i++)
            {
                built[i].Delay = Math.Max(0, I(waves[i], "delay")); built[i].Formation = Math.Max(0, Math.Min(MostFormation, I(waves[i], "formation")));
                built[i].AtOnce = Math.Max(0, Math.Min(MostInAWave, I(waves[i], "atOnce")));
            }
            for (int i = 0; i < rows.Count; i++) rows[i].Starts = StartKeys.Select(k => I(starts[i], k)).ToArray();
        }
        const int MostFormation = 14;      // the game's table of offsets at 8273EDB8 has 15

        /// <summary>The gateway for a group in waves: every wave's enemies take numbers one after another, so all of them must fit (10, else 30).</summary>
        static int WaveSize(IEnumerable<Zones.Wave> waves) => waves.Sum(w => w.Enemies.Sum(x => x.Count)) > 9 ? 30 : 10;
        /// <summary>The Level Editor's category of each mission (its Missions row's category: story, event, trade-in, or none), for the GUARDIANS counter.</summary>
        static readonly Dictionary<string, string> categories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static string CategoryOf(string mission) => mission != null && categories.TryGetValue(mission, out var c) ? c : "";
        static bool On(Dictionary<string, object> d, string k) => Text(d, k).Equals("True", StringComparison.OrdinalIgnoreCase);
        public static readonly Dictionary<string, string> KeyBoxes = new Dictionary<string, string>();
        /// <summary>A finish pad (an end door's "after fight") and the enemy group whose fall brings it out (pad id -> spawn id).</summary>
        public static readonly Dictionary<string, string> GoalsAfter = new Dictionary<string, string>();
        /// <summary>A way on (BlockDoor id) that isn't there until this flag of its block is set (added 2026-12-23).</summary>
        public static readonly Dictionary<string, int> GoalFlags = new Dictionary<string, int>();
        /// <summary>
        /// A way on that takes the players along by itself (a next door's goesOn: the frames, 30 a second, it waits once its afterFight is won), as Sega's
        /// story missions go on after a fight; and the map flag an enemy group raises as its last one falls (its raisesFlag; +0x5C of Sega's spawn objects, which
        /// Sega's servers read), which other groups (waitsFlag, +0x5E), doors, fences and scripts of the block wait on. Added 2026-12-23.
        /// </summary>
        public static readonly Dictionary<string, int> GoesOn = new Dictionary<string, int>(), FightFlags = new Dictionary<string, int>();
        /// <summary>
        /// More of Sega's own flags in the story missions (added 2026-12-24): the flag that ends an enemy group (its row's endsFlag, +0x60 of the spawn), the flag a
        /// warp pad raises once it has carried someone (raisesFlag; its waitsFlag is its show flag), and the flags a next or end door waits for (afterFlags, a
        /// list: all of them on). Such a way on stays where it stands and comes out by OwnWayFlag.
        /// </summary>
        public static readonly Dictionary<string, int> EndFlags = new Dictionary<string, int>(), PadFlags = new Dictionary<string, int>(), PadWorks = new Dictionary<string, int>();      // PadWorks: a warp pad that lies there dark and carries nobody until this flag is on (worksFlag, Sega's list at +0x3C; added 2026-12-25)
        public static readonly Dictionary<string, List<int>> GoalsWait = new Dictionary<string, List<int>>();
        /// <summary>The ways on that come out once any one of their flags is on (the door row's afterAny; +5 = 0 of Sega's door), not all of them. Added 2026-12-25.</summary>
        public static readonly HashSet<string> GoalsAny = new HashSet<string>();
        public static bool WayOpen(string id, ICollection<int> on) => GoalsWait.TryGetValue(id, out var w) && (GoalsAny.Contains(id) ? w.Any(on.Contains) : w.All(on.Contains));
        public const int OwnWayFlag = 199;
        /// <summary>A fight door (MapDoor id) and the spawn whose group, once down, sets its flag (ClearFlag). Added 2026-12-21.</summary>
        public static readonly Dictionary<string, string> DoorsAfter = new Dictionary<string, string>();
        /// <summary>A fight fence (Fence id, no terminal) and the spawn whose group, once down, sets its switch. Added 2026-12-21.</summary>
        public static readonly Dictionary<string, string> FencesAfter = new Dictionary<string, string>();
        public const int FinishPadFlag = Zones.FinishPadFlag;
        const int FirstBreakFlag = 96, LastBreakFlag = 127;

        static readonly Dictionary<Zones.Key, int> keyNumbers = new Dictionary<Zones.Key, int>();
        static readonly Dictionary<Zones.MapDoor, int> doorNumbers = new Dictionary<Zones.MapDoor, int>();
        static readonly Dictionary<Zones.Fence, int> fenceNumbers = new Dictionary<Zones.Fence, int>();

        // Built-in missions predate editor numbers and used the same index within each kind range.
        static int LegacyNumber(int kind) => kind >= Zones.KeyKinds || kind < Zones.FirstTwoPieceKind ? kind
            : kind < Zones.FirstFourPieceKind ? kind - Zones.FirstTwoPieceKind : kind - Zones.FirstFourPieceKind;

        public static int EditorNumber(Zones.Key key) => keyNumbers.TryGetValue(key, out int number) ? number : LegacyNumber(key.Kind);
        public static int EditorNumber(Zones.MapDoor door) => doorNumbers.TryGetValue(door, out int number) ? number
            : door.Key < Zones.KeyKinds ? LegacyNumber(door.Key) : door.Key;
        public static int EditorNumber(Zones.Fence fence) => fenceNumbers.TryGetValue(fence, out int number) ? number : LegacyNumber(fence.Key);

        public static int PiecesOf(int kind) => kind < Zones.FirstTwoPieceKind ? 1 : kind < Zones.FirstFourPieceKind ? 2 : Zones.MaxPiecesPerKey;

        /// <summary>A piece's flag, from the table at 8203C250 (+6 on): kinds 0-4 0xD6 + kind, 5-8 0xDB on two each, 9-12 0xE3 on four each.</summary>
        public static int PieceFlag(int kind, int piece) => kind < 5 ? 0xD6 + kind : kind < 9 ? 0xDB + (kind - 5) * 2 + piece : 0xE3 + (kind - 9) * 4 + piece;

        static readonly float[] DoorBox = { 10, 48, 30, 20 }, DoorMove = { 0, 0, 40 }, CameraBox = { 0, 150, 20, 150 }, CameraMove = { 0, 30, -150 };

        /// <summary>The game's DATA folder (Storage sets it); null = not found, and every map counts as there.</summary>
        public static string DataDir;

        /// <summary>Whether a map file is in the game's DATA\Scene or Scene2: a mission on a map the game lacks would hang its loading. Added 2026-12-21.</summary>
        public static bool MapInGame(string file) => DataDir == null || File.Exists(Path.Combine(DataDir, "Scene", file + ".nbl")) || File.Exists(Path.Combine(DataDir, "Scene2", file + ".nbl"));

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
            if (Generated.Counters.Missions.Any(x => Slug(x.Group) == slug))
                throw new Exception("a mission with the place ids of \"" + name + "\" (slug \"" + slug + "\") already exists: rename it");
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
                if (!MapInGame(file)) throw new Exception("block " + (i + 1) + ": map " + file + " is not in the game's DATA/Scene or Scene2 (run the DLC Importer)");
                r.Maps.Add(new Zones.Map {
                    Id = slug + "-" + (i + 1), Quest = quest, Zone = i, Area = area, MapId = mapId, Entry = 0, File = file, Name = Text(m, "location", name), Kind = ZoneFiles.MissionKind,
                    Menu = Clip(Text(m, "location", name), 15), Title = Text(b, "title", "Block " + (i + 1)), Music = I(b, "music", -1),
                    X = F(b, "x"), Y = F(b, "y"), Z = F(b, "z"), Dir = F(b, "facing"), Init = new uint[] { 0x50006, 0x1, 0x400, 0x100, 0x1400 } });
            }
            // a boss row that names a map (sheets/bosses.json, map) counts only while its place is on it: a mission's blocks can be put in another order, and both orders have their rows (added 2026-12-25)
            if (Zones.Bosses.Any(x => x.Map != null && r.Maps.Any(p => p.Id == x.Place && p.File != x.Map)))
                Zones.Bosses = Zones.Bosses.Where(x => x.Map == null || !r.Maps.Any(p => p.Id == x.Place && p.File != x.Map)).ToArray();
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
                // a block whose boss is real (sheets/bosses.json) keeps no groups: the stand-in saved before its boss had a row takes the boss's numbers (added 2026-12-23)
                if (Zones.Bosses.Any(x => x.Place == Place(g.Key))) { Log.Info("imported missions: " + name + " block " + g.Key + " has its boss, its " + g.Count() + " enemy groups stay out"); continue; }
                int group = 0;
                foreach (var e in g.OrderBy(x => Text(x, "_id")))
                {
                    group++;
                    var waves = List(e, "waves");
                    if (waves.Count == 0) waves = new List<Dictionary<string, object>> { new Dictionary<string, object> { { "enemies", e.TryGetValue("enemies", out var en) ? en : new List<object>() } } };
                    var built = new List<Zones.Wave>();
                    foreach (var w in waves)
                    {
                        var list = new List<Zones.WaveEnemy>();
                        foreach (var x in List(w, "enemies"))
                        {
                            string id = Text(x, "enemy");
                            var row = Zones.Enemies.FirstOrDefault(z => z.Id == id) ?? throw new Exception("enemy group " + Text(e, "_id") + ": no enemy \"" + id + "\" in enemies.json");
                            list.Add(new Zones.WaveEnemy { Enemy = id, Row = row.Row, Count = Math.Max(1, I(x, "count", 1)), Element = SpawnFields.ElementOf(x), Level = SpawnFields.LevelOf(x) });
                        }
                        if (list.Count > 0) built.Add(new Zones.Wave { Formation = I(w, "formation"), Delay = I(w, "delay"), Enemies = list.ToArray() });
                    }
                    bool inWaves = On(e, "waveSequencing");
                    if (inWaves) built = WavesOf(e);
                    SegaWaves(e, built);
                    if (built.Count == 0) throw new Exception("enemy group " + Text(e, "_id") + " has no enemies");
                    if (built.Any(w => w.Enemies.Sum(x => x.Count) > 10)) throw new Exception("enemy group " + Text(e, "_id") + ": at most 10 enemies a wave");
                    r.Spawns.Add(new Zones.Spawn {
                        Id = slug + "-" + Text(e, "_id"), Place = Place(g.Key), Size = inWaves ? WaveSize(built) : SpawnSize(built), Group = group, Slot = 16 + 48 * (group - 1),
                        X = F(e, "x"), Y = F(e, "y"), Z = F(e, "z"), Ry = F(e, "facing"), Trigger = F(e, "wake", 200), Roam = F(e, "walk", 200), Waves = built.ToArray() });
                    r.Groups.Add((g.Key, Text(e, "_id"), r.Spawns.Last().Id, Text(e, "fromBox")));
                    if (I(e, "waitsFlag") > 0 && I(e, "waitsFlag") < 0x100) r.SpawnFlags[r.Spawns.Last().Id] = I(e, "waitsFlag");      // Sega's own flags (added 2026-12-23)
                    if (I(e, "raisesFlag") > 0 && I(e, "raisesFlag") < 0x3000 && (I(e, "raisesFlag") & 0xFFF) < 0x100) r.FightFlags[r.Spawns.Last().Id] = I(e, "raisesFlag");      // 0x1000 + n: switches flag n off (Lobby.WorkFlag)
                    if (Flag(e, "endsFlag") is int ends) r.EndFlags[r.Spawns.Last().Id] = ends;
                    if (On(e, "sequencing")) r.Sequenced.Add(r.Spawns.Last().Id);
                    if (inWaves) r.WaveSequenced.Add(r.Spawns.Last().Id);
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
                    ArriveX = ax, ArriveY = ay, ArriveZ = az, ArriveDir = adir, Box = SegaBox(d, 0, 4, DoorBox), Move = SegaBox(d, 4, 3, DoorMove), CameraBox = SegaBox(d, 13, 4, CameraBox), CameraMove = SegaBox(d, 17, 3, CameraMove) };
                switch (kind)
                {
                    case "next":
                        if (block >= r.Maps.Count) throw new Exception("door " + id + ": block " + block + " is the last, it has no next block (use an end door)");
                        var next = r.Maps[block];
                        if (Unset(d)) r.BlockDoors.Add(Gate(next.Id, "none", 1, 0, next.X, next.Y, next.Z, next.Dir));
                        else r.BlockDoors.Add(Gate(next.Id, "none", 1, 0, F(d, "arriveX", next.X), F(d, "arriveY", next.Y), F(d, "arriveZ", next.Z), F(d, "arriveFacing", next.Dir)));
                        if (I(d, "goesOn") > 0) r.GoesOn[r.BlockDoors.Last().Id] = I(d, "goesOn");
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
                            ToX = F(d, "arriveX"), ToY = F(d, "arriveY"), ToZ = F(d, "arriveZ"), ToDir = F(d, "arriveFacing"), Radius = F(d, "radius", 20), Warp = true, ShowFlag = Flag(d, "waitsFlag") ?? 0xFFFF, Model = I(d, "model") });      // model: the PSP maps have pads of their own (added 2026-12-25)
                        if (Flag(d, "raisesFlag") is int carried) r.PadFlags[r.Teleporters.Last().Id] = carried;
                        if (Flag(d, "worksFlag") is int lit) r.PadWorks[r.Teleporters.Last().Id] = lit;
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
                        Model = I(b, "model"), Hits = Math.Max(1, I(b, "hits", 1)), Table = I(b, "dropTable"), Type = I(b, "dropType"), ShowFlag = Flag(b, "waitsFlag") ?? I(b, "showFlag", 32), Slot = I(b, "id") });
                    BoxFlagsOf(b, place, r.BoxFlags, r.BoxWaits, r.BoxOpens);
                }
            }

            foreach (var w in db.All(name + " - Rewards"))
            {
                string item = Text(w, "item");
                if (!uint.TryParse(item, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint code)) throw new Exception("reward " + Text(w, "_id") + ": item \"" + item + "\" is not an item code");
                r.Rewards.Add(new Zones.Reward { Mission = slug, Rank = Text(w, "rank"), Code = code, Name = Text(w, "name") });
            }
            FinishAfterFights(db.All(name + " - Doors"), r);
            ArenaBoxes(r);
            KeysAndReleases(m, r, slug, null, new HashSet<string>());
            CounterAndPeople(m, r, name, slug, city);
            return r;
        }

        /// <summary>Each rank's enemy health and damage percent when a mission doesn't give them (added 2026-11-13): C 100, B 125, A 150, S 200, S2 250.</summary>
        public static readonly int[] DefaultBoost = { 100, 125, 150, 200, 250 };
        static int Boost(Dictionary<string, object> k, string key, int rank) => Math.Max(1, I(k, key, DefaultBoost[rank]));

        /// <summary>A door's key: 255 none, 0-12 the key of that number in its block opens it (the importer's "Opens with key").</summary>
        static int DoorKey(Dictionary<string, object> d, int otherwise)
        {
            int k = I(d, "key", otherwise);
            if (k == -1 || k == 255) return 255;
            if (k >= 0 && k < Zones.KeyKinds) return k;
            throw new Exception("door " + Text(d, "_id") + ": its key must be 0-12 or 255 (none)");
        }

        /// <summary>
        /// Ways on that come out after a fight (2026-11-14: "after he's killed it can spawn the finish zone for the mission on top of you"): the end or
        /// next door's "afterFight" names an enemy group of its block. Its goal stands where the group stood and waits on a flag of its own
        /// (GoalFlags), which the server sets as the group's last enemy falls. Sega's missions do the same: 132 of the full game's 1494 goals name one
        /// flag in the goal's appear-when list (+0x5C, given by 8211FDC0, asked by 82226660). Until 0.6.389 the goal was lifted out of reach and a
        /// yellow pad led into it, but a map without the pad's model (obj_param row 1500: 179 of the 256 such exits) never made the pad (2026-12-23).
        /// </summary>
        /// <summary>Fight doors' flags (added 2026-12-21, the full game's doors that open once a group is down): 16-31 of the block, under the boxes' 32.</summary>
        const int FirstFightDoorFlag = 16, LastFightDoorFlag = 31;

        static void FinishAfterFights(IEnumerable<Dictionary<string, object>> doors, Rows r)
        {
            // a door with a fight (kind door, afterFight): shut, its wait list holds a flag of the block the server sets when that group's last enemy falls
            var next = new Dictionary<string, int>();
            foreach (var d in doors.Where(x => Text(x, "kind") == "door" && Text(x, "afterFight").Length > 0))
            {
                int block = I(d, "block");
                string fight = Text(d, "afterFight"), place = block >= 1 && block <= r.Maps.Count ? r.Maps[block - 1].Id : null;
                var g = r.Groups.FirstOrDefault(x => x.Block == block && x.Raw == fight);
                float x = F(d, "x"), z = F(d, "z");
                var door = r.MapDoors.FirstOrDefault(q => q.Place == place && Math.Abs(q.X - x) < 0.01f && Math.Abs(q.Z - z) < 0.01f);
                if (g.Id == null || door == null) { Log.Warn("imported missions: door " + Text(d, "_id") + " waits on fight \"" + fight + "\", which block " + block + " doesn't have: it opens for anyone"); continue; }
                int flag = next.TryGetValue(place, out int n) ? n : FirstFightDoorFlag;
                if (flag > LastFightDoorFlag) { Log.Warn("imported missions: block " + block + " has more than 16 fight doors: door " + Text(d, "_id") + " opens for anyone"); continue; }
                next[place] = flag + 1;
                door.ClearFlag = flag;
                r.DoorsAfter[door.Id] = g.Id;
            }
            BossDoors(doors, r);
            foreach (var d in doors.Where(x => (Text(x, "kind") == "end" || Text(x, "kind") == "next") && FlagsOn(x).Count > 0))      // ways on that wait for flags (added 2026-12-24)
            {
                int block = I(d, "block");
                string id = "-" + Text(d, "_id");
                var way = block >= 1 && block <= r.Maps.Count ? r.BlockDoors.FirstOrDefault(b => b.Place == r.Maps[block - 1].Id && b.Id.EndsWith(id)) : null;
                if (way == null) { Log.Warn("imported missions: door " + Text(d, "_id") + " can't wait on its flags: it is there from the start"); continue; }
                r.GoalFlags[way.Id] = OwnWayFlag;
                r.GoalsWait[way.Id] = FlagsOn(d);
                if (On(d, "afterAny")) r.GoalsAny.Add(way.Id);
            }
            foreach (var d in doors.Where(x => (Text(x, "kind") == "end" || Text(x, "kind") == "next") && FlagsOn(x).Count == 0 && Text(x, "afterFight").Length > 0 && !WaitsOnBoss(x, r)))      // next: added 2026-12-23, an arena that is not the last block
            {
                int block = I(d, "block");
                string fight = Text(d, "afterFight"), place = block >= 1 && block <= r.Maps.Count ? r.Maps[block - 1].Id : null;
                var g = r.Groups.FirstOrDefault(x => x.Block == block && x.Raw == fight);
                var spawn = g.Id == null ? null : r.Spawns.FirstOrDefault(s => s.Id == g.Id);
                if (spawn == null)
                {
                    if (place == null || !place.Contains("-layout-z"))      // another layout's trial copy (MissionLayouts): its boss blocks are dropped again (added 2026-12-23)
                        Log.Warn("imported missions: " + Text(d, "kind") + " door " + Text(d, "_id") + " comes out after fight \"" + fight + "\", which block " + block + " doesn't have: it is there from the start");
                    continue;
                }
                float x = F(d, "x"), z = F(d, "z");
                var goal = r.BlockDoors.Where(b => b.Place == place && (Text(d, "kind") == "end" ? b.Ends == "finish" : b.Ends == "none" && b.Number == 1)).OrderBy(b => (b.X - x) * (b.X - x) + (b.Z - z) * (b.Z - z)).FirstOrDefault()
                    ?? throw new Exception("end door " + Text(d, "_id") + " comes out after fight \"" + fight + "\", but block " + block + " has no end door");
                goal.X = spawn.X; goal.Y = spawn.Y; goal.Z = spawn.Z;
                r.GoalFlags[goal.Id] = FinishPadFlag;
                r.GoalsAfter[goal.Id] = spawn.Id;
            }
        }

        /// <summary>
        /// An arena's boxes stay hidden until its fight is won (added 2026-12-23): Infinity's stand round the boss and wait for its flag, and stood inside
        /// it from the start here. Place -> the flag they show on: the gate's flag_defeat, or for a stand-in fight ("b3-boss", the importers') its pad's.
        /// </summary>
        public static readonly Dictionary<string, int> BoxesAfter = new Dictionary<string, int>();

        /// <summary>The flag a box shows on: a box with one of its own (not the importers' 32) keeps it.</summary>
        public static int BoxFlag(string place, int flag) => (flag == 32 || flag == 0xFFFF) && BoxesAfter.TryGetValue(place, out int f) ? f : flag;

        static void ArenaBoxes(Rows r)
        {
            foreach (var map in r.Maps)
            {
                var boss = Zones.Bosses.FirstOrDefault(b => b.Place == map.Id && b.Id != "de-ragan" && b.Id != "onmagoug" && b.FlagDefeat < 0x100);      // not the two built-in arenas, whose boxes name their flag
                if (boss != null) r.BoxesAfter[map.Id] = boss.FlagDefeat;
                else if (r.Groups.Any(g => g.Raw.EndsWith("-boss") && r.BlockDoors.Any(b => b.Place == map.Id && r.GoalsAfter.TryGetValue(b.Id, out var after) && after == g.Id))) r.BoxesAfter[map.Id] = FinishPadFlag;
            }
        }

        /// <summary>Part of a way on's own twenty numbers (its row's segaBox: +0xC to +0x5B of Sega's door: how wide it is, which way one walks, the camera), or the usual ones. Added 2026-12-25.</summary>
        static float[] SegaBox(Dictionary<string, object> door, int at, int n, float[] usual) => door.TryGetValue("segaBox", out var v) && v is List<object> all && all.Count == 20
            ? all.Skip(at).Take(n).Select(x => Convert.ToSingle(x, CultureInfo.InvariantCulture)).ToArray() : usual;

        static List<int> FlagsOn(Dictionary<string, object> door) => door.TryGetValue("afterFlags", out var v) && v is System.Collections.IEnumerable many && !(v is string)
            ? many.Cast<object>().Select(x => (int)Convert.ToDouble(x, CultureInfo.InvariantCulture)).Where(f => f > 0 && f < 0x100).ToList() : new List<int>();

        /// <summary>The afterFight of a way on that comes out when its block's boss falls (added 2026-12-23).</summary>
        public const string AfterBoss = "boss";

        static Zones.Boss BossOf(int block, Rows r) => block >= 1 && block <= r.Maps.Count ? Zones.Bosses.FirstOrDefault(b => b.Place == r.Maps[block - 1].Id) : null;

        /// <summary>A door that names the boss, or a stand-in fight the boss took the place of.</summary>
        static bool WaitsOnBoss(Dictionary<string, object> d, Rows r)
        {
            string fight = Text(d, "afterFight"), kind = Text(d, "kind");
            int block = I(d, "block");
            return (kind == "end" || kind == "next") && fight.Length > 0 && BossOf(block, r) != null && !r.Groups.Any(g => g.Block == block && g.Raw == fight);
        }

        /// <summary>
        /// The ways on out of a boss's arena (added 2026-12-23): an end or next door whose afterFight is "boss" waits, where it stands, on the gate's
        /// flag_defeat (GoalFlags). The arenas' end doors stand on the gate itself: without this a player who walked to the boss had left the
        /// mission before the fight.
        /// </summary>
        static void BossDoors(IEnumerable<Dictionary<string, object>> doors, Rows r)
        {
            foreach (var d in doors.Where(x => WaitsOnBoss(x, r)))
            {
                var boss = BossOf(I(d, "block"), r);
                string id = "-" + Text(d, "_id");
                var way = r.BlockDoors.FirstOrDefault(b => b.Place == boss.Place && b.Id.EndsWith(id));
                if (way == null || boss.FlagDefeat >= 0x100) { Log.Warn("imported missions: door " + Text(d, "_id") + " can't wait on the boss: it is there from the start"); continue; }
                r.GoalFlags[way.Id] = boss.FlagDefeat;
            }
        }

        /// <summary>
        /// A mission's keys (the Missions row's "keys": id, block, x, y, z, number 0-12 in kind, appears fight / start / box, fight, box, reach, openReach) and
        /// what its boxes let out (an enemy group's fromBox, a key from a box): each such box gets a flag of its block (96-127) it sets as it
        /// breaks, which the key shows on and the group waits on. A key needs a door of its number in its block. A server mission saved before
        /// keys were in the importer (no "keys") keeps the server's keys whose lock and fight are still there.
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
            ModelThings(m, r, slug);

            var editorDoors = r.MapDoors.Where(d => !r.ScriptedDoors.Contains(d) && d.Key != 255).ToList();
            foreach (var d in editorDoors) r.DoorNumbers[d] = d.Key;
            foreach (var f in r.Fences) r.FenceNumbers[f] = f.Key;
            var rows = List(m, "keys");
            bool legacy = !m.ContainsKey("keys");
            foreach (var k in rows)
            {
                int number = I(k, "kind");
                if (number < 0 || number >= Zones.KeyKinds)
                    throw new Exception("key " + Text(k, "id") + ": its number must be 0-12");
                PlaceOf(I(k, "block", 1));
            }

            for (int block = 1; block <= r.Maps.Count; block++)
            {
                string place = PlaceOf(block);
                var doors = editorDoors.Where(d => d.Place == place).ToList();
                var fences = r.Fences.Where(f => f.Place == place).ToList();
                var assigned = new Dictionary<int, int>();
                var reserved = new HashSet<int>(r.ScriptedDoors.Where(d => d.Place == place).Select(d => d.Key));
                foreach (var boss in Zones.Bosses.Where(b => b.Place == place))
                {
                    reserved.Add(boss.FlagDefeat - 0xF3);
                    reserved.Add(boss.FlagEnd - 0xF3);
                }

                if (legacy && oldKeys != null)
                {
                    foreach (var group in oldKeys.Where(k => k.Place == place).GroupBy(k => k.Kind))
                    {
                        int number = LegacyNumber(group.Key);
                        if (!doors.Any(d => r.DoorNumbers[d] == number) && !fences.Any(f => r.FenceNumbers[f] == number)) continue;
                        foreach (var key in group.Where(k => string.IsNullOrEmpty(k.After) || r.Spawns.Any(x => x.Id == k.After && x.Place == place)))
                        {
                            var clone = Clone(key);
                            r.KeyNumbers[clone] = number;
                            r.Keys.Add(clone);
                            assigned[number] = group.Key;
                        }
                    }
                }

                int showFlag = Zones.FirstKeyShowFlag;
                // Place the biggest sets first. A smaller key can use a larger slot when its own are full.
                foreach (var group in rows.Where(k => I(k, "block", 1) == block).GroupBy(k => I(k, "kind"))
                    .OrderByDescending(g => g.Count()).ThenBy(g => g.Key))
                {
                    int number = group.Key, pieces = group.Count();
                    if (pieces > Zones.MaxPiecesPerKey)
                        throw new Exception("block " + block + ": key " + number + " can have at most " + Zones.MaxPiecesPerKey + " pieces");
                    if (!doors.Any(d => r.DoorNumbers[d] == number) && !fences.Any(f => r.FenceNumbers[f] == number))
                    {
                        Log.Warn("imported missions: " + slug + " key " + number + " in block " + block + " left out: no door or fence uses it");
                        continue;
                    }
                    int firstKind = pieces >= 3 ? Zones.FirstFourPieceKind : pieces == 2 ? Zones.FirstTwoPieceKind : 0;
                    bool Free(int k) => !reserved.Contains(k) && !assigned.ContainsValue(k);
                    int kind = Enumerable.Range(firstKind, Zones.KeyKinds - firstKind).Where(Free).DefaultIfEmpty(-1).First();
                    if (kind < 0)
                        throw new Exception("block " + block + ": no game slot for key " + number + " (" + pieces + " pieces)");
                    // Preserve the old kind when it fits without taking a slot with extra pieces.
                    int preferred = firstKind + number;
                    if (preferred < Zones.KeyKinds && PiecesOf(preferred) == PiecesOf(kind) && Free(preferred))
                        kind = preferred;
                    assigned[number] = kind;

                    int piece = 0;
                    foreach (var k in group)
                    {
                        string raw = Text(k, "id"), appears = Text(k, "appears", "fight");
                        var was = oldKeys?.FirstOrDefault(x => x.Id == raw && x.Place == place);
                        var key = was != null ? Clone(was) : new Zones.Key {
                            Id = Zones.Keys.Any(x => x.Id == raw && !oldPlaces.Contains(x.Place)) ? slug + "-" + raw : raw,
                            Reach = 15, OpenReach = 70 };
                        key.Place = place;
                        key.Kind = kind;
                        key.Piece = piece++;
                        key.IconFlag = 0xC9 + kind;
                        key.PieceFlag = PieceFlag(kind, key.Piece);
                        key.DoorFlag = 0xF3 + kind;
                        key.X = Keep(key.X, F(k, "x")); key.Y = Keep(key.Y, F(k, "y")); key.Z = Keep(key.Z, F(k, "z"));
                        key.Reach = Keep(key.Reach, F(k, "reach", key.Reach)); key.OpenReach = Keep(key.OpenReach, F(k, "openReach", key.OpenReach));
                        key.After = "";
                        switch (appears)
                        {
                            case "fight":
                                string fight = Text(k, "fight");
                                var g = r.Groups.FirstOrDefault(x => x.Block == block && x.Raw == fight);
                                if (g.Id == null) throw new Exception("key " + raw + " comes out after fight \"" + fight + "\", which block " + block + " doesn't have");
                                key.After = g.Id;
                                goto case "start";
                            case "start":
                                if (showFlag == FinishPadFlag) showFlag++;
                                if (showFlag > Zones.LastKeyShowFlag) throw new Exception("block " + block + ": too many keys that appear at start or after a fight");
                                key.ShowFlag = showFlag++;
                                break;
                            case "box":
                                key.ShowFlag = FlagFor(block, Text(k, "box"));
                                r.KeyBoxes[key.Id] = Text(k, "box");
                                break;
                            default: throw new Exception("key " + raw + ": appears \"" + appears + "\" (fight, start or box)");
                        }
                        r.KeyNumbers[key] = number;
                        r.Keys.Add(key);
                    }
                }

                foreach (var d in doors)
                {
                    int number = r.DoorNumbers[d];
                    if (assigned.TryGetValue(number, out int kind)) d.Key = kind;
                    else
                    {
                        // A door with no pickup uses a kind that no key or scripted event can open.
                        d.Key = Enumerable.Range(0, Zones.KeyKinds)
                            .Where(k => !reserved.Contains(k) && !assigned.ContainsValue(k))
                            .DefaultIfEmpty(-1).First();
                        if (d.Key < 0) throw new Exception("door " + d.Id + ": key " + number + " is missing and there is no unused kind to keep it locked");
                    }
                }
                foreach (var f in fences)
                {
                    if (r.FenceNumbers[f] < 0) continue;        // a fight fence: no key (added 2026-12-21)
                    if (!assigned.TryGetValue(r.FenceNumbers[f], out int kind))
                        throw new Exception("laser fence " + f.Id + ": block " + block + " has no key " + r.FenceNumbers[f]);
                    f.Key = kind;
                }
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
                string place = placeOf(block), raw = Text(f, "id"), fight = Text(f, "afterFight");
                string after = null;
                if (fight.Length > 0)       // a fight fence: no key, no terminal; open once that group is down (added 2026-12-21)
                {
                    var g = r.Groups.FirstOrDefault(x => x.Block == block && x.Raw == fight);
                    if (g.Id == null) throw new Exception("laser fence " + raw + " opens after fight \"" + fight + "\", which block " + block + " doesn't have");
                    after = g.Id;
                    key = -1;
                }
                else if (key < 0 || key >= Zones.KeyKinds) throw new Exception("laser fence " + raw + ": its key must be 0-12");
                int n = count.TryGetValue(place, out int c) ? c : 0;
                if (n >= FenceFlags) throw new Exception("block " + block + ": at most " + FenceFlags + " laser fences");
                count[place] = n + 1;
                var t = f.TryGetValue("terminal", out var to) ? to as Dictionary<string, object> : null;
                if (t == null && after == null) throw new Exception("laser fence " + raw + " has no terminal");
                t = t ?? new Dictionary<string, object>();
                if (after != null) r.FencesAfter[slug + "-" + raw] = after;
                r.Fences.Add(new Zones.Fence { Id = slug + "-" + raw, Place = place, Model = I(f, "model"), Wall = I(f, "wall"), Key = key, Flag = FirstFenceFlag + n, TerminalModel = after != null ? -1 : I(t, "model"),
                    AX = F(f, "x"), AY = F(f, "y"), AZ = F(f, "z"), BX = F(f, "x2"), BY = F(f, "y2"), BZ = F(f, "z2"),
                    TX = F(t, "x"), TY = F(t, "y"), TZ = F(t, "z"), TRy = F(t, "facing"), Reach = F(f, "reach", 30) });
            }
        }

        /// <summary>
        /// The Level Editor's Map objects (added 2026-11-23: checkpoints, healing pads, PP refills, scenery of the block's own map): kinds with tool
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

        /// <summary>
        /// The Level Editor's imported models (added 2026-12-22, the mission's "models": id, block, x, y, z, facing, size, package, gameName,
        /// convertedSize): a block with converted models plays in a copy of its map that carries them (CustomModelMaps: the game takes a map object's
        /// model only from the map's own file), and each model is a scenery object (TObjUnbreak) on its obj_param row there, at its spot and facing,
        /// sized by size / convertedSize (the package is already made at the size it was converted at). A model without its package, or a block whose
        /// copy can't be made, is left out with a warning; the mission still plays.
        /// </summary>
        static void ModelThings(Dictionary<string, object> m, Rows r, string slug)
        {
            var spots = List(m, "models");
            if (spots.Count == 0) return;
            foreach (var block in spots.GroupBy(o => Math.Max(1, I(o, "block", 1))))
            {
                if (block.Key > r.Maps.Count) { Log.Warn("imported missions: " + slug + ": models in block " + block.Key + ", which it doesn't have: left out"); continue; }
                var map = r.Maps[block.Key - 1];
                var placed = new List<(Dictionary<string, object> Spot, CustomModelMaps.Model Model)>();
                foreach (var o in block)
                {
                    string id = Text(o, "id"), pkg = CustomModelMaps.FindPackage(DataDir, Text(o, "package")), game = Text(o, "gameName");
                    if (pkg == null) { Log.Warn("imported missions: " + slug + ": model " + id + " isn't converted (no package" + (Text(o, "package").Length > 0 ? " " + Text(o, "package") : "") + "): left out"); continue; }
                    if (game.Length == 0) game = System.IO.Path.GetFileNameWithoutExtension(pkg);
                    placed.Add((o, new CustomModelMaps.Model { GameName = game, Package = pkg }));
                }
                if (placed.Count == 0) continue;
                CustomModelMaps.Made copy;
                try { copy = CustomModelMaps.For(DataDir, map.File, placed.Select(x => x.Model).ToList()); }
                catch (Exception e) { Log.Warn("imported missions: " + slug + ": block " + block.Key + "'s models left out (its map " + map.File + " can't carry them: " + e.Message + ")"); continue; }
                map.MapId = copy.MapId;         // the zone file names the copy (File stays the map the mission was made on, as tools that read the server's missions show it)
                foreach (var (o, model) in placed)
                {
                    float size = F(o, "size", 1), made = F(o, "convertedSize", size);
                    r.Things.Add(new Zones.Thing { Id = slug + "-model-" + Text(o, "id"), Place = map.Id, Kind = "scenery", Model = copy.Rows[model.GameName] - SceneryRowBase,
                        X = F(o, "x"), Y = F(o, "y"), Z = F(o, "z"), Ry = F(o, "facing"), Scale = made > 0 && size > 0 ? size / made : 1 });
                }
            }
        }

        /// <summary>The scenery kind's model base (sheets/map_objects.json "scenery": TObjUnbreak, row = 3000 + model).</summary>
        static int SceneryRowBase => Zones.MapObjectKinds.First(k => k.Id == "scenery").ModelBase;

        /// <summary>Laser fences' switches (sheets/laser_fences.json): 48 up, under the keys' show flags.</summary>
        const int FirstFenceFlag = 48, FenceFlags = 16;

        /// <summary>The counter numbers enabled missions give a counter of their own (newCounter): another mission may list itself on one of them by its
        /// number (added 2026-12-19: Phantasy Star Portable 2 Infinity's missions, a dozen to a counter).</summary>
        static readonly HashSet<int> sharedCounters = new HashSet<int>();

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
            else if (!Generated.Counters.Rows.Any(x => x.Number == number && (x.List == "missions" || x.List == "guardians")) && !sharedCounters.Contains(number)) throw new Exception("counter " + number + " is not a mission counter");      // guardians: the GUARDIANS clerk lists it by its category (added 2026-12-21, story missions on floor 5)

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
                    var built = new List<Zones.WaveEnemy>();
                    foreach (var x in List(e, "enemies"))
                    {
                        string id = Text(x, "enemy");
                        var row = Zones.Enemies.FirstOrDefault(z => z.Id == id) ?? throw new Exception("enemy group " + Text(e, "_id") + ": no enemy \"" + id + "\" in enemies.json");
                        built.Add(new Zones.WaveEnemy { Enemy = id, Row = row.Row, Count = Math.Max(1, I(x, "count", 1)), Element = SpawnFields.ElementOf(x), Level = SpawnFields.LevelOf(x) });
                    }
                    if (built.Count == 0) throw new Exception("enemy group " + Text(e, "_id") + " has no enemies");
                    bool inWaves = On(e, "waveSequencing");
                    var inWavesBuilt = inWaves ? WavesOf(e) : null;
                    if (!inWaves && built.Sum(x => x.Count) > 10) throw new Exception("enemy group " + Text(e, "_id") + ": at most 10 enemies a wave");
                    var was = WasOf(e);
                    string raw = Text(e, "_id");
                    var s = was != null ? Clone(was) : new Zones.Spawn { Id = Zones.Spawns.Any(x => x.Id == raw && !oldPlaces.Contains(x.Place)) ? slug + "-" + raw : raw, Size = 10 };
                    s.Place = place; s.Group = group; s.Slot = 16 + 48 * (group - 1);
                    s.X = Keep(s.X, F(e, "x")); s.Y = Keep(s.Y, F(e, "y")); s.Z = Keep(s.Z, F(e, "z")); s.Ry = Keep(s.Ry, F(e, "facing"));
                    s.Trigger = Keep(s.Trigger, F(e, "wake", 200)); s.Roam = Keep(s.Roam, F(e, "walk", 200));
                    bool same = was != null && was.Waves.Length > 0 && was.Waves[0].Enemies.Length == built.Count
                        && was.Waves[0].Enemies.Zip(built, (a, b2) => a.Enemy == b2.Enemy && a.Count == b2.Count && a.Element == b2.Element && a.Level == b2.Level).All(x => x);
                    if (inWaves)
                    {
                        // one wave a row, each keeping the server's own formation and delay for that wave where it had one
                        for (int wi = 0; was != null && wi < inWavesBuilt.Count && wi < was.Waves.Length; wi++)
                        {
                            if (inWavesBuilt[wi].Formation == 0) inWavesBuilt[wi].Formation = was.Waves[wi].Formation;
                            if (inWavesBuilt[wi].Delay == 0) inWavesBuilt[wi].Delay = was.Waves[wi].Delay;
                        }
                        s.Waves = inWavesBuilt.ToArray();
                    }
                    else if (!same)
                    {
                        var first = was != null && was.Waves.Length > 0 ? was.Waves[0] : null;
                        s.Waves = new[] { new Zones.Wave { Formation = first?.Formation ?? 0, Delay = first?.Delay ?? 0, Enemies = built.ToArray() } }
                            .Concat(was != null ? was.Waves.Skip(1) : Enumerable.Empty<Zones.Wave>()).ToArray();
                    }
                    s.Size = Math.Max(s.Size, inWaves ? WaveSize(s.Waves) : SpawnSize(s.Waves));
                    r.Spawns.Add(s);
                    r.Groups.Add((g.Key, raw, s.Id, Text(e, "fromBox")));
                    if (On(e, "sequencing")) r.Sequenced.Add(s.Id);
                    if (inWaves) r.WaveSequenced.Add(s.Id);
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
                        door.Place = place; door.Model = I(d, "model", door.Model);
                        if (was != null && (was.ClearFlag != 0 || Zones.Bosses.Any(b => b.Place == place
                            && (b.FlagDefeat == 0xF3 + was.Key || b.FlagEnd == 0xF3 + was.Key))))
                            r.ScriptedDoors.Add(door);
                        else
                            door.Key = DoorKey(d, was != null ? LegacyNumber(was.Key) : 255);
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
                        Model = I(b, "model"), Hits = Math.Max(1, I(b, "hits", 1)), Table = I(b, "dropTable"), Type = I(b, "dropType"), ShowFlag = Flag(b, "waitsFlag") ?? I(b, "showFlag", 32), Slot = I(b, "id") });
                    BoxFlagsOf(b, place, r.BoxFlags, r.BoxWaits, r.BoxOpens);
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
            BoxWaits.UnionWith(r.BoxWaits);
            foreach (var kv in r.BoxOpens) BoxOpens[kv.Key] = kv.Value;
            foreach (var kv in r.SpawnFlags) SpawnFlags[kv.Key] = kv.Value;
            Sequenced.UnionWith(r.Sequenced);
            WaveSequenced.UnionWith(r.WaveSequenced);
            foreach (var kv in r.KeyBoxes) KeyBoxes[kv.Key] = kv.Value;
            foreach (var kv in r.KeyNumbers) keyNumbers[kv.Key] = kv.Value;
            foreach (var kv in r.DoorNumbers) doorNumbers[kv.Key] = kv.Value;
            foreach (var kv in r.FenceNumbers) fenceNumbers[kv.Key] = kv.Value;
            foreach (var kv in r.GoalsAfter) GoalsAfter[kv.Key] = kv.Value;
            foreach (var kv in r.GoalFlags) GoalFlags[kv.Key] = kv.Value;
            foreach (var kv in r.GoesOn) GoesOn[kv.Key] = kv.Value;
            foreach (var kv in r.FightFlags) FightFlags[kv.Key] = kv.Value;
            foreach (var kv in r.EndFlags) EndFlags[kv.Key] = kv.Value;
            foreach (var kv in r.PadFlags) PadFlags[kv.Key] = kv.Value;
            foreach (var kv in r.PadWorks) PadWorks[kv.Key] = kv.Value;
            foreach (var kv in r.GoalsWait) GoalsWait[kv.Key] = kv.Value;
            GoalsAny.UnionWith(r.GoalsAny);
            foreach (var kv in r.BoxesAfter) BoxesAfter[kv.Key] = kv.Value;
            foreach (var kv in r.DoorsAfter) DoorsAfter[kv.Key] = kv.Value;
            foreach (var kv in r.FencesAfter) FencesAfter[kv.Key] = kv.Value;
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
