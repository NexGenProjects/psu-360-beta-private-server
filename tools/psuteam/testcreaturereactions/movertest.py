"""mover.py's cases (added 2026-12-26). The push out of a shut door is a stand-in; that the creature obeys it is the game's code. usage: python movertest.py"""
import os, struct, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mover as M
ok=[]
def say(n,c,x): ok.append(bool(c)); print('ok  ' if c else 'BAD ',n,x)
flat=lambda x:(0,M.FLOOR)
for s in (3,6.6,13.5,23.1):
    e=M.fly(M.World(lambda x:(0,M.FLOOR) if x<=100 else None,wall=100),lambda n:s,60)[-1]; say('a wall at 100, %s a frame'%s,e[0]<=100 and e[1]==0,e)
    e=M.fly(M.World(lambda x:(0,M.FLOOR) if x<=100 else (0,M.WALL)),lambda n:s,60)[-1]; say('floor nobody may stand on from 100 (0xFFEC)',e[0]<=100,e)
    e=M.fly(M.World(lambda x:(0,M.FLOOR) if x<=100 else (-20,M.PIT)),lambda n:s,60)[-1]; say('a pit only flyers cross from 100 (0x40FFEC)',e[0]<=100 and e[1]==0,e)
    e=M.fly(M.World(lambda x:(0,M.FLOOR) if x<=100 else (-400,M.FLOOR)),lambda n:s,60)[-1]; say('an edge 400 deep at 100',e[0]<=100 and e[1]==0,e)
    e=M.fly(M.World(lambda x:(0,M.FLOOR) if x<=100 else (0,0x200000)),lambda n:s,60)[-1]; say('ground of a gate from 100 (0x200000)',e[0]<=100,e)
    e=M.fly(M.World(lambda x:(0,M.FLOOR) if x<=100 else (0,0x200000)),lambda n:s,60,state=9)[-1]; say('   the same for one that is going through a gate (state 9): it passes',e[0]>100,e)
    e=M.fly(M.World(flat,door=100),lambda n:s,60)[-1]; say('a shut door at 100',e[0]<=100,e)
    e=M.fly(M.World(lambda x:(0,M.FLOOR) if x<=100 else (-60,M.FLOOR)),lambda n:s if n<20 else 0,160)[-1]; say('an edge 60 deep: falls down and stands below' if e[0]>100 else 'an edge 60 deep, not reached',e[1]==(-60 if e[0]>100 else 0),e)
    e=M.fly(M.World(lambda x:(0,M.FLOOR) if x<=100 else (30,M.FLOOR)),lambda n:s,60)[-1]; say('a ledge 30 up at 100',e[0]<=100,e)
# the leash: in every state but walking home and dying, a creature further from its home than it may roam goes home (82340210 -> state 7, way 3: it fades out and stands at home again, 82344BB8)
def leash(far, state, high=0.0):
    c = M.fppc.Cpu(M.IMG); st, home, at = c.alloc(0x40, 0), c.alloc(0x20, 0), c.alloc(0x20, 0); wr = lambda a, b: [c.wr(a + k, v, 1) for k, v in enumerate(b)]; went = []
    wr(st, M.I(state)); wr(home, M.F(0) + M.F(0) + M.F(0) + M.F(220)); wr(at, M.F(far) + M.F(high) + M.F(0)); c.stubs.update({0x8232F460: lambda k: home, 0x8232FA28: lambda k: at, 0x82340100: lambda k: went.append(k.r[4]) or 0})
    c.call(0x82340210, st, 0, 0); return went
for far, high, state, want in ((215, 0, 0x10, []), (225, 0, 0x10, [3]), (100, -210, 0x10, [3]), (225, 0, 5, [3]), (225, 0, 0x12, []), (225, 0, 7, [])): x = leash(far, state, high); say('%d away and %d up, roams 220, state %X' % (far, high, state), x == want, x)
print(sum(ok),'of',len(ok))
