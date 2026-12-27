"""The practice mission of hitbot.py on the test database: Card Check with one each of four creatures (added 2026-12-26). usage: hitdb.py fill <rows file to write, as filled> <creature> <creature> <creature> <creature> | drop"""
import sys,json; sys.path.insert(0,'E:/psu-work/npcs/repo/tools')
from mission_drops import Mongo
mg=Mongo('127.0.0.1',49709); DB='PSUCopyEneHits'
for d in mg.cmd('admin',{'listDatabases':1})['databases']:
    if d['name'].startswith(DB): mg.cmd(d['name'],{'dropDatabase':1})
if sys.argv[1]=='fill':
    r=json.load(open('E:/psu-work/lumia/scenes/work/card_rows.json',encoding='utf-8')); K='Card Check'; m=[x for x in r['lists']['Missions'] if x['_id']==K]
    for x in m:
        for k in (x.get('ranks') or {}).values() if isinstance(x.get('ranks'),dict) else x.get('ranks') or []: k['damagePercent']=500
    mg.insert(DB+'-Missions','Missions',m)
    for k,v in r['lists'].items():
        if k.rsplit(' - ',1)[0]!=K or not v: continue
        if k.endswith('Enemies'):
            first=sorted((x for x in v if x['block']==1),key=lambda x:x['_id'])[0]; first['enemies']=[{'enemy':e,'count':1,'level':5} for e in sys.argv[3:7]]; first['waves']=[{'enemies':first['enemies']}]; v=r['lists'][k]=[first]+[x for x in v if x['block']!=1]
        mg.insert(DB+'-Missions',k,v)
    json.dump(r,open(sys.argv[2],'w',encoding='utf-8'))
    if r['boxes'].get(K): mg.insert(DB+'-Boxes',K,r['boxes'][K])
