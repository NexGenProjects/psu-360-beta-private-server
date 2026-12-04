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
                switch (key)
                {
                    case "listen": s.Listen = IPAddress.Parse(v); break;
                    case "port": s.Port = int.Parse(v); break;
                    case "answer_ip": s.AnswerIp = IPAddress.Parse(v); break;
                    case "upstream": s.Upstream = new IPEndPoint(IPAddress.Parse(v), 53); break;
                    case "redirect": s.Redirect = list.Select(x => x.Trim('.').ToLowerInvariant()).ToList(); break;
                    case "only_from": s.OnlyFrom = list.Select(IPAddress.Parse).ToList(); break;
                    case "watch_udp": s.WatchUdp = list.Select(int.Parse).ToList(); break;
                    case "watch_tcp": s.WatchTcp = list.Select(int.Parse).ToList(); break;
                    case "ttl": s.Ttl = int.Parse(v); break;
                }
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
                Log("can't listen on " + settings.Listen + ":" + settings.Port + " (" + e.Message + "). Is another DNS service using it? (netstat -ano | findstr :" + settings.Port + ")");
                return 1;
            }
            IgnoreUnreachable(udp.Client);
            Log("DNS listening on " + settings.Listen + ":" + settings.Port + "; " + string.Join(", ", settings.Redirect) + " -> " + settings.AnswerIp +
                "; everything else asked of " + settings.Upstream.Address + (settings.OnlyFrom.Count > 0 ? "; answering only " + string.Join(", ", settings.OnlyFrom) : ""));
            foreach (int p in settings.WatchUdp) WatchUdp(p);
            foreach (int p in settings.WatchTcp) WatchTcp(p);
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

        /// <summary>Logs the first request a connection to a TCP port carries (for HTTP: what file the console asks for), then closes it.</summary>
        static void WatchTcp(int port)
        {
            TcpListener l;
            try { l = new TcpListener(settings.Listen, port); l.Start(); }
            catch (SocketException e) { Log("not watching TCP " + port + ": " + e.Message); return; }
            Log("watching TCP " + port);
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
                                Log(c.Client.RemoteEndPoint + " sent TCP " + port + ", " + n + " bytes: " + (text ? Encoding.ASCII.GetString(b).Replace("\r\n", " | ") : Hex(b)));
                            }
                            catch (IOException) { Log(c.Client.RemoteEndPoint + " connected to TCP " + port + " and sent nothing"); }
                        }
                    });
                }
            }) { IsBackground = true }.Start();
        }

        static string Hex(byte[] b) { return BitConverter.ToString(b, 0, Math.Min(b.Length, 96)).Replace("-", "") + (b.Length > 96 ? "..." : ""); }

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
