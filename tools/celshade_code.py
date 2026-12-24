"""Cel shading's program part (added 2026-12-23): code at CODE, changing values at DATA. Prints the launcher setting's words.
PICK  jumped to from 825B5138, the one place a model's shaders are picked (r31 = vertex key, r4 = pixel key): a lit model takes the banded pixel
      shader (key + 1); while an outline is drawn, the outline shader
LOAD  called instead of 825C5620 at 825F1C00: loads cmcels.csb, or the game's own cmpsdr.csb when it isn't there (then nothing else happens)
DRAW  the four model draw functions go through here: the model, then once more as its outline (flag 0x40 = back faces)"""
import struct
CODE,END,DATA=0x8270BCC0,0x8270C000,0x82975300
OK,LIT,LINE,BONES=0x5300,0x5304,0x5308,0x530C          # low halves of DATA's words
FN=[0x825BC3A0,0x825BD0B0,0x825BD4B8,0x825BDC78]
class A:
    def __init__(s,b): s.o=b; s.w=[]; s.L={}; s.fx=[]
    def at(s): return s.o+4*len(s.w)
    def lab(s,n): s.L[n]=s.at()
    def raw(s,x): s.w.append(x&0xffffffff)
    def d(s,op,rt,ra,i): s.raw(op<<26|rt<<21|ra<<16|i&0xffff)
    def li(s,r,v): s.d(14,r,0,v)
    def lis(s,r,v): s.d(15,r,0,v)
    def addi(s,r,a,v): s.d(14,r,a,v)
    def ori(s,a,r,v): s.d(24,r,a,v)
    def andi_(s,a,r,v): s.d(28,r,a,v)
    def lwz(s,r,o,a): s.d(32,r,a,o)
    def lbz(s,r,o,a): s.d(34,r,a,o)
    def stw(s,r,o,a): s.d(36,r,a,o)
    def stwu(s,r,o,a): s.d(37,r,a,o)
    def ld(s,r,o,a): s.d(58,r,a,o)
    def std(s,r,o,a): s.d(62,r,a,o)
    def x(s,rs,ra,rb,xo): s.raw(31<<26|rs<<21|ra<<16|rb<<11|xo<<1)
    def mr(s,a,r): s.x(r,a,r,444)
    def or_(s,a,r,b): s.x(r,a,b,444)
    def cmplw(s,a,b): s.x(6<<2,a,b,32)
    def cmplwi(s,a,v): s.d(10,6<<2,a,v)
    def rlwinm(s,a,r,sh,mb,me): s.raw(21<<26|r<<21|a<<16|sh<<11|mb<<6|me<<1)
    def rld(s,a,r,sh,m,xo): s.raw(30<<26|r<<21|a<<16|(sh&31)<<11|(m&31)<<6|(m>>5)<<5|xo<<2|(sh>>5)<<1)
    def rldicl(s,a,r,sh,mb): s.rld(a,r,sh,mb,0)
    def rldicr(s,a,r,sh,me): s.rld(a,r,sh,me,1)
    def mflr(s,r): s.raw(0x7c0802a6|r<<21)
    def mtlr(s,r): s.raw(0x7c0803a6|r<<21)
    def blr(s): s.raw(0x4e800020)
    def b(s,t,lk=0): s.fx.append((len(s.w),t,'b')); s.raw(18<<26|lk)
    def bl(s,t): s.b(t,1)
    def bc(s,c,t): bo,bi={'eq':(12,26),'ne':(4,26),'lt':(12,24)}[c]; s.fx.append((len(s.w),t,'c')); s.raw(16<<26|bo<<21|bi<<16)
    def done(s):
        for i,t,k in s.fx:
            o=(s.L[t] if isinstance(t,str) else t)-(s.o+4*i); m=0x3fffffc if k=='b' else 0xfffc
            assert -(m>>1)-4<=o<=m>>1; s.w[i]|=o&m
        return s.w
def code(lines,rigid):
    a=A(CODE)
    a.lab('PICK'); a.mr(28,4); a.lis(11,0x8297); a.lwz(10,OK,11); a.cmplwi(10,0); a.bc('eq','back')
    a.lwz(10,LINE,11); a.cmplwi(10,0); a.bc('ne','line')
    a.rldicl(10,31,50,43); a.lis(9,0x12); a.ori(9,9,0x5000); a.cmplw(10,9); a.bc('ne','back')      # two lamps: (key >> 14) & 1FFFFF = 125000
    a.li(9,rigid); a.cmplwi(9,0); a.bc('ne','lit')                                                  # setting: every model / only models with bones
    a.rldicl(10,31,2,62); a.cmplwi(10,0); a.bc('ne','lit'); a.lwz(10,BONES,11); a.cmplwi(10,0); a.bc('eq','back')
    a.lab('lit'); a.li(9,1); a.stw(9,LIT,11); a.ori(28,28,1); a.b('back')
    a.lab('line'); a.rldicl(10,31,50,43); a.lis(9,0x12); a.ori(9,9,0x5000); a.cmplw(10,9); a.bc('ne','none')
    a.ori(31,31,1); a.mr(3,31); a.ori(28,28,2); a.b('back')                                         # a lit part: its outline shaders
    a.lab('none'); a.rldicr(10,31,0,1); a.li(9,4); a.rldicr(9,9,32,31); a.or_(10,10,9); a.ori(31,10,0xC01); a.mr(3,31); a.li(28,0x200)   # unlit: nothing
    a.lab('back'); a.b(0x825B513C)

    a.lab('LOAD'); a.mflr(0); a.stw(0,-8,1); a.stwu(1,-0x70,1); a.std(31,0x50,1); a.std(30,0x58,1); a.mr(31,3); a.mr(30,3)
    a.lab('end'); a.lbz(9,0,30); a.addi(30,30,1); a.cmplwi(9,0); a.bc('ne','end'); a.addi(30,30,-9)
    a.lis(9,0x7073); a.ori(9,9,0x6472); a.lwz(10,0,30); a.cmplw(10,9); a.bc('ne','plain')           # ..\cm[psdr].csb
    a.lis(9,0x6365); a.ori(9,9,0x6C73); a.stw(9,0,30); a.bl(0x825C5620)                             # ..\cm[cels].csb
    a.lis(9,0x7073); a.ori(9,9,0x6472); a.stw(9,0,30); a.cmplwi(3,0); a.bc('eq','plain')
    a.lis(11,0x8297); a.li(9,1); a.stw(9,OK,11); a.b('out')
    a.lab('plain'); a.mr(3,31); a.bl(0x825C5620)
    a.lab('out'); a.ld(31,0x50,1); a.ld(30,0x58,1); a.addi(1,1,0x70); a.lwz(0,-8,1); a.mtlr(0); a.blr()

    for i in range(4): a.lab('T%d'%i); a.mflr(12); a.b(FN[i]+4)                                     # the functions themselves
    for i in range(4): a.lab('D%d'%i); a.li(8,i); a.b('DRAW') if i<3 else None
    a.lab('DRAW'); a.mflr(0); a.stw(0,-8,1); a.stwu(1,-0x90,1)
    for i,r in enumerate((3,4,5,6,7,8)): a.std(r,0x50+8*i,1)
    a.lis(11,0x8297); a.li(0,0); a.stw(0,LIT,11); a.cmplwi(8,2); a.bc('lt','pal')
    a.stw(0,BONES,11); a.bc('eq','c2'); a.bl('T3'); a.b('drawn')
    a.lab('c2'); a.bl('T2'); a.b('drawn')
    a.lab('pal'); a.li(0,1); a.stw(0,BONES,11); a.cmplwi(8,0); a.bc('eq','c0'); a.bl('T1'); a.b('drawn')
    a.lab('c0'); a.bl('T0')
    a.lab('drawn'); a.lis(11,0x8297); a.lwz(9,LIT,11); a.cmplwi(9,0); a.bc('eq','leave')
    a.li(9,lines); a.cmplwi(9,0); a.bc('eq','leave')                                                # setting: outlines
    a.ld(6,0x68,1); a.lis(9,-0x8000); a.cmplw(6,9); a.bc('ne','some'); a.li(6,0x305)                # the solid (1) and cut-out (4) parts, not the see-through ones (2)
    a.lab('some'); a.rlwinm(6,6,0,31,29); a.andi_(9,6,5); a.cmplwi(9,0); a.bc('eq','leave')
    a.li(9,1); a.stw(9,LINE,11); a.ld(3,0x50,1); a.ld(4,0x58,1); a.ld(5,0x60,1); a.ld(7,0x70,1); a.ld(8,0x78,1)
    a.cmplwi(8,0); a.bc('ne','flags'); a.li(7,0)
    a.lab('flags'); a.andi_(7,7,0x12); a.ori(7,7,0x40); a.cmplwi(8,2); a.bc('lt','l1'); a.bl('T3'); a.b('lined')
    a.lab('l1'); a.bl('T1')
    a.lab('lined'); a.lis(11,0x8297); a.li(0,0); a.stw(0,LINE,11)
    a.lab('leave'); a.li(0,0); a.stw(0,BONES,11); a.addi(1,1,0x90); a.lwz(0,-8,1); a.mtlr(0); a.blr()
    w=a.done(); assert a.at()<=END, hex(a.at())
    P=[(CODE+4*i,v) for i,v in enumerate(w)]
    br=lambda at,l,lk=0: (at,18<<26|(a.L[l]-at)&0x3fffffc|lk)
    P+=[br(0x825B5138,'PICK'),br(0x825F1C00,'LOAD',1)]+[br(FN[i],'D%d'%i) for i in range(4)]
    return P,a
ORIG={0x825B5138:0x7C9C2378,0x825F1C00:0x4BFD3A21,**{f:0x7D8802A6 for f in FN}}
OPTIONS=[('Off (the game\'s own shading)',None),('Characters and creatures',(0,0)),('Characters and creatures, with outlines',(1,0)),
         ('All models (weapons and objects too)',(0,1)),('All models, with outlines',(1,1))]
if __name__=='__main__':
    img=open(__import__('os').path.expanduser('~/psu-work/xex/psu_demo.pe'),'rb').read()
    g=lambda x: struct.unpack('>I',img[x-0x82000000:x-0x82000000+4])[0]
    P,a=code(1,1)
    for x,v in P: assert g(x)==(ORIG[x] if x in ORIG else 0),(hex(x),hex(g(x)))
    print('%d words, code %x-%x'%(len(P),CODE,a.at()),{k:hex(v) for k,v in a.L.items() if k.isupper()})
