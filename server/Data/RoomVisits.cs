using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Data
{
    /// <summary>
    /// One visit as a character's save keeps it (added 2026-12-25): in Character.RoomVisitors who came (Room = the visitor's own room's number, so the log's
    /// 'Go to room' leads to them), in Character.RoomsVisited whose room it was. Lists are replaced whole, never changed in place: a save may be reading them.
    /// </summary>
    public sealed class RoomVisit
    {
        public DateTime When;
        public uint Room;
        public string Name = "";
    }

    /// <summary>
    /// Whose room a number is, online or not (added 2026-12-25: Your Room's visits and the shop search). A row for every character of every real account, read
    /// once when first needed and kept in step by every save (RoomsSaved) and deletion (RoomsForgotten). An owner who is online is always the Character their
    /// own session has; one who isn't is read from the newest save there is, without saving, and every visitor of the room shares that one copy.
    /// </summary>
    public sealed partial class Storage
    {
        sealed class RoomRow { public string Xuid = ""; public int Slot; public uint Room; public Account Account; public Character Character; }

        /// <summary>One room for the shop search and the lists: read from the character as it is now.</summary>
        public sealed class RoomKnown { public uint Room; public Character Owner; public DateTime Played; }

        readonly object roomsGate = new object();      // guards rooms and roomGates; never held while an account is written
        readonly Dictionary<string, RoomRow> rooms = new Dictionary<string, RoomRow>(StringComparer.OrdinalIgnoreCase);      // "<xuid>:<slot>"
        readonly Dictionary<string, object> roomGates = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        readonly ConditionalWeakTable<Character, Account> roomAccounts = new ConditionalWeakTable<Character, Account>();      // the account object each character object belongs to
        volatile bool roomsRead;

        /// <summary>The account object of a player in the game now, null when they aren't (set by GameProtocolServer: the newest game session with that Xbox ID and an account).</summary>
        public Func<string, Account> LiveAccount = xuid => null;
        /// <summary>The Character object a visitor of this room already has as its owner, null when nobody visits (set by GameProtocolServer: a session's RoomOwner).</summary>
        public Func<uint, Character> RoomInUse = room => null;

        /// <summary>The number a room goes by to everyone but its owner, from the character's RoomId: clear of player numbers (from 10000001) and of the cards'
        /// (0x7D.., 0x7E..), and below 0x80000000, as the phone's windows show it with %d (822D07D8).</summary>
        public static uint RoomGidOf(long roomId) => 0x40000000 | (uint)roomId & 0x1FFFFFFF;

        /// <summary>A character's first room id, from their Xbox ID and slot (as GameProtocolServer.RoomNumber).</summary>
        static long RoomHash(string xuid, int slot)
        {
            const uint offset = 2166136261, prime = 16777619;
            uint h = offset;
            foreach (char ch in xuid + ":" + slot) h = (h ^ ch) * prime;
            return h;
        }

        static bool HasRooms(string xuid) => !string.IsNullOrEmpty(xuid) && !IsSim(xuid) && !xuid.StartsWith("unknown-", StringComparison.Ordinal);
        static string RoomKey(string xuid, int slot) => xuid + ":" + slot;

        /// <summary>An account as last saved, only to read: the save still waiting, else the newer of MongoDB's and the json file's. Nothing is saved or renumbered (LoadAccount does both).</summary>
        Account AccountToRead(string xuid)
        {
            var a = Waiting(xuid);
            if (a == null)
            {
                Account fromDb = null, fromFile = null;
                if (mongo != null)
                    try { Dictionary<string, object> d; lock (gate) d = mongo.FindById(xuid); if (d != null) fromDb = FromDocument(d); }
                    catch (Exception e) { Log.Warn("MongoDB read failed, using the json file: " + e.Message); }
                var p = PathFor(xuid);
                if (File.Exists(p))
                    try { fromFile = Serializer().Deserialize<Account>(File.ReadAllText(p)); }
                    catch (Exception e) { Log.Warn("account " + xuid + " unreadable: " + e.Message); }
                a = fromDb == null || fromFile != null && fromFile.SaveNumber > fromDb.SaveNumber ? fromFile : fromDb;
            }
            if (a != null) { a.Xuid = xuid; Stamp(a); }
            return a;
        }

        void ReadRooms()
        {
            if (roomsRead) return;
            List<string> ids;
            bool all = true;
            try { ids = AccountIds(); }
            catch (Exception e)      // the player coming in now still gets in; MongoDB is asked again the next time (added 2026-12-25)
            {
                all = false;
                Log.Warn("rooms: MongoDB's accounts couldn't be read, the json files' for now: " + e.Message);
                ids = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)).ToList() : new List<string>();
            }
            ids = ids.Where(HasRooms).ToList();
            foreach (var id in ids)
            {
                lock (roomsGate) if (rooms.Values.Any(r => string.Equals(r.Xuid, id, StringComparison.OrdinalIgnoreCase))) continue;      // saved since the start: already there, and newer
                var a = AccountToRead(id);
                if (a == null) continue;
                lock (roomsGate) if (!rooms.Values.Any(r => string.Equals(r.Xuid, id, StringComparison.OrdinalIgnoreCase))) SetRooms(a);
            }
            if (roomsRead || !all) return;
            roomsRead = true;
            lock (roomsGate) Log.Info("rooms: " + rooms.Count + " character(s) of " + ids.Count + " account(s), " + rooms.Values.Count(r => r.Character.RoomShop) + " with a shop room");
        }

        /// <summary>The account's rows, from this object of it (roomsGate held).</summary>
        void SetRooms(Account a)
        {
            foreach (var gone in rooms.Values.Where(r => string.Equals(r.Xuid, a.Xuid, StringComparison.OrdinalIgnoreCase) && a.InSlot(r.Slot) == null).ToList()) rooms.Remove(RoomKey(gone.Xuid, gone.Slot));
            foreach (var c in a.Characters.ToList())
            {
                rooms.TryGetValue(RoomKey(a.Xuid, c.Slot), out var had);
                rooms[RoomKey(a.Xuid, c.Slot)] = new RoomRow { Xuid = a.Xuid, Slot = c.Slot, Account = a, Character = c, Room = c.RoomId != 0 ? RoomGidOf(c.RoomId) : had?.Room ?? RoomGidOf(FreeRoomId(a.Xuid, c.Slot, RoomHash(a.Xuid, c.Slot))) };
                roomAccounts.Remove(c);
                roomAccounts.Add(c, a);
            }
        }

        /// <summary>The first room id from this one on that no other character's room goes by (roomsGate held): the numbers are 32-bit hashes and two could be the same.</summary>
        long FreeRoomId(string xuid, int slot, long id)
        {
            while (id == 0 || rooms.Values.Any(r => r.Room == RoomGidOf(id) && !(r.Slot == slot && string.Equals(r.Xuid, xuid, StringComparison.OrdinalIgnoreCase)))) id = (id + 1) & 0xFFFFFFFF;
            return id;
        }

        /// <summary>The room id of a character on the way into the game: the one they have, or their first; another when somebody else's room goes by the same number (whoever is there first keeps it).</summary>
        public long RoomIdFor(string xuid, int slot, long has)
        {
            if (!HasRooms(xuid)) return has != 0 ? has : RoomHash(xuid, slot);
            ReadRooms();
            lock (roomsGate)
            {
                long id = FreeRoomId(xuid, slot, has != 0 ? has : RoomHash(xuid, slot));
                if (has != 0 && id != has) Log.Warn("rooms: " + xuid + " slot " + slot + "'s room number " + has + " is another character's too; now " + id);
                if (rooms.TryGetValue(RoomKey(xuid, slot), out var row)) row.Room = RoomGidOf(id);
                return id;
            }
        }

        /// <summary>An account was saved (Save, Saves.cs): its characters are what the search and the lists show from now on.</summary>
        void RoomsSaved(Account a)
        {
            if (!HasRooms(a.Xuid)) return;
            lock (roomsGate) SetRooms(a);
        }

        /// <summary>The Player Account Manager deleted an account or one of its characters (Remove, Saves.cs).</summary>
        void RoomsForgotten(string xuid)
        {
            lock (roomsGate) foreach (var gone in rooms.Where(r => string.Equals(r.Value.Xuid, xuid, StringComparison.OrdinalIgnoreCase)).Select(r => r.Key).ToList()) rooms.Remove(gone);
            var left = HasRooms(xuid) ? AccountToRead(xuid) : null;
            if (left != null) lock (roomsGate) SetRooms(left);
        }

        /// <summary>
        /// The room with this number (Lobby.RoomGid): its owner's Xbox ID and their Character. Online: the object their session has. Not online: the object the
        /// room's visitors already have, else read now from the newest save. (null, null): nobody's room.
        /// </summary>
        public (string Xuid, Character Owner) RoomHostOf(uint room)
        {
            ReadRooms();
            RoomRow row;
            lock (roomsGate) row = rooms.Values.FirstOrDefault(r => r.Room == room);
            if (row == null) return (null, null);
            lock (RoomGate(row.Xuid))
            {
                var a = LiveAccount(row.Xuid);
                var c = a?.InSlot(row.Slot);
                if (a == null)
                {
                    var used = RoomInUse(room);
                    if (used != null && AccountOf(used)?.InSlot(used.Slot) == used && !Behind(AccountOf(used))) return (row.Xuid, used);      // unless the owner's login read a newer one meanwhile
                    a = AccountToRead(row.Xuid);
                    c = a?.InSlot(row.Slot);
                    if (a == null) { RoomsForgotten(row.Xuid); return (null, null); }
                }
                lock (roomsGate) SetRooms(a);
                if (c == null || c.RoomId != 0 && RoomGidOf(c.RoomId) != room) return (null, null);
                if (c.RoomId == 0) lock (roomsGate) c.RoomId = FreeRoomId(row.Xuid, row.Slot, RoomHash(row.Xuid, row.Slot));      // never entered the game since rooms got numbers
                return (row.Xuid, c);
            }
        }

        /// <summary>
        /// One lock per owner's account: held around anything that changes a room's owner for somebody else (a sale, a visit) and while the owner's account is
        /// loaded as they come into the game, so neither ever works on a copy the other has just replaced. Inside it, take the owner from the session again.
        /// </summary>
        public object RoomGate(string xuid)
        {
            lock (roomGates)
            {
                if (!roomGates.TryGetValue(xuid ?? "", out var g)) roomGates[xuid ?? ""] = g = new object();
                return g;
            }
        }

        /// <summary>Whether a newer save of this account was made or read since this object of it: the owner is signing in, between the login and the game.</summary>
        bool Behind(Account a) { lock (roomsGate) return rooms.Values.Any(r => string.Equals(r.Xuid, a.Xuid, StringComparison.OrdinalIgnoreCase) && r.Account.SaveNumber > a.SaveNumber); }

        public object RoomGate(Character owner) => RoomGate(AccountOf(owner)?.Xuid);

        /// <summary>
        /// A character's mag as it is now, for somebody else to read: a copy, so that reading it (which takes what MongoDB has into the character it is given)
        /// never undoes what the owner is doing at that moment, a synthesis begun or a feeding (added 2026-12-25). Nothing is written from it.
        /// </summary>
        public Character MagView(Character c)
        {
            var v = new Character { View = true, Xuid = c.Xuid, Slot = c.Slot, Name = c.Name, MagKey = c.MagKey, MagFolder = c.MagFolder, RoomId = c.RoomId, MagName = c.MagName, MagDue = c.MagDue,
                MagForm = c.MagForm, MagStats = c.MagStats.ToArray().ToList(), MagBoards = (string[])c.MagBoards.Clone(), MagBoardJobs = (string[])c.MagBoardJobs.Clone(), MagBoardPaid = (string[])c.MagBoardPaid.Clone(), MagBoardsUsed = (int[])c.MagBoardsUsed.Clone(),
                RoomGoods = (string[])(c.RoomGoods ?? new string[Character.RoomGoodSlots]).Clone() };
            MagStatusOf(v);
            return v;
        }

        /// <summary>The account object this character object is part of (null: not loaded through this storage).</summary>
        public Account AccountOf(Character c) => c != null && roomAccounts.TryGetValue(c, out var a) ? a : null;

        /// <summary>
        /// Saves a room's owner after somebody else changed them (a visit, a sale). Only their newest object is saved: the one their session has when they are
        /// online, else the copy the visitors share. False, and nothing written: this object isn't theirs any more (they came online, or were deleted).
        /// </summary>
        public bool SaveHost(Character owner)
        {
            var a = AccountOf(owner);
            if (a == null || a.InSlot(owner.Slot) != owner) return false;
            var live = LiveAccount(a.Xuid);
            if (live != null ? live != a : Behind(a) || AccountRemoval.DeletedAt(dataDir, a.Xuid) > a.SaveNumber) return false;
            Save(a, playing: live != null);
            return true;
        }

        /// <summary>Every room there is, as its owner is now.</summary>
        List<RoomKnown> RoomsKnown()
        {
            ReadRooms();
            lock (roomsGate) return rooms.Values.Select(r => new RoomKnown { Room = r.Room, Owner = r.Character, Played = r.Account.LastLogin }).ToList();
        }

        /// <summary>The room with this number for a list (its owner's name, looks and ad), without reading a save again; null when there is none any more.</summary>
        public RoomKnown RoomOfNumber(uint room) => RoomsKnown().FirstOrDefault(r => r.Room == room);

        /// <summary>
        /// The rooms a player's partner card leads to: the characters of the account whose character has the card's name (and race and sex, when several have
        /// the name), in slot order; every character has a room. Still several players with that name: the one who played last.
        /// </summary>
        public List<RoomKnown> RoomsOfCard(PartnerCard card)
        {
            if (card == null) return new List<RoomKnown>();
            ReadRooms();
            lock (roomsGate)
            {
                var named = rooms.Values.Where(r => string.Equals(r.Character.Name, card.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                var alike = named.Where(r => { var (race, sex) = Looks(r.Character); return race == card.Race && sex == card.Sex; }).ToList();
                var row = (alike.Count > 0 ? alike : named).OrderByDescending(r => r.Account.LastLogin).FirstOrDefault();
                return row == null ? new List<RoomKnown>()
                    : rooms.Values.Where(r => r.Xuid == row.Xuid).OrderBy(r => r.Slot).Take(4).Select(r => new RoomKnown { Room = r.Room, Owner = r.Character, Played = r.Account.LastLogin }).ToList();
            }
        }

        /// <summary>Race (0 Human, 1 Newman, 2 CAST, 3 Beast) and sex (0 M, 1 F), as the character's block has them; 0xFF, which the game leaves blank, without a block.</summary>
        public static (byte Race, byte Sex) Looks(Character c)
        {
            const int raceAt = 0x40, sexAt = 0x41;
            try { var b = Convert.FromBase64String(c.Block ?? ""); if (b.Length > sexAt) return (b[raceAt], b[sexAt]); } catch (FormatException) { }
            return (0xFF, 0xFF);
        }

        /// <summary>The shop's ad as the owner wrote it (C2S 1319).</summary>
        public static string AdOf(Character c)
        {
            try { return R.Utf16(AdBytes(c), 0, AdSize); } catch (FormatException) { return ""; }
        }

        const int AdSize = 0xF8;
        public static byte[] AdBytes(Character c)
        {
            var b = new byte[AdSize];
            if (!string.IsNullOrEmpty(c.MagText)) { var t = Convert.FromBase64String(c.MagText); Buffer.BlockCopy(t, 0, b, 0, Math.Min(t.Length, AdSize)); }
            return b;
        }

        public enum ShopSearch { Name = 0, Ad = 1, Item = 4, Recommended = 5 }

        /// <summary>
        /// The Vision phone's Search for a shop: shop rooms only (Character.RoomShop), online or not. Upper and lower case are the same. By name and by ad: the
        /// words anywhere in it, a shop with nothing for sale too. By item: the words anywhere in the name of something for sale. Recommended: shops with
        /// something for sale. Always the whole name first, then a name that starts with the words, then whoever played last first.
        /// </summary>
        public List<RoomKnown> FindShops(ShopSearch by, string words, Character asking)
        {
            words = (words ?? "").Trim();
            if (words.Length == 0 && by != ShopSearch.Recommended) return new List<RoomKnown>();
            bool Has(string text) => (text ?? "").IndexOf(words, StringComparison.OrdinalIgnoreCase) >= 0;
            var shops = RoomsKnown().Where(r => r.Owner.RoomShop);
            if (by == ShopSearch.Name) shops = shops.Where(r => Has(r.Owner.Name));
            else if (by == ShopSearch.Ad) shops = shops.Where(r => Has(AdOf(r.Owner)));
            else if (by == ShopSearch.Item) shops = shops.Where(r => ForSale(r.Owner).Any(Has));
            else shops = shops.Where(r => r.Owner != asking && ForSale(r.Owner).Any());
            return shops.OrderBy(r => by != ShopSearch.Name ? 0 : string.Equals(r.Owner.Name, words, StringComparison.OrdinalIgnoreCase) ? 0 : (r.Owner.Name ?? "").StartsWith(words, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                .ThenByDescending(r => r.Played).ToList();
        }

        /// <summary>The names of what a shop has for sale (RoomShops.cs), as the game shows them.</summary>
        IEnumerable<string> ForSale(Character owner)
        {
            var shop = ShopOf(owner);
            return Enumerable.Range(0, RoomShop.Places).Select(shop.At).Where(x => x != null && ShopKnows(x.Item)).Select(x => x.Item.Name).ToList();
        }

        public const int VisitsKept = 20;                                        // the game's own size of both lists (S2C 1320, 1321)
        static readonly TimeSpan SameVisit = TimeSpan.FromMinutes(60);

        /// <summary>
        /// Somebody is on the way into another's room (inside RoomGate(owner)). The owner's log: a new row at the top and one more visitor; the same visitor
        /// again within an hour is the same visit, their row moved up and not counted. The visitor's list: that room at the top, once. The owner's own visits,
        /// with any of their characters, don't count. True: a new visit.
        /// </summary>
        public bool Visited(Character owner, uint ownerRoom, Character visitor, uint visitorRoom)
        {
            if (owner == visitor || ownerRoom == visitorRoom) return false;
            var now = DateTime.UtcNow;
            visitor.RoomsVisited = new[] { new RoomVisit { When = now, Room = ownerRoom, Name = owner.Name } }.Concat((visitor.RoomsVisited ?? new List<RoomVisit>()).Where(v => v.Room != ownerRoom)).Take(VisitsKept).ToList();
            if (AccountOf(owner) is Account whose && whose == AccountOf(visitor)) return false;      // another character of the same player
            var log = owner.RoomVisitors ?? new List<RoomVisit>();
            var before = log.FirstOrDefault(v => v.Room == visitorRoom);
            bool again = before != null && now - before.When.ToUniversalTime() < SameVisit;
            if (!again) owner.RoomVisitorCount++;
            owner.RoomVisitors = new[] { new RoomVisit { When = now, Room = visitorRoom, Name = visitor.Name } }.Concat(log.Where(v => !again || v != before)).Take(VisitsKept).ToList();
            return !again;
        }

        static List<object> VisitDocs(List<RoomVisit> visits) =>
            (visits ?? new List<RoomVisit>()).Select(v => (object)new Dictionary<string, object> { { "when", v.When }, { "room", (long)v.Room }, { "name", v.Name } }).ToList();

        static List<RoomVisit> VisitsIn(Dictionary<string, object> d, string field) =>
            d.TryGetValue(field, out var v) && v is List<object> list
                ? list.OfType<Dictionary<string, object>>().Select(x => new RoomVisit { When = x.TryGetValue("when", out var t) && t is DateTime at ? at : DateTime.MinValue, Room = (uint)(long)Num(x, "room"), Name = Str(x, "name") }).ToList()
                : new List<RoomVisit>();
    }
}
