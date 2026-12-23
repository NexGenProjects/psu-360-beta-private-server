"""Item explanations for the items tools/pc_items.py adds (added 2026-12-22: 'just do it all'). Dev tool, never shipped.

usage: python -I -X utf8 tools/item_explain.py stage           writes ~/psu-work/items/followups.json (the units checked against the program in
                                                                followups/units.json, and the materials left out only for want of an explanation)
       python -I -X utf8 tools/item_explain.py apply [--dry]   gives every added item its own explanation in xf_ItemExplaneTex_AE/F/G.afs
                                                               (a staged 'explain' string is English: AE; F and G take the PC patch's
                                                               text, or {"AE","F","G"} gives each; added 2026-12-22)
       python -I -X utf8 tools/item_explain.py check           reads the files back

How the beta finds an item's explanation (found 2026-12-22):
 - 821DA4D8: entry = itemExplaneIndex list[k][group] (u16) + the code's number byte, the same (text file, group, line) as the item's name
   (tools/pc_items.py text_place; type table 82016FC4; weapons list 4 + maker, line shields list 3). No size check: an item past its group's
   entries shows the next group's first explanations.
 - The entry count is fixed in the program: 827185F8 (11 {id, count, name} rows, registered by 825F8F08 -> 825F8DB0) gives AE/F/G (ids 32-34)
   0xD2C entries, and 821DAA58 (li r5,0xd2c) passes the same to the reader, which loads the partition itself if it isn't (82601C24). Both size
   the CRI partition table ((count + 0x8E) x 2 bytes); ADXF reads the real count from the AFS header (825D3B48, at most 0x10000) and writes a
   u16 for every entry into that table without checking it, so an AFS with more entries than the count would overrun it. The game patch rows
   items-explain-* (sheets/game_patch.json) give all four CAP; this tool never writes more than CAP entries.
 - So entries are never inserted: a group that needs more lines is copied whole to the end of the AFS (old entries, then the new lines) and
   only its u16 in itemExplaneIndex changes. Nothing else moves. A group that already is the last block grows in place.
   A group's size = the next higher first of any list (or the entry count) - its first; the old place of a moved group then reads as part of
   the group before it, which nothing else uses.
 - The texts: the AOTI 360 add-on's own xf_ItemExplaneTex_*.afs are 1-entry stubs (blank_text.nbl), so they come from the PC Clementine
   patch's (the same items: AOTI 360's tables are the PC patch's), through AOTI 360's itemExplaneIndex. Its groups are the beta's, except the
   line shield list (one more shield group: units 3-6 -> 4-7) and ItemGeneralText from 24 on (checked by matching the texts both have).
 - Each entry is an NMLB holding atk.k: <u32 0x10 + text bytes, 8, 0xC, 0x10> then UTF-16LE text and two zero bytes. New entries are written
   unencrypted (the server's Nbl.Pack, tools/pc_items.py pack_nbl), the beta's own entries are copied as they are.
Every write starts with the Item Manager's first-copy backup (DATA/Item Manager backup); a second run adds nothing."""
import glob, json, os, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nbl
import pc_items as P

PC_DATA = 'E:/Phantasy Star Universe/PSU Clementine/PSU Game Works Here/DATA'
LANGS = [('AE', 'xf_ItemExplaneTex_AE.afs'), ('F', 'xf_ItemExplaneTex_F.afs'), ('G', 'xf_ItemExplaneTex_G.afs')]
CAP = 0x1200      # the entry count the game patch rows items-explain-* give the client (was 0xD2C)
OLD_COUNT = 0xD2C
STAGE_FILE = os.path.join(P.STAGE, 'followups.json')
UNITS_FILE = os.path.join(P.STAGE, 'followups', 'units.json')
GENERAL_TO_PC = {24: 26, 25: 27, 26: 28, 28: 30, 29: 31, 31: 33, 32: 34, 33: 44, 34: 45, 35: 46, 36: 47}      # by the texts both have


def pc_name(name):
    import hashlib
    return os.path.join(PC_DATA, hashlib.md5(name.replace('.', 'a').encode()).hexdigest())


def pc_group(k, g):
    """The PC/AOTI index group of the beta's list k group g (None: no match found)."""
    if k == 3:
        return g + 1 if g >= 3 else g
    if k == 2 and g >= 23:
        return GENERAL_TO_PC.get(g)
    return g


class Index:
    """itemExplaneIndex.ynr: root = 8 u32 list offsets (P.EXPLAIN_LISTS), each list u16 firsts, one a text group.
    orig (added 2026-12-22): the beta's own index (the first-copy backup) and its entry count. Measuring a group up to the next first lets
    the group before a moved one absorb the moved group's old place (06060600 read entry 211, old costume group 0; 01050C00 read GRM group
    5's old text), so a group still at its original first never reaches past its original end, unless it was the original last block
    (that one grows in place)."""
    def __init__(self, f, orig=None):
        self.f = f
        self.orig = orig      # (Index of the first copy, its entry count) or None
        r = f.root()
        self.at = [f.u32(r + i * 4) for i in range(8)]
        ends = sorted(self.at) + [r]
        self.n = []
        for k in range(8):
            e = min(x for x in ends if x > self.at[k])
            v = [f.u16(self.at[k] + j * 2) for j in range((e - self.at[k]) // 2)]
            while len(v) > 1 and v[-1] == 0 and k:      # zero padding after the last group
                v.pop()
            self.n.append(len(v))

    def first(self, k, g): return self.f.u16(self.at[k] + g * 2)
    def set_first(self, k, g, v): self.f.set16(self.at[k] + g * 2, v)
    def firsts(self): return sorted({self.first(k, g) for k in range(8) for g in range(self.n[k])})

    def size(self, k, g, count):
        return self.end(self.first(k, g), count) - self.first(k, g)

    def measured(self, k, g, count):
        """The size up to the next first only (what size gave before 2026-12-22): check uses it to name lines in another group's old place."""
        f = self.first(k, g)
        return min([x for x in self.firsts() if x > f] + [count]) - f

    def end(self, f, count):
        """The entry after the group that starts at f (added 2026-12-22): the next first, but never past the original end of a group still
        at its original place (see orig)."""
        e = min([x for x in self.firsts() if x > f] + [count])
        if self.orig:
            o, n0 = self.orig
            if f < n0 and f in o.firsts():
                oe = min([x for x in o.firsts() if x > f] + [n0])
                if oe < n0:
                    e = min(e, oe)
        return e


def beta_orig():
    """(Index, entry count) of the beta's own explanations: the first-copy backups of ga_ItemParam.nbl and xf_ItemExplaneTex_AE.afs
    (added 2026-12-22), for Index.size."""
    return (Index(P.by_name(P.read_nbl(P.original(P.PARAM)), 'itemExplaneIndex')),
            len(P.read_afs(open(P.original(P.EXPLAIN), 'rb').read())[0]))


def afs_parts(d):
    ents, names = P.read_afs(d)
    return [d[o:o + s] for o, s in ents], bytearray(names)


def afs_build(datas, names, lang):
    """An AFS of these entries (0x800 apart, contiguous, as the beta's), the name table after them; new names '<i>_<lang>.nbl'."""
    n = len(datas)
    names = bytearray(names[:n * 0x30])
    for i in range(len(names) // 0x30, n):
        row = bytearray(0x30)
        nm = ('%d_%s.nbl' % (i, lang)).encode()
        row[:len(nm)] = nm
        row[0x2C:0x30] = struct.pack('<I', len(datas[i]))
        names += row
    at = P.up(8 + 8 * (n + 1), 0x800)
    table = []
    for b in datas:
        table.append((at, len(b)))
        at = P.up(at + len(b), 0x800)
    names_at = at
    out = bytearray(P.up(names_at + len(names), 0x800))
    out[:8] = b'AFS\0' + struct.pack('<I', n)
    for i, (o, s) in enumerate(table):
        out[8 + i * 8:16 + i * 8] = struct.pack('<II', o, s)
        out[o:o + s] = datas[i]
    out[8 + n * 8:16 + n * 8] = struct.pack('<II', names_at, len(names))
    out[names_at:names_at + len(names)] = names
    return bytes(out)


def entry_text(b):
    try:
        a = nbl.part(b)
        f = a['files'][0]
        t = bytes(a['body'][f['pos']:f['pos'] + f['size']])[0x10:]
    except Exception:
        return None
    e = 0
    while e + 1 < len(t) and t[e:e + 2] != b'\0\0':
        e += 2
    return t[:e].decode('utf-16-le', 'replace')


def entry_bytes(text):
    new = text.encode('utf-16-le') + b'\0\0'
    atk = bytearray(struct.pack('<IIII', 0x10 + len(new), 8, 0xC, 0x10)) + new
    return P.pack_nbl([P.File('atk.k', atk, [])])


def blank(t): return t is None or not t.strip() or t.strip() == 'UNKNOWN'


def wanted_codes():
    """Every item tools/pc_items.py puts in: dev/Imported Items.json and every staged item (with its 'explain', if the stage gives one)."""
    out = {}
    imp = os.path.join(P.DEV, 'Imported Items.json')
    for r in (json.load(open(imp, encoding='utf-8')) if os.path.exists(imp) else []):
        out[r['item'].lower()] = {'name': r.get('name', ''), 'explain': ''}
    for path in sorted(glob.glob(os.path.join(P.STAGE, '*.json'))):
        try:
            s = json.load(open(path, encoding='utf-8'))
        except ValueError:
            continue
        if isinstance(s, dict):
            for it in s.get('items', []):
                c = it['code'].lower()
                out.setdefault(c, {'name': it.get('name', ''), 'explain': ''})
                if it.get('explain'):
                    out[c]['explain'] = it['explain']
    return out


class Pc:
    """The PC patch's explanations, found by AOTI 360's itemExplaneIndex."""
    def __init__(self):
        self.xi = Index(P.by_name(P.read_nbl(os.path.join(P.AOTI, P.PARAM)), 'itemExplaneIndex'))
        self.afs = {}
        for lang, name in LANGS:
            p = pc_name(name)
            if os.path.exists(p):
                d = open(p, 'rb').read()
                self.afs[lang] = (d, P.read_afs(d)[0])
        self.count = len(self.afs['AE'][1])

    def group_size(self, k, g):
        h = pc_group(k, g)
        if h is None or h >= self.xi.n[k]:
            return 0
        return self.xi.size(k, h, self.count)

    def text(self, lang, k, g, line):
        h = pc_group(k, g)
        if h is None or h >= self.xi.n[k] or line >= self.xi.size(k, h, self.count):
            return None
        d, ents = self.afs.get(lang) or self.afs['AE']
        e = self.xi.first(k, h) + line
        if e >= len(ents):
            return None
        o, s = ents[e]
        t = entry_text(d[o:o + s])
        return None if blank(t) else t


def plan(param_files, afs, pc, codes):
    """(index changes {(k, g): new first}, entries {lang: [bytes...]}, report, skipped) - afs: {lang: (datas, names)}."""
    xi = Index(P.by_name(param_files, 'itemExplaneIndex'), beta_orig())
    count = len(afs['AE'][0])
    for lang, _ in LANGS:
        if len(afs[lang][0]) != count:
            raise SystemExit('the explanation archives differ in entry count (%s)' % ', '.join('%s %d' % (l, len(afs[l][0])) for l, _ in LANGS))
    report, skipped = [], []
    want, grow = {}, {}
    for code, it in sorted(codes.items()):
        pl = P.text_place(code)
        if not pl:
            skipped.append('%s %s: no text place (type with no explanation group)' % (code, it['name']))
            continue
        k, g, line = P.EXPLAIN_LISTS.index(pl[0]), pl[1], pl[2]
        if g >= xi.n[k]:
            skipped.append('%s %s: itemExplaneIndex has no group %d in %s' % (code, it['name'], g, pl[0]))
            continue
        texts = {}
        for lang, _ in LANGS:      # added 2026-12-22: the staged text for that language (P.explain_of); F and G otherwise the PC patch's,
            # the staged English only where the PC patch has none (before, a staged English text went into F and G ahead of the PC patch's)
            texts[lang] = P.explain_of(it, lang) or pc.text(lang, k, g, line) or (P.explain_of(it, 'AE') if lang != 'AE' else None)
        want[(k, g, line)] = (code, it['name'], texts)
        if line >= xi.size(k, g, count):
            grow[(k, g)] = max(grow.get((k, g), 0), line + 1)
    datas = {lang: list(afs[lang][0]) for lang, _ in LANGS}
    blanks = {}
    for lang, _ in LANGS:      # the beta's own empty entry, copied for lines no item uses
        for b in datas[lang]:
            if entry_text(b) == '':
                blanks[lang] = b
                break
    moves = {}
    # 1. groups that need more lines: copied to the end (or grown in place when they already are the last block)
    for (k, g), need in sorted(grow.items()):
        first, size = xi.first(k, g), xi.size(k, g, len(datas['AE']))
        new_size = max(need, pc.group_size(k, g))
        last = first + size == len(datas['AE'])
        for lang, _ in LANGS:
            d = datas[lang]
            if not last:
                d.extend(d[first:first + size])
            for line in range(size, new_size):
                w = want.get((k, g, line))
                t = (w[2][lang] if w else None) or pc.text(lang, k, g, line)
                d.append(entry_bytes(t) if t else blanks[lang])
        if not last:
            moves[(k, g)] = len(datas['AE']) - new_size
            xi.set_first(k, g, moves[(k, g)])
        report.append('%s group %d: %d -> %d entries%s' % (P.EXPLAIN_LISTS[k], g, size, new_size,
                                                         ' (grown in place)' if last else ' (moved to entry %d)' % moves[(k, g)]))
    if len(datas['AE']) > CAP:
        raise SystemExit('%d explanation entries: more than the %d the game patch rows give the client (CAP)' % (len(datas['AE']), CAP))
    # 2. every wanted item: its entry holds its explanation (a blank one is filled; the beta's own text stays)
    filled = 0
    for (k, g, line), (code, name, texts) in sorted(want.items()):
        e = xi.first(k, g) + line
        if line >= xi.size(k, g, len(datas['AE'])):
            skipped.append('%s %s: still no entry (line %d)' % (code, name, line))
            continue
        for lang, _ in LANGS:
            cur = entry_text(datas[lang][e])
            if blank(cur) and texts[lang]:
                datas[lang][e] = entry_bytes(texts[lang])
                if lang == 'AE':
                    filled += 1
                    report.append('%s %s: explanation (entry %d) %r' % (code, name, e, texts[lang][:50]))
        if blank(entry_text(datas['AE'][e])):
            skipped.append('%s %s: no explanation in the beta or the PC patch (entry %d stays empty)' % (code, name, e))
    return xi, moves, datas, report, skipped, filled


def apply(dry):
    if P.game_running():
        raise SystemExit('close the game first (it reads these files when it starts)')
    param = P.read_nbl(os.path.join(P.DATA, P.PARAM))
    before_param = P.pack_nbl(param)
    afs, raw = {}, {}
    for lang, name in LANGS:
        raw[lang] = open(os.path.join(P.DATA, name), 'rb').read()
        afs[lang] = afs_parts(raw[lang])
    xi, moves, datas, report, skipped, filled = plan(param, afs, Pc(), wanted_codes())
    after_param = P.pack_nbl(param)
    out = {lang: afs_build(datas[lang], afs[lang][1], lang) for lang, _ in LANGS}
    changed = [name for lang, name in LANGS if out[lang] != raw[lang]] + ([P.PARAM] if after_param != before_param else [])
    print('\n'.join(report))
    if skipped:
        print('\nnot done:\n  ' + '\n  '.join(skipped))
    print('\n%d explanations written, %d groups moved, %d entries (cap %d)' % (filled, len(moves), len(datas['AE']), CAP))
    if dry:
        print('(dry run) would write:', changed or 'nothing')
        return
    for lang, name in LANGS:
        if out[lang] != raw[lang]:
            P.backup(name)
            open(os.path.join(P.DATA, name), 'wb').write(out[lang])
    if after_param != before_param:
        P.backup(P.PARAM)
        open(os.path.join(P.DATA, P.PARAM), 'wb').write(after_param)
    print('written:', changed or 'nothing')
    check()


def check():
    """Every wanted item's entry holds text (or is reported), the beta's own items read as in the first copy, the archives agree."""
    param = P.read_nbl(os.path.join(P.DATA, P.PARAM))
    first = P.read_nbl(P.original(P.PARAM))
    x0 = Index(P.by_name(first, 'itemExplaneIndex'))
    xi = Index(P.by_name(param, 'itemExplaneIndex'), beta_orig())
    afs = {lang: afs_parts(open(os.path.join(P.DATA, name), 'rb').read())[0] for lang, name in LANGS}
    old = {lang: afs_parts(open(P.original(name), 'rb').read())[0] for lang, name in LANGS}
    n = len(afs['AE'])
    bad = []
    if any(len(afs[l]) != n for l, _ in LANGS):
        bad.append('entry counts differ: %s' % {l: len(afs[l]) for l, _ in LANGS})
    if n > CAP:
        bad.append('%d entries > CAP %d' % (n, CAP))
    # the beta's own lines: same bytes at the (maybe moved) place, within the group's old size
    # (added 2026-12-22: but for an entry a staging file's 'explain' replaced on purpose, which tools/pc_items.py writes; it must hold that text)
    staged = {}
    for code, it in wanted_codes().items():
        pl = P.text_place(code)
        if pl and it.get('explain'):
            for lang, _ in LANGS:
                if P.explain_of(it, lang):
                    staged[(P.EXPLAIN_LISTS.index(pl[0]), pl[1], pl[2], lang)] = P.explain_of(it, lang)
    same = 0
    for k in range(8):
        for g in range(x0.n[k]):
            f0, s0, f1 = x0.first(k, g), x0.size(k, g, len(old['AE'])), xi.first(k, g)
            for line in range(s0):
                for lang, _ in LANGS:
                    a, b = old[lang][f0 + line], afs[lang][f1 + line] if f1 + line < n else None
                    if a != b and not (blank(entry_text(a)) and not blank(entry_text(b))) and \
                            not (b is not None and entry_text(b) == staged.get((k, g, line, lang))):
                        bad.append('%s group %d line %d (%s): the beta\'s own entry changed' % (P.EXPLAIN_LISTS[k], g, line, lang))
                same += 1
    have = missing = 0
    for code, it in sorted(wanted_codes().items()):
        pl = P.text_place(code)
        if not pl:
            continue
        k, g, line = P.EXPLAIN_LISTS.index(pl[0]), pl[1], pl[2]
        if g >= xi.n[k]:
            continue
        if line >= xi.size(k, g, n):
            if line < xi.measured(k, g, n):      # added 2026-12-22: the line is in a moved group's old place, so it shows that group's old text
                bad.append('%s %s: line %d (entry %d) falls in another group\'s old place (%s group %d has %d entries); run apply'
                           % (code, it['name'], line, xi.first(k, g) + line, P.EXPLAIN_LISTS[k], g, xi.size(k, g, n)))
            else:
                bad.append('%s %s: no entry for line %d' % (code, it['name'], line))
            continue
        t = entry_text(afs['AE'][xi.first(k, g) + line])
        if blank(t):
            missing += 1
        else:
            have += 1
    print('%d entries (cap %d); %d beta lines checked; %d added items have an explanation, %d have none in any source'
          % (n, CAP, same, have, missing))
    if bad:
        print('PROBLEMS:\n  ' + '\n  '.join(bad[:50]))
        sys.exit(1)
    print('ok')


def stage():
    """followups.json: the units of followups/units.json (their effect bytes checked against the program) and the materials
    materials_units_boards.json left out only because the beta had no explanation entry for them (this tool now gives them one)."""
    items, left = [], []
    u = P.read_json(UNITS_FILE, {'items': [], 'left_out': []})
    items += u['items']
    left += u.get('left_out', [])
    mub = P.read_json(os.path.join(P.STAGE, 'materials_units_boards.json'), {'left_out': []})
    staged = set()
    for path in glob.glob(os.path.join(P.STAGE, '*.json')):
        if os.path.abspath(path) == os.path.abspath(STAGE_FILE):
            continue
        s = P.read_json(path, {})
        if isinstance(s, dict):
            staged |= {it['code'].lower() for it in s.get('items', [])}
    bparam, aparam = P.read_nbl(P.original(P.PARAM)), P.read_nbl(os.path.join(P.AOTI, P.PARAM))
    btext = {f.name: P.text_groups(bytes(f.d)) for f in P.read_nbl(P.original(P.TEXT))}
    atext = {f.name: P.text_groups(bytes(f.d)) for f in P.read_nbl(os.path.join(P.AOTI, P.TEXT))}
    bcommon, acommon = P.Common(P.by_name(bparam, 'itemCommonInfo')), P.Common(P.by_name(aparam, 'itemCommonInfo'), 2)
    _, avalues = P.value_file(open(os.path.join(P.AOTI, P.SHOP), 'rb').read())
    pc = {c.lower(): (cat, p) for cat, c, p in P.pc_only()}
    folders = {}
    for r in json.load(open(os.path.join(P.SHEETS, 'item_catalog.json'), encoding='utf-8'))['rows']:
        folders.setdefault(r['item'][:4], r['folder'])

    def line(texts, place):
        if not place:
            return ''
        g = texts.get(place[0], [])
        return g[place[1]][place[2]] if place[1] < len(g) and place[2] < len(g[place[1]]) else ''

    for x in mub['left_out']:
        code = x['code'].lower()
        if 'no explanation' not in x['why'] or code in staged or not code.startswith('07'):
            continue
        price = P.value_get(avalues, code)[0] or pc.get(code, ('', 0))[1]
        name = (line(btext, P.text_place(code)) or line(atext, P.aoti_text_place(code))).strip()
        a = acommon.get(code)
        fit = P.fitted(bcommon.group_bytes(code), acommon.group_bytes(code))
        common = 0xC0 if a is None or a == 0xFF else max(0, min(10, fit(a) if fit else a))
        kind = folders[code[:4]].split(' - ', 1)[1] if ' - ' in folders.get(code[:4], '') else 'Materials (PC)'
        if not price or not name:
            left.append({'code': code, 'why': 'no price or no name in the AOTI 360 add-on'})
            continue
        items.append({'code': code, 'name': name, 'price': price, 'category': 'Materials', 'type': kind, 'common': common,
                      'source': 'AOTI 360 add-on (package.stfs): itemCommonInfo, item00ValueData; explanation: the PC patch (tools/item_explain.py)',
                      'from': "the PC patch's shops" if code in pc else 'the AOTI 360 add-on only'})
    out = {'about': 'Follow-ups to materials_units_boards.json (tools/item_explain.py stage, 2026-12-22): units whose effect bytes were '
                    'checked against the beta program (followups/units.json), and materials that waited only for an explanation entry',
           'notes': u.get('notes', '') + '; materials: their explanation comes from tools/item_explain.py apply (run it after tools/pc_items.py apply)',
           'items': items, 'extra_rows': u.get('extra_rows', []), 'left_out': left}
    with open(STAGE_FILE, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(out, f, indent=1, ensure_ascii=False)
        f.write('\n')
    print(len(items), 'items staged (%d units, %d materials),' % (len(u['items']), len(items) - len(u['items'])), len(left), 'left out ->', STAGE_FILE)


if __name__ == '__main__':
    cmd = sys.argv[1] if len(sys.argv) > 1 else ''
    if cmd == 'apply':
        apply('--dry' in sys.argv)
    elif cmd == 'check':
        check()
    elif cmd == 'stage':
        stage()
    else:
        print(__doc__)
