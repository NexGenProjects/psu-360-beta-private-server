using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// The two fields of an enemy entry besides who and how many (added 2026-12-23): its element (the enemy file's +2: which coloured skin it wears and the
    /// element it carries) and its level offset (+0x18: added to the zone's enemy level). A mission's enemy row holds them as optional "element" (fire, ice,
    /// lightning, ground, light, dark) and "level"; without them it plays as it always did. The enemy file (ZoneFiles.EnemyYnr) and the server's own fighters
    /// (Lobby) both ask here, so the server's enemy is the one the game shows. sheets/spawn_fields.json turns each field on or off, sheets/enemy_forms.json
    /// says which skins and forms an enemy has.
    /// </summary>
    public static class SpawnFields
    {
        const int MostKinds = 4, MostLevel = 200;       // the kinds a map can load (82347D48's four slots); 823D2D48's limit

        /// <summary>One row of a wave as it plays: the bit its entry holds, the offset, and the level, form and element the enemy ends up with.</summary>
        public sealed class Line { public int Mask = 1, LevelOffset, Level; public Zones.EnemyForm Form; public int Number;
            /// <summary>The parts it starts with switched on (sheets/enemy_parts.json): off, its weapon is not in its hand.</summary>
            public int Parts => Form != null && Zones.EnemyParts.TryGetValue(Form.Kind, out int parts) ? parts : 0; }

        /// <summary>A saved row's element as its number (1-6, elements.json), 0 for none or a name that isn't one.</summary>
        public static int ElementOf(Dictionary<string, object> row)
        {
            string name = row.TryGetValue("element", out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
            return Zones.ElementNames.FirstOrDefault(e => e.Value.Equals(name, StringComparison.OrdinalIgnoreCase)).Key;
        }

        /// <summary>A saved row's level offset, 0 for none, held to what the game takes (-200 to 200).</summary>
        public static int LevelOf(Dictionary<string, object> row)
        {
            if (!row.TryGetValue("level", out var v) || v == null) return 0;
            try { return Math.Max(-MostLevel, Math.Min(MostLevel, Convert.ToInt32(v, CultureInfo.InvariantCulture))); } catch { return 0; }
        }

        /// <summary>A row of the list the Level Editor reads: the two fields only when they say something, as it saves them.</summary>
        public static Dictionary<string, object> Row(Zones.WaveEnemy e)
        {
            var d = new Dictionary<string, object> { { "enemy", e.Enemy }, { "count", e.Count } };
            if (e.Element > 0) d["element"] = Zones.ElementNames[e.Element].ToLowerInvariant();
            if (e.Level != 0) d["level"] = e.Level;
            return d;
        }

        static int Held(int level) => Math.Max(1, Math.Min(MostLevel, level));

        /// <summary>The form an enemy row has at a level (823D2DA8: the first of its four whose levels hold it).</summary>
        public static Zones.EnemyForm FormAt(int row, int level) => Zones.EnemyForms.FirstOrDefault(f => f.Row == row && f.From <= level && level <= f.To);

        /// <summary>
        /// Every enemy row of a block as it plays at a rank's creature level. When the offsets would make a fifth kind (a high-level form is a kind of its
        /// own), those that change a form stop at the last level of the form the rank's own level gives.
        /// </summary>
        public static Dictionary<Zones.WaveEnemy, Line> At(string place, int level)
        {
            var rows = Zones.Spawns.Where(s => s.Place == place).SelectMany(s => s.Waves).SelectMany(w => w.Enemies).Distinct().ToList();
            var lines = rows.ToDictionary(e => e, e => new Line { LevelOffset = Zones.SpawnLevelOffsets ? e.Level : 0 });
            foreach (var kv in lines) Place(kv.Key, kv.Value, level);
            if (lines.Values.Any(l => l.LevelOffset != 0) && lines.Select(x => x.Value.Form?.Kind ?? -1 - x.Key.Row).Distinct().Count() > MostKinds)
                foreach (var kv in lines.Where(x => x.Value.LevelOffset != 0))
                {
                    var plain = FormAt(kv.Key.Row, Held(level));
                    if (plain == null || kv.Value.Form == plain) continue;
                    kv.Value.LevelOffset = Math.Max(plain.From, Math.Min(plain.To, kv.Value.Level)) - level;
                    Place(kv.Key, kv.Value, level);
                }
            foreach (var kv in lines)
                if (Zones.SpawnElements && kv.Key.Element > 0 && kv.Value.Form != null && (kv.Value.Form.Skins & 1 << kv.Key.Element) != 0)
                {
                    kv.Value.Number = kv.Key.Element;
                    kv.Value.Mask = 1 << kv.Key.Element;
                }
            return lines;
        }

        static void Place(Zones.WaveEnemy e, Line line, int level)
        {
            line.Level = line.LevelOffset == 0 ? level : Held(level + line.LevelOffset);
            line.Form = FormAt(e.Row, Held(line.Level));
        }

        /// <summary>The server's enemy with the element the game gives it: its row's own, else what enemies.json says (or, with own_element on, its type's).</summary>
        public static Zones.Enemy Dress(Zones.Enemy e, Line line)
        {
            int element = line.Number > 0 ? Zones.ElementBytes[line.Number] : Zones.SpawnOwnElement && line.Form != null ? line.Form.Element : e.Element;
            int percent = Zones.SpawnOwnElement && line.Form != null && e.ElementPercent == 0 ? line.Form.ElementPercent : e.ElementPercent;
            if (element == e.Element && percent == e.ElementPercent) return e;
            return new Zones.Enemy { Id = e.Id, Name = e.Name, Row = e.Row, Kind = e.Kind, Element = element, ElementPercent = percent, AtpLow = e.AtpLow, Hp = e.Hp, Atp = e.Atp, Dfp = e.Dfp, Ata = e.Ata,
                Evp = e.Evp, Luck = e.Luck, Exp = e.Exp, HpRate = e.HpRate, AtpRate = e.AtpRate, DfpRate = e.DfpRate, AtaRate = e.AtaRate, EvpRate = e.EvpRate, LuckRate = e.LuckRate, ExpRate = e.ExpRate };
        }

        /// <summary>A block's coloured and level offset enemies for the log, empty when it has none.</summary>
        public static string Told(string place, int level)
        {
            var lines = At(place, level);
            var coloured = lines.Where(x => x.Value.Number > 0).GroupBy(x => x.Value.Number).OrderBy(g => g.Key).Select(g => g.Sum(x => x.Key.Count) + " " + Zones.ElementNames[g.Key].ToLowerInvariant());
            var off = lines.Where(x => x.Value.LevelOffset != 0).GroupBy(x => x.Value.Level).OrderBy(g => g.Key).Select(g => g.Sum(x => x.Key.Count) + " at level " + g.Key);
            return string.Join(", ", coloured.Concat(off));
        }
    }
}
