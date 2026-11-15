using System;
using System.Collections.Generic;
using System.Text;

namespace NpcViewer
{
    /// <summary>One file inside an NBL archive: its name, where it sits in the archive's body, and the 0x20 bytes after its entry (a texture's GBIX/PVRT header).</summary>
    sealed class NblEntry
    {
        public string Name;
        public int Pos, Size;
        public byte[] Sub;
    }

    /// <summary>
    /// The game's NBL archives (NMLB on the 360: big-endian), as tools/nbl.py reads them: a header, 0x60-byte entries whose middle 0x30 bytes are
    /// encrypted with Sega's Blowfish when the header has a key, the body (encrypted the same way, then PRS-compressed when "comp" is set), and the
    /// pointer table. A model archive's textures follow as a TMLB part, whose entries use the model archive's key and whose body is not encrypted.
    /// </summary>
    sealed class Nbl
    {
        public List<NblEntry> Files = new List<NblEntry>();
        public byte[] Body;
        public uint Key;

        public static Nbl Read(byte[] d, int at = 0, uint? entryKey = null, bool decryptBody = true, bool namesOnly = false)
        {
            string magic = Encoding.ASCII.GetString(d, at, 4);
            if (magic != "NMLB" && magic != "NMLL" && magic != "TMLB" && magic != "TMLL") throw new Exception("not an NBL archive (" + magic + ")");
            bool be = magic == "NMLB" || magic == "TMLB";       // NMLL/TMLL: the PC version's archives, little-endian (their key and Blowfish words too)
            uint U(int o) => be ? Bin.Be32(d, at + o) : BitConverter.ToUInt32(d, at + o);
            uint hdr = U(8), n = U(12), unc = U(16), comp = U(20), key = U(28);
            var nbl = new Nbl { Key = key };
            uint useKey = entryKey ?? key;
            var bf = useKey != 0 ? new Blowfish(useKey, !be) : null;
            int dataAt = (int)((hdr + 0x7FF) & ~0x7FFu);
            int size = (int)(comp != 0 ? comp : unc);
            for (int i = 0; i < n; i++)
            {
                int e = at + (magic[0] == 'T' ? 0x20 : 0x30) + 0x60 * i;       // a TMLB's header is 0x20 bytes, an NMLB's 0x30
                var mid = new byte[0x30];
                Array.Copy(d, e + 16, mid, 0, 0x30);
                if (bf != null) bf.Decrypt(mid, mid.Length);
                int len = Array.IndexOf(mid, (byte)0);
                if (len < 0 || len > 0x20) len = 0x20;
                var name = new StringBuilder();
                for (int k = 0; k < len; k++) name.Append(mid[k] >= 32 && mid[k] < 127 ? (char)mid[k] : '?');
                uint M(int o) => be ? Bin.Be32(mid, o) : BitConverter.ToUInt32(mid, o);
                var sub = new byte[0x20];
                Array.Copy(d, e + 0x40, sub, 0, 0x20);
                nbl.Files.Add(new NblEntry { Name = name.ToString(), Pos = (int)M(0x20), Size = (int)M(0x24), Sub = sub });
            }
            if (namesOnly) { nbl.Body = new byte[0]; return nbl; }
            var raw = new byte[Math.Max(0, Math.Min(size, d.Length - at - dataAt))];
            Array.Copy(d, at + dataAt, raw, 0, raw.Length);
            if (bf != null && decryptBody) bf.Decrypt(raw, raw.Length & ~7);
            nbl.Body = comp != 0 ? Prs.Unpack(raw, (int)unc) : raw;
            return nbl;
        }
    }

    /// <summary>Xbox AFS archives: "AFS\0", a count, {offset, size} pairs, then where the 0x30-byte name table sits.</summary>
    static class Afs
    {
        public static List<(int Off, int Size, string Name)> Read(byte[] d)
        {
            if (d.Length < 8 || d[0] != 'A' || d[1] != 'F' || d[2] != 'S') throw new Exception("not an AFS archive");
            int n = BitConverter.ToInt32(d, 4);
            int table = BitConverter.ToInt32(d, 8 + n * 8);
            var list = new List<(int, int, string)>();
            for (int i = 0; i < n; i++)
            {
                int off = BitConverter.ToInt32(d, 8 + i * 8), size = BitConverter.ToInt32(d, 12 + i * 8);
                int t = table + i * 0x30, len = 0;
                while (len < 32 && t + len < d.Length && d[t + len] != 0) len++;
                list.Add((off, size, t + len <= d.Length ? Encoding.ASCII.GetString(d, t, len) : ""));
            }
            return list;
        }
    }

    static class Bin
    {
        public static uint Be32(byte[] b, int o) { return (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]); }
        public static ushort Be16(byte[] b, int o) { return (ushort)(b[o] << 8 | b[o + 1]); }
        public static float BeF(byte[] b, int o) { return BitConverter.ToSingle(BitConverter.GetBytes(Be32(b, o)), 0); }
    }

    /// <summary>Blowfish with Sega's tweak (the key's bytes swapped into the P array), decrypting big-endian 8-byte blocks, as tools/nbl.py does.</summary>
    sealed class Blowfish
    {
        readonly uint[] P = new uint[18], S = new uint[1024];

        readonly bool le;

        /// <summary>le: a PC archive, whose key is used as read and whose 8-byte blocks are two little-endian words.</summary>
        public Blowfish(uint key, bool le = false)
        {
            this.le = le;
            Array.Copy(BlowfishTables.S, S, 1024);
            uint t = le ? key : (key >> 24) | ((key >> 8) & 0xFF00) | ((key << 8) & 0xFF0000) | (key << 24);
            for (int i = 0; i < 18; i++) P[i] = BlowfishTables.P[i] ^ t;
            uint l = 0, r = 0;
            for (int i = 0; i < 18; i += 2) { Enc(ref l, ref r); P[i] = l; P[i + 1] = r; }
            for (int i = 0; i < 1024; i += 2) { Enc(ref l, ref r); S[i] = l; S[i + 1] = r; }
        }

        uint F(uint x) { return ((S[x & 255] + S[256 + (x >> 8 & 255)]) ^ S[512 + (x >> 16 & 255)]) + S[768 + (x >> 24)]; }

        void Enc(ref uint l, ref uint r)
        {
            for (int i = 0; i < 16; i += 2) { l ^= P[i]; r ^= F(l); r ^= P[i + 1]; l ^= F(r); }
            l ^= P[16]; r ^= P[17];
            uint t = l; l = r; r = t;
        }

        void Dec(ref uint l, ref uint r)
        {
            for (int i = 17; i > 1; i -= 2) { l ^= P[i]; r ^= F(l); r ^= P[i - 1]; l ^= F(r); }
            l ^= P[1]; r ^= P[0];
            uint t = l; l = r; r = t;
        }

        /// <summary>The other way (the DLC Importer writes the 360's packages with it), same block order as Decrypt.</summary>
        public void Encrypt(byte[] b, int size)
        {
            for (int i = 0; i + 8 <= size; i += 8)
            {
                if (le)
                {
                    uint a = BitConverter.ToUInt32(b, i), c = BitConverter.ToUInt32(b, i + 4);
                    Enc(ref a, ref c);
                    BitConverter.GetBytes(a).CopyTo(b, i); BitConverter.GetBytes(c).CopyTo(b, i + 4);
                    continue;
                }
                uint l = Bin.Be32(b, i), r = Bin.Be32(b, i + 4);
                Enc(ref l, ref r);
                b[i] = (byte)(l >> 24); b[i + 1] = (byte)(l >> 16); b[i + 2] = (byte)(l >> 8); b[i + 3] = (byte)l;
                b[i + 4] = (byte)(r >> 24); b[i + 5] = (byte)(r >> 16); b[i + 6] = (byte)(r >> 8); b[i + 7] = (byte)r;
            }
        }

        public void Decrypt(byte[] b, int size)
        {
            for (int i = 0; i + 8 <= size; i += 8)
            {
                if (le)
                {
                    uint a = BitConverter.ToUInt32(b, i), c = BitConverter.ToUInt32(b, i + 4);
                    Dec(ref a, ref c);
                    BitConverter.GetBytes(a).CopyTo(b, i); BitConverter.GetBytes(c).CopyTo(b, i + 4);
                    continue;
                }
                uint l = Bin.Be32(b, i), r = Bin.Be32(b, i + 4);
                Dec(ref l, ref r);
                b[i] = (byte)(l >> 24); b[i + 1] = (byte)(l >> 16); b[i + 2] = (byte)(l >> 8); b[i + 3] = (byte)l;
                b[i + 4] = (byte)(r >> 24); b[i + 5] = (byte)(r >> 16); b[i + 6] = (byte)(r >> 8); b[i + 7] = (byte)r;
            }
        }
    }

    /// <summary>Sega's PRS decompression.</summary>
    static class Prs
    {
        public static byte[] Unpack(byte[] src, int n)
        {
            var o = new byte[n];
            int op = 0, pos = 0, ctrl = 0, left = 0;
            int Bit()
            {
                if (left == 0) { ctrl = src[pos++]; left = 8; }
                int r = ctrl & 1; ctrl >>= 1; left--; return r;
            }
            try
            {
                while (op < n)
                {
                    while (Bit() == 1) { if (op >= n) return o; o[op++] = src[pos++]; }
                    int off, c;
                    if (Bit() == 1)
                    {
                        int a = src[pos], b = src[pos + 1]; pos += 2;
                        if (a == 0 && b == 0) break;
                        off = (b << 5) + (a >> 3) - 0x2000;
                        c = a & 7;
                        if (c == 0) c = src[pos++] + 1; else c += 2;
                    }
                    else
                    {
                        c = 2;
                        if (Bit() == 1) c += 2;
                        if (Bit() == 1) c += 1;
                        off = src[pos++] - 0x100;
                    }
                    int from = op + off;
                    for (int i = 0; i < c && op < n; i++) o[op++] = o[from + i];
                }
            }
            catch (IndexOutOfRangeException) { }
            return o;
        }
    }
}
