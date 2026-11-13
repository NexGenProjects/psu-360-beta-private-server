"""Checks the run code off the game (dev tool, never shipped). usage: python -I tools/runtest.py
Runs the words run_patch.py generates the way Capstone, an independent disassembler, reads them: 64-bit registers and
32-bit addresses like Xenia, the game's own image underneath, and the two game functions it calls replaced by stubs."""
import json, os, re, struct, sys
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, 'tools'))
import run_patch
from capstone import Cs, CS_ARCH_PPC, CS_MODE_32, CS_MODE_BIG_ENDIAN

sheet = json.load(open(os.path.join(ROOT, 'sheets', 'run_speed.json')))
vals = {r['id']: r['value'] for r in sheet['rows']}
code = run_patch.asm(vals)
image = bytearray(open('C:/Users/12175/psu-work/xex/psu_demo.pe', 'rb').read())
AT, ST, HOOK = (int(vals[k], 16) for k in ('code_address', 'state_address', 'hook_call'))
SPEED, STAT = int(vals['speed_function'], 16), int(vals['stat_function'], 16)
assert image[HOOK - 0x82000000:HOOK - 0x82000000 + 4] == struct.pack('>I', 18 << 26 | (SPEED - HOOK) & 0x03FFFFFC | 1), 'hook is not the base speed call'
assert not any(image[AT - 0x82000000:AT - 0x82000000 + run_patch.SIZE]), 'the gap is not empty'
image[AT - 0x82000000:AT - 0x82000000 + len(code)] = code

md = Cs(CS_ARCH_PPC, CS_MODE_32 | CS_MODE_BIG_ENDIAN)
ram = {}
M64 = (1 << 64) - 1


def rd(a, n):
    a &= 0xFFFFFFFF
    if 0x82000000 <= a < 0x82000000 + len(image):
        return bytes(image[a - 0x82000000:a - 0x82000000 + n])
    return bytes(ram.get(a + i, 0) for i in range(n))


def wr(a, b):
    a &= 0xFFFFFFFF
    assert not 0x82000000 <= a < 0x82710000, 'write to read only memory %x' % a
    if a >= 0x82000000:
        image[a - 0x82000000:a - 0x82000000 + len(b)] = b
        return
    for i, v in enumerate(b):
        ram[a + i] = v


class CPU:
    def __init__(s):
        s.r, s.f, s.lr, s.ctr, s.cr6 = [0] * 32, [0.0] * 32, 0, 0, 0

    def sx(s, v):
        return v - (1 << 64) if v >> 63 else v

    def s32(s, v):
        v &= 0xFFFFFFFF
        return v - (1 << 32) if v >> 31 else v

    def set_cr(s, a, b):
        s.cr6 = 1 if a < b else 2 if a > b else 4


def num(t):
    t = t.strip()
    return int(t, 16) if t.lstrip('-').startswith('0x') else int(t)


def rn(t):
    return int(t.strip()[1:])


def mem(t):
    m = re.fullmatch(r'\s*(-?(?:0x)?[0-9a-f]+)\((r\d+)\)', t)
    return num(m.group(1)), rn(m.group(2))


def run(c, clock):
    """Runs from the top until the final blr of the run code."""
    pc = AT
    for _ in range(500):
        w = rd(pc, 4)
        ins = list(md.disasm(w, pc))[0]
        m, o = ins.mnemonic, ins.op_str.split(',')
        nxt = pc + 4
        if m in ('lis', 'li', 'addi'):
            if m == 'lis':
                v = num(o[1]) << 16
            elif m == 'li':
                v = num(o[1])
            else:
                v = c.r[rn(o[1])] + num(o[2])
            c.r[rn(o[0])] = v & M64
        elif m == 'mflr':
            c.r[rn(o[0])] = c.lr
        elif m == 'mtlr':
            c.lr = c.r[rn(o[0])]
        elif m in ('lwz', 'stw', 'stwu', 'lfs', 'stfs', 'lfd', 'std'):
            off, ra = mem(','.join(o[1:]))
            a = (c.r[ra] + off) & 0xFFFFFFFF
            t = rn(o[0])
            if m == 'lwz':
                c.r[t] = struct.unpack('>I', rd(a, 4))[0]
            elif m in ('stw', 'stwu'):
                wr(a, struct.pack('>I', c.r[t] & 0xFFFFFFFF))
                if m == 'stwu':
                    c.r[ra] = (c.r[ra] + off) & M64
            elif m == 'lfs':
                c.f[t] = struct.unpack('>f', rd(a, 4))[0]
            elif m == 'stfs':
                wr(a, struct.pack('>f', c.f[t]))
            elif m == 'lfd':
                c.f[t] = struct.unpack('>Q', rd(a, 8))[0]       # raw bits until fcfid
            else:
                wr(a, struct.pack('>Q', c.r[t]))
        elif m == 'mftb':
            c.r[rn(o[0])] = clock & M64
        elif m == 'slwi':                                       # Capstone's name for rlwinm with mask 0..31
            assert num(o[2]) == 0
            c.r[rn(o[0])] = c.r[rn(o[1])] & 0xFFFFFFFF
        elif m == 'clrlwi':
            c.r[rn(o[0])] = c.r[rn(o[1])] & (0xFFFFFFFF >> num(o[2]))
        elif m == 'subf':
            c.r[rn(o[0])] = (c.r[rn(o[2])] - c.r[rn(o[1])]) & M64
        elif m == 'add':
            c.r[rn(o[0])] = (c.r[rn(o[1])] + c.r[rn(o[2])]) & M64
        elif m == 'xor':
            c.r[rn(o[0])] = c.r[rn(o[1])] ^ c.r[rn(o[2])]
        elif m == 'mr':
            c.r[rn(o[0])] = c.r[rn(o[1])]
        elif m == 'extsh':
            v = c.r[rn(o[1])] & 0xFFFF
            c.r[rn(o[0])] = (v - 0x10000 if v >> 15 else v) & M64
        elif m == 'srawi':
            c.r[rn(o[0])] = (c.s32(c.r[rn(o[1])]) >> num(o[2])) & M64
        elif m == 'cmpw':
            c.set_cr(c.s32(c.r[rn(o[1])]), c.s32(c.r[rn(o[2])]))
        elif m == 'cmpwi':
            c.set_cr(c.s32(c.r[rn(o[1])]), num(o[2]))
        elif m == 'cmplw':
            c.set_cr(c.r[rn(o[1])] & 0xFFFFFFFF, c.r[rn(o[2])] & 0xFFFFFFFF)
        elif m == 'fcmpu':
            c.set_cr(c.f[rn(o[1])], c.f[rn(o[2])])
        elif m == 'fcfid':
            c.f[rn(o[0])] = float(c.sx(c.f[rn(o[1])]))
        elif m == 'frsp':
            c.f[rn(o[0])] = struct.unpack('>f', struct.pack('>f', c.f[rn(o[1])]))[0]
        elif m == 'fmuls':
            c.f[rn(o[0])] = struct.unpack('>f', struct.pack('>f', c.f[rn(o[1])] * c.f[rn(o[2])]))[0]
        elif m == 'fadds':
            c.f[rn(o[0])] = struct.unpack('>f', struct.pack('>f', c.f[rn(o[1])] + c.f[rn(o[2])]))[0]
        elif m == 'fmr':
            c.f[rn(o[0])] = c.f[rn(o[1])]
        elif m == 'bl':
            t = num(o[0])
            c.lr = nxt & M64
            arg = c.r[4]
            for v in (3, 4, 5, 6, 7, 8, 9, 10, 11, 12):
                c.r[v] = 0xDEADBEEFDEADBEEF                     # the callee leaves volatile registers as rubbish
            for v in range(14):
                c.f[v] = 1e30
            if t == SPEED:
                c.f[1] = c.base
            else:
                assert t == STAT, 'call to %x' % t
                assert arg == vals['speed_stat'], 'reads stat %d' % arg
                c.r[3] = c.sta
        elif m == 'b':
            nxt = num(o[0])
        elif m in ('bgt', 'blt', 'ble', 'bne'):
            bit = {'bgt': 2, 'blt': 1, 'ble': 2, 'bne': 4}[m]
            hit = bool(c.cr6 & bit)
            assert o[0].strip() == 'cr6'
            if hit != (m in ('ble', 'bne')):
                nxt = num(o[1])
        elif m == 'blr':
            return
        else:
            raise SystemExit('run code: no check written for %s %s' % (m, ins.op_str))
        pc = nxt
    raise SystemExit('run code never returned')


PLAYER, STACK = 0x70001000, 0x70100000
state_start = dict()


def frame(t, heading, stick, base=1.0, sta=10, vt=0x8201CA04):
    """One move order at time t seconds. Returns the multiplier the game gets."""
    c = CPU()
    c.base, c.sta = base, sta
    wr(PLAYER, struct.pack('>I', vt))
    c.r[1], c.r[31], c.r[27], c.lr = STACK, PLAYER, heading, 0x12345678
    c.f[31] = stick
    run(c, int(t * run_patch.TICKS) | 0x1200000000)         # the top half of the clock must not matter
    assert c.r[1] == STACK and c.lr == 0x12345678 and c.r[31] == PLAYER and c.r[27] == heading and c.f[31] == stick
    return c.f[1]


def hold(t0, secs, heading=0x4000, stick=1.0, **k):
    r = []
    n = int(secs * 60)
    for i in range(n):
        r.append(frame(t0 + i / 60, heading, stick, **k))
    return t0 + n / 60, r


def near(a, b, tol=0.002):
    assert abs(a - b) < tol, (a, b)


t, r = hold(10.0, 0.9)
assert all(x == 1.0 for x in r), 'before the hold time: normal speed'
t, r = hold(t, 1.2)
print('2.1 seconds in', round(r[-1], 4))
near(r[-1], 1.055, 0.002)
t, r = hold(t, 1.5)
assert all(b >= a for a, b in zip(r, r[1:]))
print('3.6 seconds in', round(r[-1], 4))
near(r[-1], 1.10)
t, r = hold(t, 0.1, stick=0.5)
near(r[-1], 1.0)
t, r = hold(t, 3.2)
near(r[-1], 1.10)
t += 0.5
t, r = hold(t, 0.5)
near(r[-1], 1.0)
print('a stop drops it')
t, r = hold(t, 3.2)
near(r[-1], 1.10)
t, r = hold(t, 0.1, heading=0xC000)
near(r[-1], 1.0)
print('a sharp turn drops it')
t, r = hold(t, 3.2, heading=0xC000)
near(r[-1], 1.10)
h = 0xFE00
for i in range(240):
    v = frame(t, h & 0xFFFF, 1.0)
    t += 1 / 60
    h += 0x100
near(v, 1.10)
print('a curve keeps it, through heading 0')
near(frame(t, h & 0xFFFF, 1.0, base=0.5), 0.55)
t += 1 / 60
for sta, want in ((9, 1.09), (25, 1.25), (0, 1.0), (500, 1.5)):
    near(frame(t, h & 0xFFFF, 1.0, sta=sta), want)
    t += 1 / 60
print('evasion 9, 25, 0 and 500 give 9%, 25%, 0 and the 50% limit')
before = rd(ST, 12)
near(frame(t, 0, 1.0, vt=0x8201C42C), 1.0)
assert rd(ST, 12) == before
print('other characters keep normal speed and leave the timers alone')
t = (1 << 32) / run_patch.TICKS - 1.5
t, r = hold(t, 3.6)
near(r[-1], 1.10)
print('the clock wrapping every 86 seconds is fine')
print('words', len(code) // 4, 'bytes', len(code), 'of', run_patch.SIZE)
print('ALL PASS')
