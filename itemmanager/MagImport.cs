using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ItemManager
{
    /// <summary>
    /// The PSP's R-Mags (weapon type 0x1B, 'Duke...': TItemWpnMagAuto) attack by themselves in the beta through the game patch's mag code
    /// (sheets/mag_auto.json, tools/mag_patch.py; creator 2026-12-07: 'just import the psp code into our psu as it is for those kind of mags').
    /// That code finds a mag by its item number in a table this writes (patches/534507E9 - Item Manager mags.patch.toml, at TableAddress):
    /// u32 count, then 8 bytes a mag {u32 item number, wait, gap, shots, bullet kind}, from the PSP's itemBulletParam_27MagAt.unr row of that
    /// R-Mag (0880C19C: by maker (GRM / Yohmei / Tenora / Kubara, root +8 + maker x 4: {rows, map, s16, s16 rows}) and number, 0x24 bytes a row:
    /// +0 wait, +1 gap (frames at 30 a second), +0xC shots, +0xD bullet kind - 14). The values ride in dev/Imported Items.json (mag* fields), so
    /// the file is written again from it after every import and Undo all removes both.
    /// </summary>
    static class RMags
    {
        public const uint TableAddress = 0x8270B000;      // sheets/mag_auto.json table_address
        public const int MaxMags = 200;
        public const string PatchFile = "534507E9 - Item Manager mags.patch.toml";

        public static bool IsRMag(string pspNumber) => pspNumber != null && pspNumber.Length == 8 && pspNumber.StartsWith("011B", StringComparison.OrdinalIgnoreCase);

        /// <summary>The R-Mag's PSP row: wait, gap, shots, bullet kind (14 rifle .. 23 machinegun); null when the PSP has none for it.</summary>
        public static (int Wait, int Gap, int Shots, int Kind)? PspRow(string game, string pspNumber)
        {
            string catalog = Items.PspCatalog(game);
            if (catalog == null) return null;
            var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(catalog));
            string rel = ((object[])root["files"]).Cast<Dictionary<string, object>>().Select(f => Convert.ToString(f["path"])).FirstOrDefault(p => p.EndsWith("itemBulletCommon.nbl"));
            string path = rel == null ? null : Path.Combine(Path.GetDirectoryName(catalog), rel.Replace('/', Path.DirectorySeparatorChar));
            if (path == null || !File.Exists(path)) return null;
            var file = Clothes.PspFiles(path).FirstOrDefault(f => f.Name == "itemBulletParam_27MagAt.unr");
            if (file.Data == null) return null;
            var d = file.Data; var ptr = file.Ptrs.ToDictionary(p => p.Key, p => p.Value);
            int index = Convert.ToInt32(pspNumber.Substring(4, 2), 16), maker = Convert.ToInt32(pspNumber.Substring(6, 2), 16) & 3;
            int r = BitConverter.ToInt32(d, 8), at = r + 8 + maker * 4;
            if (!ptr.TryGetValue(at, out int table)) return null;            // this maker has no R-Mags
            if (!ptr.TryGetValue(table, out int rows)) return null;
            int count = BitConverter.ToInt16(d, table + 0xA);
            if (index >= count) return null;
            int row = rows + index * 0x24;
            return (d[row], d[row + 1], d[row + 0xC], (sbyte)d[row + 0xD] + 14);
        }

        /// <summary>After an R-Mag's import: its PSP row with the import (dev/Imported Items.json) and the mag table written again.</summary>
        public static string Add(string game, string pspNumber, string itemNumber)
        {
            var row = PspRow(game, pspNumber);
            if (row == null) return " (the PSP has no attack row for it, so it won't attack by itself)";
            var r = row.Value;
            Importer.SetImportedFields(game, itemNumber, new Dictionary<string, object> { ["magWait"] = r.Wait, ["magGap"] = r.Gap, ["magShots"] = r.Shots, ["magKind"] = r.Kind, ["magFrom"] = pspNumber });
            int n = WritePatch(game);
            return " It attacks by itself as on the PSP: every " + (r.Wait / 30.0).ToString("0.0#") + " s, " + r.Shots + " shot(s) at the nearest enemy in front (" + n + " R-Mag(s) in patches\\" + PatchFile + ").";
        }

        /// <summary>After a T-Mag's import (a technique weapon, PSP type 0x1A): listed with kind 0, so the game shows the PSP's T-Mag icon for it.</summary>
        public static string AddTech(string game, string pspNumber, string itemNumber)
        {
            Importer.SetImportedFields(game, itemNumber, new Dictionary<string, object> { ["magTech"] = 1, ["magFrom"] = pspNumber });
            WritePatch(game);
            return " It shows the PSP's T-Mag icon.";
        }

        /// <summary>The mag table from every imported R-Mag; no file when there are none. Returns how many.</summary>
        public static int WritePatch(string game)
        {
            var mags = Importer.ReadImported(game).Where(x => x.ContainsKey("magWait") || x.ContainsKey("magTech")).Take(MaxMags).ToList();
            string file = Path.Combine(game, "patches", PatchFile);
            if (mags.Count == 0) { if (File.Exists(file)) File.Delete(file); return 0; }
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string hash = "723BE9A611E5EC09", title = "Phantasy Star Universe (online beta)";
            string serverPatch = Path.Combine(game, "patches", "534507E9 - PSU Private Server.patch.toml");
            if (File.Exists(serverPatch))
                foreach (var line in File.ReadLines(serverPatch).Take(10))
                {
                    if (line.StartsWith("hash = ")) hash = line.Substring(7).Trim().Trim('"');
                    if (line.StartsWith("title_name = ")) title = line.Substring(13).Trim().Trim('"');
                }
            var sb = new StringBuilder();
            sb.AppendLine("# Written by the Item Manager (dev/Item Manager.exe): the imported R-Mags the game patch's mag code attacks with (sheets/mag_auto.json). Undo all imports removes it.");
            sb.AppendLine("title_name = \"" + title + "\"");
            sb.AppendLine("title_id = \"534507E9\"");
            sb.AppendLine("hash = \"" + hash + "\"");
            sb.AppendLine();
            sb.AppendLine("[[patch]]");
            sb.AppendLine("    name = \"Item Manager: R-Mags (" + mags.Count + ")\"");
            sb.AppendLine("    desc = \"The imported R-Mags and their PSP attack rows (wait, gap, shots, bullet kind)\"");
            sb.AppendLine("    author = \"PSU 360 Beta Private Server Item Manager\"");
            sb.AppendLine("    is_enabled = true");
            void Word(uint at, uint v, string why)
            {
                sb.AppendLine();
                if (why != null) sb.AppendLine("    # " + why);
                sb.AppendLine("    [[patch.be32]]");
                sb.AppendLine("        address = 0x" + at.ToString("X8"));
                sb.AppendLine("        value = 0x" + v.ToString("X8"));
            }
            Word(TableAddress, (uint)mags.Count, "how many");
            for (int i = 0; i < mags.Count; i++)
            {
                var m = mags[i];
                uint at = TableAddress + 4 + (uint)i * 8;
                uint number = Convert.ToUInt32(Convert.ToString(m["item"]), 16);
                int B(string k) => m.ContainsKey(k) ? Math.Max(0, Math.Min(255, Convert.ToInt32(m[k]))) : 0;
                Word(at, number, Convert.ToString(m["name"]) + " (" + Convert.ToString(m["item"]) + ", PSP " + (m.TryGetValue("magFrom", out var f) ? f : "?") + ")");
                Word(at + 4, (uint)(B("magWait") << 24 | B("magGap") << 16 | B("magShots") << 8 | B("magKind")), null);
            }
            File.WriteAllText(file, sb.ToString());
            try { MagIcons.Install(game); } catch (Exception) { }      // the PSP's mag icons in the game's icon picture
            return mags.Count;
        }
    }

    /// <summary>
    /// The PSP's mag icons in the beta's icon picture (creator 2026-12-07: 'bring the icon for it in the game files too'): the PSP's
    /// ad_icon_all.xvr (DLC-PSP _unlisted/0000f000_window.nbl, 512x128) icons 386 (T-Mag) and 387 (R-Mag), 12x12, scaled to the beta's 18x18 cells
    /// 3 and 4 (its blank whip and slicer cells) of ad_icon_all.xvr in ga_window.nbl and ga_window_w.nbl (512x512, ARGB4444, twiddled); the
    /// icon rectangles are ad_icon_all.ynr / .unr ({u0, v0, u1, v1} fractions from +0x10, the icon number = the index). The game patch's icon
    /// hook (sheets/mag_auto.json) shows those cells for listed mags. The picture section is written back uncompressed (TMLB +0x14 and NMLB
    /// +0x28, its compressed size, 0), which the game's loader reads as it is; its file records stay as they were.
    /// </summary>
    static class MagIcons
    {
        public static readonly string[] Files = { "ga_window.nbl", "ga_window_w.nbl" };
        const int TMag = 386, RMag = 387, TMagCell = 3, RMagCell = 4;

        static uint Be(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
        static void SetBe(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
        static int Morton(int x, int y) { int r = 0; for (int i = 0; i < 11; i++) r |= ((x >> i) & 1) << (2 * i) | ((y >> i) & 1) << (2 * i + 1); return r; }

        static List<Rectangle> Rects(byte[] d, bool be, int w, int h)
        {
            var list = new List<Rectangle>();
            for (int o = 0x10; o + 16 <= d.Length; o += 16)
            {
                float F(int at) => BitConverter.ToSingle(be ? new[] { d[at + 3], d[at + 2], d[at + 1], d[at] } : new[] { d[at], d[at + 1], d[at + 2], d[at + 3] }, 0);
                int x0 = (int)Math.Round(F(o) * w), y0 = (int)Math.Round(F(o + 4) * h), x1 = (int)Math.Round(F(o + 8) * w), y1 = (int)Math.Round(F(o + 12) * h);
                list.Add(new Rectangle(x0, y0, x1 - x0, y1 - y0));
            }
            return list;
        }

        /// <summary>The PSP's two mag icons as 18x18 pictures (T-Mag, R-Mag); null without the PSP DLC.</summary>
        static Bitmap[] PspIcons(string game)
        {
            string catalog = Items.PspCatalog(game);
            if (catalog == null) return null;
            var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(catalog));
            string rel = ((object[])root["files"]).Cast<Dictionary<string, object>>().Where(f => f.TryGetValue("inside", out var ins) && ins is object[] a && a.Any(x => Convert.ToString(x) == "ad_icon_all.unr")).Select(f => Convert.ToString(f["path"])).FirstOrDefault();
            if (rel == null) return null;
            string path = Path.Combine(Path.GetDirectoryName(catalog), rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
            var tex = NpcViewer.Model.LoadTextures(bytes, NpcViewer.Nbl.Read(bytes, 0, null, false, true).Key).FirstOrDefault(t => t.Name == "ad_icon_all.xvr");
            var unr = Clothes.PspFiles(path).FirstOrDefault(f => f.Name == "ad_icon_all.unr");
            if (tex == null || unr.Data == null) return null;
            var rects = Rects(unr.Data, false, tex.W, tex.H);
            var all = new Bitmap(tex.W, tex.H, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            for (int y = 0; y < tex.H; y++) for (int x = 0; x < tex.W; x++) all.SetPixel(x, y, Color.FromArgb(tex.Argb[y * tex.W + x]));
            Bitmap Cut(int i)
            {
                var r = rects[i];
                var b = new Bitmap(18, 18, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(b))
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(all, new Rectangle(0, 0, 18, 18), r, GraphicsUnit.Pixel);
                }
                return b;
            }
            return new[] { Cut(TMag), Cut(RMag) };
        }

        /// <summary>Draws the two icons into both window archives (backed up first). True when both were written.</summary>
        public static bool Install(string game)
        {
            string data = Importer.Data(game);
            var icons = data == null ? null : PspIcons(game);
            if (icons == null) return false;
            int done = 0;
            foreach (var name in Files)
            {
                string path = Path.Combine(data, name);
                if (!File.Exists(path)) continue;
                var d = File.ReadAllBytes(path);
                if (System.Text.Encoding.ASCII.GetString(d, 0, 4) != "NMLB") continue;
                var main = NpcViewer.Nbl.Read(d, 0, null, false, true);
                int t = -1;
                for (int o = 0x800; o + 4 <= d.Length; o += 0x800) if (d[o] == 'T' && d[o + 1] == 'M' && d[o + 2] == 'L' && d[o + 3] == 'B') { t = o; break; }
                if (t < 0) continue;
                var tm = NpcViewer.Nbl.Read(d, t, main.Key, false);
                var atlas = tm.Files.FirstOrDefault(f => f.Name == "ad_icon_all.xvr");
                var ynr = Importer.ReadNbl(d).FirstOrDefault(f => f.Name == "ad_icon_all.ynr");
                if (atlas == null || ynr == null) continue;
                var cells = Rects(ynr.Data, true, 512, 512);
                var body = (byte[])tm.Body.Clone();
                int pix = atlas.Pos + 0x20;
                foreach (var (icon, cell) in new[] { (icons[0], TMagCell), (icons[1], RMagCell) })
                {
                    var r = cells[cell];
                    for (int y = 0; y < r.Height && y < 18; y++)
                        for (int x = 0; x < r.Width && x < 18; x++)
                        {
                            var c = icon.GetPixel(x, y);
                            int v = (c.A >> 4) << 12 | (c.R >> 4) << 8 | (c.G >> 4) << 4 | (c.B >> 4);
                            int k = pix + Morton(r.X + x, r.Y + y) * 2;
                            body[k] = (byte)v; body[k + 1] = (byte)(v >> 8);
                        }
                }
                int hdr = (int)Be(d, t + 8), dataAt = (hdr + 0x7FF) & ~0x7FF;
                var o2 = new byte[t + dataAt + ((body.Length + 0x7FF) & ~0x7FF)];
                Array.Copy(d, 0, o2, 0, t + dataAt);
                Array.Copy(body, 0, o2, t + dataAt, body.Length);
                SetBe(o2, t + 0x10, (uint)body.Length);      // the picture section: uncompressed
                SetBe(o2, t + 0x14, 0);
                SetBe(o2, 0x24, (uint)body.Length);
                SetBe(o2, 0x28, 0);
                Importer.BackupFile(data, name);
                File.WriteAllBytes(path, o2);
                done++;
            }
            return done == Files.Length;
        }
    }
}
