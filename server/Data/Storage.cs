using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Data
{
    /// <summary>Where a character last stood in one place.</summary>
    public sealed class Spot
    {
        public float X, Y, Z, Dir;
    }

    /// <summary>One thing a character carries.</summary>
    public sealed class BagItem
    {
        public long Id, Code;          // Id: what the game calls this one item
        public int Count, Type, Equipped, PpUsed;      // PpUsed: how far a weapon is below its full PP
        public int Grind;      // a weapon's grind, +0 to +10 (+15 after a critical success; the high half of its tail +6, BagFile.Tail; grind counters, Lobby.Grind)
        public int OffPalette;     // 1: came out of the mag or a shop, so BagFile.FillPalette leaves it off the palette until the player puts it on (creator 2026-11-27, sheets/bag_palette.json)
        public int Element, ElementPercent;      // a synthesized weapon's or line's own element (1-6, sheets/elements.json numbers) and %, 0 = its table's (synthesis.json element_rows)
        public int GrindLimit, CritAtp, CritElement;   // a critical success's mark (grind_rates.json critical_*): the weapon's own limit (0 = its row's), the extra attack and element % its criticals added
        public int Disc;      // a Mission Disc's PSP number + 1, 0 not drawn yet (InfinityDiscs.NumberIn, added 2026-12-25)
        public string Name = "";
        public List<int> Technics = new List<int>();    // 0105 action 3: a rod's or wand's technic on each button, by its art code (added 2026-12-22; saves before kept its place in the art list, BagFile.ArtAt, turned into codes as they load: BagFile.LinksByCode), 0 = none; any other weapon: [its linked art's code]
    }

    /// <summary>A photon art a character has learned (photon_arts row by Code, the level byte left 0): Level from 1, Exp the total ever gained.</summary>
    public sealed class KnownArt
    {
        public long Code;
        public string Name = "";
        public int Level = 1;
        public long Exp;
    }

    public sealed class Character
    {
        public int Slot;
        public string Name = "";
        public string Block = "";        // the game's own 0x114-byte character block, base64, exactly as the client sent it
        public string Options = "";      // the game's own option bytes (0D07), base64
        public string Map = "colony-1";  // the place the character is in, a row of sheets/zones.json
        public string LastFieldMap = ""; // last non-room lobby, retained when a character starts in My Room
        public long RoomId;              // the number of this character's own room
        public string MagName = "";      // the name given to the mag in the room
        public string MagText = "";      // the game's own 0xF8 bytes about the mag (1319), base64
        public List<int> StoryCards = new List<int>();      // story partner cards (by npc) not in the database's list: all of them without MongoDB, else ones still to be written there (added 2026-12-24)
        public bool MagCardHeld;         // the player holds their mag's partner card (its card in their list in PSU / mags / 'partner cards'); not saved here, read with the list
        public int MagSong = -1;         // the Jukebox song the room plays (130D kind 0x18), -1 none picked
        public int MagForm;              // the mag's form, 0 to 0x28 (1327 +0x930, S2C 1312)
        public List<int> MagStats = new List<int>();     // the mag's stats in points, five (100 = a level; the first four make its level); with MongoDB the player's mag file (PSU-Mags / <name> / mag) wins
        public long MagMeseta;           // Meseta kept in the mag (130D kinds 10/11); with MongoDB the player's mag file's meseta wins (Storage.MagMesetaOf)
        public string[] MagBoards = new string[Generated.MagActs.BoardSlots];     // the mag's synthesis boards (base64 of each slot's 0x20 bytes, null empty); with MongoDB the mag file's boards list wins (Storage.MagBoardsOf)
        public string[] MagBoardJobs = new string[Generated.MagActs.BoardSlots];     // each slot's synthesis under way: "product count finishUtcTicks" (hex code), null none (synthesis.json timer)
        public string[] MagBoardPaid = new string[Generated.MagActs.BoardSlots];     // what each of those took: "finishUtcTicks code:count,..." (added 2026-12-26), so that a cancelled one gives back just that whatever its recipe is by then
        public int[] MagBoardsUsed = new int[Generated.MagActs.BoardSlots];     // how many times each slot's board has been used (synthesis.json board_byte: its uses; the game's slot +0x27)
        public List<BagItem> MagStored = new List<BagItem>();     // what the mag keeps (Your Room's storage, 130F); with MongoDB the player's mag file's storage list wins (Storage.MagItems)
        public string MagKey = "";       // whose mag document is whose: "<xuid>:<slot>:<letters>", made with the character; empty: made before 2026-12-25, "<xuid>:<slot>" (Storage.MagHome)
        [System.Web.Script.Serialization.ScriptIgnore] public string Xuid = "", MagFolder = "";      // the account it belongs to; its collection in the mags' database, once found
        [System.Web.Script.Serialization.ScriptIgnore] public bool View;      // a copy somebody else reads (Storage.MagView): nothing is written from it
        public bool MagDue;              // MongoDB missed a change of this mag: what this save has is newer than the mag document, and goes there before it is read again (Storage.MagCaughtUp; added 2026-12-25)
        public string[] RoomGoods = new string[RoomGoodSlots];     // Your Room's 32 goods slots (C2S 130B, Lobby.RoomGood): "<code hex> <name>" of the good placed there, null or "" empty (added 2026-12-22)
        public const int RoomGoodSlots = 32;
        public bool RoomAoti;            // Your Room is the AOTI room, for good (the room upgrade ticket 0B021B00 was used; added 2026-12-25)
        public bool ShopInDb;            // their shop is in MongoDB: a run without it leaves the shop shut instead of starting a second one (added 2026-12-25)
        [System.Web.Script.Serialization.ScriptIgnore] public ShopTry ShopTry;      // a change of shop and storage MongoDB never answered: until it can be asked, nothing goes in or out of the mag (Storage.MagSettled)
        public bool RoomShop;            // their shop is open: the room has the shop in front (Sega's Open Shop ticket 0B021900; Close Shop 0B021A00 ends it; added 2026-12-25)
        public int RoomLoads;            // AOTI rooms this player's game started to load since the last one it finished (1328): too many, and they get the beta's own maps (added 2026-12-25)
        public RoomShop Shop;            // what the room has for sale (Storage.ShopOf, RoomShops.cs): here without MongoDB; with it in the player's mag document, "shop" (added 2026-12-25)
        public List<long> ShopGot = new List<long>();      // numbers of purchases in this save whose note the seller's shop still has (Storage.Buy; added 2026-12-25)
        public List<RoomVisit> RoomVisitors = new List<RoomVisit>();     // who came to this character's room, newest first (the Vision phone's visitor log, RoomVisits.cs; added 2026-12-25)
        public int RoomVisitorCount;     // how many visits there were in all ('Visitors so far')
        public List<RoomVisit> RoomsVisited = new List<RoomVisit>();     // whose rooms this character went to, newest first ('Recently visited rooms')
        public int RoomLock = -1;        // the room lock's number, 0 to 9999; -1 not locked
        public float X, Y, Z, Dir;
        public Dictionary<string, Spot> Spots = new Dictionary<string, Spot>();  // last spot in each place
        public List<BagItem> Items = new List<BagItem>();                        // their bag, filled from the starter gear the first time
        public List<KnownArt> Arts = new List<KnownArt>();                       // photon arts learned, starter ones the first time, the rest from disks
        public string Palette = "";      // the game's own palette (0109): right, left, item lists, base64
        public long Meseta;
        public int Level = 1;            // worked out from Exp as it grows
        public long Exp;                 // total XP
        public long NextItem = 0x1000;   // the next Id for an item this character gets from the server (BagFile.NewId)
        [System.Web.Script.Serialization.ScriptIgnore] public List<string> LevelNews = new List<string>();     // art levels a bag just took (BagFile.CatchUpLevels), for the chat
        public List<int> ClassPoints = new List<int>();   // mission points of each class, by class number; the class level comes from class_levels
        public DateTime Created = DateTime.UtcNow;
        public List<string> Restored = new List<string>();   // restores rows already given to this character
        public int TypeBefore = -1;      // the type they had before Clad 6's own (NewClass, sheets/new_class.json), -1 while they aren't one (added 2026-12-26)
        public List<long> HeldBefore;    // and the weapons they had in hand then, by item id
        public bool ClassPending;        // made since 0.6.82 and not yet at the Type Counter (class_picks); older characters' class came from their race
    }

    public sealed class Account
    {
        public string Xuid = "";
        public string Gamertag = "";
        public List<Character> Characters = new List<Character>();
        public DateTime LastLogin = DateTime.UtcNow;
        /// <summary>A session's copy whose session has ended and was saved: the account was read again for the next one, so this one is never saved any more (added 2026-12-25).</summary>
        [System.Web.Script.Serialization.ScriptIgnore] public volatile bool Closed;
        public long SaveNumber;          // grows with every save (save_rules.json): at login the newest of MongoDB, the json file and the player's PC copy wins

        public long VolCoins;            // the casino's coins, in bronze, shared by the account's characters (casino.json, added 2026-12-23)
        public string CoinsDay = "";      // the day the last free coins were handed out, yyyy-MM-dd on the server's PC

        public List<int> DiscCodes = new List<int>();      // the Mission Discs handed in at Clad 6's Code counter, by their PSP numbers, for all the account's characters (added 2026-12-25)

        public Character InSlot(int slot) { return Characters.Find(c => c.Slot == slot); }
    }

    /// <summary>
    /// Player data. One JSON file per Xbox ID under data\accounts always works; when the host runs MongoDB (mongo_uri in server.ini,
    /// localhost by default) the same accounts live in its PSU.PSU collection and show up in Compass.
    /// </summary>
    public sealed partial class Storage
    {
        readonly string dir;
        readonly string dataDir;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        readonly object gate = new object();
        MongoLite mongo;
        MongoLite shops;            // the shops' own database, "<mongo_db>-Shops": one collection per counter, "<city> - <counter>"
        MongoLite drops;            // the drop rates' own database, "<mongo_db>-Drops": one collection per mission and rank, "<mission> - <rank>"
        MongoLite unused;           // the unused items' database, "<mongo_db>-Unused": one collection per kind of item, "<kind> - <sub-kind>"
        MongoLite classes;          // the classes' starting items, "<mongo_db>-Classes": one collection per class, "Hunter"
        MongoLite missions;         // the Mission Importer's missions, "<mongo_db>-Missions" (ImportedMissions)
        MongoLite mags;             // the connection for the mags: one database "<mongo_db>-Mags" (PSU-Mags), a collection per player (creator 2026-11-27, 0.6.212)
        string mainDatabase = "";   // <mongo_db> (PSU): the characters' collection and mags / 'partner cards'
        string magsDatabase = "";   // "<mongo_db>-Mags": each player's collection (the mag's document and its stored items) and _Feeds
        MongoLite boxes;            // the missions' boxes, "<mongo_db>-Boxes": one collection per mission, "Unsafe Passage" (boxes.json mongo_list)

        public bool UsingMongo { get { return mongo != null; } }

        public Storage(Settings s)
        {
            dataDir = s.DataDir;
            dir = Path.Combine(s.DataDir, "accounts");
            Directory.CreateDirectory(dir);
            LoadKey(s.DataDir);
            ImportedMissions.DataDir = ContentShare.DataFolder(s.GameDir ?? "");      // before the MongoDB return, so maps and music not in the game are left out without MongoDB too (added 2026-12-22)
            try
            {
                if (string.IsNullOrEmpty(s.MongoUri)) { MissionLayouts.LoadTest(); return; }      // practice servers' saved missions (added 2026-12-23)
                MongoLite.Said = t => Log.Info(t);
                var uri = new Uri(s.MongoUri);
                mongo = new MongoLite(uri.Host, uri.Port > 0 ? uri.Port : 27017, s.MongoDb, s.MongoCollection, 1500);
                mainDatabase = s.MongoDb;
                shops = new MongoLite(uri.Host, uri.Port > 0 ? uri.Port : 27017, s.MongoDb + ShopsDatabase, s.MongoCollection, 1500);
                drops = new MongoLite(uri.Host, uri.Port > 0 ? uri.Port : 27017, s.MongoDb + DropsDatabase, s.MongoCollection, 1500);
                unused = new MongoLite(uri.Host, uri.Port > 0 ? uri.Port : 27017, s.MongoDb + UnusedDatabase, s.MongoCollection, 1500);
                classes = new MongoLite(uri.Host, uri.Port > 0 ? uri.Port : 27017, s.MongoDb + ClassesDatabase, s.MongoCollection, 1500);
                boxes = new MongoLite(uri.Host, uri.Port > 0 ? uri.Port : 27017, s.MongoDb + BoxesDatabase, s.MongoCollection, 1500);
                mags = new MongoLite(uri.Host, uri.Port > 0 ? uri.Port : 27017, s.MongoDb, s.MongoCollection, 1500);
                magsDatabase = s.MongoDb + Generated.MagActs.Database;
                MoveOldMags(s.MongoDb);
                try { BackUpMagsBeforeOwners(); }
                catch (Exception e) { Log.Warn("mags: no copy could be kept before the documents get their owners: " + e.Message); }
                Log.Info("player data: MongoDB " + uri.Host + " database " + s.MongoDb + " collection " + s.MongoCollection);
                missions = new MongoLite(uri.Host, uri.Port > 0 ? uri.Port : 27017, s.MongoDb + ImportedMissions.Database, s.MongoCollection, 1500);
                LobbyEdits.TakeSheet();
                try { using (var lobbies = new MongoLite(uri.Host, uri.Port > 0 ? uri.Port : 27017, s.MongoDb + LobbyEdits.Database, s.MongoCollection, 1500)) { LobbyEdits.Load(lobbies); TalkEdits.Load(lobbies); } }     // the Lobby editor's NPCs and counters, before the missions that may list at them
                catch (Exception e) { Log.Warn("lobbies: the Level Editor's lobby changes were not read (" + e.Message + ")"); }
                ImportedMissions.DataDir = ContentShare.DataFolder(s.GameDir ?? "");      // so a mission whose maps are not in the game is left out (added 2026-12-21)
                ImportedMissions.Load(missions, boxes);     // the Mission Importer's missions join the tables before anything reads them
                SeedMissions();
                SeedDrops();
                SeedBoxes();
                ZoneFiles.BoxesAt = BoxesAt;           // each block's boxes as it loads: the database's places for the missions boxes.json moves there
                string dump = Environment.GetEnvironmentVariable("PSU_DUMP_MISSION_TABLES");      // dev check only: every mission's rows as the server plays them
                if (!string.IsNullOrEmpty(dump)) DumpMissionTables(dump);
                SeedShopItems();
                SeedShopCounters();
                ZoneFiles.ShopsAt = ShopCountersAt;     // each visit's clerks: the database's models and places
                EndLeftoverParties();
                foreach (var counter in Shops.Rows) ShopItems(counter);         // so the bag check knows the database's items before anyone opens a shop
                SeedUnused();
                SeedClassItems();
                foreach (var pick in Zones.ClassPicks.Where(p => p.FirstPick)) ClassStart(pick);        // so the bag check knows the database's starting items
            }
            catch (Exception e)
            {
                mongo = shops = drops = unused = classes = boxes = missions = mags = null;

                ZoneFiles.BoxesAt = place => Zones.Boxes.Where(b => b.Place == place).ToList();
                Log.Info("player data: json files (" + e.Message + ")");
            }
            finally
            {
                string devDir = Path.Combine(Directory.Exists(s.GameDir ?? "") ? s.GameDir : s.DataDir, DevFolder);
                try { ReadImported(devDir); }      // the Item Manager's imported weapons (dev/Imported Items.json)
                catch (Exception e) { Log.Warn("imported items: dev/" + ImportedFile + " was not read (" + e.Message + ")"); }
                try { ReadItemEdits(devDir); }      // the Item Manager's changes (dev/Item Edits.json), before the item list is written
                catch (Exception e) { Log.Warn("item edits: dev/" + ItemEditsFile + " was not read (" + e.Message + ")"); }
                try { WriteAllItems(devDir); }      // the game folder, where the host looks (creator 2026-11-10)
                catch (Exception e) { Log.Warn("all items: the dev folder's item list was not written (" + e.Message + ")"); }       // a reference only, never worth stopping the server over
                try { WriteMusic(devDir); }
                catch (Exception e) { Log.Warn("music: the dev folder's music list was not written (" + e.Message + ")"); }
                try { LobbyDecorations.WriteList(devDir); }      // dev/Decorations.json, added 2026-12-22
                catch (Exception e) { Log.Warn("decorations: the dev folder's decoration list was not written (" + e.Message + ")"); }
                try { BagFile.WriteClassRules(devDir); }      // dev/Class Rules.json, added 2026-12-22
                catch (Exception e) { Log.Warn("class rules: the dev folder's class rules list was not written (" + e.Message + ")"); }
                try { LevelRules.Write(devDir); }      // dev/Level Rules.json, added 2026-12-22
                catch (Exception e) { Log.Warn("level rules: the dev folder's level rules list was not written (" + e.Message + ")"); }
                try { WriteNpcs(devDir); }
                catch (Exception e) { Log.Warn("npcs: the dev folder's NPC list was not written (" + e.Message + ")"); }
                try { WriteMissionsGuide(devDir); }
                catch (Exception e) { Log.Warn("missions: the dev folder's mission list was not written (" + e.Message + ")"); }
                try { WriteMaps(devDir); }
                catch (Exception e) { Log.Warn("maps: the dev folder's map list was not written (" + e.Message + ")"); }
            }
        }

        static string MissionsOf(string city) { return city + ".Missions"; }
        static string InstancesOf(string city) { return MissionsOf(city) + ".Instances"; }
        static string DropsOf(string city) { return MissionsOf(city) + ".Drops"; }      // where 0.6.48/0.6.49 kept every mission's rates together
        const string DropsDatabase = "-Drops";

        /// <summary>One mission rank's list in the drops' database: "Unsafe Passage - S2", "- S1" (the counter's S), "- A", "- B", "- C" (the names used in the database).</summary>
        static string DropListOf(Counters.Mission m) { return m.Group + " - " + (m.Rank == "S" ? "S1" : m.Rank); }

        /// <summary>
        /// Every mission's drop rates, one row per item an enemy (or a box type) can drop in it, in its own list of the drops' database. Rows are added when
        /// missing and never overwritten, so a host's edits stay; a row taken out comes back from the sheet at the next start. Rows from the old
        /// all-in-one "<city>.Missions.Drops" move over with their edits, and it is removed once every mission has its list.
        /// </summary>
        void SeedDrops()
        {
            foreach (var city in Counters.Missions.GroupBy(m => m.City))
            {
                var old = mongo.All(DropsOf(city.Key));
                foreach (var m in city)
                {
                    if (ImportedMissions.OwnDrops.Contains(m.Group)) continue;     // the Mission Importer wrote this mission's drops: they stay exactly as written
                    string list = DropListOf(m);

                    var have = new HashSet<string>(drops.All(list).Select(d => Text(d, "_id")));
                    var add = new List<object>();
                    int moved = 0;
                    foreach (var doc in old.Where(d => Text(d, "mission") == m.Id).Select(DropFieldsFirst))
                        if (have.Add(Text(doc, "_id"))) { add.Add(doc); moved++; }
                    foreach (var doc in DropDocuments(m))
                        if (have.Add((string)doc["_id"])) add.Add(doc);
                    if (add.Count == 0) continue;
                    drops.Insert(list, add);
                    Log.Info("drops: wrote " + add.Count + " rows to " + list + (moved > 0 ? " (" + moved + " from " + DropsOf(city.Key) + ")" : ""));
                }
                if (old.Count > 0 && city.All(m => drops.All(DropListOf(m)).Count > 0))
                {
                    mongo.DropCollection(DropsOf(city.Key));
                    Log.Info("drops: " + DropsOf(city.Key) + " removed, each mission rank has its own list in the drops' database");
                }
            }
        }

        const string BoxesDatabase = "-Boxes";

        /// <summary>
        /// The boxes of the missions boxes.json gives a mongo_list (added 2026-11-12: Unsafe Passage), one row per box in that mission's list of
        /// the boxes' database, named for the block it stands in. Rows are added when missing and never overwritten, so a host's moves stay.
        /// </summary>
        void SeedBoxes()
        {
            foreach (var list in Zones.Boxes.Where(b => b.MongoList != "none").GroupBy(b => b.MongoList))
            {
                if (boxes.All(list.Key).Count > 0) continue;       // the list is the creator's once it exists: boxes deleted there stay deleted (creator 2026-11-12, the rubble)
                var add = list.Select(b => (object)new Dictionary<string, object> {
                    { "_id", b.Id }, { "block", BlockOf(b.Place) }, { "place", b.Place }, { "x", (double)b.X }, { "y", (double)b.Y }, { "z", (double)b.Z }, { "facing", (double)b.Ry },
                    { "model", b.Model }, { "modelName", BoxModelName(b.Model) }, { "hits", b.Hits }, { "dropTable", b.Table }, { "dropType", b.Type },
                    { "showFlag", b.ShowFlag }, { "id", b.Slot } }).ToList();
                if (add.Count == 0) continue;
                boxes.Insert(list.Key, add);
                Log.Info("boxes: wrote " + add.Count + " rows to " + list.Key);
            }
        }

        /// <summary>Dev check (PSU_DUMP_MISSION_TABLES=file): every row of every mission the server plays, all fields, so two starts can be compared.</summary>
        void DumpMissionTables(string path)
        {
            var places = new HashSet<string>(Zones.Maps.Where(m => m.Kind == ZoneFiles.MissionKind).Select(m => m.Id));
            object Row(object o) => o.GetType().GetFields().ToDictionary(f => f.Name, f => f.GetValue(o) is System.Collections.IEnumerable e && !(f.GetValue(o) is string)
                ? (object)e.Cast<object>().Select(x => x != null && x.GetType().IsClass && !(x is string) ? Row(x) : x).ToList() : f.GetValue(o));
            var doc = new Dictionary<string, object> {
                { "maps", Zones.Maps.Where(m => places.Contains(m.Id)).Select(Row).ToList() },
                { "missions", Counters.Missions.Select(Row).ToList() },
                { "spawns", Zones.Spawns.Where(s => places.Contains(s.Place)).Select(Row).ToList() },
                { "boxes", places.SelectMany(p => ZoneFiles.BoxesAt(p)).Select(Row).ToList() },
                { "blockDoors", Zones.BlockDoors.Where(d => places.Contains(d.Place)).Select(Row).ToList() },
                { "mapDoors", Zones.MapDoors.Where(d => places.Contains(d.Place)).Select(Row).ToList() },
                { "teleporters", Zones.Teleporters.Where(d => places.Contains(d.Place)).Select(Row).ToList() },
                { "rewards", Loot.RewardRows().Select(Row).ToList() },
                { "keys", Zones.Keys.Where(k => places.Contains(k.Place)).Select(Row).ToList() },
                { "releases", ImportedMissions.BoxFlags.Select(kv => (object)new Dictionary<string, object> { { "Id", kv.Key }, { "Flag", kv.Value } })
                    .Concat(ImportedMissions.SpawnFlags.Select(kv => (object)new Dictionary<string, object> { { "Id", "spawn " + kv.Key }, { "Flag", kv.Value } }))
                    .Concat(ImportedMissions.KeyBoxes.Select(kv => (object)new Dictionary<string, object> { { "Id", "key " + kv.Key }, { "Box", kv.Value } })).ToList() },
                { "counterRows", Generated.Counters.Rows.Select(c => c.City).Distinct().SelectMany(Missions).Select(Row).ToList() } };
            File.WriteAllText(path, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(doc));
        }

        static int BlockOf(string place) { int n; return int.TryParse(place.Substring(place.LastIndexOf('-') + 1), out n) ? n : 0; }
        static string BoxModelName(int model) { return model == 0 ? "rubble" : model == 4 ? "hay (medium)" : model == 5 ? "hay (small)" : model == 10 ? "container" : model == 20 ? "capsule" : model == 40 ? "capsule (rare)" : "model " + model; }

        readonly Dictionary<string, KeyValuePair<DateTime, List<Zones.Box>>> boxCache = new Dictionary<string, KeyValuePair<DateTime, List<Zones.Box>>>();
        const int BoxCacheSeconds = 3;
        const int FirstBoxId = 0x300, LastBoxId = 0x3FF;     // a box's id is its slot in the block's hit list, above the enemies' (boxes.json slot)      // a block and the players walking in a moment later see the same boxes

        /// <summary>A place's boxes: from its mission's list in the database when boxes.json moves them there, else the sheet's.</summary>
        List<Zones.Box> BoxesAt(string place)
        {
            var sheet = Zones.Boxes.Where(b => b.Place == place).ToList();
            string list = sheet.Select(b => b.MongoList).FirstOrDefault(l => l != "none");
            if (list == null || boxes == null) return sheet;
            lock (boxCache)
            {
                KeyValuePair<DateTime, List<Zones.Box>> hit;
                if (boxCache.TryGetValue(place, out hit) && (DateTime.UtcNow - hit.Key).TotalSeconds < BoxCacheSeconds) return hit.Value;
                try
                {
                    var rows = boxes.All(list).Where(d => Text(d, "place") == place).Select(d => new Zones.Box {
                        Id = Text(d, "_id"), Place = place, MongoList = list, X = (float)Num(d, "x"), Y = (float)Num(d, "y"), Z = (float)Num(d, "z"), Ry = (float)Num(d, "facing"),
                        Model = (int)Num(d, "model"), Hits = Math.Max(1, (int)Num(d, "hits")), Table = (int)Num(d, "dropTable"), Type = (int)Num(d, "dropType"),
                        // the flag it waits for (waitsFlag), as ImportedMissions reads it: without it the box kept the shared 32, which was then held back for every box of
                        // the block (Lobby's BoxWaits): The Mask 2's trap area had no boxes, so no keys (added 2026-12-24)
                        ShowFlag = d.ContainsKey("waitsFlag") && Num(d, "waitsFlag") > 0 ? (int)Num(d, "waitsFlag") : ImportedMissions.BoxFlag(place, d.ContainsKey("showFlag") ? (int)Num(d, "showFlag") : 0xFFFF), Slot = (int)Num(d, "id") }).ToList();
                    var seen = new HashSet<int>();
                    foreach (var bad in rows.Where(b => b.Slot < FirstBoxId || b.Slot > LastBoxId || !seen.Add(b.Slot)).ToList())
                    {
                        Log.Warn("boxes: " + list + " row " + bad.Id + " left out: its id " + bad.Slot + " must be unused and from " + FirstBoxId + " to " + LastBoxId);
                        rows.Remove(bad);
                    }
                    boxCache[place] = new KeyValuePair<DateTime, List<Zones.Box>>(DateTime.UtcNow, rows);
                    return rows;
                }
                catch (Exception e)
                {
                    Log.Warn("boxes: " + list + " could not be read, " + place + " uses the sheet's (" + e.Message + ")");
                    return sheet;
                }
            }
        }

        const string UnusedDatabase = "-Unused";

        /// <summary>
        /// Every item of sheets/item_catalog.json that no shop counter, mission drop list, mission reward or starting bag has, in the unused items'
        /// database, one collection per folder ("Weapons - Swords", "Synthesis Boards - Line Shields" ...). Its rows have a shop row's fields
        /// (name, price, order, item), so one can be copied into a counter's list as it is. Worked out at every start from the database's own
        /// shops and drops: a missing row is added, a row the host changed is kept, and an item that is now used leaves the list.
        /// </summary>
        void SeedUnused()
        {
            var used = new HashSet<uint>(Zones.Starter.Select(i => i.Code));
            foreach (var counter in Shops.Rows) used.UnionWith(ShopItems(counter).Select(i => i.Code));
            foreach (var m in Counters.Missions)
                used.UnionWith(drops.All(DropListOf(m)).Select(d => Text(d, "item")).Where(t => t.Length == 8).Select(t => Convert.ToUInt32(t, 16)));
            used.UnionWith(Loot.RewardRows().Select(r => r.Code));
            int added = 0, removed = 0;
            var importedRows = importedItems.Select(x => new Shops.CatalogItem { Code = x.Code, Name = x.Name, Folder = x.Category + " - " + x.Type, Price = x.Price, Sell = x.Sell });
            foreach (var folder in Shops.Catalog.Concat(importedRows).GroupBy(i => i.Folder))
            {
                var have = unused.All(folder.Key);
                var haveIds = new HashSet<string>(have.Select(d => Text(d, "_id")));
                foreach (var d in have.Where(d => uint.TryParse(Text(d, "item"), System.Globalization.NumberStyles.HexNumber, null, out var c) && used.Contains(c)))
                {
                    unused.Delete(folder.Key, Text(d, "_id"));
                    removed++;
                }
                var add = folder.Select((item, order) => new { item, order }).Where(x => !used.Contains(x.item.Code) && !haveIds.Contains(UnusedId(x.item.Code)))
                    .Select(x => (object)new Dictionary<string, object> {
                        { "_id", UnusedId(x.item.Code) }, { "name", x.item.Name }, { "price", x.item.Price }, { "order", x.order }, { "item", x.item.Code.ToString("x8") },
                        { "sell", x.item.Sell }, { "howToUse", "Copy this row into a counter's list in the shops' database to sell it there (change order to place it). price: what the counter asks; sell: what a shop pays for one." } })
                    .ToList();
                if (add.Count == 0) continue;
                unused.Insert(folder.Key, add);
                added += add.Count;
            }
            if (added > 0 || removed > 0) Log.Info("unused items: " + added + " added, " + removed + " now in use and removed, in the unused items' database");
        }

        static string UnusedId(uint code) { return "unused-" + code.ToString("x8"); }

        const string ImportedFile = "Imported Items.json";
        /// <summary>The imported weapons, for the dev lists: code, name, type folder, price, sell.</summary>
        static readonly List<(uint Code, string Name, string Type, int Price, int Sell, string Category)> importedItems = new List<(uint, string, string, int, int, string)>();

        /// <summary>
        /// dev/Imported Items.json (the Item Manager's Import, added 2026-12-06): [{item, name, type, price, sell, detail, tail, equip, grindPp, grindAtp,
        /// from}] - weapons it wrote into the game's own files (ga_ItemParam.nbl row, ga_Text_AE.nbl name, xf_ItemWeaponAll.afs model) at a free number.
        /// The server learns them here: they may be held, their details and sell price are the row's.
        /// </summary>
        void ReadImported(string devDir)
        {
            importedItems.Clear();
            string f = Path.Combine(devDir, ImportedFile);
            if (!File.Exists(f)) return;
            var rows = (object[])new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(f));
            foreach (var r in rows.OfType<Dictionary<string, object>>())
            {
                string S(string k) => r.TryGetValue(k, out var v) && v != null ? Convert.ToString(v) : "";
                int N(string k) => r.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v) : 0;
                if (!uint.TryParse(S("item"), System.Globalization.NumberStyles.HexNumber, null, out uint code) || S("detail").Length != 0x30) continue;
                BagFile.AddImported(code, S("name"), S("detail"), S("tail"), S("equip"), S("grindPp"), S("grindAtp"), N("price"), N("sell"));
                if (r.ContainsKey("magWait")) BagFile.AddRMag(code);      // an R-Mag (added 2026-12-10): never a palette row of its own
                importedItems.Add((code, S("name"), S("type"), N("price"), N("sell"), S("category").Length > 0 ? S("category") : S("type").StartsWith("Mags") ? "Mags" : "Weapons"));      // mags imported before 0.6.293 have no category
            }
            Log.Info("imported items: " + importedItems.Count + " from the Item Manager (dev/" + ImportedFile + ")");
        }

        const string ItemEditsFile = "Item Edits.json";
        /// <summary>The Item Manager's edits by item code: a new name (the server's own lists and logs; the game shows its own text), shop price, sell price.</summary>
        static readonly Dictionary<uint, (string Name, int? Price, int? Sell)> itemEdits = new Dictionary<uint, (string, int?, int?)>();

        /// <summary>
        /// dev/Item Edits.json (added 2026-12-05: 'Editing items from the tool'): [{item, name?, price?, sell?}], written by the Item Manager. Applied at
        /// start to the item catalog (dev/All Items.json shows them), the sell prices the server tells the game (BagFile detail, selling) and every shop's
        /// price for that item (ShopItems), over the database's own.
        /// </summary>
        void ReadItemEdits(string devDir)
        {
            itemEdits.Clear();
            string f = Path.Combine(devDir, ItemEditsFile);
            if (!File.Exists(f)) return;
            var rows = (object[])new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(File.ReadAllText(f));
            foreach (var r in rows.OfType<Dictionary<string, object>>())
            {
                if (!r.TryGetValue("item", out var it) || !uint.TryParse(Convert.ToString(it), System.Globalization.NumberStyles.HexNumber, null, out uint code)) continue;
                string name = r.TryGetValue("name", out var n) && n != null && Convert.ToString(n).Trim().Length > 0 ? Convert.ToString(n).Trim() : null;
                int? price = r.TryGetValue("price", out var pr) && pr != null ? Math.Max(0, Convert.ToInt32(pr)) : (int?)null;
                int? sell = r.TryGetValue("sell", out var se) && se != null ? Math.Max(0, Convert.ToInt32(se)) : (int?)null;
                itemEdits[code] = (name, price, sell);
                string Hex(string k) => r.TryGetValue(k, out var v) && v != null ? Convert.ToString(v) : null;
                if ((Hex("detail") ?? "").Length == 0x30)      // stats changed in the game's table by the Item Manager: the server's numbers for them too
                    BagFile.SetDetail(code, Hex("detail"), Hex("tail"), Hex("equip"), Hex("grindPp"), Hex("grindAtp"));
                foreach (var c in Shops.Catalog.Where(x => x.Code == code)) { if (name != null) c.Name = name; if (price != null) c.Price = price.Value; if (sell != null) c.Sell = sell.Value; }
                foreach (var v in Shops.Values.Where(x => x.Code == (code & 0xFFFFFF3F))) { if (price != null) v.Price = price.Value; if (sell != null) v.Sell = sell.Value; }
            }
            Log.Info("item edits: " + itemEdits.Count + " item(s) changed by the Item Manager (dev/" + ItemEditsFile + ")");
        }

        const string DevFolder = "dev", AllItemsFile = "All Items.json", MusicFile = "Music.json", NpcsFile = "NPCs.json", MapsFile = "Maps.json";

        /// <summary>
        /// Every item the game's files have (item_catalog, the 731 rows of item00ValueData), for the host to look up names and ids (added 2026-11-10),
        /// as files in the game folder's "dev" folder (0.6.89 used the data folder, which was hard to find): a folder per category ("Weapons"), a json file per type in it ("Swords.json"), and "All Items.json"
        /// with all of them. 0.6.87 kept this in MongoDB, which got in the way. A reference only: written again at each start, so it
        /// follows the sheets and the databases.
        /// </summary>
        void WriteAllItems(string devDir)
        {
            var usedIn = new Dictionary<uint, List<string>>();
            void Use(uint code, string where)
            {
                if (!usedIn.TryGetValue(code, out var l)) usedIn[code] = l = new List<string>();
                if (!l.Contains(where)) l.Add(where);
            }
            foreach (var i in Zones.Starter) Use(i.Code, "Starting bag");
            foreach (var pick in Zones.ClassPicks.Where(p => p.FirstPick)) foreach (var code in ClassStart(pick).Items) Use(code, pick.Name + " start");
            foreach (var counter in Shops.Rows) foreach (var i in ShopItems(counter)) Use(i.Code, "Shop: " + counter.Name);
            if (drops != null)
            {
                foreach (var list in Counters.Missions.Select(DropListOf).Distinct())
                    foreach (var t in drops.All(list).Select(d => Text(d, "item")).Where(t => t.Length == 8))
                        if (uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out uint c)) Use(c, "Drops: " + list);
            }
            else
            {
                foreach (var d in Loot.Rows(Loot.EnemySheet)) Use(d.Code, "Drops: enemies");
                foreach (var d in Loot.Rows(Loot.BoxSheet)) Use(d.Code, "Drops: boxes");
            }
            foreach (var r in Loot.RewardRows()) Use(r.Code, "Mission reward");
            var every = new List<string>();
            int order = 0, files = 0;
            var importedRows = importedItems.Select(x => new Shops.CatalogItem { Code = x.Code, Name = x.Name, Folder = x.Category + " - " + x.Type, Price = x.Price, Sell = x.Sell });      // its own section: Weapons, Clothes, Mags
            foreach (var folder in Shops.Catalog.Concat(importedRows).GroupBy(i => i.Folder))
            {
                int dash = folder.Key.IndexOf(" - ");
                string category = dash < 0 ? folder.Key : folder.Key.Substring(0, dash), type = dash < 0 ? folder.Key : folder.Key.Substring(dash + 3);
                var rows = folder.Select((item, n) => ItemJson(item, category, type, n + 1, ++order, usedIn)).ToList();
                every.AddRange(rows);
                Directory.CreateDirectory(Path.Combine(devDir, FileName(category)));
                File.WriteAllText(Path.Combine(devDir, FileName(category), FileName(type) + ".json"), JsonList(rows));
                files++;
            }
            File.WriteAllText(Path.Combine(devDir, AllItemsFile), JsonList(every));
            Log.Info("all items: " + every.Count + " items in " + (files + 1) + " files of " + devDir);
        }

        /// <summary>A track the game can play: on the beta's disc, or its file in the game's DATA (copied by the DLC Importer: the full game's and the AOTI add-on's
        /// music, play_bgm tracks 122-141 from game_patch.json music-table-*). Added 2026-12-22.</summary>
        static bool Playable(Zones.MusicTrack t) => t.OnDisc || (ImportedMissions.DataDir != null && File.Exists(Path.Combine(ImportedMissions.DataDir, t.File)));

        /// <summary>dev/Music.json: every track the game can play, whether the beta has it, and where it plays now (the sheets' places, the missions' rows in MongoDB).</summary>
        void WriteMusic(string devDir)
        {
            var usedIn = new Dictionary<int, List<string>>();
            void Use(int track, string where)
            {
                if (track <= 0) return;
                if (!Zones.MusicTracks.Any(x => x.Track == track && Playable(x))) where += " (set in MongoDB, but the game lacks it: the usual track plays)";
                if (!usedIn.TryGetValue(track, out var l)) usedIn[track] = l = new List<string>();
                if (!l.Contains(where)) l.Add(where);
            }
            foreach (var z in Zones.Maps.Where(z => z.Kind != ZoneFiles.MissionKind)) Use(z.Music, z.Name);
            foreach (var city in Counters.Missions.Select(m => m.City).Distinct())
                foreach (var m in Missions(city).Where(x => ZoneFiles.MapsOf(x.Quest).Count > 0))
                {
                    Dictionary<string, object> doc = null;
                    if (mongo != null) lock (gate) doc = mongo.All(MissionsOf(city)).FirstOrDefault(d => Text(d, "_id") == m.Id);
                    var rows = doc != null && doc.TryGetValue("music", out var v) && v is List<object> given ? given.OfType<Dictionary<string, object>>().ToList()
                        : MusicDocuments(m).Cast<Dictionary<string, object>>().ToList();
                    foreach (var r in rows) Use(Number(r, "track", 0), m.Title + " block " + Number(r, "block", 0));
                }
            Directory.CreateDirectory(devDir);
            var list = Zones.MusicTracks.Select(t => "  {\n" + string.Join(",\n", new List<KeyValuePair<string, object>> {
                new KeyValuePair<string, object>("track", t.Track), new KeyValuePair<string, object>("name", t.Name), new KeyValuePair<string, object>("file", t.File),
                new KeyValuePair<string, object>("onDisc", t.OnDisc), new KeyValuePair<string, object>("inGame", Playable(t)), new KeyValuePair<string, object>("playsIn", usedIn.TryGetValue(t.Track, out var u) ? u : new List<string>()) }
                .Select(f => "    " + json.Serialize(f.Key) + ": " + json.Serialize(f.Value))) + "\n  }").ToList();
            File.WriteAllText(Path.Combine(devDir, MusicFile), JsonList(list));
            Log.Info("music: " + list.Count + " tracks (" + Zones.MusicTracks.Count(t => t.OnDisc) + " on the disc, " + Zones.MusicTracks.Count(Playable) + " in the game) in " + Path.Combine(devDir, MusicFile));
        }

        static string FileName(string name) { return string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)); }

        /// <summary>One item as an indented json object: what a host looks for first (name, id), then where it sits and where it is used.</summary>
        string ItemJson(Shops.CatalogItem item, string category, string type, int inType, int order, Dictionary<uint, List<string>> usedIn)
        {
            var fields = new List<KeyValuePair<string, object>> {
                new KeyValuePair<string, object>("name", item.Name), new KeyValuePair<string, object>("item", item.Code.ToString("x8")),
                new KeyValuePair<string, object>("category", category), new KeyValuePair<string, object>("type", type),
                new KeyValuePair<string, object>("order", inType), new KeyValuePair<string, object>("orderInGame", order),
                new KeyValuePair<string, object>("price", item.Price), new KeyValuePair<string, object>("sell", item.Sell),
                new KeyValuePair<string, object>("usedIn", usedIn.TryGetValue(item.Code, out var l) ? l : new List<string>()) };
            return "  {\n" + string.Join(",\n", fields.Select(f => "    " + json.Serialize(f.Key) + ": " + json.Serialize(f.Value))) + "\n  }";
        }

        static string JsonList(List<string> rows) { return "[\n" + string.Join(",\n", rows) + "\n]\n"; }

        static readonly string[] DropOrder = { "_id", "name", "percent", "amount", "kind", "enemy", "roll", "boxType", "table", "item", "tier", "mission", "missionTitle", "howItWorks" };

        /// <summary>A drop row with what a host reads and changes first: name, percent, amount, then who drops it.</summary>
        static Dictionary<string, object> DropFieldsFirst(Dictionary<string, object> d)
        {
            var doc = new Dictionary<string, object>();
            foreach (var k in DropOrder) if (d.ContainsKey(k)) doc[k] = d[k];
            foreach (var kv in d) if (!doc.ContainsKey(kv.Key)) doc[kv.Key] = kv.Value;
            return doc;
        }

        /// <summary>A mission's drop rows from the sheets: its own enemies' (those in its blocks' spawns, or every enemy's while it has no blocks yet), and the boxes'.</summary>
        static IEnumerable<Dictionary<string, object>> DropDocuments(Counters.Mission m)
        {
            var places = new HashSet<string>(ZoneFiles.MapsOf(m.Quest).Select(x => x.Id));
            places.UnionWith(places.ToList().SelectMany(MissionLayouts.PlacesOf));      // the enemies of its other layouts too (added 2026-12-23)
            var enemies = new HashSet<string>(Zones.Spawns.Where(x => places.Contains(x.Place)).SelectMany(x => x.Waves).SelectMany(w => w.Enemies).Select(e => e.Enemy));
            var enemyRows = Loot.Rows(Loot.EnemySheet);
            if (enemies.Count > 0) enemyRows = enemyRows.Where(d => enemies.Contains(d.Group)).ToList();
            foreach (var d in enemyRows)
                yield return DropDocument(m, "enemy", d, new Dictionary<string, object> { { "enemy", d.Group }, { "roll", d.Roll } });
            foreach (var d in Loot.Rows(Loot.BoxSheet))
                yield return DropDocument(m, "box", d, new Dictionary<string, object> { { "boxType", int.Parse(d.Group.Substring(d.Group.IndexOf('-') + 1)) }, { "table", d.Roll } });
        }

        static Dictionary<string, object> DropDocument(Counters.Mission m, string kind, Zones.Drop d, Dictionary<string, object> who)
        {
            var doc = new Dictionary<string, object> { { "_id", m.Id + ":" + d.Group + ":" + d.Roll + ":" + d.Code.ToString("x8") }, { "mission", m.Id }, { "missionTitle", m.Title }, { "kind", kind } };
            foreach (var w in who) doc[w.Key] = w.Value;
            doc["item"] = d.Code.ToString("x8");
            doc["name"] = d.Name;
            doc["percent"] = (double)d.Percent;
            doc["amount"] = d.Amount;
            if (d.AmountMax > d.Amount) doc["amountMax"] = d.AmountMax;
            doc["tier"] = d.Tier;
            doc["howItWorks"] = kind == "enemy"
                ? "Each roll of a defeated enemy gives at most one item: percent is this item's chance in its roll, and what's left of 100 drops nothing. amount: how many land (for Meseta, how much); amountMax: if set, a random amount from amount up to amountMax."
                : "A broken box rolls its type's table once: percent is this item's chance, and what's left of 100 drops nothing.";
            return DropFieldsFirst(doc);
        }

        /// <summary>The drop rates one run of a mission plays with: the database's rows for that mission, or the sheets' without them. Read when the run starts.</summary>
        readonly Dictionary<string, (DateTime At, List<Dictionary<string, object>> Rows)> remembered = new Dictionary<string, (DateTime, List<Dictionary<string, object>>)>();
        const double RememberSeconds = Systems.DbRememberSeconds;     // sheets/net_rules.json db-remember

        /// <summary>
        /// A collection read on every mission block (its drop list, the city's missions), kept for RememberSeconds: hundreds of simulated players
        /// read the same few lists over and over under the gate (added 2026-11-16: a bottleneck). Call it holding gate; the rows are only read.
        /// </summary>
        List<Dictionary<string, object>> Remembered(MongoLite db, string which, string collection)
        {
            string key = which + "/" + collection;
            if (remembered.TryGetValue(key, out var r) && (DateTime.UtcNow - r.At).TotalSeconds < RememberSeconds) return r.Rows;
            var rows = db.All(collection);
            remembered[key] = (DateTime.UtcNow, rows);
            return rows;
        }

        public Loot.Copy MissionLoot(string city, string mission)
        {
            var copy = Loot.TakeCopy();
            var m = Counters.Missions.FirstOrDefault(x => x.Id == mission) ?? Missions(city).FirstOrDefault(x => x.Id == mission);
            lock (gate)
            {
                if (drops == null || m == null) return copy;
                try
                {
                    var rows = Remembered(drops, "drops", DropListOf(m));
                    if (rows.Count == 0) return copy;
                    copy.Enemy = rows.Where(d => Equals(Text(d, "kind"), "enemy")).Select(d => FromDropDocument(d, Text(d, "enemy"), Number(d, "roll", 1))).ToList();
                    copy.Box = rows.Where(d => Equals(Text(d, "kind"), "box")).Select(d => FromDropDocument(d, "type-" + Number(d, "boxType", 0), Number(d, "table", 0))).ToList();
                }
                catch (Exception e) { Log.Warn("MongoDB drops unreadable for " + mission + ", using the sheets': " + e.Message); }
            }
            return copy;
        }

        static Zones.Drop FromDropDocument(Dictionary<string, object> d, string group, int roll)
        {
            return new Zones.Drop {
                Group = group, Roll = roll, Code = uint.Parse(Text(d, "item"), System.Globalization.NumberStyles.HexNumber), Name = Text(d, "name"),
                Percent = (float)Convert.ToDouble(d["percent"], System.Globalization.CultureInfo.InvariantCulture), Amount = Number(d, "amount", 1), AmountMax = Number(d, "amountMax", 0), Tier = Text(d, "tier") };
        }

        static string Text(Dictionary<string, object> d, string key) { return d.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static int Number(Dictionary<string, object> d, string key, int otherwise) { return d.TryGetValue(key, out var v) && v != null ? Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture) : otherwise; }

        /// <summary>A city's missions the database doesn't have yet are copied from the sheet; rows it has stay the host's to change.</summary>
        void SeedMissions()
        {
            foreach (var city in Counters.Missions.GroupBy(m => m.City))
            {
                var have = new HashSet<string>(mongo.All(MissionsOf(city.Key)).Select(d => Text(d, "_id")));
                foreach (var d in mongo.All(MissionsOf(city.Key)).Where(d => !d.ContainsKey("music")))          // rows from before 0.6.98 get their music, their edits kept
                {
                    var m = city.FirstOrDefault(x => x.Id == Text(d, "_id"));
                    if (m != null) mongo.Set(MissionsOf(city.Key), m.Id, new Dictionary<string, object> { { "music", MusicDocuments(m) }, { "musicHowTo", MusicHowTo } });
                }
                // the Mission Importer's missions are written as the importer saved them, every start (its window is where they change)
                foreach (var m in city.Where(x => ImportedMissions.Loaded.Contains(x.Group) || ImportedMissions.Replaced.Contains(x.Group)))
                {
                    mongo.Replace(MissionsOf(city.Key), m.Id, ToDocument(m));
                    have.Add(m.Id);
                }
                var add = city.Where(m => !have.Contains(m.Id)).Select(m => (object)ToDocument(m)).ToList();
                if (add.Count == 0) continue;
                mongo.Insert(MissionsOf(city.Key), add);
                Log.Info("missions: wrote " + add.Count + " rows to " + MissionsOf(city.Key));
            }
            // a Mission Importer mission moved to another city leaves its rows in the old city's list (creator 2026-11-20: 'Mizuraki Devastation is
            // showing up in liner line and in the neudaiz counter. We only want that mission to show up in the neudaiz counter only'): they go
            foreach (var c in Counters.Rows.Select(x => x.City).Concat(Counters.Missions.Select(x => x.City)).Distinct().ToList())
                foreach (var d in mongo.All(MissionsOf(c)))
                {
                    var m = Counters.Missions.FirstOrDefault(x => x.Id == Text(d, "_id"));
                    if (m == null || m.City == c || !(ImportedMissions.Loaded.Contains(m.Group) || ImportedMissions.Replaced.Contains(m.Group))) continue;
                    mongo.Delete(MissionsOf(c), m.Id);
                    Log.Info("missions: took " + m.Id + " off " + MissionsOf(c) + " (the mission is " + m.City + "'s now)");
                }
        }

        /// <summary>The missions of one city, top of the counter's list first: the database's, or the sheet's without one.</summary>
        public List<Counters.Mission> Missions(string city)
        {
            var rows = Counters.Missions.Where(m => m.City == city).ToList();
            lock (gate)
            {
                if (mongo != null)
                {
                    try
                    {
                        var docs = Remembered(mongo, "missions", MissionsOf(city));
                        // only missions the server plays: rows of a mission the importer deleted (or one left out) stay off the counter
                        if (docs.Count > 0) rows = docs.Select(FromMissionDocument).Where(m => Counters.Missions.Any(x => x.Id == m.Id && x.City == city)).ToList();      // and only in its own city (a mission moved to another city leaves rows behind)

                    }
                    catch (Exception e) { Log.Warn("MongoDB read failed, using the built-in missions: " + e.Message); }
                }
            }
            return rows.OrderBy(m => m.Order).ToList();
        }

        /// <summary>A started mission: one row under the city's missions in the database. Returns its id; without MongoDB the id is all there is.</summary>
        public string StartMissionInstance(string city, Counters.Mission m, string xuid, string character)
        {
            if (IsSim(xuid)) return m.Id + SimInstance + System.Threading.Interlocked.Increment(ref simInstances);
            var loot = MissionLoot(city, m.Id);
            string id = m.Id + "-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
            var doc = new Dictionary<string, object> {
                { "_id", id }, { "city", city }, { "mission", m.Id }, { "questId", m.Quest }, { "rank", m.Rank }, { "xuid", xuid }, { "character", character },
                { "state", "started" }, { "started", DateTime.UtcNow },
                { "spawns", Zones.Spawns.Where(s => !MissionLayouts.IsLayout(s.Place)).Select(s => (object)new Dictionary<string, object> { { "id", s.Id }, { "place", s.Place }, { "x", s.X }, { "y", s.Y }, { "z", s.Z }, { "waves", s.Waves.Length } }).ToList() },
                { "boxes", Zones.Boxes.Where(b => !MissionLayouts.IsLayout(b.Place)).Select(b => (object)new Dictionary<string, object> { { "id", b.Id }, { "place", b.Place }, { "x", b.X }, { "y", b.Y }, { "z", b.Z } }).ToList() },
                { "enemyLoot", loot.Enemy.Select(CopyOfDrop).ToList() },
                { "boxLoot", loot.Box.Select(CopyOfDrop).ToList() },
                { "rewards", Loot.RewardRows().Where(r => r.Mission == m.Group.ToLowerInvariant().Replace(' ', '-')).Select(r => (object)new Dictionary<string, object> { { "rank", r.Rank }, { "code", (long)r.Code }, { "name", r.Name } }).ToList() } };
            lock (gate)
            {
                if (mongo == null) return id;
                try { mongo.Insert(InstancesOf(city), new List<object> { doc }); }
                catch (Exception e) { Log.Warn("MongoDB write failed, the mission runs without a record: " + e.Message); }
            }
            return id;
        }

        static object CopyOfDrop(Zones.Drop d)
        {
            return new Dictionary<string, object> { { "group", d.Group }, { "roll", d.Roll }, { "code", (long)d.Code }, { "name", d.Name }, { "percent", (double)d.Percent }, { "tier", d.Tier } };
        }

        /// <summary>A simulated player's mission: its instance id has this in it and no row in the database.</summary>
        const string SimInstance = "-sim-";
        static int simInstances;

        /// <summary>The instance is over: its row goes, as nothing needs it again.</summary>
        public void DeleteMissionInstance(string city, string id)
        {
            if (id.Contains(SimInstance)) return;
            lock (gate)
            {
                if (mongo == null) return;
                try { mongo.Delete(InstancesOf(city), id); }
                catch (Exception e) { Log.Warn("MongoDB delete failed: " + e.Message); }
            }
        }

        public void FinishMissionInstance(string city, string id, string state)
        {
            if (id.Contains(SimInstance)) return;
            lock (gate)
            {
                if (mongo == null) return;
                try { mongo.Set(InstancesOf(city), id, new Dictionary<string, object> { { "state", state }, { "ended", DateTime.UtcNow } }); }
                catch (Exception e) { Log.Warn("MongoDB write failed: " + e.Message); }
            }
        }

        const string Parties = "Parties";

        /// <summary>A party's record in Parties: written whole on every join, leave and move. A party down to one player is kept, marked disbanded with the time it ended.</summary>
        public void SaveParty(string id, Dictionary<string, object> doc)
        {
            if (Equals(doc["state"], "disbanded")) doc["ended"] = DateTime.UtcNow;
            if (mongo == null) return;
            PartyLater(id, doc);
        }

        /// <summary>Writes one party's record (the background writer, Saves.cs). False when MongoDB turned it down.</summary>
        bool WritePartyNow(string id, Dictionary<string, object> doc)
        {
            try { lock (gate) mongo.Replace(Parties, id, doc); return true; }
            catch (Exception e) { NoteWriteFailed("MongoDB party write failed: " + e.Message); return false; }
        }

        /// <summary>A party's state as MongoDB has it, for the periodic check: null when the record is missing, "?" when it can't be read.</summary>
        string PartyStateInDb(string id)
        {
            try
            {
                Dictionary<string, object> d;
                lock (gate) d = mongo.All(Parties).FirstOrDefault(x => Str(x, "_id") == id);
                return d == null ? null : Str(d, "state");
            }
            catch { return "?"; }
        }

        /// <summary>The save number MongoDB has for an account, for the periodic check: -1 when it has none, null when it can't be read.</summary>
        long? SaveNumberInDb(string xuid)
        {
            if (mongo == null) return null;
            try
            {
                Dictionary<string, object> d;
                lock (gate) d = mongo.FindById(xuid);
                if (d == null) return -1;
                return d.TryGetValue("saveNumber", out var v) && v != null ? Convert.ToInt64(v) : 0;
            }
            catch { return null; }
        }

        /// <summary>Nobody is online when the server starts, so parties still marked active ended when it last stopped.</summary>
        void EndLeftoverParties()
        {
            int n = 0;
            foreach (var d in mongo.All(Parties).Where(d => Equals(d.ContainsKey("state") ? d["state"] : null, "active")))
            {
                mongo.Set(Parties, d["_id"].ToString(), new Dictionary<string, object> { { "state", "disbanded" }, { "ended", DateTime.UtcNow }, { "why", "the server stopped" } });
                n++;
            }
            if (n > 0) Log.Info("parties: " + n + " left active when the server stopped, marked disbanded");
        }

        const string ClassesDatabase = "-Classes";

        /// <summary>
        /// The collection of one player's mag in the mags' database (added 2026-11-27: 'Mags (database) -> Name Of Player (folder) -> Database file (meseta and
        /// storage)'): PSU-Mags / EMMY, holding the one mag document. The character's name with / \ . " $ * < > : | ? and spaces as '_' (as the 0.6.208-0.6.211
        /// database names had it, so their move lands in the same place), at most 100 bytes.
        /// </summary>
        public static string MagCollection(string characterName)
        {
            const string NotAllowed = "/\\. \"$*<>:|?";
            var name = new StringBuilder();
            foreach (char ch in characterName) name.Append(NotAllowed.IndexOf(ch) >= 0 || char.IsControl(ch) ? '_' : ch);
            return Short(name.ToString(), 100);
        }

        static string Short(string coll, int bytes)
        {
            while (Encoding.UTF8.GetByteCount(coll) > bytes) coll = coll.Substring(0, coll.Length - 1);
            return coll;
        }

        const string MagOwnerField = "owner";

        /// <summary>A new character's own mark in its mag document: one made later in the same slot, or under the same name, never gets this one's mag.</summary>
        public static string NewMagKey(string xuid, int slot) => xuid + ":" + slot + ":" + Guid.NewGuid().ToString("N").Substring(0, 8);
        static string MagKeyOf(Character c) => c.MagKey.Length > 0 ? c.MagKey : c.Xuid + ":" + c.Slot;
        static void Stamp(Account a) { foreach (var c in a.Characters) c.Xuid = a.Xuid; }

        /// <summary>
        /// The collection of this character's own mag (added 2026-12-25: two characters of one name, or a deleted one and the next, had one mag between them). The
        /// name's (MagCollection) when it is free, else the name's with _2, _3 and so on; the document says whose it is ("owner"). One from before has no owner: it
        /// goes to the character from before with that name who asks first, and stays where it is with all that is in it, so an older server still finds it.
        /// claim: something is about to be written, so a free one becomes theirs. Throws while MongoDB can't be read. Called under gate.
        /// </summary>
        string MagHome(Character c, bool claim = false)
        {
            if (c.MagFolder.Length > 0) return c.MagFolder;
            if (c.Xuid.Length == 0) throw new InvalidOperationException(c.Name + "'s account isn't known");
            string first = MagCollection(c.Name), mine = MagKeyOf(c);
            for (int n = 1; ; n++)
            {
                string folder = n == 1 ? first : Short(first, 94) + "_" + n;
                var d = MagDoc(folder);
                string owner = d == null ? "" : Str(d, MagOwnerField);
                if (owner != mine)
                {
                    if (owner.Length > 0 || d != null && (n > 1 || c.MagKey.Length > 0)) continue;
                    if (d == null && (c.MagStored.Count > 0 || c.MagMeseta > 0 || c.MagBoards.Any(b => !string.IsNullOrEmpty(b)))) c.MagDue = !c.View;      // MongoDB never had this mag: what the json file has of it goes in
                    if (c.View || d == null && !claim) return folder;      // nothing there yet, and nothing to put there: not theirs until something is
                    SetMag(folder, new Dictionary<string, object> { { MagOwnerField, mine } });
                    if (n > 1) Log.Info("mags: " + c.Name + " of " + c.Xuid + " has " + magsDatabase + " / " + folder + ": " + first + " is another character's");
                }
                return c.MagFolder = folder;
            }
        }

        /// <summary>Once, before the first document gets its owner: all of them as they are, in the data folder's mag-backups.</summary>
        void BackUpMagsBeforeOwners()
        {
            var all = mags.CollectionNames(magsDatabase).Where(x => !x.StartsWith("_", StringComparison.Ordinal)).Select(x => new { Name = x, Doc = MagDoc(x) }).Where(x => x.Doc != null).ToList();
            if (all.Count == 0 || all.All(x => Str(x.Doc, MagOwnerField).Length > 0)) return;
            string folder = Path.Combine(dataDir, "mag-backups");
            Directory.CreateDirectory(folder);
            string p = Path.Combine(folder, magsDatabase + " " + DateTime.Now.ToString("yyyyMMdd-HHmmss") + " before owners.json");
            File.WriteAllText(p, Serializer().Serialize(all.ToDictionary(x => x.Name, x => x.Doc)));
            Log.Info("mags: " + all.Count + " document(s) kept as they were in " + p);
        }

        /// <summary>The mag document of a collection (_id "mag": owner, meseta, storage, level, form, stat1-stat5), or null.</summary>
        Dictionary<string, object> MagDoc(string folder) =>
            mags.All(MagCollection(folder), magsDatabase).FirstOrDefault(x => Str(x, "_id") == Generated.MagActs.MagDoc);

        void SetMag(string folder, Dictionary<string, object> fields) =>
            mags.Upsert(MagCollection(folder), Generated.MagActs.MagDoc, fields, magsDatabase);

        /// <summary>
        /// What a character's mag keeps: with MongoDB the "storage" list of the player's mag document (PSU-Mags / EMMY / mag), one entry a stored item in order
        /// (name, item code, count, grind ...), which a host may change; an entry whose name and code the game doesn't have is left out. The character's own
        /// copy (MagStored) is kept in step and is what counts without MongoDB or when it can't be read.
        /// </summary>
        public List<BagItem> MagItems(Character c)
        {
            List<Dictionary<string, object>> docs = null;
            lock (gate)
            {
                if (mags != null && c.Name.Length > 0 && MagCaughtUp(c))
                {
                    try
                    {
                        var d = MagDoc(MagHome(c));
                        docs = d != null && d.TryGetValue(Generated.MagActs.StorageField, out var v) && v is List<object> l ? l.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
                    }
                    catch (Exception e) { Log.Warn("MongoDB read failed, using " + c.Name + "'s saved mag storage: " + e.Message); }
                }
            }
            if (docs == null) return c.MagStored;
            var list = new List<BagItem>();
            foreach (var d in docs)
            {
                string name = Str(d, "name").Trim();
                uint code = Code(Str(d, "item"));
                var named = name == "" ? null : Shops.Catalog.Where(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
                var item = named != null && named.Count > 0 ? named.FirstOrDefault(x => x.Code == code) ?? named[0] : Shops.Catalog.FirstOrDefault(x => code != 0 && x.Code == code);
                if (item == null) { Log.Warn("mag storage: " + c.Name + " has an item the game doesn't have, left out: " + (name != "" ? name : Str(d, "item"))); continue; }
                list.Add(new BagItem { Code = item.Code, Name = item.Name, Type = (int)(item.Code >> 24), Count = Math.Max(1, (int)Number(d, "count")),
                    Disc = (int)Number(d, "disc"), Grind = (int)Number(d, "grind"), GrindLimit = (int)Number(d, "grindLimit"), CritAtp = (int)Number(d, "critAtp"), CritElement = (int)Number(d, "critElement"), Element = (int)Number(d, "element"), ElementPercent = (int)Number(d, "elementPercent"), PpUsed = (int)Number(d, "ppUsed") });
                if (list.Count >= Generated.MagActs.Capacity) break;
            }
            c.MagStored = list;
            return list;
        }

        /// <summary>The Meseta in a character's mag: "meseta" in the mag document, which a host may change; the save's copy without MongoDB.</summary>
        public long MagMesetaOf(Character c)
        {
            lock (gate)
            {
                if (mags == null || c.Name.Length == 0 || !MagCaughtUp(c)) return c.MagMeseta;
                try
                {
                    var d = MagDoc(MagHome(c));
                    if (d != null && d.ContainsKey(Generated.MagActs.MesetaField)) c.MagMeseta = Math.Max(0, Math.Min(Generated.MagActs.MesetaMax, (long)Number(d, Generated.MagActs.MesetaField)));
                }
                catch (Exception e) { Log.Warn("MongoDB read failed, using " + c.Name + "'s saved mag Meseta: " + e.Message); }
                return c.MagMeseta;
            }
        }

        /// <summary>The mag's level: its first four stats' levels added up (points / 100 each), as the game works it out (822CF020).</summary>
        public static int MagLevel(Character c) => Enumerable.Range(0, 4).Sum(i => (i < c.MagStats.Count ? c.MagStats[i] : 0) / 100);

        /// <summary>
        /// The mag's form for its stats now (sheets/mag_evolution.json, added 2026-11-27): from form 0, the first row, in order, whose 'from' has the
        /// form, whose level the mag has reached, whose lead (armor: Armor highest of all four; Striking/Ranged/TECHNIC highest of the three; weapon =
        /// Striking or Ranged) and armor hold and whose Combat level (stat5) is reached, again and again: the form at the end of that path.
        /// </summary>
        public static int MagNextForm(Character c)
        {
            int Stat(int i) => i < c.MagStats.Count ? c.MagStats[i] : 0;
            int level = MagLevel(c), top = Math.Max(Stat(0), Math.Max(Stat(1), Stat(2)));
            bool Lead(string lead)
            {
                switch (lead)
                {
                    case "armor": return Stat(3) > top;
                    case "striking": return Stat(0) > Math.Max(Stat(1), Stat(2));
                    case "ranged": return Stat(1) > Stat(0) && Stat(1) >= Stat(2) && Stat(1) > 0;
                    case "technic": return Stat(2) > Stat(0) && Stat(2) > Stat(1);
                    case "weapon": return top > 0 && Math.Max(Stat(0), Stat(1)) == top;
                    default: return true;
                }
            }
            // the path the stats take now, walked from the first form (0.6.226): the form at its end
            int form = 0;
            for (int step = 0; step < 16; step++)
            {
                var next = Generated.MagActs.Evolutions.FirstOrDefault(e => e.From.Contains(form) && level >= e.Level && Stat(4) >= e.CombatAtLeast && Lead(e.Lead)
                    && (e.Armor != "lead" || Stat(3) >= Math.Max(top, 1)));
                if (next == null) break;
                form = next.Form;
            }
            return form;
        }

        /// <summary>The mag's form and stats: form and stat1-stat5 in the mag document, which a host may change.</summary>
        public void MagStatusOf(Character c)
        {
            while (c.MagStats.Count < 5) c.MagStats.Add(0);
            lock (gate)
            {
                if (mags == null || c.Name.Length == 0 || !MagCaughtUp(c)) return;
                try
                {
                    var d = MagDoc(MagHome(c));
                    if (d == null || !d.ContainsKey("stat1")) return;
                    c.MagForm = Math.Max(0, Math.Min(0x28, (int)Number(d, "form")));
                    for (int i = 0; i < 5; i++) c.MagStats[i] = Math.Max(0, Math.Min(Generated.MagActs.StatMax, (int)Number(d, "stat" + (i + 1))));
                }
                catch (Exception e) { Log.Warn("MongoDB read failed, using " + c.Name + "'s saved mag: " + e.Message); }
            }
        }

        static Dictionary<string, object> MagStatusFields(int level, int form, IList<int> stats)
        {
            var f = new Dictionary<string, object> { { "level", level }, { "form", form } };
            for (int i = 0; i < 5; i++) f["stat" + (i + 1)] = i < stats.Count ? stats[i] : 0;
            return f;
        }

        /// <summary>The mag ate: form, stat1-stat5 and the level they make (for reading) set in the mag document; its Meseta and storage are left as they are.</summary>
        /// <summary>One partner card as the Partner Cards list shows it (sheets/mag_storage.json partner_cards).</summary>
        public sealed class PartnerCard { public string Id = "", Name = "", Kind = "", Comment = ""; public byte Race, Sex, Job; public int Form, Npc; }

        public static bool MagIsPartner(Character c) => Generated.MagActs.Evolutions.Any(e => e.Partner && e.Form == c.MagForm);

        /// <summary>The mag can join the party and fight: a partner form, or its card given once and kept (added 2026-12-05: 'when the mag gives you there partner
        /// card it saves that you have the partner card so that way you don't neeed to get it again').</summary>
        public static bool MagFights(Character c) => MagIsPartner(c) || c.MagCardHeld;

        /// <summary>The mag's own card as it should be: in a partner form, its name, class by its highest of Striking/Ranged/TECHNIC; null otherwise.</summary>
        static PartnerCard MagCard(Character c)
        {
            if (!MagIsPartner(c)) return null;
            int Stat(int k) => k < c.MagStats.Count ? c.MagStats[k] : 0;
            return new PartnerCard { Id = Generated.MagActs.MagDoc, Kind = "mag", Name = c.MagName.Length > 0 ? c.MagName : "Partner machine", Comment = Generated.MagActs.CardComment,
                Race = Generated.MagActs.CardRace, Sex = Generated.MagActs.CardSex, Job = (byte)(Stat(2) > Stat(0) && Stat(2) > Stat(1) ? 2 : Stat(1) > Stat(0) ? 1 : 0), Form = c.MagForm };
        }

        /// <summary>A story character's card as the list shows it (added 2026-12-24), or null for someone the server has no look for.</summary>
        static PartnerCard StoryCard(int npc)
        {
            var who = Generated.StoryPartners.People.FirstOrDefault(x => x.Npc == npc);
            return who == null ? null : new PartnerCard { Id = "story-" + npc, Kind = "story", Npc = npc, Name = who.Name, Race = who.Body[0], Sex = who.Body[1], Job = who.Body[2],
                Comment = Generated.StoryPartners.Cards.FirstOrDefault(x => x.Npc == npc)?.Comment ?? "" };
        }

        /// <summary>
        /// A story's card given to a player (added 2026-12-24), theirs for good until the server takes it away ('kept forever until the server says to take it away'):
        /// with MongoDB the list in PSU / mags / 'partner cards' is what they have, so a card a host takes out there is gone; without it their save holds it.
        /// False when they have it already.
        /// </summary>
        public bool GiveStoryCard(Character c, int npc)
        {
            lock (gate)
            {
                if (StoryCard(npc) == null || PartnerCardsOf(c).Any(x => x.Kind == "story" && x.Npc == npc)) return false;
                c.StoryCards.Add(npc);
                WriteStoryCards(c);
                return true;
            }
        }

        /// <summary>The save's story cards into the database's list, and out of the save once they are there; they stay in the save while it can't be written.</summary>
        void WriteStoryCards(Character c)
        {
            if (mongo == null || c.Name.Length == 0 || c.StoryCards.Count == 0) return;
            try
            {
                string key = MagHome(c, claim: true);
                var cards = CardsIn(PartnerCardsDoc(), key).Select(d => (object)d).ToList();
                foreach (var card in c.StoryCards.Distinct().Select(StoryCard).Where(x => x != null))
                    if (!cards.OfType<Dictionary<string, object>>().Any(d => Str(d, "kind") == "story" && (int)Number(d, "npc") == card.Npc))
                        cards.Add(new Dictionary<string, object> { { "name", card.Name }, { "kind", card.Kind }, { "npc", card.Npc }, { "race", (int)card.Race }, { "sex", (int)card.Sex }, { "class", (int)card.Job }, { "comment", card.Comment } });
                mongo.Upsert(Generated.MagActs.PartnerCardsCollection, Generated.MagActs.PartnerCardsDoc, new Dictionary<string, object> { { "players." + key, cards } }, mainDatabase);
                c.StoryCards.Clear();
            }
            catch (Exception e) { Log.Warn("MongoDB write failed, " + c.Name + "'s new partner cards wait in their save: " + e.Message); }
        }

        /// <summary>The list with the save's story cards the document doesn't hold (added 2026-12-24).</summary>
        static List<PartnerCard> WithStoryCards(List<PartnerCard> cards, Character c)
        {
            foreach (int npc in c.StoryCards) if (!cards.Any(x => x.Kind == "story" && x.Npc == npc) && StoryCard(npc) is PartnerCard card) cards.Add(card);
            return cards;
        }

        /// <summary>Everyone's partner cards: the one document <mongo_db> / mags / 'partner cards' (mag_storage.json), its 'players' field a list of cards under each player's name.</summary>
        Dictionary<string, object> PartnerCardsDoc() =>
            mongo.All(Generated.MagActs.PartnerCardsCollection, mainDatabase).FirstOrDefault(x => Str(x, "_id") == Generated.MagActs.PartnerCardsDoc);

        List<Dictionary<string, object>> CardsIn(Dictionary<string, object> doc, string key) =>
            doc != null && doc.TryGetValue("players", out var pl) && pl is Dictionary<string, object> players && players.TryGetValue(key, out var l) && l is System.Collections.IEnumerable list && !(l is string)
                ? list.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();

        /// <summary>
        /// The mag's card in the player's list in PSU / mags / 'partner cards' (added 2026-11-28): given when the mag is in a partner form, and kept from then on
        /// (added 2026-12-05: 'it saves that you have the partner card'; until 0.6.277 a form that wasn't a partner's took it out); a partner form refreshes its
        /// name, class and form. Cards a host added by hand stay.
        /// </summary>
        public void SyncMagCard(Character c)
        {
            lock (gate)
            {
                if (mongo == null || c.Name.Length == 0) return;
                try
                {
                    string key = MagHome(c, claim: MagCard(c) != null);      // a namesake's cards never go under the same key
                    var all = CardsIn(PartnerCardsDoc(), key);
                    var card = MagCard(c);
                    c.MagCardHeld = card != null || all.Any(d => Str(d, "kind") == "mag");
                    if (card == null) return;      // kept as it was given
                    var cards = all.Where(d => Str(d, "kind") != "mag").Select(d => (object)d).ToList();
                    if (card != null)
                        cards.Insert(0, new Dictionary<string, object> { { "name", card.Name }, { "kind", card.Kind }, { "form", card.Form },
                            { "race", (int)card.Race }, { "sex", (int)card.Sex }, { "class", (int)card.Job }, { "comment", card.Comment } });
                    mongo.Upsert(Generated.MagActs.PartnerCardsCollection, Generated.MagActs.PartnerCardsDoc, new Dictionary<string, object> { { "players." + key, cards } }, mainDatabase);
                }
                catch (Exception e) { Log.Warn("MongoDB write failed, " + c.Name + "'s partner cards not changed: " + e.Message); }
            }
        }

        /// <summary>The player's partner cards: their list in PSU / mags / 'partner cards' (a host may add cards there); without MongoDB, their mag's card when it is a partner.</summary>
        public List<PartnerCard> PartnerCardsOf(Character c)
        {
            lock (gate)
            {
                if (mongo != null && c.Name.Length > 0)
                {
                    WriteStoryCards(c);      // ones that couldn't be written when they were given (added 2026-12-24)
                    try
                    {
                        var list = CardsIn(PartnerCardsDoc(), MagHome(c));
                        c.MagCardHeld = list.Any(d => Str(d, "kind") == "mag");
                        return WithStoryCards(list.Select(d => new PartnerCard
                        {
                            Id = Str(d, "kind") == "mag" ? Generated.MagActs.MagDoc : Str(d, "name"), Name = Str(d, "name"), Kind = Str(d, "kind"), Comment = Str(d, "comment"),
                            Form = (int)Number(d, "form"), Npc = (int)Number(d, "npc"), Race = (byte)Number(d, "race"), Sex = (byte)Number(d, "sex"), Job = (byte)Number(d, "class")
                        }).Where(x => x.Name.Length > 0).ToList(), c);
                    }
                    catch (Exception e) { Log.Warn("MongoDB read failed, " + c.Name + "'s partner cards: " + e.Message); }
                }
            }
            var mine = MagCard(c);
            return WithStoryCards(mine == null ? new List<PartnerCard>() : new List<PartnerCard> { mine }, c);
        }

        public void SaveMagStatus(Character c)
        {
            lock (gate)
            {
                if (mags == null || c.Name.Length == 0) return;
                if (c.MagDue) { MagCaughtUp(c); return; }
                try { SetMag(MagHome(c, claim: true), MagStatusFields(MagLevel(c), c.MagForm, c.MagStats)); }
                catch (Exception e) { c.MagDue = true; Log.Warn("MongoDB write failed, " + c.Name + "'s mag is kept in their save only: " + e.Message); }
            }
        }

        /// <summary>
        /// What feeding one item gives: the feed table, PSU-Mags / _Feeds (seeded from sheets/mag_feeds.json the first time, the host's to change after),
        /// the longest item-code prefix that matches; the sheet's table without MongoDB.
        /// </summary>
        public int[] MagFeedFor(uint code, out string feedName)
        {
            string hex = code.ToString("x8");
            List<Generated.MagActs.Feed> table = null;
            lock (gate)
            {
                if (mags != null)
                {
                    try
                    {
                        var docs = mags.All(Generated.MagActs.FeedsCollection, magsDatabase);
                        bool untouched = docs.Count == Generated.MagActs.OldFeeds.Length && Generated.MagActs.OldFeeds.All(o => docs.Any(d => Str(d, "_id") == o.Id && Str(d, "prefix") == o.Prefix
                            && Str(d, "name") == o.Name && Enumerable.Range(0, 5).All(i => (int)Number(d, "stat" + (i + 1)) == o.Gains[i])));
                        if (untouched) Log.Info("mag feeds: " + magsDatabase + " / " + Generated.MagActs.FeedsCollection + " still holds the 0.6.211 rows; rewritten by the game's stat names (mag_feeds.json)");
                        if (docs.Count == 0 || untouched)
                        {
                            foreach (var f in Generated.MagActs.Feeds)
                            {
                                var doc = new Dictionary<string, object> { { "_id", f.Id }, { "prefix", f.Prefix }, { "name", f.Name } };
                                for (int i = 0; i < 5; i++) doc["stat" + (i + 1)] = f.Gains[i];
                                mags.Replace(Generated.MagActs.FeedsCollection, f.Id, doc, magsDatabase);
                            }
                            Log.Info("mag feeds: wrote " + Generated.MagActs.Feeds.Length + " rows to " + magsDatabase + " / " + Generated.MagActs.FeedsCollection);
                        }
                        else table = docs.Select(d => new Generated.MagActs.Feed { Id = Str(d, "_id"), Prefix = Str(d, "prefix").Trim().ToLowerInvariant(), Name = Str(d, "name"),
                            Gains = Enumerable.Range(1, 5).Select(i => Math.Max(0, (int)Number(d, "stat" + i))).ToArray() }).ToList();
                    }
                    catch (Exception e) { Log.Warn("MongoDB read failed, using the sheet's mag feeds: " + e.Message); }
                }
            }
            var row = (table ?? Generated.MagActs.Feeds.ToList()).Where(f => hex.StartsWith(f.Prefix)).OrderByDescending(f => f.Prefix.Length).FirstOrDefault();
            feedName = row?.Name ?? "";
            return row?.Gains ?? new int[5];
        }

        /// <summary>The mag's Meseta changed: the character's copy and "meseta" in the mag document.</summary>
        public void SaveMagMeseta(Character c, long amount)
        {
            c.MagMeseta = amount;
            lock (gate)
            {
                if (mags == null || c.Name.Length == 0) return;
                if (c.MagDue) { MagCaughtUp(c); return; }
                try { SetMag(MagHome(c, claim: true), new Dictionary<string, object> { { Generated.MagActs.MesetaField, amount } }); }
                catch (Exception e) { c.MagDue = true; Log.Warn("MongoDB write failed, " + c.Name + "'s mag Meseta is kept in their save only: " + e.Message); }
            }
        }

        /// <summary>One stored item as its entry in the mag document's storage list.</summary>
        static Dictionary<string, object> StoredEntry(BagItem it)
        {
            var f = new Dictionary<string, object> { { "name", it.Name }, { "item", ((uint)it.Code).ToString("x8") }, { "count", it.Count } };
            if (it.Grind != 0) f["grind"] = it.Grind;
            if (it.GrindLimit != 0) f["grindLimit"] = it.GrindLimit;
            if (it.CritAtp != 0) f["critAtp"] = it.CritAtp;
            if (it.CritElement != 0) f["critElement"] = it.CritElement;
            if (it.Element != 0) { f["element"] = it.Element; f["elementPercent"] = it.ElementPercent; }
            if (it.PpUsed != 0) f["ppUsed"] = it.PpUsed;
            if (it.Disc != 0) f["disc"] = it.Disc;
            return f;
        }

        /// <summary>
        /// The mag's synthesis boards, one a slot (mag_storage.json boards_about): with MongoDB the mag document's boards list (slot, name, item, block = the
        /// board's 0x20 bytes as the game sent them, base64), which a host may change; the character's copy without it. Null where a slot is empty.
        /// </summary>
        public byte[][] MagBoardsOf(Character c)
        {
            var slots = new byte[Generated.MagActs.BoardSlots][];
            List<Dictionary<string, object>> docs = null;
            lock (gate)
            {
                if (mags != null && c.Name.Length > 0 && MagCaughtUp(c))
                {
                    try
                    {
                        var d = MagDoc(MagHome(c));
                        docs = d != null && d.TryGetValue(Generated.MagActs.BoardsField, out var v) && v is List<object> l ? l.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
                    }
                    catch (Exception e) { Log.Warn("MongoDB read failed, using " + c.Name + "'s saved mag boards: " + e.Message); }
                }
            }
            if (docs == null)
            {
                for (int i = 0; i < slots.Length && i < c.MagBoards.Length; i++) slots[i] = string.IsNullOrEmpty(c.MagBoards[i]) ? null : Convert.FromBase64String(c.MagBoards[i]);
                return slots;
            }
            foreach (var d in docs)
            {
                int slot = (int)Number(d, "slot");
                if (slot < 0 || slot >= slots.Length) continue;
                try { var b = Convert.FromBase64String(Str(d, "block")); if (b.Length == 0x20 && b[4] == 0x0D) { slots[slot] = b; if (slot < c.MagBoardsUsed.Length) { c.MagBoardsUsed[slot] = (int)Number(d, "used"); c.MagBoardJobs[slot] = Str(d, "job") == "" ? null : Str(d, "job"); c.MagBoardPaid[slot] = Str(d, "paid") == "" ? null : Str(d, "paid"); } } }
                catch (FormatException) { Log.Warn("mag boards: " + c.Name + "'s slot " + slot + " isn't a board, left out"); }
            }
            for (int i = 0; i < slots.Length; i++) c.MagBoards[i] = slots[i] == null ? null : Convert.ToBase64String(slots[i]);
            return slots;
        }

        /// <summary>The mag's boards changed: the character's copy, and the mag document's boards list written whole (its storage, Meseta and stats stay).</summary>
        public void SaveMagBoards(Character c, byte[][] slots)
        {
            for (int i = 0; i < c.MagBoards.Length && i < slots.Length; i++) c.MagBoards[i] = slots[i] == null ? null : Convert.ToBase64String(slots[i]);
            lock (gate)
            {
                if (mags == null || c.Name.Length == 0) return;
                if (c.MagDue) { MagCaughtUp(c); return; }
                try { SetMag(MagHome(c, claim: true), new Dictionary<string, object> { { Generated.MagActs.BoardsField, BoardEntries(c, slots) } }); }
                catch (Exception e) { c.MagDue = true; Log.Warn("MongoDB write failed, " + c.Name + "'s mag boards are kept in their save only: " + e.Message); }
            }
        }

        /// <summary>The mag document's boards list: the slots given, with each one's uses and synthesis as the character has them.</summary>
        static List<object> BoardEntries(Character c, byte[][] slots)
        {
            var list = new List<object>();
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] == null) continue;
                uint code = (uint)(slots[i][4] << 24 | slots[i][5] << 16 | slots[i][6] << 8 | slots[i][7]);
                list.Add(new Dictionary<string, object> { { "slot", i }, { "name", Shops.Catalog.FirstOrDefault(x => x.Code == code)?.Name ?? "" }, { "item", code.ToString("x8") }, { "block", Convert.ToBase64String(slots[i]) }, { "used", i < c.MagBoardsUsed.Length ? c.MagBoardsUsed[i] : 0 }, { "job", i < c.MagBoardJobs.Length ? c.MagBoardJobs[i] ?? "" : "" }, { "paid", i < c.MagBoardPaid.Length ? c.MagBoardPaid[i] ?? "" : "" } });
            }
            return list;
        }

        /// <summary>
        /// After a change of the mag that MongoDB missed (Character.MagDue): everything the character's own copy has goes into the mag document, before anything
        /// is read from it again. False while MongoDB doesn't take it: the copy counts until then. Called under gate. Added 2026-12-25: before, the next read
        /// brought the old document back, and what had gone in since was lost or what had come out was there twice.
        /// </summary>
        bool MagCaughtUp(Character c)
        {
            if (c.View && c.MagDue) return false;      // the owner's copy is the newest there is
            try
            {
                MagHome(c);
                if (c.ShopTry is ShopTry t)      // did MongoDB take it after all? Then so does the character's own copy
                {
                    var d = MagDoc(MagHome(c));
                    if (d != null && d.TryGetValue(ShopField, out var sf) && sf is Dictionary<string, object> there && Str(there, "id") == t.Shop.Id && Whole(there, "version") >= t.Shop.Version)
                    {
                        if (t.Stored != null) c.MagStored = t.Stored;
                        if (t.Meseta != null) c.MagMeseta = t.Meseta.Value;
                    }
                    c.ShopTry = null;
                }
                if (!c.MagDue) return true;
                var slots = c.MagBoards.Select(b => string.IsNullOrEmpty(b) ? null : Convert.FromBase64String(b)).ToArray();
                var f = MagStatusFields(MagLevel(c), c.MagForm, c.MagStats);
                f[Generated.MagActs.StorageField] = c.MagStored.Select(it => (object)StoredEntry(it)).ToList();
                f[Generated.MagActs.MesetaField] = c.MagMeseta;
                f[Generated.MagActs.BoardsField] = BoardEntries(c, slots);
                SetMag(MagHome(c, claim: true), f);
                c.MagDue = false;
                Log.Info("MongoDB has " + c.Name + "'s mag again");
                return true;
            }
            catch (Exception e) { Log.Warn("MongoDB can't be asked for " + c.Name + "'s mag, their save has it: " + e.Message); return false; }
        }

        /// <summary>Whether goods and Meseta may go in and out of this mag now: not while a change of its shop is still unanswered (Character.ShopTry), which holds some of them.</summary>
        public bool MagSettled(Character c) { lock (gate) return c.ShopTry == null || mags == null || MagCaughtUp(c); }

        /// <summary>What a save in MongoDB holds of a mag whose own document is behind (MagDue): the copies that otherwise only the json file has.</summary>
        sealed class LateMag { public List<BagItem> Stored; public long Meseta; public string[] Boards, Jobs, Paid; public int[] Used; }
        static string MagLate(Character c) => !c.MagDue ? "" : Serializer().Serialize(new LateMag { Stored = c.MagStored, Meseta = c.MagMeseta, Boards = c.MagBoards, Jobs = c.MagBoardJobs, Paid = c.MagBoardPaid, Used = c.MagBoardsUsed });
        static void TakeLateMag(Character c, Dictionary<string, object> f, string late)
        {
            if (late.Length == 0) return;
            var m = Serializer().Deserialize<LateMag>(late);
            c.MagStored = m.Stored; c.MagMeseta = m.Meseta; c.MagBoards = m.Boards; c.MagBoardJobs = m.Jobs; c.MagBoardPaid = m.Paid ?? new string[Generated.MagActs.BoardSlots]; c.MagBoardsUsed = m.Used;
            c.MagForm = (int)Num(f, "magForm");
            c.MagStats = f.TryGetValue("magStats", out var v) && v is List<object> l ? l.Select(x => Convert.ToInt32(x)).ToList() : new List<int>();
            c.MagDue = true;
        }

        /// <summary>The mag's storage changed: the character's copy, and the mag document's storage list written whole, in order (its Meseta and stats stay).</summary>
        public void SaveMagItems(Character c, List<BagItem> stored)
        {
            c.MagStored = stored;
            lock (gate)
            {
                if (mags == null || c.Name.Length == 0) return;
                if (c.MagDue) { MagCaughtUp(c); return; }
                try { SetMag(MagHome(c, claim: true), new Dictionary<string, object> { { Generated.MagActs.StorageField, stored.Select(it => (object)StoredEntry(it)).ToList() } }); }
                catch (Exception e) { c.MagDue = true; Log.Warn("MongoDB write failed, " + c.Name + "'s mag storage is kept in their save only: " + e.Message); }
            }
        }

        /// <summary>
        /// Moves the mag databases of 0.6.205-0.6.211 into the one mags' database, once, at start: each "<mongo_db>-Mag-<name>" (Storage, Meseta, Status)
        /// becomes the mag document of the collection <name>, "<mongo_db>-Mag-Feeds" / Feeds becomes _Feeds, and "<mongo_db>-Mag-Storage" (0.6.205, a
        /// collection per character) gives its items. Nothing already in the new place is written over. Each old database is saved as JSON in the data
        /// folder's mag-backups first and dropped only after its backup is written and its contents are in.
        /// </summary>
        void MoveOldMags(string mongoDb)
        {
            string oldPrefix = mongoDb + Generated.MagActs.OldDatabase, oldFeeds = mongoDb + Generated.MagActs.OldFeedsDatabase, oldShared = mongoDb + Generated.MagActs.OldSharedDatabase;
            List<string> old;
            try { old = mags.DatabaseNames().Where(n => n.StartsWith(oldPrefix, StringComparison.Ordinal) && n != magsDatabase).ToList(); }
            catch (Exception e) { Log.Warn("mags: couldn't list MongoDB's databases, old mag databases not moved: " + e.Message); return; }
            foreach (var db in old)
            {
                try
                {
                    var all = mags.CollectionNames(db).ToDictionary(x => x, x => mags.All(x, db));
                    string backups = Path.Combine(dataDir, "mag-backups");
                    Directory.CreateDirectory(backups);
                    File.WriteAllText(Path.Combine(backups, db + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json"),
                        new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(all));
                    int items = 0;
                    if (db == oldFeeds)
                    {
                        if (mags.All(Generated.MagActs.FeedsCollection, magsDatabase).Count == 0)
                            foreach (var d in all.Values.SelectMany(x => x)) { mags.Replace(Generated.MagActs.FeedsCollection, Str(d, "_id"), d, magsDatabase); items++; }
                        Log.Info("mags: moved the feed table (" + items + " rows) from " + db + " to " + magsDatabase + " / " + Generated.MagActs.FeedsCollection);
                    }
                    else if (db == oldShared)
                    {
                        foreach (var kv in all) items += MoveStoredItems(kv.Value, kv.Key);
                        Log.Info("mags: moved " + items + " stored item(s) of " + all.Count + " player(s) from " + db + " to " + magsDatabase);
                    }
                    else
                    {
                        string name = db.Substring(oldPrefix.Length);
                        if (all.TryGetValue("Storage", out var stored)) items = MoveStoredItems(stored, name);
                        var mine = MagDoc(name);
                        var status = all.TryGetValue("Status", out var st) ? st.FirstOrDefault(x => Str(x, "_id") == "mag") : null;
                        var meseta = all.TryGetValue("Meseta", out var ms) ? ms.FirstOrDefault(x => Str(x, "_id") == "meseta") : null;
                        var set = new Dictionary<string, object>();
                        if (status != null && (mine == null || !mine.ContainsKey("stat1")))
                            foreach (var kv in MagStatusFields((int)Number(status, "level"), (int)Number(status, "form"), Enumerable.Range(1, 5).Select(i => (int)Number(status, "stat" + i)).ToList())) set[kv.Key] = kv.Value;
                        if (meseta != null && (mine == null || !mine.ContainsKey(Generated.MagActs.MesetaField))) set[Generated.MagActs.MesetaField] = (long)Number(meseta, "amount");
                        if (set.Count > 0) SetMag(name, set);
                        Log.Info("mags: moved " + db + " to " + magsDatabase + " / " + MagCollection(name) + " (" + items + " stored item(s)"
                            + (set.ContainsKey(Generated.MagActs.MesetaField) ? ", " + set[Generated.MagActs.MesetaField] + " Meseta" : "") + (set.ContainsKey("stat1") ? ", its level and stats" : "") + ")");
                    }
                    mags.DropDatabase(db);
                }
                catch (Exception e) { Log.Warn("mags: " + db + " was not moved (it stays as it is): " + e.Message); }
            }
        }

        /// <summary>Old stored-item documents (one an item, with "order") into a player's mag document's storage list, when it has none yet. How many went in.</summary>
        int MoveStoredItems(List<Dictionary<string, object>> docs, string characterName)
        {
            if (docs.Count == 0) return 0;
            var mine = MagDoc(characterName);
            if (mine != null && mine.TryGetValue(Generated.MagActs.StorageField, out var v) && v is List<object> l && l.Count > 0) return 0;
            var list = docs.OrderBy(d => Number(d, "order"))
                .Select(d => (object)d.Where(kv => kv.Key != "_id" && kv.Key != "order").ToDictionary(kv => kv.Key, kv => kv.Value)).ToList();
            SetMag(characterName, new Dictionary<string, object> { { Generated.MagActs.StorageField, list } });
            return list.Count;
        }

        /// <summary>
        /// Each class's starting items are a collection of their own in the classes' database ("PSU-Classes" / "Hunter"), as requested
        /// (2026-11-10): one document an item (name, count, order, item code) or a learned art (name, order, art code). The first time, a class's
        /// list comes from the sheet (class_picks); after that the database is the host's to change (add, remove or swap rows).
        /// </summary>
        void SeedClassItems()
        {
            foreach (var pick in Zones.ClassPicks.Where(p => p.FirstPick))
            {
                if (classes.All(pick.Name).Count > 0) continue;
                var rows = new List<object>();
                for (int i = 0; i < pick.Items.Length; i++)
                    rows.Add(new Dictionary<string, object> { { "_id", pick.Id + "-" + (rows.Count + 1) }, { "name", pick.ItemNames[i] }, { "count", pick.Counts[i] }, { "order", rows.Count + 1 },
                        { "item", pick.Items[i].ToString("x8") } });
                foreach (var art in pick.Arts)
                    rows.Add(new Dictionary<string, object> { { "_id", pick.Id + "-" + (rows.Count + 1) }, { "name", BagFile.ArtOf(art)?.Name ?? "" }, { "order", rows.Count + 1 }, { "art", art.ToString("x8") } });
                if (rows.Count == 0) continue;
                classes.Insert(pick.Name, rows);
                Log.Info("classes: wrote " + rows.Count + " starting items to " + pick.Name);
            }
        }

        /// <summary>
        /// A class with what it starts with: the database's list in its order, or the sheet's without one. A document with a name alone is
        /// looked up in the item catalog, then in the arts; one that names nothing the game has is left out and logged.
        /// </summary>
        public Zones.ClassPick ClassStart(Zones.ClassPick pick)
        {
            List<Dictionary<string, object>> docs = null;
            lock (gate)
            {
                if (classes != null)
                {
                    try { docs = classes.All(pick.Name); }
                    catch (Exception e) { Log.Warn("MongoDB read failed, using the built-in starting items: " + e.Message); }
                }
            }
            if (docs == null || docs.Count == 0) return pick;
            var items = new List<uint>();
            var names = new List<string>();
            var counts = new List<int>();
            var arts = new List<uint>();
            foreach (var d in docs.OrderBy(d => Number(d, "order")))
            {
                string name = Str(d, "name").Trim();
                uint code = Code(Str(d, "item")), artCode = Code(Str(d, "art"));
                // the name is what a host edits, so it wins over a code left from before; the code picks among same-named items, or stands alone
                var named = name == "" ? null : Shops.Catalog.Where(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
                var namedArt = name == "" ? null : Zones.PhotonArts.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
                // a document with an art code is a learned art (a technic shares its name with its disk); a name alone is an item first
                var item = artCode != 0 ? null : named != null && named.Count > 0 ? named.FirstOrDefault(c => c.Code == code) ?? named[0]
                    : namedArt != null ? null : Shops.Catalog.FirstOrDefault(c => code != 0 && c.Code == code);
                var art = item != null ? null : namedArt ?? (artCode != 0 ? BagFile.ArtOf(artCode) : null);
                if (item != null)
                {
                    items.Add(item.Code);
                    names.Add(item.Name);
                    counts.Add(Math.Max(1, (int)Number(d, "count")));
                }
                else if (art != null) arts.Add(art.Code);
                else Log.Warn("classes: " + pick.Name + " has a starting item the game doesn't have, left out: " + (name != "" ? name : Str(d, "item") + Str(d, "art")));
            }
            BagFile.Starts(items);
            if (items.SequenceEqual(pick.Items) && counts.SequenceEqual(pick.Counts) && arts.SequenceEqual(pick.Arts)) return pick;
            var given = names.Select((n, i) => n + (counts[i] > 1 ? " x" + counts[i] : "")).Concat(arts.Select(a => BagFile.ArtOf(a).Name)).ToList();
            return new Zones.ClassPick { Id = pick.Id, Name = pick.Name, Text = pick.Text, Job = pick.Job, Quest = pick.Quest, StartsWith = StartsWith(given),
                Items = items.ToArray(), ItemNames = names.ToArray(), Counts = counts.ToArray(), Arts = arts.ToArray() };
        }

        /// <summary>A document's number, 0 when it is missing or not a number (a host may type anything there).</summary>
        static double Number(Dictionary<string, object> d, string k)
        {
            return double.TryParse(Str(d, k), out double n) ? n : 0;
        }

        /// <summary>An item or art code as the database holds it: eight hex digits, 0 when it is empty or not one.</summary>
        static uint Code(string hex)
        {
            return uint.TryParse(hex.Trim(), System.Globalization.NumberStyles.HexNumber, null, out uint code) ? code : 0;
        }

        /// <summary>The Type Counter's 'Starts with' text, cut into lines as the sheet's are.</summary>
        static string StartsWith(List<string> given)
        {
            const int Width = 20;
            var lines = new List<string> { "Starts with:" };
            for (int i = 0; i < given.Count; i++)
            {
                string word = given[i] + (i < given.Count - 1 ? "," : "");
                if (lines[lines.Count - 1].Length + 1 + word.Length > Width) lines.Add(word);
                else lines[lines.Count - 1] += " " + word;
            }
            return string.Join("\n", lines);
        }

        const string ShopsDatabase = "-Shops";
        static string ShopItemsOf(string city) { return city + ".ShopItems"; }         // before 0.6.49: every counter of a city in one list
        static string ShopListOf(Shops.Row counter) { return counter.City + " - " + counter.Name; }

        /// <summary>
        /// Each counter's items are a collection of their own in the shops' database ("PSU-Shops" / "Parum - GRM Weapons"), as requested
        /// (2026-11-07) so each counter reads like a folder. The first time, a counter's list comes from the old one-list-per-city collection
        /// (keeping any prices changed there) or the sheet; after that the database is the host's to change (add, remove or re-price rows).
        /// The old list goes once every counter has its own.
        /// </summary>
        void SeedShopItems()
        {
            var old = new Dictionary<string, List<Dictionary<string, object>>>();
            foreach (var city in Shops.Rows.Select(r => r.City).Distinct()) old[city] = mongo.All(ShopItemsOf(city));
            var stocked = mongo.All("ShopStock");
            foreach (var counter in Shops.Rows)
            {
                string list = ShopListOf(counter);
                var have = shops.All(list);
                var stock = Shops.Items.Where(i => i.Counter == counter.Id).ToList();
                if (stock.Count > 0)
                {
                    // Lists were written once, so items added to the sheet later never reached a host's shops (36 lists were short in 0.6.377). Each item is
                    // offered to a list once, and which ones were is kept (PSU / ShopStock): a row the host then takes out or re-prices stays so. Added 2026-12-23.
                    var offered = new HashSet<string>(Str(stocked.FirstOrDefault(d => Str(d, "_id") == list) ?? new Dictionary<string, object>(), "items").Split(' '));
                    var fresh = stock.Where(i => !offered.Contains(i.Code.ToString("x8"))).ToList();
                    if (fresh.Count > 0)
                    {
                        var more = have.Count == 0 ? new List<Shops.Item>() : fresh.Where(i => !have.Any(d => Code(Str(d, "item")) == i.Code)).ToList();
                        if (more.Count > 0)
                        {
                            shops.Insert(list, more.OrderBy(i => i.Order).Select(i => (object)ToDocument(i)).ToList());
                            Log.Info("shops: added " + more.Count + " new items to " + list);
                            have = shops.All(list);
                        }
                        offered.UnionWith(fresh.Select(i => i.Code.ToString("x8")));
                        var doc = new Dictionary<string, object> { { "_id", list }, { "items", string.Join(" ", offered.Where(c => c.Length > 0).OrderBy(c => c)) }, { "howTo", "Which items the server already put on this shop's list once. Take an item off the shop's own list in the shops' database and it stays off; take it out of here too and the server offers it again." } };
                        mongo.Replace("ShopStock", list, doc);
                        stocked.RemoveAll(d => Str(d, "_id") == list); stocked.Add(doc);
                    }
                }
                if (have.Count > 0)
                {
                    var add = Shops.Items.Where(i => i.Counter == counter.Id && Shops.AddToExisting.Contains(i.Id) && !have.Any(d => Code(Str(d, "item")) == i.Code)).ToList();
                    if (add.Count > 0)
                    {
                        shops.Insert(list, add.Select(i => (object)ToDocument(i)).ToList());
                        Log.Info("shops: added " + string.Join(", ", add.Select(i => i.Name)) + " to " + list + " (shop_items.json add_to_existing)");
                    }
                    continue;
                }
                var before = old[counter.City].Where(d => Str(d, "counter") == counter.Id).Select(d => FromShopDocument(d, counter.Id)).ToList();
                var rows = before.Count > 0 ? before : Shops.Items.Where(i => i.Counter == counter.Id).ToList();
                if (rows.Count == 0) continue;
                shops.Insert(list, rows.OrderBy(i => i.Order).Select(i => (object)ToDocument(i)).ToList());
                Log.Info("shops: wrote " + rows.Count + " items to " + list + (before.Count > 0 ? " (from " + ShopItemsOf(counter.City) + ")" : ""));
            }
            foreach (var city in old.Where(c => c.Value.Count > 0).Select(c => c.Key))
            {
                if (Shops.Rows.Where(r => r.City == city).Any(r => shops.All(ShopListOf(r)).Count == 0)) continue;
                mongo.DropCollection(ShopItemsOf(city));
                Log.Info("shops: " + ShopItemsOf(city) + " removed, each counter has its own list in " + "the shops' database");
            }
        }

        const string ShopCountersList = "Shop Counters";     // in the shops' database, one row a clerk (creator 2026-11-11)
        const string ShopCountersHowTo = "One row a shop clerk. model: a number from dev/NPCs.json; it is the clerk's look (cap, hair and outfit say how it looks; shopMoves true ones have the clerk animations; the GRM clerks with blue hats are 80 and 81). Clerks may share a model: a shared one's counter keeps its own camera. x, y, z: where the clerk stands; facing: the way they face, in degrees (0 faces the shop's door, 90 a quarter turn). The counter in front moves and turns with the clerk. greeting: which of the game's 10 greetings (0-9). It shows the next time someone enters the place. place and modelFile are only a reminder (the server fills modelFile in from model).";

        /// <summary>Each shop clerk's row in "Shop Counters", from the sheet, the first time; after that the host's to change. Rows only add, never overwrite.</summary>
        void SeedShopCounters()
        {
            var docs = shops.All(ShopCountersList);
            var have = new HashSet<string>(docs.Select(d => Str(d, "_id")));
            foreach (var d in docs)     // only the reminders: the host's cells stay
            {
                string file = d.TryGetValue("model", out var v) && v != null && double.TryParse(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double n) ? NpcModelFile((int)n) : "";
                if (Str(d, "howTo") != ShopCountersHowTo || Str(d, "modelFile") != file)
                    shops.Set(ShopCountersList, Str(d, "_id"), new Dictionary<string, object> { { "howTo", ShopCountersHowTo }, { "modelFile", file } });
            }
            var add = Shops.Rows.Where(r => !have.Contains(r.Id) && !LobbyEdits.Made(r.Id)).Select(r => (object)ShopCounterDocument(r)).ToList();
            if (add.Count == 0) return;
            shops.Insert(ShopCountersList, add);
            Log.Info("shop counters: wrote " + add.Count + " clerks to " + ShopCountersList);
        }

        static Dictionary<string, object> ShopCounterDocument(Shops.Row r)
        {
            var place = Zones.Maps.FirstOrDefault(z => z.Id == r.Place);
            return new Dictionary<string, object> {
                { "_id", r.Id }, { "name", r.Name }, { "place", r.City + " - " + (place?.Name ?? r.Place) }, { "model", r.Model }, { "modelFile", NpcModelFile(r.Model) },
                { "x", (double)r.X }, { "y", (double)r.Y }, { "z", (double)r.Z }, { "facing", (double)r.Ry }, { "greeting", r.Clerk }, { "howTo", ShopCountersHowTo } };
        }

        static string NpcModelFile(int model) { return Shops.NpcModels.FirstOrDefault(n => n.Model == model)?.File ?? ""; }

        /// <summary>
        /// One place's clerks as the database has them: its model, where it stands and faces, its greeting. The counter in front keeps its spot
        /// relative to the clerk (turned with it), so the shop camera, which is in the clerk's own space, still frames them. A cell that isn't
        /// a model the game has, a real number or a greeting 0-9 keeps the sheet's, with a note in the log.
        /// </summary>
        List<Shops.Row> ShopCountersAt(string place)
        {
            var rows = Shops.Rows.Where(r => r.Place == place).ToList();
            if (rows.Count == 0 || shops == null) return rows;
            List<Dictionary<string, object>> docs;
            try { lock (gate) docs = Remembered(shops, "shops", ShopCountersList); }     // every visit to a place with clerks: kept db-remember seconds
            catch (Exception e) { Log.Warn("MongoDB read failed, shop clerks from the sheet: " + e.Message); return rows; }
            return rows.Select(r =>
            {
                var d = docs.FirstOrDefault(x => Str(x, "_id") == r.Id);
                if (d == null) return r;
                double Cell(string key, double sheet, double limit)
                {
                    try
                    {
                        if (!d.TryGetValue(key, out var v) || v == null) return sheet;
                        double n = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture);
                        if (!double.IsNaN(n) && Math.Abs(n) <= limit) return n;
                    }
                    catch (Exception) { }
                    Log.Warn("shop counters: " + r.Name + " " + key + " is not a number up to " + limit + "; using " + sheet);
                    return sheet;
                }
                int model = (int)Cell("model", r.Model, 0xFFFF);
                if (!Shops.NpcModels.Any(n => n.Model == model)) { Log.Warn("shop counters: " + r.Name + " model " + model + " is not in dev/NPCs.json; using " + r.Model); model = r.Model; }
                int greeting = (int)Cell("greeting", r.Clerk, 9);
                if (greeting < 0) greeting = r.Clerk;
                float x = (float)Cell("x", r.X, 100000), y = (float)Cell("y", r.Y, 100000), z = (float)Cell("z", r.Z, 100000), facing = (float)Cell("facing", r.Ry, 100000);
                double turn = (facing - r.Ry) * Math.PI / 180, dx = r.AtX - r.X, dz = r.AtZ - r.Z;
                return new Shops.Row {
                    Id = r.Id, Place = r.Place, City = r.City, Name = r.Name, Shop = r.Shop, Category = r.Category, Menu = r.Menu, Clerk = greeting, Npc = model, Model = model,
                    X = x, Y = y, Z = z, Ry = facing, Radius = r.Radius, Camera = r.Camera, Window = r.Window, Title = r.Title,
                    AtX = x + (float)(dx * Math.Cos(turn) + dz * Math.Sin(turn)), AtY = y + (r.AtY - r.Y), AtZ = z + (float)(-dx * Math.Sin(turn) + dz * Math.Cos(turn)) };
            }).ToList();
        }

        /// <summary>dev/NPCs.json: every NPC model the game has, what it looks like by its file name, and which shop clerks wear it now.</summary>
        void WriteNpcs(string devDir)
        {
            var usedBy = new Dictionary<int, List<string>>();
            foreach (var place in Shops.Rows.Select(r => r.Place).Distinct())
                foreach (var r in ZoneFiles.ShopsAt(place))
                {
                    if (!usedBy.TryGetValue(r.Model, out var l)) usedBy[r.Model] = l = new List<string>();
                    l.Add("Shop clerk: " + r.City + " - " + r.Name + (shops != null ? " (MongoDB " + ShopCountersList + ")" : ""));
                }
            Directory.CreateDirectory(devDir);
            var all = new List<string>();
            int files = 0;
            // A folder per sex, a json per race in it (creator 2026-11-11: sorted like the items), and dev/NPCs.json with every model.
            foreach (var sex in Shops.NpcModels.GroupBy(n => NpcFolder(n.Sex)))
            {
                Directory.CreateDirectory(Path.Combine(devDir, NpcsFolder, sex.Key));
                foreach (var race in sex.GroupBy(n => NpcType(n.Race)))
                {
                    var rows = race.Select(n => NpcJson(n, sex.Key, race.Key, usedBy)).ToList();
                    all.AddRange(rows);
                    File.WriteAllText(Path.Combine(devDir, NpcsFolder, sex.Key, FileName(race.Key) + ".json"), JsonList(rows));
                    files++;
                }
            }
            File.WriteAllText(Path.Combine(devDir, NpcsFile), JsonList(all));
            Log.Info("npcs: " + all.Count + " NPC models in " + Path.Combine(devDir, NpcsFile) + " and " + files + " files of " + Path.Combine(devDir, NpcsFolder));
        }

        /// <summary>
        /// dev/Maps.json, for the Map Viewer beside it (added 2026-11-11): each map file the server uses, the places that load it (name, kind,
        /// where players appear and face) and the missions whose blocks it is. Maps no place uses yet are left to the viewer, which lists every file.
        /// </summary>
        void WriteMaps(string devDir)
        {
            Directory.CreateDirectory(devDir);
            var list = new List<string>();
            foreach (var file in Zones.Maps.Where(z => !string.IsNullOrEmpty(z.File)).GroupBy(z => z.File))
            {
                var places = file.Select(z => (object)new Dictionary<string, object> { { "place", z.Id }, { "name", z.Name }, { "kind", z.Kind },
                    { "spawn", new[] { z.X, z.Y, z.Z } }, { "facing", z.Dir } }).ToList();
                var missions = new List<string>();
                foreach (var z in file.Where(z => z.Kind == ZoneFiles.MissionKind))
                    foreach (var g in Counters.Missions.Where(m => ZoneFiles.MapsOf(m.Quest).Any(x => x.Id == z.Id)).GroupBy(m => m.Group))
                        missions.Add(g.Key + " block " + (z.Zone + 1) + " (" + string.Join(", ", g.Select(m => m.Rank).Distinct()) + ")");
                var fields = new List<KeyValuePair<string, object>> {
                    new KeyValuePair<string, object>("file", file.Key), new KeyValuePair<string, object>("places", places),
                    new KeyValuePair<string, object>("missions", missions) };
                list.Add("  {\n" + string.Join(",\n", fields.Select(f => "    " + json.Serialize(f.Key) + ": " + json.Serialize(f.Value))) + "\n  }");
            }
            File.WriteAllText(Path.Combine(devDir, MapsFile), JsonList(list));
            Log.Info("maps: " + list.Count + " map files in " + Path.Combine(devDir, MapsFile));
        }

        /// <summary>
        /// dev/Missions.json, for the Mission Importer: the enemies a mission can use, the lobbies a mission can start from and end in, the mission
        /// counters, and every mission the server plays (the sheets' and the imported ones) with its blocks, enemy groups, boxes and doors.
        /// </summary>
        void WriteMissionsGuide(string devDir)
        {
            Directory.CreateDirectory(devDir);
            object P(float x, float y, float z) => new[] { Math.Round(x, 1), Math.Round(y, 1), Math.Round(z, 1) };
            var doc = new Dictionary<string, object>
            {
                { "about", "Written by the server at each start for the Level Editor. Missions you import are in MongoDB's " + "<mongo_db>" + ImportedMissions.Database + " database." },
                { "enemies", Zones.Enemies.Select(e => new Dictionary<string, object> { { "id", e.Id }, { "name", e.Name }, { "row", e.Row } }).ToList() },
                { "lobbies", Zones.Maps.Where(m => m.Kind == "lobby").Select(m => new Dictionary<string, object> { { "id", m.Id }, { "name", m.Title }, { "file", m.File }, { "spawn", P(m.X, m.Y, m.Z) }, { "facing", m.Dir } }).ToList() },
                // the Lobby editor's starting point: the sheets' own counters and shop clerks as they were (what Restore puts back), the lobbies' places
                { "lobbyCounters", LobbyEdits.SheetCounters.Select(c => new Dictionary<string, object> { { "id", c.Door.Id }, { "place", c.Door.Place }, { "number", c.Door.Counter },
                    { "at", P(c.Door.X, c.Door.Y, c.Door.Z) }, { "facing", c.Door.Ry }, { "name", c.Row.Name }, { "text", c.Row.Text }, { "city", c.Row.City }, { "background", c.Row.Background },
                    { "missionsFrom", c.Row.MissionsFrom } }).ToList() },
                { "lobbyClerks", LobbyEdits.SheetClerks.Select(r => new Dictionary<string, object> { { "id", r.Id }, { "place", r.Place }, { "name", r.Name }, { "model", r.Model },
                    { "at", P(r.X, r.Y, r.Z) }, { "facing", r.Ry }, { "greeting", r.Clerk } }).ToList() },
                { "counters", Counters.Rows.Where(c => c.List == "missions").Select(c => new Dictionary<string, object> { { "number", c.Number }, { "city", c.City }, { "name", c.Name.Replace("\n", " ") },
                    { "place", CounterFiles.DoorOf(c.Number)?.Place ?? "" } }).ToList() },
                { "imported", ImportedMissions.Loaded.ToList() },
                { "missions", Counters.Missions.GroupBy(m => m.Group).Select(g =>
                    {
                        var c = g.OrderBy(m => m.Quest).First();
                        var maps = ZoneFiles.MapsOf(c.Quest);
                        List<Counters.Mission> live;                // the levels and rewards the counter really gives (the database's rows), so a save over the mission keeps them
                        try { live = Missions(c.City); } catch { live = new List<Counters.Mission>(); }
                        Counters.Mission Live(Counters.Mission m)
                        {
                            var l = live.FirstOrDefault(x => x.Id == m.Id);
                            if (l == null) return m;
                            l.HpPercent = m.HpPercent; l.DamagePercent = m.DamagePercent; l.ExpPercent = m.ExpPercent;        // what the server plays (the sheet's, or the importer's)
                            return l;
                        }
                        List<Dictionary<string, object>> rows;      // the tracks the counter's C rank really plays (its row's music in the database)
                        try { lock (gate) rows = mongo != null ? mongo.All(MissionsOf(c.City)) : new List<Dictionary<string, object>>(); } catch { rows = new List<Dictionary<string, object>>(); }
                        var cDoc = rows.FirstOrDefault(d => Text(d, "_id") == c.Id);
                        int Track(Zones.Map z)
                        {
                            var row = cDoc != null && cDoc.TryGetValue("music", out var mv) && mv is List<object> l ? l.OfType<Dictionary<string, object>>().FirstOrDefault(b => Text(b, "place") == z.Id) : null;
                            return row != null && row.ContainsKey("track") ? Number(row, "track", z.Music) : z.Music;
                        }
                        var places = new HashSet<string>(maps.Select(m => m.Id));
                        return new Dictionary<string, object>
                        {
                            { "name", g.Key }, { "city", c.City }, { "counter", c.Counter }, { "quest", c.Quest }, { "location", c.Location }, { "orders", c.Orders }, { "clearText", c.ClearText },
                            { "imported", ImportedMissions.Loaded.Contains(g.Key) }, { "changed", ImportedMissions.Replaced.Contains(g.Key) },
                            { "ranks", g.OrderBy(m => m.Quest).Select(Live).Select(m => new Dictionary<string, object> { { "rank", m.Rank }, { "quest", m.Quest }, { "title", m.Title }, { "requiredLevel", m.RequiredLevel }, { "enemyLevel", m.EnemyLevel },
                                { "reward", m.Reward }, { "partyMin", m.PartyMin }, { "partyMax", m.PartyMax }, { "hpPercent", m.HpPercent }, { "damagePercent", m.DamagePercent }, { "expPercent", m.ExpPercent } }).ToList() },
                            { "blocks", maps.Select(m => new Dictionary<string, object> { { "place", m.Id }, { "map", m.File }, { "title", m.Title }, { "spawn", P(m.X, m.Y, m.Z) }, { "facing", m.Dir }, { "music", Track(m) },
                                { "quest", m.Quest }, { "zone", m.Zone }, { "area", m.Area }, { "mapId", m.MapId }, { "boss", Zones.Bosses.Any(b => b.Place == m.Id) } }).ToList() },
                            { "enemies", Zones.Spawns.Where(s => places.Contains(s.Place)).Select(s => new Dictionary<string, object> { { "id", s.Id }, { "place", s.Place }, { "group", s.Group }, { "at", P(s.X, s.Y, s.Z) },
                                { "facing", s.Ry }, { "wake", s.Trigger }, { "walk", s.Roam }, { "sequencing", ImportedMissions.Sequenced.Contains(s.Id) }, { "waveSequencing", ImportedMissions.WaveSequenced.Contains(s.Id) },
                                { "waves", s.Waves.Select(w => new Dictionary<string, object> { { "formation", w.Formation }, { "delay", w.Delay },
                                    { "enemies", w.Enemies.Select(SpawnFields.Row).ToList() } }).ToList() } }).ToList() },
                            { "boxes", maps.SelectMany(m => ZoneFiles.BoxesAt(m.Id)).Select(b => new Dictionary<string, object> { { "id", b.Id }, { "place", b.Place }, { "at", P(b.X, b.Y, b.Z) }, { "facing", b.Ry },
                                { "model", b.Model }, { "hits", b.Hits }, { "dropTable", b.Table }, { "dropType", b.Type }, { "slot", b.Slot }, { "showFlag", b.ShowFlag } }).ToList() },
                            { "doors", Zones.BlockDoors.Where(d => places.Contains(d.Place)).Select(d => new Dictionary<string, object> { { "id", d.Id }, { "place", d.Place },
                                    { "kind", d.Ends == "finish" ? "end" : d.Ends == "cancel" ? "start" : d.Number == 1 ? "next" : "back" }, { "at", P(d.X, d.Y, d.Z) }, { "facing", d.Ry }, { "to", d.To },
                                    { "arrive", P(d.ArriveX, d.ArriveY, d.ArriveZ) }, { "arriveFacing", d.ArriveDir }, { "entry", d.Entry }, { "ends", d.Ends } })

                                .Concat(Zones.MapDoors.Where(d => places.Contains(d.Place)).Select(d => new Dictionary<string, object> { { "id", d.Id }, { "place", d.Place }, { "kind", "door" },
                                    { "at", P(d.X, d.Y, d.Z) }, { "facing", d.Ry }, { "model", d.Model }, { "key", ImportedMissions.EditorNumber(d) } }))
                                .Concat(Zones.Teleporters.Where(d => places.Contains(d.Place)).Select(d => new Dictionary<string, object> { { "id", d.Id }, { "place", d.Place }, { "kind", "warp" },
                                    { "at", P(d.X, d.Y, d.Z) }, { "facing", d.Ry }, { "arrive", P(d.ToX, d.ToY, d.ToZ) }, { "arriveFacing", d.ToDir }, { "radius", d.Radius } })).ToList() },
                            { "keys", Zones.Keys.Where(k => places.Contains(k.Place)).Select(k => new Dictionary<string, object> { { "id", k.Id }, { "place", k.Place }, { "kind", ImportedMissions.EditorNumber(k) }, { "gameKind", k.Kind }, { "piece", k.Piece }, { "showFlag", k.ShowFlag },
                                { "at", P(k.X, k.Y, k.Z) }, { "after", k.After ?? "" }, { "box", ImportedMissions.KeyBoxes.TryGetValue(k.Id, out var kb) ? kb : "" }, { "reach", k.Reach }, { "openReach", k.OpenReach } }).ToList() },
                            { "fences", Zones.Fences.Where(f => places.Contains(f.Place)).Select(f => new Dictionary<string, object> { { "id", f.Id }, { "place", f.Place }, { "at", P(f.AX, f.AY, f.AZ) },
                                { "end", P(f.BX, f.BY, f.BZ) }, { "model", f.Model }, { "wall", f.Wall }, { "key", ImportedMissions.EditorNumber(f) }, { "reach", f.Reach },
                                { "terminal", P(f.TX, f.TY, f.TZ) }, { "terminalFacing", f.TRy }, { "terminalModel", f.TerminalModel } }).ToList() },
                            { "rewards", Loot.RewardRows().Where(r => r.Mission == ImportedMissions.Slug(g.Key)).Select(r => new Dictionary<string, object> { { "rank", r.Rank }, { "item", r.Code.ToString("x8") }, { "name", r.Name } }).ToList() },
                        };
                    }).ToList() },
            };
            File.WriteAllText(Path.Combine(devDir, "Missions.json"), new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(doc));
            Log.Info("missions: " + Counters.Missions.Select(m => m.Group).Distinct().Count() + " missions (" + ImportedMissions.Loaded.Count + " imported) in " + Path.Combine(devDir, "Missions.json"));
        }

        const string NpcsFolder = "NPCs";

        static string NpcFolder(string sex) { return sex == "female" ? "Female" : sex == "male" ? "Male" : "Special"; }
        static string NpcType(string race) { return race == "human" ? "Human" : race == "newman" ? "Newman" : race == "beast" ? "Beast" : race == "CAST" ? "CAST" : race.Replace("special (", "Special ").TrimEnd(')'); }

        /// <summary>One NPC model as an indented json object: its number first (what a clerk's model takes), then how it looks and where it is used.</summary>
        string NpcJson(Shops.NpcModel n, string folder, string type, Dictionary<int, List<string>> usedBy)
        {
            var alike = Shops.NpcModels.Where(o => o.Look == n.Look && o.Model != n.Model).Select(o => o.Model).ToList();
            var fields = new List<KeyValuePair<string, object>> {
                new KeyValuePair<string, object>("model", n.Model), new KeyValuePair<string, object>("file", n.File),
                new KeyValuePair<string, object>("folder", folder), new KeyValuePair<string, object>("type", type),
                new KeyValuePair<string, object>("cap", n.Cap), new KeyValuePair<string, object>("hair", n.Hair), new KeyValuePair<string, object>("outfit", n.Outfit),
                new KeyValuePair<string, object>("shopMoves", n.ShopMoves), new KeyValuePair<string, object>("lookAlikes", alike),
                new KeyValuePair<string, object>("usedBy", usedBy.TryGetValue(n.Model, out var u) ? u : new List<string>()) };
            return "  {\n" + string.Join(",\n", fields.Select(f => "    " + json.Serialize(f.Key) + ": " + json.Serialize(f.Value))) + "\n  }";
        }

        /// <summary>What one counter sells, in its order: the database's, or the sheet's without one.</summary>
        public List<Shops.Item> ShopItems(Shops.Row counter)
        {
            var rows = Shops.Items.Where(i => i.Counter == counter.Id).ToList();
            lock (gate)
            {
                if (shops != null)
                {
                    try
                    {
                        var docs = Remembered(shops, "shops", ShopListOf(counter));     // every time a counter opens: kept db-remember seconds
                        if (docs.Count > 0) rows = docs.Select(d => FromShopDocument(d, counter.Id)).ToList();
                    }
                    catch (Exception e) { Log.Warn("MongoDB read failed, using the built-in shop items: " + e.Message); }
                }
            }
            BagFile.Sells(rows);
            rows.RemoveAll(i => UnusedWeapons.OffSale(i.Code));      // added 2026-12-26: sheets/unused_weapons.json on 0
            foreach (var i in rows) if (itemEdits.TryGetValue(i.Code, out var ed) && ed.Price != null) i.Price = ed.Price.Value;      // the Item Manager's price
            return rows.OrderBy(i => i.Order).ToList();
        }

        /// <summary>One item of a counter: its name and price first, as the host reads and changes them; order is its place in the list, item its code.</summary>
        static Dictionary<string, object> ToDocument(Shops.Item i)
        {
            return new Dictionary<string, object> {
                { "_id", i.Id }, { "name", i.Name }, { "price", i.Price }, { "order", i.Order }, { "item", i.Code.ToString("x8") } };
        }

        static Shops.Item FromShopDocument(Dictionary<string, object> d, string counter)
        {
            return new Shops.Item {
                Id = Str(d, "_id"), Counter = counter, Order = (int)Num(d, "order"), Code = Convert.ToUInt32(Str(d, "item"), 16), Name = Str(d, "name"), Price = (int)Num(d, "price") };
        }

        static Dictionary<string, object> ToDocument(Counters.Mission m)
        {
            return new Dictionary<string, object> {
                { "_id", m.Id }, { "city", m.City }, { "counter", m.Counter }, { "mission", m.Group }, { "rank", m.Rank }, { "order", m.Order }, { "questId", m.Quest }, { "title", m.Title },
                { "location", m.Location }, { "orders", m.Orders }, { "requiredLevel", m.RequiredLevel }, { "enemyLevel", m.EnemyLevel }, { "difficulty", m.Difficulty },
                { "partyMin", m.PartyMin }, { "partyMax", m.PartyMax }, { "reward", m.Reward }, { "enemyHpPercent", m.HpPercent }, { "enemyDamagePercent", m.DamagePercent }, { "enemyExpPercent", m.ExpPercent },
                { "music", MusicDocuments(m) }, { "musicHowTo", MusicHowTo } };
        }

        const string MusicHowTo = "Each block plays its track. Change track to a number from dev/Music.json (inGame true; 0 = no music); it plays from the next time the mission starts. name and file are only a reminder.";

        /// <summary>A mission's music, one row a block: the zones sheet's track until someone changes it here.</summary>
        static List<object> MusicDocuments(Counters.Mission m)
        {
            return ZoneFiles.MapsOf(m.Quest).Where(z => z.Kind == ZoneFiles.MissionKind).OrderBy(z => z.Zone).Select(z =>
            {
                var t = Zones.MusicTracks.FirstOrDefault(x => x.Track == z.Music);
                return (object)new Dictionary<string, object> { { "block", z.Zone + 1 }, { "place", z.Id }, { "placeName", z.Name }, { "track", Math.Max(0, z.Music) },
                    { "name", t?.Name ?? "no music" }, { "file", t?.File ?? "" } };
            }).ToList();
        }

        /// <summary>
        /// The track a mission's block plays, as its row in MongoDB says (added 2026-11-11: change the music sent for a mission there): 0 for none,
        /// -1 to use the zones sheet's (no database, no row, or a track the game's table doesn't have on the disc).
        /// </summary>
        public int MissionMusic(Counters.Mission m, Zones.Map map)
        {
            if (mongo == null) return -1;
            try
            {
                Dictionary<string, object> doc;
                lock (gate) doc = Remembered(mongo, "missions", MissionsOf(m.City)).FirstOrDefault(d => Text(d, "_id") == m.Id);
                if (doc == null || !doc.TryGetValue("music", out var v) || !(v is List<object> blocks)) return -1;
                var row = blocks.OfType<Dictionary<string, object>>().FirstOrDefault(b => Text(b, "place") == map.Id);
                if (row == null || !row.ContainsKey("track")) return -1;
                int track = Number(row, "track", -1);
                if (track == 0) { Log.Info(m.Title + " block " + (map.Zone + 1) + ": no music (MongoDB)"); return 0; }
                var known = Zones.MusicTracks.FirstOrDefault(x => x.Track == track);
                if (known == null || !Playable(known))
                {
                    Log.Warn(m.Title + " block " + (map.Zone + 1) + ": track " + track + (known == null ? " is not in the game's music table" : " (" + known.File + ") is not on the beta's disc or in its DATA") + "; playing the usual one");
                    return -1;
                }
                Log.Info(m.Title + " block " + (map.Zone + 1) + " music: track " + track + " (" + known.Name + ", " + known.File + ") from MongoDB");
                return track;
            }
            catch (Exception e) { Log.Warn("MongoDB read failed, mission music from the sheet: " + e.Message); return -1; }
        }

        static Counters.Mission FromMissionDocument(Dictionary<string, object> d)
        {
            return new Counters.Mission {
                Id = Str(d, "_id"), City = Str(d, "city"), Counter = (int)Num(d, "counter"), Group = Str(d, "mission"), Rank = Str(d, "rank"), Order = (int)Num(d, "order"), Quest = (int)Num(d, "questId"),
                Title = Str(d, "title"), Location = Str(d, "location"), Orders = Str(d, "orders"), RequiredLevel = (int)Num(d, "requiredLevel"), EnemyLevel = (int)Num(d, "enemyLevel"), Difficulty = (int)Num(d, "difficulty"),
                PartyMin = (int)Num(d, "partyMin"), PartyMax = (int)Num(d, "partyMax"), Reward = (int)Num(d, "reward"),
                HpPercent = (int)Num(d, "enemyHpPercent"), DamagePercent = (int)Num(d, "enemyDamagePercent"), ExpPercent = (int)Num(d, "enemyExpPercent") };
        }

        string PathFor(string xuid)
        {
            foreach (var ch in Path.GetInvalidFileNameChars()) xuid = xuid.Replace(ch, '_');
            return Path.Combine(dir, xuid + ".json");
        }

        /// <summary>Every account there is: MongoDB's, when on, and the json files'.</summary>
        public List<string> AccountIds()
        {
            var ids = new List<string>();
            if (mongo != null) ids.AddRange(mongo.All(mongo.Collection).Select(d => Str(d, "_id")).Where(x => x.Length > 0));
            if (Directory.Exists(dir)) ids.AddRange(Directory.GetFiles(dir, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)));
            return ids.Distinct().ToList();
        }

        /// <param name="playing">true: for the game itself. Only then is it the account's live object, and are its half done sales finished: a login alone may never be followed by a game, and the player may still be in one.</param>
        public Account LoadAccount(string xuid, bool playing = false)
        {
            lock (AccountLock(xuid)) { var a = LoadAccountNow(xuid); if (playing) FinishSales(a); return a; }      // room shop sales a stopped server left half done (RoomShops.cs, added 2026-12-25)
        }

        Account LoadAccountNow(string xuid)
        {
            Account a = Waiting(xuid);
            if (a == null)
            {
                Account fromDb = null, fromFile = null;
                lock (gate)
                {
                    if (mongo != null)
                    {
                        try
                        {
                            var d = mongo.FindById(xuid);
                            if (d != null) fromDb = FromDocument(d);
                        }
                        catch (Exception e) { Log.Warn("MongoDB read failed, using the json file: " + e.Message); }
                    }
                }
                var p = PathFor(xuid);
                if (File.Exists(p))
                {
                    try { fromFile = Serializer().Deserialize<Account>(File.ReadAllText(p)); }
                    catch (Exception e) { Log.Warn("account " + xuid + " unreadable" + (fromDb == null ? ", starting fresh: " : ": ") + e.Message); }
                }
                // MongoDB first, as before (the creator edits it); the json file only when it holds a later save MongoDB missed
                a = fromDb;
                if (fromFile != null && (a == null || fromFile.SaveNumber > a.SaveNumber))
                {
                    if (a != null) Log.Warn("MongoDB was missing a save of " + xuid + "; the server's json file had it");
                    a = fromFile;
                }
            }
            long deleted = AccountRemoval.DeletedAt(dataDir, xuid);     // the Player Account Manager's last deletion: copies made before it don't count
            NoteShops(a);
            a = NewerCopy(xuid, a, deleted);
            if (a == null) a = new Account { Xuid = xuid };
            a.Xuid = xuid;
            if (a.SaveNumber < deleted) a.SaveNumber = deleted;
            Stamp(a);
            TakeNewest(a);      // the shop as the server last wrote it, sales while they were away in it
            foreach (var character in a.Characters)
                if (BagFile.LinksByCode(character)) Log.Info(xuid + " " + character.Name + ": rod and wand technics now kept by art code (were art-list places)");      // added 2026-12-22
            Save(a);
            return a;
        }

        /// <summary>The launcher's simulated players (sheets/sim_players.json xuid): their missions keep no record, and their saves wait behind real players'.</summary>
        public static bool IsSim(string xuid) => xuid != null && xuid.StartsWith(Systems.SimXuidPrefix, StringComparison.OrdinalIgnoreCase);

        /// <summary>Writes one save to the json file and MongoDB (the background writer, Saves.cs). False when MongoDB turned it down.</summary>
        bool WriteNow(string xuid, string body)
        {
            body = NewestShops(xuid, body);
            WriteFile(PathFor(xuid), body);
            if (mongo == null) return true;
            try { var doc = ToDocument(Serializer().Deserialize<Account>(body)); lock (gate) mongo.Replace(xuid, doc); return true; }
            catch (Exception e) { NoteWriteFailed("MongoDB write failed, the json file has it: " + e.Message); return false; }
        }

        /// <summary>
        /// The account's json file, swapped in whole. Something else reading it at that moment (a virus scan, a backup, the test players) used to
        /// throw out of Save and end that player's connection (sixbot 2026-11-10); now it tries again for a moment, and at worst the save waits
        /// for the next one (MongoDB, when on, still has it). Replace instead of delete-then-move, so the file is never missing.
        /// </summary>
        static void WriteFile(string p, string body)
        {
            const int Tries = 10;
            for (int i = 1; i <= Tries; i++)
            {
                try
                {
                    File.WriteAllText(p + ".tmp", body);
                    if (File.Exists(p)) File.Replace(p + ".tmp", p, null); else File.Move(p + ".tmp", p);
                    return;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    if (i == Tries) { Log.Warn("could not write " + Path.GetFileName(p) + " after " + Tries + " tries (" + e.Message + "); the next save writes it"); return; }
                    System.Threading.Thread.Sleep(20);
                }
            }
        }

        static Dictionary<string, object> ToDocument(Account a)
        {
            var chars = new List<object>();
            foreach (var c in a.Characters)
            {
                var spots = new Dictionary<string, object>();
                foreach (var s in c.Spots)
                    spots[s.Key] = new Dictionary<string, object> { { "x", s.Value.X }, { "y", s.Value.Y }, { "z", s.Value.Z }, { "dir", s.Value.Dir } };
                chars.Add(new Dictionary<string, object> {
                    { "slot", c.Slot }, { "name", c.Name }, { "block", c.Block }, { "options", c.Options }, { "map", c.Map }, { "lastFieldMap", c.LastFieldMap }, { "roomId", c.RoomId }, { "magKey", c.MagKey }, { "roomAoti", c.RoomAoti }, { "roomShop", c.RoomShop }, { "shopInDb", c.ShopInDb }, { "roomLoads", c.RoomLoads }, { "shopGot", c.ShopGot.Select(v => (object)v).ToList() }, { "roomVisitors", VisitDocs(c.RoomVisitors) }, { "roomVisitorCount", c.RoomVisitorCount }, { "roomsVisited", VisitDocs(c.RoomsVisited) }, { "roomLock", c.RoomLock }, { "magLate", MagLate(c) }, { "magForm", c.MagForm }, { "magStats", c.MagStats.Select(v => (object)v).ToList() }, { "magName", c.MagName }, { "magText", c.MagText }, { "magSong", c.MagSong }, { "palette", c.Palette },
                    { "x", c.X }, { "y", c.Y }, { "z", c.Z }, { "dir", c.Dir }, { "spots", spots }, { "meseta", c.Meseta }, { "level", c.Level }, { "exp", c.Exp }, { "nextItem", c.NextItem }, { "created", c.Created },
                    { "classPoints", c.ClassPoints.Select(v => (object)v).ToList() }, { "restored", c.Restored.Select(v => (object)v).ToList() }, { "classPending", c.ClassPending },
                    { "typeBefore", c.TypeBefore }, { "heldBefore", (c.HeldBefore ?? new List<long>()).Select(v => (object)v).ToList() },      // Clad 6's own type (added 2026-12-26)
                    { "storyCards", c.StoryCards.Select(v => (object)v).ToList() },      // partner cards from the stories (added 2026-12-24)
                    { "roomGoods", (c.RoomGoods ?? new string[0]).Select(v => (object)(v ?? "")).ToList() },      // Your Room's goods slots (added 2026-12-22)
                    { "items", c.Items.Select(i => (object)new Dictionary<string, object> { { "id", i.Id }, { "code", i.Code }, { "count", i.Count }, { "type", i.Type }, { "equipped", i.Equipped }, { "ppUsed", i.PpUsed }, { "disc", i.Disc }, { "grind", i.Grind }, { "grindLimit", i.GrindLimit }, { "critAtp", i.CritAtp }, { "critElement", i.CritElement }, { "element", i.Element }, { "elementPercent", i.ElementPercent }, { "offPalette", i.OffPalette }, { "name", i.Name }, { "technics", i.Technics.Select(v => (object)v).ToList() }, { "details", BagFile.Describe(i, c) } }).ToList() },
                    { "arts", c.Arts.Select(x => (object)new Dictionary<string, object> { { "code", x.Code }, { "name", x.Name }, { "level", x.Level }, { "exp", x.Exp }, { "percent", BagFile.ArtPercent(c, x) } }).ToList() } });
            }
            return new Dictionary<string, object> {
                { "_id", a.Xuid }, { "gamertag", a.Gamertag }, { "lastLogin", a.LastLogin }, { "saveNumber", a.SaveNumber },
                { "volCoins", a.VolCoins }, { "coinsDay", a.CoinsDay ?? "" }, { "discCodes", (a.DiscCodes ?? new List<int>()).ToArray().Select(v => (object)v).ToList() }, { "characters", chars } };
        }

        static Account FromDocument(Dictionary<string, object> d)
        {
            var a = new Account { Xuid = Str(d, "_id"), Gamertag = Str(d, "gamertag") };
            if (d.TryGetValue("lastLogin", out var l) && l is DateTime dt) a.LastLogin = dt;
            if (d.TryGetValue("saveNumber", out var sn) && sn != null) a.SaveNumber = Convert.ToInt64(sn);
            if (d.TryGetValue("volCoins", out var vc) && vc != null) a.VolCoins = Convert.ToInt64(vc);      // the casino's coins (added 2026-12-23)
            a.CoinsDay = Str(d, "coinsDay") ?? "";
            if (d.TryGetValue("discCodes", out var dc) && dc is List<object> discs) a.DiscCodes = discs.Select(v => Convert.ToInt32(v)).ToList();
            if (d.TryGetValue("characters", out var cs) && cs is List<object> list)
            {
                foreach (var o in list)
                {
                    if (!(o is Dictionary<string, object> c)) continue;
                    var character = new Character {
                        Slot = (int)Num(c, "slot"), Name = Str(c, "name"), Block = Str(c, "block"), Options = Str(c, "options"), Map = Str(c, "map"), LastFieldMap = Str(c, "lastFieldMap"), RoomId = (long)Num(c, "roomId"), MagKey = Str(c, "magKey"), RoomAoti = c.TryGetValue("roomAoti", out var rao) && rao is bool aotiRoom && aotiRoom, RoomShop = c.TryGetValue("roomShop", out var rsh) && rsh is bool shopRoom && shopRoom, RoomLoads = (int)Num(c, "roomLoads"), ShopInDb = c.TryGetValue("shopInDb", out var sdb) && sdb is bool shopDb && shopDb, RoomVisitors = VisitsIn(c, "roomVisitors"), RoomVisitorCount = (int)Num(c, "roomVisitorCount"), RoomsVisited = VisitsIn(c, "roomsVisited"), RoomLock = c.ContainsKey("roomLock") ? (int)Num(c, "roomLock") : -1, MagName = Str(c, "magName"), MagText = Str(c, "magText"), MagSong = c.ContainsKey("magSong") ? (int)Num(c, "magSong") : -1, Palette = Str(c, "palette"),
                        X = (float)Num(c, "x"), Y = (float)Num(c, "y"), Z = (float)Num(c, "z"), Dir = (float)Num(c, "dir"), Meseta = (long)Num(c, "meseta"), Level = Math.Max((int)Num(c, "level"), 1), Exp = (long)Num(c, "exp"), NextItem = Math.Max((long)Num(c, "nextItem"), 0x1000),
                        Created = c.TryGetValue("created", out var t) && t is DateTime ct ? ct : DateTime.UtcNow,
                        ClassPending = c.TryGetValue("classPending", out var cp0) && cp0 is bool pending && pending };
                    if (c.TryGetValue("typeBefore", out var tb) && tb != null) character.TypeBefore = Convert.ToInt32(tb);      // Clad 6's own type (added 2026-12-26)
                    if (c.TryGetValue("heldBefore", out var hb) && hb is List<object> heldThen && heldThen.Count > 0) character.HeldBefore = heldThen.Select(v => Convert.ToInt64(v)).ToList();
                    TakeLateMag(character, c, Str(c, "magLate"));
                    if (c.TryGetValue("spots", out var sp) && sp is Dictionary<string, object> spots)
                        foreach (var e in spots)
                            if (e.Value is Dictionary<string, object> v)
                                character.Spots[e.Key] = new Spot { X = (float)Num(v, "x"), Y = (float)Num(v, "y"), Z = (float)Num(v, "z"), Dir = (float)Num(v, "dir") };
                    if (c.TryGetValue("storyCards", out var sc) && sc is List<object> cardsHeld)
                        character.StoryCards.AddRange(cardsHeld.Select(v => Convert.ToInt32(v)));
                    if (c.TryGetValue("shopGot", out var sg) && sg is List<object> got)      // purchases not yet finished off (added 2026-12-25)
                        character.ShopGot.AddRange(got.Select(v => Convert.ToInt64(v)));
                    if (c.TryGetValue("restored", out var rs) && rs is List<object> given)
                        character.Restored.AddRange(given.Select(v => Convert.ToString(v)));
                    if (c.TryGetValue("roomGoods", out var rg) && rg is List<object> goods)      // Your Room's goods slots (added 2026-12-22)
                        for (int g = 0; g < goods.Count && g < Character.RoomGoodSlots; g++) character.RoomGoods[g] = Convert.ToString(goods[g]);
                    if (c.TryGetValue("classPoints", out var cp) && cp is List<object> points)
                        character.ClassPoints.AddRange(points.Select(v => Convert.ToInt32(v)));
                    if (c.TryGetValue("items", out var it) && it is List<object> items)
                        foreach (var i in items)
                            if (i is Dictionary<string, object> v)
                                character.Items.Add(new BagItem { Id = (long)Num(v, "id"), Code = (long)Num(v, "code"), Count = (int)Num(v, "count"), Type = (int)Num(v, "type"), Equipped = (int)Num(v, "equipped"), PpUsed = (int)Num(v, "ppUsed"), Disc = (int)Num(v, "disc"), Grind = (int)Num(v, "grind"), GrindLimit = (int)Num(v, "grindLimit"), CritAtp = (int)Num(v, "critAtp"), CritElement = (int)Num(v, "critElement"), Element = (int)Num(v, "element"), ElementPercent = (int)Num(v, "elementPercent"), OffPalette = (int)Num(v, "offPalette"), Name = Str(v, "name"),
                                    Technics = v.TryGetValue("technics", out var tv) && tv is List<object> tl ? tl.Select(x => Convert.ToInt32(x)).ToList() : new List<int>() });
                    if (c.TryGetValue("arts", out var ar) && ar is List<object> arts)
                        foreach (var x in arts)
                            if (x is Dictionary<string, object> v)
                                character.Arts.Add(new KnownArt { Code = (long)Num(v, "code"), Name = Str(v, "name"), Level = Math.Max(1, (int)Num(v, "level")), Exp = (long)Num(v, "exp") });
                    a.Characters.Add(character);
                }
            }
            return a;
        }

        static string Str(Dictionary<string, object> d, string k) { return d.TryGetValue(k, out var v) && v != null ? v.ToString() : ""; }
        static double Num(Dictionary<string, object> d, string k) { return d.TryGetValue(k, out var v) && v != null ? Convert.ToDouble(v) : 0; }
    }
}
