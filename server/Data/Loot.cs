using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Data
{
    /// <summary>
    /// The loot tables. Players get the ones built in. With sheets_dir in dev.ini the sheets themselves are read every time,
    /// so a change on the flow chart counts the next time an instance is made, with no rebuild.
    /// </summary>
    public static class Loot
    {
        public const string EnemySheet = "enemy_drops", BoxSheet = "box_drops", RewardSheet = "mission_rewards";
        public const int RewardsGiven = 3;
        public static string SheetsDir = "";

        /// <summary>What one instance plays with: taken when it's made, so a change on the chart reaches the next instance, not this one.</summary>
        public sealed class Copy
        {
            public List<Zones.Drop> Enemy, Box;
            public List<Zones.Reward> Rewards;
        }

        public static Copy TakeCopy()
        {
            return new Copy { Enemy = Rows(EnemySheet), Box = Rows(BoxSheet), Rewards = RewardRows() };
        }

        public static List<Zones.Drop> Rows(string sheet)
        {
            if (SheetsDir.Length > 0)
            {
                try { return FromSheet(sheet); }
                catch (Exception e) { Log.Warn("sheet " + sheet + " unreadable, using the built-in one: " + e.Message); }
            }
            return (sheet == EnemySheet ? Zones.EnemyDrops : Zones.BoxDrops).ToList();
        }

        static System.Collections.ArrayList SheetRows(string sheet)
        {
            var doc = new JavaScriptSerializer { MaxJsonLength = 1 << 24 }.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(SheetsDir, sheet + ".json")));
            // enemy_drops.json holds AOTI's rows and the beta's; its drop_rules picks (added 2026-12-23)
            bool beta = sheet == EnemySheet && doc.TryGetValue("drop_rules", out var rules) && (string)rules == "beta";
            return (System.Collections.ArrayList)doc[beta ? "beta_rows" : "rows"];
        }

        static List<Zones.Drop> FromSheet(string sheet)
        {
            var rows = new List<Zones.Drop>();
            foreach (var o in SheetRows(sheet))
            {
                var r = (Dictionary<string, object>)o;
                rows.Add(new Zones.Drop {
                    Group = sheet == EnemySheet ? (string)r["enemy"] : "type-" + r["type"],
                    Roll = Convert.ToInt32(sheet == EnemySheet ? r["roll"] : r["table"], CultureInfo.InvariantCulture),
                    Code = uint.Parse((string)r["item"], NumberStyles.HexNumber),
                    Name = (string)r["name"],
                    Percent = Convert.ToSingle(r["percent"], CultureInfo.InvariantCulture),
                    Amount = r.TryGetValue("amount", out var n) ? Convert.ToInt32(n, CultureInfo.InvariantCulture) : 1,
                    AmountMax = r.TryGetValue("amount_max", out var mx) ? Convert.ToInt32(mx, CultureInfo.InvariantCulture) : 0,
                    Tier = (string)r["tier"] });
            }
            return rows;
        }

        public static List<Zones.Reward> RewardRows()
        {
            if (SheetsDir.Length > 0)
            {
                try
                {
                    return SheetRows(RewardSheet).Cast<Dictionary<string, object>>().Select(r => new Zones.Reward {
                        Mission = (string)r["mission"], Rank = (string)r["rank"], Name = (string)r["name"], Code = uint.Parse((string)r["item"], NumberStyles.HexNumber) })
                        .Where(r => !ImportedMissions.ReplacedSlugs.Contains(r.Mission))      // a server mission the importer saved over: its rewards are the saved ones
                        .Concat(ImportedMissions.ImportedRewards).ToList();      // the Mission Importer's missions' rewards are in MongoDB, not the sheet

                }
                catch (Exception e) { Log.Warn("sheet " + RewardSheet + " unreadable, using the built-in one: " + e.Message); }
            }
            return Zones.Rewards.ToList();
        }

        /// <summary>One item from each of a group's rolls, by its percent.</summary>
        public static List<Zones.Drop> Roll(List<Zones.Drop> rows, string group, Random dice)
        {
            var won = new List<Zones.Drop>();
            foreach (var roll in rows.Where(r => r.Group == group).GroupBy(r => r.Roll))
                won.AddRange(RollOne(roll, dice));
            return won;
        }

        /// <summary>A broken box rolls one table of its type.</summary>
        public static List<Zones.Drop> RollBox(List<Zones.Drop> rows, int table, int type, Random dice)
        {
            return RollOne(rows.Where(r => r.Group == "type-" + type && r.Roll == table), dice);
        }

        /// <summary>How many of a drop land: its amount, or with amountMax above it a random amount from amount up to amountMax (a pile of Meseta,
        /// added 2026-11-20: 'make it where meseta can be a specified drop and how much meseta can drop as well in a batch').</summary>
        public static int AmountOf(Zones.Drop d, Random dice)
        {
            int low = Math.Max(1, d.Amount);
            return d.AmountMax > low ? dice.Next(low, d.AmountMax + 1) : low;
        }

        static List<Zones.Drop> RollOne(IEnumerable<Zones.Drop> rows, Random dice)
        {
            double at = dice.NextDouble() * 100;
            foreach (var row in rows)
            {
                at -= row.Percent;
                if (at < 0) return new List<Zones.Drop> { row.AmountMax > row.Amount ? new Zones.Drop { Group = row.Group, Roll = row.Roll, Code = row.Code, Name = row.Name, Percent = row.Percent, Tier = row.Tier, Amount = AmountOf(row, dice) } : row };      // a pile: its amount rolled here, so the hit code (frozen) drops it as it is
            }
            return new List<Zones.Drop>();
        }

        public sealed class ScoreLine { public Zones.ScoreRow Row; public string Label; public int Mode, Total, Count, Points; }      // Label, Mode: a line of the PSP disc's (InfinityRanks); Mode as the game's own rows have it, 0 a time, 2 and 3 a count
        public sealed class Score { public List<ScoreLine> Lines = new List<ScoreLine>(); public int Party, TimePercent = 100, Individual; public Zones.RankTime Rank; }

        /// <summary>The result window's lines in order: mission_score's rows other than the trial time.</summary>
        public static IEnumerable<Zones.ScoreRow> ScoreLines()
        {
            return Zones.ScoreRows.Where(r => r.Kind != "time");
        }

        /// <summary>
        /// The score a clear earns, as mission_score says: a share line gives its points by how many of all there were (counts by the row's id),
        /// a penalty line loses step points for each, the trial time takes the party score down to its percent, and rank_times reads the result.
        /// </summary>
        public static Score ScoreFor(IDictionary<string, int> counts, IDictionary<string, int> totals, double minutes)
        {
            var s = new Score();
            foreach (var r in Zones.ScoreRows)
            {
                int count, total;
                counts.TryGetValue(r.Id, out count);
                totals.TryGetValue(r.Id, out total);
                if (r.Kind == "share")
                    s.Lines.Add(new ScoreLine { Row = r, Total = total, Count = count, Points = total > 0 ? r.Points * Math.Min(count, total) / total : r.Points });
                else if (r.Kind == "penalty")
                    s.Lines.Add(new ScoreLine { Row = r, Total = r.Points, Count = count, Points = Math.Max(r.Limit, r.Points - r.Step * count) });
                else if (r.Kind == "time")
                    s.TimePercent = (int)Math.Max(50, 100 - Math.Max(0, Math.Ceiling(minutes - r.Step)) * r.Limit);
            }
            s.Party = s.Lines.Sum(l => l.Points);
            s.Individual = s.Party * s.TimePercent / 100;
            s.Rank = Zones.RankTimes.FirstOrDefault(r => s.Individual >= r.MinScore) ?? Zones.RankTimes.Last();
            return s;
        }

        /// <summary>Up to three different rewards of a rank.</summary>
        public static List<Zones.Reward> ChooseRewards(List<Zones.Reward> rows, string mission, string rank, Random dice)
        {
            string key = mission.ToLowerInvariant().Replace(' ', '-');       // the sheet's name for the group of ranks
            return rows.Where(r => r.Mission == key && r.Rank == rank).OrderBy(r => dice.Next()).Take(RewardsGiven).ToList();
        }
    }
}
