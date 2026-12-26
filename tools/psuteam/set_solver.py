"""Can a mission still be played to its end once Sega's own doors, fences, keys, terminals, switches, spots and flags are in it? (PSU team, added 2026-12-25)
solve(block) plays one block on paper: from the flags at arrival, again and again until nothing changes: which fights come, which boxes can be broken, which keys, terminals, switches, spots and pads can be
reached and used, which doors, fences and walls open. "Reached" is measured on the map's own floor (set_geometry.py). Reads nothing but maps.
A flag list: n = on, 0x1000 + n = off, FFFF empty; mode 0 any, 1 all (types/TYPES.md)."""
import struct,math,collections
import set_geometry as SG
KEYUSED,KINDS=243,13
WALL=.5      # a wall's half width as a share of its number
def lst(p,at,n=8): return [x for x in struct.unpack_from('>%dH'%n,p,at) if x!=0xFFFF]
def met(l,mode,F,empty=True):
    if not l: return empty
    t=[(f in F) if f<0x1000 else (f&0xFFF) not in F for f in l]; return all(t) if mode else any(t)
def f32(p,at): return struct.unpack_from('>f',p,at)[0]
def near(a,b,r): return (a[0]-b[0])**2+(a[2]-b[2])**2<r*r
class Thing:
    """something in a block that raises flags once it is done: a fight, a box, a key, a terminal, a switch, a spot, a pad"""
    def __init__(t,kind,name,pos,waits,mode,raises,reach,**k): t.kind,t.name,t.pos,t.waits,t.mode,t.raises,t.reach=kind,name,pos,waits,mode,raises,reach; t.opt=k.pop('opt',False); t.__dict__.update(k)
TRAPS={43:dict(raises=0x40,waits=(0x20,0x1C),gone=(0x30,0x1D),off=(0x60,0x1F),hit=0xF),44:dict(raises=0x48,waits=(0x28,0x24),gone=(0x38,0x25),off=(0x68,0x27),hit=0x1B)}      # turrets and burst traps (TYPES.md; added 2026-12-25)
def trap(t,p):
    """how a turret or burst trap comes to raise its flags: (what it waits for first, mode, by hand). Broken, once it is there; a mine also by walking into it; one that can't be hit only by the flags that take it away"""
    T=TRAPS[t]; hand=p[T['hit']]<0x80 or t==44 and p[2]==0
    if hand: return lst(p,T['waits'][0]),p[T['waits'][1]],True
    l=lst(p,T['gone'][0])+(lst(p,T['off'][0]) if t==43 else []); return l or [0xFFF],0,False
def waited(b):
    """every flag somebody or something in the block waits for"""
    W={int(x[k]) for q in('enemies','boxes','doors') for x in b[q] for k in('waitsFlag','endsFlag','breakableAt','worksFlag') if x.get(k)}|{int(f) for d in b['doors'] for f in d.get('afterFlags') or []}
    for t,pos,rot,p in b['objects']:
        for at,n in {5:[(0x1C,8)],9:[(0x2C,8)],10:[(0x14,8),(0x24,8)],17:[(0xC,8),(0x1C,8),(0x2C,8)],20:[(0xC,8)],22:[(0xC,8)],31:[(8,8)],51:[(0xC,8)]}.get(t,[]): W|={f&0xFFF for f in lst(p,at,n)}
    return W
def things(b):
    """b: {'enemies','boxes','doors' (our rows), 'objects': [(type, pos, rot, settings)]}"""
    T=[]; one=lambda x:[int(x)] if x else []
    for e in b['enemies']: T.append(Thing('fight',e['_id'],(e['x'],e['y'],e['z']),one(e.get('waitsFlag')),0,one(e.get('raisesFlag')),60,ends=int(e.get('endsFlag') or 0)))
    for x in b['boxes']: T.append(Thing('box',x['_id'],(x['x'],x['y'],x['z']),one(x.get('waitsFlag'))+one(x.get('breakableAt')),1,one(x.get('raisesFlag'))+[int(f) for f in x.get('alsoFlags') or []],50))
    for d in b['doors']:
        if d['kind']=='warp': T.append(Thing('pad',d['_id'],(d['x'],d['y'],d['z']),one(d.get('waitsFlag'))+one(d.get('worksFlag')),1,one(d.get('raisesFlag')),max(25,d.get('radius') or 20),to=(d['arriveX'],d['arriveY'],d['arriveZ'])))
    W=None
    for i,(t,pos,rot,p) in enumerate(b['objects']):
        nm='%s (%d, %d)'%({5:'floor switch',9:'event spot',22:'terminal',31:'key',51:'scan spot',43:'turret',44:'trap'}.get(t,'type %d'%t),pos[0],pos[2])
        if t==31: T.append(Thing('key',nm,pos,lst(p,8),p[2],lst(p,6,1),30,kindno=p[0],obj=i))
        elif t in(43,44) and lst(p,TRAPS[t]['raises']):
            if W is None: W=waited(b)
            r=lst(p,TRAPS[t]['raises']); w,md,hand=trap(t,p); T.append(Thing('trap',nm,pos,w,md,r,(max(30,f32(p,8)) if t==44 and p[2]==0 else 40) if hand else 1e9,opt=not any(f&0xFFF in W for f in r),obj=i))
        elif t==22: T.append(Thing('terminal',nm,pos,lst(p,0xC),1,lst(p,0x1C)+([KEYUSED+p[2]] if p[2]<KINDS else []),max(30,f32(p,8)+20),kindno=p[2],obj=i))
        elif t==51: T.append(Thing('scan spot',nm,pos,lst(p,0xC),p[0],lst(p,0x1C),110,obj=i))
        elif t==5: a=[f32(p,4*k) for k in(1,2,3)]; T.append(Thing('switch',nm,pos,lst(p,0x1C),p[0x19],lst(p,0x2C),max(20,a[0]) if p[1]!=1 else max(20,math.hypot(a[0],a[2])/2),holds=p[3]==1,obj=i))
        elif t==9: a=[f32(p,4*k) for k in(0,1,2,3)]; T.append(Thing('spot',nm,pos,lst(p,0x2C),p[0x1C],lst(p,0x3C,4),max(20,a[0]) if p[0x1D]!=1 else max(20,math.hypot(a[1],a[3])/2),obj=i))
    return T
def barriers(b,F):
    """what stands shut with the flags F on: [(turned box, height)], and their names"""
    B=[]; N=[]; P={}
    for t,pos,rot,p in b['objects']:
        if t==20:
            key=[k for k in(p[6],p[7]) if k!=0xFF]
            if p[4]==1 or not met(lst(p,0xC),p[5],F) or key and not all(KEYUSED+k in F for k in key): B.append(((pos[0],pos[2],60,4,rot[1]),pos[1])); N.append('door (%d, %d)'%(pos[0],pos[2]))
        elif t==10:
            if met(lst(p,0x14),p[0x10],F) and not met(lst(p,0x24),p[0x11],F,False): B.append(((pos[0],pos[2],f32(p,0)*WALL,max(4,f32(p,8)*WALL),rot[1]),pos[1])); N.append('wall (%d, %d)'%(pos[0],pos[2]))
        elif t==17: P[struct.unpack_from('>H',p,4)[0]]=(pos,p)
    for i,(pos,p) in P.items():
        to=P.get(struct.unpack_from('>H',p,6)[0])
        if not to or to[0] is pos or not met(lst(p,0x1C),p[9],F) or met(lst(p,0x2C),p[0xA],F,False) or met(lst(p,0xC),p[8],F,False): continue
        a,c=pos,to[0]; n=math.hypot(c[0]-a[0],c[2]-a[2]); B.append((((a[0]+c[0])/2,(a[2]+c[2])/2,n/2+6,5,math.degrees(math.atan2(-(c[2]-a[2]),c[0]-a[0]))),a[1])); N.append('fence (%d, %d)'%(a[0],a[2]))
    for d in b['doors']:
        if d['kind']=='door' and (d.get('afterFight') or d.get('key') not in(None,255)): B.append(((d['x'],d['z'],60,4,d['facing']),d['y'])); N.append('own door '+d['_id'])
    return B,N
def solve(b,without=()):
    """without: things left undone. -> {'flags','done': [[names] a round],'never': things that never come or can't be reached,'ways': {door id: reached},'shut': what stands shut at the end}"""
    g=SG.ground(b['map']); F=set(b['flags']); T=things(b); left=[t for t in T if t.name not in without]; starts=[b['start']]; rounds=[]; bare=set(F); seen=None; shuts=[]
    while True:
        B,N=barriers(b,F); r=g.reach(starts,B) if g else None
        if seen is not None and r is not None: r.spread(seen)      # where somebody has been they may still be, though it has shut behind them
        if r is not None: seen=r.on.copy()
        for x in N:
            if rounds and x not in shuts[-1]: rounds[-1].append('shuts: '+x)
        shuts.append(N); now=[]
        for t in list(left):
            if not met(t.waits,t.mode,F): continue
            if r is not None and t.reach<1e8:
                d=r.far(t.pos)
                if d is None or d>t.reach: continue
            now.append(t); left.remove(t)
        if not now: break
        for t in now:
            for f in t.raises:
                if f<0x1000 or f>>12==2: F.add(f&0xFFF)
            if t.kind=='pad': starts.append(t.to)
        rounds.append([t.name for t in now])
        for t in list(left):
            if getattr(t,'ends',0) in F and t.kind=='fight' and t.ends: left.remove(t); rounds[-1].append('ended: '+t.name)
        if len(rounds)>60: break
    ways={}; late={}; fresh=g.reach([b['start']]+[t.to for t in T if t.kind=='pad' and t not in left],B) if g else None      # late: for somebody who comes in at the end, or fell and starts again at the entrance
    for d in b['doors']:
        if d['kind'] in('next','end','back','start'):
            w=[int(f) for f in d.get('afterFlags') or []]; ok=all(f in F for f in w) if not d.get('afterAny') else not w or any(f in F for f in w)
            f=r.far((d['x'],d['y'],d['z'])) if r is not None else 0; ways[d['_id']]=(ok and f is not None and f<=45,w,f)
            f=fresh.far((d['x'],d['y'],d['z'])) if fresh is not None else 0; late[d['_id']]=ok and f is not None and f<=45
    back=[]
    for p in b.get('arrivals') or []:      # who comes back from the next block stands behind the way on: can they go on from there
        if r is None: break
        q=g.reach([p],B); back.append((p,{i:(lambda f:f is not None and f<=45)(q.far((d['x'],d['y'],d['z']))) for i,d in((d['_id'],d) for d in b['doors'] if d['kind'] in('next','end'))}))
    return {'flags':F,'done':rounds,'never':left,'ways':ways,'shut':N,'back':back,'late':late,'floor':g is not None}
