using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using PsuServer.Generated;
namespace MissionImporter
{
    // What a talking NPC says (creator 2026-11-22: "Make it where we can edit this npc for its tutorial text if we want too and add options in
    // the level editor program"): the Lobby editor's Edit talk. Kept in MongoDB "<db>-Lobbies" collection "Talk", one row a talking NPC
    // (sheets/talk_npcs.json id as _id); the server reads it as it starts (server/Data/TalkEdits.cs).
    public sealed class TalkChoice { public string Label = "", Does = "leave"; }
    public sealed class TalkWindow { public string Id = "", Question = "", Back = "leave"; public List<TalkChoice> Choices = new List<TalkChoice>(); }
    public sealed class TalkLesson { public string Id = "", Title = ""; public List<string> Pages = new List<string>(); }
    /// <summary>One talking NPC's words: greeting, first window, windows, lessons, and the lines said before each mission list.</summary>
    public sealed class TalkSetup
    {
        public string NpcId = "", Place = "", Greeting = "", First = "";
        public List<TalkWindow> Windows = new List<TalkWindow>();
        public List<TalkLesson> Lessons = new List<TalkLesson>();
        public Dictionary<string, List<string>> Lists = new Dictionary<string, List<string>>();
        public const int MaxChoices = 8, MaxLabel = 30, BubbleLines = 3, BubbleWidth = 34;
        public const string HowTo = "One row what a talking NPC says (Level Editor, Lobby editor, Edit talk); _id = its name in sheets/talk_npcs.json. greeting = its first speech bubble; " +
            "menu = the first choice window; menus = the choice windows [{id, question, back (what B does), choices [{label, does}]}], does = leave, menu:<window id>, lesson:<lesson id> " +
            "or list:<counter>:<section> (opens that mission list); lessons = [{id, title, pages: one speech bubble each}]; lists = what it says before a mission list opens. Delete the row to put it back. " +
            "The server reads this as it starts.";
        /// <summary>The NPC's words as the server's sheets have them.</summary>
        public static TalkSetup FromSheets(Counters.TalkNpc n)
        {
            var t = new TalkSetup { NpcId = n.Id, Place = n.Place, Greeting = n.Greeting, First = n.Menu };
            var mine = Counters.TalkMenus.Where(m => m.Npc == n.Id).ToList();
            foreach (var m in mine)
                t.Windows.Add(new TalkWindow { Id = m.Id, Question = m.Question, Back = m.Back, Choices = m.Labels.Select((l, i) => new TalkChoice { Label = l, Does = m.Does[i] }).ToList() });
            var does = new HashSet<string>(mine.SelectMany(m => m.Does.Concat(new[] { m.Back })));
            // this NPC's own: the lessons, mission lists and counters its sheet windows open (two NPCs stand in Guardians Colony 5)
            foreach (var g in Counters.Guardians.Where(g => g.Kind == "lesson" && does.Contains("lesson:" + g.Id)).OrderBy(g => g.Order))
                t.Lessons.Add(new TalkLesson { Id = g.Id, Title = g.Title, Pages = g.Talk.ToList() });
            foreach (var g in Counters.Guardians.Where(g => g.Kind == "section" && g.Door != "none" && does.Any(d => d.StartsWith("list:") && d.EndsWith(":" + g.Id)))) t.Lists[g.Id] = g.Talk.ToList();
            for (int i = 0; i < n.CounterDoors.Length; i++) t.Lists[n.CounterDoors[i]] = n.CounterTalk[i].ToList();
            return t;
        }
        /// <summary>A MongoDB row's words (anything it leaves out stays as the sheets have it).</summary>
        public static TalkSetup FromRow(Counters.TalkNpc n, Dictionary<string, object> r)
        {
            var t = FromSheets(n);
            string S(Dictionary<string, object> d, string k, string or = "") => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture).Replace("\r", "") : or;
            List<Dictionary<string, object>> L(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v is List<object> l ? l.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
            List<string> P(Dictionary<string, object> d) => d.TryGetValue("pages", out var v) && v is List<object> l ? l.Select(x => Convert.ToString(x, CultureInfo.InvariantCulture).Replace("\r", "")).ToList() : new List<string>();
            t.Greeting = S(r, "greeting", t.Greeting);
            t.First = S(r, "menu", t.First);
            var windows = L(r, "menus");
            if (windows.Count > 0)
                t.Windows = windows.Select(m => new TalkWindow { Id = S(m, "id"), Question = S(m, "question"), Back = S(m, "back", "leave"),
                    Choices = L(m, "choices").Select(c => new TalkChoice { Label = S(c, "label"), Does = S(c, "does", "leave") }).ToList() }).ToList();
            foreach (var l in L(r, "lessons"))
            {
                var had = t.Lessons.FirstOrDefault(x => x.Id == S(l, "id"));
                if (had == null) t.Lessons.Add(had = new TalkLesson { Id = S(l, "id") });
                had.Title = S(l, "title", had.Title); had.Pages = P(l);
            }
            foreach (var l in L(r, "lists")) t.Lists[S(l, "section")] = P(l);
            return t;
        }
        public Dictionary<string, object> ToRow() => new Dictionary<string, object>
        {
            { "_id", NpcId }, { "place", Place }, { "greeting", Greeting }, { "menu", First },
            { "menus", Windows.Select(m => (object)new Dictionary<string, object> { { "id", m.Id }, { "question", m.Question }, { "back", m.Back },
                { "choices", m.Choices.Select(c => (object)new Dictionary<string, object> { { "label", c.Label }, { "does", c.Does } }).ToList() } }).ToList() },
            { "lessons", Lessons.Select(l => (object)new Dictionary<string, object> { { "id", l.Id }, { "title", l.Title }, { "pages", l.Pages.Cast<object>().ToList() } }).ToList() },
            { "lists", Lists.Select(kv => (object)new Dictionary<string, object> { { "section", kv.Key }, { "pages", kv.Value.Cast<object>().ToList() } }).ToList() },
            { "howTo", HowTo },
        };
        /// <summary>The same words (for "changed from the server's?").</summary>
        public string Key() => new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(ToRow().Where(kv => kv.Key != "howTo").ToDictionary(kv => kv.Key, kv => kv.Value));
        public TalkSetup Copy() { var r = ToRow(); var n = Counters.TalkNpcs.First(x => x.Id == NpcId); return FromRow(n, r); }
        /// <summary>Everything a choice can do here, as (code, what the editor shows).</summary>
        public List<(string Code, string Text)> Actions()
        {
            var a = new List<(string, string)> { ("leave", "Leave (end the talk)") };
            foreach (var w in Windows) a.Add(("menu:" + w.Id, "Open window: " + w.Id));
            foreach (var g in Counters.Guardians.Where(g => g.Kind == "section" && g.Door != "none"))
            {
                var door = Zones.Doors.FirstOrDefault(d => d.Id == g.Door);
                var counter = door == null ? null : Counters.Rows.FirstOrDefault(c => c.Number == door.Counter);
                if (door != null && counter != null && door.Place == Place) a.Add(("list:" + counter.Id + ":" + g.Id, "Mission list: " + g.Title));
            }
            var sectionDoors = new HashSet<string>(Counters.Guardians.Select(g => g.Door));
            foreach (var door in Zones.Doors.Where(d => d.Place == Place && !sectionDoors.Contains(d.Id)))
            {
                var counter = Counters.Rows.FirstOrDefault(c => c.Number == door.Counter);
                if (counter != null) a.Add(("counter:" + door.Id, "Counter: " + counter.Name.Replace("\n", " ")));
            }
            if (Zones.ClassPicks.Length > 0) a.Add(("type-window", "Open the type change window (" + Zones.ClassPicks.Max(x => x.ChangePrice) + " Meseta)"));
            foreach (var l in Lessons) a.Add(("lesson:" + l.Id, "Lesson: " + l.Title + " (" + l.Id + ")"));
            return a;
        }
        /// <summary>What a Lists key is, for the editor: a GUARDIANS section's list, or the counter a door opens.</summary>
        public static string ListName(string key)
        {
            if (key == "type-window") return "the type change window";
            var g = Counters.Guardians.FirstOrDefault(x => x.Kind == "section" && x.Id == key);
            if (g != null) return "the " + g.Title + " list";
            var door = Zones.Doors.FirstOrDefault(d => d.Id == key);
            var counter = door == null ? null : Counters.Rows.FirstOrDefault(c => c.Number == door.Counter);
            return counter != null ? "the " + counter.Name.Replace("\n", " ") + " counter" : key;
        }
        /// <summary>What would go wrong in the game, one line each. Blocking ones stop OK; the rest are warnings.</summary>
        public List<string> Problems(out bool blocking)
        {
            var p = new List<string>(); blocking = false;
            var codes = new HashSet<string>(Actions().Select(x => x.Code));
            void Bubble(string text, string where)
            {
                var lines = text.Replace("\r", "").Split('\n');
                if (lines.Length > BubbleLines) p.Add(where + ": more than " + BubbleLines + " lines in one speech bubble (start a new bubble with an empty line).");
                if (lines.Any(l => l.Length > BubbleWidth)) p.Add(where + ": a line longer than " + BubbleWidth + " characters (press Enter to break it).");
            }
            if (Greeting.Trim().Length == 0) { p.Add("The greeting is empty."); blocking = true; }
            Bubble(Greeting, "Greeting");
            if (!Windows.Any(w => w.Id == First)) { p.Add("The first window (" + First + ") doesn't exist."); blocking = true; }
            foreach (var w in Windows)
            {
                if (w.Choices.Count == 0) { p.Add("Window " + w.Id + " has no choices."); blocking = true; }
                if (w.Choices.Count > MaxChoices) { p.Add("Window " + w.Id + " has " + w.Choices.Count + " choices; the game shows at most " + MaxChoices + "."); blocking = true; }
                if (w.Question.Trim().Length == 0) p.Add("Window " + w.Id + " has no question.");
                foreach (var c in w.Choices)
                {
                    if (c.Label.Trim().Length == 0) { p.Add("Window " + w.Id + ": a choice has no words."); blocking = true; }
                    if (c.Label.Length > MaxLabel) p.Add("Window " + w.Id + ": \"" + c.Label + "\" is longer than " + MaxLabel + " characters.");
                    if (!codes.Contains(c.Does)) { p.Add("Window " + w.Id + ": \"" + c.Label + "\" leads nowhere (" + c.Does + ")."); blocking = true; }
                }
                if (!codes.Contains(w.Back)) { p.Add("Window " + w.Id + ": its B button leads nowhere (" + w.Back + ")."); blocking = true; }
            }
            foreach (var l in Lessons)
            {
                if (l.Pages.Count == 0) p.Add("Lesson " + l.Title + " has nothing to say.");
                for (int i = 0; i < l.Pages.Count; i++) Bubble(l.Pages[i], "Lesson " + l.Title + ", bubble " + (i + 1));
            }
            foreach (var kv in Lists) for (int i = 0; i < kv.Value.Count; i++) Bubble(kv.Value[i], "Before " + TalkSetup.ListName(kv.Key) + ", bubble " + (i + 1));
            return p;
        }
        /// <summary>Speech bubbles as one text box: an empty line between bubbles.</summary>
        public static string Join(IEnumerable<string> pages) => string.Join("\r\n\r\n", pages.Select(x => x.Replace("\r", "").Replace("\n", "\r\n")));
        public static List<string> Split(string text) =>
            System.Text.RegularExpressions.Regex.Split(text.Replace("\r", ""), "\n[ \t]*\n").Select(x => x.Trim('\n')).Where(x => x.Trim().Length > 0).ToList();
    }
    /// <summary>The Edit talk window: greeting, choice windows, lessons, and what's said before the mission lists.</summary>
    public sealed class TalkEditor : Form
    {
        readonly TalkSetup t;
        readonly TextBox greeting = Box(3);
        readonly ComboBox first = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
        readonly ListBox windows = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        readonly TextBox question = Box(1);
        readonly ComboBox back = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        readonly DataGridView choices = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, MultiSelect = false };
        readonly ListBox lessons = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        readonly TextBox lessonTitle = Box(1), lessonPages = Box(14);
        readonly Dictionary<string, TextBox> listBoxes = new Dictionary<string, TextBox>();
        readonly Label problems = new Label { Dock = DockStyle.Bottom, Height = 70, ForeColor = Color.FromArgb(255, 115, 115), Padding = new Padding(6), Tag = "keep-color" };
        bool filling;
        public bool PutBack { get; private set; }
        static TextBox Box(int lines) => new TextBox { Multiline = lines > 1, ScrollBars = lines > 1 ? ScrollBars.Vertical : ScrollBars.None, Height = lines > 1 ? 18 * lines + 8 : 24, Dock = DockStyle.Top, Font = new Font("Consolas", 10f), AcceptsReturn = lines > 1 };
        public TalkEditor(TalkSetup setup, string npcName)
        {
            t = setup;
            Text = "Edit talk - " + npcName;
            Size = new Size(980, 720); StartPosition = FormStartPosition.CenterParent; MinimizeBox = false;
            var top = new Panel { Dock = DockStyle.Top, Height = 120, Padding = new Padding(6) };
            top.Controls.Add(greeting);
            top.Controls.Add(new Label { Dock = DockStyle.Top, Height = 20, Text = "Greeting (her first speech bubble when you press Talk: up to 3 lines of 34 characters):" });
            var firstRow = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 30 };
            firstRow.Controls.Add(new Label { Text = "First choice window:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            firstRow.Controls.Add(first);
            top.Controls.Add(firstRow);
            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(WindowsTab());
            tabs.TabPages.Add(LessonsTab());
            tabs.TabPages.Add(ListsTab());
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
            var ok = new Button { Text = "OK", Width = 90 }; var cancel = new Button { Text = "Cancel", Width = 90, DialogResult = DialogResult.Cancel };
            var putBack = new Button { Text = "Put back as the server has it", AutoSize = true };
            bottom.Controls.AddRange(new Control[] { cancel, ok, putBack });
            ok.Click += (s, e) => { Take(); var p = t.Problems(out bool blocking); if (blocking) { ShowProblems(); MessageBox.Show(this, "Fix the lines in red first:\n\n" + string.Join("\n", p), Text); return; } DialogResult = DialogResult.OK; };
            putBack.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "Put all of this NPC's words back as the server has them? (Server > Save to MongoDB keeps that.)", Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                PutBack = true; DialogResult = DialogResult.OK;
            };
            CancelButton = cancel;
            Controls.Add(tabs);
            Controls.Add(problems);
            Controls.Add(top);
            Controls.Add(bottom);
            greeting.Text = TalkSetup.Join(new[] { t.Greeting });
            FillWindows(); FillLessons();
            greeting.Leave += (s, e) => { Take(); ShowProblems(); };
            first.SelectedIndexChanged += (s, e) => { if (!filling && first.SelectedItem != null) t.First = (string)first.SelectedItem; ShowProblems(); };
            ShowProblems();
            MainForm.ApplyDarkTheme(this);
        }
        TabPage WindowsTab()
        {
            var page = new TabPage("Choice windows");
            var left = new Panel { Dock = DockStyle.Left, Width = 280, Padding = new Padding(4) };
            var lb = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 34 };
            lb.Controls.Add(Btn("New window", () =>
            {
                Take();
                int n = 1; while (t.Windows.Any(w => w.Id == "window-" + n)) n++;
                var w = new TalkWindow { Id = "window-" + n, Question = "What would you like?", Back = "menu:" + t.First, Choices = { new TalkChoice { Label = "Back", Does = "menu:" + t.First } } };
                t.Windows.Add(w); FillWindows(); windows.SelectedItem = windows.Items.Cast<object>().Last();
            }));
            lb.Controls.Add(Btn("Delete window", () =>
            {
                var w = Window; if (w == null) return;
                if (w.Id == t.First) { MessageBox.Show(this, "That's the first window. Pick another first window before deleting it.", Text); return; }
                if (MessageBox.Show(this, "Delete window " + w.Id + "? Choices that open it will need a new place to go.", Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                t.Windows.Remove(w); FillWindows();
            }));
            left.Controls.Add(windows);
            left.Controls.Add(new Label { Dock = DockStyle.Top, Height = 20, Text = "Windows (each is one list of choices):" });
            left.Controls.Add(lb);
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6) };
            var cb = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 34 };
            cb.Controls.Add(Btn("Add choice", () =>
            {
                Take(); var w = Window; if (w == null) return;
                if (w.Choices.Count >= TalkSetup.MaxChoices) { MessageBox.Show(this, "The game shows at most " + TalkSetup.MaxChoices + " choices in one window. Make a new window for more.", Text); return; }
                w.Choices.Add(new TalkChoice { Label = "New choice", Does = "leave" }); FillChoices(); choices.CurrentCell = choices.Rows[choices.Rows.Count - 1].Cells[0];
            }));
            cb.Controls.Add(Btn("Remove choice", () => { Take(); var w = Window; int i = choices.CurrentRow?.Index ?? -1; if (w == null || i < 0) return; w.Choices.RemoveAt(i); FillChoices(); }));
            cb.Controls.Add(Btn("Move up", () => MoveChoice(-1)));
            cb.Controls.Add(Btn("Move down", () => MoveChoice(1)));
            right.Controls.Add(choices);
            right.Controls.Add(new Label { Dock = DockStyle.Top, Height = 34, Text = "Choices, top to bottom as the game lists them (at most 8). \"Does\" is what picking it does: open another window, a lesson, a mission list, a counter, the type change window, or leave." });
            var backRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 30 };
            backRow.Controls.Add(new Label { Text = "B button does:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            backRow.Controls.Add(back);
            right.Controls.Add(backRow);
            right.Controls.Add(question);
            right.Controls.Add(new Label { Dock = DockStyle.Top, Height = 20, Text = "Question (the window's title line):" });
            right.Controls.Add(cb);
            choices.Columns.Add(new DataGridViewTextBoxColumn { Name = "Label", HeaderText = "Choice (what the player sees, up to 30 characters)", FillWeight = 45 });
            choices.Columns.Add(new DataGridViewComboBoxColumn { Name = "Does", HeaderText = "Does", FillWeight = 55, DisplayMember = "Text", ValueMember = "Code", FlatStyle = FlatStyle.Flat });
            choices.CurrentCellDirtyStateChanged += (s, e) => { if (choices.IsCurrentCellDirty) choices.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            choices.CellValueChanged += (s, e) => { if (!filling) { Take(); ShowProblems(); } };
            choices.DataError += (s, e) => { e.ThrowException = false; };
            windows.SelectedIndexChanged += (s, e) => { if (!filling) ShowWindow(); };
            question.Leave += (s, e) => { Take(); FillWindowNames(); ShowProblems(); };
            back.SelectedIndexChanged += (s, e) => { if (!filling) { Take(); ShowProblems(); } };
            page.Controls.Add(right);
            page.Controls.Add(left);
            return page;
        }
        TabPage LessonsTab()
        {
            var page = new TabPage("Lessons");
            var left = new Panel { Dock = DockStyle.Left, Width = 280, Padding = new Padding(4) };
            var lb = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 64 };
            lb.Controls.Add(Btn("New lesson", () =>
            {
                Take();
                int n = 1; while (t.Lessons.Any(l => l.Id == "lesson-" + n)) n++;
                var l = new TalkLesson { Id = "lesson-" + n, Title = "New lesson", Pages = { "Write the first speech bubble here." } };
                t.Lessons.Add(l);
                // shown in the window that already lists lessons, before its last choice (Back), when there's room
                var w = t.Windows.Where(x => x.Choices.Any(c => c.Does.StartsWith("lesson:"))).OrderByDescending(x => x.Choices.Count(c => c.Does.StartsWith("lesson:"))).FirstOrDefault();
                if (w != null && w.Choices.Count < TalkSetup.MaxChoices)
                {
                    int at = w.Choices.FindLastIndex(c => c.Does.StartsWith("lesson:")) + 1;
                    w.Choices.Insert(at, new TalkChoice { Label = l.Title, Does = "lesson:" + l.Id });
                }
                FillLessons(); lessons.SelectedIndex = lessons.Items.Count - 1; FillWindows();
                if (w == null || w.Choices.All(c => c.Does != "lesson:" + l.Id)) MessageBox.Show(this, "Lesson added. Add a choice that opens it in one of the choice windows (that window is full or there is none for lessons).", Text);
            }));
            lb.Controls.Add(Btn("Delete lesson", () =>
            {
                Take(); var l = Lesson; if (l == null) return;
                if (MessageBox.Show(this, "Delete the lesson \"" + l.Title + "\" and the choices that open it?", Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                t.Lessons.Remove(l);
                foreach (var w in t.Windows) w.Choices.RemoveAll(c => c.Does == "lesson:" + l.Id);
                FillLessons(); FillWindows();
            }));
            left.Controls.Add(lessons);
            left.Controls.Add(new Label { Dock = DockStyle.Top, Height = 20, Text = "Lessons:" });
            left.Controls.Add(lb);
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6) };
            lessonPages.Dock = DockStyle.Fill;
            right.Controls.Add(lessonPages);
            right.Controls.Add(new Label { Dock = DockStyle.Top, Height = 38, Text = "What she says, one speech bubble at a time: up to 3 lines of 34 characters each. Leave an empty line between bubbles. After the last one the lesson list comes back." });
            right.Controls.Add(lessonTitle);
            right.Controls.Add(new Label { Dock = DockStyle.Top, Height = 20, Text = "Lesson name (only the editor shows it; the choice's words are what players see):" });
            lessons.SelectedIndexChanged += (s, e) => { if (!filling) ShowLesson(); };
            lessonTitle.Leave += (s, e) => { Take(); FillLessonNames(); ShowProblems(); };
            lessonPages.Leave += (s, e) => { Take(); ShowProblems(); };
            page.Controls.Add(right);
            page.Controls.Add(left);
            return page;
        }
        TabPage ListsTab()
        {
            var page = new TabPage("Before a list or counter");
            var flow = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6), AutoScroll = true };
            foreach (var key in t.Lists.Keys.Reverse().ToList())         // docked to the top: added last to first, shown first to last
            {
                var box = Box(5);
                box.Text = TalkSetup.Join(t.Lists[key]);
                box.Leave += (s, e) => { Take(); ShowProblems(); };
                listBoxes[key] = box;
                flow.Controls.Add(box);
                string name = TalkSetup.ListName(key);
                flow.Controls.Add(new Label { Dock = DockStyle.Top, Height = 22, Text = char.ToUpper(name[0]) + name.Substring(1) + ": what she says before it opens (empty: nothing)" });
            }
            if (t.Lists.Count == 0) flow.Controls.Add(new Label { Dock = DockStyle.Top, Height = 40, Text = "She opens no mission list or counter." });
            page.Controls.Add(flow);
            return page;
        }
        static Button Btn(string text, Action a) { var b = new Button { Text = text, AutoSize = true }; b.Click += (s, e) => a(); return b; }
        TalkWindow Window => (windows.SelectedItem as Item)?.Value as TalkWindow;
        TalkLesson Lesson => (lessons.SelectedItem as Item)?.Value as TalkLesson;
        TalkWindow shownWindow; TalkLesson shownLesson;
        sealed class Item { public object Value; public Func<string> Text; public override string ToString() => Text(); }
        void FillWindows()
        {
            filling = true;
            var keep = Window;
            windows.Items.Clear();
            foreach (var w in t.Windows) { var x = w; windows.Items.Add(new Item { Value = x, Text = () => x.Id + (x.Id == t.First ? " (first)" : "") + ": " + x.Question }); }
            first.Items.Clear();
            foreach (var w in t.Windows) first.Items.Add(w.Id);
            first.SelectedItem = t.First;
            var acts = t.Actions();
            back.DataSource = null; back.DisplayMember = "Text"; back.ValueMember = "Code";
            back.DataSource = acts.Select(a => new { a.Code, a.Text }).ToList();
            ((DataGridViewComboBoxColumn)choices.Columns["Does"]).DataSource = acts.Select(a => new { a.Code, a.Text }).ToList();
            var sel = windows.Items.Cast<Item>().FirstOrDefault(i => i.Value == keep) ?? windows.Items.Cast<Item>().FirstOrDefault();
            windows.SelectedItem = sel;
            filling = false;
            ShowWindow();
        }
        void FillWindowNames() { filling = true; for (int i = 0; i < windows.Items.Count; i++) windows.Items[i] = windows.Items[i]; filling = false; }
        void ShowWindow()
        {
            shownWindow = Window;
            filling = true;
            question.Text = shownWindow?.Question ?? "";
            question.Enabled = back.Enabled = choices.Enabled = shownWindow != null;
            if (shownWindow != null) back.SelectedValue = shownWindow.Back;
            filling = false;
            FillChoices();
        }
        void FillChoices()
        {
            filling = true;
            choices.Rows.Clear();
            if (shownWindow != null)
                foreach (var c in shownWindow.Choices) choices.Rows.Add(c.Label, c.Does);
            filling = false;
            ShowProblems();
        }
        void MoveChoice(int by)
        {
            Take(); var w = Window; int i = choices.CurrentRow?.Index ?? -1;
            if (w == null || i < 0 || i + by < 0 || i + by >= w.Choices.Count) return;
            var c = w.Choices[i]; w.Choices.RemoveAt(i); w.Choices.Insert(i + by, c);
            FillChoices(); choices.CurrentCell = choices.Rows[i + by].Cells[0];
        }
        void FillLessons()
        {
            filling = true;
            var keep = Lesson;
            lessons.Items.Clear();
            foreach (var l in t.Lessons) { var x = l; lessons.Items.Add(new Item { Value = x, Text = () => x.Title + "  (" + x.Id + ")" }); }
            lessons.SelectedItem = lessons.Items.Cast<Item>().FirstOrDefault(i => i.Value == keep) ?? lessons.Items.Cast<Item>().FirstOrDefault();
            filling = false;
            ShowLesson();
        }
        void FillLessonNames() { filling = true; for (int i = 0; i < lessons.Items.Count; i++) lessons.Items[i] = lessons.Items[i]; filling = false; FillWindows(); }
        void ShowLesson()
        {
            shownLesson = Lesson;
            lessonTitle.Text = shownLesson?.Title ?? "";
            lessonPages.Text = shownLesson == null ? "" : TalkSetup.Join(shownLesson.Pages);
            lessonTitle.Enabled = lessonPages.Enabled = shownLesson != null;
        }
        /// <summary>Takes what the boxes show into the setup.</summary>
        void Take()
        {
            if (filling) return;
            choices.EndEdit();
            t.Greeting = string.Join("\n", TalkSetup.Split(greeting.Text));
            if (shownWindow != null)
            {
                shownWindow.Question = question.Text.Trim();
                if (back.SelectedValue is string b) shownWindow.Back = b;
                for (int i = 0; i < choices.Rows.Count && i < shownWindow.Choices.Count; i++)
                {
                    shownWindow.Choices[i].Label = Convert.ToString(choices.Rows[i].Cells[0].Value ?? "").Trim();
                    shownWindow.Choices[i].Does = Convert.ToString(choices.Rows[i].Cells[1].Value ?? "leave");
                }
            }
            if (shownLesson != null) { shownLesson.Title = lessonTitle.Text.Trim(); shownLesson.Pages = TalkSetup.Split(lessonPages.Text); }
            foreach (var kv in listBoxes) t.Lists[kv.Key] = TalkSetup.Split(kv.Value.Text);
        }
        void ShowProblems()
        {
            var p = t.Problems(out bool blocking);
            problems.ForeColor = blocking ? Color.FromArgb(255, 115, 115) : Color.FromArgb(255, 200, 90);
            problems.Text = p.Count == 0 ? "" : (blocking ? "To fix: " : "Heads-up: ") + string.Join("   ", p.Take(4)) + (p.Count > 4 ? "   (and " + (p.Count - 4) + " more)" : "");
        }
    }
}
