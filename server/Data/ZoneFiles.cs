using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Data
{
    /// <summary>
    /// The quest and zone archives the server hands the game (020E, 020F). The map art itself is the player's own: the game reads
    /// DATA\Scene\xf_sn_cg*.nbl from their copy, these only say which map a zone is and where people appear in it.
    /// </summary>
    public static class ZoneFiles
    {
        const int MainSize = 0x104, ZoneSize = 0x40;
        const uint ThisQuest = 0xFFFFFFFF;
        const float EntranceWalkIn = 10f;       // how far in front of an entrance a player appears
        const int EntranceClass = 2, EntranceType = 26, EntranceParams = 144, CubeParams = 36;
        const int DoorClass = 6, DoorType = 27, DoorParams = 0x6C, DoorBlank = 24, DoorTail = 16;
        const int MapDoorSwitches = 0x10;
        const int KeyType = 31, KeyParams = 0x18, KeyWaits = 7;
        const int PadType = 14, PadParams = 0x5C, PadListsAt = 0x1C, PadWorksAt = 0x3C, NoFlag = 0xFFFF;
        const int DressRoomClass = 1, DressRoomType = 0x3F, DressRoomParams = 8;     // TObjColliDressRoom (object table 8203F848, factory 8211E688, ctor 8211E520), added 2026-12-20
        const int TransporterType = 0x30, TransporterParams = 0x3C;      // TObjBossTransporter (factory 82110F98), added 2026-12-12      // TObjUnitTransporter (8211CE78): model 1500 + its first byte
        const int TextHeader = 12;
        const uint TextSections = 8;
        const int BoxType = 12, BoxParams = 0x44, BoxAppearAt = 0x10, BoxLinks = 0x10, BoxSizeAt = 8;
        const int MapDoorType = 20, MapDoorParams = 0x1C, MarkerSizeAt = 4;
        const int FenceType = 17, FenceParams = 0x3C, TerminalType = 22, TerminalParams = 0x2C;     // TObjFence (82124088), the key terminal (8211C5A0): sheets/laser_fences.json
        const int BossType = 0x23, BossParams = 0x1C;     // TBossGate (821769F0, ctor 82176848): makes its boss as it is built (sheets/bosses.json)
        const int SpawnParams = 0x64, SpawnTriggerAt = 0x0C, SpawnRoamAt = 0x54, SpawnSwitchesAt = 0x5C;
        const int SpawnHeadSize = 12, SpawnEntrySize = 0x24, WaveSize = 0x10, GroupSize = 0x18, EntryPartsAt = 4, PartCount = 5, EntryCountAt = 0x10, EntryLevelAt = 0x18;
        const int WaitForPlayer = 1;
        const int ClerkClass = 2, ClerkType = 18, ClerkParams = 0x24, ClerkBlank = 0x10;      // TObjNpc (82125EB8, 821258F8)
        const int ShopClass = 1, ShopType = 45, ShopParams = 0x40, MaxLinkedClerk = 127;       // TObjColliShopCounter (82121FA0, params read by 82122008)
        const int MarkerType = 4, MarkerParams = 0x2C;      // TObjUnbreak: model row 3000 + its first two bytes
        const uint ZoneHasEnemies = 1;      // the game loads su_EnemyLVTableZN.nbl and the enemy file only when a zone's +0x14 isn't 0
        static readonly Dictionary<int, int> SpawnTypes = new Dictionary<int, int> { { 10, 23 }, { 30, 24 }, { 50, 25 } };
        const uint LobbyZoneFlags = 0x104, CounterZoneFlags = 0x100, QuestOptions = 0x00020400;
        const int CounterEnterZone = 24;
        public const string MissionKind = "mission";
        /// <summary>A place's boxes: the sheet's, or MongoDB's box list for the rows boxes.json gives one (Storage.BoxesAt).</summary>
        public static Func<string, List<Zones.Box>> BoxesAt = place => Zones.Boxes.Where(b => b.Place == place).ToList();

        /// <summary>Words in the instance's table of object marks (1212/1213, manager 8290EA50, vtable 8203A648): 0x180 of them, ignored from 0x180 up (823D3378).</summary>
        public const int Marks = 0x180;
        /// <summary>The place with no map a counter stands in.</summary>
        public const int CounterQuest = 0x7FFFFFFF;
        public const int CounterZoneFileSize = 2000;

        static readonly Dictionary<int, List<Zones.Map>> rankMaps = new Dictionary<int, List<Zones.Map>>();

        /// <summary>
        /// The places a quest plays in. A mission's other ranks have no rows of their own: they play in the blocks of the rank of their group that has them
        /// (C), copied with their own quest number so every file and warp the game gets names the rank it started.
        /// </summary>
        public static List<Zones.Map> MapsOf(int quest)
        {
            lock (rankMaps)
            {
                List<Zones.Map> maps;
                if (rankMaps.TryGetValue(quest, out maps)) return maps;
                maps = Zones.Maps.Where(m => m.Quest == quest).ToList();
                var mission = Counters.Missions.FirstOrDefault(m => m.Quest == quest);
                if (maps.Count == 0 && mission != null)
                {
                    var played = Counters.Missions.FirstOrDefault(m => m.Group == mission.Group && m.City == mission.City && Zones.Maps.Any(x => x.Quest == m.Quest));
                    if (played != null)
                        maps = Zones.Maps.Where(m => m.Quest == played.Quest).Select(m => new Zones.Map { Id = m.Id, File = m.File, Name = m.Name, Kind = m.Kind, Menu = m.Menu,
                            Title = m.Title, Quest = quest, Zone = m.Zone, Area = m.Area, MapId = m.MapId, Entry = m.Entry, Music = m.Music, X = m.X, Y = m.Y, Z = m.Z, Dir = m.Dir,
                            Init = m.Init }).ToList();
                }
                return rankMaps[quest] = maps;
            }
        }

        /// <summary>The level a quest's enemies are made at: its mission's enemy_level (C rank 1).</summary>
        public static int EnemyLevelOf(int quest)
        {
            var mission = Counters.Missions.FirstOrDefault(m => m.Quest == quest);
            return mission == null ? 1 : Math.Max(1, mission.EnemyLevel);
        }

        /// <summary>A quest's enemy health and damage percent: its mission rank's hp_percent and damage_percent (added 2026-11-13: C 100, B 125, A 150, S 200, S2 250).</summary>
        public static (int Hp, int Damage, int Exp) EnemyBoostOf(int quest)
        {
            var mission = Counters.Missions.FirstOrDefault(m => m.Quest == quest);
            int Or100(int v) => v > 0 ? v : 100;
            return mission == null ? (100, 100, 100) : (Or100(mission.HpPercent), Or100(mission.DamagePercent), Or100(mission.ExpPercent));
        }

        /// <summary>Whether the game's DATA has a music track's file (sheets/music_tracks.json); true when the DATA folder is unknown. Added 2026-12-21.</summary>
        static bool TrackInGame(int track)
        {
            var t = Zones.MusicTracks.FirstOrDefault(x => x.Track == track);
            return t == null || ImportedMissions.DataDir == null || System.IO.File.Exists(System.IO.Path.Combine(ImportedMissions.DataDir, t.File));
        }

        /// <summary>
        /// The real-time clips the server may ask the game for, by scene id: the clip's number in DATA/xf_ypdEvent.afs. The game takes the id's name (scene table 82726130,
        /// or off_ev%02d%c%02d made from the id, 822FA760) and looks its number up in ga_tbl.nbl's ypdEvent.ynr, which holds 162 names whatever the pack holds; a number the
        /// pack doesn't have ends in "Disc Read Error" (seen 2026-12-23: 70114 with the beta's pack of six, whose own boss clips sit at 0-5, not where the list has them).
        /// </summary>
        static readonly Dictionary<int, int> ClipNumbers = new Dictionary<int, int>
        {
            { 100, 145 }, { 101, 144 }, { 200, 149 }, { 201, 148 }, { 300, 147 }, { 301, 146 }, { 400, 151 }, { 401, 150 }, { 500, 152 }, { 501, 153 }, { 600, 155 }, { 601, 154 },
            { 700, 141 }, { 701, 140 }, { 702, 139 }, { 800, 143 }, { 801, 142 }, { 900, 160 }, { 901, 161 }, { FlyerClip, 70 }, { FlyerClip2, 95 },
        };
        public const int FlyerClip = 70114, FlyerClip2 = 90114;      // the story's flyers: The Mask 1, Valley of Suspicion 1

        static (string Path, DateTime When, long Size, HashSet<int> Numbers) clips;

        /// <summary>Whether the server's copy of the game holds a scene's clip: its number is in the pack and not empty. Added 2026-12-23.</summary>
        public static bool SceneInGame(int scene)
        {
            if (!ClipNumbers.TryGetValue(scene, out int number) || ImportedMissions.DataDir == null) return false;
            try
            {
                var file = new System.IO.FileInfo(System.IO.Path.Combine(ImportedMissions.DataDir, "xf_ypdEvent.afs"));
                if (!file.Exists) return false;
                lock (ClipNumbers)
                {
                    if (clips.Path != file.FullName || clips.When != file.LastWriteTimeUtc || clips.Size != file.Length)
                    {
                        var held = new HashSet<int>();
                        using (var r = new System.IO.BinaryReader(file.OpenRead()))
                        {
                            r.ReadInt32();
                            int count = r.ReadInt32();
                            for (int n = 0; n < count; n++) { r.ReadInt32(); if (r.ReadInt32() > 0) held.Add(n); }
                        }
                        clips = (file.FullName, file.LastWriteTimeUtc, file.Length, held);
                    }
                    return clips.Numbers.Contains(number);
                }
            }
            catch (System.IO.IOException) { return false; }
        }

        /// <summary>debug_overlay: a solid block stands at every spawn.</summary>
        public static bool ShowSpawners;

        public static byte[] QuestNbl(int questId)
        {
            var files = new List<NblFile> { MissionYnr(questId, new QuestLook { PartyMin = 1, PartyMax = 6 }) };
            files.AddRange(TitleFiles(questId));
            var result = ResultText(questId);
            if (result != null) files.Add(result);
            return Nbl.Pack(files);
        }

        /// <summary>The result window's words (823081A0): line 0 the mission's name, 1 its clear line, then a label for each score line of mission_score.</summary>
        static NblFile ResultText(int questId)
        {
            var mission = Counters.Missions.FirstOrDefault(m => m.Quest == questId);
            if (mission == null) return null;
            var lines = new List<string> { mission.Group, mission.ClearText };
            lines.AddRange(InfinityRanks.Labels(mission) ?? Loot.ScoreLines().Select(r => r.Label));
            return new NblFile { Name = "text_result.bin", Data = TextBin(lines) };
        }

        /// <summary>What the loading screen prints: unit_title_table.rel names a line of unit_title_&lt;zone&gt;.bin for each map (82303298).</summary>
        static List<NblFile> TitleFiles(int questId)
        {
            var maps = MapsOf(questId).Where(m => m.Kind == MissionKind).ToList();
            var files = new List<NblFile>();
            if (maps.Count == 0) return files;
            var w = new RelWriter();
            int rows = w.Position;
            foreach (var z in maps.GroupBy(m => m.Zone))
            {
                int line = 0;
                foreach (var m in z)
                {
                    w.U16(m.Zone);
                    w.U16(m.MapId);
                    w.U16(line++);
                    w.U16(0);
                }
                files.Add(new NblFile { Name = "unit_title_" + z.Key.ToString("00") + ".bin", Data = TextBin(z.Select(m => m.Title).ToList()) });
            }
            int root = w.Position;
            w.Ptr(rows);
            w.U32((uint)maps.Count);
            files.Add(new NblFile { Name = "unit_title_table.rel", Data = w.Finish(root), Pointers = w.Pointers });
            return files;
        }

        /// <summary>A text file as on the disc: little-endian, turned round by the game as it loads (823E7950). {size, 8, 12, where each line starts}, then the lines.</summary>
        static byte[] TextBin(List<string> lines)
        {
            int first = TextHeader + lines.Count * 4;
            var strings = lines.Select(l => System.Text.Encoding.Unicode.GetBytes(l + "\0")).ToList();
            var data = new byte[first + strings.Sum(x => x.Length)];
            W.U32(data, 0, (uint)data.Length);
            W.U32(data, 4, TextSections);
            W.U32(data, 8, TextHeader);
            int at = first;
            for (int i = 0; i < strings.Count; i++)
            {
                W.U32(data, TextHeader + i * 4, (uint)at);
                strings[i].CopyTo(data, at);
                at += strings[i].Length;
            }
            return data;
        }

        /// <summary>quest.ynr of a place from the zones sheet. A mission's exit and failure warps lead back to the lobby its door is in.</summary>
        static NblFile PlacesYnr(int questId, QuestLook look)
        {
            var maps = MapsOf(questId);
            var zones = maps.GroupBy(m => m.Zone).ToList();
            var first = maps[0];
            var w = new RelWriter();

            int setsAt = w.Position;
            var setsPtr = new Dictionary<int, int>();
            foreach (var z in zones)
            {
                int listAt = w.Position;
                w.U32(100);                         // the only set a lobby has
                setsPtr[z.Key] = w.Position;
                w.Ptr(listAt);
                w.U32(1);
            }

            int itemsPtr = w.Position;
            w.Ptr(0);
            w.U32(0);

            int zonesAt = w.Position;
            foreach (var z in zones)
            {
                int start = w.Position;
                w.U16(z.Key);
                w.U16(z.First().Area);
                w.U32((uint)z.First().Area);
                w.U16(0);
                w.U8((byte)Math.Min(255, EnemyLevelOf(questId)));        // enemy level: the game names and makes its enemies at it
                w.U8(LobbyDecorations.Of(z.First()));      // +0xB the lobby's decoration (8216D464, signed: 0xFF none, 0-15 xf_ob_<name>.nbl): sheets/lobby_decorations.json, added 2026-12-22
                w.U32(LobbyZoneFlags);
                w.Ptr(setsPtr[z.Key]);
                w.U32(first.Kind == MissionKind && Zones.Spawns.Any(s => z.Any(m => m.Id == s.Place)) ? ZoneHasEnemies : 0);
                w.Zero(start + ZoneSize - w.Position);
            }

            int warpsAt = w.Position;
            var blockDoors = Zones.BlockDoors.Where(d => maps.Any(m => m.Id == d.Place)).ToList();
            foreach (var d in blockDoors)
            {
                var from = maps.First(m => m.Id == d.Place);
                var to = maps.FirstOrDefault(m => m.Id == d.To) ?? Zones.Maps.First(m => m.Id == d.To);
                RawWarp(w, ThisQuest, from.Zone, from.MapId, d.Number);
                RawWarp(w, to.Quest == questId ? ThisQuest : (uint)to.Quest, to.Zone, to.MapId, d.Entry);
            }
            int root = w.Position;
            Action<RelWriter> leave = x => Warp(x, first);
            if (first.Kind == MissionKind)
            {
                var mission = Counters.Missions.FirstOrDefault(m => m.Quest == questId);
                var door = (mission == null ? null : CounterFiles.DoorOf(mission.Counter)) ?? Zones.Doors[0];     // the counter it is taken at
                var home = Zones.Maps.First(m => m.Id == door.Place);
                leave = x => RawWarp(x, (uint)home.Quest, home.Zone, home.MapId, home.Entry);
                if (look.Picture < 0) look.Picture = AotiLoadingPicture(maps);        // added 2026-12-22: the AOTI maps' own loading picture
            }
            QuestRoot(w, root, questId, zonesAt, zones.Count, warpsAt, x => Warp(x, first), leave, itemsPtr, look, blockDoors.Count);
            return new NblFile { Name = "quest.ynr", Data = w.Finish(root), Pointers = w.Pointers };
        }

        /// <summary>A door's parameters: number, kind 1 = counter or 0 = a warp row in the quest file (8211FB60), how the player goes through, then the two boxes.</summary>
        static void DoorBody(RelWriter w, int number, byte kind, int anim, int entry, float[] box, float[] move, float[] cameraBox, float[] cameraMove, int waitsOn = 0xFFFF, bool button = false)
        {
            w.U16(number);
            w.U8(kind);
            w.U8((byte)(button ? 1 : 0));      // +3: 1 = only when the player presses the button at it (8211FC60, the mode 8212009C; added 2026-12-24)
            w.U16(0);
            w.U8((byte)anim);
            w.U8(kind);
            w.U8((byte)entry);
            w.U16(0);
            w.U8((byte)(button ? 0 : 1));      // +0xB: 1 = the box, 0 = a ball of the first number (8211FD18)
            foreach (var v in box) w.F32(v);
            foreach (var v in move) w.F32(v);
            w.Zero(DoorBlank);
            foreach (var v in cameraBox) w.F32(v);
            foreach (var v in cameraMove) w.F32(v);
            w.U16(waitsOn);      // +0x5C the flags it appears on, up to 8 (8211FDC0; +5 = 0: any of them), added 2026-12-23
            w.Fill(DoorTail - 2, 0xFF);
        }

        /// <summary>A spawn's parameters: its trigger sphere, how far its enemies may wander (82333F40, never under 50), no switches to wait for, and its number in the enemy file.</summary>
        /// <summary>The flag a story block's own script raises once its scene is over (added 2026-12-25: "attacking mid cutscene"): its enemies wait for it, as Sega's
        /// story files have theirs wait for a flag the scene's script raises at its end. Nothing else uses 254. A fight that waits on a flag of its own keeps that one.</summary>
        const int SceneOver = 254;
        const uint UnitFlagOn = 0x8F;      // the syscall behind the scenes' unit_flag.on(map, flag)
        static bool HasScene(string place)
        {
            var map = Zones.Maps.FirstOrDefault(m => m.Id == place);
            string home = map == null ? place : MissionLayouts.Home(map).Id;
            return Zones.StoryScenes.Any(r => r.Kind == StoryScripts.Kind && r.Place == home);
        }

        static void SpawnBody(RelWriter w, Zones.Spawn s, float trigger)
        {
            int start = w.Position;
            w.Zero(SpawnTriggerAt);
            w.F32(0); w.F32(0); w.F32(0);
            w.F32(trigger);
            w.Zero(start + SpawnRoamAt - w.Position);
            w.F32(s.Roam);
            w.Zero(start + SpawnSwitchesAt - w.Position);
            // +0x5C is never read; +0x5E is the flag the group waits on (82347608: under 0x8000 -> state 7, the tick 823476C0 asks the flag
            // manager until it is set, then on to the trigger sphere); +0x60 a flag that ends the group (823478D0). A group let out by a box
            // (Mission Importer) waits on the box's flag. Until 0.6.181 the flag went in +0x5C, so those groups came out without the box (creator 2026-11-21).
            w.U16(0xFFFF); w.U16(ImportedMissions.SpawnFlags.TryGetValue(s.Id, out int waits) ? waits : HasScene(s.Place) ? SceneOver : 0xFFFF); w.U16(ImportedMissions.EndFlags.TryGetValue(s.Id, out int ends) ? ends : 0xFFFF);
            w.U8(0);
            w.U8((byte)s.Group);
        }

        /// <summary>A warp pad's parameters: the yellow pad, switched on, its radius, no event lists, and where it sends you as an offset from itself (823C7690 adds it to the pad).</summary>
        /// <summary>A boss gate's parameters (read by 82176848 and its tick 821762E8): events, the map flags it sets as the fight goes, the step, the boss's row.</summary>
        static void BossBody(RelWriter w, Zones.Boss b)
        {
            w.U16(b.IntroEvent);                // +0 event before the fight
            w.U16(b.Event);                     // +2 event once the fight may start
            w.U16(b.FlagStart);                 // +4
            w.U16(b.FlagDefeat);                // +6 set when the boss falls
            w.U16(b.FlagEnd);                   // +8 set when the fight is over, or at once with no boss
            w.U16(b.Variant);                   // +0xA (added 2026-12-23) 65535: the boss speaks, and Adahna Degahna and Magas Maggahna (ctor 8214B980) show the other of their two pilot parts; anything else is silent
            w.U8((byte)(b.Kind + 1));           // +0xC the boss table's row + 1 (82175B50 takes it less one); 8239EF28 gets it at the defeat
            w.Zero(3);                          // +0xD..+0xF, each less one goes into the boss's description (only passed along in messages)
            w.U32(unchecked((uint)(SceneInGame(b.Cutscene) ? b.Cutscene : -1)));     // +0x10 the scene the boss plays at its entrance, +0x14 the one at its death: ids of the scene table 82726130, -1 none (821765B8 hands both
            w.U32(unchecked((uint)(SceneInGame(b.DefeatScene) ? b.DefeatScene : -1)));  // to the boss, 82172718 loads them; one the pack doesn't hold is a disc error, so it isn't sent); as in the full game's gates, added 2026-12-23
            w.U16(b.SaveBit);                   // +0x18 the save's boss-defeated bit (82207F18), 65535 none
            w.U8(0);                            // +0x1A 1 sets the boss's flag 8
            w.U8(0);
        }

        /// <summary>
        /// A party teleporter's parameters (TObjBossTransporter, set object 0x30, 0x3C bytes, read by ctor 82110640; added 2026-12-12): +0 the model
        /// (0x5F1 + it: 0 Parum's warp, 1 Neudaiz's), +1..+3 link counts (0: shown at once), +4 / +8 the boss-beaten bits (FFFF: none, so it always
        /// asks), +6 the warp number 1215 sends the party through (the replaced block door's), +0xA FF, then three lists of 8 flags, all FFFF.
        /// </summary>
        /// <summary>A dressing room's parameters (8 bytes, added 2026-12-20): +0 its reach (the TObjColli base, as a shop counter's +0), +4 one
        /// switch flag, none (8211E450 hands +4 to the switch check 82224120), +6 the entry the game sends back in 0811 (8211E400 -> 82352DF0).</summary>
        static void DresserBody(RelWriter w, Zones.DressingRoom d)
        {
            w.F32(d.Radius);
            w.U16(0xFFFF);
            w.U8((byte)d.Entry);
            w.U8(0);
        }

        static void TransporterBody(RelWriter w, Zones.Transporter t)
        {
            int start = w.Position;
            var door = Zones.BlockDoors.FirstOrDefault(d => d.Id == t.Door);
            w.U8((byte)t.Model);
            w.U8(0); w.U8(0); w.U8(0);
            w.U16(NoFlag);
            w.U8((byte)(door != null && door.Number < 0x80 ? door.Number : 0xFF));
            w.U8(0);
            w.U16(NoFlag);
            w.U8(0xFF);
            w.U8(0);
            w.Fill(TransporterParams - (w.Position - start), 0xFF);
        }

        static void PadBody(RelWriter w, Zones.Teleporter t)
        {
            int start = w.Position;
            bool hidden = t.ShowFlag != NoFlag;
            w.U8((byte)t.Model);
            w.U8(1);
            w.U16(0);
            w.F32(t.Radius);
            w.U8((byte)(hidden ? 1 : 0));          // +8: how many links of kind 0 (getter 8211CA40, list at +0x1C): one = hidden until its flag, as a box's show flag
            w.Zero(3);
            w.F32(t.ToX - t.X); w.F32(t.ToY - t.Y); w.F32(t.ToZ - t.Z);
            w.Zero(start + PadListsAt - w.Position);
            if (hidden) { w.U16(t.ShowFlag); w.Fill(6, 0xFF); }
            w.Fill(start + PadWorksAt - w.Position, 0xFF);
            w.U16(ImportedMissions.PadWorks.TryGetValue(t.Id, out int works) ? works : NoFlag);      // dark, and carries nobody, until this flag is on (kind 2, the pad's row in the map; added 2026-12-25)
            w.Fill(start + PadParams - w.Position, 0xFF);
        }

        /// <summary>
        /// A box's parameters: its model, its roll of box_drops, the hits it takes, and its flag lists. The box's getters (vtable 82000A94) hand the
        /// base object (82224258) lists of 8 flags: kind 0 'appear when' at +0x10 (82111970, mode +0xC), kind 1 'go when' at +0x30 (821119B8, mode
        /// +0xD), kind 2 at +0x40 (82111A00) and kind 4 'set when broken' at +0x20 (82111938; 823ADF08 sets them at the last hit). 82224120 reads
        /// FFFF as no flag: a kind 0 list of FFFF only is met at once, a kind 1 list of FFFF only never. Up to 0.6.114 +0x10 and +0x30 were zeros,
        /// so every box waited on flag 0 and stayed hidden in state 0, and the show flag sat in the broken list.
        /// </summary>
        static void BoxBody(RelWriter w, Zones.Box b, string mapFile)
        {
            int start = w.Position;
            bool waits = b.ShowFlag != 0xFFFF;
            w.U16(BoxModels.Fit(mapFile, b.Model));
            w.U8((byte)b.Table);
            w.U8((byte)b.Type);
            w.U8((byte)b.Hits);
            w.Zero(start + BoxSizeAt - w.Position);
            w.F32(1f);
            w.U8((byte)(waits ? 1 : 0));            // +0xC the appear list's mode: every flag in it on
            w.U8(0);                                // +0xD the go list's mode
            w.U8(0xFF);                             // +0xE which of the row's models: FF = the row's own choice, as every other object asks (82226EE8's last argument)
            w.U8(0);
            if (waits) w.U16(b.ShowFlag);           // +0x10 appear when its flag is on: the server sets it as the block loads, or at a boss's fall
            w.Fill(start + BoxAppearAt + BoxLinks - w.Position, 0xFF);
            if (ImportedMissions.BoxFlags.TryGetValue(b.Place + "|" + b.Id, out int breaks)) { w.U16(breaks); w.Fill(BoxLinks - 2, 0xFF); }      // +0x20 set when it breaks: what waits on it (Mission Importer)
            else w.Fill(BoxLinks, 0xFF);            // +0x20 flags set when it breaks: none
            w.Fill(BoxLinks, 0xFF);                 // +0x30 go when: never
            w.U16(ImportedMissions.BoxOpens.TryGetValue(b.Place + "|" + b.Id, out int opens) ? opens : 0xFFFF);      // +0x40 can be broken once this flag is on
            w.Zero(start + BoxParams - w.Position);
        }

        /// <summary>A door's parameters: its model, closes again when nobody is near, can open unless locked, needs no key, waits on no switch.</summary>
        static void MapDoorBody(RelWriter w, Zones.MapDoor d)
        {
            int start = w.Position;
            w.U16(d.Model);
            w.U8(0);
            w.U8(1);
            w.U8((byte)d.Locked);
            w.U8(0);
            w.U8((byte)d.Key);
            w.U8(0xFF);
            w.U8(0);
            w.U8(0);
            w.U8(0xFF);
            w.U8(0);
            if (d.ClearFlag > 0 && d.ClearFlag < 0xFFFF) { w.U16((ushort)d.ClearFlag); w.Fill(MapDoorSwitches - 2, 0xFF); }      // a fight door waits on its flag (the full game's +0xC wait list), added 2026-12-21
            else w.Fill(MapDoorSwitches, 0xFF);
            w.Zero(start + MapDoorParams - w.Position);
        }

        /// <summary>enemy00_1200_r0.ynr: what the game reads on entering a map, one group per spawn. See sheets/spawns.json.</summary>
        static NblFile EnemyYnr(Zones.Map map, List<Zones.Spawn> spawns)
        {
            var w = new RelWriter();
            var heads = new List<int>();
            var lists = new List<int>();
            var waves = new List<int>();
            var fields = SpawnFields.At(map.Id, EnemyLevelOf(map.Quest));        // each entry's element and level offset (added 2026-12-23)
            foreach (var s in spawns)
            {
                heads.Add(w.Position);
                w.U16(s.Group);
                w.U16(WaitForPlayer);
                w.Zero(SpawnHeadSize - 4);

                var entries = new List<int>();
                foreach (var wave in s.Waves)
                {
                    entries.Add(w.Position);
                    foreach (var e in wave.Enemies)
                    {
                        int at = w.Position;
                        w.U16(e.Row);
                        w.U16(fields[e].Mask);                  // its element's bit: 1 its own, 2 fire, 4 ice, 8 lightning, 0x10 ground, 0x20 light, 0x40 dark
                        w.Zero(at + EntryPartsAt - w.Position);
                        for (int part = 0; part < PartCount; part++) w.U8((byte)(fields[e].Parts >> part & 1));     // its weapons in hand (sheets/enemy_parts.json)
                        void Start(int offset, int i) { if (e.Starts == null) return; w.Zero(at + offset - w.Position); w.U16((ushort)(short)e.Starts[i]); }
                        Start(0x0A, 0); Start(0x0C, 1); Start(0x0E, 2);       // how it stands before a fight, how after one, hundredths of a second it waits (Sega's own, added 2026-12-25)
                        w.Zero(at + EntryCountAt - w.Position);
                        w.U16(e.Count);
                        w.Zero(at + EntryLevelAt - w.Position);
                        w.U16((ushort)(short)fields[e].LevelOffset);
                        Start(0x1A, 3); Start(0x1C, 4); Start(0x1E, 5);
                        w.Zero(at + SpawnEntrySize - w.Position);
                    }
                }
                lists.Add(w.Position);
                for (int i = 0; i < s.Waves.Length; i++)
                {
                    w.Ptr(entries[i]);
                    w.U16(s.Waves[i].Enemies.Length);
                    w.U16(0);
                }
                waves.Add(w.Position);
                for (int i = 0; i < s.Waves.Length; i++)
                {
                    int at = w.Position;
                    w.U16(i + 1);
                    w.U16(s.Waves[i].Delay);
                    w.U16(s.Waves[i].Formation);
                    w.U16(ImportedMissions.Sequenced.Contains(s.Id) ? 1 : s.Waves[i].AtOnce > 0 ? s.Waves[i].AtOnce : s.Waves[i].Enemies.Sum(e => e.Count));    // the most awake at once (0 holds them all back); 1 = Sequencing, one after another; AtOnce = Sega's own (added 2026-12-25)
                    w.Zero(at + WaveSize - w.Position);
                }
            }
            int groups = w.Position;
            for (int g = 0; g < spawns.Count; g++)
            {
                int at = w.Position;
                w.Ptr(heads[g]);
                w.U32(0);
                w.Ptr(waves[g]);
                w.U16(spawns[g].Waves.Length);
                w.U16(0);
                w.Ptr(lists[g]);
                w.U16(spawns[g].Waves.Length);
                w.Zero(at + GroupSize - w.Position);
            }
            int root = w.Position;
            w.Ptr(groups);
            w.U32((uint)spawns.Count);
            w.Zero(8);
            return new NblFile { Name = "enemy" + map.Zone.ToString("00") + "_" + map.MapId.ToString("0000") + "_r0.ynr", Data = w.Finish(root), Pointers = w.Pointers };
        }

        /// <summary>The counter's quest: one zone with no map, entered at the game's own counter warp.</summary>
        public static byte[] CounterQuestNbl()
        {
            var w = new RelWriter();
            int setsPtr = w.Position;
            w.Ptr(0);
            w.U32(0);
            int itemsPtr = w.Position;
            w.Ptr(0);
            w.U32(0);
            int zonesAt = w.Position;
            w.U16(0);
            w.U16(0);
            w.U32(0);
            w.U16(0xFFFF);
            w.U8(1);
            w.U8(0xFF);
            w.U32(CounterZoneFlags);
            w.Ptr(setsPtr);
            w.Zero(zonesAt + ZoneSize - w.Position);
            int warpsAt = w.Position;
            int root = w.Position;
            QuestRoot(w, root, CounterQuest, zonesAt, 1, warpsAt, x => RawWarp(x, ThisQuest, CounterEnterZone, 0, 1), x => RawWarp(x, ThisQuest, 0xFFFF, 0xFFFF, 0xFFFF), itemsPtr, new QuestLook { PartyMin = 1, PartyMax = 6 });
            return Nbl.Pack(new[] { new NblFile { Name = "quest.ynr", Data = w.Finish(root), Pointers = w.Pointers } });
        }

        /// <summary>A mission's quest file as a counter carries it; the zones are the ones the mission plays in.</summary>
        public static NblFile MissionYnr(int questId, QuestLook look)
        {
            if (MapsOf(questId).Count > 0) return PlacesYnr(questId, look);
            var w = new RelWriter();
            int setsPtr = w.Position;
            w.Ptr(0);
            w.U32(0);
            int itemsPtr = w.Position;
            w.Ptr(0);
            w.U32(0);
            int zonesAt = w.Position;
            w.U16(0);
            w.U16(0);
            w.U32(0);
            w.U16(0);
            w.U8(1);
            w.U8(0xFF);
            w.U32(CounterZoneFlags);
            w.Ptr(setsPtr);
            w.Zero(zonesAt + ZoneSize - w.Position);
            int warpsAt = w.Position;
            int root = w.Position;
            QuestRoot(w, root, questId, zonesAt, 1, warpsAt, x => RawWarp(x, ThisQuest, 0, 0, 0), x => RawWarp(x, ThisQuest, 0xFFFF, 0xFFFF, 0xFFFF), itemsPtr, look);
            return new NblFile { Name = "quest.ynr", Data = w.Finish(root), Pointers = w.Pointers };
        }

        /// <summary>What the counter's list reads from a mission's quest file.</summary>
        public sealed class QuestLook
        {
            public uint Options = QuestOptions; public int Reward, Difficulty, PartyMin, PartyMax, CursorX, CursorY;
            /// <summary>The loading picture (root +0x5C, added 2026-12-22): -1 none (0xFFFF), else s = set s/4 of ga_screenshot's options_back_stage01-09, picture s%4.</summary>
            public int Picture = -1;
        }

        /// <summary>
        /// The loading picture AOTI gives its own maps (added 2026-12-22, 'Work on additional things to import'). The game reads it from the quest
        /// root +0x5C (8238C934 -> 823923D0; 8235BA38/8235BA08 pick the set s/4, 8235BB08 the picture s%4); the game patch's screens- rows let s go
        /// to 33 so AOTI 360's options_back_stage07-09 (ga_screenshot(_w).nbl) show. The rule is the PC Clementine patch's 502 quest packs' own
        /// +0x5C, by the map families that carry AOTI's new pictures there (sb52xx 24, sb63xx/sb68xx 25, sm51xx/sm53xx/sv80xx/sv97xx 26,
        /// sp58xx 27, mc01xx 28, st53xx/st58xx 30, sl01xx 32; no pack names 29, 31 or 33). Other maps keep 0xFFFF (no picture), as before.
        /// The first mission map in zone order that the rule knows decides.
        /// </summary>
        public static int AotiLoadingPicture(IEnumerable<Zones.Map> maps)
        {
            foreach (var m in maps.Where(x => x.Kind == MissionKind).OrderBy(x => x.Zone))
            {
                string code = m.Area >= 0 && m.Area < ImportedMissions.Areas.Length ? ImportedMissions.Areas[m.Area] : "";
                int n = m.MapId;
                string family = code + (n / 100).ToString("D2");
                switch (family)
                {
                    case "sb52": return 24;
                    case "sb63": case "sb68": return 25;
                    case "sm51": case "sm53": case "sv80": case "sv97": return 26;
                    case "sp58": return 27;
                    case "mc01": return 28;
                    case "st53": case "st58": return 30;
                    case "sl01": return 32;
                }
            }
            return -1;
        }

        static void RawWarp(RelWriter w, uint quest, int zone, int map, int entry)
        {
            w.U32(quest);
            w.U16(zone);
            w.U16(map);
            w.U16(entry);
            w.U16(0);
        }

        /// <summary>The fixed 0x104 bytes every quest.ynr ends with.</summary>
        static void QuestRoot(RelWriter w, int root, int questId, int zonesAt, int zoneCount, int warpsAt, Action<RelWriter> enter, Action<RelWriter> leave, int itemsPtr, QuestLook look, int warpCount = 0)
        {
            w.U32(0x00060016);
            w.U32((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            w.U32((uint)questId);
            w.Ptr(zonesAt);
            w.U32((uint)zoneCount);
            w.Ptr(warpsAt);
            w.U32((uint)warpCount);
            enter(w);
            leave(w);
            w.U32(look.Options);
            w.Zero(0x20);
            w.U32((uint)look.Reward);
            w.U16(look.Picture >= 0 ? look.Picture : 0xFFFF);      // the loading picture (was always 0xFFFF; added 2026-12-22: AotiLoadingPicture)
            w.U8((byte)look.Difficulty);
            w.U8(0);
            w.U8((byte)look.PartyMin); w.U8((byte)look.PartyMax);
            w.U16(look.CursorX); w.U16(look.CursorY); w.U16(0);
            w.Ptr(itemsPtr);
            leave(w);                               // fail
            w.Zero(0x14);
            w.U32(0); w.U32(0); w.U32(0);           // flag lists
            w.U32(0);                               // flag and NPC counts
            w.Ptr(root + MainSize - 8);             // NPC list, empty
            w.U32(0x00010000);
            w.U32(0x00010000);
            w.U32(0);
            w.Zero(root + MainSize - w.Position);
            w.Zero(8);
        }

        /// <summary>One object's fixed 52 bytes. Returns where its parameter pointer goes.</summary>
        static int Standard(RelWriter w, int cls, int type, float x, float y, float z, float rx, float ry, float rz, int paramSize, int slot = 0xFFFF)
        {
            w.Fill(4, 0xFF);
            w.U32((uint)cls);
            w.U16(slot);                        // its object id, and below its row in the instance's table of object states
            w.U16(0xFFFF);
            w.U16(slot);
            w.U16(type);
            w.U32(0);
            w.F32(x); w.F32(y); w.F32(z);
            w.F32(rx); w.F32(ry); w.F32(rz);
            w.U32((uint)paramSize);
            int at = w.Position;
            w.U32(0);
            return at;
        }

        /// <summary>An entrance's parameters. The game reads the number as the first byte (82122190), so it can't go out as a big-endian u16.</summary>
        /// <summary>
        /// The shop clerks and counters of one place. Storage puts MongoDB's "Shop Counters" in front of the sheet (added 2026-11-11: the host
        /// picks each clerk's model and where they stand); without a database, the sheet's.
        /// </summary>
        public static Func<string, List<Shops.Row>> ShopsAt = place => Shops.Rows.Where(r => r.Place == place).ToList();

        /// <summary>Whether a place has shop counters in the sheet, so its zone file is made again each visit (the database may have moved them).</summary>
        public static bool HasShops(string place) { return Shops.Rows.Any(r => r.Place == place); }

        /// <summary>
        /// A shop clerk: its npc number, which is the model it wears (TObjNpc 82125CC8 has 822218F8 load xf_obj_npc.afs entry &lt;number&gt;; its
        /// object is 1800 + it, 821258F8), the same again in the u16 the game keeps aside, and no talking or walking of its own: the counter in front does the talking.
        /// </summary>
        static void ClerkBody(RelWriter w, Shops.Row r)
        {
            w.U16(r.Model);
            w.U16(r.Model);
            w.F32(0f);                          // talk radius
            w.F32(0f);                          // walk radius
            w.Zero(8);                          // can walk, +0xD, can talk
            w.Fill(ClerkBlank, 0xFF);
        }

        /// <summary>A person you talk to (talk_npcs.json) and where they stand: the Lobby editor's NPC of that name when the database has one, else the sheet's spot.</summary>
        public sealed class Talker { public Counters.TalkNpc Npc; public Shops.Row Spot; }

        /// <summary>The full game's townspeople of a place who talk (lobby_objects.json people with lines, tools/full360_talk.py). Added 2026-12-21.</summary>
        /// <summary>
        /// A story scene's words (story_scenes.json, tools/full360_scenes.py; added 2026-12-21). A movie: controls off, fade out, each subtitle as
        /// the full game's cwPrm_Movie_Subtitle does it (push text, from, to; copy top, swap, roll 3, subtract, swap: text, to - from, from) into
        /// movie.text_prm_delay (by name), movie.play_prm(id, fade) and wait, then fade back in and controls on. A chat: mes.cut_in_chat(0, 0, 0, text,
        /// the player, b, c, -1). link(word, routine) records a call by name at that word of the returned words.
        /// </summary>
        static List<uint> SceneWords(Zones.StoryScene sc, List<string> texts, Action<int, string> link)
        {
            int Text(string t) { int i = texts.IndexOf(t); if (i < 0) { texts.Add(t); i = texts.Count - 1; } return i; }
            var w = new List<uint>();
            if (sc.Kind == "movie")
            {
                w.AddRange(new uint[] { 0x61, TalkScript.PadOff, 0x02, 0, 0x61, FadeOut });
                for (int i = 0; i < sc.Lines.Length; i++)
                {
                    w.AddRange(new uint[] { 0x02, (uint)Text(sc.Lines[i]), 0x03, Bits(sc.From[i]), 0x03, Bits(sc.To[i]), 0x1A, 0x1C, 0x28, 0x05, 0x1C, 0x60 });
                    link(w.Count, "movie.text_prm_delay");
                    w.Add(0xFFFFFFFF);
                }
                w.AddRange(new uint[] { 0x02, (uint)sc.Movie, 0x02, (uint)sc.Fade, 0x61, PlayPrm, 0x56, 0x02, 30, 0x61, FadeIn, 0x61, TalkScript.PadOn });
            }
            else if (sc.Kind == "chat")
                foreach (var line in sc.Lines)
                    w.AddRange(new uint[] { 0x02, 0, 0x02, 0, 0x02, 0, 0x02, (uint)Text(line), 0x61, TalkScript.MyId, 0x02, (uint)sc.B, 0x02, (uint)sc.C, 0x02, 0xFFFFFFFF, 0x61, CutInChat });
            return w;
        }

        /// <summary>The name boards of a place with words to show (lobby_objects.json caption, tools/full360_boards.py). Added 2026-12-21.</summary>
        /// <summary>A block's play objects by the number the game names them with in 0F0A (the u16 at +4 of an object's identity). Added 2026-12-24.</summary>
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<int, Zones.LobbyObject>> PlayNumbers = new System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<int, Zones.LobbyObject>>();

        public static List<Zones.LobbyObject> CaptionsAt(string place) => Zones.LobbyObjects.Where(o => o.Place == place && !string.IsNullOrEmpty(o.Caption) && o.Params.Length > 0x10).Concat(MissionSets.CaptionsAt(place)).ToList();

        /// <summary>
        /// What the set file made last on this thread calls the play's objects: the number the game names them with (their place in the list) and the word of the object marks (1212, 1213)
        /// each has. The game gives a word to every object whose type has a half on Sega's server (table 8203F5E0, +8), in the list's order, 0x180 at most (823E7410). Added 2026-12-25.
        /// </summary>
        public sealed class Named
        {
            public Dictionary<int, Zones.LobbyObject> Numbers = new Dictionary<int, Zones.LobbyObject>();
            public Dictionary<Zones.LobbyObject, int> Words = new Dictionary<Zones.LobbyObject, int>();
            /// <summary>What the game calls an object in a hit: 0x400 + a running count over the list, which goes up by what each type takes (Takes). Added 2026-12-25: a mine or bad ground says nothing before it hits.</summary>
            public Dictionary<uint, Zones.LobbyObject> Handles = new Dictionary<uint, Zones.LobbyObject>();
            /// <summary>The block's checkpoints, the Level Editor's and Sega's own, in the list's order: the word of each and where it stands (added 2026-12-25).</summary>
            public List<(int Word, float X, float Y, float Z)> Checkpoints = new List<(int, float, float, float)>();
        }
        const int CheckpointType = 49, FirstHandle = 0x400;
        static bool IsCheckpoint(Zones.Thing t) => Zones.MapObjectKinds.Any(k => k.Id == t.Kind && k.ObjType == CheckpointType);
        /// <summary>How many numbers an object of a type takes for hits: table 8203F5E0, +0x14, counted by 823E7410. All others take none. Checked against the numbers a real game named (tools/psuteam/testtraps/handles.py). Added 2026-12-25.</summary>
        static readonly Dictionary<int, int> Takes = new Dictionary<int, int> { { 5, 1 }, { 9, 1 }, { 12, 1 }, { 23, 10 }, { 24, 30 }, { 25, 50 }, { 27, 1 }, { 35, 2 }, { 39, 1 }, { 41, 1 }, { 43, 1 }, { 44, 1 }, { 48, 1 }, { 51, 1 }, { 52, 1 }, { 54, 1 }, { 56, 1 } };
        [ThreadStatic] public static Named LastNamed;
        const int ObjectSize = 0x34;      // what Standard writes for each object
        static readonly HashSet<int> Marked = new HashSet<int> { 5, 9, 12, 17, 20, 22, 23, 24, 25, 31, 35, 39, 43, 44, 48, 49, 51, 52, 54, 55, 56, 57 };

        public static List<Zones.LobbyObject> SpeakersAt(string place) => Zones.LobbyObjects.Where(o => o.Place == place && o.Talk >= 0 && o.Lines.Length > 0).ToList();

        public static List<Talker> TalkersAt(string place)
        {
            var list = new List<Talker>();
            foreach (var t in Counters.TalkNpcs.Where(t => t.Place == place))
            {
                var spot = LobbyEdits.NpcsAt(place).FirstOrDefault(n => n.Id == LobbyEdits.NpcId(t.LobbyNpc))
                    ?? new Shops.Row { Id = "talk-" + t.Id, Place = place, Model = t.Model, Npc = t.Model, X = t.X, Y = t.Y, Z = t.Z, Ry = t.Ry };
                list.Add(new Talker { Npc = t, Spot = spot });
            }
            return list;
        }

        /// <summary>
        /// A person you talk to: TObjNpc params as a clerk's, but the second u16 is the talk number (the object keeps it at +0x248 and names
        /// its talk event by it, 82124F50), with a talk radius and can talk (+0x10) set.
        /// </summary>
        static void TalkerBody(RelWriter w, Talker t)
        {
            w.U16(t.Spot.Model);
            w.U16(t.Npc.Talk);
            w.F32(t.Npc.Radius);                // talk radius
            w.F32(0f);                          // walk radius
            w.Zero(4);                          // can walk, +0xD
            w.U8(1);                            // can talk
            w.Zero(3);
            w.Fill(ClerkBlank, 0xFF);
        }

        /// <summary>
        /// A full-game person's settings, with a talk number no one else needs. The game keeps one person a number in a place: each TObjNpc puts itself
        /// under its number (+2, 82124A48) and takes out whoever had it (8221FAF8), and the script turns talking on for whoever is there then
        /// (syscall 324: 8221FEC0). Extra Mode's silent people come last in the file, and the one numbered 1 took the type clerk's number on
        /// Guardians Colony 5 and in the three GUARDIANS branches, so she could not be talked to. A person with no lines here steps aside. Added 2026-12-23.
        /// </summary>
        static byte[] KeepTalkNumber(Zones.LobbyObject o, List<Zones.LobbyObject> people, List<Talker> talkers)
        {
            const int NumberAt = 2, Spare = 900;
            if (o.Class != ClerkClass || o.Type != ClerkType || o.Params.Length < NumberAt + 2 || o.Talk >= 0 && o.Lines.Length > 0) return o.Params;
            var needed = new HashSet<int>(talkers.Select(t => t.Npc.Talk).Concat(people.Where(x => x.Talk >= 0 && x.Lines.Length > 0).Select(x => x.Talk)));
            if (!needed.Contains(o.Params[NumberAt] << 8 | o.Params[NumberAt + 1])) return o.Params;
            int free = Enumerable.Range(Spare, 1000).Where(n => !needed.Contains(n)).ElementAt(people.IndexOf(o));
            var b = (byte[])o.Params.Clone();
            b[NumberAt] = (byte)(free >> 8);
            b[NumberAt + 1] = (byte)free;
            return b;
        }

        /// <summary>
        /// A shop counter (82122008): its reach, the camera's points in the clerk's own space, the clerk, its greeting, the shop and the kind of menu.
        /// The counter names its clerk by npc number (= model) in a signed byte (82121DF0). A model above 127, or one another clerk of the place
        /// also wears (the game takes whichever object 1800 + it it finds: 0.6.101 linked the first wearer, and its camera sometimes turned to the
        /// other one), goes out with no clerk (0xFF): 82121DF0 then hands the counter's own object (+0x1DC), so the camera is in the counter's
        /// space, and its points move back by where the counter stands from its clerk, to frame the same.
        /// </summary>
        static void ShopBody(RelWriter w, Shops.Row r, bool linked)
        {
            w.F32(r.Radius);
            // creator 2026-11-21 ("fix the camera ... to always go to the npcs based on their position"): with the GRM clerks turned to face
            // +-90 (Lobby editor) the shop camera missed them, so the game places these points by position only, in the world's axes, not turned
            // with the object. The sheet's points are in the clerk's own space (the clerk facing +Z): turned here by the clerk's facing into the
            // world's axes, then (no clerk linked: the counter is what they hang from) less where the counter stands from the clerk. A clerk
            // facing 0 gets exactly the points it had.
            double t = r.Ry * Math.PI / 180, cos = Math.Cos(t), sin = Math.Sin(t);
            float ox = linked ? 0 : r.AtX - r.X, oy = linked ? 0 : r.AtY - r.Y, oz = linked ? 0 : r.AtZ - r.Z;
            for (int i = 0; i + 2 < r.Camera.Length; i += 3)
            {
                double cx = r.Camera[i], cz = r.Camera[i + 2];
                w.F32((float)(cx * cos + cz * sin) - ox);
                w.F32(r.Camera[i + 1] - oy);
                w.F32((float)(-cx * sin + cz * cos) - oz);
            }
            w.U8(linked ? (byte)r.Model : (byte)0xFF);
            w.U8((byte)r.Clerk);
            w.U16(r.Shop);
            w.U8((byte)(r.Menu != 0 ? r.Menu : r.Window));      // 5 weapon grinding (82358810); a buy and sell counter: its window's title (82357710; shops.json heading, added 2026-12-23)
            w.U8((byte)r.Title);                // the shop its clerk greets for (82357738); 0 reads "Debug"
            w.Zero(2);
            w.Fill(4, 0xFF);                    // no switches
        }

        /// <summary>A key's parameters: its kind and piece, then the flag it stays hidden behind (82119980, 821195F8).</summary>
        /// <summary>The way from one point to another, in degrees as the sheets' facings (0 = +Z).</summary>
        static float Facing(float dx, float dz) => dx == 0 && dz == 0 ? 0f : (float)(Math.Atan2(dx, dz) * 180 / Math.PI);

        /// <summary>
        /// A laser fence post (TObjFence, sheets/laser_fences.json): its model and wall model (single bytes, read as bytes, 82123A08), its pair (both
        /// posts of a fence share it, so the wall runs between them, 821238C8), no second pair, and the one switch that opens it.
        /// </summary>
        static void FenceBody(RelWriter w, Zones.Fence f, int pair)
        {
            int start = w.Position;
            w.U8((byte)f.Model);
            w.U8((byte)f.Wall);
            w.U16(0);
            w.U16(pair);
            w.U16(0xFFFF);
            w.U32(0);
            w.U16(f.Flag);
            w.Fill(start + FenceParams - w.Position, 0xFF);
        }

        /// <summary>
        /// A key terminal (object type 22): its model, the key kind it asks for (the game fills +0x0C with that kind's pieces from 8203C250), how
        /// close to stand (15, as every PSP terminal), and the switch it turns on: its fence's.
        /// </summary>
        static void TerminalBody(RelWriter w, Zones.Fence f)
        {
            int start = w.Position;
            w.U8((byte)f.TerminalModel);
            w.U8(0);
            w.U8((byte)f.Key);
            w.U8(1);
            w.U16(0);
            w.U16(1);
            w.F32(15f);
            w.Fill(0x10, 0xFF);                     // +0x0C the key's pieces: the game's own
            w.U16(f.Flag);                          // +0x1C what it turns on
            w.Fill(start + TerminalParams - w.Position, 0xFF);
        }

        /// <summary>
        /// A Map object's settings (sheets/map_objects.json, as the PSP's own most common ones): its model first, then the kind's defaults.
        /// Scenery (type 4): s16 model, 0, f32 size, 0, FF, 0. Checkpoint (49): model, where a player comes back (20, 0, -40 from it, facing 180).
        /// Healing pad (50) and PP refill (62): model, 0, 0. The rest FF.
        /// </summary>
        static void ThingBody(RelWriter w, Zones.Thing t, Zones.MapObjectKind k)
        {
            int start = w.Position;
            switch (k.ObjType)
            {
                case 4:
                    w.U16((ushort)t.Model); w.U16(0); w.F32(t.Scale > 0 ? t.Scale : 1f); w.U16(0); w.U8(0xFF); w.U8(0);
                    break;
                case 49:
                    w.U8((byte)t.Model); w.Zero(7); w.Fill(4, 0xFF); w.F32(20f); w.F32(0f); w.F32(-40f); w.F32(180f);      // no flag to wait for: up to 2026-12-25 it wrote 40, 0 there, flag 0x2800, which the game knows nothing of and leaves out (821B68D0 -> 821B6760: 0 to FF only)
                    break;
                default:                // 50 healing pad, 62 PP refill
                    w.U8((byte)t.Model); w.U8(0); w.U8(0);
                    break;
            }
            w.Fill(start + k.ParamSize - w.Position, 0xFF);
        }

        static void KeyBody(RelWriter w, Zones.Key k)
        {
            w.U8((byte)k.Kind);
            w.U8((byte)k.Piece);        // its piece of the kind (the table at 8203C250 gives each piece its flag): several keys to one door
            w.U8(0);
            w.U8(0);
            w.U16(k.ShowFlag);
            w.U16(0);
            w.U16(k.ShowFlag);
            for (int i = 0; i < KeyWaits; i++) w.U16(0xFFFF);
        }

        static void EntranceBody(RelWriter w, int entry, float walkIn)
        {
            w.U8((byte)entry);
            w.U8(0);
            w.U16(0);
            w.F32(walkIn);
            w.Zero(EntranceParams - 8);
        }

        static void Warp(RelWriter w, Zones.Map m)
        {
            w.U32(ThisQuest);
            w.U16(m.Zone);
            w.U16(m.MapId);
            w.U16(m.Entry);
            w.U16(0);
        }

        /// <summary>
        /// set_r0.rel for one zone: one object group per map, holding the spot players appear at.
        /// With a saved spot the entrance is that spot, so a player comes back where they left.
        /// A row in gone is finished: its box isn't placed, its spawn is, as the ones after it are numbered by it, but nothing wakes it.
        /// </summary>
        /// <summary>A partner the zone's script brings in on arriving (apc.create, then apc.team_into its seat): the mag (mag_evolution.json party).</summary>
        public sealed class PartnerCall { public int Npc, Slot; public float X, Y, Z, Dir; public bool Story; public Zones.Map Onward; public PartnerCall Next; }      // Next: another one called after it (story partners); Story: the block's staged scenes play first; Onward: then the game goes to this block by itself; Npc 0: nobody to call (added 2026-12-23)

        /// <summary>The zone of one block, that block as this run lays it out (MissionLayouts, added 2026-12-23).</summary>
        public static byte[] ZoneNbl(Zones.Map at, Character saved = null, ISet<string> gone = null, bool newCharacter = false, int music = -1, PartnerCall partner = null) =>
            ZoneNbl(at.Quest, at.Zone, saved, gone, newCharacter, music, partner, at);

        public static byte[] ZoneNbl(int questId, int zone, Character saved = null, ISet<string> gone = null, bool newCharacter = false, int music = -1, PartnerCall partner = null, Zones.Map block = null)
        {
            var homes = MapsOf(questId).Where(m => m.Zone == zone).ToList();
            var maps = MissionLayouts.In(homes, block);      // block: the one being made, as this run lays it out (added 2026-12-23)
            var staged = partner != null && partner.Story ? StoryScripts.At(block ?? maps[0]) : new List<StoryScripts.Scene>();      // the story's staged scenes (added 2026-12-23)
            var plays = StoryScripts.PlaysAt(block ?? maps[0], staged);      // the block's own event spots and routines (added 2026-12-23)
            var w = new RelWriter();
            int root = w.Position;
            w.U16(maps[0].Area);
            w.U16(maps.Count);
            w.Ptr(root + 8);

            int mapsAt = w.Position;
            for (int i = 0; i < maps.Count; i++)
            {
                w.U16(maps[i].MapId);
                w.U16(1);
                w.U32(0);                           // group pointer, patched below
                w.U32(0);
            }
            for (int i = 0; i < maps.Count; i++)
            {
                var m = maps[i];
                w.PatchPtr(mapsAt + i * 12 + 4, w.Position);
                w.Fill(4, 0xFF);
                w.Zero(18);
                w.U16(0xFFFF);
                w.U32(0);
                w.U32(0);
                var objects = Zones.Objects.Where(o => o.Place == m.Id).ToList();
                w.U16(0);
                var doors = Zones.Doors.Where(d => d.Place == m.Id && (d.Only == "always" || d.Only == "new-character" && newCharacter)).ToList();      // doors.json only
                var spawns = Zones.Spawns.Where(s => s.Place == m.Id).ToList();
                var boxes = BoxesAt(m.Id).Where(b => !(gone?.Contains(b.Id) ?? false)).ToList();
                var markers = ShowSpawners ? spawns : new List<Zones.Spawn>();
                var mapDoors = Zones.MapDoors.Where(d => d.Place == m.Id).ToList();
                var transporters = Zones.Transporters.Where(t => t.Place == m.Id).ToList();      // party teleporters (added 2026-12-12)
                var dressers = Zones.DressingRooms.Where(d => d.Place == m.Id && !(d.Only == "after-class" && newCharacter)).ToList();      // dressing rooms (added 2026-12-20)
                var raws = Zones.LobbyObjects.Where(o => o.Place == m.Id).ToList();      // the full game's own people and fittings (lobby_objects.json, added 2026-12-21)
                if (i == 0) raws.AddRange(staged.Concat(plays).SelectMany(x => x.Objects));      // a staged scene's position flags, camera points and people (added 2026-12-23)
                var goals = Zones.BlockDoors.Where(d => d.Place == m.Id && !transporters.Any(t => t.Door == d.Id)).ToList();      // a door a teleporter replaces: its goal left out (its warp row stays)
                var arrivals = Zones.BlockDoors.Where(d => d.To == homes[i].Id && d.Entry != m.Entry && !MissionLayouts.IsLayout(d.Place)).ToList();
                var keys = Zones.Keys.Where(k => k.Place == m.Id && !(gone?.Contains(k.Id) ?? false)).ToList();
                var shops = ShopsAt(m.Id);
                var npcs = ImportedMissions.NpcsAt(m.Id).Concat(LobbyEdits.NpcsAt(m.Id)).ToList();     // the Level Editor's people (a mission's, the Lobby editor's): a clerk with no shop
                var talkers = TalkersAt(m.Id);                                                          // talk_npcs.json: people you talk to (one of the Lobby editor's NPCs stands in for its own)
                npcs.RemoveAll(n => talkers.Any(t => n.Id == LobbyEdits.NpcId(t.Npc.LobbyNpc)));
                var pads = Zones.Teleporters.Where(t => t.Place == m.Id).ToList();
                var bosses = Zones.Bosses.Where(b => b.Place == m.Id).ToList();
                var fences = Zones.Fences.Where(f => f.Place == m.Id).ToList();
                var things = Zones.Things.Where(t => t.Place == m.Id && Zones.MapObjectKinds.Any(k => k.Id == t.Kind && k.Tool == "object")).ToList();
                things.RemoveAll(t => IsCheckpoint(t) && raws.Any(r => r.Type == CheckpointType && Math.Abs(r.X - t.X) < 2 && Math.Abs(r.Z - t.Z) < 2));      // Sega's own checkpoint stands there (added 2026-12-25)
                int setObjects = raws.Count + dressers.Count + transporters.Count + things.Count + fences.Count * 2 + fences.Count(f => f.TerminalModel >= 0) + npcs.Count + talkers.Count + bosses.Count + pads.Count + shops.Count * 2 + objects.Count + doors.Count + goals.Count + keys.Count + arrivals.Count + spawns.Count + boxes.Count + markers.Count + mapDoors.Count + 1;
                w.U16(setObjects);
                if (i == 0)      // the play's objects come last, and the game names an object by its place in this list (added 2026-12-24)
                {
                    var own = plays.SelectMany(x => x.Objects).ToList();
                    PlayNumbers[m.Id] = Enumerable.Range(0, own.Count).ToDictionary(n => setObjects - own.Count + n, n => own[n]);
                    LastNamed = new Named { Numbers = PlayNumbers[m.Id] };
                }
                int firstObject = w.Position + 4;
                w.Ptr(w.Position + 4);

                int entranceParams = Standard(w, EntranceClass, EntranceType, saved?.X ?? m.X, saved?.Y ?? m.Y, saved?.Z ?? m.Z, 0, saved?.Dir ?? m.Dir, 0, EntranceParams);
                var arrivalParams = arrivals.Select(d => Standard(w, EntranceClass, EntranceType, d.ArriveX, d.ArriveY, d.ArriveZ, 0, d.ArriveDir, 0, EntranceParams)).ToList();
                var cubeParams = objects.Select(o => Standard(w, o.Class, o.Type, o.X, o.Y, o.Z, o.Rx, o.Ry, o.Rz, CubeParams)).ToList();
                var doorParams = doors.Select(d => Standard(w, DoorClass, DoorType, d.X, d.Y, d.Z, d.Rx, d.Ry, d.Rz, DoorParams)).ToList();
                var spawnParams = spawns.Select(s => Standard(w, 0, SpawnTypes[s.Size], s.X, s.Y, s.Z, s.Rx, s.Ry, s.Rz, SpawnParams, s.Slot)).ToList();
                var boxParams = boxes.Select(b => Standard(w, 0, BoxType, b.X, b.Y, b.Z, 0, b.Ry, 0, BoxParams, b.Slot)).ToList();
                var markerParams = markers.Select(s => Standard(w, 0, MarkerType, s.X, s.Y, s.Z, 0, 0, 0, MarkerParams)).ToList();
                var mapDoorParams = mapDoors.Select(d => Standard(w, 0, MapDoorType, d.X, d.Y, d.Z, 0, d.Ry, 0, MapDoorParams)).ToList();
                // Objects are made in this order (82267xxx) and a block door takes a number from the run enemies are numbered in, so it stays behind the spawns.
                var goalParams = goals.Select(d => Standard(w, DoorClass, DoorType, d.X, d.Y, d.Z, 0, d.Ry, 0, DoorParams)).ToList();
                var keyParams = keys.Select(k => Standard(w, 0, KeyType, k.X, k.Y, k.Z, 0, 0, 0, KeyParams)).ToList();
                var clerkParams = shops.Select(r => Standard(w, ClerkClass, ClerkType, r.X, r.Y, r.Z, 0, r.Ry, 0, ClerkParams)).ToList();
                var shopParams = shops.Select(r => Standard(w, ShopClass, ShopType, r.AtX, r.AtY, r.AtZ, 0, r.Ry, 0, ShopParams)).ToList();
                var npcParams = npcs.Select(r => Standard(w, ClerkClass, ClerkType, r.X, r.Y, r.Z, 0, r.Ry, 0, ClerkParams)).ToList();
                var talkerParams = talkers.Select(t => Standard(w, ClerkClass, ClerkType, t.Spot.X, t.Spot.Y, t.Spot.Z, 0, t.Spot.Ry, 0, ClerkParams)).ToList();
                var padParams = pads.Select(t => Standard(w, 0, PadType, t.X, t.Y, t.Z, 0, t.Ry, 0, PadParams)).ToList();     // last, so no number in the enemies' run moves
                var bossParams = bosses.Select(b => Standard(w, 0, BossType, b.X, b.Y, b.Z, 0, b.Ry, 0, BossParams, b.Slot)).ToList();
                // laser fences last of all: two posts a fence (each facing the other), then the terminals
                var postParams = fences.SelectMany(f => new[] {
                    Standard(w, 0, FenceType, f.AX, f.AY, f.AZ, 0, Facing(f.BX - f.AX, f.BZ - f.AZ), 0, FenceParams),
                    Standard(w, 0, FenceType, f.BX, f.BY, f.BZ, 0, Facing(f.AX - f.BX, f.AZ - f.BZ), 0, FenceParams) }).ToList();
                var terminalFences = fences.Where(f => f.TerminalModel >= 0).ToList();      // a fight fence has none (added 2026-12-21)
                var terminalParams = terminalFences.Select(f => Standard(w, 0, TerminalType, f.TX, f.TY, f.TZ, 0, f.TRy, 0, TerminalParams)).ToList();
                var thingKinds = things.Select(t => Zones.MapObjectKinds.First(k => k.Id == t.Kind)).ToList();
                var thingParams = things.Select((t, i) => Standard(w, 0, thingKinds[i].ObjType, t.X, t.Y, t.Z, 0, t.Ry, 0, thingKinds[i].ParamSize)).ToList();     // the Map objects: after everything else
                var transporterParams = transporters.Select(t => Standard(w, 0, TransporterType, t.X, t.Y, t.Z, 0, t.Ry, 0, TransporterParams)).ToList();     // last of all: its mark word is the game's running count, so nothing before it moves
                var dresserParams = dressers.Select(d => Standard(w, DressRoomClass, DressRoomType, d.X, d.Y, d.Z, 0, d.Ry, 0, DressRoomParams)).ToList();     // after the teleporters, so no running number moves (added 2026-12-20)
                var rawParams = raws.Select(o => Standard(w, o.Class, o.Type, o.X, o.Y, o.Z, o.Rx, o.Ry, o.Rz, o.Params.Length)).ToList();     // last of all, so no running number moves (added 2026-12-21)

                if (i == 0 && (LastNamed.Numbers.Count > 0 || things.Any(IsCheckpoint)))      // the words and hit numbers of the play's objects: counted over the list just written
                {
                    int word = 0, handle = FirstHandle;
                    var points = things.Where(t => IsCheckpoint(t)).Select(t => (t.X, t.Y, t.Z)).Concat(raws.Where(r => r.Type == CheckpointType).Select(r => (r.X, r.Y, r.Z))).ToList();
                    for (int n = 0; n < setObjects; n++)
                    {
                        int type = w.U16At(firstObject + n * ObjectSize + 0xE);
                        LastNamed.Numbers.TryGetValue(n, out var o);
                        if (Takes.TryGetValue(type, out int takes))
                        {
                            if (o != null) LastNamed.Handles[(uint)handle] = o;
                            handle += takes;
                        }
                        if (!Marked.Contains(type)) continue;
                        if (word < Marks && o != null) LastNamed.Words[o] = word;
                        if (word < Marks && type == CheckpointType && LastNamed.Checkpoints.Count < points.Count)
                        {
                            var at = points[LastNamed.Checkpoints.Count];
                            LastNamed.Checkpoints.Add((word, at.X, at.Y, at.Z));
                        }
                        word++;
                    }
                }

                w.PatchPtr(entranceParams, w.Position);
                EntranceBody(w, m.Entry, saved != null ? 0f : EntranceWalkIn);
                for (int a = 0; a < arrivals.Count; a++)
                {
                    w.PatchPtr(arrivalParams[a], w.Position);
                    EntranceBody(w, arrivals[a].Entry, EntranceWalkIn);
                }
                for (int o = 0; o < objects.Count; o++)
                {
                    w.PatchPtr(cubeParams[o], w.Position);
                    w.U8((byte)objects[o].I);
                    w.U8((byte)objects[o].Entry);
                    w.U16(0);
                    w.Fill(CubeParams - 4, 0xFF);
                }
                for (int d = 0; d < doors.Count; d++)
                {
                    w.PatchPtr(doorParams[d], w.Position);
                    DoorBody(w, doors[d].Counter, 1, doors[d].Anim, doors[d].Entry, doors[d].Box, doors[d].Move, doors[d].CameraBox, doors[d].CameraMove, button: doors[d].Button);
                }
                for (int s = 0; s < spawns.Count; s++)
                {
                    w.PatchPtr(spawnParams[s], w.Position);
                    SpawnBody(w, spawns[s], (gone?.Contains(spawns[s].Id) ?? false) ? 0f : spawns[s].Trigger);
                }
                for (int b = 0; b < boxes.Count; b++)
                {
                    w.PatchPtr(boxParams[b], w.Position);
                    BoxBody(w, boxes[b], m.File);
                }
                foreach (int at in markerParams)
                {
                    w.PatchPtr(at, w.Position);
                    w.Zero(MarkerSizeAt);
                    w.F32(1f);
                    w.Zero(MarkerParams - MarkerSizeAt - 4);
                }
                for (int d = 0; d < mapDoors.Count; d++)
                {
                    w.PatchPtr(mapDoorParams[d], w.Position);
                    MapDoorBody(w, mapDoors[d]);
                }
                for (int d = 0; d < goals.Count; d++)
                {
                    w.PatchPtr(goalParams[d], w.Position);
                    DoorBody(w, goals[d].Number, 0, goals[d].Anim, 0, goals[d].Box, goals[d].Move, goals[d].CameraBox, goals[d].CameraMove,
                        ImportedMissions.GoalFlags.TryGetValue(goals[d].Id, out int waitsOn) ? waitsOn : 0xFFFF, goals[d].Button);
                }
                for (int k = 0; k < keys.Count; k++)
                {
                    w.PatchPtr(keyParams[k], w.Position);
                    KeyBody(w, keys[k]);
                }
                // every model worn in the place: a counter finds its clerk as object 1800 + model (82121DF0), and a townsperson or an NPC in the same model answers to it too (added 2026-12-23)
                var worn = shops.Select(o => o.Model).Concat(npcs.Select(o => o.Model)).Concat(talkers.Select(t => t.Spot.Model))
                    .Concat(raws.Where(o => o.Class == ClerkClass && o.Type == ClerkType && o.Params.Length > 1).Select(o => o.Params[0] << 8 | o.Params[1])).ToList();
                for (int c = 0; c < shops.Count; c++)
                {
                    w.PatchPtr(clerkParams[c], w.Position);
                    ClerkBody(w, shops[c]);
                    w.PatchPtr(shopParams[c], w.Position);
                    ShopBody(w, shops[c], shops[c].Model <= MaxLinkedClerk && worn.Count(n => n == shops[c].Model) == 1);
                }
                for (int c = 0; c < npcs.Count; c++)
                {
                    w.PatchPtr(npcParams[c], w.Position);
                    ClerkBody(w, npcs[c]);
                }
                for (int t = 0; t < talkers.Count; t++)
                {
                    w.PatchPtr(talkerParams[t], w.Position);
                    TalkerBody(w, talkers[t]);
                }
                for (int t = 0; t < pads.Count; t++)
                {
                    w.PatchPtr(padParams[t], w.Position);

                    PadBody(w, pads[t]);
                }
                for (int b = 0; b < bosses.Count; b++)
                {
                    w.PatchPtr(bossParams[b], w.Position);
                    BossBody(w, bosses[b]);
                }
                for (int f = 0; f < fences.Count; f++)
                    for (int post = 0; post < 2; post++)
                    {
                        w.PatchPtr(postParams[2 * f + post], w.Position);
                        FenceBody(w, fences[f], f);
                    }
                for (int f = 0; f < terminalFences.Count; f++)
                {
                    w.PatchPtr(terminalParams[f], w.Position);
                    TerminalBody(w, terminalFences[f]);
                }
                for (int t = 0; t < things.Count; t++)
                {
                    w.PatchPtr(thingParams[t], w.Position);
                    ThingBody(w, things[t], thingKinds[t]);
                }
                for (int t = 0; t < transporters.Count; t++)
                {
                    w.PatchPtr(transporterParams[t], w.Position);
                    TransporterBody(w, transporters[t]);
                }
                for (int d = 0; d < dressers.Count; d++)
                {
                    w.PatchPtr(dresserParams[d], w.Position);
                    DresserBody(w, dressers[d]);
                }
                for (int o = 0; o < raws.Count; o++)
                {
                    w.PatchPtr(rawParams[o], w.Position);
                    foreach (var b in KeepTalkNumber(raws[o], raws, talkers)) w.U8(b);      // the full game's own bytes (no pointers in these types' settings)
                }
            }

            var files = new List<NblFile> { new NblFile { Name = "set_r0.rel", Data = w.Finish(root), Pointers = w.Pointers } };
            foreach (var m in maps)
            {
                var spawns = Zones.Spawns.Where(s => s.Place == m.Id).ToList();
                if (spawns.Count > 0) files.Add(EnemyYnr(m, spawns));
            }
            int track = music >= 0 ? music : maps[0].Music;       // music: the mission's own choice in MongoDB (0 = none), or -1 for the zones sheet's
            if (track > 0 && !TrackInGame(track)) track = 0;      // a track whose file the game lacks (the full game's, before the DLC Importer copies it): none, added 2026-12-21
            if (track > 0 || partner != null || plays.Any(p => p.Routines.Length > 0) || GoesOnAt(maps[0]).Any() || homes.Any(m => m.Kind == "room" || TalkersAt(m.Id).Count > 0 || SpeakersAt(m.Id).Count > 0 || CaptionsAt(m.Id).Count > 0 || Zones.StoryScenes.Any(x => x.Place == m.Id)))
            {
                var texts = new List<string> { maps[0].Name };
                StoryScripts.AddTexts(staged.Concat(plays).ToList(), texts);      // at the numbers the scenes' routines use (added 2026-12-23)
                files.Add(new NblFile { Name = "script.bin", Data = ZoneScript(track, homes, texts, partner, staged, plays) });     // music, the people you talk to, the mag's Talk
                files.Add(new NblFile { Name = "text.bin", Data = CounterFiles.Text(texts) });     // the script runs only when the zone has a text.bin too (82308A7C); its talk lines too
            }
            return Nbl.Pack(files);
        }

        static uint Bits(float f) => BitConverter.ToUInt32(BitConverter.GetBytes(f), 0);

        const int PlayPrm = 240, FadeIn = 232, FadeOut = 233, CutInChat = 109;      // movie.play_prm(id, fade), direction.fade_in(frames) / fade_out(n), mes.cut_in_chat (the full game's story scripts), added 2026-12-21
        const int PlayBgm = 253;        // sound.play_bgm: syscall table 82741710 numbered from 100 (822EBCE0), entry 153 = 822F85B0, track = second pop x 1000 + first pop

        /// <summary>
        /// A zone's script.bin that starts its music (sheets/music.json): EVENT.entr_zone, EVENT.entr_unit and EVENT.entr_unit&lt;map&gt; (82306CD8, 82306D50)
        /// each push 0, push the track and call sound.play_bgm; the same track again doesn't restart it. A map's people you talk to (talk_npcs.json)
        /// are turned on in its entr_unit and each gets its EVENT.coli_unit&lt;map&gt;_npc&lt;talk&gt; (TalkScript), its lines added to texts (text.bin).
        /// Your Room gets EVENT.p_robo, the mag's Talk (TalkScript.MagTalk, sheets/mag_talk.json); with no music its entr events only return.
        /// TSB2 as the original server's compiler wrote it (EGS egs_script_compiler), in the 360's byte order: 825A4128 reads the words natively and the routine kind as a byte.
        /// A lobby zone's flags have bit 8 set, so 82308A7C unpacks it first: {u32 size, u32 packed size, 5 words} then PRS (825FB768).
        /// </summary>
        static byte[] ZoneScript(int track, List<Zones.Map> maps, List<string> texts, PartnerCall partner = null, List<StoryScripts.Scene> staged = null, List<StoryScripts.Scene> plays = null)
        {
            plays = plays ?? new List<StoryScripts.Scene>();
            var events = new List<string> { "EVENT.entr_zone", "EVENT.entr_unit" };
            events.AddRange(maps.Select(m => "EVENT.entr_unit" + m.MapId.ToString("0000")));
            var names = new List<string>();                                          // the game's own routines called by name (0x60): the names table after the routines
            var links = new Dictionary<int, List<uint[]>>();                         // per event: {name's index, the operand's word} (added 2026-12-21)
            void Link(int ev, int word, string routine)
            {
                int n = names.IndexOf(routine);
                if (n < 0) { names.Add(routine); n = names.Count - 1; }
                if (!links.ContainsKey(ev)) links[ev] = new List<uint[]>();
                links[ev].Add(new[] { (uint)n, (uint)word });
            }
            var codes = new List<List<uint>>();
            void Routine(CasinoScript.Routine r)          // a routine that calls by name, for the event just added
            {
                foreach (var l in r.Links) Link(events.Count - 1, l.Key, l.Value);
                codes.Add(r.Words);
            }
            for (int e = 0; e < events.Count; e++)
            {
                var code = track > 0 ? new List<uint> { 0x02, 0, 0x02, (uint)track, 0x61, PlayBgm } : new List<uint>();     // push 0, push track, syscall
                if (e >= 2)                                                                     // arriving in this map: its people may be talked to (a boss plays its own scenes, BossBody; until 2026-12-23 the script did)
                {
                    foreach (var t in TalkersAt(maps[e - 2].Id))
                        code.AddRange(new uint[] { 0x02, (uint)t.Npc.Talk, 0x61, TalkScript.TalkOn });
                    foreach (var o in SpeakersAt(maps[e - 2].Id))
                        code.AddRange(new uint[] { 0x02, (uint)o.Talk, 0x61, TalkScript.TalkOn });
                    foreach (var scene in e == 2 && staged != null ? staged : new List<StoryScripts.Scene>())      // staged scenes: its own routine, then the player back at the entrance (added 2026-12-23)
                    {
                        Link(e, code.Count + 1, "SCN." + scene.Id);
                        code.AddRange(new uint[] { 0x4C, 0xFFFFFFFF });
                    }
                    if (e == 2 && staged != null && staged.Count > 0) code.AddRange(AfterScenes(maps[0], staged, partner?.Onward));
                    foreach (var sc in Zones.StoryScenes.Where(x => x.Kind != StoryScripts.Kind && x.Place == maps[e - 2].Id))      // the full game's story movies and chats (story_scenes.json), added 2026-12-21
                        code.AddRange(SceneWords(sc, texts, (word, routine) => Link(e, code.Count + word, routine)));
                    foreach (var o in CaptionsAt(maps[e - 2].Id))      // a name board's words: obj.set_caption(text, slot), called by name (0x60 and a link), as the full game's cwLobbyNameBoardSet does (added 2026-12-21)
                    {
                        int t = texts.IndexOf(o.Caption);
                        if (t < 0) { texts.Add(o.Caption); t = texts.Count - 1; }
                        code.AddRange(new uint[] { 0x02, (uint)t, 0x02, o.Params[0x10] });
                        Link(e, code.Count + 1, "obj.set_caption");
                        code.AddRange(new uint[] { 0x60, 0xFFFFFFFF });
                    }
                    if (partner != null && partner.Onward == null && maps[e - 2].Kind == MissionKind)        // apc.create(npc, x, y, z, angle), then apc.team_into(seat): the game's own partner (822EE4D0, 822EE760)
                        for (var one = partner; one != null; one = one.Next) if (one.Npc > 0)      // each in turn: the call waits for its 100F (added 2026-12-23)
                            code.AddRange(new uint[] { 0x02, (uint)one.Npc, 0x03, Bits(one.X), 0x03, Bits(one.Y), 0x03, Bits(one.Z), 0x03, Bits(one.Dir),
                                0x61, (uint)Generated.MagActs.PartyCreateSyscall, 0x02, (uint)one.Slot, 0x61, (uint)Generated.MagActs.PartyTeamSyscall });
                    foreach (var play in e == 2 && partner?.Onward == null ? plays.Where(p => p.Routines.Length > 0).ToList() : new List<StoryScripts.Scene>())      // the block's own play begins once the scene is over and the partners are there (added 2026-12-23)
                    {
                        Link(e, code.Count + 1, "SCN." + play.Id);
                        code.AddRange(new uint[] { 0x4C, 0xFFFFFFFF });
                    }
                    if (partner?.Onward == null && maps[e - 2].Kind == MissionKind && HasScene(maps[e - 2].Id))      // the scene is over, or there was none this time: its enemies may come (added 2026-12-25)
                        code.AddRange(new uint[] { 0x02, (uint)maps[e - 2].MapId, 0x02, SceneOver, 0x61, UnitFlagOn });
                }
                code.Add(0x00);                                                                 // return
                codes.Add(code);
            }
            foreach (var m in maps)
                foreach (var t in TalkersAt(m.Id))
                {
                    events.Add("EVENT.coli_unit" + m.MapId.ToString("0000") + "_npc" + t.Npc.Talk.ToString("000"));
                    codes.Add(TalkScript.Talk(t.Npc, m, texts));
                }
            foreach (var m in maps)
                foreach (var o in SpeakersAt(m.Id))
                {
                    events.Add("EVENT.coli_unit" + m.MapId.ToString("0000") + "_npc" + o.Talk.ToString("000"));
                    string role = CasinoScript.RoleOf(o.Id);      // the casino's people have more to say (added 2026-12-23)
                    if (role == null) { codes.Add(TalkScript.Lines(o.Talk, o.Lines, texts)); continue; }
                    Routine(CasinoScript.Person(role, o.Talk, o.Lines[0], texts));
                }
            foreach (var m in maps)                        // the casino's machines and roulette floor: areas that run a script (added 2026-12-23)
                foreach (var a in CasinoScript.Areas(m.Id))
                {
                    events.Add("EVENT.coli_unit" + m.MapId.ToString("0000") + "_obje" + a.Key.ToString("000"));
                    Routine(a.Value(texts));
                }
            if (maps.Any(m => m.Kind == "room"))           // Your Room: the mag's Talk (sheets/mag_talk.json), which the game runs as EVENT.p_robo (823075F8)
            {
                events.Add(Generated.MagTalk.Event);
                codes.Add(TalkScript.MagTalk(texts));
                events.Add(Generated.VisionPhoneSheet.Event);      // the Vision phone's Help (added 2026-12-24)
                codes.Add(TalkScript.PhoneHelp(texts));
            }
            var kinds = new Dictionary<int, char>();      // the staged scenes' own routines and variables, each name once (added 2026-12-23)
            foreach (var goal in GoesOnAt(maps[0]))      // the fight is won: on to the next block without a warp to look for (added 2026-12-23)
            {
                events.Add("EVENT.unit" + maps[0].MapId.ToString("0000") + "_flag" + ImportedMissions.GoalFlags[goal.Id].ToString("000") + "_on");
                Routine(GoOn(goal));
            }
            foreach (var r in (staged ?? new List<StoryScripts.Scene>()).Concat(plays).SelectMany(x => x.Routines))
            {
                if (events.Contains(r.Name)) continue;
                events.Add(r.Name);
                if (r.Kind != 'L') kinds[events.Count - 1] = r.Kind;
                foreach (var l in r.Links) Link(events.Count - 1, l.Key, l.Value);
                codes.Add(r.Words.ToList());
            }
            if (GoesOnAt(maps[0]).Any() && !events.Contains("wait.frame_sync"))      // Sega's shared routine as its scripts carry it: counts the frames given to it down by system.frame_adjust (added 2026-12-23)
            {
                events.Add("wait.frame_sync");
                Routine(new CasinoScript.Routine { Words = new List<uint> { 0x60, 0xFFFFFFFF, 0x1A, 0x02, 0, 0x15, 0x2D, 4, 0x0F, 0x55, 0x2C, 2, 0x2C, 2, 0x2C, unchecked((uint)-14), 0x1B, 0 },
                    Links = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(1, "system.frame_adjust") } });
            }
            var routines = new List<byte>();
            for (int e = 0; e < events.Count; e++)
            {
                var code = codes[e];
                var mine = links.TryGetValue(e, out var l) ? l : new List<uint[]>();
                int size = 4 + 32 + 12 + code.Count * 4 + mine.Count * 8;
                Be(routines, e == events.Count - 1 ? 0u : (uint)(routines.Count + size));
                var name = new byte[32];
                System.Text.Encoding.ASCII.GetBytes(events[e]).CopyTo(name, 0);
                routines.AddRange(name);
                Be(routines, (uint)code.Count * 4);
                routines.AddRange(new byte[] { (byte)(kinds.TryGetValue(e, out char kind) ? kind : 'L'), 0, 0, 0 });
                Be(routines, (uint)mine.Count);                     // its links (calls by name), after the code
                foreach (var c in code) Be(routines, c);
                foreach (var k in mine) { Be(routines, k[0]); Be(routines, k[1]); }
            }
            var tsb = new List<byte>(System.Text.Encoding.ASCII.GetBytes("TSB2"));
            Be(tsb, (uint)routines.Count);                          // the names of called functions follow the routines, 32 bytes each
            Be(tsb, (uint)names.Count * 32);
            tsb.AddRange(routines);
            foreach (var n in names) { var nb = new byte[32]; System.Text.Encoding.ASCII.GetBytes(n).CopyTo(nb, 0); tsb.AddRange(nb); }

            var packed = staged != null && staged.Count > 0 || plays.Count > 0 ? NpcViewer.PrsPack.Pack(tsb.ToArray()) : Prs(tsb.ToArray());      // a staged scene's script is long: really packed, so the zone stays under the 61 KB the game has taken before (added 2026-12-23)
            var file = new List<byte>();
            Be(file, (uint)tsb.Count);
            Be(file, (uint)packed.Length);
            file.AddRange(new byte[20]);
            file.AddRange(packed);
            while (file.Count % 4 != 0) file.Add(0);
            return file.ToArray();
        }

        /// <summary>The ways on of a block that take the player along by themselves (a door's goesOn; ImportedMissions.GoesOn), added 2026-12-23.</summary>
        static IEnumerable<Zones.BlockDoor> GoesOnAt(Zones.Map m) => Zones.BlockDoors.Where(d => d.Place == m.Id && ImportedMissions.GoesOn.ContainsKey(d.Id) && ImportedMissions.GoalFlags.ContainsKey(d.Id));

        /// <summary>
        /// Sega's EVENT.unit3130_flag100_on (The Mask 1, after the Vol Brothers): wait, controls off, the picture dark over 15 frames, wait 15 and 30, then
        /// player.change_unit(me, zone, map, entry) and the controls back. The flag is the way on's own, which the server sets as the fight or the boss falls.
        /// </summary>
        static CasinoScript.Routine GoOn(Zones.BlockDoor goal)
        {
            const uint ChangeUnit = 152;
            var to = Zones.Maps.First(m => m.Id == goal.To);
            var w = new List<uint>();
            var links = new List<KeyValuePair<int, string>>();
            Action<uint> wait = n => { w.AddRange(new uint[] { 0x02, n, 0x4C, 0xFFFFFFFF }); links.Add(new KeyValuePair<int, string>(w.Count - 1, "wait.frame_sync")); };
            wait((uint)ImportedMissions.GoesOn[goal.Id]);
            w.AddRange(new uint[] { 0x61, TalkScript.PadOff, 0x02, 15, 0x61, FadeOut });
            wait(45);
            w.AddRange(new uint[] { 0x61, TalkScript.MyId, 0x02, (uint)to.Zone, 0x02, (uint)to.MapId, 0x02, 0, 0x61, ChangeUnit, 0x61, TalkScript.PadOn, 0 });
            return new CasinoScript.Routine { Words = w, Links = links };
        }

        /// <summary>After a block's staged scenes: their people off the screen, the player where the block starts, the picture and the controls back (added 2026-12-23).</summary>
        static uint[] AfterScenes(Zones.Map m, List<StoryScripts.Scene> staged, Zones.Map onward)
        {
            const uint CameraBehind = 363;      // the camera behind the player again (822F08C8 -> 821883A8, from the player's place and facing): the scene's own call comes before the player is moved, and the view stayed there (added 2026-12-23)
            const uint NpcsOff = 259, ChangeUnit = 152, Delete = 184, LastSeat = 5;      // render.npc_all_off and apc.delete (a party seat; an empty one is left alone, 822EE630), as the scenes call them
            var w = new List<uint>();
            for (uint i = 0; i < staged.SelectMany(x => x.Cast).Distinct().Count() && i < LastSeat; i++) w.AddRange(new uint[] { 0x02, LastSeat - i, 0x61, Delete });      // whoever the scene left standing
            if (staged.Any(x => x.Objects.Any(o => o.Class == ClerkClass && o.Type == ClerkType))) w.AddRange(new uint[] { 0x61, NpcsOff });
            if (onward != null)      // as the originals end: the picture dark, the controls back, player.change_unit(me, zone, map, entry) (822F67C8, C2S 0807)
            {
                w.AddRange(new uint[] { 0x02, 0, 0x61, FadeOut, 0x61, TalkScript.PadOn, 0x61, TalkScript.MyId, 0x02, (uint)onward.Zone, 0x02, (uint)onward.MapId, 0x02, 0, 0x61, ChangeUnit });
                return w.ToArray();
            }
            w.AddRange(new uint[] { 0x61, TalkScript.MyId, 0x03, Bits(m.X), 0x03, Bits(m.Y), 0x03, Bits(m.Z), 0x03, Bits(m.Dir), 0x61, TalkScript.SetPos, 0x55, 0x61, CameraBehind, 0x02, 30, 0x61, FadeIn, 0x61, TalkScript.PadOn });
            return w.ToArray();
        }

        static void Be(List<byte> b, uint v) { b.Add((byte)(v >> 24)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 8)); b.Add((byte)v); }

        /// <summary>PRS with literals only: a control bit 1 before each byte (bits low first, a control byte where the next bit is needed), then 0, 1 and a zero offset to end.</summary>
        static byte[] Prs(byte[] data)
        {
            var o = new List<byte>();
            int ctrlAt = -1, bit = 8;
            Action<int> put = v =>
            {
                if (bit == 8) { ctrlAt = o.Count; o.Add(0); bit = 0; }
                if (v != 0) o[ctrlAt] |= (byte)(1 << bit);
                bit++;
            };
            foreach (var b in data) { put(1); o.Add(b); }
            put(0); put(1);
            o.Add(0); o.Add(0);
            return o.ToArray();
        }
    }
}
