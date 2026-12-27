"""Sega's own code for ailments (823AB000, 823AA218, 823AA160, 823A9A98, 823AA438, 823AA6D8), run in fppc.py through many made-up stories; writes each step with its outcome for compare.ps1
(added 2026-12-26). usage: sega.py <psu_demo.pe> <StatusChangeControlData.ynr> <out.csv> [how many stories]"""
import sys,os,random,struct; HERE=os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0,HERE+'/../testenemyhits')
import fppc
IMG=open(sys.argv[1],'rb').read(); T=bytearray(open(sys.argv[2],'rb').read()); N=int(sys.argv[4]) if len(sys.argv)>4 else 400; R=random.Random(1226); c=fppc.Cpu(IMG); rolls=[]
def roll(c):
    n=c.r[3]&0xFFFF; v=R.randrange(n) if n else 0; rolls.append((n,v)); return v
c.stubs[0x823E5C68]=roll
def put(a,b): m,o=c.at(a); m[o:o+len(b)]=b
at=c.alloc(len(T)+16,0); u=lambda o:struct.unpack_from('>I',T,o)[0]; h=lambda o:struct.unpack_from('>H',T,o)[0]; r=u(8); A,M,S=u(r),u(r+4),u(r+8); own=[r,r+4,r+8]+[A+8*i for i in range(h(r+12))]
for i in range(h(r+14)): own+=[S+8*i,u(S+8*i),u(S+8*i)+8]
for o in own: struct.pack_into('>I',T,o,u(o)+at)
put(at,T); put(0x82915A88,struct.pack('>I',at+r)); base=c.brk; out=open(sys.argv[3],'w'); steps=0; BITS=[1<<i for i in range(11)]+[0x1000,0x2000]+[1<<i for i in range(14,19)]; UPS=[1<<i for i in range(19,24)]+[0x1000,0x2000]
for k in range(N):
    c.brk=base; p=c.alloc(0x110,0); atk=c.alloc(0x20,0); tgt=c.alloc(0x20,0); o1,o2=c.alloc(8,0),c.alloc(8,0); c.call(0x823AA968,p); now=R.randrange(1,100000); full=R.randrange(1,3000); hp=R.randrange(1,full+1)
    imm=R.choice((0,0,0x53,0x718,0x30FFC,0x75B)); put(p+8,struct.pack('>I',imm)); out.write('new,%d,%d\n'%(imm,full))
    for j in range(R.randrange(5,60)):
        now+=R.choice((1,1,5,30,60,120,300,900)); put(0x827143F8,struct.pack('>I',now)); put(p+0x20,struct.pack('>II',hp,full)); c.call(0x823A9D80,p,0xFFFFFFFF&~0x20000); rolls.clear(); steps+=1; x=R.random(); a=b=e=f=g=0; res=0
        if x<.4:
            op='give'; a=R.choice(BITS)|(R.choice(BITS) if R.random()<.15 else 0); b=R.randrange(0,7); e=R.choice((100,100,R.randrange(0,300))); f=R.choice((10,20,20,R.randrange(0,60))); g=int(R.random()<.3)
            put(atk,struct.pack('>II',0x8000 if g else 0,a)+b'\0'*6+struct.pack('>H',e)+bytes([0,0,b,0])); put(p+0x18,struct.pack('>h',f)); res=c.call(0x823AB000,p,atk,tgt)&255
        elif x<.6: op='over'; put(o1,b'\0'*8); put(o2,b'\0'*8); c.call(0x823AA218,p,o1,o2); res=c.rd(o1,4); a=c.rd(o2,4); c.call(0x823AA438,p,res,1)      # 823A6AB4: an attack 102400 with what ran out takes it away
        elif x<.8: op='tick'; put(o1,b'\0'*8); d=c.call(0x823AA160,p,o1)&255; res=c.rd(o1,4) if d else -1; a=hp
        elif x<.9: op='struck'; res=c.call(0x823A9A98,p)&255
        elif x<.95: op='take'; a=R.choice((0x3C3FF,1,0x20,0x187BF3FF)); res=c.call(0x823AA438,p,a,1)&255
        else: op='raise'; a=R.choice(UPS); b=R.randrange(0,6); res=c.call(0x823AA6D8,p,a,b)&255
        dead=int(bool(c.rd(p,4)&0x20000)); word=c.rd(p+4,4); t=[struct.unpack('>f',c.rd(p+0xD0+12*i,4).to_bytes(4,'big'))[0] for i in range(4)]
        out.write(','.join(map(str,[op,now,a,b,e,f,g,res,dead,word]+[repr(v) for v in t]+[len(rolls)]+[v for q in rolls for v in q]))+'\n')
        if dead: break
print(N,'stories,',steps,'steps')
