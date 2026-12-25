using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// Object rows of one map put into another's obj_param.ynr (sheets/dlc_import.json map_merges "rows", added 2026-12-25). The game takes an object's
    /// settings (hit bodies, states, the changes between them, its model's name) from the obj_param.ynr of the map it is in (822235E8 -> 82222700); a map
    /// without a row gives an object nothing to press. The Ambition of the Illuminus rooms xf_sn_cm03xx / cm04xx hold one row (5050, a door), while the
    /// room's way out, an invisible teleport cube, takes row 0x5E6 (game patch cube-trigger-settings), which every lobby map and the beta's rooms have.
    ///
    /// obj_param.ynr: root {count, list} (its place at +8 of the file); list = count x {row number, entry}; an entry is five pointers (model and motions,
    /// states, state changes, more, hit bodies); a row's blocks lie in one piece just before its entry, its names at the file's start. A row is cut out
    /// whole with every pointer it has, checked to lead only into itself or to a name, and written behind the old rows; the file then gets a new list and
    /// root and goes to the end of the map's body with its pointers in the pointer table (as MapMerge adds files). The old rows stay as they are.
    /// </summary>
    static partial class Roll
    {
        const int RowEntry = 0x14;

        /// <summary>obj_param.ynr alone: its bytes and its pointer words' places, both counted from the file's start (null pointers stay 0).</summary>
        static (byte[] Data, List<int> Ptrs) AloneFile(Part m, Entry e)
        {
            var data = Slice(m.Body, e);
            int pos = (int)e.Nums[0], first = (int)e.Nums[2] / 4, count = (int)e.Nums[3] / 4;
            var ptrs = new List<int>();
            for (int i = first; i < first + count; i++)
            {
                int at = (int)m.Ptrs[i] - pos;
                if (at < 0 || at + 4 > data.Length) throw new Exception(e.Text + ": a pointer outside its file");
                uint v = Be(data, at);
                if (v != 0) Be(data, at, v - (uint)pos);
                ptrs.Add(at);
            }
            return (data, ptrs);
        }

        static List<(uint Row, int Entry)> RowList(byte[] f)
        {
            int root = (int)Be(f, 8), n = (int)Be(f, root), list = (int)Be(f, root + 4);
            return Enumerable.Range(0, n).Select(i => (Be(f, list + 8 * i), (int)Be(f, list + 8 * i + 4))).ToList();
        }

        /// <summary>Adds these rows of the pack's obj_param.ynr to the map's; a row the map has already stays the map's. Returns how many were added.</summary>
        static int AddRows(Part m, Part from, IList<uint> rows)
        {
            const string Name = "obj_param.ynr";
            var e = m.Entries.FirstOrDefault(x => x.Text == Name) ?? throw new Exception("the map has no " + Name);
            var pe = from.Entries.FirstOrDefault(x => x.Text == Name) ?? throw new Exception("the pack has no " + Name);
            var (old, oldPtrs) = AloneFile(m, e);
            var (src, srcPtrs) = AloneFile(from, pe);
            var have = RowList(old);
            var all = RowList(src);
            var list = have.ToList();
            var b = new List<byte>(old);
            var ptrs = new List<int>(oldPtrs);
            void Word(int at, uint v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }
            void Align(int a) { while (b.Count % a != 0) b.Add(0); }
            int added = 0;
            foreach (uint row in rows)
            {
                if (have.Any(x => x.Row == row)) continue;
                int entry = all.FirstOrDefault(x => x.Row == row).Entry;
                if (entry == 0) throw new Exception("the pack has no object row " + row);
                int end = entry + RowEntry, start = all.Where(x => x.Entry < entry).Select(x => x.Entry + RowEntry).DefaultIfEmpty(-1).Max();
                if (start < 0) throw new Exception("object row " + row + " is the pack's first: its start isn't marked");
                foreach (int at in srcPtrs.Where(p => p < start || p >= end))      // nothing but the list may lead into the piece
                {
                    int v = (int)Be(src, at);
                    if (v >= start && v < end && v != entry) throw new Exception("object row " + row + ": something outside it points into it at " + at.ToString("X"));
                }
                // its names first, then the piece
                var mine = srcPtrs.Where(p => p >= start && p < end).OrderBy(p => p).ToList();
                var names = new Dictionary<int, int>();
                foreach (int v in mine.Select(p => (int)Be(src, p)).Where(v => v != 0 && (v < start || v >= end)).Distinct())
                {
                    int z = Array.IndexOf(src, (byte)0, v);
                    if (z < 0 || z - v > 64 || src.Skip(v).Take(z - v).Any(c => c < 32 || c > 126)) throw new Exception("object row " + row + ": a pointer leaves it to " + v.ToString("X") + ", which is no name");
                    Align(4);
                    names[v] = b.Count;
                    b.AddRange(src.Skip(v).Take(z - v + 1));
                }
                Align(0x10);
                while (b.Count % 0x10 != start % 0x10) b.Add(0);
                int here = b.Count;
                b.AddRange(src.Skip(start).Take(end - start));
                foreach (int p in mine)
                {
                    int v = (int)Be(src, p);
                    Word(here + p - start, v == 0 ? 0u : (uint)(v >= start && v < end ? here + v - start : names[v]));
                    ptrs.Add(here + p - start);
                }
                list.Add((row, here + entry - start));
                added++;
            }
            if (added == 0) return 0;
            Align(8);
            int toc = b.Count;
            foreach (var x in list) { b.AddRange(new byte[8]); Word(b.Count - 8, x.Row); Word(b.Count - 4, (uint)x.Entry); ptrs.Add(b.Count - 4); }
            int root = b.Count;
            b.AddRange(new byte[8]); Word(root, (uint)list.Count); Word(root + 4, (uint)toc); ptrs.Add(root + 4);
            Align(0x10);
            Word(8, (uint)root);
            uint size = (uint)(b.Count - 8);                        // +4: the file's size without its first 8 bytes, little-endian, as in Sega's own
            for (int i = 0; i < 4; i++) b[4 + i] = (byte)(size >> (8 * i));

            // at the body's end, with its pointers (the old copy's bytes and pointers stay where they are, unused)
            var body = new MemoryStream(); body.Write(m.Body, 0, m.Body.Length);
            while (body.Length % 0x20 != 0) body.WriteByte(0);
            int pos = (int)body.Length, ptrStart = m.Ptrs.Count * 4;
            var bytes = b.ToArray();
            foreach (int at in ptrs)
            {
                uint v = Be(bytes, at);
                if (v != 0) Be(bytes, at, v + (uint)pos);
                m.Ptrs.Add((uint)(pos + at));
            }
            body.Write(bytes, 0, bytes.Length);
            while (body.Length % 0x20 != 0) body.WriteByte(0);
            m.Body = body.ToArray();
            e.Nums = new[] { (uint)pos, (uint)bytes.Length, (uint)ptrStart, (uint)(ptrs.Count * 4) };
            if (Encoding.ASCII.GetString(e.Sub, 0, 4) == "NYIF")
            {
                Be(e.Sub, 16, (uint)bytes.Length); Be(e.Sub, 20, (uint)bytes.Length + 0x20); Be(e.Sub, 24, (uint)Up(ptrs.Count * 4 + 0x10, 0x10));
            }
            return added;
        }

        /// <summary>The rows read back from the finished map: every one asked for is there once, and its pointers stay inside the file.</summary>
        static void CheckRows(byte[] map, IList<uint> rows)
        {
            var m = Read(map, 0, 0);
            var (f, ptrs) = AloneFile(m, m.Entries.First(x => x.Text == "obj_param.ynr"));
            foreach (int at in ptrs) { uint v = Be(f, at); if (v >= f.Length) throw new Exception("read back: an object row's pointer at " + at.ToString("X") + " leaves the file"); }
            var list = RowList(f);
            foreach (uint r in rows) if (list.Count(x => x.Row == r) != 1) throw new Exception("read back: object row " + r + " is there " + list.Count(x => x.Row == r) + " times");
        }

        /// <summary>
        /// Takes away the maps the merges with "rows" wrote (--map-merges --undo): only such targets, which are copies under numbers of their own, and only a
        /// file that holds what its base holds. The map it was made from is never touched.
        /// </summary>
        public static Dictionary<string, object> UndoMerges(string game, object[] rows, string only, bool dry)
        {
            var said = new Dictionary<string, object>();
            string data = Path.Combine(game, "DATA");
            foreach (Dictionary<string, object> r in rows ?? new object[0])
            {
                string id = (string)r["id"];
                if (!r.ContainsKey("rows") || only != null && id != only) continue;
                string target = Path.Combine(data, ((string)r["target"]).Replace('/', Path.DirectorySeparatorChar));
                try
                {
                    if (!File.Exists(target)) { said[id] = "no " + r["target"]; continue; }
                    string basePath = Path.Combine(data, ((string)r["base"]).Replace('/', Path.DirectorySeparatorChar));
                    if (!OwnCopy(target, basePath)) { said[id] = r["target"] + " isn't a copy of " + r["base"] + ": left alone"; continue; }
                    if (!dry) { File.Delete(target); if (File.Exists(target + ".from")) File.Delete(target + ".from"); }
                    said[id] = (dry ? "would delete " : "deleted ") + r["target"];
                }
                catch (Exception x) { said[id] = "not deleted: " + x.Message; }
            }
            return said;
        }

        /// <summary>Whether a file is a copy this made of a map: the same scene files inside (their names carry the base's own number).</summary>
        static bool OwnCopy(string target, string basePath)
        {
            string scene = "sn_xxx_" + Path.GetFileNameWithoutExtension(basePath).Substring(6, 6) + ".ynj";
            return Read(File.ReadAllBytes(target), 0, 0).Entries.Any(x => x.Text == scene);
        }
    }
}
