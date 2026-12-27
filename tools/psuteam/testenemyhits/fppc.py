"""ppc.py of testtypewindow with the floating point part (added 2026-12-26)."""
import os,sys,struct,math; sys.path.insert(0,os.path.join(os.path.dirname(os.path.abspath(__file__)),'..','testtypewindow'))
import ppc
S=lambda v: struct.unpack('>f',struct.pack('>f',v))[0] if v==v and abs(v)<3.5e38 else v
D2I=lambda v: struct.unpack('>Q',struct.pack('>d',v))[0]; I2D=lambda i: struct.unpack('>d',struct.pack('>Q',i&ppc.M64))[0]
class Cpu(ppc.Cpu):
    def __init__(s,image): super().__init__(image); s.f=[0.0]*32
    def step(s,i):
        op=i>>26; D=i>>21&31; A=i>>16&31; B=i>>11&31; C=i>>6&31; f=s.f; r=s.r; ra=r[A] if A else 0; im=ppc.sx(i,16)
        if op in(48,49,50,51,52,53,54,55):
            a=ra+im; n=4 if op in(48,49,52,53) else 8
            if op<52: v=s.rd(a,n); f[D]=struct.unpack('>f',v.to_bytes(4,'big'))[0] if n==4 else I2D(v)
            else: s.wr(a,int.from_bytes(struct.pack('>f',S(f[D])),'big') if n==4 else D2I(f[D]),n)
            if op&1: r[A]=a&ppc.M64
        elif op==31 and (i>>1&1023) in(535,599,663,727,983):
            x=i>>1&1023; a=ra+r[B]
            if x==535: f[D]=struct.unpack('>f',s.rd(a,4).to_bytes(4,'big'))[0]
            elif x==599: f[D]=I2D(s.rd(a,8))
            elif x==663: s.wr(a,int.from_bytes(struct.pack('>f',S(f[D])),'big'),4)
            elif x==727: s.wr(a,D2I(f[D]),8)
            else: s.wr(a,D2I(f[D])&0xFFFFFFFF,4)
        elif op==31 and (i>>1&511) in(8,136,10,138,202,200):      # sums with a carry (32 bit, as the game runs)
            x=i>>1&511; a,b=r[A]&0xFFFFFFFF,r[B]&0xFFFFFFFF; c0=getattr(s,'ca',0); t={8:(~a&0xFFFFFFFF)+b+1,136:(~a&0xFFFFFFFF)+b+c0,10:a+b,138:a+b+c0,202:a+c0,200:(~a&0xFFFFFFFF)+c0}[x]; s.ca=t>>32&1; r[D]=ppc.sx(t,32)&ppc.M64
            if i&1: s.cmp(0,ppc.sx(r[D],32),0)
        elif op in(8,12,13): s.ca=int(((~r[A]&0xFFFFFFFF)+(im&0xFFFFFFFF)+1 if op==8 else (r[A]&0xFFFFFFFF)+(im&0xFFFFFFFF))>>32&1); return super().step(i)
        elif op==31 and (i>>1&1023)==343: r[D]=ppc.sx(s.rd(((r[A] if A else 0)+r[B])&0xFFFFFFFF,2),16)&ppc.M64      # lhax
        elif op==31 and (i>>1&1023) in(4,68): pass                  # traps on a zero divisor
        elif op==3 or op==2: pass
        elif op==31 and (i>>1&511) in(491,489,459,457):
            x=i>>1&511; w=32 if x in(491,459) else 64; a,b=r[A]&((1<<w)-1),r[B]&((1<<w)-1)
            if x in(491,489): a,b=ppc.sx(a,w),ppc.sx(b,w); v=0 if not b else int(abs(a)//abs(b))*(1 if (a<0)==(b<0) else -1)
            else: v=0 if not b else a//b
            r[D]=v&((1<<w)-1)
        elif op in(59,63):
            x=i>>1&31; y=i>>1&1023; a,b,c=f[A],f[B],f[C]; v=None
            if x in(18,20,21,25,28,29,30,31,22,24):
                if x==18: v=a/b if b else math.copysign(math.inf,a*b if a*b else b)
                elif x==20: v=a-b
                elif x==21: v=a+b
                elif x==25: v=a*c
                elif x==22: v=math.sqrt(b)
                elif x==24: v=1/b
                else: v={28:a*c-b,29:a*c+b,30:-(a*c-b),31:-(a*c+b)}[x]
                f[D]=S(v) if op==59 else v
            elif op==63 and x==23: f[D]=c if a>=0 else b
            elif op==63 and y in(0,32): s.cr[D>>2]=(a<b,a>b,a==b)
            elif op==63 and y==12: f[D]=S(b)
            elif op==63 and y in(14,15,814,815): n=31 if y<16 else 63; v=int(b) if y in(15,815) else round(b); f[D]=I2D(max(-(1<<n),min((1<<n)-1,v))&ppc.M64)
            elif op==63 and y==846: f[D]=float(ppc.sx(D2I(b),64))
            elif op==63 and y==40: f[D]=-b
            elif op==63 and y==72: f[D]=b
            elif op==63 and y==264: f[D]=abs(b)
            elif op==63 and y==136: f[D]=-abs(b)
            elif op==63 and y in(583,711,134,70,38,64): f[D]=f[D]          # rounding mode: left as it is
            else: raise NotImplementedError('fp %d/%d at %X'%(op,y,s.pc))
        else: return super().step(i)
        s.pc=(s.pc+4)&0xFFFFFFFF
