using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>Per-connection state on the login and game ports.</summary>
    public sealed class Session
    {
        public Conn Conn;
        public uint Gid;
        public uint AuthKey;
        public string Xuid = "";
        public Account Account;
        public bool InGame, Ended;  // on the game port with an account; its end was worked through (EndSession), so nothing more is done for it (added 2026-12-25)
        public int Slot = -1;
        public Character Character;
        /// <summary>Who the game was given as a computer partner in a mission, by party seat (100F); see Lobby.EmptySeats (added 2026-12-24).</summary>
        public readonly Dictionary<byte, int> NpcSeats = new Dictionary<byte, int>();
        public bool GunDrawn;       // the left hand's gun is out: 0104
        public BagItem Used;        // the last item used: the game then reports a hit naming it
        public readonly Dictionary<uint, uint> Laid = new Dictionary<uint, uint>();      // the traps they laid: item id -> code (added 2026-12-26)
        public DateTime UsedAt;     // when: the game's report of an item's hit names no weapon (0xFFFFFFFF), so only a hit soon after counts as the item's
        public bool WasAiling;      // left a block with an ailment: their game is told that it is gone (LobbyAilments.cs, added 2026-12-26)
        public Zones.PhotonArt Cast;    // the technic this player last cast (0E01 with a rod or wand), so its hit on a player can heal (Resta) rather than hurt
        public DateTime CastAt;
        public int CastLevel;      // a computer partner's cast: its level on their weapon; 0 for a player, whose own counts (added 2026-12-24)
        public ushort Lid = 0xFFFF;
        public uint AreaNb;
        public Lobby Lobby;
        public Zones.Map Going;     // the place chosen from a cube, entered at the next 021C
        public Counters.Row Counter;    // the counter this player is at
        public int CounterMenu;         // the menu of its list whose missions the game holds now, 0 as the counter opens (CounterFiles.Shown; added 2026-12-25)
        public Shops.Row Shop;              // the shop counter this player is at
        public List<Shops.Item> ShopList;   // what it showed them, in the order of its rows
        public Zones.Map CameFrom;      // the place they left to go there
        /// <summary>Whose room this player is in or on the way to when it isn't their own (visiting, added 2026-12-25); null: their own.</summary>
        public Character RoomOwner;
        /// <summary>The room's 1327 (and its shop, 1323) waits until the game has made the new room and asks (130D kind 0x1E): a room entered from a room, whose
        /// 1327 would land in the room being left (823664B0 writes into the room there is), and the shop room, whose shop has to be there first (added 2026-12-25).</summary>
        public bool RoomDue;
        public Zones.Door Door;
        public string CounterSection;   // a talk menu's list (talk_menus.json list:<counter>:<section>): the counter shows only that section
        public bool PartySent;          // the game has been told who is in this player's party
        public Party Party;                 // null: a party of one
        public bool MagInParty;             // their mag is in their party, in a slot after the players' (mag_evolution.json party)
        /// <summary>Story characters invited by their partner cards, by npc, in the order they came (story_partners.json cards; added 2026-12-24).</summary>
        public readonly List<int> Partners = new List<int>();
        public bool MagWasInMission;        // the place their game last loaded was a mission (where the game seats the mag itself)
        public Session InvitedBy;           // the leader whose invite is waiting for an answer
        public Where Place;                 // where the party is told this player is (100E)
        public sealed class Where { public int Quest, Zone, MapId, Entry, Counter; public string Name = ""; }
        public Counters.Mission Mission;    // the mission this player started
        public HeldMission Held;            // a mission they went back to the lobby from when downed (0.6.248): kept open, so the counter takes them in again
        public sealed class HeldMission { public Counters.Mission Mission; public string Instance; public Zones.Door Door; }
        public int Entry;                   // the entrance they came in by
        public bool Leaving;                // gone through a block's door, new block not loaded yet
        public byte[] PartyName, PartyComment;     // the party settings window's name and comment (1706), as the game sent them (utf16); null: the leader's name, no comment
        public byte PartyStatus, PartySecond;      // the join setting (170A): status 2 = locked, the counter's list shows a lock and nobody joins from it
        public bool BagHeld;                // the game's player holds the bag's items: the last 0A06 built them on it (8222CC38). Another 0A0A+0A06 adds a whole second copy
                                            // (8224B360 appends to the 60-slot container), and only a trip (UniChange, Travel) empties it: not a counter, a block, or a mission's end
        public DateTime? BagDueAt;          // a disk was learned in a city: the reload for its fresh bag waits until this, so several disks in a row reload once (Lobby.BagSoon)
        public LentTool Loan;               // a tool lent for the mission they are in: in the game's bag, never in the server's (LobbySeed.cs, added 2026-12-25)
        public bool BagStale;               // the server's bag changed while the game held one; it goes at the next new player
        public bool LoadAnswered = true;    // the game said its map loaded (0814/0815); a party member's game never does (822079B8), only 0808
        public string Instance = "";       // its row in the database
        public string TimedIn = ""; public DateTime InMissionSince = DateTime.UtcNow;      // when they came into the mission TimedIn, its instance (added 2026-12-25)
        public string Notice = "";         // a line for the chat once the room has loaded (what was given back at login)
        public bool HasPosition;
        public bool ClassPicked;           // picked a class at the Type Counter: the character goes again on the way out
        public bool TypeSheetDue;          // Clad 6's own type ended on the way here, in a place the game walked to by itself: the sheet goes once it has loaded (added 2026-12-26)
        public string TypeNotice = "";     // the line that says so
        public bool Dressed;               // changed clothes in a dressing room: the block goes again on the way out (added 2026-12-20)
        public readonly HashSet<string> NearSpawns = new HashSet<string>();     // debug_overlay: the spawns they are inside
        public DateTime LastSaved = DateTime.UtcNow;
        public readonly Dictionary<long, DateTime> BagLacks = new Dictionary<long, DateTime>();    // items this player's game was seen without, since when (Lobby.PutBack)
        public readonly HashSet<long> PutBackHere = new HashSet<long>();      // put back in this place already: never twice

    }

    /// <summary>
    /// Login (12020) and game (12061) servers: the PSU game protocol (0x2C-byte header, little-endian fields).
    /// Handlers are registered per command; anything unknown is logged with a hex dump so it can be added to sheets/packets.json.
    /// </summary>
    public sealed partial class GameProtocolServer : TcpServer
    {
        const int SlotSize = 0x15C, BlockOffset = 8, NameBytes = 0x40, LastPlaceOffset = 0x11C;
        const string RoomKind = "room";
        const uint RoomUni = 0xFFFFFFFF, ColonyUni = 0x1A;
        const uint Clad6Uni = 0x1B;            // Clad 6 in the cube's list (zones.json clad-6), added 2026-12-20
        const uint TerminalUni = 0x1C;         // the Transfer Terminal in the cube's list (its mission counters: PSPI's and the full game's), added 2026-12-21
        const string TerminalId = "transfer-terminal";
        const string Clad6Id = "clad-6";
        const int UniEntrySize = 0x34, UniNameOff = 8, UniNameBytes = 0x20;
        const ushort UniStyleList = 0x283;
        const int MagNameOff = 0x30, MagNameBytes = 0x40, MagTextBytes = 0xF8;
        static readonly uint[] CounterInit = { 0x50006, 1, 0x400, 0x100, 0x1400 };     // 0200 for a mission-type place
        const int KeyObject = 31, PadObject = 14, TransporterObject = 0x30;      // 0x30: the party teleporter (added 2026-12-12)
        const byte MissionNotMet = 4;       // the game's 'Prerequisites for mission not met'
        /// <summary>What one player does that everyone else in the zone sees: moving, turning, standing, sitting, animations.</summary>
        static readonly string[] RelayedCommands = { "0101", "0102", "0104", "0107", "010F", "050F" };
        /// <summary>Loading progress and notices the server has nothing to answer for.</summary>
        static readonly string[] QuietCommands = { "0806", "080D", "010B", "1506", "0B05", "170B", "1707" };      // 130D left out in 0.6.206: it is answered (the mag storage), and this list replaces any handler
        public readonly bool IsLogin;
        readonly Settings settings;
        readonly Storage storage;
        readonly Dictionary<string, Action<Session, byte[]>> handlers = new Dictionary<string, Action<Session, byte[]>>();
        readonly Dictionary<Conn, Session> sessions = new Dictionary<Conn, Session>();
        readonly List<Session> leaving = new List<Session>();      // connections that ended, until their last save is made; guarded by sessions (added 2026-12-25)
        static readonly Dictionary<uint, string> authed = new Dictionary<uint, string>();
        static int nextGid = 10000001;
        Timer keepAlive;
        Timer ppRecovery;
        readonly Dictionary<string, Lobby> lobbies = new Dictionary<string, Lobby>();   // shared places by id, private rooms by id and RoomId

        public GameProtocolServer(bool login, Settings settings, Storage storage)
            : base(login ? "login" : "game", login ? settings.LoginPort : settings.GamePort)
        {
            IsLogin = login;
            this.settings = settings;
            this.storage = storage;
            if (!login) Party.Changed = party => { if (party.Count > 1) storage.SaveParty(party.Id, party.Document("active")); };
            if (!login) BagFile.Lent = Lobby.LentPlaces;      // added 2026-12-25
            if (!login) BagFile.TakenElsewhere = c => Lobby.IdsHeldBesides(c);      // item ids differ between everyone online (the game finds items by id)
            ZoneFiles.ShowSpawners = settings.DebugMarkers;
            Loot.SheetsDir = settings.SheetsDir;
            handlers["022E"] = (s, p) => { };                       // keep-alive answer
            handlers["080E"] = (s, p) => { };                       // client version
            if (login)
            {
                handlers["0227"] = (s, p) => { };                   // message of the day accepted
                handlers["023F"] = (s, p) => SendMotd(s);
                handlers["0226"] = (s, p) => SendMotd(s);
                handlers["0217"] = (s, p) => Forward(s);
                handlers["0219"] = (s, p) => Login(s, p);
                handlers["020D"] = (s, p) => Login(s, p);
            }
            else
            {
                handlers["020D"] = (s, p) => GameAuth(s, p);
                handlers["0D06"] = (s, p) => SendCharacterList(s);
                handlers["0D02"] = (s, p) => CreateCharacter(s, p);
                handlers["0D07"] = (s, p) => SaveOptions(s, p);
                handlers["020B"] = (s, p) => SelectCharacter(s, p);
                handlers["021C"] = (s, p) => EnterLobby(s);
                handlers["021D"] = (s, p) => SendPlaces(s, p);
                handlers["021F"] = (s, p) => ChangePlace(s, UniSelect.Uni(p));
                handlers["1328"] = (s, p) => SendRoomStorage(s);
                handlers["0811"] = (s, p) => EnterCounter(s, p);
                handlers["0812"] = (s, p) => LeaveCounter(s);
                handlers["1710"] = (s, p) => s.Conn.Send(CounterBg.Build(s.Lid, s.Gid, (byte)(s.Counter?.Background ?? 0xFF)));
                handlers["0C05"] = (s, p) => { s.CounterMenu = s.Counter == null ? 0 : CounterFiles.MenuAsked(s.Counter, CounterPackRequest.Counter(p)); SendCounterPack(s); };
                handlers["0C0F"] = (s, p) => SendCounterOptions(s);
                handlers["0C01"] = (s, p) => StartMission(s, p);
                handlers["0807"] = (s, p) => AreaChanged(s, p);
                handlers["0C0E"] = (s, p) => AbandonMission(s);
                handlers["0C11"] = (s, p) => s.Lobby?.ItemCountAsked(s, ItemCountAsk.Script(p), ItemCountAsk.Item(p));      // a mission script asks for an item count and waits (added 2026-12-23)
                handlers["0814"] = (s, p) => MapLoaded(s, true);
                handlers["0815"] = (s, p) => MapLoaded(s, false);
                handlers["0808"] = (s, p) => { if (!s.LoadAnswered) MapLoaded(s, s.Lobby != null && HasObjects(s.Lobby.Map)); };
                handlers["0402"] = (s, p) => { if (!s.Leaving) s.Lobby?.SetState(p); };     // what a block's spawns write as it unloads would land on the next block's slots
                handlers["0E00"] = (s, p) => { s.Lobby?.NoteHits(p); s.Lobby?.Attack(s, p); s.Lobby?.ShowBrokenBoxes(); if (s.Lobby != null && fights.TryGetValue(s.Lobby, out var f)) { f.Struck(s, p); f.AfterHits(p); } };     // Attack itself is as in 0.6.61
                handlers["0105"] = (s, p) => { if (s.Lobby != null && s.Lobby.IsGrind(s, p)) s.Lobby.Grind(s, p); else if (s.Lobby != null) s.Lobby.ItemUse(s, p); else if (s.Character != null) Lobby.EquipAway(s, p); };     // a grind at a grind counter never reaches ItemUse
                handlers["0A09"] = (s, p) => s.Lobby?.GrindQuestion(s, p);
                handlers["0109"] = (s, p) => SavePalette(s, p);
                Lobby.Reload = ReloadHere;
                StoryScripts.Warm();      // added 2026-12-24
                Lobby.ReloadLater = ReloadLater;
                handlers["0106"] = (s, p) => s.Lobby?.PickUp(s, p);
                handlers["1A01"] = (s, p) => { uint ev = ShopTalk.Event(p); if (ev == DressPutOn || ev == DressTakeOff) DressingRoomAct(s, p, ev); else if (ev >= Lobby.ChargerPrices && ev <= Lobby.ChargerOne && s.Lobby != null) s.Lobby.Charger(s, p, ev); else s.Lobby?.ShopTalk(s, p); };     // events 6/7: the dressing room (added 2026-12-20)
                handlers["0110"] = (s, p) => TypeWindowAsked(s, p);         // the game's type change window (the type clerk)
                handlers["010A"] = (s, p) => s.Lobby?.Shop(s, p);
                handlers["0403"] = (s, p) => s.Lobby?.SwitchA(p);
                handlers["0404"] = (s, p) => s.Lobby?.SwitchB(s, p);
                handlers["0F0A"] = (s, p) => ObjectHappened(s, p);
                handlers["1112"] = (s, p) => { BossMayStart(s, p); FightFor(s, p, null)?.Asked(); };
                handlers["1105"] = (s, p) => BossMade(s, p);
                handlers["1102"] = (s, p) => { var f = FightFor(s, p, "1102"); if (f != null && p.Length >= 0x40) f.Ready(s, R.U16(p, 0x3C)); };
                handlers["1103"] = (s, p) => { var f = FightFor(s, p, "1103"); if (f != null && p.Length >= 0x40) f.Finished(s.Lid, R.U16(p, 0x3C), R.U16(p, 0x3E)); };
                handlers["1101"] = (s, p) => { var f = FightFor(s, p, null); if (f != null && p.Length >= 0x48) { f.X = R.F32(p, 0x3C); f.Y = R.F32(p, 0x40); f.Z = R.F32(p, 0x44); f.Dir = (ushort)R.U32(p, 0x38); } };      // +0x38 the facing (added 2026-12-11)
                handlers["1106"] = (s, p) => FightFor(s, p, "1106")?.Started(s.Lid);       // the boss's start scene is over in this game (added 2026-12-23: the robot bosses and Dulk Fakis's second form wait for it)
                handlers["1107"] = (s, p) => Log.Info(s.Conn.Name + " boss 1107 " + BitConverter.ToString(p, 0x2C, Math.Min(p.Length - 0x2C, 96)).Replace("-", ""));
                handlers["131A"] = (s, p) => SaveMag(s, c => c.MagName = R.Utf16(p, MagNameOff, MagNameBytes));
                handlers["1319"] = (s, p) => SaveMag(s, c => c.MagText = Convert.ToBase64String(R.Bytes(p, MagNameOff, MagTextBytes)));
                handlers["130D"] = (s, p) => { if (s.Lobby != null && s.Lobby.Map.Kind == RoomKind) s.Lobby.RoomAction(s, p); };      // Your Room's actions: the storage windows wait for an answer (sheets/mag_storage.json)
                handlers["1313"] = (s, p) => s.Lobby?.PhoneSearched(s, p);                          // the Vision phone (LobbyPhone.cs): a shop searched for, a card's room, going there (added 2026-12-24)
                handlers["0234"] = (s, p) => s.Lobby?.PhoneRoomsAsked(s, PhoneAskRooms.Gid(p));
                handlers["1304"] = (s, p) => RoomAsked(s, p);      // to a room: a player's own again (after a remodeling ticket) or another's (added 2026-12-24, 2026-12-25)
                handlers["0237"] = (s, p) => s.Lobby?.RoomLockAsked(s, p);      // the room lock (LobbyVisits.cs, added 2026-12-25)
                handlers["130F"] = (s, p) => { if (s.Lobby != null && s.Lobby.Map.Kind == RoomKind) s.Lobby.MagStore(s, p); };       // Store in the mag
                handlers["130B"] = (s, p) => { if (s.Lobby != null && s.Lobby.Map.Kind == RoomKind) s.Lobby.PlaceGood(s, p); };      // Your Room's goods: place or take back (added 2026-12-22)
                handlers["0304"] = (s, p) => s.Lobby?.Chat(s, p);
                handlers["0503"] = (s, p) => Moved(s, p, 0x44);
                handlers["0514"] = (s, p) => Moved(s, p, 0x38);
                foreach (var cmd in RelayedCommands) handlers[cmd] = (s, p) => s.Lobby?.Relay(s, p);
                handlers["100A"] = (s, p) => Invite(s, p, PartyInvite.Target(p));
                handlers["101B"] = (s, p) => Invite(s, p, PartyInviteCard.Target(p));
                handlers["080C"] = (s, p) => s.Lobby?.PartnerAsked(s, (int)PartnerAsk.Npc(p));      // a mission script's apc.create (the mag)
                handlers["1016"] = (s, p) => s.Lobby?.PartnerTeamAsked(s, PartnerTeamAsk.Seat(p));   // its apc.team_into
                handlers["1007"] = (s, p) => { if (p.Length > 0x2C) s.Lobby?.SceneLeft(s, p[0x2C]); };      // apc.delete in a story scene (822EE630 -> 8220CCF0: +0x2C the seat; added 2026-12-23)
                handlers["100C"] = (s, p) => AnswerInvite(s, p);
                handlers["1002"] = (s, p) => LeaveParty(s);
                handlers["1506"] = (s, p) => s.Lobby?.SendCardsTo(s);
                handlers["1701"] = (s, p) => SendPartyList(s);         // the counter's join-a-party list
                handlers["170D"] = (s, p) => SendPartyMembers(s, PartyMembersAsk.Gid(p));
                handlers["1702"] = (s, p) => JoinFromList(s, PartyJoin.Gid(p));
                handlers["1705"] = (s, p) => s.Conn.Send(PartySettings.Build(s.Gid, s.PartyName ?? NameField(s), s.PartyComment ?? new byte[CommentBytes]));
                handlers["1706"] = (s, p) => PartySettingsChanged(s, p);
                handlers["1709"] = (s, p) => s.Conn.Send(PartyStatus.Build(s.Gid, s.PartyStatus, s.PartySecond));
                handlers["170A"] = (s, p) => PartyStatusChanged(s, p);
                Lobby.Online = () => { lock (sessions) return sessions.Values.Where(x => x.Character != null).ToList(); };
                storage.LiveAccount = xuid => { lock (sessions) return sessions.Values.Concat(leaving).Where(x => x.Account != null && string.Equals(x.Xuid, xuid, StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.Gid).FirstOrDefault()?.Account; };      // rooms and their owners (RoomVisits.cs, added 2026-12-25)
                Lobby.VisitorsSoFar = c => c.RoomVisitorCount;
                storage.RoomInUse = room => { lock (sessions) return sessions.Values.Select(x => x.RoomOwner).FirstOrDefault(o => o != null && Lobby.RoomGid(o) == room); };
                handlers["0102"] = (s, p) => s.Lobby?.PlayerAction(s, p);
                handlers["0104"] = (s, p) => s.Lobby?.PlayerStance(s, p);
                casino = new Casino(storage, settings.DataDir);
                handlers["0D04"] = (s, p) => WorkNumber(s, p);
                foreach (var cmd in QuietCommands) handlers[cmd] = (s, p) => { };      // replaces any handler above (0.6.205 lost 130D's this way; 1506's is replaced too, as before)
            }
        }

        public new void Start()
        {
            base.Start();
            keepAlive = new Timer(_ => { foreach (var s in Everyone()) s.Conn.Send(KeepAlivePing.Build()); }, null, 20000, 20000);     // the list copied first: logins and every message's lookup never wait on it
            int tick = (int)Zones.DamageRules.First(r => r.Id == "pp_tick_seconds").Value;
            // a player's weapons and bag are changed only while that player's messages wait (lock s, as every handler takes): 2026-11-30 10:10:58 the refill's save
            // read EMMY's items while her pickup (0106, Photon) added one, and the unhandled "collection was modified" closed the server mid-fight
            ppRecovery = new Timer(_ =>
            {
                foreach (var s in Everyone())
                    try { lock (s) if (s.Character != null) s.Lobby?.RecoverPp(s, tick); }
                    catch (Exception e) { Log.Warn((s.Character?.Name ?? s.Conn.Name) + "'s PP refill skipped: " + e.Message); }
            }, null, tick * 1000, tick * 1000);
            if (casino != null)
                casinoClock = new Timer(_ =>
                {
                    if (!Monitor.TryEnter(casino)) return;      // a second's work still under way
                    try { casino.Tick(Everyone()); }
                    catch (Exception e) { Log.Warn("casino: " + e.Message); }
                    finally { Monitor.Exit(casino); }
                }, null, 1000, 1000);
            if (casino != null)
                casinoLights = new Timer(_ =>
                {
                    if (!Monitor.TryEnter(casinoLightsGate)) return;
                    try { casino.RunLights(); }
                    catch (Exception e) { Log.Warn("casino lights: " + e.Message); }
                    finally { Monitor.Exit(casinoLightsGate); }
                }, null, 1000, Casino.LightStep);
        }

        protected override void OnConnect(Conn c)
        {
            var s = new Session { Conn = c, Gid = (uint)Interlocked.Increment(ref nextGid) };
            lock (sessions) sessions[c] = s;
            c.Send(Hello.Build(s.Gid));
        }

        protected override void OnDisconnect(Conn c)
        {
            Session s;
            lock (sessions) sessions.TryGetValue(c, out s);
            if (s == null) return;
            lock (SignInGate(s.Xuid)) EndSession(s);
        }

        readonly Dictionary<string, object> signIns = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// Held while a session of an account ends and while a new one takes the account over (added 2026-12-25), so that the new one always reads what the old
        /// one saved last. Taken before a session's own lock and never by anything else.
        /// </summary>
        object SignInGate(string xuid)
        {
            lock (signIns)
            {
                if (!signIns.TryGetValue(xuid, out var gate)) signIns[xuid] = gate = new object();
                return gate;
            }
        }

        /// <summary>A connection is over, or its player signed in again (inside SignInGate): out of the party and the place, the last save of this copy of the account, and its mission let go.</summary>
        void EndSession(Session s, bool taken = false)
        {
            lock (s)      // not in the middle of one of its packets or a timed reload
            {
                if (s.Ended) return;
                s.Ended = true;
                lock (sessions) { sessions.Remove(s.Conn); if (s.Account != null) leaving.Add(s); }      // still their account's newest copy until its last save below
                try
                {
                    try { LeaveParty(s, false); }
                    finally { s.Lobby?.Leave(s); }
                }
                finally
                {
                    if (s.Account != null)
                        lock (storage.RoomGate(s.Xuid))
                        {
                            try { if (s.Character != null) storage.Save(s.Account); }
                            finally
                            {
                                if (taken) s.Account.Closed = true;      // else whoever stands in their room keeps this copy as its owner, until the account is read again (Lobby.OwnerCameIn)
                                lock (sessions) leaving.Remove(s);
                            }
                        }
                    s.Lobby = null;
                }
                DropUnvisited(s.Instance, s);
                ReleaseHeld(s);
            }
        }

        /// <summary>
        /// A player signs in while an older connection of theirs still stands (their game or line dropped and the server hasn't noticed, or a second game):
        /// it ends first, exactly as if it had just dropped. Before 2026-12-25 it stayed, and its old copy of the account was saved over the new one when it went.
        /// </summary>
        void EndOlderSessions(Session now, string xuid)
        {
            List<Session> older;
            lock (sessions) older = sessions.Values.Where(x => x != now && x.InGame && string.Equals(x.Xuid, xuid, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var old in older)
            {
                Log.Info(old.Conn.Name + " ends: " + (old.Character?.Name ?? xuid) + " signed in again from " + now.Conn.Name);
                EndSession(old, taken: true);
                old.Conn.Close();
            }
        }

        /// <summary>A leader invites the player their cursor is on (100A) or picks from the invite list (101B): the invite goes to that player's game, which shows the party icon.</summary>
        void Invite(Session s, byte[] p, uint target)
        {
            if (s.Character == null) return;
            if (target == Lobby.MagCardGid(s)) { InviteMag(s); return; }      // the mag's own card (mag_evolution.json card)
            if (Lobby.StoryCardNpc(target) is int npc && npc > 0) { InvitePartner(s, npc); return; }      // a story character's (added 2026-12-24)
            Session to;
            lock (sessions) to = sessions.Values.FirstOrDefault(x => x.Gid == target && x.Character != null);
            string why = to == null ? "nobody with that id is here" : to == s ? "that is themselves"
                : s.Party != null && s.Party.Leader != s ? "only the leader can invite" : s.Party != null && Party.Size(s.Party.All()) >= Party.MaxMembers ? "the party is full"
                : to.Party != null && to.Party.Count > 1 ? to.Character.Name + " is already in a party" : null;
            if (why != null)
            {
                s.Conn.Send(PartyAnswered.Build(s.Gid, to?.Gid ?? 0, Party.AnswerBusy, to?.Character?.Name ?? ""));
                Log.Info(s.Character.Name + " can't invite " + target.ToString("X") + ": " + why);
                return;
            }
            to.InvitedBy = s;
            to.Conn.Send(PartyInvited.Build(to.Gid, s.Lid, s.Gid, s.Character.Name));
            Log.Info(s.Character.Name + " invites " + to.Character.Name + " to their party");
        }

        /// <summary>
        /// The mag's partner card picked from the invite list (101B): the mag joins its owner's party as the game's own computer partner, in the slot after
        /// the players' (mag_evolution.json party; added 2026-11-28: 'now we just have to have it working in inviting to the party'). Nobody is asked:
        /// the party list (1005) goes to every member with the mag in it.
        /// </summary>
        void InviteMag(Session s)
        {
            var c = s.Character;
            string mag = Lobby.MagNameOf(s);
            var members = Party.Of(s);
            storage.MagStatusOf(c);      // its form from the mag document (before the room was opened the save's 0 was used: 22:04:10 'form 0')
            storage.PartnerCardsOf(c);   // and whether its card is held
            string why = !Storage.MagFights(c) ? "it isn't a fighting partner (form " + c.MagForm + ")" : s.MagInParty ? "it is already in the party"
                : s.Party != null && s.Party.Leader != s ? "only the leader can invite" : Party.Size(members) >= Party.MaxMembers ? "the party is full" : null;
            if (why != null)
            {
                s.Conn.Send(PartyAnswered.Build(s.Gid, Lobby.MagCardGid(s), Party.AnswerBusy, c.MagName));
                Lobby.Say(s, s.MagInParty ? mag + " is already in your party." : Party.Size(members) >= Party.MaxMembers ? "Your party is full." : mag + " can't join: " + why + ".");
                Log.Info(c.Name + " can't invite their mag " + mag + ": " + why);
                return;
            }
            lock (partyGate)
            {
                s.MagInParty = true;
                Party.SendAll(Party.Of(s));
                if (s.Party != null) storage.SaveParty(s.Party.Id, s.Party.Document("active"));
            }
            Lobby.Say(s, mag + " joined your party.");
            var now = Party.Of(s);
            Log.Info(c.Name + "'s mag " + mag + " joined their party (" + string.Join(", ", now.Select(m => m.Character?.Name).Concat(Party.MagOwners(now).Select(m => Lobby.MagNameOf(m) + " (mag)"))) + ")");
            Melty.Pass("mag-joined-party");
        }

        /// <summary>
        /// A story character's partner card picked from the invite list (added 2026-12-24): they join at once, as the mag does, and fight beside the player in every mission
        /// that isn't a story's (those bring their own people). Two at most (the seats story_partners.json keeps for them), and only while no other player is in the party:
        /// the game of whoever invited them runs them, and nobody else's would show them.
        /// </summary>
        void InvitePartner(Session s, int npc)
        {
            var c = s.Character;
            string name = Generated.StoryPartners.People.FirstOrDefault(x => x.Npc == npc)?.Name ?? "partner " + npc;
            string why = !storage.PartnerCardsOf(c).Any(x => x.Kind == "story" && x.Npc == npc) ? "you don't have their card" : s.Partners.Contains(npc) ? name + " is already in your party."
                : Party.Of(s).Count > 1 ? name + " only joins you when no other players are in your party." : s.Partners.Count >= Generated.StoryPartners.Seats.Length ? "You already have " + s.Partners.Count + " partners with you."
                : Party.Size(Party.Of(s)) >= Party.MaxMembers ? "Your party is full." : null;
            if (why != null)
            {
                s.Conn.Send(PartyAnswered.Build(s.Gid, Lobby.StoryCardGid(npc), Party.AnswerBusy, name));
                Lobby.Say(s, why);
                Log.Info(c.Name + " can't invite " + name + ": " + why);
                return;
            }
            lock (partyGate) { s.Partners.Add(npc); Party.SendAll(Party.Of(s)); }
            Lobby.Say(s, name + " joined your party.");
            Log.Info(c.Name + " invited " + name + " by their partner card (" + s.Partners.Count + " with them)");
            Melty.Pass("story-card-joined");
        }

        /// <summary>The story partners go home; why is told when there were any (added 2026-12-24).</summary>
        static void SendPartnersHome(Session s, string why)
        {
            if (s.Partners.Count == 0) return;
            string who = string.Join(" and ", s.Partners.Select(n => Generated.StoryPartners.People.FirstOrDefault(x => x.Npc == n)?.Name ?? "partner " + n));
            s.Partners.Clear();
            if (s.Character == null) return;
            if (why != null) Lobby.Say(s, who + " left your party: " + why);
            Log.Info(who + " left " + s.Character.Name + "'s party" + (why != null ? ": " + why : ""));
        }

        /// <summary>A story's second half finished: its character's partner card (Sega's cwStoryClearPartnerCard; story_partners.json cards; added 2026-12-24).</summary>
        void GiveStoryCard(Session s, string mission)
        {
            var card = mission == null ? null : Generated.StoryPartners.Cards.FirstOrDefault(x => x.Mission == mission || x.Mission + " Story" == mission);
            if (card == null || s.Character == null || !storage.GiveStoryCard(s.Character, card.Npc)) return;
            string name = Generated.StoryPartners.People.First(x => x.Npc == card.Npc).Name;
            storage.Save(s.Account);
            Lobby.Say(s, "You received " + name + "'s partner card! Invite them from the party menu.");
            Log.Info(s.Character.Name + " received " + name + "'s partner card for " + mission);
            s.Lobby?.SendCardsTo(s);
            Melty.Pass("story-card-given");
        }

        DateTime magMoveLogged = DateTime.MinValue;
        /// <summary>The owner's game moving its mag (the partner it runs): noted in the log now and then, never taken as the owner's step.</summary>
        void MagMoved(Session s, byte[] p)
        {
            if ((DateTime.UtcNow - magMoveLogged).TotalSeconds < 10) return;
            magMoveLogged = DateTime.UtcNow;
            Log.Info(s.Character.Name + "'s game moves another character, " + R.U32(p, 0x2C).ToString("X") + " (" + R.Cmd(p) + "): its partner");
            Melty.Pass("mag-moves");
        }

        /// <summary>The answer to an invite: yes carries the inviter's id back, no and busy don't.</summary>
        void AnswerInvite(Session s, byte[] p)
        {
            var from = s.InvitedBy;
            s.InvitedBy = null;
            if (from == null || s.Character == null) return;
            bool stillHere;
            lock (sessions) stillHere = sessions.ContainsValue(from) && from.Character != null;
            if (!stillHere) return;
            if (PartyAnswer.FromGid(p) != from.Gid || PartyAnswer.Code(p) != Party.AnswerYes)       // the game's own automatic answers leave stack leftovers there
            {
                from.Conn.Send(PartyAnswered.Build(from.Gid, s.Gid, Party.AnswerDeclined, s.Character.Name));
                Log.Info(s.Character.Name + " said no to " + from.Character.Name + "'s party (answer " + PartyAnswer.Code(p) + ")");
                return;
            }
            lock (partyGate) Join(s, from);
        }

        /// <summary>
        /// Every change to a party takes its turn (sixbot 2026-11-10: SIX1 and SIX3 left SIX2's party in the same millisecond, and SIX2 was last told
        /// a party of SIX2 and SIX3, each leave having counted the other still in).
        /// </summary>
        static readonly object partyGate = new object();

        void Join(Session s, Session from)
        {
            var party = from.Party ?? new Party();
            if (from.Party == null) { party.Add(from); from.Party = party; }
            if (party.Leader != from || Party.Size(party.All()) >= Party.MaxMembers)
            {
                from.Conn.Send(PartyAnswered.Build(from.Gid, s.Gid, Party.AnswerBusy, s.Character.Name));
                Log.Info(s.Character.Name + " can't join " + from.Character.Name + "'s party: full or no longer theirs");
                return;
            }
            LeaveParty(s, false);
            SendPartnersHome(s, "other players are with you now."); SendPartnersHome(from, "other players are with you now.");      // before the party is counted and told (added 2026-12-24)
            if (s.MagInParty && Party.Size(party.All()) + 2 > Party.MaxMembers)        // no room for their mag too: it goes home
            {
                s.MagInParty = false;
                s.Lobby?.MagLeft(s);      // off the others' games too (added 2026-12-22)
                Lobby.Say(s, Lobby.MagNameOf(s) + " left the party: there was no room for it.");
                Log.Info(s.Character.Name + "'s mag left the party: no room in " + from.Character.Name + "'s");
            }
            party.Add(s);
            s.Party = party;
            Party.SendAll(party.All());
            storage.SaveParty(party.Id, party.Document("active"));
            Log.Info(s.Character.Name + " joined " + from.Character.Name + "'s party (" + string.Join(", ", party.All().Select(m => m.Character?.Name)) + ")");
            Melty.Pass("party-joined");
        }

        const int PartyEntryBytes = 0x128, PartyListMax = 128, CommentBytes = 0xBC, MemberBytes = 0x48;
        const byte PartyLocked = 2, JoinedOk = 0, JoinRefused = 4;

        static string Text(byte[] utf16) => utf16 == null ? "" : System.Text.Encoding.Unicode.GetString(utf16).Split('\0')[0];
        static byte[] NameField(Session s) { var b = new byte[NameBytes]; W.Utf16(b, 0, s.Character?.Name ?? "", NameBytes); return b; }

        void PartySettingsChanged(Session s, byte[] p)
        {
            s.PartyName = PartySettingsSet.Name(p);
            s.PartyComment = PartySettingsSet.Comment(p);
            Log.Info((s.Character?.Name ?? s.Conn.Name) + " named their party \"" + Text(s.PartyName) + "\"" + (Text(s.PartyComment).Length > 0 ? ", comment \"" + Text(s.PartyComment) + "\"" : ""));
        }

        void PartyStatusChanged(Session s, byte[] p)
        {
            s.PartyStatus = PartyStatusSet.Status(p);
            s.PartySecond = PartyStatusSet.Second(p);
            s.Conn.Send(PartyStatus.Build(s.Gid, s.PartyStatus, s.PartySecond));
            Log.Info((s.Character?.Name ?? s.Conn.Name) + " set their party's join setting to " + s.PartyStatus + (s.PartyStatus == PartyLocked ? " (locked)" : "") + ", second switch " + s.PartySecond);
        }

        /// <summary>
        /// Whose party a player could join from the counter's list: the leaders (or players alone) online, in a place or at a counter, with room, other than their own.
        /// Added 2026-11-26 ('joining party at the same counter when you're not in the party... it should allow you to join the mission and party'): a player at a
        /// counter has no place (GoToCounter clears Lobby), so 0.6.203 and before left them out (log 10:52: 'nobody else can be joined', 1 other online, both at
        /// linear-line); a party holding a mission is listed too, and JoinFromList gives the joiner its mission.
        /// </summary>
        List<Session> JoinableFor(Session s)
        {
            return Lobby.Online().Where(o => o != s && o.Character != null && (o.Lobby != null || o.Counter != null) && (o.Party == null || o.Party.Leader == o) && (o.Party?.Count ?? 1) < Party.MaxMembers
                && !(s.Party != null && s.Party == o.Party)).OrderBy(o => o.Character.Name).Take(PartyListMax).ToList();
        }

        /// <summary>One row of the join list (S2C 1701 / 1702, packets.json party-list): the leader's lid and gid, the party's name, members, join setting, comment, no mission (-1).</summary>
        byte[] PartyEntry(Session leader)
        {
            const int LidAt = 2, GidAt = 4, NameAt = 0x10, MembersAt = 0x54, StatusAt = 0x55, SecondAt = 0x56, CommentAt = 0x5C, MissionAt = 0x120;
            var e = new byte[PartyEntryBytes];
            W.U16(e, LidAt, leader.Lid);
            W.U32(e, GidAt, leader.Gid);
            Buffer.BlockCopy(leader.PartyName ?? NameField(leader), 0, e, NameAt, NameBytes);
            e[MembersAt] = (byte)(leader.Party?.Count ?? 1);
            e[StatusAt] = leader.PartyStatus;
            e[SecondAt] = leader.PartySecond;
            if (leader.PartyComment != null) Buffer.BlockCopy(leader.PartyComment, 0, e, CommentAt, CommentBytes);
            W.U32(e, MissionAt, uint.MaxValue);
            return e;
        }

        /// <summary>
        /// The counter's Join a party (added 2026-11-23: 'when players hit on join party it does not list other partys'): the server used to answer
        /// with an empty list. Now every party a player could join (JoinableFor), from the players online; a locked one shows its lock.
        /// </summary>
        void SendPartyList(Session s)
        {
            var list = JoinableFor(s);
            var entries = new byte[PartyListMax * PartyEntryBytes];
            for (int i = 0; i < list.Count; i++) Buffer.BlockCopy(PartyEntry(list[i]), 0, entries, i * PartyEntryBytes, PartyEntryBytes);
            s.Conn.Send(PartyList.Build(s.Gid, (byte)list.Count, entries));
            Log.Info((s.Character?.Name ?? s.Conn.Name) + " asked the counter's party list: " + (list.Count == 0 ? "nobody else can be joined now (" + Lobby.Online().Count(o => o != s) + " other player(s) online)"
                : string.Join(", ", list.Select(o => Text(o.PartyName ?? NameField(o)) + " (" + (o.Party?.Count ?? 1) + (o.PartyStatus == PartyLocked ? ", locked" : "") + ")"))));
        }

        Session LeaderByGid(uint gid) => Lobby.Online().FirstOrDefault(o => o.Gid == gid);

        /// <summary>A party picked in the list: its members (S2C 170E), then the game asks whether to join.</summary>
        void SendPartyMembers(Session s, uint gid)
        {
            const int LevelAt = 0x40, RaceAt = 0x44, JobAt = 0x45, TypeLevelAt = 0x46, Races = 4, BlockRaceAt = 0x40;
            var leader = LeaderByGid(gid);
            var members = leader == null ? new List<Session>() : Party.Of(leader);
            var b = new byte[Party.MaxMembers * MemberBytes];
            for (int i = 0; i < members.Count && i < Party.MaxMembers; i++)
            {
                var c = members[i].Character;
                if (c == null) continue;
                int at = i * MemberBytes;
                W.Utf16(b, at, c.Name, NameBytes);
                W.U16(b, at + LevelAt, (ushort)BagFile.ShownLevel(c));      // added 2026-12-22: the level in play (at most the cap in use)
                var block = Convert.FromBase64String(c.Block);
                b[at + RaceAt] = (byte)Math.Min((int)block[BlockRaceAt], Races - 1);
                b[at + JobAt] = (byte)BagFile.JobOf(c);
                W.U16(b, at + TypeLevelAt, (ushort)BagFile.ProgressOf(c).Level);
            }
            s.Conn.Send(PartyMembers.Build(s.Gid, b, (byte)members.Count, leader == null ? (byte)0 : (byte)1));
            Log.Info((s.Character?.Name ?? s.Conn.Name) + " looked at " + (leader == null ? "a party that's gone" : leader.Character.Name + "'s party (" + string.Join(", ", members.Select(m => m.Character?.Name)) + ")"));
        }

        /// <summary>
        /// Yes on 'join this party?': joins as an invite's Yes does (Join), unless the party is gone, full or locked (S2C 1702 result 4). When the party holds a
        /// mission (its leader at the counter with it, or already inside), the joiner at the counter is given it as a member reaching the counter is
        /// (JoinPartyMission): they go in with the leader, or a moment later when the leader is inside.
        /// </summary>
        void JoinFromList(Session s, uint gid)
        {
            var leader = LeaderByGid(gid);
            string why = s.Character == null ? "no character"
                : leader == null || leader.Character == null ? "that party is gone"
                : leader.Party != null && leader.Party.Leader != leader ? "they no longer lead it"
                : (leader.Party?.Count ?? 1) >= Party.MaxMembers ? "it is full"
                : leader.PartyStatus == PartyLocked ? "it is locked"
                : s.Party != null && s.Party == leader.Party ? "already in it" : null;
            if (why != null)
            {
                s.Conn.Send(PartyJoinReply.Build(s.Gid, JoinRefused, leader == null ? new byte[PartyEntryBytes] : PartyEntry(leader)));
                Log.Info((s.Character?.Name ?? s.Conn.Name) + " can't join " + (leader?.Character?.Name ?? "a party") + " from the counter's list: " + why);
                return;
            }
            lock (partyGate) Join(s, leader);
            bool joined = s.Party != null && s.Party == leader.Party;
            s.Conn.Send(PartyJoinReply.Build(s.Gid, joined ? JoinedOk : JoinRefused, PartyEntry(leader)));
            var withMission = joined && s.Counter != null ? LeaderInMission(s) : null;
            if (withMission != null) JoinPartyMission(s, withMission);
        }

        /// <summary>Out of their party (the menu, or logging off): the rest are told who is left, and a party of one is no party. The player is told they lead their own again.</summary>
        void LeaveParty(Session s, bool tell = true)
        {
            Party party;
            if (tell) SendPartnersHome(s, null);      // leaving the party from the menu sends them home, as the mag (added 2026-12-24)
            if (tell && s.MagInParty)       // leaving the party from the menu sends the mag home too
            {
                s.MagInParty = false;
                s.Lobby?.MagLeft(s);      // off the others' games too (added 2026-12-22)
                if (s.Character != null) Log.Info(s.Character.Name + "'s mag " + Lobby.MagNameOf(s) + " left the party");
            }
            lock (partyGate)
            {
                party = s.Party;
                s.Party = null;
                if (party != null)
                {
                    party.Remove(s);
                    var rest = party.All();
                    if (rest.Count == 1) rest[0].Party = null;
                    Party.SendAll(rest);
                    storage.SaveParty(party.Id, party.Document(rest.Count > 1 ? "active" : "disbanded"));
                    if (s.Character != null) Log.Info(s.Character.Name + " left the party" + (rest.Count > 0 ? " of " + string.Join(", ", rest.Select(m => m.Character?.Name)) : ""));
                }
                if (tell && s.Character != null) Party.SendAll(new List<Session> { s });
            }
            if (tell && party != null && s.Mission != null) BackToCounter(s);
        }

        /// <summary>
        /// Out of the party during its mission (added 2026-11-10: "it should kick them back to mission counter so that way they can always go back"):
        /// at the counter the mission just stops being theirs; inside it they go to the counter's door in the city, as the starting door takes them,
        /// and the rest carry on. The mission's row is closed only when nobody is left in it.
        /// </summary>
        void BackToCounter(Session s)
        {
            var c = s.Character;
            if (c == null || s.Mission == null) return;
            string title = s.Mission.Title;
            if (s.Counter != null || s.Lobby == null || s.Lobby.Map.Kind != ZoneFiles.MissionKind)
            {
                Log.Info(c.Name + " left the party before going in: " + title + " is no longer theirs");
                DropUnvisited(s.Instance, s);
                s.Mission = null;
                s.Instance = "";
                return;
            }
            if (LastIn(s)) storage.FinishMissionInstance(s.Mission.City, s.Instance, "abandoned");
            s.Mission = null;
            s.Instance = "";
            s.Conn.Send(PartyEvent.Build(s.Gid, 11, 0));
            var door = s.Door ?? Zones.Doors[0];
            c.Spots[door.Place] = new Spot { X = door.BackX, Y = door.BackY, Z = door.BackZ, Dir = door.BackDir };
            var to = Zones.Maps.First(m => m.Id == door.Place);
            Log.Info(c.Name + " left the party inside " + title + ": back to the counter door in " + to.Name);
            Travel(s, to);
            Melty.Pass("left-party-in-mission");
        }

        /// <summary>Nobody else is in this player's copy of the mission.</summary>
        bool LastIn(Session s)
        {
            lock (sessions) return !sessions.Values.Any(x => x != s && x.Mission != null && x.Instance == s.Instance);
        }

        protected override void OnPacket(Conn c, byte[] p)
        {
            Session s;
            lock (sessions) if (!sessions.TryGetValue(c, out s)) return;
            string cmd = R.Cmd(p);
            if (handlers.TryGetValue(cmd, out var h)) lock (s) { if (!s.Ended) h(s, p); }      // one packet of a player at a time, and not during a timed bag reload (ReloadLater)
            else Log.Info(c.Name + " unhandled " + cmd + " (" + p.Length + " bytes)");
        }

        readonly Casino casino;
        Timer casinoClock, casinoLights;
        readonly object casinoLightsGate = new object();

        /// <summary>A script's question to the server (0D04, q.work.partyworknum_get / _set; added 2026-12-23 for the casino): the answer is the number the script goes on with.</summary>
        void WorkNumber(Session s, byte[] p)
        {
            const byte PartyNumber = 3;
            if (WorkNumberAsk.Kind(p) != PartyNumber) { Log.Info(s.Conn.Name + " unhandled 0D04 kind " + WorkNumberAsk.Kind(p)); return; }
            int answer;
            try { answer = casino.Answer(s, WorkNumberAsk.Op(p), WorkNumberAsk.Id(p), (int)WorkNumberAsk.Value(p), (code, name) => s.Lobby.GivePrize(s, code, name)); }
            catch (Exception e) { Log.Warn(s.Character?.Name + "'s casino question " + WorkNumberAsk.Id(p) + " failed: " + e.Message); answer = -1; }
            s.Conn.Send(WorkNumberAnswer.Build(s.Lid, s.Gid, WorkNumberAsk.Name(p), WorkNumberAsk.Kind(p), WorkNumberAsk.Op(p), WorkNumberAsk.Spare(p), WorkNumberAsk.Id(p), WorkNumberAsk.Spare2(p), (uint)answer));
        }

        void Login(Session s, byte[] p)
        {
            // The beta logs in with "X" + its Xbox ID (format string at 8200CFC0); find it in the packet.
            string id = FindAscii(p, 'X', 17);
            s.Xuid = id.Length == 17 ? id.Substring(1) : "unknown-" + s.Gid;
            if (Storage.IsSim(s.Xuid)) { s.Conn.Quiet = true; Log.QuietHere = true; }
            s.Account = storage.LoadAccount(s.Xuid);
            s.AuthKey = (uint)new Random().Next();
            lock (authed) authed[s.AuthKey] = s.Xuid;
            Log.Info(s.Conn.Name + " login as " + s.Xuid);
            s.Conn.Send(AuthResult.Build(s.Gid, s.Gid, s.AuthKey, 0));
            Melty.Pass("client-logged-in");
        }

        void SendMotd(Session s)
        {
            string text = settings.Motd.Replace("\r", "");
            s.Conn.Send(Motd.Build((ushort)(text.Length + 1), text));
        }

        void Forward(Session s)
        {
            var at = ReachedAt?.Invoke(s.Conn.Remote.Address.ToString()) ?? s.Conn.Local.Address;      // over the internet not this PC's own address at home (added 2026-12-25)
            Log.Info(s.Conn.Name + " forwarded to the game server port " + settings.GamePort + (at.Equals(s.Conn.Local.Address) ? "" : " at the address it came by"));
            s.Conn.Send(ForwardToGame.Build(s.Gid, at.GetAddressBytes(), (ushort)settings.GamePort));
        }

        /// <summary>The address a player's PC reaches this server at (XeniaApiServer.ReachedAt); null: this PC's own.</summary>
        public Func<string, System.Net.IPAddress> ReachedAt;

        /// <summary>First message on the game port: the key handed out at login names the account.</summary>
        void GameAuth(Session s, byte[] p)
        {
            string signing;
            lock (authed) authed.TryGetValue(KeyAuthRequest.AuthKey(p), out signing);
            if (signing == null || s.InGame) { GameAuthNow(s, p); return; }
            lock (SignInGate(signing)) { EndOlderSessions(s, signing); GameAuthNow(s, p); }
        }

        void GameAuthNow(Session s, byte[] p)
        {
            string xuid;
            uint key = KeyAuthRequest.AuthKey(p);
            lock (authed) authed.TryGetValue(key, out xuid);
            if (xuid == null)
            {
                Log.Warn(s.Conn.Name + " unknown login key " + key.ToString("X8"));
                s.Conn.Send(AuthResult.Build(s.Gid, 0, 0, 1));
                return;
            }
            bool sim = IsSim(xuid);
            if (sim ? SimsOnline() >= PsuServer.Generated.Systems.MostSims : PlayersOnline() >= settings.MaxPlayers)
            {
                Log.Info(s.Conn.Name + " turned away: the lobby is full (" + (sim ? PsuServer.Generated.Systems.MostSims + " simulated players" : settings.MaxPlayers + " players") + ")");
                s.Conn.Send(AuthResult.Build(s.Gid, 0, 0, 1));
                return;
            }
            s.Xuid = xuid;
            if (sim && !s.Conn.Quiet)
            {
                Log.Info(s.Conn.Name + " is a simulated player (" + xuid + "): its messages stay out of this log, the launcher's sim-players.log has what it does");
                s.Conn.Quiet = true;
                Log.QuietHere = true;
            }
            storage.PlayingFrom(xuid, s.Conn.Remote.Address.ToString());
            lock (storage.RoomGate(xuid)) { s.Account = storage.LoadAccount(xuid, playing: true); Lobby.OwnerCameIn(storage, s.Account); s.InGame = true; }      // whoever stands in their room now gets this account as its owner (added 2026-12-25)
            s.Gid = KeyAuthRequest.AuthGid(p);
            string signedIn = sim ? null : GamertagFrom?.Invoke(s.Conn.Remote.Address.ToString());      // the Xbox Live name this address signed in with (the Player Account Manager lists it)
            s.Account.Gamertag = !string.IsNullOrEmpty(signedIn) ? signedIn : s.Account.Gamertag.Length > 0 ? s.Account.Gamertag : xuid;
            Log.Info(s.Conn.Name + " on the game server as " + xuid);
            Melty.Pass("reached-game-server");
            s.Conn.Send(AccountFlags.Build(s.Gid, s.Gid));
        }

        void SendCharacterList(Session s)
        {
            var slots = new byte[SlotSize * 4];
            if (s.Account != null)
            {
                foreach (var c in s.Account.Characters)
                {
                    if (c.Slot < 0 || c.Slot > 3 || c.Block.Length == 0) continue;
                    int at = c.Slot * SlotSize;
                    slots[at + 1] = 1;
                    W.Bytes(slots, at + BlockOffset, BagFile.CharBlock(c), CharacterCreate.CharacterSize);
                    var lastPlace = LastField(c);
                    if (lastPlace != null)
                        W.Utf16(slots, at + LastPlaceOffset, lastPlace.Name, NameBytes);
                }
            }
            Log.Info(s.Conn.Name + " character list: " + (s.Account?.Characters.Count ?? 0) + " character(s)");
            s.Conn.Send(CharacterList.Build(s.Gid, s.Gid, slots));
            Melty.Pass("character-screen");
        }

        static Zones.Map LastField(Character c)
        {
            var id = c.LastFieldMap != "" ? c.LastFieldMap : c.Map;
            return Zones.Maps.FirstOrDefault(m => m.Id == id
                && m.Kind != RoomKind && m.Kind != ZoneFiles.MissionKind);
        }

        void CreateCharacter(Session s, byte[] p)
        {
            if (s.Account == null) return;
            int slot = (int)CharacterCreate.Slot(p);
            if (slot < 0 || slot > 3) return;
            var block = CharacterCreate.Character(p);
            string name = R.Utf16(block, 0, NameBytes);
            if (block[BagFile.JobAt] == NewClassRow.Job) block[BagFile.JobAt] = 0;      // no menu makes a character of Clad 6's own type (added 2026-12-26)
            s.Account.Characters.RemoveAll(c => c.Slot == slot);
            var c = new Character { Slot = slot, Name = name, Block = Convert.ToBase64String(block), MagKey = Storage.NewMagKey(s.Xuid, slot) };
            var chosen = Zones.ClassPicks.FirstOrDefault(p0 => p0.FirstPick && p0.Job == block[BagFile.JobAt]);      // the creation menu's class row (game_patch class-*) sets the job byte
            var given = chosen != null ? BagFile.PickClass(c, storage.ClassStart(chosen)) : null;
            if (chosen == null && Zones.ClassPicks.Length > 0)
            {
                c.ClassPending = true;          // no class from the menu: the Type Counter's door in Your Room is the way to pick one
                var typeDoor = Zones.Doors.FirstOrDefault(d => d.Only == "new-character");
                if (typeDoor != null) c.Map = typeDoor.Place;
            }
            s.Account.Characters.Add(c);
            storage.Save(s.Account);
            Log.Info(s.Conn.Name + " created character \"" + name + "\" in slot " + slot + ", job " + block[BagFile.JobAt] + (chosen != null ? " (" + chosen.Name + ": " + string.Join(", ", given) + ")" : "") + (storage.UsingMongo ? " (saved to MongoDB)" : ""));
            if (chosen != null) Melty.Pass("class-picked");
            Melty.Pass("character-created");
        }

        void SaveOptions(Session s, byte[] p)
        {
            var c = s.Account?.InSlot(s.Slot);
            if (c == null) return;
            c.Options = Convert.ToBase64String(R.Bytes(p, 0x2C, p.Length - 0x2C));
            storage.Save(s.Account);
        }

        void SelectCharacter(Session s, byte[] p)
        {
            int slot = (int)CharacterSelect.Slot(p);
            var c = s.Account?.InSlot(slot);
            if (c == null)
            {
                Log.Warn(s.Conn.Name + " selected empty slot " + slot);
                return;
            }
            s.Slot = slot;
            s.Character = c;
            s.BagHeld = false;
            s.BagStale = false;
            foreach (var bad in BagFile.Check(c)) Log.Warn(s.Conn.Name + " inventory check took away " + bad + " from " + c.Name);
            var refused = BagFile.HeldButRefused(c);       // added 2026-12-22: weapons the class rules in use (weapon_ranks.json class_rules) no longer allow stay in hand
            if (refused.Count > 0)
            {
                string names = string.Join(", ", refused.Select(i => i.Name));
                Log.Info(c.Name + " holds weapons the " + Zones.ClassRules + " class rules don't allow its type, left in hand: " + names);
                s.Notice = "Kept in hand; your type can't re-equip: " + names;      // a chat line holds 80 characters
            }
            var untangled = BagFile.Untangle(c);        // ids another player online holds (shared starter ids broke items in party play)
            if (untangled.Count > 0)
            {
                Log.Info(c.Name + "'s items shared ids with other players online, now their own: " + string.Join(", ", untangled));
                storage.Save(s.Account);
                Melty.Pass("item-ids-untangled");
            }
            var back = BagFile.Restore(c, s.Xuid, () => (uint)BagFile.NewId(c));
            if (back.Count > 0)
            {
                Log.Info(c.Name + " was given back " + string.Join(", ", back));
                s.Notice = "Given back after a server fault: " + string.Join(", ", back) + ".";
                storage.Save(s.Account);
            }
            var starter = BagFile.FillPalette(c);
            if (starter != null)
            {
                Log.Info(c.Name + "'s palette filled in: " + starter);
                storage.Save(s.Account);
            }
            if (!c.Items.Any(i => i.Equipped != 0 && i.Type == BagFile.WeaponType) && BagFile.HoldPaletteRow(c) >= 0)
            {
                Log.Info(c.Name + " had no weapon in hand; given the palette's: " + string.Join(" + ", c.Items.Where(i => i.Equipped != 0 && i.Type == BagFile.WeaponType).Select(i => i.Name)));
                storage.Save(s.Account);
            }
            // 020B byte 49 is the native character-select "back to previous field" choice.
            // A mission or a removed map is never resumed; the Colony is the safe fallback.
            var previous = p.Length == CharacterSelect.Size && p[49] != 0;
            var saved = LastField(c);
            s.RoomOwner = null;
            s.Going = previous ? (saved ?? ColonyMap) : RoomOf(c);      // which of its rooms is worked out again on entering
            if (!previous) c.Spots.Remove(s.Going.Id);
            c.Map = "";
            TypeFor(s, s.Going, true);
            Log.Info(s.Conn.Name + " selected \"" + c.Name + "\" (slot " + slot + ")");
            SendCharacter(s);
        }

        List<Session> Everyone() { lock (sessions) return sessions.Values.ToList(); }

        /// <summary>The Xbox Live name an address signed in with (XeniaApiServer), set by ServerHost.</summary>
        public Func<string, string> GamertagFrom;

        /// <summary>Is this account in the game now (the Player Account Manager doesn't delete from it then).</summary>
        public bool Playing(string xuid)
        {
            lock (sessions) return sessions.Values.Any(x => string.Equals(x.Xuid, xuid, StringComparison.OrdinalIgnoreCase) && x.Account != null);
        }

        /// <summary>psu/bag-check: a Game Launcher's list of the item ids its game holds; the real player playing from that address gets back what their game dropped.</summary>
        public int BagCheck(string body, string remote)
        {
            var ids = new List<long>();
            foreach (var word in (body ?? "").Split(new[] { ' ', (char)10, (char)13 }, StringSplitOptions.RemoveEmptyEntries))
                if (long.TryParse(word, System.Globalization.NumberStyles.HexNumber, null, out long id)) ids.Add(id);
            if (ids.Count == 0) return 0;
            Session s;
            lock (sessions) s = sessions.Values.FirstOrDefault(x => x.Character != null && x.Lobby != null && !Storage.IsSim(x.Xuid) && x.Conn.Remote.Address.ToString() == remote);
            if (s == null) return 0;
            lock (s) return s.Character != null && s.Lobby != null ? s.Lobby.PutBack(s, ids) : 0;      // with the player's own messages, never beside them
        }

        public bool HasPlayerFrom(string ip)
        {
            lock (lobbies) return lobbies.Values.Any(l => l.HasPlayerFrom(ip));
        }

        /// <summary>
        /// The copy of a place a character goes to: the one shared copy, or their own room. A simulated player (who) goes to the first copy of a city place
        /// with fewer than Systems.SimsPerCopy simulated players in it, "<place>#2" and on after the first (added 2026-11-16: up to 1,000 of them, and see them):
        /// real players always share the first copy, so the place they're in never holds more than that many simulated players.
        /// </summary>
        Lobby CopyOf(Zones.Map map, Character c, string instance = "", Counters.Mission mission = null, Session who = null)
        {
            string key = map.Kind == RoomKind ? map.Id + ":" + c.RoomId : map.Kind == ZoneFiles.MissionKind ? map.Id + ":" + instance : map.Id;
            Lobby l;
            lock (lobbies)
            {
                if (who != null && IsSim(who.Xuid) && map.Kind != RoomKind && map.Kind != ZoneFiles.MissionKind)
                    for (int copy = 1; ; copy++)
                    {
                        string k = copy == 1 ? map.Id : map.Id + "#" + copy;
                        if (!lobbies.TryGetValue(k, out l) || l.Players.Count(p => IsSim(p.Xuid) && p != who) < PsuServer.Generated.Systems.SimsPerCopy) { key = k; break; }
                    }
                if (lobbies.TryGetValue(key, out l)) return l;
            }
            // A new copy is built (its files, its music and drops from MongoDB) without holding lobbies, so everyone else's trips don't wait on it
            // (creator 2026-11-16: bottlenecks with a crowd; each simulated player's missions are copies of their own). Two built at once: the first one kept.
            int music = map.Kind == ZoneFiles.MissionKind && mission != null ? storage.MissionMusic(mission, map) : -1;      // the mission's music in MongoDB, if it says one
            if (map.Kind == ZoneFiles.MissionKind) map = MissionLayouts.Pick(map, instance, mission?.Rank);      // this run's layout of the block (added 2026-12-23)
            var fresh = new Lobby(map, storage, music) { Command = ChatCommand, Debug = settings.DebugOverlay };
            var loot = map.Kind == ZoneFiles.MissionKind && mission != null ? storage.MissionLoot(mission.City, mission.Id) : null;
            lock (lobbies)
            {
                if (lobbies.TryGetValue(key, out l)) return l;
                lobbies[key] = l = fresh;
                if (map.Kind == ZoneFiles.MissionKind)
                {
                    var block = BlocksOf(instance).FirstOrDefault(x => x != l);
                    if (block != null) l.Started = block.Started;
                    l.Drops = block != null ? block.Drops : loot ?? l.Drops;     // one run, one set of rates
                    l.Emptied = () => CloseInstance(instance);
                    l.Mission = () => { lock (lobbies) return BlocksOf(instance).SelectMany(x => x.Players).ToList(); };
                    l.Blocks = () => { lock (lobbies) return BlocksOf(instance); };
                }
                return l;
            }
        }

        /// <summary>
        /// Every block of a mission is built when its leader starts it at the counter (packets.json zone-start blocks_at_start, added 2026-11-27:
        /// 'when the leader does not enter block 2 or 3 as the first player it causes a palette weapon issue'), instead of when the first player walks in.
        /// </summary>
        void BuildBlocks(Session s, Counters.Mission m)
        {
            var maps = ZoneFiles.MapsOf(m.Quest);
            foreach (var map in maps) CopyOf(map, s.Character, s.Instance, m);
            Log.Info(s.Character.Name + " started " + m.Title + ": all " + maps.Count + " block(s) built");
        }

        /// <summary>A mission nobody went into (the leader left the counter, started another, or left the game): its built blocks go, so they don't stay in memory.</summary>
        void DropUnvisited(string instance, Session leaving)
        {
            if (string.IsNullOrEmpty(instance)) return;
            lock (sessions) if (sessions.Values.Any(x => x != leaving && x.Instance == instance)) return;
            lock (lobbies)
            {
                var blocks = lobbies.Where(x => x.Value.Map.Kind == ZoneFiles.MissionKind && x.Key.EndsWith(":" + instance)).ToList();
                if (blocks.Count == 0 || blocks.Any(x => x.Value.Count > 0)) return;
                foreach (var b in blocks) lobbies.Remove(b.Key);
            }
            MissionLayouts.Forget(instance);
        }

        /// <summary>The copies of a mission's blocks one started instance has reached.</summary>
        List<Lobby> BlocksOf(string instance)
        {
            return lobbies.Where(x => x.Value.Map.Kind == ZoneFiles.MissionKind && x.Key.EndsWith(":" + instance)).Select(x => x.Value).ToList();
        }

        /// <summary>Everyone has left a mission: its copy of the level and its database row are removed, which saves on resources.</summary>
        void CloseInstance(string instance)
        {
            lock (sessions) if (sessions.Values.Any(x => x.Held?.Instance == instance)) return;      // a downed player's, kept for them (0.6.248)
            lock (lobbies)
            {
                if (BlocksOf(instance).Any(x => x.Count > 0)) return;
                foreach (var key in lobbies.Where(x => x.Value.Map.Kind == ZoneFiles.MissionKind && x.Key.EndsWith(":" + instance)).Select(x => x.Key).ToList()) lobbies.Remove(key);
            }
            foreach (var city in Counters.Rows.Select(r => r.City).Distinct()) storage.DeleteMissionInstance(city, instance);     // its row is under its counter's city
            MissionLayouts.Forget(instance);
            lock (backs) backs.Remove(instance);
            lock (clad6Runs) clad6Runs.Remove(instance);
            Log.Info("instance " + instance + " cleaned up");
        }

        Lobby Colony() { return CopyOf(ColonyMap, null); }
        int PlayersOnline() { lock (lobbies) return lobbies.Values.Sum(l => l.Players.Count(p => !IsSim(p.Xuid))); }
        int SimsOnline() { lock (lobbies) return lobbies.Values.Sum(l => l.Players.Count(p => IsSim(p.Xuid))); }
        /// <summary>The launcher's simulated players log in with this prefix (sheets/sim_players.json xuid).</summary>
        static bool IsSim(string xuid) => Storage.IsSim(xuid);
        static Zones.Map ColonyMap { get { return Zones.Maps.First(m => m.Kind != RoomKind); } }
        static Zones.Map RoomMap { get { return Zones.Maps.First(m => m.Kind == RoomKind); } }
        /// <summary>
        /// A character's room as it is now (added 2026-12-25): the beta's room; after the room upgrade ticket the AOTI room, and while their shop is open the
        /// same with the shop in front. The AOTI maps are the add-on's: where the host doesn't have them, or this player's game never finished loading one
        /// (who: Character.RoomLoads), it is the beta's own pair of the same rooms (maps 100 and 200), so nobody is kept out of the game by a missing map.
        /// </summary>
        internal static Zones.Map RoomOf(Character owner, Character who = null)
        {
            if (owner == null || !owner.RoomAoti) return RoomMap;
            Zones.Map aoti = (who ?? owner).RoomLoads < Lobby.RoomTries ? RoomNamed(owner.RoomShop ? Lobby.AotiShopId : Lobby.AotiRoomId) : null;
            return aoti ?? (owner.RoomShop ? RoomNamed(Lobby.ShopRoomId) : null) ?? RoomMap;
        }
        internal static bool HasAotiRooms => RoomNamed(Lobby.AotiRoomId) != null && RoomNamed(Lobby.AotiShopId) != null;
        static Zones.Map RoomNamed(string id) => Zones.Maps.FirstOrDefault(m => m.Id == id && CustomModelMaps.HasRow(m.File, Lobby.ExitRow));
        /// <summary>The copy of a place this player goes to; a room: its owner's (added 2026-12-25).</summary>
        Lobby CopyFor(Session s, Zones.Map map) => CopyOf(map, map.Kind == RoomKind ? s.RoomOwner ?? s.Character : s.Character, who: s);
        static Zones.Map Clad6Map { get { return Zones.Maps.FirstOrDefault(m => m.Id == Clad6Id && ImportedMissions.MapInGame(m.File)); } }      // only when its map copy is in the game, as SendFloors checks (added 2026-12-22)
        static Zones.Map TerminalMap { get { return Zones.Maps.FirstOrDefault(m => m.Id == TerminalId); } }

        /// <summary>The game finished reading the character: put them where they were, or where they chose to go.</summary>
        void EnterLobby(Session s)
        {
            if (s.Character == null) return;
            s.Character.RoomId = storage.RoomIdFor(s.Xuid, s.Slot, s.Character.RoomId);      // theirs alone (RoomVisits.cs)
            if (s.RoomOwner != null) s.RoomOwner = storage.RoomHostOf(Lobby.RoomGid(s.RoomOwner)).Owner ?? s.RoomOwner;      // the owner may have come into the game on the way here (added 2026-12-25)
            var map = s.Going ?? Zones.Maps.FirstOrDefault(m => m.Id == s.Character.Map && m.Kind != ZoneFiles.MissionKind) ?? ColonyMap;
            s.Going = null;
            if (map.Kind == RoomKind) map = RoomOf(s.RoomOwner ?? s.Character, s.Character); else s.RoomOwner = null;      // the room as it is now: bought up or not (added 2026-12-25)
            s.Lobby = CopyFor(s, map);
            s.Lobby.Enter(s);
            Melty.Pass(map.Kind == RoomKind ? "entered-room" : "entered-lobby");
        }

        /// <summary>
        /// The list a cube shows: from a room, the Colony and Clad 6; from a lobby, Your Room and Clad 6; from Clad 6, Your Room and the Colony
        /// (Clad 6 added 2026-12-20); every list ends with the Transfer Terminal, where the imported missions' counters stand (added 2026-12-21).
        /// </summary>
        void SendPlaces(Session s, byte[] p)
        {
            if (s.Lobby == null) return;
            if (LiftHere(s, p) != null) { SendFloors(s); return; }      // a lift button: the other floors (added 2026-12-21)
            var entries = new List<byte[]>();
            var clad6 = Clad6Map;
            if (s.Lobby.Map.Kind == RoomKind)
            {
                entries.Add(LobbyEntry(ColonyUni, ColonyMap));
                if (clad6 != null) entries.Add(LobbyEntry(Clad6Uni, clad6));      // Your Room's door lists Clad 6 too (added 2026-12-20)
            }
            else
            {
                var room = new byte[UniEntrySize];
                W.U32(room, 0, RoomUni);
                W.Utf16(room, UniNameOff, RoomMap.Menu, UniNameBytes);
                entries.Add(room);
                if (clad6 != null && s.Lobby.Map.Id != Clad6Id) entries.Add(LobbyEntry(Clad6Uni, clad6));
                if (clad6 != null && s.Lobby.Map.Id == Clad6Id) entries.Add(LobbyEntry(ColonyUni, ColonyMap));
            }
            var terminal = TerminalMap;
            if (terminal != null && s.Lobby.Map.Id != TerminalId) entries.Add(LobbyEntry(TerminalUni, terminal));      // every door list: the Transfer Terminal (added 2026-12-21)
            s.Conn.Send(UniList.Build((uint)entries.Count, entries.SelectMany(e => e).ToArray()));
        }

        /// <summary>
        /// The lift stop in this player's place when the cube they used is a lift button (lifts.json): the game sends the cube's entry at +44 of 021D;
        /// a short request, or another entry, counts too when the player stands within 40 of the place's button. Added 2026-12-21.
        /// </summary>
        Zones.Lift LiftHere(Session s, byte[] p)
        {
            var lift = Zones.Lifts.FirstOrDefault(l => l.Place == s.Lobby.Map.Id);
            if (lift == null) return null;
            if (p != null && p.Length >= 48 && R.U32(p, 44) == Zones.LiftEntry) return lift;
            var c = s.Character;
            return c != null && (c.X - lift.X) * (c.X - lift.X) + (c.Z - lift.Z) * (c.Z - lift.Z) < 40 * 40 ? lift : null;
        }

        /// <summary>A lift button's list: every other stop of its network in lifts.json (the Colony's floors, or a city's full-game rooms with its hub),
        /// in row order, each with how many are there; a stop whose map is not in the game's DATA is left out (the add-on's, before the DLC Importer ran).
        /// Added 2026-12-21.</summary>
        void SendFloors(Session s)
        {
            var entries = new List<byte[]>();
            var here = Zones.Lifts.FirstOrDefault(l => l.Place == s.Lobby.Map.Id);
            foreach (var l in Zones.Lifts.Where(l => l.Place != s.Lobby.Map.Id && l.Network == here?.Network))
            {
                var map = Zones.Maps.FirstOrDefault(m => m.Id == l.Place);
                if (map == null || !ImportedMissions.MapInGame(map.File)) continue;
                var e = LobbyEntry(l.Uni, map);
                Array.Clear(e, UniNameOff, UniNameBytes);
                W.Utf16(e, UniNameOff, l.Menu, UniNameBytes);
                entries.Add(e);
            }
            Log.Info(s.Conn.Name + " lift in " + s.Lobby.Map.Name + ": " + entries.Count + " floors");
            s.Conn.Send(UniList.Build((uint)entries.Count, entries.SelectMany(e => e).ToArray()));
        }

        /// <summary>One lobby in the cube's list: its number, how many are there, and its menu name.</summary>
        byte[] LobbyEntry(uint uni, Zones.Map map)
        {
            var entry = new byte[UniEntrySize];
            int people = CopyOf(map, null).Count;
            W.U32(entry, 0, uni);
            W.U16(entry, 4, (ushort)people);
            W.U16(entry, 6, UniStyleList);
            W.Utf16(entry, UniNameOff, map.Menu, UniNameBytes);
            W.Utf16(entry, UniNameOff + UniNameBytes, people.ToString().PadLeft(5), UniEntrySize - UniNameOff - UniNameBytes);
            return entry;
        }

        /// <summary>A choice from the list: the game clears its party, gets the character again, and answers 021C when ready to go there.</summary>
        void ChangePlace(Session s, uint uni)
        {
            if (uni == 0 || s.Lobby == null || s.Character == null) return;
            var floor = Zones.Lifts.FirstOrDefault(l => l.Uni == uni);
            var floorMap = floor != null ? Zones.Maps.FirstOrDefault(m => m.Id == floor.Place) : null;
            if (floorMap != null)      // a lift floor: arrive at its stop (added 2026-12-21)
            {
                s.Character.Spots[floor.Place] = new Spot { X = floor.ArriveX, Y = floor.ArriveY, Z = floor.ArriveZ, Dir = floor.ArriveDir };
                Travel(s, floorMap);
                return;
            }
            if (uni == Clad6Uni && Clad6Map != null) { s.Character.Spots.Remove(Clad6Id); Travel(s, Clad6Map); return; }
            if (uni == TerminalUni && TerminalMap != null) { s.Character.Spots.Remove(TerminalId); Travel(s, TerminalMap); return; }      // at its own arrival point (added 2026-12-21)      // always at Clad 6's own arrival point (added 2026-12-20)
            Travel(s, uni == RoomUni ? RoomOf(s.Character) : ColonyMap);
        }

        /// <summary>
        /// The boss gate asks to start its fight (1112); its tick waits until 1113 comes back (handler 82175A28 sets gate+0x170).
        /// 1112 and 1113 share a layout (swap 8220E6A8), so the answer is the question with its command changed, to everyone in the place, as EGS did (the offline server waits for every player's 1112 first; this answers each).
        /// </summary>
        void BossMayStart(Session s, byte[] p)
        {
            Log.Info(s.Conn.Name + " boss 1112 " + BitConverter.ToString(p, 0x2C, Math.Min(p.Length - 0x2C, 96)).Replace("-", ""));
            var c = (byte[])p.Clone();
            c[5] = 0x13;
            W.U16(c, 8, s.Lid);
            W.U32Be(c, 0x0C, 0x00011300);
            W.U32(c, 0x10, s.Gid);
            W.U32Be(c, 0x1C, 0x00011300);
            W.U32(c, 0x20, s.Gid);
            if (s.Lobby == null) { s.Conn.Send(c); return; }
            foreach (var o in s.Lobby.Players)     // not Relay: it writes the sender over +0x2C, where the boss's name is
            {
                var d = (byte[])c.Clone();
                W.U16(d, 8, o.Lid);
                W.U32(d, 0x10, o.Gid);
                W.U32(d, 0x20, o.Gid);
                o.Conn.Send(d);
            }
        }

        /// <summary>The boss fight in each place (BossFight), from the boss's 1105 until the place empties.</summary>
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<Lobby, BossFight> fights = new System.Runtime.CompilerServices.ConditionalWeakTable<Lobby, BossFight>();

        /// <summary>1105: a boss gate has made its boss in this player's game. Every game in the place reports it; the first makes the fight.</summary>
        void BossMade(Session s, byte[] p)
        {
            Log.Info(s.Conn.Name + " boss 1105 " + BitConverter.ToString(p, 0x2C, Math.Min(p.Length - 0x2C, 96)).Replace("-", ""));
            if (s.Lobby == null || p.Length < 0x38) return;
            lock (fights)
            {
                if (fights.TryGetValue(s.Lobby, out var old) && !old.Dead) { old.MadeBy(s.Lid); return; }
                if (old != null) fights.Remove(s.Lobby);
                var f = BossFight.Made(s.Lobby, p);
                if (f != null) { f.MadeBy(s.Lid); fights.Add(s.Lobby, f); }
            }
        }

        BossFight FightFor(Session s, byte[] p, string log)
        {
            if (log != null) Log.Info(s.Conn.Name + " boss " + log + " " + BitConverter.ToString(p, 0x2C, Math.Min(p.Length - 0x2C, 96)).Replace("-", ""));
            if (s.Lobby == null || !fights.TryGetValue(s.Lobby, out var f) || !f.Names(p)) return null;
            return f;
        }

        /// <summary>Remembers the spot, passes it on to everyone else, and sends the player into any exit they walked into.</summary>
        /// <summary>The game reports something done to an object. Only keys matter so far; each one is logged until the rest are worked out.</summary>
        void ObjectHappened(Session s, byte[] p)
        {
            int type = ObjectEvent.Type(p);
            Log.Info(s.Conn.Name + " object event: type " + type + " action " + ObjectEvent.Action(p) + (p.Length >= 0x44 ? " id " + BitConverter.ToString(p, 0x2C, 24).Replace("-", "") : ""));
            if (type == PadObject && ObjectEvent.Action(p) == 0) { TakePad(s); return; }
            if ((type == Lobby.TrapObject || type == Lobby.BurstObject) && s.Lobby != null && s.Lobby.TrapSays(s, type, p)) return;      // a trap sees someone, fires, goes off or is used up (added 2026-12-24)
            if (type == Lobby.CheckpointObject && s.Lobby != null) { s.Lobby.CheckpointSays(s, p); return; }      // a checkpoint lights up (added 2026-12-25)
            if ((type == Lobby.SeedCore || type == Lobby.SeedFlower) && s.Lobby != null) { s.Lobby.SeedSays(s, type, p); return; }      // a SEED core seen through goggles (added 2026-12-25)
            if (type == Lobby.HealPad && s.Lobby != null) { s.Lobby.HealPadSays(s, p); return; }      // a healing pad (added 2026-12-25)
            if (type == Lobby.SeatObject && s.Lobby != null) { s.Lobby.SeatSays(s, p); return; }      // sitting down and standing up (added 2026-12-24)
            if (type == TransporterObject && s.Lobby != null) { s.Lobby.Transporter(s, p); return; }      // the party teleporter (added 2026-12-12)
            if (s.Lobby != null && (ObjectEvent.Action(p) == Lobby.ObjectUsed || ObjectEvent.Action(p) == Lobby.ObjectLeft) && s.Lobby.PlayObjectUsed(s, type, ObjectEvent.Action(p) == Lobby.ObjectLeft, p)) return;      // a block play's own objects (added 2026-12-23)
            if (s.Lobby != null && s.Lobby.PlayObjectSays(s, type, p)) return;      // a key or terminal used up, a spot seen through goggles (added 2026-12-25)
            if (type == 22 && s.Lobby != null && (ObjectEvent.Action(p) == Lobby.TerminalAsks || ObjectEvent.Action(p) == Lobby.TerminalUsed)) { s.Lobby.TerminalSays(s, ObjectEvent.Action(p)); return; }
            if (type != KeyObject || s.Lobby == null) return;
            s.Lobby.TakeNearestKey(s);
        }

        void Moved(Session s, byte[] p, int posAt)
        {
            if (s.Lobby == null) return;
            if (p.Length >= 0x30 && R.U32(p, 0x2C) != s.Gid) { s.Lobby.RelayMag(s, p, posAt); MagMoved(s, p); return; }      // another character's step that this game runs (its partner): never the player's; the others get it as hers (added 2026-12-22)
            if (s.BagDueAt is DateTime due && DateTime.UtcNow >= due)
            {
                s.BagDueAt = null;
                if (s.BagStale && Lobby.SendBag(s)) return;        // the disks are done: one reload, and this step belonged to the old place
            }
            s.Lobby.Moved(s, p, posAt);
            s.Lobby.NearKeys(s);
            s.Lobby.Relay(s, p);
            if (settings.DebugOverlay) WatchSpawns(s);
            var c = s.Character;
            var exit = Zones.Exits.FirstOrDefault(e => e.Place == s.Lobby.Map.Id && c.Y >= e.Low && Square(c.X - e.X) + Square(c.Z - e.Z) < Square(e.Radius));
            if (exit != null) Travel(s, Zones.Maps.First(m => m.Id == exit.To), exit);
        }

        static float Square(float v) { return v * v; }

        /// <summary>debug_overlay: says so when a player crosses a spawn's trigger sphere.</summary>
        void WatchSpawns(Session s)
        {
            var c = s.Character;
            foreach (var spawn in Zones.Spawns.Where(x => x.Place == s.Lobby.Map.Id))
            {
                bool inside = Square(c.X - spawn.X) + Square(c.Y - spawn.Y) + Square(c.Z - spawn.Z) < Square(spawn.Trigger);
                if (inside == s.NearSpawns.Contains(spawn.Id)) continue;
                if (inside) s.NearSpawns.Add(spawn.Id); else s.NearSpawns.Remove(spawn.Id);
                Lobby.Say(s, "[debug] " + (inside ? "in" : "out of") + " spawner " + spawn.Id + " at " + (int)c.X + " " + (int)c.Y + " " + (int)c.Z);
            }
        }

        /// <summary>debug_overlay: every spawn in this place, as a list in the chat box.</summary>
        void ListSpawns(Session s)
        {
            foreach (var spawn in Zones.Spawns.Where(x => x.Place == s.Lobby.Map.Id))
                Lobby.Say(s, "[debug] spawner " + spawn.Id + " " + (int)spawn.X + " " + (int)spawn.Y + " " + (int)spawn.Z + " radius " + (int)spawn.Trigger + " slot " + spawn.Slot + ", " + spawn.Waves.Length + " wave(s)");
            foreach (var box in ZoneFiles.BoxesAt(s.Lobby.Map.Id))
                Lobby.Say(s, "[debug] box " + box.Id + " " + (int)box.X + " " + (int)box.Y + " " + (int)box.Z + " model " + box.Model + " id " + box.Slot);
        }

        /// <summary>Takes a player to a place. Through an exit they arrive at its far end, and the top of the stairs is not kept as a spot to come back to.</summary>
        void Travel(Session s, Zones.Map to, Zones.Exit through = null, Character room = null)
        {
            s.Going = to;
            s.RoomDue = to.Kind == RoomKind && s.Lobby.Map.Kind == RoomKind;
            s.Lobby.Leave(s, noticeMs: through != null ? Zones.ExitLeaveNoticeMs : 0);      // through an exit: the others see the walk finish first (exits.json leave_notice_ms)
            var was = s.RoomOwner;      // changed only now: Leave keeps the spot in somebody else's room apart (added 2026-12-25)
            s.RoomOwner = to.Kind == RoomKind ? room : null;      // whose room (null: their own; added 2026-12-25)
            Lobby.ArriveInRoom(s, to, was);
            if (through != null)
            {
                s.Character.Spots.Remove(through.Place);
                s.Character.Spots[to.Id] = new Spot { X = through.ToX, Y = through.ToY, Z = through.ToZ, Dir = through.ToDir };
            }
            s.Lobby = null;
            TypeFor(s, to, true);
            storage.Save(s.Account);
            Log.Info(s.Conn.Name + " going to " + s.Going.Name);
            s.Conn.Send(UniChange.Build(s.Gid, s.Gid));
            s.BagHeld = false;              // the trip makes a new player with an empty bag
            SendCharacter(s);
        }

        /// <summary>
        /// Go to a room (C2S 1304: +0x2C whose, +0x30 which of their characters, +0x34 the lock's number + 1). The game sends its own room's owner after a
        /// remodeling ticket (S2C 130E kind 0x10 -> 82362D08), and from a visitor's 'Return to your room': the player goes to their own room, as it is now.
        /// Another's room: who it is is worked out by the place (Lobby.RoomHost); not possible: S2C 1326 (added 2026-12-25).
        /// </summary>
        void RoomAsked(Session s, byte[] p)
        {
            if (s.Lobby == null || s.Character == null) return;
            uint gid = PhoneGo.Gid(p);
            if (gid == s.Gid) { Travel(s, RoomOf(s.Character)); return; }
            var host = s.Lobby.RoomHost(s, gid, PhoneGo.Slot(p), PhoneGo.Password(p));
            if (host != null) Travel(s, RoomOf(host, s.Character), room: host == s.Character ? null : host);
        }

        /// <summary>
        /// The same spot again after <paramref name="seconds"/>, for a fresh bag (grind_rates bag_refresh_seconds: during a grind's result animation),
        /// when the player is still in the same place and the bag is still stale; anything that sent the bag meanwhile makes it a no-op.
        /// </summary>
        void ReloadLater(Session s, double seconds)
        {
            var where = s.Lobby;
            System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(seconds)).ContinueWith(_ =>
            {
                try
                {
                    bool here;
                    lock (sessions) here = sessions.ContainsValue(s) && s.Character != null;
                    lock (s)
                        if (here && s.Lobby != null && s.Lobby == where && s.BagHeld && s.BagStale) ReloadHere(s);
                }
                catch (Exception e) { Log.Info(s.Conn.Name + "'s bag reload didn't happen: " + e.Message); }
            });
        }

        /// <summary>The bag changed under a city player whose game already holds it (a disk learned, a refused drop): the same place again, at the same spot. The trip makes a new player, which takes the bag without keeping the old copy.</summary>
        void ReloadHere(Session s)
        {
            var c = s.Character;
            var here = s.Lobby.Map;
            Log.Info(s.Conn.Name + " reloads " + here.Name + " for a fresh bag");
            c.Spots[Lobby.SpotKey(s, here)] = new Spot { X = c.X, Y = c.Y, Z = c.Z, Dir = c.Dir };
            Travel(s, here, room: s.RoomOwner);
        }

        /// <summary>/colony and /room: the same trip as a cube, for a player who can't reach one.</summary>
        bool ChatCommand(Session s, string text)
        {
            if (settings.DebugOverlay && text == "/spawners")
            {
                ListSpawns(s);
                return true;
            }
            if (text == "/aotiroom" && s.Character != null)      // the AOTI room again, for a player whose game couldn't load it before (added 2026-12-25)
            {
                s.Character.RoomLoads = 0;
                Lobby.Say(s, "Your Room uses the AOTI room's map again from your next visit.");
                return true;
            }
            uint uni = text == "/colony" ? ColonyUni : text == "/room" ? RoomUni : 0;
            if (uni == 0) return false;
            if (s.RoomOwner == null && s.Lobby.Map == (uni == RoomUni ? RoomOf(s.Character) : ColonyMap)) return true;
            ChangePlace(s, uni);
            return true;
        }

        /// <summary>A counter door: the game has faded out and waits for the counter's empty place. Everything on it comes after, as it asks.</summary>
        void EnterCounter(Session s, byte[] p)
        {
            if (s.Character == null) return;
            if (CounterEnter.Kind(p) == CounterKindDressing) { GoToDressingRoom(s, CounterEnter.FromEntry(p)); return; }
            int number = (int)CounterEnter.Counter(p);
            var counter = Counters.Rows.FirstOrDefault(c => c.Number == number);
            if (counter == null) { Log.Warn(s.Conn.Name + " no counter " + number); return; }
            // the door by its entry too: the GUARDIANS clerk's hidden doors share counter 20, one a section (guardians_counter.json door)
            int entry = CounterEnter.FromEntry(p);
            var place = s.Lobby?.Map.Id;
            var door = Zones.Doors.FirstOrDefault(d => d.Counter == number && d.Place == place && d.Entry == entry) ?? CounterFiles.DoorOf(number);
            GoToCounter(s, counter, door, TalkScript.SectionOf(door));
        }

        /// <summary>
        /// Takes a player to a counter's place through its door (0811). A GUARDIANS clerk's hidden door (talk_menus.json list:) shows only its section.
        /// </summary>
        void GoToCounter(Session s, Counters.Row counter, Zones.Door door, string section)
        {
            s.Counter = counter;
            s.CounterSection = section;
            s.Door = door;
            s.CameFrom = s.Lobby?.Map ?? Zones.Maps.FirstOrDefault(m => m.Id == s.Character.Map) ?? ColonyMap;
            s.Lobby?.Leave(s);
            s.Lobby = null;
            var c = s.Character;
            if (s.Door != null) { c.X = s.Door.BackX; c.Y = s.Door.BackY; c.Z = s.Door.BackZ; c.Dir = s.Door.BackDir; }
            if (s.Door != null) c.Spots[Lobby.SpotKey(s, s.CameFrom)] = new Spot { X = c.X, Y = c.Y, Z = c.Z, Dir = c.Dir };
            s.Lid = 0;
            // no new bag here: the counter keeps the game's player and its bag (2026-11-10/11 logs: the counter's re-equip came from slot 02 and
            // slot 06, the city's copy and the counter's; 0.6.93 sent it again here and every mission began with a second copy)
            storage.Save(s.Account);
            SendCounterPlace(s);
            Log.Info(s.Conn.Name + " at the counter " + s.Counter.Id + (section != null ? " (" + section + ", from the clerk's menu)" : ""));
            Melty.Pass("entered-counter");
        }

        /// <summary>0811 Kind 2 (82306160) comes from a dressing room (TObjColliDressRoom, sheets/dressing_room.json) with counter 0xFFFFFFFF (added 2026-12-20).</summary>
        const byte CounterKindDressing = 2;
        /// <summary>1A01 events: Put on (823581D8, +0x3C the bag item) and Take off (82358260, +0x38 the clothes kind, +0x3C the bag item).</summary>
        const uint DressPutOn = 6, DressTakeOff = 7;
        /// <summary>The dressing room goes through the counter's own empty place: no list, no missions (added 2026-12-20).</summary>
        static readonly Counters.Row DressingCounter = new Counters.Row { Id = "dressing-room", City = "Clyez City", Name = "Dressing room", Text = "", List = "dressing", Number = -1 };

        /// <summary>
        /// A dressing room: the same empty place (quest 0x7FFFFFFF) as a mission counter. Once it loads, the game opens its clothes
        /// window by itself (TShopControl +0x5C = 6 -> TDressShop 82353F30, mode 1) and lists the bag's clothes (82354C88). Added 2026-12-20.
        /// </summary>
        void GoToDressingRoom(Session s, int entry)
        {
            var place = s.Lobby?.Map.Id;
            var spot = Zones.DressingRooms.FirstOrDefault(d => d.Place == place && d.Entry == entry) ?? Zones.DressingRooms.FirstOrDefault(d => d.Place == place);
            if (spot == null) Log.Warn(s.Conn.Name + " asked for a dressing room in " + (place ?? "no place") + ", where there is none");
            var back = spot == null ? null : new Zones.Door { Id = spot.Id, Place = spot.Place, BackX = spot.BackX, BackY = spot.BackY, BackZ = spot.BackZ, BackDir = spot.BackDir };
            s.Dressed = false;
            GoToCounter(s, DressingCounter, back, null);
        }

        /// <summary>Put on / Take off in the dressing room: the block's pieces change and are saved; the game waits for no answer (82357B40).</summary>
        void DressingRoomAct(Session s, byte[] p, uint ev)
        {
            var c = s.Character;
            if (c == null || s.Counter != DressingCounter) return;
            uint id = ShopTalk.Item(p);
            var item = c.Items.FirstOrDefault(i => (uint)i.Id == id);
            if (!Clothes.IsClothes(item))
            {
                Log.Info(c.Name + " dressing room: event " + ev + ", no clothes " + id.ToString("X8") + " in the bag: " + BitConverter.ToString(p, 0x2C, Math.Min(p.Length - 0x2C, 20)).Replace("-", ""));
                return;
            }
            var block = Convert.FromBase64String(c.Block);
            bool changed = true;
            if (ev == DressPutOn) changed = Clothes.PutOn(c, block, item); else Clothes.TakeOff(c, block, item);
            c.Block = Convert.ToBase64String(block);
            s.Dressed = true;
            storage.Save(s.Account);
            Log.Info(c.Name + (ev == DressPutOn ? " puts on " : " takes off ") + item.Code.ToString("X8") + (changed ? "" : " (no suit row for this character: nothing changed)"));
        }

        /// <summary>The counter's place (no map, quest 0x7FFFFFFF): the game builds the counter from scratch and asks for its list (0C05) once.</summary>
        void SendCounterPlace(Session s)
        {
            uint gid = s.Gid;
            var quest = ZoneFiles.CounterQuestNbl();
            s.Conn.Send(QuestFile.Build(s.Lid, gid, (uint)quest.Length, quest));
            s.Conn.Send(ZoneInit.Build(s.Lid, gid, s.Lid, 0, 1, CounterInit[0], CounterInit[1], CounterInit[2], CounterInit[3], CounterInit[4]));
            s.Conn.Send(ZoneFile.Build(ZoneFiles.CounterZoneFileSize, new byte[ZoneFiles.CounterZoneFileSize]));
            s.AreaNb++;
            s.Conn.Send(LoadMap.Build(s.Lid, gid, 0, 0, 0, s.AreaNb, s.Lid));
            s.PartySent = false;        // the whole party again, as on the first visit: after a mission the game's own copy is left as the mission had it
            Lobby.SendParty(s, ZoneFiles.CounterQuest, 0, 0, 0, s.Counter.City, s.Counter.Number);
            s.Conn.Send(PlayerDetails.Build(s.Lid, gid, gid, Lobby.Block(s, ZoneFiles.CounterQuest, 0, 0, 0)));
            s.AreaNb++;
            s.LoadAnswered = false;
            s.Conn.Send(LoadEnd.Build(s.Lid, gid, s.AreaNb));
            Lobby.StartZone(s, s.Lid, gid);
        }

        /// <summary>The counter's list comes from the database every time, so a change there shows the next time someone opens it.</summary>
        List<Counters.Mission> MissionsAt(Session s) => WithDiscs(s, InfinityRanks.Shown(MissionsHere(s)));       // Clad 6's (Infinity) missions with the PSP's own ranks (added 2026-12-25)

        List<Counters.Mission> MissionsHere(Session s)
        {
            // a mission set to this very counter shows here too, whatever else it lists (the Level Editor's counter picker offers them all; added 2026-12-23)
            List<Counters.Mission> WithOwn(List<Counters.Mission> list)
            {
                if (s.Counter.Missions.Length > 0 || s.Counter.MissionsFrom != s.Counter.Number)
                    list.AddRange(Cities.SelectMany(c => storage.Missions(c)).Where(m => m.Counter == s.Counter.Number && !list.Any(x => x.Id == m.Id && x.City == m.City)).ToList());
                return list;
            }
            if (s.Counter.List == "classes") return ClassMissions(s.Counter);
            if (s.Counter.List == "codes") return CodeMissions(s);       // Mission Discs (added 2026-12-25)
            if (s.Counter.List == "dressing") return new List<Counters.Mission>();       // the dressing room (added 2026-12-20)
            if (s.Counter.List == "guardians") return GuardianMissions(s.Counter, s.CounterSection);
            if (s.Counter.Missions.Length > 0)       // a field lobby's counter lists the missions set there, from any city (counters.json missions; added 2026-12-23)
            {
                var named = Cities.SelectMany(c => storage.Missions(c)).Where(m => s.Counter.Missions.Contains(m.Group)).ToList();
                if (s.Counter.InOrder) named = named.OrderBy(m => Array.IndexOf(s.Counter.Missions, m.Group)).ToList();      // the sheet's order (added 2026-12-24)
                if (named.Count > 0) return WithOwn(named);
            }
            int home = CounterFiles.Home(s.Counter.MissionsFrom);
            return WithOwn(storage.Missions(s.Counter.City).Where(m => CounterFiles.Home(m.Counter) == home).ToList());      // a counter can list another's missions (the flyer base lists the Linear Line's)
        }

        static readonly string[] Cities = { "Clyez City", "Parum", "Neudaiz" };

        /// <summary>
        /// The GUARDIANS counter's list (sheets/guardians_counter.json; added 2026-11-21): its choices are the counter window's groups, each with
        /// its entries under it. Story, Event and Trade-in list every rank of the missions whose Level Editor category is theirs, from every city
        /// (with none, one greyed entry says so); Learn the basics lists the lessons, which show their text and can't be started.
        /// </summary>
        List<Counters.Mission> GuardianMissions(Counters.Row counter, string only = null)
        {
            var list = new List<Counters.Mission>();
            var all = Cities.SelectMany(c => storage.Missions(c)).ToList();
            foreach (var section in Counters.Guardians.Where(g => g.Kind == "section" && (only == null || g.Id == only)).OrderBy(g => g.Order))
            {
                Counters.Mission Entry(Counters.Guardian g, int required) => new Counters.Mission { Id = "guardians-" + g.Id, City = counter.City, Group = section.Title, Rank = "C", Title = g.Title,
                    Location = section.Id == "basics" ? "Lesson" : "GUARDIANS", Orders = g.Text, ClearText = g.More, Counter = counter.Number, Order = list.Count, Quest = g.Quest, RequiredLevel = required,
                    EnemyLevel = -1, Difficulty = 1, PartyMin = 1, PartyMax = 6 };
                if (section.Id == "basics")
                {
                    foreach (var lesson in Counters.Guardians.Where(g => g.Kind == "lesson").OrderBy(g => g.Order)) list.Add(Entry(lesson, 0));
                    continue;
                }
                var mine = all.Where(m => ImportedMissions.CategoryOf(m.Group) == section.Id).ToList();
                foreach (var m in mine)
                {
                    var copy = (Counters.Mission)Memberwise.Invoke(m, null);
                    copy.Group = section.Title;         // the choice it is listed under; its title keeps the mission's name and rank
                    list.Add(copy);
                }
                if (mine.Count == 0) list.Add(Entry(new Counters.Guardian { Id = section.Id + "-none", Title = section.Title, Text = "", More = section.More, Quest = section.Quest }, 9999));     // greyed
            }
            return list;
        }

        static readonly System.Reflection.MethodInfo Memberwise = typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        /// <summary>A lesson picked at the GUARDIANS counter: the counter hears 'not met' and stays open, and the chat says the lesson.</summary>
        void SayLesson(Session s, uint quest)
        {
            s.Conn.Send(MissionStartReply.Build(s.Lid, s.Gid, MissionNotMet));
            var g = Counters.Guardians.FirstOrDefault(x => (uint)x.Quest == quest && x.Kind == "lesson");
            if (g == null) { Lobby.Say(s, "There are no missions here yet."); return; }
            Lobby.Say(s, g.Chat);
            Log.Info(s.Character.Name + " reads the lesson " + g.Title);
        }

        /// <summary>The Type Counter's list: one entry a class (class_picks), its own type text and what it starts with, no level needed.</summary>
        List<Counters.Mission> ClassMissions(Counters.Row counter)
        {
            return Zones.ClassPicks.Where(p => p.FirstPick).Select(storage.ClassStart).Select((p, i) => new Counters.Mission { Id = "class-" + p.Id, City = counter.City, Group = p.Name, Rank = "C", Title = p.Name, Location = "Your Room",
                Orders = p.Text, ClearText = p.StartsWith, Counter = counter.Number, Order = i, Quest = p.Quest, EnemyLevel = -1, Difficulty = 1, PartyMin = 1, PartyMax = 1 }).ToList();
        }

        /// <summary>
        /// Start on the Type Counter: the character becomes that class with its starter items (BagFile.PickClass). The counter's own answers are
        /// fixed text, so it hears 'not met' and stays open; the chat says what happened, and leaving the counter reloads the character.
        /// </summary>
        void PickClass(Session s, uint quest)
        {
            var pick = Zones.ClassPicks.FirstOrDefault(p => p.FirstPick && (uint)p.Quest == quest);      // the advanced types only at the type clerk
            s.Conn.Send(MissionStartReply.Build(s.Lid, s.Gid, MissionNotMet));
            if (pick == null) return;
            if (!s.Character.ClassPending)
            {
                Lobby.Say(s, "This character has already picked a type.");
                return;
            }
            var given = BagFile.PickClass(s.Character, storage.ClassStart(pick));
            s.ClassPicked = true;
            storage.Save(s.Account);
            Log.Info(s.Conn.Name + " " + s.Character.Name + " picked " + pick.Name + ": " + string.Join(", ", given));
            Lobby.Say(s, "You are now a " + pick.Name + "!");
            Lobby.Say(s, "In your bag: " + string.Join(", ", given) + ".");
            Lobby.Say(s, "Leave the counter to go back to your room.");
            Melty.Pass("class-picked");
        }

        const byte DownKind = 7, BackKind = 8, ShakeKind = 9, DownWindowKind = 3, QuietMissionEnd = 2;

        /// <summary>
        /// A character down at 0 HP (C2S 0110 kind 7) and the downed window's Yes (kind 8), as the game's own offline server answers them (packets.json
        /// player-down-answer; added 2026-12-01: 'when the player is incapascitated it should pop up a message that says return to lobby? and it should
        /// return us to the lobby and no close the mission for us to re go in the mission'). Down: S2C 0111 kind 3 with 1 opens the game's yes/no window.
        /// Yes: back to the lobby by the counter they came in by, the mission kept open (Held) with every block as they left it; picking it at the counter
        /// again takes them back in (StartMission). The mag partner's own down (her gid) is left to the game.
        /// </summary>
        void PlayerDown(Session s, byte kind, uint who)
        {
            var c = s.Character;
            if (c == null || who != s.Gid || s.Mission == null || s.Lobby == null || s.Lobby.Map.Kind != ZoneFiles.MissionKind)
            {
                Log.Info((c?.Name ?? s.Conn.Name) + " 0110 kind " + kind + " for " + who.ToString("X") + (who != s.Gid ? " (not their own character: the mag partner's down is the game's)" : ": not in a mission, left alone"));
                return;
            }
            if (kind == DownKind)
            {
                if (s.Lobby.DollRaises(s)) return;      // a Scape Doll in the bag (LobbyUsedItems.cs, added 2026-12-26)
                s.Conn.Send(PlayerDownAnswer.Build(s.Gid, s.Gid, s.Lid, DownWindowKind, 1));
                Log.Info(c.Name + " is down in " + s.Mission.Title + ": the game asks whether to go back to the lobby");
                Melty.Pass("player-down");
                return;
            }
            var held = new Session.HeldMission { Mission = s.Mission, Instance = s.Instance, Door = s.Door };
            var door = s.Door ?? Zones.Doors[0];
            var to = Zones.Maps.First(m => m.Id == door.Place);
            Log.Info(c.Name + " went back to " + to.Name + " from " + s.Mission.Title + " when down: the mission stays open (instance " + s.Instance + ") for them to go in again at the counter");
            ReleaseHeld(s);
            s.Held = held;
            s.Mission = null;
            s.Instance = "";
            s.Conn.Send(PartyEvent.Build(s.Gid, QuietMissionEnd, 0));      // the game's mission ends with no message
            c.Spots[door.Place] = new Spot { X = door.BackX, Y = door.BackY, Z = door.BackZ, Dir = door.BackDir };
            Travel(s, to);
            Melty.Pass("down-back-to-lobby");
        }

        /// <summary>A held mission is let go (another mission, its own end, or the player left): it closes once nobody is in it.</summary>
        void ReleaseHeld(Session s)
        {
            var held = s.Held;
            if (held == null) return;
            s.Held = null;
            CloseInstance(held.Instance);
        }

        /// <summary>
        /// The game's own type change window (TJobChangeCounter), opened by the type clerk's talk (talk_menus type-window, type_window.json; added
        /// 2026-11-22: 'it does not move us anywhere its just selections similar to shoping except it should allow us to change type and it will ask
        /// us are we sure'). Kind 2 when it opens: every type of class_picks goes in its table (0113: that type's numbers for this character, so the
        /// window compares them with the player's own) and its terms (1A07: the price, and which types it lists). Kind 3 after the player's Yes
        /// (the game has checked the meseta itself): the type changes for change_price (BagFile.ChangeType: items, level, arts and each type's type
        /// level stay, a weapon the new type can't wield comes out of the hands), and everyone here gets the new sheet in place (Lobby.TypeChanged).
        /// Nothing moves the player. Only near a talker with a type-window choice in this place; elsewhere the window lists nothing.
        /// </summary>
        void TypeWindowAsked(Session s, byte[] p)
        {
            const byte Opened = 2, Picked = 3;
            byte kind = TypeWindowAsk.Kind(p);
            uint arg = TypeWindowAsk.Arg(p);
            if (kind == ShakeKind && TypeWindowAsk.Who(p) == s.Gid) { s.Lobby?.Shakes(s, arg); return; }      // frozen, hitting buttons (added 2026-12-26)
            if (kind == DownKind || kind == BackKind) { PlayerDown(s, kind, TypeWindowAsk.Who(p)); return; }
            if (Lobby.IsMagPartnerGid(TypeWindowAsk.Who(p))) return;      // the downed mag partner's own asks (kind 4, many a second): the game's, no line each
            var c = s.Character;
            if (c == null || s.Lobby == null || kind != Opened && kind != Picked)
            {
                Log.Info(s.Conn.Name + " 0110 kind " + kind + " arg " + arg + (s.Lobby == null ? " (not in a place)" : "") + ": not the type window, left alone");
                return;
            }
            var place = s.Lobby.Map;
            bool here = Counters.TypeWindowAnyPlace      // the game's own Type Counters open it too (type_window.json any_place, creator 2026-11-27)
                     || Counters.TalkNpcs.Any(n => n.Place == place.Id && Counters.TalkMenus.Any(m => m.Npc == n.Id && m.Does.Contains("type-window")));
            int price = NewClass.Price(c, place.Id);
            var offers = NewClass.Offers(c, place.Id).Where(x => x.Job >= 0 && x.Job < Counters.TypeWindowRows).ToList();      // Clad 6's own type only at its own clerk (added 2026-12-26)
            int job = BagFile.JobOf(c);
            if (kind == Opened)
            {
                var table = new byte[Counters.TypeWindowRows * 0x30];
                var listed = new byte[Counters.TypeWindowRows];
                foreach (var pick in offers)
                {
                    var row = BagFile.TypeWindowRow(c, pick.Job, here && BagFile.MissingNeeds(c, pick).Count == 0);      // unmet needs: +0 = 0, the game's own refusal (added 2026-12-22)
                    Buffer.BlockCopy(row, 0, table, pick.Job * row.Length, row.Length);
                    listed[pick.Job] = here ? (byte)1 : (byte)0;
                }
                if (BagFile.NumbersAs(c, job) != null && job < Counters.TypeWindowRows && R.U32(table, job * 0x30) == 0)      // its own row, for the comparison
                    Buffer.BlockCopy(BagFile.TypeWindowRow(c, job, false), 0, table, job * 0x30, 0x30);
                s.Conn.Send(TypeWindowTable.Build(s.Lid, s.Gid, table));
                s.Conn.Send(TypeWindowInfo.Build(s.Lid, s.Gid, (uint)price, here ? 0u : 1u, listed));
                int locked = here ? offers.Count(x => BagFile.MissingNeeds(c, x).Count > 0) : 0;      // added 2026-12-22
                Log.Info(s.Conn.Name + " " + c.Name + " opened the type change window in " + place.Name + (here ? ": " + listed.Count(x => x != 0) + " types at " + price + " meseta" + (locked > 0 ? ", " + locked + " not yet open to them (class_picks needs)" : "") : ": no type clerk here, nothing listed"));
                return;
            }
            var to = offers.FirstOrDefault(x => x.Job == (int)arg);
            string refuse = !here ? "There's no type clerk here."
                : to == null ? "That type can't be picked here."
                : to.Job == job && !c.ClassPending ? "You are already a " + to.Name + "."
                : to.Job == NewClassRow.Job && c.ClassPending ? "Pick your first type in Your Room before that."
                : c.Meseta < price ? "Changing to " + to.Name + " costs " + price + " Meseta. You have " + c.Meseta + "."
                : BagFile.MissingNeeds(c, to).Count > 0 ? to.Name + " needs " + string.Join(" and ", BagFile.MissingNeeds(c, to)) + "."      // class_picks needs (added 2026-12-22)
                : null;
            if (refuse != null)
            {
                Log.Info(s.Conn.Name + " " + c.Name + " picked type " + arg + " in the type change window: refused, " + refuse);
                Lobby.Say(s, refuse);
                s.Lobby.TypeChanged(s, new List<BagItem>());       // the game took its own word for it: its sheet goes back as it was
                return;
            }
            string was = c.ClassPending ? "no type yet" : job < BagFile.JobNames.Length ? BagFile.JobNames[job] : "job " + job;
            c.Meseta -= price;
            var offHand = to.Job == NewClassRow.Job ? NewClass.Become(c) : BagFile.ChangeType(c, to.Job);
            storage.Save(s.Account);
            s.Lobby.TypeChanged(s, offHand);
            Log.Info(s.Conn.Name + " " + c.Name + " changed type " + was + " -> " + to.Name + " for " + price + " meseta (" + c.Meseta + " left) in the type change window" + (offHand.Count > 0 ? "; out of hand: " + string.Join(", ", offHand.Select(i => i.Name)) : ""));
            Lobby.Say(s, "You are now a " + to.Name + "! " + (price > 0 ? price + " Meseta paid, " + c.Meseta + " left. " : "") + to.Name + " type level " + BagFile.ProgressOf(c).Level + ".");
            if (offHand.Count > 0) Lobby.Say(s, "A " + to.Name + " can't wield " + string.Join(", ", offHand.Select(i => i.Name)) + ": taken out of your hands, still in your bag.");
            Melty.Pass("type-changed");
        }

        void SendCounterPack(Session s)
        {
            if (s.Counter == null) return;
            var missions = MissionsAt(s);
            var options = CounterFiles.Options(s.Counter, missions, s.Character.Level, s.CounterMenu);
            var pack = CounterFiles.Pack(s.Counter, missions, s.CounterMenu);
            var tail = new byte[((options.Length + 3) & ~3) + pack.Length];
            Buffer.BlockCopy(options, 0, tail, 0, options.Length);
            Buffer.BlockCopy(pack, 0, tail, (options.Length + 3) & ~3, pack.Length);
            s.Conn.Send(CounterPack.Build(s.Lid, s.Gid, (ushort)options.Length, (uint)pack.Length, tail));
            var leader = s.Lobby == null ? LeaderInMission(s) : null;
            if (leader != null) JoinPartyMission(s, leader);
            Log.Info(s.Conn.Name + " counter " + s.Counter.Id + ": " + missions.Count + " missions from " + (storage.UsingMongo ? "MongoDB" : "the built-in list") + (s.CounterMenu > 0 ? ", those of menu " + s.CounterMenu : "") + ", pack " + pack.Length + " bytes");
            Melty.Pass("counter-missions");
        }

        void SendCounterOptions(Session s)
        {
            if (s.Counter == null) return;
            var options = CounterFiles.Options(s.Counter, MissionsAt(s), s.Character.Level, s.CounterMenu);
            s.Conn.Send(CounterOptions.Build(s.Lid, s.Gid, (ushort)options.Length, options));
        }

        void LeaveCounter(Session s)
        {
            if (s.Character == null || s.Counter == null) return;
            var c = s.Character;
            if (s.Door != null) { c.X = s.Door.BackX; c.Y = s.Door.BackY; c.Z = s.Door.BackZ; c.Dir = s.Door.BackDir; }
            c.Map = s.CameFrom.Id;
            s.Counter = null;
            if (s.Mission != null) { DropUnvisited(s.Instance, s); s.Mission = null; s.Instance = ""; }      // left before going in: a member is given the mission again at the next counter
            s.Lobby = CopyFor(s, s.CameFrom);
            if (s.ClassPicked || s.Dressed)         // Dressed: new clothes from a dressing room (added 2026-12-20)
            {
                s.Dressed = false;
                s.ClassPicked = false;          // the game's own copy of the block and bag still has the old class: they go again before the room loads
                s.BagHeld = false;              // the new class's bag must reach the game (its 0A0A blanks the ids until an 0A06); the old copy stays until the next trip
                s.Conn.Send(CharacterDetails.Build(0xFFFF, s.Gid, BagFile.CharBlock(c), new byte[CharacterDetails.FlagsSize], c.Options.Length > 0 ? Convert.FromBase64String(c.Options) : new byte[CharacterDetails.OptionsSize]));
                s.Conn.Send(Bag.Build(0xFFFF, s.Gid, BagFile.Data(c)));
            }
            s.Lobby.Enter(s);
        }

        void StartMission(Session s, byte[] p)
        {
            uint quest = MissionStartRequest.Quest(p);
            if (s.Counter?.List == "classes") { PickClass(s, quest); return; }
            if (s.Counter?.List == "codes") { CodePicked(s, quest); return; }
            if (s.Counter?.List == "guardians" && Counters.Guardians.Any(g => (uint)g.Quest == quest)) { SayLesson(s, quest); return; }
            var leader = LeaderInMission(s);
            if (leader != null && s.Counter != null)
            {
                JoinPartyMission(s, leader);
                s.Conn.Send(MissionStartReply.Build(s.Lid, s.Gid, 0));
                return;
            }
            var m = s.Counter == null ? null : Picked(s, quest);
            if (m != null && s.Held != null && s.Held.Mission.Quest == m.Quest && BlocksOf(s.Held.Instance).Count > 0)
            {
                var held = s.Held;      // the mission they went back to the lobby from when down: the same run, every block as they left it
                s.Held = null;
                DropUnvisited(s.Instance, s);
                s.Mission = held.Mission;
                s.Instance = held.Instance;
                var again = CounterFiles.MissionFile(s.Mission, s.Counter);
                s.Conn.Send(MissionSetup.Build(s.Gid));
                s.Conn.Send(MissionQuest.Build(s.Gid, quest, (uint)again.Length, again));
                s.Conn.Send(MissionStartReply.Build(s.Lid, s.Gid, 0));
                Log.Info(s.Conn.Name + " goes back into " + s.Mission.Title + ", instance " + s.Instance + " (left when down)");
                Melty.Pass("mission-resumed");
                return;
            }
            if (m == null || s.Character.Level < m.RequiredLevel || ZoneFiles.MapsOf(m.Quest).Count == 0)
            {
                Log.Info(s.Conn.Name + " can't start mission " + quest);
                s.Conn.Send(MissionStartReply.Build(s.Lid, s.Gid, MissionNotMet));
                return;
            }
            ReleaseHeld(s);                    // another mission: the one left when down closes
            DropUnvisited(s.Instance, s);      // a mission started before and never gone into
            s.Mission = m;
            s.Instance = storage.StartMissionInstance(string.IsNullOrEmpty(m.City) ? s.Counter.City : m.City, m, s.Xuid, s.Character.Name);      // the GUARDIANS counter lists every city's
            var file = CounterFiles.MissionFile(m, s.Counter);
            s.Conn.Send(MissionSetup.Build(s.Gid));
            s.Conn.Send(MissionQuest.Build(s.Gid, quest, (uint)file.Length, file));
            s.Conn.Send(MissionStartReply.Build(s.Lid, s.Gid, 0));
            if (s.Counter.BackHere && s.Door != null) lock (backs) backs[s.Instance] = s.Door;
            if (NewClass.Counter(s.Counter.Number)) lock (clad6Runs) clad6Runs.Add(s.Instance);
            Log.Info(s.Conn.Name + " started " + m.Title + ", instance " + s.Instance);
            if (ZoneStart.BlocksAtStart) BuildBlocks(s, m);
            Melty.Pass("mission-started");
            foreach (var member in Party.Of(s).Where(x => x != s && x.Counter != null)) JoinPartyMission(member, s);
        }

        /// <summary>
        /// A party member at a counter goes with their leader. The counter sends a member out unless the leader stands at the same counter or the
        /// member's own game holds a mission (8238B438: 82207F90 on the leader's slot, quest manager +0x128), so the member gets the leader's mission
        /// as the leader did (1020, 1015 with Start). The member's counter then only waits (8238BDA8 puts it in state 4), so the server takes
        /// them in: with the leader when the leader walks in, or a moment after reaching the counter when the leader is already inside.
        /// </summary>
        void JoinPartyMission(Session s, Session leader)
        {
            var m = leader.Mission;
            if (m == null || s.Counter == null || s.Character == null || s.Lobby != null) return;
            s.Mission = m;
            s.Instance = leader.Instance;
            var file = CounterFiles.MissionFile(m, leader.Counter ?? s.Counter);
            s.Conn.Send(MissionSetup.Build(s.Gid));
            s.Conn.Send(MissionQuest.Build(s.Gid, (uint)m.Quest, (uint)file.Length, file));
            Log.Info(s.Conn.Name + " goes with " + leader.Character.Name + "'s party into " + m.Title + ", instance " + s.Instance);
            Melty.Pass("party-mission-joined");
            if (leader.Counter == null && leader.Lobby?.Map.Kind == ZoneFiles.MissionKind)
            {
                string instance = s.Instance;
                System.Threading.Tasks.Task.Delay(MemberWalkInMs).ContinueWith(_ => { lock (s) if (s.Counter != null && s.Instance == instance) TakeIntoMission(s); });
            }
        }

        /// <summary>Where the missions taken at a back_here counter (counters.json: Clad 6's control room) end, by instance: that counter's own door, for the whole party. Added 2026-12-24.</summary>
        readonly Dictionary<string, Zones.Door> backs = new Dictionary<string, Zones.Door>();

        /// <summary>The missions taken in Clad 6's control room (new_class.json counters), by instance: its own type stays itself in them. Added 2026-12-26.</summary>
        readonly HashSet<string> clad6Runs = new HashSet<string>();

        /// <summary>
        /// A Braver on the way to a place: outside Clad 6 and the missions taken there they are their earlier type again, with everything as it was
        /// (sheets/new_class.json keep_outside 0; with the type switched off everywhere). bagGoes: a trip or a login, where the game gets the character
        /// and the bag anew after this. Otherwise it walked there by itself and keeps the bag it holds (Session.BagHeld): it gets the new sheet, as after
        /// the type change window, once the place has loaded. Added 2026-12-26.
        /// </summary>
        void TypeFor(Session s, Zones.Map to, bool bagGoes)
        {
            var c = s.Character;
            if (!NewClass.Is(c)) return;
            bool run;
            lock (clad6Runs) run = to.Kind == ZoneFiles.MissionKind && clad6Runs.Contains(s.Instance);
            if (NewClassRow.On && (NewClassRow.KeepOutside || NewClass.Here(to.Id) || run)) return;
            string was = NewClass.GoBack(c, bagGoes);
            storage.Save(s.Account);
            s.TypeNotice = "Your type is " + was + " again. " + NewClassRow.Name + (NewClassRow.On ? " is only for Clad 6." : " is not there any more.") + (bagGoes ? "" : "\nYour weapons are in your bag.");      // a chat line holds 80 characters
            s.TypeSheetDue = !bagGoes;
            Log.Info(s.Conn.Name + " " + c.Name + " left Clad 6 for " + to.Name + ": " + NewClassRow.Name + " -> " + was);
            Melty.Pass("new-class-back");
        }

        const int MemberWalkInMs = 1500;     // a member reaching the counter after the leader went in: long enough for the counter to settle

        /// <summary>A member at the counter holding the party's mission goes into its first block, as their own 0807 with FFFF would take them.</summary>
        void TakeIntoMission(Session s)
        {
            if (s.Mission == null || s.Counter == null || s.Character == null) return;
            var map = ZoneFiles.MapsOf(s.Mission.Quest).First();
            var to = CopyOf(map, s.Character, s.Instance, s.Mission);
            WhenBlockFree(s, to, () =>
            {
                if (s.Mission == null || s.Counter == null) return;      // their own game took them in meanwhile
                s.Counter = null;
                s.Character.Map = "";
                TypeFor(s, to.Map, false);
                s.Lobby = to;
                s.Lobby.Enter(s, -1, false);
                Log.Info(s.Conn.Name + " was taken into " + s.Mission.Title + " with the party");
                Melty.Pass("entered-mission");
            });
        }

        /// <summary>
        /// A player arriving in a mission block waits until packets.json zone-start arrive_gap_ms after the last arrival there, so two games never
        /// load one block at once (added 2026-11-27, 0.6.217: TIC's worn Line Shield came apart in block 1 when EMMY was taken in 4 ms after him,
        /// and his next palette swap took his gun off). The wait is held for them, so a third player waits after the second.
        /// </summary>
        void WhenBlockFree(Session s, Lobby to, Action go)
        {
            double wait;
            lock (to) { wait = to.Map.Kind == ZoneFiles.MissionKind ? (to.LastArrived.AddMilliseconds(ZoneStart.ArriveGapMs) - DateTime.UtcNow).TotalMilliseconds : 0; if (wait > 0) to.LastArrived = DateTime.UtcNow.AddMilliseconds(wait); }
            if (wait <= 0) { go(); return; }
            string instance = s.Instance;
            var from = s.Lobby;
            Log.Info((s.Character?.Name ?? s.Conn.Name) + " waits " + (int)wait + " ms for the player before them to finish loading " + to.Map.Name);
            System.Threading.Tasks.Task.Delay((int)wait).ContinueWith(_ =>
            {
                lock (sessions) if (!sessions.ContainsKey(s.Conn)) return;      // left the game meanwhile
                lock (s) { if (s.Character == null || s.Instance != instance || s.Lobby != from) return; go(); }
            });
        }

        /// <summary>The party's leader, when it isn't this player and is in a mission this player can follow.</summary>
        static Session LeaderInMission(Session s)
        {
            var leader = s.Party?.Leader;
            return leader != null && leader != s && leader.Mission != null && leader.Instance.Length > 0 ? leader : null;
        }

        /// <summary>The game walks somewhere: into the mission from the counter, or on through it.</summary>
        void AreaChanged(Session s, byte[] p)
        {
            uint quest = AreaChange.Quest(p);
            ushort zone = AreaChange.Zone(p), mapId = AreaChange.Map(p);
            Log.Info(s.Conn.Name + " area change quest " + quest + " zone " + zone + " map " + mapId + " entry " + AreaChange.Entry(p));
            if (LobbyDoor(s, quest, zone, mapId)) return;
            if (s.Mission == null) return;
            var home = Zones.Maps.FirstOrDefault(m => m.Quest == quest && m.Zone == zone && m.MapId == mapId && m.Kind == "lobby");
            if (quest != s.Mission.Quest && home != null)
            {
                // the door the player is at, when two lead to the same lobby (Fight For Food's block 4: a start door and an end door both to 4F)
                var c = s.Character;
                var door = Zones.BlockDoors.Where(d => d.Place == s.Lobby?.Map.Id && d.To == home.Id)
                    .OrderBy(d => c == null ? 0 : Square(d.X - c.X) + Square(d.Y - c.Y) + Square(d.Z - c.Z)).FirstOrDefault();
                if (door?.Ends == "cancel") CancelMission(s);
                else FinishMission(s, home);
                return;
            }
            // a story's last scene leaves for a lobby of its own quest (The Mask 1: 213000 zone 1 map 9130, Base D) that this server has none of: the mission is over and
            // the player arrives where its end door leads, instead of in its first block again (added 2026-12-23)
            if (quest / 10 != s.Mission.Quest / 10 && s.Lobby != null && Zones.StoryScenes.Any(r => r.Place == MissionLayouts.Home(s.Lobby.Map).Id))
            {
                var end = Zones.BlockDoors.FirstOrDefault(d => d.Ends == "finish" && ZoneFiles.MapsOf(s.Mission.Quest).Any(m => m.Id == d.Place));
                var lobby = end == null ? null : Zones.Maps.FirstOrDefault(m => m.Id == end.To && m.Kind == "lobby");
                if (lobby != null) { Log.Info(s.Conn.Name + "'s story ends in a lobby this server doesn't have (quest " + quest + " map " + mapId + ")"); FinishMission(s, lobby); return; }
            }
            var maps = ZoneFiles.MapsOf(s.Mission.Quest);
            var map = maps.FirstOrDefault(m => m.Zone == zone && m.MapId == mapId) ?? maps.First();
            bool sameMission = s.Lobby?.Map.Quest == map.Quest;
            int entry = AreaChange.Entry(p) == 0xFFFF ? -1 : AreaChange.Entry(p);
            if (entry < 0 && s.Counter == null && s.Lobby != null && MissionLayouts.Home(s.Lobby.Map) == map) return;     // a member the server already took in, whose game asks too
            var to = CopyOf(map, s.Character, s.Instance, s.Mission);
            WhenBlockFree(s, to, () =>
            {
                bool fromCounter = s.Counter != null;
                s.Counter = null;
                s.Lobby?.Leave(s, sameMission);
                s.Character.Map = "";
                TypeFor(s, to.Map, false);
                s.Lobby = to;
                s.Lobby.Enter(s, entry, sameMission);
                if (settings.DebugOverlay) ListSpawns(s);
                Melty.Pass("entered-mission");
                if (fromCounter && s.Party != null && s.Party.Leader == s)
                    foreach (var member in Party.Of(s).Where(x => x != s && x.Counter != null && x.Instance == s.Instance)) TakeIntoMission(member);
            });
        }

        /// <summary>
        /// A lobby's own door into the player's room (block_doors.json ends: trip; Clad 6's green My Room door, added 2026-12-25): the game has already faded out and
        /// waits for the place, as at a mission's last door, so it is sent at once, without the cube's 0230. No mission is touched.
        /// </summary>
        bool LobbyDoor(Session s, uint quest, ushort zone, ushort mapId)
        {
            if (s.Lobby == null || s.Character == null) return false;
            var from = s.Lobby.Map;
            var to = Zones.BlockDoors.Where(d => d.Ends == "trip" && d.Place == from.Id).Select(d => Zones.Maps.First(m => m.Id == d.To))
                .FirstOrDefault(m => m.Quest == quest && m.Zone == zone && m.MapId == mapId);
            if (to == null) return false;
            Log.Info(s.Conn.Name + " through the door of " + from.Name + " to " + to.Name);
            s.Lobby.Leave(s);
            s.Lobby = null;
            TypeFor(s, to, false);
            storage.Save(s.Account);
            s.RoomOwner = null;
            s.Going = to;
            if (to.Kind == RoomKind) { EnterLobby(s); return true; }      // their own room as it is now, upgraded or with its shop open (added 2026-12-25)
            s.Going = null;
            s.Lobby = CopyOf(to, s.Character, who: s);
            s.Lobby.Enter(s);
            Melty.Pass(to.Kind == RoomKind ? "entered-room" : "entered-lobby");
            return true;
        }

        /// <summary>The mission's last door leads home: the mission is over and the player arrives at that lobby's entrance.</summary>
        void FinishMission(Session s, Zones.Map home)
        {
            if (s.Lobby != null && fights.TryGetValue(s.Lobby, out var fight)) fight.ClearNow();      // through the last door while the boss's defeat scene still plays: the result first, added 2026-12-23
            storage.FinishMissionInstance(s.Mission.City, s.Instance, "finished");
            Zones.Door back;      // a mission taken in the control room ends there again, whatever lobby its last door names (Portable 2 Infinity: every mission's leave warp; added 2026-12-24)
            lock (backs) backs.TryGetValue(s.Instance, out back);
            if (back != null) home = Zones.Maps.First(m => m.Id == back.Place);
            Log.Info(s.Conn.Name + " finished " + s.Mission.Title + " through its last door, back to " + home.Name);
            int quest = s.Mission.Quest / 10;      // the counter lists it under its own heading, so its name by its number (added 2026-12-24)
            string done = Counters.Missions.FirstOrDefault(m => m.Quest / 10 == quest)?.Group;
            s.Mission = null;
            s.Instance = "";
            s.Conn.Send(PartyEvent.Build(s.Gid, Lobby.MissionEnd, 0));
            s.Lobby?.Leave(s);
            var c = s.Character;
            c.X = home.X; c.Y = home.Y; c.Z = home.Z; c.Dir = home.Dir;
            if (back != null) { c.X = back.BackX; c.Y = back.BackY; c.Z = back.BackZ; c.Dir = back.BackDir; }
            c.Map = home.Id;
            s.Counter = null;
            TypeFor(s, home, false);
            s.Lobby = CopyOf(home, c, who: s);
            s.Lobby.Enter(s);
            GiveStoryCard(s, done);
            Melty.Pass("left-mission");
        }

        /// <summary>A door that cancels (block 1's starting door): the mission ends for everyone in it, each back at the counter door they came in by.</summary>
        void CancelMission(Session s)
        {
            if (s.Party != null && s.Party.Leader != s)
            {
                Log.Info(s.Conn.Name + " went back through the starting door alone: the rest of the party carry on in " + s.Mission.Title);
                AbandonMission(s);
                return;
            }
            string instance = s.Instance;
            List<Session> all;
            lock (sessions) all = sessions.Values.Where(x => x != s && x.Mission != null && x.Instance == instance).ToList();
            Log.Info(s.Conn.Name + " went back through the starting door: " + s.Mission.Title + " cancelled for " + (all.Count + 1) + " player(s)");
            AbandonMission(s);
            foreach (var other in all) AbandonMission(other);
            Melty.Pass("mission-cancelled");
        }

        void AbandonMission(Session s)
        {
            if (s.Mission == null || s.Character == null) return;
            if (LastIn(s)) storage.FinishMissionInstance(s.Mission.City, s.Instance, "abandoned");
            Log.Info(s.Conn.Name + " abandoned " + s.Mission.Title);
            s.Mission = null;
            s.Instance = "";
            s.Conn.Send(PartyEvent.Build(s.Gid, 11, 0));
            s.Lobby?.Leave(s);
            var c = s.Character;
            var door = s.Door ?? Zones.Doors[0];
            c.X = door.BackX; c.Y = door.BackY; c.Z = door.BackZ; c.Dir = door.BackDir;
            c.Map = door.Place;
            s.Counter = null;
            TypeFor(s, Zones.Maps.First(m => m.Id == door.Place), false);
            s.Lobby = CopyOf(Zones.Maps.First(m => m.Id == door.Place), c, who: s);
            s.Lobby.Enter(s);
        }

        /// <summary>A player stepped on a warp pad (0F0A type 14): the nearest pad of their place sends them on, by telling their game where they now are (0503), as EGS did.</summary>
        void TakePad(Session s)
        {
            var c = s.Character;
            if (s.Lobby == null || c == null) return;
            var pad = Zones.Teleporters.Where(t => t.Place == s.Lobby.Map.Id).OrderBy(t => Square(t.X - c.X) + Square(t.Z - c.Z)).FirstOrDefault();
            if (pad == null || !pad.Warp) return;      // a pad to look at, on a block door
            if (!s.Lobby.PadOpen(pad.Id)) { Log.Info(s.Conn.Name + " stepped on warp pad " + pad.Id + ", which doesn't work yet"); return; }      // added 2026-12-25
            var m = s.Lobby.Map;
            Log.Info(s.Conn.Name + " took warp pad " + pad.Id + " to " + (int)pad.ToX + " " + (int)pad.ToY + " " + (int)pad.ToZ);
            s.Conn.Send(WarpTo.Build(s.Gid, s.Gid, s.Gid, s.Lid, (ushort)(pad.ToDir * 182.0416f),      // the game finds the player by gid and seat (822366B0)
                c.X, c.Y, c.Z, pad.ToX, pad.ToY, pad.ToZ, (uint)m.Quest, (uint)m.Zone, (uint)m.MapId, 0));
            s.Conn.Send(ObjectDone.Build(s.Gid, 0xFFFFFFFF, 0, PadObject, 0));
            c.X = pad.ToX; c.Y = pad.ToY; c.Z = pad.ToZ; c.Dir = pad.ToDir;
            if (ImportedMissions.PadFlags.TryGetValue(pad.Id, out int carried)) s.Lobby.WorkFlag(carried);      // 823C7690: a pad's own flags once it has carried someone (added 2026-12-24)
        }

        /// <summary>The room has finished loading: its mag and storage (Lobby.SendStorage).</summary>
        void SendRoomStorage(Session s)
        {
            if (s.Lobby == null || s.Lobby.Map.Kind != RoomKind) return;
            s.Lobby.RoomLoaded(s);
            s.Lobby.SendStorage(s);
            if (s.Notice.Length > 0) { foreach (var line in Lobby.InLines(s.Notice)) Lobby.Say(s, line); s.Notice = ""; }
            SayType(s);
        }

        /// <summary>Why their type is another one here (TypeFor), once the place can show it (added 2026-12-26).</summary>
        static void SayType(Session s)
        {
            string said = s.TypeNotice;
            s.TypeNotice = "";
            foreach (var line in said.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)) Lobby.Say(s, line);
        }

        void SaveMag(Session s, Action<Character> change)
        {
            if (s.Character == null) return;
            change(s.Character);
            storage.Save(s.Account);
            Log.Info(s.Conn.Name + " saved the mag: \"" + s.Character.MagName + "\"");
        }

        /// <summary>The zone has loaded and the player exists: their bag and its ids, which turn the bag into items they hold. The bag goes again as the palette may have changed since it last did.</summary>
        /// <summary>
        /// A map has loaded: the bag's ids, and in a mission the table of object states that every spawn waits for. Only a game alone or leading its
        /// party says so (0814 in a mission, 0815 elsewhere: 8231C108 asks 822079B8 first); a member's game ends its load with 0808 alone, so that stands in.
        /// </summary>
        void MapLoaded(Session s, bool mission)
        {
            s.LoadAnswered = true;
            SendBagIds(s);
            if (s.TypeSheetDue && s.Lobby != null)
            {
                s.TypeSheetDue = false;
                s.Lobby.TypeChanged(s, new List<BagItem>());
            }
            if (s.Lobby != null && s.Lobby.Map.Kind != RoomKind) SayType(s);
            if (!mission) { s.Lobby?.LoanCheck(s); return; }      // a lent tool goes back (added 2026-12-25)
            s.Leaving = false;
            s.Lobby?.SendState(s);
            s.Lobby?.LoanCheck(s);
        }

        /// <summary>Whether the game treats a place as a mission block (0814) rather than a lobby (0815): a mission place with creatures or boxes.
        /// The Transfer Terminal at Unsafe Passage's end is a mission place the game loads as a lobby; a party member there must not get 1202.</summary>
        static bool HasObjects(Zones.Map m)
        {
            return m.Kind == ZoneFiles.MissionKind && (Zones.Spawns.Any(x => x.Place == m.Id) || Zones.Boxes.Any(x => x.Place == m.Id));
        }

        void SendBagIds(Session s)
        {
            if (s.Character == null || s.BagHeld) return;      // a game that holds the bag keeps it through a block change (0.6.93)
            Lobby.SendBag(s);
        }

        void SavePalette(Session s, byte[] p)
        {
            if (s.Character == null) return;
            BagFile.SetPalette(s.Character, PaletteSet.Right(p), PaletteSet.Left(p), Lobby.WithoutLent(s.Character, PaletteSet.Items(p)));
            int row = BagFile.HoldPaletteRow(s.Character);
            storage.Save(s.Account);
            var hands = string.Join(" + ", s.Character.Items.Where(i => i.Equipped != 0 && i.Type == BagFile.WeaponType).Select(i => i.Name));
            Log.Info(s.Character.Name + " saved the palette" + (s.Lobby != null ? " in " + s.Lobby.Map.Name : "") + (row < 0 ? ", no weapon on it" : ", row " + (row + 1) + " in hand: " + hands));
        }

        void SendCharacter(Session s)
        {
            var c = s.Character;
            var options = c.Options.Length > 0 ? Convert.FromBase64String(c.Options) : new byte[CharacterDetails.OptionsSize];
            s.Conn.Send(LevelLimit.Build(0xFFFF, s.Gid, (ushort)BagFile.LevelLimitNow));
            s.Conn.Send(CharacterDetails.Build(0xFFFF, s.Gid, BagFile.CharBlock(c), new byte[CharacterDetails.FlagsSize], options));
            s.Conn.Send(Bag.Build(0xFFFF, s.Gid, BagFile.Data(c)));
            s.Conn.Send(CharacterLoadEnd.Build(s.Gid));
            Lobby.TellLevels(s);
        }

        static string FindAscii(byte[] p, char first, int len)
        {
            for (int i = 8; i + len <= p.Length; i++)
            {
                if (p[i] != first) continue;
                int j = 1;
                while (j < len && Uri.IsHexDigit((char)p[i + j])) j++;
                if (j == len) return Encoding.ASCII.GetString(p, i, len);
            }
            return "";
        }
    }
}
