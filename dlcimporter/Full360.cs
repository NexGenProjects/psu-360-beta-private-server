using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace NpcViewer
{
    /// <summary>
    /// The Xbox 360 full game (sheets/dlc_import.json source "xbox360-full", added 2026-12-21): its maps are the beta's own format (NMLB, the same
    /// 24 area codes), so nothing is converted. Every map in its DATA\Scene and DATA\Scene2 that the beta lacks is copied into the same folder
    /// under the same name; a file the game already has is never replaced. DATA\DLC-Base-360\maps.json lists what was copied (the Map Viewer's
    /// and Level Editor's labels; a rerun skips those already there). Its .adx music and voices the beta lacks go next to the game's own (2026-12-21). Its missions (DATA\Quest) are read by ~/psu-work/full360/quests360.py
    /// and saved by the Level Editor's --import-missions; the server leaves out any mission whose maps are not in the game's DATA.
    /// </summary>
    static class Full360
    {
        /// <summary>Whether two files start the same (their first 64 KB): with equal sizes, taken as the same file.</summary>
        static bool SameStart(string a, string b)
        {
            var x = new byte[65536]; var y = new byte[65536];
            int n, m;
            using (var fa = File.OpenRead(a)) n = fa.Read(x, 0, x.Length);
            using (var fb = File.OpenRead(b)) m = fb.Read(y, 0, y.Length);
            return n == m && x.Take(n).SequenceEqual(y.Take(m));
        }

        /// <summary>A path Windows' old 260-character limit would refuse (the add-on's zip in the game's content folder is 263 long), in its \\?\ form. Added 2026-12-21.</summary>
        static string Long(string path) => path.Length >= 240 && !path.StartsWith(@"\\?\") ? @"\\?\" + Path.GetFullPath(path) : path;

        public static Dictionary<string, object> Run(Dictionary<string, object> src, string game, bool dry)
        {
            if (src.ContainsKey("package")) return Addon(src, game, dry);
            var said = new Dictionary<string, object>();
            string from = Path.Combine(game, ((string)src["input"]).Replace('/', Path.DirectorySeparatorChar));
            string data = Path.Combine(game, "DATA");
            if (!Directory.Exists(Path.Combine(from, "Scene"))) { said["maps"] = "no Scene folder in " + from; return said; }
            string outDir = Path.Combine(data, (string)src["out"]);
            var listPath = Path.Combine(outDir, "maps.json");
            var list = new List<Dictionary<string, object>>();
            int copied = 0, already = 0, kept = 0;
            long bytes = 0;
            foreach (var folder in new[] { "Scene", "Scene2" })
            {
                string a = Path.Combine(from, folder), b = Path.Combine(data, folder);
                if (!Directory.Exists(a)) continue;
                foreach (var f in Directory.GetFiles(a, "xf_sn_*.nbl").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    string name = Path.GetFileName(f), to = Path.Combine(b, name);
                    var row = new Dictionary<string, object> { { "name", Path.GetFileNameWithoutExtension(name) }, { "folder", folder }, { "area", name.Substring(6, 2) }, { "size", new FileInfo(f).Length } };
                    if (File.Exists(to))
                    {
                        if (new FileInfo(to).Length == new FileInfo(f).Length) already++; else kept++;
                        continue;           // the game's own (or another import's): never replaced
                    }
                    if (!dry) File.Copy(f, to, false);
                    bytes += new FileInfo(f).Length;
                    copied++;
                    list.Add(row);
                    if (copied % 50 == 0) Console.WriteLine((dry ? "would copy " : "copied ") + copied + " maps so far");
                }
            }
            // the music and voice files (.adx) the beta lacks, e.g. xa_MOTWOB_CITY.adx for Dagora City (added 2026-12-21): next to the game's own
            int sounds = 0;
            foreach (var f in Directory.GetFiles(from, "*.adx"))
            {
                string to = Path.Combine(data, Path.GetFileName(f));
                if (File.Exists(to)) continue;
                if (!dry) File.Copy(f, to, false);
                bytes += new FileInfo(f).Length;
                sounds++;
            }
            said["sounds"] = (dry ? "would copy " : "copied ") + sounds + " music and voice files the game lacks";
            // the full conversion (added 2026-12-21: 'All shops all music is to be overwritten by the full game'): the sheet row's "overwrite"
            // files and every .adx both games have but that differs are replaced by the full game's, the beta's kept once in <out>\original
            int replaced = 0;
            var over = src.TryGetValue("overwrite", out var ov) && ov is object[] oa ? oa.Select(x => (string)x).ToList() : new List<string>();
            if (over.Count > 0)
            {
                string keep = Path.Combine(data, (string)src["out"], "original");
                var names = over.Concat(Directory.GetFiles(from, "*.adx").Select(Path.GetFileName)).Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (var n in names)
                {
                    string a = Path.Combine(from, n), b = Path.Combine(data, n);
                    if (!File.Exists(a) || !File.Exists(b) || new FileInfo(a).Length == new FileInfo(b).Length && SameStart(a, b)) continue;
                    if (!dry)
                    {
                        Directory.CreateDirectory(keep);
                        string k = Path.Combine(keep, n);
                        if (!File.Exists(k)) File.Copy(b, k, false);
                        File.Copy(a, b, true);
                    }
                    replaced++;
                }
                said["replaced"] = (dry ? "would replace " : "replaced ") + replaced + " music, sound and movie files with the full game's (the beta's kept in DATA/" + src["out"] + "/original)";
            }
            if (!dry)
            {
                Directory.CreateDirectory(outDir);
                var old = File.Exists(listPath) ? ((object[])((Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(listPath)))["maps"])
                    .Cast<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
                var all = old.Where(o => !list.Any(n => (string)n["name"] == (string)o["name"])).Concat(list).ToList();
                File.WriteAllText(listPath, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(new Dictionary<string, object> {
                    { "about", "Maps the DLC Importer copied from the Xbox 360 full game into DATA\\Scene and DATA\\Scene2 (sheets/dlc_import.json xbox360-full); the game's own files are never replaced." },
                    { "maps", all } }));
            }
            said["maps"] = (dry ? "would copy " : "copied ") + copied + " maps (" + (bytes / 1048576) + " MB); " + already + " the game already has; " + kept + " the game has a different file of that name (kept)";
            return said;
        }

        /// <summary>
        /// An Xbox 360 add-on package (source row with "package", added 2026-12-21: Ambition of the Illuminus, one STFS file inside the zip in its
        /// input folder): taken out of the zip once (kept beside it as package.stfs), then every map (DATA\Scene, Scene2) and .adx the game lacks is
        /// copied in, never over a file. Its enemies, bosses and weapons are not: the beta's program has no code for those enemies (each has its own
        /// SetSelect/Se files in the program) and its weapon pack and item tables are laid out differently.
        /// </summary>
        static Dictionary<string, object> Addon(Dictionary<string, object> src, string game, bool dry)
        {
            var said = new Dictionary<string, object>();
            string dir = Path.Combine(game, ((string)src["input"]).Replace('/', Path.DirectorySeparatorChar));
            string data = Path.Combine(game, "DATA");
            string pkg = Path.Combine(dir, "package.stfs");
            if (!File.Exists(pkg))
            {
                var zip = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.zip").FirstOrDefault() : null;
                if (zip == null) { said["maps"] = "no package and no zip in " + dir; return said; }
                if (dry) { said["package"] = "would take the package out of " + Path.GetFileName(zip); return said; }
                Console.WriteLine("Taking the package out of " + Path.GetFileName(zip) + " (about 2 GB, once)...");
                using (var z = System.IO.Compression.ZipFile.OpenRead(Long(zip)))
                {
                    var e = z.Entries.Where(x => x.Length > 0).OrderByDescending(x => x.Length).First();
                    using (var i = e.Open()) using (var o = File.Create(pkg + ".part")) i.CopyTo(o);
                }
                File.Move(pkg + ".part", pkg);
            }
            var list = new List<Dictionary<string, object>>();
            int maps = 0, sounds = 0, already = 0;
            long bytes = 0;
            var renumber = Program.Renumber(src);
            using (var p = new Stfs(pkg))
            {
                foreach (var e in p.Entries.Where(x => !x.Folder))
                {
                    string[] parts = e.Path.Split('/');
                    bool map = parts.Length == 2 && (parts[0] == "Scene" || parts[0] == "Scene2") && parts[1].StartsWith("xf_sn_") && parts[1].EndsWith(".nbl");
                    bool sound = parts.Length == 1 && parts[0].EndsWith(".adx", StringComparison.OrdinalIgnoreCase);
                    if (!map && !sound) continue;
                    // a map whose number another game's map has here: under the sheet's free number (renumber, added 2026-12-24)
                    string own = parts[parts.Length - 1], free = null;
                    if (map && renumber.TryGetValue(own.Substring(6, own.Length - 13), out free)) parts[1] = "xf_sn_" + free + "_00.nbl";
                    string to = Path.Combine(data, Path.Combine(parts));
                    if (File.Exists(to)) { already++; continue; }
                    if (!dry) p.CopyTo(e, to);
                    bytes += e.Size;
                    if (map) { maps++; list.Add(new Dictionary<string, object> { { "name", Path.GetFileNameWithoutExtension(parts[1]) }, { "folder", parts[0] }, { "area", parts[1].Substring(6, 2) }, { "size", e.Size } }); if (free != null) list.Last()["own_name"] = Path.GetFileNameWithoutExtension(own); }
                    else sounds++;
                }
            }
            if (!dry)
            {
                string outDir = Path.Combine(data, (string)src["out"]);
                Directory.CreateDirectory(outDir);
                string listPath = Path.Combine(outDir, "maps.json");
                var old = File.Exists(listPath) ? ((object[])((Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(listPath)))["maps"])
                    .Cast<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
                File.WriteAllText(listPath, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(new Dictionary<string, object> {
                    { "about", "Maps the DLC Importer copied from " + src["name"] + " into DATA/Scene and DATA/Scene2; the game's own files are never replaced." },
                    { "maps", old.Where(o => !list.Any(n => (string)n["name"] == (string)o["name"])).Concat(list).ToList() } }));
            }
            said["maps"] = (dry ? "would copy " : "copied ") + maps + " maps and " + sounds + " music files (" + (bytes / 1048576) + " MB); " + already + " the game already has";
            return said;
        }
    }
}
