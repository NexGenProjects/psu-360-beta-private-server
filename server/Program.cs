using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using PsuServer.Launcher;

namespace PsuServer
{
    static class Program
    {
        /// <summary>
        /// No arguments: the launcher (asks which server, hosts or joins, starts the game).
        /// --server: run only the server (a dedicated host; close the window or press Ctrl+C to stop).
        /// </summary>
        [STAThread]
        static int Main(string[] args)
        {
            var settings = Settings.Load(args);
            Log.Open(Path.Combine(settings.DataDir, "server.log"));
            Log.Info("PSU Private Server 0.6.298, data in " + settings.DataDir + ", game folder " + settings.GameDir);
            Melty.Init(settings.DataDir);

            if (Array.IndexOf(args, "--reset-profiles") >= 0)
            {
                var storage = new Data.Storage(settings);
                int done = Data.ProfileReset.Run(storage);
                storage.Flush();
                return done >= 0 ? 0 : 1;
            }

            if (Array.IndexOf(args, "--server") >= 0)
            {
                var host = new ServerHost(settings);
                host.Start();
                Melty.WriteLine("Melty join address: " + NetUtil.BestHostAddress());
                var done = new ManualResetEvent(false);
                done.WaitOne();
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new LauncherForm(settings));
            return 0;
        }
    }
}
