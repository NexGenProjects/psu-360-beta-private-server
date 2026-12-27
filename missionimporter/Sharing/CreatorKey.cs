using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// A profile's signing key for the missions it shares (added 2026-12-22: 'list creator name ... to verify who signed it. This is so that
    /// way people can trust one another'). An ECDSA P-256 key made the first time a profile packs a mission, kept in Windows' own key store for
    /// this Windows user (CngKey "PSU Level Editor creator &lt;XUID&gt;", not exportable), so the private half never sits in a file. A mission
    /// pack carries the public half (EccPublicBlob) and its fingerprint; a profile name can be made up by anyone, the key cannot be copied.
    /// </summary>
    public static class CreatorKey
    {
        static string Name(string xuid) => "PSU Level Editor creator " + xuid.ToUpperInvariant();

        /// <summary>The profile's key, made the first time.</summary>
        public static CngKey For(XeniaProfile p)
        {
            if (p == null) throw new InvalidOperationException(Trust.NoProfile);
            if (CheckFolder != null) return ForCheck(p);
            if (CngKey.Exists(Name(p.Xuid))) return CngKey.Open(Name(p.Xuid));
            return CngKey.Create(CngAlgorithm.ECDsaP256, Name(p.Xuid), new CngKeyCreationParameters
            {
                ExportPolicy = CngExportPolicies.None, KeyUsage = CngKeyUsages.Signing, KeyCreationOptions = CngKeyCreationOptions.None,
            });
        }

        /// <summary>For checks (added 2026-12-26): with PSU_SHARE_CHECK set to a folder, keys, the known makers and the sharing choices are kept there and the player's own are never touched.</summary>
        internal static string CheckFolder => Environment.GetEnvironmentVariable("PSU_SHARE_CHECK") is string c && c.Length > 0 ? c : null;

        /// <summary>A made-up profile's key, a file in the check folder.</summary>
        static CngKey ForCheck(XeniaProfile p)
        {
            string f = Path.Combine(CheckFolder, "check-key-" + p.Xuid + ".bin");
            if (File.Exists(f)) return CngKey.Import(File.ReadAllBytes(f), CngKeyBlobFormat.EccPrivateBlob);
            var k = CngKey.Create(CngAlgorithm.ECDsaP256, null, new CngKeyCreationParameters { ExportPolicy = CngExportPolicies.AllowPlaintextExport, KeyUsage = CngKeyUsages.Signing });
            Directory.CreateDirectory(CheckFolder);
            File.WriteAllBytes(f, k.Export(CngKeyBlobFormat.EccPrivateBlob));
            return k;
        }

        public static byte[] PublicBlob(CngKey k) => k.Export(CngKeyBlobFormat.EccPublicBlob);

        /// <summary>The key's fingerprint as players compare it: the first 10 bytes of its SHA-256, in five groups (e.g. 3F2A-91C0-...).</summary>
        public static string Fingerprint(byte[] publicBlob)
        {
            using (var h = SHA256.Create())
            {
                var d = h.ComputeHash(publicBlob);
                return string.Join("-", Enumerable.Range(0, 5).Select(i => d[2 * i].ToString("X2") + d[2 * i + 1].ToString("X2")));
            }
        }

        public static byte[] Sign(CngKey k, byte[] data) { using (var e = new ECDsaCng(k) { HashAlgorithm = CngAlgorithm.Sha256 }) return e.SignData(data); }

        public static bool Verify(byte[] publicBlob, byte[] data, byte[] signature)
        {
            try
            {
                using (var k = CngKey.Import(publicBlob, CngKeyBlobFormat.EccPublicBlob))
                using (var e = new ECDsaCng(k) { HashAlgorithm = CngAlgorithm.Sha256 })
                    return e.VerifyData(data, signature);
            }
            catch (CryptographicException) { return false; }
        }
    }

    /// <summary>
    /// Which creators this PC has seen (added 2026-12-22): %LOCALAPPDATA%\PSUPrivateServer\creators.json, one row a key fingerprint with the name
    /// and XUID it came with, when it was first and last seen, and whether the player blocked it. A pack is Mine (this PC's own key), Known (the
    /// same key as before for that name), New (a name not seen yet), NameClash (a name seen before with another key: someone may be posing as
    /// them) or Blocked. Trust on first sight, as SSH does: the first key seen for a name is the one that name is held to after.
    /// </summary>
    public static class Trust
    {
        public const string NoProfile = "Make an Xbox 360 profile in Xenia first (and sign in to it once): custom missions are saved and shared under its name.";
        public enum Status { Mine, Known, New, NameClash, Blocked }
        public sealed class Row { public string Fingerprint { get; set; } public string Name { get; set; } public string Xuid { get; set; } public string FirstSeen { get; set; } public string LastSeen { get; set; } public bool Blocked { get; set; } public bool Mine { get; set; } }
        static readonly JavaScriptSerializer js = new JavaScriptSerializer();
        public static string PathOf => Path.Combine(CreatorKey.CheckFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer"), "creators.json");
        /// <summary>Goes up whenever this editor writes the list, for whoever keeps something made from it (Votes, added 2026-12-26).</summary>
        public static int Stamp => stamp;
        static volatile int stamp;

        public static List<Row> Load()
        {
            try { return File.Exists(PathOf) ? js.Deserialize<List<Row>>(File.ReadAllText(PathOf)) ?? new List<Row>() : new List<Row>(); }
            catch { return new List<Row>(); }
        }

        static void Save(List<Row> rows)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf));
            File.WriteAllText(PathOf, js.Serialize(rows), new UTF8Encoding(false));
            stamp++;
        }

        /// <summary>What a pack's creator is to this PC, without writing anything down.</summary>
        public static Status Of(string name, string fingerprint) => Of(Load(), name, fingerprint);

        /// <summary>The same with the list already read, for many at once.</summary>
        public static Status Of(List<Row> rows, string name, string fingerprint)
        {
            var same = rows.FirstOrDefault(r => r.Fingerprint == fingerprint);
            if (same != null && same.Blocked) return Status.Blocked;
            if (same != null && same.Mine) return Status.Mine;
            var named = rows.Where(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Any(r => r.Fingerprint != fingerprint)) return Status.NameClash;
            return same != null ? Status.Known : Status.New;
        }

        /// <summary>Notes a creator (when a pack is made or taken in). A name already held by another key is not handed over.</summary>
        public static void Note(string name, string xuid, string fingerprint, bool mine = false)
        {
            var rows = Load();
            string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            var r = rows.FirstOrDefault(x => x.Fingerprint == fingerprint);
            if (r == null) rows.Add(r = new Row { Fingerprint = fingerprint, Name = name, Xuid = xuid, FirstSeen = now });
            r.LastSeen = now;
            r.Mine |= mine;
            Save(rows);
        }

        public static void Block(string fingerprint, bool blocked = true)
        {
            var rows = Load();
            var r = rows.FirstOrDefault(x => x.Fingerprint == fingerprint);
            if (r == null) rows.Add(r = new Row { Fingerprint = fingerprint, FirstSeen = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") });
            r.Blocked = blocked;
            Save(rows);
        }

        public static string Say(Status s) => s == Status.Mine ? "yours" : s == Status.Known ? "seen before, same key" : s == Status.New ? "new creator"
            : s == Status.NameClash ? "WARNING: another key has used this name before" : "blocked";
    }
}
