using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NpcViewer
{
    /// <summary>
    /// PSP maps with their own objects in them (sheets/dlc_import.json "map_objects", added 2026-12-25). Portable 2 Infinity keeps a map's boxes, sliding
    /// doors, laser fences, terminals, keys, pads and healing pads in a second file, Scene/Object/xf_sn_&lt;area&gt;&lt;number&gt;_ob.nbl (its 08A03184: the map's own
    /// number, else its half hundred LL / SS, its hundred xx, its thousand xxx), with the beta's own obj_param row numbers; the beta loads a map's
    /// objects from the map file itself. So each map listed is written again as the converted map plus every file and picture of its pack
    /// (Roll.Merge, as Clad 6's). A map that isn't the plain converted one any more is left alone.
    /// </summary>
    static class MapObjects
    {
        public static Dictionary<string, object> Run(string data, Dictionary<string, object> sheet, bool dry, string dlc)
        {
            var said = new Dictionary<string, object>();
            var maps = PspMaps.InstalledMaps(data, dlc).ToDictionary(v => v.Value.Name, v => (v.Key, v.Value.Path), StringComparer.OrdinalIgnoreCase);
            int made = 0, there = 0; long bytes = 0;
            var not = new List<string>();
            foreach (var row in ((object[])sheet["packs"]).Cast<Dictionary<string, object>>())
            {
                string packPath = Path.Combine(data, dlc, ((string)row["pack"]).Replace('/', Path.DirectorySeparatorChar));
                byte[] pack = File.Exists(packPath) ? File.ReadAllBytes(packPath) : null;
                foreach (string name in (object[])row["maps"])
                {
                    try
                    {
                        if (pack == null) throw new Exception("no " + row["pack"] + " (import PSPI first)");
                        if (!maps.TryGetValue(name, out var m) || !File.Exists(m.Path)) throw new Exception("the map isn't in the game's folders");
                        string own = Path.Combine(data, dlc, m.Key.StartsWith(dlc + "/") ? m.Key.Substring(dlc.Length + 1) : m.Key).Replace('/', Path.DirectorySeparatorChar);
                        if (!File.Exists(own)) throw new Exception("its converted file " + m.Key + " is gone");
                        var plain = File.ReadAllBytes(own);
                        var now = File.ReadAllBytes(m.Path);      // the converted map as it is, or as MapInstall leaves it (its particle files' cells set right): still without its objects
                        if (!now.SequenceEqual(plain) && !now.SequenceEqual(Roll.RightCells(data, plain))) { there++; continue; }
                        var all = Roll.Merge(plain, pack, "", new List<string>(), new Dictionary<uint, uint>(), 0, null, out string what);
                        if (!dry) { File.WriteAllBytes(m.Path + ".new", all); File.Delete(m.Path); File.Move(m.Path + ".new", m.Path); Roll.CellsOf(data, m.Path); }
                        made++; bytes += all.Length;
                    }
                    catch (Exception x) { not.Add(name + ": " + x.Message); }
                }
            }
            said["maps_given_their_objects"] = made; said["maps_with_them_already"] = there; said["megabytes"] = Math.Round(bytes / 1e6, 1);
            if (not.Count > 0) said["maps_left_as_they_were"] = not;
            return said;
        }
    }
}
