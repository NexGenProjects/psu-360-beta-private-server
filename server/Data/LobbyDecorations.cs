using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// Seasonal lobby decorations (added 2026-12-22). The beta draws one of 16 in a zone: 8216D464 reads byte +0xB of the zone's row in the
    /// quest file (the row 823E4348 finds by zone number, 0x40 bytes a row), sign-extends it and, unless it is -1, 82223C48 loads
    /// DATA/Object/xf_ob_&lt;name&gt;.nbl for index 0-15 (name table 82719BD8; above 15 it loads nothing). sheets/lobby_decorations.json picks one:
    /// a lobby's own row, else the "all" row; none (0xFF, the default), date (the calendar, by the host's date when the lobby's quest file is
    /// made: the lobby is made once, as the server starts) or a decoration name. Missions and Your Room always get none, and so does a
    /// decoration whose file the game's DATA lacks.
    /// </summary>
    public static class LobbyDecorations
    {
        public const byte None = 0xFF;
        public const string DevFile = "Decorations.json";

        /// <summary>The date the date pick goes by (the host's clock).</summary>
        public static Func<DateTime> Clock = () => DateTime.Now;

        /// <summary>Byte +0xB of a zone's row in its quest file: the decoration's index, or 0xFF for none.</summary>
        public static byte Of(Zones.Map map) => Of(map, Clock());

        public static byte Of(Zones.Map map, DateTime when)
        {
            var d = Pick(map, when);
            return d == null ? None : (byte)d.Index;
        }

        /// <summary>The decoration a lobby shows, or null: its own row, else "all"; date asks the calendar; a file the game lacks is none.</summary>
        public static Zones.Decoration Pick(Zones.Map map, DateTime when)
        {
            if (map == null || map.Kind != "lobby") return null;
            if (!Zones.DecorationPicks.TryGetValue(map.Id, out var pick) && !Zones.DecorationPicks.TryGetValue("all", out pick)) return null;
            if (pick == "date") pick = Zones.DecorationCalendar.FirstOrDefault(c => Holds(c, when))?.Decoration;
            var d = Zones.Decorations.FirstOrDefault(x => x.Name == pick);
            return d != null && InGame(d) ? d : null;
        }

        static bool Holds(Zones.DecorationDate c, DateTime when)
        {
            int day = when.Month * 100 + when.Day;
            return day >= c.FromMonth * 100 + c.FromDay && day <= c.ToMonth * 100 + c.ToDay;
        }

        /// <summary>Whether the game has a decoration's file: in_beta in the sheet, and in this PC's DATA when the server knows it.</summary>
        public static bool InGame(Zones.Decoration d) =>
            d.InBeta && d.Index >= 0 && d.Index <= 15 && (ImportedMissions.DataDir == null || File.Exists(Path.Combine(ImportedMissions.DataDir, d.File)));

        /// <summary>dev/Decorations.json: every decoration, whether the game has it, and the lobbies showing it now (written at each start).</summary>
        public static void WriteList(string devDir)
        {
            var json = new JavaScriptSerializer();
            var now = Clock();
            var lobbies = Zones.Maps.Where(m => m.Kind == "lobby").ToList();
            var rows = Zones.Decorations.Select(d => "  {\n" + string.Join(",\n", new List<KeyValuePair<string, object>> {
                new KeyValuePair<string, object>("index", d.Index), new KeyValuePair<string, object>("name", d.Name), new KeyValuePair<string, object>("file", d.File),
                new KeyValuePair<string, object>("inGame", InGame(d)), new KeyValuePair<string, object>("fromAoti", d.Aoti),
                new KeyValuePair<string, object>("showsIn", lobbies.Where(m => Pick(m, now) == d).Select(m => m.Name).ToList()) }
                .Select(f => "    " + json.Serialize(f.Key) + ": " + json.Serialize(f.Value))) + "\n  }").ToList();
            Directory.CreateDirectory(devDir);
            File.WriteAllText(Path.Combine(devDir, DevFile), "[\n" + string.Join(",\n", rows) + "\n]\n");
            Zones.DecorationPicks.TryGetValue("all", out var all);
            foreach (var p in Zones.DecorationPicks.Where(p => p.Value != "none" && p.Value != "date" && !Zones.Decorations.Any(d => d.Name == p.Value && InGame(d))))
                Log.Warn("decorations: " + p.Key + " asks for " + p.Value + ", which the game's DATA lacks: none is sent");
            Log.Info("decorations: " + Zones.Decorations.Count(InGame) + " of " + Zones.Decorations.Length + " in the game, all lobbies: " + (all ?? "none") + ", "
                + lobbies.Count(m => Pick(m, now) != null) + " lobbies decorated now (" + Path.Combine(devDir, DevFile) + ")");
        }
    }
}
