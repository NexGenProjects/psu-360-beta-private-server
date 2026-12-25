using System;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// The Vision phone of Your Room (added 2026-12-24: 'now in front of me is the visiphone you should notice it in the full game'). The game has the whole
    /// menu (TMyRoomMenuTerminal 82381380); the room's zone file puts the phone on the desk (lobby_objects.json my-room-vision-phone) and this answers what
    /// its windows ask: the news of sheets/vision_phone.json, and empty lists for visits and shops, which this server doesn't have. Every question is answered.
    /// </summary>
    public sealed partial class Lobby
    {
        const int NewsRow = 0x84, NewsSender = 0x20, NewsYear = 0x60, NewsMonth = 0x62, NewsDay = 0x63, RoomRow = 0x48, PhoneNameBytes = 0x40, VisitorLog = 4;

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

        /// <summary>View visitor log or Recently visited rooms opens (C2S 130D kind 13): nobody can visit a room on this server yet, so nothing is listed and the game says so.</summary>
        void PhoneLog(Session s, uint which)
        {
            s.Conn.Send(which == VisitorLog ? PhoneVisitors.Build(s.Lid, s.Gid, 0, new byte[PhoneVisitors.RowsSize]) : PhoneVisited.Build(s.Lid, s.Gid, 0, new byte[PhoneVisited.RowsSize]));
        }

        /// <summary>Search for a shop (C2S 1313): no player shop is open on this server, so none is found (S2C 1314 with the same kind).</summary>
        public void PhoneSearched(Session s, byte[] p)
        {
            s.Conn.Send(PhoneFound.Build(s.Lid, s.Gid, PhoneSearch.Kind(p), 0, new byte[PhoneFound.ShopsSize]));
            Log.Info((s.Character?.Name ?? s.Conn.Name) + " searched for a shop on the Vision phone (kind " + PhoneSearch.Kind(p) + ", \"" + PhoneSearch.Text(p) + "\"): none is open");
        }

        /// <summary>Go to room, a partner card picked (C2S 0234): whose room it is, one name (S2C 0235). The game then asks 'Moving to ...'s room. Is this okay?'.</summary>
        public void PhoneRoomsAsked(Session s, uint gid)
        {
            var rows = new byte[PhoneRooms.RoomsSize];
            if (s.Character != null)
            {
                var cards = storage.PartnerCardsOf(s.Character).Take(MaxCards).ToList();
                var card = cards.Where((x, i) => CardGid(s, x, i) == gid).FirstOrDefault();
                W.Utf16(rows, 0, card?.Name ?? "", PhoneNameBytes);
            }
            s.Conn.Send(PhoneRooms.Build(s.Lid, s.Gid, gid, rows));
        }

        /// <summary>The player says yes (C2S 1304): no other room can be entered on this server yet; the game says 'You cannot enter this room at this time.' (S2C 1326).</summary>
        public void PhoneGoAsked(Session s, uint gid)
        {
            const byte Closed = 1;      // anything but 4, which asks for the room lock's number
            s.Conn.Send(PhoneGoReply.Build(s.Lid, s.Gid, Closed));
            Log.Info((s.Character?.Name ?? s.Conn.Name) + " asked for the room of " + gid.ToString("X") + " on the Vision phone: rooms can't be visited yet");
        }

        /// <summary>The id a partner card goes by in its owner's game: the mag's, the story person's, or one by its place in the list.</summary>
        static uint CardGid(Session owner, Storage.PartnerCard card, int place) => card.Kind == "mag" ? MagCardGid(owner) : card.Kind == "story" ? StoryCardGid(card.Npc) : MagActs.CardGidBase | (uint)((owner.Gid + 1 + place) & 0xFFFFFF);
    }
}
