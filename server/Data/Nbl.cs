using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PsuServer.Data
{
    /// <summary>
    /// Big-endian growable buffer for the game's REL/YNR data: the 360 reads these natively. Pointers are recorded so the archive can rebase them.
    /// </summary>
    public sealed class RelWriter
    {
        readonly MemoryStream ms = new MemoryStream();
        public readonly List<int> Pointers = new List<int>();

        public RelWriter()
        {
            ms.Write(Encoding.ASCII.GetBytes("NYR\0"), 0, 4);
            ms.SetLength(0x10);                         // size and root offset are filled in by Finish
            ms.Position = 0x10;
        }

        public int Position { get { return (int)ms.Position; } }
        public void U8(byte v) { ms.WriteByte(v); }
        public void U16(int v) { U8((byte)(v >> 8)); U8((byte)v); }
        public void U32(uint v) { U16((int)(v >> 16)); U16((int)(v & 0xFFFF)); }
        public void F32(float v) { U32(BitConverter.ToUInt32(BitConverter.GetBytes(v), 0)); }
        public void Zero(int n) { for (int i = 0; i < n; i++) U8(0); }
        public void Fill(int n, byte v) { for (int i = 0; i < n; i++) U8(v); }

        /// <summary>A pointer field; its value is an offset in this file until Nbl.Pack rebases it.</summary>
        public void Ptr(int target) { if (target != 0) Pointers.Add(Position); U32((uint)target); }

        public void PatchU32(int at, uint v)
        {
            long keep = ms.Position;
            ms.Position = at;
            U32(v);
            ms.Position = keep;
        }

        public void PatchPtr(int at, int target) { PatchU32(at, (uint)target); Pointers.Add(at); }

        public byte[] Finish(int root)
        {
            var b = ms.ToArray();
            BitConverter.GetBytes(b.Length - 8).CopyTo(b, 4);       // the one little-endian field
            b[8] = (byte)(root >> 24); b[9] = (byte)(root >> 16); b[10] = (byte)(root >> 8); b[11] = (byte)root;
            return b;
        }
    }

    public sealed class NblFile
    {
        public string Name;
        public byte[] Data;
        public List<int> Pointers = new List<int>();     // where Data holds a pointer, relative to Data
    }

    /// <summary>
    /// Packs an unencrypted NMLB archive (optionally PRS-compressed), the layout the beta's loader (825EBDD8) reads.
    /// Includes a clean-room SEGA PRS (LZ77, 0x1FFF sliding window) compressor and decompressor.
    /// </summary>
    public static class Nbl
    {
        const int Align = 0x800, HeaderSize = 0x30, EntrySize = 0x60;
        const int MinCompressBytes = 0x800, MinNameBytes = 0x10;

        static int Up(int v, int a) { return (v + a - 1) & ~(a - 1); }

        static void Be32(byte[] b, int off, uint v) { b[off] = (byte)(v >> 24); b[off + 1] = (byte)(v >> 16); b[off + 2] = (byte)(v >> 8); b[off + 3] = (byte)v; }
        static uint ReadBe32(byte[] b, int off) { return (uint)(b[off] << 24 | b[off + 1] << 16 | b[off + 2] << 8 | b[off + 3]); }

        static string Ident(string name, bool modelTags)
        {
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (modelTags && (ext == ".yna" || ext == ".ynt" || ext == ".ynj")) return ext.Substring(1).ToUpperInvariant() + "\0";
            return ext == ".rel" ? "REL\0" : ext == ".ynr" ? "YNR\0" : "STD\0";
        }

        /// <summary>
        /// Clean-room SEGA PRS LZ77 compressor (0x1FFF sliding window, LSB-first control bytes).
        /// Replaces literals-only packing so script.bin and large NMLB payloads shrink instead of expanding.
        /// </summary>
        public static byte[] PrsCompress(byte[] data)
        {
            if (data == null || data.Length == 0)
                return new byte[] { 0x02, 0x00, 0x00 }; // control bits 0,1 + EOF 00 00

            var outBuf = new List<byte>(Math.Max(16, data.Length / 2));
            int ctrlPos = 0, bitIndex = 0;
            byte ctrlByte = 0;
            outBuf.Add(0);

            void PutBit(int bit)
            {
                if (bitIndex == 8)
                {
                    outBuf[ctrlPos] = ctrlByte;
                    ctrlPos = outBuf.Count;
                    outBuf.Add(0);
                    ctrlByte = 0;
                    bitIndex = 0;
                }
                if (bit != 0) ctrlByte |= (byte)(1 << bitIndex);
                bitIndex++;
            }

            // Hash chain over 2-byte prefixes keeps compression fast even on multi-megabyte NBLs.
            var head = new int[65536];
            var prev = new int[data.Length];
            for (int i = 0; i < head.Length; i++) head[i] = -1;

            int pos = 0;
            int len = data.Length;
            while (pos < len)
            {
                int bestLen = 0, bestDist = 0;
                int maxLen = Math.Min(len - pos, 256);

                if (maxLen >= 2)
                {
                    int h = (data[pos] << 8) | data[pos + 1];
                    int cur = head[h];
                    int minPos = Math.Max(0, pos - 0x1FFF);
                    int steps = 0;

                    while (cur >= minPos && steps < 64)
                    {
                        if (data[cur + bestLen] == data[pos + bestLen])
                        {
                            int m = 0;
                            while (m < maxLen && data[cur + m] == data[pos + m]) m++;
                            if (m > bestLen)
                            {
                                bestLen = m;
                                bestDist = pos - cur;
                                if (bestLen == maxLen) break;
                            }
                        }
                        cur = prev[cur];
                        steps++;
                    }
                }

                if (bestLen >= 2 && bestLen <= 5 && bestDist <= 256)
                {
                    // Short search: control bits 0, 0, A, B + 1 offset byte (distance 1..256 encoded as 256 - dist)
                    int code = bestLen - 2;
                    PutBit(0);
                    PutBit(0);
                    PutBit((code >> 1) & 1);
                    PutBit(code & 1);
                    outBuf.Add((byte)((256 - bestDist) & 0xFF));
                    AdvanceHash(data, head, prev, pos, bestLen);
                    pos += bestLen;
                }
                else if (bestLen >= 3)
                {
                    // Long search: control bits 0, 1 + 13-bit negative offset
                    int encOff = (0x2000 - bestDist) & 0x1FFF;
                    PutBit(0);
                    PutBit(1);
                    if (bestLen <= 9)
                    {
                        int pair = (encOff << 3) | (bestLen - 2);
                        outBuf.Add((byte)(pair & 0xFF));
                        outBuf.Add((byte)((pair >> 8) & 0xFF));
                    }
                    else
                    {
                        int pair = encOff << 3;
                        outBuf.Add((byte)(pair & 0xFF));
                        outBuf.Add((byte)((pair >> 8) & 0xFF));
                        outBuf.Add((byte)(bestLen - 1));
                    }
                    AdvanceHash(data, head, prev, pos, bestLen);
                    pos += bestLen;
                }
                else
                {
                    // Raw literal byte: control bit 1 + byte
                    PutBit(1);
                    outBuf.Add(data[pos]);
                    AdvanceHash(data, head, prev, pos, 1);
                    pos++;
                }
            }

            // EOF sequence: control bits 0, 1 + two zero bytes
            PutBit(0);
            PutBit(1);
            outBuf.Add(0);
            outBuf.Add(0);
            outBuf[ctrlPos] = ctrlByte;
            return outBuf.ToArray();
        }

        static void AdvanceHash(byte[] data, int[] head, int[] prev, int start, int count)
        {
            int limit = Math.Min(start + count, data.Length - 1);
            for (int i = start; i < limit; i++)
            {
                int h = (data[i] << 8) | data[i + 1];
                prev[i] = head[h];
                head[h] = i;
            }
        }

        /// <summary>Clean-room SEGA PRS decompressor (useful for round-trip verification tests).</summary>
        public static byte[] PrsDecompress(byte[] src, int expectedSize = 0)
        {
            var outBuf = expectedSize > 0 ? new List<byte>(expectedSize) : new List<byte>();
            int pos = 0, ctrl = 0, left = 0;

            int GetBit()
            {
                if (left == 0)
                {
                    if (pos >= src.Length) return 0;
                    ctrl = src[pos++];
                    left = 8;
                }
                int b = ctrl & 1;
                ctrl >>= 1;
                left--;
                return b;
            }

            while (pos < src.Length)
            {
                if (GetBit() == 1)
                {
                    if (pos >= src.Length) break;
                    outBuf.Add(src[pos++]);
                }
                else
                {
                    int dist, length;
                    if (GetBit() == 0)
                    {
                        int a = GetBit();
                        int b = GetBit();
                        length = a * 2 + b + 2;
                        if (pos >= src.Length) break;
                        dist = 256 - src[pos++];
                    }
                    else
                    {
                        if (pos + 1 >= src.Length) break;
                        int lo = src[pos++];
                        int hi = src[pos++];
                        int pair = lo | (hi << 8);
                        if (pair == 0) break;
                        dist = 0x2000 - (pair >> 3);
                        int small = pair & 7;
                        if (small == 0)
                        {
                            if (pos >= src.Length) break;
                            length = src[pos++] + 1;
                        }
                        else length = small + 2;
                    }
                    for (int i = 0; i < length; i++)
                    {
                        int at = outBuf.Count - dist;
                        outBuf.Add(at >= 0 ? outBuf[at] : (byte)0);
                    }
                }
            }
            return outBuf.ToArray();
        }

        /// <summary>
        /// modelTags (added 2026-12-10): tags .yna/.ynt/.ynj records YNA/YNT/YNJ with their NYIF sub-header, as the
        /// beta's weapon model archives have them (xf_ItemWeaponAll.afs); the archive entry factory 82600CF0 picks the class by that tag, and a
        /// STD record stays raw bytes, so a weapon model packed with STD never builds its shape. Other files (a PSP .ynm or .ynv) stay STD.
        /// compress: when true and bodySize >= 0x800, PRS-compresses the archive payload if compression actually saves bytes.
        /// </summary>
        public static byte[] Pack(IList<NblFile> files, bool modelTags = false, bool compress = false)
        {
            // Pack validation (fail fast): the entry name field is 0x20 bytes at +0x10
            // (the record's pos/size follow at +0x30), and the game finds records by
            // name with no fallback (821CBE40), so a long, missing or repeated name
            // must stop the pack here instead of corrupting the archive silently.
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files)
            {
                if (f == null || string.IsNullOrEmpty(f.Name) || f.Data == null)
                    throw new InvalidDataException("Nbl.Pack: a file with no name or no data");
                if (f.Name.Length > 0x1F)
                    throw new InvalidDataException("Nbl.Pack: file name \"" + f.Name + "\" is " + f.Name.Length + " chars: at most 31 fit the entry");
                if (!seenNames.Add(f.Name))
                    throw new InvalidDataException("Nbl.Pack: two files named \"" + f.Name + "\": the game would only ever find the first");
                foreach (int at in f.Pointers)
                    if (at < 0 || at + 4 > f.Data.Length)
                        throw new InvalidDataException("Nbl.Pack: \"" + f.Name + "\" has a pointer at " + at + " outside its " + f.Data.Length + " bytes");
            }
            int headerLen = HeaderSize + EntrySize * files.Count;
            int bodySize = 0, nameBytes = 0;
            var pos = new int[files.Count];
            for (int i = 0; i < files.Count; i++)
            {
                pos[i] = bodySize;
                bodySize = Up(bodySize + files[i].Data.Length, 0x20);
                nameBytes += files[i].Name.Length + 1;
            }
            if (nameBytes < MinNameBytes) nameBytes = MinNameBytes;     // prevents client cleanup crash on tiny archives

            var body = new byte[bodySize];
            var pointers = new List<uint>();
            var header = new byte[headerLen];
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                Buffer.BlockCopy(f.Data, 0, body, pos[i], f.Data.Length);
                int ptrStart = pointers.Count * 4;
                foreach (int at in f.Pointers)
                {
                    Be32(body, pos[i] + at, ReadBe32(body, pos[i] + at) + (uint)pos[i]);
                    pointers.Add((uint)(pos[i] + at));
                }
                int e = HeaderSize + EntrySize * i;
                string ident = Ident(f.Name, modelTags);
                Encoding.ASCII.GetBytes(ident).CopyTo(header, e);
                if (i + 1 < files.Count) header[e + 4] = EntrySize;     // little-endian in the file; the last entry has 0 like the disc's
                Encoding.ASCII.GetBytes(f.Name).CopyTo(header, e + 0x10);
                Be32(header, e + 0x30, (uint)pos[i]);
                Be32(header, e + 0x34, (uint)f.Data.Length);
                Be32(header, e + 0x38, (uint)ptrStart);
                Be32(header, e + 0x3C, (uint)(f.Pointers.Count * 4));
                if (ident != "STD\0")
                {
                    int s = e + 0x40;
                    Encoding.ASCII.GetBytes("NYIF").CopyTo(header, s);
                    header[s + 4] = 0x18;
                    Be32(header, s + 8, 1);
                    Be32(header, s + 12, 0x20);
                    Be32(header, s + 16, (uint)f.Data.Length);
                    Be32(header, s + 20, (uint)f.Data.Length + 0x20);
                    Be32(header, s + 24, (uint)Up(f.Pointers.Count * 4 + 0x10, 0x10));
                    Be32(header, s + 28, 1);
                }
            }

            byte[] payload = body;
            int compressedSize = 0;
            if (compress && bodySize >= MinCompressBytes)
            {
                var packed = PrsCompress(body);
                if (packed.Length < bodySize)
                {
                    payload = packed;
                    compressedSize = packed.Length;
                }
            }

            Encoding.ASCII.GetBytes("NMLB").CopyTo(header, 0);
            header[4] = 0x02; header[5] = 0x01;                         // version 0x0201
            header[6] = (byte)(nameBytes >> 8); header[7] = (byte)nameBytes;
            Be32(header, 8, (uint)headerLen);
            Be32(header, 12, (uint)files.Count);
            Be32(header, 16, (uint)bodySize);                           // uncompressed data size
            Be32(header, 20, (uint)compressedSize);                     // 0 = raw, else PRS bytes
            Be32(header, 24, (uint)(pointers.Count * 4));

            int bodyAt = Up(headerLen, Align);
            int ptrAt = Up(bodyAt + payload.Length, Align);
            int total = Up(ptrAt + pointers.Count * 4, Align);
            var nbl = new byte[total];
            Buffer.BlockCopy(header, 0, nbl, 0, headerLen);
            Buffer.BlockCopy(payload, 0, nbl, bodyAt, payload.Length);
            for (int i = 0; i < pointers.Count; i++) Be32(nbl, ptrAt + i * 4, pointers[i]);
            return nbl;
        }
    }
}
