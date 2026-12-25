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
                // another game's missions (added 2026-12-21, the Xbox 360 full game): its counters' name and text, the tag on a name the game
                // already has, and a second DATA folder whose maps count as there (the DLC Importer copies them into the game's later)
                string label = OptS(a, "--label", "PSPI Missions"), about = OptS(a, "--about", "Phantasy Star Portable 2|Infinity missions").Replace("|", "\n"),
                    tag = OptS(a, "--tag", "PSPI"), from = OptS(a, "--from", "Phantasy Star Portable 2 Infinity"), also = OptS(a, "--maps-also", null);
                MissionData.LoadReference(dev);
                MissionData.ReadServerSettings();
                MissionData.Counters.RemoveAll(c => c.Number >= first && c.Number < first + 100);
                foreach (var z in PsuServer.Generated.Zones.Maps.Where(z => z.Kind == "lobby")) if (!MissionData.Lobbies.Any(x => x.Id == z.Id)) MissionData.Lobbies.Add((z.Id, z.Name, z.X, z.Y, z.Z, z.Dir));      // places added since the server last wrote its list (added 2026-12-21)
                foreach (var c in PsuServer.Generated.Counters.Rows) if (!MissionData.Counters.Any(x => x.Number == c.Number)) MissionData.Counters.Add((c.Number, c.City, c.Name, ""));      // counters added since the server last wrote its list (added 2026-12-21)
                foreach (var e in PsuServer.Generated.Zones.Enemies) if (!MissionData.Enemies.Any(x => x.Id == e.Id)) MissionData.Enemies.Add((e.Id, e.Name));      // enemies added since the server last wrote its list (added 2026-12-21)      // ours from an earlier run (the server lists them once loaded); this run replaces them, added 2026-12-21
                MissionData.MongoDb = db;
                string data = MainForm.FindData(null, AppDomain.CurrentDomain.BaseDirectory) ?? throw new Exception("no game DATA folder found");
                var place = MissionData.Lobbies.FirstOrDefault(l => l.Id == lobby);
                if (place.Id == null) throw new Exception("\"" + lobby + "\" is not a lobby");
                var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(listPath));
                var list = ((object[])root["missions"]).Cast<Dictionary<string, object>>().ToList();
                // a mission that names its counter (one of the server's, e.g. Extra Mode's 320-325: tools/extra_mode.py) lists there and ends where that
                // counter stands; the rest get counters of their own as before (added 2026-12-21). Those come first, so their numbering is unchanged.
                var fixedOnes = list.Where(x => x.ContainsKey("counter")).ToList();
                list = list.Where(x => !x.ContainsKey("counter")).Concat(fixedOnes).ToList();
                int own = list.Count - fixedOnes.Count;

                // what an earlier run saved: out first (its names, counters and quest numbers come free)
                var imported = MissionData.LoadImported();
                // also an earlier run's mission of a name this list saves (bare or with " (tag)"): one on a fixed counter outside the import's own
                // range (the story on the GUARDIANS counter, 20) is otherwise kept and the new one saved beside it with the tag (added 2026-12-21)
                // (only on a counter this list names, so another import's mission of the same name elsewhere stays)
                var names = new HashSet<string>(list.Select(x => S(x, "name")).SelectMany(n => new[] { n, n + " (" + tag + ")" }), StringComparer.OrdinalIgnoreCase);
                var fixedNumbers = new HashSet<int>(list.Where(x => x.ContainsKey("counter")).Select(x => I(x, "counter")));
                bool Again(Mission m) => names.Contains(m.Name) && fixedNumbers.Contains(m.Counter);
                var ours = imported.Where(m => Ours(m, first) || Again(m)).ToList();
                Console.WriteLine((dry ? "would take out " : "taking out ") + ours.Count + " " + tag + " missions an earlier run saved");
                foreach (var m in ours) Console.WriteLine("  " + m.Name + " (counter " + (m.NewCounter.Use ? m.NewCounter.Number : m.Counter) + ")");      // which ones, by name (added 2026-12-22)
                var off = new HashSet<string>(ours.Where(m => !m.Enabled).Select(m => m.Name), StringComparer.OrdinalIgnoreCase);      // switched off in the Level Editor: they stay off (added 2026-12-23)
                if (!dry) foreach (var m in ours) Retry(() => MissionData.Delete(m.Name), m.Name);
                imported = imported.Where(m => !Ours(m, first) && !Again(m)).ToList();

                var standing = imported.Where(m => m.NewCounter.Use && m.NewCounter.Place == lobby).Select(m => (m.NewCounter.X, m.NewCounter.Z)).ToList();      // other imports' counters (added 2026-12-21)
                var spots = CounterSpots(data, lobby, place, (own + per - 1) / per, standing);
                var maps = new[] { "Scene", "Scene2" }.Select(f => Path.Combine(data, f)).Where(Directory.Exists)
                    .SelectMany(d => Directory.GetFiles(d, "xf_sn_*.nbl")).ToDictionary(Path.GetFileNameWithoutExtension, p => p, StringComparer.OrdinalIgnoreCase);
                if (also != null)
                    foreach (var f in new[] { "Scene", "Scene2" }.Select(x => Path.Combine(also, x)).Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "xf_sn_*.nbl")))
                        if (!maps.ContainsKey(Path.GetFileNameWithoutExtension(f))) maps[Path.GetFileNameWithoutExtension(f)] = f;
                int saved = 0, refused = 0;
                var done = new List<Mission>(imported);
                for (int i = 0; i < list.Count; i++)
                {
                    var src = list[i];
                    bool fixedCounter = i >= own;
                    int counter = fixedCounter ? I(src, "counter") : first + i / per;
                    string endAt = fixedCounter && S(src, "endAt") != "" ? S(src, "endAt") : lobby;
                    string city = fixedCounter ? (PsuServer.Generated.Counters.Rows.FirstOrDefault(c => c.Number == counter)?.City ?? "Clyez City") : "Clyez City";
                    var m = new Mission
                    {
                        Name = S(src, "name"), Enabled = true, Counter = counter, Location = S(src, "location"), Orders = S(src, "orders"), ClearText = S(src, "clearText"),
                        MaxRank = S(src, "maxRank"), FinishTo = endAt, CancelTo = endAt, City = city, Quest = MissionData.NextQuest(done),
                        GuardiansList = S(src, "category") == "story" ? MissionCategory.Story : S(src, "category") == "event" ? MissionCategory.Event : S(src, "category") == "trade-in" ? MissionCategory.TradeIn : default(MissionCategory)      /* the GUARDIANS counter's list (added 2026-12-21) */
                    };
                    if (MissionData.BuiltIn.Any(b => b.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase)) || done.Any(d => d.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase)))
                        m.Name = m.Name + " (" + tag + ")";
                    if (!fixedCounter && i % per == 0)
                    {
                        var at = spots[i / per];
                        int n = i / per + 1, of = (own + per - 1) / per;
                        m.NewCounter = new NewCounter { Use = true, Number = counter, Place = lobby, X = at.X, Y = at.Y, Z = at.Z, Facing = at.Facing, Locked = true,
                            Name = label + " " + n, Text = about + "\n(" + n + " of " + of + ")", Background = 0 };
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
                        if (!maps.ContainsKey(map)) throw new Exception(m.Name + ": no map " + map + " in the game's DATA (run the DLC Importer first)");
                        var sp = (Dictionary<string, object>)b["spawn"];
                        m.Blocks.Add(new Block { Map = map, Title = S(b, "title"), Music = b.ContainsKey("music") ? I(b, "music") : -1,      /* music: the list's track for the block (added 2026-12-21) */ X = F(sp, "x"), Y = F(sp, "y"), Z = F(sp, "z"), Facing = F(sp, "facing"), SpawnLocked = true,
                            SpawnFrom = "found: " + from + "'s own player start" });
                        foreach (Dictionary<string, object> d in L(b, "doors"))
                        {
                            var ar = d.ContainsKey("arrive") ? (Dictionary<string, object>)d["arrive"] : null;
                            string kind = S(d, "kind");
                            m.Doors.Add(new DoorSpot { Id = Next("b" + bn + "-" + kind + "-", m.Doors.Select(x => x.Id)), Block = bn, Kind = kind, X = F(d, "x"), Y = F(d, "y"), Z = F(d, "z"), Facing = F(d, "facing"),
                                ArriveX = ar != null ? F(ar, "x") : 0, ArriveY = ar != null ? F(ar, "y") : 0, ArriveZ = ar != null ? F(ar, "z") : 0, ArriveFacing = ar != null ? F(ar, "facing") : 0,
                                StoryFlags = Kept(d, "afterFlags", "waitsFlag"), Radius = d.ContainsKey("radius") ? F(d, "radius") : 20, AfterFight = S(d, "afterFight"),
                                Model = d.ContainsKey("model") ? I(d, "model") : 0, OpensWithKey = d.ContainsKey("key") && I(d, "key") != 255 ? I(d, "key") : -1 });      // a key door: its model and key (the full game's, added 2026-12-21)
                        }
                        foreach (Dictionary<string, object> g in L(b, "enemies"))
                        {
                            var grp = new EnemyGroup { Id = S(g, "id"), Block = bn, X = F(g, "x"), Y = F(g, "y"), Z = F(g, "z"), Facing = F(g, "facing"), Wake = F(g, "wake"), Walk = F(g, "walk"),
                                Sequencing = g.TryGetValue("waves", out var w) && w is bool wb && wb, SequenceMode = SequencingMode.Waves,
                                RaisesFlag = I(g, "raisesFlag"), WaitsFlag = I(g, "waitsFlag"), StoryFlags = Kept(g, "endsFlag", "sega") };      // the game's own flags and waves (tools/pspi_room.py, added 2026-12-25)
                            foreach (object[] row in L(g, "rows").Cast<object[]>())
                            {
                                var e = new EnemyKind { Enemy = (string)row[0], Count = Convert.ToInt32(row[1]) };
                                if (row.Length > 2 && row[2] is Dictionary<string, object> x)      // its element, level offset and Same wave (added 2026-12-23)
                                {
                                    e.Element = S(x, "element"); e.Level = x.ContainsKey("level") ? I(x, "level") : 0; e.With = x.TryGetValue("with", out var wi) && wi is bool wb2 && wb2;
                                }
                                grp.Enemies.Add(e);
                            }
                            m.Enemies.Add(grp);
                        }
                        var models = MissionData.BoxModels(map).Where(x => x != 0 && x < 30).DefaultIfEmpty(10).ToArray();
                        foreach (Dictionary<string, object> x in L(b, "boxes"))
                        {
                            int k = m.Boxes.Count(o => o.Block == bn);
                            m.Boxes.Add(new BoxSpot { Id = "b" + bn + "-box-" + (k + 1), Block = bn, X = F(x, "x"), Y = F(x, "y"), Z = F(x, "z"), Facing = F(x, "facing"),
                                Model = x.ContainsKey("model") ? I(x, "model") : models[k % models.Length], StoryFlags = Kept(x, "raisesFlag", "waitsFlag"), Hits = I(x, "hits"), DropType = I(x, "dropType"), Slot = 768 + k });
                        }
                        // the full game's scenery, healing pads, PP refills and checkpoints (Map objects; added 2026-12-21)
                        if (b.ContainsKey("things"))
                            foreach (Dictionary<string, object> t in L(b, "things"))
                                m.Things.Add(new ThingSpot { Id = S(t, "id"), Block = bn, Kind = S(t, "kind"), Model = I(t, "model"), X = F(t, "x"), Y = F(t, "y"), Z = F(t, "z"), Facing = F(t, "facing"),
                                    Scale = t.ContainsKey("scale") ? F(t, "scale") : 1f, Locked = true });
                        // keys and laser fences (the full game's free missions, tools/full360_keys.py; added 2026-12-21)
                        if (b.ContainsKey("keys"))
                            foreach (Dictionary<string, object> k in L(b, "keys"))
                                m.Keys.Add(new KeySpot { Id = S(k, "id"), Block = bn, X = F(k, "x"), Y = F(k, "y"), Z = F(k, "z"), Facing = F(k, "facing"), Locked = true, Number = I(k, "kind"),
                                    Appears = S(k, "appears") == "start" ? KeyAppears.FromTheStart : S(k, "appears") == "box" ? KeyAppears.WhenItsBoxBreaks : KeyAppears.WhenItsFightIsDefeated,
                                    Fight = S(k, "fight"), Box = S(k, "box"), Reach = F(k, "reach"), OpenReach = F(k, "openReach") });
                        if (b.ContainsKey("fences"))
                            foreach (Dictionary<string, object> f in L(b, "fences"))
                            {
                                var t = (Dictionary<string, object>)f["terminal"];
                                var fence = new FenceSpot { Id = S(f, "id"), Block = bn, X = F(f, "x"), Y = F(f, "y"), Z = F(f, "z"), EndX = F(f, "x2"), EndY = F(f, "y2"), EndZ = F(f, "z2"), Locked = true,
                                    Model = I(f, "model"), Wall = I(f, "wall"), OpensWithKey = I(f, "key"), Reach = F(f, "reach"), AfterFight = S(f, "afterFight") };
                                fence.Terminal.Block = bn; fence.Terminal.X = F(t, "x"); fence.Terminal.Y = F(t, "y"); fence.Terminal.Z = F(t, "z"); fence.Terminal.Facing = F(t, "facing");
                                fence.Terminal.Model = I(t, "model"); fence.Terminal.Locked = true;
                                m.Fences.Add(fence);
                            }
                    }
                    var problems = MissionData.Check(m, done.Concat(new[] { m })).Where(p => !p.Contains("fine if you want that")).ToList();
                    if (problems.Count > 0)
                    {
                        refused++;
                        Console.WriteLine("left out " + m.Name + ": " + string.Join(" | ", problems.Take(4)));
                        if (!fixedCounter && i % per == 0) throw new Exception("the mission that brings counter " + counter + " was left out; fix it first (" + m.Name + ")");
                        continue;
                    }
                    m.Enabled = !off.Contains(m.Name);      // only as it is saved: the checks count an enabled mission's counter
                    if (!dry) Retry(() => MissionData.Save(m, null), m.Name);
                    m.Enabled = true;
                    done.Add(m);
                    saved++;
                }
                Console.WriteLine((dry ? "checked " : "saved ") + saved + " " + tag + " missions into " + db + "-Missions on counters " + first + "-" + (first + (list.Count - 1) / per) + " in " + lobby + (refused > 0 ? ", " + refused + " left out" : ""));
                return refused > 0 ? 2 : 0;
            }
            catch (Exception e) { Console.WriteLine("failed: " + e); return 1; }
        }

        /// <summary>A mission an earlier run saved: on one of the import's own counters (first .. first + 99). One of the server's counters in that range
        /// (Extra Mode's 320-325, the club's 326-327) holds several imports' missions, so there only the names the list saves count (Again; added 2026-12-22).</summary>
        static bool Ours(Mission m, int first) => (m.NewCounter.Use ? m.NewCounter.Number : m.Counter) is int c && c >= first && c < first + 100
            && (m.NewCounter.Use || !PsuServer.Generated.Counters.Rows.Any(r => r.Number == c));

        /// <summary>Where the counters stand: open floor of the lobby's map in a ring round its player spawn, 70 apart, clear of the lobby's own
        /// doors and objects, facing the spawn.</summary>
        static List<(float X, float Y, float Z, float Facing)> CounterSpots(string data, string lobby, (string Id, string Name, float X, float Y, float Z, float Facing) place, int count, List<(float X, float Z)> standing = null)
        {
            var row = PsuServer.Generated.Zones.Maps.FirstOrDefault(x => x.Id == lobby) ?? throw new Exception("no zone row for " + lobby);
            string path = new[] { "Scene", "Scene2" }.Select(f => Path.Combine(data, f, row.File + ".nbl")).FirstOrDefault(File.Exists) ?? throw new Exception("no map " + row.File);
            var md = MapData.Load(path);
            var busy = PsuServer.Generated.Zones.Doors.Where(d => d.Place == lobby).Select(d => (d.X, d.Z))
                .Concat(PsuServer.Generated.Zones.Objects.Where(o => o.Place == lobby).Select(o => (o.X, o.Z))).Concat(standing ?? new List<(float X, float Z)>()).ToList();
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

        /// <summary>The fields of a list's row the editor only carries along (MissionData's GroupKeys, DoorKeys, BoxKeys), as it keeps them. Added 2026-12-25.</summary>
        static string Kept(Dictionary<string, object> row, params string[] keys)
        {
            var kept = keys.Where(row.ContainsKey).ToDictionary(k => k, k => row[k]);
            return kept.Count == 0 ? "" : new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(kept);
        }

        static float Dist(float ax, float az, float bx, float bz) => (float)Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
        static string Next(string head, IEnumerable<string> used) { int n = 1; var u = new HashSet<string>(used); while (u.Contains(head + n)) n++; return head + n; }
        static string OptS(string[] a, string name, string def) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : def; }
        static int Opt(string[] a, string name, int def) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? int.Parse(a[i + 1]) : def; }
        static string S(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v) : "";
        static int I(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v) : 0;
        static float F(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToSingle(v) : 0f;
        static IEnumerable<object> L(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v is object[] arr ? arr : new object[0];
    }
}
