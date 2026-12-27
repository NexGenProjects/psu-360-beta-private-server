using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// The Xbox 360 profiles Xenia keeps, and the one it signs in (added 2026-12-22: mission sharing, 'It will also list creator name that is
    /// taken from the xbox 360 profile name ... If the person making the map and attempting to save the map without a xbox 360 profile made it
    /// will make it where it will not allow them'). A profile is content\&lt;XUID&gt;\FFFE07D1\00010000\&lt;XUID&gt;\Account in the game folder: 0x194
    /// bytes, the console's own scrambling (XeKeysUnObfuscate with the retail key, as Xenia writes it): +0 a 16-byte HMAC-SHA1 check, then RC4
    /// with the key HMAC-SHA1(retail key, check)[0..16]. Unscrambled: +0 8 bytes confounder, +8 u32 flags, +0xC u32 Live flags, +0x10 the
    /// gamertag (16 UTF-16BE characters). The profile Xenia loads is xenia-canary-netplay.config.toml's logged_profile_slot_0_xuid.
    /// The retail key is public (Xenia has it), so a profile proves nothing on its own: CreatorKey signs what a profile shares.
    /// </summary>
    public sealed class XeniaProfile
    {
        static readonly byte[] RetailKey = { 0xE1, 0xBC, 0x15, 0x9C, 0x73, 0xB1, 0xEA, 0xE9, 0xAB, 0x31, 0x70, 0xF3, 0xAD, 0x47, 0xEB, 0xF3 };
        public string Xuid { get; private set; }
        public string Gamertag { get; private set; }
        public string Folder { get; private set; }
        public override string ToString() => Gamertag + " (" + Xuid + ")";

        /// <summary>A made-up profile, for checks only (added 2026-12-26).</summary>
        internal static XeniaProfile ForCheck(string name, string xuid) => CreatorKey.CheckFolder != null ? new XeniaProfile { Gamertag = name, Xuid = xuid } : throw new InvalidOperationException("only with PSU_SHARE_CHECK");

        /// <summary>The game folder (the one holding content\ and Xenia) above a DATA folder, or the folder itself.</summary>
        public static string GameRoot(string dataOrRoot)
        {
            for (var d = string.IsNullOrEmpty(dataOrRoot) ? null : new DirectoryInfo(dataOrRoot); d != null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "content")) && (File.Exists(Path.Combine(d.FullName, "xenia_canary_netplay.exe")) || File.Exists(Path.Combine(d.FullName, "xenia-canary-netplay.config.toml"))))
                    return d.FullName;
            return null;
        }

        /// <summary>Every profile in the game folder's content\ that reads back.</summary>
        public static List<XeniaProfile> All(string root)
        {
            var list = new List<XeniaProfile>();
            if (root == null || !Directory.Exists(Path.Combine(root, "content"))) return list;
            foreach (var dir in Directory.GetDirectories(Path.Combine(root, "content")))
            {
                string xuid = Path.GetFileName(dir);
                if (!Regex.IsMatch(xuid, "^[0-9A-Fa-f]{16}$") || xuid.Trim('0').Length == 0) continue;
                string account = Path.Combine(dir, "FFFE07D1", "00010000", xuid, "Account");
                if (!File.Exists(account)) continue;
                string tag = ReadGamertag(File.ReadAllBytes(account));
                if (!string.IsNullOrWhiteSpace(tag)) list.Add(new XeniaProfile { Xuid = xuid.ToUpperInvariant(), Gamertag = tag, Folder = Path.GetDirectoryName(account) });
            }
            return list;
        }

        /// <summary>The profile Xenia signs in (slot 0), else the only one there is; null when there is none: the editor then makes no mission packs.</summary>
        public static XeniaProfile Current(string root)
        {
            var all = All(root);
            string cfg = root == null ? null : Path.Combine(root, "xenia-canary-netplay.config.toml");
            if (cfg != null && File.Exists(cfg))
            {
                var m = Regex.Match(File.ReadAllText(cfg), "logged_profile_slot_0_xuid\\s*=\\s*\"([0-9A-Fa-f]{16})\"");
                if (m.Success)
                {
                    var p = all.FirstOrDefault(x => x.Xuid.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
                    if (p != null) return p;
                }
            }
            return all.Count == 1 ? all[0] : null;
        }

        /// <summary>The gamertag of an Account file, or null when its check does not match (not a profile, or damaged).</summary>
        public static string ReadGamertag(byte[] account)
        {
            if (account == null || account.Length < 16 + 0x30) return null;
            byte[] check = account.Take(16).ToArray(), plain;
            using (var h = new HMACSHA1(RetailKey))
            {
                byte[] rc4Key = h.ComputeHash(check).Take(16).ToArray();
                plain = Rc4(rc4Key, account.Skip(16).ToArray());
            }
            using (var h = new HMACSHA1(RetailKey))
                if (!h.ComputeHash(plain).Take(16).SequenceEqual(check)) return null;
            string tag = Encoding.BigEndianUnicode.GetString(plain, 0x10, 32);
            int end = tag.IndexOf('\0');
            return (end >= 0 ? tag.Substring(0, end) : tag).Trim();
        }

        static byte[] Rc4(byte[] key, byte[] data)
        {
            var s = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
            for (int i = 0, j = 0; i < 256; i++) { j = (j + s[i] + key[i % key.Length]) & 255; var t = s[i]; s[i] = s[j]; s[j] = t; }
            var o = new byte[data.Length];
            for (int n = 0, i = 0, j = 0; n < data.Length; n++)
            {
                i = (i + 1) & 255; j = (j + s[i]) & 255;
                var t = s[i]; s[i] = s[j]; s[j] = t;
                o[n] = (byte)(data[n] ^ s[(s[i] + s[j]) & 255]);
            }
            return o;
        }
    }
}
