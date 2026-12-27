using System;

namespace PsuServer.Data
{
    /// <summary>
    /// Burning, poison, freezing and the rest, as Sega's own server keeps them (added 2026-12-26: "certain attacks have status effects lets set those up"). One State belongs to one
    /// player, mag or creature. Which ailment an attack may give, at which level, stands in the attack's own row; how likely it takes, how long it stays, how much it burns and what ends it in
    /// the game's table (sheets/ailments.json). The server keeps the time; the games only show what they are told. Plain sums without the rest of the server, so that
    /// tools/psuteam/testailments can run them beside Sega's code (823AA9A8, 823AAD08, 823AA860, 823AA218, 823AA160, 823A9A98, 823AA438).
    /// </summary>
    public static class Ailments
    {
        public const uint Burn = 1, Poison = 2, Infection = 4, Shock = 8, Silence = 0x10, Freeze = 0x20, Sleep = 0x40, Stun = 0x80, Confusion = 0x100, Charm = 0x200, Death = 0x400, Recovery = 0x1000, Draining = 0x2000,
            AllDown = 0x40000, AllUp = 0x800000, Downs = 0x7C000, Ups = 0xF80000, Bad = 0x3C3FF, Helpless = Freeze | Sleep | Stun, Ticking = Burn | Poison | Infection;
        const int Bits = 14, Stats = 4, DownBit = 0xE, UpBit = 0x13, StatShift = 5;

        /// <summary>One level of one ailment: seconds, a tick every so many, how much, base chance, blows that end it, 1 = percent of full health.</summary>
        public sealed class Row { public readonly int Seconds, Every, Amount, Chance, Blows, Mode; public Row(int seconds, int every, int amount, int chance, int blows, int mode) { Seconds = seconds; Every = every; Amount = amount; Chance = chance; Blows = blows; Mode = mode; } }
        public sealed class StatRow { public readonly int Seconds, Chance; public readonly float Times; public StatRow(int seconds, float times, int chance) { Seconds = seconds; Times = times; Chance = chance; } }
        /// <summary>The game's table: Rows[ailment][level], KeptOutBy[ailment], Down and Up [stat][level]; the stats ATP, DFP, TP, ATA and EVP.</summary>
        public sealed class Table { public Row[][] Rows; public uint[] KeptOutBy; public StatRow[][] Up, Down; public int Second = 1000; }      // Second: how many steps of the clock a second has

        struct Run { public long End, Next, Step; public int Amount, Mode, Blows, Level; }

        public sealed class State
        {
            readonly Table table;
            public uint Immune;      // what never takes on them; a player's changes with their units
            public uint Word;      // what runs now, as the games hear it
            readonly Run[] runs = new Run[6];      // 0 the three that burn, 1 shock, 2 silence, 3 the five that stop you, 4 recovery, 5 draining (823AA058: +0x28, +0x40, +0x58, +0x70, +0xA0, +0xB8)
            readonly long[] statEnd = new long[5];
            readonly float[] times = { 1, 1, 1, 1, 1 };

            public State(Table table, uint immune) { this.table = table; Immune = immune; }

            static int RunOf(int ailment) { return ailment < 3 ? 0 : ailment < 5 ? ailment - 2 : ailment < 10 ? 3 : ailment - 8; }
            static uint GroupOf(int run) { return run == 0 ? 7u : run == 1 ? 8u : run == 2 ? 0x10u : run == 3 ? 0x3E0u : run == 4 ? 0x1000u : 0x2000u; }

            /// <summary>What a stat of theirs is worth now: 0 ATP, 1 DFP, 2 TP, 3 ATA and EVP.</summary>
            public float Times(int stat) { return times[stat]; }

            Row RowOf(int ailment, int level) { return ailment < table.Rows.Length && level >= 0 && level < table.Rows[ailment].Length ? table.Rows[ailment][level] : null; }
            bool Free(int ailment) { return ailment < table.KeptOutBy.Length && (Word & table.KeptOutBy[ailment]) == 0; }

            /// <summary>Whether it takes: base chance less the target's STA, as a share of the attacker's luck (823AA860).</summary>
            static bool Takes(int chance, int luck, int sta, Func<int, int> roll)
            {
                int dice = roll(100);
                return sta < chance && dice < ((chance - sta) * luck / 100 & 0xFFFF);
            }

            void Start(int ailment, Row row, int level, long now)
            {
                runs[RunOf(ailment)] = new Run { Level = level, Step = (long)row.Every * table.Second, Amount = row.Amount, End = now + (long)row.Seconds * table.Second, Next = now + (long)row.Every * table.Second, Blows = row.Blows, Mode = row.Mode };
            }

            /// <summary>What an attack may give (823AB000). True: something took. Death among it: the one hit is to fall at once.</summary>
            public bool Give(uint ailments, int level, int luck, int sta, bool always, long now, Func<int, int> roll)
            {
                bool took = Give1(ailments & ~Immune, level, luck, sta, always, now, roll);
                if ((Word & Death) != 0) return true;
                return Lower(ailments & ~Immune, level, luck, sta, always, now, roll) || took;
            }

            bool Give1(uint ailments, int level, int luck, int sta, bool always, long now, Func<int, int> roll)      // 823AA9A8
            {
                bool took = false;
                if ((ailments & Death) != 0 && Free(10))
                {
                    var row = RowOf(10, level);
                    if (row != null && (always || Takes(row.Chance, luck, sta, roll))) { Word |= Death; return true; }
                }
                for (int run = 0; run < 6; run++)
                {
                    uint group = GroupOf(run);
                    if ((ailments & group) == 0) continue;
                    for (int i = 0; i < Bits; i++)
                    {
                        uint bit = 1u << i;
                        if ((group & bit) == 0 || (ailments & bit) == 0 || !Free(i)) continue;
                        var row = RowOf(i, level);
                        if (row == null || !always && !Takes(row.Chance, luck, sta, roll)) continue;
                        Start(i, row, level, now);
                        Word = Word & ~group | bit;
                        took = true;
                        break;
                    }
                }
                return took;
            }

            bool Lower(uint ailments, int level, int luck, int sta, bool always, long now, Func<int, int> roll)      // 823AAD08
            {
                bool took = false;
                if ((ailments & AllDown) != 0) ailments |= Downs & ~AllDown;
                for (int i = 0; i < Stats; i++)
                {
                    if ((ailments & 1u << i + DownBit) == 0 || level < 0 || level >= table.Down[i].Length) continue;
                    var row = table.Down[i][level];
                    if (!always && !Takes(row.Chance, luck, sta, roll)) continue;
                    Change(i, row, now);
                    Word = (Word | 1u << i + DownBit) & ~(1u << i + UpBit);
                    took = true;
                }
                return took;
            }

            /// <summary>Strengthened, or a slow recovery started (823AA6D8): always takes.</summary>
            public bool Raise(uint ailments, int level, long now)
            {
                bool took = false;
                ailments &= ~Immune;
                if ((ailments & AllUp) != 0) ailments |= Ups & ~AllUp;
                for (int i = 0; i < Stats; i++)
                    if ((ailments & 1u << i + UpBit) != 0 && level >= 0 && level < table.Up[i].Length)
                    {
                        Change(i, table.Up[i][level], now);
                        Word = (Word | 1u << i + UpBit) & ~(1u << i + DownBit);
                        took = true;
                    }
                for (int i = 12; i < Bits; i++)
                {
                    var row = (ailments & 1u << i) != 0 ? RowOf(i, level) : null;
                    if (row == null) continue;
                    Start(i, row, level, now);
                    Word |= 1u << i;
                    return true;
                }
                return took;
            }

            void Change(int stat, StatRow row, long now) { times[stat] = row.Times; statEnd[stat] = now + (long)row.Seconds * table.Second; }

            /// <summary>Takes ailments away: the cures, and death with everything (823AA438). What was taken.</summary>
            public uint Take(uint ailments)
            {
                uint gone = ailments & Word;
                for (int run = 0; run < 6; run++) if ((gone & GroupOf(run)) != 0) runs[run] = new Run();
                for (int i = 0; i < Stats; i++) if ((gone & (1u << i + DownBit | 1u << i + UpBit)) != 0) { times[i] = 1; statEnd[i] = 0; }
                Word &= ~gone;
                return gone;
            }

            /// <summary>Those whose time is over, gone with this (823AA218).</summary>
            public uint Over(long now)
            {
                uint over = 0;
                for (int run = 0; run < 6; run++) if ((Word & GroupOf(run)) != 0 && runs[run].End >= 1 && now > runs[run].End) over |= Word & GroupOf(run);
                for (int i = 0; i < Stats; i++) if ((Word & (1u << i + DownBit | 1u << i + UpBit)) != 0 && now >= statEnd[i]) over |= Word & (1u << i + DownBit | 1u << i + UpBit);
                return Take(over);
            }

            /// <summary>What burns away now, or -1 when no tick is due. Never the last point of health (823AA160).</summary>
            public int Tick(long now, int hp, int full)
            {
                long sum = 0;
                bool due = false;
                if ((Word & Ticking) != 0) due |= Due(0, now, full, ref sum);
                if ((Word & Draining) != 0) due |= Due(5, now, full, ref sum);
                return !due ? -1 : (int)(sum >= hp ? hp - 1 : sum);
            }

            /// <summary>What a slow recovery gives now, or -1.</summary>
            public int Recovers(long now, int full) { long sum = 0; return (Word & Recovery) != 0 && Due(4, now, full, ref sum) ? (int)sum : -1; }

            bool Due(int run, long now, int full, ref long sum)      // 823A72D8
            {
                if (runs[run].Step == 0 || runs[run].Next >= now) return false;
                runs[run].Next += runs[run].Step;
                if (runs[run].Mode != 0 && runs[run].Mode != 1) return false;
                int amount = runs[run].Mode == 0 ? runs[run].Amount : (ushort)(long)(float)((float)((float)runs[run].Amount * (float)full) * 0.01f);
                sum += Math.Max(1, amount);
                return true;
            }

            public int Shakes;      // buttons a frozen player hit to get loose
            const int ShakesNeeded = 20, ShakeLeft = 2;

            /// <summary>Frozen, with 20 buttons hit: loose as soon as less than two seconds are left (823D6A20). What ended.</summary>
            public uint BreaksFree(long now)
            {
                if ((Word & Freeze) == 0) { Shakes = 0; return 0; }
                if ((runs[3].End - now) / table.Second >= ShakeLeft || Shakes < ShakesNeeded) return 0;
                Shakes = 0;
                return Take(Freeze);
            }

            /// <summary>A blow that hurt them: so many of them end a freeze, a sleep, a confusion (823A9A98). True: something ended.</summary>
            public bool Struck()
            {
                bool ended = false;
                for (int run = 0; run < 4; run++)
                {
                    if ((Word & GroupOf(run)) == 0 || runs[run].Blows == 0 || --runs[run].Blows != 0) continue;
                    runs[run] = new Run();
                    Word &= ~GroupOf(run);
                    ended = true;
                }
                return ended;
            }
        }
    }
}
