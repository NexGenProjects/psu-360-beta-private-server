"""a throwaway copy of the missions as dumped (live.json) on 49709. usage: copydb.py <PSUCopyPsutC...> [drop | names...]"""
import sys,json; sys.path.insert(0,'E:/psu-work/psuteam/repo-sets/tools')
from mission_drops import Mongo
mg=Mongo('127.0.0.1',49709); DB=sys.argv[1]; assert DB.startswith('PSUCopyPsutC')
for d in mg.cmd('admin',{'listDatabases':1})['databases']:
    if d['name']==DB or d['name'].startswith(DB+'-'): mg.cmd(d['name'],{'dropDatabase':1})
if sys.argv[2:]==['drop']: sys.exit()
D=json.load(open('E:/PSU backups/psuteam-scratch/live.json',encoding='utf-8')); W=set(sys.argv[2:]); n=0
for k,cols in D.items():
    for c,rows in cols.items():
        if c=='Missions':
            rows=[r for r in rows if r['_id'] in W]
            for r in rows:
                for q in r['ranks']: q.update(requiredLevel=1,enemyLevel=1,hpPercent=1)      # the bot's character is new
        elif not any(c==w or c.startswith(w+' - ') for w in W): continue
        if rows: mg.insert(DB+k[3:],c,rows); n+=len(rows)
print(DB,n,'rows')
