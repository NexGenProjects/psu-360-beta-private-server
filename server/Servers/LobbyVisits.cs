using System;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// Visiting another player's room (added 2026-12-25). Every list of the Vision phone, a shop found, a partner card, a room visited, a visitor in the log,
    /// sends C2S 1304 with the room's number; RoomHost says whose it is and whether the player may go in, GameProtocolServer.Travel takes them there
    /// (Session.RoomOwner). The room may be anyone's, in the game or not (Storage.RoomHostOf). The room lock is Sega's own window (TMyRoomMenuRock 8237B648).
    /// </summary>
    public sealed partial class Lobby
    {
        /// <summary>Character.Spots: where the player stands in somebody else's room, kept apart from the spot in their own, which can be the same map.</summary>
        const string VisitSpot = "visit";
        const byte RoomClosed = 1, RoomAsksNumber = 4;      // S2C 1326: 4 asks for the lock's number, anything else 'You cannot enter this room at this time.', or 'Password incorrect.' once a number was typed
        const uint LockSetKind = 0x17;                      // S2C 130E: +0x38 not 0 = a lock is set, which lets the window's 'Unlock room' be picked (82362A98)
        const byte LockAsk = 0, LockSet = 1, LockOff = 2;   // C2S 0237 +0x2C (8236A170, 8236A0D8, 8236A130)
        const int WrongNumbers = 5, WrongRestSeconds = 60;      // that many wrong numbers at one room, then its door stays shut to that player for a minute (added 2026-12-25)
        static readonly System.Collections.Generic.Dictionary<string, (int Wrong, DateTime Until)> lockTries = new System.Collections.Generic.Dictionary<string, (int, DateTime)>();
        const int LockNumbers = 10000, LockReplySize = 0x30, LockReplyAt = 0x2C;

        /// <summary>The number a room has in a player's lists: their own room goes by their own number, as in 1327, so the game knows it (82369848, 82383868).</summary>
        static uint NumberFor(Session s, Storage.RoomKnown room) => room.Owner == s.Character ? s.Gid : room.Room;

        /// <summary>
        /// Whose room a 1304 asks for, when the player may go in (their own character: it is their own room); else null, and the game was told (S2C 1326).
        /// The way in is noted in both players' lists, and an owner who isn't in the game is saved at once.
        /// </summary>
        public Character RoomHost(Session s, uint gid, byte slot, ushort number)
        {
            string why = null;
            byte status = RoomClosed;
            Character owner = null;
            uint room = gid;
            if (s.Character == null) why = "they have no character";
            else if (CardOf(s, gid) is Storage.PartnerCard card)
            {
                var theirs = storage.RoomsOfCard(IsPlayerCard(card) ? card : null);
                if (slot < theirs.Count) room = theirs[slot].Room; else why = card.Name + "'s card leads to no room";
            }
            if (why == null)
            {
                string xuid = storage.RoomHostOf(room).Xuid;
                if (xuid == null) why = "nobody has it";
                else lock (storage.RoomGate(xuid))
                {
                    owner = storage.RoomHostOf(room).Owner;      // again inside the lock: they may have come into the game just now
                    bool inside = s.RoomOwner != null && RoomGid(s.RoomOwner) == room;      // the owner changed the room and every game in it comes again (130E kind 0x10)
                    if (owner == null) why = "nobody has it";
                    else if (owner != s.Character && !inside)
                    {
                        if (owner.RoomLock >= 0 && LockRests(s, room)) { why = owner.Name + "'s room is locked and they tried too many numbers"; owner = null; }
                        else if (owner.RoomLock >= 0 && number != owner.RoomLock + 1) { why = owner.Name + "'s room is locked" + (number == 0 ? "" : " and the number is wrong"); status = RoomAsksNumber; if (number != 0) WrongNumber(s, room); owner = null; }
                        else
                        {
                            bool newVisit = storage.Visited(owner, room, s.Character, RoomGid(s.Character));
                            if (storage.LiveAccount(xuid) == null) storage.SaveHost(owner);      // online: their own next save has it
                            Log.Info(s.Character.Name + " goes to " + owner.Name + "'s room" + (newVisit ? ", visit " + owner.RoomVisitorCount : " again") + (storage.LiveAccount(xuid) == null ? " (the owner isn't in the game)" : ""));
                            Melty.Pass("room-visited");
                        }
                    }
                }
            }
            if (why == null) return owner;
            s.Conn.Send(PhoneGoReply.Build(s.Lid, s.Gid, status));
            Log.Info((s.Character?.Name ?? s.Conn.Name) + " can't go to room " + gid.ToString("X") + ": " + why);
            return null;
        }

        static bool LockRests(Session s, uint room)
        {
            lock (lockTries) return lockTries.TryGetValue(s.Xuid + " " + room, out var t) && t.Wrong >= WrongNumbers && DateTime.UtcNow < t.Until;
        }

        static void WrongNumber(Session s, uint room)
        {
            var now = DateTime.UtcNow;
            lock (lockTries)
            {
                foreach (var old in lockTries.Where(x => x.Value.Until < now).Select(x => x.Key).ToList()) lockTries.Remove(old);
                lockTries.TryGetValue(s.Xuid + " " + room, out var t);
                lockTries[s.Xuid + " " + room] = (t.Wrong + 1, now.AddSeconds(WrongRestSeconds));
            }
        }

        /// <summary>The key of Character.Spots for where this player stands in a place (Enter and Leave).</summary>
        internal static string SpotKey(Session s, Zones.Map map) => map.Kind == "room" && s.RoomOwner != null ? VisitSpot : map.Id;

        /// <summary>
        /// A trip to a room or out of one, after the old place was left and before the new one is entered; was: whose room they were in (null: their own, or
        /// no room). Into somebody's room: just inside its street door. The same room again (its owner bought the shop, or a fresh bag): where they stood, as both maps
        /// hold the room at the same place. Home: where they last stood in their own room, never where they stood in the other one.
        /// </summary>
        internal static void ArriveInRoom(Session s, Zones.Map to, Character was)
        {
            var c = s.Character;
            if (to.Kind != "room" || s.RoomOwner == null && was == null) return;
            c.Map = "";      // two rooms can be the same map: Enter looks the spot up instead of keeping the player where they are
            if (s.RoomOwner == null) return;
            if (was != null && RoomGid(was) == RoomGid(s.RoomOwner) && (IsShopRoom(to) || !c.Spots.TryGetValue(VisitSpot, out var stood) || stood.X > ShopSide)) return;      // the shop closed around a visitor: inside the door again
            c.Spots[VisitSpot] = IsShopRoom(to) ? new Spot { X = -203, Y = 0, Z = 92, Dir = 180 }       // the shop's street door is south, at z 113 (objects.json cube-room-shop-exit, whose reach is 10)
                : new Spot { X = -116, Y = 0, Z = 20, Dir = 90 };                                            // the plain room's is west, at x -140 (cube-room-exit)
        }

        /// <summary>An owner came into the game and their account was read again (GameAuth, inside Storage.RoomGate): everyone in their rooms gets the new Character as its owner.</summary>
        internal static void OwnerCameIn(Storage storage, Account account)
        {
            foreach (var o in Online())
            {
                var was = o.RoomOwner;
                if (was == null || !string.Equals(storage.AccountOf(was)?.Xuid, account.Xuid, StringComparison.OrdinalIgnoreCase)) continue;
                var now = account.InSlot(was.Slot);
                if (now != null && now != was) o.RoomOwner = now;
            }
        }

        /// <summary>
        /// The room lock's window (C2S 0237, setter kind 6): as it opens it waits for the number set (S2C 0238 +0x2C: the number + 1, 0 none; 8220B7F0 -> 8237B578),
        /// then Lock room sends the new number + 1 (+0x30) and Unlock room takes it off; the game says 'Room lock set.' or 'Room unlocked.' itself. Saved with the character.
        /// </summary>
        public void RoomLockAsked(Session s, byte[] p)
        {
            var c = s.Character;
            if (c == null || map.Kind != "room" || s.RoomOwner != null) return;
            byte what = RoomLock.What(p);
            int number = RoomLock.Number(p) - 1;
            if (what == LockSet && number >= 0 && number < LockNumbers || what == LockOff)
            {
                c.RoomLock = what == LockSet ? number : -1;
                storage.Save(s.Account);
                Log.Info(c.Name + (what == LockSet ? " locked their room" : " unlocked their room"));
                Melty.Pass("room-lock");
            }
            s.Conn.Send(RoomActReply.Build(s.Lid, s.Gid, LockSetKind, 0, c.RoomLock >= 0 ? 1u : 0));
            if (what != LockAsk) return;
            var reply = W.New(LockReplySize, 2, 0x38, 3);
            W.U16(reply, 8, s.Lid);
            W.U32Be(reply, 0x1C, 0x11300);
            W.U32(reply, 0x20, s.Gid);
            W.U16(reply, LockReplyAt, (ushort)(c.RoomLock + 1));
            s.Conn.Send(reply);
        }
    }
}
