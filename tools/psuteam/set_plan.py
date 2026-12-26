"""What a mission needs to have Sega's own doors, laser fences, keys, terminals, floor switches, event spots, invisible walls and flags whole (PSU team, added 2026-12-25; design: psuteam/sets).
plan(name, rows) -> the "<mission> - Set" rows and the changes to the mission's own rows, checked block by block with set_solver.py. Writes nothing.
rows = {'mission','Blocks','Enemies','Doors','Boxes'} as the database holds them. Sega's side: psuteam/out/map.json and the quest cache (segalib.py)."""
import struct,collections,copy,functools,os,sys
import segalib as Q, set_solver as SV
from segalib import be,flags,near,MAP,ROWS,T,load
SEND=(5,9,10,17,20,22,31,51,53,64,6,4,43,44,39,49)           # what goes out raw now
ELSEWHERE={52:'SEED flower',54:'SEED core',55:'eraser refill',70:"AOTI's own turret",71:"AOTI's own trap",35:'boss',57:'vehicle pick-up',48:'party teleporter'}      # they raise flags, and are not sent here
STATE={20}                                                   # on while a scene of the script runs: never here
OWN={0:0,32:0,80:0,190:0,199:0,254:0}                        # numbers our server uses for itself (boxes there from the start, exits after a fight ...), or can't name (0)
FREE=range(160,190)
BOSS={(r['place'],r.get('map') or None):r['flag_defeat'] if r['flag_defeat']<0x100 else r['flag_end'] for r in Q.json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)),'..','..','sheets','bosses.json'),encoding='utf-8'))['rows']}
arena=lambda n,B:next((m for m in(None,B['map']) if (slug(n)+'-%d'%B['block'],m) in BOSS),False) is not False      # a boss's own place (a row can name the map it counts on)
fallflag=lambda n,B:next((BOSS[(slug(n)+'-%d'%B['block'],m)] for m in(B['map'],None) if (slug(n)+'-%d'%B['block'],m) in BOSS),None)
slug=lambda n:Q.re.sub('-+','-',''.join(c if c.isalnum() else '-' for c in n.lower())).strip('-')
def piece(kind,k): return 0xD6+kind if kind<5 else 0xDB+(kind-5)*2+k if kind<9 else 0xE3+(kind-9)*4+k      # table 8203C250 (ImportedMissions.PieceFlag)
pieces=lambda kind:1 if kind<5 else 2 if kind<9 else 4
# every flag list of a type: (offset, length); 'waits' are the ones a lock hangs on
LISTS={4:[(0xC,8),(0x1C,8)],5:[(0x1C,8),(0x2C,8)],6:[(0x20,8),(0x30,8)],9:[(0x2C,8),(0x3C,4)],10:[(0x14,8),(0x24,8)],17:[(0xC,8),(0x1C,8),(0x2C,8)],20:[(0xC,8)],22:[(0xC,8),(0x1C,8)],31:[(6,1),(8,8)],39:[(0x10,8),(0x20,8),(0x30,8)],43:[(0x20,8),(0x30,8),(0x40,8),(0x50,8),(0x60,8)],44:[(0x28,8),(0x38,8),(0x48,8),(0x58,8),(0x68,8)],49:[(0x1C,8),(0x2C,8)],51:[(0xC,8),(0x1C,8),(0x2C,8)],53:[(0x14,8),(0x24,8)],64:[(0xC,8),(0x1C,8)]}
MODEL={4:(3000,'>H'),5:(720,'B'),17:(800,'B'),20:(600,'>H'),22:(700,'B'),39:(970,'B'),43:(930,'>H'),44:(940,'>H'),49:(1531,'B')}
@functools.lru_cache(2000)
def script(s,zone,mp):
    """(flags the zone's script raises as one arrives, {flag: the routine that raises it later})"""
    d=load(s); R=d['scripts'].get(zone) or {}; big=s.startswith('full'); on=set(); later={}; U='unit_flag.on'
    names=lambda n:R[n][1].values() if n in R else ()
    def calls(n,seen):
        if n in seen: return seen
        seen.add(n)
        for x in names(n):
            if x in R: calls(x,seen)
        return seen
    def raised(n):
        """unit_flag.on(map, flag) with plain numbers: push map (or the current one), push flag, call"""
        w,l=R[n]; out=[]
        for a,x in l.items():
            a=int(a)
            if x in(U,'unit_flag.delay_on') and a>=3 and a<=len(w) and w[a-3]==2 and w[a-1] in(0x4C,0x60):
                f=w[a-2]; m=w[a-4] if a>=5 and w[a-5]==2 else None
                if isinstance(f,int) and f<256 and (m is None or m==mp or m>9999 or m<0): out.append(f)
        for i in range(2,len(w)-1):
            if w[i]==0x61 and w[i+1]==143 and w[i-2]==2 and w[i-1]<256: out.append(w[i-1])
        return out
    first=set()
    for n in('EVENT.entr_unit','EVENT.entr_unit%04d'%mp): first|=calls(n,set()) if n in R else set()
    skip=lambda n:n.startswith(('lwDbg','cw_Dbg','ltDbg','SELECT','lw_Debug','lwDebug'))
    for n in R:
        if skip(n): continue
        for f in raised(n):
            if n in first: on.add(f)
            elif '%04d'%mp in n or not Q.re.search(r'\d{4}',n): later.setdefault(f,n)
    return on,later
def turned(t,p):
    """the settings as the game itself completes them: a key's flag and a terminal's pieces come from its table"""
    p=bytearray(p)
    if t==31 and p[0]<13: struct.pack_into('>H',p,6,piece(p[0],p[1]))
    if t==22 and p[2]<13:
        n=pieces(p[2]); struct.pack_into('>4H',p,0xC,*([piece(p[2],k) for k in range(n)]+[0xFFFF]*(4-n)))
    return bytes(p)
def renamed(t,p,R):
    p=bytearray(p)
    for at,n in LISTS.get(t,[]):
        for k in range(n):
            f,=struct.unpack_from('>H',p,at+2*k)
            if f!=0xFFFF and f&0xFFF in R: struct.pack_into('>H',p,at+2*k,f&0xF000|R[f&0xFFF])
    return bytes(p)
def rise(t,p): return SV.lst(p,*{5:(0x2C,8),9:(0x3C,4),22:(0x1C,8),31:(6,1),51:(0x1C,8),43:(0x40,8),44:(0x48,8)}[t]) if t in(5,9,22,31,51,43,44) else []
def locks(t,p):
    """[(flags, mode)] this object needs before it works or opens"""
    if t==20: return [(SV.lst(p,0xC),p[5])]
    if t==17: return [(SV.lst(p,0xC),p[8])]
    if t==5: return [(SV.lst(p,0x1C),p[0x19])]
    if t==9: return [(SV.lst(p,0x2C),p[0x1C])]
    if t==22: return [(SV.lst(p,0xC),1)]
    if t==31: return [(SV.lst(p,8),p[2])]
    if t==51: return [(SV.lst(p,0xC),p[0])]
    if t==10: return [([(f^0x1000) for f in SV.lst(p,0x14)],0),(SV.lst(p,0x24),p[0x11])]
    return []
TRAPS_=(39,43,44,49); APPEAR={39:(0x20,0xD),43:(0x20,0x1C),44:(0x28,0x24),49:(0x1C,1)}; GONE={39:(0x30,0xE),43:(0x30,0x1D),44:(0x38,0x25),49:(0x2C,2)}; NAMES_={39:'bad ground',43:'turret',44:'trap',49:'checkpoint'}
def appears(t,p,F,start):
    """does it come out at some time: F = every flag that is ever on"""
    at,md=APPEAR[t]; l=SV.lst(p,at)
    return not l or (all if p[md] else any)(f in F if f<0x1000 else f&0xFFF not in start for f in l)
def ground_notes(O,r,b,E,D,X):
    """what lies in bad ground that nothing here makes pure again"""
    Z=[o for o in O if o[1]==39 and not SV.met(SV.lst(o[4],0x10),o[4][0xC],r['flags'],False)]; out=[]
    if Z: out.append('%d of %d places of bad ground stay bad: what makes them pure (the SEED core) is not there yet'%(len(Z),sum(o[1]==39 for o in O)))
    for o in Z:
        R=30*SV.f32(o[4],4); on=[n for n,x,z in [(e['_id'],e['x'],e['z']) for e in E]+[(d['_id'],d['x'],d['z']) for d in D]+[('%s (%d, %d)'%({22:'terminal',31:'key',5:'floor switch'}[q[1]],q[2][0],q[2][2]),q[2][0],q[2][2]) for q in O if q[1] in(22,31,5)] if (x-o[2][0])**2+(z-o[2][2])**2<R*R]
        if on: out.append('bad ground at (%d, %d) lies under %s'%(o[2][0],o[2][2],', '.join(on)))
    return out
SHOWS={4:[0xC],6:[0x20],64:[0xC],53:[0x14]}      # only to look at: their flags are never forced on
def plan(n,rows):
    P={'mission':n,'set':[],'changes':[],'notes':[],'hand':[],'open':[],'left':[],'blocks':{},'solved':{},'status':'','why':[]}; note=lambda b,*x:P['notes'].append((b,' '.join(map(str,x)))); v=MAP.get(n)
    if not v or not v.get('source') or v['score'][0]<v['score'][1]*.9: P['status']='no original'; P['why'].append((0,"no quest file of Sega's to go by")); return P
    s=v['source']; m=rows['mission']; keys=copy.deepcopy(m.get('keys') or []); fences=copy.deepcopy(m.get('fences') or []); kept=dict(keys=[],fences=[]); BL=sorted(rows['Blocks'],key=lambda b:b['block']); warps=load(s)['warps']
    def change(coll,i,old,new):
        old={k:old[k] for k in new if k in old}
        if any(old.get(k)!=x and not(k not in old and x in('',None,0)) for k,x in new.items()): P['changes'].append((coll,i,old,{k:x for k,x in new.items() if old.get(k)!=x or k not in old}))
    fightblocks=[b['block'] for b in BL if any(e['block']==b['block'] for e in rows['Enemies']) or arena(n,b)]; last=max(fightblocks) if fightblocks else 0
    for B in BL:
        b=B['block']; bl=v['blocks'].get(str(b)); mine=lambda l:[x for x in l if x.get('block')==b]; own={'enemies':mine(rows['Enemies']),'doors':mine(rows['Doors']),'boxes':[x for x in rows['Boxes'] if x['place'].rsplit('-',1)[1]==str(b)],'keys':mine(keys),'fences':mine(fences),'things':mine(m.get('objects') or [])}
        def keep(): kept['keys']+=own['keys']; kept['fences']+=own['fences']
        if not bl or bl['map']!=B['map']: P['hand'].append((b,'its map is another one now')); keep(); continue
        if not bl['sega']: note(b,"not in Sega's quest: stays as it is"); keep(); continue
        if arena(n,B):
            note(b,"a boss's own arena: stays as it is"); keep(); c0=len(P['set']); trapblock(P,n,s,v,B,rows)
            if len(P['set'])>c0: P['set'][-1].pop('only'); note(b,'only its turrets and traps come in, until the boss falls')
            continue
        k=bl['sega']; zone,mp=k.split(','); S=Q.objs(s,k); G=Q.groups(s,k); have=ROWS.get(B['map']) or {}; arrive,later=script(s,zone,int(mp))
        # numbers of Sega's that mean something else to our server get another one
        used={f&0xFFF for t,c,pos,rot,p,raw in S if p for at,x in LISTS.get(t,{12:[(0x10,8),(0x20,8),(0x30,8),(0x40,1)],14:[(0x1C,8),(0x2C,8),(0x3C,8),(0x4C,8)],27:[(0x5C,8)]}.get(t,[])) if at+2*x<=len(p) for f in SV.lst(p,at,x)}|{g[a]&0xFFF for g in G.values() for a in('wait','clear','end') if g[a] is not None}
        free=iter(f for f in FREE if f not in used); R={f:next(free) for f in sorted(used&set(OWN))}; re_=lambda f:None if f is None else f&0xF000|R.get(f&0xFFF,f&0xFFF)
        # a boss played by a stand-in fight ("b5-boss"): it raises what the boss's fall raised (+6), and its end (+8) is the same
        fall=None; gate=next((o for o in S if o[0]==35 and o[4]),None); stand=next((e['_id'] for e in own['enemies'] if e['_id'].endswith('-boss')),None)
        if gate and stand:
            f6,f8=struct.unpack_from('>2H',gate[4],6)
            if f6!=0xFFFF and f6<0x100: fall=R.get(f6,f6)
            if fall is not None and f8!=0xFFFF and f8<0x100: R[f8]=fall
        if R: note(b,"Sega's flags %s are numbered %s here"%(list(R),list(R.values())))
        start={R.get(f,f) for f in arrive&(used|{30,33})}-STATE; later={R.get(f,f):x for f,x in later.items()}
        # Sega's objects
        O=[]; gone=[]
        for t,c,pos,rot,p,raw in S:
            if t not in SEND or p is None: continue
            p=renamed(t,turned(t,p),R)
            if t in MODEL:
                base,f=MODEL[t]; mod=struct.unpack_from(f,p,0)[0]
                if str(base+mod) not in have and not(t==5 and mod>9): gone.append((t,pos,p)); note(b,'%s at (%d, %d): its model %d is not in the map, left out'%(T[str(t)]['name'].split(' (')[0],pos[0],pos[2],base+mod)); continue
            if t==31 and '710' not in have: gone.append((t,pos,p)); note(b,'key at (%d, %d): no key model in the map, left out'%(pos[0],pos[2])); continue
            if t==4 and any(o['kind']=='scenery' and near(pos,o['x'],o['z'],1.5) for o in own['things']): continue
            if t==49 and any(o['kind']=='checkpoint' and near(pos,o['x'],o['z'],2) for o in own['things']) and SV.met(SV.lst(p,0x1C),p[1],start): continue      # ours stands there and is the same: only one that comes out later goes raw
            O.append([c,t,pos,rot,p,None])
        # a fence is a chain of posts: one missing post and its walls are gone too
        # own rows Sega's take the place of
        SD=[o for o in S if o[0]==20]; out=[]
        for d in own['doors']:
            if d['kind']!='door': continue
            if any(near(o[2],d['x'],d['z'],2) for o in SD): out.append(d)
            else: P['hand'].append((b,'door %s stands where Sega has none'%d['_id']))
        for x in own['keys']:
            if not any(o[0]==31 and near(o[2],x['x'],x['z'],2) for o in S): P['hand'].append((b,'key %s is not Sega\'s'%x['id'])); kept['keys'].append(x)
        for x in own['fences']:
            if not any(o[0]==17 and (near(o[2],x['x'],x['z'],2) or near(o[2],x['x2'],x['z2'],2)) for o in S): P['hand'].append((b,'fence %s is not Sega\'s'%x['id'])); kept['fences'].append(x)
        # fights
        E=copy.deepcopy(own['enemies']); left=dict(G)
        for e in E:
            gn=next((q for q,g in left.items() if near(g['pos'],e['x'],e['z'])),None)
            if gn is None:
                if not e['_id'].endswith('-boss'): P['hand'].append((b,'fight %s is not where Sega has one'%e['_id']))
                elif e['_id']==stand and fall is not None: new={'raisesFlag':fall}; e['_old']={q:e[q] for q in new if q in e}; e.update(new); e['_new']=new
                continue
            g=left.pop(gn); new={}; w=re_(g['wait']); c=re_(g['clear']); x=re_(g['end'])
            if w is not None and w<0x1000 and w not in start: new['waitsFlag']=w
            elif w is not None and w>=0x1000: note(b,'%s waits until flag %d is off: it is there from the start'%(e['_id'],w&0xFFF))
            if not 'waitsFlag' in new and e.get('waitsFlag'): new['waitsFlag']=0
            if c is not None: new['raisesFlag']=c
            if x is not None and x<0x1000: new['endsFlag']=x
            if e.get('fromBox'): new['fromBox']=''
            e['_old']={q:e[q] for q in new if q in e}; e.update(new); e['_new']=new
        # boxes
        X=copy.deepcopy(own['boxes']); SB=[(o[2],o[4]) for o in S if o[0]==12]
        for x in X:
            q=next((q for q in SB if near(q[0],x['x'],x['z'])),None)
            if q is None: continue
            SB.remove(q); p=q[1]; wt=[re_(f) for f in SV.lst(p,0x10)]; w=[f for f in wt if f<0x1000 and f not in start]; r=[re_(f) for f in SV.lst(p,0x20)]; br=[re_(f) for f in SV.lst(p,0x40,1)]; new={}
            if any(f>=0x1000 and f&0xFFF in start for f in wt): note(b,'box %s is only in the offline game: stays'%x['_id'])
            elif w and p[0xC]!=1 and len(w)<len([f for f in wt if f<0x1000]): pass      # any of them, and one is on from the start
            elif w:
                new['waitsFlag']=w[0]
                if len(w)>1: note(b,'box %s waits for %s: only the first is kept'%(x['_id'],w))
            if r:
                a=next((f for f in r if 0<f<0x100),None)
                if a: new['raisesFlag']=a
                if [f for f in r if f!=a]: new['alsoFlags']=[f for f in r if f!=a]
            if br and br[0]<0x1000 and br[0] not in start: new['breakableAt']=br[0]
            x['_old']={q_:x[q_] for q_ in new if q_ in x}; x.update(new); x['_new']=new
        # pads and ways on
        D=[copy.deepcopy(d) for d in own['doors'] if d['kind']!='door' or d not in out]
        for d in D:
            new={}
            if d['kind']=='warp':
                q=next((o for o in S if o[0]==14 and near(o[2],d['x'],d['z'])),None)
                if q is None: continue
                p=q[4]; r=[re_(f) for f in SV.lst(p,0x4C)]
                for key,at in(('waitsFlag',0x1C),('worksFlag',0x3C)):      # there only once it is on; there, but dark until it is on
                    w=[f for f in(re_(f) for f in SV.lst(p,at)) if f<0x1000 and f not in start]
                    if w: new[key]=w[0]
                    if len(w)>1: note(b,'pad %s waits for %s: only the first is kept'%(d['_id'],w))
                if d.get('waitsFlag') and new.get('worksFlag')==d['waitsFlag'] and 'waitsFlag' not in new: new['waitsFlag']=0
                if r and r[0]<0x100: new['raisesFlag']=r[0]
            elif d['kind'] in('next','end'):
                q=next((o for o in S if o[0]==27 and near(o[2],d['x'],d['z'],2)),None)
                if q is None and d['kind']=='end': q=leave(S,own['doors'],B,warps,zone,mp); moved=q is not None
                else: moved=False
                if q is None: note(b,'way on %s stays at (%d, %d): Sega has no door there'%(d['_id'],d['x'],d['z'])); continue
                p=q[4]; w=[re_(f) for f in SV.lst(p,0x5C)]; pos=[f for f in w if f<0x1000 and f not in start]
                if pos: new['afterFlags']=pos; new['afterFight']=''
                if len(pos)>1 and p[5]==0: new['afterAny']=True
                if moved: new.update(x=float(q[2][0]),y=float(q[2][1]),z=float(q[2][2]),facing=float(q[3][1]),afterFight='',segaBox=[round(x,4) for x in struct.unpack_from('>20f',p,0xC)]); d['_moved']=(d['x'],d['z'])
            d['_old']={q_:d[q_] for q_ in new if q_ in d}; d.update(new); d['_new']=new
        # an event spot matters only if something waits for what it raises; a caption only if it has words
        texts=captions(s,zone,int(mp)); O2=[]
        for o in O:
            if o[1]==53:
                w=texts.get(o[4][0x10])
                if not w or not any(d['kind'] in('end','start') and near(o[2],d['x'],d['z'],80) for d in D): continue      # Sega's words are all "To <city>": only at a door of ours that leads there
                o[5]=w
            O2.append(o)
        O=O2
        def waited(): return {f&0xFFF for c,t,pos,rot,p,w in O for l,md in locks(t,p) for f in l if f<0x1000}|{int(e[q]) for e in E for q in('waitsFlag','endsFlag') if e.get(q)}|{int(x[q]) for x in X for q in('waitsFlag','breakableAt') if x.get(q)}|{int(d[q]) for d in D for q in('waitsFlag','worksFlag') if d.get(q)}|{int(f) for d in D for f in d.get('afterFlags') or []}
        while True:
            W=waited(); N=[o for o in O if o[1]!=9 or any(f<0x1000 and f in W for f in rise(9,o[4]))]
            if len(N)==len(O): break
            O=N
        for o in O:
            if o[1]==5 and o[4][3]==1 and any(f in W for f in rise(5,o[4])): p=bytearray(o[4]); p[3]=0; o[4]=bytes(p); note(b,'floor switch (%d, %d) goes off again when one steps off it: here it stays on, so one player can go on alone'%(o[2][0],o[2][2]))
        block={'map':B['map'],'start':(B['x'],B.get('y') or 0,B['z']),'arrivals':[(d['arriveX'],d.get('arriveY') or 0,d['arriveZ']) for d in rows['Doors'] if d['kind']=='back' and d['block']==b+1 and (d.get('arriveX') or d.get('arriveZ'))],'enemies':E,'boxes':X,'doors':D,'objects':[(o[1],o[2],o[3],o[4]) for o in O],'flags':set(start)}
        before=SV.solve(dict(block,doors=own['doors'],enemies=own['enemies'],boxes=own['boxes'],objects=[],flags=set())) if SV.SG.ground(B['map']) else None
        # flags nobody can raise here: on from the start
        def why(f):
            for t,c,pos,rot,p,raw in S:
                if t in ELSEWHERE and p is None: continue
                if t in ELSEWHERE and T.get(str(t),{}).get('raises') and f in [re_(x) for x in flags(t,p,'raises')]: return 'raised by a %s, which is not there yet'%ELSEWHERE[t]
                if t in(70,71): 
                    q=bytes.fromhex(raw['raw']); q=struct.unpack_from('<%dH'%(len(q)//2),q); 
                    if f in q[(0x4C if t==70 else 0x58)//2:]: return "raised by %s, which the beta has not"%ELSEWHERE[t]
            if any(f in rise(t,p) for t,pos,p in gone): return 'its key, terminal or switch has no model in this map'
            if f in later: return "raised by Sega's script (%s)"%later[f]
            if f in STATE: return 'on only while a scene plays'
            return 'nothing in Sega\'s file raises it'
        def lack(state):
            """flags needed and not on: of everything that never came, and of what stands shut"""
            F=state['flags']; need=set()
            def add(l,md):
                miss=[f for f in l if f<0x1000 and f not in F]
                if l and miss and not SV.met(l,md,F): need.update(miss if md else miss[:1] if all(f in F or f in STATE for f in miss[1:]) else miss)
            for t in state['never']:
                if not t.opt: add(t.waits,t.mode)
            for c,t,pos,rot,p,w in O:
                for l,md in locks(t,p): add(l,md)
            for d in D: add([int(f) for f in d.get('afterFlags') or []],0 if d.get('afterAny') else 1)
            return need
        opened={}; r=SV.solve(block); can=set()
        def raisable(F):
            """without looking at the map: flags that could come on"""
            F=set(F); T_=SV.things(block); go=True
            while go:
                go=False
                for t in T_:
                    if SV.met(t.waits,t.mode,F):
                        for f in t.raises:
                            if (f<0x1000 or f>>12==2) and f&0xFFF not in F: F.add(f&0xFFF); go=True
            return F
        can=raisable(block['flags'])
        for d in D:      # a way on that comes out after a fight of ours keeps to it when nothing here raises what Sega's waits for
            if d.get('afterFlags') and d.get('_old',{}).get('afterFight') and any(f not in can for f in d['afterFlags']) and any(e['_id']==d['_old']['afterFight'] for e in E):
                d.update(next(o for o in own['doors'] if o['_id']==d['_id'])); [d.pop(x,None) for x in('afterFlags','afterAny','segaBox','_moved')]; d['_new']={}; d['_old']={}; note(b,'way on %s comes out after %s as before'%(d['_id'],d['afterFight'])); r=SV.solve(block)
        for _ in range(40):
            need=lack(r)-STATE
            if not need: break
            can=raisable(block['flags']); hard=sorted(f for f in need if f not in can)
            # first what nothing raises; then, one at a time, what can't be reached
            if hard:
                roots=[f for f in hard if not any(f in [x&0xFFF for x in t.raises] for t in r['never'])] or hard
                plain=[x for x in X if int(x.get('waitsFlag') or 0) in roots and x.get('_new',{}).get('waitsFlag')]
                if plain:      # boxes nothing here brings out stay as they are today: there from the start, or after the boss
                    for f in sorted({x['waitsFlag'] for x in plain}): note(b,'%d boxes wait for flag %d (%s): they stay as before'%(sum(x['waitsFlag']==f for x in plain),f,why(f)))
                    for x in plain: x.pop('waitsFlag'); x['_new'].pop('waitsFlag'); x['_old'].pop('waitsFlag',None)
                    r=SV.solve(block); continue
                for f in roots: opened[f]=why(f)
            else:
                f=sorted(need)[0]; opened[f]="what raises it can't be reached: "+', '.join(t.name for t in r['never'] if f in t.raises)
            block['flags']=set(start)|set(opened); r=SV.solve(block)
        # a way out moved to Sega's door that can't be reached goes back to where it was
        kind=lambda i:next(d['kind'] for d in D if d['_id']==i)
        def blocked(r):
            """what the mission can't do without: every way on, for who fights here and for who comes late or back, and the last block's fights"""
            bad=[i for i,(ok,w,f) in r['ways'].items() if kind(i) in('next','end') and (not ok or not r['late'].get(i,True))]+[i for pos,w in r['back'] for i,ok in w.items() if not ok]+['fight '+t.name for t in r['never'] if t.kind=='fight']
            base=set() if not before else {i for i,(ok,w,f) in before['ways'].items() if not ok and not next(d for d in D if d['_id']==i).get('_moved')}|{'fight '+t.name for t in before['never']}|{i for pos,w in before['back'] for i,ok in w.items() if not ok}
            return [i for i in bad if i not in base]
        for d in D:
            if d.get('_moved') and r['floor'] and d['_id'] in blocked(r):
                for q_ in('segaBox',): d.pop(q_,None)
                d.update(next(o for o in own['doors'] if o['_id']==d['_id'])); d.pop('_moved'); d['_new']={}; d['_old']={}; d.pop('afterFlags',None); note(b,"way on %s stays where it is: Sega's door out can't be reached here"%d['_id']); r=SV.solve(block)
        # what still shuts us in or out is left out: our start, or our way through the blocks, is not Sega's
        while r['floor'] and blocked(r):
            best=None; now=len(blocked(r))
            for i,o in enumerate(O):
                nm='%s (%d, %d)'%({20:'door',10:'wall',17:'fence'}.get(o[1],''),o[2][0],o[2][2])
                if o[1] not in(10,17,20) or nm not in r['shut']: continue
                L_=[x for k_,x in enumerate(O) if k_!=i]; q=SV.solve(dict(block,objects=[(x[1],x[2],x[3],x[4]) for x in L_])); m_=len(blocked(q))
                if best is None or m_<best[0]: best=(m_,nm,L_,q)
            if best is None or best[0]>=now:
                both=[o for o in O if not(o[1] in(10,17,20) and '%s (%d, %d)'%({20:'door',10:'wall',17:'fence'}[o[1]],o[2][0],o[2][2]) in r['shut'])]; q=SV.solve(dict(block,objects=[(x[1],x[2],x[3],x[4]) for x in both]))
                if len(both)==len(O) or len(blocked(q))>=now: break
                best=(len(blocked(q)),', '.join(r['shut']),both,q)
            O[:]=best[2]; block['objects']=[(x[1],x[2],x[3],x[4]) for x in O]; r=best[3]; P['left'].append((b,best[1]))
        # locks opened only because of what is gone now stay locks
        for f in sorted(opened):
            if "can't be reached" not in opened[f]: continue
            block['flags']=set(start)|set(opened)-{f}; q=SV.solve(block)
            if not blocked(q) and not(lack(q)-STATE): del opened[f]; r=q
        block['flags']=set(start)|set(opened); r=SV.solve(block)
        for f,x in sorted(opened.items()): P['open'].append((b,f,x))
        # the way out must still come after the fight it came after
        for d in D:
            if d.get('_moved'):
                fight=(d['_old'].get('afterFight') or ''); e=next((e for e in E if e['_id']==fight),None)
                if e is not None:
                    q=SV.solve(block,without=(fight,)) 
                    if q['ways'].get(d['_id'],(False,))[0]:
                        c=e.get('raisesFlag')
                        if not c or c>=0x100: c=next(free); e['raisesFlag']=c; e.setdefault('_old',{}).setdefault('raisesFlag',next(x for x in own['enemies'] if x['_id']==fight).get('raisesFlag',0)); e.setdefault('_new',{})['raisesFlag']=c
                        d['afterFlags']=d['_new']['afterFlags']=sorted(set(d.get('afterFlags') or [])|{c}); note(b,'the way out waits for %s as before'%fight); r=SV.solve(block)
        idle=[o for o in O if o[1] in TRAPS_ and not appears(o[1],o[4],r['flags'],start)]      # traps, bad ground and checkpoints that would never come out
        if idle:
            for o in idle: note(b,'%s at (%d, %d) waits for flag %s, which nothing raises here (%s): left out'%(NAMES_[o[1]],o[2][0],o[2][2],SV.lst(o[4],APPEAR[o[1]][0]),'; '.join(sorted({why(f&0xFFF) for f in SV.lst(o[4],APPEAR[o[1]][0])}))))
            O[:]=[o for o in O if not any(o is x for x in idle)]; block['objects']=[(x[1],x[2],x[3],x[4]) for x in O]; r=SV.solve(block)
        for x in ground_notes(O,r,b,E,D,X): note(b,x)
        was=set(t.name for t in before['never']) if before else set()
        if not r['floor']: note(b,'the map has no floor to read: only the flags were checked')
        for i in blocked(r):
            if i.startswith('fight ') and b!=last: note(b,"%s can't be reached"%i)
            else: P['why'].append((b,"%s can't be reached%s; shut: %s"%(i,' at the end of the mission, which would not be cleared' if i.startswith('fight ') else '',', '.join(r['shut']) or 'nothing')))
        for t in r['never']:
            if t.name in was: note(b,'%s was not reachable by the floor before either'%t.name)
            elif t.kind!='fight' and not t.opt: note(b,"%s can't be reached"%t.name)
        for x in(x for l in r['done'] for x in l if x.startswith('shuts: ')): note(b,'while it is played it '+x)
        P['solved'][b]=r; P['blocks'][b]={'sega':k,'objects':O,'rows':(E,X,D),'open':dict(opened),'start':sorted(start),'block':block}
        # what to write
        for e in E:
            if e.get('_new'): P['changes'].append((n+' - Enemies',e['_id'],e['_old'],e['_new']))
        for x in X:
            if x.get('_new'): P['changes'].append(('BOX '+n,x['_id'],x['_old'],x['_new']))
        for d in D:
            if d.get('_new'): P['changes'].append((n+' - Doors',d['_id'],d['_old'],d['_new']))
        for d in out: P['changes'].append((n+' - Doors',d['_id'],d,None))
        if O or opened: P['set'].append({'_id':'block-%d'%b,'block':b,'map':B['map'],'source':'%s zone %s map %s'%(s,zone,mp),'flags':sorted(block['flags']),'objects':[[o[0],o[1]]+[round(float(x),4) for x in list(o[2])+list(o[3])]+[o[4].hex()]+([o[5]] if o[5] else []) for o in O]})
    for a in('keys','fences'):
        if (m.get(a) or [])!=kept[a]: P['changes'].append(('Missions',n,{a:m.get(a)},{a:kept[a]}))
    P['changes']=[c for c in P['changes'] if c[3] is None or {k:c[2].get(k) for k in c[3]}!=c[3]]
    P['status']='changed by hand' if P['hand'] else 'not ready' if P['why'] else 'nothing to bring' if not P['set'] and not P['changes'] else 'ready, open locks' if P['open'] or P['left'] else 'ready'
    return P
def traps(n,rows):
    """only the turrets, traps, bad ground and late checkpoints, beside the mission's own doors, keys and fights as they are now (mission_sets.py --only traps; added 2026-12-25). A flag of theirs keeps to the numbers our
    server uses for nothing else (160 to 189). why: a switch, terminal, key or spot of Sega's works one of them, so that mission wants the whole list."""
    P={'mission':n,'set':[],'changes':[],'notes':[],'hand':[],'open':[],'left':[],'blocks':{},'solved':{},'status':'','why':[]}; note=lambda b,*x:P['notes'].append((b,' '.join(map(str,x)))); v=MAP.get(n)
    if not v or not v.get('source') or v['score'][0]<v['score'][1]*.9: P['status']='no original'; P['why'].append((0,"no quest file of Sega's to go by")); return P
    for B in sorted(rows['Blocks'],key=lambda b:b['block']):
        bl=v['blocks'].get(str(B['block']))
        if not bl or bl['map']!=B['map']: P['hand'].append((B['block'],'its map is another one now')); continue
        if bl['sega']: trapblock(P,n,v['source'],v,B,rows)
    P['status']='changed by hand' if P['hand'] else 'nothing to bring' if not P['set'] else 'wants the whole list' if P['why'] else 'ready'
    return P
def trapblock(P,n,s,v,B,rows):
    """traps() for one block: its row of the list and the flags our own fights, boxes and pads raise for it go into P"""
    m=rows['mission']; b=B['block']; bl=v['blocks'][str(b)]; mine=lambda l:[x for x in l if x.get('block')==b]; note=lambda b,*x:P['notes'].append((b,' '.join(map(str,x)))); boss=fallflag(n,B)
    if 1:
        k=bl['sega']; zone,mp=k.split(','); S=Q.objs(s,k); G=Q.groups(s,k); have=ROWS.get(B['map']) or {}; start,later=script(s,zone,int(mp)); start=set(start)|{30,33}
        E=copy.deepcopy(mine(rows['Enemies'])); X=copy.deepcopy([x for x in rows['Boxes'] if x['place'].rsplit('-',1)[1]==str(b)]); D=copy.deepcopy(mine(rows['Doors'])); own=mine(m.get('objects') or []); O=[]
        for t,c,pos,rot,p,raw in S:
            if t in(70,71): note(b,"%s at (%d, %d): the beta has none, left out"%(ELSEWHERE[t],pos[0],pos[2]))
            if t not in TRAPS_ or p is None: continue
            base,f=MODEL[t]; mod=struct.unpack_from(f,p,0)[0]
            if str(base+mod) not in have: note(b,'%s at (%d, %d): its model %d is not in the map, left out'%(NAMES_[t],pos[0],pos[2],base+mod)); continue
            if t==49 and any(o['kind']=='checkpoint' and near(pos,o['x'],o['z'],2) for o in own) and SV.met(SV.lst(p,0x1C),p[1],start): continue
            O.append([c,t,pos,rot,p])
        if not O: return
        RISE={43:(0x40,8),44:(0x48,8)}; heeds=lambda o:[f for at,q in LISTS[o[1]] if (at,q)!=RISE.get(o[1]) for f in SV.lst(o[4],at,q)]
        # who raises what they heed: our own fights, boxes and pads that stand where Sega's do, one another, or the arrival; what a switch, terminal, key, spot or door's script raises needs those too
        by={}
        for e in E:
            g=next((g for g in G.values() if near(g['pos'],e['x'],e['z'])),None)
            if g and g['clear'] is not None: by.setdefault(g['clear'],[]).append(('fight',e))
        for t,c,pos,rot,p,raw in S:
            if t==12:
                x=next((x for x in X if near(pos,x['x'],x['z'])),None)
                for f in SV.lst(p,0x20): by.setdefault(f,[]).append(('box',x) if x else ('box that is not here',None))
            if t==14:
                d=next((d for d in D if d['kind']=='warp' and near(pos,d['x'],d['z'])),None)
                for f in SV.lst(p,0x4C): by.setdefault(f,[]).append(('pad',d) if d else ('pad that is not here',None))
            if t in(5,9,22,31,51):
                for f in rise(t,turned(t,p)): by.setdefault(f,[]).append(({5:'floor switch',9:'event spot',22:'terminal',31:'key',51:'scan spot'}[t]+' (%d, %d)'%(pos[0],pos[2]),0))
        for o in O:
            for f in SV.lst(o[4],*RISE[o[1]]) if o[1] in RISE else []: by.setdefault(f,[]).append(('trap',o))
        if boss:      # the boss's fall: 199 in Sega's arenas (waited for by what goes and comes with it, raised by no object), and the gate's own flags; our gate raises one
            for f in {199}|{f for o in S if o[0]==35 and o[4] for f in struct.unpack_from('>2H',o[4],6) if f<0x100}: by[f]=[('boss',{'_id':'the boss','raisesFlag':boss})]
        while True:      # one that would never come out is left out, and what it raises with it
            F=start|{f for f,l in by.items() if any(x for k_,x in l)}|{f for f,l in by.items() if any(x==0 for k_,x in l)}
            N_=[o for o in O if appears(o[1],o[4],F,start)]
            for o in O:
                if not any(o is q for q in N_): note(b,'%s at (%d, %d) waits for flag %s, which nothing raises here: left out'%(NAMES_[o[1]],o[2][0],o[2][2],SV.lst(o[4],APPEAR[o[1]][0])))
            if len(N_)==len(O): break
            O=N_; by={f:[(k_,x) for k_,x in l if k_!='trap' or any(x is q for q in O)] for f,l in by.items()}
        H={f&0xFFF for o in O for f in heeds(o)}
        whole=sorted({'%s works %s'%(k_,', '.join(sorted({NAMES_[o[1]] for o in O if f in [q&0xFFF for q in heeds(o)]}))) for f in H-start for k_,x in by.get(f,[]) if x==0})
        for w in whole: P['why'].append((b,w))
        # numbers
        free=iter(FREE); R={}; on=set()
        for f in sorted(H):
            l=[x for x in by.get(f,[]) if x[1]]
            if f in start: R[f]=next(free); on.add(R[f]); continue
            if not l: R[f]=next(free); continue      # never on: it stays as nothing had happened
            old=next((int(x['raisesFlag']) for k_,x in l if k_ in('fight','box','pad','boss') and x.get('raisesFlag')),0); R[f]=old or next(free)
        for f in sorted(H-start):
            for k_,x in by.get(f,[]):
                if k_ not in('fight','box','pad') or not x: continue
                if not x.get('raisesFlag'): x.setdefault('_old',{q:x[q] for q in('raisesFlag',) if q in x}); x['raisesFlag']=R[f]; x.setdefault('_new',{})['raisesFlag']=R[f]
                elif x['raisesFlag']!=R[f]:
                    if k_!='box': P['why'].append((b,'%s would have to raise two flags'%x['_id'])); continue
                    x.setdefault('_old',{q:x[q] for q in('raisesFlag','alsoFlags') if q in x}); x['alsoFlags']=x.setdefault('_new',{})['alsoFlags']=sorted(set(x.get('alsoFlags') or [])|{R[f]})
        for o in O:
            p=bytearray(o[4])
            for at,q in LISTS[o[1]]:
                l=[(f&0xF000|R[f&0xFFF]) for f in SV.lst(p,at,q) if f&0xFFF in R and (at,q)!=RISE.get(o[1]) or f&0xFFF in H]; struct.pack_into('>%dH'%q,p,at,*(l+[0xFFFF]*(q-len(l))))
            o[4]=bytes(p)
        r={'flags':on|{x['raisesFlag'] for l in(E,X,D) for x in l if x.get('raisesFlag')}}
        for x in ground_notes([o+[None] for o in O],r,b,E,D,X): note(b,x)
        for coll,l in((n+' - Enemies',E),('BOX '+n,X),(n+' - Doors',D)):
            for x in l:
                if x.get('_new'): P['changes'].append((coll,x['_id'],x['_old'],x['_new']))
        if O: P['set'].append({'_id':'block-%d'%b,'block':b,'map':B['map'],'source':'%s zone %s map %s'%(s,zone,mp),'only':'traps','flags':sorted(on),'objects':[[o[0],o[1]]+[round(float(x),4) for x in list(o[2])+list(o[3])]+[o[4].hex()] for o in O]})
def leave(S,own,B,warps,zone,mp):
    """Sega's door out of the last block: one that leads out of the quest or nowhere, away from where one comes in and from our other doors"""
    L=[]
    for o in S:
        if o[0]!=27: continue
        num=struct.unpack_from('>H',o[4])[0]; w=next((w['to'] for w in warps if w['from']['map']==int(mp) and w['from']['n']==num),None)
        if w is not None and w['quest']=='this' and not(w['map']==0 and num): continue
        if (o[2][0]-B['x'])**2+(o[2][2]-B['z'])**2<200**2 or any(d['kind'] in('back','start','next') and near(o[2],d['x'],d['z'],60) for d in own): continue
        L.append(o)
    return L[0] if len(L)==1 else None
@functools.lru_cache(2000)
def captions(s,zone,mp):
    """{board number: its words} the arrival script gives out: obj.set_caption(text, slot); -1 = none"""
    d=load(s); R=d['scripts'].get(zone) or {}; w,l=R.get('EVENT.entr_unit%04d'%mp,([],{})); T_=d['ztexts'].get(zone) or []; out={}
    for a,x in l.items():
        a=int(a)
        if x=='obj.set_caption' and a>=5 and w[a-5]==2 and w[a-3]==2 and 0<w[a-4]<len(T_): out[w[a-2]]=' '.join(T_[w[a-4]].split())
    return out
