# PSU 360 Beta Private Server

A private server for the Xbox 360 beta of Phantasy Star Universe, played through the Xenia emulator (Xenia PSU Private EMU), with the tools made for it. Published on Melty: https://melty.gg/m/psu-360-beta-private-server

This repository holds source code only. No game files: every tool reads the game from the player's own copy.

## What is here

| Folder | What it is |
| --- | --- |
| `server/` | The server (C#, .NET Framework 4.8): login, lobbies, shops, missions, combat, boxes, drops, MongoDB storage. `server/Generated/` is written from the sheets. |
| `sheets/` | The source of truth: one JSON sheet per game system (missions, zones, spawns, boxes, doors, enemies, items, shops, music, launcher settings...). |
| `tools/` | Python: `preflight.py` (checks every sheet before a build), `gen.py` (sheets to code), `package.sh` (build and zip a release), the practice players (`*bot.py`) and the reverse-engineering helpers. |
| `gamelauncher/` | Game Launcher.exe: start the server, play, or join an IP; display, graphics, sound, system and controller settings. `xinput/` is the controller remap module (C). |
| `missionimporter/` | Level Editor.exe (was Mission Importer.exe; File and Server menus): builds missions from the game's maps (sky view, doors, boxes, enemies, drops, rewards, music, counters) into MongoDB, and edits the server's own. |
| `mapviewer/` | Map Viewer.exe. |
| `musicviewer/` | Music Inspector.exe. |
| `texturedumper/` | Texture Dumper.exe: dumps the game's textures from your own copy into `dev/textures/` (fonts first: `sheets/texture_dump.json`). |
| `itemmanager/` | Item Manager.exe: every item of the game with its number, the photon arts, and the PSP's (Portable 2 Infinity) items from `DATA/DLC-PSP`. |
| `viewer/` | NPC Model Viewer.exe (also the archive reader the other tools share). |
| `flowchart/` | The project's flow chart (`Open Flow Chart.cmd`). |
| `MODLOG.md` | The version history: what changed in each version and what was learned. |

## Building

Needs the .NET SDK (for the .NET Framework 4.8 projects) and Python 3.

Needs Xbox 360 Demo Of Phantasy Star Universe To Work along with xenia_canary version Experimental@308d350ea on Oct 27 2026, Also now needs the PSP Demo and now needs the PSPI high res project files as well now too. 


Needs MongoDB to self host server. Failure to connect to mongodb and failure to use mongodb means databases will not work and missions will/may break along with inventorys. 


    python tools/preflight.py      # every sheet's rows checked
    python tools/gen.py            # writes server/Generated/*.g.cs and gamelauncher/Generated
    bash tools/package.sh 0.6.125  # builds everything and zips the release into dist/

The controller module builds with MSVC: `gamelauncher/xinput/build.cmd`.
