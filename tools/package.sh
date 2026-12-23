#!/bin/bash
# Build the release zip: preflight -> generate -> build -> stage -> zip.  usage: tools/package.sh <version>
set -e -o pipefail
V="${1:?version}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
python -I tools/preflight.py
python -I tools/gen.py
(cd server && dotnet build -c Release 2>&1 | grep -E " error |Build succeeded")
cp server/bin/Release/net48/PSUPrivateServer.exe server/bin/Release/net48/PSUPrivateServer.exe.config dist/pkg/
# the NPC model viewer (creator 2026-11-11), installed into the game folder's dev folder beside NPCs.json
(cd viewer && dotnet build -c Release 2>&1 | grep -E " error |Build succeeded")
mkdir -p dist/pkg/dev && rm -f dist/pkg/dev/*.exe      # only this build's tools (a renamed one leaves no old copy)
cp "viewer/bin/Release/net48/NPC Model Viewer.exe" dist/pkg/dev/
# the Map Viewer (creator 2026-11-11), beside it
(cd mapviewer && dotnet build -c Release 2>&1 | grep -E " error |Build succeeded")
cp "mapviewer/bin/Release/net48/Map Viewer.exe" dist/pkg/dev/
# the Music Inspector (creator 2026-11-12), beside them: plays the game's music, jingles and sounds, with each track's number
(cd musicviewer && dotnet build -c Release 2>&1 | grep -E " error |Build succeeded")
cp "musicviewer/bin/Release/net48/Music Inspector.exe" dist/pkg/dev/
# the Texture Dumper (creator 2026-12-03), beside them: dumps the game's textures (fonts first, sheets/texture_dump.json) from the player's own
# files into dev/textures/<set>/; the empty textures folder ships with a note so it is there from the start
(cd texturedumper && dotnet build -c Release 2>&1 | grep -E " error |Build succeeded")
cp "texturedumper/bin/Release/net48/Texture Dumper.exe" dist/pkg/dev/
mkdir -p dist/pkg/dev/textures && cp texturedumper/textures_README.txt dist/pkg/dev/textures/README.txt
# the Item Manager (creator 2026-12-05), beside them: every item of the game with its number, the photon arts, and the PSP's items (DLC-PSP)
(cd itemmanager && dotnet build -c Release 2>&1 | grep -E " error |Build succeeded")
cp "itemmanager/bin/Release/net48/Item Manager.exe" dist/pkg/dev/
# the DNS service (creator 2026-12-04), in its own DNS folder: answers an Xbox 360's lookups (Xbox Live, Sega) with this PC's address (DNS/dns.ini)
(cd DNS && dotnet build -c Release 2>&1 | grep -E " error |Build succeeded")
mkdir -p dist/pkg/dev/DNS && cp DNS/bin/Release/net48/DNS.exe DNS/bin/Release/net48/DNS.exe.config DNS/dns.ini DNS/README.txt dist/pkg/dev/DNS/
# the Mission Importer (creator 2026-11-13), beside them: makes missions from the game's maps and saves them into MongoDB's <db>-Missions, which the server reads at start
(cd missionimporter && dotnet build -c Release 2>&1 | grep -E " error |Build succeeded")
cp "missionimporter/bin/Release/net48/Level Editor.exe" dist/pkg/dev/      # the Mission Importer, renamed (creator 2026-11-21)
# the Player Account Manager (creator 2026-11-16), for the server's own PC: deletes a character or a whole account (server/Data/AccountRemoval.cs)
(cd accountmanager && dotnet build -c Release 2>&1 | grep -E " error |Build succeeded")
cp "accountmanager/bin/Release/net48/Player Account Manager.exe" dist/pkg/dev/
# the Memory Profiler (added 2026-12-15): every game object live from the running emulator, its memory with changes lit, a reticle on the one picked
(cd memoryprofiler && dotnet build -c Release 2>&1 | grep -E " error |Build succeeded")
cp "memoryprofiler/bin/Release/net48/Memory Profiler.exe" dist/pkg/dev/
# the DLC Importer (creator 2026-11-14), beside them: imports another Phantasy Star game's files into their own folder under DATA (DLC-PSP for
# Phantasy Star Portable), in the 360's package form, never writing over the game's own files (sheets/dlc_import.json, built in)
(cd dlcimporter && dotnet build -c Release 2>&1 | grep -E " error |Build succeeded")
cp "dlcimporter/bin/Release/net48/DLC Importer.exe" dist/pkg/dev/
cp "dlcimporter/Import PSU Full Game Maps.bat" dist/pkg/dev/      # one click: the 360 full game's maps (added 2026-12-21)
# the Game Launcher (creator 2026-11-12), installed into the game folder itself: start server / play / join, and the gear's settings.
# Client only: it starts the server exe as it is and writes only the player's own emulator, console and patch files.
(cd gamelauncher && dotnet build -c Release 2>&1 | grep -E " error |Build succeeded")
cmd //c "$(cygpath -w "$ROOT/gamelauncher/xinput/build.cmd")" 2>&1 | grep -iE "error|warning" || true
mkdir -p dist/pkg/gamelauncher
cp "gamelauncher/bin/Release/net48/Game Launcher.exe" "gamelauncher/bin/Release/net48/Game Launcher.exe.config" gamelauncher/xinput/out/xinput1_4.dll dist/pkg/gamelauncher/
ZIP="dist/psu-360-beta-private-server-$V.zip"
rm -f "$ZIP"
python -I -c "
import os, sys, zipfile
src, out = 'dist/pkg', sys.argv[1]
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    for d, _, fs in os.walk(src):
        for f in sorted(fs):
            full = os.path.join(d, f)
            z.write(full, os.path.relpath(full, src).replace(os.sep, '/'))
" "$ZIP"
unzip -l "$ZIP"
stat -c "%s" "$ZIP"
sha256sum "$ZIP"
# keep the project map current (code only, no LLM); never fails the build
G="$HOME/.local/bin/graphify.exe"; [ -x "$G" ] && ("$G" update . >/dev/null 2>&1 && echo "graph refreshed" || echo "graph refresh skipped") || true
# the Game Launcher's update folder (sheets/launcher_update.json): signed with this PC's update key when it has one; upload dist/update/<version>/
[ -f "$LOCALAPPDATA/PSUPrivateServer/update-signing-key.json" ] && python -I tools/update_sign.py build "$ZIP" || echo "no update key on this PC: update folder not built"
