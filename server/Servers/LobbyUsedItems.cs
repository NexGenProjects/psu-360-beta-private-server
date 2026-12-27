using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>The Scape Doll, and the traps a player lays (added 2026-12-26).</summary>
    public sealed partial class Lobby
    {
        const int ProtranserJob = 9, ProtranserLuck = 250, TrapLevels = 100, TrapPercent = 100, TrapTenths = 10;

        /// <summary>The trap a hit names: 0 when it is none of theirs. It may be the last one of its stack, and something else may have been used since.</summary>
        uint LaidTrap(Session s, uint weapon)
        {
            uint code;
            if (s?.Character == null || weapon == NoWeapon || !UsedItems.On(combat)) return 0;
            if (s.Laid.TryGetValue(weapon, out code)) return code;
            return (uint)(s.Character.Items.FirstOrDefault(i => (uint)i.Id == weapon && (uint)i.Code >> 24 == TrapItem)?.Code ?? 0);
        }

        /// <summary>
        /// What a trap of a player's does to a creature (823A8BF8, then the sum every hit goes through, 823AB410): stronger with their level and in steps with their LUCK, a Protranser's own LUCK counted
        /// as 250; the creature's DFP counts, it can't be evaded. Nothing to a player. Until now it did no damage at all. Its status and the fall are PlayerAilment's.
        /// </summary>
        Combat.Outcome TrapBlow(Session s, Fighter t, uint code)
        {
            (int Power, bool PastDefence) row;
            if (t.Player != null || !Zones.PlayerTraps.TryGetValue(code, out row)) return new Combat.Outcome();
            int luck = BagFile.JobOf(s.Character) == ProtranserJob ? ProtranserLuck : BagFile.StatsOf(s.Character, 0).Luck;
            int strength = (int)((float)((float)(luck / TrapPercent) + 1f) * (float)(BagFile.ShownLevel(s.Character) + TrapLevels) * (float)row.Power / TrapTenths);
            var against = StatsOf(t, 0);
            var blow = EnemyHits.Strike(EnemyHits.Hits | EnemyHits.NoMiss | (row.PastDefence ? EnemyHits.NoDefence : 0), Math.Min(strength, short.MaxValue), 0, TrapPercent, 1, against.Dfp, against.Evp, against.Luck, 0, false, TrapPercent, dice.Next);
            return new Combat.Outcome { Damage = blow.Damage, Critical = blow.Critical };
        }

        const byte DollShows = 2;      // what a doll shows as it is used: the item's kind of use (823E1618), read by the others' games (821DB478)

        /// <summary>
        /// A player lies down and has a Scape Doll: Sega's server uses it for them (823D6E58: 823D81A0 counts them, 823D9810 takes one and tells the use, 823D6248 fills their health and takes the
        /// fall away), and they are not asked whether to go back to the lobby. False: no doll, or they are not down here.
        /// </summary>
        public bool DollRaises(Session s)
        {
            if (!UsedItems.On(combat) || s.Character == null) return false;
            List<Session> all;
            uint hp;
            Func<Session, byte[]> used;
            lock (gate)
            {
                Fighter f;
                if (!fighters.TryGetValue(s.Lid, out f) || f.Player != s || f.Hp > 0) return false;
                var items = s.Character.Items;
                int slot = items.FindIndex(i => (uint)i.Code == UsedItems.ScapeDoll && i.Count > 0);
                if (slot < 0) return false;
                var doll = items[slot];
                if (--doll.Count <= 0) items.Remove(doll);
                f.Hp = f.MaxHp;
                f.Ail?.Take(uint.MaxValue);
                hp = (uint)f.Hp;
                all = players.ToList();
                used = o => ItemActionReply.Build(o.Lid, o.Gid, s.Gid, s.Lid, (byte)slot, ActUseItem, DollShows, 0, (uint)doll.Id, new byte[BagFile.EquipBytes]);
            }
            foreach (var o in all) { o.Conn.Send(used(o)); o.Conn.Send(StatusSet.Build(o.Lid, o.Gid, s.Lid, 0, 0, hp)); }
            storage.Save(s.Account);
            Log.Info(s.Character.Name + " was down: a Scape Doll raises them, " + hp + " HP, " + Has(s.Character, UsedItems.ScapeDoll) + " left");
            Melty.Pass("scape-doll");
            return true;
        }
    }
}
