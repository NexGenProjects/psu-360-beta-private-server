using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Data
{
    /// <summary>
    /// The weapons Sega left unused (sheets/unused_weapons.json, added 2026-12-26). What each one is stands with every other item (Zones.ItemDetails, Shops.Catalog, Synthesis); here is only how
    /// players come by them: creatures drop some on top of their own drops, and with the sheet's on at 0 nobody drops or sells any. What a player has stays theirs either way.
    /// </summary>
    public static class UnusedWeapons
    {
        static readonly ILookup<string, UnusedWeaponRows.Drop> ByCreature = UnusedWeaponRows.Drops.ToLookup(d => d.From);

        /// <summary>What a defeated creature leaves besides its own drops: each row rolled by itself, from its level on.</summary>
        public static List<Zones.Drop> Roll(string creature, int level, Random dice)
        {
            var won = new List<Zones.Drop>();
            if (!UnusedWeaponRows.On) return won;
            foreach (var d in ByCreature[creature ?? ""])
                if (level >= d.Level && dice.NextDouble() * 100 < d.Percent * Boost) won.Add(new Zones.Drop { Group = creature, Code = d.Code, Name = d.Name, Percent = (float)d.Percent, Amount = 1, Tier = "Rare" });
            return won;
        }

        /// <summary>A counter doesn't show them while they are off (the rows in a host's own shop lists stay where they are).</summary>
        public static bool OffSale(uint code) { return !UnusedWeaponRows.On && UnusedWeaponRows.Codes.Contains(code); }

        /// <summary>Test servers only: PSU_TEST_UNUSED_DROPS=100 makes every chance a hundred times as big.</summary>
        static readonly double Boost = double.TryParse(Environment.GetEnvironmentVariable("PSU_TEST_UNUSED_DROPS"), out var b) && b > 0 ? b : 1;
    }
}
