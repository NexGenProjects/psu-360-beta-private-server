using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// Dulk Fakis, second form (boss table rows 8 offline and 9 online), run as the game's own offline server runs it (TBossDulkFakis2Server 8203C064, tick
    /// 823C4330), added 2026-12-23. Four modes: on the ground facing the players (steps 1-0x12), chasing them (0x14-0x19), turned away outside the ring
    /// (0x1E-0x2C) and gone (0x33), after which it comes back at a random place of the ring (0x2F). Its body, its arms and its tail each have a clock of whole
    /// seconds: a step's length, then its cooldown. Whom a step is aimed at comes from a score kept for each player: far or near, behind it, the weakest, and
    /// a little luck. There is one message, 110E, its body big-endian (the game turns only the header round, 8220E590). The game's boss sends no 1102 or 1103;
    /// at every new step it says where it stands (1101). No death message: the dead flag in the hit's answer (0E07) starts it (8217F088).
    /// Changed: the offline server gives its first player 10-20 points at every choice (there that is the person, the others are partners) and never clears the
    /// scores; here nobody has them for nothing and each choice starts from none. Left out: the tail move of the chasing mode (823C2F00), which the game's own code can never reach.
    /// </summary>
    sealed partial class BossFight
    {
        readonly Fakis2 fakis2;     // null unless the row's style is fakis2

        sealed class Fakis2
        {
            enum Mode { Ground, Chase, Outside, Gone }
            const int Body = 0, Arms = 1, Tail = 2;                 // the three clocks and score tables
            const int Pause = 0x3E, None = -1;                      // Pause: a step of its own, 1 s, in which the game says where a turn or dash ended
            const int TurnA = 0x17, TurnB = 0x18, Dash = 0x19, Vanish = 0x33, Return = 0x2F, RoundA = 0x29, RoundB = 0x2A, RoundEnd = 0x2C, TailCast = 0x2E;
            const int FirstMove = 5, SceneWait = 12;                // 823C0E70; and how long a game's start scene (10 s) may hold up the fight
            const double PerDegree = 182.04443359375;               // 82001078

            /// <summary>ThinkDulkFakis2.ynr +0x10: each step's seconds, steps 0-0x3D (byte 0 of its entry).</summary>
            static readonly byte[] Seconds = { 0, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 4, 2, 2, 4, 4, 19, 3, 0, 6, 3, 2, 0, 0, 0, 0, 0, 0, 0, 5, 5, 3, 3, 3, 3, 3, 3, 3, 3, 3, 0, 0, 6, 6, 5, 6, 7, 5, 5, 9, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

            /// <summary>ThinkDulkFakis2.ynr +0x108: 109 pairs, {low, high}: a range to roll in, or a score and a limit, as each use below says.</summary>
            static readonly short[] Cfg =
            {
                0,20, 2,1, 2,20, 0,1, 0,2, 0,50, 0,2, 0,1, 0,1, -180,0,             // 0-9
                0,70, 0,95, 0,98, 0,30, 0,30, 0,1, 2,10, 0,1, 0,2, 0,1,             // 10-19
                0,10, 0,1, 0,40, 0,1, 0,80, 0,1, 0,10, 0,0, 1,2, 0,3,               // 20-29
                0,1, 0,2, 0,2, 0,1, 0,10, 1,2, 1,45, 2,20, 0,1, 0,2,                // 30-39
                -180,-45, 45,179, -90,90, -180,-45, 20,720, 135,540, 0,630, 0,540, 1,3, 0,25,       // 40-49
                1,1, 0,20, 1,2, 1,20, 2,20, 0,1, 0,2, 0,-2, 0,3, 0,3,               // 50-59
                -45,45, 3,3, 0,8, 0,30, 0,4, 0,1, 0,20, 15,135, 0,2, 0,-2,          // 60-69
                0,-1, 0,2, 0,40, 0,3, 12,135, 0,1, 0,0, 1,2, 1,2, 0,-1,             // 70-79
                0,2, 0,50, 0,2, 1,3, 0,0, 1,2, 0,1, 0,1, 0,2, 0,70,                 // 80-89
                3,3, 3,6, 0,1, 0,25, 0,0, 0,100, 0,1, 0,0, 1,2, 0,2,                // 90-99
                0,1, 0,2, 0,25, 0,3, 0,15, 0,25, 0,3, 3,8, 80,80,                   // 100-108
            };

            /// <summary>ThinkDulkFakis2.ynr +0x2BC: areas about the boss {left, near, right, far}, its facing the second axis.</summary>
            static readonly float[][] Areas =
            {
                new[] { -70f, 140, -20, 450 }, new[] { 20f, 140, 70, 450 }, new[] { -50f, 100, 50, 400 }, new[] { -50f, 0, 50, 150 },
                new[] { -40f, 0, 40, 170 }, new[] { -50f, -360, 50, 0 }, new[] { 50f, -360, 200, 0 }, new[] { -200f, -360, -50, 0 },
            };

            readonly BossFight fight;
            readonly DateTime made = DateTime.UtcNow;
            readonly float ring;
            readonly HashSet<ushort> ready = new HashSet<ushort>();     // the players whose start scene is over (1106)
            DateTime? asked;                                            // the first 1112
            bool begun;
            float backX, backZ;                                         // where the last return put it, until its next step
            ushort backDir;

            Mode mode;
            bool volley, armsDone, moved;                               // +60 a volley from the ground runs; +A0 the arms have had their turn; +A1 a turn or dash waits for its pause
            int last = None, target = None, second = None, turned;      // +78, +7C, +80 (seats), +84
            readonly int[] busy = new int[3], rest = new int[3];        // +88, +94: the second a clock's step, and its cooldown, are over
            int volleys, spun, rounds, shots, spells, specials, tails, turns, claws, slams, sweeps, dashes, circles, stomps, sides, outShots, outSpecials;     // +A2..+B2
            readonly Dictionary<int, int>[] scores = { new Dictionary<int, int>(), new Dictionary<int, int>(), new Dictionary<int, int>() };
            byte stepSeconds, restSeconds;                              // the message's +0x44, +0x45: kept from step to step, as the offline server's
            ushort extra;                                               // its +0x46

            public Fakis2(BossFight fight, float x, float z)
            {
                this.fight = fight; ring = (float)Math.Sqrt(x * x + z * z);
                busy[Body] = FirstMove;
            }

            int Now => (int)(DateTime.UtcNow - made).TotalSeconds;
            static int Lo(int i) => Cfg[2 * i];
            static int Hi(int i) => Cfg[2 * i + 1];
            int Roll(int i) => fight.dice.Next(Lo(i), Hi(i) + 1);           // 823C0D30
            bool Chance(int i) => fight.dice.Next(100) < Hi(i);             // 823C0CD8
            bool Free(int clock) => busy[clock] <= Now;                     // 823C0C38
            bool Rested(int clock) => rest[clock] <= Now;                   // 823C0C88
            void Busy(int clock, int secs) { busy[clock] = Now + secs; stepSeconds = (byte)secs; }
            void Rest(int clock, int secs) { rest[clock] = Now + secs; restSeconds = (byte)secs; }
            double Health => fight.maxHp <= 0 ? 100 : 100.0 * fight.place.BossHp((uint)fight.boss.HitFirst) / fight.maxHp;

            /// <summary>1112 from one game: the boss stands, its start scene may play.</summary>
            public void Asked() { if (asked == null) asked = DateTime.UtcNow; }

            /// <summary>1106 from one game: its start scene is over.</summary>
            public void Started(ushort lid) { ready.Add(lid); }

            /// <summary>
            /// Every half second. The fight begins when every player's scene is over, or 12 s after the boss was made ready: a game without the scene's file says
            /// 1106 only at the boss's death, and one still in it drops the message (82172ED8).
            /// </summary>
            public void Tick()
            {
                if (!begun)
                {
                    bool all = ready.Count > 0 && fight.place.Players.All(o => ready.Contains(o.Lid));
                    if (!all && (asked == null || (DateTime.UtcNow - asked.Value).TotalSeconds < SceneWait)) return;
                    begun = true;
                    Log.Info("boss " + fight.boss.Id + " starts its fight" + (all ? "" : ", not every game has said its scene is over"));
                }
                if (fight.place.BossHp((uint)fight.boss.HitFirst) <= 0) return;
                if (last == Return) { fight.X = backX; fight.Z = backZ; fight.Dir = backDir; }     // the 1101 that came with the return names the spot it left
                var marks = Marks();
                if (marks.Count == 0) return;
                int step = Pick(marks);
                if (step == None) return;
                Send(step);
                if (step != Pause) last = step;
            }

            /// <summary>The players it can go for: those on their feet, or everyone when nobody is.</summary>
            List<Mark> Marks()
            {
                var all = fight.Live();
                var up = all.Where(o => fight.place.BossHp(o.Lid) != 0).ToList();       // -1: a player nothing has hit yet
                return (up.Count > 0 ? up : all).Select(fight.MarkOf).ToList();
            }

            /// <summary>823C4250: the last of a mode's steps must be over, and rested, before the next mode's first.</summary>
            int Pick(List<Mark> m)
            {
                if ((last == 0x12 || last >= Return && last <= Vanish) && !(Free(Body) && Rested(Body))) return None;
                switch (mode)
                {
                    case Mode.Ground: return Ground(m);
                    case Mode.Chase: return Chase(m);
                    case Mode.Outside: return Outside(m);
                    default: return Back();
                }
            }

            // ---- whom it goes for ----

            void Score(int table, int seat, int points)
            {
                if (seat == None) return;
                scores[table].TryGetValue(seat, out int had);
                scores[table][seat] = Math.Max(0, had + points);
            }

            /// <summary>The first two of an order (the farthest, the nearest, the most turned away) get their points.</summary>
            void ScoreTop(int table, IEnumerable<Mark> order, int first, int next)
            {
                var two = order.Take(2).ToList();
                if (two.Count > 0) Score(table, two[0].Lid, first);
                if (two.Count > 1) Score(table, two[1].Lid, next);
            }

            void ScoreArea(int table, List<Mark> m, int area, int points) { foreach (var x in m.Where(x => In(x, area))) Score(table, x.Lid, points); }

            /// <summary>The player with the least health gets points once the boss's own is down to a share.</summary>
            void ScoreWeakest(int table, List<Mark> m, int i)
            {
                if (Health > Hi(i)) return;
                Score(table, m.OrderBy(x => { int hp = fight.place.BossHp((uint)x.Lid); return hp < 0 ? int.MaxValue : hp; }).First().Lid, Lo(i));
            }

            void ScoreLuck(int table, List<Mark> m, int i) { foreach (var x in m) Score(table, x.Lid, Roll(i)); }

            /// <summary>The highest score of the players there, a tie by lot (823BDC98). Then the scores start again (the offline server never clears them, so that
            /// whoever led once, there the first player, was its target for the whole fight).</summary>
            int Best(int table, List<Mark> m)
            {
                int top = m.Max(x => scores[table].TryGetValue(x.Lid, out int s) ? s : 0);
                var ties = m.Where(x => (scores[table].TryGetValue(x.Lid, out int s) ? s : 0) == top).ToList();
                scores[table].Clear();
                return ties[fight.dice.Next(ties.Count)].Lid;
            }

            static Mark Of(List<Mark> m, int seat) => m.FirstOrDefault(x => x.Lid == seat);
            static float AngleOf(List<Mark> m, int seat) => Of(m, seat)?.Angle ?? 0;       // 823C1300: 0 for nobody

            /// <summary>823C1408: is a player in one of the areas about the boss.</summary>
            bool In(Mark x, int area)
            {
                if (x == null) return false;
                double dir = fight.Dir * 2 * Math.PI / 65536, dx = x.X - fight.X, dz = x.Z - fight.Z;
                double side = Math.Cos(dir) * dx - Math.Sin(dir) * dz, ahead = Math.Cos(dir) * dz + Math.Sin(dir) * dx;
                var a = Areas[area];
                return a[0] < side && side < a[2] && a[1] < ahead && ahead < a[3];
            }

            // ---- the ground mode ----

            int Ground(List<Mark> m)        // 823C3B28
            {
                if (!Free(Body)) return None;
                bool limbs = !Free(Arms) || !Free(Tail) || !armsDone && Rested(Arms) && !Chance(5);
                if (!limbs) return GroundBody(m);
                int step = GroundArms(m);
                return step != None ? step : GroundTail(m);
            }

            int GroundBody(List<Mark> m)    // 823C2048
            {
                ScoreTop(Body, m.OrderByDescending(x => x.Dist), Hi(1), Lo(1));
                ScoreWeakest(Body, m, 2);
                Score(Body, target, Hi(3));
                ScoreLuck(Body, m, 4);
                target = Best(Body, m);
                armsDone = false;
                double hp = Health;
                int step;
                if (volley)
                {
                    if (volleys < Roll(6))
                    {
                        volleys++;
                        float a = AngleOf(m, target);
                        step = a < Lo(9) || a >= Hi(9) ? 0x10 : 0xF;
                    }
                    else { step = 0xD; volleys = 0; volley = false; }
                }
                else if (hp <= Hi(10) && spun == 0) { step = 0x11; turned = extra = 60; spun = 1; }
                else if (hp > Hi(11))
                {
                    if (hp <= Hi(12) && Roll(8) < rounds) { rounds = spun = 0; step = 0x12; mode = Mode.Chase; Rest(Arms, Seconds[0x12] + 1); }
                    else { volley = true; step = 0xC; rounds++; }
                }
                else if (rounds <= Roll(7)) { volley = true; step = 0xC; rounds++; }
                else { mode = Mode.Outside; step = hp > Hi(10) ? 0x31 : 0x32; rounds = spun = 0; }
                Busy(Body, Seconds[step]);
                return step;
            }

            int GroundArms(List<Mark> m)    // 823C2400
            {
                if (!Free(Arms) || !Rested(Arms)) return None;
                if (armsDone) { shots = spells = specials = 0; return None; }
                ScoreArea(Arms, m, 0, Hi(14));
                ScoreArea(Arms, m, 1, Hi(14));
                Score(Arms, second, Hi(15));
                ScoreWeakest(Arms, m, 16);
                Score(Arms, target, Hi(17));
                ScoreLuck(Arms, m, 18);
                target = Best(Arms, m);
                if (volley && shots > 2) { armsDone = true; shots = spells = specials = 0; return None; }
                int step = volley || Chance(19) ? ArmShot(m) : None;
                if (step == None) step = ArmSpell(m);
                if (step != None) Busy(Arms, Seconds[step]);
                return step;
            }

            int ArmShot(List<Mark> m)       // 823C1718: the arm on the target's side
            {
                var t = Of(m, target);
                int step = In(t, 0) ? 1 : In(t, 1) ? 2 : None;
                if (step != None) shots++;
                return step;
            }

            int ArmSpell(List<Mark> m)      // 823C17A0
            {
                var t = Of(m, target);
                if (Hi(20) <= spells || In(t, 0) || In(t, 1) || In(t, 2))
                {
                    if (Health <= Hi(22) && specials < Hi(23) && Chance(24)) { spells++; specials++; return 7; }
                    shots = spells = specials = 0;
                    Rest(Arms, Hi(25));
                    return None;
                }
                int step = new[] { None, 8, 5, 3, 6, 4 }[fight.dice.Next(6)];
                if (step == None) { shots = spells = specials = 0; Rest(Arms, Hi(21)); return None; }
                spells++;
                return step;
            }

            int GroundTail(List<Mark> m)    // 823C2628
            {
                if (volley) return None;
                if (armsDone) { tails = 0; return None; }
                if (!Free(Tail) || !Rested(Tail)) return None;
                if (tails >= Roll(32)) { Rest(Tail, Hi(33)); return None; }
                ScoreArea(Tail, m, 2, Hi(27));
                ScoreTop(Tail, m.OrderBy(x => x.Dist), Hi(28), Lo(28));
                Score(Tail, target, Hi(29));
                Score(Tail, second, Hi(30));
                ScoreLuck(Tail, m, 31);
                second = Best(Tail, m);
                tails++;
                int step = In(Of(m, second), 2) ? 0xE : TailCast;
                Busy(Tail, Seconds[step]);
                return step;
            }

            // ---- the chase ----

            int Chase(List<Mark> m)         // 823C3C00
            {
                if (!Free(Body)) return None;
                if (last == TurnA || last == TurnB)
                {
                    if (moved) { moved = false; Busy(Body, 1); return Pause; }
                    if (Roll(50) <= turns) return Gone();
                    if (turned != Hi(47)) turns = 0;                                    // only after a turn of 540 may it turn on
                    else
                    {
                        if (Of(m, target) == null) ChaseTarget(m);
                        float a = AngleOf(m, target);
                        int range = last == TurnB ? 40 : 41;
                        if (a >= Lo(range) && a <= Hi(range)) return Turn(m, a);
                    }
                    return Claws(m);
                }
                if (!Free(Arms)) return Claws(m);
                if (last == Dash && moved) { last = None; moved = false; turned = 0; Busy(Arms, 1); return Pause; }
                if (!armsDone && (!Rested(Arms) || !Chance(49))) return Claws(m);
                ChaseTarget(m);
                armsDone = false;                                                       // 823C2800
                float to = AngleOf(m, target);
                return to > Lo(42) && to < Hi(42) && Roll(48) <= turns ? Gone() : Turn(m, to);
            }

            void ChaseTarget(List<Mark> m)  // 823C2938
            {
                ScoreTop(Body, m.OrderByDescending(x => x.Dist), Hi(35), Lo(35));
                foreach (var x in m.Where(x => Math.Abs(x.Angle) >= Hi(36))) Score(Body, x.Lid, Lo(36));
                ScoreWeakest(Body, m, 37);
                Score(Body, target, Hi(38));
                ScoreLuck(Body, m, 39);
                target = Best(Body, m);
            }

            /// <summary>It leaves the arena for 3 to 8 seconds.</summary>
            int Gone()
            {
                Busy(Body, Seconds[Vanish]);
                turns = 0;
                mode = Mode.Gone;
                Rest(Body, Roll(107));
                return Vanish;
            }

            int Turn(List<Mark> m, float a)     // 823C1980: once round or more, sweeping what stands about it
            {
                int step = a < Lo(43) || a > Hi(43) ? TurnB : TurnA;
                double near = Lo(44) * 10;
                var t = Of(m, target);
                turned = t != null && t.Dist < near ? Hi(44) : Math.Abs(a) < Lo(45) ? Hi(46) : Hi(45);
                extra = (ushort)turned;
                turns++;
                moved = true;
                Busy(Body, (int)Math.Min(255, turned / 90.0 + 9));
                return step;
            }

            int Claws(List<Mark> m)         // 823C2A58
            {
                if (!Free(Arms) || !Rested(Arms)) { if (armsDone) last = None; return None; }
                if (!armsDone)
                {
                    ScoreTop(Arms, m.OrderByDescending(x => x.Dist), Hi(52), Lo(52));
                    foreach (var x in m.Where(x => Math.Abs(x.Angle) >= Hi(53))) Score(Body, x.Lid, Lo(53));        // the body's table, as in the game
                    ScoreWeakest(Arms, m, 54);
                    Score(Arms, target, Hi(55));
                    ScoreLuck(Arms, m, 56);
                    Score(Arms, second, Hi(57));
                    target = Best(Arms, m);
                    var t = Of(m, target);
                    float a = t.Angle;
                    if (In(t, 3) && Roll(58) <= claws) { claws++; Busy(Arms, Seconds[0x14]); return 0x14; }
                    if (In(t, 4) && Roll(59) <= slams) { slams++; Busy(Arms, Seconds[0x15]); return 0x15; }
                    if (a > Lo(60) && a < Hi(60) && dashes <= Roll(61))
                    {
                        // 823C1520: the way to the target less 80, shorter the more it stands to the side
                        double far = Math.Max(0, t.Dist - Hi(62) * 10) * (Math.Cos(a * Math.PI / 180) + 1) * 0.5;
                        turned = extra = (ushort)Math.Min(65535, far);
                        moved = true;
                        dashes++;
                        Busy(Arms, (int)Math.Min(255, turned * 0.02 + 1));
                        return Dash;
                    }
                    if (Roll(64) > sweeps)
                    {
                        if (Math.Abs(a) < Hi(63)) { Busy(Arms, Hi(65)); return Pause; }
                        sweeps++;
                        Busy(Arms, Seconds[0x16]);
                        return 0x16;
                    }
                    armsDone = true;
                }
                claws = slams = sweeps = dashes = 0;
                last = None;
                return None;
            }

            // ---- outside, turned away ----

            int Outside(List<Mark> m)       // 823C4078
            {
                if (Free(Body) && Rested(Body))
                {
                    if (last == RoundA || last == RoundB) { Busy(Body, Seconds[RoundEnd]); return RoundEnd; }
                    if (Free(Arms) && Free(Tail) && (armsDone || !Rested(Arms) || Chance(81))) return OutsideBody(m);
                }
                int step = OutsideArms(m);
                return step != None ? step : OutsideTail(m);
            }

            int OutsideBody(List<Mark> m)   // 823C31A0
            {
                ScoreTop(Body, m.OrderByDescending(x => x.Dist), Hi(77), Lo(77));
                ScoreTop(Body, m.OrderByDescending(x => Math.Abs(x.Angle)), Hi(78), Lo(78));
                Score(Body, target, Hi(79));
                ScoreLuck(Body, m, 80);
                target = Best(Body, m);
                armsDone = false;
                if (In(Of(m, target), 5) && stomps < Roll(82)) { stomps++; Busy(Body, Seconds[0x2B] + 2); return 0x2B; }
                if (circles < Roll(83))
                {
                    int back = unchecked((short)((int)(AngleOf(m, target) * PerDegree) - 0x8000));      // how far its back is from the target
                    turned = extra = (ushort)(Math.Abs(back) / PerDegree + 0.5);
                    int secs = (int)Math.Min(255, turned * 0.012962962500751019 + 1);
                    Busy(Body, secs);
                    Rest(Body, secs + 1);
                    circles++;
                    return back < 0 ? RoundA : RoundB;
                }
                stomps = circles = 0;
                mode = Mode.Chase;
                Busy(Body, Seconds[0x30]);
                return 0x30;
            }

            int OutsideArms(List<Mark> m)   // 823C3450
            {
                if (!Free(Arms) || !Rested(Arms)) return None;
                if (armsDone) { sides = outShots = outSpecials = 0; return None; }
                ScoreTop(Arms, m.OrderBy(x => x.Dist), Hi(85), Lo(85));
                ScoreArea(Arms, m, 7, Hi(86));
                ScoreArea(Arms, m, 6, Hi(86));
                Score(Arms, target, Hi(87));
                ScoreLuck(Arms, m, 88);
                target = Best(Arms, m);
                var t = Of(m, target);
                int step = None;
                if (Chance(89))
                {
                    if (sides >= Roll(90)) { armsDone = true; sides = outShots = outSpecials = 0; return None; }
                    step = In(t, 7) ? 0x27 : In(t, 6) ? 0x28 : None;
                    if (step != None) sides++;
                }
                if (step == None && Roll(91) > outShots && In(t, 7))
                {
                    outShots++;
                    spells++;       // as in the game: it shortens the ground mode's next round of technics
                    step = new[] { None, 0x23, 0x20, 0x1E, 0x21, 0x1F }[fight.dice.Next(6)];
                    if (step == None) { Rest(Arms, Hi(92)); sides = outShots = outSpecials = 0; return None; }
                }
                else if (step == None)
                {
                    if (Health <= Hi(93) && outSpecials < Roll(94) && Chance(95)) { step = 0x22; outShots++; outSpecials++; }
                    else { Rest(Arms, Hi(96)); outShots = outSpecials = 0; return None; }
                }
                Busy(Arms, Seconds[step]);
                return step;
            }

            int OutsideTail(List<Mark> m)   // 823C37D0
            {
                if (armsDone || !Free(Tail) || !Rested(Tail)) return None;
                if (!Chance(102)) { Rest(Tail, Hi(103)); return None; }
                ScoreTop(Tail, m.OrderByDescending(x => x.Dist), Hi(98), Lo(98));
                ScoreArea(Tail, m, 7, -Hi(99));
                ScoreArea(Tail, m, 6, -Hi(99));
                Score(Tail, second, Hi(100));
                ScoreLuck(Tail, m, 101);
                second = Best(Tail, m);
                if (!Chance(105) && Of(m, second).Dist >= Hi(104) * 10) { Busy(Tail, Seconds[TailCast]); return TailCast; }
                Rest(Tail, Hi(106));
                return None;
            }

            // ---- gone ----

            /// <summary>It comes back anywhere on the ring its gate stands on, facing the middle: the spot as the game itself works it out (821564B0).</summary>
            int Back()                      // 823C39B8
            {
                if (!Free(Body) || !Rested(Body)) return None;
                turned = extra = (ushort)fight.dice.Next(360);
                Busy(Body, Seconds[Return]);
                Rest(Body, Seconds[Return] + 1);
                mode = Mode.Ground;
                double a = extra * Math.PI / 180;
                backX = (float)(Math.Sin(a) * ring);
                backZ = (float)(-Math.Cos(a) * ring);
                backDir = unchecked((ushort)-(int)(extra * PerDegree));
                return Return;
            }

            /// <summary>110E to every game. The tail's steps are aimed at the second target.</summary>
            void Send(int step)
            {
                int at = step == TailCast || step == 0xE ? second : target;
                var b = new byte[16];
                W.U16Be(b, 4, Move);
                W.U16Be(b, 6, (ushort)step);
                W.U32Be(b, 8, unchecked((uint)at));
                b[0xC] = stepSeconds;
                b[0xD] = restSeconds;
                W.U16Be(b, 0xE, extra);
                foreach (var o in fight.place.Players) o.Conn.Send(Stamp(BossFakis2Move.Build(o.Gid, fight.id, b), o));
                Log.Info("boss " + fight.boss.Id + " " + mode.ToString().ToLowerInvariant() + " step " + step.ToString("X") + " at player " + at + ", " + stepSeconds + " s, " + extra);
            }
        }
    }
}
