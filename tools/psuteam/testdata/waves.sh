# waves.sh <tag> <port> <layout or -> <mission;mission...>: a practice server without a database on after.json, wavebot through the missions
. /e/psu-work/env.sh; TAG=$1; O=$2; LAY=$3; M=$4; X=/e/psu-work/psuteam/repo-data/server/bin/Release/net48/PSUPrivateServer.exe; D=/e/psu-work/psuteam/data/srv/$TAG; rm -rf $D; mkdir -p $D/accounts
F=${FILE:-E:/PSU backups/psuteam-scratch/data/after.json}; G=${GAME:-E:/PSU backups/clad6cr-scratch/game}
printf "max_players = 12\nmongo_uri =\nmotd = test\ngame_dir = $G\napi_port = $O\npatch_port = $((O+1))\nlogin_port = $((O+2))\ngame_port = $((O+3))\n" > $D/server.ini
unset PSU_MONGO; export PSU_TEST_MISSIONS="$F" PSU_TEST_ACCOUNTS="$(cygpath -m $D/accounts)" MELTY_NET_DIR="$(cygpath -w $D)" PSU_API_PORT=$O PSU_LOGIN_PORT=$((O+2)) PSU_GAME_PORT=$((O+3)) PYTHONIOENCODING=utf-8 PYTHONDONTWRITEBYTECODE=1; [ $LAY != - ] && export PSU_TEST_LAYOUT=$LAY
$X --server > $D/stdout.txt 2>&1 & P=$!; for i in $(seq 1 100); do netstat -ano | grep -q ":$((O+3)) .*LISTEN" && break; sleep 1; done; sleep 1
[ -n "$M" ] && timeout ${T:-110} python -B -X utf8 /e/psu-work/psuteam/data/wavebot.py E:/psu-work/matthew.json "$F" "$M" ${RANK:-C} > $D/bot.txt 2>&1
I=$(ps -p $P | awk 'NR==2{print $4}'); [ -n "$I" ] && taskkill //F //PID $I >/dev/null 2>&1; echo "== $TAG: $(grep -c ^PASS $D/bot.txt 2>/dev/null) passed"; grep -v "^PASS\|^block\|^  \|^out" $D/bot.txt | cut -c1-300 | tail -${N:-10}
