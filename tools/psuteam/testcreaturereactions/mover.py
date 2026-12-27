"""A creature thrown at a wall, over a ledge, at a pit's edge and at a shut door, by the game's own code (added 2026-12-26): 823340A0, which moves every creature a frame, run whole in an interpreter.
Stood in for: the map (its floor and wall rays), the motion's own way (how far a frame), the bodies' push (doors, boxes, other creatures), the model. usage: python mover.py"""
import os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(HERE, '..', 'testenemyhits')); import fppc
IMG = bytearray(open('E:/psu-work/xex/psu_demo.pe', 'rb').read())
F = lambda v: struct.pack('>f', v); I = lambda v: struct.pack('>I', v & 0xFFFFFFFF)
FLOOR, WALL, PIT = 0xFFFF, 0xFFEC, 0x40FFEC      # collision.ynr's own marks
class World:
    """floor(x) -> (height, mark) or None; wall: where one stands across x"""
    def __init__(s, floor, wall=None, door=None): s.floor, s.wall, s.door = floor, wall, door
def fly(w, step, frames=60, start=0.0, high=0.0, up=0.0, state=0x10):
    c = fppc.Cpu(IMG); o = c.alloc(0x1000, 0); hit = c.alloc(0x40, 0); far = c.alloc(0x40, 0); ray = c.alloc(0x40, 0); table = c.alloc(0x40, 0); x0 = start
    wr = lambda a, b: [c.wr(a + k, v, 1) for k, v in enumerate(b)]; f = lambda a: struct.unpack('>f', int(c.rd(a, 4)).to_bytes(4, 'big'))[0]
    c.call(0x8233AAD0, o + 0x7F0); wr(o + 0xA60, F(1.0)); wr(o + 0x33C, I(state)); wr(o + 0xAD0, F(0)); wr(o + 0xAE4, b'\1'); wr(o + 0x124, F(x0) + F(w.floor(x0)[0] + high) + F(0)); wr(o + 0x264, F(x0) + F(w.floor(x0)[0]) + F(0)); wr(o + 0x7F4, F(up))
    wr(ray, I(table)); wr(table + 4, I(0x7FFF0000))
    def motion(k): wr(k.r[3], F(step(n)) + F(0) + F(0)); k.r[3] = k.r[3]; return k.r[3]
    def push(k):
        x = f(o + 0x124)
        if w.door is None or x < w.door - 20: return 0
        wr(k.r[4], F(w.door - 20 - x - step(n)) + F(0) + F(0)); return 1      # a body in the way pushes it out
    def ground(k):
        x, y = f(k.r[5]), f(k.r[5] + 4); g = w.floor(x)
        if not g or not g[1] & k.r[6] or not y + k.f[1] >= g[0] >= y - k.f[2]: return 0
        wr(hit, F(x) + F(g[0]) + F(0) + F(0) + F(1) + F(0) + F(0) + F(0) + I(g[1])); return hit
    def wall(k):
        a, b = f(k.r[4]), f(k.r[5])
        if w.wall is None or not (a < w.wall < a + b): return 0
        wr(far, F(w.wall) + F(0) + F(0) + F(-1) + F(0) + F(0) + F(0) + F(w.wall - a) + I(WALL)); return far
    c.stubs.update({0x82332D50: motion, 0x82330D48: push, 0x8234A108: lambda k: 0, 0x8218F160: ground, 0x82264780: lambda k: ray, 0x7FFF0000: wall, 0x82330C28: lambda k: 0, 0x82337CC8: lambda k: 0, 0x82336D50: lambda k: 0,
                    0x82269398: lambda k: k.r[3], 0x826074E8: lambda k: 0})
    out = []
    for n in range(frames): c.call(0x823340A0, o); out.append((round(f(o + 0x124), 1), round(f(o + 0x128), 1)))
    return out
