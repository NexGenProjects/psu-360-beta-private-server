using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// A mission pack as peers list it (added 2026-12-22): its signed manifest and signature (so whoever passes the listing on can't change
    /// its name or creator), its id (SHA-256 of the manifest), its size, and its chunks' SHA-256s with Root, the SHA-256 of them all.
    /// The size is not taken on trust: it is the header plus the manifest, signature and each entry's packed size.
    /// </summary>
    public sealed class SharedPack
    {
        public const int Chunk = 64 * 1024, MaxChunks = (int)((64L << 20) / Chunk);
        /// <summary>The longest manifest a listing may have: a set of the whole mission list names every mission and map (64 KB until 2026-12-25).</summary>
        const int MaxListing = 512 * 1024;
        public string Id; public byte[] ManifestBytes, Signature; public MissionPack.Manifest Manifest; public long Size;
        public byte[] Hashes, Root;      // known for packs on this PC; for others Root comes from the listing and Hashes from a peer
        public string Path;              // on this PC, else null
        public int Chunks => (int)((Size + Chunk - 1) / Chunk);
        public string ImageSha => Manifest.entries.FirstOrDefault(e => e.name == "map.jpg")?.sha256;
        public string Creator => Manifest.creator.name;
        public string Fingerprint => Manifest.creator.fingerprint;

        string missionId;
        /// <summary>
        /// The mission this pack is a version of (added 2026-12-26): 16 bytes of SHA-256 over its maker's key fingerprint and its name. Votes are
        /// for this, so they stay when the maker shares the mission again.
        /// </summary>
        public string MissionId => missionId ?? (missionId = MissionOf(Fingerprint, Manifest.name));
        public static string MissionOf(string fingerprint, string name) => Sha256(Encoding.UTF8.GetBytes("psu-mission\n" + fingerprint + "\n" + (name ?? "").Trim())).Substring(0, 32);

        static readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 1 << 20 };
        internal static string Sha256(byte[] b, int at = 0, int len = -1) { using (var h = SHA256.Create()) return Dht.Hex(h.ComputeHash(b, at, len < 0 ? b.Length - at : len)); }
        static byte[] Sha256Raw(byte[] b) { using (var h = SHA256.Create()) return h.ComputeHash(b); }

        /// <summary>A listing checked as MissionPack.Open checks a pack's head: the signature, the key's fingerprint, the entries' names and sizes.</summary>
        public static SharedPack Verify(byte[] manifest, byte[] sig)
        {
            if (manifest == null || sig == null || manifest.Length == 0 || manifest.Length > MaxListing || sig.Length == 0 || sig.Length > 1024) throw new InvalidDataException("a listing's manifest is missing or too big");
            var man = js.Deserialize<MissionPack.Manifest>(Encoding.UTF8.GetString(manifest));
            if (man?.format != "psu-mission-pack" || man.creator == null || man.entries == null || man.entries.Count == 0 || man.entries.Count > 256) throw new InvalidDataException("a listing's manifest is damaged");
            byte[] pub;
            try { pub = Convert.FromBase64String(man.creator.key ?? ""); } catch (FormatException) { throw new InvalidDataException("a listing's key is damaged"); }
            if (CreatorKey.Fingerprint(pub) != man.creator.fingerprint) throw new InvalidDataException("a listing's key is not the one its fingerprint names");
            if (!CreatorKey.Verify(pub, manifest, sig)) throw new InvalidDataException("a listing's signature does not match");
            long size = 8 + 4 + 4 + manifest.Length + 4 + sig.Length;
            foreach (var e in man.entries)
            {
                if (!Regex.IsMatch(e.name ?? "", MissionPack.EntryNames)) throw new InvalidDataException("a listing names a file a pack may not hold");
                if (e.size < 0 || e.size > 32L << 20 || e.packed < 0 || e.packed > 32L << 20 || !Regex.IsMatch(e.sha256 ?? "", "^[0-9a-f]{64}$")) throw new InvalidDataException("a listing's file is too big");
                size += e.packed;
            }
            if (size > 64L << 20) throw new InvalidDataException("a listed pack is bigger than a mission pack may be");
            if (string.IsNullOrWhiteSpace(man.name) || man.name.Length > 200 || (man.creator.name ?? "").Length > 32) throw new InvalidDataException("a listing's name is damaged");
            return new SharedPack { Id = Sha256(manifest), ManifestBytes = manifest, Signature = sig, Manifest = man, Size = size };
        }

        /// <summary>A pack file on this PC: its head checked (the whole pack was checked by MissionPack.Open before it was kept) and its chunks hashed.</summary>
        public static SharedPack Read(string path)
        {
            byte[] all = File.ReadAllBytes(path);
            if (all.Length < 24 || Encoding.ASCII.GetString(all, 0, 8) != "PSUMPACK") throw new InvalidDataException("not a mission pack");
            int ml = BitConverter.ToInt32(all, 12);
            if (ml <= 0 || ml > MaxListing || 16 + ml + 4 > all.Length) throw new InvalidDataException("damaged");
            int sl = BitConverter.ToInt32(all, 16 + ml);
            if (sl <= 0 || sl > 1024 || 20 + ml + sl > all.Length) throw new InvalidDataException("damaged");
            var p = Verify(all.Skip(16).Take(ml).ToArray(), all.Skip(20 + ml).Take(sl).ToArray());
            if (p.Size != all.Length) throw new InvalidDataException("not the size its manifest says");
            p.Path = path;
            p.Hashes = HashChunks(all);
            p.Root = Sha256Raw(p.Hashes);
            return p;
        }

        public static byte[] HashChunks(byte[] all)
        {
            var o = new byte[32 * ((all.Length + Chunk - 1) / Chunk)];
            using (var h = SHA256.Create())
                for (int i = 0, at = 0; at < all.Length; i++, at += Chunk)
                    Buffer.BlockCopy(h.ComputeHash(all, at, Math.Min(Chunk, all.Length - at)), 0, o, 32 * i, 32);
            return o;
        }

        public static bool RootMatches(byte[] hashes, byte[] root) => hashes != null && root != null && Sha256Raw(hashes).SequenceEqual(root);

        /// <summary>One entry's bytes read straight from a pack file on this PC (for its map image), checked against its manifest hash.</summary>
        public byte[] ReadEntry(string name)
        {
            if (Path == null) return null;
            long at = 20 + ManifestBytes.Length + Signature.Length;
            foreach (var e in Manifest.entries)
            {
                if (e.name == name)
                {
                    var packed = new byte[e.packed];
                    using (var f = File.OpenRead(Path)) { f.Position = at; if (f.Read(packed, 0, packed.Length) != packed.Length) return null; }
                    using (var d = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress))
                    {
                        var o = new byte[e.size];
                        int got = 0, n;
                        while (got < o.Length && (n = d.Read(o, got, o.Length - got)) > 0) got += n;
                        return got == e.size && Sha256(o) == e.sha256 ? o : null;
                    }
                }
                at += e.packed;
            }
            return null;
        }
    }

    /// <summary>The player's sharing choices (added 2026-12-22), %LOCALAPPDATA%\PSUPrivateServer\mission-sharing.json.</summary>
    public sealed class ShareSettings
    {
        /// <summary>On once Mission Explorer Online was opened: the peer service then starts with the Level Editor.</summary>
        public bool Enabled { get; set; }
        /// <summary>Internet too (BitTorrent's DHT, and the router asked to open the port): off until the player ticks it, as it makes this PC's IP address and port visible.</summary>
        public bool Internet { get; set; }
        public int CapMB { get; set; } = 512;
        /// <summary>Stars and downloads (added 2026-12-26). Asked: the player has seen what a rating carries (RatingAsk); before that nothing is signed.</summary>
        public bool RatingsAsked { get; set; }
        public bool CountMe { get; set; } = true;
        public bool ShowName { get; set; }
        /// <summary>The list's order: rated, got or new; and whether only missions the player hasn't got are shown.</summary>
        public string Order { get; set; } = "rated";
        public bool OnlyNew { get; set; }
        /// <summary>Missions (SharedPack.MissionId) the player was reminded once to rate.</summary>
        public List<string> Reminded { get; set; } = new List<string>();
        static readonly JavaScriptSerializer js = new JavaScriptSerializer();
        public static string PathOf => System.IO.Path.Combine(CreatorKey.CheckFolder ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer"), "mission-sharing.json");
        public static ShareSettings Load()
        {
            try { if (File.Exists(PathOf)) return js.Deserialize<ShareSettings>(File.ReadAllText(PathOf)) ?? new ShareSettings(); } catch { }
            return new ShareSettings();
        }
        public void Save()
        {
            try { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathOf)); File.WriteAllText(PathOf, js.Serialize(this), new UTF8Encoding(false)); } catch { }
        }
    }

    /// <summary>
    /// The packs this PC shares (added 2026-12-22): every pack in %LOCALAPPDATA%\PSUPrivateServer\shared-missions, named &lt;id&gt;.psumission,
    /// made here (Share my mission) or downloaded; their map images are kept in images\&lt;sha256&gt;.jpg. A blocked creator's packs are not
    /// shared. The cap (ShareSettings.CapMB) stops downloads that would go over it.
    /// </summary>
    public sealed class ShareLibrary
    {
        public static string DefaultFolder => System.IO.Path.Combine(CreatorKey.CheckFolder ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer"), "shared-missions");
        public readonly string Folder;
        readonly Dictionary<string, SharedPack> packs = new Dictionary<string, SharedPack>();
        public long CapBytes = 512L << 20;
        public List<string> Problems = new List<string>();

        public ShareLibrary(string folder = null)
        {
            Folder = folder ?? DefaultFolder;
            Directory.CreateDirectory(Folder);
            Directory.CreateDirectory(System.IO.Path.Combine(Folder, "images"));
            Rescan();
        }

        public void Rescan()
        {
            var found = new Dictionary<string, SharedPack>();
            Problems.Clear();
            foreach (var f in Directory.GetFiles(Folder, "*.psumission"))
            {
                try
                {
                    lock (packs)
                    {
                        var had = packs.Values.FirstOrDefault(p => string.Equals(p.Path, f, StringComparison.OrdinalIgnoreCase));
                        if (had != null && new FileInfo(f).Length == had.Size) { found[had.Id] = had; continue; }
                    }
                    var p = SharedPack.Read(f);
                    found[p.Id] = p;
                }
                catch (Exception e) { Problems.Add(System.IO.Path.GetFileName(f) + ": " + e.Message); }
            }
            lock (packs) { packs.Clear(); foreach (var kv in found) packs[kv.Key] = kv.Value; }
        }

        public List<SharedPack> All { get { lock (packs) return packs.Values.ToList(); } }
        public SharedPack Get(string id) { lock (packs) return packs.TryGetValue(id ?? "", out var p) ? p : null; }
        public long TotalBytes { get { lock (packs) return packs.Values.Sum(p => p.Size); } }

        /// <summary>The packs offered to peers: all but blocked creators'.</summary>
        public List<SharedPack> Offered() { var t = Trust.Load(); return All.Where(p => Trust.Of(t, p.Creator, p.Fingerprint) != Trust.Status.Blocked).ToList(); }

        /// <summary>Keeps a pack that MissionPack.Open has checked (moved in from tmp); its id must be the one asked for.</summary>
        public SharedPack Add(string checkedFile, string id = null)
        {
            var p = SharedPack.Read(checkedFile);
            if (id != null && p.Id != id) throw new InvalidDataException("the pack received is not the one asked for");
            string to = System.IO.Path.Combine(Folder, p.Id + ".psumission");
            if (!string.Equals(System.IO.Path.GetFullPath(checkedFile), System.IO.Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(to)) File.Delete(checkedFile); else File.Move(checkedFile, to);
            }
            p.Path = to;
            lock (packs) packs[p.Id] = p;
            Image(p);
            return p;
        }

        public bool Remove(string id)
        {
            var p = Get(id);
            if (p == null) return false;
            try { File.Delete(p.Path); } catch { return false; }
            lock (packs) packs.Remove(id);
            return true;
        }

        string ImagePath(string sha) => System.IO.Path.Combine(Folder, "images", sha + ".jpg");

        /// <summary>A pack's map image: from the cache, else read out of the pack on this PC and cached. Null when there is none yet.</summary>
        public byte[] Image(SharedPack p)
        {
            string sha = p?.ImageSha;
            if (sha == null) return null;
            string f = ImagePath(sha);
            try
            {
                if (File.Exists(f)) { var b = File.ReadAllBytes(f); if (SharedPack.Sha256(b) == sha) return b; }
                var local = Get(p.Id);
                var img = local?.ReadEntry("map.jpg");
                if (img != null) File.WriteAllBytes(f, img);
                return img;
            }
            catch { return null; }
        }

        /// <summary>Keeps a map image a peer sent, when its SHA-256 is the one the signed manifest names.</summary>
        public bool KeepImage(SharedPack p, byte[] img)
        {
            if (img == null || img.Length > 128 * 1024 || p.ImageSha == null || SharedPack.Sha256(img) != p.ImageSha) return false;
            try { File.WriteAllBytes(ImagePath(p.ImageSha), img); } catch { }
            return true;
        }

        public bool HasImage(SharedPack p) => p.ImageSha != null && File.Exists(ImagePath(p.ImageSha));

        public byte[] ReadChunk(string id, int index)
        {
            var p = Get(id);
            if (p == null || index < 0 || index >= p.Chunks) return null;
            using (var f = new FileStream(p.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long at = (long)index * SharedPack.Chunk;
                var b = new byte[Math.Min(SharedPack.Chunk, p.Size - at)];
                f.Position = at;
                int got = 0, n;
                while (got < b.Length && (n = f.Read(b, got, b.Length - got)) > 0) got += n;
                return got == b.Length ? b : null;
            }
        }
    }
}
