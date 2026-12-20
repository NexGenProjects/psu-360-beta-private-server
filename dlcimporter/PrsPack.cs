using System;
using System.Collections.Generic;
using System.IO;

namespace NpcViewer
{
    /// <summary>
    /// Sega's PRS compression, the inverse of viewer/Archive.cs Prs.Unpack (added 2026-12-19: so a game pack the DLC Importer changes goes back
    /// compressed like the game's own, not plain at twice the size). Control bits are read low bit first from a control byte the decoder takes
    /// when it needs one: 1 = a literal byte; 0 1 = a long copy {2 bytes: offset + 0x2000 (13 bits, -8191..-1) above the size bits; size - 2 in
    /// the low 3 bits (3..9), or 0 and a size byte (size - 1, up to 256)}; 0 0 b b = a short copy (size 2..5 from the two bits, a byte offset
    /// -256..-1); 0 1 with two zero bytes ends it. Greedy longest match over a 3-byte hash chain.
    /// </summary>
    static class PrsPack
    {
        public static byte[] Pack(byte[] src)
        {
            var o = new MemoryStream(src.Length / 2 + 16);
            int ctrlAt = -1, bits = 8;
            void Bit(int b)
            {
                if (bits == 8) { ctrlAt = (int)o.Length; o.WriteByte(0); bits = 0; }
                if (b != 0) { var buf = o.GetBuffer(); buf[ctrlAt] |= (byte)(1 << bits); }
                bits++;
            }
            var head = new Dictionary<int, int>();
            var prev = new int[src.Length];
            int Key(int p) => src[p] | src[p + 1] << 8 | src[p + 2] << 16;
            void Add(int p)
            {
                if (p + 2 >= src.Length) return;
                int k = Key(p);
                prev[p] = head.TryGetValue(k, out int h) ? h : -1;
                head[k] = p;
            }
            int pos = 0;
            while (pos < src.Length)
            {
                int bestLen = 0, bestOff = 0;
                if (pos + 2 < src.Length)
                {
                    int cand = head.TryGetValue(Key(pos), out int h) ? h : -1;
                    for (int depth = 0; cand >= 0 && pos - cand <= 0x1FFF && depth < 128; depth++, cand = prev[cand])
                    {
                        int len = 0, max = Math.Min(256, src.Length - pos);
                        while (len < max && src[cand + len] == src[pos + len]) len++;
                        if (len > bestLen) { bestLen = len; bestOff = cand - pos; if (len == max) break; }
                    }
                }
                // a 2-byte copy is only worth it close by (short form)
                if (bestLen < 3 && pos + 1 < src.Length)
                    for (int back = 1; back <= 256 && pos - back >= 0; back++)
                        if (src[pos - back] == src[pos] && src[pos - back + 1] == src[pos + 1]) { if (bestLen < 2) { bestLen = 2; bestOff = -back; } break; }
                if (bestLen >= 2 && bestLen <= 5 && bestOff >= -256)
                {
                    Bit(0); Bit(0); int c = bestLen - 2; Bit(c >> 1 & 1); Bit(c & 1);
                    o.WriteByte((byte)(bestOff + 0x100));
                }
                else if (bestLen >= 3)
                {
                    Bit(0); Bit(1);
                    int enc = bestOff + 0x2000;                       // 1..0x1FFF
                    if (bestLen <= 9) { o.WriteByte((byte)((enc & 0x1F) << 3 | (bestLen - 2))); o.WriteByte((byte)(enc >> 5)); }
                    else { o.WriteByte((byte)((enc & 0x1F) << 3)); o.WriteByte((byte)(enc >> 5)); o.WriteByte((byte)(bestLen - 1)); }
                }
                else { Bit(1); o.WriteByte(src[pos]); bestLen = 1; }
                for (int i = 0; i < bestLen; i++) Add(pos + i);
                pos += bestLen;
            }
            Bit(0); Bit(1); o.WriteByte(0); o.WriteByte(0);
            var r = o.ToArray();
            var back2 = Prs.Unpack(r, src.Length);
            for (int i = 0; i < src.Length; i++) if (back2[i] != src[i]) throw new Exception("PRS: reads back differently at byte " + i);
            return r;
        }
    }
}
