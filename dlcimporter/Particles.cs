using System;
using System.Collections.Generic;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// A PSP map's particle files (.dat, "YPD0") as the 360's (added 2026-12-25). Up to then those the beta has no copy of were left in the PSP's byte order, and
    /// the game stopped when it made one: breaking a box in Undersea Ruins (Infinity) (bx5_sf0_contena01.dat, read at 45DDA3C0 as 0x07000000 places instead of 7).
    /// Every 32-bit word is turned but the magic and two lists of names from +0x10 on: {count n, n places, length L, L bytes of names}, the bones' and the
    /// pictures'. In the names the endings become the 360's (maps name their pictures .gim, enemies .uvr). Tried on the 137 effects both Portable 2 Infinity and the beta have: 20 come out byte for byte as
    /// Sega's, the others differ only in numbers Sega changed (tools/pspi_enemies.py effect()).
    /// </summary>
    public static class Particles
    {
        static readonly Dictionary<string, string> Ends = new Dictionary<string, string> { [".uvr"] = ".xvr", [".gim"] = ".xvr", [".unv"] = ".ynv", [".unj"] = ".ynj", [".unm"] = ".ynm", [".unt"] = ".ynt", [".una"] = ".yna" };

        /// <summary>A particle file still in the PSP's order: the word behind the magic is 20 00 00 00.</summary>
        public static bool IsPsp(byte[] b) => b.Length >= 0x20 && b[0] == 'Y' && b[1] == 'P' && b[2] == 'D' && b[3] == '0' && b[4] == 0x20 && b[5] == 0 && b[6] == 0 && b[7] == 0;

        public static byte[] Convert(byte[] b)
        {
            if (!IsPsp(b)) throw new Exception("not a PSP particle file");
            var o = (byte[])b.Clone();
            void Turn(int from, int to) { for (int i = from; i + 4 <= to; i += 4) { o[i] = b[i + 3]; o[i + 1] = b[i + 2]; o[i + 2] = b[i + 1]; o[i + 3] = b[i]; } }
            int at = 0x10;
            Turn(4, at);
            for (int list = 0; list < 2; list++)
            {
                int n = BitConverter.ToInt32(b, at);
                if (n < 0 || n > 64 || at + 8 + 4 * n > b.Length) throw new Exception("a particle file with other names");
                int names = at + 8 + 4 * n, len = BitConverter.ToInt32(b, names - 4);
                if (len < 0 || names + len > b.Length) throw new Exception("a particle file with other names");
                Turn(at, names);
                for (int i = names; i + 4 <= names + len; i++)
                    if (b[i] == '.' && (i + 4 == names + len || b[i + 4] == 0) && Ends.TryGetValue(Encoding.ASCII.GetString(b, i, 4), out string to)) Encoding.ASCII.GetBytes(to).CopyTo(o, i);
                at = names + ((len + 3) & ~3);
            }
            Turn(at, b.Length);
            return o;
        }
    }
}
