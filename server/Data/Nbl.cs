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

        /// <summary>A number already written (added 2026-12-25).</summary>
        public int U16At(int at)
        {
            long keep = ms.Position;
            ms.Position = at;
            int v = ms.ReadByte() << 8 | ms.ReadByte();
            ms.Position = keep;
            return v;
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

    /// <summary>Packs an uncompressed, unencrypted NMLB archive, the layout the beta's loader (825EBDD8) reads.</summary>
    public static class Nbl
    {
        const int Align = 0x800, HeaderSize = 0x30, EntrySize = 0x60;

        static int Up(int v, int a) { return (v + a - 1) & ~(a - 1); }

        static void Be32(byte[] b, int off, uint v) { b[off] = (byte)(v >> 24); b[off + 1] = (byte)(v >> 16); b[off + 2] = (byte)(v >> 8); b[off + 3] = (byte)v; }
        static uint ReadBe32(byte[] b, int off) { return (uint)(b[off] << 24 | b[off + 1] << 16 | b[off + 2] << 8 | b[off + 3]); }

        static string Ident(string name, bool modelTags)
        {
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (modelTags && (ext == ".yna" || ext == ".ynt" || ext == ".ynj")) return ext.Substring(1).ToUpperInvariant() + "\0";
            return ext == ".rel" ? "REL\0" : ext == ".ynr" ? "YNR\0" : "STD\0";
        }

        /// <summary>modelTags (added 2026-12-10): tags .yna/.ynt/.ynj records YNA/YNT/YNJ with their NYIF sub-header, as the
        /// beta's weapon model archives have them (xf_ItemWeaponAll.afs); the archive entry factory 82600CF0 picks the class by that tag, and a
        /// STD record stays raw bytes, so a weapon model packed with STD never builds its shape. Other files (a PSP .ynm or .ynv) stay STD.</summary>
        public static byte[] Pack(IList<NblFile> files, bool modelTags = false)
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
                Encoding.ASCII.GetBytes(Ident(f.Name, modelTags)).CopyTo(header, e);
                if (i + 1 < files.Count) header[e + 4] = EntrySize;     // little-endian in the file; the last entry has 0 like the disc's
                Encoding.ASCII.GetBytes(f.Name).CopyTo(header, e + 0x10);
                Be32(header, e + 0x30, (uint)pos[i]);
                Be32(header, e + 0x34, (uint)f.Data.Length);
                Be32(header, e + 0x38, (uint)ptrStart);
                Be32(header, e + 0x3C, (uint)(f.Pointers.Count * 4));
                if (Ident(f.Name, modelTags) != "STD\0")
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

            Encoding.ASCII.GetBytes("NMLB").CopyTo(header, 0);
            header[4] = 0x02; header[5] = 0x01;                         // version 0x0201
            header[6] = (byte)(nameBytes >> 8); header[7] = (byte)nameBytes;
            Be32(header, 8, (uint)headerLen);
            Be32(header, 12, (uint)files.Count);
            Be32(header, 16, (uint)bodySize);
            Be32(header, 24, (uint)(pointers.Count * 4));

            int bodyAt = Up(headerLen, Align);
            int ptrAt = Up(bodyAt + bodySize, Align);
            int total = Up(ptrAt + pointers.Count * 4, Align);
            var nbl = new byte[total];
            Buffer.BlockCopy(header, 0, nbl, 0, headerLen);
            Buffer.BlockCopy(body, 0, nbl, bodyAt, bodySize);
            for (int i = 0; i < pointers.Count; i++) Be32(nbl, ptrAt + i * 4, pointers[i]);
            return nbl;
        }
    }
}
