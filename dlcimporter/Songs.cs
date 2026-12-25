using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// Songs of a PSP disc that the game itself plays (sheets/dlc_import.json "songs", added 2026-12-24): each is looked up on the disc by the name the
    /// PSP game opens it by, converted (Sounds.cs) at the beta's own rate and loudness, and put next to the game's own .adx in DATA. A file that is
    /// there already is left alone. The disc's name table is file.fpb's start: u16 slots[0x2000] (0 = none, else an entry; the slot is the CRC-32 of the
    /// name, the next one when it is taken), at 0x4000 entries {u32 crc32(name), u32 offset, bit 31 = the install data MEDIA.FPB, low 11 bits spare},
    /// entry 0's second word = how many (PSPI's 08B8B0F8, 08B8B1EC).
    /// </summary>
    static class Songs
    {
        public static Dictionary<string, object> Run(Dictionary<string, object> src, string game, object[] rows, bool dry)
        {
            var said = new Dictionary<string, object>();
            string data = Path.Combine(game, "DATA"), folder = Path.Combine(game, (string)src["input"]);
            foreach (Dictionary<string, object> r in rows ?? new object[0])
            {
                if ((string)r["from"] != (string)src["id"]) continue;
                string id = (string)r["id"], to = Path.Combine(data, (string)r["target"]);
                try
                {
                    if (File.Exists(to)) { said[id] = r["target"] + " is there already"; continue; }
                    if (Sounds.FfmpegPath == null) Sounds.FfmpegPath = Sounds.FindFfmpeg(!dry);
                    var riff = Sound(src, folder, (string)r["name"]);
                    var made = Sounds.Convert(riff, Convert.ToInt32(r["rate"]), Convert.ToDouble(r["gain"]));
                    if (!made.Loops) throw new Exception("its loop was not read");
                    if (made.Snr < 30) throw new Exception("read back at only " + made.Snr.ToString("0.0") + " dB");
                    if (!dry)
                    {
                        File.WriteAllBytes(to + ".new", made.Adx);
                        File.Move(to + ".new", to);
                    }
                    said[id] = (dry ? "would write " : "wrote ") + r["target"] + ": " + made.Channels + " channels, " + made.Seconds.ToString("0.0") + " s, loops, read back at " + made.Snr.ToString("0.0") + " dB";
                }
                catch (Exception x) { said[id] = "not written: " + x.Message; }
            }
            return said;
        }

        /// <summary>A sound (RIFF) by the name the PSP game opens it by.</summary>
        static byte[] Sound(Dictionary<string, object> src, string folder, string name)
        {
            string archive = (string)src["archive"], install = (string)((Dictionary<string, object>)((object[])src["more_archives"])[0])["path"];
            var head = Part(folder, archive, 0, 0x4008);
            int count = BitConverter.ToInt32(head, 0x4004);
            if (count <= 0 || count >= 0x2000) throw new Exception("no name table in " + archive);
            var list = Part(folder, archive, 0x4000, 8 * (count + 1));
            uint crc = Crc32(Encoding.ASCII.GetBytes(name));
            for (int k = 0; k < 0x2000; k++)
            {
                int e = BitConverter.ToUInt16(head, (int)((crc + k) & 0x1FFF) * 2);
                if (e == 0) break;
                if (e > count || BitConverter.ToUInt32(list, e * 8) != crc) continue;
                uint at = BitConverter.ToUInt32(list, e * 8 + 4);
                string file = (at & 0x80000000) != 0 ? install : archive;
                at &= 0x7FFFF800;
                var h = Part(folder, file, at, 12);
                if (Encoding.ASCII.GetString(h, 0, 4) != "RIFF" || Encoding.ASCII.GetString(h, 8, 4) != "WAVE") throw new Exception(name + " is not a RIFF sound");
                return Part(folder, file, at, BitConverter.ToInt32(h, 4) + 8);
            }
            throw new Exception("no " + name + " on the disc");
        }

        /// <summary>Some bytes of a file of the disc: from the folder, else from the disc image in it.</summary>
        static byte[] Part(string folder, string rel, long at, int n)
        {
            string path = Path.Combine(folder, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                path = Iso.In(folder) ?? throw new Exception("no " + rel + " in " + folder + " (nor a disc image there)");
                long start = Iso.Find(path, rel).at;
                if (start < 0) throw new Exception("no " + rel + " in " + Path.GetFileName(path));
                at += start;
            }
            var b = new byte[n];
            using (var f = File.OpenRead(path))
            {
                f.Seek(at, SeekOrigin.Begin);
                for (int got = 0; got < n;) { int g = f.Read(b, got, n - got); if (g <= 0) throw new Exception(rel + " ends early"); got += g; }
            }
            return b;
        }

        static uint Crc32(byte[] d)
        {
            uint c = 0xFFFFFFFF;
            foreach (byte x in d) { c ^= x; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? c >> 1 ^ 0xEDB88320 : c >> 1; }
            return ~c;
        }
    }
}
