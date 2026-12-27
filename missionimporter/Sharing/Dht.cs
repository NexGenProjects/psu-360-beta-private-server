using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// A client of BitTorrent's public mainline DHT (BEP 5, KRPC over UDP, added 2026-12-22: missions shared over the internet with no server
    /// of ours). Level Editors find each other by announcing on, and asking for peers of, one fixed info-hash, Rendezvous (SHA-1 of
    /// "psu-mission-share-v1"); then they talk their own protocol, over TCP on the same port number (PeerLink) or on this socket (Punch). To others only DHT messages are sent: ping,
    /// find_node, get_peers and announce_peer, and the answers to them. What it tells the DHT is this PC's IP address and port, nothing else.
    ///
    /// It bootstraps from the well-known routers and from the nodes it knew last time (%LOCALAPPDATA%\PSUPrivateServer\dht-nodes.dat: its
    /// node id and up to 300 nodes). It answers other nodes' queries as BEP 5 asks (a DHT node that never answers is dropped by the others),
    /// keeping at most 64 info-hashes of 100 peers each for 30 minutes. Everything received is hostile: datagrams over 4 KB are dropped,
    /// bencode is read with limits (Bencode.Decode), queries are rate-limited per IP address (10 a second) and overall, nodes and peers on
    /// private, loopback or multicast addresses or ports under 1024 are ignored, and answers are matched to the query they answer by
    /// transaction id and address.
    /// </summary>
    public sealed class Dht : IDisposable
    {
        public static readonly byte[] Rendezvous = SHA1Of(Encoding.ASCII.GetBytes("psu-mission-share-v1" + (Net.Apart == null ? "" : " check " + Net.Apart)));
        /// <summary>
        /// The bootstrap routers. PSU_DHT_ROUTERS (host:port,host:port) puts others in their place and PSU_DHT_CACHE another node cache: for
        /// checking what happens when the DHT can't be reached (ShareCommand --share-test ... deaddht points them at an address that never answers).
        /// </summary>
        public static (string Host, int Port)[] Routers => Environment.GetEnvironmentVariable("PSU_DHT_ROUTERS") is string env && env.Length > 0
            ? env.Split(',').Select(x => x.Trim().Split(':')).Where(x => x.Length == 2 && int.TryParse(x[1], out _)).Select(x => (x[0], int.Parse(x[1]))).ToArray()
            : new[] { ("router.bittorrent.com", 6881), ("dht.transmissionbt.com", 6881), ("router.utorrent.com", 6881) };
        public static string CachePath => Environment.GetEnvironmentVariable("PSU_DHT_CACHE") is string c && c.Length > 0 ? c
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "dht-nodes.dat");
        const int K = 8, MaxNodes = 2000, MaxDatagram = 4096;

        public sealed class Node { public byte[] Id; public IPEndPoint Ep; public DateTime Replied; public int Fails; }
        sealed class Pending { public IPEndPoint To; public TaskCompletionSource<Bencode.Dict> Done; }

        readonly Socket udp;
        readonly Dictionary<string, Node> nodes = new Dictionary<string, Node>();
        readonly ConcurrentDictionary<int, Pending> pending = new ConcurrentDictionary<int, Pending>();
        readonly Dictionary<string, Dictionary<string, (IPEndPoint Ep, DateTime At)>> stored = new Dictionary<string, Dictionary<string, (IPEndPoint, DateTime)>>();
        readonly RateLimit perIp = new RateLimit(10, 20), overall = new RateLimit(300, 600);
        readonly Thread reader;
        byte[] secret = Random(16), oldSecret = Random(16);
        DateTime secretAt = DateTime.UtcNow;
        int tid = new System.Random().Next(65536);
        volatile bool closed;

        public byte[] Id { get; private set; }
        public int Port { get; }
        public Action<string> Log = s => { };
        /// <summary>What comes in on this socket and isn't the DHT's: the editors' own packets (Punch.cs, added 2026-12-24).</summary>
        public Action<byte[], IPEndPoint> Other;
        public void SendRaw(byte[] b, IPEndPoint to) { if (closed) return; try { udp.SendTo(b, to); } catch (SocketException) { } catch (ObjectDisposedException) { } }
        /// <summary>This PC's address as DHT nodes see it (the "ip" BEP 42 adds to answers), once one has said.</summary>
        public IPEndPoint External { get; private set; }
        public long Sent, Received, Answered;
        public int NodeCount { get { lock (nodes) return nodes.Values.Count(n => n.Fails < 3); } }

        public Dht(int port)
        {
            udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            Net.NoConnReset(udp);
            udp.ReceiveBufferSize = udp.SendBufferSize = 1 << 20;
            udp.Bind(new IPEndPoint(IPAddress.Any, port));
            Port = ((IPEndPoint)udp.LocalEndPoint).Port;
            Id = LoadCache() ?? Random(20);
            reader = new Thread(Read) { IsBackground = true, Name = "DHT" };
            reader.Start();
        }

        static byte[] SHA1Of(byte[] b) { using (var h = SHA1.Create()) return h.ComputeHash(b); }
        static byte[] Random(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
        static string Key(IPEndPoint e) => e.ToString();
        public static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();

        static int Cmp(byte[] a, byte[] b, byte[] target)
        {
            for (int i = 0; i < 20; i++)
            {
                int x = a[i] ^ target[i], y = b[i] ^ target[i];
                if (x != y) return x.CompareTo(y);
            }
            return 0;
        }

        // ---------------- node cache
        byte[] LoadCache()
        {
            try
            {
                if (!File.Exists(CachePath)) return null;
                var b = File.ReadAllBytes(CachePath);
                if (b.Length < 20 || b.Length > 20 + 26 * 1000) return null;
                for (int at = 20; at + 26 <= b.Length; at += 26)
                {
                    var ep = Net.FromCompact(b, at + 20);
                    if (Net.IsPublic(ep.Address) && ep.Port > 0) lock (nodes) nodes[Key(ep)] = new Node { Id = b.Skip(at).Take(20).ToArray(), Ep = ep, Replied = DateTime.MinValue };
                }
                return b.Take(20).ToArray();
            }
            catch { return null; }
        }

        public void SaveCache()
        {
            try
            {
                List<Node> keep;
                lock (nodes) keep = nodes.Values.Where(n => n.Fails < 2).OrderByDescending(n => n.Replied).Take(300).ToList();
                if (keep.Count == 0) return;
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath));
                using (var o = new MemoryStream())
                {
                    o.Write(Id, 0, 20);
                    foreach (var n in keep) { o.Write(n.Id, 0, 20); o.Write(Net.Compact(n.Ep), 0, 6); }
                    File.WriteAllBytes(CachePath, o.ToArray());
                }
            }
            catch { }
        }

        // ---------------- sending and matching answers
        void Send(IPEndPoint to, Bencode.Dict msg)
        {
            if (closed) return;
            try { var b = Bencode.Encode(msg); udp.SendTo(b, to); Interlocked.Increment(ref Sent); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        /// <summary>Sends a query and waits for its answer (the "r" dictionary), or null after the timeout or an error.</summary>
        public async Task<Bencode.Dict> Query(IPEndPoint to, string method, Bencode.Dict args, int timeoutMs = 2500)
        {
            int t = Interlocked.Increment(ref tid) & 0xFFFF;
            var p = new Pending { To = to, Done = new TaskCompletionSource<Bencode.Dict>(TaskCreationOptions.RunContinuationsAsynchronously) };
            pending[t] = p;
            args.Set("id", Id);
            Send(to, new Bencode.Dict().Set("t", new[] { (byte)(t >> 8), (byte)t }).Set("y", "q").Set("q", method).Set("a", args));
            var done = await Task.WhenAny(p.Done.Task, Task.Delay(timeoutMs)).ConfigureAwait(false);
            pending.TryRemove(t, out _);
            var r = done == p.Done.Task ? p.Done.Task.Result : null;
            lock (nodes)
                if (nodes.TryGetValue(Key(to), out var n)) { if (r == null) n.Fails++; else { n.Fails = 0; n.Replied = DateTime.UtcNow; } }
            if (r != null) Learn(r.Bytes("id"), to);
            return r;
        }

        void Learn(byte[] id, IPEndPoint ep)
        {
            if (id == null || id.Length != 20 || !Net.IsPublic(ep.Address) || ep.Port == 0) return;
            lock (nodes)
            {
                if (!nodes.TryGetValue(Key(ep), out var n))
                {
                    if (nodes.Count >= MaxNodes)
                    {
                        var worst = nodes.Values.OrderByDescending(x => x.Fails).ThenBy(x => x.Replied).First();
                        if (worst.Fails == 0 && worst.Replied > DateTime.UtcNow.AddMinutes(-15)) return;
                        nodes.Remove(Key(worst.Ep));
                    }
                    nodes[Key(ep)] = n = new Node { Ep = ep };
                }
                n.Id = id; n.Replied = DateTime.UtcNow; n.Fails = 0;
            }
        }

        void Read()
        {
            var buf = new byte[65536];
            while (!closed)
            {
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                int len;
                try { len = udp.ReceiveFrom(buf, ref from); }
                catch (SocketException) { continue; }
                catch (ObjectDisposedException) { return; }
                var ep = (IPEndPoint)from;
                if (Punch.Mine(buf, len)) { var mine = new byte[len]; Buffer.BlockCopy(buf, 0, mine, 0, len); try { Other?.Invoke(mine, ep); } catch { } continue; }
                if (len > MaxDatagram || !overall.Allow("all")) continue;
                Interlocked.Increment(ref Received);
                if (!(Bencode.Decode(buf, len) is Bencode.Dict msg)) continue;
                var t = msg.Bytes("t");
                string y = msg.Str("y");
                try
                {
                    if ((y == "r" || y == "e") && t != null && t.Length == 2)
                    {
                        int id = t[0] << 8 | t[1];
                        if (pending.TryGetValue(id, out var p) && p.To.Equals(ep))
                        {
                            var r = y == "r" ? msg.D("r") : null;
                            if (r != null)
                            {
                                var ip = msg.Bytes("ip");
                                if (ip != null && ip.Length == 6) External = Net.FromCompact(ip, 0);
                            }
                            p.Done.TrySetResult(r);
                        }
                    }
                    else if (y == "q" && t != null && t.Length <= 16 && perIp.Allow(ep.Address.ToString())) Answer(ep, t, msg);
                }
                catch { }
            }
        }

        // ---------------- answering other nodes (BEP 5)
        byte[] TokenFor(IPAddress a, byte[] s) => SHA1Of(s.Concat(a.GetAddressBytes()).ToArray()).Take(8).ToArray();

        void Answer(IPEndPoint from, byte[] t, Bencode.Dict msg)
        {
            if ((DateTime.UtcNow - secretAt).TotalMinutes > 5) { oldSecret = secret; secret = Random(16); secretAt = DateTime.UtcNow; }
            var a = msg.D("a");
            string q = msg.Str("q");
            var id = a?.Bytes("id");
            if (id == null || id.Length != 20) { Error(from, t, 203, "bad query"); return; }
            var r = new Bencode.Dict().Set("id", Id);
            switch (q)
            {
                case "ping": break;
                case "find_node":
                    {
                        var target = a.Bytes("target");
                        if (target == null || target.Length != 20) { Error(from, t, 203, "bad target"); return; }
                        r.Set("nodes", CompactNodes(Closest(target, K)));
                        break;
                    }
                case "get_peers":
                    {
                        var ih = a.Bytes("info_hash");
                        if (ih == null || ih.Length != 20) { Error(from, t, 203, "bad info_hash"); return; }
                        r.Set("token", TokenFor(from.Address, secret));
                        var values = Peers(ih).Take(50).Select(Net.Compact).Cast<object>().ToList();
                        if (values.Count > 0) r.Set("values", values);
                        r.Set("nodes", CompactNodes(Closest(ih, K)));
                        break;
                    }
                case "announce_peer":
                    {
                        var ih = a.Bytes("info_hash");
                        var tok = a.Bytes("token");
                        if (ih == null || ih.Length != 20 || tok == null) { Error(from, t, 203, "bad announce"); return; }
                        if (!tok.SequenceEqual(TokenFor(from.Address, secret)) && !tok.SequenceEqual(TokenFor(from.Address, oldSecret))) { Error(from, t, 203, "bad token"); return; }
                        int port = a.Int("implied_port") == 1 ? from.Port : (int)(a.Int("port") ?? 0);
                        if (port <= 0 || port > 65535) { Error(from, t, 203, "bad port"); return; }
                        Store(ih, new IPEndPoint(from.Address, port));
                        break;
                    }
                default: Error(from, t, 204, "Method Unknown"); return;
            }
            Interlocked.Increment(ref Answered);
            Send(from, new Bencode.Dict().Set("t", t).Set("y", "r").Set("r", r).Set("ip", Net.Compact(from)));
        }

        void Error(IPEndPoint to, byte[] t, int code, string text) =>
            Send(to, new Bencode.Dict().Set("t", t).Set("y", "e").Set("e", new List<object> { (long)code, Encoding.ASCII.GetBytes(text) }));

        void Store(byte[] ih, IPEndPoint ep)
        {
            lock (stored)
            {
                string k = Hex(ih);
                if (!stored.TryGetValue(k, out var set))
                {
                    if (stored.Count >= 64)
                    {
                        var oldest = stored.OrderBy(s => s.Value.Values.Select(v => v.At).DefaultIfEmpty(DateTime.MinValue).Max()).First().Key;
                        stored.Remove(oldest);
                    }
                    stored[k] = set = new Dictionary<string, (IPEndPoint, DateTime)>();
                }
                if (set.Count >= 100 && !set.ContainsKey(Key(ep))) set.Remove(set.OrderBy(v => v.Value.At).First().Key);
                set[Key(ep)] = (ep, DateTime.UtcNow);
            }
        }

        List<IPEndPoint> Peers(byte[] ih)
        {
            lock (stored)
            {
                if (!stored.TryGetValue(Hex(ih), out var set)) return new List<IPEndPoint>();
                foreach (var k in set.Where(v => (DateTime.UtcNow - v.Value.At).TotalMinutes > 30).Select(v => v.Key).ToList()) set.Remove(k);
                return set.Values.Select(v => v.Ep).ToList();
            }
        }

        /// <summary>
        /// A node that says it is this near a target is lying: with some ten million nodes the nearest honest one shares about 24 bits with it. Such nodes answer every
        /// question with an id made up to be the nearest, list nobody and take no announcement. Until 2026-12-25 a lookup believed them: it ended after 8 of them, no
        /// Level Editor was announced any more and none was found.
        /// </summary>
        static bool TooNear(byte[] id, byte[] target)
        {
            int bits = 0;
            for (int i = 0; i < 20; i++)
            {
                int x = id[i] ^ target[i];
                if (x == 0) { bits += 8; continue; }
                while ((x & 0x80) == 0) { bits++; x <<= 1; }
                break;
            }
            return bits > MostShared;
        }
        const int MostShared = 36;

        List<Node> Closest(byte[] target, int n)
        {
            lock (nodes)
                return nodes.Values.Where(x => x.Fails < 3 && x.Id != null && !TooNear(x.Id, target)).OrderBy(x => x.Id, Comparer<byte[]>.Create((p, q) => Cmp(p, q, target))).Take(n).ToList();
        }

        static byte[] CompactNodes(IEnumerable<Node> list)
        {
            using (var o = new MemoryStream())
            {
                foreach (var n in list) { o.Write(n.Id, 0, 20); o.Write(Net.Compact(n.Ep), 0, 6); }
                return o.ToArray();
            }
        }

        static IEnumerable<(byte[] Id, IPEndPoint Ep)> ParseNodes(byte[] b)
        {
            if (b == null) yield break;
            for (int at = 0; at + 26 <= b.Length && at < 26 * 64; at += 26)
            {
                var ep = Net.FromCompact(b, at + 20);
                if (Net.IsPublic(ep.Address) && ep.Port >= 1) yield return (b.Skip(at).Take(20).ToArray(), ep);
            }
        }

        // ---------------- looking up
        /// <summary>Resolves the routers and asks them, and the cached nodes, for the nodes nearest this node's id, filling the table.</summary>
        public async Task<int> Bootstrap()
        {
            var seeds = new List<IPEndPoint>();
            foreach (var (host, port) in Routers)
            {
                try
                {
                    var addrs = IPAddress.TryParse(host, out var lit) ? new[] { lit } : await Dns.GetHostAddressesAsync(host).ConfigureAwait(false);
                    seeds.AddRange(addrs.Where(x => x.AddressFamily == AddressFamily.InterNetwork).Take(2).Select(x => new IPEndPoint(x, port)));
                    Log("router " + host + ": " + string.Join(", ", addrs.Where(x => x.AddressFamily == AddressFamily.InterNetwork).Take(2)));
                }
                catch (Exception e) { Log("router " + host + " didn't resolve: " + e.Message); }
            }
            await Lookup(Id, false, seeds).ConfigureAwait(false);
            SaveCache();
            return NodeCount;
        }

        public sealed class Result { public List<IPEndPoint> Peers = new List<IPEndPoint>(); public int Queried, Answered, Announced, Opened, Liars; }

        /// <summary>
        /// The iterative lookup of BEP 5: asks the nodes nearest target (up to 8 at a time) for nearer ones until the 8 nearest that answered
        /// have all been asked. getPeers: get_peers instead of find_node, collecting peers; announcePort &gt; 0: then announce_peer to the 8
        /// nearest that gave a token (implied_port, so the port the DHT sees, which is the TCP port too, is the one stored).
        /// </summary>
        public async Task<Result> Lookup(byte[] target, bool getPeers, IEnumerable<IPEndPoint> seeds = null, int announcePort = 0, int openPort = 0)
        {
            var res = new Result();
            var cand = new Dictionary<string, (byte[] Id, IPEndPoint Ep)>();
            foreach (var n in Closest(target, 32)) cand[Key(n.Ep)] = (n.Id, n.Ep);
            var asked = new HashSet<string>();
            var answered = new List<(byte[] Id, IPEndPoint Ep, byte[] Token)>();
            var peers = new HashSet<string>();
            var seedList = (seeds ?? Enumerable.Empty<IPEndPoint>()).ToList();
            var stop = DateTime.UtcNow.AddSeconds(30);
            for (int round = 0; round < 20 && DateTime.UtcNow < stop && !closed; round++)
            {
                var batch = new List<IPEndPoint>();
                if (round == 0) batch.AddRange(seedList);
                batch.AddRange(cand.Values.Where(c => !asked.Contains(Key(c.Ep)) && c.Id != null)
                    .OrderBy(c => c.Id, Comparer<byte[]>.Create((p, q) => Cmp(p, q, target))).Take(K).Select(c => c.Ep));
                if (round > 0 && answered.Count >= K)
                {
                    // done when nothing waiting is nearer than the 8th nearest that answered
                    var kth = answered.OrderBy(x => x.Id, Comparer<byte[]>.Create((p, q) => Cmp(p, q, target))).Skip(K - 1).First().Id;
                    batch = batch.Where(ep => cand.TryGetValue(Key(ep), out var c) && Cmp(c.Id, kth, target) < 0).ToList();
                }
                batch = batch.Where(ep => asked.Add(Key(ep))).ToList();
                if (batch.Count == 0) break;
                res.Queried += batch.Count;
                var asks = batch.Select(ep => (ep, task: Query(ep, getPeers ? "get_peers" : "find_node",
                    getPeers ? new Bencode.Dict().Set("info_hash", target) : new Bencode.Dict().Set("target", target)))).ToList();
                await Task.WhenAll(asks.Select(x => x.task)).ConfigureAwait(false);
                foreach (var (ep, task) in asks)
                {
                    var r = task.Result;
                    if (r == null) continue;
                    var id = r.Bytes("id");
                    if (id == null || id.Length != 20) continue;
                    // not the id others know it by, or one no honest node has: nothing it says counts (added 2026-12-25)
                    if (TooNear(id, target) || cand.TryGetValue(Key(ep), out var known) && known.Id != null && !known.Id.SequenceEqual(id)) { res.Liars++; continue; }
                    res.Answered++;
                    answered.Add((id, ep, r.Bytes("token")));
                    foreach (var (nid, nep) in ParseNodes(r.Bytes("nodes")))
                        if (!TooNear(nid, target) && !cand.ContainsKey(Key(nep)) && cand.Count < 2000) cand[Key(nep)] = (nid, nep);
                    foreach (var v in r.L("values") ?? new List<object>())
                        if (v is byte[] b && b.Length == 6 && peers.Count < 500)
                        {
                            var pe = Net.FromCompact(b, 0);
                            if (Net.IsPublic(pe.Address) && pe.Port >= 1024 && peers.Add(Key(pe))) res.Peers.Add(pe);
                        }
                }
            }
            if (getPeers && announcePort > 0)
            {
                var to = answered.Where(x => x.Token != null && x.Token.Length <= 64)
                    .OrderBy(x => x.Id, Comparer<byte[]>.Create((p, q) => Cmp(p, q, target))).Take(K + 4).ToList();      // four more than needed: some leave within the half hour
                var acks = await Task.WhenAll(to.Select(x => Query(x.Ep, "announce_peer", new Bencode.Dict()
                    .Set("info_hash", target).Set("port", announcePort).Set("implied_port", 1).Set("token", x.Token)))).ConfigureAwait(false);
                res.Announced = acks.Count(a => a != null);
                // the router opened another port than the one packets leave by: that one lets anybody in, so an editor whose router changes ports for every address
                // (many lines in Japan) can still call here. Listed beside the first (added 2026-12-25)
                if (openPort > 0)
                {
                    var open = await Task.WhenAll(to.Select(x => Query(x.Ep, "announce_peer", new Bencode.Dict()
                        .Set("info_hash", target).Set("port", openPort).Set("token", x.Token)))).ConfigureAwait(false);
                    res.Opened = open.Count(a => a != null);
                }
            }
            return res;
        }

        public void Dispose()
        {
            if (closed) return;
            closed = true;
            SaveCache();
            try { udp.Close(); } catch { }
        }
    }
}
