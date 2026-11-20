using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace NpcViewer
{
    /// <summary>
    /// The PSP Texture Fix Patch (creator 2026-11-20: "use for the psp maps and any psp style maps, weapons and so on the psp texture fix patch ...
    /// This will only replace PSP files and not our beta files"): a PPSSPP texture pack, textures.ini [hashes] "&lt;address 8&gt;&lt;clut 8&gt;&lt;data 8&gt; = file.png"
    /// (options hash = xxh64, ignoreAddress = true: the address is 0). PPSSPP's TextureReplacer::ComputeHash: the texture's bytes as the PSP holds them
    /// (the GIM's pixels, tiled when it is), w and h the texture's power-of-two size, bufw its row length in pixels: bufw &lt;= w hashes
    /// (bufw * h + w - bufw) pixels at once, otherwise each row's w pixels, result = result * 11 ^ row; XXH64 seed 0xBACD7814 cut to 32 bits.
    /// The clut part: XXH32 of the palette's bytes (seed 0xC0108888) ^ the clut format command; 0 for a picture with no palette.
    /// Rows are found by their data part (ImportPsp's dry run counts how many match); a data part with more than one row takes the one whose clut
    /// part matches, else none. A found picture takes the place of the GIM's in the 360 texture, scaled to a power of two (at most sheet max_side).
    /// </summary>
    static class TexturePack
    {
        sealed class Row { public uint Clut; public string File; }
        static Dictionary<uint, List<Row>> rows;
        static string root;
        [ThreadStatic] public static string LastFile;
        static int maxSide = 1024;
        public static int Rows => rows?.Values.Sum(l => l.Count) ?? 0;
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> Used = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Bad = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
        public static int Found, Missed, Ambiguous, Failed;
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, int> ClutXor = new System.Collections.Concurrent.ConcurrentDictionary<uint, int>();

        public static void Load(string folder, int max)
        {
            rows = null; root = null; maxSide = max;
            string ini = Path.Combine(folder ?? "", "textures.ini");
            if (!File.Exists(ini)) return;
            root = folder; rows = new Dictionary<uint, List<Row>>();
            bool inHashes = false;
            foreach (var raw in File.ReadAllLines(ini))
            {
                var line = raw.Trim();
                if (line.StartsWith("[")) { inHashes = line.Equals("[hashes]", StringComparison.OrdinalIgnoreCase); continue; }
                if (!inHashes) continue;
                var m = Regex.Match(line, @"^([0-9a-fA-F]{8})([0-9a-fA-F]{8})([0-9a-fA-F]{8})\s*=\s*(.+?)\s*$");
                if (!m.Success) continue;
                uint clut = Convert.ToUInt32(m.Groups[2].Value, 16), data = Convert.ToUInt32(m.Groups[3].Value, 16);
                string file = m.Groups[4].Value;
                if (!rows.TryGetValue(data, out var l)) rows[data] = l = new List<Row>();
                l.Add(new Row { Clut = clut, File = file });
            }
        }

        /// <summary>The patch folder into DATA/DLC-PSP (creator 2026-11-20: "so that way its organized"): files missing or of another size or time.</summary>
        public static int CopyInto(string from, string to)
        {
            int n = 0;
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var dst = Path.Combine(to, f.Substring(from.Length).TrimStart(Path.DirectorySeparatorChar, '/'));
                var a = new FileInfo(f); var b = new FileInfo(dst);
                if (b.Exists && b.Length == a.Length && b.LastWriteTimeUtc == a.LastWriteTimeUtc) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(f, dst, true); File.SetLastWriteTimeUtc(dst, a.LastWriteTimeUtc); n++;
            }
            return n;
        }

        /// <summary>What the import took from the patch, and the pictures it left aside (no PSP texture of the import has their hash).</summary>
        public static Dictionary<string, object> Report()
        {
            var all = rows.Values.SelectMany(l => l.Select(r => r.File)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            return new Dictionary<string, object>
            {
                ["about"] = "PSP Texture Fix Patch in the PSP import: used = pictures that took a PSP texture's place (how many textures each), not_used = pictures with no PSP texture in this import (left as they are), unreadable = pictures that would not open (the PSP's own kept)",
                ["textures_replaced"] = Found,
                ["used"] = Used.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(kv => kv.Key, kv => (object)kv.Value),
                ["not_used"] = all.Where(f => !Used.ContainsKey(f) && !Bad.ContainsKey(f)).ToArray(),
                ["unreadable"] = Bad.ToDictionary(kv => kv.Key, kv => (object)kv.Value),
            };
        }

        static ushort U16(byte[] d, int o) => BitConverter.ToUInt16(d, o);
        static int I32(byte[] d, int o) => BitConverter.ToInt32(d, o);
        static int Bpp(int fmt) => fmt <= 2 || fmt == 6 ? 16 : fmt == 3 || fmt == 7 ? 32 : fmt == 4 ? 4 : 8;
        static int Pow2(int v) { int p = 1; while (p < v) p <<= 1; return p; }

        /// <summary>The pack's picture for the GIM at body[at, at+len) (the body is the whole texture part, as the PSP loads it), or null.</summary>
        public static Textures.Picture Find(byte[] body, int at, int len)
        {
            if (rows == null) return null;
            int end = at + len, o = at + 0x10, img = -1, pal = -1;
            for (int guard = 0; o + 0x10 <= end && guard < 64; guard++)
            {
                int id = U16(body, o), size = I32(body, o + 4), dat = I32(body, o + 12);
                if (size < 0x10 || (id != 2 && id != 3 && id != 4 && id != 5 && id != 0xFF)) break;
                if (id == 4 && img < 0) img = o + dat;
                if (id == 5 && pal < 0) pal = o + dat;
                if (id == 0xFF) break;
                o = id == 2 || id == 3 ? o + dat : o + size;
            }
            if (img < 0) return null;
            int fmt = U16(body, img + 4), gw = U16(body, img + 8), gh = U16(body, img + 10), start = img + I32(body, img + 0x1C);
            if (gw == 0 || gh == 0) return null;
            int bpp = Bpp(fmt), w = Pow2(gw), h = Pow2(gh);
            int pitchBytes = ((gw * bpp + 7) / 8 + 15) / 16 * 16, bufw = pitchBytes * 8 / bpp;
            List<Row> hit = null;
            foreach (int bw in new[] { bufw, w }.Distinct())
            {
                uint hsh = Hash(body, start, bw, w, h, bpp);
                if (hsh != 0 && rows.TryGetValue(hsh, out hit)) break;
                hit = null;
            }
            if (hit == null) { System.Threading.Interlocked.Increment(ref Missed); return null; }
            Row row = hit[0];
            if (fmt >= 4 && pal >= 0)
            {
                int pf = U16(body, pal + 4), pn = U16(body, pal + 8) * Math.Max(1, (int)U16(body, pal + 10)), ps = pal + I32(body, pal + 0x1C);
                int pbytes = pn * (pf == 3 ? 4 : 2);
                if (ps + pbytes <= body.Length)
                {
                    uint ch = Xxh32(body, ps, pbytes, 0xC0108888);
                    foreach (var r in hit) ClutXor.AddOrUpdate(r.Clut ^ ch, 1, (_, n) => n + 1);
                    var exact = hit.Where(r => ((r.Clut ^ ch) & 0x00FFFF00) == 0x0000FF00 || (r.Clut ^ ch) >> 24 == 0xC5).ToList();
                    if (exact.Count == 1) row = exact[0];
                    else if (hit.Select(r => r.File).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1) { System.Threading.Interlocked.Increment(ref Ambiguous); return null; }
                }
            }
            else if (hit.Select(r => r.File).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1) { System.Threading.Interlocked.Increment(ref Ambiguous); return null; }
            string path = Path.Combine(root, row.File.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                var p = LoadPng(path, w, h);
                System.Threading.Interlocked.Increment(ref Found);
                Used.AddOrUpdate(row.File, 1, (_, n) => n + 1);
                LastFile = row.File;
                return p;
            }
            catch (Exception x) { System.Threading.Interlocked.Increment(ref Failed); Bad.TryAdd(row.File, x.Message); return null; }
        }

        /// <summary>How far the pack's picture is from the PSP's (mean of |r|+|g|+|b| over the PSP's pixels, 0..765), to check a match is the same picture.</summary>
        public static readonly int[] DiffBuckets = new int[8];
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> FarOnes = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        public static void Compare(Textures.Picture gim, Textures.Picture rep, string name)
        {
            int W = Pow2(gim.W), H = Pow2(gim.H); long sum = 0; int n = 0;
            for (int y = 0; y < gim.H; y++)
                for (int x = 0; x < gim.W; x++)
                {
                    int a = gim.Argb[y * gim.W + x], b = rep.Argb[(y * rep.H / H) * rep.W + x * rep.W / W];
                    if (((a >> 24) & 255) < 128) continue;
                    sum += Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255)) + Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)) + Math.Abs((a & 255) - (b & 255)); n++;
                }
            int m = n == 0 ? 0 : (int)(sum / n);
            int k = m < 20 ? 0 : m < 40 ? 1 : m < 60 ? 2 : m < 90 ? 3 : m < 130 ? 4 : m < 200 ? 5 : m < 300 ? 6 : 7;
            System.Threading.Interlocked.Increment(ref DiffBuckets[k]);
            if (k >= 5) FarOnes.TryAdd(name + " " + m, 1);
        }

        static uint Hash(byte[] d, int at, int bufw, int w, int h, int bpp)
        {
            if (bufw <= w)
            {
                long n = (long)bpp * (bufw * h + (w - bufw)) / 8;
                if (at < 0 || at + n > d.Length) return 0;
                return (uint)Xxh64(d, at, (int)n, 0xBACD7814);
            }
            int line = bpp * w / 8, stride = bpp * bufw / 8;
            if (at < 0 || at + (long)stride * (h - 1) + line > d.Length) return 0;
            uint res = 0;
            for (int y = 0; y < h; y++) res = res * 11 ^ (uint)Xxh64(d, at + y * stride, line, 0xBACD7814);
            return res;
        }

        /// <summary>The PNG as the 360 texture's picture: the GIM's power-of-two size times the largest power of two the PNG allows, at most maxSide.</summary>
        static Textures.Picture LoadPng(string path, int w, int h)
        {
            using (var src = new Bitmap(path))
            {
                int k = 1;
                while (w * k * 2 <= src.Width && h * k * 2 <= src.Height && Math.Max(w, h) * k * 2 <= maxSide) k *= 2;
                int tw = w * k, th = h * k;
                if (Math.Max(tw, th) > maxSide) { int s = Math.Max(tw, th) / maxSide; tw = Math.Max(1, tw / s); th = Math.Max(1, th / s); }
                using (var dst = new Bitmap(tw, th, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(dst))
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.InterpolationMode = tw == src.Width && th == src.Height ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        using (var ia = new ImageAttributes()) { ia.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(src, new Rectangle(0, 0, tw, th), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia); }
                    }
                    var bd = dst.LockBits(new Rectangle(0, 0, tw, th), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    var px = new int[tw * th];
                    System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, px, 0, px.Length);
                    dst.UnlockBits(bd);
                    // stored the way the beta keeps its own pictures (16 bits a pixel) unless it has see-through gradients: no see-through RGB565,
                    // on/off see-through ARGB1555, else ARGB8888 (2026-11-20: 8888 for all doubled the PSP maps, sn7033 2.0 MB -> 4.6 MB)
                    bool solid = true, onOff = true;
                    foreach (int c in px) { int al = (c >> 24) & 255; if (al < 248) solid = false; if (al >= 8 && al < 248) { onOff = false; break; } }
                    return new Textures.Picture { W = tw, H = th, Kind = solid ? 5 : onOff ? 2 : 6, Argb = px };
                }
            }
        }

        // ---- xxHash (Yann Collet's, BSD 2-clause), as PPSSPP uses it
        const ulong Q1 = 11400714785074694791UL, Q2 = 14029467366897019727UL, Q3 = 1609587929392839161UL, Q4 = 9650029242287828579UL, Q5 = 2870177450012600261UL;
        static ulong R64(ulong x, int r) => x << r | x >> (64 - r);
        static ulong Rd(ulong acc, ulong v) { acc += v * Q2; acc = R64(acc, 31); return acc * Q1; }
        static ulong Mg(ulong acc, ulong v) { acc ^= Rd(0, v); return acc * Q1 + Q4; }

        public static ulong Xxh64(byte[] d, int p, int len, ulong seed)
        {
            int end = p + len; ulong h;
            if (len >= 32)
            {
                ulong v1 = seed + Q1 + Q2, v2 = seed + Q2, v3 = seed, v4 = seed - Q1;
                do
                {
                    v1 = Rd(v1, BitConverter.ToUInt64(d, p)); v2 = Rd(v2, BitConverter.ToUInt64(d, p + 8));
                    v3 = Rd(v3, BitConverter.ToUInt64(d, p + 16)); v4 = Rd(v4, BitConverter.ToUInt64(d, p + 24)); p += 32;
                } while (p <= end - 32);
                h = R64(v1, 1) + R64(v2, 7) + R64(v3, 12) + R64(v4, 18);
                h = Mg(h, v1); h = Mg(h, v2); h = Mg(h, v3); h = Mg(h, v4);
            }
            else h = seed + Q5;
            h += (ulong)len;
            for (; p + 8 <= end; p += 8) { h ^= Rd(0, BitConverter.ToUInt64(d, p)); h = R64(h, 27) * Q1 + Q4; }
            if (p + 4 <= end) { h ^= BitConverter.ToUInt32(d, p) * Q1; h = R64(h, 23) * Q2 + Q3; p += 4; }
            for (; p < end; p++) { h ^= d[p] * Q5; h = R64(h, 11) * Q1; }
            h ^= h >> 33; h *= Q2; h ^= h >> 29; h *= Q3; h ^= h >> 32;
            return h;
        }

        const uint P1 = 2654435761U, P2 = 2246822519U, P3 = 3266489917U, P4 = 668265263U, P5 = 374761393U;
        static uint R32(uint x, int r) => x << r | x >> (32 - r);

        public static uint Xxh32(byte[] d, int p, int len, uint seed)
        {
            int end = p + len; uint h;
            if (len >= 16)
            {
                uint v1 = seed + P1 + P2, v2 = seed + P2, v3 = seed, v4 = seed - P1;
                do
                {
                    v1 = R32(v1 + BitConverter.ToUInt32(d, p) * P2, 13) * P1; v2 = R32(v2 + BitConverter.ToUInt32(d, p + 4) * P2, 13) * P1;
                    v3 = R32(v3 + BitConverter.ToUInt32(d, p + 8) * P2, 13) * P1; v4 = R32(v4 + BitConverter.ToUInt32(d, p + 12) * P2, 13) * P1; p += 16;
                } while (p <= end - 16);
                h = R32(v1, 1) + R32(v2, 7) + R32(v3, 12) + R32(v4, 18);
            }
            else h = seed + P5;
            h += (uint)len;
            for (; p + 4 <= end; p += 4) h = R32(h + BitConverter.ToUInt32(d, p) * P3, 17) * P4;
            for (; p < end; p++) h = R32(h + d[p] * P5, 11) * P1;
            h ^= h >> 15; h *= P2; h ^= h >> 13; h *= P3; h ^= h >> 16;
            return h;
        }
    }
}
