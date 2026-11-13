using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace PsuServer.Launcher
{
    /// <summary>
    /// Asks at boot which server to join (empty = host one on this PC), then runs the game.
    /// Starts by itself after a short countdown, so Melty's one-click Play and its tests never wait on it.
    /// </summary>
    public sealed class LauncherForm : Form
    {
        readonly Settings settings;
        readonly TextBox address = new TextBox();
        readonly Button play = new Button();
        readonly Label countdownLabel = new Label();
        readonly TextBox log = new TextBox();
        readonly Label status = new Label();
        readonly Timer countdown = new Timer { Interval = 1000 };
        int secondsLeft = 8;
        ServerHost host;
        Process game;

        public LauncherForm(Settings s)
        {
            settings = s;
            Text = "PSU Private Server";
            ClientSize = new Size(560, 360);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);

            var title = new Label { Text = "Phantasy Star Universe — private server", Font = new Font("Segoe UI", 13f, FontStyle.Bold), AutoSize = true, Location = new Point(16, 12) };
            var prompt = new Label { Text = "Server to join (leave empty to host one on this PC for you and your friends):", AutoSize = true, Location = new Point(16, 48) };
            address.SetBounds(16, 72, 400, 26);
            play.SetBounds(428, 70, 116, 30);
            countdownLabel.SetBounds(16, 104, 528, 20);
            countdownLabel.ForeColor = Color.DimGray;
            status.SetBounds(16, 128, 528, 40);
            status.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            log.SetBounds(16, 172, 528, 172);
            log.Multiline = true;
            log.ReadOnly = true;
            log.ScrollBars = ScrollBars.Vertical;
            log.Font = new Font("Consolas", 8.5f);
            Controls.AddRange(new Control[] { title, prompt, address, play, countdownLabel, status, log });

            address.Text = !string.IsNullOrEmpty(Melty.Join) ? Melty.Join : settings.LastServer;
            UpdatePlayText();
            address.TextChanged += (o, e) => { StopCountdown(); UpdatePlayText(); };
            address.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Go(); } };
            play.Click += (o, e) => Go();
            countdown.Tick += (o, e) => { if (--secondsLeft <= 0) Go(); else ShowCountdown(); };
            Log.Line += line => { try { BeginInvoke((Action)(() => AppendLog(line))); } catch { } };
            Shown += (o, e) =>
            {
                if (Melty.TestMode) { Go(); return; }
                ShowCountdown();
                countdown.Start();
            };
            FormClosing += (o, e) => Shutdown();
        }

        void UpdatePlayText() { play.Text = string.IsNullOrWhiteSpace(address.Text) ? "Host && play" : "Join && play"; }
        void ShowCountdown() { countdownLabel.Text = "Starting in " + secondsLeft + " s… (type to change the server)"; }
        void StopCountdown() { countdown.Stop(); countdownLabel.Text = ""; }

        void AppendLog(string line)
        {
            if (log.TextLength > 60000) log.Text = log.Text.Substring(30000);
            log.AppendText(line + Environment.NewLine);
        }

        void Go()
        {
            StopCountdown();
            if (!play.Enabled) return;
            play.Enabled = false;
            address.ReadOnly = true;
            string join = address.Text.Trim();
            try
            {
                string server;
                if (join.Length == 0)
                {
                    host = new ServerHost(settings);
                    host.Start();
                    string shareable = NetUtil.BestHostAddress();
                    Melty.WriteLine("Melty join address: " + shareable);
                    status.Text = "Hosting. Friends join with: " + shareable;
                    server = "127.0.0.1";
                }
                else
                {
                    server = NetUtil.Resolve(join);
                    settings.SaveLastServer(join);
                    status.Text = "Joining " + join;
                    StartLocalPatchCheck();
                    WatchJoin(join, server);
                }
                string gameDir = settings.GameDir;
                XeniaRunner.CheckPatchInstalled(gameDir);
                game = XeniaRunner.Start(gameDir, server, settings);
                game.EnableRaisingEvents = true;
                game.Exited += (o, e) => { try { BeginInvoke((Action)Close); } catch { } };
                Melty.Pass("game-started");
                WindowState = FormWindowState.Minimized;   // the game's window is the one to look at
            }
            catch (Exception e)
            {
                Log.Warn(e.ToString());
                status.Text = "Could not start: " + e.Message;
                Melty.Fail("game-started", e.Message);
                play.Enabled = true;
                address.ReadOnly = false;
            }
        }

        /// <summary>A joiner asks the host's server whether it made it into the lobby, for Melty's join line.</summary>
        void WatchJoin(string join, string server)
        {
            const int everySeconds = 5, tries = 120, givesUpUnreachable = 6;
            new Thread(() =>
            {
                int unreachable = 0;
                for (int i = 0; i < tries; i++)
                {
                    Thread.Sleep(everySeconds * 1000);
                    try
                    {
                        using (var web = new WebClient())
                        {
                            unreachable = 0;
                            if (web.DownloadString("http://" + server + ":" + settings.ApiPort + "/psu/in-lobby").Contains("true"))
                            {
                                Melty.WriteLine("Melty joined: " + join);
                                return;
                            }
                        }
                    }
                    catch (WebException e)
                    {
                        Log.Info("host not answering: " + e.Message);
                        if (++unreachable >= givesUpUnreachable)
                        {
                            Melty.WriteLine("Melty join failed: could not reach " + join);
                            return;
                        }
                    }
                }
                Melty.WriteLine("Melty join failed: never reached the lobby of " + join);
            }) { IsBackground = true, Name = "join watch" }.Start();
        }

        Servers.PatchServer localPatch;

        /// <summary>The game's patch check always goes to this PC; a joiner answers it here (a host's server already does).</summary>
        void StartLocalPatchCheck()
        {
            try { localPatch = new Servers.PatchServer(settings.PatchPort, true); localPatch.Start(); }
            catch (Exception e) { Log.Info("patch check port already answered on this PC (" + e.Message + ")"); localPatch = null; }
        }

        void Shutdown()
        {
            host?.Stop();
            host = null;
            localPatch?.Stop();
            localPatch = null;
        }
    }
}
