"""Puts the blocks of 22 missions into the order Sega's quests have, with Sega's doors and starts between them, and adds the fight and boss places they lack (PSU team, added 2026-12-25).
usage: block_order.py check | go [mission ...] [--base PSU]     block_order.py undo <file>     (Mongo: PSU_MONGO or --mongo mongodb://host:port, else 127.0.0.1:27017)
What goes where: block_order.json (made by order_make.py, with the reasons). A block's fights, boxes, pads, doors, scenery, fences and its "Set" row move with it; every id and place that names a block follows.
A mission whose blocks, ways, fights or boxes stand elsewhere than the import put them (Level Editor) stays and is named. A mission that has its "Set" list already is planned again with set_plan.py in the same step
and written only if it can still be played to its end; one without gets its list later (mission_sets.py), which reads out/map.json: go and undo keep that file in step (PSUTEAM_MAP: another one, for tests).
The boss places need the server with this branch's sheets/bosses.json. Old rows go to a file in "E:/PSU backups/" first; it stops if a row changed since; all is read back. Level Editor closed; the server reads missions at its start."""
import sys,os,json,re,time,copy,collections
sys.dont_write_bytecode=True; HERE=os.path.dirname(os.path.abspath(__file__)); sys.path[:0]=[HERE,os.path.dirname(HERE)]
J=lambda v:json.loads(json.dumps(v,default=str)); DATA=json.load(open(os.path.join(HERE,'block_order.json'),encoding='utf-8')); MAPFILE='E:/psu-work/psuteam/out/map.json'
slug=lambda n:re.sub('-+','-',''.join(c if c.isalnum() else '-' for c in n.lower())).strip('-')
WAYS=('next','back','end','start'); LISTS=('objects','fences','keys','npcs','models')
PLANNED={'Enemies':('raisesFlag','waitsFlag','endsFlag'),'Boxes':('raisesFlag','alsoFlags','waitsFlag','breakableAt'),'Doors':('raisesFlag','waitsFlag')}      # what set_plan.py writes into rows

def byhand(d,R):
    """where the mission is not what the import made, '' if it is"""
    w=d['was']; near=lambda a,b:abs(a-b)<1.6; out=[]
    if [[b['block'],b['map']] for b in R['Blocks']]!=[b[:2] for b in w['blocks']]: return ['its blocks are others now']
    out+=['the start of block %d'%b['block'] for b,o in zip(R['Blocks'],w['blocks']) if not(near(b['x'],o[2]) and near(b['z'],o[3]))]
    for what,rows,old in(('fight',R['Enemies'],w['fights']),('box',R['Boxes'],[[b[0]]+b[2:] for b in w['boxes']])):
        have={r['_id']:r for r in rows}; was={o[0]:o for o in old}
        out+=['%s %s'%(what,i) for i in sorted(set(have)^set(was))]+['%s %s'%(what,i) for i in sorted(set(have)&set(was)) if not(near(have[i]['x'],was[i][1]) and near(have[i]['z'],was[i][2]))]
    have={r['_id']:r for r in R['Doors']}; was={o[0]:o for o in w['doors']}; planned=bool(R['Set'])      # a Set list moves ways out and takes our own doors away
    out+=['door %s'%i for i in sorted(set(have)-set(was))]+['door %s'%i for i in sorted(set(was)-set(have)) if not(planned and was[i][1]=='door')]
    if planned: out+=['door %s'%i for i in sorted(set(have)&set(was)) if 'segaBox' not in have[i] and not(near(have[i]['x'],was[i][2]) and near(have[i]['z'],was[i][3]))]      # one the list has put at Sega's door carries that door's numbers
    else: out+=['door %s'%i for i in sorted(set(have)&set(was)) if not(near(have[i]['x'],was[i][2]) and near(have[i]['z'],was[i][3]) and (have[i].get('afterFight') or '')==was[i][4] and not have[i].get('afterFlags'))]
    if R['Layouts']: out.append('it has random layouts')
    return out
def done(n,d,R): return [b['map'] for b in R['Blocks']]==[b['map'] for b in d['blocks']] and {x['_id'] for x in R['Doors'] if x['kind'] in WAYS}=={x['_id'] for x in d['doors'] if x['kind'] in WAYS} and all(any(e['_id']==f['_id'] for e in R['Enemies']) for f in d['new']['Enemies'])
def arrange(n,d,R):
    """the mission's rows in the new order, the plan of its Set list if it had one (None: it can't be played with it)"""
    R=copy.deepcopy(R); sl=slug(n); num={b['old']:i+1 for i,b in enumerate(d['blocks']) if b['old']}; had=bool(R['Set'])
    fix=lambda v:re.sub(r'^b(\d+)-',lambda m:'b%d-'%num[int(m[1])],v)
    def names(v):      # every id inside a row that names one of the mission's own blocks
        if isinstance(v,dict): return {k:names(x) for k,x in v.items()}
        if isinstance(v,list): return [names(x) for x in v]
        return fix(v) if isinstance(v,str) and re.match(r'b\d+-(fight|box|boss|next|back|end|start|door|warp|key|fence|scenery|heal|pp|checkpoint|model|npc)\b',v) else v
    N={}
    for a in('Enemies','Doors','Boxes'):
        N[a]=[]
        for r in R[a]:
            if r['block'] not in num or a=='Doors' and r['kind'] in WAYS: continue
            r=dict(names(r),block=num[r['block']])
            if a=='Boxes': r['place']='%s-%d'%(sl,r['block'])
            if had: [r.pop(k,None) for k in PLANNED[a]]
            N[a].append(r)
    N['Enemies']+=copy.deepcopy(d['new']['Enemies']); N['Boxes']+=copy.deepcopy(d['new']['Boxes']); N['Doors']+=copy.deepcopy(d['doors'])
    for i,k in d['pads'].items(): next(r for r in N['Doors'] if r['_id']==i)['model']=k
    for what,a in(('fight','Enemies'),('box','Boxes')):
        for i,f in d['raises'][what].items(): next(r for r in N[a] if r['_id']==i)['raisesFlag']=f
    old={b['block']:b for b in R['Blocks']}; N['Blocks']=[]
    for i,b in enumerate(d['blocks']):
        r=dict(old.get(b['old'],{}),**b['row']); r.update(_id='block-%d'%(i+1),block=i+1)
        if re.fullmatch(r'Block \d+',r['title']): r['title']='Block %d'%(i+1)
        N['Blocks'].append(r)
    m=R['mission']; N['mission']=dict(m)
    for k in LISTS:
        if m.get(k): N['mission'][k]=[dict(names(x),block=num[x['block']]) for x in m[k] if x['block'] in num]
    for x in d['new'].get('objects',[]):
        if not any(o['id']==x['id'] for o in N['mission'].get('objects') or []): N['mission']['objects']=(N['mission'].get('objects') or [])+[x]
    N['Set']=[]; N['Layouts']=[]; P=None
    if had:
        P=plan(n,d,N)
        if not P['status'].startswith(('ready','nothing')): return None,P
        put={'BOX '+n:'Boxes',n+' - Enemies':'Enemies',n+' - Doors':'Doors'}
        for c,i,a,b in P['changes']:
            if c=='Missions': N['mission'].update(b); continue
            r=next(x for x in N[put[c]] if x['_id']==i)
            if b is None: N[put[c]].remove(r)
            else: [r.pop(k,None) for k in a if k not in b]; r.update(b)
        N['Set']=P['set']
    return N,P
def plan(n,d,N):
    import set_plan as PL
    PL.MAP[n]=d['map']; return PL.plan(n,copy.deepcopy(N))
def ondrops(m,d,D):
    """(rows for the drop lists, rows for the Level Editor's own list): what the new enemies and boxes give"""
    ad={l:[r for r in rows if r['_id'] not in {x['_id'] for x in D[l]}] for l,rows in d['drops'].items() if D.get(l)}; ed=[r for r in d.get('editorDrops',[]) if not any(all(x.get(k)==r.get(k) for k in('kind','from','item','rank','roll','table')) for x in m.get('drops') or [])]
    return {l:r for l,r in ad.items() if r},ed

if __name__=='__main__':
    from mission_drops import Mongo
    A=sys.argv[1:]
    def opt(k):
        if k in A: i=A.index(k); v=A[i+1]; del A[i:i+2]; return v
    url=opt('--mongo') or os.environ.get('PSU_MONGO') or 'mongodb://127.0.0.1:27017'; base=opt('--base') or 'PSU'; what=A.pop(0) if A else ''; assert what in('check','go','undo'),__doc__
    host,_,port=url.split('//')[-1].strip('/').partition(':'); mg=Mongo('127.0.0.1' if host in('','localhost') else host,int(port or 27017)); undo=None
    if what=='undo': undo=json.load(open(A.pop(0),encoding='utf-8')); base=undo['base']
    DM,DB,DD=base+'-Missions',base+'-Boxes',base+'-Drops'; mapfile=os.environ.get('PSUTEAM_MAP') or (MAPFILE if base=='PSU' and int(port or 27017)==27017 else None)
    if undo: todo=[(c,i,b,a) for c,i,a,b in reversed([tuple(x) for x in undo['changes']])]; todo=[((c[0],c[1]),i,a,b) for c,i,a,b in todo]; maps=undo['map']; gone=undo['missions']
    else:
        M={m['_id']:m for m in mg.find(DM,'Missions')}; bad=[a for a in A if a not in DATA]; assert not bad,'not one of the 22: %s'%bad; todo=[]; gone=[]; maps={}; dropcols=mg.collections(DD)
        for n,d in DATA.items():
            if A and n not in A: continue
            if n not in M: print('%-24s is not in this database'%n); continue
            R={'mission':M[n],'Boxes':mg.find(DB,n),**{k:mg.find(DM,n+' - '+k) for k in('Blocks','Enemies','Doors','Set','Layouts')}}; R['Blocks'].sort(key=lambda b:b['block'])
            if done(n,d,R): print('%-24s is in this order already'%n); continue
            if R['Set'] and all(x.get('only')=='traps' for x in R['Set']): print('%-24s STAYS: it has its traps already; undo them, put the order right, bring them again (mission_sets.py)'%n); continue
            h=byhand(d,R)
            if h: print('%-24s STAYS, changed by hand: %s'%(n,', '.join(h[:6]))); continue
            N,P=arrange(n,d,R)
            if N is None: print('%-24s STAYS: with its Set list it could not be played to its end: %s'%(n,P['why'])); continue
            print('%-24s %s'%(n,' > '.join(('%s'%b['old'] if b['old'] else 'new %s'%b['map'][6:12]) for b in d['blocks']))+('; left out: %s'%sorted({b['block'] for b in R['Blocks']}-{b['old'] for b in d['blocks']}) if len(R['Blocks'])>len([b for b in d['blocks'] if b['old']]) else '')+('; Set list planned again: %s'%P['status'] if P else ''))
            for k,db in(('Blocks',DM),('Enemies',DM),('Doors',DM),('Set',DM),('Boxes',DB)):
                c=n if k=='Boxes' else n+' - '+k; a={r['_id']:J(r) for r in R[k]}; b={r['_id']:J(r) for r in N[k]}; assert len(b)==len(N[k]),(n,k)
                todo+=[((db,c),i,a.get(i),b.get(i)) for i in list(a)+[i for i in b if i not in a] if a.get(i)!=b.get(i)]
            m,m2=J(M[n]),J(N['mission']); ad,ed=ondrops(M[n],d,{l:mg.find(DD,l) for l in d['drops'] if l in dropcols})
            if ed: m2['drops']=(m2.get('drops') or [])+J(ed)
            ks=[k for k in set(m)|set(m2) if m.get(k)!=m2.get(k)]
            if ks: todo.append(((DM,'Missions'),n,{k:m[k] for k in ks if k in m},{k:m2[k] for k in ks if k in m2}))
            todo+=[((DD,l),r['_id'],None,J(r)) for l,rows in ad.items() for r in rows]; gone.append(n); maps[n]=d['map']
        print(len(todo),'rows to change in',len(gone),'missions')
        if what=='check' or not todo: sys.exit()
    lists=sorted({c for c,*_ in todo}); read=lambda:{c:{r['_id']:J(r) for r in mg.find(*c)} for c in lists}; now=read(); bad=[]
    part=lambda c:c==(DM,'Missions')      # there only some of the row's own fields are ours
    for c,i,a,b in todo:
        r=now[c].get(i)
        if part(c): ok=r is not None and any({k:r[k] for k in {**a,**b} if k in r}==x for x in((a,b) if undo else (a,)))
        else: ok=r==a or undo and r==b
        if not ok: bad.append((c[1],i)); continue
        if part(c): [r.pop(k,None) for k in a if k not in b]; r.update(b)
        elif b is None: now[c].pop(i,None)
        else: now[c][i]=b
    if bad: sys.exit('STOPPED, nothing written: changed since: %s'%bad[:6])
    if not undo:
        f='E:/PSU backups/block-order-%s-%s.json'%(base,time.strftime('%Y%m%d-%H%M%S')); held=json.load(open(mapfile,encoding='utf-8')) if mapfile else {}
        json.dump({'base':base,'missions':gone,'map':{n:held.get(n) for n in gone} if mapfile else {},'changes':todo},open(f,'w',encoding='utf-8'),ensure_ascii=False); assert len(json.load(open(f,encoding='utf-8'))['changes'])==len(todo); print('old rows, for undo:',f)
    for c,i,a,b in todo:
        if part(c): g=[k for k in a if k not in b]; mg.cmd(c[0],[('update',c[1]),('updates',[{'q':{'_id':i},'u':{**({'$set':b} if b else {}),**({'$unset':{k:'' for k in g}} if g else {})}}])])
        else:
            mg.delete(*c,[i])
            if b is not None: mg.insert(*c,[b])
    if mapfile and maps:
        held=json.load(open(mapfile,encoding='utf-8')); held.update({n:v for n,v in maps.items() if v}); tmp=mapfile+'.new'; json.dump(held,open(tmp,'w',encoding='utf-8'),ensure_ascii=False,indent=0); os.replace(tmp,mapfile); print('kept in step:',mapfile)
    print(len(todo),'rows written; read back right, nothing else changed:',read()==now)
