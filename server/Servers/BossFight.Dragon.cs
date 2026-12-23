using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// The dragon bosses' own think (added 2026-12-23, Zoal Goug): the move choice of TBossDragonServerBase, for a boss with a sheets/dragon_forms.json row.
    /// TBossNewdaizDragonServer (vtable 8203BAE4) is TBossParmDragonServer (8203BA54) but for its packet (823B64D8: 110D, De Ragan's 1109 body) and its think
    /// file: 823B6A58 / 823B68D0 / 823B6650 are 823B61E8 / 823B6060 / 823B5DE0 again. A dragon with no row there (De Ragan) keeps BossFight.Next's random move.
    /// </summary>
    sealed partial class BossFight
    {
        const int Enrage = 10, Air = 15;        // move types: 10 (counted, 823B5CC0) and the air attack, whose motions are the air lists
        const float IdleSeconds = 5f;           // 8200A718, when no move fits (823B5990)

        const int BothHeads = 2;                // part_mode of De Ragnus (TBossDualHeadDragonServer): the head list is one head's, the body list the other's, both always play (added 2026-12-23)
        Zones.DragonForm dragon;                // null: no own think in the sheets
        int enrageLeft, enrageWait;

        /// <summary>Steps 11, 12, 13 and 15 are flown (823B63F8): their points are the air ones and their aim is not dropped to the floor.</summary>
        static bool Flown(int type) { return type >= 11 && type <= 13 || type == Air; }

        /// <summary>823B6A58 / 823B68D0: from group n after a move of type n, first_group after the entrance, the first move whose conditions pass and whose
        /// target rule finds a target; none: step 15 or 0 (as the last one tried flies or not) for 5 s.</summary>
        void DragonNext()
        {
            int group = kind == Move ? step : dragon.FirstGroup;
            var moves = Zones.BossMoves.Where(m => m.Boss == boss.Moves).ToList();
            if (!moves.Any(m => m.Group == group)) group = 0;
            picks++;
            if (enrageWait > 0) enrageWait--;
            var players = Live().Select(MarkOf).ToList();
            var marks = new[]
            {
                players.OrderBy(m => m.Dist).FirstOrDefault(), players.OrderByDescending(m => m.Dist).FirstOrDefault(), players.FirstOrDefault(m => m.Lid == targetLid),
                players.OrderByDescending(m => Math.Abs(m.Angle)).FirstOrDefault(), players.OrderBy(m => Math.Abs(m.Angle)).FirstOrDefault(),
            };
            int lastTried = 0;
            foreach (var m in moves.Where(x => x.Group == group).OrderBy(x => x.Order))
            {
                if (m.Conditions.Length > 0 && !DragonAllowed(m, marks) || !DragonConditions(m, marks)) continue;
                lastTried = m.Type;
                int target = -1;
                if (!DragonTarget(m, players, marks, ref target)) continue;
                targetLid = target;
                if (m.Flag == 1) picks = 0;
                else if (m.Flag == 3) enrageWait = 0;
                DragonAim(m.Type, players);
                Send(Move, (ushort)m.Type, m.F1, m.Seconds, DragonSteps(m));
                if (m.Type == ToggleParts && partMode != BothHeads) partMode ^= 1;      // not De Ragnus (823B54B0)
                else if (m.Type == PartsOff && partMode != BothHeads) partMode = 0;
                else if (m.Type == Enrage && enrageLeft > 0 && enrageWait == 0) { enrageWait = dragon.EnrageWait; enrageLeft--; }
                Log.Info("boss " + boss.Id + " move " + m.Id + " (type " + m.Type + ", " + m.Seconds + " s, target " + target + ", point " + point + ", pick " + picks + ")");
                return;
            }
            targetLid = -1;
            int idle = Flown(lastTried) ? Air : 0;
            DragonAim(idle, players);
            Send(Move, (ushort)idle, 0, IdleSeconds, new List<float[]>());
            Log.Info("boss " + boss.Id + " no move fits in group " + group + ": step " + idle + " for " + IdleSeconds + " s");
        }

        /// <summary>823B5CC0: steps 1, 2, 3, 6 and 11-14 need the nearest player for target rules 1, 2, 4-10 and a current target for 3, 11, 12; step 10 its count. Asked with each condition, so a move with none skips it.
        /// (Step 2's own arena test, 823B3588, is not ported: no move of Zoal Goug's is a step 2.)</summary>
        bool DragonAllowed(Zones.BossMove m, Mark[] marks)
        {
            if (m.Type == Enrage) return enrageLeft > 0 && enrageWait == 0;
            if (!(m.Type >= 1 && m.Type <= 3 || m.Type == 6 || m.Type >= 11 && m.Type <= 14)) return true;
            if (m.Target == 1 || m.Target == 2 || m.Target >= 4 && m.Target <= 10) return marks[0] != null;
            if (m.Target == 3 || m.Target == 11 || m.Target == 12) return marks[2] != null;
            return true;
        }

        /// <summary>823B5DE0 / 823B6650: every condition {value, kind, sense} must pass (sense 0 at least, 1 at most, 2 equal, 3 not equal); kind 0 passes the rest.</summary>
        bool DragonConditions(Zones.BossMove m, Mark[] marks)
        {
            foreach (var c in m.Conditions)
            {
                float refv = c[0], v; int k = (int)c[1], sense = (int)c[2];
                if (k == 0) return true;
                if (k <= 15)        // 1-5 distance, 6-10 angle, 11-15 angle either way, to the nearest, farthest, current, widest and straightest player
                {
                    var r = marks[(k - 1) % 5];
                    if (r == null) return false;
                    if (k <= 5) { v = r.Dist; refv *= 10; } else v = k <= 10 ? r.Angle : Math.Abs(r.Angle);
                }
                else if (k == 16) { if (marks[2] == null) return false; continue; }
                else if (k == 17) { if (marks[0] == null) return false; continue; }
                else if (k == 18) { v = point; refv -= 1; }
                else if (k == 19) v = maxHp > 0 ? 100f * place.BossHp((uint)boss.HitFirst) / maxHp : 100f;
                else if (k == 20) v = (float)(dice.NextDouble() * 100);
                else if (k == 21) v = picks;
                else if (k == 22) { if (enrageWait == 0) return false; continue; }
                else if (k == 23) { if (partMode == 0) return false; continue; }
                else continue;
                if (!(sense == 0 ? v >= refv : sense == 1 ? v <= refv : sense == 2 ? v == refv : sense == 3 && v != refv)) return false;
            }
            return true;
        }

        /// <summary>823B48D8's target rules: 0 the stored point, 1-5 a measured player, 6 a random one, 7-14 the nearest (odd) or farthest (even) arena point to the
        /// nearest, farthest or current player or to the boss itself, not straight behind it, 15 a random other point, 16 the move's own, 17 the next one.
        /// False: the move is skipped (rule 7 is so when it finds one, as in the game).</summary>
        bool DragonTarget(Zones.BossMove m, List<Mark> players, Mark[] marks, ref int target)
        {
            int rule = m.Target;
            if (rule == 0) return true;
            if (rule <= 5) { if (marks[rule - 1] != null) target = marks[rule - 1].Lid; return true; }
            if (rule == 6) { if (players.Count == 0) return false; target = players[dice.Next(players.Count)].Lid; return true; }
            if (rule > 17) return false;
            var points = Flown(m.Type) ? dragon.AirPoints : dragon.GroundPoints.Select(g => new[] { g[0], 0f, g[1] }).ToArray();
            int n = points.Length, chosen;
            if (n == 0) return rule == 7 || rule >= 16;
            if (rule <= 14)
            {
                var from = rule <= 12 ? marks[(rule - 7) / 2] : null;
                float fx = rule > 12 ? X : from?.X ?? 0, fz = rule > 12 ? Z : from?.Z ?? 0;      // a player record not filled in is at 0, 0 (823B3CC8)
                var near = Enumerable.Range(0, n).Where(i => i != point && Math.Abs((int)Rel(points[i][0] - X, points[i][2] - Z)) < 28672)
                    .OrderBy(i => Sq(points[i][0] - fx) + Sq(points[i][2] - fz)).ToList();
                if (rule == 7) { if (near.Count == 0) return true; point = near[0]; return false; }
                if (near.Count == 0) return false;
                chosen = rule % 2 == 1 ? near[0] : near[near.Count - 1];
            }
            else if (rule == 15) { chosen = dice.Next(n); if (chosen == point) chosen = (chosen + 1) % n; }
            else chosen = (rule == 16 ? m.Point : point + 1) % n;
            point = chosen;
            aimX = points[chosen][0]; aimY = points[chosen][1]; aimZ = points[chosen][2];
            return true;
        }

        /// <summary>1104 before the move (823B3BB8): the target player's spot, else the stored point; mask bit 0 drops it to the floor for a step on the ground.</summary>
        void DragonAim(int type, List<Mark> players)
        {
            var t = players.FirstOrDefault(p => p.Lid == targetLid);
            float x = t?.X ?? aimX, y = t?.Y ?? aimY, z = t?.Z ?? aimZ;
            Broadcast(o => { var p = BossAim.Build(o.Gid, id, x, y, z); if (!Flown(type)) W.U16(p, 0x3A, 1); return p; });
        }

        /// <summary>The motions: steps 0 and 4 merge the head, body and tail lists (823B5630, Steps); step 15 has the air list its body number names, sent as
        /// the body's (823B4CA0); the others have none.</summary>
        List<float[]> DragonSteps(Zones.BossMove m)
        {
            if (m.Type == 0 || m.Type == 4) return Steps(m);
            var air = m.Type == Air ? Zones.BossMotions.FirstOrDefault(x => x.Boss == boss.Moves && x.Part == 3 && x.Index == m.Body) : null;
            return air == null ? new List<float[]>() : air.Steps.Select(s => new[] { s[0], 1f, s[1] }).OrderBy(s => s[0]).Take(Slots).ToList();
        }
    }
}
