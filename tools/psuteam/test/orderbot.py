"""Fake players through a mission whose blocks were put in Sega's order (tools/psuteam/block_order.py; PSU team, added 2026-12-25), start to end with its bosses; setbot.py's player, who walks only on the map's floor.
usage: orderbot.py solo|duo <database base> <mission[;mission]> [rank]     (server: PSU_LOGIN_PORT, PSU_GAME_PORT; database on 49709; env as setbot.py)
solo: every block from where Sega lets one in; every fight in reach falls, the boss too; the way on must be shut before what it waits for and stand where the list says, in reach on foot (or by the pads); back a block and on again.
duo: two of a party; one goes back a block while the other fights; both leave through the end."""
import sys,os,struct,time,subprocess,json,re
H=os.path.dirname(os.path.abspath(__file__)); T0=os.path.dirname(H).replace('\\','/')
if ';' in sys.argv[3]: sys.exit(max([subprocess.call([sys.executable,'-X','utf8','-B',__file__]+sys.argv[1:3]+[n]+sys.argv[4:]) for n in sys.argv[3].split(';')]))
SOLO=sys.argv[1]; S0=open(os.path.join(H,'setbot.py'),encoding='utf-8').read(); S0=S0[:S0.index("X='feedfacecaf")].replace('E:/psu-work/psuteam/repo-sets/tools',os.path.dirname(T0)).replace('E:/psu-work/psuteam/sets/run/',os.environ.get('MELTY_NET_DIR','.').replace('\\','/')+'/'); exec(compile(S0,'setbot','exec'))
BOSS=[r for r in json.load(open(T0+'/../../sheets/bosses.json',encoding='utf-8'))['rows']]; slug=lambda n:re.sub('-+','-',''.join(c if c.isalnum() else '-' for c in n.lower())).strip('-')
boss_at=lambda n:next((r for r in BOSS if r['place']=='%s-%d'%(slug(NAME),n) and r.get('map') in(None,BLOCKS[n-1]['map'])),None)
plain_ground=Player.ground
def ride(s,o):
    """steps on a pad, once a visit: the server is told and raises the pad's flag"""
    if (s.n,id(s.O),o['i']) in s.__dict__.setdefault('ridden',set()): return
    s.ridden.add((s.n,id(s.O),o['i'])); at=s.spot; s.go(o['pos']); s.say(o,0); s.look(.2); s.spot=at
Player.ride=ride
def ground(s,starts):
    """setbot.py's, and on by the block's own pads"""
    st=list(starts); used=set(); at=getattr(s,'spot',None)
    if at: d=plain_ground(s,st).far(at); st=st+[at] if d is not None and d<=50 else [at]      # still joined to where one came in, or shut in
    while True:
        r=plain_ground(s,st); go=False
        for o in s.O:
            if o['t']==14 and o['i'] not in used:
                p=o['p']; off=struct.unpack_from('>3f',p,0xC); w=lst(p,0x1C); d=r.far(o['pos'])
                if p[1]==1 and any(off) and SV.met(w,0,s.F) and d is not None and d<=25: used.add(o['i']); s.ride(o); st.append(tuple(a+b for a,b in zip(o['pos'],off))); go=True
        if not go: return r
Player.ground=ground
# where one stands counts, not only where one came in: a room that shuts behind the player is left only once it opens again
plain_go,plain_arrive=Player.go,Player.arrive
def go(s,pos):
    plain_go(s,pos)
    if any(o['t']!=12 and tuple(o['pos'])==tuple(pos) for o in s.O): s.spot=tuple(pos)      # a box can be broken from beside or over a fence
def arrive(s,n,entry,walk=True): s.spot=None; return plain_arrive(s,n,entry,walk)
Player.go,Player.arrive=go,arrive
def ways_of(s,n):
    """the way on as the game gets it: where the list has it, and nothing open that waits"""
    d=next(d for d in D['Doors'] if d['block']==n and d['kind']==('end' if n==len(BLOCKS) else 'next')); at=(d['x'],d['z']); f=d.get('afterFight') or ''
    if f and f!='boss': e=next(e for e in D['Enemies'] if e['_id']==f); at=(e['x'],e['z'])
    g=[o for o in s.O if o['t']==27 and F16(o['p'],0)==1]; want(len(g)==1 and abs(g[0]['pos'][0]-at[0])<1.5 and abs(g[0]['pos'][2]-at[1])<1.5,'block',n,'the way on stands at',[o['pos'] for o in g],'not',at)
    w=lst(g[0]['p'],0x5C); want(bool(w)==bool(f or d.get('afterFlags')),'block',n,'the way on waits for',w,'the list says',f,d.get('afterFlags')); want(not w or not SV.met(w,g[0]['p'][5],s.F),'block',n,'the way on is out already'); return d
def boss(s,n,B):
    """until its flag comes"""
    want(any(o['t']==35 for o in s.O),'block',n,'no boss gate'); FL=B['flag_defeat']; s.quiet(.5); s.take(); want(FL not in s.F,'block',n,'the boss counts as beaten already')
    s.N['g'].settimeout(5); NM=bytes.fromhex('02040000640001FFFFFF0000'); k=0
    def bm(sub,size,tail=b''): q=s.packet(0x11,sub,size); q[0x2C:0x38]=NM; q[0x38:0x38+len(tail)]=tail; s.send(q)
    bm(5,0x44,struct.pack('<3f',*B['pos'])); bm(0x12,0x38); s.until(s.g,'1113'); bm(2,0x40,struct.pack('<IHH',0,1,0)); s.quiet(.5); s.take()
    while k<6000 and FL not in s.F:
        k+=1; s.hit(0x402)
        if k%50==0: s.look(.05)
    s.look(.5); want(FL in s.F,'block',n,'the boss did not fall after',k,'hits'); return k
def through(s,n,quiet=False):
    d=ways_of(s,n); B=boss_at(n); b=BLOCKS[n-1]; e=[o for o in s.O if o['t']==26]; want(any(abs(o['pos'][0]-b['x'])<1.5 and abs(o['pos'][2]-b['z'])<1.5 for o in e),'block',n,'nobody arrives at',(b['x'],b['z'])); s.first=set(s.F)
    want(bool(B)==any(o['t']==35 for o in s.O),'block',n,'a boss where there should be none, or none')
    ways,done=play(s,SP(n),quiet); k=boss(s,n,B) if B else 0
    if B: ways,_=play(s,SP(n),True)
    goal(ways,n); every=[e['_id'] for e in D['Enemies'] if e['block']==n]; left=[i for i in every if i not in s.beaten.get(n,())]
    print('   block %d %s: arrives at (%d, %d), %d fights%s%s, way %s at (%d, %d) open'%(n,b['map'][6:12],b['x'],b['z'],len(every)-len(left),' (not in reach: %s)'%', '.join(left) if left else '',', the boss after %d hits'%k if B else '',d['_id'],d['x'],d['z'])); return left
def back(s,n):
    d=next((d for d in D['Doors'] if d['block']==n and d['kind']=='back'),None)
    if not d: return
    old=set(s.F); s.arrive(n-1,1); w,_=play(s,(d['arriveX'],d.get('arriveY') or 0,d['arriveZ']),True)
    if not any(no==1 and ok for no,p,ok in w): print('   back in block %d the way on is not in reach from the door one comes by: %s'%(n-1,w)); BACK.append(n)
    s.arrive(n,0); s.look(.2); want(old-OWN<=s.F|OWN,'block',n,'left and entered again lacks flags',old-s.F); w,_=play(s,SP(n),True); 
    if not boss_at(n): goal(w,n); print('   back to block %d and here again: still open'%(n-1))
def ended():
    t=open(os.environ['MELTY_NET_DIR']+'/server.log',encoding='utf-8',errors='replace').read(); return re.findall(r'finished [^\n]*',t)
if not D['Set']: OWN|=set(range(16,32))|set(range(40,50))|set(range(96,128))      # our own fight doors, fences and boxes that let something out
if RANK=='max': RANK=max((k['rank'] for k in mg.find(DB+'-Missions','Missions',{'_id':NAME})[0]['ranks']),key=['C','B','A','S','S2'].index)
def over():
    for _ in range(20):
        e=ended()[had:]
        if e: return e
        time.sleep(.5)
    want(False,'the server does not say that the mission is finished')
BACK=[]; X='feedfacecaf%05x'%(int(time.time()*10)&0xFFFFF); had=len(ended())
if SOLO=='solo':
    s=Player('ORDERBOT',X); s.beaten={}; s.to_counter(); s.start(); left=[]
    for n in range(1,len(BLOCKS)+1): s.arrive(n,None if n==1 else 0); left+=through(s,n,not os.environ.get('LOUD')); back(s,n) if n>1 and not boss_at(n) else None
    h=out(s); e=over(); print('PASS solo',NAME,RANK,'set' if D['Set'] else 'plain','out to',h,'|',e[-1][:120],'| fights not in reach:',left,'| back dead ends:',BACK)
else:
    a=Player('ORDA',X[:-1]+'a'); b=Player('ORDB',X[:-1]+'b'); a.beaten=b.beaten={}
    def inv(p,q_):
        q=p.packet(0x10,0x0A,0x70); q[0x2C:0x30]=struct.pack('<I',q_.gid); p.send(q); i=q_.until(q_.g,'100A'); q=q_.packet(0x10,0x0C,0x80); q[0x2C:0x3C]=i[0x2C:0x3C]; q[0x3C]=1; q[0x40:0x80]=i[0x3C:0x7C]; q_.send(q); p.until(p.g,'1005')
    a.to_counter(); b.to_counter(); a.quiet(.3); b.quiet(.3); inv(a,b); a.quiet(.3); b.quiet(.3); a.start(); b.until(b.g,'1015')
    def go_on(p,n,e): p.arrive(n,e); p.send(p.packet(8,8,48)); p.look(.2)
    a.arrive(1,None); a.send(a.packet(8,8,48)); b.until(b.g,'0236'); b.send(b.packet(8,8,48)); b.arrive(1,0,False); a.look(); b.look()
    for n in range(1,len(BLOCKS)+1):
        if n>1: go_on(a,n,0); go_on(b,n,0); a.look(.2); b.look(.2)
        want(a.F==b.F,'block',n,'the two have other flags',a.F^b.F); d=next((d for d in D['Doors'] if d['block']==n and d['kind']=='back'),None)
        if d and not boss_at(n): go_on(b,n-1,1)
        through(a,n,True); b.look(.3)
        if d and not boss_at(n): go_on(b,n,0); a.look(.2); want(a.F-OWN<=b.F|OWN,'block',n,'B, back late, lacks',a.F-b.F); print('   B went back to block',n-1,'while A fought, and came again: the same flags')
        else: want(a.F==b.F,'block',n,'at the end: other flags',a.F^b.F)
        w=[o for o in b.O if o['t']==27 and F16(o['p'],0)==1]; want(all(SV.met(lst(o['p'],0x5C),o['p'][5],b.F) for o in w),'block',n,'B finds the way on shut')
    h=out(a); h2=out(b); e=over(); print('PASS duo',NAME,RANK,'set' if D['Set'] else 'plain','out to',h,h2,'|',e[-1][:120])
os.remove(FILE)
