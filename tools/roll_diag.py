"""Reads the roll check's diagnostics counters (roll.json diagnostics 1) from the running game, read only (added 2026-12-19).
usage: python -I tools/roll_diag.py     (while xenia_canary_netplay.exe runs the game)"""
import ctypes, ctypes.wintypes as wt, struct, subprocess, sys

GUEST_BASE = 0x100000000
DIAG = 0x82974D80
NAMES = ['calls (each frame the pad check runs)', 'state 1/8/9 (standing or moving)', 'TPlyPadInput there', 'free play (8224E508)',
         'B not held', 'roll button pressed (8224E678 action 0x2E)', 'roll sent (0102 kind 10)', 'roll button held (8224E6D8 action 0x2E)']

out = subprocess.run(['tasklist', '/FI', 'IMAGENAME eq xenia_canary_netplay.exe', '/FO', 'CSV', '/NH'], capture_output=True, text=True).stdout
pids = [int(l.split('","')[1]) for l in out.splitlines() if l.startswith('"xenia')]
if not pids:
    sys.exit('the game is not running')
k32 = ctypes.WinDLL('kernel32', use_last_error=True)
k32.OpenProcess.restype = wt.HANDLE
h = k32.OpenProcess(0x0010 | 0x0400, False, pids[0])          # VM_READ | QUERY_INFORMATION
buf = ctypes.create_string_buffer(0x24); got = ctypes.c_size_t()
if not k32.ReadProcessMemory(h, ctypes.c_void_p(GUEST_BASE + DIAG), buf, 0x24, ctypes.byref(got)):
    sys.exit('could not read the game memory (error %d)' % ctypes.get_last_error())
vals = struct.unpack('>8I', buf.raw[:0x20])
for n, v in zip(NAMES, vals):
    print('%10d  %s' % (v, n))
print('last state byte: %d' % buf.raw[0x20])

# the roll animation recorder (tools/roll_anim.py, added 2026-12-19): A once per roll start, B each roll frame
def rd(a, n):
    b = ctypes.create_string_buffer(n); g = ctypes.c_size_t()
    k32.ReadProcessMemory(h, ctypes.c_void_p(GUEST_BASE + a), b, n, ctypes.byref(g)); return b.raw
A = rd(0x82974DA8, 0x5C)
u = lambda b, o: struct.unpack_from('>I', b, o)[0]
f = lambda b, o: struct.unpack_from('>f', b, o)[0]
print('\nroll starts %d: slot %d, set asked %d, set used %d, player +0x17C %d, +0x140 %d, +8 %04X, controller %08X, swap would have happened %d, state %d, step %08X'
      % (u(A, 0), u(A, 4), struct.unpack_from('>i', A, 8)[0], struct.unpack_from('>i', A, 0xC)[0], u(A, 0x10), u(A, 0x14), u(A, 0x18) >> 16, u(A, 0x1C), u(A, 0x50), u(A, 0x54), u(A, 0x58)))
for L in range(3):
    o = 0x20 + 16 * L
    print('  layer %d at start: id %d, hash %08X, time %.2f, flags %08X' % (L, u(A, o), u(A, o + 4), f(A, o + 8), u(A, o + 12)))
Bk = rd(0x82974E40, 0x40)
print('roll frames seen %d, ended answer %d, +0x226 %d, +0x17C %d' % (u(Bk, 0), u(Bk, 4), u(Bk, 8), u(Bk, 0xC)))
for L in range(3):
    o = 0x10 + 16 * L
    print('  layer %d last frame: id %d, hash %08X, time %.2f, flags %08X' % (L, u(Bk, o), u(Bk, o + 4), f(Bk, o + 8), u(Bk, o + 12)))
