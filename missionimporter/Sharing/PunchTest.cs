using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// Punch between two editors behind make-believe home routers (added 2026-12-24), as one PC can't be two homes: each router gives its editor one outside
    /// address and lets a packet in only from an address its editor has sent to in the last 30 seconds; the way between takes 40 ms and loses, doubles and
    /// swaps packets. Also a router that gives a new port to each address (where punching must fail, unless the other side's port is open), and strangers' junk.
    /// </summary>
    static class PunchTest
    {
        sealed class Router
        {
            public string Ip; public bool Changing, Open;
            public readonly Dictionary<string, DateTime> Sent = new Dictionary<string, DateTime>(); public readonly Dictionary<string, int> Ports = new Dictionary<string, int>();
            int next = 40000;
            public Punch Inside;
            public IPEndPoint Out(IPEndPoint to)
            {
                lock (Sent)
                {
                    int port = 31000;
                    if (Changing && !Ports.TryGetValue(to.ToString(), out port)) Ports[to.ToString()] = port = ++next;
                    Sent[port + ">" + to] = DateTime.UtcNow;
                    return new IPEndPoint(IPAddress.Parse(Ip), port);
                }
            }
            public bool In(int port, IPEndPoint from) { lock (Sent) return Open && port == 31000 || Sent.TryGetValue(port + ">" + from, out var at) && (DateTime.UtcNow - at).TotalSeconds < 30; }
        }

        sealed class Net2
        {
            public readonly Dictionary<string, Router> Homes = new Dictionary<string, Router>();
            public double Loss; public long Packets, Lost, Shut;
            readonly Random dice = new Random(5);
            public Router Home(string ip, byte[] id, Func<string, Bencode.Dict, IPEndPoint, Bencode.Dict> handle, bool changing = false, bool open = false)
            {
                var r = new Router { Ip = ip, Changing = changing, Open = open }; Homes[ip] = r;
                r.Inside = new Punch(id, (b, to) => Send(r, b, to), handle);
                return r;
            }
            void Send(Router r, byte[] b, IPEndPoint to)
            {
                var from = r.Out(to); int copies = 1, wait = 40;
                lock (dice) { Packets++; if (dice.NextDouble() < Loss) { Lost++; return; } if (dice.NextDouble() < Loss / 4) copies = 2; if (dice.NextDouble() < Loss) wait += dice.Next(40); }
                for (int i = 0; i < copies; i++)
                    Task.Delay(wait).ContinueWith(_ => { if (!Homes.TryGetValue(to.Address.ToString(), out var h)) return; if (!h.In(to.Port, from)) { Interlocked.Increment(ref Shut); return; } h.Inside.Take(b, from); });
            }
        }

        /// <summary>Two whole editors (PeerService) that can only reach each other by Punch: B lists A's mission, downloads it, and learns of a third editor from A.</summary>
        public static int Whole(string pack, Action<string> say)
        {
            Environment.SetEnvironmentVariable("PSU_DHT_ROUTERS", "192.0.2.1:6881");      // no real DHT in this check
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "psu-punch-test");
            Environment.SetEnvironmentVariable("PSU_DHT_CACHE", System.IO.Path.Combine(root, "no-nodes.dat"));
            var dirs = new[] { "A", "B", "C" }.Select(x => System.IO.Path.Combine(root, x)).ToArray();
            foreach (var d in dirs) { if (System.IO.Directory.Exists(d)) System.IO.Directory.Delete(d, true); System.IO.Directory.CreateDirectory(d); }
            var orig = MissionPack.Open(pack);
            System.IO.File.Copy(pack, System.IO.Path.Combine(dirs[0], orig.Id + ".psumission"));
            Net.LoopbackIsFar = true;
            bool ok = true;
            void Check(string what, bool good) { say((good ? "ok   " : "BAD  ") + what); ok &= good; }
            bool Wait(Func<bool> f, double s) { var w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < s && !f()) Thread.Sleep(50); return f(); }
            var e = dirs.Select((d, i) => new PeerService(new ShareLibrary(d)) { Echo = x => say("  " + "ABC"[i] + "| " + x) }).ToArray();
            try
            {
                foreach (var x in e) { x.Start(0, false); x.SetInternet(true, false); }
                Check("random ports, all different: " + string.Join(", ", e.Select(x => x.Port)), e.Select(x => x.Port).Distinct().Count() == 3 && e.All(x => x.Port >= 20000 && x.Port < 64000));
                Check("ready", Wait(() => e.All(x => x.Punch != null), 10));
                IPEndPoint At(int i) => new IPEndPoint(IPAddress.Loopback, e[i].Port);
                e[0].AddPeer(At(1), "internet"); e[1].AddPeer(At(0), "internet");      // as the DHT lists them to each other
                Check("B lists A's mission", Wait(() => e[1].Listed().Any(x => x.Pack.Id == orig.Id), 25));
                var got = e[1].Download(orig.Id).GetAwaiter().GetResult();
                Check("B downloaded it, the same bytes", System.IO.File.ReadAllBytes(got.Path).SequenceEqual(System.IO.File.ReadAllBytes(pack)));
                e[0].AddPeer(At(2), "internet"); e[2].AddPeer(At(0), "internet");      // C knows only A
                Check("C lists it, and has met B through A", Wait(() => e[2].Listed().Any(x => x.Pack.Id == orig.Id) && e[2].Punch.Ready(At(1)) && e[1].Punch.Ready(At(2)), 40));
                e[0].SetInternet(false);
                Check("A turned internet sharing off and has nobody left", e[0].Punch == null && e[0].Peers.Count == 0);
            }
            catch (Exception x) { Check(x.Message, false); }
            finally { foreach (var x in e) x.Dispose(); Net.LoopbackIsFar = false; }
            say(ok ? "WHOLE TEST PASSED" : "WHOLE TEST FAILED");
            return ok ? 0 : 1;
        }

        public static int Run(Action<string> say)
        {
            ThreadPool.GetMinThreads(out _, out int io); ThreadPool.SetMinThreads(200, io);
            bool ok = true;
            void Check(string what, bool good) { say((good ? "ok   " : "BAD  ") + what); ok &= good; }
            byte[] R(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
            bool Wait(Func<bool> f, double s) { var w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < s && !f()) Thread.Sleep(20); return f(); }
            var big = R(1 << 20); byte[] ia = R(20), ib = R(20);
            Bencode.Dict Serve(byte[] id, string q, Bencode.Dict a)
            {
                switch (q)
                {
                    case "hello": return new Bencode.Dict().Set("id", id).Set("port", 1).Set("cv", 7);
                    case "chunk": { int i = (int)(a.Int("i") ?? 0), n = 65536; return new Bencode.Dict().Set("b", big.Skip(i * n).Take(n).ToArray()); }
                    case "all": return new Bencode.Dict().Set("b", big);
                    case "bad": throw new InvalidOperationException("not shared here");
                    default: return null;
                }
            }
            foreach (double loss in new[] { 0, .03, .10 })
            {
                var net = new Net2 { Loss = loss };
                var a = net.Home("203.1.1.1", ia, (q, d, f) => Serve(ia, q, d)); var b = net.Home("198.2.2.2", ib, (q, d, f) => Serve(ib, q, d));
                IPEndPoint ea = new IPEndPoint(IPAddress.Parse("203.1.1.1"), 31000), eb = new IPEndPoint(IPAddress.Parse("198.2.2.2"), 31000);
                string how = (100 * loss).ToString("0") + "% lost: ";
                a.Inside.Want(eb);
                Thread.Sleep(1500);
                Check(how + "one side calling alone is kept out", !a.Inside.Ready(eb) && net.Shut > 0);
                b.Inside.Want(ea);
                var w = Stopwatch.StartNew();
                bool open = Wait(() => a.Inside.Ready(eb) && b.Inside.Ready(ea), 15);
                Check(how + "both calling: open after " + w.Elapsed.TotalSeconds.ToString("0.0") + " s", open);
                if (!open) continue;
                try
                {
                    using (var l = new UdpLink(a.Inside, eb, ia, 1))
                    {
                        Check(how + "hello says who it is", l.TheirId.SequenceEqual(ib) && l.TheirCv == 7);
                        w.Restart();
                        var got = Enumerable.Range(0, 16).AsParallel().AsOrdered().WithDegreeOfParallelism(3).SelectMany(i => new UdpLink(a.Inside, eb, ia, 1).Ask("chunk", new Bencode.Dict().Set("i", i), 70000).Bytes("b")).ToArray();
                        Check(how + "1 MB in 64 KB pieces, the same bytes, " + (1024 / w.Elapsed.TotalSeconds).ToString("0") + " KB a second", got.SequenceEqual(big));
                        w.Restart();
                        Check(how + "1 MB in one answer, the same bytes", l.Ask("all").Bytes("b").SequenceEqual(big)); say("     " + (1024 / w.Elapsed.TotalSeconds).ToString("0") + " KB a second; " + net.Packets + " packets, " + net.Lost + " lost");
                        string no = null; try { l.Ask("bad"); } catch (Exception e) { no = e.Message; }
                        Check(how + "a refusal comes back as one", no != null && no.Contains("not shared here"));
                        no = null; try { l.Ask("all", null, 1000); } catch (Exception e) { no = e.Message; }
                        Check(how + "an answer bigger than asked for is refused", no != null && no.Contains("too big"));
                    }
                }
                catch (Exception e) { Check(how + e.Message, false); }
                if (loss == 0)
                {
                    // someone at an address nothing was sent to, or without the cookie, gets nothing out of it
                    long before = net.Packets;
                    var ask = new byte[] { 0xB5, (byte)'P', (byte)'S', (byte)'M', 3 }.Concat(R(16)).Concat(Bencode.Encode(new Bencode.Dict().Set("q", "all").Set("a", new Bencode.Dict()))).ToArray();
                    for (int i = 0; i < 50; i++) b.Inside.Take(ask, new IPEndPoint(IPAddress.Parse("192.88.1.9"), 5000));
                    for (int i = 0; i < 200; i++) { var j = R(5 + i * 5); new byte[] { 0xB5, (byte)'P', (byte)'S', (byte)'M', (byte)(i % 9) }.CopyTo(j, 0); b.Inside.Take(j, ea); }
                    Thread.Sleep(300);
                    Check("a question without the cookie is not answered; junk is dropped (" + (net.Packets - before) + " packets sent)", net.Packets - before < 40 && a.Inside.Ready(eb));
                    // a third editor both are open to brings two together
                    var ic = R(20); var c = net.Home("203.9.9.9", ic, (q, d, f) => Serve(ic, q, d)); var id = R(20); var e2 = net.Home("198.7.7.7", id, (q, d, f) => Serve(id, q, d));
                    IPEndPoint ec = new IPEndPoint(IPAddress.Parse("203.9.9.9"), 31000), ee = new IPEndPoint(IPAddress.Parse("198.7.7.7"), 31000);
                    a.Inside.Want(ec); c.Inside.Want(ea); a.Inside.Want(ee); e2.Inside.Want(ea);
                    Wait(() => a.Inside.Ready(ec) && a.Inside.Ready(ee), 10);
                    a.Inside.Introduce(ec, ee);
                    Check("two strangers told of each other by an editor both know", Wait(() => c.Inside.Ready(ee) && e2.Inside.Ready(ec), 10));
                    c.Inside.Dispose(); e2.Inside.Dispose();
                }
                a.Inside.Dispose(); b.Inside.Dispose();
            }
            foreach (bool open in new[] { false, true })
            {
                var net = new Net2(); var a = net.Home("203.1.1.1", ia, (q, d, f) => Serve(ia, q, d), changing: true); var b = net.Home("198.2.2.2", ib, (q, d, f) => Serve(ib, q, d), open: open);
                var eb = new IPEndPoint(IPAddress.Parse("198.2.2.2"), 31000);
                a.Inside.Want(eb); b.Inside.Want(new IPEndPoint(IPAddress.Parse("203.1.1.1"), 31000));
                bool r = Wait(() => a.Inside.Ready(eb), open ? 8 : 6);
                Check(open ? "a router that changes ports, and the other side's port open: reached" : "a router that changes ports, and the other side's closed: not reached, as expected", r == open);
                a.Inside.Dispose(); b.Inside.Dispose();
            }
            say(ok ? "PUNCH TEST PASSED" : "PUNCH TEST FAILED");
            return ok ? 0 : 1;
        }
    }
}
