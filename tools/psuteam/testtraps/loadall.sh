# loadall.sh <whole|traps>: every mission of the dump with every plan of traps/all.pkl of that kind in it, read by the server without a database: a warning of the server's own safeguard is a fault of the planner (added 2026-12-25)
. $(dirname $0)/server.sh; K=$1; O=52190; D=$PSU_RUN/traps-load; rm -rf $D; mkdir -p $D/accounts; A="E:/PSU backups/psuteam-scratch/traps-after.json"
python -X utf8 - $K "$A" <<'P'
import sys,json,pickle; sys.path[:0]=['E:/psu-work/psuteam']; from live import L,BOX
R=pickle.load(open('E:/psu-work/psuteam/traps/all.pkl','rb')); n=0
for m,Q in R.items():
    P=Q[sys.argv[1]]
    if P['status'][:5]!='ready': continue
    n+=1; L[m+' - Set']=P['set']
    for c,i,old,new in P['changes']:
        l=BOX[c[4:]] if c.startswith('BOX ') else L[c]; r=next(x for x in l if x['_id']==i)
        if new is None: l.remove(r)
        else: r.update(new)
json.dump({'lists':L,'boxes':BOX},open(sys.argv[2],'w')); print(n,'missions with a list')
P
printf "mongo_uri =\nmotd = test\ngame_dir = E:/PSU backups/clad6cr-scratch/game\napi_port = $O\npatch_port = $((O+1))\nlogin_port = $((O+2))\ngame_port = $((O+3))\n" > $D/server.ini
PSU_MONGO= PSU_TEST_MISSIONS="$A" PSU_TEST_ACCOUNTS="$(cygpath -m $D/accounts)" MELTY_NET_DIR="$(cygpath -w $D)" PSU_API_PORT=$O PSU_LOGIN_PORT=$((O+2)) PSU_GAME_PORT=$((O+3)) $H/bin/PSUPrivateServer.exe --server > $D/stdout.txt 2>&1 & P=$!
for i in $(seq 1 300); do grep -aq "game server listening" $D/server.log 2>/dev/null && break; sleep 1; done; I=$(ps -p $P | awk 'NR==2{print $4}'); taskkill //F //PID $I >/dev/null 2>&1; echo "$K: loaded $(grep -ac 'imported missions: .* blocks,' $D/server.log)"; grep -a "mission sets" $D/server.log | cut -c14-240 | head -20; grep -a "WARN" $D/server.log | grep -av "mission sets\|(Infinity)" | cut -c14-200 | head -5; sleep 1; rm -rf $D "$A"
