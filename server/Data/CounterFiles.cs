using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// The pack a mission counter hands the game (0C06): table.rel lists the groups and missions, text.bin the counter's words, and each
    /// mission is a small archive of its own, 0000.nbl onwards in table order, with a quest.ynr and a text.bin. TQuestBroker reads them (8230A628).
    /// </summary>
    public static class CounterFiles
    {
        const int TextHead = 12, GroupRow = 0x20;
        const byte CanPick = 3, Greyed = 2;
        const uint TableVersion = 0x00010000;
        const ushort NoText = 0xFFFF, GroupFlags = 0x03FF;

        /// <summary>The counter whose list a counter's missions are in: its own, or the one it moved to (counters.json moved_to; added 2026-12-22).</summary>
        public static int Home(int number) => Counters.Rows.FirstOrDefault(r => r.Number == number)?.MovedTo ?? number;

        /// <summary>The door players take a mission at: its counter's, or the one its counter moved to.</summary>
        public static Zones.Door DoorOf(int number) => Zones.Doors.FirstOrDefault(d => d.Counter == number) ?? Zones.Doors.FirstOrDefault(d => d.Counter == Home(number));

        /// <summary>One byte per group, then one per mission: greyed out below the mission's level.</summary>
        public static byte[] Options(Counters.Row counter, IList<Counters.Mission> missions, int level, int menu)
        {
            var all = GroupsOf(missions);
            var groups = Shown(counter, all, menu);
            var options = new List<byte>();
            foreach (var m in MenusOf(counter, all)) options.Add(CanPick);
            foreach (var g in groups) options.Add(g.Any(m => level >= m.RequiredLevel) ? CanPick : Greyed);
            foreach (var g in groups) foreach (var m in g) options.Add(level >= m.RequiredLevel ? CanPick : Greyed);
            return options.ToArray();
        }

        /// <summary>
        /// The menus of a counter's list that hold something (sheets/counter_menu.json, added 2026-12-25), the first groups of its table. The game patch's
        /// counter-menu rows (tools/counter_patch.py) read three words of a group's row: +0x1A its picture + 1, +0x1C the menu it stands in, +0x1E its own number.
        /// </summary>
        static List<Counters.Menu> MenusOf(Counters.Row counter, List<List<Counters.Mission>> groups)
        {
            var mine = Counters.Menus.Where(m => m.Counter == counter.Number).ToList();
            var names = new HashSet<string>(groups.Select(g => g[0].Group));
            bool Holds(Counters.Menu m) => m.KeepEmpty || names.Any(n => MenuOf(counter, n) == m.Number) || mine.Any(x => x.In == m.Number && Holds(x));
            return mine.Where(Holds).ToList();
        }

        const int MenuMore = 0x18;

        static int MenuOf(Counters.Row counter, string group) => Counters.Menus.FirstOrDefault(m => m.Counter == counter.Number && m.Missions.Contains(group))?.Number ?? InfinityDiscs.MenuOf(counter, group);

        /// <summary>
        /// The missions one list brings (added 2026-12-25, sheets/counter_menu.json own_lists): those in no menu and those of the menu the game asked for, 0 as the
        /// counter opens. Every rank in a list takes one of the game's 716 free places for open archives, so all of them at once would not do for ever.
        /// </summary>
        static List<List<Counters.Mission>> Shown(Counters.Row counter, List<List<Counters.Mission>> all, int menu)
        {
            return Counters.OwnLists ? all.Where(g => MenuOf(counter, g[0].Group) is int n && (n == 0 || n == menu)).ToList() : all;
        }

        /// <summary>The menu a 0C05 asks for: the upper half of its counter number, which the game's own request leaves 0 (tools/counter_patch.py).</summary>
        public static int MenuAsked(Counters.Row counter, uint number)
        {
            int menu = (int)(number >> 16);
            return Counters.Menus.Any(m => m.Counter == counter.Number && m.Number == menu) ? menu : 0;
        }

        static List<List<Counters.Mission>> GroupsOf(IList<Counters.Mission> missions)
        {
            return missions.GroupBy(m => m.Group).Select(g => g.ToList()).ToList();
        }

        public static byte[] Pack(Counters.Row counter, IList<Counters.Mission> missions, int menu)
        {
            var all = GroupsOf(missions);
            var groups = Shown(counter, all, menu);
            var menus = MenusOf(counter, all);
            var left = new HashSet<string>(all.Except(groups).Select(g => g[0].Group));
            var words = new List<string> { counter.Name, counter.Text };
            var files = new List<NblFile>();
            var w = new RelWriter();

            int questsAt = w.Position;
            foreach (var g in groups) foreach (var m in g) w.U32((uint)m.Quest);

            int groupsAt = w.Position, first = 0;
            foreach (var m in menus)
            {
                int start = w.Position;
                w.U16(0);
                w.U16(0);
                w.U16(words.Count);
                words.Add(m.Name);
                w.U16(words.Count);
                words.Add(m.Text);
                w.U16(0);
                w.U16(GroupFlags);
                w.Zero(start + MenuMore - w.Position);
                w.U16(left.Count(n => MenuOf(counter, n) == m.Number));
                w.U16(m.Art + 1);
                w.U16(m.In);
                w.U16(m.Number);
            }
            foreach (var g in groups)
            {
                int start = w.Position;
                w.U16(first);
                w.U16(g.Count);
                w.U16(words.Count);
                words.Add(g[0].Group);
                w.U16(words.Count);
                words.Add(counter.Text);
                w.U16(0);
                w.U16(GroupFlags);
                w.Zero(start + MenuMore - w.Position);
                w.U16(0);
                w.U16(0);
                w.U16(MenuOf(counter, g[0].Group));
                w.U16(0);
                first += g.Count;
            }

            int root = w.Position;
            w.U32(TableVersion);
            w.U32((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            w.Ptr(groupsAt);
            w.Ptr(questsAt);
            w.U16(menus.Count + groups.Count);
            w.U16(groups.Sum(g => g.Count));
            w.U16(0);                           // the counter's name in text.bin
            w.U16(1);                           // its description
            w.U16(counter.CursorX);
            w.U16(counter.CursorY);
            w.U32(0);
            w.U16(0);
            w.U16(NoText);                      // no city to go back to by name
            w.U32(0);                           // no warp to the city

            files.Add(new NblFile { Name = "table.rel", Data = w.Finish(root), Pointers = w.Pointers });
            files.Add(new NblFile { Name = "text.bin", Data = Text(words) });
            int n = 0;
            foreach (var g in groups)
                foreach (var m in g)
                    files.Add(new NblFile { Name = n++.ToString("D4") + ".nbl", Data = MissionFile(m, counter) });
            return Nbl.Pack(files);
        }

        /// <summary>
        /// A mission as the list reads it, in the order of Sega's own (the full game's DATA/Quest, quest_ae.nbl): name, place, what it asks for, orders. The panel's first page
        /// (822CB9E8) shows the first three, with one line for the place; the second page (822CBC00) is the orders'. Until 2026-12-26 the orders stood where the place
        /// belongs and ran over everything below. The lines are broken at words by the game patch (sheets/counter_text.json).
        /// </summary>
        public static byte[] MissionFile(Counters.Mission m, Counters.Row counter)
        {
            string needs = m.RequiredLevel > 0 ? "Required: LV" + m.RequiredLevel + "+" : "No level requirement";
            var look = new ZoneFiles.QuestLook { Reward = m.Reward, Difficulty = m.Difficulty, PartyMin = m.PartyMin, PartyMax = m.PartyMax, CursorX = counter.CursorX, CursorY = counter.CursorY };
            return Nbl.Pack(new[] {
                ZoneFiles.MissionYnr(m.Quest, look),
                new NblFile { Name = "text.bin", Data = Text(new[] { m.Title, m.Location, m.EnemyLevel < 0 ? m.ClearText : "Creatures: LV" + m.EnemyLevel + "+\n" + needs, m.Orders }.Select(Plain).ToList()) } });     // EnemyLevel -1: no creatures (the Type Counter)
        }

        /// <summary>A text without what the game can't draw: tabs and the carriage returns of a text written on a PC (added 2026-12-26).</summary>
        static string Plain(string s) => new string((s ?? "").Replace('\t', ' ').Where(c => c >= ' ' || c == '\n').ToArray());

        /// <summary>text.bin: little-endian like the game's own. Size, 8, one group's list at 12, then UTF-16 strings; offsets count from the file's start.</summary>
        internal static byte[] Text(IList<string> strings)
        {
            int listEnd = TextHead + strings.Count * 4;
            var body = new List<byte>();
            var offsets = new List<int>();
            foreach (var s in strings)
            {
                offsets.Add(listEnd + body.Count);
                body.AddRange(Encoding.Unicode.GetBytes(s));
                body.Add(0);
                body.Add(0);
            }
            var b = new byte[(listEnd + body.Count + 3) & ~3];
            BitConverter.GetBytes(b.Length).CopyTo(b, 0);
            BitConverter.GetBytes(8).CopyTo(b, 4);
            BitConverter.GetBytes(TextHead).CopyTo(b, 8);
            for (int i = 0; i < offsets.Count; i++) BitConverter.GetBytes(offsets[i]).CopyTo(b, TextHead + i * 4);
            body.CopyTo(b, listEnd);
            return b;
        }
    }
}
