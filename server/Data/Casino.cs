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
    public sealed class Casino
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
            if (s.Character == null || s.Account == null || s.Lobby == null || s.Lobby.Map.Id != Place) return -1;
            lock (gate)
            {
                var v = Of(s);
                var a = s.Account;
                bool set = op == 2;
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
                foreach (var gone in visits.Keys.Where(s => !here.Contains(s)).ToList()) visits.Remove(gone);
                if (DateTime.UtcNow < phaseEnds) return;
                phase = phase == Phase.Open ? Phase.Spin : phase == Phase.Spin ? Phase.Rest : Phase.Open;
                phaseEnds = DateTime.UtcNow.AddSeconds(phase == Phase.Open ? CasinoRules.RouletteOpen : phase == Phase.Spin ? CasinoRules.RouletteSpin : CasinoRules.RouletteRest);
                if (phase == Phase.Spin) winner = Next(37);
                if (phase == Phase.Rest) last = winner;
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
