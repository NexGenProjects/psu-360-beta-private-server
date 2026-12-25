using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;

namespace PsuServer.Data
{
    /// <summary>
    /// The little of MongoDB's wire protocol the server needs: one connection, no login, a find by _id and a replace-or-insert.
    /// Documents are Dictionary&lt;string, object&gt; with string, int, long, double, bool, DateTime, byte[], List&lt;object&gt; and nested dictionaries.
    /// </summary>
    public class MongoLite : IDisposable
    {
        const int OpMsg = 2013;
        TcpClient client;
        NetworkStream stream;      // null: the connection was given up (Command), a new one is made at the next question
        readonly string host;
        readonly int port, timeoutMs;
        /// <summary>Where a connection made again is told: the server's log. The dev tools that share this file have none (added 2026-12-25).</summary>
        public static Action<string> Said;
        DateTime tryAgain;
        const int AnswerMs = 5000, RestMs = 5000;
        readonly string db, collection;
        readonly object gate = new object();
        int nextId = 1;
        public string Collection { get { return collection; } }

        /// <summary>Rows held in memory, no server (MissionLayouts, added 2026-12-23).</summary>
        protected MongoLite() { }

        public MongoLite(string host, int port, string db, string collection, int timeoutMs)
        {
            this.db = db;
            this.collection = collection;
            this.host = host;
            this.port = port;
            this.timeoutMs = timeoutMs;
            Connect();
            Command(new Dictionary<string, object> { { "ping", 1 }, { "$db", "admin" } });
        }

        void Connect()
        {
            var c = new TcpClient();
            var wait = c.BeginConnect(host, port, null, null);
            if (!wait.AsyncWaitHandle.WaitOne(timeoutMs) || !c.Connected) { c.Close(); throw new IOException("no MongoDB at " + host + ":" + port); }
            c.EndConnect(wait);
            c.NoDelay = true;
            client = c;
            stream = c.GetStream();
            stream.ReadTimeout = stream.WriteTimeout = AnswerMs;
        }

        public Dictionary<string, object> FindById(string id)
        {
            var r = Command(new Dictionary<string, object> {
                { "find", collection }, { "filter", new Dictionary<string, object> { { "_id", id } } }, { "limit", 1 }, { "singleBatch", true }, { "$db", db } });
            var batch = (r["cursor"] as Dictionary<string, object>)?["firstBatch"] as List<object>;
            return batch != null && batch.Count > 0 ? batch[0] as Dictionary<string, object> : null;
        }

        public void Replace(string id, Dictionary<string, object> doc) { Replace(collection, id, doc); }

        /// <summary>Writes the whole document, adding it when there is none with that id.</summary>
        public void Replace(string other, string id, Dictionary<string, object> doc, string inDb = null)
        {
            var update = new Dictionary<string, object> {
                { "q", new Dictionary<string, object> { { "_id", id } } }, { "u", doc }, { "upsert", true } };
            Command(new Dictionary<string, object> { { "update", other }, { "updates", new List<object> { update } }, { "$db", inDb ?? db } });
        }

        /// <summary>Every document of another collection of the same database (or of inDb, another database on the same connection: each player's mag, 0.6.208).</summary>
        public virtual List<Dictionary<string, object>> All(string other, string inDb = null)
        {
            // one answer holds at most 16 MB: a longer list comes in several (added 2026-12-23: the missions' list with every drop is 30 MB, and the
            // missions past the first 16 were left out without a word)
            var r = Command(new Dictionary<string, object> { { "find", other }, { "filter", new Dictionary<string, object>() }, { "batchSize", 1000 }, { "$db", inDb ?? db } });
            var list = new List<Dictionary<string, object>>();
            for (string part = "firstBatch"; ; part = "nextBatch")
            {
                var cursor = r["cursor"] as Dictionary<string, object>;
                if (cursor != null && cursor.TryGetValue(part, out var got) && got is List<object> batch) foreach (var o in batch) if (o is Dictionary<string, object> d) list.Add(d);
                long more = cursor != null && cursor.TryGetValue("id", out var id) ? Convert.ToInt64(id) : 0;
                if (more == 0) return list;
                r = Command(new Dictionary<string, object> { { "getMore", more }, { "collection", other }, { "batchSize", 1000 }, { "$db", inDb ?? db } });
            }
        }

        public void Set(string other, string id, Dictionary<string, object> fields)
        {
            var update = new Dictionary<string, object> {
                { "q", new Dictionary<string, object> { { "_id", id } } }, { "u", new Dictionary<string, object> { { "$set", fields } } } };
            Command(new Dictionary<string, object> { { "update", other }, { "updates", new List<object> { update } }, { "$db", db } });
        }

        public void Delete(string other, string id, string inDb = null)
        {
            var one = new Dictionary<string, object> { { "q", new Dictionary<string, object> { { "_id", id } } }, { "limit", 1 } };
            Command(new Dictionary<string, object> { { "delete", other }, { "deletes", new List<object> { one } }, { "$db", inDb ?? db } });
        }

        /// <summary>Sets these fields of one document of a collection in inDb, adding the document when there is none with that id (the mag's own document, 0.6.212).</summary>
        public void Upsert(string other, string id, Dictionary<string, object> fields, string inDb)
        {
            var update = new Dictionary<string, object> {
                { "q", new Dictionary<string, object> { { "_id", id } } }, { "u", new Dictionary<string, object> { { "$set", fields } } }, { "upsert", true } };
            Command(new Dictionary<string, object> { { "update", other }, { "updates", new List<object> { update } }, { "$db", inDb } });
        }

        /// <summary>The names of every database on the server.</summary>
        public List<string> DatabaseNames()
        {
            var r = Command(new Dictionary<string, object> { { "listDatabases", 1 }, { "nameOnly", true }, { "$db", "admin" } });
            var list = new List<string>();
            if (r.TryGetValue("databases", out var dbs) && dbs is List<object> l)
                foreach (var o in l) if (o is Dictionary<string, object> d && d.TryGetValue("name", out var n)) list.Add(n as string);
            return list;
        }

        /// <summary>The names of the collections in a database.</summary>
        public List<string> CollectionNames(string inDb)
        {
            var r = Command(new Dictionary<string, object> { { "listCollections", 1 }, { "nameOnly", true }, { "$db", inDb } });
            var list = new List<string>();
            var batch = (r["cursor"] as Dictionary<string, object>)?["firstBatch"] as List<object>;
            if (batch != null) foreach (var o in batch) if (o is Dictionary<string, object> d && d.TryGetValue("name", out var n)) list.Add(n as string);
            return list;
        }

        public void DropDatabase(string inDb)
        {
            Command(new Dictionary<string, object> { { "dropDatabase", 1 }, { "$db", inDb } });
        }

        public void DropCollection(string other)
        {
            Command(new Dictionary<string, object> { { "drop", other }, { "$db", db } });
        }

        public void Insert(string other, List<object> docs)
        {
            Command(new Dictionary<string, object> { { "insert", other }, { "documents", docs }, { "$db", db } });
        }

        /// <summary>
        /// One question and its answer. When no whole answer to it comes (too slow, cut off, or one that belongs to another question), the connection is given up
        /// and the next question makes a new one: before 2026-12-25 a late answer stayed in the line, and from then on every question got the answer of the one
        /// before it. An error MongoDB itself reports keeps the connection. While MongoDB is away or silent, it is asked every RestMs, not for every question: everyone's game waits behind each one.
        /// </summary>
        Dictionary<string, object> Command(Dictionary<string, object> cmd)
        {
            lock (gate)
            {
                if (stream == null)
                {
                    if (DateTime.UtcNow < tryAgain) throw new IOException("MongoDB is away");
                    tryAgain = DateTime.UtcNow.AddMilliseconds(RestMs);
                    Connect();
                    Said?.Invoke("MongoDB: connected again (" + db + ")");
                }
                var body = new MemoryStream();
                var w = new BinaryWriter(body);
                w.Write(0);                 // total size, filled below
                int id = nextId++;
                w.Write(id);
                w.Write(0);
                w.Write(OpMsg);
                w.Write(0);                 // flag bits
                w.Write((byte)0);           // section kind 0: one document
                w.Write(Bson.Encode(cmd));
                var msg = body.ToArray();
                BitConverter.GetBytes(msg.Length).CopyTo(msg, 0);
                Dictionary<string, object> doc;
                try
                {
                    stream.Write(msg, 0, msg.Length);
                    var head = ReadExact(16);
                    int size = BitConverter.ToInt32(head, 0), answers = BitConverter.ToInt32(head, 8);
                    if (answers != id) throw new IOException("MongoDB answered question " + answers + " instead of " + id);
                    var rest = ReadExact(size - 16);
                    doc = Bson.Decode(rest, 5, out _);     // skip flag bits and section kind
                }
                catch (Exception e)
                {
                    stream = null;
                    if ((e.InnerException as SocketException)?.SocketErrorCode == SocketError.TimedOut) tryAgain = DateTime.UtcNow.AddMilliseconds(RestMs);
                    try { client.Close(); } catch { }
                    throw;
                }
                if (!Convert.ToBoolean(doc.TryGetValue("ok", out var ok) ? ok : 0.0))
                    throw new IOException("MongoDB: " + (doc.TryGetValue("errmsg", out var e) ? e : "command failed"));
                if (doc.TryGetValue("writeErrors", out var we) && we is List<object> wl && wl.Count > 0)
                    throw new IOException("MongoDB write failed: " + ((wl[0] as Dictionary<string, object>)?["errmsg"]));
                return doc;
            }
        }

        byte[] ReadExact(int n)
        {
            var b = new byte[n];
            for (int got = 0; got < n;)
            {
                int r = stream.Read(b, got, n - got);
                if (r <= 0) throw new IOException("MongoDB closed the connection");
                got += r;
            }
            return b;
        }

        public void Dispose() { try { client?.Close(); } catch { } }
    }

    /// <summary>BSON for the value types above.</summary>
    public static class Bson
    {
        public static byte[] Encode(Dictionary<string, object> doc)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(0);
            foreach (var kv in doc) WriteValue(w, kv.Key, kv.Value);
            w.Write((byte)0);
            var b = ms.ToArray();
            BitConverter.GetBytes(b.Length).CopyTo(b, 0);
            return b;
        }

        static void WriteName(BinaryWriter w, string name) { w.Write(Encoding.UTF8.GetBytes(name)); w.Write((byte)0); }

        static void WriteValue(BinaryWriter w, string name, object v)
        {
            switch (v)
            {
                case null: w.Write((byte)0x0A); WriteName(w, name); break;
                case string s:
                    var b = Encoding.UTF8.GetBytes(s);
                    w.Write((byte)0x02); WriteName(w, name); w.Write(b.Length + 1); w.Write(b); w.Write((byte)0);
                    break;
                case int i: w.Write((byte)0x10); WriteName(w, name); w.Write(i); break;
                case long l: w.Write((byte)0x12); WriteName(w, name); w.Write(l); break;
                case float f: w.Write((byte)0x01); WriteName(w, name); w.Write((double)f); break;
                case double d: w.Write((byte)0x01); WriteName(w, name); w.Write(d); break;
                case bool t: w.Write((byte)0x08); WriteName(w, name); w.Write((byte)(t ? 1 : 0)); break;
                case DateTime dt:
                    w.Write((byte)0x09); WriteName(w, name);
                    w.Write((long)(dt.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds);
                    break;
                case byte[] bin: w.Write((byte)0x05); WriteName(w, name); w.Write(bin.Length); w.Write((byte)0); w.Write(bin); break;
                case Dictionary<string, object> sub: w.Write((byte)0x03); WriteName(w, name); w.Write(Encode(sub)); break;
                case List<object> list:
                    var arr = new Dictionary<string, object>();
                    for (int n = 0; n < list.Count; n++) arr[n.ToString()] = list[n];
                    w.Write((byte)0x04); WriteName(w, name); w.Write(Encode(arr));
                    break;
                default: throw new ArgumentException("BSON: no writer for " + v.GetType());
            }
        }

        public static Dictionary<string, object> Decode(byte[] b, int off, out int end)
        {
            int size = BitConverter.ToInt32(b, off);
            end = off + size;
            int p = off + 4;
            var doc = new Dictionary<string, object>();
            while (p < end - 1)
            {
                byte type = b[p++];
                int s = p;
                while (b[p] != 0) p++;
                string name = Encoding.UTF8.GetString(b, s, p - s);
                p++;
                switch (type)
                {
                    case 0x01: doc[name] = BitConverter.ToDouble(b, p); p += 8; break;
                    case 0x02:
                        int len = BitConverter.ToInt32(b, p);
                        doc[name] = Encoding.UTF8.GetString(b, p + 4, len - 1);
                        p += 4 + len;
                        break;
                    case 0x03: doc[name] = Decode(b, p, out p); break;
                    case 0x04:
                        var arr = Decode(b, p, out p);
                        doc[name] = new List<object>(arr.Values);
                        break;
                    case 0x05:
                        int n = BitConverter.ToInt32(b, p);
                        var bin = new byte[n];
                        Buffer.BlockCopy(b, p + 5, bin, 0, n);
                        doc[name] = bin;
                        p += 5 + n;
                        break;
                    case 0x07: doc[name] = BitConverter.ToString(b, p, 12); p += 12; break;
                    case 0x08: doc[name] = b[p++] != 0; break;
                    case 0x09: doc[name] = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(BitConverter.ToInt64(b, p)); p += 8; break;
                    case 0x0A: doc[name] = null; break;
                    case 0x10: doc[name] = BitConverter.ToInt32(b, p); p += 4; break;
                    case 0x11: case 0x12: doc[name] = BitConverter.ToInt64(b, p); p += 8; break;
                    default: throw new InvalidDataException("BSON: no reader for type " + type);
                }
            }
            return doc;
        }
    }
}
