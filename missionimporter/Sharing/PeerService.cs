using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// Mission sharing between Level Editors, no server needed (added 2026-12-22: 'shared player to player ... as long as anyone has an editor
    /// open'). While it runs it:
    ///  - serves this PC's packs (ShareLibrary) over TCP on Port (PeerLink);
    ///  - finds editors on the home network: every 5 seconds a small hello {psu, id, port, cv} goes to multicast 239.255.80.85:47585 and each
    ///    adapter's broadcast address (several editors on one PC all hear it);
    ///  - with Internet on, finds editors anywhere through BitTorrent's DHT (Dht, on the same port number as TCP, so the port the DHT stores
    ///    is the one to dial), has the router open the port (RouterPort) and, where that can't be, reaches the other editor through both routers (Punch);
    ///  - remembers every editor that answered (known-editors.json beside the packs) and asks them again after a restart.
    /// LAN is the way that keeps working when BitTorrent's DHT is down or can't be reached (2026-12-22: 'incase if the bittorrent dns goes
    /// down'): the DHT runs in tasks of its own, its failures only change DhtState (and it is tried again every 2 minutes), and editors from
    /// LAN, the DHT, peer exchange and the remembered list are one list, so a group that met once keeps finding each other without it.
    ///  - asks each editor it knows for its catalog (checked: SharedPack.Verify), the map images it lacks, and the editors it knows (peer
    ///    exchange); an editor that keeps failing is dropped;
    ///  - downloads a pack in 64 KB chunks from up to 3 editors at once, each chunk checked by its SHA-256, then the whole pack by
    ///    MissionPack.Open, before it is kept (and shared on).
    ///  - passes votes on (added 2026-12-26: Votes.cs; stars and downloads): beside each catalog it asks what votes that editor knows and fetches
    ///    those it lacks, so a mission's stars live on while whoever gave them is offline. Editors from before that are asked once and left alone.
    /// Limits on what it is sent: 64 editors talked to at once, 4 connections an address, 100 requests a second an address, frames of 8 MB,
    /// 500 packs a catalog, 50 addresses a peer list, 400 editors known; internet addresses must be public with a port of 1024 or more.
    /// </summary>
    public sealed class PeerService : IDisposable
    {
        public const int LanPort = 47585;
        static readonly IPAddress LanGroup = IPAddress.Parse("239.255.80.85");
        static readonly string LanTag = "mshare1" + (Net.Apart == null ? "" : " " + Net.Apart);
        static readonly int LanAt = Net.Apart == null ? LanPort : LanPort + 1 + Net.Apart.Sum(c => c) % 500;      // checks keep to themselves (Net.Apart)

        public sealed class Peer
        {
            public IPEndPoint Ep; public string Source; public bool Lan; public byte[] Id; public long Cv = -1;
            public DateTime Seen, CatalogAt = DateTime.MinValue; public int Fails; public bool Dirty = true, Busy;
            public HashSet<string> Has = new HashSet<string>();
            // votes (added 2026-12-26): its hello's number for them, whether it knows of votes at all, what was fetched of each mission and what was given to it
            public long Vv = -1; public bool VotesDirty, NoVotes; public DateTime VotesAt = DateTime.MinValue;
            public Dictionary<string, (string Digest, uint Seq)> VotesGot = new Dictionary<string, (string, uint)>();
            public Dictionary<string, long> VotesGiven = new Dictionary<string, long>();
            public string Key => Ep.ToString();
        }

        /// <summary>A pack some other editor lists: the checked listing and, for each editor that has it, the Root it gave.</summary>
        public sealed class Remote { public SharedPack Pack; public Dictionary<string, byte[]> Roots = new Dictionary<string, byte[]>(); }

        public readonly ShareLibrary Library;
        /// <summary>The stars and downloads this editor knows (added 2026-12-26).</summary>
        public readonly Votes Votes;
        public readonly byte[] PeerId = new byte[20];
        public int Port { get; private set; }
        public bool Lan { get; private set; }
        public bool Internet { get; private set; }
        public Dht Dht { get; private set; }
        public RouterPort Router { get; private set; }
        public Punch Punch { get; private set; }
        /// <summary>How the DHT is doing. LAN sharing never waits on it: a DHT that is down, blocked or slow changes only this.</summary>
        public enum DhtStates { Off, Joining, Working, Unreachable }
        public DhtStates DhtState { get; private set; } = DhtStates.Off;
        public string DhtStatus = "Internet sharing is off.", RouterStatus = "";
        /// <summary>Why LAN discovery isn't running, when it isn't (null when it is, or wasn't asked for).</summary>
        public string LanProblem;
        public int DhtPeersFound; public DateTime DhtAt;
        DateTime dhtRetry = DateTime.MaxValue;
        readonly object routerLock = new object();
        bool tryRouter;
        public event Action Changed;

        readonly object sync = new object();
        readonly Dictionary<string, Peer> peers = new Dictionary<string, Peer>();
        readonly Dictionary<string, Remote> remote = new Dictionary<string, Remote>();
        readonly HashSet<string> self = new HashSet<string>();
        readonly Dictionary<string, int> conns = new Dictionary<string, int>();
        readonly RateLimit requests = new RateLimit(100, 200);
        readonly List<string> log = new List<string>();
        TcpListener listener;
        UdpClient lanSock;
        Thread acceptor, lanReader, ticker;
        volatile bool closed;
        int open;
        Task internetTask;
        public Action<string> Echo;

        public PeerService(ShareLibrary lib) { Library = lib; Votes = new Votes(lib.Folder); using (var r = RandomNumberGenerator.Create()) r.GetBytes(PeerId); }

        public void Say(string s)
        {
            lock (log) { log.Add(DateTime.Now.ToString("HH:mm:ss ") + s); if (log.Count > 300) log.RemoveAt(0); }
            Echo?.Invoke(s);
        }
        public List<string> Log { get { lock (log) return log.ToList(); } }
        void Changes() { try { Changed?.Invoke(); } catch { } }

        /// <summary>A port picked at random (added 2026-12-24: 'Make it also to where it randomizes ports as well'), away from the ones games and servers like.</summary>
        public static int RandomPort()
        {
            var b = new byte[4];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return 20000 + (int)(BitConverter.ToUInt32(b, 0) % 44000);
        }

        /// <summary>Starts serving on port (0: one picked at random; a taken one is changed for another) and, if lan, LAN discovery.</summary>
        public void Start(int port, bool lan)
        {
            bool any = port == 0;
            if (any) port = RandomPort();
            for (int tries = 0; ; tries++)
            {
                try
                {
                    listener = new TcpListener(IPAddress.Any, port);
                    listener.Server.ExclusiveAddressUse = true;
                    listener.Start(32);
                    Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    // the DHT's UDP port must be the same number: check it is free now, so Internet can be turned on later
                    using (var u = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)) u.Bind(new IPEndPoint(IPAddress.Any, Port));
                    break;
                }
                catch (SocketException) when (tries < 20)
                {
                    try { listener?.Stop(); } catch { }
                    port = any ? RandomPort() : port + 1;
                }
            }
            acceptor = new Thread(Accept) { IsBackground = true, Name = "share accept" };
            acceptor.Start();
            Lan = lan;
            if (lan)
            {
                try
                {
                    lanSock = new UdpClient(AddressFamily.InterNetwork);
                    lanSock.Client.ExclusiveAddressUse = false;
                    lanSock.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    lanSock.Client.Bind(new IPEndPoint(IPAddress.Any, LanAt));
                    lanSock.EnableBroadcast = true;
                    lanSock.MulticastLoopback = true;
                    Net.NoConnReset(lanSock.Client);
                    foreach (var a in Net.LocalAddresses()) try { lanSock.JoinMulticastGroup(LanGroup, a); } catch { }
                    try { lanSock.JoinMulticastGroup(LanGroup); } catch { }
                    lanReader = new Thread(ReadLan) { IsBackground = true, Name = "share LAN" };
                    lanReader.Start();
                }
                catch (Exception e) { LanProblem = e.Message; Say("LAN discovery couldn't start: " + e.Message); Lan = false; }
            }
            Remembered(lan: true);      // editors on this network met before: dialled straight away, multicast or not
            ticker = new Thread(Tick) { IsBackground = true, Name = "share tick" };
            ticker.Start();
            Say("Sharing " + Library.All.Count + " packs on port " + Port + (Lan ? ", looking for editors on this network" : "") + ".");
        }

        /// <summary>
        /// Turns internet sharing on or off. Returns at once. On: the editors on the internet met before are dialled at once (no DHT needed),
        /// the DHT is joined in the background (DhtState; when it can't be reached it is tried again every 2 minutes) and the router asked for the port.
        /// Nothing here touches the LAN side: its threads, sockets and peers are its own.
        /// </summary>
        public void SetInternet(bool on, bool askRouter = true)
        {
            if (on == Internet) return;
            Internet = on;
            if (!on)
            {
                var (d, r, h) = (Dht, Router, Punch);
                Dht = null; Router = null; Punch = null; tryRouter = false;
                Task.Run(() => { h?.Dispose(); try { r?.Close(); } catch { } try { d?.Dispose(); } catch { } });
                lock (sync) foreach (var p in peers.Values.Where(x => !x.Lan).ToList()) DropPeer(p);
                DhtState = DhtStates.Off; DhtStatus = "Internet sharing is off."; RouterStatus = "";
                Changes();
                return;
            }
            Remembered(lan: false);
            internetTask = Task.Run(() => JoinDht());
            tryRouter = askRouter;
            if (askRouter) routerTask = Task.Run(() => AskRouter());
        }

        async Task JoinDht()
        {
            try
            {
                if (!Internet) return;
                DhtState = DhtStates.Joining; DhtStatus = "Joining BitTorrent's DHT...";
                Changes();
                if (Dht == null)
                {
                    var made = new Dht(Port) { Log = s => Say("DHT: " + s) };
                    var way = new Punch(PeerId, made.SendRaw, FromUdp) { Opened = WayOpened };
                    made.Other = way.Take;
                    Punch = way; Dht = made;
                }
                int n = await Dht.Bootstrap().ConfigureAwait(false);
                if (!Internet) return;
                Say("DHT: " + n + " nodes after bootstrap.");
                if (n == 0) { Unreachable("its routers and the nodes met before didn't answer"); return; }
                DhtState = DhtStates.Working; DhtStatus = "BitTorrent's DHT: working (" + n + " nodes).";
                dhtRetry = DateTime.MaxValue;
                Changes();
                var r = await Rendezvous().ConfigureAwait(false);
                if (r != null && r.Answered == 0) Unreachable("no DHT node answered");
            }
            catch (Exception e) { Unreachable(e.Message); }
        }

        void Unreachable(string why)
        {
            if (!Internet) return;
            DhtState = DhtStates.Unreachable;
            DhtStatus = "BitTorrent's DHT can't be reached (" + why + "): only this network and editors met before are in use. Trying again every 2 minutes.";
            dhtRetry = DateTime.UtcNow.AddMinutes(2);
            Say("DHT: can't be reached: " + why);
            Changes();
        }

        /// <summary>One announce and get_peers on the rendezvous info-hash; each editor found is added.</summary>
        public async Task<Dht.Result> Rendezvous()
        {
            var d = Dht;
            if (d == null) return null;
            int open = Router?.OutsideUdp ?? 0;      // the port the router lets anybody in by
            var r = await d.Lookup(Dht.Rendezvous, true, null, Port, open == (d.External?.Port ?? Port) ? 0 : open).ConfigureAwait(false);
            DhtAt = DateTime.UtcNow;
            DhtPeersFound = r.Peers.Count;
            int added = 0;
            foreach (var ep in r.Peers)
                if (!(d.External != null && ep.Address.Equals(d.External.Address) && (ep.Port == Port || ep.Port == d.External.Port || ep.Port == open)) && AddPeer(ep, "internet")) added++;
            Say("DHT: asked " + r.Queried + " nodes (" + r.Answered + " answered, " + r.Liars + " lied), announced to " + r.Announced + (r.Opened > 0 ? " (and the router's open port " + open + " to " + r.Opened + ")" : "") + ", " + r.Peers.Count + " editors listed, " + added + " new.");
            Changes();
            return r;
        }

        // ---------------- peers
        /// <summary>Adds an editor to talk to. LAN addresses only from LAN discovery (or "local", for checks); others must be public.</summary>
        public bool AddPeer(IPEndPoint ep, string source, byte[] id = null)
        {
            bool lan = Net.IsNear(ep.Address);
            if (ep.Port < 1024 || ep.Port > 65535) return false;
            if (lan && source != "LAN" && source != "local" && source != "remembered") return false;
            if (!lan && (!Net.IsPublic(ep.Address) || ep.Port < 1024 || !Internet && source != "local")) return false;
            if (!lan) Punch?.Want(ep);
            lock (sync)
            {
                if (self.Contains(ep.ToString()) || id != null && id.SequenceEqual(PeerId)) return false;
                if (peers.TryGetValue(ep.ToString(), out var p)) { p.Seen = DateTime.UtcNow; return false; }
                if (peers.Count >= 400) return false;
                // one editor seen at several addresses (a PC with more than one adapter): kept once, a link-local 169.254 address only if it's all there is
                var same = id == null ? null : peers.Values.FirstOrDefault(x => x.Id != null && x.Id.SequenceEqual(id));
                if (same != null)
                {
                    if (!(LinkLocal(same.Ep.Address) && !LinkLocal(ep.Address))) { same.Seen = DateTime.UtcNow; return false; }
                    DropPeer(same);
                }
                peers[ep.ToString()] = new Peer { Ep = ep, Source = source, Lan = lan, Id = id, Seen = DateTime.UtcNow };
            }
            Say("Editor " + ep + " (" + source + ").");
            return true;
        }

        // ---------------- through home routers (added 2026-12-24)
        /// <summary>A way to an editor opened: it is asked at once, whatever was tried before.</summary>
        void WayOpened(IPEndPoint ep, byte[] id)
        {
            if (closed || !Internet) return;
            AddPeer(ep, "internet", id);
            lock (sync) if (peers.TryGetValue(ep.ToString(), out var p)) { p.Seen = DateTime.UtcNow; p.Fails = 0; p.Dirty = true; }
            Say("Editor " + ep + ": a way through both routers is open.");
        }

        /// <summary>A question that came by UDP. The asker's address is the one it came from; asked who is here, this end introduces them too.</summary>
        Bencode.Dict FromUdp(string q, Bencode.Dict a, IPEndPoint from)
        {
            if (q == "hello") return new Bencode.Dict().Set("id", PeerId).Set("port", Port).Set("cv", CatalogVersion());
            var r = Handle(q, a, from);
            if (q == "peers" && Punch is Punch h && r?.L("p") is List<object> l)
                foreach (var o in l) if (o is byte[] b && b.Length == 6) { var ep = Net.FromCompact(b, 0); if (!ep.Equals(from)) h.Introduce(ep, from); }
            return r;
        }

        /// <summary>A connection to an editor: through both routers when that way is open, else to its port.</summary>
        IPeerLink Link(Peer p) => !p.Lan && Punch is Punch h && h.Ready(p.Ep) ? new UdpLink(h, p.Ep, PeerId, Port) : (IPeerLink)PeerLink.Open(p.Ep, PeerId, Port);

        /// <summary>Has the router open the port, or keep it open: the first time, and before the hour it gave is over.</summary>
        void AskRouter()
        {
            lock (routerLock)
            {
                if (!Internet || closed) return;
                try
                {
                    if (Router == null)
                    {
                        RouterStatus = "Asking the router to open port " + Port + "...";
                        Changes();
                        var r = RouterPort.Open(Port, out string why);
                        if (!Internet || closed) { r?.Close(); return; }
                        Router = r;
                        if (r != null) Say("Router " + r.Router + ": opened port " + r.OutsideTcp + " by " + r.By + ".");
                        else Say("Router: " + why);
                    }
                    else if (!Router.Renew()) { Say("Router " + Router.Router + " didn't renew the port."); Router = null; }
                }
                catch (Exception e) { Router = null; Say("Router: " + e.Message); }
                RouterStatus = Router != null ? "Your router opened port " + Router.OutsideTcp + ": anyone can reach you."
                    : "Your router doesn't open ports by itself; editors are reached by calling each other at the same time instead.";
                routerAt = Router?.RenewAt ?? DateTime.UtcNow.AddMinutes(15);
            }
            Changes();
        }
        DateTime routerAt = DateTime.MaxValue;
        Task routerTask;

        // ---------------- editors met before
        /// <summary>
        /// Every editor that has answered (its catalog came back), kept across restarts in known-editors.json beside the packs: 200 at most,
        /// none older than 30 days. When the DHT is down they are how a group that met before finds each other again; LAN ones are
        /// dialled always, internet ones only with Internet on.
        /// </summary>
        public string KnownPath => Path.Combine(Library.Folder, "known-editors.json");
        public sealed class KnownRow { public string Ep { get; set; } public bool Lan { get; set; } public string LastOk { get; set; } }
        readonly Dictionary<string, (IPEndPoint Ep, bool Lan, DateTime LastOk)> known = new Dictionary<string, (IPEndPoint, bool, DateTime)>();
        bool knownLoaded;

        void LoadKnown()
        {
            if (knownLoaded) return;
            knownLoaded = true;
            try
            {
                if (!File.Exists(KnownPath) || new FileInfo(KnownPath).Length > 256 * 1024) return;
                var rows = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<List<KnownRow>>(File.ReadAllText(KnownPath)) ?? new List<KnownRow>();
                foreach (var r in rows.Take(200))
                {
                    int colon = (r.Ep ?? "").LastIndexOf(':');
                    if (colon < 0 || !IPAddress.TryParse(r.Ep.Substring(0, colon), out var ip) || !int.TryParse(r.Ep.Substring(colon + 1), out int port)) continue;
                    if (!DateTime.TryParse(r.LastOk, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var at) || (DateTime.UtcNow - at).TotalDays > 30) continue;
                    var ep = new IPEndPoint(ip, port);
                    lock (known) known[ep.ToString()] = (ep, Net.IsNear(ip), at);
                }
            }
            catch { }
        }

        void Remembered(bool lan)
        {
            LoadKnown();
            List<IPEndPoint> eps;
            lock (known) eps = known.Values.Where(k => k.Lan == lan).OrderByDescending(k => k.LastOk).Select(k => k.Ep).ToList();
            int n = eps.Count(ep => AddPeer(ep, "remembered"));
            if (n > 0) Say(n + " editor" + (n == 1 ? "" : "s") + (lan ? " on this network" : " on the internet") + " met before: asking them again.");
        }

        public int RememberedCount { get { LoadKnown(); lock (known) return known.Count; } }

        void SaveKnown()
        {
            try
            {
                List<KnownRow> rows;
                lock (known)
                    rows = known.Values.Where(k => (DateTime.UtcNow - k.LastOk).TotalDays <= 30).OrderByDescending(k => k.LastOk).Take(200)
                        .Select(k => new KnownRow { Ep = k.Ep.ToString(), Lan = k.Lan, LastOk = k.LastOk.ToString("yyyy-MM-ddTHH:mm:ssZ") }).ToList();
                if (rows.Count == 0 && !File.Exists(KnownPath)) return;
                File.WriteAllText(KnownPath, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(rows));
            }
            catch { }
        }

        static bool LinkLocal(IPAddress a) { var b = a.GetAddressBytes(); return b[0] == 169 && b[1] == 254; }

        void DropPeer(Peer p)
        {
            lock (sync)
            {
                peers.Remove(p.Key);
                foreach (var r in remote.Values) r.Roots.Remove(p.Key);
                foreach (var k in remote.Where(r => r.Value.Roots.Count == 0).Select(r => r.Key).ToList()) remote.Remove(k);
            }
        }

        public List<Peer> Peers { get { lock (sync) return peers.Values.Where(p => p.Id != null && p.Fails == 0).ToList(); } }
        public int PeersKnown { get { lock (sync) return peers.Count; } }

        /// <summary>Packs other editors list, with how many have each.</summary>
        public List<(SharedPack Pack, int Holders)> Listed()
        {
            lock (sync) return remote.Values.Select(r => (r.Pack, r.Roots.Count)).ToList();      // one entry per editor (DropPeer keeps one address an editor)
        }

        long CatalogVersion()
        {
            var ids = Library.Offered().Select(p => p.Id).OrderBy(x => x).ToList();
            using (var h = SHA1.Create()) return BitConverter.ToUInt32(h.ComputeHash(System.Text.Encoding.ASCII.GetBytes(string.Join(",", ids))), 0);
        }

        // ---------------- LAN discovery
        void SendHello()
        {
            var msg = Bencode.Encode(new Bencode.Dict().Set("psu", LanTag).Set("id", PeerId).Set("port", Port).Set("cv", CatalogVersion()).Set("vv", Votes.Version));      // vv: older editors skip it
            void To(IPEndPoint ep) { try { lanSock.Send(msg, msg.Length, ep); } catch { } }
            foreach (var a in Net.LocalAddresses())
            {
                try { lanSock.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, a.GetAddressBytes()); To(new IPEndPoint(LanGroup, LanAt)); } catch { }
            }
            foreach (var b in Net.Broadcasts()) To(new IPEndPoint(b, LanAt));
            To(new IPEndPoint(IPAddress.Broadcast, LanAt));
        }

        void ReadLan()
        {
            var lanLimit = new RateLimit(20, 40);
            while (!closed)
            {
                byte[] b; var from = new IPEndPoint(IPAddress.Any, 0);
                try { b = lanSock.Receive(ref from); }
                catch (SocketException) { continue; }
                catch (ObjectDisposedException) { return; }
                if (b.Length > 512 || !Net.IsNear(from.Address) || !lanLimit.Allow(from.Address.ToString())) continue;
                if (!(Bencode.Decode(b) is Bencode.Dict d) || d.Str("psu") != LanTag) continue;
                var id = d.Bytes("id");
                long port = d.Int("port") ?? 0, cv = d.Int("cv") ?? -1, vv = d.Int("vv") ?? -1;
                if (id == null || id.Length != 20 || id.SequenceEqual(PeerId) || port < 1 || port > 65535) continue;
                var ep = new IPEndPoint(from.Address, (int)port);
                AddPeer(ep, "LAN", id);
                lock (sync) if (peers.TryGetValue(ep.ToString(), out var p)) { p.Seen = DateTime.UtcNow; if (p.Cv != cv) p.Dirty = true; if (vv >= 0 && p.Vv != vv) p.VotesDirty = true; }
            }
        }

        // ---------------- the loop: hellos, catalogs, the DHT
        void Tick()
        {
            DateTime hello = DateTime.MinValue, rendezvous = DateTime.UtcNow.AddSeconds(60), knownSaved = DateTime.UtcNow;
            while (!closed)
            {
                try
                {
                    var now = DateTime.UtcNow;
                    if (Lan && (now - hello).TotalSeconds >= 5) { SendHello(); hello = now; }
                    // the DHT's work runs as a task of its own: however it fails or hangs, this loop (LAN hellos, catalogs) goes on
                    if (Internet && internetTask?.IsCompleted != false)
                    {
                        if (DhtState == DhtStates.Unreachable && now >= dhtRetry) { dhtRetry = DateTime.MaxValue; internetTask = Task.Run(() => JoinDht()); }
                        else if (DhtState == DhtStates.Working && Dht != null && now >= rendezvous)
                        {
                            // soon again while there is nobody, or somebody listed who isn't reached yet: they may be waiting for this end to call back
                            rendezvous = now.AddMinutes(DhtPeersFound == 0 || (Punch?.Count.Calling ?? 0) > 0 ? 3 : 10);
                            internetTask = Task.Run(async () =>
                            {
                                try { var r = await Rendezvous().ConfigureAwait(false); if (r != null && r.Answered == 0) Unreachable("no DHT node answered"); }
                                catch (Exception e) { Unreachable(e.Message); }
                            });
                        }
                    }
                    if (Internet && tryRouter && now >= routerAt && routerTask?.IsCompleted != false) routerTask = Task.Run(() => AskRouter());
                    if ((now - knownSaved).TotalMinutes >= 2) { SaveKnown(); knownSaved = now; }
                    Votes.SaveIfDue();
                    List<Peer> due, voted;
                    lock (sync)
                    {
                        // an editor is kept while it answers (a hello, or its catalog): LAN ones that stop for 5 minutes, internet ones for 40, or any that fail 5 times running are dropped
                        foreach (var p in peers.Values.Where(p => (now - p.Seen).TotalMinutes > (p.Lan ? 5 : 40) || p.Fails >= 5).ToList()) DropPeer(p);
                        due = peers.Values.Where(p => !p.Busy && (now - p.CatalogAt).TotalSeconds >= (p.Fails > 0 ? 20 * p.Fails : p.Dirty ? 0 : 120)).Take(4).ToList();
                        // only its votes changed (its hello says so): only those are fetched, at most every 5 seconds
                        voted = peers.Values.Where(p => !p.Busy && !due.Contains(p) && p.VotesDirty && !p.NoVotes && p.Fails == 0 && p.Id != null && (now - p.VotesAt).TotalSeconds >= 5).Take(4).ToList();
                        foreach (var p in due.Concat(voted)) p.Busy = true;
                    }
                    foreach (var p in due) Task.Run(() => Refresh(p));
                    foreach (var p in voted) Task.Run(() => RefreshVotes(p));
                }
                catch (Exception e) { Say("sharing loop: " + e.Message); }
                Thread.Sleep(500);
            }
        }

        void Refresh(Peer p)
        {
            try
            {
                using (var l = Link(p))
                {
                    if (l.TheirId.SequenceEqual(PeerId)) { lock (sync) { self.Add(p.Key); peers.Remove(p.Key); } return; }
                    lock (sync)
                        if (peers.Values.Any(x => x != p && x.Id != null && x.Id.SequenceEqual(l.TheirId)))
                        {
                            // the same editor under another address: keep the one already known
                            DropPeer(p);
                            return;
                        }
                    if (p.Id != null && !p.Id.SequenceEqual(l.TheirId)) { p.VotesGot.Clear(); p.VotesGiven.Clear(); p.NoVotes = false; }      // started again: its counting too
                    p.Id = l.TheirId; p.Cv = l.TheirCv;
                    var cat = l.Ask("catalog", null, PeerLink.MaxFrame);
                    var has = new HashSet<string>();
                    var got = new List<(SharedPack Pack, byte[] Root)>();
                    foreach (var o in (cat.L("packs") ?? new List<object>()).Take(500))
                    {
                        if (!(o is Bencode.Dict d)) continue;
                        var root = d.Bytes("root");
                        if (root == null || root.Length != 32) continue;
                        try
                        {
                            SharedPack sp;
                            lock (sync) sp = remote.Values.Select(r => r.Pack).FirstOrDefault(x => x.ManifestBytes.SequenceEqual(d.Bytes("m") ?? new byte[0]) && x.Signature.SequenceEqual(d.Bytes("s") ?? new byte[0]));
                            sp = sp ?? SharedPack.Verify(d.Bytes("m"), d.Bytes("s"));
                            if (has.Add(sp.Id)) got.Add((sp, root));
                        }
                        catch (InvalidDataException) { }
                    }
                    lock (sync)
                    {
                        foreach (var r in remote.Values) r.Roots.Remove(p.Key);
                        foreach (var (sp, root) in got)
                        {
                            if (!remote.TryGetValue(sp.Id, out var r)) remote[sp.Id] = r = new Remote { Pack = sp };
                            r.Roots[p.Key] = root;
                        }
                        foreach (var k in remote.Where(r => r.Value.Roots.Count == 0).Select(r => r.Key).ToList()) remote.Remove(k);
                        p.Has = has;
                    }
                    // its map images this PC hasn't got, 10 a visit
                    foreach (var (sp, _) in got.Where(g => g.Pack.ImageSha != null && !Library.HasImage(g.Pack) && Library.Get(g.Pack.Id) == null).Take(10))
                        try { Library.KeepImage(sp, l.Ask("image", new Bencode.Dict().Set("id", sp.Id), 256 * 1024).Bytes("img")); } catch (IOException) { }
                    // the editors it knows
                    try
                    {
                        foreach (var o in (l.Ask("peers", null, 64 * 1024).L("p") ?? new List<object>()).Take(50))
                            if (o is byte[] b && b.Length == 6) AddPeer(Net.FromCompact(b, 0), p.Lan ? "LAN" : "told");
                    }
                    catch (IOException) { }
                    SwapVotes(p, l);
                    p.Fails = 0; p.Dirty = false; p.Seen = DateTime.UtcNow;
                    lock (known) known[p.Key] = (p.Ep, p.Lan, DateTime.UtcNow);
                    Say("Editor " + p.Ep + ": " + has.Count + " packs listed.");
                }
            }
            catch (Exception e)
            {
                p.Fails++;
                if (p.Fails == 1 || p.Fails == 5) Say("Editor " + p.Ep + " didn't answer: " + e.Message);
                // what it listed isn't offered while it doesn't answer
                lock (sync)
                {
                    foreach (var r in remote.Values) r.Roots.Remove(p.Key);
                    foreach (var k in remote.Where(r => r.Value.Roots.Count == 0).Select(r => r.Key).ToList()) remote.Remove(k);
                }
            }
            finally { p.CatalogAt = DateTime.UtcNow; p.Busy = false; Changes(); }
        }

        // ---------------- votes (added 2026-12-26)
        /// <summary>The player's own rating (Votes.Rate), handed to the editors known now at once: the Level Editor may be closed a minute later.</summary>
        public Vote Rate(SharedPack p, int stars, XeniaProfile who, bool showName) { var v = Votes.Rate(p, stars, who, showName); Tell(); return v; }
        public int Rename(XeniaProfile who, bool showName) { int n = Votes.Rename(who, showName); if (n > 0) Tell(); return n; }
        void Tell() { lock (sync) foreach (var p in peers.Values) { p.VotesDirty = true; p.VotesAt = DateTime.MinValue; } }

        /// <summary>The missions known here, their ids and their makers' key fingerprints: this PC's and those other editors list, blocked makers' left out.</summary>
        Dictionary<string, string> KnownMissions(out HashSet<string> here)
        {
            var o = new Dictionary<string, string>();
            foreach (var p in Library.Offered()) o[p.MissionId] = p.Fingerprint;
            here = new HashSet<string>(o.Keys);
            var trust = Trust.Load();
            lock (sync) foreach (var r in remote.Values) if (!o.ContainsKey(r.Pack.MissionId) && Trust.Of(trust, r.Pack.Creator, r.Pack.Fingerprint) != Trust.Status.Blocked) o[r.Pack.MissionId] = r.Pack.Fingerprint;
            return o;
        }

        void RefreshVotes(Peer p)
        {
            try { using (var l = Link(p)) if (p.Id != null && l.TheirId.SequenceEqual(p.Id)) SwapVotes(p, l); else { p.VotesDirty = false; p.Dirty = true; } }
            catch (Exception) { p.VotesAt = DateTime.UtcNow; p.VotesDirty = false; }      // the next look at its catalog finds out whether it is gone
            finally { p.Busy = false; Changes(); }
        }

        /// <summary>
        /// Fetches the votes an editor knows and this one lacks: first each mission's digest, then the votes of missions whose digest differs, only
        /// those that came in there since the last visit. Then the player's own votes are handed over, as a home router may keep that editor from calling here.
        /// </summary>
        void SwapVotes(Peer p, IPeerLink l)
        {
            if (p.NoVotes) return;
            p.VotesAt = DateTime.UtcNow; p.VotesDirty = false;
            string address = p.Ep.Address.ToString();
            try
            {
                Bencode.Dict r;
                try { r = l.Ask("ratings", null, 64 * 1024); }
                catch (IOException e) when (e.Message.Contains("unknown request")) { p.NoVotes = true; return; }      // a Level Editor from before votes
                p.Vv = r.Int("vv") ?? -1;
                uint seq = (uint)(r.Int("q") ?? 0);
                byte[] d = r.Bytes("d") ?? new byte[0];
                var known = KnownMissions(out var here);
                var want = new List<(string Id, string Digest, uint Since)>();
                for (int at = 0; at + 24 <= d.Length && at < 24 * Votes.MostMissions; at += 24)
                {
                    string id = Dht.Hex(d.Skip(at).Take(16).ToArray()), dig = Dht.Hex(d.Skip(at + 16).Take(8).ToArray());
                    if (!known.ContainsKey(id)) continue;
                    var ours = Votes.Digest(id);
                    if (ours != null && Dht.Hex(ours) == dig) continue;
                    var got = p.VotesGot.TryGetValue(id, out var g);
                    if (got && g.Digest == dig) continue;      // nothing new there since; the difference is what this editor has more, or didn't take
                    want.Add((id, dig, got ? g.Seq : 0));
                }
                want = want.OrderByDescending(w => here.Contains(w.Id)).ToList();
                int fresh = 0, bad = 0; bool full = false;
                for (int at = 0; at < want.Count && !full && !Votes.Ignored(address);)
                {
                    var some = want.Skip(at).Take(40).ToList();      // 800 bytes: a question must fit one UDP packet
                    var a = l.Ask("votes", new Bencode.Dict().Set("m", some.SelectMany(w => Vote.Unhex(w.Id).Concat(BitConverter.GetBytes(w.Since))).ToArray()), 512 * 1024);
                    int n = (int)Math.Max(0, Math.Min(some.Count, a.Int("n") ?? 0));
                    var asked = new HashSet<string>(some.Take(n).Select(w => w.Id));
                    foreach (var o in (a.L("v") ?? new List<object>()).Take(2000))
                    {
                        var v = o is Bencode.Dict x ? Vote.Read(x.Bytes("b"), x.Bytes("s")) : null;
                        if (v == null) continue;      // perhaps of a later kind: skipped, not held against that editor
                        var how = !asked.Contains(v.Mission) ? Votes.Result.Bad : Votes.Take(v, known[v.Mission], () => Votes.Allow(address));
                        if (how == Votes.Result.New || how == Votes.Result.Replaced) fresh++;
                        else if (how == Votes.Result.Bad) { bad++; Votes.Badly(address); if (Votes.Ignored(address)) break; }
                        else if (how == Votes.Result.TooMany) { full = true; break; }      // enough for this hour: asked for again later
                    }
                    if (!full && !Votes.Ignored(address)) foreach (var w in some.Take(n)) p.VotesGot[w.Id] = (w.Digest, seq);
                    if (n == 0) break;
                    at += n;
                }
                if (p.VotesGot.Count > 2 * Votes.MostMissions) p.VotesGot.Clear();
                int gave = 0;
                foreach (var v in Votes.AllMine().Where(v => p.Has.Any() && !(p.VotesGiven.TryGetValue(v.Mission, out long w) && w == v.When)).ToList())
                {
                    if (gave >= 20) break;
                    if (!known.ContainsKey(v.Mission) || !Lists(p, v.Mission)) continue;
                    l.Ask("give", new Bencode.Dict().Set("b", v.Body).Set("s", v.Sig), 4096);
                    p.VotesGiven[v.Mission] = v.When; gave++;
                }
                if (fresh + bad + gave > 0 || full) Say("Editor " + p.Ep + ": " + fresh + " new votes" + (gave > 0 ? ", " + gave + " of this PC's given" : "") + (bad > 0 ? ", " + bad + " BAD ONES" : "") + (full ? ", more than it may bring in an hour" : "") + ".");
            }
            catch (IOException e) { Say("Editor " + p.Ep + ", votes: " + e.Message); }
        }

        bool Lists(Peer p, string mission) { lock (sync) return remote.Values.Any(r => r.Pack.MissionId == mission && r.Roots.ContainsKey(p.Key)); }

        // ---------------- serving
        /// <summary>For --vote-net: an editor nobody can call, as behind a router that lets nothing in (added 2026-12-26).</summary>
        internal bool DeafForCheck;

        void Accept()
        {
            while (!closed)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (SocketException) { continue; }
                catch (ObjectDisposedException) { return; }
                catch (InvalidOperationException) { return; }
                if (DeafForCheck) { c.Close(); continue; }
                var ep = (IPEndPoint)c.Client.RemoteEndPoint;
                string ip = ep.Address.ToString();
                lock (conns)
                {
                    conns.TryGetValue(ip, out int n);
                    if (open >= 64 || n >= 4) { c.Close(); continue; }
                    conns[ip] = n + 1; open++;
                }
                new Thread(() => Serve(c, ep)) { IsBackground = true, Name = "share serve" }.Start();
            }
        }

        void Serve(TcpClient c, IPEndPoint from)
        {
            string ip = from.Address.ToString();
            try
            {
                c.NoDelay = true; c.ReceiveTimeout = 30000; c.SendTimeout = 30000;
                var s = c.GetStream();
                if (!PeerLink.ReadExact(s, 8).SequenceEqual(PeerLink.Magic)) return;
                s.Write(PeerLink.Magic, 0, 8);
                for (int n = 0; n < 5000 && !closed; n++)
                {
                    var req = PeerLink.Read(s, 4096);
                    if (req == null) return;
                    if (!requests.Allow(ip)) { PeerLink.Write(s, new Bencode.Dict().Set("e", "slow down")); Thread.Sleep(1000); continue; }
                    Bencode.Dict r;
                    try { r = Handle(req.Str("q"), req.D("a") ?? new Bencode.Dict(), from); }
                    catch (Exception e) { PeerLink.Write(s, new Bencode.Dict().Set("e", e.Message)); continue; }
                    PeerLink.Write(s, r == null ? new Bencode.Dict().Set("e", "unknown request") : new Bencode.Dict().Set("r", r));
                }
            }
            catch { }
            finally
            {
                c.Close();
                lock (conns) { open--; if (--conns[ip] <= 0) conns.Remove(ip); }
            }
        }

        Bencode.Dict Handle(string q, Bencode.Dict a, IPEndPoint from)
        {
            switch (q)
            {
                case "hello":
                    {
                        var id = a.Bytes("id");
                        long port = a.Int("port") ?? 0;
                        // the asker says which port it serves on: noted as an editor to visit (internet ones only with Internet on)
                        if (id != null && id.Length == 20 && !id.SequenceEqual(PeerId) && port >= 1 && port <= 65535)
                            AddPeer(new IPEndPoint(from.Address, (int)port), Net.IsNear(from.Address) ? "LAN" : "told", id);
                        return new Bencode.Dict().Set("id", PeerId).Set("port", Port).Set("cv", CatalogVersion());
                    }
                case "catalog":
                    {
                        var list = new List<object>();
                        long bytes = 0;
                        foreach (var p in Library.Offered().Take(500))
                        {
                            bytes += p.ManifestBytes.Length + p.Signature.Length + 64;
                            if (bytes > PeerLink.MaxFrame - 65536) break;
                            list.Add(new Bencode.Dict().Set("m", p.ManifestBytes).Set("s", p.Signature).Set("root", p.Root));
                        }
                        return new Bencode.Dict().Set("packs", list);
                    }
                case "ratings": return new Bencode.Dict().Set("q", (long)Votes.Seq).Set("vv", Votes.Version).Set("d", Votes.Digests());
                case "votes":
                    {
                        byte[] m = a.Bytes("m") ?? new byte[0];
                        var list = new List<object>();
                        int bytes = 0, n = 0;
                        for (int at = 0; at + 20 <= m.Length && at < 20 * 40; at += 20, n++)
                        {
                            var some = Votes.After(Dht.Hex(m.Skip(at).Take(16).ToArray()), BitConverter.ToUInt32(m, at + 16));
                            int size = some.Sum(v => v.Body.Length + v.Sig.Length + 24);
                            if (n > 0 && bytes + size > 256 * 1024) break;      // the rest is asked for again: n says how many missions are answered
                            bytes += size;
                            foreach (var v in some) list.Add(new Bencode.Dict().Set("b", v.Body).Set("s", v.Sig));
                        }
                        return new Bencode.Dict().Set("n", n).Set("v", list);
                    }
                case "give":
                    {
                        string who = from.Address.ToString();
                        if (Votes.Ignored(who)) throw new IOException("no more votes from there for now");
                        var v = Vote.Read(a.Bytes("b"), a.Bytes("s"));
                        string owner = null;
                        if (v == null) throw new IOException("not a vote this editor knows");
                        owner = Library.All.FirstOrDefault(p => p.MissionId == v.Mission)?.Fingerprint;
                        if (owner == null) lock (sync) owner = remote.Values.FirstOrDefault(r => r.Pack.MissionId == v.Mission)?.Pack.Fingerprint;
                        var how = Votes.Take(v, owner, () => Votes.Allow(who));
                        if (how == Votes.Result.Bad) Votes.Badly(who);
                        if (how == Votes.Result.New || how == Votes.Result.Replaced) Changes();
                        return new Bencode.Dict().Set("ok", how == Votes.Result.New || how == Votes.Result.Replaced || how == Votes.Result.Same ? 1 : 0);
                    }
                case "image":
                    {
                        var p = Offered(a.Str("id"));
                        return new Bencode.Dict().Set("img", Library.Image(p) ?? throw new IOException("no map image"));
                    }
                case "hashes": return new Bencode.Dict().Set("h", Offered(a.Str("id")).Hashes);
                case "chunk":
                    {
                        var p = Offered(a.Str("id"));
                        long i = a.Int("i") ?? -1;
                        if (i < 0 || i >= p.Chunks) throw new IOException("no such chunk");
                        return new Bencode.Dict().Set("b", Library.ReadChunk(p.Id, (int)i) ?? throw new IOException("couldn't read it"));
                    }
                case "peers":
                    {
                        bool askerLan = Net.IsNear(from.Address);
                        List<Peer> list;
                        lock (sync) list = peers.Values.Where(p => p.Id != null && p.Fails == 0 && (askerLan || !p.Lan)).OrderByDescending(p => p.Seen).Take(50).ToList();
                        return new Bencode.Dict().Set("p", list.Select(p => (object)Net.Compact(p.Ep)).ToList());
                    }
                default: return null;
            }
        }

        SharedPack Offered(string id)
        {
            var p = Library.Get(id);
            if (p == null || Trust.Of(p.Creator, p.Fingerprint) == Trust.Status.Blocked) throw new IOException("not shared here");
            return p;
        }

        // ---------------- downloading
        /// <summary>
        /// Downloads a listed pack: its chunk hashes from an editor whose Root they match, then the chunks from up to 3 of the editors that gave
        /// that Root, each chunk checked; an editor whose chunk fails twice is left out. The whole pack must then pass MissionPack.Open and be
        /// the pack asked for before ShareLibrary keeps it. progress: chunks done of all.
        /// </summary>
        public async Task<SharedPack> Download(string id, Action<int, int> progress = null, CancellationToken cancel = default)
        {
            Remote r;
            List<(Peer Peer, byte[] Root)> holders;
            lock (sync)
            {
                if (!remote.TryGetValue(id, out r)) throw new InvalidOperationException("no editor lists that mission now");
                holders = r.Roots.Where(kv => peers.ContainsKey(kv.Key)).Select(kv => (peers[kv.Key], kv.Value)).ToList();
            }
            if (Library.Get(id) != null) return Library.Get(id);
            var sp = r.Pack;
            if (Trust.Of(sp.Creator, sp.Fingerprint) == Trust.Status.Blocked) throw new InvalidOperationException("you blocked " + sp.Creator);
            if (Library.TotalBytes + sp.Size > Library.CapBytes)
                throw new InvalidOperationException("that would go over the space you share (" + (Library.CapBytes >> 20) + " MB): raise it or remove a mission first");
            // the Root most editors give first
            foreach (var group in holders.GroupBy(h => Dht.Hex(h.Root)).OrderByDescending(g => g.Count()))
            {
                var root = group.First().Root;
                var from = group.Select(g => g.Peer).ToList();
                byte[] hashes = null;
                foreach (var p in from)
                {
                    try
                    {
                        using (var l = Link(p))
                        {
                            var h = l.Ask("hashes", new Bencode.Dict().Set("id", id), 64 * 1024).Bytes("h");
                            if (h != null && h.Length == 32 * sp.Chunks && SharedPack.RootMatches(h, root)) { hashes = h; break; }
                            Say("Editor " + p.Ep + " sent chunk hashes that don't match its listing.");
                        }
                    }
                    catch (Exception e) when (e is IOException || e is SocketException) { Say("Editor " + p.Ep + " didn't send the chunk hashes: " + e.Message); }
                }
                if (hashes == null) continue;
                var data = new byte[sp.Size];
                var todo = new Queue<int>(Enumerable.Range(0, sp.Chunks));
                int done = 0;
                var strikes = new Dictionary<string, int>();
                async Task Worker(Peer p)
                {
                    await Task.Yield();
                    IPeerLink l = null;
                    try
                    {
                        l = Link(p);
                        while (!cancel.IsCancellationRequested)
                        {
                            int i;
                            lock (todo) { if (todo.Count == 0) return; i = todo.Dequeue(); }
                            byte[] b = null;
                            try { b = l.Ask("chunk", new Bencode.Dict().Set("id", id).Set("i", i), SharedPack.Chunk + 1024).Bytes("b"); }
                            catch (Exception) { lock (todo) todo.Enqueue(i); throw; }
                            long at = (long)i * SharedPack.Chunk;
                            int want = (int)Math.Min(SharedPack.Chunk, sp.Size - at);
                            bool good = b != null && b.Length == want && SharedPack.Sha256(b) == Dht.Hex(hashes.Skip(32 * i).Take(32).ToArray());
                            if (!good)
                            {
                                lock (todo) todo.Enqueue(i);
                                int s;
                                lock (strikes) { strikes.TryGetValue(p.Key, out s); strikes[p.Key] = ++s; }
                                Say("Editor " + p.Ep + " sent a bad chunk " + i + ".");
                                if (s >= 2) return;
                                continue;
                            }
                            Buffer.BlockCopy(b, 0, data, (int)at, want);
                            int n = Interlocked.Increment(ref done);      // counted whether or not anyone watches progress
                            progress?.Invoke(n, sp.Chunks);
                        }
                    }
                    catch (Exception e) { Say("Editor " + p.Ep + " stopped sending: " + e.Message); }
                    finally { l?.Dispose(); }
                }
                // workers run until the queue is empty; ones that fail leave the rest to the others, and a second pass picks up what's left
                for (int pass = 0; pass < 3 && done < sp.Chunks && !cancel.IsCancellationRequested; pass++)
                    await Task.WhenAll(from.Where(p => !strikes.TryGetValue(p.Key, out int s) || s < 2).Take(3).Select(p => Task.Run(() => Worker(p)))).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                if (done < sp.Chunks) continue;
                string tmpDir = Path.Combine(Library.Folder, "incoming");
                Directory.CreateDirectory(tmpDir);
                string tmp = Path.Combine(tmpDir, id + ".part");
                File.WriteAllBytes(tmp, data);
                try
                {
                    var opened = MissionPack.Open(tmp);
                    if (opened.Id != id) throw new InvalidDataException("the pack received is not the one listed");
                    var kept = Library.Add(tmp, id);
                    Trust.Note(sp.Creator, sp.Manifest.creator.xuid, sp.Fingerprint);
                    Say("Downloaded " + sp.Manifest.name + " by " + sp.Creator + " (" + sp.Size + " bytes from " + from.Count + " editor" + (from.Count == 1 ? "" : "s") + "): checked.");
                    Changes();
                    return kept;
                }
                catch { try { File.Delete(tmp); } catch { } throw; }
            }
            throw new IOException("no editor that lists it sent the whole mission; try again later");
        }

        public void Dispose()
        {
            if (closed) return;
            closed = true;
            SaveKnown();
            Votes.Save();
            try { listener?.Stop(); } catch { }
            try { lanSock?.Close(); } catch { }
            Punch?.Dispose();
            try { Router?.Close(); } catch { }      // the port is given back (at most a second and a half; it would lapse within the hour anyway)
            Dht?.Dispose();
        }
    }
}
