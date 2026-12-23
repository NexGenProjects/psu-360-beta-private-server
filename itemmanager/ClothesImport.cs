using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using NpcViewer;
using PsuServer.Data;

namespace ItemManager
{
    /// <summary>
    /// Clothes from the PSP DLC into the game (added 2026-12-06: 'Make it where we can import clothes as well', 'do all of the steps listed and
    /// continue'). MODLOG 'clothes import notes' (1)-(4):
    ///  - a clothes item 09 TT NN (TT 1 Tops / 2 Bottoms / 3 Shoes) is the row at POSITION NN of type TT's list, one row and one sex (823E3030, the
    ///    PSP's the same: its text has a line per row); it wears the pieces m_/f_ &lt;upper|lower|shoes&gt;_&lt;the row's number x 100&gt; (82352368)
    ///    (fixed 2026-12-22: the import took NN for the number, so an imported item's code named another row);
    ///  - a piece is an archive of 8 files: &lt;name&gt;_res_00.ynr (the shape: an NYOB object under 'NYR', its vertex data packed after the root, header
    ///    +0x10 LE region size, +0x14 its pointer), res_01..05.bin (the 5 color versions, 'RIZN' paletted), res_06.bin (a 16-color picture) and
    ///    nbl_&lt;name&gt;_filelist.rel; the PSP's: &lt;xx&gt;&lt;n&gt;a.unr (a NUOB under 'NUR'), b..g.bin ('RIPP', half size, RGBA palettes), its filelist;
    ///  - the game finds a piece through partsinfo.ynr (ga_tbl.nbl and ga_PlyMakeCommon.nbl: names, then 16-byte records {id, name, slot in
    ///    xf_PlyDrawResParts.afs, flags} sorted by id = kind &lt;&lt; 24 | female 0x100000 | (number / 100) &lt;&lt; 8); the PSP's partsinfo.unr gives a piece's flags;
    ///  - itemSuitParam.ynr (ga_ItemParam.nbl): per type {count, pointer}, 10-byte rows {u16 number, kind/style, flags, 0x1B male / 0x2B female, 5 bytes},
    ///    the PSP's 16-byte rows the same with 6 more bytes; new rows go at the end of the type's list, so their codes are the list's next two
    ///    positions (male, then female; added 2026-12-22).
    /// </summary>
    static class Clothes
    {
        public const string PartsAfs = "xf_PlyDrawResParts.afs", TblNbl = "ga_tbl.nbl", MakeNbl = "ga_PlyMakeCommon.nbl";
        public static readonly string[] Kinds = { "upper", "lower", "shoes" };      // clothes type 1, 2, 3
        public static readonly string[] TypeNames = { "Tops", "Bottoms", "Shoes" };
        const byte Male = 0x1B, Female = 0x2B;

        static uint Be(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
        static void SetBe(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
        static int Up(int v, int a) => (v + a - 1) & ~(a - 1);

        public static string PieceName(bool female, int type, int number) => (female ? "f_" : "m_") + Kinds[type - 1] + "_" + (number * 100).ToString("00000");
        public static uint PieceId(bool female, int type, int number) => (uint)((type - 1) << 24 | (female ? 0x100000 : 0) | (number << 8));

        // ---- reading the PSP DLC

        /// <summary>A PSP archive's files with their raw bytes, and each file's pointer fields (little-endian values, made file-relative).</summary>
        internal static List<(string Name, byte[] Data, List<KeyValuePair<int, int>> Ptrs)> PspFiles(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var nbl = NpcViewer.Nbl.Read(bytes);
            bool be = Encoding.ASCII.GetString(bytes, 0, 4) == "NMLB";
            uint U(int o) => be ? Be(bytes, o) : BitConverter.ToUInt32(bytes, o);
            int hdr = (int)U(8), unc = (int)U(16), comp = (int)U(20), ptrLen = (int)U(24);
            int dataAt = Up(hdr, 0x800), ptrAt = Up(dataAt + (comp != 0 ? comp : unc), 0x800);
            var ptrs = Enumerable.Range(0, ptrLen / 4).Select(i => (int)U(ptrAt + 4 * i)).ToList();
            var list = new List<(string, byte[], List<KeyValuePair<int, int>>)>();
            foreach (var e in nbl.Files)
            {
                var raw = new byte[e.Size]; Array.Copy(nbl.Body, e.Pos, raw, 0, Math.Min(e.Size, nbl.Body.Length - e.Pos));
                var fp = ptrs.Where(p => p >= e.Pos && p + 4 <= e.Pos + e.Size).Select(p => new KeyValuePair<int, int>(p - e.Pos, BitConverter.ToInt32(raw, p - e.Pos) - e.Pos)).ToList();
                list.Add((e.Name, raw, fp));
            }
            return list;
        }

        static Dictionary<string, string> pspPieces; static string pspPiecesFor;
        /// <summary>The PSP DLC's piece archives by piece name (the catalog's 589_ group first: its shapes match the beta's own).</summary>
        public static Dictionary<string, string> PspPieces(string game)
        {
            string catalog = Items.PspCatalog(game);
            if (catalog == null) return new Dictionary<string, string>();
            if (pspPiecesFor == catalog) return pspPieces;
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(catalog));
            foreach (Dictionary<string, object> f in (object[])root["files"])
            {
                string rel = Convert.ToString(f["path"]), name = Path.GetFileNameWithoutExtension(rel.Substring(rel.LastIndexOf('/') + 1));
                if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[mf]_(upper|lower|shoes)_\d{5}$")) continue;
                string path = Path.Combine(Path.GetDirectoryName(catalog), rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path)) continue;
                if (!found.ContainsKey(name) || rel.StartsWith("589_")) found[name] = path;
            }
            pspPieces = found; pspPiecesFor = catalog;
            return found;
        }

        /// <summary>The PSP's suit rows (16 bytes) for an item: male and female.</summary>
        /// <summary>The PSP item's own row (its code's NN is its position, added 2026-12-22) gives the piece number; the male and the female
        /// rows of that number come in together.</summary>
        static (byte[] Male, byte[] Female, int Number) PspRows(string game, int type, int position)
        {
            string catalog = Items.PspCatalog(game) ?? throw new Exception("no PSP DLC");
            var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(catalog));
            string rel = ((object[])root["files"]).Cast<Dictionary<string, object>>().Select(f => Convert.ToString(f["path"])).First(p => p.EndsWith("itemPartsParam_pack.nbl"));
            var file = PspFiles(Path.Combine(Path.GetDirectoryName(catalog), rel.Replace('/', Path.DirectorySeparatorChar))).First(f => f.Name == "itemSuitParam_pack.unr");
            var d = file.Data; var ptr = file.Ptrs.ToDictionary(p => p.Key, p => p.Value);
            int r = BitConverter.ToInt32(d, 8), cnt = BitConverter.ToInt32(d, r + 8 * (type - 1)), at = ptr.TryGetValue(r + 8 * (type - 1) + 4, out int v) ? v : BitConverter.ToInt32(d, r + 8 * (type - 1) + 4);
            byte[] m = null, w = null;
            if (position < 0 || position >= cnt) return (null, null, -1);
            int number = BitConverter.ToUInt16(d, at + 16 * position);
            for (int i = 0; i < cnt; i++)
            {
                var row = new byte[16]; Array.Copy(d, at + 16 * i, row, 0, 16);
                if (BitConverter.ToUInt16(row, 0) != number) continue;
                if (row[4] == Male && m == null) m = row; else if (row[4] == Female && w == null) w = row;
            }
            return (m, w, number);
        }

        static Dictionary<uint, uint> pspFlags;
        /// <summary>A piece's flags in the PSP's partsinfo.unr (12-byte records {id, slot, flags}).</summary>
        static uint PspFlags(string game, uint id, uint fallback)
        {
            if (pspFlags == null)
            {
                pspFlags = new Dictionary<uint, uint>();
                string catalog = Items.PspCatalog(game);
                var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(catalog));
                string rel = ((object[])root["files"]).Cast<Dictionary<string, object>>().Where(f => f.TryGetValue("inside", out var ins) && ins is object[] a && a.Any(x => Convert.ToString(x) == "partsinfo.unr")).Select(f => Convert.ToString(f["path"])).FirstOrDefault();
                if (rel != null)
                {
                    var file = PspFiles(Path.Combine(Path.GetDirectoryName(catalog), rel.Replace('/', Path.DirectorySeparatorChar))).First(f => f.Name == "partsinfo.unr");
                    var d = file.Data; int r = BitConverter.ToInt32(d, 8);
                    int arr = file.Ptrs.FirstOrDefault(p => p.Key == r).Value, cnt = BitConverter.ToInt32(d, r + 4);
                    for (int i = 0; i < cnt && arr + 12 * i + 12 <= d.Length; i++) pspFlags[BitConverter.ToUInt32(d, arr + 12 * i)] = BitConverter.ToUInt32(d, arr + 12 * i + 8);
                }
            }
            return pspFlags.TryGetValue(id, out uint f2) ? f2 : fallback;
        }

        // ---- converting a piece

        /// <summary>The PSP's shape as the beta's part .ynr: Models.Ynj, then 16 more header bytes and the vertex data moved after the root.</summary>
        static NblFile Shape(string name, byte[] raw, List<KeyValuePair<int, int>> ptrs)
        {
            var inner = new Models.Inner { Name = name, Bytes = (byte[])raw.Clone(), Ptrs = ptrs };
            Encoding.ASCII.GetBytes("NUOB").CopyTo(inner.Bytes, 0);
            var y = Models.Ynj(inner, out var yptrs);
            var (o, outPtrs) = Relayout(y, yptrs, "NYR\0");
            return new NblFile { Name = name + "_res_00.ynr", Data = o, Pointers = outPtrs };
        }

        /// <summary>A shape in Models.Ynj's layout ('NYOB', big-endian size, root, vertex data among the tables) laid out as the beta's own shapes
        /// (a part .ynr, a weapon .ynj): a 0x20 header ('magic', little-endian size, the root, the vertex region's little-endian size and pointer),
        /// the tables, the root ending on a 0x20 boundary, then the vertex data back to back.</summary>
        internal static (byte[] Data, List<int> Ptrs) Relayout(byte[] y, List<KeyValuePair<int, int>> yptrs, string magic)
        {
            int root = (int)Be(y, 8), rootEnd = root + 0x44;
            int nV = (int)Be(y, root + 24), pV = (int)Be(y, root + 28);
            var lists = new List<(int DataField, int Data, int Size)>();
            for (int k = 0; k < nV; k++)
            {
                int info = (int)Be(y, pV + 8 * k + 4);
                int stride = (int)Be(y, info + 8), count = (int)Be(y, info + 12), data = (int)Be(y, info + 16);
                lists.Add((info + 16, data, stride * count));
            }
            // the beta's parts: header (0x20), the object's tables, the root (0x44, ending on a 0x20 boundary), then the vertex data back to back;
            // Ynj leaves the vertex data among the tables, so those bytes are taken out and every offset past them moved down
            var cut = lists.Where(l => l.Data >= 0x10 && l.Data + l.Size <= root).Select(l => (Data: l.Data, Size: l.Size)).OrderBy(c => c.Data).ToList();
            int newRoot = 0x20 + (root - 0x10) - cut.Sum(c => c.Size);
            newRoot += Up(newRoot + 0x44, 0x20) - (newRoot + 0x44);
            int Map(int off)
            {
                if (off >= root) return off - root + newRoot;
                int m = off + 0x10;
                foreach (var c in cut) { if (off >= c.Data + c.Size) m -= c.Size; else if (off >= c.Data) return -1; }
                return m;
            }
            int regionAt = newRoot + 0x44, region = lists.Sum(l => l.Size);
            var o = new byte[regionAt + region];
            Array.Copy(y, 0, o, 0, 0x10);
            for (int at = 0x10; at < rootEnd;)
            {
                var inCut = cut.Where(x => at >= x.Data && at < x.Data + x.Size).ToList();
                if (inCut.Count > 0) { at = inCut[0].Data + inCut[0].Size; continue; }
                int next = at < root ? Math.Min(root, cut.Where(x => x.Data > at).Select(x => x.Data).DefaultIfEmpty(root).Min()) : rootEnd;
                Array.Copy(y, at, o, Map(at), next - at);
                at = next;
            }
            var outPtrs = new List<int>();
            var dataFields = new HashSet<int>(lists.Select(l => l.DataField));
            foreach (var p in yptrs)
            {
                int at = Map(p.Key);
                if (at < 0) continue;
                if (!dataFields.Contains(p.Key)) { int v = Map(p.Value); if (v < 0) throw new Exception("a pointer into the vertex data"); SetBe(o, at, (uint)v); }
                outPtrs.Add(at);
            }
            int put = regionAt;
            foreach (var l in lists)
            {
                Array.Copy(y, l.Data, o, put, l.Size);
                SetBe(o, Map(l.DataField), (uint)put);
                put += l.Size;
            }
            root = newRoot - 0x10;      // written below as root + 0x10
            Encoding.ASCII.GetBytes(magic).CopyTo(o, 0);
            BitConverter.GetBytes(o.Length - 8).CopyTo(o, 4);      // little-endian size, as the beta's parts
            SetBe(o, 8, (uint)(root + 0x10));
            BitConverter.GetBytes(region).CopyTo(o, 0x10);          // the vertex region: little-endian size, then its pointer
            SetBe(o, 0x14, (uint)regionAt); outPtrs.Add(0x14);
            outPtrs.Sort();
            return (o, outPtrs);
        }

        /// <summary>A PSP 'RIPP' picture as the beta's 'RIZN', twice the size each way (or the same, as the beta's own piece of that kind). Both: 0x10 header, eight u16 fields (+0x12 colours), the palette
        /// at 0x20 (PSP RGBA, beta ABGR), then {u16 kind, u16 width, u16 height, u16 bits per dot, u16 size from here, 6 zero bytes} and the dots in rows
        /// (8 bits, or 4: the PSP low nibble first, the beta high first). The PSP's little-endian, the beta's big-endian.</summary>
        public static byte[] Picture(byte[] p, byte[] like = null)
        {
            if (Encoding.ASCII.GetString(p, 0, 4) != "RIPP") throw new Exception("not a PSP picture");
            var f = Enumerable.Range(0, 8).Select(i => BitConverter.ToUInt16(p, 0x10 + 2 * i)).ToArray();
            int colors = f[1], palAt = 0x20, sub = palAt + 4 * colors, dataAt = sub + 0x10;
            int kind = BitConverter.ToUInt16(p, sub), w = BitConverter.ToUInt16(p, sub + 2), h = BitConverter.ToUInt16(p, sub + 4), bits = BitConverter.ToUInt16(p, sub + 6);
            if (bits != 4 && bits != 8) throw new Exception("a PSP picture of " + bits + " bits per dot");
            int scale = 2;      // the beta's are twice the PSP's each way, unless its own picture of that kind (like) is the PSP's size
            if (like != null && like.Length > 0x30 && Encoding.ASCII.GetString(like, 0, 4) == "RIZN")
            {
                int lc = like[0x12] << 8 | like[0x13], ls = 0x20 + 4 * lc;
                if (ls + 4 <= like.Length && (like[ls + 2] << 8 | like[ls + 3]) == w) scale = 1;
            }
            int W = w * scale, H = h * scale, bytes = W * H * bits / 8;
            var o = new byte[dataAt + bytes];
            Encoding.ASCII.GetBytes("RIZN").CopyTo(o, 0);
            SetBe(o, 4, 1); SetBe(o, 8, 7); SetBe(o, 12, (uint)o.Length);
            for (int i = 0; i < 8; i++) { o[0x10 + 2 * i] = (byte)(f[i] >> 8); o[0x11 + 2 * i] = (byte)f[i]; }
            for (int c = 0; c < colors; c++) { int at = palAt + 4 * c; o[at] = p[at + 3]; o[at + 1] = p[at + 2]; o[at + 2] = p[at + 1]; o[at + 3] = p[at]; }
            void U16(int at, int v) { o[at] = (byte)(v >> 8); o[at + 1] = (byte)v; }
            U16(sub, kind); U16(sub + 2, W); U16(sub + 4, H); U16(sub + 6, bits); U16(sub + 8, (bytes + 0x10) & 0xFFFF); U16(sub + 10, (bytes + 0x10) >> 16);
            int Dot(int x, int y) => bits == 8 ? p[dataAt + y * w + x] : (p[dataAt + (y * w + x) / 2] >> ((x & 1) * 4)) & 15;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int v = Dot(x / scale, y / scale);
                    if (bits == 8) o[dataAt + y * W + x] = (byte)v;
                    else o[dataAt + (y * W + x) / 2] |= (byte)((x & 1) == 0 ? v << 4 : v);
                }
            return o;
        }

        /// <summary>A whole PSP piece archive as the beta's, named newName (its file list from a beta piece of the same kind, the name swapped).</summary>
        public static byte[] Piece(string data, string pspPath, string newName)
        {
            var files = PspFiles(pspPath);
            var a = files.First(f => f.Name.EndsWith("a.unr"));
            var pics = files.Where(f => f.Name.EndsWith(".bin")).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();      // b.., c.., ...: tops 6, bottoms and shoes 5
            // a beta piece of the same kind with as many files: its file list (names swapped) and its pictures' size
            string kind = newName.Substring(0, newName.Length - 5);
            var afs = File.ReadAllBytes(Path.Combine(data, PartsAfs));
            List<NblFile> template = null; string oldName = null;
            foreach (var e in Afs.Read(afs).Where(e => e.Name.StartsWith(kind)))
            {
                var tb = new byte[e.Size]; Array.Copy(afs, e.Off, tb, 0, tb.Length);
                var t = Importer.ReadNbl(tb);
                if (t.Count == pics.Count + 2) { template = t; oldName = Path.GetFileNameWithoutExtension(e.Name); break; }
            }
            if (template == null) throw new Exception("the game has no " + kind.TrimEnd('_') + " piece with " + pics.Count + " pictures to follow");
            var list = new List<NblFile> { Shape(newName, a.Data, a.Ptrs) };
            for (int k = 0; k < pics.Count; k++)
            {
                var like = template.FirstOrDefault(f => f.Name.EndsWith("_res_0" + (k + 1) + ".bin"));
                list.Add(new NblFile { Name = newName + "_res_0" + (k + 1) + ".bin", Data = Picture(pics[k].Data, like?.Data) });
            }
            var rel = template.First(f => f.Name.EndsWith("_filelist.rel"));
            var rb = (byte[])rel.Data.Clone();
            var from = Encoding.ASCII.GetBytes(oldName); var to = Encoding.ASCII.GetBytes(newName);
            for (int i = 0; i + from.Length <= rb.Length; i++) if (rb.Skip(i).Take(from.Length).SequenceEqual(from)) Array.Copy(to, 0, rb, i, to.Length);
            list.Add(new NblFile { Name = "nbl_" + newName + "_filelist.rel", Data = rb, Pointers = rel.Pointers });
            return PsuServer.Data.Nbl.Pack(list);
        }

        // ---- the game's tables

        /// <summary>The ids in partsinfo.ynr (the ga_tbl copy).</summary>
        public static HashSet<uint> PieceIds(string data)
        {
            var f = Importer.ReadNbl(File.ReadAllBytes(Path.Combine(data, TblNbl))).First(x => x.Name == "partsinfo.ynr");
            var d = f.Data; int root = (int)Be(d, 8), arr = (int)Be(d, root), cnt = (int)Be(d, root + 4);
            return new HashSet<uint>(Enumerable.Range(0, cnt).Select(i => Be(d, arr + 16 * i)));
        }

        /// <summary>partsinfo.ynr with a piece added: its name after the others, its record in id order (the file written again).</summary>
        static void AddPieceInfo(NblFile f, uint id, string name, int slot, uint flags)
        {
            var d = f.Data; int root = (int)Be(d, 8), arr = (int)Be(d, root), cnt = (int)Be(d, root + 4);
            var recs = new List<(uint Id, string Name, uint Slot, uint Flags)>();
            for (int i = 0; i < cnt; i++)
            {
                int o = arr + 16 * i, np = (int)Be(d, o + 4), e = np; while (e < d.Length && d[e] != 0) e++;
                recs.Add((Be(d, o), Encoding.ASCII.GetString(d, np, e - np), Be(d, o + 8), Be(d, o + 12)));
            }
            recs.RemoveAll(r => r.Id == id);
            recs.Add((id, name + ".nbl", (uint)slot, flags));
            recs.Sort((a, b) => a.Id.CompareTo(b.Id));
            var names = recs.Select(r => r.Name).Distinct().ToList();
            int namesAt = 0x10, arrAt = Up(namesAt + names.Count * 20, 4), rootAt = arrAt + recs.Count * 16;
            var o2 = new byte[rootAt + Math.Max(16, d.Length - root)];
            Array.Copy(d, 0, o2, 0, 0x10);
            var nameAt = new Dictionary<string, int>();
            for (int i = 0; i < names.Count; i++) { nameAt[names[i]] = namesAt + 20 * i; Encoding.ASCII.GetBytes(names[i]).CopyTo(o2, namesAt + 20 * i); }
            var ptrs = new List<int>();
            for (int i = 0; i < recs.Count; i++)
            {
                int o = arrAt + 16 * i;
                SetBe(o2, o, recs[i].Id); SetBe(o2, o + 4, (uint)nameAt[recs[i].Name]); ptrs.Add(o + 4); SetBe(o2, o + 8, recs[i].Slot); SetBe(o2, o + 12, recs[i].Flags);
            }
            Array.Copy(d, root, o2, rootAt, d.Length - root);
            SetBe(o2, rootAt, (uint)arrAt); ptrs.Add(rootAt); SetBe(o2, rootAt + 4, (uint)recs.Count);
            BitConverter.GetBytes(o2.Length - 8).CopyTo(o2, 4); SetBe(o2, 8, (uint)rootAt);
            ptrs.Sort();
            f.Data = o2; f.Pointers = ptrs;
        }

        /// <summary>An AFS with one more entry (its data at the end, its name record a copy of entry 0's with the name and size set).</summary>
        static byte[] AppendAfs(byte[] d, byte[] data, string name, out int index)
        {
            var entries = Afs.Read(d);
            int n = entries.Count; index = n;
            int ntOff = BitConverter.ToInt32(d, 8 + 8 * n), ntSize = BitConverter.ToInt32(d, 12 + 8 * n);
            var names = new byte[(n + 1) * 0x30]; Array.Copy(d, ntOff, names, 0, Math.Min(ntSize, n * 0x30));
            Array.Copy(d, ntOff, names, n * 0x30, 0x30);
            var nm = new byte[32]; Encoding.ASCII.GetBytes(name).CopyTo(nm, 0); Array.Copy(nm, 0, names, n * 0x30, 32);
            BitConverter.GetBytes(data.Length).CopyTo(names, n * 0x30 + 0x2C);
            int pos = Up(8 + 8 * (n + 2), 0x800);
            var offs = new int[n + 1]; var sizes = new int[n + 1];
            for (int i = 0; i <= n; i++) { offs[i] = pos; sizes[i] = i < n ? entries[i].Size : data.Length; pos = Up(pos + sizes[i], 0x800); }
            var o = new byte[Up(pos + names.Length, 0x800)];
            Array.Copy(d, 0, o, 0, 4); BitConverter.GetBytes(n + 1).CopyTo(o, 4);
            for (int i = 0; i <= n; i++)
            {
                BitConverter.GetBytes(offs[i]).CopyTo(o, 8 + 8 * i); BitConverter.GetBytes(sizes[i]).CopyTo(o, 12 + 8 * i);
                if (i < n) Array.Copy(d, entries[i].Off, o, offs[i], sizes[i]); else Array.Copy(data, 0, o, offs[i], sizes[i]);
            }
            BitConverter.GetBytes(pos).CopyTo(o, 8 + 8 * (n + 1)); BitConverter.GetBytes(names.Length).CopyTo(o, 12 + 8 * (n + 1));
            Array.Copy(names, 0, o, pos, names.Length);
            return o;
        }

        /// <summary>itemSuitParam.ynr with rows added at the end of a type's list (its count raised; every pointer past them moved).</summary>
        static void AddSuitRows(NblFile f, int type, params byte[][] rows)
        {
            var d = f.Data; int root = (int)Be(d, 8);
            var tables = Enumerable.Range(0, 6).Select(t => ((int)Be(d, root + 8 * t), (int)Be(d, root + 8 * t + 4))).ToArray();
            int rowSize = 10, add = rows.Length * rowSize;
            var (cnt, ptr) = tables[type - 1];
            if (ptr == 0) throw new Exception("the game has no list for that clothes type");
            int insertAt = ptr + cnt * rowSize;
            var n = new byte[d.Length + add];
            Array.Copy(d, 0, n, 0, insertAt);
            for (int i = 0; i < rows.Length; i++) Array.Copy(rows[i], 0, n, insertAt + rowSize * i, rowSize);
            Array.Copy(d, insertAt, n, insertAt + add, d.Length - insertAt);
            var ptrs = new List<int>();
            foreach (int p in f.Pointers)
            {
                int q = p >= insertAt ? p + add : p;
                uint v = Be(n, q); if (v >= insertAt) SetBe(n, q, v + (uint)add);
                ptrs.Add(q);
            }
            int newRoot = root >= insertAt ? root + add : root;
            SetBe(n, 8, (uint)newRoot);
            SetBe(n, newRoot + 8 * (type - 1), (uint)(cnt + rows.Length));
            BitConverter.GetBytes(n.Length - 8).CopyTo(n, 4);
            f.Data = n; f.Pointers = ptrs;
        }

        /// <summary>The numbers a clothes type has rows for (either sex).</summary>
        static HashSet<int> SuitNumbers(byte[] d, int type)
        {
            int root = (int)Be(d, 8), cnt = (int)Be(d, root + 8 * (type - 1)), ptr = (int)Be(d, root + 8 * (type - 1) + 4);
            return new HashSet<int>(Enumerable.Range(0, cnt).Select(i => d[ptr + 10 * i] << 8 | d[ptr + 10 * i + 1]));
        }

        /// <summary>Free piece numbers of a clothes type: no rows, no pieces of that number for either sex (1-255). The item codes do not
        /// come from the number but from the list's next positions (NextCodes; added 2026-12-22).</summary>
        public static List<int> FreeNumbers(string data, int type, ISet<string> taken)
        {
            var suit = Importer.ReadNbl(File.ReadAllBytes(Path.Combine(data, Importer.ParamNbl))).First(x => x.Name == "itemSuitParam.ynr").Data;
            var rows = SuitNumbers(suit, type); var ids = PieceIds(data);
            return Enumerable.Range(1, 255).Where(nn => !rows.Contains(nn) && !ids.Contains(PieceId(false, type, nn)) && !ids.Contains(PieceId(true, type, nn))).ToList();
        }

        /// <summary>The two codes an import gets: the type's next two list positions, male then female (09 TT NN 00, NN = position, 823E3030),
        /// or null when the list is full (NN is one byte) or an item already uses one (added 2026-12-22).</summary>
        public static string[] NextCodes(string data, int type, ISet<string> taken) => NextCodes(data, type, taken, out _);

        /// <summary>NextCodes, and why there are none (added 2026-12-22): also none when itemCommonInfo.ynr can't be made to cover them (CoverCodes).</summary>
        public static string[] NextCodes(string data, int type, ISet<string> taken, out string why)
        {
            var param = Importer.ReadNbl(File.ReadAllBytes(Path.Combine(data, Importer.ParamNbl)));
            var suit = param.First(x => x.Name == "itemSuitParam.ynr").Data;
            int root = (int)Be(suit, 8), cnt = (int)Be(suit, root + 8 * (type - 1));
            why = null;
            if (cnt + 2 > 255) { why = "the " + TypeNames[type - 1] + " list is full (an itemCommonInfo group holds numbers 0-254)"; return null; }      // was 256: a group's count is one byte (added 2026-12-22)
            var codes = new[] { string.Format("09{0:X2}{1:X2}00", type, cnt), string.Format("09{0:X2}{1:X2}00", type, cnt + 1) };
            if (taken != null && codes.Any(taken.Contains)) { why = "an item already uses " + string.Join(" or ", codes.Where(taken.Contains)); return null; }
            try { CoverCodes(param.First(IsCommonInfo), codes); }      // on this copy only: says whether the import's own CoverCodes can work
            catch (Exception ex) { why = ex.Message; return null; }
            return codes;
        }

        static bool IsCommonInfo(NblFile f) => f.Name.Equals("itemCommonInfo.ynr", StringComparison.OrdinalIgnoreCase);
        static int S16(byte[] b, int o) => (short)(b[o] << 8 | b[o + 1]);
        static void SetBe16(byte[] b, int o, int v) { b[o] = (byte)(v >> 8); b[o + 1] = (byte)v; }

        /// <summary>
        /// itemCommonInfo.ynr made to cover the codes (added 2026-12-22), the rules of tools/pc_items.py's Common.extend and repair: 823E0CC8
        /// (every item the bag or a shop builds) refuses a code whose number is past its group's count (u8), and also one whose start + number
        /// reaches the entry's count (s16 at +4). root {u32 entries, u32 type table}; type table 2 bytes a type {s8 first entry, s8 variants};
        /// an entry (0x10) {u32 bytes, s16 count, s16 groups, u32 starts (s16 each), u32 counts (u8 each)}; the item's byte is
        /// bytes[starts[group - 1] + number] (the client keeps only its low 5 bits, the rarity). A short group grows at its end, padded to 4
        /// bytes with 0xC0 (the beta's own byte for most clothes, rarity 0), the groups after it move up, and the count covers every group's
        /// end, padding included. The new numbers get 0xC0 too. A missing group is refused (new client data layout).
        /// </summary>
        internal static void CoverCodes(NblFile f, IEnumerable<string> codes)
        {
            foreach (string code in codes.OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))      // the highest number first: one growth covers the lower ones
            {
                byte[] c = Enumerable.Range(0, 4).Select(i => Convert.ToByte(code.Substring(i * 2, 2), 16)).ToArray();
                var d = f.Data;
                int root = (int)Be(d, 8), typ = (int)Be(d, root + 4);
                int first = (sbyte)d[typ + (c[0] - 1) * 2], variants = (sbyte)d[typ + (c[0] - 1) * 2 + 1], v = c[3] & 0x3F;
                if (first < 0 || v >= variants) throw new Exception(code + ": itemCommonInfo has no entry for this type and variant");
                int Entry() => (int)Be(f.Data, (int)Be(f.Data, 8)) + (first + v) * 0x10;
                int e = Entry();
                int bp = (int)Be(d, e), cnt = S16(d, e + 4), ng = S16(d, e + 6), gs = (int)Be(d, e + 8), gc = (int)Be(d, e + 12), g = c[1] - 1;
                if (g < 0 || g >= ng) throw new Exception(code + ": itemCommonInfo has " + ng + " groups for this type; the Item Manager doesn't add groups");
                var starts = Enumerable.Range(0, ng).Select(i => S16(d, gs + i * 2)).ToArray();
                var counts = Enumerable.Range(0, ng).Select(i => (int)d[gc + i]).ToArray();
                int need = c[2] + 1;
                if (need > counts[g])
                {
                    if (need > 255) throw new Exception(code + ": an itemCommonInfo group holds at most 255 numbers");
                    int add = need - counts[g], pad = Up(add, 4) - add, at = bp + starts[g] + counts[g];
                    var bytes = Enumerable.Repeat((byte)0xC0, add + pad).ToArray();
                    InsertAt(f, at, bytes, e);      // the entry's own bytes pointer stays when it points at the new bytes
                    d = f.Data; e = Entry(); gs = (int)Be(d, e + 8); gc = (int)Be(d, e + 12);
                    for (int i = 0; i < ng; i++)
                        if (i != g && starts[i] >= starts[g] + counts[g]) { starts[i] += add + pad; SetBe16(d, gs + i * 2, starts[i]); }
                    counts[g] = need; d[gc + g] = (byte)need;
                    cnt += add;
                }
                int span = Enumerable.Range(0, ng).Select(i => starts[i] + counts[i]).DefaultIfEmpty(0).Max();
                SetBe16(f.Data, e + 4, Math.Max(cnt, span));
            }
        }

        /// <summary>Bytes put into a file at `at`: every pointer to `at` or past it moves (but the one at keepField when it points at `at`), as
        /// tools/pc_items.py's File.insert (added 2026-12-22).</summary>
        static void InsertAt(NblFile f, int at, byte[] data, int keepField)
        {
            var d = f.Data; int n = data.Length;
            var o = new byte[d.Length + n];
            Array.Copy(d, 0, o, 0, at); Array.Copy(data, 0, o, at, n); Array.Copy(d, at, o, at + n, d.Length - at);
            var ptrs = new List<int>();
            foreach (int p in f.Pointers)
            {
                int q = p >= at ? p + n : p;
                uint val = Be(o, q);
                if (val >= at && !(val == at && p == keepField)) SetBe(o, q, val + (uint)n);
                ptrs.Add(q);
            }
            ptrs.Sort();
            if (Be(o, 8) >= at) SetBe(o, 8, Be(o, 8) + (uint)n);
            BitConverter.GetBytes(BitConverter.ToInt32(o, 4) + n).CopyTo(o, 4);
            f.Data = o; f.Pointers = ptrs;
        }

        /// <summary>The piece number of the PSP item's own row (its code's NN is the row's position; added 2026-12-22), or -1.</summary>
        public static int PspNumber(string game, Item psp)
        {
            int type = Convert.ToInt32(psp.Number.Substring(2, 2), 16), position = Convert.ToInt32(psp.Number.Substring(4, 2), 16);
            if (type < 1 || type > 3) return -1;
            try { return PspRows(game, type, position).Number; } catch { return -1; }
        }

        /// <summary>Whether the PSP item's own number is open in the game: no rows, no pieces (the game's text often names numbers it never used).</summary>
        public static bool OwnNumberOpen(string data, int type, int number)
        {
            var suit = Importer.ReadNbl(File.ReadAllBytes(Path.Combine(data, Importer.ParamNbl))).First(x => x.Name == "itemSuitParam.ynr").Data;
            var ids = PieceIds(data);
            return number >= 1 && number <= 255 && !SuitNumbers(suit, type).Contains(number) && !ids.Contains(PieceId(false, type, number)) && !ids.Contains(PieceId(true, type, number));
        }

        /// <summary>What a PSP clothes item needs that is there: its two pieces and its two rows.</summary>
        public static string Missing(string game, Item psp)
        {
            int type = Convert.ToInt32(psp.Number.Substring(2, 2), 16), position = Convert.ToInt32(psp.Number.Substring(4, 2), 16);
            if (type < 1 || type > 3) return "only Tops, Bottoms and Shoes can be imported";
            var (m, w, number) = PspRows(game, type, position);      // the row at the code's position gives the piece number (added 2026-12-22)
            if (number < 0) return "the PSP DLC's clothes table has no row at position " + position;
            if (m == null || w == null) return "the PSP DLC's clothes table has no " + (m == null ? "male" : "female") + " row of number " + number;
            var pieces = PspPieces(game);
            var gone = new[] { false, true }.Select(f => PieceName(f, type, number)).Where(n => !pieces.ContainsKey(n)).ToList();
            if (gone.Count > 0) return "the PSP DLC lacks " + string.Join(" and ", gone);
            return null;
        }

        /// <summary>Imports a PSP clothes item at a free piece number: both pieces converted into new archive slots, both parts lists, the two
        /// rows at the end of the type's list and their two codes (male, female: the rows' positions), each named.</summary>
        public static string Import(string game, Item psp, int number, string name, int price, int sell)
        {
            if (Importer.GameRunning()) throw new Exception("close the game first (it reads these files when it starts)");
            string data = Importer.Data(game) ?? throw new Exception("the game's DATA folder wasn't found");
            int type = Convert.ToInt32(psp.Number.Substring(2, 2), 16), pspNumber = PspNumber(game, psp);
            string why = Missing(game, psp); if (why != null) throw new Exception(why);
            var taken = new HashSet<string>(Importer.ReadImported(game).Select(r => Convert.ToString(r["item"]).ToUpperInvariant()), StringComparer.OrdinalIgnoreCase);
            var codes = NextCodes(data, type, taken, out string noCodes) ?? throw new Exception("no two free codes at the end of the " + TypeNames[type - 1] + " list: " + noCodes);
            var param = Importer.ReadNbl(File.ReadAllBytes(Path.Combine(data, Importer.ParamNbl)));      // the rows and itemCommonInfo first, so a refusal writes nothing (added 2026-12-22)
            var (pm, pw, _) = PspRows(game, type, Convert.ToInt32(psp.Number.Substring(4, 2), 16));
            byte[] Row(byte[] r) { var b = new byte[10]; b[0] = (byte)(number >> 8); b[1] = (byte)number; b[2] = r[2]; b[3] = r[3]; b[4] = r[4]; Array.Copy(r, 6, b, 5, 5); return b; }
            AddSuitRows(param.First(x => x.Name == "itemSuitParam.ynr"), type, Row(pm), Row(pw));
            CoverCodes(param.First(IsCommonInfo), codes);      // added 2026-12-22: the client refuses a code itemCommonInfo doesn't cover (823E0CC8)
            foreach (var f in new[] { PartsAfs, TblNbl, MakeNbl, Importer.ParamNbl, Importer.TextNbl }) Importer.BackupFile(data, f);
            var pieces = PspPieces(game);
            var afs = File.ReadAllBytes(Path.Combine(data, PartsAfs));
            var tbl = Importer.ReadNbl(File.ReadAllBytes(Path.Combine(data, TblNbl)));
            var make = Importer.ReadNbl(File.ReadAllBytes(Path.Combine(data, MakeNbl)));
            foreach (bool female in new[] { false, true })
            {
                string newName = PieceName(female, type, number);
                var archive = Piece(data, pieces[PieceName(female, type, pspNumber)], newName);
                afs = AppendAfs(afs, archive, newName + ".nbl", out int slot);
                uint id = PieceId(female, type, number), flags = PspFlags(game, PieceId(female, type, pspNumber), female ? 0x4001Eu : 0x1Du);
                AddPieceInfo(tbl.First(x => x.Name == "partsinfo.ynr"), id, newName, slot, flags);
                AddPieceInfo(make.First(x => x.Name == "partsinfo.ynr"), id, newName, slot, flags);
            }
            var texts = Importer.ReadNbl(File.ReadAllBytes(Path.Combine(data, Importer.TextNbl)));
            File.WriteAllBytes(Path.Combine(data, PartsAfs), afs);
            File.WriteAllBytes(Path.Combine(data, TblNbl), PsuServer.Data.Nbl.Pack(tbl));
            File.WriteAllBytes(Path.Combine(data, MakeNbl), PsuServer.Data.Nbl.Pack(make));
            File.WriteAllBytes(Path.Combine(data, Importer.ParamNbl), PsuServer.Data.Nbl.Pack(param));
            foreach (string item in codes)      // one code per row: male at the list's old end, female after it (added 2026-12-22)
            {
                Importer.Rename(game, item, name);
                Importer.AddImportedRow(game, item, name, "Clothes", TypeNames[type - 1], price, sell, psp.Where);
            }
            return name + " is in the game as " + codes[0] + " (male) and " + codes[1] + " (female) (" + TypeNames[type - 1] + ", pieces " + PieceName(false, type, number) + " and "
                + PieceName(true, type, number) + "). Rebuild sheets/clothes_suits.json (look.py --sheet) for the dressing room; the private server knows it from its next start.";
        }
    }

    /// <summary>The clothes Import window: the PSP item, its name, a free number, price.</summary>
    sealed class ClothesImportForm : Form
    {
        static readonly Color Back = Color.FromArgb(30, 30, 36), PanelBack = Color.FromArgb(42, 42, 50), Ink = Color.FromArgb(220, 220, 230);
        public string Result;

        public ClothesImportForm(string game, Item psp, List<Item> gameItems)
        {
            Text = "Import clothes into the game: " + psp.Name;
            Width = 760; Height = 330; StartPosition = FormStartPosition.CenterParent;
            BackColor = Back; ForeColor = Ink; Font = new Font("Segoe UI", 9.5f);
            int type = Convert.ToInt32(psp.Number.Substring(2, 2), 16);
            string data = Importer.Data(game);
            var taken = new HashSet<string>(gameItems.Select(i => i.Number).Concat(Importer.ReadImported(game).Select(r => Convert.ToString(r["item"]).ToUpperInvariant())), StringComparer.OrdinalIgnoreCase);
            string missing = Clothes.Missing(game, psp);
            var free = data == null || type < 1 || type > 3 ? new List<int>() : Clothes.FreeNumbers(data, type, taken);
            int own = Clothes.PspNumber(game, psp);      // its own piece number first when the game never used it (not if imported already); the row's number, not the code's NN (2026-12-22)
            if (data != null && type >= 1 && type <= 3 && !free.Contains(own) && !Importer.ReadImported(game).Any(r => Convert.ToString(r["item"]).Equals(psp.Number, StringComparison.OrdinalIgnoreCase))
                && Clothes.OwnNumberOpen(data, type, own)) free.Insert(0, own);
            else if (free.Remove(own)) free.Insert(0, own);
            var nameBox = new TextBox { Width = 330, BackColor = PanelBack, ForeColor = Ink, Text = psp.Name };
            var number = new ComboBox { Width = 470, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = PanelBack, ForeColor = Ink };
            string noCodes = null;
            var codes = data == null || type < 1 || type > 3 ? null : Clothes.NextCodes(data, type, taken, out noCodes);      // the codes are the list's next positions (added 2026-12-22)
            if (codes == null) free.Clear();
            foreach (int n in free) number.Items.Add(string.Format("number {0}, pieces {1} / {2}  ->  {3} / {4}", n, Clothes.PieceName(false, type, n), Clothes.PieceName(true, type, n), codes[0], codes[1]));
            var price = new TextBox { Width = 90, BackColor = PanelBack, ForeColor = Ink, Text = "3000" };
            var sell = new TextBox { Width = 90, BackColor = PanelBack, ForeColor = Ink, Text = "300" };
            var note = new Label { Dock = DockStyle.Bottom, Height = 60, Padding = new Padding(10) };
            var go = new Button { Text = "Import", Width = 120, FlatStyle = FlatStyle.Flat, BackColor = PanelBack, ForeColor = Ink };
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(10) };
            Label L(string t) => new Label { Text = t, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
            grid.Controls.Add(L("PSP clothes:")); grid.Controls.Add(L(psp.Name + "  (" + (type >= 1 && type <= 3 ? Clothes.TypeNames[type - 1] : psp.Type) + ", " + psp.Number + ")"));
            grid.Controls.Add(L("Name in the game:")); grid.Controls.Add(nameBox);
            grid.Controls.Add(L("Free piece number:")); grid.Controls.Add(number);
            var prices = new FlowLayoutPanel { AutoSize = true }; prices.Controls.AddRange(new Control[] { price, L("  sells for"), sell });
            grid.Controls.Add(L("Shop price:")); grid.Controls.Add(prices);
            grid.Controls.Add(new Label()); grid.Controls.Add(go);
            Controls.Add(grid); Controls.Add(note);
            if (number.Items.Count > 0) number.SelectedIndex = 0;
            note.Text = missing ?? (noCodes != null ? "No codes for this clothes type: " + noCodes + "." : free.Count == 0 ? "No free number for this clothes type." : free.Count + " free number(s). Both the male and the female version come in, with all 5 colors. The game's files are backed up first. Close the game first.");
            go.Enabled = missing == null && free.Count > 0;
            go.Click += (s, e) =>
            {
                if (!int.TryParse(price.Text, out int p) || p < 0 || !int.TryParse(sell.Text, out int se) || se < 0) { note.Text = "Price and sell price must be whole numbers."; return; }
                var named = new Item { Number = psp.Number, Name = nameBox.Text.Trim(), Category = psp.Category, Type = psp.Type, Where = psp.Where };
                var dupes = Importer.Duplicates(game, named, null, gameItems);
                if (dupes.Count > 0 && MessageBox.Show(this, "Possible duplicate found:\r\n\r\n- " + string.Join("\r\n- ", dupes) + "\r\n\r\nAre you sure you want to import this?",
                        "Possible duplicate found", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) { note.Text = "Not imported."; return; }
                Cursor = Cursors.WaitCursor;
                try { Result = Clothes.Import(game, psp, free[number.SelectedIndex], named.Name, p, se); DialogResult = DialogResult.OK; Close(); }
                catch (Exception ex) { note.Text = "Couldn't import: " + ex.Message; }
                finally { Cursor = Cursors.Default; }
            };
        }
    }
}
