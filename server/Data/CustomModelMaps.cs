using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace PsuServer.Data
{
    /// <summary>
    /// Level Editor models in the game (added 2026-12-22). A mission's "models" rows name low-poly packages (DATA\Custom Models\ob_cus_*.nbl, the
    /// Level Editor's Convert to low poly: an NMLB with ob_cus_*.ynt and .ynj, a TMLB with their .xvr). The game takes a map object's model only
    /// from the map's own scene file: the zone archive (020F) is searched for set_r#.rel, script.bin, text.bin, texlist.ynt and the enemy file and
    /// nothing else (82308610), while obj_param.ynr and the object models come from the land unit's archive (82260A70 -> 82223BC8 -> 822235E8),
    /// which is the scene NBL the game opened from DATA\Scene or Scene2 (822608C8; its other slot, +0x7C, is only ever zeroed). There the models
    /// are the ones nbl_obj_unit_filelist.rel lists ("nbl_" + "obj_unit" + "_filelist.rel", 825ECDA0; 82221B98: list 0 the .ynj, at most 0x80, list 1
    /// their .ynt in the same order, list 3 .yna, 4 .ynm, 0xB .ynv), and an obj_param row names its model by name (entry +0 -> +8).
    ///
    /// So a block with models plays in a copy of its map under a free map number (xf_sn_&lt;area&gt;&lt;number&gt;_00.nbl beside the original, which is
    /// never changed): the packages' .ynj/.ynt added to its NMLB and their pictures to its TMLB, both names appended to the filelist's lists 0 and 1,
    /// and one obj_param row a model, cloned from the beta's own prop ob_uxx_sd0_barrel01 (xf_sn_cg9012_00 row 3096: its blocks copied, its name
    /// pointing at the model's), numbered from 3900 up in the scenery range (sheets/map_objects.json: TObjUnbreak, model = row - 3000). Changed
    /// files go to the end of the body with their pointers (the old bytes stay, unused); the copy is written keyed and PRS-compressed like the game's
    /// own (as the DLC Importer's MapMerge, whose cg8116 copy loaded in game), then read back. DATA\Custom Models\maps.json keeps which copy is
    /// which, so numbers stay from run to run and only copies this wrote are ever replaced.
    /// </summary>
    public static class CustomModelMaps
    {
        public const string FolderName = "Custom Models", RegistryName = "maps.json";
        const string TemplateMap = "xf_sn_cg9012_00", TemplateModel = "ob_uxx_sd0_barrel01";
        const int FirstRow = 3900, LastRow = 3999, SceneryBase = 3000, MaxModels = 0x80, ListModels = 0, ListTextures = 1;
        const int EntrySize = 0x14, TocSize = 8;

        /// <summary>Where copies are written (null: the game's DATA folder itself). Tests point it elsewhere.</summary>
        public static string WriteTo;

        /// <summary>A copy made for a block: its file name (no .nbl), its map number, and each model's obj_param row.</summary>
        public sealed class Made { public string File, Folder; public int MapId; public Dictionary<string, int> Rows = new Dictionary<string, int>(); public string Path; }

        /// <summary>A model a block places: its name in the game (ob_cus_...) and its package.</summary>
        public sealed class Model { public string GameName, Package; }

        static readonly object gate = new object();
        static readonly Dictionary<string, Made> madeThisRun = new Dictionary<string, Made>();

        /// <summary>The copies made since the server started (the content share lists them).</summary>
        public static List<Made> Copies() { lock (gate) return madeThisRun.Values.ToList(); }

        static readonly HashSet<string> usedThisLoad = new HashSet<string>();

        /// <summary>A mission load starts: the copies it asks for are noted, so Prune can take away the ones no mission uses any more (added 2026-12-22).</summary>
        public static void BeginLoad() { lock (gate) usedThisLoad.Clear(); }

        /// <summary>
        /// After a whole mission load: each copy in maps.json that no loaded mission asked for (its mission deleted, disabled or its models changed) is
        /// deleted with its row (added 2026-12-22). Only files maps.json names, in Scene or Scene2, are ever deleted; the game's own maps are never touched.
        /// </summary>
        public static int Prune(string dataDir)
        {
            if (dataDir == null) return 0;
            lock (gate)
            {
                var reg = ReadRegistry(dataDir);
                var gone = reg.Where(x => !usedThisLoad.Contains(S(x, "key"))).ToList();
                if (gone.Count == 0) return 0;
                foreach (var x in gone)
                {
                    string folder = S(x, "folder"), name = S(x, "name");
                    if ((folder == "Scene" || folder == "Scene2") && System.Text.RegularExpressions.Regex.IsMatch(name, @"^xf_sn_[a-z]{2}\d{4}_00$"))
                    {
                        string path = System.IO.Path.Combine(WriteTo ?? dataDir, folder, name + ".nbl");
                        try { if (File.Exists(path)) File.Delete(path); } catch (Exception e) { Log.Warn("custom models: couldn't delete " + path + " (" + e.Message + ")"); continue; }
                    }
                    reg.Remove(x);
                    madeThisRun.Remove(S(x, "key"));
                    Log.Info("custom models: took away " + folder + "\\" + name + ".nbl (no mission uses it any more)");
                }
                WriteRegistry(dataDir, reg);
                return gone.Count;
            }
        }

        /// <summary>A package's path: as saved when it is there, else the same file name in DATA\Custom Models (the mission made on another PC).</summary>
        public static string FindPackage(string dataDir, string saved)
        {
            if (string.IsNullOrEmpty(saved) || !saved.EndsWith(".nbl", StringComparison.OrdinalIgnoreCase)) return null;
            if (File.Exists(saved)) return saved;
            string here = dataDir == null ? null : System.IO.Path.Combine(dataDir, FolderName, System.IO.Path.GetFileName(saved));
            return here != null && File.Exists(here) ? here : null;
        }

        /// <summary>
        /// The copy of map sourceFile holding these models, made (or reused when its sources haven't changed). Throws with the reason when it can't be.
        /// </summary>
        public static Made For(string dataDir, string sourceFile, IList<Model> models)
        {
            if (dataDir == null) throw new Exception("the game's DATA folder isn't known");
            var list = models.GroupBy(x => x.GameName).Select(g => g.First()).OrderBy(x => x.GameName, StringComparer.Ordinal).ToList();
            // by what the models are, not only their names: two players' missions may each have an ob_cus_tree of their own (added 2026-12-24)
            string key = sourceFile + "|" + string.Join(",", list.Select(x => x.GameName + ":" + Mark(x.Package)));
            lock (gate)
            {
                usedThisLoad.Add(key);
                if (madeThisRun.TryGetValue(key, out var done)) return done;
                string src = new[] { "Scene", "Scene2" }.Select(f => System.IO.Path.Combine(dataDir, f, sourceFile + ".nbl")).FirstOrDefault(File.Exists)
                    ?? throw new Exception(sourceFile + " isn't in the game's DATA\\Scene or Scene2");
                string folder = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(src)), area = sourceFile.Substring(6, 2);
                var reg = ReadRegistry(dataDir);
                var row = reg.FirstOrDefault(x => S(x, "key") == key);
                int number = row != null ? Convert.ToInt32(row["number"]) : FreeNumber(dataDir, area, reg);
                string name = "xf_sn_" + area + number.ToString("0000") + "_00";
                string outDir = System.IO.Path.Combine(WriteTo ?? dataDir, folder), path = System.IO.Path.Combine(outDir, name + ".nbl");
                string stamp = Stamp(src, list);
                var made = new Made { File = name, Folder = folder, MapId = number, Path = path };
                byte[] bytes = null;
                if (row != null && S(row, "stamp") == stamp && File.Exists(path))
                {
                    // as written before: its rows again from the file itself
                    bytes = File.ReadAllBytes(path);
                    foreach (var kv in RowsIn(bytes)) if (list.Any(m => m.GameName == kv.Value)) made.Rows[kv.Value] = kv.Key;
                    if (made.Rows.Count != list.Count) bytes = null;
                }
                if (bytes == null)
                {
                    if (File.Exists(path) && row == null) throw new Exception(path + " is there already and isn't one of ours");
                    made.Rows.Clear();
                    bytes = Build(File.ReadAllBytes(src), Template(dataDir), list, made.Rows);
                    Directory.CreateDirectory(outDir);
                    string fresh = path + ".writing";
                    File.WriteAllBytes(fresh, bytes);
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(fresh, path);
                    reg.RemoveAll(x => S(x, "key") == key);
                    reg.Add(new Dictionary<string, object> { ["key"] = key, ["source"] = sourceFile, ["name"] = name, ["folder"] = folder, ["number"] = number, ["stamp"] = stamp,
                        ["models"] = list.Select(m => m.GameName + " " + made.Rows[m.GameName]).ToList() });
                    WriteRegistry(dataDir, reg);
                    Log.Info("custom models: wrote " + folder + "\\" + name + ".nbl (" + sourceFile + " with " + string.Join(", ", list.Select(m => m.GameName + " row " + made.Rows[m.GameName])) + ", " + bytes.Length + " bytes)");
                }
                return madeThisRun[key] = made;
            }
        }

        static string Mark(string package)
        {
            using (var h = SHA256.Create()) using (var f = File.OpenRead(package)) return BitConverter.ToString(h.ComputeHash(f), 0, 6).Replace("-", "").ToLowerInvariant();
        }

        static string S(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v) : "";

        static List<Dictionary<string, object>> ReadRegistry(string dataDir)
        {
            string f = System.IO.Path.Combine(WriteTo ?? dataDir, FolderName, RegistryName);
            try
            {
                if (!File.Exists(f)) return new List<Dictionary<string, object>>();
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(f));
                return (d != null && d.TryGetValue("maps", out var m) && m is System.Collections.ArrayList a ? a.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>());
            }
            catch (Exception e) { Log.Warn("custom models: " + f + " unreadable (" + e.Message + "), numbering anew"); return new List<Dictionary<string, object>>(); }
        }

        static void WriteRegistry(string dataDir, List<Dictionary<string, object>> reg)
        {
            string dir = System.IO.Path.Combine(WriteTo ?? dataDir, FolderName);
            Directory.CreateDirectory(dir);
            File.WriteAllText(System.IO.Path.Combine(dir, RegistryName), new JavaScriptSerializer().Serialize(new Dictionary<string, object> {
                ["about"] = "Map copies the server made for Level Editor models (server/Data/CustomModelMaps.cs): name = the copy in DATA\\<folder>, source = the game's own map it was copied from (never changed), models = each model and its obj_param row. Only these files are ever replaced.",
                ["maps"] = reg }), new UTF8Encoding(false));
        }

        /// <summary>A map number with no file in Scene or Scene2 for this area and none of ours, counted down from 9999 (the DLC Importer counts up from its own first numbers).</summary>
        static int FreeNumber(string dataDir, string area, List<Dictionary<string, object>> reg)
        {
            for (int n = 9999; n >= 1000; n--)
            {
                string name = "xf_sn_" + area + n.ToString("0000") + "_00";
                if (reg.Any(x => S(x, "name") == name)) continue;
                if (new[] { "Scene", "Scene2" }.Any(f => File.Exists(System.IO.Path.Combine(dataDir, f, name + ".nbl")) || (WriteTo != null && File.Exists(System.IO.Path.Combine(WriteTo, f, name + ".nbl"))))) continue;
                return n;
            }
            throw new Exception("no free map number for area " + area);
        }

        static string Stamp(string src, IList<Model> list)
        {
            var sb = new StringBuilder();
            var fi = new FileInfo(src);
            sb.Append(fi.Length).Append(' ').Append(fi.LastWriteTimeUtc.Ticks);
            using (var sha = SHA256.Create())
                foreach (var m in list) sb.Append(' ').Append(m.GameName).Append(':').Append(string.Concat(sha.ComputeHash(File.ReadAllBytes(m.Package)).Take(8).Select(b => b.ToString("x2"))));
            return sb.ToString();
        }

        // ================================================================ the archive

        sealed class Entry { public byte[] Lead, Name, Sub; public uint[] Nums; public string Text => Encoding.ASCII.GetString(Name).TrimEnd('\0'); }
        sealed class Part { public bool Tex; public byte[] Head; public List<Entry> Entries = new List<Entry>(); public byte[] Body; public List<uint> Ptrs = new List<uint>(); public int End; }

        static uint Be(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);
        static void Be(byte[] d, int o, uint v) { d[o] = (byte)(v >> 24); d[o + 1] = (byte)(v >> 16); d[o + 2] = (byte)(v >> 8); d[o + 3] = (byte)v; }
        static int Up(int v, int a) => (v + a - 1) & ~(a - 1);

        /// <summary>An NMLB or TMLB part at d[at], plain (Blowfish with the key, PRS undone), as the DLC Importer's Roll.Read.</summary>
        static Part Read(byte[] d, int at, uint entryKey)
        {
            var p = new Part { Tex = d[at] == (byte)'T' };
            string magic = Encoding.ASCII.GetString(d, at, 4);
            if (magic != "NMLB" && magic != "TMLB") throw new Exception("not a 360 archive part (" + magic + ")");
            int head = p.Tex ? 0x20 : 0x30;
            p.Head = new byte[head]; Array.Copy(d, at, p.Head, 0, head);
            uint hdr = Be(d, at + 8), n = Be(d, at + 12), unc = Be(d, at + 16), comp = Be(d, at + 20), ptrlen = p.Tex ? 0 : Be(d, at + 0x18);
            uint key = p.Tex ? entryKey : Be(d, at + 0x1C);
            var bf = key != 0 ? new NpcViewer.Blowfish(key, false) : null;
            for (int i = 0; i < n; i++)
            {
                int e = at + head + 0x60 * i;
                var mid = new byte[0x30]; Array.Copy(d, e + 16, mid, 0, 0x30);
                bf?.Decrypt(mid, 0x30);
                var en = new Entry { Lead = d.Skip(e).Take(16).ToArray(), Name = mid.Take(0x20).ToArray(), Sub = d.Skip(e + 0x40).Take(0x20).ToArray(), Nums = new uint[4] };
                for (int k = 0; k < 4; k++) en.Nums[k] = Be(mid, 0x20 + 4 * k);
                p.Entries.Add(en);
            }
            int dataAt = at + Up((int)hdr, 0x800), size = (int)(comp != 0 ? comp : unc);
            var raw = new byte[size]; Array.Copy(d, dataAt, raw, 0, size);
            if (bf != null && !p.Tex) bf.Decrypt(raw, raw.Length & ~7);
            p.Body = comp != 0 ? NpcViewer.Prs.Unpack(raw, (int)unc) : raw;
            p.End = at + Up(dataAt - at + size, 0x800);
            for (int i = 0; i < ptrlen / 4; i++) p.Ptrs.Add(Be(d, p.End + 4 * i));
            if (ptrlen != 0) p.End = at + Up(p.End - at + (int)ptrlen, 0x800);
            return p;
        }

        /// <summary>A part as the game's own are written: entry names and numbers in Blowfish with the key, the body PRS-compressed and, for an NMLB,
        /// Blowfish over the compressed bytes (the DLC Importer's Roll.WriteKeyed). texNumbers: an NMLB's TMLB header size, body, compressed body, count.</summary>
        static byte[] WriteKeyed(Part p, uint[] texNumbers, uint key)
        {
            int head = p.Tex ? 0x20 : 0x30, n = p.Entries.Count, hdr = head + 0x60 * n;
            var bf = key != 0 ? new NpcViewer.Blowfish(key, false) : null;
            var comp = NpcViewer.PrsPack.Pack(p.Body);
            var o = new byte[Up(hdr, 0x800)];
            Array.Copy(p.Head, o, head);
            Be(o, 8, (uint)hdr); Be(o, 12, (uint)n); Be(o, 16, (uint)p.Body.Length); Be(o, 20, (uint)comp.Length);
            if (!p.Tex) { Be(o, 0x18, (uint)(p.Ptrs.Count * 4)); Be(o, 0x1C, key); for (int i = 0; i < 4; i++) Be(o, 0x20 + 4 * i, texNumbers[i]); }
            for (int i = 0; i < n; i++)
            {
                var e = p.Entries[i];
                int at = head + 0x60 * i;
                var mid = new byte[0x30];
                Array.Copy(e.Name, 0, mid, 0, 0x20);
                for (int k = 0; k < 4; k++) Be(mid, 0x20 + 4 * k, e.Nums[k]);
                bf?.Encrypt(mid, 0x30);
                Array.Copy(e.Lead, 0, o, at, 16); Array.Copy(mid, 0, o, at + 16, 0x30); Array.Copy(e.Sub, 0, o, at + 0x40, 0x20);
            }
            if (!p.Tex) bf?.Encrypt(comp, comp.Length & ~7);
            var ms = new MemoryStream();
            ms.Write(o, 0, o.Length);
            ms.Write(comp, 0, comp.Length);
            ms.Write(new byte[Up(comp.Length, 0x800) - comp.Length], 0, Up(comp.Length, 0x800) - comp.Length);
            if (p.Ptrs.Count > 0)
            {
                var t = new byte[Up(p.Ptrs.Count * 4, 0x800)];
                for (int i = 0; i < p.Ptrs.Count; i++) Be(t, 4 * i, p.Ptrs[i]);
                ms.Write(t, 0, t.Length);
            }
            return ms.ToArray();
        }

        /// <summary>One file of a part, plain: its bytes and its pointer words' places, both counted from the file's start (pointer values too).</summary>
        sealed class Loose { public string Name; public byte[] Data; public List<int> Ptrs = new List<int>(); }

        static Loose Take(Part m, Entry e)
        {
            int pos = (int)e.Nums[0], size = (int)e.Nums[1], first = (int)e.Nums[2] / 4, count = (int)e.Nums[3] / 4;
            var f = new Loose { Name = e.Text, Data = new byte[size] };
            Array.Copy(m.Body, pos, f.Data, 0, size);
            for (int i = first; i < first + count; i++)
            {
                int at = (int)m.Ptrs[i] - pos;
                if (at < 0 || at + 4 > size) throw new Exception(f.Name + ": a pointer outside its file");
                uint v = Be(f.Data, at);
                if (v != 0) Be(f.Data, at, v - (uint)pos);
                f.Ptrs.Add(at);
            }
            return f;
        }

        /// <summary>Puts a file at the body's end (on 0x20) with its pointers, and points the entry (new or given) at it. Its NYIF sub-header's sizes follow.</summary>
        static void Put(Part m, Loose f, Entry e)
        {
            var body = new MemoryStream(); body.Write(m.Body, 0, m.Body.Length);
            while (body.Length % 0x20 != 0) body.WriteByte(0);
            int pos = (int)body.Length, ptrStart = m.Ptrs.Count * 4;
            var bytes = (byte[])f.Data.Clone();
            foreach (int at in f.Ptrs)
            {
                uint v = Be(bytes, at);
                if (v != 0) Be(bytes, at, v + (uint)pos);
                m.Ptrs.Add((uint)(pos + at));
            }
            body.Write(bytes, 0, bytes.Length);
            while (body.Length % 0x20 != 0) body.WriteByte(0);
            m.Body = body.ToArray();
            e.Nums = new[] { (uint)pos, (uint)bytes.Length, (uint)ptrStart, (uint)(f.Ptrs.Count * 4) };
            if (Encoding.ASCII.GetString(e.Sub, 0, 4) == "NYIF")
            {
                Be(e.Sub, 16, (uint)bytes.Length); Be(e.Sub, 20, (uint)bytes.Length + 0x20);
                Be(e.Sub, 24, (uint)Up(f.Ptrs.Count * 4 + 0x10, 0x10));
            }
        }

        // ================================================================ obj_param.ynr

        /// <summary>The template row: its bytes (the row's blocks, then its 0x14-byte entry last), its pointer words (each to a place in the row or a
        /// string), and which pointer is the model's name.</summary>
        sealed class RowTemplate { public byte[] Bytes; public List<(int At, int Inside, string Text)> Ptrs = new List<(int, int, string)>(); public int EntryAt, NameAt; }

        static readonly Dictionary<string, RowTemplate> templates = new Dictionary<string, RowTemplate>();

        static RowTemplate Template(string dataDir)
        {
            if (templates.TryGetValue(dataDir, out var t)) return t;
            string src = new[] { "Scene", "Scene2" }.Select(f => System.IO.Path.Combine(dataDir, f, TemplateMap + ".nbl")).FirstOrDefault(File.Exists)
                ?? throw new Exception("the template prop's map " + TemplateMap + " isn't in the game's files");
            var d = File.ReadAllBytes(src);
            var m = Read(d, 0, 0);
            var op = Take(m, m.Entries.First(e => e.Text == "obj_param.ynr"));
            return templates[dataDir] = CutRow(op, TemplateModel);
        }

        /// <summary>A C string at a file place, or null.</summary>
        static string Str(byte[] b, int at)
        {
            if (at < 0 || at >= b.Length) return null;
            int end = Array.IndexOf(b, (byte)0, at);
            if (end < 0 || end - at > 64) return null;
            for (int i = at; i < end; i++) if (b[i] < 32 || b[i] > 126) return null;
            return Encoding.ASCII.GetString(b, at, end - at);
        }

        /// <summary>The obj_param rows: {row number, entry place}, from the root {count, toc} the header's +8 names.</summary>
        static List<(int Row, int Entry)> Toc(Loose op)
        {
            int root = (int)Be(op.Data, 8), n = (int)Be(op.Data, root), toc = (int)Be(op.Data, root + 4);
            return Enumerable.Range(0, n).Select(i => ((int)Be(op.Data, toc + TocSize * i), (int)Be(op.Data, toc + TocSize * i + 4))).ToList();
        }

        static string ModelOf(Loose op, int entry)
        {
            uint first = Be(op.Data, entry);
            return first == 0 ? null : Str(op.Data, (int)Be(op.Data, (int)first + 8));
        }

        /// <summary>
        /// The row of the template model, cut out whole: from the end of the entry before it to the end of its own entry (each row's blocks come just
        /// before its entry). Checked: every pointer in it goes into it or to a string, and nothing outside it but the toc points into it.
        /// </summary>
        static RowTemplate CutRow(Loose op, string model)
        {
            var toc = Toc(op);
            var mine = toc.FirstOrDefault(x => ModelOf(op, x.Entry) == model);
            if (mine.Entry == 0) throw new Exception("the template map has no row for " + model);
            int start = toc.Where(x => x.Entry < mine.Entry).Select(x => x.Entry + EntrySize).DefaultIfEmpty(0).Max(), end = mine.Entry + EntrySize;
            var ptrs = new HashSet<int>(op.Ptrs);
            var t = new RowTemplate { Bytes = op.Data.Skip(start).Take(end - start).ToArray(), EntryAt = mine.Entry - start, NameAt = -1 };
            int nameWord = (int)Be(op.Data, mine.Entry) + 8;
            foreach (int at in op.Ptrs.Where(a => a >= start && a < end).OrderBy(a => a))
            {
                int v = (int)Be(op.Data, at);
                if (v == 0) t.Ptrs.Add((at - start, -2, null));         // a null pointer stays null
                else if (v >= start && v < end) t.Ptrs.Add((at - start, v - start, null));
                else
                {
                    string s = Str(op.Data, v) ?? throw new Exception("template row: a pointer at " + at.ToString("X") + " leaves the row and isn't a name");
                    t.Ptrs.Add((at - start, -1, s));
                    if (at == nameWord && s == model) t.NameAt = t.Ptrs.Count - 1;
                }
            }
            if (t.NameAt < 0) throw new Exception("template row: its model's name wasn't found");
            foreach (int at in op.Ptrs.Where(a => a < start || a >= end))
            {
                int v = (int)Be(op.Data, at);
                if (v >= start && v < end && v != mine.Entry) throw new Exception("template row: something outside it points into it at " + at.ToString("X"));
            }
            return t;
        }

        /// <summary>obj_param.ynr with a row a model: the template row copied with the model's name, a new toc (the old rows, then these) and root.</summary>
        static Loose AddRows(Loose op, RowTemplate t, List<(int Row, string Name)> rows)
        {
            var b = new MemoryStream(); b.Write(op.Data, 0, op.Data.Length);
            var ptrs = new List<int>(op.Ptrs);
            void Align(int a) { while (b.Length % a != 0) b.WriteByte(0); }
            void W32(int at, uint v) { var x = b.GetBuffer(); Be(x, at, v); }
            var entries = new List<(int Row, int Entry)>();
            foreach (var r in rows)
            {
                Align(4);
                var strings = new Dictionary<string, int>();
                for (int i = 0; i < t.Ptrs.Count; i++)
                {
                    if (t.Ptrs[i].Inside != -1) continue;
                    string s = i == t.NameAt ? r.Name : t.Ptrs[i].Text;
                    if (strings.ContainsKey((i == t.NameAt ? "#" : "") + s)) continue;
                    strings[(i == t.NameAt ? "#" : "") + s] = (int)b.Length;
                    var sb = Encoding.ASCII.GetBytes(s + "\0"); b.Write(sb, 0, sb.Length);
                }
                Align(0x10);
                int at = (int)b.Length;
                b.Write(t.Bytes, 0, t.Bytes.Length);
                for (int i = 0; i < t.Ptrs.Count; i++)
                {
                    var p = t.Ptrs[i];
                    uint v = p.Inside == -2 ? 0u : p.Inside >= 0 ? (uint)(at + p.Inside) : (uint)strings[(i == t.NameAt ? "#" : "") + (i == t.NameAt ? r.Name : p.Text)];
                    W32(at + p.At, v);
                    ptrs.Add(at + p.At);
                }
                entries.Add((r.Row, at + t.EntryAt));
            }
            // the toc: the old rows as they are, then the new ones; then the root
            var old = Toc(op);
            Align(0x10);
            int toc = (int)b.Length;
            foreach (var e in old.Concat(entries))
            {
                var w = new byte[8]; Be(w, 0, (uint)e.Row); Be(w, 4, (uint)e.Entry); b.Write(w, 0, 8);
                ptrs.Add((int)b.Length - 4);
            }
            int root = (int)b.Length;
            var rw = new byte[8]; Be(rw, 0, (uint)(old.Count + entries.Count)); Be(rw, 4, (uint)toc); b.Write(rw, 0, 8);
            ptrs.Add(root + 4);
            Align(0x10);
            var data = b.ToArray();
            Be(data, 8, (uint)root);
            uint after = (uint)(data.Length - 8);
            data[4] = (byte)after; data[5] = (byte)(after >> 8); data[6] = (byte)(after >> 16); data[7] = (byte)(after >> 24);     // NYR size: little-endian, as the beta's
            return new Loose { Name = op.Name, Data = data, Ptrs = ptrs };
        }

        // ================================================================ nbl_obj_unit_filelist.rel

        /// <summary>The names of one of the filelist's lists (root word k -> {count, names}).</summary>
        static List<string> ListOf(Loose fl, int k)
        {
            int root = (int)Be(fl.Data, 8), p = (int)Be(fl.Data, root + 4 * k);
            if (p == 0) return new List<string>();
            int n = (int)Be(fl.Data, p), arr = (int)Be(fl.Data, p + 4);
            return Enumerable.Range(0, n).Select(i => Str(fl.Data, (int)Be(fl.Data, arr + 4 * i))).ToList();
        }

        /// <summary>The filelist with names added to lists 0 (.ynj) and 1 (.ynt): new name arrays at its end, each list's count and array pointer changed in place.</summary>
        static Loose AddNames(Loose fl, List<string> stems)
        {
            var b = new MemoryStream(); b.Write(fl.Data, 0, fl.Data.Length);
            var ptrs = new List<int>(fl.Ptrs);
            var data0 = fl.Data;
            int root = (int)Be(data0, 8);
            var lists = new Dictionary<int, (int Block, int Count, int Arr)>();
            foreach (int k in new[] { ListModels, ListTextures })
            {
                int p = (int)Be(data0, root + 4 * k);
                if (p == 0) throw new Exception("the map's object list has no list " + k);
                lists[k] = (p, (int)Be(data0, p), (int)Be(data0, p + 4));
            }
            var names = new Dictionary<string, int>();
            foreach (var s in stems)
                foreach (var ext in new[] { ".ynj", ".ynt" })
                {
                    names[s + ext] = (int)b.Length;
                    var sb = Encoding.ASCII.GetBytes(s + ext + "\0"); b.Write(sb, 0, sb.Length);
                }
            var arrays = new Dictionary<int, int>();
            foreach (int k in new[] { ListModels, ListTextures })
            {
                while (b.Length % 4 != 0) b.WriteByte(0);
                arrays[k] = (int)b.Length;
                var l = lists[k];
                for (int i = 0; i < l.Count; i++) { var w = new byte[4]; Array.Copy(data0, l.Arr + 4 * i, w, 0, 4); b.Write(w, 0, 4); ptrs.Add((int)b.Length - 4); }
                foreach (var s in stems) { var w = new byte[4]; Be(w, 0, (uint)names[s + (k == ListModels ? ".ynj" : ".ynt")]); b.Write(w, 0, 4); ptrs.Add((int)b.Length - 4); }
            }
            while (b.Length % 0x10 != 0) b.WriteByte(0);
            var data = b.ToArray();
            foreach (int k in new[] { ListModels, ListTextures })
            {
                Be(data, lists[k].Block, (uint)(lists[k].Count + stems.Count));
                Be(data, lists[k].Block + 4, (uint)arrays[k]);           // already a pointer word
            }
            uint after = (uint)(data.Length - 8);
            data[4] = (byte)after; data[5] = (byte)(after >> 8); data[6] = (byte)(after >> 16); data[7] = (byte)(after >> 24);
            return new Loose { Name = fl.Name, Data = data, Ptrs = ptrs };
        }

        // ================================================================ the copy

        /// <summary>The map's bytes with the models added (rows: each model's obj_param row, filled in). Read back before it is returned.</summary>
        static byte[] Build(byte[] d, RowTemplate template, List<Model> models, Dictionary<string, int> rows)
        {
            var m = Read(d, 0, 0);
            uint key = Be(d, 0x1C);
            Part t = m.End + 4 <= d.Length && Encoding.ASCII.GetString(d, m.End, 4) == "TMLB" ? Read(d, m.End, key) : throw new Exception("the map has no picture part (TMLB)");
            var oldFiles = m.Entries.Select(e => (e.Text, Body: m.Body.Skip((int)e.Nums[0]).Take((int)e.Nums[1]).ToArray())).ToList();
            var opEntry = m.Entries.FirstOrDefault(e => e.Text == "obj_param.ynr") ?? throw new Exception("the map has no obj_param.ynr (no objects of its own)");
            var flEntry = m.Entries.FirstOrDefault(e => e.Text == "nbl_obj_unit_filelist.rel") ?? throw new Exception("the map has no nbl_obj_unit_filelist.rel (no object models of its own)");
            var op = Take(m, opEntry);
            var fl = Take(m, flEntry);
            var ynj = ListOf(fl, ListModels);
            var ynt = ListOf(fl, ListTextures);
            if (ynj.Count != ynt.Count || ynj.Where((x, i) => x.Substring(0, x.Length - 4) != ynt[i].Substring(0, ynt[i].Length - 4)).Any())
                throw new Exception("the map's object list doesn't pair each model with its pictures, so a model added to it could take another's");
            if (ynj.Count + models.Count > MaxModels) throw new Exception("the map would have " + (ynj.Count + models.Count) + " object models; the game loads at most " + MaxModels);
            var have = new HashSet<string>(m.Entries.Select(e => e.Text));
            var picsHave = new HashSet<string>(t.Entries.Select(e => e.Text));
            var taken = new HashSet<int>(Toc(op).Select(x => x.Row));
            int next = FirstRow;

            // 1. each package's .ynj/.ynt at the body's end, its pictures in the TMLB
            int pics = 0;
            var picNames = new List<string>();
            foreach (var model in models)
            {
                var pd = File.ReadAllBytes(model.Package);
                var pm = Read(pd, 0, 0);
                Part pt = pm.End + 4 <= pd.Length && Encoding.ASCII.GetString(pd, pm.End, 4) == "TMLB" ? Read(pd, pm.End, Be(pd, 0x1C)) : null;
                foreach (var ext in new[] { ".ynt", ".ynj" })
                {
                    var pe = pm.Entries.FirstOrDefault(e => e.Text == model.GameName + ext) ?? throw new Exception(Path.GetFileName(model.Package) + " has no " + model.GameName + ext);
                    if (have.Contains(pe.Text)) throw new Exception("the map already has a file named " + pe.Text);
                    var ne = new Entry { Lead = (byte[])pe.Lead.Clone(), Name = (byte[])pe.Name.Clone(), Sub = (byte[])pe.Sub.Clone(), Nums = new uint[4] };
                    Put(m, Take(pm, pe), ne);
                    m.Entries.Add(ne);
                    have.Add(pe.Text);
                }
                if (pt != null)
                {
                    int align = 0x20;
                    while (align < 0x800 && t.Entries.All(e => e.Nums[0] % (uint)(align * 2) == 0)) align *= 2;
                    var tb = new MemoryStream(); tb.Write(t.Body, 0, t.Body.Length);
                    foreach (var e in pt.Entries)
                    {
                        if (picsHave.Contains(e.Text)) throw new Exception("the map already has a picture named " + e.Text);
                        while (tb.Length % align != 0) tb.WriteByte(0);
                        int pos = (int)tb.Length;
                        tb.Write(pt.Body, (int)e.Nums[0], (int)e.Nums[1]);
                        var ne = new Entry { Lead = (byte[])e.Lead.Clone(), Name = (byte[])e.Name.Clone(), Sub = (byte[])e.Sub.Clone(), Nums = (uint[])e.Nums.Clone() };
                        ne.Nums[0] = (uint)pos;
                        t.Entries.Add(ne); picsHave.Add(e.Text); picNames.Add(e.Text); pics++;
                    }
                    while (tb.Length % 0x20 != 0) tb.WriteByte(0);
                    t.Body = tb.ToArray();
                }
                while (next <= LastRow && taken.Contains(next)) next++;
                if (next > LastRow) throw new Exception("no free scenery row left (" + FirstRow + "-" + LastRow + ")");
                rows[model.GameName] = next;
                taken.Add(next++);
            }

            // 2. obj_param.ynr and the filelist, changed, at the body's end; their entries point there (the old bytes stay, unused)
            Put(m, AddRows(op, template, models.Select(x => (rows[x.GameName], x.GameName)).ToList()), opEntry);
            Put(m, AddNames(fl, models.Select(x => x.GameName).ToList()), flEntry);
            for (int i = 0; i < m.Entries.Count; i++) m.Entries[i].Lead[4] = (byte)(i + 1 < m.Entries.Count ? 0x60 : 0);
            for (int i = 0; i < t.Entries.Count; i++) t.Entries[i].Lead[4] = (byte)(i + 1 < t.Entries.Count ? 0x60 : 0);
            int nameBytes = m.Entries.Sum(e => e.Text.Length + 1);          // NMLB +6: its names' bytes with their ends (the game's own maps follow it; a TMLB leaves it 0)
            m.Head[6] = (byte)(nameBytes >> 8); m.Head[7] = (byte)nameBytes;

            // 3. written as the game's own, then read back
            var wt = WriteKeyed(t, null, key);
            var wm = WriteKeyed(m, new[] { (uint)(0x20 + 0x60 * t.Entries.Count), (uint)t.Body.Length, Be(wt, 20), (uint)t.Entries.Count }, key);
            var o = new byte[wm.Length + wt.Length]; wm.CopyTo(o, 0); wt.CopyTo(o, wm.Length);
            Check(o, oldFiles, models, rows, picNames);
            return o;
        }

        /// <summary>The copy read back with the Map Viewer's archive reader: every old file the same but the two changed, the models' files, rows,
        /// list names and pictures there.</summary>
        static void Check(byte[] o, List<(string Name, byte[] Body)> oldFiles, List<Model> models, Dictionary<string, int> rows, List<string> picNames)
        {
            var back = NpcViewer.Nbl.Read(o);
            byte[] Of(string name) { var e = back.Files.FirstOrDefault(x => x.Name == name) ?? throw new Exception("read back: " + name + " missing"); var b = new byte[e.Size]; Array.Copy(back.Body, e.Pos, b, 0, e.Size); return b; }
            foreach (var (name, body) in oldFiles)
                if (name != "obj_param.ynr" && name != "nbl_obj_unit_filelist.rel" && !Of(name).SequenceEqual(body)) throw new Exception("read back: " + name + " differs");
            foreach (var mo in models) { Of(mo.GameName + ".ynj"); Of(mo.GameName + ".ynt"); }
            var got = RowsIn(o);
            foreach (var mo in models)
                if (!got.TryGetValue(rows[mo.GameName], out var n) || n != mo.GameName) throw new Exception("read back: obj_param row " + rows[mo.GameName] + " doesn't name " + mo.GameName);
            var tex = NpcViewer.Nbl.Read(o, Read(o, 0, 0).End, back.Key, decryptBody: false, namesOnly: true);
            foreach (var n in picNames) if (!tex.Files.Any(f => f.Name == n)) throw new Exception("read back: picture " + n + " missing");
        }

        static readonly Dictionary<string, (DateTime When, HashSet<int> Rows)> rowsOf = new Dictionary<string, (DateTime, HashSet<int>)>();

        /// <summary>Whether a map is in the game's DATA and its obj_param.ynr has a row (true without a DATA folder to look in, as ImportedMissions.MapInGame);
        /// read once a file version. Added 2026-12-25 for the AOTI rooms, whose exit needs the row the DLC Importer adds.</summary>
        public static bool HasRow(string file, int row)
        {
            if (ImportedMissions.DataDir == null) return true;
            string path = new[] { "Scene", "Scene2" }.Select(f => System.IO.Path.Combine(ImportedMissions.DataDir, f, file + ".nbl")).FirstOrDefault(File.Exists);
            if (path == null) return false;
            var when = File.GetLastWriteTimeUtc(path);
            lock (rowsOf)
            {
                if (rowsOf.TryGetValue(path, out var known) && known.When == when) return known.Rows.Contains(row);
                HashSet<int> rows;
                try { var m = Read(File.ReadAllBytes(path), 0, 0); rows = new HashSet<int>(Toc(Take(m, m.Entries.First(e => e.Text == "obj_param.ynr"))).Select(x => x.Row)); }
                catch (Exception e) { Log.Warn(file + ".nbl can't be read: " + e.Message); rows = new HashSet<int>(); }
                rowsOf[path] = (when, rows);
                if (!rows.Contains(row)) Log.Warn(file + ".nbl has no object row " + row + ": it isn't used");
                return rows.Contains(row);
            }
        }

        /// <summary>A map file's obj_param rows that name a model: row -> model name; and its object list must hold each name (else the row is left out).</summary>
        public static Dictionary<int, string> RowsIn(byte[] mapFile)
        {
            var m = Read(mapFile, 0, 0);
            var op = Take(m, m.Entries.First(e => e.Text == "obj_param.ynr"));
            var flE = m.Entries.FirstOrDefault(e => e.Text == "nbl_obj_unit_filelist.rel");
            var listed = flE == null ? new HashSet<string>() : new HashSet<string>(ListOf(Take(m, flE), ListModels));
            var r = new Dictionary<int, string>();
            foreach (var x in Toc(op))
            {
                string n = ModelOf(op, x.Entry);
                if (n != null && listed.Contains(n + ".ynj")) r[x.Row] = n;
            }
            return r;
        }

        /// <summary>The model names a map file's object list holds in lists 0 and 1, for checks.</summary>
        public static (List<string> Models, List<string> Pictures) ObjectList(byte[] mapFile)
        {
            var m = Read(mapFile, 0, 0);
            var fl = Take(m, m.Entries.First(e => e.Text == "nbl_obj_unit_filelist.rel"));
            return (ListOf(fl, ListModels), ListOf(fl, ListTextures));
        }
    }
}
