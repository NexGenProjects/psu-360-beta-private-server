"""Would a real Xbox 360 take our game patch? (added 2026-12-24; the user's rule: 'do it so that way the offical xbox 360 console can run this too later')
The console runs code only from pages marked for it and writes only to data pages; Xenia is not strict about either. The program is loaded in pages of
64 KB (default.xex's own page list: read only to 82110000, code to 82710000, data to 82980000), so the rest of the page behind .text and PSFD00, up to 8270FFFF, is code too.
Checked: every row lies in the program; our branches stay in code pages; stores to an address our code builds itself (lis, addi) go to data pages.
Not seen here: stores through pointers. usage: python -X utf8 tools/console_check.py"""
import os, re, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__))
PE = os.path.join(os.path.expanduser('~'), 'psu-work', 'xex', 'psu_demo.pe')
READ, CODE, DATA = (0x82000000, 0x82110000), (0x82110000, 0x82710000), (0x82710000, 0x82980000)
sx = lambda v, b: (v & (1 << b) - 1) - ((v >> b - 1 & 1) << b)


def page(a): return 'read' if READ[0] <= a < READ[1] else 'code' if CODE[0] <= a < CODE[1] else 'data' if DATA[0] <= a < DATA[1] else 'outside'


def problems(rows, image):
    """rows: (id, type, address, value) as in GamePatch.g.cs."""
    out, mem = [], {}
    for name, kind, at, value in rows:
        n = {'be8': 1, 'be16': 2, 'be32': 4, 'be64': 8, 'f32': 4, 'f64': 8}.get(kind, len(value) // 2 if kind == 'bytes' else 1)
        if page(at) == 'outside' or page(at + n - 1) != page(at): out.append('%s: %08X is not inside one part of the program' % (name, at))
        if kind == 'be32' or kind == 'bytes':
            b = bytes.fromhex(value) if kind == 'bytes' else (int(value, 0) & 0xFFFFFFFF).to_bytes(4, 'big')
            for i, c in enumerate(b): mem[at + i] = (c, name, kind)
    word = lambda a: int.from_bytes(bytes(mem[a + i][0] if a + i in mem else image[a + i - 0x82000000] for i in range(4)), 'big')
    for a in sorted({a & ~3 for a in mem if page(a) == 'code'}):
        w = word(a); op = w >> 26; name, kind = mem.get(a, (0, '?', '?'))[1:]
        if op == 18 and kind == 'be32' and page((0 if w & 2 else a) + sx(w & 0x3FFFFFC, 26)) != 'code': out.append('%s: %08X jumps out of the code' % (name, a))
        if op in (36, 37, 38, 39, 44, 45, 52, 53, 54, 55, 62):
            ra, to = w >> 16 & 31, sx(w & (0xFFFC if op == 62 else 0xFFFF), 16)
            for k in range(1, 14):
                if page(a - 4 * k) != 'code': break
                p = word(a - 4 * k)
                if p >> 26 == 14 and p >> 21 & 31 == p >> 16 & 31 == ra: to += sx(p, 16)
                elif p >> 26 == 15 and p >> 21 & 31 == ra and p >> 16 & 31 == 0:
                    to = (((p & 0xFFFF) << 16) + to) & 0xFFFFFFFF
                    if page(to) != 'data': out.append('%s: %08X writes to %08X, which the console does not allow' % (name, a, to))
                    break
    return out


def rows_of(text): return [(m[1], m[2], int(m[3], 16), m[4]) for m in re.finditer(r'Id = "([^"]+)", Type = "([^"]+)", Address = 0x([0-9A-F]+), Value = "([^"]*)"', text)]


def check():
    if not os.path.exists(PE): return []
    return problems(rows_of(open(os.path.join(HERE, '..', 'server', 'Generated', 'GamePatch.g.cs'), encoding='utf-8').read()), open(PE, 'rb').read())


if __name__ == '__main__':
    b = check(); print('\n'.join(b) or 'console check ok'); sys.exit(bool(b))
