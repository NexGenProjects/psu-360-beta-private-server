using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// The season's Rappies and Jaggos (added 2026-12-23). The party packet 1005 carries a season number at +0x508 (82208B40 keeps it), and the
    /// game swaps EnemyLVTable row 0 (Rappy) or 5 (Jaggo) for that season's row as it loads and spawns enemies (823D2DA8): 5 turns every Rappy
    /// into Rappy Noel. sheets/season_enemies.json picks it: none (0), date (the calendar) or a season's id.
    /// </summary>
    public static class SeasonEnemies
    {
        /// <summary>This run's season, or null: taken once, so what the game is told and the stats the server uses stay the same.</summary>
        static readonly Lazy<Zones.Season> now = new Lazy<Zones.Season>(() => Pick(Zones.SeasonPick, DateTime.Now));

        public static ushort Number => (ushort)(now.Value?.Number ?? 0);

        public static Zones.Season Pick(string pick, DateTime when)
        {
            int day = when.Month * 100 + when.Day;
            if (pick == "date")
                pick = Zones.SeasonCalendar.FirstOrDefault(c => day >= c.FromMonth * 100 + c.FromDay && day <= c.ToMonth * 100 + c.ToDay)?.Season;
            return Zones.Seasons.FirstOrDefault(s => s.Id == pick);
        }

        /// <summary>The enemy the game shows for a placed one this season: its stats and EXP are used (the drops stay the placed enemy's).</summary>
        public static Zones.Enemy Shown(List<Zones.Enemy> enemies, Zones.Enemy placed)
        {
            var s = now.Value;
            return s == null || placed.Row != s.FromRow ? placed : enemies.FirstOrDefault(e => e.Row == s.ToRow) ?? placed;
        }
    }
}
