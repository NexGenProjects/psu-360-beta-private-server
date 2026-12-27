using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using PsuServer.Generated;

namespace GameLauncher
{
    /// <summary>
    /// Before a joiner's game starts, the host's shared content (sheets/content_share.json, added 2026-12-06: 'make it where the player that loads in
    /// asks the server if theres an update from the server and if there missing content ... it will pull that info', 'you may have to change how the
    /// update function works in the launcher to check from the server to then send to client'): the host's server lists its files with their SHA-256
    /// (psu/content); every one that differs here is taken (from this PC's backup when that copy is the one wanted, else psu/content-file), checked
    /// against the list and put in place. Only files this launcher's own sheet lists, in the game's DATA folder or patches, are ever written; the
    /// player's own copy is kept once in "Server content backup" beside it.
    /// </summary>
    public static class HostContent
    {
        public const string BackupFolder = "Server content backup", TakenFile = "taken.json";

        /// <summary>A map copy the host's server made for Level Editor models (server CustomModelMaps, listed as "custom-map:" + its file; added 2026-12-22):
        /// taken only as a file of that form, and only where this PC has no map of that name or has one a host gave it, so a player's own map is never
        /// replaced. Hosting again takes the copies away (the hosting server makes its own).</summary>
        public const string CustomMapId = "custom-map:";
        static readonly System.Text.RegularExpressions.Regex CustomMapFile = new System.Text.RegularExpressions.Regex(@"^Scene2?[/\\]xf_sn_[a-z]{2}\d{4}_00\.nbl$");

        /// <summary>What was taken from a host in a folder: file -> the host's SHA-256 ("aside": a patch of ours put aside), so hosting again can put the
        /// player's own back (only files still as the host had them: anything changed here since stays).</summary>
        static Dictionary<string, string> Taken(string backupDir)
        {
            string f = Path.Combine(backupDir, TakenFile);
            try { return File.Exists(f) ? new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(f)) ?? new Dictionary<string, string>() : new Dictionary<string, string>(); }
            catch (Exception) { return new Dictionary<string, string>(); }
        }

        static void SaveTaken(string backupDir, Dictionary<string, string> t)
        {
            Directory.CreateDirectory(backupDir);
            string f = Path.Combine(backupDir, TakenFile);
            if (t.Count == 0) { if (File.Exists(f)) File.Delete(f); return; }
            File.WriteAllText(f, new JavaScriptSerializer().Serialize(t));
        }

        /// <summary>Hosting (Play, Start server): the player's own content back where a host's is still in place. Returns one line for the log, or null.</summary>
        public static string Restore(string gameDir)
        {
            int back = 0;
            foreach (string dir in new[] { DataFolder(gameDir), Path.Combine(gameDir, "patches") })
            {
                if (dir == null) continue;
                string backupDir = Path.Combine(dir, BackupFolder);
                var taken = Taken(backupDir);
                foreach (var kv in taken)
                {
                    string target = Path.Combine(dir, kv.Key), backup = Path.Combine(backupDir, kv.Key);
                    try
                    {
                        if (kv.Value == "aside") { if (!File.Exists(target) && File.Exists(backup)) { File.Copy(backup, target); back++; } continue; }
                        if (CustomMapFile.IsMatch(kv.Key) && !File.Exists(backup)) { if (File.Exists(target) && Sha(target) == kv.Value) { File.Delete(target); back++; } continue; }      // a host's model map copy (added 2026-12-22)
                        if (File.Exists(target) && File.Exists(backup) && Sha(target) == kv.Value) { File.Copy(backup, target, true); back++; }
                    }
                    catch (Exception) { }
                }
                if (taken.Count > 0) SaveTaken(backupDir, new Dictionary<string, string>());
            }
            return back == 0 ? null : "Your own game content is back (" + back + " file(s) a host's server had given this PC).";
        }

        static string Sha(string path)
        {
            using (var s = File.OpenRead(path)) using (var a = SHA256.Create()) return string.Concat(a.ComputeHash(s).Select(b => b.ToString("x2")));
        }

        static string Sha(byte[] d) { using (var a = SHA256.Create()) return string.Concat(a.ComputeHash(d).Select(b => b.ToString("x2"))); }

        /// <summary>The game's DATA folder (the one with xf_PlyMotActDat.afs) under the game folder.</summary>
        public static string DataFolder(string gameDir)
        {
            const string marker = "xf_PlyMotActDat.afs";
            try
            {
                if (File.Exists(Path.Combine(gameDir, marker))) return gameDir;
                string hit = Directory.EnumerateFiles(gameDir, marker, SearchOption.AllDirectories)
                    .Where(f => f.IndexOf(Path.DirectorySeparatorChar + "DLC", StringComparison.OrdinalIgnoreCase) < 0)
                    .OrderBy(f => f.Length).FirstOrDefault();
                return hit == null ? null : Path.GetDirectoryName(hit);
            }
            catch (Exception) { return null; }
        }

        static byte[] Get(string url, int timeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs;
            using (var r = req.GetResponse()) using (var s = r.GetResponseStream()) using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }

        /// <summary>How far the patch from the host is, for the launcher's patch window (added 2026-12-26: a joiner saw nothing but "Checking the host's content" for minutes).</summary>
        public sealed class Progress
        {
            public volatile bool Checking = true, Cancel;
            public volatile int Checked, ToCheck, File, Files;      // files looked at, of how many; the file being taken, of how many
            public long Done, Total;                                // bytes downloaded, of how many (Interlocked)
            public volatile string Name = "";
        }

        /// <summary>What came of it. Missing: the files that didn't arrive; Unreachable: nobody answered at the host's address (an older server that answers is not that).</summary>
        public sealed class Result { public string Note; public readonly List<string> Missing = new List<string>(); public bool Unreachable, Cancelled; public int Changed; }

        /// <summary>One file from the host, written as it arrives; its SHA-256.</summary>
        static string Download(string url, string to, Progress p)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = 60000; req.ReadWriteTimeout = 60000;      // no answer for a minute: a dropped connection
            using (var r = req.GetResponse()) using (var s = r.GetResponseStream()) using (var f = File.Create(to)) using (var a = SHA256.Create())
            {
                var b = new byte[1 << 16];
                for (int n; (n = s.Read(b, 0, b.Length)) > 0;)
                {
                    if (p.Cancel) throw new OperationCanceledException();
                    f.Write(b, 0, n); a.TransformBlock(b, 0, n, null, 0);
                    System.Threading.Interlocked.Add(ref p.Done, n);
                }
                a.TransformFinalBlock(b, 0, 0);
                return string.Concat(a.Hash.Select(x => x.ToString("x2")));
            }
        }

        const int Tries = 3, TryAgainMs = 2000;

        /// <summary>Makes this PC's shared content the host's: first looks which files differ, then takes those. say: each step, for the launcher's log.</summary>
        public static Result Take(string server, string gameDir, Action<string> say, Progress p)
        {
            var result = new Result();
            Result Note(string note) { result.Note = note; return result; }
            string root = "http://" + server + ":" + Ports.Api + "/psu/";
            Dictionary<string, object> list;
            try { list = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(System.Text.Encoding.UTF8.GetString(Get(root + "content", 15000))); }
            catch (Exception e)
            {
                result.Unreachable = e is WebException w && w.Response == null;
                return Note("Could not ask the host for its content (" + e.Message + ")" + (result.Unreachable ? "." : "; the host's server may be older. Using this PC's files."));
            }
            if (list == null || !(list.TryGetValue("enabled", out var en) && en is bool on && on)) return Note("The host shares no content; using this PC's files.");
            var rows = (list.TryGetValue("files", out var fs) ? fs as System.Collections.ArrayList : null)?.OfType<Dictionary<string, object>>().ToList() ?? new List<Dictionary<string, object>>();
            string data = DataFolder(gameDir);
            int took = 0, fromBackup = 0, same = 0, aside = 0;
            var takenBy = new Dictionary<string, Dictionary<string, string>>();
            Dictionary<string, string> TakenIn(string backupDir) => takenBy.TryGetValue(backupDir, out var t) ? t : takenBy[backupDir] = Taken(backupDir);
            void Miss(string file, string why) { result.Missing.Add(file); say("content: " + file + " " + why); }
            var plan = new List<(string Id, string File, string Target, string BackupDir, string Want, long Size, bool Custom, bool Backup)>();
            p.ToCheck = rows.Count;
            foreach (var r in rows)
            {
                if (p.Cancel) { result.Cancelled = true; return Note("Stopped before the patch began."); }
                p.Checked++;
                string id = r.TryGetValue("id", out var i) ? i as string : null;
                var mine = Systems.ContentFiles.FirstOrDefault(f => f.Id == id);
                bool custom = mine.Id == null && id != null && id.StartsWith(CustomMapId) && r.TryGetValue("file", out var cf) && cf is string cfs && CustomMapFile.IsMatch(cfs);
                if (custom) mine = (id, "DATA", ((string)r["file"]).Replace('/', Path.DirectorySeparatorChar));      // a map copy carrying Level Editor models (added 2026-12-22)
                if (mine.Id == null) { say("content: skipped " + id + " (this launcher doesn't share that file)"); continue; }      // only our own sheet's files
                if (!custom && mine.File.IndexOf('/') >= 0) mine = (mine.Id, mine.Place, mine.File.Replace('/', Path.DirectorySeparatorChar));      // a file in a DATA sub-folder (Object/xf_obj_npc.afs; preflight allows no .. or absolute path; added 2026-12-22)
                if (Path.IsPathRooted(mine.File) || mine.File.Contains("..")) { say("content: skipped " + id + " (not a file inside the game's folders)"); continue; }      // added 2026-12-22
                string want = r.TryGetValue("sha256", out var h) ? (h as string ?? "").ToLowerInvariant() : "";
                string dir = mine.Place == "patches" ? Path.Combine(gameDir, "patches") : data;
                if (dir == null) { Miss(mine.File, "has no place: the game's DATA folder wasn't found"); continue; }
                string target = Path.Combine(dir, mine.File), backupDir = Path.Combine(dir, BackupFolder), backup = Path.Combine(backupDir, mine.File);
                var taken = TakenIn(backupDir);
                try
                {
                    bool have = File.Exists(target);
                    if (custom && have && !taken.ContainsKey(mine.File)) { say("content: skipped " + mine.File + " (this PC has its own map of that name)"); continue; }
                    if (want.Length != 64)      // the host hasn't this file: a patch of ours is put aside (game data stays)
                    {
                        if (have && mine.Place == "patches")
                        {
                            Directory.CreateDirectory(backupDir);
                            if (File.Exists(backup)) File.Delete(backup);
                            File.Move(target, backup);
                            taken[mine.File] = "aside";
                            SaveTaken(backupDir, taken);
                            aside++; say("content: put aside " + mine.File + " (the host doesn't use it)");
                        }
                        continue;
                    }
                    if (have && Sha(target) == want) { same++; continue; }
                    bool kept = File.Exists(backup) && Sha(backup) == want;
                    long size = r.TryGetValue("size", out var sz) ? Convert.ToInt64(sz) : 0;
                    plan.Add((id, mine.File, target, backupDir, want, size, custom, kept));
                    if (!kept) p.Total += size;
                }
                catch (Exception e) { Miss(mine.File, "couldn't be looked at (" + e.Message + ")"); }
            }
            p.Files = plan.Count;
            p.Checking = false;
            if (plan.Count > 0) say("content: " + plan.Count + " file(s) differ from the host's, " + (p.Total / 1048576.0).ToString("0") + " MB to download");
            foreach (var f in plan)
            {
                p.File++; p.Name = Path.GetFileName(f.File);
                string backup = Path.Combine(f.BackupDir, f.File), fresh = f.Target + ".download";
                var taken = TakenIn(f.BackupDir);
                try
                {
                    if (p.Cancel) throw new OperationCanceledException();
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)); Directory.CreateDirectory(Path.GetDirectoryName(f.Target));      // a sub-folder file's folders (added 2026-12-22)
                    bool have = File.Exists(f.Target);
                    if (f.Backup) { File.Copy(backup, fresh, true); fromBackup++; }
                    else
                    {
                        if (have && !taken.ContainsKey(f.File)) File.Copy(f.Target, backup, true);      // the player's own copy (not one a host gave)
                        say("content: downloading " + f.File + " from the host (" + (f.Size / 1048576.0).ToString("0.0") + " MB)...");
                        for (int t = 1; ; t++)      // a dropped connection is tried again (added 2026-12-26)
                        {
                            long before = System.Threading.Interlocked.Read(ref p.Done);
                            string wrong;
                            try { if (Download(root + "content-file?id=" + Uri.EscapeDataString(f.Id), fresh, p) == f.Want) break; wrong = "it doesn't match the host's list"; }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception e) { wrong = e.Message; }
                            System.Threading.Interlocked.Exchange(ref p.Done, before);
                            if (t == Tries) throw new IOException(wrong);
                            say("content: " + f.File + " didn't arrive (" + wrong + "), trying again");
                            for (int w = 0; w < TryAgainMs && !p.Cancel; w += 100) System.Threading.Thread.Sleep(100);
                            if (p.Cancel) throw new OperationCanceledException();
                        }
                        took++;
                    }
                    if (have) File.Delete(f.Target);
                    File.Move(fresh, f.Target);
                    if (have || File.Exists(backup) || f.Custom) { taken[f.File] = f.Want; SaveTaken(f.BackupDir, taken); }      // after each file: a launcher closed half way still knows whose copy is whose (2026-12-26)
                    say("content: " + f.File + " is now the host's");
                }
                catch (OperationCanceledException) { try { File.Delete(fresh); } catch (Exception) { } result.Cancelled = true; break; }
                catch (Exception e) { try { File.Delete(fresh); } catch (Exception) { } Miss(f.File, "couldn't be taken (" + e.Message + ")"); }
            }
            int changed = result.Changed = took + fromBackup + aside, failed = result.Missing.Count;
            return Note(result.Cancelled ? "Patch stopped: " + changed + " file(s) taken so far. The next join goes on from there."
                 : failed > 0 ? "Host content: " + changed + " file(s) taken, " + failed + " couldn't be (the game may not match the host's items)."
                 : changed == 0 ? "Host content: this PC already has the host's " + same + " file(s)."
                 : "Host content: " + changed + " file(s) now match the host's (" + took + " downloaded" + (fromBackup > 0 ? ", " + fromBackup + " from this PC's backup" : "") + (aside > 0 ? ", " + aside + " put aside" : "") + ").");
        }
    }
}
