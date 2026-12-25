using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// The shop of a shop room (added 2026-12-25): what the game's own offline server does (823CECF0 cases 0x11, 0x12, 0x14; 823CE788 cases 0x10-0x12) with the
    /// shop kept by Storage (RoomShops.cs). The game's windows ask for the lists as they open (130D kind 0x0C, +0x38 2 and 3; TMyRoomMenuShopStock 8237F850,
    /// ShopList 8237E7F0, ShopGuest 8237E128) and close after every single thing done, so what a packet means is what the list last sent to that player
    /// showed (Seen): anything else is refused, and so is a second one from the same list.
    /// </summary>
    public sealed partial class Lobby
    {
        const int ShopBlock = 0x2C;      // 1323 +0x2C / 130A +0x34: the room block (packets.json room-shop); the places below are in it
        const int ShopAdAt = 0x48, ShopItemsAt = 0x144, ShopPricesAt = 0x544, ShopOpenAt = 0x5C4, ShopVisitorsAt = 0x5C8, ShopFlagsAt = 0xC10, ShopDetailsAt = 0x1540;      // 82214E88, 823D0D10; details: 1323 +0x156C, 130A +0x1574
        const ushort PutOutKind = 0x11, ChangeKind = 0x12, BuyKind = 0x14;      // 130F +0x30
        const int StorePriceAt = 0x34, StoreManyAt = 0x38;
        const uint VisitorsKind = 2, BoughtKind = 0x13, CantFeedLevel = 99;      // 130E +0x30 (823C9D70, 823C9DC8); 8236D108: level 99 shows the game's 'can't' message

        /// <summary>How many visitors a room had so far (the visitor log fills it in, LobbyVisits.cs).</summary>
        public static Func<Character, int> VisitorsSoFar = c => 0;
        /// <summary>The session of a room's owner, wherever they are in the game; null when they aren't.</summary>
        static Session OwnerOnline(Character owner) => Online().FirstOrDefault(o => o.Character != null && o.Character.RoomId == owner.RoomId);

        /// <summary>The lists a player was last sent: each shop place's number, for the owner also the stored items. Used: something was done with them already.</summary>
        sealed class Seen { public long Room; public long[] No = new long[RoomShop.Places]; public string Stored; public bool Used; }
        static readonly ConditionalWeakTable<Session, Seen> seenByVisitor = new ConditionalWeakTable<Session, Seen>();
        static readonly ConditionalWeakTable<Character, Seen> seenByOwner = new ConditionalWeakTable<Character, Seen>();

        static void Note<T>(ConditionalWeakTable<T, Seen> table, T who, Seen seen) where T : class { lock (table) { table.Remove(who); table.Add(who, seen); } }

        /// <summary>The list this player acts on, once: null when none was sent for this room or it was used already.</summary>
        static Seen Take<T>(ConditionalWeakTable<T, Seen> table, T who, long room) where T : class
        {
            lock (table)
            {
                if (!table.TryGetValue(who, out var seen) || seen.Used || seen.Room != room) return null;
                seen.Used = true;
                return seen;
            }
        }

        static string StoredAs(IEnumerable<BagItem> stored) => string.Join("|", stored.Select(i => i.Code + "," + i.Count + "," + i.Grind + "," + i.Element + "," + i.ElementPercent + "," + i.PpUsed + "," + i.GrindLimit + "," + i.CritAtp + "," + i.CritElement));

        /// <summary>The room's shop to one player (S2C 1323): before the room itself, so the mag stands in the shop (823632D8 reads +0x5C4), and to a visitor who asks.</summary>
        void SendShop(Session s)
        {
            var block = new byte[RoomShopInfo.ShopSize];
            if (s.RoomOwner == null) FillTill(s);
            var owner = ShopOwner(s);
            var shop = FillShop(block, owner);
            if (s.RoomOwner != null) Note(seenByVisitor, s, SeenIn(shop, owner));
            s.Conn.Send(RoomShopInfo.Build(s.Lid, s.Gid, block));
        }

        /// <summary>Whose shop this player stands in: the character the owner's own session has while they are in the game, never an older copy of it.</summary>
        static Character ShopOwner(Session s) => s.RoomOwner == null ? s.Character : OwnerOnline(s.RoomOwner)?.Character ?? s.RoomOwner;

        /// <summary>The owner's own shop into their storage packet (130A, SendStorage): the lists their next shop action is about.</summary>
        void ShopInto(byte[] b, Character owner)
        {
            var seen = SeenIn(FillShop(b, owner), owner);
            seen.Stored = StoredAs(owner.MagStored);      // the list just sent (Storage.MagItems keeps it there)
            Note(seenByOwner, owner, seen);
        }

        static Seen SeenIn(RoomShop shop, Character owner)
        {
            var seen = new Seen { Room = owner.RoomId };
            for (int i = 0; i < RoomShop.Places; i++) if (Shown(shop.At(i))) seen.No[i] = shop.At(i).No;
            return seen;
        }

        static bool Shown(ShopSlot slot) => slot != null && Storage.ShopKnows(slot.Item);

        /// <summary>The shop written into a room block that starts at the beginning of b: ad, 32 items (first word the place, FFFFFFFF and nothing else when empty, 823DEF88), prices, flags, visitors, and the items' details.</summary>
        RoomShop FillShop(byte[] b, Character owner)
        {
            var shop = owner.RoomShop ? storage.ShopOf(owner) : new RoomShop();
            if (owner.MagText.Length > 0) W.Bytes(b, ShopAdAt, Convert.FromBase64String(owner.MagText), MagTextBytes);
            for (int i = 0; i < RoomShop.Places; i++)
            {
                int at = ShopItemsAt + i * BagFile.ItemBytes;
                var slot = shop.At(i);
                if (!Shown(slot)) { W.U32(b, at, uint.MaxValue); continue; }
                var item = slot.Item;
                var block = BagFile.HeldBlock(null, item);
                W.U32(block, 0, (uint)i);
                W.Bytes(b, at, block, BagFile.ItemBytes);
                W.U32(b, ShopPricesAt + i * 4, (uint)slot.Price);
                W.Bytes(b, ShopDetailsAt + i * BagFile.FullDetailBytes, BagFile.FullDetail((uint)item.Code, item.Name, item.Element, item.ElementPercent), BagFile.FullDetailBytes);
            }
            W.U32(b, ShopOpenAt, owner.RoomShop ? 1u : 0);
            W.U32(b, ShopFlagsAt, owner.RoomShop ? 1u : 0);
            W.U32(b, ShopVisitorsAt, (uint)Math.Max(0, VisitorsSoFar(owner)));
            return shop;
        }

        /// <summary>The shop's money into the partner machine, in the owner's own room only.</summary>
        void FillTill(Session s)
        {
            long into = storage.EmptyTill(s.Account, s.Character);
            if (into > 0) Log.Info(s.Character.Name + "'s shop put " + into + " Meseta in the mag (" + s.Character.MagMeseta + " in it)");
        }

        /// <summary>
        /// 130D kinds of the shop and a visitor's (true: done here). A visitor's own mag, storage, Meseta and song are never touched from somebody else's room, nor
        /// the owner's: the game shows a visitor only the shop, the boards, the mag's status and the way back (8237D560), and those are answered.
        /// </summary>
        bool ShopAct(Session s, string does, byte[] p)
        {
            var c = s.Character;
            bool visitor = s.RoomOwner != null;
            switch (does)
            {
                case "shop-visitors":
                    s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, VisitorsKind, 0, (uint)Math.Max(0, VisitorsSoFar(OwnerFor(s)))));
                    return true;
                case "shop-take":
                    if (visitor) Log.Info(c.Name + " can't take from " + s.RoomOwner.Name + "'s shop: it isn't theirs");
                    else ShopTakeBack(s, (int)Plain(RoomAct.Count(p), RoomShop.Places), -1);
                    return true;
                case "shop-open":
                    Log.Info(c.Name + " asked to " + (RoomAct.Count(p) != 0 ? "open" : "close") + " the shop: only the Open Shop and Close Shop tickets do that");
                    return true;
            }
            if (!visitor)
            {
                if (does == "resend" && Plain(RoomAct.Stored(p), 4) == 0) FillTill(s);      // the room comes next, with the mag's Meseta
                return false;
            }
            switch (does)
            {
                case "resend": case "ready": case "jukebox-open": return false;      // the room or the shop again; the storage window's answer; the songs' names
                case "synth-data": SendBoardsOf(s, storage.MagView(s.RoomOwner)); return true;
                case "feed-ready": s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, (uint)Generated.MagActs.FeedReadyKind, 1, CantFeedLevel)); return true;
                case "meseta-in": case "meseta-out": SendMoney(s); break;
                default: if (does.StartsWith("phone")) return false; break;      // the Vision phone (LobbyPhone.cs)
            }
            Log.Info(c.Name + " can't do that in " + s.RoomOwner.Name + "'s room (130D " + does + ")");
            return true;
        }

        /// <summary>130F kinds of the shop, a remodeling ticket, and a visitor's (true: done here). A visitor stores, feeds and makes nothing here, only buys.</summary>
        bool ShopStore(Session s, byte[] p)
        {
            ushort kind = StoreItem.Kind(p);
            if (s.RoomOwner != null)
            {
                if (kind == BuyKind) RoomShopBuy(s, p); else Log.Info(s.Character.Name + " can't do that in " + s.RoomOwner.Name + "'s room (130F kind " + kind + ")");
                return true;
            }
            switch (kind)
            {
                case RemodelKind: Remodel(s, p); return true;
                case PutOutKind: ShopPutOut(s, StoreItem.Count(p), R.U32(p, StorePriceAt), R.U32(p, StoreManyAt)); return true;
                case ChangeKind: ShopChange(s, StoreItem.Count(p), (int)R.U32(p, StorePriceAt), (int)R.U32(p, StoreManyAt)); return true;
                case BuyKind: Bought(s, false); Log.Info(s.Character.Name + " can't buy from their own shop"); return true;
                default: return false;
            }
        }

        /// <summary>Put out for sale (82369978: +0x32 the stored item's place, +0x34 the price of one, +0x38 how many). The window closes; the next one asks for the lists.</summary>
        void ShopPutOut(Session s, int stored, uint price, uint many)
        {
            var c = s.Character;
            var seen = Take(seenByOwner, c, c.RoomId);
            string why = seen == null ? "the list it came from was used already" : seen.Stored != StoredAs(storage.MagItems(c)) ? "the storage isn't what their list showed" : null;
            var done = why != null ? new ShopDone { Why = why } : storage.PutOut(s.Account, c, stored, many > int.MaxValue ? -1 : (int)many, price);
            if (done.Why != null) { Log.Info(c.Name + " can't put stored item " + stored + " x" + many + " out for " + price + " Meseta: " + done.Why); return; }
            storage.Save(s.Account);
            Log.Info(c.Name + " put " + done.Item.Name + " x" + done.Item.Count + " out for sale at " + done.Price + " Meseta each (shop slot " + done.Place + ", " + done.Shop.Count() + " of " + RoomShop.Places + " used)");
            Melty.Pass("shop-put-out");
        }

        /// <summary>Edit shop (82369AF8: +0x32 the shop slot): Change price (+0x34, else -1), or Put in storage for part of a stack (+0x38 how many go back, else -1; 823CE2B0 takes them off the shop).</summary>
        void ShopChange(Session s, int place, int price, int back)
        {
            var c = s.Character;
            if (price >= 0)
            {
                var seen = Take(seenByOwner, c, c.RoomId);
                long no = place < RoomShop.Places && seen != null ? seen.No[place] : 0;
                var done = no == 0 ? new ShopDone { Why = seen == null ? "the list it came from was used already" : "their list showed nothing there" } : storage.Reprice(s.Account, c, place, no, price);
                if (done.Why != null) Log.Info(c.Name + " can't change the price of shop slot " + place + " to " + price + ": " + done.Why);
                else { Log.Info(c.Name + " sells " + done.Item.Name + " at " + price + " Meseta each now (shop slot " + place + ")"); Melty.Pass("shop-repriced"); }
            }
            else if (back >= 0) ShopTakeBack(s, place, back);
        }

        /// <summary>Put in storage: all of a shop slot (130D kind 0x11), or some of its stack.</summary>
        void ShopTakeBack(Session s, int place, int count)
        {
            var c = s.Character;
            var seen = Take(seenByOwner, c, c.RoomId);
            long no = seen != null && place >= 0 && place < RoomShop.Places ? seen.No[place] : 0;
            var done = no == 0 ? new ShopDone { Why = seen == null ? "the list it came from was used already" : "their list showed nothing there" } : storage.TakeBack(s.Account, c, place, no, count);
            if (done.Why != null) { Log.Info(c.Name + " can't take shop slot " + place + (count < 0 ? "" : " x" + count) + " back into storage: " + done.Why); return; }
            storage.Save(s.Account);
            Log.Info(c.Name + " took " + done.Item.Name + " x" + done.Item.Count + " back from shop slot " + place + " into the mag (" + done.Shop.Count() + " of " + RoomShop.Places + " used)");
            Melty.Pass("shop-taken-back");
        }

        /// <summary>The purchase window waits for this (8237DC90 state 6): 1 bought, 0 'We're sorry, we've just sold out of that item.'</summary>
        void Bought(Session s, bool done) => s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, BoughtKind, 0, done ? 1u : 0));

        /// <summary>
        /// A purchase (82369C28: +0x32 the shop slot, +0x34 the price of one as the visitor saw it, +0x38 how many, +0x48 the item): checked and written by
        /// Storage.Buy, then as 823CD6C0 answers: the Meseta off, the item into the bag (as MagTake), and the window's answer. Always answered.
        /// </summary>
        void RoomShopBuy(Session s, byte[] p)
        {
            var c = s.Character;
            var owner = ShopOwner(s);
            int place = StoreItem.Count(p);
            uint price = R.U32(p, StorePriceAt), many = R.U32(p, StoreManyAt), code = R.U32Be(StoreItem.Item(p), 4);
            ShopDone done;
            try
            {
                var seen = Take(seenByVisitor, s, owner.RoomId);
                long no = seen != null && place < RoomShop.Places ? seen.No[place] : 0;
                done = no == 0 ? new ShopDone { Why = seen == null ? "the list it came from was used already" : "their list showed nothing there" }
                    : storage.Buy(s.Account, c, owner, place, no, code, price, many > int.MaxValue ? -1 : (int)many);
            }
            catch (Exception e) { Log.Warn("shop: " + c.Name + "'s purchase failed: " + e); done = new ShopDone { Why = e.Message }; }
            if (done.Why != null)
            {
                Log.Info(c.Name + " can't buy shop slot " + place + " x" + many + " from " + owner.Name + ": " + done.Why);
                Bought(s, false);
                if (done.Late) BuyLate(s, s.Account, LateTries);
                return;
            }
            var item = done.Item;
            SendBought(s, done);
            Bought(s, true);
            Log.Info(c.Name + " bought " + item.Name + " x" + item.Count + " from " + owner.Name + "'s shop for " + done.Price + " Meseta (slot " + place + ", " + (done.Shop.At(place)?.Item.Count ?? 0) + " left; " + c.Meseta + " carried)");
            Melty.Pass("shop-bought");
            try      // the owner's lists aren't sent again: a window they have open would keep showing the old one, and every window asks as it opens
            {
                var told = OwnerOnline(owner);
                if (told != null) Say(told, c.Name + " bought " + item.Name + (item.Count > 1 ? " x" + item.Count : "") + " for " + done.Price + " Meseta.");
            }
            catch (Exception e) { Log.Warn("shop: " + owner.Name + " wasn't told of a sale: " + e.Message); }
        }

        void SendBought(Session s, ShopDone done)
        {
            var item = done.Item;
            SendMoney(s);
            // the whole item for a new one, how many came for a stack, as out of the mag's storage
            var block = BagFile.StackMax((uint)item.Code) <= 1 ? BagFile.HeldBlock(s.Character, done.Into) : BagFile.ItemBlock((uint)done.Into.Id, (uint)item.Code, item.Count);
            s.Conn.Send(ItemPickReply.Build(s.Lid, s.Gid, s.Gid, s.Lid, Generated.MagActs.NoPaletteSlot, ActToBag, PickOne, 0, block, BagFile.FullDetail((uint)item.Code, item.Name, item.Element, item.ElementPercent)));
        }

        const int LateMs = 6000, LateTries = 20;

        /// <summary>A purchase MongoDB took without answering: asked again until it can be read, and handed over while the buyer is still in the room; else at their next login (Storage.FinishSales).</summary>
        void BuyLate(Session s, Account a, int tries)
        {
            System.Threading.Tasks.Task.Delay(LateMs).ContinueWith(_ =>
            {
                try
                {
                    lock (s)
                    {
                        if (s.Ended || s.Account != a || s.Character == null || s.Lobby != this) return;
                        var got = new System.Collections.Generic.List<ShopDone>();
                        bool all = storage.FinishLate(a, got);
                        foreach (var done in got)
                        {
                            SendBought(s, done);
                            Say(s, "Your purchase came through: " + done.Item.Name + (done.Item.Count > 1 ? " x" + done.Item.Count : "") + ".");
                        }
                        if (!all && tries > 1) BuyLate(s, a, tries - 1);
                    }
                }
                catch (Exception e) { Log.Warn("shop: a late purchase of " + a.Xuid + " wasn't finished: " + e.Message); }
            });
        }

        /// <summary>
        /// View synthesis entries in somebody's room (TMyRoomMenuShopGuest 8237DB08 empties the synthesis manager and asks, 130D kind 7): the owner's boards, as their own window
        /// gets them (SendSynthData, offline 823D0AA0), to read: nothing can be made now (131B kind 2 +0x5E 0) and nothing taken out (130E 0xB 0).
        /// </summary>
        void SendBoardsOf(Session s, Character owner)
        {
            var slots = storage.MagBoardsOf(owner);
            var none = new byte[BoardBytes];
            int boards = 0;
            for (ushort slot = 0; slot < Generated.MagActs.BoardSlots; slot++)
            {
                var block = slots[slot];
                if (block != null) boards++;
                var recipe = RecipeOf(block);
                var job = JobOf(owner, slot);
                int place = job?.Place ?? (recipe != null && recipe.Materials.Any(m => m.How == 1) ? -1 : 0);
                ushort state = (ushort)((job != null ? 1 : 0) + (recipe != null && recipe.Materials.Any(m => m.How == 1) ? 10 : 0));
                var (used, all) = recipe == null ? (0, 0) : BoardUses(owner, slot, recipe);
                s.Conn.Send(SynthSlot.Build(s.Lid, s.Gid, SynthBoardKind, slot, state, (ushort)(block != null && (recipe == null || AtOnce(recipe)) ? 1 : 0), 0, block ?? none, (ushort)used, (ushort)all, 0, BoardName(block)));
                s.Conn.Send(SynthSlot.Build(s.Lid, s.Gid, SynthSlotKind, slot, (ushort)(recipe == null ? 0 : Synthesis.SuccessPercent), (ushort)(job?.Count ?? 0), (uint)(job == null ? 0 : job.MinutesLeft),
                    recipe == null ? none : BagFile.ItemBlock(0, OutputOf(recipe, place).Product, 1), 0, 0, 0, new byte[NameBytes]));
                s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, (uint)Synthesis.TakeReplyKind, slot, 0));
                for (ushort m = 0; m < Generated.MagActs.MaterialSlots; m++) s.Conn.Send(MaterialSlot(s, slot, m, recipe, place, new List<BagItem>()));      // what it takes; not what the owner has
            }
            Log.Info(s.Character.Name + " looks at " + owner.Name + "'s boards: " + boards);
        }
    }
}
