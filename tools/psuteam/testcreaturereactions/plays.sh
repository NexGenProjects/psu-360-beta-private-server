# plays.sh <server exe> <port> <story> ... : whole stories (every fight that keeps a way on shut, each wave, the way on as the last one falls: the story team's exitbot.py) with every blow sent as one that throws the creature back (added 2026-12-26)
. /e/psu-work/env.sh; X=$1; O=$2; shift 2; D=$PSU_RUN/eneplay$O; rm -rf $D; mkdir -p $D
printf "mongo_uri =\ngame_dir = E:/PSU backups/clad6cr-scratch/game\napi_port = $O\npatch_port = $((O+1))\nlogin_port = $((O+2))\ngame_port = $((O+3))\n" > $D/server.ini
export MELTY_NET_DIR="$(cygpath -w $D)" PSU_API_PORT=$O PSU_LOGIN_PORT=$((O+2)) PSU_GAME_PORT=$((O+3)) PYTHONIOENCODING=utf-8 PYTHONDONTWRITEBYTECODE=1 PSU_TEST_MISSIONS=E:/psu-work/lumia/scenes/work/story_rows.json; unset PSU_MONGO
python - "$(cygpath -m $D)/throws.py" <<'P'
import sys; t = open('E:/psu-work/lumia/scenes/tools/exitbot.py', encoding='utf-8').read(); i = t.index('_part=part')
open(sys.argv[1], 'w', encoding='utf-8').write(t[:i] + "packet_ = packet; THROWN = [0]\ndef packet(*a):\n    q = packet_(*a)\n    if a[0] == 0xE: q[0x54:0x56] = q[0x64:0x66] = b'\\1\\1'; q[0x74:0x78] = b'\\x40\\0\\0\\0'; THROWN[0] += 1\n    return q\nhit_ = hit; FLEW = [0, 0]\ndef hit(t):\n    r = hit_(t); FLEW[0] += bool(r & 1); FLEW[1] += bool(r & 0x200); return r\n" + t[i:] + "\nprint('blows that throw:', THROWN[0], 'hurt:', FLEW[0], 'thrown:', FLEW[1])\n")
P
"$X" --server > $D/stdout.txt 2>&1 & P=$!; for i in $(seq 1 120); do netstat -ano | grep -q ":$((O+3)) .*LISTEN" && break; sleep 1; done; sleep 1
for m in "$@"; do echo "== $m"; timeout 400 python -B -X utf8 $D/throws.py "$PSU_TESTER" "$PSU_TEST_MISSIONS" "$m" C 2>&1 | tail -5 | cut -c1-200; done
grep -a "xception\|ERROR" $D/server.log | cut -c1-200 | head -5
I=$(ps -p $P | awk 'NR==2{print $4}'); [ -n "$I" ] && taskkill //F //PID $I >/dev/null 2>&1; sleep 1; rm -rf $D
