using System;
using System.Collections.Generic;

namespace PsuServer.Data
{
    /// <summary>
    /// A creature's attack on a player as Sega's own server works it out (added 2026-12-26: "Yes, all attacks", "certain attacks don't knock back you, just pay
    /// attention to the code"). Every attack has a row of its own in the creature's files (sheets/enemy_attacks.json): how strong, whether it can be evaded, and what
    /// it does to the one it hits. An attack without a row is worked out as before (Combat.Hit). damage_rules sega_enemy_hits 0: all of them are.
    /// This file is plain sums, so that tools/enemyhits can run it beside Sega's code (823AD088, 823AB410, 823AAE58, 823AB280).
    /// </summary>
    public static class EnemyHits
    {
        // an attack's flags (Param rows; 823AB818, 823AB410)
        public const uint Ailing = 0x2000, AilingAlways = 0x8000, AilingMask = 0x2200, KindMask = 0xC, Technic = 0xC, ReactionMask = 0x70, StrengthMask = 0x180, Heals = 0x400, Hits = 0x1200, NoMiss = 0x4000, NoDefence = 0x10000, Share = 0x40000, NoCritical = 0x140000;
        // the target's status word in the answer (S2C 0E07 +0x34) and what the player's game does with it (82244570, 82243788, the state table 82719EA0):
        // 0x80 a twitch, nothing stops; 0x100 falls and lies 1.5 seconds; 0x200 thrown back for a second, then gets up; 0x400 knocked over where they stand, then gets up.
        // None of them: a flinch, half a step back. The game itself leaves out a throw on someone who is lying or getting up, during an art that can't be stopped, and below 5% health.
        public const uint Twitch = 0x80, Down = 0x100, Thrown = 0x200, Over = 0x400, Low = 0x8000, High = 0x10000, Twitch2 = 0x2000000;
        public const uint Behind = 0x800, Left = 0x1000, SideA = 0x2000, SideB = 0x4000, FromBehind = SideA | SideB;
        const int Full = 0x10000, Quarter = 0x4000, Eighth = 0x2000, ThreeEighths = 0x6000, RollMax = 101, EvadeFactor = 10, Critical = 5;
        const float LuckShare = 0.025f, Scale = 0.2f, CriticalTimes = 1.5f, Hundredth = 0.01f;
        const uint TechnicBit = 0x80000000;

        /// <summary>One attack of one creature type, or one tier of a technic.</summary>
        public sealed class Row
        {
            public readonly uint Flags, Ailments;
            public readonly int Level;
            public readonly float Atp, Ata, Tp;
            public Row(uint flags, uint ailments, int level, float atp, float ata, float tp) { Flags = flags; Ailments = ailments; Level = level; Atp = atp; Ata = ata; Tp = tp; }
        }

        /// <summary>What a hit did: Damage as the game's own whole number, Status the bits that go with it (0 when it doesn't hurt).</summary>
        public struct Blow { public bool Missed, Critical; public int Damage; public uint Status; }

        public static bool IsTechnic(uint number) { return (number & TechnicBit) != 0; }
        public static int TechnicOf(uint number) { return (int)(number >> 16 & 0xFF); }      // 823D0F58
        public static int TechnicLevel(uint number) { return (int)(number >> 25 & 0x3F); }      // 823D0F68

        /// <summary>A technic's percent at a level: ten levels a tier, the last tier goes on (823E0B00).</summary>
        public static int Percent(int start, int growth, int level, int tier) { return Math.Max(0, Math.Min(0x7FFF, start + growth * (level - tier * 10))); }

        /// <summary>Where the blow came from, seen by the one it hits: their facing against the way to the attacker, a full turn is 0x10000 (823AB280).</summary>
        public static uint Direction(float fromX, float fromZ, float x, float z, ushort facing)
        {
            float dx = fromX - x, dz = fromZ - z;
            if (dx == 0 && dz == 0) return 0;
            int turn = (int)(short)(int)((float)Math.Atan2(dx, dz) * TurnsPerRadian) - (short)facing & 0xFFFF;
            if (turn > 0x8000) turn -= Full;
            uint status = 0;
            if (turn > Quarter || turn < -Quarter) status |= Behind;
            if (turn < 0) status |= Left;
            if (turn > Eighth || turn < -ThreeEighths) status |= SideA;
            if (turn > ThreeEighths || turn < -Eighth) status |= SideB;
            return status;
        }
        const float TurnsPerRadian = 10430.378f;

        /// <summary>What the attack does to the one it hurts, from its own row and nothing else (823AAE58).</summary>
        public static uint Reaction(uint flags)
        {
            uint keeps = (flags & 0x100000) != 0 ? 0x200000u : 0;      // doesn't wake a sleeper; no creature's attack has it
            return keeps | Effect(flags);
        }

        static uint Effect(uint flags)
        {
            switch (flags & ReactionMask)
            {
                case 0x10: return Twitch;
                case 0x20: return Down;
                case 0x30: return Over;
                case 0x40: return Thrown | ((flags & StrengthMask) == 0x80 ? Low : (flags & StrengthMask) == 0x100 ? High : 0);
                case 0x50: return Twitch2;
                default: return 0;
            }
        }

        /// <summary>
        /// The sum (823AB410). attack and accuracy: the creature's own, the row's share already in them; defence: DFP, for a technic MST; element: the factor of the two elements;
        /// helpless: frozen, asleep or stunned, which can't evade; percent: the mission rank's share of all creature damage, ours, 100 = Sega's. roll(n): a whole number from 0 to n - 1.
        /// </summary>
        public static Blow Strike(uint flags, int attack, int accuracy, int luck, float element, int defence, int evasion, int targetLuck, uint direction, bool helpless, int percent, Func<int, int> roll)
        {
            var blow = new Blow();
            if ((flags & Heals) != 0 || (flags & Hits) != Hits) return blow;      // it isn't one that hurts (healing, strengthening: 823AB818)
            float raw = (float)((float)attack * element);
            if ((flags & NoDefence) == 0) raw = (float)(raw - (float)defence);
            if ((flags & Share) != 0 || raw <= 0) return blow;      // a share of full health: no creature's attack has one (823AB4F4)
            if ((flags & NoMiss) == 0 && !helpless && (direction & FromBehind) != FromBehind)
                if (accuracy < 1 || roll(RollMax) <= evasion * EvadeFactor / accuracy) { blow.Missed = true; return blow; }
            if ((flags & NoCritical) == 0)
            {
                raw = (float)(raw * Scale);
                int chance = luck > targetLuck ? Critical + (int)(float)((float)(luck - targetLuck) * LuckShare) : Critical;
                if (roll(RollMax) < chance) { blow.Critical = true; raw = (float)(raw * CriticalTimes); }
            }
            if (percent != 100) raw = (float)(raw * percent * Hundredth);
            blow.Damage = (int)raw;
            uint reaction = blow.Damage > 0 ? Reaction(flags) : 0;
            if (reaction != 0) blow.Status = reaction | direction;
            return blow;
        }
    }
}
