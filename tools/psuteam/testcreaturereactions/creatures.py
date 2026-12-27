"""What each creature of the game does when it is hit, read from its own files (added 2026-12-26). Used by the reaction tests and the wiki's table; nothing here is shipped.
The game's code: 82342FE8 (a hurt creature), 823410A0 (its DamageData: stage -> reaction -> direction -> moves), 82340F48 (its ActData record; +0x68 = 2: this move can't be broken off).
usage: python creatures.py out.json"""
import json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)).replace('\\', '/'); REPO = HERE.split('/tools/')[0]
sys.path.insert(0, REPO + '/tools'); import nbl
DATA = 'E:/Emulators/Xbox 360/Xenia PSU Private EMU/content/0000000000000000/534507E9/00080000/273E47091D5AA1211C9D63C11D5BC4FCC0DE7D7553/DATA/'
B = 0x82000000; IMG = bytearray(open('E:/psu-work/xex/psu_demo.pe', 'rb').read())
for f in ('own_types_patch', 'pspi_types_patch'):
    for r in json.load(open(REPO + '/sheets/%s.json' % f, encoding='utf-8'))['rows']:
        a = int(r['address'], 16) - B
        if r['type'] in ('bytes', 'be32'): v = bytes.fromhex(r['value'].replace('0x', '').replace(' ', '')); IMG[a:a + len(v)] = v
        elif r['type'] == 'string': v = r['value'].encode() + b'\0'; IMG[a:a + len(v)] = v
        else: raise SystemExit(r['type'])
u = lambda a: struct.unpack('>I', IMG[a - B:a - B + 4])[0]
half = lambda hi, lo: ((u(hi) & 0xFFFF) << 16) + (u(lo) & 0xFFFF) - (0x10000 if u(lo) & 0x8000 else 0)
s = lambda a: IMG[a - B:IMG.index(b'\0', a - B)].decode('latin1') if B < a < B + len(IMG) else None
DESC = half(0x82336E78, 0x82336E80)
_f = {}
def package(n):
    if n not in _f:
        p = nbl.part(open(DATA + n, 'rb').read()); _f[n] = {f['name']: p['body'][f['pos']:f['pos'] + f['size']] for f in p['files']}
    return _f[n]
def table(kind, off, names):
    d = u(DESC + 4 * kind)
    if not d: return None
    pk, li, ix = u(d + off), u(d + off + 4), u(d + off + 8)
    if pk > 0x7FFFFFFF or not li: return None
    return package(s(u(names + 4 * pk))).get(s(u(li + 4 * ix)))
class Ynr:
    """Pointers in the file count from its own start; word 2 is where the root lies (as every other .ynr of the game)."""
    def __init__(self, b): self.b = b; self.root = self.u(8)
    def u(self, a): return struct.unpack('>I', self.b[a:a + 4])[0]
    def i(self, a): return struct.unpack('>i', self.b[a:a + 4])[0]


NAMES = half(0x823391E8, 0x823391F0)
def mhash(name):
    """The game's motion name hash 821F7958 (worked out by the enemy team)."""
    h = 0xFFFFFFFF
    for c in name.rsplit('.', 1)[0].encode():
        h ^= c
        for _ in range(8):
            if h & 1: h ^= 0xDB710641
            h = (h >> 1) | (h & 0x80000000)
    return h ^ 0xFFFFFFFF
def acts(b):
    """{action: [(motion slot, stage +0x64, breakable +0x68, flags +0x70, words)]}"""
    r = Ynr(b); n = r.u(r.root + 4); at = r.root - 8 * n; base = r.u(r.root) - at; out = {}
    for c in range(n):
        q, m = r.u(at + 8 * c), r.i(at + 8 * c + 4); out[c] = []
        for i in range(m):
            w = struct.unpack('>34I', b[q - base + 0x88 * i:q - base + 0x88 * (i + 1)]); out[c].append((w[1], w[25], w[26], w[28], w))
    return out
def damages(b):
    """[stage] -> {reaction: [(from, to, [actions])]}, with 823410A0's own way back when a reaction has no entry."""
    r = Ynr(b); n = r.u(r.root + 4); at = r.root - 8 * n; base = r.u(r.root) - at; st = []
    def raw(s):
        q, m = r.u(at + 8 * s) - base, r.i(at + 8 * s + 4); o = []
        for i in range(m):
            k, p, c = r.i(q + 12 * i), r.u(q + 12 * i + 4), r.i(q + 12 * i + 8); l = []
            for j in range(c if p else 0):
                f, t, a, z = r.i(p - base + 16 * j), r.i(p - base + 16 * j + 4), r.u(p - base + 16 * j + 8), r.i(p - base + 16 * j + 12)
                l.append((f, t, [r.i(a - base + 4 * x) for x in range(z)]))
            o.append((k, l))
        return o
    rows = [raw(s) for s in range(n)]
    for s in range(n):
        d = dict(reversed(rows[s]))
        for k in range(7):
            if k not in d and k < len(rows[0]) : d[k] = rows[0][k][1]                          # 82341128: the first stage's entry by place
        st.append(d)
    return st
def motions(b): return [struct.unpack('>I', b[i:i + 4])[0] for i in range(0x10, struct.unpack('>I', b[8:12])[0] - 7, 24)]
_h = {}
def names_of(packs):
    for p in packs:
        if p not in _h: _h[p] = {mhash(n): n[:-4] for n in package(p) if n.endswith('.ynm')}
    o = {}
    for p in packs: o.update(_h[p])
    return o
def types():
    """type -> (its packages, its files): the beta's from the program, AOTI's and Infinity's from their own packages."""
    out = {}
    for k in range(94):
        d = u(DESC + 4 * k)
        if not d: continue
        a, n = u(d), u(d + 4); packs = [s(u(NAMES + 4 * u(a + 16 * i))) for i in range(n)]
        t = {f: table(k, o, NAMES) for f, o in (('MotTbl', 0x160), ('ActData', 0x184), ('DamageData', 0x190))}
        out[k] = ([p for p in packs if os.path.exists(DATA + p)], t)
    J = json.load(open(REPO + '/sheets/own_types_data.json', encoding='utf-8'))
    for t in J['types']:
        packs = []
        for p in t['packages']:
            n = J['packages'].get(str(p[0])) or (s(u(NAMES + 4 * p[0])) if p[0] < 220 else None)
            if n and os.path.exists(DATA + n): packs.append(n)
        out[t['type']] = (packs, tables_in(packs))
    J = json.load(open(REPO + '/sheets/pspi_types.json', encoding='utf-8')); files = {p['pspi']: p['file'] for p in J['packages']}
    for t in J['rows']:
        packs = [files[p] for p in list(t['share']) + [t['pspi']] if p in files and os.path.exists(DATA + files[p])]
        if packs: out[t['type']] = (packs, tables_in(packs))
    return out
def tables_in(packs):
    f = {}
    for p in packs:
        for n, b in package(p).items():
            for w in ('MotTbl', 'ActData', 'DamageData'):
                if (n.startswith(w) and n.endswith('.ynr')) or n == {'ActData': 'a.ynr', 'DamageData': 'd.ynr'}.get(w): f.setdefault(w, b)
    return f
def chain(T, k):
    """Every reaction of one type in words: {(stage, reaction): [(from, to, [[action, [(motion, stage)]]])]}, and its moves (a creature's own attacks) with the mark that they can't be broken off."""
    p, f = T[k]; m = motions(f['MotTbl']); N = names_of(p); A = acts(f['ActData']); D = damages(f['DamageData'])
    nm = lambda i: re.sub('^en_(xxx_)?', '', N.get(m[i], '%08X' % m[i])) if i < len(m) else ''
    seen = {(s, r): [(a, b, [(x, [(nm(q[0]), q[1]) for q in A.get(x, [])]) for x in l]) for a, b, l in v] for s, d in enumerate(D) for r, v in d.items()}
    return seen, {c: [(nm(q[0]), q[1], q[2]) for q in l] for c, l in A.items()}
import re
WORDS = {0: 'flinch', 1: 'stagger', 2: 'fall', 3: 'thrown', 4: 'launched', 5: 'dies', 6: 'dies in the air'}
if __name__ == '__main__':
    T = types(); o = {}
    for k in sorted(T):
        if not all(T[k][1].get(x) for x in ('MotTbl', 'ActData', 'DamageData')): print('no tables:', k, T[k][0], list(T[k][1])); continue
        try: c, a = chain(T, k)
        except Exception as x: print('unread', k, T[k][0], repr(x)); continue
        o[k] = {'packages': T[k][0], 'reactions': {'%d.%d' % q: v for q, v in c.items()}, 'moves': a}
    json.dump(o, open(sys.argv[1], 'w')); print(len(o), 'types')
