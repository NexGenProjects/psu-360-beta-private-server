using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using NpcViewer;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// Mission sharing from the command line (added 2026-12-22), to check it without the window:
    ///   --share-serve &lt;folder&gt; &lt;seconds&gt; [port] [internet]   a Level Editor peer sharing the packs in folder (LAN discovery on; internet:
    ///                                               the DHT too, the router left alone), for that long
    ///   --share-test &lt;pack&gt; [deaddht]             two editors on this PC (deaddht: internet on but the DHT unreachable; LAN alone and the
    ///                                               editors met before must carry it): a second process shares the pack, this one finds it on the LAN and
    ///                                               downloads it in chunks; the copy must pass MissionPack.Open and be the same bytes
    ///   --dht-test [two] [map]                     joins BitTorrent's DHT, announces on the rendezvous info-hash and asks for its peers
    ///                                               (two: as two editors on two ports, each must find the other); with map the router is
    ///                                               asked to open a port, which is given back at once
    ///   --punch-test [pack]                        two editors behind two make-believe home routers (PunchTest.cs; added 2026-12-24)
    ///   --setup-check &lt;game folder&gt; &lt;server mission&gt; &lt;model file&gt; &lt;out pack&gt; &lt;empty DATA folder&gt;   Get and set up, start to end (MainForm.SetUpCheck)
    ///   --needs-shot &lt;pack&gt; &lt;DATA folder&gt; &lt;out.png&gt;   the window that says what a mission needs, drawn off screen
    ///   --internet-test &lt;pack&gt; [router]                two editors with no LAN discovery that meet in BitTorrent's real DHT and talk by this home's
    ///                                               outside address (its router must let a PC reach that from inside); router: ports opened on it, given back
    ///   --view-map &lt;pack&gt; &lt;out.png&gt; &lt;game folder&gt; [block]   the View map window drawn off screen
    ///   --pack-big &lt;game folder&gt; &lt;mission&gt; &lt;out&gt; &lt;KB&gt;  a pack of that mission carrying a stand-in model package of that size
    ///                                               (random bytes: a transport check of many chunks, not a model for the game)
    ///   --vote-test, --vote-udp, --vote-net, --vote-shot   the stars and downloads (VoteTest.cs; added 2026-12-26)
    ///   --share-shot &lt;out.png&gt; &lt;folder|default&gt; [seconds] [game folder] [internet]   Mission Explorer Online drawn off screen after listening that long
    /// </summary>
    static class ShareCommand
    {
        public static bool Handles(string a) => VoteTest.Handles(a) || a == "--chooser-shot" || a == "--setup-set" || a == "--share-serve" || a == "--share-test" || a == "--punch-test" || a == "--setup-check" || a == "--needs-shot" || a == "--internet-test" || a == "--view-map" || a == "--dht-test" || a == "--share-shot" || a == "--pack-big";

        static void Out(string s) { Console.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff ") + s); Console.Out.Flush(); }

        public static int Run(string[] a)
        {
            try
            {
                if (VoteTest.Handles(a[0])) return VoteTest.Run(a, Out);
                switch (a[0])
                {
                    case "--share-serve": return Serve(a[1], int.Parse(a[2]), a.Length > 3 && a[3] != "internet" && a[3] != "router" ? int.Parse(a[3]) : 0, a.Contains("internet") || a.Contains("router"), a.Contains("router"));
                    case "--share-test": return Test(a[1], a.Contains("deaddht"));
                    case "--setup-check": return MainForm.SetUpCheck(a[1], a[2], a[3], a[4], a[5], a.Length > 6 ? a[6] : "Forge Check", Out);
                    case "--chooser-shot":      // the tick list of a set, drawn off screen (added 2026-12-25): <pack> <out.png>
                        {
                            Application.EnableVisualStyles();
                            var names = MissionPack.Open(a[1]).Manifest.missions;
                            using (var f = new MissionChooser("Get and set up", "Tick the missions of this pack you want. Ones you have already are left unticked: tick one to put this version in place of the one you got from this creator before, or to keep it beside your own.",
                                "Set up", names.Select((n, i) => (n, i % 7 == 3 ? "you have one of this name" : "", i % 7 != 3))))
                            {
                                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-4000, -4000); f.Show(); Application.DoEvents();
                                using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(a[2]); }
                            }
                            return 0;
                        }
                    case "--setup-set": return MainForm.SetUpSetCheck(a[1], a[2], Out);
                    case "--needs-shot":
                        {
                            Application.EnableVisualStyles();
                            var man = MissionPack.Open(a[1]).Manifest;
                            using (var f = new NeedsForm(man.name, a[2], () => Needs.Of(man, a[2], new Dictionary<string, PspMaps.Installed>())))
                            {
                                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-4000, -4000); f.ShowInTaskbar = false; f.Show(); Application.DoEvents();
                                using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(a[3]); }
                            }
                            return 0;
                        }
                    case "--internet-test": return InternetTest(a[1], a.Contains("router"));
                    case "--punch-test": return PunchTest.Run(Out) + (a.Length > 1 ? PunchTest.Whole(a[1], Out) : 0);
                    case "--view-map": return ViewMap(a);
                    case "--pack-big": return PackBig(a);
                    case "--dht-test": return DhtTest(a.Contains("two"), a.Contains("map")).GetAwaiter().GetResult();
                    default: return Shot(a);
                }
            }
            catch (Exception e) { Out("failed: " + e); return 1; }
        }

        static int Serve(string folder, int seconds, int port, bool internet, bool router = false)
        {
            var svc = new PeerService(new ShareLibrary(folder)) { Echo = s => Out("[serve] " + s) };
            svc.Start(port, true);
            if (internet) svc.SetInternet(true, askRouter: router);      // the check changes the router only when told to ("router"), and gives the port back
            Out("[serve] port " + svc.Port + ", packs " + string.Join(", ", svc.Library.All.Select(p => p.Manifest.name + " " + p.Id.Substring(0, 12))));
            Thread.Sleep(seconds * 1000);
            svc.Dispose();
            Out("[serve] done");
            return 0;
        }

        static bool Has(PeerService s, string id) => s.Listed().Any(x => x.Pack.Id == id);

        static bool WaitFor(Func<bool> ok, double seconds)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < seconds && !ok()) Thread.Sleep(200);
            return ok();
        }

        /// <summary>
        /// Two editors on this PC. deadDht: both have internet sharing on but BitTorrent's DHT can't be reached (its routers are pointed at
        /// 192.0.2.1, an address kept for documentation that never answers, and no node cache), so LAN must carry the mission by itself; then
        /// B starts again with LAN discovery off and must find A from the editors it met before, and download again.
        /// </summary>
        static int Test(string pack, bool deadDht)
        {
            string root = Path.Combine(Path.GetTempPath(), "psu-share-test");
            string fa = Path.Combine(root, "A"), fb = Path.Combine(root, "B");
            foreach (var f in new[] { fa, fb }) { if (Directory.Exists(f)) Directory.Delete(f, true); Directory.CreateDirectory(f); }
            if (deadDht)
            {
                Environment.SetEnvironmentVariable("PSU_DHT_ROUTERS", "192.0.2.1:6881");      // the child process inherits these
                Environment.SetEnvironmentVariable("PSU_DHT_CACHE", Path.Combine(root, "no-nodes.dat"));
                File.Delete(Path.Combine(root, "no-nodes.dat"));
                Out("DHT made unreachable: routers " + string.Join(", ", Dht.Routers.Select(r => r.Host + ":" + r.Port)) + ", node cache " + Dht.CachePath);
            }
            var orig = MissionPack.Open(pack);
            File.Copy(pack, Path.Combine(fa, orig.Id + ".psumission"));
            Out("pack " + orig.Manifest.name + " by " + orig.Manifest.creator.name + ", id " + orig.Id + ", " + new FileInfo(pack).Length + " bytes");

            // editor A: a second process
            var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--share-serve \"" + fa + "\" 120" + (deadDht ? " internet" : ""))
            { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            var child = Process.Start(psi);
            int aPort = 0;
            var ready = new ManualResetEventSlim();
            child.OutputDataReceived += (s, e) =>
            {
                if (e.Data == null) return;
                Console.WriteLine("    A| " + e.Data);
                var m = System.Text.RegularExpressions.Regex.Match(e.Data, @"\[serve\] port (\d+)");
                if (m.Success) { aPort = int.Parse(m.Groups[1].Value); ready.Set(); }
            };
            child.BeginOutputReadLine();
            if (!ready.Wait(20000)) { Out("editor A didn't start"); child.Kill(); return 1; }

            int code = 1;
            try
            {
                // editor B: this process
                using (var b = new PeerService(new ShareLibrary(fb)) { Echo = s => Out("B| " + s) })
                {
                    b.Start(0, true);
                    if (deadDht) b.SetInternet(true, askRouter: false);
                    Out("A serves on " + aPort + ", B on " + b.Port + "; waiting for B to find A on the LAN" + (deadDht ? " (B's DHT: " + b.DhtState + ")" : ""));
                    var sw = Stopwatch.StartNew();
                    bool viaLan = WaitFor(() => Has(b, orig.Id), 20);
                    Out(viaLan ? "B found A's pack through LAN discovery after " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s" + (deadDht ? ", while B's DHT was " + b.DhtState : "") : "LAN discovery found nothing in 20 s: adding A by its address");
                    if (!viaLan)
                    {
                        b.AddPeer(new IPEndPoint(IPAddress.Loopback, aPort), "local");
                        WaitFor(() => Has(b, orig.Id), 10);
                    }
                    var listed = b.Listed().FirstOrDefault(x => x.Pack.Id == orig.Id);
                    if (listed.Pack == null) { Out("B never saw the pack"); return 1; }
                    Out("B lists " + listed.Pack.Manifest.name + " by " + listed.Pack.Creator + " (" + Trust.Say(Trust.Of(listed.Pack.Creator, listed.Pack.Fingerprint)) + "), " + listed.Pack.Size + " bytes, " +
                        listed.Holders + " holder(s), map image cached: " + b.Library.HasImage(listed.Pack));
                    sw.Restart();
                    var got = b.Download(orig.Id, (d, all) => { if (d == all || d % 16 == 0) Out("B| chunk " + d + "/" + all); }).GetAwaiter().GetResult();
                    var copy = MissionPack.Open(got.Path);
                    bool same = File.ReadAllBytes(got.Path).SequenceEqual(File.ReadAllBytes(pack));
                    Out("downloaded in " + sw.ElapsedMilliseconds + " ms to " + got.Path + ": MissionPack.Open says id " + copy.Id + ", signature good, " + copy.Files.Count + " entries; same bytes as the original: " + same);
                    Out("B's library: " + string.Join(", ", b.Library.Offered().Select(p => p.Manifest.name)));
                    code = same && copy.Id == orig.Id ? 0 : 1;
                    if (deadDht)
                    {
                        WaitFor(() => b.DhtState == PeerService.DhtStates.Unreachable, 20);
                        Out("B's DHT now: " + b.DhtState + ". What the window says: " + b.DhtStatus);
                        if (b.DhtState != PeerService.DhtStates.Unreachable) code = 1;
                    }
                }

                if (deadDht)
                {
                    // B again, as after a restart: its copy gone, LAN discovery off, the DHT still unreachable; only the editors it met before
                    File.Delete(Path.Combine(fb, orig.Id + ".psumission"));
                    Out("known-editors.json after B closed: " + File.ReadAllText(Path.Combine(fb, "known-editors.json")));
                    using (var b2 = new PeerService(new ShareLibrary(fb)) { Echo = s => Out("B2| " + s) })
                    {
                        b2.Start(0, false);
                        b2.SetInternet(true, askRouter: false);
                        var sw = Stopwatch.StartNew();
                        bool found = WaitFor(() => Has(b2, orig.Id), 20);
                        Out(found ? "B2 (no LAN discovery, no DHT) found A's pack again from the editors it met before, after " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s" : "B2 didn't find A from the editors it met before");
                        if (!found) code = 1;
                        else
                        {
                            var again = b2.Download(orig.Id).GetAwaiter().GetResult();
                            bool same2 = File.ReadAllBytes(again.Path).SequenceEqual(File.ReadAllBytes(pack));
                            Out("B2 downloaded it again: same bytes as the original: " + same2);
                            if (!same2) code = 1;
                        }
                    }
                }

                // A's file changed after A hashed it: A now sends a chunk that doesn't match its own hash list, which B must refuse
                using (var b3 = new PeerService(new ShareLibrary(fb)) { Echo = s => Out("B3| " + s) })
                {
                    b3.Start(0, true);
                    b3.Library.Remove(orig.Id);
                    if (!WaitFor(() => Has(b3, orig.Id), 20)) { b3.AddPeer(new IPEndPoint(IPAddress.Loopback, aPort), "local"); WaitFor(() => Has(b3, orig.Id), 10); }
                    string aFile = Path.Combine(fa, orig.Id + ".psumission");
                    var bytes = File.ReadAllBytes(aFile);
                    bytes[bytes.Length - 100] ^= 0x55;
                    File.WriteAllBytes(aFile, bytes);
                    try { b3.Download(orig.Id).GetAwaiter().GetResult(); Out("BAD: a changed chunk was taken"); code = 1; }
                    catch (Exception e) { Out("tampered copy refused: " + e.Message); }
                    Out("B keeps nothing from it: " + (b3.Library.Get(orig.Id) == null && !Directory.EnumerateFiles(fb, "*.part", SearchOption.AllDirectories).Any()));
                }
                // a peer that sends junk: the hostile checks
                Out("hostile checks: " + Hostile(aPort));
            }
            finally { try { child.Kill(); } catch { } }
            Out(code == 0 ? "SHARE TEST PASSED" : "SHARE TEST FAILED");
            return code;
        }

        /// <summary>Talks wrongly to editor A and checks it keeps going: bad magic, a huge frame, junk bencode, a bad chunk number.</summary>
        static string Hostile(int port)
        {
            var ok = new System.Collections.Generic.List<string>();
            void Raw(byte[] b)
            {
                using (var c = new System.Net.Sockets.TcpClient()) { c.Connect(IPAddress.Loopback, port); c.GetStream().Write(b, 0, b.Length); c.Client.ReceiveTimeout = 2000; try { c.GetStream().Read(new byte[64], 0, 64); } catch { } }
            }
            Raw(System.Text.Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\n\r\n")); ok.Add("bad magic dropped");
            Raw(PeerLink.Magic.Concat(BitConverter.GetBytes(int.MaxValue)).ToArray()); ok.Add("2 GB frame dropped");
            Raw(PeerLink.Magic.Concat(BitConverter.GetBytes(5)).Concat(System.Text.Encoding.ASCII.GetBytes("d1:qi")).ToArray()); ok.Add("junk bencode dropped");
            try
            {
                using (var l = PeerLink.Open(new IPEndPoint(IPAddress.Loopback, port), new byte[20], 1))
                {
                    try { l.Ask("chunk", new Bencode.Dict().Set("id", "x").Set("i", -5)); ok.Add("BAD: chunk -5 answered"); } catch (IOException e) { ok.Add("bad chunk refused (" + e.Message.Split(':').Last().Trim() + ")"); }
                    var cat = l.Ask("catalog");
                    ok.Add("still serving (" + (cat.L("packs")?.Count ?? 0) + " packs listed)");
                }
            }
            catch (Exception e) { ok.Add("BAD: " + e.Message); }
            return string.Join("; ", ok);
        }

        static async Task<int> DhtTest(bool two, bool map)
        {
            Out("rendezvous info-hash " + Dht.Hex(Dht.Rendezvous));
            var d1 = new Dht(0) { Log = s => Out("DHT1 " + s) };
            Dht d2 = two ? new Dht(0) { Log = s => Out("DHT2 " + s) } : null;
            try
            {
                Out("DHT1 on UDP " + d1.Port + (two ? ", DHT2 on UDP " + d2.Port : ""));
                var sw = Stopwatch.StartNew();
                var boots = await Task.WhenAll(new[] { d1, d2 }.Where(x => x != null).Select(x => x.Bootstrap()));
                Out("bootstrap: " + string.Join(" / ", boots) + " nodes in " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s; DHT1 seen from outside as " + d1.External + (two ? ", DHT2 as " + d2.External : "") +
                    "; sent " + d1.Sent + ", received " + d1.Received + ", answered " + d1.Answered + " queries from others");
                if (boots.Max() == 0) { Out("no DHT node answered: UDP may be blocked"); return 1; }
                foreach (var d in new[] { d1, d2 }.Where(x => x != null))
                {
                    var r = await d.Lookup(Dht.Rendezvous, true, null, d.Port);
                    Out("announce from UDP " + d.Port + ": asked " + r.Queried + ", " + r.Answered + " answered, " + r.Liars + " lied about who they are, announce_peer accepted by " + r.Announced + "; peers listed: " + r.Peers.Count +
                        (r.Peers.Count > 0 ? " (" + string.Join(", ", r.Peers.Take(10)) + ")" : ""));
                }
                await Task.Delay(3000);
                var again = await d1.Lookup(Dht.Rendezvous, true);
                Out("get_peers again from DHT1: " + again.Answered + " nodes answered, peers: " + (again.Peers.Count == 0 ? "none" : string.Join(", ", again.Peers.Take(20))));
                foreach (var d in new[] { d1, d2 }.Where(x => x != null))
                    if (d.External != null)
                        Out("  UDP " + d.Port + " (outside " + d.External + "): " + (again.Peers.Any(p => p.Equals(d.External)) ? "FOUND in the DHT" : "not listed"));
                if (map && d1.External != null)      // a second port announced beside the socket's own, as for a router that opened another one
                {
                    int other = PeerService.RandomPort();
                    var o = await d1.Lookup(Dht.Rendezvous, true, null, d1.Port, other);
                    var seen = await d1.Lookup(Dht.Rendezvous, true);
                    Out("another open port " + other + ": taken by " + o.Opened + " nodes, " + (seen.Peers.Any(p => p.Equals(new IPEndPoint(d1.External.Address, other))) ? "FOUND in the DHT" : "not listed") +
                        (seen.Peers.Any(p => p.Equals(d1.External)) ? ", the first still listed" : ", the first gone"));
                }
                Out("node cache: " + Dht.CachePath + " (" + (File.Exists(Dht.CachePath) ? new FileInfo(Dht.CachePath).Length : 0) + " bytes), " + d1.NodeCount + " nodes known");
            }
            finally { d1.Dispose(); d2?.Dispose(); }
            foreach (var (l, g) in RouterPort.Routers()) Out("router " + g + " by this PC's " + l);
            if (map)
            {
                var r = RouterPort.Open(PeerService.RandomPort(), out string why);
                Out(r == null ? "router: " + why : "router " + r.Router + " opened port " + r.OutsideTcp + " (TCP) and " + r.OutsideUdp + " (UDP) by " + r.By + "; renewed: " + r.Renew());
                r?.Close();
                Out("given back");
            }
            return 0;
        }

        static int InternetTest(string pack, bool router)
        {
            string root = Path.Combine(Path.GetTempPath(), "psu-internet-test"), fa = Path.Combine(root, "A"), fb = Path.Combine(root, "B");
            foreach (var f in new[] { fa, fb }) { if (Directory.Exists(f)) Directory.Delete(f, true); Directory.CreateDirectory(f); }
            var orig = MissionPack.Open(pack);
            File.Copy(pack, Path.Combine(fa, orig.Id + ".psumission"));
            string Hide(string x) => System.Text.RegularExpressions.Regex.Replace(x, @"\d+\.\d+\.\d+\.\d+", "(address)");
            using (var a = new PeerService(new ShareLibrary(fa)) { Echo = x => Out("A| " + Hide(x)) })
            using (var b = new PeerService(new ShareLibrary(fb)) { Echo = x => Out("B| " + Hide(x)) })
            {
                a.Start(0, false); b.Start(0, false);
                a.SetInternet(true, router);
                WaitFor(() => a.DhtAt != default, 40);      // A is announced before B looks
                b.SetInternet(true, router);
                bool listed = WaitFor(() => Has(b, orig.Id), 60);
                var way = b.Punch?.Count ?? (0, 0);
                Out("B lists A's mission: " + listed + "; ways through routers: B " + way.Item2 + " open, " + way.Item1 + " being called");
                if (!listed) return 1;
                var got = b.Download(orig.Id).GetAwaiter().GetResult();
                bool same = File.ReadAllBytes(got.Path).SequenceEqual(File.ReadAllBytes(pack));
                Out("downloaded over " + (b.Peers.Any(p => !p.Lan && b.Punch.Ready(p.Ep)) ? "UDP through the router" : "TCP") + ", same bytes: " + same);
                return same ? 0 : 1;
            }
        }

        static int ViewMap(string[] a)
        {
            Application.EnableVisualStyles();
            string data = MainForm.FindData(a[3], a[3]);
            var m = MissionPack.ImportMission(a[1], data, PspMaps.InstalledMaps(data), out _, lookOnly: true);
            using (var f = new MapOverview(m, "check", data, () => { }))
            {
                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-4000, -4000); f.ShowInTaskbar = false; f.Show();
                f.Shot(a[2], a.Length > 4 ? int.Parse(a[4]) : 1);
            }
            Out("drawn " + a[2]);
            return 0;
        }

        static int PackBig(string[] a)
        {
            string data = MainForm.FindData(a[1], a[1]) ?? throw new Exception("no DATA folder in " + a[1]);
            string root = XeniaProfile.GameRoot(data) ?? a[1];
            string dev = Path.Combine(a[1], "dev");
            MissionData.LoadReference(dev);
            MissionData.ReadServerSettings();
            var psp = PspMaps.InstalledMaps(data);
            var profile = XeniaProfile.Current(root) ?? throw new Exception(Trust.NoProfile);
            var src = MissionData.LoadImported().FirstOrDefault(x => x.Name == a[2]) ?? MissionData.BuiltIn.First(x => x.Name == a[2]);
            var m = MissionData.Copy(src, src.Name + " (big check)");
            string pkg = Path.Combine(Path.GetTempPath(), "psu-share-standin.nbl");
            var bytes = new byte[int.Parse(a[4]) * 1024];
            new Random(42).NextBytes(bytes);
            File.WriteAllBytes(pkg, bytes);
            var b1 = m.Blocks[0];
            m.Models.Add(new ModelSpot { Id = "standin", Source = "standin.obj", Package = pkg, Block = 1, X = b1.X + 30, Y = b1.Y, Z = b1.Z });
            string id = MissionPack.Write(m, a[3], data, psp, "check", MapImage.Make(m, data), profile);
            Out("packed " + m.Name + ": " + new FileInfo(a[3]).Length + " bytes, id " + id);
            return 0;
        }

        static int Shot(string[] a)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string folder = a.Length > 2 && a[2] != "default" ? a[2] : null;
            int seconds = a.Length > 3 ? int.Parse(a[3]) : 8;
            string data = MainForm.FindData(a.Length > 4 && a[4] != "internet" ? a[4] : null, AppDomain.CurrentDomain.BaseDirectory);
            var psp = data == null ? null : PspMaps.InstalledMaps(data);
            using (var svc = new PeerService(new ShareLibrary(folder)) { Echo = s => Out(s) })
            {
                svc.Start(0, true);
                if (a.Contains("internet")) svc.SetInternet(true, askRouter: false);
                var stop = DateTime.UtcNow.AddSeconds(seconds);
                while (DateTime.UtcNow < stop) { Thread.Sleep(200); Application.DoEvents(); }
                var settings = new ShareSettings { CapMB = 512, Enabled = true, Internet = svc.Internet };
                using (var f = new MissionExplorer(svc, settings, data, psp, () => null, p => { }))
                {
                    f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-4000, -4000); f.ShowInTaskbar = false;
                    f.Show();
                    Application.DoEvents();
                    f.Shot(a[1]);
                    Out("shot " + a[1] + ": " + svc.Library.All.Count + " on this PC, " + svc.Listed().Count + " listed by " + svc.Peers.Count + " editors");
                    f.Close();
                }
            }
            return 0;
        }
    }
}
