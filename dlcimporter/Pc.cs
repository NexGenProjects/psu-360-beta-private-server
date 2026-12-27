using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace NpcViewer
{
    /// <summary>
    /// The PC version's maps to the 360's (added 2026-12-22: the PC Clementine patch's online-only maps, for the Mission Packs' routes).
    /// The PC's DATA names each file by md5 of its name with every '.' made 'a' (PSUC.exe 0x7749C1: "xf_sn_sn8018_00anbl", case kept).
    /// A PC map is an NMLL package (little-endian, Blowfish, PRS) and a TMLL texture part; the 360's is NMLB / TMLB. Learned from the 989 maps
    /// the PC patch and the 360 both have (inner files compared after moving their pointers; the 360's own copies are the answer):
    ///  - textures (TMLL): the same XVR bytes and entry headers as the 360's; only the package header is written again;
    ///  - shapes .xnj (NXOB) -> .ynj (NYOB): every 32-bit number reversed, except the chunk size (bytes 4-7, little-endian in both), the
    ///    header's +0x10 (unless the node list starts there), the strip lengths and indices (16-bit each), node +4..+0xB (four 16-bit
    ///    numbers: matrix, parent, child, sibling), each texture layer's +0x18 (two 16-bit numbers; a material has (type &amp; 0xF) layers of
    ///    0x30 bytes), and the root's extension (root +0x44 up to the header's +0x14) where the header's +0xC is set, which the 360 keeps as
    ///    it is: 1,145 of 1,188 shapes the same as the 360's in 25 maps, the rest differ in content (other versions of the same file);
    ///  - texture lists .xnt (NXTL): numbers reversed, names kept, each entry's +8 two 16-bit numbers;
    ///  - particles .dat (YPD0): numbers reversed except the magic and the text of its two name lists {count, places, length, text}; names of shapes in it get the 360's extensions; version 0x1F becomes 0x20 as the 360's have;
    ///  - motions .xnm/.xnv/.xna (NXMO/NXMA/NXNN) and map tables (.rel, NXR .xnr): the PSP's rules (Anim.cs, Tables.cs), the same layouts.
    /// </summary>
    static partial class Program
    {
        /// <summary>The PC's name for a file in its DATA folder.</summary>
        public static string PcFileName(string name)
        {
            using (var h = MD5.Create())
                return BitConverter.ToString(h.ComputeHash(Encoding.ASCII.GetBytes(name.Replace('.', 'a')))).Replace("-", "").ToLowerInvariant();
        }

        static readonly Dictionary<string, string> Pc360 = new Dictionary<string, string> { [".xnj"] = ".ynj", [".xnt"] = ".ynt", [".xnm"] = ".ynm", [".xnv"] = ".ynv", [".xna"] = ".yna" };
        /// <summary>The PC's map tables and the PSP names Tables.Convert knows them by.</summary>
        static readonly Dictionary<string, string> PcTables = new Dictionary<string, string>
        {
            ["collision.xnr"] = "collision.unr", ["obj_param.xnr"] = "obj_param.unr", ["obj_particle_info.xnr"] = "obj_particle_info.unr",
            ["LndBlock.rel"] = "LndBlock.rel", ["LndCommon.rel"] = "LndCommon.rel", ["LndEffect.rel"] = "LndEffect.rel", ["LndEnemyLight.rel"] = "LndEnemyLight.rel",
            ["LndRoute.rel"] = "LndRoute.rel", ["nbl_scene_filelist.rel"] = "nbl_scene_filelist.rel", ["nbl_obj_unit_filelist.rel"] = "nbl_obj_unit_filelist.rel",
        };

        static int PI(byte[] b, int o) => o >= 0 && o + 4 <= b.Length ? BitConverter.ToInt32(b, o) : throw new Exception("a field past the end (" + o.ToString("x") + ")");
        static void S32(byte[] o, byte[] b, int at, int n) { for (int i = at; i + 4 <= at + n && i + 4 <= b.Length; i += 4) { o[i] = b[i + 3]; o[i + 1] = b[i + 2]; o[i + 2] = b[i + 1]; o[i + 3] = b[i]; } }
        static void S16(byte[] o, byte[] b, int at, int n) { if (at < 0 || at + n > b.Length) throw new Exception("16-bit numbers past the end"); for (int i = at; i + 2 <= at + n; i += 2) { o[i] = b[i + 1]; o[i + 1] = b[i]; } }
        static void Keep(byte[] o, byte[] b, int at, int n) { if (at < 0 || at + n > b.Length) throw new Exception("kept bytes past the end"); Array.Copy(b, at, o, at, n); }
        /// <summary>The file with its pointer fields holding offsets in the file (little-endian), and a copy to write the 360's into, every number reversed.</summary>
        static byte[] Rel(Models.Inner f, out byte[] o)
        {
            var b = (byte[])f.Bytes.Clone();
            foreach (var p in f.Ptrs) BitConverter.GetBytes(p.Value).CopyTo(b, p.Key);
            o = new byte[b.Length];
            S32(o, b, 0, b.Length & ~3);
            Array.Copy(b, b.Length & ~3, o, b.Length & ~3, b.Length & 3);
            return b;
        }
        static void Chunk(byte[] o, byte[] b) { Array.Copy(b, 0, o, 0, 8); if (o[1] == (byte)'X') o[1] = (byte)'Y'; }
        static void Text(byte[] o, byte[] b, int at)
        {
            if (at <= 0 || at >= b.Length) throw new Exception("a name outside the file");
            int z = Array.IndexOf(b, (byte)0, at);
            if (z < 0) z = b.Length - 1;
            Keep(o, b, at, Math.Min(((z + 4) & ~3), b.Length) - at);
        }

        /// <summary>A PC shape (NXOB) as the 360's (NYOB).</summary>
        static byte[] PcYnj(Models.Inner f, out List<KeyValuePair<int, int>> ptrs)
        {
            var b = Rel(f, out var o);
            if (Encoding.ASCII.GetString(b, 0, 4) != "NXOB") throw new Exception("not a PC shape");
            Chunk(o, b);
            int obj = PI(b, 8);
            if (PI(b, obj + 48) != 0x10) Keep(o, b, 0x10, 4);
            int ext = PI(b, 0x14);
            if (PI(b, 0xC) != 0 && ext > obj + 0x44 && ext <= obj + 0x84) Keep(o, b, obj + 0x44, ext - obj - 0x44);
            int nNode = PI(b, obj + 40), pNode = PI(b, obj + 48);
            for (int i = 0; i < nNode; i++) S16(o, b, pNode + 0x90 * i + 4, 8);
            int nPrim = PI(b, obj + 32), pPrim = PI(b, obj + 36);
            for (int i = 0; i < nPrim; i++)
            {
                int info = PI(b, pPrim + 8 * i + 4);
                int nIdx = PI(b, info + 4), nStrip = PI(b, info + 8), pLen = PI(b, info + 12), pIdx = PI(b, info + 16);
                if (pLen > 0) S16(o, b, pLen, Math.Min((nStrip * 2 + 3) & ~3, b.Length - pLen) & ~1);
                if (pIdx > 0) S16(o, b, pIdx, Math.Min((nIdx * 2 + 3) & ~3, b.Length - pIdx) & ~1);
            }
            int nMat = PI(b, obj + 16), pMat = PI(b, obj + 20);
            for (int i = 0; i < nMat; i++)
            {
                int type = PI(b, pMat + 8 * i), info = PI(b, pMat + 8 * i + 4), desc = PI(b, info + 16);
                if (desc <= 0) continue;
                for (int k = 0; k < (type & 0xF); k++) S16(o, b, desc + 0x30 * k + 0x18, 4);
            }
            ptrs = f.Ptrs;
            return o;
        }

        /// <summary>A PC texture list (NXTL) as the 360's (NYTL).</summary>
        static byte[] PcYnt(Models.Inner f, out List<KeyValuePair<int, int>> ptrs)
        {
            var b = Rel(f, out var o);
            if (Encoding.ASCII.GetString(b, 0, 4) != "NXTL") throw new Exception("not a PC texture list");
            Chunk(o, b);
            int root = PI(b, 8), n = PI(b, root), list = PI(b, root + 4);
            for (int k = 0; k < n; k++) { int e = list + 0x14 * k; Text(o, b, PI(b, e + 4)); S16(o, b, e + 8, 4); }
            ptrs = f.Ptrs;
            return o;
        }

        /// <summary>A PC particle file (YPD0) as the 360's.</summary>
        static byte[] PcDat(Models.Inner f, out List<KeyValuePair<int, int>> ptrs)
        {
            var b = Rel(f, out var o);
            if (Encoding.ASCII.GetString(b, 0, 4) != "YPD0") throw new Exception("not a particle file");
            Keep(o, b, 0, 4);
            if (PI(b, 4) == 31) Be(o, 4, 32);
            // two lists of names, the bones' and the pictures': {count n, n places, length L, L bytes of names}. Until 2026-12-26 the first was read as at most one name, so a file with
            // two bones (eff_trap_01_dmg_small.dat, in all 24 maps) had everything from there on turned from the wrong place, and the game read far outside it (82623C38).
            int p = PI(b, 4) > 0x1A ? 0x10 : PI(b, 4) > 0x13 ? 0xC : 8;
            for (int list = 0; list < 2; list++)
            {
                int cnt = PI(b, p), st = p + 8 + 4 * cnt;
                if (cnt < 0 || cnt > 256) throw new Exception("a particle file with " + cnt + " names");
                int total = PI(b, st - 4);
                if (total < 0 || (total & 3) != 0 || st + total > b.Length) throw new Exception("a particle file with a name list of " + total + " bytes");
                Keep(o, b, st, total);
                for (int k = 0; k < cnt; k++)
                {
                    int a = st + PI(b, p + 4 + 4 * k), z = a >= st && a < st + total ? Array.IndexOf(b, (byte)0, a) : -1;
                    if (z < 0 || z >= st + total) throw new Exception("a particle file with a name outside its list");
                    if (z >= a + 4 && Pc360.TryGetValue(Encoding.ASCII.GetString(b, z - 4, 4), out string to)) Encoding.ASCII.GetBytes(to).CopyTo(o, z - 4);
                }
                p = st + total;
            }
            Particles.Walk(o);
            ptrs = f.Ptrs;
            return o;
        }

        /// <summary>One particle file out of a PC package, as the 360's; null when the package has none of that name (MapCells.cs PcEffects).</summary>
        static byte[] PcEffect(byte[] pack, string name)
        {
            var m = ReadPart(pack, 0, 0); var e = m.Entries.FirstOrDefault(x => NameOf(x) == name); if (e == null) return null;
            return PcDat(new Models.Inner { Name = name, Lead = e.Lead, Sub = e.Sub, Bytes = Sub(m.Body, (int)e.Nums[0], (int)e.Nums[1]) }, out _);
        }

        /// <summary>A file's info chunk (NXIF, the entry's last 0x20 bytes) as the 360's: NYIF, its size still little-endian, the rest reversed.</summary>
        static byte[] PcInfo(byte[] sub)
        {
            if (sub == null || sub.Length < 0x20 || Encoding.ASCII.GetString(sub, 0, 4) != "NXIF") return sub;
            var o = (byte[])sub.Clone();
            o[1] = (byte)'Y';
            S32(o, sub, 8, 0x18);
            return o;
        }

        [ThreadStatic] static Dictionary<string, int> pcWhy;
        static void PcWhy(string r) { if (pcWhy == null) pcWhy = new Dictionary<string, int>(); pcWhy[r] = pcWhy.TryGetValue(r, out int n) ? n + 1 : 1; }

        /// <summary>The PC map's NMLL files as the 360's, in place (beta twins as for PSP maps, rooms joined, the body laid out again).
        /// Returns the converted shapes' names; failed counts the files that could not be converted.</summary>
        static List<string> PcModels(Part m, out int failed)
        {
            failed = 0;
            var done = new List<string>();
            var files = new List<Models.Inner>();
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
            string As360(string n) => Pc360.TryGetValue(Ext(n), out string e360) ? n.Substring(0, n.Length - 4) + e360 : PcTables.TryGetValue(n, out string t) ? Tables.Known[t] : n;
            string Stem(string n) { int dot = n.LastIndexOf('.'); return dot > 0 ? n.Substring(0, dot) : n; }
            // the beta's own objects and effects where it has the whole group (Twins.cs, sheet beta_mechanics), as for PSP maps
            foreach (var g in Enumerable.Range(0, files.Count).Where(i => Twins.Wanted(As360(files[i].Name))).GroupBy(i => Stem(files[i].Name), StringComparer.OrdinalIgnoreCase).ToList())
            {
                var names = g.Select(i => As360(files[i].Name)).ToList();
                bool ok = names.All(Twins.Has) && names.Where(n => n.EndsWith(".ynt", StringComparison.OrdinalIgnoreCase))
                    .All(n => Twins.TextureNames(n).All(x => Twins.TextureThere(n, x, mapTextures)));
                if (!ok) { PcWhy("group kept as the PC's (converted)"); continue; }
                foreach (int i in g) files[i] = Twins.Find(As360(files[i].Name));
                PcWhy("group taken from the beta");
            }
            foreach (var f in files)
            {
                if (f.BigEndian) continue;
                string ext = Ext(f.Name), name360 = As360(f.Name);
                bool table = PcTables.TryGetValue(f.Name, out string pspName);
                try
                {
                    List<KeyValuePair<int, int>> ptrs;
                    byte[] bytes;
                    if (table)
                    {
                        var t = new Models.Inner { Name = pspName, Bytes = f.Bytes, Ptrs = f.Ptrs };
                        Tables.Pc = true;
                        try { bytes = Tables.Convert(t, out ptrs); } finally { Tables.Pc = false; }
                        Tables.Check(name360, bytes, ptrs);
                    }
                    else if (ext == ".xnj") bytes = PcYnj(f, out ptrs);
                    else if (ext == ".xnt") bytes = PcYnt(f, out ptrs);
                    else if (ext == ".dat") bytes = PcDat(f, out ptrs);
                    else if (ext == ".xnm" || ext == ".xnv" || ext == ".xna") { bytes = Anim.Convert(f, out ptrs); Anim.Check(bytes, ptrs); }
                    else { PcWhy("left as it is: " + ext); continue; }
                    f.Name = name360; f.Bytes = bytes; f.Ptrs = ptrs; f.BigEndian = true;
                    f.Lead = (byte[])f.Lead.Clone();
                    string ext360 = Ext(name360);
                    if (ext360.Length == 4 && ext360 != ".rel" && ext360 != ".dat") Encoding.ASCII.GetBytes(ext360.Substring(1).ToUpperInvariant()).CopyTo(f.Lead, 0);
                    f.Sub = PcInfo(f.Sub);
                    if (ext == ".xnj") done.Add(name360);
                    PcWhy("converted " + ext);
                }
                catch (Exception x) { failed++; PcWhy("not converted: " + f.Name + ": " + x.Message); }
            }
            // the rooms as one shape, as the 360's field maps are (Rooms.cs, sheet join_rooms)
            if (JoinRooms)
            {
                var drop = Rooms.Join(files, out string note);
                if (drop == null && note != null) PcWhy("rooms left apart: " + note);
                if (drop != null)
                {
                    PcWhy("rooms joined into one" + (note != null ? ": " + note : ""));
                    foreach (var f in files.Where(x => x.Name.StartsWith(Rooms.Joined + ".")))
                        f.Sub = Models.InfoSub(f.Sub, "NYIF", f.Bytes.Length, f.Ptrs.Count);
                    foreach (int i in drop.OrderByDescending(x => x)) { done.Remove(files[i].Name); files.RemoveAt(i); m.Entries.RemoveAt(i); }
                    done.RemoveAll(n => n.Length == 8 && char.IsDigit(n[0]) && n.EndsWith(".ynj"));
                    done.Add(Rooms.Joined + ".ynj");
                }
            }
            // lay the body out again (files on 0x20 bytes), each file's pointers with it
            var body = new MemoryStream();
            var table2 = new List<uint>();
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                while (body.Length % 0x20 != 0) body.WriteByte(0);
                int pos = (int)body.Length;
                var b = (byte[])f.Bytes.Clone();
                var fields = f.Ptrs.OrderBy(x => x.Key).ToList();
                foreach (var p in fields) { uint v = (uint)(pos + p.Value); if (f.BigEndian) Be(b, p.Key, v); else BitConverter.GetBytes(v).CopyTo(b, p.Key); }
                body.Write(b, 0, b.Length);
                var e = m.Entries[i];
                e.Name = new byte[0x20];
                Encoding.ASCII.GetBytes(f.Name.Length > 0x1F ? f.Name.Substring(0, 0x1F) : f.Name).CopyTo(e.Name, 0);
                e.Lead = f.Lead; e.Sub = f.Sub;
                e.Nums = new[] { (uint)pos, (uint)b.Length, (uint)(table2.Count * 4), (uint)(fields.Count * 4) };
                foreach (var p in fields) table2.Add((uint)(pos + p.Key));
            }
            while (body.Length % 0x20 != 0) body.WriteByte(0);
            m.Body = body.ToArray();
            m.Ptrs = table2.ToArray();
            return done;
        }

        /// <summary>A PC map package as the 360's, read back with the viewers' reader: the same names and bodies, every converted shape with
        /// triangles, every texture read. Returns null and why when something did not convert.</summary>
        static byte[] PcMap(byte[] d, Dictionary<string, object> said)
        {
            pcWhy = new Dictionary<string, int>();
            if (Encoding.ASCII.GetString(d, 0, 4) != "NMLL") throw new Exception("not a PC package");
            var m = ReadPart(d, 0, 0);
            Part t = null;
            if (m.End + 4 <= d.Length && Encoding.ASCII.GetString(d, m.End, 4) == "TMLL") t = ReadPart(d, m.End, m.Key);
            mapTextures = new HashSet<string>(t != null ? t.Entries.Select(NameOf) : Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var shapes = PcModels(m, out int failed);
            byte[] ot = t != null ? WritePart(t, m.Key, null) : new byte[0];
            var nums = t != null ? new[] { (uint)A(0x20 + 0x60 * t.Entries.Count), (uint)t.Body.Length, 0u, (uint)t.Entries.Count } : new uint[4];
            var om = WritePart(m, m.Key, nums);
            var all = new byte[om.Length + ot.Length];
            om.CopyTo(all, 0); ot.CopyTo(all, om.Length);
            // read back
            var back = Nbl.Read(all);
            bool same = back.Files.Select(f => f.Name).SequenceEqual(m.Entries.Select(NameOf)) && back.Body.SequenceEqual(m.Body);
            int texRead = 0;
            if (same && t != null)
            {
                var bt = Nbl.Read(all, om.Length, m.Key, false);
                same = bt.Files.Select(f => f.Name).SequenceEqual(t.Entries.Select(NameOf)) && bt.Body.SequenceEqual(t.Body);
                texRead = Model.LoadTextures(all, m.Key).Count;
            }
            var tex = t != null ? Model.LoadTextures(all, m.Key) : new List<Texture>();
            int ok = 0, empty = 0, bad = 0, tris = 0;
            foreach (var name in shapes)
            {
                var fj = back.Files.FirstOrDefault(x => x.Name == name);
                if (fj == null) { bad++; continue; }
                try { var mm = Model.LoadShape(back, fj, Model.TexList(back, name), tex); if (mm.Tris.Count > 0) { ok++; tris += mm.Tris.Count; } else empty++; }
                catch (Exception x) { bad++; PcWhy("shape not read back: " + name + ": " + x.Message); }
            }
            said["files"] = m.Entries.Count; said["textures"] = t?.Entries.Count ?? 0; said["textures_read_back"] = texRead;
            said["shapes_read_back"] = ok; said["shapes_without_triangles"] = empty; said["shapes_not_read"] = bad; said["triangles"] = tris;
            said["not_converted"] = failed; said["read_back_same"] = same;
            said["notes"] = pcWhy.OrderBy(kv => kv.Key).Select(kv => kv.Key + (kv.Value > 1 ? " x" + kv.Value : "")).ToArray();
            return same && failed == 0 && bad == 0 ? all : null;
        }

        /// <summary>The PC source's maps (its row's maps: area code + number) converted into DATA/&lt;out&gt;/Scene|Scene2 and copied beside the game's
        /// maps under their own names (the folder from map_install by area), never over a file the game has; DATA/&lt;out&gt;/maps.json lists them.
        /// A map whose number another game's map has there already goes in under the row's "renumber" one (Renumber, added 2026-12-24).</summary>
        static Dictionary<string, object> ImportPc(Dictionary<string, object> src, string game, bool dry, object[] installRows)
        {
            string input = ((string)src["input"]).Replace('/', Path.DirectorySeparatorChar);
            if (!Path.IsPathRooted(input)) input = Path.Combine(game, input);
            string data = Path.Combine(game, "DATA"), outDir = Path.Combine(data, (string)src["out"]);
            var folderOf = installRows.Cast<Dictionary<string, object>>().GroupBy(r => r["game_area"].ToString()).ToDictionary(g => g.Key, g => g.First()["folder"].ToString());
            string listPath = Path.Combine(outDir, "maps.json");
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var before = File.Exists(listPath) ? ((object[])((Dictionary<string, object>)ser.DeserializeObject(File.ReadAllText(listPath)))["maps"]).Cast<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
            var ours = new HashSet<string>(before.Select(o => Path.Combine(data, (string)o["folder"], (string)o["name"] + ".nbl")), StringComparer.OrdinalIgnoreCase);
            var list = new List<Dictionary<string, object>>();
            var said = new Dictionary<string, object>();
            var renumber = Renumber(src);
            foreach (string code in ((object[])src["maps"]).Cast<string>())
            {
                string hash = PcFileName("xf_sn_" + code + "_00.nbl"), name = "xf_sn_" + (renumber.TryGetValue(code, out string free) ? free : code) + "_00", file = name + ".nbl", area = code.Substring(0, 2);
                var one = new Dictionary<string, object> { { "pc_file", hash } };
                said[code] = one;
                string from = Path.Combine(input, hash);
                if (!File.Exists(from)) { one["result"] = "not in the PC's DATA"; continue; }
                if (!folderOf.TryGetValue(area, out string folder)) { one["result"] = "no map_install row for area " + area; continue; }
                string to = Path.Combine(data, folder, file);
                if (File.Exists(to) && !ours.Contains(to)) { one["result"] = "the game has its own " + folder + "/" + file + ": left alone"; continue; }
                byte[] all;
                try { all = PcMap(File.ReadAllBytes(from), one); }
                catch (Exception x) { one["result"] = "not converted: " + x.Message; continue; }
                if (all == null) { one["result"] = "not converted (see its notes)"; continue; }
                string kept = Path.Combine(outDir, folder, file);
                if (!dry)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(kept));
                    File.WriteAllBytes(kept, all);
                    File.WriteAllBytes(to, all);
                }
                one["result"] = (dry ? "would install " : "installed ") + folder + "/" + file + " (" + all.Length + " bytes)";
                list.Add(new Dictionary<string, object> { { "name", name }, { "folder", folder }, { "area", area }, { "size", all.Length }, { "pc_file", hash }, { "sha1", Sha1(all) } });
                if (free != null) list.Last()["own_name"] = "xf_sn_" + code + "_00";
            }
            if (!dry)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(listPath, ser.Serialize(new Dictionary<string, object> {
                    { "about", "Maps the DLC Importer converted from " + src["name"] + " (the PC's little-endian packages, as the 360's) into DATA/Scene and DATA/Scene2 under their own names; a copy of each is kept here; the game's own files are never replaced." },
                    { "maps", before.Where(o => !list.Any(n => (string)n["name"] == (string)o["name"])).Concat(list).ToList() } }), new UTF8Encoding(false));
            }
            said["maps_installed"] = list.Count;
            return said;
        }

        /// <summary>A source row's "renumber" (added 2026-12-24): its maps whose number another game's map already has in the game's folders, each with the
        /// free number it gets here (sn8010 -> sn9010). Before it, such a map was left out and its missions played on the other game's map.</summary>
        internal static Dictionary<string, string> Renumber(Dictionary<string, object> src) => src.TryGetValue("renumber", out var r) && r is Dictionary<string, object> d
            ? d.ToDictionary(kv => kv.Key, kv => (string)kv.Value) : new Dictionary<string, string>();

        /// <summary>--compare-pc: maps the PC and the 360 both have, converted and set beside the 360's own, file by file (pointers moved to the
        /// file's start): how many come out the same. Writes nothing.</summary>
        static Dictionary<string, object> ComparePc(Dictionary<string, object> src, string game, int count)
        {
            string input = ((string)src["input"]).Replace('/', Path.DirectorySeparatorChar);
            if (!Path.IsPathRooted(input)) input = Path.Combine(game, input);
            string data = Path.Combine(game, "DATA");
            var tally = new SortedDictionary<string, int>();
            void Add(string k) => tally[k] = tally.TryGetValue(k, out int n) ? n + 1 : 1;
            int maps = 0;
            var saveTwins = JoinRooms;
            JoinRooms = false;          // compare shapes room by room
            foreach (var folder in new[] { "Scene", "Scene2" })
                foreach (var file in Directory.GetFiles(Path.Combine(data, folder), "xf_sn_*.nbl").OrderBy(f => f, StringComparer.Ordinal))
                {
                    if (maps >= count) break;
                    string from = Path.Combine(input, PcFileName(Path.GetFileName(file)));
                    if (!File.Exists(from)) continue;
                    maps++;
                    var x = Nbl.Read(File.ReadAllBytes(file));
                    var xs = x.Files.GroupBy(f => f.Name).ToDictionary(g => g.Key, g => g.First());
                    var d = File.ReadAllBytes(from);
                    var m = ReadPart(d, 0, 0);
                    var files = new List<Models.Inner>();
                    foreach (var e in m.Entries)
                    {
                        int pos = (int)e.Nums[0], size = (int)e.Nums[1], pi = (int)e.Nums[2] / 4, pn = (int)e.Nums[3] / 4;
                        var f = new Models.Inner { Name = NameOf(e), Lead = e.Lead, Sub = e.Sub, Bytes = Sub(m.Body, pos, size) };
                        for (int k = pi; k < pi + pn && k < m.Ptrs.Length; k++)
                        { int field = (int)m.Ptrs[k] - pos; if (field >= 0 && field + 4 <= f.Bytes.Length) f.Ptrs.Add(new KeyValuePair<int, int>(field, (int)U32(m.Body, (int)m.Ptrs[k]) - pos)); }
                        files.Add(f);
                    }
                    foreach (var f in files)
                    {
                        string ext = Ext(f.Name);
                        string n360 = Pc360.TryGetValue(ext, out string e3) ? f.Name.Substring(0, f.Name.Length - 4) + e3 : PcTables.TryGetValue(f.Name, out string tn) ? Tables.Known[tn] : f.Name;
                        if (!xs.TryGetValue(n360, out var xe)) continue;
                        byte[] mine; List<KeyValuePair<int, int>> ptrs;
                        try
                        {
                            if (PcTables.TryGetValue(f.Name, out string psp)) { Tables.Pc = true; try { mine = Tables.Convert(new Models.Inner { Name = psp, Bytes = f.Bytes, Ptrs = f.Ptrs }, out ptrs); } finally { Tables.Pc = false; } }
                            else if (ext == ".xnj") mine = PcYnj(f, out ptrs);
                            else if (ext == ".xnt") mine = PcYnt(f, out ptrs);
                            else if (ext == ".dat") mine = PcDat(f, out ptrs);
                            else if (ext == ".xnm" || ext == ".xnv" || ext == ".xna") mine = Anim.Convert(f, out ptrs);
                            else continue;
                        }
                        catch { Add(ext + " error"); continue; }
                        // pointer fields left out of the comparison (they hold places in each package's own body)
                        mine = (byte[])mine.Clone();
                        var theirs = Sub(x.Body, xe.Pos, xe.Size);
                        foreach (var p in ptrs) { if (p.Key + 4 <= mine.Length) Be(mine, p.Key, 0); if (p.Key + 4 <= theirs.Length) Be(theirs, p.Key, 0); }
                        bool differs = theirs.Length == mine.Length && !theirs.SequenceEqual(mine);
                        Add(ext + (theirs.Length != mine.Length ? " other size" : differs ? " differs" : " same"));
                        if (differs && Environment.GetEnvironmentVariable("DLCI_DIFF") == ext && tally[ext + " differs"] <= 6)
                            Console.Error.WriteLine(Path.GetFileName(file) + " " + f.Name + ": " + string.Join(" ", Enumerable.Range(0, mine.Length / 4).Where(w => Bin.Be32(mine, 4 * w) != Bin.Be32(theirs, 4 * w)).Take(6)
                                .Select(w => (4 * w).ToString("x") + " pc " + BitConverter.ToString(f.Bytes, 4 * w, 4).Replace("-", "") + " mine " + Bin.Be32(mine, 4 * w).ToString("x8") + " 360 " + Bin.Be32(theirs, 4 * w).ToString("x8"))));
                    }
                }
            JoinRooms = saveTwins;
            return new Dictionary<string, object> { { "maps", maps }, { "files", tally } };
        }
    }
}
