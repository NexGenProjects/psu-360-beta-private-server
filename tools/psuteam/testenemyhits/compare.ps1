# compare.ps1 <hits.csv>: server/Data/EnemyHits.cs, compiled here by itself, against Sega's answers from sega.py; every difference is shown (added 2026-12-26)
param([string]$Csv)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$ours = [IO.File]::ReadAllText((Join-Path $here '..\..\..\server\Data\EnemyHits.cs'))
$test = @'
namespace PsuServer.Data { public static class Compare { public static string Run(string file) {
  var inv = System.Globalization.CultureInfo.InvariantCulture; int n = 0, bad = 0, hurt = 0, missed = 0, crit = 0, reacted = 0, healed = 0; var said = new System.Text.StringBuilder();
  foreach (var line in System.IO.File.ReadLines(file)) {
    var v = line.Split(','); System.Func<int, int> I = k => int.Parse(v[k], inv); System.Func<int, float> F = k => (float)double.Parse(v[k], inv); n++;
    uint flags = uint.Parse(v[0], inv); int rolls = I(21), next = 0; string odd = "";
    System.Func<int, int> roll = most => { if (next >= rolls) { odd = "a roll too many"; return 0; } if (I(22 + 2 * next) != most) odd = "another kind of roll"; return I(23 + 2 * next++); };
    int e = I(4), te = I(10); float a = System.Math.Min(100, I(5)) * 0.01f, b = System.Math.Min(100, I(11)) * 0.01f; float element = (e & te & 7) == 0 ? 1f : ((e ^ te) & 8) != 0 ? (float)((float)(b + a) + 1f) : (float)(1f - (float)(b + a));
    uint way = EnemyHits.Direction(F(14), F(15), F(16), F(17), (ushort)I(13));
    long damage = long.Parse(v[18], inv); uint status = uint.Parse(v[19], inv);
    bool technic = (flags & 0xC) == 0xC, heals = (flags & 0x400) != 0;
    if (heals) { healed++; damage = 0; way = 0; }      // Sega's gives a player health for a creature's healing technic that lands on them; ours leaves it at nothing, and says so
    if ((flags & 0x1200) != 0x1200) way = 0;
    var blow = EnemyHits.Strike(flags, I(1), I(2), I(3), element, technic ? I(7) : I(6), I(8), I(9), way, false, 100, roll);
    uint mine = (blow.Damage > 0 ? 1u : 0) | (blow.Missed ? 0x10u : 0) | (blow.Critical ? 0x400000u : 0) | way | (blow.Damage > 0 ? EnemyHits.Reaction(flags) : 0);
    uint theirs = status & ~0x20000u & (heals ? ~0x80000u : ~0u);
    bool same = blow.Damage == damage && mine == theirs && odd == "" && next == rolls && ((blow.Status != 0) == (blow.Damage > 0 && EnemyHits.Reaction(flags) != 0)) && (blow.Status == 0 || blow.Status == (mine & ~1u & ~0x400000u));
    if (blow.Damage > 0) hurt++; if (blow.Missed) missed++; if (blow.Critical) crit++; if (blow.Status != 0) reacted++;
    if (!same) { bad++; if (bad <= 12) said.AppendLine("line " + n + " flags " + flags.ToString("X") + ": Sega " + damage + " " + theirs.ToString("X") + ", ours " + blow.Damage + " " + mine.ToString("X") + " " + odd + " rolls " + next + "/" + rolls + " | " + line); } }
  said.AppendLine(n + " hits: " + hurt + " hurt, " + missed + " missed, " + crit + " critical, " + reacted + " with a reaction, " + healed + " healing ones left out; " + bad + " differences"); return said.ToString(); } } }
'@
Add-Type -TypeDefinition ($ours + "`n" + $test) -ErrorAction Stop
[PsuServer.Data.Compare]::Run($Csv)
