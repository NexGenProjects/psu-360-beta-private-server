"""Builds the run from sheets/run_speed.json: the code the game patch puts in the gap after .text. Used by gen.py.
The hook replaces the base speed call in the move order 8223B7D8, where r31 is the player, r27 the heading and f31
how far the stick is pushed. All three are saved registers, so they survive the calls below."""
import struct

TICKS = 50000000                # Xenia's guest time base (mftb), per second
SIZE = 0x1C0                    # bytes free at code_address
TABLE = {'vt': 0, 'hold': 4, 'full': 8, 'turn': 12, 'gap': 16, 'stick': 20, 'inv': 24, 'per': 28, 'max': 32, 'one': 36}


def build(code_at, state, vals, labels):
    w = []

    def at():
        return code_at + len(w) * 4

    def d(op, rt, ra, imm):
        w.append(op << 26 | rt << 21 | ra << 16 | imm & 0xFFFF)

    def x(rs, ra, rb, xo):
        w.append(31 << 26 | rs << 21 | ra << 16 | rb << 11 | xo << 1)

    def fp(op, frt, fra, frb, frc, xo):
        w.append(op << 26 | frt << 21 | fra << 16 | frb << 11 | frc << 6 | xo << 1)

    def lwz(r, off, ra): d(32, r, ra, off)
    def stw(r, off, ra): d(36, r, ra, off)
    def lfs(f, off, ra): d(48, f, ra, off)
    def stfs(f, off, ra): d(52, f, ra, off)
    def lfd(f, off, ra): d(50, f, ra, off)
    def li(r, v): d(14, r, 0, v)
    def mr(a, s): x(s, a, s, 444)
    def subf(t, a, b): x(t, a, b, 40)
    def add(t, a, b): x(t, a, b, 266)
    def cmpw(a, b): x(6 << 2, a, b, 0)
    def cmplw(a, b): x(6 << 2, a, b, 32)
    def clrlwi(a, s, n): w.append(21 << 26 | s << 21 | a << 16 | n << 6 | 31 << 1)
    def bl(t): w.append(18 << 26 | (t - at()) & 0x03FFFFFC | 1)
    def b(lb): w.append(18 << 26 | (labels.get(lb, at()) - at()) & 0x03FFFFFC)
    def bc(bo, bit, lb): w.append(16 << 26 | bo << 21 | 24 + bit << 16 | (labels.get(lb, at()) - at()) & 0xFFFC)
    def blt(lb): bc(12, 0, lb)
    def bgt(lb): bc(12, 1, lb)
    def ble(lb): bc(4, 1, lb)
    def bne(lb): bc(4, 2, lb)
    def fcmpu(a, c): w.append(63 << 26 | 6 << 23 | a << 16 | c << 11)
    def fmuls(t, a, c): fp(59, t, a, 0, c, 25)
    def fadds(t, a, c): fp(59, t, a, c, 0, 21)
    def fmr(t, c): fp(63, t, 0, c, 0, 72)

    def to_float(r):
        w.append(62 << 26 | r << 21 | 1 << 16 | 0x58)       # std r,0x58(r1)
        lfd(0, 0x58, 1)
        fp(63, 0, 0, 0, 0, 846)                             # fcfid f0,f0
        fp(63, 0, 0, 0, 0, 12)                              # frsp f0,f0

    def bases():
        table = labels.get('table', code_at)
        d(15, 10, 0, (table + 0x8000) >> 16)
        d(14, 10, 10, table)
        d(15, 11, 0, (state + 0x8000) >> 16)
        d(14, 11, 11, state)

    w.append(0x7D8802A6)                # mflr r12
    stw(12, -8, 1)
    d(37, 1, 1, -0x70)                  # stwu r1,-0x70(r1)
    bl(int(vals['speed_function'], 16))
    stfs(1, 0x50, 1)
    bases()
    lwz(9, 0, 31)
    lwz(8, TABLE['vt'], 10)
    cmplw(9, 8)
    bne('done')
    w.append(0x7D2C42E6)                # mftb r9
    clrlwi(9, 9, 0)
    lwz(8, 0, 11)
    stw(9, 0, 11)
    subf(8, 8, 9)                       # r8 = time since the last order
    clrlwi(8, 8, 0)
    lwz(7, 4, 11)
    stw(27, 4, 11)
    subf(7, 7, 27)                      # r7 = turn since the last order, made positive
    x(7, 7, 0, 922)                     # extsh r7,r7
    x(7, 6, 31, 824)                    # srawi r6,r7,31
    x(7, 7, 6, 316)                     # xor r7,r7,r6
    subf(7, 6, 7)
    lwz(6, TABLE['turn'], 10)
    cmpw(7, 6)
    bgt('stop')
    lwz(6, TABLE['gap'], 10)
    cmplw(8, 6)
    bgt('stop')
    lfs(0, TABLE['stick'], 10)
    fcmpu(31, 0)
    blt('stop')
    lwz(5, 8, 11)                       # r5 = time held, stopping at the top of the ramp
    add(5, 5, 8)
    clrlwi(5, 5, 0)
    lwz(6, TABLE['full'], 10)
    cmplw(5, 6)
    ble('keep')
    mr(5, 6)
    labels['keep'] = at()
    stw(5, 8, 11)
    lwz(6, TABLE['hold'], 10)
    subf(5, 6, 5)                       # r5 = time past the hold
    d(11, 6 << 2, 5, 0)                 # cmpwi cr6,r5,0
    ble('done')
    to_float(5)
    lfs(13, TABLE['inv'], 10)
    fmuls(0, 0, 13)
    stfs(0, 0x54, 1)                    # how far up the ramp, 0 to 1
    mr(3, 31)
    li(4, vals['speed_stat'])
    bl(int(vals['stat_function'], 16))
    clrlwi(3, 3, 16)
    to_float(3)
    bases()
    lfs(13, TABLE['per'], 10)
    fmuls(0, 0, 13)
    lfs(13, TABLE['max'], 10)
    fcmpu(0, 13)
    ble('under')
    fmr(0, 13)
    labels['under'] = at()
    lfs(13, 0x54, 1)
    fmuls(0, 0, 13)
    lfs(13, TABLE['one'], 10)
    fadds(0, 0, 13)
    stfs(0, 12, 11)                     # read by tools/peek.py
    lfs(13, 0x50, 1)
    fmuls(13, 13, 0)
    stfs(13, 0x50, 1)
    b('done')
    labels['stop'] = at()
    li(5, 0)
    stw(5, 8, 11)
    labels['done'] = at()
    lfs(1, 0x50, 1)
    d(14, 1, 1, 0x70)                   # addi r1,r1,0x70
    lwz(12, -8, 1)
    w.append(0x7D8803A6)                # mtlr r12
    w.append(0x4E800020)                # blr
    labels['table'] = at()
    return w


def asm(vals):
    """vals: the sheet's rows by id. Two passes: the first only finds the labels."""
    code_at, state = int(vals['code_address'], 16), int(vals['state_address'], 16)
    labels = {}
    build(code_at, state, vals, labels)
    w = build(code_at, state, vals, labels)
    hold = round(vals['hold_seconds'] * TICKS)
    ramp = round(vals['ramp_seconds'] * TICKS)
    out = b''.join(struct.pack('>I', i) for i in w) + struct.pack(
        '>5I5f', int(vals['pad_vtable'], 16), hold, hold + ramp, round(vals['turn_reset_degrees'] * 65536 / 360),
        round(vals['stop_gap_seconds'] * TICKS), vals['min_stick'], 1 / ramp, vals['percent_per_point'] / 100,
        vals['max_percent'] / 100, 1.0)
    if len(out) > SIZE:
        raise SystemExit('run_speed: the code is %d bytes, %d free' % (len(out), SIZE))
    return out


def rows(sheet):
    """The two game patch rows: the code, and the call that reaches it."""
    vals = {r['id']: r['value'] for r in sheet['rows']}
    at, hook = int(vals['code_address'], 16), int(vals['hook_call'], 16)
    code = asm(vals)
    return [{'id': 'run-code', 'type': 'bytes', 'address': vals['code_address'], 'value': code.hex().upper(), 'max_len': len(code),
             'purpose': 'The run, from run_speed.json: adds to the base speed while the player holds a direction'},
            {'id': 'run-hook', 'type': 'be32', 'address': vals['hook_call'],
             'value': '0x%08X' % (18 << 26 | (at - hook) & 0x03FFFFFC | 1), 'max_len': 4,
             'purpose': 'The move order asks the run code for its speed instead of the base speed function'}]
