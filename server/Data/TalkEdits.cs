using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// What the people you talk to say (added 2026-11-22: "Make it where we can edit this npc for its tutorial text if we want too and add
    /// options in the level editor program"), changed in the Level Editor's Lobby editor (Edit talk) and kept in MongoDB's
    /// "&lt;mongo_db&gt;-Lobbies" collection "Talk": one row a talking NPC (talk_npcs.json id as _id) {greeting, menu (the first window),
    /// menus [{id, question, back, choices [{label, does}]}], lessons [{id, title, pages []}], lists [{section, pages []}]}.
    /// A row replaces that NPC's greeting and windows (talk_menus.json); its lessons replace or add to guardians_counter.json's (by id), its
    /// lists the lines said before a mission list. Read once as the server starts; a choice that doesn't lead anywhere is left out (with a
    /// line in the log), so a bad row can't break the talk.
    /// </summary>
    public static class TalkEdits
    {
        public const string List = "Talk";
        public const int MaxChoices = 8;
        // the sheets' words (key: lesson id, or the section / door id a list or counter choice opens), then each NPC's own from its row (key: npc id + "/" + that id)
        static readonly Dictionary<string, (string Title, string[] Pages)> lessons = new Dictionary<string, (string, string[])>();
        static readonly Dictionary<string, string[]> listLines = new Dictionary<string, string[]>();
        public static int Count { get; private set; }

        static void Defaults()
        {
            lessons.Clear();
            listLines.Clear();
            foreach (var g in Counters.Guardians)
                if (g.Kind == "lesson") lessons[g.Id] = (g.Title, g.Talk);
                else listLines[g.Id] = g.Talk;
            foreach (var n in Counters.TalkNpcs)
                for (int i = 0; i < n.CounterDoors.Length; i++)
                {
                    if (!listLines.ContainsKey(n.CounterDoors[i])) listLines[n.CounterDoors[i]] = n.CounterTalk[i];
                    listLines[n.Id + "/" + n.CounterDoors[i]] = n.CounterTalk[i];      // 'type-window' is one key for every type clerk, and each says its own words (added 2026-12-26: Clad 6's has others)
                }
        }

        /// <summary>A lesson's speech bubbles as this NPC says it, or null for one nobody wrote.</summary>
        public static string[] LessonPages(string npc, string id)
        {
            if (lessons.Count == 0) Defaults();
            return lessons.TryGetValue(npc + "/" + id, out var own) ? own.Pages : lessons.TryGetValue(id, out var l) ? l.Pages : null;
        }

        /// <summary>What this NPC says before a GUARDIANS section's mission list (section id) or a counter (door id) opens.</summary>
        public static string[] ListLines(string npc, string key)
        {
            if (listLines.Count == 0) Defaults();
            return listLines.TryGetValue(npc + "/" + key, out var own) ? own : listLines.TryGetValue(key, out var p) ? p : new string[0];
        }

        public static void Load(MongoLite db)
        {
            Defaults();
            Count = 0;
            foreach (var doc in db.All(List))
            {
                string id = Text(doc, "_id");
                var npc = Counters.TalkNpcs.FirstOrDefault(n => n.Id == id);
                if (npc == null) { Log.Warn("talk: " + id + " left out: no talking NPC by that name (sheets/talk_npcs.json)"); continue; }

                foreach (var l in Docs(doc, "lessons"))
                {
                    var pages = Pages(l);
                    if (Text(l, "id").Length > 0 && pages.Length > 0) lessons[id + "/" + Text(l, "id")] = (Text(l, "title", Text(l, "id")), pages);
                }
                foreach (var l in Docs(doc, "lists"))
                    if (Text(l, "section").Length > 0) listLines[id + "/" + Text(l, "section")] = Pages(l);

                var menus = Docs(doc, "menus").Select(m => new Counters.TalkMenu { Id = Text(m, "id"), Npc = id, Question = Text(m, "question"), Back = Text(m, "back", "leave"),
                    Labels = Docs(m, "choices").Select(c => Text(c, "label")).ToArray(), Does = Docs(m, "choices").Select(c => Text(c, "does")).ToArray() })
                    .Where(m => m.Id.Length > 0).GroupBy(m => m.Id).Select(g => g.First()).ToList();
                if (menus.Count == 0) { Log.Warn("talk: " + id + " has no windows; the sheet's are kept"); continue; }
                var ids = new HashSet<string>(menus.Select(m => m.Id));
                foreach (var m in menus)
                {
                    var labels = new List<string>(); var does = new List<string>();
                    for (int i = 0; i < m.Labels.Length; i++)
                    {
                        string why = Leads(m.Does[i], ids, npc);
                        if (m.Labels[i].Trim().Length == 0) why = "it has no words";
                        if (why != null) { Log.Warn("talk: " + id + " window " + m.Id + ": choice \"" + m.Labels[i] + "\" left out (" + why + ")"); continue; }
                        if (labels.Count == MaxChoices) { Log.Warn("talk: " + id + " window " + m.Id + ": more than " + MaxChoices + " choices, \"" + m.Labels[i] + "\" left out"); continue; }
                        labels.Add(m.Labels[i]); does.Add(m.Does[i]);
                    }
                    if (labels.Count == 0) { labels.Add("Leave"); does.Add("leave"); }
                    m.Labels = labels.ToArray(); m.Does = does.ToArray();
                    if (Leads(m.Back, ids, npc) != null) m.Back = "leave";
                }
                string first = Text(doc, "menu", npc.Menu);
                npc.Menu = ids.Contains(first) ? first : menus[0].Id;
                if (Text(doc, "greeting").Trim().Length > 0) npc.Greeting = Text(doc, "greeting");
                Counters.TalkMenus = Counters.TalkMenus.Where(m => m.Npc != id).Concat(menus).ToArray();
                Count++;
            }
            if (Count > 0) Log.Info("talk: " + Count + " talking NPC" + (Count == 1 ? "" : "s") + " as the Level Editor has them");
        }

        /// <summary>Null if a choice leads somewhere: leave, menu:&lt;a window of this NPC's&gt;, lesson:&lt;a lesson&gt;, list:&lt;counter&gt;:&lt;section with its door in this NPC's place&gt;, counter:&lt;a counter door in this NPC's place&gt;.</summary>
        static string Leads(string does, ISet<string> menus, Counters.TalkNpc npc)
        {
            var p = (does ?? "").Split(':');
            if (does == "leave") return null;
            if (p.Length == 2 && p[0] == "menu") return menus.Contains(p[1]) ? null : "no window " + p[1];
            if (p.Length == 2 && p[0] == "lesson") return LessonPages(npc.Id, p[1]) != null ? null : "no lesson " + p[1];
            if (does == "type-window") return null;
            if (p.Length == 2 && p[0] == "counter")
            {
                var door = Zones.Doors.FirstOrDefault(d => d.Id == p[1] && d.Place == npc.Place);
                return door != null && Counters.Rows.Any(r => r.Number == door.Counter) ? null : "no counter door " + p[1] + " here";
            }
            if (p.Length == 3 && p[0] == "list")
            {
                var section = Counters.Guardians.FirstOrDefault(g => g.Kind == "section" && g.Id == p[2]);
                var door = section == null ? null : Zones.Doors.FirstOrDefault(d => d.Id == section.Door && d.Place == npc.Place);
                return door != null && Counters.Rows.Any(r => r.Id == p[1] && r.Number == door.Counter) ? null : "no mission list " + p[1] + ":" + p[2] + " here";
            }
            return "\"" + does + "\" isn't leave, menu:, lesson:, list:, counter: or type-window";
        }

        static List<Dictionary<string, object>> Docs(Dictionary<string, object> d, string k) =>
            d.TryGetValue(k, out var v) && v is List<object> l ? l.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();

        static string[] Pages(Dictionary<string, object> d) =>
            d.TryGetValue("pages", out var v) && v is List<object> l ? l.Select(x => Convert.ToString(x, CultureInfo.InvariantCulture).Replace("\r", "")).Where(x => x.Trim().Length > 0).ToArray() : new string[0];

        static string Text(Dictionary<string, object> d, string k, string otherwise = "") => d != null && d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture).Replace("\r", "") : otherwise;
    }
}
