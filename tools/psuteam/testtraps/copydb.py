"""a throwaway copy of missions as dumped (live.json) on 49709. usage: copydb.py <PSUCopyPsutD...> [drop | names...]   (a name ending in * takes all that begin so; added 2026-12-25)"""
import sys,json,os,time; sys.path[:0]=['E:/psu-work/psuteam/repo/tools']
from mission_drops import Mongo
mg=Mongo('127.0.0.1',49709); DB=sys.argv[1]; assert DB.startswith('PSUCopyPsutD')
def drop():
    for d in mg.cmd('admin',{'listDatabases':1})['databases']:
        if d['name']==DB or d['name'].startswith(DB+'-'): mg.cmd(d['name'],{'dropDatabase':1})
drop()
if sys.argv[2:]==['drop']: sys.exit()
D=json.load(open('E:/PSU backups/psuteam-scratch/live.json',encoding='utf-8')); al=[m['_id'] for m in D['PSU-Missions']['Missions']]; W={n for a in sys.argv[2:] for n in(al if a=='all' else [x for x in al if x.startswith(a[:-1])] if a.endswith('*') else [a])}; assert W<=set(al),W-set(al); n=0
while True:
    try: os.mkdir('E:/psu-work/dbcopy.lock'); break
    except FileExistsError: time.sleep(3)
try:
    for k,cols in D.items():
        for c,rows in cols.items():
            if c=='Missions':
                rows=[r for r in rows if r['_id'] in W]
                for r in rows:
                    for q in r['ranks']: q.update(requiredLevel=1,enemyLevel=1,hpPercent=int(os.environ.get('HPP','1')))      # the bot's character is new
            elif not any(c==w or c.startswith(w+' - ') for w in W): continue
            if rows: mg.insert(DB+k[3:],c,rows); n+=len(rows)
finally: os.rmdir('E:/psu-work/dbcopy.lock')
print(DB,len(W),'missions,',n,'rows')
