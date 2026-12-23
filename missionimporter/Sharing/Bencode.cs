using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// Bencode (added 2026-12-22), BitTorrent's encoding: the DHT's messages (BEP 5) and the Level Editors' own TCP messages. A value is a
    /// byte string (byte[]), an integer (long), a list (List&lt;object&gt;) or a dictionary (SortedDictionary keyed by the key's bytes, so it
    /// encodes in the order BEP 3 asks). Decode reads untrusted bytes: it refuses anything deeper than 32, longer than its input, or with more
    /// than 100000 values, and never allocates more than the input holds.
    /// </summary>
    public static class Bencode
    {
        public sealed class Dict : SortedDictionary<string, object>
        {
            public Dict() : base(StringComparer.Ordinal) { }
            public byte[] Bytes(string k) => TryGetValue(k, out var v) ? v as byte[] : null;
            public string Str(string k) { var b = Bytes(k); return b == null ? null : Encoding.UTF8.GetString(b); }
            public long? Int(string k) => TryGetValue(k, out var v) && v is long l ? l : (long?)null;
            public Dict D(string k) => TryGetValue(k, out var v) ? v as Dict : null;
            public List<object> L(string k) => TryGetValue(k, out var v) ? v as List<object> : null;
            public Dict Set(string k, object v) { this[k] = v is string s ? Encoding.UTF8.GetBytes(s) : v is int i ? (long)i : v; return this; }
        }

        // keys are kept as Latin-1 strings so any byte string can be a key and sorts by its bytes
        static readonly Encoding Latin1 = Encoding.GetEncoding(28591);

        public static byte[] Encode(object v)
        {
            using (var o = new MemoryStream()) { Write(o, v); return o.ToArray(); }
        }

        static void Write(Stream o, object v)
        {
            switch (v)
            {
                case byte[] b: Ascii(o, b.Length + ":"); o.Write(b, 0, b.Length); break;
                case string s: Write(o, Encoding.UTF8.GetBytes(s)); break;
                case int i: Ascii(o, "i" + i + "e"); break;
                case long l: Ascii(o, "i" + l + "e"); break;
                case Dict d:
                    o.WriteByte((byte)'d');
                    foreach (var kv in d) { Write(o, Latin1.GetBytes(kv.Key)); Write(o, kv.Value); }
                    o.WriteByte((byte)'e');
                    break;
                case System.Collections.IEnumerable list:
                    o.WriteByte((byte)'l');
                    foreach (var x in list) Write(o, x);
                    o.WriteByte((byte)'e');
                    break;
                default: throw new ArgumentException("bencode can't hold " + (v?.GetType().Name ?? "null"));
            }
        }

        static void Ascii(Stream o, string s) { var b = Encoding.ASCII.GetBytes(s); o.Write(b, 0, b.Length); }

        /// <summary>A key in a Dict for a key given as bytes (the DHT's are ASCII, but any bytes are kept).</summary>
        public static string Key(byte[] b) => Latin1.GetString(b);

        /// <summary>Reads one value that fills the whole buffer; null when it is not bencode or breaks a limit.</summary>
        public static object Decode(byte[] b, int len = -1)
        {
            if (b == null) return null;
            if (len < 0) len = b.Length;
            try
            {
                var r = new Reader { B = b, End = len };
                var v = r.Value(0);
                return r.At == len ? v : null;
            }
            catch (FormatException) { return null; }
        }

        sealed class Reader
        {
            public byte[] B; public int At, End, Count;
            public object Value(int depth)
            {
                if (depth > 32 || ++Count > 100000 || At >= End) throw new FormatException();
                byte c = B[At];
                if (c == 'i')
                {
                    At++;
                    long n = Number('e');
                    return n;
                }
                if (c == 'l')
                {
                    At++;
                    var l = new List<object>();
                    while (Peek() != 'e') l.Add(Value(depth + 1));
                    At++;
                    return l;
                }
                if (c == 'd')
                {
                    At++;
                    var d = new Dict();
                    while (Peek() != 'e')
                    {
                        if (!(Value(depth + 1) is byte[] k)) throw new FormatException();
                        d[Latin1.GetString(k)] = Value(depth + 1);
                    }
                    At++;
                    return d;
                }
                if (c >= '0' && c <= '9')
                {
                    long n = Number(':');
                    if (n < 0 || n > End - At) throw new FormatException();
                    var s = new byte[n];
                    Buffer.BlockCopy(B, At, s, 0, (int)n);
                    At += (int)n;
                    return s;
                }
                throw new FormatException();
            }
            byte Peek() { if (At >= End) throw new FormatException(); return B[At]; }
            long Number(char stop)
            {
                bool neg = false; long n = 0; int digits = 0;
                if (Peek() == '-') { neg = true; At++; }
                while (Peek() != stop)
                {
                    byte c = B[At++];
                    if (c < '0' || c > '9' || ++digits > 18) throw new FormatException();
                    n = n * 10 + (c - '0');
                }
                At++;
                if (digits == 0) throw new FormatException();
                return neg ? -n : n;
            }
        }
    }
}
