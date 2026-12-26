using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NpcViewer
{
    /// <summary>
    /// Models made before 0.6.431 (Models.cs) have index list records of six words; the game's have eight, and it writes into the sixth and seventh while loading
    /// (825C6954), so it changed whatever lay behind ours: a point list's kind (then the model is not drawn at all), strip lengths, bones. This makes the records whole in
    /// the finished packs: zeros go in behind each, 0x20 at a time for a file, so everything keeps its alignment, and every pointer past them moves on. Nothing else
    /// changes. Asked again it changes nothing (added 2026-12-25; the same in Python: tools/model_check.py --fix).
    /// usage: "DLC Importer.exe" &lt;source&gt; "&lt;game content folder&gt;" --records [--dry] [--folder "&lt;a folder of .nbl files&gt;"] [--keep "&lt;folder for the old maps&gt;"]
    /// </summary>
    static partial class Roll
    {
        public static Dictionary<string, object> FixRecords(IEnumerable<string> folders, string keep, bool dry)
        {
            int looked = 0, models = 0, records = 0; var maps = new List<string>(); var failed = new List<string>();
            foreach (var path in folders.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "xf_sn_*.nbl")).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                looked++;
                try
                {
                    var d = File.ReadAllBytes(path);
                    if (d.Length < 0x40 || d[0] != 'N' || d[1] != 'M' || d[2] != 'L' || d[3] != 'B') continue;
                    var m = Read(d, 0, 0);
                    var put = new List<KeyValuePair<int, int>>();       // where in the body, how many zeros
                    var grown = new HashSet<int>();
                    for (int i = 0; i < m.Entries.Count; i++)
                    {
                        if (!m.Entries[i].Text.EndsWith(".ynj", StringComparison.OrdinalIgnoreCase)) continue;
                        var bad = ShortRecords(m, m.Entries[i]);
                        if (bad.Count == 0) continue;
                        grown.Add(i); records += bad.Count;
                        for (int k = 0; k < bad.Count; k++) put.Add(new KeyValuePair<int, int>(bad[k] + 0x18, k == bad.Count - 1 && bad.Count % 2 == 1 ? 0x20 : 0x10));
                    }
                    if (put.Count == 0) continue;
                    models += grown.Count; maps.Add(Path.GetFileName(path));
                    var n = Longer(m, put, grown);
                    uint key = Be(d, 0x1C); var tex = new[] { Be(d, 0x20), Be(d, 0x24), Be(d, 0x28), Be(d, 0x2C) };
                    var head = Be(d, 20) != 0 ? WriteKeyed(n, tex, key) : key == 0 ? Write(n, tex) : WriteLocked(n, tex, key);
                    var o = head.Concat(d.Skip(m.End)).ToArray();

                    var b = Read(o, 0, 0);      // read back: whole records, and with the zeros out again the very pack from before
                    if (b.End != head.Length || !b.Body.SequenceEqual(n.Body) || !b.Ptrs.SequenceEqual(n.Ptrs) || b.Entries.Count != m.Entries.Count) throw new Exception("read back wrong");
                    foreach (var e in b.Entries.Where(e => e.Text.EndsWith(".ynj", StringComparison.OrdinalIgnoreCase))) if (ShortRecords(b, e).Count != 0) throw new Exception("still short: " + e.Text);
                    Same(m, b, put, grown);
                    if (dry) continue;
                    if (keep != null)
                    {
                        string k = Path.Combine(keep, Path.GetFileName(Path.GetDirectoryName(path)), Path.GetFileName(path));
                        Directory.CreateDirectory(Path.GetDirectoryName(k));
                        if (!File.Exists(k)) File.Copy(path, k);
                    }
                    File.WriteAllBytes(path + ".new", o);
                    File.Delete(path); File.Move(path + ".new", path);
                }
                catch (Exception x) { failed.Add(Path.GetFileName(path) + ": " + x.Message); }
            }
            return new Dictionary<string, object> { ["maps looked at"] = looked, [dry ? "maps to repair" : "maps repaired"] = maps.Count, ["models"] = models, ["records"] = records, ["maps"] = maps, ["failed"] = failed };
        }

        /// <summary>A pack with a key but not compressed, as many converted maps are: Write's, then its entries and its body in Blowfish.</summary>
        static byte[] WriteLocked(Part p, uint[] texNumbers, uint key)
        {
            var o = Write(p, texNumbers); var bf = new Blowfish(key, false); int hdr = 0x30 + 0x60 * p.Entries.Count;
            Be(o, 0x1C, key);
            for (int i = 0; i < p.Entries.Count; i++) { var mid = new byte[0x30]; Array.Copy(o, 0x40 + 0x60 * i, mid, 0, 0x30); bf.Encrypt(mid, 0x30); mid.CopyTo(o, 0x40 + 0x60 * i); }
            var body = (byte[])p.Body.Clone(); bf.Encrypt(body, body.Length & ~7); body.CopyTo(o, Up(hdr, 0x800));
            return o;
        }

        /// <summary>The places (in the pack's body) of a model's index list records with something else inside their 0x20 bytes, or the file's end; each once, in order.</summary>
        static List<int> ShortRecords(Part m, Entry e)
        {
            var b = m.Body; int pos = (int)e.Nums[0], end = pos + (int)e.Nums[1]; var none = new List<int>();
            if (e.Nums[1] < 0x60 || b[pos] != 'N' || b[pos + 1] != 'Y' || b[pos + 2] != 'O' || b[pos + 3] != 'B') return none;
            var to = new SortedSet<int> { end };
            for (int k = (int)e.Nums[2] / 4; k < (int)(e.Nums[2] + e.Nums[3]) / 4; k++) to.Add((int)Be(b, (int)m.Ptrs[k]));
            int In(int o) => o >= pos && o + 4 <= end ? (int)Be(b, o) : throw new Exception("a pointer out of " + e.Text);
            int root = pos + In(pos + 8), n = In(root + 32), list = In(root + 36); var bad = new SortedSet<int>();
            for (int k = 0; k < n; k++)
            {
                int r = In(list + 8 * k + 4), next = to.GetViewBetween(r + 1, int.MaxValue).FirstOrDefault();
                if (next == 0 || next >= r + 0x20) continue;
                if (next < r + 0x18 || In(r + 0x14) != 0) throw new Exception("a record of another kind in " + e.Text);
                bad.Add(r);
            }
            return bad.ToList();
        }

        /// <summary>The pack with zeros put in: positions, sizes, pointers and their list moved on.</summary>
        static Part Longer(Part m, List<KeyValuePair<int, int>> put, HashSet<int> grown)
        {
            put = put.OrderBy(p => p.Key).ToList();
            var at = put.Select(p => p.Key).ToArray(); var sum = new int[at.Length + 1];
            for (int i = 0; i < at.Length; i++) sum[i + 1] = sum[i] + put[i].Value;
            int New(int o) { int k = Array.BinarySearch(at, o); return o + sum[k >= 0 ? k + 1 : ~k]; }       // what lies at or behind a place moves on
            var n = new Part { Tex = m.Tex, Head = m.Head, Body = new byte[m.Body.Length + sum[at.Length]] };
            for (int i = 0, from = 0; i <= at.Length; i++) { int to = i < at.Length ? at[i] : m.Body.Length; Array.Copy(m.Body, from, n.Body, from + sum[i], to - from); from = to; }
            foreach (uint p in m.Ptrs) { int q = New((int)p); n.Ptrs.Add((uint)q); Be(n.Body, q, (uint)New((int)Be(m.Body, (int)p))); }
            for (int i = 0; i < m.Entries.Count; i++)
            {
                var e = m.Entries[i]; int pos = (int)e.Nums[0], size = (int)e.Nums[1], more = put.Where(p => p.Key > pos && p.Key <= pos + size && grown.Contains(i)).Sum(p => p.Value);
                var f = new Entry { Lead = e.Lead, Name = e.Name, Sub = (byte[])e.Sub.Clone(), Nums = new[] { (uint)New(pos), (uint)(size + more), e.Nums[2], e.Nums[3] } };
                n.Entries.Add(f);
                if (!grown.Contains(i)) continue;
                int o = (int)f.Nums[0];
                Be(n.Body, o + 8, (uint)(New(pos + (int)Be(m.Body, pos + 8)) - o));                 // the root: from the file's start, not in the pointer list
                if (Be(m.Body, pos + 4) == size - 8) Be(n.Body, o + 4, (uint)(size + more - 8));
                else if (BitConverter.ToUInt32(m.Body, pos + 4) == size - 8) BitConverter.GetBytes(size + more - 8).CopyTo(n.Body, o + 4);
                else throw new Exception("the size in the head of " + e.Text);
                if (f.Sub.Length >= 0x18 && f.Sub[0] == 'N' && Be(f.Sub, 0x10) == size) { Be(f.Sub, 0x10, (uint)(size + more)); if (Be(f.Sub, 0x14) == size + 0x20) Be(f.Sub, 0x14, (uint)(size + more + 0x20)); }
            }
            return n;
        }

        /// <summary>Stops unless b is m with zeros put in: every byte that isn't a pointer or a size is the same, and every pointer leads to the same thing.</summary>
        static void Same(Part m, Part b, List<KeyValuePair<int, int>> put, HashSet<int> grown)
        {
            put = put.OrderBy(p => p.Key).ToList();
            var back = new int[b.Body.Length]; int o = 0, q = 0, total = 0;                 // a place in b -> the place in m, -1 a zero put in
            foreach (var p in put) { while (q < p.Key) back[o++] = q++; for (int k = 0; k < p.Value; k++) { if (b.Body[o] != 0) throw new Exception("not a zero"); back[o++] = -1; } total += p.Value; }
            while (q < m.Body.Length) back[o++] = q++;
            if (o != b.Body.Length || b.Body.Length != m.Body.Length + total || b.Ptrs.Count != m.Ptrs.Count) throw new Exception("lengths");
            var skip = new HashSet<int>();
            for (int i = 0; i < m.Ptrs.Count; i++)
            {
                int to = (int)Be(b.Body, (int)b.Ptrs[i]), was = (int)Be(m.Body, (int)m.Ptrs[i]);
                if (back[(int)b.Ptrs[i]] != (int)m.Ptrs[i] || (to < back.Length ? back[to] != was : was != m.Body.Length)) throw new Exception("a pointer leads elsewhere");
                for (int k = 0; k < 4; k++) skip.Add((int)b.Ptrs[i] + k);
            }
            for (int i = 0; i < m.Entries.Count; i++)
            {
                var x = m.Entries[i]; var y = b.Entries[i];
                if (x.Text != y.Text || back[(int)y.Nums[0]] != (int)x.Nums[0] || x.Nums[2] != y.Nums[2] || x.Nums[3] != y.Nums[3] || !grown.Contains(i) && x.Nums[1] != y.Nums[1] || y.Nums[1] % 4 != x.Nums[1] % 4) throw new Exception("the entry of " + x.Text);
                if (!grown.Contains(i)) continue;
                for (int k = 4; k < 12; k++) skip.Add((int)y.Nums[0] + k);
                if (back[(int)y.Nums[0] + (int)Be(b.Body, (int)y.Nums[0] + 8)] != (int)x.Nums[0] + (int)Be(m.Body, (int)x.Nums[0] + 8)) throw new Exception("the root of " + x.Text);
            }
            for (int i = 0; i < back.Length; i++) if (back[i] >= 0 && b.Body[i] != m.Body[back[i]] && !skip.Contains(i)) throw new Exception("a byte differs");
        }
    }
}
