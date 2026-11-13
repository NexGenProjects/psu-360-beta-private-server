using System;
using System.Windows.Forms;

namespace GameLauncher
{
    static class Program
    {
        /// <summary>Game Launcher.exe in the game folder (creator 2026-11-12): start the server, the game with a server, or the game joining a server; the gear holds the settings. Client only.</summary>
        [STAThread]
        static int Main(string[] args)
        {
            // --apply <launcher.json>: write those settings into this folder's files and stop (used to check the launcher without the game)
            if (args.Length == 2 && args[0] == "--apply")
            {
                foreach (var n in Apply.All(Store.Load(args[1]), false)) Console.WriteLine(n);
                return 0;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }
    }
}
