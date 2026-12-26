"""Sega's own doors, laser fences, keys, terminals, floor switches, event spots, invisible walls, turrets, traps and bad ground and the flags between them, whole, for the missions that have a quest file of Sega's
(PSU team, added 2026-12-25).
usage: mission_sets.py check | go [mission ...] [--counter N ...] [--all] [--open] [--only traps] [--no-ground] [--renew] [--base PSU]     mission_sets.py undo <file>
(Mongo: PSU_MONGO or --mongo mongodb://host:port, else 127.0.0.1:27017)
--only traps: nothing but turrets, traps, bad ground and checkpoints that come out later; the mission's own doors, keys and fights stay as they are. A mission whose traps hang on Sega's switches wants the whole list and says so.
  Such a list is taken over by the whole one later (go without --only). --no-ground: without the ground that hurts. --renew: a mission that has its list gets it anew from today's planner, if it can still be played to its end.
check says what would change and plays each mission on paper (set_solver.py); go writes only missions that can be played to their end; one with locks that had to be left open only when named or with --open.
It writes "<mission> - Set" (the server reads it, server/Data/MissionSets.cs: a server from before 2026-12-25 does not, install that first), the flags of the mission's own fights, boxes, pads and ways on, and takes
out our own doors, keys and fences Sega's stand in for. A mission changed by hand in the Level Editor stays and is named. Old values go to a file in "E:/PSU backups/" first; it stops if a row changed since; all is
read back. Works before and after set_waves_all.py and fill_box_drops.py. Run it with the Level Editor closed; the server reads missions at its start."""
import sys,os,json,time,collections
sys.dont_write_bytecode=True; HERE=os.path.dirname(os.path.abspath(__file__)); sys.path[:0]=[HERE,os.path.dirname(HERE)]
from mission_drops import Mongo
A=sys.argv[1:]
def opt(k,many=False):
    out=[]
    while k in A: i=A.index(k); out.append(A[i+1]); del A[i:i+2]
    return out if many else (out[-1] if out else None)
def flag(k): h=k in A; A[:]=[a for a in A if a!=k]; return h
url=opt('--mongo') or os.environ.get('PSU_MONGO') or 'mongodb://127.0.0.1:27017'; base=opt('--base') or 'PSU'; counters=[int(c) for c in opt('--counter',True)]; every=flag('--all'); opened=flag('--open'); only=opt('--only'); assert only in(None,'traps'),__doc__; renew=flag('--renew'); ground=not flag('--no-ground'); H='E:/PSU backups/'
what=A.pop(0) if A else ''; assert what in('check','go','undo'),__doc__
host,_,port=url.split('//')[-1].strip('/').partition(':'); mg=Mongo('127.0.0.1' if host in('','localhost') else host,int(port or 27017)); J=lambda v:json.loads(json.dumps(v,default=str))
SET=' - Set'
def rows_of(n,m): return {'mission':m,'Blocks':mg.find(DM,n+' - Blocks'),'Enemies':mg.find(DM,n+' - Enemies'),'Doors':mg.find(DM,n+' - Doors'),'Boxes':mg.find(DB,n),'Set':mg.find(DM,n+SET)}
def played(n,R):
    """the mission as the database now holds it, once more on paper: what is wrong with it"""
    import set_solver as SV; bad=[]; S={s['block']:s for s in R['Set']}; most=max([b['block'] for b in R['Blocks'] if any(e['block']==b['block'] for e in R['Enemies'])] or [0])
    for B in R['Blocks']:
        b=B['block']; s=S.get(b)
        if not s or s.get('only')=='traps': continue      # traps alone shut nothing
        if s['map']!=B['map']: bad.append('block %d is on another map than its list'%b); continue
        mine=lambda l:[x for x in l if x['block']==b]; r=SV.solve({'map':B['map'],'start':(B['x'],B.get('y') or 0,B['z']),'enemies':mine(R['Enemies']),'doors':mine(R['Doors']),'boxes':[x for x in R['Boxes'] if x['place'].rsplit('-',1)[1]==str(b)],
            'objects':[(o[1],o[2:5],o[5:8],bytes.fromhex(o[8])) for o in s['objects']],'flags':set(s['flags']),'arrivals':[(d['arriveX'],d.get('arriveY') or 0,d['arriveZ']) for d in R['Doors'] if d['kind']=='back' and d['block']==b+1 and (d.get('arriveX') or d.get('arriveZ'))]})
        bad+=['block %d: %s can\'t be reached'%(b,i) for i,(ok,w,f) in r['ways'].items() if not ok and next(d for d in mine(R['Doors']) if d['_id']==i)['kind'] in('next','end')]
        bad+=['block %d: %s can\'t be reached'%(b,t.name) for t in r['never'] if t.kind=='fight' and b==most]
    return bad
if what=='undo':
    f=json.load(open(A.pop(0),encoding='utf-8')); base=f['base']; todo=[(d,c,i,new,old) for d,c,i,old,new in reversed(f['changes'])]; DM,DB=base+'-Missions',base+'-Boxes'
else:
    import set_plan as PL
    DM,DB=base+'-Missions',base+'-Boxes'; M={m['_id']:m for m in mg.find(DM,'Missions')}; names=[a for a in A]; un=[a for a in names if a not in M]; assert not un,'no such mission: %s'%un
    want=[n for n in M if n in names or M[n].get('counter') in counters and M[n].get('enabled') or every and M[n].get('enabled') and n in PL.MAP]; want=[n for n in want if not n.endswith((' Story','(Infinity)'))]
    if not want: sys.exit('name a mission, or --counter N, or --all')
    todo=[]; count=collections.Counter(); gone=[]
    for n in want:
        R=rows_of(n,M[n])
        has='' if not R['Set'] else 'traps' if all(s.get('only')=='traps' for s in R['Set']) else 'whole'
        if has=='whole' and only: count['has the whole list']+=1; print('%-40s has the whole list: its traps come with that (go --renew)'%n); continue
        if has and not renew and not(has=='traps' and not only):
            bad=played(n,R); count['has its list already']+=1; print('%-40s has its list already; played on paper: %s'%(n,bad or 'fine')); continue
        before_=[]
        if has=='traps' and not only:      # the whole list takes over: first what the traps alone had our own rows raise goes
            for coll,l in((n+' - Enemies',R['Enemies']),(n+' - Doors',R['Doors']),('BOX '+n,R['Boxes'])):
                for r in l:
                    a={}; b={}
                    if (r.get('raisesFlag') or 0) in PL.FREE: a['raisesFlag']=r.pop('raisesFlag')
                    if any(f in PL.FREE for f in r.get('alsoFlags') or []): a['alsoFlags']=r['alsoFlags']; b['alsoFlags']=r['alsoFlags']=[f for f in r['alsoFlags'] if f not in PL.FREE]
                    if a: before_.append((coll,r['_id'],a,b))
        P=(PL.traps if only else PL.plan)(n,R)
        if not ground:
            for s in P['set']: s['objects']=[o for o in s['objects'] if o[1]!=39]
            P['set']=[s for s in P['set'] if s['objects']]
        if has: P['set']=[s for s in P['set'] if J(s) not in J(R['Set'])]; P['changes']=before_+P['changes']
        ready=P['status']=='ready' or P['status']=='ready, open locks' and (opened or n in names); count[P['status']]+=1
        if ready and has and not P['set'] and not P['changes']: print("%-40s its list is as today's planner makes it"%n); count['as it is']+=1; continue
        gone.append(n) if ready else None
        print('%-40s %s'%(n,P['status']),'; '.join('block %s: %s'%x for x in P['why']+P['hand'])[:400])
        for b,f,x in P['open']: print('     block %d: flag %d is on from the start: %s'%(b,f,x))
        for b,x in P['left']: print('     block %d: %s is left out: it would shut the players in or out'%(b,x))
        if what=='check': [print('     block %d: %s'%x) for x in P['notes']]
        if not ready: continue
        c=collections.Counter(o[1] for s in P['set'] for o in s['objects']); print('     objects: '+', '.join('%d %s'%(k,PL.T[str(t)]['name'].split(' (')[0]) for t,k in sorted(c.items()))+'; rows changed: %d, taken out: %d'%(sum(x[3] is not None for x in P['changes']),sum(x[3] is None for x in P['changes'])))
        for coll,i,old,new in P['changes']:
            d,c=(DB,coll[4:]) if coll.startswith('BOX ') else (DM,coll); todo.append((d,c,i,old,new))
        old={s['_id']:s for s in R['Set']}; todo+=[x for s in P['set'] for x in([(DM,n+SET,s['_id'],old[s['_id']],None)] if s['_id'] in old else [])+[(DM,n+SET,s['_id'],None,s)]]
    print(dict(count),len(todo),'changes in',len(gone),'missions')
if what=='check' or not todo: sys.exit()
# old and new: a row's own fields; None = there is no such row
lists=sorted({(d,c) for d,c,*_ in todo}); read=lambda:{'%s/%s'%k:{r['_id']:r for r in mg.find(*k)} for k in lists}; before=read(); now=J(before); bad=[]
for d,c,i,a,b in todo:
    r=now['%s/%s'%(d,c)]
    if a is None: ok=i not in r; r[i]=J(b) if ok else r.get(i)
    elif b is None: ok=r.get(i)==J(a); r.pop(i,None)
    else:
        ok=i in r and {k:r[i][k] for k in {**a,**b} if k in r[i]}==J(a)
        if ok: r[i].update(J(b)); [r[i].pop(k) for k in a if k not in b]
    if not ok: bad.append((c,i))
if bad: sys.exit('STOPPED, nothing written: changed since: %s'%bad[:6])
if what=='go':
    f=H+'mission-sets-%s-%s.json'%(base,time.strftime('%Y%m%d-%H%M%S')); json.dump({'base':base,'missions':gone,'changes':todo},open(f,'w',encoding='utf-8'),ensure_ascii=False,default=str); assert len(json.load(open(f,encoding='utf-8'))['changes'])==len(todo); print('old values:',f)
for d,c,i,a,b in todo:
    if a is None: mg.insert(d,c,[b])
    elif b is None: mg.delete(d,c,[i])
    else: g=[k for k in a if k not in b]; u={**({'$set':b} if b else {}),**({'$unset':{k:'' for k in g}} if g else {})}; mg.cmd(d,[('update',c),('updates',[{'q':{'_id':i},'u':u}])])
print(len(todo),'changes written; read back right, nothing else changed:',J(read())==now)
if what=='go':
    M={m['_id']:m for m in mg.find(DM,'Missions')}; wrong={n:x for n in gone for x in[played(n,rows_of(n,M[n]))] if x}; print('played on paper from the database:',wrong or 'every mission to its end')
