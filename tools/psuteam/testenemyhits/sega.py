"""Sega's own code for a creature's hit on a player (823AB818 with all it calls), run in fppc.py, over many made-up hits; writes them with its answers for compare.ps1
(added 2026-12-26). usage: sega.py <psu_demo.pe> <out.csv> [how many]"""
import sys,os,json,random,struct; HERE=os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0,HERE)
import fppc
IMG=open(sys.argv[1],'rb').read(); N=int(sys.argv[3]) if len(sys.argv)>3 else 3000; R=random.Random(20261226); c=fppc.Cpu(IMG); base=c.brk
SHEET=json.load(open(HERE+'/../../../sheets/enemy_attacks.json',encoding='utf-8')); FL=sorted({int(a.split()[0],16) for r in SHEET['rows'] for a in r['attacks']}|{int(a.split()[0],16) for t in SHEET['technics'] for a in t['tiers']})
rolls=[]
def roll(c):
    n=c.r[3]&0xFFFF; v=R.randrange(n) if n else 0; rolls.append((n,v)); return v
c.stubs[0x823E5C68]=roll; c.stubs[0x823AB000]=lambda c:0      # the ailments are another matter
F=lambda v:struct.pack('>f',v); H=lambda v:struct.pack('>h',v); out=open(sys.argv[2],'w')
def put(a,b): m,o=c.at(a); m[o:o+len(b)]=b
print(len(FL),'kinds of flags in the sheet:',[hex(x) for x in FL][:80])
for k in range(N):
    c.brk=base; rolls.clear(); flags=FL[k%len(FL)] if k<4*len(FL) or R.random()<.7 else (R.randrange(1<<17)|R.choice((0,0,0x20000,0x10000,0x100000)))&~3      # the low two bits name another pool than health; no attack has them
    atk,ata,luck,ep=R.randrange(0,6000) if R.random()<.8 else R.randrange(0,120),R.choice((0,R.randrange(1,700))),R.choice((100,100,R.randrange(0,300))),R.choice((0,0,5,50,120)); el=R.choice((0,1,2,4,9,10,12))
    dfp,mst,evp,tluck,tel,tep=R.randrange(0,1500) if R.random()<.7 else R.randrange(0,60),R.randrange(0,900),R.randrange(0,700),R.choice((100,R.randrange(0,300))),R.choice((0,1,2,4,9,10,12)),R.choice((0,0,10,60,101))
    hp=R.choice((100000,)*6+(R.randrange(1,3000),)); face=R.randrange(65536); x,z=R.uniform(-900,900),R.uniform(-900,900)
    fx,fz=(x,z) if R.random()<.02 else (x+R.choice((-1,0,1))*R.uniform(0,60),z+R.choice((-1,0,1))*R.uniform(0,60)); fx,fz,x,z=(struct.unpack('>f',F(v))[0] for v in(fx,fz,x,z))
    st=c.alloc(0x110,0); a=c.alloc(0x20,0); t=c.alloc(0x20,0); me=c.alloc(0x110,0); p0,p1=c.alloc(0x10,0),c.alloc(0x10,0); dmg,sort=c.alloc(8,0),c.alloc(8,0)
    put(st+0x20,struct.pack('>II',hp,max(hp,3000)))
    put(a,struct.pack('>II',flags,0)+H(ata)+H(0)+H(atk)+H(luck)+bytes([el,ep,0,0])); put(t,struct.pack('>I',0)+H(evp)+H(dfp)+H(mst)+H(tluck)+H(20)+bytes([tep,tel]))
    put(p0,bytes([1,1,0,0])+F(fx)+F(0)+F(fz)); put(p1,bytes([1,1])+struct.pack('>H',face)+F(x)+F(0)+F(z))
    c.r[1]=0x403E0000; put(0x403E0000+0x54-0,struct.pack('>I',p0)); keep=c.r[1]
    # 823AB9A0 (this, damage, sort, attacker's state, target's state, from, to, attack, [target's numbers on the stack])
    sp=0x403F0000; m,o=c.at(sp+0x54); m[o:o+4]=struct.pack('>I',t); c.call(0x823AB9A0,0,dmg,sort,me,st,p0,p1,a)
    d=c.rd(dmg,4); s=c.rd(st,4); left=c.rd(st+0x20,4)
    out.write(','.join(map(str,[flags,atk,ata,luck,el,ep,dfp,mst,evp,tluck,tel,tep,hp,face,repr(fx),repr(fz),repr(x),repr(z),d,s,left]+[len(rolls)]+[v for q in rolls for v in q]))+'\n')
print(N,'hits written')
