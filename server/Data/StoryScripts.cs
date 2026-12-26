using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// The Ambition of the Illuminus story's staged scenes (added 2026-12-23): the original zone scripts' own routines, words, position flags, camera points and
    /// people, turned to the 360's order (StoryScripts.gz, made offline by convert_scenes.py, an offline tool that is not in the project). A story_scenes.json row of kind "script" plays one when a
    /// player who is alone arrives in its place. The routines the scenes call by name are all the beta's own; its loader took every one of them (825A4128).
    /// </summary>
    public static class StoryScripts
    {
        public const string Kind = "script";

        public sealed class Routine { public string Name; public char Kind; public uint[] Words; public KeyValuePair<int, string>[] Links; }
        public sealed class Scene { public string Id; public int Quest, Area, MapId; public int[] Cast; public Routine[] Routines; public Dictionary<int, string> Texts; public List<Zones.LobbyObject> Objects; }
        public sealed class Person { public int Npc; public string Name; public byte[] Body, Face; public uint[] Parts; }

        static readonly Lazy<(Dictionary<string, Scene> Scenes, Dictionary<int, Person> People)> data = new Lazy<(Dictionary<string, Scene>, Dictionary<int, Person>)>(Read);

        /// <summary>Unpacks the stories in the background as the server starts (added 2026-12-24): the first partner's line or scene had to wait for it, up to a second, and its player with it.</summary>
        public static void Warm() => System.Threading.Tasks.Task.Run(() => { try { Who(0); } catch (Exception e) { Log.Warn("story scripts: " + e.Message); } });

        public static Scene Get(string id) => id != null && data.Value.Scenes.TryGetValue(id, out var s) ? s : null;
        public static Person Who(int npc) => data.Value.People.TryGetValue(npc, out var p) ? p : null;

        /// <summary>The staged scenes of a block, in row order: those of its own map, all from one quest (they number their words by its text file).</summary>
        public static List<Scene> At(Zones.Map map)
        {
            var found = new List<Scene>();
            if (map == null) return found;
            string home = MissionLayouts.Home(map).Id;
            foreach (var row in Zones.StoryScenes.Where(r => r.Kind == Kind && r.Place == home))
            {
                var s = Get(row.Script);
                if (s == null || s.MapId != map.MapId || s.Area != map.Area || found.Count > 0 && found[0].Quest != s.Quest) continue;
                if (s.Texts.Any(t => found.Any(f => f.Texts.TryGetValue(t.Key, out var other) && other != t.Value))) continue;
                found.Add(s);
            }
            return found;
        }

        /// <summary>
        /// A block's own play (story_scenes.json, kind play; added 2026-12-23): Sega's event spots, scan spots, fences and the routines behind them, there for
        /// everyone on every visit, unlike the staged scenes. The Mask 1's trial is the first.
        /// </summary>
        public const string Play = "play";
        public static List<Scene> PlaysAt(Zones.Map map, List<Scene> staged)
        {
            var found = new List<Scene>();
            if (map == null || map.Kind != ZoneFiles.MissionKind) return found;
            string home = MissionLayouts.Home(map).Id;
            foreach (var row in Zones.StoryScenes.Where(r => r.Kind == Play && r.Place == home))
            {
                var s = Get(row.Script);
                if (s == null || s.MapId != map.MapId || s.Area != map.Area) continue;
                var others = staged.Concat(found).ToList();
                if (s.Texts.Any(t => others.Any(f => f.Texts.TryGetValue(t.Key, out var other) && other != t.Value))) { Log.Warn("story play " + s.Id + ": its text numbers are taken, left out"); continue; }
                found.Add(s);
            }
            var set = MissionSets.At(home);      // Sega's own doors, fences, keys and switches of an ordinary mission's block (added 2026-12-25)
            if (set != null && set.MapId == map.MapId && set.Area == map.Area) found.Add(set);
            return found;
        }

        /// <summary>Puts the scenes' words at the numbers their routines use; the server's own words follow them.</summary>
        public static void AddTexts(List<Scene> scenes, List<string> texts)
        {
            foreach (var t in scenes.SelectMany(s => s.Texts))
            {
                while (texts.Count <= t.Key) texts.Add("");
                texts[t.Key] = t.Value;
            }
        }

        /// <summary>
        /// The original's wait for a person's movements (cw_Load_Event_Motion) tries again every frame for ever; its counter starts at 30, goes down and is never
        /// looked at. When the person isn't there the scene stops with the screen dark (2026-12-23). Its debug line for a failed try (10 words) becomes: counter
        /// below -270 (10 seconds) = go on without the movements. The same words cw_Chk_Npc_Load uses for its own limit (0x1A copy, 0x16 less or equal, 0x2D jump if not, 0x2C jump: 825A6398, 825A62F0, 825A6918, 825A6958).
        /// </summary>
        static uint[] NoEndlessWait(string name, uint[] w)
        {
            const int At = 33, End = 54;
            if (name != "cw_Load_Event_Motion" || w.Length != End + 2 || w[At] != 0x46 || w[At + 1] != 6 || w[At + 8] != 0x61 || w[52] != 0x2C || w[53] != unchecked((uint)-42)) return w;
            new uint[] { 0x1A, 0x02, unchecked((uint)-270), 0x16, 0x2D, 2, 0x2C, End - (At + 8), 0x2C, 0 }.CopyTo(w, At);
            return w;
        }

        /// <summary>
        /// The flyer clips when the game's pack hasn't got them: loading one (syscall 0xF3) and playing one (0xF5, then 0x56 waits for its end) become dropping their
        /// numbers (0x1B) and going on, or the game stops with "Disc Read Error". Added 2026-12-23.
        /// </summary>
        static uint[] NoMissingClip(string name, uint[] w)
        {
            if (ZoneFiles.SceneInGame(ZoneFiles.FlyerClip) && ZoneFiles.SceneInGame(ZoneFiles.FlyerClip2)) return w;
            if (name == "movie.play_event" && w.SequenceEqual(new uint[] { 0x61, 0xF5, 0x56, 0 })) return new uint[] { 0x1B, 0x1B, 0x1B, 0x1B, 0 };
            if (name == "cwPreload_Rtm" && w.Length > 3 && w[w.Length - 3] == 0x61 && w[w.Length - 2] == 0xF3) { w[w.Length - 3] = 0x1B; w[w.Length - 2] = 0; }
            return w;
        }

        static byte[] Hex(string h) => Enumerable.Range(0, h.Length / 2).Select(i => Convert.ToByte(h.Substring(i * 2, 2), 16)).ToArray();
        static float F(object v) => Convert.ToSingle(v, System.Globalization.CultureInfo.InvariantCulture);
        static uint[] Words(string b64)
        {
            var b = Convert.FromBase64String(b64);
            var w = new uint[b.Length / 4];
            for (int i = 0; i < w.Length; i++) w[i] = (uint)(b[i * 4] << 24 | b[i * 4 + 1] << 16 | b[i * 4 + 2] << 8 | b[i * 4 + 3]);
            return w;
        }

        static (Dictionary<string, Scene>, Dictionary<int, Person>) Read()
        {
            string json;
            using (var raw = typeof(StoryScripts).Assembly.GetManifestResourceStream("StoryScripts.gz"))
            using (var zip = new GZipStream(raw, CompressionMode.Decompress))
            using (var text = new StreamReader(zip, Encoding.UTF8)) json = text.ReadToEnd();
            var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json);
            object[] List(object o) => (object[])o;
            var routines = List(root["routines"]).Cast<Dictionary<string, object>>().Select(r => new Routine
            {
                Name = (string)r["n"], Kind = ((string)r["k"])[0], Words = NoMissingClip((string)r["n"], NoEndlessWait((string)r["n"], Words((string)r["w"]))),
                Links = List(r["l"]).Select(l => new KeyValuePair<int, string>((int)List(l)[0], (string)List(l)[1])).ToArray()
            }).ToArray();
            var words = List(root["texts"]).Cast<string>().ToArray();
            var scenes = new Dictionary<string, Scene>();
            foreach (var s in List(root["scenes"]).Cast<Dictionary<string, object>>())
            {
                var scene = new Scene { Id = (string)s["id"], Quest = (int)s["quest"], Area = (int)s["area"], MapId = (int)s["map"], Cast = List(s["cast"]).Cast<int>().ToArray(),
                    Routines = List(s["routines"]).Select(i => routines[(int)i]).ToArray(), Texts = new Dictionary<int, string>(), Objects = new List<Zones.LobbyObject>() };
                var t = List(s["texts"]);
                for (int i = 0; i + 1 < t.Length; i += 2) scene.Texts[(int)t[i]] = words[(int)t[i + 1]];
                foreach (var o in List(s["objects"]).Select(List))
                    scene.Objects.Add(new Zones.LobbyObject { Id = scene.Id + "-" + scene.Objects.Count, Place = "", Class = (int)o[0], Type = (int)o[1], X = F(o[2]), Y = F(o[3]), Z = F(o[4]), Rx = F(o[5]), Ry = F(o[6]), Rz = F(o[7]),
                        Params = Hex((string)o[8]), Talk = -1, Lines = new string[0] });
                scenes[scene.Id] = scene;
            }
            var people = List(root["people"]).Cast<Dictionary<string, object>>().Select(p => new Person { Npc = (int)p["npc"], Name = (string)p["name"], Body = Hex((string)p["body"]), Face = Hex((string)p["face"]),
                Parts = List(p["parts"]).Select(x => Convert.ToUInt32(x)).ToArray() }).ToDictionary(p => p.Npc);
            return (scenes, people);
        }
    }
}
