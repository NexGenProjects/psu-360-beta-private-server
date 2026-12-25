"""Runs the beta's PowerPC code in Python, on a saved memory picture (a folder with idx.json and mem.bin) or on empty memory (added 2026-12-24).
Writes stay in this process. E=Emu(folder or None); E.call(addr, r3, r4 ..) -> r3; E.hook[addr]=f(E) replaces a function (return value -> r3, None: leave)."""
import json, struct, bisect, math
PG = 0x1000
class Emu:
    def __init__(s, D):
        s.i = sorted(json.load(open(D + 'idx.json'))) if D else []; s.k = [a for a, _, _ in s.i]; s.f = open(D + 'mem.bin', 'rb') if D else None; s.pg = {}; s.empty = not D
        s.g = [0] * 32; s.fr = [0.0] * 32; s.v = [bytes(16)] * 128; s.cr = [0] * 32; s.lr = s.ctr = 0; s.ca = 0; s.hook = {}; s.n = 0; s.trace = None; s.stub = None; s.missing = set(); s.dec = {}
    def page(s, p):
        b = s.pg.get(p)
        if b is None:
            a = p * PG; j = bisect.bisect_right(s.k, a) - 1; b = None
            if j >= 0:
                st, l, o = s.i[j]
                if a < st + l: s.f.seek(o + a - st); b = bytearray(s.f.read(PG)); b += bytes(PG - len(b))
            if b is None and (a >= 0xA0000000 or s.empty): b = bytearray(PG)      # the graphics part of memory, not saved
            if b is None: raise MemoryError('no memory at %X (pc %X)' % (a, s.pc))
            s.pg[p] = b
        return b
    def rd(s, a, n):
        a &= 0xFFFFFFFF; p, o = divmod(a, PG)
        if o + n <= PG: return bytes(s.page(p)[o:o + n])
        return b''.join(s.rd(a + i, 1) for i in range(n))
    def wr(s, a, b):
        a &= 0xFFFFFFFF; p, o = divmod(a, PG)
        if o + len(b) <= PG: s.page(p)[o:o + len(b)] = b
        else:
            for i, c in enumerate(b): s.wr(a + i, bytes([c]))
    def u(s, a, n=4): return int.from_bytes(s.rd(a, n), 'big')
    def w(s, a, v, n=4): s.wr(a, (v & (1 << 8 * n) - 1).to_bytes(n, 'big'))
    def flt(s, a): return struct.unpack('>f', s.rd(a, 4))[0]
    def text(s, a, n=80):
        r = ''
        for i in range(n):
            c = s.u(a + 2 * i, 2)
            if not c: break
            r += chr(c)
        return r
    def call(s, addr, *args, fargs=(), limit=3000000):
        keep = (list(s.g), list(s.fr), s.lr, getattr(s, 'pc', 0))
        if not s.g[1]: s.g[1] = 0x7018D000
        for i, a in enumerate(args): s.g[3 + i] = a & 0xFFFFFFFFFFFFFFFF
        for i, a in enumerate(fargs): s.fr[1 + i] = float(a)
        s.lr = 0xDEAD0000; s.run(addr, limit); r = s.g[3], s.fr[1]
        s.g, s.fr, s.lr, s.pc = list(keep[0]), list(keep[1]), keep[2], keep[3]
        s.fret = r[1]; return r[0]
    def setcr(s, f, a, b): s.cr[4 * f:4 * f + 4] = [int(a < b), int(a > b), int(a == b), 0]
    def run(s, pc, limit):
        M = 0xFFFFFFFFFFFFFFFF; W = 0xFFFFFFFF; g = s.g; fr = s.fr
        sx = lambda v, b: (v & (1 << b) - 1) - ((v >> b - 1 & 1) << b)
        def sng(x):
            try: return struct.unpack('>f', struct.pack('>f', x))[0]
            except OverflowError: return math.copysign(math.inf, x)
        def rot(v, sh): v &= W; return (v << sh | v >> 32 - sh) & W if sh else v
        def mask(mb, me):
            if mb <= me: return sum(1 << 31 - i for i in range(mb, me + 1))
            return W ^ sum(1 << 31 - i for i in range(me + 1, mb)) if me + 1 < mb else W
        n0 = s.n
        while pc != 0xDEAD0000:
            if s.stub and s.stub[0] <= pc < s.stub[1]:
                s.pc = pc; r = s.stub[2](s, pc); g[3] = (r or 0) & M; pc = s.lr; continue
            if pc in s.hook:
                s.pc = pc; r = s.hook[pc](s)
                if r is not False:
                    if r is not None: g[3] = r & M
                    pc = s.lr; continue
            s.pc = pc; s.n += 1
            if s.n - n0 > limit: raise RuntimeError('too long at %X' % pc)
            if s.trace: s.trace(pc)
            w = int.from_bytes(s.rd(pc, 4), 'big'); op = w >> 26; rt = w >> 21 & 31; ra = w >> 16 & 31; rb = w >> 11 & 31; im = sx(w, 16); nx = pc + 4
            if op == 14: g[rt] = ((g[ra] if ra else 0) + im) & M
            elif op == 15: g[rt] = ((g[ra] if ra else 0) + (im << 16)) & M
            elif op in (32, 33, 34, 35, 40, 41, 42, 43):
                a = ((g[ra] if ra else 0) + im) & W; n = {32: 4, 33: 4, 34: 1, 35: 1, 40: 2, 41: 2, 42: 2, 43: 2}[op]; v = s.u(a, n)
                g[rt] = sx(v, 16) & M if op in (42, 43) else v
                if op & 1: g[ra] = a
            elif op in (36, 37, 38, 39, 44, 45):
                a = ((g[ra] if ra else 0) + im) & W; s.w(a, g[rt], {36: 4, 37: 4, 38: 1, 39: 1, 44: 2, 45: 2}[op])
                if op & 1: g[ra] = a
            elif op in (48, 49, 50, 51):
                a = ((g[ra] if ra else 0) + im) & W; fr[rt] = struct.unpack('>f', s.rd(a, 4))[0] if op < 50 else struct.unpack('>d', s.rd(a, 8))[0]
                if op & 1: g[ra] = a
            elif op in (52, 53, 54, 55):
                a = ((g[ra] if ra else 0) + im) & W; s.wr(a, struct.pack('>f', sng(fr[rt])) if op < 54 else struct.pack('>d', fr[rt]))
                if op & 1: g[ra] = a
            elif op == 58:
                a = ((g[ra] if ra else 0) + (im & ~3)) & W; x = w & 3; g[rt] = s.u(a, 8) if x < 2 else sx(s.u(a, 4), 32) & M
                if x == 1: g[ra] = a
            elif op == 62:
                a = ((g[ra] if ra else 0) + (im & ~3)) & W; s.w(a, g[rt], 8)
                if w & 3 == 1: g[ra] = a
            elif op == 46:
                a = ((g[ra] if ra else 0) + im) & W
                for i in range(rt, 32): g[i] = s.u(a, 4); a += 4
            elif op == 47:
                a = ((g[ra] if ra else 0) + im) & W
                for i in range(rt, 32): s.w(a, g[i], 4); a += 4
            elif op == 10:
                a = g[ra] if rt & 1 else g[ra] & W; s.setcr(rt >> 2, a, w & 0xFFFF)
            elif op == 11:
                a = sx(g[ra], 64) if rt & 1 else sx(g[ra], 32); s.setcr(rt >> 2, a, im)
            elif op in (7,): g[rt] = sx(g[ra], 64) * im & M
            elif op == 8: v = (im & M) + (~g[ra] & M) + 1; g[rt] = v & M; s.ca = v >> 64
            elif op in (12, 13):
                v = g[ra] + (im & M); g[rt] = v & M; s.ca = v >> 64
                if op == 13: s.setcr(0, sx(g[rt], 64), 0)
            elif op in (24, 25): g[ra] = g[rt] | (w & 0xFFFF) << (16 if op == 25 else 0)
            elif op in (26, 27): g[ra] = g[rt] ^ (w & 0xFFFF) << (16 if op == 27 else 0)
            elif op in (28, 29): g[ra] = g[rt] & (w & 0xFFFF) << (16 if op == 29 else 0); s.setcr(0, sx(g[ra], 64), 0)
            elif op in (20, 21, 23):
                sh = rb if op != 23 else g[rb] & 31; m = mask(w >> 6 & 31, w >> 1 & 31); r = rot(g[rt], sh)
                g[ra] = (g[ra] & ~m & M | r & m) if op == 20 else ((r << 32 | r) & (m | (0 if (w >> 6 & 31) <= (w >> 1 & 31) else W << 32)))
                if w & 1: s.setcr(0, sx(g[ra], 64), 0)
            elif op == 30:
                x = w >> 2 & 7; mb = (w >> 6 & 31) | (w >> 5 & 1) << 5
                sh = rb | (w >> 1 & 1) << 5 if (w >> 4 & 1) == 0 or x < 4 else g[rb] & 63
                if w >> 4 & 1 and x >= 4: x = 8 + (w >> 1 & 1)
                v = g[rt]; r = (v << sh | v >> 64 - sh) & M if sh else v
                L = M >> mb
                if x == 0 or x == 8: g[ra] = r & L
                elif x == 1 or x == 9: g[ra] = r & (M << 63 - mb & M)
                elif x == 2: g[ra] = r & L & (M << sh & M)
                elif x == 3: m = L & (M << sh & M); g[ra] = g[ra] & ~m & M | r & m
                else: raise SystemExit('rld %08x at %x' % (w, pc))
                if w & 1: s.setcr(0, sx(g[ra], 64), 0)
            elif op == 18:
                t = sx(w & 0x3FFFFFC, 26) + (0 if w & 2 else pc)
                if w & 1: s.lr = pc + 4
                nx = t & W
            elif op in (16, 19) and (op == 16 or (w >> 1 & 0x3FF) in (16, 528)):
                ok = True
                if not rt & 4:
                    s.ctr = s.ctr - 1 & W; ok = (s.ctr != 0) != bool(rt & 2)
                if not rt & 16: ok = ok and s.cr[ra] == (rt >> 3 & 1)
                t = (sx(w & 0xFFFC, 16) + (0 if w & 2 else pc)) & W if op == 16 else (s.lr if (w >> 1 & 0x3FF) == 16 else s.ctr) & W & ~3
                if w & 1: s.lr = pc + 4
                if ok: nx = t
            elif op == 19:
                x = w >> 1 & 0x3FF; a, b = s.cr[ra], s.cr[rb]
                if x == 150: pass
                elif x == 0: s.cr[4 * (rt >> 2):4 * (rt >> 2) + 4] = s.cr[4 * (ra >> 2):4 * (ra >> 2) + 4]
                else: s.cr[rt] = {257: a & b, 449: a | b, 193: a ^ b, 225: 1 - (a & b), 33: 1 - (a | b), 289: 1 - (a ^ b), 129: a & (1 - b), 417: a | (1 - b)}[x]
            elif op == 31: s.x31(w, rt, ra, rb, sx)
            elif op in (59, 63): s.fp(w, op, rt, ra, rb, sng, sx)
            elif op in (2, 3): pass                      # twi / tdi
            elif op in (4, 5, 6): s.vmx(w, op, pc)
            else: raise SystemExit('op %d %08x at %x' % (op, w, pc))
            g[0] &= M; pc = nx
    def x31(s, w, rt, ra, rb, sx):
        g = s.g; M = 0xFFFFFFFFFFFFFFFF; W = 0xFFFFFFFF; x = w >> 1 & 0x3FF; A = g[ra]; B = g[rb]; S = g[rt]; ea = ((A if ra else 0) + B) & W; d = None; r = None
        if x == 0: a, b = (sx(A, 64), sx(B, 64)) if rt & 1 else (sx(A, 32), sx(B, 32)); s.setcr(rt >> 2, a, b); return
        if x == 32: a, b = (A, B) if rt & 1 else (A & W, B & W); s.setcr(rt >> 2, a, b); return
        if x in (4, 68, 598, 86, 470, 982, 54, 278, 246, 854): return
        if x == 1014:
            for i in range(32): s.w((ea & ~31) + i, 0, 1)
            return
        if x == 339: g[rt] = {8: s.lr, 9: s.ctr, 1: s.ca << 29}[ra]; return
        if x == 467:
            if ra == 8: s.lr = S & W
            elif ra == 9: s.ctr = S & W
            return
        if x == 371: g[rt] = s.n; return
        if x == 19: g[rt] = int(''.join(map(str, s.cr)), 2); return
        if x == 144:
            for f in range(8):
                if w >> 12 + 7 - f & 1: s.cr[4 * f:4 * f + 4] = [S >> 31 - 4 * f - i & 1 for i in range(4)]
            return
        L = {23: 4, 55: 4, 87: 1, 119: 1, 279: 2, 311: 2, 343: -2, 375: -2, 21: 8, 53: 8, 341: -4, 20: 4, 84: 8}
        if x in L: n = L[x]; v = s.u(ea, abs(n)); g[rt] = v if n > 0 else sx(v, -8 * n) & M; g[ra] = ea if x in (55, 119, 311, 375, 53) else g[ra]; return
        St = {151: 4, 183: 4, 215: 1, 247: 1, 407: 2, 439: 2, 149: 8, 181: 8, 150: 4, 214: 8}
        if x in St:
            s.w(ea, S, St[x])
            if x in (183, 247, 439, 181): g[ra] = ea
            if x in (150, 214): s.cr[0:4] = [0, 0, 1, 0]
            return
        if x in (535, 567): s.fr[rt] = struct.unpack('>f', s.rd(ea, 4))[0]; return
        if x in (599, 631): s.fr[rt] = struct.unpack('>d', s.rd(ea, 8))[0]; return
        if x in (663, 695): s.wr(ea, struct.pack('>f', s.fr[rt])); return
        if x in (727, 759): s.wr(ea, struct.pack('>d', s.fr[rt])); return
        if x == 983: s.wr(ea, struct.pack('>d', s.fr[rt])[4:]); return
        if x in (103, 231, 359, 487, 6, 38, 71, 7, 39, 135, 167, 199, 519, 551, 647, 679): return s.vls(x, rt, ea, w)
        o = x & 0x1FF
        if o == 266: d = A + B
        elif o == 40: d = B - A
        elif o == 104: d = -A
        elif o == 235: d = sx(A, 32) * sx(B, 32)
        elif o == 233: d = sx(A, 64) * sx(B, 64)
        elif o == 75: d = sx(A, 32) * sx(B, 32) >> 32
        elif o == 11: d = (A & W) * (B & W) >> 32
        elif o == 9: d = A * B >> 64
        elif o == 73: d = sx(A, 64) * sx(B, 64) >> 64
        elif o == 459: d = (A & W) // (B & W) if B & W else 0
        elif o == 457: d = A // B if B else 0
        elif o == 491: a, b = sx(A, 32), sx(B, 32); d = (abs(a) // abs(b) * (1 if (a < 0) == (b < 0) else -1) if b else 0) & W
        elif o == 489: a, b = sx(A, 64), sx(B, 64); d = abs(a) // abs(b) * (1 if (a < 0) == (b < 0) else -1) if b else 0
        elif o == 10: v = A + B; d = v; s.ca = v >> 64
        elif o == 8: v = (~A & M) + B + 1; d = v; s.ca = v >> 64
        elif o == 136: v = (~A & M) + B + s.ca; d = v; s.ca = v >> 64
        elif o == 138: v = A + B + s.ca; d = v; s.ca = v >> 64
        elif o == 202: v = A + s.ca; d = v; s.ca = v >> 64
        elif o == 200: v = (~A & M) + s.ca; d = v; s.ca = v >> 64
        elif o == 234: v = A + s.ca + M; d = v; s.ca = v >> 64
        if d is not None:
            g[rt] = d & M
            if w & 1: s.setcr(0, sx(g[rt], 64), 0)
            return
        if x == 28: r = S & B
        elif x == 60: r = S & ~B
        elif x == 444: r = S | B
        elif x == 412: r = S | ~B & M
        elif x == 316: r = S ^ B
        elif x == 284: r = ~(S ^ B)
        elif x == 124: r = ~(S | B)
        elif x == 476: r = ~(S & B)
        elif x == 26: r = 32 - (S & W).bit_length()
        elif x == 58: r = 64 - S.bit_length()
        elif x == 954: r = sx(S, 8)
        elif x == 922: r = sx(S, 16)
        elif x == 986: r = sx(S, 32)
        elif x == 24: r = (S & W) << (B & 63) & W if B & 63 < 32 else 0
        elif x == 536: r = (S & W) >> (B & 63)
        elif x == 27: r = S << (B & 127)
        elif x == 539: r = S >> (B & 127)
        elif x in (824, 792):
            sh = rb if x == 824 else B & 63; v = sx(S, 32); r = v >> sh; s.ca = int(v < 0 and (v & (1 << sh) - 1) != 0)
        elif x >> 1 == 413 or x == 794:
            sh = rb | (w >> 1 & 1) << 5 if x != 794 else B & 127; v = sx(S, 64); r = v >> sh; s.ca = int(v < 0 and (v & (1 << sh) - 1) != 0)
        if r is None: raise SystemExit('31/%d %08x at %x' % (x, w, s.pc))
        g[ra] = r & M
        if w & 1: s.setcr(0, sx(g[ra], 64), 0)
    def fp(s, w, op, rt, ra, rb, sng, sx):
        f = s.fr; rc = w >> 6 & 31; x5 = w >> 1 & 31; x = w >> 1 & 0x3FF; A, B, C = f[ra], f[rb], f[rc]; bits = lambda v: struct.unpack('>Q', struct.pack('>d', v))[0]; un = lambda v: struct.unpack('>d', struct.pack('>Q', v & 0xFFFFFFFFFFFFFFFF))[0]
        if op == 63 and x in (0, 32):
            nan = A != A or B != B; s.cr[4 * (rt >> 2):4 * (rt >> 2) + 4] = [int(A < B), int(A > B), int(A == B), int(nan)]; return
        if op == 63 and x in (72, 40, 264, 136, 12, 14, 15, 814, 815, 846, 583, 711, 70, 38, 134):
            if x == 72: r = B
            elif x == 40: r = un(bits(B) ^ 1 << 63)
            elif x == 264: r = abs(B)
            elif x == 136: r = -abs(B)
            elif x == 12: r = sng(B)
            elif x in (14, 15): v = int(B) if x == 15 else round(B); v = max(-1 << 31, min((1 << 31) - 1, v)); r = un(v & 0xFFFFFFFF)
            elif x in (814, 815): v = int(B) if x == 815 else round(B); r = un(max(-1 << 63, min((1 << 63) - 1, v)))
            elif x == 846: r = float(sx(bits(B), 64))
            elif x == 583: r = 0.0
            else: return
            f[rt] = r; return
        try:
            if x5 == 18: r = A / B if B else math.copysign(math.inf, A) if A else math.nan
            elif x5 == 20: r = A - B
            elif x5 == 21: r = A + B
            elif x5 == 25: r = A * C
            elif x5 == 22: r = math.sqrt(B) if B >= 0 else math.nan
            elif x5 == 24: r = 1 / B if B else math.inf
            elif x5 == 26: r = 1 / math.sqrt(B) if B > 0 else math.inf
            elif x5 == 23: r = C if A >= 0 else B; f[rt] = r; return
            elif x5 == 28: r = A * C - B
            elif x5 == 29: r = A * C + B
            elif x5 == 30: r = B - A * C
            elif x5 == 31: r = -(A * C + B)
            else: raise SystemExit('fp %08x at %x' % (w, s.pc))
        except OverflowError: r = math.inf
        f[rt] = sng(r) if op == 59 else r
    def vls(s, x, rt, ea, w):
        a = ea & ~15
        if x in (103, 359): s.v[rt] = s.rd(a, 16)
        elif x in (231, 487): s.wr(a, s.v[rt])
        elif x in (71, 39, 7): s.v[rt] = s.rd(a, 16)
        elif x in (199, 167, 135): n = {199: 4, 167: 2, 135: 1}[x]; o = ea & 15 & ~(n - 1); s.wr(a + o, s.v[rt][o:o + n])
        elif x == 6: k = ea & 15; s.v[rt] = bytes(range(k, k + 16))
        elif x == 38: k = 16 - (ea & 15); s.v[rt] = bytes(range(k, k + 16))
        elif x in (519, 551): k = ea & 15; s.v[rt] = s.rd(ea, 16 - k) + bytes(k)
        else: raise SystemExit('v-mem %d at %x' % (x, s.pc))
    def vmx(s, w, op, pc): raise SystemExit('vmx %08x (op %d, x %d) at %x' % (w, op, w & 0x7FF, pc))
