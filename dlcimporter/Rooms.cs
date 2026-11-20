using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NpcViewer
{
    /// <summary>
    /// A PSP map's rooms joined into one shape, as every mission map of the beta's is (creator 2026-11-20, Plant Recovery: 'the entrance and exit
    /// ways don't have textures and is just see through', shots of block 1's exit doors standing in empty purple). A PSP map is a grid of rooms,
    /// one shape each (0203.ynj ... 0504.ynj, named by grid place), and the game drew only some of them: sn7005's 0405 (x -240..-80, z -880..-560,
    /// the room the exit doors b1-door-2, b1-next-1, b1-door-3 stand in) was never drawn while its neighbour 0404 was, though both read the same
    /// (same vertex layout, materials, textures, a sane centre and radius). Every field map of the beta's (sn, sf, sd, ... 0101-1302) has a single
    /// room shape, 0000.ynj, and one LndBlock room; the beta's way of picking rooms to draw is not known, so a PSP map is given the beta's form:
    /// one 0000.ynj (every room's materials, vertex lists, primitive lists and meshsets, indices moved on), one 0000.ynt (their textures, each once),
    /// one 0000.ynv (their material motions, materials moved on), LndBlock with one room, and nbl_scene_filelist naming 0000.
    /// The converted files' layouts are Models.Ynj's, Models.Ynt's and Anim.Convert's (big-endian, pointers as offsets in the file).
    /// </summary>
    static class Rooms
    {
        static readonly Regex Room = new Regex(@"^\d{4}\.(ynj|ynt|ynv|ynm|yna)$", RegexOptions.IgnoreCase);
        public const string Joined = "0000";

        static uint U(byte[] d, int o) => Bin.Be32(d, o);
        static void Set(byte[] d, int o, uint v) { d[o] = (byte)(v >> 24); d[o + 1] = (byte)(v >> 16); d[o + 2] = (byte)(v >> 8); d[o + 3] = (byte)v; }
        static void Set16(byte[] d, int o, ushort v) { d[o] = (byte)(v >> 8); d[o + 1] = (byte)v; }
        static string Stem(string n) => n.Substring(0, n.LastIndexOf('.'));
        static string Ext(string n) => n.Substring(n.LastIndexOf('.')).ToLowerInvariant();

        /// <summary>
        /// Joins the rooms of a converted map part (files already the 360's). Returns the indexes of the files to leave out of the part (the rooms
        /// after the first, whose shapes are now in 0000), or null when the part is not a PSP map of two or more rooms or something in it is not
        /// as expected (it is then left as it was). The first room's files are renamed 0000.* and hold the joined shape, textures and motions.
        /// </summary>
        public static List<int> Join(List<Models.Inner> files, out string note)
        {
            note = null;
            int Find(string name) => files.FindIndex(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
            var shapes = Enumerable.Range(0, files.Count).Where(i => Room.IsMatch(files[i].Name) && Ext(files[i].Name) == ".ynj").ToList();
            int block = Find("LndBlock.rel"), list = Find("nbl_scene_filelist.rel");
            if (shapes.Count < 2 || block < 0 || list < 0) return null;
            if (files.Any(f => Room.IsMatch(f.Name) && (Ext(f.Name) == ".ynm" || Ext(f.Name) == ".yna"))) { note = "a room has its own motion"; return null; }
            if (Find(Joined + ".ynj") >= 0) return null;
            if (shapes.Any(i => !files[i].BigEndian)) { note = "a room's shape wasn't converted"; return null; }
            var stems = shapes.Select(i => Stem(files[i].Name)).ToList();
            var texIdx = stems.Select(s => Find(s + ".ynt")).ToList();
            var motIdx = stems.Select(s => Find(s + ".ynv")).ToList();
            if (texIdx.Any(i => i < 0 || !files[i].BigEndian)) { note = "a room has no converted texture list"; return null; }
            if (motIdx.Any(i => i >= 0 && !files[i].BigEndian)) { note = "a room's material motion wasn't converted"; return null; }
            if (!files[block].BigEndian || !files[list].BigEndian) { note = "the map's tables weren't converted"; return null; }
            try
            {
                // textures: each name once, in the order the rooms first use them
                var names = new List<string>();
                var entryOf = new Dictionary<string, uint[]>();
                var remap = new List<int[]>();
                foreach (int t in texIdx)
                {
                    var d = files[t].Bytes;
                    int root = (int)U(d, 8), n = (int)U(d, root), at = (int)U(d, root + 4);
                    var map = new int[n];
                    for (int k = 0; k < n; k++)
                    {
                        int e = at + 20 * k, pn = (int)U(d, e + 4);
                        int z = pn; while (z < d.Length && d[z] != 0) z++;
                        string s = Encoding.ASCII.GetString(d, pn, z - pn);
                        int have = names.FindIndex(x => string.Equals(x, s, StringComparison.OrdinalIgnoreCase));
                        if (have < 0) { have = names.Count; names.Add(s); entryOf[s] = new[] { U(d, e), U(d, e + 8), U(d, e + 12), U(d, e + 16) }; }
                        map[k] = have;
                    }
                    remap.Add(map);
                }
                var shapeBytes = Models.JoinShapes(shapes.Select(i => files[i].Bytes).ToList(), remap, out var shapePtrs, out var matStart, out int verts);
                var texBytes = Models.TextureList(names, names.Select(s => entryOf[s]).ToList(), out var texPtrs);
                byte[] motBytes = null; List<KeyValuePair<int, int>> motPtrs = null;
                if (motIdx.Any(i => i >= 0))
                    motBytes = JoinMotions(Enumerable.Range(0, shapes.Count).Where(r => motIdx[r] >= 0).Select(r => (files[motIdx[r]].Bytes, matStart[r])).ToList(), out motPtrs);

                // the scene list and LndBlock name the rooms by their place in the list's groups: work out the old and new places
                var listFile = files[list];
                var ptr = listFile.Ptrs.ToDictionary(p => p.Key, p => p.Value);
                string Str(int at) { var d = listFile.Bytes; int z = at; while (z < d.Length && d[z] != 0) z++; return Encoding.ASCII.GetString(d, at, z - at); }
                var groups = new List<(int Head, string Ext, List<string> Old, List<string> New)>();
                foreach (var p in listFile.Ptrs.OrderBy(x => x.Key))
                {
                    int head = p.Key - 4, n = head >= 0 ? (int)U(listFile.Bytes, head) : 0;
                    if (n < 1 || n > 4096 || !Enumerable.Range(0, n).All(k => ptr.ContainsKey(p.Value + 4 * k))) continue;
                    var old = Enumerable.Range(0, n).Select(k => Str(ptr[p.Value + 4 * k])).ToList();
                    if (groups.Any(g => g.Head == head)) continue;
                    string ext = old.Count > 0 && old[0].Contains('.') ? Ext(old[0]) : "";
                    var nw = new List<string>();
                    foreach (var s in old)
                    {
                        if (Room.IsMatch(s) && stems.Contains(Stem(s), StringComparer.OrdinalIgnoreCase))
                        {
                            string j = Joined + Ext(s);
                            if (Ext(s) == ".ynv" && motBytes == null) continue;
                            if (!nw.Contains(j)) nw.Add(j);
                        }
                        else nw.Add(s);
                    }
                    groups.Add((head, ext, old, nw));
                }
                var ynj = groups.FirstOrDefault(g => g.Old.Any(s => Ext(s) == ".ynj"));
                var ynv = groups.FirstOrDefault(g => g.Old.Any(s => Ext(s) == ".ynv"));
                if (ynj.Old == null) { note = "the scene list has no shapes"; return null; }
                int NewPlace(List<string> oldList, List<string> newList, int old)
                {
                    if (oldList == null || old == 0xFFFF || old < 0 || old >= oldList.Count) return 0xFFFF;
                    string s = oldList[old];
                    if (Room.IsMatch(s) && stems.Contains(Stem(s), StringComparer.OrdinalIgnoreCase)) s = Joined + Ext(s);
                    int at = newList.IndexOf(s);
                    return at < 0 ? 0xFFFF : at;
                }

                // LndBlock: lists {count, entries of 0x30}; +0x10 id and +0x14 the shape's place, +0x1A its material motion's place
                var blk = (byte[])files[block].Bytes.Clone();
                int broot = (int)U(blk, 8);
                bool joinedRoom = false;
                foreach (int lp in new[] { (int)U(blk, broot), (int)U(blk, broot + 4) })
                {
                    if (lp <= 0) continue;
                    int n = (int)U(blk, lp), at = (int)U(blk, lp + 4), kept = 0;
                    var rows = new List<byte[]>();
                    for (int i = 0; i < n; i++)
                    {
                        var e = new byte[0x30];
                        Array.Copy(blk, at + 0x30 * i, e, 0, 0x30);
                        int shape = Bin.Be16(e, 0x14);
                        bool room = shape < ynj.Old.Count && Room.IsMatch(ynj.Old[shape]) && stems.Contains(Stem(ynj.Old[shape]), StringComparer.OrdinalIgnoreCase);
                        if (room && joinedRoom) continue;
                        if (room) joinedRoom = true;
                        int ns = NewPlace(ynj.Old, ynj.New, shape);
                        if (ns == 0xFFFF) throw new Exception("LndBlock names a shape the scene list hasn't");
                        if (U(e, 0x10) == (uint)shape) Set(e, 0x10, (uint)ns);
                        Set16(e, 0x14, (ushort)ns);
                        if (room) Set16(e, 0x1A, (ushort)NewPlace(ynv.Old, ynv.New, motIdx.Any(i => i >= 0) ? ynv.Old?.FindIndex(s => Room.IsMatch(s)) ?? -1 : -1));
                        else Set16(e, 0x1A, (ushort)NewPlace(ynv.Old, ynv.New, Bin.Be16(e, 0x1A)));
                        rows.Add(e);
                    }
                    for (int i = 0; i < rows.Count; i++) Array.Copy(rows[i], 0, blk, at + 0x30 * i, 0x30);
                    for (int i = rows.Count; i < n; i++) Array.Clear(blk, at + 0x30 * i, 0x30);
                    Set(blk, lp, (uint)rows.Count);
                    kept += rows.Count;
                }
                if (!joinedRoom) { note = "LndBlock has no room"; return null; }

                // the scene list: each group's names again (the first room's name becomes 0000's), the slots after them left as they were
                var lst = (byte[])listFile.Bytes.Clone();
                var firstOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);   // 0000.ext -> the string renamed to it
                foreach (var g in groups)
                {
                    int slots = (int)U(lst, g.Head + 4);
                    var at = new List<int>();
                    foreach (var s in g.New)
                    {
                        int src;
                        if (s.StartsWith(Joined + ".", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!firstOf.TryGetValue(s, out src))
                            {
                                int k = g.Old.FindIndex(o => Room.IsMatch(o) && string.Equals(Ext(o), Ext(s), StringComparison.OrdinalIgnoreCase) && stems.Contains(Stem(o), StringComparer.OrdinalIgnoreCase));
                                src = ptr[slots + 4 * k];
                                Encoding.ASCII.GetBytes(Joined).CopyTo(lst, src);
                                firstOf[s] = src;
                            }
                        }
                        else src = ptr[slots + 4 * g.Old.IndexOf(s)];
                        at.Add(src);
                    }
                    for (int k = 0; k < at.Count; k++) { Set(lst, slots + 4 * k, (uint)at[k]); ptr[slots + 4 * k] = at[k]; }
                    Set(lst, g.Head, (uint)at.Count);
                }

                // the files: the first room's become 0000's; the others are left out
                int first = shapes[0];
                files[first].Name = Joined + ".ynj"; files[first].Bytes = shapeBytes; files[first].Ptrs = shapePtrs;
                files[texIdx[0]].Name = Joined + ".ynt"; files[texIdx[0]].Bytes = texBytes; files[texIdx[0]].Ptrs = texPtrs;
                var drop = new List<int>();
                drop.AddRange(shapes.Skip(1)); drop.AddRange(texIdx.Skip(1));
                if (motBytes != null)
                {
                    int keep = motIdx.First(i => i >= 0);
                    files[keep].Name = Joined + ".ynv"; files[keep].Bytes = motBytes; files[keep].Ptrs = motPtrs;
                    drop.AddRange(motIdx.Where(i => i >= 0 && i != keep));
                }
                files[block].Bytes = blk;
                files[list].Bytes = lst; files[list].Ptrs = ptr.Select(p => new KeyValuePair<int, int>(p.Key, p.Value)).ToList();
                note = shapes.Count + " rooms joined (" + verts + " vertices, " + names.Count + " textures)";
                return drop;
            }
            catch (Exception x) { note = "rooms not joined: " + x.Message; return null; }
        }

        /// <summary>Material motions (NYMA, Anim.Convert's) of several rooms as one: every track, its material moved on by its room's first material;
        /// the motion runs from the earliest start to the latest end. Each part: root {type, start, end, nTrack, pTrack, rate, ...}; track (0x28)
        /// {type, interpolation, material (16-bit) and layer (16-bit), start, end, key start, key end, nKey, key size, pKey}.</summary>
        static byte[] JoinMotions(List<(byte[] Bytes, int MatStart)> parts, out List<KeyValuePair<int, int>> ptrs)
        {
            var o = new List<byte>(new byte[16]);
            ptrs = new List<KeyValuePair<int, int>>();
            void Align() { while (o.Count % 16 != 0) o.Add(0); }
            var tracks = new List<byte[]>();
            var keyAt = new List<int>();
            float start = float.MaxValue, end = float.MinValue;
            byte[] rootOf = null;
            foreach (var (d, ms) in parts)
            {
                int root = (int)U(d, 8), n = (int)U(d, root + 12), pt = (int)U(d, root + 16);
                rootOf = rootOf ?? d.Skip(root).Take(Math.Min(0x20, d.Length - root)).ToArray();
                start = Math.Min(start, Bin.BeF(d, root + 4)); end = Math.Max(end, Bin.BeF(d, root + 8));
                for (int k = 0; k < n; k++)
                {
                    var t = new byte[0x28];
                    Array.Copy(d, pt + 0x28 * k, t, 0, 0x28);
                    Set16(t, 8, (ushort)(Bin.Be16(t, 8) + ms));
                    int nKey = (int)U(t, 28), size = (int)U(t, 32), keys = (int)U(t, 36);
                    Align();
                    keyAt.Add(nKey > 0 ? o.Count : -1);
                    if (nKey > 0) for (int b = 0; b < nKey * size; b++) o.Add(d[keys + b]);
                    tracks.Add(t);
                }
            }
            Align();
            int trackAt = o.Count;
            for (int k = 0; k < tracks.Count; k++)
            {
                if (keyAt[k] >= 0) { Set(tracks[k], 36, (uint)keyAt[k]); ptrs.Add(new KeyValuePair<int, int>(o.Count + 36, keyAt[k])); }
                o.AddRange(tracks[k]);
            }
            Align();
            int rootAt = o.Count;
            var r = new byte[Math.Max(0x20, rootOf.Length)];
            Array.Copy(rootOf, r, rootOf.Length);
            byte[] F(float f) { var b = BitConverter.GetBytes(f); Array.Reverse(b); return b; }
            F(start).CopyTo(r, 4); F(end).CopyTo(r, 8);
            Set(r, 12, (uint)tracks.Count); Set(r, 16, (uint)trackAt);
            ptrs.Add(new KeyValuePair<int, int>(rootAt + 16, trackAt));
            o.AddRange(r);
            Align();
            var outB = o.ToArray();
            Encoding.ASCII.GetBytes("NYMA").CopyTo(outB, 0);
            BitConverter.GetBytes((uint)(outB.Length - 8)).CopyTo(outB, 4);        // the size little-endian, as Anim.Convert keeps it
            Set(outB, 8, (uint)rootAt);
            return outB;
        }
    }
}
