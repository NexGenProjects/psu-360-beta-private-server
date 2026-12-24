using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace MissionImporter.Sharing
{
    /// <summary>What the peer service asks another editor over: TCP (PeerLink) or UDP through two home routers (UdpLink).</summary>
    public interface IPeerLink : IDisposable
    {
        byte[] TheirId { get; }
        long TheirCv { get; }
        Bencode.Dict Ask(string q, Bencode.Dict a = null, int maxBytes = PeerLink.MaxFrame);
    }

    /// <summary>
    /// Editors behind home routers reaching each other with nobody in between (added 2026-12-24: 'we want it to be able to be strangers', 'go back to the bit
    /// torrent idea'). BitTorrent's DHT hands out the address each editor's UDP packets come from. A router lets packets in from an address its own PC has just
    /// sent to; so when both editors, having found each other, send to each other's address, both routers let the other in. It uses the DHT's own UDP socket,
    /// as that is the one the address belongs to. It can't work when a router gives a new port to every address sent to (some mobile and company networks),
    /// unless the other editor's port is open.
    ///
    /// Packets start with B5 'PSM' (a DHT message starts with 'd') and a type:
    ///   1 HI   nonce(8) id(20), padded to 64    I am here: sent until answered, then every 20 seconds, which keeps the routers' way open
    ///   2 YO   the nonce, a cookie(8), id(20)   the answer. Everything after must carry the cookie, which only that address was sent: nobody can have answers
    ///                                           thrown at somebody else by writing their address on a question
    ///   3 ASK  cookie, number(8), {q, a}        a question, the same as PeerLink's; asked again until answered
    ///   4 BIT  number, total(4), index(2), data one 1024-byte piece of the bencoded answer {r} or {e}; the first 16 come by themselves
    ///   5 MORE cookie, number, count(1), indexes(2 each)   the pieces the asker still lacks; it asks for more at once while none are lost
    ///   7 MEET cookie, address(6)               another editor that wants to meet you: call it now (told by an editor both know)
    /// </summary>
    public sealed class Punch : IDisposable
    {
        static readonly byte[] Head = { 0xB5, (byte)'P', (byte)'S', (byte)'M' };
        const int Piece = 1024, FirstPieces = 16, MostFar = 200;
        const double Alive = 65;

        sealed class Far
        {
            public IPEndPoint Ep; public DateTime Wanted, SentHi, Heard; public byte[] Nonce = Random(8), Cookie, Id;
            public double Trip = .25;      // seconds there and back, from its answers
            public bool Ready(DateTime now) => Cookie != null && (now - Heard).TotalSeconds < Alive;
        }
        sealed class Answer { public byte[] Data; public DateTime At; }
        sealed class Asking { public byte[][] Got; public int Count, Total = -1; public DateTime Progress = DateTime.UtcNow; public readonly object Gate = new object(); }

        readonly Action<byte[], IPEndPoint> send;
        readonly Func<string, Bencode.Dict, IPEndPoint, Bencode.Dict> handle;
        readonly byte[] myId, secret = Random(16);
        readonly Dictionary<string, Far> fars = new Dictionary<string, Far>();
        readonly Dictionary<string, Answer> answers = new Dictionary<string, Answer>();
        readonly Dictionary<string, Asking> asking = new Dictionary<string, Asking>();
        readonly RateLimit hellos = new RateLimit(5, 20), hellosAll = new RateLimit(100, 200), asks = new RateLimit(100, 200), pieces = new RateLimit(4000, 8000), meets = new RateLimit(0.2, 20);
        readonly Thread caller;
        volatile bool closed;
        /// <summary>A way to an editor is open (its address and id), first or again.</summary>
        public Action<IPEndPoint, byte[]> Opened = (e, i) => { };
        public Func<IPEndPoint, bool> Allowed = e => Net.IsPublic(e.Address) && e.Port >= 1024;

        public Punch(byte[] myId, Action<byte[], IPEndPoint> send, Func<string, Bencode.Dict, IPEndPoint, Bencode.Dict> handle)
        {
            this.myId = myId; this.send = send; this.handle = handle;
            caller = new Thread(Call) { IsBackground = true, Name = "share punch" };
            caller.Start();
        }

        static byte[] Random(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
        static byte[] Pack(byte type, params byte[][] parts)
        {
            var o = new byte[5 + parts.Sum(p => p.Length)];
            Head.CopyTo(o, 0); o[4] = type;
            int at = 5;
            foreach (var p in parts) { p.CopyTo(o, at); at += p.Length; }
            return o;
        }
        static byte[] Cut(byte[] b, int at, int n) { var o = new byte[n]; Buffer.BlockCopy(b, at, o, 0, n); return o; }
        public static bool Mine(byte[] b, int len) => len >= 5 && b[0] == Head[0] && b[1] == Head[1] && b[2] == Head[2] && b[3] == Head[3];
        byte[] CookieFor(IPEndPoint e) { using (var h = new HMACSHA1(secret)) return Cut(h.ComputeHash(Net.Compact(e)), 0, 8); }
        bool CookieGood(byte[] b, int at, IPEndPoint from) { var c = CookieFor(from); int d = 0; for (int i = 0; i < 8; i++) d |= c[i] ^ b[at + i]; return d == 0; }

        // ---------------- meeting
        /// <summary>Calls an editor until it answers, for 20 minutes: it may only find this one when it next asks the DHT.</summary>
        public void Want(IPEndPoint ep)
        {
            if (!Allowed(ep)) return;
            lock (fars)
            {
                if (fars.TryGetValue(ep.ToString(), out var f)) { f.Wanted = DateTime.UtcNow; return; }
                if (fars.Count >= MostFar) return;
                fars[ep.ToString()] = new Far { Ep = ep, Wanted = DateTime.UtcNow };
            }
        }
        public bool Ready(IPEndPoint ep) { lock (fars) return fars.TryGetValue(ep.ToString(), out var f) && f.Ready(DateTime.UtcNow); }
        /// <summary>How many are being called without an answer yet, and how many are open.</summary>
        public (int Calling, int Open) Count { get { var now = DateTime.UtcNow; lock (fars) return (fars.Values.Count(f => !f.Ready(now)), fars.Values.Count(f => f.Ready(now))); } }

        /// <summary>Tells two editors, both open to this one, of each other.</summary>
        public void Introduce(IPEndPoint a, IPEndPoint b)
        {
            byte[] ca, cb;
            lock (fars)
            {
                var now = DateTime.UtcNow;
                if (!fars.TryGetValue(a.ToString(), out var fa) || !fars.TryGetValue(b.ToString(), out var fb) || !fa.Ready(now) || !fb.Ready(now)) return;
                ca = fa.Cookie; cb = fb.Cookie;
            }
            send(Pack(7, ca, Net.Compact(b)), a); send(Pack(7, cb, Net.Compact(a)), b);
        }

        void Hi(Far f, DateTime now) { f.SentHi = now; send(Pack(1, f.Nonce, myId, new byte[31]), f.Ep); }

        void Call()
        {
            while (!closed)
            {
                try
                {
                    var now = DateTime.UtcNow;
                    List<Far> due;
                    lock (fars)
                    {
                        foreach (var k in fars.Where(x => !x.Value.Ready(now) && (now - x.Value.Wanted).TotalMinutes > 20).Select(x => x.Key).ToList()) fars.Remove(k);
                        // the first half minute every second, then every 5; an open one every 20 (routers forget a quiet way after 30 seconds or more)
                        due = fars.Values.Where(f => (now - f.SentHi).TotalSeconds >= (f.Ready(now) ? 20 : (now - f.Wanted).TotalSeconds < 30 ? 1 : 5)).ToList();
                    }
                    foreach (var f in due) Hi(f, now);
                    lock (answers) foreach (var k in answers.Where(x => (now - x.Value.At).TotalSeconds > 30).Select(x => x.Key).ToList()) answers.Remove(k);
                }
                catch { }
                Thread.Sleep(250);
            }
        }

        // ---------------- a packet
        public void Take(byte[] b, IPEndPoint from)
        {
            if (closed || !Allowed(from)) return;
            string who = from.ToString(), ip = from.Address.ToString();
            var now = DateTime.UtcNow;
            switch (b[4])
            {
                case 1:
                    if (b.Length < 64 || !hellos.Allow(ip) || !hellosAll.Allow("all")) return;
                    var theirs = Cut(b, 13, 20);
                    if (theirs.SequenceEqual(myId)) return;
                    send(Pack(2, Cut(b, 5, 8), CookieFor(from), myId), from);
                    Far back = null;
                    lock (fars)
                    {
                        if (!fars.TryGetValue(who, out var f) && fars.Count < MostFar) fars[who] = f = new Far { Ep = from, Wanted = now };      // it calls: call back at once
                        if (f != null && !f.Ready(now) && (now - f.SentHi).TotalSeconds > .5) back = f;
                    }
                    if (back != null) Hi(back, now);
                    return;
                case 2:
                    if (b.Length != 5 + 8 + 8 + 20) return;
                    bool fresh = false; byte[] id = Cut(b, 21, 20);
                    lock (fars)
                    {
                        if (!fars.TryGetValue(who, out var f) || !Cut(b, 5, 8).SequenceEqual(f.Nonce)) return;
                        if (id.SequenceEqual(myId)) { fars.Remove(who); return; }
                        fresh = !f.Ready(now); f.Cookie = Cut(b, 13, 8); f.Heard = now; f.Id = id;
                    }
                    if (fresh) Task.Run(() => Opened(from, id));
                    return;
                case 3:
                    if (b.Length < 23 || b.Length > 1400 || !CookieGood(b, 5, from) || !asks.Allow(ip)) return;
                    string key = who + " " + Dht.Hex(Cut(b, 13, 8));
                    Answer a;
                    lock (answers)
                    {
                        if (!answers.TryGetValue(key, out a))
                        {
                            if (answers.Count >= 256 || answers.Values.Sum(x => (long)(x.Data?.Length ?? 0)) > 64 << 20) return;
                            answers[key] = a = new Answer { At = now };
                            var q = Cut(b, 21, b.Length - 21);
                            var number = Cut(b, 13, 8);
                            Task.Run(() =>
                            {
                                Bencode.Dict r;
                                try { var d = Bencode.Decode(q) as Bencode.Dict; var x = handle(d.Str("q"), d.D("a") ?? new Bencode.Dict(), from); r = x == null ? new Bencode.Dict().Set("e", "unknown request") : new Bencode.Dict().Set("r", x); }
                                catch (Exception e) { r = new Bencode.Dict().Set("e", e.Message); }
                                a.Data = Bencode.Encode(r); a.At = DateTime.UtcNow;
                                for (int i = 0; i < FirstPieces; i++) Bit(a, number, i, from);
                            });
                            return;
                        }
                    }
                    if (a.Data != null) for (int i = 0; i < FirstPieces; i++) Bit(a, Cut(b, 13, 8), i, from);
                    return;
                case 5:
                    if (b.Length < 24 || b.Length != 22 + 2 * b[21] || !CookieGood(b, 5, from)) return;
                    lock (answers) if (!answers.TryGetValue(who + " " + Dht.Hex(Cut(b, 13, 8)), out a) || a.Data == null) return;
                    a.At = now;
                    if (!pieces.Allow(ip, b[21])) return;
                    for (int i = 0; i < b[21]; i++) Bit(a, Cut(b, 13, 8), b[22 + 2 * i] << 8 | b[23 + 2 * i], from);
                    return;
                case 4:
                    if (b.Length < 20) return;
                    Asking w;
                    lock (asking) if (!asking.TryGetValue(who + " " + Dht.Hex(Cut(b, 5, 8)), out w)) return;
                    int total = b[13] << 24 | b[14] << 16 | b[15] << 8 | b[16], at = b[17] << 8 | b[18];
                    lock (w.Gate)
                    {
                        if (total <= 0 || total > PeerLink.MaxFrame) return;
                        if (w.Total < 0) { w.Total = total; w.Got = new byte[(total + Piece - 1) / Piece][]; }
                        if (total != w.Total || at >= w.Got.Length || w.Got[at] != null || b.Length - 19 != Math.Min(Piece, total - at * Piece)) return;
                        w.Got[at] = Cut(b, 19, b.Length - 19); w.Count++; w.Progress = now;
                        Monitor.PulseAll(w.Gate);
                    }
                    lock (fars) if (fars.TryGetValue(who, out var g)) g.Heard = now;
                    return;
                case 7:
                    if (b.Length != 19 || !CookieGood(b, 5, from) || !meets.Allow(ip)) return;
                    Want(Net.FromCompact(b, 13));
                    return;
            }
        }

        void Bit(Answer a, byte[] number, int i, IPEndPoint to)
        {
            if (i * Piece >= a.Data.Length) return;
            int n = a.Data.Length;
            send(Pack(4, number, new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n, (byte)(i >> 8), (byte)i }, Cut(a.Data, i * Piece, Math.Min(Piece, n - i * Piece))), to);
        }

        // ---------------- asking
        /// <summary>One question and its whole answer. More pieces are asked for at once while they all come, fewer when some are lost.</summary>
        internal Bencode.Dict Ask(IPEndPoint to, string q, Bencode.Dict a, int maxBytes)
        {
            byte[] cookie, number = Random(8);
            Far far;
            lock (fars) cookie = fars.TryGetValue(to.ToString(), out far) && far.Ready(DateTime.UtcNow) ? far.Cookie : throw new IOException("no way to " + to + " now");
            var ask = Pack(3, cookie, number, Bencode.Encode(new Bencode.Dict().Set("q", q).Set("a", a ?? new Bencode.Dict())));
            if (ask.Length > 1300) throw new IOException("a question too long");
            string key = to + " " + Dht.Hex(number);
            var w = new Asking();
            lock (asking) asking[key] = w;
            try
            {
                var due = new Dictionary<int, DateTime>();      // the pieces asked for and not here yet, with when to ask again
                double again = Math.Max(.15, 3 * far.Trip), window = 32, late = Math.Max(.12, 2.5 * far.Trip);      // late: when a piece counts as lost
                bool first = true; int asked = 0;
                DateTime askAt = DateTime.MinValue, began = DateTime.UtcNow;
                byte[] whole = null;
                lock (w.Gate)
                    while (whole == null)
                    {
                        if (closed) throw new IOException("sharing stopped");
                        var now = DateTime.UtcNow;
                        if ((now - w.Progress).TotalSeconds > 8) throw new IOException(to + " stopped answering");
                        if (w.Total < 0) { if (now >= askAt) { send(ask, to); asked++; askAt = now.AddSeconds(again); again = Math.Min(2, again * 1.5); } }
                        else
                        {
                            if (w.Total > maxBytes) throw new IOException("a message too big (" + w.Total + " bytes)");
                            if (w.Count == w.Got.Length) { whole = new byte[w.Total]; for (int i = 0; i < w.Got.Length; i++) w.Got[i].CopyTo(whole, i * Piece); break; }
                            if (first)      // these came unasked
                            {
                                first = false;
                                if (asked == 1) far.Trip = .7 * far.Trip + .3 * Math.Max(.01, (now - began).TotalSeconds);
                                late = Math.Max(.12, 2.5 * far.Trip);
                                for (int i = 0; i < Math.Min(FirstPieces, w.Got.Length); i++) due[i] = now.AddSeconds(late);
                            }
                            foreach (var i in due.Keys.Where(i => w.Got[i] != null).ToList()) { due.Remove(i); window = Math.Min(256, window + .5); }
                            var lost = due.Where(x => x.Value <= now).Select(x => x.Key).ToList();
                            if (lost.Count > 0) window = Math.Max(16, window * .7);
                            var want = lost.Take((int)window).ToList();
                            for (int i = 0; i < w.Got.Length && due.Count + want.Count - lost.Count < window; i++) if (w.Got[i] == null && !due.ContainsKey(i)) want.Add(i);
                            foreach (var i in want) due[i] = now.AddSeconds(late);
                            for (int at = 0; at < want.Count; at += 64)
                            {
                                var some = want.Skip(at).Take(64).ToList();
                                send(Pack(5, cookie, number, new[] { (byte)some.Count }, some.SelectMany(i => new[] { (byte)(i >> 8), (byte)i }).ToArray()), to);
                            }
                        }
                        Monitor.Wait(w.Gate, 20);
                    }
                var d = Bencode.Decode(whole) as Bencode.Dict ?? throw new IOException(to + " sent something that isn't a message");
                var e = d.Str("e");
                if (e != null) throw new IOException(to + " said: " + (e.Length > 200 ? e.Substring(0, 200) : e));
                return d.D("r") ?? throw new IOException(to + " sent no answer");
            }
            finally { lock (asking) asking.Remove(key); }
        }

        public void Dispose() { closed = true; }
    }

    /// <summary>PeerLink's questions over a way Punch opened.</summary>
    public sealed class UdpLink : IPeerLink
    {
        readonly Punch punch; readonly IPEndPoint to;
        public byte[] TheirId { get; }
        public long TheirCv { get; }
        public UdpLink(Punch p, IPEndPoint to, byte[] myId, int myPort)
        {
            punch = p; this.to = to;
            var r = Ask("hello", new Bencode.Dict().Set("id", myId).Set("port", myPort), 4096);
            TheirId = r.Bytes("id"); TheirCv = r.Int("cv") ?? 0;
            if (TheirId == null || TheirId.Length != 20) throw new IOException(to + " gave no id");
        }
        public Bencode.Dict Ask(string q, Bencode.Dict a = null, int maxBytes = PeerLink.MaxFrame) => punch.Ask(to, q, a, maxBytes);
        public void Dispose() { }
    }
}
