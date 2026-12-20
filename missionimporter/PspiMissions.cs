using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace MissionImporter
{
    /// <summary>
    /// --import-missions &lt;dev folder&gt; &lt;mongo db&gt; &lt;missions.json&gt; &lt;lobby&gt; [--dry] [--first-counter N] [--per-counter N] (added 2026-12-19):
    /// Phantasy Star Portable 2 Infinity's missions (tools/pspi_missions.py's list: blocks on the PSPI maps the DLC Importer installed, PSPI's
    /// player starts, doors, warps, enemy groups and boxes) saved as Level Editor missions, each checked as the editor checks one. They stand on
    /// counters of their own in one lobby, a dozen missions to a counter (counter numbers from 200): the first mission of each brings the counter
    /// (newCounter), the others list themselves on it. A run first takes out the missions an earlier run saved (those on counters from the first
    /// counter number up to 99 more), so it can be run again after the list changes. --dry checks everything and saves nothing.
    /// </summary>
    static class PspiMissions
    {
        public static int Run(string[] a)
        {
            try
            {
                string dev = a[1], db = a[2], listPath = a[3], lobby = a[4];
                bool dry = a.Contains("--dry");
                int first = Opt(a, "--first-counter", 200), per = Opt(a, "--per-counter", 12);
                MissionData.LoadReference(dev);
                MissionData.ReadServerSettings();
                MissionData.MongoDb = db;
                string data = MainForm.FindData(null, AppDomain.CurrentDomain.BaseDirectory) ?? throw new Exception("no game DATA folder found");
                var place = MissionData.Lobbies.FirstOrDefault(l => l.Id == lobby);
                if (place.Id == null) throw new Exception("\"" + lobby + "\" is not a lobby");
                var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(listPath));
                var list = ((object[])root["missions"]).Cast<Dictionary<string, object>>().ToList();

                // what an earlier run saved: out first (its names, counters and quest numbers come free)
                var imported = MissionData.LoadImported();
                var ours = imported.Where(m => Ours(m, first)).ToList();
                Console.WriteLine((dry ? "would take out " : "taking out ") + ours.Count + " PSPI missions an earlier run saved");
                if (!dry) foreach (var m in ours) Retry(() => MissionData.Delete(m.Name), m.Name);
                imported = imported.Where(m => !Ours(m, first)).ToList();

                var spots = CounterSpots(data, lobby, place, (list.Count + per - 1) / per);
                var maps = new[] { "Scene", "Scene2" }.Select(f => Path.Combine(data, f)).Where(Directory.Exists)
                    .SelectMany(d => Directory.GetFiles(d, "xf_sn_*.nbl")).ToDictionary(Path.GetFileNameWithoutExtension, p => p, StringComparer.OrdinalIgnoreCase);
                int saved = 0, refused = 0;
                var done = new List<Mission>(imported);
                for (int i = 0; i < list.Count; i++)
                {
                    var src = list[i];
                    int counter = first + i / per;
                    var m = new Mission
                    {
                        Name = S(src, "name"), Enabled = true, Counter = counter, Location = S(src, "location"), Orders = S(src, "orders"), ClearText = S(src, "clearText"),
                        MaxRank = S(src, "maxRank"), FinishTo = lobby, CancelTo = lobby, City = "Clyez City", Quest = MissionData.NextQuest(done)
                    };
                    if (MissionData.BuiltIn.Any(b => b.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase)) || done.Any(d => d.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase)))
                        m.Name = m.Name + " (PSPI)";
                    if (i % per == 0)
                    {
                        var at = spots[i / per];
                        int n = i / per + 1, of = (list.Count + per - 1) / per;
                        m.NewCounter = new NewCounter { Use = true, Number = counter, Place = lobby, X = at.X, Y = at.Y, Z = at.Z, Facing = at.Facing, Locked = true,
                            Name = "PSPI Missions " + n, Text = "Phantasy Star Portable 2\nInfinity missions\n(" + n + " of " + of + ")", Background = 0 };
                    }
                    foreach (Dictionary<string, object> r in L(src, "ranks"))
                    {
                        var row = RankRow.For(S(r, "rank"));
                        row.RequiredLevel = I(r, "requiredLevel"); row.EnemyLevel = Math.Max(1, I(r, "enemyLevel")); row.Reward = I(r, "reward");
                        m.Ranks.Add(row);
                    }
                    int bn = 0;
                    foreach (Dictionary<string, object> b in L(src, "blocks"))
                    {
                        bn++;
                        string map = S(b, "map");
                        if (!maps.ContainsKey(map)) throw new Exception(m.Name + ": no map " + map + " in the game's DATA (run the DLC Importer for pspi first)");
                        var sp = (Dictionary<string, object>)b["spawn"];
                        m.Blocks.Add(new Block { Map = map, Title = S(b, "title"), Music = -1, X = F(sp, "x"), Y = F(sp, "y"), Z = F(sp, "z"), Facing = F(sp, "facing"), SpawnLocked = true,
                            SpawnFrom = "found: Phantasy Star Portable 2 Infinity's own player start" });
                        foreach (Dictionary<string, object> d in L(b, "doors"))
                        {
                            var ar = d.ContainsKey("arrive") ? (Dictionary<string, object>)d["arrive"] : null;
                            string kind = S(d, "kind");
                            m.Doors.Add(new DoorSpot { Id = Next("b" + bn + "-" + kind + "-", m.Doors.Select(x => x.Id)), Block = bn, Kind = kind, X = F(d, "x"), Y = F(d, "y"), Z = F(d, "z"), Facing = F(d, "facing"),
                                ArriveX = ar != null ? F(ar, "x") : 0, ArriveY = ar != null ? F(ar, "y") : 0, ArriveZ = ar != null ? F(ar, "z") : 0, ArriveFacing = ar != null ? F(ar, "facing") : 0,
                                Radius = d.ContainsKey("radius") ? F(d, "radius") : 20, AfterFight = S(d, "afterFight"), OpensWithKey = -1 });
                        }
                        foreach (Dictionary<string, object> g in L(b, "enemies"))
                        {
                            var grp = new EnemyGroup { Id = S(g, "id"), Block = bn, X = F(g, "x"), Y = F(g, "y"), Z = F(g, "z"), Facing = F(g, "facing"), Wake = F(g, "wake"), Walk = F(g, "walk"),
                                Sequencing = g.TryGetValue("waves", out var w) && w is bool wb && wb, SequenceMode = SequencingMode.Waves };
                            foreach (object[] row in L(g, "rows").Cast<object[]>()) grp.Enemies.Add(new EnemyKind { Enemy = (string)row[0], Count = Convert.ToInt32(row[1]) });
                            m.Enemies.Add(grp);
                        }
                        var models = MissionData.BoxModels(map).Where(x => x != 0 && x < 30).DefaultIfEmpty(10).ToArray();
                        foreach (Dictionary<string, object> x in L(b, "boxes"))
                        {
                            int k = m.Boxes.Count(o => o.Block == bn);
                            m.Boxes.Add(new BoxSpot { Id = "b" + bn + "-box-" + (k + 1), Block = bn, X = F(x, "x"), Y = F(x, "y"), Z = F(x, "z"), Facing = F(x, "facing"),
                                Model = models[k % models.Length], Hits = I(x, "hits"), DropType = I(x, "dropType"), Slot = 768 + k });
                        }
                    }
                    var problems = MissionData.Check(m, done.Concat(new[] { m })).Where(p => !p.Contains("fine if you want that")).ToList();
                    if (problems.Count > 0)
                    {
                        refused++;
                        Console.WriteLine("left out " + m.Name + ": " + string.Join(" | ", problems.Take(4)));
                        if (i % per == 0) throw new Exception("the mission that brings counter " + counter + " was left out; fix it first (" + m.Name + ")");
                        continue;
                    }
                    if (!dry) Retry(() => MissionData.Save(m, null), m.Name);
                    done.Add(m);
                    saved++;
                }
                Console.WriteLine((dry ? "checked " : "saved ") + saved + " PSPI missions into " + db + "-Missions on counters " + first + "-" + (first + (list.Count - 1) / per) + " in " + lobby + (refused > 0 ? ", " + refused + " left out" : ""));
                return refused > 0 ? 2 : 0;
            }
            catch (Exception e) { Console.WriteLine("failed: " + e); return 1; }
        }

        /// <summary>A mission an earlier run saved: on one of the PSPI counters (first .. first + 99).</summary>
        static bool Ours(Mission m, int first) => (m.NewCounter.Use ? m.NewCounter.Number : m.Counter) is int c && c >= first && c < first + 100;

        /// <summary>Where the counters stand: open floor of the lobby's map in a ring round its player spawn, 70 apart, clear of the lobby's own
        /// doors and objects, facing the spawn.</summary>
        static List<(float X, float Y, float Z, float Facing)> CounterSpots(string data, string lobby, (string Id, string Name, float X, float Y, float Z, float Facing) place, int count)
        {
            var row = PsuServer.Generated.Zones.Maps.FirstOrDefault(x => x.Id == lobby) ?? throw new Exception("no zone row for " + lobby);
            string path = new[] { "Scene", "Scene2" }.Select(f => Path.Combine(data, f, row.File + ".nbl")).FirstOrDefault(File.Exists) ?? throw new Exception("no map " + row.File);
            var md = MapData.Load(path);
            var busy = PsuServer.Generated.Zones.Doors.Where(d => d.Place == lobby).Select(d => (d.X, d.Z))
                .Concat(PsuServer.Generated.Zones.Objects.Where(o => o.Place == lobby).Select(o => (o.X, o.Z))).ToList();
            float sx = row.X, sy = row.Y, sz = row.Z;
            var got = new List<(float, float, float, float)>();
            for (float ring = 90; ring <= 600 && got.Count < count; ring += 35)
                for (int deg = 0; deg < 360 && got.Count < count; deg += 10)
                {
                    float x = sx + ring * (float)Math.Sin(deg * Math.PI / 180), z = sz + ring * (float)Math.Cos(deg * Math.PI / 180);
                    if (!md.Open(x, z, 25, out float y, sy) || Math.Abs(y - sy) > 30) continue;
                    if (busy.Any(b => Dist(b.Item1, b.Item2, x, z) < 70) || got.Any(g => Dist(g.Item1, g.Item3, x, z) < 70)) continue;
                    float face = (float)(Math.Atan2(sx - x, sz - z) * 180 / Math.PI);
                    got.Add((x, y, z, (face + 360) % 360));
                }
            if (got.Count < count) throw new Exception("room for only " + got.Count + " of " + count + " counters in " + lobby);
            return got;
        }

        /// <summary>MongoDB can be slow to answer a run of saves (each drops and fills 4 lists): a timed-out one is tried again, up to 5 times.</summary>
        static void Retry(Action act, string what)
        {
            for (int t = 1; ; t++)
                try { act(); return; }
                catch (IOException e) when (t < 5) { Console.WriteLine("MongoDB slow on " + what + " (" + e.Message.Split('.')[0] + "), again in " + 3 * t + " s"); System.Threading.Thread.Sleep(3000 * t); }
        }

        static float Dist(float ax, float az, float bx, float bz) => (float)Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
        static string Next(string head, IEnumerable<string> used) { int n = 1; var u = new HashSet<string>(used); while (u.Contains(head + n)) n++; return head + n; }
        static int Opt(string[] a, string name, int def) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? int.Parse(a[i + 1]) : def; }
        static string S(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v) : "";
        static int I(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v) : 0;
        static float F(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToSingle(v) : 0f;
        static IEnumerable<object> L(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v is object[] arr ? arr : new object[0];
    }
}
