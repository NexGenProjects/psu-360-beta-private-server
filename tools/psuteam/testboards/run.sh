# run.sh <old server exe> <new server exe> [first port]: boardsbot.py, first on a server whose imported boards ask for their first material only, then on one with AOTI's four, on the same accounts (added 2026-12-26)
# DB=PSUCopy...: with that database on the test server (mongo.sh start), dropped before and after; without: json files
. /e/psu-work/env.sh; HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -W); O=${3:-47280}; D=$PSU_RUN/boards$O; rm -rf $D; mkdir -p $D/game/dev; cp "${ITEMS:-E:/Emulators/Xbox 360/Xenia PSU Private EMU/dev/Imported Items.json}" $D/game/dev/; python -X utf8 $HERE/../testunused/rows.py "$(cygpath -m $D)/rows.json"
printf "mongo_uri = ${DB:+mongodb://127.0.0.1:49709}\n${DB:+mongo_db = $DB\n}max_players = 12\ngame_dir = $(cygpath -m $D)/game\napi_port = $O\npatch_port = $((O+1))\nlogin_port = $((O+2))\ngame_port = $((O+3))\n" > $D/server.ini
export MELTY_NET_DIR="$(cygpath -w $D)" PSU_TEST_ACCOUNTS="$(cygpath -m $D)/accounts" PSU_API_PORT=$O PSU_LOGIN_PORT=$((O+2)) PSU_GAME_PORT=$((O+3)) PYTHONIOENCODING=utf-8 PYTHONDONTWRITEBYTECODE=1 PSU_TEST_MISSIONS="$(cygpath -m $D)/rows.json" BOARDS_DB=$DB BOARDS_KEEP="$(cygpath -m $D)/kept.json"; unset PSU_MONGO
dropdb(){ [ -n "$DB" ] && python -X utf8 - "$DB" "$HERE/../.." <<'P'
import sys; db = sys.argv[1]; sys.path.insert(0, sys.argv[2]); assert db.startswith('PSUCopy'); import mission_drops as D
m = D.Mongo('127.0.0.1', 49709); L = [x['name'] for x in m.cmd('admin', {'listDatabases': 1, 'nameOnly': True})['databases'] if x['name'] == db or x['name'].startswith(db + '-')]; [m.cmd(x, {'dropDatabase': 1}) for x in L]; print('dropped', L)
P
}; dropdb
phase(){ "$1" --server > $D/stdout.txt 2>&1 & P=$!; for i in $(seq 1 120); do netstat -ano | grep -q ":$((O+3)) .*LISTEN" && break; sleep 1; done; sleep 1
  timeout ${T:-600} python -u -B -X utf8 $HERE/boardsbot.py "$PSU_TESTER" 127.0.0.1 "$PSU_TEST_MISSIONS" $2 2>&1; sleep 4; [ -n "$KEEP" ] && cp $D/server.log "$KEEP.$2"
  grep -a "WARN\|xception" $D/server.log | sort | uniq -c | cut -c1-260 | tail -6; I=$(ps -p $P | awk 'NR==2{print $4}'); [ -n "$I" ] && taskkill //F //PID $I >/dev/null 2>&1; sleep 2; }
echo "== the old server"; phase "$1" before; echo "== the new server"; phase "$2" after; [ -n "$BACK" ] && { echo "== the old server again"; phase "$1" back; }
rm -rf $D; dropdb
