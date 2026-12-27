using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PsuServer.Data
{
    /// <summary>
    /// A profile reset (added 2026-11-12: "reset everyone's inventories, keep their levels and items"; art-link bugs had left bad data).
    /// Run once with --reset-profiles, no game open. Each character keeps its level, experience, Meseta, look, class, places, learned arts
    /// and every item with its count; what's rebuilt: every item gets a small id from 0x1000 (BagFile.NewId: shop and loot weapons had big ids
    /// the game never named in its hits), PP full, no art links or technics set (set them again in the game), at most one
    /// weapon per hand, one line shield and one of each unit worn, the palette pointing at the new ids, and the arts list without duplicates,
    /// unknown arts or levels past an art's last.
    /// </summary>
    public static class ProfileReset
    {
        const int PaletteRows = 6, IdLists = 2;
        const uint NoId = 0xFFFFFFFF;

        public static int Run(Storage storage)
        {
            var ids = storage.AccountIds();
            int characters = 0;
            foreach (var xuid in ids)
            {
                var a = storage.LoadAccount(xuid);
                foreach (var c in a.Characters)
                {
                    Log.Info("reset " + c.Name + " (" + xuid + "): " + Reset(c, BagFile.FirstItemId));
                    characters++;
                }
                storage.Save(a);
            }
            Log.Info("profile reset: " + characters + " character(s) in " + ids.Count + " account(s)");
            return characters;
        }

        /// <summary>Rebuilds one character in place, its item ids from idBase. Returns what changed, in words.</summary>
        public static string Reset(Character c, long idBase)
        {
            var newId = new Dictionary<long, long>();
            var items = new List<BagItem>();
            int links = 0, pp = 0, takenOff = 0;
            foreach (var old in c.Items)
            {
                long id = idBase + items.Count;
                if (!newId.ContainsKey(old.Id)) newId[old.Id] = id;
                links += old.Technics.Count(t => t != 0);
                if (old.PpUsed > 0) pp++;
                var item = new BagItem { Id = id, Code = old.Code, Count = old.Count, Type = old.Type, Name = old.Name, Equipped = old.Equipped != 0 ? 1 : 0 };
                if (item.Equipped != 0 && items.Any(x => x.Equipped != 0 && BagFile.Replaces(item, x))) { item.Equipped = 0; takenOff++; }
                items.Add(item);
            }
            c.Items = items;
            c.NextItem = idBase + items.Count;
            c.HeldBefore = c.HeldBefore?.Where(newId.ContainsKey).Select(id => newId[id]).ToList();      // Clad 6's own type (NewClass, added 2026-12-26)

            if (c.Palette.Length > 0)
            {
                var palette = Convert.FromBase64String(c.Palette);
                for (int at = 0; at + 4 <= palette.Length && at < IdLists * PaletteRows * 4; at += 4)
                {
                    uint old = BitConverter.ToUInt32(palette, at);
                    uint now = old != NoId && newId.TryGetValue(old, out var v) ? (uint)v : NoId;
                    BitConverter.GetBytes(now).CopyTo(palette, at);
                }
                c.Palette = Convert.ToBase64String(palette);
            }

            int artsBefore = c.Arts.Count;
            c.Arts = c.Arts.Where(k => BagFile.ArtOf(k.Code) != null)
                .GroupBy(k => (uint)k.Code & 0xFFFFFF00).Select(g => g.OrderByDescending(k => k.Level).ThenByDescending(k => k.Exp).First())
                .OrderBy(k => c.Arts.IndexOf(k)).ToList();
            foreach (var k in c.Arts)
            {
                var art = BagFile.ArtOf(k.Code);
                if (k.Level > art.MaxLevel) k.Level = art.MaxLevel;
                k.Name = art.Name;
            }
            return items.Count + " items with new ids, " + links + " link(s) cleared, " + pp + " weapon(s) refilled, " + takenOff + " doubled equip(s) taken off, "
                + (artsBefore - c.Arts.Count) + " bad art(s) dropped, level " + c.Level + ", " + c.Meseta + " Meseta";
        }
    }
}
