# yak.sh <server exe with Yak Maga> <server exe without it> : yakbot.py on the first, then the same characters on the second, then on the first again; one practice folder, gone at the end (added 2026-12-26)
. /e/psu-work/env.sh; HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -W); O=${3:-47290}; D=$PSU_RUN/eneyak$O; rm -rf $D; mkdir -p $D/rows; python -X utf8 $HERE/ailrows.py "$(cygpath -m $D)/rows/rows.json" players
printf "mongo_uri =\nmax_players = 12\ngame_dir = E:/PSU backups/clad6cr-scratch/game\napi_port = $O\npatch_port = $((O+1))\nlogin_port = $((O+2))\ngame_port = $((O+3))\n" > $D/server.ini
export MELTY_NET_DIR="$(cygpath -w $D)" PSU_API_PORT=$O PSU_LOGIN_PORT=$((O+2)) PSU_GAME_PORT=$((O+3)) PYTHONIOENCODING=utf-8 PYTHONDONTWRITEBYTECODE=1 PSU_TEST_MISSIONS="$(cygpath -m $D)/rows/rows.json"; unset PSU_MONGO
one(){ "$1" --server > $D/stdout.txt 2>&1 & P=$!; for i in $(seq 1 120); do netstat -ano | grep -q ":$((O+3)) .*LISTEN" && break; sleep 1; done; sleep 1
echo "== $2"; timeout 900 python -u -B -X utf8 $HERE/yakbot.py "$PSU_TESTER" 127.0.0.1 "$PSU_TEST_MISSIONS" $2 2>&1; grep -a "WARN\|xception" $D/server.log | grep -v "all items" | sort | uniq -c | cut -c1-240 | tail -5; I=$(ps -p $P | awk 'NR==2{print $4}'); [ -n "$I" ] && taskkill //F //PID $I >/dev/null 2>&1; sleep 2; }
one "$1" players; one "$2" old; one "$1" back; rm -rf $D
