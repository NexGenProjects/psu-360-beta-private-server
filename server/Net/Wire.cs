using System;
using System.Collections.Generic;
using System.Text;

namespace PsuServer.Net
{
    /// <summary>Packet writer. Game packets are little-endian on the wire like the PC version: the beta swaps every field through its
    /// per-command table at 82019EE0 (hooks 8220B9B0/8220BA20). Only the patch server's packets are big-endian (the U16Be/U32Be writers).</summary>
    public static class W
    {
        public static byte[] New(int size, byte category, byte sub, byte channel)
        {
            var p = new byte[size];
            U32(p, 0, (uint)size);
            p[4] = category;
            p[5] = sub;
            p[6] = channel;
            return p;
        }

        public static void U8(byte[] p, int off, byte v) { p[off] = v; }
        public static void U16(byte[] p, int off, ushort v) { p[off] = (byte)v; p[off + 1] = (byte)(v >> 8); }
        public static void U32(byte[] p, int off, uint v) { p[off] = (byte)v; p[off + 1] = (byte)(v >> 8); p[off + 2] = (byte)(v >> 16); p[off + 3] = (byte)(v >> 24); }
        public static void U16Be(byte[] p, int off, ushort v) { p[off] = (byte)(v >> 8); p[off + 1] = (byte)v; }
        public static void U32Be(byte[] p, int off, uint v) { p[off] = (byte)(v >> 24); p[off + 1] = (byte)(v >> 16); p[off + 2] = (byte)(v >> 8); p[off + 3] = (byte)v; }
        public static void F32(byte[] p, int off, float v) { U32(p, off, BitConverter.ToUInt32(BitConverter.GetBytes(v), 0)); }

        public static void Bytes(byte[] p, int off, byte[] v, int len)
        {
            if (v == null) return;
            Buffer.BlockCopy(v, 0, p, off, Math.Min(len, v.Length));
        }

        public static void Ascii(byte[] p, int off, string v, int len)
        {
            if (v == null) return;
            var b = Encoding.ASCII.GetBytes(v);
            Buffer.BlockCopy(b, 0, p, off, Math.Min(len - 1, b.Length));
        }

        /// <summary>UTF-16 little-endian, NUL terminated, inside len bytes.</summary>
        public static void Utf16(byte[] p, int off, string v, int len)
        {
            if (v == null) return;
            var b = Encoding.Unicode.GetBytes(v);
            Buffer.BlockCopy(b, 0, p, off, Math.Min(len - 2, b.Length) & ~1);
        }

        /// <summary>Round a packet up to a multiple of 4 and fix its size field.</summary>
        public static byte[] Pad4(byte[] p)
        {
            int n = (p.Length + 3) & ~3;
            if (n != p.Length) Array.Resize(ref p, n);
            U32(p, 0, (uint)n);
            return p;
        }
    }

    public static class R
    {
        public static byte U8(byte[] p, int off) { return off < p.Length ? p[off] : (byte)0; }
        public static ushort U16(byte[] p, int off) { return off + 2 <= p.Length ? (ushort)(p[off] | p[off + 1] << 8) : (ushort)0; }
        public static uint U32(byte[] p, int off) { return off + 4 <= p.Length ? (uint)(p[off] | p[off + 1] << 8 | p[off + 2] << 16 | p[off + 3] << 24) : 0u; }
        public static ushort U16Be(byte[] p, int off) { return off + 2 <= p.Length ? (ushort)(p[off] << 8 | p[off + 1]) : (ushort)0; }
        public static uint U32Be(byte[] p, int off) { return off + 4 <= p.Length ? (uint)(p[off] << 24 | p[off + 1] << 16 | p[off + 2] << 8 | p[off + 3]) : 0u; }
        public static float F32(byte[] p, int off) { return BitConverter.ToSingle(BitConverter.GetBytes(U32(p, off)), 0); }

        public static byte[] Bytes(byte[] p, int off, int len)
        {
            var b = new byte[len];
            if (off < p.Length) Buffer.BlockCopy(p, off, b, 0, Math.Min(len, p.Length - off));
            return b;
        }

        public static string Ascii(byte[] p, int off, int len)
        {
            var b = Bytes(p, off, len);
            int n = Array.IndexOf(b, (byte)0);
            return Encoding.ASCII.GetString(b, 0, n < 0 ? len : n);
        }

        public static string Utf16(byte[] p, int off, int len)
        {
            var b = Bytes(p, off, len & ~1);
            int n = 0;
            while (n + 1 < b.Length && (b[n] | b[n + 1]) != 0) n += 2;
            return Encoding.Unicode.GetString(b, 0, n);
        }

        public static string Cmd(byte[] p) { return p.Length >= 6 ? p[4].ToString("X2") + p[5].ToString("X2") : "????"; }
    }

    /// <summary>
    /// Splits a TCP stream into packets using the little-endian size at the start of each.
    /// Uses a reusable byte[] offset buffer instead of List&lt;byte&gt;.RemoveRange to eliminate O(N) shifts under 1,000-sim load.
    /// </summary>
    public sealed class Framer
    {
        public const int MaxPacket = 0x8000;
        byte[] buf = new byte[0x10000];
        int head, tail;

        public IEnumerable<byte[]> Push(byte[] data, int count)
        {
            if (count <= 0) yield break;
            EnsureSpace(count);
            Buffer.BlockCopy(data, 0, buf, tail, count);
            tail += count;

            while (tail - head >= 8)
            {
                int size = buf[head] | (buf[head + 1] << 8) | (buf[head + 2] << 16) | (buf[head + 3] << 24);
                if (size < 8 || size > MaxPacket)
                    throw new InvalidOperationException("bad packet size " + size);
                if (tail - head < size)
                    break;
                var p = new byte[size];
                Buffer.BlockCopy(buf, head, p, 0, size);
                head += size;
                if (head == tail) head = tail = 0;
                yield return p;
            }
        }

        void EnsureSpace(int incoming)
        {
            int unread = tail - head;
            if (unread == 0) head = tail = 0;
            if (buf.Length - tail >= incoming) return;

            // Compact unread bytes to index 0 before allocating a larger backing array.
            if (head > 0 && buf.Length - unread >= incoming)
            {
                Buffer.BlockCopy(buf, head, buf, 0, unread);
                head = 0;
                tail = unread;
                return;
            }

            int nextCap = Math.Max(buf.Length * 2, unread + incoming);
            var bigger = new byte[nextCap];
            if (unread > 0) Buffer.BlockCopy(buf, head, bigger, 0, unread);
            buf = bigger;
            head = 0;
            tail = unread;
        }
    }

    public static class Hex
    {
        public static string Dump(byte[] p, int max = 512)
        {
            var sb = new StringBuilder();
            int n = Math.Min(p.Length, max);
            for (int i = 0; i < n; i += 16)
            {
                sb.Append("    ").Append(i.ToString("X4")).Append("  ");
                for (int j = 0; j < 16; j++) sb.Append(i + j < n ? p[i + j].ToString("X2") + " " : "   ");
                sb.Append(' ');
                for (int j = 0; j < 16 && i + j < n; j++) { char c = (char)p[i + j]; sb.Append(c >= 32 && c < 127 ? c : '.'); }
                sb.AppendLine();
            }
            if (p.Length > max) sb.Append("    ... ").Append(p.Length - max).AppendLine(" more bytes");
            return sb.ToString();
        }
    }
}
