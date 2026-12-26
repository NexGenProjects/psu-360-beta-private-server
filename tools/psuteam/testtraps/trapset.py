"""Fake players among Sega's turrets, traps, bad ground and checkpoints of an ordinary mission (its "Set" list), as the game uses them; every number is worked out from the zone file the player is sent, nothing from the server.
usage: trapset.py solo|duo|look <database base> <mission[;mission]> [rank]     (server: server.sh; added 2026-12-25)
Each trap once, as soon as it is there and awake: its answers (19, 29), its exact share of full health, its rhythm, too far away, broken after exactly its hits, or used up; its flags, its mark, its drops; nothing after that.
Rounds: on arrival; once the fights are won; once everything of Sega's has been worked (setbot's play); once every flag it sleeps on is on. duo: the second player sees the same, can't take the first one's hits,
and one who comes late finds the broken ones broken."""
import sys,os,struct,time,collections
sys.dont_write_bytecode=True; MODE,DB,NAMES=sys.argv[1:4]
if ';' in NAMES:
    import subprocess; sys.exit(max(subprocess.call([sys.executable,'-X','utf8','-B',__file__,MODE,DB,n]+sys.argv[4:]) for n in NAMES.split(';')))
exec(compile(open('E:/psu-work/psuteam/repo/tools/psuteam/testtraps/player.py',encoding='utf-8').read(),'player','exec'))
TR=(39,43,44); LISTS={43:dict(wait=(0x20,0x1C),gone=(0x30,0x1D),up=0x40,sleep=(0x50,0x1E),off=(0x60,0x1F)),44:dict(wait=(0x28,0x24),gone=(0x38,0x25),up=0x48,sleep=(0x58,0x26)),39:dict(wait=(0x20,0xD),gone=(0x30,0xE),sleep=(0x10,0xC))}
u32=lambda p,a:struct.unpack('<I',p[a:a+4])[0]; ff=lambda p,a:struct.unpack_from('>f',p,a)[0]; COUNT_=collections.Counter(); bad=0
def on(o,k,F,empty):
    x=LISTS[o['t']].get(k); return empty if x is None else SV.met(lst(o['p'],x[0]),o['p'][x[1]],F,empty)
shown=lambda o,F:on(o,'wait',F,True) and not on(o,'gone',F,False)
awake=lambda o,F:not on(o,'sleep',F,False) and not on(o,'off',F,False)
def fail(*x):
    global bad
    bad+=1; print('  !!',NAME,*x)
def ok(c,*x):
    if not c: fail(*x)
    return c
def tell(s,o,act,value=0,quiet=.12):
    """the game's own word about an object, its identity as the zone file gives it; -> what this player hears"""
    q=s.packet(0xF,0xA,0x70); struct.pack_into('<IHHIIH',q,0x2C,0,o['i'],0,o['word'] if o['word'] is not None else 0xFFFFFFFF,o['h'],o['t']); q[0x44:0x5C]=b'\xff'*24; struct.pack_into('<II',q,0x44,s.lid,o['h']); struct.pack_into('<HBBI',q,0x68,o['t'],act,1,value)
    s.quiet(.02); s.take(); s.send(q); s.quiet(quiet); return list(s.seen)
said=lambda S:[struct.unpack('<4I',p[0x2C:0x3C]) for p in S if cmd(p)=='1211']
marked=lambda S:[(struct.unpack('<H',p[0x2C:0x2E])[0],u32(p,0x30)) for p in S if cmd(p)=='1213']
def strike(s,a,b,pos=(0,0,0),n=1):
    """n hits in one message, a on b -> [(counted, points, left, flags)]"""
    q=s.packet(0xE,0,0x38+0x50*n); q[0x2C:0x30]=struct.pack('<I',n)
    for i in range(n): struct.pack_into('<III',q,0x38+0x50*i+0xC,a,b,0xFFFFFFFF); struct.pack_into('<3f',q,0x38+0x50*i+0x30,*pos)
    s.quiet(.02); s.take(); s.send(q); r=s.until(s.g,'0E07'); s.quiet(.05); return [(u32(r,0x30+0x68*i),u32(r,0x34+0x68*i),u32(r,0x6C+0x68*i),u32(r,0x64+0x68*i)) for i in range(n)]
def hurts(s,o,label):
    """the trap hits this player as its settings say, and no more"""
    t0=time.time(); p=o['p']; t=o['t']; pct={43:lambda:F16(p,0xA),44:lambda:F16(p,0x18),39:lambda:p[2]}[t](); r=strike(s,o['h'],s.lid)[0]
    if pct: lo,hi=s.full; s.full=(max(lo,-(-r[1]*100//pct)),min(hi,((r[1]+1)*100-1)//pct))      # what full health can be, by every share taken so far (it grows with a level won in a fight): 112 for a new character
    if not ok(r[0]==1 and (r[1]==0 if not pct else s.full[0]<=s.full[1]),label,'hits for',r,'which is not %d%% of any full health the hits before allow'%pct): s.full=(1,99999); return
    if t==43:
        n=F16(p,0xC); every=max(.05,ff(p,0x10)); a=time.time(); got=sum(x[0] for x in strike(s,o['h'],s.lid,n=min(n+6,60))); most=n-1+1+int((time.time()-a)/every)
        ok(n-1<=got<=most,label,'a volley of',n,'lets',got+1,'hits through at once')
    else:
        ok(strike(s,o['h'],s.lid)[0][0]==0,label,'hits twice at once'); gap=ff(p,8) if t==39 else .5
        if (t,'rhythm') not in once: once.add((t,'rhythm')); time.sleep(max(0,t0+gap*.5-.05-time.time())); ok(strike(s,o['h'],s.lid)[0][0]==0,label,'hits again after half its time'); time.sleep(max(0,t0+gap-time.time())); ok(strike(s,o['h'],s.lid)[0][0]==1,label,'does not hit again after',gap,'s'); COUNT_['rhythm %d'%t]+=1
    COUNT_['%d hits for %d%%'%(t,pct)]+=1
    far={43:lambda:ff(p,4)+200,44:lambda:ff(p,8)+ff(p,0xC)*30+(F16(p,0x22) if p[0x21] else 0)+100,39:lambda:ff(p,4)*30+60}[t]()+15
    if t!=43: time.sleep(max(0,min(3.2,ff(p,8) if t==39 else .5)) if (t,'far') not in once else 0)
    else: time.sleep(min(5.2,max(.05,ff(p,0x10))+.05) if (t,'far') not in once else 0)
    s.go((o['pos'][0]+far,o['pos'][1],o['pos'][2])); ok(strike(s,o['h'],s.lid)[0][0]==0,label,'hits from',int(far),'away'); s.go(o['pos'])
    if (t,'far') not in once: once.add((t,'far')); ok(strike(s,o['h'],s.lid)[0][0]==1,label,'does not hit from near after the far one was refused'); COUNT_['far %d'%t]+=1
def drops(S): return sum(cmd(p)==GROUND for p in S)
def end(s,o,label,others=()):
    """broken by hits, or used up; then nothing more"""
    p=o['p']; t=o['t']; up=[f for f in lst(p,LISTS[t]['up']) if f<0x1000]; hit=p[0xF if t==43 else 0x1B]; need=p[0x1B] if t==43 else F16(p,0x1C); old=set(s.F); S=[]
    if hit>=128:
        ok(strike(s,s.lid,o['h'],o['pos'])[0][0]==0,label,'can be hit though it can not'); COUNT_['%d not to be hit'%t]+=1
        if t==43 or p[2]!=0: return False
    if hit<128 and not(t==44 and p[2]==0 and o['i']%2):
        for k in range(1,need+1):
            w=([s]+list(others))[k%(1+len(others))]; r=strike(w,w.lid,o['h'],o['pos'])[0]; s.quiet(.05); ok(r[0]==1 and bool(r[3]&0x20000)==(k==need),label,'hit',k,'of',need,'says',r); S+=s.seen
            if k<need: s.look(.03); ok(not s.M[o['word']]&1,label,'is broken after',k,'of',need)
        COUNT_['%d broken by %d hits%s'%(t,need,' of both players' if others and need>1 else '')]+=1
    else:
        S=tell(s,o,12); ok(marked(S) and marked(S)[-1]==(o['word'],marked(S)[-1][1]|1),label,'used up, but its mark is',marked(S)); s.take(); S+=tell(s,o,20); COUNT_['%d used up'%t]+=1
    s.quiet(.1); S+=s.seen; new,_=s.look(.1); now=s.F-old
    ok(s.M[o['word']]&1,label,'has no mark as gone'); ok(set(up)<=s.F,label,'did not raise',up); ok(not now-set(up)-OWN or not up and not now-OWN or all(any(f in lst(d['p'],0x5C) for d in s.O if d['t']==27) for f in now-set(up)-OWN),label,'raised',now,'and not',up)
    if up: COUNT_['%d raises flags'%t]+=1
    if t==44 and p[0x1E]<128 and hit<128: COUNT_['44 could drop']+=1; COUNT_['44 dropped']+=drops(S)
    ok(not said(tell(s,o,19)) and not said(tell(s,o,29,7)),label,'gone, but it still answers')
    for b in others: b.look(.15); ok(b.M[o['word']]&1 and b.F==s.F,label,'the other player sees mark',b.M[o['word']],'flags',b.F^s.F)
    if (t,'late') not in once: once.add((t,'late')); time.sleep(3.3); ok(strike(s,o['h'],s.lid)[0][0]==0,label,'gone 3 s ago, but it hits'); COUNT_['gone, no more hits %d'%t]+=1
    return True
def answers(s,o,label,others=()):
    t=o['t']; h=o['h']
    if t==39: return
    if t==43:
        ok(said(tell(s,o,19,s.lid))==[(h,s.lid,2,0)],label,'sees someone, no answer'); ok(said(tell(s,o,29,0x1234))==[(h,0x1234,9,0)],label,'shoots, no answer')
        for b in others: b.quiet(.05); ok(said(b.seen)[-1:]==[(h,0x1234,9,0)],label,'the other player does not see it shoot')
    else:
        if F16(o['p'],0)==3: S=tell(s,o,19,2); ok(marked(S)==[(o['word'],0x20)] and not said(S),label,'sticks to seat 2:',marked(S),said(S)); COUNT_['44 sticks']+=1
        S=tell(s,o,19,0); ok(marked(S)==[(o['word'],0)] and said(S)==[(h,0,2,0)],label,'goes off:',marked(S),said(S))
        for b in others: b.quiet(.05); ok(said(b.seen)[-1:]==[(h,0,2,0)],label,'the other player does not see it go off')
        if o['p'][0x21]: ok(said(tell(s,o,29,0x4321))==[(h,0x4321,9,0)],label,'swings, no answer'); COUNT_['44 swings']+=1
    COUNT_['%d answers'%t]+=1
def traps(s,when,done,others=()):
    for o in s.O:
        if o['t'] not in TR or o['i'] in done: continue
        label='block %d, %s: %s %d at (%d, %d)'%(s.n,when,{39:'bad ground',43:'turret',44:'trap'}[o['t']],o['i'],o['pos'][0],o['pos'][2])
        s.go(o['pos'])
        if not shown(o,s.F) or not awake(o,s.F):
            if (o['i'],when) not in slept: slept.add((o['i'],when)); ok(strike(s,o['h'],s.lid)[0][0]==0,label,'is not there or asleep, but it hits'); COUNT_['%d asleep or away: no hit'%o['t']]+=1
            if not shown(o,s.F) and o['t']!=39: ok(strike(s,s.lid,o['h'],o['pos'])[0][0]==0,label,'is not there, but can be hit')
            continue
        done.add(o['i']); answers(s,o,label,others); hurts(s,o,label)
        for b in others: ok(strike(b,o['h'],s.lid)[0][0]==0,label,"hits the other player's character on this one's word")
        if o['t']!=39 and (when!='alone' ): end(s,o,label,others)
def flag(s,f): q=s.packet(4,4,52); struct.pack_into('<II',q,0x2C,f,0); s.send(q); s.look(.1)
def point(s,others=()):
    for o in s.O:
        if o['t']!=49: continue
        w=lst(o['p'],0x1C)
        s.go((o['pos'][0]+200,o['pos'][1],o['pos'][2])); ok(not marked(tell(s,o,3)),'block',s.n,'a checkpoint lights from 200 away'); s.go((o['pos'][0]+12,o['pos'][1],o['pos'][2])); S=tell(s,o,3); ok(marked(S)==[(o['word'],1)],'block',s.n,'the checkpoint does not light:',marked(S)); s.look(.05); COUNT_['checkpoints'+(' that come out later' if w else '')]+=1
        for b in others: b.look(.1); ok(b.M[o['word']]==1,'block',s.n,'the other player sees no light')
def strangers(s):
    for h in(0x9999,max([o['h'] for o in s.O if o['h']!=0xFFFFFFFF] or [0x400])+3): ok(strike(s,h,s.lid)[0][0]==0,'block',s.n,'%X hits, and nothing is there'%h)
def right(s):
    S=SETS.get(s.n)
    if not S: return
    mine=s.O[-len(S['objects']):]; [ok(o['t']==x[1] and o['p'].hex()==x[8] and all(abs(a-b)<.01 for a,b in zip(o['pos'],x[2:5])),'block',s.n,'object',o['i'],'is not the list\'s',x[:5]) for o,x in zip(mine,S['objects'])]; ok(len(s.zone)<61000,'zone file',len(s.zone)); COUNT_['objects as the list has them']+=len(mine); global big; big=max(big,len(s.zone))
import re; GROUND=(lambda m:'%02X%02X'%(int(m[1],16),int(m[2],16)))(re.search(r'class GroundItem\b.*?Category = (0x\w+), Sub = (0x\w+)',open(TOOLS+'../server/Generated/Packets.g.cs',encoding='utf-8-sig').read(),re.S)); once=set(); slept=set(); big=0
def fights(s):
    for e,o,w,first,c in s.fights():
        if not(w is None or w in s.F) or (s.n,e['_id']) in fallen: continue
        fallen.add((s.n,e['_id'])); s.go(SP(s.n)); s.kill(first,c)
        s.full=(1,99999)
    s.look(.4)
fallen=set(); traponly=all(x.get('only')=='traps' for x in D['Set'])
if MODE=='look':      # every block's file only: the list whole in it, its size
    s=Player('TRAPLOOK',X); s.lid=0; s.beaten={}; s.to_counter(); s.start()
    for n in range(1,len(BLOCKS)+1): s.arrive(n,None if n==1 else 0); right(s)
    print('PASS' if not bad else 'FAIL %d'%bad,NAME,'largest zone file',big,dict(COUNT_)); os.remove(FILE); sys.exit(bad>0)
if MODE=='solo':
    s=Player('TRAPSET',X); s.lid=0; s.full=(112,112); s.beaten={}; s.to_counter(); s.start()
    for n in range(1,len(BLOCKS)+1):
        s.arrive(n,None if n==1 else 0); s.first=set(s.F); right(s); s.full=(112,112) if n==1 else (1,99999); done=set(); c0=sum(COUNT_.values())
        if SETS.get(n) or any(o['t']==49 for o in s.O): strangers(s); point(s)
        if not SETS.get(n): fights(s); continue
        traps(s,'on arrival',done); fights(s); fights(s); traps(s,'fights won',done)
        if not traponly:      # what is not a trap first, so that each trap is still tried here; then the rest, traps and all
            play(s,SP(n),True,skip=lambda k,o:k=='object' and o['t'] in TR); traps(s,'all worked',done); play(s,SP(n),True); done|={o['i'] for o in s.O if o['t'] in(43,44) and s.M[o['word']]&1}; traps(s,'all worked again',done)
        for o in s.O:
            if o['t'] in TR and o['i'] not in done:      # what a script or another package's things would do: its flags by hand
                for f in lst(o['p'],LISTS[o['t']]['wait'][0]):
                    if f<0x1000 and f not in s.F: flag(s,f)
        traps(s,'flags by hand',done); left=[(o['t'],o['i'],lst(o['p'],LISTS[o['t']]['wait'][0]),lst(o['p'],LISTS[o['t']]['sleep'][0]),sorted(s.F)) for o in s.O if o['t'] in TR and o['i'] not in done]
        for t,i,*x in left[:4]: print('   left',n,t,i,*x)
        COUNT_['never seen awake']+=len(left)
        for o in s.O:      # bad ground is pure once its flag is on
            fl=[f for f in lst(o['p'],0x10) if f<0x1000 and f not in s.F] if o['t']==39 and shown(o,s.F) else []
            if fl: s.go(o['pos']); time.sleep(3.1 if ('pure' not in once) else 0); flag(s,fl[0]); once.add('pure'); ok(strike(s,o['h'],s.lid)[0][0]==0,'block',n,'bad ground',o['i'],'is pure, but it hits'); COUNT_['39 pure: no hit']+=1
        broken={tuple(round(x) for x in o['pos']) for o in s.O if o['t'] in(43,44) and s.M[o['word']]&1}; lit_=[o['word'] for o in s.O if o['t']==49]
        if n>1:      # out and in again: a block left empty is made anew with other numbers
            s.arrive(n-1,1); s.arrive(n,0); g={tuple(round(x) for x in o['pos']) for o in s.O if o['t'] in(43,44) and s.M[o['word']]&1}; ok(broken<=g,'block',n,'again: these are whole again',sorted(broken-g)[:4]); ok(all(s.M[o['word']]&1 for o in s.O if o['t']==49),'block',n,'again: the checkpoint is dark'); COUNT_['still broken after going out and in']+=len(broken)
            live=next((o for o in s.O if o['t']==43 and not s.M[o['word']]&1 and shown(o,s.F) and awake(o,s.F)),None)
            if live: s.go(live['pos']); time.sleep(.3); ok(strike(s,live['h'],s.lid)[0][0]==1,'block',n,'again: turret',live['i'],'does not hit under its new number'); COUNT_['hits under its new number']+=1
    print('PASS' if not bad else 'FAIL %d'%bad,NAME,RANK,'largest zone file',big,dict(COUNT_)); os.remove(FILE); sys.exit(bad>0)
a=Player('TRAPA',X[:-1]+'a'); b=Player('TRAPB',X[:-1]+'b'); a.beaten=b.beaten={}; a.lid,b.lid=0,1; a.full=b.full=(112,112)
def inv(p,q_):
    q=p.packet(0x10,0x0A,0x70); q[0x2C:0x30]=struct.pack('<I',q_.gid); p.send(q); i=q_.until(q_.g,'100A'); q=q_.packet(0x10,0x0C,0x80); q[0x2C:0x3C]=i[0x2C:0x3C]; q[0x3C]=1; q[0x40:0x80]=i[0x3C:0x7C]; q_.send(q); p.until(p.g,'1005')
def both_in(p,n): p.send(p.packet(8,8,48)); p.arrive(n,0,False)
def go_on(p,n,e): p.arrive(n,e); p.send(p.packet(8,8,48)); p.look(.2)
a.to_counter(); b.to_counter(); a.quiet(.3); b.quiet(.3); inv(a,b); a.quiet(.3); b.quiet(.3); a.start(); b.until(b.g,'1015'); a.arrive(1,None); a.send(a.packet(8,8,48)); b.until(b.g,'0236'); both_in(b,1); a.look(); n=1
while not SETS.get(n): go_on(a,n+1,0); go_on(b,n+1,0); a.look(.2); n+=1
right(a); right(b); ok([o['h'] for o in a.O]==[o['h'] for o in b.O],'the two number the block otherwise'); T0=[o for o in a.O if o['t'] in TR]
point(a,[b]); late=[]
if n<len(BLOCKS) or n>1: m=n-1 if n>1 else n+1; go_on(b,m,1 if m<n else 0)      # B leaves the block, A breaks what it can alone; B, back, finds it broken
d1=set(); half=[o for o in T0 if o['t']!=39][::2]; O_=a.O; a.O=[o for o in O_ if o not in T0 or o in half]; traps(a,'the other away',d1); a.O=O_
if n<len(BLOCKS) or n>1: go_on(b,n,0 if n>1 else 1); a.look(.2); ok(a.M==b.M,'B, back late, has other marks',[i for i in range(384) if a.M[i]!=b.M[i]][:8]); ok(a.F==b.F,'B, back late, has other flags',a.F^b.F); COUNT_['broken for one who comes late']+=sum(a.M[o['word']]&1 for o in half); COUNT_['checkpoint lit for one who comes late']+=sum(b.M[o['word']]&1 for o in b.O if o['t']==49)
d=set(d1); a.O,b.O=[o for o in a.O],[o for o in b.O]; fights(a); b.look(.2); w=dict(once=once)
traps(a,'both here',d,[b])
# three hits by two players break one turret: found among what is left, or not at all
print('PASS' if not bad else 'FAIL %d'%bad,'duo',NAME,RANK,dict(COUNT_)); os.remove(FILE); sys.exit(bad>0)
