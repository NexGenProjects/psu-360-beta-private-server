"""Which of Sega's quests, zone and map every block of our enabled missions comes from, found by the places of its fights, boxes and starts (PSU team, added 2026-12-25). reads only.
Writes out/map.json {mission: {counter, category, source, score, blocks: {n: {map, sega: 'zone,map' or null, hit, of}}}}"""
import sys,os,json,gzip,collections,glob
sys.path.insert(0,'E:/psu-work/psuteam/repo/tools'); from mission_drops import Mongo
C='E:/PSU backups/psuteam-scratch/cache/'; W='E:/psu-work/psuteam/'; os.makedirs(W+'out',exist_ok=True)
def load(src): return json.loads(gzip.open(C+src+'.json.gz','rt',encoding='utf-8').read())
def index():
    p=C+'../index.json'
    if os.path.exists(p): return json.load(open(p))
    I={}
    for f in sorted(glob.glob(C+'*.json.gz')):
        s=os.path.basename(f)[:-8]; d=load(s); I[s]={'quest':d['quest'],'name':(d['texts'] or [''])[0],'blocks':{k:{'area':b['area'],'spots':sorted({(o['type'] if o['type'] not in(23,24,25) else 23,round(o['pos'][0]),round(o['pos'][2])) for r in b['layouts'].values() for o in r['objects'] if o['type'] in(12,23,24,25,26)})} for k,b in d['blocks'].items()}}
    json.dump(I,open(p,'w')); return I
def near(S,t,x,z): return any((t,round(x)+a,round(z)+b) in S for a in(-1,0,1) for b in(-1,0,1))
def main():
    I=index(); mg=Mongo('127.0.0.1',27017); db='PSU-Missions'; cols=set(mg.collections(db)); BC=set(mg.collections('PSU-Boxes')); out={}
    by=collections.defaultdict(list)
    for s,q in I.items():
        for k,b in q['blocks'].items():
            S={tuple(x) for x in b['spots']}
            for x in S: by[x].append((s,k))
            b['S']=S
    for m in sorted(mg.find(db,'Missions'),key=lambda m:m['_id']):
        n=m['_id']
        if not m.get('enabled') or n.endswith('(Infinity)'): continue
        B=sorted(mg.find(db,n+' - Blocks'),key=lambda b:b['block']); P={b['block']:[] for b in B}
        for b in B: P[b['block']].append((26,b['x'],b['z']))
        for g in mg.find(db,n+' - Enemies') if n+' - Enemies' in cols else []: P[g['block']].append((23,g['x'],g['z']))
        for x in mg.find('PSU-Boxes',n) if n in BC else []:
            if x.get('block') in P: P[x['block']].append((12,x['x'],x['z']))
        votes=collections.Counter(); per={}
        for b,ps in P.items():
            c=collections.Counter()
            for t,x,z in ps:
                for w in {w for a in(-1,0,1) for e in(-1,0,1) for w in by.get((t,round(x)+a,round(z)+e),())}: c[w]+=1
            per[b]=c
            for s in {w[0] for w in c}: votes[s]+=max(v for w,v in c.items() if w[0]==s)
        if not votes: out[n]={'counter':m['counter'],'category':m.get('category'),'source':None,'blocks':{b['block']:{'map':b['map'],'sega':None} for b in B}}; continue
        base=n.replace(' (PSU)','').replace(' (Free)','').replace(' (Packs)','').replace(' (Ultimate)','').replace(' (Network)','').replace(' (Online)','').replace(' Story','').rstrip(' 0123456789').lower()
        # most spots first, then the quest whose own name it bears, a dungeon rather than a demo, the lowest number (rank C)
        def key(s): return (-votes[s],0 if base in I[s]['name'].lower().replace('\n',' ') else 1,I[s]['quest'],s)
        s=min(votes,key=key); bl={}
        used=set()
        for b in B:
            c=[(v,w[1]) for w,v in per[b['block']].items() if w[0]==s]; num=b['map'][6:8]
            c.sort(key=lambda x:(-x[0],x[1] in used,0 if I[s]['blocks'][x[1]]['area']+'%04d'%int(x[1].split(',')[1])==b['map'][6:12] else 1,x[1])); k=c[0][1] if c else None; used.add(k)
            bl[b['block']]={'map':b['map'],'sega':k,'hit':c[0][0] if c else 0,'of':len(P[b['block']])}
        out[n]={'counter':m['counter'],'category':m.get('category') or '','source':s,'name':I[s]['name'],'score':[votes[s],sum(map(len,P.values()))],'blocks':bl}
    json.dump(out,open(W+'out/map.json','w',encoding='utf-8'),ensure_ascii=False,indent=0); print(len(out),'missions')
    full=[n for n,v in out.items() if v['source'] and v['score'][0]==v['score'][1]]; print('all spots found',len(full))
    for n,v in out.items():
        if n not in full: print(v['counter'],n,'|',v['source'],'|',v.get('name'),v.get('score'),[(b,x['sega'],x.get('hit'),x.get('of')) for b,x in v['blocks'].items() if x.get('hit')!=x.get('of')])
if __name__=='__main__': main()
