using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// What this server's game folder shares with players who join it (sheets/content_share.json, creator 2026-12-06: 'make it where the player that
    /// loads in asks the server if theres an update from the server and if there missing content ... it will pull that info'). psu/content lists each
    /// shared file with its SHA-256 (or absent), psu/content-file?id= sends one; the joiner's Game Launcher takes every file that differs before its
    /// game starts. Only the sheet's files, by their row id: nothing else in the game folder can be asked for.
    /// </summary>
    public static class ContentShare
    {
        static readonly Dictionary<string, (long Size, DateTime When, string Sha)> hashes = new Dictionary<string, (long, DateTime, string)>();
        static string dataDir;

        /// <summary>The game's DATA folder (the one with xf_PlyMotActDat.afs), found once under the game folder.</summary>
        public static string DataFolder(string gameDir)
        {
            if (dataDir != null && Directory.Exists(dataDir)) return dataDir;
            const string marker = "xf_PlyMotActDat.afs";
            try
            {
                if (File.Exists(Path.Combine(gameDir, marker))) return dataDir = gameDir;
                string hit = Directory.EnumerateFiles(gameDir, marker, SearchOption.AllDirectories)
                    .Where(f => f.IndexOf(Path.DirectorySeparatorChar + "DLC", StringComparison.OrdinalIgnoreCase) < 0)
                    .OrderBy(f => f.Length).FirstOrDefault();
                return dataDir = hit == null ? null : Path.GetDirectoryName(hit);
            }
            catch (Exception) { return null; }
        }

        static string PathOf(string gameDir, (string Id, string Place, string File) f)
        {
            if (f.Place == "patches") return Path.Combine(gameDir, "patches", f.File);
            string data = DataFolder(gameDir);
            return data == null ? null : Path.Combine(data, f.File);
        }

        static string Sha(string path)
        {
            var fi = new FileInfo(path);
            lock (hashes)
                if (hashes.TryGetValue(path, out var h) && h.Size == fi.Length && h.When == fi.LastWriteTimeUtc) return h.Sha;
            string sha;
            using (var s = File.OpenRead(path)) using (var alg = SHA256.Create()) sha = string.Concat(alg.ComputeHash(s).Select(b => b.ToString("x2")));
            lock (hashes) hashes[path] = (fi.Length, fi.LastWriteTimeUtc, sha);
            return sha;
        }

        /// <summary>psu/content: {"enabled", "files": [{id, place, file, size, sha256 (null: this host hasn't it)}]}.</summary>
        public static string List(string gameDir)
        {
            var files = new List<object>();
            if (Systems.ContentShareEnabled)
                foreach (var f in Systems.ContentFiles)
                {
                    string p = PathOf(gameDir, f);
                    bool there = p != null && File.Exists(p);
                    files.Add(new Dictionary<string, object> { ["id"] = f.Id, ["place"] = f.Place, ["file"] = f.File,
                        ["size"] = there ? new FileInfo(p).Length : 0, ["sha256"] = there ? Sha(p) : null });
                }
            return new JavaScriptSerializer().Serialize(new Dictionary<string, object> { ["enabled"] = Systems.ContentShareEnabled, ["files"] = files });
        }

        /// <summary>psu/content-file?id=: the bytes of one shared file; null when the id isn't a shared file or this host hasn't it.</summary>
        public static byte[] File1(string gameDir, string id)
        {
            if (!Systems.ContentShareEnabled) return null;
            var f = Systems.ContentFiles.FirstOrDefault(x => x.Id == id);
            if (f.Id == null) return null;
            string p = PathOf(gameDir, f);
            return p != null && File.Exists(p) ? File.ReadAllBytes(p) : null;
        }
    }
}
