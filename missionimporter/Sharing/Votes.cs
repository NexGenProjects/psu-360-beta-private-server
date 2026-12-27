using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// One player's word on one shared mission (added 2026-12-26: 'lets incorporate a voting system'): I got it, and I give it that many stars
    /// (0: none). Signed with the player's profile key, as packs are (CreatorKey), so whoever passes it on can't change it. What is signed is a
    /// bencoded dictionary with these fields and no other: k the public key, m the mission (SharedPack.MissionId), n the profile name (only
    /// when the player wants it shown), s the stars, t "psuvote1", v the pack's id (which version it was), w when, in Unix seconds.
    /// </summary>
    public sealed class Vote
    {
        public const string Kind = "psuvote1";
        public const int MaxBody = 320, MaxSig = 80;
        public byte[] Body, Sig, Key; public string Mission, Version, Voter, Name; public int Stars; public long When;
        /// <summary>When this PC first had it (not signed, never sent) and its place in the order things came in, for editors that ask what is new.</summary>
        public DateTime Seen; public uint Seq;
        /// <summary>The first 8 bytes of the signed bytes' SHA-256.</summary>
        public byte[] Tag;
        public DateTime At => new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(When);

        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public static long Unix(DateTime utc) => (long)(utc - Epoch).TotalSeconds;

        public static byte[] Unhex(string s)
        {
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(2 * i, 2), 16);
            return b;
        }

        public static Vote Make(CngKey k, string mission, string version, int stars, DateTime when, string name)
        {
            var d = new Bencode.Dict().Set("t", Kind).Set("k", CreatorKey.PublicBlob(k)).Set("m", Unhex(mission)).Set("v", Unhex(version)).Set("s", stars).Set("w", Unix(when));
            if (!string.IsNullOrWhiteSpace(name)) d.Set("n", name);
            byte[] body = Bencode.Encode(d);
            return Read(body, CreatorKey.Sign(k, body)) ?? throw new InvalidOperationException("that rating can't be written");
        }

        /// <summary>The fields of signed bytes, or null when they aren't exactly those of a vote. The signature is not looked at yet (Good).</summary>
        public static Vote Read(byte[] body, byte[] sig)
        {
            if (body == null || sig == null || body.Length == 0 || body.Length > MaxBody || sig.Length == 0 || sig.Length > MaxSig) return null;
            if (!(Bencode.Decode(body) is Bencode.Dict d) || d.Str("t") != Kind) return null;
            byte[] k = d.Bytes("k"), m = d.Bytes("m"), v = d.Bytes("v");
            long stars = d.Int("s") ?? -1, when = d.Int("w") ?? -1;
            string name = d.Str("n");
            if (k == null || k.Length != 72 || m == null || m.Length != 16 || v == null || v.Length != 32 || stars < 0 || stars > 5 || when < 0 || when > 253402300799L) return null;
            if (d.Count != (name == null ? 6 : 7) || !Bencode.Encode(d).SequenceEqual(body)) return null;      // nothing else travels in it
            if (name != null && (name.Length == 0 || name.Length > 32 || name.Any(c => char.IsControl(c) || char.IsSurrogate(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format))) return null;
            using (var h = SHA256.Create())
                return new Vote { Body = body, Sig = sig, Key = k, Mission = Dht.Hex(m), Version = Dht.Hex(v), Stars = (int)stars, When = when, Name = name, Voter = CreatorKey.Fingerprint(k), Tag = h.ComputeHash(body).Take(8).ToArray() };
        }

        /// <summary>A profile name as Read lets it through; null when nothing is left of it.</summary>
        public static string Clean(string name)
        {
            var s = new string((name ?? "").Where(c => !char.IsControl(c) && !char.IsSurrogate(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
            return s.Length == 0 ? null : s.Length > 32 ? s.Substring(0, 32) : s;
        }

        public bool Good() => CreatorKey.Verify(Key, Body, Sig);
    }

    /// <summary>
    /// The votes this editor knows, its own and those that came from others (added 2026-12-26), kept in ratings.dat beside the packs. One per
    /// player and mission: the newest signed date counts. Take checks each that comes in; Of gives a mission's numbers. How they travel is
    /// PeerService's (AskVotes); why the limits are what they are is in MODLOG ("Mission Explorer Online: stars").
    /// </summary>
    public sealed class Votes
    {
        public const int PerMission = 500, MostMissions = 2000, Most = 20000, AnHour = 1000, AnHourAll = 4000, BadOnes = 5;
        /// <summary>Days after which a voter's key is no longer new to this editor.</summary>
        public const int Settled = 14;
        const double Prior = 3, PriorWeight = 5, NewWeight = .5, NewMost = 5;

        /// <summary>A mission's numbers. Spread[0] is one star, Spread[4] five. Score only sorts; what is shown is the plain Average.</summary>
        public sealed class Tally
        {
            public int Downloads, Count, NewVoters; public int[] Spread = new int[5]; public double Average, Score = Prior; public bool Full; public Vote Mine;
            public List<Vote> Rated = new List<Vote>();
        }

        public enum Result { New, Replaced, Same, Older, Future, Own, Blocked, Bad, Unknown, Full, TooMany }

        sealed class Row
        {
            public string Id; public DateTime First; public Dictionary<string, Vote> By = new Dictionary<string, Vote>();
            public byte[] Digest; public Tally Tally; public DateTime TallyAt;
            public void Stale() { Digest = null; Tally = null; }
        }

        readonly object sync = new object();
        readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
        readonly Dictionary<string, DateTime> voters = new Dictionary<string, DateTime>();      // each voter's key and when this PC first had a vote of it
        readonly string path;
        HashSet<string> blocked = new HashSet<string>(), makers = new HashSet<string>(), mine = new HashSet<string>();
        int trustStamp = -1, all;
        uint seq = 1;
        byte[] tag;
        bool unsaved; DateTime savedAt = DateTime.UtcNow;
        /// <summary>The time, for the checks to move.</summary>
        internal Func<DateTime> Now = () => DateTime.UtcNow;

        public Votes(string folder)
        {
            path = folder == null ? null : Path.Combine(folder, "ratings.dat");
            Load();
        }

        public int Count { get { lock (sync) return all; } }
        public uint Seq { get { lock (sync) return seq; } }

        /// <summary>Who is blocked, who made missions taken in here and which keys are this PC's, read again when that changed.</summary>
        void Trusted()
        {
            if (trustStamp == Trust.Stamp) return;
            trustStamp = Trust.Stamp;
            var t = Trust.Load().Where(r => r.Fingerprint != null).ToList();
            blocked = new HashSet<string>(t.Where(r => r.Blocked).Select(r => r.Fingerprint));
            makers = new HashSet<string>(t.Where(r => !r.Blocked).Select(r => r.Fingerprint));
            mine = new HashSet<string>(t.Where(r => r.Mine).Select(r => r.Fingerprint));
            foreach (var r in rows.Values) r.Stale();
            tag = null;
        }

        bool Known(string voter, DateTime now) => makers.Contains(voter) || voters.TryGetValue(voter, out var first) && (now - first).TotalDays >= Settled;

        // ---------------- taking them in
        /// <summary>
        /// A vote that came from somewhere. owner: the fingerprint of the mission's maker, null when the mission isn't known here. allow is asked once,
        /// just before the signature is checked (the slow part), and only for votes that would be kept. own: made on this PC just now.
        /// </summary>
        public Result Take(Vote v, string owner, Func<bool> allow = null, bool own = false)
        {
            if (v == null) return Result.Bad;
            if (owner == null) return Result.Unknown;
            var now = Now();
            lock (sync)
            {
                Trusted();
                var r = Judge(v, owner, now, own);
                if (r != Result.New && r != Result.Replaced) return r;
            }
            if (allow != null && !allow()) return Result.TooMany;
            if (!v.Good()) return Result.Bad;
            lock (sync)
            {
                Trusted();
                var r = Judge(v, owner, now, own);      // again: another editor may have brought it meanwhile
                if (r != Result.New && r != Result.Replaced) return r;
                if (!rows.TryGetValue(v.Mission, out var row)) rows[v.Mission] = row = new Row { Id = v.Mission, First = now };
                if (row.By.TryGetValue(v.Voter, out var was)) v.Seen = was.Seen;
                else
                {
                    if (row.By.Count >= PerMission) Drop(row, Newest(row));
                    v.Seen = now; all++;
                }
                Put(row, v);
                if (all > Most || rows.Count > MostMissions) Shrink(row);
                return r;
            }
        }

        Result Judge(Vote v, string owner, DateTime now, bool own)
        {
            if (rows.TryGetValue(v.Mission, out var row) && row.By.TryGetValue(v.Voter, out var was))
            {
                if (was.Tag.SequenceEqual(v.Tag)) return Result.Same;
                // the newer date; of two with one date the same one everywhere, so all editors end up alike
                if (!own && (v.When < was.When || v.When == was.When && Dht.Hex(v.Tag).CompareTo(Dht.Hex(was.Tag)) < 0)) return Result.Older;
            }
            else was = null;
            if (v.When > Vote.Unix(now.AddMinutes(10))) return Result.Future;
            if (v.Voter == owner) return Result.Own;
            if (blocked.Contains(v.Voter) || blocked.Contains(owner)) return Result.Blocked;
            if (was == null && row != null && row.By.Count >= PerMission && !own)
            {
                // full: only a voter known longer than the newest one there takes that one's place
                var last = Newest(row);
                var mineSince = Known(v.Voter, now) ? DateTime.MinValue : voters.TryGetValue(v.Voter, out var f) ? f : now;
                if (last == null || mineSince >= Since(last, now)) return Result.Full;
            }
            return was != null ? Result.Replaced : Result.New;
        }

        DateTime Since(Vote v, DateTime now) => makers.Contains(v.Voter) ? DateTime.MinValue : voters.TryGetValue(v.Voter, out var f) ? f : v.Seen;
        Vote Newest(Row row) { var now = Now(); return row.By.Values.Where(v => !mine.Contains(v.Voter)).OrderByDescending(v => Since(v, now)).ThenByDescending(v => v.Seq).FirstOrDefault(); }

        void Put(Row row, Vote v)
        {
            v.Seq = ++seq;
            row.By[v.Voter] = v;
            if (!voters.TryGetValue(v.Voter, out var f) || v.Seen < f) voters[v.Voter] = v.Seen;
            row.Stale(); tag = null; unsaved = true;
        }

        void Drop(Row row, Vote v) { if (v != null && row.By.Remove(v.Voter)) { all--; row.Stale(); tag = null; unsaved = true; } }

        /// <summary>Over a limit: whole missions go, those with the fewest voters known long first, the newest of them first; never one the player voted on.</summary>
        void Shrink(Row keep)
        {
            var now = Now();
            foreach (var r in rows.Values.Where(r => r != keep && !r.By.Keys.Any(mine.Contains)).OrderBy(r => r.By.Keys.Count(k => Known(k, now))).ThenByDescending(r => r.First).ToList())
            {
                if (all <= Most * 95 / 100 && rows.Count <= MostMissions * 95 / 100) return;
                all -= r.By.Count; rows.Remove(r.Id); tag = null; unsaved = true;
            }
        }

        // ---------------- strangers' share of this PC's time
        DateTime hour = DateTime.MinValue; int hourAll;
        readonly Dictionary<string, int> hourly = new Dictionary<string, int>(), badly = new Dictionary<string, int>();
        void Hour() { var now = Now(); if ((now - hour).TotalHours >= 1 || now < hour) { hour = now; hourAll = 0; hourly.Clear(); badly.Clear(); } }

        /// <summary>One more new vote from this address: false when it, or all of them together, brought enough for this hour.</summary>
        public bool Allow(string address)
        {
            lock (hourly)
            {
                Hour();
                hourly.TryGetValue(address, out int n);
                if (n >= AnHour || hourAll >= AnHourAll) return false;
                hourly[address] = n + 1; hourAll++;
                return true;
            }
        }
        public void Badly(string address) { lock (hourly) { Hour(); badly.TryGetValue(address, out int n); badly[address] = n + 1; } }
        /// <summary>An address that sent votes nobody signed: its votes are left alone until the hour is over (its missions aren't).</summary>
        public bool Ignored(string address) { lock (hourly) { Hour(); return badly.TryGetValue(address, out int n) && n >= BadOnes; } }

        // ---------------- the player's own
        /// <summary>Why the player can't rate this mission, in plain words; null when they can.</summary>
        public static string WhyNot(SharedPack p, bool setUp, bool profile)
        {
            var s = Trust.Of(p.Creator, p.Fingerprint);
            return s == Trust.Status.Mine ? "This is your own mission: other players rate it."
                : s == Trust.Status.Blocked ? "You blocked its maker."
                : !profile ? Trust.NoProfile
                : !setUp ? "Get and set it up first. Then you can rate it here." : null;
        }

        /// <summary>The player's own vote, signed and kept: stars 1 to 5, or 0 for only having got it (or to take the stars back).</summary>
        public Vote Rate(SharedPack p, int stars, XeniaProfile who, bool showName)
        {
            if (who == null) throw new InvalidOperationException(Trust.NoProfile);
            var k = CreatorKey.For(who);
            string print = CreatorKey.Fingerprint(CreatorKey.PublicBlob(k));
            if (print == p.Fingerprint || Trust.Of(p.Creator, p.Fingerprint) == Trust.Status.Mine) throw new InvalidOperationException("this is your own mission");
            if (!Trust.Load().Any(r => r.Fingerprint == print && r.Mine)) Trust.Note(who.Gamertag, who.Xuid, print, mine: true);
            var had = MineOf(p.MissionId);
            if (had != null && had.Voter != print) throw new InvalidOperationException("you rated it already with another profile of this PC");
            string name = showName && stars > 0 ? Vote.Clean(who.Gamertag) : null;
            var v = Vote.Make(k, p.MissionId, p.Id, stars, Later(had), name);
            var r = Take(v, p.Fingerprint, own: true);
            if (r != Result.New && r != Result.Replaced && r != Result.Same) throw new InvalidOperationException("the rating wasn't kept (" + r + ")");
            Save();
            return v;
        }

        /// <summary>The player's name put beside the stars given so far, or taken off them: each is signed again with a newer date.</summary>
        public int Rename(XeniaProfile who, bool showName)
        {
            var k = CreatorKey.For(who);
            string print = CreatorKey.Fingerprint(CreatorKey.PublicBlob(k)), name = showName ? Vote.Clean(who.Gamertag) : null;
            int n = 0;
            foreach (var v in AllMine().Where(v => v.Voter == print && v.Stars > 0 && v.Name != name))
                if (Take(Vote.Make(k, v.Mission, v.Version, v.Stars, Later(v), name), "", own: true) == Result.Replaced) n++;
            Save();
            return n;
        }

        /// <summary>Now, or a second after a vote of the last minutes, so the new one counts as newer.</summary>
        DateTime Later(Vote had) { var now = Now(); return had != null && had.When >= Vote.Unix(now) && had.When <= Vote.Unix(now.AddMinutes(10)) ? had.At.AddSeconds(1) : now; }

        public Vote MineOf(string mission) { lock (sync) { Trusted(); return rows.TryGetValue(mission, out var r) ? r.By.Values.FirstOrDefault(v => mine.Contains(v.Voter)) : null; } }
        /// <summary>The player's own votes, to be handed to an editor that may not be able to call this one.</summary>
        public List<Vote> AllMine() { lock (sync) { Trusted(); return rows.Values.SelectMany(r => r.By.Values).Where(v => mine.Contains(v.Voter)).ToList(); } }

        // ---------------- numbers
        public Tally Of(string mission)
        {
            lock (sync)
            {
                Trusted();
                if (!rows.TryGetValue(mission, out var row)) return new Tally();
                var now = Now();
                if (row.Tally != null && Math.Abs((now - row.TallyAt).TotalHours) < 1) return row.Tally;
                var t = new Tally { Full = row.By.Count >= PerMission };
                double oldSum = 0, newSum = 0; int oldN = 0, newN = 0, sum = 0;
                foreach (var v in row.By.Values)
                {
                    if (blocked.Contains(v.Voter)) continue;
                    t.Downloads++;
                    if (mine.Contains(v.Voter)) t.Mine = v;
                    if (v.Stars == 0) continue;
                    t.Count++; t.Spread[v.Stars - 1]++; sum += v.Stars; t.Rated.Add(v);
                    if (Known(v.Voter, now)) { oldN++; oldSum += v.Stars; } else { newN++; newSum += v.Stars; }
                }
                t.NewVoters = newN;
                t.Average = t.Count == 0 ? 0 : (double)sum / t.Count;
                double w = Math.Min(newN * NewWeight, NewMost + oldN);
                t.Score = (Prior * PriorWeight + oldSum + (newN == 0 ? 0 : w * newSum / newN)) / (PriorWeight + oldN + w);
                t.Rated.Sort((a, b) => b.When.CompareTo(a.When));
                row.Tally = t; row.TallyAt = now;
                return t;
            }
        }

        // ---------------- for other editors
        IEnumerable<Vote> Shown(Row r) => r.By.Values.Where(v => !blocked.Contains(v.Voter));

        byte[] DigestOf(Row r)
        {
            if (r.Digest != null) return r.Digest;
            using (var h = SHA1.Create())
                return r.Digest = h.ComputeHash(Shown(r).Select(v => Dht.Hex(v.Tag)).OrderBy(x => x, StringComparer.Ordinal).SelectMany(x => Encoding.ASCII.GetBytes(x)).ToArray()).Take(8).ToArray();
        }

        /// <summary>Alike for two editors that know the same votes on a mission; null when none are known here.</summary>
        public byte[] Digest(string mission) { lock (sync) { Trusted(); return rows.TryGetValue(mission, out var r) ? DigestOf(r) : null; } }

        /// <summary>Every mission with votes: its id (16 bytes) and digest (8), one after another.</summary>
        public byte[] Digests()
        {
            lock (sync)
            {
                Trusted();
                using (var o = new MemoryStream())
                {
                    foreach (var r in rows.Values) if (r.By.Count > 0) { o.Write(Vote.Unhex(r.Id), 0, 16); o.Write(DigestOf(r), 0, 8); }
                    return o.ToArray();
                }
            }
        }

        /// <summary>A number that changes when any vote does, for the hello on the home network.</summary>
        public long Version
        {
            get
            {
                lock (sync)
                {
                    Trusted();
                    if (tag == null) using (var h = SHA1.Create()) tag = h.ComputeHash(rows.Values.Where(r => r.By.Count > 0).OrderBy(r => r.Id, StringComparer.Ordinal).SelectMany(r => DigestOf(r)).ToArray());
                    return BitConverter.ToUInt32(tag, 0);
                }
            }
        }

        /// <summary>A mission's votes that came in after the given place in the order (0: all).</summary>
        public List<Vote> After(string mission, uint since) { lock (sync) { Trusted(); return rows.TryGetValue(mission, out var r) ? Shown(r).Where(v => v.Seq > since).ToList() : new List<Vote>(); } }

        // ---------------- the file
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("PSUVOTE1");

        void Load()
        {
            try
            {
                if (path == null || !File.Exists(path) || new FileInfo(path).Length > 32 << 20) return;
                byte[] b = File.ReadAllBytes(path);
                if (b.Length < 44 || !b.Take(8).SequenceEqual(Magic)) return;
                using (var h = SHA256.Create()) if (!h.ComputeHash(b, 0, b.Length - 32).SequenceEqual(b.Skip(b.Length - 32))) return;      // cut short or damaged: other editors bring the votes again
                using (var r = new BinaryReader(new MemoryStream(b, 8, b.Length - 40)))
                {
                    int n = r.ReadInt32();
                    for (int i = 0; i < n && all < Most; i++)
                    {
                        var seen = new DateTime(r.ReadInt64(), DateTimeKind.Utc);
                        byte[] body = r.ReadBytes(r.ReadUInt16()), sig = r.ReadBytes(r.ReadUInt16());
                        var v = Vote.Read(body, sig);      // its signature was checked before it was kept
                        if (v == null) continue;
                        v.Seen = seen; v.Seq = 1;
                        if (!rows.TryGetValue(v.Mission, out var row)) rows[v.Mission] = row = new Row { Id = v.Mission, First = seen };
                        if (!row.By.ContainsKey(v.Voter)) all++;
                        row.By[v.Voter] = v;
                        if (seen < row.First) row.First = seen;
                        if (!voters.TryGetValue(v.Voter, out var f) || seen < f) voters[v.Voter] = seen;
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
        }

        public void SaveIfDue() { if (unsaved && (DateTime.UtcNow - savedAt).TotalSeconds >= (all > 2000 ? 30 : 3)) Save(); }

        readonly object fileLock = new object();
        public void Save()
        {
            if (path == null) return;
            lock (fileLock)
            {
                byte[] b;
                lock (sync)
                {
                    if (!unsaved) return;
                    using (var o = new MemoryStream())
                    using (var w = new BinaryWriter(o))
                    {
                        w.Write(Magic); w.Write(all);
                        foreach (var v in rows.Values.SelectMany(r => r.By.Values)) { w.Write(v.Seen.Ticks); w.Write((ushort)v.Body.Length); w.Write(v.Body); w.Write((ushort)v.Sig.Length); w.Write(v.Sig); }
                        w.Flush();
                        using (var h = SHA256.Create()) w.Write(h.ComputeHash(o.ToArray()));
                        w.Flush(); b = o.ToArray();
                    }
                    unsaved = false; savedAt = DateTime.UtcNow;
                }
                string tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
                try { File.WriteAllBytes(tmp, b); if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { unsaved = true; try { File.Delete(tmp); } catch { } }
            }
        }
    }
}
