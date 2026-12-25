using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// Portable 2 Infinity's own ranks for Clad 6's "(Infinity)" missions, and only for them (sheets/infinity_ranks.json, made from the PSP disc by
    /// tools/infinity_ranks.py; added 2026-12-25): C, B, A, S and the infinity sign in their names, C on top, and at the end the disc's own rating,
    /// Meseta and type points. Inside the server and in the database the hardest rank stays S2, so drops, saves and the Level Editor don't notice.
    /// </summary>
    public static class InfinityRanks
    {
        public sealed class Line { public string Label, Kind; public int Most, Least, Each; public int[] Of; }
        public sealed class Row { public string Mission; public int[] Bands; public int[][] Points, Meseta; public Line[] Lines; }

        static readonly Dictionary<string, Row> Rows = InfinityRankRows.Rows.GroupBy(r => r.Mission).ToDictionary(g => g.Key, g => g.First());

        public static Row Of(Counters.Mission m) => InfinityRankRows.On && m?.Group != null && Rows.TryGetValue(m.Group, out var r) && RankOf(m) >= 0 ? r : null;

        static int RankOf(Counters.Mission m) => Array.IndexOf(ImportedMissions.Ranks, m.Rank);

        /// <summary>A counter's list as the players see it. The rows it changes are copies: without a database the list holds the server's own.</summary>
        public static List<Counters.Mission> Shown(List<Counters.Mission> missions)
        {
            if (!missions.Any(m => Of(m) != null)) return missions;
            var shown = missions.Select(m => Of(m) is Row r ? Show(m, r) : m).ToList();
            if (!InfinityRankRows.CFirst) return shown;
            // each mission's ranks turned round in the places they have, so everything else keeps its own
            foreach (var g in shown.Select((m, i) => (m, i)).Where(x => Of(x.m) != null).GroupBy(x => x.m.Group).ToList())
                foreach (var (place, m) in g.Select(x => x.i).ToList().Zip(g.Select(x => x.m).OrderBy(RankOf).ToList(), (i, m) => (i, m))) shown[place] = m;
            return shown;
        }

        static Counters.Mission Show(Counters.Mission m, Row r)
        {
            int rank = RankOf(m);
            return new Counters.Mission {
                Id = m.Id, City = m.City, Group = m.Group, Rank = m.Rank, Title = m.Group + " " + (m.Rank == "S2" ? InfinityRankRows.Letter : m.Rank), Location = m.Location, Orders = m.Orders, ClearText = m.ClearText,
                Counter = m.Counter, Order = m.Order, Quest = m.Quest, RequiredLevel = m.RequiredLevel, EnemyLevel = m.EnemyLevel, Difficulty = m.Difficulty, PartyMin = m.PartyMin, PartyMax = m.PartyMax,
                Reward = InfinityRankRows.Rating ? r.Meseta[rank][3] : m.Reward, HpPercent = m.HpPercent, DamagePercent = m.DamagePercent, ExpPercent = m.ExpPercent };
        }

        /// <summary>The result window's labels for a mission rated the disc's way; null: mission_score's.</summary>
        public static IEnumerable<string> Labels(Counters.Mission m) => InfinityRankRows.Rating && Of(m) is Row r ? r.Lines.Select(l => l.Label) : null;

        public sealed class Rated { public Loot.Score Score; public int Meseta; }

        static readonly string[] Letters = { "C", "B", "A", "S" };

        /// <summary>
        /// The end of the mission as the disc rates it (088091C8, 08809014): each line its most points less so many for every one missed, the sum by the share of the
        /// time the player was there (088089F0), and the bands give the rating. seconds: since the first player came in. there: this player's own. null: not one of these missions.
        /// </summary>
        public static Rated Rate(Counters.Mission m, int defeated, int creatures, int knockouts, double seconds, double there)
        {
            var r = InfinityRankRows.Rating ? Of(m) : null;
            if (r == null) return null;
            int rank = RankOf(m);
            var s = new Loot.Score();
            foreach (var l in r.Lines)
            {
                int of = l.Of[rank], done = l.Kind == "time" ? (int)seconds : l.Kind == "defeated" ? defeated : knockouts;
                if (l.Kind == "defeated") { of = of > 0 ? Math.Min(of, creatures) : creatures; done = Math.Min(done, of); }        // our map may hold fewer than the disc's: nobody loses points for creatures that aren't there
                s.Lines.Add(new Loot.ScoreLine { Label = l.Label, Mode = l.Kind == "time" ? 0 : l.Kind == "defeated" ? 2 : 3, Total = of, Count = done, Points = Points(l, of, done) });
            }
            s.Party = s.Lines.Sum(l => l.Points);
            s.TimePercent = seconds <= 0 || seconds - there <= InfinityRankRows.LateSeconds ? 100 : (int)Math.Max(0, Math.Min(100, there / seconds * 100));
            s.Individual = s.Party * s.TimePercent / 100;
            int rating = 0;
            while (rating < 3 && s.Individual > r.Bands[rating]) rating++;
            s.Rank = new Zones.RankTime { Rank = Letters[rating], MissionPoints = r.Points[rank][rating] };
            return new Rated { Score = s, Meseta = r.Meseta[rank][rating] };
        }

        static int Points(Line l, int of, int done) => Math.Max(l.Least, Math.Min(l.Most, l.Most - (of - done) * l.Each));
    }
}
