using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// The block's turrets (0x2B, TObjFixedBattery), mines and other burst traps (0x2C, TObjBurstTrap), ground that hurts (0x27, TObjDamage) and checkpoints (0x31, TObjCheckPoint), which came with
    /// a story block's play or an ordinary mission's Sega objects ("&lt;mission&gt; - Set", MissionSets). Turrets were added 2026-12-24 (LobbyScenes.cs until 2026-12-25), the others 2026-12-25.
    /// Online none of them works by itself: the game of the party's leader (821BD588) or of whoever is hit says what happens (0F0A, 0E00) and does nothing more until the server answers.
    ///
    /// 0F0A (823C8410, cases 0x2B and 0x2C):
    ///   19 a turret sees someone (+0x6C who): 1211 {handle, who, 2} = turn to them (823C6950). A burst trap has someone in reach or its time is up (823C6A18): its mark becomes
    ///      (mark and 0x1111) + value x 16, the value 1 to 6 being the seat a sticking bomb hangs on; for 0 also 1211 {handle, 0, 2}: it goes off (82114740).
    ///   29 a turret's shot (+0x6C the way it points), a swinging trap's place: 1211 {handle, value, 9} (823C6B10).
    ///   12 switched off or used up: bit 0 of its mark (823C64F0), after which it gets no answers.
    ///   20 broken, used up, switched off or gone: raise its flags (a turret's eight at +0x40, a burst trap's at +0x48).
    /// A hit by one of them (0E00, the attacker is its handle; 823AFF98, 823B0190, 823AE7E8 mark the attack 0x4520C, 0x4720C, 0x4F20C; 823AB410 does the rest) takes a share of the player's
    /// FULL health, whatever their defence, never missed and never critical: percent at +0xA, +0x18 and +2. The statuses some of them give (+8, +3, +3) are not in our server.
    /// A hit on one (823AFCD8, 823B0698): one point a hit whatever the weapon, if it can be hit at all (+0xF, +0x1B: FF = never), is there and isn't switched off; at the last (+0x1B, +0x1C: 3 or 1)
    /// its flags are raised, bit 0 of its mark is set and a burst trap drops what +0x1E, +0x1F name, as a box does (from 0x80 on: nothing).
    /// </summary>
    public sealed partial class Lobby
    {
        public const int TrapObject = Trap, BurstObject = Cannon, CheckpointObject = 49;
        const int BadGround = 39, BadGroundPlain = 0xC, TrapSees = 19, TrapShoots = 29, TrapEnds = 12, TrapTurn = 2, TrapFire = 9, CheckpointTouched = 3;
        const int IdNumberAt = 0x30, IdMarkAt = 0x34, EventHandleAt = 0x48, EventValueAt = 0x6C;
        const float TrapHitReach = 25;      // a trap hit before it said a word, whose number isn't known: this near to where the hit landed
        // how far off a player may be when a trap hits them: its own reach, and what they can walk before the server hears of their last steps
        const float ShotSlack = 200, BurstUnit = 30, BurstSlack = 100, GroundUnit = 30, GroundSlack = 60, CheckpointReach = 80;
        const double LateHits = 3, BurstGap = 0.5, HitEarly = 0.25;      // seconds: a burst still counts this long after the trap is used up (the others' games may say so first); 30 frames between two bursts' hits (82000C08); how much too soon a held-up message may seem

        /// <summary>What has become of a trap since the block was made.</summary>
        sealed class TrapState
        {
            public Fighter Body;                                    // the hits it can still take; made at the first
            public bool Gone;                                       // broken, used up or switched off for good
            public bool Raised;                                     // its flags were raised: every game in the block says so (20), and a flag that turns over must turn once
            public DateTime GoneAt;
            public readonly Dictionary<Session, DateTime> Next = new Dictionary<Session, DateTime>();      // whom it may hit again when
        }
        readonly Dictionary<Zones.LobbyObject, TrapState> trapStates = new Dictionary<Zones.LobbyObject, TrapState>();
        readonly Dictionary<uint, Zones.LobbyObject> trapHandles = new Dictionary<uint, Zones.LobbyObject>();      // what a game called one, where that isn't what the zone file's order gives
        readonly Dictionary<Zones.LobbyObject, int> trapWords = new Dictionary<Zones.LobbyObject, int>();          // and its word in the object marks

        TrapState StateOf(Zones.LobbyObject o) { if (!trapStates.TryGetValue(o, out var st)) trapStates[o] = st = new TrapState(); return st; }
        bool FromSega(Zones.LobbyObject o) => MissionSets.Holds(MissionLayouts.Home(map).Id, o);
        static bool Traps(int type) => type == Trap || type == Cannon || type == BadGround;

        static int TrapShare(Zones.LobbyObject o) => Math.Min(100, o.Type == BadGround ? (o.Params.Length > 2 ? o.Params[2] : 0) : Be16(o.Params, o.Type == Cannon ? 0x18 : 0xA));
        static int TrapHits(Zones.LobbyObject o) => Math.Max(1, o.Type == Cannon ? (short)Be16(o.Params, 0x1C) : o.Params.Length > 0x1B ? (sbyte)o.Params[0x1B] : 1);
        /// <summary>0: any weapon, up to 7F: one kind of attack alone (none of Sega's; not told apart here), from 80 on: it can't be hit (82116CF0, 823AE780).</summary>
        static bool TrapHittable(Zones.LobbyObject o) { int at = o.Type == Cannon ? 0x1B : o.Type == Trap ? 0xF : -1; return at > 0 && at < o.Params.Length && o.Params[at] < 0x80; }

        /// <summary>A flag list as the game's own test has it (82224120, 821B68D0): FFFF and numbers over FF are left out, 0x1000 + n = off, 0x2000 + n never holds; nothing left in it: empty. Under gate.</summary>
        bool ListHolds(byte[] b, int at, int modeAt, bool empty)
        {
            bool all = modeAt < b.Length && b[modeAt] != 0, some = false;
            for (int i = 0; i < 8; i++)
            {
                int f = Be16(b, at + 2 * i);
                if (f == 0xFFFF || f >> 12 > 2 || (f & 0xFFF) > 0xFF) continue;
                bool holds = f >> 12 < 2 && flags.Contains(f & 0xFFF) == (f >> 12 == 0);
                if (all && !holds) return false;
                if (!all && holds) return true;
                some = true;
            }
            return some ? all : empty;
        }

        /// <summary>There, by the flags it waits for and those it goes with. Under gate.</summary>
        bool TrapShown(Zones.LobbyObject o)
        {
            var b = o.Params;
            return o.Type == Trap ? ListHolds(b, 0x20, 0x1C, true) && !ListHolds(b, 0x30, 0x1D, false)
                : o.Type == Cannon ? ListHolds(b, 0x28, 0x24, true) && !ListHolds(b, 0x38, 0x25, false)
                : ListHolds(b, 0x20, 0xD, true) && !ListHolds(b, 0x30, 0xE, false);
        }

        /// <summary>Asleep (a turret's flags at +0x50, a burst trap's at +0x58) or, for bad ground, pure again (+0x10): it hurts nobody as long as they are on. Under gate.</summary>
        bool TrapAsleep(Zones.LobbyObject o) => o.Type == Trap ? ListHolds(o.Params, 0x50, 0x1E, false) : o.Type == Cannon ? ListHolds(o.Params, 0x58, 0x26, false) : ListHolds(o.Params, 0x10, BadGroundPlain, false);

        /// <summary>Switched off for good (a turret's flags at +0x60). Under gate.</summary>
        bool TrapOff(Zones.LobbyObject o) => o.Type == Trap && ListHolds(o.Params, 0x60, 0x1F, false);

        /// <summary>The trap a hit names by its number. Under gate.</summary>
        Zones.LobbyObject TrapNamed(uint handle) =>
            trapHandles.TryGetValue(handle, out var o) || named != null && named.Handles.TryGetValue(handle, out o) && Traps(o.Type) ? o : null;

        /// <summary>A number that is an ordinary mission's trap by the zone file's order, and so nothing else's: a boss answers to a run of 32 (hit_ids), in which its arena's turrets lie too.</summary>
        bool TrapNumber(uint handle) { lock (gate) return named != null && named.Handles.TryGetValue(handle, out var o) && Traps(o.Type) && FromSega(o); }

        /// <summary>
        /// A trap someone hits (added 2026-12-25: "turrets dont die"). The game gives it no health of its own (82116D40, the slot a crate answers the same way): it takes as many hits as its
        /// settings say, of any strength. Null: no trap of this block, one that can't be hit, or one that isn't there now.
        /// </summary>
        Fighter TrapStruck(uint id, float x, float y, float z)
        {
            lock (gate)
            {
                var o = TrapNamed(id);
                if (o == null && !fighters.ContainsKey(id))
                {
                    o = PlayObjects.Where(t => t.Type == Trap && !trapHandles.ContainsValue(t)).Select(t => (Trap: t, Far: Math.Sqrt((t.X - x) * (t.X - x) + (t.Y - y) * (t.Y - y) + (t.Z - z) * (t.Z - z))))
                        .Where(t => t.Far <= TrapHitReach).OrderBy(t => t.Far).Select(t => t.Trap).FirstOrDefault();
                    if (o != null) trapHandles[id] = o;
                }
                if (o == null || !TrapHittable(o) || FromSega(o) && (!TrapShown(o) || TrapOff(o))) return null;
                var st = StateOf(o);
                if (st.Body != null) return st.Body;
                int hits = TrapHits(o);
                return st.Body = new Fighter { Hp = st.Gone ? 0 : hits, MaxHp = hits, Trap = o };
            }
        }

        /// <summary>The last hit: it stays broken for everyone, and for those who come later (bit 0 of its mark), its flags are raised and it drops what it holds.</summary>
        void TrapBreaks(Session s, Zones.LobbyObject o)
        {
            lock (gate)
            {
                var st = StateOf(o);
                if (st.Gone) return;
                st.Gone = st.Raised = true;
                st.GoneAt = DateTime.UtcNow;
            }
            Log.Info("trap " + o.Id + " is broken by " + s.Character?.Name);
            Raise(s, o);
            UseUp(o, WordOf(o));
            if (o.Type != Cannon || o.Params.Length <= 0x1F || o.Params[0x1E] >= 0x80) return;
            foreach (var drop in Loot.RollBox(loot.Box, o.Params[0x1E], o.Params[0x1F], dice))
            {
                Log.Info("loot: " + o.Id + " dropped " + drop.Name + " x" + drop.Amount);
                DropItem(drop.Code, drop.Name, drop.Amount, o.X, o.Y, o.Z);
            }
        }

        int WordOf(Zones.LobbyObject o) { lock (gate) return named != null && named.Words.TryGetValue(o, out int word) || trapWords.TryGetValue(o, out word) ? word : -1; }

        /// <summary>A turret or burst trap says something (the summary above). False: it is none of the block's play, or the flags of an object just used (PlayObjectUsed).</summary>
        public bool TrapSays(Session s, int type, byte[] p)
        {
            int action = ObjectEvent.Action(p), said = (int)R.U32(p, IdMarkAt);
            if (action != TrapSees && action != TrapShoots && action != TrapEnds && action != ObjectUsed) return false;
            uint handle = R.U32(p, EventHandleAt), value = R.U32(p, EventValueAt), mark = 0;
            Zones.LobbyObject o = null;
            List<Session> all;
            bool fresh = false, marks_ = false;
            int word;
            lock (gate)
            {
                // by its hit number; else by its place in the list, as the file made last has it: a story's staged scene puts more in front of it for the one player who sees it (no numbers or marks of their own)
                o = TrapNamed(handle);
                int number = R.U16(p, IdNumberAt);
                if (o == null || o.Type != type) o = ZoneFiles.PlayNumbers.TryGetValue(map.Id, out var made) && made.TryGetValue(number, out var by) && by.Type == type || named != null && named.Numbers.TryGetValue(number, out by) && by.Type == type ? by : null;
                if (o == null || named == null) return false;
                if (!trapWords.ContainsKey(o))
                {
                    fresh = true;
                    trapWords[o] = said;
                }
                if (handle != 0xFFFFFFFF && TrapNamed(handle) != o)
                {
                    Log.Info("trap " + o.Id + ": the game calls it " + handle.ToString("X") + ", which is not its number by the zone file's order");
                    trapHandles[handle] = o;
                }
                word = named.Words.TryGetValue(o, out int known) ? known : said;
                if (word < 0 || word >= ZoneFiles.Marks) return false;
                mark = BitConverter.ToUInt32(marks, word * 4);
                var st = StateOf(o);
                bool gone = st.Gone || (mark & 1) != 0;
                if (action == ObjectUsed && !gone && !TrapOff(o) && TrapShown(o)) return false;
                if (action == ObjectUsed && st.Raised || action != ObjectUsed && gone) return true;
                if (action == ObjectUsed) st.Raised = true;
                if (action == TrapEnds) { st.Gone = true; st.GoneAt = DateTime.UtcNow; }
                if (action == TrapSees && type == Cannon)
                {
                    value &= 0xFF;
                    if (value > PartySlots) return true;
                    BitConverter.GetBytes(mark = (mark & 0x1111) + (value << 4)).CopyTo(marks, word * 4);
                    marks_ = true;
                }
                all = players.ToList();
            }
            if (fresh && action != TrapEnds) Log.Info("trap " + handle.ToString("X") + " (" + o.Id + ") wakes: " + TrapShare(o) + "% a hit");
            if (action == ObjectUsed) { Raise(s, o); return true; }
            if (action == TrapEnds)
            {
                Log.Info("trap " + o.Id + (type == Trap ? " is switched off" : " is used up"));
                UseUp(o, word);
                return true;
            }
            if (marks_) foreach (var x in all) x.Conn.Send(ObjectMark.Build(x.Lid, x.Gid, (ushort)word, mark));
            if (marks_ && value != 0) return true;      // it hangs on somebody: only its mark
            foreach (var x in all) x.Conn.Send(ObjectDone.Build(x.Gid, handle, value, action == TrapSees ? TrapTurn : (uint)TrapFire, 0));
            return true;
        }

        /// <summary>
        /// What a trap's hit takes off a player: the share of their full health in its settings. The game is not taken at its word: the hit is on the sender's own character (or their mag), from a
        /// trap that is there and awake, near enough, and no sooner after the last than the trap can hit: bad ground every +8 seconds, a turret as many as its volley (+0xC) at once and one for each
        /// +0x10 seconds, a burst twice a second. Where it is and whether it is there is asked only of an ordinary mission's; a story's routines move and switch theirs themselves. Null: no trap's hit.
        /// </summary>
        Combat.Outcome TrapHit(Session s, uint from, Fighter target)
        {
            if (target?.Player == null) return null;
            lock (gate)
            {
                var o = TrapNamed(from);
                if (o == null) return null;
                var st = StateOf(o);
                var now = DateTime.UtcNow;
                string not = null;
                if (target.Player != s && !(magPartners.TryGetValue(s, out var mag) && mag == target.Player)) not = "is not the sender's";
                else if (st.Gone && (now - st.GoneAt).TotalSeconds > LateHits) not = "comes from a trap that is gone";
                else if (FromSega(o))
                {
                    if (!st.Gone && (!TrapShown(o) || TrapAsleep(o) || TrapOff(o))) not = "comes from a trap that isn't on";
                    else if (s.Character == null || Far(s.Character, o) > TrapReach(o)) not = "comes from a trap " + (s.Character == null ? "" : (int)Far(s.Character, o) + " ") + "away";
                }
                if (not == null)
                {
                    double every = o.Type == BadGround ? Math.Max(0.5, BeFloat(o.Params, 8)) : o.Type == Cannon ? BurstGap : Math.Max(0.05, BeFloat(o.Params, 0x10));
                    double ahead = HitEarly * Math.Min(1, every) + (o.Type == Trap ? every * Math.Max(0, Be16(o.Params, 0xC) - 1) : 0);
                    var next = st.Next.TryGetValue(target.Player, out var due) && due > now ? due : now;
                    if ((next - now).TotalSeconds > ahead) not = "comes too soon after the last";
                    else st.Next[target.Player] = next.AddSeconds(every);
                }
                if (not != null) { Log.Info("trap " + o.Id + ": a hit on " + target.Player.Character?.Name + " " + not + ", not counted"); return null; }
                return new Combat.Outcome { Damage = target.MaxHp * TrapShare(o) / 100 };
            }
        }

        /// <summary>How far off a player can be hit: a turret's sight (+4) and the way its shots go on; a burst's size (+0xC, 30 a unit at most: 82000C40), what sets it off (+8) and how far it swings (+0x22); bad ground's size (+4, 30 a unit: its row in the map file).</summary>
        static float TrapReach(Zones.LobbyObject o)
        {
            float V(int at) { float v = BeFloat(o.Params, at); return v > 0 && v < 5000 ? v : 0; }
            return o.Type == BadGround ? V(4) * GroundUnit + GroundSlack : o.Type == Trap ? V(4) + ShotSlack : V(8) + V(0xC) * BurstUnit + (o.Params.Length > 0x23 && o.Params[0x21] != 0 ? Be16(o.Params, 0x22) : 0) + BurstSlack;
        }

        /// <summary>
        /// A checkpoint is touched for the first time (0F0A action 3; 823C8410 case 0x31): its mark becomes 1, everyone sees it lit, and so does whoever comes later. Pressed again it opens a window with
        /// the other lit checkpoints of the same zone file (82114E30); the choice walks to that map as a door does, by entry 0x7FFF (82306658). Each of our blocks is a zone of its own with one checkpoint, so
        /// there is nothing to choose. Nothing else in the program reads that list: a checkpoint does nothing for somebody who fell. Added 2026-12-25.
        /// </summary>
        readonly HashSet<int> lit = new HashSet<int>();      // which of ZoneFiles.Named.Checkpoints
        public void CheckpointSays(Session s, byte[] p)
        {
            if (p.Length < ObjectEvent.Size || ObjectEvent.Action(p) != CheckpointTouched || map.Kind != ZoneFiles.MissionKind) return;
            int word = R.U16(p, IdMarkAt);
            uint mark;
            List<Session> all;
            lock (gate)
            {
                int which = named == null ? -1 : named.Checkpoints.FindIndex(k => k.Word == word);
                if (which < 0 || !players.Contains(s) || s.Character == null) return;
                var at = named.Checkpoints[which];
                float dx = at.X - s.Character.X, dy = at.Y - s.Character.Y, dz = at.Z - s.Character.Z;
                if (dx * dx + dy * dy + dz * dz > CheckpointReach * CheckpointReach || !lit.Add(which)) return;
                BitConverter.GetBytes(mark = BitConverter.ToUInt32(marks, word * 4) | 1).CopyTo(marks, word * 4);
                all = players.ToList();
            }
            Log.Info(s.Character.Name + " lights the checkpoint at " + (int)s.Character.X + ", " + (int)s.Character.Z + " in " + map.Name);
            foreach (var o in all) o.Conn.Send(ObjectMark.Build(o.Lid, o.Gid, (ushort)word, mark));
        }

        /// <summary>A warp pad works: it waits for no flag, or it is on (added 2026-12-25).</summary>
        public bool PadOpen(string id) { lock (gate) return !ImportedMissions.PadWorks.TryGetValue(id, out int flag) || flags.Contains(flag); }

        /// <summary>A block left empty starts again with other numbers (RenamePlay): what the games called the traps no longer counts, one half broken is whole again, and the lit checkpoints stay lit. Under gate.</summary>
        void TrapsReopened()
        {
            trapHandles.Clear();
            trapWords.Clear();
            foreach (var st in trapStates.Values.Where(x => !x.Gone)) st.Body = null;
            foreach (int which in lit) if (named != null && which < named.Checkpoints.Count) marks[named.Checkpoints[which].Word * 4] |= 1;
        }
    }
}
