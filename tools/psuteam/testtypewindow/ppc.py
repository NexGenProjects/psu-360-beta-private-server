"""A small PowerPC interpreter: runs the game's own machine code out of the memory image of its program (added 2026-12-25). Integer code only; anything else is a stub the caller gives."""
import struct
M64=(1<<64)-1; BASE=0x82000000; STOP=0x7FFFFFF0
def sx(v,b): v&=(1<<b)-1; return v-(1<<b) if v>>(b-1) else v
class Cpu:
    def __init__(s,image):
        s.mem=bytearray(image)+bytes(0xA00000); s.img=len(image); s.low=bytearray(0x400000); s.stubs={}; s.r=[0]*32; s.ctr=s.lr=0; s.cr=[(0,0,0)]*8; s.brk=0x40010000; s.left=0
    def at(s,a):
        a&=0xFFFFFFFF
        if BASE<=a<BASE+len(s.mem): return s.mem,a-BASE
        if 0x40000000<=a<0x40000000+len(s.low): return s.low,a-0x40000000
        raise MemoryError('address %X, pc %X, lr %X'%(a,s.pc,s.lr))
    def rd(s,a,n): b,o=s.at(a); return int.from_bytes(b[o:o+n],'big')
    def wr(s,a,v,n): b,o=s.at(a); b[o:o+n]=(v&((1<<8*n)-1)).to_bytes(n,'big')
    def alloc(s,n,fill=0xCD): a=s.brk; s.brk+=(n+31)&~15; b,o=s.at(a); b[o:o+n]=bytes([fill])*n; return a
    def cmp(s,f,a,b): s.cr[f]=(a<b,a>b,a==b)
    def call(s,f,*args):
        keep=(s.r[1],s.lr); s.r[1]=0x403F0000; 
        for i,a in enumerate(args): s.r[3+i]=a&M64
        s.lr=STOP; s.run(f); s.r[1],s.lr=keep; return s.r[3]
    def run(s,pc):
        s.pc=pc; n=0
        while s.pc!=STOP:
            n+=1
            if n>200000: raise RuntimeError('does not end, pc %X'%s.pc)
            if s.pc in s.stubs:
                v=s.stubs[s.pc](s); s.r[3]=s.r[3] if v is None else v&M64; s.pc=s.lr&0xFFFFFFFC; continue
            s.step(s.rd(s.pc,4))
    def cond(s,bo,bi):
        ok=True
        if not bo&4: s.ctr=(s.ctr-1)&M64; ok=((s.ctr&0xFFFFFFFF)!=0)!=bool(bo&2)
        if not bo&16: c=s.cr[bi>>2]; ok=ok and bool(c[bi&3] if bi&3<3 else 0)==bool(bo&8)
        return ok
    def step(s,i):
        r=s.r; op=i>>26; D=i>>21&31; A=i>>16&31; B=i>>11&31; im=sx(i,16); u=i&0xFFFF; nx=s.pc+4; ra=r[A] if A else 0
        W=lambda v: v&0xFFFFFFFF
        def rec(v):
            if i&1: s.cmp(0,sx(v,32),0)
        def rot(v,n): v=W(v); n&=31; return W(v<<n|v>>(32-n)) if n else v
        def mask(b,e): 
            m=(0xFFFFFFFF>>b)&W(0xFFFFFFFF<<(31-e)); return m if b<=e else (0xFFFFFFFF>>b)|W(0xFFFFFFFF<<(31-e))
        if op==14: r[D]=(ra+im)&M64
        elif op==15: r[D]=(ra+(im<<16))&M64
        elif op==7: r[D]=(sx(r[A],64)*im)&M64
        elif op==8: r[D]=(im-r[A])&M64
        elif op in(12,13):
            r[D]=(r[A]+im)&M64
            if op==13: s.cmp(0,sx(r[D],32),0)
        elif op==11: v=r[A]; s.cmp(D>>2,sx(v,64 if D&1 else 32),im)
        elif op==10: v=r[A]; s.cmp(D>>2,v if D&1 else W(v),u)
        elif op==16:
            if i&1: s.lr=nx
            if s.cond(D,A): nx=s.pc+sx(i&0xFFFC,16)
        elif op==18:
            if i&1: s.lr=nx
            nx=s.pc+sx(i&0x3FFFFFC,26)
        elif op==19:
            x=i>>1&1023
            if x in(16,528):
                t=(s.lr if x==16 else s.ctr)&0xFFFFFFFC; ok=s.cond(D,A)
                if i&1: s.lr=nx
                if ok: nx=t
            elif x!=150: raise NotImplementedError('19/%d at %X'%(x,s.pc))
        elif op in(20,21,23):
            v=rot(r[D],B if op!=23 else r[B]&31); m=mask(i>>6&31,i>>1&31); r[A]=(v&m)|(r[A]&~m&0xFFFFFFFF if op==20 else 0); rec(r[A])
        elif op==24: r[A]=r[D]|u
        elif op==25: r[A]=r[D]|u<<16
        elif op==26: r[A]=r[D]^u
        elif op==27: r[A]=r[D]^u<<16
        elif op in(28,29): r[A]=r[D]&(u<<16 if op==29 else u); s.cmp(0,sx(r[A],32),0)
        elif op==30:
            sh=B|(i>>1&1)<<5; me=(i>>6&31)|(i&32); x=i>>2&7; v=r[D]&M64; v=((v<<sh)|(v>>(64-sh)))&M64 if sh else v
            if x==0: v&=M64>>me
            elif x==1: v&=M64<<(63-me)&M64
            elif x==2: v&=(M64>>me)&(M64<<sh)
            elif x==3: m=(M64>>me)&(M64<<sh); v=(v&m)|(r[A]&~m)
            else: raise NotImplementedError('30/%d at %X'%(x,s.pc))
            r[A]=v&M64
            if i&1: s.cmp(0,sx(r[A],64),0)
        elif op==31:
            x=i>>1&1023; a,b,d=r[A],r[B],r[D]
            if x==0: s.cmp(D>>2,sx(a,64 if D&1 else 32),sx(b,64 if D&1 else 32))
            elif x==32: s.cmp(D>>2,a if D&1 else W(a),b if D&1 else W(b))
            elif x==339: r[D]={8:s.lr,9:s.ctr}[A]
            elif x==467:
                if A==8: s.lr=d
                else: s.ctr=d
            elif x&511 in(266,40,104,235): 
                r[D]={266:a+b,40:b-a,104:-a,235:sx(a,32)*sx(b,32)}[x&511]&M64; rec(r[D])
            elif x in(28,444,60,316,124,954,922,986,26,824,24,536,476):
                r[A]={28:lambda:d&b,444:lambda:d|b,60:lambda:d&~b,316:lambda:d^b,124:lambda:~(d|b),476:lambda:~(d&b),954:lambda:sx(d,8),922:lambda:sx(d,16),986:lambda:sx(d,32),26:lambda:32-W(d).bit_length(),824:lambda:sx(d,32)>>B,24:lambda:W(W(d)<<(b&63)),536:lambda:W(d)>>(b&63)}[x]()&M64; rec(r[A])
            elif x in(23,87,279,21): r[D]=s.rd(ra+b,{23:4,87:1,279:2,21:8}[x])
            elif x in(151,215,407,149): s.wr(ra+b,d,{151:4,215:1,407:2,149:8}[x])
            elif x in(278,246,598,854,1014): pass
            else: raise NotImplementedError('31/%d at %X'%(x,s.pc))
        elif op in(32,33,34,35,40,41,42):
            n={32:4,33:4,34:1,35:1,40:2,41:2,42:2}[op]; a=ra+im; v=s.rd(a,n); r[D]=sx(v,16)&M64 if op==42 else v
            if op in(33,35,41): r[A]=a&M64
        elif op in(36,37,38,39,44,45):
            n={36:4,37:4,38:1,39:1,44:2,45:2}[op]; a=ra+im; s.wr(a,r[D],n)
            if op in(37,39,45): r[A]=a&M64
        elif op==58:
            a=ra+sx(i&0xFFFC,16); x=i&3; r[D]=s.rd(a,8) if x<2 else sx(s.rd(a,4),32)&M64
            if x==1: r[A]=a&M64
        elif op==62:
            a=ra+sx(i&0xFFFC,16); s.wr(a,r[D],8)
            if i&3==1: r[A]=a&M64
        elif op in(48,50,52,54): pass      # floats: not followed (they only place things on the screen here)
        else: raise NotImplementedError('op %d at %X'%(op,s.pc))
        s.pc=nx&0xFFFFFFFF
