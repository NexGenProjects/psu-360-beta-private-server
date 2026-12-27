using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace NpcViewer
{
    /// <summary>
    /// The DLC Importer (added 2026-11-14): reads another Phantasy Star game's files and writes them, in the 360 beta's package form, into a folder
    /// of their own under the game's DATA (DATA/DLC-PSP for Phantasy Star Portable). It writes nowhere else, so the game's own data is never
    /// overwritten. What it reads and does is sheets/dlc_import.json (built in): sources, one row a game; formats, one row a kind of file.
    ///
    /// Phantasy Star Portable's file.fpb is a row of groups on 0x800-byte sectors:
    ///   AFS group : "AFS\0", count, count x (offset, size), (name table offset, size); the files; the name table (0x30 a file: name[32], 6 x u16 date, u32 size)
    ///   AF50 group: AF 50, u16 count, u32 check, count x u16 start sector from the group (wrapping at 0x10000); the files; the name table after the last file
    ///   Between groups: files no table names (the PSP keeps that list encrypted at the start of file.fpb), named from what is inside, under _unlisted.
    /// Packages: the PSP's NMLL/TMLL (little-endian, Blowfish on little-endian words, PRS) become the 360's NMLB/TMLB (big-endian numbers, Blowfish on
    /// big-endian words with the package's own key, body uncompressed: 113 of the beta's own 508 are). Each is read back with the viewers' reader and
    /// must give the same names and contents. The files inside are kept as they are (the formats rows say which the 360 can use as they are).
    ///
    /// usage: "DLC Importer.exe" [source id, psp by default] [game content folder: the one holding DATA and "DLC Importer"] [--only text] [--dry] [--maps: only put the imported maps in the game's map folders]
    /// With no folder it looks for the content folder beside the game (the exe sits in the game folder's dev).
    /// </summary>
    static partial class Program
    {
        const int Sec = 0x800;
        static int A(int x) => (x + Sec - 1) & ~(Sec - 1);
        static long A(long x) => (x + Sec - 1) & ~(long)(Sec - 1);

        static int Main(string[] args)
        {
            try { return Run(args); }
            catch (Exception e) { Console.WriteLine("stopped: " + e.Message); Pause(args); return 1; }
        }

        static void Pause(string[] args) { if (args.Length == 0 && !Console.IsInputRedirected) { Console.WriteLine("Press Enter to close."); Console.ReadLine(); } }

        static Dictionary<string, object> Sheet()
        {
            using (var s = typeof(Program).Assembly.GetManifestResourceStream("dlc_import.json"))
            using (var r = new StreamReader(s, Encoding.UTF8))
                return (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(r.ReadToEnd());
        }

        static Dictionary<string, object> beta_mechanics;
        static int Run(string[] args)
        {
            var sheet = Sheet();
            var sources = ((object[])sheet["sources"]).Cast<Dictionary<string, object>>().ToList();
            var pos = args.Where(a => !a.StartsWith("--")).ToList();
            string only = null;
            int oi = Array.IndexOf(args, "--only");
            if (oi >= 0 && oi + 1 < args.Length) { only = args[oi + 1]; pos.Remove(only); }
            foreach (var k in new[] { "--folder", "--keep" }) { int i = Array.IndexOf(args, k); if (i >= 0 && i + 1 < args.Length) pos.Remove(args[i + 1]); }      // MapEffects.cs
            bool dry = args.Contains("--dry");
            if (pos.Count > 0 && pos[0] == "list")
            {
                foreach (var s in sources) Console.WriteLine("{0,-14} {1,-52} {2,-8} -> DATA/{3}", s["id"], s["name"], s["status"], s["out"]);
                return 0;
            }
            string id = pos.Count > 0 ? pos[0] : "psp";
            var src = sources.FirstOrDefault(s => (string)s["id"] == id) ?? throw new Exception("no source " + id + " in the importer's sheet");
            if ((string)src["status"] != "imports") throw new Exception(src["name"] + " is not imported yet (its row says \"" + src["status"] + "\")");
            string game = pos.Count > 1 ? pos[1] : FindContent();
            string data = Path.Combine(game, "DATA");
            if (args.Contains("--roll"))            // only PSPI's roll into the game's common motion packs and its patch file (Roll.cs, added 2026-12-19)
            {
                var packsBefore = AfterRoll.Hashes(data);      // added 2026-12-22: the imports the roll wiped put back (AfterRoll.cs)
                var rolled = Roll.Install(game, dry);
                foreach (var kv in AfterRoll.Run(game, packsBefore, dry, args)) rolled[kv.Key] = kv.Value;
                Console.WriteLine(new JavaScriptSerializer().Serialize(rolled));
                Pause(args);
                return 0;
            }
            if (args.Contains("--map-merges"))      // only the map merges (MapMerge.cs: Clad 6's doors), added 2026-12-20
            {
                var merges = sheet.TryGetValue("map_merges", out var mmo) ? (object[])mmo : null;      // --only <id>: one of them; --undo: the room copies taken away (2026-12-25)
                Console.WriteLine(new JavaScriptSerializer().Serialize(args.Contains("--undo") ? Roll.UndoMerges(game, merges, only, dry) : Roll.MergeMaps(game, merges, dry, only)));
                Pause(args);
                return 0;
            }
            if (args.Contains("--map-objects"))     // only the PSP maps' own objects into them (MapObjects.cs), added 2026-12-25
            {
                Console.WriteLine(new JavaScriptSerializer().Serialize(sheet.TryGetValue("map_objects", out var moo) ? MapObjects.Run(data, (Dictionary<string, object>)moo, dry, (string)src["out"]) : null));
                Pause(args);
                return 0;
            }
            if (args.Contains("--effects"))         // only the PSP maps' particle files, turned in the finished maps (MapEffects.cs), added 2026-12-25
            {
                string After(string k) { int i = Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
                var where = After("--folder") is string one ? new[] { one } : new[] { Path.Combine(data, "Scene"), Path.Combine(data, "Scene2"), Path.Combine(data, "Scene3") };
                Console.WriteLine(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(Roll.FixEffects(where, After("--keep"), dry)));
                Pause(args);
                return 0;
            }
            if (args.Contains("--cells"))           // only the picture cells of the PSP maps' particle files (MapCells.cs), added 2026-12-26
            {
                string Of(string k) { int i = Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
                var where = Of("--folder") is string one ? new[] { one } : new[] { Path.Combine(data, "Scene"), Path.Combine(data, "Scene2"), Path.Combine(data, "Scene3") };
                Console.WriteLine(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(args.Contains("--check") ? Roll.CheckCells(where, Of("--list")) : Roll.FixCells(data, where, Of("--keep"), dry, args.Contains("--undo"), Of("--list"))));
                Pause(args);
                return 0;
            }
            if (args.Contains("--cell-list"))       // dev: every particle file of the maps with its picture series and the sizes of the map's own pictures, as lines of JSON (MapCells.cs), added 2026-12-26
            {
                string To(string k) { int i = Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
                Console.WriteLine(Roll.ListCells(To("--folder") is string one ? new[] { one } : new[] { Path.Combine(data, "Scene"), Path.Combine(data, "Scene2"), Path.Combine(data, "Scene3") }, To("--cell-list")));
                return 0;
            }
            if (args.Contains("--records"))         // only the index records of models made before 0.6.431, made whole in the finished maps (MapRecords.cs), added 2026-12-25
            {
                string After(string k) { int i = Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
                var where = After("--folder") is string one ? new[] { one } : new[] { Path.Combine(data, "Scene"), Path.Combine(data, "Scene2"), Path.Combine(data, "Scene3") };
                Console.WriteLine(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(Roll.FixRecords(where, After("--keep"), dry)));
                Pause(args);
                return 0;
            }
            if (args.Contains("--songs"))           // only the songs the game plays from the PSP disc (Songs.cs: Clad 6's), added 2026-12-24
            {
                Console.WriteLine(new JavaScriptSerializer().Serialize(Songs.Run(src, game, sheet.TryGetValue("songs", out var sgo) ? (object[])sgo : null, dry)));
                Pause(args);
                return 0;
            }
            if (args.Contains("--maps"))            // only put the imported PSP maps in the game's map folders again
            {
                Console.WriteLine(new JavaScriptSerializer().Serialize(MapInstall.Run(data, (object[])sheet["map_install"], dry, (string)src["out"], src.TryGetValue("map_numbers", out var mn) ? System.Convert.ToInt32(mn) : 0)));
                Pause(args);
                return 0;
            }
            if (sheet.TryGetValue("texture_pack", out var tpo) && (string)src["id"] == "psp")      // the PSP Texture Fix Patch is Phantasy Star Portable's (2026-12-19: not PSPI's)
            {
                var tp = (Dictionary<string, object>)tpo;
                string from = Path.Combine(game, (string)tp["folder"]), kept = Path.Combine(game, ((string)tp["kept_in"]).Replace('/', Path.DirectorySeparatorChar));
                if (Directory.Exists(from) && !dry) Console.WriteLine("PSP Texture Fix Patch: " + TexturePack.CopyInto(from, kept) + " files copied into " + tp["kept_in"]);
                TexturePack.Load(File.Exists(Path.Combine(kept, (string)tp["index"])) ? kept : from, System.Convert.ToInt32(tp["max_side"]));
                Console.WriteLine(TexturePack.Rows > 0 ? "PSP Texture Fix Patch: " + TexturePack.Rows + " pictures listed" : "PSP Texture Fix Patch: not found, the PSP's own pictures are used");
            }
            if (args.Contains("--xxtest"))
            {
                var tb = System.Text.Encoding.ASCII.GetBytes("The quick brown fox jumps over the lazy dog, twice over: the quick brown fox.");
                foreach (int n in new[] { 0, 3, 7, 16, 31, 32, 40, tb.Length })
                    Console.WriteLine(n + " " + TexturePack.Xxh64(tb, 0, n, 0xBACD7814).ToString("x16") + " " + TexturePack.Xxh32(tb, 0, n, 0xC0108888).ToString("x8"));
                return 0;
            }
            if ((string)src["platform"] == "pc")      // the PC version's maps, converted to the 360's (Pc.cs, added 2026-12-22)
            {
                beta_mechanics = sheet.TryGetValue("beta_mechanics", out var pbm) ? (Dictionary<string, object>)pbm : null;
                if (beta_mechanics != null)
                {
                    Twins.Take = ((object[])beta_mechanics["take"]).Cast<string>().ToArray(); Twins.TakeKinds = ((object[])beta_mechanics["take_kinds"]).Cast<string>().ToArray();
                    Twins.Keep = ((object[])beta_mechanics["keep"]).Cast<string>().ToArray();
                }
                if (sheet.TryGetValue("join_rooms", out var pjr) && pjr is Dictionary<string, object> pj && pj.TryGetValue("on", out var pjon)) JoinRooms = pjon is bool pjb && pjb;
                int ci = Array.IndexOf(args, "--compare-pc");
                if (ci >= 0)
                {
                    int n = ci + 1 < args.Length && int.TryParse(args[ci + 1], out int cn) ? cn : 40;
                    Console.WriteLine(new JavaScriptSerializer().Serialize(ComparePc(src, game, n)));
                    return 0;
                }
                Twins.Load(data);
                if (args.Contains("--pc-effects"))      // the particle files of the PC maps made before 2026-12-26 that lead out of themselves: a list for --cells (MapCells.cs)
                {
                    int at = Array.IndexOf(args, "--list"); string pcIn = ((string)src["input"]).Replace('/', Path.DirectorySeparatorChar);
                    Console.WriteLine(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(Roll.PcEffects(data, Path.IsPathRooted(pcIn) ? pcIn : Path.Combine(game, pcIn), (string)src["out"], PcEffect, args[at + 1])));
                    return 0;
                }
                Console.WriteLine(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(ImportPc(src, game, dry, (object[])sheet["map_install"])));
                Pause(args);
                return 0;
            }
            if ((string)src["platform"] == "xbox360")      // the 360 full game: its maps as they are (Full360.cs, added 2026-12-21)
            {
                var brought = Full360.Run(src, game, dry);
                if (sheet.TryGetValue("map_merges", out var xmm))      // and the copies made of its maps (Your Room's, added 2026-12-25)
                    foreach (var kv in Roll.MergeMaps(game, (object[])xmm, dry, null, (string)src["id"])) brought["merge " + kv.Key] = kv.Value;
                Console.WriteLine(new JavaScriptSerializer().Serialize(brought));
                Pause(args);
                return 0;
            }
            Console.WriteLine("Importing " + src["name"] + " from " + Path.Combine(game, (string)src["input"]));
            beta_mechanics = sheet.TryGetValue("beta_mechanics", out var bmo) ? (Dictionary<string, object>)bmo : null;
            if (sheet.TryGetValue("join_rooms", out var jro) && jro is Dictionary<string, object> jr && jr.TryGetValue("on", out var jon)) JoinRooms = jon is bool jb && jb;
            var summary = ImportPsp(src, game, only, dry, (object[])sheet["formats"]);
            if (only == null && (string)src["platform"] == "psp")      // each PSP-type source's maps into the game's map folders, numbered from its own range (2026-12-19)
                foreach (var kv in MapInstall.Run(data, (object[])sheet["map_install"], dry, (string)src["out"], src.TryGetValue("map_numbers", out var mn) ? System.Convert.ToInt32(mn) : 0)) summary[kv.Key] = kv.Value;
            if (only == null && (string)src["id"] == "pspi")        // and PSPI's roll into the game's common motion packs (Roll.cs, added 2026-12-19)
            {
                var packsBefore = AfterRoll.Hashes(data);      // added 2026-12-22: the imports the roll wiped put back (AfterRoll.cs)
                try { summary["roll"] = Roll.Install(game, dry); } catch (Exception x) { summary["roll"] = "not installed: " + x.Message; }
                try { summary["after roll"] = AfterRoll.Run(game, packsBefore, dry, args); } catch (Exception x) { summary["after roll"] = "not run: " + x.Message; }
            }
            if (only == null && (string)src["id"] == "pspi" && sheet.TryGetValue("map_merges", out var mmr))      // and the map merges (Clad 6's doors, added 2026-12-20)
                foreach (var kv in Roll.MergeMaps(game, (object[])mmr, dry, null, "pspi")) summary["merge " + kv.Key] = kv.Value;
            if (only == null && (string)src["id"] == "pspi" && sheet.TryGetValue("map_objects", out var mor))      // and the maps' own objects into them (added 2026-12-25)
                foreach (var kv in MapObjects.Run(data, (Dictionary<string, object>)mor, dry, (string)src["out"])) summary[kv.Key] = kv.Value;
            if (only == null && sheet.TryGetValue("songs", out var sgr))      // and the songs the game plays from this disc (Clad 6's, added 2026-12-24)
                foreach (var kv in Songs.Run(src, game, (object[])sgr, dry)) summary["song " + kv.Key] = kv.Value;
            if (TexturePack.Rows > 0)
            {
                summary["texture_pack_found"] = TexturePack.Found; summary["texture_pack_not_listed"] = TexturePack.Missed;
                summary["texture_pack_two_rows"] = TexturePack.Ambiguous; summary["texture_pack_unreadable"] = TexturePack.Failed;
                summary["texture_pack_pictures_used"] = TexturePack.Used.Count;
                summary["texture_pack_difference"] = TexturePack.DiffBuckets;
                summary["texture_pack_far"] = TexturePack.FarOnes.Keys.OrderBy(k => k).Take(40).ToArray();
                summary["texture_pack_used_by_folder"] = TexturePack.Used.Keys.GroupBy(k => k.Contains('/') ? k.Substring(0, k.IndexOf('/', k.IndexOf('/') + 1) > 0 ? k.IndexOf('/', k.IndexOf('/') + 1) : k.IndexOf('/')) : k).OrderBy(g => g.Key).Select(g => g.Key + " " + g.Count()).ToArray();
                summary["texture_pack_unreadable_files"] = TexturePack.Bad.Select(kv => kv.Key + ": " + kv.Value).ToArray();
                summary["texture_pack_clut_xor"] = TexturePack.ClutXor.OrderByDescending(kv => kv.Value).Take(6).Select(kv => kv.Key.ToString("x8") + " x" + kv.Value).ToArray();
            }
            if (TexturePack.Rows > 0 && !dry && only == null && sheet.TryGetValue("texture_pack", out var tpr))
                File.WriteAllText(Path.Combine(game, ((string)((Dictionary<string, object>)tpr)["report"]).Replace('/', Path.DirectorySeparatorChar)),
                    new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(TexturePack.Report()), new UTF8Encoding(false));
            Console.WriteLine(new JavaScriptSerializer().Serialize(summary));
            Pause(args);
            return 0;
        }

        /// <summary>The content folder (holding DATA and "DLC Importer") under the game folder this exe's dev folder sits in.</summary>
        static string FindContent()
        {
            var dev = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            var gameDir = Path.GetDirectoryName(dev);
            var content = Path.Combine(gameDir, "content");
            if (Directory.Exists(content))
                foreach (var d in Directory.EnumerateDirectories(content, "*", SearchOption.AllDirectories))
                    if (Directory.Exists(Path.Combine(d, "DLC Importer")) && Directory.Exists(Path.Combine(d, "DATA"))) return d;
            throw new Exception("no folder with DATA and \"DLC Importer\" under " + content + "; give it as the second argument");
        }

        // ------------------------------------------------------------ packages

        sealed class Entry { public byte[] Lead, Name, Sub; public uint[] Nums; }
        sealed class Part
        {
            public bool Tex; public byte B4; public ushort B6; public uint[] Rest; public uint Key;
            public List<Entry> Entries = new List<Entry>(); public byte[] Body; public uint[] Ptrs = new uint[0]; public int End;
        }

        static uint U32(byte[] d, int o) => BitConverter.ToUInt32(d, o);

        /// <summary>One NMLL/TMLL part at d[at] (the PSP's, little-endian), with its plain body and where it ends.</summary>
        static Part ReadPart(byte[] d, int at, uint entryKey)
        {
            var p = new Part { Tex = d[at] == (byte)'T', B4 = d[at + 4], B6 = BitConverter.ToUInt16(d, at + 6) };
            int head = p.Tex ? 0x20 : 0x30;
            uint hdr = U32(d, at + 8), n = U32(d, at + 12), unc = U32(d, at + 16), comp = U32(d, at + 20);
            p.Rest = new uint[(head - 0x18) / 4];
            for (int i = 0; i < p.Rest.Length; i++) p.Rest[i] = U32(d, at + 0x18 + 4 * i);
            uint ptrlen = p.Tex ? 0 : p.Rest[0];
            p.Key = p.Tex ? 0 : p.Rest[1];
            uint use = p.Tex ? entryKey : p.Key;
            var bf = use != 0 ? new Blowfish(use, true) : null;
            bool fresh = IsNewKind(d, at);
            int al = fresh ? 0x40 : Sec;
            for (int i = 0; i < n; i++)
            {
                int e = at + head + 0x60 * i;
                var mid = new byte[0x30];
                Array.Copy(d, e + 16, mid, 0, 0x30);
                bf?.Decrypt(mid, 0x30);
                var en = new Entry { Lead = Sub(d, e, 16), Name = Sub(mid, 0, 0x20), Sub = Sub(d, e + 0x40, 0x20), Nums = new uint[4] };
                for (int k = 0; k < 4; k++) en.Nums[k] = U32(mid, 0x20 + 4 * k);
                p.Entries.Add(en);
            }
            int dataAt = at + Up((int)hdr, al);
            int size = (int)(comp != 0 ? comp : unc);
            var raw = Sub(d, dataAt, size);
            if (bf != null && !p.Tex) bf.Decrypt(raw, (fresh ? Math.Min(((size ^ (size >> 11)) & 0xE0) + 0x20, size) : raw.Length) & ~7);
            p.Body = comp == 0 ? raw : fresh ? Inflate(raw, (int)unc) : Prs.Unpack(raw, (int)unc);
            p.End = at + Up(dataAt - at + size, al);
            if (ptrlen != 0)
            {
                p.Ptrs = new uint[ptrlen / 4];
                for (int i = 0; i < p.Ptrs.Length; i++) p.Ptrs[i] = U32(d, p.End + 4 * i);
                p.End = at + Up(p.End - at + (int)ptrlen, al);
            }
            return p;
        }

        /// <summary>PSPI's newer packages (version 0x1002: byte +5 has 0x10; the PSPI program's header reader 08D56C34) are laid out on 0x40 bytes
        /// from the package's start instead of 0x800, Blowfish covers only the body's first min(((n ^ n >> 11) & 0xE0) + 0x20, n) bytes (08D5752C;
        /// a TMLL's body has none), and a compressed body is raw Deflate (RFC 1951, no zlib header; 08DE0C40) instead of PRS (added 2026-12-19).</summary>
        static bool IsNewKind(byte[] d, int at) => at + 6 <= d.Length && (d[at + 5] & 0x10) != 0;
        static int Up(int x, int a) => (x + a - 1) & ~(a - 1);
        static long UpL(long x, long a) => (x + a - 1) & ~(a - 1);

        static byte[] Inflate(byte[] raw, int unc)
        {
            var o = new byte[unc];
            using (var z = new System.IO.Compression.DeflateStream(new MemoryStream(raw), System.IO.Compression.CompressionMode.Decompress))
            {
                int got = 0;
                while (got < unc) { int n = z.Read(o, got, unc - got); if (n <= 0) break; got += n; }
                if (got != unc) throw new Exception("Deflate gave " + got + " bytes of " + unc);
            }
            return o;
        }

        static byte[] Sub(byte[] d, int at, int n) { var b = new byte[Math.Max(0, Math.Min(n, d.Length - at))]; Array.Copy(d, at, b, 0, b.Length); return b; }
        static void Be(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        /// <summary>A part in the 360's form (NMLB/TMLB).</summary>
        static byte[] WritePart(Part p, uint key, uint[] texNumbers)
        {
            int head = p.Tex ? 0x20 : 0x30, n = p.Entries.Count, hdr = head + 0x60 * n;
            var bf = key != 0 ? new Blowfish(key, false) : null;
            var o = new byte[A(hdr)];
            Encoding.ASCII.GetBytes(p.Tex ? "TMLB" : "NMLB").CopyTo(o, 0);
            o[4] = p.B4; o[5] = 1;                       // the 360's own packages have 1 here (the PSP's and the PC's 0)
            o[6] = (byte)(p.B6 >> 8); o[7] = (byte)p.B6;
            Be(o, 8, (uint)hdr); Be(o, 12, (uint)n); Be(o, 16, (uint)p.Body.Length); Be(o, 20, 0);
            if (p.Tex) { Be(o, 0x18, p.Rest[0]); Be(o, 0x1C, p.Rest[1]); }
            else
            {
                Be(o, 0x18, (uint)(p.Ptrs.Length * 4)); Be(o, 0x1C, key);
                for (int i = 0; i < 4; i++) Be(o, 0x20 + 4 * i, texNumbers[i]);
            }
            for (int i = 0; i < n; i++)
            {
                var e = p.Entries[i];
                int at = head + 0x60 * i;
                var mid = new byte[0x30];
                e.Name.CopyTo(mid, 0);
                for (int k = 0; k < 4; k++) Be(mid, 0x20 + 4 * k, e.Nums[k]);
                bf?.Encrypt(mid, 0x30);
                e.Lead.CopyTo(o, at); mid.CopyTo(o, at + 16); e.Sub.CopyTo(o, at + 0x40);
            }
            var body = (byte[])p.Body.Clone();
            if (bf != null && !p.Tex) bf.Encrypt(body, body.Length & ~7);
            var ms = new MemoryStream();
            ms.Write(o, 0, o.Length);
            ms.Write(body, 0, body.Length);
            ms.Write(new byte[A(body.Length) - body.Length], 0, A(body.Length) - body.Length);
            if (p.Ptrs.Length > 0)
            {
                var t = new byte[A(p.Ptrs.Length * 4)];
                for (int i = 0; i < p.Ptrs.Length; i++) Be(t, 4 * i, p.Ptrs[i]);
                ms.Write(t, 0, t.Length);
            }
            return ms.ToArray();
        }

        static string NameOf(Entry e) { int z = Array.IndexOf(e.Name, (byte)0); return Encoding.ASCII.GetString(e.Name, 0, z < 0 ? e.Name.Length : z); }

        /// <summary>A PSP package at d[at] -> the 360 package, the names inside; checked by reading it back.</summary>
        [ThreadStatic] static int texturesOk, texturesBad, texturesFromPatch;
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> texWhy = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        static void Why(string r) => texWhy.AddOrUpdate(r, 1, (_, n) => n + 1);
        /// <summary>DLCI_DUMP (a folder): the first 40 textures that are not a GIM are written there, to look at a new picture format (added 2026-12-19).</summary>
        static readonly string DumpTo = Environment.GetEnvironmentVariable("DLCI_DUMP");
        static int dumped;
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> dumpedKinds = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();

        /// <summary>The TMLL part's GIM textures become the 360's PVRT ones (Textures.cs), in place: names .gim -> .xvr, new subs, a new body.
        /// One picture a texture entry, null where it could not be read (that entry is kept as it was).</summary>
        static List<Textures.Picture> ConvertTextures(Part t)
        {
            var pics = new List<Textures.Picture>();
            var body = new MemoryStream();
            foreach (var e in t.Entries)
            {
                int pos = (int)e.Nums[0], size = (int)e.Nums[1];
                Textures.Picture p = null;
                byte[] bytes = null, sub = null;
                /// PSPI's textures open with a GBIX block {"GBIX", u32 LE length, length bytes} before the picture; the picture starts after it (added 2026-12-19).
                if (pos >= 0 && pos + 8 <= t.Body.Length && Encoding.ASCII.GetString(t.Body, pos, 4) == "GBIX")
                {
                    int skip = 8 + (int)BitConverter.ToUInt32(t.Body, pos + 4);
                    if (skip > 8 && skip < size) { pos += skip; size -= skip; }
                }
                bool uvr = pos >= 0 && size > 0 && pos + size <= t.Body.Length && Textures.IsUvr(t.Body, pos);
                if (pos >= 0 && size > 0 && pos + size <= t.Body.Length && (uvr || Textures.IsGim(t.Body, pos)))
                    try { p = uvr ? Textures.ReadUvr(t.Body, pos, size) : Textures.ReadGim(t.Body, pos, size); var rp = TexturePack.Find(t.Body, pos, size); if (rp != null) { TexturePack.Compare(p, rp, TexturePack.LastFile); p = rp; texturesFromPatch++; } bytes = Textures.WritePvrt(p, e.Sub, out sub); } catch (Exception x) { p = null; Why("not read: " + x.Message); }
                else if (DumpTo != null && pos >= 0 && size > 16 && pos + size <= t.Body.Length)
                {
                    string key = Encoding.ASCII.GetString(t.Body, pos, 4).Replace(" ", ".") + "_" + t.Body[pos + 8].ToString("x2") + "_" + t.Body[pos + 9].ToString("x2");
                    Why("dump " + key);
                    if (dumpedKinds.AddOrUpdate(key, 1, (_, n) => n + 1) <= 3)
                        File.WriteAllBytes(Path.Combine(DumpTo, key + "_" + Interlocked.Increment(ref dumped) + "_" + NameOf(e) + ".tex"), Sub(t.Body, pos, size));
                }
                if (p == null && !(pos >= 0 && size > 0 && pos + size <= t.Body.Length && (uvr || Textures.IsGim(t.Body, pos)))) Why("not a GIM: " +(pos + 4 <= t.Body.Length && pos >= 0 ? Encoding.ASCII.GetString(t.Body, pos, 4).Replace("\0", ".") : "outside"));
                if (p == null) { bytes = Sub(t.Body, Math.Max(0, pos), Math.Max(0, size)); sub = e.Sub; }
                else
                {
                    string n = NameOf(e);
                    if (n.EndsWith(".gim", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".uvr", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4) + ".xvr";
                    e.Name = new byte[0x20];
                    Encoding.ASCII.GetBytes(n.Length > 0x1F ? n.Substring(0, 0x1F) : n).CopyTo(e.Name, 0);
                }
                e.Nums = new uint[] { (uint)body.Length, (uint)bytes.Length, 0, 0 };
                e.Sub = sub;
                body.Write(bytes, 0, bytes.Length);
                pics.Add(p);
            }
            t.Body = body.ToArray();
            return pics;
        }

        [ThreadStatic] static int modelsOk, modelsBad, modelsKept, motionsOk, motionsKept, namesOk, tablesOk, tablesKept;
        static int roomsJoined;
        [ThreadStatic] static int roomsInPart;      // the rooms joined in the part being converted (0: none)
        static bool JoinRooms = true;      // sheets/dlc_import.json join_rooms.on
        /// <summary>The PSP's model-library files and the 360's names for them: models, texture lists, motions (bones; materials and uvs), bone names.</summary>
        static readonly Dictionary<string, string> Psp360 = new Dictionary<string, string> { [".unj"] = ".ynj", [".unt"] = ".ynt", [".unm"] = ".ynm", [".unv"] = ".ynv", [".una"] = ".yna" };
        static string Ext(string name) => name.Length > 4 ? name.Substring(name.Length - 4) : "";
        [ThreadStatic] static Dictionary<string, int> modelVerts;
        [ThreadStatic] static HashSet<string> mapTextures;      // the texture names of the part being converted (a twin's must all be there)

        /// <summary>The NMLL part's .unj and .unt become the 360's .ynj and .ynt (Models.cs); the body is laid out again (files on 0x20 bytes, as the
        /// PSP's and the 360's are) with its pointer table, each file's pointers moved with it. Returns the converted models' names.</summary>
        static List<string> ConvertModels(Part m)
        {
            modelVerts = new Dictionary<string, int>();
            roomsInPart = 0;
            modelsKept = 0; motionsOk = 0; motionsKept = 0; namesOk = 0; tablesOk = 0; tablesKept = 0;
            var done = new List<string>();
            if (!m.Entries.Any(e => Psp360.ContainsKey(Ext(NameOf(e))) || Tables.Known.ContainsKey(NameOf(e)))) return done;
            var files = new List<Models.Inner>();
            var twins = new HashSet<int>();
            foreach (var e in m.Entries)
            {
                int pos = (int)e.Nums[0], size = (int)e.Nums[1], pi = (int)e.Nums[2] / 4, pn = (int)e.Nums[3] / 4;
                var f = new Models.Inner { Name = NameOf(e), Lead = e.Lead, Sub = e.Sub, Bytes = Sub(m.Body, pos, size) };
                for (int k = pi; k < pi + pn && k < m.Ptrs.Length; k++)
                {
                    int field = (int)m.Ptrs[k] - pos;
                    if (field < 0 || field + 4 > f.Bytes.Length) continue;
                    f.Ptrs.Add(new KeyValuePair<int, int>(field, (int)U32(m.Body, (int)m.Ptrs[k]) - pos));
                }
                files.Add(f);
            }
            // the beta's own objects, effects and data files, a whole group (one name, all its kinds) at a time, where the beta has every file of the
            // group and the PSP map has the textures it names (Twins.cs, sheet beta_mechanics)
            Twins.GroupsTaken = 0; Twins.GroupsKept = 0;
            string As360(string n) => Psp360.TryGetValue(Ext(n), out string e360) ? n.Substring(0, n.Length - 4) + e360 : n;
            string Stem(string n) { int dot = n.LastIndexOf('.'); return dot > 0 ? n.Substring(0, dot) : n; }
            foreach (var g in Enumerable.Range(0, files.Count).Where(i => Twins.Wanted(As360(files[i].Name))).GroupBy(i => Stem(files[i].Name), StringComparer.OrdinalIgnoreCase).ToList())
            {
                var names = g.Select(i => As360(files[i].Name)).ToList();
                bool ok = names.All(Twins.Has) && names.Where(n => n.EndsWith(".ynt", StringComparison.OrdinalIgnoreCase))
                    .All(n => Twins.TextureNames(n).All(x => Twins.TextureThere(n, x, mapTextures)));
                if (!ok)
                {
                    // the group stays the PSP's, but its data files (.dat, .xnr, .nom: little-endian, which the importer can't convert and the game
                    // can't read) are still the beta's where it has them, as in 0.6.172-0.6.173: 0.6.174-0.6.177 kept them too, and breaking a box
                    // in Plant Recovery froze the game again (2026-11-20 11:35:26 b1-box-2, 21:43:22 b1-box-8; 0.6.173 broke 7 boxes fine)
                    foreach (int i in g.Where(i => Twins.TakeKinds.Any(k => files[i].Name.EndsWith(k, StringComparison.OrdinalIgnoreCase)) && Twins.Has(As360(files[i].Name))).ToList())
                    { files[i] = Twins.Find(As360(files[i].Name)); twins.Add(i); }
                    Twins.GroupsKept++;
                    if (Environment.GetEnvironmentVariable("DLC_DEBUG") != null)
                        Console.Error.WriteLine("twin kept " + g.Key + ": " + string.Join(" ", names.Where(n => !Twins.Has(n)).Select(n => "beta has no " + n)
                            .Concat(names.Where(n => n.EndsWith(".ynt", StringComparison.OrdinalIgnoreCase)).SelectMany(n => Twins.TextureNames(n).Where(x => !Twins.TextureThere(n, x, mapTextures))).Select(x => "no texture " + x))));
                    continue;
                }
                foreach (int i in g) { files[i] = Twins.Find(As360(files[i].Name)); twins.Add(i); }
                Twins.GroupsTaken++;
            }
            // particles the beta has no copy of (added 2026-12-25): until then they stayed little-endian, and breaking such a box froze the game (Particles.cs)
            foreach (var f in files.Where(x => !x.BigEndian && x.Name.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) && Particles.IsPsp(x.Bytes)))
                try { f.Bytes = Particles.Convert(f.Bytes); f.BigEndian = true; Why("PSP particle file converted"); }
                catch (Exception x) { Why("PSP particle file left as it was: " + x.Message); }
            foreach (var f in files.Where(x => !x.BigEndian && Twins.TakeKinds.Any(k => x.Name.EndsWith(k, StringComparison.OrdinalIgnoreCase))))
                Why("PSP data file the beta has no copy of (left little-endian): " + f.Name);
            foreach (var f in files)
            {
                if (f.BigEndian) continue;      // already the 360's (a twin)
                string ext = Ext(f.Name);
                bool isTable = Tables.Known.TryGetValue(f.Name, out string table360);
                string ext360 = null;
                if (!isTable && !Psp360.TryGetValue(ext, out ext360)) continue;
                if (isTable) ext360 = Ext(table360);
                try
                {
                    List<KeyValuePair<int, int>> ptrs;
                    var bytes = isTable ? Tables.Convert(f, out ptrs) : ext == ".unj" ? Models.Ynj(f, out ptrs) : ext == ".unt" ? Models.Ynt(f, out ptrs) : Anim.Convert(f, out ptrs);
                    if (isTable) Tables.Check(table360, bytes, ptrs);
                    else if (ext == ".unm" || ext == ".unv" || ext == ".una") Anim.Check(bytes, ptrs);
                    string name = isTable ? table360 : f.Name.Substring(0, f.Name.Length - 4) + ext360;
                    f.Name = name; f.Bytes = bytes; f.Ptrs = ptrs; f.BigEndian = true;
                    f.Lead = (byte[])f.Lead.Clone();
                    Encoding.ASCII.GetBytes(ext360.Substring(1).ToUpperInvariant()).CopyTo(f.Lead, 0);
                    if (isTable) tablesOk++; else if (ext == ".unm" || ext == ".unv") motionsOk++; else if (ext == ".una") namesOk++;
                    f.Sub = Models.InfoSub(f.Sub, "NYIF", bytes.Length, ptrs.Count);
                    if (ext == ".unj")
                    {
                        done.Add(name);
                        int root = (int)Bin.Be32(bytes, 8), nv = (int)Bin.Be32(bytes, root + 24), pv = (int)Bin.Be32(bytes, root + 28), total = 0;
                        for (int k = 0; k < nv; k++) total += (int)Bin.Be32(bytes, (int)Bin.Be32(bytes, pv + 8 * k + 4) + 12);
                        modelVerts[name] = total;
                    }
                }
                catch (Exception x)
                {
                    if (isTable) tablesKept++; else if (ext == ".unj") modelsKept++; else if (ext == ".unm" || ext == ".unv") motionsKept++;
                    if (Environment.GetEnvironmentVariable("DLC_DEBUG") != null) Console.Error.WriteLine("kept: " + f.Name + ": " + x.Message);
                    Why((isTable ? "map table" : ext == ".unj" ? "model" : ext == ".unt" ? "texture list" : ext == ".una" ? "bone name list" : "motion") + " kept as the PSP's: " + x.Message);
                }
            }
            // a PSP map's rooms as one shape, as the beta's maps are (Rooms.cs, sheet join_rooms)
            if (JoinRooms)
            {
                var drop = Rooms.Join(files, out string note);
                if (note != null) Why(drop != null ? "PSP map rooms joined into one" : "PSP map rooms left apart: " + note);
                if (drop != null)
                {
                    System.Threading.Interlocked.Increment(ref roomsJoined);
                    roomsInPart = drop.Count(i => files[i].Name.EndsWith(".ynj")) + 1;
                    foreach (var f in files.Where(x => x.Name.StartsWith(Rooms.Joined + ".")))
                        f.Sub = Models.InfoSub(f.Sub, "NYIF", f.Bytes.Length, f.Ptrs.Count);
                    foreach (int i in drop.OrderByDescending(x => x)) { done.Remove(files[i].Name); modelVerts.Remove(files[i].Name); files.RemoveAt(i); m.Entries.RemoveAt(i); }
                    var joined = files.First(x => x.Name == Rooms.Joined + ".ynj");
                    int root = (int)Bin.Be32(joined.Bytes, 8), nv = (int)Bin.Be32(joined.Bytes, root + 24), pv = (int)Bin.Be32(joined.Bytes, root + 28), total = 0;
                    for (int k = 0; k < nv; k++) total += (int)Bin.Be32(joined.Bytes, (int)Bin.Be32(joined.Bytes, pv + 8 * k + 4) + 12);
                    done.RemoveAll(n => n.Length == 8 && char.IsDigit(n[0]) && n.EndsWith(".ynj"));
                    done.Add(joined.Name); modelVerts[joined.Name] = total;
                }
            }
            // lay the body out again
            var body = new MemoryStream();
            var table = new List<uint>();
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                while (body.Length % 0x20 != 0) body.WriteByte(0);
                int pos = (int)body.Length;
                var b = (byte[])f.Bytes.Clone();
                var fields = f.Ptrs.OrderBy(x => x.Key).ToList();
                foreach (var p in fields)
                {
                    uint v = (uint)(pos + p.Value);
                    if (f.BigEndian) Be(b, p.Key, v); else BitConverter.GetBytes(v).CopyTo(b, p.Key);
                }
                body.Write(b, 0, b.Length);
                var e = m.Entries[i];
                e.Name = new byte[0x20];
                Encoding.ASCII.GetBytes(f.Name.Length > 0x1F ? f.Name.Substring(0, 0x1F) : f.Name).CopyTo(e.Name, 0);
                e.Lead = f.Lead; e.Sub = f.Sub;
                e.Nums = new[] { (uint)pos, (uint)b.Length, (uint)(table.Count * 4), (uint)(fields.Count * 4) };
                foreach (var p in fields) table.Add((uint)(pos + p.Key));
            }
            while (body.Length % 0x20 != 0) body.WriteByte(0);
            m.Body = body.ToArray();
            m.Ptrs = table.ToArray();
            return done;
        }

        static byte[] Convert(byte[] d, int at, List<string> names, out bool same)
        {
            texturesFromPatch = 0;
            var m = ReadPart(d, at, 0);
            Part t = null;
            if (Encoding.ASCII.GetString(d, m.End, 4) == "TMLL") t = ReadPart(d, m.End, m.Key);
            var pictures = t != null ? ConvertTextures(t) : null;
            mapTextures = new HashSet<string>(t != null ? t.Entries.Select(NameOf) : Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var converted = ConvertModels(m);
            byte[] ot = t != null ? WritePart(t, m.Key, null) : new byte[0];
            var nums = t != null ? new[] { (uint)A(0x20 + 0x60 * t.Entries.Count), (uint)t.Body.Length, 0u, (uint)t.Entries.Count } : new uint[4];
            var om = WritePart(m, m.Key, nums);
            var all = new byte[om.Length + ot.Length];
            om.CopyTo(all, 0); ot.CopyTo(all, om.Length);
            names.AddRange(m.Entries.Select(NameOf));
            if (t != null) names.AddRange(t.Entries.Select(NameOf));
            // read back with the viewers' reader: the same names and the same contents
            var back = Nbl.Read(all);
            same = back.Files.Select(f => f.Name).SequenceEqual(m.Entries.Select(NameOf)) && back.Body.SequenceEqual(m.Body);
            if (same && t != null)
            {
                var bt = Nbl.Read(all, om.Length, m.Key, false);
                same = bt.Files.Select(f => f.Name).SequenceEqual(t.Entries.Select(NameOf)) && bt.Body.SequenceEqual(t.Body);
            }
            // the models as the viewers read them: every converted one has its triangles
            modelsOk = 0; modelsBad = modelsKept;
            if (same && converted.Count > 0)
            {
                var nb = Nbl.Read(all);
                var tex = t != null ? Model.LoadTextures(all, m.Key) : new List<Texture>();
                foreach (var name in converted)
                {
                    var fj = nb.Files.First(x => x.Name == name);
                    try
                    {
                        var mm = Model.LoadShape(nb, fj, Model.TexList(nb, name), tex);
                        if (mm.Tris.Count > 0 || modelVerts.TryGetValue(name, out int nv) && nv < 3) modelsOk++; else { modelsBad++; Why("model with no triangles"); if (Environment.GetEnvironmentVariable("DLC_DEBUG") != null) Console.Error.WriteLine("no triangles: " + name); }
                    }
                    catch (Exception x) { modelsBad++; Why("model not read back: " + x.Message); }
                }
            }
            // the textures as the viewers read them: every converted one, within its colours' rounding
            texturesOk = 0; texturesBad = 0;
            if (same && pictures != null && pictures.Count > 0)
            {
                var read = Model.LoadTextures(all, m.Key);
                for (int i = 0; i < pictures.Count; i++)
                {
                    if (pictures[i] == null) { texturesBad++; continue; }
                    if (i < read.Count && Textures.Same(pictures[i], read[i])) texturesOk++; else { texturesBad++; Why(i < read.Count ? "read back differently" : "the viewer found fewer"); if (Environment.GetEnvironmentVariable("DLC_DEBUG") != null && i < read.Count) Console.Error.WriteLine("read back differently: " + NameOf(t.Entries[i]) + " kind " + pictures[i].Kind + " " + pictures[i].W + "x" + pictures[i].H + " read " + read[i].W + "x" + read[i].H); }
                }
            }
            return all;
        }

        // ------------------------------------------------------------ file.fpb

        static readonly int[] Years = Enumerable.Range(2004, 7).ToArray();

        static List<string> NamesAt(byte[] d, long s, int cnt)
        {
            var o = new List<string>();
            for (int k = 0; k < cnt; k++)
            {
                long e = s + 0x30L * k;
                if (e + 0x30 > d.Length || !Years.Contains(BitConverter.ToUInt16(d, (int)e + 0x20))) return null;
                int z = 0; while (z < 32 && d[e + z] != 0) z++;
                o.Add(Encoding.ASCII.GetString(d, (int)e, z));
            }
            return o;
        }

        static int PackageEnd(byte[] d, int a)
        {
            if (a + 0x30 > d.Length) return A(a + 1);
            uint hdr = U32(d, a + 8), unc = U32(d, a + 16), comp = U32(d, a + 20), ptr = U32(d, a + 24);
            long al = IsNewKind(d, a) ? 0x40 : Sec;
            long e = a + UpL(UpL(hdr, al) + (comp != 0 ? comp : unc), al);
            if (ptr != 0) e = a + UpL(e - a + ptr, al);
            if (e + 0x20 <= d.Length && Encoding.ASCII.GetString(d, (int)e, 4) == "TMLL")
            {
                long t = e; al = IsNewKind(d, (int)t) ? 0x40 : Sec;
                hdr = U32(d, (int)t + 8); unc = U32(d, (int)t + 16); comp = U32(d, (int)t + 20);
                e = t + UpL(UpL(hdr, al) + (comp != 0 ? comp : unc), al);
            }
            return (int)Math.Min(A(e), d.Length);      // the next file starts on a sector
        }

        sealed class Item { public string Name; public int At, Size, Group; }

        static List<Item> MapFpb(byte[] d, out int groupCount)
        {
            var files = new List<Item>();
            int groups = 0, N = d.Length, s = 0;
            while (s < N)
            {
                string m = s + 4 <= N ? Encoding.ASCII.GetString(d, s, 4) : "";
                if (m == "AFS\0")
                {
                    int n = (int)U32(d, s + 4);
                    uint nto = U32(d, s + 8 + 8 * n), nts = U32(d, s + 12 + 8 * n);
                    var nm = nto != 0 ? NamesAt(d, s + nto, n) : null;
                    long end = s;
                    for (int k = 0; k < n; k++)
                    {
                        uint o = U32(d, s + 8 + 8 * k), z = U32(d, s + 12 + 8 * k);
                        files.Add(new Item { Name = nm != null ? nm[k] : "", At = s + (int)o, Size = (int)z, Group = groups });
                        end = Math.Max(end, s + (long)o + z);
                    }
                    if (nto != 0) end = Math.Max(end, s + (long)nto + nts);
                    groups++; s = (int)A(end); continue;
                }
                if (s + 8 <= N && d[s] == 0xAF && d[s + 1] == 0x50)
                {
                    int cnt = BitConverter.ToUInt16(d, s + 2);
                    if (cnt > 0 && s + 8 + 2 * cnt <= N)
                    {
                        var starts = new List<long>(); long hi = 0; int prev = -1;
                        for (int k = 0; k < cnt; k++)
                        {
                            int v = BitConverter.ToUInt16(d, s + 8 + 2 * k);
                            if (v < prev) hi += 0x10000;
                            prev = v; starts.Add(s + (hi + v) * Sec);
                        }
                        if (starts[0] > s && starts.All(a => a < N))
                        {
                            int last = (int)starts[cnt - 1];
                            int le = Encoding.ASCII.GetString(d, last, 4) == "NMLL" ? PackageEnd(d, last) : A(last + 1);
                            long t = -1;
                            for (int k = 0; k < Sec * 64 && t < 0; k += Sec) if (NamesAt(d, le + (long)k, cnt) != null) t = le + k;
                            for (int k = Sec; k < Sec * 4096 && t < 0 && last + (long)k < N; k += Sec) if (NamesAt(d, last + (long)k, cnt) != null) t = last + k;
                            var nm = t >= 0 ? NamesAt(d, t, cnt) : null;
                            for (int k = 0; k < cnt; k++)
                            {
                                long e = k + 1 < cnt ? starts[k + 1] : (t >= 0 ? t : le);
                                files.Add(new Item { Name = nm != null ? nm[k] : "", At = (int)starts[k], Size = (int)(e - starts[k]), Group = groups });
                            }
                            groups++; s = (int)A(t >= 0 ? t + 0x30L * cnt : le); continue;
                        }
                    }
                }
                if (m == "NMLL") { int e = PackageEnd(d, s); files.Add(new Item { Name = "", At = s, Size = e - s, Group = -1 }); s = e; continue; }
                if (m == "RIFF") { int z = (int)U32(d, s + 4) + 8; files.Add(new Item { Name = "", At = s, Size = Math.Min(z, N - s), Group = -1 }); s = A(s + z); continue; }
                s += Sec;
            }
            groupCount = groups;
            return files;
        }

        static string Kind(byte[] d, Item f)
        {
            string m = f.At + 4 <= d.Length ? Encoding.ASCII.GetString(d, f.At, 4) : "";
            if (m == "NMLL") return "package";
            if (m == "RIFF") return "riff";
            if (m == "AFS\0") return "afs";
            if (d[f.At] == 0x80 && d[f.At + 1] == 0) return "adx";
            return "data";
        }

        static string Safe(string n) { var s = Regex.Replace(n ?? "", @"[^A-Za-z0-9_.\-]", "_"); if (s.Length > 80) s = s.Substring(0, 80); return s.Length == 0 ? "unnamed" : s; }

        static string Sha1(byte[] b) { using (var h = SHA1.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }

        // ------------------------------------------------------------ the import

        static Dictionary<string, object> ImportPsp(Dictionary<string, object> src, string game, string only, bool dry, object[] formats)
        {
            string bas = Path.Combine(game, (string)src["input"]);
            var umdBytes = Iso.ReadInput(bas, "UMD_DATA.BIN");      // from the folder, or from its disc image (2026-12-19: PSPI comes as an .iso)
            string disc = umdBytes != null && umdBytes.Length >= 10 ? Encoding.ASCII.GetString(umdBytes, 0, 10) : "";
            if ((string)src["disc_id"] != "any" && disc != (string)src["disc_id"]) throw new Exception("this folder holds disc \"" + disc + "\", the sheet expects " + src["disc_id"]);
            string data = Path.Combine(game, "DATA"), outDir = Path.GetFullPath(Path.Combine(data, (string)src["out"]));
            if (!Directory.Exists(data) || string.Equals(outDir.TrimEnd('\\'), Path.GetFullPath(data).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                || !outDir.StartsWith(Path.GetFullPath(data), StringComparison.OrdinalIgnoreCase))
                throw new Exception("the out folder must be a folder of its own inside DATA");
            // the archives: the source's own, then any more it lists (added 2026-12-19: PSPI's PSP_GAME/INSDIR/MEDIA.FPB, its install data, into media/)
            var archives = new List<(string rel, string prefix)> { ((string)src["archive"], "") };
            if (src.TryGetValue("more_archives", out var mao) && mao is object[] more)
                foreach (Dictionary<string, object> x in more) archives.Add(((string)x["path"], (string)x["folder"] + "/"));
            var catalog = new List<Dictionary<string, object>>();
            var counts = new SortedDictionary<string, int>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var writes = new List<(string path, byte[] bytes)>();
            int groupCount = 0, bad = 0;
            Sounds.FfmpegPath = dry && only == null ? Sounds.FindFfmpeg(false) : Sounds.FindFfmpeg(true);
            if (beta_mechanics != null)
            {
                Twins.Take = ((object[])beta_mechanics["take"]).Cast<string>().ToArray(); Twins.TakeKinds = ((object[])beta_mechanics["take_kinds"]).Cast<string>().ToArray();
                Twins.Keep = ((object[])beta_mechanics["keep"]).Cast<string>().ToArray();
            }
            Twins.Load(data);
            Console.WriteLine("the beta's own box and data files to use where a PSP map carries them: " + Twins.Count);
            var snrs = new List<double>(); int soundsKept = 0, loopsKept = 0;
            int texOk = 0, texBad = 0, mdlOk = 0, mdlBad = 0, motOk = 0, motBad = 0, nameOk = 0, tabOk = 0, tabBad = 0;
            foreach (var (arcRel, prefix) in archives)
            {
            // 1. convert, on every core (8 cores, 16 threads, 32 GB on the PC it was written for)
            int done = 0;
            Console.WriteLine("Reading " + arcRel + " ...");
            var d = Iso.ReadInput(bas, arcRel) ?? throw new Exception("no " + arcRel + " in " + bas + " (nor in a disc image there)");
            var files = MapFpb(d, out int groups);
            groupCount += groups;
            Console.WriteLine(files.Count + " files in " + groups + " groups");
            var folder = new Dictionary<int, string>();
            for (int g = 0; g < groups; g++)
            {
                var first = files.FirstOrDefault(f => f.Group == g && f.Name.Length > 0)?.Name ?? "group";
                string stem = Safe(first.Contains('.') ? first.Substring(0, first.LastIndexOf('.')) : first);
                // the PSP's event bundles cut their names short ("s", "ev_g_", "Event2DVoi"): say what they are instead
                if (stem.Length < 4) stem = files.Any(f => f.Group == g && f.Name.StartsWith("Event2DVoi")) ? "event" : "set";
                folder[g] = g.ToString("000") + "_" + stem;
            }
            bad += files.Count(f => f.Size <= 0 || f.At + (long)f.Size > d.Length);
            var work = files.Where(f => f.Size > 0 && f.At + (long)f.Size <= d.Length
                && (only == null || f.Name.Length == 0 || f.Name.IndexOf(only, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            var res = new (string kind, byte[] bytes, List<string> inner, string status)[work.Count];
            System.Threading.Tasks.Parallel.For(0, work.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
            {
                var f = work[i];
                string k = Kind(d, f);
                var inner = new List<string>();
                byte[] outBytes; string status;
                try
                {
                    if (k == "package")
                    {
                        outBytes = Convert(d, f.At, inner, out bool same);
                        status = "repacked for the 360";
                        if (modelsOk + modelsBad > 0)
                        {
                            status += ", " + modelsOk + " of " + (modelsOk + modelsBad) + " models in the 360's form";
                            System.Threading.Interlocked.Add(ref mdlOk, modelsOk); System.Threading.Interlocked.Add(ref mdlBad, modelsBad);
                        }
                        if (motionsOk + motionsKept > 0)
                        {
                            status += ", " + motionsOk + " of " + (motionsOk + motionsKept) + " animations in the 360's form";
                            System.Threading.Interlocked.Add(ref motOk, motionsOk); System.Threading.Interlocked.Add(ref motBad, motionsKept);
                        }
                        if (tablesOk + tablesKept > 0)
                        {
                            status += ", " + tablesOk + " of " + (tablesOk + tablesKept) + " map tables in the 360's form";
                            System.Threading.Interlocked.Add(ref tabOk, tablesOk); System.Threading.Interlocked.Add(ref tabBad, tablesKept);
                        }
                        if (Twins.GroupsTaken + Twins.GroupsKept > 0) status += ", " + Twins.GroupsTaken + " of " + (Twins.GroupsTaken + Twins.GroupsKept) + " objects and effects the beta's own";
                        if (roomsInPart > 0) status += ", its " + roomsInPart + " rooms joined into one shape";
                        System.Threading.Interlocked.Add(ref nameOk, namesOk);
                        if (texturesOk + texturesBad > 0)
                        {
                            status += ", " + texturesOk + " of " + (texturesOk + texturesBad) + " textures in the 360's form";
                            if (texturesFromPatch > 0) status += " (" + texturesFromPatch + " from the PSP Texture Fix Patch)";
                            System.Threading.Interlocked.Add(ref texOk, texturesOk); System.Threading.Interlocked.Add(ref texBad, texturesBad);
                        }
                        if (!same) { outBytes = Sub(d, f.At, f.Size); k = "unread"; status = "repacked, but it did not read back the same: kept the PSP original"; }
                    }
                    else if (k == "riff" && Sounds.FfmpegPath != null)
                    {
                        // ATRAC3plus to ADX (Sounds.cs); kept as the PSP's when it doesn't read back right
                        try
                        {
                            var r = Sounds.Convert(Sub(d, f.At, f.Size));
                            if (r.Snr < 12) throw new Exception("read back too far from the PSP's sound (" + r.Snr.ToString("0.0") + " dB)");
                            outBytes = r.Adx; k = "adx";
                            status = "converted ATRAC3plus to ADX (" + r.Channels + (r.Channels == 1 ? " channel, " : " channels, ") + r.Seconds.ToString("0.0") + " s" + (r.Loops ? ", loops" : "") + ", read back at " + r.Snr.ToString("0.0") + " dB)";
                            lock (snrs) { snrs.Add(r.Snr); if (r.Loops) loopsKept++; }
                        }
                        catch (Exception x) { outBytes = Sub(d, f.At, f.Size); status = "copied (sound in its own codec): not converted, " + x.Message; System.Threading.Interlocked.Increment(ref soundsKept); }
                    }
                    else { outBytes = Sub(d, f.At, f.Size); status = k == "adx" ? "copied (ADX plays on the 360 as it is)" : k == "riff" ? "copied (sound in its own codec)" : k == "afs" ? "copied (a bundle inside a bundle)" : "copied"; }
                }
                catch (Exception e) { outBytes = Sub(d, f.At, f.Size); k = "unread"; status = "copied as it is (not read: " + e.Message + ")"; }
                res[i] = (k, outBytes, inner, status);
                int n = System.Threading.Interlocked.Increment(ref done);
                if (n % 2000 == 0) Console.WriteLine("  converted " + n + " / " + work.Count);
            });
            // 2. names and folders, in file order (so a second run gives the same paths)
            for (int i = 0; i < work.Count; i++)
            {
                var f = work[i];
                var (k, outBytes, inner, status) = res[i];
                string name = f.Name;
                if (name.Length == 0)
                {
                    var first = inner.FirstOrDefault();
                    string stem = first != null ? Safe(first.Contains('.') ? first.Substring(0, first.LastIndexOf('.')) : first) : "";
                    name = f.At.ToString("x8") + (stem.Length > 0 ? "_" + stem : "") + (k == "package" || k == "unread" ? ".nbl" : k == "riff" ? ".wav" : k == "adx" ? ".adx" : k == "afs" ? ".afs" : ".bin");
                }
                else if (k == "riff" && !name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) name += ".wav";
                else if (k == "adx" && res[i].status.StartsWith("converted"))
                {
                    // Event2DVoi -> Event2DVoi.adx; xa_LAST2_ATK8.adx (an ATRAC3plus file under an .adx name) stays xa_LAST2_ATK8.adx
                    if (name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
                    if (!name.EndsWith(".adx", StringComparison.OrdinalIgnoreCase)) name += ".adx";
                }
                if (only != null && f.Name.Length == 0 && name.IndexOf(only, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string rel = prefix + (f.Group >= 0 ? folder[f.Group] : "_unlisted") + "/" + Safe(name);
                while (seen.Contains(rel))
                {
                    int dot = rel.LastIndexOf('.'), slash = rel.LastIndexOf('/');
                    rel = dot > slash ? rel.Substring(0, dot) + "_" + f.At.ToString("x8") + rel.Substring(dot) : rel + "_" + f.At.ToString("x8");
                }
                seen.Add(rel);
                counts[k] = counts.TryGetValue(k, out int c) ? c + 1 : 1;
                catalog.Add(new Dictionary<string, object> { { "path", rel }, { "name", f.Name.Length > 0 ? f.Name : null }, { "source", Path.GetFileName(arcRel) }, { "at", f.At },
                    { "size", outBytes.Length }, { "kind", k }, { "inside", inner.Take(400).ToArray() }, { "status", status }, { "sha1", null } });
                writes.Add((Path.Combine(outDir, rel.Replace('/', Path.DirectorySeparatorChar)), outBytes));
            }
            }
            // a run before this one: remove the files its catalog lists (and only those), so renamed folders do not linger
            string old = Path.Combine(outDir, "catalog.json");
            if (!dry && File.Exists(old))
            {
                var prev = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(old));
                foreach (Dictionary<string, object> x in (object[])prev["files"])
                {
                    var p = Path.GetFullPath(Path.Combine(outDir, ((string)x["path"]).Replace('/', Path.DirectorySeparatorChar)));
                    if (p.StartsWith(outDir, StringComparison.OrdinalIgnoreCase) && File.Exists(p)) File.Delete(p);
                }
                foreach (var dir in Directory.GetDirectories(outDir).OrderByDescending(x => x.Length))
                    if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
            // 3. checksums and writing, on every core again
            System.Threading.Tasks.Parallel.For(0, writes.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
            {
                catalog[i]["sha1"] = Sha1(writes[i].bytes);
                if (!dry)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(writes[i].path));
                    File.WriteAllBytes(writes[i].path, writes[i].bytes);
                }
            });
            string mv = Path.Combine(bas, (string)src["movies"]);
            if ((string)src["movies"] != "none" && Directory.Exists(mv))
                foreach (var m in Directory.GetFiles(mv).OrderBy(x => x))
                {
                    string rel = "Movie/" + Path.GetFileName(m);
                    if (only != null && rel.IndexOf(only, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var b = File.ReadAllBytes(m);
                    counts["movie"] = counts.TryGetValue("movie", out int c) ? c + 1 : 1;
                    catalog.Add(new Dictionary<string, object> { { "path", rel }, { "name", Path.GetFileName(m) }, { "source", "Movie" }, { "at", 0 }, { "size", b.Length },
                        { "kind", "movie" }, { "inside", new string[0] }, { "status", "copied (PSP movie)" }, { "sha1", Sha1(b) } });
                    if (!dry) { Directory.CreateDirectory(Path.Combine(outDir, "Movie")); File.WriteAllBytes(Path.Combine(outDir, "Movie", Path.GetFileName(m)), b); }
                }
            var summary = new Dictionary<string, object> { { "source", src["id"] }, { "name", src["name"] }, { "disc", disc }, { "files", catalog.Count }, { "kinds", counts },
                { "groups", groupCount }, { "named", catalog.Count(x => x["name"] != null) }, { "skipped_empty", bad },
                { "textures_converted", texOk }, { "textures_kept_as_psp", texBad }, { "models_converted", mdlOk }, { "models_kept_as_psp", mdlBad }, { "sounds_converted", snrs.Count }, { "sounds_kept_as_psp", soundsKept }, { "sounds_looping", loopsKept },
                { "sound_readback_db_lowest", snrs.Count > 0 ? Math.Round(snrs.Min(), 1) : 0 }, { "sound_readback_db_average", snrs.Count > 0 ? Math.Round(snrs.Average(), 1) : 0 }, { "animations_converted", motOk }, { "animations_kept_as_psp", motBad }, { "bone_name_lists_converted", nameOk }, { "map_tables_converted", tabOk }, { "map_tables_kept_as_psp", tabBad }, { "why", texWhy.OrderByDescending(x => x.Value).Take(60).ToDictionary(x => x.Key, x => x.Value) } };
            if (!dry)
            {
                var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                File.WriteAllText(Path.Combine(outDir, "catalog.json"), js.Serialize(new Dictionary<string, object> { { "summary", summary }, { "formats", formats }, { "files", catalog } }), new UTF8Encoding(false));
            }
            return summary;
        }
    }
}
