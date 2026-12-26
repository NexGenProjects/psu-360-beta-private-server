"""Every trap of a story's blocks as the game uses it (added 2026-12-24): it sees the player (0F0A 19) and wants 1211 with 2, it shoots (29) and wants 9, its hit takes its percentage of the
player's full health, and a trap switched off (12) gets no more answers. The identities are read from the block file, as the game does. usage: trapbreak.py <account> <rows> <mission> <rank>
lumia/scenes/tools/trapbreak.py, but a turret breaks at the hit its settings name (+0x1B), not at the first (added 2026-12-25)"""
_s=open('E:/psu-work/lumia/scenes/tools/trialbot.py',encoding='utf-8').read(); exec(_s[_s.index('import re\n'):_s.index('NAT=None')])
sys.path.insert(0,W+'tools'); ROWS=json.load(open(T+'../sheets/story_scenes.json',encoding='utf-8'))['rows']; bad=0; n0=0
doc_=json.load(open(sys.argv[2],encoding='utf-8')); BX=doc_['boxes'].get(NAME,[])

PF={}
def traps(z):
    P=nbl.part(bytes(z[52:])); f=next(f for f in P['files'] if f['name']=='set_r0.rel'); d=P['body']; d=d[f['pos']:f['pos']+f['size']]; rows=[]
    best=[]
    for at in range(0,len(d)-52,4):      # the object list: a count (u16), then a pointer to its rows, 0x34 each, just behind it
        ptr=struct.unpack_from('>I',d,at)[0]
        if ptr!=at+4: continue
        for back in(2,4,6,8):
            c=struct.unpack_from('>H',d,at-back)[0] if at>=back else 0
            if c>len(best) and ptr+52*c<=len(d) and all(struct.unpack_from('>H',d,ptr+52*k+14)[0]<0x80 for k in range(c)): best=[ptr+52*k for k in range(c)]
    rows=best
    r=[]
    for j,at in enumerate(rows):
        if struct.unpack_from('>H',d,at+14)[0]==43: ptr=struct.unpack_from('>I',d,at+48)[0]; PF[j]=(d[ptr+0xF],d[ptr+0x1B]); r.append((j,struct.unpack_from('>3f',d,at+20),struct.unpack_from('>H',d,ptr+10)[0]))
    return r,len(rows)
def say(j,handle,action,value): 
    q=packet(0xF,0xA,0x70); q[0x2C:0x44]=struct.pack('<IHHIIIHH',0,j,0x1005,0x100+j,handle,43,handle&0xFF,0x18AC); struct.pack_into('<II',q,0x44,0,handle); q[0x4C:0x5C]=b'\xff'*16; struct.pack_into('<HBBI',q,0x68,43,action,1,value); del seen[:]; g.sendall(q); quiet(.12)
def answers(): return [struct.unpack('<4I',p[0x2C:0x3C]) for p in seen if cmd(p)=='1211']
def hurt(handle):
    q=packet(0xE,0,136); q[0x2C:0x30]=struct.pack('<I',1); q[0x44:0x50]=struct.pack('<III',handle,0,0xFFFFFFFF); g.sendall(q); a=until(g,'0E07'); return struct.unpack('<I',a[0x34:0x38])[0],struct.unpack('<I',a[0x6C:0x70])[0]
total=0
for n in range(1,len(blocks)+1):
    del seen[:]; enter(n,None if n==1 else 0); quiet(.5); z=next(p for p in reversed(seen) if cmd(p)=='020F'); T_,N=traps(z)
    if not T_: continue
    out=[]; full=None
    for k,(j,pos,share) in enumerate(T_):
        h=0x500+j; say(j,h,19,0); a=answers(); say(j,h,29,0x1234); b=answers(); ok=a==[(h,0,2,0)] and b==[(h,0x1234,9,0)]
        if not ok: bad+=1; print('!! trap',j,'answers',a,b)
        if k<3 or share!=T_[k-1][2]:
            d,left=hurt(h); out.append((j,share,d,left))
            if d<=0: bad+=1; print('!! trap',j,'takes nothing',d)
    print('block',n,len(T_),'traps of',N,'objects; (number, percent, damage, HP left):',out[:6]); total+=len(T_)
    # a player's hit breaks one that can be hit, and only that one (added 2026-12-25)
    for k,(j,pos,share) in enumerate(T_[1:4],1):
        h=0x500+j; f,need=PF[j]; can=f<0x80; good=True; note=[]
        for k_ in range(1,(need if can else 1)+1):
            del seen[:]; q=packet(0xE,0,136); q[0x2C:0x30]=struct.pack('<I',1); q[0x44:0x50]=struct.pack('<III',0,h,0xFFFFFFFF); q[0x5C:0x68]=struct.pack('<3f',*pos); g.sendall(q); a=until(g,'0E07'); quiet(.2)
            got=struct.unpack('<I',a[0x30:0x34])[0]; dead=bool(struct.unpack('<I',a[0x64:0x68])[0]&0x20000); say(j,h,19,0); after=len(answers()); note.append((got,dead,after)); good=good and ((got==1 and dead==(k_==need) and (after==0)==(k_==need)) if can else (got==0 and after))
        print('   trap',j,'takes %d hits'%need if can else 'not attackable','(counted, broken, answers after each):',note,'ok' if good else 'WRONG'); bad+=not good
    j,pos,share=T_[0]; h=0x500+j; say(j,h,12,0); m=[1 for p in seen if cmd(p)=='1213']; say(j,h,19,0)
    if not m or answers(): bad+=1; print('!! a trap switched off still answers')
    q=packet(0xE,0,136); q[0x2C:0x30]=struct.pack('<I',1); q[0x44:0x50]=struct.pack('<III',0x9999,0,0xFFFFFFFF); g.sendall(q); a=until(g,'0E07')
    if struct.unpack('<I',a[0x34:0x38])[0]: bad+=1; print('!! an unknown attacker hurts')
bad+=total==0
print('PASS' if not bad else 'FAIL',NAME,total,'traps')
