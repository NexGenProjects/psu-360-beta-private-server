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

        /// <summary>One byte per group, then one per mission: greyed out below the mission's level.</summary>
        public static byte[] Options(IList<Counters.Mission> missions, int level)
        {
            var groups = GroupsOf(missions);
            var options = new List<byte>();
            foreach (var g in groups) options.Add(g.Any(m => level >= m.RequiredLevel) ? CanPick : Greyed);
            foreach (var g in groups) foreach (var m in g) options.Add(level >= m.RequiredLevel ? CanPick : Greyed);
            if ((options.Count & 1) != 0) options.Add(0);   // keep 0C10 option buffer even-byte aligned
            return options.ToArray();
        }

        static List<List<Counters.Mission>> GroupsOf(IList<Counters.Mission> missions)
        {
            return missions.GroupBy(m => m.Group).Select(g => g.ToList()).ToList();
        }

        /// <summary>Builds a counter pack (0C06). Optional returnCity wires the home-city warp in table.rel.</summary>
        public static byte[] Pack(Counters.Row counter, IList<Counters.Mission> missions, (int Quest, int Zone, int Map, int Entry)? returnCity = null, string returnCityName = null)
        {
            var groups = GroupsOf(missions);
            var words = new List<string> { counter.Name, counter.Text };
            var files = new List<NblFile>();
            var w = new RelWriter();

            int questsAt = w.Position;
            foreach (var g in groups) foreach (var m in g) w.U32((uint)m.Quest);

            int groupsAt = w.Position, first = 0;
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
                w.Zero(start + GroupRow - w.Position);
                first += g.Count;
            }

            int root = w.Position;
            w.U32(TableVersion);
            w.U32((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            w.Ptr(groupsAt);
            w.Ptr(questsAt);
            w.U16(groups.Count);
            w.U16(missions.Count);
            w.U16(0);                           // the counter's name in text.bin
            w.U16(1);                           // its description
            w.U16(counter.CursorX);
            w.U16(counter.CursorY);
            w.U32(0);
            w.U16(0);
            if (returnCity.HasValue)
            {
                int cityNameIdx = NoText;
                if (!string.IsNullOrEmpty(returnCityName))
                {
                    cityNameIdx = words.Count;
                    words.Add(returnCityName);
                }
                w.U16(cityNameIdx);
                int cityPtrAt = w.Position;
                w.U32(0);
                int cityAt = w.Position;
                var rc = returnCity.Value;
                w.U32((uint)rc.Quest);
                w.U16(rc.Zone);
                w.U16(rc.Map);
                w.U16(rc.Entry);
                w.U16(0);
                w.PatchPtr(cityPtrAt, cityAt);
            }
            else
            {
                w.U16(NoText);                  // no city to go back to by name
                w.U32(0);                       // no warp to the city
            }

            files.Add(new NblFile { Name = "table.rel", Data = w.Finish(root), Pointers = w.Pointers });
            files.Add(new NblFile { Name = "text.bin", Data = Text(words) });
            int n = 0;
            foreach (var g in groups)
                foreach (var m in g)
                    files.Add(new NblFile { Name = n++.ToString("D4") + ".nbl", Data = MissionFile(m, counter) });
            return Nbl.Pack(files, compress: true);
        }

        /// <summary>A mission as the list reads it: title, then its orders, then what the player should know, then the place.</summary>
        public static byte[] MissionFile(Counters.Mission m, Counters.Row counter)
        {
            string needs = m.RequiredLevel > 0 ? "Required: LV" + m.RequiredLevel + "+" : "No level requirement";
            var look = new ZoneFiles.QuestLook { Reward = m.Reward, Difficulty = m.Difficulty, PartyMin = m.PartyMin, PartyMax = m.PartyMax, CursorX = counter.CursorX, CursorY = counter.CursorY };
            return Nbl.Pack(new[] {
                ZoneFiles.MissionYnr(m.Quest, look),
                new NblFile { Name = "text.bin", Data = Text(new[] { m.Title, m.Orders, m.EnemyLevel < 0 ? m.ClearText : "Creatures: LV" + m.EnemyLevel + "+\n" + needs, m.Location }) } });     // EnemyLevel -1: no creatures (the Type Counter)
        }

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
