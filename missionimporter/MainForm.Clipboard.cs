using System;                              // Math for the paste offset
using System.Linq;                         // Any over the generated lift rows
using System.Windows.Forms;                // IMessageFilter, Message, Keys, TextBoxBase

namespace MissionImporter
{
    /// <summary>
    /// Copy and paste of transporter cubes in the Lobby editor: Ctrl+C copies the selected cube (or lift button), Ctrl+V places a new one
    /// with the same facing and Visible switch, 20 to the side of the copied one in the same lobby (further each paste), or at the
    /// entrance of another lobby. A copied lift button pastes as a lift button where that lobby has a lift (sheets/lifts.json).
    /// Keys typed into a text box are left alone. Added 2026-12-21.
    /// </summary>
    public partial class MainForm
    {
        TransporterCube copiedCube;
        int cubePastes;

        /// <summary>Starts listening for Ctrl+C / Ctrl+V while this window is active. Added 2026-12-21.</summary>
        void HookCubeClipboard()
        {
            var filter = new CubeClipboardFilter(this);
            Application.AddMessageFilter(filter);
            FormClosed += (s, e) => Application.RemoveMessageFilter(filter);
        }

        /// <summary>Ctrl+C: remembers the selected cube in the Lobby editor. False when nothing to copy (the key goes on as usual).</summary>
        bool CopyCube()
        {
            if (!lobbyMode) return false;
            if (!((sky.Selected ?? lobbyThings.SelectedItem) is TransporterCube t)) return false;
            copiedCube = new TransporterCube { Id = t.Id, Place = t.Place, X = t.X, Y = t.Y, Z = t.Z, Facing = t.Facing, Visible = t.Visible, Lift = t.Lift };
            cubePastes = 0;
            Say("Copied " + t.Label + ". Ctrl+V places a copy.");
            return true;
        }

        /// <summary>Ctrl+V: places a copy of the remembered cube in the lobby being edited, selected, ready to drag.</summary>
        bool PasteCube()
        {
            if (!lobbyMode || copiedCube == null) return false;
            var l = Lobby;
            if (l == null) { Say("Pick a lobby first."); return true; }
            PushLobbyUndo();
            cubePastes++;
            bool same = l.Id == copiedCube.Place;
            double rad = copiedCube.Facing * Math.PI / 180;
            float step = 20f * cubePastes;
            var made = new TransporterCube
            {
                Id = LobbyData.NewId("cube-"), Place = l.Id, Facing = copiedCube.Facing, Visible = copiedCube.Visible,
                Lift = copiedCube.Lift && PsuServer.Generated.Zones.Lifts.Any(x => x.Place == l.Id),
                X = same ? copiedCube.X + step * (float)Math.Cos(rad) : l.X,
                Y = same ? copiedCube.Y : l.Y,
                Z = same ? copiedCube.Z - step * (float)Math.Sin(rad) : l.Z,
            };
            LobbyData.Things.Add(made);
            LobbyData.Changed = true;
            FillLobbyThings();
            SelectLobbyThing(made);
            Say(made.Label + " pasted in " + l.Name + ". Drag it where you want it; Server > Save to MongoDB keeps it.");
            return true;
        }

        sealed class CubeClipboardFilter : IMessageFilter
        {
            readonly MainForm owner;
            public CubeClipboardFilter(MainForm owner) { this.owner = owner; }
            public bool PreFilterMessage(ref Message m)
            {
                const int WM_KEYDOWN = 0x0100;
                if (m.Msg != WM_KEYDOWN || Form.ActiveForm != owner) return false;
                if ((Control.ModifierKeys & Keys.Control) != Keys.Control || (Control.ModifierKeys & (Keys.Alt | Keys.Shift)) != 0) return false;
                var key = (Keys)(int)m.WParam;
                if (key != Keys.C && key != Keys.V) return false;
                if (Control.FromHandle(m.HWnd) is TextBoxBase) return false;      // copying text in a box stays as it is
                return key == Keys.C ? owner.CopyCube() : owner.PasteCube();
            }
        }
    }
}
