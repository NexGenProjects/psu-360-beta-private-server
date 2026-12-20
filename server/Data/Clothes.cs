using System;
using System.Linq;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Data
{
    /// <summary>
    /// What a dressing room's Put on / Take off (1A01 events 6 / 7) does to the 0x114-byte character block, as the beta's own offline
    /// server does it (823D4028; added 2026-12-20). The pieces are little-endian u32s: +0x48 tops, +0x4C bottoms, +0x50 shoes, each
    /// number << 8 | 0 / 0x1000000 / 0x2000000, | 0x100000 for a female; +0x60..62 their colours (not a CAST's). What an item covers
    /// comes from sheets/clothes_suits.json (Zones.ClothesSuits).
    /// </summary>
    public static class Clothes
    {
        public const int ClothesType = 0x09;
        const int RaceAt = 0x40, SexAt = 0x41, Cast = 2, ColourTailAt = 0x0A;
        static readonly int[] PieceAt = { 0x48, 0x4C, 0x50 };
        static readonly int[] ColourAt = { 0x60, 0x61, 0x62 };
        static readonly uint[] Base = { 0x0000000, 0x1000000, 0x2000000 };
        const uint Female = 0x100000;
        // kinds: 1 tops, 2 bottoms, 3 shoes, 4 tops+bottoms, 5 bottoms+shoes, 6 all three
        static readonly int[][] Slots = { new int[0], new[] { 0 }, new[] { 1 }, new[] { 2 }, new[] { 0, 1 }, new[] { 1, 2 }, new[] { 0, 1, 2 } };

        /// <summary>The slots a clothes item covers for this sex (none when the game has no row for it: it would not list it).</summary>
        static int[] SlotsOf(long code, int sex)
        {
            uint key = (uint)code & 0xFFFFFF00;
            var row = Zones.ClothesSuits.FirstOrDefault(r => r.Code == key && r.Sex == sex);
            return row == null || row.Kind >= Slots.Length ? Slots[0] : Slots[row.Kind];
        }

        public static bool IsClothes(BagItem item) { return item != null && (item.Code >> 24) == ClothesType; }

        /// <summary>Puts the item on: what else covers its slots comes off, its number goes into each slot's piece. Returns false when it covers nothing.</summary>
        public static bool PutOn(Character c, byte[] block, BagItem item)
        {
            int sex = block[SexAt];
            var slots = SlotsOf(item.Code, sex);
            if (slots.Length == 0) return false;
            foreach (var worn in c.Items.Where(i => i != item && i.Equipped != 0 && IsClothes(i)).ToList())
                if (SlotsOf(worn.Code, sex).Intersect(slots).Any()) worn.Equipped = 0;
            item.Equipped = 1;
            uint number = (uint)item.Code >> 8 & 0xFF, female = sex == 1 ? Female : 0;
            byte colour = BagFile.TailByte((uint)item.Code, ColourTailAt);
            foreach (int slot in slots)
            {
                W.U32(block, PieceAt[slot], number << 8 | Base[slot] | female);
                if (block[RaceAt] != Cast) block[ColourAt[slot]] = colour;
            }
            return true;
        }

        /// <summary>Takes the item off: each slot it covers goes to number 0, the game's own "nothing on" piece (82352900).</summary>
        public static void TakeOff(Character c, byte[] block, BagItem item)
        {
            int sex = block[SexAt];
            item.Equipped = 0;
            uint female = sex == 1 ? Female : 0;
            foreach (int slot in SlotsOf(item.Code, sex))
                W.U32(block, PieceAt[slot], Base[slot] | female);
        }
    }
}
