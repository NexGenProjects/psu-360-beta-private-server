using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using NpcViewer;
using TextureDumper.Generated;

namespace TextureDumper
{
    /// <summary>
    /// The Texture Dumper (creator 2026-12-03): dumps the game's textures from the player's own copy into dev/textures/&lt;set&gt;/, one set per row of
    /// sheets/texture_dump.json (DumpSets). Fonts first. Dev check: --dump &lt;set id|all&gt; [game folder] [out folder] dumps without the window.
    /// </summary>
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--dump")
            {
                try
                {
                    string data = Dumper.FindData(args.Length > 2 ? args[2] : null, AppDomain.CurrentDomain.BaseDirectory);
                    if (data == null) { Console.WriteLine("no game DATA folder found"); return 2; }
                    string outDir = args.Length > 3 ? args[3] : Dumper.TexturesFolder();
                    foreach (var set in DumpSets.Rows.Where(r => args[1] == "all" || r.Id == args[1]))
                        Console.WriteLine(Dumper.Dump(set, data, outDir));
                    return 0;
                }
                catch (Exception e) { Console.WriteLine("failed: " + e.Message); return 1; }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new DumperForm());
            return 0;
        }
    }

    static class Dumper
    {
        /// <summary>The textures folder beside the tool (dev/textures), made if it isn't there.</summary>
        public static string TexturesFolder()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "textures");
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>The game's DATA folder: the given folder, or under it, or under the game folder around this dev folder (content/.../DATA).</summary>
        public static string FindData(string given, string here)
        {
            var roots = new List<string>();
            if (!string.IsNullOrEmpty(given)) roots.Add(given);
            var dir = new DirectoryInfo(here);
            if (dir.Parent != null) roots.Add(dir.Parent.FullName);
            string marker = DumpSets.Rows[0].Archive;
            foreach (var r in roots)
            {
                if (!Directory.Exists(r)) continue;
                if (File.Exists(Path.Combine(r, marker))) return r;
                try
                {
                    // the game's own DATA, never a DLC Importer copy or its source files
                    var hit = Directory.EnumerateFiles(r, marker, SearchOption.AllDirectories)
                        .Where(f => !f.Contains(Path.DirectorySeparatorChar + "DLC Importer" + Path.DirectorySeparatorChar))
                        .OrderBy(f => f.Length).FirstOrDefault();
                    if (hit != null) return Path.GetDirectoryName(hit);
                }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>Dumps one set into outDir/&lt;folder&gt;; returns what it wrote, in words.</summary>
        public static string Dump(DumpSet set, string data, string outDir)
        {
            if (set.Kind == "font") return DumpFont(set, data, outDir);
            return set.Label + ": kind " + set.Kind + " isn't known yet";
        }

        static byte[] Part(Nbl nbl, string name)
        {
            var e = nbl.Files.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new Exception(name + " is not in the archive");
            var b = new byte[e.Size];
            Array.Copy(nbl.Body, e.Pos, b, 0, Math.Min(e.Size, nbl.Body.Length - e.Pos));
            return b;
        }

        /// <summary>
        /// A font (texture_dump.json kind font): every glyph of the sheet drawn white with its shade as alpha, on one atlas (font_atlas.png, and
        /// font_atlas_preview.png on black), one picture a glyph (glyphs/&lt;index&gt;_U+&lt;code&gt;.png) and fonts.csv (index, codes, character, width, place).
        /// </summary>
        static string DumpFont(DumpSet set, string data, string outDir)
        {
            var archive = File.ReadAllBytes(Path.Combine(data, set.Archive));
            var nbl = Nbl.Read(archive, 0);
            byte[] glyphs = Part(nbl, set.Glyphs), widths = Part(nbl, set.Widths), map = Part(nbl, set.Map);
            int cell = set.Cell, bits = set.Bits, rowBytes = cell * bits / 8, glyphBytes = rowBytes * cell, levels = (1 << bits) - 1;
            int count = glyphs.Length / glyphBytes;
            // the width table's codes are Unicode; the code table pairs each Shift-JIS code with its Unicode, so it is read the other way round
            var sjisOf = new Dictionary<int, int>();
            for (int i = 0; i + 4 <= map.Length; i += 4) { int sj = map[i] << 8 | map[i + 1], un = map[i + 2] << 8 | map[i + 3]; if (!sjisOf.ContainsKey(un)) sjisOf[un] = sj; }

            string folder = Path.Combine(outDir, set.Folder), one = Path.Combine(folder, "glyphs");
            Directory.CreateDirectory(one);
            int cols = set.PerRow, rows = (count + cols - 1) / cols;
            using (var atlas = new Bitmap(cols * cell, rows * cell, PixelFormat.Format32bppArgb))
            using (var preview = new Bitmap(cols * cell, rows * cell, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(preview)) g.Clear(Color.Black);
                var csv = new StringBuilder("index,sjis,unicode,character,width,atlas_x,atlas_y\r\n");
                for (int n = 0; n < count; n++)
                {
                    int code = 3 * n + 2 < widths.Length ? widths[3 * n] << 8 | widths[3 * n + 1] : -1;
                    int width = 3 * n + 2 < widths.Length ? widths[3 * n + 2] : cell;
                    int u = code;
                    int sjis = code >= 0 && sjisOf.TryGetValue(code, out int v) ? v : -1;
                    int ax = n % cols * cell, ay = n / cols * cell;
                    using (var glyph = new Bitmap(cell, cell, PixelFormat.Format32bppArgb))
                    {
                        for (int y = 0; y < cell; y++)
                            for (int x = 0; x < cell; x++)
                            {
                                int bit = x * bits, b = glyphs[n * glyphBytes + y * rowBytes + bit / 8];
                                int shade = (b >> (8 - bits - bit % 8)) & levels;      // most significant pixel first
                                int a = shade * 255 / levels;
                                var c = Color.FromArgb(a, 255, 255, 255);
                                glyph.SetPixel(x, y, c);
                                atlas.SetPixel(ax + x, ay + y, c);
                                preview.SetPixel(ax + x, ay + y, Color.FromArgb(255, a, a, a));
                            }
                        glyph.Save(Path.Combine(one, n.ToString("D4") + "_U+" + (u >= 0 ? u.ToString("X4") : "none") + ".png"), ImageFormat.Png);
                    }
                    string ch = u > 0x20 && u != 0x7F && (u < 0xD800 || u > 0xDFFF) ? char.ConvertFromUtf32(u) : "";
                    if (ch == "\"") ch = "\"\"";
                    csv.Append(n).Append(',').Append(sjis >= 0 ? sjis.ToString("X4") : "").Append(',').Append(u >= 0 ? u.ToString("X4") : "").Append(",\"").Append(ch)
                       .Append("\",").Append(width).Append(',').Append(ax).Append(',').Append(ay).Append("\r\n");
                }
                atlas.Save(Path.Combine(folder, "font_atlas.png"), ImageFormat.Png);
                preview.Save(Path.Combine(folder, "font_atlas_preview.png"), ImageFormat.Png);
                File.WriteAllText(Path.Combine(folder, "fonts.csv"), csv.ToString(), new UTF8Encoding(true));
            }
            return set.Label + ": " + count + " glyphs of " + cell + " x " + cell + " into " + folder + " (font_atlas.png, font_atlas_preview.png, fonts.csv, glyphs\\)";
        }
    }

    sealed class DumperForm : Form
    {
        static readonly Color Back = Color.FromArgb(30, 30, 36), PanelBack = Color.FromArgb(42, 42, 50), Ink = Color.FromArgb(220, 220, 230);
        readonly CheckedListBox sets = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.None };
        readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 60, Padding = new Padding(6) };
        readonly Label where = new Label { Dock = DockStyle.Top, Height = 40, Padding = new Padding(6) };
        string data;

        public DumperForm()
        {
            Text = "Texture Dumper";
            Width = 560; Height = 420;
            BackColor = Back; ForeColor = Ink; Font = new Font("Segoe UI", 9.5f);
            sets.BackColor = PanelBack; sets.ForeColor = Ink;
            foreach (var s in DumpSets.Rows) sets.Items.Add(s.Label, true);
            var tip = new ToolTip { AutoPopDelay = 20000 };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(4) };
            var dump = Button("Dump checked"); var open = Button("Open textures folder"); var pick = Button("Choose game folder...");
            tip.SetToolTip(sets, string.Join("\n\n", DumpSets.Rows.Select(r => r.Label + ": " + r.Purpose)));
            buttons.Controls.AddRange(new Control[] { dump, open, pick });
            var mid = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6) };
            mid.Controls.Add(sets);
            Controls.Add(mid); Controls.Add(buttons); Controls.Add(status); Controls.Add(where);
            data = Dumper.FindData(null, AppDomain.CurrentDomain.BaseDirectory);
            Dumper.TexturesFolder();
            ShowWhere();
            dump.Click += (s, e) => DumpChecked();
            open.Click += (s, e) => System.Diagnostics.Process.Start("explorer.exe", Dumper.TexturesFolder());
            pick.Click += (s, e) =>
            {
                using (var f = new FolderBrowserDialog { Description = "Pick the game folder (or its DATA folder)" })
                    if (f.ShowDialog(this) == DialogResult.OK) { data = Dumper.FindData(f.SelectedPath, f.SelectedPath); ShowWhere(); }
            };
        }

        Button Button(string text) => new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = PanelBack, ForeColor = Ink };

        void ShowWhere()
        {
            where.Text = data != null ? "Game files: " + data + "\r\nDumps go to: " + Dumper.TexturesFolder() : "Game files not found: use \"Choose game folder...\"";
        }

        void DumpChecked()
        {
            if (data == null) { status.Text = "Choose the game folder first."; return; }
            var lines = new List<string>();
            Cursor = Cursors.WaitCursor;
            try
            {
                for (int i = 0; i < sets.Items.Count; i++)
                {
                    if (!sets.GetItemChecked(i)) continue;
                    status.Text = "Dumping " + DumpSets.Rows[i].Label + "..."; status.Refresh();
                    try { lines.Add(Dumper.Dump(DumpSets.Rows[i], data, Dumper.TexturesFolder())); }
                    catch (Exception e) { lines.Add(DumpSets.Rows[i].Label + ": failed, " + e.Message); }
                }
            }
            finally { Cursor = Cursors.Default; }
            status.Text = lines.Count == 0 ? "Nothing checked." : string.Join("\r\n", lines);
        }
    }
}
