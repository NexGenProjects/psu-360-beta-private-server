using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// Has the home router open the sharing port while Mission Explorer Online shares over the internet (added 2026-12-24: 'Figure out how to fix the upnp
    /// setup'). Asks the router itself, from the adapter that leads to it: first by NAT-PMP (RFC 6886: two small packets to the router's port 5351), then by
    /// UPnP (Upnp.cs). UPnP alone, asked from whichever adapter Windows likes best, never reached the router on a PC with a VPN (Radmin's route comes first),
    /// and some routers answer only NAT-PMP. The opening is asked for an hour at a time, renewed, and given back when the editor closes.
    /// </summary>
    public sealed class RouterPort
    {
        public string By, Router, ExternalIp;
        public int Port, OutsideTcp, OutsideUdp;
        public DateTime RenewAt;
        IPAddress local, gateway;
        Upnp upnp;

        /// <summary>This PC's adapters that lead to a home router: the adapter's own address and the router's. VPN adapters are left out: their gateway is no router.</summary>
        public static List<(IPAddress Local, IPAddress Gateway)> Routers()
        {
            var list = new List<(IPAddress, IPAddress)>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var ip = ni.GetIPProperties();
                    var a = ip.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork && Net.IsLan(u.Address))?.Address;
                    var g = ip.GatewayAddresses.FirstOrDefault(x => x.Address.AddressFamily == AddressFamily.InterNetwork && Net.IsLan(x.Address))?.Address;
                    if (a != null && g != null) list.Add((a, g));
                }
            }
            catch { }
            return list;
        }

        /// <summary>Opens port (TCP and UDP) on the first router that agrees; null when none does, with what each said in why.</summary>
        public static RouterPort Open(int port, out string why)
        {
            var said = new List<string>();
            foreach (var (l, g) in Routers())
            {
                var r = new RouterPort { local = l, gateway = g, Port = port, Router = g.ToString() };
                if (r.Pmp(port, 3600, said)) { why = ""; return r; }
                var u = Upnp.Find(l, g);
                if (u == null) { said.Add(g + ": no UPnP"); continue; }
                if (!u.Map(port)) { said.Add(g + ": UPnP refused (" + u.Error + ")"); u.Remove(); continue; }
                r.upnp = u; r.By = "UPnP"; r.Router = u.Router; r.ExternalIp = u.ExternalIp; r.OutsideTcp = r.OutsideUdp = port; r.RenewAt = DateTime.UtcNow.AddMinutes(50);
                why = "";
                return r;
            }
            why = said.Count == 0 ? "no home router found" : string.Join("; ", said);
            return null;
        }

        /// <summary>Asks for the opening again, as it lasts an hour (or the router was restarted). False when the router no longer agrees.</summary>
        public bool Renew()
        {
            bool ok = upnp != null ? upnp.Map(Port) : Pmp(Port, 3600, new List<string>());
            RenewAt = DateTime.UtcNow.AddMinutes(ok ? 25 : 5);
            return ok;
        }

        public void Close()
        {
            if (upnp != null) { upnp.Remove(); return; }
            try { using (var s = Socket()) { Ask(s, 2, Port, 0, 0); Ask(s, 1, Port, 0, 0); } } catch { }
        }

        // ---------------- NAT-PMP
        Socket Socket()
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = 400 };
            s.Bind(new IPEndPoint(local, 0));
            s.Connect(new IPEndPoint(gateway, 5351));      // only the router's own answers are taken
            return s;
        }

        bool Pmp(int port, int seconds, List<string> said)
        {
            try
            {
                using (var s = Socket())
                {
                    var who = Talk(s, new byte[] { 0, 0 }, 0, 12);
                    if (who == null) { said.Add(gateway + ": no NAT-PMP"); return false; }
                    if (Code(who) == 0) ExternalIp = new IPAddress(who.Skip(8).Take(4).ToArray()).ToString();
                    int tcp = Ask(s, 2, port, port, seconds), udp = Ask(s, 1, port, port, seconds);
                    if (tcp <= 0 || udp <= 0) { said.Add(gateway + ": NAT-PMP refused"); if (tcp > 0) Ask(s, 2, port, 0, 0); if (udp > 0) Ask(s, 1, port, 0, 0); return false; }
                    OutsideTcp = tcp; OutsideUdp = udp; By = "NAT-PMP"; RenewAt = DateTime.UtcNow.AddMinutes(25);
                    return true;
                }
            }
            catch (Exception e) { said.Add(gateway + ": " + e.Message); return false; }
        }

        static int Code(byte[] b) => b[2] << 8 | b[3];

        /// <summary>One mapping (op 1 UDP, 2 TCP; seconds 0 takes it away): the outside port given, 0 when refused or not answered.</summary>
        static int Ask(Socket s, byte op, int inside, int outside, int seconds)
        {
            var r = Talk(s, new byte[] { 0, op, 0, 0, (byte)(inside >> 8), (byte)inside, (byte)(outside >> 8), (byte)outside, (byte)(seconds >> 24), (byte)(seconds >> 16), (byte)(seconds >> 8), (byte)seconds }, op, 16);
            return r == null || Code(r) != 0 || (r[8] << 8 | r[9]) != inside ? 0 : r[10] << 8 | r[11];
        }

        static byte[] Talk(Socket s, byte[] ask, byte op, int size)
        {
            var b = new byte[64];
            for (int i = 0; i < 4; i++)
            {
                try
                {
                    s.Send(ask);
                    for (int k = 0; k < 4; k++) { int n = s.Receive(b); if (n >= size && b[0] == 0 && b[1] == 128 + op) return b; }
                }
                catch (SocketException) { }
            }
            return null;
        }
    }
}
