using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// The PSP's sounds to the 360's (added 2026-11-15: "Sounds"): RIFF WAVE in ATRAC3plus (format 0xFFFE) -> CRI ADX, the format the beta plays
    /// its music, jingles and sound sets in. FFmpeg decodes the ATRAC3plus (it doesn't trim the encoder's delay: the RIFF "fact" chunk {samples,
    /// delay} or, in the newer files, {samples, delay, delay + 184} does that here; see Delay); this file encodes the ADX: version 4 like the beta's own music (xa_*.adx), 18-byte frames of 32 four-bit samples with
    /// a 500 Hz predictor, the loop from the RIFF "smpl" chunk (minus the delay; silence put in front so the loop starts on a frame, the count at
    /// 0x20; the loop's first byte on 0x800 bytes, as the beta's are), and the end marker 0x8001. Each result is decoded again by the Music
    /// Inspector's reader (musicviewer/Audio.cs) and compared with the PSP's sound.
    /// </summary>
    static class Sounds
    {
        public static string FfmpegPath;

        /// <summary>FFmpeg (LGPL build): beside the importer, in %LOCALAPPDATA%\PSUPrivateServer\ffmpeg, or on PATH; downloaded there once if none.</summary>
        public static string FindFfmpeg(bool download)
        {
            var places = new List<string>
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "ffmpeg", "ffmpeg.exe"),
            };
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                if (dir.Trim().Length > 0) places.Add(Path.Combine(dir.Trim(), "ffmpeg.exe"));
            foreach (var p in places) if (File.Exists(p)) return p;
            if (!download) return null;
            string to = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "ffmpeg");
            const string url = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-lgpl.zip";
            Console.WriteLine("The PSP's sounds need FFmpeg to read them: downloading it once (about 170 MB) from " + url);
            try
            {
                Directory.CreateDirectory(to);
                string zip = Path.Combine(to, "ffmpeg.zip");
                System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
                using (var wc = new System.Net.WebClient()) wc.DownloadFile(url, zip);
                using (var z = System.IO.Compression.ZipFile.OpenRead(zip))
                    foreach (var e in z.Entries)
                        if (e.Name == "ffmpeg.exe" || e.Name == "LICENSE.txt") System.IO.Compression.ZipFileExtensions.ExtractToFile(e, Path.Combine(to, e.Name), true);
                File.Delete(zip);
                string exe = Path.Combine(to, "ffmpeg.exe");
                return File.Exists(exe) ? exe : null;
            }
            catch (Exception x) { Console.WriteLine("FFmpeg couldn't be downloaded (" + x.Message + "): the sounds stay as the PSP's."); return null; }
        }

        public sealed class Result { public byte[] Adx; public double Snr; public bool Loops; public int Channels; public double Seconds; }

        /// <summary>
        /// Where a sound begins in what FFmpeg decodes: the delay the loop points are counted from (fact's last word) plus the decoder's own, 368
        /// samples for a two-word fact, 184 for a three-word one, whose last word has the other 184 in it. Measured 2026-12-24: the songs both PSPI
        /// and the 360 game have (xa_MYROOM, xa_GOVERNOR, xa_PALM, xa_ENDRUM_COLLECTIVE) lie at delay + 368 every time, their loops at the 360's own
        /// points once the fact's last word is taken off, and samples + delay + 368 is the decoded length to the sample. Before, sounds came out
        /// 368 samples early, and those with a three-word fact lost their loop (its end seemed 184 past the sound's).
        /// </summary>
        static int Delay(int factSize) => factSize >= 12 ? 184 : factSize >= 8 ? 368 : 0;

        /// <summary>A PSP RIFF sound as ADX, checked by decoding it again. rate and gain (added 2026-12-24, for songs the game itself plays): another
        /// sample rate than the sound's own (Resample), and louder by that factor; 0 and 1 leave it as it is.</summary>
        public static Result Convert(byte[] riff, int newRate = 0, double gain = 1)
        {
            if (FfmpegPath == null) throw new Exception("no FFmpeg to read ATRAC3plus");
            int ch = 0, rate = 0, total = -1, skip = 0, late = 0, loopStart = -1, loopEnd = -1;
            for (int o = 12; o + 8 <= riff.Length;)
            {
                string id = Encoding.ASCII.GetString(riff, o, 4);
                int size = BitConverter.ToInt32(riff, o + 4), at = o + 8;
                if (size < 0 || at + size > riff.Length) break;
                if (id == "fmt ") { ch = BitConverter.ToUInt16(riff, at + 2); rate = BitConverter.ToInt32(riff, at + 4); }
                if (id == "fact") { total = BitConverter.ToInt32(riff, at); if (size >= 8) skip = BitConverter.ToInt32(riff, at + (size >= 12 ? 8 : 4)); late = Delay(size); }
                if (id == "smpl" && size >= 36 + 24 && BitConverter.ToInt32(riff, at + 28) > 0)
                {
                    loopStart = BitConverter.ToInt32(riff, at + 36 + 8) - skip;
                    loopEnd = BitConverter.ToInt32(riff, at + 36 + 12) - skip + 1;      // the last sample played, inclusive
                }
                o = at + size + (size & 1);
            }
            if (ch < 1 || ch > 2 || rate <= 0) throw new Exception("not a sound this reads (" + ch + " channels)");
            short[] pcm = Decode(riff, ch);
            int frames = pcm.Length / ch;
            int from = skip + late;
            if (total < 0 || from + total > frames) total = Math.Max(0, frames - from);
            var cut = new short[(long)total * ch];
            Array.Copy(pcm, (long)from * ch, cut, 0, cut.Length);
            bool loops = loopStart >= 0 && loopEnd > loopStart && loopEnd <= total;
            int front = 0;
            if (newRate > 0 && (newRate != rate || gain != 1))
            {
                cut = Resample(cut, ch, rate, newRate, gain, ref loopStart, ref loopEnd, loops, out front);
                rate = newRate; total = cut.Length / ch;
            }
            var adx = Encode(cut, ch, rate, loops ? loopStart : -1, loops ? loopEnd : -1, out int pad, front);
            // read back the way the Music Inspector reads ADX, and compare with the PSP's sound
            var back = Adx.Decode(adx, 0, adx.Length);
            if (back.Channels != ch || back.Rate != rate || back.Frames != total + pad) throw new Exception("read back with another length");
            if (loops && (back.LoopStart != loopStart + pad || back.LoopEnd != loopEnd + pad)) throw new Exception("read back with another loop");
            double sig = 0, err = 0;
            for (long i = 0; i < cut.Length; i++) { double a = cut[i], b = back.Samples[i + (long)pad * ch]; sig += a * a; err += (a - b) * (a - b); }
            double snr = err <= 0 ? 99 : sig <= 0 ? 99 : 10 * Math.Log10(sig / err);
            return new Result { Adx = adx, Snr = snr, Loops = loops, Channels = ch, Seconds = total / (double)rate };
        }

        /// <summary>FFmpeg's ATRAC3plus decoding, 16-bit samples, every frame (the delay still in front).</summary>
        static short[] Decode(byte[] riff, int ch)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "dlcimport_" + Guid.NewGuid().ToString("N") + ".at3");
            File.WriteAllBytes(tmp, riff);
            try
            {
                var psi = new ProcessStartInfo(FfmpegPath, "-v error -nostdin -i \"" + tmp + "\" -f s16le -acodec pcm_s16le -ac " + ch + " -")
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                using (var p = Process.Start(psi))
                {
                    var err = p.StandardError.ReadToEndAsync();
                    var ms = new MemoryStream();
                    p.StandardOutput.BaseStream.CopyTo(ms);
                    p.WaitForExit();
                    var bytes = ms.ToArray();
                    if (bytes.Length == 0) throw new Exception("FFmpeg read nothing: " + err.Result.Split('\n')[0].Trim());
                    var s = new short[bytes.Length / 2];
                    Buffer.BlockCopy(bytes, 0, s, 0, s.Length * 2);
                    return s;
                }
            }
            finally { try { File.Delete(tmp); } catch (Exception) { } }
        }

        /// <summary>
        /// The sound at another sample rate (a windowed sinc, 48 samples either side) and louder by gain. A looping one keeps its seam: the loop is a
        /// whole number of new samples (the rate bent by less than one part in a million for it), its start is put on a frame of 32 with a little
        /// silence in front (front, not always a whole sample, so it is done here and not in Encode), it ends where the loop does, and what the
        /// filter needs past the end is the loop's start again. Added 2026-12-24.
        /// </summary>
        static short[] Resample(short[] x, int ch, int rate, int newRate, double gain, ref int loopStart, ref int loopEnd, bool loops, out int front)
        {
            const int Half = 48, Phases = 2048;
            int n = x.Length / ch, ls = loopStart, le = loopEnd;
            double r = newRate / (double)rate, shift = 0;
            long count = (long)Math.Floor(n * r);
            front = 0;
            if (loops)
            {
                long len = (long)Math.Round((le - ls) * r);
                r = len / (double)(le - ls);
                long start = (long)Math.Ceiling(ls * r / 32) * 32;
                shift = start - ls * r;
                front = (int)Math.Round(shift);
                loopStart = (int)start; loopEnd = (int)(start + len);
                count = loopEnd;
            }
            double cut = Math.Min(1, r) * 0.98;                          // of the lower rate's half: nothing folds back
            var table = new double[(Phases + 1) * 2 * Half];
            for (int p = 0; p <= Phases; p++)
                for (int k = 0; k < 2 * Half; k++)
                {
                    double t = k - (Half - 1) - p / (double)Phases, w = t / Half;
                    double win = Math.Abs(w) >= 1 ? 0 : 0.42 + 0.5 * Math.Cos(Math.PI * w) + 0.08 * Math.Cos(2 * Math.PI * w);      // Blackman
                    double a = Math.PI * t * cut;
                    table[p * 2 * Half + k] = (Math.Abs(a) < 1e-12 ? 1 : Math.Sin(a) / a) * cut * win * gain;
                }
            var o = new short[count * ch];
            System.Threading.Tasks.Parallel.For(0, (int)((count + 0xFFFF) >> 16), part =>
            {
                for (long i = (long)part << 16; i < Math.Min(count, (long)(part + 1) << 16); i++)
                {
                    double at = (i - shift) / r, whole = Math.Floor(at), ph = (at - whole) * Phases;
                    int p = (int)ph; double q = ph - p;
                    for (int c = 0; c < ch; c++)
                    {
                        double s = 0;
                        for (int k = 0; k < 2 * Half; k++)
                        {
                            long m = (long)whole + k - (Half - 1);
                            if (loops && m >= le) m -= le - ls;
                            if (m < 0 || m >= n) continue;
                            s += x[m * ch + c] * (table[p * 2 * Half + k] * (1 - q) + table[(p + 1) * 2 * Half + k] * q);
                        }
                        o[i * ch + c] = (short)Math.Max(-32768, Math.Min(32767, Math.Round(s)));
                    }
                }
            });
            return o;
        }

        /// <summary>CRI ADX version 4, 4-bit, 500 Hz predictor. front: silence the sound already has in front for its loop (the header's count).</summary>
        public static byte[] Encode(short[] pcm, int ch, int rate, int loopStart, int loopEnd, out int pad, int front = 0)
        {
            bool loops = loopStart >= 0;
            pad = loops ? (32 - loopStart % 32) % 32 : 0;
            int total = pcm.Length / ch + pad;
            int nFrames = (total + 31) / 32, frameBytes = 18 * ch;
            int dataOff = 0x28;
            if (loops)
            {
                // the loop's first byte on 0x800 bytes: the header grows to fit (0x40 at least, for the loop fields and "(c)CRI")
                long startFrameAt = (long)((loopStart + pad) / 32) * frameBytes;
                dataOff = (int)((0x800 - (startFrameAt + 0x40) % 0x800) % 0x800) + 0x40;
            }
            var o = new MemoryStream();
            var h = new byte[dataOff];
            void Be16(int at, int v) { h[at] = (byte)(v >> 8); h[at + 1] = (byte)v; }
            void Be32(int at, long v) { h[at] = (byte)(v >> 24); h[at + 1] = (byte)(v >> 16); h[at + 2] = (byte)(v >> 8); h[at + 3] = (byte)v; }
            h[0] = 0x80; Be16(2, dataOff - 4); h[4] = 3; h[5] = 18; h[6] = 4; h[7] = (byte)ch;
            Be32(8, rate); Be32(12, total); Be16(16, 500); h[18] = 4; h[19] = 0;
            if (loops)
            {
                int ls = loopStart + pad, le = loopEnd + pad;
                Be16(0x20, pad + front); Be16(0x22, 1); Be32(0x24, 1);
                Be32(0x28, ls); Be32(0x2C, dataOff + (long)(ls / 32) * frameBytes);
                Be32(0x30, le); Be32(0x34, dataOff + (long)((le + 31) / 32) * frameBytes);
            }
            Encoding.ASCII.GetBytes("(c)CRI").CopyTo(h, dataOff - 6);
            o.Write(h, 0, h.Length);

            double a = Math.Sqrt(2) - Math.Cos(2 * Math.PI * 500 / rate), b = Math.Sqrt(2) - 1, c = (a - Math.Sqrt((a + b) * (a - b))) / b;
            int coef1 = (int)Math.Floor(c * 8192), coef2 = (int)Math.Floor(c * c * -4096);
            var h1 = new int[ch]; var h2 = new int[ch];
            var x = new int[32]; var q = new int[32]; var best = new int[32];
            var frame = new byte[18];
            for (int f = 0; f < nFrames; f++)
                for (int k = 0; k < ch; k++)
                {
                    for (int i = 0; i < 32; i++)
                    {
                        int n = f * 32 + i - pad;
                        if (loops && loopEnd == total - pad && n >= loopEnd) n = loopStart + (n - loopEnd) % (loopEnd - loopStart);      // the last frame filled with the loop's start: the predictor goes on into it (2026-12-24)
                        x[i] = n >= 0 && n < total - pad ? pcm[(long)n * ch + k] : 0;
                    }
                    // the scale: from the largest step the predictor misses, tried a little either side, the one that loses least
                    int p1 = h1[k], p2 = h2[k], maxRes = 0;
                    for (int i = 0; i < 32; i++) { int pr = (coef1 * p1 + coef2 * p2) >> 12; maxRes = Math.Max(maxRes, Math.Abs(x[i] - pr)); p2 = p1; p1 = x[i]; }
                    int s0 = Math.Max(1, (maxRes + 6) / 7);
                    long bestErr = long.MaxValue; int bestScale = s0, bh1 = 0, bh2 = 0;
                    foreach (double m in new[] { 0.7, 0.8, 0.9, 1.0, 1.1, 1.25, 1.5 })
                    {
                        int sc = Math.Max(1, Math.Min(8192, (int)Math.Round(s0 * m)));
                        int t1 = h1[k], t2 = h2[k]; long e = 0;
                        for (int i = 0; i < 32; i++)
                        {
                            int pr = (coef1 * t1 + coef2 * t2) >> 12;
                            int v = (int)Math.Round((x[i] - pr) / (double)sc);
                            if (v > 7) v = 7; else if (v < -8) v = -8;
                            int s = v * sc + pr;
                            if (s > 32767) s = 32767; else if (s < -32768) s = -32768;
                            q[i] = v; e += (long)(x[i] - s) * (x[i] - s);
                            t2 = t1; t1 = s;
                        }
                        if (e < bestErr) { bestErr = e; bestScale = sc; bh1 = t1; bh2 = t2; Array.Copy(q, best, 32); }
                    }
                    h1[k] = bh1; h2[k] = bh2;
                    frame[0] = (byte)((bestScale - 1) >> 8 & 0x1F); frame[1] = (byte)(bestScale - 1);
                    for (int i = 0; i < 16; i++) frame[2 + i] = (byte)((best[2 * i] & 15) << 4 | (best[2 * i + 1] & 15));
                    o.Write(frame, 0, 18);
                }
            // the end marker: 0x8001 and how many bytes follow it; a looping (streamed) sound is padded to 0x800 bytes, as the beta's music is
            long len = o.Length + 4;
            int rest = loops ? (int)((0x800 - len % 0x800) % 0x800) : 14;
            if (loops && rest < 14) rest += 0x800;
            o.WriteByte(0x80); o.WriteByte(0x01); o.WriteByte((byte)(rest >> 8)); o.WriteByte((byte)rest);
            o.Write(new byte[rest], 0, rest);
            return o.ToArray();
        }
    }
}
