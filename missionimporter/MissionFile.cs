using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using NpcViewer;

namespace MissionImporter
{
    /// <summary>
    /// A mission as a file of its own (added 2026-11-20: 'an export mission and import mission option ... Generating this file does not use mongo',
    /// 'people that dont have mongo working can export the map file and the ones hosting can just simply import the map file into the mission
    /// importer tool'). A .psumission file is JSON: {format "psu-mission", version, exported, tool, mission (the Mission as the importer keeps it:
    /// its blocks, spawn, enemy groups, boxes, doors, keys, laser fences, drops, rewards, ranks, counter and NPCs), maps: one row a map a block plays
    /// in {file, folder, size, sha1, psp: its DLC-PSP catalog path when the DLC Importer made it, label}}. The game's own map files are never in it:
    /// each player has them from their own copy (a PSP map from their own DLC Importer run, found again by its PSP path even when it has another
    /// number on their PC). Importing puts it in the list unsaved; Save to MongoDB then saves it as any other mission.
    /// </summary>
    public static class MissionFile
    {
        public const string Format = "psu-mission", Extension = ".psumission";
        public const int Version = 1;
        static readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public sealed class MapRef { public string File { get; set; } public string Folder { get; set; } public long Size { get; set; } public string Sha1 { get; set; } public string Psp { get; set; } /* Source: the game it was imported from (the DLC Importer's id; added 2026-12-24) */ public string Source { get; set; } public string Label { get; set; } }
        public sealed class Content
        {
            public string format { get; set; } = Format;
            public int version { get; set; } = Version;
            public string exported { get; set; }
            public string tool { get; set; }
            public Mission mission { get; set; }
            public List<MapRef> maps { get; set; } = new List<MapRef>();
        }

        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> sums = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
        /// <summary>A map file's sum, worked out once for as long as the file stays the same: a pack of the whole mission list names each map many times (added 2026-12-25).</summary>
        static string Sha1(string path) { var f = new FileInfo(path); return sums.GetOrAdd(path + "|" + f.LastWriteTimeUtc.Ticks + "|" + f.Length, _ => Sum(path)); }
        static string Sum(string path) { using (var h = SHA1.Create()) using (var f = File.OpenRead(path)) return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant(); }

        /// <summary>The map file a block names, in the game's Scene or Scene2 folder, or null.</summary>
        public static string MapPath(string data, string map, out string folder)
        {
            foreach (var f in new[] { "Scene", "Scene2" })
            {
                string p = Path.Combine(data, f, map + ".nbl");
                if (File.Exists(p)) { folder = f; return p; }
            }
            folder = null;
            return null;
        }

        /// <summary>Writes the mission to a file (no MongoDB).</summary>
        public static void Export(Mission m, string path, string data, Dictionary<string, PspMaps.Installed> psp, string tool)
        {
            var c = new Content { exported = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"), tool = tool, mission = js.Deserialize<Mission>(js.Serialize(m)) };
            c.mission.SavedAs = null;
            var byName = psp.Values.ToDictionary(v => v.Name, v => v, StringComparer.OrdinalIgnoreCase);
            foreach (var map in m.Blocks.Select(b => b.Map).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var r = new MapRef { File = map };
                string p = MapPath(data, map, out string folder);
                if (p != null) { r.Folder = folder; r.Size = new FileInfo(p).Length; r.Sha1 = Sha1(p); }
                r.Source = Sharing.Needs.SourceOf(data, map);
                if (byName.TryGetValue(map, out var inst)) { r.Psp = inst.Psp; r.Label = inst.Label; }
                c.maps.Add(r);
            }
            File.WriteAllText(path, js.Serialize(c), new UTF8Encoding(false));
        }

        /// <summary>
        /// Reads a mission file. Each block's map is looked for on this PC: a PSP map by its PSP path (renamed to this PC's number for it), else by
        /// its file name. notes: what was found and what is missing, in plain words.
        /// </summary>
        public static Mission Import(string path, string data, Dictionary<string, PspMaps.Installed> psp, out List<string> notes)
        {
            if (Sharing.MissionPack.IsPack(path)) return Sharing.MissionPack.ImportMission(path, data, psp, out notes);      // a signed mission pack (Sharing/MissionPack.cs, added 2026-12-22)
            notes = new List<string>();
            var c = js.Deserialize<Content>(File.ReadAllText(path));
            if (c == null || c.format != Format || c.mission == null) throw new Exception("this isn't a mission file made by the Level Editor (Mission Importer)");
            return Take(c, data, psp, notes);
        }

        /// <summary>A mission file's content made this PC's: its maps found here (Import, and each mission of a set, MissionSet).</summary>
        internal static Mission Take(Content c, string data, Dictionary<string, PspMaps.Installed> psp, List<string> notes)
        {
            if (c.version > Version) notes.Add("It was made by a newer Level Editor; anything this one doesn't know is left out.");
            var m = c.mission;
            m.SavedAs = null;
            var rename = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in c.maps ?? new List<MapRef>())
            {
                if (!string.IsNullOrEmpty(r.Psp))
                {
                    if (psp.TryGetValue(r.Psp, out var here))
                    {
                        if (!here.Name.Equals(r.File, StringComparison.OrdinalIgnoreCase)) { rename[r.File] = here.Name; notes.Add("The PSP map " + r.File + " is " + here.Name + " on this PC: its blocks use that."); }
                    }
                    else notes.Add("It needs the PSP map " + r.File + " (" + r.Label + "), which this PC hasn't got: run the DLC Importer with the PSP files first, then import it again.");
                    continue;
                }
                string p = MapPath(data, r.File, out _);
                if (p == null) notes.Add("Its map " + r.File + (Sharing.Needs.GameOf(r.Source) is Sharing.Needs.Game from ? " is from " + from.Name + ": add it with the DLC Importer from your own copy." : " isn't in this game's map folders."));
                else if (!string.IsNullOrEmpty(r.Sha1) && Sha1(p) != r.Sha1) notes.Add("Its map " + r.File + " is a different file on this PC than on the PC it was made on: check where things stand.");
            }
            foreach (var b in m.Blocks) if (b.Map != null && rename.TryGetValue(b.Map, out var to)) b.Map = to;
            return m;
        }
    }
}
