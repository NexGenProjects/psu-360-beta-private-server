// DNS service for an Xbox 360 on the local network (creator 2026-12-04: 'Create a dns service based on these packets ... ./DNS Will be an exe that it
// runs from for the dns service'). The capture (attachments/emulator_netlab.jsonl, 07:07-07:27) shows the console at 10.0.0.65 sending every
// lookup to 10.0.0.116 port 53 (XEAS, PIFLC, XEXDS and download.xboxlive.com, www/notice/tiles.xbox.com) and getting "port unreachable"
// back each time, because nothing listened on 53 (the lab tool listened on 5353 and 5300). This answers on 53: the names in dns.ini's
// redirect list get answer_ip, every other name is asked of the upstream server and its answer passed back. Every query is written to dns.log,
// and anything the console then sends to the watched ports (Xbox Live sign-in, UDP 88; title updates, TCP 80) is logged too, so the next
// step can be worked out from what it really sends.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace PsuDns
{
    sealed class Settings
    {
        public IPAddress Listen = IPAddress.Any;
        public int Port = 53;
        public IPAddress AnswerIp = IPAddress.Parse("10.0.0.116");
        public IPEndPoint Upstream = new IPEndPoint(IPAddress.Parse("1.1.1.1"), 53);
        public List<string> Redirect = new List<string> { "xboxlive.com", "xbox.com", "segaonline.jp" };
        public List<IPAddress> OnlyFrom = new List<IPAddress>();
        public List<int> WatchUdp = new List<int> { 88 };
        public List<int> WatchTcp = new List<int> { 80 };
        public int Ttl = 60;
        public bool Capture = true;                 // watch all of the console's IP traffic (needs the exe run as administrator)
        public IPAddress CaptureIp = null;          // the LAN card to watch from (this PC's address on the console's network); null = answer_ip
        public IPAddress EmulatorIp = null;         // log only this console's packets; null = every address on that card

        public static Settings Load(string path)
        {
            var s = new Settings();
            if (!File.Exists(path)) return s;
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Split('#')[0].Trim();
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
                var list = v.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                bool blank = v.Length == 0;         // a key left empty keeps its default; it never stops the program
                try
                {
                    switch (key)
                    {
                        case "listen": if (!blank) s.Listen = IPAddress.Parse(v); break;
                        case "port": if (!blank) s.Port = int.Parse(v); break;
                        case "answer_ip": if (!blank) s.AnswerIp = IPAddress.Parse(v); break;
                        case "upstream": if (!blank) s.Upstream = new IPEndPoint(IPAddress.Parse(v), 53); break;
                        case "redirect": s.Redirect = list.Select(x => x.Trim('.').ToLowerInvariant()).ToList(); break;
                        case "only_from": s.OnlyFrom = list.Select(IPAddress.Parse).ToList(); break;
                        case "watch_udp": s.WatchUdp = list.Select(int.Parse).ToList(); break;
                        case "watch_tcp": s.WatchTcp = list.Select(int.Parse).ToList(); break;
                        case "capture": s.Capture = v == "1" || v.ToLowerInvariant() == "true" || v.ToLowerInvariant() == "yes"; break;
                        case "capture_ip": s.CaptureIp = blank ? null : IPAddress.Parse(v); break;
                        case "emulator_ip": s.EmulatorIp = blank ? null : IPAddress.Parse(v); break;
                        case "ttl": if (!blank) s.Ttl = int.Parse(v); break;
                    }
                }
                catch (Exception e) { Console.WriteLine("dns.ini: ignoring '" + key + " = " + v + "' (" + e.Message + ")"); }
            }
            return s;
        }
    }

    static class Program
    {
        const ushort TypeA = 1, TypeAaaa = 28, ClassIn = 1;
        const int HeaderBytes = 12, MaxUdp = 512, UpstreamWaitMs = 2500;
        static Settings settings;
        static readonly object logGate = new object();
        static string logPath;

        static int Main(string[] args)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            settings = Settings.Load(Path.Combine(dir, "dns.ini"));
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--port") settings.Port = int.Parse(args[i + 1]);
            logPath = Path.Combine(dir, "dns.log");
            Console.Title = "PSU DNS";
            UdpClient udp;
            try { udp = new UdpClient(new IPEndPoint(settings.Listen, settings.Port)); }
            catch (SocketException e)
            {
                Log("can't listen on " + settings.Listen + ":" + settings.Port + " (" + e.Message + ").");
                Log("Something else on this PC is already using port " + settings.Port + ". " + WhoHasPort(settings.Port));
                Log("Close that program (often the X360 NetLab tool, or turn off Internet Connection Sharing) and start DNS.exe again.");
                return 1;
            }
            IgnoreUnreachable(udp.Client);
            Log("DNS listening on " + settings.Listen + ":" + settings.Port + "; " + string.Join(", ", settings.Redirect) + " -> " + settings.AnswerIp +
                "; everything else asked of " + settings.Upstream.Address + (settings.OnlyFrom.Count > 0 ? "; answering only " + string.Join(", ", settings.OnlyFrom) : ""));
            foreach (int p in settings.WatchUdp) WatchUdp(p);
            foreach (int p in settings.WatchTcp) WatchTcp(p);
            if (settings.Capture) StartCapture();
            while (true)
            {
                IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                byte[] q;
                try { q = udp.Receive(ref from); }
                catch (SocketException) { continue; }
                if (settings.OnlyFrom.Count > 0 && !settings.OnlyFrom.Contains(from.Address)) continue;
                var client = from;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { var a = Answer(q, client); if (a != null) udp.Send(a, a.Length, client); }
                    catch (Exception e) { Log(client.Address + " bad query: " + e.Message); }
                });
            }
        }

        /// <summary>One query: a redirected name gets answer_ip (an A record; nothing for other types), any other name goes upstream.</summary>
        static byte[] Answer(byte[] q, IPEndPoint client)
        {
            if (q.Length < HeaderBytes || (q[2] & 0x80) != 0) return null;           // too short, or a reply
            int at = HeaderBytes;
            string name = ReadName(q, ref at);
            ushort type = (ushort)(q[at] << 8 | q[at + 1]), cls = (ushort)(q[at + 2] << 8 | q[at + 3]);
            int questionEnd = at + 4;
            string lower = name.ToLowerInvariant();
            bool ours = settings.Redirect.Any(d => lower == d || lower.EndsWith("." + d));
            if (ours)
            {
                bool give = type == TypeA && cls == ClassIn;
                Log(client.Address + " asks " + name + " (" + TypeName(type) + ") -> " + (give ? settings.AnswerIp.ToString() : "no record of that type"));
                return Reply(q, questionEnd, give ? settings.AnswerIp : null);
            }
            var up = Forward(q);
            Log(client.Address + " asks " + name + " (" + TypeName(type) + ") -> upstream" + (up == null ? ": no answer" : ": " + Addresses(up)));
            if (up != null) return up;
            var fail = Reply(q, questionEnd, null); fail[3] = (byte)((fail[3] & 0xF0) | 2);  // SERVFAIL
            return fail;
        }

        static byte[] Reply(byte[] q, int questionEnd, IPAddress ip)
        {
            var o = new List<byte>(q.Take(questionEnd));
            o[2] = (byte)(0x80 | (q[2] & 0x79) | 0x04);    // response, opcode kept, authoritative, RD kept
            o[3] = 0x80;                                    // recursion available, NOERROR
            o[4] = 0; o[5] = 1;                             // one question
            o[6] = 0; o[7] = (byte)(ip == null ? 0 : 1);    // answers
            o[8] = o[9] = o[10] = o[11] = 0;                // no authority or additional records
            if (ip != null)
            {
                o.AddRange(new byte[] { 0xC0, 0x0C, 0, (byte)TypeA, 0, (byte)ClassIn });
                o.AddRange(new[] { (byte)(settings.Ttl >> 24), (byte)(settings.Ttl >> 16), (byte)(settings.Ttl >> 8), (byte)settings.Ttl, (byte)0, (byte)4 });
                o.AddRange(ip.GetAddressBytes());
            }
            return o.ToArray();
        }

        static byte[] Forward(byte[] q)
        {
            using (var u = new UdpClient())
            {
                u.Client.ReceiveTimeout = UpstreamWaitMs;
                try
                {
                    u.Send(q, q.Length, settings.Upstream);
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    return u.Receive(ref from);
                }
                catch (SocketException) { return null; }
            }
        }

        static string ReadName(byte[] p, ref int at)
        {
            var parts = new List<string>();
            int jumps = 0, after = -1;
            while (at < p.Length && p[at] != 0)
            {
                if ((p[at] & 0xC0) == 0xC0)
                {
                    if (++jumps > 16) throw new InvalidDataException("name loops");
                    if (after < 0) after = at + 2;
                    at = (p[at] & 0x3F) << 8 | p[at + 1];
                    continue;
                }
                int len = p[at];
                parts.Add(Encoding.ASCII.GetString(p, at + 1, len));
                at += 1 + len;
            }
            at = after >= 0 ? after : at + 1;
            return string.Join(".", parts);
        }

        static string Addresses(byte[] r)
        {
            try
            {
                int at = HeaderBytes, qd = r[4] << 8 | r[5], an = r[6] << 8 | r[7];
                for (int i = 0; i < qd; i++) { ReadName(r, ref at); at += 4; }
                var got = new List<string>();
                for (int i = 0; i < an; i++)
                {
                    ReadName(r, ref at);
                    int type = r[at] << 8 | r[at + 1], len = r[at + 8] << 8 | r[at + 9];
                    at += 10;
                    if (type == TypeA && len == 4) got.Add(new IPAddress(r.Skip(at).Take(4).ToArray()).ToString());
                    at += len;
                }
                return got.Count > 0 ? string.Join(", ", got) : "no address (rcode " + (r[3] & 0xF) + ")";
            }
            catch { return "(unreadable)"; }
        }

        static string TypeName(ushort t) { return t == TypeA ? "A" : t == TypeAaaa ? "AAAA" : "type " + t; }

        /// <summary>
        /// Watches every IP packet that reaches this PC's network card, so once the console is pointed here (its DNS and gateway set to this PC) all of
        /// its traffic is seen and written to dns.log, not only the ports above. A raw socket in promiscuous mode (SIO_RCVALL), which Windows allows
        /// only to an administrator; the exe keeps running without it. Only the console's packets are logged (emulator_ip), or every address on the card.
        /// </summary>
        static void StartCapture()
        {
            IPAddress card = PickCaptureCard();
            if (card == null)
            {
                Log("not capturing all traffic: couldn't find this PC's address on the console's network. Set capture_ip in dns.ini to this PC's address (the same one in answer_ip).");
                return;
            }
            Socket raw;
            try
            {
                raw = new Socket(AddressFamily.InterNetwork, SocketType.Raw, ProtocolType.IP);
                raw.Bind(new IPEndPoint(card, 0));
                raw.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.HeaderIncluded, true);
                const int SioRcvAll = unchecked((int)0x98000001);
                raw.IOControl(SioRcvAll, new byte[] { 1, 0, 0, 0 }, new byte[4]);   // every packet on this card, not only ours
            }
            catch (SocketException e)
            {
                Log("not capturing all traffic on " + card + " (" + e.Message + "). Right-click DNS.exe and Run as administrator (the name answers above still work without it).");
                return;
            }
            Log("capturing every packet on " + card + (settings.EmulatorIp != null ? ", logging the console " + settings.EmulatorIp : ", logging every device"));
            new Thread(() =>
            {
                var buf = new byte[65535];
                while (true)
                {
                    int n;
                    try { n = raw.Receive(buf); } catch (SocketException) { continue; }
                    try { LogPacket(buf, n); } catch { }
                }
            }) { IsBackground = true }.Start();
        }

        /// <summary>
        /// The capture must bind to one of THIS PC's own addresses (the console's address can't be bound here). Uses capture_ip or answer_ip when it is
        /// really a local address, else picks this PC's address on the console's network (same subnet as emulator_ip), else the first ordinary LAN address,
        /// so a wrong or missing capture_ip still works.
        /// </summary>
        static IPAddress PickCaptureCard()
        {
            var locals = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(u.Address)).ToList();
            bool IsLocal(IPAddress ip) => ip != null && locals.Any(u => u.Address.Equals(ip));
            foreach (var want in new[] { settings.CaptureIp, settings.AnswerIp })
            {
                if (IsLocal(want)) { if (!want.Equals(settings.CaptureIp)) Log("capture using this PC's address " + want); return want; }
                if (want != null) Log(want + " isn't an address of this PC, so it can't be watched from here" + (want.Equals(settings.EmulatorIp) ? " (that's the console's address, not this PC's)" : "") + "; looking for the right one");
            }
            if (settings.EmulatorIp != null)
            {
                foreach (var u in locals)
                {
                    var mask = u.IPv4Mask ?? IPAddress.Parse("255.255.255.0");
                    if (SameNet(u.Address, settings.EmulatorIp, mask)) { Log("capture using this PC's address on the console's network: " + u.Address); return u.Address; }
                }
            }
            var pick = locals.Select(u => u.Address).FirstOrDefault(ip => !ip.ToString().StartsWith("169.254."));
            if (pick != null) Log("capture using this PC's address " + pick);
            return pick;
        }

        static bool SameNet(IPAddress a, IPAddress b, IPAddress mask)
        {
            byte[] x = a.GetAddressBytes(), y = b.GetAddressBytes(), m = mask.GetAddressBytes();
            for (int i = 0; i < 4; i++) if ((x[i] & m[i]) != (y[i] & m[i])) return false;
            return true;
        }

        static readonly Dictionary<string, long> lastSeen = new Dictionary<string, long>();
        static void LogPacket(byte[] b, int n)
        {
            if (n < 20) return;
            int ihl = (b[0] & 0x0F) * 4;
            int proto = b[9];
            var src = new IPAddress(new[] { b[12], b[13], b[14], b[15] });
            var dst = new IPAddress(new[] { b[16], b[17], b[18], b[19] });
            if (settings.EmulatorIp != null && !src.Equals(settings.EmulatorIp) && !dst.Equals(settings.EmulatorIp)) return;
            string what;
            if (proto == 6 || proto == 17)
            {
                int sport = b[ihl] << 8 | b[ihl + 1], dport = b[ihl + 2] << 8 | b[ihl + 3];
                string kind = proto == 6 ? "TCP" : "UDP";
                if (proto == 6)
                {
                    int flags = b[ihl + 13];
                    kind += (flags & 2) != 0 ? ((flags & 0x10) != 0 ? " SYN-ACK" : " SYN") : (flags & 1) != 0 ? " FIN" : (flags & 4) != 0 ? " RST" : "";
                }
                what = kind + " " + src + ":" + sport + " > " + dst + ":" + dport;
                string key = kind.Split(' ')[0] + src + sport + dst + dport;   // one line per flow per second, so a chatty flow doesn't flood the log
                long now = DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond;
                lock (lastSeen) { if (lastSeen.TryGetValue(key, out var t) && t == now) return; lastSeen[key] = now; }
            }
            else what = (proto == 1 ? "ICMP" : "IP proto " + proto) + " " + src + " > " + dst;
            Log("packet: " + what + " (" + n + " bytes)");
        }

        /// <summary>Logs what the console sends to a UDP port after its lookups land here (no reply: only to see what it asks).</summary>
        static void WatchUdp(int port)
        {
            UdpClient u;
            try { u = new UdpClient(new IPEndPoint(settings.Listen, port)); }
            catch (SocketException e) { Log("not watching UDP " + port + ": " + e.Message); return; }
            IgnoreUnreachable(u.Client);
            Log("watching UDP " + port);
            new Thread(() =>
            {
                while (true)
                {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    try { var b = u.Receive(ref from); Log(from + " sent UDP " + port + ", " + b.Length + " bytes: " + Hex(b)); }
                    catch (SocketException) { }
                }
            }) { IsBackground = true }.Start();
        }

        /// <summary>
        /// Logs the first request a connection to a TCP port carries, and on port 80 answers it. The console's "is the internet up?" check
        /// (www.msftncsi.com/ncsi.txt, once that name is redirected here) only passes if it gets the exact body "Microsoft NCSI" back; this serves it,
        /// and a plain 200 for anything else, so the console believes it is online and goes on to its next step (sign-in), which the log then shows.
        /// </summary>
        static void WatchTcp(int port)
        {
            TcpListener l;
            try { l = new TcpListener(settings.Listen, port); l.Start(); }
            catch (SocketException e) { Log("not watching TCP " + port + ": " + e.Message); return; }
            Log("watching TCP " + port + (port == 80 ? " (answering the internet check)" : ""));
            new Thread(() =>
            {
                while (true)
                {
                    TcpClient c;
                    try { c = l.AcceptTcpClient(); } catch (SocketException) { continue; }
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        using (c)
                        {
                            try
                            {
                                c.ReceiveTimeout = 3000;
                                var buf = new byte[4096]; int n = c.GetStream().Read(buf, 0, buf.Length);
                                var b = buf.Take(n).ToArray();
                                bool text = b.All(x => x == 9 || x == 10 || x == 13 || (x >= 32 && x < 127));
                                string req = Encoding.ASCII.GetString(b);
                                Log(c.Client.RemoteEndPoint + " sent TCP " + port + ", " + n + " bytes: " + (text ? req.Replace("\r\n", " | ") : Hex(b)));
                                if (text && (req.StartsWith("GET") || req.StartsWith("HEAD")))
                                {
                                    string body = req.IndexOf("ncsi.txt", StringComparison.OrdinalIgnoreCase) >= 0 ? "Microsoft NCSI" : "OK";
                                    var resp = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n" + body;
                                    var rb = Encoding.ASCII.GetBytes(resp);
                                    c.GetStream().Write(rb, 0, rb.Length);
                                }
                            }
                            catch (IOException) { Log(c.Client.RemoteEndPoint + " connected to TCP " + port + " and sent nothing"); }
                        }
                    });
                }
            }) { IsBackground = true }.Start();
        }

        static string Hex(byte[] b) { return BitConverter.ToString(b, 0, Math.Min(b.Length, 96)).Replace("-", "") + (b.Length > 96 ? "..." : ""); }

        /// <summary>Names the program already holding a UDP port (via netstat's PID), so the creator is told what to close instead of running commands.</summary>
        static string WhoHasPort(int port)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("netstat", "-a -n -o -p UDP")
                { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                var names = new HashSet<string>();
                using (var proc = System.Diagnostics.Process.Start(psi))
                {
                    string line;
                    while ((line = proc.StandardOutput.ReadLine()) != null)
                    {
                        var c = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        if (c.Length < 4 || !c[0].Equals("UDP", StringComparison.OrdinalIgnoreCase)) continue;
                        int colon = c[1].LastIndexOf(':');
                        if (colon < 0 || c[1].Substring(colon + 1) != port.ToString()) continue;
                        if (!int.TryParse(c[c.Length - 1], out int pid)) continue;
                        try { names.Add(System.Diagnostics.Process.GetProcessById(pid).ProcessName + ".exe (PID " + pid + ")"); }
                        catch { names.Add("PID " + pid); }
                    }
                    proc.WaitForExit(3000);
                }
                return names.Count > 0 ? "It is: " + string.Join(", ", names) + "." : "Couldn't tell which program (try: netstat -a -n -o | find \":" + port + "\").";
            }
            catch (Exception e) { return "Couldn't check which program (" + e.Message + ")."; }
        }

        /// <summary>Windows ends a UDP socket's receives when a reply it sent bounces (ICMP port unreachable); this keeps it listening.</summary>
        static void IgnoreUnreachable(Socket s)
        {
            const int SioUdpConnReset = -1744830452;
            try { s.IOControl(SioUdpConnReset, new byte[] { 0, 0, 0, 0 }, null); } catch (SocketException) { }
        }

        static void Log(string line)
        {
            line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + line;
            lock (logGate)
            {
                Console.WriteLine(line);
                try { File.AppendAllText(logPath, line + Environment.NewLine); } catch (IOException) { }
            }
        }
    }
}
