# PSU 360 Beta Private Server: start from the graph

Keep this file short: it loads every session. The project's map is the Graphify knowledge graph in `graphify-out/` (creator's choice, 2026-11-10): use it to find where things are and what was learned, before Grep or reading files.

## Graphify: map and memory
The CLI is `~/.local/bin/graphify.exe` (installed with uv; run commands from the project root).
- **Find things:** `graphify explain "Storage.ClassStart()"` (one part and its links), `graphify query "<question>" --budget 800`, `graphify path "A" "B"`. Use exact names from the graph when you know them; broad questions match loosely, so keep budgets small. `graphify-out/GRAPH_REPORT.md` lists the hubs and the 82 named groups ("Combat Damage (frozen)", "Loot Tables", "Notes: Bag, Arts, Status" ...).
- **Before changing code:** `graphify affected "<part>"` shows what depends on it. Run it on anything near combat (see Do not touch).
- **After code changes:** `tools/package.sh` refreshes the code map at its end (`graphify update .`, free, no LLM). Run it by hand after code edits that skip a build.
- **Memory:** after a finding, save it: `graphify save-result --question "<what was asked>" --answer "<what is true, with file:line>" --nodes <ids> --outcome useful` (files go to `graphify-out/memory/`), and add one line to MODLOG.md as before (the version history).
- **Notes into the graph:** MODLOG.md, CLAUDE.md, the flowchart and memory notes are read by helper agents (`/graphify . --update`, which only re-reads changed notes, ~120k tokens for MODLOG). Do it at most once per session, at the end, when notes changed; code-only work never needs it.
- `.graphifyignore` keeps out `dist/`, the build output, `xenia-canary-fsr3-source/` (662 MB), clips and shots.
- No graph or a broken one: rebuild with `/graphify .` (code is free, the notes cost helper agents).

## Do not touch: enemy hits (creator's order, 2026-11-08)
Weapon hits on enemies and enemy hits on players are frozen at 0.6.61's behavior. Do not change hitboxes, lock-on, spawn markers, `sheets/damage_rules.json`, enemy stats (`enemies.json`, `enemy_levels.json`, creature levels in `missions.json`), fight wake/roam radii in `spawns.json`, `server/Data/Combat.cs`, or `Lobby.Attack` (the 0E00 handler), unless the creator asks for that exact change. Exception the creator asked for (0.6.88): Attack's healing line (item hits name weapon 0xFFFFFFFF); keep everything else identical. Also asked for (0.6.130): per-rank enemy health/damage/exp % (missions.json hp_percent, damage_percent, exp_percent; Combat.Stats.DamagePercent, enemies only); Also asked for (0.6.133): a weapon's grind attack (BagFile.GrindAtp) adds to the player's attack in BagFile.StatsOf. Also asked for (0.6.143): element in hits (Combat.ElementFactor as 823AB410, `sheets/elements.json`, enemies.json element / element_percent, BagFile.StatsOf's weapon element only when a hit names a weapon). Before any build, compare decompiled Combat.cs with `~/psu-work/dec06143` and Lobby.Attack with `~/psu-work/dec0661` (MODLOG "0.6.68-FX", "0.6.88").

## Do not touch: healing items (creator's order, 2026-11-11)
Monomate, Dimate, Trimate, Star Atomizer, Moon Atomizer X work (0.6.95): frozen. Do not change `sheets/consumables.json`, `Combat.Healed`, Attack's healing line, or the use branch of `Lobby.ItemAction` (s.Used / s.UsedAt), unless the creator asks. Compare them with `~/psu-work/dec0695` before any build.

## Do not touch: other contributors' code (creator's order, 2026-11-26)
The GitHub repo has other contributors. KurayamiAkari (commits as 暗闇 灯) owns the Map Viewer render work: `viewer/Model.cs` (XVR texture loading, Texture.HasAlpha/PunchBlack/IsEffect/Blend), `viewer/Render.cs` (blend modes, filters, wireframe, ZEarly/ZWrite, two-pass alpha, Stamp) and `mapviewer/MapViewer.cs` (render toolbar, resolution scale, dark theme). Since 2026-11-29 also her Level Editor work in `missionimporter/` (SkyView.cs door models and Rot Y gizmo, MapData.cs door model loading, MainForm.cs / MainForm.Lobby.cs QoL bar, XYZ locks and Rot Y readouts, Data.cs / LobbyData.cs `locked` fields, TalkEditor.cs dark theme; since 2026-12-04 MainForm.Aero.cs, the Aero ribbon theme). johnathanhawn (since 2026-11-29, PR #16): previous-field login (`Character.LastFieldMap`, `GameProtocolServer.LastField` and the 020B byte 49 choice, Lobby's LastFieldMap line) and remote weapon equips (`Lobby.SendRemoteBag`, `RemoteEquipReply`, `SendEquipped` and their calls in Enter and the 0105 echo, `BagFile.ShotKind`/`Hand`, packets.json `remote-bag` 0A04, game_patch.json `remote-equip-item-id` and `remote-equip-skip-empty-slot`). Do not edit their code; build it as it is. Before any other work each session: `git fetch`, then `git log --format='%h %an %s' HEAD..origin/main` and `gh issue list`; pull (`--ff-only`) before building or committing, read the commit bodies of anyone else's commits, note them in MODLOG and `graphify save-result`, and add any new contributor's files to this list. Never force-push. Issues the creator marks "Do not touch it" are theirs (they work on them with Claude).

## Workflow
- Code notes (`///`): say what the code does and "added YYYY-MM-DD"; never the word "creator" (asked 2026-12-09). Every code change also goes into the graph and notes (save-result, MODLOG line, `graphify update .`).
- `sheets/*.json`: the source of truth. Change the sheet first, then `tools/preflight.py` and `tools/gen.py` (writes `server/Generated/*.g.cs`).
- `tools/package.sh <version>`: preflight, generate, build (stops on errors), zip into `dist/`, refresh the graph. Bump the version in `server/Program.cs` first.
- Release: start_upload, `tools/put.py`, finish_upload, submit_release (recipe in `sheets/recipe.json`). Never start the game or test_release (creator, 2026-11-12): the creator runs it; read the logs after.
- Practice players: `bash ~/psu-work/scratch9/runbot1.sh tools/lootbot.py ~/psu-work/matthew.json` (also partybot, classbot, counterbot, bossbot...); MongoDB tests: `scratch9/mongorun.sh` (database PSUTest, drop it after). Check no game is open first.
- This PC's settings: `%LOCALAPPDATA%/PSUPrivateServer/dev.ini`. Logs: `server.log` there, earlier runs in its `logs/`. `tools/mongo_peek.py <db> <collection>` reads MongoDB (no mongosh).
- Creator's look-ups: MongoDB PSU-Classes (class starting items), PSU-Shops, PSU-Drops, PSU-Unused; every item and its id in the game folder's `dev/` (not in Mongo, the creator found that got in the way).
- Reverse engineering lives in `~/psu-work` (`dc/`, `xex/`, `nbl/`, `wiki/`); it is not in the graph, so Grep `dc/` before decompiling again.
- "Connect failed" in game: check nothing else listens on 127.0.0.1:36000 (`netstat -ano`).
- Status of fixes and open bugs: MODLOG "Status 2026-11-09" (also in the graph as a note).

Saving tokens: graph first, then Grep; never read MODLOG whole. Check logs with `tools/watch.py` and Grep before opening recordings (test_footage returns many images). Use mod_status rather than list_releases.
