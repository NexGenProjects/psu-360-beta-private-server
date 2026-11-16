using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using PsuServer.Data;
using PsuServer.Generated;

namespace AccountManager
{
    /// <summary>
    /// The Player Account Manager (creator 2026-11-16: "delete there account completly to start anew ... a deadmans switch if the inventory gets corrupted
    /// for a person. It will just go off of the xbox live accounts name connected and ask which character to delete or just delete whole account profile";
    /// "This program is a server only program"). Lists the server's accounts by Xbox Live name; deletes one character or the whole account. While the
    /// server runs on this PC the deletion goes through it (psu/account-delete), so its memory agrees and a player in the game is refused; otherwise it is
    /// made here (AccountRemoval). Either way a backup is kept and copies on players' PCs made before it are ignored.
    /// </summary>
    public sealed class MainForm : Form
    {
        static string DataDir()
        {
            string melty = Environment.GetEnvironmentVariable("MELTY_NET_DIR");
            return !string.IsNullOrEmpty(melty) ? melty : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer");
        }

        readonly string dataDir = DataDir();
        string mongoHost = "localhost", mongoDb = "PSU", mongoCollection = "PSU";
        int mongoPort = 27017;
        bool mongoOff;

        readonly Label where = new Label { Dock = DockStyle.Top, Height = 40, Padding = new Padding(8, 6, 8, 0) };
        readonly ListView accounts = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
        readonly ListBox picks = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Segoe UI", 10f) };
        readonly Button delete = new Button { Text = "Delete…", Dock = DockStyle.Bottom, Height = 36, Enabled = false, BackColor = Color.FromArgb(200, 60, 50), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        readonly CheckBox showSims = new CheckBox { Text = "Show simulated players", AutoSize = true };
        readonly Button refresh = new Button { Text = "Refresh", AutoSize = true };
        readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8, 4, 8, 4) };
        List<AccountRemoval.Listed> all = new List<AccountRemoval.Listed>();

        sealed class Pick { public string Text; public int? Slot; public string Name; public override string ToString() => Text; }

        public MainForm()
        {
            Text = "PSU Player Account Manager";
            Width = 1020; Height = 580;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            ReadServerSettings();

            accounts.Columns.Add("Xbox Live name", 170);
            accounts.Columns.Add("Characters", 250);
            accounts.Columns.Add("Last played", 130);
            accounts.Columns.Add("Account number", 140);
            accounts.SelectedIndexChanged += (o, e) => ShowPicks();
            picks.SelectedIndexChanged += (o, e) => delete.Enabled = picks.SelectedItem is Pick;
            delete.Click += (o, e) => DeleteChosen();
            refresh.Click += (o, e) => Reload();
            showSims.CheckedChanged += (o, e) => Fill();

            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(4) };
            bar.Controls.Add(refresh);
            bar.Controls.Add(showSims);
            var left = new Panel { Dock = DockStyle.Fill };
            left.Controls.Add(accounts);
            left.Controls.Add(bar);
            var rightTitle = new Label { Text = "What to delete:", Dock = DockStyle.Top, Height = 26, Padding = new Padding(4, 6, 4, 0) };
            var right = new Panel { Dock = DockStyle.Right, Width = 290, Padding = new Padding(6, 0, 6, 6) };
            right.Controls.Add(picks);
            right.Controls.Add(rightTitle);
            right.Controls.Add(delete);
            Controls.Add(left);
            Controls.Add(right);
            Controls.Add(where);
            Controls.Add(status);
            Shown += (o, e) => Reload();
        }

        /// <summary>The server's MongoDB, as its server.ini (and this PC's dev.ini) says, like the server reads it.</summary>
        void ReadServerSettings()
        {
            foreach (var f in new[] { Path.Combine(dataDir, "server.ini"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSUPrivateServer", "dev.ini") })
            {
                if (!File.Exists(f)) continue;
                foreach (var raw in File.ReadAllLines(f))
                {
                    var line = raw.Trim().TrimStart('﻿');
                    if (line.StartsWith("#") || line.StartsWith(";") || !line.Contains("=")) continue;
                    string k = line.Substring(0, line.IndexOf('=')).Trim().ToLowerInvariant(), v = line.Substring(line.IndexOf('=') + 1).Trim();
                    if (k == "mongo_db" && v.Length > 0) mongoDb = v;
                    if (k == "mongo_collection" && v.Length > 0) mongoCollection = v;
                    if (k == "mongo_uri")
                    {
                        if (v.Length == 0) mongoOff = true;
                        else if (Uri.TryCreate(v, UriKind.Absolute, out var u)) { mongoHost = u.Host; mongoPort = u.Port > 0 ? u.Port : 27017; }
                    }
                }
            }
        }

        MongoLite Mongo()
        {
            if (mongoOff) return null;
            try { return new MongoLite(mongoHost, mongoPort, mongoDb, mongoCollection, 2000); }
            catch { return null; }
        }

        static bool ServerRunning()
        {
            try
            {
                using (var c = new TcpClient())
                {
                    var t = c.ConnectAsync("127.0.0.1", Systems.XeniaApiPort);
                    return t.Wait(500) && c.Connected;
                }
            }
            catch { return false; }
        }

        void Reload()
        {
            var mongo = Mongo();
            try
            {
                all = AccountRemoval.List(mongo, dataDir);
                where.Text = (mongo != null ? "Accounts from MongoDB " + mongoDb + " (" + mongoHost + ") and the server's files in " + dataDir : "Accounts from the server's files in " + dataDir + " (MongoDB isn't answering)")
                    + "\n" + (ServerRunning() ? "The server is running: deletions go through it, and a player who is in the game can't be deleted until they quit." : "The server isn't running: deletions are made straight in the database and files.");
            }
            catch (Exception e) { all = new List<AccountRemoval.Listed>(); where.Text = "Could not read the accounts: " + e.Message; }
            finally { (mongo as IDisposable)?.Dispose(); }
            Fill();
        }

        void Fill()
        {
            string was = accounts.SelectedItems.Count > 0 ? (string)accounts.SelectedItems[0].Tag : null;
            accounts.BeginUpdate();
            accounts.Items.Clear();
            foreach (var a in all.Where(x => showSims.Checked || !x.Sim))
            {
                string chars = a.Characters.Count == 0 ? "(none)" : string.Join(", ", a.Characters.OrderBy(c => c.Item1).Select(c => c.Item2 + " Lv" + c.Item3));
                var item = new ListViewItem(new[] { a.Name.Length > 0 ? a.Name : "(not seen yet)", chars, a.LastLogin == default(DateTime) ? "" : a.LastLogin.ToString("yyyy-MM-dd HH:mm"), a.Xuid }) { Tag = a.Xuid };
                if (a.Name.Length == 0) item.ForeColor = Color.DimGray;
                accounts.Items.Add(item);
                if (a.Xuid == was) item.Selected = true;
            }
            accounts.EndUpdate();
            int unnamed = all.Count(x => !x.Sim && x.Name.Length == 0);
            status.Text = all.Count(x => !x.Sim) + " player account(s)" + (all.Any(x => x.Sim) ? ", " + all.Count(x => x.Sim) + " simulated" : "") + "."
                + (unnamed > 0 ? " The server learns each Xbox Live name the next time that player joins; until then their characters' names tell them apart." : "");
            ShowPicks();
        }

        AccountRemoval.Listed Chosen() => accounts.SelectedItems.Count == 0 ? null : all.FirstOrDefault(a => a.Xuid == (string)accounts.SelectedItems[0].Tag);

        static string Who(AccountRemoval.Listed a) => a.Name.Length > 0 ? a.Name : "account " + a.Xuid;

        void ShowPicks()
        {
            picks.Items.Clear();
            delete.Enabled = false;
            var a = Chosen();
            if (a == null) return;
            picks.Items.Add(new Pick { Text = "The whole account (" + (a.Characters.Count == 1 ? "1 character" : a.Characters.Count + " characters") + ")", Slot = null });
            foreach (var c in a.Characters.OrderBy(c => c.Item1))
                picks.Items.Add(new Pick { Text = c.Item2 + "  (level " + c.Item3 + ", slot " + (c.Item1 + 1) + ")", Slot = c.Item1, Name = c.Item2 });
        }

        void DeleteChosen()
        {
            var a = Chosen();
            if (a == null || !(picks.SelectedItem is Pick p)) return;
            string question = p.Slot == null
                ? "Delete " + Who(a) + "'s whole account, every character with everything they carry?\n\nThe next time they join they start with no characters, as a new player."
                : "Delete " + p.Name + " from " + Who(a) + "?\n\nThat character and everything they carry are gone; the slot is free for a new character. Their other characters stay.";
            question += "\n\nA backup is kept in the server's " + Systems.DeletedFolder + "\\backups folder.";
            if (MessageBox.Show(this, question, "Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            string result;
            try
            {
                if (ServerRunning()) result = ThroughServer(a.Xuid, p.Slot);
                else
                {
                    var mongo = Mongo();
                    try { result = AccountRemoval.Remove(mongo, dataDir, a.Xuid, p.Slot, 0); }
                    finally { (mongo as IDisposable)?.Dispose(); }
                }
            }
            catch (Exception e) { result = "failed: " + e.Message; }

            if (result == "playing")
                MessageBox.Show(this, Who(a) + " is in the game right now. Ask them to quit the game, then delete again.", "Not now", MessageBoxButtons.OK, MessageBoxIcon.Information);
            else if (result.StartsWith("deleted"))
                status.Text = "Done: " + (p.Slot == null ? Who(a) + "'s whole account" : p.Name + " from " + Who(a)) + " deleted. Backup kept in " + Path.Combine(dataDir, Systems.DeletedFolder, "backups") + ".";
            else
                MessageBox.Show(this, "Nothing was deleted: " + result, "Delete", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Reload();
        }

        static string ThroughServer(string xuid, int? slot)
        {
            var json = new JavaScriptSerializer();
            var bytes = Encoding.UTF8.GetBytes(json.Serialize(new Dictionary<string, object> { { "xuid", xuid }, { "slot", slot.HasValue ? slot.Value : -1 } }));
            var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + Systems.XeniaApiPort + "/psu/account-delete");
            req.Method = "POST"; req.ContentType = "application/json"; req.ContentLength = bytes.Length; req.Timeout = 15000; req.ReadWriteTimeout = 15000;
            using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
            string body;
            using (var r = req.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream())) body = sr.ReadToEnd();
            var d = json.Deserialize<Dictionary<string, object>>(body);
            if (d == null || !d.TryGetValue("result", out var res)) return "the running server is an older version that can't delete accounts; close it (Game Launcher) and try again";
            return Convert.ToString(res);
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
