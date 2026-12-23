using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// Dulk Fakis, first form (boss table rows 6 and 7), run as the game's own offline server runs it (TBossDulkFakis1Server 8203BD7C, tick 823BD868), added
    /// 2026-12-23. It stands at the arena's middle and never walks. Three things move at once, each with its own timer: the body (steps 3-11 and the two-armed
    /// strikes 0x1A-0x1F), the arm of hit part 2 (steps 0xC-0x12) and the arm of part 1 (0x13-0x19); below half its HP one tentacle comes out, below a
    /// quarter a second. Which move comes depends on where the players stand (eight areas of the floor). There is one message, 110C, its body big-endian
    /// (the game doesn't turn it round: 8220E590): u32 0, u16 kind (5), u16 step, u32 the target's number, u16 wind-up and u16 end seconds, u32 extra.
    /// The game's boss sends no 1102 or 1103, so the clock runs the fight. No death message: the dead flag in the hit's answer (0E07) starts it (8217F088).
    /// Not here: the hold of its trap (a status effect; the trap itself comes and closes), the moves that strip boosts, and what a hit on an arm or a
    /// tentacle gives back (the offline server gives back 75% and all of the damage; here every hit counts in full).
    /// </summary>
    sealed partial class BossFight
    {
        const int Fps = 60, FakisClockMs = 100, FirstMoveSeconds = 8, SceneWait = 12;
        const int ArmAUp = 2, ArmADown = 0x13, ArmBUp = 1, ArmBDown = 0xC;
        const int TrapSet = 0x21, TrapEnd = 0x22, TentacleOut = 0x23, TentacleStrike = 0x24, TentacleIn = 0x25;
        const int ReactNone = 0x26, ReactBody = 0x27, ReactArm = 0x28, ReactTentacle = 0x29, ReactTrap = 0x2A;
        const int ArmHpPercent = 10, TentacleHpPercent = 3, BigMoveHpPercent = 20;      // ThinkDulkFakis1.ynr +0x180, +0x184; +0x98
        const float ArmTurn = 54.613f;                                                    // 8203BDE0: an arm's aim, 0x4000 less this times the target's z

        /// <summary>ThinkDulkFakis1.ynr +0x10: each step's {seconds, wind-up seconds, end seconds}, steps 0-0x1F.</summary>
        static readonly byte[][] FakisSteps =
        {
            new byte[] { 0, 0, 0 }, new byte[] { 0, 0, 0 }, new byte[] { 0, 0, 0 }, new byte[] { 2, 0, 0 }, new byte[] { 3, 0, 1 }, new byte[] { 3, 0, 1 }, new byte[] { 3, 0, 1 }, new byte[] { 3, 0, 1 },
            new byte[] { 3, 0, 1 }, new byte[] { 5, 0, 0 }, new byte[] { 5, 0, 0 }, new byte[] { 6, 0, 0 }, new byte[] { 4, 120, 0 }, new byte[] { 5, 2, 2 }, new byte[] { 5, 2, 2 }, new byte[] { 5, 2, 2 },
            new byte[] { 5, 2, 2 }, new byte[] { 5, 2, 2 }, new byte[] { 5, 2, 2 }, new byte[] { 4, 120, 0 }, new byte[] { 5, 2, 2 }, new byte[] { 5, 2, 2 }, new byte[] { 5, 2, 2 }, new byte[] { 5, 2, 2 },
            new byte[] { 5, 2, 2 }, new byte[] { 5, 2, 2 }, new byte[] { 14, 3, 0 }, new byte[] { 14, 3, 0 }, new byte[] { 10, 5, 0 }, new byte[] { 10, 5, 0 }, new byte[] { 3, 1, 2 }, new byte[] { 3, 1, 5 },
        };

        /// <summary>ThinkDulkFakis1.ynr +0x100: the floor's areas {low x, low z, high x, high z}, bits 0-7; the last two are measured 30 degrees round (823BBFE0).</summary>
        static readonly float[][] FakisAreas =
        {
            new[] { -30f, 0, 30, 120 }, new[] { -100f, 0, 0, 120 }, new[] { 0f, 0, 100, 120 }, new[] { -100f, 100, 0, 230 }, new[] { 0f, 100, 100, 230 }, new[] { -100f, 230, 100, 350 },
            new[] { -150f, 0, -100, 350 }, new[] { 100f, 0, 150, 350 },
        };

        /// <summary>8203BDE8: where a tentacle can come out, 0-3 on one side, 4-7 on the other.</summary>
        static readonly float[][] FakisSpots = { new[] { 184f, 164 }, new[] { 152f, 200 }, new[] { 192f, 60 }, new[] { 186f, -13 }, new[] { -184f, 164 }, new[] { -152f, 200 }, new[] { -192f, 60 }, new[] { -186f, -13 } };

        /// <summary>An arm: its idle, down and first technic steps, the areas it looks for its target in, its HP and what it is doing.</summary>
        sealed class Arm { public int Up, Down, Tech, Near, Far, Step, Left, Hp, Casts, Target = -1, DownFor; }
        sealed class Tentacle { public int Spot = -1, Hp, Wait, Strikes; }

        sealed class Fakis
        {
            public Arm A = new Arm { Up = ArmAUp, Down = ArmADown, Tech = 0x14, Near = 4, Far = 0x10, Step = ArmAUp };       // hit part 1
            public Arm B = new Arm { Up = ArmBUp, Down = ArmBDown, Tech = 0xD, Near = 2, Far = 8, Step = ArmBUp };           // hit part 2
            public Tentacle[] Tentacles = { new Tentacle(), new Tentacle() };
            public int Step, Left, Target = -1, Area, FromRight, FromLeft, Centre, Lasers, Swings;     // the body's step, frames left in it, its target and the areas that one stands in, moves used since the last strike
            public bool Strike;                     // a two-armed strike is due as soon as body and arms are free
            public int Trap = -1, TrapWait = 3, TrapFrames;
            public float TrapX, TrapZ;
            public uint Extra;
            public DateTime Begins, Ran;
        }

        readonly Fakis fakis;

        Fakis NewFakis()
        {
            var now = DateTime.UtcNow;
            // the game drops what comes while the boss's entrance scene plays (82172ED8); the offline server waits 8 seconds more (823BAAA8)
            var begins = now.AddSeconds(FirstMoveSeconds + (ZoneFiles.SceneInGame(boss.Cutscene) ? SceneWait : 0));
            return new Fakis { Begins = begins, Ran = begins };
        }

        /// <summary>The offline server decides 60 times a second; the clock's tick runs the frames gone by since the last.</summary>
        void FakisTick()
        {
            var now = DateTime.UtcNow;
            if (now < fakis.Begins) return;
            if (!entered)
            {
                entered = true;
                fakis.A.Hp = fakis.B.Hp = maxHp * ArmHpPercent / 100;
                Log.Info("boss " + boss.Id + " fight begins (fakis1)");
            }
            int frames = Math.Min(Fps, (int)((now - fakis.Ran).TotalSeconds * Fps));
            fakis.Ran = frames == Fps ? now : fakis.Ran.AddSeconds(frames / (double)Fps);
            var players = Live().Where(o => place.BossHp(o.Lid) != 0).ToList();      // those not down (823B2538)
            if (players.Count > 0 && fakis.Target < 0) FakisAim(players, false);      // the offline server's first strike can go out with no target; ours has one
            for (int i = 0; i < frames && players.Count > 0; i++) FakisFrame(players);
        }

        int Percent() => maxHp > 0 ? 100 * place.BossHp((uint)boss.HitFirst) / maxHp : 100;

        /// <summary>One frame of 823BD868.</summary>
        void FakisFrame(List<Session> players)
        {
            var f = fakis;
            FakisTentacles(players);
            if (f.Trap >= 0 && ++f.TrapFrames > Fps) FakisTrapEnd();
            if (--f.Left < 1) f.Step = 0;
            foreach (var arm in new[] { f.B, f.A })
                if (arm.Step == arm.Down) arm.DownFor++;
                else if (--arm.Left < 1) arm.Step = arm.Up;
            FakisThink(players);
        }

        /// <summary>823BD6C8: a broken arm falls first; then a two-armed strike when it is due and everything is free; else the body and each arm choose.</summary>
        void FakisThink(List<Session> players)
        {
            var f = fakis;
            if (f.Step > 0x19) return;
            if (FakisArmFalls()) return;
            if (f.Step == 0 && (f.B.Step == f.B.Up || f.B.Step == f.B.Down) && (f.A.Step == f.A.Up || f.A.Step == f.A.Down))
            {
                if (!f.Strike && dice.Next(3) == 0) f.Strike = true;
                if (f.Strike && FakisStrike(players))
                {
                    f.FromLeft = f.FromRight = f.Centre = f.Swings = f.Lasers = f.A.Casts = f.B.Casts = 0;
                    FakisTrap(players);
                    f.Strike = false;
                    return;
                }
                f.Strike = false;
            }
            FakisBody(players);
            FakisArm(players, f.B, f.A);
            FakisArm(players, f.A, f.B);
        }

        bool FakisArmFalls()
        {
            foreach (var arm in new[] { fakis.B, fakis.A })
                if (arm.Step != arm.Down && arm.Hp < 0) { FakisMove(arm.Down, arm); arm.DownFor = 0; Log.Info("boss " + boss.Id + " arm down (step " + arm.Down + ")"); return true; }
            return false;
        }

        /// <summary>823BC4B8: the two-armed strike, or a body move in its place. True when a strike (0x1A-0x1F) went out, which starts the counts afresh.</summary>
        bool FakisStrike(List<Session> players)
        {
            var f = fakis;
            bool aDown = f.A.Step == f.A.Down, bDown = f.B.Step == f.B.Down;
            if (aDown && bDown)
            {
                if (dice.Next(3) == 0) { FakisMove(0x1E, null); return true; }
                return false;
            }
            FakisAim(players, true);
            bool strong = Percent() > BigMoveHpPercent;
            if (!strong && (f.Area & 7) != 0) { FakisMove(0x1F, null); return true; }
            if (!bDown)
            {
                if ((f.Area & 0x40) != 0 && dice.Next(3) > 0) { FakisMove(0x1C, null); return true; }
                if ((f.Area & 0xA) != 0) { FakisMove(FakisPick(0x1A), null); return true; }
            }
            if (!aDown)
            {
                if ((f.Area & 0x80) != 0 && dice.Next(3) > 0) { FakisMove(0x1D, null); return true; }
                if ((f.Area & 0x14) != 0) { FakisMove(FakisPick(0x1B), null); return true; }
            }
            if (strong)
                switch (dice.Next(8))
                {
                    case 1: FakisMove(0x1F, null); return true;
                    case 2: FakisMove(3, null); f.Swings++; return false;
                    case 3: FakisMove(4, null); return false;
                    case 4: FakisMove(7, null); return false;
                    case 5: FakisMove(5, null); return false;
                    case 6: FakisMove(8, null); return false;
                    case 7: FakisMove(6, null); return false;
                }
            FakisMove(0x1E, null);
            return true;
        }

        int FakisPick(int usual) { int r = dice.Next(5); return r == 1 ? 0x1F : r == 2 ? 0x1E : usual; }

        /// <summary>823BCAB0: the body's own moves: 9, 10 and 11 at players close by, 4-8 (each cast up to four times), 3 (twice); with none left a strike is due.</summary>
        void FakisBody(List<Session> players)
        {
            var f = fakis;
            FakisAim(players, false);
            if (f.Step != 0 || f.Strike) return;
            bool bothDown = f.A.Step == f.A.Down && f.B.Step == f.B.Down;
            if (!bothDown && (f.Area & 0x1F) != 0) { f.Strike = true; return; }
            if (bothDown || (f.Area & 0xE0) == 0)
            {
                if ((f.Area & 1) != 0 && f.FromLeft + f.FromRight >= 1)
                {
                    if (f.Centre < 1) { FakisMove(0xB, null); f.Centre++; } else f.Strike = true;
                    return;
                }
                if ((f.Area & 4) != 0)
                {
                    if (f.FromRight >= 1) { f.Strike = true; return; }
                    if (dice.Next(2) == 0) { FakisMove(0xA, null); f.FromRight++; return; }
                }
                if ((f.Area & 2) != 0)
                {
                    if (f.FromLeft >= 1) { f.Strike = true; return; }
                    if (dice.Next(2) == 0) { FakisMove(9, null); f.FromLeft++; return; }
                }
                if (f.Lasers < 4)
                {
                    int r = dice.Next(6);
                    if (r > 0) { FakisMove(new[] { 0, 4, 7, 5, 8, 6 }[r], null); f.Lasers++; return; }
                }
            }
            if (f.Swings < 2 && dice.Next(2) == 0) { FakisMove(3, null); f.Swings++; return; }
            f.Strike = true;
        }

        /// <summary>823BCFA0: an arm that is up casts (up to four times between strikes). One that has lain for its 120 seconds is up again: the game's file says
        /// so (0x78 in its step) and its server has the test, but never counts the seconds, so the count and the arm's new HP are this server's.</summary>
        void FakisArm(List<Session> players, Arm arm, Arm other)
        {
            var f = fakis;
            if (f.Strike) return;
            FakisArmAim(players, arm, other);
            if (arm.Step == arm.Down)
            {
                if (arm.DownFor < (FakisSteps[arm.Down][0] + FakisSteps[arm.Down][1]) * Fps) return;
                arm.Hp = maxHp * ArmHpPercent / 100;
                FakisMove(arm.Up, arm);
            }
            else if (arm.Step == arm.Up)
            {
                if (arm.Casts >= 4) { f.Strike = true; return; }
                if (dice.Next(2) != 0) return;      // the offline server looks here for boosts to strip from the target (steps 0x10-0x12, 0x17-0x19)
                FakisMove(arm.Tech, arm);
                arm.Casts++;
            }
        }

        /// <summary>823BBFE0: the areas a player stands in, as bits; the boss is the middle and looks along +z.</summary>
        int FakisAreaOf(Session o)
        {
            const float Cos = 0.8660254f, Sin = 0.5f;
            float x, z;
            FakisPlace(o, out x, out z);
            int bits = 0;
            for (int i = 0; i < FakisAreas.Length; i++)
            {
                float ax = i == 6 ? x * Cos - z * Sin : i == 7 ? x * Cos + z * Sin : x, az = i == 6 ? z * Cos + x * Sin : i == 7 ? z * Cos - x * Sin : z;
                var a = FakisAreas[i];
                if (ax > a[0] && ax < a[2] && az > a[1] && az < a[3]) bits |= 1 << i;
            }
            return bits;
        }

        /// <summary>A player's spot as the boss sees it: its own arena has it at 0, 0 looking along +z, so a gate elsewhere is measured back to that.</summary>
        void FakisPlace(Session o, out float x, out float z)
        {
            double turn = boss.Ry * Math.PI / 180;
            float dx = o.Character.X - boss.X, dz = o.Character.Z - boss.Z;
            x = (float)(dx * Math.Cos(turn) - dz * Math.Sin(turn));
            z = (float)(dx * Math.Sin(turn) + dz * Math.Cos(turn));
        }

        int FakisWeakest(List<Session> players) => Percent() > BigMoveHpPercent ? -1 : players.OrderBy(o => { int hp = place.BossHp(o.Lid); return hp < 0 ? int.MaxValue : hp; }).First().Lid;      // -1: never hurt here

        /// <summary>823BC7C8 / 823BC248: the body's target, the player with the most points (the first of those level), and the areas that player stands in.</summary>
        void FakisAim(List<Session> players, bool forStrike)
        {
            var f = fakis;
            bool bothDown = f.A.Step == f.A.Down && f.B.Step == f.B.Down;
            int weakest = bothDown || forStrike ? FakisWeakest(players) : -1, best = 0;
            Session chosen = players[0];
            foreach (var o in players)
            {
                int at = FakisAreaOf(o), points = 0;
                if (forStrike)      // each arm that is up looks to its own side; the trapped player counts most
                {
                    if (f.B.Step != f.B.Down) points += ((at & 0x40) != 0 ? 2 : 0) + ((at & 0xA) != 0 ? 1 : 0);
                    if (f.A.Step != f.A.Down) points += ((at & 0x80) != 0 ? 2 : 0) + ((at & 0x14) != 0 ? 1 : 0);
                    points += (o.Lid == f.Trap ? 3 : 0) + (o.Lid == weakest ? 2 : 0);
                }
                else if (bothDown) points = ((at & 7) != 0 ? 2 : 0) + ((at & 0x18) != 0 ? 1 : 0) + (o.Lid == f.A.Target ? 2 : 0) + (o.Lid == f.B.Target ? 2 : 0) + (o.Lid == weakest ? 2 : 0) + (o.Lid == f.Target ? 1 : 0);
                else points = ((at & 7) != 0 ? 30 : 0) + ((at & 0x18) != 0 ? 20 : 0);
                if (points > best) { best = points; chosen = o; }
            }
            f.Target = chosen.Lid;
            f.Area = FakisAreaOf(chosen);
        }

        /// <summary>823BCDC8: an arm's target: on its own side, not the other arm's, not the same one twice.</summary>
        void FakisArmAim(List<Session> players, Arm arm, Arm other)
        {
            int best = 0;
            Session chosen = players[0];
            foreach (var o in players)
            {
                int at = FakisAreaOf(o), points = ((at & arm.Near) != 0 ? 2 : 0) + ((at & arm.Far) != 0 ? 1 : 0) - (o.Lid == other.Target ? 2 : 0) - (o.Lid == arm.Target ? 1 : 0);
                if (points > best) { best = points; chosen = o; }
            }
            arm.Target = chosen.Lid;
        }

        /// <summary>823BD278: the tentacles: out for 3 strikes, 10-19 seconds apart, then in again; one beaten down stays away 45-89 seconds.</summary>
        void FakisTentacles(List<Session> players)
        {
            int hp = Percent();
            for (int i = 0; i < 2; i++)
            {
                var t = fakis.Tentacles[i];
                if (t.Spot >= 0 && t.Hp < 1) { FakisTentacleIn(i); t.Wait = (dice.Next(45) + 45) * Fps; }
                if (hp > (i == 0 ? 50 : 25)) continue;
                if (--t.Wait > 0) return;
                if (t.Spot < 0)
                {
                    int twin = fakis.Tentacles[1 - i].Spot;
                    t.Spot = twin >= 0 ? (1 - twin / 4) * 4 + dice.Next(4) : dice.Next(8);
                    t.Hp = Math.Max(1, maxHp * TentacleHpPercent / 100);
                    t.Strikes = 0;
                    FakisSend(TentacleOut, (uint)i, 0, 0, (uint)t.Spot);
                }
                else if (t.Strikes < 3)
                {
                    var spot = FakisSpots[i];
                    float x, z;
                    var far = players.OrderByDescending(o => { FakisPlace(o, out x, out z); return Sq(x - spot[0]) + Sq(z - spot[1]); }).First();
                    FakisSend(TentacleStrike, (uint)far.Lid, 1, 0x1E, (uint)i);
                    t.Strikes++;
                }
                else FakisTentacleIn(i);
                t.Wait = (dice.Next(10) + 10) * Fps;
            }
        }

        void FakisTentacleIn(int i) { fakis.Tentacles[i].Spot = -1; FakisSend(TentacleIn, (uint)i, 0, 0, 0); }

        /// <summary>823BB8B0: after a strike with nobody close, the trap comes up under one player; a second later it closes (823BD3E8: it holds one who has stayed,
        /// which this server has no status effect for).</summary>
        void FakisTrap(List<Session> players)
        {
            var f = fakis;
            if (f.Trap >= 0 || (f.Area & 7) != 0) return;
            if (f.TrapWait > 0) { f.TrapWait--; return; }
            f.Trap = players[dice.Next(players.Count)].Lid;
            f.TrapFrames = 0;
            FakisSend(TrapSet, (uint)f.Trap, 0, 0, 0);
        }

        void FakisTrapEnd() { fakis.Trap = -1; FakisSend(TrapEnd, 0xFFFFFFFF, 0, 0, 0); }

        /// <summary>823BBDF0: a body step (arm null) or an arm's: its target, its seconds, and for an arm the way it points.</summary>
        void FakisMove(int newStep, Arm arm)
        {
            var t = FakisSteps[newStep];
            int frames = (t[0] + t[1] + t[2]) * Fps, target = arm == null ? fakis.Target : arm.Target;
            if (arm == null) { fakis.Step = newStep; fakis.Left = frames; }
            else
            {
                arm.Step = newStep; arm.Left = frames;
                var o = Live().FirstOrDefault(p => p.Lid == target);
                float x, z;
                if (o != null) { FakisPlace(o, out x, out z); fakis.Extra = unchecked((uint)(0x4000 - (int)(z * ArmTurn))); }
            }
            FakisSend(newStep, unchecked((uint)target), t[1], t[2], fakis.Extra);
            Log.Info("boss " + boss.Id + " step " + newStep + " (" + frames / Fps + " s, target " + target + ")");
        }

        void FakisSend(int newStep, uint target, int windUp, int end, uint extra)
        {
            var b = new byte[20];
            W.U16Be(b, 4, Move); W.U16Be(b, 6, (ushort)newStep);
            W.U32Be(b, 8, target);
            W.U16Be(b, 0xC, (ushort)windUp); W.U16Be(b, 0xE, (ushort)end);
            W.U32Be(b, 0x10, extra);
            Broadcast(o => BossFakis1Move.Build(o.Gid, id, b));
        }

        /// <summary>After a batch of hits (0E00): the parts named wear down (arms 1 and 2, tentacles 3 and 4) and the boss flinches where the last one landed (823BA790,
        /// 823BD868). The damage is what the boss lost, shared among the batch's hits on it: Attack keeps no count by part.</summary>
        void FakisHits(byte[] p, int lost)
        {
            const int HitsAt = 0x38, HitSize = 0x50, TargetAt = 0x10, PartAt = 0x18, FlagsAt = 0x3C, Parts = 17;
            if (!entered || p == null || p.Length < HitsAt) return;
            var hits = new List<int>();
            for (int at = HitsAt; at + HitSize <= p.Length && hits.Count < R.U32(p, 0x2C); at += HitSize) hits.Add(at);
            hits = hits.Where(at => R.U32(p, at + TargetAt) >= boss.HitFirst && R.U32(p, at + TargetAt) <= boss.HitLast).ToList();
            if (hits.Count == 0 || lost <= 0) return;
            int part = 0;
            foreach (int at in hits)
            {
                uint named = R.U32(p, at + PartAt);
                part = named < Parts ? (int)named : 0;
                int share = lost / hits.Count;
                if (part == 1) fakis.A.Hp -= share;
                else if (part == 2) fakis.B.Hp -= share;
                else if (part == 3 || part == 4) fakis.Tentacles[part - 3].Hp -= share;
            }
            uint flags = R.U32(p, hits[hits.Count - 1] + FlagsAt), heavy = flags & 0x70, side = flags & 0x180;
            bool flinch = heavy == 0x20 || heavy == 0x30 || heavy == 0x40;
            if (part >= 5 && part <= 7) FakisSend(ReactTrap, 0xFFFFFFFF, 0, 0, 0);
            else if (part == 3 || part == 4) FakisSend(ReactTentacle, (uint)part, 0, 0, 0);
            else if (!flinch) FakisSend(ReactNone, 0xFFFFFFFF, 0, 0, 0);
            else if (part == 0) FakisSend(ReactBody, 0xFFFFFFFF, 0, 0, side == 0x80 ? 2u : side == 0x100 ? 1u : 0);
            else if (part <= 13) FakisSend(ReactArm, (uint)part, 0, 0, 0);
        }
    }
}
