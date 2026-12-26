using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// The staged scenes of a story mission's block (StoryScripts, added 2026-12-23). They play once a visit for a player who is alone in a mission of category
    /// story, before the block's fight; the people in them are the game's own computer characters, which the scene's script asks for one by one (C2S 080C).
    /// </summary>
    public sealed partial class Lobby
    {
        sealed class CastMember { public int Npc, Seat; public ushort Object; }
        readonly Dictionary<Session, List<CastMember>> sceneCast = new Dictionary<Session, List<CastMember>>();
        readonly HashSet<Session> scenesSeen = new HashSet<Session>();
        readonly HashSet<(Session, int)> sceneCame = new HashSet<(Session, int)>();      // who has already been in the scene and left it

        /// <summary>
        /// A mission script asks how many of the mission's item the player holds, and stands still until it is told (C2S 0C11, added 2026-12-23: The Mask 1 Story's
        /// briefing hung there). The one scene that asks means the goggles, which every GUARDIAN carries: with one, Laia goes on to how they are used. At none the
        /// script would hand over an item of the mission's own list, and these missions have no such list.
        /// </summary>
        public void ItemCountAsked(Session s, uint script, uint item)
        {
            s.Conn.Send(ItemCount.Build(s.Lid, s.Gid, script, 1));
            Log.Info((s.Character?.Name ?? s.Conn.Name) + "'s scene in " + Map.Name + " asked for item " + item + ": told 1");
        }

        /// <summary>The scenes this arrival plays; none outside story missions, with company, or a second time.</summary>
        List<StoryScripts.Scene> ScenesFor(Session s)
        {
            var none = new List<StoryScripts.Scene>();
            if (map.Kind != ZoneFiles.MissionKind || s.Character == null || Party.Of(s).Count > 1) return none;
            if (!Zones.StoryScenes.Any(r => r.Kind == StoryScripts.Kind)) return none;
            string mission = Counters.Missions.FirstOrDefault(m => m.Quest / 10 == map.Quest / 10)?.Group;
            if (mission == null || ImportedMissions.CategoryOf(mission) != "story") return none;
            lock (gate) if (scenesSeen.Contains(s) || players.Any(p => p != s)) return none;
            return StoryScripts.At(map);
        }

        /// <summary>
        /// The game keeps its partners' party seats from one block to the next, while their bodies stay behind. A scene that calls the same person gives them another
        /// seat, and the old one names nobody: the scene then waits for ever for that seat to put its weapon away (cw_Party_Disarmament_And_Chk, 822FCD80; The Mask 1's
        /// last scene, 2026-12-24). So before a block that opens with a scene everyone's seat is emptied, and before any other block the seat of whoever isn't
        /// in its team: party event 8 (1006, 8220A548 -> 8231B0A8, 8220A058), what the scenes' own apc.delete does.
        /// </summary>
        const byte PartnerGone = 8;
        void EmptySeats(Session s, bool sameQuest)
        {
            List<KeyValuePair<byte, int>> held;
            lock (s.NpcSeats) { held = s.NpcSeats.ToList(); if (!sameQuest) s.NpcSeats.Clear(); }
            if (!sameQuest || held.Count == 0 || map.Kind != ZoneFiles.MissionKind) return;
            bool scene = ScenesFor(s).Count > 0;
            var team = StoryTeam(s);
            foreach (var seat in held.Where(h => scene || StoryScripts.Who(h.Value) != null && !team.Contains(h.Value)))
            {
                s.Conn.Send(PartyEvent.Build(s.Gid, PartnerGone, seat.Key));
                lock (s.NpcSeats) s.NpcSeats.Remove(seat.Key);
                Log.Info((StoryScripts.Who(seat.Value)?.Name ?? "partner " + seat.Value) + " leaves seat " + seat.Key + " before " + map.Name + (scene ? "'s scene" : ""));
            }
        }

        /// <summary>The block's call with its scenes marked on it (ZoneFiles.ZoneNbl writes them into the zone's script ahead of the partners).</summary>
        ZoneFiles.PartnerCall WithScenes(Session s, ZoneFiles.PartnerCall call)
        {
            lock (gate) { sceneCast.Remove(s); sceneCame.RemoveWhere(x => x.Item1 == s); }
            var scenes = ScenesFor(s);
            if (scenes.Count == 0) return call;
            lock (gate) scenesSeen.Add(s);
            if (call == null) call = new ZoneFiles.PartnerCall { Npc = 0 };
            call.Story = true;
            if (Zones.StoryScenes.Any(r => r.Kind == StoryScripts.Kind && r.Place == MissionLayouts.Home(map).Id && r.Then == "next"))      // a block that is only this scene
                call.Onward = ZoneFiles.MapsOf(map.Quest).FirstOrDefault(m => m.Zone == map.Zone + 1);
            Log.Info(s.Character.Name + " sees the story of " + map.Name + ": " + string.Join(", ", scenes.Select(x => x.Id)));
            return call;
        }

        /// <summary>
        /// The objects of a block's own play (StoryScripts.PlaysAt) that work the map flags when used. The game only reports the use (0F0A, action 20, sent by
        /// 82226140, and 22 as a player steps off a floor switch, 82226220); the server works the flags the object carries, as the beta's own offline server
        /// does (823C89D8, 823C6BD8): a scan spot (0x33, the goggles) and a terminal (0x16) eight at +0x1C, an event spot (9) four at +0x3C, a floor switch
        /// (5: a plate or an area) eight at +0x2C after the seconds at +0x14, a key (0x1F) its piece's flag at +6, a trap (0x2B) eight at +0x40 and a cannon (0x2C) eight at +0x48. In such a list 0x1000 + n switches flag n
        /// off and 0x2000 + n turns it over (823A5580); action 22 does the opposite of 20 (823A5908). Added 2026-12-23, the switches 2026-12-24.
        /// </summary>
        public const int ObjectUsed = 20, ObjectLeft = 22;
        const int FloorSwitch = 5, EventSpot = 9, KeyTerminal = 22, KeyPiece = 31, Trap = 43, Cannon = 44, ScanSpot = 51;
        const float ScanFar = 150, StandsAt = 15;      // how far from the player the object used may be; a key or terminal counts for whoever stands at it, like the server's own keys (NearKeys)

        List<Zones.LobbyObject> playObjects;
        List<Zones.LobbyObject> PlayObjects => playObjects ?? (playObjects = StoryScripts.PlaysAt(map, new List<StoryScripts.Scene>()).SelectMany(x => x.Objects).ToList());

        static int Be16(byte[] b, int at) => at + 1 < b.Length ? b[at] << 8 | b[at + 1] : 0xFFFF;
        static float BeFloat(byte[] b, int at) => at + 3 < b.Length ? BitConverter.ToSingle(new[] { b[at + 3], b[at + 2], b[at + 1], b[at] }, 0) : 0;
        static List<int> FlagList(byte[] b, int at, int n) => Enumerable.Range(0, n).Select(i => Be16(b, at + 2 * i)).Where(f => f != 0xFFFF && f >> 12 <= 2 && (f & 0xFFF) < 0x100).ToList();
        static List<int> FlagsOf(Zones.LobbyObject o) =>
            o.Type == EventSpot ? FlagList(o.Params, 0x3C, 4) : o.Type == KeyPiece ? FlagList(o.Params, 6, 1) : FlagList(o.Params, o.Type == FloorSwitch ? 0x2C : o.Type == Trap ? 0x40 : o.Type == Cannon ? 0x48 : 0x1C, 8);
        static float Far(Character c, Zones.LobbyObject o) => (float)Math.Sqrt((c.X - o.X) * (c.X - o.X) + (c.Y - o.Y) * (c.Y - o.Y) + (c.Z - o.Z) * (c.Z - o.Z));

        /// <summary>How far from its middle an object can be used: a floor switch's own size (+4, +8, +0xC, +0x10) and a few steps, anything else ScanFar.</summary>
        static float ReachOf(Zones.LobbyObject o) => o.Type != FloorSwitch ? ScanFar : 40 + (float)Math.Sqrt(Enumerable.Range(1, 3).Sum(i => { float v = BeFloat(o.Params, 4 * i); return v > 0 && v < 5000 ? v * v : 0; }));

        /// <summary>A floor switch waits for the eight flags at +0x1C before it can be used (mode +0x19: any of them, or all).</summary>
        bool Awake(Zones.LobbyObject o)
        {
            if (o.Type != FloorSwitch) return true;
            var waits = FlagList(o.Params, 0x1C, 8).Where(f => f < 0x100).ToList();
            return waits.Count == 0 || (o.Params.Length > 0x19 && o.Params[0x19] == 1 ? waits.All(f => flags.Contains(f)) : waits.Any(f => flags.Contains(f)));
        }

        /// <summary>What the zone file calls the play's objects (ZoneFiles.Named), and those that are used up: bit 0 of their word in the object marks. Added 2026-12-25.</summary>
        ZoneFiles.Named named;
        readonly HashSet<Zones.LobbyObject> usedUp = new HashSet<Zones.LobbyObject>();

        /// <summary>The object of the play a message of the game's names by its number; null when it names none, or none the player can have reached.</summary>
        Zones.LobbyObject NamedIn(Session s, byte[] p, int type) =>
            p != null && p.Length > IdNumberAt + 1 && named != null && named.Numbers.TryGetValue(R.U16(p, IdNumberAt), out var o) && o.Type == type && s.Character != null && Far(s.Character, o) <= ReachOf(o) ? o : null;

        /// <summary>A block left empty starts again without its broken boxes and taken keys, so the play's objects have other numbers and words in it: they are looked up again, and what was used up stays so.</summary>
        void RenamePlay()
        {
            if (PlayObjects.Count == 0 && lit.Count == 0) return;
            ZoneFiles.LastNamed = null;
            ZoneFiles.ZoneNbl(map, null, gone, false, music);
            named = ZoneFiles.LastNamed;
            foreach (var o in usedUp) if (named != null && named.Words.TryGetValue(o, out int word)) marks[word * 4] |= 1;
            TrapsReopened();
            SeedsReopened();
        }

        /// <summary>An object of the play is used up: a key is taken, a terminal has done its work, a door or fence that opens once stays open (0F0A action 12 or 31; 823C64F0, 823C6C58). Everyone sees it, and
        /// so does whoever comes later (1212). Added 2026-12-25: a key lay there for the others still, and a terminal looked unused.</summary>
        void UseUp(Zones.LobbyObject o, int word = -1)
        {
            List<Session> all;
            uint mark;
            lock (gate)
            {
                if (named != null && named.Words.TryGetValue(o, out int known)) word = known;
                if (!usedUp.Add(o) || word < 0 || word >= ZoneFiles.Marks) return;
                marks[word * 4] |= 1;
                mark = BitConverter.ToUInt32(marks, word * 4);
                all = players.ToList();
            }
            foreach (var x in all) x.Conn.Send(ObjectMark.Build(x.Lid, x.Gid, (ushort)word, mark));
        }

        /// <summary>
        /// What else the play's objects say (added 2026-12-25): 12 from a key or a terminal and 31 from a door or fence that stays open = used up; 1 from a scan spot = seen through goggles, which
        /// Sega's server answers with 1211 {its handle, its handle, 2} to everyone, so it shows for the others too (823C77E0). False: the block's play has no such object.
        /// </summary>
        const int ObjectEnds = 12, StaysOpen = 31, SpotSeen = 1, SpotShown = 2, FencePost = 17, BigDoor = 20;
        public bool PlayObjectSays(Session s, int type, byte[] p)
        {
            int action = ObjectEvent.Action(p);
            if (type == ScanSpot && action == SpotSeen && PlayObjects.Any(o => o.Type == type))
            {
                uint handle = R.U32(p, EventHandleAt);
                foreach (var o in Players) o.Conn.Send(ObjectDone.Build(o.Gid, handle, handle, SpotShown, 0));
                return true;
            }
            if (!(action == ObjectEnds && (type == KeyPiece || type == KeyTerminal)) && !(action == StaysOpen && (type == FencePost || type == BigDoor))) return false;
            var which = NamedIn(s, p, type) ?? PlayObjects.Where(o => o.Type == type).OrderBy(o => Far(s.Character, o)).FirstOrDefault();
            if (which == null) return false;
            if (type == KeyPiece && !FlagsOf(which).All(f => { lock (gate) return flags.Contains(f & 0xFFF); })) return true;      // only a key that was taken goes
            UseUp(which, R.U16(p, IdMarkAt));
            return true;
        }

        /// <summary>The player's game used an object of the play (or, left, stepped off it): the one it names, else the one of its type they stand nearest to for its size. False: the block's play has none of that type.</summary>
        public bool PlayObjectUsed(Session s, int type, bool left, byte[] p = null)
        {
            var all = PlayObjects.Where(o => o.Type == type && (type == FloorSwitch || type == EventSpot || type == KeyTerminal || type == KeyPiece || type == ScanSpot || type == Trap || type == Cannon)).ToList();
            if (all.Count == 0) return false;
            if (left && type != FloorSwitch) return true;
            Zones.LobbyObject o1;
            lock (gate) o1 = NamedIn(s, p, type) ?? all.OrderBy(o => Awake(o) ? 0 : 1).ThenBy(o => Far(s.Character, o) / ReachOf(o)).First();
            if (Far(s.Character, o1) > ReachOf(o1)) { Log.Info(s.Character.Name + " used an object of type " + type + ", but the nearest (" + o1.Id + ") is " + (int)Far(s.Character, o1) + " away: nothing raised"); return true; }
            if ((type == KeyTerminal || type == KeyPiece) && MissionSets.Holds(MissionLayouts.Home(map).Id, o1))      // a terminal without its key does nothing, a key not yet out can't be taken (added 2026-12-25)
                lock (gate) if (!Ready(o1)) { Log.Info(s.Character.Name + " used " + o1.Id + ", but its flags are not on: nothing raised"); return true; }
            Raise(s, o1, left);
            if (type == KeyPiece) UseUp(o1);
            return true;
        }

        /// <summary>A key is out (its appear flags, eight at +8), a terminal has its key's pieces (four at +0xC).</summary>
        bool Ready(Zones.LobbyObject o) => Enumerable.Range(0, o.Type == KeyPiece ? 8 : 4).Select(i => Be16(o.Params, (o.Type == KeyPiece ? 8 : 0xC) + 2 * i)).Where(f => f < 0x100).All(f => flags.Contains(f));

        /// <summary>
        /// A terminal asks twice a second (0F0A action 23, 8211C310) for its key's icon while the player has every piece, and says 24 as it is used: the beta's
        /// offline server raises the key kind's own flags for them (823C7EC8, table 8203C250: 201 + kind and 243 + kind). Added 2026-12-24: unanswered, it asked for ever.
        /// </summary>
        public const int TerminalAsks = 23, TerminalUsed = 24;
        const int KeyIconFlags = 201, KeyUsedFlags = 243, KeyKinds = 13;
        public bool TerminalSays(Session s, int action)
        {
            var o = PlayObjects.Where(x => x.Type == KeyTerminal).OrderBy(x => Far(s.Character, x)).FirstOrDefault();
            if (o == null || o.Params.Length < 3 || o.Params[2] >= KeyKinds) return false;
            int flag = (action == TerminalAsks ? KeyIconFlags : KeyUsedFlags) + o.Params[2];
            lock (gate) if (flags.Contains(flag)) return true;
            Log.Info(o.Id + (action == TerminalAsks ? ": the key is complete" : ": the terminal is used") + ", flag " + flag);
            SetFlag(flag);
            return true;
        }

        /// <summary>Works an object's flags, at once or after a floor switch's own delay.</summary>
        void Raise(Session s, Zones.LobbyObject o, bool left = false)
        {
            var work = FlagsOf(o).Select(f => (Flag: f & 0xFFF, On: f >> 12 == 2 ? (bool?)null : f >> 12 == 0 != left)).ToList();
            lock (gate) work.RemoveAll(f => f.On.HasValue && flags.Contains(f.Flag) == f.On.Value);
            if (work.Count == 0) return;
            float delay = o.Type == FloorSwitch ? BeFloat(o.Params, 0x14) : 0;
            Log.Info(s.Character?.Name + (left ? " left " : " used ") + o.Id + " (type " + o.Type + "): flags " + string.Join(", ", work.Select(f => f.Flag + (f.On == null ? " over" : f.On.Value ? "" : " off"))) + (delay > 0 ? " in " + delay + " s" : ""));
            void Now()
            {
                foreach (var f in work)
                {
                    bool on;
                    lock (gate) on = f.On ?? !flags.Contains(f.Flag);
                    if (on) SetFlag(f.Flag); else DropFlag(f.Flag);
                }
            }
            if (delay > 0 && delay < 600) System.Threading.Tasks.Task.Delay((int)(delay * 1000)).ContinueWith(_ => { try { Now(); } catch (Exception e) { Log.Warn("floor switch " + o.Id + ": " + e.Message); } });
            else Now();
        }

        /// <summary>A key that is out (its appear flags, eight at +8, are on) is taken by whoever stands at it; its terminal answers whoever has the piece (the flag it asks for, at +0xC).</summary>
        void NearPlayObjects(Session s)
        {
            foreach (var o in PlayObjects)
            {
                if (o.Type != KeyPiece && o.Type != KeyTerminal || Far(s.Character, o) > StandsAt) continue;
                bool ready;
                lock (gate) ready = Ready(o);
                if (!ready) continue;
                Raise(s, o);
                if (o.Type == KeyPiece) UseUp(o);
            }
        }

        /// <summary>C2S 1007: the scene took someone away again (apc.delete, 822EE630 -> 8220CCF0, which waits for nothing): their seat is free for the next one.</summary>
        public void SceneLeft(Session s, int seat)
        {
            lock (s.NpcSeats) s.NpcSeats.Remove((byte)seat);
            lock (gate)
            {
                if (!sceneCast.TryGetValue(s, out var cast)) return;
                var gone = cast.FirstOrDefault(m => m.Seat == seat);
                if (gone == null) return;
                cast.Remove(gone);
                sceneCame.Add((s, gone.Npc));
                Log.Info(StoryScripts.Who(gone.Npc)?.Name + " leaves the scene in " + map.Name + " (seat " + seat + ")");
            }
        }

        bool IsSceneCast(Session owner, uint gid)
        {
            lock (gate) return sceneCast.TryGetValue(owner, out var cast) && cast.Any(m => m.Npc + 1 == gid);
        }

        /// <summary>
        /// A story character's record as the game's own file has it (Chara_aNN.ynr, 8231C948): name, body, parts and face, and nothing in the body measurements (+0x6C..+0xA3), which
        /// are zero for all 42 of them in the beta and AOTI. Online the game takes only the name from its file and the rest from here (8231C1B8). They were built on the mag's record
        /// and kept her measurements: Ethan's neck looked wrong (added 2026-12-24).
        /// </summary>
        const int LookBody = 0x40, LookParts = 0x48, LookFace = 0x60, LookMeasures = 0x6C, LookNumbers = 0xA4, LookScales = 0xC0, LookClasses = 0xD4;
        static byte[] StoryLook(string name, byte[] body, uint[] parts, byte[] face)
        {
            var look = new byte[Convert.FromBase64String(MagActs.PartyLook).Length];
            var letters = System.Text.Encoding.Unicode.GetBytes(name);
            Array.Copy(letters, 0, look, 0, Math.Min(letters.Length, LookBody - 2));
            Array.Copy(body, 0, look, LookBody, body.Length);
            for (int i = 0; i < parts.Length; i++) W.U32(look, LookParts + i * 4, parts[i]);
            Array.Copy(face, 0, look, LookFace, Math.Min(face.Length, LookMeasures - LookFace));
            W.U16(look, LookNumbers, 1);
            for (int at = LookScales; at < LookClasses; at += 4) W.U32(look, at, 0x10000);
            for (int at = LookClasses; at + 4 <= look.Length; at += 4) W.U16(look, at, 1);      // every class at level 1
            return look;
        }

        /// <summary>
        /// The scene asks for one of its people: the same three answers the mag's call gets (0201 with the partner mark, 100F, 1004), with the beta's own look
        /// for that person and no weapon. Someone asked for again keeps the seat and object they had. False when the block's scenes have no such person.
        /// </summary>
        bool SceneAsked(Session s, int npc)
        {
            CastMember one;
            lock (gate)
            {
                bool inPlay = StoryScripts.PlaysAt(map, new List<StoryScripts.Scene>()).Any(x => x.Cast.Contains(npc));      // someone a block's own play brings in: on every visit (added 2026-12-24)
                if (!scenesSeen.Contains(s) && !inPlay || !players.Contains(s)) return false;
                if (sceneCame.Contains((s, npc)) && StoryTeam(s).Contains(npc) && !(sceneCast.TryGetValue(s, out var still) && still.Count > 0)) return false;      // everyone in the scene is gone, so it is over: now the block's own partner is called (story_partners.json)
                var who = StoryScripts.Who(npc);
                if (who == null || !inPlay && !StoryScripts.At(map).Any(x => x.Cast.Contains(npc))) return false;
                if (!sceneCast.TryGetValue(s, out var cast)) sceneCast[s] = cast = new List<CastMember>();
                one = cast.FirstOrDefault(m => m.Npc == npc);
                if (one == null)
                {
                    // clear of the block's own partners too: a play's people come while they stand there (The Mask 2's Vol brothers beside Laia, added 2026-12-24)
                    var mates = storyMates.TryGetValue(s, out var here) ? here : new List<Session>();
                    var team = StoryTeam(s);
                    bool Held(int n) => cast.Any(m => m.Seat == n) || magPartners.ContainsKey(s) && n == MagActs.PartyTeamSlot
                        || mates.Any(m => Array.IndexOf(team, (int)m.Gid - 1) is int i && i >= 0 && Generated.StoryPartners.Seats[i] == n);
                    ushort obj = MagActs.PartyObjectIds.Reverse().FirstOrDefault(id => !players.Any(p => p.Lid == id) && !magObjects.ContainsValue(id) && !cast.Any(m => m.Object == id) && !mates.Any(m => m.Lid == id));
                    int seat = Enumerable.Range(1, PartySlots - 1).Reverse().FirstOrDefault(n => !Held(n));
                    if (obj == 0 || seat == 0) { Log.Info(who.Name + ": no free partner place in " + map.Name + " (the scene waits for them)"); return true; }
                    // from the last seat down: clear of the mag's, and ZoneFiles.AfterScenes empties the same seats
                    cast.Add(one = new CastMember { Npc = npc, Seat = seat, Object = obj });
                }
            }
            var person = StoryScripts.Who(npc);
            var c = s.Character;
            var look = StoryLook(person.Name, person.Body, person.Parts, person.Face);
            int level = Math.Min(c.Level, BagFile.LevelLimitNow);
            var made = new Session { Character = new Character { Name = person.Name, Level = level, Block = Convert.ToBase64String(look), Dir = c.Dir, X = c.X, Y = c.Y, Z = c.Z }, Gid = (uint)npc + 1, Lid = one.Object, HasPosition = true };
            var block = Block(made, map.Quest, map.Zone, map.MapId, s.Entry);
            block[MagActs.PartyApcFlagAt] = 1;
            W.U16(block, MagActs.PartyApcNpcAt, (ushort)npc);
            s.Conn.Send(PlayerDetails.Build(s.Lid, made.Gid, s.Gid, block));
            s.Conn.Send(PartnerMade.Build(s.Gid, (ushort)npc, (byte)one.Seat, one.Object));
            lock (s.NpcSeats) s.NpcSeats[(byte)one.Seat] = npc;
            var t = new byte[0x138 - PartyMember.Size];
            MagSlot(t, 0, s, one.Seat, 2, 1, one.Object, map.Kind == ZoneFiles.MissionKind ? (uint)map.Quest : 0xFFFFFFFF);      // the party slot as the mag's, then this person's own number, name and level
            W.U32(t, 4, (uint)npc + 1);
            Array.Clear(t, 0x10, 0x40);
            W.Utf16(t, 0x10, person.Name, 0x40);
            W.U16(t, 0x50, (ushort)level);
            W.U16(t, 0x58, (ushort)npc);
            // someone a play brings in who isn't in the block's team: not marked as in the team (slot +0x55), or the health bars list them as a fellow (822CD960 -> 82207E30);
            // apc.team_into turns the mark on (1016) for one the script does put in it (added 2026-12-24)
            if (StoryScripts.PlaysAt(map, new List<StoryScripts.Scene>()).Any(x => x.Cast.Contains(npc)) && !StoryTeam(s).Contains(npc)) t[0x55] = 0;
            s.Conn.Send(PartyMember.Build(s.Gid, t));
            Log.Info(person.Name + " comes into the scene in " + map.Name + " (partner " + npc + ", object " + one.Object + ", seat " + one.Seat + ")");
            Melty.Pass("scene-person");
            return true;
        }
    }
}
