using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// Portable 2 Infinity's Mission Discs (sheets/infinity_discs.json, added 2026-12-25): which disc has which boss, which of our missions that is, and the Code
    /// counter's place in Clad 6. A disc is known by its PSP number; until our game has random dungeons it opens the mission with its boss. Who may play what is
    /// worked out anew each time a list is asked for (Servers/CodeCounter.cs), so nothing has to follow a party's changes.
    /// </summary>
    public static class InfinityDiscs
    {
        public sealed class Boss { public int Number; public string Name, Mission; }

        public static readonly Counters.Row Counter = new Counters.Row { Id = "code-counter", City = "Clyez City", Name = "Clad 6\nCode Counter", Text = "Hand in Mission Discs\nand see the missions\nthey have opened.",
            List = "codes", Number = InfinityDiscRows.Counter, MissionsFrom = InfinityDiscRows.Counter, Background = 0, CursorX = 640, CursorY = 425 };

        static readonly Dictionary<int, Boss> Bosses = InfinityDiscRows.Bosses.ToDictionary(b => b.Number);
        static readonly Random Dice = new Random();

        /// <summary>The counter and its door join the tables, only while the sheet has them on.</summary>
        public static void Start()
        {
            if (!InfinityDiscRows.On || Counters.Rows.Any(r => r.Number == Counter.Number)) return;
            Counters.Rows = Counters.Rows.Concat(new[] { Counter }).ToArray();
            Zones.Doors = Zones.Doors.Concat(new[] { InfinityDiscRows.Door }).ToArray();
            Log.Info("mission discs: the Code counter is open in " + InfinityDiscRows.Door.Place + ", " + Playable().Count + " of " + InfinityDiscRows.Discs.Length + " discs open a mission here");
        }

        /// <summary>The boss a disc leads to, null for a number there is none of.</summary>
        public static Boss BossOf(int disc) => disc >= 0 && disc < InfinityDiscRows.Discs.Length && Bosses.TryGetValue(InfinityDiscRows.Discs[disc][1], out var b) ? b : null;

        static bool Here(Boss b) => b?.Mission != null && Counters.Missions.Any(m => m.Group == b.Mission);

        static List<int> Playable() => Enumerable.Range(0, InfinityDiscRows.Discs.Length).Where(n => Here(BossOf(n))).ToList();

        /// <summary>The disc in a bag, its number drawn the first time it is looked at; -1: it is something else.</summary>
        public static int NumberIn(BagItem item)
        {
            if (!InfinityDiscRows.On || (uint)item.Code != InfinityDiscRows.Item) return -1;
            if (item.Disc > 0 && Here(BossOf(item.Disc - 1))) return item.Disc - 1;
            var all = Playable();
            if (all.Count == 0) return -1;
            lock (Dice) item.Disc = all[Dice.Next(all.Count)] + 1;
            return item.Disc - 1;
        }

        /// <summary>Does the end of an (Infinity) mission rated S bring a disc? The chances are the sheet's.</summary>
        public static bool Won(Counters.Mission m, string rating, Random dice)
        {
            int rank = m == null ? -1 : Array.IndexOf(ImportedMissions.Ranks, m.Rank);
            return InfinityDiscRows.On && rating == "S" && rank >= 0 && InfinityRanks.Of(m) != null && dice.NextDouble() * 100 < InfinityDiscRows.Chance[rank];
        }

        public static string TitleOf(Boss b) => string.Format(InfinityDiscRows.Title, b.Name);

        static Boss BossTitled(string group) => InfinityDiscRows.On ? InfinityDiscRows.Bosses.FirstOrDefault(b => b.Mission != null && TitleOf(b) == group) : null;

        public static bool IsOpened(string group) => BossTitled(group) != null;

        /// <summary>The menu of a counter that a mission opened by a disc stands in (0: it is another mission).</summary>
        public static int MenuOf(Counters.Row counter, string group) => counter.Number == InfinityDiscRows.AtCounter && IsOpened(group) ? InfinityDiscRows.Menu : 0;

        /// <summary>The missions these discs open, a line of ranks for each boss, made from the counter's own missions.</summary>
        public static List<Counters.Mission> Opened(IEnumerable<int> discs, List<Counters.Mission> missions)
        {
            var list = new List<Counters.Mission>();
            foreach (var b in discs.Select(BossOf).Where(b => b?.Mission != null).GroupBy(b => b.Number).Select(g => g.First()).OrderBy(b => b.Number))
                foreach (var m in missions.Where(x => x.Group == b.Mission))
                    list.Add(Named(m, TitleOf(b), TitleOf(b) + m.Title.Substring(Math.Min(m.Title.Length, m.Group.Length))));
            return list;
        }

        /// <summary>The mission itself, as it is played: its own name for drops and rating, the disc's in what the players read.</summary>
        public static Counters.Mission Played(Counters.Mission m) => m != null && BossTitled(m.Group) is Boss b ? Named(m, b.Mission, m.Title) : m;

        static Counters.Mission Named(Counters.Mission m, string group, string title) => new Counters.Mission {
            Id = m.Id, City = m.City, Group = group, Rank = m.Rank, Title = title, Location = m.Location, Orders = m.Orders, ClearText = m.ClearText, Counter = m.Counter, Order = m.Order, Quest = m.Quest,
            RequiredLevel = m.RequiredLevel, EnemyLevel = m.EnemyLevel, Difficulty = m.Difficulty, PartyMin = m.PartyMin, PartyMax = m.PartyMax, Reward = m.Reward, HpPercent = m.HpPercent, DamagePercent = m.DamagePercent, ExpPercent = m.ExpPercent };
    }
}
