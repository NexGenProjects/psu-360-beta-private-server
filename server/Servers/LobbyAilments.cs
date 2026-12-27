using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// The ailments of a block's players, mags and creatures (added 2026-12-26: "certain attacks have status effects lets set those up"). What one does stands in Ailments (Sega's own rules and table), what may give one in Combat.EnemyHit for creatures and PlayerAilment for players; here is
    /// when it starts and ends, and who hears of it. The server keeps the time, as Sega's does (823A6AA0): a tick of burning and the end of an ailment go out as answers to a hit nobody made
    /// (S2C 0E07, attack data 00115210 and 00102400), and whoever has one is told to everybody again each second (0E09), so that a player who comes in, or one healed by a pad, sees the same as the others.
    /// The games do the rest themselves: they stop who is frozen, asleep or stunned, forbid technics to the silenced, and show the signs. Nothing leaves the block: who walks out is well.
    /// </summary>
    public sealed partial class Lobby
    {
        const uint Took = 0x800000, TickFlags = 0x115210, EndFlags = 0x102400, TickStatus = 0x200081, NoOne = uint.MaxValue, AllButDeath = 0x187BF3FF;
        const uint TrapItem = 0x0C;
        const int ArtTierLevels = 10, AilClockMs = 200, AilTellMs = 1000, TellWellMs = 700;
        System.Threading.Timer ailClock;
        long ailToldAt;
        static readonly System.Diagnostics.Stopwatch ailTime = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>Their stats as raised and lowered now; untouched without an ailment.</summary>
        static Combat.Stats Weakened(Fighter f, Combat.Stats s)
        {
            if (f.Ail == null || (f.Ail.Word & (Ailments.Downs | Ailments.Ups)) == 0) return s;
            s.Atp = (int)(s.Atp * f.Ail.Times(0)); s.Dfp = (int)(s.Dfp * f.Ail.Times(1)); s.Tp = (int)(s.Tp * f.Ail.Times(2)); s.Mst = (int)(s.Mst * f.Ail.Times(2));
            s.Ata = (int)(s.Ata * f.Ail.Times(3)); s.Evp = (int)(s.Evp * f.Ail.Times(3));
            return s;
        }

        static int StaOf(Fighter f)
        {
            uint[] nature;
            return f.Player != null ? BagFile.StatsOf(f.Player.Character, 0).Sta : Zones.EnemyNature.TryGetValue(f.Type, out nature) ? (int)nature[0] : 0;
        }

        static uint ImmuneOf(Fighter f)
        {
            uint[] nature;
            if (f.Player == null) return Zones.EnemyNature.TryGetValue(f.Type, out nature) ? nature[1] : 0;
            uint kept = 0;
            foreach (var i in f.Player.Character.Items) if (i.Equipped != 0 && i.Type == BagFile.UnitType && Zones.UnitKeepsOut.TryGetValue((uint)i.Code, out uint m)) kept |= m;      // the unit in their line shield (823A7A30)
            return kept;
        }

        /// <summary>
        /// What a player's hit (a mag's or a partner's too: Sega's server makes theirs the same way, 823D4EB0) may give a creature, noted in the hit; its damage is left as it is. Never a box, a trap or a
        /// boss's part. trap: the trap of the player's the hit names, 0 for a weapon. A blow has to hurt, a lowering technic does no harm of its own and needs only to land.
        /// </summary>
        void PlayerAilment(Session s, Fighter t, Combat.Outcome hit, uint weapon, uint trap, byte[] p, int at)
        {
            int rule = (int)combat.Rule("ailments_from_players"), knocks = (int)combat.Rule("reactions_from_players"), artLevel = 1;
            if (t.Row == null || t.Type < 0 || t.Box != null || t.Trap != null || s.Character == null) return;
            Zones.PlayerAilment row;
            if (trap == 0) trap = (uint)(s.Character.Items.FirstOrDefault(i => (uint)i.Id == weapon && (uint)i.Code >> 24 == TrapItem)?.Code ?? 0);      // gone off after something else was used
            if (trap >> 24 == TrapItem) Zones.PlayerAilments.TryGetValue(trap, out row);
            else row = trap != 0 ? null : BagFile.AilmentOf(s.Character, weapon, s.Cast != null && (DateTime.UtcNow - s.CastAt).TotalSeconds < CastHitSeconds ? s.Cast : null, s.CastLevel, out artLevel);
            if (knocks != 0 && hit.Damage > 0)
            {
                // every creature that is hurt: what the hit does and the side it came from, as on Sega's server (823AAE58, 823AB280). Whether it falls, flies, only flinches or strikes back stands in the
                // creature's own table (DamageData), which every player's game reads alike; the leader's game then says where it stands (added 2026-12-26: "Yes, like Sega")
                const int SentAt = 0x3C;
                bool beta = knocks == 2;
                uint flags = trap >> 24 == TrapItem ? BagFile.ReactionRow(trap, 1, beta)
                    : trap != 0 ? 0 : BagFile.ReactionOf(s.Character, weapon, R.U32(p, at + SentAt), s.Cast != null && (DateTime.UtcNow - s.CastAt).TotalSeconds < CastHitSeconds ? s.Cast : null, s.CastLevel, beta);
                hit.Reaction = EnemyHits.Reaction(flags) | HitFrom(p, at);
                if ((flags & EnemyHits.ReactionMask) > 0x10) Melty.Pass("creature-knocked");
            }
            if (row == null) return;
            if (knocks == 0 && row.Reaction != 0 && hit.Damage > 0) hit.Reaction = EnemyHits.Reaction(row.Reaction) | HitFrom(p, at);      // the creature falls (Yak Maga); its game looks the motion up in the creature's own table (82341160)
            if (rule == 0 || hit.Damage == 0 && trap == 0 && !row.Harmless) return;
            var levels = rule == 2 ? row.BetaLevels : row.Levels;
            int level = levels[Math.Min((artLevel - 1) / ArtTierLevels, levels.Length - 1)];
            if (level < 1) return;
            hit.Ailments = row.Bit; hit.AilLevel = level - 1; hit.AilLuck = BagFile.StatsOf(s.Character, weapon).Luck; hit.AilAlways = row.Always;
        }

        /// <summary>
        /// After a blow, a cure or anything else in a hit has done its part: what it does to the target's ailments, in Sega's order (823AB818, 823AB000). The bits it adds to their status word.
        /// item: the item a hit names, 0 for none; cast: the technic one player lands on another.
        /// </summary>
        uint Ailed(Fighter a, Fighter t, Combat.Outcome hit, uint item, Zones.PhotonArt cast)
        {
            lock (gate)
            {
                if (t.Ail != null)
                {
                    if (t.Hp == 0) { t.Ail.Take(AllButDeath); return 0; }
                    t.Ail.Take(Ailments.Death);      // up again after falling to one
                    if (Zones.AilmentCureItems.Contains(item) || cast != null && Zones.AilmentCureTechnics.Contains(cast.Code & 0xFFFFFF00))
                    {
                        if (t.Ail.Take(Ailments.Bad) != 0) { Log.Info(NameOf(t) + " is cured"); Melty.Pass("ailment-cured"); return UsedItems.Cured; }
                        return 0;
                    }
                    if (hit.Damage > 0) t.Ail.Struck();
                }
                if (hit.Raises != 0 && t.Hp > 0) return Strengthened(t, hit);
                if (hit.Ailments == 0 || t.Hp == 0) return 0;
                if (t.Ail == null) t.Ail = new Ailments.State(Zones.AilmentTable, ImmuneOf(t));
                t.Ail.Immune = ImmuneOf(t);
                uint before = t.Ail.Word;
                if (!t.Ail.Give(hit.Ailments, hit.AilLevel, hit.AilLuck, StaOf(t), hit.AilAlways, ailTime.ElapsedMilliseconds, dice.Next)) return 0;
                Log.Info("ailment: " + NameOf(t) + " has " + (t.Ail.Word & ~before).ToString("X") + " level " + (hit.AilLevel + 1) + ", " + t.Ail.Word.ToString("X") + " in all");
                Melty.Pass("ailment-given");
                if ((t.Ail.Word & Ailments.Death) != 0)
                {
                    t.Hp = 0;
                    if (t.Player != null) knockouts++;
                    t.Ail.Take(AllButDeath);
                    return Took | Hurt;
                }
                if (ailClock == null) ailClock = new System.Threading.Timer(_ => AilStep(), null, AilClockMs, AilClockMs);
                return Took;
            }
        }

        /// <summary>An item that makes them stronger for a while (823AB0D0, 823AA6D8; added 2026-12-26): always takes, and starts the time anew. Called with the gate held.</summary>
        uint Strengthened(Fighter t, Combat.Outcome hit)
        {
            if (t.Ail == null) t.Ail = new Ailments.State(Zones.AilmentTable, ImmuneOf(t));
            t.Ail.Immune = ImmuneOf(t);
            if (!t.Ail.Raise(hit.Raises, hit.AilLevel, ailTime.ElapsedMilliseconds)) return 0;
            Log.Info(NameOf(t) + " is stronger: " + hit.Raises.ToString("X") + " level " + (hit.AilLevel + 1) + ", " + t.Ail.Word.ToString("X") + " in all");
            Melty.Pass("item-boost");
            if (ailClock == null) ailClock = new System.Threading.Timer(_ => AilStep(), null, AilClockMs, AilClockMs);
            return UsedItems.Raised;
        }

        /// <summary>A frozen player's game says how many buttons they hit (0110 kind 9; Sega's server counts them, 823D7ECC).</summary>
        public void Shakes(Session s, uint times)
        {
            lock (gate)
            {
                Fighter f;
                if (fighters.TryGetValue(s.Lid, out f) && f.Player == s && f.Ail != null && (f.Ail.Word & Ailments.Freeze) != 0) f.Ail.Shakes += (int)Math.Min(times, 100);
            }
        }

        /// <summary>A level up and a healing pad take the bad ones and lowered stats away (823D7384, 823C7A90). Called with the gate held; everyone in the block hears it at the clock's next step (0E09).</summary>
        void BadAilmentsGo(Fighter f) { if (f.Ail != null && f.Ail.Take(Ailments.Bad) != 0) f.AilTold = true; }

        static string NameOf(Fighter f) => f.Player?.Character?.Name ?? f.Enemy;

        /// <summary>A few times a second while anyone here has an ailment: what ran out, what burns.</summary>
        void AilStep()
        {
            try
            {
                var results = new List<byte[]>();
                var tell = new List<KeyValuePair<uint, uint[]>>();
                List<Session> all;
                lock (gate)
                {
                    long now = ailTime.ElapsedMilliseconds;
                    bool any = false, say = now - ailToldAt >= AilTellMs;
                    if (say) ailToldAt = now;
                    foreach (var kv in fighters.ToList())
                    {
                        var f = kv.Value;
                        if (f.Ail != null && f.Ail.Word == 0 && f.AilTold && f.Hp > 0) tell.Add(new KeyValuePair<uint, uint[]>(kv.Key, new[] { 0u, (uint)f.Hp }));
                        f.AilTold = false;
                        if (f.Ail == null || f.Ail.Word == 0) continue;
                        if (f.Player != null && !players.Contains(f.Player) && !magPartners.ContainsValue(f.Player)) { f.Ail = null; continue; }
                        if (f.Hp == 0) { f.Ail.Take(AllButDeath); continue; }
                        f.Ail.Take(Ailments.Death);
                        uint over = f.Ail.Over(now) | f.Ail.BreaksFree(now);
                        if (over != 0) results.Add(NobodysHit(kv.Key, f, 0, 0, EndFlags, over));
                        int given = f.Ail.Recovers(now, f.MaxHp);
                        if (given > 0 && f.Hp < f.MaxHp) f.Hp = Math.Min(f.MaxHp, f.Hp + given);      // told with the next word below
                        int burnt = f.Ail.Tick(now, f.Hp, f.MaxHp);
                        if (burnt > 0) { f.Hp -= burnt; results.Add(NobodysHit(kv.Key, f, burnt, TickStatus, TickFlags, 0)); }
                        if (say) tell.Add(new KeyValuePair<uint, uint[]>(kv.Key, new[] { f.Ail.Word, (uint)f.Hp }));
                        any |= f.Ail.Word != 0;
                    }
                    if (!any) { ailClock?.Dispose(); ailClock = null; }
                    all = players.ToList();
                }
                foreach (var o in all)
                {
                    foreach (var r in results) o.Conn.Send(AttackResult.Build(o.Lid, o.Gid, 1, r));
                    foreach (var t in tell) o.Conn.Send(StatusSet.Build(o.Lid, o.Gid, t.Key, 0, t.Value[0], t.Value[1]));
                }
            }
            catch (Exception e) { Log.Warn("ailments: " + e.Message); }
        }

        static byte[] NobodysHit(uint who, Fighter f, int damage, uint status, uint attack, uint ailments)
        {
            var r = new byte[ResultSize];
            r[0] = 1;
            W.U32(r, 4, (uint)damage);
            W.U32(r, 0x14, NoOne);
            W.U32(r, 0x18, who);
            W.U32(r, 0x34, status);
            W.U32(r, 0x38, f.Ail.Word);
            W.U32(r, 0x3C, (uint)f.Hp);
            W.U32(r, HitFlagsAt, attack);
            W.U32(r, HitFlagsAt + 4, ailments);
            return r;
        }

        /// <summary>Someone walks out: well again. Called with the gate held.</summary>
        void WellAgain(Session s)
        {
            Fighter f;
            if (!fighters.TryGetValue(s.Lid, out f) || f.Player != s || f.Ail == null) return;
            s.WasAiling |= f.Ail.Word != 0;
            f.Ail = null;
        }

        /// <summary>Their game may still have it on their own character: it is told, once that stands in the new place, that there is nothing.</summary>
        void TellWell(Session s)
        {
            if (!s.WasAiling) return;
            s.WasAiling = false;
            uint area = s.AreaNb;
            System.Threading.Tasks.Task.Delay(Math.Max(ZoneStart.HoldMs, ZoneStart.BlockHoldMs) + TellWellMs).ContinueWith(_ =>
            {
                if (s.AreaNb != area) return;
                Fighter f;
                uint hp, word;
                lock (gate) { f = FighterFor(s.Lid); if (f == null || f.Player != s) return; hp = (uint)f.Hp; word = f.Ail?.Word ?? 0; }
                s.Conn.Send(StatusSet.Build(s.Lid, s.Gid, s.Lid, 0, word, hp));
            });
        }
    }
}
