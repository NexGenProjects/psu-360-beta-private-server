using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MemoryProfiler.Generated;

namespace MemoryProfiler
{
    static class Program
    {
        [STAThread]
        static void Main() { Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new MainForm()); }
    }

    /// <summary>
    /// The Memory Profiler window (added 2026-12-15: 'view the memory of things that are happening in real time ... when we click on a certain code of
    /// memory it should highlight the object it relates to ingame'): every game object of the task tree, refreshed live; the selected one's memory with the
    /// bytes that changed lit up; clicking an object (or a word in its memory that points at another object) marks that object in the game with a reticle.
    /// </summary>
    sealed class MainForm : Form
    {
        readonly ListView list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, VirtualMode = true, MultiSelect = false, Font = new Font("Consolas", 9f) };
        readonly TextBox filter = new TextBox { Width = 180 };
        readonly TextBox address = new TextBox { Width = 90 };
        readonly ComboBox rate = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
        readonly ComboBox size = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
        readonly CheckBox mark = new CheckBox { Text = "Highlight in game", Checked = true, AutoSize = true };
        readonly Label status = new Label { AutoSize = true, Padding = new Padding(8, 6, 0, 0) };
        readonly TextBox details = new TextBox { Dock = DockStyle.Top, Height = 150, Multiline = true, ReadOnly = true, Font = new Font("Consolas", 9f), ScrollBars = ScrollBars.Vertical };
        readonly HexView hex = new HexView { Dock = DockStyle.Fill };
        readonly DetailView detail = new DetailView { Dock = DockStyle.Fill };      // the Detailed view tab (added 2026-12-15)
        readonly Timer refresh = new Timer(), marker = new Timer();
        readonly Walker walker = new Walker();
        readonly Highlight highlight = new Highlight();
        GameMemory game;
        List<TaskInfo> all = new List<TaskInfo>(), shown = new List<TaskInfo>();
        Dictionary<uint, TaskInfo> byAddr = new Dictionary<uint, TaskInfo>();
        uint selected;          // a task's address, or any address typed in

        public MainForm()
        {
            Text = "PSU Memory Profiler";
            Size = new Size(1400, 860);
            foreach (var c in new[] { ("Class", 260), ("Name", 150), ("Address", 90), ("Kind", 80), ("Net id", 70), ("Position", 210), ("Flags", 60) }) list.Columns.Add(c.Item1, c.Item2);
            list.RetrieveVirtualItem += (s, e) => e.Item = Row(shown[e.ItemIndex]);
            list.SelectedIndexChanged += (s, e) => { if (list.SelectedIndices.Count > 0) Select(shown[list.SelectedIndices[0]].Addr, false); };
            rate.Items.AddRange(new object[] { "Paused", "0.25 s", "0.5 s", "1 s", "2 s" }); rate.SelectedIndex = 2;
            rate.SelectedIndexChanged += (s, e) => SetRate();
            size.Items.AddRange(new object[] { "0x100", "0x200", "0x400", "0x1000" }); size.SelectedIndex = 1;
            size.SelectedIndexChanged += (s, e) => hex.Length = Convert.ToInt32((string)size.SelectedItem, 16);
            detail.Describe = Describe;
            detail.WordClicked += v => { if (byAddr.ContainsKey(v)) Select(v, true); };
            hex.Length = 0x200;
            filter.TextChanged += (s, e) => ApplyFilter();
            var go = new Button { Text = "Go", Width = 40 };
            go.Click += (s, e) => { if (uint.TryParse(address.Text.Trim().Replace("0x", ""), System.Globalization.NumberStyles.HexNumber, null, out uint a)) Select(a, true); };
            var clear = new Button { Text = "Clear highlight", AutoSize = true };
            clear.Click += (s, e) => highlight.Clear(game);
            mark.CheckedChanged += (s, e) => { if (!mark.Checked) highlight.Clear(game); };
            hex.WordClicked += v => { if (byAddr.ContainsKey(v)) Select(v, true); };

            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(4) };
            bar.Controls.AddRange(new Control[] { new Label { Text = "Find:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, filter, new Label { Text = "Refresh:", AutoSize = true, Padding = new Padding(8, 6, 0, 0) }, rate,
                new Label { Text = "Address:", AutoSize = true, Padding = new Padding(8, 6, 0, 0) }, address, go, new Label { Text = "Show:", AutoSize = true, Padding = new Padding(8, 6, 0, 0) }, size, mark, clear, status });
            var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 760 };
            split.Panel1.Controls.Add(list);
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var hexTab = new TabPage("Hex view"); hexTab.Controls.Add(hex);
            var detailTab = new TabPage("Detailed view"); detailTab.Controls.Add(detail);
            tabs.TabPages.Add(hexTab); tabs.TabPages.Add(detailTab);
            split.Panel2.Controls.Add(tabs);
            split.Panel2.Controls.Add(details);
            Controls.Add(split);
            Controls.Add(bar);

            refresh.Tick += (s, e) => Tick();
            marker.Interval = (int)Profiler.MarkerMs;
            marker.Tick += (s, e) => KeepMark();
            marker.Start();
            SetRate();
            FormClosing += (s, e) => { highlight.Clear(game); game?.Dispose(); };
            Shown += (s, e) => Tick();
        }

        void SetRate()
        {
            var r = (string)rate.SelectedItem;
            refresh.Enabled = r != "Paused";
            if (refresh.Enabled) refresh.Interval = (int)(double.Parse(r.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture) * 1000);
        }

        ListViewItem Row(TaskInfo t) => new ListViewItem(new[] { new string(' ', Math.Min(t.Depth, 12) * 2) + t.Class, t.Name ?? "", t.Addr.ToString("X8"), t.Kind,
            t.NetId != 0 ? t.NetId.ToString("X") : "", t.HasPos ? string.Format("{0:0.0}, {1:0.0}, {2:0.0}", t.X, t.Y, t.Z) : "", t.Flags.ToString("X") });

        void Tick()
        {
            if (game == null || !game.Alive)
            {
                game?.Dispose();
                game = GameMemory.Attach();
                if (game == null) { status.Text = "Waiting for the game (xenia_canary_netplay) to run..."; return; }
            }
            try { all = walker.Walk(game); }
            catch (Exception ex) { status.Text = "Reading failed: " + ex.Message; return; }
            byAddr = all.GroupBy(t => t.Addr).ToDictionary(g => g.Key, g => g.First());
            ApplyFilter();
            status.Text = all.Count + " objects in the game (" + all.Count(t => t.HasPos) + " with a position)" + (game.CanWrite ? "" : " - read only") + (highlight.Why.Length > 0 ? " - " + highlight.Why : "");
            RefreshSelected();
        }

        void ApplyFilter()
        {
            string f = filter.Text.Trim();
            shown = f.Length == 0 ? all : all.Where(t => t.Class.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 || (t.Name ?? "").IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0
                || t.Addr.ToString("X8").Contains(f.ToUpperInvariant()) || t.Kind == f.ToLowerInvariant()).ToList();
            list.VirtualListSize = shown.Count;
            int i = shown.FindIndex(t => t.Addr == selected);
            list.SelectedIndices.Clear();
            if (i >= 0) { list.SelectedIndices.Add(i); }
            list.Invalidate();
        }

        void Select(uint a, bool scroll)
        {
            if (a != selected) { highlight.Clear(game); hex.Reset(); detail.Reset(); }
            selected = a;
            if (scroll)
            {
                int i = shown.FindIndex(t => t.Addr == a);
                if (i < 0 && filter.Text.Length > 0) { filter.Text = ""; i = shown.FindIndex(t => t.Addr == a); }
                if (i >= 0) { list.SelectedIndices.Clear(); list.SelectedIndices.Add(i); list.EnsureVisible(i); }
            }
            RefreshSelected();
            KeepMark();
        }

        void RefreshSelected()
        {
            if (game == null || selected == 0) return;
            var bytes = game.Read(selected, hex.Length);
            hex.Show(selected, bytes);
            detail.Show(selected, bytes);
            byAddr.TryGetValue(selected, out var t);
            if (t == null) { details.Text = "Address " + selected.ToString("X8") + " (not an object of the task tree)"; return; }
            var parent = byAddr.TryGetValue(t.Parent, out var p) ? p.Class + " " + p.Addr.ToString("X8") : t.Parent.ToString("X8");
            details.Text = t.Class + (t.Name != null && t.Name != t.Class ? "  \"" + t.Name + "\"" : "") + Environment.NewLine
                + "Address " + t.Addr.ToString("X8") + "   vtable " + t.Vtable.ToString("X8") + "   parent " + parent + Environment.NewLine
                + "Flags " + t.Flags.ToString("X4") + "   type bits " + t.Type.ToString("X8") + (t.Kind.Length > 0 ? " (" + t.Kind + ")" : "") + (t.NetId != 0 ? "   net id " + t.NetId.ToString("X") : "") + Environment.NewLine
                + (t.HasPos ? string.Format("Position {0:0.00}, {1:0.00}, {2:0.00}", t.X, t.Y, t.Z) : "No position (not a placed thing)") + Environment.NewLine
                + (mark.Checked ? (highlight.On ? "Highlighted in the game (yellow reticle)." : t.HasPos ? "Not highlighted: " + (highlight.Why.Length > 0 ? highlight.Why : "waiting") : "") : "") + Environment.NewLine
                + "Red bytes changed since the last refresh. Click a word that points at another object to jump to it.";
        }

        /// <summary>What a 32-bit value points at, for the Detailed view: an object of the tree, a class's vtable, code or data in the game's program, a string.</summary>
        string Describe(uint v)
        {
            if (v == 0) return "";
            if (byAddr.TryGetValue(v, out var t)) return "-> " + t.Class + (t.Name != null && t.Name != t.Class ? " \"" + t.Name + "\"" : "") + " (click to go)";
            if (game == null) return "";
            if (v >= 0x82000000 && v < 0x83000000)
            {
                var cls = walker.ClassOf(game, v);
                if (cls != null) return "-> vtable of " + cls;
                var str = game.CStr(v, 48);
                return str != null && str.Length >= 3 ? "-> \"" + str + "\" (game data)" : "-> game code/data";
            }
            if (v >= 0x40000000 && v < 0xA0000000)
            {
                var str = game.CStr(v, 48);
                if (str != null && str.Length >= 3) return "-> \"" + str + "\"";
                var vt = game.U32(v);
                var cls = vt != 0 ? walker.ClassOf(game, vt) : null;
                if (cls != null) return "-> a " + cls + " (not in the tree)";
            }
            return "";
        }

        void KeepMark()
        {
            if (!mark.Checked || game == null || selected == 0 || !byAddr.TryGetValue(selected, out var t) || !t.HasPos) return;
            if (!game.Alive) return;
            // the object's position now, from its own memory
            var b = game.Read(t.Addr, 0x130);
            if (b == null || GameMemory.Be32(b, 0) != t.Vtable) { highlight.Clear(game); return; }
            int at = (t.Type & 0x200000) != 0 && b != null ? (int)Profiler.PosEnemy : (int)Profiler.PosActor;
            float x = GameMemory.BeF32(b, at), y = GameMemory.BeF32(b, at + 4), z = GameMemory.BeF32(b, at + 8);
            if (Math.Abs(x - t.X) > 0.01 || Math.Abs(y - t.Y) > 0.01 || Math.Abs(z - t.Z) > 0.01) { if (Math.Abs(t.X) < 1e7) { t.X = x; t.Y = y; t.Z = z; } }
            highlight.Show(game, t.X, t.Y, t.Z);
        }
    }

    /// <summary>
    /// The Detailed view (added 2026-12-15: 'another view in the profiler called detailed view which shows the hex numbers and the byte data'): the memory
    /// a 4-byte word a row: offset, address, its bytes in hex, and what they read as (u32, s32, the two u16, float, text) and point at. A row whose
    /// value changed since the last read is red (then orange); clicking a row whose value is an object selects it.
    /// </summary>
    sealed class DetailView : ListView
    {
        byte[] now;
        DateTime[] changedAt;
        uint at;
        public Func<uint, string> Describe = v => "";
        public event Action<uint> WordClicked;
        readonly Dictionary<int, string> described = new Dictionary<int, string>();

        public DetailView()
        {
            View = View.Details; FullRowSelect = true; VirtualMode = true; MultiSelect = false; HideSelection = false; Font = new Font("Consolas", 9f);
            foreach (var c in new[] { ("Offset", 60), ("Address", 85), ("Bytes", 100), ("Hex", 80), ("Unsigned", 95), ("Signed", 95), ("Hi / lo u16", 100), ("Float", 95), ("Text", 50), ("Points to", 330) }) Columns.Add(c.Item1, c.Item2);
            RetrieveVirtualItem += (s, e) => e.Item = Row(e.ItemIndex);
            ItemActivate += (s, e) => Pick();
            MouseClick += (s, e) => Pick();
        }

        void Pick()
        {
            if (SelectedIndices.Count == 0 || now == null) return;
            int o = SelectedIndices[0] * 4;
            if (o + 4 <= now.Length) WordClicked?.Invoke(GameMemory.Be32(now, o));
        }

        public void Reset() { now = null; changedAt = null; described.Clear(); VirtualListSize = 0; }

        public void Show(uint address, byte[] data)
        {
            if (address != at) Reset();
            at = address;
            if (data != null)
            {
                if (changedAt == null || changedAt.Length != data.Length / 4) changedAt = new DateTime[data.Length / 4];
                if (now != null && now.Length == data.Length)
                    for (int w = 0; w < data.Length / 4; w++)
                        if (GameMemory.Be32(now, w * 4) != GameMemory.Be32(data, w * 4)) { changedAt[w] = DateTime.UtcNow; described.Remove(w); }
            }
            now = data;
            int rows = now == null ? 0 : now.Length / 4;
            if (VirtualListSize != rows) VirtualListSize = rows;
            Invalidate();
        }

        ListViewItem Row(int w)
        {
            int o = w * 4;
            if (now == null || o + 4 > now.Length) return new ListViewItem(new[] { "", "", "", "", "", "", "", "", "", "" });
            uint v = GameMemory.Be32(now, o);
            float f = GameMemory.BeF32(now, o);
            var text = new string(now.Skip(o).Take(4).Select(b => b >= 32 && b < 127 ? (char)b : '.').ToArray());
            if (!described.TryGetValue(w, out var points)) described[w] = points = Describe(v);
            var item = new ListViewItem(new[] {
                "+" + o.ToString("X3"), (at + (uint)o).ToString("X8"),
                string.Join(" ", now.Skip(o).Take(4).Select(b => b.ToString("X2"))), v.ToString("X8"), v.ToString(), ((int)v).ToString(),
                (v >> 16).ToString() + " / " + (v & 0xFFFF).ToString(),
                float.IsNaN(f) || float.IsInfinity(f) || (Math.Abs(f) < 1e-6 && f != 0) || Math.Abs(f) > 1e9 ? "" : f.ToString("0.####"),
                text, points });
            var age = changedAt == null ? 99 : (DateTime.UtcNow - changedAt[w]).TotalSeconds;
            item.ForeColor = age < 1.5 ? Color.Red : age < 5 ? Color.DarkOrange : points.Contains("(click to go)") ? Color.RoyalBlue : Color.Black;
            return item;
        }
    }

    /// <summary>A hex view of one address's memory: offsets, 16 bytes a row (the ones that changed since the last read in red), and the bytes as text.</summary>
    sealed class HexView : Control
    {
        byte[] now, before;
        DateTime[] changedAt;
        uint at;
        public int Length = 0x200;
        public event Action<uint> WordClicked;
        readonly Font font = new Font("Consolas", 9.5f);
        readonly VScrollBar scroll = new VScrollBar { Dock = DockStyle.Right };
        int lineH = 16, charW = 8;

        public HexView()
        {
            DoubleBuffered = true; BackColor = Color.White;
            Controls.Add(scroll);
            scroll.Scroll += (s, e) => Invalidate();
            MouseWheel += (s, e) => { scroll.Value = Math.Max(0, Math.Min(scroll.Maximum, scroll.Value - Math.Sign(e.Delta) * 3)); Invalidate(); };
        }

        public void Reset() { before = null; now = null; changedAt = null; }

        public void Show(uint address, byte[] data)
        {
            if (address != at) Reset();
            at = address;
            before = now; now = data;
            if (now != null)
            {
                if (changedAt == null || changedAt.Length != now.Length) changedAt = new DateTime[now.Length];
                if (before != null && before.Length == now.Length) for (int i = 0; i < now.Length; i++) if (now[i] != before[i]) changedAt[i] = DateTime.UtcNow;
            }
            scroll.Maximum = Math.Max(0, Length / 16);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            lineH = font.Height; charW = (int)Math.Ceiling(g.MeasureString("0000000000", font).Width / 10) ;
            if (now == null) { g.DrawString(at == 0 ? "Pick an object" : "Can't read " + at.ToString("X8"), font, Brushes.Gray, 8, 8); return; }
            int first = scroll.Value, rows = Height / lineH + 1;
            for (int r = 0; r < rows && (first + r) * 16 < now.Length; r++)
            {
                int o = (first + r) * 16, y = r * lineH + 4;
                g.DrawString("+" + o.ToString("X3") + "  " + (at + (uint)o).ToString("X8"), font, Brushes.DimGray, 4, y);
                var text = new char[16];
                for (int i = 0; i < 16 && o + i < now.Length; i++)
                {
                    var age = (DateTime.UtcNow - changedAt[o + i]).TotalSeconds;
                    var brush = age < 1.5 ? Brushes.Red : age < 5 ? Brushes.DarkOrange : Brushes.Black;
                    g.DrawString(now[o + i].ToString("X2"), font, brush, 4 + charW * (16 + i * 3 + (i >= 8 ? 1 : 0)), y);
                    byte c = now[o + i]; text[i] = c >= 32 && c < 127 ? (char)c : '.';
                }
                g.DrawString(new string(text), font, Brushes.SteelBlue, 4 + charW * 66, y);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); var w = WordAt(e.Location); if (w.HasValue && now != null) { int o = w.Value; uint v = GameMemory.Be32(now, o); float f = GameMemory.BeF32(now, o);
            var tip = "+" + o.ToString("X3") + ": " + v.ToString("X8") + " = " + v + (Math.Abs(f) > 1e-6 && Math.Abs(f) < 1e7 ? " = " + f.ToString("0.###") + "f" : ""); if (tip != lastTip) { lastTip = tip; toolTip.SetToolTip(this, tip); } } }
        string lastTip = ""; readonly ToolTip toolTip = new ToolTip();

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            var w = WordAt(e.Location);
            if (w.HasValue && now != null) WordClicked?.Invoke(GameMemory.Be32(now, w.Value));
        }

        /// <summary>The 4-byte word under the mouse (its offset), aligned.</summary>
        int? WordAt(Point p)
        {
            if (now == null) return null;
            int r = (p.Y - 4) / lineH, col = (p.X - 4) / charW - 16;
            if (r < 0 || col < 0 || col > 48) return null;
            int i = col / 3; if (i >= 8) i = (col - 1) / 3;
            int o = (scroll.Value + r) * 16 + Math.Min(15, i);
            o &= ~3;
            return o + 4 <= now.Length ? (int?)o : null;
        }
    }
}
