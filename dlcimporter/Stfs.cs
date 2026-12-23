using System;
using System.Collections.Generic;
using System.IO;

namespace NpcViewer
{
    /// <summary>
    /// An Xbox 360 STFS package (LIVE / PIRS / CON: the console's add-on and save container), read only (added 2026-12-21 for the Ambition of the
    /// Illuminus add-on). The block maths are Velocity's StfsPackage (ComputeBackingDataBlockNumber, ComputeLevel0BackingHashBlockNumber): data blocks
    /// of 0x1000 with a level-0 hash table before every 0xAA of them and higher levels after 0x70E4; the hash entry's last three bytes are the next
    /// block. The file table (volume descriptor at 0x379: u16 LE block count, 3-byte LE first block) holds 0x40-byte entries: name (0x28), flags
    /// (name length, 0x40 blocks in a row, 0x80 a folder), 3-byte LE block count, 3-byte LE first block, s16 BE parent, u32 BE size.
    /// </summary>
    sealed class Stfs : IDisposable
    {
        public sealed class Entry { public string Name, Path; public bool Folder, Consecutive; public int Blocks, Start, Parent; public long Size; }

        readonly FileStream f;
        readonly long first;
        readonly int sex, step0;
        public readonly List<Entry> Entries = new List<Entry>();

        public Stfs(string path)
        {
            f = File.OpenRead(path);
            var h = new byte[0x1000];
            f.Read(h, 0, h.Length);
            string magic = System.Text.Encoding.ASCII.GetString(h, 0, 4);
            if (magic != "LIVE" && magic != "PIRS" && magic != "CON ") throw new Exception(path + " is not an Xbox 360 package");
            uint hs = (uint)(h[0x340] << 24 | h[0x341] << 16 | h[0x342] << 8 | h[0x343]);
            first = (hs + 0xFFF) & 0xF000;
            sex = (~h[0x379 + 2]) & 1;
            step0 = sex == 0 ? 0xAB : 0xAC;
            int blocks = h[0x379 + 3] | h[0x379 + 4] << 8;
            int b = h[0x379 + 5] | h[0x379 + 6] << 8 | h[0x379 + 7] << 16;
            for (int k = 0; k < blocks; k++)
            {
                var d = Block(b);
                for (int i = 0; i < 0x40; i++)
                {
                    int o = i * 0x40, len = d[o + 0x28] & 0x3F;
                    if (len == 0) continue;
                    Entries.Add(new Entry
                    {
                        Name = System.Text.Encoding.ASCII.GetString(d, o, len), Folder = (d[o + 0x28] & 0x80) != 0, Consecutive = (d[o + 0x28] & 0x40) != 0,
                        Blocks = d[o + 0x29] | d[o + 0x2A] << 8 | d[o + 0x2B] << 16, Start = d[o + 0x2F] | d[o + 0x30] << 8 | d[o + 0x31] << 16,
                        Parent = (short)(d[o + 0x32] << 8 | d[o + 0x33]), Size = (uint)(d[o + 0x34] << 24 | d[o + 0x35] << 16 | d[o + 0x36] << 8 | d[o + 0x37])
                    });
                }
                b = Next(b);
            }
            foreach (var e in Entries)
            {
                var parts = new List<string> { e.Name };
                int p = e.Parent, guard = 0;
                while (p >= 0 && p < Entries.Count && guard++ < 32) { parts.Insert(0, Entries[p].Name); p = Entries[p].Parent; }
                e.Path = string.Join("/", parts);
            }
        }

        long DataBlock(int b)
        {
            long r = (((b + 0xAA) / 0xAA) << sex) + b;
            if (b < 0xAA) return r;
            if (b < 0x70E4) return r + (((b + 0x70E4) / 0x70E4) << sex);
            return (1 << sex) + r + (((b + 0x70E4) / 0x70E4) << sex);
        }

        long HashBlock(int b)
        {
            if (b < 0xAA) return 0;
            long n = (long)(b / 0xAA) * step0 + (((b / 0x70E4) + 1) << sex);
            return b / 0x70E4 == 0 ? n : n + (1 << sex);
        }

        byte[] Block(int b)
        {
            var d = new byte[0x1000];
            f.Seek(first + (DataBlock(b) << 12), SeekOrigin.Begin);
            f.Read(d, 0, d.Length);
            return d;
        }

        int Next(int b)
        {
            var x = new byte[3];
            f.Seek(first + (HashBlock(b) << 12) + (b % 0xAA) * 0x18 + 0x15, SeekOrigin.Begin);
            f.Read(x, 0, 3);
            return x[0] << 16 | x[1] << 8 | x[2];
        }

        /// <summary>Writes one file of the package to a path.</summary>
        public void CopyTo(Entry e, string path)
        {
            using (var o = File.Create(path))
            {
                long left = e.Size;
                int b = e.Start;
                for (int i = 0; i < e.Blocks && left > 0; i++)
                {
                    var d = Block(b);
                    int n = (int)Math.Min(left, 0x1000);
                    o.Write(d, 0, n);
                    left -= n;
                    b = e.Consecutive ? b + 1 : Next(b);
                }
            }
        }

        public void Dispose() => f.Dispose();
    }
}
