using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// How a hit works, the game's own rules (823AB410), with the numbers from sheets/damage_rules.json and sheets/enemies.json.
    /// As with loot, sheets_dir in dev.ini reads the sheets themselves, so a chart edit counts from the next instance with no rebuild.
    /// </summary>
    public static class Combat
    {
        const string EnemySheet = "enemies", RuleSheet = "damage_rules", ConsumableSheet = "consumables";
        const int RollMax = 101, Percent = 100;

        public sealed class Stats { public int Atp, Ata, Dfp, Evp, Luck, DamagePercent = Percent, Element, ElementPercent, Tp, Mst, Sta; }      // DamagePercent: an enemy's mission rank (creator 2026-11-13); a player's is 100. Element: the byte of sheets/elements.json, 0 none
        public sealed class Outcome { public bool Missed, Critical; public int Damage, Healed; public uint Reaction, Ailments; public int AilLevel, AilLuck; public bool AilAlways, StandsUp; public uint Raises, Shows; }      // Reaction: what a creature's blow does to a player (EnemyHits); Ailments: what it may give (Ailments)

        /// <summary>What one instance plays with: taken when it's made.</summary>
        public sealed class Copy
        {
            public List<Zones.Enemy> Enemies;
            public List<Zones.Consumable> Consumables;
            public Dictionary<string, double> Rules;
            public double Rule(string id) { return Rules[id]; }
        }

        public static Copy TakeCopy()
        {
            var copy = new Copy { Enemies = Zones.Enemies.ToList(), Consumables = Zones.Consumables.ToList(), Rules = Zones.DamageRules.ToDictionary(r => r.Id, r => r.Value) };
            if (Loot.SheetsDir.Length == 0) return copy;
            try
            {
                copy.Enemies = Rows(EnemySheet).Select(r => {
                    var e = Zones.Enemies.First(x => x.Id == (string)r["id"]);
                    return new Zones.Enemy { Id = e.Id, Name = e.Name, Row = e.Row, Kind = e.Kind, Element = e.Element, ElementPercent = r.ContainsKey("element_percent") ? Int(r, "element_percent") : e.ElementPercent, Hp = Int(r, "hp"), Atp = Int(r, "atp"), Dfp = Int(r, "dfp"),
                        Ata = Int(r, "ata"), Evp = Int(r, "evp"), Luck = Int(r, "luck"), Exp = Int(r, "exp"), AtpLow = Convert.ToSingle(r["atp_low"], CultureInfo.InvariantCulture),
                        HpRate = e.HpRate, AtpRate = e.AtpRate, DfpRate = e.DfpRate, AtaRate = e.AtaRate, EvpRate = e.EvpRate, LuckRate = e.LuckRate, ExpRate = e.ExpRate };
                }).ToList();
                var eaten = Rows(ConsumableSheet).ToList();
                if (eaten.All(r => r.ContainsKey("heals_hp")))      // a host's sheet from before 2026-12-26 lacks most items and what they do: the built-in one then
                copy.Consumables = eaten.Select(r => new Zones.Consumable { Code = uint.Parse((string)r["item"], NumberStyles.HexNumber), Name = (string)r["name"],
                    Heal = Int(r, "heal"), Percent = (bool)r["percent"], Revive = (bool)r["revive"], HealsHp = (bool)r["heals_hp"], Near = (bool)r["near"], Cures = (bool)r["cures"],
                    Ailment = uint.Parse((string)r["ailment"], NumberStyles.HexNumber), Level = Int(r, "level") }).ToList();
                foreach (var r in Rows(RuleSheet)) copy.Rules[(string)r["id"]] = Convert.ToDouble(r["value"], CultureInfo.InvariantCulture);
            }
            catch (Exception e) { Log.Warn("combat sheets unreadable, using the built-in ones: " + e.Message); }
            return copy;
        }

        /// <summary>
        /// An enemy as a mission of this level makes it: each stat is the level's row times the enemy's own rate, in single precision and cut to a
        /// whole number, as 823AC828 does. Level 1 gives the sheet's own numbers, so a chart edit of those still counts at C rank.
        /// </summary>
        public static Zones.Enemy AtLevel(Zones.Enemy e, int level)
        {
            var row = Zones.EnemyLevels.FirstOrDefault(r => r.Level == level);
            if (level <= 1 || row == null) return e;
            Func<int, float, int> at = (v, rate) => (int)(float)(v * rate);
            return new Zones.Enemy { Id = e.Id, Name = e.Name, Row = e.Row, Kind = e.Kind, Element = e.Element, ElementPercent = e.ElementPercent, AtpLow = e.AtpLow, Hp = Math.Max(1, at(row.Hp, e.HpRate)), Atp = at(row.Atp, e.AtpRate),
                Dfp = at(row.Dfp, e.DfpRate), Ata = at(row.Ata, e.AtaRate), Evp = at(row.Evp, e.EvpRate), Luck = at(row.Luck, e.LuckRate), Exp = at(row.Exp, e.ExpRate),
                HpRate = e.HpRate, AtpRate = e.AtpRate, DfpRate = e.DfpRate, AtaRate = e.AtaRate, EvpRate = e.EvpRate, LuckRate = e.LuckRate, ExpRate = e.ExpRate };
        }

        static int Int(Dictionary<string, object> r, string key) { return Convert.ToInt32(r[key], CultureInfo.InvariantCulture); }

        static IEnumerable<Dictionary<string, object>> Rows(string sheet)
        {
            var doc = new JavaScriptSerializer { MaxJsonLength = 1 << 24 }.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(Loot.SheetsDir, sheet + ".json")));
            return ((System.Collections.ArrayList)doc["rows"]).Cast<Dictionary<string, object>>();
        }

        public static int EnemyHp(Copy c, Zones.Enemy e) { return Math.Max(1, e.Hp * (int)c.Rule("enemy_hp_percent") / Percent); }

        /// <summary>An enemy's attack rolls afresh on each hit (823AD088).</summary>
        public static Stats EnemyStats(Copy c, Zones.Enemy e, Random dice)
        {
            double atp = e.Atp * c.Rule("enemy_atp_percent") / Percent;
            return new Stats { Atp = (int)(atp * (e.AtpLow + (1 - e.AtpLow) * dice.NextDouble())), Ata = e.Ata, Dfp = e.Dfp, Evp = e.Evp, Luck = e.Luck, Element = e.Element, ElementPercent = e.ElementPercent };
        }

        /// <summary>
        /// The element's share of a hit, as 823AB410 does it (creator 2026-11-14: 'We need to add element to the damage formula'): 823A97C0 meets the
        /// two elements (no shared pair bit: none; the same pair, other side: opposites; the same side: the same element), and the attack before
        /// defence is multiplied by 1 + (attacker % + target %) / 100 for opposites, 1 - that for the same element, each % at most 100 (823ABA50, 823AAE20).
        /// </summary>
        public static double ElementFactor(Stats a, Stats t)
        {
            if ((a.Element & t.Element & 7) == 0) return 1;
            double share = (Math.Min(Percent, a.ElementPercent) + Math.Min(Percent, t.ElementPercent)) / (double)Percent;
            return ((a.Element ^ t.Element) & 8) != 0 ? 1 + share : 1 - share;
        }

        public static Outcome Hit(Copy c, Stats a, Stats t, Random dice)
        {
            double raw = a.Atp * ElementFactor(a, t) - t.Dfp;
            if (raw <= 0) return new Outcome();
            if (a.Ata < 1 || dice.Next(RollMax) <= (int)c.Rule("evade_factor") * t.Evp / a.Ata) return new Outcome { Missed = true };
            raw *= c.Rule("damage_scale");
            if (a.DamagePercent != Percent) raw = raw * a.DamagePercent / Percent;      // the rank's enemy damage percent (missions.json damage_percent)
            double chance = c.Rule("crit_percent") + Math.Max(0, a.Luck - t.Luck) * c.Rule("crit_per_luck");
            bool critical = dice.Next(RollMax) < chance;
            if (critical) raw *= c.Rule("crit_multiplier");
            return new Outcome { Critical = critical, Damage = (int)raw };
        }

        /// <summary>
        /// A creature's attack on a player by its own row (EnemyHits, added 2026-12-26), or null when it has none: then it is an ordinary Hit. number: the attack's, from the
        /// hit; type and level: the creature's own; from and direction: where it came from. The rank's damage percent stays ours.
        /// </summary>
        public static Outcome EnemyHit(Copy c, Zones.Enemy e, int type, int level, uint number, Stats a, Stats t, uint direction, bool helpless, Random dice)
        {
            if (c.Rule("sega_enemy_hits") == 0) return null;
            uint flags, ailments;
            int level2, attack, accuracy = a.Ata, element = a.Element;
            double roll = e.Atp > 0 ? a.Atp / (double)e.Atp : 0;      // the same throw of the dice for its TP as for its ATP (823AD088)
            float tpRate;
            Zones.EnemyTpRates.TryGetValue(type, out tpRate);
            int tpLevel = Math.Max(1, level), known = Zones.EnemyTp.Length;
            double tpBase = tpLevel <= known ? Zones.EnemyTp[tpLevel - 1] : (double)Zones.EnemyTp[known - 1] * AtpAt(tpLevel) / Math.Max(1, AtpAt(known));      // past Sega's 200 levels it grows as the ATP does
            int tp = (int)(tpBase * e.AtpRate * tpRate * roll);
            if (EnemyHits.IsTechnic(number))
            {
                int[][] technic;
                if (!Zones.EnemyTechnics.TryGetValue(EnemyHits.TechnicOf(number), out technic)) return null;
                int lv = EnemyHits.TechnicLevel(number), tier = Math.Min(lv / 10, technic.Length - 2);
                var row = technic[tier + 1];
                flags = (uint)row[0]; ailments = (uint)row[1]; level2 = row[2];
                attack = (int)((float)(tp * EnemyHits.Percent(row[3], row[4], lv, tier)) * 0.01f);
                element = Zones.ElementBytes[technic[0][0]];
            }
            else
            {
                EnemyHits.Row[] rows;
                if (!Zones.EnemyAttacks.TryGetValue(type, out rows) || number >= rows.Length) return null;
                var row = rows[number];
                flags = row.Flags; ailments = row.Ailments; level2 = row.Level;
                attack = (flags & EnemyHits.KindMask) == EnemyHits.Technic ? (int)(row.Tp * tp) : (int)(row.Atp * a.Atp);
                accuracy = (int)(row.Ata * a.Ata);
            }
            float factor = (float)ElementFactor(new Stats { Element = element, ElementPercent = a.ElementPercent }, t);
            var blow = EnemyHits.Strike(flags, attack, accuracy, a.Luck, factor, (flags & EnemyHits.KindMask) == EnemyHits.Technic ? t.Mst : t.Dfp, t.Evp, t.Luck, direction, helpless, a.DamagePercent, dice.Next);
            var hit = new Outcome { Missed = blow.Missed, Critical = blow.Critical, Damage = blow.Damage, Reaction = blow.Status };
            // the ailment goes with a blow that hurt, or with one made for nothing else (823AB818)
            if (c.Rule("ailments_from_enemies") != 0 && (flags & EnemyHits.AilingMask) == EnemyHits.AilingMask && (flags & EnemyHits.Heals) == 0 && ((flags & EnemyHits.Hits) == EnemyHits.Hits ? blow.Damage > 0 : true))
            {
                hit.Ailments = ailments; hit.AilLevel = level2; hit.AilLuck = a.Luck; hit.AilAlways = (flags & EnemyHits.AilingAlways) != 0;
            }
            return hit;
        }

        static int AtpAt(int level) { var row = Zones.EnemyLevels.FirstOrDefault(r => r.Level == level); return row == null ? 0 : row.Atp; }

        /// <summary>What an item gives back to a player, the game's own numbers. A downed player only gets up from an item that revives.</summary>
        public static int Healed(Copy c, uint code, int hp, int max)
        {
            var row = c.Consumables.FirstOrDefault(r => r.Code == code);
            if (row == null || hp == 0 && !row.Revive) return 0;
            return Math.Min(row.Percent ? max * row.Heal / Percent : row.Heal, max - hp);
        }
    }
}
