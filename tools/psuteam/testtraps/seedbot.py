"""Fake players among the SEED cores of Burning Plains, as the game uses them: cores, flowers and ground out of the zone file they are sent, the lent photon eraser out of the message that brings it (added 2026-12-25).
usage: seedbot.py solo|duo|leave|back <database base> [rank]     (server: server.sh). leave: take the eraser in hand, save a palette with it, then the line drops (file KEEP: the player and their bag); back: the same player again:
the bag is what it was, no eraser anywhere."""
import sys,os,struct,time,json
sys.dont_write_bytecode=True; MODE,DB=sys.argv[1:3]; RANK=sys.argv[3] if len(sys.argv)>3 else 'C'; NAME='Burning Plains'; KEEP=os.environ.get('KEEP','E:/psu-work/psuteam/seed/keep.json'); sys.argv=['x',MODE,DB,NAME,RANK]
exec(compile(open('E:/psu-work/psuteam/repo/tools/psuteam/testtraps/player.py',encoding='utf-8').read(),'player','exec'))
if MODE=='back' or os.environ.get('XUID'):      # the character is there already: it is not made again
    c_="    q = packet(0x0D, 2, 324)\n    q[0x30:0x144] = block\n    g.sendall(q)\n"; assert c_ in SRC; SRC=SRC.replace(c_,'')
u32=lambda p,a:struct.unpack('<I',p[a:a+4])[0]; ERASER='11020000'; bad=0; n_ok=0; L52,L54='>12H','>8H'
def ok(c,*x):
    global bad,n_ok
    n_ok+=bool(c)
    if not c: bad+=1; print('  !!',*x)
    return c
def bag(p):
    """what a 0A0A holds: [(id, code, how many, worn)], the item palette's rows"""
    d=p[0x2C:]; return [(u32(d,0x144+0x24*i+4),bytes(d[0x144+0x24*i+8:0x144+0x24*i+12]).hex(),u32(d,0x144+0x24*i+12),d[0x144+0x24*i]) for i in range(d[0])],[bytes(d[0xC+4*i:0x10+4*i]).hex() for i in range(6)]
def bags(s): return [bag(p) for p in s.seen if cmd(p)=='0A0A']
def lent(s): return [(bytes(p[0x44:0x48]).hex() if 0 else p) for p in s.seen if cmd(p)=='0106' and p[0x35]==0xB and ERASER in bytes(p[0x3C:0x5C]).hex()]
def taken(s,i): return [p for p in s.seen if cmd(p)=='010A' and p[0x34]==3 and u32(p,0x38)==i]
class P(Player):
    pass
def join(name,x):
    s=P(name,x); return s
def tool(s,act,i=None,slot=59): q=s.packet(1,5,60); q[0x34:0x38]=bytes([slot,act,0,0]); q[0x38:0x3C]=struct.pack('<I',i or s.tool); s.quiet(.02); s.take(); s.send(q); s.quiet(.15); return [p for p in s.seen if cmd(p)=='0105']
def hit(s,target,weapon=0xFFFFFFFF,cl=1,frm=None):
    q=s.packet(0xE,0,0x88); q[0x2C:0x30]=struct.pack('<I',1); struct.pack_into('<III',q,0x44,frm or s.lid,target,weapon); struct.pack_into('<3f',q,0x68,*s.at); q[0x38+0x4F]=cl
    s.quiet(.02); s.take(); s.send(q); r=s.until(s.g,'0E07'); s.quiet(.06); return dict(count=u32(r,0x30),points=u32(r,0x34),flags=u32(r,0x64),left=u32(r,0x6C),cl=r[0x30+0x67],draw=u32(r,0x30+0x54))
def tell(s,o,act): q=s.packet(0xF,0xA,0x70); struct.pack_into('<IHHIIH',q,0x2C,0,o['i'],0,o['word'],o['h'],o['t']); struct.pack_into('<HBBI',q,0x68,o['t'],act,1,0); s.quiet(.02); s.take(); s.send(q); s.quiet(.12); s.take()
def beam(s,o,most=12):
    """the eraser on a core, twice a second -> hits until it is pure"""
    s.go(o['pos'])
    for k in range(1,most+1):
        t=time.time(); r=hit(s,o['h'],s.tool,0); s.take(); ok(r['cl']==6 and r['points']==0,'core',o['pos'],'answers',r)
        if s.M[o['word']]&0x40000000: return k
        time.sleep(max(0,.5-(time.time()-t)))
    return 0
def growth(s,f,others=()):
    """one flower with its cores, start to end"""
    need=lst(f['p'],0x2C,12); cores=[o for o in s.O if o['t']==54 and set(lst(o['p'],0x4C))&set(need)]; ground=[o for o in s.O if o['t']==39 and set(lst(o['p'],0x10))&set(need)]; ok(len(cores)==4,'flower',f['pos'],'has',len(cores),'cores')
    s.go(f['pos']); ok(all(hit(s,f['h'])['count'] for _ in range(4)),'flower unanswered'); s.take(); ok(not s.M[f['word']],'the flower breaks before its cores are pure')
    for o in cores:
        ok(not s.M[o['word']],'core',o['pos'],'is marked on arrival',hex(s.M[o['word']])); s.go(o['pos']); tell(s,o,27); ok(s.M[o['word']]==0x10000000,'found core is marked',hex(s.M[o['word']])); hit(s,o['h']); s.take(); ok(s.M[o['word']]==0x10000000,'a weapon broke a core that is not pure')
        k=beam(s,o); ok(4<=k<=6,'core',o['pos'],'pure after',k,'hits'); ok(set(lst(o['p'],0x4C))<=s.F,'its flag did not come'); 
        for b in others: b.look(.2); ok(b.M[o['word']]==s.M[o['word']] and b.F==s.F,'the other sees another core',hex(b.M[o['word']]))
        ok(hit(s,o['h'],s.tool,0)['cl']==0,'a pure core still glows'); hit(s,o['h']); drops=sum(cmd(p)=='0A02' for p in s.seen); s.take(); ok(s.M[o['word']]&0x80000000,'a pure core does not break'); got.append(drops)
    s.go(f['pos']); hit(s,f['h'],s.tool,0); hit(s,f['h']); hit(s,f['h']); s.take(); ok(not s.M[f['word']],'the flower breaks after two hits, or by the eraser'); hit(s,f['h']); got.append(sum(cmd(p)=='0A02' for p in s.seen)); s.take(); ok(s.M[f['word']]==3,'the flower is not broken',s.M[f['word']]); return len(cores),len(ground)
def burn(s,o): s.go(o['pos']); return hit(s,s.lid,0xFFFFFFFF,0,o['h'])
got=[]
def arrived(s,row=None):
    """the loan came with the first block"""
    l=lent(s); ok(len(l)==1,'the eraser came',len(l),'times'); p=l[0]; s.tool=u32(p,0x3C); ok(0x1000<=s.tool<=0x1FFF and s.tool not in [i for i,*_ in s.bag[0]],'its number',hex(s.tool)); s.row=p[0x37]; free=[r for r in range(6) if s.bag[1][r]=='00000000']; ok(s.row==(1<<free[0] if free else 0),'palette row',s.row,'free',free); return s
def into(s): b=bags(s); return b[-1] if b else None
X=X[:-1]
if MODE=='back':
    k=json.load(open(KEEP)); s=join('SEEDK',k['x']); s.quiet(.5); b=into(s); ok(b and json.loads(json.dumps(b))==k['bag'],'the bag is another one:',b,'was',k['bag']); ok(not lent(s),'an eraser came at login'); ok(ERASER not in json.dumps(b),'an eraser in the bag or on the palette'); print('PASS' if not bad else 'FAIL','back:',len(b[0]),'items as before'); sys.exit(bad>0)
s=join('SEEDK' if MODE=='leave' else 'SEEDA',os.environ.get('XUID') or X+'a'); s.lid=0; s.at=(0,0,0); s.beaten={}; s.quiet(.5); s.bag=into(s); print('  bag at the start:',s.bag)
if MODE=='duo':
    b=join('SEEDB',X+'b'); b.lid=1; b.at=(0,0,0); b.quiet(.5); b.bag=into(b); s.take(); b.take()
    def inv(p,q_):
        q=p.packet(0x10,0x0A,0x70); q[0x2C:0x30]=struct.pack('<I',q_.gid); p.send(q); i=q_.until(q_.g,'100A'); q=q_.packet(0x10,0x0C,0x80); q[0x2C:0x3C]=i[0x2C:0x3C]; q[0x3C]=1; q[0x40:0x80]=i[0x3C:0x7C]; q_.send(q); p.until(p.g,'1005')
    s.to_counter(); b.to_counter(); s.quiet(.3); b.quiet(.3); inv(s,b); s.quiet(.3); b.quiet(.3); s.start(); b.until(b.g,'1015')
else: s.to_counter(); s.start()
def come(s,n,e,walk=True):      # arrive, but keep what came with it for a look
    keep=[]; s.F=set(); s.M=[0]*384
    if walk: del s.seen[:]; s.enter(n,e)
    z=next(p for p in reversed(s.seen) if cmd(p)=='020F'); s.n=n; s.zone=bytes(z); s.read(); s.quiet(.5)
come(s,1,None)
if MODE=='full':      # 60 things in the bag: no eraser, nobody stuck; and with one place less room, the 60th is the eraser's (added 2026-12-25)
    ok(not lent(s),'an eraser for a full bag'); s.take(); [s.kill(first,c) for e,o,w,first,c in s.fights()]; come(s,2,0); [s.kill(first,c) for e,o,w,first,c in s.fights()]; s.quiet(.3); print('PASS' if not bad else 'FAIL','full: no eraser, the mission ends as ever, out to',out(s)); sys.exit(bad>0)
arrived(s); s.take(); F=[o for o in s.O if o['t']==52]; C=[o for o in s.O if o['t']==54]; G=[o for o in s.O if o['t']==39]
print('  block 1: %d cores, %d flowers, %d places of bad ground, zone file %d bytes; eraser %X, palette row mask %d'%(len(C),len(F),len(G),len(s.zone),s.tool,s.row))
r=tool(s,1); ok(len(r)==1 and r[0][0x35]==1 and u32(r[0],0x38)==s.tool,'taking the eraser in hand is answered with',[bytes(x[0x2C:0x4C]).hex() for x in r])
if MODE=='leave':
    q=s.packet(1,9,124); q[0x34:0x64]=b'\xff'*48; rows=[bytes.fromhex(c) for c in s.bag[1]]; rows[0]=bytes.fromhex(ERASER); q[0x64:0x7C]=b''.join(rows); s.send(q); s.quiet(.4); json.dump({'x':os.environ.get('XUID') or X+'a','bag':s.bag},open(KEEP,'w')); print('PASS' if not bad else 'FAIL','leave: eraser in hand and on a saved palette, line gone'); sys.stdout.flush(); os._exit(bad>0)
if MODE=='solo':
    # what the eraser must not do, and what may not be done with it
    e,o,w,first,c=s.fights()[0]; s.go(o['pos']); a=hit(s,first,s.tool,0); z=hit(s,first,0xFFFFFFFF); ok(a['points']==0 and not a['flags'] and a['left']>0,'the eraser on an enemy:',a); no=s.boxes()[0][1]; ok(hit(s,no,s.tool,0)['flags']==0,'the eraser breaks a crate')
    for what,q in (('sell',lambda:s.packet(1,0xA,0x40)),('drop',lambda:s.packet(1,5,0x50))):
        m=q(); m[0x34:0x38]=bytes([4 if what=='sell' else 59,5 if what=='drop' else 0,1,0]); m[0x38:0x3C]=struct.pack('<I',s.tool)
        if what=='drop': m[0x3C:0x40]=struct.pack('<I',1)
        s.quiet(.02); s.take(); s.send(m); s.quiet(.2); ok(not any(cmd(p)=='0A02' for p in s.seen),what,'puts it on the floor'); ok(not any(cmd(p)=='0105' and p[0x35]==0x10 for p in s.seen),what,'answers with a dropped item')
    # the ground, before and after its core
    g=G[0]; full=burn(s,g); ok(full['points']>0,'the bad ground does not hurt',full); time.sleep(1); ok(burn(s,g)['points']==0,'the ground hurts again after a second'); time.sleep(2.3); ok(burn(s,g)['points']==full['points'],'not again after three')
    # a core cools down
    o=C[0]; s.go(o['pos']); tell(s,o,27); [hit(s,o['h'],s.tool,0) for _ in range(3)]; time.sleep(8.2); s.take(); ok(beam(s,o)>=4,'a core left alone does not cool down'); hit(s,o['h']); s.take(); s.M[o['word']]|=0
    F1=[f for f in F if o not in [x for x in C if set(lst(x['p'],0x4C))&set(lst(f['p'],0x2C,12))]][0]; print('  growth at (%d, %d): %s cores and places of ground'%(F1['pos'][0],F1['pos'][2],growth(s,F1)))
    for x in [x for x in G if set(lst(x['p'],0x10))&s.F]: ok(burn(s,x)['points']==0,'pure ground still hurts at',x['pos'])
    old=[(o['pos'],s.M[o['word']]) for o in s.O if o['t'] in(52,54)]
    [s.kill(first,c) for e,o,w,first,c in s.fights()]; s.look(.3); come(s,2,0); ok(not lent(s) and not bags(s),'the bag or a second eraser comes at the second block'); s.take()
    for f in [o for o in s.O if o['t']==52]: print('  block 2, growth at (%d, %d): %s'%(f['pos'][0],f['pos'][2],growth(s,f)))
    come(s,1,1); s.take(); ok([(o['pos'],s.M[o['word']]) for o in s.O if o['t'] in(52,54)]==old,'back in block 1 the marks are others:',[(o['pos'],hex(s.M[o['word']])) for o in s.O if o['t'] in(52,54)],old); come(s,2,0); s.take(); tool(s,1); [s.kill(first,c) for e,o,w,first,c in s.fights()]; s.quiet(.4); s.take()
    del s.seen[:]; place=out(s); s.send(s.packet(8,0x15,44)); s.quiet(.8); ok(len(taken(s,s.tool))==1,'on leaving the eraser goes',len(taken(s,s.tool)),'times'); ok(any(cmd(p)=='0105' and p[0x35]==2 and u32(p,0x38)==s.tool for p in s.seen),'it does not leave the hand'); print('  out to',place)
    r=tool(s,1); print('  asked for once more in the lobby: %d answers'%len(r)); q=s.packet(3,4,0x60); q[0x3F]=7; q[0x44:0x52]='/colony'.encode('utf-16-le'); s.take(); s.send(q); s.quiet(1.5); b2=into(s)
    if b2 is None: s.send(s.packet(2,0x1C,44)); s.quiet(1); s.send(s.packet(8,0x15,44)); s.quiet(1); b2=into(s)
    ok(b2 is not None and b2[1]==s.bag[1] and [x[:2]+x[3:] for x in b2[0]][:len(s.bag[0])]==[x[:2]+x[3:] for x in s.bag[0]],'the bag after:',b2,'before:',s.bag); ok(b2 is not None and ERASER not in json.dumps(b2),'an eraser in the bag'); print('  drops by core and flower:',got)
    other=next(m for m in mg.find(DB+'-Missions','Missions') if m['_id']=='Annihilation'); s.N['mission']=other; s.to_counter(); q=s.packet(0xC,1,48); q[0x2C:0x30]=struct.pack('<I',other['quest']); s.send(q); ok(not s.until(s.g,'0C02')[0x2C],'the next mission is refused')
    q=s.packet(8,7,60); q[0x2C:0x30]=struct.pack('<I',other['quest']); q[0x30:0x36]=struct.pack('<HHH',0xFFFF,0xFFFF,0xFFFF); s.take(); s.send(q); s.until(s.g,'0236'); s.send(s.packet(8,0x14,44)); s.quiet(.8); ok(not lent(s),'an eraser in an ordinary mission'); r=hit(s,0x401,s.bag[0][0][0]); ok(r['count']==1 and r['left']>=0,'a hit there',r); r=tool(s,1); ok(not r,'the eraser is still known'); print('  Annihilation afterwards: no eraser, hits count')
else:
    s.send(s.packet(8,8,48)); b.until(b.g,'0236'); b.send(b.packet(8,8,48)); come(b,1,0,False); arrived(b); b.take(); ok(b.tool!=s.tool,'both erasers have one number'); r=tool(b,1); s.quiet(.1); ok(any(cmd(p)=='0105' and u32(p,0x38)==b.tool and p[0x35]==1 for p in s.seen),'A does not see B take the eraser'); s.take()
    e,o,w,first,c=s.fights()[0]; ok(hit(s,b.lid,s.tool,0)['points']==0,'the eraser on a friend'); f=F[0]; o=[x for x in C if set(lst(x['p'],0x4C))&set(lst(f['p'],0x2C,12))][0]; s.go(o['pos']); b.go(o['pos']); tell(s,o,27); b.look(.1); ok(b.M[o['word']]==0x10000000,'B does not see the core A found')
    k=0
    while not s.M[o['word']]&0x40000000 and k<6: hit(s,o['h'],s.tool,0); hit(b,o['h'],b.tool,0); k+=1; s.take(); b.quiet(.05); time.sleep(.3)
    s.look(.2); ok(k in(2,3),'two erasers need',k,'rounds'); print('  two erasers together: pure after',k,'rounds'); growth(s,F[1],(b,))
    b.send(b.packet(0xC,0x0E,44)); b.until(b.g,'0236'); b.send(b.packet(8,0x15,44)); b.quiet(.6); ok(len(taken(b,b.tool))==1 or bags(b),'B gives up: the eraser goes',len(taken(b,b.tool)),'times, bags',len(bags(b))); print('  B leaves by the menu'); b.take()
    b.to_counter(); b.until(b.g,'0236'); b.send(b.packet(8,8,48)); come(b,1,0,False); ok(len(lent(b))==1,'B, late, gets the eraser',len(lent(b)),'times'); b.tool=u32(lent(b)[0],0x3C); b.take(); s.look(.2); ok([b.M[o['word']] for o in b.O if o['t'] in(52,54)]==[s.M[o['word']] for o in s.O if o['t'] in(52,54)],'B, late, sees other cores'); ok(s.F<=b.F,'B, late, lacks flags',s.F-b.F); print('  B back late: the same cores and flags, an eraser of their own')
    s.N['g'].close(); time.sleep(.6); b.look(.4); rest=[x for x in b.O if x['t']==54 and not b.M[x['word']]&0x40000000]; b.bag=b.bag; tool(b,1); ok(beam(b,rest[0])>=4,'B alone can not go on'); print('  A\'s line drops: B goes on alone')
print('PASS' if not bad else 'FAIL',MODE,NAME,RANK,n_ok,'checks,',bad,'wrong'); os.remove(FILE); sys.exit(bad>0)
