using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Generated;
using PsuServer.Net;
using PsuServer.Servers;

namespace PsuServer.Data
{
    /// <summary>
    /// A slot machine's close-up as the online game shows it (added 2026-12-24, from the user's pictures: 'This is what the slot machine is supposed to look
    /// like'). The player's own game draws and turns the machine (tools/slot_patch.py, worked by CasinoScript.SlotView); here is what it is told: how many
    /// coins are in, where the reels stop, what won, and the words of its four frames (the display's boxes 3 to 6, tools/coin_patch.py).
    /// </summary>
    public sealed partial class Casino
    {
        // work numbers of the close-up: which machine is looked at (0 none), coins put in, where the reels stop, the reels stand
        public const int View = 80, CoinsIn = 81, StopsAt = 82, Landed = 83;
        const int SlotBox = 3, SlotLines = 4;

        /// <summary>What one player's close-up shows.</summary>
        sealed class SlotState
        {
            public int Machine, In, Stops, Won, Win = NoWin;
            public long Paid;                       // won, but the reels still turn
            public bool Turning, Changed;
            public readonly List<string> Lines = new List<string>();
        }

        sealed class Played { public DateTime At; public long Won; public bool Fever; }
        readonly Dictionary<int, List<Played>> played = new Dictionary<int, List<Played>>();        // the last 24 hours of each machine, since the server started

        static readonly string[] WinWords = { "King Rappy!", "Rappy Seven Red!", "Rappy Seven Blue!", "3 Gurhals!", "3 GUARDIANS!", "3 Machines!", "3 Kakwane!", "3 Bells!" };

        /// <summary>Coins without the empty kinds before them, as the online game's lines have them.</summary>
        static string Short(long coins)
        {
            string all = Money(coins);
            return coins >= 10000 ? all : all.Substring(all.IndexOf(coins >= 100 ? SilverMark : BronzeMark, StringComparison.Ordinal));
        }

        bool SlotAsked(Session s, Visit v, bool set, int id, int value, out int answer)
        {
            var a = s.Account;
            var w = v.Slot;
            var m = CasinoRules.Machines.FirstOrDefault(x => x.Number == (id == View ? value : w.Machine));
            answer = -1;
            switch (id)
            {
                case View:
                    if (!set) return true;
                    if (value == 0) { v.Slot = new SlotState { Changed = true }; answer = 0; return true; }
                    if (m == null || !Near(s, m.X, m.Z, CasinoRules.MachineReach)) { answer = No(v, TooFar); return true; }
                    v.Slot = w = new SlotState { Machine = m.Number, Changed = true };
                    if (v.FeverMachine != m.Number) v.Fever = 0;
                    var log = LogOf(m.Number);
                    w.Lines.Add("Slots" + ((m.Number - 1) % 12 + 1).ToString("00"));
                    w.Lines.Add("Play count (24 hours): " + log.Count);
                    w.Lines.Add("Fever count (24 hours): " + log.Count(p => p.Fever));
                    w.Lines.Add("Coins won (24 hours): " + Short(log.Sum(p => p.Won)));
                    answer = v.Fever > 0 ? 1 : 0;
                    return true;
                case CoinsIn:               // how many coins are in the machine: the answer is how many it took
                    if (!set || m == null || w.Turning || value < 0 || value > 3) return true;
                    if (value > 0 && a.VolCoins - Waiting(v) < (long)value * m.Coin)
                    {
                        value = Math.Min(w.In, value - 1);
                        w.Lines.Add("You don't have enough coins.");
                    }
                    answer = w.In = value;
                    w.Changed = true;
                    return true;
                case StopsAt: answer = w.Stops; return true;
                case Landed:                // the reels stand: now the win may be seen
                    if (!set || m == null) return true;
                    w.Turning = false;
                    if (w.Win != NoWin) { w.Lines.Add(WinWords[w.Win]); w.Lines.Add("You won " + Short(w.Paid) + White + " coins!"); }
                    if (v.News == NewsFever) w.Lines.Add("FEVER! " + v.Fever + " games pay double.");
                    else if (v.News == NewsFeverGame) w.Lines.Add("Fever: " + v.Fever + " games left.");
                    else if (v.News == NewsFeverEnd) w.Lines.Add("The fever is over.");
                    else if (v.News == NewsJackpot) w.Lines.Add("JACKPOT! The GappoGappo jackpot is yours!");
                    w.Paid = 0;
                    w.Changed = true;
                    answer = w.Won;
                    return true;
            }
            return false;
        }

        List<Played> LogOf(int machine)
        {
            if (!played.TryGetValue(machine, out var log)) played[machine] = log = new List<Played>();
            log.RemoveAll(p => p.At < DateTime.UtcNow.AddHours(-24));
            return log;
        }

        /// <summary>After a game was drawn: where the reels stop (five bits each, then whether the third takes long) and which lines, lamps and pictures won.</summary>
        void SlotDrawn(Visit v, CasinoRules.Machine m, int coins, int[] stop, int kind, long won)
        {
            LogOf(m.Number).Add(new Played { At = DateTime.UtcNow, Won = won, Fever = v.News == NewsFever });
            var w = v.Slot;
            if (w.Machine != m.Number) return;
            w.Turning = true;
            w.Changed = true;
            w.In = 0;
            w.Win = kind;
            w.Paid = won;
            w.Won = 0;
            bool close = false;
            for (int l = 0; l < LinesFor[coins]; l++)
            {
                int a = At(0, stop[0] + Lines[l][0]), b = At(1, stop[1] + Lines[l][1]), c = At(2, stop[2] + Lines[l][2]);
                if (a == b && CasinoRules.Symbols[a].Fever) close = true;
                if (a == b && b == c) w.Won |= 1 << l | 1 << 5 + l | 1 << 10 + a;
            }
            w.Stops = stop[0] | stop[1] << 5 | stop[2] << 10 | (close ? 1 << 15 : 0);
        }

        /// <summary>The close-up's four frames: its name, the machine's lines, the coins with the buttons, the jackpot. Places in the game's pixels, as BoxesOf.</summary>
        void SlotBoxes(Account account, Visit v, Box[] boxes)
        {
            var w = v.Slot;
            var m = CasinoRules.Machines.FirstOrDefault(x => x.Number == w.Machine);
            if (m == null) return;
            const int line = 18, frameX = 48, frameY = 18, left = 89, right = 1190, keysWide = 187, top = 622;
            Func<int, int, int, int, string, Box> frame = (x, y, wide, lines, text) => new Box { On = true, X = x - frameX, Y = y - frameY, W = wide, H = line * lines + 20, Text = text };
            long coins = Math.Max(0, account.VolCoins - Waiting(v) - (long)w.In * m.Coin - w.Paid);
            Func<bool, string, string, string, string> key = (on, mark, letter, what) => on ? mark + letter + White + " " + what : SilverMark + letter + " " + what + White;
            bool more = !w.Turning && w.In < 3 && coins >= m.Coin;
            boxes[SlotBox] = frame(97, 50, 130, 1, "Slots");
            boxes[SlotBox + 1] = frame(left, top, right - keysWide - left - 5, SlotLines, string.Join("\n", w.Lines.Skip(Math.Max(0, w.Lines.Count - SlotLines))));
            boxes[SlotBox + 2] = frame(right - keysWide, top, keysWide, SlotLines, string.Join("\n", Money(coins), key(more, Green, "A", "Insert coin"), key(!w.Turning && w.In > 0, GoldMark, "Y", "Start"), key(!w.Turning, Red, "B", "Cancel")));
            boxes[SlotBox + 3] = frame(left + 121, 8, 480, 1, "The current jackpot is " + Short((long)PotOf(m.CoinName) * m.Coin) + White + " coins.");
        }

        /// <summary>The close-up's words change with every button, not once a second as the corner display.</summary>
        void SlotShow(Session s)
        {
            var send = new List<byte[]>();
            lock (gate)
            {
                if (!visits.TryGetValue(s, out var v) || !v.Slot.Changed || s.Account == null) return;
                v.Slot.Changed = false;
                var boxes = BoxesOf(s.Account, v);
                for (int i = SlotBox; i < Boxes; i++)
                {
                    if (v.Shown[i] == boxes[i].Key) continue;
                    v.Shown[i] = boxes[i].Key;
                    send.Add(Message(s, i, boxes[i]));
                }
            }
            foreach (var p in send) s.Conn.Send(p, false);
        }
    }
}
