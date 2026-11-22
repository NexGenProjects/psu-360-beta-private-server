using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// The talk event of a person you talk to (sheets/talk_npcs.json, talk_menus.json), as TSB2 words for the game's script interpreter
    /// (TQuestScript, vtable 8202CE44, runs 825A5C58: the opcodes are EGS's, the beta's own mnemonics at 82763478: 02 push, 03 push float,
    /// 12 ==, 1B drop, 1D over, 2C jump, 2D jump if zero (both: operand words from after the operand), 61 syscall, 56 wait, 00 return).
    /// 56 suspends the script (825A3A50 with wait 1) until no window is open; the script manager (822EC9A8) first pushes the pick of a closed
    /// choice window. Syscalls (table 82741710, numbered from 100, as EGS's lexer): 102 mes.fukidasi_npc, 121 mes.select_win_b,
    /// 152 player.change_unit (the beta pops entry, map, zone and one more), 158/159 player.pad_off/on, 324 npc.talk_on, 343 npc.coli_end.
    /// </summary>
    public static class TalkScript
    {
        public const int Bubble = 102, Choose = 121, ChangeUnit = 152, PadOff = 158, PadOn = 159, TalkOn = 324, TalkEnd = 343;
        const uint Push = 0x02, PushFloat = 0x03, Equal = 0x12, Drop = 0x1B, Over = 0x1D, Jump = 0x2C, JumpIfZero = 0x2D, Wait = 0x56, Syscall = 0x61, Return = 0x00;
        const float BubbleWidth = 0.6f, BubbleHeight = 0.3f;        // the most of the screen a bubble may take (EGS pushes 0.5, 0.25)

        /// <summary>The entry the game sends in 0807 for a counter section picked in a talk menu: this + the section's order (guardians_counter.json).</summary>
        public const int ListEntry = 900;

        /// <summary>A talk menu's list:&lt;counter&gt;:&lt;section&gt; choice for an 0807 entry, or null.</summary>
        public static (string Counter, string Section)? ListOf(int entry)
        {
            var section = Counters.Guardians.FirstOrDefault(g => g.Kind == "section" && ListEntry + g.Order == entry);
            if (section == null) return null;
            foreach (var m in Counters.TalkMenus)
                foreach (var d in m.Does)
                {
                    var p = d.Split(':');
                    if (p.Length == 3 && p[0] == "list" && p[2] == section.Id) return (p[1], p[2]);
                }
            return null;
        }

        sealed class Code
        {
            public readonly List<uint> Words = new List<uint>();
            readonly Dictionary<string, int> labels = new Dictionary<string, int>();
            readonly List<(int At, string Label)> jumps = new List<(int, string)>();
            public void Add(params uint[] w) { Words.AddRange(w); }
            public void Label(string name) { labels[name] = Words.Count; }
            public void JumpTo(uint op, string label) { Words.Add(op); jumps.Add((Words.Count, label)); Words.Add(0); }
            public List<uint> Finish()
            {
                foreach (var (at, label) in jumps) Words[at] = (uint)(labels[label] - (at + 1));
                return Words;
            }
        }

        /// <summary>The words of EVENT.coli_unit&lt;map&gt;_npc&lt;talk&gt;: greeting, the menus, then the talk ends.</summary>
        public static List<uint> Talk(Counters.TalkNpc npc, Zones.Map map, List<string> texts)
        {
            int Text(string s) { int i = texts.IndexOf(s); if (i < 0) { texts.Add(s); i = texts.Count - 1; } return i; }
            var c = new Code();
            void Say(string line) => c.Add(Push, 0, Push, 0, Push, 0, Push, (uint)Text(line), PushFloat, Bits(BubbleWidth), PushFloat, Bits(BubbleHeight), Push, (uint)npc.Talk, Syscall, Bubble, Wait);
            void End() => c.Add(Syscall, PadOn, Push, (uint)npc.Talk, Syscall, TalkEnd, Return);
            void Do(string does, string menu)
            {
                var p = does.Split(':');
                if (does == "leave") c.JumpTo(Jump, "end");
                else if (p[0] == "menu") c.JumpTo(Jump, "menu:" + p[1]);
                else if (p[0] == "lesson")
                {
                    foreach (var page in Counters.Guardians.First(g => g.Id == p[1]).Talk) Say(page);
                    c.JumpTo(Jump, "menu:" + menu);
                }
                else if (p[0] == "list")
                {
                    var section = Counters.Guardians.First(g => g.Kind == "section" && g.Id == p[2]);
                    foreach (var page in section.Talk) Say(page);
                    c.Add(Push, 0, Push, (uint)map.Zone, Push, (uint)map.MapId, Push, (uint)(ListEntry + section.Order), Syscall, ChangeUnit);
                    End();
                }
                else throw new InvalidOperationException("talk_menus: " + does);
            }

            c.Add(Syscall, PadOff);
            Say(npc.Greeting);
            foreach (var m in Counters.TalkMenus.Where(m => m.Npc == npc.Id).OrderBy(m => m.Id == npc.Menu ? 0 : 1))
            {
                c.Label("menu:" + m.Id);
                for (int i = m.Labels.Length - 1; i >= 0; i--) c.Add(Push, (uint)Text(m.Labels[i]));
                c.Add(Push, (uint)Text(m.Question), Push, (uint)m.Labels.Length, Push, 0, Syscall, Choose, Wait);
                for (int i = 0; i < m.Labels.Length; i++)
                {
                    c.Add(Push, (uint)i, Over, Equal);
                    c.JumpTo(JumpIfZero, m.Id + ":not" + i);
                    c.Add(Drop);
                    Do(m.Does[i], m.Id);
                    c.Label(m.Id + ":not" + i);
                }
                c.Add(Drop);                    // B, or no choice: back
                Do(m.Back, m.Id);
            }
            c.Label("end");
            End();
            return c.Finish();
        }

        static uint Bits(float f) => BitConverter.ToUInt32(BitConverter.GetBytes(f), 0);
    }
}
