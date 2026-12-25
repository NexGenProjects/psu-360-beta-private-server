using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// Your Room's remodeling tickets (added 2026-12-25). Sega's own way, left unused in the beta: the partner machine's Redecorate (TMyRoomMenuReform 8237A8B8)
    /// lists the bag's tickets (code 0B02..), asks 'Do you want to use this remodeling ticket?' and sends C2S 130F kind 0x13 (82369EE0). The game's own offline
    /// server (823CA020) opens the shop for ticket 0x19 (adding 25 to the room's look), closes it for 0x1A, and answers S2C 130E kind 0x10 with the new look, to
    /// everyone in the room; the game then asks to go to that room again (C2S 1304, 82362D08), which loads its new map.
    /// Three tickets work here: the room upgrade (0x1B, one of Sega's empty places: the beta's room becomes the AOTI room, for good), and after it Sega's
    /// 'Open Shop' (0x19: the mag stands in the shop in front of the room and sells) and 'Close Shop' (0x1A). The room's maps: GameProtocolServer.RoomOf.
    /// </summary>
    public sealed partial class Lobby
    {
        /// <summary>The rooms of zones.json: the beta's with Sega's shop (xf_sn_cm0200_00), the AOTI room and the AOTI room with its shop (copies of cm0300 and cm0400 with an exit).</summary>
        public const string ShopRoomId = "my-room-shop", AotiRoomId = "my-room-aoti", AotiShopId = "my-room-aoti-shop";
        /// <summary>The map object row the invisible exit cube takes its trigger from (game patch cube-trigger-settings): a room map without it can't be left.</summary>
        public const int ExitRow = 0x5E6;
        /// <summary>After this many AOTI rooms that never finished loading, one after the other, a player gets the beta's own room maps.</summary>
        public const int RoomTries = 2;
        const uint NewRoomAsks = 0x1E;      // the last of the three questions a new TMyRoom sends (its constructor 82362FE8: 0x1A, 0x19, 0x1E)
        const ushort RemodelKind = 0x13;
        const uint RemodeledKind = 0x10, ShopStyle = 25;
        const uint OpenShopTicket = 0x0B0219, CloseShopTicket = 0x0B021A, UpgradeTicket = 0x0B021B;      // a ticket's code without its last byte
        const int RoomLookAt = 0x7C - 0x34;      // 1327 +0x7C: the room's look (TMyRoom +0x24), 25 and up with the shop

        /// <summary>West of this is the shop of a shop room; a room without one has only its doorway up to x -140 there.</summary>
        const float ShopSide = -135;

        static bool IsShopRoom(Zones.Map m) => m.Id == ShopRoomId || m.Id == AotiShopId;
        static bool IsAotiRoom(Zones.Map m) => m.Id == AotiRoomId || m.Id == AotiShopId;

        /// <summary>Whose room this is to a player in it.</summary>
        static Character OwnerFor(Session s) => s.RoomOwner ?? s.Character;

        /// <summary>The room itself (S2C 1327): its owner's name, mag and goods. A visitor's says whose it is, so the game doesn't take it for their own (823616F8).</summary>
        void SendRoom(Session s)
        {
            var owner = OwnerFor(s);
            var block = RoomBlock(owner, s.RoomOwner == null);
            W.U32(block, RoomLookAt, owner.RoomShop ? ShopStyle : 0);
            s.Conn.Send(RoomData.Build(s.Lid, s.Gid, s.RoomOwner == null ? s.Gid : RoomGid(owner), block));
        }

        /// <summary>The number a room goes by to everyone but its owner: the character's own (GameProtocolServer.RoomNumber), kept clear of player numbers.</summary>
        internal static uint RoomGid(Character owner) => Storage.RoomGidOf(owner.RoomId);

        /// <summary>A player's game starts to load an AOTI room: noted (and saved with the entry), so a game that can't load it isn't sent there for ever.</summary>
        void RoomLoading(Session s)
        {
            if (map.Kind != "room") return;
            if (IsAotiRoom(map)) s.Character.RoomLoads++;
            else if (s.Character.RoomLoads == RoomTries && OwnerFor(s).RoomAoti)
            {
                s.Character.RoomLoads++;      // said once
                s.Notice = "Your game didn't finish loading the AOTI room twice, so the beta's room is shown. Say /aotiroom to try it again.";
                Log.Warn(s.Character.Name + "'s game didn't finish loading the AOTI room " + RoomTries + " times: they get the beta's room maps");
            }
        }

        /// <summary>The room has loaded (C2S 1328).</summary>
        public void RoomLoaded(Session s)
        {
            if (!IsAotiRoom(map) || s.Character == null || s.Character.RoomLoads == 0) return;
            s.Character.RoomLoads = 0;
            storage.Save(s.Account);
        }

        /// <summary>A text cut at its spaces into lines the chat takes whole (Say cuts at 80 letters).</summary>
        public static IEnumerable<string> InLines(string text)
        {
            const int Most = 80;
            while (text.Length > Most)
            {
                int at = text.LastIndexOf(' ', Most);
                if (at <= 0) at = Most;
                yield return text.Substring(0, at);
                text = text.Substring(at).TrimStart();
            }
            yield return text;
        }

        /// <summary>
        /// A remodeling ticket used (C2S 130F kind 0x13: +0x38 its number, +0x44 its bag id). Refused, nothing is used up and the player is told once their room
        /// has loaded again: the game waits for a room either way.
        /// </summary>
        void Remodel(Session s, byte[] p)
        {
            var c = s.Character;
            uint id = StoreItem.ItemId(p);
            var item = c.Items.FirstOrDefault(i => (uint)i.Id == id);
            uint ticket = item == null ? 0 : (uint)item.Code >> 8;
            string why = item == null ? "That ticket isn't in the server's bag."
                : ticket == UpgradeTicket ? (c.RoomAoti ? "Your room already is the AOTI room. The ticket is still yours." : !GameProtocolServer.HasAotiRooms ? "This server doesn't have the AOTI room's maps. The ticket is still yours." : null)
                : ticket == OpenShopTicket ? (!c.RoomAoti ? "A shop needs the AOTI room: use a Room Upgrade Ticket first. The ticket is still yours." : c.RoomShop ? "Your shop is already open." : null)
                : ticket == CloseShopTicket ? (!c.RoomShop ? "Your shop isn't open. The ticket is still yours." : null)
                : "That ticket doesn't change a room here. It is still yours.";
            if (why == null)
            {
                if (item.Count > 1) item.Count--; else c.Items.Remove(item);
                if (ticket == UpgradeTicket) { c.RoomAoti = true; c.RoomLoads = 0; }
                else c.RoomShop = ticket == OpenShopTicket;
                storage.Save(s.Account);
                Log.Info(c.Name + " used " + item.Name + ": " + (ticket == UpgradeTicket ? "their room is the AOTI room now, for good" : c.RoomShop ? "their shop is open" : "their shop is closed"));
                Melty.Pass(ticket == UpgradeTicket ? "room-upgraded" : c.RoomShop ? "room-shop-opened" : "room-shop-closed");
            }
            else
            {
                s.Notice = why;
                Log.Info(c.Name + " can't use " + (item?.Name ?? "item " + id.ToString("X8")) + ": " + why);
            }
            List<Session> here;
            lock (gate) here = why == null ? players.ToList() : new List<Session>();
            if (!here.Contains(s)) here.Add(s);
            foreach (var o in here) o.Conn.Send(RoomActReply.Build(o.Lid, o.Gid, RemodeledKind, 0, c.RoomShop ? ShopStyle : 0));
        }
    }
}
