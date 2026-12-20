"""Roll stamina (added 2026-12-19, request: 're-use the pp bar ... Rather a Rolling stamina bar. Every time you roll it uses that stamina bar. It scales
based on evp kinda like running'): built into the main patch by tools/roll_patch.py from sheets/roll.json's stamina_ rows; checked with capstone
(~/psu-work/roll/stamina: plan_stamina.md, stamina_disasm.txt).

Each roll costs `cost`. The roll check refuses a roll when stamina < cost and plays the game's own 'can't' sound
(825EA1E0(0x410A000B, 0x7F, 1), the one 8223F280 plays when an attack can't start). Stamina refills by itself, `refill_per_second`
x (1 + EVP x percent_per_point / 100, at most max_percent / 100), after `refill_delay` seconds without a roll. This is the same
EVP scaling as the run (run_patch.py: stat function 821700C8(player, 3) = EVP).
Only the local player's roll check (TPlayerPad 82241A40) touches stamina. Remote rolls arrive as 0102 (822365C8) and never get here.
The bar: a solid quad drawn the way the vital gauge draws its HP bar (822A8028), just under the local player's HP bar
(hook: 822A9FD8 bl 822A9420 in the draw manager 822A9968, which then calls the HP bar itself first).

Layout (the code from roll_patch's free space 8270C4C0 on; the data in .data):
  DATA  82974D00 0x80  state + tuning (below), in the spare end of .data
  UPD   8270C4C0       stam_update(r3 = player)   refill; the EVP factor is read when r3 != 0
  TRY   8270C600       stam_try(r3 = player) -> r3 1 = spent, 0 = not enough (sound played)
  DRAW  8270C6C0       draw hook: 822A9420, then the stamina bar when this slot is the local player's
"""
import struct

# DATA moved 2026-12-19 from 8270C440 (beside the code) to the spare end of the game's .data, after the run's (82974C00) and the mag's
# (82974C40..82974CBC) data: the game wrote the stamina there every frame, and writing into the page the emulator runs code from hung it
# (0.6.322); the run and the mag have always kept their changing numbers in .data. The code stays in the cave.
DATA, UPD, TRY, DRAW = 0x82974D00, 0x8270C4C0, 0x8270C600, 0x8270C6C0
END = 0x8270C840
TICKS = 50000000                    # Xenia's guest time base (mftb), per second (run_patch.py)
STAT_FN, EVP = 0x821700C8, 3        # run_speed.json stat_function, speed_stat
SOUND_FN, SOUND_NO = 0x825EA1E0, 0x410A000B
HP_BAR, BAR_FN = 0x822A9420, 0x822A8028
DRAW_HOOK = 0x822A9FD8              # bl 822A9420 inside 822A9968's 6-slot HP bar loop (r3 manager, r4 slot, r5 gauge type, f1/f2 ratios)

# DATA offsets
ST, INIT, LAST, LROLL, MULT = 0x00, 0x04, 0x08, 0x10, 0x18          # state (zero in the image: INIT 0 = fill on first use)
MAX, COST, RATE, DELAY, PER, CAP, ONE = 0x20, 0x24, 0x28, 0x2C, 0x30, 0x34, 0x38
FILL, BACK, DEPTH, ALPHA = 0x3C, 0x40, 0x44, 0x48                     # colours RGBA (alpha low byte), depth, 256.0
LAYOUT = 0x50                                                         # 3 gauge types x {dx, dy, w, h}

# ---- a tiny assembler: two passes for labels
class A:
    def __init__(s, base): s.base, s.w, s.L, s.fix = base, [], {}, []
    def at(s): return s.base + 4 * len(s.w)
    def lab(s, n): s.L[n] = s.at()
    def raw(s, x): s.w.append(x & 0xFFFFFFFF)
    def d(s, op, rt, ra, imm): s.raw(op << 26 | rt << 21 | ra << 16 | imm & 0xFFFF)
    def ds(s, op, rt, ra, imm, xo): s.raw(op << 26 | rt << 21 | ra << 16 | imm & 0xFFFC | xo)
    def x(s, rs, ra, rb, xo, rc=0): s.raw(31 << 26 | rs << 21 | ra << 16 | rb << 11 | xo << 1 | rc)
    def f(s, op, t, a, b, c, xo): s.raw(op << 26 | t << 21 | a << 16 | b << 11 | c << 6 | xo << 1)
    # integer
    def li(s, r, v): s.d(14, r, 0, v)
    def lis(s, r, v): s.d(15, r, 0, v)
    def addi(s, r, a, v): s.d(14, r, a, v)
    def ori(s, r, a, v): s.d(24, a, r, v)
    def lwz(s, r, o, a): s.d(32, r, a, o)
    def stw(s, r, o, a): s.d(36, r, a, o)
    def lbz(s, r, o, a): s.d(34, r, a, o)
    def ld(s, r, o, a): s.ds(58, r, a, o, 0)
    def std(s, r, o, a): s.ds(62, r, a, o, 0)
    def stwu(s, r, o, a): s.d(37, r, a, o)
    def mr(s, a, b): s.x(b, a, b, 444)
    def subf(s, t, a, b): s.x(t, a, b, 40)               # t = b - a
    def mullw(s, t, a, b): s.x(t, a, b, 235)
    def add(s, t, a, b): s.x(t, a, b, 266)
    def mulli(s, t, a, v): s.d(7, t, a, v)
    def extsb(s, a, r): s.x(r, a, 0, 954)
    def cmpw6(s, a, b): s.x(6 << 2, a, b, 0)
    def cmpld6(s, a, b): s.x(6 << 2 | 1, a, b, 32)
    def cmplwi6(s, a, v): s.d(10, 6 << 2, a, v)
    def cmplwi0(s, a, v): s.d(10, 0, a, v)
    def clrlwi(s, a, r, n, rc=0): s.raw(21 << 26 | r << 21 | a << 16 | n << 6 | 31 << 1 | rc)
    def rlwinm(s, a, r, sh, mb, me): s.raw(21 << 26 | r << 21 | a << 16 | sh << 11 | mb << 6 | me << 1)
    def mftb(s, r): s.raw(0x7C0C42E6 | r << 21)
    def mflr(s, r): s.raw(0x7C0802A6 | r << 21)
    def mtlr(s, r): s.raw(0x7C0803A6 | r << 21)
    def blr(s): s.raw(0x4E800020)
    def bl(s, t): s.raw(0x48000001 | (t - s.at()) & 0x03FFFFFC)
    def b(s, n): s.fix.append((len(s.w), n, None)); s.raw(0x48000000)
    def bc(s, bo, bi, n): s.fix.append((len(s.w), n, (bo, bi))); s.raw(0x40000000 | bo << 21 | bi << 16)
    def beq6(s, n): s.bc(12, 26, n)
    def bne6(s, n): s.bc(4, 26, n)
    def blt6(s, n): s.bc(12, 24, n)
    def bge6(s, n): s.bc(4, 24, n)
    def ble6(s, n): s.bc(4, 25, n)
    def beq0(s, n): s.bc(12, 2, n)
    # float
    def lfs(s, f, o, a): s.d(48, f, a, o)
    def stfs(s, f, o, a): s.d(52, f, a, o)
    def lfd(s, f, o, a): s.d(50, f, a, o)
    def stfd(s, f, o, a): s.d(54, f, a, o)
    def fadds(s, t, a, b): s.f(59, t, a, b, 0, 21)
    def fsubs(s, t, a, b): s.f(59, t, a, b, 0, 20)
    def fmuls(s, t, a, c): s.f(59, t, a, 0, c, 25)
    def fdivs(s, t, a, b): s.f(59, t, a, b, 0, 18)
    def fmadds(s, t, a, c, b): s.f(59, t, a, b, c, 29)  # t = a*c + b
    def fmr(s, t, b): s.f(63, t, 0, b, 0, 72)
    def fcfid(s, t, b): s.f(63, t, 0, b, 0, 846)
    def frsp(s, t, b): s.f(63, t, 0, b, 0, 12)
    def fctiwz(s, t, b): s.f(63, t, 0, b, 0, 15)
    def fcmpu6(s, a, b): s.raw(63 << 26 | 6 << 23 | a << 16 | b << 11)
    def stfiwx(s, f, a, b): s.x(f, a, b, 983)
    def data(s, r):                                       # r = DATA
        s.lis(r, (DATA + 0x8000) >> 16); s.addi(r, r, DATA)
    def done(s):
        for i, n, cond in s.fix:
            off = s.L[n] - (s.base + 4 * i)
            s.w[i] |= (off & 0x03FFFFFC) if cond is None else (off & 0xFFFC)
        return s.w


def stam_update():
    """stam_update(r3 = player or 0): a plain call (r3-r12 and f0-f13 not kept)."""
    a = A(UPD)
    a.mflr(12); a.stw(12, -8, 1); a.std(31, -0x10, 1); a.std(30, -0x18, 1); a.stwu(1, -0x80, 1)
    a.mr(31, 3); a.data(30)
    a.mftb(9)
    a.lwz(11, INIT, 30); a.cmplwi6(11, 0); a.bne6('ready')          # first use: full, the clock starts now
    a.li(11, 1); a.stw(11, INIT, 30); a.std(9, LAST, 30); a.std(9, LROLL, 30)
    a.lfs(0, MAX, 30); a.stfs(0, ST, 30); a.lfs(0, ONE, 30); a.stfs(0, MULT, 30)
    a.lab('ready')
    a.ld(8, LAST, 30); a.std(9, LAST, 30); a.subf(8, 8, 9)            # r8 = ticks since the last update
    a.std(8, 0x50, 1)
    a.cmplwi6(31, 0); a.beq6('noevp')                                 # the EVP factor, from the player when there is one
    a.std(9, 0x58, 1)
    a.mr(3, 31); a.li(4, EVP); a.bl(STAT_FN)
    a.clrlwi(3, 3, 16); a.std(3, 0x60, 1); a.lfd(0, 0x60, 1); a.fcfid(0, 0); a.frsp(0, 0)
    a.lfs(13, PER, 30); a.fmuls(0, 0, 13); a.lfs(13, CAP, 30); a.fcmpu6(0, 13); a.ble6('under'); a.fmr(0, 13)
    a.lab('under')
    a.lfs(13, ONE, 30); a.fadds(0, 0, 13); a.stfs(0, MULT, 30)
    a.ld(9, 0x58, 1)
    a.lab('noevp')
    a.ld(8, LROLL, 30); a.subf(8, 8, 9); a.lwz(7, DELAY, 30); a.cmpld6(8, 7); a.blt6('out')   # still in the delay after a roll
    a.lfd(0, 0x50, 1); a.fcfid(0, 0); a.frsp(0, 0)                     # ticks as a float
    a.lfs(13, RATE, 30); a.fmuls(0, 0, 13); a.lfs(13, MULT, 30); a.fmuls(0, 0, 13)
    a.lfs(13, ST, 30); a.fadds(0, 0, 13); a.lfs(13, MAX, 30); a.fcmpu6(0, 13); a.ble6('keep'); a.fmr(0, 13)
    a.lab('keep')
    a.stfs(0, ST, 30)
    a.lab('out')
    a.addi(1, 1, 0x80); a.lwz(12, -8, 1); a.mtlr(12); a.ld(30, -0x18, 1); a.ld(31, -0x10, 1); a.blr()
    return a.done()


def stam_try():
    a = A(TRY)
    a.mflr(12); a.stw(12, -8, 1); a.std(31, -0x10, 1); a.stwu(1, -0x70, 1)
    a.bl(UPD)                                                        # refill first (r3 = player)
    a.data(31)
    a.lfs(0, ST, 31); a.lfs(13, COST, 31); a.fcmpu6(0, 13); a.blt6('short')
    a.fsubs(0, 0, 13); a.stfs(0, ST, 31)
    a.mftb(9); a.std(9, LROLL, 31)
    a.li(3, 1); a.b('out')
    a.lab('short')
    a.lis(3, SOUND_NO >> 16); a.ori(3, 3, SOUND_NO & 0xFFFF); a.li(4, 0x7F); a.li(5, 1); a.bl(SOUND_FN)
    a.li(3, 0)
    a.lab('out')
    a.addi(1, 1, 0x70); a.lwz(12, -8, 1); a.mtlr(12); a.ld(31, -0x10, 1); a.blr()
    return a.done()


def draw():
    """Replaces bl 822A9420 at 822A9FD8 (r3 manager, r4 slot, r5 gauge type, f1/f2 HP ratios): draws the HP bar as before, then
    for the local player's slot (manager +0x2C) a background quad and the stamina quad below it, through 822A8028
    (f1 depth, r3 manager, r4 slot base = manager + 0x30 + slot x 0x68, r5 &{dx, dy}, r6 &{w, h}, r7 RGBA with the gauge's fade)."""
    a = A(DRAW)
    a.mflr(12); a.stw(12, -8, 1); a.std(31, -0x10, 1); a.std(30, -0x18, 1); a.std(29, -0x20, 1); a.std(28, -0x28, 1)
    a.stwu(1, -0x90, 1)
    a.mr(31, 3); a.mr(30, 4); a.mr(29, 5)
    a.bl(HP_BAR)                                                     # the HP bar, unchanged
    a.lbz(11, 0x2C, 31); a.extsb(11, 11); a.cmpw6(11, 30); a.bne6('out')   # only the local player's gauge
    a.cmplwi6(29, 3); a.bge6('out')
    a.li(3, 0); a.bl(UPD)                                            # keep refilling in menus too (no EVP read without a player)
    a.lis(11, 0x8271); a.lwz(11, -0x3790, 11); a.cmplwi6(11, 0); a.bne6('out')   # 8270C870 = 1 (PSPI roll patch): PSPI's picture bar draws instead (roll_ppbar.py)
    a.data(28)
    a.rlwinm(11, 29, 4, 0, 27); a.add(11, 11, 28)                     # r11 = DATA + type x 16
    a.lfs(0, LAYOUT + 0, 11); a.stfs(0, 0x50, 1); a.lfs(0, LAYOUT + 4, 11); a.stfs(0, 0x54, 1)
    a.lfs(0, LAYOUT + 8, 11); a.stfs(0, 0x58, 1); a.lfs(0, LAYOUT + 12, 11); a.stfs(0, 0x5C, 1)
    a.mulli(11, 30, 0x68); a.add(11, 11, 31); a.lfs(0, 0x80, 11)      # the gauge's fade (0..1), as 822A9420 uses it
    a.lfs(13, ALPHA, 28); a.fmuls(0, 0, 13); a.fctiwz(0, 0); a.addi(9, 1, 0x60); a.stfiwx(0, 0, 9)
    for colour, scale in ((BACK, False), (FILL, True)):
        if scale:                                                    # the fill's width: w x stamina / max
            a.lfs(0, ST, 28); a.lfs(13, MAX, 28); a.fdivs(0, 0, 13)
            a.rlwinm(11, 29, 4, 0, 27); a.add(11, 11, 28); a.lfs(13, LAYOUT + 8, 11); a.fmuls(0, 0, 13); a.stfs(0, 0x58, 1)
        a.lwz(9, 0x60, 1); a.lwz(10, colour, 28); a.clrlwi(8, 10, 24); a.rlwinm(10, 10, 0, 0, 23)
        a.mullw(8, 8, 9); a.rlwinm(8, 8, 24, 8, 31); a.add(7, 8, 10)  # alpha x fade >> 8
        a.mulli(4, 30, 0x68); a.add(4, 4, 31); a.addi(4, 4, 0x30)
        a.mr(3, 31); a.addi(5, 1, 0x50); a.addi(6, 1, 0x58); a.lfs(1, DEPTH, 28)
        a.bl(BAR_FN)
    a.lab('out')
    a.addi(1, 1, 0x90); a.lwz(12, -8, 1); a.mtlr(12)
    a.ld(28, -0x28, 1); a.ld(29, -0x20, 1); a.ld(30, -0x18, 1); a.ld(31, -0x10, 1); a.blr()
    return a.done()


def data(v):
    f = lambda x: struct.pack('>f', float(x))
    out = bytearray(0x80)                                            # state words stay 0 (INIT 0 = fill on first use)
    out[MAX:MAX + 4] = f(v['max']); out[COST:COST + 4] = f(v['cost'])
    out[RATE:RATE + 4] = f(v['refill_per_second'] / TICKS)
    out[DELAY:DELAY + 4] = struct.pack('>I', round(v['refill_delay'] * TICKS))
    out[PER:PER + 4] = f(v['percent_per_point'] / 100); out[CAP:CAP + 4] = f(v['max_percent'] / 100); out[ONE:ONE + 4] = f(1)
    out[FILL:FILL + 4] = struct.pack('>I', int(v['bar_colour'], 16)); out[BACK:BACK + 4] = struct.pack('>I', int(v['bar_back_colour'], 16))
    out[DEPTH:DEPTH + 4] = f(v['bar_depth']); out[ALPHA:ALPHA + 4] = f(256)
    for t, (dx, dy, w, h) in enumerate(v['bar_layout']):
        out[LAYOUT + 16 * t:LAYOUT + 16 * t + 16] = struct.pack('>4f', dx, dy, w, h)
    return bytes(out)


# The four words roll_patch.check() gets between "the roll action pressed this frame" and "r3 = player pad, r4 = 10":
#     0x7FE3FB78, lambda p, L: bl(p, TRY), 0x546B063F, lambda p, L: bc(p, L['no'], *BEQ),
# i.e. mr r3,r31; bl stam_try; clrlwi. r11,r3,24; beq no      (not enough stamina -> no roll, the 'can't' sound played)
CHECK_INSERT = ['mr r3,r31', 'bl 0x%08X' % TRY, 'clrlwi. r11,r3,24', 'beq no']


def rows(v):
    w = lambda ws: b''.join(struct.pack('>I', x) for x in ws).hex().upper()
    u, t, dr = stam_update(), stam_try(), draw()
    assert UPD + 4 * len(u) <= TRY and TRY + 4 * len(t) <= DRAW and DRAW + 4 * len(dr) <= END
    hook = 0x48000001 | (DRAW - DRAW_HOOK) & 0x03FFFFFC
    return [
        {'id': 'roll-stamina-data', 'type': 'bytes', 'address': '0x%08X' % DATA, 'value': data(v).hex().upper(), 'max_len': 0x80,
         'purpose': 'Roll stamina: state (stamina, clocks, EVP factor) and tuning from roll.json'},
        {'id': 'roll-stamina-update', 'type': 'bytes', 'address': '0x%08X' % UPD, 'value': w(u), 'max_len': len(u) * 4,
         'purpose': 'Roll stamina refill: refill_per_second x (1 + EVP x percent_per_point %, at most max_percent %) after refill_delay'},
        {'id': 'roll-stamina-try', 'type': 'bytes', 'address': '0x%08X' % TRY, 'value': w(t), 'max_len': len(t) * 4,
         'purpose': 'Roll stamina: a roll spends cost, or is refused with the game\'s own can\'t sound (825EA1E0 0x410A000B)'},
        {'id': 'roll-stamina-bar', 'type': 'bytes', 'address': '0x%08X' % DRAW, 'value': w(dr), 'max_len': len(dr) * 4,
         'purpose': 'Roll stamina bar: under the local player\'s HP bar, drawn like the HP bar (822A8028)'},
        {'id': 'roll-stamina-bar-hook', 'type': 'be32', 'address': '0x%08X' % DRAW_HOOK, 'value': '0x%08X' % hook, 'max_len': 4,
         'purpose': 'The vital gauge\'s HP bar call (822A9968: bl 822A9420) goes through the stamina bar, which draws the HP bar first'},
    ], u, t, dr


