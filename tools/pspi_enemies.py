"""Phantasy Star Portable 2 Infinity's enemies as enemies of the 360 beta, with their own body, motions, attacks, targets, stats and effects (added 2026-12-25).

usage: python -I tools/pspi_enemies.py build <scratch folder>     makes <scratch>/work/DATA/*.nbl and the program rows (sheets/pspi_types_patch.json) from sheets/pspi_types.json
       python -I tools/pspi_enemies.py release <scratch folder> <new folder>      the last build into a folder of its own, to install from
       python -I tools/pspi_enemies.py check | go | undo <that folder> --data <the game's DATA folder>      go needs the game patch that belongs to it (--any-patch: a test copy without one)
<scratch>/pspi holds the PSP packages unpacked (each a folder with _index.json {file: [size, place in the package, pointer places]}), <scratch>/anim/tex their pictures as .png.

Numbers. The enemy file's row = 1000 + Infinity's own kind number (0-213): far from the beta's rows (0-84) and AOTI's (351-391). Inside the game a kind is a type of its own from 136 up
(the beta's are 0-93, AOTI's 95-135, whose descriptions stand in the same file, sheets/own_types_data.json); which one is written down in the types file only, so it can change without touching a mission.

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
SHEETS = os.environ.get('PSPI_SHEETS') or os.path.join(HERE, '..', 'sheets')      # another folder for a trial
BUILD, WORK = 'build', os.environ.get('PSPI_BUILD', 'work')              # installing reads <folder>/build, building writes <scratch>/work: `release` copies it once into a folder of its own
LEVELS, TYPES_FILE, KEPT = 'su_EnemyLVTableZN.nbl', 'PspTypes.ynr', 'PSPI enemies backup'

# ---- the program's places. The moved enemy tables: pspenemies/tables/limits.py
T = dict(desc=0x82975A00, effect_a=0x82975D80, effect_b=0x82976100, sound=0x82976480, byte_a=0x82976800, size=0x829768E0, byte_b=0x829769C0, byte_c=0x82976AA0, name=0x82976B80, package=0x82978CC0, effect=0x82979EC0)
TYPES, PACKAGES, EFFECTS = (136, 224), (262, 384), (181, 768)           # free for Infinity's: 88 types, 122 packages, 587 effects
CODE, CODE_END = 0x8270B650, 0x8270B800                                 # tools/patch_memory.py says who has what
STAND = 0x8297B700                                                      # by Infinity's kind, then by AOTI's type from 94, the beta type that stands in
KEEP = 0x82975310                                                       # the kept file's root; 0 = not looked yet, 1 = it isn't there
ROW0, KINDS = 1000, 216
STAMP = int.from_bytes(hashlib.sha256(repr((sorted(T.items()), TYPES, PACKAGES, EFFECTS, 1)).encode()).digest()[:4], 'big') & 0x7FFFFFFF | 1      # which tables a types file is made for: in the file and in the code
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


def script(d, package, said=None):
    """Tutor.bin: 28 bytes {size, packed size, 0, 1, 0, 0, 0} and the packed script (TSB2, tools/pspi_scripts.py): names the beta lacks are replaced (sheets/pspi_scripts.json), numbers
    turned, names and kind bytes kept. A name neither known nor in the sheet stops the conversion: the beta would refuse the whole script."""
    import pspi_scripts as X
    a = X.unpack(d, '<')
    try: a, done = X.apply(a, '<', load('pspi_scripts.json'), package)
    except ValueError as e: raise SystemExit('%s: %s' % (package, e))
    o = X.turn(a); bad = X.Script(o, '>').check()
    if bad: raise SystemExit('%s: the script does not read: %s' % (package, bad[:3]))
    if done and said is not None: said.append('script: %d calls by name replaced (%s)' % (len(done), ', '.join(sorted({x[2] for x in done}))))
    p = prs_pack(o)
    if nbl.prs(p, len(o)) != o: raise SystemExit('a script does not read back')
    return be(len(o), len(p), 0, 0, 0, 0, 0) + p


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


def series(b):
    """The picture series of a converted effect that its emitters or their keys ask for by a number (82624EE0: below 0 = the whole picture, whatever the cell):
    [(the picture's name, the place of the cell size, the cell size, the last cell asked for)]"""
    U = lambda o: struct.unpack_from('>i', b, o)[0]; n, names = 0x10, []
    for _ in range(2):
        t = n + 4 + 4 * U(n); q = t + 4; names.append([b[q + U(n + 4 + 4 * i):b.index(b'\0', q + U(n + 4 + 4 * i))].decode('latin1').rsplit('.', 1)[0] for i in range(U(n))]); n = q + U(t)
    parts = []
    for _ in range(2):                                                  # the series, then the emitters: {kind, bytes, data}
        c, l = U(n), []; n += 4
        for _ in range(c): l.append((U(n), n + 8)); n += 8 + U(n + 4)
        parts.append(l)
    asked = {}
    for kind, o in parts[1]:
        if kind == 0:
            for q in [U(o + 0x20)] + [U(o + 0xB8 + 0x7C * k + 0x74) for k in range(U(o + 0x9C))]:
                if q >= 0: asked.setdefault(U(o + 0x1C), set()).add(q)
    out = []
    for i, (kind, o) in enumerate(parts[0]):
        l = [U(o + 0x10 + 16 * j) for j in asked.get(i, ()) if j < U(o + 8)]
        if kind == 0 and l: out.append((names[1][U(o)], o + 4, U(o + 4), max(l)))
    return out


def fits(size, cell, last): return cell > 0 and (size[0] // cell) * (size[1] // cell) > last


def cells(b, name, own, psp, beta, said):
    """An effect with its cells as large as the loaded picture needs them. The size in the file is in points of the picture (82624A00: columns = its width / the cell), and the pictures the 360 shares
    are twice as large as the PSP's. own = {picture: size} in the creature's own archives, psp and beta = in the shared ones. Checked on the effects both games have: 121 of 137 come out as Sega's own."""
    o = bytearray(b)
    for x, at, c, last in series(b):
        if x in own: now = was = own[x]
        elif x in beta and x in psp: now, was = beta[x], psp[x]
        else: continue                                                  # check_pictures speaks of it
        q = c * now[0] // was[0]
        if not fits(was, c, last):                                      # Sega left the 360's size in the PSP's file: the row doesn't fit its picture
            q = c
            while q > 1 and not fits(now, q, last): q //= 2
            said.append('%s: cells of %s were %d, too large for its own picture: %d' % (name, x, c, q))
        struct.pack_into('>I', o, at, q)
    return bytes(o)


# A shared picture that is another one on the 360: its cells from 33 on are empty there. An effect that asks for them brings the PSP's along, under a name of the same length.
OTHER = {'eff_explosion_render': ('eff_explosion_psp_r1', 33)}


def motion(f):
    """A motion (.unm), a moving material (.unv) or bone names (.una): dlcimporter/Anim.cs' rules, 902 shared motions come out byte for byte as the beta's."""
    how, r, kind = {4: 'keep'}, f.root(), f.d[:4]
    if kind == b'NUNN':
        for k in range(f.i(r + 4)):
            a = f.i(f.i(r + 8) + 8 * k + 4)
            for w in range(a // 4, f.d.index(0, a) // 4 + 1): how[4 * w] = 'keep'
    elif kind in (b'NUMO', b'NSMO', b'NUMA'):
        for k in range(f.i(r + 12)):
            s = f.i(r + 16) + 0x28 * k; t = f.i(s); n, size, keys = f.i(s + 28), f.i(s + 32), f.i(s + 36)
            if kind == b'NUMA': how[s + 8] = 'pair'                      # a moving material (.unv): the track names {material, layer}
            for j in range(n):
                if t & 0x10:
                    for w in range(0, size, 4): how[(keys + j * size + w) // 4 * 4] = 'pair'
                elif t & 2: how[(keys + j * size) // 4 * 4] = 'pair'
    else: raise SystemExit('not a motion: %r' % kind)
    o = turned(f, pairs={k for k, v in how.items() if v == 'pair'}, keep={k for k, v in how.items() if v == 'keep'})
    o[:4] = {b'NUNN': b'NYNN', b'NUMA': b'NYMA'}.get(kind, b'NYMO')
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
    return head, layers, [s.i(q + 4 * j) for j in range(n)] or [-1], [s.u(at + 8 + 4 * j) for j in range(max(n, 1))]


ENV, FREE = 0x100, 0x10000                                              # a layer's flags: mirrors the surroundings; its picture is moved by a .unv


def steps(layers, tex, how, name, two=True):
    """The beta's picture steps {word, picture} of a material and its flag bits, read from the 200 material pairs both games have (E:/psu-work/pspenemies/pilot/mats.py):
    one picture: 1 step; two: 3 steps, the second picture mixed in by the PSP's own way (added, laid over, or added to the light). two = the points have places for the second picture; else both pictures share the first ones (the beta's 01xx steps)."""
    pre = lambda j: 0x000C0000 if how[j] & FREE else 0x40030000 if layers[j].get(0xC7, 0) else 0x400C0000
    bits = 0 if any(h & ENV for h in how) else 0x10 if how[0] & FREE else 0x20
    if tex[0] < 0: return [], 0x20
    if len(tex) == 1: return [(pre(0) | (0x2001 if how[0] & ENV else 0x0101), tex[0])], bits
    if len(tex) != 2: raise SystemExit(name + ': a material with %d pictures' % len(tex))
    b = layers[1]; kind, mix = b.get(0xC9, 0x100), b.get(0xDF, 0x32) & 0xFF; one = (pre(0) | 0x0103, tex[0])
    if how[1] & ENV: return [one, (pre(1) | 0x2009, tex[1]), (pre(1) | 0x2006, tex[1])], bits
    if not two:
        if kind & 0xFF == 0 and mix in (0xA2, 0xAA): return [one, (pre(1) | 0x0109, tex[1]), (pre(1) | 0x0106, tex[1])], bits
        if kind & 0xFF == 0 and mix == 0x32: return [one, (pre(1) | 0x4105, tex[1]), (pre(1) | 0x4106, tex[1])], bits
        raise SystemExit(name + ': a mix of two pictures on one set of places this does not know (%X %X)' % (kind, mix))
    if kind & 0xFF == 3 and mix == 0x32: return [one, (pre(0) | 0x0106, tex[0]), (pre(1) | 0x0205, tex[1])], bits
    if kind & 0xFF == 0 and mix == 0x32: return [one, (pre(1) | 0x0205, tex[1]), (pre(1) | 0x0206, tex[1])], bits
    if kind & 0xFF == 0 and mix in (0xA2, 0xAA): return [one, (pre(1) | 0x0209, tex[1]), (pre(1) | 0x0206, tex[1])], bits
    raise SystemExit(name + ': a mix of two pictures this does not know (%X %X)' % (kind, mix))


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
    # more picture layers: the points once a layer, one lot behind the other, only the picture places differ; for a mirroring layer the first lot is enough
    more = [data + j * count * stride for j in range(1, layers) if data + (j + 1) * count * stride <= len(s.d) and
            all(s.d[data + v * stride + at['p'][0]:data + v * stride + at['p'][0] + 3 * size[pf]] == s.d[data + (j * count + v) * stride + at['p'][0]:data + (j * count + v) * stride + at['p'][0] + 3 * size[pf]] for v in range(min(count, 16)))] if tf else []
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
        if more: x = struct.unpack_from('<2%s' % {1: 'B', 2: 'H', 3: 'f'}[tf], s.d, more[0] + v * stride + at['t'][0]); g['t2'] = [y / {1: 128., 2: 32768., 3: 1}[tf] for y in x]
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
    mats = []
    for k in range(nmat):
        kind, at = s.u(s.i(r + 20) + 8 * k), s.i(s.i(r + 20) + 8 * k + 4)
        if kind == 0x400:                                               # lit by the chip's own numbers: a colour, no picture (Yuto's hidden one)
            c = [min(255, max(0, int(s.f(at + 4 * j)))) for j in range(3)]; mats.append((0x10000, [{0x56: c[0] | c[1] << 8 | c[2] << 16, 0x55: 0}], [-1], [0]))
        else: mats.append(material(s, at))
    o.b += bytes(0x20)
    at_nodes = len(o.b)
    for k in range(nnode):
        n = nodes + 0x90 * k
        o.u(s.u(n)); o.b += struct.pack('>4h', *struct.unpack_from('<4h', s.d, n + 4)); o.u(*struct.unpack_from('<33I', s.d, n + 12))
    of = collections.defaultdict(set)
    for k in range(nsub):
        at = subs + 20 * k
        for j in range(s.i(at + 4)): q = s.i(at + 8) + 0x24 * j; of[s.i(q + 28)].add(s.i(q + 24))
    # a list of kind 0 (only in the shared packages' bodies that carry bones and no shape of their own) becomes one empty triangle, as the 360's have there
    bones_only = [{'p': [0, 0, 0], 'n': [0, 1, 0]}] * 3, [3], [], True, False, False, False
    lists = [vertices(s, s.i(s.i(r + 28) + 8 * k + 4)) if s.u(s.i(r + 28) + 8 * k) else bones_only for k in range(nv)]
    second = {m for m in range(nmat) if len(mats[m][2]) == 2 and not mats[m][3][1] & ENV and all('t2' in g for k in range(nv) if m in of[k] for g in lists[k][0])}
    info = []
    for m, (head, layers, tex, how) in enumerate(mats):
        st, bits = steps(layers, tex, how, name, m in second)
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
        for w, t in st: o.u(w, t, 0x80000000 if len(st) == 1 else 0, 0 if len(st) == 1 else 0x80000000, 0x3F800000, 0, 0x00040001, 0, 0, 0, 0, 0)
        info.append(({0: 0, 1: 0x11, 3: 0x13}[len(st)], len(o.b)))
        o.u(bits | (head & 0xF) << 1 | flags, 0); o.p(at_col); o.p(at_rs)
        if tex[0] >= 0: o.p(at_tex)
        else: o.u(0)
        o.u(0, 0, 0)
    at_mats = len(o.b)
    for kind, at in info: o.u(kind); o.p(at)
    region, vinfo, pinfo, vdata = bytearray(), [], [], []
    for k in range(nv):
        pts, strips, bones, hn, hc, ht, hw = lists[k]
        sc = {tuple(tuple(f24(c.get(q, 0x3F8000 if q < 0x4A else 0)) for q in (0x48, 0x49, 0x4A, 0x4B)) for c in mats[m][1]) for m in of[k]} or {((1, 1, 0, 0),)}
        two = bool(of[k] & second)
        if two and of[k] - second: raise SystemExit(name + ': a list drawn with one and with two pictures')
        if len(sc) > 1: raise SystemExit(name + ': a list drawn with two picture scales')
        sc = list(sc)[0]
        first, idx, keep = {}, [], []
        for g in pts:
            w = struct.pack('>3f', *g['p']) + (struct.pack('>3f', *g['w']) if hw else b'')
            if hn:
                l = sum(x * x for x in g['n']) ** .5 or 1; w += struct.pack('>3f', *[x / l for x in g['n']])
            if hc: w += be(g['c'])
            if ht: w += struct.pack('>2f', *[g['t'][j] * sc[0][j] + sc[0][2 + j] for j in (0, 1)])
            if two: w += struct.pack('>2f', *[g['t2'][j] * sc[1][j] + sc[1][2 + j] for j in (0, 1)])
            if w not in first: first[w] = len(keep); keep.append(w)
            idx.append(first[w])
        o.align(); at_b = len(o.b); o.u(*bones); o.align()
        vinfo.append(len(o.b))
        o.u((0x20001 if two else 0x10001 if ht else 1) | (2 if hn else 0) | (8 if hc else 0) | (0x7000 if hw else 0), 2 | (8 if hw else 0) | (0x10 if hn else 0) | (0x40 if hc else 0) | ((0x200 if two else 0x100) if ht else 0), len(keep[0]), len(keep))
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
    sh = load('pspi_types.json'); on = sh.get('groups')                # only the groups that are on; every number stays the same when one is added
    rows = [r for r in sh['rows'] if on is None or r['group'] in on]
    used = {p for r in rows for p in [r['pspi']] + r['share']}
    return rows, {r['pspi']: r for r in sh['packages'] if r['pspi'] in used}, {(r['effect'], r['package']): r for r in sh['effects'] if r['package'] in used or r['package'] is None}      # two creatures may have an effect of one name, each in its own archive


def static(own, name):
    f = own.file('zStaticData%s.unr' % name); return f, f.root()


SHARED = 'su_ParticleCommonSu'


def sizes_of(folder):
    from PIL import Image
    return {f[:-4]: Image.open(os.path.join(folder, f)).size for f in os.listdir(folder) if f.endswith('.png')} if os.path.isdir(folder) else {}


def convert(scratch, name, row, cues, voice, said, kin=(), beta={}):
    """One PSP package -> our archive's bytes. row = its line in the sheet (file name). kin = the sheet lines of the packages loaded with it, beta = the sizes of the 360's shared pictures."""
    p, files, pics = Pack(scratch, name), [], []; c = Pack(scratch, SHARED); psp = {**sizes_of(os.path.join(os.path.dirname(c.tex), 'ga_ParticleCommonGa')), **sizes_of(c.tex)}
    mine = {**sizes_of(p.tex), **{n: psp[n] for n in row.get('shared_pictures', [])}}; near = {n: z for k in kin for n, z in [*sizes_of(Pack(scratch, k['pspi']).tex).items(), *((n, psp[n]) for n in k.get('shared_pictures', []))]}; own, other = {**{n: z for n, z in near.items() if n not in beta}, **mine}, set()

    def ready(n, b):
        b = effect(b)
        for x, (y, first) in OTHER.items():
            if x not in own and any(q[0] == x and q[3] >= first for q in series(b)): b = b.replace(x.encode(), y.encode()); other.add((n[:-4], x, y))
        return cells(b, n, {**own, **{y: psp[x] for x, (y, _) in OTHER.items()}}, psp, beta, said)
    for n in p.index:
        m = new_name(n)
        if n.startswith('zStaticData') or n.endswith('.rel'): continue
        if n.endswith('.bin'): files.append(entry(n, script(open(os.path.join(p.dir, n), 'rb').read(), name, said), [])); continue
        if n.endswith('.dat'): files.append(entry(n, ready(n, open(os.path.join(p.dir, n), 'rb').read()), [])); continue
        f = p.file(n)
        if n.startswith('Se') and n.endswith('.unr'): files.append(entry(m, sounds(f, cues, voice, said), f.ptrs))
        elif n.endswith('.unr'): files.append(entry(m, table(n, f), f.ptrs))
        elif n.endswith('.unj'): files.append(entry(m, *model(f, n)))
        elif n.endswith('.unt'): files.append(entry(m, *texture_list(f)))
        elif n.endswith(('.unm', '.una', '.unv')): files.append(entry(m, motion(f), f.ptrs))
        else: said.append('left out: ' + n)
    if os.path.isdir(p.tex): pics = [(t[:-4], picture(os.path.join(p.tex, t))) for t in sorted(os.listdir(p.tex)) if t.endswith('.png')]
    if row.get('shared_files') or row.get('shared_pictures'):            # what lies in Infinity's shared archive and the beta's lacks: into the creature's own
        for n in row.get('shared_files', []):
            if n.endswith('.dat'): files.append(entry(n, ready(n, open(os.path.join(c.dir, n), 'rb').read()), []))
            elif n.endswith('.unt'): files.append(entry(new_name(n), *texture_list(c.file(n))))
            else: raise SystemExit('shared: ' + n)
        pics = sorted(pics + [(n, picture(os.path.join(c.tex, n + '.png'))) for n in row.get('shared_pictures', [])])
    if other:
        lists = {n + '.ynt': (x, y) for n, x, y in other}; files = [(i, n, b.replace(lists[n][0].encode(), lists[n][1].encode()) if n in lists else b, at, sub) for i, n, b, at, sub in files]
        pics = sorted(pics + [(y, picture(os.path.join(c.tex, x + '.png'))) for x, y in {(x, y) for _, x, y in other}])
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
    """PspTypes.ynr: root {pairs, kind list, pair list, stamp}, a byte a kind (its type, 0 = not here), the pairs {address, value or place}, and what they point at."""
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
        r = len(self.o.b); self.o.u(len(self.pairs)); self.o.p(k); self.o.p(p); self.o.u(STAMP); self.o.align()
        self.o.b[:16] = b'NYR\0' + struct.pack('<I', len(self.o.b) - 8) + be(r, 0)
        return bytes(self.o.b), sorted(self.o.ptrs)


def describe(data, scratch, r, packs, effects, beta, said):
    """An enemy's description: the PSP's own (zStaticData) as the beta's 0x1D0 bytes, its effect list as the beta's rows of 13 words."""
    own = Pack(scratch, r['pspi']); f, z = static(own, r['pspi_name'])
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
    # 'name#motions' = another creature's own package, borrowed for its motions: the same file under a number of its own, because the game reads a package's tables only for the first kind that asks for it
    motions = {p: sorted(new_name(n) for n in Pack(scratch, p.split('#')[0]).index if n.endswith('.unm') and not n.startswith('eff')) for p in load}
    es = []
    for p in load:
        l = motions[p]; es += [packs[p]['package'], 0xFFFFFFFF, ('p', data.texts(l)) if l else 0, len(l)]
    d[0], d[1] = ('p', data.words(es)), len(load)
    at = data.words(d); t = r['type']
    data.set(T['desc'] + 4 * t, ('p', at))
    n, rows = f.u(z), []
    for i in range(f.u(z)):
        q = f.u(z + 4) + 0x24 * i
        e, m1, m2, parent, flags = struct.unpack_from('<HbbHH', f.d, q); en, pk = fx[e]
        mine = next((effects[en, k] for k in load + [None] if (en, k) in effects), None)
        if mine: num = mine['number']
        elif pk in range(len(pspi)) and pspi[pk][:-4] not in load and pspi[pk] not in beta['packages']: said.append('%s: %s left out, it lies in %s, which this creature never loads (nor does it on the PSP)' % (r['enemy'], en, pspi[pk])); num, m1 = 17, 127      # the row stays, so the others keep their places; no motion has that number
        elif en in beta['effects']: num = beta['effects'].index(en)
        else: raise SystemExit('%s needs the effect %s' % (r['pspi'], en))
        rows += [num, m1, f.u(q + 8), m2, f.u(q + 12), 0xFFFFFFFF if parent == 0xFFFF else parent, ('p', data.text(f.s(f.u(q + 16)))) if q + 16 in ptr else 0] + [f.u(q + 20 + 4 * j) for j in range(4)] + [0, flags]
    if n: data.set(T['effect_a'] + 4 * t, ('p', data.words([n, ('p', data.words(rows))])))
    data.set(T['sound'] + 4 * t, r['sound_bank'])
    data.set(T['name'] + 4 * t, ('p', data.text(r['name'], True)))
    return motions


def older(data):
    """AOTI's 36 types, with the numbers and values they had as program rows (sheets/own_types_data.json)."""
    d = load('own_types_data.json')
    for n, f in d['packages'].items(): data.set(T['package'] + 4 * int(n), ('p', data.text(f)))
    for n, (f, p) in d['effects'].items(): data.set(T['effect'] + 8 * int(n), ('p', data.text(f))); data.set(T['effect'] + 8 * int(n) + 4, p & 0xFFFFFFFF)
    lists = {}

    def names(l):
        k = tuple(l)
        if k not in lists: lists[k] = ('p', data.words([('p', data.text(x)) if x else 0 for x in l]))
        return lists[k]
    for r in d['types']:
        es = []
        for p, el, l in r['packages']: es += [p & 0xFFFFFFFF, el & 0xFFFFFFFF, names(l) if l else 0, len(l)]
        w = [('p', data.words(es)), len(r['packages'])] + [x if isinstance(x, int) else names(x['list']) if 'list' in x else ('p', data.text(x['text'])) for x in r['words']]
        data.set(T['desc'] + 4 * r['type'], ('p', data.words(w)))
        if r['effects']:
            rows = [('p', data.text(x)) if q == 6 and x else x or 0 for e in r['effects'] for q, x in enumerate(e)]
            data.set(T['effect_a'] + 4 * r['type'], ('p', data.words([len(r['effects']), ('p', data.words(rows))])))
        data.set(T['sound'] + 4 * r['type'], r['sound_bank'])
        if r['name']: data.set(T['name'] + 4 * r['type'], ('p', data.text(r['name'], True)))
    return d['types']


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
    w(0x8163000C, 0x3D200000 | hi(STAMP), 0x39290000 | lo(STAMP), 0x7C0B4840); BC(4, 2, 'drop')      # lwz r11,12(r3); the stamp; another one: a file for other tables, as if it weren't there
    w(0x907E0000 | lo(KEEP), 0x81230000, 0x81430008, 0x7D2903A6)         # stw r3,KEEP; lwz r9,0(r3); lwz r10,8(r3); mtctr r9
    L('pair'); w(0x816A0000, 0x810A0004, 0x910B0000, 0x394A0008); BC(16, 0, 'pair')      # lwz r11; lwz r8; stw r8,0(r11); addi r10,8; bdnz
    B_('out')
    L('drop'); w(0x7FE3FB78, 0x817F0000, 0x38800001, 0x816B0008, 0x7D6903A6, 0x4E800421)      # as 82338CA8: the object's own way out
    L('out'); w(0x38600001); B_(0x82338CF0)
    # 2. an enemy file's row -> its type (823D2DC0, extsh r11,r5): 1000 and more are ours
    L('row')
    w(0x7CAB0734, 0x2C0B0100); BC(4, 0, 'mine'); B_(0x823D2DC4)          # extsh r11,r5; cmpwi r11,256; bge; b back
    L('mine'); w(0x3D200000 | hi(KEEP), 0x81290000 | lo(KEEP), 0x2C0B0000 | ROW0); BC(4, 0, 'psp')      # lwz r9,KEEP; cmpwi r11,1000; bge
    w(0x386BFF00, 0x2803005E, 0x4D800020)                                # 256 + a type (AOTI's): addi r3,r11,-256; cmplwi r3,94; bltlr
    w(0x28090001, 0x4D810020)                                            # cmplwi r9,1; bgtlr: the file is there
    w(0x39430000 | KINDS - 94, 0x280A0000 | KINDS + 42); BC(12, 0, 'stand'); B_('none')      # its place behind Infinity's kinds
    L('psp')
    w(0x394B0000 | -ROW0 & 0xFFFF, 0x280A0000 | KINDS); BC(4, 0, 'none')      # r10 = the kind; not one of them: no enemy
    w(0x28090001); BC(4, 1, 'stand')                                     # no file: ble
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
    why = {CODE: "Infinity's enemies: keeps their types file (PspTypes.ynr) and turns an enemy file's row of 1000 and more into its type; then the file's name", STAND: "Infinity's enemies: by kind, the beta type a game without the types file shows; behind them the same for AOTI's types 94-135",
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
    cues = load('pspi_sounds.json')['cues']; out = os.path.join(scratch, WORK, 'DATA'); shutil.rmtree(out, ignore_errors=True); os.makedirs(out)
    if len({r['type'] for r in rows}) != len(rows) or any(r['type'] not in range(*TYPES) for r in rows): raise SystemExit('types')
    if len({r['package'] for r in packs.values()}) != len(packs) or any(r['package'] not in range(*PACKAGES) for r in packs.values()): raise SystemExit('packages')
    if len({r['number'] for r in effects.values()}) != len(effects) or any(r['number'] not in range(*EFFECTS) for r in effects.values()): raise SystemExit('effects')
    data, kinds, owner = Data(), bytearray(KINDS), {r['pspi']: r for r in rows}
    for r in rows:
        kinds[r['kind']] = r['type']; describe(data, scratch, r, packs, effects, beta, said)
        if ROW0 + r['kind'] != r['row']: raise SystemExit(r['enemy'] + ': row')
    aoti = older(data)
    base = 92                                                           # the byte tables go in whole words: 92 and 93 are the beta's own, written as they are
    old = dict(byte_a=0x8273E1A8, size=0x8273E208, byte_b=0x8273E268, byte_c=0x8273E2C8)
    for name in ('byte_a', 'size', 'byte_b', 'byte_c'):
        v = bytearray(TYPES[1] - base); v[:2] = beta['image'][old[name] + base - B:old[name] + base - B + 2]
        for r in rows + aoti: v[r['type'] - base] = r[name]
        for i in range(0, up(max(r['type'] for r in rows + aoti) - base + 1, 4), 4): data.set(T[name] + base + i, struct.unpack_from('>I', v, i)[0])
    for n, r in packs.items(): data.set(T['package'] + 4 * r['package'], ('p', data.text(r['file'])))
    for (n, _), r in effects.items():
        data.set(T['effect'] + 8 * r['number'], ('p', data.text(n))); data.set(T['effect'] + 8 * r['number'] + 4, packs[r['package']]['package'] if r['package'] else 0xFFFFFFFF)
    types = data.done(kinds); shared = shared_sizes(beta_data)
    for n, r in packs.items():
        if '#' in n: continue
        o = owner.get(n); kin = [packs[k] for k in packs if k != n and any(n in [q['pspi']] + q['share'] and k in [q['pspi']] + q['share'] for q in rows)]
        files, pics = convert(scratch, n, r, cues, int(o['voice'], 16) if o else 0, said, kin, shared)
        if o: files = adjust(files, scratch, o, said)
        key = int.from_bytes(hashlib.md5(r['file'].encode()).digest()[:4], 'big') | 1
        b = pack(files, pics, key); open(os.path.join(out, r['file']), 'wb').write(b)
        said.append('%s: %d files, %d pictures, %d bytes' % (r['file'], len(files), len(pics), len(b)))
    said.append(check_pictures(out, beta_data))
    raw = open(os.path.join(beta_data, LEVELS), 'rb').read(); b = with_types(raw, types)
    open(os.path.join(scratch, WORK, TYPES_FILE), 'wb').write(types[0]); write_json(os.path.join(scratch, WORK, 'types.json'), {'ptrs': types[1]})
    parts, lab = code(bytes(sheet['stand_in_types'] + sheet['aoti_stand_in_types'])); prs = patch_rows(parts, beta['image'])
    for r in prs:
        if int(r['address'], 16) in (CODE, STAND) and any(bytes.fromhex(r['original'])): raise SystemExit('the code space is not free')
    write_json(os.path.join(SHEETS, 'pspi_types_patch.json'), {'sheet': 'pspi_types_patch', 'about': "The program rows of Portable 2 Infinity's enemies (added 2026-12-25), made by tools/pspi_enemies.py build. Only while pspi_types.json is on; they need own_types_patch.json's rows.", 'rows': prs})
    write_json(os.path.join(scratch, WORK, 'files.json'), {'new': {r['file']: sha(open(os.path.join(out, r['file']), 'rb').read()) for r in packs.values()}, 'types': sha(types[0])})
    said.append('%s: %d bytes, %d pairs; %s: %d -> %d bytes; code %X-%X' % (TYPES_FILE, len(types[0]), len(data.pairs), LEVELS, len(raw), len(b), CODE, CODE + len(parts[CODE]) - 1))
    print('\n'.join(said)); return types, lab


def names_in(b):
    """The picture names of a converted list (.ynt), without their endings."""
    u = lambda o: struct.unpack_from('>I', b, o)[0]; r = u(8); s = lambda o: b[o:b.index(b'\0', o)].decode('latin1')
    return [s(u(u(r + 4) + 20 * k + 4)).rsplit('.', 1)[0] for k in range(u(r))]


def cell_problems(archives, shared):
    """Series whose cells don't suit the picture that gets loaded: too large (the game reads behind its table), or so small that only a corner of the picture is used (a PSP size on a 360 picture)."""
    out, all_ = [], {}
    for p in archives: all_.update(picture_sizes(p))
    for p in archives:
        own = picture_sizes(p)
        for f in unpack(open(p, 'rb').read())[0]:
            if f[1].endswith('.dat') and f[2][:4] == b'YPD0':
                for x, _, c, last in series(f[2]):
                    z = own.get(x) or shared.get(x) or all_.get(x)
                    if z and not fits(z, c, last): out.append('%s: %s asks for cell %d of %s, which has %d x %d points and cells of %d' % (os.path.basename(p), f[1], last, x, *z, c))
                    elif z and last > 2 and (z[0] // c) * (z[1] // c) >= 4 * (last + 1): out.append('%s: %s uses only a corner of %s: cells of %d on %d x %d points, the last is %d' % (os.path.basename(p), f[1], x, c, *z, last))
    return out


def picture_problems(archives, shared):
    """What a creature names and nobody has: archives = the paths of all it loads, shared = the pictures of the archives that are always loaded (SHARED_BETA).
    The game looks in the archive itself and then in every loaded one (82603BB0). When it finds none it gives up on the rest of that list too (82603DC8), and draws with
    whatever picture the chip used last (82403358 leaves its place as it was): a wrong picture, no stop. An effect also needs its own list."""
    have, out = set(shared), []
    for p in archives: have |= pictures_of(p)
    for p in archives:
        a = os.path.basename(p); files = {f[1]: f[2] for f in unpack(open(p, 'rb').read())[0]}
        for n, b in files.items():
            if n.endswith('.ynt'): out += ['%s: %s names the picture %s, which nobody has%s' % (a, n, x, '' if k + 1 == len(names_in(b)) else ' (and the %d after it are lost with it)' % (len(names_in(b)) - k - 1)) for k, x in enumerate(names_in(b)) if x not in have][:1]
            if n.endswith('.dat') and b[:4] == b'YPD0' and n[:-4] + '.ynt' not in files: out.append('%s: the effect %s has no list of pictures' % (a, n))
            if n.endswith('.ynj') and n[:-4] + '.ynt' in files:
                u = lambda o: struct.unpack_from('>I', b, o)[0]; r = u(8); most = len(names_in(files[n[:-4] + '.ynt'])); steps = {0x11: 1, 0x12: 2, 0x13: 3, 0x14: 4}
                for m in range(u(r + 16)):
                    c, i = steps.get(u(u(r + 20) + 8 * m), 0), u(u(r + 20) + 8 * m + 4)
                    if any(u(u(i + 16) + 0x30 * j + 4) >= most for j in range(c)): out.append('%s: %s uses a picture its list does not have' % (a, n)); break
    return out


def pictures_of(path):
    t = nbl.textures(path); return {f['name'].rsplit('.', 1)[0] for f in (t or {'files': []})['files']}


def shared_sizes(beta_data):
    return {n: z for f in SHARED_BETA for n, z in picture_sizes(os.path.join(beta_data, f)).items()}


def picture_sizes(path):
    t = nbl.textures(path); return {f['name'].rsplit('.', 1)[0]: struct.unpack_from('<2H', f['sub'], 28) for f in (t or {'files': []})['files']}


SHARED_BETA = ('su_ParticleCommonSu.nbl', 'ga_ParticleCommonGa.nbl')
KNOWN = {'1ucha_bit00'}                                                 # Chaos Sorcerer's list for its bits names it, and it isn't on Infinity's disc either


def check_pictures(folder, beta_data):
    """Every creature that is on, with all it loads; stops at the first one that lacks something."""
    sizes = shared_sizes(beta_data); shared = set().union(KNOWN, *[pictures_of(os.path.join(beta_data, f)) for f in SHARED_BETA]); rows, packs, _ = lists(); bad = []
    for r in rows:
        fs = [os.path.join(folder, packs[p]['file']) for p in [r['pspi']] + r['share']]
        if all(os.path.isfile(f) for f in fs): bad += picture_problems(fs, shared) + cell_problems(fs, sizes)
    if bad: raise SystemExit('pictures:\n  ' + '\n  '.join(sorted(set(bad))))
    return 'pictures: every one that %d creatures name is there, and the cells of their effects suit them' % len(rows)


def with_types(raw, types):
    """The level table's archive with our file behind its own (an older one of ours is replaced); types None = without it."""
    files, key = unpack(raw); files = [f for f in files if f[1] != TYPES_FILE]
    if types: files.append(entry(TYPES_FILE, *types))
    return pack(files, [], key)


# ---------------------------------------------------------------- the player's game
def stamp_of(types):
    """The stamp of a types file (0: one from before there were stamps)."""
    r = struct.unpack_from('>I', types, 8)[0]; return struct.unpack_from('>I', types, r + 12)[0]


def patch_fits(data, types):
    """None when the game patch beside this DATA folder knows the tables this types file is made for, else what is wrong. The patch's code holds the stamp in two halves (lis, addi)."""
    d = os.path.abspath(data)
    while os.path.dirname(d) != d and not os.path.isdir(os.path.join(d, 'patches')): d = os.path.dirname(d)
    p = os.path.join(d, 'patches', '534507E9 - PSU Private Server.patch.toml')
    if not os.path.isfile(p): return 'no game patch found beside it (%s)' % p
    raw = open(p, encoding='utf-8').read(); t, st = raw.upper(), stamp_of(types)
    if 'ADDRESS = 0X%08X' % CODE not in t: return "the game patch there has no code for Infinity's enemies: install the server version that belongs to these files first"
    # 1. by address: where the patch in the game says each enemy table is, against every place the file writes to (also right for files from before there were stamps)
    at = {n: int(x, 16) for n, x in re.findall(r'(\w+) table \(was [0-9A-Fa-f]{8}, now ([0-9A-Fa-f]{8})\)', raw)}
    at.update({'name': int(x, 16) for x in re.findall(r'entry in the name table ([0-9A-Fa-f]{8})', raw)})
    ours = dict(desc=(4, 94), effect_a=(4, 94), sound_bank=(4, 94), w1=(4, 94), w3=(4, 94), byte_a=(1, 92), size=(1, 92), byte_b=(1, 92), byte_c=(1, 92), b1=(1, 92), b3=(1, 92), b4=(1, 92), name=(4, 94), package_name=(4, 220), pname=(4, 220), effect=(8, 164))
    if len(at) < 20: return 'the enemy tables could not be read from the game patch there'
    r = struct.unpack_from('>I', types, 8)[0]; n, _, q = struct.unpack_from('>3I', types, r); starts, out = sorted((x, k) for k, x in at.items()), []
    for i in range(n):
        x = struct.unpack_from('>I', types, q + 8 * i)[0]; below = [(y, k) for y, k in starts if y <= x]
        y, k = below[-1] if below else (0, None)
        if k not in ours or (x - y) // ours[k][0] < ours[k][1]: out.append('%08X (%s)' % (x, k))
    if out: return 'this types file writes to %d places that are not its own in the game patch there (%s ...): it is made for other enemy tables; install the server version that belongs to it first' % (len(out), ', '.join(out[:3]))
    # 2. by stamp: a file that would hit the right tables by chance
    if st and '3D20%04X3929%04X7C0B4840' % (st + 0x8000 >> 16 & 0xFFFF, st & 0xFFFF) not in t: return 'the game patch there is made for other enemy tables than this types file (stamp): install the server version that belongs to these files first'
    if not st and '7C0B4840' in t[t.index('ADDRESS = 0X%08X' % CODE):][:2000]: return 'the game patch there asks for a stamp this older types file does not have'
    return None


def release(scratch, folder):
    """The last build -> a folder to install from, never written again."""
    if os.path.exists(folder): raise SystemExit(folder + ' is there already: a release is never changed')
    shutil.copytree(os.path.join(scratch, WORK), os.path.join(folder, BUILD)); print('released: ' + folder)


def install(what, scratch, data):
    done = json.load(open(os.path.join(scratch, BUILD, 'files.json'))); src = os.path.join(scratch, BUILD, 'DATA'); keep = os.path.join(data, KEPT); state = os.path.join(keep, 'made.json')
    types = (open(os.path.join(scratch, BUILD, TYPES_FILE), 'rb').read(), json.load(open(os.path.join(scratch, BUILD, 'types.json')))['ptrs'])
    level = os.path.join(data, LEVELS); raw = open(level, 'rb').read(); have = {f[1]: f for f in unpack(raw)[0]}
    now = have.get(TYPES_FILE); right = now is not None and (now[2], now[3]) == types
    wrong = None if '--any-patch' in sys.argv else patch_fits(data, types[0])
    print('game patch: %s' % (wrong or 'fits this types file'))
    if wrong and what == 'go': raise SystemExit('nothing changed')
    print('%s: %s' % (LEVELS, 'has our types file, the same' if right else 'has an older types file of ours' if now else 'without our types file'))
    todo = []
    for n, h in done['new'].items():
        p = os.path.join(data, n); s = sha(open(p, 'rb').read()) if os.path.isfile(p) else None
        print('%s: %s' % (n, 'there, the same' if s == h else 'another one is there' if s else 'not there')); todo += [n] if s != h else []
    print(check_pictures(src, data))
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
    if len(a) == 3 and a[0] == 'release': return release(a[1], a[2])
    if len(a) < 2 or a[0] not in ('build', 'check', 'go', 'undo') or not data: raise SystemExit(__doc__ + '\nevery command needs --data <DATA>; build only reads it')
    if a[0] == 'build': build(a[1], data)
    else: install(a[0], a[1], data)


if __name__ == '__main__': main()
