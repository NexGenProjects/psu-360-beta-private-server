# boxes.sh <tag> <port> <database base> <rank> <mission;...>: a practice server on a throwaway database copy, boxdropbot through the missions
. /e/psu-work/env.sh; TAG=$1; O=$2; DB=$3; RANK=$4; M=$5; X=/e/psu-work/psuteam/repo-data/server/bin/Release/net48/PSUPrivateServer.exe; D=/e/psu-work/psuteam/data/srv/$TAG; rm -rf $D; mkdir -p $D
case $DB in PSUCopyPsutB*) ;; *) exit 1;; esac
printf "max_players = 12\nmongo_uri = mongodb://localhost:49709\nmongo_db = $DB\nmotd = test\ngame_dir = E:/PSU backups/clad6cr-scratch/game\napi_port = $O\npatch_port = $((O+1))\nlogin_port = $((O+2))\ngame_port = $((O+3))\n" > $D/server.ini
export MELTY_NET_DIR="$(cygpath -w $D)" PSU_API_PORT=$O PSU_LOGIN_PORT=$((O+2)) PSU_GAME_PORT=$((O+3)) PYTHONIOENCODING=utf-8 PYTHONDONTWRITEBYTECODE=1
$X --server > $D/stdout.txt 2>&1 & P=$!; for i in $(seq 1 ${WAIT:-600}); do netstat -ano | grep -q ":$((O+3)) .*LISTEN" && break; sleep 1; done; sleep 1
for R in $RANK; do timeout ${T:-900} python -B -X utf8 boxdropbot.py E:/psu-work/matthew.json $DB "$M" $R >> $D/bot.txt 2>&1; done
I=$(ps -p $P | awk 'NR==2{print $4}'); [ -n "$I" ] && taskkill //F //PID $I >/dev/null 2>&1; grep -v "^block" $D/bot.txt | cut -c1-330; grep -a "WARN\|ERR" $D/server.log | cut -c1-200 | tail -12
