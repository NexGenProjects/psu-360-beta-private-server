using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>A party of up to six. The first member is the leader; a member's slot is their place in the list.</summary>
    public sealed class Party
    {
        public const int MaxMembers = 6;
        public const byte AnswerBusy = 2;       // 100C code: the game shows text 400
        public const byte AnswerYes = 1;        // C2S 100C +0x3C: Yes (82279190) writes 1, No (82279248) 2
        public const byte AnswerDeclined = 0;   // any other code: text 0x191
        public readonly List<Session> Members = new List<Session>();
        public readonly string Id = "party-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
        public readonly DateTime Formed = DateTime.UtcNow;
        readonly object gate = new object();

        /// <summary>Set by the game server: keeps the database's record of a party (Parties) up to date. Called on every join, leave and move.</summary>
        public static Action<Party> Changed = p => { };

        /// <summary>The database record: who leads, who is in it (slot order) and where each one is.</summary>
        public Dictionary<string, object> Document(string state)
        {
            var members = All();
            return new Dictionary<string, object> {
                { "_id", Id }, { "state", state }, { "formed", Formed }, { "updated", DateTime.UtcNow },
                { "leader", members.FirstOrDefault()?.Character?.Name ?? "" }, { "size", members.Count },
                { "members", members.Select((m, i) => (object)new Dictionary<string, object> {
                    { "slot", i }, { "name", m.Character?.Name ?? "" }, { "xuid", m.Xuid }, { "level", m.Character?.Level ?? 1 },
                    { "place", m.Place?.Name ?? "" }, { "inMission", m.Mission != null } }).ToList() },
                { "mags", MagOwners(members).Select((m, i) => (object)new Dictionary<string, object> { { "slot", members.Count + i }, { "name", Lobby.MagNameOf(m) }, { "owner", m.Character?.Name ?? "" } }).ToList() },
                { "history", HistorySoFar() } };
        }

        public Session Leader { get { lock (gate) return Members.FirstOrDefault(); } }
        public int Count { get { lock (gate) return Members.Count; } }
        public List<Session> All() { lock (gate) return Members.ToList(); }
        public int SlotOf(Session s) { lock (gate) return Members.IndexOf(s); }

        public bool Add(Session s)
        {
            lock (gate)
            {
                if (Members.Count >= MaxMembers || Members.Contains(s)) return false;
                Members.Add(s);
                History.Add(Event(s, "joined"));
                return true;
            }
        }

        public void Remove(Session s) { lock (gate) if (Members.Remove(s)) History.Add(Event(s, "left")); }

        readonly List<object> History = new List<object>();        // who joined and left, and when: the record keeps it after the party ends
        List<object> HistorySoFar() { lock (gate) return History.ToList(); }
        static object Event(Session s, string what) { return new Dictionary<string, object> { { "name", s.Character?.Name ?? "" }, { "xuid", s.Xuid }, { "event", what }, { "at", DateTime.UtcNow } }; }

        /// <summary>The members whose mag is in the party, in slot order: their mags take the slots after the players' (mag_evolution.json party).</summary>
        public static List<Session> MagOwners(List<Session> members) => members.Where(m => m.MagInParty && m.Character != null && Storage.MagFights(m.Character)).ToList();

        /// <summary>How many slots a party takes: its players and their mags.</summary>
        public static int Size(List<Session> members) => members.Count + MagOwners(members).Count + members.Sum(m => m.Partners.Count);      // and the story partners they invited (added 2026-12-24)

        /// <summary>The members a player's game should be told about: their party, or themselves alone.</summary>
        public static List<Session> Of(Session s) { return s.Party != null && s.Party.Count > 1 ? s.Party.All() : new List<Session> { s }; }

        /// <summary>1005 then 1006 12 to every member: the whole list again, with each one's own slot.</summary>
        public static void SendAll(List<Session> members)
        {
            var tail = Lobby.PartyTail(members);
            foreach (var m in members)
            {
                int slot = members.IndexOf(m);
                m.Conn.Send(PartyEvent.Build(m.Gid, 5, 0));
                m.Conn.Send(PartyInfo.Build(m.Gid, (byte)slot, 0, tail));
                m.Conn.Send(PartyEvent.Build(m.Gid, 12, (byte)slot));
                m.PartySent = true;
            }
            foreach (var m in members)                 // 1005 cleared every slot's place
                foreach (var who in members) Lobby.SendPlace(m, who);
        }
    }
}
