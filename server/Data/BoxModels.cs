using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PsuServer.Data
{
    /// <summary>
    /// The look a box really gets (added 2026-12-25: "I think boxes are missing in this story mission", then "yes fix it all"). A map can only show the box models
    /// in its own obj_param (row 100 + model); a box with any other model is there, but nobody can see it. Imported and shared missions often name the
    /// models of another map, so a box whose model its map lacks takes the map's nearest: a container for a container, a capsule for a capsule. The
    /// saved mission stays as it is.
    /// </summary>
    public static class BoxModels
    {
        const int FirstRow = 100, LastRow = 199, Container = 10, Capsule = 20, RareCapsule = 40;
        static readonly string[] Folders = { "Scene", "Scene2" };
        static readonly ConcurrentDictionary<string, Dictionary<int, string>> known = new ConcurrentDictionary<string, Dictionary<int, string>>();
        static readonly ConcurrentDictionary<string, bool> said = new ConcurrentDictionary<string, bool>();

        /// <summary>The model to send for a box of this map: its own when the map has it, or when nothing is known of the map.</summary>
        public static int Fit(string mapFile, int model)
        {
            var have = In(mapFile);
            if (have == null || have.ContainsKey(model)) return model;
            if (have.Count == 0)
            {
                if (said.TryAdd(mapFile, true)) Log.Warn("boxes: " + mapFile + " holds no box model, so its boxes can't be seen");
                return model;
            }
            int near = Nearest(have, model);
            if (said.TryAdd(mapFile + "|" + model, true)) Log.Info("boxes: " + mapFile + " has no box model " + model + ", its " + have[near] + " (" + near + ") is shown");
            return near;
        }

        static int Nearest(Dictionary<int, string> have, int model)
        {
            string[] words = model == Capsule ? new[] { "capsule", "caprea" } : model == RareCapsule ? new[] { "caprea", "capsule" } : new[] { "contena", "container", "box" };
            foreach (var word in words)
            {
                var found = have.Where(m => m.Value.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0).Select(m => m.Key).OrderBy(m => m).ToList();
                if (found.Count > 0) return found[0];
            }
            var plain = have.Where(m => m.Value.IndexOf("tree", StringComparison.OrdinalIgnoreCase) < 0 && m.Value.IndexOf("landmark", StringComparison.OrdinalIgnoreCase) < 0).Select(m => m.Key).ToList();
            return plain.Count > 0 ? plain.Min() : have.Keys.Min();
        }

        /// <summary>A map's box models and their names; null when its file can't be read here.</summary>
        static Dictionary<int, string> In(string mapFile)
        {
            if (string.IsNullOrEmpty(mapFile) || ImportedMissions.DataDir == null) return null;
            var file = Folders.Select(f => new FileInfo(Path.Combine(ImportedMissions.DataDir, f, mapFile + ".nbl"))).FirstOrDefault(f => f.Exists);
            if (file == null) return null;
            return known.GetOrAdd(file.FullName + "|" + file.LastWriteTimeUtc.Ticks + "|" + file.Length, _ =>
            {
                try
                {
                    return CustomModelMaps.RowsIn(File.ReadAllBytes(file.FullName)).Where(r => r.Key >= FirstRow && r.Key <= LastRow).ToDictionary(r => r.Key - FirstRow, r => r.Value);
                }
                catch (Exception e) { Log.Warn("boxes: " + mapFile + " can't be read: " + e.Message); return null; }
            });
        }
    }
}
