using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace NpcViewer
{
    /// <summary>
    /// CRI ADX, the game's music and sound format: "80 00", the offset of "(c)CRI" (the samples start 4 bytes after it), encoding 3 (standard),
    /// 18-byte frames (a 13-bit scale, then 32 four-bit samples), channels, sample rate, total samples, the high-pass cutoff the predictor's
    /// two coefficients come from, the header version (3 or 4) and its flags (8 or 9: encrypted, which the beta never uses). Version 3 keeps its
    /// loop at 0x18 {flag, start sample, start byte, end sample}, version 4 at 0x24.
    /// </summary>
    sealed class Pcm
    {
        public short[] Samples;      // interleaved by channel
        public int Channels, Rate, LoopStart = -1, LoopEnd = -1;     // loop points in sample frames, -1: the sound doesn't loop
        public int Frames => Samples.Length / Channels;
    }

    static class Adx
    {
        public static bool Is(byte[] d, int at) { return at + 0x14 <= d.Length && d[at] == 0x80 && d[at + 1] == 0 && d[at + 4] == 3; }

        /// <summary>The header alone: channels, rate, length in sample frames (for the list, without decoding).</summary>
        public static (int Channels, int Rate, int Frames, bool Loops) Info(byte[] d, int at)
        {
            if (!Is(d, at)) return (0, 0, 0, false);
            return (d[at + 7], (int)Bin.Be32(d, at + 8), (int)Bin.Be32(d, at + 12), LoopOf(d, at).Start >= 0);
        }

        static (int Start, int End) LoopOf(byte[] d, int at)
        {
            int dataOff = Bin.Be16(d, at + 2) + 4, ver = d[at + 0x12];
            int f = ver == 3 ? 0x18 : ver == 4 ? 0x24 : -1;
            if (f < 0 || dataOff < f + 0x10 || at + f + 0x10 > d.Length) return (-1, -1);
            if (Bin.Be32(d, at + f) == 0) return (-1, -1);
            return ((int)Bin.Be32(d, at + f + 4), (int)Bin.Be32(d, at + f + 12));
        }

        public static Pcm Decode(byte[] d, int at, int len)
        {
            if (!Is(d, at)) throw new Exception("not an ADX sound");
            int dataOff = Bin.Be16(d, at + 2) + 4, block = d[at + 5], ch = d[at + 7];
            int rate = (int)Bin.Be32(d, at + 8), total = (int)Bin.Be32(d, at + 12), cutoff = Bin.Be16(d, at + 16);
            if ((d[at + 0x13] & 8) != 0) throw new Exception("this sound is locked (encrypted ADX)");
            if (d[at + 6] != 4 || block < 3 || ch < 1 || ch > 8) throw new Exception("an ADX layout the tool doesn't know");
            double a = Math.Sqrt(2) - Math.Cos(2 * Math.PI * cutoff / rate), b = Math.Sqrt(2) - 1, c = (a - Math.Sqrt((a + b) * (a - b))) / b;
            int coef1 = (int)Math.Floor(c * 8192), coef2 = (int)Math.Floor(c * c * -4096);
            int per = (block - 2) * 2;
            var outp = new short[(long)total * ch];
            var h1 = new int[ch]; var h2 = new int[ch];
            int p = at + dataOff, end = Math.Min(d.Length, at + len);
            for (int fr = 0; fr * per < total; fr++)
                for (int k = 0; k < ch; k++, p += block)
                {
                    if (p + block > end) goto done;
                    int scale = (Bin.Be16(d, p) & 0x1FFF) + 1;
                    for (int i = 0; i < per; i++)
                    {
                        int by = d[p + 2 + (i >> 1)];
                        int nib = (i & 1) == 0 ? by >> 4 : by & 15;
                        if (nib >= 8) nib -= 16;
                        int s = nib * scale + ((coef1 * h1[k] + coef2 * h2[k]) >> 12);
                        if (s > 32767) s = 32767; else if (s < -32768) s = -32768;
                        h2[k] = h1[k]; h1[k] = s;
                        int idx = fr * per + i;
                        if (idx < total) outp[(long)idx * ch + k] = (short)s;
                    }
                }
            done:
            var pcm = new Pcm { Samples = outp, Channels = ch, Rate = rate };
            var (ls, le) = LoopOf(d, at);
            if (ls >= 0 && ls < total) { pcm.LoopStart = ls; pcm.LoopEnd = le > ls && le <= total ? le : total; }
            return pcm;
        }

        /// <summary>The PCM as a .wav file.</summary>
        public static byte[] Wav(Pcm p)
        {
            int bytes = p.Samples.Length * 2;
            var w = new byte[44 + bytes];
            void S(int o, string s) { Encoding.ASCII.GetBytes(s).CopyTo(w, o); }
            void I(int o, int v) { BitConverter.GetBytes(v).CopyTo(w, o); }
            void H(int o, int v) { BitConverter.GetBytes((short)v).CopyTo(w, o); }
            S(0, "RIFF"); I(4, 36 + bytes); S(8, "WAVE"); S(12, "fmt "); I(16, 16); H(20, 1); H(22, p.Channels); I(24, p.Rate);
            I(28, p.Rate * p.Channels * 2); H(32, p.Channels * 2); H(34, 16); S(36, "data"); I(40, bytes);
            Buffer.BlockCopy(p.Samples, 0, w, 44, bytes);
            return w;
        }
    }

    /// <summary>
    /// CRI's @UTF tables (big-endian), which a sound set (.csb) is made of: "@UTF", size, then from +8: version, where the rows start, the
    /// strings, the data and the table's name, the column count, a row's width and the row count; each column is a flag byte (0x10 name only,
    /// 0x30 one value for every row, 0x50 a value per row; low nibble: the type) and its name.
    /// </summary>
    sealed class Utf
    {
        public string Name;
        public List<Dictionary<string, object>> Rows = new List<Dictionary<string, object>>();

        public static Utf Read(byte[] d, int o)
        {
            if (o < 0 || o + 0x20 > d.Length || Encoding.ASCII.GetString(d, o, 4) != "@UTF") throw new Exception("not a CRI table");
            int b = o + 8;
            int rowsOff = Bin.Be16(d, b + 2), strOff = (int)Bin.Be32(d, b + 4), dataOff = (int)Bin.Be32(d, b + 8), nameOff = (int)Bin.Be32(d, b + 12);
            int ncol = Bin.Be16(d, b + 16), width = Bin.Be16(d, b + 18), nrow = (int)Bin.Be32(d, b + 20);
            string Str(uint off)
            {
                int s = b + strOff + (int)off, e = s;
                while (e < d.Length && d[e] != 0) e++;
                return Encoding.ASCII.GetString(d, s, e - s);
            }
            object Val(int t, ref int p)
            {
                object v;
                switch (t)
                {
                    case 0: case 1: v = (int)d[p]; p += 1; break;
                    case 2: case 3: v = (int)Bin.Be16(d, p); p += 2; break;
                    case 4: case 5: v = (long)Bin.Be32(d, p); p += 4; break;
                    case 6: case 7: v = (long)Bin.Be32(d, p + 4); p += 8; break;
                    case 8: v = Bin.BeF(d, p); p += 4; break;
                    case 0xA: v = Str(Bin.Be32(d, p)); p += 4; break;
                    case 0xB: v = new Blob { At = b + dataOff + (int)Bin.Be32(d, p), Size = (int)Bin.Be32(d, p + 4) }; p += 8; break;
                    default: throw new Exception("a CRI table column type the tool doesn't know");
                }
                return v;
            }
            var cols = new List<(string Name, int Store, int Type, object Value)>();
            int q = b + 24;
            for (int i = 0; i < ncol; i++)
            {
                int fl = d[q];
                string n = Str(Bin.Be32(d, q + 1));
                q += 5;
                object cv = null;
                if ((fl & 0xF0) == 0x30) cv = Val(fl & 15, ref q);
                cols.Add((n, fl & 0xF0, fl & 15, cv));
            }
            var t = new Utf { Name = Str((uint)nameOff) };
            for (int r = 0; r < nrow; r++)
            {
                int p = b + rowsOff + r * width;
                var row = new Dictionary<string, object>();
                foreach (var c in cols)
                    row[c.Name] = c.Store == 0x50 ? Val(c.Type, ref p) : c.Value;
                t.Rows.Add(row);
            }
            return t;
        }

        public static string S(Dictionary<string, object> r, string k) { return r.TryGetValue(k, out var v) && v is string s ? s : ""; }
        public static long N(Dictionary<string, object> r, string k) { return r.TryGetValue(k, out var v) && v != null && !(v is string) && !(v is Blob) ? Convert.ToInt64(v) : 0; }
        public static Blob B(Dictionary<string, object> r, string k) { return r.TryGetValue(k, out var v) ? v as Blob : null; }
    }

    sealed class Blob { public int At, Size; }

    /// <summary>
    /// A sound set (.csb): its TBLCSB table names the CUE table (what the game asks for by name), SYNTH (each cue's settings and the sound
    /// element it plays, lnkname) and SOUND_ELEMENT (name, fmt 0 = ADX, the sound as an AAX table of ADX parts: one row per part, lpflg 1 on the
    /// part that loops).
    /// </summary>
    static class Csb
    {
        public sealed class Element
        {
            public string Name;                         // the element's own name, without ".aif"
            public List<string> Cues = new List<string>();  // the names the game plays it by
            public string Folder = "";                  // the synth's folder, e.g. TECHNIC_PC or BOSS_PC/B04_AGANA
            public Blob Data;
            public int Format, Channels, Rate;
            public bool Streamed;
        }

        public static List<Element> Read(byte[] d, int at)
        {
            var top = Utf.Read(d, at);
            Utf Part(string name)
            {
                foreach (var r in top.Rows)
                    if (Utf.S(r, "name") == name && Utf.B(r, "utf") is Blob bl && bl.Size > 0) return Utf.Read(d, bl.At);
                return null;
            }
            var els = new List<Element>();
            var byName = new Dictionary<string, Element>(StringComparer.OrdinalIgnoreCase);
            var sdl = Part("SOUND_ELEMENT");
            if (sdl == null) return els;
            foreach (var r in sdl.Rows)
            {
                var e = new Element { Name = Utf.S(r, "name"), Data = Utf.B(r, "data"), Format = (int)Utf.N(r, "fmt"), Channels = (int)Utf.N(r, "nch"),
                    Rate = (int)Utf.N(r, "sfreq"), Streamed = Utf.N(r, "stmflg") != 0 };
                if (e.Name.EndsWith(".aif")) e.Name = e.Name.Substring(0, e.Name.Length - 4);
                els.Add(e);
                byName[e.Name] = e;
            }
            var synths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var syn = Part("SYNTH");
            if (syn != null)
                foreach (var r in syn.Rows) synths[Utf.S(r, "synname")] = Utf.S(r, "lnkname");
            var cue = Part("CUE");
            if (cue != null)
                foreach (var r in cue.Rows)
                {
                    string cn = Utf.S(r, "name"), sp = Utf.S(r, "synth");
                    string link = synths.TryGetValue(sp, out var l) ? l : "";
                    foreach (var one in link.Split(new[] { '\n', '\0' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string en = one.EndsWith(".aif") ? one.Substring(0, one.Length - 4) : one;
                        if (byName.TryGetValue(en, out var e))
                        {
                            if (!e.Cues.Contains(cn)) e.Cues.Add(cn);
                            if (e.Folder == "" && sp.StartsWith("Synth/"))
                            {
                                var parts = sp.Substring(6).Split('/');
                                e.Folder = string.Join("/", parts, 0, Math.Max(1, parts.Length - 1));
                            }
                        }
                    }
                    if (byName.TryGetValue(cn, out var same) && !same.Cues.Contains(cn)) same.Cues.Add(cn);
                }
            return els;
        }

        /// <summary>An element's sound: its AAX parts decoded and joined; the part marked lpflg is where it loops.</summary>
        public static Pcm Decode(byte[] d, Element e)
        {
            if (e.Data == null || e.Data.Size == 0) throw new Exception(e.Streamed ? "this sound streams from a file the beta doesn't have" : "this sound has no data");
            if (Adx.Is(d, e.Data.At)) return Adx.Decode(d, e.Data.At, e.Data.Size);
            var aax = Utf.Read(d, e.Data.At);
            var parts = new List<(Pcm P, bool Loop)>();
            foreach (var r in aax.Rows)
            {
                var bl = Utf.B(r, "data");
                if (bl == null || bl.Size == 0) continue;
                parts.Add((Adx.Decode(d, bl.At, bl.Size), Utf.N(r, "lpflg") != 0));
            }
            if (parts.Count == 0) throw new Exception("this sound has no parts");
            int ch = parts[0].P.Channels;
            var all = new List<short>();
            int ls = -1, le = -1;
            foreach (var (p, loop) in parts)
            {
                if (p.Channels != ch) continue;
                if (loop && ls < 0) ls = all.Count / ch;
                all.AddRange(p.Samples);
                if (loop) le = all.Count / ch;
            }
            var pcm = new Pcm { Samples = all.ToArray(), Channels = ch, Rate = parts[0].P.Rate, LoopStart = ls, LoopEnd = le };
            if (parts.Count == 1 && parts[0].P.LoopStart >= 0) { pcm.LoopStart = parts[0].P.LoopStart; pcm.LoopEnd = parts[0].P.LoopEnd; }
            return pcm;
        }

        /// <summary>An element's length in sample frames, from its ADX headers alone.</summary>
        public static int Frames(byte[] d, Element e)
        {
            try
            {
                if (e.Data == null || e.Data.Size == 0) return 0;
                if (Adx.Is(d, e.Data.At)) return Adx.Info(d, e.Data.At).Frames;
                int n = 0;
                foreach (var r in Utf.Read(d, e.Data.At).Rows)
                    if (Utf.B(r, "data") is Blob bl && bl.Size > 0) { var i = Adx.Info(d, bl.At); n += i.Frames; if (e.Rate == 0) e.Rate = i.Rate; }
                return n;
            }
            catch (Exception) { return 0; }
        }
    }

    /// <summary>Plays PCM through Windows' own wave output (winmm): one buffer up to the loop's end, then the loop part repeated.</summary>
    sealed class Player : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct WaveFormat { public short Tag, Channels; public int Rate, BytesPerSec; public short Align, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)]
        struct WaveHdr { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        struct MmTime { public int Type, U, Pad; }
        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, ref WaveFormat f, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutGetPosition(IntPtr h, ref MmTime t, int size);
        [DllImport("winmm.dll")] static extern int waveOutSetVolume(IntPtr h, uint v);
        const int BeginLoop = 4, EndLoop = 8, Done = 1, TimeBytes = 4;

        IntPtr dev;
        readonly List<(IntPtr Hdr, GCHandle Pin)> bufs = new List<(IntPtr, GCHandle)>();
        Pcm pcm;
        int from, firstLen, loopLen, align;
        bool looping;
        public bool Playing { get; private set; }
        public float Volume = 0.8f;

        /// <summary>Starts at sample frame start; with loop and a loop in the sound, plays until stopped.</summary>
        public void Play(Pcm p, int start, bool loop)
        {
            Stop();
            pcm = p;
            align = p.Channels * 2;
            looping = loop && p.LoopStart >= 0 && p.LoopEnd > p.LoopStart;
            if (!looping && start >= p.Frames) return;
            if (looping && start >= p.LoopEnd) start = p.LoopStart;
            from = start;
            var f = new WaveFormat { Tag = 1, Channels = (short)p.Channels, Rate = p.Rate, BytesPerSec = p.Rate * align, Align = (short)align, Bits = 16 };
            if (waveOutOpen(out dev, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0) { dev = IntPtr.Zero; throw new Exception("Windows couldn't open the sound output"); }
            SetVolume(Volume);
            int end = looping ? p.LoopEnd : p.Frames;
            firstLen = end - start;
            Add(start, firstLen, false);
            if (looping) { loopLen = p.LoopEnd - p.LoopStart; Add(p.LoopStart, loopLen, true); }
            Playing = true;
        }

        void Add(int frame, int frames, bool loop)
        {
            if (frames <= 0) return;
            var chunk = new short[frames * pcm.Channels];
            Array.Copy(pcm.Samples, (long)frame * pcm.Channels, chunk, 0, chunk.Length);
            var pin = GCHandle.Alloc(chunk, GCHandleType.Pinned);
            var h = new WaveHdr { Data = pin.AddrOfPinnedObject(), Length = chunk.Length * 2, Flags = loop ? BeginLoop | EndLoop : 0, Loops = loop ? int.MaxValue : 0 };
            IntPtr hp = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WaveHdr)));
            Marshal.StructureToPtr(h, hp, false);
            waveOutPrepareHeader(dev, hp, Marshal.SizeOf(typeof(WaveHdr)));
            waveOutWrite(dev, hp, Marshal.SizeOf(typeof(WaveHdr)));
            bufs.Add((hp, pin));
        }

        public void SetVolume(float v)
        {
            Volume = v;
            if (dev == IntPtr.Zero) return;
            uint x = (uint)(Math.Max(0, Math.Min(1, v)) * 0xFFFF);
            waveOutSetVolume(dev, x | x << 16);
        }

        /// <summary>The sample frame playing now, or -1 once it has finished.</summary>
        public int Position()
        {
            if (!Playing || dev == IntPtr.Zero) return -1;
            if (!looping && bufs.Count > 0 && (Marshal.ReadInt32(bufs[bufs.Count - 1].Hdr, IntPtr.Size + 8 + IntPtr.Size) & Done) != 0) { Stop(); return -1; }
            var t = new MmTime { Type = TimeBytes };
            waveOutGetPosition(dev, ref t, Marshal.SizeOf(typeof(MmTime)));
            long played = (uint)t.U / align;
            if (played < firstLen) return from + (int)played;
            if (!looping) return Math.Min(pcm.Frames - 1, from + (int)played);
            return pcm.LoopStart + (int)((played - firstLen) % Math.Max(1, loopLen));
        }

        public void Stop()
        {
            Playing = false;
            if (dev == IntPtr.Zero) return;
            waveOutReset(dev);
            foreach (var (hp, pin) in bufs)
            {
                waveOutUnprepareHeader(dev, hp, Marshal.SizeOf(typeof(WaveHdr)));
                Marshal.FreeHGlobal(hp);
                pin.Free();
            }
            bufs.Clear();
            waveOutClose(dev);
            dev = IntPtr.Zero;
        }

        public void Dispose() { Stop(); }
    }
}
