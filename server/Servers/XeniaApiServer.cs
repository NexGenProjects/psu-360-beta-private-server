using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using PsuServer.Generated;

namespace PsuServer.Servers
{
    /// <summary>
    /// The part of Xenia netplay's web service PSU needs (routes from sheets/xenia_api.json): sign-in to "Live",
    /// and the title-server list, which tells the beta where its login server is.
    /// A small HTTP/1.1 server on a raw socket (HttpListener would need admin rights for other PCs to reach it).
    /// </summary>
    public sealed class XeniaApiServer
    {
        readonly int port;
        TcpListener listener;
        volatile bool running;
        readonly Dictionary<string, string> players = new Dictionary<string, string>();
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        public event Action<string> SignedIn;   // gamertag
        public Func<string, bool> InLobby;      // is a player from this address in the lobby
        public Func<string, string> SaveCopies; // psu/save-copy GET: the signed copies of the players playing from this address (save_rules.json)
        public Func<string, string, int> TakeCopies;
        public Func<string, string, bool> PaletteNotes;
        public Func<string, string, int> BagCheck;          // psu/bag-check POST: the item ids a game holds, address -> how many were put back    // psu/palette-watch POST: body, address -> kept (palette_watch.json)   // psu/save-copy POST: body, address -> how many copies carry this server's signature
        public Func<bool> StopAsked;
        public Func<string> ContentList;                    // psu/content: the shared content files and their SHA-256 (content_share.json)
        public Func<string, byte[]> ContentFile;            // psu/content-file?id=: one shared file's bytes, null when not shared
        public Func<string, int?, string> DeleteAccount;   // psu/account-delete: xuid, slot (null = the whole account) -> what was done (this PC only)
        readonly Dictionary<string, string> namesByAddress = new Dictionary<string, string>();

        /// <summary>The Xbox Live name the newest sign-in from this address used.</summary>
        public string GamertagFrom(string ip) { lock (namesByAddress) return namesByAddress.TryGetValue(ip, out var n) ? n : null; }            // psu/stop: write every save, then stop (this PC's own launcher only)
        const int MostBody = 16 * 1024 * 1024;

        readonly Dictionary<string, IPAddress> reachedAt = new Dictionary<string, IPAddress>();
        /// <summary>
        /// The address a player's PC used to reach this server, as its last request said (the Host line); null: not known. Behind a router that isn't the address
        /// this PC has at home, which nobody outside can go to: until 2026-12-25 a friend who came over the internet was sent there by the server list and again after the login.
        /// </summary>
        public IPAddress ReachedAt(string remote) { lock (reachedAt) return reachedAt.TryGetValue(remote, out var a) ? a : null; }

        /// <summary>The Host line's address without its port; a name or an address nobody can go to: null.</summary>
        static IPAddress HostAddress(string host)
        {
            int i = host.IndexOf(':');
            if (i >= 0) host = host.Substring(0, i);
            return host.Count(c => c == '.') == 3 && IPAddress.TryParse(host, out var a) && a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !a.Equals(IPAddress.Any) && !a.Equals(IPAddress.Broadcast) ? a : null;
        }

        public XeniaApiServer(int port) { this.port = port; }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            running = true;
            new Thread(Accept) { IsBackground = true, Name = "xenia-api accept" }.Start();
            Log.Info("emulator web service listening on port " + port);
        }

        public void Stop() { running = false; try { listener?.Stop(); } catch { } }

        void Accept()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch { if (!running) return; continue; }
                new Thread(() => Serve(c)) { IsBackground = true, Name = "xenia-api conn" }.Start();
            }
        }

        void Serve(TcpClient c)
        {
            using (c)
            {
                c.ReceiveTimeout = 30000;
                var s = c.GetStream();
                var remote = ((IPEndPoint)c.Client.RemoteEndPoint).Address.ToString();
                var local = ((IPEndPoint)c.Client.LocalEndPoint).Address.ToString();
                try
                {
                    while (running)
                    {
                        string head = ReadHead(s);
                        if (head == null) return;
                        var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
                        var parts = lines[0].Split(' ');
                        if (parts.Length < 2) return;
                        string method = parts[0], path = parts[1];
                        int len = 0;
                        bool close = false;
                        IPAddress at = null;
                        foreach (var l in lines.Skip(1))
                        {
                            int i = l.IndexOf(':');
                            if (i < 0) continue;
                            var k = l.Substring(0, i).Trim().ToLowerInvariant();
                            var v = l.Substring(i + 1).Trim();
                            if (k == "content-length") int.TryParse(v, out len);
                            if (k == "host") at = HostAddress(v);
                            if (len < 0 || len > MostBody) return;
                            if (k == "connection" && v.ToLowerInvariant() == "close") close = true;
                        }
                        if (at != null) lock (reachedAt) reachedAt[remote] = at;
                        var body = new byte[len];
                        int got = 0;
                        while (got < len) { int n = s.Read(body, got, len - got); if (n <= 0) return; got += n; }
                        Respond(s, method, path, Encoding.UTF8.GetString(body), remote, at?.ToString() ?? local, out int status, out string text);
                        Log.Debug("api " + remote + " " + method + " " + path + " -> " + status + " " + (path.Contains("save-copy") ? text.Length + " bytes" : text.Length > 200 ? text.Substring(0, 200) : text));
                        if (close) return;
                    }
                }
                catch (IOException) { }
                catch (Exception e) { Log.Warn("api: " + e.Message); }
            }
        }

        static string ReadHead(Stream s)
        {
            var sb = new StringBuilder();
            int prev3 = 0;
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0) return sb.Length > 0 ? sb.ToString() : null;
                sb.Append((char)b);
                prev3 = (prev3 << 8 | b) & 0x7FFFFFFF;
                if (sb.Length >= 4 && sb[sb.Length - 4] == '\r' && sb[sb.Length - 3] == '\n' && sb[sb.Length - 2] == '\r' && sb[sb.Length - 1] == '\n')
                    return sb.ToString(0, sb.Length - 4);
                if (sb.Length > 65536) return null;
            }
        }

        void Respond(Stream s, string method, string rawPath, string body, string remote, string local, out int status, out string text)
        {
            string path = rawPath.Split('?')[0].Trim('/');
            var route = XeniaApiRoutes.Routes.FirstOrDefault(r => Matches(r, method, path)) ?? XeniaApiRoutes.Routes.Last();
            status = route.Status;
            text = route.Body;
            if (route.Id == "content-file")      // bytes, not JSON (content_share.json: only the sheet's files, by row id)
            {
                string id = rawPath.Contains("?") ? rawPath.Substring(rawPath.IndexOf('?') + 1).Split('&').Select(q => q.Split('=')).Where(q => q.Length == 2 && q[0] == "id").Select(q => Uri.UnescapeDataString(q[1])).FirstOrDefault() : null;
                byte[] data = id != null && ContentFile != null ? ContentFile(id) : null;
                status = data == null ? 404 : 200;
                text = data == null ? "not shared" : data.Length + " bytes of " + id;
                var payload = data ?? Encoding.UTF8.GetBytes("{\"error\":\"not shared\"}");
                var h = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + (data == null ? " Not Found" : " OK") + "\r\nContent-Type: " + (data == null ? "application/json" : "application/octet-stream") + "\r\nContent-Length: " + payload.Length + "\r\nConnection: keep-alive\r\n\r\n");
                s.Write(h, 0, h.Length);
                s.Write(payload, 0, payload.Length);
                s.Flush();
                return;
            }
            if (route.Id == "players")
            {
                try
                {
                    var d = json.Deserialize<Dictionary<string, object>>(body);
                    string host = d != null && d.TryGetValue("hostAddress", out var h) ? h as string : remote;
                    lock (players) players[host ?? remote] = body;
                    string tag = d != null && d.TryGetValue("gamertag", out var g) ? g as string : "?";
                    if (!string.IsNullOrEmpty(tag) && tag != "?") lock (namesByAddress) namesByAddress[remote] = tag;
                    Log.Info("profile signed in to the server: " + tag + " (" + remote + ")");
                    SignedIn?.Invoke(tag);
                }
                catch (Exception e) { Log.Warn("players body: " + e.Message); }
            }
            else if (route.Id == "players-find")
            {
                string host = remote;
                try
                {
                    var d = json.Deserialize<Dictionary<string, object>>(body);
                    if (d != null && d.TryGetValue("hostAddress", out var h) && h is string hs) host = hs;
                }
                catch { }
                lock (players) text = players.TryGetValue(host, out var p) ? p : players.Values.LastOrDefault() ?? "{}";
            }
            text = text.Replace("{client_ip}", remote).Replace("{server_ip}", local)
                       .Replace("{in_lobby}", InLobby != null && InLobby(remote) ? "true" : "false")
                       .Replace("{game_patch}", Generated.GamePatch.TomlBase64);
            // after the shared words above, so nothing in a player's save is ever taken for one of them
            if (route.Id == "content-list") text = text.Replace("{content_list}", ContentList != null ? ContentList() : "{\"enabled\":false,\"files\":[]}");
            else if (route.Id == "save-copy-get") text = text.Replace("{save_copies}", SaveCopies != null ? SaveCopies(remote) : "{\"copies\":[]}");
            else if (route.Id == "bag-check") text = text.Replace("{bag_put_back}", (BagCheck != null ? BagCheck(body, remote) : 0).ToString());
            else if (route.Id == "palette-watch") text = text.Replace("{palette_kept}", PaletteNotes != null && PaletteNotes(body, remote) ? "true" : "false");
            else if (route.Id == "save-copy-put") text = text.Replace("{copies_taken}", (TakeCopies != null ? TakeCopies(body, remote) : 0).ToString());
            else if (route.Id == "account-delete") text = text.Replace("{account_deleted}", json.Serialize(AccountDelete(body, remote)));
            else if (route.Id == "stop") text = text.Replace("{stopping}", IPAddress.TryParse(remote, out var from) && IPAddress.IsLoopback(from) && StopAsked != null && StopAsked() ? "true" : "false");
            var bytes = Encoding.UTF8.GetBytes(text);
            string reason = status == 200 ? "OK" : status == 201 ? "Created" : "Status";
            var head = "HTTP/1.1 " + status + " " + reason + "\r\nContent-Type: application/json\r\nContent-Length: " + bytes.Length + "\r\nConnection: keep-alive\r\n\r\n";
            var hb = Encoding.ASCII.GetBytes(head);
            s.Write(hb, 0, hb.Length);
            s.Write(bytes, 0, bytes.Length);
            s.Flush();
        }

        string AccountDelete(string body, string remote)
        {
            if (!IPAddress.TryParse(remote, out var from) || !IPAddress.IsLoopback(from)) return "refused: only the server's own PC can delete accounts";
            if (DeleteAccount == null) return "refused: not ready";
            try
            {
                var d = json.Deserialize<Dictionary<string, object>>(body);
                string xuid = d != null && d.TryGetValue("xuid", out var x) ? x as string : null;
                if (string.IsNullOrEmpty(xuid)) return "refused: no account named";
                int? slot = d.TryGetValue("slot", out var sl) && sl != null && Convert.ToInt32(sl) >= 0 ? Convert.ToInt32(sl) : (int?)null;
                return DeleteAccount(xuid, slot);
            }
            catch (Exception e) { return "failed: " + e.Message; }
        }

        static bool Matches(XeniaApiRoutes.Route r, string method, string path)
        {
            if (r.Method != "ANY" && !string.Equals(r.Method, method, StringComparison.OrdinalIgnoreCase)) return false;
            string pattern = r.Path.Replace("{title}", GamePatch.TitleId);
            if (pattern == "*") return true;
            if (pattern.EndsWith("*")) return path.StartsWith(pattern.TrimEnd('*'), StringComparison.OrdinalIgnoreCase);
            return string.Equals(pattern, path, StringComparison.OrdinalIgnoreCase);
        }
    }
}
