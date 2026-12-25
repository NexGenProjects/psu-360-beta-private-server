using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using PsuServer.Generated;
using PsuServer.Servers;

namespace PsuServer.Data
{
    /// <summary>
    /// Casino Voloyal's games (sheets/casino.json; added 2026-12-23: 'The casino map is supposed to have a lot of things you can do and there not setup').
    /// The beta's program has no slot machine or roulette object, so everything is decided here and the place's script (CasinoScript) asks by work number
    /// (0D04): it sends which machine and how many coins, and gets back what was won. Coins are play money on the account, in bronze.
    /// </summary>
    public sealed partial class Casino
    {
        public const string Place = "full-cz9300";
        // what the script asks for (work numbers); a machine's own number is its bet
        public const int Reels = 30, News = 31, FeverLeft = 32, Pot = 33, Bronze = 40, Silver = 41, Gold = 42, Coins = 43, Trouble = 44, Daily = 50,
            Square = 60, Bet = 61, Seconds = 62, LastNumber = 63, Pick = 64, Pays = 65, PickedSquare = 66, Trade = 70;
        // why a game was refused, by its number in Trouble (CasinoScript.Troubles has the words)
        public const int Closed = 0, TooFar = 1, TooFew = 2, NoSquare = 3, NoBets = 4, TooManyBets = 5, HadToday = 6, BagFull = 7, NoRoom = 8;
        const int Refused = -2, NewsNone = 0, NewsFever = 1, NewsFeverGame = 2, NewsFeverEnd = 3, NewsJackpot = 4;
        const int NoWin = 8, Stops = 21;

        /// <summary>What one player is doing in the casino; gone when they leave the place.</summary>
        sealed class Visit
        {
            public int Trouble, Reels, News, Fever, FeverMachine, Square = -1;
            public readonly string[] Shown = new string[Boxes];     // what their display shows, box by box
            public DateTime ShownAt;
            public SlotState Slot = new SlotState();                // the slot machine they stand before (CasinoSlotView.cs)
            public readonly List<KeyValuePair<int, int>> Bets = new List<KeyValuePair<int, int>>();
        }

        static readonly int[][] Lines = { new[] { 0, 0, 0 }, new[] { -1, -1, -1 }, new[] { 1, 1, 1 }, new[] { -1, 0, 1 }, new[] { 1, 0, -1 } };    // rows from the middle: middle, top, bottom, the two diagonals
        static readonly int[] LinesFor = { 0, 1, 3, 5 };
        static readonly RandomNumberGenerator random = RandomNumberGenerator.Create();
        static readonly List<int[]>[][] stopsFor = AllStops();

        readonly Dictionary<Session, Visit> visits = new Dictionary<Session, Visit>();
        readonly object gate = new object();         // visits, pots and the round; taken inside a player's own lock, never the other way round
        readonly Storage storage;
        readonly string potFile;
        readonly Dictionary<string, double> pots = new Dictionary<string, double>();
        enum Phase { Open, Spin, Rest }
        Phase phase = Phase.Open;
        DateTime phaseEnds = DateTime.UtcNow.AddSeconds(CasinoRules.RouletteOpen);
        int winner = -1, last = -1;
        DateTime phaseBegan = DateTime.UtcNow;
        List<Lobby> floors = new List<Lobby>();                                         // the casinos with somebody in them
        readonly Dictionary<Lobby, HashSet<int>> lit = new Dictionary<Lobby, HashSet<int>>();   // the squares whose light is on in each
        readonly Dictionary<Session, int> leaving = new Dictionary<Session, int>();      // whose display is still to be hidden, and how often
        bool potsChanged;

        public Casino(Storage storage, string dataDir)
        {
            this.storage = storage;
            potFile = Path.Combine(dataDir, "casino-jackpots.json");
            try
            {
                if (File.Exists(potFile))
                    foreach (var p in new JavaScriptSerializer().Deserialize<Dictionary<string, double>>(File.ReadAllText(potFile))) pots[p.Key] = p.Value;
            }
            catch (Exception e) { Log.Warn("casino: the jackpots' file was not read (" + e.Message + "), they start again"); }
        }

        /// <summary>A whole number from 0 up to, not including, most: from the system's own random source, every value as likely.</summary>
        static int Next(int most)
        {
            var b = new byte[4];
            uint limit = uint.MaxValue - uint.MaxValue % (uint)most;
            uint v;
            do { lock (random) random.GetBytes(b); v = BitConverter.ToUInt32(b, 0); } while (v >= limit);
            return (int)(v % (uint)most);
        }

        static int At(int reel, int stop) => CasinoRules.Reels[reel][(stop + Stops) % Stops];

        /// <summary>For 1 to 3 coins and each symbol (8 = no win): the stops that show that one win and no other, so what the reels show is what was drawn.</summary>
        static List<int[]>[][] AllStops()
        {
            var all = new List<int[]>[4][];
            for (int coins = 1; coins <= 3; coins++)
            {
                all[coins] = Enumerable.Range(0, NoWin + 1).Select(_ => new List<int[]>()).ToArray();
                for (int n = 0; n < Stops * Stops * Stops; n++)
                {
                    var s = new[] { n / (Stops * Stops), n / Stops % Stops, n % Stops };
                    var wins = WinsOf(s, coins);
                    if (wins.Count < 2) all[coins][wins.Count == 1 ? wins[0] : NoWin].Add(s);
                }
            }
            return all;
        }

        static List<int> WinsOf(int[] s, int coins)
        {
            var wins = new List<int>();
            for (int l = 0; l < LinesFor[coins]; l++)
            {
                int a = At(0, s[0] + Lines[l][0]);
                if (a == At(1, s[1] + Lines[l][1]) && a == At(2, s[2] + Lines[l][2])) wins.Add(a);
            }
            return wins;
        }

        static int Draw(int coins, bool fever)
        {
            int x = Next(100000);
            foreach (var y in CasinoRules.Symbols)
            {
                x -= (fever ? y.ChanceFever : y.Chance) * coins;
                if (x < 0) return y.Number;
            }
            return NoWin;
        }

        Visit Of(Session s)
        {
            if (!visits.TryGetValue(s, out var v)) visits[s] = v = new Visit();
            return v;
        }

        static bool Near(Session s, float x, float z, float reach)
        {
            double dx = s.Character.X - x, dz = s.Character.Z - z;
            return dx * dx + dz * dz <= reach * reach;
        }

        static int Waiting(Visit v) => v.Bets.Sum(b => b.Value);

        static int No(Visit v, int trouble) { v.Trouble = trouble; return Refused; }

        /// <summary>
        /// One question of the casino's script. The player's own lock is held (every packet's is). Everything is checked here again: the script on the
        /// player's PC only says what they chose.
        /// </summary>
        public int Answer(Session s, int op, int id, int value, Func<uint, string, bool> give)
        {
            int answer = AnswerTo(s, op, id, value, give);
            SlotShow(s);
            return answer;
        }

        int AnswerTo(Session s, int op, int id, int value, Func<uint, string, bool> give)
        {
            if (s.Character == null || s.Account == null || s.Lobby == null || s.Lobby.Map.Id != Place) return -1;
            lock (gate)
            {
                var v = Of(s);
                var a = s.Account;
                bool set = op == 2;
                if (SlotAsked(s, v, set, id, value, out int slot)) return slot;
                if (set && CasinoRules.Machines.Any(m => m.Number == id)) return Spin(s, v, CasinoRules.Machines.First(m => m.Number == id), value);
                switch (id)
                {
                    case Reels: return v.Reels;
                    case News: return v.News;
                    case FeverLeft: return v.Fever;
                    case Pot: case Pot + 1: case Pot + 2: return (int)PotOf(new[] { "bronze", "silver", "gold" }[id - Pot]);
                    case Bronze: return (int)(a.VolCoins % CasinoRules.Silver);
                    case Silver: return (int)(a.VolCoins / CasinoRules.Silver % (CasinoRules.Gold / CasinoRules.Silver));
                    case Gold: return (int)(a.VolCoins / CasinoRules.Gold);
                    case Coins: return (int)a.VolCoins;
                    case Trouble: return v.Trouble;
                    case Seconds: return phase == Phase.Open ? Math.Max(0, (int)(phaseEnds - DateTime.UtcNow).TotalSeconds) : 0;
                    case LastNumber: return last;
                    case Pays: return v.Square < 0 ? 0 : CasinoRules.Squares[v.Square].Pays;
                    case PickedSquare: return v.Square < 0 ? 0 : v.Square;
                    case Daily: return set ? HandOut(s, v) : -1;
                    case Square:
                        v.Square = Standing(s);
                        return v.Square < 0 ? No(v, NoSquare) : v.Square;
                    case Pick:
                        if (!set || value < 0 || value >= CasinoRules.Squares.Length || !NearPerson(s, "reception")) return No(v, TooFar);
                        return v.Square = value;
                    case Bet: return set ? TakeBet(s, v, value) : -1;
                    case Trade: return set ? TradeFor(s, v, value, give) : -1;
                }
                return -1;
            }
        }

        static bool NearPerson(Session s, string role)
        {
            var who = CasinoRules.People.First(p => p.Role == role);
            var o = Zones.LobbyObjects.First(x => x.Id == who.Object);
            return Near(s, o.X, o.Z, CasinoRules.MachineReach);
        }

        static int Standing(Session s)
        {
            int best = -1;
            double least = (double)CasinoRules.SquareReach * CasinoRules.SquareReach;
            foreach (var q in CasinoRules.Squares)
                foreach (var p in q.Spots)
                {
                    double dx = s.Character.X - p[0], dz = s.Character.Z - p[2], d = dx * dx + dz * dz;
                    if (d <= least) { least = d; best = q.Number; }
                }
            return best;
        }

        double PotOf(string kind) => pots.TryGetValue(kind, out var p) ? p : CasinoRules.JackpotStart;

        /// <summary>Takes the coins, draws, pays and saves, all before the reels are shown. The answer is what was won, in bronze.</summary>
        int Spin(Session s, Visit v, CasinoRules.Machine m, int coins)
        {
            var a = s.Account;
            if (coins < 1 || coins > 3 || !Near(s, m.X, m.Z, CasinoRules.MachineReach)) return No(v, TooFar);
            long bet = (long)coins * m.Coin;
            if (a.VolCoins - Waiting(v) < bet) return No(v, TooFew);
            if (v.FeverMachine != m.Number) { v.Fever = 0; v.FeverMachine = m.Number; }       // leaving a machine ends its fever (6DA4DB)
            bool fever = v.Fever > 0;
            int kind = Draw(coins, fever);
            var sets = stopsFor[coins][kind];
            var stop = sets[Next(sets.Count)];
            double pot = Math.Min(CasinoRules.JackpotMost, PotOf(m.CoinName) + coins * CasinoRules.JackpotShare / 100.0);
            long won = 0;
            v.News = NewsNone;
            if (fever) v.Fever--;
            if (kind != NoWin)
            {
                var y = CasinoRules.Symbols[kind];
                if (fever && kind == 0)
                {
                    won = (long)Math.Floor(pot) * m.Coin;
                    pot = pot - Math.Floor(pot) + CasinoRules.JackpotStart;
                    v.News = NewsJackpot;
                }
                else won = (long)(fever ? y.PaysFever : y.Pays) * m.Coin;
                if (y.Fever && !(fever && kind == 0)) { v.Fever = CasinoRules.FeverGames; if (v.News == NewsNone) v.News = NewsFever; }
            }
            if (v.News == NewsNone && fever) v.News = v.Fever > 0 ? NewsFeverGame : NewsFeverEnd;
            pots[m.CoinName] = pot;
            potsChanged = true;
            a.VolCoins = Math.Min(CasinoRules.MostCoins, a.VolCoins - bet + won);
            v.Reels = 0;
            for (int row = 0; row < 3; row++)
                for (int reel = 0; reel < 3; reel++) v.Reels |= At(reel, stop[reel] + row - 1) << 3 * (row * 3 + reel);
            storage.Save(a);
            SlotDrawn(v, m, coins, stop, kind, won);
            if (won >= 1000 || v.News == NewsJackpot || v.News == NewsFever)
                Log.Info(s.Character.Name + " won " + won + " bronze on a " + m.CoinName + " slot machine" + (v.News == NewsJackpot ? ": the jackpot" : v.News == NewsFever ? ", fever" : ""));
            return (int)won;
        }

        void SavePots()
        {
            potsChanged = false;
            try { File.WriteAllText(potFile, new JavaScriptSerializer().Serialize(pots)); }
            catch (Exception e) { Log.Warn("casino: the jackpots were not saved (" + e.Message + ")"); }
        }

        int HandOut(Session s, Visit v)
        {
            var a = s.Account;
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (!NearPerson(s, "coins")) return No(v, TooFar);
            if (a.CoinsDay == today) return No(v, HadToday);
            if (a.VolCoins >= CasinoRules.MostCoins) return No(v, NoRoom);
            a.CoinsDay = today;
            a.VolCoins = Math.Min(CasinoRules.MostCoins, a.VolCoins + CasinoRules.DailyCoins);
            storage.Save(a);
            Log.Info(s.Character.Name + " got today's " + CasinoRules.DailyCoins + " Vol Coins (" + a.VolCoins + ")");
            return CasinoRules.DailyCoins;
        }

        int TakeBet(Session s, Visit v, int coins)
        {
            if (v.Square < 0) return No(v, NoSquare);
            if (!NearPerson(s, "reception") && Standing(s) != v.Square) return No(v, NoSquare);
            if (phase != Phase.Open || phaseEnds <= DateTime.UtcNow) return No(v, NoBets);
            if (coins < 1 || coins > CasinoRules.RouletteMostBet) return No(v, TooFew);
            if (v.Bets.Count >= CasinoRules.RouletteMostBets) return No(v, TooManyBets);
            if (s.Account.VolCoins - Waiting(v) < coins) return No(v, TooFew);
            v.Bets.Add(new KeyValuePair<int, int>(v.Square, coins));
            return Math.Max(1, (int)(phaseEnds - DateTime.UtcNow).TotalSeconds) + CasinoRules.RouletteSpin;
        }

        int TradeFor(Session s, Visit v, int number, Func<uint, string, bool> give)
        {
            var a = s.Account;
            var prize = CasinoRules.Prizes.FirstOrDefault(p => p.Number == number);
            if (prize == null || !NearPerson(s, "prizes")) return No(v, TooFar);
            if (a.VolCoins - Waiting(v) < prize.Price) return No(v, TooFew);
            if (!give(prize.Code, prize.Name)) return No(v, BagFull);
            a.VolCoins -= prize.Price;
            storage.Save(a);
            Log.Info(s.Character.Name + " traded " + prize.Price + " Vol Coins for " + prize.Name + " (" + a.VolCoins + " left)");
            return 1;
        }

        /// <summary>
        /// Once a second: the roulette's round. Bets are only promised until it closes; then the number is drawn and each player's bets are taken and paid
        /// at once, so nobody who leaves during the spin loses a win. The number is told when the light would stop. Nobody in the casino: nothing to do.
        /// </summary>
        public void Tick(List<Session> online)
        {
            Phase now;
            List<Session> here;
            lock (gate)
            {
                here = online.Where(s => s.Character != null && s.Lobby != null && s.Lobby.Map.Id == Place).ToList();
                foreach (var gone in visits.Keys.Where(s => !here.Contains(s)).ToList()) { visits.Remove(gone); leaving[gone] = HideTimes; }
                floors = here.Select(s => s.Lobby).Distinct().ToList();
                foreach (var s in here) Of(s);
            }
            Display(online, here);
            lock (gate)
            {
                if (DateTime.UtcNow < phaseEnds) return;
                phase = phase == Phase.Open ? Phase.Spin : phase == Phase.Spin ? Phase.Rest : Phase.Open;
                phaseEnds = DateTime.UtcNow.AddSeconds(phase == Phase.Open ? CasinoRules.RouletteOpen : phase == Phase.Spin ? CasinoRules.RouletteSpin : CasinoRules.RouletteRest);
                phaseBegan = DateTime.UtcNow;
                if (phase == Phase.Spin) winner = Next(37);
                if (phase == Phase.Rest)
                {
                    last = winner;
                    past.Add(winner);
                    if (past.Count > Past) past.RemoveAt(0);
                }
                now = phase;
                if (potsChanged) SavePots();
                if (here.Count == 0) return;
            }
            foreach (var s in here)
                lock (s)
                {
                    if (s.Character == null || s.Account == null || s.Lobby == null || s.Lobby.Map.Id != Place) continue;
                    string say = null;
                    lock (gate)
                    {
                        var v = Of(s);
                        if (now == Phase.Spin && v.Bets.Count > 0) { Settle(s, v); say = "Roulette: no more bets! The light is running..."; }
                        else if (now == Phase.Rest && told.TryGetValue(s, out var result)) { say = result; told.Remove(s); }
                        else if (now == Phase.Rest && OnTheFloor(s)) say = "Roulette: " + CasinoRules.Squares[winner].Label + "!";
                    }
                    if (say != null) Lobby.Say(s, say);
                }
            lock (gate) if (now == Phase.Open) foreach (var s in told.Keys.Where(s => !here.Contains(s)).ToList()) told.Remove(s);
        }

        const int HideTimes = 5, ShowAgain = 10, Boxes = 7, Past = 7;
        static readonly byte[] NoName = new byte[WorkNumberAnswer.NameSize];
        readonly List<int> past = new List<int>();          // the last numbers, oldest first

        // how wide the game's letters ' ' to '~' are at its usual size (the font's table at 828F7F04, 2 added by 821BC548), and the dot of the coins
        static readonly byte[] Wide = { 6, 7, 8, 11, 11, 9, 12, 6, 7, 7, 8, 11, 6, 8, 6, 7, 11, 11, 11, 11, 11, 11, 11, 11, 11, 11, 7, 7, 11, 11, 11, 11, 14, 11, 11, 12, 13, 11, 10, 13, 13, 5, 7, 11, 10, 15, 12, 13, 11, 13, 12, 11, 10, 12, 11, 15, 11, 10, 11, 7,
            7, 7, 11, 8, 7, 10, 10, 9, 10, 10, 5, 10, 10, 5, 5, 9, 5, 14, 10, 10, 10, 10, 6, 9, 6, 10, 9, 13, 8, 9, 9, 7, 6, 7, 8 };
        const char Dot = '\u25CF';
        const string White = "\uF800", Red = "\uF801", Green = "\uF802", SilverMark = "\uF804", GoldMark = "\uF805", BronzeMark = "\uF806", Black = "\uF80F";
        static readonly KeyValuePair<char, int>[] Gaps = { new KeyValuePair<char, int>('\u2003', 18), new KeyValuePair<char, int>('\u2002', 10), new KeyValuePair<char, int>(' ', 8) };

        public static int WidthOf(string text) => text.Sum(c => c == Dot || c == '\u2003' ? 18 : c == '\u2002' ? 10 : c >= ' ' && c <= '~' ? Wide[c - ' '] + 2 : 0);

        /// <summary>Spaces as near to that many pixels as the game's three kinds allow.</summary>
        static string Gap(int pixels)
        {
            string best = "";
            int miss = Math.Abs(pixels);
            for (int a = 0; a * 18 <= pixels + 8; a++)
                for (int b = 0; b < 4; b++)
                    for (int c = 0; c < 4; c++)
                        if (Math.Abs(a * 18 + b * 10 + c * 8 - pixels) < miss) { miss = Math.Abs(a * 18 + b * 10 + c * 8 - pixels); best = new string('\u2003', a) + new string('\u2002', b) + new string(' ', c); }
            return best;
        }

        /// <summary>Coins as the online game writes them (PSUC.exe 6CCE50): a yellow, a silver and an orange dot with two digits each.</summary>
        static string Money(long coins) => GoldMark + Dot + White + (coins / 10000).ToString("00") + SilverMark + Dot + White + (coins / 100 % 100).ToString("00") + BronzeMark + Dot + White + (coins % 100).ToString("00");

        static string NameOf(int square) => square < Fields ? square.ToString() : new[] { "1-12", "13-24", "25-36", "Red", "Black" }[square - Fields];

        sealed class Box { public bool On; public float X, Y, W, H; public string Text = ""; public string Key => On + "|" + X + "|" + Y + "|" + W + "|" + H + "|" + Text; }

        /// <summary>
        /// What a player sees at the top right (added 2026-12-24, from the user's pictures of the online game): their coins; under them the last seven numbers,
        /// red for odd, black for even, green for 0; under those their bets of this round. Places and sizes in the game's own pixels (1280 x 720): all three end
        /// at 1185, 4 or 5 apart, as measured in the game's code (a frame stands 48 right of and 18 below where it is put).
        /// </summary>
        Box[] BoxesOf(Account account, Visit v)
        {
            const int right = 1185, coinsWide = 171, wide = 277, inner = 269, line = 18, frameX = 48, frameY = 18, top = 121;
            var boxes = Enumerable.Range(0, Boxes).Select(_ => new Box()).ToArray();
            string money = Money(Math.Max(0, account.VolCoins - Waiting(v)));
            boxes[0] = new Box { On = true, X = right - coinsWide - 16, Y = 86, W = coinsWide, Text = Gap(coinsWide + 1 - WidthOf(money)) + money };
            if (past.Count > 0)
            {
                const int step = 36;
                string text = "";
                for (int i = 0; i < past.Count; i++)
                {
                    string n = past[i].ToString();
                    text += Gap(inner - (past.Count - 1 - i) * step - WidthOf(n) - WidthOf(text)) + (past[i] == 0 ? Green : past[i] % 2 == 1 ? Red : Black) + n;
                }
                boxes[1] = new Box { On = true, X = right - wide - frameX, Y = top - frameY, W = wide, H = line + 20, Text = text };
            }
            if (v.Bets.Count > 0)
                boxes[2] = new Box
                {
                    On = true, X = right - wide - frameX, Y = top + (past.Count > 0 ? line + 24 : 0) - frameY, W = wide, H = line * v.Bets.Count + 20,
                    Text = string.Join("\n", v.Bets.Select(b => White + NameOf(b.Key) + Gap(inner - WidthOf(Money(b.Value)) - WidthOf(NameOf(b.Key))) + Money(b.Value))),
                };
            SlotBoxes(account, v, boxes);
            return boxes;
        }

        /// <summary>A box as the display's patch reads it (tools/coin_patch.py): 0D04 with the kind no script uses, the box and whether it shows, and from +0x48 on, big-endian, its place, size and words.</summary>
        static byte[] Message(Session s, int box, Box b)
        {
            const int body = 0x48;
            var head = WorkNumberAnswer.Build(s.Lid, s.Gid, NoName, CasinoRules.CounterKind, (byte)box, (byte)(b.On ? 1 : 0), 0, 0, uint.MaxValue);
            var p = new byte[(body + 16 + 2 * b.Text.Length + 2 + 3) & ~3];
            Array.Copy(head, p, head.Length);
            Array.Copy(BitConverter.GetBytes(p.Length), p, 4);
            int at = body;
            foreach (float f in new[] { b.X, b.Y, b.W, b.H }) { var x = BitConverter.GetBytes(f); Array.Reverse(x); Array.Copy(x, 0, p, at, 4); at += 4; }
            System.Text.Encoding.BigEndianUnicode.GetBytes(b.Text).CopyTo(p, at);
            return p;
        }

        /// <summary>
        /// Sends what changed of the display, and all of it again every few seconds, because boxes made while the place still loads go with the old one; hides
        /// it for whoever left, a few seconds long for the same reason.
        /// </summary>
        void Display(List<Session> online, List<Session> here)
        {
            var send = new List<KeyValuePair<Session, byte[]>>();
            lock (gate)
            {
                foreach (var s in here)
                {
                    leaving.Remove(s);
                    var account = s.Account;
                    if (account == null) continue;
                    var v = Of(s);
                    bool again = DateTime.UtcNow >= v.ShownAt.AddSeconds(ShowAgain);
                    if (again) v.ShownAt = DateTime.UtcNow;
                    var boxes = BoxesOf(account, v);
                    for (int i = 0; i < Boxes; i++)
                    {
                        if (!again && v.Shown[i] == boxes[i].Key) continue;
                        v.Shown[i] = boxes[i].Key;
                        send.Add(new KeyValuePair<Session, byte[]>(s, Message(s, i, boxes[i])));
                    }
                }
                foreach (var s in leaving.Keys.ToList())
                {
                    if (online.Contains(s)) for (int i = 0; i < Boxes; i++) send.Add(new KeyValuePair<Session, byte[]>(s, Message(s, i, new Box())));
                    if (--leaving[s] <= 0 || !online.Contains(s)) leaving.Remove(s);
                }
            }
            foreach (var x in send) x.Key.Conn.Send(x.Value, false);
        }

        /// <summary>Milliseconds between two steps of the roulette's lights.</summary>
        public const int LightStep = 100;
        const int LightFlags = 0x20, Fields = 37, Tail = 3, Laps = 6;    // square n's light waits for map flag 0x20 + n (lobby_objects casino-light-n); 37 on are the dozens and colours
        const double Closing = 5;

        /// <summary>
        /// The roulette's running light, as the online game walks it (PSUC.exe; added 2026-12-24: 'the roulette in the middle of the map is not moving'):
        /// one lap of the numbers while bets are taken (6DAE20), the fields blinking in the last seconds (6DB010), then six laps and on to the winner,
        /// ever slower, with two lights behind it (6DB110: start + way x t - 222 (1 - t)^2, the followers 0.03 s of 15 late), then the winner and the fields
        /// it pays blink (6DB400, 6DB490).
        /// </summary>
        public static HashSet<int> LightsAt(bool open, bool spin, double t, double length, int from, int winner)
        {
            var on = new HashSet<int>();
            int Wrap(double p) => (((int)Math.Floor(p) % Fields) + Fields) % Fields;
            bool beat = (int)(t / 0.5) % 2 == 0;
            t = Math.Max(0, Math.Min(t, length));
            if (open)
            {
                on.Add(Wrap(from + Fields * t / length));
                if (t >= length - Closing && beat) for (int f = Fields; f < CasinoRules.Squares.Length; f++) on.Add(f);
            }
            else if (spin)
            {
                int way = (winner - from + Fields) % Fields;
                for (int i = 0; i < Tail; i++)
                {
                    double at = Math.Max(0, t / length - i * 0.03 / 15), left = 1 - at;
                    on.Add(at >= 1 ? winner : Wrap(from + way * at - Laps * Fields * left * left + 1e-6));
                }
            }
            else if (beat && winner >= 0)
                foreach (var q in CasinoRules.Squares.Where(q => q.Wins.Contains(winner))) on.Add(q.Number);
            return on;
        }

        /// <summary>Ten times a second: puts the lights that changed on and off, in every casino with somebody in it.</summary>
        public void RunLights()
        {
            var work = new List<Tuple<Lobby, List<int>, List<int>>>();
            lock (gate)
            {
                foreach (var gone in lit.Keys.Where(x => !floors.Contains(x)).ToList()) { work.Add(Tuple.Create(gone, new List<int>(), lit[gone].Select(n => LightFlags + n).ToList())); lit.Remove(gone); }
                if (floors.Count > 0)
                {
                    var on = LightsAt(phase == Phase.Open, phase == Phase.Spin, (DateTime.UtcNow - phaseBegan).TotalSeconds, (phaseEnds - phaseBegan).TotalSeconds, Math.Max(0, last), winner);
                    foreach (var floor in floors)
                    {
                        if (!lit.TryGetValue(floor, out var was)) was = new HashSet<int>();
                        work.Add(Tuple.Create(floor, on.Except(was).Select(n => LightFlags + n).ToList(), was.Except(on).Select(n => LightFlags + n).ToList()));
                        lit[floor] = on;
                    }
                }
            }
            foreach (var w in work.Where(w => w.Item2.Count + w.Item3.Count > 0)) w.Item1.Lights(w.Item2, w.Item3);
        }

        readonly Dictionary<Session, string> told = new Dictionary<Session, string>();       // each bettor's result, said when the light stops

        static bool OnTheFloor(Session s) => Near(s, 0, 0, 240);

        void Settle(Session s, Visit v)
        {
            long bet = Waiting(v), won = v.Bets.Where(b => CasinoRules.Squares[b.Key].Wins.Contains(winner)).Sum(b => (long)b.Value * CasinoRules.Squares[b.Key].Pays);
            v.Bets.Clear();
            s.Account.VolCoins = Math.Min(CasinoRules.MostCoins, Math.Max(0, s.Account.VolCoins - bet + won));
            storage.Save(s.Account);
            told[s] = "Roulette: " + CasinoRules.Squares[winner].Label + "! " + (won > 0 ? "You win " + won.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " coins." : "No win this time.");
            Log.Info(s.Character.Name + " bet " + bet + " at roulette, " + CasinoRules.Squares[winner].Label + ", won " + won + " (" + s.Account.VolCoins + " coins)");
        }

        public void Stop() { lock (gate) if (potsChanged) SavePots(); }
    }
}
