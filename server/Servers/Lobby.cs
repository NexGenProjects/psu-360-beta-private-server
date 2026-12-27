using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>One shared instance of a zone: who is in it, and passing what one player does on to the others.</summary>
    public sealed partial class Lobby
    {
        public const int BlockSize = 0x2CC, ExtraSize = 0x4C;
        const int SaveEverySeconds = 30, UsePosOff = 0x12;
        const int StateBytes = 0x4000, StateRow = 0x10;
        const int FirstEnemyId = 0x400, HitSize = 0x50, HitsAt = 0x38, MaxHits = 78, ResultSize = 0x68;
        const uint Hurt = 1, Missed = 0x10, Dead = 0x20000, Healed = 0x80000, Critical = 0x400000;
        const uint ShowDamage = 0x1200, ShowHeal = 0x1400;      // the attack's flags: without these the game draws no number (82334FC0), white for damage, green for healing
        const int HitFlagsAt = 0x54;
        const int HitPlaceAt = 0x30, HitWeaponAt = 0x14, ChargeShift = 16;
        const uint NoWeapon = 0xFFFFFFFF;
        const double ItemHitSeconds = 3;        // the item's hit came 0.03 s after its use in every 0.6.87 log
        const double CastHitSeconds = 6;        // a technic's hit on a player counts as the one cast this long before
        const uint PhotonCharge = 0x0302, GunDrawnBit = 2;
        const byte ActEquip = 1, ActUnequip = 2, ActDrop = 5, ActDropped = 0x10, ActPick = 6, ActUse = 7, ActUseItem = 8, ActSetTechnic = 3, ActPaletteRows = 4, ActPp = 0xA, PpIsTotal = 8, ActToBag = 0xB, MesetaCategory = BagFile.MesetaCategory;
        const byte PickOne = 1, PickSome = 2, PickRefused = 3, BagFull = 1;
        const uint NoId = 0xFFFFFFFF;
        const float Scatter = 8f;
        const byte PhaseCleared = 1, HasReward = 1;
        const int QuestOff = 0x18, ZoneOff = 0x1C, MapOff = 0x20, EntryOff = 0x24, StateOff = 0x28, DirOff = 0x2A, PosOff = 0x2C, CharOff = 0x50, StatsOff = 0x164, StatTableOff = 0x180;
        readonly List<Session> players = new List<Session>();
        readonly object gate = new object();
        readonly Zones.Map map;
        readonly byte[] questNbl, zoneNbl;
        readonly byte[] state = new byte[StateBytes];   // the instance's object states as the game sends them: spawns, enemies
        readonly Storage storage;
        readonly Dictionary<uint, Fighter> fighters = new Dictionary<uint, Fighter>();  // a mission's HP, by the game's object id
        readonly Random dice = new Random();
        static readonly bool GrindAlwaysFails = Environment.GetEnvironmentVariable("PSU_TEST_GRIND_FAIL") == "1";     // practice servers only (tools/grindbot.py's failure run)
        readonly Dictionary<uint, Ground> ground = new Dictionary<uint, Ground>();      // what lies on the floor, by the id the game knows it by
        Loot.Copy loot = Loot.TakeCopy();               // this instance's own loot tables: a mission's come from its rows in the database
        public Loot.Copy Drops { get { return loot; } set { loot = value; } }
        readonly Combat.Copy combat = Combat.TakeCopy();    // and its own enemy numbers and damage rules
        readonly Dictionary<string, List<uint>> spawnGroups = new Dictionary<string, List<uint>>();  // each spawn's enemies
        readonly List<Fighter> boxFighters = new List<Fighter>();     // the block's boxes, numbered by NumberBoxes
        uint boxBase;
        readonly byte[] marks = new byte[ZoneFiles.Marks * 4];         // the object marks (1212): bit 0 of a box's word = broken
        readonly HashSet<Fighter> marked = new HashSet<Fighter>();
        readonly Dictionary<Fighter, uint> boxNumbers = new Dictionary<Fighter, uint>();     // each placed box's word in the object marks
        int spawnCount;
        bool boxesBySlot;
        readonly HashSet<string> gone = new HashSet<string>();       // spawns, boxes and keys finished on an earlier visit
        readonly List<int> flags = new List<int>();                  // flags set in this copy, sent again to whoever comes in
        readonly HashSet<string> shown = new HashSet<string>();      // keys out in the open (and ways on that waited for a fight, ImportedMissions.GoalsAfter)
        readonly HashSet<string> opened = new HashSet<string>();     // keys used on their doors
        bool visited;
        const uint FlagOn = 0;                          // 823A5B40: 0 sets the bit, and a plain flag reads true with it set
        const uint FlagOff = 1;                         // the same routine: 1 clears it (added 2026-12-24)
        bool cleared;
        int knockouts;                                  // players who fell in this block, for the result window
        // A dropped item keeps its id in the bag of whoever picks it up, so it is small too (BagFile.NewId): 0x2000-0x7FFF, from a different
        // place each run so a bag rarely meets the same one twice (a repeat is renumbered at the next login, BagFile.Check).
        const int FirstGroundId = 0x2000, GroundIds = 0x6000;
        static int groundCount = new Random().Next(GroundIds);
        static uint NextGroundId()
        {
            var held = IdsHeldBesides(null);         // a picked-up item keeps its id: never one a player online holds
            uint id = 0;
            for (int tries = 0; tries < 64; tries++)
            {
                id = (uint)(FirstGroundId + (int)((uint)System.Threading.Interlocked.Increment(ref groundCount) % GroundIds));
                if (!held.Contains(id)) break;
            }
            return id;
        }

        /// <summary>Every item id the characters online hold, but this one's (BagFile.TakenElsewhere).</summary>
        public static HashSet<long> IdsHeldBesides(Character c)
        {
            var ids = new HashSet<long>();
            foreach (var o in Online())
                if (o.Character != null && o.Character != c)
                    foreach (var i in o.Character.Items.ToList()) ids.Add(i.Id);
            foreach (var o in Online()) if (o.Loan is LentTool lent) ids.Add(lent.Id);      // a lent tool's too, this one's own as well (added 2026-12-25)
            return ids;
        }

        readonly int music;             // the track this copy plays: a mission's own choice in MongoDB (0 = none), or -1 for the zones sheet's

        public Lobby(Zones.Map map, Storage storage, int music = -1)
        {
            this.map = map;
            this.storage = storage;
            this.music = music;
            questNbl = ZoneFiles.QuestNbl(map.Quest);
            ZoneFiles.LastNamed = null;
            zoneNbl = ZoneFiles.ZoneNbl(map, music: music);
            int slot = 0, level = ZoneFiles.EnemyLevelOf(map.Quest);
            boost = ZoneFiles.EnemyBoostOf(map.Quest);
            var fields = SpawnFields.At(map.Id, level);        // each row's own level and element, as the enemy file has them (added 2026-12-23)
            foreach (var spawn in Zones.Spawns.Where(x => x.Place == map.Id))
            {
                int n = 0;
                var ids = new List<uint>();
                foreach (var wave in spawn.Waves)
                    foreach (var line in wave.Enemies)
                    {
                        // the season's Rappy or Jaggo, at its row's own level and with its element (added 2026-12-23)
                        var e = SpawnFields.Dress(Combat.AtLevel(SeasonEnemies.Shown(combat.Enemies, combat.Enemies.First(x => x.Id == line.Enemy)), fields[line].Level), fields[line]);
                        for (int i = 0; i < line.Count; i++)
                        {
                            ids.Add((uint)(FirstEnemyId + slot + ++n));
                            int hp = Boosted(Combat.EnemyHp(combat, e));
                            fighters[ids.Last()] = new Fighter { Hp = hp, MaxHp = hp, Enemy = line.Enemy, Row = e, DamagePercent = boost.Damage, Level = fields[line].Level, Type = SpawnFields.FormAt(e.Row, Math.Max(1, fields[line].Level))?.Kind ?? -1 };
                        }
                    }
                spawnGroups[spawn.Id] = ids;
                slot += spawn.Size;
            }
            var boxes = ZoneFiles.BoxesAt(map.Id);
            boxBase = (uint)(FirstEnemyId + slot);
            spawnCount = Zones.Spawns.Count(x => x.Place == map.Id);
            boxesBySlot = Zones.Bosses.Any(b => b.Place == map.Id);
            boxFighters.AddRange(boxes.Select(box => new Fighter { Hp = box.Hits, Box = box }));
            NumberBoxes();
            flags.AddRange(Zones.Keys.Where(x => x.Place == map.Id).Select(x => x.IconFlag).Distinct());
            foreach (var kind in Zones.Keys.Where(x => x.Place == map.Id).Select(x => x.Kind).Distinct())       // 3 keys to a 4-piece kind: the piece no key is, green from the start
                for (int piece = 0; piece < ImportedMissions.PiecesOf(kind); piece++)
                    if (!Zones.Keys.Any(x => x.Place == map.Id && x.Kind == kind && x.Piece == piece)) flags.Add(ImportedMissions.PieceFlag(kind, piece));
            foreach (var k in Zones.Keys.Where(x => x.Place == map.Id && string.IsNullOrEmpty(x.After) && !ImportedMissions.KeyBoxes.ContainsKey(x.Id)))
            {
                shown.Add(k.Id);                    // a key lying there from the start (Mission Importer): out as the block loads
                flags.Add(k.ShowFlag);
            }
            var later = new HashSet<int>(Zones.Bosses.Where(b => b.Place == map.Id).Select(b => b.FlagDefeat).Concat(ImportedMissions.BoxesAfter.TryGetValue(map.Id, out int won) ? new[] { won } : new int[0]).Concat(Zones.MapDoors.Where(x => x.Place == map.Id && x.ClearFlag != 0).Select(x => x.ClearFlag)).Concat(boxes.Where(b => ImportedMissions.BoxWaits.Contains(map.Id + "|" + b.Id)).Select(b => b.ShowFlag)));      // and those a fight, a switch or another box brings out (added 2026-12-24)
            flags.AddRange(boxes.Where(x => x.ShowFlag != 0xFFFF).Select(x => x.ShowFlag).Distinct().Where(f => !later.Contains(f)));     // boxes appear as the map loads, except those waiting for a boss to fall

            named = ZoneFiles.LastNamed;
            foreach (int f in MissionSets.FlagsAt(MissionLayouts.Home(map).Id).Where(f => !flags.Contains(f))) flags.Add(f);      // Sega's own flags of the block that are on as one arrives (added 2026-12-25)
            foreach (var goal in Zones.BlockDoors.Where(x => x.Place == map.Id && ImportedMissions.WayOpen(x.Id, flags)).ToList())
                if (shown.Add(goal.Id)) flags.Add(ImportedMissions.GoalFlags[goal.Id]);

            string told = SpawnFields.Told(map.Id, level);
            if (told.Length > 0) Log.Info("enemies of " + map.Id + " at level " + level + ": " + told);
            Log.Info("lobby ready: " + map.Name + " (quest file " + questNbl.Length + " bytes, zone file " + zoneNbl.Length + " bytes)");
        }

        public int Count { get { lock (gate) return players.Count; } }
        public Zones.Map Map { get { return map; } }
        public Func<Session, string, bool> Command;     // a chat line the server acts on instead of passing on
        public Action Emptied;                          // a mission's last player left: its instance goes
        public Func<List<Session>> Mission;             // everyone in this mission, whichever block they're in
        public DateTime Started = DateTime.UtcNow;      // when the mission began, not this block
        public DateTime LastArrived = DateTime.MinValue;    // when the last player arrived here, or will (GameProtocolServer.WhenBlockFree: packets.json zone-start arrive_gap_ms)
        public List<Session> Players { get { lock (gate) return players.ToList(); } }
        public bool Debug;                              // debug_overlay
        public Func<List<Lobby>> Blocks;                // this mission's blocks, for the score at the clear
        public int Defeated { get { lock (gate) return fighters.Values.Distinct().Count(f => f.Enemy.Length > 0 && f.Hp == 0); } }     // a boss answers to several numbers (AddBoss)
        public int Knockouts { get { lock (gate) return knockouts; } }

        public bool HasPlayerFrom(string ip)
        {
            lock (gate) return players.Any(p => p.Conn.Remote.Address.ToString() == ip);
        }

        /// <summary>Sends everything the game needs to load this zone, in the order the original servers did.</summary>
        public void Enter(Session s, int entry = -1, bool sameQuest = false)
        {
            List<Session> others;
            s.Entry = entry < 0 ? map.Entry : entry;
            lock (s.BagLacks) { s.BagLacks.Clear(); s.PutBackHere.Clear(); }      // a new place: what the game holds is checked again from here
            s.Leaving = sameQuest;
            lock (gate)
            {
                if (map.Kind == ZoneFiles.MissionKind)
                {
                    if (s.TimedIn != s.Instance) { s.TimedIn = s.Instance; s.InMissionSince = DateTime.UtcNow; }      // how long they were in it counts for the PSP disc's rating (added 2026-12-25)
                    if (visited && players.Count == 0) Reopen();
                    visited = true;
                }
                s.Lid = FreeLid();
                var c = s.Character;
                if (c.Map != map.Id)
                {
                    Spot spot;
                    if (map.Kind != ZoneFiles.MissionKind && c.Spots.TryGetValue(SpotKey(s, map), out spot)) { c.X = spot.X; c.Y = spot.Y; c.Z = spot.Z; c.Dir = spot.Dir; }
                    else { c.X = 0; c.Z = 0; }
                    c.Map = map.Id;
                }
                if (map.Kind != "room" && map.Kind != ZoneFiles.MissionKind)
                    c.LastFieldMap = map.Id;
                s.HasPosition = c.X != 0 || c.Z != 0;
                if (!s.HasPosition)
                {
                    var door = Zones.BlockDoors.FirstOrDefault(d => d.To == MissionLayouts.Home(map).Id && d.Entry == s.Entry);
                    s.Character.X = door?.ArriveX ?? map.X;
                    s.Character.Y = door?.ArriveY ?? map.Y;
                    s.Character.Z = door?.ArriveZ ?? map.Z;
                    s.Character.Dir = door?.ArriveDir ?? map.Dir;
                }
                others = players.ToList();
                players.Add(s);
                if (DateTime.UtcNow > LastArrived) LastArrived = DateTime.UtcNow;
            }
            uint gid = s.Gid;
            ushort lid = s.Lid;
            EmptySeats(s, sameQuest);
            if (!sameQuest) s.Conn.Send(QuestFile.Build(lid, gid, (uint)questNbl.Length, questNbl));
            if (IsShopRoom(map)) s.RoomDue = true;
            RoomLoading(s);
            if (map.Kind == "room" && !s.RoomDue) SendRoom(s);
            lock (gate) fighters.Remove(lid);
            s.Conn.Send(ZoneInit.Build(lid, gid, lid, (ushort)map.Zone, (ushort)(others.Count + 1), map.Init[0], map.Init[1], map.Init[2], map.Init[3], map.Init[4]));
            if (map.Kind == ZoneFiles.MissionKind) s.Conn.Send(ZoneLeader.Build(lid, gid, others.Count > 0 ? others[0].Lid : lid));
            var partner = MagCall(s);
            var zone = partner != null ? ZoneFiles.ZoneNbl(map, s.HasPosition ? s.Character : null, gone.Count > 0 ? gone : null, false, music, partner)      // the mag comes by the zone's script
                : s.Character.ClassPending && map.Kind == "room" ? ZoneFiles.ZoneNbl(map, s.HasPosition ? s.Character : null, null, true, music)     // the Type Counter's door, until a class is picked
                : s.HasPosition ? ZoneFiles.ZoneNbl(map, s.Character, gone.Count > 0 ? gone : null, false, music) : gone.Count > 0 ? ZoneFiles.ZoneNbl(map, null, gone, false, music)
                : ZoneFiles.HasShops(map.Id) ? ZoneFiles.ZoneNbl(map, null, null, false, music) : zoneNbl;     // shop clerks MongoDB moved show at the next visit
            s.Conn.Send(ZoneFile.Build((uint)zone.Length, zone));
            s.AreaNb++;
            s.Conn.Send(LoadMap.Build(lid, gid, (uint)map.Zone, (uint)map.MapId, (uint)s.Entry, s.AreaNb, lid));
            // from the first lobby on: a game with no party turns every invite down (82208D80). Out of a mission the place has no quest:
            // a member whose place quest is the one the game is in counts as busy (822080B8), and the game answers every invite 'busy' at once
            bool inMission = map.Kind == ZoneFiles.MissionKind;
            if ((s.MagInParty || s.Partners.Count > 0) && s.MagWasInMission != inMission) s.PartySent = false;        // the mag's seat: the server's outside missions, the game's inside
            s.MagWasInMission = inMission;
            SendParty(s, map.Kind == ZoneFiles.MissionKind ? map.Quest : NoQuest, map.Zone, map.MapId, s.Entry, map.Name, NoCounter);
            s.Conn.Send(PlayerDetails.Build(lid, gid, gid, PlayerBlock(s)));
            if (others.Count > 0)
            {
                var tail = new byte[others.Count * (BlockSize + ExtraSize)];
                for (int i = 0; i < others.Count; i++) W.Bytes(tail, i * BlockSize, PlayerBlock(others[i]), BlockSize);
                s.Conn.Send(OthersList.Build(lid, gid, gid, (uint)others.Count, tail));
                // 0A04 registers each remote player's item rows with this client.
                // Without it, 0105 equips find an empty remote bag and draw nothing.
                foreach (var other in others) { SendRemoteBag(other, s); SendEquipped(other, s); }
            }
            s.AreaNb++;
            s.LoadAnswered = false;
            s.Conn.Send(LoadEnd.Build(lid, gid, s.AreaNb));
            StartZone(s, lid, gid, map.Kind == ZoneFiles.MissionKind && map.Zone > 0);
            TellWell(s);
            s.HasPosition = true;
            foreach (var o in others)
            {
                o.Conn.Send(PlayerDetails.Build(o.Lid, gid, o.Gid, PlayerBlock(s)));
                o.Conn.Send(PlayerSpawn.Build(o.Lid, o.Gid, gid, lid));
                SendRemoteBag(s, o);
                SendEquipped(s, o);
            }
            foreach (var o in others) SendTechnics(s, o);      // this player's rod and wand technics, after their bag and equips (added 2026-12-22)
            storage.Save(s.Account);
            ShowMagsTo(s);       // the mags already here, once the load is done (added 2026-12-22)
            ShowSeatsTo(s);      // and who sits where (added 2026-12-24)
            foreach (var other in others.OrderBy(o => o.Party != null && o.Party == s.Party ? 0 : 1)) SendTechnics(other, s);      // the others' rod and wand technics, as for the mags; the party first, as the game's table holds 5 (TechnicRows; added 2026-12-22)
            SendCardsTo(s);      // the player's own Partner Cards list (their mag's card first), to them only. 0.6.274 dropped it with the others' refresh and the
            // mag card went (2026-12-05: 'now its not giving partner cards'): the game's 1506 is in QuietCommands, so this is how a player gets the list.
            // The others' lists are not refreshed (1501 wipes the game's card table; it was in every frozen stairs batch, 0.6.274).
            Log.Info(s.Conn.Name + " entered " + map.Name + (map.Kind == "room" ? " number " + s.Character.RoomId : "") + " as player " + lid + " of " + (others.Count + 1));
        }

        /// <summary>The loading screen ends at 0236 (82165E50: objects on, the player can move). It goes packets.json hold_ms after the rest of the load, unless the player has gone somewhere else by then.</summary>
        public static void StartZone(Session s, ushort lid, uint gid, bool laterBlock = false)
        {
            uint area = s.AreaNb;
            int hold = laterBlock ? ZoneStart.BlockHoldMs : ZoneStart.HoldMs;     // block to block a second longer (2026-11-16: so no handshakes are missed)
            System.Threading.Tasks.Task.Delay(hold).ContinueWith(_ => { lock (s) if (s.AreaNb == area) s.Conn.Send(ZoneStart.Build(lid, gid)); });
        }

        /// <summary>
        /// Someone walks back into a block left empty. The game builds it from scratch, so it starts from a blank table of states:
        /// what was finished stays finished, and a fight left half done starts over, as its enemies all come back.
        /// </summary>
        void Reopen()
        {
            Array.Clear(state, 0, state.Length);
            foreach (var group in spawnGroups)
            {
                if (group.Value.All(id => fighters[id].Hp == 0)) { gone.Add(group.Key); continue; }
                foreach (uint id in group.Value)
                {
                    fighters[id].Hp = fighters[id].MaxHp;
                    fighters[id].Rolled = false;
                    fighters[id].Ail = null;
                }
            }
            foreach (var box in boxFighters.Where(f => f.Hp == 0)) gone.Add(box.Box.Id);
            NumberBoxes();
            RenamePlay();
        }

        /// <summary>
        /// The numbers a hit names the block's boxes by. The game numbers each box itself as it makes the block, straight after the enemies:
        /// 0x400 + every spawn's size + the box's place among the boxes the zone file holds (0.6.116 run: block 1's six boxes hit as 414-419, blocks 2
        /// and 3 from 428), not by its record's slot, so every real hit on a box was 'nothing here' until 0.6.117. Boxes finished on an earlier visit
        /// aren't in the zone file (gone), so the ones after them move up. A block with a boss keeps the slots: its numbers are the boss's (hit_ids).
        /// </summary>
        void NumberBoxes(bool overFallen = false)
        {
            foreach (uint id in fighters.Where(kv => kv.Value.Box != null).Select(kv => kv.Key).ToList()) fighters.Remove(id);
            var placed = boxFighters.Where(f => !gone.Contains(f.Box.Id)).ToList();
            boxNumbers.Clear();
            for (int i = 0; i < placed.Count; i++)
            {
                uint id = boxesBySlot ? (uint)placed[i].Box.Slot : boxBase + (uint)i;
                Fighter there;
                if (overFallen && fighters.TryGetValue(id, out there) && there.Box == null && there.Player == null && there.Hp == 0) fighters.Remove(id);     // a fallen boss answered to these numbers too (AddBoss)
                if (fighters.ContainsKey(id)) { Log.Warn("boxes: " + placed[i].Box.Id + " would take number " + id.ToString("X") + ", which is taken; it can't be broken here"); continue; }
                fighters[id] = placed[i];
                boxNumbers[placed[i]] = (uint)(spawnCount + i);
            }
            Array.Clear(marks, 0, marks.Length);        // numbers moved: what was broken before isn't in the zone file any more
        }

        ushort FreeLid()
        {
            for (ushort lid = 0; ; lid++)
                if (!players.Any(p => p.Lid == lid) && !magObjects.ContainsValue(lid) && !storyMates.Values.Any(l => l.Any(m => m.Lid == lid))) return lid;      // nor a story partner's (added 2026-12-23)
        }

        /// <summary>Takes a player out. Walking on through a mission's door keeps the instance, however empty this block is.</summary>
        public void Leave(Session s, bool moving = false, int noticeMs = 0)
        {
            List<Session> others;
            lock (gate)
            {
                if (!players.Remove(s)) return;
                WellAgain(s);      // no ailment goes along (added 2026-12-26)
                foreach (var w in transporterWords.ToList()) OffTransporter(w, s.Lid);      // off any party teleporter here (added 2026-12-12)
                OffSeats(s);      // and up from the seat they had (added 2026-12-24)
                magObjects.Remove(s);      // the partner's object went with its owner's place
                storyMates.Remove(s);      // and the story partners' (added 2026-12-23)
                synthSlots.Remove(s); synthBatch.Remove(s);      // and the board they picked to synthesize
                if (magPartners.TryGetValue(s, out var gone)) { fighters.Remove(gone.Lid); magPartners.Remove(s); }
                magLinks.Remove(s); lastMagSwing.Remove(s);      // and her technics and swing clock (added 2026-12-22)
                foreach (var mv in magViews.Values) mv.ShownTo.Remove(s);      // someone else's mag: shown again if they come back (added 2026-12-22)
                others = players.ToList();
            }
            HideMag(s, null);      // their mag goes with them (added 2026-12-22)
            if (map.Kind != ZoneFiles.MissionKind) s.Character.Spots[SpotKey(s, map)] = new Spot { X = s.Character.X, Y = s.Character.Y, Z = s.Character.Z, Dir = s.Character.Dir };
            if (noticeMs > 0 && others.Count > 0)
            {
                // through an exit: the others' games take them out once their walk is done there (exits.json leave_notice_ms; at once, a game still
                // showing them below the warp's height froze, 2026-12-05), unless they are back in this place by then
                uint gid = s.Gid; ushort lid = s.Lid;
                System.Threading.Tasks.Task.Delay(noticeMs).ContinueWith(_ =>
                {
                    List<Session> still;
                    lock (gate) { if (players.Contains(s)) return; still = players.Where(o => others.Contains(o)).ToList(); }
                    foreach (var o in still) o.Conn.Send(PlayerLeave.Build(o.Lid, gid, o.Gid, gid, lid));
                });
            }
            else
            {
                foreach (var o in others) o.Conn.Send(PlayerLeave.Build(o.Lid, s.Gid, o.Gid, s.Gid, s.Lid));      // only this, as EGS does (send_0204): no card-list refresh
            }
            if (map.Kind == ZoneFiles.MissionKind && others.Count > 0)
                foreach (var o in others) o.Conn.Send(ZoneLeader.Build(o.Lid, o.Gid, others[0].Lid));
            if (others.Count == 0 && !moving) Emptied?.Invoke();
        }

        sealed class Fighter { public int Hp, MaxHp, DamagePercent = 100, Level, Type = -1; public string Enemy = ""; public bool Rolled; public Zones.Box Box; public Zones.LobbyObject Trap; public Zones.Enemy Row; public Ailments.State Ail; public bool AilTold; public Session Player; }
        sealed class Ground { public uint Id, Code; public int Count; public string Name; public byte[] Item; public float X, Y, Z; }

        Fighter FighterFor(uint id)
        {
            lock (gate)
            {
                Fighter f;
                if (fighters.TryGetValue(id, out f)) return f;
                var player = players.FirstOrDefault(x => x.Lid == id) ?? magPartners.Values.FirstOrDefault(m => m.Lid == id);      // a mag partner by her object id (0.6.246)
                if (player == null) return null;
                int hp = BagFile.NumbersOf(player.Character).Hp;
                return fighters[id] = new Fighter { Hp = hp, MaxHp = hp, Player = player };
            }
        }

        /// <summary>A boss's health: one fighter under every number the game may name it by in a hit (bosses hit_ids), so Attack counts hits on it as on any creature.</summary>
        public void AddBoss(uint first, uint last, Zones.Enemy row)
        {
            lock (gate)
            {
                if (fighters.ContainsKey(first)) return;
                int hp = Boosted(Combat.EnemyHp(combat, row));
                var f = new Fighter { Hp = hp, MaxHp = hp, Enemy = row.Id, Row = row, DamagePercent = boost.Damage };
                for (uint id = first; id <= last; id++) if (!fighters.ContainsKey(id)) fighters[id] = f;
            }
        }

        /// <summary>A boss's health left, or -1 if it has none here.</summary>
        public int BossHp(uint first) { lock (gate) return fighters.TryGetValue(first, out var f) ? f.Hp : -1; }

        Combat.Stats StatsOf(Fighter f, uint weapon)
        {
            if (f.Player != null) return Weakened(f, BagFile.StatsOf(f.Player.Character, weapon));
            var stats = Combat.EnemyStats(combat, f.Row, dice);
            stats.DamagePercent = f.DamagePercent;
            return Weakened(f, stats);
        }

        /// <summary>This block's mission rank: its enemies' and boss's health and damage percent (missions.json hp_percent / damage_percent).</summary>
        (int Hp, int Damage, int Exp) boost = (100, 100, 100);
        int Boosted(int hp) => boost.Hp == 100 ? hp : Math.Max(1, (int)((long)hp * boost.Hp / 100));

        /// <summary>The game reports a hit, whoever made it, and waits to hear the result, worked out as Combat says. Elements and status effects aren't in yet.</summary>
        public void Attack(Session s, byte[] p) { Attack(s, p, null); }

        readonly object hitsOut = new object();

        /// <summary>healer: a story partner whose healing technic the server lands on a player (MateHeal), the only hit of theirs on a player that counts (added 2026-12-24).</summary>
        void Attack(Session s, byte[] p, Session healer)
        {
            int count = Math.Min((int)AttackHit.Count(p), MaxHits);
            if (count <= 0) return;
            var results = new byte[count * ResultSize];
            var landed = new List<Action>();        // drops land after everyone has heard the hit
            for (int i = 0; i < count; i++)
            {
                int at = HitsAt + i * HitSize, to = i * ResultSize;
                uint from = R.U32(p, at + 0xC), target = R.U32(p, at + 0x10);
                if (SeedHit(s, p, at, results, to, landed)) continue;      // a SEED core or flower, or a hit with a lent tool (added 2026-12-25)
                var t = (TrapNumber(target) ? null : FighterFor(target)) ?? TrapStruck(target, R.F32(p, at + HitPlaceAt), R.F32(p, at + HitPlaceAt + 4), R.F32(p, at + HitPlaceAt + 8));
                var trap = TrapHit(s, from, t);      // a trap's shot on a player (added 2026-12-24)
                var a = trap != null ? new Fighter { Hp = 1, MaxHp = 1 } : TrapNumber(from) ? null : FighterFor(from) ?? (t != null && (t.Player == null || healer != null && healer.Lid == from) ? MateFighter(s, from) : null);      // a story partner's hit on an enemy or a box, never on a player (added 2026-12-24)
                if (a == null || t == null)
                {
                    Log.Info("hit: " + from.ToString("X") + " on " + target.ToString("X") + ", nothing here by that id");
                    continue;
                }
                uint weapon = R.U32(p, at + HitWeaponAt);
                var used = a.Player?.Used;
                uint laid = LaidTrap(a.Player, weapon);      // a trap of theirs that went off (LobbyUsedItems.cs, added 2026-12-26)
                bool healing = laid == 0 && used != null && ((uint)used.Id == weapon      // using an item reports a hit naming it, or (seen 0.6.87) one from the player on a player with no weapon
                    || weapon == NoWeapon && t.Player != null && (DateTime.UtcNow - a.Player.UsedAt).TotalSeconds < ItemHitSeconds);
                // 2026-11-12: Resta and Giresta hurt the player they landed on. A player's hit on a player (a technic cast on them) never hurts:
                // a healing technic cast in the last few seconds heals, up to their full HP; anything else does nothing.
                bool friendly = !healing && a.Player != null && t.Player != null;
                var cast = friendly && a.Player.Cast != null && (DateTime.UtcNow - a.Player.CastAt).TotalSeconds < CastHitSeconds ? a.Player.Cast : null;
                var hit = healing ? t.Player == null ? new Combat.Outcome() : UsedItems.Use(combat, (uint)used.Code, t.Hp, t.MaxHp, a == t)      // what the item's own row says (UsedItems.cs, 2026-12-26)
                    : laid != 0 && t.Box == null && t.Trap == null ? TrapBlow(a.Player, t, laid)
                    : friendly ? new Combat.Outcome { Healed = Math.Max(0, Math.Min(BagFile.TechnicHeal(a.Player.Character, cast, a.Player.CastLevel), t.MaxHp - t.Hp)) }
                    : trap ?? (t.Box != null || t.Trap != null ? new Combat.Outcome { Damage = 1 } : EnemyBlow(a, t, weapon, p, at) ?? Combat.Hit(combat, StatsOf(a, weapon), StatsOf(t, 0), dice));
                if (a.Player != null && t.Player == null) PlayerAilment(a.Player, t, hit, weapon, healing ? (uint)used.Code : laid, p, at);      // their weapon's, bullet's, technic's or trap's status (LobbyAilments.cs, added 2026-12-26)
                bool wasUp = t.Hp > 0;
                t.Hp = Math.Max(0, t.Hp - hit.Damage) + hit.Healed;
                if (t.Player != null && wasUp && t.Hp == 0) lock (gate) knockouts++;
                if (t.Trap != null && wasUp && t.Hp == 0) landed.Add(() => TrapBreaks(s, t.Trap));
                uint ailed = Ailed(a, t, hit, healing ? (uint)used.Code : 0, cast);      // ailments given, cured, ended by the blow (LobbyAilments.cs, added 2026-12-26)
                results[to] = 1;
                W.U32(results, to + 4, (uint)(hit.Damage + hit.Healed));
                W.U32(results, to + 0x14, from);
                W.U32(results, to + 0x18, target);
                W.U32(results, to + 0x2C, (uint)a.Hp);
                W.U32(results, to + 0x34, (hit.Damage > 0 ? Hurt | hit.Reaction : 0) | (hit.Missed ? Missed : 0) | (hit.Critical ? Critical : 0) | (hit.StandsUp ? UsedItems.StandsUp : hit.Healed > 0 ? Healed : 0) | (t.Hp == 0 ? Dead : 0) | ailed);
                W.U32(results, to + 0x28, a.Ail?.Word ?? 0);
                W.U32(results, to + 0x38, t.Ail?.Word ?? 0);
                W.U32(results, to + 0x3C, (uint)t.Hp);
                Buffer.BlockCopy(p, at + 0x2C, results, to + 0x44, 0x10);
                Buffer.BlockCopy(p, at + 0x3C, results, to + HitFlagsAt, 0x14);
                if (hit.Healed > 0) W.U32(results, to + HitFlagsAt, ShowHeal);
                else if (hit.Damage > 0) W.U32(results, to + HitFlagsAt, R.U32(results, to + HitFlagsAt) | ShowDamage);
                if (hit.Shows != 0) { W.U32(results, to + HitFlagsAt, hit.Shows); W.U32(results, to + HitFlagsAt + 4, hit.Raises | hit.Ailments); }      // a used item's (UsedItems.cs, added 2026-12-26)
                Log.Info("hit: " + from.ToString("X") + " on " + target.ToString("X") + (healing ? (hit.Damage > 0 ? " hurt by " + used.Name + " for " + hit.Damage : " healed " + hit.Healed) : friendly ? " (a player on a player" + (cast != null ? ", " + cast.Name : "") + ") healed " + hit.Healed : hit.Missed ? " missed" : " for " + hit.Damage + (hit.Critical ? " critical" : "")) + ", " + t.Hp + " left");
                if (t.Hp == 0 && !t.Rolled && (t.Enemy.Length > 0 || t.Box != null))
                {
                    t.Rolled = true;
                    float x = t.Box?.X ?? R.F32(p, at + HitPlaceAt), y = t.Box?.Y ?? R.F32(p, at + HitPlaceAt + 4), z = t.Box?.Z ?? R.F32(p, at + HitPlaceAt + 8);
                    var drops = t.Box != null ? Loot.RollBox(loot.Box, t.Box.Table, t.Box.Type, dice) : Loot.Roll(loot.Enemy, t.Enemy, dice);
                    if (t.Box == null) drops.AddRange(UnusedWeapons.Roll(t.Enemy, t.Level, dice));      // the weapons Sega left unused, on top of the creature's own drops (added 2026-12-26)
                    foreach (var drop in drops)
                    {
                        Log.Info("loot: " + (t.Box?.Id ?? t.Enemy) + " dropped " + drop.Name + " x" + drop.Amount);
                        if (Debug) Say(s, "[debug] " + (t.Box?.Id ?? t.Enemy) + " dropped " + drop.Name);
                        landed.Add(() => DropItem(drop.Code, drop.Name, drop.Amount, x, y, z));
                    }
                    if (t.Row != null) landed.Add(() => GiveExp(target, t.Row.Exp));
                }
                var hitter = a.Player;
                if (hitter != null && t.Enemy.Length > 0 && hit.Damage > 0) landed.Add(() => ArtExp(hitter, weapon));

            }
            List<Session> all;
            lock (gate) all = players.ToList();
            lock (hitsOut)      // one hit's answers go out before the next one's: two players striking at once are heard in the same order by everyone, so a creature does the same on every screen (added 2026-12-26)
            foreach (var o in all)
            {
                var c = W.New(0x30 + results.Length, AttackResult.Category, AttackResult.Sub, AttackResult.Channel);
                W.U16(c, 8, o.Lid);
                W.U32Be(c, 0x1C, 0x00011300);
                W.U32(c, 0x20, o.Gid);
                W.U32(c, 0x2C, (uint)count);
                Buffer.BlockCopy(results, 0, c, 0x30, results.Length);
                o.Conn.Send(c);
            }
            foreach (var land in landed) land();
            ShowKeys();
            if (map.Kind == ZoneFiles.MissionKind && !cleared && LastBlock && AllEnemiesDown()) ClearMission();
        }

        /// <summary>The side a hit came from, by its two places: +0x1C where from, +0x2C who it hit, each {has a place, has a facing, u16 facing, x, y, z}; 0 without them.</summary>
        static uint HitFrom(byte[] p, int at)
        {
            const int FromAt = 0x1C, ToAt = 0x2C, FacingAt = 2, XAt = 4, ZAt = 0xC;
            bool places = p[at + FromAt] != 0 && p[at + ToAt] != 0 && p[at + ToAt + 1] != 0;
            return !places ? 0 : EnemyHits.Direction(R.F32(p, at + FromAt + XAt), R.F32(p, at + FromAt + ZAt), R.F32(p, at + ToAt + XAt), R.F32(p, at + ToAt + ZAt), R.U16(p, at + ToAt + FacingAt));
        }

        /// <summary>
        /// A creature's attack on a player (or a mag, which Sega's server counts as one) as its own row has it: strength, whether it can be evaded, what it does to them
        /// (EnemyHits, added 2026-12-26). null: no creature with rows, not on a player, or the attack has no row; then it goes on as before. Bosses, traps and turrets
        /// have none. The hit's two places: +0x1C where it came from, +0x2C who it hit, each {has a place, has a facing, u16 facing, x, y, z}.
        /// </summary>
        Combat.Outcome EnemyBlow(Fighter a, Fighter t, uint number, byte[] p, int at)
        {
            if (a.Type < 0 || a.Row == null || a.Player != null || t.Player == null) return null;
            return Combat.EnemyHit(combat, a.Row, a.Type, a.Level, number, StatsOf(a, number), StatsOf(t, 0), HitFrom(p, at), t.Ail != null && (t.Ail.Word & Ailments.Helpless) != 0, dice);
        }

        /// <summary>An art that damages an enemy gains experience (damage_rules art_exp_per_hit) for the art set on that weapon. The game hears every art again (0A0B); on a level up the whole bag goes again, as the weapon carries the art's level.</summary>
        void ArtExp(Session s, uint weapon)
        {
            bool canLevel = !Zones.ArtLevelReload || !s.BagHeld || s.Lobby != null && s.Lobby.Map.Kind != ZoneFiles.MissionKind && Reload != null;     // grind_rates art_level_reload 0: at once, anywhere (0A0B carries it)
            var cast = s.Cast != null && (DateTime.UtcNow - s.CastAt).TotalSeconds < CastHitSeconds ? s.Cast : null;
            var known = BagFile.GainArtExp(s.Character, weapon, (int)combat.Rule("art_exp_per_hit"), canLevel, cast, out bool leveled, out bool ready);
            if (known == null) return;
            SendArts(s);
            if (leveled)
            {
                Say(s, known.Name + " reached level " + known.Level + "!");
                Log.Info(s.Character.Name + "'s " + known.Name + " reached level " + known.Level);
                Melty.Pass("art-leveled");
                if (Zones.ArtLevelReload) SendBag(s);        // off: the 0A0B above already set the level on the game's list and on its weapons (8224C640)
                TechnicsLeveled(s, BagFile.ArtOf(known.Code));      // the others' games hold the technic at its old level until a new 0A01 (added 2026-12-22)
            }
            else if (ready)
            {
                Say(s, known.Name + " is ready for level " + (known.Level + 1) + ". It goes up when you are back in the city.");
                Log.Info(s.Character.Name + "'s " + known.Name + " is ready for level " + (known.Level + 1) + ", after the mission");
            }
            storage.Save(s.Account);
        }


        /// <summary>The art levels the bag just sent took (BagFile.CatchUpLevels), in the chat.</summary>
        public static void TellLevels(Session s)
        {
            var news = s.Character?.LevelNews;
            if (news == null || news.Count == 0) return;
            foreach (var n in news)
            {
                Say(s, n + "!");
                Log.Info(s.Character.Name + "'s " + n);
                Melty.Pass("art-leveled");
            }
            news.Clear();
            s.Lobby?.TechnicsLeveled(s, null);      // a technic in hand that went up with this bag: the others' games get it again (added 2026-12-22)
        }

        /// <summary>0A0B: every art the player knows, with its experience and level, over the bag's list.</summary>
        public static void SendArts(Session s)
        {
            var arts = BagFile.Known(s.Character);
            var tail = new byte[arts.Count * BagFile.ArtEntryBytes];
            for (int i = 0; i < arts.Count; i++) W.Bytes(tail, i * BagFile.ArtEntryBytes, BagFile.ArtEntry(s.Character, arts[i]), BagFile.ArtEntryBytes);
            s.Conn.Send(ArtsUpdate.Build(s.Lid, s.Gid, s.Gid, (uint)arts.Count, tail));
        }

        /// <summary>
        /// A key comes out when the last enemy of its fight falls, or (Mission Importer) when its box breaks; then each broken box that lets
        /// something out (a key, an enemy group) sets its flag for everyone. A key whose fight isn't in the block never comes out (no error).
        /// </summary>
        void ShowKeys()
        {
            foreach (var k in Zones.Keys.Where(x => x.Place == map.Id))
            {
                lock (gate)
                {
                    if (shown.Contains(k.Id)) continue;
                    bool ready;
                    if (ImportedMissions.KeyBoxes.TryGetValue(k.Id, out var box)) ready = BoxBroken(box);
                    else if (string.IsNullOrEmpty(k.After)) ready = true;
                    else ready = spawnGroups.TryGetValue(k.After, out var ids) && !ids.Any(id => fighters.TryGetValue(id, out var f) && f.Hp > 0);
                    if (!ready) continue;
                    shown.Add(k.Id);
                }
                Log.Info(k.Id + " comes out");
                SetFlag(k.ShowFlag);
            }
            foreach (var goal in Zones.BlockDoors.Where(x => x.Place == map.Id && ImportedMissions.GoalsAfter.ContainsKey(x.Id)))
            {
                lock (gate)
                {
                    if (shown.Contains(goal.Id)) continue;
                    if (!(spawnGroups.TryGetValue(ImportedMissions.GoalsAfter[goal.Id], out var ids) && !ids.Any(id => fighters.TryGetValue(id, out var f) && f.Hp > 0))) continue;
                    shown.Add(goal.Id);
                }
                Log.Info("the way on " + goal.Id + " comes out: " + ImportedMissions.GoalsAfter[goal.Id] + " is down");
                SetFlag(ImportedMissions.GoalFlags[goal.Id]);
            }
            foreach (var fence in Zones.Fences.Where(x => x.Place == map.Id && ImportedMissions.FencesAfter.ContainsKey(x.Id)))      // fight fences (added 2026-12-21)
            {
                lock (gate)
                {
                    if (shown.Contains(fence.Id)) continue;
                    if (!(spawnGroups.TryGetValue(ImportedMissions.FencesAfter[fence.Id], out var ids) && !ids.Any(id => fighters.TryGetValue(id, out var f) && f.Hp > 0))) continue;
                    shown.Add(fence.Id);
                }
                Log.Info("laser fence " + fence.Id + " opens: " + ImportedMissions.FencesAfter[fence.Id] + " is down");
                SetFlag(fence.Flag);
            }
            foreach (var door in Zones.MapDoors.Where(x => x.Place == map.Id && ImportedMissions.DoorsAfter.ContainsKey(x.Id)))      // fight doors (added 2026-12-21)
            {
                lock (gate)
                {
                    if (shown.Contains(door.Id)) continue;
                    if (!(spawnGroups.TryGetValue(ImportedMissions.DoorsAfter[door.Id], out var ids) && !ids.Any(id => fighters.TryGetValue(id, out var f) && f.Hp > 0))) continue;
                    shown.Add(door.Id);
                }
                Log.Info("door " + door.Id + " opens: " + ImportedMissions.DoorsAfter[door.Id] + " is down");
                SetFlag(door.ClearFlag);
            }
            foreach (var fight in Zones.Spawns.Where(x => x.Place == map.Id && ImportedMissions.FightFlags.ContainsKey(x.Id)))      // a group's own flag, as Sega's servers raised it (added 2026-12-23)
            {
                lock (gate)
                {
                    if (shown.Contains(fight.Id)) continue;
                    if (!(spawnGroups.TryGetValue(fight.Id, out var ids) && !ids.Any(id => fighters.TryGetValue(id, out var f) && f.Hp > 0))) continue;
                    shown.Add(fight.Id);
                }
                Log.Info("fight " + fight.Id + " is won: flag " + (ImportedMissions.FightFlags[fight.Id] & 0xFFF) + (ImportedMissions.FightFlags[fight.Id] >> 12 == 1 ? " off" : ""));
                WorkFlag(ImportedMissions.FightFlags[fight.Id]);
            }
            foreach (var kv in ImportedMissions.BoxFlags.Where(x => x.Key.StartsWith(map.Id + "|")))
            {
                string box = kv.Key.Substring(map.Id.Length + 1);
                lock (gate) if (!BoxBroken(box) || !released.Add(box)) continue;
                Log.Info("box " + box + " broke: flag " + kv.Value + " lets out what waits on it");
                SetFlag(kv.Value);
                if (ImportedMissions.BoxMore.TryGetValue(kv.Key, out var more)) foreach (int f in more) WorkFlag(f);
            }
        }

        readonly HashSet<string> released = new HashSet<string>();      // boxes whose break flag was set
        bool BoxBroken(string box) => gone.Contains(box) || boxFighters.Any(f => f.Box.Id == box && f.Hp == 0);

        /// <summary>A player has the key: the icon by the minimap goes green. The door stays shut until they come to it.</summary>
        public void TakeKey(Session s, Zones.Key k)
        {
            lock (gate)
            {
                if (!shown.Contains(k.Id) || gone.Contains(k.Id)) return;
                gone.Add(k.Id);
            }
            Log.Info(s.Character.Name + " took " + k.Id);
            SetFlag(k.PieceFlag);
        }

        /// <summary>
        /// Party event 10 at the last door: 'Mission "%s" end', as a test video shows on arriving (8220A548: manager vtable 8202F17C +0x40 = 82307910, flag 0x20).
        /// 11 is 'The party leader has cancelled the mission' (+0x44, flag 0x10), which 0.6.27 and 0.6.28 sent by mistake; EGS's notes give the same two.
        /// </summary>
        public const byte MissionEnd = 10;

        /// <summary>The game says a player picked up a key: the one out in the open nearest them (one piece, when a door takes several), only when it lies
        /// within three times its reach (at least 45). Added 2026-12-11: NearKeys had already taken the key underfoot, so the game's report then took the
        /// next nearest key wherever it was (Mizuraki Devastation: key 3 picked up also took key 2, 270 away, and fence 2 opened with key 3).</summary>
        public void TakeNearestKey(Session s)
        {
            var c = s.Character;
            Zones.Key near;
            float Dist2(Zones.Key x) => (c.X - x.X) * (c.X - x.X) + (c.Z - x.Z) * (c.Z - x.Z);
            lock (gate) near = Zones.Keys.Where(x => x.Place == map.Id && shown.Contains(x.Id) && !gone.Contains(x.Id)).OrderBy(Dist2).FirstOrDefault();
            if (near == null) return;
            float limit = Math.Max(near.Reach * 3, 45f);
            if (Dist2(near) > limit * limit) { Log.Info(s.Character.Name + "'s game reported a key, but the nearest one out (" + near.Id + ") is " + (int)Math.Sqrt(Dist2(near)) + " away: not taken"); return; }
            TakeKey(s, near);
        }

        /// <summary>Called as a player moves: the game's own report of a key isn't relied on, being beside one out in the open is enough.</summary>
        public void NearKeys(Session s)
        {
            var c = s.Character;
            NearPlayObjects(s);
            foreach (var k in Zones.Keys.Where(x => x.Place == map.Id))
            {
                if ((c.X - k.X) * (c.X - k.X) + (c.Z - k.Z) * (c.Z - k.Z) < k.Reach * k.Reach) TakeKey(s, k);
                var d = Zones.MapDoors.FirstOrDefault(x => x.Place == map.Id && x.Key == k.Kind);
                if (d == null) continue;            // no door of this key in the block (a changed map): nothing to open
                if ((c.X - d.X) * (c.X - d.X) + (c.Z - d.Z) * (c.Z - d.Z) >= k.OpenReach * k.OpenReach) continue;
                lock (gate)
                {
                    // a key in pieces (several keys to one door): every piece of its kind in the block taken first
                    if (Zones.Keys.Any(x => x.Place == map.Id && x.Kind == k.Kind && !gone.Contains(x.Id)) || !opened.Add("kind " + k.Kind)) continue;
                }
                Log.Info(s.Character.Name + " opened the door of " + (ImportedMissions.PiecesOf(k.Kind) > 1 ? "key kind " + k.Kind + " (every piece taken)" : k.Id));
                SetFlag(k.DoorFlag);
            }
            // laser fences (sheets/laser_fences.json): a player at the fence's terminal once every piece of its key is taken turns its switch on
            foreach (var f in Zones.Fences.Where(x => x.Place == map.Id))
            {
                if ((c.X - f.TX) * (c.X - f.TX) + (c.Z - f.TZ) * (c.Z - f.TZ) >= f.Reach * f.Reach) continue;
                lock (gate)
                {
                    var pieces = Zones.Keys.Where(x => x.Place == map.Id && x.Kind == f.Key).ToList();
                    if (pieces.Count == 0 || pieces.Any(x => !gone.Contains(x.Id)) || !opened.Add("fence " + f.Id)) continue;
                }
                Log.Info(s.Character.Name + " used the terminal of laser fence " + f.Id + ": switch " + f.Flag + " opens it");
                SetFlag(f.Flag);
            }
        }

        void SetFlag(int flag)
        {
            List<Session> all;
            lock (gate)
            {
                if (!flags.Contains(flag)) flags.Add(flag);
                all = players.ToList();
            }
            foreach (var o in all) o.Conn.Send(ObjectStateBReply.Build(o.Lid, o.Gid, (uint)flag, FlagOn));
            FlagIsOn(flag);
        }

        /// <summary>What waits on the map flags without looking at them itself: a group a flag ends (it counts as gone, and raises nothing), and a way on with a list of flags (added 2026-12-24).</summary>
        void FlagIsOn(int flag)
        {
            foreach (var g in Zones.Spawns.Where(x => x.Place == map.Id && ImportedMissions.EndFlags.TryGetValue(x.Id, out int ends) && ends == flag))
                lock (gate)
                {
                    shown.Add(g.Id);
                    if (spawnGroups.TryGetValue(g.Id, out var ids)) foreach (var id in ids) if (fighters.TryGetValue(id, out var f)) f.Hp = 0;
                }
            foreach (var goal in Zones.BlockDoors.Where(x => x.Place == map.Id && ImportedMissions.GoalsWait.ContainsKey(x.Id)))
            {
                lock (gate) if (shown.Contains(goal.Id) || !ImportedMissions.WayOpen(goal.Id, flags) || !shown.Add(goal.Id)) continue;
                Log.Info("the way on " + goal.Id + " comes out: flags " + string.Join(", ", ImportedMissions.GoalsWait[goal.Id]) + " are on");
                SetFlag(ImportedMissions.GoalFlags[goal.Id]);
            }
        }

        /// <summary>A flag as Sega's lists name it: n on, 0x1000 + n off, 0x2000 + n turned over (823A5580; added 2026-12-24).</summary>
        public void WorkFlag(int f)
        {
            int flag = f & 0xFFF;
            bool on;
            lock (gate) on = f >> 12 == 2 ? !flags.Contains(flag) : f >> 12 == 0;
            if (on) SetFlag(flag); else DropFlag(flag);
        }

        /// <summary>
        /// A flag a block's own script worked (0404: 0 on, 1 off, 2 turned over, 823A5B40), kept like one the server raised, so switches, groups and ways on that
        /// wait for it see it, and so does a player who comes later. Only in a block with a play or a way on that waits for flags (added 2026-12-24).
        /// </summary>
        void RememberFlag(int flag, uint value)
        {
            if (map.Kind != ZoneFiles.MissionKind || flag < 0 || flag > 255) return;
            if (PlayObjects.Count == 0 && !Zones.BlockDoors.Any(d => d.Place == map.Id && ImportedMissions.GoalsWait.ContainsKey(d.Id))) return;
            bool on;
            lock (gate)
            {
                on = value == FlagOn || value == 2 && !flags.Contains(flag);
                if (!on) flags.RemoveAll(f => f == flag);
                else if (!flags.Contains(flag)) flags.Add(flag);
            }
            if (on) FlagIsOn(flag);
        }

        /// <summary>Switches a map flag off again, for everyone in the place (added 2026-12-24).</summary>
        void DropFlag(int flag)
        {
            List<Session> all;
            lock (gate)
            {
                flags.RemoveAll(f => f == flag);
                all = players.ToList();
            }
            foreach (var o in all) o.Conn.Send(ObjectStateBReply.Build(o.Lid, o.Gid, (uint)flag, FlagOff));
        }

        /// <summary>Map flags that only show and hide scenery, several a second: the casino's running lights (Casino.RunLights; added 2026-12-24). Kept like any flag, so who comes in later sees them; not logged.</summary>
        public void Lights(ICollection<int> on, ICollection<int> off)
        {
            List<Session> all;
            lock (gate)
            {
                flags.RemoveAll(off.Contains);
                flags.AddRange(on.Where(f => !flags.Contains(f)).ToList());
                all = players.ToList();
            }
            foreach (var o in all)
            {
                foreach (int f in on) o.Conn.Send(ObjectStateBReply.Build(o.Lid, o.Gid, (uint)f, FlagOn), false);
                foreach (int f in off) o.Conn.Send(ObjectStateBReply.Build(o.Lid, o.Gid, (uint)f, FlagOff), false);
            }
        }

        /// <summary>The block whose last creature clears the mission; none in a mission with a boss, which clears when the boss falls (BossDefeated).</summary>
        bool LastBlock { get { return LastFight && !Zones.Bosses.Any(b => b.Place == map.Id); } }

        /// <summary>The mission's last block with creatures or a boss (added 2026-12-23): a boss with fights after it, or the first of two bosses (The Dark Satellite), doesn't clear the mission.</summary>
        bool LastFight { get { return ZoneFiles.MapsOf(map.Quest).LastOrDefault(m => Zones.Spawns.Any(x => x.Place == m.Id) || Zones.Bosses.Any(b => b.Place == m.Id))?.Id == MissionLayouts.Home(map).Id; } }

        /// <summary>A mission's boss has fallen: the mission is cleared, its results shown to everyone in it (added 2026-11-08: De Ragan's kill is the mission complete).</summary>
        /// <summary>
        /// The boss fell: the mission is cleared, and the block's boxes, which appear only now, take the numbers the game gave them (0x400 + spawn
        /// sizes + their place, made before the boss) in place of the fallen boss's, so hits on them count and the broken ones go (2026-11-12).
        /// </summary>
        public void BossDefeated()
        {
            lock (gate) if (boxesBySlot) { boxesBySlot = false; NumberBoxes(true); }
            foreach (int flag in Zones.Bosses.Where(b => b.Place == map.Id && b.FlagDefeat < 0x100 && Zones.BlockDoors.Any(d => d.Place == map.Id && ImportedMissions.GoalFlags.TryGetValue(d.Id, out int f) && f == b.FlagDefeat)).Select(b => b.FlagDefeat).ToList())
                SetFlag(flag);      // the way on out (ImportedMissions.BossDoors), also for a player who comes in later (added 2026-12-23)
            if (map.Kind == ZoneFiles.MissionKind && !cleared && LastFight) ClearMission();
        }

        bool AllEnemiesDown()
        {
            lock (gate)
            {
                var enemies = fighters.Values.Where(f => f.Enemy.Length > 0).ToList();
                return enemies.Count > 0 && enemies.All(f => f.Hp == 0);
            }
        }

        /// <summary>The last enemy fell: the score (creatures defeated, knockouts, trial time) gives the rank, and each player gets three rewards of that rank from this instance's copy of the table.</summary>
        void ClearMission()
        {
            cleared = true;
            var all = Mission?.Invoke() ?? Players;
            double minutes = (DateTime.UtcNow - Started).TotalMinutes;
            var blocks = Blocks?.Invoke() ?? new List<Lobby> { this };
            var counts = new Dictionary<string, int> { { "defeated", blocks.Sum(b => b.Defeated) }, { "incapacitations", blocks.Sum(b => b.Knockouts) } };
            var totals = new Dictionary<string, int> { { "defeated", CreaturesIn(map.Quest, blocks) } };
            var score = Loot.ScoreFor(counts, totals, minutes);
            var first = all.Select(o => o.InMissionSince).DefaultIfEmpty(Started).Min();
            foreach (var o in all)
            {
                // Clad 6's (Infinity) missions are rated as on the PSP disc, each player for themselves (added 2026-12-25)
                var own = InfinityRanks.Rate(o.Mission, counts["defeated"], totals["defeated"], counts["incapacitations"], (DateTime.UtcNow - first).TotalSeconds, (DateTime.UtcNow - o.InMissionSince).TotalSeconds);
                if (own != null) score = own.Score;
                string rank = score.Rank.Rank;
                int points = score.Rank.MissionPoints, meseta = own?.Meseta ?? 0;
                var before = BagFile.ProgressOf(o.Character);
                bool classUp = BagFile.GiveClassPoints(o.Character, points);
                var after = BagFile.ProgressOf(o.Character);
                o.Conn.Send(MissionResult.Build(o.Lid, o.Gid, PhaseCleared, HasReward, (uint)(minutes * 60), RewardBlock(score, points, before, after, meseta)));
                if (meseta > 0) { o.Character.Meseta = Math.Min(BagFile.MaxMeseta, o.Character.Meseta + meseta); SendMoney(o); }
                var rewards = Loot.ChooseRewards(loot.Rewards, o.Mission?.Group ?? "", rank, dice);
                foreach (var reward in rewards) GiveItem(o, reward.Code, reward.Name, 1);
                if (InfinityDiscs.Won(o.Mission, rank, dice)) { GiveItem(o, InfinityDiscRows.Item, InfinityDiscRows.ItemName, 1); Say(o, "You found a " + InfinityDiscRows.ItemName + "! The Code Counter in Clad 6 takes it."); }      // added 2026-12-25
                if (classUp) ClassLevelUp(o, all);
                storage.Save(o.Account);
                if (own != null) Say(o, "Mission clear! Rank " + rank + ": " + meseta + " Meseta" + string.Concat(rewards.Select(r => ", " + r.Name)));
                else Say(o, "Mission clear! Rank " + rank + ": " + (rewards.Count > 0 ? string.Join(", ", rewards.Select(r => r.Name)) : "no rewards"));
                Say(o, points + " mission points: class level " + after.Level + (after.Next > 0 ? ", " + after.Points + "/" + after.Next : ", the top") + (classUp ? ". Class level up!" : ""));
                Log.Info(o.Character.Name + " got " + points + " mission points" + (own != null ? " and " + meseta + " Meseta (rated " + rank + " as on the PSP disc)" : "") + ", class " + after.Job + " level " + before.Level + " -> " + after.Level + " (" + after.Points + " points)");
                Melty.Pass("mission-cleared");
            }
            Log.Info(map.Name + " cleared in " + minutes.ToString("0.0") + " minutes: " + string.Join(", ", score.Lines.Select(l => (l.Row?.Id ?? l.Label) + " " + l.Count + "/" + l.Total + " " + l.Points + "pt"))
                + ", party " + score.Party + ", time " + score.TimePercent + "%, individual " + score.Individual + ", rank " + score.Rank.Rank);
            foreach (var d in Zones.MapDoors.Where(x => x.Place == map.Id && x.ClearFlag != 0))
            {
                Log.Info(d.Id + " opens with the clear");
                SetFlag(d.ClearFlag);
            }
        }

        /// <summary>
        /// The reward block of 0C09 (82305608, swapped by 8221A1C8): bit 0 lets the game read it at all, bit 4 is the class part,
        /// which shows "N mission points received" and the class level with its stats before and after.
        /// </summary>
        static readonly string[] GameRanks = { "C", "B", "A", "S" };     // the result window's letters, WindowText sub 3 from 0x2D: rank byte 2 showed A

        /// <summary>Every creature a mission's blocks hold, from the spawns sheet.</summary>
        static int CreaturesIn(int quest, List<Lobby> made)
        {
            var blocks = new HashSet<string>(ZoneFiles.MapsOf(quest).Where(m => m.Kind == ZoneFiles.MissionKind).Select(m => made.FirstOrDefault(b => MissionLayouts.Home(b.map).Id == m.Id)?.map.Id ?? m.Id));      // as this run lays them out (added 2026-12-23)
            return Zones.Spawns.Where(x => blocks.Contains(x.Place)).Sum(x => x.Waves.Sum(w => w.Enemies.Sum(e => e.Count)));
        }

        /// <summary>
        /// The score part (82305608; the window counts each up in turn, 822D2D78): +0 rank, +1 trial time percent, +2 lines, +4 party score, +8 individual score,
        /// then up to 6 lines from +0xC of 16 bytes {u8 mode, u8 kind, 2 pad, u32 total, u32 count, u32 points}; mode 0 shows the count, labelled by text_result.bin.
        /// </summary>
        static byte[] RewardBlock(Loot.Score score, int points, BagFile.ClassProgress before, BagFile.ClassProgress after, int meseta = 0)
        {
            const int RankAt = 0, TimeAt = 1, LinesAt = 2, PartyAt = 4, IndividualAt = 8, FirstLine = 0xC, LineSize = 0x10, MaxLines = 6;
            const int ClassAt = 0x5F4, PointsAt = 0x5F6, BeforeAt = 0x5F8, AfterAt = 0x60E, FlagsAt = 0x624;
            const int MesetaAt = 0x8C;
            const uint ReadIt = 1, ItemPart = 4, ClassPart = 0x10;       // the item part's Meseta: "%d Meseta received." (82305608, added 2026-12-25)
            var b = new byte[MissionResult.RewardSize];
            b[RankAt] = (byte)Math.Max(0, Array.IndexOf(GameRanks, score.Rank.Rank));     // anything lower than C shows as C
            b[TimeAt] = (byte)score.TimePercent;
            var lines = score.Lines.Take(MaxLines).ToList();
            b[LinesAt] = (byte)lines.Count;
            W.U32(b, PartyAt, (uint)score.Party);
            W.U32(b, IndividualAt, (uint)score.Individual);
            for (int i = 0; i < lines.Count; i++)
            {
                int at = FirstLine + i * LineSize;
                b[at] = (byte)lines[i].Mode;
                W.U32(b, at + 4, (uint)lines[i].Total);
                W.U32(b, at + 8, (uint)lines[i].Count);
                W.U32(b, at + 0xC, (uint)lines[i].Points);
            }
            b[ClassAt] = (byte)after.Job;
            W.U16(b, PointsAt, (ushort)points);
            ClassRow(b, BeforeAt, before);
            ClassRow(b, AfterAt, after);
            W.U32(b, MesetaAt, (uint)meseta);
            W.U32(b, FlagsAt, ReadIt | ClassPart | (meseta > 0 ? ItemPart : 0));
            return b;
        }

        /// <summary>One side of the class part: {u8 class level, u16 points, u16 next, then HP, ATP, ATA, TP, DFP, EVP, MST, STA} (8221A028; the window reads them in that order, 82305608).</summary>
        static void ClassRow(byte[] b, int at, BagFile.ClassProgress p)
        {
            const int Atp = 0, Dfp = 1, Ata = 2, Evp = 3, Sta = 4, Tp = 6, Mst = 7;
            b[at] = (byte)p.Level;
            W.U16(b, at + 2, (ushort)p.Points);
            W.U16(b, at + 4, (ushort)p.Next);
            var s = p.Numbers.Stats;
            int[] shown = { p.Numbers.Hp, s[Atp], s[Ata], s[Tp], s[Dfp], s[Evp], s[Mst], s[Sta] };
            for (int i = 0; i < shown.Length; i++) W.U16(b, at + 6 + i * 2, (ushort)shown[i]);
        }

        /// <summary>
        /// A type change in the type change window (GameProtocolServer.TypeWindowAsked): the player's new sheet goes to everyone here in place, as a
        /// class level up's does (010D; the job byte is character +0x42, the player's +0x4F2), their HP fills to the new type's, each weapon the new
        /// type can't wield comes out of their hands as an unequip would (0105 action 2), and their meseta goes again (0115). Nobody moves.
        /// </summary>
        public void TypeChanged(Session s, List<BagItem> offHand)
        {
            List<Session> all;
            lock (gate) all = players.ToList();
            foreach (var item in offHand)
            {
                int slot = s.Character.Items.IndexOf(item);
                if (slot < 0) continue;
                foreach (var o in all) o.Conn.Send(ItemActionReply.Build(o.Lid, o.Gid, s.Gid, s.Lid, (byte)slot, ActUnequip, 0, 0, (uint)item.Id, new byte[BagFile.EquipBytes]));
            }
            ClassLevelUp(s, all, false);
            SendMoney(s);
        }

        /// <summary>A class level up: the player's new sheet goes to everyone here, and their HP fills, as a level up does.</summary>
        void ClassLevelUp(Session o, List<Session> all, bool levelUp = true)
        {
            int hp = BagFile.NumbersOf(o.Character).Hp;
            Fighter f;
            lock (gate) if (fighters.TryGetValue(o.Lid, out f)) { f.Hp = f.MaxHp = hp; BadAilmentsGo(f); }
            foreach (var to in all)
                to.Conn.Send(PlayerUpdate.Build(to.Lid, to.Gid, o.Gid, o.Lid, o.Lid, R.Bytes(PlayerBlock(o), CharOff, PlayerUpdate.BlockSize)));
            if (levelUp) Log.Info(o.Character.Name + " reached class level " + BagFile.ProgressOf(o.Character).Level);
        }

        /// <summary>An item lands on the floor and everyone here sees it. A little scatter keeps several apart.
        /// A player's own drop lands where they put it, and isn't sent to them: their game puts it down itself on the drop's answer.</summary>
        Ground DropItem(uint code, string name, int count, float x, float y, float z, Session dropper = null)
        {
            var g = new Ground { Id = NextGroundId(), Code = code, Count = count, Name = name };
            g.Item = BagFile.ItemBlock(g.Id, code, count);
            if (dropper == null)
            {
                x += (float)(dice.NextDouble() - 0.5) * Scatter;
                z += (float)(dice.NextDouble() - 0.5) * Scatter;
            }
            g.X = x; g.Y = y; g.Z = z;
            List<Session> all;
            lock (gate)
            {
                ground[g.Id] = g;
                all = players.ToList();
            }
            foreach (var o in all) if (o != dropper) SendGround(o, g);
            return g;
        }

        void SendGround(Session o, Ground g)
        {
            o.Conn.Send(GroundItem.Build(o.Lid, o.Gid, (ushort)Map.MapId, g.Name, BagFile.DetailData(g.Code), g.Item, g.X, g.Y, g.Z));
        }

        /// <summary>A player pressed A on an item: the first to ask gets it, and it goes from everyone's floor.</summary>
        public void PickUp(Session s, byte[] p)
        {
            if (ItemPick.Action(p) != ActPick) return;
            var block = ItemPick.Item(p);
            uint id = R.U32(block, 0);
            Ground g;
            List<Session> all;
            lock (gate)
            {
                if (!ground.TryGetValue(id, out g)) return;
                all = players.ToList();
            }
            bool money = g.Code >> 24 == MesetaCategory;
            BagItem into = null;
            if (!money && !BagFile.Add(s.Character, g.Id, g.Code, g.Name, g.Count, out into))
            {
                s.Conn.Send(ItemPickReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, 0, ActPick, PickRefused, BagFull, g.Item, BagFile.FullDetail(g.Code, g.Name)));
                return;
            }
            lock (gate) ground.Remove(id);
            if (money) s.Character.Meseta = Math.Min(s.Character.Meseta + g.Count, BagFile.MaxMeseta);
            foreach (var o in all)
                o.Conn.Send(ItemPickReply.Build(o.Lid, o.Gid, s.Gid, s.Lid, 0, ActPick, g.Count > 1 ? PickSome : PickOne, 0, g.Item, BagFile.FullDetail(g.Code, g.Name)));
            if (money) SendMoney(s);
            storage.Save(s.Account);
            Log.Info(s.Character.Name + " picked up " + g.Name + " x" + g.Count);
            Melty.Pass("item-picked-up");
        }

        const byte ShopOpen = 1, ShopBuy = 2, ShopSellSome = 3, ShopSell = 4, ShopLeave = 5, ShopRefused = 1;      // the game sells with 3 (821D1518 -> state 4, answered by 8223A158) or 4 (821D15B8 -> state 5, answered by 8223A3F8)
        const int ShopRowSize = 0x4C, ShopRowCodeAt = 0x30, ShopRowDetailAt = 0x34;

        /// <summary>A player pressed a shop counter (1A01): its menu opens once it hears back (1A02).</summary>
        public void ShopTalk(Session s, byte[] p)
        {
            uint shop = Generated.ShopTalk.Shop(p);
            s.Shop = Shops.Rows.FirstOrDefault(r => r.Place == map.Id && r.Shop == shop);
            s.Conn.Send(ShopTalkReply.Build(s.Lid, s.Gid, shop));
            Log.Info(s.Character.Name + " talks to " + (s.Shop?.Name ?? "shop " + shop));
        }

        /// <summary>
        /// A photon charger (TObjCureMachinePP; TPpRecoverCounter 82388368), as the beta's own server does it (823D4650): its window asks for the prices (1A01 event 3) and waits
        /// for 1A04, then pays for every weapon (4) or for one (5, +0x3C its id). A weapon costs the PP it is missing x its stars' price (photon_chargers.json).
        /// Too little Meseta: nothing happens (the window checks it too). Until 2026-12-24 event 3 got a shop's answer, and the player stood at the charger for good.
        /// </summary>
        public const uint ChargerPrices = 3, ChargerAll = 4, ChargerOne = 5;
        const int WeaponTypes = 26;
        public void Charger(Session s, byte[] p, uint ev)
        {
            var c = s.Character;
            if (c == null) return;
            var stars = Generated.ChargerRules.StarPrices;
            if (ev == ChargerPrices)
            {
                var byStars = new byte[stars.Length * 4]; var byType = new byte[WeaponTypes * 4];
                for (int i = 0; i < stars.Length; i++) W.F32(byStars, i * 4, stars[i]);
                for (int i = 0; i < WeaponTypes; i++) W.F32(byType, i * 4, 1f);
                s.Conn.Send(RecoverPrices.Build(s.Lid, s.Gid, 1f, byStars, byType));
                Log.Info(c.Name + " opens a photon charger");
                Melty.Pass("photon-charger");
                return;
            }
            uint id = Generated.ShopTalk.Item(p), shown = Generated.ShopTalk.Kind(p);
            var empty = c.Items.Where(i => i.Type == BagFile.WeaponItem && i.PpUsed > 0 && (ev == ChargerAll || (uint)i.Id == id)).ToList();
            long price = empty.Sum(i => Math.Max(1L, (long)(i.PpUsed * stars[Math.Min(BagFile.Stars((uint)i.Code), stars.Length - 1)])));
            if (empty.Count > 0 && shown <= BagFile.MaxMeseta) price = Math.Max(price, shown);      // as the beta's: never less than the window showed
            if (empty.Count == 0 || price > c.Meseta) { Log.Info(c.Name + (empty.Count == 0 ? " has nothing to charge" : " can't pay " + price + " Meseta to charge")); return; }
            foreach (var weapon in empty) { weapon.PpUsed = 0; SendPp(s, weapon); }
            c.Meseta -= price;
            SendMoney(s);
            storage.Save(s.Account);
            Log.Info(c.Name + " charged " + string.Join(", ", empty.Select(i => i.Name)) + " for " + price + " Meseta");
        }

        /// <summary>The shop menu (010A): the list, buying, selling and leaving. Money goes out in 0115 after each sale.</summary>
        public void Shop(Session s, byte[] p)
        {
            byte kind = Generated.Shop.Kind(p);
            uint param = Generated.Shop.Param(p);
            int count = Math.Max(1, (int)Generated.Shop.Count(p));
            if (kind == ShopOpen) ShopList(s, param);
            else if (kind == ShopBuy) ShopBuyOne(s, (int)param, count);
            else if (kind == ShopSell) ShopSellOne(s, param, count);
            else if (kind == ShopSellSome) ShopSellSomeOf(s, param, count);
            else if (kind == ShopLeave) { s.Shop = null; s.ShopList = null; }
            else
            {
                // a menu the server has no answer for yet (the grind counters' requests, shops.json menu 5): note it, and say no so the menu doesn't wait
                Log.Info(s.Character.Name + " shop request kind " + kind + " at " + (s.Shop?.Name ?? "no counter") + " not handled yet, refused: "
                    + BitConverter.ToString(p, 0x2C, Math.Min(p.Length - 0x2C, 64)).Replace("-", ""));
                ShopRefuse(s, kind, param);
            }
        }

        const int GrindMenu = 5, GrindAskChance = 1, NoChance = 0xFFFF, ChanceOutOf = 10000;
        const byte ActGrind = 8;

        /// <summary>Whether a 0105 is a grind: action 8, "use", of a grinder (the offline server's 823D9FA8 grinds when the used item is type 0x0F), on the weapon at +0x37.</summary>
        public bool IsGrind(Session s, byte[] p)
        {
            if (ItemAction.Action(p) != ActGrind) return false;
            var grinder = s.Character.Items.FirstOrDefault(i => (uint)i.Id == ItemAction.ItemId(p));
            return grinder != null && grinder.Type == BagFile.GrinderType;
        }

        /// <summary>
        /// The item in one of the game's bag slots (item +0x22, what the grind menu sends): its place in the bag. The game numbers its bag in
        /// order and closes the gap when an item goes, as the server's list does (2026-11-14 17:53 grinds: each grinder used moved the
        /// Sword after it down one, 0x2C, 0x2B, 0x2A...). 0.6.134-0.6.140 kept the numbers past a removal, read from runs where the game had
        /// dropped the grind result and never removed its grinder; after a grind that worked they were one off and named the grinder.
        /// </summary>
        static BagItem SlotItem(Session s, int slot)
        {
            var items = s.Character.Items;
            return slot >= 0 && slot < items.Count ? items[slot] : null;
        }

        /// <summary>The weapon being ground (by its bag slot) and the grinder, when the grinder may grind it (the checks of the grind menu, 82359E00 and 823595E0, and of the offline server, 823D9FA8): a weapon not equipped, below its limit, and a grinder of its rank or higher.</summary>
        (BagItem Weapon, BagItem Material, string Why) GrindPair(Session s, int weaponSlot, BagItem material)
        {
            var weapon = SlotItem(s, weaponSlot);
            string why = weapon == null || material == null ? "no such item"
                : weapon.Type != BagFile.WeaponType ? weapon.Name + " isn't a weapon"
                : material.Type != BagFile.GrinderType || material.Count <= 0 ? material.Name + " isn't a grinder"
                : weapon.Equipped != 0 ? weapon.Name + " is equipped"
                : weapon.Grind >= BagFile.MaxGrind(weapon) ? weapon.Name + " is at its limit, +" + weapon.Grind
                : BagFile.Rank((uint)material.Code) < BagFile.Rank((uint)weapon.Code) ? material.Name + " is a lower rank than " + weapon.Name
                : null;
            return (weapon, material, why);
        }

        /// <summary>The grind menu asks the chance before its confirm (0A09 kind 1: the grinder's slot, the weapon's slot). The answer is out of 10000.</summary>
        public void GrindQuestion(Session s, byte[] p)
        {
            byte kind = GrindAsk.Kind(p), materialSlot = GrindAsk.Material(p);
            if (kind != GrindAskChance)
            {
                Log.Info(s.Character.Name + " sent 0A09 kind " + kind + ", not a grind question; not answered: " + BitConverter.ToString(p, 0x2C, Math.Min(p.Length - 0x2C, 8)).Replace("-", ""));
                return;
            }
            var (weapon, material, why) = GrindPair(s, GrindAsk.Target(p), SlotItem(s, materialSlot));
            int chance = why == null ? BagFile.GrindChance(weapon, material) : NoChance;
            var answer = GrindChance.Build(s.Lid, s.Gid, s.Gid, kind, materialSlot, (ushort)chance);
            System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(Zones.GrindChanceWaitSeconds)).ContinueWith(_ =>      // the menu's progress bar runs until the answer comes
            {
                try { s.Conn.Send(answer); } catch (Exception e) { Log.Info(s.Character.Name + "'s grind chance not sent: " + e.Message); }
            });
            Log.Info(s.Character.Name + " asks to grind " + (weapon?.Name ?? "slot " + GrindAsk.Target(p)) + " with " + (material?.Name ?? "slot " + materialSlot)
                + (why == null ? ": +" + weapon.Grind + " to +" + (weapon.Grind + 1) + ", " + chance / 100.0 + "% chance" : ": can't, " + why));
        }

        /// <summary>
        /// A grind (0105 action 8 from the grind menu's confirm: +0x34 the grinder's slot, +0x37 the weapon's slot, +0x38 the grinder's id). One
        /// grinder is used up; a success takes the weapon up one grind (its full PP and attack with it), a failure breaks the weapon and it is deleted, as the game deletes it (82359978). The answer
        /// (0105 action 0xD) carries the weapon's bytes, which the game copies over its own on a success.
        /// </summary>
        public void Grind(Session s, byte[] p)
        {
            var c = s.Character;
            var material = c.Items.FirstOrDefault(i => (uint)i.Id == ItemAction.ItemId(p));
            var (weapon, _, why) = GrindPair(s, ItemAction.Arg2(p), material);
            bool success = false;
            if (why != null)
            {
                Log.Info(c.Name + " can't grind " + (weapon?.Name ?? "slot " + ItemAction.Arg2(p)) + " with " + (material?.Name ?? "item " + ItemAction.ItemId(p).ToString("x")) + ": " + why + "; the bag goes again");
            }
            else
            {
                int chance = BagFile.GrindChance(weapon, material);
                // no critical success (2026-11-27: 'Remove the critical success since it causes issues for its grind'; grind_rates critical_percent 0)
                success = !GrindAlwaysFails && dice.Next(ChanceOutOf) < chance;
                if (--material.Count <= 0) c.Items.Remove(material);         // one grinder of the stack (the game takes 1 off, 82359978)
                if (success) weapon.Grind++;
                else c.Items.Remove(weapon);            // the beta's rule (2026-11-14): a failed grind breaks the weapon; the game deletes it too
                storage.Save(s.Account);
                Log.Info(c.Name + " ground " + weapon.Name + " with " + material.Name + " (" + chance / 100.0 + "% chance): "
                    + (success ? "it worked, now +" + weapon.Grind + " (attack +" + BagFile.GrindAtp(weapon) + ", full PP " + BagFile.PpFull(weapon) + ")" : "it failed: the " + weapon.Name + " +" + weapon.Grind + " broke and is gone") + "; one " + material.Name + " used, " + Math.Max(0, material.Count) + " left");
            }
            var block = weapon != null ? BagFile.WireBlock(c, weapon) : new byte[GrindResult.WeaponSize];
            s.Conn.Send(GrindResult.Build(s.Lid, s.Gid, s.Gid, s.Lid, ItemAction.Slot(p), (byte)(success ? 1 : 0), ItemAction.ItemId(p), block));
            // no reload during the animation (grind_rates bag_refresh_after_grind, 2026-11-27): the game takes the grinder and a broken weapon off by id
            // (82359978) as the server did; only a grind the server refused (answered as a failure, so the game drops items the server kept) gets the saved bag again
            if (why != null || Zones.GrindReloadAfterEvery) BagAfterGrind(s);
        }

        void ShopRefuse(Session s, byte kind, uint param)
        {
            s.Conn.Send(ShopReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, kind, ShopRefused, 0, 0, param, new byte[0]));
        }

        void ShopList(Session s, uint shop)
        {
            var row = s.Shop ?? Shops.Rows.FirstOrDefault(r => r.Place == map.Id && r.Shop == shop);
            if (row == null) { ShopRefuse(s, ShopOpen, shop); return; }
            var items = storage.ShopItems(row).Take(byte.MaxValue).ToList();
            var tail = new byte[items.Count * ShopRowSize];
            for (int i = 0; i < items.Count; i++)
            {
                int at = i * ShopRowSize;
                var full = BagFile.FullDetail(items[i].Code, items[i].Name);       // name, rarity, type, detail: the same 0x30 bytes up to the code
                W.Bytes(tail, at, full, ShopRowCodeAt);
                W.U32Be(tail, at + ShopRowCodeAt, items[i].Code);
                W.Bytes(tail, at + ShopRowDetailAt, BagFile.DetailData(items[i].Code), BagFile.DetailBytes);
                W.U32(tail, at + ShopRowDetailAt, (uint)items[i].Price);          // a detail's first word is the price in a shop
            }
            s.Shop = row;
            s.ShopList = items;
            s.Conn.Send(ShopReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, ShopOpen, 0, (byte)items.Count, (byte)row.Category, shop, tail));
            Log.Info(s.Character.Name + " opens " + row.Name + " (" + items.Count + " items)");
            Melty.Pass("shop-opened");
        }

        void ShopBuyOne(Session s, int index, int count)
        {
            var list = s.ShopList;
            if (list == null || index < 0 || index >= list.Count) { ShopRefuse(s, ShopBuy, (uint)index); return; }
            var item = list[index];
            uint type = item.Code >> 24;
            if (type == BagFile.WeaponType || type == BagFile.LineType || type == BagFile.UnitType) count = 1;
            long cost = (long)item.Price * count;
            uint id = (uint)BagFile.NewId(s.Character);
            int before = s.Character.Items.Count;
            if (s.Character.Meseta < cost || !AddAsShopDoes(s.Character, id, item.Code, item.Name, count, out var into))
            {
                ShopRefuse(s, ShopBuy, (uint)index);
                Log.Info(s.Character.Name + " can't buy " + item.Name + (s.Character.Meseta < cost ? ": not enough Meseta" : ": bag full"));
                return;
            }
            s.Character.Meseta -= cost;
            if (s.Character.Items.Count > before) BagFile.KeepOffPalette(s.Character, into);      // a new item, off the palette (the game patch keeps the game's side off, bag_palette.json)
            var tail = new byte[BagFile.ItemBytes + BagFile.FullDetailBytes];
            W.Bytes(tail, 0, BagFile.ItemBlock((uint)into.Id, item.Code, count), BagFile.ItemBytes);
            W.Bytes(tail, BagFile.ItemBytes, BagFile.FullDetail(item.Code, item.Name), BagFile.FullDetailBytes);
            s.Conn.Send(ShopReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, ShopBuy, 0, (byte)count, 0, (uint)index, tail));
            SendMoney(s);
            storage.Save(s.Account);
            if (Zones.ShopReloadAfter) BagSoon(s, Zones.ShopBagRefreshSeconds);      // off (grind_rates shop_refresh_after, 2026-11-27): the bags follow the same stacking rule
            Log.Info(s.Character.Name + " bought " + item.Name + " x" + count + " for " + cost + " Meseta");
            Melty.Pass("shop-bought");
        }

        void ShopSellOne(Session s, uint id, int count)
        {
            var item = s.Character.Items.FirstOrDefault(i => (uint)i.Id == id);
            int sell = item == null ? 0 : BagFile.SellPrice((uint)item.Code);
            if (item == null || item.Equipped != 0 || sell <= 0 || BagFile.IsFixed(item)) { ShopRefuse(s, ShopSell, id); return; }
            count = Math.Min(count, item.Count);
            int left = item.Count - count;
            s.Character.Items.Remove(item);
            s.Character.Meseta = Math.Min(s.Character.Meseta + (long)sell * count, BagFile.MaxMeseta);
            // the answer without bit 1 takes the whole stack off the game's bag; what's left of a stack comes back as a new one
            s.Conn.Send(ShopReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, ShopSell, 0, (byte)count, 0, id, new byte[0]));
            if (left > 0) GiveBackAtEnd(s, item, left);
            SendMoney(s);
            storage.Save(s.Account);
            if (Zones.ShopReloadAfter) BagSoon(s, Zones.ShopBagRefreshSeconds);      // off (2026-11-27): what's left came back at the end in both bags
            Log.Info(s.Character.Name + " sold " + item.Name + " x" + count + " for " + sell * count + " Meseta");
        }

        /// <summary>
        /// A bought item into the bag as the game puts it there (grind_rates shop_refresh_after; 8223A268 -> 8224B630): onto the FIRST stack of that
        /// item when the count fits, otherwise a new item at the end (8224B360). A medicine that stops at its limit gets no second stack (refused).
        /// </summary>
        static bool AddAsShopDoes(Character c, uint id, uint code, string name, int count, out BagItem into)
        {
            int limit = BagFile.StackMax(code);
            into = null;
            if (count > limit) return false;
            var first = limit > 1 ? c.Items.FirstOrDefault(i => i.Code == code) : null;
            if (first != null && first.Count + count <= limit) { first.Count += count; into = first; return true; }
            if (first != null && !BagFile.NewStack(code)) return false;
            if (c.Items.Count >= BagFile.MaxItems) return false;
            into = new BagItem { Id = id, Code = code, Count = count, Type = (int)(code >> 24), Name = name };
            c.Items.Add(into);
            return true;
        }

        /// <summary>What's left of a stack sold whole (kind 4) comes back as a new item at the end, as the game's to-bag (0106 action 0xB, 82237888 -> 8224B360) appends it without stacking.</summary>
        void GiveBackAtEnd(Session s, BagItem sold, int left)
        {
            var c = s.Character;
            if (c.Items.Count >= BagFile.MaxItems) { Log.Info(c.Name + "'s bag is full, " + left + " " + sold.Name + " not given back"); return; }
            var back = new BagItem { Id = BagFile.NewId(c), Code = sold.Code, Count = left, Type = sold.Type, Name = sold.Name, Grind = sold.Grind, Element = sold.Element, ElementPercent = sold.ElementPercent, PpUsed = sold.PpUsed, OffPalette = 1 };
            c.Items.Add(back);
            s.Conn.Send(ItemPickReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, 0, ActToBag, PickOne, 0, BagFile.ItemBlock((uint)back.Id, (uint)back.Code, left), BagFile.FullDetail((uint)back.Code, back.Name)));
        }

        /// <summary>Selling some of a stack (kind 3): the answer names the bag id and how many, and the game takes that many off the stack, or the whole item when none are left (8223A158).</summary>
        void ShopSellSomeOf(Session s, uint id, int count)
        {
            var item = s.Character.Items.FirstOrDefault(i => (uint)i.Id == id);
            int sell = item == null ? 0 : BagFile.SellPrice((uint)item.Code);
            if (item == null || item.Equipped != 0 || sell <= 0 || count > item.Count || BagFile.IsFixed(item))
            {
                ShopRefuse(s, ShopSellSome, id);
                Log.Info(s.Character.Name + " can't sell " + (item?.Name ?? "item " + id.ToString("X8")) + " x" + count);
                return;
            }
            item.Count -= count;
            if (item.Count == 0) s.Character.Items.Remove(item);
            s.Character.Meseta = Math.Min(s.Character.Meseta + (long)sell * count, BagFile.MaxMeseta);
            s.Conn.Send(ShopReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, ShopSellSome, 0, (byte)count, 0, id, new byte[0]));
            SendMoney(s);
            storage.Save(s.Account);
            Log.Info(s.Character.Name + " sold " + item.Name + " x" + count + " for " + sell * count + " Meseta");
        }

        /// <summary>A kill gives its XP to everyone here, drawn over the enemy. A new level sends the player's whole sheet, which plays the game's level up, and fills their HP.</summary>
        void GiveExp(uint enemy, int exp)
        {
            if (boost.Exp != 100) exp = Math.Max(1, (int)((long)exp * boost.Exp / 100));      // the rank's enemy experience percent (missions.json exp_percent)
            List<Session> all;
            lock (gate) all = players.ToList();
            foreach (var o in all)
            {
                if (!BagFile.GiveExp(o.Character, exp)) { SendMoney(o, enemy); continue; }
                int hp = BagFile.NumbersOf(o.Character).Hp;
                Fighter f;
                lock (gate) if (fighters.TryGetValue(o.Lid, out f)) { f.Hp = f.MaxHp = hp; BadAilmentsGo(f); }
                foreach (var to in all)
                    to.Conn.Send(PlayerUpdate.Build(to.Lid, to.Gid, o.Gid, o.Lid, enemy, R.Bytes(PlayerBlock(o), CharOff, PlayerUpdate.BlockSize)));
                Log.Info(o.Character.Name + " reached level " + o.Character.Level);
            }
            foreach (var o in all) storage.Save(o.Account);
        }

        /// <summary>Puts an item straight in a player's bag, as a reward.</summary>
        /// <summary>
        /// In a mission (and the lobby at its end), the game sometimes rebuilds its player at a block load from an older copy of the bag and drops what was picked up since
        /// (2026-11-19 23:29:46: EMMY's Dimate, Monomate, Gamotite, Soural, picked up in Fight For Food block 1). Its Game Launcher reports the item
        /// ids the game holds (psu/bag-check); an item the server has that the game lacks in two reports PwBagConfirmSeconds apart goes back to the
        /// bag (0106 to-bag, as a reward, on its palette rows), once per place. Nothing new is made: the item keeps its id, count, PP and grind.
        /// Returns how many went back.
        /// </summary>
        public int PutBack(Session s, List<long> held)
        {
            if (map.Kind == "room" || !s.BagHeld || s.Lobby != this || s.Leaving) return 0;      // a party member's game never answers its loads (LoadAnswered), so not that
            var due = DueBack(s, held, DateTime.UtcNow);
            foreach (var item in due)
            {
                byte rows = BagFile.PaletteRowsOf(s.Character, (uint)item.Id);
                s.Conn.Send(ItemPickReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, 0, ActToBag, PickOne, rows, BagFile.HeldBlock(s.Character, item), BagFile.FullDetail((uint)item.Code, item.Name)));
            }
            if (due.Count > 0) Log.Info(s.Character.Name + "'s game had dropped " + string.Join(", ", due.Select(i => i.Name + (i.Count > 1 ? " x" + i.Count : ""))) + " in " + map.Name + "; put back in the bag");
            return due.Count;
        }

        /// <summary>The items to put back now: in the server's bag, missing from the game's list in two reports PwBagConfirmSeconds apart, not put back here before.</summary>
        public static List<BagItem> DueBack(Session s, List<long> held, DateTime now)
        {
            var due = new List<BagItem>();
            var items = s.Character.Items.ToList();
            var have = new HashSet<long>(held);
            if (items.Count == 0 || held.Count == 0 || items.Count(i => have.Contains(i.Id)) * 2 < Math.Min(items.Count, held.Count)) return due;      // not this character's bag (or read mid-load)
            var lacking = items.Where(i => !have.Contains(i.Id)).ToList();
            lock (s.BagLacks)
            {
                foreach (var gone in s.BagLacks.Keys.Where(id => !lacking.Any(i => i.Id == id)).ToList()) s.BagLacks.Remove(gone);
                foreach (var item in lacking)
                {
                    if (!s.BagLacks.TryGetValue(item.Id, out var since)) { s.BagLacks[item.Id] = now; continue; }
                    if ((now - since).TotalSeconds >= Generated.Systems.PwBagConfirmSeconds && s.PutBackHere.Add(item.Id)) { due.Add(item); s.BagLacks.Remove(item.Id); }
                }
            }
            return due;
        }

        /// <summary>
        /// Your Room's actions (C2S 130D, sheets/mag_storage.json). The storage windows (Store, Take out) ask as they open and after each item, and list
        /// nothing until the server says the storage is ready (S2C 130E kind 0x12): added 2026-11-27 'Player hits Use Storage then it shows store and take
        /// out. It should be bringing up the inventory'. Before 0.6.205 nothing answered, so the window waited for ever. A take out moves the item back.
        /// </summary>
        public void RoomAction(Session s, byte[] p)
        {
            if (s.Character == null) return;
            uint kind = RoomAct.Kind(p);
            var act = Generated.MagActs.Rows.FirstOrDefault(a => a.Kind == kind);
            if (act == null || act.Does == "none") return;
            if (kind == NewRoomAsks && s.RoomDue) { s.RoomDue = false; if (IsShopRoom(map)) SendShop(s); SendRoom(s); }      // the game has made the room: its shop, then the room itself (added 2026-12-25)
            if (s.RoomOwner == null && (act.Does == "take" || act.Does.StartsWith("meseta-")) && !storage.MagSettled(s.Character)) { Log.Info(s.Character.Name + "'s mag gives and takes nothing until MongoDB answers"); return; }
            if (ShopAct(s, act.Does, p)) return;      // the room's shop, and what a visitor may do here (LobbyShop.cs, added 2026-12-25)
            if (act.Does == "resend")
            {
                // 82368D00 -> 82362040: the window wiped the room (0) or the mag and storage (1-3) and waits for them again with the ready answer (0.6.207)
                uint what = Plain(RoomAct.Stored(p), 4);
                if (what == 0) SendRoom(s);
                else if (what < 4) SendStorage(s, false);
                return;
            }
            if (act.Does == "ready")
            {
                // the window takes no button until it hears this, so waiting here is the pause after opening and after each item (mag_storage.json ready_delay_ms)
                var ready = RoomActReply.Build(s.Lid, s.Gid, Generated.MagActs.ReadyKind, 0, 0);
                if (Generated.MagActs.ReadyDelayMs <= 0) s.Conn.Send(ready);
                else System.Threading.Tasks.Task.Delay(Generated.MagActs.ReadyDelayMs).ContinueWith(_ => s.Conn.Send(ready));
                if (kind == 0x16) Log.Info(s.Character.Name + " opened the mag's storage: ready (" + storage.MagItems(s.Character).Count + " item(s) in it)");
                return;
            }
            if (act.Does == "feed-ready")
            {
                // the Give item window lists nothing until it hears this (82365848 case 0x11): +0x34 not 0, +0x38 the mag's level (99: the game's 'can't' message)
                storage.MagStatusOf(s.Character);
                int level = Storage.MagLevel(s.Character);
                s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, (uint)Generated.MagActs.FeedReadyKind, 1, (uint)level));
                Log.Info(s.Character.Name + " opened the mag's Give item (mag level " + level + ")");
                return;
            }
            if (act.Does == "synth-data") { SendSynthData(s); return; }
            if (act.Does == "synth-take") { SynthFinished(s); return; }
            if (act.Does == "jukebox-open")
            {
                var songs = new byte[Generated.MagActs.JukeboxSongs];
                for (int i = 0; i < songs.Length && i < Jukebox.Shown.Length; i++) songs[i] = (byte)(Jukebox.Shown[i] && HasSong(i) ? 1 : 0);      // sheets/jukebox.json: mission music in, songs whose file isn't in the game out
                s.Conn.Send(JukeboxSongs.Build(s.Lid, s.Gid, songs));
                return;
            }
            if (act.Does == "jukebox-play")
            {
                int song = (int)R.U32(p, 0x38);
                if (song < 0 || song >= Jukebox.Titles.Length) { Log.Info(s.Character.Name + " picked Jukebox song " + song + ", which there is not"); return; }      // added 2026-12-24
                s.Character.MagSong = song;
                storage.Save(s.Account);
                List<Session> here;
                lock (gate) here = players.ToList();
                if (!here.Contains(s)) here.Add(s);
                foreach (var o in here) o.Conn.Send(RoomActReply.Build(o.Lid, o.Gid, (uint)Generated.MagActs.JukeboxPlayKind, 0, (uint)song));
                Log.Info(s.Character.Name + " picked Jukebox song " + song + " (" + Jukebox.Titles[song] + ") (" + here.Count + " in the room hear it)");
                return;
            }
            if (act.Does == "phone-log") { PhoneLog(s, Plain(RoomAct.Stored(p), 0xFF)); return; }      // the Vision phone (LobbyPhone.cs, added 2026-12-24)
            if (act.Does == "phone-news") { PhoneNews(s); return; }
            if (act.Does == "phone-news-read") { PhoneNewsRead(s, Plain(RoomAct.Stored(p), 0xFF)); return; }
            if (act.Does == "meseta-in" || act.Does == "meseta-out") { MagMeseta(s, act.Does == "meseta-in", (long)Plain(RoomAct.Stored(p), (uint)Generated.MagActs.MesetaMax), RoomAct.Where(p)); return; }
            MagTake(s, (int)Plain(RoomAct.Count(p), 99999), Plain(RoomAct.Stored(p), Generated.MagActs.Capacity) & 0x7FFFFFF, RoomAct.Where(p));
        }

        /// <summary>Whether a Jukebox song's file is in the game's DATA folder: most came with the DLC Importer (added 2026-12-24).</summary>
        static bool HasSong(int slot) => ImportedMissions.DataDir == null || System.IO.File.Exists(System.IO.Path.Combine(ImportedMissions.DataDir, Jukebox.Files[slot]));

        /// <summary>
        /// Meseta into or out of the mag (130D kind 10 / 11: +0x38 how much, +0x40 which storage; added 2026-11-27: 'I tried to store meseta and it did not save
        /// the amount'). Off what the player carries and into the mag, or back, kept in the player's mag database (collection Meseta); the player's Meseta goes
        /// again (0115), and the window asks for the room next (130D 0x0C/0), which now carries the mag's Meseta (1327 +0x80).
        /// </summary>
        void MagMeseta(Session s, bool into, long amount, uint where)
        {
            var c = s.Character;
            long kept = storage.MagMesetaOf(c);
            string why = where == ShopStorage ? "that's the room shop's storage, not kept yet"
                : amount <= 0 ? "no amount"
                : into && amount > c.Meseta ? "they carry only " + c.Meseta
                : into && kept + amount > Generated.MagActs.MesetaMax ? "the mag holds at most " + Generated.MagActs.MesetaMax
                : !into && amount > kept ? "the mag holds only " + kept
                : !into && c.Meseta + amount > BagFile.MaxMeseta ? "they can carry at most " + BagFile.MaxMeseta : null;
            if (why != null)
            {
                Log.Info(c.Name + " can't put " + amount + " Meseta " + (into ? "into" : "out of") + " the mag: " + why);
                SendMoney(s);
                return;
            }
            c.Meseta += into ? -amount : amount;
            storage.SaveMagMeseta(c, kept + (into ? amount : -amount));
            storage.Save(s.Account);
            SendMoney(s);
            Log.Info(c.Name + (into ? " put " : " took ") + amount + " Meseta " + (into ? "into" : "out of") + " the mag (" + c.MagMeseta + " in it, " + c.Meseta + " carried)");
            Melty.Pass(into ? "mag-meseta-in" : "mag-meseta-out");
        }

        const int MagTextBytes = 0xF8;

        /// <summary>The mag and its storage (S2C 130A): the room has loaded (1328), or a storage window wiped them and waits for them again (130D kind 0x0C).</summary>
        public void SendStorage(Session s, bool loaded = true)
        {
            var c = s.Character;
            if (c == null || map.Kind != "room") return;
            if (s.RoomOwner != null)      // a visitor gets the shop, never the owner's storage (added 2026-12-25)
            {
                SendShop(s);
                if (loaded && s.RoomOwner.MagSong >= 0 && s.RoomOwner.MagSong < Jukebox.Titles.Length) s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, (uint)Generated.MagActs.JukeboxPlayKind, 0, (uint)s.RoomOwner.MagSong));      // and the song the owner picked
                return;
            }
            var text = c.MagText.Length > 0 ? Convert.FromBase64String(c.MagText) : new byte[MagTextBytes];
            var stored = storage.MagItems(c);
            var entries = new byte[stored.Count * RoomFile.StoredBytes];
            for (int i = 0; i < stored.Count; i++)
            {
                var block = BagFile.HeldBlock(c, stored[i]);
                W.U32(block, 0, (uint)i);        // a stored item goes by its storage slot (82364A88, 82368A80)
                W.Bytes(entries, i * RoomFile.StoredBytes, block, BagFile.ItemBytes);
                W.Bytes(entries, i * RoomFile.StoredBytes + BagFile.ItemBytes, BagFile.FullDetail((uint)stored[i].Code, stored[i].Name, stored[i].Element, stored[i].ElementPercent), BagFile.FullDetailBytes);
            }
            var tail = RoomFile.Storage(text, stored.Count, entries);
            if (c.RoomShop) ShopInto(tail, c);      // the shop's own part of the same block (added 2026-12-25)
            s.Conn.Send(RoomStorage.Build(s.Lid, s.Gid, s.Gid, tail));
            if (loaded && c.MagSong >= 0 && c.MagSong < Jukebox.Titles.Length) s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, (uint)Generated.MagActs.JukeboxPlayKind, 0, (uint)c.MagSong));      // the Jukebox song the room keeps
            if (loaded) Log.Info(s.Conn.Name + " room ready, mag \"" + c.MagName + "\", storage sent (" + stored.Count + " item(s) in the mag)" + (c.MagSong >= 0 ? ", Jukebox song " + c.MagSong : ""));
        }

        /// <summary>A number the game sends, put the right way round when it came byte-swapped (one of the storage window's 130D copies does, 0.6.204 log 22:33:47).</summary>
        static uint Plain(uint v, uint most)
        {
            if (v <= most) return v;
            uint w = v >> 24 | (v >> 8 & 0xFF00) | (v << 8 & 0xFF0000) | v << 24;
            return w <= most ? w : v;
        }

        const uint ShopStorage = 1;      // 130D/130F +0x40/+0x3C: 0 or 2 the mag's storage, 1 the room shop's (not kept)

        /// <summary>
        /// Store (C2S 130F, TMyRoomMenuItemStockLeave): the bag item and how many go into the mag. The game puts it in its own storage list but leaves it in its
        /// bag (0.6.208 log 23:28:44: the same Saber stored again and again); the server takes it off its bag, keeps it in the mag (stacking where the game does),
        /// saves both, and takes it off the game's bag at once with the shop's 'sold some' answer (TakeOffBag). Nothing reloads the room: 0.6.208's reload of
        /// Your Room for a fresh bag never finished loading (23:29:02, no 1328) and the game hung.
        /// </summary>
        public void MagStore(Session s, byte[] p)
        {
            var c = s.Character;
            if (c == null) return;
            if (s.RoomOwner == null && !storage.MagSettled(c)) { Log.Info(c.Name + "'s mag takes and gives nothing until MongoDB answers"); return; }
            if (ShopStore(s, p)) return;      // a remodeling ticket, the shop, a purchase, and what a visitor may not do (added 2026-12-25)
            if (StoreItem.Kind(p) == Generated.MagActs.FeedKind) { MagFeed(s, StoreItem.ItemId(p)); return; }
            if (Generated.MagActs.InsertBoardKinds.Contains(StoreItem.Kind(p))) { InsertBoard(s, p); return; }
            if (StoreItem.Kind(p) == Synthesis.SelectKind) { SynthSelect(s, p); return; }
            if (StoreItem.Kind(p) == Synthesis.MaterialKind) { SynthMaterial(s, p); return; }
            if (StoreItem.Kind(p) == Synthesis.StartKind) { SynthStart(s, p); return; }
            if (StoreItem.Kind(p) == Synthesis.CancelKind) { if (!SynthBatch(s, p)) SynthCancel(s, p); return; }
            if (Synthesis.MakeKinds.Contains(StoreItem.Kind(p))) { SynthMake(s, p); return; }
            if (StoreItem.Kind(p) == Synthesis.ChoiceKind) { SynthChoices(s); return; }
            if (StoreItem.Kind(p) == Synthesis.TakePickKind) { synthSlots[s] = (int)R.U32(p, 0x38); synthPlaces[s] = -1; Log.Info(s.Character.Name + " picked slot " + R.U32(p, 0x38) + " under Take out item"); return; }
            if (StoreItem.Kind(p) == Synthesis.DiscardKind) { SynthMake(s, p, discard: true); return; }
            uint id = StoreItem.ItemId(p), where = StoreItem.Where(p);
            int count = StoreItem.Count(p);
            var item = c.Items.FirstOrDefault(i => (uint)i.Id == id);
            string why = where == ShopStorage ? "that's the room shop's storage, not kept yet"
                : item == null ? "it isn't in the server's bag"
                : item.Equipped != 0 ? "it is equipped" : BagFile.IsFixed(item) ? "it always stays with its owner" : null;
            var stored = storage.MagItems(c);
            int limit = item == null ? 1 : BagFile.StackMax((uint)item.Code);
            if (item != null) count = Math.Max(1, Math.Min(count, item.Count));
            var onto = item == null || limit <= 1 ? null : stored.FirstOrDefault(x => x.Code == item.Code && x.Count + count <= limit);
            if (why == null && onto == null && stored.Count >= Generated.MagActs.Capacity) why = "the mag is full";
            if (why != null)
            {
                Log.Info(c.Name + " can't store " + (item?.Name ?? "item " + id.ToString("X8")) + " in the mag: " + why);
                return;      // the window asks again next (130D 0x0C/3): the storage goes back as the server has it
            }
            uint sentCode = R.U32Be(StoreItem.Item(p), 4);
            if (sentCode != (uint)item.Code) Log.Warn(c.Name + "'s game stored item " + id.ToString("X8") + " as " + sentCode.ToString("x8") + ", the server has " + ((uint)item.Code).ToString("x8") + " (" + item.Name + "): the server's kept");
            if (count >= item.Count) c.Items.Remove(item);
            else item.Count -= count;
            if (onto != null) onto.Count += count;
            else stored.Add(new BagItem { Code = item.Code, Name = item.Name, Type = item.Type, Count = count, Grind = item.Grind, GrindLimit = item.GrindLimit,
                CritAtp = item.CritAtp, CritElement = item.CritElement, Element = item.Element, ElementPercent = item.ElementPercent, PpUsed = item.PpUsed, Technics = new List<int>(item.Technics) });
            storage.SaveMagItems(c, stored);
            storage.Save(s.Account);
            TakeOffBag(s, id, count);
            Log.Info(c.Name + " stored " + item.Name + " x" + count + " in the mag (" + stored.Count + " item(s) in it)");
            Melty.Pass("mag-stored");
        }

        const uint RoomGoodGroup = 0x0B01;      // a room good's first two code bytes: 0B02 are the remodeling tickets (added 2026-12-25)
        const ushort NoGood = 0xFFFF;      // 130B +0x32 take back / 130C +0x32 the slot is empty (the game takes away anything above 0xFE, 82365808)
        const byte EmptySlot = 0xFF, UnknownBoxEntry = 0xA5;      // 1327 +0x84 empty slot; a room good's code[0] (823CA3F8); 82361820 shows entries above 0xA5 as the Unknown box (0x56 in the unpatched game; added 2026-12-22: game patch room-goods-entry-cap, the AOTI goods at 0x57-0x7F; room-goods2-*, the other 38 at 0x80-0xA5, the entry kept unsigned in its byte)

        /// <summary>A room goods slot as the character keeps it ("&lt;code hex&gt; &lt;name&gt;", added 2026-12-22): false when it is empty.</summary>
        static bool GoodIn(Character c, int slot, out uint code, out string name)
        {
            code = 0; name = "";
            if (c.RoomGoods == null || c.RoomGoods.Length != Character.RoomGoodSlots) c.RoomGoods = Enumerable.Range(0, Character.RoomGoodSlots).Select(i => c.RoomGoods != null && i < c.RoomGoods.Length ? c.RoomGoods[i] : null).ToArray();
            var kept = slot >= 0 && slot < Character.RoomGoodSlots ? c.RoomGoods[slot] : null;
            if (string.IsNullOrEmpty(kept)) return false;
            int space = kept.IndexOf(' ');
            if (!uint.TryParse(space < 0 ? kept : kept.Substring(0, space), System.Globalization.NumberStyles.HexNumber, null, out code)) return false;
            name = space < 0 ? "" : kept.Substring(space + 1);
            return true;
        }

        /// <summary>The objpack entry a room good shows as: its code[2], as the game's own offline server keeps it (823CA3F8; 0B010700 Sunflower = entry 7, myroom_m008_himawari).</summary>
        static byte GoodEntry(uint code) { return (byte)(code >> 8); }

        /// <summary>Your Room's goods as 1327 +0x84 carries them (added 2026-12-22): each slot's objpack entry, FF empty; 823618E8 places them as the room loads.</summary>
        static byte[] GoodsBlock(Character c)
        {
            var b = new byte[Character.RoomGoodSlots];
            for (int i = 0; i < b.Length; i++) b[i] = GoodIn(c, i, out var code, out _) ? GoodEntry(code) : EmptySlot;
            return b;
        }

        /// <summary>A slot of the room as the server keeps it, to everyone in the room (S2C 130C): the good's entry, or FFFF to take it away.</summary>
        void SendGood(Session s, int slot)
        {
            ushort entry = GoodIn(s.Character, slot, out var code, out _) ? GoodEntry(code) : NoGood;
            List<Session> here;
            lock (gate) here = players.ToList();
            if (!here.Contains(s)) here.Add(s);
            foreach (var o in here) o.Conn.Send(RoomGoodReply.Build(o.Lid, o.Gid, (ushort)slot, entry));
        }

        /// <summary>
        /// Your Room's goods (C2S 130B, the room's setter 8237BCA8; added 2026-12-22: 'the my room probs needs an update as well'). Place: +0x30 the slot,
        /// +0x32 0, +0x34 the bag item's id; take back: +0x32 FFFF, +0x34 FFFFFFFF. As the game's own offline server does (823CA3F8): only an item whose code
        /// starts 0B, only into an empty slot, shown as its code[2] (the xf_myroom_objpack.afs entry), one taken off the bag; taking back gives that good back
        /// and empties the slot. The server keeps the whole code and name, so the good that comes back is the one placed. The game shows nothing until the
        /// answer (S2C 130C, to everyone in the room); a refused one gets the slot as the server has it. The slots are the character's (Character.RoomGoods)
        /// and go in 1327 +0x84 when the room loads.
        /// </summary>
        public void PlaceGood(Session s, byte[] p)
        {
            var c = s.Character;
            if (c == null || s.RoomOwner != null) return;      // only the owner decorates (added 2026-12-25)
            int slot = RoomGood.Slot(p);
            bool takeBack = RoomGood.Remove(p) == NoGood || RoomGood.ItemId(p) == 0xFFFFFFFF;
            if (slot >= Character.RoomGoodSlots) { Log.Info(c.Name + " can't " + (takeBack ? "take back a room good from" : "place a room good in") + " slot " + slot + ": the room has " + Character.RoomGoodSlots); return; }
            bool full = GoodIn(c, slot, out var code, out var name);
            if (takeBack)
            {
                if (!full) { Log.Info(c.Name + " can't take back a room good from slot " + slot + ": nothing is there"); SendGood(s, slot); return; }
                uint id = (uint)BagFile.NewId(c);
                if (!BagFile.Add(c, id, code, name, 1, out var into)) { Log.Info(c.Name + " can't take back " + name + " from room slot " + slot + ": the bag has no room for it"); SendGood(s, slot); return; }
                c.RoomGoods[slot] = null;
                storage.Save(s.Account);
                SendGood(s, slot);
                s.Conn.Send(ItemPickReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, 0, ActToBag, PickOne, 0, BagFile.ItemBlock((uint)into.Id, code, 1), BagFile.FullDetail(code, name)));      // into the game's bag as GiveItem does
                Log.Info(c.Name + " took " + name + " back from room slot " + slot + " (" + c.RoomGoods.Count(g => !string.IsNullOrEmpty(g)) + " of " + Character.RoomGoodSlots + " slots used)");
                Melty.Pass("room-good-taken");
                return;
            }
            uint itemId = RoomGood.ItemId(p);
            var item = c.Items.FirstOrDefault(i => (uint)i.Id == itemId);
            string why = item == null ? "item " + itemId.ToString("X8") + " isn't in the server's bag"
                : (uint)item.Code >> 16 != RoomGoodGroup ? item.Name + " (" + ((uint)item.Code).ToString("x8") + ") isn't a room good"
                : full ? "slot " + slot + " already holds " + name : null;
            if (why != null) { Log.Info(c.Name + " can't place a room good in slot " + slot + ": " + why); SendGood(s, slot); return; }
            code = (uint)item.Code;
            name = item.Name ?? "";
            c.RoomGoods[slot] = code.ToString("x8") + " " + name;
            if (item.Count > 1) item.Count--; else c.Items.Remove(item);
            storage.Save(s.Account);
            SendGood(s, slot);
            TakeOffBag(s, itemId, 1);
            byte entry = GoodEntry(code);
            Log.Info(c.Name + " placed " + name + " in room slot " + slot + " (objpack entry " + entry + (entry > UnknownBoxEntry ? ", past the game's last model: it shows the Unknown box" : "")
                + ", " + c.RoomGoods.Count(g => !string.IsNullOrEmpty(g)) + " of " + Character.RoomGoodSlots + " slots used)");
            Melty.Pass("room-good-placed");
        }

        /// <summary>Take out (C2S 130D kind 0, TMyRoomMenuItemStockTake): the stored item in that slot, or some of its stack, goes back to the bag.</summary>
        void MagTake(Session s, int count, uint slot, uint where)
        {
            var c = s.Character;
            var stored = storage.MagItems(c);
            var st = slot < stored.Count ? stored[(int)slot] : null;
            string why = where == ShopStorage ? "that's the room shop's storage, not kept yet" : st == null ? "nothing is stored in slot " + slot : null;
            if (st != null) count = Math.Max(1, Math.Min(count, st.Count));
            byte[] block = null;
            if (why == null)
            {
                if (count >= st.Count && BagFile.StackMax((uint)st.Code) <= 1)
                {
                    if (c.Items.Count >= BagFile.MaxItems) why = "the bag is full";
                    else { st.Id = BagFile.NewId(c); c.Items.Add(st); stored.Remove(st); BagFile.KeepOffPalette(c, st); block = BagFile.HeldBlock(c, st); }
                }
                else
                {
                    int before = c.Items.Count;
                    if (!BagFile.Add(c, (uint)BagFile.NewId(c), (uint)st.Code, st.Name, count, out var into)) why = "the bag has no room for it";
                    else
                    {
                        if (c.Items.Count > before) BagFile.KeepOffPalette(c, into);      // a new stack, off the palette; onto a stack it is where that stack is
                        st.Count -= count; if (st.Count <= 0) stored.Remove(st); block = BagFile.ItemBlock((uint)into.Id, (uint)st.Code, count);
                    }
                }
            }
            if (why != null)
            {
                Log.Info(c.Name + " can't take " + (st?.Name ?? "an item") + " out of the mag: " + why);
                return;
            }
            storage.SaveMagItems(c, stored);
            storage.Save(s.Account);
            // into the game's bag as a picked-up item arrives (ItemPickReply action 0xB, as GiveItem and PutBack do), no room reload; its Slot asks the
            // game patch to keep it off the palette (bag_palette.json, 2026-11-27: taken out of the mag, not auto equipped)
            s.Conn.Send(ItemPickReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, MagActs.NoPaletteSlot, ActToBag, PickOne, 0, block, BagFile.FullDetail((uint)st.Code, st.Name)));
            Log.Info(c.Name + " took " + st.Name + " x" + count + " out of the mag (" + stored.Count + " item(s) left in it)");
            Melty.Pass("mag-taken");
        }

        const int BoardBoxBytes = 0x808, BoardSlotBytes = 0x3C, BoardBytes = 0x20, BoardCountAt = 8, NameBytes = 0x2E;
        const ushort SynthBoardKind = 0, SynthMaterialKind = 1, SynthSlotKind = 2, SynthNameKind = 3, SynthChoiceKind = 4, SynthMaterialItemKind = 4, AnySlot = 0xFFFF;

        /// <summary>The mag's synthesis board box as 1327 +0x104 carries it (room_data.json mag-boards): each board's 0x20 bytes at the start of its 0x3C-byte slot.</summary>
        byte[] BoardBox(Character c)
        {
            var box = new byte[BoardBoxBytes];
            var slots = storage.MagBoardsOf(c);
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] == null) continue;
                Buffer.BlockCopy(slots[i], 0, box, i * BoardSlotBytes, BoardBytes);
                if (JobOf(c, i) != null) W.U16(box, i * BoardSlotBytes + Synthesis.RoomSynthesizingAt, 1);      // synthesizing: Take out item lists it (82362628)
            }
            return box;
        }

        static byte[] BoardName(byte[] block)
        {
            var name = new byte[NameBytes];
            if (block == null) return name;
            uint code = (uint)(block[4] << 24 | block[5] << 16 | block[6] << 8 | block[7]);
            var text = System.Text.Encoding.Unicode.GetBytes(Shops.Catalog.FirstOrDefault(x => x.Code == code)?.Name ?? "");
            Buffer.BlockCopy(text, 0, name, 0, Math.Min(text.Length, NameBytes - 2));
            return name;
        }

        /// <summary>
        /// A synthesis window opened (130D kind 7, mag_storage.json synth-data): it has emptied the mag's synthesis manager and waits for all of it again, as the
        /// game's own offline server sends it (823D0AA0): for each of the 32 slots S2C 131B kind 0 (the board in it and its name), kind 2 (its product, and at
        /// +0x5E how many can be made now, 823E9A20, which the window reads as 82385B90) and kind 1 four times (each material, its count, and at +0x5E how
        /// many the mag's storage holds, 823E95D0: the game's synthesis takes its materials from the mag's storage, 823CC7E0 / 823CC668).
        /// </summary>
        void SendSynthData(Session s)
        {
            var slots = storage.MagBoardsOf(s.Character);
            var stored = storage.MagItems(s.Character);
            var none = new byte[BoardBytes];
            int boards = 0;
            for (ushort slot = 0; slot < Generated.MagActs.BoardSlots; slot++)
            {
                var block = slots[slot];
                if (block != null) boards++;
                var recipe = RecipeOf(block);
                var job = JobOf(s.Character, slot);
                int place = job?.Place ?? PlaceOf(s, slot, recipe);
                ushort state = (ushort)((job != null ? 1 : 0) + (recipe != null && recipe.Materials.Any(m => m.How == 1) ? 10 : 0));      // 823E8EC0: synthesizing, +10 a [???] slot
                var (usedNow, usesAll) = recipe == null ? (0, 0) : BoardUses(s.Character, slot, recipe);
                s.Conn.Send(SynthSlot.Build(s.Lid, s.Gid, SynthBoardKind, slot, state, (ushort)(block != null && (recipe == null || AtOnce(recipe)) ? 1 : 0), 0, block ?? none, (ushort)usedNow,
                    (ushort)usesAll, 0, BoardName(block)));      // +0x5C used, +0x5E all the slot's uses (client +0x190 / +0x192): over 1 the window asks 'How many do you want to synthesize?' (82375B50 state 3)
                s.Conn.Send(SynthSlot.Build(s.Lid, s.Gid, SynthSlotKind, slot, (ushort)(recipe == null ? 0 : Synthesis.SuccessPercent), (ushort)(job?.Count ?? 0), (uint)(job == null ? 0 : job.MinutesLeft),
                    recipe == null ? none : BagFile.ItemBlock(0, OutputOf(recipe, place).Product, 1), 0, (ushort)(short)(recipe == null ? 0 : Makeable(s.Character, recipe, slot, stored, place)), 0, new byte[NameBytes]));
                s.Conn.Send(TakeRoom(s, slot, recipe, job, stored));
                for (ushort m = 0; m < Generated.MagActs.MaterialSlots; m++) s.Conn.Send(MaterialSlot(s, slot, m, recipe, place, stored));
            }
            Log.Info(s.Character.Name + " opened the mag's synthesis: " + boards + " board(s) inserted");
        }

        /// <summary>
        /// Insert board (C2S 130F kind 2 or 5, TMyRoomMenuProductBoard's Yes; added 2026-12-04: 'It should then allow me to submit in the grinder C board in my
        /// inventory to the mag'): the board goes off the server's bag (the game has taken it off its own already) into the slot named (+0x32), or the first
        /// free one, as the offline server does (823CF358), and stays in the mag's file; the next synthesis window and the room carry it.
        /// </summary>
        void InsertBoard(Session s, byte[] p)
        {
            var c = s.Character;
            uint id = StoreItem.ItemId(p);
            int slot = StoreItem.Count(p);
            var item = c.Items.FirstOrDefault(i => (uint)i.Id == id);
            var slots = storage.MagBoardsOf(c);
            uint code = item == null ? 0 : (uint)item.Code;
            int stackOn = Synthesis.BoardStack && item != null ? Array.FindIndex(slots, b => b != null && (uint)(b[4] << 24 | b[5] << 16 | b[6] << 8 | b[7]) == code && BoardCount(b) < Synthesis.BoardStackMax) : -1;
            if (stackOn >= 0 && (slot == AnySlot || slot == stackOn || slot < slots.Length && slots[slot] != null && RecipeOf(slots[slot])?.Board == code))
            {
                int now = BoardCount(slots[stackOn]) + 1;      // the same board again: onto its stack (synthesis.json board_stack)
                W.U32(slots[stackOn], BoardCountAt, (uint)now);
                if (item.Count <= 1) c.Items.Remove(item); else item.Count--;
                storage.SaveMagBoards(c, slots);
                storage.Save(s.Account);
                Log.Info(c.Name + " stacked " + item.Name + " onto the mag's board slot " + stackOn + " (" + now + " there)");
                Melty.Pass("mag-board-inserted");
                return;
            }
            if (slot == AnySlot) slot = Array.FindIndex(slots, b => b == null);
            string why = item == null ? "it isn't in the server's bag" : (uint)item.Code >> 24 != 0x0D ? item.Name + " isn't a synthesis board"
                : slot < 0 ? "all " + slots.Length + " board slots are taken" : slot >= slots.Length ? "there is no board slot " + slot : null;
            if (why != null) { Log.Info(c.Name + " can't insert board " + (item?.Name ?? id.ToString("X8")) + " into the mag: " + why); return; }
            var block = BagFile.ItemBlock((uint)item.Id, code, 1, c);      // the board the bag holds, not the bytes the game sent: those could name any board (mended 2026-12-25)
            string replaced = slots[slot] == null ? "" : " (over the board that was in it)";
            slots[slot] = block;
            c.MagBoardsUsed[slot] = 0;
            if (item.Count <= 1) c.Items.Remove(item); else item.Count--;
            storage.SaveMagBoards(c, slots);
            storage.Save(s.Account);
            Log.Info(c.Name + " inserted " + item.Name + " into the mag's board slot " + slot + replaced + " (" + slots.Count(b => b != null) + " board(s) in it)");
            Melty.Pass("mag-board-inserted");
        }

        static Synthesis.Recipe RecipeOf(byte[] block)
        {
            if (block == null) return null;
            uint code = (uint)(block[4] << 24 | block[5] << 16 | block[6] << 8 | block[7]);
            return Synthesis.Recipes.FirstOrDefault(r => r.Board == code);
        }

        readonly Dictionary<Session, int> synthSlots = new Dictionary<Session, int>();      // the board slot each player picked for synthesis (130F kind 6)
        readonly Dictionary<Session, (int Slot, int Count)> synthBatch = new Dictionary<Session, (int, int)>();      // a make-at-once board's slot and the How many picked (130F kind 12)
        readonly Dictionary<Session, int> synthPlaces = new Dictionary<Session, int>();      // the choice picked for its [???] slots (130F kind 3), -1 none yet

        /// <summary>The choice a slot's [???] materials use: the one picked for the board being worked on, else -1 (none yet); a board with no [???] slot uses 0.</summary>
        int PlaceOf(Session s, int slot, Synthesis.Recipe r)
        {
            if (r == null || !r.Materials.Any(m => m.How == 1)) return 0;
            return synthSlots.TryGetValue(s, out int picked) && picked == slot && synthPlaces.TryGetValue(s, out int place) ? place : -1;
        }

        /// <summary>The product a choice makes (823EC410: the Output row's entry at that place; none picked: the first).</summary>
        static Synthesis.Output OutputOf(Synthesis.Recipe r, int place) { return r.Outputs[Math.Max(0, Math.Min(place, r.Outputs.Length - 1))]; }

        /// <summary>A material slot's item and count for a choice: a [???] slot (how 1) the picked place's choice, any other its table entry.</summary>
        static (uint Item, int Count, string Name) ChoiceOf(Synthesis.Material m, int place)
        {
            if (m.How == 1 && m.Choices.Length > 0)
            {
                int j = Math.Max(0, Math.Min(place, m.Choices.Length - 1));
                return (m.Choices[j], m.ChoiceCounts[j], m.ChoiceNames[j]);
            }
            return (m.Item, m.Count, m.Name);
        }

        /// <summary>
        /// S2C 130E kind 11 for a slot (offline 823D0408, sent with the synthesis data; client 823857B0 +0x19C / +0x1A0, read by Take out, 823862A0): room for its
        /// product in the mag's storage and in the bag. A synthesis not finished yet gets none, so the game won't take it out (online it counts no time itself).
        /// </summary>
        byte[] TakeRoom(Session s, ushort slot, Synthesis.Recipe recipe, SynthJob job, List<BagItem> stored)
        {
            var c = s.Character;
            uint product = job?.Product ?? (recipe == null ? 0 : recipe.Product);
            bool ready = job == null || job.MinutesLeft == 0;
            int max = product == 0 ? 0 : Math.Max(1, BagFile.StackMax(product));
            int inStorage = Held(stored, product), inBag = Has(c, product);
            // how many more of it fit (offline 823E9DD0 / 823E9E48): a new stack where there's a free place, else what the stack it's on still takes
            int storageRoom = product == 0 || !ready ? 0 : stored.Count < Generated.MagActs.Capacity ? max : inStorage > 0 ? Math.Max(0, max - inStorage % max) : 0;
            int bagRoom = product == 0 || !ready ? 0 : c.Items.Count < BagFile.MaxItems ? max : inBag > 0 ? Math.Max(0, max - inBag % max) : 0;
            var p = RoomActReply.Build(s.Lid, s.Gid, (uint)Synthesis.TakeReplyKind, slot, (uint)storageRoom);
            W.U32(p, 0x40, (uint)bagRoom);
            return p;
        }

        /// <summary>S2C 131B kind 1, one material slot (as 823CFE48): its item (the choice), how it is chosen, the count one takes and how many the mag's storage holds.</summary>
        byte[] MaterialSlot(Session s, ushort slot, ushort m, Synthesis.Recipe recipe, int place, List<BagItem> stored)
        {
            var mat = recipe != null && m < recipe.Materials.Length && recipe.Materials[m].How != 0 ? recipe.Materials[m] : null;
            if (mat == null) return SynthSlot.Build(s.Lid, s.Gid, SynthMaterialKind, slot, m, 0, 0, new byte[BoardBytes], 0, 0, 0, new byte[NameBytes]);
            var (item, count, _) = ChoiceOf(mat, place);
            int held = mat.How == 1 && place < 0 ? mat.Choices.Select((c, j) => Held(stored, c) >= mat.ChoiceCounts[j] ? mat.ChoiceCounts[j] : 0).DefaultIfEmpty(0).Max() : Held(stored, item);      // 823E95D0 with none picked
            return SynthSlot.Build(s.Lid, s.Gid, SynthMaterialKind, slot, m, (ushort)mat.How, 0, BagFile.ItemBlock(0, item, count), (ushort)count, (ushort)Math.Min(ushort.MaxValue, held), 0, new byte[NameBytes]);
        }

        /// <summary>What a recipe takes, how many times over: each used material slot's item and count (sheets/synthesis.json, the game's 823E89E8).</summary>
        static Dictionary<uint, int> Needs(Synthesis.Recipe r, int times, int place = 0)
        {
            var needs = new Dictionary<uint, int>();
            foreach (var m in r.Materials.Where(m => m.How != 0))
            {
                var (item, count, _) = ChoiceOf(m, place);
                if (item == 0) continue;
                needs[item] = (needs.TryGetValue(item, out int n) ? n : 0) + count * times;
            }
            return needs;
        }

        static int Has(Character c, uint code) { return c.Items.Where(i => (uint)i.Code == code).Sum(i => i.Count); }
        static int Held(List<BagItem> stored, uint code) { return stored.Where(i => (uint)i.Code == code).Sum(i => i.Count); }

        const int NotEnough = -10, NoRoom = -11, MakeCap = 99;      // the game's 823E9A20: 0xF6, 0xF5, at most 'c'

        /// <summary>How many boards a slot's stack holds (the board's +8 count; synthesis.json board_stack).</summary>
        static int BoardCount(byte[] block) { return block == null ? 0 : Math.Max(1, (int)R.U32(block, BoardCountAt)); }

        static byte[] BoardIn(Character c, int slot)
        {
            var t = slot >= 0 && slot < c.MagBoards.Length ? c.MagBoards[slot] : null;
            return string.IsNullOrEmpty(t) ? null : Convert.FromBase64String(t);
        }

        /// <summary>Uses left in a slot: board_byte for each board in its stack, less those spent (MagBoardsUsed); boards_kept: no limit.</summary>
        static int UsesLeft(Character c, int slot, Synthesis.Recipe r)
        {
            if (Synthesis.BoardsKept) return MakeCap;
            int used = slot >= 0 && slot < c.MagBoardsUsed.Length ? c.MagBoardsUsed[slot] : 0;
            return r.BoardByte * BoardCount(BoardIn(c, slot)) - used;
        }

        /// <summary>
        /// A board the game makes at once, no timer (offline 823E8F68 -> 823EBAE0, 131B kind 0 +0x36 = 1; synthesis.json make_at_once): not a weapon, shield or
        /// disk board (code byte 1 = 1-4 or 7; the second weapon boards 10-12 too, added 2026-12-22), no [???] material choices and no element. Grinder boards are: picking their slot asks how many.
        /// </summary>
        static bool AtOnce(Synthesis.Recipe r)
        {
            int kind = (int)(r.Board >> 16 & 0xFF);
            return Synthesis.MakeAtOnce && !(kind >= 1 && kind <= 4 || kind == 7 || kind >= 10 && kind <= 12) && r.Materials.All(m => m.How != 1) && r.Outputs.All(o => o.Element == 0);
        }

        /// <summary>
        /// How many for a make-at-once board (C2S 130F kind 12 from the slot list, 82376108 case 5 -> 82369068: +0x32 the count, +0x48 the item (+0x4C its code: the board, seen 2026-12-10); the same kind
        /// as Cancel, which names a slot with a job). The slot is the idle make-at-once one making that product. The game then asks Finished pieces (130D kind 6)
        /// and sends 13 / 14 / 15 with the count. False when it isn't one (then it is a Cancel).
        /// </summary>
        bool SynthBatch(Session s, byte[] p)
        {
            var c = s.Character;
            var item = StoreItem.Item(p);
            uint product = (uint)(item[4] << 24 | item[5] << 16 | item[6] << 8 | item[7]);
            int count = StoreItem.Count(p);
            var slots = storage.MagBoardsOf(c);
            if (synthSlots.TryGetValue(s, out int under) && JobOf(c, under) != null) return false;      // the slot picked is synthesizing: a Cancel
            var idle = Enumerable.Range(0, slots.Length).Where(i => slots[i] != null && JobOf(c, i) == null && RecipeOf(slots[i]) is Synthesis.Recipe r && AtOnce(r)).ToList();
            // the game names the board here (e.g. 0D050F00 [B] Grinder C), not its product (0F010400 Grinder C+5): either matches (board added 2026-12-10)
            var match = idle.Where(i => RecipeOf(slots[i]) is Synthesis.Recipe r && (r.Board == product || OutputOf(r, 0).Product == product)).ToList();
            int slot = match.Count > 0 ? (synthSlots.TryGetValue(s, out int picked) && match.Contains(picked) ? picked : match[0]) : product == 0 && idle.Count == 1 ? idle[0] : -1;
            if (slot < 0 || count < 1 || count > MakeCap) return false;
            synthBatch[s] = (slot, count);
            synthSlots[s] = slot;
            synthPlaces[s] = -1;
            s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, (uint)Synthesis.CancelReplyKind, 0, 0));      // the offline server answers kind 12 so (823D04B0)
            var recipe = RecipeOf(slots[slot]);
            Log.Info(c.Name + " asked to make " + OutputOf(recipe, 0).Name + " x" + count + " at once from " + recipe.BoardName + " (slot " + slot + ", can make " + Makeable(c, recipe, slot, storage.MagItems(c)) + ")");
            return true;
        }

        /// <summary>
        /// A slot's uses for the window (131B kind 0 +0x5C / +0x5E): those spent and all its boards' (board_byte x the stack). Added 2026-12-05: 'make it where we can
        /// make multiple grinders at a time for the number of boards that we have and have it ask': the game asks how many only when all the uses are over 1, and
        /// offers up to Makeable (131B kind 2 +0x5E). boards_kept: the cap.
        /// </summary>
        static (int Used, int All) BoardUses(Character c, int slot, Synthesis.Recipe r)
        {
            if (Synthesis.BoardsKept) return (0, MakeCap);
            int used = slot >= 0 && slot < c.MagBoardsUsed.Length ? c.MagBoardsUsed[slot] : 0;
            return (used, Math.Min(ushort.MaxValue, r.BoardByte * BoardCount(BoardIn(c, slot))));
        }

        /// <summary>Spends n uses of a slot's boards: a board off the stack for each board_byte uses, the slot empty when none is left. Says what became of it.</summary>
        static string SpendBoardUses(Character c, byte[][] slots, int slot, Synthesis.Recipe r, int n)
        {
            if (Synthesis.BoardsKept || slots[slot] == null) return Synthesis.BoardsKept ? "; the board stays for the next one" : "";
            c.MagBoardsUsed[slot] += n;
            int count = BoardCount(slots[slot]);
            while (count > 0 && c.MagBoardsUsed[slot] >= r.BoardByte) { count--; c.MagBoardsUsed[slot] -= r.BoardByte; }
            if (count <= 0) { slots[slot] = null; c.MagBoardsUsed[slot] = 0; return "; the boards in slot " + slot + " are used up"; }
            W.U32(slots[slot], BoardCountAt, (uint)count);
            return "; " + count + " board(s) left in slot " + slot;
        }

        /// <summary>
        /// How many a board slot can make now, as the game works it out (823E9A20): each material's count in the mag's storage over what one takes (any short:
        /// -10, not enough materials); a weapon, shield or disk board (code[1] 1-4, 7) one at a time; else no more than the board's uses left (synthesis.json
        /// board_byte less the times used) and the room the bag has for the product (none: -11).
        /// </summary>
        int Makeable(Character c, Synthesis.Recipe r, int slot, List<BagItem> stored, int place = 0)
        {
            int n = MakeCap;
            if (place < 0)      // [???] slots not filled yet: makeable when some choice has enough (823E95D0 with none picked)
                place = Enumerable.Range(0, r.Materials.Where(m => m.How == 1).Select(m => m.Choices.Length).DefaultIfEmpty(1).Max())
                    .Where(j => Needs(r, 1, j).All(x => Held(stored, x.Key) >= x.Value)).DefaultIfEmpty(0).First();
            foreach (var need in Needs(r, 1, place))
            {
                int held = Held(stored, need.Key);
                if (held < need.Value) return NotEnough;
                n = Math.Min(n, held / need.Value);
            }
            int kind = (int)(r.Board >> 16 & 0xFF);
            if (kind <= 4 || kind == 7 || kind >= 10 && kind <= 12) return 1;      // kinds 10-12 (0D0A-0D0C) are weapon boards too (added 2026-12-22)
            n = Math.Min(n, Math.Max(0, UsesLeft(c, slot, r)));      // the slot's stack of boards x their uses, less those spent (boards_kept: no limit)
            uint product = OutputOf(r, place).Product;
            int max = BagFile.StackMax(product), inBag = Has(c, product);
            int bagRoom = c.Items.Count < BagFile.MaxItems ? max : Math.Max(0, max - inBag), storageRoom = stored.Count < Generated.MagActs.Capacity ? max : 0;
            int room = Math.Max(bagRoom, storageRoom);      // the game's 823E9A20: room in the bag or in storage (-11 only when neither has any)
            if (room < 1) return NoRoom;
            return Math.Min(n, room);
        }

        /// <summary>
        /// Synthesize an item: the board picked (C2S 130F kind 6, +0x38 its slot, +0x48 the board; added 2026-12-04: 'I have the material that should be
        /// used for grinder C but its not making the grinder item'). The game waits for S2C 130E kinds 3 and 4, as the offline server answers (823D0518).
        /// </summary>
        void SynthSelect(Session s, byte[] p)
        {
            var c = s.Character;
            int slot = (int)R.U32(p, 0x38);
            var slots = storage.MagBoardsOf(c);
            var block = slot >= 0 && slot < slots.Length ? slots[slot] : null;
            var recipe = RecipeOf(block) ?? RecipeOf(StoreItem.Item(p));
            synthSlots[s] = slot;
            synthPlaces[s] = -1;
            foreach (int kind in Synthesis.SelectReplyKinds) s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, (uint)kind, 0, 0));
            if (recipe == null) { Log.Info(c.Name + " picked board slot " + slot + " to synthesize: no recipe for it in sheets/synthesis.json"); return; }
            Log.Info(c.Name + " picked " + recipe.BoardName + " (slot " + slot + ") to make " + recipe.ProductName + ": needs " +
                string.Join(", ", Needs(recipe, 1).Select(n => (Synthesis.Recipes.SelectMany(r => r.Materials).FirstOrDefault(m => m.Item == n.Key)?.Name ?? n.Key.ToString("x8")) + " x" + n.Value + " (the mag's storage has " + Held(storage.MagItems(c), n.Key) + ")")) +
                "; can make " + Makeable(c, recipe, slot, storage.MagItems(c), PlaceOf(s, slot, recipe)) + (recipe.Materials.Any(m => m.How == 1) ? " (its [???] slots wait for a pick)" : ""));
        }

        /// <summary>
        /// The board's [???] choices (C2S 130F kind 16): for each material slot and each of its 8 choices S2C 131B kind 4 (offline 823D0B98 -> 823D0128;
        /// client 823856B8): +0x34 slot x 10 + choice, the choice's item, +0x5C the count one takes, +0x5E how many the mag's storage holds.
        /// </summary>
        void SynthChoices(Session s)
        {
            var c = s.Character;
            int slot = synthSlots.TryGetValue(s, out int picked) ? picked : -1;
            var slots = storage.MagBoardsOf(c);
            var recipe = slot >= 0 && slot < slots.Length ? RecipeOf(slots[slot]) : null;
            if (recipe == null) return;
            var stored = storage.MagItems(c);
            for (int m = 0; m < Generated.MagActs.MaterialSlots; m++)
                for (int j = 0; j < 8; j++)
                {
                    var mat = m < recipe.Materials.Length ? recipe.Materials[m] : null;
                    bool has = mat != null && mat.How != 0 && j < mat.Choices.Length;
                    uint item = has ? mat.Choices[j] : 0; int count = has ? mat.ChoiceCounts[j] : 0;
                    s.Conn.Send(SynthSlot.Build(s.Lid, s.Gid, SynthChoiceKind, (ushort)slot, (ushort)(m * 10 + j), 0, 0, has ? BagFile.ItemBlock(0, item, count) : new byte[BoardBytes],
                        (ushort)count, (ushort)Math.Min(ushort.MaxValue, has ? Held(stored, item) : 0), 0, has ? NameOf(mat.ChoiceNames[j]) : new byte[NameBytes]));
                }
        }

        static byte[] NameOf(string text)
        {
            var name = new byte[NameBytes]; var b = System.Text.Encoding.Unicode.GetBytes(text ?? "");
            Buffer.BlockCopy(b, 0, name, 0, Math.Min(b.Length, NameBytes - 2));
            return name;
        }

        /// <summary>
        /// A material picked for a [???] slot (C2S 130F kind 3, +0x32 the material slot, +0x48 the item; added 2026-12-05: 'setup the other boards'): as the
        /// offline server does (823D0620 -> 823EA008) the place is the first choice of that item in that slot, and every [???] slot takes that place's choice;
        /// answered S2C 130E kind 7 (+0x34 the place), 131B kind 2 (its product), and for each slot 1310 kind 4 (the choice, with the storage's count) and 131B kind 1.
        /// </summary>
        void SynthMaterial(Session s, byte[] p)
        {
            var c = s.Character;
            var item = StoreItem.Item(p);
            uint code = (uint)(item[4] << 24 | item[5] << 16 | item[6] << 8 | item[7]);
            int m = StoreItem.Count(p);
            int slot = synthSlots.TryGetValue(s, out int picked) ? picked : -1;
            var slots = storage.MagBoardsOf(c);
            var recipe = slot >= 0 && slot < slots.Length ? RecipeOf(slots[slot]) : null;
            var mat = recipe != null && m >= 0 && m < recipe.Materials.Length ? recipe.Materials[m] : null;
            int place = mat == null ? -1 : Array.IndexOf(mat.Choices, code);
            if (place < 0)
            {
                s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, (uint)Synthesis.MaterialReplyKind, 0xFFFFFFFF, 0));
                Log.Info(c.Name + " put " + code.ToString("x8") + " in material slot " + m + ": " + (recipe == null ? "no board picked" : "not one of that slot's choices"));
                return;
            }
            synthPlaces[s] = place;
            var stored = storage.MagItems(c);
            s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, (uint)Synthesis.MaterialReplyKind, (uint)place, 0));
            var output = OutputOf(recipe, place);
            int previewElement = Synthesis.ElementRows.FirstOrDefault(e => e.Row == output.Element)?.Element ?? 0;
            s.Conn.Send(SynthSlot.Build(s.Lid, s.Gid, SynthSlotKind, (ushort)slot, (ushort)Synthesis.SuccessPercent, 0, 0, ProductBlock(output.Product, 1, (output.Product >> 24) <= BagFile.LineType ? previewElement : 0, 0), 0,
                (ushort)(short)Makeable(c, recipe, slot, stored, place), 0, new byte[NameBytes]));
            for (ushort i = 0; i < Generated.MagActs.MaterialSlots; i++)
            {
                var mi = i < recipe.Materials.Length && recipe.Materials[i].How != 0 ? recipe.Materials[i] : null;
                var ch = mi == null ? (0u, 0, "") : ChoiceOf(mi, place);
                s.Conn.Send(SynthItem.Build(s.Lid, s.Gid, SynthMaterialItemKind, i, mi == null ? new byte[BoardBytes] : BagFile.ItemBlock(0, ch.Item1, Held(stored, ch.Item1))));
                s.Conn.Send(MaterialSlot(s, (ushort)slot, i, recipe, place, stored));
            }
            Log.Info(c.Name + " picked " + mat.ChoiceNames[place] + " for " + recipe.BoardName + "'s [???] slots: makes " + output.Name + (previewElement > 0 ? " (" + ElementName(previewElement) + ")" : ""));
        }

        /// <summary>A synthesis under way in a board slot (Character.MagBoardJobs: "product count finishUtcTicks").</summary>
        sealed class SynthJob
        {
            public uint Product, Board; public int Count, Place, Element, ElementPercent; public DateTime Finish;
            public int MinutesLeft { get { double m = (Finish - DateTime.UtcNow).TotalMinutes; return m <= 0 ? 0 : Math.Min(0x1733, (int)Math.Ceiling(m)); } }
            public override string ToString() { return Product.ToString("x8") + " " + Count + " " + Finish.Ticks + " " + Place + " " + Board.ToString("x8") + " " + Element + " " + ElementPercent; }
            /// <summary>The recipe it follows: its board's (0.6.262 jobs have none written: the one whose products have it).</summary>
            public Synthesis.Recipe Recipe { get { var p = Product; var b = Board; return Synthesis.Recipes.FirstOrDefault(r => b != 0 ? r.Board == b : r.Outputs.Any(o => o.Product == p)); } }
            public Synthesis.Output Output { get { var r = Recipe; var p = Product; return r?.Outputs.FirstOrDefault(o => o.Product == p) ?? (r == null ? null : OutputOf(r, Place)); } }
        }

        static SynthJob JobOf(Character c, int slot)
        {
            var t = slot >= 0 && slot < c.MagBoardJobs.Length ? c.MagBoardJobs[slot] : null;
            var parts = (t ?? "").Split(' ');
            if (parts.Length != 3 && parts.Length != 5 && parts.Length != 7) return null;      // 0.6.262: product count ticks; 0.6.264 place and board; then element and %
            try
            {
                return new SynthJob { Product = Convert.ToUInt32(parts[0], 16), Count = int.Parse(parts[1]), Finish = new DateTime(long.Parse(parts[2]), DateTimeKind.Utc),
                    Place = parts.Length >= 5 ? int.Parse(parts[3]) : 0, Board = parts.Length >= 5 ? Convert.ToUInt32(parts[4], 16) : 0,
                    Element = parts.Length == 7 ? int.Parse(parts[5]) : 0, ElementPercent = parts.Length == 7 ? int.Parse(parts[6]) : 0 };
            }
            catch (FormatException) { return null; }
        }

        static readonly Random synthRandom = new Random();

        /// <summary>
        /// The element a product gets (added 2026-12-05: 'setup the elements for the weapons customizable'): its output's ElementTbl row (synthesis.json
        /// element_rows; the photon picked for a [???] board) gives the element, and the % is rolled from the row's chances (823EBF70). Weapons and lines only.
        /// </summary>
        static (int Element, int Percent) RollElement(Synthesis.Output o)
        {
            var row = Synthesis.ElementRows.FirstOrDefault(e => e.Row == o.Element);
            if (row == null || (o.Product >> 24 != BagFile.WeaponType && o.Product >> 24 != BagFile.LineType)) return (0, 0);
            int roll, at = 0;
            lock (synthRandom) roll = synthRandom.Next(100) + 1;
            for (int k = 0; k < row.Weights.Length; k++) { at += row.Weights[k]; if (roll <= at) return (row.Element, row.Percents[k]); }
            return (row.Element, row.Percents.Last());
        }

        static string ElementName(int number) { return Zones.ElementNames.TryGetValue(number, out var n) ? n : "element " + number; }

        /// <summary>The product as a bag entry with its own element (item +0x14 / +0x15 = tail +8 / +9), for the window.</summary>
        static byte[] ProductBlock(uint product, int count, int element, int percent)
        {
            var b = BagFile.ItemBlock(0, product, count);
            if (element > 0) { b[ProductElementAt] = (byte)element; b[ProductElementAt + 1] = (byte)percent; }
            return b;
        }
        const int ProductElementAt = 0x14;

        /// <summary>A recipe's time for this mag: each level takes Synthesis.LevelSpeedPercent off, at most LevelSpeedMaxPercent ('it can take less time if your
        /// partner machine has a high level'); at least a minute.</summary>
        static int SynthMinutes(int baseMinutes, int magLevel)
        {
            double off = Math.Min(Synthesis.LevelSpeedMaxPercent, Math.Max(0, magLevel) * Synthesis.LevelSpeedPercent);
            return Math.Max(1, (int)Math.Ceiling(baseMinutes * (100 - off) / 100));
        }

        /// <summary>
        /// Begin synthesis (C2S 130F kind 11, the window's 'All materials have been inserted. Do you want to begin synthesizing?' Yes, 82378180 state 6;
        /// +0x38 how many; added 2026-12-05: 'setting up the slots and a timer for synthesyzing'): the materials come off the mag's storage now, the slot
        /// keeps the product and its finish time (synthesis.json minutes), and the game is told the hours (S2C 130E kind 10, 82384EE0, 'The item should be
        /// done in about %d hours.'). The slot's 131B then carries how many and the minutes left until Finished pieces can take it.
        /// </summary>
        void SynthStart(Session s, byte[] p)
        {
            var c = s.Character;
            var slots = storage.MagBoardsOf(c);
            int slot = synthSlots.TryGetValue(s, out int picked) ? picked : -1;
            var recipe = slot >= 0 && slot < slots.Length ? RecipeOf(slots[slot]) : null;
            var stored = storage.MagItems(c);
            int place = PlaceOf(s, slot, recipe);
            int can = recipe == null || place < 0 ? 0 : Makeable(c, recipe, slot, stored, place);
            string why = recipe == null ? "no board picked" : JobOf(c, slot) != null ? "that slot is already synthesizing" : place < 0 ? "its [???] slots have no material picked" : can == NotEnough ? "the mag's storage is short of materials" : can == NoRoom ? "no room in the bag" : can < 1 ? "the board is used up" : null;
            if (why != null)
            {
                s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, (uint)Synthesis.StartReplyKind, 0, 0));
                Log.Info(c.Name + " can't begin synthesis in slot " + slot + ": " + why);
                return;
            }
            int count = Math.Max(1, Math.Min(can, (int)R.U32(p, 0x38)));
            var needs = Needs(recipe, count, place);
            foreach (var n in needs)
            {
                int left = n.Value;
                foreach (var st in stored.Where(i => (uint)i.Code == n.Key).ToList())
                {
                    if (left <= 0) break;
                    int take = Math.Min(left, st.Count);
                    if (take >= st.Count) stored.Remove(st); else st.Count -= take;
                    left -= take;
                }
            }
            var output = OutputOf(recipe, place);
            int level = Storage.MagLevel(c), minutes = SynthMinutes(output.Minutes, level);
            var (element, percent) = RollElement(output);
            var job = new SynthJob { Product = output.Product, Board = recipe.Board, Place = place, Count = count, Finish = DateTime.UtcNow.AddMinutes(minutes), Element = element, ElementPercent = percent };
            c.MagBoardJobs[slot] = job.ToString();
            c.MagBoardPaid[slot] = job.Finish.Ticks + " " + string.Join(",", needs.Select(n => n.Key.ToString("x8") + ":" + n.Value));
            storage.SaveMagItems(c, stored);
            storage.SaveMagBoards(c, slots);
            storage.Save(s.Account);
            int hours = (minutes + 59) / 60;
            s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, (uint)Synthesis.StartReplyKind, (uint)hours, 0));
            Log.Info(c.Name + " began synthesizing " + output.Name + (element > 0 ? " (" + ElementName(element) + " " + percent + "%)" : "") + " x" + count + " in slot " + slot + " (" + recipe.BoardName + "): done in " + minutes + " min (" + output.Minutes + " less " + (output.Minutes - minutes) + " for mag level " + level + ", " +
                job.Finish.ToLocalTime().ToString("HH:mm") + "), using " + string.Join(", ", needs.Select(n => n.Key.ToString("x8") + " x" + n.Value)) + " from the mag's storage");
            Melty.Pass("synthesis-started");
        }

        /// <summary>
        /// Finished pieces (C2S 130D kind 6, the window 82376000 then waits in state 7 for four things): S2C 1310 kind 0 the product (82386368, +0x7F8),
        /// 130E kind 11 the slot, how many of it the storage holds and the bag's room for it (823857B0, +0x81C), 131B kind 3 its name (82385880, +0x74C) and
        /// 131C its description (82366350, +0x86D), as the offline server sends them (823D08A0). Before its time it is not handed out.
        /// </summary>
        void SynthFinished(Session s)
        {
            var c = s.Character;
            int slot = synthSlots.TryGetValue(s, out int picked) ? picked : -1;
            var job = JobOf(c, slot);
            var recipe = job?.Recipe;
            if (job == null && synthBatch.TryGetValue(s, out var batch) && batch.Slot == slot && RecipeOf(storage.MagBoardsOf(c)[slot]) is Synthesis.Recipe now)
            {
                var o = OutputOf(now, 0);      // a make-at-once board: what the How many makes, for the bag / storage / discard choice
                s.Conn.Send(SynthItem.Build(s.Lid, s.Gid, 0, 0, ProductBlock(o.Product, batch.Count, 0, 0)));
                s.Conn.Send(TakeRoom(s, (ushort)slot, now, null, storage.MagItems(c)));
                var pc = new byte[BoardBytes]; W.U32Be(pc, 4, o.Product);
                s.Conn.Send(SynthSlot.Build(s.Lid, s.Gid, SynthNameKind, (ushort)Synthesis.TakeSuccess, 0, 0, 0, pc, 0, 0, 0, NameOf(o.Name)));
                var fd = BagFile.FullDetail(o.Product, o.Name);
                s.Conn.Send(SynthInfo.Build(s.Lid, s.Gid, R.Bytes(fd, 0, 48), R.Bytes(fd, 48, 24)));
                Log.Info(c.Name + " is making " + o.Name + " x" + batch.Count + " at once from slot " + slot + ": bag, storage or discard next");
                return;
            }
            if (job == null || recipe == null) { Log.Info(c.Name + " asked for the finished pieces of slot " + slot + ": nothing synthesizing there"); return; }
            if (job.MinutesLeft > 0) { Log.Info(c.Name + " asked for " + (job.Output?.Name ?? recipe.ProductName) + " in slot " + slot + ": " + job.MinutesLeft + " min to go"); return; }
            var block = ProductBlock(job.Product, job.Count, job.Element, job.ElementPercent);
            s.Conn.Send(SynthItem.Build(s.Lid, s.Gid, 0, 0, block));
            s.Conn.Send(TakeRoom(s, (ushort)slot, recipe, job, storage.MagItems(c)));      // how many more fit in storage and the bag: the take-out menu offers those
            var code = new byte[BoardBytes]; W.U32Be(code, 4, job.Product);      // +0x40 the code, in a bag entry's byte order like every 131B item
            string productName = job.Output?.Name ?? recipe.ProductName;
            s.Conn.Send(SynthSlot.Build(s.Lid, s.Gid, SynthNameKind, (ushort)Synthesis.TakeSuccess, 0, 0, 0, code, 0, 0, 0, NameOf(productName)));      // +0x32: 0 = went well (success sound)
            var full = BagFile.FullDetail(job.Product, productName, job.Element, job.ElementPercent);
            s.Conn.Send(SynthInfo.Build(s.Lid, s.Gid, R.Bytes(full, 0, 48), R.Bytes(full, 48, 24)));
            Log.Info(c.Name + " opened the finished pieces of slot " + slot + ": " + productName + (job.Element > 0 ? " (" + ElementName(job.Element) + " " + job.ElementPercent + "%)" : "") + " x" + job.Count);
        }

        /// <summary>
        /// What a synthesis took when it began (added 2026-12-26). MagBoardPaid says it since 0.6.439; one begun before that has none written: an imported board
        /// asked for the first of its materials only then (synthesis.json first_material_only_before), any other for what its recipe says.
        /// </summary>
        static Dictionary<uint, int> PaidFor(Character c, int slot, SynthJob job, Synthesis.Recipe recipe)
        {
            var paid = (slot < c.MagBoardPaid.Length ? c.MagBoardPaid[slot] ?? "" : "").Split(' ');
            if (paid.Length == 2 && paid[0] == job.Finish.Ticks.ToString())
                try { return paid[1].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(':')).ToDictionary(x => Convert.ToUInt32(x[0], 16), x => int.Parse(x[1])); }
                catch (Exception e) when (e is FormatException || e is IndexOutOfRangeException || e is ArgumentException || e is OverflowException) { Log.Warn(c.Name + "'s slot " + slot + ": what its synthesis took can't be read (" + c.MagBoardPaid[slot] + ")"); }
            if (!Synthesis.FirstMaterialOnlyBefore.Contains(recipe.Board)) return Needs(recipe, job.Count, job.Place);
            var (item, count, _) = ChoiceOf(recipe.Materials[0], job.Place);
            Log.Info(recipe.BoardName + " in slot " + slot + ": its board asked for less when it began, only that goes back");
            return new Dictionary<uint, int> { { item, count * job.Count } };
        }

        /// <summary>Cancel synthesis (C2S 130F kind 12, +0x32 the slot): the materials go back to the mag's storage and the slot is free; answered 130E kind 12 (823D04B0).</summary>
        void SynthCancel(Session s, byte[] p)
        {
            var c = s.Character;
            int slot = StoreItem.Count(p);
            if (slot == AnySlot && synthSlots.TryGetValue(s, out int picked)) slot = picked;
            var slots = storage.MagBoardsOf(c);      // before the job goes: reading them brings every slot's job back from MongoDB, and the materials could be had again and again (mended 2026-12-25)
            var job = JobOf(c, slot);
            var recipe = job?.Recipe;
            s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, (uint)Synthesis.CancelReplyKind, 0, 0));
            if (job == null || recipe == null) { Log.Info(c.Name + " cancelled synthesis in slot " + slot + ": nothing was synthesizing"); return; }
            var stored = storage.MagItems(c);
            foreach (var n in PaidFor(c, slot, job, recipe))
            {
                var name = Synthesis.Recipes.SelectMany(r => r.Materials).SelectMany(m => m.Choices.Select((x, i) => new { Item = x, Name = m.ChoiceNames[i] })).FirstOrDefault(x => x.Item == n.Key)?.Name ?? "";
                var onto = stored.FirstOrDefault(x => (uint)x.Code == n.Key && x.Count + n.Value <= BagFile.StackMax(n.Key));
                if (onto != null) onto.Count += n.Value; else stored.Add(new BagItem { Code = n.Key, Name = name, Type = (int)(n.Key >> 24), Count = n.Value });
            }
            c.MagBoardJobs[slot] = c.MagBoardPaid[slot] = null;
            storage.SaveMagItems(c, stored);
            storage.SaveMagBoards(c, slots);
            storage.Save(s.Account);
            Log.Info(c.Name + " cancelled synthesizing " + (job.Output?.Name ?? recipe.ProductName) + " x" + job.Count + " in slot " + slot + ": the materials went back to the mag's storage");
        }

        /// <summary>
        /// A batch made at once (C2S 130F kind 13 bag / 14 storage / 15 discard, +0x38 how many, with no Begin; window 82375B50 after 'How many do you want to
        /// synthesize?'), as the offline server does (823EAA10 / 823EA848 / 823E8B08): that many times each material off the mag's storage, one use of the
        /// slot's boards each, and the products into the bag or storage (or none for a discard). Added 2026-12-05: 'bulk craft and bulk stack the boards'.
        /// </summary>
        void MakeNow(Session s, byte[] p, int slot, byte[][] slots, bool discard, bool intoStorage)
        {
            var c = s.Character;
            var recipe = RecipeOf(slots[slot]);
            if (recipe == null) { Log.Info(c.Name + " asked to make from slot " + slot + ": no recipe for its board"); return; }
            int place = PlaceOf(s, slot, recipe);
            if (place < 0) place = 0;
            var output = OutputOf(recipe, place);
            var stored = storage.MagItems(c);
            int asked = (int)R.U32(p, 0x38);
            if (asked < 1 && synthBatch.TryGetValue(s, out var batch) && batch.Slot == slot) asked = batch.Count;      // the How many the game sent with kind 12
            synthBatch.Remove(s);
            int want = Math.Max(1, asked), can = Makeable(c, recipe, slot, stored, place);
            if (can < want)
            {
                Log.Info(c.Name + " asked to make " + output.Name + " x" + want + " from slot " + slot + ": can make " + can);
                return;
            }
            var needs = Needs(recipe, want, place);
            foreach (var n in needs)
            {
                int left = n.Value;
                foreach (var st in stored.Where(i => (uint)i.Code == n.Key).ToList())
                {
                    if (left <= 0) break;
                    int take = Math.Min(left, st.Count);
                    if (take >= st.Count) stored.Remove(st); else st.Count -= take;
                    left -= take;
                }
            }
            string where;
            var (element, percent) = RollElement(output);
            if (discard) where = "nowhere (discarded)";
            else if (intoStorage && stored.Count < Generated.MagActs.Capacity)
            {
                var onto = element == 0 ? stored.FirstOrDefault(x => (uint)x.Code == output.Product && x.Count + want <= BagFile.StackMax(output.Product)) : null;
                if (onto != null) onto.Count += want;
                else stored.Add(new BagItem { Code = output.Product, Name = output.Name, Type = (int)(output.Product >> 24), Count = want, Element = element, ElementPercent = percent });
                where = "the mag's storage";
            }
            else if (element > 0) { GiveMade(s, new SynthJob { Product = output.Product, Board = recipe.Board, Place = place, Count = want, Element = element, ElementPercent = percent }); where = "the bag"; }
            else { GiveItem(s, output.Product, output.Name, want); where = "the bag"; }
            storage.SaveMagItems(c, stored);
            string board = SpendBoardUses(c, slots, slot, recipe, want);
            storage.SaveMagBoards(c, slots);
            storage.Save(s.Account);
            Log.Info(c.Name + " made " + output.Name + " x" + want + " at once into " + where + " from " + recipe.BoardName + " (slot " + slot + "), using " +
                string.Join(", ", needs.Select(n => n.Key.ToString("x8") + " x" + n.Value)) + " from the mag's storage" + board);
            Melty.Pass("synthesized");
        }

        /// <summary>
        /// Take out the finished item (C2S 130F kind 13 into the bag, 14 into storage; +0x48 the product; 'Do you want to take out the finished item?'):
        /// once its time is up the slot's product goes in (the materials came off the mag's storage at Begin synthesis); the board counts the use and goes
        /// when its uses are spent. The beta rolls no failure, so it always makes it.
        /// </summary>
        void SynthMake(Session s, byte[] p, bool discard = false)
        {
            var c = s.Character;
            bool intoStorage = StoreItem.Kind(p) == Synthesis.MakeKinds.Last();
            var item = StoreItem.Item(p);
            uint product = (uint)(item[4] << 24 | item[5] << 16 | item[6] << 8 | item[7]);
            var slots = storage.MagBoardsOf(c);
            int slot = synthSlots.TryGetValue(s, out int picked) ? picked : -1;
            var job = JobOf(c, slot);
            if (job == null || job.Product != product)
            {
                slot = Enumerable.Range(0, c.MagBoardJobs.Length).Where(i => JobOf(c, i)?.Product == product && JobOf(c, i).MinutesLeft == 0).DefaultIfEmpty(slot).First();
                job = JobOf(c, slot);
            }
            if (job == null && synthSlots.TryGetValue(s, out int chosen) && chosen >= 0 && chosen < slots.Length && JobOf(c, chosen) == null && slots[chosen] != null)
            {
                MakeNow(s, p, chosen, slots, discard, intoStorage);      // the game's batch: 'How many do you want to synthesize?' then made at once
                return;
            }
            var recipe = job?.Recipe;
            if (discard && job != null && product == 0) product = job.Product;
            if (job == null || recipe == null || job.Product != product) { Log.Info(c.Name + " asked to take out " + product.ToString("x8") + ": nothing finished for it"); return; }
            if (job.MinutesLeft > 0) { Log.Info(c.Name + " asked to take out " + (job.Output?.Name ?? recipe.ProductName) + ": " + job.MinutesLeft + " min to go"); return; }
            var stored = storage.MagItems(c);
            string where;
            if (discard) where = "nowhere (discarded)";
            else if (intoStorage && stored.Count < Generated.MagActs.Capacity)
            {
                var onto = stored.FirstOrDefault(x => (uint)x.Code == job.Product && x.Count + job.Count <= BagFile.StackMax(job.Product));
                if (onto != null) onto.Count += job.Count;
                else stored.Add(new BagItem { Code = job.Product, Name = (job.Output?.Name ?? recipe.ProductName), Type = (int)(job.Product >> 24), Count = job.Count, Element = job.Element, ElementPercent = job.ElementPercent });
                storage.SaveMagItems(c, stored);
                where = "the mag's storage";
            }
            else if (job.Element > 0) { GiveMade(s, job); where = "the bag"; }
            else { GiveItem(s, job.Product, (job.Output?.Name ?? recipe.ProductName), job.Count); where = "the bag"; }
            c.MagBoardJobs[slot] = c.MagBoardPaid[slot] = null;
            string board = SpendBoardUses(c, slots, slot, recipe, job.Count);      // the game: 823E8360, the slot cleared when spent (823E7CE0)
            storage.SaveMagBoards(c, slots);
            storage.Save(s.Account);
            Log.Info(c.Name + " took out " + (job.Output?.Name ?? recipe.ProductName) + (job.Element > 0 ? " (" + ElementName(job.Element) + " " + job.ElementPercent + "%)" : "") + " x" + job.Count + " into " + where + " from slot " + slot + board);
            Melty.Pass("synthesized");
        }

        /// <summary>The room the game gets (1327): the owner, the mag's name, Meseta, form, level and stats.</summary>
        byte[] RoomBlock(Character c, bool own = true)
        {
            if (own) storage.MagStatusOf(c); else c = storage.MagView(c);      // a visitor only reads the owner's mag (added 2026-12-25)
            int form = Storage.MagNextForm(c);      // the form its stats give (mag_evolution.json): a mag on the wrong path before 0.6.226 is put right
            if (own && form != c.MagForm)
            {
                Log.Info(c.Name + "'s mag takes the form its stats give: " + c.MagForm + " -> " + form);
                c.MagForm = form;
                storage.SaveMagStatus(c);
            }
            if (own) storage.SyncMagCard(c);      // the mag's card in their partner cards folder, as its form says
            return RoomFile.Room(c.Name, c.MagName, own ? storage.MagMesetaOf(c) : 0, form, Storage.MagLevel(c), c.MagStats.ToArray(), BoardBox(c), GoodsBlock(c));      // the goods placed in it (added 2026-12-22)
        }

        /// <summary>
        /// Give item (C2S 130F kind 4, TMyRoomMenuGiveItem's Yes; added 2026-11-27: 'select an item from our inventory to then feed the mag ... Mag also has
        /// levels'): one of the bag item goes (off the server's bag and the game's, TakeOffBag) and adds the feed table's points to the mag's stats (100 = a stat
        /// level, the first four's levels make the mag's level, at most level_max); the game waits for S2C 1312 with the new stats before it plays the feeding.
        /// A feed that can't be done still gets 1312 with the stats unchanged, so the window never hangs.
        /// </summary>
        void MagFeed(Session s, uint id)
        {
            var c = s.Character;
            storage.MagStatusOf(c);
            var item = c.Items.FirstOrDefault(i => (uint)i.Id == id);
            int before = Storage.MagLevel(c);
            string why = item == null ? "it isn't in the server's bag" : item.Equipped != 0 ? "it is equipped" : BagFile.IsFixed(item) ? "it always stays with its owner" : before >= Generated.MagActs.LevelMax ? "the mag is at level " + before : null;
            var gains = new int[5];
            string feedName = "";
            int formBefore = c.MagForm;
            if (why == null)
            {
                gains = storage.MagFeedFor((uint)item.Code, out feedName);
                for (int i = 0; i < 5; i++) c.MagStats[i] = Math.Min(Generated.MagActs.StatMax, c.MagStats[i] + gains[i]);
                for (int guard = 0; guard < 8 && Storage.MagLevel(c) > Generated.MagActs.LevelMax; guard++)        // past the top: take the last level back off the stats that went over
                    for (int i = 3; i >= 0 && Storage.MagLevel(c) > Generated.MagActs.LevelMax; i--) if (gains[i] > 0 && c.MagStats[i] >= 100) c.MagStats[i] = c.MagStats[i] / 100 * 100 - 1;
                if (item.Count > 1) item.Count--; else c.Items.Remove(item);
                formBefore = c.MagForm;
                c.MagForm = Storage.MagNextForm(c);      // an evolution (sheets/mag_evolution.json), one step a feed
                storage.SaveMagStatus(c);
                storage.Save(s.Account);
                TakeOffBag(s, id, 1);
            }
            var stats = new byte[20];
            for (int i = 0; i < 5; i++)
            {
                W.U16(stats, i * 4, (ushort)c.MagStats[i]);
                W.U16(stats, i * 4 + 2, (ushort)gains[i]);
            }
            bool evolved = c.MagForm != formBefore;
            s.Conn.Send(MagFed.Build(s.Lid, s.Gid, (ushort)(evolved ? 1 : 0), (ushort)c.MagForm, stats));      // +0x30 1: the game shows the new form (82365BC8)
            if (why != null) { Log.Info(c.Name + " can't feed " + (item?.Name ?? "item " + id.ToString("X8")) + " to the mag: " + why); return; }
            int after = Storage.MagLevel(c);
            Log.Info(c.Name + " fed " + item.Name + " to the mag (" + feedName + ": +" + string.Join("/", gains) + "): stats " + string.Join("/", c.MagStats) + ", level " + before + (after != before ? " -> " + after : "")
                + (evolved ? "; it evolved: form " + formBefore + " -> " + c.MagForm : ""));
            Melty.Pass("mag-fed");
            if (evolved) { Melty.Pass("mag-evolved"); storage.SyncMagCard(c); SendCardsTo(s); }      // a partner form brings its card (and a form that isn't takes it away)
            if (s.MagInParty)       // its level shows in the party list; a form that isn't a partner's leaves the party
            {
                if (!Storage.MagFights(c)) { s.MagInParty = false; MagLeft(s); Log.Info(c.Name + "'s mag left the party: form " + c.MagForm + " isn't a fighting partner"); }      // MagLeft: off the others' games too (added 2026-12-22)
                Party.SendAll(Party.Of(s));
            }
        }

        /// <summary>
        /// Takes some of a bag item off the game's own bag: the shop's 'sold some' answer (010A kind 3, 8223A158) finds the player by gid, takes the count off
        /// that item (or the item when none are left) and redraws the bag. Its shop-window steps do nothing with no shop open (828F8760 0: 821D2D48, 821D1B80,
        /// 821D16E0), and online (82716BA0 = 1) it pays nothing. Counts above 255 go in more than one answer.
        /// </summary>
        public static void TakeOffBag(Session s, uint id, int count)
        {
            for (int left = count; left > 0; left -= byte.MaxValue)
                s.Conn.Send(ShopReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, ShopSellSome, 0, (byte)Math.Min(left, byte.MaxValue), 0, id, new byte[0]));
        }

        void GiveItem(Session s, uint code, string name, int count)
        {
            uint id = (uint)BagFile.NewId(s.Character);
            if (!BagFile.Add(s.Character, id, code, name, count, out var into))
            {
                Log.Info(s.Character.Name + "'s bag is full, no " + name);
                return;
            }
            s.Conn.Send(ItemPickReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, 0, ActToBag, PickOne, 0, BagFile.ItemBlock((uint)into.Id, code, count), BagFile.FullDetail(code, name)));
        }

        /// <summary>A casino prize into the bag, as a shop puts a bought item there (false: no room). Added 2026-12-23.</summary>
        public bool GivePrize(Session s, uint code, string name)
        {
            int before = s.Character.Items.Count;
            uint id = (uint)BagFile.NewId(s.Character);
            if (!AddAsShopDoes(s.Character, id, code, name, 1, out var into)) return false;
            if (s.Character.Items.Count > before) BagFile.KeepOffPalette(s.Character, into);
            s.Conn.Send(ItemPickReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, 0, ActToBag, PickOne, 0, BagFile.ItemBlock((uint)into.Id, code, 1), BagFile.FullDetail(code, name)));
            return true;
        }

        /// <summary>A synthesized weapon or line with its own element into the bag, one item each (they don't stack), as a picked-up item arrives (0106 0xB).</summary>
        void GiveMade(Session s, SynthJob job)
        {
            var c = s.Character;
            string name = job.Output?.Name ?? job.Recipe?.ProductName ?? "";
            for (int i = 0; i < job.Count; i++)
            {
                if (c.Items.Count >= BagFile.MaxItems) { Log.Info(c.Name + "'s bag is full, no " + name); return; }
                var item = new BagItem { Id = BagFile.NewId(c), Code = job.Product, Count = 1, Type = (int)(job.Product >> 24), Name = name, Element = job.Element, ElementPercent = job.ElementPercent };
                c.Items.Add(item);
                s.Conn.Send(ItemPickReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, 0, ActToBag, PickOne, 0, BagFile.HeldBlock(c, item), BagFile.FullDetail(job.Product, name, job.Element, job.ElementPercent)));
            }
        }

        /// <summary>The game's money and experience numbers, sent again after they change.</summary>
        void SendMoney(Session s, uint reason = NoId)
        {
            s.Conn.Send(PlayerMoney.Build(s.Lid, s.Gid, s.Gid, s.Lid, reason, R.Bytes(BagFile.CharBlock(s.Character), BagFile.ProgressAt, PlayerMoney.StatsSize)));
        }

        static bool HoldsTechnicWeapon(Session who) => who.Character.Items.Any(i => i.Equipped != 0 && i.Type == BagFile.WeaponType && BagFile.ShotKind((uint)i.Code) == MagTechKind);

        /// <summary>
        /// A computer partner takes another weapon out of their own bag: the game's partner brain picks a blade, a gun or a technic weapon (82315E98, 82315FF0, 82316520) and sends
        /// 0105 under the partner's id (+0x2C; 82246358), then waits for the same answer a player's gets. Unanswered until 2026-12-24 (it was looked up in the player's bag), so
        /// nobody ever changed weapons. False: the item is the player's own.
        /// </summary>
        bool PartnerItem(Session s, byte[] p)
        {
            uint who = R.U32(p, ActionWhoAt), id = ItemAction.ItemId(p);
            if (who == s.Gid) return false;
            byte action = ItemAction.Action(p);
            Session mate;
            BagItem item;
            int slot;
            List<Session> others = null;
            MagView view = null;
            lock (gate)
            {
                mate = storyMates.TryGetValue(s, out var mates) ? mates.FirstOrDefault(m => m.Gid == who) : null;
                if (mate == null && (!IsMagPartnerGid(who) || !magPartners.TryGetValue(s, out mate))) return false;
                item = mate.Character.Items.FirstOrDefault(i => (uint)i.Id == id);
                slot = item == null ? -1 : mate.Character.Items.IndexOf(item);
                if (item == null || item.Type != BagFile.WeaponType || action != ActEquip && action != ActUnequip) return true;
                if (action == ActEquip) foreach (var other in mate.Character.Items.Where(i => i.Type == BagFile.WeaponType)) other.Equipped = 0;
                item.Equipped = action == ActEquip ? 1 : 0;
                if (magViews.TryGetValue(s, out view) && view.View.Character == mate.Character) others = view.ShownTo.Where(o => players.Contains(o)).ToList();
            }
            var reply = ItemActionReply.Build(s.Lid, s.Gid, who, mate.Lid, (byte)slot, action, (byte)(item.Code >> 24), 0, (uint)item.Id, action == ActEquip ? BagFile.EquipData((uint)item.Code) : new byte[BagFile.EquipBytes]);
            s.Conn.Send(reply);      // the short form: the owner's game runs the partner itself (RemoteEquipReply's note; 2026-12-25)
            if (others != null && action == ActEquip) foreach (var o in others) SendEquipped(view.View, o);
            Log.Info(s.Character.Name + "'s partner " + mate.Character.Name + (action == ActEquip ? " takes " : " puts away ") + item.Name);
            Melty.Pass("partner-weapon");
            return true;
        }

        /// <summary>
        /// The game asks before it does anything with an item, and acts when it hears the same thing back (offline 823DAFD0).
        /// Equipping tells everyone here, so they see the weapon change too.
        /// </summary>
        const int LearnPlaces = 0x24;       // the art list's places (82237000: the answer's place at most 0x23)

        public void ItemUse(Session s, byte[] p)
        {
            if (PartnerItem(s, p)) return;      // a computer partner's own weapon (added 2026-12-24)
            if (LoanUse(s, p)) return;      // a lent tool (added 2026-12-25)
            byte learnKind = 0;
            byte slot = ItemAction.Slot(p), action = ItemAction.Action(p), arg = ItemAction.Arg(p);
            uint id = ItemAction.ItemId(p);
            var items = s.Character.Items;
            var item = Held(s, p);
            KnownArt learned = null;
            bool keptDisk = false, learnedHere = false;     // learnedHere: the game learns it itself from the answer (grind_rates learn_refresh_after 0)
            switch (action)
            {
                case ActEquip:
                    if (item == null) return;
                    if (HoldsNone(s, item, slot)) return;
                    WarnIfCopies(s, slot);
                    Wear(s.Character, item);
                    arg = (byte)(item.Code >> 24);
                    id = (uint)item.Id;
                    break;
                case ActUnequip:
                    if (item == null) return;
                    item.Equipped = 0;
                    id = (uint)item.Id;
                    // In a room or lobby this follows a palette change (the weapon left the palette) and the game puts nothing on in its place.
                    if (item.Type == BagFile.WeaponType && map.Kind != ZoneFiles.MissionKind && !items.Any(i => i.Equipped != 0 && i.Type == BagFile.WeaponType))
                        BagFile.HoldPaletteRow(s.Character);
                    break;
                case ActDrop:
                    DropFromBag(s, p, item);
                    return;
                case ActPaletteRows:
                    {
                        if (item == null) break;
                        string rows = BagFile.SetPaletteRows(s.Character, item, ItemAction.Arg2(p));
                        if (rows == null) break;
                        Log.Info(s.Character.Name + " moved " + item.Name + " on the palette: " + rows);
                        storage.Save(s.Account);
                        break;
                    }
                case ActSetTechnic:
                    {
                        var art = BagFile.SetTechnic(s.Character, item, ItemAction.Arg2(p), arg);
                        if (art != null && art.Technic) Log.Info(s.Character.Name + " set " + art.Name + " on " + item.Name + ", button " + (ItemAction.Arg2(p) + 1));
                        else if (art != null) Log.Info(s.Character.Name + " linked " + art.Name + " to " + item.Name);
                        else Log.Info(s.Character.Name + " set art " + arg + " (" + (BagFile.ArtAt(s.Character, arg)?.Name ?? "none") + ") on " + (item?.Name ?? "slot " + slot) + ", button " + (ItemAction.Arg2(p) + 1) + ": it doesn't fit, nothing linked");
                        storage.Save(s.Account);
                        break;
                    }
                case ActUse:
                case ActUseItem:
                    if (item == null) return;
                    if ((uint)item.Code >> ChargeShift == PhotonCharge) Recharge(s, ItemAction.Arg2(p));
                    bool disk = BagFile.IsDisk((uint)item.Code);
                    int knewBefore = disk ? BagFile.Known(s.Character).Count : 0;
                    if (disk) learned = BagFile.Learn(s.Character, (uint)item.Code);
                    if (learned != null && !Zones.LearnReloadAfter && action == ActUse && item.Count == 1)
                    {
                        var known = BagFile.Known(s.Character);
                        int place = known.FindIndex(k => k.Code == learned.Code);
                        if (known.Count == knewBefore + 1 && place >= 0 && place < LearnPlaces)        // a new art (not a raise): the game writes it at that place and counts it
                        {
                            arg = (byte)place;
                            id = (uint)item.Id;
                            learnedHere = true;
                            learnKind = (byte)((uint)item.Code >> 24);
                        }
                    }
                    if (disk && learned == null) { keptDisk = true; break; }      // teaches nothing (a technic, or known at that level): it stays, and the bag goes again
                    if (item.Type == BagFile.WeaponType || item.Type == BagFile.LineType || item.Type == BagFile.UnitType)
                    {
                        Log.Info(s.Character.Name + " tried to use " + item.Name + ", which isn't something used up; kept");
                        if (!SendBag(s)) Say(s, item.Name + " is still yours. " + ShowsAfterTrip);
                        return;
                    }
                    if ((uint)item.Code == UsedItems.ScapeDoll && UsedItems.On(combat)) { Log.Info(s.Character.Name + " tried to use a Scape Doll by hand; it works by itself, kept"); return; }      // 823D9FA8 answers nothing (added 2026-12-26)
                    if (BagFile.IsFixed(item)) break;      // putting the goggles on or off uses nothing up (added 2026-12-23)
                    if (--item.Count <= 0) items.Remove(item);
                    if ((uint)item.Code >> 24 == TrapItem) s.Laid[(uint)item.Id] = (uint)item.Code;      // it goes off later, when nothing of it may be left in the bag (added 2026-12-26)
                    s.Used = item;
                    s.UsedAt = DateTime.UtcNow;
                    break;
            }
            List<Session> all;
            lock (gate) all = players.ToList();
            var data = action == ActEquip ? BagFile.EquipData((uint)item.Code) : new byte[BagFile.EquipBytes];
            byte arg2 = learnedHere ? learnKind : ItemAction.Arg2(p);
            bool technicWeapon = (action == ActSetTechnic || action == ActEquip) && item != null && item.Type == BagFile.WeaponType && BagFile.ShotKind((uint)item.Code) == MagTechKind;      // added 2026-12-22
            if (technicWeapon && action == ActSetTechnic)
                foreach (var o in all) if (o != s) SendTechnics(s, o, item);      // before the echo: the others' games take the new link from it (822372B0; added 2026-12-22)
            foreach (var o in all)
            {
                var reply = ItemActionReply.Build(o.Lid, o.Gid, s.Gid, s.Lid, slot, action, arg, arg2, id, data);
                if (action == ActEquip && o != s) reply = RemoteEquipReply(reply, (uint)item.Code);
                o.Conn.Send(reply);
            }
            if (technicWeapon && (action == ActEquip || item.Equipped == 0))
                foreach (var o in all) if (o != s) SendTechnics(s, o);      // the rod or wand in hand is what they cast with (added 2026-12-22)
            if (learnedHere)
            {
                SendArts(s);        // every art's row and experience over the game's list, the new one included (0A0B)
                Log.Info(s.Character.Name + " learned " + learned.Name + " at level " + learned.Level + " (in place " + arg + ", no reload)");
                Melty.Pass("art-learned");
                Melty.Pass("art-learned-no-reload");
            }
            else if (learned != null)
            {
                if (!BagSoon(s) && !SendBag(s)) Say(s, learned.Name + " is learned. " + ShowsAfterTrip);     // a new art changes the bag's art count, which 0A0B leaves alone
                Log.Info(s.Character.Name + " learned " + learned.Name + " at level " + learned.Level);
                Melty.Pass("art-learned");
            }
            else if (keptDisk)
            {
                if (!BagSoon(s) && !SendBag(s)) Say(s, "The " + item.Name + " disk is still yours. " + ShowsAfterTrip);      // the game took the disk out when it heard back; this puts it back
                Log.Info(s.Character.Name + " used the " + item.Name + " disk, which teaches nothing yet (a bullet or technic, or an art known at that level), so it was kept");
                Say(s, "Nothing to learn from " + item.Name + " yet; the disk was kept.");
            }
            storage.Save(s.Account);
            Log.Info(s.Character.Name + " item action " + action + " on " + (item?.Name ?? "slot " + slot));
            if (action == ActEquip) Melty.Pass("item-equipped");
        }

        /// <summary>
        /// A disk in a city: its new bag (a reload of the same spot, SendBag) waits until the player moves 2.5 s after the last disk, so a row
        /// of disks reloads once (added 2026-11-13: six Fury disks at the GRM shop, six loading screens). False where the bag can't go now.
        /// </summary>
        bool BagSoon(Session s, double seconds = LearnSettleSeconds)
        {
            if (!s.BagHeld || map.Kind == ZoneFiles.MissionKind || Reload == null) return false;
            s.BagStale = true;
            s.BagDueAt = DateTime.UtcNow.AddSeconds(seconds);
            return true;
        }

        /// <summary>Set by the game server: the same spot again after some seconds, if the bag is still stale (GameProtocolServer.ReloadLater).</summary>
        public static Action<Session, double> ReloadLater;

        /// <summary>
        /// A grind answered (added 2026-11-15: 'save the changes then refresh it while its doing the animation'): the game takes the grinder and a broken
        /// weapon off its own bag by slot (82359978), so its slots drift from the server's; the same spot reloads during the result animation with the saved bag.
        /// </summary>
        void BagAfterGrind(Session s)
        {
            if (!s.BagHeld || map.Kind == ZoneFiles.MissionKind || ReloadLater == null) { if (!BagSoon(s)) SendBag(s); return; }
            s.BagStale = true;
            s.BagDueAt = null;
            ReloadLater(s, Zones.GrindBagRefreshSeconds);
        }

        const double LearnSettleSeconds = 2.5;

        /// <summary>A Photon Charge fills the weapon the player chose, or what's in their hands when they didn't choose one.</summary>
        void Recharge(Session s, byte slot)
        {
            var items = s.Character.Items;
            var weapons = slot < items.Count ? new List<BagItem> { items[slot] } : items.Where(i => i.Equipped != 0 && i.Type == BagFile.WeaponItem).ToList();
            foreach (var weapon in weapons)
            {
                weapon.PpUsed = 0;
                SendPp(s, weapon);
            }
        }

        /// <summary>The game tells the server each attack as it starts. An art or a shot takes PP from the weapon, and the game shows what the server says is left (8224C478).</summary>
        public void PlayerAction(Session s, byte[] p)
        {
            if (s.Gid != R.U32(p, ActionWhoAt) && IsStoryMate(s, R.U32(p, ActionWhoAt))) { MateSwing(s, p); return; }      // a story partner's swing costs the player no PP; it hurts since 2026-12-24
            if (IsMagPartnerGid(R.U32(p, ActionWhoAt)) && s.Gid != R.U32(p, ActionWhoAt)) { MagSwing(s, p); RelayMag(s, p); return; }      // the others see her attack as hers (added 2026-12-22)      // the mag partner's own attack, not the owner's
            var weapon = BagFile.PpSpender(s.Character, global::PsuServer.Generated.PlayerAction.Kind(p), (int)global::PsuServer.Generated.PlayerAction.Step(p), s.GunDrawn, out int cost);
            var cast = BagFile.Casting(s.Character, global::PsuServer.Generated.PlayerAction.Kind(p), s.GunDrawn);
            if (cast != null) { s.Cast = cast; s.CastAt = DateTime.UtcNow; }
            if (weapon != null && cost > 0)
            {
                weapon.PpUsed = Math.Min(BagFile.PpFull(weapon), weapon.PpUsed + cost);
                SendPp(s, weapon);
                storage.Save(s.Account);
                Log.Info(s.Character.Name + " spent " + cost + " PP from " + weapon.Name + ", " + BagFile.PpLeft(weapon) + " left");
            }
            Relay(s, p);
        }

        public void PlayerStance(Session s, byte[] p)
        {
            if (RelayMag(s, p)) return;      // the mag's stance is hers, not her owner's gun (added 2026-12-22)
            s.GunDrawn = (global::PsuServer.Generated.PlayerStance.Flags(p) & GunDrawnBit) != 0;
            Relay(s, p);
        }

        /// <summary>Weapons in hand recover by themselves, the way 823DA4F0 does it. A downed player's don't.</summary>
        public void RecoverPp(Session s, int tickSeconds)
        {
            var me = FighterFor(s.Lid);
            if (me != null && me.Hp <= 0) return;
            bool changed = false;
            foreach (var weapon in s.Character.Items.Where(i => i.Equipped != 0 && i.Type == BagFile.WeaponItem && i.PpUsed > 0).ToList())
            {
                int amount = BagFile.PpRecovered((uint)weapon.Code, tickSeconds);
                if (amount <= 0) continue;
                weapon.PpUsed = Math.Max(0, weapon.PpUsed - amount);
                SendPp(s, weapon);
                changed = true;
            }
            if (changed) storage.Save(s.Account);
        }

        void SendPp(Session s, BagItem weapon)
        {
            var data = new byte[BagFile.EquipBytes];
            W.U32(data, 0, (uint)BagFile.PpLeft(weapon));
            List<Session> all;
            lock (gate) all = players.ToList();
            foreach (var o in all) o.Conn.Send(ItemActionReply.Build(o.Lid, o.Gid, s.Gid, s.Lid, 0, ActPp, 0, PpIsTotal, (uint)weapon.Id, data));
        }

        /// <summary>
        /// The item an action names: by its id. Only an action without one (an id of 0 or -1) falls back to the bag slot, and never one that
        /// uses something up or drops it: after a disk the game sometimes sends a second use with no id (0.6.49 took Akari's Twin Brand that way).
        /// </summary>
        static BagItem Held(Session s, byte[] p)
        {
            var items = s.Character.Items;
            byte slot = ItemAction.Slot(p), action = ItemAction.Action(p);
            uint id = ItemAction.ItemId(p);
            var named = items.FirstOrDefault(i => (uint)i.Id == id);
            if (named != null || action == ActUse || action == ActUseItem || action == ActDrop) return named;
            return id == 0 || id == uint.MaxValue ? (slot < items.Count ? items[slot] : null) : null;
        }

        static void SendRemoteBag(Session owner, Session receiver)
        {
            var data = BagFile.Data(owner.Character);
            receiver.Conn.Send(RemoteBag.Build(receiver.Lid, owner.Gid, receiver.Gid,
                (byte)owner.Character.Items.Count, R.Bytes(data, 0x144, 60 * 0x24)));
        }

        // The remote handler copies the item code at +0x3C and reads visuals at +0x40.
        // Only for a character another machine runs. The game tells the two forms apart by size (82218568: up to 0x4C bytes the equip data is at +0x3C, longer
        // ones carry the code there and the data at +0x40), but 82236888 picks the reader by who runs the character (82233488), not by size: its own player and its
        // computer partners go to 8223D3B0, which reads the data at +0x3C. A partner sent this long form got the code as data: the model number read 0x22, no such
        // model, and 821C8518 falls back to the plain sword, saber or handgun while the moves follow the real weapon (seen in the running game, 2026-12-25).
        static byte[] RemoteEquipReply(byte[] reply, uint code)
        {
            Array.Resize(ref reply, 0x50);
            Buffer.BlockCopy(reply, 0x3C, reply, 0x40, BagFile.EquipBytes);
            W.U32(reply, 0, (uint)reply.Length);
            W.U32Be(reply, 0x3C, code);
            // Remote 82236F30 copies this byte to item +0x17 (weapon hand).
            reply[0x34] = (byte)BagFile.Hand(code);
            // 82236FBC copies shot kind to item +0x16, adjacent to hand.
            reply[0x37] = BagFile.ShotKind(code);
            W.U32Be(reply, 0x24, code);
            return reply;
        }

        static void SendEquipped(Session owner, Session receiver)
        {
            if (owner.Loan?.InHand == true) { SendLent(owner, receiver, ActEquip, owner.Loan, SlotOf(owner)); return; }      // added 2026-12-25
            for (int slot = 0; slot < owner.Character.Items.Count && slot < 60; slot++)
            {
                var item = owner.Character.Items[slot];
                if (item.Type != BagFile.WeaponType || item.Equipped == 0) continue;
                var reply = ItemActionReply.Build(receiver.Lid, receiver.Gid, owner.Gid, owner.Lid,
                    (byte)slot, ActEquip, (byte)(item.Code >> 24), 0, (uint)item.Id,
                    BagFile.EquipData((uint)item.Code));
                reply = RemoteEquipReply(reply, (uint)item.Code);
                receiver.Conn.Send(reply);
            }
        }

        /// <summary>
        /// A player's rod or wand technics for another player's game (added 2026-12-22): S2C 0A01, as the mag's go (MagTechnics), under the player's gid
        /// (the +0x338 the other game knows them by). Online a game finds what another character's technic button casts only in that table (821E4410 ->
        /// 821D9338), and takes a link they make from it when their 0105 action 3 echo comes (82235F98 -> 822372B0 -> 821D9368); without it the others'
        /// games had nothing for a player's technics. weapon null: the technic weapon in their hands. Nothing goes when it has no technic set.
        /// </summary>
        static void SendTechnics(Session owner, Session receiver, BagItem weapon = null)
        {
            var c = owner.Character;
            if (c == null || receiver?.Conn == null) return;
            weapon = weapon ?? c.Items.FirstOrDefault(i => i.Equipped != 0 && i.Type == BagFile.WeaponType && BagFile.ShotKind((uint)i.Code) == MagTechKind);
            if (weapon == null || weapon.Type != BagFile.WeaponType || BagFile.ShotKind((uint)weapon.Code) != MagTechKind) return;
            var links = BagFile.TechnicLinks(c, weapon);
            var buttons = new byte[MagTechButtons];
            var data = new byte[MagTechButtons * MagTechData];
            int count = 0;
            for (int b = 0; b < MagTechButtons; b++)
            {
                var technic = MagTechnicNumbered(links[b * 2]);
                if (technic == null) continue;
                buttons[count] = (byte)b;
                Buffer.BlockCopy(BagFile.ArtRow(technic, links[b * 2 + 1] + 1), MagRowDataAt, data, count * MagTechData, MagTechData);      // the tier's head and pairs at its level
                count++;
            }
            if (count == 0) return;
            if (!TechnicRoom(receiver, owner.Gid, TechnicOwner.Player))      // the game's table of other characters' technics is full (added 2026-12-22)
            {
                Log.Info(c.Name + "'s technics not sent to " + (receiver.Character?.Name ?? receiver.Conn.Name) + ": their game's table of other characters' technics holds " + TechnicRows + " already");
                return;
            }
            receiver.Conn.Send(RemoteTechnics.Build(receiver.Lid, owner.Gid, receiver.Gid, links, (uint)weapon.Id, (byte)count, buttons, data));
            Log.Info(c.Name + "'s technics on " + weapon.Name + " sent to " + (receiver.Character?.Name ?? receiver.Conn.Name) + ": " + string.Join(", ", Enumerable.Range(0, MagTechButtons).Select(b => MagTechnicNumbered(links[b * 2])).Where(t => t != null).Select(t => t.Name)));
            Melty.Pass("player-technics");
        }

        /// <summary>
        /// A technic went up a level (added 2026-12-22): the others here get the player's rod or wand technics again (0A01). Their games cast and show another
        /// character's technic from its row in their table (821E4410 -> 821D9338) at the level it was sent with, and nothing else tells them of a level up;
        /// 0A01 under an id the table holds rewrites that id's row (821D8148). Only when the technic is on a button of the rod or wand in hand; art null:
        /// any level that waited for a bag (TellLevels), when the one in hand has technics.
        /// </summary>
        void TechnicsLeveled(Session s, Zones.PhotonArt art)
        {
            var c = s.Character;
            if (c == null || art != null && !art.Technic) return;
            var weapon = c.Items.FirstOrDefault(i => i.Equipped != 0 && i.Type == BagFile.WeaponType && BagFile.ShotKind((uint)i.Code) == MagTechKind);
            if (weapon == null) return;
            var links = BagFile.TechnicLinks(c, weapon);
            bool linked = false;
            for (int b = 0; b < MagTechButtons; b++)
            {
                var technic = MagTechnicNumbered(links[b * 2]);
                if (technic != null && (art == null || technic == art)) linked = true;
            }
            if (!linked) return;
            List<Session> others;
            lock (gate)
            {
                if (!players.Contains(s)) return;
                others = players.Where(o => o != s).ToList();
            }
            foreach (var o in others) SendTechnics(s, o, weapon);
            if (others.Count > 0) Melty.Pass("player-technics-leveled");
        }

        /// <summary>
        /// The game's table of other characters' technics holds 5 (added 2026-12-22; *(828F878C)+0x714, 5 rows of an id and 4 buttons). 821D8148 puts a
        /// 0A01's entries in the row of that id, else in a free row, and drops them when all 5 rows hold other ids: no error, the technics just don't show
        /// or cast. Rows are freed only when the game clears the whole table as a place starts (821D7F88 -> 821D9018 -> 821D80E8), so a game holds what it
        /// was sent since its last load (AreaNb). A party of 6 fills it with the other 5 alone; their mags, or a city full of Forces, would push some out.
        /// So the server keeps the order: a player's own mag partner always has a row (her owner's game casts for her: 821E4410 reads her row there), then
        /// the players here (party first, Enter), then the others' mags only while a row stays for each player here whose technics aren't held yet. An id
        /// the game already holds always goes, as its own row takes it again (a level up).
        /// </summary>
        const int TechnicRows = 5;
        sealed class TechnicRowsHeld { public uint Area; public readonly HashSet<uint> Ids = new HashSet<uint>(); }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Session, TechnicRowsHeld> technicRows = new System.Runtime.CompilerServices.ConditionalWeakTable<Session, TechnicRowsHeld>();
        enum TechnicOwner { Player, OwnMag, OtherMag }

        /// <summary>Whether a 0A01 under this id can go to this game now and find a row (added 2026-12-22): true takes the row. See TechnicRows.</summary>
        static bool TechnicRoom(Session receiver, uint id, TechnicOwner who)
        {
            var held = technicRows.GetOrCreateValue(receiver);
            var lobby = receiver.Lobby;
            var c = receiver.Character;
            bool ownMagComes = who != TechnicOwner.OwnMag && lobby != null && c != null && lobby.map.Kind == ZoneFiles.MissionKind && receiver.MagInParty && Storage.MagFights(c);
            uint seat = ownMagComes ? MagNpcOf(receiver) + 1u : 0;
            List<uint> waiting = new List<uint>();
            if (who == TechnicOwner.OtherMag && lobby != null)
            {
                List<Session> here;
                lock (lobby.gate) here = lobby.players.Where(o => o != receiver).ToList();
                foreach (var o in here)
                {
                    var w = o.Character?.Items.FirstOrDefault(i => i.Equipped != 0 && i.Type == BagFile.WeaponType && BagFile.ShotKind((uint)i.Code) == MagTechKind);
                    if (w == null) continue;
                    var links = BagFile.TechnicLinks(o.Character, w);
                    if (Enumerable.Range(0, MagTechButtons).Any(b => MagTechnicNumbered(links[b * 2]) != null)) waiting.Add(o.Gid);
                }
            }
            lock (held)
            {
                if (held.Area != receiver.AreaNb) { held.Area = receiver.AreaNb; held.Ids.Clear(); }      // a new place: the game cleared its table
                if (held.Ids.Contains(id)) return true;
                int keep = (ownMagComes && !held.Ids.Contains(seat) ? 1 : 0) + waiting.Count(g => !held.Ids.Contains(g));
                if (held.Ids.Count + keep >= TechnicRows) return false;
                held.Ids.Add(id);
                return true;
            }
        }

        /// <summary>
        /// A weapon for a type that holds none (Braver, sheets/new_class.json; added 2026-12-26): it stays in the bag and the player's game is told it is
        /// off. The game refuses it by itself (Cannot equip: Type), so only one that doesn't play by the rules asks.
        /// </summary>
        static bool HoldsNone(Session s, BagItem item, byte slot)
        {
            if (item.Type != BagFile.WeaponType || !NewClass.NoWeapons(BagFile.JobOf(s.Character))) return false;
            Log.Info(s.Character.Name + " can't hold " + item.Name + " as a " + BagFile.JobNames[BagFile.JobOf(s.Character)] + ": it stays in the bag");
            item.Equipped = 0;
            s.Conn.Send(ItemActionReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, slot, ActUnequip, 0, 0, (uint)item.Id, new byte[BagFile.EquipBytes]));
            return true;
        }

        static void Wear(Character c, BagItem item)
        {
            if (BagFile.IsFixed(item)) return;      // the goggles take nothing out of the player's hands (added 2026-12-23)
            foreach (var other in c.Items.Where(i => i.Equipped != 0 && BagFile.Replaces(item, i))) other.Equipped = 0;
            item.Equipped = 1;
        }

        /// <summary>At a counter there's no Lobby, but a load there still re-equips what's worn, and the game waits to hear it back.</summary>
        public static void EquipAway(Session s, byte[] p)
        {
            byte action = ItemAction.Action(p);
            var item = Held(s, p);
            if (item == null || action != ActEquip && action != ActUnequip) return;
            if (action == ActEquip && HoldsNone(s, item, ItemAction.Slot(p))) return;
            if (action == ActEquip) WarnIfCopies(s, ItemAction.Slot(p));
            if (action == ActEquip) Wear(s.Character, item); else item.Equipped = 0;
            byte arg = action == ActEquip ? (byte)(item.Code >> 24) : ItemAction.Arg(p);
            var data = action == ActEquip ? BagFile.EquipData((uint)item.Code) : new byte[BagFile.EquipBytes];
            s.Conn.Send(ItemActionReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, ItemAction.Slot(p), action, arg, ItemAction.Arg2(p), (uint)item.Id, data));
        }

        /// <summary>The bag and then its ids: the game blanks the ids it gets in the bag and takes the items as empty until the ids follow.</summary>
        /// <summary>
        /// The bag and its ids, but only to a player whose game holds none yet: a second 0A0A+0A06 on the same player adds every item again
        /// (2026-11-10: Shira-Yukki's game held 7 copies after Unsafe Passage, one per block and per art level-up). Otherwise the change waits
        /// for the next new player (a lobby trip or a counter) and this returns false.
        /// </summary>
        public static bool SendBag(Session s)
        {
            if (s.BagHeld)
            {
                s.BagStale = true;
                if (s.Lobby == null || s.Lobby.Map.Kind == ZoneFiles.MissionKind || Reload == null) return false;
                Reload(s);              // in the city: the same spot again, a new player, and the bag goes once it has loaded
                return true;
            }
            OwnInHand(s.Character, s.Loan);      // a lent tool isn't in a fresh bag (LoanCheck, added 2026-12-25)
            s.Loan = null;
            s.Conn.Send(Bag.Build(BagLid, s.Gid, BagFile.Data(s.Character)));
            s.Conn.Send(BagIds.Build(s.Lid, s.Gid, s.Gid, BagFile.Ids(s.Character)));
            s.BagHeld = true;
            s.BagStale = false;
            TellLevels(s);
            return true;
        }

        /// <summary>Takes a player in a city back into the same place where they stand (GameProtocolServer.Travel), for a new player that can take the bag.</summary>
        public static Action<Session> Reload;

        const string ShowsAfterTrip = "Your bag shows it once you are back in the city.";

        /// <summary>The game's item slot in an equip (+0x34) counts its whole container: past the bag's end means it holds copies.</summary>
        static void WarnIfCopies(Session s, byte slot)
        {
            if (slot >= s.Character.Items.Count) Log.Warn(s.Character.Name + "'s game holds copies of the bag: equip slot " + slot + " of " + s.Character.Items.Count + " items");
        }

        /// <summary>
        /// A player puts something on the floor: +0x3C how many, +0x40 where, +0x37 0x12 for meseta. The game waits for the answer the offline
        /// server gives (823D8F80 -> 823D9B80): action 0x10 with the item as it lies, which takes it off their bag and puts it on their floor
        /// (82237598). Everyone else here gets it as a floor item. A drop that can't be done sends the bag again, so the game shows what's really there.
        /// </summary>
        void DropFromBag(Session s, byte[] p, BagItem item)
        {
            const int CountAt = 0x3C, WhereAt = 0x40;
            int count = (int)R.U32(p, CountAt);
            float x = R.F32(p, WhereAt), y = R.F32(p, WhereAt + 4), z = R.F32(p, WhereAt + 8);
            bool meseta = ItemAction.Arg2(p) == MesetaCategory;
            Ground g;
            if (count < 1 || (meseta ? count > s.Character.Meseta : item == null || item.Equipped != 0 || count > item.Count || BagFile.IsFixed(item)))
            {
                Log.Info(s.Character.Name + " can't drop " + (meseta ? "Meseta" : item?.Name ?? "slot " + ItemAction.Slot(p)) + " x" + count);
                if (!SendBag(s)) Say(s, "Nothing was dropped. " + ShowsAfterTrip);
                SendMoney(s);
                return;
            }
            if (meseta)
            {
                s.Character.Meseta -= count;
                g = DropItem((uint)MesetaCategory << 24, "Meseta", count, x, y, z, s);
            }
            else
            {
                item.Count -= count;
                if (item.Count == 0) s.Character.Items.Remove(item);
                g = DropItem((uint)item.Code, item.Name, count, x, y, z, s);
            }
            s.Conn.Send(ItemDropReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, ItemAction.Slot(p), ActDropped, ItemAction.Arg(p), ItemAction.Arg2(p), ItemAction.ItemId(p),
                (ushort)Map.MapId, g.Name, BagFile.DetailData(g.Code), g.Item, g.X, g.Y, g.Z));
            if (meseta) SendMoney(s);
            storage.Save(s.Account);
            Log.Info(s.Character.Name + " dropped " + g.Name + " x" + count);
            Melty.Pass("item-dropped");
        }

        /// <summary>Doors, switches and map events: the game waits to hear each change back before it moves anything.</summary>
        public void SwitchA(byte[] p)
        {
            List<Session> all;
            lock (gate) all = players.ToList();
            foreach (var o in all) o.Conn.Send(ObjectStateAReply.Build(o.Lid, o.Gid, ObjectStateA.Slot(p), ObjectStateA.Value(p)));
        }

        public void SwitchB(Session s, byte[] p)
        {
            List<Session> all;
            lock (gate) all = players.ToList();
            foreach (var o in all) o.Conn.Send(ObjectStateBReply.Build(o.Lid, o.Gid, ObjectStateB.Slot(p), ObjectStateB.Value(p)));
            RememberFlag((int)ObjectStateB.Slot(p), ObjectStateB.Value(p));
            foreach (var k in Zones.Keys.Where(x => x.Place == map.Id && x.PieceFlag == (ObjectStateB.Slot(p) & 0xFF))) TakeKey(s, k);
        }

        /// <summary>The map has loaded: the whole table of object states, without which no spawn in it starts.</summary>
        public void SendState(Session s)
        {
            List<Ground> lying;
            lock (gate)
            {
                s.Conn.Send(WorldState.Build(s.Lid, s.Gid, 0, StateBytes, state));
                s.Conn.Send(ObjectMarks.Build(s.Lid, s.Gid, marks));       // boxes broken before this player came show as gone
                lying = ground.Values.ToList();
            }
            foreach (var g in lying) SendGround(s, g);
            List<int> set;
            lock (gate) set = flags.ToList();
            foreach (int flag in set) s.Conn.Send(ObjectStateBReply.Build(s.Lid, s.Gid, (uint)flag, FlagOn));
        }

        /// <summary>
        /// After a hit: each box it broke is marked broken in the object marks under its own word, the u16 at +8 of its identity (obj +0x18C):
        /// the game counts the block's spawns, then its boxes in zone file order (0.6.119 run, peek: block 1's two spawns, then boxes at words 2-7,
        /// while 1213s to words 0x14-0x19 landed in the table and moved nothing), for everyone here, so the game plays its break and takes it away
        /// (state 1 -> 2 -> 3). The game would send this itself if it ran the box's hits (823ADF08 -> 823D3190 builds 1213); online the server does
        /// (added 2026-11-12: the box broke and dropped loot but stayed there).
        /// </summary>
        public void ShowBrokenBoxes()
        {
            var news = new List<int>();
            List<Session> all;
            lock (gate)
            {
                foreach (var f in boxFighters.Where(f => f.Hp == 0 && !marked.Contains(f)))
                {
                    marked.Add(f);
                    uint number;
                    if (boxesBySlot || !boxNumbers.TryGetValue(f, out number)) continue;
                    int word = (int)number;
                    if (word < 0 || word >= ZoneFiles.Marks) continue;
                    marks[word * 4] |= 1;
                    news.Add(word);
                    Log.Info("boxes: " + f.Box.Id + " broken, mark " + word.ToString("X"));
                }
                all = players.ToList();
            }
            foreach (int word in news)
                foreach (var o in all) o.Conn.Send(ObjectMark.Build(o.Lid, o.Gid, (ushort)word, BitConverter.ToUInt32(marks, word * 4)));
        }

        // ---------------- party teleporter (TObjBossTransporter, added 2026-12-12; ~/psu-work/scratch_bwarp/spec.md) ----------------
        const uint Activated = 0x40000000, OnMask = 0x3FFFFFFF;
        readonly HashSet<int> transporterWords = new HashSet<int>();      // the mark words of the teleporters in use here

        /// <summary>
        /// C2S 0F0A from a party teleporter (type 0x30; the offline server 823C7AA0): +0x34 its mark word, +0x44 the sender's lid, +0x6A the action: 4 stepped on
        /// (its bit set), 5 stepped off or answered No (cleared), 6 activate (Yes, or every member on it: only with someone on it), 7 the countdown is over (go
        /// once activated), 8 cancel. It also goes when the whole party is in this block, all on it and activated. Every change goes to everyone here as 1213
        /// (the game's list marks and 'Transport device activated'); going, the word empties and each player who was on it gets 1215 with the warp number of
        /// the block door the teleporter replaces, and walks into the next block as through that door.
        /// </summary>
        public void Transporter(Session s, byte[] p)
        {
            var t = Zones.Transporters.FirstOrDefault(x => x.Place == map.Id);
            int word = R.U16(p, 0x34), action = R.U8(p, 0x6A);
            uint id = R.U32(p, 0x44);
            if (id >= 30) id = s.Lid;
            if (t == null || word >= ZoneFiles.Marks || id >= 30) return;
            uint moved = 0;
            List<Session> all;
            bool go = false, changed = false;
            lock (gate)
            {
                transporterWords.Add(word);
                uint value = BitConverter.ToUInt32(marks, word * 4), was = value;
                if (action == 4) value |= 1u << (int)id;
                else if (action == 5) value &= ~(1u << (int)id);
                else if (action == 6) { if ((value & OnMask) != 0) value |= Activated; }
                else if (action == 7) go = (value & Activated) != 0;
                else if (action == 8) { bool on = (value & (1u << (int)id)) != 0; value &= ~(1u << (int)id); if (on) value &= ~Activated; }
                var party = Party.Of(s);
                uint mask = 0;
                foreach (var m in party) if (players.Contains(m) && m.Lid < 30) mask |= 1u << m.Lid;
                if (party.All(m => players.Contains(m)) && mask != 0 && (value & mask) == mask && (value & Activated) != 0) go = true;
                if (go) { moved = value & OnMask; value = 0; }
                changed = go || value != was;
                if (changed) BitConverter.GetBytes(value).CopyTo(marks, word * 4);
                all = players.ToList();
            }
            Log.Info(s.Character?.Name + " at teleporter " + t.Id + ": action " + action + " (lid " + id + "), word " + BitConverter.ToUInt32(marks, word * 4).ToString("X8") + (go ? ", go" : ""));
            if (changed) foreach (var o in all) o.Conn.Send(ObjectMark.Build(o.Lid, o.Gid, (ushort)word, BitConverter.ToUInt32(marks, word * 4)));
            if (!go) return;
            var door = Zones.BlockDoors.FirstOrDefault(d => d.Id == t.Door);
            if (door == null || door.Number >= 0x80) { Log.Warn("teleporter " + t.Id + ": its door " + t.Door + " has no warp number"); return; }
            foreach (var o in all.Where(o => o.Lid < 30 && (moved & (1u << o.Lid)) != 0))
            {
                Log.Info(o.Character?.Name + " goes through teleporter " + t.Id + " (warp " + door.Number + " to " + door.To + ")");
                o.Conn.Send(TransporterGo.Build(o.Lid, o.Gid, (byte)door.Number));
            }
        }

        /// <summary>A player leaving the block comes off every teleporter here (and it stops being activated if they were on it), as the offline server's action 8. Under gate.</summary>
        void OffTransporter(int word, int lid)
        {
            if (lid >= 30) return;
            uint value = BitConverter.ToUInt32(marks, word * 4);
            if ((value & (1u << lid)) == 0) return;
            value &= ~(1u << lid);
            value &= ~Activated;
            BitConverter.GetBytes(value).CopyTo(marks, word * 4);
            foreach (var o in players) o.Conn.Send(ObjectMark.Build(o.Lid, o.Gid, (ushort)word, value));
        }

        // ---------------- seats (TObjColliChair, added 2026-12-24: 'I tried to sit ... and im hanging') ----------------
        public const int SeatObject = 56;
        const int SeatSit = 25, SeatStand = 26, SeatHandleAt = 0x38, SeatWhoAt = 0x44;
        const uint SeatCode = 8, SeatGiven = 0, SeatTaken = 1, SeatLeft = 2;      // 1211 +0x34 and +0x38
        const int PoseAt = 0x34; const byte PoseSit = 0x15;      // 0107 +0x34: the player's new state, 'on a chair' (82245588 -> 82246C78; 0xD, taken here at first, is 'on a vehicle': corrected 2026-12-24)
        sealed class Seat { public Session Who; public int Word; public byte[] Pose; }
        readonly Dictionary<uint, Seat> seats = new Dictionary<uint, Seat>();      // who sits where, by the seat's handle

        /// <summary>
        /// C2S 0F0A from a seat (type 0x38): 25 sit, 26 stand up. The player's game stops in its state 0xC (82246E70, 82246F20) until 1211 comes, addressed to the
        /// seat's handle (+0x2C) with code 8: its handler 8211DF80 seats the player it names (+0x30) on 0, lets them walk on on 1 (taken) and stands them up on 2. The offline
        /// server (823C7F80) keeps the sitter's lid + 1 in the seat's mark word, answers only the one who asked and sends no 1213; the others see it by the
        /// player's own 0107 and 0102 (Relay). It also has 3, 'you don't sit here': the game does nothing on that and stays in 0xC for ever, so standing up is always granted here.
        /// A packet with a value at +0x6C wants no answer.
        /// </summary>
        public void SeatSays(Session s, byte[] p)
        {
            int action = ObjectEvent.Action(p);
            if (p.Length < ObjectEvent.Size || action != SeatSit && action != SeatStand) return;
            uint handle = R.U32(p, SeatHandleAt), who = R.U32(p, SeatWhoAt), result = SeatLeft;
            int word = (int)R.U32(p, IdMarkAt);
            lock (gate)
            {
                if (!players.Contains(s)) return;
                if (action == SeatSit && seats.TryGetValue(handle, out var seat) && seat.Who != s) result = SeatTaken;
                else
                {
                    OffSeats(s);      // one seat a player
                    if (action == SeatSit) { result = SeatGiven; seats[handle] = new Seat { Who = s, Word = word }; MarkSeat(word, s.Lid + 1u); }
                }
            }
            Log.Info(s.Character?.Name + (result == SeatGiven ? " sits down on seat " : result == SeatTaken ? " finds someone on seat " : " stands up from seat ") + handle.ToString("X"));
            if (R.U32(p, EventValueAt) == 0) s.Conn.Send(ObjectDone.Build(s.Gid, handle, who == uint.MaxValue ? s.Lid : who, SeatCode, result));
        }

        /// <summary>The seat a player had is free again. Under gate.</summary>
        void OffSeats(Session s)
        {
            foreach (var seat in seats.Where(x => x.Value.Who == s).ToList()) { seats.Remove(seat.Key); MarkSeat(seat.Value.Word, 0); }
        }

        void MarkSeat(int word, uint value) { if (word >= 0 && word < ZoneFiles.Marks) BitConverter.GetBytes(value).CopyTo(marks, word * 4); }

        /// <summary>
        /// Who comes in later gets the 0107 each sitter's game sent as they sat down (82246C78; 82236B20 puts their figure on the seat it names), once their load is done, as
        /// the mags' (ShowMagsTo): the lobbies send no 1212, and the game shows nothing from a seat's mark anyway.
        /// </summary>
        void ShowSeatsTo(Session s)
        {
            List<Seat> taken;
            lock (gate) taken = seats.Values.Where(x => x.Pose != null).ToList();
            if (taken.Count == 0) return;
            uint area = s.AreaNb;
            System.Threading.Tasks.Task.Delay(ZoneStart.BlockHoldMs + 1000).ContinueWith(_ =>
            {
                if (s.AreaNb != area) return;
                lock (gate) taken = taken.Where(x => seats.ContainsValue(x)).ToList();
                foreach (var x in taken) SendAs(x.Who, s, x.Pose);
            });
        }

        /// <summary>One slot changed: kept for whoever joins, and sent to everyone here, the sender too, since it waits to hear it back.</summary>
        public void SetState(byte[] p)
        {
            uint slot = WorldStateSet.Slot(p);
            if (slot >= StateBytes / StateRow) return;
            var row = WorldStateSet.State(p);
            List<Session> all;
            lock (gate)
            {
                Buffer.BlockCopy(row, 0, state, (int)slot * StateRow, StateRow);
                all = players.ToList();
            }
            foreach (var o in all) o.Conn.Send(WorldStateOne.Build(o.Lid, o.Gid, slot, row, WorldStateSet.Tail(p)));
        }

        /// <summary>Passes a packet on to everyone else, stamped with the sender and each receiver as the original servers did.</summary>
        public void Relay(Session from, byte[] p)
        {
            if (RelayMag(from, p)) return;      // the owner's game reporting their mag partner: hers (added 2026-12-22)
            List<Session> others;
            lock (gate)
            {
                others = players.Where(x => x != from).ToList();
                if (p[4] == 1 && p[5] == 7 && p.Length > PoseAt && p[PoseAt] == PoseSit)      // sat down: kept for whoever comes in later (added 2026-12-24)
                    foreach (var seat in seats.Values.Where(x => x.Who == from)) seat.Pose = p;
            }
            foreach (var o in others) SendAs(from, o, p);
        }

        /// <summary>A packet of one player's game, to another's as theirs.</summary>
        static void SendAs(Session from, Session o, byte[] p)
        {
            var c = (byte[])p.Clone();
            W.U16(c, 8, from.Lid);
            W.U32Be(c, 0x0C, 0x00011300);
            W.U32(c, 0x10, from.Gid);
            W.U32Be(c, 0x1C, 0x00011300);
            W.U32(c, 0x20, o.Gid);
            W.U32(c, 0x2C, from.Gid);       // the handlers find the character by these two
            W.U32(c, 0x30, from.Lid);
            o.Conn.Send(c);
        }

        /// <summary>A line of debug_overlay text in one player's chat box. The game shows it under their own name, as chat needs a character to come from.</summary>
        public static void Say(Session s, string text)
        {
            const int ChatType = 0x2C, ChatGid = 0x30, ChatLength = 0x3F, ChatText = 0x44, MaxChars = 80;
            if (text.Length > MaxChars) text = text.Substring(0, MaxChars);
            var p = W.New((ChatText + (text.Length + 1) * 2 + 3) & ~3, 3, 4, 3);
            W.U16(p, 8, s.Lid);
            W.U32Be(p, 0x0C, 0x00011300);
            W.U32(p, 0x10, s.Gid);
            W.U32Be(p, 0x1C, 0x00011300);
            W.U32(p, 0x20, s.Gid);
            W.U32Be(p, ChatType, 0x00001200);
            W.U32(p, ChatGid, s.Gid);
            p[ChatLength] = (byte)(text.Length + 1);
            W.Utf16(p, ChatText, text, (text.Length + 1) * 2);
            s.Conn.Send(p);
        }

        const int SpokenBy = 0x41; const byte ByPartner = 2;      // 0304 +0x41: 2 = a computer partner's or a script's line (822A13A0), never something typed

        /// <summary>
        /// A partner's line (added 2026-12-24: 'it's supposed have it's own text box instead of our player saying it'). The player's game sends what its computer
        /// partners say (their own calls in a fight, a story script's lines) as 0304 with the speaker's identity at +0x2C, kind 0x1E and their npc + 1, and puts the
        /// text box over whoever the answer names (822A14C8 -> 822A0FF8 -> 8222EB68). Stamped with the player's identity, as everything was until now, the player said it.
        /// The player hears it back as it came; anyone else here hears the mag under the id they know it by, and sees no story partner. Some scripts name nobody (a seat
        /// number where the call wants a body's): that is the block's partner. False when nobody here can have said it.
        /// </summary>
        bool PartnerSays(Session from, byte[] p, string text)
        {
            const int ChatType = 0x2C, ChatGid = 0x30;
            const uint PartnerKind = 0x00001E00, PlayerKind = 0x00001200;
            uint who = R.U32(p, ChatGid);
            if (who == 0)
            {
                int npc = StoryTeam(from).FirstOrDefault();
                lock (gate) if (npc == 0 && sceneCast.TryGetValue(from, out var cast) && cast.Count > 0) npc = cast[0].Npc;
                if (npc == 0) return false;
                who = (uint)npc + 1;
            }
            bool mag = IsMagPartnerGid(who);
            if (!mag && !IsStoryMate(from, who) && !IsSceneCast(from, who) && !StoryTeam(from).Contains((int)who - 1)) return false;
            List<Session> all;
            lock (gate) all = players.ToList();
            foreach (var o in all)
            {
                if (o != from && !mag) continue;
                var c = (byte[])p.Clone();
                c[6] = 3;
                W.U16(c, 8, o.Lid);
                W.U32Be(c, 0x0C, 0x00011300);
                W.U32(c, 0x10, from.Gid);
                W.U32Be(c, 0x1C, 0x00011300);
                W.U32(c, 0x20, o.Gid);
                W.U32Be(c, ChatType, o == from ? PartnerKind : PlayerKind);
                W.U32(c, ChatGid, o == from ? who : MagCardGid(from));
                o.Conn.Send(c);
            }
            Log.Info("chat from " + from.Character.Name + "'s partner " + (mag ? MagNameOf(from) : StoryScripts.Who((int)who - 1)?.Name ?? "npc " + (who - 1)) + ": " + text.Replace("\n", " "));
            Melty.Pass("partner-says");
            return true;
        }

        /// <summary>Chat goes to everyone in the zone including the sender, with the sender's real ID and name.</summary>
        public void Chat(Session from, byte[] p)
        {
            const int ChatType = 0x2C, ChatGid = 0x30, ChatLength = 0x3F, ChatText = 0x44;
            string text = R.Utf16(p, ChatText, p[ChatLength] * 2);
            if (p.Length > SpokenBy && p[SpokenBy] == ByPartner && R.U32(p, ChatGid) != from.Gid && PartnerSays(from, p, text)) return;      // not the player's words (added 2026-12-24)
            if (Command != null && Command(from, text.Trim())) return;
            List<Session> all;
            lock (gate) all = players.ToList();
            W.U32Be(p, ChatType, 0x00001200);
            W.U32(p, ChatGid, from.Gid);
            p[6] = 3;
            foreach (var o in all)
            {
                var c = (byte[])p.Clone();
                W.U16(c, 8, o.Lid);
                W.U32Be(c, 0x0C, 0x00011300);
                W.U32(c, 0x10, from.Gid);
                W.U32Be(c, 0x1C, 0x00011300);
                W.U32(c, 0x20, o.Gid);
                o.Conn.Send(c);
            }
            Log.Info("chat from " + from.Character.Name + ": " + text);
        }

        /// <summary>Remembers where a player stands: the character's map and spot, saved to the database every so often and at logout.</summary>
        public void Moved(Session s, byte[] p, int posAt)
        {
            var c = s.Character;
            c.X = R.F32(p, posAt);
            c.Y = R.F32(p, posAt + 4);
            c.Z = R.F32(p, posAt + 8);
            c.Dir = R.U16(p, 0x36) / 182.0416f;
            if ((DateTime.UtcNow - s.LastSaved).TotalSeconds < SaveEverySeconds) return;
            s.LastSaved = DateTime.UtcNow;
            storage.Save(s.Account);
        }

        byte[] PlayerBlock(Session s) { return Block(s, map.Quest, map.Zone, map.MapId, s.Entry); }

        const ushort BagLid = 0xFFFF;
        const int PartySlot = 0xC0, PartySlots = 6, PartyStateAt = 0x4A8, SeasonAt = 0x508 - PartyInfo.Size, NoCounter = -1, NoQuest = -1;

        /// <summary>
        /// A mag's party slot as the game's own computer partner (82209E00: +0 0x1E, +4 npc id + 1, name, level, kind, online, slot, npc id). The game swaps
        /// the slot's u16/u32 fields on arrival (8220F820: +2, +4, +0x50, +0x52, +0x58, +0x9C..+0xB0, +0xB8, +0xBC), so they go little-endian.
        /// register 1 puts it in the mission partner table (82319718); objectId (+0xAC) = its character, for kind 2 (82209758).
        /// </summary>
        static void MagSlot(byte[] t, int at, Session owner, int slot, byte kind, byte register, uint objectId, uint quest = 0xFFFFFFFF) =>
            PartnerSlot(t, at, MagNpcOf(owner), MagNameOf(owner), MagCharacterLevel(owner), slot, kind, register, objectId, quest);

        // Any computer partner's (added 2026-12-23). quest: the mission they stand in with the player. The party's health bars read a member's own character only when
        // the seat's quest is the one being played (822080B8 compares slot +0x9C); without it Laia's bar showed 0 of 9999.
        static void PartnerSlot(byte[] t, int at, int npc, string name, int level, int slot, byte kind, byte register, uint objectId, uint quest = 0xFFFFFFFF)
        {
            uint head = Generated.MagActs.PartySlotHead;
            t[at] = (byte)(head >> 24);
            t[at + 1] = (byte)(head >> 16);
            W.U16(t, at + 2, (ushort)head);
            W.U32(t, at + 4, (uint)npc + 1);      // the form's own partner machine (added 2026-12-22)
            W.Utf16(t, at + 0x10, name, 0x40);
            W.U16(t, at + 0x50, (ushort)level);
            t[at + 0x52] = 0;
            t[at + 0x53] = 1;
            t[at + 0x54] = kind;
            t[at + 0x55] = Generated.MagActs.PartyOnline;
            t[at + 0x56] = (byte)slot;
            t[at + 0x57] = register;
            W.U16(t, at + 0x58, (ushort)npc);
            W.U32(t, at + 0x9C, quest);
            W.U32(t, at + 0xAC, objectId);
        }

        // Story partners (added 2026-12-23, sheets/story_partners.json): the game's own computer partners beside a player who plays a mission of category story
        // alone, as the original zone scripts call them. No damage is made for them; enemies' hits on them find nothing by that id.
        readonly Dictionary<Session, List<Session>> storyMates = new Dictionary<Session, List<Session>>();

        /// <summary>The people this block's story puts beside the player; none outside story missions or with other players in the party.</summary>
        int[] StoryTeam(Session s)
        {
            if (!Generated.StoryPartners.On || map.Kind != ZoneFiles.MissionKind || s.Character == null || Party.Of(s).Count > 1) return new int[0];
            string mission = Generated.Counters.Missions.FirstOrDefault(m => m.Quest / 10 == map.Quest / 10)?.Group;
            if (mission == null || ImportedMissions.CategoryOf(mission) != "story") return s.Partners.Take(Generated.StoryPartners.Seats.Length).ToArray();      // the ones invited by their cards (added 2026-12-24)
            return Generated.StoryPartners.Teams.FirstOrDefault(t => t.Mission == mission && t.Block == map.Zone + 1)?.Npcs ?? new int[0];
        }

        ZoneFiles.PartnerCall StoryCalls(Session s)
        {
            var team = StoryTeam(s);
            ZoneFiles.PartnerCall first = null;
            for (int i = team.Length - 1; i >= 0; i--) first = StoryCall(s, team[i], i, first);
            if (first != null) Log.Info(s.Character.Name + "'s story partners are called into " + map.Name + ": " + string.Join(", ", team));
            return first;
        }

        /// <summary>Each stands a little to one side of the player, the first on the right, the second on the left.</summary>
        static ZoneFiles.PartnerCall StoryCall(Session s, int npc, int place, ZoneFiles.PartnerCall next)
        {
            var c = s.Character;
            double turn = c.Dir * Math.PI / 180.0, side = Generated.StoryPartners.Beside * (place % 2 == 0 ? 1 : -1);
            return new ZoneFiles.PartnerCall { Npc = npc, Slot = Generated.StoryPartners.Seats[place], Dir = c.Dir, Y = c.Y, X = c.X + (float)(Math.Cos(turn) * side), Z = c.Z - (float)(Math.Sin(turn) * side), Next = next };
        }

        /// <summary>The id a story character's partner card carries (added 2026-12-24): clear of the mag's (0x7E......) and of players'.</summary>
        public static uint StoryCardGid(int npc) => 0x7D000000u | (uint)npc;
        public static int? StoryCardNpc(uint gid) => gid >> 24 == 0x7D ? (int?)(gid & 0xFFFFFF) : null;

        /// <summary>A story partner as an attacker (added 2026-12-24): their own look's race, sex and class at the player's level, their own weapon. Not among the fighters, so nothing hurts them.</summary>
        Fighter MateFighter(Session owner, uint objectId)
        {
            Session mate;
            lock (gate) mate = storyMates.TryGetValue(owner, out var mates) ? mates.FirstOrDefault(m => m.Lid == objectId) : null;
            if (mate == null) return null;
            int hp = BagFile.NumbersOf(mate.Character).Hp;
            return new Fighter { Hp = hp, MaxHp = hp, Player = mate };
        }

        readonly Dictionary<Session, DateTime> lastMateSwing = new Dictionary<Session, DateTime>();

        /// <summary>
        /// A story partner's attack (0102, sent by the player's game) lands as the mag's does (MagSwing): the game never reports a computer partner's hits online, so the
        /// server makes one on the live enemy nearest where they attacked, and Attack counts it with their own numbers. A technic that heals or helps makes none (added 2026-12-24).
        /// </summary>
        void MateSwing(Session owner, byte[] p)
        {
            byte kind = global::PsuServer.Generated.PlayerAction.Kind(p);
            if (kind != SwingKind && kind != ArtKind || p.Length < ActionAtZ + 4) return;
            uint who = R.U32(p, ActionWhoAt), target = 0;
            float x = R.F32(p, ActionAtX), y = R.F32(p, ActionAtY), z = R.F32(p, ActionAtZ);
            Session mate;
            Zones.PhotonArt heal = null;
            int healLevel = 0;
            lock (gate)
            {
                mate = storyMates.TryGetValue(owner, out var mates) ? mates.FirstOrDefault(m => m.Gid == who) : null;
                if (mate == null) return;
                var now = DateTime.UtcNow;
                var links = Generated.StoryPartners.People.FirstOrDefault(w => w.Npc == (int)who - 1)?.Links;
                var technic = links == null || links.Length < 2 * MagTechButtons || !HoldsTechnicWeapon(mate) ? null : MagTechnicNumbered(links[(kind - SwingKind) * 2]);
                if (technic != null && !MagTechnicHurts(technic)) { heal = technic; healLevel = links[(kind - SwingKind) * 2 + 1] + 1; }      // added 2026-12-24
                else
                {
                    if (technic != null) { mate.Cast = technic; mate.CastAt = now; }
                    if (lastMateSwing.TryGetValue(mate, out var last) && (now - last).TotalMilliseconds < Generated.MagActs.PartySwingMinMs) return;
                    target = EnemyNear(x, z, MagReach(mate), now);
                    if (target == 0) return;
                    lastMateSwing[mate] = now;
                }
            }
            if (heal != null) { MateHeal(owner, mate, heal, healLevel, x, y, z); return; }
            var weapon = mate.Character.Items.FirstOrDefault(i => i.Equipped != 0 && i.Type == BagFile.WeaponType);
            Attack(owner, PartnerHit(mate.Lid, target, (uint)(weapon?.Id ?? 0), x, y, z));
        }

        /// <summary>
        /// A story partner's Resta or Giresta (user 2026-12-24: 'Yes, let them heal'): the game reports no hit of a computer partner's online, so the server lands it on the player they
        /// fight beside, if near enough (story_partners.json heal_reach), up and hurt. As much as a player's own cast at the technic's level on their weapon. Others heal nobody here.
        /// </summary>
        void MateHeal(Session owner, Session mate, Zones.PhotonArt technic, int level, float x, float y, float z)
        {
            var now = DateTime.UtcNow;
            uint weapon;
            lock (gate)
            {
                var c = owner.Character;
                var me = FighterFor(owner.Lid);
                if (c == null || me == null || me.Hp <= 0 || me.Hp >= me.MaxHp || BagFile.TechnicHeal(mate.Character, technic, level) <= 0) return;
                if (Math.Sqrt((c.X - x) * (c.X - x) + (c.Z - z) * (c.Z - z)) > Generated.StoryPartners.HealReach) return;
                if (lastMateSwing.TryGetValue(mate, out var last) && (now - last).TotalMilliseconds < Generated.MagActs.PartySwingMinMs) return;
                lastMateSwing[mate] = now;
                mate.Cast = technic; mate.CastAt = now; mate.CastLevel = level;
                weapon = (uint)(mate.Character.Items.FirstOrDefault(i => i.Equipped != 0 && i.Type == BagFile.WeaponType)?.Id ?? 0);
            }
            Attack(owner, PartnerHit(mate.Lid, owner.Lid, weapon, x, y, z), mate);
            Log.Info(mate.Character.Name + " heals " + owner.Character.Name + " (" + technic.Name + " level " + level + ")");
            Melty.Pass("partner-heal");
        }

        bool IsStoryMate(Session owner, uint gid)
        {
            lock (gate) return storyMates.TryGetValue(owner, out var mates) && mates.Any(m => m.Gid == gid);
        }

        /// <summary>The game asks for one of them (C2S 080C): the same answer as the mag's, with the beta's own look and weapon for that person. False when it isn't one.</summary>
        bool StoryAsked(Session s, int npc)
        {
            int place = Array.IndexOf(StoryTeam(s), npc);
            var who = place < 0 ? null : Generated.StoryPartners.People.FirstOrDefault(x => x.Npc == npc);
            if (who == null) return false;
            var at = StoryCall(s, npc, place, null);
            var look = StoryLook(who.Name, who.Body, who.Parts, who.Face);
            var mc = new Character { Name = who.Name, Level = Math.Min(s.Character.Level, BagFile.LevelLimitNow), Block = Convert.ToBase64String(look), Dir = at.Dir, X = at.X, Y = at.Y, Z = at.Z };
            var links = who.Links.Length == 0 ? null : who.Links;
            var taken = IdsHeldBesides(null);
            Session mate;
            lock (gate)
            {
                if (!players.Contains(s)) return true;
                if (!storyMates.TryGetValue(s, out var mates)) storyMates[s] = mates = new List<Session>();
                mates.RemoveAll(m => m.Gid == (uint)npc + 1);
                ushort obj = Generated.MagActs.PartyObjectIds.FirstOrDefault(id => id != Generated.MagActs.PartyObjectIds[0] && !players.Any(p => p.Lid == id) && !magObjects.ContainsValue(id) && !storyMates.Values.Any(l => l.Any(m => m.Lid == id)) && !(sceneCast.TryGetValue(s, out var there) && there.Any(m => m.Object == id)));      // nor one a scene's person has (added 2026-12-24)
                if (obj == 0) { Log.Info(who.Name + ": no free partner id in " + map.Name); return true; }
                long id_ = BagFile.LastItemId;
                foreach (var k in who.Kit)      // their own weapons (AOTI's Item_aNN, story_partners.json kit; added 2026-12-24), the first in hand
                {
                    while (id_ > BagFile.FirstItemId && (taken.Contains(id_) || mc.Items.Any(i => i.Id == id_) || magPartners.Values.Concat(storyMates.Values.SelectMany(l => l)).Any(m => m.Character.Items.Any(i => i.Id == id_)))) id_--;
                    mc.Items.Add(new BagItem { Id = id_--, Code = k.Code, Count = 1, Type = BagFile.WeaponType, Equipped = k.Worn ? 1 : 0, Name = k.Name });
                }
                mate = new Session { Character = mc, Gid = (uint)npc + 1, Lid = obj, HasPosition = true };
                mates.Add(mate);
            }
            int seat = Generated.StoryPartners.Seats[place];
            var block = Block(mate, map.Quest, map.Zone, map.MapId, s.Entry);
            block[Generated.MagActs.PartyApcFlagAt] = 1;
            W.U16(block, Generated.MagActs.PartyApcNpcAt, (ushort)npc);
            s.Conn.Send(PlayerDetails.Build(s.Lid, mate.Gid, s.Gid, block));
            s.Conn.Send(PartnerMade.Build(s.Gid, (ushort)npc, (byte)seat, mate.Lid));
            lock (s.NpcSeats) s.NpcSeats[(byte)seat] = npc;
            var t = new byte[0x138 - PartyMember.Size];
            PartnerSlot(t, 0, npc, who.Name, mc.Level, seat, 2, 1, mate.Lid, (uint)map.Quest);
            s.Conn.Send(PartyMember.Build(s.Gid, t));
            s.Conn.Send(RemoteBag.Build(s.Lid, mate.Gid, s.Gid, (byte)mc.Items.Count, MagRows(mc, links)));
            var weapon = mc.Items[0];
            s.Conn.Send(ItemActionReply.Build(s.Lid, s.Gid, mate.Gid, mate.Lid, 0, ActEquip, (byte)(weapon.Code >> 24), 0, (uint)weapon.Id, BagFile.EquipData((uint)weapon.Code)));      // the short form (2026-12-25)
            var technics = MagTechnics(s, mate.Gid, mc, links);
            if (technics != null && TechnicRoom(s, mate.Gid, TechnicOwner.OwnMag)) s.Conn.Send(technics);
            Log.Info(who.Name + " came into " + map.Name + " beside " + s.Character.Name + " (partner " + npc + ", object " + mate.Lid + ", seat " + seat + ", " + string.Join(", ", mc.Items.Select(i => i.Name)) + ")");
            Melty.Pass("story-partner");
            return true;
        }

        /// <summary>The mag's level as its party slot and character show it: its own (the four stats), within the character tables.</summary>
        public static int MagCharacterLevel(Session owner) => Math.Max(1, Math.Min(200, Storage.MagLevel(owner.Character)));

        /// <summary>
        /// The mag's call in a mission block's script (mag_evolution.json party mission_about; added 2026-11-28: 'not beside me'): apc.create with the
        /// game's own partner 42 beside where the owner arrives, then apc.team_into its seat. Null outside missions, or with no mag in the party.
        /// </summary>
        ZoneFiles.PartnerCall MagCall(Session s) => WithScenes(s, PartnerCalls(s));      // a story block's staged scenes play first (LobbyScenes.cs, added 2026-12-23)

        ZoneFiles.PartnerCall PartnerCalls(Session s)
        {
            var story = StoryCalls(s);      // a story mission's own partners, after the mag (added 2026-12-23)
            var mag = MagOnlyCall(s);
            if (mag == null) return story;
            mag.Next = story;
            return mag;
        }

        ZoneFiles.PartnerCall MagOnlyCall(Session s)
        {
            var c = s.Character;
            if (map.Kind != ZoneFiles.MissionKind || !s.MagInParty || c == null || !Storage.MagFights(c)) return null;
            double turn = c.Dir * Math.PI / 180.0;
            Log.Info(c.Name + "'s mag " + MagNameOf(s) + " is called into " + map.Name + " beside them (apc.create " + MagNpcOf(s) + ", form " + c.MagForm + ")");
            Melty.Pass("mag-called");
            return new ZoneFiles.PartnerCall { Npc = MagNpcOf(s), Slot = Generated.MagActs.PartyTeamSlot, Dir = c.Dir, Y = c.Y,
                X = c.X + (float)(Math.Cos(turn) * Generated.MagActs.PartyBeside), Z = c.Z - (float)(Math.Sin(turn) * Generated.MagActs.PartyBeside) };
        }

        readonly Dictionary<Session, ushort> magObjects = new Dictionary<Session, ushort>();      // the object id each owner's partner has here (never a player's lid)

        /// <summary>
        /// Each owner's mag partner here, as a fighter (0.6.246; seen on 0.6.245: 'make her do damage and take damage'): hits the owner's game reports on or from
        /// her object id count with her own numbers, as a player's do (FighterFor, StatsOf): her race, sex and type from partner 42's own character block, her level
        /// (MagCharacterLevel), her kit's Hanzo. She has no connection: Attack only sends to players.
        /// </summary>
        readonly Dictionary<Session, Session> magPartners = new Dictionary<Session, Session>();

        const int ActionWhoAt = 0x2C, ActionAtX = 0x3C, ActionAtY = 0x40, ActionAtZ = 0x44;
        const byte SwingKind = 2, ArtKind = 3;
        /// <summary>Where each enemy was last seen in a hit (0E00 +0x30), and when: the mag's swings land on the nearest.</summary>
        readonly Dictionary<uint, (float X, float Y, float Z, DateTime At)> enemiesSeen = new Dictionary<uint, (float, float, float, DateTime)>();
        readonly Dictionary<Session, DateTime> lastMagSwing = new Dictionary<Session, DateTime>();      // each owner's mag swings on its own clock (added 2026-12-22: two mags in a block)

        /// <summary>
        /// The mag as everyone else in the block sees her (added 2026-12-22): her owner's game runs her as its computer partner, the others' games
        /// as a remote character under her card id (MagCardGid) and her object id, built from the same character and kit. shownTo: who has her.
        /// </summary>
        sealed class MagView { public Session View; public readonly HashSet<Session> ShownTo = new HashSet<Session>(); public readonly object Sync = new object(); }      // Sync: her show and hide go out one at a time, in order (added 2026-12-22); taken before gate, never inside it
        readonly Dictionary<Session, MagView> magViews = new Dictionary<Session, MagView>();
        readonly Dictionary<Session, byte[]> magLinks = new Dictionary<Session, byte[]>();      // each owner's mag's weapon technics as her kit gave them (party links; added 2026-12-22)

        /// <summary>The mag's form row (mag_evolution.json party forms; added 2026-12-22): the beta's own partner machine for that combat form, or null.</summary>
        public static Generated.MagActs.PartyForm MagFormOf(Session owner) =>
            owner?.Character == null ? null : Generated.MagActs.PartyForms.FirstOrDefault(f => f.Form == owner.Character.MagForm);

        /// <summary>The game's partner npc the mag comes as: its form's (42-71), else partner 42 (a card held at a form with no partner machine).</summary>
        public static ushort MagNpcOf(Session owner) => MagFormOf(owner)?.Npc ?? Generated.MagActs.PartyNpcId;

        /// <summary>A partner machine's seat id (npc + 1, 0x2B-0x48): what its owner's game puts at +0x2C of the 0503/0102/0110 it sends for her.</summary>
        public static bool IsMagPartnerGid(uint gid) => gid >= Generated.MagActs.PartyNpcId + 1u && gid <= Generated.MagActs.PartyNpcId + 30u;

        /// <summary>The mag's look: partner 42's live block with her form's body part (the six part words +0x48..+0x5C) and build byte (+0x43) from Chara_pNN.</summary>
        static byte[] MagLook(Session owner)
        {
            var look = Convert.FromBase64String(Generated.MagActs.PartyLook);
            var form = MagFormOf(owner);
            if (form == null) return look;
            look[0x43] = form.Build;
            for (int i = 0; i < 6; i++) W.U32(look, 0x48 + i * 4, (uint)(i << 24 | form.Part << 8));
            return look;
        }

        /// <summary>Every enemy in a hit the game reports, as attacker or target, is noted where the hit was (before Attack counts it).</summary>
        public void NoteHits(byte[] p)
        {
            int count = Math.Min((int)AttackHit.Count(p), MaxHits);
            lock (gate)
                for (int i = 0; i < count && HitsAt + i * HitSize + HitPlaceAt + 12 <= p.Length; i++)
                {
                    int at = HitsAt + i * HitSize;
                    var place = (R.F32(p, at + HitPlaceAt), R.F32(p, at + HitPlaceAt + 4), R.F32(p, at + HitPlaceAt + 8), DateTime.UtcNow);
                    foreach (uint id in new[] { R.U32(p, at + 0xC), R.U32(p, at + 0x10) })
                        if (id >= FirstEnemyId && fighters.TryGetValue(id, out var f) && f.Enemy.Length > 0) enemiesSeen[id] = place;
                }
        }

        /// <summary>
        /// The mag partner's attack (0102 kind 2, or 3 for an art, gid 0x2B, sent by her owner's game) lands here, as the game's own offline server would have
        /// counted the hit (mag_evolution.json party swing_about): the game never reports her hits, so the server makes one, on the live enemy nearest where she
        /// attacked among those seen lately within reach, and Attack counts it as any hit (her numbers and her Hanzo; everyone here hears the result).
        /// </summary>
        public void MagSwing(Session owner, byte[] p)
        {
            byte kind = global::PsuServer.Generated.PlayerAction.Kind(p);
            if (kind != SwingKind && kind != ArtKind || p.Length < ActionAtZ + 4) return;
            Session mag;
            uint target = 0;
            float x = R.F32(p, ActionAtX), y = R.F32(p, ActionAtY), z = R.F32(p, ActionAtZ);
            lock (gate)
            {
                if (!magPartners.TryGetValue(owner, out mag)) return;
                if (fighters.TryGetValue(mag.Lid, out var me) && me.Hp <= 0) return;      // down
                var now = DateTime.UtcNow;
                var technic = HoldsTechnicWeapon(mag) ? MagTechnic(owner, kind) : null;      // a rod's or wand's cast: noted as a player's (PlayerAction), so a heal she lands on a player goes the heal path (added 2026-12-22)
                if (technic != null) { mag.Cast = technic; mag.CastAt = now; if (!MagTechnicHurts(technic)) return; }      // Resta, Giresta and the like make no enemy hit
                if (lastMagSwing.TryGetValue(owner, out var last) && (now - last).TotalMilliseconds < Generated.MagActs.PartySwingMinMs) return;
                target = EnemyNear(x, z, MagReach(mag), now);      // a shooting or technic mag reaches further (party shot_reach; added 2026-12-22)
                if (target == 0) return;
                lastMagSwing[owner] = now;
            }
            var weapon = mag.Character.Items.FirstOrDefault(i => i.Equipped != 0 && i.Type == BagFile.WeaponType);
            Attack(owner, PartnerHit(mag.Lid, target, (uint)(weapon?.Id ?? 0), x, y, z));
        }

        /// <summary>The live enemy a computer partner's attack at x, z lands on, 0 when none is in reach; called with gate held (the mag's, and the story partners' since 2026-12-24).</summary>
        uint EnemyNear(float x, float z, float reach, DateTime now)
        {
                uint target = 0;
                double best = reach * reach;
                foreach (var kv in enemiesSeen)
                {
                    if ((now - kv.Value.At).TotalSeconds > Generated.MagActs.PartySwingSeenSeconds) continue;
                    if (!fighters.TryGetValue(kv.Key, out var f) || f.Hp <= 0 || f.Box != null) continue;
                    double dx = kv.Value.X - x, dz = kv.Value.Z - z, d2 = dx * dx + dz * dz;
                    if (d2 <= best) { best = d2; target = kv.Key; }
                }
                if (target == 0 && Generated.MagActs.PartySwingSpawnArea)      // none seen near her yet: the spawn group whose area she is in (its lowest live enemy, the wave that is out)
                {
                    double nearest = double.MaxValue;
                    foreach (var sp in Zones.Spawns.Where(g => g.Place == map.Id && spawnGroups.ContainsKey(g.Id)))
                    {
                        double dx = sp.X - x, dz = sp.Z - z, d = Math.Sqrt(dx * dx + dz * dz);
                        if (d > sp.Roam + reach || d >= nearest) continue;
                        uint live = spawnGroups[sp.Id].FirstOrDefault(id => fighters.TryGetValue(id, out var f) && f.Hp > 0 && f.Box == null);
                        if (live != 0) { nearest = d; target = live; }
                    }
                }
                return target;
        }

        /// <summary>One hit as the game reports a player's (0E00): attacker and target by object id, the weapon, where.</summary>
        static byte[] PartnerHit(uint from, uint target, uint weapon, float x, float y, float z)
        {
            var hit = new byte[HitsAt + HitSize];
            W.U32(hit, 0, (uint)hit.Length);
            hit[4] = AttackHit.Category; hit[5] = AttackHit.Sub; hit[6] = AttackHit.Channel;
            W.U32(hit, 0x2C, 1);
            W.U32(hit, HitsAt + 0xC, from);
            W.U32(hit, HitsAt + 0x10, target);
            W.U32(hit, HitsAt + HitWeaponAt, weapon);
            Buffer.BlockCopy(BitConverter.GetBytes(x), 0, hit, HitsAt + HitPlaceAt, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(y), 0, hit, HitsAt + HitPlaceAt + 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(z), 0, hit, HitsAt + HitPlaceAt + 8, 4);
            return hit;
        }

        const int MagFarWeaponType = 0x0C;      // whips, slicers, guns, rods and wands: the weapon type byte (code >> 16) from here on

        /// <summary>How far from where she attacked the mag's attack may land (added 2026-12-22): shot_reach with a far weapon in hand, else swing_reach.</summary>
        static float MagReach(Session mag)
        {
            var weapon = mag.Character.Items.FirstOrDefault(i => i.Equipped != 0 && i.Type == BagFile.WeaponType);
            return weapon != null && (weapon.Code >> 16 & 0xFF) >= MagFarWeaponType ? Generated.MagActs.PartyShotReach : Generated.MagActs.PartySwingReach;
        }

        const int MagTechButtons = 4, MagLinkBytes = 8, MagTechData = 0x28, MagRowLinksAt = 0x1C, MagRowDataAt = 8, MagTechKind = 3;      // added 2026-12-22: a technic weapon's 4 buttons (item +0x1C, 823E1310), 0A01's 0x28 a technic (a 0A0B row from +8)
        const int MagTechsAnElement = 10, MagHealElement = 5, MagFirstSupportKind = 5;

        /// <summary>The technic a link names (added 2026-12-22): number = (element - 1) x 10 + kind + 1, as the game reads a weapon's (823E1310, 8224C640); null for 0 or none.</summary>
        static Zones.PhotonArt MagTechnicNumbered(int number) =>
            number <= 0 ? null : Zones.PhotonArts.FirstOrDefault(a => a.Technic && a.Family == (number - 1) / MagTechsAnElement + 1 && a.Kind == (number - 1) % MagTechsAnElement);

        /// <summary>The technic the mag casts with this attack (added 2026-12-22): her kit rod's or wand's on the button, attack = button 0, art = button 1 (BagFile.Casting), or null.</summary>
        Zones.PhotonArt MagTechnic(Session owner, byte kind)
        {
            byte[] links;
            lock (gate) if (!magLinks.TryGetValue(owner, out links)) return null;
            int button = kind - SwingKind;
            return button < 0 || button >= MagTechButtons ? null : MagTechnicNumbered(links[button * 2]);
        }

        /// <summary>Whether her technic hurts an enemy (added 2026-12-22): light technics (Resta, Giresta, Reverser, Regrant ...) and kinds 5 and up (Shifta, Deband, Jellen ...) don't.</summary>
        static bool MagTechnicHurts(Zones.PhotonArt technic) => technic.Family != MagHealElement && technic.Kind < MagFirstSupportKind;

        /// <summary>
        /// The mag's bag rows as 0A04 carries them (added 2026-12-22): BagFile's, with her kit weapon's technic links on its row (item +0x1C), as the beta's own
        /// partner kit has them (Item_pNN +0x1C); BagFile writes a player's from their art list, which she has none of.
        /// </summary>
        static byte[] MagRows(Character mc, byte[] links)
        {
            var rows = R.Bytes(BagFile.Data(mc), BagFile.BagItemsAt, BagFile.BagRows * BagFile.BagRowBytes);
            var weapon = links == null || links.Length < MagLinkBytes ? null : mc.Items.FirstOrDefault(i => i.Type == BagFile.WeaponType && BagFile.ShotKind((uint)i.Code) == MagTechKind);      // in hand or not: they change weapons (added 2026-12-24)
            if (weapon != null) Buffer.BlockCopy(links, 0, rows, mc.Items.IndexOf(weapon) * BagFile.BagRowBytes + MagRowLinksAt, MagLinkBytes);
            return rows;
        }

        /// <summary>
        /// Her technics' data for a game (added 2026-12-22): S2C 0A01 puts each linked button in the game's table of other characters' technics (82213198 ->
        /// 821D8148), keyed by her id as that game knows her (+0x338: her seat id in her owner's, her card id in the others') and her weapon's item id. Online the
        /// game reads a technic weapon's buttons from there for anyone but the local player (821E4410); without it she has the rod but nothing to cast.
        /// Null when her weapon has no technics.
        /// </summary>
        static byte[] MagTechnics(Session to, uint herId, Character mc, byte[] links)
        {
            var weapon = links == null || links.Length < MagLinkBytes ? null : mc.Items.FirstOrDefault(i => i.Type == BagFile.WeaponType && BagFile.ShotKind((uint)i.Code) == MagTechKind);      // in hand or not: they change weapons (added 2026-12-24)
            if (weapon == null) return null;
            var buttons = new byte[MagTechButtons];
            var data = new byte[MagTechButtons * MagTechData];
            int count = 0;
            for (int b = 0; b < MagTechButtons; b++)
            {
                var technic = MagTechnicNumbered(links[b * 2]);
                if (technic == null) continue;
                buttons[count] = (byte)b;
                Buffer.BlockCopy(BagFile.ArtRow(technic, links[b * 2 + 1] + 1), MagRowDataAt, data, count * MagTechData, MagTechData);      // the tier's head and pairs at the link's level
                count++;
            }
            return count == 0 ? null : RemoteTechnics.Build(to.Lid, herId, to.Gid, links, (uint)weapon.Id, (byte)count, buttons, data);
        }

        /// <summary>
        /// The game asks for a partner (C2S 080C, from the block script's apc.create): the mag, as the game's own computer partner (mag_evolution.json party
        /// mission_about). 0201 with the partner mark builds it with the game's partner class, its AI and gear (8231C1B8), beside the owner; 100F gives the waiting
        /// call its character; 1004 seats it (partner control on). Only the owner's game.
        /// </summary>
        public void PartnerAsked(Session s, int npc)
        {
            if (SceneAsked(s, npc)) return;      // someone a staged scene brings in (added 2026-12-23)
            if (StoryAsked(s, npc)) return;      // a story mission's own partner (added 2026-12-23)
            var c = s.Character;
            if (c == null || npc != MagNpcOf(s) || map.Kind != ZoneFiles.MissionKind || !s.MagInParty || !Storage.MagFights(c))      // her form's partner machine (added 2026-12-22)
            {
                Log.Info((c?.Name ?? s.Conn.Name) + "'s game asked for partner " + npc + " in " + map.Name + ": not their mag, left alone");
                return;
            }
            ushort obj;
            lock (gate)
            {
                if (!players.Contains(s)) return;
                if (!magObjects.TryGetValue(s, out obj))
                {
                    obj = Generated.MagActs.PartyObjectIds.FirstOrDefault(id => !players.Any(p => p.Lid == id) && !magObjects.ContainsValue(id));
                    if (obj == 0) { Log.Info(c.Name + "'s mag: no free partner id in " + map.Name); return; }
                    magObjects[s] = obj;
                }
            }
            int seat = Generated.MagActs.PartyTeamSlot;
            double turn = c.Dir * Math.PI / 180.0;
            var look = MagLook(s);      // her form's own body (added 2026-12-22)
            Array.Clear(look, 0, 0x40);
            var nameBytes = System.Text.Encoding.Unicode.GetBytes(MagNameOf(s));
            Array.Copy(nameBytes, 0, look, 0, Math.Min(nameBytes.Length, 0x3E));
            var mc = new Character { Name = MagNameOf(s), Level = Math.Min(MagCharacterLevel(s), BagFile.LevelLimitNow), Block = Convert.ToBase64String(look), Dir = c.Dir, Y = c.Y,
                X = c.X + (float)(Math.Cos(turn) * Generated.MagActs.PartyBeside), Z = c.Z - (float)(Math.Sin(turn) * Generated.MagActs.PartyBeside) };
            var mag = new Session { Character = mc, Gid = (uint)npc + 1, Lid = obj, HasPosition = true };      // the seat's id from the start (0.6.245): the game's registry of remote bags finds her by it
            HideMag(s, null);      // called again here: the others drop the one they had (added 2026-12-22)
            lock (gate) { magPartners[s] = mag; fighters.Remove(obj); }      // a fresh fighter, full health, each time she is called
            var block = Block(mag, map.Quest, map.Zone, map.MapId, s.Entry);
            block[Generated.MagActs.PartyApcFlagAt] = 1;                                    // a partner: the game's partner class (82165570 -> 8231C1B8)
            W.U16(block, Generated.MagActs.PartyApcNpcAt, (ushort)npc);
            s.Conn.Send(PlayerDetails.Build(s.Lid, mag.Gid, s.Gid, block));
            s.Conn.Send(PartnerMade.Build(s.Gid, (ushort)npc, (byte)seat, obj));
            lock (s.NpcSeats) s.NpcSeats[(byte)seat] = npc;
            var t = new byte[0x138 - PartyMember.Size];
            MagSlot(t, 0, s, seat, 2, 1, obj, (uint)map.Quest);
            s.Conn.Send(PartyMember.Build(s.Gid, t));
            SendMagKit(s, mag);
            Log.Info(c.Name + "'s mag " + MagNameOf(s) + " came into " + map.Name + " as the game's partner " + npc + " (form " + c.MagForm + ", object " + obj + ", seat " + seat + ")");
            Melty.Pass("mag-in-mission");
            List<Session> others;
            lock (gate) others = players.Where(o => o != s).ToList();
            ShowMag(s, others);
        }

        /// <summary>
        /// Shows the owner's mag to other players here (added 2026-12-22, 'JUST DO IT FOR THE MAGS'): as a remote character, the way a player who comes in is
        /// shown (0201 without the partner mark, 0203, 0A04, 0105), under her card id and object id. Their games draw and move her from the owner's reports
        /// (RelayMag); her hits are the server's (MagSwing) and every game hears them (Attack).
        /// </summary>
        void ShowMag(Session owner, List<Session> receivers)
        {
            Session mag;
            MagView mv;
            lock (gate)
            {
                if (!magPartners.TryGetValue(owner, out mag)) return;
                if (!magViews.TryGetValue(owner, out mv))
                    magViews[owner] = mv = new MagView { View = new Session { Character = mag.Character, Gid = MagCardGid(owner), Lid = mag.Lid, HasPosition = true } };
            }
            lock (mv.Sync)      // a hide (HideMag) waits until this show is out, so its 0204 never goes before the 0201 (added 2026-12-22)
            {
                var fresh = new List<Session>();
                byte[] links;
                lock (gate)
                {
                    if (!players.Contains(owner) || !magPartners.TryGetValue(owner, out var still) || still != mag || !magViews.TryGetValue(owner, out var view) || view != mv) return;      // she went meanwhile (added 2026-12-22)
                    foreach (var o in receivers)
                        if (o != owner && players.Contains(o) && mv.ShownTo.Add(o)) fresh.Add(o);
                    magLinks.TryGetValue(owner, out links);
                }
                if (fresh.Count == 0) return;
                var block = Block(mv.View, map.Quest, map.Zone, map.MapId, owner.Entry);
                foreach (var o in fresh)
                {
                    o.Conn.Send(PlayerDetails.Build(o.Lid, mv.View.Gid, o.Gid, block));
                    o.Conn.Send(PlayerSpawn.Build(o.Lid, o.Gid, mv.View.Gid, mv.View.Lid));
                    o.Conn.Send(RemoteBag.Build(o.Lid, mv.View.Gid, o.Gid, (byte)mv.View.Character.Items.Count, MagRows(mv.View.Character, links)));      // with her technic links (added 2026-12-22)
                    SendEquipped(mv.View, o);
                    var technics = MagTechnics(o, mv.View.Gid, mv.View.Character, links);      // and their data, under her card id (added 2026-12-22)
                    if (technics != null && TechnicRoom(o, mv.View.Gid, TechnicOwner.OtherMag)) o.Conn.Send(technics);      // after the players' (TechnicRows; added 2026-12-22)
                }
                Log.Info(owner.Character.Name + "'s mag " + mag.Character.Name + " shown to " + string.Join(", ", fresh.Select(o => o.Character?.Name)) + " (id " + mv.View.Gid.ToString("X") + ", object " + mv.View.Lid + ")");
            }
            Melty.Pass("mag-seen-by-others");
        }

        /// <summary>Takes the owner's mag off the other games that have her (added 2026-12-22): 0204, as for a player who goes. receivers null: all of them.</summary>
        void HideMag(Session owner, List<Session> receivers)
        {
            MagView mv;
            lock (gate) if (!magViews.TryGetValue(owner, out mv)) return;
            lock (mv.Sync)      // after any show of her still going out (ShowMag; added 2026-12-22)
            {
                List<Session> gone;
                lock (gate)
                {
                    gone = mv.ShownTo.Where(o => receivers == null || receivers.Contains(o)).ToList();
                    foreach (var o in gone) mv.ShownTo.Remove(o);
                    if (receivers == null && magViews.TryGetValue(owner, out var view) && view == mv) magViews.Remove(owner);
                }
                foreach (var o in gone) o.Conn.Send(PlayerLeave.Build(o.Lid, mv.View.Gid, o.Gid, mv.View.Gid, mv.View.Lid));
            }
        }

        /// <summary>
        /// The mag leaves the party while she is here (added 2026-12-22: MagInParty went false, but the others kept her and RelayMag kept passing her moves on):
        /// the others drop her (0204) and the server drops her partner, her fighter and her technics. Her owner's own game keeps the partner it made until its
        /// next block, as when she was called (the server never takes a partner off the owner's game).
        /// </summary>
        public void MagLeft(Session owner)
        {
            bool had;
            lock (gate)
            {
                had = magPartners.TryGetValue(owner, out var gone);
                if (had) { fighters.Remove(gone.Lid); magPartners.Remove(owner); }
                magLinks.Remove(owner);
                lastMagSwing.Remove(owner);
            }
            HideMag(owner, null);
            if (had) Log.Info((owner.Character?.Name ?? owner.Conn.Name) + "'s mag left the party in " + map.Name + ": taken off the others' games");
        }

        /// <summary>
        /// A player who comes into the block gets the mags already here, once their load is done (added 2026-12-22): the hold the zone start waits, and a second more.
        /// </summary>
        void ShowMagsTo(Session s)
        {
            List<Session> owners;
            lock (gate) owners = magPartners.Keys.Where(o => o != s).ToList();
            if (owners.Count == 0) return;
            uint area = s.AreaNb;
            System.Threading.Tasks.Task.Delay(ZoneStart.BlockHoldMs + 1000).ContinueWith(_ =>
            {
                if (s.AreaNb != area) return;
                foreach (var o in owners) ShowMag(o, new List<Session> { s });
            });
        }

        /// <summary>
        /// A packet the owner's game sends for her (her seat id at +0x2C: 0503/0514 steps, 0101/0102/0104/0107/010F/050F) goes to the others as hers, stamped
        /// with her card id and object id (added 2026-12-22). Until then the relay stamped them with the owner's id, so the others saw the owner act out her moves.
        /// False when it isn't her (the caller relays it as before).
        /// </summary>
        public bool RelayMag(Session from, byte[] p, int posAt = 0)
        {
            if (p.Length < 0x34) return false;
            uint who = R.U32(p, 0x2C);
            if (who != from.Gid && IsSceneCast(from, who)) return true;      // a staged scene's person: never the player's step (added 2026-12-23)
            if (who != from.Gid && IsStoryMate(from, who)) return true;      // a story partner's step, stance or swing: never the player's, and nobody else is here to see it (added 2026-12-23)
            if (who == from.Gid || !IsMagPartnerGid(who)) return false;
            Session mag;
            List<Session> to;
            MagView mv;
            lock (gate)
            {
                if (!magPartners.TryGetValue(from, out mag) || mag.Gid != who) return true;      // a partner she no longer is here (she left the party, or was called again): dropped, never passed on as the owner's (added 2026-12-22)
                if (posAt > 0 && p.Length >= posAt + 12) { mag.Character.X = R.F32(p, posAt); mag.Character.Y = R.F32(p, posAt + 4); mag.Character.Z = R.F32(p, posAt + 8); }
                if (!magViews.TryGetValue(from, out mv)) return true;      // nobody else has her
                to = mv.ShownTo.Where(o => players.Contains(o)).ToList();
            }
            foreach (var o in to)
            {
                var c = (byte[])p.Clone();
                W.U16(c, 8, mv.View.Lid);
                W.U32Be(c, 0x0C, 0x00011300);
                W.U32(c, 0x10, mv.View.Gid);
                W.U32Be(c, 0x1C, 0x00011300);
                W.U32(c, 0x20, o.Gid);
                W.U32(c, 0x2C, mv.View.Gid);
                W.U32(c, 0x30, mv.View.Lid);
                o.Conn.Send(c);
            }
            return true;
        }

        /// <summary>Partner 42's id once seated: its party slot's (MagSlot +4, npc + 1 = 0x2B), which 1004 kind 2 gives the character (+0x338) and its own 0503s carry.
        /// Since 2026-12-22 each form comes as its own partner machine (MagNpcOf), seated as its npc + 1 (IsMagPartnerGid).</summary>
        public const uint MagPartnerGid = Generated.MagActs.PartyNpcId + 1u;

        /// <summary>
        /// The mag partner's own kit (mag_evolution.json party kit: the game's partner 42 kit, Item_p01): online the game gives a partner made by 0201 a bag only
        /// from its registry of remote bags (821CDC68 by gid), and reads the partner's weapons for its attacks (823166C0) only once that registry has it. S2C 0A04
        /// (82213158) registers the bag, copies it into the partner and equips it; then a 0105 equip puts the worn weapon in its hand. Item ids from the top of the
        /// range down, never one a player online holds (players' new ids count up from 0x1000, so they don't meet: 0.6.238).
        /// </summary>
        void SendMagKit(Session owner, Session mag)
        {
            var mc = mag.Character;
            var taken = IdsHeldBesides(null);
            long next = BagFile.LastItemId;
            var form = MagFormOf(owner);
            byte[] links = form?.Links;
            lock (gate)      // her ids are picked and her items added in one go (added 2026-12-22: two owners' 080C at once gave both mags the same ids, or threw mid-kit)
            {
                if (!magPartners.TryGetValue(owner, out var now) || now != mag) return;      // called again or gone meanwhile
                var otherMags = new HashSet<long>(magPartners.Values.Where(m => m != mag).SelectMany(m => m.Character.Items.Select(i => i.Id)));      // two mags here never share an id (added 2026-12-22)
                foreach (var k in form?.Kit ?? Generated.MagActs.PartyKit)      // her form's own kit (Item_pNN; added 2026-12-22), else partner 42's
                {
                    while (next > BagFile.FirstItemId && (taken.Contains(next) || otherMags.Contains(next) || mc.Items.Any(i => i.Id == next))) next--;
                    mc.Items.Add(new BagItem { Id = next--, Code = k.Code, Count = k.Count, Type = (int)(k.Code >> 24), Equipped = k.Worn ? 1 : 0, Name = k.Name });
                }
                if (links != null) magLinks[owner] = links;      // her rod's or wand's technics (party links; added 2026-12-22). Not put in her art list: a technic she
                else magLinks.Remove(owner);                     // knew would make Attack's ArtExp level it on a session with no connection; her heals work at level 1 (TechnicLevel)
            }
            owner.Conn.Send(RemoteBag.Build(owner.Lid, mag.Gid, owner.Gid, (byte)mc.Items.Count, MagRows(mc, links)));      // with her weapon's technic links (added 2026-12-22)
            for (int slot = 0; slot < mc.Items.Count; slot++)
            {
                var item = mc.Items[slot];
                if (item.Type != BagFile.WeaponType || item.Equipped == 0) continue;
                var reply = ItemActionReply.Build(owner.Lid, owner.Gid, mag.Gid, mag.Lid, (byte)slot, ActEquip, (byte)(item.Code >> 24), 0, (uint)item.Id, BagFile.EquipData((uint)item.Code));
                owner.Conn.Send(reply);      // the short form: the owner's game runs her (2026-12-25)
            }
            var technics = MagTechnics(owner, mag.Gid, mc, links);      // her technics' data, under her seat id (added 2026-12-22)
            if (technics != null && TechnicRoom(owner, mag.Gid, TechnicOwner.OwnMag)) owner.Conn.Send(technics);      // always a row: TechnicRows keeps one for her (added 2026-12-22)
            Log.Info(owner.Character.Name + "'s mag " + mc.Name + " carries " + string.Join(", ", mc.Items.Select(i => i.Name + (i.Count > 1 ? " x" + i.Count : "") + (i.Equipped != 0 ? " (in hand)" : "") + " #" + i.Id.ToString("X")))
                + (technics != null ? "; technics " + string.Join(", ", Enumerable.Range(0, MagTechButtons).Select(b => MagTechnicNumbered(links[b * 2])).Where(t => t != null).Select(t => t.Name)) : ""));
            if (technics != null) Melty.Pass("mag-technics");
        }

        /// <summary>apc.team_into asks for the partner's seat to be on (C2S 1016): it is.</summary>
        public void PartnerTeamAsked(Session s, byte seat)
        {
            s.Conn.Send(PartnerTeamOn.Build(s.Gid, seat));
            Log.Info((s.Character?.Name ?? s.Conn.Name) + "'s partner in seat " + seat + " joins the team");
        }

        /// <summary>The tail of 1005: each member in their slot, the first as leader. The fixed bytes are the shape of an empty slot and of no quest.</summary>
        public static byte[] PartyTail(List<Session> members)
        {
            var t = new byte[0x6D4 - PartyInfo.Size];
            for (int i = 0; i < PartySlots; i++)
            {
                int at = i * PartySlot;
                t[at + 0x50] = 1;
                t[at + 0x52] = t[at + 0x53] = 0xFF;
                t[at + 0x56] = 0xFF;
                t[at + 0x58] = t[at + 0x59] = 0xFF;
                W.U32(t, at + 0xAC, 0xFFFFFFFF);
            }
            var mags = Party.MagOwners(members).Where(o => o.Lobby?.Map.Kind != ZoneFiles.MissionKind).ToList();      // in a mission the game seats its own (apc.create)
            for (int i = 0; i < mags.Count && members.Count + i < PartySlots; i++)      // the mags after the players: the game's own computer partner (82209E00)
                MagSlot(t, (members.Count + i) * PartySlot, mags[i], members.Count + i, Generated.MagActs.PartySlotKind, 0, 0xFFFFFFFF);
            int next = members.Count + mags.Count;      // then the story partners invited by their cards, the same way (added 2026-12-24)
            foreach (var o in members.Where(o => o.Lobby?.Map.Kind != ZoneFiles.MissionKind))
                foreach (int npc in o.Partners)
                    if (next < PartySlots) { PartnerSlot(t, next * PartySlot, npc, Generated.StoryPartners.People.First(w => w.Npc == npc).Name, Math.Min(o.Character.Level, BagFile.LevelLimitNow), next, Generated.MagActs.PartySlotKind, 0, 0xFFFFFFFF); next++; }
            for (int i = 0; i < members.Count && i < PartySlots; i++)
            {
                var m = members[i];
                int at = i * PartySlot;
                W.U32Be(t, at, 0x00011200);
                W.U32(t, at + 4, m.Gid);
                W.Utf16(t, at + 0x10, m.Character?.Name ?? "", 0x40);
                W.U16(t, at + 0x50, (ushort)(m.Character == null ? 1 : BagFile.ShownLevel(m.Character)));      // added 2026-12-22: the level in play; 16 bits as the game swaps it (8220F880), 2026-12-26
                t[at + 0x52] = 0;
                t[at + 0x53] = 1;
                t[at + 0x54] = 1;       // a player (0 empty, 2-3 NPC)
                t[at + 0x55] = 1;
                t[at + 0x56] = (byte)i;
                t[at + 0x58] = t[at + 0x59] = 0;
                W.U32(t, at + 0x9C, 0xFFFFFFFF);
            }
            W.U32(t, PartyStateAt, 0xFFFFFFFF);
            t[PartyStateAt + 8] = 0xFF;
            t[PartyStateAt + 9] = 2;
            for (int i = 0; i < PartySlots; i++) t[PartyStateAt + 0xC + i * 4] = t[PartyStateAt + 0xD + i * 4] = 0xFF;
            W.U16(t, SeasonAt, SeasonEnemies.Number);      // 1005 +0x508 (LE, 8220FA38): the season its Rappies and Jaggos follow, added 2026-12-23
            return t;
        }

        /// <summary>Tells the game who is in this player's party (themselves alone, or their party) and where they are, the counter included.</summary>
        public static void SendParty(Session s, int quest, int zone, int mapId, int entry, string place, int counter)
        {
            bool resent = !s.PartySent;
            var members = Party.Of(s);
            if (resent)
            {
                int slot = Math.Max(0, members.IndexOf(s));
                s.Conn.Send(PartyEvent.Build(s.Gid, 5, 0));
                s.Conn.Send(PartyInfo.Build(s.Gid, (byte)slot, 0, PartyTail(members)));
                s.Conn.Send(PartyEvent.Build(s.Gid, 12, (byte)slot));
                s.PartySent = true;
            }
            s.Place = new Session.Where { Quest = quest, Zone = zone, MapId = mapId, Entry = entry, Name = place, Counter = counter };
            if (s.Party != null) Party.Changed(s.Party);
            foreach (var m in members) SendPlace(m, s);
            foreach (var who in members) if (who != s) SendPlace(s, who);       // 1005 cleared the others' places in this player's game; and their lids in this player's new block (2026-12-12)
        }

        /// <summary>100E: where one member is, into their slot of another member's party (the counter reads the leader's).</summary>
        public static void SendPlace(Session to, Session who)
        {
            var w = who.Place;
            if (w == null) return;
            var members = Party.Of(to);
            int slot = Math.Max(0, members.IndexOf(who));
            uint lid = who.Lobby != null && who.Lobby == to.Lobby ? who.Lid : 0xFFFFFFFF;      // +0x78: the member's lid in the receiver's block, FFFFFFFF elsewhere (added 2026-12-12: the party teleporter counts members by it)
            to.Conn.Send(PartyPlace.Build(to.Gid, (byte)slot, (ushort)w.Zone, (ushort)w.MapId, (ushort)w.Entry, (uint)w.Quest, w.Name, lid, (uint)w.Counter, (byte)(w.Counter == NoCounter ? 0 : 1)));
            int partnerAt = members.Count + Party.MagOwners(members).Count;      // so are the story partners they invited (added 2026-12-24)
            foreach (var o in members)
                foreach (int npc in o.Partners)
                {
                    if (o == who && partnerAt < PartySlots)
                        to.Conn.Send(PartyPlace.Build(to.Gid, (byte)partnerAt, (ushort)w.Zone, (ushort)w.MapId, (ushort)w.Entry, (uint)w.Quest, w.Name, 0xFFFFFFFF, (uint)w.Counter, (byte)(w.Counter == NoCounter ? 0 : 1)));
                    partnerAt++;
                }
            int magAt = Party.MagOwners(members).IndexOf(who);      // a mag is wherever its owner is
            if (magAt >= 0 && members.Count + magAt < PartySlots)
                to.Conn.Send(PartyPlace.Build(to.Gid, (byte)(members.Count + magAt), (ushort)w.Zone, (ushort)w.MapId, (ushort)w.Entry, (uint)w.Quest, w.Name, 0xFFFFFFFF, (uint)w.Counter, (byte)(w.Counter == NoCounter ? 0 : 1)));
        }

        /// <summary>The mag's name as its card and party slot show it.</summary>
        public static string MagNameOf(Session owner) => owner.Character != null && owner.Character.MagName.Length > 0 ? owner.Character.MagName : "Partner machine";

        const int CardBytes = 0x1D4, CardRow = 0x1D8, MaxCards = 200, CardLooksAt = 0x40, CardGidAt = 0x48, CardCommentAt = 0x68, CardTailAt = 0x1C8;

        /// <summary>The id the mag's partner card carries: never a player's (mag_evolution.json card gid_base).</summary>
        public static uint MagCardGid(Session owner) => Generated.MagActs.CardGidBase | (owner.Gid & 0xFFFFFF);

        /// <summary>Everyone on the server with a character, wherever they are (set by GameProtocolServer).</summary>
        public static Func<List<Session>> Online = () => new List<Session>();

        /// <summary>
        /// The party menu's invite list is the game's Partner Card list (1501). Everyone online gets a card for each of the others, all online (1507),
        /// so anyone can invite anyone on the server, not only those in the same place (added 2026-11-08: Yukki and Hexen couldn't invite each other
        /// from different places). Sent again whenever someone comes or goes anywhere.
        /// </summary>
        public void SendCards()
        {
            foreach (var to in Online()) SendCardsTo(to);
        }

        /// <summary>
        /// A player's Partner Cards list (1501): only the cards in their partner cards folder (PSU-Mags / EMMY.partner cards; added 2026-11-28: 'Remove the
        /// list players in the lobby in the partner card menu'), all shown online (1507). The mag's card carries its own id (MagCardGid).
        /// </summary>
        public void SendCardsTo(Session to)
        {
            if (to.Character == null) return;
            var cards = storage.PartnerCardsOf(to.Character).Take(MaxCards).ToList();
            var tail = new byte[cards.Count * CardRow];
            for (int i = 0; i < cards.Count; i++)
            {
                var card = cards[i];
                int at = i * CardRow;
                W.Utf16(tail, at, card.Name, 0x40);
                tail[at + CardLooksAt] = card.Race;
                tail[at + CardLooksAt + 1] = card.Sex;
                tail[at + CardLooksAt + 2] = card.Job;
                W.U32(tail, at + CardGidAt, CardGid(to, card, i));
                W.Utf16(tail, at + CardCommentAt, card.Comment, 0x40);
                tail[at + CardTailAt] = 1;
                tail[at + CardTailAt + 1] = 4;
                tail[at + CardTailAt + 2] = 1;
                tail[at + CardTailAt + 3] = (byte)Math.Max(0, to.Character.Slot);
                W.U32(tail, at + CardBytes, (uint)i);
            }
            to.Conn.Send(PartnerCards.Build(to.Gid, (uint)cards.Count, tail));
            var online = new byte[MaxCards];
            for (int i = 0; i < cards.Count; i++) online[i] = 1;
            to.Conn.Send(PartnerOnline.Build(to.Gid, online));
        }

        /// <summary>The player block of 0201 and 0233.</summary>
        public static byte[] Block(Session s, int quest, int zone, int mapId, int entry)
        {
            var c = s.Character;
            var b = new byte[BlockSize];
            W.U32Be(b, 0, 0x00001200);
            W.U32(b, 4, s.Gid);
            W.U16(b, 0x10, s.Lid);
            b[UsePosOff] = (byte)(s.HasPosition ? 1 : 0);
            W.U32(b, QuestOff, (uint)quest);
            W.U32(b, ZoneOff, (uint)zone);
            W.U32(b, MapOff, (uint)mapId);
            W.U16(b, EntryOff, (ushort)entry);
            b[StateOff] = 1;
            W.U16(b, DirOff, (ushort)(c.Dir * 182.0416f));
            W.F32(b, PosOff, c.X);
            W.F32(b, PosOff + 4, c.Y);
            W.F32(b, PosOff + 8, c.Z);
            W.Bytes(b, CharOff, BagFile.CharBlock(c), CharacterCreate.CharacterSize);
            PlayerStats.Write(b, StatTableOff);
            BagFile.WriteStats(b, StatTableOff, s.Character);
            return b;
        }
    }
}
