using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using PsuServer.Data;

namespace MissionImporter
{
    // The Lobby editor (creator 2026-11-21): the people, mission counters and shop clerks of the server's lobbies. NPCs and counters go into
    // MongoDB's "<db>-Lobbies" (server/Data/LobbyEdits.cs reads them as it starts); clerks into the shops' database's "Shop Counters".

    /// <summary>Something standing in a lobby: the sky view draws and moves these like a block's things.</summary>
    public abstract class LobbyThing : Placed
    {
        [Browsable(false)] public new int Block { get; set; }
        [Category("Where"), ReadOnly(true), Description("The lobby it stands in.")] public string Place { get; set; } = "";
        /// <summary>A mission's own (shown, changed in the Mission editor).</summary>
        [Browsable(false)] public virtual bool Fixed => false;
        [Browsable(false)] public virtual bool CanDelete => true;
    }

    public sealed class LobbyNpc : LobbyThing
    {
        [Category("NPC"), Description("A name for it here (only the editor shows it).")] public string Name { get; set; } = "";
        [Category("NPC"), Description("Its look: a model number from dev/NPCs.json (0-229).")] public int Model { get; set; }
        [Category("NPC"), Description("How that model looks (dev/NPCs.json).")] public string Looks => LobbyData.LookOf(Model);
        [Browsable(false)] public string Id { get; set; } = "";
        public override string Label => "NPC " + (Name.Length > 0 ? Name : Id) + " (model " + Model + ")";
    }

    public sealed class CityConverter : StringConverter
    {
        public override bool GetStandardValuesSupported(ITypeDescriptorContext c) => true;
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext c) => true;
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext c) => new StandardValuesCollection(new[] { "Clyez City", "Parum", "Neudaiz" });
    }

    /// <summary>A mission counter the Lobby editor made: a door in the lobby that opens its list.</summary>
    public sealed class LobbyCounter : LobbyThing
    {
        [Category("Counter"), Description("Its number. Missions pick it by this number (the Mission tab's Counter), so each counter has its own: 1-255, not one the server or a mission already has.")] public int Number { get; set; }
        [Category("Counter"), Description("Which city's missions it lists. Saving a mission at this counter sets the mission's city to this one.")] [TypeConverter(typeof(CityConverter))] public string City { get; set; } = "Clyez City";
        [Category("Counter"), Description("Its title in the counter's window. Two lines fit (press Enter between them).")] [Editor(typeof(System.ComponentModel.Design.MultilineStringEditor), typeof(System.Drawing.Design.UITypeEditor))] public string Name { get; set; } = "Mission Counter";
        [Category("Counter"), Description("Its words under the title (four short lines fit).")] [Editor(typeof(System.ComponentModel.Design.MultilineStringEditor), typeof(System.Drawing.Design.UITypeEditor))] public string Text { get; set; } = "";
        [Category("Counter"), Description("The picture behind its list: 0 the Colony, 2 Parum, 3 Neudaiz (1 another planet); 4-7 a logo.")] public int Background { get; set; }
        [Category("Counter"), Description("The counter whose missions it lists. Its own number (the usual), or another counter's to be a second way into that list.")] public int ListsMissionsOf { get; set; }
        [Browsable(false)] public string Id { get; set; } = "";
        public override string Label => "Counter " + Number + " " + Name.Replace("\n", " ").Replace("\r", "");
    }

    /// <summary>One of the server's own mission counters: it can be moved, turned and renamed; Restore puts it back.</summary>
    public sealed class ServerCounter : LobbyThing
    {
        [Category("Counter"), ReadOnly(true), Description("The server's counter number (missions name it by this).")] public int Number { get; set; }
        [Category("Counter"), ReadOnly(true)] public string City { get; set; } = "";
        [Category("Counter"), Description("Its title in the counter's window. Two lines fit (press Enter between them).")] [Editor(typeof(System.ComponentModel.Design.MultilineStringEditor), typeof(System.Drawing.Design.UITypeEditor))] public string Name { get; set; } = "";
        [Category("Counter"), Description("Its words under the title.")] [Editor(typeof(System.ComponentModel.Design.MultilineStringEditor), typeof(System.Drawing.Design.UITypeEditor))] public string Text { get; set; } = "";
        [Category("Counter"), Description("The picture behind its list: 0 the Colony, 2 Parum, 3 Neudaiz (1 another planet); 4-7 a logo.")] public int Background { get; set; }
        [Browsable(false)] public string Id { get; set; } = "";
        [Browsable(false)] public ServerCounter Original { get; set; }
        [Browsable(false)] public override bool CanDelete => false;
        public override string Label => "Counter " + Number + " " + Name.Replace("\n", " ").Replace("\r", "") + " (the server's)";
        public bool SameAs(ServerCounter o) => Near(X, o.X) && Near(Y, o.Y) && Near(Z, o.Z) && Near(Facing, o.Facing) && Name == o.Name && Text == o.Text && Background == o.Background;
        internal static bool Near(float a, float b) => Math.Abs(a - b) < 0.05f;
    }

    /// <summary>A shop clerk (the server's shops): moved, turned, another look or greeting. The counter in front moves with them.</summary>
    public sealed class ShopClerk : LobbyThing
    {
        [Category("Clerk"), ReadOnly(true), Description("The shop.")] public string Shop { get; set; } = "";
        [Category("Clerk"), Description("Its look: a model number from dev/NPCs.json. Clerks with the shop moves look right behind a counter.")] public int Model { get; set; }
        [Category("Clerk"), Description("How that model looks (dev/NPCs.json).")] public string Looks => LobbyData.LookOf(Model);
        [Category("Clerk"), Description("Which of the game's 10 greetings it says (0-9).")] public int Greeting { get; set; }
        [Browsable(false)] public string Id { get; set; } = "";
        [Browsable(false)] public ShopClerk Original { get; set; }      // the sheet's (Restore)
        [Browsable(false)] public ShopClerk Loaded { get; set; }        // as the database had it (only changes are written)
        [Browsable(false)] public override bool CanDelete => false;
        public override string Label => "Clerk " + Shop;
        public bool SameAs(ShopClerk o) => ServerCounter.Near(X, o.X) && ServerCounter.Near(Y, o.Y) && ServerCounter.Near(Z, o.Z) && ServerCounter.Near(Facing, o.Facing) && Model == o.Model && Greeting == o.Greeting;
    }

    /// <summary>A saved mission's own counter or NPC: shown so nothing is placed on top of it; changed in the Mission editor.</summary>
    public sealed class MissionMark : LobbyThing
    {
        [Category("From a mission"), ReadOnly(true)] public string Mission { get; set; } = "";
        [Category("From a mission"), ReadOnly(true)] public string What { get; set; } = "";
        [Browsable(false)] public override bool Fixed => true;
        [Browsable(false)] public override bool CanDelete => false;
        public override string Label => What + " of " + Mission + " (Mission editor)";
    }

    /// <summary>Where the server looks for them: the same names as server/Data/LobbyEdits.cs.</summary>
    static class LobbyEdits { public const string Database = "-Lobbies", NpcList = "NPCs", CounterList = "Counters"; }

    public sealed class LobbyInfo
    {
        public string Id, Name, File;
        public float X, Y, Z, Facing;
        public override string ToString() => Name + "   (" + Id + ")";
    }

    public static class LobbyData
    {
        public static List<LobbyInfo> Lobbies = new List<LobbyInfo>();
        public static List<LobbyThing> Things = new List<LobbyThing>();
        static readonly List<ServerCounter> sheetCounters = new List<ServerCounter>();
        static readonly List<ShopClerk> sheetClerks = new List<ShopClerk>();
        static HashSet<string> savedNpcs = new HashSet<string>(), savedCounters = new HashSet<string>();
        static HashSet<int> loadedNumbers = new HashSet<int>();         // the lobby counters' numbers as MongoDB had them (dev/Missions.json lists them as counters too)
        public static bool Changed;

        const string ShopsDatabase = "-Shops", ShopCounters = "Shop Counters";
        const string NpcHowTo = "One row a person standing in a lobby (made with the Level Editor's Lobby editor): place = the lobby's id, model = a number from dev/NPCs.json, x y z facing = where they stand and the way they face (degrees). The server reads this as it starts.";
        const string CounterHowTo = "One row a mission counter in a lobby (Level Editor, Lobby editor). server true: one of the server's own counters (its _id the server's door), moved or renamed; delete the row to put it back. " +
            "Otherwise a new counter: number = the one missions pick (1-255, its own), city = whose missions it lists, missionsFrom = the counter whose list it shows (its own number unless it is a second way into another's), name and text its window's words, background 0-7. The server reads this as it starts.";

        static readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static List<object> Arr(object o) => (o as System.Collections.ArrayList)?.Cast<object>().ToList() ?? (o as object[])?.ToList() ?? new List<object>();
        static Dictionary<string, object> Obj(object o) => o as Dictionary<string, object> ?? new Dictionary<string, object>();
        static string S(Dictionary<string, object> d, string k, string otherwise = "") => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : otherwise;
        static float Fl(object o) { try { return Convert.ToSingle(o, CultureInfo.InvariantCulture); } catch { return 0; } }
        static float Fl(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Fl(v) : 0;
        static int In(Dictionary<string, object> d, string k, int otherwise = 0) => d.TryGetValue(k, out var v) && v != null ? (int)Math.Round(Fl(v)) : otherwise;
        static (float, float, float) At(Dictionary<string, object> d) { var a = Arr(d.TryGetValue("at", out var v) ? v : null); return a.Count == 3 ? (Fl(a[0]), Fl(a[1]), Fl(a[2])) : (0, 0, 0); }

        public static string LookOf(int model) { var m = MissionData.NpcModels.FirstOrDefault(n => n.Model == model); return m.Look ?? "not a model in dev/NPCs.json"; }

        /// <summary>dev/Missions.json's lobbies and the server's own counters and clerks (as the sheets have them).</summary>
        public static void LoadGuide(string devDir)
        {
            Lobbies.Clear(); sheetCounters.Clear(); sheetClerks.Clear();
            string p = Path.Combine(devDir ?? "", "Missions.json");
            if (!File.Exists(p)) return;
            var d = Obj(js.DeserializeObject(File.ReadAllText(p)));
            foreach (var l in Arr(d.TryGetValue("lobbies", out var lo) ? lo : null).Select(Obj))
            {
                var sp = Arr(l.TryGetValue("spawn", out var s) ? s : null);
                Lobbies.Add(new LobbyInfo { Id = S(l, "id"), Name = S(l, "name"), File = S(l, "file"), X = sp.Count == 3 ? Fl(sp[0]) : 0, Y = sp.Count == 3 ? Fl(sp[1]) : 0, Z = sp.Count == 3 ? Fl(sp[2]) : 0, Facing = Fl(l, "facing") });
            }
            foreach (var c in Arr(d.TryGetValue("lobbyCounters", out var lc) ? lc : null).Select(Obj))
            {
                var (x, y, z) = At(c);
                sheetCounters.Add(new ServerCounter { Id = S(c, "id"), Place = S(c, "place"), Number = In(c, "number"), City = S(c, "city"), Name = S(c, "name"), Text = S(c, "text"), Background = In(c, "background"), X = x, Y = y, Z = z, Facing = Fl(c, "facing") });
            }
            foreach (var c in Arr(d.TryGetValue("lobbyClerks", out var lk) ? lk : null).Select(Obj))
            {
                var (x, y, z) = At(c);
                sheetClerks.Add(new ShopClerk { Id = S(c, "id"), Place = S(c, "place"), Shop = S(c, "name"), Model = In(c, "model"), Greeting = In(c, "greeting"), X = x, Y = y, Z = z, Facing = Fl(c, "facing") });
            }
        }

        /// <summary>Whether this server wrote the Lobby editor's part of dev/Missions.json (0.6.183 and later).</summary>
        public static bool GuideHasLobbies => sheetCounters.Count > 0 || sheetClerks.Count > 0;

        static ServerCounter Clone(ServerCounter c) => new ServerCounter { Id = c.Id, Place = c.Place, Number = c.Number, City = c.City, Name = c.Name, Text = c.Text, Background = c.Background, X = c.X, Y = c.Y, Z = c.Z, Facing = c.Facing };
        static ShopClerk Clone(ShopClerk c) => new ShopClerk { Id = c.Id, Place = c.Place, Shop = c.Shop, Model = c.Model, Greeting = c.Greeting, X = c.X, Y = c.Y, Z = c.Z, Facing = c.Facing };

        /// <summary>Everything in the lobbies: the server's counters and clerks with MongoDB's changes, the Lobby editor's NPCs and counters, and the saved missions' own.</summary>
        public static void Load(IEnumerable<Mission> missions)
        {
            Things.Clear(); savedNpcs.Clear(); savedCounters.Clear(); loadedNumbers.Clear();
            List<Dictionary<string, object>> npcRows, counterRows, clerkRows;
            using (var db = MissionData.Db(LobbyEdits.Database)) { npcRows = db.All(LobbyEdits.NpcList); counterRows = db.All(LobbyEdits.CounterList); }
            using (var shops = MissionData.Db(ShopsDatabase)) clerkRows = shops.All(ShopCounters);

            foreach (var o in sheetCounters)
            {
                var c = Clone(o); c.Original = o;
                var row = counterRows.FirstOrDefault(r => S(r, "_id") == o.Id && S(r, "server") == "True");
                if (row != null)
                {
                    c.X = Fl(row, "x"); c.Y = Fl(row, "y"); c.Z = Fl(row, "z"); c.Facing = Fl(row, "facing");
                    c.Name = S(row, "name", c.Name); c.Text = S(row, "text", c.Text); c.Background = In(row, "background", c.Background);
                    savedCounters.Add(o.Id);
                }
                Things.Add(c);
            }
            foreach (var r in counterRows.Where(r => S(r, "server") != "True"))
            {
                var c = new LobbyCounter { Id = S(r, "_id"), Place = S(r, "place"), Number = In(r, "number"), City = S(r, "city", "Clyez City"), Name = S(r, "name"), Text = S(r, "text"),
                    Background = In(r, "background"), X = Fl(r, "x"), Y = Fl(r, "y"), Z = Fl(r, "z"), Facing = Fl(r, "facing") };
                c.ListsMissionsOf = In(r, "missionsFrom", c.Number);
                savedCounters.Add(c.Id); loadedNumbers.Add(c.Number);
                Things.Add(c);
            }
            foreach (var r in npcRows)
            {
                Things.Add(new LobbyNpc { Id = S(r, "_id"), Name = S(r, "name"), Place = S(r, "place"), Model = In(r, "model"), X = Fl(r, "x"), Y = Fl(r, "y"), Z = Fl(r, "z"), Facing = Fl(r, "facing") });
                savedNpcs.Add(S(r, "_id"));
            }
            foreach (var o in sheetClerks)
            {
                var c = Clone(o); c.Original = o;
                var row = clerkRows.FirstOrDefault(r => S(r, "_id") == o.Id);
                if (row != null)
                {
                    c.X = row.ContainsKey("x") ? Fl(row, "x") : c.X; c.Y = row.ContainsKey("y") ? Fl(row, "y") : c.Y; c.Z = row.ContainsKey("z") ? Fl(row, "z") : c.Z;
                    c.Facing = row.ContainsKey("facing") ? Fl(row, "facing") : c.Facing; c.Model = In(row, "model", c.Model); c.Greeting = In(row, "greeting", c.Greeting);
                }
                c.Loaded = Clone(c);
                Things.Add(c);
            }
            foreach (var m in missions)
            {
                if (m.NewCounter.Use)
                    Things.Add(new MissionMark { Mission = m.Name, What = "Counter " + m.NewCounter.Number, Place = m.NewCounter.Place, X = m.NewCounter.X, Y = m.NewCounter.Y, Z = m.NewCounter.Z, Facing = m.NewCounter.Facing });
                foreach (var n in m.Npcs) Things.Add(new MissionMark { Mission = m.Name, What = "NPC model " + n.Model, Place = n.Place, X = n.X, Y = n.Y, Z = n.Z, Facing = n.Facing });
            }
            Changed = false;
        }

        public static IEnumerable<LobbyThing> In(string place) => Things.Where(t => t.Place == place);

        public static string NewId(string stem) { for (int i = 1; ; i++) if (!Things.OfType<LobbyNpc>().Any(n => n.Id == stem + i) && !Things.OfType<LobbyCounter>().Any(c => c.Id == stem + i)) return stem + i; }

        /// <summary>The numbers taken by others: the server's counters, the missions' own, and what dev/Missions.json lists (less the Lobby editor's own, which it lists too).</summary>
        static HashSet<int> TakenNumbers(IEnumerable<Mission> missions)
        {
            var taken = new HashSet<int>(MissionData.Counters.Select(c => c.Number).Where(n => !loadedNumbers.Contains(n)));
            taken.UnionWith(sheetCounters.Select(c => c.Number));
            taken.UnionWith(missions.Where(m => m.NewCounter.Use).Select(m => m.NewCounter.Number));
            taken.Add(115);
            return taken;
        }

        public static int FreeNumber(IEnumerable<Mission> missions)
        {
            var taken = TakenNumbers(missions);
            taken.UnionWith(Things.OfType<LobbyCounter>().Select(c => c.Number));
            for (int n = 5; n <= 255; n++) if (!taken.Contains(n)) return n;
            return 255;
        }

        /// <summary>What would stop the server taking the lobbies as they are.</summary>
        public static List<string> Check(IEnumerable<Mission> missions)
        {
            var p = new List<string>();
            var taken = TakenNumbers(missions);
            var lobbies = new HashSet<string>(Lobbies.Select(l => l.Id));
            foreach (var c in Things.OfType<LobbyCounter>())
            {
                if (c.Number < 1 || c.Number > 255 || c.Number == 115) p.Add(c.Label + ": its number must be 1-255 (not 115, the type counter).");
                else if (taken.Contains(c.Number)) p.Add(c.Label + ": number " + c.Number + " is already a counter (the server's or a mission's): pick another.");
                if (Things.OfType<LobbyCounter>().Count(o => o.Number == c.Number) > 1) p.Add(c.Label + ": two new counters share number " + c.Number + ".");
                if (!lobbies.Contains(c.Place)) p.Add(c.Label + ": \"" + c.Place + "\" is not a lobby.");
                if (c.Background < 0 || c.Background > 7) p.Add(c.Label + ": background is 0-7.");
                bool listsKnown = c.ListsMissionsOf == c.Number || sheetCounters.Any(s => s.Number == c.ListsMissionsOf) || MissionData.Counters.Any(k => k.Number == c.ListsMissionsOf) || Things.OfType<LobbyCounter>().Any(o => o.Number == c.ListsMissionsOf);
                if (!listsKnown) p.Add(c.Label + ": it lists the missions of counter " + c.ListsMissionsOf + ", which isn't a counter.");
            }
            foreach (var c in Things.OfType<ServerCounter>().Where(c => c.Background < 0 || c.Background > 7)) p.Add(c.Label + ": background is 0-7.");
            foreach (var n in Things.OfType<LobbyNpc>())
                if (MissionData.NpcModels.Count > 0 && !MissionData.NpcModels.Any(m => m.Model == n.Model)) p.Add(n.Label + ": model " + n.Model + " is not in dev/NPCs.json.");
            foreach (var c in Things.OfType<ShopClerk>())
            {
                if (MissionData.NpcModels.Count > 0 && !MissionData.NpcModels.Any(m => m.Model == c.Model)) p.Add(c.Label + ": model " + c.Model + " is not in dev/NPCs.json.");
                if (c.Greeting < 0 || c.Greeting > 9) p.Add(c.Label + ": greeting is 0-9.");
            }
            return p;
        }

        static Dictionary<string, object> D(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1] is float f ? (double)f : kv[i + 1];
            return d;
        }

        /// <summary>Writes every lobby's NPCs and counters into MongoDB (rows taken out are deleted), and the clerks that changed into the shops' database.</summary>
        public static string Save()
        {
            int npcs = 0, counters = 0, clerks = 0;
            using (var db = MissionData.Db(LobbyEdits.Database))
            {
                var keepNpcs = new HashSet<string>();
                foreach (var n in Things.OfType<LobbyNpc>())
                {
                    db.Replace(LobbyEdits.NpcList, n.Id, D("_id", n.Id, "name", n.Name, "place", n.Place, "model", n.Model, "x", n.X, "y", n.Y, "z", n.Z, "facing", n.Facing, "howTo", NpcHowTo));
                    keepNpcs.Add(n.Id); npcs++;
                }
                foreach (var gone in savedNpcs.Where(id => !keepNpcs.Contains(id)).ToList()) db.Delete(LobbyEdits.NpcList, gone);
                savedNpcs = keepNpcs;

                var keepCounters = new HashSet<string>();
                foreach (var c in Things.OfType<ServerCounter>().Where(c => !c.SameAs(c.Original)))
                {
                    db.Replace(LobbyEdits.CounterList, c.Id, D("_id", c.Id, "server", true, "place", c.Place, "number", c.Number, "x", c.X, "y", c.Y, "z", c.Z, "facing", c.Facing,
                        "name", c.Name.Replace("\r", ""), "text", c.Text.Replace("\r", ""), "background", c.Background, "howTo", CounterHowTo));
                    keepCounters.Add(c.Id); counters++;
                }
                foreach (var c in Things.OfType<LobbyCounter>())
                {
                    db.Replace(LobbyEdits.CounterList, c.Id, D("_id", c.Id, "server", false, "place", c.Place, "number", c.Number, "city", c.City, "missionsFrom", c.ListsMissionsOf,
                        "x", c.X, "y", c.Y, "z", c.Z, "facing", c.Facing, "name", c.Name.Replace("\r", ""), "text", c.Text.Replace("\r", ""), "background", c.Background, "howTo", CounterHowTo));
                    keepCounters.Add(c.Id); counters++;
                }
                foreach (var gone in savedCounters.Where(id => !keepCounters.Contains(id)).ToList()) db.Delete(LobbyEdits.CounterList, gone);
                savedCounters = keepCounters;
                loadedNumbers = new HashSet<int>(Things.OfType<LobbyCounter>().Select(c => c.Number));
            }
            using (var shops = MissionData.Db(ShopsDatabase))
                foreach (var c in Things.OfType<ShopClerk>().Where(c => !c.SameAs(c.Loaded)))
                {
                    shops.Set(ShopCounters, c.Id, D("x", c.X, "y", c.Y, "z", c.Z, "facing", c.Facing, "model", c.Model, "greeting", c.Greeting));
                    c.Loaded = Clone(c); clerks++;
                }
            Changed = false;
            return npcs + " NPCs, " + counters + " counters" + (clerks > 0 ? ", " + clerks + " clerks changed" : "");
        }

        /// <summary>Puts one of the server's counters or clerks back as the server has it.</summary>
        public static bool Restore(LobbyThing t)
        {
            if (t is ServerCounter c) { var o = c.Original; c.X = o.X; c.Y = o.Y; c.Z = o.Z; c.Facing = o.Facing; c.Name = o.Name; c.Text = o.Text; c.Background = o.Background; return true; }
            if (t is ShopClerk k) { var o = k.Original; k.X = o.X; k.Y = o.Y; k.Z = o.Z; k.Facing = o.Facing; k.Model = o.Model; k.Greeting = o.Greeting; return true; }
            return false;
        }

        /// <summary>Missions that list at a counter number (so deleting that counter leaves them nowhere).</summary>
        public static List<string> MissionsAt(int number, IEnumerable<Mission> missions) => missions.Where(m => !m.NewCounter.Use && m.Counter == number).Select(m => m.Name).Distinct().ToList();
    }
}
