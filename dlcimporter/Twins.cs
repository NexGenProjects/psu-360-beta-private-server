using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// The beta's own copies of files a PSP map also carries (creator 2026-11-20: 'the mission that we made with the psp map files called plant
    /// recovery. When a player breaks a box it crashes the server and client'). The PSP maps hold the boxes' files too (bxb_sn0_contena01.dat, the
    /// box's model, its break pieces), and the .dat ones are kept as the PSP's (little-endian, sheets/dlc_import.json formats '.xnr .dat .nom' keep):
    /// the game read them the 360's way when a box broke and stopped (2026-11-17 09:50:24, b1-box-5, no message after). A PSP file whose name a map
    /// of the beta's also has, among the boxes (bxb_, bxx_, ob_bxb_, ob_bxx_) and the data files the importer can't convert (.dat, .xnr, .nom), is
    /// replaced by the beta's own (from DATA/Scene and Scene2, never a converted PSP map): a box then breaks as on Unsafe Passage.
    /// </summary>
    static class Twins
    {
        // sheets/dlc_import.json beta_mechanics (creator 2026-11-20: 'uses the key logic taken from the demo beta files ... For psp maps we just
        // want the map itself to work'): set by Program from the sheet
        public static string[] Take = { "bxb_", "bxx_", "ob_bxb_", "ob_bxx_" }, TakeKinds = { ".dat", ".xnr", ".nom" }, Keep = new string[0];
        static Dictionary<string, Models.Inner> found;
        static Dictionary<string, HashSet<string>> sourceTextures;      // the textures of the beta map each found file came from
        public static int Used;
        [ThreadStatic] public static int GroupsTaken, GroupsKept;

        /// <summary>Whether a file of this (360) name is one to take from the beta when it has it.</summary>
        public static bool Wanted(string name) => !Keep.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
            && (Take.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) || TakeKinds.Any(k => name.EndsWith(k, StringComparison.OrdinalIgnoreCase)));

        /// <summary>Whether the beta has a file of this name (without counting it as used).</summary>
        public static bool Has(string name) => found != null && found.ContainsKey(name);

        /// <summary>The texture names a beta .ynt lists: root {count, entries}, entries of 20 bytes {type, name, filters, 0, 0} (pointers from its list).</summary>
        public static IEnumerable<string> TextureNames(string yntName)
        {
            if (found == null || !found.TryGetValue(yntName, out var f) || f.Bytes.Length < 16) yield break;
            var b = f.Bytes; var to = f.Ptrs.GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.First().Value);
            int root = (int)Be(b, 8);
            if (root < 0 || root + 8 > b.Length || !to.TryGetValue(root + 4, out int list)) yield break;
            int n = (int)Be(b, root);
            for (int k = 0; k < n && k < 4096; k++)
            {
                if (!to.TryGetValue(list + 20 * k + 4, out int at) || at < 0 || at >= b.Length) continue;
                int z = at; while (z < b.Length && b[z] != 0) z++;
                yield return Encoding.ASCII.GetString(b, at, z - at);
            }
        }

        /// <summary>Reads the beta's own scene files once (DATA/Scene, Scene2; not the xf_sn_&lt;area&gt;7xxx copies of PSP maps).</summary>
        public static void Load(string data)
        {
            found = new Dictionary<string, Models.Inner>(StringComparer.OrdinalIgnoreCase);
            sourceTextures = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in new[] { "Scene", "Scene2" })
            {
                string dir = Path.Combine(data, folder);
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.GetFiles(dir, "xf_sn_*.nbl").OrderBy(f => f))
                {
                    string stem = Path.GetFileNameWithoutExtension(file);
                    if (stem.Length >= 13 && stem[8] == '7' && char.IsDigit(stem[9])) continue;        // xf_sn_sd7001_00: a PSP map the importer put there
                    try
                    {
                        var all = File.ReadAllBytes(file);
                        var tex = new HashSet<string>(TextureEntries(all), StringComparer.OrdinalIgnoreCase);
                        foreach (var f in Read(all)) if (Wanted(f.Name) && !found.ContainsKey(f.Name)) { found[f.Name] = f; sourceTextures[f.Name] = tex; }
                    }
                    catch { }
                }
            }
        }

        public static int Count => found?.Count ?? 0;

        /// <summary>The beta's copy of a file, ready to lay into a converted part (its own pointers, big-endian), or null.</summary>
        public static Models.Inner Find(string name)
        {
            if (found == null || !found.TryGetValue(name, out var f)) return null;
            Used++;
            return new Models.Inner { Name = f.Name, Lead = (byte[])f.Lead.Clone(), Sub = (byte[])f.Sub.Clone(), Bytes = (byte[])f.Bytes.Clone(), Ptrs = f.Ptrs.ToList(), BigEndian = true };
        }

        /// <summary>Whether a texture a beta file names is there for it in a PSP map with these textures: the map has it, or the beta's own map
        /// didn't carry it either (the game has it from elsewhere, e.g. eff_cross.xvr, the effects' shared pictures).</summary>
        public static bool TextureThere(string file, string tex, HashSet<string> mapTextures) =>
            mapTextures.Contains(tex) || sourceTextures == null || !sourceTextures.TryGetValue(file, out var src) || !src.Contains(tex);

        /// <summary>The names in the TMLB part after a 360 NMLB part (the NMLB's Blowfish key).</summary>
        static IEnumerable<string> TextureEntries(byte[] d)
        {
            var names = new List<string>();
            if (d.Length < 0x30 || Encoding.ASCII.GetString(d, 0, 4) != "NMLB") return names;
            uint hdr = Be(d, 8), unc = Be(d, 16), comp = Be(d, 20), ptrlen = Be(d, 0x18), key = Be(d, 0x1C);
            long at = ((hdr + 0x7FF) & ~0x7FFL) + (((comp != 0 ? comp : unc) + 0x7FF) & ~0x7FFL);
            if (ptrlen != 0) at += (ptrlen + 0x7FF) & ~0x7FFL;
            if (at + 0x30 > d.Length || Encoding.ASCII.GetString(d, (int)at, 4) != "TMLB") return names;
            uint n = Be(d, (int)at + 12);
            var bf = key != 0 ? new Blowfish(key, false) : null;
            for (int i = 0; i < n && at + 0x20 + 0x60 * (i + 1) <= d.Length; i++)          // a TMLB's header is 0x20 bytes (viewer/Archive.cs)
            {
                var mid = new byte[0x30];
                Array.Copy(d, at + 0x20 + 0x60 * i + 16, mid, 0, 0x30);
                bf?.Decrypt(mid, 0x30);
                int z = Array.IndexOf(mid, (byte)0);
                names.Add(Encoding.ASCII.GetString(mid, 0, z < 0 || z > 0x20 ? 0x20 : z));
            }
            return names;
        }

        static uint Be(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);

        /// <summary>The files of a 360 NMLB part (big-endian numbers, Blowfish on big-endian words, PRS), each with its pointers relative to itself.</summary>
        static List<Models.Inner> Read(byte[] d)
        {
            var list = new List<Models.Inner>();
            if (d.Length < 0x30 || Encoding.ASCII.GetString(d, 0, 4) != "NMLB") return list;
            uint hdr = Be(d, 8), n = Be(d, 12), unc = Be(d, 16), comp = Be(d, 20), ptrlen = Be(d, 0x18), key = Be(d, 0x1C);
            var bf = key != 0 ? new Blowfish(key, false) : null;
            var entries = new List<(byte[] Lead, string Name, byte[] Sub, uint[] Nums)>();
            for (int i = 0; i < n; i++)
            {
                int e = 0x30 + 0x60 * i;
                var mid = new byte[0x30];
                Array.Copy(d, e + 16, mid, 0, 0x30);
                bf?.Decrypt(mid, 0x30);
                int z = Array.IndexOf(mid, (byte)0);
                string name = Encoding.ASCII.GetString(mid, 0, z < 0 || z > 0x20 ? 0x20 : z);
                var lead = new byte[16]; Array.Copy(d, e, lead, 0, 16);
                var sub = new byte[0x20]; Array.Copy(d, e + 0x40, sub, 0, 0x20);
                entries.Add((lead, name, sub, Enumerable.Range(0, 4).Select(k => Be(mid, 0x20 + 4 * k)).ToArray()));
            }
            int dataAt = (int)((hdr + 0x7FF) & ~0x7FFu), size = (int)(comp != 0 ? comp : unc);
            var raw = new byte[Math.Max(0, Math.Min(size, d.Length - dataAt))];
            Array.Copy(d, dataAt, raw, 0, raw.Length);
            bf?.Decrypt(raw, raw.Length & ~7);
            var body = comp != 0 ? Prs.Unpack(raw, (int)unc) : raw;
            int end = (int)((dataAt + size + 0x7FF) & ~0x7FF);
            var ptrs = new uint[ptrlen / 4];
            for (int i = 0; i < ptrs.Length && end + 4 * i + 4 <= d.Length; i++) ptrs[i] = Be(d, end + 4 * i);
            foreach (var en in entries)
            {
                int pos = (int)en.Nums[0], len = (int)en.Nums[1], pi = (int)en.Nums[2] / 4, pn = (int)en.Nums[3] / 4;
                if (pos < 0 || len < 0 || pos + len > body.Length) continue;
                var f = new Models.Inner { Name = en.Name, Lead = en.Lead, Sub = en.Sub, Bytes = new byte[len], BigEndian = true };
                Array.Copy(body, pos, f.Bytes, 0, len);
                for (int k = pi; k < pi + pn && k < ptrs.Length; k++)
                {
                    int field = (int)ptrs[k] - pos;
                    if (field < 0 || field + 4 > len) continue;
                    f.Ptrs.Add(new KeyValuePair<int, int>(field, (int)Be(body, (int)ptrs[k]) - pos));
                }
                list.Add(f);
            }
            return list;
        }
    }
}
