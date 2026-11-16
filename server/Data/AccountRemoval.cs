using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// The Player Account Manager's deletions (creator 2026-11-16: "delete there account completly to start anew ... a deadmans switch if the inventory
    /// gets corrupted ... ask which character to delete or just delete whole account profile"; "a server only program"). Shared by the server (psu/account-delete,
    /// while it runs) and the manager itself (dev/Player Account Manager.exe, while it doesn't). Works on the raw records: MongoDB's account document
    /// (lowercase keys) and the json file (the Account class's field names). Every deletion leaves a note in the data folder's deleted-accounts
    /// (sheets/save_rules.json) with a save number past every save there is: a copy on a player's PC made before it is ignored at login, so what was deleted
    /// never comes back; and a backup of what was deleted beside it.
    /// </summary>
    public static class AccountRemoval
    {
        public sealed class Listed
        {
            public string Xuid = "", Gamertag = "";
            public DateTime LastLogin;
            public List<Tuple<int, string, int>> Characters = new List<Tuple<int, string, int>>();   // slot, name, level
            public bool Sim => Xuid.StartsWith(Systems.SimXuidPrefix, StringComparison.OrdinalIgnoreCase);
            /// <summary>The Xbox Live name the player signed in with, once the server has seen it (0.6.165 on).</summary>
            public string Name => Gamertag.Length > 0 && !string.Equals(Gamertag, Xuid, StringComparison.OrdinalIgnoreCase) ? Gamertag : "";
        }

        static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static string Folder(string dataDir) => Path.Combine(dataDir, Systems.DeletedFolder);
        static string NotePath(string dataDir, string xuid) => Path.Combine(Folder(dataDir), Safe(xuid) + ".json");
        static string FilePath(string dataDir, string xuid) => Path.Combine(dataDir, "accounts", Safe(xuid) + ".json");
        static string Safe(string s) { foreach (var ch in Path.GetInvalidFileNameChars()) s = s.Replace(ch, '_'); return s; }
        static long NowMs() => (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;

        static object Get(IDictionary<string, object> d, params string[] keys)
        {
            foreach (var k in keys) if (d != null && d.TryGetValue(k, out var v) && v != null) return v;
            return null;
        }
        static long Long(object v) { try { return v == null ? 0 : Convert.ToInt64(v); } catch { return 0; } }

        /// <summary>The save number of the account's last deletion (0 when nothing was ever deleted from it).</summary>
        public static long DeletedAt(string dataDir, string xuid)
        {
            try
            {
                string p = NotePath(dataDir, xuid);
                if (!File.Exists(p)) return 0;
                return Long(Get(Json().Deserialize<Dictionary<string, object>>(File.ReadAllText(p)), "saveNumber"));
            }
            catch { return 0; }
        }

        /// <summary>Every account: MongoDB's and the json files' (the record with the higher save number shown when both have it).</summary>
        public static List<Listed> List(MongoLite mongo, string dataDir)
        {
            var found = new Dictionary<string, Tuple<long, Listed>>();
            void Add(IDictionary<string, object> d, string fallbackId)
            {
                var l = new Listed { Xuid = Convert.ToString(Get(d, "_id", "Xuid") ?? fallbackId), Gamertag = Convert.ToString(Get(d, "gamertag", "Gamertag") ?? "") };
                if (l.Xuid.Length == 0) return;
                var when = Get(d, "lastLogin", "LastLogin");
                if (when is DateTime dt) l.LastLogin = dt.ToLocalTime();
                if (Get(d, "characters", "Characters") is IEnumerable cs)
                    foreach (var o in cs)
                        if (o is IDictionary<string, object> c)
                            l.Characters.Add(Tuple.Create((int)Long(Get(c, "slot", "Slot")), Convert.ToString(Get(c, "name", "Name") ?? "?"), Math.Max(1, (int)Long(Get(c, "level", "Level")))));
                long n = Long(Get(d, "saveNumber", "SaveNumber"));
                if (!found.TryGetValue(l.Xuid, out var had) || had.Item1 < n || (had.Item1 == n && had.Item2.Name.Length == 0)) found[l.Xuid] = Tuple.Create(n, l);
            }
            if (mongo != null) foreach (var d in mongo.All(mongo.Collection)) Add(d, "");
            string dir = Path.Combine(dataDir, "accounts");
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, "*.json"))
                {
                    try { Add(Json().Deserialize<Dictionary<string, object>>(File.ReadAllText(f)), Path.GetFileNameWithoutExtension(f)); }
                    catch { }
                }
            return found.Values.Select(v => v.Item2).OrderBy(l => l.Sim).ThenBy(l => l.Name.Length == 0).ThenBy(l => l.Name).ThenByDescending(l => l.LastLogin).ThenBy(l => l.Xuid).ToList();
        }

        /// <summary>
        /// Deletes one character (slot) or the whole account (slot null) from MongoDB and the json file, notes it and keeps a backup. atLeast: the newest
        /// save number the caller knows of (the running server's). Returns what was done, in words.
        /// </summary>
        public static string Remove(MongoLite mongo, string dataDir, string xuid, int? slot, long atLeast)
        {
            var json = Json();
            Dictionary<string, object> doc = mongo?.FindById(xuid);
            string filePath = FilePath(dataDir, xuid);
            Dictionary<string, object> file = null;
            if (File.Exists(filePath)) { try { file = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(filePath)); } catch { } }
            if (doc == null && file == null) return "nothing to delete: no account " + xuid;

            long number = Math.Max(NowMs() + Systems.DeletedMarginSeconds * 1000L, Math.Max(atLeast, Math.Max(Long(Get(doc, "saveNumber")), Long(Get(file, "SaveNumber")))) + 1);
            number = Math.Max(number, DeletedAt(dataDir, xuid) + 1);
            Directory.CreateDirectory(Path.Combine(Folder(dataDir), "backups"));
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            File.WriteAllText(Path.Combine(Folder(dataDir), "backups", Safe(xuid) + " " + stamp + ".json"),
                json.Serialize(new Dictionary<string, object> { { "mongo", doc }, { "file", file } }));

            string what, whatName = "";
            if (slot == null)
            {
                if (doc != null) mongo.Delete(mongo.Collection, xuid);
                if (file != null) File.Delete(filePath);
                what = "the whole account";
            }
            else
            {
                int gone = 0;
                if (doc != null && Get(doc, "characters") is IList dl)
                {
                    var keep = dl.Cast<object>().Where(o => !(o is IDictionary<string, object> c && (int)Long(Get(c, "slot")) == slot.Value)).ToList();
                    foreach (var o in dl) if (o is IDictionary<string, object> c && (int)Long(Get(c, "slot")) == slot.Value) whatName = Convert.ToString(Get(c, "name"));
                    gone = Math.Max(gone, dl.Count - keep.Count);
                    doc["characters"] = keep;
                    doc["saveNumber"] = number;
                    mongo.Replace(xuid, doc);
                }
                if (file != null && Get(file, "Characters") is IList fl)
                {
                    var keep = fl.Cast<object>().Where(o => !(o is IDictionary<string, object> c && (int)Long(Get(c, "Slot")) == slot.Value)).ToList();
                    foreach (var o in fl) if (o is IDictionary<string, object> c && (int)Long(Get(c, "Slot")) == slot.Value && whatName.Length == 0) whatName = Convert.ToString(Get(c, "Name"));
                    gone = Math.Max(gone, fl.Count - keep.Count);
                    file["Characters"] = keep;
                    file["SaveNumber"] = number;
                    File.WriteAllText(filePath + ".tmp", json.Serialize(file));
                    File.Copy(filePath + ".tmp", filePath, true);
                    File.Delete(filePath + ".tmp");
                }
                if (gone == 0) return "nothing to delete: " + xuid + " has no character in slot " + (slot.Value + 1);
                what = "character " + whatName + " (slot " + (slot.Value + 1) + ")";
            }

            File.WriteAllText(NotePath(dataDir, xuid), json.Serialize(new Dictionary<string, object> {
                { "xuid", xuid }, { "saveNumber", number }, { "when", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") }, { "what", what },
                { "why", "Player Account Manager: copies on players' PCs made before this are ignored" } }));

            // this PC's own kept copies of the account (the host's launcher): gone too; other PCs' are ignored by the note above
            try
            {
                string copies = Path.Combine(dataDir, Systems.CopyFolder);
                if (Directory.Exists(copies))
                    foreach (var f in Directory.GetFiles(copies, Safe(xuid) + ".json", SearchOption.AllDirectories)) File.Delete(f);
            }
            catch { }
            return "deleted " + what + " of " + xuid + " (backup kept in " + Systems.DeletedFolder + "\\backups)";
        }
    }
}
