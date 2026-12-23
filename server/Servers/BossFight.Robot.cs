using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// The robot style (added 2026-12-23): Adahna Degahna and Magas Maggahna, run as the beta's own offline server classes run them (TBossAdahnaDegahnaServer
    /// 823BF958 / 823BF2F8 / 823BF688 / 823BFB10; Magas's differs only in the numbers of its robot_forms row). The game makes the boss as its gate loads
    /// (1105), asks to start (1112 / 1113), plays its start scene and says so with 1106. Three seconds after everyone has, the server sends the first move
    /// (110F or 1110): a step, the player it is aimed at, and the spot it goes to. The step's own seconds later it picks the next; no game reports a move's
    /// end. There is no death message: the game drops the boss when a hit's result says it is dead (0E07 status 0x20000).
    /// Not ported: the barrier of the charge (defence flags 0x3F while it lasts) and the parts' own defence, which would need Lobby.Attack.
    /// </summary>
    sealed partial class BossFight
    {
        const int RobotBodySize = 0x5C, HitsFrom = 0x38, HitEntry = 0x50, SpecialBand = 3;
        const double FirstMoveWait = 3, StartedAtMost = 20;     // the offline server's 3 s; and how long one player's slow start scene may hold up the others

        readonly Zones.RobotForm robot;
        readonly HashSet<ushort> started = new HashSet<ushort>();       // the players whose start scene has ended (1106)
        readonly Dictionary<ushort, int> threat = new Dictionary<ushort, int>();        // hits each player has landed on it
        readonly List<DateTime> weakHits = new List<DateTime>();
        DateTime firstStarted, allStarted, movedAt, chargeEnds, staggeredAt;
        Zones.RobotMove now;
        byte[] robotBody;
        float centreX, centreY, centreZ, goalX, goalY, goalZ;
        int phase, chargeHp, finals;
        bool charged;

        int HpPercent(int hp) => maxHp <= 0 ? 0 : (int)((long)hp * 100 / maxHp);

        /// <summary>1106: this player's game has played the boss's start scene; from here on it takes moves.</summary>
        void RobotStarted(ushort lid)
        {
            if (robot == null || dead || entered) return;
            if (started.Count == 0) { firstStarted = DateTime.UtcNow; centreX = goalX = X; centreY = goalY = Y; centreZ = goalZ = Z; }
            started.Add(lid);
        }

        void RobotTick()
        {
            var time = DateTime.UtcNow;
            if (!entered)
            {
                if (started.Count == 0) return;
                if (allStarted == default(DateTime) && place.Players.All(x => started.Contains(x.Lid))) allStarted = time;
                bool all = allStarted != default(DateTime) && (time - allStarted).TotalSeconds >= FirstMoveWait;
                if (!all && (time - firstStarted).TotalSeconds < StartedAtMost) return;
                entered = true;
                RobotNext();
                return;
            }
            int hp = place.BossHp((uint)boss.HitFirst);
            if (hp <= 0) return;
            if (phase < robot.Phases.Length && HpPercent(hp) <= robot.Phases[phase])
            {
                phase++;
                Log.Info("boss " + boss.Id + " phase " + phase + " at " + HpPercent(hp) + "% health");
                if (robot.PhaseSteps[phase - 1] >= 0) RobotResend(robot.PhaseSteps[phase - 1]);
            }
            if (charged && time >= chargeEnds) { charged = false; RobotResend(robot.ChargeEndStep); }
            if ((time - movedAt).TotalSeconds >= now.Seconds) RobotNext();
        }

        /// <summary>The next move (823BF2F8): what must follow the last one, else a weighted roll over the rows of its health phase and the target's distance.</summary>
        void RobotNext()
        {
            int hp = place.BossHp((uint)boss.HitFirst), last = now == null ? -1 : now.Step;
            if (last == robot.ChargeStep && chargeHp - hp < robot.ChargeDamage)      // too little damage while it charged
            {
                charged = true;
                chargeEnds = DateTime.UtcNow.AddSeconds(robot.ChargeSeconds);
                RobotSend(Special(robot.ChargeRow));
                return;
            }
            if (last == robot.GoneStep) { RobotSend(Special(robot.GoneRow)); return; }
            if (robot.FinalRow >= 0 && last != robot.ChargeStep && finals < robot.FinalTimes && HpPercent(hp) <= (finals == 0 ? robot.FinalFirst : robot.FinalAgain))
            {
                finals++;
                RobotSend(Special(robot.FinalRow));
                return;
            }
            var live = Live();
            if (live.Count == 0) { movedAt = DateTime.UtcNow; return; }
            var target = RobotTarget(live);
            double far = Flat(target.Character.X - goalX, target.Character.Z - goalZ);
            int band = far < robot.Bands[0] ? 0 : far < robot.Bands[1] ? 1 : 2;
            var rows = Zones.RobotMoves.Where(m => m.Boss == robot.Boss && m.Phase == phase && m.Band == band && !(charged && m.Step == robot.ChargeStep)).ToList();
            int roll = dice.Next(rows.Sum(m => m.Weight));
            RobotSend(rows.First(m => (roll -= m.Weight) < 0), target);
        }

        Zones.RobotMove Special(int order) => Zones.RobotMoves.First(m => m.Boss == robot.Boss && m.Band == SpecialBand && m.Order == order);

        static double Flat(double x, double z) => Math.Sqrt(x * x + z * z);

        /// <summary>Whoever has hit it most, or anyone when nobody has (and now and then anyway, where its row says so).</summary>
        Session RobotTarget(List<Session> live)
        {
            var most = live.OrderByDescending(x => Threat(x.Lid)).First();
            if (Threat(most.Lid) == 0 || dice.Next(100) < robot.RandomTarget) return live[dice.Next(live.Count)];
            if (robot.ThreatFades) threat[most.Lid] = Threat(most.Lid) - 1;
            return most;
        }

        int Threat(ushort lid) => threat.TryGetValue(lid, out int hits) ? hits : 0;

        /// <summary>Where a step ends (823BF688): some stay, some go anywhere, the others go to the middle of the players, or near it when they are close together.</summary>
        void RobotGoal(int next, List<Session> live)
        {
            if (robot.StaySteps.Contains(next) || live.Count == 0) return;
            if (robot.RoamSteps.Contains(next)) { goalX = centreX + Spread(robot.Roam); goalZ = centreZ + Spread(robot.Roam); goalY = centreY; return; }
            float x = live.Average(o => o.Character.X), z = live.Average(o => o.Character.Z);
            var farthest = live.OrderByDescending(o => Flat(o.Character.X - goalX, o.Character.Z - goalZ)).First().Character;
            if (Flat(farthest.X - x, farthest.Z - z) < robot.Together)
            {
                if (dice.Next(100) < 30) { x = centreX + Spread(robot.Elsewhere); z = centreZ + Spread(robot.Elsewhere); }
                else { x += Spread(robot.Beside); z += Spread(robot.Beside); }
            }
            goalX = x; goalY = centreY; goalZ = z;
        }

        float Spread(float reach) => (float)((dice.NextDouble() * 2 - 1) * reach);

        /// <summary>One move to every game: step, up to three players by seat, the row's ten numbers, the spot (the other two spots stay 0).</summary>
        void RobotSend(Zones.RobotMove move, Session target = null)
        {
            var live = Live();
            if (target == null && live.Count > 0) target = RobotTarget(live);
            RobotGoal(move.Step, live);
            var b = new byte[RobotBodySize];
            W.U32(b, 0, (uint)move.Step);
            W.U32(b, 4, target == null ? uint.MaxValue : target.Lid);
            if (move.Step == robot.PairStep && live.Count > 0)
            {
                W.U32(b, 8, live[dice.Next(live.Count)].Lid);
                W.U32(b, 0xC, live[dice.Next(live.Count)].Lid);
            }
            for (int i = 0; i < 5; i++) { W.U32(b, 0x10 + 4 * i, unchecked((uint)move.Ints[i])); W.F32(b, 0x24 + 4 * i, move.Floats[i]); }
            W.F32(b, 0x38, goalX); W.F32(b, 0x3C, goalY); W.F32(b, 0x40, goalZ);
            now = move; robotBody = b; movedAt = DateTime.UtcNow;
            if (move.Step == robot.ChargeStep) chargeHp = place.BossHp((uint)boss.HitFirst);
            RobotBroadcast();
            Log.Info("boss " + boss.Id + " move " + move.Id + " (step " + move.Step + ", " + move.Seconds + " s)");
        }

        /// <summary>The running move's message again under another step: the move goes on, its clock too.</summary>
        void RobotResend(int newStep)
        {
            if (robotBody == null) return;
            W.U32(robotBody, 0, (uint)newStep);
            RobotBroadcast();
            Log.Info("boss " + boss.Id + " step " + newStep + " within its move");
        }

        void RobotBroadcast()
        {
            foreach (var o in place.Players)
                o.Conn.Send(Stamp(boss.Kind == 5 ? BossMagasMove.Build(o.Gid, id, robotBody) : BossAdahnaMove.Build(o.Gid, id, robotBody), o));
        }

        /// <summary>The hits a game reports (0E00), after Lobby.Attack has counted them: who it goes for, and the stagger of enough hits on its weak place (823BFB10).</summary>
        public void Struck(Session s, byte[] p)
        {
            lock (gate)
            {
                if (robot == null || dead || s.Character == null || place.BossHp((uint)boss.HitFirst) <= 0) return;
                var time = DateTime.UtcNow;
                int count = (int)Math.Min(AttackHit.Count(p), 64);
                for (int i = 0, at = HitsFrom; i < count && at + HitEntry <= p.Length; i++, at += HitEntry)
                {
                    uint from = R.U32(p, at + 0xC), to = R.U32(p, at + 0x10);
                    if (to < boss.HitFirst || to > boss.HitLast || from >= boss.HitFirst && from <= boss.HitLast) continue;
                    threat[s.Lid] = Threat(s.Lid) + 1;
                    if (R.U32(p, at + 0x18) == robot.WeakPart) weakHits.Add(time);
                }
                weakHits.RemoveAll(x => (time - x).TotalSeconds > robot.WeakSeconds);
                if (!entered || charged || weakHits.Count < robot.WeakHits || (time - staggeredAt).TotalSeconds < robot.StaggerWait) return;
                weakHits.Clear();
                staggeredAt = time;
                RobotSend(Special(robot.StaggerRow));
            }
        }
    }
}
