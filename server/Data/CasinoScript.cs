using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// The script of Casino Voloyal (added 2026-12-23): what the slot machines' and the roulette floor's areas (lobby_objects type 9, run with the action
    /// button as EVENT.coli_unit&lt;map&gt;_obje&lt;number&gt;) and the casino's people do. A choice goes to the server as a work number
    /// (q.work.partyworknum_set, 822F74A8: push the number, push the value; 0D04) and its answer comes back on the stack after the wait; nothing
    /// reloads. An answer below 0 is a refusal: the script then asks why (Casino.Trouble) and says it. Windows (mes.system_win 111) take their texts
    /// (U+F620 on) and whole numbers (U+F600 on) from the stack: numbers last to first, texts last to first, how many numbers, floats, texts, the text.
    /// That window is always 324 by 54, three lines (822F1BB0, 8230C1A8; its flags are 0, so 82293AC0 never makes it taller): a fourth line is only
    /// there for who scrolls, and a line wider than 324 is broken in two. So every text here has at most three lines (tools/casinobot.py measures them), and the coins never stand below them (2026-12-24: 'the coins are not registering and not showing').
    /// </summary>
    public static partial class CasinoScript
    {
        const uint Push = 0x02, Add = 0x04, ShiftRight = 0x0A, And = 0x0B, Equal = 0x12, AtLeast = 0x14, Dup = 0x1A, Drop = 0x1B, Swap = 0x1C, Over = 0x1D, Jump = 0x2C, JumpIfZero = 0x2D,
            Wait = 0x56, CallByName = 0x60, Syscall = 0x61, Return = 0x00;
        const int ObjectEnd = 347;      // obj.coli_end(number): 8211F840 state 5 waits for it, or the area works only once
        const string GetNumber = "q.work.partyworknum_get", SetNumber = "q.work.partyworknum_set";
        const char Number = '\uF600', Inserted = '\uF620';

        public sealed class Routine { public List<uint> Words; public List<KeyValuePair<int, string>> Links = new List<KeyValuePair<int, string>>(); }

        static readonly string[] Troubles =          // [0] is "no answer" (-1), then Casino.Closed, TooFar ... in order
        {
            "The machines don't answer.\nTry again later.",
            "The casino is closed right now.",
            "You are too far away.\nCome a little closer.",
            "You don't have enough coins.\nThe attendant at the back left\ngives you some free every day.",
            "Stand on one of the squares on\nthe floor to bet on it.",
            "No more bets for this round!\nThe next round starts soon.",
            "You can't bet any more in this\nround.",
            "You already got today's coins.\nCome back tomorrow!",
            "Your bag is full.",
            "You can't hold any more coins.",
        };

        static readonly string[] News =              // Casino's NewsFever ... in order; F600 = the fever games left
        {
            "FEVER! For " + Number + " games every win\npays double, and a King line\nwins the jackpot!",
            "Fever: " + Number + " games left.",
            "The fever is over.",
            "JACKPOT!\nThe GappoGappo jackpot\nis yours!",
        };

        static readonly KeyValuePair<string, int>[] Stakes = { K("1 bronze", 1), K("10 bronze", 10), K("1 silver (100)", 100), K("10 silver (1,000)", 1000), K("1 gold (10,000)", 10000) };
        static KeyValuePair<string, int> K(string label, int coins) => new KeyValuePair<string, int>(label, coins);

        /// <summary>What a person of the casino does (lobby_objects row), or null for everybody else.</summary>
        public static string RoleOf(string lobbyObject) => CasinoRules.People.FirstOrDefault(p => p.Object == lobbyObject)?.Role;

        /// <summary>The numbers of a place's areas and their routines.</summary>
        public static IEnumerable<KeyValuePair<int, Func<List<string>, Routine>>> Areas(string place)
        {
            if (place != Casino.Place) yield break;
            foreach (var m in CasinoRules.Machines.Where(m => m.Area > 0))
                yield return new KeyValuePair<int, Func<List<string>, Routine>>(m.Area, texts => { var c = new Writer(texts); c.Sys(TalkScript.PadOff); Machine(c, m, "end"); return c.End(m.Area, ObjectEnd); });
            const int floor = 920;      // casino-roulette in lobby_objects.json
            yield return new KeyValuePair<int, Func<List<string>, Routine>>(floor, texts =>
            {
                var c = new Writer(texts);
                c.Sys(TalkScript.PadOff);
                c.Get(Casino.Square);
                c.JumpIfRefused("refused");
                c.Op(Drop);
                TakeBet(c, "end");
                return c.End(floor, ObjectEnd);
            });
        }

        public static Routine Person(string role, int talk, string greeting, List<string> texts)
        {
            var c = new Writer(texts);
            c.Sys(TalkScript.PadOff);
            c.Window(greeting);
            if (role == "coins") CoinDesk(c);
            else if (role == "prizes") PrizeDesk(c);
            else Reception(c);
            return c.End(talk, TalkScript.TalkEnd);
        }

        static void Reception(Writer c)
        {
            var slots = CasinoRules.Machines.Where(m => m.Area == 0).ToArray();
            c.Label("main");
            c.Choose("What would you like to do?", new[] { "Play roulette", "Play the slots", "See my Vol Coins", "How it works", "Leave" }, "end", "roulette", "slots", "coins", "rules", "end");
            c.Label("coins"); MyCoins(c); c.Go("main");
            c.Label("slots");
            c.Choose("Which machine?", slots.Select(m => Title(m.CoinName) + " coins").Concat(new[] { "Back" }).ToArray(), "main", slots.Select(m => "slot" + m.Number).Concat(new[] { "main" }).ToArray());
            foreach (var m in slots) { c.Label("slot" + m.Number); Machine(c, m, "slots"); }

            c.Label("roulette");
            int[] fields = { 40, 41, 37, 38, 39 };
            c.Choose("Bet on what?", fields.Select(f => CasinoRules.Squares[f].Label).Concat(new[] { "One number", "Back" }).ToArray(), "main",
                fields.Select(f => "pick" + f).Concat(new[] { "numbers", "main" }).ToArray());
            c.Label("numbers");
            const int page = 7;
            int pages = (37 + page - 1) / page;
            c.Choose("Which number?", Enumerable.Range(0, pages).Select(p => p * page + " to " + Math.Min(36, p * page + page - 1)).Concat(new[] { "Back" }).ToArray(), "roulette",
                Enumerable.Range(0, pages).Select(p => "page" + p).Concat(new[] { "roulette" }).ToArray());
            for (int p = 0; p < pages; p++)
            {
                var on = Enumerable.Range(p * page, Math.Min(page, 37 - p * page)).ToArray();
                c.Label("page" + p);
                c.Choose("Which number?", on.Select(n => CasinoRules.Squares[n].Label).Concat(new[] { "Back" }).ToArray(), "numbers", on.Select(n => "pick" + n).Concat(new[] { "numbers" }).ToArray());
            }
            foreach (var q in CasinoRules.Squares)
            {
                c.Label("pick" + q.Number);
                c.Num(Casino.Pick); c.Num(q.Number);
                c.Go("picked");
            }
            c.Label("picked");
            c.Call(SetNumber);
            c.JumpIfRefused("refused");
            c.Op(Drop);
            TakeBet(c, "roulette");

            c.Label("rules");
            c.Choose("What would you like to know?", new[] { "Vol Coins", "Roulette", "Slots", "Back" }, "main", "about-coins", "about-roulette", "about-slots", "main");
            c.Label("about-coins");
            c.Window("Vol Coins are for the games.\nMeseta can't buy them.");
            c.Window("The attendant at the back left\ngives you " + CasinoRules.DailyCoins + " bronze a day.\nAll your characters share them.");
            c.Window(CasinoRules.Silver + " bronze make 1 silver coin,\n" + CasinoRules.Gold / CasinoRules.Silver + " silver make 1 gold coin.\nTrade them at the back right.");
            c.Go("rules");
            c.Label("about-roulette");
            c.Window("Stand on a square on the floor\nand press the action button,\nor bet here with me.");
            c.Window("Up to " + CasinoRules.RouletteMostBets + " bets a round.\nThe result shows in the chat.");
            c.Window("One number pays 36 times,\n1-12, 13-24 or 25-36 pay 3,\nred or black pays 2.");
            c.Window("On 0 only the 0 square wins.");
            c.Go("rules");
            c.Label("about-slots");
            c.Window("Stand before a machine\nand press the action button.");
            c.Window("1 coin plays the middle line,\n2 coins the top and bottom too,\n3 coins the diagonals as well.");
            PayTable(c);
            c.Window("A Red 7, Blue 7 or King line\nstarts a fever: " + CasinoRules.FeverGames + " games\nthat pay double.");
            c.Window("A King line in a fever wins\nthe GappoGappo jackpot. Part\nof every bet goes into it.");
            c.Go("rules");
        }

        static void PayTable(Writer c)
        {
            string Pay(int i) => CasinoRules.Symbols[i].Label + " " + CasinoRules.Symbols[i].Pays;
            for (int i = 0; i < 4; i += 2)
                c.Window("Three in a line pay (coins):\n" + Pay(i) + "     " + Pay(i + 4) + "\n" + Pay(i + 1) + "     " + Pay(i + 5));
        }

        static string Title(string s) => char.ToUpperInvariant(s[0]) + s.Substring(1);

        static void MyCoins(Writer c)
        {
            c.Get(Casino.Bronze);
            c.JumpIfRefused("refused");
            c.Get(Casino.Silver);
            c.Get(Casino.Gold);
            c.Get(Casino.Coins);
            c.Show("You have: " + Number + " bronze\nThat is the same as " + (char)(Number + 1) + " gold,\n" + (char)(Number + 2) + " silver and " + (char)(Number + 3) + " bronze coins.", 4, 0);
        }

        /// <summary>One slot machine, bet after bet until the player has enough.</summary>
        static void Machine(Writer c, CasinoRules.Machine m, string leave)
        {
            string at = "m" + m.Number + ":";
            SlotView(c, m, at, leave);                 // the close-up; a game without its patch goes on here, with the windows
            int potOf = Casino.Pot + Array.IndexOf(new[] { "bronze", "silver", "gold" }, m.CoinName);
            c.Get(Casino.Coins);
            c.JumpIfRefused("refused");
            c.Get(potOf);
            c.Show(Title(m.CoinName) + " slots: coin " + m.Coin.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " bronze\nJackpot: " + Number + " " + m.CoinName + " coins\nYou have: " + (char)(Number + 1) + " bronze", 2, 0);
            c.Label(at + "bet");
            c.Choose("Bet how many " + m.CoinName + " coins?", new[] { "1 coin", "2 coins", "3 coins", "What pays?", "Stop playing" }, leave, at + "1", at + "2", at + "3", at + "pays", leave);
            c.Label(at + "pays");
            PayTable(c);
            c.Go(at + "bet");
            for (int coins = 1; coins <= 3; coins++)
            {
                c.Label(at + coins);
                c.Num(m.Number); c.Num(coins);
                if (coins < 3) c.Go(at + "spin");
            }
            c.Label(at + "spin");
            c.Call(SetNumber);
            c.JumpIfRefused("refused");           // what was won stays on the stack: the window's second number
            c.Get(Casino.Coins);
            c.Get(Casino.Reels);
            int names = c.Block(CasinoRules.Symbols.Select(y => y.Label));
            for (int cell = 8; cell >= 0; cell--)       // the nine symbols, three bits each, the last text first
            {
                c.Op(Dup); c.Num(cell * 3); c.Op(ShiftRight); c.Num(7); c.Op(And); c.Num(names); c.Op(Add); c.Op(Swap);
            }
            c.Op(Drop);
            string Row(int r) => (char)(Inserted + r * 3) + " | " + (char)(Inserted + r * 3 + 1) + " | " + (char)(Inserted + r * 3 + 2);
            c.Show(Row(0) + "\n" + Row(1) + "\n" + Row(2), 0, 9);         // the reels fill the window; the coins and what was won wait on the stack
            c.Show("Won: " + (char)(Number + 1) + " bronze\nYou have: " + Number + " bronze", 2, 0);
            int news = c.Block(News);
            c.Get(Casino.FeverLeft);
            c.Num(1); c.Num(0); c.Num(0);
            c.Get(Casino.News);
            c.Op(Dup);
            c.JumpZero(at + "quiet");
            c.Num(news - 1); c.Op(Add); c.Sys(TalkScript.SystemWindow); c.Op(Wait);
            c.Go(at + "bet");
            c.Label(at + "quiet");
            for (int i = 0; i < 5; i++) c.Op(Drop);
            c.Go(at + "bet");
        }

        /// <summary>A bet on the square the server has in mind (where the player stands, or their pick at the desk).</summary>
        static void TakeBet(Writer c, string leave)
        {
            int names = c.Block(CasinoRules.Squares.Select(q => q.Label));
            c.Get(Casino.Coins);
            c.Get(Casino.Seconds);
            c.Get(Casino.Pays);
            // the square's name, by the number the server holds: standing players get their spot, a pick at the desk was just set
            c.SquareName(names);
            c.Show(Inserted + ": pays " + Number + " times\nBets close in " + (char)(Number + 1) + " s.\nYou have: " + (char)(Number + 2) + " bronze", 3, 1);
            c.Choose("Bet how much?", Stakes.Select(x => x.Key).Concat(new[] { "No bet" }).ToArray(), leave, Stakes.Select(x => "stake" + x.Value).Concat(new[] { leave }).ToArray());
            foreach (var x in Stakes)
            {
                c.Label("stake" + x.Value);
                c.Num(Casino.Bet); c.Num(x.Value);
                c.Go("place");
            }
            c.Label("place");
            c.Call(SetNumber);
            c.JumpIfRefused("refused");
            c.Show("Your bet is on the floor.\nThe light stops in about " + Number + " s:\nwatch the chat. Good luck!", 1, 0);
            c.Go(leave);
        }

        static void CoinDesk(Writer c)
        {
            c.Label("main");
            c.Choose("How can I help you?", new[] { "Today's free coins", "See my Vol Coins", "Leave" }, "end", "today", "coins", "end");
            c.Label("today");
            c.Num(Casino.Daily); c.Num(1);
            c.Call(SetNumber);
            c.JumpIfRefused("refused");
            c.Get(Casino.Coins);
            c.Show("Here are today's " + (char)(Number + 1) + " bronze\nVol Coins. Have fun!\nYou have: " + Number + " bronze", 2, 0);
            c.Go("main");
            c.Label("coins"); MyCoins(c); c.Go("main");
        }

        static void PrizeDesk(Writer c)
        {
            var groups = CasinoRules.Prizes.Select(p => p.Group).Distinct().ToArray();
            c.Label("main");
            c.Choose("What would you like to see?", groups.Concat(new[] { "See my Vol Coins", "Leave" }).ToArray(), "end",
                groups.Select((g, i) => "group" + i + ":0").Concat(new[] { "coins", "end" }).ToArray());
            c.Label("coins"); MyCoins(c); c.Go("main");
            const int page = 6;
            for (int g = 0; g < groups.Length; g++)
            {
                var all = CasinoRules.Prizes.Where(p => p.Group == groups[g]).ToArray();
                for (int at = 0; at < all.Length; at += page)
                {
                    var here = all.Skip(at).Take(page).ToArray();
                    bool more = at + page < all.Length;
                    string back = at == 0 ? "main" : "group" + g + ":" + (at - page);
                    c.Label("group" + g + ":" + at);
                    c.Choose(groups[g] + " (price in bronze)", here.Select(p => p.Label).Concat(more ? new[] { "More", "Back" } : new[] { "Back" }).ToArray(), back,
                        here.Select(p => "prize" + p.Number).Concat(more ? new[] { "group" + g + ":" + (at + page), back } : new[] { back }).ToArray());
                }
            }
            foreach (var p in CasinoRules.Prizes)
            {
                c.Label("prize" + p.Number);
                c.Num(Casino.Trade); c.Num(p.Number);
                c.Go("sure");
            }
            c.Label("sure");
            c.Ask("Trade your coins for it?", new[] { "Yes", "No" });
            c.Num(0); c.Op(Equal);
            c.JumpZero("not-sure");
            c.Call(SetNumber);
            c.JumpIfRefused("refused");
            c.Op(Drop);
            c.Get(Casino.Coins);
            c.Show("Here you are! It's in your bag.\nYou have: " + Number + " bronze", 1, 0);
            c.Go("main");
            c.Label("not-sure");
            c.Op(Drop); c.Op(Drop);
            c.Go("main");
        }

        /// <summary>Puts a routine together: words, labels, the texts and the names it calls.</summary>
        sealed partial class Writer
        {
            readonly List<uint> words = new List<uint>();
            readonly List<string> texts;
            readonly Dictionary<string, int> labels = new Dictionary<string, int>();
            readonly List<KeyValuePair<int, string>> jumps = new List<KeyValuePair<int, string>>(), links = new List<KeyValuePair<int, string>>();
            readonly Dictionary<string, int> blocks = new Dictionary<string, int>();

            public Writer(List<string> texts) { this.texts = texts; }
            public void Op(uint op) => words.Add(op);
            public void Num(int n) { words.Add(Push); words.Add((uint)n); }
            public void Sys(int call) { words.Add(Syscall); words.Add((uint)call); }
            public void Label(string name) => labels.Add(name, words.Count);
            void To(uint op, string label) { words.Add(op); jumps.Add(new KeyValuePair<int, string>(words.Count, label)); words.Add(0); }
            public void Go(string label) => To(Jump, label);
            public void JumpZero(string label) => To(JumpIfZero, label);
            public void Call(string routine) { words.Add(CallByName); links.Add(new KeyValuePair<int, string>(words.Count, routine)); words.Add(0xFFFFFFFF); words.Add(Wait); }
            public void Get(int id) { Num(id); Call(GetNumber); }

            int Text(string s) { int i = texts.IndexOf(s); if (i < 0) { texts.Add(s); i = texts.Count - 1; } return i; }

            /// <summary>Texts that must stand one after the other, so the script can count to one: written once a zone.</summary>
            public int Block(IEnumerable<string> lines)
            {
                var all = lines.Select(Fits).ToList();
                string key = string.Join("\0", all);
                if (blocks.TryGetValue(key, out int at)) return at;
                for (at = 0; at + all.Count <= texts.Count; at++)
                    if (all.Select((l, i) => texts[at + i] == l).All(x => x)) return blocks[key] = at;
                blocks[key] = at = texts.Count;
                texts.AddRange(all);
                return at;
            }

            /// <summary>If the answer on the stack is below 0, on to the label with the answer still there; otherwise it stays and the script goes on.</summary>
            public void JumpIfRefused(string label) { Op(Dup); Num(0); Op(AtLeast); To(JumpIfZero, label); }

            public void Window(string text) { Show(text, 0, 0); }
            static string Fits(string text) { if (text.Split('\n').Length > 3) throw new InvalidOperationException("casino: more than the 3 lines a window shows: " + text); return text; }
            public void Show(string text, int numbers, int inserted) { Fits(text); Num(numbers); Num(0); Num(inserted); Num(Text(text)); Sys(TalkScript.SystemWindow); Op(Wait); }

            /// <summary>The name of the square the server has in mind, as the window's text.</summary>
            public void SquareName(int names) { Get(Casino.PickedSquare); Num(names); Op(Add); }

            /// <summary>A choice window; what was picked is left on the stack (B: something else).</summary>
            public void Ask(string question, string[] choices)
            {
                if (choices.Length > 8) throw new InvalidOperationException("casino: more than 8 choices for " + question);
                for (int i = choices.Length - 1; i >= 0; i--) Num(Text(choices[i]));
                Num(Text(question)); Num(choices.Length); Num(0);
                Sys(TalkScript.Choose); Op(Wait);
            }

            int asked;
            public void Choose(string question, string[] choices, string back, params string[] to)
            {
                if (choices.Length != to.Length) throw new InvalidOperationException("casino: " + question);
                Ask(question, choices);
                string at = "asked" + asked++ + ":";
                for (int i = 0; i < to.Length; i++)
                {
                    Num(i); Op(Over); Op(Equal);
                    To(JumpIfZero, at + i);
                    Op(Drop);
                    Go(to[i]);
                    Label(at + i);
                }
                Op(Drop);
                Go(back);
            }

            /// <summary>Every routine's end: a refusal is explained, then the controls come back and the talk or area is done.</summary>
            public Routine End(int number, int endCall)
            {
                Go("end");
                if (jumps.Any(j => j.Value == "refused"))
                {
                    Label("refused");                       // the refused answer is on the stack, with whatever the window would have shown below it: the routine is over
                    Op(Drop);
                    int why = Block(Troubles);
                    Num(0); Num(0); Num(0);
                    Get(Casino.Trouble); Num(why + 1); Op(Add);
                    Sys(TalkScript.SystemWindow); Op(Wait);
                }
                Label("end");
                Sys(TalkScript.PadOn); Num(number); Sys(endCall); Op(Return);
                foreach (var j in jumps) words[j.Key] = (uint)(labels[j.Value] - (j.Key + 1));
                return new Routine { Words = words, Links = links };
            }
        }
    }
}
