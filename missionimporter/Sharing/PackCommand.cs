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
    }
}
