# orderrun.sh <tag> <solo|duo> <database base> <mission;mission> [rank|max]: a practice server on a database copy (a free group of four ports from 52200 to 52299 of its own), orderbot.py on it. EXE: the server
# every run has a new folder, psuteam/order/run/<tag>-<time>; nothing is deleted
. /e/psu-work/env.sh; TAG=$1; X=${EXE:-/e/psu-work/psuteam/order/bin/PSUPrivateServer.exe}; W=/e/psu-work/psuteam/order/run; D=$W/$TAG-$(date +%H%M%S); mkdir -p $D $W/ports; G="E:/PSU backups/clad6cr-scratch/game"; HERE=$(cd "$(dirname "$0")" && pwd); O=52200
until ! netstat -ano | grep -qE "[:.]($O|$((O+1))|$((O+2))|$((O+3))) " && mkdir $W/ports/$O 2>/dev/null; do O=$((O+4)); [ $O -gt 52296 ] && { O=52200; sleep 3; }; done; trap "rmdir $W/ports/$O" EXIT
printf "max_players = 12\nmongo_uri = mongodb://localhost:49709\nmongo_db = $3\nmotd = test\ngame_dir = $G\napi_port = $O\npatch_port = $((O+1))\nlogin_port = $((O+2))\ngame_port = $((O+3))\n" > $D/server.ini
export MELTY_NET_DIR="$(cygpath -w $D)" PSU_API_PORT=$O PSU_LOGIN_PORT=$((O+2)) PSU_GAME_PORT=$((O+3)) PYTHONIOENCODING=utf-8 PYTHONDONTWRITEBYTECODE=1; unset PSU_MONGO; [ -n "$LAY" ] && export PSU_TEST_LAYOUT=$LAY
$X --server > $D/stdout.txt 2>&1 & P=$!; for i in $(seq 1 240); do netstat -ano | grep -q ":$((O+3)) .*LISTEN" && break; kill -0 $P 2>/dev/null || { echo "$TAG: the server stopped"; exit 1; }; sleep 1; done; sleep 1
timeout ${T:-560} python -B -X utf8 "$HERE/orderbot.py" $2 $3 "$4" ${5:-C} > $D/bot.txt 2>&1; I=$(ps -p $P | awk 'NR==2{print $4}'); [ -n "$I" ] && taskkill //F //PID $I >/dev/null 2>&1
echo "== $TAG: $(grep -c ^PASS $D/bot.txt) passed ($D)"; grep -a "^PASS\|FAIL\|Error\|Traceback" $D/bot.txt | cut -c1-${W2:-420}; grep -a "mission sets\|ERROR\|left out" $D/server.log | cut -c1-240 | head -5
