"""Sega's healing pads for the blocks that lack them (PSU team, added 2026-12-25): spot, height, facing and model from Sega's own quest file (out/map.json says which block is which), as "heal" Map objects.
usage: set_pads_all.py check | go | undo <file> [database base name, PSU]   (Mongo: PSU_MONGO or --mongo mongodb://host:port, else 127.0.0.1:27017)
Left out and listed: a pad that waits for a flag or goes with one (a Map object waits for nothing), one whose model (obj_param row 1541 + it) the map doesn't hold, a block that plays another map now.
Not looked at: missions switched off, "... Story", "(Infinity)". Pads that are there stay as they are. Old values go to a file in "E:/PSU backups/" first; nothing is written if a mission's objects
changed since; all is read back. undo takes away only the pads added, and stops if one of them was changed. Run it with the Level Editor closed; the server reads missions at its start.
The pads heal only on a server with server/Servers/LobbyPads.cs."""
import sys,json,time,os
HERE=os.path.dirname(os.path.abspath(__file__)); sys.path.append('E:/psu-work/psuteam')
A=sys.argv[1:] or ['check']; url=os.environ.get('PSU_MONGO') or 'mongodb://127.0.0.1:27017'
if '--mongo' in A: i=A.index('--mongo'); url=A[i+1]; del A[i:i+2]
sys.path.insert(0,os.path.dirname(HERE)); from mission_drops import Mongo
host,_,port=url.split('//')[-1].strip('/').partition(':'); mg=Mongo('127.0.0.1' if host in('','localhost') else host,int(port or 27017))
what=A.pop(0); assert what in('check','go','undo'),__doc__; undo=json.load(open(A.pop(0),encoding='utf-8')) if what=='undo' else None
base=undo['database'] if undo else (A[0] if A else 'PSU'); db=base+'-Missions'; J=lambda v:json.loads(json.dumps(v,default=str)); PAD,ROW=50,1541
docs={m['_id']:m for m in mg.find(db,'Missions')}; todo={}; left=[]
if undo: todo=undo['pads']
else:
    from segalib import MAP,ROWS,objs,flags,near,scope
    there=blocks=0
    for n in scope():
        v=MAP[n]; s=v.get('source')
        if n not in docs or n.endswith('(Infinity)') or not s or v['score'][0]<v['score'][1]*.9: continue
        maps={b['block']:b['map'] for b in mg.find(db,n+' - Blocks')}; have=docs[n].get('objects') or []; ids={o['id'] for o in have}
        for b,bl in v['blocks'].items():
            b=int(b)
            for x in(objs(s,bl['sega']) if bl['sega'] else []):
                if x[0]!=PAD: continue
                pos,rot,p=x[2],x[3],x[4]
                if any(o['block']==b and o['kind']=='heal' and near(pos,o['x'],o['z']) for o in have): there+=1; continue
                w,g=flags(PAD,p,'waits'),flags(PAD,p,'gone'); at='%s, block %d (%d, %d)'%(n,b,pos[0],pos[2])
                if maps.get(b)!=bl['map']: left.append(at+': the block plays %s now'%maps.get(b)); continue
                if w or g: left.append(at+': waits for %s, goes with %s'%([hex(f) for f in w],[hex(f) for f in g])); continue
                if str(ROW+p[0]) not in(ROWS.get(bl['map']) or {}): left.append(at+': model %d is not in %s'%(p[0],bl['map'])); continue
                k=1
                while 'b%d-heal-%d'%(b,k) in ids: k+=1
                i='b%d-heal-%d'%(b,k); ids.add(i)
                todo.setdefault(n,[]).append({'id':i,'block':b,'kind':'heal','model':p[0],'x':round(pos[0],4),'y':round(pos[1],4),'z':round(pos[2],4),'facing':round(rot[1],4),'locked':True,'scale':1.0})
    print(there,"of Sega's pads are there;",sum(map(len,todo.values())),'to add in',len(todo),'missions;',len(left),'left:'); [print('  ',x) for x in left]
    for n,P in todo.items(): print('  +',n,', '.join('block %d (%d, %d) model %d'%(q['block'],q['x'],q['z'],q['model']) for q in P))
if what=='check' or not todo: sys.exit()
now={m['_id']:J(m) for m in mg.find(db,'Missions')}      # read once more: as it was when looked at, or nothing is written
if undo: bad=[n for n,P in todo.items() if n not in now or any(q not in(now[n].get('objects') or []) for q in P)]
else: bad=[n for n in todo if now.get(n)!=J(docs[n])]
if bad: sys.exit('STOPPED, nothing written: changed since: %s'%bad[:8])
if what=='go':
    f='E:/PSU backups/heal-pads-%s-%s.json'%(base,time.strftime('%Y%m%d-%H%M%S')); json.dump({'database':base,'pads':todo,'was':{n:docs[n].get('objects') for n in todo}},open(f,'w',encoding='utf-8'),ensure_ascii=False,default=str); print('the way back:',f)
want=dict(now)
for n,P in todo.items():
    old=docs[n].get('objects') or []; new=[o for o in old if J(o) not in P] if undo else old+P
    mg.set(db,'Missions',n,{'objects':new}); want[n]={**now[n],'objects':J(new)}
got={m['_id']:J(m) for m in mg.find(db,'Missions')}; print(len(todo),'missions written; read back wrong:',[n for n in want if got.get(n)!=want[n]],'' if len(got)==len(want) else 'ROWS CAME OR WENT')
