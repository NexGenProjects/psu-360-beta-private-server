using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NpcViewer
{
    /// <summary>
    /// Maps made before 0.6.431 hold particle files still in the PSP's byte order (Particles.cs). This turns them in the finished packs, in place: the same names,
    /// places and lengths, only these files' bytes; everything else of the map, its pictures too, stays as it is (added 2026-12-25). Asked again it changes nothing.
    /// usage: "DLC Importer.exe" &lt;source&gt; "&lt;game content folder&gt;" --effects [--dry] [--folder "&lt;a folder of .nbl files&gt;"] [--keep "&lt;folder for the old maps&gt;"]
    /// </summary>
    static partial class Roll
    {
        public static Dictionary<string, object> FixEffects(IEnumerable<string> folders, string keep, bool dry)
        {
            int looked = 0, files = 0; var maps = new List<string>(); var failed = new List<string>();
            foreach (var path in folders.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "xf_sn_*.nbl")).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                looked++;
                try
                {
                    var d = File.ReadAllBytes(path);
                    if (d.Length < 0x40 || d[0] != 'N' || d[1] != 'M' || d[2] != 'L' || d[3] != 'B') continue;
                    var m = Read(d, 0, 0);
                    var todo = new List<int>();
                    for (int i = 0; i < m.Entries.Count; i++)
                    {
                        var e = m.Entries[i];
                        if (e.Text.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) && e.Nums[1] >= 0x20 && Particles.IsPsp(Cut(m.Body, e))) todo.Add(i);
                    }
                    if (todo.Count == 0) continue;
                    var body = (byte[])m.Body.Clone();
                    foreach (int i in todo) Particles.Convert(Cut(m.Body, m.Entries[i])).CopyTo(body, m.Entries[i].Nums[0]);
                    m.Body = body;
                    uint key = Be(d, 0x1C); var tex = new[] { Be(d, 0x20), Be(d, 0x24), Be(d, 0x28), Be(d, 0x2C) };
                    var head = Be(d, 20) != 0 ? WriteKeyed(m, tex, key) : key == 0 ? Write(m, tex) : WriteLocked(m, tex, key);
                    var o = head.Concat(d.Skip(m.End)).ToArray();

                    var b = Read(o, 0, 0);      // read back: the same but for those files, and none of them left
                    if (b.End != head.Length || !b.Body.SequenceEqual(body) || !b.Ptrs.SequenceEqual(m.Ptrs) || b.Entries.Count != m.Entries.Count) throw new Exception("read back wrong");
                    for (int i = 0; i < b.Entries.Count; i++)
                        if (b.Entries[i].Text != m.Entries[i].Text || !b.Entries[i].Nums.SequenceEqual(m.Entries[i].Nums) || !b.Entries[i].Sub.SequenceEqual(m.Entries[i].Sub)) throw new Exception("read back wrong: " + m.Entries[i].Text);
                    files += todo.Count; maps.Add(Path.GetFileName(path));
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
            return new Dictionary<string, object> { ["maps looked at"] = looked, [dry ? "maps to repair" : "maps repaired"] = maps.Count, ["effects"] = files, ["maps"] = maps, ["failed"] = failed };
        }

        static byte[] Cut(byte[] body, Entry e) { var b = new byte[e.Nums[1]]; Array.Copy(body, e.Nums[0], b, 0, b.Length); return b; }
    }
}
