using System;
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
                    shareService.Start(shareSettings.Port, true);
                    if (shareSettings.Port != shareService.Port) { shareSettings.Port = shareService.Port; shareSettings.Save(); }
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
            explorer = new MissionExplorer(svc, shareSettings, dataDir, pspInstalled, MissionToShare, ImportPack);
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

        /// <summary>A shared pack into the mission list (unsaved), as Import mission does with a file it was given.</summary>
        void ImportPack(string path)
        {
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
            string text = "Imported " + m.Name + " (" + m.Blocks.Count + " blocks, " + m.Enemies.Count + " enemy groups, " + m.Boxes.Count + " boxes).";
            if (notes.Count > 0) text += "\n\n" + string.Join("\n\n", notes);
            if (MessageBox.Show(this, text + "\n\nSave it to MongoDB now, so the server plays it?", "Import mission", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) Save();
            else Say("Imported " + m.Name + ". It isn't saved yet: press Save to MongoDB when it's ready.");
        }
    }
}
