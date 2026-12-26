"""Finds faults in 360 models (.ynj, and clothes pieces .ynr) that show only when the game draws them (added 2026-12-25, after an enemy was there, could be fought and was not to be seen).
usage: python -I tools/model_check.py <file.nbl | file.ynj | folder> ...      exit 1 = something is wrong
       python -I tools/model_check.py --fix <new folder> <file.nbl | folder> ...   the archives whose index lists are too short, repaired, into a folder of their own (never in place)

Reading a model back isn't enough: while loading, the game WRITES into it (buffers it makes for the GPU, marks). A record laid out too short takes those words from its neighbour.
What is known of the records (sizes from the game's own copying, 825C6590, 825C70E8, and Sega's files; what it writes: 825C6954, 825C6DC8):
  root 0x44 | node 0x90 | material {kind, place} 8, info 0x20, colours 0x50, states 0x40, picture step 0x20 to 0x24, the next one 0x30 on | point list {kind, place} 8, info 0x30 (writes +1C, +20, +28), bones 4 each
  index list {kind, place} 8, info 0x20 (writes +14 and a mark 0x10 in +18) | part 0x28 | group of parts 0x14
The whole model is drawn only when the FIRST point list's kind is 1 (825BC3A0, 825BD0B0)."""
import os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import nbl                                                              # noqa: E402

STEPS = {0: 0, 1: 0, 0x11: 1, 0x12: 2, 0x13: 3, 0x14: 4, 0x15: 5}


def check(d, head=b'NYOB'):
    """The complaints about one model: d = its bytes with the pointers as places in the file."""
    n, out, area = len(d), [], []
    u = lambda o: struct.unpack_from('>I', d, o)[0]
    s = lambda o: struct.unpack_from('>i', d, o)[0]

    def take(o, size, what):
        if o % 4 or o < 0x10 or o + size > n: raise ValueError('%s at %X is not in the file' % (what, o))
        if size: area.append((o, o + size, what))
        return o
    try:
        r = take(u(8), 0x44, 'the root')
        nmat, mats, nv, vs, np_, ps, nn, nodes, npal, nsub, subs = u(r + 16), u(r + 20), u(r + 24), u(r + 28), u(r + 32), u(r + 36), u(r + 40), u(r + 48), u(r + 52), u(r + 56), u(r + 60)
        if not nv: return out                                           # bones only
        take(nodes, 0x90 * nn, 'the nodes'); take(mats, 8 * nmat, 'the material list'); take(vs, 8 * nv, 'the point list table'); take(ps, 8 * np_, 'the index list table'); take(subs, 0x14 * nsub, 'the groups')
        steps = []
        for k in range(nmat):
            kind, i = u(mats + 8 * k), take(u(mats + 8 * k + 4), 0x20, 'material %d' % k)
            if kind not in STEPS: out.append('material %d is of kind %X' % (k, kind))
            take(u(i + 8), 0x50, 'colours of material %d' % k); take(u(i + 12), 0x40, 'states of material %d' % k)
            c = STEPS.get(kind, 0); steps.append([u(u(i + 16) + 0x30 * j) & 0xFFFF for j in range(c)] if c else [])
            if c: t = u(i + 16) + 0x30 * (c - 1); take(u(i + 16), 0x30 * (c - 1) + (0x24 if u(t) & 0x08000000 else 0x20), 'pictures of material %d' % k)      # a step is 0x30 on, but its last words are read only with the marks 0x02, 0x04 and 0x08000000 (825C3D24)
        lists = []
        for k in range(nv):
            kind, i = u(vs + 8 * k), take(u(vs + 8 * k + 4), 0x30, 'point list %d' % k)
            if kind != 1: out.append('point list %d is of kind %d, not 1%s' % (k, kind, ': the game would draw nothing of this model' if not k else ''))
            fmt, lay, stride, count, data, nb, bones = (u(i + 4 * j) for j in range(7))
            for o in (0x1C, 0x20, 0x28):
                if u(i + o): out.append('point list %d: +%X is the game\'s own word and must be 0, it is %X' % (k, o, u(i + o)))
            sets = 2 if lay & 0x200 else 1 if lay & 0x100 else 0
            want = 12 + (12 if lay & 8 else 0) + (12 if lay & 0x10 else 0) + (4 if lay & 0x40 else 0) + 8 * sets
            if fmt >> 16 != sets: out.append('note: point list %d: the format word %X says %d sets of picture places, the points have %d' % (k, fmt, fmt >> 16, sets))
            if bool(fmt & 0x7000) != bool(lay & 8): out.append('point list %d: format %X and layout %X do not agree on the weights' % (k, fmt, lay))
            if not lay & ~0x35A and want != stride: out.append('point list %d: a point is %d bytes, its layout %X makes %d' % (k, stride, lay, want))
            take(data, stride * count, 'points of list %d' % k)
            if nb:
                take(bones, 4 * nb, 'bones of list %d' % k); b = [u(bones + 4 * j) for j in range(nb)]
                if any(x >= npal for x in b): out.append('point list %d uses bone matrix %d, the model has %d' % (k, max(b), npal))
            if lay & 8 and not 1 <= nb <= 32: out.append('point list %d has weights and %d bones' % (k, nb))
            lists.append((count, sets))
        ends = []
        for k in range(np_):
            kind, i = u(ps + 8 * k), take(u(ps + 8 * k + 4), 0x20, 'index list %d' % k)
            if kind != 1: out.append('index list %d is of kind %d, not 1' % (k, kind))
            if u(i + 0x14) or u(i + 0x18): out.append('index list %d: +14 and +18 are the game\'s own words and must be 0, they are %X and %X' % (k, u(i + 0x14), u(i + 0x18)))
            ni, ns, ln, ix = u(i + 4), u(i + 8), u(i + 12), u(i + 16)
            take(ln, 0, ''); take(ix, 0, ''); area.append((ln, ln + 2 * ns, 'strip lengths %d' % k)); area.append((ix, ix + 2 * ni, 'indices %d' % k))
            if sum(struct.unpack_from('>%dH' % ns, d, ln)) != ni: out.append('index list %d: its strips do not add up to its %d indices' % (k, ni))
            ends.append(max(struct.unpack_from('>%dH' % ni, d, ix)) if ni else -1)
        for k in range(nsub):
            a = subs + 0x14 * k; take(u(a + 8), 0x28 * u(a + 4), 'parts of group %d' % k)
            if u(a + 12): take(u(a + 16), 4 * u(a + 12), 'pictures of group %d' % k)
            for j in range(u(a + 4)):
                q = u(a + 8) + 0x28 * j; node, mtx, m, v, p = (s(q + 16 + 4 * i) for i in range(5)); w = 'part %d of group %d' % (j, k)
                if not 0 <= m < nmat or not 0 <= v < nv or not 0 <= p < np_ or not -1 <= node < nn or not -1 <= mtx < max(npal, 1): out.append('%s names a material, list, node or matrix that is not there' % w); continue
                if ends[p] >= lists[v][0]: out.append('%s: index %d, but its list has %d points' % (w, ends[p], lists[v][0]))
                if any(x & 0x200 and not x & 0x2000 for x in steps[m]) and lists[v][1] < 2 and len(steps[m]) == 3 and not any(x & 0x2000 for x in steps[m]): out.append('%s: its material wants a second set of picture places, its points have %d' % (w, lists[v][1]))
    except (ValueError, struct.error, IndexError) as e:
        return out + [str(e)]
    area.sort(); top = (0, 0, '')
    for a in area:
        if a[0] < top[1] and not (a[0] == top[0] and a[1] == top[1] or same(a[2], top[2])): out.append('%s (%X-%X) and %s (%X-%X) lie over each other: what the game writes into one changes the other' % (top[2], top[0], top[1], a[2], a[0], a[1]))
        if a[1] > top[1]: top = a
    return out


def same(a, b):
    """Records that may be shared: colours, states and pictures of materials."""
    k = lambda x: x.split(' of ')[0]
    return k(a) == k(b) and k(a) in ('colours', 'states', 'pictures', 'bones')


def short(d, at):
    """The index list records (their places) that are shorter than 0x20: something else that is pointed at begins inside them, or the file ends there."""
    u = lambda o: struct.unpack_from('>I', d, o)[0]; r = u(8); ends = sorted({u(x) for x in at} | {len(d)}); out = []
    if not u(r + 24): return out
    for k in range(u(r + 32)):
        i = u(u(r + 36) + 8 * k + 4)
        if any(i < e < i + 0x20 for e in ends): out.append(i)
    return out


def repair(d, at):
    """The model with its short index list records made whole: (bytes, places of its pointers). Zeros go in behind each, 0x10 at a time and 0x20 in all, so everything keeps its alignment; only pointers change besides."""
    u = lambda o: struct.unpack_from('>I', d, o)[0]; bad = sorted(set(short(d, at)))
    if not bad: return d, list(at)
    put = [(i + 0x18, 0x10) for i in bad]
    if len(put) % 2: put[-1] = (put[-1][0], 0x20)
    ends = {u(x) for x in at}
    for i in bad:
        if any(i < e < i + 0x18 for e in ends) or any(u(i + o) for o in (0x14,)): raise ValueError('the record at %X is not of the kind this repairs' % i)
    new = lambda o: o + sum(n for p, n in put if p <= o); out, last = bytearray(), 0
    for p, n in put: out += d[last:p] + bytes(n); last = p
    out += d[last:]; places = sorted(new(x) for x in at)
    for x in set(at) | {8}: struct.pack_into('>I', out, new(x), new(u(x)))
    if len(d) - 8 == struct.unpack_from('<I', d, 4)[0]: struct.pack_into('<I', out, 4, len(out) - 8)
    elif len(d) - 8 == u(4): struct.pack_into('>I', out, 4, len(out) - 8)
    else: raise ValueError('the size in the head is not the file\'s')
    return bytes(out), places


def is_model(name, d): return name.endswith('.ynj') or name.endswith('_res_00.ynr') and d[:4] == b'NYR\0'


def models(path):
    d = open(path, 'rb').read()
    if d[:4] in (b'NYOB', b'NYR\0'): return [(os.path.basename(path), d)]
    if d[:4] != b'NMLB': return []
    a, r = nbl.part(d), []
    for f in a['files']:
        b = bytearray(a['body'][f['pos']:f['pos'] + f['size']])
        if not is_model(f['name'], b): continue
        for x in a['ptrs'][f['ppos'] // 4:(f['ppos'] + f['psize']) // 4]: struct.pack_into('>I', b, x - f['pos'], struct.unpack_from('>I', b, x - f['pos'])[0] - f['pos'])
        r.append((f['name'], bytes(b)))
    return r


def fix(out, files):
    import pspi_enemies as E                                            # the archive writer
    os.makedirs(out)
    for p in files:
        d = open(p, 'rb').read()
        if d[:4] != b'NMLB': continue
        new = {}
        for ident, name, b, at, sub in E.unpack(d)[0]:
            if is_model(name, b) and short(b, at): new[name] = repair(b, at)
        if not new: continue
        o = E.replace_in(d, new); open(os.path.join(out, os.path.basename(p)), 'wb').write(o); print('%s: %s' % (os.path.basename(p), ', '.join(new)))


def main():
    if sys.argv[1:2] == ['--fix']:
        files = []
        for p in sys.argv[3:]: files += [os.path.join(p, f) for f in sorted(os.listdir(p))] if os.path.isdir(p) else [p]
        fix(sys.argv[2], files); sys.argv[1:] = [sys.argv[2]]
    files, bad, n, notes = [], 0, 0, 0
    for p in sys.argv[1:]: files += [os.path.join(p, f) for f in sorted(os.listdir(p))] if os.path.isdir(p) else [p]
    if not files: raise SystemExit(__doc__)
    for p in files:
        for name, d in models(p):
            n += 1; c = check(d)
            notes += any(x.startswith('note') for x in c); c = [x for x in c if not x.startswith('note')]
            if c: bad += 1; print('%s %s: %d faults' % (os.path.basename(p), name, len(c))); [print('   ' + x) for x in c[:6]]
    print('MODELS: %d checked, %s%s' % (n, '%d with faults' % bad if bad else 'no fault found', '; %d whose format word names a set of picture places their points lack (Sega never does, no harm known)' % notes if notes else '')); sys.exit(1 if bad else 0)


if __name__ == '__main__': main()
