"""Every enabled mission (without Infinity's and the "... Story" ones) beside Sega's own quest file: out/check.json (all findings) and CHECK.md (the table). reads only (PSU team, added 2026-12-25)"""
from segalib import *
ENEMY=json.load(open(B+'repo/sheets/enemies.json',encoding='utf-8'))['rows']; ROWOF={}; IDS={r['id']:r for r in ENEMY}
for r in ENEMY: ROWOF.setdefault(r['row'],[]).append(r['id'])
BOSS={r['place'] for r in json.load(open(B+'repo/sheets/bosses.json',encoding='utf-8'))['rows']}
slug=lambda n:re.sub('-+','-',''.join(c if c.isalnum() else '-' for c in n.lower())).strip('-')
P={1:'traps, turrets',2:'goggles spots',3:'enemies',4:'boxes',5:'keys, doors, fences, exit',6:'switches, dark, pads, machines',7:'map, music, words, ranks',8:'script, layouts'}
F=[]; HAVE=collections.defaultdict(set)      # HAVE: the points Sega's file has something for
def add(n,b,p,kind,what,count=1,weight='noticed',status='missing'): F.append({'mission':n,'block':b,'point':p,'kind':kind,'what':what,'count':count,'weight':weight,'status':status})
def kind_ids(row): return ROWOF.get(row,[])
def check(n):
    v=MAP[n]; s=v['source']; m=MISS[n]
    boxkeys=lambda:{(int(x['table']),int(x['boxType'])) for x in DROP.get(n+' - C',[]) if x.get('kind')=='box'}
    k=boxkeys(); lost=[x for x in BOX.get(n,[]) if x.get('dropTable')!=255 and (x.get('dropTable'),x.get('dropType')) not in k]
    if BOX.get(n): HAVE[n].add(4)
    if lost: add(n,0,4,'box drops nothing',"table/type "+', '.join('%s/%s'%x for x in sorted({(x['dropTable'],x['dropType']) for x in lost})),len(lost),status='differs')
    for b,bl in v['blocks'].items():
        for x in ours(n,int(b))['boxes']:
            have=ROWS.get(bl['map'])
            if have is not None and str(100+(x.get('model') or 0)) not in have:
                none=not any(100<=int(r)<200 for r in have); add(n,int(b),4,'box model not in map' if none else 'box shown with another look','model %s'%x.get('model'),1,'noticed' if none else 'small','differs')
    if not s or v['score'][0]<v['score'][1]*.9: return False
    d=load(s); rowsof=lambda b:ROWS.get(v['blocks'][str(b)]['map']) or {}
    for b,bl in v['blocks'].items():
        b=int(b); k=bl['sega']; o=ours(n,b); boss=slug(n)+'-%d'%b in BOSS
        if not k: add(n,b,7,'block not found in Sega\'s quest',bl['map'],1,'small','differs'); continue
        S=objs(s,k); G=groups(s,k); c=collections.Counter(x[0] for x in S); hv=rowsof(b)
        W=collections.defaultdict(set)      # which flags something in Sega's block waits for
        for t,cl,pos,rot,p,raw in S:
            for key in('waits','gone','kind2','kind3','opens'):
                for f in flags(t,p,key): W[f&0xFFF].add(t)
        for g in G.values():
            if g['wait'] is not None: W[g['wait']&0xFFF].add(24)
        # 1 traps
        for t,name in((43,'turret'),(44,'mine, rocket or other trap'),(39,'ground that hurts'),(70,"AOTI's own turret (70)"),(71,"AOTI's own trap (71)")):
            if not c[t]: continue
            HAVE[n].add(1); model=T[str(t)].get('model'); seen=[x for x in S if x[0]==t]
            ok=[x for x in seen if t in(70,71) or t==39 or str(model['base']+(struct.unpack_from('>H',x[4])[0] if model['wide'] else x[4][0])) in hv or t==44 and x[4][:2]==b'\0\0']
            add(n,b,1,name,'%d of %d have their model in the map'%(len(ok),c[t]) if t<70 else 'not in the beta',c[t],'noticed' if t<70 else 'small')
        # 2 goggles
        for t,name in((51,'goggles spot'),(54,'SEED core (photon eraser)'),(52,'SEED flower'),(55,'light for ice cores')):
            if not c[t]: continue
            HAVE[n].add(2); used=sum(any((f&0xFFF) in W for f in flags(t,x[4],'raises')) for x in S if x[0]==t); add(n,b,2,name,'%d of them raise a flag something waits for'%used,c[t])
        # 3 enemies
        L3=list(o['enemies'])
        if G: HAVE[n].add(3)
        for gn,g in sorted(G.items()):
            n0=sum(e['count'] for w in g['waves'] for e in w['enemies'])
            if not n0: continue
            e=next((e for e in L3 if near(g['pos'],e['x'],e['z'])),None)
            if e is None: add(n,b,3,'fight missing','%d enemies at (%d, %d)'%(n0,g['pos'][0],g['pos'][2])+(', a boss place' if boss else ''),1,'small' if boss else 'noticed'); continue
            L3.remove(e); w2=[w for w in g['waves'] if w['enemies']]
            if len(w2)>1 and not e.get('waveSequencing'): add(n,b,3,'waves come all at once','%s: Sega %d waves of %d'%(e['_id'],len(w2),n0),1,'noticed','differs')
            elif not e.get('sega'): add(n,b,3,"Sega's own start settings missing",e['_id'],1,'small')
            n1=sum(int(x['count']) for x in e['enemies'])
            if n1!=n0: add(n,b,3,'other number of enemies','%s: ours %d, Sega %d'%(e['_id'],n1,n0),1,'small','differs')
            sega=collections.Counter(); mine=collections.Counter(IDS.get(x['enemy'],{}).get('row') for x in e['enemies'])
            for w in w2:
                for x in w['enemies']: sega[x['row']]+=1
            bad=[r for r in sega if r not in mine]
            if bad: add(n,b,3,'played by another kind','%s: Sega row %s, ours %s'%(e['_id'],bad,sorted({x['enemy'] for x in e['enemies']})),1,'small','differs')
            if g['wait'] is not None and not e.get('waitsFlag'): add(n,b,3,'fight does not wait for its flag','%s waits for %d'%(e['_id'],g['wait']),1,'noticed')
            if g['clear'] is not None and g['clear']&0xFFF in W and (e.get('raisesFlag') or 0)!=g['clear']: add(n,b,3,"fight's end raises nothing",'%s should raise %d'%(e['_id'],g['clear']),1,'noticed')
        for e in L3: add(n,b,3,'fight Sega does not have here',e['_id'],1,'small','differs')
        # 4 boxes
        L4=list(o['boxes']); 
        for x in S:
            if x[0]!=12: continue
            HAVE[n].add(4); y=next((y for y in L4 if near(x[2],y['x'],y['z'])),None); p=x[4]
            if y is None: add(n,b,4,'box missing','(%d, %d)'%(x[2][0],x[2][2])); continue
            L4.remove(y); r=[f for f in flags(12,p,'raises') if f&0xFFF in W]; w=flags(12,p,'waits')
            if r and not y.get('raisesFlag'): add(n,b,4,'broken box raises nothing','%s should raise %s'%(y['_id'],r))
            if w and not y.get('waitsFlag'): add(n,b,4,'box there from the start','%s waits for %s'%(y['_id'],w),1,'noticed' if w!=[33] else 'small')
            if p[2]!=y.get('dropTable') or p[3]!=y.get('dropType'): add(n,b,4,'other drop table','%s: ours %s/%s, Sega %d/%d'%(y['_id'],y.get('dropTable'),y.get('dropType'),p[2],p[3]),1,'small','differs')
        # 5 keys, terminals, doors, fences, the way on
        for t,name,lst in((31,'key',o['keys']),(22,'terminal',[f for f in o['fences'] if f.get('terminal')])):
            miss=0
            for x in S:
                if x[0]!=t: continue
                HAVE[n].add(5); q=[(y['x'],y['z']) if t==31 else (y['terminal']['x'],y['terminal']['z']) for y in lst]
                miss+=not any(near(x[2],a,c_) for a,c_ in q)
            if miss: add(n,b,5,name+' missing','',miss)
        P17={struct.unpack_from('>H',x[4],4)[0]:x for x in S if x[0]==17}      # a wall runs from a post (+4 its number) to the one its +6 names
        wall=[(x,P17[t]) for x in S if x[0]==17 for t in[struct.unpack_from('>H',x[4],6)[0]] if t in P17 and P17[t] is not x]
        miss=[q for q in wall if not any(near(q[i][2],f['x'],f['z']) and near(q[1-i][2],f['x2'],f['z2']) for f in o['fences'] for i in(0,1))]
        if wall: HAVE[n].add(5)
        if miss: add(n,b,5,'laser fence missing','%d of %d'%(len(miss),len(wall)),len(miss))
        D=[x for x in S if x[0]==20]; ways=o['doors']; miss=lock=0
        if D: HAVE[n].add(5)
        for x in D:
            y=next((y for y in ways if y['kind']=='door' and near(x[2],y['x'],y['z'])),None); p=x[4]; shut=p[4]==1 or bool(flags(20,p,'waits')) or p[6]!=0xFF
            if y is None: miss+=1; lock+=shut
            elif shut and y.get('key') in(None,255) and not y.get('afterFight'): add(n,b,5,'locked door stands open','%s: %s'%(y['_id'],'never opens' if p[4]==1 else 'waits for %s'%flags(20,p,'waits')),1,'noticed','differs')
        if miss: add(n,b,5,'door missing','%d of %d, %d of them locked'%(miss,len(D),lock),miss)
        for x in S:
            if x[0]!=27: continue
            w=flags(27,x[4],'waits'); y=next((y for y in ways if y['kind'] in('next','end','back','start') and near(x[2],y['x'],y['z'])),None)
            if y is None: add(n,b,5,"Sega's way on or out not used",'(%d, %d) door %d'%(x[2][0],x[2][2],struct.unpack_from('>H',x[4])[0]),1,'small','differs'); continue
            if w and y['kind'] in('next','end') and not (y.get('afterFight') or y.get('afterFlags')): add(n,b,5,'way on open too early','%s waits for %s'%(y['_id'],w),1,'noticed','differs')
        # 6
        for t,name,w in((5,'floor switch','noticed'),(6,'dark, fog or sound area','noticed'),(9,'event spot','noticed'),(10,'invisible wall','noticed'),(53,'caption or place name','small'),(64,'radar mark','small'),(6e9,'','')):
            if t<100 and c[t]:
                HAVE[n].add(6); add(n,b,6,name,'',c[t],w)
        TH=[(y['kind'],y['x'],y['z']) for y in o['objects']]
        for t,name,kd in((50,'healing pad','heal'),(62,'photon charger','pp'),(49,'checkpoint','checkpoint'),(4,'scenery','scenery')):
            if not c[t]: continue
            HAVE[n].add(6); miss=sum(not any(k_==kd and near(x[2],a,c_) for k_,a,c_ in TH) for x in S if x[0]==t); have=c[t]-miss
            if miss: add(n,b,6,name+' missing','%d of %d'%(miss,c[t]),miss,'noticed' if t in(50,62) else 'small')
            if have and t in(50,49): add(n,b,6,name+' does nothing','the server answers neither',have,'noticed','differs')
        for x in S:
            if x[0]!=14: continue
            HAVE[n].add(6); y=next((y for y in ways if y['kind']=='warp' and near(x[2],y['x'],y['z'])),None)
            if y is None: add(n,b,6,'warp pad missing','(%d, %d)'%(x[2][0],x[2][2]))
            elif (flags(14,x[4],'waits') or flags(14,x[4],'kind2') or flags(14,x[4],'gone')) and not y.get('waitsFlag'): add(n,b,6,'warp pad works too early','%s waits for %s'%(y['_id'],flags(14,x[4],'waits')+flags(14,x[4],'kind2')),1,'noticed','differs')
        if c[48]: HAVE[n].add(6); add(n,b,6,'party teleporter','its place: a plain way on',c[48],'small','differs')
        # 7
        HAVE[n].add(7); code=load(s)['blocks'][k]['area']+'%04d'%int(k.split(',')[1])
        if bl['map'][6:12]!=code and bl['map'][8:10] not in('90','97'): add(n,b,7,'another map','ours %s, Sega %s'%(bl['map'][6:12],code),1,'noticed','differs')
        st=[x for x in L[n+' - Blocks'] if x['block']==b][0]
        if not any(o_['type']==26 and near(o_['pos'],st['x'],st['z'],3) for o_ in load(s)['blocks'][k]['layouts']['0']['objects']): add(n,b,7,'starts at another place','(%d, %d)'%(st['x'],st['z']),1,'small','differs')
    if s[:2]=='pc' and '(Ultimate)' not in n and m.get('ranks'):      # rank C's pack beside our rank C
        r=m['ranks'][0]; z=[x['enemy_level'] for x in d['zones'] if x['maps'] and x['area_code']!='bs']; 
        if d['reward'] and r.get('reward')!=d['reward']: add(n,0,7,'other reward','ours %s, Sega %s'%(r.get('reward'),d['reward']),1,'small','differs')
        if z and r.get('enemyLevel') not in z: add(n,0,7,'other enemy level','ours %s, Sega %s'%(r.get('enemyLevel'),z),1,'noticed','differs')
    clear=' '.join((d['result'] or [''])[0].split())
    if clear and m.get('clearText','')[:50]!=clear[:50]: add(n,0,7,'other clear text','ours "%s", Sega "%s"'%(m.get('clearText'),clear[:60]),1,'small','differs')
    if s[:2]=='pc' and (n+' - Layouts') not in L and any(len(z.get('set_weights') or [])>1 and sum(w>0 for w in z['set_weights'])>1 and len(next(iter([b_['layouts'] for k_,b_ in d['blocks'].items() if k_.startswith('%d,'%z['zone'])]),{}))>1 for z in d['zones']):
        diff=any(json.dumps(b_['layouts'][r]['enemies'],sort_keys=True)!=json.dumps(b_['layouts']['0']['enemies'],sort_keys=True) for b_ in d['blocks'].values() for r in b_['layouts'] if '0' in b_['layouts'])
        if diff: HAVE[n].add(8); add(n,0,8,'random layouts missing','',1)
    X=SCRIPT.get(n)
    if X:
        HAVE[n].add(8)
        for b,l in list(X.get('blocks',{}).items())+[('0',X.get('route') or [])]:
            for r in l:
                if r['what'] in('random','collect') : continue
                add(n,int(b),8,'script: '+r['what'],r['detail'][:300],1,r['weight'],'differs' if r['what']=='route' else 'missing')
    return True
if __name__=='__main__':
    done=[n for n in scope() if check(n)]
    json.dump({'findings':F,'have':{n:sorted(x) for n,x in HAVE.items()},'compared':done,'all':scope()},open(B+'out/check.json','w',encoding='utf-8'),ensure_ascii=False,indent=0)
    K=collections.defaultdict(lambda:[0,set(),0]); by=collections.defaultdict(list)
    for f in F: k=K[(f['point'],f['kind'],f['weight'])]; k[0]+=f['count']; k[1].add(f['mission']); by[(f['mission'],f['point'])].append(f)
    CN={r['counter']:' '.join((r.get('name') or '').split()) for r in json.load(open(B+'repo/sheets/counters.json',encoding='utf-8'))['rows']}; O=[]; w=O.append
    def cell(n,p):
        l=by[(n,p)]
        if n not in done and p!=4: return 'no original'
        if not l: return 'fine' if p in HAVE[n] else '-'
        st={f['status'] for f in l}; W={f['weight'] for f in l}; c=sum(f['count'] for f in l if f['weight']!='small') or sum(f['count'] for f in l)
        return ('STOPS ' if 'stops' in W else '' if 'noticed' in W else '(')+('missing' if 'missing' in st else 'differs')+' %d'%c+('' if W&{'stops','noticed'} else ')')
    by_c=collections.defaultdict(list)
    for n in scope(): by_c[MISS[n]['counter']].append(n)
    w('# Every mission at every counter beside Sega\'s own quest file (PSU team, 2026-12-25; made by check.py, all findings in out/check.json)\n')
    w('%d enabled missions (Infinity\'s 78 and the 20 "... Story" ones left out), %d with a Sega original, %d without (made by the server or taken from the PSP): %s.\n'%(len(scope()),len(done),len(scope())-len(done),', '.join(n for n in scope() if n not in done)))
    w('Read in Sega\'s files, nothing of it seen in the game. Cells: fine / - (not in Sega\'s file) / missing n / differs n (n = how many things a player can notice) / (small things only) / STOPS = the script or the order of the blocks can keep the mission from being what Sega made.\n')
    w('## Totals\n\n| point | what | weight | how many | in missions |\n|---|---|---|---|---|')
    for k in sorted(K,key=lambda k:(k[0],{'stops':0,'noticed':1,'small':2}[k[2]],-K[k][0])): w('| %d %s | %s | %s | %d | %d |'%(k[0],P[k[0]],k[1],k[2],K[k][0],len(K[k][1])))
    w('\n## Counters\n\n| counter | missions | fully fine | what most of them lack |\n|---|---|---|---|')
    for c in sorted(by_c):
        N=by_c[c]; g=collections.Counter(P[p] for n in N for p in P if any(f['weight']!='small' for f in by[(n,p)])); w('| %s %s | %d | %d | %s |'%(c,CN.get(c,''),len(N),sum(n in done and not any(f['weight']!='small' for p in P for f in by[(n,p)]) for n in N),', '.join('%s %d'%x for x in g.most_common())))
    for c in sorted(by_c):
        w('\n## Counter %s %s\n\n| mission | source | %s |\n|%s'%(c,CN.get(c,''),' | '.join('%d %s'%x for x in P.items()),'---|'*10))
        for n in by_c[c]: w('| %s | %s | %s |'%(n,MAP[n]['source'].replace('fullxf_qe_off_','360 ').replace('pc','PC ') if n in done else 'none',' | '.join(cell(n,p) for p in P)))
    open(B+'CHECK.md','w',encoding='utf-8').write('\n'.join(O)+'\n'); print(len(scope()),'missions',len(done),'compared;',len(F),'findings')
