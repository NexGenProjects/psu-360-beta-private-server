# Xenos microcode: take apart / put together a shader's control flow, so instructions can be added (added 2026-12-23)
import struct
EXEC={1,2,3,4,5,6,13,14}
class CF:
    def __init__(s,v): s.v=v; s.op=v>>44; s.ins=None
class Prog:
    def __init__(s,code):
        w=struct.unpack('>%dI'%(len(code)//4),code); s.cf=[]
        n=None; i=0; first=len(w)
        while i*3<first:
            a,b,c=w[i*3:i*3+3]; 
            for v in (a|(b&0xffff)<<32, b>>16|c<<16):
                x=CF(v); s.cf.append(x)
                if x.op in EXEC:
                    ad=v&0xfff; ct=v>>12&7; sq=v>>16&0xfff
                    if ct: first=min(first,ad*3)
                    x.ins=[[tuple(w[(ad+k)*3:(ad+k)*3+3]),sq>>2*k&3,ad+k] for k in range(ct)]
            i+=1
        s.tail=[]
    def find(s,f): return [(c,k) for c in s.cf if c.ins is not None for k,x in enumerate(c.ins) if not x[1]&1 and f(x[0])]
    def build(s):
        """-> code bytes, {old instruction address: new}"""
        out=[]; newidx={}
        for i,c in enumerate(s.cf):
            newidx[i]=len(out)
            if c.ins is None: out.append((c.v,None)); continue
            if len(c.ins)<=6: out.append((c.v,c.ins)); continue
            ch=[c.ins[k:k+6] for k in range(0,len(c.ins),6)]
            for k,x in enumerate(ch):
                op=c.op
                if k<len(ch)-1: op={2:1,4:3,6:5,14:13}.get(op,op)
                out.append((c.v&~(15<<44)|op<<44,x))
        # drop trailing nops, pad to a pair
        if len(out)&1:
            if out[-1][0]==0 and out[-1][1] is None: out.pop()
            else: out.append((0,None))
        if len(out)>=2 and out[-1][0]==0 and out[-2][0]==0: out=out[:-2]
        base=len(out)//2; ins=[]; amap={}; vs=[]
        for v,x in out:
            op=v>>44
            if x is not None:
                sq=0
                for k,(t,q,o) in enumerate(x):
                    sq|=q<<2*k
                    if o is not None: amap[o]=base+len(ins)+k
                v=v&~0xfffffff|(base+len(ins) if x else v&0xfff)|len(x)<<12|(v&0x8000)|sq<<16
                ins+=[t for t,_,_ in x]
            elif op in(7,8,9,11): v=v&~0x1fff|newidx[v&0x1fff]
            vs.append(v)
        w=[]
        for k in range(0,len(vs),2):
            a,b=vs[k],vs[k+1]; w+=[a&0xffffffff,a>>32&0xffff|(b&0xffff)<<16,b>>16]
        for t in ins: w+=t
        return struct.pack('>%dI'%len(w),*w),amap
# ---- ALU instruction builder. src = ('r'|'c', index, swizzle 'xyzw', negate)
VOP=dict(add=0,mul=1,max=2,min=3,mad=11,dp4=15,dp3=16,sgt=5,cndge=13,killgt=25)
SOP=dict(adds=0,muls=2,maxs=5,rcpc=17,rcp=19,rsqc=20,retain=50)
def swz(s):
    s=(s+s[-1]*4)[:4] if len(s)<4 else s
    return sum(((('xyzw'.index(c)-i)&3)<<2*i) for i,c in enumerate(s))
def mask(m): return sum(1<<'xyzw'.index(c) for c in m)
def S(t,i,s='xyzw',n=0): return (t,i,s,n)
def R(i,s='xyzw',n=0): return ('r',i,s,n)
def C(i,s='xyzw',n=0): return ('c',i,s,n)
def alu(op=None,d=0,m='',a=None,b=None,c=None,sat=0,exp=0,sop=None,sd=0,sm='',sc=None,ssat=0):
    """vector op d.m = op(a,b,c), with an optional scalar op sd.sm = sop(sc) (sc shares source 3)"""
    if op is None: op,a,b='max',R(0),R(0)
    if c is None: c=sc or R(0)
    so=SOP[sop or 'retain']
    w0=d|sd<<8|exp<<15|mask(m)<<16|mask(sm)<<20|sat<<24|ssat<<25|so<<26
    w1=swz(c[2])|swz(b[2])<<8|swz(a[2])<<16|c[3]<<24|b[3]<<25|a[3]<<26
    w2=c[1]|b[1]<<8|a[1]<<16|VOP[op]<<24|(c[0]=='r')<<29|(b[0]=='r')<<30|(a[0]=='r')<<31
    return (w0,w1,w2)
def src(t,n):
    """source n (1..3) of an ALU instruction as (is_reg, index, swizzle byte, negate)"""
    k=3-n; return (t[2]>>(29+k)&1, t[2]>>8*k&255, t[1]>>8*k&255, t[1]>>(24+k)&1)
def vop(t): return t[2]>>24&31
def vdst(t): return t[0]&63
def vmask(t): return t[0]>>16&15
def sdst(t): return t[0]>>8&63
def smask(t): return t[0]>>20&15
def isexp(t): return t[0]>>15&1
