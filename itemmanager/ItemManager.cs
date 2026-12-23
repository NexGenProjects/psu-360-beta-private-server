using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using NpcViewer;

namespace ItemManager
{
    /// <summary>
    /// The Item Manager (added 2026-12-05: 'it manages all of the items in the game. It allows us to see, edit, manage all items in the game and see
    /// their numbers in the game and it allows us to look at the PSP game items as well and it will also let us see all the photon arts with their
    /// animations as well as weapon animations'). Step 1: every item of the game with its number (dev/All Items.json, which the private server writes at
    /// each start from sheets/item_catalog.json), the photon arts (the disk items), and the PSP's items (Phantasy Star Portable 2 Infinity's item texts,
    /// which the DLC Importer brought into DATA/DLC-PSP). Editing, the animations and importing weapons come next.
    /// Dev check: --list &lt;game|psp&gt; [game folder] prints the counts without the window.
    /// </summary>
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 3 && args[0] == "--list-type")      // dev check: --list-type <psp|game> <game folder> <first hex number prefix>: every item whose number starts so
            {
                var list = args[1] == "psp" ? Items.Psp(args[2], out _) : Items.Game(args[2], out _);
                foreach (var i in list.Where(i => i.Number.StartsWith(args[3], StringComparison.OrdinalIgnoreCase))) Console.WriteLine(i.Number + "  " + i.Category + " / " + i.Type + "  " + i.Name + "  (" + i.Where + ")");
                return 0;
            }
            if (args.Length >= 2 && args[0] == "--list")
            {
                string root = args.Length > 2 ? args[2] : Items.GameFolder(AppDomain.CurrentDomain.BaseDirectory);
                try
                {
                    var list = args[1] == "psp" ? Items.Psp(root, out string from) : Items.Game(root, out from);
                    Console.WriteLine(list.Count + " items from " + from);
                    foreach (var g in list.GroupBy(i => i.Category)) Console.WriteLine("  " + g.Key + ": " + g.Count() + "  e.g. " + string.Join(", ", g.Take(3).Select(i => i.Number + " " + i.Name)));
                    return list.Count > 0 ? 0 : 2;
                }
                catch (Exception e) { Console.WriteLine("failed: " + e.Message); return 1; }
            }
            if (args.Length >= 4 && args[0] == "--import-shot")      // dev check: a picture of the Import window for a PSP item
            {
                Application.EnableVisualStyles();
                var mine = Items.Game(args[1], out _); Items.gameItems = mine;
                var psp = Items.Psp(args[1], out _).First(x => x.Number == args[2].ToUpperInvariant());
                Form f = psp.Number.StartsWith("09") ? (Form)new ClothesImportForm(args[1], psp, mine) : new ImportForm(args[1], psp, mine);
                f.Shown += (s2, e2) => { Application.DoEvents(); using (var bmp = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height)); bmp.Save(args[3]); } f.Close(); };
                Application.Run(f);
                return 0;
            }
            if (args.Length >= 4 && args[0] == "--import-clothes")      // dev check: --import-clothes <game folder> <PSP number> <free number|first> [name]: a clothes import
            {
                try
                {
                    var mine = Items.Game(args[1], out _); Items.gameItems = mine;
                    var psp = Items.Psp(args[1], out _).First(x => x.Number == args[2].ToUpperInvariant());
                    int type = Convert.ToInt32(psp.Number.Substring(2, 2), 16);
                    var taken = new HashSet<string>(mine.Select(i => i.Number).Concat(Importer.ReadImported(args[1]).Select(r => Convert.ToString(r["item"]).ToUpperInvariant())), StringComparer.OrdinalIgnoreCase);
                    var free = Clothes.FreeNumbers(Importer.Data(args[1]), type, taken);
                    Console.WriteLine(psp.Name + " (" + psp.Type + "): missing " + (Clothes.Missing(args[1], psp) ?? "nothing") + "; " + free.Count + " free: " + string.Join(",", free.Take(12)));
                    Console.WriteLine("duplicates: " + string.Join("; ", Importer.Duplicates(args[1], psp, null, mine)));
                    int own = Clothes.PspNumber(args[1], psp);      // the PSP row's number, not the code's NN (added 2026-12-22)
                    Console.WriteLine("codes " + string.Join(" / ", Clothes.NextCodes(Importer.Data(args[1]), type, taken) ?? new[] { "none free" }));
                    Console.WriteLine("own number " + own + " open: " + Clothes.OwnNumberOpen(Importer.Data(args[1]), type, own));
                    int n = args[3] == "first" ? free[0] : args[3] == "own" ? own : int.Parse(args[3]);
                    Console.WriteLine(Clothes.Import(args[1], psp, n, args.Length > 4 ? args[4] : psp.Name, 3000, 300));
                    return 0;
                }
                catch (Exception e) { Console.WriteLine("failed: " + e); return 1; }
            }
            if (args.Length >= 3 && args[0] == "--clothes-piece")      // dev check: --clothes-piece <game folder> <PSP piece name> <out file>: one converted piece archive
            {
                try { File.WriteAllBytes(args[3], Clothes.Piece(Importer.Data(args[1]), Clothes.PspPieces(args[1])[args[2]], args[2])); Console.WriteLine("ok"); return 0; }
                catch (Exception e) { Console.WriteLine("failed: " + e); return 1; }
            }
            if (args.Length >= 3 && args[0] == "--dup-check")      // dev check: --dup-check <game folder> <PSP number> [model file name]: what the duplicate check finds
            {
                var mine = Items.Game(args[1], out _); Items.gameItems = mine;
                var psp = Items.Psp(args[1], out _).First(x => x.Number == args[2].ToUpperInvariant());
                var models = Importer.PspModels(args[1], Convert.ToInt32(psp.Number.Substring(2, 2), 16));
                string model = args.Length > 3 ? models.FirstOrDefault(m => Path.GetFileNameWithoutExtension(m) == args[3]) : null;
                var found = Importer.Duplicates(args[1], psp, model, mine);
                Console.WriteLine(psp.Name + (model != null ? " with " + Path.GetFileName(model) : "") + ": " + (found.Count == 0 ? "no duplicate" : string.Join(" | ", found)));
                return 0;
            }
            if (args.Length >= 4 && args[0] == "--rename-check")      // dev check: --rename-check <game folder> <number> <new name>: renames it in the game's text and reads it back
            {
                string before = Importer.GameName(args[1], args[2]);
                Importer.Rename(args[1], args[2], args[3]);
                string after = Importer.GameName(args[1], args[2]), first = Importer.OriginalName(args[1], args[2]);
                Console.WriteLine(args[2] + ": " + before + " -> " + after + " (original " + first + ")");
                return after == args[3] ? 0 : 1;
            }
            if (args.Length >= 2 && args[0] == "--free")      // dev check: --free <game folder>: free numbers of every weapon type
            {
                var mine = Items.Game(args[1], out _);
                var taken = new HashSet<string>(mine.Select(x => x.Number));
                string data = Importer.Data(args[1]); int total = 0;
                for (int t = 1; t <= 25; t++) { var f = Importer.FreeSlots(data, t, taken); total += f.Count; Console.WriteLine("type " + t + ": " + f.Count + " free (" + f.Count(x => x.Donor >= 0) + " borrowing a model slot, " + f.Select(x => x.Maker).Distinct().Count() + " makers)"); }
                Console.WriteLine("all types: " + total + " (each type counted on its own; borrowed slots are shared between types)");
                return 0;
            }
            if (args.Length >= 7 && args[0] == "--stats-check")      // dev check: --stats-check <game folder> <number> <attack> <accuracy> <pp> <need>: sets them as Save change does
            {
                var before = Importer.StatsOf(args[1], args[2]);
                var st = new Importer.Stats { Atp = int.Parse(args[3]), Ata = int.Parse(args[4]), Pp = int.Parse(args[5]), Need = int.Parse(args[6]), Element = args.Length > 7 ? int.Parse(args[7]) : -1, ElementPercent = args.Length > 8 ? int.Parse(args[8]) : -1 };
                var nums = Importer.SetStats(args[1], args[2], st);
                var edits = Items.ReadEdits(args[1]);
                edits[args[2]] = new Items.Edit { item = args[2], atp = st.Atp, ata = st.Ata, pp = st.Pp, need = st.Need, element = st.Element, elementPercent = st.ElementPercent, detail = (string)nums["detail"], tail = (string)nums["tail"], equip = (string)nums["equip"], grindPp = (string)nums["grindPp"], grindAtp = (string)nums["grindAtp"] };
                Items.WriteEdits(args[1], edits);
                var after = Importer.StatsOf(args[1], args[2]); var first = Importer.OriginalStats(args[1], args[2]);
                Console.WriteLine(args[2] + ": attack " + before.Atp + " -> " + after.Atp + ", accuracy " + before.Ata + " -> " + after.Ata + ", PP " + before.Pp + " -> " + after.Pp + ", need " + before.Need + " -> " + after.Need + ", element " + before.Element + "/" + before.ElementPercent + " -> " + after.Element + "/" + after.ElementPercent + " (original attack " + first.Atp + "); detail " + nums["detail"]);
                return 0;
            }
            if (args.Length >= 4 && args[0] == "--convert-moves")      // dev check: --convert-moves <game folder> <PSP archive file name, e.g. 01_DK_SWORD_M.nbl> <out.nbl>
            {
                var path = Moves.PspArchives(args[1])[args[2]];
                var files = Importer.ReadNbl(File.ReadAllBytes(path)).Where(f => f.Name.EndsWith(".nom")).Select(f => Moves.Convert(f.Name, f.Data)).ToList();
                File.WriteAllBytes(args[3], PsuServer.Data.Nbl.Pack(files));
                Console.WriteLine(files.Count + " moves converted from " + path);
                return 0;
            }
            if (args.Length >= 3 && args[0] == "--moves-missing")      // dev check: --moves-missing <game folder> <type>
            {
                var m = Moves.Missing(args[1], Importer.Data(args[1]), int.Parse(args[2]));
                Console.WriteLine(m.Count + ": " + string.Join(", ", m.Select(x => x.Name)));
                return 0;
            }
            if (args.Length >= 3 && args[0] == "--import-moves")      // dev check: --import-moves <game folder> <type> [act]: adds the PSP DLC's missing moves, then takes the archives out to the moves folder
            {
                Console.WriteLine(Moves.ImportMissing(args[1], int.Parse(args[2]), args.Length > 3 ? args[3] : null));
                Items.TakeOutMoves(Importer.Data(args[1]));
                return 0;
            }
            if (args.Length >= 5 && args[0] == "--anim-file")      // dev check: --anim-file <game folder for models> <moves file in the moves folder> <move> <out.png>
            {
                Application.EnableVisualStyles();
                var form = new NpcViewer.AnimForm(Items.DataFolder(args[1]), args[2], args[3], new[] { Items.MovesFolder }) { Shot = args[4] };
                Application.Run(form);
                Console.WriteLine(form.StatusText);
                return 0;
            }
            if (args.Length >= 3 && args[0] == "--tex")      // dev check: --tex <game folder> <weapon model slot or IW name prefix>...: its textures
            {
                string data = Items.DataFolder(args[1]); var d = File.ReadAllBytes(Path.Combine(data, "xf_ItemWeaponAll.afs")); var all = Afs.Read(d);
                foreach (var a in args.Skip(2))
                {
                    byte[] b; string label = a;
                    if (File.Exists(a)) b = File.ReadAllBytes(a);
                    else { var e = int.TryParse(a, out int k) ? all[k] : all.First(x => x.Name.StartsWith(a)); b = new byte[e.Size]; Array.Copy(d, e.Off, b, 0, b.Length); label = e.Name; }
                    var nbl = NpcViewer.Nbl.Read(b);
                    var tex = NpcViewer.Model.LoadTextures(b, nbl.Key);
                    string dump = Environment.GetEnvironmentVariable("IM_TEXDUMP");
                    if (!string.IsNullOrEmpty(dump))
                        foreach (var t in tex)
                            using (var bmp = new Bitmap(t.W, t.H))
                            {
                                for (int yy = 0; yy < t.H; yy++) for (int xx = 0; xx < t.W; xx++) bmp.SetPixel(xx, yy, Color.FromArgb(t.Argb[yy * t.W + xx]));
                                bmp.Save(Path.Combine(dump, t.Name.Replace(".xvr", ".png")));
                            }
                    Console.WriteLine(Path.GetFileName(label) + " [" + string.Join(", ", nbl.Files.Select(f => f.Name)) + "]: " + string.Join(", ", tex.Select(t => t.Name + " " + t.W + "x" + t.H)));
                }
                return 0;
            }
            if (args.Length >= 3 && args[0] == "--bullets")      // dev check: --bullets <game folder> <gun type>: adds its missing element bullets
            {
                var mine = Items.Game(args[1], out _);
                Console.WriteLine(Importer.ImportBullets(args[1], int.Parse(args[2]), mine));
                return 0;
            }
            if (args.Length >= 3 && args[0] == "--limit")      // dev check: --limit <game folder> <n>: raises the weapon model limit
            {
                Console.WriteLine(Importer.RaiseModelLimit(args[1], int.Parse(args[2])));
                return 0;
            }
            if (args.Length >= 5 && args[0] == "--part-check")      // dev check: --part-check <game folder> <PSP part archive> <game part name> <out folder>: converts the PSP part's shape, pictures both
            {
                string data = Items.DataFolder(args[1]);
                var psp = NpcViewer.Nbl.Read(File.ReadAllBytes(args[2]));
                var pf = psp.Files[0]; var raw = new byte[pf.Size]; Array.Copy(psp.Body, pf.Pos, raw, 0, raw.Length);
                var bytes = File.ReadAllBytes(args[2]); bool be = System.Text.Encoding.ASCII.GetString(bytes, 0, 4) == "NMLB";
                uint U(int o) => be ? (uint)(bytes[o] << 24 | bytes[o + 1] << 16 | bytes[o + 2] << 8 | bytes[o + 3]) : BitConverter.ToUInt32(bytes, o);
                int hdr = (int)U(8), unc = (int)U(16), comp = (int)U(20), ptrLen = (int)U(24);
                int dataAt = (hdr + 0x7FF) & ~0x7FF, ptrAt = (dataAt + (comp != 0 ? comp : unc) + 0x7FF) & ~0x7FF;
                var inner = new NpcViewer.Models.Inner { Name = pf.Name, Bytes = raw };
                for (int i = 0; i < ptrLen / 4; i++) { int p = (int)U(ptrAt + 4 * i); if (p >= pf.Pos && p + 4 <= pf.Pos + pf.Size) inner.Ptrs.Add(new KeyValuePair<int, int>(p - pf.Pos, BitConverter.ToInt32(raw, p - pf.Pos) - pf.Pos)); }
                Encoding.ASCII.GetBytes("NUOB").CopyTo(inner.Bytes, 0);
                var ynj = NpcViewer.Models.Ynj(inner, out var yptrs);
                Console.WriteLine(pf.Name + " " + raw.Length + " bytes, " + inner.Ptrs.Count + " pointers -> NYOB " + ynj.Length + " bytes, " + yptrs.Count + " pointers");
                Model Shape(byte[] obj, List<int> ptrs)
                {
                    var arc = PsuServer.Data.Nbl.Pack(new List<PsuServer.Data.NblFile> { new PsuServer.Data.NblFile { Name = "part.ynj", Data = obj, Pointers = ptrs } });
                    var n = NpcViewer.Nbl.Read(arc); return Model.LoadShape(n, n.Files[0], null, new List<Texture>());
                }
                var mine = Shape(ynj, yptrs.Select(p => p.Key).ToList());
                Console.WriteLine("converted: " + mine.Tris.Count + " triangles, centre " + mine.Cx + "," + mine.Cy + "," + mine.Cz + " radius " + mine.Radius);
                using (var bmp = Render.Picture(mine, 400, 500, 0.5f, 0.1f, 1f)) bmp.Save(Path.Combine(args[4], "part_psp.png"));
                var d = File.ReadAllBytes(Path.Combine(data, "xf_PlyDrawResParts.afs")); var e = Afs.Read(d).First(x => x.Name.StartsWith(args[3]));
                var gb = new byte[e.Size]; Array.Copy(d, e.Off, gb, 0, gb.Length);
                var gf = Importer.ReadNbl(gb).First(f => f.Name.EndsWith("_res_00.ynr"));
                var gdata = (byte[])gf.Data.Clone(); Encoding.ASCII.GetBytes("NYOB").CopyTo(gdata, 0);
                var theirs = Shape(gdata, gf.Pointers);
                Console.WriteLine("game's own: " + theirs.Tris.Count + " triangles, centre " + theirs.Cx + "," + theirs.Cy + "," + theirs.Cz + " radius " + theirs.Radius);
                using (var bmp = Render.Picture(theirs, 400, 500, 0.5f, 0.1f, 1f)) bmp.Save(Path.Combine(args[4], "part_360.png"));
                return 0;
            }
            if (args.Length >= 3 && args[0] == "--dump-tex")      // dev check: --dump-tex <archive.nbl> <out folder>: every texture of the archive as a PNG
            {
                var d = File.ReadAllBytes(args[1]);
                var nbl = NpcViewer.Nbl.Read(d, 0, null, false, true);
                Directory.CreateDirectory(args[2]);
                foreach (var t in NpcViewer.Model.LoadTextures(d, nbl.Key))
                {
                    using (var bmp = new Bitmap(t.W, t.H, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    {
                        var bits = bmp.LockBits(new Rectangle(0, 0, t.W, t.H), System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
                        System.Runtime.InteropServices.Marshal.Copy(t.Argb, 0, bits.Scan0, t.W * t.H);
                        bmp.UnlockBits(bits);
                        bmp.Save(Path.Combine(args[2], Path.GetFileNameWithoutExtension(t.Name) + ".png"));
                    }
                    Console.WriteLine(t.Name + " " + t.W + "x" + t.H);
                }
                return 0;
            }
            if (args.Length >= 3 && args[0] == "--find-tex")      // dev check: --find-tex <folder> <text>: every archive (nbl, and each entry of an afs) whose texture names hold text
            {
                int Find(byte[] d, string m) { var b = Encoding.ASCII.GetBytes(m); for (int i = 0; i + 4 <= d.Length; i += 4) if (d[i] == b[0] && d[i + 1] == b[1] && d[i + 2] == b[2] && d[i + 3] == b[3]) return i; return -1; }
                void Look(string where, byte[] d)
                {
                    try
                    {
                        if (d.Length < 0x40) return;
                        string magic = Encoding.ASCII.GetString(d, 0, 4);
                        if (magic != "NMLB" && magic != "NMLL") return;
                        var nbl = NpcViewer.Nbl.Read(d, 0, null, false, true);
                        int t = Find(d, "TMLB"); if (t < 0) t = Find(d, "TMLL"); if (t < 0) return;
                        var tm = NpcViewer.Nbl.Read(d, t, nbl.Key, false, true);
                        var hit = tm.Files.Select(f => f.Name).Where(n => n.IndexOf(args[2], StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                        if (hit.Count > 0) Console.WriteLine(where + ": " + tm.Files.Count + " textures, " + string.Join(", ", hit.Take(12)));
                    }
                    catch (Exception) { }
                }
                foreach (var f in Directory.EnumerateFiles(args[1], "*.*", SearchOption.TopDirectoryOnly))
                {
                    var len = new FileInfo(f).Length;
                    if (f.EndsWith(".nbl", StringComparison.OrdinalIgnoreCase) && len < 80000000) Look(Path.GetFileName(f), File.ReadAllBytes(f));
                    else if (f.EndsWith(".afs", StringComparison.OrdinalIgnoreCase) && len < 400000000)
                    {
                        var d = File.ReadAllBytes(f);
                        foreach (var e in NpcViewer.Afs.Read(d)) { if (e.Size < 0x40) continue; var b = new byte[e.Size]; Array.Copy(d, e.Off, b, 0, e.Size); Look(Path.GetFileName(f) + "/" + e.Name, b); }
                    }
                }
                return 0;
            }
            if (args.Length >= 2 && args[0] == "--mag-icons") { Console.WriteLine(MagIcons.Install(args[1]) ? "icons drawn" : "icons not drawn"); return 0; }      // dev check: the PSP mag icons into the icon picture
            if (args.Length >= 3 && args[0] == "--piece-names") { Console.WriteLine(string.Join(",", Importer.PieceNames(Importer.Data(args[1]), int.Parse(args[2])))); return 0; }      // dev check (added 2026-12-10): the model names the game asks for a piece
            if (args.Length >= 4 && args[0] == "--game-model") { File.WriteAllBytes(args[2], Importer.GameModel(File.ReadAllBytes(args[1]), args[3].Split(','))); return 0; }      // dev check (added 2026-12-10): one archive through GameModel with the given names
            if (args.Length >= 2 && args[0] == "--fix-models") { Console.WriteLine(Importer.FixModelOrder(args[1]) + " model(s) put in the game's order"); return 0; }      // dev check: imported models in the game's file order
            if (args.Length >= 2 && args[0] == "--mag-section") { Console.WriteLine(Importer.FixMagSection(args[1]) ? "moved" : "nothing to move"); return 0; }      // dev check: the Mags section fix on a game folder
            if (args.Length >= 4 && args[0] == "--cover-check")      // dev check (added 2026-12-22): --cover-check <ga_ItemParam.nbl> <out.nbl> <code,code>: Clothes.CoverCodes on a copy
            {
                var files = Importer.ReadNbl(File.ReadAllBytes(args[1]));
                Clothes.CoverCodes(files.First(x => x.Name == "itemCommonInfo.ynr"), args[3].Split(','));
                File.WriteAllBytes(args[2], PsuServer.Data.Nbl.Pack(files));
                return 0;
            }
            if (args.Length >= 2 && args[0] == "--undo-check") { Console.WriteLine(Importer.UndoAll(args[1], false)); return 0; }      // dev check: undo every import in a copy of the game folder (its sheets are left alone, added 2026-12-22)
            if (args.Length >= 3 && args[0] == "--import-check")      // dev check: --import-check <a copy of the game folder> <PSP item number>: imports it into that copy and reads it back
            {
                try
                {
                    string root = args[1];
                    var mine = Items.Game(root, out _); Items.gameItems = mine;
                    var psp = Items.Psp(root, out _).First(x => x.Number == args[2].ToUpperInvariant());
                    int type = Convert.ToInt32(psp.Number.Substring(2, 2), 16), pspType = type;
                    if (ImportForm.IsMag(psp)) { var ch = ImportForm.ActsAsFor(psp); type = args.Length > 4 ? int.Parse(args[4]) : ch[0].Type; psp = new Item { Number = psp.Number, Name = psp.Name, Category = "Mags", Type = (RMags.IsRMag(psp.Number) ? "R-Mags" : "T-Mags") + " (as " + ch.First(a => a.Type == type).Name + ")", Where = psp.Where }; }
                    string data = Importer.Data(root);
                    var taken = new HashSet<string>(mine.Select(x => x.Number));
                    var slots = Importer.FreeSlots(data, type, taken);
                    var models = Importer.PspModels(root, pspType);
                    var rows = Importer.Rows(data, type);
                    Console.WriteLine(psp.Name + ": " + slots.Count + " free (" + string.Join(", ", slots.Take(6)) + "), " + models.Count + " PSP models, " + rows.Count + " rows");
                    var slot = args.Length > 3 && args[3] != "first" ? slots.First(x => x.Number == args[3].ToUpperInvariant()) : slots[0];
                    Console.WriteLine(Importer.Import(root, psp, slot, models[Math.Min(models.Count - 1, Convert.ToInt32(psp.Number.Substring(4, 2), 16))], rows.Last().Number, 5000, 500)
                        + (RMags.IsRMag(psp.Number) ? RMags.Add(root, psp.Number, slot.Number) : ImportForm.IsMag(psp) ? RMags.AddTech(root, psp.Number, slot.Number) : ""));
                    var after = Importer.Rows(data, type);
                    bool row = after.Any(r => r.Number == slot.Number) && after.Count == rows.Count + 1;
                    bool free = !Importer.FreeSlots(data, type, taken).Any(x => x.Number == slot.Number);
                    var wp = Items.WeaponModel(data, slot.Number);
                    Console.WriteLine("row there: " + row + ", number no longer free: " + free + ", model loads: " + (wp.Right != null || wp.Left != null) + " (" + wp.File + "), all old rows same: " + rows.All(r => after.Any(a => a.Number == r.Number && a.Row.SequenceEqual(r.Row))));
                    return row && free && (wp.Right != null || wp.Left != null) ? 0 : 1;
                }
                catch (Exception e) { Console.WriteLine("failed: " + e); return 1; }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length >= 3 && args[0] == "--anim")      // dev check: --anim <item number> <out.png> [game folder] [female]: a picture of its animation window
            {
                string root = args.Length > 3 ? args[3] : Items.GameFolder(AppDomain.CurrentDomain.BaseDirectory);
                string data = Items.DataFolder(root);
                var files = Items.TakeOutMoves(data);
                var mine = files[Items.MoveSetOf(args[1].ToUpperInvariant())];
                bool female = args.Length > 4;
                string pickFile = mine.FirstOrDefault(f => f.Contains(female ? "_W" : "_M")) ?? mine.FirstOrDefault(f => f.Contains("_C")) ?? mine[0];
                Console.WriteLine("moves: " + string.Join(", ", mine) + " -> " + pickFile);
                string first = args.Length > 5 ? args[5] : Items.FirstMoveOf(args[1].ToUpperInvariant()) ?? "act0";
                Console.WriteLine("first move " + first + (Items.HasMove(pickFile, first) ? "" : " (not there)"));
                var form = new NpcViewer.AnimForm(data, pickFile, first, new[] { Items.MovesFolder }) { Shot = args[2] };
                var wp = Items.WeaponModel(data, args[1].ToUpperInvariant());
                Console.WriteLine("weapon model " + (wp.File ?? "none") + (wp.Left != null ? " (both hands)" : ""));
                form.SetWeapon(wp.Right, wp.Left);
                Application.Run(form);
                Console.WriteLine(form.StatusText);
                return 0;
            }
            Application.Run(new ManagerForm());
            return 0;
        }
    }

    sealed class Item
    {
        public string Number = "", Name = "", Category = "", Type = "", UsedIn = "", Where = "";
        public int Price, Sell, Order;
        public bool Edited;
    }

    static class Items
    {
        /// <summary>The game folder: the one this dev folder is in (dev/Item Manager.exe).</summary>
        public static string GameFolder(string here)
        {
            var d = new DirectoryInfo(here.TrimEnd('\\', '/'));
            return d.Name.Equals("dev", StringComparison.OrdinalIgnoreCase) && d.Parent != null ? d.Parent.FullName : d.FullName;
        }

        /// <summary>The game's items: dev/All Items.json (name, number, category, type, price, sell, where it is sold or dropped).</summary>
        public static List<Item> Game(string game, out string from)
        {
            from = Path.Combine(game, "dev", "All Items.json");
            if (!File.Exists(from)) throw new Exception("dev\\All Items.json isn't there yet: start the private server once (it writes it)");
            var rows = (object[])new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(from));
            var list = new List<Item>();
            foreach (Dictionary<string, object> r in rows)
            {
                string S(string k) => r.TryGetValue(k, out var v) && v != null ? Convert.ToString(v) : "";
                int N(string k) => r.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v) : 0;
                var used = r.TryGetValue("usedIn", out var u) && u is object[] a ? string.Join("; ", a.Select(Convert.ToString)) : "";
                list.Add(new Item { Number = S("item").ToUpperInvariant(), Name = S("name"), Category = S("category"), Type = S("type"), Price = N("price"), Sell = N("sell"), Order = N("orderInGame"), UsedIn = used, Where = "Xbox 360 beta" });
            }
            return list;
        }

        // ---- edits (dev/Item Edits.json: the private server reads it at start)

        public sealed class Edit { public string item, name; public int? price, sell, atp, ata, need, pp, element, elementPercent; public string detail, tail, equip, grindPp, grindAtp; }
        public static string EditsFile(string game) => Path.Combine(game, "dev", "Item Edits.json");

        public static Dictionary<string, Edit> ReadEdits(string game)
        {
            var f = EditsFile(game);
            var all = new Dictionary<string, Edit>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(f)) return all;
            foreach (var e in new JavaScriptSerializer().Deserialize<List<Edit>>(File.ReadAllText(f)) ?? new List<Edit>())
                if (!string.IsNullOrEmpty(e.item)) all[e.item.ToUpperInvariant()] = e;
            return all;
        }

        public static void WriteEdits(string game, Dictionary<string, Edit> edits)
        {
            var sb = new StringBuilder("[" + Environment.NewLine);
            var rows = edits.Values.OrderBy(e => e.item).ToList();
            var js = new JavaScriptSerializer();
            for (int i = 0; i < rows.Count; i++)
                sb.Append("  ").Append(js.Serialize(rows[i])).Append(i + 1 < rows.Count ? "," : "").Append(Environment.NewLine);
            sb.Append("]").Append(Environment.NewLine);
            File.WriteAllText(EditsFile(game), sb.ToString());
        }

        /// <summary>Puts the edits over the list (what the server will use after its next start).</summary>
        public static void Overlay(List<Item> items, Dictionary<string, Edit> edits)
        {
            foreach (var i in items)
                if (edits.TryGetValue(i.Number, out var e))
                {
                    if (!string.IsNullOrEmpty(e.name)) i.Name = e.name;
                    if (e.price != null) i.Price = e.price.Value;
                    if (e.sell != null) i.Sell = e.sell.Value;
                    i.Edited = true;
                }
        }

        // ---- the player's moves: DATA/xf_PlyMotActDat.afs, one archive per weapon type (male / female, or common), taken out into a folder of
        // their own so the NPC Model Viewer's animation window can play them on models with the player's bones

        /// <summary>The game's DATA folder (the one with xf_PlyMotActDat.afs), never a DLC Importer copy.</summary>
        public static string DataFolder(string game)
        {
            const string marker = "xf_PlyMotActDat.afs";
            if (File.Exists(Path.Combine(game, marker))) return game;
            try
            {
                var hit = Directory.EnumerateFiles(game, marker, SearchOption.AllDirectories)
                    .Where(f => !f.Contains(Path.DirectorySeparatorChar + "DLC Importer" + Path.DirectorySeparatorChar)).OrderBy(f => f.Length).FirstOrDefault();
                return hit == null ? null : Path.GetDirectoryName(hit);
            }
            catch (Exception) { return null; }
        }

        public static string MovesFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "item-manager", "moves");

        /// <summary>Takes every archive out of xf_PlyMotActDat.afs (once; again when the AFS changes). Returns the file names by their number.</summary>
        public static Dictionary<int, List<string>> TakeOutMoves(string data)
        {
            string afs = Path.Combine(data, "xf_PlyMotActDat.afs"), dir = MovesFolder;
            Directory.CreateDirectory(dir);
            var d = File.ReadAllBytes(afs);
            var found = new Dictionary<int, List<string>>();
            foreach (var (off, size, name) in Afs.Read(d))
            {
                string stem = name.StartsWith("xf_PlyMotActDat_") ? name.Substring(16) : name;
                int dot = stem.IndexOf('.'); if (dot >= 0) stem = stem.Substring(0, dot);
                if (!int.TryParse(stem.Split('_')[0], out int number)) continue;
                string file = Path.Combine(dir, "moves_" + stem + ".nbl");
                for (int k = 2; found.Values.Any(l => l.Contains(Path.GetFileName(file))); k++) file = Path.Combine(dir, "moves_" + stem + "_" + k + ".nbl");      // the AFS cuts names at 32 letters: 04_DK_DOUBLESABE twice
                if (!File.Exists(file) || new FileInfo(file).Length != size) { var b = new byte[size]; Array.Copy(d, off, b, 0, size); File.WriteAllBytes(file, b); }
                if (!found.TryGetValue(number, out var l)) found[number] = l = new List<string>();
                l.Add(Path.GetFileName(file));
            }
            return found;
        }

        /// <summary>The move set an item uses: a weapon's by its type (code byte 2 = the file's number: 01 swords ... 25 wands); a skill disk's (04)
        /// its weapon's; a bullet's (05) its gun's (0x0D + byte 2); a technic's (06) the rod's.</summary>
        public static int MoveSetOf(string number)
        {
            if (number.Length != 8 || !int.TryParse(number.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out int kind)
                || !int.TryParse(number.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out int type)) return 0;
            switch (kind) { case 1: case 4: return type; case 5: return 0x0D + type; case 6: return 24; default: return 0; }
        }

        /// <summary>
        /// The move an item starts on: a weapon its normal combo (act0); a skill disk (04 type art) its art's set, act&lt;art + 1&gt; (the beta's own pairing:
        /// sword 01 Gravity Break act2_st, 04 Tornado Break act5_ci; saber 06 Rising Strike act7_up; spear 00 Dus Daggas act1_wu, 04 Dus Robado act5_ci);
        /// a bullet its gun's shot (act0); a technic none.
        /// </summary>
        public static string FirstMoveOf(string number)
        {
            if (number.Length != 8) return null;
            int kind = Convert.ToInt32(number.Substring(0, 2), 16), art = Convert.ToInt32(number.Substring(4, 2), 16);
            return kind == 4 ? "act" + (art + 1) + "_" : kind == 1 || kind == 5 ? "act0" : null;
        }

        /// <summary>Whether a move archive holds a move (by part of its name).</summary>
        public static bool HasMove(string file, string move)
        {
            try { return move != null && Nbl.Read(File.ReadAllBytes(Path.Combine(MovesFolder, file))).Files.Any(f => f.Name.Contains(move)); } catch (Exception) { return false; }
        }

        static byte[] weaponsAfs; static string weaponsFrom;
        /// <summary>
        /// The weapon's model: DATA/xf_ItemWeaponAll.afs holds IW___&lt;type&gt;_&lt;maker&gt;_&lt;model&gt;.nbl (583), each with the piece for the right hand
        /// (wp_..._r.ynj) and for twin weapons the left (_l). A weapon 01 TT II MM is read as type TT, maker MM + 1, model II + 1 (the nearest of that type
        /// when that one isn't there); a disk or bullet shows its weapon type's first model.
        /// </summary>
        public static (NpcViewer.Model Right, NpcViewer.Model Left, string File) WeaponModel(string data, string number)
        {
            string afs = Path.Combine(data, "xf_ItemWeaponAll.afs");
            if (!File.Exists(afs) || number.Length != 8) return (null, null, null);
            if (weaponsFrom != afs) { weaponsAfs = File.ReadAllBytes(afs); weaponsFrom = afs; }
            var all = Afs.Read(weaponsAfs);
            int kind = Convert.ToInt32(number.Substring(0, 2), 16), type = MoveSetOf(number);
            if (type == 0) return (null, null, null);
            string prefix = "IW___" + type.ToString("00") + "_";
            string want = kind == 1 ? prefix + (Convert.ToInt32(number.Substring(6, 2), 16) % 64 + 1) + "_" + (Convert.ToInt32(number.Substring(4, 2), 16) + 1).ToString("00") + ".nbl" : null;
            var hit = all.FirstOrDefault(e => e.Name == want);
            int slot = kind == 1 ? Importer.ModelSlot(data, type, Convert.ToInt32(number.Substring(6, 2), 16) & 3, Convert.ToInt32(number.Substring(4, 2), 16)) : -1;
            if (slot >= 0 && slot < all.Count) hit = all[slot];      // the game's own: itemWeaponList.ynr (type, maker, number -> slot)
            if (hit.Name == null) hit = all.FirstOrDefault(e => e.Name.StartsWith(prefix));
            if (hit.Name == null) return (null, null, null);
            var bytes = new byte[hit.Size];
            Array.Copy(weaponsAfs, hit.Off, bytes, 0, hit.Size);
            var nbl = Nbl.Read(bytes);
            var tex = NpcViewer.Model.LoadTextures(bytes, nbl.Key);
            NpcViewer.Model Piece(Func<string, bool> pick)
            {
                var fj = nbl.Files.FirstOrDefault(f => f.Name.EndsWith(".ynj") && pick(f.Name));
                return fj == null ? null : NpcViewer.Model.LoadShape(nbl, fj, NpcViewer.Model.TexList(nbl, fj.Name), tex);
            }
            var right = Piece(n => !n.EndsWith("_l.ynj"));
            var left = Piece(n => n.EndsWith("_l.ynj"));
            return (right, left, hit.Name);
        }

        // ---- the PSP's items (Phantasy Star Portable 2 Infinity, from the DLC Importer's DATA/DLC-PSP)

        static readonly string[] Makers = { "ItemWeapon01GRM_Text_AE.bin", "ItemWeapon02CON_Text_AE.bin", "ItemWeapon03TNR_Text_AE.bin", "WItemWeapon04KBR_Text_AE.bin" };
        static readonly string[] MakerNames = { "GRM", "Yohmei", "Tenora", "Kubara" };
        static readonly Dictionary<int, (int Kind, string Type)> ArtGroups = new Dictionary<int, (int, string)>();

        /// <summary>DATA/DLC-PSP/catalog.json under the game folder (content/.../DATA), or under the folder given.</summary>
        public static string PspCatalog(string game)
        {
            string direct = Path.Combine(game, "DLC-PSP", "catalog.json");
            if (File.Exists(direct)) return direct;
            try
            {
                return Directory.EnumerateFiles(game, "catalog.json", SearchOption.AllDirectories)
                    .Where(f => Path.GetFileName(Path.GetDirectoryName(f)).Equals("DLC-PSP", StringComparison.OrdinalIgnoreCase))
                    .Where(f => !f.Contains(Path.DirectorySeparatorChar + "DLC Importer" + Path.DirectorySeparatorChar))
                    .OrderBy(f => f.Length).FirstOrDefault();
            }
            catch (Exception) { return null; }
        }

        /// <summary>The PSP's item names: the text archive the catalog lists with ItemGeneralText_AE.bin, every line of every item text, numbered as
        /// the 360 game numbers its own items where the PSU scheme fits (weapons 01 type index maker, arts 04-06, materials 07, boards 0D, clothes 09,
        /// CAST parts 0A); the others by their text place.</summary>
        public static List<Item> Psp(string game, out string from)
        {
            string catalog = PspCatalog(game) ?? throw new Exception("no DLC-PSP\\catalog.json: bring the PSP files in with the DLC Importer first");
            var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(catalog));
            string rel = null;
            foreach (Dictionary<string, object> f in (object[])root["files"])
                if (f.TryGetValue("inside", out var ins) && ins is object[] inside && inside.Any(x => Convert.ToString(x) == "ItemGeneralText_AE.bin")) { rel = Convert.ToString(f["path"]); break; }
            if (rel == null) throw new Exception("the PSP's item texts aren't in " + catalog);
            from = Path.Combine(Path.GetDirectoryName(catalog), rel.Replace('/', Path.DirectorySeparatorChar));
            var nbl = Nbl.Read(File.ReadAllBytes(from), 0);
            List<List<string>> Text(string name)
            {
                var e = nbl.Files.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
                if (e == null) return new List<List<string>>();
                var b = new byte[e.Size];
                Array.Copy(nbl.Body, e.Pos, b, 0, Math.Min(e.Size, nbl.Body.Length - e.Pos));
                return Groups(b);
            }
            var list = new List<Item>();
            void Add(string number, string name, string cat, string type, string where)
            {
                if (string.IsNullOrWhiteSpace(name)) return;
                list.Add(new Item { Number = number, Name = name.Trim(), Category = cat, Type = type, Where = where, Order = list.Count });
            }
            var weaponTypes = WeaponTypeNames();
            for (int m = 0; m < Makers.Length; m++)
            {
                var t = Text(Makers[m]);
                for (int g = 0; g < t.Count; g++)
                    for (int i = 0; i < t[g].Count && i < 256; i++)
                        Add(string.Format("01{0:X2}{1:X2}{2:X2}", g + 1, i, m), t[g][i], g + 1 == 26 || g + 1 == 27 ? "Mags" : "Weapons",
                            g + 1 == 26 ? "T-Mags (Pit family)" : g + 1 == 27 ? "R-Mags (Duke family)" : weaponTypes.TryGetValue(g + 1, out var wt) ? wt : "Weapon type " + (g + 1), MakerNames[m] + " (" + Makers[m] + " group " + g + " line " + i + ")");
            }
            var arts = Text("ItemAbilityText_AE.bin");
            for (int g = 0; g < arts.Count; g++)
            {
                int kind = g >= 23 ? 6 : g >= 13 ? 5 : 4, first = kind == 6 ? 23 : kind == 5 ? 13 : 0;
                string type = kind == 6 ? "Technics" : kind == 5 ? "Bullets" : "Skills";
                for (int i = 0; i < arts[g].Count && i < 256; i++)
                    Add(string.Format("{0:X2}{1:X2}{2:X2}00", kind, g - first + 1, i), arts[g][i], "Photon Arts", type, "ItemAbilityText group " + g + " line " + i);
            }
            var general = Text("ItemGeneralText_AE.bin");
            for (int g = 0; g < general.Count; g++)
                for (int i = 0; i < general[g].Count && i < 256; i++)
                {
                    bool board = g >= 24, material = g < 16;
                    string num = board ? string.Format("0D{0:X2}{1:X2}00", g - 23, i) : material ? string.Format("07{0:X2}{1:X2}00", g + 1, i) : "";
                    Add(num, general[g][i], board ? "Synthesis Boards" : material ? "Materials" : "Other", "Group " + g, "ItemGeneralText group " + g + " line " + i);
                }
            var shields = Text("ItemShieldText_AE.bin");
            for (int g = 0; g < shields.Count; g++)
                for (int i = 0; i < shields[g].Count && i < 256; i++)
                    Add("", shields[g][i], g < 2 ? "Line Shields" : "Units", "Group " + g, "ItemShieldText group " + g + " line " + i);
            var costume = Text("ItemCostumeText_AE.bin");
            for (int g = 0; g < costume.Count; g++)
                for (int i = 0; i < costume[g].Count && i < 256; i++)
                    Add(g < 6 ? string.Format("09{0:X2}{1:X2}00", g + 1, i) : string.Format("0A{0:X2}{1:X2}00", g - 5, i), costume[g][i], g < 6 ? "Clothes" : "CAST Parts", "Group " + g, "ItemCostumeText group " + g + " line " + i);
            return list;
        }

        /// <summary>A text file: groups of UTF-16 lines (little-endian, as every _AE file; tools/item_names.py).</summary>
        internal static List<List<string>> Groups(byte[] d)
        {
            var groups = new List<List<string>>();
            if (d.Length < 8) return groups;
            int Le(int o) => o >= 0 && o + 4 <= d.Length ? BitConverter.ToInt32(d, o) : 0;
            int at = Le(4), first = Le(Le(at)), n = (Le(at) - at) / 4;
            if (n <= 0 || n > 4096) return groups;
            for (int g = 0; g < n; g++)
            {
                int a = Le(at + g * 4), b = g + 1 < n ? Le(at + (g + 1) * 4) : first;
                var lines = new List<string>();
                for (int i = 0; i < (b - a) / 4 && i < 4096; i++)
                {
                    int o = Le(a + i * 4), e = o;
                    if (o <= 0 || o >= d.Length) { lines.Add(""); continue; }
                    while (e + 1 < d.Length && (d[e] != 0 || d[e + 1] != 0)) e += 2;
                    lines.Add(Encoding.Unicode.GetString(d, o, e - o));
                }
                groups.Add(lines);
            }
            return groups;
        }

        static Dictionary<int, string> weaponTypes;
        /// <summary>Weapon type names by the code's second byte, from the game's own items (Swords = 01 ...).</summary>
        static Dictionary<int, string> WeaponTypeNames()
        {
            if (weaponTypes != null) return weaponTypes;
            weaponTypes = new Dictionary<int, string>();
            foreach (var i in gameItems ?? new List<Item>())
                if (i.Category == "Weapons" && i.Number.Length == 8 && int.TryParse(i.Number.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out int t) && !weaponTypes.ContainsKey(t))
                    weaponTypes[t] = i.Type;
            return weaponTypes;
        }
        public static List<Item> gameItems;
    }

    sealed class ManagerForm : Form
    {
        static bool IsClothes(Item i) => i.Number.Length == 8 && i.Number.StartsWith("09") && Convert.ToInt32(i.Number.Substring(2, 2), 16) is int t && t >= 1 && t <= 3;
        static readonly Color Back = Color.FromArgb(30, 30, 36), PanelBack = Color.FromArgb(42, 42, 50), Ink = Color.FromArgb(220, 220, 230), Accent = Color.FromArgb(255, 160, 60);

        string game;
        Dictionary<string, Items.Edit> edits = new Dictionary<string, Items.Edit>(StringComparer.OrdinalIgnoreCase);
        readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
        readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 26, Padding = new Padding(6, 4, 6, 0) };

        public ManagerForm()
        {
            Text = "Item Manager";
            Width = 1240; Height = 800;
            BackColor = Back; ForeColor = Ink; Font = new Font("Segoe UI", 9.5f);
            game = Items.GameFolder(AppDomain.CurrentDomain.BaseDirectory);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(4) };
            var pick = Button("Choose game folder...");
            pick.Click += (s, e) =>
            {
                using (var f = new FolderBrowserDialog { Description = "Pick the game folder (the one with Game Launcher.exe)" })
                    if (f.ShowDialog(this) == DialogResult.OK) { game = f.SelectedPath; Reload(); }
            };
            var undoImports = Button("Undo all imports");
            undoImports.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "Put the game's item files back as they were before the first import, and forget every imported weapon?", "Undo all imports", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                try { status.Text = Importer.UndoAll(game); Reload(); } catch (Exception ex) { status.Text = "Couldn't undo: " + ex.Message; }
            };
            var limit = Button("Raise weapon model limit...");
            limit.Click += (s, e) =>
            {
                string data = Items.DataFolder(game);
                if (data == null) { status.Text = "The game's DATA folder wasn't found."; return; }
                int now = Importer.ModelSlots(data);
                using (var f = new Form { Text = "Weapon model limit", Width = 520, Height = 220, StartPosition = FormStartPosition.CenterParent, BackColor = Back, ForeColor = Ink, Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false })
                {
                    var info = new Label { Dock = DockStyle.Top, Height = 80, Padding = new Padding(10), Text = "The game can load " + now + " weapon models now (583 is the game's own). Imported weapons need a model slot each. "
                        + "Set the new limit (more than " + now + ", up to 32767); new slots are added to the weapon model archive and a patch lets the game load them. Close the game first." };
                    var box = new NumericUpDown { Minimum = now + 1, Maximum = 32767, Value = Math.Min(32767, now + 200), Width = 120, Left = 12, Top = 92 };
                    var ok = Button("Raise the limit"); ok.Left = 150; ok.Top = 90; ok.DialogResult = DialogResult.OK;
                    f.Controls.Add(box); f.Controls.Add(ok); f.Controls.Add(info); f.AcceptButton = ok;
                    if (f.ShowDialog(this) != DialogResult.OK) return;
                    Cursor = Cursors.WaitCursor;
                    try { status.Text = Importer.RaiseModelLimit(game, (int)box.Value); }
                    catch (Exception ex) { status.Text = "Couldn't raise the limit: " + ex.Message; }
                    finally { Cursor = Cursors.Default; }
                }
            };
            top.Controls.Add(pick); top.Controls.Add(undoImports); top.Controls.Add(limit);
            Controls.Add(tabs); Controls.Add(top); Controls.Add(status);
            Reload();
        }

        Button Button(string text) => new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = PanelBack, ForeColor = Ink };

        void Reload()
        {
            tabs.TabPages.Clear();
            var notes = new List<string>();
            List<Item> mine = new List<Item>(), psp = new List<Item>();
            try { edits = Items.ReadEdits(game); } catch (Exception e) { notes.Add("edits: " + e.Message); }
            try { if (Importer.FixMagSection(game)) notes.Add("imported mags moved to the Mags section"); } catch (Exception e) { notes.Add("mags section: " + e.Message); }
            try { int n = Importer.FixModelOrder(game); if (n > 0) notes.Add(n + " imported model(s) put in the game's file order"); } catch (Exception e) { notes.Add("model order: " + e.Message); }
            try { mine = Items.Game(game, out _); Items.gameItems = mine;
                  foreach (var r in Importer.ReadImported(game))      // imported weapons (dev/Imported Items.json), before the server's next start lists them itself
                  { string num = Convert.ToString(r["item"]).ToUpperInvariant(); if (!mine.Any(x => x.Number == num)) mine.Add(new Item { Number = num, Name = Convert.ToString(r["name"]), Category = r.TryGetValue("category", out var rc) && Convert.ToString(rc).Length > 0 ? Convert.ToString(rc) : "Weapons", Type = Convert.ToString(r["type"]), Price = Convert.ToInt32(r["price"]), Sell = Convert.ToInt32(r["sell"]), UsedIn = "Imported from the PSP", Order = 100000 }); }
                  Items.Overlay(mine, edits); notes.Add(mine.Count + " game items" + (edits.Count > 0 ? " (" + edits.Count + " edited)" : "")); }
            catch (Exception e) { notes.Add("game items: " + e.Message); }
            try { psp = Items.Psp(game, out _); notes.Add(psp.Count + " PSP items"); }
            catch (Exception e) { notes.Add("PSP items: " + e.Message); }
            tabs.TabPages.Add(Page("Game items", mine, true));
            tabs.TabPages.Add(Page("Photon arts", mine.Where(i => i.Category == "Disks").ToList(), true));
            tabs.TabPages.Add(Page("PSP items (Portable 2 Infinity)", psp, false));
            status.Text = string.Join("   ·   ", notes) + "   ·   " + game;
        }

        /// <summary>One list: categories on the left, a search box, the items with their numbers, the picked item's details; for the game's own items
        /// also its edits (name, price, sell: saved to dev/Item Edits.json, used by the private server from its next start) and its animations.</summary>
        TabPage Page(string title, List<Item> items, bool game)
        {
            var page = new TabPage(title) { BackColor = Back, ForeColor = Ink };
            var cats = new ListBox { Dock = DockStyle.Left, Width = 210, BackColor = PanelBack, ForeColor = Ink, BorderStyle = BorderStyle.None, IntegralHeight = false };
            var search = new TextBox { Dock = DockStyle.Top, BackColor = PanelBack, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle };
            var hint = new Label { Dock = DockStyle.Top, Height = 22, Text = "Search by name or number (e.g. Grinder, 0F0104):", Padding = new Padding(2, 4, 0, 0) };
            var grid = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = false, BackColor = PanelBack, ForeColor = Ink, BorderStyle = BorderStyle.None, HideSelection = false };
            grid.Columns.Add("Number", 90); grid.Columns.Add("Name", 230); grid.Columns.Add("Category", 130); grid.Columns.Add("Type", 140);
            if (game) { grid.Columns.Add("Price", 70, HorizontalAlignment.Right); grid.Columns.Add("Sell", 70, HorizontalAlignment.Right); grid.Columns.Add("Sold / dropped at", 320); }
            else grid.Columns.Add("Where in the PSP files", 380);
            var details = new TextBox { Dock = DockStyle.Bottom, Height = 90, Multiline = true, ReadOnly = true, BackColor = Back, ForeColor = Accent, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(0, 4, 0, 0) };
            var copy = Button("Copy number");
            bar.Controls.Add(copy);
            Button import = null;
            if (!game)
            {
                import = Button("Import into the game...");
                import.Enabled = false;
                bar.Controls.Add(import);
            }
            TextBox nameBox = null, priceBox = null, sellBox = null, atpBox = null, ataBox = null, needBox = null, ppBox = null, elemPctBox = null;
            ComboBox elemBox = null;
            FlowLayoutPanel statsBar = null;
            Button save = null, undo = null, moves = null;
            ComboBox body = null;
            if (game)
            {
                TextBox Box(int w) => new TextBox { Width = w, BackColor = PanelBack, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle };
                Label L(string t) => new Label { Text = t, AutoSize = true, Padding = new Padding(8, 6, 0, 0) };
                nameBox = Box(200); priceBox = Box(80); sellBox = Box(80);
                save = Button("Save change"); undo = Button("Undo change");
                moves = Button("Play animations"); body = new ComboBox { Width = 90, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = PanelBack, ForeColor = Ink };
                body.Items.AddRange(new object[] { "Male", "Female" }); body.SelectedIndex = 0;
                var importMoves = Button("Import its moves / gun elements");
                importMoves.Click += (s, e) =>
                {
                    var i = Picked();
                    int set = i == null ? 0 : Items.MoveSetOf(i.Number);
                    if (set == 0) return;
                    if (Importer.GameRunning()) { details.Text = "Close the game first (it reads its moves when it starts)."; return; }
                    string only = i.Number.StartsWith("04") ? Items.FirstMoveOf(i.Number) : null;      // a photon art: its own set only
                    Cursor = Cursors.WaitCursor;
                    try
                    {
                        details.Text = i.Name + ": " + Moves.ImportMissing(this.game, set, only) + ".";
                        if (set >= 14 && set <= 23) { details.Text += " Bullets: " + Importer.ImportBullets(this.game, set, Items.gameItems ?? items) + "."; }
                    }
                    catch (Exception ex) { details.Text = "Couldn't import the moves: " + ex.Message; }
                    finally { Cursor = Cursors.Default; }
                };
                bar.Controls.AddRange(new Control[] { L("Name:"), nameBox, L("Price:"), priceBox, L("Sell:"), sellBox, save, undo, L("   "), moves, body, importMoves });
                atpBox = Box(60); ataBox = Box(60); needBox = Box(60); ppBox = Box(60); elemPctBox = Box(40);
                elemBox = new ComboBox { Width = 100, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = PanelBack, ForeColor = Ink };
                elemBox.Items.AddRange(Importer.ElementNames);
                statsBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(0, 2, 0, 0) };
                statsBar.Controls.AddRange(new Control[] { L("Weapon stats:  Attack:"), atpBox, L("Accuracy:"), ataBox, L("PP:"), ppBox, L("Stat needed to equip:"), needBox, L("Element (its color):"), elemBox, L("%"), elemPctBox,
                    new Label { Text = "  (saved with Save change, into the game's own table)", AutoSize = true, Padding = new Padding(8, 6, 0, 0) } });
            }
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 0, 0) };
            right.Controls.Add(grid); right.Controls.Add(search); right.Controls.Add(hint); right.Controls.Add(details); right.Controls.Add(bar);
            if (statsBar != null) right.Controls.Add(statsBar);
            page.Controls.Add(right); page.Controls.Add(cats);
            cats.Items.Add("All (" + items.Count + ")");
            foreach (var g in items.GroupBy(i => i.Category).OrderBy(g => g.Key)) cats.Items.Add(g.Key + " (" + g.Count() + ")");
            ListViewItem Row(Item i)
            {
                var row = new ListViewItem(i.Number.Length > 0 ? i.Number : "-");
                row.SubItems.Add(i.Name + (i.Edited ? "  *" : "")); row.SubItems.Add(i.Category); row.SubItems.Add(i.Type);
                if (game) { row.SubItems.Add(i.Price.ToString("N0")); row.SubItems.Add(i.Sell.ToString("N0")); row.SubItems.Add(i.UsedIn); }
                else row.SubItems.Add(i.Where);
                if (i.Edited) row.ForeColor = Accent;
                row.Tag = i;
                return row;
            }
            void Fill()
            {
                string cat = cats.SelectedIndex > 0 ? ((string)cats.SelectedItem).Substring(0, ((string)cats.SelectedItem).LastIndexOf(" (")) : null;
                string q = search.Text.Trim();
                var shown = items.Where(i => (cat == null || i.Category == cat) && (q.Length == 0 || i.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || i.Number.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || i.Type.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).OrderBy(i => i.Order).ToList();
                grid.BeginUpdate();
                grid.Items.Clear();
                foreach (var i in shown) grid.Items.Add(Row(i));
                grid.EndUpdate();
                details.Text = shown.Count + " shown" + (game ? ".  Pick an item to change its name, price or sell price, or to play its animations." : "");
            }
            Item Picked() => grid.SelectedItems.Count > 0 ? (Item)grid.SelectedItems[0].Tag : null;
            void Show(Item i)
            {
                details.Text = i.Name + "\r\nNumber: " + (i.Number.Length > 0 ? i.Number : "(none in the 360 numbering)") + "    Category: " + i.Category + "    Type: " + i.Type
                    + (game ? "\r\nPrice: " + i.Price.ToString("N0") + " Meseta    Sells for: " + i.Sell.ToString("N0") + (i.Edited ? "    (edited: the server uses this from its next start)" : "")
                            + "\r\nSold / dropped at: " + (i.UsedIn.Length > 0 ? i.UsedIn : "nowhere yet")
                            + (Items.MoveSetOf(i.Number) > 0 ? "\r\nAnimations: its weapon type's moves (normal combo act0, photon art sets act1-act7)" : "")
                            : "\r\nFrom: " + i.Where + "\r\n(The number is the one this item would have in the 360 game's numbering.)");
                if (game)
                {
                    nameBox.Text = i.Name; priceBox.Text = i.Price.ToString(); sellBox.Text = i.Sell.ToString(); moves.Enabled = Items.MoveSetOf(i.Number) > 0;
                    Importer.Stats st = null;
                    try { st = i.Number.StartsWith("01") ? Importer.StatsOf(this.game, i.Number) : null; } catch (Exception) { }
                    statsBar.Enabled = st != null;
                    atpBox.Text = st?.Atp.ToString() ?? ""; ataBox.Text = st?.Ata.ToString() ?? ""; ppBox.Text = st?.Pp.ToString() ?? ""; needBox.Text = st?.Need.ToString() ?? "";
                    elemBox.SelectedIndex = st == null ? -1 : Math.Min(6, Math.Max(0, st.Element)); elemPctBox.Text = st?.ElementPercent.ToString() ?? "";
                    if (st != null) details.Text += "\r\nWeapon stats: attack " + st.Atp + ", accuracy " + st.Ata + ", PP " + st.Pp + ", stat needed " + st.Need + ", element " + Importer.ElementNames[Math.Min(6, Math.Max(0, st.Element))] + " " + st.ElementPercent + "%";
                }
            }
            cats.SelectedIndexChanged += (s, e) => Fill();
            search.TextChanged += (s, e) => Fill();
            grid.SelectedIndexChanged += (s, e) => { var i = Picked(); if (i != null) { Show(i); if (import != null) import.Enabled = i.Number.Length == 8 && (i.Category == "Weapons" && Items.MoveSetOf(i.Number) is int t && t >= 1 && t <= 25 || IsClothes(i) || ImportForm.IsMag(i)); if (import != null && ImportForm.IsMag(i)) details.Text += (RMags.IsRMag(i.Number) ? "\r\nA PSP R-Mag: press 'Import into the game...'. Held in the left hand, it attacks by itself as on the PSP (its bullets: a mechgun's or a crossbow's, your choice)." : "\r\nA PSP T-Mag: press 'Import into the game...'. A technique weapon as on the PSP (as a wand or a rod: the classes that may use those)."); } };
            if (import != null)
                import.Click += (s, e) =>
                {
                    var i = Picked();
                    if (i == null) return;
                    if (IsClothes(i))
                    {
                        using (var f = new ClothesImportForm(this.game, i, Items.gameItems ?? new List<Item>()))
                            if (f.ShowDialog(this) == DialogResult.OK) { Reload(); status.Text = f.Result; }
                        return;
                    }
                    for (int actsAs = -1; ;)      // a mag's 'acts like' choice opens the window again for that weapon type
                        using (var f = new ImportForm(this.game, i, Items.gameItems ?? new List<Item>(), actsAs))
                        {
                            var r = f.ShowDialog(this);
                            if (r == DialogResult.OK) { Reload(); status.Text = f.Result; }
                            if (r == DialogResult.Retry && f.RetryAs > 0) { actsAs = f.RetryAs; continue; }
                            break;
                        }
                };
            copy.Click += (s, e) => { var i = Picked(); if (i != null && i.Number.Length > 0) Clipboard.SetText(i.Number); };
            if (game)
            {
                save.Click += (s, e) =>
                {
                    var i = Picked();
                    if (i == null) return;
                    if (!int.TryParse(priceBox.Text.Replace(",", ""), out int price) || price < 0 || !int.TryParse(sellBox.Text.Replace(",", ""), out int sell) || sell < 0)
                    { details.Text = "Price and sell price must be whole numbers (0 or more)."; return; }
                    var e2 = edits.TryGetValue(i.Number, out var had) ? had : new Items.Edit { item = i.Number };
                    e2.name = nameBox.Text.Trim().Length > 0 && nameBox.Text.Trim() != i.Name ? nameBox.Text.Trim() : e2.name;
                    e2.price = price; e2.sell = sell;
                    edits[i.Number] = e2;
                    try { Items.WriteEdits(this.game, edits); }
                    catch (Exception ex) { details.Text = "Couldn't save: " + ex.Message; return; }
                    string nameNote = "";
                    if (statsBar.Enabled && int.TryParse(atpBox.Text, out int atp) && int.TryParse(ataBox.Text, out int ata) && int.TryParse(ppBox.Text, out int pp) && int.TryParse(needBox.Text, out int need))
                    {
                        var now = Importer.StatsOf(this.game, i.Number);
                        int el = elemBox.SelectedIndex, ep = int.TryParse(elemPctBox.Text, out int epv) ? Math.Max(0, Math.Min(100, epv)) : now?.ElementPercent ?? 0;
                        if (now != null && (now.Atp != atp || now.Ata != ata || now.Pp != pp || now.Need != need || now.Element != el || now.ElementPercent != ep))
                        {
                            try
                            {
                                var nums = Importer.SetStats(this.game, i.Number, new Importer.Stats { Atp = atp, Ata = ata, Pp = pp, Need = need, Element = el, ElementPercent = ep });
                                e2.atp = atp; e2.ata = ata; e2.pp = pp; e2.need = need; e2.element = el; e2.elementPercent = ep;
                                e2.detail = (string)nums["detail"]; e2.tail = (string)nums["tail"]; e2.equip = (string)nums["equip"]; e2.grindPp = (string)nums["grindPp"]; e2.grindAtp = (string)nums["grindAtp"];
                                Items.WriteEdits(this.game, edits);
                                nameNote += " New stats are in the game's own table; the server uses them from its next start.";
                            }
                            catch (Exception ex) { nameNote += " The stats weren't changed: " + ex.Message + "."; }
                        }
                    }
                    if (e2.name != null && Importer.TextPlace(i.Number) != null && Importer.GameName(this.game, i.Number) != e2.name)
                    {
                        try { Importer.Rename(this.game, i.Number, e2.name); nameNote = " The game shows the new name now (its text is backed up in DATA\\" + Importer.BackupFolder + ")."; }
                        catch (Exception ex) { nameNote = " The game's own name wasn't changed: " + ex.Message + " (press Save change again then)."; }
                    }
                    if (e2.name != null) i.Name = e2.name;
                    i.Price = price; i.Sell = sell; i.Edited = true;
                    grid.SelectedItems[0].SubItems[1].Text = i.Name + "  *"; grid.SelectedItems[0].SubItems[4].Text = price.ToString("N0"); grid.SelectedItems[0].SubItems[5].Text = sell.ToString("N0");
                    grid.SelectedItems[0].ForeColor = Accent;
                    Show(i);
                    status.Text = "Saved to dev\\Item Edits.json. The private server uses it from its next start (prices in every shop, sell price)." + nameNote;
                };
                undo.Click += (s, e) =>
                {
                    var i = Picked();
                    if (i == null || !edits.TryGetValue(i.Number, out var was)) return;
                    edits.Remove(i.Number);
                    if (was.atp != null)
                        try { var first = Importer.OriginalStats(this.game, i.Number); if (first != null) Importer.SetStats(this.game, i.Number, first); }
                        catch (Exception ex) { status.Text = "The game's own stats weren't put back: " + ex.Message; }
                    if (!string.IsNullOrEmpty(was.name) && Importer.TextPlace(i.Number) != null)
                        try { string first = Importer.OriginalName(this.game, i.Number); if (first != null && first != Importer.GameName(this.game, i.Number)) Importer.Rename(this.game, i.Number, first); }
                        catch (Exception ex) { status.Text = "The game's own name wasn't put back: " + ex.Message; }
                    try { Items.WriteEdits(this.game, edits); } catch (Exception ex) { details.Text = "Couldn't save: " + ex.Message; return; }
                    status.Text = "Change undone for " + i.Number + " (dev\\Item Edits.json). Reloading the list...";
                    Reload();
                };
                moves.Click += (s, e) =>
                {
                    var i = Picked();
                    int set = i == null ? 0 : Items.MoveSetOf(i.Number);
                    if (set == 0) return;
                    string data = Items.DataFolder(this.game);
                    if (data == null) { details.Text = "The game's DATA folder (with xf_PlyMotActDat.afs) wasn't found under " + this.game; return; }
                    Cursor = Cursors.WaitCursor;
                    try
                    {
                        var files = Items.TakeOutMoves(data);
                        if (!files.TryGetValue(set, out var mine) || mine.Count == 0) { details.Text = "No move set number " + set + " in xf_PlyMotActDat.afs."; return; }
                        bool female = body.SelectedIndex == 1;
                        string pickFile = mine.FirstOrDefault(f => f.Contains(female ? "_W" : "_M")) ?? mine.FirstOrDefault(f => f.Contains("_C")) ?? mine[0];
                        if (female && !pickFile.Contains("_W") && mine.Count > 1 && pickFile == mine[0]) pickFile = mine[1];      // a cut name: the second of the two is the female's
                        string first = Items.FirstMoveOf(i.Number);
                        bool has = first == null || Items.HasMove(pickFile, first);
                        var form = new NpcViewer.AnimForm(data, pickFile, has ? first : "act0", new[] { Items.MovesFolder });
                        var wp = Items.WeaponModel(data, i.Number);
                        form.Text = "Animations: " + i.Name + " (" + i.Type + ", " + Path.GetFileNameWithoutExtension(pickFile).Replace("moves_", "") + (wp.File != null ? ", " + wp.File.Replace(".nbl", "") : "") + ")";
                        form.Shown += (s2, e3) => form.SetWeapon(wp.Right, wp.Left);
                        form.Show(this);
                        details.Text = i.Name + ": " + (first != null && first.StartsWith("act") && first != "act0" ? (has ? "its move set " + first.TrimEnd('_') + " is picked." : "its move set (" + first.TrimEnd('_') + ") isn't in the beta's files, so its weapon's normal combo is shown.") : "its weapon's moves.");
                    }
                    catch (Exception ex) { details.Text = "Couldn't open the animations: " + ex.Message; }
                    finally { Cursor = Cursors.Default; }
                };
            }
            cats.SelectedIndex = 0;
            return page;
        }
    }
}
