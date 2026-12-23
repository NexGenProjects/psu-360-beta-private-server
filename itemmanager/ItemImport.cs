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
    /// Importing a PSP weapon into the game (added 2026-12-06: 'make it a button option for us to import weapons from the Phantasy Star Portable into
    /// the games code and assign numbers that are free'). A weapon is three things in the beta's files, all written here (each file backed up first):
    ///  - its row in DATA/ga_ItemParam.nbl itemWeaponParam_&lt;type&gt;*.ynr: rows of 0x40 bytes grouped by maker; the root (header +8) holds +0 the combo
    ///    table, +8 + maker x 4 each maker's first row, +0x18 + maker x 0xE fourteen bytes, the row of each item number (0xFF none; tools/item_details.py).
    ///    The new row goes at the end of its maker's group (stats copied from a weapon of that type the player picks), its byte set; the file grows by
    ///    0x40 and every pointer past it moves (the archive is written again uncompressed and unencrypted, as the server's zone files are).
    ///  - its name: DATA/ga_Text_AE.nbl ItemWeapon0&lt;maker&gt;..._Text_AE.bin, group type - 1, line = the item number.
    ///  - its model: itemWeaponList.ynr maps type, maker and number (15 a maker) to a slot of xf_ItemWeaponAll.afs (the loader 821CC230 takes slots
    ///    0-0x246 only, so no new slot): a free number is one whose slot has a model but no item; that slot's archive is replaced by the PSP model the
    ///    DLC Importer converted (DATA/DLC-PSP/.../IW_&lt;type&gt;_&lt;nn&gt;.nbl).
    /// The server learns the weapon from dev/Imported Items.json at its next start (BagFile.AddImported).
    /// </summary>
    static class Importer
    {
        public const string ParamNbl = "ga_ItemParam.nbl", TextNbl = "ga_Text_AE.nbl", ModelAfs = "xf_ItemWeaponAll.afs", BackupFolder = "Item Manager backup";
        static readonly string[] MakerTexts = { "ItemWeapon01GRM_Text_AE.bin", "ItemWeapon02CON_Text_AE.bin", "ItemWeapon03TNR_Text_AE.bin", "WItemWeapon04KBR_Text_AE.bin" };
        public static readonly string[] MakerNames = { "GRM", "Yohmei", "Tenora", "Kubara" };
        const int RowSize = 0x40, MapAt = 0x18, MapSize = 0xE, ListPerMaker = 15;

        static int Up(int v, int a) => (v + a - 1) & ~(a - 1);
        static uint Be(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
        static int Be16(byte[] b, int o) => b[o] << 8 | b[o + 1];
        static void SetBe(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        /// <summary>An archive's files with their pointers made the file's own (what Nbl.Pack takes back).</summary>
        public static List<NblFile> ReadNbl(byte[] d)
        {
            var nbl = NpcViewer.Nbl.Read(d, 0);
            bool be = Encoding.ASCII.GetString(d, 0, 4) == "NMLB";
            uint U(int o) => be ? Be(d, o) : BitConverter.ToUInt32(d, o);
            int hdr = (int)U(8), unc = (int)U(16), comp = (int)U(20), ptrLen = (int)U(24);
            int dataAt = Up(hdr, 0x800), ptrAt = Up(dataAt + (comp != 0 ? comp : unc), 0x800);
            var ptrs = new List<int>();
            for (int i = 0; i < ptrLen / 4 && ptrAt + i * 4 + 4 <= d.Length; i++) ptrs.Add((int)U(ptrAt + i * 4));
            var files = new List<NblFile>();
            foreach (var e in nbl.Files)
            {
                var f = new NblFile { Name = e.Name, Data = new byte[e.Size] };
                Array.Copy(nbl.Body, e.Pos, f.Data, 0, Math.Min(e.Size, nbl.Body.Length - e.Pos));
                foreach (int p in ptrs.Where(p => p >= e.Pos && p + 4 <= e.Pos + e.Size))
                {
                    int at = p - e.Pos;
                    SetBe(f.Data, at, Be(f.Data, at) - (uint)e.Pos);
                    f.Pointers.Add(at);
                }
                files.Add(f);
            }
            return files;
        }

        public static string Data(string game) => Items.DataFolder(game);

        static NblFile Param(List<NblFile> files, int type) => files.First(f => f.Name.StartsWith("itemWeaponParam_" + type.ToString("00")));

        public sealed class Slot
        {
            public int Type, Maker, Index, Model, Piece, Donor = -1;      // Donor: the weapon list entry whose unused model slot it borrows (-1: its own)
            public string Number => string.Format("01{0:X2}{1:X2}{2:X2}", Type, Index, Maker);
            public override string ToString() => Number + "  (" + MakerNames[Maker] + ", number " + Index + (Donor >= 0 ? ", a borrowed model slot" : Donor == -2 ? ", a new model slot" : "") + ")";
        }

        /// <summary>The free numbers of a weapon type: no row in its table, a model slot in the weapon list, used by no other number, and no item of the game's or an import's.</summary>
        static Dictionary<int, bool> twinSlots; static string twinsFor;
        /// <summary>Which model slots hold a two-handed pair (a _l.ynj beside the _r): a twin weapon's number may only borrow one of those, a one-handed one the others.</summary>
        static bool Twin(string data, int slot)
        {
            string afs = Path.Combine(data, ModelAfs), key = afs + File.GetLastWriteTimeUtc(afs).Ticks;
            if (twinsFor != key)
            {
                twinSlots = new Dictionary<int, bool>();
                var d = File.ReadAllBytes(afs); var all = Afs.Read(d);
                for (int i = 0; i < all.Count; i++)
                {
                    var head = new byte[Math.Min(all[i].Size, 0x8000)]; Array.Copy(d, all[i].Off, head, 0, head.Length);
                    try { twinSlots[i] = NpcViewer.Nbl.Read(head, 0, null, true, true).Files.Any(f => f.Name.EndsWith("_l.ynj")); } catch (Exception) { twinSlots[i] = false; }
                }
                twinsFor = key;
            }
            return twinSlots.TryGetValue(slot, out bool t) && t;
        }

        /// <summary>
        /// The free numbers of a weapon type (added 2026-12-06: 'can you increase the item limits for the game?'): every number 0-13 of every maker
        /// (the table's map holds 14 a maker; a maker the type has no group for gets one) that has no row and no game or imported item. Its model
        /// slot: its own (the weapon list's, when no other number uses that model) or one borrowed from a number of any type that has no row and an
        /// unused model of the same kind (one hand or two). The game loads 583 model slots, so that's the most there can be in all.
        /// </summary>
        public static List<Slot> FreeSlots(string data, int type, ISet<string> taken)
        {
            var files = ReadNbl(File.ReadAllBytes(Path.Combine(data, ParamNbl)));
            var list = files.First(f => f.Name == "itemWeaponList.ynr").Data;
            int listRoot = (int)Be(list, 8), entries = (list.Length - listRoot) / 4;
            var used = new Dictionary<int, int>();
            for (int k = 0; k < entries; k++) { int m = Be16(list, listRoot + k * 4); if (m != 0xFFFF) used[m] = used.TryGetValue(m, out int c) ? c + 1 : 1; }
            bool HasRow(int t, int maker, int idx)
            {
                var pf = files.FirstOrDefault(f => f.Name.StartsWith("itemWeaponParam_" + t.ToString("00")));
                if (pf == null || idx >= MapSize) return false;
                int r = (int)Be(pf.Data, 8);
                return Be(pf.Data, r + 8 + maker * 4) != 0 && pf.Data[r + MapAt + maker * MapSize + idx] != 0xFF;
            }
            bool Free(int t, int maker, int idx) => !HasRow(t, maker, idx) && !taken.Contains(string.Format("01{0:X2}{1:X2}{2:X2}", t, idx, maker));
            int Entry(int t, int maker, int idx) => ((t - 1) * 4 + maker) * ListPerMaker + idx;
            int ModelAt(int k) => k < entries ? Be16(list, listRoot + k * 4) : 0xFFFF;
            // the type's kind: two-handed if its models are
            bool twinType = Enumerable.Range(0, 4 * ListPerMaker).Select(i => ModelAt(Entry(type, i / ListPerMaker, i % ListPerMaker))).Where(m => m != 0xFFFF).Take(3).Any(m => Twin(data, m));
            var free = new List<Slot>(); var mine = new HashSet<int>();
            for (int maker = 0; maker < 4; maker++)
                for (int idx = 0; idx < MapSize; idx++)
                {
                    if (!Free(type, maker, idx)) continue;
                    int k = Entry(type, maker, idx), model = ModelAt(k);
                    var s = new Slot { Type = type, Maker = maker, Index = idx, Model = -1 };
                    if (model != 0xFFFF && used[model] == 1) { s.Model = model; s.Piece = Be16(list, listRoot + k * 4 + 2); mine.Add(k); }
                    free.Add(s);
                }
            // the pool to borrow from: entries of numbers without a row, whose model no other number uses, of the same kind, not one of this type's own
            // fresh slots first: model slots past the game's 583 (the raised limit) that no number uses, each with a piece of a model of this type
            int slotsNow = ModelSlots(data);
            var typePiece = Enumerable.Range(0, 4 * ListPerMaker).Select(i => Entry(type, i / ListPerMaker, i % ListPerMaker)).Where(k => ModelAt(k) != 0xFFFF).Select(k => Be16(list, listRoot + k * 4 + 2)).DefaultIfEmpty(-1).First();
            var fresh = new Queue<int>(Enumerable.Range(GameModelSlots, Math.Max(0, slotsNow - GameModelSlots)).Where(m => !used.ContainsKey(m)));
            if (typePiece >= 0)
                foreach (var s in free.Where(x => x.Model < 0))
                {
                    if (fresh.Count == 0) break;
                    s.Model = fresh.Dequeue(); s.Piece = typePiece; s.Donor = -2;
                }
            var pool = new Queue<int>(Enumerable.Range(0, entries).Where(k =>
            {
                int m = ModelAt(k);
                if (m == 0xFFFF || used[m] != 1 || mine.Contains(k)) return false;
                int t = k / (4 * ListPerMaker) + 1, maker = k / ListPerMaker % 4, idx = k % ListPerMaker;
                return t != type && !HasRow(t, maker, idx) && Twin(data, m) == twinType;
            }));
            foreach (var s in free.Where(x => x.Model < 0))
            {
                if (pool.Count == 0) break;
                int k = pool.Dequeue();
                s.Model = ModelAt(k); s.Piece = Be16(list, listRoot + k * 4 + 2); s.Donor = k;
            }
            return free.Where(x => x.Model >= 0).ToList();
        }

        static List<NblFile> paramCache; static string paramFrom; static DateTime paramTime;
        /// <summary>The model slot a weapon number loads (itemWeaponList.ynr, 15 a maker); -1 none.</summary>
        public static int ModelSlot(string data, int type, int maker, int idx)
        {
            string f = Path.Combine(data, ParamNbl);
            if (paramFrom != f || paramTime != File.GetLastWriteTimeUtc(f)) { paramCache = ReadNbl(File.ReadAllBytes(f)); paramFrom = f; paramTime = File.GetLastWriteTimeUtc(f); }
            var list = paramCache.First(x => x.Name == "itemWeaponList.ynr").Data;
            int at = (int)Be(list, 8) + (((type - 1) * 4 + maker) * ListPerMaker + idx) * 4;
            if (idx >= ListPerMaker || at + 4 > list.Length) return -1;
            int m = Be16(list, at);
            return m == 0xFFFF ? -1 : m;
        }

        /// <summary>The PSP's converted weapon models of a type (DLC-PSP catalog: .../IW_&lt;type&gt;_&lt;nn&gt;.nbl), by file name.</summary>
        public static List<string> PspModels(string game, int type)
        {
            string catalog = Items.PspCatalog(game);
            if (catalog == null) return new List<string>();
            var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(catalog));
            string want = "IW_" + type.ToString("00") + "_";
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Dictionary<string, object> f in (object[])root["files"])
            {
                string rel = Convert.ToString(f["path"]), name = rel.Substring(rel.LastIndexOf('/') + 1);
                if (!name.StartsWith(want, StringComparison.OrdinalIgnoreCase)) continue;
                string path = Path.Combine(Path.GetDirectoryName(catalog), rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(path)) found[name] = path;      // the later disc's copy wins
            }
            return found.OrderBy(k => k.Key).Select(k => k.Value).ToList();
        }

        /// <summary>A weapon archive's right-hand piece (or its first), for a picture.</summary>
        public static Model PieceOf(byte[] bytes)
        {
            var nbl = NpcViewer.Nbl.Read(bytes);
            var fj = nbl.Files.FirstOrDefault(f => f.Name.EndsWith(".ynj") && !f.Name.EndsWith("_l.ynj")) ?? nbl.Files.FirstOrDefault(f => f.Name.EndsWith(".ynj"));
            return fj == null ? null : Model.LoadShape(nbl, fj, Model.TexList(nbl, fj.Name), Model.LoadTextures(bytes, nbl.Key));
        }

        /// <summary>The game's own weapons of a type, with their rows (for copying stats): number, row bytes.</summary>
        public static List<(string Number, byte[] Row)> Rows(string data, int type)
        {
            var p = Param(ReadNbl(File.ReadAllBytes(Path.Combine(data, ParamNbl))), type).Data;
            int root = (int)Be(p, 8);
            var rows = new List<(string, byte[])>();
            for (int maker = 0; maker < 4; maker++)
            {
                int table = (int)Be(p, root + 8 + maker * 4);
                if (table == 0) continue;
                for (int idx = 0; idx < MapSize; idx++)
                {
                    int n = p[root + MapAt + maker * MapSize + idx];
                    if (n == 0xFF) continue;
                    var row = new byte[RowSize];
                    Array.Copy(p, table + n * RowSize, row, 0, RowSize);
                    rows.Add((string.Format("01{0:X2}{1:X2}{2:X2}", type, idx, maker), row));
                }
            }
            return rows;
        }

        /// <summary>The weapon table with one more row: at the end of the maker's group, its byte in the map; every pointer past it moved.</summary>
        static void AddRow(NblFile f, int maker, int idx, byte[] row)
        {
            var d = f.Data;
            int root = (int)Be(d, 8);
            var tables = Enumerable.Range(0, 4).Select(m => (int)Be(d, root + 8 + m * 4)).ToArray();
            bool newGroup = tables[maker] == 0;      // the type has no rows of that maker yet: a group of its own at the end of the rows
            int insertAt = newGroup ? root : tables.Where(t => t > tables[maker]).DefaultIfEmpty(root).Min();
            int count = newGroup ? 0 : (insertAt - tables[maker]) / RowSize;
            if (count >= MapSize) throw new Exception("that maker's group is full");
            var n = new byte[d.Length + RowSize];
            Array.Copy(d, 0, n, 0, insertAt);
            Array.Copy(row, 0, n, insertAt, RowSize);
            Array.Copy(d, insertAt, n, insertAt + RowSize, d.Length - insertAt);
            var ptrs = new List<int>();
            foreach (int p in f.Pointers)
            {
                int q = p >= insertAt ? p + RowSize : p;
                uint v = Be(n, q);
                if (v >= insertAt) SetBe(n, q, v + RowSize);
                ptrs.Add(q);
            }
            int newRoot = root + RowSize;
            SetBe(n, 8, (uint)newRoot);
            BitConverter.GetBytes(n.Length - 8).CopyTo(n, 4);      // the one little-endian field (RelWriter.Finish)
            n[newRoot + MapAt + maker * MapSize + idx] = (byte)count;
            if (newGroup)
            {
                SetBe(n, newRoot + 8 + maker * 4, (uint)insertAt);
                if (!ptrs.Contains(newRoot + 8 + maker * 4)) ptrs.Add(newRoot + 8 + maker * 4);
                ptrs.Sort();
            }
            f.Data = n;
            f.Pointers = ptrs;
        }

        /// <summary>A text file (groups of UTF-16 lines, little-endian) with one line set, written again.</summary>
        static byte[] SetLine(byte[] d, int group, int line, string text)
        {
            int Le(int o) => o >= 0 && o + 4 <= d.Length ? BitConverter.ToInt32(d, o) : 0;
            int at = Le(4), first = Le(Le(at)), n = (Le(at) - at) / 4;
            var groups = new List<List<string>>();
            for (int g = 0; g < n; g++)
            {
                int a = Le(at + g * 4), b = g + 1 < n ? Le(at + (g + 1) * 4) : first;
                var lines = new List<string>();
                for (int i = 0; i < (b - a) / 4; i++)
                {
                    int o = Le(a + i * 4), e = o;
                    while (e + 1 < d.Length && (d[e] != 0 || d[e + 1] != 0)) e += 2;
                    lines.Add(o > 0 && o < d.Length ? Encoding.Unicode.GetString(d, o, e - o) : "");
                }
                groups.Add(lines);
            }
            while (groups.Count <= group) groups.Add(new List<string>());
            while (groups[group].Count <= line) groups[group].Add("");
            groups[group][line] = text;
            var ms = new MemoryStream();
            ms.Write(d, 0, at);
            int tables = at + groups.Count * 4, strings = tables + groups.Sum(g => g.Count) * 4;
            var heads = new List<int>(); var offs = new List<int>(); var text16 = new MemoryStream();
            int t = tables;
            foreach (var g in groups) { heads.Add(t); t += g.Count * 4; foreach (var s in g) { offs.Add(strings + (int)text16.Length); var b = Encoding.Unicode.GetBytes(s); text16.Write(b, 0, b.Length); text16.WriteByte(0); text16.WriteByte(0); } }
            foreach (int h in heads) ms.Write(BitConverter.GetBytes(h), 0, 4);
            foreach (int o in offs) ms.Write(BitConverter.GetBytes(o), 0, 4);
            text16.WriteTo(ms);
            while (ms.Length % 4 != 0) ms.WriteByte(0);
            return ms.ToArray();
        }

        /// <summary>An AFS with one entry's bytes replaced (entries on 0x800 bytes, the name table after them, its size field for that entry set).</summary>
        static byte[] ReplaceAfs(byte[] d, int index, byte[] data)
        {
            var entries = Afs.Read(d);
            int n = entries.Count, ntOff = BitConverter.ToInt32(d, 8 + 8 * n), ntSize = BitConverter.ToInt32(d, 12 + 8 * n);
            var names = new byte[ntSize];
            Array.Copy(d, ntOff, names, 0, ntSize);
            if (index * 0x30 + 0x30 <= names.Length) BitConverter.GetBytes(data.Length).CopyTo(names, index * 0x30 + 0x2C);
            int pos = entries[0].Off;
            var offs = new int[n]; var sizes = new int[n];
            for (int i = 0; i < n; i++) { offs[i] = pos; sizes[i] = i == index ? data.Length : entries[i].Size; pos = Up(pos + sizes[i], 0x800); }
            int namesAt = pos;
            var o = new byte[Up(namesAt + ntSize, 0x800)];
            Array.Copy(d, 0, o, 0, 8);
            for (int i = 0; i < n; i++)
            {
                BitConverter.GetBytes(offs[i]).CopyTo(o, 8 + 8 * i); BitConverter.GetBytes(sizes[i]).CopyTo(o, 12 + 8 * i);
                if (i == index) Array.Copy(data, 0, o, offs[i], data.Length); else Array.Copy(d, entries[i].Off, o, offs[i], sizes[i]);
            }
            BitConverter.GetBytes(namesAt).CopyTo(o, 8 + 8 * n); BitConverter.GetBytes(ntSize).CopyTo(o, 12 + 8 * n);
            Array.Copy(names, 0, o, namesAt, ntSize);
            return o;
        }

        /// <summary>The game's numbers for a row, as tools/item_details.py's weapon() works them out (the server's item detail, tail and equip bytes).</summary>
        static Dictionary<string, object> DetailsOf(byte[] d, int maker, int idx)
        {
            int root = (int)Be(d, 8);
            int n = d[root + MapAt + maker * MapSize + idx], table = (int)Be(d, root + 8 + maker * 4);
            var row = new byte[RowSize]; Array.Copy(d, table + n * RowSize, row, 0, RowSize);
            byte x51 = d[root + 0x51], x52 = d[root + 0x52];
            short pp = (short)Be16(row, 0x18);
            void Le16(byte[] b, int at, int v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); }
            int grinds = 0; while (grinds < 10 && (row[0x2C + grinds] != 0 || row[0x36 + grinds] != 0)) grinds++;
            var detail = new byte[0x18];
            Le16(detail, 4, pp); Le16(detail, 6, Be16(row, 8)); Le16(detail, 8, Be16(row, 0xA)); Le16(detail, 0xA, Be16(row, 0xE)); Le16(detail, 0xC, Be16(row, 0x10));
            detail[0xE] = row[0x12]; detail[0xF] = row[0x13]; detail[0x10] = row[0x14]; detail[0x11] = x51; detail[0x12] = x52; detail[0x13] = (byte)(row[0x16] & 0xF);
            detail[0x15] = (byte)grinds; detail[0x16] = row[0];
            var tail = new byte[0x14];
            Le16(tail, 0, pp); Le16(tail, 2, pp); tail[6] = (byte)(row[0x16] & 0xF); tail[8] = Math.Min(row[0x13], (byte)6); tail[9] = row[0x14];
            tail[0xA] = x52 < 4 ? x52 : (byte)0; tail[0xB] = x51 < 3 ? x51 : (byte)0;
            int combos = (int)Be(d, root) + row[3] * 8;
            var equip = new byte[0x10];
            BitConverter.GetBytes(row[0x15] != 0 ? (uint)(row[0x15] - 1) : Be(d, root + 4)).CopyTo(equip, 0);
            for (int i = 0; i < 4; i++) if (combos + i * 2 + 2 <= d.Length) Le16(equip, 4 + i * 2, Be16(d, combos + i * 2));
            equip[0xC] = (byte)(row[4] | (row[0x15] != 0 ? 0x80 : 0)); equip[0xD] = row[0]; equip[0xE] = row[1]; equip[0xF] = row[2];
            string Hex(byte[] b, int from = 0, int len = -1) => BitConverter.ToString(b, from, len < 0 ? b.Length - from : len).Replace("-", "").ToLowerInvariant();
            return new Dictionary<string, object> { ["detail"] = Hex(detail), ["tail"] = Hex(tail), ["equip"] = Hex(equip), ["grindPp"] = Hex(row, 0x2C, 10), ["grindAtp"] = Hex(row, 0x36, 10) };
        }

        /// <summary>The first copy of each file this writes, in DATA/Item Manager backup (kept: Undo puts these back).</summary>
        static void Backup(string data, string file)
        {
            string dir = Path.Combine(data, BackupFolder), to = Path.Combine(dir, file);
            Directory.CreateDirectory(dir);
            if (!File.Exists(to)) File.Copy(Path.Combine(data, file), to);
        }

        public static void BackupFile(string data, string file) => Backup(data, file);

        /// <summary>An import with no stats of its own (clothes): its row in dev/Imported Items.json (the server reads it) and in the dev lists.</summary>
        public static void AddImportedRow(string game, string number, string name, string category, string type, int price, int sell, string from)
        {
            var rows = ReadImported(game).Where(r => !Convert.ToString(r["item"]).Equals(number, StringComparison.OrdinalIgnoreCase)).ToList();
            rows.Add(new Dictionary<string, object> { ["item"] = number, ["name"] = name, ["category"] = category, ["type"] = type, ["price"] = price, ["sell"] = sell,
                ["from"] = from, ["detail"] = new string('0', 0x30), ["tail"] = "63" + new string('0', 0x26), ["equip"] = new string('0', 0x20),
                ["grindPp"] = new string('0', 20), ["grindAtp"] = new string('0', 20) });
            WriteImported(game, rows);
            PutInLists(game, number, name, type, price, sell, category);
        }
        public static byte[] ReplaceAfsEntry(byte[] afs, int index, byte[] data) => ReplaceAfs(afs, index, data);

        public static string ImportedFile(string game) => Path.Combine(game, "dev", "Imported Items.json");

        public static List<Dictionary<string, object>> ReadImported(string game)
        {
            var f = ImportedFile(game);
            if (!File.Exists(f)) return new List<Dictionary<string, object>>();
            return ((object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(f))).OfType<Dictionary<string, object>>().ToList();
        }

        /// <summary>More fields on an import's row in dev/Imported Items.json (an R-Mag's attack row).</summary>
        public static void SetImportedFields(string game, string number, Dictionary<string, object> fields)
        {
            var rows = ReadImported(game);
            var row = rows.FirstOrDefault(r => Convert.ToString(r["item"]).Equals(number, StringComparison.OrdinalIgnoreCase));
            if (row == null) return;
            foreach (var kv in fields) row[kv.Key] = kv.Value;
            WriteImported(game, rows);
        }

        static void WriteImported(string game, List<Dictionary<string, object>> rows)
        {
            var js = new JavaScriptSerializer();
            File.WriteAllText(ImportedFile(game), "[" + Environment.NewLine + string.Join("," + Environment.NewLine, rows.Select(r => "  " + js.Serialize(r))) + Environment.NewLine + "]" + Environment.NewLine);
        }

        // ---- duplicates (creator 2026-12-06: 'when we go to import something from other places it checks to see if our game files already has it and
        // says possible duplicate found. Are you sure you want to import this?')

        /// <summary>
        /// What makes an import look like something the game already has, by name (added 2026-12-06: 'Just do it based on name for now'; the PSP's
        /// models are lower poly than the 360's, so shapes don't match): the same name among the game's items, the imported ones or the names already
        /// written in the game's weapon texts (unused numbers are often named). Empty: nothing found.
        /// </summary>
        public static List<string> Duplicates(string game, Item psp, string modelPath, List<Item> gameItems)
        {
            var why = new List<string>();
            string name = psp.Name.Trim();
            string Named(string number) => gameItems.FirstOrDefault(i => i.Number.Equals(number, StringComparison.OrdinalIgnoreCase))?.Name;
            foreach (var i in gameItems.Where(i => i.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)))
                why.Add("The game already has an item called \"" + i.Name + "\" (" + i.Number + (i.UsedIn == "Imported from the PSP" ? ", imported before" : "") + ").");
            var imported = ReadImported(game);
            foreach (var r in imported)
            {
                if (Convert.ToString(r["name"]).Trim().Equals(name, StringComparison.OrdinalIgnoreCase) && !why.Any(w => w.Contains(Convert.ToString(r["item"]).ToUpperInvariant())))
                    why.Add("\"" + name + "\" was imported before as " + Convert.ToString(r["item"]).ToUpperInvariant() + ".");
            }
            string data = Data(game);
            if (data == null) return why;
            var texts = ReadNbl(File.ReadAllBytes(Path.Combine(data, TextNbl)));
            for (int m = 0; m < MakerTexts.Length; m++)
            {
                var f = texts.FirstOrDefault(x => x.Name == MakerTexts[m]);
                if (f == null) continue;
                var groups = Items.Groups(f.Data);
                for (int g = 0; g < groups.Count; g++)
                    for (int i = 0; i < groups[g].Count; i++)
                    {
                        if (!groups[g][i].Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                        string number = string.Format("01{0:X2}{1:X2}{2:X2}", g + 1, i, m);
                        if (!why.Any(w => w.Contains(number))) why.Add("The game's own weapon names already have \"" + name + "\" at " + number + (Named(number) == null ? " (a number with no item yet)" : "") + ".");
                    }
            }
            return why;
        }

        // ---- the dev lists (creator 2026-12-06: 'anytime you add a new item it will put it into its specified json sheet as well for us to look up where
        // the item# is'): dev/All Items.json and dev/<category>/<type>.json, the server's own lists (Storage.WriteAllItems), get the import at once

        public const string ImportedUse = "Imported from the PSP";

        static string FileName(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

        static List<Dictionary<string, object>> ReadList(string f)
        {
            if (!File.Exists(f)) return new List<Dictionary<string, object>>();
            return ((object[])new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(f))).OfType<Dictionary<string, object>>().ToList();
        }

        /// <summary>Written as the server writes them: one item a block, its keys a line each, usedIn on one line.</summary>
        const string NL = "\n";
        static void WriteList(string f, List<Dictionary<string, object>> rows)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var sb = new StringBuilder("[" + NL);
            for (int i = 0; i < rows.Count; i++)
            {
                sb.Append("  {" + NL);
                sb.Append(string.Join("," + NL, rows[i].Select(kv => "    " + js.Serialize(kv.Key) + ": " + js.Serialize(kv.Value))));
                sb.Append(NL + "  }" + (i + 1 < rows.Count ? "," : "") + NL);
            }
            sb.Append("]" + NL);
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            File.WriteAllText(f, sb.ToString());
        }

        static IEnumerable<string> Lists(string game, string type, string category = "Weapons") =>
            new[] { Path.Combine(game, "dev", "All Items.json"), Path.Combine(game, "dev", FileName(category), FileName(type) + ".json") };

        /// <summary>The import's row in both lists (replacing any of the same number).</summary>
        static void PutInLists(string game, string number, string name, string type, int price, int sell, string category = "Weapons")
        {
            foreach (var f in Lists(game, type, category))
            {
                var rows = ReadList(f);
                rows.RemoveAll(r => Convert.ToString(r.TryGetValue("item", out var it) ? it : "").Equals(number, StringComparison.OrdinalIgnoreCase));
                int order = rows.Count(r => Convert.ToString(r.TryGetValue("type", out var t) ? t : "") == type) + 1;
                int inGame = rows.Select(r => r.TryGetValue("orderInGame", out var o) ? Convert.ToInt32(o) : 0).DefaultIfEmpty(0).Max() + 1;
                rows.Add(new Dictionary<string, object> { ["name"] = name, ["item"] = number.ToLowerInvariant(), ["category"] = category, ["type"] = type,
                    ["order"] = order, ["orderInGame"] = inGame, ["price"] = price, ["sell"] = sell, ["usedIn"] = new[] { ImportedUse } });
                WriteList(f, rows);
            }
        }

        /// <summary>Mags imported before they had a section (0.6.291-0.6.292: category Weapons, type 'Mags') moved to the Mags section: their row in
        /// dev/Imported Items.json, dev/All Items.json and dev/Mags/<type>.json (out of dev/Weapons/Mags.json). True when something moved.</summary>
        public static bool FixMagSection(string game)
        {
            var rows = ReadImported(game);
            var old = rows.Where(r => Convert.ToString(r.TryGetValue("type", out var t) ? t : "").StartsWith("Mags")
                && Convert.ToString(r.TryGetValue("category", out var c) ? c : "Weapons") != "Mags").ToList();
            if (old.Count == 0) return false;
            TakeOutOfLists(game, old);
            string stale = Path.Combine(game, "dev", "Weapons", "Mags.json");
            if (File.Exists(stale) && ReadList(stale).Count == 0) File.Delete(stale);
            foreach (var r in old)
            {
                string num = Convert.ToString(r["item"]);
                if (Convert.ToString(r["type"]) == "Mags")
                {
                    int t = Convert.ToInt32(num.Substring(2, 2), 16);
                    var acts = ImportForm.MagActsAs.FirstOrDefault(a => a.Type == t);
                    r["type"] = "Mags (as " + (acts.Name ?? "Weapon type " + t) + ")";
                }
                r["category"] = "Mags";
                PutInLists(game, num, Convert.ToString(r["name"]), Convert.ToString(r["type"]), Convert.ToInt32(r["price"]), Convert.ToInt32(r["sell"]), "Mags");
            }
            WriteImported(game, rows);
            return true;
        }

        /// <summary>Takes imports out of the lists (Undo).</summary>
        static void TakeOutOfLists(string game, IEnumerable<Dictionary<string, object>> imports)
        {
            foreach (var g in imports.GroupBy(r => Convert.ToString(r.TryGetValue("type", out var t) ? t : "")))
            {
                var numbers = new HashSet<string>(g.Select(r => Convert.ToString(r["item"])), StringComparer.OrdinalIgnoreCase);
                string cat = g.Select(r => r.TryGetValue("category", out var c) ? Convert.ToString(c) : "Weapons").FirstOrDefault() ?? "Weapons";
                foreach (var f in Lists(game, g.Key, cat))
                {
                    if (!File.Exists(f)) continue;
                    var rows = ReadList(f);
                    if (rows.RemoveAll(r => numbers.Contains(Convert.ToString(r.TryGetValue("item", out var it) ? it : ""))) > 0) WriteList(f, rows);
                }
            }
        }

        // ---- names in the game's own text (creator 2026-12-06: 'make it where we can edit names as well for the items in case we need to edit from
        // Japanese to English'): where an item's name sits in ga_Text_AE.nbl, as tools/item_names.py finds it

        static readonly Dictionary<int, int> GeneralGroups = new Dictionary<int, int> { [0x0301] = 16, [0x0302] = 17, [0x0C01] = 20, [0x0C02] = 21, [0x0F01] = 34, [0x0B01] = 22 };
        static readonly Dictionary<int, int> ArtFirst = new Dictionary<int, int> { [4] = 0, [5] = 13, [6] = 23 };

        /// <summary>The text file, group and line of an item's name; null when the kind's names aren't known.</summary>
        public static (string File, int Group, int Line)? TextPlace(string number)
        {
            if (number == null || number.Length != 8) return null;
            int c0 = Convert.ToInt32(number.Substring(0, 2), 16), c1 = Convert.ToInt32(number.Substring(2, 2), 16), c2 = Convert.ToInt32(number.Substring(4, 2), 16), c3 = Convert.ToInt32(number.Substring(6, 2), 16);
            if (c0 == 1) return (MakerTexts[c3 & 3], c1 - 1, c2);
            if (c0 == 2) return ("ItemShieldText_AE.bin", c3 & 0x3F, c2);
            if (c0 == 8) return ("ItemShieldText_AE.bin", 2 + c1, c2);
            if (ArtFirst.TryGetValue(c0, out int first)) return ("ItemAbilityText_AE.bin", first + c1 - 1, c2);
            if (c0 == 7) return ("ItemGeneralText_AE.bin", c1 - 1, c2);
            if (c0 == 0x0D) return ("ItemGeneralText_AE.bin", 23 + c1, c2);
            if (c0 == 9) return ("ItemCostumeText_AE.bin", c1 - 1, c2);
            if (c0 == 0x0A) return ("ItemCostumeText_AE.bin", 5 + c1, c2);
            if (GeneralGroups.TryGetValue(c0 << 8 | c1, out int g)) return ("ItemGeneralText_AE.bin", g, c2);
            return null;
        }

        static string NameIn(byte[] textNbl, string number)
        {
            var place = TextPlace(number);
            if (place == null) return null;
            var f = ReadNbl(textNbl).FirstOrDefault(x => x.Name == place.Value.File);
            if (f == null) return null;
            var groups = Items.Groups(f.Data);
            return place.Value.Group < groups.Count && place.Value.Line < groups[place.Value.Group].Count ? groups[place.Value.Group][place.Value.Line] : null;
        }

        /// <summary>The name the game shows now, and the one it had before the Item Manager changed anything (its backup).</summary>
        public static string GameName(string game, string number)
        {
            string data = Data(game);
            return data == null ? null : NameIn(File.ReadAllBytes(Path.Combine(data, TextNbl)), number);
        }

        public static string OriginalName(string game, string number)
        {
            string data = Data(game);
            if (data == null) return null;
            string backup = Path.Combine(data, BackupFolder, TextNbl);
            return NameIn(File.ReadAllBytes(File.Exists(backup) ? backup : Path.Combine(data, TextNbl)), number);
        }

        /// <summary>Writes an item's name into the game's text (ga_Text_AE.nbl, backed up first).</summary>
        public static void Rename(string game, string number, string name)
        {
            if (GameRunning()) throw new Exception("close the game first (it reads its names when it starts)");
            string data = Data(game) ?? throw new Exception("the game's DATA folder wasn't found");
            var place = TextPlace(number) ?? throw new Exception("where this kind of item keeps its name isn't known");
            Backup(data, TextNbl);
            var texts = ReadNbl(File.ReadAllBytes(Path.Combine(data, TextNbl)));
            var f = texts.First(x => x.Name == place.File);
            f.Data = SetLine(f.Data, place.Group, place.Line, name);
            File.WriteAllBytes(Path.Combine(data, TextNbl), PsuServer.Data.Nbl.Pack(texts));
        }

        // ---- weapon stats (creator 2026-12-06: 'make it where we can change item stats too if we want too'): the row's attack (+8), accuracy (+0xA),
        // the stat needed (+0xE) and PP (+0x18), all big-endian u16, in the game's own table (the menu shows them) and in dev/Item Edits.json for the
        // server (its detail, tail and equip bytes worked out again, as for an import)

        public sealed class Stats { public int Atp, Ata, Need, Pp, Element = -1, ElementPercent = -1; }      // Element -1: leave as it is
        const int AtpAt = 8, AtaAt = 0xA, NeedAt = 0xE, PpAt = 0x18, ElementAt = 0x13, ElementPercentAt = 0x14;
        /// <summary>The element numbers (row +0x13, sheets/elements.json; the item's tail +8): the game paints a weapon's photon parts and its photon arts in
        /// that element's color as it draws them - no weapon file holds colors (its archive: one model, two body textures, the 360's and the PSP's alike).</summary>
        public static readonly string[] ElementNames = { "None", "Fire", "Ice", "Lightning", "Ground", "Light", "Dark" };

        /// <summary>Where a weapon's row sits in its table file (null: not a weapon, or no row).</summary>
        static (NblFile File, int At)? RowAt(List<NblFile> files, string number)
        {
            if (number == null || number.Length != 8 || !number.StartsWith("01")) return null;
            int type = Convert.ToInt32(number.Substring(2, 2), 16), idx = Convert.ToInt32(number.Substring(4, 2), 16), maker = Convert.ToInt32(number.Substring(6, 2), 16) & 3;
            var f = files.FirstOrDefault(x => x.Name.StartsWith("itemWeaponParam_" + type.ToString("00")));
            if (f == null || idx >= MapSize) return null;
            int root = (int)Be(f.Data, 8), table = (int)Be(f.Data, root + 8 + maker * 4), n = f.Data[root + MapAt + maker * MapSize + idx];
            if (table == 0 || n == 0xFF) return null;
            return (f, table + n * RowSize);
        }

        static Stats Read(byte[] d, int at) => new Stats { Atp = Be16(d, at + AtpAt), Ata = Be16(d, at + AtaAt), Need = Be16(d, at + NeedAt), Pp = Be16(d, at + PpAt), Element = d[at + ElementAt], ElementPercent = d[at + ElementPercentAt] };

        /// <summary>A weapon's stats as the game has them now (null: not a weapon with a row).</summary>
        public static Stats StatsOf(string game, string number)
        {
            string data = Data(game);
            if (data == null) return null;
            var row = RowAt(ReadNbl(File.ReadAllBytes(Path.Combine(data, ParamNbl))), number);
            return row == null ? null : Read(row.Value.File.Data, row.Value.At);
        }

        /// <summary>Writes a weapon's stats into the game's table (backed up first); returns the server's numbers for it.</summary>
        public static Dictionary<string, object> SetStats(string game, string number, Stats st)
        {
            if (GameRunning()) throw new Exception("close the game first (it reads its item tables when it starts)");
            string data = Data(game) ?? throw new Exception("the game's DATA folder wasn't found");
            Backup(data, ParamNbl);
            var files = ReadNbl(File.ReadAllBytes(Path.Combine(data, ParamNbl)));
            var row = RowAt(files, number) ?? throw new Exception("that isn't a weapon with a row in the game's tables");
            var d = row.File.Data; int at = row.At;
            void W16(int o, int v) { v = Math.Max(0, Math.Min(0xFFFF, v)); d[at + o] = (byte)(v >> 8); d[at + o + 1] = (byte)v; }
            W16(AtpAt, st.Atp); W16(AtaAt, st.Ata); W16(NeedAt, st.Need); W16(PpAt, st.Pp);
            if (st.Element >= 0) d[at + ElementAt] = (byte)Math.Min(6, st.Element);
            if (st.ElementPercent >= 0) d[at + ElementPercentAt] = (byte)Math.Min(100, st.ElementPercent);
            File.WriteAllBytes(Path.Combine(data, ParamNbl), PsuServer.Data.Nbl.Pack(files));
            int maker = Convert.ToInt32(number.Substring(6, 2), 16) & 3, idx = Convert.ToInt32(number.Substring(4, 2), 16);
            return DetailsOf(d, maker, idx);
        }

        /// <summary>A weapon's stats before the Item Manager changed them (the backup's row; the game's now when there is no backup or no row there).</summary>
        public static Stats OriginalStats(string game, string number)
        {
            string data = Data(game);
            if (data == null) return null;
            string backup = Path.Combine(data, BackupFolder, ParamNbl);
            var row = File.Exists(backup) ? RowAt(ReadNbl(File.ReadAllBytes(backup)), number) : null;
            return row == null ? StatsOf(game, number) : Read(row.Value.File.Data, row.Value.At);
        }

        // ---- a gun's element bullets (creator 2026-12-06: 'for guns you need to have it where it imports all of the elements since they're controlled
        // with photon arts'): a gun's color and element come from the bullet loaded (disk 05 family element: family = gun type - 13, element 0-5 Burning /
        // Frozen / Plasma / Grav / Rising / Dark). The game has every family's itemBulletParam table and every name (ItemAbilityText groups 13-22, the
        // PSP's the same), but the beta's items have no Grenade (05 04) or Card (05 09) bullets: those are added as items the server knows.

        public const string BulletType = "Bullets";

        /// <summary>The element bullets of a gun type the game's items (and imports) lack: number and name (the game's own text, else the PSP's).</summary>
        public static List<(string Number, string Name)> MissingBullets(string game, int type, ICollection<string> taken)
        {
            var list = new List<(string, string)>();
            if (type < 14 || type > 23) return list;
            for (int el = 0; el < 6; el++)
            {
                string number = string.Format("05{0:X2}{1:X2}00", type - 13, el);
                if (taken.Contains(number)) continue;
                string name = GameName(game, number);
                if (string.IsNullOrWhiteSpace(name)) name = "Bullet " + number;
                list.Add((number, name));
            }
            return list;
        }

        /// <summary>Adds a gun type's missing element bullets as items (dev/Imported Items.json and the dev lists), priced as the Rifle's bullet of that element.</summary>
        public static string ImportBullets(string game, int type, List<Item> gameItems)
        {
            var taken = new HashSet<string>(gameItems.Select(i => i.Number).Concat(ReadImported(game).Select(r => Convert.ToString(r["item"]).ToUpperInvariant())), StringComparer.OrdinalIgnoreCase);
            var missing = MissingBullets(game, type, taken);
            if (missing.Count == 0) return "every element bullet of this gun type is already in the game";
            var rows = ReadImported(game);
            foreach (var (number, name) in missing)
            {
                var like = gameItems.FirstOrDefault(i => i.Number.Equals("0501" + number.Substring(4), StringComparison.OrdinalIgnoreCase));
                int price = like?.Price ?? 1000, sell = like?.Sell ?? 100;
                rows.Add(new Dictionary<string, object> { ["item"] = number, ["name"] = name, ["category"] = "Disks", ["type"] = BulletType, ["price"] = price, ["sell"] = sell,
                    ["from"] = "the game's own bullet table (itemBulletParam)", ["detail"] = new string('0', 0x30), ["tail"] = "63" + new string('0', 0x26), ["equip"] = new string('0', 0x20),
                    ["grindPp"] = new string('0', 20), ["grindAtp"] = new string('0', 20) });
                PutInLists(game, number, name, BulletType, price, sell, "Disks");
            }
            WriteImported(game, rows);
            return missing.Count + " element bullet(s) added: " + string.Join(", ", missing.Select(m => m.Name));
        }

        // ---- the weapon model limit (creator 2026-12-06: 'make a button for us to press in the tool to increase the item limit and have us be able to
        // specify the limit each time'): the game loads xf_ItemWeaponAll.afs slots 0-0x246 only - 821CB638 (the weapon list's slot, cmpwi 0x247 at
        // 821CB6F4), 821CC230 (cmpwi 0x247 at 821CC258) and the archive opened with 0x247 entries (li r6,0x247 at 821CC4D0). The Item Manager's own patch
        // file (patches/534507E9 - Item Manager.patch.toml, beside the server's) sets those three to the new limit, and the archive gets that many slots
        // (copies of slot 0 until an import fills one). The weapon's second number (its piece, checked against 0x2E0 at 821CB704 / 821CC268) is left
        // alone: a new slot takes the piece of a model of its own type. Numbers stay 14 a maker (the tables' layout).

        public const int GameModelSlots = 0x247;
        public const string LimitPatchFile = "534507E9 - Item Manager.patch.toml";
        static readonly (uint Address, uint Word, string What)[] LimitSites =
        {
            (0x821CB6F4, 0x2F0A0247, "the weapon list's model slot check (821CB638)"),
            (0x821CC258, 0x2F0B0247, "the weapon loader's model slot check (821CC230)"),
            (0x821CC4D0, 0x38C00247, "the weapon model archive's entry count (821CC230)"),
        };

        public static int ModelSlots(string data)
        {
            using (var f = File.OpenRead(Path.Combine(data, ModelAfs))) { var h = new byte[8]; f.Read(h, 0, 8); return BitConverter.ToInt32(h, 4); }
        }

        /// <summary>Gives the game n weapon model slots (more than it has): new archive slots and the patch that lets the game load them.</summary>
        public static string RaiseModelLimit(string game, int n)
        {
            if (GameRunning()) throw new Exception("close the game first");
            string data = Data(game) ?? throw new Exception("the game's DATA folder wasn't found");
            int now = ModelSlots(data);
            if (n <= now) throw new Exception("the limit is already " + now + "; pick a bigger number");
            if (n > 0x7FFF) throw new Exception("the most the game's checks can hold is 32767");
            Backup(data, ModelAfs);
            var d = File.ReadAllBytes(Path.Combine(data, ModelAfs));
            var entries = Afs.Read(d);
            int ntOff = BitConverter.ToInt32(d, 8 + 8 * entries.Count), ntSize = BitConverter.ToInt32(d, 12 + 8 * entries.Count);
            var names = new byte[ntSize]; Array.Copy(d, ntOff, names, 0, ntSize);
            var placeholder = new byte[entries[0].Size]; Array.Copy(d, entries[0].Off, placeholder, 0, placeholder.Length);
            int total = n, headerEnd = 8 + 8 * (total + 1);
            int pos = Up(headerEnd, 0x800);
            var offs = new int[total]; var sizes = new int[total];
            for (int i = 0; i < total; i++) { offs[i] = pos; sizes[i] = i < entries.Count ? entries[i].Size : placeholder.Length; pos = Up(pos + sizes[i], 0x800); }
            var newNames = new byte[total * 0x30];
            Array.Copy(names, 0, newNames, 0, Math.Min(names.Length, entries.Count * 0x30));
            for (int i = entries.Count; i < total; i++)
            {
                Array.Copy(names, 0, newNames, i * 0x30, 0x30);
                var nm = Encoding.ASCII.GetBytes(("IW___new_" + i.ToString("00000") + ".nbl").PadRight(32, '\0'));
                Array.Copy(nm, 0, newNames, i * 0x30, 32);
                BitConverter.GetBytes(placeholder.Length).CopyTo(newNames, i * 0x30 + 0x2C);
            }
            int namesAt = pos;
            var o = new byte[Up(namesAt + newNames.Length, 0x800)];
            Array.Copy(d, 0, o, 0, 4); BitConverter.GetBytes(total).CopyTo(o, 4);
            for (int i = 0; i < total; i++)
            {
                BitConverter.GetBytes(offs[i]).CopyTo(o, 8 + 8 * i); BitConverter.GetBytes(sizes[i]).CopyTo(o, 12 + 8 * i);
                if (i < entries.Count) Array.Copy(d, entries[i].Off, o, offs[i], sizes[i]); else Array.Copy(placeholder, 0, o, offs[i], sizes[i]);
            }
            BitConverter.GetBytes(namesAt).CopyTo(o, 8 + 8 * total); BitConverter.GetBytes(newNames.Length).CopyTo(o, 12 + 8 * total);
            Array.Copy(newNames, 0, o, namesAt, newNames.Length);
            File.WriteAllBytes(Path.Combine(data, ModelAfs), o);
            WriteLimitPatch(game, total);
            return "The game can now load " + total + " weapon models (was " + now + "): " + (total - now) + " new slots for imports. The patch is patches\\" + LimitPatchFile + ".";
        }

        static void WriteLimitPatch(string game, int n)
        {
            string dir = Path.Combine(game, "patches");
            Directory.CreateDirectory(dir);
            string serverPatch = Path.Combine(dir, "534507E9 - PSU Private Server.patch.toml");
            string hash = "723BE9A611E5EC09", title = "Phantasy Star Universe (online beta)";
            if (File.Exists(serverPatch))
                foreach (var line in File.ReadLines(serverPatch).Take(10))
                {
                    if (line.StartsWith("hash = ")) hash = line.Substring(7).Trim().Trim('"');
                    if (line.StartsWith("title_name = ")) title = line.Substring(13).Trim().Trim('"');
                }
            var sb = new StringBuilder();
            sb.AppendLine("# Written by the Item Manager (dev/Item Manager.exe): the weapon model limit. Undo all imports removes it.");
            sb.AppendLine("title_name = \"" + title + "\"");
            sb.AppendLine("title_id = \"534507E9\"");
            sb.AppendLine("hash = \"" + hash + "\"");
            sb.AppendLine();
            sb.AppendLine("[[patch]]");
            sb.AppendLine("    name = \"Item Manager: weapon model limit " + n + "\"");
            sb.AppendLine("    desc = \"Lets the game load " + n + " weapon models (was 583) from xf_ItemWeaponAll.afs\"");
            sb.AppendLine("    author = \"PSU 360 Beta Private Server Item Manager\"");
            sb.AppendLine("    is_enabled = true");
            foreach (var site in LimitSites)
            {
                sb.AppendLine();
                sb.AppendLine("    # " + site.What + ": " + GameModelSlots + " -> " + n);
                sb.AppendLine("    [[patch.be32]]");
                sb.AppendLine("        address = 0x" + site.Address.ToString("X8"));
                sb.AppendLine("        value = 0x" + ((site.Word & 0xFFFF0000) | (uint)n).ToString("X8"));
            }
            File.WriteAllText(Path.Combine(dir, LimitPatchFile), sb.ToString());
        }

        public static bool GameRunning() => System.Diagnostics.Process.GetProcessesByName("xenia_canary_netplay").Length > 0 || System.Diagnostics.Process.GetProcessesByName("xenia_canary").Length > 0;

        /// <summary>Writes the weapon into the game's files and dev/Imported Items.json. Returns what it did, in words.</summary>
        public static string Import(string game, Item psp, Slot slot, string modelPath, string copyFrom, int price, int sell, string name = null, bool withMoves = false, int element = -1, int elementPercent = -1, List<Item> withBulletsFrom = null)
        {
            string movesNote = "";
            if (withMoves)
            {
                if (GameRunning()) throw new Exception("close the game first (it reads these files when it starts)");
                try { movesNote = " Moves: " + Moves.ImportMissing(game, slot.Type) + "."; } catch (Exception e) { movesNote = " Moves not added: " + e.Message + "."; }
            }
            if (!string.IsNullOrWhiteSpace(name) && name.Trim() != psp.Name) psp = new Item { Number = psp.Number, Name = name.Trim(), Category = psp.Category, Type = psp.Type, Where = psp.Where, Order = psp.Order };
            if (GameRunning()) throw new Exception("close the game first (it reads these files when it starts)");
            string data = Data(game) ?? throw new Exception("the game's DATA folder wasn't found");
            foreach (var f in new[] { ParamNbl, TextNbl, ModelAfs }) Backup(data, f);
            // 1. the row
            var param = ReadNbl(File.ReadAllBytes(Path.Combine(data, ParamNbl)));
            var table = Param(param, slot.Type);
            var template = Rows(data, slot.Type).First(r => r.Number == copyFrom).Row;
            var row = (byte[])template.Clone();
            row[2] = (byte)slot.Index;
            if (element >= 0) row[ElementAt] = (byte)Math.Min(6, element);      // its color: the game paints the element's
            if (elementPercent >= 0) row[ElementPercentAt] = (byte)Math.Min(100, elementPercent);
            AddRow(table, slot.Maker, slot.Index, row);
            if (slot.Donor == -2)      // a new model slot (the raised limit): this number's weapon list entry takes it
            {
                var list = param.First(f => f.Name == "itemWeaponList.ynr").Data;
                int mineAt = (int)Be(list, 8) + (((slot.Type - 1) * 4 + slot.Maker) * ListPerMaker + slot.Index) * 4;
                list[mineAt] = (byte)(slot.Model >> 8); list[mineAt + 1] = (byte)slot.Model; list[mineAt + 2] = (byte)(slot.Piece >> 8); list[mineAt + 3] = (byte)slot.Piece;
            }
            if (slot.Donor >= 0)      // the borrowed model slot: this number's weapon list entry takes it, the donor (a number with no item) gives it up
            {
                var list = param.First(f => f.Name == "itemWeaponList.ynr").Data;
                int lr = (int)Be(list, 8), mineAt = lr + (((slot.Type - 1) * 4 + slot.Maker) * ListPerMaker + slot.Index) * 4, donorAt = lr + slot.Donor * 4;
                list[mineAt] = (byte)(slot.Model >> 8); list[mineAt + 1] = (byte)slot.Model; list[mineAt + 2] = (byte)(slot.Piece >> 8); list[mineAt + 3] = (byte)slot.Piece;
                for (int i = 0; i < 4; i++) list[donorAt + i] = 0xFF;
            }
            var details = DetailsOf(table.Data, slot.Maker, slot.Index);
            // 2. the name
            var texts = ReadNbl(File.ReadAllBytes(Path.Combine(data, TextNbl)));
            var text = texts.First(f => f.Name == MakerTexts[slot.Maker]);
            text.Data = SetLine(text.Data, slot.Type - 1, slot.Index, psp.Name);
            // 3. the model
            var model = GameModel(File.ReadAllBytes(modelPath), PieceNames(data, slot.Piece));
            if (PieceOf(model) == null) throw new Exception(Path.GetFileName(modelPath) + " has no 3D model in the 360's form");
            var afs = ReplaceAfs(File.ReadAllBytes(Path.Combine(data, ModelAfs)), slot.Model, model);
            File.WriteAllBytes(Path.Combine(data, ParamNbl), PsuServer.Data.Nbl.Pack(param));
            File.WriteAllBytes(Path.Combine(data, TextNbl), PsuServer.Data.Nbl.Pack(texts));
            File.WriteAllBytes(Path.Combine(data, ModelAfs), afs);
            var rows = ReadImported(game).Where(r => Convert.ToString(r["item"]) != slot.Number).ToList();
            string category = psp.Category == "Mags" ? "Mags" : "Weapons";      // the PSP's mags: a section of their own (creator: 'mag has to be a mags section under our game items too')
            var entry = new Dictionary<string, object> { ["item"] = slot.Number, ["name"] = psp.Name, ["category"] = category, ["type"] = psp.Type, ["price"] = price, ["sell"] = sell,
                ["from"] = psp.Where, ["model"] = Path.GetFileName(modelPath), ["modelSlot"] = slot.Model, ["statsFrom"] = copyFrom };
            foreach (var kv in details) entry[kv.Key] = kv.Value;
            rows.Add(entry);
            WriteImported(game, rows);
            PutInLists(game, slot.Number, psp.Name, psp.Type, price, sell, category);      // dev/All Items.json and dev/<Weapons|Mags>/<type>.json, at once
            if (withBulletsFrom != null) movesNote += " Bullets: " + ImportBullets(game, slot.Type, withBulletsFrom) + ".";
            return movesNote.TrimStart() + (movesNote.Length > 0 ? " " : "") + psp.Name + " is in the game as " + slot.Number + " (" + MakerNames[slot.Maker] + ", number " + slot.Index + "), model " + Path.GetFileName(modelPath)
                + ", stats of " + copyFrom + ". The private server knows it from its next start.";
        }

        /// <summary>
        /// A weapon's model archive with its files in the game's own order (added 2026-12-07: 'The model is still not visable for duke'): the
        /// beta's weapon archives are {.yna, .ynt, .ynj} (xf_ItemWeaponAll.afs, e.g. wp_xxx_mg_pl_03_03_l), the PSP DLC's often {.yna, .ynj, .ynt,
        /// .ynv, .ynm, filelist}; the model and its texture list go where the game's are, the rest after them, and the PSP's <model>_00.ynm (its
        /// own animation: an R-Mag's hover) is renamed <model>.ynm as the beta's weapons name theirs. Only the 0x60-byte file records in the header
        /// change (each is ciphered on its own), so the data, the pointers and the textures stay as they are. Unchanged when already so.
        /// </summary>
        public static byte[] GameOrder(byte[] d)
        {
            if (d == null || d.Length < 0x30) return d;
            string magic = Encoding.ASCII.GetString(d, 0, 4);
            if (magic != "NMLB" && magic != "NMLL") return d;
            var nbl = NpcViewer.Nbl.Read(d, 0, null, false, true);
            var names = nbl.Files.Select(f => f.Name).ToList();
            int Find(string ext) => names.FindIndex(n => n.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
            var first = new[] { Find(".yna"), Find(".ynt"), Find(".ynj") }.Where(i => i >= 0).ToList();
            var order = first.Concat(Enumerable.Range(0, names.Count).Where(i => !first.Contains(i))).ToList();
            // the PSP names a model's own animation <model>_00.ynm (a mag's hover, creator 2026-12-07: 'duke should be hovering'); the beta's weapons
            // carry theirs as <model>.ynm (e.g. wp_xxx_kn_un_01_25_l.ynm, wp_xxx_gr_mt_12_06_r.ynm), so it takes that name when none has it
            int model = Find(".ynj");
            string baseName = model >= 0 ? names[model].Substring(0, names[model].Length - 4) : null;
            int anim = baseName == null || names.Contains(baseName + ".ynm") ? -1 : names.IndexOf(baseName + "_00.ynm");
            if (order.SequenceEqual(Enumerable.Range(0, names.Count)) && anim < 0) return d;
            var o = (byte[])d.Clone();
            for (int k = 0; k < order.Count; k++) Array.Copy(d, 0x30 + 0x60 * order[k], o, 0x30 + 0x60 * k, 0x60);
            if (anim >= 0)
            {
                bool be = magic == "NMLB";
                uint key = be ? (uint)(d[28] << 24 | d[29] << 16 | d[30] << 8 | d[31]) : BitConverter.ToUInt32(d, 28);
                var bf = key != 0 ? new NpcViewer.Blowfish(key, !be) : null;
                int at = 0x30 + 0x60 * order.IndexOf(anim) + 16;
                var mid = new byte[0x30];
                Array.Copy(o, at, mid, 0, 0x30);
                if (bf != null) bf.Decrypt(mid, mid.Length);
                var name = Encoding.ASCII.GetBytes(baseName + ".ynm");
                if (name.Length < 0x20)
                {
                    for (int i = 0; i < 0x20; i++) mid[i] = i < name.Length ? name[i] : (byte)0;
                    if (bf != null) bf.Encrypt(mid, mid.Length);
                    Array.Copy(mid, 0, o, at, 0x30);
                }
            }
            return o;
        }

        /// <summary>
        /// A PSP weapon archive rebuilt as the beta's own (added 2026-12-07: 'I did not see duke. Model is missing'): the DLC Importer's .ynj is
        /// Models.Ynj's layout ('NYOB', big-endian size, the vertex data among the tables) and its .ynt/.yna/.ynm sizes big-endian, while the beta's
        /// weapon shapes are 'NYOB' with a little-endian size and the vertex region after the root (+0x10 its little-endian size, +0x14 its
        /// pointer) and every NY* file's size little-endian (xf_ItemWeaponAll.afs, e.g. wp_xxx_mg_pl_03_03_l: NYNN 68 00 00 00, NYTL 48 00 00 00,
        /// NYOB a8 25 00 00 .. 07 cc .. a0 1d 00 00 .. 08 10) - read the other way, the shape had no vertex data and drew nothing. So: the shape
        /// re-laid out (Clothes.Relayout, as the clothes pieces), the other sizes little-endian, the files in the game's order (GameOrder), packed
        /// (Nbl.Pack: no cipher, no compression) with the archive's picture section after it (its file records deciphered, as the archive has no key
        /// now; NMLB +0x20..+0x2F its header size, sizes and count). Unchanged when already so (the shape's size little-endian).
        /// </summary>
        /// Added 2026-12-10: names = the piece names the game asks for (PieceNames); the model's .yna/.ynt/.ynj take them, as the loader 821CBE40
        /// finds each part by name (sprintf name table[piece] + "nj"/"na"/"nt", strcmp 825EBAD0) and a PSP name is never found, and the files
        /// are packed with the beta's record tags (Nbl.Pack modelTags). An archive already laid out is renamed and re-tagged the same way.
        public static byte[] GameModel(byte[] d, IList<string> names = null)
        {
            if (d == null || d.Length < 0x30 || Encoding.ASCII.GetString(d, 0, 4) != "NMLB") return GameOrder(d);
            d = GameOrder(d);
            var files = ReadNbl(d);
            files.RemoveAll(f => f.Name.EndsWith("_filelist.rel", StringComparison.OrdinalIgnoreCase));      // the PSP's own list ('NUR'); the beta's weapon archives have none
            var shape = files.FirstOrDefault(f => f.Name.EndsWith(".ynj", StringComparison.OrdinalIgnoreCase));
            if (shape == null || shape.Data.Length < 0x20) return d;
            bool laid = BitConverter.ToInt32(shape.Data, 4) == shape.Data.Length - 8;
            bool renamed = RenameParts(files, names);
            if (laid && !renamed && Tagged(d)) return d;
            foreach (var f in files)
            {
                if (laid) break;
                if (f.Data.Length < 8 || f.Data[0] != 'N' || f.Data[1] != 'Y') continue;
                if (f == shape)
                {
                    var yptrs = f.Pointers.Select(p => new KeyValuePair<int, int>(p, (int)Be(f.Data, p))).ToList();
                    var (o, ptrs) = Clothes.Relayout(f.Data, yptrs, "NYOB");
                    f.Data = o; f.Pointers = ptrs;
                }
                else if (Be(f.Data, 4) == f.Data.Length - 8)
                {
                    uint size = Be(f.Data, 4);
                    BitConverter.GetBytes(size).CopyTo(f.Data, 4);
                }
            }
            var packed = PsuServer.Data.Nbl.Pack(files, true);
            // the picture section, after the packed archive, its file records deciphered
            int t = -1;
            for (int o = 0x800; o + 4 <= d.Length; o += 0x800) if (d[o] == 'T' && d[o + 1] == 'M' && d[o + 2] == 'L' && d[o + 3] == 'B') { t = o; break; }
            if (t < 0) return packed;
            var tex = new byte[d.Length - t]; Array.Copy(d, t, tex, 0, tex.Length);
            uint key = Be(d, 28);
            int n = (int)Be(tex, 12);
            if (key != 0)
            {
                var bf = new NpcViewer.Blowfish(key, false);
                for (int i = 0; i < n; i++)
                {
                    int at = 0x20 + 0x60 * i + 16;
                    if (at + 0x30 > tex.Length) break;
                    var mid = new byte[0x30]; Array.Copy(tex, at, mid, 0, 0x30);
                    bf.Decrypt(mid, mid.Length);
                    Array.Copy(mid, 0, tex, at, 0x30);
                }
            }
            var o2 = new byte[packed.Length + tex.Length];
            Array.Copy(packed, o2, packed.Length);
            Array.Copy(tex, 0, o2, packed.Length, tex.Length);
            Array.Copy(d, 0x20, o2, 0x20, 0x10);      // the picture section's header size, sizes and count, as they were
            return o2;
        }

        /// <summary>True when none of the archive's first three file records (.yna, .ynt, .ynj, GameOrder) is tagged STD (added 2026-12-10;
        /// the tags are outside the ciphered part).</summary>
        static bool Tagged(byte[] d)
        {
            int n = (int)Be(d, 12);
            for (int i = 0; i < Math.Min(n, 3) && 0x34 + 0x60 * i <= d.Length; i++)
                if (Encoding.ASCII.GetString(d, 0x30 + 0x60 * i, 4) == "STD\0") return false;
            return true;
        }

        /// <summary>
        /// The model's .yna/.ynt/.ynj renamed to the names the game asks for (added 2026-12-10): one model to one name, or by side (_l/_r) for a
        /// pair. The rest (its .ynm, .ynv) keep their names. True when a name changed.
        /// </summary>
        static bool RenameParts(List<PsuServer.Data.NblFile> files, IList<string> names)
        {
            if (names == null || names.Count == 0) return false;
            string Side(string b) => b.EndsWith("_l", StringComparison.OrdinalIgnoreCase) ? "l" : b.EndsWith("_r", StringComparison.OrdinalIgnoreCase) ? "r" : "";
            var have = files.Where(f => f.Name.EndsWith(".ynj", StringComparison.OrdinalIgnoreCase)).Select(f => f.Name.Substring(0, f.Name.Length - 4)).Distinct().ToList();
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (have.Count == 1 && names.Count == 1) map[have[0]] = names[0];
            else foreach (var h in have) { var w = names.FirstOrDefault(x => Side(x) == Side(h) && Side(h) != ""); if (w != null) map[h] = w; }
            bool changed = false;
            foreach (var f in files)
            {
                string ext = Path.GetExtension(f.Name).ToLowerInvariant();
                if (ext != ".yna" && ext != ".ynt" && ext != ".ynj") continue;
                if (!map.TryGetValue(f.Name.Substring(0, f.Name.Length - 4), out var to) || to + ext == f.Name) continue;
                f.Name = to + ext; changed = true;
            }
            return changed;
        }

        /// <summary>
        /// The model names (without .ynj) the game asks for when it loads a piece (added 2026-12-10): read from the game's own model archive of
        /// a weapon list entry with that piece (the Item Manager's backup of the files, before any import, when there is one). Empty if none.
        /// </summary>
        public static List<string> PieceNames(string data, int piece)
        {
            var found = new List<string>();
            if (piece < 0) return found;
            string Orig(string f) { string b = Path.Combine(data, BackupFolder, f); return File.Exists(b) ? b : Path.Combine(data, f); }
            var list = ReadNbl(File.ReadAllBytes(Orig(ParamNbl))).First(f => f.Name == "itemWeaponList.ynr").Data;
            int root = (int)Be(list, 8), n = (list.Length - root) / 4;
            var afs = File.ReadAllBytes(Orig(ModelAfs));
            var entries = NpcViewer.Afs.Read(afs);
            for (int k = 0; k < n && found.Count == 0; k++)
            {
                int m = Be16(list, root + k * 4);
                if (Be16(list, root + k * 4 + 2) != piece || m == 0xFFFF || m >= GameModelSlots || m >= entries.Count) continue;
                try
                {
                    var bytes = new byte[entries[m].Size]; Array.Copy(afs, entries[m].Off, bytes, 0, bytes.Length);
                    found = NpcViewer.Nbl.Read(bytes).Files.Where(f => f.Name.EndsWith(".ynj", StringComparison.OrdinalIgnoreCase)).Select(f => f.Name.Substring(0, f.Name.Length - 4)).ToList();
                }
                catch { }
            }
            return found;
        }

        /// <summary>The piece a model slot's weapon list entry names (added 2026-12-10); -1 none.</summary>
        static int PieceOfSlot(string data, int model)
        {
            var list = ReadNbl(File.ReadAllBytes(Path.Combine(data, ParamNbl))).First(f => f.Name == "itemWeaponList.ynr").Data;
            int root = (int)Be(list, 8), n = (list.Length - root) / 4;
            for (int k = 0; k < n; k++) if (Be16(list, root + k * 4) == model) return Be16(list, root + k * 4 + 2);
            return -1;
        }

        /// <summary>Imported weapons already in the model archive put in the game's order (GameOrder), named and tagged as the game's own
        /// (GameModel, 2026-12-10). Returns how many were changed.</summary>
        public static int FixModelOrder(string game)
        {
            string data = Data(game);
            if (data == null || GameRunning()) return 0;
            var slots = ReadImported(game).Where(r => r.ContainsKey("modelSlot")).Select(r => Convert.ToInt32(r["modelSlot"])).Distinct().ToList();
            if (slots.Count == 0) return 0;
            string path = Path.Combine(data, ModelAfs);
            var afs = File.ReadAllBytes(path);
            var entries = NpcViewer.Afs.Read(afs);
            int changed = 0;
            foreach (int slot in slots)
            {
                if (slot < 0 || slot >= entries.Count) continue;
                var e = entries[slot];
                var bytes = new byte[e.Size]; Array.Copy(afs, e.Off, bytes, 0, e.Size);
                var fixedBytes = GameModel(bytes, PieceNames(data, PieceOfSlot(data, slot)));
                if (ReferenceEquals(fixedBytes, bytes) || fixedBytes.SequenceEqual(bytes)) continue;
                if (changed == 0) Backup(data, ModelAfs);
                afs = ReplaceAfs(afs, slot, fixedBytes);
                entries = NpcViewer.Afs.Read(afs);
                changed++;
            }
            if (changed > 0) File.WriteAllBytes(path, afs);
            return changed;
        }

        /// <summary>The other files tools/pc_items.py writes (added 2026-12-22, the PC patch's items): their first copies are in the same backup folder.</summary>
        static readonly string[] PcItemFiles = { "xf_BoardParam.nbl", "xf_ItemShopData.afs", "xf_ItemExplaneTex_AE.afs",
            "xf_ItemExplaneTex_F.afs", "xf_ItemExplaneTex_G.afs",      // F and G: tools/item_explain.py lays them out as AE (added 2026-12-22)
            "ga_Text_F.nbl", "ga_Text_G.nbl",      // added 2026-12-22: the imported items' French and German names (tools/pc_items.py, at their AE lines)
            "xf_ItemTechAll.afs", "ga_PlyCommon.nbl" };      // added 2026-12-22: tools/aoti_arts.py (the new arts' effects, their MotTbl rows)

        /// <summary>Puts the game's files back as they were before the first import, and forgets every import. sheets (added 2026-12-22):
        /// also take the item tools' rows out of the private server's sheets (UndoSheets); false for the dev check on a copy of the game folder.</summary>
        public static string UndoAll(string game, bool sheets = true)
        {
            if (GameRunning()) throw new Exception("close the game first");
            string data = Data(game) ?? throw new Exception("the game's DATA folder wasn't found");
            string dir = Path.Combine(data, BackupFolder);
            int n = 0;
            var files = new[] { ParamNbl, TextNbl, ModelAfs, Moves.MovesAfs, Clothes.PartsAfs, Clothes.TblNbl, Clothes.MakeNbl }.Concat(MagIcons.Files).Concat(PcItemFiles).ToList();
            if (Directory.Exists(dir))      // added 2026-12-22: any other first copy kept there (the room goods' xf_myroom_objpack.afs) goes back too
                files.AddRange(Directory.GetFiles(dir).Select(Path.GetFileName).Where(f => File.Exists(Path.Combine(data, f)) && !files.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList());
            foreach (var f in files)
                if (File.Exists(Path.Combine(dir, f))) { File.Copy(Path.Combine(dir, f), Path.Combine(data, f), true); n++; }
            if (Directory.Exists(dir))      // added 2026-12-22: a first copy kept as <file>.orig in a sub-folder (Object/xf_obj_npc.afs.orig, AOTI's NPC models: the NPC Model
                foreach (var o in Directory.GetFiles(dir, "*.orig", SearchOption.AllDirectories))      // Viewer opens the first xf_obj_npc.afs under DATA, so the backup keeps its .orig name)
                {
                    string rel = o.Substring(dir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), to = Path.Combine(data, rel.Substring(0, rel.Length - 5));
                    if (File.Exists(to)) { File.Copy(o, to, true); n++; }
                }
            foreach (var e in Items.ReadEdits(game).Values)      // names and stats changed by hand stay changed
            {
                if (!string.IsNullOrEmpty(e.name)) try { Rename(game, e.item, e.name); } catch (Exception) { }
                if (e.atp != null && e.ata != null && e.need != null && e.pp != null)
                    try { SetStats(game, e.item, new Stats { Atp = e.atp.Value, Ata = e.ata.Value, Need = e.need.Value, Pp = e.pp.Value, Element = e.element ?? -1, ElementPercent = e.elementPercent ?? -1 }); } catch (Exception) { }
            }
            string limitPatch = Path.Combine(game, "patches", LimitPatchFile);
            if (File.Exists(limitPatch)) File.Delete(limitPatch);      // the model archive is back to 583 slots
            string magsPatch = Path.Combine(game, "patches", RMags.PatchFile);
            if (File.Exists(magsPatch)) File.Delete(magsPatch);        // no imported R-Mags any more
            var imports = ReadImported(game);
            int had = imports.Count;
            string sheetNote = sheets ? UndoSheets(game) : "";      // added 2026-12-22; before Imported Items.json goes (the tool reads it for the imported codes)
            TakeOutOfLists(game, imports);
            if (File.Exists(ImportedFile(game))) File.Delete(ImportedFile(game));
            return (n == 0 ? "Nothing to undo: no import was made." : "The game's files are back as they were (" + n + " files) and " + had + " import(s) forgotten.") + sheetNote;
        }

        /// <summary>
        /// The item tools' rows in the private server's sheets (added 2026-12-22): tools/pc_items.py, tools/aoti_shop_items.py and tools/aoti_arts.py
        /// add rows to sheets/item_values.json, item_details.json, photon_arts.json and shop_items.json for the items they put in, and the server
        /// has them built in (tools/gen.py makes its tables from the sheets), so after the files go back it would still price, sell and teach
        /// them. The Item Manager itself never changes a sheet: the sheets and gen are in the source checkout, not in the game folder. So when
        /// this Item Manager runs from a checkout's build (a folder above it holds tools/pc_items.py and sheets), it runs
        /// "python -I -X utf8 tools/pc_items.py undo-sheets &lt;game&gt;" there, which takes those rows out and runs gen; otherwise it says how.
        /// </summary>
        static string UndoSheets(string game)
        {
            const string how = "python -I -X utf8 tools/pc_items.py undo-sheets \"<game folder>\" in the source checkout, then rebuild the server";
            string root = null;
            for (var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "tools", "pc_items.py")) && Directory.Exists(Path.Combine(d.FullName, "sheets"))) { root = d.FullName; break; }
            if (root == null) return " The private server's sheets may still list imported items: run " + how + ".";
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("python", "-I -X utf8 tools/pc_items.py undo-sheets \"" + game.TrimEnd('\\', '/') + "\"")
                    { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    var err = p.StandardError.ReadToEndAsync();
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(300000)) { try { p.Kill(); } catch (Exception) { } return " The sheets weren't changed (tools/pc_items.py undo-sheets took too long): run " + how + "."; }
                    string last = (output + "\n" + err.Result).Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
                    return p.ExitCode == 0 ? " Sheets: " + last + " Rebuild the server to use them." : " The sheets weren't changed (" + last + "): run " + how + ".";
                }
            }
            catch (Exception ex) { return " The sheets weren't changed (" + ex.Message + "): run " + how + "."; }
        }
    }

    /// <summary>The Import window: the PSP weapon, a free number, its model (with a picture) and whose stats it takes.</summary>
    sealed class ImportForm : Form
    {
        static readonly Color Back = Color.FromArgb(30, 30, 36), PanelBack = Color.FromArgb(42, 42, 50), Ink = Color.FromArgb(220, 220, 230);
        public string Result;

        /// <summary>The PSP's mags (weapon types 26 STMag 'Pit...' and 27 SSMag 'Duke...') have no weapon type in the beta: they come in as one of its
        /// left-hand types (added 2026-12-06: 'The psp add-on has mags'; the quick way: their looks and names, acting like that weapon). Their archives
        /// are laid out like the beta's mechguns and crossbows (one left-hand piece).</summary>
        public static readonly (int Type, string Name)[] MagActsAs = { (23, "Mechguns"), (21, "Crossbows") };      // R-Mags (PSP 0x1B: left-hand guns, kind 1); the beta has no cards of its own (no stats to copy)
        public static readonly (int Type, string Name)[] TMagActsAs = { (25, "Wands"), (24, "Rods") };          // T-Mags (PSP 0x1A: technique weapons, kind 3 TItemWpnTech, like rods and wands)
        public static (int Type, string Name)[] ActsAsFor(Item i) => i.Number.Substring(2, 2).Equals("1A", StringComparison.OrdinalIgnoreCase) ? TMagActsAs : MagActsAs;
        public static bool IsMag(Item i) => i.Number.Length == 8 && i.Number.StartsWith("01") && (i.Number.Substring(2, 2) == "1A" || i.Number.Substring(2, 2) == "1B");
        public int RetryAs = -1;      // the 'acts like' choice changed: open again with it

        public ImportForm(string game, Item psp, List<Item> gameItems, int actsAs = 23)
        {
            Text = "Import into the game: " + psp.Name;
            Width = 760; Height = 560; StartPosition = FormStartPosition.CenterParent;
            BackColor = Back; ForeColor = Ink; Font = new Font("Segoe UI", 9.5f);
            int type = Convert.ToInt32(psp.Number.Substring(2, 2), 16), pspIndex = Convert.ToInt32(psp.Number.Substring(4, 2), 16);
            int pspType = type;
            bool mag = IsMag(psp);
            var choices = mag ? ActsAsFor(psp) : MagActsAs;
            if (mag && !choices.Any(a => a.Type == actsAs)) actsAs = choices[0].Type;      // each kind of mag its own default (T-Mags: wands, R-Mags: mechguns)
            bool rmag = mag && RMags.IsRMag(psp.Number);
            if (mag) { type = actsAs; psp = new Item { Number = psp.Number, Name = psp.Name, Category = "Mags", Type = (rmag ? "R-Mags" : "T-Mags") + " (as " + choices.First(a => a.Type == actsAs).Name + ")", Where = psp.Where, Order = psp.Order }; }
            string data = Importer.Data(game);
            var taken = new HashSet<string>(gameItems.Select(i => i.Number).Concat(Importer.ReadImported(game).Select(r => Convert.ToString(r["item"]))), StringComparer.OrdinalIgnoreCase);
            var slots = data == null ? new List<Importer.Slot>() : Importer.FreeSlots(data, type, taken);
            var models = Importer.PspModels(game, pspType);
            var rows = data == null ? new List<(string Number, byte[] Row)>() : Importer.Rows(data, type);
            ComboBox Combo() => new ComboBox { Width = 330, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = PanelBack, ForeColor = Ink };
            var number = Combo(); var model = Combo(); var stats = Combo();
            foreach (var s in slots) number.Items.Add(s);
            foreach (var m in models) model.Items.Add(Path.GetFileNameWithoutExtension(m));
            foreach (var r in rows) stats.Items.Add(r.Number + "  " + (gameItems.FirstOrDefault(i => i.Number == r.Number)?.Name ?? ""));
            var nameBox = new TextBox { Width = 330, BackColor = PanelBack, ForeColor = Ink, Text = psp.Name };
            var price = new TextBox { Width = 90, BackColor = PanelBack, ForeColor = Ink, Text = "5000" };
            var sell = new TextBox { Width = 90, BackColor = PanelBack, ForeColor = Ink, Text = "500" };
            var picture = new PictureBox { Width = 330, Height = 330, BackColor = Color.FromArgb(60, 60, 70) };
            int missingMoves = 0;
            try { missingMoves = data == null ? 0 : Moves.Missing(game, data, type).Count; } catch (Exception) { }
            var element = new ComboBox { Width = 120, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = PanelBack, ForeColor = Ink };
            element.Items.AddRange(Importer.ElementNames);
            var elementPercent = new TextBox { Width = 50, BackColor = PanelBack, ForeColor = Ink };
            void FromTemplate()
            {
                if (stats.SelectedIndex < 0) return;
                var r = rows[stats.SelectedIndex].Row;
                element.SelectedIndex = Math.Min(6, (int)r[0x13]); elementPercent.Text = r[0x14].ToString();
            }
            int missingBullets = 0;
            try { missingBullets = Importer.MissingBullets(game, type, new HashSet<string>(gameItems.Select(i => i.Number).Concat(Importer.ReadImported(game).Select(r => Convert.ToString(r["item"]).ToUpperInvariant())), StringComparer.OrdinalIgnoreCase)).Count; } catch (Exception) { }
            var withBullets = new CheckBox { AutoSize = true, Checked = missingBullets > 0, Enabled = missingBullets > 0, ForeColor = Ink,
                Text = type < 14 || type > 23 ? "(not a gun)" : missingBullets > 0 ? "Also add this gun type's " + missingBullets + " element bullet(s) the game lacks (its colors and elements come from them)" : "The game already has all 6 element bullets for this gun type" };
            var withMoves = new CheckBox { AutoSize = true, Checked = missingMoves > 0, Enabled = missingMoves > 0, ForeColor = Ink,
                Text = missingMoves > 0 ? "Also bring the " + missingMoves + " move(s) of this weapon type the game lacks (from the PSP DLC)" : "The game already has every move the PSP DLC has for this weapon type" };
            var note = new Label { AutoSize = false, Width = 700, Height = 60 };
            var go = new Button { Text = "Import", Width = 120, FlatStyle = FlatStyle.Flat, BackColor = PanelBack, ForeColor = Ink };
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(10) };
            Label L(string t) => new Label { Text = t, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
            grid.Controls.Add(L("PSP weapon:")); grid.Controls.Add(L(psp.Name + "  (" + psp.Type + ", " + psp.Where + ")"));
            grid.Controls.Add(L("Name in the game:")); grid.Controls.Add(nameBox);
            if (mag)
            {
                var acts = new ComboBox { Width = 330, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = PanelBack, ForeColor = Ink };
                foreach (var a in choices) acts.Items.Add(rmag ? a.Name + " (left hand; its bullets; attacks by itself as on the PSP)" : a.Name + " (a technique weapon, as on the PSP; the classes that may use " + a.Name.ToLowerInvariant() + ")");
                acts.SelectedIndex = Math.Max(0, Array.FindIndex(choices, a => a.Type == actsAs));
                acts.SelectedIndexChanged += (s, e) => { if (choices[acts.SelectedIndex].Type != actsAs) { RetryAs = choices[acts.SelectedIndex].Type; DialogResult = DialogResult.Retry; Close(); } };
                grid.Controls.Add(L("Mag acts like:")); grid.Controls.Add(acts);
            }
            grid.Controls.Add(L("Free number:")); grid.Controls.Add(number);
            grid.Controls.Add(L("Model (PSP):")); grid.Controls.Add(model);
            grid.Controls.Add(L("Stats copied from:")); grid.Controls.Add(stats);
            var prices = new FlowLayoutPanel { AutoSize = true }; prices.Controls.AddRange(new Control[] { price, L("  sells for"), sell });
            grid.Controls.Add(L("Shop price:")); grid.Controls.Add(prices);
            var elementRow = new FlowLayoutPanel { AutoSize = true };
            elementRow.Controls.AddRange(new Control[] { element, L("  %"), elementPercent, L("  (its photon color, and its photon arts' color, follow the element)") });
            grid.Controls.Add(L("Element:")); grid.Controls.Add(elementRow);
            grid.Controls.Add(L("Moves:")); grid.Controls.Add(withMoves);
            grid.Controls.Add(L("Gun elements:")); grid.Controls.Add(withBullets);
            grid.Controls.Add(new Label()); grid.Controls.Add(picture);
            grid.Controls.Add(new Label()); grid.Controls.Add(go);
            Controls.Add(grid); Controls.Add(note); note.Dock = DockStyle.Bottom;
            if (number.Items.Count > 0) number.SelectedIndex = 0;
            stats.SelectedIndexChanged += (s, e) => FromTemplate();
            if (stats.Items.Count > 0) stats.SelectedIndex = stats.Items.Count - 1;
            string guess = "IW_" + pspType.ToString("00") + "_" + (pspIndex + 1).ToString("00");
            int g = models.FindIndex(m => Path.GetFileNameWithoutExtension(m).Equals(guess, StringComparison.OrdinalIgnoreCase));
            model.SelectedIndexChanged += (s, e) =>
            {
                try { var m = Importer.PieceOf(File.ReadAllBytes(models[model.SelectedIndex])); picture.Image?.Dispose(); picture.Image = m == null ? null : Render.Picture(m, picture.Width, picture.Height, 0.6f, 0.3f, 1f); }
                catch (Exception ex) { note.Text = "Can't draw that model: " + ex.Message; }
            };
            if (model.Items.Count > 0) model.SelectedIndex = g >= 0 ? g : 0;
            note.Text = slots.Count == 0 ? "No free number for this weapon type (each type has a fixed set of model slots the game can load)."
                : models.Count == 0 ? "No PSP models of this type: bring the PSP files in with the DLC Importer first."
                : slots.Count + " free number(s). The game's item files are backed up before the first import (DATA\\" + Importer.BackupFolder + "). Close the game first.";
            go.Enabled = slots.Count > 0 && models.Count > 0 && rows.Count > 0;
            go.Click += (s, e) =>
            {
                if (!int.TryParse(price.Text, out int p) || p < 0 || !int.TryParse(sell.Text, out int se) || se < 0) { note.Text = "Price and sell price must be whole numbers."; return; }
                Cursor = Cursors.WaitCursor;
                List<string> dupes;
                if (nameBox.Text.Trim().Length == 0) { note.Text = "Give it a name."; Cursor = Cursors.Default; return; }
                var named = new Item { Number = psp.Number, Name = nameBox.Text.Trim(), Category = psp.Category, Type = psp.Type, Where = psp.Where };
                try { dupes = Importer.Duplicates(game, named, models[model.SelectedIndex], gameItems); }
                catch (Exception ex) { dupes = new List<string> { "The check couldn't finish: " + ex.Message }; }
                Cursor = Cursors.Default;
                if (dupes.Count > 0 && MessageBox.Show(this, "Possible duplicate found:\r\n\r\n- " + string.Join("\r\n- ", dupes) + "\r\n\r\nAre you sure you want to import this?",
                        "Possible duplicate found", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                { note.Text = "Not imported."; return; }
                Cursor = Cursors.WaitCursor;
                try { Result = Importer.Import(game, psp, (Importer.Slot)number.SelectedItem, models[model.SelectedIndex], rows[stats.SelectedIndex].Number, p, se, nameBox.Text, withMoves.Checked, element.SelectedIndex, int.TryParse(elementPercent.Text, out int ep) ? Math.Max(0, Math.Min(100, ep)) : -1, withBullets.Checked ? gameItems : null); if (rmag) Result += RMags.Add(game, psp.Number, ((Importer.Slot)number.SelectedItem).Number); else if (mag) Result += RMags.AddTech(game, psp.Number, ((Importer.Slot)number.SelectedItem).Number); DialogResult = DialogResult.OK; Close(); }
                catch (Exception ex) { note.Text = "Couldn't import: " + ex.Message; }
                finally { Cursor = Cursors.Default; }
            };
        }
    }
}
