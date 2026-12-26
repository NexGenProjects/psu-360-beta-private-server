"""The type change window at any delay (added 2026-12-25): the game's own machine code (opener, maker, update, pick, Yes, end, the hold count, the receivers of 0113 and 1A07) runs in ppc.py with our
patch in it; windows, sounds and the network are stand-ins that keep to what the game's code asks of them. No server, no database, no game. usage: windowtest.py [psu_demo.pe] [delay ms ...]
For each delay: named cases first, then many runs with random presses. Wrong: controls still held a second after everything is closed; no way out by B while a window is up; a refused pick that says nothing."""
import sys,os,struct,random,json,re; HERE=os.path.dirname(os.path.abspath(__file__)); sys.path[:0]=[HERE,HERE+'/../..']
import ppc,type_patch
PE=sys.argv[1] if len(sys.argv)>1 and not sys.argv[1].isdigit() else 'E:/psu-work/xex/psu_demo.pe'; IMG=open(PE,'rb').read(); SX=lambda v:ppc.sx(v,32)
SHEET=json.load(open(HERE+'/../../../sheets/type_window.json',encoding='utf-8'))
NEW=[(int(r['address'],16),bytes.fromhex(r['value'][2:] if r['value'].startswith('0x') else r['value'])) for r in type_patch.rows(SHEET)]
OLD=[(0x82706100,bytes.fromhex('7D8802A69181FFF89421FFA04BC817E52C03FFFF40820008428000183860FFFF4BB392993D60829739400001994B4C1038600001382100608181FFF87D8803A64E8000203D608297894B4C102C0A00004182001439400000994B4C103860FFFF4BB392D13D4082914BC810DC')),(0x82387240,bytes.fromhex('4837EF04'))]
ASKS=[(0x8238769C,bytes.fromhex('48000010'))]
WIN,LIST,HOLD,FLAG,MENU,PARENT,APP=0x8290E8C4,0x8290E8C8,0x828F93C8,0x82974C10,0x828F96CC,0x828F9680,0x82716BA0
MSG={0x1A:'already this type',0x1B:'not open to you',0x19:'refused',0x2B:'not enough Meseta',0xA4:'not in a party'}
class Game:
    def __init__(s,patch,delay,job=0,meseta=400,price=1000,shut=(5,6),party=False,answers=True):
        c=s.c=ppc.Cpu(IMG); s.delay=max(1,round(delay*60/1000)); s.t=0; s.due=[]; s.win={}; s.said=[]; s.sent=[]; s.price=price; s.shut=shut; s.answers=answers; s.dead=set(); s.next=1000; s.pack=0; s.ended=0
        for a,b in patch+ASKS: m,o=c.at(a); m[o:o+len(b)]=b
        s.char=c.alloc(0x900,0); c.wr(s.char+0x4F2,job,1); c.wr(s.char+0x568,meseta,4); vt=c.alloc(0x300,0); c.wr(s.char,vt,4); c.wr(vt+0xF4,0x82000001&~3 or 0,4)
        for o,a in ((0xF4,0x8200F000),(0xF8,0x8200F010)): c.wr(vt+o,a,4)
        c.wr(PARENT,c.alloc(0x40,0),4); menu=c.alloc(0x80,0); c.wr(MENU,menu,4); c.wr(menu+0x34,0,4); c.wr(APP,1,4)
        for a in (WIN,LIST): c.wr(a,0,4)
        c.wr(HOLD,0,1); c.wr(FLAG,0,1)
        S=c.stubs; no=lambda c:0
        for a in (0x82358CD0,0x823DE208,0x8226BC30,0x82358DC0,0x8226A368,0x8220C148,0x8220C2F0,0x82243E60,0x8227BB28,0x82293D40,0x821F29F8,0x825EA1E0): S[a]=no
        S[0x8263A600]=s.fill; S[0x82639F90]=s.copy; S[0x8226A328]=lambda c:c.alloc(c.r[3]&0xFFFF); S[0x8226BA80]=lambda c:s.id(); S[0x822D9790]=lambda c:5; S[0x8222DC10]=lambda c:s.char
        S[0x82358318]=lambda c:1; S[0x82358500]=lambda c:s.load(); S[0x82357990]=lambda c:int(bool(s.pack and s.t>=s.pack)); S[0x823585C0]=lambda c:0x40000100; S[0x82207AF0]=lambda c:int(party)
        S[0x822B3F90]=S[0x822B3B50]=lambda c:s.id(); S[0x8226A148]=lambda c:s.dead.add(c.r[3]&0xFFFFFFFF); S[0x82387DD0]=lambda c:s.open('list'); S[0x82299B20]=lambda c:s.open('confirm')
        S[0x8227DBE8]=lambda c:-1 if not c.r[3]&0xFFFFFFFF else (s.said.append(MSG.get(c.r[4]&0xFFFF,c.r[4])),s.open('message'))[1]; S[0x822937D8]=lambda c:(s.said.append('message'),s.open('message'))[1]
        S[0x8227B830]=lambda c:int(c.rd(c.r[3],8) in s.win); S[0x8226CDA0]=lambda c:0x40000200; S[0x821BD018]=no; S[0x8228AF28]=lambda c:c.rd(c.r[3],4); S[0x82279AB8]=lambda c:(s.sent.append('change type'),0)[1]
        S[0x8200F000]=lambda c:s.ask(); S[0x8200F010]=no; S[0x82359298]=lambda c:s.wait(); c.low[0x100:0x120]=bytes(32)
    def id(s): s.next+=1; return s.next
    def fill(s,c): m,o=c.at(c.r[3]); n=c.r[5]&0xFFFFFF; m[o:o+n]=bytes([c.r[4]&255])*n
    def copy(s,c): a,b=c.at(c.r[3]),c.at(c.r[4]); n=c.r[5]&0xFFFFFF; a[0][a[1]:a[1]+n]=b[0][b[1]:b[1]+n]
    def load(s):
        if not s.pack: s.pack=s.t+20       # the shop windows' file, a third of a second
        return 1
    def open(s,k): i=s.id(); s.win[i]=k; return i
    def ask(s):
        s.sent.append('0110 kind 2')
        if s.answers: s.due+= [(s.t+s.delay,'0113'),(s.t+s.delay,'1A07')]
        return 0
    def wait(s):
        s.waited=getattr(s,'waited',0)+1
        if s.waited>10800 and not any(k=='message' for k in s.win.values()): i=s.open('message'); w=s.c.rd(WIN,4); s.c.wr(w+600,i,8); s.c.wr(w+0x28C,5,4); s.said.append('no answer')
        return 0
    def hold(s): return s.c.rd(HOLD,1)
    def window(s): return s.c.rd(WIN,4)
    def script(s):      # the talk's end as TalkScript writes it: the hold of the talk, the window, the hold back
        s.c.call(0x8223F3B8,-1); s.c.call(0x82706100); s.c.call(0x8223F430,-1); s.waited=0
    def answer(s,k):
        c=s.c; p=c.alloc(0x340,0); 
        if k=='0113':
            for j in range(16): c.wr(p+0x34+j*0x30,int(j not in s.shut),4)
            c.call(0x822365A8,p)
        else: c.wr(p+0x30,s.price,4); c.wr(p+0x34,0,4); [c.wr(p+0x38+j,1,1) for j in range(16)]; c.call(0x82357BD8,p)
    def frame(s):
        s.t+=1; c=s.c
        for d in [d for d in s.due if d[0]<=s.t]: s.due.remove(d); s.answer(d[1])
        if s.window(): c.call(0x82387268,s.window())
        s.sweep()
    def sweep(s):      # what is marked goes at the end of a frame, a window with all its own
        for a in list(s.dead):
            s.dead.discard(a)
            if a==s.window(): s.win.clear(); s.c.wr(LIST,0,4); s.c.call(0x82387630,a,1); s.ended+=1
    def top(s): return max(s.win) if s.win else None
    def press(s,b,job=0,yes=True):
        """A or B goes to the window on top (822786B8); the list's A is 82387680, its B 823873C8, the confirm's Yes 823873E8."""
        t=s.top()
        if t is None: return None
        k=s.win[t]; c=s.c; w=s.window()
        if k=='message': del s.win[t]
        elif k=='confirm':
            del s.win[t]
            if b=='A' and yes: c.call(0x823873E8,t)
        elif b=='B': c.call(0x823873C8,w+0x20)
        else: n=len(s.said),len(s.win); c.call(0x82387680,w+0x20,0,job); return n!=(len(s.said),len(s.win))
        return True
def out(g):      # can the player always get out with B alone?
    for i in range(600):
        g.frame()
        if i%10==9: g.press('B')
        if not g.window() and i>60: break
    for i in range(60): g.frame()
    return g.hold()==0 and not g.window()
def cases(patch,delay):
    r=[]
    def do(name,good,say=''): r.append((name,bool(good),say))
    def run(g,n):
        for i in range(n): g.frame()
    n=max(1,round(delay*60/1000))+45
    g=Game(patch,delay); g.script(); do('held while it waits',g.hold()==1); run(g,n); do('the list comes',list(g.win.values())==['list'],g.win); g.press('B'); run(g,5); do('B closes it, controls free',g.hold()==0 and not g.window(),g.hold())
    run(g,100); g.script(); run(g,n); do('a second time 2 s later: the list again',list(g.win.values())==['list'],g.win); do('... and free again after B',out(g),g.hold())
    for name,job,kw in (('own type',0,{}),('a type not open',5,{})):
        g=Game(patch,delay,**kw); g.script(); run(g,n); x=g.press('A',job); do('A on %s is answered'%name,x,g.said or 'nothing happens'); do('... then B gets out',out(g))
    g=Game(patch,delay,meseta=400); g.script(); run(g,n); g.press('A',2); g.press('A'); run(g,3); do('Yes without the Meseta says so',g.said,g.said or 'the window is just gone'); do('... then free',out(g))
    g=Game(patch,delay,meseta=5000); g.script(); run(g,n); g.press('A',2); g.press('A'); run(g,3); do('Yes with the Meseta asks the server',g.sent[-1:]==['change type'],g.sent); do('... then free',out(g))
    g=Game(patch,delay,party=True); g.script(); run(g,n); do('in a party too',list(g.win.values())==['list'],(g.win,g.said)); do('... then free',out(g))
    g=Game(patch,delay); g.script(); g.frame(); g.c.call(0x82386F68); g.script(); run(g,n); do('opened again in the frame it is closing: free at the end',out(g),'held %d'%g.hold())
    g=Game(patch,delay); g.script(); g.frame(); g.c.call(0x82386F68); g.frame(); do('closed before the answers: free',g.hold()==0,g.hold()); g.script(); run(g,n); do('... the late answers and a new window: the list',list(g.win.values())==['list'],g.win); do('... then free',out(g),g.hold())
    return r
def fuzz(patch,delay,runs,seed=1):
    R=random.Random(seed); bad=silent=0; how=''
    for k in range(runs):
        g=Game(patch,delay,job=R.randrange(5),meseta=R.choice((0,400,5000)),party=R.random()<.3); log=[]
        for i in range(400):
            g.frame()
            if R.random()<.06:
                x=R.random()
                if g.top() is None and g.hold()==0: g.script(); log.append('%d talk'%i)
                elif x<.05 and g.window(): g.c.call(0x82386F68); log.append('%d menu ends it'%i); 
                elif g.top() is not None:
                    b=R.choice('AAB'); j=R.randrange(8); y=R.random()<.5; got=g.press(b,j,y); log.append('%d %s %d %s'%(i,b,j,y)); silent+=got is False
        if not out(g): bad+=1; how=how or ', '.join(log)
    return bad,silent,how
if __name__=='__main__':
    delays=[int(a) for a in sys.argv[1:] if a.isdigit()] or [17,100,300,1000]; wrong=0
    for name,patch in (('as installed (mode 1)',OLD),('repaired (mode 0)',NEW)):
        for d in delays:
            c=cases(patch,d); b,sil,how=fuzz(patch,d,60); miss=[x for x in c if not x[1]]; print('%-22s %4d ms: %d of %d cases right; 60 random runs: %d end with the controls held, %d picks not answered'%(name,d,len(c)-len(miss),len(c),b,sil))
            for x in miss: print('      WRONG %s: %s'%(x[0],x[2]))
            if how: print('      first held:',how[:300])
            if patch is NEW: wrong+=len(miss)+b+sil
    print('PASS' if not wrong else 'FAIL'); sys.exit(bool(wrong))
