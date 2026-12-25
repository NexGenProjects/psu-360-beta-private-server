using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>One place of a room's shop: the item with everything it carries, and the price of one. No: a number of its own, new each time something is put out.</summary>
    public sealed class ShopSlot
    {
        public long No, Price;
        public BagItem Item;
    }

    /// <summary>A sale the owner's side has already written and the buyer's save may not hold yet: finished off when that player's save is loaded.</summary>
    public sealed class ShopSale
    {
        public long No, Price;          // the sale's number (kept in the buyer's Character.ShopGot until this entry is gone); what the buyer pays in all
        public string Buyer = "", BuyerName = "";
        public int BuyerSlot;
        public BagItem Item;
    }

    /// <summary>
    /// A room's shop (added 2026-12-25), as the game's own offline server keeps it (823CDF90, 823CE0A8, 823CE218, 823CE2B0, 823CD6C0): 32 places with an item
    /// and the price of one. What is sold goes into Till, and from there into the partner machine's Meseta (as much as it holds) when the owner is in
    /// their room, so a sale changes nothing but the shop. Never changed in place: every change is a new RoomShop (Next), so a save or a visitor reading
    /// it at that moment sees all of a change or none of it.
    /// </summary>
    public sealed class RoomShop
    {
        public const int Places = 32;                        // 823CD0B8
        public const long MostPrice = 99999999;              // the shop's price window, 8237F718 / 8237E4B0
        public string Id = "", Home = "";                    // its own number; the owner's Xbox ID
        public long Room, Version;                           // the owner's room number; grows with every change
        public ShopSlot[] Out = new ShopSlot[Places];        // null: nothing for sale in that place
        public long Till;                                    // Meseta from sales, not yet in the partner machine
        public List<ShopSale> Sales = new List<ShopSale>();

        public ShopSlot At(int place) => Out != null && place >= 0 && place < Out.Length && place < Places ? Out[place] : null;
        public int Count() => Enumerable.Range(0, Places).Count(i => At(i) != null);
        public int FirstFree() { for (int i = 0; i < Places; i++) if (At(i) == null) return i; return -1; }

        /// <summary>A copy to change.</summary>
        public RoomShop Next() => new RoomShop { Id = Id, Home = Home, Room = Room, Version = Version + 1, Out = Enumerable.Range(0, Places).Select(At).ToArray(), Till = Till, Sales = Sales.ToList() };
    }

    /// <summary>What a change of shop and storage would have made of them, when MongoDB didn't say whether it was done.</summary>
    public sealed class ShopTry { public RoomShop Shop; public List<BagItem> Stored; public long? Meseta; }

    /// <summary>What a shop action did: Why is null when it was done.</summary>
    public sealed class ShopDone
    {
        public bool Late;           // MongoDB took the sale or not, it didn't say: Storage.FinishLate asks again
        public string Why;
        public RoomShop Shop;
        public BagItem Item;        // what was moved, with how many
        public BagItem Into;        // a purchase: where it is in the buyer's bag
        public int Place;
        public long Price;          // a purchase: what was paid in all
        public bool Saved = true;   // a purchase: the buyer's save is written too
    }

    /// <summary>
    /// The rooms' shops as they are kept (added 2026-12-25). With MongoDB in the player's mag document beside the storage list and the Meseta (field "shop"),
    /// without it in the account's json file (Character.Shop). Rules that keep items and Meseta whole:
    /// putting out, taking back and emptying the till are ONE write of storage, Meseta and shop, done at once, not by the background writer;
    /// a sale is ONE write of the shop (item off, price into the till, and a note of the sale) made before the buyer gets anything, then the buyer's save at once,
    /// then the note goes. A server stopped in between finds the note at the next start and gives the buyer the item and takes the price when they log in;
    /// a sale's number in their save (Character.ShopGot) says it was done already. Every action runs under the player's own lock, then the shop's.
    /// </summary>
    public sealed partial class Storage
    {
        const string ShopField = "shop";

        readonly object shopGate = new object();       // guards the dictionaries below, never held across a file or MongoDB
        readonly Dictionary<string, object> shopLocks = new Dictionary<string, object>();
        readonly Dictionary<string, RoomShop> newest = new Dictionary<string, RoomShop>();       // json files: each shop as last written, by its Id; MongoDB: as last read, by its mag collection
        readonly Dictionary<string, Account> live = new Dictionary<string, Account>();           // the account object the last login got: an older one's shop actions are refused
        readonly Dictionary<long, Unfinished> unfinished = new Dictionary<long, Unfinished>();   // sales whose note is still in the owner's shop, by number
        bool notesRead;
        long lastShopNumber;

        sealed class Unfinished { public string Owner = ""; public RoomShop Shop; public ShopSale Sale; }     // Owner: the owner's name (their mag document)

        object ShopLock(string key) { lock (shopGate) { if (!shopLocks.TryGetValue(key, out var o)) shopLocks[key] = o = new object(); return o; } }
        /// <summary>One account at a time: its login, and everything it does with a shop. Taken before a shop's lock, never after.</summary>
        object AccountLock(string xuid) => ShopLock("account " + xuid);
        object RoomLock(long room) => ShopLock("room " + room);
        bool IsLive(Account a) { lock (shopGate) return a != null && live.TryGetValue(a.Xuid, out var x) && ReferenceEquals(x, a); }
        long ShopNumber() { lock (shopGate) return lastShopNumber = Math.Max(NowMs() * 1000, lastShopNumber + 1); }

        static BagItem CopyOf(BagItem i, int count) => new BagItem { Code = i.Code, Name = i.Name, Type = i.Type, Count = count, Grind = i.Grind, GrindLimit = i.GrindLimit, CritAtp = i.CritAtp,
            CritElement = i.CritElement, Element = i.Element, ElementPercent = i.ElementPercent, PpUsed = i.PpUsed, Technics = new List<int>(i.Technics ?? new List<int>()) };

        static HashSet<uint> known;
        /// <summary>Whether the game has this item: only those are put out or shown.</summary>
        public static bool ShopKnows(BagItem i)
        {
            if (known == null) known = new HashSet<uint>(Shops.Catalog.Select(x => x.Code));
            return i != null && (known.Contains((uint)i.Code) || BagFile.ImportedName((uint)i.Code) != null);
        }

        const int NotForSaleAt = 0x13, NotForSale = 0x80;      // 823DF1F0: the game's own 'This item cannot be sold.' (8237F6C8)
        /// <summary>Whether an item may be put out: one the game has, not bound to its owner.</summary>
        public static bool ShopSells(BagItem i) => ShopKnows(i) && !BagFile.IsFixed(i) && (BagFile.HeldBlock(null, i)[NotForSaleAt] & NotForSale) == 0;

        /// <summary>
        /// A character's shop, read only: with MongoDB from their mag document each time, else as last written, whichever copy of the character this is. Empty when
        /// they never put anything out (a copy read before their first time doesn't know: ask with the character their own session has while they are online).
        /// </summary>
        public RoomShop ShopOf(Character owner) => owner == null ? new RoomShop() : ReadShop(owner, out _);

        /// <summary>sure false: MongoDB couldn't be read, so this is only the last one seen: shown, never changed.</summary>
        RoomShop ReadShop(Character c, out bool sure)
        {
            string home;
            if (mongo == null && c.ShopInDb) { sure = false; return new RoomShop { Room = c.RoomId }; }      // this run is without MongoDB, which has the shop
            try { home = ShopHome(c); }
            catch (Exception e) { Log.Warn("MongoDB read failed, " + c.Name + "'s shop is closed for now: " + e.Message); sure = false; return c.Shop ?? new RoomShop { Room = c.RoomId }; }
            var shop = ReadShop(home, c.Shop, c.RoomId, out sure);
            if (shop.Home.Length > 0 && shop.Home != c.Xuid) { Log.Warn("shop: what " + home + " holds is " + shop.Home + "'s, not " + c.Xuid + "'s: closed"); sure = false; return new RoomShop { Room = c.RoomId }; }
            return shop;
        }

        /// <summary>Where a character's shop is kept: their mag's collection, or without MongoDB (their json file, by the shop's own id) just their name.</summary>
        string ShopHome(Character c, bool claim = false) { if (mongo == null || mags == null) return c.Name; lock (gate) return MagHome(c, claim); }

        RoomShop ReadShop(string name, RoomShop own, long room, out bool sure)
        {
            sure = true;
            if (mongo == null || mags == null)
            {
                if (own == null) return new RoomShop { Room = room };
                lock (shopGate) return newest.TryGetValue(own.Id, out var n) && n.Version >= own.Version ? n : own;
            }
            string key = MagCollection(name);
            RoomShop shop;
            try
            {
                Dictionary<string, object> d;
                lock (gate) d = MagDoc(name);
                // no mag document at all: MongoDB is new here, and the shop of the json file still counts
                shop = own != null && (d == null || !d.ContainsKey(ShopField)) ? own : d != null && d.TryGetValue(ShopField, out var v) && v is Dictionary<string, object> f ? ShopFrom(f) : new RoomShop();
                if (shop.Room != room) { shop = shop.Next(); shop.Version--; shop.Room = room; }
            }
            catch (Exception e)
            {
                Log.Warn("MongoDB read failed, " + name + "'s shop is closed for now: " + e.Message);
                sure = false;
                lock (shopGate) return newest.TryGetValue(key, out var n) ? n : own ?? new RoomShop { Room = room };
            }
            lock (shopGate) newest[key] = shop;
            return shop;
        }

        // ---- the owner's side: storage, Meseta and shop in one write

        /// <summary>Puts part of a stored item out for sale (130F kind 0x11, 823CDF90): from its place in the stored list into the first free place of the shop.</summary>
        public ShopDone PutOut(Account a, Character c, int stored, int count, long price)
        {
            lock (AccountLock(a.Xuid)) lock (RoomLock(c.RoomId))
            {
                if (!Ready(a, c, out var shop, out string why)) return No(why);
                var list = MagItems(c).ToList();
                var item = stored >= 0 && stored < list.Count ? list[stored] : null;
                int place = shop.FirstFree();
                why = item == null ? "nothing is stored in slot " + stored
                    : !ShopSells(item) ? item.Name + " can't be sold"
                    : price < 1 || price > RoomShop.MostPrice ? "a price of " + price
                    : count < 1 || count > item.Count ? count + " of the " + item.Count + " stored"
                    : BagFile.StackMax((uint)item.Code) <= 1 && count != 1 ? count + " of an item that doesn't stack"
                    : place < 0 ? "all " + RoomShop.Places + " places are taken" : null;
                if (why != null) return No(why);
                if (!SaveNow(a)) return No("their own save couldn't be written");      // an item stored a moment ago leaves the bag there too, before it can be sold: a server stopped within seconds had it in both (added 2026-12-25)
                var moved = CopyOf(item, count);
                if (count >= item.Count) list.RemoveAt(stored); else { list[stored] = CopyOf(item, item.Count - count); }
                var next = shop.Next();
                next.Out[place] = new ShopSlot { No = ShopNumber(), Item = moved, Price = price };
                return WriteOwner(a, c, next, list, null) ? new ShopDone { Shop = next, Item = moved, Place = place, Price = price } : No("the save couldn't be written");
            }
        }

        /// <summary>Takes something back into storage (130D kind 0x11 all of it, 823CE0A8; 130F kind 0x12 some of a stack, 823CE2B0). count below 0: all.</summary>
        public ShopDone TakeBack(Account a, Character c, int place, long no, int count)
        {
            lock (AccountLock(a.Xuid)) lock (RoomLock(c.RoomId))
            {
                if (!Ready(a, c, out var shop, out string why)) return No(why);
                var slot = shop.At(place);
                if (slot == null || slot.No != no) return No("what was in shop slot " + place + " is gone");
                if (count < 0) count = slot.Item.Count;
                if (count < 1 || count > slot.Item.Count) return No(count + " of the " + slot.Item.Count + " out for sale");
                var moved = CopyOf(slot.Item, count);
                var list = MagItems(c).ToList();
                int limit = BagFile.StackMax((uint)moved.Code);
                int onto = limit <= 1 ? -1 : list.FindIndex(x => x.Code == moved.Code && x.Count + count <= limit);
                if (onto < 0 && list.Count >= Generated.MagActs.Capacity) return No("the storage is full");
                if (onto >= 0) list[onto] = CopyOf(list[onto], list[onto].Count + count); else list.Add(moved);
                var next = shop.Next();
                next.Out[place] = count == slot.Item.Count ? null : new ShopSlot { No = slot.No, Price = slot.Price, Item = CopyOf(slot.Item, slot.Item.Count - count) };
                return WriteOwner(a, c, next, list, null) ? new ShopDone { Shop = next, Item = moved, Place = place } : No("the save couldn't be written");
            }
        }

        /// <summary>A new price for what is in a place (130F kind 0x12, 823CE218).</summary>
        public ShopDone Reprice(Account a, Character c, int place, long no, long price)
        {
            lock (AccountLock(a.Xuid)) lock (RoomLock(c.RoomId))
            {
                if (!Ready(a, c, out var shop, out string why)) return No(why);
                var slot = shop.At(place);
                if (slot == null || slot.No != no) return No("what was in shop slot " + place + " is gone");
                if (price < 1 || price > RoomShop.MostPrice) return No("a price of " + price);
                var next = shop.Next();
                next.Out[place] = new ShopSlot { No = slot.No, Price = price, Item = slot.Item };
                return WriteOwner(a, c, next, null, null) ? new ShopDone { Shop = next, Item = slot.Item, Place = place, Price = price } : No("the save couldn't be written");
            }
        }

        /// <summary>What the shop took goes into the partner machine's Meseta, as much as it holds; the rest stays in the till. How much went in.</summary>
        public long EmptyTill(Account a, Character c)
        {
            if (c == null || !c.RoomAoti || ReadShop(c, out _).Till <= 0) return 0;      // a closed shop's money comes in too
            lock (AccountLock(a.Xuid)) lock (RoomLock(c.RoomId))
            {
                if (!Ready(a, c, out var shop, out _, open: false)) return 0;
                long kept = MagMesetaOf(c), into = Math.Min(shop.Till, Math.Max(0, Generated.MagActs.MesetaMax - kept));
                if (into <= 0) return 0;
                var next = shop.Next();
                next.Till -= into;
                return WriteOwner(a, c, next, null, kept + into) ? into : 0;
            }
        }

        static ShopDone No(string why) => new ShopDone { Why = why };

        bool Ready(Account a, Character c, out RoomShop shop, out string why, bool open = true)
        {
            shop = null;
            why = !IsLive(a) ? "their connection is an old one" : open && !c.RoomShop ? "their shop is closed" : null;
            if (why != null) return false;
            shop = ReadShop(c, out bool sure);
            if (!sure || !MagSettled(c)) { why = "the shop can't be read now"; return false; }
            if (shop.Id.Length == 0) shop = new RoomShop { Id = Guid.NewGuid().ToString("N"), Version = shop.Version, Out = shop.Out, Till = shop.Till, Sales = shop.Sales };
            shop.Home = a.Xuid;
            shop.Room = c.RoomId;
            return true;
        }

        /// <summary>The owner's change, all of it or nothing: one update of the mag document, or one json file.</summary>
        bool WriteOwner(Account a, Character c, RoomShop next, List<BagItem> stored, long? meseta)
        {
            if (mongo != null && mags != null)
            {
                var set = new Dictionary<string, object> { { ShopField, ShopDoc(next) } };
                if (stored != null) set[Generated.MagActs.StorageField] = stored.Select(it => (object)StoredEntry(it)).ToList();
                if (meseta != null) set[Generated.MagActs.MesetaField] = meseta.Value;
                string home;
                try { home = ShopHome(c, claim: true); }
                catch (Exception e) { Log.Warn("MongoDB can't be asked for " + c.Name + "'s mag: " + e.Message); return false; }
                if (!SetShop(home, next, set, out bool unknown))
                {
                    if (unknown) c.ShopTry = new ShopTry { Shop = next, Stored = stored, Meseta = meseta };
                    return false;
                }
                c.Shop = null;      // MongoDB's is the one: a copy in the json file would bring sold items back in a run without MongoDB
                c.ShopInDb = true;
                if (stored != null) c.MagStored = stored;
                if (meseta != null) c.MagMeseta = meseta.Value;
                return true;
            }
            lock (writing)      // the background writer never puts an older save of this account beside the new shop
            {
                var shop = c.Shop; var items = c.MagStored; long had = c.MagMeseta;
                RoomShop before;
                lock (shopGate) { newest.TryGetValue(next.Id, out before); newest[next.Id] = next; }
                c.Shop = next;
                if (stored != null) c.MagStored = stored;
                if (meseta != null) c.MagMeseta = meseta.Value;
                if (SaveNow(a)) return true;
                c.Shop = shop; c.MagStored = items; c.MagMeseta = had;
                lock (shopGate) { if (before == null) newest.Remove(next.Id); else newest[next.Id] = before; }
                try { Save(a); } catch (Exception e) { Log.Warn("shop: " + e.Message); }      // the refused change doesn't wait for the writer either
                return false;
            }
        }

        // ---- a sale

        /// <summary>
        /// A purchase (130F kind 0x14, 823CD6C0): the place still holds what the visitor saw (its number, code and price), there is enough of it, they can
        /// pay and their bag takes it, and it isn't their own shop.
        /// </summary>
        public ShopDone Buy(Account a, Character c, Character owner, int place, long no, uint code, long price, int count)
        {
            lock (AccountLock(a.Xuid)) lock (RoomLock(owner.RoomId))
            {
                if (!IsLive(a)) return No("their connection is an old one");
                if (ReferenceEquals(c, owner) || c.RoomId == owner.RoomId) return No("it is their own shop");
                if (!owner.RoomShop) return No(owner.Name + "'s shop is closed");
                var shop = ReadShop(owner, out bool sure);
                if (!sure) return No("the shop can't be read now");
                var slot = shop.At(place);
                if (slot == null || slot.No != no) return No("what was in shop slot " + place + " is sold or taken back");
                long total = slot.Price * count;
                string why = (uint)slot.Item.Code != code ? "shop slot " + place + " holds another item"
                    : slot.Price != price ? "the price is " + slot.Price + " now, they saw " + price
                    : count < 1 || count > slot.Item.Count ? count + " of the " + slot.Item.Count + " on sale"
                    : BagFile.StackMax(code) <= 1 && count != 1 ? count + " of an item that doesn't stack"
                    : total > c.Meseta ? "they carry only " + c.Meseta + " of " + total + " Meseta"
                    : !Fits(c, slot.Item, count) ? "their bag has no room for it" : null;
                if (why != null) return No(why);
                if (!SaveNow(a)) return No("the buyer's save couldn't be written");      // what they pay with is in their save, should the note have to be finished off

                string home = ShopHome(owner);      // known: the shop was just read there
                var sale = new ShopSale { No = ShopNumber(), Buyer = a.Xuid, BuyerSlot = c.Slot, BuyerName = c.Name, Item = CopyOf(slot.Item, count), Price = total };
                var next = shop.Next();
                next.Out[place] = count == slot.Item.Count ? null : new ShopSlot { No = slot.No, Price = slot.Price, Item = CopyOf(slot.Item, slot.Item.Count - count) };
                next.Till += total;
                next.Sales.Add(sale);
                lock (shopGate) unfinished[sale.No] = new Unfinished { Owner = home, Shop = next, Sale = sale };
                if (!WriteSale(home, next, out bool unknown))
                {
                    if (!unknown) lock (shopGate) unfinished.Remove(sale.No);
                    var late = No("the shop's save couldn't be written" + (unknown ? " (MongoDB didn't answer: if it did take the sale, " + c.Name + " gets it when it does, or at their next login)" : ""));
                    late.Late = unknown;
                    return late;
                }

                c.Meseta -= total;
                var into = Hand(c, sale.Item);
                c.ShopGot.Add(sale.No);
                bool saved = SaveNow(a);
                if (saved) DropNote(sale.No, c); else Log.Warn("shop: " + c.Name + "'s save couldn't be written after sale " + sale.No + "; it is finished off at their next login if it never is");
                return new ShopDone { Shop = next, Item = sale.Item, Into = into, Place = place, Price = total, Saved = saved };
            }
        }

        /// <summary>Whether the bag takes it, by the same rules as Hand.</summary>
        static bool Fits(Character c, BagItem item, int count)
        {
            int limit = BagFile.StackMax((uint)item.Code);
            if (limit <= 1) return c.Items.Count < BagFile.MaxItems;
            if (count > limit) return false;
            if (c.Items.Any(i => i.Code == item.Code && i.Count + count <= limit)) return true;
            if (!BagFile.NewStack((uint)item.Code) && c.Items.Any(i => i.Code == item.Code)) return false;
            return c.Items.Count < BagFile.MaxItems;
        }

        /// <summary>Into the bag, as out of the mag's storage (Lobby.MagTake): onto a stack where it stacks, else whole, with its grind, element and the rest.</summary>
        static BagItem Hand(Character c, BagItem item)
        {
            int before = c.Items.Count;
            BagItem into;
            if (BagFile.StackMax((uint)item.Code) <= 1) { into = CopyOf(item, item.Count); into.Id = BagFile.NewId(c); c.Items.Add(into); }
            else BagFile.Add(c, (uint)BagFile.NewId(c), (uint)item.Code, item.Name, item.Count, out into);
            if (c.Items.Count > before) BagFile.KeepOffPalette(c, into);
            return into;
        }

        /// <summary>The buyer's save holds the sale: its note goes out of the owner's shop, then its number out of the buyer's. Called under the shop's lock.</summary>
        void DropNote(long no, Character buyer)
        {
            Unfinished u;
            lock (shopGate) if (!unfinished.TryGetValue(no, out u)) return;
            var shop = ReadShop(u.Owner, u.Shop, u.Shop.Room, out bool sure);
            if (!sure) return;
            if (shop.Sales.Any(x => x.No == no))
            {
                var next = shop.Next();
                next.Sales.RemoveAll(x => x.No == no);
                if (!WriteSale(u.Owner, next, out _)) return;      // still there: it goes at the buyer's next login
            }
            lock (shopGate) unfinished.Remove(no);
            buyer?.ShopGot.Remove(no);
        }

        /// <summary>A change of the shop alone, whoever is online: one field of the mag document, or the shop in the account's json file, everything else in it as it was.</summary>
        bool WriteSale(string owner, RoomShop next, out bool unknown)
        {
            unknown = false;
            if (mongo != null && mags != null) return SetShop(owner, next, new Dictionary<string, object> { { ShopField, ShopDoc(next) } }, out unknown);
            lock (writing)
            {
                Snapshot waiting;
                lock (saves) if (!dueReal.TryGetValue(next.Home, out waiting)) dueSim.TryGetValue(next.Home, out waiting);
                RoomShop before;
                string p = PathFor(next.Home), body = waiting?.Body;
                try
                {
                    if (body == null) body = File.Exists(p) ? File.ReadAllText(p) : null;
                    if (body == null || !ShopsIn(body).Any(x => x.Id == next.Id)) return false;      // the character is gone, and the shop with it
                }
                catch (Exception e) { Log.Warn("shop: " + next.Home + "'s save couldn't be read: " + e.Message); return false; }
                lock (shopGate) { newest.TryGetValue(next.Id, out before); newest[next.Id] = next; }
                if (waiting != null) Write(waiting, IsSim(next.Home) ? dueSim : dueReal);      // NewestShops puts the new shop in it
                else WriteNow(next.Home, body);
                try { if (ShopsIn(File.ReadAllText(p)).Any(x => x.Id == next.Id && x.Version >= next.Version)) return true; }
                catch (Exception e) { Log.Warn("shop: " + next.Home + "'s save couldn't be read back: " + e.Message); }
                lock (shopGate) { if (before == null) newest.Remove(next.Id); else newest[next.Id] = before; }
                return false;
            }
        }

        static IEnumerable<RoomShop> ShopsIn(string body) => body.Contains("\"Shop\":{") ? Serializer().Deserialize<Account>(body).Characters.Where(x => x.Shop != null).Select(x => x.Shop).ToList() : Enumerable.Empty<RoomShop>();

        /// <summary>The mag document's update. When MongoDB doesn't say it was done, the document itself says whether it was; unknown when it can't be read either.</summary>
        bool SetShop(string owner, RoomShop next, Dictionary<string, object> set, out bool unknown)
        {
            unknown = false;
            bool ok = false;
            try { lock (gate) SetMag(owner, set); ok = true; }
            catch (Exception e)
            {
                Log.Warn("MongoDB write failed, " + owner + "'s shop: " + e.Message);
                var there = ReadShop(owner, null, next.Room, out bool sure);
                if (!sure) unknown = true; else ok = there.Id == next.Id && there.Version == next.Version;
            }
            if (ok) lock (shopGate) newest[MagCollection(owner)] = next;
            return ok;
        }

        /// <summary>An account's save written now, not in a few seconds. True when its json file or MongoDB holds it.</summary>
        bool SaveNow(Account a)
        {
            lock (writing)
            {
                for (int tries = 0; ; tries++)
                    try { Save(a); break; }
                    catch (InvalidOperationException e)      // its bag changed on another connection's thread while it was read
                    {
                        if (tries == 4) { Log.Warn("shop: " + a.Xuid + "'s save couldn't be made: " + e.Message); return false; }
                        System.Threading.Thread.Sleep(5);
                    }
                long number = a.SaveNumber;
                var due = IsSim(a.Xuid) ? dueSim : dueReal;
                Snapshot s;
                lock (saves) due.TryGetValue(a.Xuid, out s);
                if (s != null) Write(s, due);
                try
                {
                    var m = Regex.Match(File.ReadAllText(PathFor(a.Xuid)), "\"SaveNumber\":(\\d+)", RegexOptions.RightToLeft);
                    if (m.Success && long.Parse(m.Groups[1].Value) >= number) return true;
                }
                catch (Exception e) { Log.Warn("shop: " + a.Xuid + "'s save couldn't be read back: " + e.Message); }
                return mongo != null && SaveNumberInDb(a.Xuid) >= number;
            }
        }

        // ---- loading and saving accounts (called from Storage.cs)

        /// <summary>Without MongoDB: a save goes to its json file with the newest shops in it, so one made just before a sale never brings the sold item back.</summary>
        string NewestShops(string xuid, string body)
        {
            if (mongo != null) return body;
            lock (shopGate) if (!newest.Values.Any(x => x.Home == xuid)) return body;
            var a = Serializer().Deserialize<Account>(body);
            return TakeNewest(a) ? Serializer().Serialize(a) : body;
        }

        bool TakeNewest(Account a)
        {
            bool changed = false;
            lock (shopGate)
                foreach (var c in a.Characters)
                    if (c.Shop != null && newest.TryGetValue(c.Shop.Id, out var n) && n.Version > c.Shop.Version) { c.Shop = n; changed = true; }
            return changed;
        }

        /// <summary>Without MongoDB: the shops of an account as it was read. The copy on the player's PC may be the later save and still not know of a sale made since.</summary>
        void NoteShops(Account a)
        {
            if (a == null || mongo != null) return;
            lock (shopGate)
                foreach (var c in a.Characters)
                    if (c.Shop != null && (!newest.TryGetValue(c.Shop.Id, out var n) || n.Version < c.Shop.Version)) newest[c.Shop.Id] = c.Shop;
        }

        /// <summary>
        /// At login, before the player has anything: every sale to this account whose note is still in an owner's shop is finished off. In their save already
        /// (its number is there): only the note goes. Not in it: the item goes in and the price comes off, as the shop has it. Then the note goes.
        /// </summary>
        void FinishSales(Account a)
        {
            lock (shopGate) live[a.Xuid] = a;
            if (ReadNotes()) FinishSales(a, new List<ShopDone>());
        }

        /// <summary>In the game: the sales MongoDB didn't answer (ShopDone.Late), as far as it can be read now. False: not yet, ask again.</summary>
        public bool FinishLate(Account a, List<ShopDone> got)
        {
            lock (AccountLock(a.Xuid)) return !IsLive(a) || FinishSales(a, got);
        }

        bool FinishSales(Account a, List<ShopDone> got)
        {
            bool all = true;
            List<Unfinished> mine;
            lock (shopGate) mine = unfinished.Values.Where(u => u.Sale.Buyer == a.Xuid).ToList();
            foreach (var u in mine)
                lock (RoomLock(u.Shop.Room))
                {
                    var shop = ReadShop(u.Owner, u.Shop, u.Shop.Room, out bool sure);
                    if (!sure) { all = false; continue; }
                    var c = a.Characters.FirstOrDefault(x => x.Slot == u.Sale.BuyerSlot && x.Name == u.Sale.BuyerName);
                    if (shop.Sales.Any(x => x.No == u.Sale.No) && c != null && !c.ShopGot.Contains(u.Sale.No))
                    {
                        if (c.Meseta < u.Sale.Price || !Fits(c, u.Sale.Item, u.Sale.Item.Count))
                        {
                            Log.Warn("shop: sale " + u.Sale.No + " of " + u.Sale.Item.Name + " x" + u.Sale.Item.Count + " to " + c.Name + " still waits: " + (c.Meseta < u.Sale.Price ? "they carry " + c.Meseta + " of " + u.Sale.Price + " Meseta" : "their bag is full"));
                            continue;
                        }
                        c.Meseta -= u.Sale.Price;
                        got.Add(new ShopDone { Shop = shop, Item = u.Sale.Item, Into = Hand(c, u.Sale.Item), Price = u.Sale.Price });
                        c.ShopGot.Add(u.Sale.No);
                        if (!SaveNow(a)) continue;
                        Log.Info("shop: finished sale " + u.Sale.No + " the server was stopped in: " + c.Name + " has " + u.Sale.Item.Name + " x" + u.Sale.Item.Count + " for " + u.Sale.Price + " Meseta from " + u.Owner);
                    }
                    DropNote(u.Sale.No, c);
                }
            lock (shopGate) foreach (var c in a.Characters) c.ShopGot.RemoveAll(no => !unfinished.ContainsKey(no));
            return all;
        }

        /// <summary>Once, before the first login: the notes left in every shop by a server stopped in the middle of a sale. False: they couldn't all be read, the next login tries again.</summary>
        bool ReadNotes()
        {
            lock (ShopLock("notes"))
            {
                if (notesRead) return true;
                var found = new List<Unfinished>();
                try
                {
                    if (mongo != null && mags != null)
                    {
                        List<string> names;
                        lock (gate) names = mags.CollectionNames(magsDatabase);
                        foreach (var name in names.Where(x => x != Generated.MagActs.FeedsCollection))
                        {
                            Dictionary<string, object> d;
                            lock (gate) d = MagDoc(name);
                            if (d == null || !d.TryGetValue(ShopField, out var v) || !(v is Dictionary<string, object> f)) continue;
                            var shop = ShopFrom(f);
                            found.AddRange(shop.Sales.Select(x => new Unfinished { Owner = name, Shop = shop, Sale = x }));
                        }
                    }
                    else if (Directory.Exists(dir))
                        foreach (var p in Directory.GetFiles(dir, "*.json"))
                        {
                            string body = File.ReadAllText(p);
                            if (!body.Contains("\"Sales\":[{")) continue;
                            Account a;
                            try { a = Serializer().Deserialize<Account>(body); } catch (Exception e) { Log.Warn("shop: " + Path.GetFileName(p) + " unreadable: " + e.Message); continue; }
                            NoteShops(a);
                            foreach (var c in a.Characters.Where(x => x.Shop != null)) found.AddRange(c.Shop.Sales.Select(x => new Unfinished { Owner = c.Name, Shop = c.Shop, Sale = x }));
                        }
                }
                catch (Exception e) { Log.Warn("shop: the sales a stopped server left couldn't be read (" + e.Message + "); tried again at the next login"); return false; }
                lock (shopGate) foreach (var u in found) unfinished[u.Sale.No] = u;
                if (found.Count > 0) Log.Info("shop: " + found.Count + " sale(s) to finish off, left by a server stopped in the middle");
                return notesRead = true;
            }
        }

        // ---- the mag document's "shop" field

        static Dictionary<string, object> ShopEntry(BagItem i)
        {
            var f = StoredEntry(i);
            if (i.Technics != null && i.Technics.Count > 0) f["technics"] = i.Technics.Select(x => (object)x).ToList();
            return f;
        }

        static Dictionary<string, object> ShopDoc(RoomShop s) => new Dictionary<string, object> {
            { "id", s.Id }, { "home", s.Home }, { "room", s.Room }, { "version", s.Version }, { "till", s.Till },
            { "items", Enumerable.Range(0, RoomShop.Places).Where(i => s.At(i) != null).Select(i => { var f = ShopEntry(s.At(i).Item); f["slot"] = i; f["price"] = s.At(i).Price; f["no"] = s.At(i).No; return (object)f; }).ToList() },
            { "sales", s.Sales.Select(x => (object)new Dictionary<string, object> { { "no", x.No }, { "buyer", x.Buyer }, { "buyerSlot", x.BuyerSlot }, { "buyerName", x.BuyerName }, { "price", x.Price }, { "item", ShopEntry(x.Item) } }).ToList() } };

        static long Whole(Dictionary<string, object> d, string k) { try { return d.TryGetValue(k, out var v) && v != null ? Convert.ToInt64(v) : 0; } catch { return 0; } }

        static BagItem ShopItem(Dictionary<string, object> d)
        {
            uint code = Code(Str(d, "item"));
            string name = Str(d, "name").Trim();
            if (code == 0) code = Shops.Catalog.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))?.Code ?? 0;      // a host's own entry by name
            return new BagItem { Code = code, Name = name, Type = (int)(code >> 24), Count = Math.Max(1, (int)Whole(d, "count")), Grind = (int)Whole(d, "grind"), GrindLimit = (int)Whole(d, "grindLimit"),
                CritAtp = (int)Whole(d, "critAtp"), CritElement = (int)Whole(d, "critElement"), Element = (int)Whole(d, "element"), ElementPercent = (int)Whole(d, "elementPercent"), PpUsed = (int)Whole(d, "ppUsed"),
                Technics = d.TryGetValue("technics", out var t) && t is List<object> l ? l.Select(Convert.ToInt32).ToList() : new List<int>() };
        }

        static RoomShop ShopFrom(Dictionary<string, object> d)
        {
            var s = new RoomShop { Id = Str(d, "id"), Home = Str(d, "home"), Room = Whole(d, "room"), Version = Whole(d, "version"), Till = Math.Max(0, Whole(d, "till")) };
            if (d.TryGetValue("items", out var v) && v is List<object> items)
                foreach (var f in items.OfType<Dictionary<string, object>>())
                {
                    int at = (int)Whole(f, "slot");
                    if (at < 0 || at >= RoomShop.Places || s.Out[at] != null) continue;
                    s.Out[at] = new ShopSlot { No = Whole(f, "no"), Price = Math.Max(1, Math.Min(RoomShop.MostPrice, Whole(f, "price"))), Item = ShopItem(f) };
                }
            if (d.TryGetValue("sales", out var n) && n is List<object> sales)
                foreach (var f in sales.OfType<Dictionary<string, object>>())
                    if (f.TryGetValue("item", out var it) && it is Dictionary<string, object> item)
                        s.Sales.Add(new ShopSale { No = Whole(f, "no"), Buyer = Str(f, "buyer"), BuyerSlot = (int)Whole(f, "buyerSlot"), BuyerName = Str(f, "buyerName"), Price = Whole(f, "price"), Item = ShopItem(item) });
            return s;
        }
    }
}
