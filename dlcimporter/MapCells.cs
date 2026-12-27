using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace NpcViewer
{
    static partial class Roll
    {
        /// <summary>A PSP map by its number (Portable's from 7001, Portable 2 Infinity's from 8001): Sega's own maps, and those made here from others, are never touched.</summary>
        static bool PspMap(string path) { var x = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(path), @"^xf_sn_[a-z]{2}([78]\d{3})_\d{2}\.nbl$"); return x.Success; }

        /// <summary>The names of the maps the PSP imports put in (their maps.json); empty when there is none.</summary>
        static HashSet<string> OurMaps(string data) => new HashSet<string>(new[] { "DLC-PSP", "DLC-PSPI" }.Where(s => File.Exists(Path.Combine(data, s, "maps.json"))).SelectMany(s => PspMaps.InstalledMaps(data, s).Values).Select(m => m.Name + ".nbl"), StringComparer.OrdinalIgnoreCase);

        /// <summary>--check: how the maps of a list stand, nothing is written.</summary>
        public static Dictionary<string, object> CheckCells(IEnumerable<string> folders, string list)
        {
            var known = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, Dictionary<string, object>>>(File.ReadAllText(list)); int before = 0, after = 0; var other = new List<string>(); var gone = new List<string>();
            var roots = folders.ToList();
            foreach (var k in known)
            {
                string p = roots.Select(f => Path.GetFileName(f.TrimEnd('\\', '/')) == k.Key.Split('/')[0] ? Path.Combine(f, k.Key.Split('/')[1]) : null).FirstOrDefault(x => x != null && File.Exists(x));
                if (p == null) { gone.Add(k.Key); continue; }
                string h = Hash(File.ReadAllBytes(p)); if (h == (string)k.Value["before"]) before++; else if (h == (string)k.Value["after"]) after++; else other.Add(k.Key);
            }
            return new Dictionary<string, object> { ["maps in the list"] = known.Count, ["still to change"] = before, ["changed already"] = after, ["another file is there"] = other, ["not there"] = gone };
        }

        /// <summary>
        /// The PSP maps' particle files with cells that suit their pictures (Particles.Cells), in the finished packs (added 2026-12-26). Only those four-byte numbers change;
        /// names, places, lengths, pictures and every other file stay. Asked again it changes nothing.
        /// usage: "DLC Importer.exe" &lt;source&gt; "&lt;game content folder&gt;" --cells [--dry | --check] [--undo] [--list "&lt;changes.json&gt;"] [--folder "&lt;a folder of .nbl files&gt;"] [--keep "&lt;folder&gt;"]
        /// --list with --dry writes the list of changes (map, its SHA-256 before and after, every number); without --dry it is what may be changed, and --undo takes exactly those
        /// back; --check says how the maps of a list stand. --keep: the old map is kept there when it would not come back byte for byte.
        /// </summary>
        public static Dictionary<string, object> FixCells(string data, IEnumerable<string> folders, string keep, bool dry, bool undo, string list)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; int looked = 0, cells = 0, files = 0, exact = 0; long bytes = 0;
            var maps = new List<string>(); var failed = new List<string>(); var other = new List<string>(); var made = new Dictionary<string, object>();
            if (!dry && System.Diagnostics.Process.GetProcesses().Any(p => p.ProcessName.StartsWith("xenia", StringComparison.OrdinalIgnoreCase))) throw new Exception("close the game first: it reads these maps");
            var mine = OurMaps(data); var shared = SharedPictures(data); var known = !dry && list != null ? js.Deserialize<Dictionary<string, Dictionary<string, object>>>(File.ReadAllText(list)) : null;
            foreach (var path in folders.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "xf_sn_*.nbl")).Where(p => known != null ? known.ContainsKey(Path.GetFileName(Path.GetDirectoryName(p)) + "/" + Path.GetFileName(p)) : mine.Count > 0 ? mine.Contains(Path.GetFileName(p)) : PspMap(p)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                looked++; string name = Path.GetFileName(Path.GetDirectoryName(path)) + "/" + Path.GetFileName(path);
                try
                {
                    Dictionary<string, object> row = null;
                    if (known != null && !known.TryGetValue(name, out row)) continue;
                    var d = File.ReadAllBytes(path);
                    if (known != null && row != null && !undo && Hash(d) == (string)row["after"] || undo && row != null && Hash(d) == (string)row["before"]) continue;      // done already
                    if (undo && row == null) throw new Exception("--undo needs --list");
                    var change = undo ? ((System.Collections.IEnumerable)row["cells"]).Cast<System.Collections.IEnumerable>().Select(x => x.Cast<object>().ToArray()).Select(x => new object[] { x[0], x[1], x[3], x[2] }).ToList() : row != null && Hash(d) == (string)row["before"] ? ((System.Collections.IEnumerable)row["cells"]).Cast<System.Collections.IEnumerable>().Select(x => x.Cast<object>().ToArray()).ToList() : WrongCells(d, shared);
                    if (change.Count == 0) continue;
                    var o = WithCells(d, change);
                    if (!undo && WrongCells(o, shared).Count != 0) throw new Exception("still wrong");
                    bool back = undo ? Hash(o) == (string)row["before"] : WithCells(o, change.Select(x => new object[] { x[0], x[1], x[3], x[2] }).ToList()).SequenceEqual(d);
                    if (back) exact++; else other.Add(name);
                    cells += change.Count; files += change.Select(x => (string)x[0]).Distinct().Count(); bytes += o.Length; maps.Add(name);
                    made[name] = new Dictionary<string, object> { ["before"] = Hash(d), ["after"] = Hash(o), ["exact"] = back, ["cells"] = change };
                    if (row != null && !undo && Hash(o) != (string)row["after"]) other.Add(name + ": changed since the list was made, only its cells were set");
                    if (dry) continue;
                    if (keep != null && !back) { string k = Path.Combine(keep, name.Replace('/', Path.DirectorySeparatorChar)); Directory.CreateDirectory(Path.GetDirectoryName(k)); if (!File.Exists(k)) File.Copy(path, k); }
                    File.WriteAllBytes(path + ".new", o); File.Delete(path); File.Move(path + ".new", path);
                }
                catch (Exception x) { failed.Add(name + ": " + x.Message); }
            }
            if (dry && list != null) File.WriteAllText(list, js.Serialize(made));
            return new Dictionary<string, object> { ["maps looked at"] = looked, [dry ? "maps to change" : undo ? "maps put back" : "maps changed"] = maps.Count, ["particle files"] = files, ["cells"] = cells, ["come back byte for byte"] = exact,
                ["MB"] = Math.Round(bytes / 1e6, 1), ["maps"] = maps, ["other"] = other, ["failed"] = failed };
        }

        /// <summary>For the importer itself: a map just written gets the right cells at once; anything that can't be right stops it.</summary>
        public static void CellsOf(string data, string path)
        {
            if (!PspMap(path) || !File.Exists(path)) return;
            var d = File.ReadAllBytes(path);
            try { var o = RightCells(data, d); if (!ReferenceEquals(o, d)) File.WriteAllBytes(path, o); } catch (Exception x) { throw new Exception(Path.GetFileName(path) + ": " + x.Message); }
        }

        /// <summary>A map with the cells its pictures need; the very same bytes when nothing is wrong.</summary>
        public static byte[] RightCells(string data, byte[] d)
        {
            var shared = SharedPictures(data); var c = WrongCells(d, shared); if (c.Count == 0) return d;
            var o = WithCells(d, c); if (WrongCells(o, shared).Count != 0) throw new Exception("particle files with cells that don't suit their pictures");
            return o;
        }

        /// <summary>
        /// The maps converted from the PC whose particle files lead out of themselves (Pc.cs PcDat before 2026-12-26), as a list for --cells: every word that has to change, taken
        /// from the PC's own file converted anew. Writes nothing but the list. usage: "DLC Importer.exe" clementine "&lt;game content folder&gt;" --pc-effects --list "&lt;changes.json&gt;"
        /// </summary>
        public static Dictionary<string, object> PcEffects(string data, string input, string dlc, Func<byte[], string, byte[]> again, string list)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; var shared = SharedPictures(data); var made = new Dictionary<string, object>(); var failed = new List<string>(); var files = new List<string>(); int looked = 0;
            var root = (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(Path.Combine(data, dlc, "maps.json")));
            foreach (Dictionary<string, object> row in (object[])root["maps"])
            {
                string name = row["folder"] + "/" + row["name"] + ".nbl", path = Path.Combine(data, (string)row["folder"], row["name"] + ".nbl"); if (!File.Exists(path)) continue;
                looked++;
                try
                {
                    var d = File.ReadAllBytes(path); var m = Read(d, 0, 0); var own = Pictures(d, m); var change = new List<object[]>();
                    foreach (var e in m.Entries.Where(e => e.Text.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) && e.Nums[1] >= 0x20))
                    {
                        var b = Cut(m.Body, e); if (b[0] != 'Y' || b[1] != 'P' || b[2] != 'D' || b[3] != '0') continue;
                        try { Particles.Walk(b); continue; } catch (Exception) { }
                        var n = again(File.ReadAllBytes(Path.Combine(input, (string)row["pc_file"])), e.Text);
                        if (n == null || n.Length != b.Length) throw new Exception(e.Text + ": the PC's file is another one");
                        foreach (var c in Particles.Cells(n, x => own.TryGetValue(x, out var z) || shared.TryGetValue(x, out z) ? z : null)) Be(n, c[0], (uint)c[2]);
                        for (int i = 0; i < b.Length; i += 4) if (Be(b, i) != Be(n, i)) change.Add(new object[] { e.Text, i, (long)Be(b, i), (long)Be(n, i) });
                        files.Add(name + " " + e.Text);
                    }
                    if (change.Count == 0) continue;
                    var o = WithCells(d, change); var after = Read(o, 0, 0);
                    foreach (var e in after.Entries.Where(e => e.Text.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) && e.Nums[1] >= 0x20)) { var b = Cut(after.Body, e); if (b[0] == 'Y') Particles.Walk(b); }
                    bool back = WithCells(o, change.Select(x => new object[] { x[0], x[1], x[3], x[2] }).ToList()).SequenceEqual(d);
                    made[name] = new Dictionary<string, object> { ["before"] = Hash(d), ["after"] = Hash(o), ["exact"] = back, ["cells"] = change };
                }
                catch (Exception x) { failed.Add(name + ": " + x.Message); }
            }
            File.WriteAllText(list, js.Serialize(made));
            return new Dictionary<string, object> { ["PC maps looked at"] = looked, ["maps to change"] = made.Count, ["come back byte for byte"] = made.Values.Count(v => (bool)((Dictionary<string, object>)v)["exact"]), ["files"] = files, ["failed"] = failed };
        }

        static Dictionary<string, int[]> shared_;
        static Dictionary<string, int[]> SharedPictures(string data)
        {
            if (shared_ != null) return shared_;
            var o = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in new[] { "ga_ParticleCommonGa.nbl", "su_ParticleCommonSu.nbl" }) { var d = File.ReadAllBytes(Path.Combine(data, f)); foreach (var p in Pictures(d, Read(d, 0, 0))) o[p.Key] = p.Value; }
            return shared_ = o;
        }

        static string Hash(byte[] d) { using (var s = SHA256.Create()) return string.Concat(s.ComputeHash(d).Select(b => b.ToString("x2"))); }

        /// <summary>{particle file, place in it, cell now, cell needed} of a map.</summary>
        static List<object[]> WrongCells(byte[] d, Dictionary<string, int[]> shared)
        {
            var o = new List<object[]>(); if (d.Length < 0x40 || d[0] != 'N' || d[1] != 'M' || d[2] != 'L' || d[3] != 'B') return o;
            var m = Read(d, 0, 0); Dictionary<string, int[]> own = null;
            foreach (var e in m.Entries.Where(e => e.Text.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) && e.Nums[1] >= 0x20))
            {
                var b = Cut(m.Body, e); if (b[0] != 'Y' || b[1] != 'P' || b[2] != 'D' || b[3] != '0') continue;
                if (own == null) own = Pictures(d, m);
                List<int[]> c;
                try { c = Particles.Cells(b, n => own.TryGetValue(n, out var z) || shared.TryGetValue(n, out z) ? z : null); } catch (Exception x) { throw new Exception(e.Text + ": " + x.Message); }
                foreach (var x in c) o.Add(new object[] { e.Text, x[0], x[1], x[2] });
            }
            return o;
        }

        /// <summary>The map with these cells: the same pack, written the way it was (keyed, compressed or not), read back and compared.</summary>
        static byte[] WithCells(byte[] d, List<object[]> change)
        {
            var m = Read(d, 0, 0); var body = (byte[])m.Body.Clone();
            foreach (var x in change)
            {
                var e = m.Entries.First(q => q.Text == (string)x[0]); int at = (int)e.Nums[0] + Convert.ToInt32(x[1]);
                if (Be(body, at) != (uint)Convert.ToInt64(x[2])) throw new Exception(x[0] + ": another number stands there");
                Be(body, at, (uint)Convert.ToInt64(x[3]));
            }
            m.Body = body;
            uint key = Be(d, 0x1C); var tex = new[] { Be(d, 0x20), Be(d, 0x24), Be(d, 0x28), Be(d, 0x2C) };
            var head = Be(d, 20) != 0 ? WriteKeyed(m, tex, key) : key == 0 ? Write(m, tex) : WriteLocked(m, tex, key);
            var o = head.Concat(d.Skip(m.End)).ToArray(); var b = Read(o, 0, 0);
            if (b.End != head.Length || !b.Body.SequenceEqual(body) || !b.Ptrs.SequenceEqual(m.Ptrs) || b.Entries.Count != m.Entries.Count) throw new Exception("read back wrong");
            for (int i = 0; i < b.Entries.Count; i++) if (b.Entries[i].Text != m.Entries[i].Text || !b.Entries[i].Nums.SequenceEqual(m.Entries[i].Nums) || !b.Entries[i].Sub.SequenceEqual(m.Entries[i].Sub)) throw new Exception("read back wrong: " + m.Entries[i].Text);
            return o;
        }

        public static string ListCells(IEnumerable<string> folders, string to)
        {
            int n = 0, with = 0; var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            using (var w = new StreamWriter(to))
                foreach (var path in folders.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "*.nbl")).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    n++;
                    try
                    {
                        var d = File.ReadAllBytes(path); if (d.Length < 0x40 || d[0] != 'N' || d[1] != 'M' || d[2] != 'L' || d[3] != 'B') continue;
                        var m = Read(d, 0, 0); if (!m.Entries.Any(e => e.Text.EndsWith(".dat"))) continue;
                        var rows = new List<object>();
                        foreach (var e in m.Entries.Where(e => e.Text.EndsWith(".dat") && e.Nums[1] >= 0x20))
                        {
                            var b = Cut(m.Body, e); if (b[0] != 'Y' || b[1] != 'P' || b[2] != 'D') continue;
                            string sha; using (var s = SHA1.Create()) sha = BitConverter.ToString(s.ComputeHash(b)).Replace("-", "").Substring(0, 12);
                            rows.Add(new Dictionary<string, object> { ["n"] = e.Text, ["sha"] = sha, ["psp"] = Particles.IsPsp(b), ["s"] = Particles.IsPsp(b) ? null : SafeSeries(b) });
                        }
                        if (rows.Count == 0) continue;
                        with++; w.WriteLine(js.Serialize(new Dictionary<string, object> { ["map"] = Path.GetFileName(Path.GetDirectoryName(path)) + "/" + Path.GetFileName(path), ["size"] = d.Length, ["key"] = Be(d, 0x1C), ["comp"] = Be(d, 20), ["dat"] = rows, ["pics"] = Pictures(d, m).ToDictionary(p => p.Key, p => (object)p.Value) }));
                    }
                    catch (Exception x) { w.WriteLine(js.Serialize(new Dictionary<string, object> { ["map"] = path, ["error"] = x.Message })); }
                }
            return n + " packs, " + with + " with particle files";
        }

        static object SafeSeries(byte[] b) { try { return Particles.Series(b).Select(x => new object[] { x.Picture, x.Cell, x.Last }).ToArray(); } catch (Exception x) { return "v" + b[7] + " " + b.Length + " " + x.Message; } }

        /// <summary>The sizes of a pack's own pictures, by name without its ending: the PVRT words of its TMLB entries.</summary>
        static Dictionary<string, int[]> Pictures(byte[] d, Part m)
        {
            var o = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase); int at = m.End;
            if (at + 0x20 > d.Length || d[at] != 'T' || d[at + 1] != 'M' || d[at + 2] != 'L' || d[at + 3] != 'B') return o;
            uint key = Be(d, 0x1C); int n = (int)Be(d, at + 12); var bf = key != 0 ? new Blowfish(key, false) : null;
            for (int i = 0; i < n; i++)
            {
                int e = at + 0x20 + 0x60 * i; var mid = new byte[0x30]; Array.Copy(d, e + 16, mid, 0, 0x30); bf?.Decrypt(mid, 0x30);
                string name = System.Text.Encoding.ASCII.GetString(mid, 0, 0x20).TrimEnd('\0'); int dot = name.LastIndexOf('.');
                o[dot > 0 ? name.Substring(0, dot) : name] = new int[] { BitConverter.ToUInt16(d, e + 0x40 + 28), BitConverter.ToUInt16(d, e + 0x40 + 30) };
            }
            return o;
        }
    }
}
