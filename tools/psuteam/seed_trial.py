"""The trial of the SEED cores (PSU team, added 2026-12-25; the user: "Start the trial"): Burning Plains alone gets Sega's own SEED cores, SEED flowers and bad ground, and lends everybody the photon eraser.
usage: seed_trial.py check | go [--base PSU]     seed_trial.py undo <file>     (Mongo: PSU_MONGO or --mongo mongodb://host:port, else 127.0.0.1:27017)
It writes "Burning Plains - Set" (server/Data/MissionSets.cs; loan: the tool; the server needs server/Servers/LobbySeed.cs, install that first). Run fill_box_drops.py after it: what cores and flowers drop.
Nothing waits for a flower, so nobody can be locked in: Sega's first flower holds the key at (-144, 822); here that key stays free, as it was, and is taken from 90 steps instead of 15, as the flower stands on it.
Old values go to a file in "E:/PSU backups/" first; it stops if a row changed since; all is read back. Level Editor closed; the server reads missions at its start."""
import sys,os,json,time,struct
sys.dont_write_bytecode=True; HERE=os.path.dirname(os.path.abspath(__file__)); sys.path[:0]=[HERE,os.path.dirname(HERE)]
from mission_drops import Mongo
NAME,ERASER,KEY,REACH='Burning Plains','11020000','b1-key-3',90.0; A=sys.argv[1:]; J=lambda v:json.loads(json.dumps(v,default=str))
def opt(k):
    if k in A: i=A.index(k); v=A[i+1]; del A[i:i+2]; return v
url=opt('--mongo') or os.environ.get('PSU_MONGO') or 'mongodb://127.0.0.1:27017'; base=opt('--base') or 'PSU'; what=A.pop(0) if A else ''; assert what in('check','go','undo'),__doc__
host,_,port=url.split('//')[-1].strip('/').partition(':'); mg=Mongo('127.0.0.1' if host in('','localhost') else host,int(port or 27017))
u16=lambda p,at,n:[x for x in struct.unpack_from('>%dH'%n,p,at) if x!=0xFFFF]
def put(p,at,n,l): b=bytearray(p); struct.pack_into('>%dH'%n,b,at,*(l+[0xFFFF]*(n-len(l)))); return bytes(b)
def plan():
    from segalib import MAP,ROWS,objs,near
    M,B=base+'-Missions',base+'-Boxes'; m=next((x for x in mg.find(M,'Missions') if x['_id']==NAME),None); assert m,'no %s in %s'%(NAME,M)
    if mg.find(M,NAME+' - Set'): sys.exit(NAME+' has a list already: undo that first')
    v=MAP[NAME]; boxes=mg.find(B,NAME); todo=[]
    for b in sorted(mg.find(M,NAME+' - Blocks'),key=lambda b:b['block']):
        n=b['block']; bl=v['blocks'][str(n)]; assert bl['map']==b['map'],'block %d plays another map now'%n; S=objs(v['source'],bl['sega']); have=ROWS[b['map']]
        used={int(r.get(k) or 0) for c in(' - Enemies',' - Doors') for r in mg.find(M,NAME+c) for k in('raisesFlag','waitsFlag','endsFlag')}|{int(x.get(k) or 0) for x in boxes for k in('raisesFlag','waitsFlag','breakableAt')}
        free=iter(f for f in range(160,190) if f not in used); R={}; num=lambda f:R.setdefault(f,None) or R.update({f:next(free)}) or R[f]
        O=[]; cores=set()
        for t,c,pos,rot,p,o in S:
            if t not in(39,52,54): continue
            row=970+p[0] if t==39 else 1360+p[4] if t==52 else 1370; assert str(row) in have,'%s lacks row %d'%(b['map'],row)
            if t==54: assert p[0]==0 and not u16(p,0x3C,8); p=put(put(p,0x4C,8,[num(f) for f in u16(p,0x4C,8)]),0x2C,8,[]); cores|=set(u16(p,0x4C,8)); p=put(put(p,0xC,8,[]),0x1C,8,[])
            if t==52: p=put(put(p,0x2C,12,[num(f) for f in u16(p,0x2C,12)]),0x44,4,[]); p=put(put(p,0xC,8,[]),0x1C,8,[])
            if t==39: p=put(p,0x10,8,[num(f) for f in u16(p,0x10,8)]); p=put(put(p,0x20,8,[]),0x30,8,[])
            O.append((t,c,pos,rot,p))
        for t,c,pos,rot,p in O:      # every flower opens by cores of this block, all ground goes out by one
            need=u16(p,0x2C,12) if t==52 else u16(p,0x10,8) if t==39 else []; assert t==54 or need and set(need)<=cores,(t,pos,need)
        spots=[('the start',b['x'],b['z'])]+[(d['_id'],d['x'],d['z']) for d in mg.find(M,NAME+' - Doors') if d['block']==n]+[(k['id'],k['x'],k['z']) for k in m.get('keys') or [] if k['block']==n]+[('terminal '+f['id'],f['terminal']['x'],f['terminal']['z']) for f in m.get('fences') or [] if f['block']==n and f.get('terminal')]
        for t,c,pos,rot,p in O:
            if t==39:
                r=30*struct.unpack_from('>f',p,4)[0]
                for i,x,z in spots:
                    if ((x-pos[0])**2+(z-pos[2])**2)**.5<r+15: print('  ! bad ground at (%d, %d) reaches %s'%(pos[0],pos[2],i))
        C={k:sum(o[0]==k for o in O) for k in(54,52,39)}; print('block %d: %d cores, %d flowers, %d places of bad ground'%(n,C[54],C[52],C[39]))
        todo.append((M,NAME+' - Set','block-%d'%n,None,{'_id':'block-%d'%n,'block':n,'map':b['map'],'source':'%s zone %s'%(v['source'],bl['sega']),'only':'seed','loan':ERASER,'flags':[],
            'objects':[[c,t]+[round(float(x),4) for x in list(pos)+list(rot)]+[p.hex()] for t,c,pos,rot,p in O]}))
    keys=J(m['keys']); k=next(k for k in keys if k['id']==KEY); assert k['appears']=='start',k; k['reach']=REACH; todo.append((M,'Missions',NAME,{'keys':J(m['keys'])},{'keys':keys})); return todo
if what=='undo': u=json.load(open(A[0],encoding='utf-8')); todo=[(d,c,i,new,old) for d,c,i,old,new in reversed(u['changes'])]
else: todo=plan(); print(len(todo),'changes')
if what=='check': sys.exit()
bad=[]
for d,c,i,old,new in todo:
    r=next((J(r) for r in mg.find(d,c) if r['_id']==i),None)
    if '- Set' in c: ok=(r is None)==(old is None) and (old is None or r==J(old))
    else: ok=r is not None and all(r.get(k)==J(x) for k,x in old.items())
    if not ok: bad.append((c,i))
if bad: sys.exit('STOPPED, nothing written: changed since: %s'%bad[:5])
if what=='go': f='E:/PSU backups/seed-trial-%s-%s.json'%(base,time.strftime('%Y%m%d-%H%M%S')); json.dump({'base':base,'changes':todo},open(f,'w',encoding='utf-8'),ensure_ascii=False,default=str); print('old values, for undo:',f)
for d,c,i,old,new in todo:
    if '- Set' in c: mg.delete(d,c,[i]) if new is None else mg.insert(d,c,[new])
    else:
        gone=[k for k in new if new[k] is None]; keep={k:x for k,x in new.items() if x is not None}
        mg.cmd(d,[('update',c),('updates',[{'q':{'_id':i},'u':{**({'$set':keep} if keep else {}),**({'$unset':{k:'' for k in gone}} if gone else {})}}])])
ok=all((next((J(r) for r in mg.find(d,c) if r['_id']==i),None)==J(new)) if '- Set' in c else all(next(J(r) for r in mg.find(d,c) if r['_id']==i).get(k)==J(x) for k,x in new.items()) for d,c,i,old,new in todo)
print(len(todo),'changes written; read back right:',ok)
