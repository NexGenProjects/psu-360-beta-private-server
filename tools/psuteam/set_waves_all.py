"""Sega's waves and start settings for every fight of every mission with a Sega original, but the "... Story" and "(Infinity)" ones (PSU team, added 2026-12-25; set_waves.py did the stories):
waves that were let out all at once, each wave's delay, formation and how many are awake at once, each enemy's own start settings. The mission's random layouts ("<mission> - Layouts") too.
usage: set_waves_all.py check | go | undo <file> [database base name, PSU]   (Mongo: PSU_MONGO or --mongo mongodb://host:port, else 127.0.0.1:27017)
A fight is found by its place in its own block of Sega's quest (out/map.json) and changes only if its creatures are what the importer makes of Sega's (stand-ins and "at most 4 kinds a map" counted);
a fight changed by hand stays and is listed. A wait flag is never written. Old values go to a file in "E:/PSU backups/" first; it stops if a row changed since; all is read back.
Run it with the Level Editor closed; the server reads missions at its start. Sega's groups: sega_groups.json (made by sega_groups.py, reads only)."""
import sys,json,time,collections,os,itertools,re
B='E:/psu-work/psuteam/'; HERE=os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0,os.path.dirname(HERE))
from mission_drops import Mongo
import patch_missions as PM, full360_missions as FM, pspi_missions as P
A=sys.argv[1:] or ['check']; url=os.environ.get('PSU_MONGO') or 'mongodb://127.0.0.1:27017'
if '--mongo' in A: i=A.index('--mongo'); url=A[i+1]; del A[i:i+2]
host,_,port=url.split('//')[-1].strip('/').partition(':'); mg=Mongo('127.0.0.1' if host in('','localhost') else host,int(port or 27017))
what=A.pop(0); assert what in('check','go','undo'),__doc__; undo=json.load(open(A.pop(0),encoding='utf-8')) if what=='undo' else None
base=undo['database'].rsplit('-Missions',1)[0] if undo else (A[0] if A else 'PSU'); db=base+'-Missions'; H='E:/PSU backups/'; J=lambda v:json.loads(json.dumps(v,default=str))
WAVE,ALL,KINDS=10,29,4; START=('at0A','at0C','at0E','at1A','at1C','at1E'); EL=P.ELEMENTS

def stands():
    """name of an enemy in Sega's files -> ours, as both importers choose (tools/patch_missions.py, tools/full360_missions.py)"""
    kin=PM.lvtable()[1]; full,psp=FM.load_rules(),P.load_rules(); ids=collections.defaultdict(list)
    for r in json.load(open(os.path.join(HERE,'..','..','sheets','enemies.json'),encoding='utf-8'))['rows']: ids[r['row']].append(r['id'])
    def stand(row,name):
        if name in kin: return kin[name]
        a=full(name); return a if a!='pannon' or (name or '').lower()=='pannon' else psp(name)
    return stand,ids
def imported(groups,stand):
    """What the importer makes of a block's groups (pspi_missions.mission_blocks): [(creatures {(id, element, level): count}, id of each kind)]"""
    out=[]; count=collections.Counter()
    for g in groups:
        rows=[]
        for d,f,m,R in g[3]:
            c=collections.OrderedDict()
            for row,name,el,lvl,n,s in R:
                x=c.setdefault(stand(row,name),collections.OrderedDict()); k=(EL.get(el&0xFF,''),lvl if -200<=lvl<=200 else 0); x[k]=x.get(k,0)+max(1,n)
            for i,x in c.items():
                left=10
                for k,n in x.items():
                    if left>0: rows.append((i,k,min(n,left)))
                    left-=min(n,left)
        kept=[]; t=0
        for i,k,n in rows:
            if t>=30: break
            n=min(n,30-t); kept.append((i,k,n)); t+=n; count[i]+=n
        out.append(kept)
    keep=[k for k,_ in count.most_common(KINDS)]; turn=lambda i:i if i in keep else keep[0]; res=[]
    for kept in out:
        c=collections.Counter()
        for i,k,n in kept: c[(turn(i),)+k]+=n
        res.append(c)
    return res,(lambda row,name:turn(stand(row,name)))
def held(g):
    c=collections.Counter()
    for w in(g.get('waves') or [{'enemies':g.get('enemies',[])}]):
        for x in w['enemies']: c[(x['enemy'],x.get('element') or '',int(x.get('level') or 0))]+=int(x['count'])
    return c
def made(waves,name,fields=True):
    """Sega's waves as a saved group holds them. A wave of more than 10 goes on in the next one, more than 29 in all are left out (what the server and its gateway hold)."""
    W=[]; S=[]; T=[]; total=0; cut=0
    for d,f,m,R in waves:
        rows=[]; n=0; first=True
        def close():
            nonlocal rows,n,first
            if rows: W.append(rows); S.append({'delay':d if first else 0,'formation':f,'atOnce':m})
            rows=[]; n=0; first=False
        for row,nm,el,lvl,c,s in R:
            c=max(1,c)
            while c:
                k=min(c,WAVE-n,ALL-total)
                if total>=ALL: cut+=c; break
                if k==0: close(); continue
                e={'enemy':name(row,nm),'count':k}
                if fields and EL.get(el&0xFF): e['element']=EL[el&0xFF]
                if fields and lvl and -200<=lvl<=200: e['level']=lvl
                rows.append(e); T.append(dict(zip(START,s))); n+=k; total+=k; c-=k
        close()
    many=len(W)>1; flat=[dict(x,**({'with':True} if many and i else {})) for w in W for i,x in enumerate(w)]
    return {'waveSequencing':many,'enemies':flat,'waves':[{'enemies':w} for w in W],'sega':{'waves':S,'starts':T}},cut

if undo: todo=[(c,i,new,old) for c,i,old,new in undo['changes']]
else:
    MAP=json.load(open(os.environ.get('PSUTEAM_MAP') or B+'out/map.json',encoding='utf-8')); SEGA=json.load(open(B+'data/sega_groups.json')); stand,IDS=stands()
    byrow=lambda row,name:(lambda a:a if a in IDS[row] or not IDS[row] else IDS[row][0])(stand(row,name))
    todo=[]; n=collections.Counter(); left=[]; notes=[]; other=collections.Counter(); near=lambda g,s:abs(s[1]-g['x'])<.7 and abs(s[2]-g['z'])<.7; ms=set(); cols=set(mg.collections(db))
    def look(src,zone,code,r):
        """Sega's groups for a block: its own quest first, then the same map in the same quest's other ranks, then in any quest"""
        L=[x for x in SEGA.get(code,[]) if r in x['r']]; own=lambda x:(x['source']!=src or x['zone']!=zone,x['source']!=src,x['source'][:-2]!=src[:-2],x['source'][:2]!=src[:2],x['source'])
        for x in sorted(L,key=own):
            if (x['source'],x['zone'])==(src,zone) or r=='0': yield x,x['r'][r]
    PSP=set(); LISTS=collections.defaultdict(list)      # what the importers' own lists put into a group, for stand-ins chosen before today's: {(mission without its tag, group): [creatures]}
    bare=lambda x:re.sub(r'( \((PSU|Packs|Network|Online|Free|Story)\))+$','',x)
    for f in('patch_missions','free_missions','story_missions','fan_missions','online_missions'):
        for m in json.load(open('E:/psu-work/online/%s.json'%f,encoding='utf-8'))['missions']:
            if any(': pspi' in x for x in m['online']['sources']): PSP|={m['name'],m['name']+' (Online)'}; continue      # laid out from the PSP's file: other creatures than the PC's
            for b in m['blocks']:
                for g in b['enemies']: LISTS[(bare(m['name']),g['id'])].append(sum((collections.Counter({x[0]:x[1]}) for x in g['rows']),collections.Counter()))
    kinds=lambda c:sum((collections.Counter({k[0]:v}) for k,v in c.items()),collections.Counter())
    def older(N,g,G,k):
        """The names behind an older stand-in: only for a group that is still what an import list made of it, by the numbers of each kind; else None"""
        mine=held(g)
        if N in PSP or any(x[1] or x[2] for x in mine) or kinds(mine) not in LISTS.get((bare(N),g.get('_id')),[]) and not g.get('sega'): return None
        names=sorted({e[1] or '' for w in G[k][3] for e in w[3]}); ids=sorted(kinds(mine))
        for p in itertools.product(ids,repeat=len(names)):
            f=dict(zip(names,p)); I,_=imported([G[k]],lambda row,name:f[name or ''])
            if kinds(mine) in(kinds(I[0]),kinds(held(made(G[k][3],lambda row,name:f[name or ''],False)[0])) if g.get('sega') else None): return lambda row,name:f[name or '']
    def find(g,src,zone,code,r):
        """(waves, name of each kind, source) of the fight at g's place, whose creatures are g's; else why not"""
        spot=old_kind=None; mine=held(g)
        for x,G in look(src,zone,code,r):
            at=[k for k,s in enumerate(G) if near(g,s)]
            for k in at:
                f=older(g['N'],g,G,k) if x['source']==src else None
                if f and imported(G,stand)[0][k]!=mine: old_kind=(G[k][3],f,x['source'],False)
            for f in((stand,byrow) if at else ()):
                I,name=imported(G,f)
                for k in at:
                    if I[k]==mine or g.get('sega') and held(made(G[k][3],name)[0])==mine: return G[k][3],name,x['source'],True      # the second: what this tool made of it before
                    if not any(c[1] or c[2] for c in mine) and kinds(I[k])==kinds(mine): return G[k][3],name,x['source'],False      # only their element and level were never brought over: they stay without
                    if spot is None: spot=(dict(I[k]),[[(nm,c) for _,nm,_,_,c,_ in w[3]] for w in G[k][3]],x['source'])
        return old_kind or spot or 'not in Sega\'s file'
    for m in sorted(mg.find(db,'Missions'),key=lambda m:m['_id']):
        N=m['_id']; v=MAP.get(N)
        if not v or not v.get('source') or N.endswith(' Story') or N.endswith('(Infinity)'): continue
        blocks={b['block']:b['map'] for b in mg.find(db,N+' - Blocks')}; groups={g['_id']:g for g in mg.find(db,N+' - Enemies')}; got=set()
        def take(g,b,r,label):
            bl=v['blocks'].get(str(b))
            if not bl or bl['map']!=blocks.get(b): return 'its block is another map now'
            code=bl['map'][6:12]
            if bl['sega']:
                z,mp=bl['sega'].split(','); own=next((c for c in(code[:2]+'%04d'%int(mp),*(c for c,l in SEGA.items() if c[2:]=='%04d'%int(mp))) if any(x['source']==v['source'] and x['zone']==int(z) for x in SEGA.get(c,[]))),code)
            else: z,own=-1,code
            f=find(g,v['source'],int(z),own,r)
            if isinstance(f[0],dict) or isinstance(f,str): return f
            if f[2]!=v['source']: n['found in another quest: '+label]+=1; notes.append((N,g.get('_id'),'taken from '+f[2]))
            if not f[3]: other[(N,'without Sega\'s elements and levels' if any(e[2] in EL or e[3] for w in f[0] for e in w[3]) else 'an older stand-in')]+=1
            new,cut=made(f[0],f[1],f[3])
            if g.get('sequencing') or g.get('waveSequencing') and 'sega' not in g and sum(held(g).values())<=10: return 'its order was set by hand (Sequencing)'
            if g.get('sega') and J({k:g.get(k) for k in new})!=J(new): return 'changed since Sega\'s waves were written'
            if cut: notes.append((N,g.get('_id') or g['id'],'%d of Sega\'s creatures left out: more than %d'%(cut,ALL)))
            return new
        for i,g in sorted(groups.items()):
            n['fights']+=1; new=take(dict(g,N=N),g['block'],'0','fight')
            if not isinstance(new,dict) or 'sega' not in new: left.append((N,i,new,dict(held(g)))); continue
            got.add(i); old={k:g[k] for k in new if k in g}
            if sum(held(new).values())!=sum(held(g).values()): n["fights with Sega's own number again"]+=1; notes.append((N,i,'creatures: %d before, Sega %d'%(sum(held(g).values()),sum(held(new).values()))))
            if new['waveSequencing'] and not g.get('waveSequencing'): n['waves back']+=1
            if J(old)!=J(new): todo.append((N+' - Enemies',i,old,new)); n['fights to change']+=1; ms.add(N)
        if N+' - Layouts' in cols:
            for row in mg.find(db,N+' - Layouts'):
                new=J(row['blocks']); r=str(row['layout'])
                for b in new:
                    for h in b['groups']:
                        g=groups.get(h['id']); n['layout fights']+=1
                        if not g: left.append((N,row['_id']+' '+h['id'],'no such fight any more',{})); continue
                        x=take(dict(h,x=g['x'],z=g['z'],_id=h['id'],N=N),b['block'],r,'layout')
                        if isinstance(x,dict) and 'sega' in x:
                            if x['waveSequencing'] and not h.get('waveSequencing'): n['layout waves back']+=1
                            h.update(x)
                        else:
                            left.append((N,row['_id']+' '+h['id'],x,dict(held(h))))
                            if h['id'] in got and 'sega' not in h: h['sega']={'waves':[],'starts':[]}      # else the fight's own settings would be read for these creatures
                if new!=J(row['blocks']): todo.append((N+' - Layouts',row['_id'],{'blocks':row['blocks']},{'blocks':new})); n['layouts to change']+=1; ms.add(N)
    n['missions']=len(ms); print(dict(n)); [print('  ',c,'fights of',x[0]+':',x[1]) for x,c in sorted(other.items())]; print(len(notes),'notes'); [print('  ',x) for x in notes]; print(len(left),'left as they are'); [print('  ',x) for x in left]
if what=='check' or not todo: sys.exit()
names=sorted({c for c,*_ in todo}); before={c:{r['_id']:r for r in mg.find(db,c)} for c in names}
pick=lambda d,ks:{k:d[k] for k in ks if k in d}
bad=[(c,i) for c,i,a,b in todo if i not in before[c] or J(pick(before[c][i],set(a)|set(b)))!=J(a)]
if bad: sys.exit('STOPPED, nothing written: changed since: %s'%bad[:5])
if what=='go':
    f=H+'all-waves-%s-%s.json'%(base,time.strftime('%Y%m%d-%H%M%S')); json.dump({'database':db,'changes':todo},open(f,'w',encoding='utf-8'),ensure_ascii=False,default=str); print('old values:',f)
want=J(before)
for c,i,a,b in todo:
    gone=[k for k in a if k not in b]; u={'$set':b,**({'$unset':{k:'' for k in gone}} if gone else {})}; mg.cmd(db,[('update',c),('updates',[{'q':{'_id':i},'u':u}])])
    want[c][i].update(J(b)); [want[c][i].pop(k) for k in gone]
print(len(todo),'rows written; read back right, nothing else changed:',J({c:{r['_id']:r for r in mg.find(db,c)} for c in names})==want)
