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
    /// The Item Manager (creator 2026-12-05: 'it manages all of the items in the game. It allows us to see, edit, manage all items in the game and see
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
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ManagerForm());
            return 0;
        }
    }

    sealed class Item
    {
        public string Number = "", Name = "", Category = "", Type = "", UsedIn = "", Where = "";
        public int Price, Sell, Order;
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
                        Add(string.Format("01{0:X2}{1:X2}{2:X2}", g + 1, i, m), t[g][i], "Weapons", weaponTypes.TryGetValue(g + 1, out var wt) ? wt : "Weapon type " + (g + 1), MakerNames[m] + " (" + Makers[m] + " group " + g + " line " + i + ")");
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
        static List<List<string>> Groups(byte[] d)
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
        static readonly Color Back = Color.FromArgb(30, 30, 36), PanelBack = Color.FromArgb(42, 42, 50), Ink = Color.FromArgb(220, 220, 230), Accent = Color.FromArgb(255, 160, 60);

        string game;
        readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
        readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 26, Padding = new Padding(6, 4, 6, 0) };

        public ManagerForm()
        {
            Text = "Item Manager";
            Width = 1200; Height = 760;
            BackColor = Back; ForeColor = Ink; Font = new Font("Segoe UI", 9.5f);
            game = Items.GameFolder(AppDomain.CurrentDomain.BaseDirectory);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(4) };
            var pick = Button("Choose game folder...");
            pick.Click += (s, e) =>
            {
                using (var f = new FolderBrowserDialog { Description = "Pick the game folder (the one with Game Launcher.exe)" })
                    if (f.ShowDialog(this) == DialogResult.OK) { game = f.SelectedPath; Reload(); }
            };
            top.Controls.Add(pick);
            Controls.Add(tabs); Controls.Add(top); Controls.Add(status);
            Reload();
        }

        Button Button(string text) => new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = PanelBack, ForeColor = Ink };

        void Reload()
        {
            tabs.TabPages.Clear();
            var notes = new List<string>();
            List<Item> mine = new List<Item>(), psp = new List<Item>();
            try { mine = Items.Game(game, out _); Items.gameItems = mine; notes.Add(mine.Count + " game items"); }
            catch (Exception e) { notes.Add("game items: " + e.Message); }
            try { psp = Items.Psp(game, out _); notes.Add(psp.Count + " PSP items"); }
            catch (Exception e) { notes.Add("PSP items: " + e.Message); }
            tabs.TabPages.Add(Page("Game items", mine, true));
            tabs.TabPages.Add(Page("Photon arts", mine.Where(i => i.Category == "Disks").ToList(), true));
            tabs.TabPages.Add(Page("PSP items (Portable 2 Infinity)", psp, false));
            status.Text = string.Join("   ·   ", notes) + "   ·   " + game;
        }

        /// <summary>One list: categories on the left, a search box, the items with their numbers, and the picked item's details.</summary>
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
            var details = new TextBox { Dock = DockStyle.Bottom, Height = 110, Multiline = true, ReadOnly = true, BackColor = Back, ForeColor = Accent, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical };
            var copy = Button("Copy number"); copy.Dock = DockStyle.Bottom;
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 0, 0) };
            right.Controls.Add(grid); right.Controls.Add(search); right.Controls.Add(hint); right.Controls.Add(details); right.Controls.Add(copy);
            page.Controls.Add(right); page.Controls.Add(cats);
            cats.Items.Add("All (" + items.Count + ")");
            foreach (var g in items.GroupBy(i => i.Category).OrderBy(g => g.Key)) cats.Items.Add(g.Key + " (" + g.Count() + ")");
            List<Item> shown = items;
            void Fill()
            {
                string cat = cats.SelectedIndex > 0 ? ((string)cats.SelectedItem).Substring(0, ((string)cats.SelectedItem).LastIndexOf(" (")) : null;
                string q = search.Text.Trim();
                shown = items.Where(i => (cat == null || i.Category == cat) && (q.Length == 0 || i.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || i.Number.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || i.Type.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).OrderBy(i => i.Order).ToList();
                grid.BeginUpdate();
                grid.Items.Clear();
                foreach (var i in shown)
                {
                    var row = new ListViewItem(i.Number.Length > 0 ? i.Number : "-");
                    row.SubItems.Add(i.Name); row.SubItems.Add(i.Category); row.SubItems.Add(i.Type);
                    if (game) { row.SubItems.Add(i.Price.ToString("N0")); row.SubItems.Add(i.Sell.ToString("N0")); row.SubItems.Add(i.UsedIn); }
                    else row.SubItems.Add(i.Where);
                    row.Tag = i;
                    grid.Items.Add(row);
                }
                grid.EndUpdate();
                details.Text = shown.Count + " shown";
            }
            cats.SelectedIndexChanged += (s, e) => Fill();
            search.TextChanged += (s, e) => Fill();
            grid.SelectedIndexChanged += (s, e) =>
            {
                if (grid.SelectedItems.Count == 0) return;
                var i = (Item)grid.SelectedItems[0].Tag;
                details.Text = i.Name + "\r\nNumber: " + (i.Number.Length > 0 ? i.Number : "(none in the 360 numbering)") + "    Category: " + i.Category + "    Type: " + i.Type
                    + (game ? "\r\nPrice: " + i.Price.ToString("N0") + " Meseta    Sells for: " + i.Sell.ToString("N0") + "\r\nSold / dropped at: " + (i.UsedIn.Length > 0 ? i.UsedIn : "nowhere yet")
                            : "\r\nFrom: " + i.Where + "\r\n(The number is the one this item would have in the 360 game's numbering.)");
            };
            copy.Click += (s, e) => { if (grid.SelectedItems.Count > 0) Clipboard.SetText(((Item)grid.SelectedItems[0].Tag).Number); };
            cats.SelectedIndex = 0;
            return page;
        }
    }
}
