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
        public sealed class Entry { public string Path, File, Label; }

        public static List<Entry> List(string data)
        {
            var found = new List<Entry>();
            string dir = Path.Combine(data, "DLC-PSP"), cat = Path.Combine(dir, "catalog.json");
            if (!File.Exists(cat)) return found;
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
                    found.Add(new Entry { Path = path, File = rel.Replace("_unlisted/", ""), Label = Label(shapes) });
                }
            }
            catch (Exception) { }
            return found.OrderBy(r => r.Label).ThenBy(r => r.File).ToList();
        }

        public static string Label(List<string> shapes)
        {
            var back = shapes.FirstOrDefault(n => (n.Contains("_dvn_") || n.Contains("_dvz_")) && !n.StartsWith("sa_")) ?? shapes.FirstOrDefault(n => n.Contains("_dvn_") || n.Contains("_dvz_")) ?? shapes.FirstOrDefault(n => n.StartsWith("sn_") || n.StartsWith("sm_")) ?? "";
            string area = back.Length >= 2 ? back.Substring(0, 2) : "";
            string name = AreaName(area) ?? "area " + (back.Length > 0 ? back : shapes[0]);
            int tiles = shapes.Count(n => Regex.IsMatch(n, @"^\d{4}$"));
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
                default: return null;
            }
        }
    }
}
