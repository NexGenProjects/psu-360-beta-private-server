using System;
using NpcViewer;
using System.IO;
using System.Linq;

namespace MissionImporter.Sharing
{
    /// <summary>
    /// Mission packs from the command line (added 2026-12-22), to check them without the window:
    ///   --profile &lt;game folder&gt;                                   the Xbox 360 profile packs are signed as
    ///   --pack &lt;game folder&gt; &lt;mission name&gt; &lt;out.psumission&gt; [picture]   pack a saved or built-in mission; picture: its map image (else one is drawn)
    ///   --pack-all &lt;game folder&gt; &lt;out folder&gt;                        packs every mission of the list by itself, opens each again and says which fail and why (added 2026-12-25)
    ///   --pack-set &lt;game folder&gt; &lt;out.psumission&gt;                    the whole list as one pack (MissionSet), opened again and compared, mission by mission (added 2026-12-25)
    ///   --open-pack &lt;game folder&gt; &lt;pack&gt; [image out.jpg]               check a pack and say what is in it
    /// </summary>
    static class PackCommand
    {
        public static int Run(string[] a)
        {
            try
            {
                string data = MainForm.FindData(a[1], a[1]);
                string root = XeniaProfile.GameRoot(data) ?? XeniaProfile.GameRoot(a[1]) ?? a[1];
                if (a[0] == "--profile")
                {
                    foreach (var x in XeniaProfile.All(root)) Console.WriteLine("profile " + x);
                    var p = XeniaProfile.Current(root);
                    Console.WriteLine(p == null ? "signed in: none. " + Trust.NoProfile : "signed in: " + p);
                    return p == null ? 2 : 0;
                }
                if (data == null) throw new Exception("no DATA folder in " + a[1]);
                string dev = Path.Combine(a[1], "dev");
                if (!Directory.Exists(dev)) dev = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "dev");
                MissionData.LoadReference(dev);
                MissionData.ReadServerSettings();
                var psp = PspMaps.InstalledMaps(data);
                if (a[0] == "--pack")
                {
                    var profile = XeniaProfile.Current(root);
                    if (profile == null) { Console.WriteLine("refused: " + Trust.NoProfile); return 2; }
                    var m = MissionData.LoadImported().FirstOrDefault(x => x.Name == a[2]) ?? MissionData.BuiltIn.First(x => x.Name == a[2]);
                    byte[] image = a.Length > 4 ? MapImage.FromPicture(a[4]) : MapImage.Make(m, data);
                    string id = MissionPack.Write(m, a[3], data, psp, "check", image, profile);
                    Console.WriteLine("packed " + m.Name + " as " + profile + ": " + new FileInfo(a[3]).Length + " bytes (map image " + image.Length + "), id " + id);
                    return 0;
                }
                if (a[0] == "--pack-all") return All(a[2], data, psp, root);
                if (a[0] == "--pack-set") return Set(a[2], data, psp, root);
                var o = MissionPack.Open(a[2]);
                var c = o.Manifest.creator;
                Console.WriteLine("pack " + o.Manifest.name + " (" + o.Manifest.blocks + " blocks, up to rank " + o.Manifest.maxRank + "), id " + o.Id);
                Console.WriteLine("made by " + c.name + " (" + c.xuid + "), key " + c.fingerprint + ": " + Trust.Say(o.Status) + "; signature good");
                foreach (var e in o.Manifest.entries) Console.WriteLine("  " + e.name + " " + e.size + " bytes (" + e.packed + " packed)");
                if (a.Length > 3 && o.Image != null) File.WriteAllBytes(a[3], o.Image);
                var mission = MissionPack.ImportMission(a[2], data, psp, out var notes);
                Console.WriteLine("reads as " + mission.Name + ": " + mission.Blocks.Count + " blocks, " + mission.Enemies.Count + " groups, " + mission.Models.Count + " models");
                foreach (var n in notes) Console.WriteLine("  " + n);
                return 0;
            }
            catch (Exception e) { Console.WriteLine("failed: " + e.Message); return 1; }
        }

        /// <summary>Throws when a mission isn't what it was after a pack and back: everything saved of it but this PC's own marks and its models' places.</summary>
        static void Same(Mission a, Mission b)
        {
            var js = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            string One(Mission m)
            {
                var d = (System.Collections.Generic.Dictionary<string, object>)js.DeserializeObject(js.Serialize(m)); d.Remove("SavedAs");
                foreach (System.Collections.Generic.Dictionary<string, object> s in (object[])d["Models"]) { s.Remove("Package"); s.Remove("Source"); s.Remove("IsConverted"); }
                return js.Serialize(Sorted(d));
            }
            // .NET hands out a class's properties in no fixed order
            object Sorted(object v) => v is System.Collections.Generic.Dictionary<string, object> q ? q.OrderBy(k => k.Key, StringComparer.Ordinal).ToDictionary(k => k.Key, k => Sorted(k.Value)) : v is object[] l ? l.Select(Sorted).ToArray() : v;
            string x = One(a), y = One(b);
            if (x == y) return;
            int i = 0; while (i < x.Length && i < y.Length && x[i] == y[i]) i++;
            throw new Exception("differs at " + x.Substring(Math.Max(0, i - 60), Math.Min(120, x.Length - Math.Max(0, i - 60))) + " <> " + y.Substring(Math.Max(0, i - 20), Math.Min(80, y.Length - Math.Max(0, i - 20))));
        }

        static int Set(string path, string data, System.Collections.Generic.Dictionary<string, PspMaps.Installed> psp, string root)
        {
            var profile = XeniaProfile.Current(root);
            if (profile == null) { Console.WriteLine("refused: " + Trust.NoProfile); return 2; }
            var clock = System.Diagnostics.Stopwatch.StartNew(); long T() { long t = clock.ElapsedMilliseconds; clock.Restart(); return t; }
            var all = MissionData.LoadImported(); Console.WriteLine(all.Count + " missions read, " + T() + " ms");
            var left = new System.Collections.Generic.List<string>();
            MissionSet.Write("All missions of " + profile.Gamertag, all, path, data, psp, "check", profile, left);
            foreach (var l in left) Console.WriteLine("LEFT OUT " + l);
            Console.WriteLine("packed, " + T() + " ms, " + new FileInfo(path).Length + " bytes");
            var o = MissionPack.Open(path); var p = SharedPack.Read(path);
            Console.WriteLine("opened, " + T() + " ms: " + o.Manifest.missions.Count + " missions, " + o.Manifest.maps.Count + " maps named, " + o.Manifest.entries.Count + " files, listing " + p.ManifestBytes.Length + " bytes");
            var back = MissionSet.Missions(path, data, psp, null, new System.Collections.Generic.List<string>()).ToDictionary(m => m.Name);
            int bad = left.Count;
            foreach (var m in all) try { if (left.All(l => !l.StartsWith(m.Name + ": "))) Same(m, back[m.Name]); } catch (Exception e) { bad++; if (bad < 8) Console.WriteLine("BAD " + m.Name + ": " + e.Message); }
            Console.WriteLine(back.Count + " read back, " + T() + " ms; " + Needs.Line(Needs.Of(o.Manifest, data, psp), out _));
            Console.WriteLine(bad == 0 ? "SET CHECK PASSED" : "SET CHECK FAILED: " + bad); return bad == 0 ? 0 : 1;
        }

        static int All(string to, string data, System.Collections.Generic.Dictionary<string, PspMaps.Installed> psp, string root)
        {
            var profile = XeniaProfile.Current(root);
            if (profile == null) { Console.WriteLine("refused: " + Trust.NoProfile); return 2; }
            Directory.CreateDirectory(to);
            var all = MissionData.LoadImported(); all.AddRange(MissionData.BuiltIn.Where(b => all.All(x => x.Name != b.Name)));
            int good = 0, n = 0; long bytes = 0; string path = Path.Combine(to, "one.psumission");
            foreach (var m in all)
            {
                n++; string step = "models";
                try
                {
                    Needs.ConvertModels(m, data);
                    step = "map image"; var image = MapImage.Make(m, data);
                    step = "pack"; MissionPack.Write(m, path, data, psp, "check", image, profile);
                    step = "open"; var o = MissionPack.Open(path);
                    step = "needs"; Needs.Of(o.Manifest, data, psp);
                    step = "listing"; SharedPack.Read(path);
                    step = "import"; var back = MissionPack.ImportMission(path, data, psp, out _);
                    step = "compare"; Same(m, back);
                    good++; bytes += new FileInfo(path).Length;
                }
                catch (Exception e) { Console.WriteLine("FAILED " + m.Name + " | " + step + " | " + e.GetType().Name + ": " + e.Message.Replace("\r", "").Replace("\n", " ") + " | " + (e.StackTrace ?? "").Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Contains("MissionImporter") || x.Contains("NpcViewer"))); }
                if (n % 50 == 0) { Console.WriteLine(n + " of " + all.Count); Console.Out.Flush(); }
            }
            Console.WriteLine(good + " of " + all.Count + " missions pack, " + bytes + " bytes in all");
            return good == all.Count ? 0 : 1;
        }
    }
}
