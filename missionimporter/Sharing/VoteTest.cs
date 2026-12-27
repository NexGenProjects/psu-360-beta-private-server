using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// Checks of the stars and downloads (added 2026-12-26). All need PSU_SHARE_CHECK (a folder of their own) and refuse to run without it; the ones
    /// with editors that meet need PSU_SHARE_NET too, so no player's editor ever lists what they share:
    ///   --vote-test                                 signing, replacing, own missions, dates, floods, sizes, the file, the order
    ///   --vote-udp                                  three editors behind make-believe home routers pass votes on
    ///   --vote-net                                  editors as programs of their own on the LAN with a dead DHT: a vote outlives its voter's editor; an
    ///                                               editor that sends made-up votes
    ///   --vote-peer &lt;folder&gt; &lt;seconds&gt; &lt;player&gt; [rate=n] [make=name] [port=n,n] [nolan] [deaf]   one such editor
    ///   --vote-shot &lt;out folder&gt;                    pictures of the window
    /// </summary>
    static class VoteTest
    {
        public static bool Handles(string a) => a == "--vote-test" || a == "--vote-udp" || a == "--vote-net" || a == "--vote-peer" || a == "--vote-shot";

        static bool ok = true;
        static Action<string> say;
        static void Check(string what, bool good) { say((good ? "ok   " : "BAD  ") + what); ok &= good; }
        static bool Wait(Func<bool> f, double s) { var w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < s && !f()) Thread.Sleep(100); return f(); }

        public static int Run(string[] a, Action<string> to)
        {
            say = to;
            if (CreatorKey.CheckFolder == null) throw new Exception("PSU_SHARE_CHECK isn't set: these checks never use the player's own files");
            Directory.CreateDirectory(CreatorKey.CheckFolder);
            if (a[0] != "--vote-test" && Net.Apart == null) throw new Exception("PSU_SHARE_NET isn't set: these checks never meet players' editors");
            Environment.SetEnvironmentVariable("PSU_DHT_ROUTERS", "192.0.2.1:6881");      // no real DHT in any of them
            Environment.SetEnvironmentVariable("PSU_DHT_CACHE", Path.Combine(CreatorKey.CheckFolder, "no-nodes.dat"));
            switch (a[0])
            {
                case "--vote-test": Unit(); break;
                case "--vote-udp": Udp(); break;
                case "--vote-net": Many(); break;
                case "--vote-peer": return Peer(a);
                default: Shots(a[1]); break;
            }
            say(ok ? a[0] + " PASSED" : a[0] + " FAILED");
            return ok ? 0 : 1;
        }

        // ---------------- made-up players and missions
        static string Xuid(string player) { using (var h = SHA1.Create()) return "E0" + BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(player))).Replace("-", "").Substring(0, 14); }
        static CngKey NewKey() => CngKey.Create(CngAlgorithm.ECDsaP256, null, new CngKeyCreationParameters { ExportPolicy = CngExportPolicies.AllowPlaintextExport, KeyUsage = CngKeyUsages.Signing });

        /// <summary>A small pack by a made-up maker, whose key and list of makers are kept in a folder of their own, not in the one that looks at it.</summary>
        static string Pack(string folder, string name, string maker, Color c = default, int blocks = 1)
        {
            string mine = CreatorKey.CheckFolder, file = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".psumission");
            Directory.CreateDirectory(folder);
            Environment.SetEnvironmentVariable("PSU_SHARE_CHECK", Path.Combine(mine, "makers"));
            try
            {
                Directory.CreateDirectory(CreatorKey.CheckFolder);
                byte[] pic;
                using (var b = new Bitmap(288, 162)) using (var g = Graphics.FromImage(b)) using (var ms = new MemoryStream())
                {
                    g.Clear(c.IsEmpty ? Color.DimGray : c);
                    using (var p = new Pen(Color.FromArgb(160, Color.White), 6)) { var r = new Random(name.GetHashCode()); g.DrawLines(p, Enumerable.Range(0, 7).Select(i => new Point(20 + 40 * i, r.Next(20, 140))).ToArray()); }
                    b.Save(ms, ImageFormat.Jpeg); pic = ms.ToArray();
                }
                var man = new MissionPack.Manifest { tool = "check", name = name, location = "check", maxRank = "S", blocks = blocks };
                string id = MissionPack.Sign(man, new List<(string, byte[])> { ("mission.json", Encoding.UTF8.GetBytes("{\"check\":true}")), ("map.jpg", pic) }, file, XeniaProfile.ForCheck(maker, Xuid(maker)));
                string to = Path.Combine(folder, id + ".psumission");
                if (File.Exists(to)) File.Delete(file); else File.Move(file, to);
                return to;
            }
            finally { Environment.SetEnvironmentVariable("PSU_SHARE_CHECK", mine); }
        }

        static string Fresh(string name) { string f = Path.Combine(CreatorKey.CheckFolder, name); if (Directory.Exists(f)) Directory.Delete(f, true); Directory.CreateDirectory(f); return f; }

        // ---------------- by itself
        static void Unit()
        {
            string root = CreatorKey.CheckFolder;
            foreach (var f in Directory.GetFiles(root)) File.Delete(f);
            var p = SharedPack.Read(Pack(Fresh("packs"), "Mission One", "Maker"));
            var p2 = SharedPack.Read(Pack(Path.Combine(root, "packs"), "Mission One", "Maker", Color.Red));
            var other = SharedPack.Read(Pack(Path.Combine(root, "packs"), "Mission Two", "Maker"));
            var twin = SharedPack.Read(Pack(Path.Combine(root, "packs"), "Mission One", "Somebody Else"));
            Check("a new version is the same mission; another name or another maker is another", p.Id != p2.Id && p.MissionId == p2.MissionId && p.MissionId != other.MissionId && p.MissionId != twin.MissionId);

            var now = DateTime.UtcNow;
            var k = NewKey();
            string dir = Fresh("store");
            var s = new Votes(dir) { Now = () => now };
            Votes.Result Put(Vote v, string owner = null) => s.Take(v, owner ?? p.Fingerprint);
            var one = Vote.Make(k, p.MissionId, p.Id, 4, now, "Someone");
            say("     a vote is " + one.Body.Length + " bytes signed, " + one.Sig.Length + " of signature");
            Check("a signed vote is taken", Put(one) == Votes.Result.New && s.Of(p.MissionId).Count == 1 && s.Of(p.MissionId).Average == 4);
            Check("the same one again changes nothing", Put(Vote.Read(one.Body, one.Sig)) == Votes.Result.Same && s.Of(p.MissionId).Downloads == 1);

            // any byte changed: not a vote any more, or not signed
            int taken = 0;
            var s2 = new Votes(null);
            for (int i = 0; i < one.Body.Length; i++) { var b = (byte[])one.Body.Clone(); b[i] ^= 1; var v = Vote.Read(b, one.Sig); if (v != null && s2.Take(v, p.Fingerprint) != Votes.Result.Bad) { if (s2.Take(v, p.Fingerprint) != Votes.Result.Future) taken++; } }
            for (int i = 0; i < one.Sig.Length; i++) { var b = (byte[])one.Sig.Clone(); b[i] ^= 1; if (s2.Take(Vote.Read(one.Body, b), p.Fingerprint) != Votes.Result.Bad) taken++; }
            Check("each byte of vote and signature changed in turn (" + (one.Body.Length + one.Sig.Length) + "): none taken", taken == 0 && s2.Count == 0);
            var extra = Bencode.Decode(one.Body) as Bencode.Dict; extra.Set("x", "something else"); byte[] eb = Bencode.Encode(extra);
            Check("a field that doesn't belong there: refused, signed or not", Vote.Read(eb, CreatorKey.Sign(k, eb)) == null);
            Bencode.Dict With(string f, object x) { var d = Bencode.Decode(one.Body) as Bencode.Dict; d.Set(f, x); return d; }
            foreach (var (what, d) in new[] { ("six stars", With("s", 6)), ("minus one star", With("s", -1)), ("a name of 33 letters", With("n", new string('a', 33))), ("a name with a line break", With("n", "a\nb")), ("a name that turns the writing round", With("n", "a\u202Eb")), ("another kind", With("t", "psuvote9")), ("a short key", With("k", new byte[71])) })
            { byte[] b = Bencode.Encode(d); Check(what + ": refused", Vote.Read(b, CreatorKey.Sign(k, b)) == null); }
            Check("a vote too big: refused", Vote.Read(new byte[Vote.MaxBody + 1], one.Sig) == null);

            // again
            var two = Vote.Make(k, p.MissionId, p2.Id, 2, now.AddSeconds(5), null);
            Check("voting again replaces the older one, for a newer version too", Put(two) == Votes.Result.Replaced && s.Of(p.MissionId).Count == 1 && s.Of(p.MissionId).Average == 2 && s.Of(p.MissionId).Rated[0].Version == p2.Id);
            Check("the older one coming back later is refused", Put(one) == Votes.Result.Older && s.Of(p.MissionId).Average == 2);
            Vote ta = Vote.Make(k, p.MissionId, p.Id, 1, now.AddSeconds(9), null), tb = Vote.Make(k, p.MissionId, p.Id, 5, now.AddSeconds(9), null);
            var x1 = new Votes(null); var x2 = new Votes(null);
            x1.Take(ta, p.Fingerprint); x1.Take(tb, p.Fingerprint); x2.Take(tb, p.Fingerprint); x2.Take(ta, p.Fingerprint);
            Check("two of the same second, met in either order: both editors keep the same one", x1.Of(p.MissionId).Average == x2.Of(p.MissionId).Average && x1.Digest(p.MissionId).SequenceEqual(x2.Digest(p.MissionId)));
            Check("a date an hour ahead: refused", Put(Vote.Make(k, p.MissionId, p.Id, 5, now.AddHours(1), null)) == Votes.Result.Future && s.Of(p.MissionId).Average == 2);
            Check("a clock five minutes ahead is still fine", Put(Vote.Make(NewKey(), p.MissionId, p.Id, 5, now.AddMinutes(5), null)) == Votes.Result.New);
            Check("stars taken back: still a download, no longer a rating", Put(Vote.Make(k, p.MissionId, p.Id, 0, now.AddSeconds(20), null)) == Votes.Result.Replaced && s.Of(p.MissionId).Count == 1 && s.Of(p.MissionId).Downloads == 2);
            Check("a mission not known here: refused", s.Take(Vote.Make(k, other.MissionId, other.Id, 5, now, null), null) == Votes.Result.Unknown);

            // own missions
            Environment.SetEnvironmentVariable("PSU_SHARE_CHECK", Path.Combine(root, "makers"));
            var makerKey = CreatorKey.For(XeniaProfile.ForCheck("Maker", Xuid("Maker")));
            string no = null; try { s.Rate(p, 5, XeniaProfile.ForCheck("Maker", Xuid("Maker")), true); } catch (InvalidOperationException e) { no = e.Message; }
            string whyOwn = Votes.WhyNot(p, true, true);
            Environment.SetEnvironmentVariable("PSU_SHARE_CHECK", root);
            Check("the maker can't rate their own mission here (" + no + ")", no != null && whyOwn != null);
            Check("nor from a changed editor: the vote is refused on arrival", Put(Vote.Make(makerKey, p.MissionId, p.Id, 5, now, null)) == Votes.Result.Own);
            Check("without having it set up: \"" + Votes.WhyNot(p, false, true) + "\"", Votes.WhyNot(p, false, true) != null && Votes.WhyNot(p, true, true) == null && Votes.WhyNot(p, true, false) != null);
            Check("set up is remembered by maker and name, for later versions too", !Taken.Has(Taken.Load(), p));
            Taken.Note("My Mission One", p.Manifest, p.Id);
            Check("  and after setting it up it is there", Taken.Has(Taken.Load(), p) && Taken.Has(Taken.Load(), p2) && !Taken.Has(Taken.Load(), other) && !Taken.Has(Taken.Load(), twin));

            // the player's own
            var me = XeniaProfile.ForCheck("Player", Xuid("Player"));
            s.Rate(p, 0, me, true); s.Rate(p, 0, me, true);
            Check("got it, pressed twice: counted once", s.Of(p.MissionId).Downloads == 3 && s.Of(p.MissionId).Mine.Name == null);
            s.Rate(p, 5, me, false); s.Rate(p, 3, me, false);
            Check("rated twice in a second: the second counts", s.Of(p.MissionId).Mine.Stars == 3 && s.Of(p.MissionId).Mine.Name == null && s.Of(p.MissionId).Downloads == 3);
            Check("the name put beside it, and taken off again", s.Rename(me, true) == 1 && s.Of(p.MissionId).Mine.Name == "Player" && s.Rename(me, false) == 1 && s.Of(p.MissionId).Mine.Name == null && s.Of(p.MissionId).Mine.Stars == 3);
            string sent = Encoding.ASCII.GetString(s.Of(p.MissionId).Mine.Body);
            Check("no XUID, PC name, user name or folder in what is signed", !new[] { me.Xuid, Environment.MachineName, Environment.UserName }.Any(x => sent.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0));

            // blocked
            var bad = NewKey(); var bv = Vote.Make(bad, p.MissionId, p.Id, 1, now, "Pest");
            Put(bv); int was = s.Of(p.MissionId).Count; var d0 = s.Digest(p.MissionId);
            Trust.Block(bv.Voter);
            Check("a blocked voter's stars don't count and aren't passed on", s.Of(p.MissionId).Count == was - 1 && !s.Digest(p.MissionId).SequenceEqual(d0) && s.After(p.MissionId, 0).All(v => v.Voter != bv.Voter));
            Check("nor are new ones taken", Put(Vote.Make(bad, p.MissionId, p.Id, 2, now.AddMinutes(1), null)) == Votes.Result.Blocked);

            // the file
            s.Save(); var again = new Votes(dir) { Now = () => now };
            Check("kept over a restart: " + again.Count + " votes, the same digests", again.Count == s.Count && again.Digests().SequenceEqual(s.Digests()) && again.Of(p.MissionId).Mine?.Stars == 3);
            string file = Path.Combine(dir, "ratings.dat"); var raw = File.ReadAllBytes(file); raw[raw.Length / 2] ^= 1; File.WriteAllBytes(file, raw);
            Check("a damaged file is left aside, nothing breaks", new Votes(dir).Count == 0);
            File.WriteAllBytes(file, raw.Take(50).ToArray()); Check("so is one cut short", new Votes(dir).Count == 0);

            // the order
            var g = new Votes(null) { Now = () => now };
            string M(int i) => SharedPack.MissionOf("x", "m" + i);
            string id0 = new string('0', 64);
            void Fill(string m, int n, Func<int, int> stars, DateTime at) { var t0 = now; now = at; for (int i = 0; i < n; i++) g.Take(Vote.Make(NewKey(), m, id0, stars(i), at, null), "x"); now = t0; }
            Fill(M(1), 1, i => 5, now); Fill(M(2), 50, i => i % 5 == 0 ? 5 : 4, now);
            Check("one 5-star rating (" + g.Of(M(1)).Score.ToString("0.00") + ") doesn't pass fifty of 4.2 (" + g.Of(M(2)).Score.ToString("0.00") + ")", g.Of(M(1)).Score < g.Of(M(2)).Score && Math.Abs(g.Of(M(2)).Average - 4.2) < .001);
            Fill(M(3), 30, i => i % 2 == 0 ? 5 : 4, now.AddDays(-30)); Fill(M(4), 400, i => 5, now);
            Check("400 brand-new keys with 5 stars (" + g.Of(M(4)).Score.ToString("0.00") + ") don't pass thirty known ones of 4.5 (" + g.Of(M(3)).Score.ToString("0.00") + "); the window says " + g.Of(M(4)).NewVoters + " are new", g.Of(M(4)).Score < g.Of(M(3)).Score && g.Of(M(4)).NewVoters == 400);
            Fill(M(5), 10, i => 1, now);
            Check("ten bad ratings (" + g.Of(M(5)).Score.ToString("0.00") + ") go below a mission nobody rated (" + g.Of(M(9)).Score.ToString("0.00") + ")", g.Of(M(5)).Score < g.Of(M(9)).Score);

            // floods
            var f1 = new Votes(null) { Now = () => now };
            var early = Enumerable.Range(0, 100).Select(i => Vote.Make(NewKey(), p.MissionId, p.Id, 3, now.AddDays(-20), null)).ToList();
            var n0 = now; now = n0.AddDays(-20); foreach (var v in early) f1.Take(v, p.Fingerprint); now = n0;
            var made = Enumerable.Range(0, 1500).Select(i => Vote.Make(NewKey(), p.MissionId, p.Id, 1, now, null)).ToList();
            var w = Stopwatch.StartNew();
            var said = made.GroupBy(v => f1.Take(v, p.Fingerprint, () => f1.Allow("203.0.113.5"))).ToDictionary(x => x.Key, x => x.Count());
            Check("1500 new keys on one mission in " + w.ElapsedMilliseconds + " ms: " + string.Join(", ", said.Select(x => x.Key + " " + x.Value)) + "; the mission keeps " + f1.Count, f1.Count == Votes.PerMission && early.All(v => f1.After(p.MissionId, 0).Any(y => y.Voter == v.Voter)));
            var sixth = Vote.Make(NewKey(), other.MissionId, other.Id, 5, n0.AddDays(-15), null);
            now = n0.AddDays(-15); f1.Take(sixth, other.Fingerprint); now = n0;
            Check("a voter known longer still gets into a full mission", f1.Take(Vote.Make(NewKey(), p.MissionId, p.Id, 5, now, null), p.Fingerprint) == Votes.Result.Full && TakeOld());
            bool TakeOld() { var key = NewKey(); now = n0.AddDays(-15); f1.Take(Vote.Make(key, other.MissionId, other.Id, 5, now, null), other.Fingerprint); now = n0; return f1.Take(Vote.Make(key, p.MissionId, p.Id, 5, now, null), p.Fingerprint) == Votes.Result.New && f1.Of(p.MissionId).Full; }
            var many = Enumerable.Range(0, 1200).Select(i => Vote.Make(NewKey(), M(i % 60), id0, 5, now, null)).ToList();
            var f2 = new Votes(null) { Now = () => now };
            int kept = many.Count(v => f2.Take(v, "x", () => f2.Allow("203.0.113.6")) == Votes.Result.New);
            Check("one address brings 1200 new votes: " + kept + " taken this hour, others still may", kept == Votes.AnHour && f2.Allow("203.0.113.7"));
            now = now.AddMinutes(61); Check("an hour later the rest", many.Count(v => f2.Take(v, "x", () => f2.Allow("203.0.113.6")) == Votes.Result.New) == 200); now = n0;
            for (int i = 0; i < Votes.BadOnes; i++) f2.Badly("203.0.113.8");
            Check("five bad signatures: that address is left alone for the hour", f2.Ignored("203.0.113.8") && !f2.Ignored("203.0.113.6"));

            // the whole store full
            var f3 = new Votes(null) { Now = () => now }; w.Restart();
            var keys = Enumerable.Range(0, 200).Select(i => NewKey()).ToList();
            for (int i = 0; i < 2200; i++) for (int j = 0; j < 10; j++) f3.Take(Vote.Make(keys[(i + j * 7) % 200], M(i), id0, 4, now, null), "x");
            long t1 = w.ElapsedMilliseconds; w.Restart(); int len = f3.Digests().Length; for (int i = 0; i < 2200; i++) f3.Of(M(i));
            Check("22,000 votes on 2,200 missions (" + t1 + " ms, signing them too): " + f3.Count + " kept, " + len / 24 + " missions; all numbers worked out in " + w.ElapsedMilliseconds + " ms", f3.Count <= Votes.Most && len / 24 <= Votes.MostMissions && len < 60000);
        }

        // ---------------- over UDP, through make-believe routers
        static void Udp()
        {
            string root = Fresh("udp");
            var dirs = new[] { "A", "B", "C" }.Select(x => Path.Combine(root, x)).ToArray();
            foreach (var d in dirs) Directory.CreateDirectory(d);
            var p = SharedPack.Read(Pack(dirs[0], "Udp Mission", "Maker"));
            Net.LoopbackIsFar = true;
            var e = dirs.Select((d, i) => new PeerService(new ShareLibrary(d)) { Echo = x => say("  " + "ABC"[i] + "| " + x) }).ToArray();
            try
            {
                foreach (var x in e) { x.Start(0, false); x.SetInternet(true, false); }
                Check("ready", Wait(() => e.All(x => x.Punch != null), 10));
                IPEndPoint At(int i) => new IPEndPoint(IPAddress.Loopback, e[i].Port);
                for (int i = 0; i < 300; i++) e[0].Votes.Take(Vote.Make(NewKey(), p.MissionId, p.Id, 1 + i % 5, DateTime.UtcNow, null), p.Fingerprint);
                e[0].AddPeer(At(1), "internet"); e[1].AddPeer(At(0), "internet");
                Check("B has A's 300 votes, by UDP alone", Wait(() => e[1].Votes.Of(p.MissionId).Count == 300, 40) && e[1].Votes.Digest(p.MissionId).SequenceEqual(e[0].Votes.Digest(p.MissionId)));
                e[1].Votes.Take(Vote.Make(NewKey(), p.MissionId, p.Id, 5, DateTime.UtcNow, null), p.Fingerprint);
                e[0].AddPeer(At(2), "internet"); e[2].AddPeer(At(0), "internet");      // C knows only A, and hears of B through it
                Check("C has them all, B's newest too", Wait(() => e[2].Votes.Of(p.MissionId).Count == 301, 60));
            }
            catch (Exception x) { Check(x.Message, false); }
            finally { foreach (var x in e) x.Dispose(); Net.LoopbackIsFar = false; }
        }

        // ---------------- as programs of their own
        /// <summary>One editor: shares what its folder holds, gets every mission it hears of when it has something to rate, and prints the numbers whenever they change.</summary>
        static int Peer(string[] a)
        {
            string folder = a[1], who = a[3];
            string Arg(string k) => a.FirstOrDefault(x => x.StartsWith(k + "="))?.Substring(k.Length + 1);
            Environment.SetEnvironmentVariable("PSU_SHARE_CHECK", folder);
            Directory.CreateDirectory(folder);
            if (Arg("make") is string name) Pack(Path.Combine(folder, "shared-missions"), name, who);
            var svc = new PeerService(new ShareLibrary(Path.Combine(folder, "shared-missions"))) { Echo = s => say(who + "| " + s), DeafForCheck = a.Contains("deaf") };
            svc.Start(0, !a.Contains("nolan"));
            svc.SetInternet(true, askRouter: false);      // on, and the DHT never answers: LAN must carry it alone
            say("[peer] " + who + " port " + svc.Port);
            foreach (var port in (Arg("port") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) svc.AddPeer(new IPEndPoint(IPAddress.Loopback, int.Parse(port)), "local");
            var me = XeniaProfile.ForCheck(who, Xuid(who));
            string last = null;
            var stop = DateTime.UtcNow.AddSeconds(double.Parse(a[2]));
            while (DateTime.UtcNow < stop)
            {
                if (Arg("rate") is string r)
                    foreach (var (p, _) in svc.Listed())
                        if (svc.Library.Get(p.Id) == null)
                            try
                            {
                                var got = svc.Download(p.Id).GetAwaiter().GetResult();
                                svc.Rate(got, 0, me, false); svc.Rate(got, int.Parse(r), me, a.Contains("named"));
                                say("[peer] " + who + " got " + p.Manifest.name + " and gave it " + r);
                            }
                            catch (Exception e) { say("[peer] " + e.Message); }
                string now = string.Join("; ", svc.Library.All.Select(p => p).Concat(svc.Listed().Select(x => x.Pack)).GroupBy(p => p.MissionId).Select(g => { var t = svc.Votes.Of(g.Key); return g.First().Manifest.name + ": " + t.Count + " ratings, average " + t.Average.ToString("0.00") + ", " + t.Downloads + " downloads" + string.Concat(t.Rated.Where(v => v.Name != null).Select(v => ", " + v.Name)); }).OrderBy(x => x));
                if (now != last) say("[numbers] " + who + ": " + (last = now));
                Thread.Sleep(200);
            }
            svc.Dispose();
            say("[peer] " + who + " closed");
            return 0;
        }

        sealed class Editor
        {
            public Process P; public int Port; public string Who; public List<string> Lines = new List<string>();
            public string Numbers { get { lock (Lines) return Lines.LastOrDefault(l => l.Contains("[numbers]")) ?? ""; } }
            public Editor(string root, string who, int seconds, string more)
            {
                Who = who;
                P = Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--vote-peer \"" + Path.Combine(root, who) + "\" " + seconds + " " + who + " " + more) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true });
                try { P.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                P.OutputDataReceived += (s, e) => { if (e.Data == null) return; lock (Lines) Lines.Add(e.Data); say("    " + e.Data); var m = System.Text.RegularExpressions.Regex.Match(e.Data, @"\[peer\] \w+ port (\d+)"); if (m.Success) Port = int.Parse(m.Groups[1].Value); };
                P.BeginOutputReadLine();
                Wait(() => Port > 0, 20);
            }
            public void Close() { try { if (!P.HasExited) P.Kill(); } catch { } }
        }

        static void Many()
        {
            string root = Fresh("net");
            var all = new List<Editor>();
            Editor New(string who, int seconds, string more) { var e = new Editor(root, who, seconds, more); all.Add(e); return e; }
            try
            {
                var w = Stopwatch.StartNew();
                var maker = New("Maker", 240, "make=\"Net Mission\"");
                var b = New("Berta", 240, "rate=5 named");
                Check("two editors on the LAN, the DHT dead: the maker's shows Berta's 5 stars", Wait(() => maker.Numbers.Contains("1 ratings, average 5.00, 1 downloads, Berta"), 40)); say("     after " + w.Elapsed.TotalSeconds.ToString("0.0") + " s");
                w.Restart(); var c = New("Carl", 240, "rate=2");
                Check("a third: all three show 2 ratings, average 3.50", Wait(() => new[] { maker, b, c }.All(e => e.Numbers.Contains("2 ratings, average 3.50, 2 downloads")), 40)); say("     after " + w.Elapsed.TotalSeconds.ToString("0.0") + " s");
                Thread.Sleep(4000); b.Close(); maker.Close(); Thread.Sleep(500);      // ended from outside, not closed
                w.Restart(); var d = New("Dora", 240, "");
                Check("Berta's and the maker's editors are gone; Dora learns both ratings from Carl's", Wait(() => d.Numbers.Contains("2 ratings, average 3.50, 2 downloads, Berta"), 40)); say("     after " + w.Elapsed.TotalSeconds.ToString("0.0") + " s");
                w.Restart(); var b2 = New("Berta", 60, "rate=1");
                Thread.Sleep(3000);
                Check("Berta back with the mission still there: her rating is counted once", Wait(() => b2.Numbers.Contains("2 ratings, average 3.50"), 20) && d.Numbers.Contains("2 ratings"));
                b2.Close(); c.Close(); d.Close();

                // no LAN discovery and one editor nobody calls: its vote is handed over
                w.Restart(); var m2 = New("Maker", 90, "nolan");
                Check("an editor started again still knows the votes", Wait(() => m2.Numbers.Contains("2 ratings, average 3.50"), 10));
                var h = New("Hugo", 90, "nolan deaf rate=4 port=" + m2.Port);
                Check("one that only calls out: its rating reaches the other", Wait(() => m2.Numbers.Contains("3 ratings"), 40)); say("     after " + w.Elapsed.TotalSeconds.ToString("0.0") + " s");
                h.Close();
                Hostile(m2);
            }
            finally { foreach (var e in all) e.Close(); }
        }

        /// <summary>An editor that lists a true mission and sends votes nobody signed, then thousands that are signed; and one that floods with "give".</summary>
        static void Hostile(Editor m)
        {
            var pack = SharedPack.Read(Directory.GetFiles(Path.Combine(CreatorKey.CheckFolder, "net", "Maker", "shared-missions"), "*.psumission").First());
            var good = Vote.Make(NewKey(), pack.MissionId, pack.Id, 1, DateTime.UtcNow, null);
            var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port, asked = 0;
            var stop = false;
            new Thread(() =>
            {
                while (!stop) try
                    {
                        using (var c = l.AcceptTcpClient())
                        {
                            var s = c.GetStream(); PeerLink.ReadExact(s, 8); s.Write(PeerLink.Magic, 0, 8);
                            while (true)
                            {
                                var q = PeerLink.Read(s, 4096); Bencode.Dict r;
                                switch (q.Str("q"))
                                {
                                    case "hello": r = new Bencode.Dict().Set("id", Enumerable.Repeat((byte)7, 20).ToArray()).Set("port", port).Set("cv", 1); break;
                                    case "catalog": r = new Bencode.Dict().Set("packs", new List<object> { new Bencode.Dict().Set("m", pack.ManifestBytes).Set("s", pack.Signature).Set("root", pack.Root) }); break;
                                    case "ratings": r = new Bencode.Dict().Set("q", 1).Set("vv", 5).Set("d", Vote.Unhex(pack.MissionId).Concat(new byte[8]).ToArray()); break;
                                    case "votes": asked++; r = new Bencode.Dict().Set("n", 1).Set("v", Enumerable.Range(0, 900).Select(i => (object)new Bencode.Dict().Set("b", Vote.Make(NewKey(), pack.MissionId, pack.Id, 1, DateTime.UtcNow, null).Body).Set("s", good.Sig)).ToList()); break;
                                    default: r = new Bencode.Dict().Set("p", new List<object>()); break;
                                }
                                PeerLink.Write(s, new Bencode.Dict().Set("r", r));
                            }
                        }
                    }
                    catch { }
            }) { IsBackground = true }.Start();
            string before = m.Numbers;
            using (var k = PeerLink.Open(new IPEndPoint(IPAddress.Loopback, m.Port), Enumerable.Repeat((byte)7, 20).ToArray(), port))
            {
                Check("an editor that sends 900 votes with a wrong signature is asked", Wait(() => asked > 0, 30));
                Wait(() => { lock (m.Lines) return m.Lines.Any(x => x.Contains("BAD ONES")); }, 20);
                Thread.Sleep(1000);
                string line; lock (m.Lines) line = m.Lines.LastOrDefault(x => x.Contains("BAD ONES"));
                Check("and none is taken; after five it is left alone: " + line?.Substring(line.IndexOf('|') + 1), m.Numbers == before && line != null && line.Contains(" " + Votes.BadOnes + " BAD"));
                string no = null; try { k.Ask("give", new Bencode.Dict().Set("b", good.Body).Set("s", good.Sig)); } catch (IOException e) { no = e.Message; }
                Check("handing it votes is refused too (" + no?.Split(':').Last().Trim() + ")", no != null);
                Check("its missions are still asked for: the catalog answers", k.Ask("catalog").L("packs").Count == 1);
            }
            stop = true; l.Stop();
        }

        // ---------------- pictures
        static void Shots(string to)
        {
            Application.EnableVisualStyles();
            Directory.CreateDirectory(to);
            string root = CreatorKey.CheckFolder, there = Fresh("shot-other"), here = Fresh("shot-here");
            foreach (var f in Directory.GetFiles(root)) File.Delete(f);
            var rnd = new Random(7);
            string[] names = { "Lost Relic Run", "Sandstorm at Dusk", "The Long Bridge", "Three Doors", "Raffon Night Watch", "Under the Ice", "Neudaiz Gardens", "Rogue Hideout", "De Ragan's Nest", "Old Rail Yard", "Boss Rush", "Falling Rocks" }, makers = { "Kara", "Tonnio77", "HelgaV", "Lou", "Vash" };
            Color C() => Color.FromArgb(rnd.Next(30, 110), rnd.Next(40, 120), rnd.Next(50, 130));
            Pack(there, names[0], makers[0], C(), 3); string old = Directory.GetFiles(there)[0];
            for (int i = 1; i < names.Length; i++) Pack(there, names[i], makers[i % makers.Length], C(), 1 + i % 5);
            Pack(here, "My First Mission", "Player", C(), 2);
            Environment.SetEnvironmentVariable("PSU_SHARE_CHECK", Path.Combine(root, "makers")); var mineKey = CreatorKey.Fingerprint(CreatorKey.PublicBlob(CreatorKey.For(XeniaProfile.ForCheck("Player", Xuid("Player"))))); Environment.SetEnvironmentVariable("PSU_SHARE_CHECK", root);
            File.Copy(Path.Combine(root, "makers", "check-key-" + Xuid("Player") + ".bin"), Path.Combine(root, "check-key-" + Xuid("Player") + ".bin"), true);
            Trust.Note("Player", Xuid("Player"), mineKey, mine: true);
            var me = XeniaProfile.ForCheck("Player", Xuid("Player"));
            var now = DateTime.UtcNow;
            using (var o = new PeerService(new ShareLibrary(there))) using (var svc = new PeerService(new ShareLibrary(here)))
            {
                int m = 0; double[] mean = { 4.6, 3.9, 5, 2.1, 4.2, 3.2, 4.8, 0, 4.4, 1.4, 3.6, 0 }; int[] count = { 64, 22, 1, 9, 31, 7, 12, 0, 118, 6, 15, 0 };
                foreach (var n in names)
                {
                    var p = o.Library.All.First(x => x.Manifest.name == n);
                    for (int i = 0; i < count[m] + rnd.Next(0, 40); i++)
                    {
                        int stars = i >= count[m] ? 0 : (int)Math.Max(1, Math.Min(5, Math.Round(mean[m] + (rnd.NextDouble() - .5) * (mean[m] == 5 ? 0 : 2.6))));
                        o.Votes.Take(Vote.Make(NewKey(), p.MissionId, i % 4 == 0 && m == 0 ? new string('a', 64) : p.Id, stars, now.AddDays(-rnd.NextDouble() * 9), stars > 0 && i % 9 == 3 ? new[] { "Rutsu", "Mira", "Dallgun", "Ohtori", "Leo", "Maya" }[rnd.Next(6)] : null), p.Fingerprint);
                    }
                    m++;
                }
                o.Start(0, false); svc.Start(0, false); svc.AddPeer(new IPEndPoint(IPAddress.Loopback, o.Port), "local");
                Check("the window's editor has " + names.Length + " missions and their " + o.Votes.Count + " votes from the other", Wait(() => svc.Votes.Count == o.Votes.Count && svc.Listed().Count == names.Length, 30));
                var first = svc.Listed().First(x => x.Pack.Manifest.name == names[0]).Pack;
                var settings = new ShareSettings { Enabled = true };
                MissionExplorer Open(PeerService s, int w, int h) { var f = new MissionExplorer(s, settings, null, null, () => null, x => { }, (x, y) => "") { MeForCheck = me, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false, Width = w, Height = h }; f.Show(); Application.DoEvents(); return f; }
                void Shot(MissionExplorer f, string file, string pick) { f.ShotOf(Path.Combine(to, file), pick); say("     " + file); }
                using (var f = Open(svc, 1300, 860)) { Shot(f, "1-large-highest-rated.png", first.Id); f.Close(); }
                svc.Download(first.Id).GetAwaiter().GetResult(); Taken.Note(names[0], first.Manifest, first.Id);
                settings.Order = "got";
                using (var f = Open(svc, 1300, 860)) { Shot(f, "2-set-up-reminder-most-downloaded.png", first.Id); f.Close(); }
                settings.RatingsAsked = true; settings.Order = "rated";
                using (var f = Open(svc, 1300, 860)) { f.RateForCheck(first.Id, 5); Shot(f, "3-rated.png", first.Id); Check("clicking five stars counted", svc.Votes.MineOf(first.MissionId)?.Stars == 5); f.Close(); }
                using (var f = Open(svc, 700, 420)) { Shot(f, "4-small.png", first.Id); f.Close(); }
                settings.OnlyNew = true;
                using (var f = Open(svc, 900, 640)) { Shot(f, "5-only-new-900x640.png", null); f.Close(); }
                settings.OnlyNew = false;
                using (var f = new RatingAsk("Player", true, false, true) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) }) { f.Show(); Application.DoEvents(); using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(Path.Combine(to, "6-asked-once.png")); } }

                // the keyboard: right arrow, then 4
                using (var f = Open(svc, 1300, 860)) { Check("by keyboard: " + f.KeysForCheck(first.Id), svc.Votes.MineOf(first.MissionId)?.Stars == 4); f.Close(); }
            }
            using (var svc = new PeerService(new ShareLibrary(Fresh("shot-none")))) using (var f = new MissionExplorer(svc, new ShareSettings(), null, null, () => null, x => { }) { MeForCheck = me, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false, Width = 1000, Height = 640 }) { f.Show(); Application.DoEvents(); f.ShotOf(Path.Combine(to, "7-none.png"), null); f.Close(); }

            // 500 missions, 10,000 votes
            string big = Fresh("shot-many");
            for (int i = 0; i < 500; i++) Pack(big, "Mission " + i, makers[i % 5], C(), 1 + i % 4);
            using (var svc = new PeerService(new ShareLibrary(big)))
            {
                var keys = Enumerable.Range(0, 400).Select(i => NewKey()).ToList(); int q = 0;
                foreach (var p in svc.Library.All) { int n = rnd.Next(0, 40); for (int i = 0; i < n; i++) svc.Votes.Take(Vote.Make(keys[(q + i) % 400], p.MissionId, p.Id, rnd.Next(1, 6), now, null), p.Fingerprint); q += n; }
                var w = Stopwatch.StartNew();
                using (var f = new MissionExplorer(svc, new ShareSettings(), null, null, () => null, x => { }) { MeForCheck = me, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false, Width = 1300, Height = 860 })
                {
                    f.Show(); Application.DoEvents(); long open = w.ElapsedMilliseconds;
                    var t = Enumerable.Range(0, 5).Select(i => { w.Restart(); f.RebuildForCheck(); return w.ElapsedMilliseconds; }).ToList();
                    Check("500 missions, " + svc.Votes.Count + " votes: the window opens in " + open + " ms, is brought up to date in " + string.Join("/", t) + " ms", t.Skip(1).Average() < 250);
                    f.ShotOf(Path.Combine(to, "8-five-hundred.png"), null); f.Close();
                }
            }
        }
    }
}
