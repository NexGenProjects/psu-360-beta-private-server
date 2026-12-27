using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace MissionImporter.Sharing
{
    /// <summary>Address helpers for mission sharing (added 2026-12-22): which addresses may be dialled, BitTorrent's compact form, rate limits.</summary>
    public static class Net
    {
        /// <summary>
        /// For checks (added 2026-12-26): PSU_SHARE_NET, any word, gives editors started with it a meeting point in the DHT, a LAN port and a hello of
        /// their own, so nothing they share is ever listed by a player's editor. Null for everybody else.
        /// </summary>
        internal static readonly string Apart = Environment.GetEnvironmentVariable("PSU_SHARE_NET") is string w && w.Length > 0 ? w : null;

        /// <summary>For PunchTest only: this PC's 127.x addresses stand for editors out on the internet whose ports are closed to TCP.</summary>
        internal static bool LoopbackIsFar;

        /// <summary>An IPv4 address on the public internet: not private, loopback, link-local, carrier NAT, multicast, reserved or 0.x.</summary>
        public static bool IsPublic(IPAddress a)
        {
            if (a == null || a.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = a.GetAddressBytes();
            if (LoopbackIsFar && b[0] == 127) return true;
            if (b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224) return false;
            if (b[0] == 100 && b[1] >= 64 && b[1] < 128) return false;
            if (b[0] == 169 && b[1] == 254) return false;
            if (b[0] == 172 && b[1] >= 16 && b[1] < 32) return false;
            if (b[0] == 192 && b[1] == 168) return false;
            if (b[0] == 192 && b[1] == 0 && (b[2] == 0 || b[2] == 2)) return false;
            if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return false;
            if (b[0] == 198 && b[1] == 51 && b[2] == 100 || b[0] == 203 && b[1] == 0 && b[2] == 113) return false;
            return true;
        }

        /// <summary>A home-network address (10/8, 172.16/12, 192.168/16, 169.254/16) or this PC (127/8).</summary>
        public static bool IsLan(IPAddress a)
        {
            if (a == null || a.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = a.GetAddressBytes();
            return b[0] == 10 || b[0] == 127 && !LoopbackIsFar || b[0] == 172 && b[1] >= 16 && b[1] < 32 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254;
        }

        /// <summary>
        /// "This network": a home-network address, or one of a private network this PC is a member of: Radmin VPN (26/8), Hamachi (25/8) and Tailscale (100.64/10)
        /// use addresses that look like internet or carrier ones, so editors met there were thrown away (added 2026-12-24: 'no it does not list the other pcs').
        /// Only while this PC has an adapter with such an address itself.
        /// </summary>
        public static bool IsNear(IPAddress a)
        {
            if (IsLan(a)) return true;
            int k = Vpn(a);
            if (k == 0) return false;
            if ((DateTime.UtcNow - nearAt).TotalSeconds > 15) { near = LocalAddresses().Select(Vpn).Where(x => x != 0).ToArray(); nearAt = DateTime.UtcNow; }
            return near.Contains(k);
        }
        static volatile int[] near = new int[0];
        static DateTime nearAt;
        static int Vpn(IPAddress a)
        {
            if (a == null || a.AddressFamily != AddressFamily.InterNetwork) return 0;
            var b = a.GetAddressBytes();
            return b[0] == 26 || b[0] == 25 ? b[0] : b[0] == 100 && b[1] >= 64 && b[1] < 128 ? 100 : 0;
        }

        /// <summary>BitTorrent's compact peer: 4 bytes of IPv4 address and 2 of port, network order.</summary>
        public static byte[] Compact(IPEndPoint e)
        {
            var o = new byte[6];
            Buffer.BlockCopy(e.Address.GetAddressBytes(), 0, o, 0, 4);
            o[4] = (byte)(e.Port >> 8); o[5] = (byte)e.Port;
            return o;
        }

        public static IPEndPoint FromCompact(byte[] b, int at)
        {
            var ip = new IPAddress(new[] { b[at], b[at + 1], b[at + 2], b[at + 3] });
            return new IPEndPoint(ip, b[at + 4] << 8 | b[at + 5]);
        }

        /// <summary>This PC's IPv4 addresses on network adapters that are up (no loopback).</summary>
        public static List<IPAddress> LocalAddresses()
        {
            var list = new List<IPAddress>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var u in ni.GetIPProperties().UnicastAddresses)
                        if (u.Address.AddressFamily == AddressFamily.InterNetwork) list.Add(u.Address);
                }
            }
            catch { }
            return list;
        }

        /// <summary>The broadcast address of each IPv4 adapter (e.g. 192.168.1.255).</summary>
        public static List<IPAddress> Broadcasts()
        {
            var list = new List<IPAddress>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var u in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != AddressFamily.InterNetwork || u.IPv4Mask == null) continue;
                        var a = u.Address.GetAddressBytes(); var m = u.IPv4Mask.GetAddressBytes();
                        list.Add(new IPAddress(Enumerable.Range(0, 4).Select(i => (byte)(a[i] | ~m[i])).ToArray()));
                    }
                }
            }
            catch { }
            return list.Distinct().ToList();
        }

        /// <summary>Windows reports an ICMP "port unreachable" as an error on the next UDP receive; this turns that off.</summary>
        public static void NoConnReset(Socket s)
        {
            try { s.IOControl(unchecked((int)0x9800000C), new byte[4], null); } catch { }
        }
    }

    /// <summary>A token bucket per key (an IP address): rate a second, up to burst at once. Forgets keys idle for a minute.</summary>
    public sealed class RateLimit
    {
        readonly double rate, burst;
        readonly Dictionary<string, (double Tokens, DateTime At)> buckets = new Dictionary<string, (double, DateTime)>();
        DateTime swept = DateTime.UtcNow;
        public RateLimit(double rate, double burst) { this.rate = rate; this.burst = burst; }

        public bool Allow(string key, double cost = 1)
        {
            lock (buckets)
            {
                var now = DateTime.UtcNow;
                if ((now - swept).TotalSeconds > 60)
                {
                    foreach (var k in buckets.Where(kv => (now - kv.Value.At).TotalSeconds > 60).Select(kv => kv.Key).ToList()) buckets.Remove(k);
                    swept = now;
                }
                double t = buckets.TryGetValue(key, out var b) ? Math.Min(burst, b.Tokens + (now - b.At).TotalSeconds * rate) : burst;
                if (t < cost) { buckets[key] = (t, now); return false; }
                buckets[key] = (t - cost, now);
                return true;
            }
        }
    }
}
