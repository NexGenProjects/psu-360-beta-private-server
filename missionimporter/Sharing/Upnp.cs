using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// Opens the sharing port on the home router with UPnP IGD (added 2026-12-22), so editors on other networks can reach this one. SSDP
    /// M-SEARCH on 239.255.255.250:1900 for an Internet Gateway Device; its description (only from the address that answered, on this LAN,
    /// 256 KB at most) names the WANIPConnection or WANPPPConnection control URL; AddPortMapping then maps the port for TCP and UDP to this PC.
    /// Remove takes the mappings away when the editor closes. Nothing is mapped unless the player turned internet sharing on. RouterPort.cs asks it,
    /// after NAT-PMP, for one adapter and its router (2026-12-24): the question went out by the adapter Windows ranks first, a VPN's on some PCs.
    /// </summary>
    public sealed class Upnp
    {
        public string ControlUrl, Service, LocalIp, ExternalIp, Router;
        public bool MappedTcp, MappedUdp;
        public int Port;
        public string Error;

        /// <summary>
        /// Looks for the router from one adapter (about 3 seconds), asking the group and the router itself, then trying the descriptions home routers keep at
        /// known places, for those that answer no search; null when there is none.
        /// </summary>
        public static Upnp Find(IPAddress from, IPAddress router, int timeoutMs = 3000)
        {
            return Search(from, router, timeoutMs)
                ?? new[] { ":5000/rootDesc.xml", ":49152/rootDesc.xml", ":49000/igddesc.xml", ":1900/rootDesc.xml", ":2869/rootDesc.xml", ":49152/gatedesc.xml", ":5431/dyndev/uuid:0000e068-20a0-00e0-20a0-48a8000808e0" }
                    .Select(x => Describe(new Uri("http://" + router + x))).FirstOrDefault(u => u != null);
        }

        static Upnp Search(IPAddress me, IPAddress router, int timeoutMs)
        {
            using (var s = new UdpClient(new IPEndPoint(me, 0)))
            {
                s.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, me.GetAddressBytes());
                s.Client.ReceiveTimeout = 700;
                var to = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
                foreach (var st in new[] { "urn:schemas-upnp-org:device:InternetGatewayDevice:1", "urn:schemas-upnp-org:device:InternetGatewayDevice:2", "urn:schemas-upnp-org:service:WANIPConnection:1" })
                {
                    var q = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: " + st + "\r\n\r\n");
                    try { s.Send(q, q.Length, to); s.Send(q, q.Length, new IPEndPoint(router, 1900)); } catch { }
                }
                var stop = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                while (DateTime.UtcNow < stop)
                {
                    byte[] b; var from = new IPEndPoint(IPAddress.Any, 0);
                    try { b = s.Receive(ref from); } catch (SocketException) { continue; }
                    if (b.Length > 4096 || !Net.IsLan(from.Address)) continue;
                    var m = Regex.Match(Encoding.ASCII.GetString(b), @"^LOCATION:\s*(\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
                    if (!m.Success || !Uri.TryCreate(m.Groups[1].Value.Trim(), UriKind.Absolute, out var loc) || loc.Scheme != "http") continue;
                    if (!IPAddress.TryParse(loc.Host, out var host) || !host.Equals(from.Address)) continue;      // only the device that answered
                    var u = Describe(loc);
                    if (u != null) return u;
                }
            }
            return null;
        }

        static Upnp Describe(Uri loc)
        {
            try
            {
                string xml = Http(loc, null, null);
                var doc = XDocument.Parse(xml);
                foreach (var svc in doc.Descendants().Where(e => e.Name.LocalName == "service"))
                {
                    string type = svc.Elements().FirstOrDefault(e => e.Name.LocalName == "serviceType")?.Value ?? "";
                    if (!Regex.IsMatch(type, @"^urn:schemas-upnp-org:service:WAN(IP|PPP)Connection:\d$")) continue;
                    string ctl = svc.Elements().FirstOrDefault(e => e.Name.LocalName == "controlURL")?.Value;
                    if (string.IsNullOrEmpty(ctl)) continue;
                    var url = new Uri(loc, ctl);
                    if (url.Host != loc.Host) continue;
                    var friendly = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "friendlyName")?.Value;
                    string local;
                    using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                    {
                        probe.Connect(loc.Host, loc.Port);
                        local = ((IPEndPoint)probe.LocalEndPoint).Address.ToString();
                    }
                    return new Upnp { ControlUrl = url.ToString(), Service = type, LocalIp = local, Router = (friendly ?? loc.Host) + " (" + loc.Host + ")" };
                }
            }
            catch { }
            return null;
        }

        static string Http(Uri url, string soapAction, string body)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = 4000; req.ReadWriteTimeout = 4000; req.Proxy = null; req.AllowAutoRedirect = false;
            if (body != null)
            {
                req.Method = "POST";
                req.ContentType = "text/xml; charset=\"utf-8\"";
                req.Headers.Add("SOAPAction", "\"" + soapAction + "\"");
                var b = Encoding.UTF8.GetBytes(body);
                using (var s = req.GetRequestStream()) s.Write(b, 0, b.Length);
            }
            HttpWebResponse resp;
            try { resp = (HttpWebResponse)req.GetResponse(); }
            catch (WebException e) when (e.Response is HttpWebResponse r) { resp = r; }
            using (resp)
            using (var s = resp.GetResponseStream())
            {
                var o = new MemoryStream();
                var buf = new byte[8192];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) { o.Write(buf, 0, n); if (o.Length > 256 * 1024) throw new InvalidDataException("router answer too long"); }
                string text = Encoding.UTF8.GetString(o.ToArray());
                if ((int)resp.StatusCode >= 300) throw new WebException("router said " + (int)resp.StatusCode + " " + Regex.Match(text, "<errorDescription>(.*?)</errorDescription>").Groups[1].Value);
                return text;
            }
        }

        string Soap(string action, string args)
        {
            string body = "<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body>" +
                "<u:" + action + " xmlns:u=\"" + Service + "\">" + args + "</u:" + action + "></s:Body></s:Envelope>";
            return Http(new Uri(ControlUrl), Service + "#" + action, body);
        }

        /// <summary>The router's internet address, read only (no mapping).</summary>
        public string GetExternalIp()
        {
            try { ExternalIp = Regex.Match(Soap("GetExternalIPAddress", ""), "<NewExternalIPAddress>([^<]*)</NewExternalIPAddress>").Groups[1].Value; }
            catch (Exception e) { Error = e.Message; }
            return ExternalIp;
        }

        bool Add(string proto, int port)
        {
            foreach (int lease in new[] { 7200, 0 })      // some routers take only permanent mappings
            {
                try
                {
                    Soap("AddPortMapping", "<NewRemoteHost></NewRemoteHost><NewExternalPort>" + port + "</NewExternalPort><NewProtocol>" + proto + "</NewProtocol>" +
                        "<NewInternalPort>" + port + "</NewInternalPort><NewInternalClient>" + LocalIp + "</NewInternalClient><NewEnabled>1</NewEnabled>" +
                        "<NewPortMappingDescription>PSU Level Editor mission sharing</NewPortMappingDescription><NewLeaseDuration>" + lease + "</NewLeaseDuration>");
                    return true;
                }
                catch (Exception e) { Error = e.Message; }
            }
            return false;
        }

        /// <summary>Maps the port (TCP and UDP) to this PC; true when both took.</summary>
        public bool Map(int port)
        {
            Port = port;
            MappedTcp = Add("TCP", port);
            MappedUdp = Add("UDP", port);
            GetExternalIp();
            return MappedTcp && MappedUdp;
        }

        public void Remove()
        {
            foreach (var (proto, on) in new[] { ("TCP", MappedTcp), ("UDP", MappedUdp) })
                if (on) try { Soap("DeletePortMapping", "<NewRemoteHost></NewRemoteHost><NewExternalPort>" + Port + "</NewExternalPort><NewProtocol>" + proto + "</NewProtocol>"); } catch { }
            MappedTcp = MappedUdp = false;
        }
    }
}
