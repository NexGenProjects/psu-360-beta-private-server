using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// A boss fight, run the way the beta's own offline server runs it (TBossParmDragonServer, MODLOG "0.6.72" and "0.6.73"). The boss's gate makes it in
    /// every player's game (C2S 1105), asks to start (1112, answered 1113) and reports the boss ready (1102 kind 1); the server then sends its entrance (1109,
    /// kind 1). After that the boss only moves when told: each game reports a finished move (1103 {u32, kind, step}), and once every player has (or
    /// report_wait has passed since the first) the server sends the next move, picked from group n of boss_moves after a move of type n (group 0 after the
    /// entrance), with an aim (1104) at one player first. Hits on it go through Lobby.Attack like any creature's (Lobby.AddBoss); at 0 HP the server sends
    /// kind 3, its death, which the gate turns into flag_defeat.
    /// </summary>
    sealed class BossFight
    {
        const int ActionSize = 0x64, Slots = 10;
        const ushort Entrance = 1, Death = 3, Move = 5;
        const int ToggleParts = 5, PartsOff = 0x10;    // move types that change which motion lists play (823B61E8)

        readonly Zones.Boss boss;
        readonly Lobby place;
        readonly byte[] id;
        readonly Random dice = new Random();
        readonly HashSet<ushort> reported = new HashSet<ushort>();
        readonly object gate = new object();
        readonly Timer clock;
        uint seq;
        ushort kind, step;
        int partMode;
        bool entered, dead;
        DateTime sentAt, firstReport;
        float seconds;

        public float X, Y, Z;

        BossFight(Zones.Boss boss, Lobby place, byte[] id)
        {
            this.boss = boss; this.place = place; this.id = id;
            partMode = boss.PartMode;
            clock = new Timer(_ => Tick(), null, 500, 500);
        }

        public bool Dead { get { return dead; } }

        /// <summary>The gate has made the boss (1105: its 12-byte name, then where it stands). Its health comes from the mission's creature level + level_bonus.</summary>
        public static BossFight Made(Lobby place, byte[] p)
        {
            var boss = Zones.Bosses.FirstOrDefault(b => b.Place == place.Map.Id);
            if (boss == null) return null;
            var f = new BossFight(boss, place, R.Bytes(p, 0x2C, 12));
            if (p.Length >= 0x44) { f.X = R.F32(p, 0x38); f.Y = R.F32(p, 0x3C); f.Z = R.F32(p, 0x40); }
            int level = ZoneFiles.EnemyLevelOf(place.Map.Quest) + boss.LevelBonus;
            var rates = new Zones.Enemy { Id = boss.Id, Name = boss.Id, AtpLow = 0.9f, HpRate = boss.HpRate, AtpRate = boss.AtpRate, DfpRate = boss.DfpRate, AtaRate = boss.AtaRate,
                EvpRate = boss.EvpRate, LuckRate = boss.LuckRate, ExpRate = boss.ExpRate };
            var row = Combat.AtLevel(rates, Math.Max(2, level));
            place.AddBoss((uint)boss.HitFirst, (uint)boss.HitLast, row);
            Log.Info("boss " + boss.Id + " made at " + f.X + "," + f.Y + "," + f.Z + ": level " + level + ", HP " + place.BossHp((uint)boss.HitFirst));
            return f;
        }

        public bool Names(byte[] p) { return p.Length >= 0x38 && R.Bytes(p, 0x2C, 12).SequenceEqual(id); }

        /// <summary>1102: the boss's state in one game. Kind 1 (started by its gate, waiting) gets the entrance, once.</summary>
        public void Ready(ushort reportedKind)
        {
            lock (gate)
            {
                if (reportedKind != Entrance || entered || dead) return;
                entered = true;
                Send(Entrance, 0, 0, 0, new List<float[]>());
                Log.Info("boss " + boss.Id + " entrance sent");
            }
        }

        /// <summary>1103: one game's boss finished a move. The next comes when all have, or report_wait after the first.</summary>
        public void Finished(ushort lid, ushort doneKind, ushort doneStep)
        {
            lock (gate)
            {
                if (dead || !entered || doneKind != kind || doneStep != step) return;
                if (reported.Count == 0) firstReport = DateTime.UtcNow;
                reported.Add(lid);
                if (reported.Count >= place.Players.Count) Next();
            }
        }

        /// <summary>After each batch of hits: at 0 HP the boss dies in every game.</summary>
        public void AfterHits()
        {
            lock (gate)
            {
                if (dead || place.BossHp((uint)boss.HitFirst) != 0) return;
                dead = true;
                clock.Dispose();
                Send(Death, 0, 0, 0, new List<float[]>());
                Log.Info("boss " + boss.Id + " defeated, death sent");
                place.BossDefeated();
            }
        }

        public void Stop() { lock (gate) { dead = true; clock.Dispose(); } }

        void Tick()
        {
            lock (gate)
            {
                if (dead) return;
                if (place.Players.Count == 0) { Stop(); return; }
                if (!entered) return;
                var now = DateTime.UtcNow;
                if (reported.Count > 0 && (now - firstReport).TotalSeconds >= boss.ReportWait) Next();
                else if (reported.Count == 0 && (now - sentAt).TotalSeconds >= seconds + boss.MoveWait) Next();     // no game reported: keep the fight going
            }
        }

        /// <summary>The next move: group n after a move of type n, group 0 after the entrance (823B61E8); one of its moves at random (the offline server tests each move's conditions, not ported).</summary>
        void Next()
        {
            int group = kind == Move ? step : 0;
            var moves = Zones.BossMoves.Where(m => m.Boss == boss.Id && m.Group == group).ToList();
            if (moves.Count == 0) moves = Zones.BossMoves.Where(m => m.Boss == boss.Id && m.Group == 0).ToList();
            var move = moves[dice.Next(moves.Count)];
            Aim();
            Send(Move, (ushort)move.Type, move.F1, move.Seconds, Steps(move));
            if (move.Type == ToggleParts) partMode ^= 1;
            else if (move.Type == PartsOff) partMode = 0;
            Log.Info("boss " + boss.Id + " move " + move.Id + " (type " + move.Type + ", " + move.Seconds + " s)");
        }

        /// <summary>The move's motions: each part's list merged by time, the head left out in part mode 0 and the body in part mode 1 (823B5630).</summary>
        List<float[]> Steps(Zones.BossMove move)
        {
            var steps = new List<float[]>();
            int[] lists = { move.Head, move.Body, move.Tail };
            for (int part = 0; part < 3; part++)
            {
                if (part == (partMode == 0 ? 0 : 1)) continue;
                var list = Zones.BossMotions.FirstOrDefault(m => m.Boss == boss.Id && m.Part == part && m.Index == lists[part]);
                if (list == null) continue;
                foreach (var s in list.Steps) steps.Add(new[] { s[0], part, s[1] });
            }
            return steps.OrderBy(s => s[0]).Take(Slots).ToList();
        }

        /// <summary>1104: where the boss aims, a player's spot in slot 0.</summary>
        void Aim()
        {
            var players = place.Players.Where(x => x.Character != null).ToList();
            if (players.Count == 0) return;
            var c = players[dice.Next(players.Count)].Character;
            foreach (var o in place.Players) o.Conn.Send(Stamp(BossAim.Build(o.Gid, id, c.X, c.Y, c.Z), o));
        }

        void Send(ushort newKind, ushort newStep, float f1, float secs, List<float[]> steps)
        {
            var a = new byte[ActionSize];
            W.U32(a, 0, (uint)steps.Count);
            W.F32(a, 4, f1);
            W.F32(a, 8, secs);
            W.U32(a, 0xC, seq++);
            W.U16(a, 0x10, newKind);
            W.U16(a, 0x12, newStep);
            for (int i = 0; i < steps.Count; i++)
            {
                W.F32(a, 0x14 + i * 8, steps[i][0]);
                a[0x18 + i * 8] = (byte)steps[i][1];
                a[0x19 + i * 8] = (byte)steps[i][2];
            }
            kind = newKind; step = newStep; seconds = secs;
            reported.Clear();
            sentAt = DateTime.UtcNow;
            foreach (var o in place.Players) o.Conn.Send(Stamp(BossMove.Build(o.Gid, id, a), o));
        }

        static byte[] Stamp(byte[] p, Session o) { W.U16(p, 8, o.Lid); return p; }
    }
}
