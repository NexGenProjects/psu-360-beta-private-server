"""The live missions, boxes and drops as they were dumped (live.json), as a throwaway database on 49709. usage: copydb.py <name PSUCopyPsutB...> [drop | names...]"""
import sys,json; sys.path.insert(0,'E:/psu-work/psuteam/repo-data/tools')
from mission_drops import Mongo
mg=Mongo('127.0.0.1',49709); DB=sys.argv[1]; assert DB.startswith('PSUCopyPsutB')
for d in mg.cmd('admin',{'listDatabases':1})['databases']:
    if d['name']==DB or d['name'].startswith(DB+'-'): mg.cmd(d['name'],{'dropDatabase':1})
if sys.argv[2:]==['drop']: sys.exit()
import threading,queue
D=json.load(open('E:/PSU backups/psuteam-scratch/live.json',encoding='utf-8')); W=set(sys.argv[2:]); Q=queue.Queue(); n=0
for k,cols in D.items():
    for c,rows in cols.items():
        if W and c=='Missions': rows=[r for r in rows if r['_id'] in W]
        elif W and not any(c==w or c.startswith(w+' - ') for w in W): continue
        if rows: Q.put((k,c,rows)); n+=len(rows)
def work():
    m=Mongo('127.0.0.1',49709); m.s.settimeout(900)
    while True:
        try: k,c,rows=Q.get_nowait()
        except queue.Empty: return
        [m.insert(DB+k[3:],c,rows[i:i+40]) for i in range(0,len(rows),40)]
T=[threading.Thread(target=work) for _ in range(12)]; [t.start() for t in T]; [t.join() for t in T]
print(DB,n,'rows',{k:len(mg.collections(DB+k[3:])) for k in D})
