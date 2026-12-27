using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// Map file merges (sheets/dlc_import.json "map_merges", added 2026-12-20): an imported map written again under another name with an object
    /// pack's files added, for maps whose objects the source game kept apart. Clad 6 (PSPI's lobby sn_lxx_8000, in the game as xf_sn_sn8116_00)
    /// draws its five doors into the scene (ob_dxx_cg2_door01/02 textures); PSPI's own sliding doors are in its object pack
    /// (_unlisted/001d2000_nbl_obj_unit_filelist.nbl: ob_dxx_cg2_door01..04 with open/close motions and obj_param rows 5079..5082). The merge:
    ///  - adds the pack's files (pointers moved with them) and its pictures the map lacks;
    ///  - renumbers obj_param rows (the beta's TObjDoor names its model as row 600 + a byte: 5079 -> 600 ...) and gives them the beta's door sound;
    ///  - squashes the scene's own copies of the doors (every index of the meshes painted with hide_textures made the same corner), so the moving
    ///    doors the server places (sheets/map_doors.json) are the only ones seen;
    ///  - writes it keyed and PRS-compressed like the game's own packs, and reads it back.
    /// </summary>
    static partial class Roll
    {
        /// <param name="only">Only the row with this id (null: all). Added 2026-12-25.</param>
        /// <param name="after">Only the rows whose base this source brings ("after"; a row without one is PSPI's), null: all. Added 2026-12-25.</param>
        public static Dictionary<string, object> MergeMaps(string game, object[] rows, bool dry, string only = null, string after = null)
        {
            var said = new Dictionary<string, object>();
            string data = Path.Combine(game, "DATA");
            foreach (Dictionary<string, object> r in rows ?? new object[0])
            {
                string id = (string)r["id"];
                if (only != null && id != only || after != null && (r.TryGetValue("after", out var af) ? (string)af : "pspi") != after) continue;
                try
                {
                    string basePath = Path.Combine(data, ((string)r["base"]).Replace('/', Path.DirectorySeparatorChar));
                    string packPath = Path.Combine(data, ((string)r["pack"]).Replace('/', Path.DirectorySeparatorChar));
                    string target = Path.Combine(data, ((string)r["target"]).Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(basePath)) { said[id] = "no " + r["base"] + " (import the maps first)"; continue; }
                    if (!File.Exists(packPath)) { said[id] = "no " + r["pack"] + " (import PSPI first)"; continue; }
                    var renumber = ((Dictionary<string, object>)r["renumber"]).ToDictionary(kv => uint.Parse(kv.Key), kv => System.Convert.ToUInt32(kv.Value));
                    var hide = ((object[])r["hide_textures"]).Select(x => (string)x).ToList();
                    var take = r.TryGetValue("take", out var tk) && tk is object[] ta && (ta.Length > 0 || r.ContainsKey("rows")) ? ta.Select(x => (string)x).ToList() : null;
                    var all = Merge(File.ReadAllBytes(basePath), File.ReadAllBytes(packPath), (string)r["shape"], hide, renumber, System.Convert.ToUInt32(r["door_sound"]), take, out string what,
                        r.TryGetValue("rows", out var ro) ? ((object[])ro).Select(System.Convert.ToUInt32).ToList() : null);
                    if (r.ContainsKey("rows") && File.Exists(target) && !OwnCopy(target, basePath)) throw new Exception(r["target"] + " is another map: left alone");
                    if (!dry)
                    {
                        string fresh = target + ".new";      // whole first, then in place of the old one (2026-12-25)
                        File.WriteAllBytes(fresh, all);
                        try { if (File.Exists(target)) File.Delete(target); File.Move(fresh, target); CellsOf(data, target); }
                        catch { if (File.Exists(target)) File.Delete(fresh); throw; }      // the game has it open: the old one stays
                    }
                    said[id] = (dry ? "would write " : "wrote ") + r["target"] + ": " + what;
                }
                catch (Exception x) { said[id] = "not written: " + x.Message; }
            }
            return said;
        }

        /// <param name="take">Name beginnings of the pack's files to add (and only the pictures their .ynt lists name); null = every file the map lacks. Added 2026-12-21.</param>
        /// <param name="rows">Rows of the pack's obj_param.ynr the map's own gets besides its own (MapRows.cs); null = none. Added 2026-12-25.</param>
        internal static byte[] Merge(byte[] d, byte[] o, string shape, List<string> hide, Dictionary<uint, uint> renumber, uint doorSound, List<string> take, out string what, List<uint> rows = null)
        {
            var m = Read(d, 0, 0);
            uint key = Be(d, 0x1C);
            Part t = m.End + 4 <= d.Length && Encoding.ASCII.GetString(d, m.End, 4) == "TMLB" ? Read(d, m.End, key) : null;
            var om = Read(o, 0, 0);
            uint okey = Be(o, 0x1C);
            Part ot = om.End + 4 <= o.Length && Encoding.ASCII.GetString(o, om.End, 4) == "TMLB" ? Read(o, om.End, okey) : null;
            var oldFiles = m.Entries.Select(e => (e.Text, Slice(m.Body, e))).ToList();

            // 1. the pack's files the map lacks, each pointer moved with its file
            var names = new HashSet<string>(m.Entries.Select(e => e.Text));
            var body = new MemoryStream(); body.Write(m.Body, 0, m.Body.Length);
            var added = new List<string>();
            var wantPics = take != null ? new HashSet<string>() : null;
            foreach (var e in om.Entries.Where(x => !names.Contains(x.Text) && (take == null || take.Any(p => x.Text.StartsWith(p)))))
            {
                if (wantPics != null && e.Text.EndsWith(".ynt")) foreach (var n in TexList(om.Body, (int)e.Nums[0])) wantPics.Add(n);
                while (body.Length % 0x20 != 0) body.WriteByte(0);
                int pos = (int)body.Length, oldPos = (int)e.Nums[0];
                var bytes = Slice(om.Body, e);
                int first = (int)e.Nums[2] / 4, count = (int)e.Nums[3] / 4, ptrStart = m.Ptrs.Count * 4;
                for (int i = first; i < first + count; i++)
                {
                    int at = (int)om.Ptrs[i] - oldPos;
                    if (at < 0 || at + 4 > bytes.Length) throw new Exception(e.Text + ": a pointer outside its file");
                    uint v = Be(bytes, at);
                    if (v != 0) Be(bytes, at, v - (uint)oldPos + (uint)pos);
                    m.Ptrs.Add((uint)(pos + at));
                }
                body.Write(bytes, 0, bytes.Length);
                m.Entries.Add(new Entry { Lead = (byte[])e.Lead.Clone(), Name = (byte[])e.Name.Clone(), Sub = (byte[])e.Sub.Clone(), Nums = new[] { (uint)pos, (uint)bytes.Length, (uint)ptrStart, (uint)(count * 4) } });
                added.Add(e.Text);
            }
            while (body.Length % 0x20 != 0) body.WriteByte(0);
            m.Body = body.ToArray();
            for (int i = 0; i < m.Entries.Count; i++) m.Entries[i].Lead[4] = (byte)(i + 1 < m.Entries.Count ? 0x60 : 0);

            // 2. obj_param: the beta's numbers for the doors, and its door sound
            var changed = new HashSet<string>();
            var op = m.Entries.FirstOrDefault(x => x.Text == "obj_param.ynr");
            int renumbered = 0;
            if (op != null)
            {
                int f = (int)op.Nums[0], root = f + (int)Be(m.Body, f + 8), n = (int)Be(m.Body, root), toc = (int)Be(m.Body, root + 4);
                for (int i = 0; i < n; i++)
                {
                    uint was = Be(m.Body, toc + 8 * i);
                    if (!renumber.TryGetValue(was, out uint now)) continue;
                    Be(m.Body, toc + 8 * i, now);
                    int obj = (int)Be(m.Body, toc + 8 * i + 4), g2 = obj != 0 ? (int)Be(m.Body, obj + 8) : 0;
                    if (g2 != 0 && doorSound != 0) Be(m.Body, g2 + 8, doorSound);
                    renumbered++;
                }
                changed.Add("obj_param.ynr");
            }

            // 2b. single object rows of the pack's into the map's own obj_param.ynr (added 2026-12-25)
            int rowsIn = rows != null ? AddRows(m, om, rows) : 0;
            if (rowsIn > 0) changed.Add("obj_param.ynr");

            // 3. the scene's own copies of the doors squashed
            int squashed = 0;
            if (shape != "")      // "": nothing to hide (MapObjects.cs, added 2026-12-25)
            {
            var sj = m.Entries.FirstOrDefault(x => x.Text == shape) ?? throw new Exception("no " + shape + " in the map");
            var st = m.Entries.FirstOrDefault(x => x.Text == shape.Substring(0, shape.Length - 1) + "t") ?? throw new Exception("no texture list for " + shape);
            var texNames = TexList(m.Body, (int)st.Nums[0]);
            var hideIdx = new HashSet<int>(hide.Select(h => texNames.IndexOf(h)).Where(i => i >= 0));
            if (hideIdx.Count != hide.Count) throw new Exception(shape + "'s texture list lacks " + string.Join(", ", hide.Where(h => !texNames.Contains(h))));
            {
                byte[] b = m.Body; int f = (int)sj.Nums[0], obj = f + (int)Be(b, f + 8);
                int nMat = (int)Be(b, obj + 16), pMat = (int)Be(b, obj + 20), nPrim = (int)Be(b, obj + 32), pPrim = (int)Be(b, obj + 36);
                int nSub = (int)Be(b, obj + 56), pSub = (int)Be(b, obj + 60);
                var matTex = new int[nMat];
                for (int i = 0; i < nMat; i++) { int info = (int)Be(b, pMat + i * 8 + 4); uint desc = Be(b, info + 16); matTex[i] = desc != 0 ? (int)Be(b, (int)desc + 4) : -1; }
                var hidePrim = new HashSet<int>(); var keepPrim = new HashSet<int>();
                for (int si = 0; si < nSub; si++)
                {
                    int nMs = (int)Be(b, pSub + si * 20 + 4), pMs = (int)Be(b, pSub + si * 20 + 8);
                    for (int k = 0; k < nMs; k++)
                    {
                        int ms = pMs + k * 0x28, mat = (int)Be(b, ms + 24), pl = (int)Be(b, ms + 32);
                        bool door = mat < nMat && hideIdx.Contains(matTex[mat]);
                        (door ? hidePrim : keepPrim).Add(pl);
                    }
                }
                foreach (int pl in hidePrim.Where(p => p < nPrim && !keepPrim.Contains(p)))
                {
                    int info = (int)Be(b, pPrim + pl * 8 + 4), nIdx = (int)Be(b, info + 4), pIdx = (int)Be(b, info + 16);
                    byte i0 = b[pIdx], i1 = b[pIdx + 1];
                    for (int k = 1; k < nIdx; k++) { b[pIdx + 2 * k] = i0; b[pIdx + 2 * k + 1] = i1; }
                    squashed++;
                }
                if (hidePrim.Any(p => keepPrim.Contains(p))) throw new Exception(shape + ": a door's triangles share a list with other parts");
                changed.Add(shape);
            }
            }

            // 4. the pack's pictures the map lacks
            int pics = 0;
            if (t != null && ot != null)
            {
                var have = new HashSet<string>(t.Entries.Select(e => e.Text));
                int align = 0x20;
                while (align < 0x800 && t.Entries.All(e => e.Nums[0] % (uint)(align * 2) == 0)) align *= 2;
                var tb = new MemoryStream(); tb.Write(t.Body, 0, t.Body.Length);
                foreach (var e in ot.Entries.Where(x => !have.Contains(x.Text) && (wantPics == null || wantPics.Contains(Path.GetFileNameWithoutExtension(x.Text)))))
                {
                    while (tb.Length % align != 0) tb.WriteByte(0);
                    int pos = (int)tb.Length; var bytes = Slice(ot.Body, e);
                    tb.Write(bytes, 0, bytes.Length);
                    var ne = new Entry { Lead = (byte[])e.Lead.Clone(), Name = (byte[])e.Name.Clone(), Sub = (byte[])e.Sub.Clone(), Nums = (uint[])e.Nums.Clone() };
                    ne.Nums[0] = (uint)pos;
                    t.Entries.Add(ne); pics++;
                }
                while (tb.Length % 0x20 != 0) tb.WriteByte(0);
                t.Body = tb.ToArray();
                for (int i = 0; i < t.Entries.Count; i++) t.Entries[i].Lead[4] = (byte)(i + 1 < t.Entries.Count ? 0x60 : 0);
            }

            // 5. written as the game's own packs are, then read back
            byte[] wt = new byte[0]; uint tComp = 0;
            if (t != null) { wt = WriteKeyed(t, null, key); tComp = Be(wt, 20); }
            var nums = t != null ? new[] { (uint)(0x20 + 0x60 * t.Entries.Count), (uint)t.Body.Length, tComp, (uint)t.Entries.Count } : new uint[4];
            var wm = WriteKeyed(m, nums, key);
            var outp = new byte[wm.Length + wt.Length]; wm.CopyTo(outp, 0); wt.CopyTo(outp, wm.Length);
            var back = Nbl.Read(outp);
            foreach (var (name, bytes) in oldFiles)
            {
                var e = back.Files.FirstOrDefault(x => x.Name == name) ?? throw new Exception("read back: " + name + " missing");
                var got = new byte[e.Size]; Array.Copy(back.Body, e.Pos, got, 0, e.Size);
                if (!changed.Contains(name) && !got.SequenceEqual(bytes)) throw new Exception("read back: " + name + " differs");
            }
            foreach (var a in added) if (!back.Files.Any(x => x.Name == a)) throw new Exception("read back: " + a + " missing");
            if (rows != null) CheckRows(outp, rows);
            what = (rows != null ? rowsIn + " object rows added, " : "") + added.Count + " files and " + pics + " pictures added, " + renumbered + " object rows renumbered, " + squashed + " door meshes hidden (" + d.Length + " -> " + outp.Length + " bytes)";
            return outp;
        }

        /// <summary>A .ynt's texture names in list order (NYTL: root {count, entries}; each entry's name pointer at +4, entries 0x14 to 0x20 bytes).</summary>
        static List<string> TexList(byte[] b, int f)
        {
            int root = f + (int)Be(b, f + 8), n = (int)Be(b, root), list = (int)Be(b, root + 4);
            foreach (int size in new[] { 0x14, 0x18, 0x1C, 0x20, 0x0C, 0x10 })
            {
                var got = new List<string>();
                for (int i = 0; i < n; i++)
                {
                    int p = (int)Be(b, list + i * size + 4);
                    if (p <= 0 || p >= b.Length) break;
                    int end = Array.IndexOf(b, (byte)0, p);
                    if (end < 0 || end - p > 64) break;
                    string s = Encoding.ASCII.GetString(b, p, end - p);
                    if (!s.EndsWith(".xvr")) break;
                    got.Add(s.Substring(0, s.Length - 4));
                }
                if (got.Count == n) return got;
            }
            throw new Exception("can't read the texture list");
        }
    }
}
