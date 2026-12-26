# loadall.sh: every mission of the dump with every plan of all.pkl in it, read by the server (no database): warnings of the server's own safeguard are faults of the planner
. /e/psu-work/env.sh; cd /e/psu-work/psuteam/sets; python -B -X utf8 - <<'P'
import sys,json,pickle; sys.path[:0]=['E:/psu-work/psuteam']; from live import L,BOX
R=pickle.load(open('all.pkl','rb')); n=0
for m,P in R.items():
    if P['status'][:5]!='ready': continue
    n+=1; L[m+' - Set']=P['set']
    for c,i,old,new in P['changes']:
        l=BOX[c[4:]] if c.startswith('BOX ') else L[c]; r=next(x for x in l if x['_id']==i)
        if new is None: l.remove(r)
        else: r.update(new)
json.dump({'lists':L,'boxes':BOX},open('E:/PSU backups/psuteam-scratch/sets/after.json','w')); print(n,'missions with a list')
P
O=52390; D=run/load; rm -rf $D; mkdir -p $D/accounts; printf "mongo_uri =\nmotd = test\ngame_dir = E:/PSU backups/clad6cr-scratch/game\napi_port = $O\npatch_port = $((O+1))\nlogin_port = $((O+2))\ngame_port = $((O+3))\n" > $D/server.ini
PSU_MONGO= PSU_TEST_MISSIONS="E:/PSU backups/psuteam-scratch/sets/after.json" PSU_TEST_ACCOUNTS="$(cygpath -m $PWD/$D/accounts)" MELTY_NET_DIR="$(cygpath -w $PWD/$D)" PSU_API_PORT=$O PSU_LOGIN_PORT=$((O+2)) PSU_GAME_PORT=$((O+3)) ./bin/PSUPrivateServer.exe --server > $D/stdout.txt 2>&1 & P=$!
for i in $(seq 1 200); do grep -aq "game server listening" $D/server.log 2>/dev/null && break; sleep 1; done; I=$(ps -p $P | awk 'NR==2{print $4}'); taskkill //F //PID $I >/dev/null 2>&1; echo "loaded $(grep -ac 'imported missions: .* blocks,' $D/server.log)"; grep -a "mission sets" $D/server.log | cut -c14-240 | head -20; grep -a "WARN" $D/server.log | grep -av "mission sets\|(Infinity)" | cut -c14-200 | head -5
