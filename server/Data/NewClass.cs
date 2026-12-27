using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// Braver, the type that is only had in Clad 6 (sheets/new_class.json, job 15; added 2026-12-26). Its clerk stands there (talk_npcs type-clerk-clad-6);
    /// the types it lists and every change are the game's own type change window (GameProtocolServer.TypeWindowAsked). It holds no weapon while its
    /// weapon_ranks are 0. The type a character had before is kept with it (Character.TypeBefore) and comes back outside Clad 6 unless keep_outside is on.
    /// </summary>
    public static class NewClass
    {
        const int Hunter = 0;
        const ushort ForAll = 0x7FFF, WithIt = 0xFFFF;      // a class mask: all 15 types of the class_picks, and this one too

        public static bool Is(Character c) => c != null && BagFile.JobIn(c) == NewClassRow.Job;

        /// <summary>A lobby where one can become a Braver and stay one.</summary>
        public static bool Here(string place) => NewClassRow.On && NewClassRow.Places.Contains(place);

        /// <summary>Missions taken at this counter count as Clad 6.</summary>
        public static bool Counter(int number) => NewClassRow.Counters.Contains(number);

        /// <summary>The types the change window offers a character in a place: this type at its own clerk, and for whoever is it already the way back to their earlier type (free, so only that one: any other type costs what every other clerk asks); everywhere else the others only.</summary>
        public static Zones.ClassPick[] Offers(Character c, string place) => !Here(place) ? Zones.ClassPicks : !Is(c) ? new[] { NewClassRow.Pick } : Zones.ClassPicks.Where(p => p.Job == Earlier(c)).ToArray();

        /// <summary>The type a Braver had before, Hunter when none is known.</summary>
        static int Earlier(Character c) => c.TypeBefore >= 0 && c.TypeBefore != NewClassRow.Job && Zones.ClassPicks.Any(p => p.Job == c.TypeBefore) ? c.TypeBefore : Hunter;

        /// <summary>The window shows one price for all it lists.</summary>
        public static int Price(Character c, string place) => Here(place) ? (Is(c) ? NewClassRow.PriceBack : NewClassRow.Price) : Zones.ClassPicks.Length > 0 ? Zones.ClassPicks.Max(x => x.ChangePrice) : 0;

        /// <summary>Whether a type holds no weapon of any family (its weapon_ranks row all 0): the server then takes none for it either, whatever a game says.</summary>
        public static bool NoWeapons(int job) => job >= Zones.WeaponRanks.Length || Zones.WeaponRanks[job].All(r => r == 0);

        /// <summary>The character becomes one: its type and the weapons in its hands are noted, the weapons come off and stay in the bag. Returns them.</summary>
        public static List<BagItem> Become(Character c)
        {
            int before = BagFile.JobOf(c);
            var held = c.Items.Where(i => i.Type == BagFile.WeaponType && i.Equipped != 0).Select(i => i.Id).ToList();
            var off = BagFile.ChangeType(c, NewClassRow.Job);
            c.TypeBefore = before;
            c.HeldBefore = held;
            return off;
        }

        /// <summary>
        /// The type before comes back, with every type's points as they are. inHand: the game gets the whole bag again, so the weapons that were in hand
        /// are there again too; otherwise they wait in the bag and on the palette. Returns the type's name.
        /// </summary>
        public static string GoBack(Character c, bool inHand)
        {
            int job = Earlier(c);
            var held = c.HeldBefore ?? new List<long>();
            BagFile.ChangeType(c, job);
            if (inHand)
                foreach (var item in c.Items.Where(i => i.Type == BagFile.WeaponType && held.Contains(i.Id) && BagFile.CanWield((uint)i.Code, job)))
                    if (!c.Items.Any(x => x != item && x.Type == BagFile.WeaponType && x.Equipped != 0 && BagFile.Replaces(item, x))) item.Equipped = 1;
            return BagFile.JobNames[job];
        }

        /// <summary>An item's own row as the game gets it: a line shield all the types can wear fits this one too (new_class.json line_shields; the game's table: tools/new_class.py).</summary>
        public static void Shields(uint code, byte[] detail)
        {
            const int MaskAt = 0xE;
            if (NewClassRow.LineShields && code >> 24 == BagFile.LineType && detail.Length > MaskAt + 1 && (detail[MaskAt] | detail[MaskAt + 1] << 8) == ForAll)
                detail[MaskAt + 1] = WithIt >> 8;
        }
    }
}
