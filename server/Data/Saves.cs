using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// How players are saved (sheets/save_rules.json; added 2026-11-16, option 1): "During play, every inventory, purchase, grind, level, Meseta and
    /// party change happens in the server's memory, with no waiting on the database. The server writes everyone to MongoDB in the background every few
    /// seconds. Each player's PC also keeps a signed copy of their characters in the launcher's folder, updated with every save. When you connect, the
    /// server checks MongoDB against your PC's copy, then checks again every few minutes. If the database ever missed a save, your copy fills it in. If
    /// someone edits their copy, the server sees it and ignores it. Parties work the same way."
    /// Save takes a snapshot of the account (no file, no database, no shared lock); the writer thread puts the newest snapshot of each account in its json
    /// file and MongoDB every SaveWriteSeconds, real players before simulated ones. Every save carries a growing SaveNumber; a copy is the snapshot signed
    /// with this server's key (HMAC-SHA256 of xuid, number and body), so a copy changed on a PC never matches and is ignored.
    /// </summary>
    public sealed partial class Storage
    {
        sealed class Snapshot { public string Xuid; public long Number; public string Body; public string Sig; public DateTime At; }

        readonly object saves = new object();       // guards the dictionaries below (never held across a file or MongoDB)
        readonly object writing = new object();     // one writer pass at a time (the thread, or Flush)
        readonly Dictionary<string, Snapshot> dueReal = new Dictionary<string, Snapshot>();
        readonly Dictionary<string, Snapshot> dueSim = new Dictionary<string, Snapshot>();
        readonly Dictionary<string, Snapshot> latest = new Dictionary<string, Snapshot>();     // real players' newest save: the check and the copies
        readonly Dictionary<string, long> written = new Dictionary<string, long>();           // the save number last written to MongoDB
        readonly Dictionary<string, string> playingFrom = new Dictionary<string, string>();   // xuid -> the address their game connects from
        readonly Dictionary<string, Snapshot> offered = new Dictionary<string, Snapshot>();    // good copies a launcher handed in, for the next login
        readonly Dictionary<string, Dictionary<string, object>> partiesDue = new Dictionary<string, Dictionary<string, object>>();
        readonly Dictionary<string, Dictionary<string, object>> partiesWritten = new Dictionary<string, Dictionary<string, object>>();
        long lastNumber;
        byte[] key;
        Thread writer;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        DateTime nextCheck = DateTime.UtcNow.AddMinutes(Systems.SaveCheckMinutes);
        DateTime quietUntil;
        static readonly TimeSpan KeepLatest = TimeSpan.FromHours(2), KeepOffered = TimeSpan.FromMinutes(10);

        [ThreadStatic] static JavaScriptSerializer serializer;
        static JavaScriptSerializer Serializer() => serializer ?? (serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue });

        /// <summary>This server's own secret the copies are signed with (save_rules.json key-file), made once in its data folder.</summary>
        void LoadKey(string dataDir)
        {
            string p = Path.Combine(dataDir, Systems.SaveKeyFile);
            try
            {
                if (File.Exists(p)) { var k = File.ReadAllBytes(p); if (k.Length == 32) { key = k; return; } }
                key = new byte[32];
                using (var r = RandomNumberGenerator.Create()) r.GetBytes(key);
                File.WriteAllBytes(p, key);
                Log.Info("save copies: made this server's signing key (" + Systems.SaveKeyFile + ")");
            }
            catch (Exception e)
            {
                key = new byte[32];
                using (var r = RandomNumberGenerator.Create()) r.GetBytes(key);
                Log.Warn("save copies: could not keep a signing key (" + e.Message + "); copies made this run won't be taken after a restart");
            }
        }

        static long NowMs() => (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;

        /// <summary>A player's save: a snapshot now, written in the background within SaveWriteSeconds.</summary>
        /// <param name="playing">false: somebody else's visit changed an owner who is away. Their save keeps its number, so a newer copy on their own PC still counts (added 2026-12-25).</param>
        public void Save(Account a, bool playing = true)
        {
            if (a.Closed) { Log.Warn("saves: an old copy of " + a.Xuid + " was not saved"); return; }      // added 2026-12-25
            long n;
            if (!playing) n = a.SaveNumber;
            else lock (saves) n = lastNumber = Math.Max(Math.Max(NowMs(), lastNumber + 1), a.SaveNumber + 1);
            if (playing) a.LastLogin = DateTime.UtcNow;
            a.SaveNumber = n;
            Stamp(a);
            RoomsSaved(a);      // the shop search and the visitor lists show this from now on (RoomVisits.cs, added 2026-12-25)
            var snap = new Snapshot { Xuid = a.Xuid, Number = n, Body = Serializer().Serialize(a), At = DateTime.UtcNow };
            bool sim = IsSim(a.Xuid);
            lock (saves)
            {
                var due = sim ? dueSim : dueReal;
                if (!due.TryGetValue(a.Xuid, out var d) || d.Number < n || !playing && d.Number == n) due[a.Xuid] = snap;
                if (!sim && (!latest.TryGetValue(a.Xuid, out var l) || l.Number < n || !playing && l.Number == n)) latest[a.Xuid] = snap;
                if (writer == null)
                {
                    writer = new Thread(WriteLoop) { IsBackground = true, Name = "saves" };
                    writer.Start();
                }
            }
        }

        /// <summary>A save not written yet (the newest there is), as a fresh account.</summary>
        Account Waiting(string xuid)
        {
            Snapshot s;
            lock (saves) if (!dueReal.TryGetValue(xuid, out s)) dueSim.TryGetValue(xuid, out s);
            if (s == null) return null;
            try { return Serializer().Deserialize<Account>(s.Body); } catch { return null; }
        }

        /// <summary>At login: the player's PC copy, when it holds a later save than MongoDB and the json file (a save they missed).</summary>
        Account NewerCopy(string xuid, Account a, long deleted)
        {
            Snapshot c;
            lock (saves) { offered.TryGetValue(xuid, out c); offered.Remove(xuid); }
            if (c == null) return a;
            if (c.Number <= deleted)
            {
                Log.Info("save check for " + xuid + ": the copy on their PC was made before the Player Account Manager deleted from this account; ignored");
                return a;
            }
            if (a != null && c.Number <= a.SaveNumber)
            {
                Log.Info("save check for " + xuid + ": MongoDB matches the copy on their PC" + (c.Number < a.SaveNumber ? " (or is newer)" : ""));
                return a;
            }
            Account fromCopy;
            try { fromCopy = Serializer().Deserialize<Account>(c.Body); }
            catch { return a; }
            Log.Warn("save check for " + xuid + ": MongoDB " + (a == null ? "had no save" : "was missing the newest save") + "; filled in from the copy on their PC");
            return fromCopy;
        }

        /// <summary>The address a real player's game connects from: their launcher, from the same address, keeps their copies.</summary>
        public void PlayingFrom(string xuid, string ip)
        {
            if (IsSim(xuid) || string.IsNullOrEmpty(ip)) return;
            lock (saves) playingFrom[xuid] = ip;
        }

        string Sign(string xuid, long number, string body)
        {
            using (var h = new HMACSHA256(key))
                return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(xuid + "\n" + number + "\n" + body)));
        }

        /// <summary>psu/save-copy (GET): the signed copies of the real players playing from this address, for their launcher to keep.</summary>
        public string CopiesFor(string ip)
        {
            List<Snapshot> mine;
            lock (saves) mine = latest.Values.Where(x => playingFrom.TryGetValue(x.Xuid, out var f) && f == ip).ToList();
            var list = new List<object>();
            foreach (var x in mine)
            {
                if (x.Sig == null) x.Sig = Sign(x.Xuid, x.Number, x.Body);
                list.Add(new Dictionary<string, object> { { "xuid", x.Xuid }, { "number", x.Number }, { "account", x.Body }, { "sig", x.Sig } });
            }
            return Serializer().Serialize(new Dictionary<string, object> { { "copies", list } });
        }

        /// <summary>psu/save-copy (POST): a launcher hands in its kept copies before its game connects. Returns how many carry this server's signature.</summary>
        public int TakeCopies(string body, string ip)
        {
            int good = 0;
            Dictionary<string, object> d;
            try { d = Serializer().Deserialize<Dictionary<string, object>>(body); } catch { return 0; }
            if (d == null || !d.TryGetValue("copies", out var cs) || !(cs is IEnumerable list)) return 0;
            foreach (var o in list)
            {
                if (!(o is Dictionary<string, object> c)) continue;
                string xuid = c.TryGetValue("xuid", out var x) ? x as string : null, account = c.TryGetValue("account", out var b) ? b as string : null, sig = c.TryGetValue("sig", out var g) ? g as string : null;
                long number;
                try { number = Convert.ToInt64(c["number"]); } catch { continue; }
                if (string.IsNullOrEmpty(xuid) || account == null || sig == null || IsSim(xuid)) continue;
                var want = Encoding.ASCII.GetBytes(Sign(xuid, number, account));
                var got = Encoding.ASCII.GetBytes(sig);
                if (!SameBytes(want, got))
                {
                    Log.Warn("save copies: " + xuid + "'s copy from " + ip + " doesn't carry this server's signature (changed on that PC, or from another server); ignored");
                    continue;
                }
                good++;
                lock (saves)
                    if (!offered.TryGetValue(xuid, out var had) || had.Number < number)
                        offered[xuid] = new Snapshot { Xuid = xuid, Number = number, Body = account, Sig = sig, At = DateTime.UtcNow };
            }
            if (good > 0) Log.Info("save copies: " + good + " signed copy(ies) from " + ip + ", checked against MongoDB at login");
            return good;
        }

        static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        /// <summary>A party's record, written in the background like the players' saves.</summary>
        void PartyLater(string id, Dictionary<string, object> doc)
        {
            lock (saves)
            {
                partiesDue[id] = doc;
                if (writer == null)
                {
                    writer = new Thread(WriteLoop) { IsBackground = true, Name = "saves" };
                    writer.Start();
                }
            }
        }

        void WriteLoop()
        {
            while (true)
            {
                wake.WaitOne(Systems.SaveWriteSeconds * 1000);
                try { WriteDue(); } catch (Exception e) { Log.Warn("saves: " + e.Message); }
                if (DateTime.UtcNow < nextCheck) continue;
                nextCheck = DateTime.UtcNow.AddMinutes(Systems.SaveCheckMinutes);
                try { Check(); } catch (Exception e) { Log.Warn("save check: " + e.Message); }
            }
        }

        /// <summary>One pass: parties, then every waiting real player's save, then the simulated players', a real player's new save going ahead of them.</summary>
        void WriteDue()
        {
            lock (writing)
            {
                List<KeyValuePair<string, Dictionary<string, object>>> parties;
                List<Snapshot> sims;
                lock (saves) { parties = partiesDue.ToList(); partiesDue.Clear(); sims = dueSim.Values.ToList(); }
                foreach (var p in parties)
                {
                    bool ok = WritePartyNow(p.Key, p.Value);
                    lock (saves)
                    {
                        if (!ok) { if (!partiesDue.ContainsKey(p.Key)) partiesDue[p.Key] = p.Value; }
                        else if (Equals(p.Value.TryGetValue("state", out var st) ? st : null, "active")) partiesWritten[p.Key] = p.Value;
                        else partiesWritten.Remove(p.Key);
                    }
                }
                var triedReal = new HashSet<Snapshot>();
                WriteReal(triedReal);
                foreach (var s in sims)
                {
                    Write(s, dueSim);
                    WriteReal(triedReal);
                }
            }
        }

        void WriteReal(HashSet<Snapshot> tried)
        {
            while (true)
            {
                Snapshot s;
                lock (saves) s = dueReal.Values.FirstOrDefault(x => !tried.Contains(x));
                if (s == null) return;
                tried.Add(s);
                Write(s, dueReal);
            }
        }

        void Write(Snapshot s, Dictionary<string, Snapshot> due)
        {
            bool ok = WriteNow(s.Xuid, s.Body);
            lock (saves)
            {
                if (!ok) return;            // stays waiting; the next pass tries again
                if (due.TryGetValue(s.Xuid, out var d) && d == s) due.Remove(s.Xuid);
                if (!written.TryGetValue(s.Xuid, out var w) || w < s.Number) written[s.Xuid] = s.Number;
            }
        }

        void NoteWriteFailed(string what)
        {
            if (DateTime.UtcNow < quietUntil) return;
            quietUntil = DateTime.UtcNow.AddMinutes(1);
            Log.Warn(what + " (tries again every " + Systems.SaveWriteSeconds + " s; this message at most once a minute)");
        }

        /// <summary>
        /// Every SaveCheckMinutes: MongoDB's save number for each real player saved lately against the newest the server wrote, and each active party's
        /// record; anything missing or behind is written again.
        /// </summary>
        void Check()
        {
            if (mongo == null) return;
            List<KeyValuePair<string, long>> players;
            List<KeyValuePair<string, Dictionary<string, object>>> parties;
            var now = DateTime.UtcNow;
            lock (saves)
            {
                foreach (var old in latest.Where(x => now - x.Value.At > KeepLatest).Select(x => x.Key).ToList()) { latest.Remove(old); written.Remove(old); playingFrom.Remove(old); }
                foreach (var old in offered.Where(x => now - x.Value.At > KeepOffered).Select(x => x.Key).ToList()) offered.Remove(old);
                players = written.Where(x => !IsSim(x.Key) && latest.ContainsKey(x.Key) && !dueReal.ContainsKey(x.Key)).ToList();
                parties = partiesWritten.Where(x => !partiesDue.ContainsKey(x.Key)).ToList();
            }
            int fixedPlayers = 0, fixedParties = 0;
            foreach (var p in players)
            {
                long? inDb = SaveNumberInDb(p.Key);
                if (inDb == null || inDb >= p.Value) continue;
                lock (saves) if (!dueReal.ContainsKey(p.Key) && latest.TryGetValue(p.Key, out var l)) dueReal[p.Key] = l;
                Log.Warn("save check: MongoDB was missing " + p.Key + "'s newest save" + (inDb < 0 ? " (no record)" : "") + "; writing it again");
                fixedPlayers++;
            }
            foreach (var p in parties)
            {
                string state = PartyStateInDb(p.Key);
                if (state == "?" || state == Convert.ToString(p.Value["state"])) continue;
                lock (saves) if (!partiesDue.ContainsKey(p.Key)) partiesDue[p.Key] = p.Value;
                Log.Warn("save check: MongoDB's record of party " + p.Key + " was " + (state == null ? "missing" : "out of date") + "; writing it again");
                fixedParties++;
            }
            Log.Info("save check: " + players.Count + " player(s) and " + parties.Count + " party(ies) against MongoDB" + (fixedPlayers + fixedParties == 0 ? ", all there" : ", " + (fixedPlayers + fixedParties) + " written again"));
            if (fixedPlayers + fixedParties > 0) wake.Set();
        }

        /// <summary>
        /// psu/account-delete (the Player Account Manager while the server runs): the account's waiting save is written first, then the server forgets it
        /// (memory, copies handed in) and the deletion is made in MongoDB and the json file (AccountRemoval). The caller makes sure the player isn't in the game.
        /// </summary>
        public string Remove(string xuid, int? slot)
        {
            lock (writing)
            {
                Snapshot waiting;
                lock (saves) if (!dueReal.TryGetValue(xuid, out waiting)) dueSim.TryGetValue(xuid, out waiting);
                if (waiting != null) WriteNow(xuid, waiting.Body);
                long newest;
                lock (saves)
                {
                    dueReal.Remove(xuid); dueSim.Remove(xuid); latest.Remove(xuid); written.Remove(xuid); offered.Remove(xuid);
                    newest = lastNumber;
                }
                string done;
                lock (gate) done = AccountRemoval.Remove(mongo, dataDir, xuid, slot, newest);
                RoomsForgotten(xuid);      // nobody finds their room any more (added 2026-12-25)
                Log.Info("Player Account Manager: " + done);
                return done;
            }
        }

        /// <summary>Writes everything still waiting now (the server stopping, the profile reset): real players first.</summary>
        public void Flush()
        {
            int waiting;
            lock (saves) waiting = dueReal.Count + dueSim.Count + partiesDue.Count;
            if (waiting == 0) return;
            try { WriteDue(); } catch (Exception e) { Log.Warn("saves: " + e.Message); }
            lock (saves) waiting = dueReal.Count + dueSim.Count + partiesDue.Count;
            Log.Info("saves: everything written before stopping" + (waiting > 0 ? " except " + waiting + " MongoDB turned down (the json files have them)" : ""));
        }
    }
}
