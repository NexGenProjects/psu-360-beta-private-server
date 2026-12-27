using System;
using System.Collections.Generic;
using System.Linq;
using PsuServer.Generated;

namespace PsuServer.Data
{
    /// <summary>
    /// dev/Level Rules.json (added 2026-12-22): the character levels and class levels in use (sheets/levels.json level_rules: PSU AOTI's 200
    /// levels and 30 class levels, or the beta's 100 and 10; since 2026-12-26 100 more made on top of AOTI's), the XP each level takes and the mission points each class level takes, for the
    /// host to look up. A reference only, written at each start.
    /// </summary>
    public static class LevelRules
    {
        public static void Write(string devDir)
        {
            var exp = Zones.Levels[0].Select((row, i) => (object)new Dictionary<string, object> { { "level", i + 1 }, { "exp", row[0] } }).ToList();
            var classes = Zones.ClassLevels.GroupBy(r => r.Job).OrderBy(g => g.Key).Select(g => (object)new Dictionary<string, object> {
                { "job", g.Key }, { "class", g.Key < BagFile.JobNames.Length ? BagFile.JobNames[g.Key] : "job " + g.Key },
                { "points", g.OrderBy(r => r.Level).Select(r => r.Points).ToList() } }).ToList();
            var js = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            string how = "levelRules aoti: PSU AOTI's levels and 30 class levels; levels.json aoti_level_cap 300 adds levels 201-300, made to go on from Sega's, and 200 leaves them out; beta: the beta's 100 levels and 10 class levels. "
                + "exp: the total XP that reaches the level (the same for every race and sex). points: a class's total mission points that reach each class level, from class level 1. "
                + "A saved character past the cap keeps its level and XP and plays at the cap; mission points are never taken away. Set in sheets/levels.json level_rules, then "
                + "tools/aoti_levels.py write (the game's PlyLevelParamData.ynr), preflight, gen, build.";
            string text = "{\n  \"levelRules\": " + js.Serialize(Zones.LevelRules) + ",\n  \"howItWorks\": " + js.Serialize(how)
                + ",\n  \"levelCap\": " + Zones.LevelCap + ",\n  \"segaLevelCap\": " + Zones.SegaLevelCap + ",\n  \"classLevelCap\": " + Zones.ClassLevelCap
                + ",\n  \"otherSet\": " + js.Serialize(new Dictionary<string, object> {
                    { "rules", Zones.LevelRules == "aoti" ? "beta" : "aoti" },
                    { "levelCap", Zones.LevelRules == "aoti" ? Zones.BetaLevelCap : Zones.AotiLevelCap },
                    { "classLevelCap", Zones.LevelRules == "aoti" ? Zones.BetaClassLevelCap : Zones.AotiClassLevelCap } })
                + ",\n  \"levels\": [\n" + string.Join(",\n", exp.Select(r => "    " + js.Serialize(r))) + "\n  ],\n  \"classLevels\": [\n"
                + string.Join(",\n", classes.Select(r => "    " + js.Serialize(r))) + "\n  ]\n}\n";
            System.IO.Directory.CreateDirectory(devDir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(devDir, "Level Rules.json"), text);
        }
    }
}
