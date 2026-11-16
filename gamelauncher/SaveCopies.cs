using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;
using PsuServer.Generated;

namespace GameLauncher
{
    /// <summary>
    /// The signed copies of this PC's characters (sheets/save_rules.json; creator 2026-11-16, option 1): fetched from the server's psu/save-copy every
    /// CopyEverySeconds while the game runs and once more when it closes, one file per Xbox profile in save-copies\&lt;server&gt;; handed back before the game
    /// connects, so the server can fill in a save its MongoDB missed. The server signs them; a changed file doesn't match and is ignored there.
    /// </summary>
    public static class SaveCopies
    {
        static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        static string Folder(string server)
        {
            foreach (var ch in Path.GetInvalidFileNameChars()) server = server.Replace(ch, '_');
            return Path.Combine(Paths.DataDir, Systems.CopyFolder, server);
        }

        static string Url(string server) => "http://" + server + ":" + Ports.Api + "/psu/save-copy";

        /// <summary>Keeps the server's newest copies of this PC's characters. Returns how many it kept, or -1 when the server didn't answer.</summary>
        public static int Take(string server)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(Url(server));
                req.Timeout = 4000; req.ReadWriteTimeout = 4000;
                string body;
                using (var r = req.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream())) body = sr.ReadToEnd();
                var d = json.Deserialize<Dictionary<string, object>>(body);
                if (d == null || !d.TryGetValue("copies", out var cs) || !(cs is IEnumerable list)) return 0;
                string dir = Folder(server);
                int kept = 0;
                foreach (var o in list)
                {
                    if (!(o is Dictionary<string, object> c) || !(c.TryGetValue("xuid", out var x) && x is string xuid) || xuid.Length == 0) continue;
                    foreach (var ch in Path.GetInvalidFileNameChars()) xuid = xuid.Replace(ch, '_');
                    Directory.CreateDirectory(dir);
                    string file = Path.Combine(dir, xuid + ".json");
                    File.WriteAllText(file + ".tmp", json.Serialize(c));
                    if (File.Exists(file)) File.Replace(file + ".tmp", file, null); else File.Move(file + ".tmp", file);
                    kept++;
                }
                return kept;
            }
            catch { return -1; }
        }

        /// <summary>Hands this PC's kept copies to the server before the game connects. Returns a line for the log.</summary>
        public static string Give(string server)
        {
            string dir = Folder(server);
            var copies = new List<object>();
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, "*.json"))
                {
                    try { copies.Add(json.Deserialize<Dictionary<string, object>>(File.ReadAllText(f))); }
                    catch { }
                }
            if (copies.Count == 0) return "Save copies: none kept on this PC for this server yet.";
            try
            {
                var bytes = Encoding.UTF8.GetBytes(json.Serialize(new Dictionary<string, object> { { "copies", copies } }));
                var req = (HttpWebRequest)WebRequest.Create(Url(server));
                req.Method = "POST"; req.ContentType = "application/json"; req.ContentLength = bytes.Length;
                req.Timeout = 6000; req.ReadWriteTimeout = 6000;
                using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                string body;
                using (var r = req.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream())) body = sr.ReadToEnd();
                var d = json.Deserialize<Dictionary<string, object>>(body);
                int taken = d != null && d.TryGetValue("taken", out var t) ? Convert.ToInt32(t) : 0;
                return "Save copies: handed " + copies.Count + " to the server, " + taken + " carry its signature" + (taken < copies.Count ? " (the rest were changed or are from another server, so it ignores them)" : "") + ".";
            }
            catch (Exception e) { return "Save copies: the server didn't take them (" + e.Message + "); it uses MongoDB alone."; }
        }

        /// <summary>Asks this PC's own server to write every save and stop. True when it agreed.</summary>
        public static bool AskStop()
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + Ports.Api + "/psu/stop");
                req.Method = "POST"; req.ContentLength = 0; req.Timeout = 2000; req.ReadWriteTimeout = 2000;
                string body;
                using (var r = req.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream())) body = sr.ReadToEnd();
                return body.Contains("true");
            }
            catch { return false; }
        }
    }
}
