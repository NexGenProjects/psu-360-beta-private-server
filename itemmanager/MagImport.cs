using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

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

        /// <summary>The mag table from every imported R-Mag; no file when there are none. Returns how many.</summary>
        public static int WritePatch(string game)
        {
            var mags = Importer.ReadImported(game).Where(x => x.ContainsKey("magWait")).Take(MaxMags).ToList();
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
                int B(string k) => Math.Max(0, Math.Min(255, Convert.ToInt32(m[k])));
                Word(at, number, Convert.ToString(m["name"]) + " (" + Convert.ToString(m["item"]) + ", PSP " + (m.TryGetValue("magFrom", out var f) ? f : "?") + ")");
                Word(at + 4, (uint)(B("magWait") << 24 | B("magGap") << 16 | B("magShots") << 8 | B("magKind")), null);
            }
            File.WriteAllText(file, sb.ToString());
            return mags.Count;
        }
    }
}
