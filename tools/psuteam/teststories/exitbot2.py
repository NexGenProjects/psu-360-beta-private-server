"""The way out waits for its fight (added 2026-12-23): every block whose exit names a fight must be entered with the pad hidden, keep it hidden while one enemy
of that fight stands, and show it (flag 80) as the last one falls. usage: exitbot.py <account> <rows> <mission> <rank>"""
import sys,struct,json,os
W='E:/psu-work/lumia/scenes/'; T='E:/psu-work/npcs/repo/tools/'; sys.path[:0]=[T]
src=open(T+'layoutbot.py',encoding='utf-8').read(); src=src[:src.index('last = max(')].replace("os.path.abspath(__file__)","'%slayoutbot.py'"%T)
if os.environ.get('PSU_BOT_XUID'):      # the same player again, their character kept (added 2026-12-24)
    k=src.index("XUID = '"); src=src[:k]+"XUID = %r\n"%os.environ['PSU_BOT_XUID']+src[src.index('\n',k)+1:]
    if os.environ.get('PSU_BOT_BACK'): c_="    q = packet(0x0D, 2, 324)\n    q[0x30:0x144] = block\n    g.sendall(q)\n"; assert c_ in src; src=src.replace(c_,'')
exec(src)
_part=part
def part(x):
    try: return _part(x)
    except KeyError: return []
PAD=80
def flags(ps): return [struct.unpack('<I',p[at:at+4])[0] for p in ps if cmd(p)=='1205' or cmd(p)=='1206' for at in(0x2C,)]
import re; sl=re.sub('-+','-',''.join(c if c.isalnum() else '-' for c in NAME.lower())).strip('-'); n0=0
sys.path.insert(0,'E:/psu-work/full360') if 'nbl' not in sys.modules else None
import nbl
MISSION=next(m for m in json.load(open(sys.argv[2],encoding='utf-8'))['lists']['Missions'] if m['_id']==NAME)
def scenery(z):      # type 4 objects: place, model
    P=nbl.part(bytes(z[52:])); f=next(f for f in P['files'] if f['name']=='set_r0.rel'); d=P['body']; d=d[f['pos']:f['pos']+f['size']]; r=[]
    for at in range(0,len(d)-52,4):
        if d[at+10:at+12]!=b'\xff\xff' or struct.unpack_from('>H',d,at+14)[0]!=4: continue
        size,ptr=struct.unpack_from('>II',d,at+44)
        if 8<=size<=0x40 and ptr+size<=len(d): r.append((struct.unpack_from('>3f',d,at+20),struct.unpack_from('>H',d,ptr)[0]))
    return r
def goals(z):      # every goal (type 27, 0x6C bytes) of the block's set file as the beta reads it: place, the flags it appears on (+0x5C, 8211FDC0), their mode (+5)
    P=nbl.part(bytes(z[52:])); f=next(f for f in P['files'] if f['name']=='set_r0.rel'); d=P['body']; d=d[f['pos']:f['pos']+f['size']]; r=[]
    for at in range(0,len(d)-52,4):
        if d[at+10:at+12]!=b'\xff\xff' or struct.unpack_from('>H',d,at+14)[0]!=27: continue
        size,ptr=struct.unpack_from('>II',d,at+44)
        if size==0x6C and ptr+size<=len(d): r.append((struct.unpack_from('>3f',d,at+20),[x for x in struct.unpack_from('>8H',d,ptr+0x5C) if x!=0xFFFF],d[ptr+5]))
    return r
for n in range(1,len(blocks)+1):
    del seen[:]; got=enter(n,None if n==1 else 0)
    z=next(p for p in reversed(seen) if cmd(p)=='020F'); G=goals(z); D=[d for d in part('Doors') if d['block']==n and d.get('kind') in('next','end')]      # as the game reads them (added 2026-12-23)
    want4=[o for m in [MISSION] for o in m.get('objects',[]) if o['block']==n and o['kind']=='scenery']      # Sega's scenery (added 2026-12-23)
    if want4:
        have4=scenery(z)
        for o in want4:
            if not any(abs(p[0]-o['x'])<1 and abs(p[2]-o['z'])<1 and mo==o['model'] for p,mo in have4): raise SystemExit('block %d: scenery %s is not in its file: %s'%(n,o['id'],have4))
        print('block',n,len(want4),'scenery objects in its file')
    for d in D:
        need=[199] if d.get('afterFlags') else [] if not d.get('afterFight') else [PAD] if d['afterFight']!='boss' else [next(r['flag_defeat'] for r in json.load(open(T+'../sheets/bosses.json',encoding='utf-8'))['rows'] if r['place']=='%s-%d'%(sl,n))]
        near=[f for p,f,mode in G if abs(p[0]-d['x'])<1 and abs(p[2]-d['z'])<1 and abs(p[1]-d['y'])<1]
        if need not in near: raise SystemExit('block %d: %s should wait on %s, the game gets %s'%(n,d['_id'],need,G))
        print('block',n,d['_id'],'stands at its place and', 'waits on flag %d'%need[0] if need else 'is open from the start')
    locks=[d for d in part('Doors') if d['block']==n and (d.get('afterFight') or d.get('afterFlags')) and d['kind'] in('next','end')]
    if not locks: continue
    if locks[0]['afterFight']=='boss':      # a real boss: hit it until its flag comes (bosses.json flag_defeat)
        FL=next(r['flag_defeat'] for r in json.load(open(T+'../sheets/bosses.json',encoding='utf-8'))['rows'] if r['place']=='%s-%d'%(sl,n)); quiet(.5)
        def out(): return [p for p in seen if p[4]==0x12 and len(p)<200 and struct.pack('<I',FL) in bytes(p[0x2C:])]
        if out(): raise SystemExit('block %d: the way on is there before the boss falls'%n)
        g.settimeout(5); k=0; NM=bytes.fromhex('02040000640001FFFFFF0000')
        def bm(sub,size,tail=b''): q=packet(0x11,sub,size); q[0x2C:0x38]=NM; q[0x38:0x38+len(tail)]=tail; g.sendall(q)
        B=next(r for r in json.load(open(T+'../sheets/bosses.json',encoding='utf-8'))['rows'] if r['place']=='%s-%d'%(sl,n))
        bm(5,0x44,struct.pack('<3f',*B['pos'])); bm(0x12,0x38); until(g,'1113'); bm(2,0x40,struct.pack('<IHH',0,1,0)); quiet(.5)
        while k<3000 and not out():
            k+=1; hit(0x402)
            if k%50==0: quiet(.05)
        quiet(.5)
        if not out(): print('block %d: the bot could not beat the boss (%d hits), going on'%(n,k)); n0+=1; continue
        n0+=1; print('block',n,locks[0]['_id'],'waited for the boss,',k,'hits, then came out'); continue
    F=sorted((e for e in part('Enemies') if e['block']==n),key=lambda e:e['_id']); quiet(.2)
    own=locks[0].get('afterFlags') or []; PAD=199 if own else 80      # a way on that waits for flags (added 2026-12-24)
    wants=[i for i,e in enumerate(F) if e.get('raisesFlag') in own] if own else [i for i,e in enumerate(F) if e['_id']==locks[0]['afterFight']]
    other=[f for f in own if f not in [F[i]['raisesFlag'] for i in wants]]; at=0; early=None
    order=[]
    for i,waves in enumerate(got):
        count=sum(c for w in waves for _,c in w); most=max(sum(c for _,c in w) for w in waves); order.append((at,count)); at+=30 if (count if len(waves)>1 else most)>9 else 10
    def pads(): return [p for p in seen if p[4]==0x12 and struct.pack('<I',PAD) in bytes(p[0x2C:])and len(p)<200]
    if pads(): raise SystemExit('block %d: the pad is out before the fight'%n)
    c=0
    for w,want in enumerate(wants):
        a,k=order[want]; c+=k
        for e in range(k):
            if e==k-1 and w==len(wants)-1:
                quiet(.2)
                if pads(): raise SystemExit('block %d: the pad came out with one enemy left'%n)
            for _ in range(60000):
                if hit(0x400+a+e+1)&0x20000: break
            else: raise SystemExit('block %d: %s enemy %d would not go down'%(n,F[want]['_id'],e+1))
    if other:
        quiet(.4)
        if pads(): raise SystemExit('block %d: the way on is out although flags %s are not raised'%(n,other))
        n0+=1; print('block',n,locks[0]['_id'],'stays shut after',c,'enemies: it also waits for flags',other,'which a play or a box raises'); continue
    quiet(.4)
    if not pads(): raise SystemExit('block %d: the pad never came out (%s), last packets %s'%(n,own or locks[0]['afterFight'],[cmd(p) for p in seen[-12:]]))
    n0+=1; print('block',n,locks[0]['_id'],'waited for',[F[i]['_id'] for i in wants],c,'enemies, then came out')
import re,os      # a story whose last scene leaves for a lobby of its own quest: the mission must be over, in a lobby (added 2026-12-23)
LAST=None
for r in json.load(open(T+'../sheets/story_scenes.json',encoding='utf-8'))['rows']:
    if r['place']!='%s-%d'%(sl,len(blocks)): continue
    j=json.load(open('E:/psu-work/lumia/scenes/out/scripts/%s.json'%r['script'],encoding='utf-8'))
    for x in j['routines']:
        w=x['words']
        for i in range(len(w)-8):
            if w[i]==w[i+2]==w[i+4]==2 and 200000<w[i+1]<300000: LAST=(w[i+1],w[i+3],w[i+5])
if LAST:
    del seen[:]; q=packet(8,7,60); q[0x2C:0x36]=struct.pack('<IHHH',LAST[0],LAST[1],LAST[2],0); g.sendall(q); quiet(1.5)
    c=[cmd(p) for p in seen]; log=open(os.environ['MELTY_NET_DIR']+'/server.log',encoding='utf-8',errors='replace').read()[-60000:]
    i=log.rfind('area change quest %d'%LAST[0]); tail=log[i:]; done=re.findall(r'finished .* through its last door, back to ([^\n]*)',tail)
    if '0205' not in c or not done: raise SystemExit('the ending %s: %s'%(LAST,[l[13:140] for l in tail.split('\n') if 'INFO' in l][:6]))
    print('the ending asks for quest %d map %d: mission over, back to'%(LAST[0],LAST[2]),done[0].strip())
print('PASS',NAME,n0,'exits')
