using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// The Vision phone of Your Room (added 2026-12-24: 'now in front of me is the visiphone you should notice it in the full game'). The game has the whole
    /// menu (TMyRoomMenuTerminal 82381380); the room's zone file puts the phone on the desk (lobby_objects.json my-room-vision-phone) and this answers what
    /// its windows ask: the news of sheets/vision_phone.json, the shops searched for, the rooms and visitors there were (added 2026-12-25). Every question is answered;
    /// going to a room is in LobbyVisits.cs.
    /// </summary>
    public sealed partial class Lobby
    {
        const int NewsRow = 0x84, NewsSender = 0x20, NewsYear = 0x60, NewsMonth = 0x62, NewsDay = 0x63, RoomRow = 0x48, PhoneNameBytes = 0x40, VisitorLog = 4, VisitorRow = 0x50, ShopRow = 0x148, ShopAd = 0x50;

        /// <summary>View information opens (C2S 130D kind 19): the news, in the sheet's order (S2C 1316, as the game's own offline server builds it, 823CD2A0).</summary>
        void PhoneNews(Session s)
        {
            var news = VisionPhoneSheet.News.Take(PhoneNewsList.NewsSize / NewsRow).ToList();
            var rows = new byte[PhoneNewsList.NewsSize];
            for (int i = 0; i < news.Count; i++)
            {
                int at = i * NewsRow;
                W.Utf16(rows, at, news[i].Title, NewsSender);
                W.Utf16(rows, at + NewsSender, news[i].Sender, NewsYear - NewsSender);
                W.U16(rows, at + NewsYear, (ushort)news[i].Year);
                rows[at + NewsMonth] = (byte)news[i].Month;
                rows[at + NewsDay] = (byte)news[i].Day;
            }
            s.Conn.Send(PhoneNewsList.Build(s.Lid, s.Gid, 1, (ushort)news.Count, rows));
            Log.Info(s.Character.Name + " reads the Vision phone's news (" + news.Count + ")");
        }

        /// <summary>One of the news picked (C2S 130D kind 20): its text (S2C 1317). A number there is none of still gets an answer, or the window would wait.</summary>
        void PhoneNewsRead(Session s, uint which)
        {
            var text = new byte[PhoneNewsText.TextSize];
            if (which < VisionPhoneSheet.News.Length) W.Utf16(text, 0, VisionPhoneSheet.News[which].Text, text.Length);
            s.Conn.Send(PhoneNewsText.Build(s.Lid, s.Gid, text));
        }

        /// <summary>
        /// View visitor log (C2S 130D kind 13, +0x38 4: S2C 1320) or Recently visited rooms (+0x38 3: S2C 1321) opens: the character's own lists (RoomVisits.cs),
        /// newest first. The game shows a visit's month as the number it gets plus one (822D01C8), so January goes as 0; the time is the server's PC's. A room
        /// nobody has any more (its character was deleted) isn't listed among the visited ones (added 2026-12-25).
        /// </summary>
        void PhoneLog(Session s, uint which)
        {
            if (which == VisitorLog)
            {
                var came = (s.Character.RoomVisitors ?? new List<RoomVisit>()).Take(PhoneVisitors.RowsSize / VisitorRow).ToList();
                var log = new byte[PhoneVisitors.RowsSize];
                for (int i = 0; i < came.Count; i++)
                {
                    int at = i * VisitorRow;
                    var when = came[i].When.ToLocalTime();
                    W.U16(log, at, (ushort)when.Year);
                    log[at + 2] = (byte)(when.Month - 1);
                    log[at + 3] = (byte)when.Day;
                    log[at + 4] = (byte)when.Hour;
                    log[at + 5] = (byte)when.Minute;
                    W.U32(log, at + 8, came[i].Room);
                    W.Utf16(log, at + 0x10, came[i].Name, PhoneNameBytes);
                }
                s.Conn.Send(PhoneVisitors.Build(s.Lid, s.Gid, (uint)came.Count, log));
                Log.Info(s.Character.Name + " reads their visitor log (" + came.Count + " of " + s.Character.RoomVisitorCount + " visits)");
                return;
            }
            var been = (s.Character.RoomsVisited ?? new List<RoomVisit>()).Select(v => storage.RoomOfNumber(v.Room)).Where(r => r != null).Take(PhoneVisited.RowsSize / ShopRow).ToList();
            var rows = new byte[PhoneVisited.RowsSize];
            for (int i = 0; i < been.Count; i++)
            {
                int at = i * ShopRow;
                var (race, sex) = Storage.Looks(been[i].Owner);
                W.U32(rows, at + 8, NumberFor(s, been[i]));
                rows[at + 0xD] = race;
                rows[at + 0xE] = sex;
                W.Utf16(rows, at + 0x10, been[i].Owner.Name, PhoneNameBytes);
                W.Bytes(rows, at + ShopAd, Storage.AdBytes(been[i].Owner), 0xF8);
            }
            s.Conn.Send(PhoneVisited.Build(s.Lid, s.Gid, (uint)been.Count, rows));
            Log.Info(s.Character.Name + " looks at the rooms they visited (" + been.Count + ")");
        }

        /// <summary>
        /// Search for a shop (C2S 1313): by name (kind 0), by ad (1), by item (4), recommended (5): Storage.FindShops says which are found and in what order. The
        /// answer (S2C 1314) has at most 30: the owner's name, race and sex (822D07D8 shows them), the room's number and the ad (added 2026-12-25).
        /// </summary>
        public void PhoneSearched(Session s, byte[] p)
        {
            if (s.Character == null) return;
            ushort kind = PhoneSearch.Kind(p);
            string words = kind == (ushort)Storage.ShopSearch.Recommended ? "" : PhoneSearch.Text(p);      // recommended comes with whatever was typed last
            var found = Enum.IsDefined(typeof(Storage.ShopSearch), (int)kind) ? storage.FindShops((Storage.ShopSearch)kind, words, s.Character) : new List<Storage.RoomKnown>();
            var shops = new byte[PhoneFound.ShopsSize];
            int count = Math.Min(found.Count, shops.Length / ShopRow);
            for (int i = 0; i < count; i++)
            {
                int at = i * ShopRow;
                var (race, sex) = Storage.Looks(found[i].Owner);
                W.Utf16(shops, at, found[i].Owner.Name, PhoneNameBytes);
                shops[at + 0x40] = race;
                shops[at + 0x41] = sex;
                W.U32(shops, at + 0x48, NumberFor(s, found[i]));
                W.Bytes(shops, at + ShopAd, Storage.AdBytes(found[i].Owner), 0xF8);
            }
            s.Conn.Send(PhoneFound.Build(s.Lid, s.Gid, kind, (uint)count, shops));
            Log.Info(s.Character.Name + " searched for a shop on the Vision phone (kind " + kind + ", \"" + words + "\"): " + found.Count + " found" + (count < found.Count ? ", the first " + count + " shown" : ""));
            if (count > 0) Melty.Pass("shop-found");
        }

        /// <summary>
        /// Go to room, a partner card picked (C2S 0234): whose rooms it leads to (S2C 0235), the characters of that player, up to 4, without gaps: the game asks
        /// which one when there are several, and sends the row's place as the slot of its 1304. A card without a room (the mag's, a story person's) gets its own
        /// name, and is refused when the player goes (added 2026-12-24, 2026-12-25).
        /// </summary>
        public void PhoneRoomsAsked(Session s, uint gid)
        {
            var rows = new byte[PhoneRooms.RoomsSize];
            var card = CardOf(s, gid);
            var names = card == null ? new List<string>() : storage.RoomsOfCard(IsPlayerCard(card) ? card : null).Select(r => r.Owner.Name).ToList();
            if (names.Count == 0 && card != null) names.Add(card.Name);
            for (int i = 0; i < names.Count && (i + 1) * RoomRow <= rows.Length; i++) W.Utf16(rows, i * RoomRow, names[i], PhoneNameBytes);
            s.Conn.Send(PhoneRooms.Build(s.Lid, s.Gid, gid, rows));
        }

        /// <summary>The partner card with this id in the player's list; null: not one of theirs.</summary>
        Storage.PartnerCard CardOf(Session s, uint gid) => s.Character == null ? null : storage.PartnerCardsOf(s.Character).Take(MaxCards).Where((x, i) => CardGid(s, x, i) == gid).FirstOrDefault();

        static bool IsPlayerCard(Storage.PartnerCard card) => card.Kind != "mag" && card.Kind != "story";

        /// <summary>The id a partner card goes by in its owner's game: the mag's, the story person's, or one by its place in the list.</summary>
        static uint CardGid(Session owner, Storage.PartnerCard card, int place) => card.Kind == "mag" ? MagCardGid(owner) : card.Kind == "story" ? StoryCardGid(card.Npc) : MagActs.CardGidBase | (uint)((owner.Gid + 1 + place) & 0xFFFFFF);
    }
}
