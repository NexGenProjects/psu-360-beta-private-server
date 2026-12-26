"""Fake players through a mission with Sega's own doors, keys and switches (PSU team, added 2026-12-25). What they do they can do only as the game would: they read the zone file they are sent, keep the flags the
server tells them, walk only over the map's own floor (set_solver/set_geometry) round what is still shut, take a key only when it is out, use a terminal only with its key.
usage: setbot.py solo|duo|plain <database base> <mission[;mission]> [rank]     (server: PSU_LOGIN_PORT, PSU_GAME_PORT; database on 49709)
solo: block after block to the way out; every flag must come from what was just done, no other; back into each block and on again. duo: two of a party; one takes a key and leaves, comes back late; one goes back a block.
plain: a mission without the list: enemies down, no object of Sega's in it, the same number of objects as a server without the change (REF=file to write or compare)."""
import sys,os,json,struct,subprocess,time,collections,socket
sys.dont_write_bytecode=True; TOOLS=os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))).replace('\\','/')+'/'; RUN=os.environ.get('SETRUN','E:/psu-work/psuteam/traps/run/'); os.makedirs(RUN,exist_ok=True); sys.path[:0]=[TOOLS+'psuteam',TOOLS]
if ';' in sys.argv[3]: sys.exit(max([subprocess.call([sys.executable,'-X','utf8','-B',__file__]+sys.argv[1:3]+[n]+sys.argv[4:]) for n in sys.argv[3].split(';')]))
from mission_drops import Mongo
import set_solver as SV, nbl
MODE,DB,NAME=sys.argv[1:4]; RANK=sys.argv[4] if len(sys.argv)>4 else 'C'; T=TOOLS; mg=Mongo('127.0.0.1',49709); D={p:mg.find(DB+'-Missions',NAME+' - '+p) for p in('Blocks','Enemies','Doors','Layouts','Set')}; D['Boxes']=mg.find(DB+'-Boxes',NAME)
FILE=RUN+'%s-%d.json'%(''.join(c for c in NAME if c.isalnum()),os.getpid()); json.dump({'lists':{'Missions':[m for m in mg.find(DB+'-Missions','Missions') if m['_id']==NAME],**{NAME+' - '+k:v for k,v in D.items()}},'boxes':{}},open(FILE,'w'),default=str)
SRC=open(T+'layoutbot.py',encoding='utf-8').read(); SRC=SRC[SRC.index("sys.path.insert(0,"):SRC.index('blocks = sorted(')].replace('os.path.abspath(__file__)',"T+'x'"); a,b=SRC.index('SRC, FILE'),SRC.index('\nHOST = '); SRC=SRC[:a]+"SRC, FILE, NAME = 'E:/psu-work/matthew.json', FILE_, NAME_; RANK = RANK_"+SRC[b:].replace("HOST = sys.argv[5] if len(sys.argv) > 5 else '127.0.0.1'","HOST='127.0.0.1'")
cmd=lambda p:'%02X%02X'%(p[4],p[5]); BLOCKS=sorted(D['Blocks'],key=lambda b:b['block']); SETS={s['block']:s for s in D['Set']}
MARKED={5,9,12,17,20,22,23,24,25,31,35,39,43,44,48,49,51,52,54,55,56,57}; COUNT={23:10,24:30,25:50}
TAKES={**COUNT,35:2,**{t:1 for t in(5,9,12,27,39,41,43,44,48,51,52,54,56)}}      # numbers a type takes for hits (8203F5E0, +0x14)
OWN={80,199}|set(range(201,214))|set(range(243,256))      # the server's own: exits, key icons, used keys
class Bad(SystemExit): pass
class Player:
    def __init__(s,name,x):
        s.N=N=dict(FILE_=FILE,NAME_=NAME,RANK_=RANK,T=T); exec(compile('import base64, json, os, socket, struct, subprocess, sys, time\n'+SRC.replace("'LAYOUTBOT'",repr(name)),'player','exec'),N); N['XUID']=x; N['blocks']=BLOCKS; s.name=name; s.n=0; s.F=set(); s.seen=N['seen']
        N['g']=N['login'](); s.quiet(.6); s.gid=N['GID']
    def __getattr__(s,k):
        try: return s.__dict__['N'][k]
        except KeyError: raise AttributeError(k)
    def send(s,p): s.N['g'].sendall(p)
    def take(s):
        """flags and marks out of what came"""
        for p in s.seen:
            c=cmd(p)
            if c=='1205':
                f=struct.unpack('<I',p[0x2C:0x30])[0]; (s.F.discard if p[0x30]==1 else s.F.add)(f)
            elif c=='1212': s.M=list(struct.unpack('<384I',p[-1536:]))
            elif c=='1213': w=struct.unpack('<H',p[0x2C:0x2E])[0]; s.M[w]=struct.unpack('<I',p[0x30:0x34])[0] if len(p)<0x40 else 0
        del s.seen[:]
    def quiet(s,t=.12): s.N['quiet'](t)
    def look(s,t=.12): s.quiet(t); before=set(s.F); s.take(); return s.F-before,before-s.F
    def to_counter(s):
        R=s.N['rows_of']; m=s.N['mission']; mv={c['counter']:c.get('moved_to') for c in R('counters')}; no=m['counter'] if mv.get(m['counter']) is None else mv[m['counter']]; door=next(d for d in R('doors') if d['counter']==no); lb=next(z for z in R('zones') if z['id']==door['place'])
        q=s.packet(8,0x11,60); q[0x2C]=1; q[0x2E:0x38]=struct.pack('<HHHI',lb['zone'],lb['map'],door['entry'],no); s.send(q); s.until(s.g,'0236'); s.send(s.packet(8,0x15,44)); s.send(s.packet(0xC,5,48)); s.until(s.g,'0C06')
    def start(s):
        q=s.packet(0xC,1,48); q[0x2C:0x30]=struct.pack('<I',s.QUEST); s.send(q)
        if s.until(s.g,'0C02')[0x2C]: raise Bad('the counter refused '+NAME)
    def arrive(s,n,entry,walk=True):
        s.F=set(); s.M=[0]*384
        if walk: del s.seen[:]
        if walk: s.enter(n,entry)
        z=next(p for p in reversed(s.seen) if cmd(p)=='020F'); s.n=n; s.zone=bytes(z); s.read(); s.look(.5); return s
    def read(s):
        """the set file the game gets: every object, its number and its word, and what stands in it as the solver reads it"""
        P=nbl.part(s.zone[52:]); f=next(f for f in P['files'] if f['name']=='set_r0.rel'); B=P['body']; o0=f['pos']; root=struct.unpack_from('>I',B,o0+8)[0]; full=root>=o0 and o0>0; rel=lambda v:v if full else v+o0; u=lambda a:struct.unpack_from('>I',B,a)[0]
        mp=rel(u(rel(root)+4)); gr=rel(u(mp+4)); cnt=struct.unpack_from('>H',B,gr+0x22)[0]; at=rel(u(gr+0x24)); s.O=[]; w=0; h=0x400
        for i in range(cnt):
            a=at+0x34*i; t=struct.unpack_from('>H',B,a+0xE)[0]; size=u(a+0x2C); p=B[rel(u(a+0x30)):rel(u(a+0x30))+size] if size else b''; s.O.append(dict(i=i,t=t,c=u(a+4),pos=struct.unpack_from('>3f',B,a+0x14),rot=struct.unpack_from('>3f',B,a+0x20),p=bytes(p),word=w if t in MARKED and w<384 else None,h=h if t in TAKES else 0xFFFFFFFF)); w+=t in MARKED; h+=TAKES.get(t,0)
        s.files=[(f['name'],f['size']) for f in P['files']]
        if os.environ.get('DUMP'): os.makedirs(os.environ['DUMP'],exist_ok=True); open('%s/%s-%d.nbl'%(os.environ['DUMP'],''.join(c for c in NAME if c.isalnum()),s.n),'wb').write(s.zone[52:])
    def go(s,pos): q=s.packet(5,3,100); q[0x2C:0x30]=struct.pack('<I',s.gid); q[0x44:0x50]=struct.pack('<3f',*pos); s.send(q); s.at=pos
    def say(s,o,act):
        q=s.packet(0xF,0xA,0x70); struct.pack_into('<H',q,0x30,o['i']); struct.pack_into('<H',q,0x34,o['word'] if o['word'] is not None else 0xFFFF); struct.pack_into('<I',q,0x48,0xFFFFFFFF); q[0x68:0x6B]=struct.pack('<HB',o['t'],act); q[0x6B]=1; s.send(q)
    def fights(s):
        """the block's fights as sent: (saved row, its object, waits, first enemy's number, how many)"""
        E=sorted((e for e in D['Enemies'] if e['block']==s.n),key=lambda e:e['_id']); G=[o for o in s.O if o['t'] in(23,24,25)]; assert len(E)==len(G); at=0x400; got=s.N['enemies_in'](s.zone)[1]; out=[]
        for e,o,w in zip(E,G,got):
            c=sum(k for v in w for _,k in v); f=struct.unpack_from('>H',o['p'],0x5E)[0]; awake=struct.unpack_from('>f',o['p'],0xC)[0]>0 or struct.unpack_from('>f',o['p'],0x10)[0]>0; out.append((e,o,None if f==0xFFFF else f,at+1,c)); at+=COUNT[o['t']]
        s.boxat=at; return out
    def boxes(s): s.fights(); return [(o,s.boxat+i) for i,o in enumerate(o for o in s.O if o['t']==12)]
    def kill(s,first,c):
        for e in range(c):
            for _ in range(60000):
                if s.hit(first+e)&0x20000: break
            else: raise Bad('enemy %X does not fall'%(first+e))
    def ground(s,starts):
        """where one can walk now: every door, fence and wall of the file itself against the flags"""
        b={'objects':[(o['t'],o['pos'],o['rot'],o['p']) for o in s.O if o['t'] in(10,17,20)],'doors':[]}; B,N=SV.barriers(b,s.F); s.shut=N; return SV.SG.ground(BLOCKS[s.n-1]['map']).reach(starts,B)
def want(cond,*x):
    if not cond: raise Bad('FAIL %s %s: %s'%(NAME,RANK,' '.join(map(str,x))))
lst=SV.lst; F32=lambda p,at:struct.unpack_from('>f',p,at)[0]; F16=lambda p,at:struct.unpack_from('>H',p,at)[0]
def play(s,start,quiet=False,skip=lambda kind,o:False,other=None):
    """the block, as far as one can get; every new flag must belong to what was done"""
    log=[]; done=set(); starts=[start]; dark=set(); S=SETS.get(s.n); tried=set(); s.used=getattr(s,'used',{}); fights=s.fights()
    if S:      # what the game gets is what the list holds, and nothing is open too early
        mine=[o for o in s.O][-len(S['objects']):]
        for o,x in zip(mine,S['objects']): want(o['t']==x[1] and o['c']==x[0] and all(abs(a-b)<.01 for a,b in zip(o['pos']+o['rot'],x[2:8])) and o['p'].hex()==x[8],'block',s.n,'object',o,'is not',x)
        want(len(s.zone)<61000,'zone file',len(s.zone))
    for step in range(200):
        r=s.ground(starts); near=lambda p,k:(lambda d:d is not None and d<=k)(r.far(p)); act=None
        for o in s.O:
            if o['t']==22 and o['i'] not in done and near(o['pos'],35):
                need=lst(o['p'],0xC)
                if need and not all(f in s.F for f in need) and o['i'] not in tried: tried.add(o['i']); s.go(o['pos']); s.say(o,20); up,_=s.look(); want(not up,'block',s.n,'the terminal without its key raised',up); log.append('terminal (%d, %d) without its key: nothing'%(o['pos'][0],o['pos'][2])); s.go(start); s.look(.05)
        for e,o,w,first,c in fights:
            if ('f',o['i']) in done or skip('fight',o) or not(w is None or w in s.F) or not near(o['pos'],60): continue
            if e['_id'] in s.beaten.get(s.n,()): done.add(('f',o['i'])); continue
            act=('fight '+e['_id'],[int(e['raisesFlag'])] if e.get('raisesFlag') else [],lambda o=o,first=first,c=c:(s.go(start),s.kill(first,c)),('f',o['i'])); s.beaten.setdefault(s.n,set()).add(e['_id']); break
        if not act:
            for o,no in s.boxes():
                k=('b',o['i']); wt,br=lst(o['p'],0x10),lst(o['p'],0x40,1)
                if k in done or skip('box',o) or not SV.met(wt,1,s.F) or not all(f in s.F for f in br) or not near(o['pos'],50): continue
                x=min((x for x in D['Boxes'] if x['place'].endswith('-%d'%s.n)),key=lambda x:(x['x']-o['pos'][0])**2+(x['z']-o['pos'][2])**2)
                act=('box '+x['_id'],[int(f) for f in ([x['raisesFlag']] if x.get('raisesFlag') else [])+list(x.get('alsoFlags') or [])],lambda no=no,o=o:(s.go(o['pos']),[None for _ in range(60) if not s.hit(no)&0x20000 or (_ for _ in ()).throw(StopIteration)] if 0 else brk(s,no)),k); break
        if not act:
            for o in s.O:
                k=('o',o['i'])
                if o['t'] in SV.TRAPS and k not in done and not skip('object',o):      # a turret or trap that raises something: broken by its hits, or used up if it can't be hit (added 2026-12-25)
                    p=o['p']; T_=SV.TRAPS[o['t']]; up=lst(p,T_['raises'])
                    if s.M[o['word']]&1 or not up: done.add(k); continue
                    w,md,hand=SV.trap(o['t'],p)
                    if not hand or not SV.met(w,md,s.F) or not near(o['pos'],max(40,F32(p,8)) if o['t']==44 else 40): continue
                    def wreck(o=o,p=p,need=p[0x1B] if o['t']==43 else F16(p,0x1C),hit=p[T_['hit']]):
                        s.go(o['pos'])
                        if hit>=128: s.say(o,12); s.say(o,20); return
                        for i in range(need): want((s.hit(o['h'])&0x20000!=0)==(i==need-1),'block',s.n,'the trap at',o['pos'],'at hit',i+1,'of',need)
                    act=('%s (%d, %d)'%({43:'turret',44:'trap'}[o['t']],o['pos'][0],o['pos'][2]),up,wreck,k); break
                if k in done or skip('object',o) or o['t'] not in(31,22,5,51,9): continue
                p=o['p']; w,md,up,far={31:lambda:(lst(p,8),p[2],lst(p,6,1),30),22:lambda:(lst(p,0xC),1,lst(p,0x1C),35),5:lambda:(lst(p,0x1C),p[0x19],lst(p,0x2C),40),51:lambda:(lst(p,0xC),p[0],lst(p,0x1C),110),9:lambda:(lst(p,0x2C),p[0x1C],lst(p,0x3C,4),60)}[o['t']]()
                if s.M[o['word']]&1 and o['t'] in(22,31): done.add(k); continue
                if not SV.met(w,md,s.F) or not near(o['pos'],far): continue
                def use(o=o,p=p,t=o['t']):
                    s.go(o['pos'])
                    if t==51: s.quiet(.05); s.say(o,1); s.quiet(.1); want(any(cmd(q)=='1211' and struct.unpack('<I',q[0x34:0x38])[0]==2 for q in s.seen),'block',s.n,'the spot seen through goggles does not show')
                    if t==22 and p[2]<13: s.say(o,23); s.say(o,24)
                    s.say(o,20)
                    if t in(22,31): s.say(o,12)
                    if t==5: time.sleep(min(20,max(0,struct.unpack_from('>f',p,0x14)[0])))      # its own delay
                act=('%s (%d, %d)'%({31:'key',22:'terminal',5:'floor switch',51:'scan spot',9:'event spot'}[o['t']],o['pos'][0],o['pos'][2]),up,use,k); break
        if not act:      # a warp pad: dark until its flag is on, then it carries (the server says where to: 0503), and where it leads one can walk too (added 2026-12-25)
            for o in s.O:
                if o['t']!=14 or ('p',o['i']) in done or skip('pad',o) or not SV.met(lst(o['p'],0x1C),o['p'][8],s.F) or not near(o['pos'],40): continue
                d=min((d for d in D['Doors'] if d['kind']=='warp' and d['block']==s.n),key=lambda d:(d['x']-o['pos'][0])**2+(d['z']-o['pos'][2])**2)
                def step(o=o): s.go(o['pos']); s.quiet(.05); s.take(); s.say(o,0); s.quiet(.15); return any(cmd(q)=='0503' for q in s.seen)
                if not SV.met(lst(o['p'],0x3C),o['p'][0xA],s.F):
                    if o['i'] not in dark: dark.add(o['i']); want(not step(),'block',s.n,'pad',d['_id'],'carries though it is dark'); log.append('pad %s is dark: nothing'%d['_id'])
                    continue
                act=('pad '+d['_id'],[int(d['raisesFlag'])] if d.get('raisesFlag') else [],lambda step=step,d=d:(want(step(),'block',s.n,'pad',d['_id'],'does not carry'),starts.append((d['arriveX'],d['arriveY'],d['arriveZ']))),('p',o['i'])); break
        if not act: break
        nm,up,do,k=act; old=set(s.F); do(); new,off=s.look(.5 if k[0]=='f' else .15); done.add(k); at=getattr(s,'at',(0,0,0)); extra=new-set(up)-OWN-{f for o in s.O if o['t']==31 and SV.near(o['pos'],at,16) for f in lst(o['p'],6,1)};      # a key under one's feet is taken in passing
        want(not extra,'block',s.n,nm,'also raised',extra); want(all(f in s.F for f in up if f<0x1000),'block',s.n,nm,'did not raise',up,'on:',sorted(s.F))
        if k[0]=='o' and F16(bytes([0,s.O[k[1]]['t']]),0) in(22,31): want(s.M[s.O[k[1]]['word']]&1,'block',s.n,nm,'is not marked as used up'); s.used.setdefault(s.n,set()).add(tuple(round(x) for x in s.O[k[1]]['pos']))
        before=set(s.shut); s.ground(starts); opened=[x for x in before if x not in s.shut]; log.append(nm+(' -> flag '+', '.join(map(str,up)) if up else '')+(': opens '+', '.join(opened) if opened else ''))
    r=s.ground(starts); ways=[]
    for o in s.O:
        if o['t']!=27: continue
        w=lst(o['p'],0x5C); f=r.far(o['pos']); ways.append((F16(o['p'],0),[round(x) for x in o['pos']],SV.met(w,o['p'][5],s.F) and f is not None and f<=45))
    if not quiet: print('  block %d, zone file %d bytes, %d objects, %d of them Sega\'s, flags at the start %s'%(s.n,len(s.zone),len(s.O),len(S['objects']) if S else 0,sorted(s.first))); [print('     ',i+1,x) for i,x in enumerate(log)]; print('      still shut:',s.shut,'ways:',ways)
    return ways,done
def brk(s,no):
    for _ in range(80):
        if s.hit(no)&0x20000: return
    raise Bad('box %X does not break'%no)
SP=lambda n:(BLOCKS[n-1]['x'],BLOCKS[n-1].get('y') or 0,BLOCKS[n-1]['z'])
def shut_at_first(s):
    """on arrival nothing that waits is open"""
    s.first=set(s.F); S=SETS.get(s.n)
    if S:
        for o in s.O:
            if o['t'] in(20,17):
                w=lst(o['p'],0xC)
                if w and not SV.met(w,o['p'][5 if o['t']==20 else 8],set(S['flags'])): want(os.environ.get('LOOSE') or not SV.met(w,o['p'][5 if o['t']==20 else 8],s.F),'block',s.n,'%s at %s is open on arrival'%('door' if o['t']==20 else 'fence',o['pos']))
def out(s):
    R=s.N['rows_of']('zones'); m=s.N['mission']; h=next(z for z in R if z['id']==m['finishTo']); q=s.packet(8,7,60); q[0x2C:0x30]=struct.pack('<I',h['quest']); q[0x30:0x36]=struct.pack('<HHH',h['zone'],h['map'],0); s.send(q); s.until(s.g,'0236'); return h['name']
def goal(ways,n): want(any(no==1 and ok for no,p,ok in ways),'block',n,'the way on is not open:',ways)
X='feedfacecaf%05x'%(int(time.time()*10)&0xFFFFF)
if MODE in('solo','plain'):
    s=Player('SETBOT',X); s.beaten={}; s.to_counter(); s.start(); L=[]
    for n in range(1,len(BLOCKS)+1):
        s.arrive(n,None if n==1 else 0); shut_at_first(s)
        if MODE=='plain': L.append([[o['t'],[round(x,2) for x in o['pos']],o['p'].hex()] for o in s.O]+[s.files]); [s.kill(first,c) for e,o,w,first,c in s.fights()]; s.look(.4); continue
        ways,_=play(s,SP(n)); goal(ways,n)
        if n>1 and SETS.get(n):      # back a block and on again: what was done stays done
            old=set(s.F); d=next((d for d in D['Doors'] if d['block']==n and d['kind']=='back'),None)
            if d:
                s.arrive(n-1,1); w,_=play(s,(d['arriveX'],d.get('arriveY') or 0,d['arriveZ']),True); goal(w,n-1)
                for o in s.O:
                    if o['t'] in(22,31) and tuple(round(x) for x in o['pos']) in s.used.get(n-1,()): want(s.M[o['word']]&1,'block',n-1,'back again, the',o['t'],'at',o['pos'],'is not marked as used')
                s.arrive(n,0); want(old-{f for f in old if f in OWN}<=s.F,'block',n,'left and entered again lacks flags',old-s.F); w,_=play(s,SP(n),True); goal(w,n); print('      back to block %d and here again: still open'%(n-1))
    if MODE=='solo': s.look(.5)
    if MODE=='plain':
        ref=os.environ.get('REF'); f=RUN+'ref-%s-%s.json'%(''.join(c for c in NAME if c.isalnum()),RANK)
        if ref=='write': json.dump(L,open(f,'w'))
        else: want(json.load(open(f))==json.loads(json.dumps(L)),'the zone files are not what the server without the change sends')
        want(not D['Set'],'it has a list'); print('  ',len(BLOCKS),'blocks,',sum(len(x) for x in L),'objects:','kept to compare' if ref=='write' else 'byte for byte as the server without the change sends them')
    print('PASS',MODE,NAME,RANK,'layout',os.environ.get('PSU_TEST_LAYOUT','as rolled'),'out to',out(s))
else:
    PB=open(T+'partybot.py',encoding='utf-8').read(); a=Player('SETA',X[:-1]+'a'); b=Player('SETB',X[:-1]+'b'); a.beaten=b.beaten={}
    def inv(p,q_):
        q=p.packet(0x10,0x0A,0x70); q[0x2C:0x30]=struct.pack('<I',q_.gid); p.send(q); i=q_.until(q_.g,'100A'); q=q_.packet(0x10,0x0C,0x80); q[0x2C:0x3C]=i[0x2C:0x3C]; q[0x3C]=1; q[0x40:0x80]=i[0x3C:0x7C]; q_.send(q); p.until(p.g,'1005')
    a.to_counter(); b.to_counter(); a.quiet(.3); b.quiet(.3); inv(a,b); a.quiet(.3); b.quiet(.3); a.start(); b.until(b.g,'1015')
    def both_in(p,n): p.send(p.packet(8,8,48)); p.arrive(n,0,False)
    a.arrive(1,None); a.send(a.packet(8,8,48)); b.until(b.g,'0236'); both_in(b,1); a.look(); a.first=set(a.F); b.first=set(b.F); want(a.first==b.first,'the two have other flags',a.first,b.first)
    # A fights; B takes the first key that is out and leaves; A goes on with the terminal
    key=[None]
    play(a,SP(1),True,skip=lambda k,o:k=='object'); b.look(.3); want(b.F==a.F,'B is told other flags than A',a.F^b.F); r=b.ground([SP(1)])
    for o in b.O:
        if o['t']==31 and SV.met(lst(o['p'],8),o['p'][2],b.F) and (r.far(o['pos']) or 0)<30: key[0]=o; break
    if key[0]:
        o=key[0]; b.go(o['pos']); b.say(o,20); b.say(o,12); b.look(.3); a.look(.3); f=F16(o['p'],6); want(f in a.F and f in b.F,'the key\'s flag',f,'is not on for both'); want(a.M[o['word']]&1,'A still sees the key B took'); print('  B took the key at (%d, %d): flag %d for both, and A sees it gone'%(o['pos'][0],o['pos'][2],f))
    b.send(b.packet(0xC,0x0E,44)); b.until(b.g,'0236'); b.quiet(.3); print('  B leaves the mission')
    ways,_=play(a,SP(1)); goal(ways,1); print('  A alone opened the rest with the key B took'); want(not key[0] or a.M[key[0]['word']]&1,'the key is back')
    b.to_counter(); b.until(b.g,'0236'); both_in(b,1); a.look(.2); want(a.F<=b.F,'B, back late, lacks flags',a.F-b.F); want([m&1 for m in a.M]==[m&1 for m in b.M],'B sees other things used up than A'); r=b.ground([SP(1)]); w=[o for o in b.O if o['t']==27 and F16(o['p'],0)==1]; want(any((r.far(o['pos']) or 0)<=45 and r.far(o['pos']) is not None for o in w),'B, back late, stands before a shut door:',b.shut); print('  B comes back late: the same flags, the same things used up, every door on the way open')
    if len(BLOCKS)>1:
        def go_on(p,n,e): p.arrive(n,e); p.send(p.packet(8,8,48)); p.look(.2)
        go_on(a,2,0); a.first=set(a.F); go_on(b,2,0); a.look(.2); play(a,SP(2),True,skip=lambda k,o:k=='fight' and sum(1 for x in a.beaten.get(2,()))>=1); b.look(.3); want(a.F==b.F,'block 2: other flags',a.F^b.F)
        d=next(d for d in D['Doors'] if d['block']==2 and d['kind']=='back'); go_on(b,1,1); r=b.ground([(d['arriveX'],0,d['arriveZ'])]); want(a.n==2,'x'); go_on(b,2,0); a.look(.2); want(b.F>=a.F,'block 2 again: B lacks',a.F-b.F); print('  B goes back a block and comes again while A fights on: the same flags')
        ways,_=play(a,SP(2)); goal(ways,2); b.look(.3); want(a.F==b.F,'block 2 at the end: other flags',a.F^b.F)
        a.N['g'].close(); time.sleep(.5); b.look(.4); go_on(b,1,1); go_on(b,2,0); w,_=play(b,SP(2),True); goal(w,2); print('  A\'s game is gone; B, alone now, goes back and on again: block 2 is still open')
    print('PASS duo',NAME,RANK)
os.remove(FILE)
