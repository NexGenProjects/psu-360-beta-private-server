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
    /// The Game Launcher's updates (sheets/launcher_update.json, creator 2026-11-27: 'have it to where the launcher downloads updates from server').
    /// Reads the update folder's manifest.json and manifest.sig; only a list signed with this project's key (tools/update_sign.py) is taken. Every
    /// listed file whose SHA-256 differs from the game folder's is downloaded, checked against the list and put in place; a file in use (the launcher
    /// itself) is renamed with old_suffix first and the old copy goes at the next start. Nothing outside the game folder is written.
    /// </summary>
    public static class Updater
    {
        public sealed class Result { public int Updated, Failed; public bool LauncherChanged; public string Version = "", Note = ""; }

        static string folder = AppDomain.CurrentDomain.BaseDirectory;
        static string Folder => folder;

        /// <summary>Old copies left by the last update (they were in use then).</summary>
        public static void CleanOld()
        {
            try
            {
                foreach (var f in Directory.GetFiles(Folder, "*" + Systems.LuOldSuffix, SearchOption.AllDirectories))
                    try { File.Delete(f); } catch { }
            }
            catch { }
        }

        /// <summary>baseUrl and into: another update folder and game folder (tests only); left out, the sheet's and this launcher's own.</summary>
        public static Result Run(Action<string> say, string baseUrl = null, string into = null)
        {
            var r = new Result();
            string url = baseUrl ?? Systems.LuBaseUrl;
            if (into != null) folder = into;
            if (!Systems.LuEnabled) { r.Note = "Updates are off."; return r; }
            if (Systems.LuKeyN.Length == 0) { r.Note = "No update key in this launcher."; return r; }
            byte[] manifest, sig;
            try
            {
                manifest = Get(url + Systems.LuManifest);
                sig = FromHex(System.Text.Encoding.ASCII.GetString(Get(url + Systems.LuSignature)).Trim());
            }
            catch (Exception e) { r.Note = "Update server not reachable (" + e.Message + "); carrying on with this version."; return r; }
            if (!Signed(manifest, sig)) { r.Note = "The update list isn't signed with this project's key; nothing was changed."; return r; }
            var list = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(System.Text.Encoding.UTF8.GetString(manifest));
            r.Version = list.TryGetValue("version", out var v) ? v as string ?? "" : "";
            var files = (list.TryGetValue("files", out var fs) ? fs as System.Collections.ArrayList : null)?.OfType<Dictionary<string, object>>().ToList() ?? new List<Dictionary<string, object>>();
            string self = Path.GetFullPath(System.Reflection.Assembly.GetExecutingAssembly().Location);
            foreach (var f in files)
            {
                string rel = f.TryGetValue("path", out var p) ? p as string : null;
                string hash = f.TryGetValue("sha256", out var h) ? (h as string ?? "").ToLowerInvariant() : "";
                string target = Inside(rel);
                if (target == null || hash.Length != 64) { say("update: skipped a file the list names oddly: " + rel); continue; }
                if (File.Exists(target) && Sha(File.ReadAllBytes(target)) == hash) continue;
                byte[] data;
                try { data = Get(url + string.Join("/", rel.Split('/').Select(Uri.EscapeDataString))); }
                catch (Exception e) { say("update: " + rel + " didn't download (" + e.Message + ")"); r.Failed++; continue; }
                if (Sha(data) != hash) { say("update: " + rel + " didn't match the list; left as it was"); r.Failed++; continue; }
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    string fresh = target + ".download";
                    File.WriteAllBytes(fresh, data);
                    if (File.Exists(target))
                    {
                        string old = target + Systems.LuOldSuffix;
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(target, old);         // a running file can be renamed, not overwritten
                    }
                    File.Move(fresh, target);
                    r.Updated++;
                    if (string.Equals(Path.GetFullPath(target), self, StringComparison.OrdinalIgnoreCase)) r.LauncherChanged = true;
                    say("update: " + rel);
                }
                catch (Exception e) { say("update: " + rel + " couldn't be put in place (" + e.Message + ")"); r.Failed++; }
            }
            string ver = r.Version.Length > 0 ? " " + r.Version : "";
            r.Note = r.Failed > 0 ? (r.Updated > 0 ? "Updated " + r.Updated + " file(s) to" + ver + ", but " : "") + r.Failed + " file(s) couldn't be downloaded; try again later."
                   : r.Updated == 0 ? "Up to date" + (ver.Length > 0 ? " (" + ver.Trim() + ")." : ".") : "Updated " + r.Updated + " file(s) to" + ver + ".";
            return r;
        }

        /// <summary>A path the list names, inside the game folder; null for anything that would land elsewhere.</summary>
        static string Inside(string rel)
        {
            if (string.IsNullOrEmpty(rel) || rel.Contains("..") || rel.Contains(":") || rel.StartsWith("/") || rel.StartsWith("\\")) return null;
            string root = Path.GetFullPath(Folder);
            string full = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
        }

        static byte[] Get(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = req.ReadWriteTimeout = Systems.LuTimeoutSeconds * 1000;
            using (var resp = req.GetResponse())
            using (var s = resp.GetResponseStream())
            using (var m = new MemoryStream())
            {
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        static bool Signed(byte[] data, byte[] sig)
        {
            try
            {
                using (var rsa = new RSACng())
                {
                    rsa.ImportParameters(new RSAParameters { Modulus = FromHex(Systems.LuKeyN), Exponent = FromHex(Systems.LuKeyE) });
                    return rsa.VerifyData(data, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                }
            }
            catch { return false; }
        }

        static string Sha(byte[] b) { using (var s = SHA256.Create()) return string.Concat(s.ComputeHash(b).Select(x => x.ToString("x2"))); }

        static byte[] FromHex(string hex)
        {
            if (hex.Length % 2 == 1) hex = "0" + hex;
            var b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return b;
        }
    }
}
