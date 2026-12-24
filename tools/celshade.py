"""Cel shading for the game's own models (added 2026-12-23): cmcels.csb, a copy of the game's shader bundle DATA/Module/Shader/cmpsdr.csb with
 - the 344 vertex shaders for models lit by two directional lights (the only lit ones the game uses): one more output, TEXCOORD5 = the light the
   two lamps add (rgb) and how strongly the spot is lit (w, 0-1). Colour, position and all other outputs are the original instructions, so the
   original pixel shaders draw exactly as before with them (the game's linker drops an output a pixel shader does not read)
 - 40 more pixel shaders (key + 1): the original, with the smooth light replaced by flat bands first
 - 344 more vertex shaders (key + 1) and 40 more pixel shaders (key + 2) for the outline: the model pushed out a little along its normals, in one
   dark colour, with the original's alpha, so a cut-out or see-through place gets no outline
 - 4 more vertex shaders that draw nothing, for a model's unlit parts while its outline is drawn
Usage: python celshade.py <cmpsdr.csb> <cmcels.csb>. Tuning numbers below. The game's own file is only read."""
import struct,sys
from ucode import *

T1,T2,SOFT,EPS = 0.10,0.50,30.0,1e-4   # light level where the middle / the bright band starts, edge sharpness (1/width), smallest level
MID            = 0.50                  # how much of the lamp light the middle band keeps (dark band 0 = only the ambient light, bright 1)
SPEC_T,SPEC_S  = 0.30,20.0             # highlights: below this brightness gone, above it full
LINE_K,LINE_M  = 0.0028,0.30           # outline: width per unit of distance (about 1.5 pixels at 720p), widest in the game's length units
LINE_BACK      = 2.0                   # how far behind the model the outline lies, in outline widths
LINE_NEAR      = 7.0                   # nearer to the eye than this there is no outline (else a camera pushed into a character sees its black inside)
LINE_COL       = (0.03,0.025,0.05,1.0)

LIT_MASK,LIT = 0x1fffff,0x125000
def lit(k): return (k>>14)&LIT_MASK==LIT

def load(p):
    d=open(p,'rb').read(); assert d[:4]==b'SDCF'; n=struct.unpack('>I',d[4:8])[0]; o=8+16*n; K=[]
    for i in range(n):
        t,z,s,a,b=struct.unpack('>2sHIII',d[8+16*i:24+16*i]); K.append([t.decode(),a<<32|b,d[o:o+s]]); o+=s
    assert o==len(d); return K
def save(p,K):
    h=b'SDCF'+struct.pack('>I',len(K)); b=b''
    for t,k,c in K: h+=struct.pack('>2sHIII',t.encode(),0,len(c),k>>32,k&0xffffffff)
    open(p,'wb').write(h+b''.join(c for _,_,c in K))

class Con:
    """a shader container, taken apart"""
    def __init__(s,c):
        h=struct.unpack('>9I',c[:36]); s.h=list(h); v=h[1]; s.vs=h[0]&1; s.lit=h[5]
        s.sh=h[6]; assert (s.lit==0 or s.lit<s.sh) and s.sh<v and h[2]==len(c)-v
        s.head=c[:s.sh]; s.rec=list(struct.unpack('>%dI'%((v-s.sh)//4),c[s.sh:v])); p=c[v:]
        s.pre=p[:s.rec[0]]; code=p[s.rec[0]:]; assert s.rec[0]+s.rec[1]==len(p) and code[-12:]==bytes(12)
        s.prog=Prog(code[:-12]); s.table=None
        if s.vs:
            n6,ni,no=s.rec[6:9]; s.six=s.rec[9:9+n6]; s.inp=s.rec[9+n6:9+n6+ni]; s.out=s.rec[9+n6+ni:9+n6+ni+no]; s.adr=s.rec[9+n6+ni+no:]
            assert len(s.adr)==no and all(a&0x1000 for a in s.adr) and all((o>>16)==(o>>8&15)==i for i,o in enumerate(s.out))
            assert ni==len(s.prog.find2())
        else: s.n=s.rec[5]&31; s.ent=s.rec[8:]; assert len(s.ent)==s.n
    def regs(s): return s.rec[2]&255 if s.vs else s.rec[2]>>8&255
    def setregs(s,n):
        if s.vs: s.rec[2]=s.rec[2]&~255|n
        else: s.rec[2]=s.rec[2]&~0xff00|n<<8
    def pack(s):
        code,am=s.prog.build(); code+=bytes(12); r=s.rec
        if s.vs:
            r[7]=r[7]; r[8]=len(s.out)
            inp=[x&~0xfff|am[x&0xfff] for x in s.inp]; r[9:]=s.six+inp+s.out+[0x1000|am.get(a&0xfff,a&0xfff) for a in s.adr]
        else: r[8:]=s.ent
        r[0]=len(s.pre); r[1]=len(code); h=s.h[:]
        rec=struct.pack('>%dI'%len(r),*r); tail=b''
        if s.table:                                    # the literal table goes behind the record (8-byte aligned, like the compiler's)
            pad=-(s.sh+len(rec))%8; h[5]=s.sh+len(rec)+pad; tail=bytes(pad)+s.table
        h[1]=s.sh+len(rec)+len(tail); h[2]=len(s.pre)+len(code)
        return struct.pack('>9I',*h)+s.head[36:]+rec+tail+s.pre+code
def find2(s): return [x for c in s.cf if c.ins for x in c.ins if x[1]&1]
Prog.find2=find2

def ins(c,k,l): c.ins[k:k]=[[t,0,None] for t in l]
def before_position(P):
    """the exec that follows 'alloc position' holds the position export; new work goes at its front"""
    i=next(i for i,c in enumerate(P.cf) if c.op==12 and c.v>>41&3==1); return P.cf[i+1]
def normal_dots(P):
    d={}
    for L in (174,181):
        f=P.find(lambda t:vop(t)==16 and vmask(t) and not isexp(t) and src(t,2)[:2]==(0,L))
        if f: assert len(f)==1; d[L]=f[0]
    return d
def raw(op,d,m,t,which,sat=0,sub=None):
    """new vector instruction with sources taken over from instruction t"""
    w=list(alu(op,d,m,R(0),R(0),R(0),sat)); w1=w[1]; w2=w[2]
    for n,sn in enumerate(which,1):
        r,i,z,ng=src(t,sn); k=3-n
        w1=w1&~(255<<8*k)&~(1<<24+k)|z<<8*k|ng<<24+k; w2=w2&~(255<<8*k)&~(1<<29+k)|i<<8*k|r<<29+k
    return (w[0],w1,w2)

def cel_vs(c):
    s=Con(c); P=s.prog; n=s.regs(); T,E=n+1,n+2; s.setregs(E); assert E<64
    # the light both lamps add, times the material's (or vertex) colour: 'mad L.xyz, .., c170 / c177, L' then 'mad D.xyz, L, colour, ambient'
    f=P.find(lambda t:vmask(t)==7 and not isexp(t) and vop(t)==11 and any(src(t,q)[:2] in((0,170),(0,177)) for q in(1,2)))
    assert len(f)==1; c0,k=f[0]; L=vdst(c0.ins[k][0])
    seq=[(cc,kk) for cc in P.cf if cc.ins for kk in range(len(cc.ins))]; at=[i for i,(cc,kk) in enumerate(seq) if cc is c0 and kk==k][0]
    use=None
    for cc,kk in seq[at+1:]:
        t=cc.ins[kk][0]
        if vmask(t) and vop(t)==11 and src(t,1)[:2]==(1,L): use=(cc,kk); break
        assert not(vmask(t) and not isexp(t) and vdst(t)==L and vmask(t)&7), 'light register overwritten'
    assert use; cc,kk=use; t=cc.ins[kk][0]; assert vmask(t)==7 and src(t,3)[0]==1 and src(t,1)[2]&63==0 and src(t,2)[2]&63==0
    new=raw('mul',E,'xyz',t,(1,2))
    ins(cc,kk,[new])
    # how strongly lit: both N.L again, clamped to 0-1, kept until the end
    d=normal_dots(P)
    for (cc,kk),m in sorted(((d[174],'x'),(d[181],'y')),key=lambda z:-z[0][1]):
        ins(cc,kk+1,[raw('dp3',T,m,cc.ins[kk][0],(1,2),sat=1)])
    # level = (N.L0 |lamp0|2 + N.L1 |lamp1|2) / max(|lamp0|2, |lamp1|2), then the export. TEXCOORD5 takes its sorted place among the outputs
    pos=next(i for i,o in enumerate(s.out) if o&255>0x55)
    for cc in P.cf:
        for x in cc.ins or []:
            if not x[1]&1 and isexp(x[0]) and pos<=vdst(x[0])<16: x[0]=(x[0][0]+1,)+x[0][1:]
    xp=[alu('max',pos,'xyzw',R(E),R(E),exp=1),0,'exp']
    e=before_position(P)
    ins(e,0,[alu('dp3',T,'z',C(170),C(170)), alu('dp3',T,'w',C(177),C(177)), alu('mul',T,'xy',R(T),R(T,'zwzw')),
             alu('max',T,'z',R(T,'zzzz'),R(T,'wwww'),sop='adds',sd=E,sm='w',sc=R(T,'yxyx')), alu(sop='rcpc',sd=T,sm='z',sc=R(T,'zzzz')),
             alu('mul',E,'w',R(E,'wwww'),R(T,'zzzz'))])
    e.ins.append(xp)
    s.out=[o if i<pos else o+0x10100 for i,o in enumerate(s.out)]; s.out.insert(pos,pos<<16|0xf<<12|pos<<8|0x55); s.adr.insert(pos,None)
    s.adr=[a if a is not None else 0x1000|0xffe for a in s.adr]; xp[2]=0xffe
    sig=s.rec[5]; s.rec[5]=sig+0x21+(4<<10); s.rec[2]+=1<<20
    return s.pack()

PS_TABLE=struct.pack('>QQIHHIIII',1,0,0x14,0x1fc,0x10,0,0,0,0)       # the 16 numbers in front of the code -> pixel constants 252-255
def front(P,code):
    x=CF(1<<44|1<<41); x.ins=[[t,0,None] for t in code]; P.cf.insert(0,x)
    for cf in P.cf:
        if cf.op in(7,8,9,11): cf.v+=1
def cel_ps(c):
    s=Con(c); n=s.n; P=s.prog; reg={e&255:e>>8&15 for e in s.ent}; Cc=reg[0xa0]; E=n; T=n+1; U=n+2; s.setregs(max(s.regs(),U))
    # x = level. q = MID*sat((x-T1)*SOFT) + (1-MID)*sat((x-T2)*SOFT); colour = colour - light + light*q/x
    code=[alu('add',T,'xy',R(E,'wwww'),C(255,'xyzw',1)), alu('mul',T,'xy',R(T),C(255,'zzzz'),sat=1),
          alu('mul',T,'xy',R(T),C(254)), alu('max',U,'x',R(E,'wwww'),C(255,'wwww')),
          alu(sop='adds',sd=T,sm='x',sc=R(T,'yxyx')), alu('add',Cc,'xyz',R(Cc),R(E,'xyzw',1),R(U,'xxxx'),sop='rcpc',sd=U,sm='x'),
          alu('mul',T,'x',R(T),R(U)), alu('mad',Cc,'xyz',R(E),R(T,'xxxx'),R(Cc))]
    if 0xa1 in reg:                                     # specular highlight colour: on / off
        Sr=reg[0xa1]; code+=[alu('dp3',T,'z',R(Sr),C(253,'xxxx')), alu('mad',T,'z',R(T,'zzzz'),C(253,'yyyy'),C(253,'zzzz'),sat=1),
                             alu('mul',Sr,'xyz',R(Sr),R(T,'zzzz'))]
    # its own exec in front of everything
    front(P,code)
    ent=s.ent[:]; i=next((i for i,e in enumerate(ent) if e&255>0x55),len(ent)); ent.insert(i,0xf<<12|E<<8|0x55); s.ent=ent
    s.rec[5]+=0x21+(4<<10); s.rec[6]|=1<<n
    assert s.lit==0 and not s.pre
    s.pre=struct.pack('>16f',0,0,0,0, 1/3,SPEC_S,-SPEC_T*SPEC_S,0, MID,1-MID,0,1, T1,T2,SOFT,EPS)
    s.table=PS_TABLE
    return s.pack()

def line_vs(c):
    """the outline's vertex shader: the model's own one (same skinning, texture places and alpha), pushed out on screen along its normal"""
    s=Con(c); P=s.prog; n=s.regs(); T,U=n+1,n+2; s.setregs(U); assert U<64
    cc,kk=normal_dots(P)[174]; N=cc.ins[kk][0]
    def dotN(d,m,c_):
        w=list(raw('dp3',d,m,N,(1,1))); w[2]=w[2]&~(255<<8)&~(1<<30)|c_<<8; w[1]=w[1]&~(255<<8)&~(1<<25); return tuple(w)
    ins(cc,kk+1,[dotN(T,'x',8),dotN(T,'y',9)])
    f=P.find(lambda t:isexp(t) and vdst(t)==62); assert len(f)==1; e,k=f[0]; Pr=src(e.ins[k][0],1)[1]
    # its four numbers go into a literal place no lit shader uses: c248 (skinned: c250-c252 are read by a loop) or c252
    first=struct.unpack('>H',s.head[s.lit+0x14:s.lit+0x16])[0]; A=first; assert first in(0xf8,0xfc)
    assert not any(not src(t,q)[0] and src(t,q)[1]==A for x in P.cf for t,z,o in x.ins or [] if not z&1 and o is not None for q in(1,2,3))
    s.pre=struct.pack('>4f',LINE_K,LINE_M,LINE_BACK,LINE_NEAR)+s.pre[16:]
    ins(before_position(P),0,[alu('mul',T,'z',R(Pr,'wwww'),C(A,'xxxx')), alu('min',T,'z',R(T,'zzzz'),C(A,'yyyy')),
        alu('mul',T,'w',R(T,'zzzz'),C(A,'zzzz'),R(Pr,'wwww'),sop='rcpc',sd=U,sm='x'), alu('mul',T,'w',R(T,'wwww'),R(U,'xxxx')),
        alu('mad',Pr,'z',R(T,'wwww'),C(10,'wwww',1),R(Pr)), alu('mad',Pr,'xy',R(T),R(T,'zzzz'),R(Pr)),
        alu('sgt',U,'x',C(A,'wwww'),R(Pr,'wwww')), alu('mad',Pr,'z',R(U,'xxxx'),R(Pr,'wwww'),R(Pr))])       # too near: behind the far plane
    return s.pack()
def none_vs(c):
    """draws nothing (every corner in one spot): for the unlit parts of a model during its outline"""
    s=Con(c); P=s.prog; f=P.find(lambda t:isexp(t) and vdst(t)==62); assert len(f)==1; e,k=f[0]; Pr=src(e.ins[k][0],1)[1]
    ins(before_position(P),0,[alu('add',Pr,'xy',R(Pr),R(Pr,'xyzw',1))]); return s.pack()
def line_ps(c):
    """the outline's pixel shader: the original's alpha (so cut-out and see-through places stay that way), one dark colour, the game's fog"""
    s=Con(c); n=s.n; P=s.prog; reg={e&255:e>>8&15 for e in s.ent}; L=max(s.regs(),n-1)+1; T=L+1; X=L+2; s.setregs(X); code=[alu('max',L,'xyzw',C(254),C(254))]
    if 0x54 in reg:                                     # f = sat((c1.y - fog) / (c1.y - c1.x)); colour = f * (colour - c0) + c0, as the originals do
        G=reg[0x54]; code+=[alu('add',T,'x',R(G,'xxxx',1),C(1,'yyyy')), alu('add',T,'y',C(1,'yyyy'),C(1,'xxxx',1)), alu(sop='rcpc',sd=T,sm='y',sc=R(T,'yyyy')),
                            alu('mul',T,'x',R(T),R(T,'yyyy'),sat=1), alu('add',L,'xyz',R(L),C(0,'xyzw',1)), alu('mad',L,'xyz',R(T,'xxxx'),R(L),C(0))]
    f=P.find(isexp); assert len(f)==1; e,k=f[0]; t=e.ins[k][0]; assert vdst(t)==0 and vmask(t)==15 and smask(t)==0 and t[0]>>26==SOP['retain']
    e.ins[k][0]=(t[0]&~0x3f&~(1<<15)|X,)+t[1:]; ins(e,k+1,[alu('max',X,'xyz',R(L),R(L)),alu('max',0,'xyzw',R(X),R(X),exp=1)])
    front(P,code)
    assert s.lit==0 and not s.pre
    s.pre=struct.pack('>16f',*[0]*8,*LINE_COL,0,0,0,0); s.table=PS_TABLE; return s.pack()

def build(srcp,dstp):
    K=load(srcp); D={(t,k):c for t,k,c in K}; out=[]; n=[0]*5; put=lambda i,t,k,c:(out.append([t,k,c]),n.__setitem__(i,n[i]+1)); assert not any(k&3 for t,k,c in K)
    for t,k,c in K:
        if t=='VS' and lit(k): put(0,t,k,cel_vs(c))
        else: out.append([t,k,c])
    for t,k,c in K:
        if t=='PS': put(1,t,k|1,cel_ps(c)); put(2,t,k|2,line_ps(c))
    for t,k,c in K:
        if t=='VS' and lit(k): put(3,t,k|1,line_vs(c))
    for m in range(4): b=m<<62|0x400000c00; put(4,'VS',b|1,none_vs(D['VS',b]))
    save(dstp,out); return n,len(out)
if __name__=='__main__': print(build(sys.argv[1],sys.argv[2]))
