"""Runs the game's own Jukebox code with jukebox_patch.py's rows in it, word by word in Python (added 2026-12-24): the window being made, the flags
of a 1325, the list being filled, a pick, a room's own song. The rest of the game is made up: the list widget, the texts, the sound player.
usage: python -X utf8 tools/jukebox_patch_test.py   (needs the program image, see patch_check.py; without it nothing is tested)"""
import json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import jukebox_patch, patch_check

IMG = patch_check.image()
if IMG is None:
    print('jukebox patch: no program image here, not tested'); sys.exit(0)
SHEET = json.load(open(os.path.join(HERE, '..', 'sheets', 'jukebox.json'), encoding='utf-8'))
ROWS, SLOTS = SHEET['rows'], SHEET['slots']
M64, RET = (1 << 64) - 1, 0x80000000
NEW, STACK, PACKET, WIDGET, ROOM = 0x41000000, 0x70010000, 0x42000000, 0x43000000, 0x44000000
SUB, READY = 0x80000100, 0x82370000     # made-up code addresses


class Game:
    def __init__(self, sheet):
        self.pages, self.text, self.played, self.items, self.alloc = {}, [], [], [], []
        for r in jukebox_patch.rows(sheet) if sheet else []:
            v = bytes.fromhex(r['value'] if r['type'] == 'bytes' else r['value'][2:])
            self.put(int(r['address'], 16), v)

    def page(self, a):
        k = a >> 12
        if k not in self.pages:
            at = (k << 12) - 0x82000000
            self.pages[k] = bytearray(IMG[at:at + 4096].ljust(4096, b'\0') if 0 <= at < len(IMG) else 4096)
        return self.pages[k]

    def get(self, a, n): return bytes(self.page(a + i)[a + i & 4095] for i in range(n))
    def put(self, a, b):
        for i, x in enumerate(b): self.page(a + i)[a + i & 4095] = x
    def rd(self, a, n): return int.from_bytes(self.get(a, n), 'big')
    def wr(self, a, n, v):
        a &= 0xFFFFFFFF
        if self.alloc and NEW <= a < NEW + 0x10000: assert a + n <= NEW + self.alloc[-1], 'writes past the window: +%X' % (a - NEW)
        self.put(a, (v & (1 << 8 * n) - 1).to_bytes(n, 'big'))
    def str8(self, a):
        s = b''
        while (c := self.get(a + len(s), 1)) != b'\0': s += c
        return s.decode('ascii')
    def str16(self, a):
        s = b''
        while (c := self.get(a + len(s), 2)) != b'\0\0': s += c
        return s.decode('utf-16-be')

    def call(self, t, g):
        """A function of the game outside the Jukebox: what it gives back, or None to run its code."""
        a = [x & 0xFFFFFFFF for x in g]
        if t == 0x8226A328: self.alloc.append(a[3]); self.put(NEW, b'\xEE' * a[3]); return NEW
        if t in (0x8236F170, 0x82369FA8, 0x82371788, 0x8226BA80, 0x822928C0, 0x8227BD88, 0x825E9E00, 0x8236C7B0): return a[3]
        if t == 0x82639F90:     # copies (to, from, bytes)
            for i in range(a[5]): self.wr(a[3] + i, 1, self.rd(a[4] + i, 1))
            return a[3]
        if t == 0x82160100: self.put(a[3], bytes(0x68)); return a[3]        # an empty row
        if t == 0x8226BBB0: return WIDGET
        if t == 0x823617E8: self.text.append(a[5]); return 0x45000000 + 0x100 * a[5] if a[4] == 0x1A else 0
        if t == SUB:        # the widget's 'add a row': (widget, row)
            r, at = a[4], self.rd(a[4] + 4, 4)
            own, slot = self.rd(r + 8, 1), self.rd(r + 0x18, 4)
            assert a[3] == WIDGET and len(self.items) < 128, 'the list widget has 128 rows'
            assert own == (0x70000000 <= at < STACK), 'a title on the stack must be copied, any other not'
            self.items.append((slot, self.str16(at))); return 0x5000 + len(self.items)
        if t == 0x825E9D38: self.played.append(self.str8(a[3])); return 0
        return None

    def run(self, pc, *args, regs={}, stop=()):
        g = [0x1111111100000000 + i for i in range(32)]
        g[1] = STACK
        for i, x in enumerate(args): g[3 + i] = x
        for i, x in regs.items(): g[i] = x
        keep, lr, ctr, cr, steps = list(g), RET, 0, {}, 0
        sx = lambda v, b: (v & (1 << b) - 1) - (1 << b) if v >> b - 1 & 1 else v & (1 << b) - 1
        def mask(mb, me): return sum(1 << 31 - i for i in range(32) if (mb <= i <= me if mb <= me else i >= mb or i <= me))
        while pc != RET:
            if pc in stop: return pc
            steps += 1; assert steps < 200000, 'runs forever'
            w = self.rd(pc, 4); op, rt, ra, rb, im, nx = w >> 26, w >> 21 & 31, w >> 16 & 31, w >> 11 & 31, sx(w, 16), pc + 4
            ea = (g[ra] if ra else 0) + im & 0xFFFFFFFF
            def cmp(f, a, b): cr.update({4 * f: a < b, 4 * f + 1: a > b, 4 * f + 2: a == b})
            if op in (14, 15): g[rt] = ((g[ra] if ra else 0) + (im << 16 if op == 15 else im)) & M64
            elif op in (32, 34, 40, 42): v = self.rd(ea, {32: 4, 34: 1}.get(op, 2)); g[rt] = sx(v, 16) & M64 if op == 42 else v
            elif op in (36, 38, 44): self.wr(ea, {36: 4, 38: 1, 44: 2}[op], g[rt])
            elif op == 37: self.wr(ea, 4, g[rt]); g[ra] = ea
            elif op == 58 and w & 3 == 0: g[rt] = self.rd(ea, 8)
            elif op == 62 and w & 3 == 0: self.wr(ea, 8, g[rt])
            elif op == 24: g[ra] = g[rt] | w & 0xFFFF
            elif op == 10: a, b = g[ra], w & 0xFFFF; cmp(rt >> 2, a if rt & 1 else a & 0xFFFFFFFF, b)
            elif op == 11: cmp(rt >> 2, sx(g[ra], 64 if rt & 1 else 32), im)
            elif op == 21:
                x = g[rt] & 0xFFFFFFFF; n = rb; g[ra] = (x << n | x >> 32 - n) & 0xFFFFFFFF & mask(w >> 6 & 31, w >> 1 & 31)
                if w & 1: cmp(0, sx(g[ra], 32), 0)
            elif op == 31:
                x = w >> 1 & 1023; i = ((g[ra] if ra else 0) + g[rb]) & 0xFFFFFFFF
                if x in (0, 32): f = 32; a, b = g[ra], g[rb]; cmp(rt >> 2, *((sx(a, f), sx(b, f)) if x == 0 else (a & 0xFFFFFFFF, b & 0xFFFFFFFF)))
                elif x == 444: g[ra] = g[rt] | g[rb]
                elif x == 266: g[rt] = g[ra] + g[rb] & M64
                elif x in (23, 87, 279): g[rt] = self.rd(i, {23: 4, 87: 1, 279: 2}[x])
                elif x in (151, 215): self.wr(i, 4 if x == 151 else 1, g[rt])
                elif x == 339: g[rt] = lr if ra == 8 else ctr
                elif x == 467:
                    if ra == 8: lr = g[rt] & 0xFFFFFFFF
                    else: ctr = g[rt] & 0xFFFFFFFF
                else: raise AssertionError('word %08x at %x' % (w, pc))
            elif op == 16:
                t, go = pc + sx(w & 0xFFFC, 16), rt == 20
                if rt == 16: ctr -= 1; go = ctr != 0
                elif rt in (4, 12): go = cr[ra] == (rt == 12)
                elif rt != 20: raise AssertionError('bc %d' % rt)
                if go: nx = t
            elif op == 19 and (w >> 1 & 1023) in (16, 528):
                t = lr if w >> 1 & 1023 == 16 else ctr
                if rt == 20 or cr[ra] == (rt == 12):
                    nx = t
                    if w & 1: lr = pc + 4
            elif op == 18:
                nx = pc + sx(w & 0x3FFFFFC, 26)
                if w & 1: lr = pc + 4
            elif w == 0x60000000: pass
            else: raise AssertionError('word %08x at %x' % (w, pc))
            if op in (18, 19) and nx != RET:
                v = self.call(nx, g)
                if v is not None:
                    for r in (0, 2, *range(4, 13)): g[r] = 0xDEAD0000DEAD0000 + r       # a call may change these
                    g[3] = v; nx = lr
            pc = nx
        assert g[1] == STACK and all(g[r] == keep[r] for r in range(14, 32)), 'registers not kept'
        return g[3] & 0xFFFFFFFF


def ok(what, good):
    print(('ok   ' if good else 'FAIL ') + what)
    if not good: sys.exit(1)


def ready(sheet):
    """A game with the room's texts, the list widget and an open Jukebox window."""
    m = Game(sheet)
    for i in range(64): m.put(0x45000000 + 0x100 * i, ('line %d' % i).encode('utf-16-be') + b'\0\0')
    m.put(WIDGET, struct.pack('>I', WIDGET + 0x1000)); m.put(WIDGET + 0x10E4, struct.pack('>I', SUB))
    m.put(0x82904D70, struct.pack('>I', ROOM)); m.put(0x828F9680, struct.pack('>I', 1)); m.put(0x82906B88, bytes(4))
    m.run(0x823719E8, 0)
    return m


def flags(m, on, length=None):
    b = bytes(1 if i in on else 0 for i in range(SLOTS))[:(length or 0x30 + SLOTS) - 0x30]
    m.put(PACKET, struct.pack('>I', 0x30 + len(b)).ljust(0x30, b'\0') + b + b'\x01' * 256)      # what follows a packet is not a flag
    m.run(0x82365D08, PACKET)
    return m.rd(NEW + 0x52C, 4)


def listed(m):
    m.items.clear(); m.text.clear()
    n = m.run(0x82371AE8, NEW, M64, 2, 0)
    assert n == len(m.items), 'the list counts %d of %d' % (n, len(m.items))
    return m.items


def title(slot): r = ROWS[slot]; return r['title'] if r['game_line'] == 'none' else 'line %d' % r['game_line']


last = (26, 'line 26')         # the row the list always adds
old = ready(None)
ok('the unpatched game: a 1325 of %d flags counts its 32, nothing past them is written' % SLOTS, flags(old, range(SLOTS)) == 32 and old.alloc == [0x530])
ok('the unpatched game: lists its own 27 songs and My Room', [s for s, _ in listed(old)] == [*range(27), 26])
for s in (31, 32, 45, len(ROWS) - 1, 126): old.run(0x82361B38, s)
ok('the unpatched game: a song it lacks plays nothing', old.played == [])
old.run(0x82361B38, 26); ok('the unpatched game: My Room plays', old.played == ['xa_MYROOM.adx'])

for on in (False, True):
    S = dict(SHEET, unlock_scrambled=on)
    m = ready(S)
    print('-- with%s the key for the scrambled songs' % ('' if on else 'out'))
    ok('the window is made: %X bytes, every handle empty' % m.alloc[0], m.alloc == [jukebox_patch.OBJECT] and m.get(NEW + jukebox_patch.HANDLES, 4 * SLOTS + 4) == bytes(4 * SLOTS + 4) and m.rd(NEW + 0x52C, 4) == 0xFFFFFFFF)
    ok('every flag set: all %d songs with their titles, then My Room' % len(ROWS), flags(m, range(SLOTS)) == SLOTS and listed(m) == [(i, title(i)) for i in range(len(ROWS))] + [last])
    show = [r['slot'] for r in ROWS if jukebox_patch.shown(S, r)]
    ok("the server's flags: %d songs and My Room" % len(show), flags(m, show) == len(show) and listed(m) == [(i, title(i)) for i in show] + [last])
    ok('one song in the middle', flags(m, [77]) == 1 and listed(m) == [(77, title(77)), last])
    ok('no song: the count is 0 (the window says so itself)', flags(m, []) == 0)
    ok("an older server's 32 flags: the rest is off", flags(m, range(SLOTS), 0x50) == 32 and [s for s, _ in listed(m)] == [*range(32), 26])
    ok('a flag for a slot past the end lists nothing', flags(m, [len(ROWS), SLOTS - 1]) == 2 and listed(m) == [last])
    m.played.clear()
    for i in range(len(ROWS)): assert m.run(0x82361B38, i) == 1
    ok('every song plays its own file', m.played == [r['file'] for r in ROWS])
    m.played.clear()
    ok('out of range: nothing plays', all(m.run(0x82361B38, i) == 0 for i in (len(ROWS), SLOTS - 1, SLOTS, 0x7FFFFFFF, 0xFFFFFFFF)) and not m.played)
    def room_starts(song):      # 82363460: the room gets ready (82363484) only when its own song (+0xC302) is in range
        m.put(ROOM + 0xC302, struct.pack('>h', song))
        return m.run(0x82363460, regs={30: ROOM + 0xC302, 27: 1, 26: 0}, stop=(0x82363484, 0x823636B4)) == 0x82363484
    ok("a room's own song may be any of them", room_starts(0) and room_starts(len(ROWS) - 1) and not room_starts(len(ROWS)) and not room_starts(-1))
    KEY = [int(x, 16) for x in S['scramble_key']] if on else [0, 0, 0]
    def key(version, kind):     # 825E3158: what the sound decoder takes the block scales apart with
        m.put(0x46000000, bytes(0x200)); m.run(0x825E3158, 0x46000000, version, kind, 0, 0x46000100, 0x46000102, 0x46000104)
        return [m.rd(0x46000100 + 2 * i, 2) for i in range(3)]
    ok('the decoder: a scrambled file gets %s, any other none' % ('the key' if on else 'no key (static)'), key(4, 8) == KEY and key(4, 0) == key(3, 0) == [0, 0, 0])
print('jukebox patch ok')
