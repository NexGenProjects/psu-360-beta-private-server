# run.sh <server exe>: what partners and mags are seen to hold, on a practice server with its own database, dropped at the end (added 2026-12-25)
. /e/psu-work/env.sh; HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -W); D=$PSU_RUN/partnerweapon; rm -rf $D; mkdir -p $D; O=52180
printf "mongo_uri = mongodb://localhost:49709\nmongo_db = PSUCopyPsutCards\ngame_dir = E:/PSU backups/clad6cr-scratch/game\napi_port = $O\npatch_port = $((O+1))\nlogin_port = $((O+2))\ngame_port = $((O+3))\n" > $D/server.ini
export MELTY_NET_DIR="$(cygpath -w $D)" PSU_API_PORT=$O PSU_LOGIN_PORT=$((O+2)) PSU_GAME_PORT=$((O+3)) PYTHONIOENCODING=utf-8 PYTHONDONTWRITEBYTECODE=1 PSU_BOT_XUID=feedfacecafecard; unset PSU_MONGO
db(){ python -X utf8 $HERE/weapondb.py "$@"; }
go(){ "$X" --server > $D/stdout.txt 2>&1 & P=$!; for i in $(seq 1 200); do netstat -ano | grep -q ":$((O+3)) .*LISTEN" && break; sleep 1; done; sleep 1; echo "-- $1"; timeout 100 python -B -X utf8 $HERE/weaponbot.py E:/psu-work/matthew.json E:/psu-work/lumia/scenes/work/card_rows.json "$2" C $1 2>&1 | grep -v "plays layout"; I=$(ps -p $P | awk 'NR==2{print $4}'); [ -n "$I" ] && taskkill //F //PID $I >/dev/null 2>&1; sleep 1; }
X=$1; db fill; go earn "The Mask 2 Story"; export PSU_BOT_BACK=1; go use "Card Check"; db mag; go mag "Card Check"; db drop; rm -rf $D
