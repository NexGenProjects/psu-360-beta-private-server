# . server.sh; up <port 52100-52196> <database base> [folder tag]; ... ; down      a practice server on a database copy, stopped by its own process id (added 2026-12-25)
. /e/psu-work/env.sh; H=/e/psu-work/psuteam/traps; HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -W); export PYTHONIOENCODING=utf-8 PYTHONDONTWRITEBYTECODE=1
up(){ O=$1; D=$PSU_RUN/traps-${3:-p$O}; rm -rf $D; mkdir -p $D $H/res
printf "max_players = 12\nmongo_uri = mongodb://localhost:49709\nmongo_db = $2\nmotd = test\ngame_dir = E:/PSU backups/clad6cr-scratch/game\napi_port = $O\npatch_port = $((O+1))\nlogin_port = $((O+2))\ngame_port = $((O+3))\n" > $D/server.ini
export MELTY_NET_DIR="$(cygpath -w $D)" PSU_API_PORT=$O PSU_LOGIN_PORT=$((O+2)) PSU_GAME_PORT=$((O+3)); unset PSU_MONGO PSU_TEST_MISSIONS; [ -n "$LAY" ] && export PSU_TEST_LAYOUT=$LAY
${EXE:-$H/bin/PSUPrivateServer.exe} --server > $D/stdout.txt 2>&1 & P=$!; for i in $(seq 1 600); do netstat -ano | grep -q ":$((O+3)) .*LISTEN" && break; sleep 1; done; sleep 1; }
down(){ I=$(ps -p $P | awk 'NR==2{print $4}'); [ -n "$I" ] && taskkill //F //PID $I >/dev/null 2>&1; grep -a "ERROR\|mission sets" $D/server.log | cut -c1-240 | head -5; sleep 1; cp $D/server.log $H/run/last-$O.log 2>/dev/null; rm -rf $D; }
