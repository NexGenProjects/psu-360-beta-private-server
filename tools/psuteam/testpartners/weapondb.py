import sys,json; sys.path.insert(0,'E:/psu-work/npcs/repo/tools')
from mission_drops import Mongo
mg=Mongo('127.0.0.1',49709); DB='PSUCopyPsutCards'; what=sys.argv[1]
def drop():
    for d in mg.cmd('admin',{'listDatabases':1})['databases']:
        if d['name'].startswith(DB): mg.cmd(d['name'],{'dropDatabase':1}); print('dropped',d['name'])
doc=lambda: next((d for d in mg.find(DB,'mags') if d.get('_id')=='partner cards'),None)
if what=='fill':
    drop(); r=json.load(open('E:/psu-work/lumia/scenes/work/card_rows.json',encoding='utf-8')); K=('The Mask 2 Story','Card Check')
    mg.insert(DB+'-Missions','Missions',[m for m in r['lists']['Missions'] if m['_id'] in K])
    for k,v in r['lists'].items():
        if k.rsplit(' - ',1)[0] in K and v: mg.insert(DB+'-Missions',k,v)
    for k in K:
        if r['boxes'].get(k): mg.insert(DB+'-Boxes',k,r['boxes'][k])
if what=='show': print('in the database:',{k:[(c['kind'],c['name']) for c in v] for k,v in (doc() or {}).get('players',{}).items()})
if what=='mag':
    p=doc()['players']; k=next(iter(p)); mg.cmd(DB,{'update':'mags','updates':[{'q':{'_id':'partner cards'},'u':{'$set':{'players.'+k:[{'name':'AAAA','kind':'mag','form':12,'race':2,'sex':1,'class':0,'comment':'Your partner machine'}]+list(p[k])}}}]}); print('the mag gave its card earlier')
if what=='take':
    p=doc()['players']; k=next(iter(p)); mg.cmd(DB,{'update':'mags','updates':[{'q':{'_id':'partner cards'},'u':{'$set':{'players.'+k:[c for c in p[k] if c['kind']!='story']}}}]}); print('the host took the story card away')
if what=='drop': drop()
