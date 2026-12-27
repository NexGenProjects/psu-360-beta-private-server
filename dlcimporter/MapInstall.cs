using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace NpcViewer
{
    /// <summary>
    /// The converted PSP maps put where the game loads maps (added 2026-11-15: 'put one converted PSP map into the game's map folder under a free map
    /// number ... do it for all of the map files so that way I can just make my own version of the psp maps'). The game opens a map as
    /// DATA\Scene\ or DATA\Scene2\xf_sn_&lt;area&gt;&lt;number&gt;_00.nbl, the folder by the area's row in its table at 8271AC18 (82268668, 822608C8).
    /// Each PSP map (DLC-PSP catalog: a scene list and shapes) goes in under its area's code from sheets/dlc_import.json map_install, numbered
    /// from that row's first_number up, a number no file of the game has; DLC-PSP/maps.json keeps who got which number, so the numbers stay
    /// from import to import and missions made with them keep working. Only files this wrote (in maps.json) are ever replaced.
    /// </summary>
    static class MapInstall
    {
        /// <summary>One source's maps (dlc: its folder under DATA, DLC-PSP or DLC-PSPI; numberShift: added to each rule's first_number, so each source
        /// keeps its own number range - added 2026-12-19 for PSPI).</summary>
        public static Dictionary<string, object> Run(string data, object[] rows, bool dry, string dlc = "DLC-PSP", int numberShift = 0)
        {
            var rules = rows.Cast<Dictionary<string, object>>().ToDictionary(r => r["psp_area"].ToString(), r => r);
            var before = PspMaps.InstalledMaps(data, dlc);                  // ours, from the last import
            var ours = new HashSet<string>(before.Values.Select(v => v.Path), StringComparer.OrdinalIgnoreCase);
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<Dictionary<string, object>>();
            int copied = 0, same = 0, kept = 0;
            foreach (var m in PspMaps.List(data, dlc).OrderBy(e => e.Rel, StringComparer.Ordinal))
            {
                var rule = rules.TryGetValue(m.Area ?? "", out var r) ? r : rules["other"];
                string area = rule["game_area"].ToString(), folder = rule["folder"].ToString();
                int number = -1;
                if (before.TryGetValue(m.Rel, out var was) && was.Area == area && was.Folder == folder) number = was.Number;
                if (number < 0 || taken.Contains(area + number))
                {
                    number = Convert.ToInt32(rule["first_number"]) + numberShift;
                    while (number <= 9999 && (taken.Contains(area + number) || Taken(data, area, number, ours) || before.Values.Any(v => v.Area == area && v.Number == number && v.Psp != m.Rel))) number++;
                    if (number > 9999) { kept++; continue; }
                }
                taken.Add(area + number);
                string name = "xf_sn_" + area + number.ToString("0000") + "_00", path = Path.Combine(data, folder, name + ".nbl");
                if (File.Exists(path) && !ours.Contains(path)) { kept++; continue; }       // the game's own: never replaced
                if (File.Exists(path) && new FileInfo(path).Length == new FileInfo(m.Path).Length && File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(m.Path))) same++;
                else
                {
                    if (!dry) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.Copy(m.Path, path, true); Roll.CellsOf(data, path); }
                    copied++;
                }
                list.Add(new Dictionary<string, object> { { "psp", m.Rel }, { "name", name }, { "area", area }, { "folder", folder }, { "number", number }, { "label", m.Label }, { "psp_area", m.Area ?? "" } });
            }
            // maps of ours the PSP no longer lists: taken out again (only ours)
            int removed = 0;
            foreach (var v in before.Values.Where(v => !list.Any(l => (string)l["name"] == v.Name)))
                if (!dry && File.Exists(v.Path)) { File.Delete(v.Path); removed++; }
            if (!dry)
                File.WriteAllText(Path.Combine(data, dlc, "maps.json"), new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(new Dictionary<string, object> {
                    { "about", "The " + dlc + " maps the DLC Importer put in the game's map folders (Scene, Scene2) as xf_sn_<area><number>_00.nbl: psp = its file (its catalog path; DLC-PSPI's begin 'DLC-PSPI/'). The Level Editor lists them under PSP DLC Maps." },
                    { "maps", list } }), new UTF8Encoding(false));
            Console.WriteLine(dlc + " maps in the game's map folders: " + list.Count + " (" + copied + " copied, " + same + " already there" + (kept > 0 ? ", " + kept + " left out: no free number or a file of the game's own" : "") + (removed > 0 ? ", " + removed + " taken out" : "") + ")");
            return new Dictionary<string, object> { { "maps_installed", list.Count }, { "maps_copied", copied }, { "maps_left_out", kept } };
        }

        /// <summary>A map number the game already has a file for, in either folder (a file this importer wrote earlier doesn't count).</summary>
        static bool Taken(string data, string area, int number, HashSet<string> ours)
        {
            string name = "xf_sn_" + area + number.ToString("0000") + "_00.nbl";
            return new[] { "Scene", "Scene2" }.Select(f => Path.Combine(data, f, name)).Any(p => File.Exists(p) && !ours.Contains(p));
        }
    }
}
