"""Think scripts (Tutor.bin, TSB2) of the beta / AOTI ('>') and of Infinity ('<'): layout, disassembler, text (added 2026-12-25). Reads only.
   s = Script(unpacked bytes, '<' or '>'); s.funcs = [Func]; Func.code = [(word, op, args)]; s.text() ; s.check() -> list of complaints ([] = whole)
   python tools/pspi_scripts.py psp su_en_yuto | python tools/pspi_scripts.py beta su_en_...
Operand counts were read from both programs: beta 825A5C60 (jump table 820A8298), Infinity 8D34940 (table 8E82E90) and its
translator 8D38D20 (table 8E83278), which walks a script word for word: 8D38DB0 = one operand, 8D38DE8 = 46 with n words, 8D38E00 = 61, else none."""
import struct, sys, os, json
OPS = {0: 'end', 1: 'nop', 2: 'push', 3: 'pushf', 4: 'add', 5: 'sub', 6: 'mul', 7: 'div', 8: 'mod', 9: 'shl', 0xA: 'shr', 0xB: 'band', 0xC: 'bor', 0xD: 'bxor',
       0xE: 'inc', 0xF: 'dec', 0x10: 'neg', 0x11: 'abs', 0x12: 'eq', 0x13: 'ne', 0x14: 'ge', 0x15: 'gt', 0x16: 'le', 0x17: 'lt', 0x18: 'and', 0x19: 'or',
       0x1A: 'dup', 0x1B: 'drop', 0x1C: 'swap', 0x1D: 'over', 0x1E: 'rot', 0x1F: '2dup', 0x20: '2drop', 0x21: '2swap', 0x22: '3dup', 0x23: '3drop', 0x24: '3swap',
       0x25: 'pick', 0x26: 'nip', 0x27: 'tuck', 0x28: '-rot', 0x29: 'clear', 0x2A: 'toint', 0x2B: 'tofloat', 0x2C: 'jump', 0x2D: 'jz', 0x2E: 'jnz',
       0x3C: 'load', 0x3D: 'store', 0x46: 'text', 0x49: 'pushref', 0x4A: 'storetext', 0x4B: 'eqtext', 0x4C: 'func', 0x4D: 'builtin', 0x4E: 'print', 0x4F: 'println', 0x50: 'printhex',
       0x51: 'stack', 0x52: 'dump', 0x55: 'yield', 0x56: 'yield1', 0x60: 'byname', 0x61: 'call'}
ONE = {2, 3, 0x2C, 0x2D, 0x2E, 0x3C, 0x3D, 0x46, 0x49, 0x4A, 0x4C, 0x4D, 0x60, 0x61}   # 0x46 has n more words behind its n; 0x60 only in the file: the loader makes it 4C or 4D
JUMP = {0x2C, 0x2D, 0x2E}
UNKNOWN = set(range(0x62)) - set(OPS) | set(range(0x62, 0x100))
class Func:
    def __init__(s, name, at, words, rel): s.name, s.at, s.words, s.rel = name, at, words, rel; s.decode()
    def decode(s):
        s.code, s.bad, i, w = [], [], 0, s.words
        while i < len(w):
            o = w[i]
            if o not in OPS: s.bad.append((i, 'no operation %X' % o)); s.code.append((i, o, ())); i += 1; continue
            n = 0 if o not in ONE else 1 + (w[i + 1] if o == 0x46 and i + 1 < len(w) else 0)
            if i + n >= len(w) + (n == 0): s.bad.append((i, '%X: operand past the end' % o))
            s.code.append((i, o, tuple(w[i + 1:i + 1 + n]))); i += 1 + n
        at = {c[0] for c in s.code}; s.targets = {}
        for i, o, a in s.code:
            if o in JUMP and a:
                t = i + 2 + (a[0] - (1 << 32) if a[0] >> 31 else a[0])
                s.targets[i] = t
                if t not in at and t != len(w): s.bad.append((i, 'jump to %d, not an operation' % t))
        own = {i + 1 for i, o, a in s.code if o in (0x3C, 0x3D, 0x49, 0x4A, 0x4C, 0x4D, 0x60)}
        for k in s.rel:
            if k not in own: s.bad.append((k, 'a name at a word that takes none'))
        for k in own - set(s.rel): s.bad.append((k, 'no name'))
class Script:
    def __init__(s, d, e):
        s.d, s.e, s.funcs, s.vars = d, e, [], []; U = lambda o: struct.unpack_from(e + 'I', d, o)[0]
        if d[:4] != b'TSB2': raise ValueError('not TSB2')
        s.end = 0xC + U(4); s.nnames = U(8) // 32; S = lambda o: d[o:o + 32].split(b'\0')[0].decode('latin1')
        s.names = [S(s.end + 32 * i) for i in range(s.nnames)]; h = 0xC; s.rest = []
        while True:
            nx, size, kind = U(h), U(h + 0x24), d[h + 0x28]
            if kind == 0x4C:
                n = U(h + 0x2C); c = h + 0x30; r = {}
                for i in range(n): a, b = U(c + size + 8 * i), U(c + size + 8 * i + 4); r[b] = s.names[a]
                s.funcs.append(Func(S(h + 4), c, struct.unpack_from(e + '%dI' % (size // 4), d, c), r))
                if size % 4: s.rest.append((h, 'size %d' % size))
                e_ = c + size + 8 * n
            else: s.vars.append((S(h + 4), kind, U(h + 0x2C) if h + 0x30 <= s.end else None)); e_ = None
            lim = 0xC + nx if nx else s.end
            if e_ is not None and e_ != lim and any(d[e_:lim]): s.rest.append((h, 'record ends at %X, next at %X' % (e_, lim)))   # apply() leaves empty places behind the list
            if not nx: break
            h = 0xC + nx
    def check(s): return [('record', *r) for r in s.rest] + [(f.name, *b) for f in s.funcs for b in f.bad]
    def text(s):
        o = ['; %d functions, variables %s' % (len(s.funcs), [v[0] + ':%X' % v[1] for v in s.vars])]
        for f in s.funcs:
            o.append('\n%s:' % f.name); t = set(f.targets.values())
            for i, p, a in f.code:
                x = f.rel.get(i + 1)
                y = x if x is not None else '-> %d' % f.targets[i] if i in f.targets else '%g' % struct.unpack('f', struct.pack('I', a[0]))[0] if p == 3 else \
                    repr(struct.pack(s.e + '%dI' % len(a[1:]), *a[1:]).split(b'\0')[0]) if p == 0x46 else ' '.join('%d' % (v - (1 << 32) if v >> 31 else v) for v in a)
                o.append('%s%4d %-9s %s' % ('>' if i in t else ' ', i, OPS.get(p, '?%X' % p), y))
        return '\n'.join(o)
def turn(d):
    """Infinity's script bytes -> the beta's byte order (names and kind bytes stay), as tools/pspi_enemies.py does"""
    s = Script(d, '<'); keep, h = {0}, 0xC; U = lambda o: struct.unpack_from('<I', d, o)[0]
    while True:
        keep |= set(range(h + 4, h + 0x24, 4)) | {h + 0x28}
        if not U(h): break
        h = 0xC + U(h)
    keep |= set(range(s.end, min(len(d), s.end + U(8)), 4)); o = bytearray(d)
    for i in range(0, len(d) // 4 * 4, 4):
        if i not in keep: o[i:i + 4] = d[i:i + 4][::-1]
    return bytes(o)
def apply(d, e, rules, package=''):
    """sheets/pspi_scripts.json on script bytes -> (new bytes of the same length, [(function, word, what)]). Raises ValueError at a name the beta does not know and no rule covers."""
    s = Script(d, e); o = bytearray(d); done = []; n = package.replace('su_en_', ''); own = {f.name for f in s.funcs} | {v[0] for v in s.vars}
    P = lambda a, *w: struct.pack_into(e + '%dI' % len(w), o, a, *w); G = lambda a: struct.unpack_from(e + 'I', o, a)[0]
    for f in s.funcs:
        for i, p, a in f.code:
            x = f.rel.get(i + 1)
            if p == 0x60 and x not in own and x not in rules['known']:
                if x not in rules['names']: raise ValueError('%s calls %r, which the beta does not know' % (f.name, x))
                y = rules['names'][x]; P(f.at + 4 * i, *y.get('by_package', {}).get(n, y['words'])); done.append((f.name, i, x)); q = f.at - 4; c = G(q); t = f.at + 4 * len(f.words)
                k = next(k for k in range(c) if G(t + 8 * k + 4) == i + 1); P(t + 8 * k, G(t + 8 * c - 8), G(t + 8 * c - 4)); P(t + 8 * c - 8, 0, 0); P(q, c - 1)
            if p == 0x61:
                for r in rules['calls']:
                    if n in r['only'] and a[0] == r['call']: P(f.at + 4 * i, *r['words']); done.append((f.name, i, 'call %d' % a[0]))
    return bytes(o), done
def unpack(d, e):
    """The packed file (28 bytes {size, packed size, ...} and the packed script) -> script bytes"""
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import nbl
    u, p = struct.unpack_from(e + '2I', d, 0); return bytes(nbl.prs(d[28:28 + p], u))
def package(name, game):
    """[Script] of a package. game: 'psp', 'beta', 'aoti' or a path"""
    sys.path.insert(0, 'E:/psu-work/pspenemies/anim'); from nn import Pkg
    P = Pkg.psp(name) if game == 'psp' else Pkg.beta(name) if game == 'beta' else Pkg.aoti(name)
    e = '<' if game == 'psp' else '>'
    return {k: Script(unpack(f.d, e), e) for k, f in P.items() if k.endswith('Tutor.bin')}
if __name__ == '__main__':
    for k, s in package(sys.argv[2], sys.argv[1]).items(): print('==', k); print(s.text()); print(s.check())
