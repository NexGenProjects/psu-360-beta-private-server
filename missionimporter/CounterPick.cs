using System;                              // Func, Action, StringComparison
using System.Collections.Generic;          // the entries and what is on show
using System.ComponentModel;               // Int32Converter and its context, for the Mission tab's Counter row
using System.Drawing;                      // the rows' own drawing
using System.Drawing.Design;               // UITypeEditor: the drop-down of the Counter row
using System.Globalization;                // counter numbers as text
using System.Linq;                         // sorting and matching the counters
using System.Reflection;                   // the Mission grid's own "open this row's drop-down"
using System.Windows.Forms;                // ComboBox, ToolStripDropDown, ListBox, PropertyGrid
using System.Windows.Forms.Design;         // IWindowsFormsEditorService
using SheetCounters = PsuServer.Generated.Counters;

namespace MissionImporter
{
    /// <summary>
    /// The mission counters a mission can be set to, as the counter picker lists them: name, number, whose city's list, where it stands, and
    /// what a mission set to it really does (server: GameProtocolServer.MissionsAt). No window in here, so it can be tried on its own.
    /// Added 2026-12-23.
    /// </summary>
    public sealed class CounterChoice
    {
        public int Number;
        public string Name = "", City = "", Place = "";       // Place: the lobby's name, "" when none is known
        public int From;                                       // the counter whose missions it lists (its own number for most)
        public string[] Named = new string[0];                 // a field lobby's counter: the missions of its place, which it lists besides those set to it
        public List<int> Old = new List<int>();                // counters that moved here (counters.json moved_to)

        /// <summary>"Paracabana Coast - counter 343 (Clyez City list)".</summary>
        public string Label => Name + " - counter " + Number + " (" + City + " list)";
        /// <summary>The short remark after it in the list.</summary>
        public string Remark => Named.Length > 0 ? "missions of this place" : From != Number ? "shows counter " + From + "'s missions" : "";
        /// <summary>True when a mission set to this counter is listed by it.</summary>
        public bool OwnList => Named.Length == 0 && From == Number;

        /// <summary>Where a mission by this name shows up when it is set to this counter, in words. Keep in step with GameProtocolServer.MissionsAt.</summary>
        public string About(string mission)
        {
            string at = Place.Length > 0 ? "Stands in " + Place + ". " : "";
            if (Named.Length > 0)
                return at + (Named.Contains(mission) ? "It lists a fixed set of missions, and this one is among them: it shows here whichever counter it is set to."
                    : "It lists the missions set in this place, and every mission set to it.");
            if (From != Number) return at + "It lists counter " + From + "'s missions, and every mission set to it."
                    + (MissionData.Counters.Any(c => c.Number == From && c.City == City) ? " Pick counter " + From + " and it shows at both." : "");      // a counter lists its own city's missions only
            return at + "A mission set to it shows on its list.";
        }

        public override string ToString() => Label;

        static string OneLine(string s) => string.Join(" ", (s ?? "").Split(new[] { '\r', '\n', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
        static SheetCounters.Row SheetRow(int number) => SheetCounters.Rows.FirstOrDefault(r => r.Number == number);
        static string PlaceName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            string name = MissionData.Lobbies.FirstOrDefault(l => l.Id == id).Name;
            if (string.IsNullOrEmpty(name)) { var map = PsuServer.Generated.Zones.Maps.FirstOrDefault(m => m.Id == id); name = map == null ? null : string.IsNullOrEmpty(map.Title) ? map.Name : map.Title; }
            return string.IsNullOrEmpty(name) ? id : OneLine(name);
        }

        /// <summary>The counter a number's missions are listed at: its own, or the one it moved to.</summary>
        public static int Home(int number) => SheetRow(number)?.MovedTo ?? number;

        /// <summary>
        /// The sheets' mission counters that dev/Missions.json doesn't have yet (the server writes it as it starts), added to the editor's list.
        /// Counters without a mission list (classes, dressing room, guardians) stay out, as in that file.
        /// </summary>
        public static void AddFromSheets()
        {
            foreach (var r in SheetCounters.Rows)
                if (r.List == "missions" && !MissionData.Counters.Any(c => c.Number == r.Number))
                    MissionData.Counters.Add((r.Number, r.City, OneLine(r.Name), PsuServer.Generated.Zones.Doors.FirstOrDefault(d => d.Counter == (r.MovedTo ?? r.Number))?.Place ?? ""));
        }

        static int CityOrder(string city) => city == "Clyez City" ? 0 : city == "Parum" ? 1 : city == "Neudaiz" ? 2 : 3;

        /// <summary>Every counter that can be picked, by city, those with a list of their own first. A counter that moved is found under the one it moved to.</summary>
        public static List<CounterChoice> All()
        {
            var all = new List<CounterChoice>();
            foreach (var c in MissionData.Counters)
            {
                if (all.Any(x => x.Number == c.Number)) continue;
                var row = SheetRow(c.Number);
                if (row?.MovedTo != null) continue;
                var lobby = row == null ? LobbyData.Things.OfType<LobbyCounter>().FirstOrDefault(l => l.Number == c.Number) : null;      // one made in the Lobby editor
                all.Add(new CounterChoice { Number = c.Number, Name = OneLine(c.Name), City = c.City, Place = PlaceName(c.Place), From = Home(row?.MissionsFrom ?? lobby?.ListsMissionsOf ?? c.Number),
                    Named = row?.Missions ?? new string[0] });
            }
            foreach (var r in SheetCounters.Rows.Where(r => r.MovedTo != null)) all.FirstOrDefault(x => x.Number == r.MovedTo)?.Old.Add(r.Number);
            return all.OrderBy(x => CityOrder(x.City)).ThenBy(x => x.City).ThenBy(x => x.OwnList ? 0 : 1).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Number).ToList();
        }

        /// <summary>What to show for a counter number a mission has, also when it is no longer one that can be picked.</summary>
        public static string LabelOf(int number, List<CounterChoice> all = null)
        {
            all = all ?? All();
            var c = all.FirstOrDefault(x => x.Number == number);
            if (c != null) return c.Label;
            var moved = all.FirstOrDefault(x => x.Old.Contains(number));
            if (moved != null) return moved.Name + " - counter " + number + ", now " + moved.Number + " (" + moved.City + " list)";
            var row = SheetRow(number);
            if (row != null) return OneLine(row.Name) + " - counter " + number + (row.List == "guardians" ? " (lists by GuardiansList)" : " (not a mission list)");
            return "counter " + number + " (not one of the server's)";
        }

        static bool Has(string text, string part) => text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        static string[] Words(string typed) => (typed ?? "").Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>How well typed text fits: 0 the best, -1 not at all. Every word typed must be somewhere in its name, number, city or place.</summary>
        public int Fit(string typed)
        {
            var words = Words(typed);
            if (words.Length == 0) return 9;
            string whole = string.Join(" ", words), text = Label + " " + Place;
            if (whole == Number.ToString(CultureInfo.InvariantCulture)) return 0;
            if (int.TryParse(whole, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && Old.Contains(n)) return 1;
            if (!words.All(w => Has(text, w))) return -1;
            if (Name.StartsWith(whole, StringComparison.OrdinalIgnoreCase)) return 2;
            if (Has(" " + Name, " " + whole)) return 3;
            if (Has(Name, whole)) return 4;
            if (words.All(w => Has(Name, w))) return 5;
            return Has(Place, whole) ? 6 : 7;
        }

        /// <summary>The choices that fit, in the list's order; best is the one Enter takes (null when nothing fits or nothing is typed).</summary>
        public static List<CounterChoice> Filter(List<CounterChoice> all, string typed, out CounterChoice best)
        {
            best = null;
            if (Words(typed).Length == 0) return all.ToList();
            var fits = all.Where(c => c.Fit(typed) >= 0).ToList();
            best = fits.OrderBy(c => c.Fit(typed)).ThenBy(c => c.OwnList ? 0 : 1).FirstOrDefault();      // OrderBy keeps the list's order on a tie
            return fits;
        }

        /// <summary>The one counter text left behind can only mean: its number, its whole name or label, or the only one that fits. Otherwise null: the old value stays.</summary>
        public static CounterChoice Meant(List<CounterChoice> all, string typed)
        {
            string whole = string.Join(" ", Words(typed));
            var fits = Filter(all, typed, out var best);
            if (best == null) return null;
            if (fits.Count == 1 || best.Fit(typed) <= 1) return best;
            var same = all.Where(c => c.Label.Equals(whole, StringComparison.OrdinalIgnoreCase)).ToList();
            if (same.Count == 0) same = all.Where(c => c.Name.Equals(whole, StringComparison.OrdinalIgnoreCase)).ToList();
            return same.Count == 1 ? same[0] : null;
        }
    }

    /// <summary>
    /// What drops down: a box to type in and the counters under it, narrowed as you type, by city. The first name that starts with the text is
    /// filled in (the filled part is selected, so typing goes on over it). Up, Down, Page Up and Page Down move, Enter or Tab or a click takes,
    /// Escape leaves the old value. The line below says what the marked counter does with this mission. Added 2026-12-23.
    /// </summary>
    public sealed class CounterList : UserControl
    {
        readonly TextBox box = new TextBox { Dock = DockStyle.Top, BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Counter: type a name, place or number" };
        readonly ListBox list = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, BorderStyle = BorderStyle.None, IntegralHeight = false, AccessibleName = "Counters" };
        readonly Label about = new Label { Dock = DockStyle.Bottom, Padding = new Padding(4, 3, 4, 0) };
        readonly List<CounterChoice> all;
        readonly string mission;
        readonly int start;                    // the counter marked on opening, -1 when the mission's is not in the list
        string typed = "";                     // what was typed, without the part filled in
        bool typing, setting, moved;
        Point mouse = new Point(int.MinValue, 0);

        /// <summary>The counter taken, or null: keep the old one. Set once Done is raised.</summary>
        public CounterChoice Taken { get; private set; }
        public bool Decided { get; private set; }
        public event Action Done;

        public CounterList(int counter, string mission, Font font, int width)
        {
            all = CounterChoice.All();
            this.mission = mission;
            Font = font;
            BackColor = MainForm.DarkBorder; Padding = new Padding(1);
            box.BackColor = list.BackColor = MainForm.DarkInput; box.ForeColor = list.ForeColor = MainForm.DarkText;
            about.BackColor = MainForm.DarkSurface; about.ForeColor = MainForm.DarkMuted;
            list.ItemHeight = font.Height + 5;
            about.Height = font.Height * 3 + 6;
            Controls.Add(list); Controls.Add(about); Controls.Add(box);
            Size = new Size(width, box.PreferredHeight + about.Height + list.ItemHeight * 16 + 2);
            box.TextChanged += (s, e) => { if (!setting) Type(); };
            list.DrawItem += Draw;
            list.SelectedIndexChanged += (s, e) => { var c = Marked; about.Text = c != null ? c.About(this.mission) : "No counter fits \"" + typed + "\". The mission keeps the one it has."; };
            list.MouseMove += (s, e) =>
            {
                if (e.Location == mouse) return;
                bool first = mouse.X == int.MinValue; mouse = e.Location;
                int at = list.IndexFromPoint(e.Location);
                if (!first && at >= 0 && list.Items[at] is CounterChoice && at != list.SelectedIndex) { list.SelectedIndex = at; moved = true; }
            };
            list.MouseUp += (s, e) => { int at = list.IndexFromPoint(e.Location); if (e.Button == MouseButtons.Left && at >= 0 && list.Items[at] is CounterChoice c) End(c); else box.Focus(); };
            start = all.FirstOrDefault(c => c.Number == counter || c.Old.Contains(counter))?.Number ?? -1;
            setting = true; box.Text = CounterChoice.LabelOf(counter, all); setting = false;
            Fill(all, all.FirstOrDefault(c => c.Number == start));
            if (Marked == null) about.Text = "The mission's counter, " + counter + ", is not in this list. It keeps it until you pick another.";
        }

        CounterChoice Marked => list.SelectedItem as CounterChoice;
        /// <summary>The box, the counters on show and the marked one, as the test reads them.</summary>
        public string BoxText => box.Text;
        public List<CounterChoice> OnShow => list.Items.OfType<CounterChoice>().ToList();
        public CounterChoice MarkedNow => Marked;

        /// <summary>Puts the cursor in the box with everything selected: the first letter typed starts a search. A key pressed on the closed field comes along.</summary>
        public void Begin(string first = null)
        {
            box.Focus(); box.SelectAll();
            if (!string.IsNullOrEmpty(first)) box.SelectedText = first;
            if (list.SelectedIndex >= 0) list.TopIndex = Math.Max(0, list.SelectedIndex - 7);
        }

        void Fill(List<CounterChoice> show, CounterChoice mark)
        {
            list.BeginUpdate();
            list.Items.Clear();
            string city = null;
            foreach (var c in show)
            {
                if (c.City != city) { city = c.City; list.Items.Add(city + " list"); }       // a heading: it can't be marked
                list.Items.Add(c);
            }
            list.SelectedIndex = mark == null ? -1 : list.Items.IndexOf(mark);
            list.EndUpdate();
        }

        void Type()
        {
            bool longer = box.TextLength > typed.Length || !typed.StartsWith(box.Text, StringComparison.OrdinalIgnoreCase);
            typed = box.Text; typing = true; moved = false;
            var show = CounterChoice.Filter(all, typed, out var best);
            Fill(show, best ?? (typed.Trim().Length == 0 ? all.FirstOrDefault(c => c.Number == start) : null));
            if (best == null && show.Count == 0) about.Text = "No counter fits \"" + typed + "\". The mission keeps the one it has.";
            // fill in the rest of the name; not while deleting, nor when typing in the middle
            if (longer && best != null && typed.Trim().Length > 0 && box.SelectionStart == box.TextLength && best.Name.Length > typed.Length && best.Name.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
            {
                setting = true;
                box.Text = typed + best.Name.Substring(typed.Length);
                box.Select(typed.Length, box.TextLength - typed.Length);
                setting = false;
            }
        }

        /// <summary>Types text as the keyboard would: at the end, over what is selected (the test's way in).</summary>
        public void TypeText(string text) { foreach (char ch in text) box.SelectedText = ch.ToString(); }

        void Step(int by)
        {
            int n = list.Items.Count, at = list.SelectedIndex, dir = Math.Sign(by);
            if (n == 0) return;
            int to = Math.Max(0, Math.Min(n - 1, at < 0 ? (dir > 0 ? 0 : n - 1) : at + by));
            while (to >= 0 && to < n && !(list.Items[to] is CounterChoice)) to += dir;
            if (to < 0 || to >= n) { if (at >= 0) return; to = list.Items.Cast<object>().ToList().FindIndex(o => o is CounterChoice); }
            list.SelectedIndex = to; moved = true;
            if (to == 1) list.TopIndex = 0;       // the first heading too
        }

        /// <summary>The keys, before the box or whatever holds this sees them.</summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keys) => Key(keys) || base.ProcessCmdKey(ref msg, keys);

        public bool Key(Keys keys)
        {
            switch (keys)
            {
                case Keys.Down: Step(1); return true;
                case Keys.Up: Step(-1); return true;
                case Keys.PageDown: Step(12); return true;
                case Keys.PageUp: Step(-12); return true;
                case Keys.Escape: case Keys.F4: case Keys.Alt | Keys.Up: End(null); return true;
                case Keys.Enter: case Keys.Tab: End(typing && typed.Trim().Length > 0 || moved ? Marked : null); return true;      // nothing typed or moved: nothing changes
            }
            return false;
        }

        /// <summary>Clicked elsewhere, or the window went away: text that can only mean one counter is taken, anything else leaves the old value.</summary>
        public void WalkAway() { if (!Decided) End(typing ? CounterChoice.Meant(all, typed) : null); }

        void End(CounterChoice c)
        {
            if (Decided) return;
            Decided = true; Taken = c;
            Done?.Invoke();
        }

        void Draw(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            var c = list.Items[e.Index] as CounterChoice;
            bool on = c != null && (e.State & DrawItemState.Selected) != 0;
            const TextFormatFlags how = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            Color back = c == null ? MainForm.DarkSurface : on ? MainForm.DarkHover : MainForm.DarkInput;
            using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
            if (c == null)
            {
                using (var bold = new Font(Font, FontStyle.Bold)) TextRenderer.DrawText(e.Graphics, (string)list.Items[e.Index], bold, Rectangle.Inflate(e.Bounds, -4, 0), MainForm.DarkMuted, how);
                return;
            }
            var at = new Rectangle(e.Bounds.X + 14, e.Bounds.Y, e.Bounds.Width - 18, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, c.Label, Font, at, MainForm.DarkText, how);
            int used = TextRenderer.MeasureText(e.Graphics, c.Label, Font, at.Size, how).Width + 4;
            string more = (c.Place.Length > 0 && !c.Place.Equals(c.Name, StringComparison.OrdinalIgnoreCase) ? "in " + c.Place : "");
            if (c.Remark.Length > 0) more = c.Remark + (more.Length > 0 ? ", " + more : "");
            if (more.Length > 0 && used < at.Width - 20) TextRenderer.DrawText(e.Graphics, more, Font, new Rectangle(at.X + used, at.Y, at.Width - used, at.Height), MainForm.DarkMuted, how);
        }
    }

    /// <summary>
    /// The Counter tab's "Which counter lists it" field. It is still the drop-down list it was, one item for each of MissionData.Counters in the
    /// same order (so SelectedIndex means what it did), but a click, an arrow key or a letter opens the CounterList over it instead of the plain
    /// list. A counter the server doesn't have is shown by its number, in one more item at the end that can't be picked. Added 2026-12-23.
    /// </summary>
    public sealed class CounterPicker : ComboBox
    {
        ToolStripDropDown popup;
        int closedAt;

        public CounterPicker() { DropDownStyle = ComboBoxStyle.DropDownList; AccessibleName = "Which counter lists the mission"; }

        /// <summary>The mission on show, or null when there is none (then nothing opens).</summary>
        public Func<Mission> Mission;
        /// <summary>The list while it is open (the test reads it).</summary>
        public CounterList Open { get; private set; }

        /// <summary>Shows a mission's counter. Call it while the window is filling: it moves SelectedIndex.</summary>
        public void ShowCounter(int number)
        {
            Close(false);
            var all = CounterChoice.All();
            BeginUpdate();
            Items.Clear();
            foreach (var c in MissionData.Counters) Items.Add(CounterChoice.LabelOf(c.Number, all));
            int at = MissionData.Counters.FindIndex(c => c.Number == number);
            if (at < 0) { Items.Add(CounterChoice.LabelOf(number, all)); at = Items.Count - 1; }
            SelectedIndex = at;
            EndUpdate();
        }

        /// <summary>Opens the list over the field; first is a letter typed on the closed field.</summary>
        public void ShowList(string first = null)
        {
            var m = Mission?.Invoke();
            if (m == null || popup != null || !IsHandleCreated || unchecked(Environment.TickCount - closedAt) < 150) return;       // the click that closed it doesn't open it again
            var area = Screen.FromControl(this).WorkingArea;
            int wide = Math.Min(area.Width, Math.Max(Width, TextRenderer.MeasureText(new string('n', 88), Font).Width));
            var view = new CounterList(m.Counter, m.Name, Font, wide);
            var host = new ToolStripControlHost(view) { AutoSize = false, Size = view.Size, Margin = Padding.Empty, Padding = Padding.Empty };
            var drop = new ToolStripDropDown { AutoSize = false, Size = view.Size, Margin = Padding.Empty, Padding = Padding.Empty, DropShadowEnabled = true };
            drop.Items.Add(host);
            popup = drop; Open = view;
            var form = FindForm();
            EventHandler away = (s, e) => Close(true);       // the window moved, was resized or hidden
            if (form != null) { form.Move += away; form.Resize += away; form.VisibleChanged += away; }
            view.Done += () => Close(false);
            drop.Closing += (s, e) => { if (e.CloseReason != ToolStripDropDownCloseReason.Keyboard) view.WalkAway(); };
            drop.Closed += (s, e) =>
            {
                if (form != null) { form.Move -= away; form.Resize -= away; form.VisibleChanged -= away; }
                popup = null; Open = null; closedAt = Environment.TickCount;
                if (ReferenceEquals(Mission?.Invoke(), m)) Take(view.Taken);        // another mission was opened meanwhile: nothing to set
                if (IsHandleCreated) BeginInvoke((Action)drop.Dispose); else drop.Dispose();
            };
            drop.Show(this, new Point(Math.Min(0, Width - wide), 0));       // its box lies over the field, the right edges in line
            view.Begin(first);
        }

        void Take(CounterChoice c)
        {
            if (c == null) return;
            int at = MissionData.Counters.FindIndex(x => x.Number == c.Number);
            if (at >= 0 && at != SelectedIndex) SelectedIndex = at;       // the window's own handler takes it from here: undo step, mission, grid
        }

        void Close(bool leaving)
        {
            var drop = popup; var view = Open;
            if (drop == null) return;
            if (leaving) { view.WalkAway(); if (popup == null) return; }
            drop.Close(ToolStripDropDownCloseReason.CloseCalled);
        }

        protected override void WndProc(ref Message m)
        {
            const int LButtonDown = 0x0201, LButtonDouble = 0x0203, MouseWheel = 0x020A;
            if (m.Msg == LButtonDown || m.Msg == LButtonDouble) { Focus(); BeginInvoke((Action)(() => ShowList())); return; }
            if (m.Msg == MouseWheel) return;       // the wheel over the closed field changed the counter unasked
            base.WndProc(ref m);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || e.Control) return;
            switch (e.KeyCode)
            {
                case Keys.Down: case Keys.Up: case Keys.F4: case Keys.Space: case Keys.Enter: ShowList(); e.Handled = e.SuppressKeyPress = true; break;
                case Keys.PageDown: case Keys.PageUp: case Keys.Home: case Keys.End: case Keys.Left: case Keys.Right: e.Handled = true; break;
            }
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!e.Handled && !char.IsControl(e.KeyChar)) ShowList(e.KeyChar.ToString());
            e.Handled = true;
        }
    }

    /// <summary>The Mission tab's Counter row as text: the counter's name and number. Typed text is a number as before, or a name or place that fits one counter. Added 2026-12-23.</summary>
    public sealed class CounterConverter : Int32Converter
    {
        public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type to) =>
            to == typeof(string) && value is int n ? CounterChoice.LabelOf(n) : base.ConvertTo(context, culture, value, to);

        public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
        {
            if (!(value is string s)) return base.ConvertFrom(context, culture, value);
            s = s.Trim();
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) return CounterChoice.Home(n);
            object was = context?.Instance is Mission m ? m.Counter : context?.PropertyDescriptor?.GetValue(context.Instance);
            if (was is int old && s == CounterChoice.LabelOf(old)) return old;
            var c = CounterChoice.Meant(CounterChoice.All(), s);
            return c != null ? c.Number : was ?? base.ConvertFrom(context, culture, value);       // text that fits none, or several: the old value
        }
    }

    /// <summary>The Mission tab's Counter row drops the same list down. Added 2026-12-23.</summary>
    public sealed class CounterEditor : UITypeEditor
    {
        public override bool IsDropDownResizable => false;
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context) => UITypeEditorEditStyle.DropDown;
        public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
        {
            if (!(provider?.GetService(typeof(IWindowsFormsEditorService)) is IWindowsFormsEditorService service) || !(value is int number)) return value;
            var font = Control.DefaultFont;
            using (var view = new CounterList(number, (context?.Instance as Mission)?.Name ?? "", font, TextRenderer.MeasureText(new string('n', 88), font).Width))
            {
                view.Done += service.CloseDropDown;
                view.HandleCreated += (s, e) => view.BeginInvoke((Action)(() => view.Begin()));
                service.DropDownControl(view);
                view.WalkAway();
                return view.Taken?.Number ?? value;
            }
        }
    }

    public partial class MainForm
    {
        /// <summary>Ties the two counter fields together: a click on the Mission tab's Counter row opens its list, a change there shows on the Counter tab, and the bar below says where the counter picked stands and what it lists. Added 2026-12-23.</summary>
        void HookCounterPick()
        {
            counterPick.Mission = () => current;
            counterPick.SelectedIndexChanged += (s, e) => { if (!filling) SayCounter(); };
            missionGrid.PropertyValueChanged += (s, e) =>
            {
                if (current == null || e.ChangedItem?.PropertyDescriptor?.Name != "Counter") return;
                bool was = filling; filling = true;
                counterPick.ShowCounter(current.Counter);
                filling = was;
                SayCounter();
            };
            MouseEventHandler again = (s, e) => { if (e.Button == MouseButtons.Left) OpenCounterRow(); };
            missionGrid.SelectedGridItemChanged += (s, e) =>
            {
                if (e.NewSelection?.PropertyDescriptor?.Name != "Counter" || !IsHandleCreated) return;
                if ((MouseButtons & MouseButtons.Left) != 0) OpenCounterRow();
                foreach (var text in CounterRowView()?.Controls.OfType<TextBoxBase>() ?? Enumerable.Empty<TextBoxBase>()) { text.MouseDown -= again; text.MouseDown += again; }      // and a click on the row when it is already marked
            };
        }

        bool counterRowOpening;
        Control CounterRowView() => missionGrid.Controls.Cast<Control>().FirstOrDefault(c => c.GetType().Name == "PropertyGridView");

        void SayCounter()
        {
            if (current == null) return;
            var c = CounterChoice.All().FirstOrDefault(x => x.Number == current.Counter);
            if (c != null) Say(current.Name + ": " + c.Label + ". " + c.About(current.Name));
        }

        /// <summary>Opens the Counter row's list once the mouse button is up again. The grid has no public way to, so its own F4 is called; without it the row's arrow still works.</summary>
        void OpenCounterRow()
        {
            if (counterRowOpening || missionGrid.SelectedGridItem?.PropertyDescriptor?.Name != "Counter") return;
            counterRowOpening = true;
            var wait = new Timer { Interval = 15 };
            wait.Tick += (s, e) =>
            {
                if ((MouseButtons & MouseButtons.Left) != 0) return;
                wait.Dispose(); counterRowOpening = false;
                if (missionGrid.IsDisposed || missionGrid.SelectedGridItem?.PropertyDescriptor?.Name != "Counter") return;
                var view = CounterRowView();
                try { view?.GetType().GetMethod("F4Selection", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(view, new object[] { true }); } catch (TargetInvocationException) { }
            };
            wait.Start();
        }
    }
}
