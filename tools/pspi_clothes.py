"""Phantasy Star Portable 2 Infinity's clothes in the beta (added 2026-12-25: 'theres also new clothes from pspi that are usually drops, lets set those up').
Dev tool, never shipped. Which outfits: sheets/pspi_clothes.json.

usage: python -I -X utf8 tools/pspi_clothes.py make  <folder>    reads the player's own ENGLISH disc: <folder>/pieces/*.nbl (the models) and outfits.json
       python -I -X utf8 tools/pspi_clothes.py release <folder> <version>   copies a made folder to E:/PSU backups/pspclothes-release/<version>, once; the game is only ever
                                                                            filled from there
       python -I -X utf8 tools/pspi_clothes.py check <folder> [--data <DATA>] [--dev <dev>]     says what is in and what go would do; changes nothing
       python -I -X utf8 tools/pspi_clothes.py go    <folder> [--data ..] [--dev ..] [--locked] [--all]  adds what is missing to the game files as they are now
       python -I -X utf8 tools/pspi_clothes.py undo  <folder> [--data ..] [--dev ..] [--locked]  takes out only what go put in
       python -I -X utf8 tools/pspi_clothes.py sheets                       the outfits' rows in this checkout's sheets (then tools/gen.py, build the server)
<folder> is not in the repo: its models are Sega's. --data / --dev: another DATA or dev folder (a test copy). --locked: the caller holds items/APPLY.lock and parts.lock.

An outfit is one code 09 06 NN 00: NN = the row's position in type 6's list, the same position the disc has it at (the beta's 17 rows are the disc's first 17), so the
order of importing never matters and nobody's clothes ever change. Positions between that no outfit uses yet hold the beta's own 'Dummy' row (09060900's: number 900);
a later run may put an outfit there, and only there. Rows of other tools are never changed: when one stands where an outfit belongs, go stops before writing.
What go adds: three pieces an outfit at the end of xf_PlyDrawResParts.afs; their records in partsinfo.ynr of ga_tbl.nbl and ga_PlyMakeCommon.nbl (sorted by id,
823DC928 is a binary search); the rows in itemSuitParam.ynr (the disc's first 5 and bytes 6-10: the beta's rows of every shared outfit are exactly that); rarity
(itemCommonInfo), price (item00ValueData), name (ItemCostumeText group 5, AE/F/G) and explanation (xf_ItemExplaneTex_AE/F/G: the group goes to the end of the archive
once, 146 entries long as the disc's, below the 0x1200 the game patch allows; the game uses entry = group's first + NN).
The game's patch must allow that many explanations and its server must know the outfits: check says so plainly, and go refuses the real game without them.
Each file it changes is kept as found in DATA/PSPI clothes backup; undo gives those very bytes back when nobody wrote the file since, else it cuts out its own rows (tools/room_ticket.py and tools/disc_item.py work the same way, so any order of installing and undoing is fine)."""
import hashlib, json, os, re, shutil, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nbl                                  # noqa: E402
import pc_items as P                        # noqa: E402
import item_explain as X                    # noqa: E402

TAG = 'tools/pspi_clothes.py'
KEPT = 'PSPI clothes backup'
AFS, TBL, MAKE = 'xf_PlyDrawResParts.afs', 'ga_tbl.nbl', 'ga_PlyMakeCommon.nbl'
EXPL = [n for _, n in X.LANGS]
FILES = [AFS, TBL, MAKE, P.PARAM, P.TEXT, P.lang_text('F'), P.lang_text('G'), P.SHOP] + EXPL
GAME_DATA = P.GAME + '/content/0000000000000000/534507E9/00080000/273E47091D5AA1211C9D63C11D5BC4FCC0DE7D7553/DATA'
KIND = ('upper', 'lower', 'shoes')
# what tools/pspi_cast.py sets to its own (the same work for the CAST sets, type 0A)
TYPE, TABLE, SCRIPT = '09', 'itemSuitParam', 'pspi_clothes'
GROUP, TEXTS, OLD_ROWS = 6, 146, 17         # type 6 = whole outfits; the disc's list; the rows the game had before
TXT, OLD_LINES = 5, 17                      # its group in ItemCostumeText and in the explanations; the lines (entries) that group had before
STRETCH = '09069400'                        # the last number the rarity table gets at once: the disc's list and whole words
ENTRY, WHAT = 174, 'outfits'                # the explanations in the disc's xf_ItemExplaneTexPSP_J.pac
DEV_KIND = 'Clothes'                        # the dev lists' folder and category
MODEL = r'00\d00'                           # numbers of beta pieces whose packs are followed
EMPTY = bytes.fromhex('0384600011ce00000000')      # the beta's own 'Dummy' row at 09060900
LIST_K = P.EXPLAIN_LISTS.index('ItemCostumeText_AE.bin')
RELEASES = 'E:/PSU backups/pspclothes-release'
PATCH = {0x8271865C: 0x1200, 0x82718668: 0x1200, 0x82718674: 0x1200, 0x821DAA58: 0x38A01200}      # rows items-explain-* of sheets/game_patch.json
SHEET = os.path.join(HERE, '..', 'sheets', 'pspi_clothes.json')


def Be(d, o): return struct.unpack_from('>I', d, o)[0]
def pbe(b, o, v): struct.pack_into('>I', b, o, v & 0xFFFFFFFF)
def sha(b): return hashlib.sha256(b).hexdigest()
def outfits(): return [r for r in json.load(open(SHEET, encoding='utf-8'))['rows'] if r['install']]
def code_of(r): return TYPE + '06%02x00' % r['position']
def pieces_of(r): return ['%s_%s_%05d' % ('f' if r['sex'] == 'female' else 'm', k, r['number'] * 100) for k in KIND]
def id_of(r, k): return k << 24 | (0x100000 if r['sex'] == 'female' else 0) | r['number'] << 8


# ---------------------------------------------------------------- packs: read, lay out again, write as the game's own (keyed, PRS)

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


def read(d):
    """A pack: {'head', 'entries': [{'lead', 'name', 'nums', 'sub'}], 'body', 'ptrs', 'end', 'key'}"""
    hdr, n, unc, comp, plen, key = struct.unpack_from('>6I', d, 8)
    bf = nbl.Blew(key) if key else None
    ents = []
    for i in range(n):
        e = 0x30 + 0x60 * i
        mid = bf.block(d[e + 16:e + 0x40]) if bf else d[e + 16:e + 0x40]
        ents.append({'lead': d[e:e + 16], 'name': mid[:0x20], 'nums': list(struct.unpack('>4I', mid[0x20:0x30])), 'sub': bytearray(d[e + 0x40:e + 0x60])})
    at, size = P.up(hdr, 0x800), comp or unc
    raw = d[at:at + size]
    if bf: raw = bf.block(raw, len(raw) & ~7)
    body = nbl.prs(raw, unc) if comp else raw
    end = P.up(at + size, 0x800)
    ptrs = list(struct.unpack_from('>%dI' % (plen // 4), d, end)) if plen else []
    return {'head': d[:0x30], 'entries': ents, 'body': bytes(body), 'ptrs': ptrs, 'end': P.up(end + plen, 0x800) if plen else end, 'key': key}


def name(e): return e['name'].split(b'\0')[0].decode('ascii')


def files(p):
    """[(name, bytes with file offsets as pointers, [pointer places])]"""
    out = []
    for e in p['entries']:
        pos, size, ps, pl = e['nums']
        b, offs = bytearray(p['body'][pos:pos + size]), []
        for k in range(pl // 4):
            at = p['ptrs'][ps // 4 + k] - pos
            pbe(b, at, Be(b, at) - pos); offs.append(at)
        out.append((name(e), bytes(b), offs))
    return out


def write_pack(p, new, rename=None):
    """The pack with new files {name: (bytes, pointer places)} in the places of the old ones, its names through rename; keyed and packed as the game's own."""
    body, ptrs = bytearray(), []
    ents = []
    for e, (nm, b, offs) in zip(p['entries'], files(p)):
        if nm in new: b, offs = new[nm]
        pos, b = len(body), bytearray(b)
        for at in offs: pbe(b, at, Be(b, at) + pos)
        ps = len(ptrs) * 4
        ptrs += [pos + at for at in offs]
        body += b; body += bytes(P.up(len(body), 0x20) - len(body))
        sub = bytearray(e['sub'])
        if sub[:4] == b'NYIF': struct.pack_into('>3I', sub, 16, len(b), len(b) + 0x20, P.up(len(offs) * 4 + 0x10, 0x10))
        ents.append((e['lead'], (rename(nm) if rename else nm).encode('ascii').ljust(0x20, b'\0'), [pos, len(b), ps, len(offs) * 4], sub))
    body = bytes(body)
    comp, key, n = prs_pack(body), p['key'], len(ents)
    if nbl.prs(comp, len(body)) != body: raise SystemExit('a pack does not read back')
    bf = nbl.Blew(key) if key else None

    def enc(b, size):
        o = bytearray(b)
        if bf:
            for i in range(0, size - 7, 8): struct.pack_into('>II', o, i, *bf.enc(*struct.unpack_from('>II', b, i)))
        return bytes(o)
    hdr = 0x30 + 0x60 * n
    o = bytearray(P.up(hdr, 0x800))
    o[:0x30] = p['head'][:0x30]
    struct.pack_into('>H', o, 6, sum(len(x[1].split(b'\0')[0]) + 1 for x in ents))      # room for every name (tools/pack_check.py)
    struct.pack_into('>6I', o, 8, hdr, n, len(body), len(comp), len(ptrs) * 4, key)
    for i, (lead, nm, nums, sub) in enumerate(ents):
        at = 0x30 + 0x60 * i
        lead = bytearray(lead)
        lead[4:8] = struct.pack('<I', 0x60 if i < n - 1 else 0)      # the step to the next entry; a 0 before the last froze the loader (2026-12-22)
        o[at:at + 0x60] = bytes(lead) + enc(nm + struct.pack('>4I', *nums), 0x30) + bytes(sub)
    c = enc(comp, len(comp) & ~7)
    o += c; o += bytes(P.up(len(c), 0x800) - len(c))
    if ptrs:
        t = struct.pack('>%dI' % len(ptrs), *ptrs)
        o += t + bytes(P.up(len(t), 0x800) - len(t))
    return bytes(o)


# ---------------------------------------------------------------- the disc

def make(folder):
    """Everything go needs, from the disc and one of the game's own pieces a kind (for the pack's shape: its names, key and file list)."""
    sys.path.insert(0, os.path.expanduser('~/psu-work/pspclothes'))
    import pspi_clothes_shape as S          # first: the disc readers put other checkouts' tools on the path
    import pac, plist, pickle
    os.makedirs(os.path.join(folder, 'pieces'), exist_ok=True)
    disc = {(r['t'], r['pos']): r for r in plist.table() if r['typ'].lower() == TYPE}
    where, flag0 = pac.pieces(), {}
    d = open(os.path.join(P.DATA, AFS), 'rb').read()
    ents, names = P.read_afs(d)
    names = P.afs_names(names, len(ents))
    explain = pickle.load(open(os.path.expanduser('~/psu-work/pspclothes/pspi/explain.pkl'), 'rb'))[ENTRY]
    out, done = [], {o['code']: o for o in P.read_json(os.path.join(folder, 'outfits.json'), [])}
    for r in outfits():
        if code_of(r) in done and '--again' not in sys.argv:                  # made before: only what the sheet says about it can differ
            out.append(dict(done[code_of(r)], sheet=r)); continue
        x = disc[6, r['position']]
        row = bytes.fromhex(x['row'])
        if x['name'] != r['name'] or x['n'] != r['number'] or {'F': 'female', 'M': 'male'}[x['sex']] != r['sex']:
            raise SystemExit('%s: the disc has %s %d %s at %d' % (r['name'], x['name'], x['n'], x['sex'], r['position']))
        bank = 0x20 if row[5] & 0x80 else 0
        made, disc3 = [], []
        for k in range(3):
            slot, flags = where[k + bank, int(r['sex'] == 'female'), r['number']]
            got, _ = pac.files('xf_PlyDrawResParts2.pac', slot)
            disc3.append((got, flags, next(f for n, f in got.items() if n.endswith('a.unr'))))
        full = [S.lists(f.d, f.pos, f.ptrs) for _, _, f in disc3]
        whole = disc3[max(range(3), key=lambda k: full[k])][2] if sum(map(bool, full)) == 1 else None      # all in one piece
        parts = S.shared(whole.d, whole.pos, whole.ptrs, [sum(len(S.picture(got[n].d, True)) for n in got if n.endswith('.bin')) for got, _, _ in disc3] if TYPE == '0a' else None) if whole else None
        if parts is None and not all(full): raise SystemExit(r['name'] + ': one empty piece, not two: not known')
        for k, piece in enumerate(pieces_of(r)):
            got, flags, shape = disc3[k]
            if parts: shape = whole
            pics = [got[n].d for n in sorted(got) if n.endswith('.bin')]
            y, ptrs = S.shape(shape.d, shape.pos, shape.ptrs, parts and parts[k])
            if (k, len(pics)) not in flag0:                                      # a beta piece of this kind with as many pictures: its pack is followed
                for i, n in enumerate(names):
                    if re.match(r'[mf]_%s_%s\.nbl' % (KIND[k], MODEL), n):
                        p = read(d[ents[i][0]:ents[i][0] + ents[i][1]])
                        if len(p['entries']) == len(pics) + 2 and p['key']: flag0[k, len(pics)] = (n[:-4], p); break
            old, p = flag0[k, len(pics)]
            new = {old + '_res_00.ynr': (y, ptrs)}
            for i, b in enumerate(pics): new[old + '_res_%02d.bin' % (i + 1)] = (S.picture(b, TYPE == '0a'), [])
            rel = 'nbl_%s_filelist.rel' % old
            for n, b, o in files(p):
                if n == rel: new[rel] = (b.replace(old.encode(), piece.encode()), o)
                elif n not in new: raise SystemExit('%s: a file this does not know: %s' % (old, n))
            b = write_pack(p, new, lambda n: n.replace(old, piece))
            back = {n: (v, o) for n, v, o in files(read(b))}
            for n, v in new.items():
                w = back[n.replace(old, piece)]
                if w[0] != v[0] or sorted(w[1]) != sorted(v[1]): raise SystemExit(piece + ': reads back differently')
            open(os.path.join(folder, 'pieces', piece + '.nbl'), 'wb').write(b)
            made.append({'piece': piece, 'id': '%08x' % id_of(r, k), 'flags': '%08x' % beta_flags(flags), 'sum': sha(b), 'size': len(b), 'body': len(read(b)['body'])})
            print(piece, len(b), 'flags', '%08x -> %08x' % (flags, beta_flags(flags)))
        out.append({'code': code_of(r), 'name': r['name'], 'row': (struct.pack('>H', x['n']) + row[2:5] + row[6:11]).hex(), 'explain': explain[r['position']], 'sheet': r, 'pieces': made})
    json.dump(out, open(os.path.join(folder, 'outfits.json'), 'w', encoding='utf-8'), indent=1, ensure_ascii=False)
    print(len(out), WHAT, 'made in', folder)


def beta_flags(v):
    """partsinfo flags, by the 405 clothes and CAST pieces both games have: the low 12 bits are the same (sex, races, CAST ...); the PSP's bit 19 is the
    beta's 18, its 23, 26 and 27 the beta's 24, 27 and 28; its 31 (every body piece of its own kind) and 21 (a whole outfit) have no beta bit.
    Its 28-30 stand only on outfits with a head of their own, which neither game shares: not known, so refused."""
    if v & ~0x8CA80FFF: raise SystemExit('piece flags this does not know: %08x' % v)
    f = v & 0xFFF
    for psp, beta in ((19, 18), (23, 24), (26, 27), (27, 28)):
        if v >> psp & 1: f |= 1 << beta
    return f


# ---------------------------------------------------------------- the game's files

def afs_read(d):
    ents, names = P.read_afs(d)
    return [d[o:o + s] for o, s in ents], [names[i * 0x30:i * 0x30 + 0x30] for i in range(len(ents))]


def afs_write(first, datas, rows):
    n = len(datas)
    pos = P.up(8 + 8 * (n + 1), 0x800)
    offs = []
    for b in datas: offs.append(pos); pos = P.up(pos + len(b), 0x800)
    o = bytearray(P.up(pos + 0x30 * n, 0x800))
    o[:8] = first[:4] + struct.pack('<I', n)
    for i, b in enumerate(datas):
        struct.pack_into('<II', o, 8 + 8 * i, offs[i], len(b)); o[offs[i]:offs[i] + len(b)] = b
    struct.pack_into('<II', o, 8 + 8 * n, pos, 0x30 * n)
    o[pos:pos + 0x30 * n] = b''.join(rows)
    return bytes(o)


def afs_name(row): return row[:32].split(b'\0')[0].decode()


def info_read(d):
    root = Be(d, 8)
    arr, n, out = Be(d, root), Be(d, root + 4), []
    for i in range(n):
        a, np, slot, flags = struct.unpack_from('>4I', d, arr + 16 * i)
        out.append((a, d[np:d.index(b'\0', np)].decode(), slot, flags, np))
    return root, arr, out


def info_write(d, recs):
    """partsinfo.ynr with these records [(id, name, slot, flags, place of the name or None)]: names there stay where they are, new ones behind them."""
    root, arr, _ = info_read(d)
    names, rows = bytearray(d[0x10:arr]), []
    for a, nm, slot, flags, np in sorted(recs, key=lambda r: r[0]):
        if np is None:
            np = 0x10 + len(names)
            b = nm.encode('ascii') + b'\0'
            names += b + bytes(-len(b) % 4)
        rows.append((a, np, slot, flags))
    arr2 = 0x10 + len(names)
    root2 = arr2 + 16 * len(rows)
    o = bytearray(d[:0x10]) + names + b''.join(struct.pack('>4I', *r) for r in rows) + d[root:]
    pbe(o, root2, arr2); pbe(o, root2 + 4, len(rows)); pbe(o, 8, root2)
    o[4:8] = struct.pack('<I', len(o) - 8)
    return bytes(o), [arr2 + 16 * i + 4 for i in range(len(rows))] + [root2]


def info_of(raw): return next((b, o) for n, b, o in files(read(raw)) if n == 'partsinfo.ynr')


def info_pack(raw, new):
    """The pack with another partsinfo; everything else in it, and the picture part behind it, as it was."""
    p = read(raw)
    was = {n: (b, o) for n, b, o in files(p)}
    w = write_pack(p, {'partsinfo.ynr': new})
    back = {n: (b, o) for n, b, o in files(read(w))}
    for n in was:
        if back[n] != ((new[0], new[1]) if n == 'partsinfo.ynr' else was[n]) and (back[n][0], sorted(back[n][1])) != ((new[0], sorted(new[1])) if n == 'partsinfo.ynr' else (was[n][0], sorted(was[n][1]))):
            raise SystemExit('a file of the pack would change: ' + n)
    return w + raw[p['end']:]


class Game:
    """The files as they are now; new[...] what they will be."""
    def __init__(self, data):
        self.data = data
        self.raw = {n: open(os.path.join(data, n), 'rb').read() for n in FILES}
        self.new = {}
        self.param = P.read_nbl(os.path.join(data, P.PARAM))
        self.suit = P.by_name(self.param, TABLE)
        self.common = P.Common(P.by_name(self.param, 'itemCommonInfo'))
        self.index = X.Index(P.by_name(self.param, 'itemExplaneIndex'))
        self.at, self.values = P.value_file(self.raw[P.SHOP])
        self.texts = {l: P.read_nbl(os.path.join(data, P.lang_text(l) if l != 'AE' else P.TEXT)) for l in ('AE', 'F', 'G')}

    def rows(self, group=GROUP):
        n, at = P.groups_rows(self.suit, group)
        return [bytes(self.suit.d[at + 10 * i:at + 10 * i + 10]) for i in range(n)]

    def lines(self, l):
        f = next(f for f in self.texts[l] if f.name == 'ItemCostumeText_%s.bin' % l)
        return f, P.text_groups(bytes(f.d))

    def explain(self):
        return {n: X.afs_parts(self.raw[n]) for n in EXPL}


def state(data): return P.read_json(os.path.join(data, KEPT, 'made.json'), {})


def wanted(folder):
    """The outfits of a made folder, as they were when it was made: later edits of the sheet don't change a release."""
    w = json.load(open(os.path.join(folder, 'outfits.json'), encoding='utf-8'))
    for o in w:
        for p in o['pieces']:
            b = open(os.path.join(folder, 'pieces', p['piece'] + '.nbl'), 'rb').read()
            if sha(b) != p['sum']: raise SystemExit(p['piece'] + '.nbl is not the one make wrote')
            p['bytes'] = b
    return w


def release(folder, version):
    """A made folder copied once to where the game is filled from; never written again."""
    to = os.path.join(RELEASES, version)
    if os.path.exists(to): raise SystemExit(to + ' is there already: a release is never changed, take a new version')
    want = wanted(folder)
    sheet = {code_of(r): r for r in outfits()}
    if {o['code']: o['sheet'] for o in want} != sheet: raise SystemExit('the folder is not what sheets/%s.json says now: run make again' % SCRIPT)
    os.makedirs(os.path.join(to, 'pieces'))
    for o in want:
        for p in o['pieces']:
            with open(os.path.join(to, 'pieces', p['piece'] + '.nbl'), 'wb') as f: f.write(p['bytes'])
    shutil.copyfile(os.path.join(folder, 'outfits.json'), os.path.join(to, 'outfits.json'))
    with open(os.path.join(to, 'release.json'), 'w') as f: json.dump({'version': version, 'server': version.split('-')[0], 'patch': {'%08X' % a: '%08X' % v for a, v in PATCH.items()}, 'outfits': len(want)}, f, indent=1)
    wanted(to)
    print(len(want), WHAT, 'in', to)


def is_game(data): return os.path.normcase(os.path.abspath(data)) == os.path.normcase(os.path.abspath(GAME_DATA))


def lacks(folder, want, game):
    """What the game folder lacks for these files, in plain words: the release, the patch, the server."""
    out, p = [], os.path.join(folder, 'release.json')
    if not os.path.exists(p): return ['these files are not a release (%s/<version>): the game is not filled from here' % RELEASES]
    rel = json.load(open(p))
    patch = os.path.join(game, 'patches', '534507E9 - PSU Private Server.patch.toml')
    t = open(patch, encoding='utf-8').read() if os.path.exists(patch) else ''
    have = {int(a, 16): int(v, 16) for a, v in re.findall(r'^\s*address = 0x([0-9A-Fa-f]+)\s*\n\s*value = 0x([0-9A-Fa-f]+)', t, re.M)}
    miss = [a for a, v in rel['patch'].items() if have.get(int(a, 16)) != int(v, 16)]
    if miss: out.append('the GAME PATCH installed is not one these files fit: it must let the game read 4608 explanations (rows items-explain-*, missing at %s)' % ', '.join(miss))
    exe = os.path.join(game, 'psu-private-server', 'PSUPrivateServer.exe')
    b = open(exe, 'rb').read() if os.path.exists(exe) else b''
    m = re.search('PSU Private Server '.encode('utf-16-le') + b'((?:[0-9.]\0)+)', b)
    ver = m.group(1).decode('utf-16-le') if m else 'none'
    num = lambda v: tuple(int(x) for x in v.split('.')) if re.fullmatch(r'[0-9.]+', v) else (0,)
    unknown = [o['name'] for o in want if b' ' + struct.pack('<I', int(o['code'], 16)) not in b]      # ldc.i4 <code>: its row in the server's own clothes list
    if num(ver) < num(rel['server']) or unknown:
        out.append('the SERVER installed is %s, these files need %s: %s' % (ver, rel['server'], '%d of %d %s are not in it, nobody could wear them' % (len(unknown), len(want), WHAT) if unknown else 'an older one'))
    return out


def add(g, want):
    """What is missing, into g.new; the report. Stops before anything is written when something else stands in the way."""
    rep = []
    # the pieces and their records
    info = {n: info_of(g.raw[n]) for n in (TBL, MAKE)}
    recs = {n: info_read(b)[2] for n, (b, _) in info.items()}
    if {r[:4] for r in recs[TBL]} != {r[:4] for r in recs[MAKE]}:
        raise SystemExit('partsinfo differs between ga_tbl and ga_PlyMakeCommon: run tools/reapply_after_roll.py first; nothing changed')
    datas, rows = afs_read(g.raw[AFS])
    slots = {afs_name(r): i for i, r in enumerate(rows)}
    have = {r[0]: r for r in recs[MAKE]}
    grown, changed = [], False
    for o in want:
        for p in o['pieces']:
            nm, a = p['piece'] + '.nbl', int(p['id'], 16)
            if nm not in slots:
                row = bytearray(rows[0]); row[:32] = nm.encode().ljust(32, b'\0'); row[0x2C:0x30] = struct.pack('<I', len(p['bytes']))
                slots[nm] = len(datas); datas.append(p['bytes']); rows.append(bytes(row)); changed = True
                rep.append('%s: model, entry %d of %s' % (p['piece'], slots[nm], AFS))
            elif datas[slots[nm]] != p['bytes']:
                if nm not in state(g.data).get('pieces', []): raise SystemExit(nm + ' is in the game already and is another model; nothing changed')
                datas[slots[nm]] = p['bytes']; row = bytearray(rows[slots[nm]]); row[0x2C:0x30] = struct.pack('<I', len(p['bytes'])); rows[slots[nm]] = bytes(row); changed = True
                rep.append(p['piece'] + ': model renewed')
            if a in have:
                if have[a][1:4] != (nm, slots[nm], int(p['flags'], 16)): raise SystemExit('partsinfo has another record for %s: %r; nothing changed' % (p['piece'], have[a]))
            else: grown.append((a, nm, slots[nm], int(p['flags'], 16), None))
    if changed: g.new[AFS] = afs_write(g.raw[AFS], datas, rows)
    if grown:
        rep.append('partsinfo: %d records, %d now (both copies)' % (len(grown), len(recs[MAKE]) + len(grown)))
        for n in (TBL, MAKE): g.new[n] = info_pack(g.raw[n], info_write(info[n][0], recs[n] + grown))
    # the rows
    rows6 = g.rows()
    top = max(o['sheet']['position'] for o in want)
    top += (top + 1 - OLD_ROWS) & 1                                    # an even number of new rows: whole words, so taking them out leaves nothing
    if len(rows6) < OLD_ROWS: raise SystemExit('type 6 has %d rows, not the %d this builds on; nothing changed' % (len(rows6), OLD_ROWS))
    if len(rows6) <= top:
        P.groups_add(g.suit, GROUP, {i: EMPTY for i in range(len(rows6), top + 1)}, 10)
        rep.append('%s type 6: %d -> %d rows' % (TABLE, len(rows6), top + 1))
        rows6 = g.rows()
    n, at = P.groups_rows(g.suit, GROUP)
    for o in want:
        i, row = o['sheet']['position'], bytes.fromhex(o['row'])
        if rows6[i] == row: continue
        if rows6[i] != EMPTY: raise SystemExit('type 6 row %d (%s) is taken by another item: %s; nothing changed' % (i, o['name'], rows6[i].hex()))
        g.suit.d[at + 10 * i:at + 10 * i + 10] = row
        rep.append('%s %s: row %s' % (o['code'], o['name'], o['row']))
    # rarity, price
    if g.common.get(STRETCH) is None: g.common.extend(STRETCH, {})
    for o in want:
        c, r = o['code'], o['sheet']['rarity']
        if g.common.get(c) is None:
            g.common.extend(c, {int(c[4:6], 16): r}); rep.append('%s: rarity %d' % (c, r))
        elif g.common.get(c) == 0xC0: g.common.set(c, r); rep.append('%s: rarity %d' % (c, r))
        if P.value_put(g.values, c, o['sheet']['price']): rep.append('%s: price %d' % (c, o['sheet']['price']))
    # names: the disc's English in all three (it has no French or German)
    for l in ('AE', 'F', 'G'):
        f, gs = g.lines(l)
        for o in want:
            i, line = o['sheet']['position'], gs[TXT]
            while len(line) <= i: line.append('')
            if line[i] not in ('', o['name']): raise SystemExit('%s: line %d of the outfit names is %r; nothing changed' % (l, i, line[i]))
            if line[i] != o['name']: line[i] = o['name']; rep.append('%s: name (%s)' % (o['code'], l))
        d = P.text_write(bytes(f.d), gs)
        if P.text_groups(bytes(d)) != gs: raise SystemExit('the names do not read back')
        f.d = d
    # explanations
    parts, first = g.explain(), g.index.first(LIST_K, TXT)
    count = len(parts[EXPL[0]][0])
    if any(len(d) != count for d, _ in parts.values()): raise SystemExit('the explanation archives differ in length; nothing changed')
    st = state(g.data)
    own = st.get('explain_first')
    if own is None or first != own:                                       # the group as it is, copied to the end, long enough for the disc's list
        size = g.index.size(LIST_K, TXT, count)
        keep = min(size, OLD_LINES)
        if count + TEXTS > X.CAP: raise SystemExit('no room for the explanations: %d entries, %d more, %d allowed; nothing changed' % (count, TEXTS, X.CAP))
        blank = X.entry_bytes('')
        for d, _ in parts.values(): d += [d[first + i] for i in range(keep)] + [blank] * (TEXTS - keep)
        g.explain_was, g.explain_now = first, count
        g.index.set_first(LIST_K, TXT, count)
        rep.append('explanations: the group from entry %d to %d (%d entries)' % (first, count, TEXTS))
        first = count
    dirty = g.index.first(LIST_K, TXT) == count
    for o in want:
        b = X.entry_bytes(o['explain'])
        for n, (d, _) in parts.items():
            e = first + o['sheet']['position']
            if X.entry_text(d[e]) != o['explain']: d[e] = b; dirty = True; rep.append('%s: explanation (%s entry %d)' % (o['code'], n[-6:-4].strip('_'), e))
    if dirty:
        for (l, _), n in zip(X.LANGS, EXPL): g.new[n] = X.afs_build(parts[n][0], parts[n][1], l)
    finish(g)
    return rep


def finish(g):
    """The item tables' packs, only those that changed."""
    was = Game(g.data)
    if P.pack_nbl(g.param) != P.pack_nbl(was.param): g.new[P.PARAM] = P.pack_nbl(g.param)
    for l in g.texts:
        n = P.TEXT if l == 'AE' else P.lang_text(l)
        if P.pack_nbl(g.texts[l]) != P.pack_nbl(was.texts[l]): g.new[n] = P.pack_nbl(g.texts[l])
    if bytes(g.values.d) != bytes(was.values.d):
        o, s = P.read_afs(g.raw[P.SHOP])[0][g.at]
        fs = nbl.part(g.raw[P.SHOP][o:o + s])['files']
        if len(fs) != 1: raise SystemExit('item00ValueData.nbl holds %d files, not 1' % len(fs))
        g.new[P.SHOP] = P.write_afs(g.raw[P.SHOP], {g.at: P.pack_nbl([P.File(fs[0]['name'], g.values.d, g.values.ptrs)])})


def cut(f, at, n):
    """n bytes out of a table file at `at` (P.File.insert the other way round)."""
    if any(at <= p < at + n for p in f.ptrs): raise SystemExit(f.name + ': a pointer sits in the bytes to take out; nothing changed')
    del f.d[at:at + n]
    moved = []
    for p in f.ptrs:
        q = p - n if p >= at + n else p
        if f.u32(q) >= at + n: f.set32(q, f.u32(q) - n)
        moved.append(q)
    f.ptrs = sorted(moved)
    if f.u32(8) >= at + n: f.set32(8, f.u32(8) - n)
    f.d[4:8] = struct.pack('<I', struct.unpack('<I', f.d[4:8])[0] - n)


def take_out(g, st):
    """What go put in, out of files others have written since."""
    rep, codes, pieces = [], st.get('codes', []), set(st.get('pieces', []))
    info = {n: info_of(g.raw[n]) for n in (TBL, MAKE)}
    for n, (b, _) in info.items():
        recs = info_read(b)[2]
        left = [r for r in recs if r[1] not in pieces]
        if len(left) != len(recs): g.new[n] = info_pack(g.raw[n], info_write(b, left)); rep.append('%s: %d records taken out' % (n, len(recs) - len(left)))
    datas, rows = afs_read(g.raw[AFS])
    n0 = len(rows)
    while rows and afs_name(rows[-1]) in pieces: rows.pop(); datas.pop()
    if len(rows) != n0: g.new[AFS] = afs_write(g.raw[AFS], datas, rows); rep.append('%s: %d entries taken off the end' % (AFS, n0 - len(rows)))
    if any(afs_name(r) in pieces for r in rows): rep.append('%s: models with other entries behind them stay (no record names them any more)' % AFS)
    rows6 = g.rows()
    n, at = P.groups_rows(g.suit, GROUP)
    for c in codes:
        i = int(c[4:6], 16)
        if i < n: g.suit.d[at + 10 * i:at + 10 * i + 10] = EMPTY
    k = n
    while k > OLD_ROWS and bytes(g.suit.d[at + 10 * (k - 1):at + 10 * k]) == EMPTY: k -= 1
    if k < n:
        size, less = P.up(10 * n, 4), P.up(10 * k, 4)
        g.suit.d[at + 10 * k:at + less] = bytes(less - 10 * k)
        cut(g.suit, at + less, size - less)
        g.suit.set32(P.groups_table(g.suit, GROUP), k)
        rep.append('%s type 6: %d -> %d rows' % (TABLE, n, k))
    for c in codes:
        if g.common.get(c) not in (None, 0xC0): g.common.set(c, 0xC0)
        slot, key = P.value_slot(g.values, c)
        cnt, vat = g.values.u16(slot), g.values.u32(slot + 4)
        keys = [g.values.u32(vat + 8 * i) for i in range(cnt)]
        if key in keys:
            cut(g.values, vat + 8 * keys.index(key), 8)
            slot, _ = P.value_slot(g.values, c)
            g.values.set16(slot, cnt - 1)
        for l in ('AE', 'F', 'G'):
            f, gs = g.lines(l)
            i = int(c[4:6], 16)
            if i < len(gs[TXT]):
                gs[TXT][i] = ''
                while len(gs[TXT]) > OLD_LINES and gs[TXT][-1] == '': gs[TXT].pop()
                f.d = P.text_write(bytes(f.d), gs)
        rep.append(c + ': rarity, price and name taken out')
    e = g.common.entry(TYPE + '060000')
    bp, _, ng, starts, counts, gs, gc = g.common.groups(e)
    n, at = counts[GROUP - 1], bp + starts[GROUP - 1]
    if n > OLD_ROWS and all(x == 0xC0 for x in g.common.f.d[at + OLD_ROWS:at + n]):
        less = P.up(n - OLD_ROWS, 4)                                   # extend adds whole words
        g.common.f.d[gc + GROUP - 1] = OLD_ROWS
        for i in range(ng):
            if i != GROUP - 1 and starts[i] >= starts[GROUP - 1] + n: g.common.f.set16(gs + 2 * i, starts[i] - less)
        cut(g.common.f, at + OLD_ROWS, less)
        e = g.common.entry(TYPE + '060000')
        g.common.f.set16(e + 4, g.common.span(e))
    first, own = g.index.first(LIST_K, TXT), st.get('explain_first')
    if own is not None and first == own:
        parts = g.explain()
        g.index.set_first(LIST_K, TXT, st['explain_was'])
        count = len(parts[EXPL[0]][0])
        for (l, _), n in zip(X.LANGS, EXPL):
            d, nm = parts[n]
            if count == own + TEXTS: g.new[n] = X.afs_build(d[:own], nm, l)
        rep.append('explanations: the group back at entry %d%s' % (st['explain_was'], '' if count == own + TEXTS else ' (its copy stays, others are behind it)'))
    finish(g)
    return rep


# ---------------------------------------------------------------- the server's lists (the game folder's dev)

def dev_rows(want):
    out = []
    for o in want:
        s = o['sheet']
        out.append({'item': o['code'].upper(), 'name': o['name'], 'category': DEV_KIND, 'type': 'Swimwear', 'price': s['price'], 'sell': sells(s['price']),
                    'from': 'Phantasy Star Portable 2 Infinity (the player\'s English disc); ' + TAG, 'detail': '0' * 48, 'tail': '63' + '0' * 38, 'equip': '0' * 32, 'grindPp': '0' * 20, 'grindAtp': '0' * 20})
    return out


def sells(price): return P.sell_of(7000, price)          # item00ValueData's own rate for clothes: 7000 of 10000


def dev_apply(dev, want, out=False):
    """Imported Items.json, All Items.json and Clothes/Swimwear.json (the dev lists' name for type 6), rows added at the end or taken out."""
    rep = []
    mine = {r['item'].lower(): r for r in dev_rows(want)}
    for f, short in (('Imported Items.json', False), ('All Items.json', True), (DEV_KIND + '/Swimwear.json', True)):
        path = os.path.join(dev, *f.split('/'))
        rows = P.read_json(path, None)
        if rows is None: rep.append(f + ': not there'); continue
        have = {r['item'].lower() for r in rows}
        if out: new = [r for r in rows if r['item'].lower() not in mine]
        else:
            new = list(rows)
            for c, r in mine.items():
                if c in have: continue
                if short:
                    last = max([x.get('orderInGame') or 0 for x in rows] or [0])
                    r = {'name': r['name'], 'item': c, 'category': DEV_KIND, 'type': 'Swimwear', 'order': int(c[4:6], 16) + 1, 'orderInGame': last + 1 + int(c[4:6], 16), 'price': r['price'], 'sell': r['sell'], 'usedIn': []}
                new.append(r)
        if len(new) != len(rows):
            old = open(path, encoding='utf-8', newline='').read()
            if re.match(r'\[\r?\n  \{"', old):                               # one row a line, as this list is written now
                nl, ls = '\r\n' if '\r\n' in old else '\n', old.split('\r\n' if '\r\n' in old else '\n')
                end = max(i for i, x in enumerate(ls) if x == ']')
                body = [x[:-1] if x.endswith(',') else x for x in ls[1:end]]
                body = [x for x in body if json.loads(x)['item'].lower() not in mine] if out else body + ['  ' + P.js(r) for r in new[len(rows):]]
                with open(path, 'w', encoding='utf-8', newline='') as h: h.write(nl.join(['['] + [x + ',' for x in body[:-1]] + body[-1:] + ls[end:]))
                if P.read_json(path, None) != new: raise SystemExit(f + ' does not read back')
            else: P.write_list(path, new)
            rep.append('%s: %d -> %d items' % (f, len(rows), len(new)))
    return rep


# ---------------------------------------------------------------- the lock, the writing

class Locks:
    def __init__(self, data, needed):
        real = is_game(data)
        self.want = [os.path.join(P.STAGE, n) for n in ('APPLY.lock', 'parts.lock')] if real and needed else []
        self.held = []

    def __enter__(self):
        for path in self.want:
            for i in range(20):
                try: os.mkdir(path); break
                except FileExistsError: print('waiting for', path, flush=True); time.sleep(15)
            else:
                self.__exit__()
                raise SystemExit(os.path.basename(path) + ' is still held; nothing changed')
            self.held.append(path)
            with open(os.path.join(path, 'who'), 'w') as f: f.write(TAG + '\n')

    def __exit__(self, *a):
        for p in self.held: shutil.rmtree(p, ignore_errors=True)
        self.held = []


def write(data, new, raw):
    """Every new file beside the old one first, then all changed in one go; a file somebody else wrote meanwhile stops it before the first change."""
    for n, b in new.items():
        with open(os.path.join(data, n + '.new'), 'wb') as f: f.write(b)
    for n in new:
        if open(os.path.join(data, n), 'rb').read() != raw[n]:
            for m in new: os.remove(os.path.join(data, m + '.new'))
            raise SystemExit(n + ' changed while this ran; nothing changed, run it again')
    for n in new: os.replace(os.path.join(data, n + '.new'), os.path.join(data, n))


def problems(g, want):
    """What of the outfits is not as it should be in the files read now."""
    bad, datas = [], None
    datas, rows = afs_read(g.raw[AFS])
    slots = {afs_name(r): i for i, r in enumerate(rows)}
    recs = [{r[0]: r for r in info_read(info_of(g.raw[n])[0])[2]} for n in (TBL, MAKE)]
    for r in recs:
        ids = list(r)
        if ids != sorted(ids): bad.append('partsinfo is not sorted')
    rows6 = g.rows()
    parts = g.explain()
    first = g.index.first(LIST_K, TXT)
    for o in want:
        i, c = o['sheet']['position'], o['code']
        if i >= len(rows6) or rows6[i].hex() != o['row']: bad.append(c + ': no row')
        for p in o['pieces']:
            nm = p['piece'] + '.nbl'
            if nm not in slots or datas[slots[nm]] != p['bytes']: bad.append(nm + ': no model'); continue
            for r in recs:
                if r.get(int(p['id'], 16), (0,) * 5)[1:4] != (nm, slots[nm], int(p['flags'], 16)): bad.append(nm + ': no record'); break
        if g.common.get(c) != o['sheet']['rarity']: bad.append(c + ': rarity ' + str(g.common.get(c)))
        if P.value_get(g.values, c)[0] != o['sheet']['price']: bad.append(c + ': price')
        for l in ('AE', 'F', 'G'):
            ls = g.lines(l)[1][TXT]
            if i >= len(ls) or ls[i] != o['name']: bad.append('%s: name (%s)' % (c, l))
        for n, (d, _) in parts.items():
            if first + i >= len(d) or X.entry_text(d[first + i]) != o['explain']: bad.append('%s: explanation (%s)' % (c, n))
    if max(len(d) for d, _ in parts.values()) > X.CAP: bad.append('more explanation entries than the game patch allows')
    return bad


def others(g, codes=()):
    """Everything the files say about all the other items: must be the same before and after."""
    mine = {int(c, 16) for c in codes}
    datas, rows = afs_read(g.raw[AFS])
    out = {'afs': [(afs_name(r), sha(d)) for r, d in zip(rows, datas)], 'info': [r[:4] for r in info_read(info_of(g.raw[TBL])[0])[2]],
           'rows': [g.rows(t) for t in range(1, 7)], 'param': {f.name: sha(bytes(f.d)) for f in g.param if f.name not in (TABLE + '.ynr', 'itemCommonInfo.ynr', 'itemExplaneIndex.ynr')}}
    c = g.common
    out['common'] = {(t, v, k + 1, i): bytes(c.f.d[c.groups(e)[0] + s + i:c.groups(e)[0] + s + i + 1]) for t, v, e in c.all_entries() for k, (s, n) in enumerate(zip(c.groups(e)[3], c.groups(e)[4])) for i in range(n)}
    v, r, prices = g.values, g.values.root(), {}
    for t in range(1, 0x10):
        cnt, table = v.u32(r + (t - 1) * 8), v.u32(r + (t - 1) * 8 + 4)
        for var in range(cnt):
            for i in range(v.u16(table + var * 8)):
                a = v.u32(table + var * 8 + 4) + 8 * i
                if v.u32(a) not in mine: prices[t, var, v.u32(a)] = v.u32(a + 4)
    out['prices'] = prices
    out['names'] = {(l, f.name): [list(x) for x in P.text_groups(bytes(f.d))] for l, fs in g.texts.items() for f in fs if f.name.endswith('.bin')}
    count = len(P.read_afs(g.raw[EXPL[0]])[0])
    parts = g.explain()
    out['explain'] = {(k, q): [X.entry_text(parts[EXPL[0]][0][g.index.first(k, q) + i]) for i in range(min(g.index.size(k, q, count), 60))] for k in range(8) for q in range(g.index.n[k]) if (k, q) != (LIST_K, TXT)}
    return out


def same(a, b, codes):
    """What of `others` differs, new things of ours not counted."""
    bad = []
    if b['afs'][:len(a['afs'])] != a['afs']: bad.append('models')
    if [r for r in b['info'] if r in set(a['info'])] != a['info']: bad.append('piece records')
    for t in range(6):
        if [r for i, r in enumerate(b['rows'][t][:len(a['rows'][t])]) if TYPE + '%02x%02x00' % (t + 1, i) not in codes] != [r for i, r in enumerate(a['rows'][t]) if TYPE + '%02x%02x00' % (t + 1, i) not in codes]: bad.append('rows of type %d' % (t + 1))
    if a['param'] != b['param']: bad.append('other tables')
    if any(b['common'].get(k) != v for k, v in a['common'].items() if '%02x%02x%02x%02x' % (k[0], k[2], k[3], k[1]) not in codes): bad.append('rarities')
    if a['prices'] != b['prices']: bad.append('prices')
    for k, gs in a['names'].items():
        for i, ls in enumerate(gs):
            if (b['names'][k][i][:len(ls)] != ls) and not (k[1].startswith('ItemCostume') and i == TXT and b['names'][k][i][:OLD_ROWS] == ls[:OLD_ROWS]): bad.append('names %s %d' % (k, i))
    for k, v in a['explain'].items():
        if b['explain'][k][:len(v)] != v and v: bad.append('explanations %s' % (k,))
    return bad


def brief(lines, all_=False):
    """A long list cut short (--all: whole)."""
    lines = list(lines)
    return lines if all_ or len(lines) <= 16 else lines[:12] + ['... and %d lines more (--all shows them)' % (len(lines) - 12)]


def main():
    a = sys.argv[1:]
    what = a[0] if a else ''
    opt = lambda k, d: os.path.abspath(a[a.index(k) + 1]).replace('\\', '/') if k in a else d
    if what == 'release': return release(os.path.abspath(a[1]), a[2])
    data, dev = opt('--data', P.DATA), opt('--dev', P.DEV)
    if what == 'sheets': return sheets()
    if what not in ('make', 'check', 'go', 'undo') or len(a) < 2: raise SystemExit(__doc__)
    folder = os.path.abspath(a[1])
    if any(o['code'][:2] != TYPE for o in P.read_json(os.path.join(folder, 'outfits.json'), [])): raise SystemExit(folder + ' is another tool\'s (clothes: pspi_clothes.py, CAST sets: pspi_cast.py); nothing changed')
    if what == 'make': return make(folder)
    P.DATA = data
    want = wanted(folder)
    codes = [o['code'] for o in want]
    game = opt('--game', P.GAME if is_game(data) else '')              # a test copy has no server or patch of its own unless --game names one
    short = lacks(folder, want, game) if game else []
    for x in short: print('NOT READY:', x)
    if what == 'check':
        if game and not short: print('ready: the patch and the server installed are ones these files fit')
        g = Game(data)
        bad = problems(g, want)
        if not bad: print('all %d %s are in, as they should be' % (len(want), WHAT)); return
        print('%d thing(s) not in:' % len(bad)); [print('  ' + b) for b in brief(bad, '--all' in a)]
        print('go would (%d %s):' % (len(want), WHAT)); [print('  ' + r) for r in brief(add(g, want), '--all' in a)]
        return
    if P.game_running() and is_game(data): raise SystemExit('close the game first (it reads these files when it starts)')
    with Locks(data, '--locked' not in a):
        g = Game(data)
        st = state(data)
        kept = os.path.join(data, KEPT)
        if what == 'go':
            if short: raise SystemExit('nothing changed')
            before = others(g, codes)
            rep = add(g, want)
            if g.new:
                os.makedirs(kept, exist_ok=True)
                sums = st.setdefault('files', {})
                for n in g.new:
                    P.backup(n)                                                       # the Item Manager's first copy, when there is none yet
                    if n in sums:                                                     # an update: the first copy stays the way back while the file was only ours
                        if sums[n]['after'] == sha(g.raw[n]): sums[n]['after'] = sha(g.new[n])
                        else: sums[n] = {'before': '', 'after': ''}                   # others wrote it since: undo cuts our rows out instead
                        continue
                    with open(os.path.join(kept, n), 'wb') as f: f.write(g.raw[n])
                    sums[n] = {'before': sha(g.raw[n]), 'after': sha(g.new[n])}
                st['codes'] = sorted(set(st.get('codes', [])) | set(codes))
                st['pieces'] = sorted(set(st.get('pieces', [])) | {p['piece'] + '.nbl' for o in want for p in o['pieces']})
                if hasattr(g, 'explain_now'): st['explain_was'], st['explain_first'] = g.explain_was, g.explain_now
                json.dump(st, open(os.path.join(kept, 'made.json'), 'w'), indent=1)
                write(data, g.new, g.raw)
            back = Game(data)
            bad = problems(back, want) + same(before, others(back, codes), codes)
            if bad: raise SystemExit('read back wrong, run undo: ' + '; '.join(bad))
            rep += dev_apply(dev, want)
            print('\n'.join(brief(rep, '--all' in a)) or 'everything is in already'); print('written:', ', '.join(g.new) or 'nothing'); print('read back: they are in, everything else is as it was')
        else:
            if not st: print('nothing of this tool is in the game files')
            else:
                rep = take_out(g, st)
                for n, s in st.get('files', {}).items():
                    p = os.path.join(kept, n)
                    if s['after'] == sha(g.raw[n]) and os.path.exists(p):
                        b = open(p, 'rb').read()
                        if sha(b) == s['before']: g.new[n] = b; rep.append(n + ': the very bytes from before')
                g.new = {n: b for n, b in g.new.items() if b != g.raw[n]}
                write(data, g.new, g.raw)
                shutil.rmtree(kept, ignore_errors=True)
                print('\n'.join(brief(rep, '--all' in a))); print('written:', ', '.join(g.new) or 'nothing')
            print('\n'.join(dev_apply(dev, want, True)))


def sheets():
    """The outfits' rows in this checkout's sheets."""
    rows = outfits()
    n = 0
    for f, new in (('clothes_suits.json', [{'code': code_of(r).upper(), 'sex': int(r['sex'] == 'female'), 'kind': 6, 'number': r['number']} for r in rows]),
                   ('item_details.json', [{'id': 'item-' + code_of(r), 'item': code_of(r), 'detail': '0' * 48, 'tail': '63' + '0' * 38, 'equip': '0' * 32, 'pp_seconds': 0, 'grind_pp': '0' * 20, 'grind_atp': '0' * 20,
                                           'source': 'the numbers every clothes item has; ' + TAG} for r in rows]),
                   ('item_values.json', [{'id': 'value-' + code_of(r), 'item': code_of(r), 'price': r['price'], 'sell': sells(r['price']), 'source': "Portable 2 Infinity's own price, the beta's sell rate for clothes (7000/10000); " + TAG} for r in rows])):
        path = os.path.join(HERE, '..', 'sheets', f)
        old = open(path, encoding='utf-8', newline='').read()
        d = json.loads(old)
        key = 'code' if f.startswith('clothes') else 'id'
        have = {r[key].lower() for r in d['rows']}
        add_ = [r for r in new if r[key].lower() not in have]
        if not add_: continue
        nl = '\r\n' if '\r\n' in old else '\n'
        last = old.rstrip().rfind(']')
        body = old[:last].rstrip()
        ex = old[old.index('"rows"'):]
        one_line = re.search(r'\[\s*\{"', ex) is not None                 # the sheet's own way of writing a row
        ind = re.search(r'\n(\s*)\{', ex).group(1)
        txt = [json.dumps(r, ensure_ascii=False) if one_line else json.dumps(r, ensure_ascii=False, indent=1).replace('\n', nl + ind) for r in add_]
        out = body + ',' + nl + (',' + nl).join(ind + t for t in txt) + nl + old[last - len(re.search(r'[ \t]*$', old[:last]).group(0)):]
        if json.loads(out)['rows'] != d['rows'] + add_: raise SystemExit(f + ': would not read back')
        with open(path, 'w', encoding='utf-8', newline='') as h: h.write(out)
        n += len(add_)
        print('%s: %d row(s)' % (f, len(add_)))
    print(n, 'sheet rows added')


if __name__ == '__main__':
    main()
