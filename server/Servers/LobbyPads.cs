using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// Healing pads in missions (object type 50, TObjCureMachine; added 2026-12-25). While someone stands on one, their game says so at once and every 3 seconds (0F0A action 9,
    /// 821154F8: 3.0 s at 8200108C), naming its own player (and, on the leader's game, the computer partners) from +0x44 on, their number at +0x6B. The beta's own offline server
    /// (823C8410, case 0x32 -> 823C79B0): the player the message came from, if within 150 of the pad and not knocked out, gets 10% of full health (whole points, rounded down, never past
    /// full; 823D6310), hears 0111 kind 4 (Resta's light and sound on them, no number) and loses their statuses (823D63D8); at full health it says nothing. PP isn't touched, and a partner
    /// named gets nothing of their own. Healing by items and technics (Attack) is separate from this and untouched.
    /// </summary>
    public sealed partial class Lobby
    {
        public const int HealPad = 50;
        const int PadStoodOn = 9, PadWhoAt = 0x44, PadCountAt = 0x6B, PadMostNamed = 6;
        const int PadPercent = 10, PadHealed = 4;
        const float PadReach = 150;                              // 22500 at 8203C39C, squared
        const double PadEvery = 3, PadEarly = 0.75;              // seconds; a message that was held up on its way may come this much too soon, but the next one is still counted from when it was due
        const int PadSettings = 0x24, PadWaitMode = 1, PadGoneMode = 2, PadWaits = 4, PadGone = 0x14, PadFlags = 8;

        sealed class PadTurn { public DateTime Next; }
        static readonly ConditionalWeakTable<Session, PadTurn> padTurns = new ConditionalWeakTable<Session, PadTurn>();      // when each player's next heal is due, whatever block or pad

        sealed class Pad { public string Id; public float X, Y, Z; public byte[] Settings; }      // Settings: null = the server's own Map object, which waits for nothing (ZoneFiles.ThingBody)
        List<Pad> healPads;
        List<Pad> HealPads => healPads ?? (healPads = Zones.Things.Where(t => t.Place == map.Id && Zones.MapObjectKinds.Any(k => k.Id == t.Kind && k.ObjType == HealPad)).Select(t => new Pad { Id = t.Id, X = t.X, Y = t.Y, Z = t.Z })
            .Concat(Zones.LobbyObjects.Where(o => o.Place == map.Id).Concat(PlayObjects).Where(o => o.Type == HealPad).Select(o => new Pad { Id = o.Id, X = o.X, Y = o.Y, Z = o.Z, Settings = o.Params })).ToList());

        /// <summary>
        /// A list of map flags as the game reads it (82224120, 823A5580, 823A5998): FFFF is empty, n = flag n is on, 0x1000 + n = it is off, 0x2000 + n never holds. all: every one of
        /// them, or else any. A list with nothing in it: empty. Under gate.
        /// </summary>
        bool FlagsHold(byte[] b, int at, int count, bool all, bool empty)
        {
            bool some = false;
            for (int i = 0; i < count; i++)
            {
                int f = Be16(b, at + 2 * i);
                if (f == 0xFFFF || f >> 12 > 2) continue;
                bool holds = f >> 12 < 2 && flags.Contains(f & 0xFFF) == (f >> 12 == 0);
                if (all && !holds) return false;
                if (!all && holds) return true;
                some = true;
            }
            return some ? all : empty;
        }

        /// <summary>A pad is there while the flags it waits for hold and those it goes with don't (the pad's row in the map file). One with settings of another size does nothing (823C74E0). Under gate.</summary>
        bool PadShown(Pad pad)
        {
            var b = pad.Settings;
            if (b == null) return true;
            return b.Length == PadSettings && FlagsHold(b, PadWaits, PadFlags, b[PadWaitMode] != 0, true) && !FlagsHold(b, PadGone, PadFlags, b[PadGoneMode] != 0, false);
        }

        /// <summary>
        /// 0F0A from a healing pad. The game is not taken at its word: the sender must be in this block, up, named in the message, and within Sega's reach of a pad that is there now,
        /// and is healed once in 3 seconds however many messages come. The object's number in the message is not used: a player who came in later may number the block's objects differently
        /// (boxes and keys already gone are left out of their file). Everyone in the block hears the new health in the hit answer the game already takes it from (0E07), with no flags, so it draws no number.
        /// </summary>
        public void HealPadSays(Session s, byte[] p)
        {
            if (p.Length < ObjectEvent.Size || ObjectEvent.Action(p) != PadStoodOn || map.Kind != ZoneFiles.MissionKind) return;
            int named = p[PadCountAt];
            if (named < 1 || named > PadMostNamed || !Enumerable.Range(0, named).Any(i => R.U32(p, PadWhoAt + 4 * i) == s.Lid)) return;
            int given, left, full;
            Pad pad;
            List<Session> all;
            lock (gate)
            {
                var c = s.Character;
                if (c == null || !players.Contains(s)) return;
                pad = HealPads.Where(PadShown).Select(x => (Pad: x, Far: (c.X - x.X) * (c.X - x.X) + (c.Y - x.Y) * (c.Y - x.Y) + (c.Z - x.Z) * (c.Z - x.Z))).Where(x => x.Far < PadReach * PadReach).OrderBy(x => x.Far).Select(x => x.Pad).FirstOrDefault();
                if (pad == null) { Log.Info(c.Name + " says they stand on a healing pad, but none is there"); return; }
                var turn = padTurns.GetOrCreateValue(s);
                var now = DateTime.UtcNow;
                if (now.AddSeconds(PadEarly) < turn.Next) return;
                turn.Next = (turn.Next > now ? turn.Next : now).AddSeconds(PadEvery);
                var me = FighterFor(s.Lid);
                if (me != null && me.Hp > 0) BadAilmentsGo(me);      // Sega's pad takes the bad ones and lowered stats at every beat, full health or not; raised stats stay (823C7A90, 823D63D8 with 0; the user, 2026-12-26: 'Yes, like Sega')
                if (me == null || me.Hp <= 0 || me.Hp >= me.MaxHp) return;
                given = Math.Min((int)((long)me.MaxHp * PadPercent / 100), me.MaxHp - me.Hp);
                me.Hp += given;
                left = me.Hp; full = me.MaxHp;
                all = players.ToList();
            }
            var result = new byte[ResultSize];      // on themselves, as an item's
            result[0] = 1;
            W.U32(result, 4, (uint)given);
            W.U32(result, 0x14, s.Lid);
            W.U32(result, 0x18, s.Lid);
            W.U32(result, 0x2C, (uint)left);
            W.U32(result, 0x3C, (uint)left);
            foreach (var o in all) o.Conn.Send(AttackResult.Build(o.Lid, o.Gid, 1, result));
            s.Conn.Send(PlayerDownAnswer.Build(s.Gid, s.Gid, s.Lid, PadHealed, 0));
            Log.Info(s.Character.Name + " on healing pad " + pad.Id + ": +" + given + " health, " + left + " of " + full);
            Melty.Pass("pad-heal");
        }
    }
}
