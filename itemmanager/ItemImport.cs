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
    /// Importing a PSP weapon into the game (creator 2026-12-06: 'make it a button option for us to import weapons from the Phantasy Star Portable into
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
            public int Type, Maker, Index, Model;
            public string Number => string.Format("01{0:X2}{1:X2}{2:X2}", Type, Index, Maker);
            public override string ToString() => Number + "  (" + MakerNames[Maker] + ", number " + Index + ")";
        }

        /// <summary>The free numbers of a weapon type: no row in its table, a model slot in the weapon list, used by no other number, and no item of the game's or an import's.</summary>
        public static List<Slot> FreeSlots(string data, int type, ISet<string> taken)
        {
            var files = ReadNbl(File.ReadAllBytes(Path.Combine(data, ParamNbl)));
            var p = Param(files, type).Data;
            var list = files.First(f => f.Name == "itemWeaponList.ynr").Data;
            int root = (int)Be(p, 8), listRoot = (int)Be(list, 8);
            var used = new Dictionary<int, int>();
            for (int at = listRoot; at + 4 <= list.Length; at += 4) { int m = Be16(list, at); if (m != 0xFFFF) used[m] = used.TryGetValue(m, out int k) ? k + 1 : 1; }
            var free = new List<Slot>();
            for (int maker = 0; maker < 4; maker++)
            {
                if (Be(p, root + 8 + maker * 4) == 0) continue;      // no group for that maker in this type
                for (int idx = 0; idx < MapSize; idx++)
                {
                    if (p[root + MapAt + maker * MapSize + idx] != 0xFF) continue;
                    int at = listRoot + (((type - 1) * 4 + maker) * ListPerMaker + idx) * 4;
                    if (at + 4 > list.Length) continue;
                    int model = Be16(list, at);
                    if (model == 0xFFFF || used[model] != 1) continue;
                    var s = new Slot { Type = type, Maker = maker, Index = idx, Model = model };
                    if (!taken.Contains(s.Number)) free.Add(s);
                }
            }
            return free;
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
            int insertAt = tables.Where(t => t > tables[maker]).DefaultIfEmpty(root).Min();
            int count = (insertAt - tables[maker]) / RowSize;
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

        public static string ImportedFile(string game) => Path.Combine(game, "dev", "Imported Items.json");

        public static List<Dictionary<string, object>> ReadImported(string game)
        {
            var f = ImportedFile(game);
            if (!File.Exists(f)) return new List<Dictionary<string, object>>();
            return ((object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(f))).OfType<Dictionary<string, object>>().ToList();
        }

        static void WriteImported(string game, List<Dictionary<string, object>> rows)
        {
            var js = new JavaScriptSerializer();
            File.WriteAllText(ImportedFile(game), "[" + Environment.NewLine + string.Join("," + Environment.NewLine, rows.Select(r => "  " + js.Serialize(r))) + Environment.NewLine + "]" + Environment.NewLine);
        }

        public static bool GameRunning() => System.Diagnostics.Process.GetProcessesByName("xenia_canary_netplay").Length > 0 || System.Diagnostics.Process.GetProcessesByName("xenia_canary").Length > 0;

        /// <summary>Writes the weapon into the game's files and dev/Imported Items.json. Returns what it did, in words.</summary>
        public static string Import(string game, Item psp, Slot slot, string modelPath, string copyFrom, int price, int sell)
        {
            if (GameRunning()) throw new Exception("close the game first (it reads these files when it starts)");
            string data = Data(game) ?? throw new Exception("the game's DATA folder wasn't found");
            foreach (var f in new[] { ParamNbl, TextNbl, ModelAfs }) Backup(data, f);
            // 1. the row
            var param = ReadNbl(File.ReadAllBytes(Path.Combine(data, ParamNbl)));
            var table = Param(param, slot.Type);
            var template = Rows(data, slot.Type).First(r => r.Number == copyFrom).Row;
            var row = (byte[])template.Clone();
            row[2] = (byte)slot.Index;
            AddRow(table, slot.Maker, slot.Index, row);
            var details = DetailsOf(table.Data, slot.Maker, slot.Index);
            // 2. the name
            var texts = ReadNbl(File.ReadAllBytes(Path.Combine(data, TextNbl)));
            var text = texts.First(f => f.Name == MakerTexts[slot.Maker]);
            text.Data = SetLine(text.Data, slot.Type - 1, slot.Index, psp.Name);
            // 3. the model
            var model = File.ReadAllBytes(modelPath);
            if (PieceOf(model) == null) throw new Exception(Path.GetFileName(modelPath) + " has no 3D model in the 360's form");
            var afs = ReplaceAfs(File.ReadAllBytes(Path.Combine(data, ModelAfs)), slot.Model, model);
            File.WriteAllBytes(Path.Combine(data, ParamNbl), PsuServer.Data.Nbl.Pack(param));
            File.WriteAllBytes(Path.Combine(data, TextNbl), PsuServer.Data.Nbl.Pack(texts));
            File.WriteAllBytes(Path.Combine(data, ModelAfs), afs);
            var rows = ReadImported(game).Where(r => Convert.ToString(r["item"]) != slot.Number).ToList();
            var entry = new Dictionary<string, object> { ["item"] = slot.Number, ["name"] = psp.Name, ["type"] = psp.Type, ["price"] = price, ["sell"] = sell,
                ["from"] = psp.Where, ["model"] = Path.GetFileName(modelPath), ["modelSlot"] = slot.Model, ["statsFrom"] = copyFrom };
            foreach (var kv in details) entry[kv.Key] = kv.Value;
            rows.Add(entry);
            WriteImported(game, rows);
            return psp.Name + " is in the game as " + slot.Number + " (" + MakerNames[slot.Maker] + ", number " + slot.Index + "), model " + Path.GetFileName(modelPath)
                + ", stats of " + copyFrom + ". The private server knows it from its next start.";
        }

        /// <summary>Puts the game's files back as they were before the first import, and forgets every import.</summary>
        public static string UndoAll(string game)
        {
            if (GameRunning()) throw new Exception("close the game first");
            string data = Data(game) ?? throw new Exception("the game's DATA folder wasn't found");
            string dir = Path.Combine(data, BackupFolder);
            int n = 0;
            foreach (var f in new[] { ParamNbl, TextNbl, ModelAfs })
                if (File.Exists(Path.Combine(dir, f))) { File.Copy(Path.Combine(dir, f), Path.Combine(data, f), true); n++; }
            int had = ReadImported(game).Count;
            if (File.Exists(ImportedFile(game))) File.Delete(ImportedFile(game));
            return n == 0 ? "Nothing to undo: no import was made." : "The game's files are back as they were (" + n + " files) and " + had + " import(s) forgotten.";
        }
    }

    /// <summary>The Import window: the PSP weapon, a free number, its model (with a picture) and whose stats it takes.</summary>
    sealed class ImportForm : Form
    {
        static readonly Color Back = Color.FromArgb(30, 30, 36), PanelBack = Color.FromArgb(42, 42, 50), Ink = Color.FromArgb(220, 220, 230);
        public string Result;

        public ImportForm(string game, Item psp, List<Item> gameItems)
        {
            Text = "Import into the game: " + psp.Name;
            Width = 760; Height = 560; StartPosition = FormStartPosition.CenterParent;
            BackColor = Back; ForeColor = Ink; Font = new Font("Segoe UI", 9.5f);
            int type = Convert.ToInt32(psp.Number.Substring(2, 2), 16), pspIndex = Convert.ToInt32(psp.Number.Substring(4, 2), 16);
            string data = Importer.Data(game);
            var taken = new HashSet<string>(gameItems.Select(i => i.Number).Concat(Importer.ReadImported(game).Select(r => Convert.ToString(r["item"]))), StringComparer.OrdinalIgnoreCase);
            var slots = data == null ? new List<Importer.Slot>() : Importer.FreeSlots(data, type, taken);
            var models = Importer.PspModels(game, type);
            var rows = data == null ? new List<(string Number, byte[] Row)>() : Importer.Rows(data, type);
            ComboBox Combo() => new ComboBox { Width = 330, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = PanelBack, ForeColor = Ink };
            var number = Combo(); var model = Combo(); var stats = Combo();
            foreach (var s in slots) number.Items.Add(s);
            foreach (var m in models) model.Items.Add(Path.GetFileNameWithoutExtension(m));
            foreach (var r in rows) stats.Items.Add(r.Number + "  " + (gameItems.FirstOrDefault(i => i.Number == r.Number)?.Name ?? ""));
            var price = new TextBox { Width = 90, BackColor = PanelBack, ForeColor = Ink, Text = "5000" };
            var sell = new TextBox { Width = 90, BackColor = PanelBack, ForeColor = Ink, Text = "500" };
            var picture = new PictureBox { Width = 330, Height = 330, BackColor = Color.FromArgb(60, 60, 70) };
            var note = new Label { AutoSize = false, Width = 700, Height = 60 };
            var go = new Button { Text = "Import", Width = 120, FlatStyle = FlatStyle.Flat, BackColor = PanelBack, ForeColor = Ink };
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(10) };
            Label L(string t) => new Label { Text = t, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
            grid.Controls.Add(L("PSP weapon:")); grid.Controls.Add(L(psp.Name + "  (" + psp.Type + ", " + psp.Where + ")"));
            grid.Controls.Add(L("Free number:")); grid.Controls.Add(number);
            grid.Controls.Add(L("Model (PSP):")); grid.Controls.Add(model);
            grid.Controls.Add(L("Stats copied from:")); grid.Controls.Add(stats);
            var prices = new FlowLayoutPanel { AutoSize = true }; prices.Controls.AddRange(new Control[] { price, L("  sells for"), sell });
            grid.Controls.Add(L("Shop price:")); grid.Controls.Add(prices);
            grid.Controls.Add(new Label()); grid.Controls.Add(picture);
            grid.Controls.Add(new Label()); grid.Controls.Add(go);
            Controls.Add(grid); Controls.Add(note); note.Dock = DockStyle.Bottom;
            if (number.Items.Count > 0) number.SelectedIndex = 0;
            if (stats.Items.Count > 0) stats.SelectedIndex = stats.Items.Count - 1;
            string guess = "IW_" + type.ToString("00") + "_" + (pspIndex + 1).ToString("00");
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
                try { Result = Importer.Import(game, psp, (Importer.Slot)number.SelectedItem, models[model.SelectedIndex], rows[stats.SelectedIndex].Number, p, se); DialogResult = DialogResult.OK; Close(); }
                catch (Exception ex) { note.Text = "Couldn't import: " + ex.Message; }
                finally { Cursor = Cursors.Default; }
            };
        }
    }
}
