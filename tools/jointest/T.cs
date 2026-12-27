using System; using System.Collections.Generic; using System.Drawing; using System.Drawing.Imaging; using System.IO; using System.Linq; using System.Net; using System.Net.Sockets; using System.Security.Cryptography; using System.Text; using System.Threading; using System.Windows.Forms;
using GameLauncher; using PsuServer.Generated;
namespace JoinTest {
static class T {
    static int bad; static void Ok(bool b, string w) { Console.WriteLine((b ? "ok    " : "WRONG ") + w); if (!b) bad++; }
    static string Sha(byte[] d) { using (var a = SHA256.Create()) return string.Concat(a.ComputeHash(d).Select(b => b.ToString("x2"))); }
    static Dictionary<string, byte[]> files = new Dictionary<string, byte[]>(); static Dictionary<string, int> drops = new Dictionary<string, int>(); static HashSet<string> wrong = new HashSet<string>(); static int delay, asked; static bool old;
    static int Host() {      // a made-up host, sockets only
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        new Thread(() => { while (true) { var c = l.AcceptTcpClient(); new Thread(() => { try { using (c) using (var s = c.GetStream()) {
            var sr = new StreamReader(s); string q = sr.ReadLine() ?? ""; while (!string.IsNullOrEmpty(sr.ReadLine())) { } string path = q.Split(' ')[1]; byte[] body = null; string id = null;
            if (old) { } else if (path == "/psu/content") body = Encoding.UTF8.GetBytes("{\"enabled\":true,\"files\":[" + string.Join(",", files.Select(f => "{\"id\":\"" + f.Key + "\",\"sha256\":\"" + Sha(f.Value) + "\",\"size\":" + f.Value.Length + "}")) + "]}");
            else if (path.StartsWith("/psu/content-file?id=")) { id = Uri.UnescapeDataString(path.Substring(21)); lock (drops) asked++; body = files[id]; if (wrong.Contains(id)) { body = (byte[])body.Clone(); body[5] ^= 1; } }
            var h = Encoding.ASCII.GetBytes(body == null ? "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n" : "HTTP/1.1 200 OK\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n"); s.Write(h, 0, h.Length); if (body == null) return;
            bool drop = false; if (id != null) lock (drops) if (drops.TryGetValue(id, out int n) && n > 0) { drops[id] = n - 1; drop = true; }
            for (int o = 0; o < body.Length; o += 65536) { if (drop && o >= body.Length / 2) return; s.Write(body, o, Math.Min(65536, body.Length - o)); if (delay > 0 && id != null) Thread.Sleep(delay); }
        } } catch (Exception) { } }) { IsBackground = true }.Start(); } }) { IsBackground = true }.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port; }
    static Button Flat(string t, Rectangle r, Color b) { var x = new Button { Text = t, Bounds = r, FlatStyle = FlatStyle.Flat, BackColor = b, ForeColor = MainForm.Text1, Font = new Font("Segoe UI", 11f, FontStyle.Bold) }; x.FlatAppearance.BorderSize = 0; return x; }
    static void Shot(PatchPanel p, string f) { using (var b = new Bitmap(p.Width, p.Height)) { p.DrawToBitmap(b, new Rectangle(0, 0, p.Width, p.Height)); b.Save(f, ImageFormat.Png); } }
    [STAThread] static int Main(string[] a) {
        Application.EnableVisualStyles(); string dir = a[0]; if (Directory.Exists(dir)) Directory.Delete(dir, true); string data = Path.Combine(dir, "content", "DATA"); Directory.CreateDirectory(data); Directory.CreateDirectory(Path.Combine(dir, "patches"));
        var rnd = new Random(7); var ids = Systems.ContentFiles.Where(f => f.Place == "DATA").Take(8).ToArray(); File.WriteAllBytes(Path.Combine(data, "xf_PlyMotActDat.afs"), new byte[10]);
        foreach (var f in ids) { var b = new byte[400000 + rnd.Next(900000)]; rnd.NextBytes(b); files[f.Id] = b; }
        string P(string id) { var f = Systems.ContentFiles.First(x => x.Id == id); return Path.Combine(data, f.File.Replace('/', '\\')); }
        string Bk(string id) => Path.Combine(data, HostContent.BackupFolder, Systems.ContentFiles.First(x => x.Id == id).File.Replace('/', '\\'));
        void Put(string id, byte[] b) { Directory.CreateDirectory(Path.GetDirectoryName(P(id))); File.WriteAllBytes(P(id), b); }
        var mine = new byte[] { 1, 2, 3, 4, 5, 6, 7 }; Put(ids[0].Id, files[ids[0].Id]); Put(ids[1].Id, mine);      // one the same, one of the player's own, the rest missing
        Ports.Api = Host(); var log = new List<string>(); void Say(string l) { lock (log) log.Add(l); }
        Func<string, bool> same = id => File.Exists(P(id)) && File.ReadAllBytes(P(id)).SequenceEqual(files[id]);
        // 1: slow, one file dropped twice, one always wrong
        drops[ids[2].Id] = 2; wrong.Add(ids[3].Id); delay = 4; var p = new HostContent.Progress(); long max = 0; bool grew = true, checkingSeen = false; var stop = false;
        var w = new Thread(() => { while (!stop) { checkingSeen |= p.Checking; long d = Interlocked.Read(ref p.Done); if (d > p.Total && !p.Checking) grew = false; max = Math.Max(max, d); Thread.Sleep(5); } }); w.Start();
        var r = HostContent.Take("127.0.0.1", dir, Say, p); stop = true; w.Join();
        Ok(r.Missing.Count == 1 && r.Missing[0].EndsWith(ids[3].File.Replace('/', '\\')), "only the file that never matches is missing: " + string.Join(",", r.Missing)); Ok(ids.Where((x, i) => i != 3).All(x => same(x.Id)), "all others are the host's"); Ok(!File.Exists(P(ids[3].Id)) && !File.Exists(P(ids[3].Id) + ".download"), "nothing left of the wrong one");
        Ok(log.Count(l => l.Contains("trying again")) == 4, "tried again after each drop"); Ok(p.File == 7 && p.Files == 7 && checkingSeen, "7 files counted, checking seen"); Ok(grew, "never more bytes than announced"); Ok(File.ReadAllBytes(Bk(ids[1].Id)).SequenceEqual(mine), "the player's own copy is kept");
        // 2: again, now it is right: only that file is asked for
        wrong.Clear(); asked = 0; p = new HostContent.Progress(); r = HostContent.Take("127.0.0.1", dir, Say, p); Ok(r.Missing.Count == 0 && asked == 1 && same(ids[3].Id), "try again takes only what is missing (" + asked + " asked)");
        asked = 0; p = new HostContent.Progress(); r = HostContent.Take("127.0.0.1", dir, Say, p); Ok(asked == 0 && r.Changed == 0 && p.Files == 0, "a third time nothing: " + r.Note);
        // 3: stopped half way, then on from there, own copy still the player's
        foreach (var f in ids) { var b = new byte[600000]; rnd.NextBytes(b); files[f.Id] = b; } delay = 15; p = new HostContent.Progress(); var t = new Thread(() => r = HostContent.Take("127.0.0.1", dir, Say, p)); t.Start(); while (p.File < 4) Thread.Sleep(5); p.Cancel = true; var sw = System.Diagnostics.Stopwatch.StartNew(); t.Join();
        Ok(r.Cancelled && sw.ElapsedMilliseconds < 1500, "stops within " + sw.ElapsedMilliseconds + " ms"); Ok(!Directory.GetFiles(data, "*.download", SearchOption.AllDirectories).Any(), "no half files left"); int had = ids.Count(f => same(f.Id)); delay = 0; asked = 0; p = new HostContent.Progress(); r = HostContent.Take("127.0.0.1", dir, Say, p); Ok(had >= 3 && asked == 8 - had && ids.All(f => same(f.Id)), "goes on where it stopped (" + had + " kept, " + asked + " asked)");
        Ok(File.ReadAllBytes(Bk(ids[1].Id)).SequenceEqual(mine), "the backup is still the player's own"); HostContent.Restore(dir); Ok(File.ReadAllBytes(P(ids[1].Id)).SequenceEqual(mine), "hosting again puts it back");
        // 4: an older host, and none
        old = true; r = HostContent.Take("127.0.0.1", dir, Say, new HostContent.Progress()); Ok(!r.Unreachable && r.Missing.Count == 0, "an older host: go on"); var free = new TcpListener(IPAddress.Loopback, 0); free.Start(); Ports.Api = ((IPEndPoint)free.LocalEndpoint).Port; free.Stop(); r = HostContent.Take("127.0.0.1", dir, Say, new HostContent.Progress()); Ok(r.Unreachable, "nobody there: " + r.Note);
        // pictures
        var panel = new PatchPanel(Flat) { Bounds = new Rectangle(20, 88, 640, 208) }; var form = new Form { ClientSize = new Size(680, 520), BackColor = MainForm.Back, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) }; form.Controls.Add(panel); form.Show();
        string o_ = a[1]; var q = new HostContent.Progress { ToCheck = 112, Checked = 41 }; panel.Begin(q, () => { }); Shot(panel, o_ + "\\1-checking.png");
        q.Checking = false; q.Files = 110; q.Total = 550L << 20; var now = DateTime.UtcNow; for (int i = 1; i <= 60; i++) { q.File = 34; q.Done = (180L << 20) + i * 565000L; panel.Show(now.AddSeconds(i * 1.0)); } Shot(panel, o_ + "\\2-downloading.png");
        panel.Ask("The game patch isn't complete", "2 files are still missing. The game could crash without them. Try again: what has arrived already is kept.", () => { }, () => { }, () => { }); Shot(panel, o_ + "\\3-missing.png");
        panel.Ask("The host doesn't answer", "Nobody answered at 192.0.2.10. Is the host's server running, and is the address right? Without the host's patch the game could crash.", () => { }, () => { }, () => { }); Shot(panel, o_ + "\\4-no-answer.png");
        Console.WriteLine(bad == 0 ? "ALL OK" : bad + " WRONG"); return bad; } } }
