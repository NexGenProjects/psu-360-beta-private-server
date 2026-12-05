using System;                              // Core CLR types (Action, EventArgs, Math, StringComparison)
using System.Collections.Generic;          // List<T> for tracking Mission-mode vs Lobby-mode controls and toolbar items
using System.Drawing;                      // GDI+ Font and Color constants for dark-theme labels and lock icons
using System.Drawing.Text;                 // InstalledFontCollection check for emoji padlock glyph availability
using System.Linq;                         // LINQ queries over LobbyData.Things, Lobbies, and Mission counters
using System.Windows.Forms;                // WinForms Panel, ListBox, PropertyGrid, Button, and MessageBox dialogs

namespace MissionImporter
{
    /// <summary>
    /// The Lobby editor (Change mode, 2026-11-21): pick a lobby, see it from above with its counters, shop clerks and people; place
    /// NPCs and new mission counters (Place: NPC / Counter, then click), move and turn anything that isn't a mission's own, and Save to MongoDB.
    /// The server takes them from its next start (server/Data/LobbyEdits.cs).
    /// </summary>
    public sealed partial class MainForm
    {
        bool lobbyMode, lobbiesLoaded;
        readonly List<ToolStripItem> missionOnlyItems = new List<ToolStripItem>();
        readonly List<Control> missionOnlyTools = new List<Control>(), lobbyOnlyTools = new List<Control>();
        ToolStripMenuItem missionModeItem, lobbyModeItem;
        readonly ListBox lobbyList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Segoe UI", 9.5f) };
        readonly ListBox lobbyThings = new ListBox { Dock = DockStyle.Top, Height = 220, IntegralHeight = false };
        readonly PropertyGrid lobbyGrid = new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false, HelpVisible = true, PropertySort = PropertySort.Categorized };
        readonly List<Control> missionLeft = new List<Control>(), missionRight = new List<Control>();
        Panel lobbyLeft, lobbyRight;
        Button lobbyLockBtn, lobbyResetHeightBtn, lobbyResetXyzBtn;
        Label lobbyCoordX, lobbyCoordY, lobbyCoordZ, lobbyCoordRot;
        readonly ToolTip lockTip = new ToolTip();
        int lastNpcModel = 1;
        // XYZ coordinate text colors: X = Red, Y = Blue #00FFFF, Z = Green #4CFF00; Y-Axis Rotation = Orange (#FF8C00)
        static readonly Color CoordColorX = Color.Red;
        static readonly Color CoordColorY = Color.FromArgb(0x00, 0xFF, 0xFF);
        static readonly Color CoordColorZ = Color.FromArgb(0x4C, 0xFF, 0x00);
        static readonly Color CoordColorRot = Color.FromArgb(255, 140, 0);
        // Lock/Unlock icon helper: uses 🔒/🔓 when supported by the OS, falling back to plain "Lock"/"Unlock" text when unavailable or toggled via Text Fallback
        static readonly bool emojiFontAvailable = HasEmojiFont();
        static bool useTextFallback = !emojiFontAvailable;
        static readonly Font emojiLockFont = emojiFontAvailable ? new Font("Segoe UI Emoji", 9.5f) : SystemFonts.DefaultFont;
        /// <summary>Checks whether an OS emoji font (Segoe UI Emoji / Apple / Noto) is installed for padlock badge rendering.</summary>
        static bool HasEmojiFont()
        {
            try
            {
                using (var fonts = new InstalledFontCollection())
                    return fonts.Families.Any(f => f.Name.Equals("Segoe UI Emoji", StringComparison.OrdinalIgnoreCase)
                        || f.Name.Equals("Apple Color Emoji", StringComparison.OrdinalIgnoreCase)
                        || f.Name.Equals("Noto Color Emoji", StringComparison.OrdinalIgnoreCase));
            }
            catch { return false; }
        }
        /// <summary>Formats a lock badge as either an emoji padlock or plain "Lock"/"Unlock" text depending on OS fallback.</summary>
        static string FormatLockIcon(bool locked) => !useTextFallback && emojiFontAvailable ? (locked ? "🔒" : "🔓") : (locked ? "Lock" : "Unlock");
        static Font LockButtonFont() => !useTextFallback && emojiFontAvailable ? emojiLockFont : SystemFonts.DefaultFont;
        static Panel BuildCoordStrip(out Label lx, out Label ly, out Label lz, out Label lrot)
        {
            var bar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 26,
                BackColor = Color.FromArgb(28, 28, 34),
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(6, 3, 6, 2),
                WrapContents = false,
                Tag = "keep-bg"
            };
            var mono = new Font("Consolas", 9.5f, FontStyle.Bold);
            lx = new Label { Text = "X: --", ForeColor = CoordColorX, Font = mono, AutoSize = true, Margin = new Padding(0, 0, 10, 0), Tag = "keep-color" };
            ly = new Label { Text = "Y: --", ForeColor = CoordColorY, Font = mono, AutoSize = true, Margin = new Padding(0, 0, 10, 0), Tag = "keep-color" };
            lz = new Label { Text = "Z: --", ForeColor = CoordColorZ, Font = mono, AutoSize = true, Margin = new Padding(0, 0, 10, 0), Tag = "keep-color" };
            lrot = new Label { Text = "Rot Y: --", ForeColor = CoordColorRot, Font = mono, AutoSize = true, Margin = new Padding(0, 0, 0, 0), Tag = "keep-color" };
            bar.Controls.Add(lx);
            bar.Controls.Add(ly);
            bar.Controls.Add(lz);
            bar.Controls.Add(lrot);
            return bar;
        }
        /// <summary>Updates colored X (red), Y (cyan), Z (green), and Rot Y (orange) coordinate readout labels.</summary>
        static void SetCoordLabels(Label lx, Label ly, Label lz, Label lrot, float? x, float? y, float? z, float? rot = null)
        {
            lx.Text = "X: " + (x.HasValue ? x.Value.ToString("0.00") : "--");
            ly.Text = "Y: " + (y.HasValue ? y.Value.ToString("0.00") : "--");
            lz.Text = "Z: " + (z.HasValue ? z.Value.ToString("0.00") : "--");
            if (lrot != null) lrot.Text = "Rot Y: " + (rot.HasValue ? rot.Value.ToString("0.0") + "°" : "--");
        }
        /// <summary>Constructs the left lobby list and right entity inspector/action panel shown when switching to Lobby Editor mode.</summary>
        void BuildLobbyPanels(Panel left, Panel right)
        {
            missionLeft.AddRange(left.Controls.Cast<Control>());
            missionRight.AddRange(right.Controls.Cast<Control>());
            lobbyLeft = new Panel { Dock = DockStyle.Fill, Visible = false };
            var box = new GroupBox { Text = "Lobbies (pick one to see it from above)", Dock = DockStyle.Fill };
            box.Controls.Add(lobbyList);
            lobbyLeft.Controls.Add(box);
            lobbyLeft.Controls.Add(new Label { Dock = DockStyle.Bottom, Height = 150, ForeColor = Color.DimGray, Padding = new Padding(4),
                Text = "Lobby editor\n\nPlace: NPC, Counter, Warp zone, Transporter cube or Grinder, then click the map to put one there. Select / move drags anything that is unlocked (a mission's own, in grey, " +
                       "moves in the Mission editor).\n\nServer > Save to MongoDB keeps every lobby's changes. The server uses them from its next start: close and open the Game Launcher." });
            left.Controls.Add(lobbyLeft);
            lobbyRight = new Panel { Dock = DockStyle.Fill, Visible = false };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(2) };
            Button LB(string t, Action a) { var b = new Button { Text = t, AutoSize = true }; b.Click += (s, e) => a(); buttons.Controls.Add(b); return b; }
            LB("Delete selected", DeleteLobbyThing);
            LB("Put back as the server has it", RestoreLobbyThing);
            LB("Edit talk...", EditTalk);
            lobbyLockBtn = new Button { Text = FormatLockIcon(false), Font = LockButtonFont(), AutoSize = true, Enabled = false };
            lobbyLockBtn.Click += (s, e) => ToggleLobbyLock();
            buttons.Controls.Add(lobbyLockBtn);
            lobbyResetHeightBtn = LB("Reset Height", ResetSelectedHeight);
            lobbyResetHeightBtn.Enabled = false;
            lobbyResetXyzBtn = LB("Reset XYZ", ResetSelectedXYZ);
            lobbyResetXyzBtn.Enabled = false;
            var lobbyCoordBar = BuildCoordStrip(out lobbyCoordX, out lobbyCoordY, out lobbyCoordZ, out lobbyCoordRot);
            lobbyRight.Controls.Add(lobbyGrid);
            lobbyRight.Controls.Add(lobbyCoordBar);
            lobbyRight.Controls.Add(buttons);
            lobbyRight.Controls.Add(lobbyThings);
            lobbyRight.Controls.Add(new Label { Text = "In this lobby (orange: counters, blue: shop clerks, pink: NPCs, yellow: warp zones, green: arrivals, teal: transporter cubes, purple: grinders, grey: a mission's own):", Dock = DockStyle.Top, Height = 46 });
            right.Controls.Add(lobbyRight);
            lobbyList.SelectedIndexChanged += (s, e) => ShowLobbyMap();
            lobbyThings.SelectedIndexChanged += (s, e) => { if (!filling) SelectLobbyThing(lobbyThings.SelectedItem); };
            lobbyGrid.PropertyValueChanged += (s, e) =>
            {
                if (lobbyGrid.SelectedObject is Placed lockedObj && (lockedObj.Locked || sky.LockAll) && e.ChangedItem?.PropertyDescriptor != null)
                {
                    string prop = e.ChangedItem.PropertyDescriptor.Name;
                    if (prop == "X" || prop == "Y" || prop == "Z" || prop == "ArriveX" || prop == "ArriveY" || prop == "ArriveZ")
                    {
                        e.ChangedItem.PropertyDescriptor.SetValue(lobbyGrid.SelectedObject, e.OldValue);
                        lobbyGrid.Refresh();
                        Say(lockedObj.Label + " XYZ coordinates are locked: press " + FormatLockIcon(true) + " to unlock before moving.");
                        return;
                    }
                }
                if (lobbyGrid.SelectedObject is LobbyCounter lc && e.ChangedItem.Label == "Number" && e.OldValue is int was && lc.ListsMissionsOf == was) lc.ListsMissionsOf = lc.Number;
                if (lobbyGrid.SelectedObject is LobbyNpc n) lastNpcModel = n.Model;
                if (lobbyGrid.SelectedObject is WarpExit w && w.IsNew && e.ChangedItem.Label == "GoesTo")      // a new warp lands at its new place's entrance until its arrow is moved
                {
                    var to = PsuServer.Generated.Zones.Maps.FirstOrDefault(m => m.Id == w.GoesTo);
                    if (to != null) { w.ArriveX = to.X; w.ArriveY = to.Y; w.ArriveZ = to.Z; w.ArriveFacing = to.Dir; }
                }
                CaptureGridUndo(lobbyGrid, e);
                LobbyData.Changed = true;
                lobbyGrid.Refresh(); FillLobbyThings(); RefreshLobbyLockAndCoords(); sky.Invalidate();
            };
            FormClosing += (s, e) =>
            {
                if (!LobbyData.Changed || Shot != null) return;
                var a = MessageBox.Show(this, "Your lobby changes aren't saved. Save them to MongoDB before closing?", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (a == DialogResult.Cancel) e.Cancel = true;
                else if (a == DialogResult.Yes && !SaveLobbies()) e.Cancel = true;
            };
        }
        /// <summary>Toggles XYZ drag-locking on the currently selected lobby entity.</summary>
        void ToggleLobbyLock()
        {
            var t = (sky.Selected ?? lobbyThings.SelectedItem) as LobbyThing;
            if (t == null || t.Fixed) return;
            t.Locked = !t.Locked;
            LobbyData.Changed = true;
            RefreshLobbyLockAndCoords();
            lobbyGrid.Refresh();
            sky.Invalidate();
            Say(t.Label + " XYZ coordinates " + (t.Locked ? "locked (" + FormatLockIcon(true) + ")." : "unlocked (" + FormatLockIcon(false) + ")."));
        }
        /// <summary>Syncs the Lobby Editor lock button state and live X/Y/Z/Rot Y coordinate labels with the selected entity.</summary>
        void RefreshLobbyLockAndCoords()
        {
            var t = (sky.Selected ?? lobbyThings.SelectedItem) as LobbyThing;
            bool canEdit = t != null && !t.Fixed;
            if (lobbyLockBtn != null)
            {
                bool locked = canEdit && sky.IsItemLocked(t);
                StyleLockButton(lobbyLockBtn, canEdit, locked, "",
                    !canEdit
                        ? "Select a Counter, NPC, Shop clerk, Warp zone, Cube or Grinder to lock or unlock its XYZ coordinates."
                        : locked
                            ? "XYZ coordinates are LOCKED (click to Unlock and move)."
                            : "XYZ coordinates are UNLOCKED (click to Lock against accidental movement).");
            }
            if (lobbyResetHeightBtn != null) lobbyResetHeightBtn.Enabled = canEdit;
            if (lobbyResetXyzBtn != null) lobbyResetXyzBtn.Enabled = canEdit;
            if (lobbyCoordX != null)
            {
                if (t != null) SetCoordLabels(lobbyCoordX, lobbyCoordY, lobbyCoordZ, lobbyCoordRot, t.X, t.Y, t.Z, SkyView.TryFacingOf(t, out float lr) ? lr : (float?)null);
                else SetCoordLabels(lobbyCoordX, lobbyCoordY, lobbyCoordZ, lobbyCoordRot, null, null, null, null);
            }
            RefreshToolbarLockAndCoords();
        }
        /// <summary>Switches between Mission Editor mode and Lobby Editor mode, swapping side panels and toolbar placement buttons.</summary>
        void SetMode(bool lobby)
        {
            if (lobby && !lobbiesLoaded)
            {
                LobbyData.LoadSheets();
                try { LobbyData.Load(AllMissions()); lobbiesLoaded = true; }
                catch (Exception e) { MessageBox.Show(this, "MongoDB (" + MissionData.MongoHost + ":" + MissionData.MongoPort + ") didn't answer, so lobbies can't be edited yet: " + e.Message, Text); return; }
                lobbyList.Items.Clear();
                foreach (var l in LobbyData.Lobbies) lobbyList.Items.Add(l);
            }
            lobbyMode = lobby;
            missionModeItem.Checked = !lobby; lobbyModeItem.Checked = lobby;
            foreach (var c in missionOnlyTools) c.Visible = !lobby;
            foreach (var c in lobbyOnlyTools) c.Visible = lobby;
            foreach (var i in missionOnlyItems) i.Enabled = !lobby;
            foreach (var c in missionLeft) c.Visible = !lobby;
            foreach (var c in missionRight) c.Visible = !lobby;
            lobbyLeft.Visible = lobbyRight.Visible = lobby;
            toolButtons["select"].Checked = true;
            sky.Selected = null;
            Text = lobby ? "PSU Level Editor - Lobby editor" : "PSU Level Editor";
            if (lobby)
            {
                if (lobbyList.SelectedIndex < 0 && lobbyList.Items.Count > 0) lobbyList.SelectedIndex = 0; else ShowLobbyMap();
                RefreshLobbyLockAndCoords();
                Say("Lobby editor: " + LobbyData.Things.OfType<LobbyNpc>().Count() + " NPCs and " + LobbyData.Things.OfType<LobbyCounter>().Count() + " new counters of yours, "
                    + LobbyData.Things.OfType<ShopClerk>().Count() + " shop clerks, " + LobbyData.Things.OfType<WarpExit>().Count() + " warp zones and " + LobbyData.Things.OfType<TransporterCube>().Count() + " transporter cubes in the lobbies.");
            }
            else
            {
                sky.LobbyEdit = null;
                if (current != null && current.Blocks.Count > 0) ShowBlock(Block); else { sky.Map = null; sky.Invalidate(); }
                RefreshMissionLockAndCoords();
                Say("Mission editor.");
            }
        }
        LobbyInfo Lobby => lobbyList.SelectedItem as LobbyInfo;
        /// <summary>Loads the selected lobby's .nbl map geometry into <see cref="SkyView"/> and refreshes its placed entities.</summary>
        void ShowLobbyMap()
        {
            var l = Lobby;
            if (!lobbyMode || l == null) return;
            var md = MapFor(l.File);
            sky.LobbyEdit = l.Id; sky.Mission = null; sky.BlockNumber = 0; sky.LobbyPlace = l.Id; sky.Selected = null;
            sky.Map = md;
            if (md == null) Say("The map of " + l.Name + " (" + l.File + ") wasn't found in the game folder.");
            sky.Fit();
            lobbyGrid.SelectedObject = null;
            FillLobbyThings();
            RefreshLobbyLockAndCoords();
        }
        /// <summary>Populates the right-hand entity list for the currently selected lobby.</summary>
        void FillLobbyThings()
        {
            var l = Lobby;
            filling = true;
            var keep = lobbyThings.SelectedItem;
            lobbyThings.Items.Clear();
            if (l != null)
                foreach (var t in LobbyData.In(l.Id).OrderBy(t => t is ServerCounter || t is LobbyCounter ? 0 : t is ShopClerk ? 1 : t is LobbyNpc ? 2 : t is GrinderStation ? 1 : t is WarpExit ? 3 : t is WarpArrival ? 4 : t is TransporterCube ? 5 : 6)) lobbyThings.Items.Add(t);
            if (keep != null && lobbyThings.Items.Contains(keep)) lobbyThings.SelectedItem = keep;
            filling = false;
        }
        /// <summary>Selects a lobby entity in the list, PropertyGrid, and <see cref="SkyView"/>.</summary>
        void SelectLobbyThing(object o)
        {
            sky.Selected = o;
            sky.Invalidate();
            lobbyGrid.SelectedObject = o;
            filling = true; lobbyThings.SelectedItem = o; filling = false;
            RefreshLobbyLockAndCoords();
        }
        /// <summary>Infers the PSU planet/city name (Parum, Neudaiz, or Clyez City) from a lobby place ID.</summary>
        static string CityOf(string place) =>
            place.StartsWith("parum") || place.StartsWith("raffon") ? "Parum" : place.StartsWith("neudaiz") ? "Neudaiz" : "Clyez City";
        /// <summary>Creates and places a new NPC, Counter, Warp zone, Transporter cube, or Grinder station at the clicked map coordinates.</summary>
        void PlaceInLobby(float x, float y, float z)
        {
            var l = Lobby;
            if (l == null) { Say("Pick a lobby first."); return; }
            PushLobbyUndo();
            y = MapData.NormalizeY(y);                 // Normalize Height ON: clean near-zero floor noise (< 1e-4) to 0 while keeping elevated floor Y
            LobbyThing made;
            switch (sky.Tool)
            {
                case "npc":
                    made = new LobbyNpc { Id = LobbyData.NewId("npc-"), Place = l.Id, Model = lastNpcModel, X = x, Y = y, Z = z };
                    break;
                case "counter":
                    int n = LobbyData.FreeNumber(AllMissions());
                    made = new LobbyCounter { Id = LobbyData.NewId("counter-"), Place = l.Id, Number = n, ListsMissionsOf = n, City = CityOf(l.Id), Name = l.Name + "\nMission Counter",
                        Text = "Missions from\n" + l.Name + ".", Background = CityOf(l.Id) == "Parum" ? 1 : CityOf(l.Id) == "Neudaiz" ? 3 : 0, X = x, Y = y, Z = z };
                    break;
                case "lwarp":
                {
                    var to = LobbyData.Lobbies.FirstOrDefault(o => o.Id != l.Id) ?? l;
                    var w = new WarpExit { Id = LobbyData.NewId("warp-"), Place = l.Id, X = x, Y = y, Z = z, Radius = 25, LowestHeight = y - 10f };
                    w.Arrival = new WarpArrival { Exit = w, Place = to.Id, X = to.X, Y = to.Y, Z = to.Z, Facing = to.Facing };
                    LobbyData.Things.Add(w.Arrival);
                    made = w;
                    break;
                }
                case "lcube":
                    made = new TransporterCube { Id = LobbyData.NewId("cube-"), Place = l.Id, X = x, Y = y, Z = z };
                    break;
                case "lgrinder":
                    made = new GrinderStation { Id = LobbyData.NewId("grinder-"), Place = l.Id, X = x, Y = y, Z = z };
                    break;
                default:
                    Say("In the Lobby editor you can place an NPC, a Counter, a Warp zone, a Transporter cube or a Grinder (Place on the bar), or Select / move.");
                    return;
            }
            LobbyData.Things.Add(made);
            LobbyData.Changed = true;
            FillLobbyThings();
            SelectLobbyThing(made);
            toolButtons["select"].Checked = true;
            Say(made.Label + " placed in " + l.Name + ". Turn it with Facing; Server > Save to MongoDB keeps it." +
                (made is LobbyCounter c ? " Missions list here when their Counter is " + c.Number + " (Mission tab)." :
                 made is WarpExit nw ? " It sends players to " + nw.GoesTo + "'s entrance: pick another place in Goes to, and drag its green arrow there to where they arrive." :
                 made is GrinderStation ? " The grind counter stands in front of the clerk, the way they face." : ""));
        }
        /// <summary>Deletes the selected custom lobby entity (or restores/explains built-in server objects that cannot be deleted).</summary>
        void DeleteLobbyThing()
        {
            var t = (sky.Selected ?? lobbyThings.SelectedItem) as LobbyThing;
            if (t == null) return;
            if (!t.CanDelete)
            {
                Say(t is MissionMark ? "That one belongs to its mission: change it in the Mission editor." : "The server's own counters and clerks stay. Put back as the server has it undoes your changes to one.");
                return;
            }
            if (t is LobbyCounter lc)
            {
                var using_ = LobbyData.MissionsAt(lc.Number, AllMissions());
                if (using_.Count > 0 && MessageBox.Show(this, "Missions list at counter " + lc.Number + ": " + string.Join(", ", using_) + ".\n\nWithout it they have no counter until you pick another one for them. Delete it?",
                        Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }
            PushLobbyUndo();
            if (t is WarpExit we) LobbyData.Things.Remove(we.Arrival);
            LobbyData.Things.Remove(t);
            LobbyData.Changed = true;
            sky.Selected = null; lobbyGrid.SelectedObject = null;
            FillLobbyThings(); RefreshLobbyLockAndCoords(); sky.Invalidate();
            Say(t.Label + " taken out. Server > Save to MongoDB to keep that.");
        }
        /// <summary>
        /// Edit talk (2026-11-22): what a talking NPC of this lobby says (talk_npcs.json: the GUARDIANS clerk in Guardians Colony 5): greeting,
        /// choice windows and their choices, lessons, and the lines before a mission list. Server > Save to MongoDB keeps it ("Talk").
        /// </summary>
        void EditTalk()
        {
            var l = Lobby;
            var talkers = l == null ? new List<PsuServer.Generated.Counters.TalkNpc>() : PsuServer.Generated.Counters.TalkNpcs.Where(n => n.Place == l.Id).ToList();
            if (talkers.Count == 0) { Say("No one in " + (l?.Name ?? "this lobby") + " talks with choices. The GUARDIANS clerk is in Guardians Colony 5."); return; }
            var sel = (sky.Selected ?? lobbyThings.SelectedItem) as LobbyNpc;
            var npc = sel == null ? null : talkers.FirstOrDefault(n => n.LobbyNpc == sel.Id);
            if (npc == null && talkers.Count == 1) npc = talkers[0];
            if (npc == null) npc = PickTalker(talkers);         // two people talk in Guardians Colony 5: the GUARDIANS clerk and the type clerk
            if (npc == null) return;
            var copy = LobbyData.Talk[npc.Id].Copy();
            using (var f = new TalkEditor(copy, npc.Id.Replace("-", " ")))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                LobbyData.Talk[npc.Id] = f.PutBack ? TalkSetup.FromSheets(npc) : copy;
            }
            LobbyData.Changed = true;
            Say("What " + npc.Id + " says is changed. Server > Save to MongoDB keeps it; the server uses it from its next start.");
        }
        PsuServer.Generated.Counters.TalkNpc PickTalker(List<PsuServer.Generated.Counters.TalkNpc> talkers)
        {
            using (var f = new Form { Text = "Edit talk", Size = new System.Drawing.Size(360, 220), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, FormBorderStyle = FormBorderStyle.FixedDialog })
            {
                var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
                foreach (var n in talkers) list.Items.Add(n.Id.Replace("-", " "));
                list.SelectedIndex = 0;
                var ok = new Button { Text = "Edit", Dock = DockStyle.Bottom, Height = 32, DialogResult = DialogResult.OK };
                list.DoubleClick += (s, e) => { f.DialogResult = DialogResult.OK; };
                f.Controls.Add(list);
                f.Controls.Add(ok);
                f.Controls.Add(new Label { Dock = DockStyle.Top, Height = 22, Text = "Whose words? (or select her in the lobby first)" });
                f.AcceptButton = ok;
                ApplyDarkTheme(f);
                return f.ShowDialog(this) == DialogResult.OK && list.SelectedIndex >= 0 ? talkers[list.SelectedIndex] : null;
            }
        }
        /// <summary>Restores the selected built-in server counter, clerk, warp, or cube back to its original sheet coordinates and properties after Critical confirmation.</summary>
        void RestoreLobbyThing()
        {
            var t = (sky.Selected ?? lobbyThings.SelectedItem) as LobbyThing;
            if (t == null) { Say("Pick one of the server's counters or shop clerks first."); return; }
            if (t is LobbyNpc || t is LobbyCounter || t is GrinderStation || t is MissionMark || (t is WarpExit we && we.IsNew) || (t is TransporterCube tc && tc.IsNew))
            {
                Say("Only the server's own counters and shop clerks have a place to go back to. An NPC or a new counter you made can be deleted.");
                return;
            }
            if (!ConfirmRestoreOriginal()) return;
            PushLobbyUndo();
            if (!LobbyData.Restore(t)) { Say("Only the server's own counters and shop clerks have a place to go back to. An NPC or a new counter you made can be deleted."); return; }
            LobbyData.Changed = true;
            lobbyGrid.Refresh(); FillLobbyThings(); RefreshLobbyLockAndCoords(); sky.Invalidate();
            Say(t.Label + " is back as the server has it. Server > Save to MongoDB to keep that.");
        }
        /// <summary>Runs <see cref="LobbyData.Check"/> and optionally displays a summary dialog of any lobby configuration issues.</summary>
        bool CheckLobbies(bool show)
        {
            Validate();
            var p = LobbyData.Check(AllMissions());
            if (p.Count == 0) { if (show) Say("No problems: the lobbies are ready to save."); return true; }
            MessageBox.Show(this, string.Join("\n", p.Take(20)) + (p.Count > 20 ? "\n..." : ""), "Lobbies: fix these first", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        /// <summary>Validates and writes all Lobby Editor changes to MongoDB &lt;db&gt;-Lobbies and &lt;db&gt;-Shops.</summary>
        bool SaveLobbies()
        {
            if (!CheckLobbies(false)) return false;
            try
            {
                string what = LobbyData.Save();
                FillLobbyThings();
                Say("Saved to MongoDB (" + what + "). The server uses them from its next start: close and open the Game Launcher.");
                return true;
            }
            catch (Exception e) { MessageBox.Show(this, "Saving failed: " + e.Message, Text); return false; }
        }
        /// <summary>Server > Delete from MongoDB in the Lobby editor: everything changed in this lobby goes (its NPCs and new counters; the server's counters and clerks back as they were).</summary>
        void DeleteLobbyChanges()
        {
            var l = Lobby;
            if (l == null) return;
            var mine = LobbyData.In(l.Id).Where(t => t is LobbyNpc || t is LobbyCounter).ToList();
            var moved = LobbyData.In(l.Id).Where(t => t is ServerCounter c && !c.SameAs(c.Original) || t is ShopClerk k && !k.SameAs(k.Original)).ToList();
            if (mine.Count + moved.Count == 0) { Say(l.Name + " is as the server has it: there is nothing to delete."); return; }
            if (MessageBox.Show(this, "Take all of " + l.Name + "'s changes out of MongoDB?\n\n" + mine.Count + " NPCs and counters you made are deleted, and " + moved.Count +
                    " of the server's counters and clerks go back to where the server has them.", "Delete from MongoDB", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            foreach (var t in mine) LobbyData.Things.Remove(t);
            foreach (var t in moved) LobbyData.Restore(t);
            sky.Selected = null; lobbyGrid.SelectedObject = null;
            if (SaveLobbies()) Say(l.Name + "'s changes are out of MongoDB. The server's own lobby comes back at its next start.");
            FillLobbyThings(); RefreshLobbyLockAndCoords(); sky.Invalidate();
        }
    }
}
