using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// The Level Editors' own TCP protocol for mission sharing (added 2026-12-22). Each side first sends the 8 bytes "PSUMSH01"; then the
    /// asker sends requests and the other answers, one at a time, each a frame: u32 length (little-endian) and a bencoded dictionary.
    /// A request is {q: what, a: {...}}; an answer {r: {...}} or {e: "why not"}. What can be asked:
    ///   hello   {id: 20 bytes, port}         -> {id, port, cv: the catalog's version}
    ///   catalog                             -> {packs: [{m: signed manifest, s: signature, root: SHA-256 of its chunk hashes}]}
    ///   image   {id}                        -> {img: the map image's JPEG}
    ///   hashes  {id}                        -> {h: each 64 KB chunk's SHA-256, one after another}
    ///   chunk   {id, i}                     -> {b: that chunk's bytes}
    ///   peers                               -> {p: compact addresses (6 bytes each) of other editors it knows}
    /// Votes (added 2026-12-26; an editor from before answers "unknown request" and is not asked again):
    ///   ratings                             -> {d: each mission's id (16 bytes) and its votes' digest (8), q: how far its votes are counted, vv: their number in the hello}
    ///   votes   {m: ids (16) with q (4)}    -> {n: missions answered, v: [{b: signed vote, s: signature}] that came in after q}
    ///   give    {b, s}                      -> {ok}   the asker's own vote, for an editor that can't call it
    /// Frames are 8 MB at most and every read has a timeout; whoever receives checks what it gets (SharedPack.Verify, the hashes) itself.
    /// </summary>
    public sealed class PeerLink : IPeerLink
    {
        public static readonly byte[] Magic = Encoding.ASCII.GetBytes("PSUMSH01");
        public const int MaxFrame = 8 << 20;
        readonly TcpClient tcp;
        readonly NetworkStream s;
        public readonly IPEndPoint To;
        public byte[] TheirId { get; private set; }
        public int TheirPort;
        public long TheirCv { get; private set; }

        PeerLink(TcpClient c, IPEndPoint to) { tcp = c; s = c.GetStream(); To = to; }

        /// <summary>Connects (5 seconds at most), swaps the magic and says hello; throws when the other end is not a Level Editor.</summary>
        public static PeerLink Open(IPEndPoint to, byte[] myId, int myPort, int timeoutMs = 5000)
        {
            if (Net.LoopbackIsFar && IPAddress.IsLoopback(to.Address)) throw new IOException("its port is closed (a check)");
            var c = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true, ReceiveTimeout = 15000, SendTimeout = 15000 };
            try
            {
                var ar = c.BeginConnect(to.Address, to.Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) throw new IOException("no answer from " + to);
                c.EndConnect(ar);
                var l = new PeerLink(c, to);
                l.s.Write(Magic, 0, Magic.Length);
                var m = ReadExact(l.s, Magic.Length);
                if (!m.SequenceEqual(Magic)) throw new IOException(to + " is not a Level Editor");
                var r = l.Ask("hello", new Bencode.Dict().Set("id", myId).Set("port", myPort), 4096);
                l.TheirId = r.Bytes("id"); l.TheirPort = (int)(r.Int("port") ?? 0); l.TheirCv = r.Int("cv") ?? 0;
                if (l.TheirId == null || l.TheirId.Length != 20) throw new IOException(to + " gave no id");
                return l;
            }
            catch { c.Close(); throw; }
        }

        public Bencode.Dict Ask(string q, Bencode.Dict a = null, int maxBytes = MaxFrame)
        {
            Write(s, new Bencode.Dict().Set("q", q).Set("a", a ?? new Bencode.Dict()));
            var d = Read(s, maxBytes) ?? throw new IOException(To + " sent something that isn't a message");
            var e = d.Str("e");
            if (e != null) throw new IOException(To + " said: " + (e.Length > 200 ? e.Substring(0, 200) : e));
            return d.D("r") ?? throw new IOException(To + " sent no answer");
        }

        internal static byte[] ReadExact(Stream s, int n)
        {
            var b = new byte[n];
            int got = 0, k;
            while (got < n && (k = s.Read(b, got, n - got)) > 0) got += k;
            if (got < n) throw new IOException("the connection closed");
            return b;
        }

        internal static void Write(Stream s, Bencode.Dict d)
        {
            var b = Bencode.Encode(d);
            var o = new byte[4 + b.Length];
            BitConverter.GetBytes(b.Length).CopyTo(o, 0);
            b.CopyTo(o, 4);
            s.Write(o, 0, o.Length);
        }

        internal static Bencode.Dict Read(Stream s, int maxBytes)
        {
            int len = BitConverter.ToInt32(ReadExact(s, 4), 0);
            if (len <= 0 || len > maxBytes || len > MaxFrame) throw new IOException("a message too big (" + len + " bytes)");
            return Bencode.Decode(ReadExact(s, len)) as Bencode.Dict;
        }

        public void Dispose() { try { tcp.Close(); } catch { } }
    }
}
