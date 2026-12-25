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
    /// A code 09 TT NN is the row at POSITION NN of type TT's list (823E3030), one row and one sex; the piece number is the row's own
    /// number field (82352368), not NN (fixed 2026-12-22: before, NN went into the pieces, so every item wore another item's pieces).
    /// CAST parts (0A TT NN, itemPartsParam.ynr) are read and worn by the very same code in the beta (823E3030, 823E21E0); before 2026-12-24
    /// the server turned them away, so a CAST's change was gone on leaving the dressing room.
    /// </summary>
    public static class Clothes
    {
        public const int ClothesType = 0x09, PartsType = 0x0A;      // PartsType: a CAST's (added 2026-12-24)
        const int RaceAt = 0x40, SexAt = 0x41, Cast = 2, ColourTailAt = 0x0A;
        static readonly int[] PieceAt = { 0x48, 0x4C, 0x50 };
        static readonly int[] ColourAt = { 0x60, 0x61, 0x62 };
        static readonly uint[] Base = { 0x0000000, 0x1000000, 0x2000000 };
        const uint Female = 0x100000;
        const uint CastBody = 500;           // the piece number of a CAST with nothing on (82352900: 0x1F400; added 2026-12-24)
        // kinds: 1 tops, 2 bottoms, 3 shoes, 4 tops+bottoms, 5 bottoms+shoes, 6 all three
        static readonly int[][] Slots = { new int[0], new[] { 0 }, new[] { 1 }, new[] { 2 }, new[] { 0, 1 }, new[] { 1, 2 }, new[] { 0, 1, 2 } };

        /// <summary>The item's suit row (its code by position, so one row), or null when the game has none or it is the other sex's.</summary>
        static Zones.ClothesSuit RowOf(long code, int sex)
        {
            uint key = (uint)code & 0xFFFFFF00;
            var row = Zones.ClothesSuits.FirstOrDefault(r => r.Code == key);
            return row == null || row.Sex != sex || row.Kind >= Slots.Length ? null : row;
        }

        /// <summary>The slots a clothes item covers for this sex (none when the game has no row for it or the row is the other sex's: the
        /// game would not let it be worn, 823E24E0).</summary>
        static int[] SlotsOf(long code, int sex)
        {
            var row = RowOf(code, sex);
            return row == null ? Slots[0] : Slots[row.Kind];
        }

        /// <summary>Clothes or a CAST part.</summary>
        public static bool IsClothes(BagItem item) { return item != null && ((item.Code >> 24) == ClothesType || (item.Code >> 24) == PartsType); }

        /// <summary>A CAST wears parts only, everyone else clothes only (row +4, asked by 823E24E0; the game says so itself before it sends anything; added 2026-12-24).</summary>
        static bool Fits(BagItem item, byte[] block) { return (item.Code >> 24 == PartsType) == (block[RaceAt] == Cast); }

        /// <summary>Puts the item on: what else covers its slots comes off, its row's number goes into each slot's piece. Returns false when it covers nothing.</summary>
        public static bool PutOn(Character c, byte[] block, BagItem item)
        {
            int sex = block[SexAt];
            var row = RowOf(item.Code, sex);
            if (row == null || !Fits(item, block)) return false;
            var slots = Slots[row.Kind];
            if (slots.Length == 0) return false;
            foreach (var worn in c.Items.Where(i => i != item && i.Equipped != 0 && IsClothes(i)).ToList())
                if (SlotsOf(worn.Code, sex).Intersect(slots).Any()) worn.Equipped = 0;
            item.Equipped = 1;
            uint number = (uint)row.Number & 0xFFFF, female = sex == 1 ? Female : 0;      // the row's number, not the code's NN (2026-12-22)
            byte colour = BagFile.TailByte((uint)item.Code, ColourTailAt);
            foreach (int slot in slots)
            {
                W.U32(block, PieceAt[slot], number << 8 | Base[slot] | female);
                if (block[RaceAt] != Cast) block[ColourAt[slot]] = colour;
            }
            return true;
        }

        /// <summary>Takes the item off: each slot it covers goes to number 0, a CAST's to 500, the game's own "nothing on" pieces (82352900).</summary>
        public static void TakeOff(Character c, byte[] block, BagItem item)
        {
            int sex = block[SexAt];
            item.Equipped = 0;
            uint female = sex == 1 ? Female : 0, bare = block[RaceAt] == Cast ? CastBody << 8 : 0;      // bare (added 2026-12-24)
            foreach (int slot in SlotsOf(item.Code, sex))
                W.U32(block, PieceAt[slot], bare | Base[slot] | female);
        }
    }
}
