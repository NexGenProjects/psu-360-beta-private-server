# run.sh <tag> <port 52300-52396> <mode> <database base> <mission;mission> [rank]: a practice server on a database copy, setbot.py on it. LAY=<n>: every zone in that layout; EXE: the server
. /e/psu-work/env.sh; TAG=$1; O=$2; X=${EXE:-/e/psu-work/psuteam/sets/bin/PSUPrivateServer.exe}; D=/e/psu-work/psuteam/sets/run/$TAG; rm -rf $D; mkdir -p $D; G="E:/PSU backups/clad6cr-scratch/game"
printf "max_players = 12\nmongo_uri = mongodb://localhost:49709\nmongo_db = $4\nmotd = test\ngame_dir = $G\napi_port = $O\npatch_port = $((O+1))\nlogin_port = $((O+2))\ngame_port = $((O+3))\n" > $D/server.ini
export MELTY_NET_DIR="$(cygpath -w $D)" PSU_API_PORT=$O PSU_LOGIN_PORT=$((O+2)) PSU_GAME_PORT=$((O+3)) PYTHONIOENCODING=utf-8 PYTHONDONTWRITEBYTECODE=1; unset PSU_MONGO; [ -n "$LAY" ] && export PSU_TEST_LAYOUT=$LAY
$X --server > $D/stdout.txt 2>&1 & P=$!; for i in $(seq 1 240); do netstat -ano | grep -q ":$((O+3)) .*LISTEN" && break; sleep 1; done; sleep 1
timeout ${T:-400} python -B -X utf8 /e/psu-work/psuteam/sets/setbot.py $3 $4 "$5" ${6:-C} > $D/bot.txt 2>&1; I=$(ps -p $P | awk 'NR==2{print $4}'); [ -n "$I" ] && taskkill //F //PID $I >/dev/null 2>&1
echo "== $TAG: $(grep -c ^PASS $D/bot.txt) passed"; tail -${N:-6} $D/bot.txt | cut -c1-${W:-400}; grep -a "mission sets\|ERROR" $D/server.log | cut -c1-240 | head -5
