"""Phantasy Star Portable 2 Infinity's enemies as enemies of the 360 beta, with their own body, motions, attacks, targets, stats and effects (added 2026-12-25).

usage: python -I tools/pspi_enemies.py build <scratch folder>     makes <scratch>/build/DATA/*.nbl and the program rows (sheets/pspi_types_patch.json) from sheets/pspi_types.json
       python -I tools/pspi_enemies.py check | go | undo <folder> --data <the game's DATA folder>
<scratch>/pspi holds the PSP packages unpacked (each a folder with _index.json {file: [size, place in the package, pointer places]}), <scratch>/anim/tex their pictures as .png.

Numbers. The enemy file's row = 1000 + Infinity's own kind number (0-213): far from the beta's rows (0-84) and AOTI's (351-391). Inside the game a kind is a type of its own from 136 up
(the beta's are 0-93, AOTI's 95-135); which one is written down in the types file only, so it can change without touching a mission.

Where an enemy's description is. The beta keeps it in the program; there is no room there for 70 more. Infinity keeps it in a file beside the model (zStaticData*.unr), and so do we: PspTypes.ynr
in su_EnemyLVTableZN.nbl, which the game loads whenever enemies are to come. Two small pieces of code: one opens that package a second time, once, and keeps it; it writes the {address, value} pairs of the
file into the enemy tables. The other one turns a row of 1000 and more into the type the file names for it. Without the file the row gives the beta enemy that played the part before
(the last table of the code), so a fight can always be finished.

What is turned how (checked word by word on the files both games have, E:/psu-work/pspenemies/pilot): numbers from little- to big-endian; MotTbl's last word, TargetSelect's first word of the
second list and one word of Param are {byte, byte, 16 bits}; five places of Param are pairs of 16 bits; a think script's names and kind bytes stay; an effect's names get the 360's endings.
Sounds: the beta has none of Infinity's own; a cue is {event, voice}, so the same event with the voice of a beta creature."""
import collections, hashlib, json, os, re, shutil, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nbl                                                              # noqa: E402
SHEETS = os.path.join(HERE, '..', 'sheets')
LEVELS, TYPES_FILE, KEPT = 'su_EnemyLVTableZN.nbl', 'PspTypes.ynr', 'PSPI enemies backup'

# ---- the program's places. The moved enemy tables: enemies/out/limits/NUMBERS.md
T = dict(desc=0x82975A00, effect_a=0x82975C80, effect_b=0x82975F00, sound=0x82976180, byte_a=0x82976400, size=0x829764A0, byte_b=0x82976540, byte_c=0x829765E0, name=0x82976680,
         package=0x82977E40, effect=0x82978D40)
TYPES, PACKAGES, EFFECTS = (136, 160), (262, 320), (181, 224)           # free: 24 types, 58 packages, 43 effects
CODE, CODE_END = 0x8270B650, 0x8270B800                                 # tools/patch_memory.py says who has what
STAND = 0x82975320                                                      # by kind, the beta type that stands in
KEEP = 0x82975310                                                       # the kept file's root; 0 = not looked yet, 1 = it isn't there
ROW0, KINDS = 1000, 216
B = 0x82000000


def up(v, a): return (v + a - 1) & -a
def be(*v): return struct.pack('>%dI' % len(v), *[x & 0xFFFFFFFF for x in v])
def load(n): return json.load(open(os.path.join(SHEETS, n), encoding='utf-8'))
def sha(b): return hashlib.sha256(b).hexdigest()


def mhash(name):
    """The game's motion name hash (821F7958)."""
    h = 0xFFFFFFFF
    for c in name.rsplit('.', 1)[0].encode():
        h ^= c
        for _ in range(8):
            if h & 1: h ^= 0xDB710641
            h = (h >> 1) | (h & 0x80000000)
    return h ^ 0xFFFFFFFF


# ---------------------------------------------------------------- the PSP's files
class File:
    """d = the bytes with every pointer made a place in the file; ptrs = the pointers' places."""
    def __init__(self, d, pos, ptrs):
        b = bytearray(d)
        for p in ptrs: struct.pack_into('<I', b, p, (struct.unpack_from('<I', b, p)[0] - pos) & 0xFFFFFFFF)
        self.d, self.ptrs = bytes(b), sorted(ptrs)

    def u(self, o): return struct.unpack_from('<I', self.d, o)[0]
    def i(self, o): return struct.unpack_from('<i', self.d, o)[0]
    def f(self, o): return struct.unpack_from('<f', self.d, o)[0]
    def s(self, o): return self.d[o:self.d.index(0, o)].decode('latin1')
    def root(self): return self.u(8)


class Pack:
    def __init__(self, scratch, name):
        self.name, self.dir = name, os.path.join(scratch, 'pspi', name)
        self.tex = os.path.join(scratch, 'anim', 'tex', name)
        self.index = json.load(open(os.path.join(self.dir, '_index.json')))

    def file(self, n):
        return File(open(os.path.join(self.dir, n.replace('/', '_')), 'rb').read(), self.index[n][1], self.index[n][2])

    def one(self, start, end='.unr'):
        r = [n for n in self.index if n.startswith(start) and n.endswith(end)]
        if len(r) != 1: raise SystemExit('%s has %d files %s*%s' % (self.name, len(r), start, end))
        return r[0]


def turned(f, pairs=(), first=(), keep=()):
    """Every 32-bit number turned; pairs = places of two 16-bit numbers, first = of {byte, byte, 16 bits}, keep = as they are."""
    o = bytearray(f.d)
    for i in range(4, len(f.d) // 4 * 4, 4):
        a = f.d[i:i + 4]
        o[i:i + 4] = bytes((a[1], a[0], a[3], a[2])) if i in pairs else bytes((a[0], a[1], a[3], a[2])) if i in first else a if i in keep else a[::-1]
    return o


def ynr(o):
    """The chunk's name and its size, which is little-endian in both games."""
    if o[:4] != b'NUR\0': raise SystemExit('not a table')
    o[:4] = b'NYR\0'; o[4:8] = struct.pack('<I', len(o) - 8)
    return bytes(o)


def table(n, f):
    r = f.root()
    if n.startswith('MotTbl'):
        rows, count = f.u(r), f.u(r + 4)
        if rows not in range(0x10, r + 1) or rows + 24 * count > r: raise SystemExit(n + ': rows')
        return ynr(turned(f, first={rows + 24 * k + 20 for k in range(count)}, keep={r + 4}))      # the count is the first byte (82338290)
    if n.startswith('TargetSelect'): return ynr(turned(f, first={f.u(r + 8)}))
    if n.startswith('Param'):
        c, e = f.u(r + 8), f.u(r + 12)
        ends = sorted({f.u(p) for p in f.ptrs} | {r} | set(f.ptrs))
        after = lambda a: min(x for x in ends if x > a)
        a = f.u(r + 4); rows = (after(a) - a) // 0x48                      # 0x48 a row: the first of its words is a pair
        keep, first = set(), {f.u(r) + 0x5C}
        for p in f.ptrs:                                                # the names its second list points at
            t = f.u(p)
            if t < f.u(r): keep |= set(range(t & ~3, up(t + len(f.s(t)) + 1, 4), 4))
        g, m = f.u(c + 8), 0
        if g:
            m = (after(g) - g) // 0x14                                  # 0x14 a row: its third word is {byte, byte, 16 bits}
            first |= {g + 0x14 * k + 8 for k in range(m)}
        pairs = {a + 0x48 * k for k in range(rows)} | {c, e, f.u(e + 4)}
        return ynr(turned(f, pairs=pairs, first=first, keep=keep))
    if n.startswith(('ActData', 'AtkDat', 'DamageData')): return ynr(turned(f))
    raise SystemExit('a table this does not know: ' + n)


def sounds(f, cues, voice, said):
    """Se: the cue of the same event with the voice of a beta creature; rows of 20 bytes {cue, how loud, motion row, frame, -1}."""
    o = bytearray(ynr(turned(f)))
    lost = set()
    for i in range(0x10, f.root() - 19, 20):
        q = f.u(i); w = cues.get('%x' % q) or cues.get('%x' % (q & 0xFFFF0000 | voice))
        if not w: lost.add('%X' % q)
        struct.pack_into('>I', o, i, int(w, 16) if w else 0xFFFFFFFF)
    if lost: said.append('sounds without a counterpart, silent: ' + ', '.join(sorted(lost)))
    return bytes(o)


def script(d):
    """Tutor.bin: 28 bytes {size, packed size, 0, 1, 0, 0, 0} and the packed script. A script: {'TSB2', code end, name bytes, first record}; a record {next, name[0x20], size, kind byte, code};
    places count from 0xC."""
    size, packed = struct.unpack_from('<2I', d, 0)
    a = nbl.prs(d[28:28 + packed], size)
    U = lambda o: struct.unpack_from('<I', a, o)[0]
    if a[:4] != b'TSB2': raise SystemExit('not a think script')
    keep, h, end = {0}, 0xC, 0xC + U(4)
    while True:
        keep |= set(range(h + 4, h + 0x24, 4)); keep.add(h + 0x28)
        if not U(h) or 0xC + U(h) >= end: break
        if 0xC + U(h) <= h: raise SystemExit('a think script goes backwards')
        h = 0xC + U(h)
    keep |= set(range(end, min(len(a), end + U(8)), 4))
    o = bytearray(a)
    for i in range(0, len(a) // 4 * 4, 4):
        if i not in keep: o[i:i + 4] = a[i:i + 4][::-1]
    p = prs_pack(bytes(o))
    if nbl.prs(p, size) != bytes(o): raise SystemExit('a script does not read back')
    return be(size, len(p), 0, 0, 0, 0, 0) + p


def effect(d):
    """An effect (YPD0): two lists of names ({n, n places, length, names}: bones and pictures), the rest numbers."""
    U = lambda o: struct.unpack_from('<I', d, o)[0]
    if d[:4] != b'YPD0': raise SystemExit('not an effect')
    keep, o, n = {0}, bytearray(d), 0x10
    lo = hi = None
    for _ in range(2):
        t = n + 4 + 4 * U(n); s = t + 4
        if U(n) > 64 or s + U(t) > len(d): raise SystemExit('an effect with other names')
        keep |= set(range(s, s + U(t), 4)); lo = s if lo is None else lo; hi = n = s + U(t)
        o[s:hi] = re.sub(rb'\.u(vr|nv|nj|nm|nt|na)(?=\0)', lambda m: (b'.x' if m[1] == b'vr' else b'.y') + m[1], d[s:hi])
    for i in range(0, len(d) // 4 * 4, 4):
        if i not in keep: o[i:i + 4] = d[i:i + 4][::-1]
    return bytes(o)


def motion(f):
    """A motion (.unm) or bone names (.una): dlcimporter/Anim.cs' rules, 902 shared motions come out byte for byte as the beta's."""
    how, r, kind = {4: 'keep'}, f.root(), f.d[:4]
    if kind == b'NUNN':
        for k in range(f.i(r + 4)):
            a = f.i(f.i(r + 8) + 8 * k + 4)
            for w in range(a // 4, f.d.index(0, a) // 4 + 1): how[4 * w] = 'keep'
    elif kind in (b'NUMO', b'NSMO'):
        for k in range(f.i(r + 12)):
            s = f.i(r + 16) + 0x28 * k; t = f.i(s); n, size, keys = f.i(s + 28), f.i(s + 32), f.i(s + 36)
            for j in range(n):
                if t & 0x10:
                    for w in range(0, size, 4): how[(keys + j * size + w) // 4 * 4] = 'pair'
                elif t & 2: how[(keys + j * size) // 4 * 4] = 'pair'
    else: raise SystemExit('not a motion: %r' % kind)
    o = turned(f, pairs={k for k, v in how.items() if v == 'pair'}, keep={k for k, v in how.items() if v == 'keep'})
    o[:4] = b'NYNN' if kind == b'NUNN' else b'NYMO'
    return bytes(o)


# ---------------------------------------------------------------- a skinned model and its pictures
class Out:
    def __init__(self): self.b, self.ptrs = bytearray(), []
    def align(self, a=16): self.b += bytes(-len(self.b) % a)
    def u(self, *v): self.b += be(*v)
    def f(self, *v): self.b += struct.pack('>%df' % len(v), *v)
    def p(self, v): self.ptrs.append(len(self.b)); self.u(v)


FACTOR = {2: 0x302, 3: 0x303, 4: 0x304, 5: 0x305, 6: 0x302, 7: 0x303, 8: 0x304, 9: 0x305}
COMPARE = {0: 0x200, 1: 0x207, 2: 0x202, 3: 0x205, 4: 0x201, 5: 0x203, 6: 0x204, 7: 0x206}


def f24(v): return struct.unpack('<f', struct.pack('<I', (v & 0xFFFFFF) << 8))[0]


def material(s, at):
    """A PSP material: {head, flags, a flag a layer}, the chip's commands of each layer up to 0B, the pictures' numbers. No layer (head 1xxxx): commands only, no picture."""
    head, n = s.u(at), (s.u(at) >> 16 & 0xFF) // 2
    q, layers = at + 8 + 4 * max(n, 1), []
    for _ in range(max(n, 1)):
        c, stop = {}, min(len(s.d) - 4, q + 0x200)
        while q <= stop and s.u(q) >> 24 != 0x0B: c[s.u(q) >> 24] = s.u(q) & 0xFFFFFF; q += 4
        if n and q > stop: raise SystemExit('a material without an end')
        q += 4; layers.append(c)
    return head, layers, [s.i(q + 4 * j) for j in range(n)] or [-1]


def vertices(s, info):
    """[(place, weights, normal, colour, uv)], strips, bones, what there is"""
    vt, stride, ns, ps, data, pb, nb, count, scale = s.u(info + 4), s.d[info + 13], s.d[info + 14], s.i(info + 16), s.i(info + 20), s.i(info + 24), s.i(info + 28), s.i(info + 32), s.f(info + 0x2C)
    layers = (s.u(info) >> 16 & 0xF) + 1
    tf, cf, nf, pf, wf, wc = vt & 3, vt >> 2 & 7, vt >> 5 & 3, vt >> 7 & 3, vt >> 9 & 3, (vt >> 14 & 7) + 1
    if vt >> 11 & 3 or not pf: raise SystemExit('a vertex kind this does not read: %x' % vt)
    size = {1: 1, 2: 2, 3: 4}; o, at, big = 0, {}, 1
    for k, f, c in (('w', wf, wc), ('t', tf, 2), ('c', cf, 1), ('n', nf, 3), ('p', pf, 3)):
        if f:
            z = (4 if cf == 7 else 2) if k == 'c' else size[f]
            o = up(o, z); at[k] = (o, f, c, z); o += z * c; big = max(big, z)
    if up(o, big) != stride: raise SystemExit('a vertex kind of another size: %x' % vt)
    out = []
    for v in range(count):
        b, g = data + v * stride, {}
        for k, (a, f, c, z) in at.items():
            if k == 'c':
                x = s.u(b + a) if f == 7 else struct.unpack_from('<H', s.d, b + a)[0]
                w = {4: (5, 6, 5, 0), 5: (5, 5, 5, 1), 6: (4, 4, 4, 4), 7: (8, 8, 8, 8)}[f]; rgba = []
                for bits in w: rgba.append((x & (1 << bits) - 1) * 255 // ((1 << bits) - 1) if bits else 255); x >>= bits
                g[k] = rgba[3] << 24 | rgba[0] << 16 | rgba[1] << 8 | rgba[2]; continue
            raw = struct.unpack_from('<%d%s' % (c, {1: 'B' if k in 'wt' else 'b', 2: 'H' if k in 'wt' else 'h', 3: 'f'}[f]), s.d, b + a)
            div = 1 if f == 3 else (128. if f == 1 else 32768.) if k in 'wt' else 127. if f == 1 else 32767. if k == 'n' else 32768.
            g[k] = [x / div for x in raw]
        if pf != 3: g['p'] = [x * scale for x in g['p']]
        if wf: t = sum(g['w']); g['w'] = ([x / t for x in g['w']] + [0, 0, 0])[:3] if t else [1, 0, 0]
        if wf and wc > 4: raise SystemExit('a vertex with %d weights' % wc)
        out.append(g)
    strips, left = [], count
    for k in range(ns if ps > 0 else 0):
        c = s.i(ps + 4 * k)
        if not 0 < c <= left: break
        strips.append(c); left -= c
    if not strips or left: strips = [count]
    return out, strips, [s.i(pb + 4 * k) for k in range(nb)], bool(nf), bool(cf), bool(tf), bool(wf and nb)


def model(s, name, flags=0):
    """An enemy's body (.unj) -> .ynj as the beta's 94 enemies have it: numbered points once, float, the points behind the root."""
    if s.d[:4] != b'NUOB': raise SystemExit(name + ' is no model')
    r, o = s.root(), Out()
    nmat, nv, nnode, depth, nodes, npal, nsub, subs = s.i(r + 16), s.i(r + 24), s.i(r + 40), s.i(r + 44), s.i(r + 48), s.i(r + 52), s.i(r + 56), s.i(r + 60)
    if any(s.u(s.i(r + 20) + 8 * k) > 2 for k in range(nmat)): raise SystemExit(name + ': a material of another kind')
    mats = [material(s, s.i(s.i(r + 20) + 8 * k + 4)) for k in range(nmat)]
    o.b += bytes(0x20)
    at_nodes = len(o.b)
    for k in range(nnode):
        n = nodes + 0x90 * k
        o.u(s.u(n)); o.b += struct.pack('>4h', *struct.unpack_from('<4h', s.d, n + 4)); o.u(*struct.unpack_from('<33I', s.d, n + 12))
    info = []
    for head, layers, tex in mats:
        if len(layers) > 1: raise SystemExit(name + ': a material with two pictures')
        c = layers[0]; col = lambda v, w: [(v & 0xFF) / 255, (v >> 8 & 0xFF) / 255, (v >> 16 & 0xFF) / 255, w]
        o.align(); at_col = len(o.b)
        o.f(*col(c.get(0x56, 0xFFFFFF), c.get(0x58, 0xFF) / 255), *col(c.get(0x55, 0xFFFFFF), 1), *col(c.get(0x57, 0), 1), *col(c.get(0x54, 0), 0), f24(c.get(0x5B, 0x410000)), 0, 0, 0)
        df, test, a, bb = c.get(0xDF, 0x32), c.get(0xDB, 0xFF0006), c.get(0xDF, 0x32) & 0xF, c.get(0xDF, 0x32) >> 4 & 0xF
        fix = lambda f, v, own: own + f if f < 2 else FACTOR[f] if f < 10 else 1 if v & 0xFFFFFF == 0xFFFFFF else 0 if not v & 0xFFFFFF else None
        src, dst = fix(a, c.get(0xE0, 0), 0x306), fix(bb, c.get(0xE1, 0xFFFFFF), 0x300)
        if src is None or dst is None: raise SystemExit(name + ': a mix of colours this does not know')
        op = {0: 0x8006, 1: 0x800A, 2: 0x800B}[df >> 8 & 0xF]
        at_rs = len(o.b)
        z = {0: 0x200, 1: 0x207, 2: 0x202, 3: 0x205, 4: 0x204, 5: 0x206, 6: 0x201, 7: 0x203}[c.get(0xDE, 6)]         # the PSP's depth runs the other way
        if z == 0x201: z = 0x203                                        # "nearer" -> "nearer or the same", as every beta material
        o.u(c.get(0x21, 0) & 1, src, dst, 0, op, 0, c.get(0x22, 0) & 1, COMPARE[test & 7], test >> 8 & 0xFF, c.get(0x23, 1) & 1, z, 0 if c.get(0xE7, 0) & 1 else 1, 0, 0, 0, 0)
        at_tex = len(o.b)
        if tex[0] >= 0: o.u(0x40030101 if c.get(0xC7, 0) else 0x400C0101, tex[0], 0x80000000, 0, 0x3F800000, 0, 0x00040001, 0, 0, 0, 0, 0)
        info.append((0x11 if tex[0] >= 0 else 0, len(o.b)))
        o.u(0x20 | (head & 0xF) << 1 | flags, 0); o.p(at_col); o.p(at_rs)
        if tex[0] >= 0: o.p(at_tex)
        else: o.u(0)
        o.u(0, 0, 0)
    at_mats = len(o.b)
    for kind, at in info: o.u(kind); o.p(at)
    of = collections.defaultdict(set)
    for k in range(nsub):
        at = subs + 20 * k
        for j in range(s.i(at + 4)): q = s.i(at + 8) + 0x24 * j; of[s.i(q + 28)].add(s.i(q + 24))
    region, vinfo, pinfo, vdata = bytearray(), [], [], []
    for k in range(nv):
        pts, strips, bones, hn, hc, ht, hw = vertices(s, s.i(s.i(r + 28) + 8 * k + 4))
        sc = {tuple(f24(mats[m][1][0].get(q, 0x3F8000 if q < 0x4A else 0)) for q in (0x48, 0x49, 0x4A, 0x4B)) for m in of[k]} or {(1, 1, 0, 0)}
        if len(sc) > 1: raise SystemExit(name + ': a list drawn with two picture scales')
        us, vs, uo, vo = list(sc)[0]
        first, idx, keep = {}, [], []
        for g in pts:
            w = struct.pack('>3f', *g['p']) + (struct.pack('>3f', *g['w']) if hw else b'')
            if hn:
                l = sum(x * x for x in g['n']) ** .5 or 1; w += struct.pack('>3f', *[x / l for x in g['n']])
            if hc: w += be(g['c'])
            if ht: w += struct.pack('>2f', g['t'][0] * us + uo, g['t'][1] * vs + vo)
            if w not in first: first[w] = len(keep); keep.append(w)
            idx.append(first[w])
        o.align(); at_b = len(o.b); o.u(*bones); o.align()
        vinfo.append(len(o.b))
        o.u(0x10001 | (2 if hn else 0) | (8 if hc else 0) | (0x7000 if hw else 0), 2 | (8 if hw else 0) | (0x10 if hn else 0) | (0x40 if hc else 0) | (0x100 if ht else 0), len(keep[0]), len(keep))
        vdata.append((len(o.b), len(region))); o.p(0); o.u(len(bones) if hw else 0)
        if hw: o.p(at_b)
        else: o.u(0)
        o.u(0, 0, 0, 0, 0)
        region += b''.join(keep)
        at_l = len(o.b); o.b += struct.pack('>%dH' % len(strips), *strips); o.align(4)
        at_i = len(o.b); o.b += struct.pack('>%dH' % len(idx), *idx); o.align(4)
        pinfo.append(len(o.b)); o.u(0x4810, len(idx), len(strips)); o.p(at_l); o.p(at_i); o.u(0, 0, 0)      # eight words: the game keeps its index buffer in the sixth and sets a mark (0x10) in the seventh (825C66E4)
    o.align(); at_v = len(o.b)
    for at in vinfo: o.u(1); o.p(at)
    at_p = len(o.b)
    for at in pinfo: o.u(1); o.p(at)
    sets = []
    for k in range(nsub):
        at = subs + 20 * k
        o.align(); ms = len(o.b)
        for j in range(s.i(at + 4)): q = s.i(at + 8) + 0x24 * j; o.u(*struct.unpack_from('<8I', s.d, q)); o.u(s.u(q + 28), j)
        tx = len(o.b) if s.i(at + 12) else 0
        o.u(*[s.u(s.i(at + 16) + 4 * j) for j in range(s.i(at + 12))])
        sets.append((s.u(at), s.i(at + 4), ms, s.i(at + 12), tx))
    o.align(); at_s = len(o.b)
    for kind, n, ms, nt, tx in sets:
        o.u(kind, n); o.p(ms); o.u(nt)
        if tx: o.p(tx)
        else: o.u(0)
    while (len(o.b) + 0x44) % 0x20: o.b += b'\0'
    at_root = len(o.b)
    o.u(*struct.unpack_from('<4I', s.d, r))
    o.u(nmat); o.p(at_mats); o.u(nv); o.p(at_v); o.u(nv); o.p(at_p); o.u(nnode, depth); o.p(at_nodes); o.u(npal, nsub); o.p(at_s); o.u(s.u(r + 0x40))
    start = len(o.b)
    for at, off in vdata: struct.pack_into('>I', o.b, at, start + off)
    o.b += region; o.align()
    o.b[:4] = b'NYOB'; struct.pack_into('<I', o.b, 4, len(o.b) - 8); struct.pack_into('>I', o.b, 8, at_root)
    struct.pack_into('<I', o.b, 0x10, len(region)); struct.pack_into('>I', o.b, 0x14, start)
    return bytes(o.b), sorted(o.ptrs + [0x14])


def names_of(f): r = f.root(); return [f.s(f.u(f.u(r + 4) + 20 * k + 4)) for k in range(f.u(r))]


def texture_list(f):
    """.unt -> .ynt; the pictures' names end in .xvr"""
    r, o = f.root(), Out(); n, l = f.u(r), f.u(r + 4)
    o.b += bytes(16); at = len(o.b); o.b += bytes(20 * n); root = len(o.b); o.u(n); o.p(at)
    for k in range(n):
        e, a = l + 20 * k, at + 20 * k; here = len(o.b)
        o.b += re.sub(r'\.(uvr|gim)$', '.xvr', f.s(f.u(e + 4)), flags=re.I).encode() + b'\0'
        struct.pack_into('>2I2H2I', o.b, a, f.u(e), here, *struct.unpack_from('<2H', f.d, e + 8), f.u(e + 12), f.u(e + 16)); o.ptrs.append(a + 4)
    o.align(); o.b[:4] = b'NYTL'; struct.pack_into('<I', o.b, 4, len(o.b) - 8); struct.pack_into('>I', o.b, 8, root)
    return bytes(o.b), sorted(o.ptrs)


def picture(path):
    """A picture as the 360 keeps it: 32-bit colours in Z order behind 0x20 bytes, and the entry's 0x20 bytes (GBIX, PVRT)."""
    from PIL import Image
    im = Image.open(path).convert('RGBA'); w, h = im.size
    if w & w - 1 or h & h - 1: raise SystemExit('%s is %d x %d' % (path, w, h))
    px, side, o = im.load(), min(w, h), bytearray(w * h * 4)
    m = lambda v: sum((v >> i & 1) << 2 * i for i in range(11))
    mx, my = [m(i) for i in range(side)], [m(i) << 1 for i in range(side)]
    for y in range(h):
        for x in range(w):
            r, g, b, a = px[x, y]; k = 4 * (((x // side) + (y // side)) * side * side + mx[x % side] + my[y % side]); o[k:k + 4] = bytes((b, g, r, a))
    lg = lambda v: v.bit_length() - 1
    head = bytearray(0x20); head[0], head[2], head[0xC], head[0xD], head[0xE], head[0xF], head[0x14] = 1, 0x84, 0x2A, 6, lg(w) << 4 | 1, lg(h), 1; struct.pack_into('<I', head, 0x1C, len(o))
    return bytes(head) + bytes(o), b'GBIX' + struct.pack('<3I', 8, 0, 0) + b'PVRT' + struct.pack('<I2BH2H', len(o) + 0x28, 6, 0x70, 0, w, h)


# ---------------------------------------------------------------- packages
def prs_pack(src):
    """PRS as the game's reader takes it (the DLC Importer's PrsPack: 2-byte copies within 256, 3-256 within 0x1FFF)."""
    out, n, pos = bytearray(), len(src), 0
    at, bits, val = -1, 8, 0
    head = {}

    def bit(b):
        nonlocal at, bits
        if bits == 8: at = len(out); out.append(0); bits = 0
        if b: out[at] |= 1 << bits
        bits += 1

    def note(i):
        if i + 2 < n: head.setdefault(src[i:i + 3], []).append(i)
    while pos < n:
        best, off = 0, 0
        for c in reversed(head.get(src[pos:pos + 3], ())[-24:]):
            if pos - c >= 0x1FF0: break
            top = min(256, n - pos)
            k = 3
            while k + 16 <= top and src[c + k:c + k + 16] == src[pos + k:pos + k + 16]: k += 16
            while k < top and src[c + k] == src[pos + k]: k += 1
            if k > best:
                best, off = k, c - pos
                if k == top: break
        if best < 3 and pos + 1 < n:
            c = src.rfind(src[pos:pos + 2], max(0, pos - 256), pos + 1)
            best, off = (2, c - pos) if 0 <= c < pos else (0, 0)
        if 2 <= best <= 5 and off >= -256:
            bit(0); bit(0); bit((best - 2) >> 1); bit((best - 2) & 1); out.append(off + 0x100)
        elif best >= 3:
            bit(0); bit(1)
            e = off + 0x2000
            if best <= 9: out += bytes(((e & 0x1F) << 3 | best - 2, e >> 5))
            else: out += bytes(((e & 0x1F) << 3, e >> 5, best - 1))
        else:
            bit(1); out.append(src[pos]); best = 1
        for i in range(pos, pos + best): note(i)
        pos += best
    bit(0); bit(1); out += b'\0\0'
    return bytes(out)


IDENT = {'.ynj': b'YNJ\0', '.yna': b'YNA\0', '.ynt': b'YNT\0', '.ynm': b'YNM\0', '.ynr': b'YNR\0', '.ynv': b'YNV\0', '.bin': b'STD\0', '.dat': b'STD\0'}


def entry(name, b, ptrs):
    ident = IDENT[name[-4:]]
    sub = bytes(0x20) if ident == b'STD\0' else b'NYIF' + struct.pack('<I', 0x18) + be(1, 0x20, len(b), 0x20 + len(b), up(4 * len(ptrs) + 0x10, 0x10), 1)
    if len(name) > 31: raise SystemExit('a file name longer than the game keeps: ' + name)
    return ident, name, b, list(ptrs), sub


def pack(files, pictures, key):
    """An archive as the game's own: both parts PRS-packed, the first also encrypted; every entry's step 0x60 but the last one's 0, the name room as long as all names."""
    bf = nbl.Blew(key)

    def crypt(b):
        o = bytearray(b)
        for i in range(0, len(b) & ~7, 8): o[i:i + 8] = struct.pack('>II', *bf.enc(*struct.unpack('>II', b[i:i + 8])))
        return bytes(o)

    def part(items, first, tex):
        body, head, ptrs = bytearray(), bytearray(first + 0x60 * len(items)), []
        for i, (ident, name, b, at, sub) in enumerate(items):
            pos = up(len(body), 0x20); body += bytes(pos - len(body)) + b
            for x in at: struct.pack_into('>I', body, pos + x, struct.unpack_from('>I', body, pos + x)[0] + pos)
            mid = name.encode().ljust(0x20, b'\0') + be(pos, len(b), 4 * len(ptrs), 4 * len(at)); ptrs += [pos + x for x in at]
            head[first + 0x60 * i:first + 0x60 * (i + 1)] = ident + struct.pack('<I', 0x60 if tex or i + 1 < len(items) else 0) + bytes(8) + crypt(mid) + sub
        body += bytes(up(len(body), 0x20) - len(body))
        return head, bytes(body), ptrs
    names = [f[1] for f in files]
    if len(set(names)) != len(names): raise SystemExit('two files of one name')
    page = lambda x: bytes(x) + bytes(up(len(x), 0x800) - len(x))
    h, b, p = part(files, 0x30, False)
    c = prs_pack(b)
    if nbl.prs(c, len(b)) != b: raise SystemExit('a pack does not read back')
    h[:0x20] = b'NMLB' + bytes([2, 1]) + struct.pack('>H', up(sum(len(n) + 1 for n in names), 0x10)) + be(len(h), len(files), len(b), len(c), 4 * len(p), key)
    out = b''
    if pictures:
        th, tb, _ = part([(b'NNVR', n + '.xvr', d, [], sub) for n, (d, sub) in pictures], 0x20, True); tc = prs_pack(tb)
        th[:0x20] = b'TMLB' + bytes([2, 1, 0, 0]) + be(len(th), len(pictures), len(tb), len(tc), 0, 0)
        h[0x20:0x30] = be(len(th), len(tb), len(tc), len(pictures)); out = page(th) + page(tc)
    return page(h) + page(crypt(c)) + page(be(*p)) + out


def unpack(d):
    """[(ident, name, bytes with pointers as places in the file, places, sub)] of an archive without pictures, and its key"""
    a, r = nbl.part(d), []
    for f in a['files']:
        b = bytearray(a['body'][f['pos']:f['pos'] + f['size']]); at = [x - f['pos'] for x in a['ptrs'][f['ppos'] // 4:(f['ppos'] + f['psize']) // 4]]
        for x in at: struct.pack_into('>I', b, x, struct.unpack_from('>I', b, x)[0] - f['pos'])
        r.append((f['ident'], f['name'], bytes(b), at, f['sub']))
    return r, a['key']


def replace_in(d, new):
    """The archive d with other bytes for some of its files: new = {name: (bytes, places)}. Everything else, the pictures included, stays byte for byte (added 2026-12-25)."""
    files, key = unpack(d); n, _, _, c, p = struct.unpack_from('>5I', d, 8); page = lambda x: up(x, 0x800); tail = d[page(n) + page(c) + page(p):]
    if set(new) - {f[1] for f in files}: raise SystemExit('not in the archive: %s' % (set(new) - {f[1] for f in files}))
    b = bytearray(pack([entry(f[1], *new[f[1]]) if f[1] in new else f for f in files], [], key)); b[0x20:0x30] = d[0x20:0x30]
    return bytes(b) + tail


def new_name(n): return re.sub(r'\.u(n[a-z])$', r'.y\1', n)


# ---------------------------------------------------------------- the enemies
def lists():
    """sheets/pspi_types.json with the shared numbers: {PSP package: ours}, {effect: number}"""
    sh = load('pspi_types.json')
    return sh['rows'], {r['pspi']: r for r in sh['packages']}, {r['effect']: r for r in sh['effects']}


def static(own):
    f = own.file(own.one('zStaticData')); return f, f.root()


def convert(scratch, name, row, cues, voice, said):
    """One PSP package -> our archive's bytes. row = its line in the sheet (file name)."""
    p, files, pics = Pack(scratch, name), [], []
    for n in p.index:
        m = new_name(n)
        if n.startswith('zStaticData') or n.endswith('.rel'): continue
        if n.endswith('.bin'): files.append(entry(n, script(open(os.path.join(p.dir, n), 'rb').read()), [])); continue
        if n.endswith('.dat'): files.append(entry(n, effect(open(os.path.join(p.dir, n), 'rb').read()), [])); continue
        f = p.file(n)
        if n.startswith('Se') and n.endswith('.unr'): files.append(entry(m, sounds(f, cues, voice, said), f.ptrs))
        elif n.endswith('.unr'): files.append(entry(m, table(n, f), f.ptrs))
        elif n.endswith('.unj'): files.append(entry(m, *model(f, n)))
        elif n.endswith('.unt'): files.append(entry(m, *texture_list(f)))
        elif n.endswith(('.unm', '.una', '.unv')): files.append(entry(m, motion(f), f.ptrs))
        else: said.append('left out: ' + n)
    if os.path.isdir(p.tex): pics = [(t[:-4], picture(os.path.join(p.tex, t))) for t in sorted(os.listdir(p.tex)) if t.endswith('.png')]
    return files, pics


def adjust(files, scratch, row, said):
    """The act table's few numbers that make the feet slide (the user: "you may have to adjust the animations to make them work with psu"): E:/psu-work/pspenemies/anim, act_changes.json"""
    path = os.path.join(scratch, 'anim', 'enemies', row['pspi_name'], 'act_changes.json')
    if not row.get('adjust', True) or not os.path.isfile(path): return files
    c, out = json.load(open(path)), []
    for ident, name, b, at, sub in files:
        if name == new_name(c['file']):
            b = bytearray(b)
            for x in c['changes']:
                kind = '>i' if x['kind'] == 's32' else '>f'
                if abs(struct.unpack_from(kind, b, x['at'])[0] - x['old']) > .01: raise SystemExit('the act table is another one than was measured')
                struct.pack_into(kind, b, x['at'], x['new'])
            said.append('act table: %d numbers so the feet slide less' % len(c['changes'])); b = bytes(b)
        out.append((ident, name, b, at, sub))
    return out


class Data:
    """PspTypes.ynr: root {pairs, kind list, pair list}, a byte a kind (its type, 0 = not here), the pairs {address, value or place}, and what they point at."""
    def __init__(self): self.o, self.str, self.pairs = Out(), {}, []; self.o.b += bytes(0x10)
    def text(self, t, wide=False):
        if (t, wide) not in self.str:
            if wide: self.o.align(4)
            self.str[t, wide] = len(self.o.b); self.o.b += (t + '\0').encode('utf-16-be' if wide else 'ascii')
        return self.str[t, wide]
    def words(self, ws):
        """ws: numbers, or ('p', place)"""
        self.o.align(4); at = len(self.o.b)
        for w in ws: self.o.p(w[1]) if isinstance(w, tuple) else self.o.u(w)
        return at
    def texts(self, l): t = [('p', self.text(x)) for x in l]; return self.words(t)
    def set(self, at, w): self.pairs.append((at, w))
    def done(self, kinds):
        self.o.align(4); k = len(self.o.b); self.o.b += bytes(kinds); self.o.align(4); p = len(self.o.b)
        for at, w in self.pairs:
            self.o.u(at); self.o.p(w[1]) if isinstance(w, tuple) else self.o.u(w)
        r = len(self.o.b); self.o.u(len(self.pairs)); self.o.p(k); self.o.p(p); self.o.u(0); self.o.align()
        self.o.b[:16] = b'NYR\0' + struct.pack('<I', len(self.o.b) - 8) + be(r, 0)
        return bytes(self.o.b), sorted(self.o.ptrs)


def describe(data, scratch, r, packs, effects, beta, said):
    """An enemy's description: the PSP's own (zStaticData) as the beta's 0x1D0 bytes, its effect list as the beta's rows of 13 words."""
    own = Pack(scratch, r['pspi']); f, z = static(own)
    pspi = json.load(open(os.path.join(scratch, 'pspi_packages.json'))); fx = json.load(open(os.path.join(scratch, 'pspi_effects.json')))

    def number(q):
        if q in (0xFFFFFFFF,): return q
        n = pspi[q]
        if n[:-4] in packs: return packs[n[:-4]]['package']
        if n in beta['packages']: return beta['packages'].index(n)
        raise SystemExit('%s needs the package %s' % (r['pspi'], n))
    ptr = set(f.ptrs); d = [0] * (0x1D0 // 4); strings = {}

    def ref(v):
        """A name, or a list of names, with our endings."""
        if v in strings: return strings[v]
        if v in ptr:
            n, l = 0, []
            while v + 4 * n in ptr and v + 4 * n < z and (not l or v + 4 * n not in marks): l.append(new_name(f.s(f.u(v + 4 * n)))); n += 1
            strings[v] = ('p', data.texts(l))
        else: strings[v] = ('p', data.text(f.s(v)))
        return strings[v]
    marks = {f.u(o) for o in ptr}
    for q in range(8, 0x1D0, 4):
        o = z + q + (8 if q < 0x84 else 0x14)
        if o + 4 > len(f.d): continue
        d[q // 4] = ref(f.u(o)) if o in ptr else f.u(o)
    for q in [8, 0x1C] + [0x84 + 0x2C * i for i in range(5)] + [0x30 + 12 * i for i in range(7)] + [0x98 + 0x2C * i for i in range(5)] + [0x160, 0x16C, 0x178, 0x184, 0x190, 0x19C, 0x1A8, 0x1C0]:
        d[q // 4] = number(d[q // 4])
    if d[0x1CC // 4] != 0: raise SystemExit('a standing row that is not 0')
    # the packages: its own first, then the shared ones with the names of their motions
    load = [r['pspi']] + r['share']
    motions = {p: sorted(new_name(n) for n in Pack(scratch, p).index if n.endswith('.unm') and not n.startswith('eff')) for p in load}
    es = []
    for p in load:
        l = motions[p]; es += [packs[p]['package'], 0xFFFFFFFF, ('p', data.texts(l)) if l else 0, len(l)]
    d[0], d[1] = ('p', data.words(es)), len(load)
    at = data.words(d); t = r['type']
    data.set(T['desc'] + 4 * t, ('p', at))
    n, rows = f.u(z), []
    for i in range(n):
        q = f.u(z + 4) + 0x24 * i
        e, m1, m2, parent, flags = struct.unpack_from('<HbbHH', f.d, q); en, pk = fx[e]
        if en in effects: num = effects[en]['number']
        elif en in beta['effects']: num = beta['effects'].index(en)
        else: raise SystemExit('%s needs the effect %s' % (r['pspi'], en))
        rows += [num, m1, f.u(q + 8), m2, f.u(q + 12), 0xFFFFFFFF if parent == 0xFFFF else parent, ('p', data.text(f.s(f.u(q + 16)))) if q + 16 in ptr else 0] + [f.u(q + 20 + 4 * j) for j in range(4)] + [0, flags]
    if n: data.set(T['effect_a'] + 4 * t, ('p', data.words([n, ('p', data.words(rows))])))
    data.set(T['sound'] + 4 * t, r['sound_bank'])
    data.set(T['name'] + 4 * t, ('p', data.text(r['name'], True)))
    return motions


def code(fallback):
    """The two pieces of code and what they need, as {address: bytes} (big-endian PowerPC)."""
    o, lab, fix = [], {}, []
    a = lambda: CODE + 4 * len(o)
    hi, lo = lambda v: (v + 0x8000) >> 16 & 0xFFFF, lambda v: v & 0xFFFF
    w = lambda *v: o.extend(v)
    def L(n): lab[n] = a()
    def br(op, to, link=0): fix.append((len(o), op, to, link)); o.append(0)
    B_, BL = (lambda to: br('b', to)), (lambda to: br('b', to, 1))
    BC = lambda bo, bi, to: br((bo, bi), to)                            # 12 = taken when set, 4 = when not; cr0: 0 lt, 1 gt, 2 eq
    # 1. the level table is loaded (82338CEC, li r3,1 of 82338C20; its frame keeps r30 and r31): our file once, from a copy of the same package that stays
    L('load')
    w(0x3FC00000 | hi(KEEP), 0x817E0000 | lo(KEEP), 0x280B0000)          # lis r30; lwz r11,KEEP(r30); cmplwi r11,0
    BC(4, 2, 'out')
    w(0x39600001, 0x917E0000 | lo(KEEP), 0x386000C4)                     # li r11,1; stw r11; li r3,0xC4
    BL(0x825EBA48); w(0x28030000); BC(12, 2, 'out')                      # the package object
    w(0x3C800000 | hi(0x82034CDC), 0x38840000 | lo(0x82034CDC))          # "su_EnemyLVTableZN.nbl"
    BL(0x825EC730); w(0x7C7F1B79); BC(12, 2, 'out')                      # its constructor; mr. r31,r3
    w(0x38800000); BL(0x825EBC88); w(0x2C030000); BC(12, 0, 'drop')      # load it; cmpwi r3,0; blt
    w(0x7FE3FB78); fix.append((len(o), 'hi', 'name', 4)); o.append(0); fix.append((len(o), 'lo', 'name', 4)); o.append(0)
    w(0x38A00000, 0x38C00000); BL(0x825EC9D8); w(0x28030000); BC(12, 2, 'drop')      # its file by name -> its root
    w(0x907E0000 | lo(KEEP), 0x81230000, 0x81430008, 0x7D2903A6)         # stw r3,KEEP; lwz r9,0(r3); lwz r10,8(r3); mtctr r9
    L('pair'); w(0x816A0000, 0x810A0004, 0x910B0000, 0x394A0008); BC(16, 0, 'pair')      # lwz r11; lwz r8; stw r8,0(r11); addi r10,8; bdnz
    B_('out')
    L('drop'); w(0x7FE3FB78, 0x817F0000, 0x38800001, 0x816B0008, 0x7D6903A6, 0x4E800421)      # as 82338CA8: the object's own way out
    L('out'); w(0x38600001); B_(0x82338CF0)
    # 2. an enemy file's row -> its type (823D2DC0, extsh r11,r5): 1000 and more are ours
    L('row')
    w(0x7CAB0734, 0x2C0B0000 | ROW0); BC(4, 0, 'mine'); B_(0x823D2DC4)      # extsh r11,r5; cmpwi r11,1000; bge; b back
    L('mine')
    w(0x394B0000 | -ROW0 & 0xFFFF, 0x280A0000 | KINDS); BC(4, 0, 'none')      # r10 = the kind; not one of them: no enemy
    w(0x3D200000 | hi(KEEP), 0x81290000 | lo(KEEP), 0x28090001); BC(4, 1, 'stand')      # no file: ble
    w(0x81290004, 0x7C6950AE, 0x28030000, 0x4C820020)                    # lwz r9,4(r9); lbzx r3,r9,r10; cmplwi r3,0; bnelr
    L('stand'); fix.append((len(o), 'hi', 'table', 9)); o.append(0); fix.append((len(o), 'lo', 'table', 9)); o.append(0); w(0x7C6950AE, 0x4E800020)
    L('none'); w(0x3860FFFF, 0x4E800020)
    lab['name'] = a(); name = TYPES_FILE.encode() + b'\0'; name += bytes(-len(name) & 3)
    lab['table'] = STAND
    for i, op, to, x in fix:
        t = lab.get(to, to) if isinstance(to, str) else to
        if op == 'hi': o[i] = 0x3C000000 | x << 21 | hi(t)
        elif op == 'lo': o[i] = 0x38000000 | x << 21 | x << 16 | lo(t)
        elif op == 'b':
            q = t - (CODE + 4 * i); o[i] = 0x48000000 | q & 0x03FFFFFC | x
        else:
            q = t - (CODE + 4 * i)
            if not -0x8000 <= q < 0x8000:                               # too far for a branch with a condition: over a plain one
                raise SystemExit('a branch too far')
            o[i] = 0x40000000 | op[0] << 21 | op[1] << 16 | q & 0xFFFC
    b = be(*o) + name
    if CODE + len(b) > CODE_END: raise SystemExit('the code has no room')
    jump = lambda at, to: be(0x48000000 | to - at & 0x03FFFFFC)
    return {CODE: b, STAND: bytes(fallback), 0x82338CEC: jump(0x82338CEC, lab['load']), 0x823D2DC0: jump(0x823D2DC0, lab['row'])}, lab


def beta_lists():
    """The beta program's package and effect names, from its image (only build needs it)."""
    d = open(os.environ.get('PSU_PE', 'E:/psu-work/xex/psu_demo.pe'), 'rb').read()
    u = lambda a: struct.unpack_from('>I', d, a - B)[0]
    s = lambda a: d[a - B:d.index(0, a - B)].decode('latin1')
    return {'packages': [s(u(0x82726FE0 + 4 * i)) for i in range(220)], 'effects': [s(u(0x8273E3E8 + 8 * i)) if u(0x8273E3E8 + 8 * i) else None for i in range(164)], 'image': d}


def patch_rows(parts, image):
    """game_patch rows in the form of sheets/own_types_patch.json"""
    why = {CODE: "Infinity's enemies: keeps their types file (PspTypes.ynr) and turns an enemy file's row of 1000 and more into its type; then the file's name", STAND: "Infinity's enemies: by kind, the beta or AOTI type a game without the types file shows",
           0x82338CEC: 'the enemy level table is loaded: go by the code at %08X once (was li r3,1)' % CODE, 0x823D2DC0: 'an enemy row becomes a type: rows of 1000 and more in our own code (was extsh r11,r5)'}
    out = []
    for at, b in sorted(parts.items()):
        one = len(b) == 4
        out.append({'id': 'pspi-enemies-%X' % at, 'type': 'be32' if one else 'bytes', 'address': '0x%08X' % at, 'value': ('0x' if one else '') + b.hex().upper(), 'max_len': len(b),
                    'original': image[at - B:at - B + len(b)].hex().upper(), 'purpose': why[at], 'source': 'tools/pspi_enemies.py, psu_demo.pe'})
    return out


def write_json(path, d): open(path, 'w', encoding='utf-8', newline='\n').write(json.dumps(d, indent=1, ensure_ascii=False) + '\n')


def build(scratch, beta_data):
    sheet = load('pspi_types.json'); rows, packs, effects = lists(); said = []; beta = beta_lists()
    cues = load('pspi_sounds.json')['cues']; out = os.path.join(scratch, 'build', 'DATA'); shutil.rmtree(out, ignore_errors=True); os.makedirs(out)
    if len({r['type'] for r in rows}) != len(rows) or any(r['type'] not in range(*TYPES) for r in rows): raise SystemExit('types')
    if len({r['package'] for r in packs.values()}) != len(packs) or any(r['package'] not in range(*PACKAGES) for r in packs.values()): raise SystemExit('packages')
    if len({r['number'] for r in effects.values()}) != len(effects) or any(r['number'] not in range(*EFFECTS) for r in effects.values()): raise SystemExit('effects')
    data, kinds, owner = Data(), bytearray(KINDS), {r['pspi']: r for r in rows}
    for r in rows:
        kinds[r['kind']] = r['type']; describe(data, scratch, r, packs, effects, beta, said)
        if ROW0 + r['kind'] != r['row']: raise SystemExit(r['enemy'] + ': row')
    base = TYPES[0]                                                     # the byte tables go in whole words: every type from 136 is ours
    for name in ('byte_a', 'size', 'byte_b', 'byte_c'):
        v = bytearray(TYPES[1] - base)
        for r in rows: v[r['type'] - base] = r[name]
        for i in range(0, up(max(r['type'] for r in rows) - base + 1, 4), 4): data.set(T[name] + base + i, struct.unpack_from('>I', v, i)[0])
    for n, r in packs.items(): data.set(T['package'] + 4 * r['package'], ('p', data.text(r['file'])))
    for n, r in effects.items():
        data.set(T['effect'] + 8 * r['number'], ('p', data.text(n))); data.set(T['effect'] + 8 * r['number'] + 4, packs[r['package']]['package'] if r['package'] else 0xFFFFFFFF)
    types = data.done(kinds)
    for n, r in packs.items():
        o = owner.get(n); files, pics = convert(scratch, n, r, cues, int(o['voice'], 16) if o else 0, said)
        if o: files = adjust(files, scratch, o, said)
        key = int.from_bytes(hashlib.md5(r['file'].encode()).digest()[:4], 'big') | 1
        b = pack(files, pics, key); open(os.path.join(out, r['file']), 'wb').write(b)
        said.append('%s: %d files, %d pictures, %d bytes' % (r['file'], len(files), len(pics), len(b)))
    raw = open(os.path.join(beta_data, LEVELS), 'rb').read(); b = with_types(raw, types)
    open(os.path.join(scratch, 'build', TYPES_FILE), 'wb').write(types[0]); write_json(os.path.join(scratch, 'build', 'types.json'), {'ptrs': types[1]})
    parts, lab = code(bytes(sheet['stand_in_types'])); prs = patch_rows(parts, beta['image'])
    for r in prs:
        if int(r['address'], 16) in (CODE, STAND) and any(bytes.fromhex(r['original'])): raise SystemExit('the code space is not free')
    write_json(os.path.join(SHEETS, 'pspi_types_patch.json'), {'sheet': 'pspi_types_patch', 'about': "The program rows of Portable 2 Infinity's enemies (added 2026-12-25), made by tools/pspi_enemies.py build. Only while pspi_types.json is on; they need own_types_patch.json's rows.", 'rows': prs})
    write_json(os.path.join(scratch, 'build', 'files.json'), {'new': {r['file']: sha(open(os.path.join(out, r['file']), 'rb').read()) for r in packs.values()}, 'types': sha(types[0])})
    said.append('%s: %d bytes, %d pairs; %s: %d -> %d bytes; code %X-%X' % (TYPES_FILE, len(types[0]), len(data.pairs), LEVELS, len(raw), len(b), CODE, CODE + len(parts[CODE]) - 1))
    print('\n'.join(said)); return types, lab


def with_types(raw, types):
    """The level table's archive with our file behind its own (an older one of ours is replaced); types None = without it."""
    files, key = unpack(raw); files = [f for f in files if f[1] != TYPES_FILE]
    if types: files.append(entry(TYPES_FILE, *types))
    return pack(files, [], key)


# ---------------------------------------------------------------- the player's game
def install(what, scratch, data):
    done = json.load(open(os.path.join(scratch, 'build', 'files.json'))); src = os.path.join(scratch, 'build', 'DATA'); keep = os.path.join(data, KEPT); state = os.path.join(keep, 'made.json')
    types = (open(os.path.join(scratch, 'build', TYPES_FILE), 'rb').read(), json.load(open(os.path.join(scratch, 'build', 'types.json')))['ptrs'])
    level = os.path.join(data, LEVELS); raw = open(level, 'rb').read(); have = {f[1]: f for f in unpack(raw)[0]}
    now = have.get(TYPES_FILE); right = now is not None and (now[2], now[3]) == types
    print('%s: %s' % (LEVELS, 'has our types file, the same' if right else 'has an older types file of ours' if now else 'without our types file'))
    todo = []
    for n, h in done['new'].items():
        p = os.path.join(data, n); s = sha(open(p, 'rb').read()) if os.path.isfile(p) else None
        print('%s: %s' % (n, 'there, the same' if s == h else 'another one is there' if s else 'not there')); todo += [n] if s != h else []
    import pack_check
    for n in done['new']:
        q = pack_check.problems(open(os.path.join(src, n), 'rb').read())
        if q: raise SystemExit('%s: %s' % (n, q))
    if what == 'check': print('go would copy %d files and %s' % (len(todo), 'leave the level table alone' if right else 'add the types file to the level table')); return
    if what == 'go':
        os.makedirs(keep, exist_ok=True); st = json.load(open(state)) if os.path.isfile(state) else {'new': [], 'level': None}
        if not right:
            if now is None: shutil.copy2(level, os.path.join(keep, LEVELS)); st['level'] = sha(raw)
            b = with_types(raw, types)
            if pack_check.problems(b): raise SystemExit('the level table came out wrong')
        for n in done['new']:
            if n in todo:
                shutil.copy2(os.path.join(src, n), os.path.join(data, n))
                if sha(open(os.path.join(data, n), 'rb').read()) != done['new'][n]: raise SystemExit(n + ' did not arrive whole')
        st['new'] = sorted(set(st['new']) | set(done['new'])); write_json(state, st)
        if not right: open(level, 'wb').write(b)                         # last: the enemies are named only when their files are there
        st['after'] = sha(open(level, 'rb').read()); write_json(state, st); print('done'); return
    if not os.path.isfile(state): raise SystemExit('nothing of ours is noted there')
    st = json.load(open(state)); kept = os.path.join(keep, LEVELS)
    if now is not None:
        if sha(raw) == st.get('after') and os.path.isfile(kept) and sha(open(kept, 'rb').read()) == st['level']: shutil.copy2(kept, level); print('the level table is the old one again, byte for byte')
        else: open(level, 'wb').write(with_types(raw, None)); print('the level table was changed since: only our file is out')
    for n in st['new']:
        if os.path.isfile(os.path.join(data, n)): os.remove(os.path.join(data, n)); print('out: ' + n)
    shutil.rmtree(keep); print('undone')


def main():
    a = sys.argv[1:]; data = a[a.index('--data') + 1] if '--data' in a else None
    if len(a) < 2 or a[0] not in ('build', 'check', 'go', 'undo') or not data: raise SystemExit(__doc__ + '\nevery command needs --data <DATA>; build only reads it')
    if a[0] == 'build': build(a[1], data)
    else: install(a[0], a[1], data)


if __name__ == '__main__': main()
