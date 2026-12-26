# one.sh <old|new> <port> <bot> <mission>...: stories on a practice server of their own database copy
. /e/psu-work/env.sh; V=$1; O=$2; BOT=$3; shift 3; H=/e/psu-work/psuteam/storyfix; D=$H/run/$V-$O; rm -rf $D; mkdir -p $D $H/res; DB=PSUCopyPsutA$V$O
printf "mongo_uri = mongodb://localhost:49709\nmongo_db = $DB\ngame_dir = E:/psu-work/lumia/scenes/work/srvm/game\napi_port = $O\npatch_port = $((O+1))\nlogin_port = $((O+2))\ngame_port = $((O+3))\n" > $D/server.ini
export MELTY_NET_DIR="$(cygpath -w $D)" PSU_API_PORT=$O PSU_LOGIN_PORT=$((O+2)) PSU_GAME_PORT=$((O+3)) PYTHONIOENCODING=utf-8 PYTHONDONTWRITEBYTECODE=1; unset PSU_TEST_MISSIONS PSU_MONGO
python -X utf8 $H/storydb.py $DB >/dev/null; $H/bin$V/PSUPrivateServer.exe --server > $D/stdout.txt 2>&1 & P=$!; for i in $(seq 1 900); do netstat -ano | grep -q ":$((O+3)) .*LISTEN" && break; sleep 1; done; sleep 1
for m in "$@"; do F="$H/res/$BOT-$V-$m.txt"; timeout ${T:-150} python -B -X utf8 ${BD:-/e/psu-work/lumia/scenes/tools}/$BOT.py E:/psu-work/matthew.json E:/psu-work/psuteam/storyfix/rows.json "$m" C > "$F" 2>&1; echo "exit $?" >> "$F"; done
I=$(ps -p $P | awk 'NR==2{print $4}'); taskkill //F //PID $I >/dev/null 2>&1; sleep 1; python -X utf8 $H/storydb.py $DB drop
