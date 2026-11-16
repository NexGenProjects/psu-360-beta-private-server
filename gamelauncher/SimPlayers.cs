using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using GameLauncher.Generated;

namespace GameLauncher
{
    /// <summary>
    /// The launcher's "Simulate players" option (creator 2026-11-16): fake players that talk to this PC's server as the Xbox game does, the way the
    /// practice players do (tools/sixbot.py, tools/grindbot.py). They connect SimPlan.StartDelaySeconds after the server starts, each makes its own
    /// character the first time (its own name and class, sheets/sim_players.json), then loops: a mission (Unsafe Passage, Mad Creatures, Plains Overlord)
    /// from its counter through every block and out of the last door, a weapon and a grinder from Parum's GRM shop, and a grind in the Grinder Room.
    /// </summary>
    public sealed class SimPlayers
    {
        readonly List<SimPlayer> players = new List<SimPlayer>();
        readonly Action<string> say;
        volatile bool stopping;
        Thread starter;
        System.Threading.Timer summary;
        /// <summary>Up to this many, every line shows in the launcher; above it the launcher shows a summary every 30 s (sim-players.log has every line).</summary>
        const int ShowEveryLineUpTo = 12, SummaryMs = 30000, StackBytes = 256 * 1024;
        int count;

        public SimPlayers(Action<string> say) { this.say = say; }

        public bool Running => starter != null && !stopping;

        public void Start(int count, string host, int loginPort, int gamePort)
        {
            Stop();
            stopping = false;
            count = Math.Max(1, Math.Min(SimPlan.MostPlayers, count));
            this.count = count;
            say("Simulated players: " + count + " will connect in " + SimPlan.StartDelaySeconds / 60.0 + " minutes" + (count > ShowEveryLineUpTo ? " (a summary here every 30 s; every line in sim-players.log)." : "."));
            starter = new Thread(() =>
            {
                if (!Wait(SimPlan.StartDelaySeconds * 1000)) return;
                for (int n = 1; n <= count && !stopping; n++)
                {
                    var p = new SimPlayer(n, host, loginPort, gamePort, line => Log(line), () => stopping);
                    lock (players) players.Add(p);
                    new Thread(p.Run, StackBytes) { IsBackground = true, Name = "sim " + n }.Start();
                    if (n == 1 && count > ShowEveryLineUpTo) summary = new System.Threading.Timer(_ => Summary(), null, SummaryMs, SummaryMs);
                    if (!Wait(SimPlan.BetweenMs)) return;
                }
            }) { IsBackground = true, Name = "sim starter" };
            starter.Start();
        }

        public void Stop()
        {
            if (starter == null) return;
            stopping = true;
            summary?.Dispose();
            summary = null;
            lock (players) { foreach (var p in players) p.Close(); players.Clear(); }
            starter = null;
            say("Simulated players stopped.");
        }

        bool Wait(int ms)
        {
            for (int t = 0; t < ms && !stopping; t += 250) Thread.Sleep(250);
            return !stopping;
        }

        readonly object logLock = new object();
        void Summary()
        {
            List<SimPlayer> all;
            lock (players) all = players.ToList();
            var doing = all.GroupBy(p => p.Doing).OrderByDescending(g => g.Count()).Select(g => g.Count() + " " + g.Key);
            say("Simulated players: " + all.Count + " of " + count + " started: " + string.Join(", ", doing) + ".");
        }

        void Log(string line)
        {
            if (count <= ShowEveryLineUpTo) say(line);
            try { lock (logLock) File.AppendAllText(Path.Combine(Paths.DataDir, "sim-players.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + Environment.NewLine); } catch { }
        }
    }

    sealed class ServerFull : Exception { }

    /// <summary>One simulated player: its connection, what the server last said about its bag and Meseta, and the loop of what it does.</summary>
    sealed class SimPlayer
    {
        const int StepMs = 400;     // a walking step every 0.4 s (thousands a second with 1,000 of them)
        const int ItemsAt = 0x2C + 0x144, ItemSize = 0x24, Buy = 2, OpenList = 1, LeaveCounter = 5, GrindAction = 8;
        readonly int n, loginPort, gamePort;
        readonly string host, name, xuid;
        readonly int job;
        readonly Action<string> log;
        readonly Func<bool> stopping;
        readonly Random rnd;
        Socket g;
        bool held;
        byte[] bag;
        long meseta = -1;
        int round, fails;
        ushort lid;
        float x, y, z;
        readonly List<byte[]> drops = new List<byte[]>();
        /// <summary>What it is doing now, for the launcher's summary.</summary>
        public volatile string Doing = "connecting";

        public SimPlayer(int n, string host, int loginPort, int gamePort, Action<string> log, Func<bool> stopping)
        {
            this.n = n; this.host = host; this.loginPort = loginPort; this.gamePort = gamePort; this.log = log; this.stopping = stopping;
            int lap = (n - 1) / SimPlan.Names.Length;
            name = SimPlan.Names[(n - 1) % SimPlan.Names.Length] + (lap > 0 ? (lap + 1).ToString() : "");
            job = SimPlan.Jobs[(n - 1) % SimPlan.Jobs.Length];
            xuid = SimPlan.XuidPrefix + (n & 0xFFF).ToString("x3");
            rnd = new Random(n * 7919 + Environment.TickCount);
        }

        void Say(string what) => log(name + ": " + what);

        public void Close() { try { g?.Close(); } catch { } }

        public void Run()
        {
            while (!stopping())
            {
                try
                {
                    Login();
                    fails = 0;
                    while (!stopping())
                    {
                        var m = SimPlan.Missions[(n - 1 + round) % SimPlan.Missions.Length];
                        Step("walking around", Linger);
                        Step("in " + m.Title, () => Mission(m));
                        Step("walking around", Linger);
                        Step("shopping", Shopping);
                        Step("grinding", Grinding);
                        round++;
                    }
                }
                catch (ServerFull)
                {
                    Doing = "waiting (server full)";
                    Close();
                    Pause(60000, 90000);
                }
                catch (Exception e) when (!(e is ThreadAbortException))
                {
                    if (stopping()) break;
                    Doing = "reconnecting";
                    // a busy server: each failure in a row waits longer (30 s, 1, 2, then 4 minutes), spread out so they don't all come back at once
                    int wait = 30000 << Math.Min(3, fails++);
                    Say("lost the server (" + e.Message + "), trying again in " + wait / 1000 + " s");
                    Close();
                    Pause(wait, wait * 2);
                }
            }
            Close();
        }

        /// <summary>One thing in the loop: a failure there sends the player back to the Colony and on to the next thing; a lost connection logs in again.</summary>
        void Step(string what, Action act)
        {
            if (stopping()) return;
            Doing = what;
            try { act(); }
            catch (SocketException) { throw; }
            catch (IOException) { throw; }
            catch (ObjectDisposedException) { throw; }
            catch (Exception e)
            {
                Say(what + " stopped: " + e.Message);
                Settle();
                Colony();
            }
            Pause(2000, 6000);
        }

        void Pause(int lo, int hi)
        {
            int ms = rnd.Next(lo, hi + 1);
            for (int t = 0; t < ms && !stopping(); t += 250) Thread.Sleep(250);
        }

        // ---------- talking to the server ----------

        static byte[] Packet(int cat, int sub, int size, int chan = 2)
        {
            var p = new byte[size];
            BitConverter.GetBytes(size).CopyTo(p, 0);
            p[4] = (byte)cat; p[5] = (byte)sub; p[6] = (byte)chan;
            return p;
        }

        static string Cmd(byte[] p) => p[4].ToString("X2") + p[5].ToString("X2");
        static void U16(byte[] p, int at, int v) => BitConverter.GetBytes((ushort)v).CopyTo(p, at);
        static void U32(byte[] p, int at, uint v) => BitConverter.GetBytes(v).CopyTo(p, at);
        static void F32(byte[] p, int at, float v) => BitConverter.GetBytes(v).CopyTo(p, at);
        static uint R32(byte[] p, int at) => BitConverter.ToUInt32(p, at);

        static byte[] Exact(Socket s, int count)
        {
            var b = new byte[count];
            int have = 0;
            while (have < count)
            {
                int got = s.Receive(b, have, count - have, SocketFlags.None);
                if (got <= 0) throw new IOException("the server closed the connection");
                have += got;
            }
            return b;
        }

        static byte[] Frame(Socket s)
        {
            var head = Exact(s, 8);
            int size = BitConverter.ToInt32(head, 0);
            if (size < 8 || size > 0x100000) throw new IOException("a message of " + size + " bytes");
            var p = new byte[size];
            head.CopyTo(p, 0);
            if (size > 8) Exact(s, size - 8).CopyTo(p, 8);
            return p;
        }

        /// <summary>One whole message: 0B frames are pieces of a big one (the bag), put back together.</summary>
        static byte[] Message(Socket s)
        {
            byte[] built = null;
            int have = 0;
            while (true)
            {
                var p = Frame(s);
                if (p[4] != 0x0B) return p;
                int total = (int)R32(p, 8), at = (int)R32(p, 12);
                if (at == 0 || built == null) { built = new byte[total]; have = 0; }
                Array.Copy(p, 16, built, at, Math.Min(p.Length - 16, total - at));
                have += p.Length - 16;
                if (have >= total) return built;
            }
        }

        readonly Queue<string> reloads = new Queue<string>();

        /// <summary>Every message read goes through here: keep-alives answered, Meseta and the bag kept, a trip noted.</summary>
        byte[] Read(int timeoutMs)
        {
            g.ReceiveTimeout = timeoutMs;
            byte[] p;
            try { p = Message(g); }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut) { return null; }
            string c = Cmd(p);
            if (c == "022D") g.Send(Packet(2, 0x2E, 60));
            else if (c == "0115" && p.Length >= 0x38 + 0x18) meseta = R32(p, 0x38 + 0x14);
            else if (c == "0230") held = false;             // a trip: the game makes a new player, with an empty bag
            else if (c == "0A06") held = true;
            else if (c == "0A0A") bag = p;
            else if (c == "0200" && p.Length >= 0x2E) lid = BitConverter.ToUInt16(p, 0x2C);
            else if (c == "0A02" && p.Length >= 0x94) lock (drops) drops.Add(p);
            return p;
        }

        byte[] Until(string want, int timeoutMs = 10000)
        {
            var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true)
            {
                int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0) throw new TimeoutException("no " + want + " from the server");
                var p = Read(left);
                if (p == null) throw new TimeoutException("no " + want + " from the server");
                if (Cmd(p) == want) return p;
                if (Cmd(p) == "021B") reloads.Enqueue("021B");
            }
        }

        void Send(byte[] p) => g.Send(p);

        /// <summary>The rest of a trip after 021B: 021C, the place, then 0815 (0814 in a mission) as the game says it loaded.</summary>
        void Arrive(bool mission = false)
        {
            reloads.Clear();                                // this answers any trip the server asked for
            Send(Packet(2, 0x1C, 44));
            Until("0236");
            Loaded(mission);
        }

        void Loaded(bool mission = false)
        {
            bool before = held;
            Send(Packet(8, mission ? 0x14 : 0x15, 44));
            if (!before) Until("0A06");
            if (mission) Until("1202");
        }

        /// <summary>Waits a moment and takes any reload the server sends (after shopping and grinding the server reloads the spot so the bag is right).</summary>
        void Settle(int quietMs = 3000)
        {
            var end = DateTime.UtcNow.AddMilliseconds(quietMs);
            while (DateTime.UtcNow < end || reloads.Count > 0)
            {
                if (reloads.Count > 0) { reloads.Clear(); Arrive(); end = DateTime.UtcNow.AddMilliseconds(1500); continue; }
                int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0) break;
                var p = Read(left);
                if (p != null && Cmd(p) == "021B") reloads.Enqueue("021B");
            }
        }

        void Chat(string text)
        {
            var q = Packet(3, 4, 0x60 + 2 * text.Length);
            q[0x3F] = (byte)text.Length;
            Encoding.Unicode.GetBytes(text).CopyTo(q, 0x44);
            Send(q);
        }

        /// <summary>/colony: a trip to the Colony's arrival spot. Already in the Colony, the server sends nothing (ChatCommand), so no trip means it is there.</summary>
        void Colony()
        {
            Chat("/colony");
            try { Until("021B", 4000); }
            catch (TimeoutException) { return; }
            Arrive();
        }

        /// <summary>Walks onto a door's spot and takes the trip it starts.</summary>
        void Trip(float[] at)
        {
            var q = Packet(5, 3, 0x70);
            F32(q, 0x44, at[0]); F32(q, 0x48, at[1]); F32(q, 0x4C, at[2]);
            Send(q);
            Until("021B");
            reloads.Clear();
            Arrive();
        }

        void Walk(float x, float y, float z)
        {
            var q = Packet(5, 3, 0x70);
            F32(q, 0x44, x); F32(q, 0x48, y); F32(q, 0x4C, z);
            Send(q);
        }

        /// <summary>Walks about the Colony's arrival spot for a while, as a player standing around in town does: the game's 0503 with its number, facing and place, so others see it walk.</summary>
        void Linger()
        {
            Colony();
            float cx = SimPlan.WalkArea[0], cy = SimPlan.WalkArea[1], cz = SimPlan.WalkArea[2], r = SimPlan.WalkArea[3];
            x = cx; y = cy; z = cz;
            var end = DateTime.UtcNow.AddSeconds(rnd.Next(SimPlan.LingerLo, SimPlan.LingerHi + 1));
            while (DateTime.UtcNow < end && !stopping())
            {
                double a = rnd.NextDouble() * 2 * Math.PI, d = Math.Sqrt(rnd.NextDouble()) * r;
                float tx = cx + (float)(Math.Cos(a) * d), tz = cz + (float)(Math.Sin(a) * d);
                while (!stopping() && DateTime.UtcNow < end)
                {
                    float dx = tx - x, dz = tz - z, left = (float)Math.Sqrt(dx * dx + dz * dz), step = SimPlan.WalkSpeed * StepMs / 1000f;
                    if (left < 1) break;
                    float nx = left <= step ? tx : x + dx / left * step, nz = left <= step ? tz : z + dz / left * step;
                    Move(nx, cy, nz, Math.Atan2(dx, dz));
                    Drain(StepMs);
                }
                Drain(rnd.Next(500, 4000));                    // stands a moment, then walks somewhere else
            }
        }

        void Move(float nx, float ny, float nz, double heading)
        {
            var q = Packet(5, 3, 100, 1);
            BitConverter.GetBytes(lid).CopyTo(q, 8);
            q[0x34] = 8;
            U16(q, 0x36, (int)((heading % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI) / (2 * Math.PI) * 65536) & 0xFFFF);
            F32(q, 0x38, x); F32(q, 0x3C, y); F32(q, 0x40, z);
            F32(q, 0x44, nx); F32(q, 0x48, ny); F32(q, 0x4C, nz);
            U32(q, 0x50, 1100000); U32(q, 0x58, 1);
            Send(q);
            x = nx; y = ny; z = nz;
        }

        /// <summary>Reads what comes for a while (keep-alives, others moving), taking a reload if the server sends one.</summary>
        void Drain(int ms)
        {
            var end = DateTime.UtcNow.AddMilliseconds(ms);
            while (true)
            {
                int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0) break;
                var p = Read(left);
                if (p == null) break;
                if (Cmd(p) == "021B") { reloads.Clear(); Arrive(); }
            }
        }

        // ---------- logging in ----------

        void Login()
        {
            held = false; bag = null; meseta = -1;
            uint gid, key;
            using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                s.ReceiveTimeout = 10000;
                s.Connect(host, loginPort);
                Message(s);
                var q = Packet(2, 0x19, 100);
                Encoding.ASCII.GetBytes("X" + xuid).CopyTo(q, 0x2C);
                s.Send(q);
                var p = Message(s);
                gid = R32(p, 0x2C); key = R32(p, 0x30);
            }
            g = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            g.Connect(host, gamePort);
            g.ReceiveTimeout = 10000;
            Message(g);
            var auth = Packet(2, 0x0D, 60);
            U32(auth, 0x2C, gid); U32(auth, 0x30, key);
            Send(auth);
            if (Cmd(Message(g)) == "0223") throw new ServerFull();       // AuthResult instead of AccountFlags: the server has its most players
            Doing = "logging in";
            Send(Packet(0x0D, 6, 48));                      // the character screen asks for the list
            var list = Until("0D03");
            bool made = list.Length > 0x31 && list[0x30 + 1] == 1;
            if (!made)
            {
                var block = Convert.FromBase64String(SimPlan.Template);
                var nameBytes = Encoding.Unicode.GetBytes(name);
                Array.Copy(nameBytes, 0, block, 0, Math.Min(nameBytes.Length, 0x3E));
                block[0x42] = (byte)job;
                var q = Packet(0x0D, 2, 324);
                block.CopyTo(q, 0x30);
                Send(q);
                Say("made a new character, " + name + " the " + SimPlan.JobNames[(n - 1) % SimPlan.JobNames.Length]);
            }
            Send(Packet(2, 0x0B, 52));
            Until("0A0A");
            Arrive();
            x = SimPlan.WalkArea[0]; y = SimPlan.WalkArea[1]; z = SimPlan.WalkArea[2];
            Say("logged in");
            Settle(1500);
            Colony();
        }

        // ---------- missions ----------

        void Warp(uint quest, int zone, int map, int entry)
        {
            var q = Packet(8, 7, 60);
            U32(q, 0x2C, quest);
            U16(q, 0x30, zone); U16(q, 0x32, map); U16(q, 0x34, entry);
            Send(q);
            Until("0236");
        }

        void Mission(SimMission m)
        {
            var q = Packet(8, 0x11, 60);                     // through the counter's door
            q[0x2C] = 1;
            U16(q, 0x2E, m.Door[0]); U16(q, 0x30, m.Door[1]); U16(q, 0x32, m.Door[2]); U32(q, 0x34, (uint)m.Counter);
            Send(q);
            Until("0236");
            Loaded();
            Send(Packet(0xC, 5, 48));
            Until("0C06");
            Pause(1500, 3000);
            var start = Packet(0xC, 1, 48);
            U32(start, 0x2C, m.Quest);
            Send(start);
            var ok = Until("0C02");
            if (ok[0x2C] != 0) throw new Exception("the counter would not start " + m.Title + " (answer " + ok[0x2C] + ")");
            Warp(m.Quest, 0xFFFF, 0xFFFF, 0xFFFF);
            Loaded(true);
            Say("started " + m.Title);
            int downed = Fight();
            for (int b = 1; b < m.Blocks.Length && !stopping(); b++)
            {
                PickUpMeseta();
                Warp(m.Quest, m.Blocks[b][0], m.Blocks[b][1], 0);
                Loaded(true);
                downed += Fight();
            }
            PickUpMeseta();
            Warp(m.EndQuest, m.End[0], m.End[1], m.End[2]);
            Loaded();
            Say("finished " + m.Title + " (" + downed + " enemies down)");
            Settle(2000);
            Colony();
        }

        /// <summary>Picks up the Meseta the block's enemies dropped (a drop's 0A02 +0x78 is 0x12 for Meseta), as tools/lootbot.py does.</summary>
        void PickUpMeseta()
        {
            List<byte[]> got;
            lock (drops) { got = drops.ToList(); drops.Clear(); }
            int picked = 0;
            foreach (var d in got.Where(d => d[0x78] == 0x12))
            {
                var pick = Packet(1, 6, 92);
                pick[0x35] = 6;
                Array.Copy(d, 0x74, pick, 0x3C, 0x20);
                Send(pick);
                try { Until("0106", 3000); Until("0115", 3000); picked++; } catch (TimeoutException) { }
            }
            if (picked > 0) Say("picked up Meseta " + picked + " times" + (meseta >= 0 ? ", now " + meseta : ""));
        }

        /// <summary>Swings at the block's enemies (0E00, as the game reports a hit) until they are down or none answer; how much each hit does is the server's.</summary>
        int Fight()
        {
            lock (drops) drops.Clear();
            Pause(2000, 4000);
            int downed = 0, silent = 0;
            var down = new HashSet<uint>();
            for (int swing = 0; swing < 120 && silent < 4 && !stopping(); swing++)
            {
                uint target = 0x401 + (uint)(swing % 15);
                if (down.Contains(target)) continue;
                var q = Packet(0xE, 0, 136);
                U32(q, 0x2C, 1);
                U32(q, 0x38 + 0xC, 0); U32(q, 0x38 + 0x10, target); U32(q, 0x38 + 0x14, 0);
                Send(q);
                byte[] p = null;
                var end = DateTime.UtcNow.AddMilliseconds(800);
                while (DateTime.UtcNow < end)
                {
                    var r = Read(Math.Max(1, (int)(end - DateTime.UtcNow).TotalMilliseconds));
                    if (r == null) break;
                    if (Cmd(r) == "021B") reloads.Enqueue("021B");
                    if (Cmd(r) == "0E07") { p = r; break; }
                }
                if (p == null || p.Length < 0x30 + 0x38) { silent++; continue; }
                silent = 0;
                if ((R32(p, 0x30 + 0x34) & 0x20000) != 0) { down.Add(target); downed++; Drain(400); }
                Thread.Sleep(rnd.Next(400, 900));
            }
            return downed;
        }

        // ---------- the GRM shop ----------

        List<(int Slot, uint Id, uint Code)> Items()
        {
            var list = new List<(int, uint, uint)>();
            if (bag == null || bag.Length < 0x2D) return list;
            int count = bag[0x2C];
            for (int i = 0; i < count; i++)
            {
                int at = ItemsAt + i * ItemSize;
                if (at + 12 > bag.Length) break;
                uint code = (uint)(bag[at + 8] << 24 | bag[at + 9] << 16 | bag[at + 10] << 8 | bag[at + 11]);
                list.Add((i, R32(bag, at + 4), code));
            }
            return list;
        }

        void Talk(int shop)
        {
            var t = Packet(0x1A, 1, 0x40);
            U32(t, 0x30, (uint)shop);
            Send(t);
            Until("1A02");
        }

        byte[] ShopAsk(int kind, int param, int count = 0)
        {
            var q = Packet(1, 0x0A, 0x3C);
            q[0x34] = (byte)kind; q[0x36] = (byte)count; q[0x37] = (byte)count;
            U32(q, 0x38, (uint)param);
            Send(q);
            return Until("010A");
        }

        void Leave(int shop)
        {
            var q = Packet(1, 0x0A, 0x3C);
            q[0x34] = LeaveCounter;
            U32(q, 0x38, (uint)shop);
            Send(q);
        }

        /// <summary>Buys the first row it can pay for, starting from its own place in the list so the players pick different things.</summary>
        string BuyOne(SimBuy b, int from)
        {
            Talk(b.Shop);
            ShopAsk(OpenList, b.Shop);
            Pause(800, 2000);
            string got = null;
            for (int k = 0; k < b.Index.Length && got == null; k++)
            {
                int i = (from + k) % b.Index.Length;
                if (meseta >= 0 && meseta < b.Price[i]) continue;
                var p = ShopAsk(Buy, b.Index[i], 1);
                if ((p[0x35] & 1) != 0) continue;           // refused: not enough Meseta or a full bag
                try { Until("0115", 3000); } catch (TimeoutException) { }
                got = b.Name[i];
            }
            Leave(b.Shop);
            return got;
        }

        void Shopping()
        {
            foreach (var at in SimPlan.ToShops) Trip(at);
            var items = Items();
            bool weapons = items.Count(x => x.Code >> 24 == 1) >= 4;
            string weapon = weapons ? null : BuyOne(SimPlan.BuyWeapon, n - 1 + round);
            string grinder = BuyOne(SimPlan.BuyGrinder, 0);
            Walk(SimPlan.ToShops[SimPlan.ToShops.Length - 1][0] + 30, 0, SimPlan.ToShops[SimPlan.ToShops.Length - 1][2] + 30);     // a step away: the server refreshes the bag
            Settle(4000);
            Say("shopped at the GRM: " + (weapon != null ? "bought a " + weapon : weapons ? "has enough weapons" : "no weapon (not enough Meseta)") + ", "
                + (grinder != null ? "bought a " + grinder : "no grinder (not enough Meseta)") + (meseta >= 0 ? ", " + meseta + " Meseta left" : ""));
            Colony();
        }

        // ---------- the Grinder Room ----------

        void Grinding()
        {
            if (!Items().Any(x => x.Code == SimPlan.GrinderCode)) { Say("no grinder to grind with"); return; }
            foreach (var at in SimPlan.ToGrinder) Trip(at);            // the trip in sends a fresh bag: its order is the game's slot numbers
            var items = Items();
            var grinder = items.FirstOrDefault(x => x.Code == SimPlan.GrinderCode);
            var weapon = items.LastOrDefault(x => x.Code >> 24 == 1);
            if (grinder.Id == 0 || weapon.Id == 0) { Say("no " + (grinder.Id == 0 ? "grinder" : "weapon") + " in the bag at the Grinder Room"); Colony(); return; }
            Talk(SimPlan.GrindShop);
            Pause(1500, 3000);
            var ask = Packet(0x0A, 9, 0x30);                           // the grind menu asks the chance before its confirm
            ask[0x2C] = 1; ask[0x2D] = (byte)grinder.Slot;
            U16(ask, 0x2E, weapon.Slot);
            Send(ask);
            Until("0A09");
            Pause(1000, 2000);
            var q = Packet(1, 5, 60);
            q[0x34] = (byte)grinder.Slot; q[0x35] = GrindAction; q[0x37] = (byte)weapon.Slot;
            U32(q, 0x38, grinder.Id);
            Send(q);
            var p = Until("0106");
            bool worked = p.Length > 0x36 && p[0x36] == 1;
            Say(worked ? "ground a weapon: success" : "ground a weapon: it broke");
            Settle(4000);                                               // the server reloads the spot a moment after a grind, so the bag matches
            Colony();
        }
    }
}
