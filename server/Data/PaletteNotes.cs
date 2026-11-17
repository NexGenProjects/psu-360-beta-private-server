using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PsuServer.Data
{
    /// <summary>
    /// The palette recorder's notes (sheets/palette_watch.json, 0.6.168): each player's Game Launcher reads its game's palette from memory and sends
    /// the lines here; they go to logs\palette-&lt;name&gt;.log beside server.log, each batch stamped with this PC's clock so it lines up with server.log.
    /// </summary>
    public static class PaletteNotes
    {
        static readonly object gate = new object();
        static readonly HashSet<string> started = new HashSet<string>();
        static readonly Dictionary<string, int> noted = new Dictionary<string, int>();

        public static bool Keep(string dataDir, string who, string body)
        {
            if (string.IsNullOrEmpty(body)) return false;
            string name = new string((who ?? "unknown").Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '.' ? c : '_').ToArray());
            string dir = Path.Combine(dataDir, "logs"), file = Path.Combine(dir, "palette-" + name + ".log");
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    bool first = started.Add(name);
                    if (first) { Log.KeepOld(file, 5); noted[name] = 0; }        // one file per player per server run, the last few kept
                    if (noted[name] > Generated.Systems.PwMostKb * 1024) return false;
                    string text = "== received " + DateTime.Now.ToString("HH:mm:ss.fff") + " from " + who + "\n" + body.Replace("\r", "") + (body.EndsWith("\n") ? "" : "\n");
                    File.AppendAllText(file, text, new UTF8Encoding(false));
                    noted[name] += text.Length;
                    if (first) Log.Info("palette recorder: notes from " + who + " go to logs\\palette-" + name + ".log");
                    return true;
                }
                catch (Exception e) { Log.Warn("palette notes from " + who + ": " + e.Message); return false; }
            }
        }
    }
}
