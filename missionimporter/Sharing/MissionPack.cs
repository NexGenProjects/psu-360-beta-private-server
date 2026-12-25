using System;
using NpcViewer;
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
    /// A mission to share: the .psumission file as a signed, compressed pack (added 2026-12-22: 'players can upload there creations including
    /// the model creation', 'so that way custom model missions don't take up a lot of space', 'a kind of custom map image of the mission',
    /// 'list creator name that is taken from the xbox 360 profile name to verify who signed it'). Still a .psumission file; MissionFile.Import
    /// tells the two apart by the first 8 bytes. Layout:
    ///   "PSUMPACK", u16 version (2), u16 0, u32 manifest length, the manifest (UTF-8 JSON), u32 signature length, the signature (ECDSA P-256 over
    ///   the manifest bytes, CreatorKey), then each entry's bytes, deflated, in the manifest's order.
    /// The manifest: format, version, created, tool, name, location, ranks, blocks, maps (as the mission file's: the game's own maps are never
    /// in a pack), creator {name, xuid, key (EccPublicBlob, base64), fingerprint} and entries [{name, sha256, size, packed}]: mission.json (the
    /// .psumission JSON, each imported model's Package as models/&lt;sha256&gt;.&lt;ext&gt;), map.jpg (the map image, MapImage) and each converted
    /// model package once (the low-poly game files; never the .obj/.fbx/.3ds it came from). The signature covers the manifest, the manifest
    /// every entry's SHA-256: change one byte anywhere and it no longer verifies. Not encrypted: every Level Editor must open every pack, so a key
    /// would have to ship with the editor; the signature is what lets players trust a pack. Its id (the SHA-256 of the manifest) names it when
    /// it is shared. Opening a pack checks its sizes before reading (64 MB a pack, 32 MB an entry, 256 entries), its names, every hash and the
    /// signature, and never runs anything in it.
    /// </summary>
    public static class MissionPack
    {
        public const int Version = 2, SetVersion = 3;      // 3: many missions in one pack (MissionSet)
        /// <summary>The files a pack may hold, and no other: the mission or a set's parts, the picture, the models.</summary>
        public const string EntryNames = @"^(mission\.json|missions/[1-9][0-9]{0,2}\.json|map\.jpg|models/[0-9a-f]{64}\.[a-z0-9]{1,8})$";
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("PSUMPACK");
        const long MaxPack = 64L << 20, MaxEntry = 32L << 20, MaxManifest = 1 << 20, MaxAll = 512L << 20;
        const int MaxEntries = 256, MaxSetMaps = 3000;
        static readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public sealed class Creator { public string name { get; set; } public string xuid { get; set; } public string key { get; set; } public string fingerprint { get; set; } }
        public sealed class Entry { public string name { get; set; } public string sha256 { get; set; } public long size { get; set; } public long packed { get; set; } }
        public sealed class Manifest
        {
            public string format { get; set; } = "psu-mission-pack";
            public int version { get; set; } = Version;
            public string created { get; set; }
            public string tool { get; set; }
            public string name { get; set; }
            public string location { get; set; }
            public string maxRank { get; set; }
            public int blocks { get; set; }
            public List<MissionFile.MapRef> maps { get; set; } = new List<MissionFile.MapRef>();
            /// <summary>What it uses that isn't in the pack (Needs.cs, added 2026-12-24): enemies by their id, music by its file.</summary>
            public List<string> enemies { get; set; } = new List<string>();
            public List<string> music { get; set; } = new List<string>();
            /// <summary>A set only (MissionSet): the names of the missions in it; null for a single mission.</summary>
            public List<string> missions { get; set; }
            public Creator creator { get; set; }
            public List<Entry> entries { get; set; } = new List<Entry>();
        }

        /// <summary>A pack read and checked: its manifest, its id, its creator's standing on this PC and its entries' bytes.</summary>
        public sealed class Opened
        {
            public Manifest Manifest; public string Id; public Trust.Status Status; public Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
            public byte[] Image => Files.TryGetValue("map.jpg", out var b) ? b : null;
        }

        public static bool IsPack(string path)
        {
            try { using (var f = File.OpenRead(path)) { var b = new byte[8]; return f.Read(b, 0, 8) == 8 && b.SequenceEqual(Magic); } }
            catch { return false; }
        }

        static string Sha256(byte[] b) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }

        static byte[] Deflate(byte[] b)
        {
            using (var o = new MemoryStream())
            {
                using (var d = new DeflateStream(o, CompressionLevel.Optimal, true)) d.Write(b, 0, b.Length);
                return o.ToArray();
            }
        }

        static byte[] Inflate(byte[] b, long size)
        {
            using (var d = new DeflateStream(new MemoryStream(b), CompressionMode.Decompress))
            {
                var o = new byte[size];
                int at = 0, n;
                while (at < o.Length && (n = d.Read(o, at, o.Length - at)) > 0) at += n;
                if (at != size || d.ReadByte() != -1) throw new InvalidDataException("an entry is not the size its manifest says");
                return o;
            }
        }

        /// <summary>
        /// Writes a mission as a pack, signed by the profile Xenia signs in (none: refused, Trust.NoProfile). image: the map image's JPEG bytes
        /// (MapImage.Make, or one the player picked, MapImage.FromPicture). Every imported model must be converted (Convert to low poly) first.
        /// </summary>
        public static string Write(Mission m, string path, string data, Dictionary<string, PspMaps.Installed> psp, string tool, byte[] image, XeniaProfile profile)
        {
            if (profile == null) throw new InvalidOperationException(Trust.NoProfile);
            var models = new Dictionary<string, (string InPack, byte[] Bytes)>(StringComparer.OrdinalIgnoreCase);
            var c = ContentOf(m, data, psp, tool, models);
            var files = new List<(string Name, byte[] Bytes)> { ("mission.json", new UTF8Encoding(false).GetBytes(js.Serialize(c))) };
            if (image != null) files.Add(("map.jpg", image));
            foreach (var x in models.Values.GroupBy(x => x.InPack)) files.Add((x.Key, x.First().Bytes));
            var man = new Manifest { tool = tool, name = m.Name, location = m.Location, maxRank = m.MaxRank, blocks = m.Blocks.Count, maps = c.maps };
            Needs.Note(m, man);
            return Sign(man, files, path, profile);
        }

        /// <summary>The mission file as Export writes it, each model's package path made relative to the pack; models: the packages met so far.</summary>
        internal static MissionFile.Content ContentOf(Mission m, string data, Dictionary<string, PspMaps.Installed> psp, string tool, Dictionary<string, (string InPack, byte[] Bytes)> models)
        {
            string tmp = Path.GetTempFileName();
            try
            {
                MissionFile.Export(m, tmp, data, psp, tool);
                var c = js.Deserialize<MissionFile.Content>(File.ReadAllText(tmp));
                foreach (var s in c.mission.Models ?? new List<ModelSpot>())
                {
                    if (string.IsNullOrEmpty(s.Package) || !File.Exists(s.Package))
                        throw new InvalidOperationException("The model " + s.Id + " isn't converted yet: use Convert to low poly first (a pack carries the game's low-poly files, not the model it came from).");
                    if (!models.TryGetValue(s.Package, out var had))
                    {
                        byte[] b = File.ReadAllBytes(s.Package);
                        models[s.Package] = had = ("models/" + Sha256(b) + Path.GetExtension(s.Package).ToLowerInvariant(), b);
                    }
                    s.Package = had.InPack;
                    s.Source = Path.GetFileName(s.Source ?? "");      // where it was on the maker's PC is not shared
                }
                return c;
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        /// <summary>Writes the pack: the manifest completed with its time, creator and entries, signed, then the entries. Returns its id.</summary>
        internal static string Sign(Manifest man, List<(string Name, byte[] Bytes)> files, string path, XeniaProfile profile)
        {
            var k = CreatorKey.For(profile);
            byte[] pub = CreatorKey.PublicBlob(k);
            man.created = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            man.creator = new Creator { name = profile.Gamertag, xuid = profile.Xuid, key = Convert.ToBase64String(pub), fingerprint = CreatorKey.Fingerprint(pub) };
            var packed = files.Select(f => Deflate(f.Bytes)).ToList();
            for (int i = 0; i < files.Count; i++)
                man.entries.Add(new Entry { name = files[i].Name, sha256 = Sha256(files[i].Bytes), size = files[i].Bytes.Length, packed = packed[i].Length });
            byte[] mb = new UTF8Encoding(false).GetBytes(js.Serialize(man));
            byte[] sig = CreatorKey.Sign(k, mb);
            using (var o = new BinaryWriter(File.Create(path)))
            {
                o.Write(Magic); o.Write((ushort)man.version); o.Write((ushort)0);
                o.Write(mb.Length); o.Write(mb); o.Write(sig.Length); o.Write(sig);
                foreach (var p in packed) o.Write(p);
            }
            Trust.Note(profile.Gamertag, profile.Xuid, man.creator.fingerprint, mine: true);
            return Sha256(mb);
        }

        /// <summary>Reads and checks a pack; throws, in plain words, when it is not whole, not signed by the key it names, or too big.</summary>
        public static Opened Open(string path)
        {
            var fi = new FileInfo(path);
            if (fi.Length > MaxPack) throw new InvalidDataException("this pack is bigger than a mission pack may be (64 MB)");
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                if (!r.ReadBytes(8).SequenceEqual(Magic)) throw new InvalidDataException("this isn't a mission pack");
                int ver = r.ReadUInt16(); r.ReadUInt16();
                if (ver > SetVersion) throw new InvalidDataException("this pack was made by a newer Level Editor");
                int ml = r.ReadInt32();
                if (ml <= 0 || ml > MaxManifest) throw new InvalidDataException("this pack's manifest is damaged");
                byte[] mb = r.ReadBytes(ml);
                int sl = r.ReadInt32();
                if (sl <= 0 || sl > 1024) throw new InvalidDataException("this pack's signature is damaged");
                byte[] sig = r.ReadBytes(sl);
                var man = js.Deserialize<Manifest>(Encoding.UTF8.GetString(mb));
                if (man?.format != "psu-mission-pack" || man.creator == null || man.entries == null) throw new InvalidDataException("this pack's manifest is damaged");
                byte[] pub = Convert.FromBase64String(man.creator.key ?? "");
                if (CreatorKey.Fingerprint(pub) != man.creator.fingerprint) throw new InvalidDataException("this pack's key is not the one its fingerprint names");
                if (!CreatorKey.Verify(pub, mb, sig)) throw new InvalidDataException("this pack's signature does not match: it was changed after " + man.creator.name + " signed it");
                if ((man.enemies?.Count ?? 0) > 1000 || (man.music?.Count ?? 0) > 200 || (man.maps?.Count ?? 0) > (MissionSet.Is(man) ? MaxSetMaps : 500) || (man.missions?.Count ?? 0) > MaxSetMaps) throw new InvalidDataException("this pack's manifest is damaged");
                if (man.entries.Count > MaxEntries) throw new InvalidDataException("this pack has too many files");
                var o = new Opened { Manifest = man, Id = Sha256(mb), Status = Trust.Of(man.creator.name, man.creator.fingerprint) };
                long all = 0;
                foreach (var e in man.entries)
                {
                    if ((all += Math.Max(0, e.size)) > MaxAll) throw new InvalidDataException("this pack is too big when it is unpacked");
                    if (!Regex.IsMatch(e.name ?? "", EntryNames)) throw new InvalidDataException("this pack holds a file it may not: " + e.name);
                    if (e.size < 0 || e.size > MaxEntry || e.packed < 0 || e.packed > MaxEntry) throw new InvalidDataException("a file in this pack is too big: " + e.name);
                    byte[] b = Inflate(r.ReadBytes((int)e.packed), e.size);
                    if (Sha256(b) != e.sha256) throw new InvalidDataException("a file in this pack was changed: " + e.name);
                    o.Files[e.name] = b;
                }
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("this pack has bytes its manifest does not name");
                if (MissionSet.Is(man) ? !o.Files.ContainsKey("missions/1.json") : !o.Files.ContainsKey("mission.json")) throw new InvalidDataException("this pack has no mission in it");
                return o;
            }
        }

        /// <summary>Where shared models are kept on this PC, one file each by its SHA-256 (so a model many missions use is kept once).</summary>
        public static string ModelFolder => Environment.GetEnvironmentVariable("PSU_SHARE_CHECK") is string c && c.Length > 0 ? Path.Combine(c, "shared-models") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "shared-models");

        /// <summary>A pack's mission, read as MissionFile.Import reads a mission file; its models go to ModelFolder. A blocked creator's is refused.
        /// lookOnly: to be seen, not kept (MapOverview): no model is written and the creator isn't noted (added 2026-12-24).</summary>
        public static Mission ImportMission(string path, string data, Dictionary<string, PspMaps.Installed> psp, out List<string> notes, bool lookOnly = false)
        {
            var o = Open(path);
            if (o.Status == Trust.Status.Blocked) throw new InvalidOperationException("you blocked this pack's creator (" + o.Manifest.creator.name + ")");
            if (MissionSet.Is(o.Manifest)) throw new InvalidOperationException("this pack holds " + o.Manifest.missions.Count + " missions: use Get & set up in Mission Explorer Online");
            KeepModels(o, lookOnly);
            var c = js.Deserialize<MissionFile.Content>(Encoding.UTF8.GetString(o.Files["mission.json"]));
            PlaceModels(c);
            string tmp = Path.GetTempFileName();
            try
            {
                File.WriteAllText(tmp, js.Serialize(c), new UTF8Encoding(false));
                var m = MissionFile.Import(tmp, data, psp, out notes);
                notes.Insert(0, "Made by " + o.Manifest.creator.name + " (key " + o.Manifest.creator.fingerprint + "): " + Trust.Say(o.Status) + ".");
                if (!lookOnly) Trust.Note(o.Manifest.creator.name, o.Manifest.creator.xuid, o.Manifest.creator.fingerprint);
                return m;
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        internal static void KeepModels(Opened o, bool lookOnly)
        {
            if (lookOnly) return;
            Directory.CreateDirectory(ModelFolder);
            foreach (var kv in o.Files.Where(f => f.Key.StartsWith("models/")))
            {
                string to = Path.Combine(ModelFolder, kv.Key.Substring(7));
                if (!File.Exists(to)) File.WriteAllBytes(to, kv.Value);
            }
        }

        internal static void PlaceModels(MissionFile.Content c)
        {
            foreach (var s in c.mission?.Models ?? new List<ModelSpot>())
                if (!string.IsNullOrEmpty(s.Package) && s.Package.StartsWith("models/")) s.Package = Path.Combine(ModelFolder, s.Package.Substring(7));
        }
    }
}
