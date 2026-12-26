"""What a computer partner is seen to hold: cardbot.py with every 0105 read as the game reads it (added 2026-12-25). Story partner cards (added 2026-12-24). usage: cardbot.py <account> <rows> <mission> <rank> earn | use | gone
earn: finish The Mask 2 Story, the card comes. use: logged in again it is still listed; invited, they sit in the party, come into an ordinary mission, their swing hurts an enemy (and only that),
nothing hurts them. gone: the card is not listed and the invite is refused."""
import sys; HOW=sys.argv.pop()
_s=open('E:/psu-work/lumia/scenes/tools/trialbot.py',encoding='utf-8').read(); exec(_s[_s.index('import re\n'):_s.index('NAT=None')])
bad=0
def check(what,good):
    global bad; print(('ok   ' if good else 'BAD  ')+what); bad+=not good
LIST={}
import json,os
LOOKS=json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)),'looks.json')))      # the game's own look table (828F8754 +0x17C) for the weapons partners carry: code -> [number, model, texture]
def as_game(p,runs=True):
    """The equip data the game takes out of a 0105. 82218568 turns the bytes round where the packet's size says the data is; 82236888 reads it where the one who runs the character has it:
    its own player and its computer partners at +0x3C (8223D3B0), another machine's character at +0x40 (8223D2C8). Returns (number of the look, what is seen)."""
    size=struct.unpack_from('<I',p,0)[0]; b=bytearray(p[:size])+bytes(0x60); at=0x3C if size<0x4D else 0x40; d=0x3C if runs else 0x40
    b[at:at+4]=b[at:at+4][::-1]
    for k in range(at+4,at+12,2): b[k:k+2]=b[k:k+2][::-1]
    if runs and p[0x37]: return None,'nothing: +0x37 is not 0, the other way in (82239BC0)'
    return b[d+15],b[d:d+16].hex(' ')
def held(p,code,runs=True):
    n,why=as_game(p,runs); want=LOOKS.get(code)
    if n is None: return False,why
    if want and n==want[0]: return True,'its own model %d'%want[1]
    return False,'look number %d is none of its own: %s is seen (%s)'%(n,'a plain sword, saber or handgun',why)
def cards():      # as the game holds them: the last list the server sent (1501), which comes with every place entered and with a new card
    for p in seen:
        if cmd(p)=='1501':
            LIST.clear()
            for i in range(struct.unpack_from('<I',p,0x2C)[0]): a=0x30+i*0x1D8; LIST[struct.unpack_from('<I',p,a+0x48)[0]]=p[a:a+0x40].decode('utf-16le').split('\0')[0]
    return dict(LIST)
def says(): return [t for p in seen for t in [bytes(p[0x2C:]).decode('utf-16le','ignore')] if 'arty' in t or 'card' in t]
def seats():
    p=next((p for p in reversed(seen) if cmd(p)=='1005'),None)
    return {} if p is None else {i:(p[len(p)-0x6D4+0x2C+i*0xC0+0x54] if 0 else None) for i in range(6)}
CARD=0x7D000019
BAG,BAGN=0xC0,0x2C
def invite():
    del seen[:]; q=packet(0x10,0x1B,112); struct.pack_into('<I',q,0x2C,CARD); g.sendall(q); quiet(.5)
if HOW=='earn':
    check('no card before: %s'%cards(),CARD not in cards())
    enter(1,None); del seen[:]; q=packet(8,7,60); q[0x2C:0x36]=struct.pack('<IHHH',200000,2,5,2); g.sendall(q); quiet(1.5)
    check('told about the card',any('Laia' in t for t in says())); check('in the list: %s'%cards(),cards().get(CARD)=='Laia Martinez')
def fight(who):
    enter(1,None); z=next(p for p in reversed(seen) if cmd(p)=='020F'); R,O,t,size=zone(z)
    e=sorted((x for x in part('Enemies') if x['block']==1),key=lambda x:x['_id'])[0]; X,Y,Z=e['x'],e['y'],e['z']; RS,HA,HS=0x68,0x38,0x50; objs={}
    def res(): return [(struct.unpack_from('<I',p,0x30+i*RS+0x14)[0],struct.unpack_from('<I',p,0x30+i*RS+0x18)[0],struct.unpack_from('<I',p,0x30+i*RS+4)[0],struct.unpack_from('<I',p,0x30+i*RS+0x3C)[0]) for p in seen if cmd(p)=='0E07' for i in range(struct.unpack_from('<I',p,0x2C)[0])]
    def swing(gid,x,z_):
        q=packet(1,2,92); struct.pack_into('<I',q,0x2C,gid); q[0x34]=2; struct.pack_into('<3f',q,0x3C,x,Y,z_); g.sendall(q)
    def one(a,b):
        del seen[:]; q=bytearray(HA+HS); struct.pack_into('<I',q,0,len(q)); q[4]=0x0E; q[5]=0; q[6]=2; struct.pack_into('<I',q,0x2C,1); struct.pack_into('<II',q,HA+0xC,a,b); g.sendall(q); quiet(.4); return res()
    for npc,gid,want in who:
        n='npc %d: '%npc; check(n+'the block\'s script calls them',any(any(w[i]==2 and w[i+1]==npc and 183 in w[i:i+14] for i in range(len(w)-1)) for r,(w,l) in R.items()))
        del seen[:]; q=packet(8,0xC,648); q[0x30:0x32]=struct.pack('<H',npc); g.sendall(q); quiet(.3); A=next((p for p in seen if cmd(p)=='100F'),None)
        objs[npc]=struct.unpack_from('<I',A,0x30)[0] if A else None; check(n+'seat %s, a body of their own'%(A and A[0x2F]),A is not None and A[0x2F]==want and list(objs.values()).count(objs[npc])==1)
    def bagof(npc):      # the partner's own bag as the game gets it (0A04): [(slot, item id, code)]
        b=next((p for p in seen if cmd(p)=='0A04'),None)
        return [] if b is None else [(i,struct.unpack_from('<I',b,BAG+i*0x24+4)[0],bytes(b[BAG+i*0x24+8:BAG+i*0x24+8+4]).hex()) for i in range(b[BAGN])]
    def heals(npc,gid):      # their Resta on the player (added 2026-12-24): only hurt, up and near
        ME=struct.unpack_from('<H',next(p for p in reversed(seen) if cmd(p)=='0105'),8)[0]
        def at(x,z_): q=packet(5,3,100); q[0x2C:0x30]=struct.pack('<I',GID); q[0x44:0x50]=struct.pack('<3f',x,Y,z_); g.sendall(q); quiet(.1)
        def cast(x,z_): del seen[:]; swing(gid,x,z_); quiet(.5); return [x for x in res() if x[1]==ME]
        at(X,Z); r=cast(X,Z); check('npc %d: at full health their Resta does nothing: %s'%(npc,r),not r)
        hp=None
        for k in range(12):
            r=[x for x in one(0x401,ME) if x[2]]
            if r: hp=r[0][3]; break
        check('an enemy hurt the player, %s left'%hp,bool(hp))
        at(X+3000,Z); r=cast(X,Z); check('npc %d: too far away it does nothing: %s'%(npc,r),not r); at(X,Z)
        r=cast(X,Z); check('npc %d heals the player for %s, %s HP now'%(npc,r and r[0][2],r and r[0][3]),len(r)==1 and r[0][0]==objs[npc] and r[0][2]>0 and r[0][3]>hp)
        for k in range(400):
            r=one2(0x401,ME)
            if r and r[-1][3]==0: break
        check('the player is down',bool(r) and r[-1][3]==0); quiet(.4); r=cast(X,Z); check('npc %d: Resta does not raise a player who is down: %s'%(npc,r),not r)
    def one2(a,b):      # 20 blows at once
        del seen[:]; n=20; q=bytearray(HA+HS*n); struct.pack_into('<I',q,0,len(q)); q[4]=0x0E; q[5]=0; q[6]=2; struct.pack_into('<I',q,0x2C,n)
        for i in range(n): struct.pack_into('<II',q,HA+i*HS+0xC,a,b)
        g.sendall(q); quiet(.25); return res()
    def weapons(npc,gid,want):      # each weapon of theirs asked for as the game's partner brain asks (82246358), answered under their id, and it hurts (added 2026-12-24)
        del seen[:]; q=packet(8,0xC,648); q[0x30:0x32]=struct.pack('<H',npc); g.sendall(q); quiet(.5); raw=bagof(npc); bag=[x for x in raw if x[2].startswith('01')]
        if not bag: print('   raw bag',raw[:6],sorted({cmd(p) for p in seen}))
        check('npc %d carries %d weapons: %s'%(npc,len(bag),[x[2] for x in bag]),len(bag)>=want)
        came=[p for p in seen if cmd(p)=='0105' and struct.unpack_from('<I',p,0x2C)[0]==gid]; good=[held(p,next((c for s_,i_,c in bag if i_==struct.unpack_from('<I',p,0x38)[0]),'')) for p in came]
        check('npc %d comes with %s in hand, seen as %s'%(npc,len(came),[x[1] for x in good]),bool(good) and all(x[0] for x in good))
        for slot,id_,code in bag[1:]+bag[:1]:
            del seen[:]; q=packet(1,5,0x4C); struct.pack_into('<I',q,0x2C,gid); q[0x34]=slot; q[0x35]=1; q[0x37]=1; struct.pack_into('<I',q,0x38,id_); g.sendall(q); quiet(.3)
            a=[p for p in seen if cmd(p)=='0105']; ok=len(a)==1 and struct.unpack_from('<I',a[0],0x2C)[0]==gid and a[0][0x35]==1 and struct.unpack_from('<I',a[0],0x38)[0]==id_
            if ok: look=held(a[0],code); check('npc %d takes %s, seen as %s; %d bytes, bag place %d'%(npc,code,look[1],len(a[0]),a[0][0x34]),look[0] and a[0][0x34]==slot)
            if code[2:4] in('18','19') and npc!=42: check('npc %d takes the wand %s'%(npc,code),ok); heals(npc,gid); continue
            if code[2:4] in('18','19'): check('npc %d takes the wand %s'%(npc,code),ok); continue
            d=0
            for k in range(6):
                del seen[:]; swing(gid,X,Z); quiet(.45); d+=sum(x[2] for x in res())
                if d: break
            check('npc %d takes %s and it hurts for %d'%(npc,code,d),ok and d>0)
        del seen[:]; q=packet(1,5,0x4C); struct.pack_into('<I',q,0x2C,gid); q[0x35]=1; q[0x37]=1; struct.pack_into('<I',q,0x38,0x7777); g.sendall(q); quiet(.3); check('npc %d: a weapon that is not theirs is not taken'%npc,not any(cmd(p)=='0105' for p in seen))
    def line(kind,gid,by,text='Go!'):      # one 0304 as the game sends it; what comes back: [(kind, id, text)]
        b=(text+'\0').encode('utf-16le'); q=packet(3,4,(0x44+len(b)+3)&~3); q[0x2C:0x30]=bytes.fromhex(kind); struct.pack_into('<I',q,0x30,gid); q[0x3F]=len(text)+1; q[0x41]=by; q[0x44:0x44+len(b)]=b
        del seen[:]; g.sendall(q); quiet(.35); return [(p[0x2C:0x30].hex(),struct.unpack_from('<I',p,0x30)[0],bytes(p[0x44:]).decode('utf-16le','ignore').split('\0')[0]) for p in seen if cmd(p)=='0304']
    for npc,gid,want in who: r=line('00001e00',gid,2); check('npc %d: their own line comes back as theirs: %s'%(npc,r),r==[('00001e00',gid,'Go!')])
    r=line('00000000',0,2,'If it weren\'t for the SEED...'); check('a script\'s line that names nobody is the partner\'s: %s'%r,len(r)==1 and r[0][:2]==('00001e00',26))
    r=line('00001200',GID,0,'hello'); check('what the player types is still the player\'s: %s'%r,r==[('00001200',GID,'hello')])
    r=line('00001e00',99,2); check('a line by someone who isn\'t here is not lost, as before: %s'%r,r==[('00001200',GID,'Go!')])
    for npc,gid,want in who:
        n='npc %d: '%npc; total=0; pp=False
        for k in range(8):
            del seen[:]; swing(gid,X,Z); quiet(.6); r=res(); total+=sum(x[2] for x in r); pp|=any(cmd(p)=='0105' for p in seen)
            if any(x[0]!=objs[npc] or x[1]<0x401 for x in r): check(n+'the hit is theirs, on an enemy: %s'%r,False)
        check(n+'8 swings did %d damage, and cost the player no PP'%total,total>0 and not pp)
        del seen[:]; swing(gid,X+5000,Z+5000); quiet(.5); check(n+'a swing far from every enemy hits nothing',not res())
        if npc!=42:
            r=one(0x401,objs[npc]); check(n+'an enemy\'s hit on them does nothing: %s'%[x[2] for x in r],all(x[2]==0 for x in r))
            r=one(objs[npc],struct.unpack_from('<H',next(p for p in reversed(seen) if cmd(p)=='0E07'),8)[0]); check(n+'theirs on the player does nothing: %s'%[x[2] for x in r],all(x[2]==0 for x in r))
        if HOW in('use','mag'): weapons(npc,gid,3 if npc!=42 else 2)
if HOW=='mag':
    M=[k for k in cards() if k>>24==0x7E]; check('the mag\'s card is still in the list: %s'%cards(),len(M)==1)
    del seen[:]; q=packet(0x10,0x1B,112); struct.pack_into('<I',q,0x2C,M[0] if M else 0); g.sendall(q); quiet(.5); P=[p for p in seen if cmd(p)=='1005']
    check('it joins the party at once, without giving its card again',len(P)==1 and 'Partner machine'.encode('utf-16le') in bytes(P[0]))
    invite(); check('Laia joins beside it',any(cmd(p)=='1005' for p in seen)); fight(((42,43,5),(25,26,4)))
if HOW=='gone':
    check('not in the list: %s'%cards(),CARD not in cards()); invite(); check('the invite is refused',any(cmd(p)=='100C' for p in seen) and not any(cmd(p)=='1005' for p in seen))
if HOW=='use':
    check('still in the list after logging in again: %s'%cards(),cards().get(CARD)=='Laia Martinez')
    invite(); P=[p for p in seen if cmd(p)=='1005']; check('the party list goes out',len(P)==1)
    if P: check('she is in it, as a computer partner in the seat after the player',b'L\0a\0i\0a\0' in bytes(P[0]))
    invite(); check('a second invite changes nothing',not any(cmd(p)=='1005' for p in seen))
    fight(((25,26,4),))
print('PASS' if not bad else 'FAIL','cards',HOW)
