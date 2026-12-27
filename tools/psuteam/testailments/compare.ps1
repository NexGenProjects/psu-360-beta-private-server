# compare.ps1 <steps.csv> : server/Data/Ailments.cs, compiled here by itself with sheets/ailments.json, against Sega's answers from sega.py (added 2026-12-26)
param([string]$Csv)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path; $root = Join-Path $here '..\..\..'
$sheet = [IO.File]::ReadAllText((Join-Path $root 'sheets\ailments.json')) | ConvertFrom-Json
$rows = ($sheet.rows | Where-Object { $_.id -notmatch ' (up|down)$' } | ForEach-Object { $_.kept_out_by + ':' + (($_.levels | ForEach-Object { $_ -join ' ' }) -join ';') }) -join '|'
$ups = ($sheet.rows | Where-Object { $_.id -match ' up$' } | ForEach-Object { ($_.levels | ForEach-Object { ($_ | ForEach-Object { $_.ToString([Globalization.CultureInfo]::InvariantCulture) }) -join ' ' }) -join ';' }) -join '|'
$downs = ($sheet.rows | Where-Object { $_.id -match ' down$' } | ForEach-Object { ($_.levels | ForEach-Object { ($_ | ForEach-Object { $_.ToString([Globalization.CultureInfo]::InvariantCulture) }) -join ' ' }) -join ';' }) -join '|'
$ours = [IO.File]::ReadAllText((Join-Path $root 'server\Data\Ailments.cs'))
$test = @'
namespace PsuServer.Data { public static class CompareAilments {
  static System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
  static Ailments.StatRow[][] StatsFrom(string s) { return System.Array.ConvertAll(s.Split('|'), r => System.Array.ConvertAll(r.Split(';'), l => { var v = l.Split(' '); return new Ailments.StatRow(int.Parse(v[0], Inv), float.Parse(v[1], Inv), int.Parse(v[2], Inv)); })); }
  public static string Run(string file, string rows, string ups, string downs) {
    var each = rows.Split('|'); var table = new Ailments.Table { Second = 60, Up = StatsFrom(ups), Down = StatsFrom(downs), KeptOutBy = System.Array.ConvertAll(each, r => System.Convert.ToUInt32(r.Split(':')[0], 16)),
      Rows = System.Array.ConvertAll(each, r => System.Array.ConvertAll(r.Split(':')[1].Split(';'), l => { var v = System.Array.ConvertAll(l.Split(' '), x => int.Parse(x, Inv)); return new Ailments.Row(v[0], v[1], v[2], v[3], v[4], v[5]); })) };
    Ailments.State s = null; int full = 0, n = 0, bad = 0, took = 0, ticks = 0, ends = 0, deaths = 0, line = 0; var said = new System.Text.StringBuilder(); bool lost = false;
    foreach (var text in System.IO.File.ReadLines(file)) { line++; var v = text.Split(',');
      if (v[0] == "new") { s = new Ailments.State(table, uint.Parse(v[1], Inv)); full = int.Parse(v[2], Inv); lost = false; continue; }
      if (lost) continue; n++; long now = long.Parse(v[1], Inv); uint a = (uint)long.Parse(v[2], Inv); int b = int.Parse(v[3], Inv); long want = long.Parse(v[7], Inv), got = 0; bool dead = v[8] == "1"; int count = int.Parse(v[14], Inv), next = 0; string odd = "";
      System.Func<int, int> roll = most => { if (next >= count) { odd = "a roll too many"; return 0; } if (int.Parse(v[15 + 2 * next], Inv) != most) odd = "another kind of roll"; return int.Parse(v[16 + 2 * next++], Inv); };
      bool died = false;
      switch (v[0]) {
        case "give": got = s.Give(a, b, int.Parse(v[4], Inv), int.Parse(v[5], Inv), v[6] == "1", now, roll) ? 1 : 0; died = (s.Word & Ailments.Death) != 0; if (died) { s.Take(0x187BF3FF); deaths++; } if (got == 1) took++; break;
        case "over": { got = s.Over(now); int back = System.Math.Max(0, s.Recovers(now, full)); if (got != 0) ends++; if (back != a) odd = "recovers " + back + " not " + a; break; }
        case "tick": got = s.Tick(now, (int)a, full); if (got >= 0) ticks++; break;
        case "struck": got = s.Struck() ? 1 : 0; break;
        case "take": got = s.Take(a) != 0 ? 1 : 0; break;
        case "raise": got = s.Raise(a, b, now) ? 1 : 0; break; }
      bool same = got == want && died == dead && s.Word == uint.Parse(v[9], Inv) && next == count && odd == ""; for (int i = 0; i < 4; i++) if (s.Times(i) != (float)double.Parse(v[10 + i], Inv)) { same = false; odd += " stat " + i + " " + s.Times(i); }
      if (!same) { bad++; lost = true; if (bad <= 10) said.AppendLine("line " + line + ": ours " + got + " word " + s.Word.ToString("X") + " (Sega " + uint.Parse(v[9], Inv).ToString("X") + ") " + odd + " rolls " + next + "/" + count + " | " + text); } }
    said.AppendLine(n + " steps: " + took + " ailments took, " + ticks + " ticks, " + ends + " ran out, " + deaths + " deaths; " + bad + " differences"); return said.ToString(); } } }
'@
Add-Type -TypeDefinition ($ours + "`n" + $test) -ErrorAction Stop
[PsuServer.Data.CompareAilments]::Run($Csv, $rows, $ups, $downs)
