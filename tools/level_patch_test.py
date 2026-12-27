"""Levels 1-300 through the game's own machine code (added 2026-12-26): the program with tools/level_patch.py's rows and the level file tools/aoti_levels.py
writes run in the small PowerPC interpreter (tools/psuteam/testtypewindow/ppc.py). No server, no game. usage: level_patch_test.py [psu_demo.pe]"""
import json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, 'psuteam', 'testtypewindow')]
import ppc, level_patch, aoti_levels, gen
PE = sys.argv[1] if len(sys.argv) > 1 else 'E:/psu-work/xex/psu_demo.pe'
IMG = open(PE, 'rb').read()
SHEET = dict(json.load(open(os.path.join(HERE, '..', 'sheets', 'levels.json'), encoding='utf-8')))
CLASSES = {(r['job'], r['class_level']): r for r in json.load(open(os.path.join(HERE, '..', 'sheets', 'class_levels.json'), encoding='utf-8'))['rows']}
ROW = {(r['race'], r['sex'], r['level']): r for r in SHEET['rows']}
SHOWN = [1, 2, 99, 100, 199, 200, 201, 254, 255, 256, 257, 299, 300]
SX = lambda v: ppc.sx(v, 32)
bad, checks = [], 0


def check(what, got, want):
    global checks
    checks += 1
    if got != want:
        bad.append('%s: %r, not %r' % (what, got, want))


class Stop(Exception):
    pass


class Cpu(ppc.Cpu):
    def step(s, i):      # what the shared interpreter lacks: divisions and traps
        op, x, D, A, B = i >> 26, i >> 1 & 1023, i >> 21 & 31, i >> 16 & 31, i >> 11 & 31
        if op == 31 and x & 511 == 491:
            a, b = SX(s.r[A]), SX(s.r[B]); q = abs(a) // abs(b); s.r[D] = (q if (a < 0) == (b < 0) else -q) & ppc.M64
        elif op == 31 and x & 511 == 459:
            s.r[D] = (s.r[A] & 0xFFFFFFFF) // (s.r[B] & 0xFFFFFFFF)
        elif op == 3:
            a, im = SX(s.r[A]), ppc.sx(i, 16)
            if D & 4 and a == im or D & 16 and a < im or D & 8 and a > im or D & 1 and (a & 0xFFFFFFFF) > (im & 0xFFFFFFFF) or D & 2 and (a & 0xFFFFFFFF) < (im & 0xFFFFFFFF):
                raise RuntimeError('trap at %X' % s.pc)
        elif not (op in (59, 63) and x != 0):      # sums with fractions only place things on the screen here
            return ppc.Cpu.step(s, i)
        s.pc += 4


def machine(patched=True, long_file=True):
    c = Cpu(IMG)
    if patched:
        for r in gen.patch_rows():      # the whole game patch, this one among it
            if r['id'].startswith('levels-'):
                b = bytes.fromhex(r['value']) if r['type'] == 'bytes' else struct.pack('>I', int(r['value'], 16))
                m, o = c.at(int(r['address'], 16)); m[o:o + len(b)] = b
    data, ptrs = aoti_levels.longer(*aoti_levels.hybrid()) if long_file else aoti_levels.hybrid()
    at = c.alloc(len(data), 0)
    m, o = c.at(at); m[o:o + len(data)] = data
    for p in list(ptrs):
        c.wr(at + p, aoti_levels.u32(data, p) + at, 4)
    root = at + aoti_levels.u32(data, 8)

    def copy(c):
        a, b, n = c.at(c.r[3]), c.at(c.r[4]), c.r[5] & 0xFFFFFF
        a[0][a[1]:a[1] + n] = b[0][b[1]:b[1] + n]
    c.stubs.update({0x82639F90: copy, 0x823DE4D8: lambda c: root, 0x821F29F8: lambda c: 0})
    return c


def block(c, race, sex, job, level, class_level):
    b = c.alloc(0x114, 0)
    for off, v, n in ((0x40, race, 1), (0x41, sex, 1), (0x42, job, 1), (0xA4, level, 2), (0xB0, ROW[race, sex, level]['exp'], 4), ((job + 0x35) * 4, class_level, 2)):
        c.wr(b + off, v, n)
    return b


def table(c):
    t = c.alloc(0x110)
    c.stubs[0x823AA058] = lambda c: 0
    c.call(0x823AA968, t)
    return t


def server(race, sex, job, level, cl):      # BagFile.NumbersOf
    r, k = ROW[race, sex, level], CLASSES[job, cl]
    return [r['hp'] * k['hp_rate'] * k['race_rates'][race] // 10000] + [v * a * k['race_rates'][race] // 10000 for v, a in zip(r['stats'], k['stat_rates'])]


def text_of(c, f, *args):      # the numbers a function hands the text maker (821BD018)
    got = []

    def text(c):
        got.append([c.r[n] & 0xFFFFFFFF for n in (6, 7, 8)]); raise Stop
    c.stubs[0x821BD018] = text
    keep = c.r[1]
    try:
        c.call(f, *args)
    except Stop:
        pass
    c.r[1] = keep
    return got[0] if got else None


c = machine()
# 1. HP and stats of a level, stored in the stat table; read back
for race in range(4):
    for sex in range(2):
        for job, cl in ((0, 1), (0, 30), (9, 30), (14, 30)):
            for lv in SHOWN if job else range(1, 301):
                t, out = table(c), c.alloc(0x18)
                check('823D5380 ok', c.call(0x823D5380, out, t, block(c, race, sex, job, lv, cl), 0, 1), 1)
                n = server(race, sex, job, lv, cl)
                where = 'race %d sex %d job %d level %d: ' % (race, sex, job, lv)
                check(where + 'whole level', c.rd(t + 0xE, 2), lv)
                check(where + 'byte', c.rd(t + 0xC, 1), min(lv, 200))
                check(where + 'HP and stats', [c.rd(t + 0x24, 4)] + [c.rd(t + 0x10 + 2 * i, 2) for i in range(8)], n)
                c.brk = 0x40020000 if c.brk > 0x40300000 else c.brk
    c = machine()
# 2. the XP of a level, and the level XP gives
for (race, sex) in ((0, 0), (1, 1), (2, 0), (3, 1)):
    for lv in range(1, 301):
        check('XP of level %d' % lv, c.call(0x823DE340, lv, race, sex) & 0xFFFFFFFF, ROW[race, sex, lv]['exp'])
check('XP after the last', c.call(0x823DE340, 301, 0, 0) & 0xFFFFFFFF, 1000000000)
check('XP far past the last', c.call(0x823DE340, 302, 0, 0) & 0xFFFFFFFF, 0xFFFFFFFF)
p, nx = c.alloc(0x70, 0), c.alloc(4, 0)
EXP = [ROW[0, 0, lv]['exp'] for lv in range(1, 301)]


def level_of(start, exp):
    c.wr(p, start, 2); c.wr(p + 0xC, exp, 4)
    ok = c.call(0x823DC7D8, p, nx, 0, 0)
    return ok, c.rd(p, 2), c.rd(nx, 4)


for lv in range(2, 301):
    check('one XP short of level %d' % lv, level_of(lv - 1, EXP[lv - 1] - 1), (1, lv - 1, EXP[lv - 1]))
    check('level %d reached' % lv, level_of(lv - 1, EXP[lv - 1]), (1, lv, EXP[lv] if lv < 300 else 1000000000))
for a, b in ((1, 300), (199, 201), (255, 257), (257, 300)):
    check('from %d to %d at once' % (a, b), level_of(a, EXP[b - 1])[:2], (1, b))
check('XP past the top', level_of(300, 999999999)[:2], (1, 300))
check('level 301 is refused', level_of(301, 5)[0], 0)
# 3. the server's limit
vt, me = c.alloc(0x200, 0), c.alloc(0x400, 0)
c.wr(me, vt, 4); c.wr(vt + 0xAC, 0x8200F000, 4)
for limit, want in ((100, 100), (200, 200), (201, 201), (256, 256), (300, 300), (301, 1)):
    c.stubs[0x8200F000] = lambda c, v=limit: (c.wr(c.r[4], v, 2), 1)[1]
    check('limit %d' % limit, c.call(0x823D55D0, me), want)
# 4. the level on the screen
for lv in SHOWN:
    t = table(c); c.call(0x823A9C20, t, lv)
    c.stubs[0x8216FFD8] = lambda c, t=t: t
    v = c.call(0x821704C0, 0x40000100)
    check('table level %d: the byte, as before' % lv, v & 0xFF, min(lv, 200))
    check('table level %d: the whole' % lv, v >> 8 & 0xFFFF, lv)
    c.stubs.update({0x8226BBB0: lambda c: 0x40000100, 0x821AAC48: lambda c: 0x40000200})
    check('LV over a player, %d' % lv, (text_of(c, 0x822B0B00, c.alloc(0x200, 0), 77) or [0, 0])[1], lv)
    # the player bar: own user, then a party member's row; drawn digit by digit
    user, bar, ui, party = c.alloc(0x900, 0), c.alloc(0xD0, 0), c.alloc(0x2D0, 0), c.alloc(0x700, 0)
    c.wr(user + 0x554, lv, 2); c.wr(bar + 0xC0, user, 4); c.wr(0x828F9F74, ui, 4); c.wr(0x828F8F00, party, 4)
    c.call(0x822A90D0, bar); check('player bar holds %d' % lv, c.rd(ui + 0x58, 4), lv)
    c.wr(bar + 0xC0, 0, 4); c.wr(bar + 0x88, 1, 1); c.wr(party + 0xC0 + 0x84, lv, 2); c.wr(party + 0xC0 + 0x88, 1, 1)
    c.call(0x822A90D0, bar); check('party member\'s bar holds %d' % lv, c.rd(ui + 0x68 + 0x58, 4), lv)
    drawn = []
    c.stubs[0x822A7EE8] = lambda c: drawn.append(c.rd(c.r[5], 4)) or 0
    c.call(0x822A80C8, ui, 0, 0, c.rd(ui + 0x58, 4), 0xFFFFFFFF)
    zero = c.rd(0x82023378 + 0xF0, 4)
    check('player bar draws %d' % lv, ''.join(str(d - zero) for d in reversed(drawn[1:])), str(lv))
    # the character list: each of the five places that fill a row, then the row itself
    for at, reg, frame, end in ((0x821630DC, 30, 0x60, 0x82160208), (0x8216DA78, 31, 0x60, 0x822D8358), (0x8216DB00, 31, 0x80, 0x822D8358), (0x8216EB94, 30, 0x60, 0x822D8358), (0x8216EC24, 30, 0x80, 0x822D8358)):
        who = c.alloc(0x5000, 0); c.wr(who + 0xA4, lv, 2); c.wr(who + 0x114, 1, 2)
        seen = []

        def row(c):
            seen.append(bytes(c.rd(c.r[5] + i, 1) for i in range(20))); raise Stop
        c.stubs[end] = row
        c.r[1] = 0x403E0000
        for i in range(0x100): c.wr(c.r[1] + i, 0, 1)
        c.wr(c.r[1] + frame, who, 4); c.r[reg] = who; c.lr = ppc.STOP
        try:
            c.run(at)
        except Stop:
            pass
        r = c.alloc(20); [c.wr(r + i, b, 1) for i, b in enumerate(seen[0])]
        check('character list %X, level %d' % (at, lv), (text_of(c, 0x822D7D40, c.alloc(0x240, 0), 0, r) or [0])[0], lv)
    # a computer partner: given a level; following the leader (his level + 2, at most the limit)
    b = block(c, 0, 0, 0, 1, 1)
    c.stubs[0x821BD5D8] = lambda c: (c.wr(c.r[4], 300, 2), 1)[1]
    c.call(0x8231A4C0, b, 0, lv); check('partner of level %d' % lv, (c.rd(b + 0xA4, 2), c.rd(b + 0xB0, 4)), (lv, EXP[lv - 1]))
    npc = c.alloc(0x40, 0); c.wr(npc + 0x18, 2, 2)
    c.stubs.update({0x823E6EC0: lambda c, n=npc: n, 0x82207AD0: lambda c: 0, 0x82207B78: lambda c: 1, 0x8222DC10: lambda c, u=user: u})
    c.call(0x8231A4C0, b, 5, 0); check('partner beside a leader of %d' % lv, c.rd(b + 0xA4, 2), min(300, lv + 2))
    out = c.alloc(0x40, 0); c.call(0x8231E4C8, out); check('average level for partners at %d' % lv, c.rd(out + 0x2C, 1), min(lv, 200))
    c.brk = 0x40040000 if c.brk > 0x40300000 else c.brk
    del c.stubs[0x822A7EE8]
# 5. nothing changes for creatures and for levels up to 200: the program with and without the rows
old = machine(False, False)
for lv in range(256):
    a, b = table(c), table(old)
    c.call(0x823A9C20, a, lv); old.call(0x823A9C20, b, lv)
    check('creature byte %d' % lv, c.rd(a + 0xC, 1), old.rd(b + 0xC, 1))
    c.brk, old.brk = 0x40040000, 0x40040000
for lv in range(1, 201):
    check('old and new XP of %d' % lv, c.call(0x823DE340, lv, 2, 1), old.call(0x823DE340, lv, 2, 1))
# 6. the table's way over the network: the byte swap leaves the level where the server put it
t = table(c); c.wr(t + 0xC, 200, 1); c.wr(t + 0xE, 300, 2)
c.call(0x82170A90, t); check('level after the byte swap', (c.rd(t + 0xC, 1), c.rd(t + 0xD, 1), c.rd(t + 0xE, 2)), (200, 0, 300))

print('%d checks, %d wrong' % (checks, len(bad)))
print('\n'.join(bad[:40]))
sys.exit(1 if bad else 0)
