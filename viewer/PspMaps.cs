using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace NpcViewer
{
    /// <summary>
    /// The PSP's maps the DLC Importer brought into DATA/DLC-PSP (shared by the Map Viewer and the Mission Importer): the files its catalog.json lists
    /// with a scene list (nbl_scene_filelist.rel) and shapes, each labelled by the area its backdrop's name gives (sf_..._dvn_: green plains...).
    /// </summary>
    public static class PspMaps
    {
        public sealed class Entry { public string Path, File, Label, Area, Rel; }      // Rel: its catalog path

        /// <summary>A PSP map copied into the game's own map folder by the DLC Importer (DATA/DLC-PSP/maps.json): Psp = its file in DLC-PSP
        /// (catalog path), Name = xf_sn_&lt;area&gt;&lt;number&gt;_00, Folder = Scene or Scene2, Path = the copy.</summary>
        public sealed class Installed { public string Psp, Name, Area, Folder, Label, Path; public int Number; }

        /// <summary>The PSP-type sources' folders under DATA (added 2026-12-19: Phantasy Star Portable, then Phantasy Star Portable 2 Infinity). Their catalog paths
        /// are DLC-PSP's as they are and the others' prefixed with their folder ('DLC-PSPI/...'), so a path is unique across them and DLC-PSP's stay as saved.</summary>
        public static readonly string[] Folders = { "DLC-PSP", "DLC-PSPI" };

        static string Key(string dlc, string rel) => dlc == "DLC-PSP" ? rel : dlc + "/" + rel;

        /// <summary>The PSP maps in the game's map folders (each source's maps.json; dlc null = every source), by their catalog path.</summary>
        public static Dictionary<string, Installed> InstalledMaps(string data, string dlc = null)
        {
            var found = new Dictionary<string, Installed>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in Folders.Where(x => dlc == null || x.Equals(dlc, StringComparison.OrdinalIgnoreCase))) InstalledInto(found, data, d);
            return found;
        }

        static void InstalledInto(Dictionary<string, Installed> found, string data, string dlc)
        {
            string f = System.IO.Path.Combine(data, dlc, "maps.json");
            if (!File.Exists(f)) return;
            try
            {
                var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(f));
                foreach (Dictionary<string, object> m in (object[])root["maps"])
                {
                    var e = new Installed { Psp = m["psp"].ToString(), Name = m["name"].ToString(), Area = m["area"].ToString(), Folder = m["folder"].ToString(), Label = m["label"].ToString(), Number = Convert.ToInt32(m["number"]) };
                    e.Path = System.IO.Path.Combine(data, e.Folder, e.Name + ".nbl");
                    if (File.Exists(e.Path)) found[e.Psp] = e;
                }
            }
            catch (Exception) { }
        }

        /// <summary>The maps of every PSP-type source (dlc null) or of one (DLC-PSP, DLC-PSPI).</summary>
        public static List<Entry> List(string data, string dlc = null)
        {
            var found = new List<Entry>();
            foreach (var d in Folders.Where(x => dlc == null || x.Equals(dlc, StringComparison.OrdinalIgnoreCase))) ListInto(found, data, d);
            return found.OrderBy(r => r.Label).ThenBy(r => r.File).ToList();
        }

        static void ListInto(List<Entry> found, string data, string dlc)
        {
            string dir = Path.Combine(data, dlc), cat = Path.Combine(dir, "catalog.json");
            if (!File.Exists(cat)) return;
            try
            {
                var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var root = (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(cat));
                foreach (Dictionary<string, object> f in (object[])root["files"])
                {
                    var inside = ((object[])f["inside"]).Select(x => x.ToString()).ToList();
                    if (!inside.Contains("nbl_scene_filelist.rel")) continue;
                    var shapes = inside.Where(x => x.EndsWith(".ynj") || x.EndsWith(".xnj")).Select(x => x.Substring(0, x.Length - 4)).ToList();
                    if (shapes.Count == 0) continue;
                    string rel = f["path"].ToString(), path = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(path)) continue;
                    string label = Label(shapes, f.ContainsKey("status") ? f["status"]?.ToString() : null);
                    found.Add(new Entry { Path = path, File = (dlc == "DLC-PSP" ? "" : "PSPI ") + rel.Replace("_unlisted/", ""), Label = dlc == "DLC-PSP" ? label : "PSPI: " + label, Area = AreaOf(shapes), Rel = Key(dlc, rel) });
                }
            }
            catch (Exception) { }
        }

        /// <summary>The PSP area a map is in: its backdrop's first two letters (sf_..._dvn_: sf), "" when it names none.</summary>
        public static string AreaOf(List<string> shapes)
        {
            var back = Backdrop(shapes);
            return back.Length >= 2 && AreaName(back.Substring(0, 2)) != null ? back.Substring(0, 2) : "";
        }

        static string Backdrop(List<string> shapes) => shapes.FirstOrDefault(n => (n.Contains("_dvn_") || n.Contains("_dvz_")) && !n.StartsWith("sa_")) ?? shapes.FirstOrDefault(n => n.Contains("_dvn_") || n.Contains("_dvz_")) ?? shapes.FirstOrDefault(n => n.StartsWith("sn_") || n.StartsWith("sm_")) ?? "";

        public static string Label(List<string> shapes, string status = null)
        {
            var back = shapes.FirstOrDefault(n => (n.Contains("_dvn_") || n.Contains("_dvz_")) && !n.StartsWith("sa_")) ?? shapes.FirstOrDefault(n => n.Contains("_dvn_") || n.Contains("_dvz_")) ?? shapes.FirstOrDefault(n => n.StartsWith("sn_") || n.StartsWith("sm_")) ?? "";
            string area = back.Length >= 2 ? back.Substring(0, 2) : "";
            string name = AreaName(area) ?? "area " + (back.Length > 0 ? back : shapes[0]);
            int tiles = shapes.Count(n => Regex.IsMatch(n, @"^\d{4}$"));
            var joined = status == null ? null : Regex.Match(status, @"its (\d+) rooms joined");       // the DLC Importer joins a map's rooms into 0000 (dlcimporter/Rooms.cs)
            if (joined != null && joined.Success) tiles = int.Parse(joined.Groups[1].Value);
            bool boss = shapes.Any(n => n.Contains("boss"));
            return name + (boss ? ", boss arena" : tiles > 0 ? ", " + tiles + " blocks" : "") + (back.Length > 0 && !name.Contains(back) ? "  [" + back + "]" : "");
        }

        /// <summary>Named from how each looks in the Map Viewer (the 360's own codes sf, sk, sr, sn mean the same there).</summary>
        public static string AreaName(string area)
        {
            switch (area)
            {
                case "sf": return "green plains";
                case "sk": return "red-leaf forest";
                case "sr": return "spiked caverns";
                case "sn": return "ship";
                case "sd": return "desert";
                case "sa": return "desert crater";
                case "si": return "dense forest";
                case "sl": return "factory";
                case "sp": return "space station";
                case "sc": return "train";
                case "st": return "red block halls";
                case "sm": return "dark highlands";
                case "mc": return "mushroom forest";
                case "sv": return "volcano";                  // these five: Phantasy Star Portable 2 Infinity's own areas (added 2026-12-19)
                case "mf": return "seaside field";
                case "sb": return "ship halls";
                case "sz": return "PSO-style stages";
                case "sj": return "shrine halls";
                default: return null;
            }
        }
    }
}
