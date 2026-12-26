"""Phantasy Star Portable 2 Infinity clothes pieces as the 360 beta's (added 2026-12-25). Used by tools/pspi_clothes.py.

A piece: PSPI <mx0u05200>a.unr (the shape, 'NUR': a NUOB object), b..f.bin (five colours, 'RIPP') and, tops only, g.bin (16 colours: glowing lines, marks);
the beta: <m_upper_05200>_res_00.ynr ('NYR'), _res_01.._05.bin ('RIZN'), _res_06.bin and a file list.
Both games have the same 28 bones with the same numbers (checked on every piece they share), so bones, weights and places are kept as they are.

What differs, read from the 162 pieces both games have:
 - the PSP keeps a list's vertices once a texture layer (flags >> 16 more copies, one behind the other, only the uvs differ); the beta has both uvs in one vertex.
 - materials: PSP one layer -> beta type 0x11; PSP two layers -> beta type 0x13, three steps: {atlas, atlas, extra picture} for the only or the second kind of
   extra picture (400C0103:0 400C0106:0 40xx0205:1), {atlas, extra, extra} for marks when the piece has both kinds (400C0103:0 40xx020A:2 40xx0206:2).
   PSP picture 1 (marks, drawn over) is the beta's 2 when the piece also has PSP picture 2 (lines taken off the colour), which is the beta's 1.
 - CAST parts are the same but for: tops (body), bottoms (legs) and 'shoes' (arms) have eight colours, _res_01.._08, and the marks are _res_09; their pictures are 128 x 192,
   128 x 192 and 256 x 64; colours 128-159 and 160-191 are the same in all eight.
 - glowing parts without normals: the head word's second bit is the beta's material flag 4 (no light), as in the game's own whole bodies (f_bind_97500); those have normals all the same, so they get their triangles'.
 - pictures: the PSP's are half the size each way, the same 256 colours in the same places: 0-63 bottoms, 64-127 tops, 128-191 skin (the character's own skin
   colour goes there), 192-255 shoes; whole outfits use them all. So a picture is enlarged with its own colours only, skin with skin and cloth with cloth."""
import struct
import numpy as np

UPPER, LOWER, SHOES = 0, 1, 2


def up(v, a): return (v + a - 1) & ~(a - 1)


class Psp:
    """A PSP file: d bytes, pointers (at the places in ptrs) made file offsets."""
    def __init__(self, d, pos, ptrs):
        b = bytearray(d)
        for p in ptrs: struct.pack_into('<I', b, p, (struct.unpack_from('<I', b, p)[0] - pos) & 0xFFFFFFFF)
        self.d = bytes(b)

    def u(self, o): return struct.unpack_from('<I', self.d, o)[0]
    def i(self, o): return struct.unpack_from('<i', self.d, o)[0]
    def f(self, o): return struct.unpack_from('<f', self.d, o)[0]


def f24(v): return struct.unpack('<f', struct.pack('<I', (v & 0xFFFFFF) << 8))[0]


def materials(s, root):
    """[{'layers': [{command: value}], 'tex': [numbers], 'head': word}]"""
    out = []
    for k in range(s.i(root + 16)):
        at = s.i(s.i(root + 20) + 8 * k + 4)
        head = s.u(at)
        n = (head >> 16) // 2
        if n not in (1, 2): raise ValueError('a material with %d layers' % n)
        q = at + 8 + 4 * n
        layers = []
        for _ in range(n):
            c = {}
            while s.u(q) >> 24 != 0x0B:
                v = s.u(q)
                if v >> 24: c[v >> 24] = v & 0xFFFFFF
                q += 4
                if q > at + 0x800: raise ValueError('a material without an end')
            q += 4
            layers.append(c)
        out.append({'head': head, 'layers': layers, 'tex': [s.i(q + 4 * j) for j in range(n)]})
    return out


def vertices(s, info):
    """(positions, normals, [weights 4] or None, [uv of each layer], strips, bone numbers)"""
    vt, stride, ns = s.u(info + 4), s.d[info + 13], s.d[info + 14]
    ps, data, pb, nb, count, scale = s.i(info + 16), s.i(info + 20), s.i(info + 24), s.i(info + 28), s.i(info + 32), s.f(info + 0x2C)
    layers = (s.u(info) >> 16 & 0xF) + 1
    tf, cf, nf, pf, wf, wc = vt & 3, vt >> 2 & 7, vt >> 5 & 3, vt >> 7 & 3, vt >> 9 & 3, (vt >> 14 & 7) + 1
    if vt >> 11 & 3 or cf or not tf or not pf: raise ValueError('a vertex kind this does not read: %x' % vt)
    size = {1: 1, 2: 2, 3: 4}
    o, at = 0, {}
    if wf: at['w'] = (0, wf, wc); o = size[wf] * wc
    for k, f, c in (('t', tf, 2), ('n', nf, 3), ('p', pf, 3)):
        if not f: continue
        o = up(o, size[f]); at[k] = (o, f, c); o += size[f] * c
    if up(o, max(size[f] for _, f, _ in at.values())) != stride: raise ValueError('a vertex kind of another size: %x' % vt)
    raw = np.frombuffer(s.d, np.uint8, count * layers * stride, data).reshape(layers * count, stride)

    def part(k):
        a, f, c = at[k]
        b = raw[:, a:a + c * size[f]].copy()
        if f == 3: v = b.view('<f4').astype(float)
        elif k in 'wt': v = b.astype(float) / 128 if f == 1 else b.view('<u2') / 32768.
        else: v = b.view('i1') / 127. if f == 1 else b.view('<i2') / (32767. if k == 'n' else 32768.)
        return v.reshape(layers, count, c)
    p = part('p') * (scale if pf != 3 else 1)
    if layers > 1 and np.abs(p - p[:1]).max() > 1e-6: raise ValueError('the copies of a vertex list are not in the same place')
    uv = part('t')
    n = part('n')[0] if nf else None                                 # None: glowing parts, drawn without light
    w = None
    if wf and nb > 0:
        w = part('w')[0]
        w = w / np.maximum(w.sum(1, keepdims=True), 1e-9)
        w = np.concatenate([w, np.zeros((count, 4 - w.shape[1]))], 1) if w.shape[1] < 4 else w
    strips, left = [], count
    for k in range(ns if ps > 0 else 0):
        c = s.i(ps + 4 * k)
        if not 0 < c <= left: break
        strips.append(c); left -= c
    if not strips or left: strips = [count]
    if n is None:                                                    # the game's own pieces always have normals, their unlit ones too: the triangles' own
        n, a = np.zeros((count, 3)), 0
        for c in strips:
            for j in range(c - 2):
                x, y, z = (a + j, a + j + 1, a + j + 2) if j & 1 == 0 else (a + j + 1, a + j, a + j + 2)
                n[[x, y, z]] += np.cross(p[0][y] - p[0][x], p[0][z] - p[0][x])
            a += c
        n[np.linalg.norm(n, axis=1) < 1e-9] = (0, 1, 0)
    n = n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
    return p[0], n, w, [uv[k] for k in range(layers)], strips, [s.i(pb + 4 * k) for k in range(nb)] if w is not None else []


class Out:
    def __init__(self): self.b = bytearray(); self.ptrs = []
    def align(self, a=16): self.b += bytes(-len(self.b) % a)
    def u(self, *v): self.b += struct.pack('>%dI' % len(v), *[x & 0xFFFFFFFF for x in v])
    def f(self, *v): self.b += struct.pack('>%df' % len(v), *v)
    def p(self, v): self.ptrs.append(len(self.b)); self.u(v)


FACTOR = {2: 0x302, 3: 0x303, 4: 0x304, 5: 0x305}


def material(o, m, both):
    """A material of the beta; its place"""
    a = m['layers'][0]
    col = lambda v, w: [(v & 0xFF) / 255, (v >> 8 & 0xFF) / 255, (v >> 16 & 0xFF) / 255, w]
    o.align()
    at_col = len(o.b)
    o.f(*col(a.get(0x56, 0xFFFFFF), a.get(0x58, 0xFF) / 255), *col(a.get(0x55, 0xFFFFFF), 1), *col(a.get(0x57, 0), 1), *col(a.get(0x54, 0), 1), 8, 0, 0, 0)
    df, test = a.get(0xDF, 0x32), a.get(0xDB, 0xFF0006)
    ref = test >> 8 & 0xFF
    if not a.get(0x21, 0) or (df & 0xFF) == 0xA2: blend = (1, 1, 0)      # solid with holes: the beta writes one x colour + nothing
    else: blend = (1, FACTOR[df & 0xF], FACTOR[df >> 4 & 0xF]); ref = min(ref, 0x40)
    at_rs = len(o.b)
    o.u(*blend, 0, 0x8006, 0, 1, 0x204, ref, 1, 0x203, 0 if a.get(0xE7, 0) else 1, 0, 0, 0, 0)
    wrap = lambda c: 0x40030000 if c.get(0xC7, 0) else 0x400C0000
    w0 = wrap(a)
    if len(m['tex']) == 1:
        steps, kind = [(w0 | 0x0101, 1 if m['tex'][0] else 0)], 0x11
    else:
        w1, kind = wrap(m['layers'][1]), 0x13
        mark = 2 if m['tex'][1] == 1 and both else 1
        if m['layers'][1].get(0xC9, 0x100) & 0xFF == 0 and m['layers'][1].get(0xDF, 0x32) & 0xFFF == 0x32:      # mixed in with the light on it (tools/pspi_enemies.py steps)
            steps = [(w0 | 0x0103, 0), (w1 | 0x0205, mark), (w1 | 0x0206, mark)]
        elif m['tex'][1] == 1 and both: steps = [(w0 | 0x0103, 0), (w1 | 0x020A, 2), (w1 | 0x0206, 2)]
        else: steps = [(w0 | 0x0103, 0), (w0 | 0x0106, 0), (w1 | 0x0205, 1)]
    at_tex = len(o.b)
    for f, t in steps: o.u(f, t, 0, 0x80000000, 0x3F800000, 0, 0x00040001, 0, 0, 0, 0, 0)
    at = len(o.b)
    o.u(0x20 | (m['head'] & 0xF) << 1, 0); o.p(at_col); o.p(at_rs); o.p(at_tex); o.u(0, 0, 0)
    return kind, at


def lists(d, pos, ptrs): s = Psp(d, pos, ptrs); return s.i(s.i(8) + 24)


LARGEST = 256000      # a piece unpacked: the game's own largest player file has 258,336 bytes (f_bind_90700)


def shared(d, pos, ptrs, pictures=None):
    """[lists of the top, of the bottoms, of the shoes] for an outfit the disc keeps whole in one piece (its later ones do: clothes in the top,
    CAST sets in the arms), the other two being empty: the beta has no
    empty piece and none this large, so each list goes to the piece of the height it is at; the three are only ever worn together, on one picture.
    pictures: the bytes of each piece's pictures; then a piece that would grow past LARGEST gives its lowest lists to the piece with the most room."""
    s = Psp(d, pos, ptrs); root = s.i(8); mid = []
    for k in range(s.i(root + 24)):
        p = vertices(s, s.i(s.i(root + 28) + 8 * k + 4))[0]
        mid.append((p[:, 1].min() + p[:, 1].max()) / 2)
    out = [[k for k, y in enumerate(mid) if y >= 8.2], [k for k, y in enumerate(mid) if 2.3 <= y < 8.2], [k for k, y in enumerate(mid) if y < 2.3]]
    for a, b in ((2, 1), (1, 2), (1, 0), (0, 1), (1, 0), (2, 1)):      # nothing there: the nearest list of the piece beside it (the last two: from the top through the bottoms)
        if (not out[a] or a == 1 and len(out[1]) == 1 and not out[2]) and len(out[b]) > 1:
            k = (min if a > b else max)(out[b], key=lambda k: mid[k]); out[b].remove(k); out[a].append(k)
    if not all(out): raise ValueError('an outfit in one piece that cannot be shared out')
    if pictures:
        room = lambda k: LARGEST - pictures[k] - len(shape(d, pos, ptrs, out[k])[0])
        while min(map(room, range(3))) < 0:
            a = min(range(3), key=room); b = max(range(3), key=room); k = min(out[a], key=lambda k: mid[k])
            out[a].remove(k); out[b].append(k)
            if room(b) < 0 or not out[a]: raise ValueError('an outfit too large for three pieces')
        out = [sorted(x) for x in out]
    return out


def shape(d, pos, ptrs, only=None):
    """PSPI's a.unr -> (the beta's _res_00.ynr, its pointer places); only: just these lists of it"""
    s = Psp(d, pos, ptrs)
    if d[:4] != b'NUR\0': raise ValueError('not a PSP piece')
    root = s.i(8)
    nmat, nv, nnode, depth, nodes, npal, nsub, subs = s.i(root + 16), s.i(root + 24), s.i(root + 40), s.i(root + 44), s.i(root + 48), s.i(root + 52), s.i(root + 56), s.i(root + 60)
    mats = materials(s, root)
    both = any(m['tex'][1:] == [1] for m in mats) and any(m['tex'][1:] == [2] for m in mats)
    keep = list(range(nv)) if only is None else sorted(only)
    number = {k: i for i, k in enumerate(keep)}
    matrix = {i: i for i in range(npal)}
    if only is not None:                                             # the bones these lists need, numbered in the bones' order, as every piece of the game is
        used = set()
        for k in keep:
            info = s.i(s.i(root + 28) + 8 * k + 4)
            used |= {s.i(s.i(info + 24) + 4 * j) for j in range(s.i(info + 28))}
        for k in range(nsub):
            for j in range(s.i(subs + 20 * k + 4)):
                q = s.i(subs + 20 * k + 8) + 0x24 * j
                if s.i(q + 28) in number and s.i(q + 20) >= 0: used.add(s.i(q + 20))
        order = [m for m in (struct.unpack_from('<h', s.d, nodes + 0x90 * k + 4)[0] for k in range(nnode)) if m in used]
        matrix, npal = {m: i for i, m in enumerate(order)}, len(order)
        if len(matrix) != len(used): raise ValueError('a list names a bone that is not there')
    o = Out()
    o.b += bytes(0x20)
    at_nodes = len(o.b)
    for k in range(nnode):
        n = nodes + 0x90 * k
        o.u(s.u(n)); m4 = struct.unpack_from('<4h', s.d, n + 4); o.b += struct.pack('>4h', matrix.get(m4[0], -1), *m4[1:])
        o.u(*struct.unpack_from('<33I', s.d, n + 12))
    minfo = [material(o, m, both) for m in mats]
    at_mats = len(o.b)
    for kind, at in minfo: o.u(kind); o.p(at)
    # which material draws a list: its picture scale and offset go into the uvs
    of = {}
    for k in range(nsub):
        at = subs + 20 * k
        for j in range(s.i(at + 4)):
            q = s.i(at + 8) + 0x24 * j
            of.setdefault(s.i(q + 28), set()).add(s.i(q + 24))
    region, vinfo, pinfo, vdata = bytearray(), [], [], []
    nv = len(keep)
    for k in keep:
        info = s.i(s.i(root + 28) + 8 * k + 4)
        pt, nm, w, uv, strips, bones = vertices(s, info)
        scales = {tuple(tuple(f24(c.get(q, 0x3F8000 if q < 0x4A else 0)) for q in (0x48, 0x49, 0x4A, 0x4B)) for c in mats[m]['layers']) for m in of.get(k, ())}
        layers = {len(mats[m]['tex']) for m in of.get(k, ())}
        if len(scales) > 1 or len(layers) > 1: raise ValueError('a list drawn with two picture scales')
        two = layers == {2}
        if two and len(uv) < 2: raise ValueError('a two-layer list with one set of picture places')
        sc = list(scales)[0] if scales else ((1, 1, 0, 0),)
        cols = [pt] + ([w[:, :3]] if w is not None else []) + [nm]
        cols += [uv[j] * np.array(sc[j][:2]) + np.array(sc[j][2:]) for j in range(2 if two else 1)]
        row = np.concatenate(cols, 1).astype('>f4')
        raw = [r.tobytes() for r in row]
        first, idx, keep = {}, [], []                                  # each vertex once
        for r in raw:
            if r not in first: first[r] = len(keep); keep.append(r)
            idx.append(first[r])
        o.align()
        at_b = len(o.b)
        o.u(*[matrix[b] for b in bones])
        o.align()
        vinfo.append(len(o.b))
        o.u((0x20003 if two else 0x10003) | (0x7000 if w is not None else 0), (0x212 if two else 0x112) | (8 if w is not None else 0), row.shape[1] * 4, len(keep))
        vdata.append((len(o.b), len(region))); o.p(0)
        o.u(len(bones))
        if bones: o.p(at_b)
        else: o.u(0)
        o.u(0, 0, 0, 0, 0)
        region += b''.join(keep)
        at_l = len(o.b)
        o.b += struct.pack('>%dH' % len(strips), *strips); o.align(4)
        at_i = len(o.b)
        o.b += struct.pack('>%dH' % len(idx), *idx); o.align(4)
        pinfo.append(len(o.b))
        o.u(0x4810, len(idx), len(strips)); o.p(at_l); o.p(at_i); o.u(0, 0, 0)      # eight words: the game writes into the sixth and seventh while loading (825C6954)
    o.align()
    at_v = len(o.b)
    for at in vinfo: o.u(1); o.p(at)
    at_p = len(o.b)
    for at in pinfo: o.u(1); o.p(at)
    sets = []
    for k in range(nsub):
        at = subs + 20 * k
        o.align()
        ms, own = len(o.b), [q for q in (s.i(at + 8) + 0x24 * j for j in range(s.i(at + 4))) if s.i(q + 28) in number]
        if not own: continue
        for j, q in enumerate(own):
            w7 = struct.unpack_from('<7i', s.d, q); o.u(*struct.unpack_from('<5I', s.d, q), matrix[w7[5]] if w7[5] >= 0 else -1, w7[6]); o.u(number[s.i(q + 28)], number[s.i(q + 28)], j)
        tx = len(o.b) if s.i(at + 12) else 0
        o.u(*[s.u(s.i(at + 16) + 4 * j) for j in range(s.i(at + 12))])
        sets.append((s.u(at), len(own), ms, s.i(at + 12), tx))
    o.align()
    at_s = len(o.b)
    for kind, n, ms, nt, tx in sets:
        o.u(kind, n); o.p(ms); o.u(nt)
        if tx: o.p(tx)
        else: o.u(0)
    while (len(o.b) + 0x44) % 0x20: o.b += b'\0'
    at_root = len(o.b)
    o.u(*struct.unpack_from('<4I', s.d, root))
    o.u(nmat); o.p(at_mats); o.u(nv); o.p(at_v); o.u(nv); o.p(at_p); o.u(nnode, depth); o.p(at_nodes); o.u(npal, len(sets)); o.p(at_s); o.u(s.u(root + 0x40))
    start = len(o.b)
    for at, off in vdata: struct.pack_into('>I', o.b, at, start + off)
    o.b += region
    o.align()
    o.b[:4] = b'NYR\0'
    struct.pack_into('<I', o.b, 4, len(o.b) - 8)
    struct.pack_into('>I', o.b, 8, at_root)
    struct.pack_into('<I', o.b, 0x10, len(region))
    struct.pack_into('>I', o.b, 0x14, start)
    return bytes(o.b), sorted(o.ptrs + [0x14])


# ---------------------------------------------------------------- pictures

def ripp(p):
    """A PSP picture: (8 header numbers, colours as RGBA, indices, bits, kind)"""
    if p[:4] != b'RIPP': raise ValueError('not a PSP picture')
    head = struct.unpack_from('<8H', p, 0x10)
    n = head[1]
    pal = np.frombuffer(p, np.uint8, 4 * n, 0x20).reshape(n, 4)
    kind, w, h, bits = struct.unpack_from('<4H', p, 0x20 + 4 * n)
    ix = np.frombuffer(p, np.uint8, w * h * bits // 8, 0x30 + 4 * n)
    if bits == 4: ix = np.stack([ix & 15, ix >> 4], 1).reshape(-1)
    elif bits != 8: raise ValueError('a picture of %d bits' % bits)
    return head, pal, ix.reshape(h, w), bits, kind


def twice(pal, ix, kinds):
    """The picture twice as large each way: colours blended between neighbours of the same kind (kinds: a colour number -> cloth 0, skin ...), then the nearest of the
    picture's own colours of that kind."""
    h, w = ix.shape
    c = pal.astype(float)
    y = (np.arange(2 * h) + .5) / 2 - .5
    x = (np.arange(2 * w) + .5) / 2 - .5
    y0, x0 = np.floor(y).astype(int), np.floor(x).astype(int)
    fy, fx = y - y0, x - x0
    near = ix[np.repeat(np.arange(h), 2)][:, np.repeat(np.arange(w), 2)]
    kind = kinds[near]
    acc, tot = np.zeros((2 * h, 2 * w, 4)), np.zeros((2 * h, 2 * w))
    for dy in (0, 1):
        for dx in (0, 1):
            j = ix[np.clip(y0 + dy, 0, h - 1)][:, np.clip(x0 + dx, 0, w - 1)]
            q = (fy if dy else 1 - fy)[:, None] * (fx if dx else 1 - fx)[None]
            q = q * (kinds[j] == kind) * (.02 + c[j][..., 3] / 255)
            acc += c[j] * q[..., None]; tot += q
    want = acc / np.maximum(tot, 1e-9)[..., None]
    want[..., 3] = 0
    tot4 = np.zeros((2 * h, 2 * w))                                      # how see-through: blended over all neighbours, so an edge stays where it is
    for dy in (0, 1):
        for dx in (0, 1):
            j = ix[np.clip(y0 + dy, 0, h - 1)][:, np.clip(x0 + dx, 0, w - 1)]
            tot4 += c[j][..., 3] * (fy if dy else 1 - fy)[:, None] * (fx if dx else 1 - fx)[None]
    want[..., 3] = tot4
    out = np.zeros((2 * h, 2 * w), np.uint8)
    used = np.unique(ix)
    for k in np.unique(kinds[used]):
        own = used[kinds[used] == k]
        at = np.nonzero(kind == k)
        if not len(at[0]): continue
        d = ((want[at][:, None, :] - c[own][None]) * np.array([1, 1, 1, 1.5])) ** 2
        out[at] = own[d.sum(2).argmin(1)]
    return out


def picture(p, cast=False):
    """PSPI's RIPP -> the beta's RIZN, twice the size each way"""
    head, pal, ix, bits, kind = ripp(p)
    kinds = np.zeros(256, int)
    if bits == 8 and cast: kinds[128:160], kinds[160:192] = 1, 2        # a CAST's: the same in all eight colours, a block for metal, one for skin
    elif bits == 8: kinds[128:192] = 1
    big = twice(pal, ix, kinds)
    h, w = big.shape
    data = big.tobytes() if bits == 8 else (big.reshape(-1, 2)[:, 0] << 4 | big.reshape(-1, 2)[:, 1]).astype(np.uint8).tobytes()
    size = len(data) + 0x10
    o = bytearray(b'RIZN') + struct.pack('>3I', 1, 7, 0) + struct.pack('>8H', *head) + pal[:, ::-1].tobytes()
    o += struct.pack('>6H', kind, w, h, bits, size & 0xFFFF, size >> 16) + bytes(4) + data
    struct.pack_into('>I', o, 12, len(o))
    return bytes(o)
