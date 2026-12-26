"""The 20 story missions as dumped (live.json) in a throwaway copy on 49709, and the rows file the bots read. storydb.py <PSUCopyPsutA..> [drop]"""
import sys,json; sys.path[:0]=['E:/psu-work/psuteam','E:/psu-work/psuteam/repo/tools']
from mission_drops import Mongo
mg=Mongo('127.0.0.1',49709); DB=sys.argv[1]; assert DB.startswith('PSUCopyPsutA')
for d in mg.cmd('admin',{'listDatabases':1})['databases']:
    if d['name']==DB or d['name'].startswith(DB+'-'): mg.cmd(d['name'],{'dropDatabase':1})
if 'drop' in sys.argv: sys.exit()
D=json.load(open('E:/PSU backups/psuteam-scratch/live.json',encoding='utf-8')); M=[m for m in D['PSU-Missions']['Missions'] if m['_id'].endswith(' Story')]; N={m['_id'] for m in M}; n=0
own=lambda c:any(c==w or c.startswith(w+' - ') for w in N)
for k,cols in D.items():
    for c,r in cols.items():
        r=M if c=='Missions' else r if own(c) else None
        if r: mg.insert(DB+k[3:],c,r); n+=len(r)
json.dump({'lists':{'Missions':M,**{c:r for c,r in D['PSU-Missions'].items() if own(c)}},'boxes':{c:r for c,r in D['PSU-Boxes'].items() if c in N}},open('E:/psu-work/psuteam/storyfix/rows.json','w',encoding='utf-8'),ensure_ascii=False); print(DB,len(M),'stories',n,'rows')
