using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using MissionImporter.Sharing;
using NpcViewer;

namespace MissionImporter
{
    /// <summary>
    /// The Level Editor's side of mission sharing (added 2026-12-22): the button under the mission list that opens Mission Explorer Online,
    /// the peer service's life (it starts with the editor once the player has opened Mission Explorer Online, and stops when the editor
    /// closes), and importing a shared pack as File > Import mission does. MainForm.cs has one line for this: missionsBox.Controls.Add(ShareButton()).
    /// </summary>
    public sealed partial class MainForm
    {
        PeerService shareService;
        ShareSettings shareSettings;
        MissionExplorer explorer;

        /// <summary>"Mission Explorer Online..." under the mission list; starts sharing with the editor when the player has used it before.</summary>
        Button ShareButton()
        {
            var b = new Button { Text = "Mission Explorer Online (shared missions)...", Dock = DockStyle.Bottom, Height = 28 };
            b.Click += (s, e) => ShowExplorer();
            Shown += (s, e) =>
            {
                if (Shot != null) return;
                shareSettings = ShareSettings.Load();
                if (shareSettings.Enabled) Task.Run(() => StartSharing());      // off the window's thread: the shared folder's packs are hashed as it starts
            };
            FormClosed += (s, e) => { try { shareService?.Dispose(); } catch { } };
            return b;
        }

        /// <summary>"Mission Explorer Online" in the File menu, the same window as the button under the mission list (added 2026-12-23).</summary>
        ToolStripItem ShareItem(ToolStripMenuItem file) => file.DropDownItems.Add("Mission Explorer Online", null, (s, e) => ShowExplorer());

        readonly object shareLock = new object();

        PeerService StartSharing()
        {
            lock (shareLock)
            {
                if (shareService != null) return shareService;
                shareSettings = shareSettings ?? ShareSettings.Load();
                try
                {
                    var lib = new ShareLibrary { CapBytes = (long)shareSettings.CapMB << 20 };
                    shareService = new PeerService(lib);
                    shareService.Start(0, true);      // a new port, picked at random, each time the Level Editor starts
                    if (shareSettings.Internet) shareService.SetInternet(true);
                }
                catch (Exception e)
                {
                    string msg = "Mission sharing couldn't start: " + e.Message;
                    try { BeginInvoke((Action)(() => Say(msg))); } catch { }
                    shareService = null;
                }
                return shareService;
            }
        }

        void ShowExplorer()
        {
            if (explorer != null && !explorer.IsDisposed) { explorer.Activate(); return; }
            var svc = StartSharing();
            if (svc == null) { MessageBox.Show(this, "Mission sharing couldn't start: see the line at the bottom of the Level Editor.", "Mission Explorer Online"); return; }
            if (!shareSettings.Enabled) { shareSettings.Enabled = true; shareSettings.Save(); }
            explorer = new MissionExplorer(svc, shareSettings, dataDir, pspInstalled, MissionToShare, ImportPack, SetUpPack) { AllMine = MissionsToShare };
            explorer.Show(this);
        }

        /// <summary>The mission open in the editor with the grids' edits in it, as Export mission takes it.</summary>
        Mission MissionToShare()
        {
            if (current == null) return null;
            Validate();
            foreach (var g in new[] { ranks, kinds, drops, rewards }) g.EndEdit();
            ReadKinds(); ReadDrops();
            return current;
        }

        /// <summary>Every mission of the list but the server's own ones as they come (everyone has those). Which are other players' is Taken.FromOthers' to say.</summary>
        List<Mission> MissionsToShare() { MissionToShare(); return imported.ToList(); }

        /// <summary>
        /// Get and set up with no window, for checks (--setup-check): shares mission name from the game folder with a model file put in its first block unconverted,
        /// then takes the pack as another PC would. Needs PSU_SHARE_CHECK (a folder for what it writes) and MELTY_NET_DIR with a throwaway mongo_db. Added 2026-12-24.
        /// </summary>
        internal static int SetUpCheck(string game, string mission, string modelFile, string outPack, string bareData, string name, Action<string> say)
        {
            string check = Environment.GetEnvironmentVariable("PSU_SHARE_CHECK");
            if (string.IsNullOrEmpty(check)) throw new Exception("PSU_SHARE_CHECK isn't set");
            var f = new MainForm(game);
            f.Start(game);      // as the window does when it opens; the reference lists are read from beside the program
            if (!MissionData.MongoDb.StartsWith("PSUCopy")) throw new Exception("the database isn't a throwaway one: " + MissionData.MongoDb);
            bool ok = true; void Check(string what, bool good) { say((good ? "ok   " : "BAD  ") + what); ok &= good; }
            var src = MissionData.BuiltIn.FirstOrDefault(x => x.Name == mission) ?? MissionData.BuiltIn.First(x => x.Enemies.Count > 0 && x.Blocks.Count > 0);
            var m = MissionData.Copy(src, name);
            for (int i = 0; i < 2; i++) m.Models.Add(new ModelSpot { Id = "m" + i, Block = 1, Source = modelFile, Size = 1, X = m.Blocks[0].X + 20 * i, Y = m.Blocks[0].Y, Z = m.Blocks[0].Z });
            m.Models.Add(new ModelSpot { Id = "big", Block = 1, Source = modelFile, Size = 2, X = m.Blocks[0].X, Y = m.Blocks[0].Y, Z = m.Blocks[0].Z + 20 });
            say(string.Join("; ", Needs.ConvertModels(m, Path.Combine(check, "DATA"))));
            Check("all three placed models converted, two sizes, two packages", m.Models.All(x => x.IsConverted) && m.Models.Select(x => x.Package).Distinct().Count() == 2);
            m.Blocks[0].Music = 5;
            string id = MissionPack.Write(m, outPack, f.dataDir, f.pspInstalled, "check", MapImage.Make(m, f.dataDir), XeniaProfile.Current(XeniaProfile.GameRoot(f.dataDir)));
            var o = MissionPack.Open(outPack);
            Check("the pack carries mission, picture and both models: " + string.Join(", ", o.Files.Select(x => x.Key.Substring(0, Math.Min(14, x.Key.Length)) + " " + x.Value.Length)), o.Files.Count(x => x.Key.StartsWith("models/")) == 2);
            Check("it names " + o.Manifest.enemies.Count + " enemies, music " + string.Join(",", o.Manifest.music) + ", maps " + string.Join(",", o.Manifest.maps.Select(x => x.File + ":" + (x.Source ?? "beta"))), o.Manifest.enemies.Count > 0 && o.Manifest.music.Contains("xa_MYROOM.adx"));
            Check("this PC: " + Needs.Line(Needs.Of(o.Manifest, f.dataDir, f.pspInstalled), out bool ready), ready);
            Needs.Reread();
            var none = Needs.Of(o.Manifest, bareData, new Dictionary<string, PspMaps.Installed>());
            Check("a PC with an empty game: " + Needs.Line(none, out bool bare), !bare && none.Count(n => !n.Have) > 0);
            Needs.Reread();
            // another PC: its converted models and the file they came from are gone
            foreach (var p in m.Models.Select(x => x.Package).Distinct()) File.Delete(p);
            var sp = SharedPack.Read(outPack);
            say(f.SetUpPack(outPack, sp));
            var back = MissionData.LoadImported().FirstOrDefault(x => x.Name == name);
            Check("saved, read back from the database", back != null);
            Check("its models are on this PC and read as the game reads them", back != null && back.Models.Count == 3 && back.Models.All(x => File.Exists(x.Package) && LowPoly.ReadBack(File.ReadAllBytes(x.Package), out _).Tris.Count > 0));
            Check("blocks, fights, boxes and doors are all there", back != null && back.Blocks.Count == m.Blocks.Count && back.Enemies.Count == m.Enemies.Count && back.Boxes.Count == m.Boxes.Count && back.Doors.Count == m.Doors.Count);
            Check("remembered as this creator's, for updates", Taken.Of(name, o.Manifest.creator.fingerprint)?.Id == id);
            say(ok ? "SETUP CHECK PASSED" : "SETUP CHECK FAILED");
            return ok ? 0 : 1;
        }

        /// <summary>A set set up with no window, for checks (--setup-set): every mission of it into a throwaway database, then again (each must take its own place, none twice). As SetUpCheck. Added 2026-12-25.</summary>
        internal static int SetUpSetCheck(string game, string pack, Action<string> say)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PSU_SHARE_CHECK"))) throw new Exception("PSU_SHARE_CHECK isn't set");
            var f = new MainForm(game); f.Start(game);
            if (!MissionData.MongoDb.StartsWith("PSUCopy")) throw new Exception("the database isn't a throwaway one: " + MissionData.MongoDb);
            bool ok = true; void Check(string what, bool good) { say((good ? "ok   " : "BAD  ") + what); ok &= good; }
            var p = SharedPack.Read(pack); int n = p.Manifest.missions.Count; var clock = System.Diagnostics.Stopwatch.StartNew();
            int before = MissionData.LoadImported().Count;
            say(f.PutSet(pack, p, p.Manifest.missions) + " (" + clock.ElapsedMilliseconds + " ms)");
            var got = MissionData.LoadImported();
            Check(before + " missions before, " + got.Count + " now, of " + n + " in the pack", got.Count == before + n);
            Check("every quest number is its own", got.Select(m => m.Quest).Distinct().Count() == got.Count);
            Check("none is without blocks", got.All(m => m.Blocks.Count > 0));
            Check("fences keep their terminals", got.Where(m => m.Fences.Count > 0).All(m => m.Fences.All(x => x.Terminal?.Fence == x && x.End?.Fence == x)));
            clock.Restart(); say(f.PutSet(pack, p, p.Manifest.missions.Take(40).ToList()) + " (" + clock.ElapsedMilliseconds + " ms)");
            Check("set up again they take their own places", MissionData.LoadImported().Count == before + n);
            say(ok ? "SET UP SET CHECK PASSED" : "SET UP SET CHECK FAILED");
            return ok ? 0 : 1;
        }

        /// <summary>
        /// A shared pack made ready to play in one go (Get and set up, added 2026-12-24): in the mission list and saved, with a name and quest number of its own.
        /// A newer pack by the creator an earlier one came from takes that mission's place, when the player agrees. Returns what happened, in plain words.
        /// </summary>
        string SetUpPack(string path, SharedPack p)
        {
            if (MissionSet.Is(p.Manifest)) return SetUpSet(path, p);
            var m = MissionFile.Import(path, dataDir, pspInstalled, out _);
            string shared = p.Manifest.name;
            var was = Taken.Of(shared, p.Fingerprint);
            bool Free(string n) => !MissionData.BuiltIn.Any(b => b.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) && !AllMissions().Any(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
            var old = was == null ? null : imported.FirstOrDefault(x => x.Name.Equals(was.Mission, StringComparison.OrdinalIgnoreCase));
            if (old != null)
            {
                var r = MessageBox.Show(this, "You already have \"" + old.Name + "\", set up from " + p.Creator + "'s pack before." + (was.Id == p.Id ? " This is the same version." : " This is another version of it.") +
                    "\n\nYes: put this one in its place (changes you made to yourself are lost).\nNo: keep both.", "Get and set up", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return "Nothing was changed.";
                if (r == DialogResult.No) old = null;
            }
            if (old != null) { m.Name = old.Name; m.Quest = old.Quest; }
            else
            {
                m.Name = shared;
                if (!Free(m.Name)) m.Name = shared + " by " + p.Creator;
                for (int i = 2; !Free(m.Name); i++) m.Name = shared + " by " + p.Creator + " " + i;
                if (m.Quest == 0 || imported.Any(x => x.Quest == m.Quest) || MissionData.UsedQuests.Contains(m.Quest)) m.Quest = MissionData.NextQuest(imported);
            }
            m.ServerOwn = false; m.Changed = false; m.SavedAs = null;
            MissionData.NumberBoxes(m);
            var hard = MissionData.Check(m, imported.Where(x => x != old)).Where(x => !x.Contains("fine if you want that")).ToList();
            string where = MissionData.Counters.Where(c => c.Number == m.Counter).Select(c => c.Name + " in " + c.City).FirstOrDefault() ?? "its counter";
            bool saved = false; string no = null;
            try { MissionData.Save(m, null); m.SavedAs = m.Name; m.HadOwnDrops = m.Drops.Count > 0; mongoOk = true; saved = true; }
            catch (Exception e) { no = e.Message; }
            if (old != null) imported.Remove(old);
            imported.Add(m);
            FillMissions();
            missions.SelectedItem = m;
            Taken.Note(m.Name, p.Manifest, p.Id);
            if (!saved) return m.Name + " is in your list, but it couldn't be saved (" + no + "): press Save to MongoDB when it runs.";
            if (hard.Count > 0) return m.Name + " is set up, but the server leaves it out until this is fixed: " + hard[0];
            return m.Name + " is ready: start your server again and take it at " + where + ".";
        }

        /// <summary>A set (many missions in one pack, added 2026-12-25): the player ticks which, those they have already are left unticked, and all are saved in one go.</summary>
        string SetUpSet(string path, SharedPack p)
        {
            var here = new HashSet<string>(AllMissions().Select(m => m.Name), StringComparer.OrdinalIgnoreCase);
            var from = Taken.Load().Where(r => r.Fingerprint == p.Fingerprint).GroupBy(r => r.Shared).ToDictionary(g => g.Key, g => g.Last());
            using (var c = new MissionChooser("Get and set up", "Tick the missions of " + p.Creator + "'s pack you want. Ones you have already are left unticked: tick one to put this version in place of the one you got from " + p.Creator +
                " before, or to keep it beside your own.", "Set up", p.Manifest.missions.Select(n => (n, from.ContainsKey(n) ? "you have it from this creator" : here.Contains(n) ? "you have one of this name" : "", !from.ContainsKey(n) && !here.Contains(n)))))
            {
                if (c.ShowDialog(explorer ?? (IWin32Window)this) != DialogResult.OK) return "Nothing was changed.";
                using (var w = new Form { Text = "Setting up missions", Width = 420, Height = 110, FormBorderStyle = FormBorderStyle.FixedDialog, ControlBox = false, StartPosition = FormStartPosition.CenterScreen, ShowInTaskbar = false })
                {
                    var bar = new ProgressBar { Dock = DockStyle.Bottom, Height = 22 }; var says = new Label { Dock = DockStyle.Fill, Padding = new Padding(8) };
                    w.Controls.Add(says); w.Controls.Add(bar); w.Show(this);
                    return PutSet(path, p, c.Chosen, (i, n, name) => { bar.Maximum = Math.Max(1, n); bar.Value = Math.Min(i, bar.Maximum); says.Text = name; Application.DoEvents(); });
                }
            }
        }

        /// <summary>The chosen missions of a set into the list and saved: one had from this creator before is replaced, a name or quest number taken here gets another.</summary>
        internal string PutSet(string path, SharedPack p, List<string> chosen, Action<int, int, string> progress = null)
        {
            var notes = new List<string>(); var no = new List<string>(); var done = new List<(string, string)>();
            var missions = MissionSet.Missions(path, dataDir, pspInstalled, new HashSet<string>(chosen), notes);
            var from = Taken.Load().Where(r => r.Fingerprint == p.Fingerprint).GroupBy(r => r.Shared).ToDictionary(g => g.Key, g => g.Last().Mission);
            var names = new HashSet<string>(AllMissions().Select(x => x.Name).Concat(MissionData.BuiltIn.Select(b => b.Name)), StringComparer.OrdinalIgnoreCase);
            var quests = new HashSet<int>(imported.Select(x => x.Quest).Concat(MissionData.UsedQuests));
            for (int i = 0; i < missions.Count; i++)
            {
                var m = missions[i]; string shared = m.Name;
                progress?.Invoke(i, missions.Count, shared);
                var old = from.TryGetValue(shared, out var was) ? imported.FirstOrDefault(x => x.Name.Equals(was, StringComparison.OrdinalIgnoreCase)) : null;
                if (old != null) { m.Name = old.Name; m.Quest = old.Quest; }
                else
                {
                    if (names.Contains(m.Name)) m.Name = shared + " by " + p.Creator;
                    for (int k = 2; names.Contains(m.Name); k++) m.Name = shared + " by " + p.Creator + " " + k;
                    if (m.Quest == 0 || quests.Contains(m.Quest)) m.Quest = MissionData.NextQuest(imported);
                }
                m.ServerOwn = false; m.Changed = false; m.SavedAs = null;
                try
                {
                    MissionData.NumberBoxes(m);
                    try { MissionData.Save(m, null); }
                    catch (IOException) when (done.Count > 0) { System.Threading.Thread.Sleep(1500); MissionData.Save(m, null); }      // MongoDB was there a moment ago: once more
                    m.SavedAs = m.Name; m.HadOwnDrops = m.Drops.Count > 0; mongoOk = true;
                    if (old != null) imported.Remove(old);
                    imported.Add(m); names.Add(m.Name); quests.Add(m.Quest); done.Add((m.Name, shared));
                }
                catch (Exception e) { no.Add(shared + ": " + e.Message); if (done.Count == 0 && no.Count == 3) break; }      // MongoDB isn't running, most likely: no need to try them all
            }
            progress?.Invoke(missions.Count, missions.Count, "Filling the list");
            Taken.Note(done, p.Manifest, p.Id);
            FillMissions();
            if (done.Count > 0) missions_Select(done[0].Item1);
            return done.Count + " of " + chosen.Count + " missions are ready: start your server again to play them." + (no.Count > 0 ? " " + no.Count + " couldn't be saved (" + no[0] + ")." : "") +
                (notes.Count > 0 ? " " + notes.Count + " need a map this PC lacks or has another version of." : "");
        }
        void missions_Select(string name) { var m = imported.FirstOrDefault(x => x.Name == name); if (m != null) missions.SelectedItem = m; }

        /// <summary>A shared pack into the mission list (unsaved), as Import mission does with a file it was given.</summary>
        void ImportPack(string path)
        {
            SharedPack pack = null;
            try { var set = pack = SharedPack.Read(path); if (MissionSet.Is(set.Manifest)) { Say(SetUpSet(path, set)); return; } } catch (InvalidDataException) { }
            Mission m; List<string> notes;
            try { m = MissionFile.Import(path, dataDir, pspInstalled, out notes); }
            catch (Exception e) { MessageBox.Show(this, "That mission couldn't be read: " + e.Message, "Import mission"); return; }
            bool own = MissionData.BuiltIn.Any(b => b.Name == m.Name);
            if (!own && AllMissions().Any(x => x.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase)))
            {
                var r = MessageBox.Show(this, "There is already a mission called \"" + m.Name + "\" here.\n\nYes: import it as \"" + m.Name + " (imported)\".\nNo: import it under the same name (saving then asks to replace the one here).",
                    "Import mission", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return;
                if (r == DialogResult.Yes) m.Name = m.Name + " (imported)";
            }
            m.ServerOwn = own; m.Changed = false;
            if (!own && (m.Quest == 0 || imported.Any(x => x.Quest == m.Quest) || MissionData.UsedQuests.Contains(m.Quest))) m.Quest = MissionData.NextQuest(imported);
            MissionData.NumberBoxes(m);
            imported.Add(m);
            FillMissions();
            missions.SelectedItem = m;
            if (pack != null) Taken.Note(m.Name, pack.Manifest, pack.Id);      // remembered as this maker's, as Get and set up does (added 2026-12-26: it can be rated then)
            string text = "Imported " + m.Name + " (" + m.Blocks.Count + " blocks, " + m.Enemies.Count + " enemy groups, " + m.Boxes.Count + " boxes).";
            if (notes.Count > 0) text += "\n\n" + string.Join("\n\n", notes);
            if (MessageBox.Show(this, text + "\n\nSave it to MongoDB now, so the server plays it?", "Import mission", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) Save();
            else Say("Imported " + m.Name + ". It isn't saved yet: press Save to MongoDB when it's ready.");
        }
    }
}
