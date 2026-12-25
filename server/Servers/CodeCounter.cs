using System.Collections.Generic;
using System.Linq;
using PsuServer.Data;
using PsuServer.Generated;
using PsuServer.Net;

namespace PsuServer.Servers
{
    /// <summary>
    /// The Code counter behind Clad 6's console (sheets/infinity_discs.json, added 2026-12-25). The PSP's own window (code register, disc register, merge) isn't in this
    /// game, so it is a counter of the game's: its first window has the discs in the bag and the missions that are open, a line picked there hands the disc in.
    /// The user's rule: a disc handed in by any member opens its mission for the whole party. It is saved with the account of who handed it in; the others have it
    /// for as long as they are together. A list is put together when it is asked for and a mission started when it is still in it, so joining, leaving, another
    /// leader or a lost connection need no message of their own; a mission under way goes on whoever leaves.
    /// </summary>
    public sealed partial class GameProtocolServer
    {
        const int DiscLine = 7360000, OpenLine = 7360500, AboutLine = 7360999;      // the lines' numbers, where missions have their quests

        static List<int> DiscsOf(Session s)
        {
            var a = s.Account;
            if (a?.DiscCodes == null) return new List<int>();
            lock (a.DiscCodes) return a.DiscCodes.ToList();
        }

        /// <summary>The mission counter's list with what the party's discs open.</summary>
        static List<Counters.Mission> WithDiscs(Session s, List<Counters.Mission> missions)
        {
            if (InfinityDiscRows.On && s.Counter?.Number == InfinityDiscRows.AtCounter) missions.AddRange(InfinityDiscs.Opened(Party.Of(s).SelectMany(DiscsOf), missions));
            return missions;
        }

        /// <summary>The mission picked: two lines may have one quest, the mission itself and the one a disc opened; the menu that is open says which.</summary>
        Counters.Mission Picked(Session s, uint quest)
        {
            var same = MissionsAt(s).Where(x => (uint)x.Quest == quest).ToList();
            bool discs = InfinityDiscRows.On && s.CounterMenu == InfinityDiscRows.Menu;
            return InfinityDiscs.Played(same.FirstOrDefault(m => InfinityDiscs.IsOpened(m.Group) == discs) ?? same.FirstOrDefault());
        }

        static List<BagItem> DiscsInBag(Session s) => s.Character.Items.Where(i => InfinityDiscs.NumberIn(i) >= 0).Take(OpenLine - DiscLine).ToList();

        List<Counters.Mission> CodeMissions(Session s)
        {
            var list = new List<Counters.Mission>();
            void Line(string group, string title, string orders, string more, int number, int level = 0) => list.Add(new Counters.Mission { Id = "code-" + number, City = s.Counter.City, Group = group, Rank = "C",
                Title = title, Location = "Code Counter", Orders = orders, ClearText = more, Counter = s.Counter.Number, Order = list.Count, Quest = number, RequiredLevel = level, EnemyLevel = -1, Difficulty = 1, PartyMin = 1, PartyMax = 6 });
            var mine = DiscsOf(s);
            var bag = DiscsInBag(s);
            for (int i = 0; i < bag.Count; i++)
            {
                var boss = InfinityDiscs.BossOf(InfinityDiscs.NumberIn(bag[i]));
                Line("Hand in a Mission Disc", "Disc: " + boss.Name, "Hands this disc in. It opens a mission with " + boss.Name + " for you and your party.",
                    mine.Any(n => InfinityDiscs.BossOf(n)?.Number == boss.Number) ? "You have one like it already." : "The disc is used up.", DiscLine + i);
            }
            if (bag.Count == 0) Line("Hand in a Mission Disc", "No Mission Discs", "You carry no Mission Discs.", "", DiscLine, 9999);       // greyed
            int at = OpenLine;
            foreach (var who in Party.Of(s))
                foreach (var boss in DiscsOf(who).Select(InfinityDiscs.BossOf).Where(b => b?.Mission != null).GroupBy(b => b.Number).Select(g => g.First()).OrderBy(b => b.Number))
                    if (at < AboutLine) Line("Missions open now", InfinityDiscs.TitleOf(boss), "Waits at the Mission Counter in front of you, under Infinity Missions.", who == s ? "From your own disc." : "From " + who.Character?.Name + "'s disc, while you are in one party.", at++);
            Line("About Mission Discs", "About Mission Discs", "A disc opens a mission in the Mission Counter's Infinity Missions, for your whole party.", "It stays with whoever handed it in.", AboutLine);
            return list;
        }

        /// <summary>A line picked at the Code counter. As at the Type Counter the game hears 'not met' and stays open; the chat says what happened.</summary>
        void CodePicked(Session s, uint line)
        {
            s.Conn.Send(MissionStartReply.Build(s.Lid, s.Gid, MissionNotMet));
            if (line >= OpenLine)
            {
                Lobby.Say(s, line == AboutLine ? "Hand a disc in here. Its mission is then open for your whole party," : "It waits at the Mission Counter, under Infinity Missions.");
                if (line == AboutLine) Lobby.Say(s, "at the Mission Counter under Infinity Missions, whenever you are with them.");
                return;
            }
            var bag = DiscsInBag(s);
            int at = (int)line - DiscLine;
            if (at < 0 || at >= bag.Count) { Lobby.Say(s, "That disc isn't in your bag any more. Open the counter again."); return; }
            var item = bag[at];
            int number = InfinityDiscs.NumberIn(item);
            var boss = InfinityDiscs.BossOf(number);
            var codes = s.Account.DiscCodes ?? (s.Account.DiscCodes = new List<int>());
            lock (codes)
            {
                if (codes.Contains(number) || codes.Count >= InfinityDiscRows.Most)        // as the PSP: the same code twice, or no room, and the disc stays (0887A5A8)
                {
                    Lobby.Say(s, codes.Contains(number) ? "You have handed in this very disc before. You keep it." : "You can't keep more than " + InfinityDiscRows.Most + " mission codes. You keep the disc.");
                    return;
                }
                codes.Add(number);
            }
            uint id = (uint)item.Id;
            if (item.Count > 1) { item.Count--; item.Disc = 0; } else s.Character.Items.Remove(item);
            storage.Save(s.Account);
            Lobby.TakeOffBag(s, id, 1);
            Log.Info(s.Character.Name + " handed in Mission Disc " + number + ": " + InfinityDiscs.TitleOf(boss) + " (" + boss.Mission + ") is open for a party of " + Party.Of(s).Count);
            Lobby.Say(s, "Mission open: " + InfinityDiscs.TitleOf(boss) + ". Look under Infinity Missions.");
            foreach (var o in Party.Of(s).Where(x => x != s && x.Character != null)) Lobby.Say(o, s.Character.Name + "'s disc opens " + InfinityDiscs.TitleOf(boss) + " for your party.");
            Melty.Pass("disc-handed-in");
        }
    }
}
