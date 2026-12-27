"""Runs the game's own counter lists, panels, measuring and text drawing (added 2026-12-26) with and without tools/counter_text_patch.py, over every mission name, rank,
place and text, with the real letter widths, and looks at every letter it draws: inside its box, on a row of its own, no word broken.
usage: python -X utf8 tools/counter_text_test.py <psu_demo.pe> <sega.bin of DATA/de_font.nbl> [names.json] [folder for the drawn letters]
names.json: {imported: [...], <city>: [...]} as MongoDB's mission lists have them (only text fields are read); without it the sheets' missions are taken."""
import collections, json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import counter_patch, counter_text_patch, coin_patch, ppc_emu
load = lambda n: json.load(open(os.path.join(HERE, '..', 'sheets', n), encoding='utf-8'))
SHEET = load('counter_text.json'); C = coin_patch.numbers(SHEET['code'])
IMAGE = open(sys.argv[1], 'rb').read(); FONT = open(sys.argv[2], 'rb').read(); HEAP = 0x50000000
WIDTH = {struct.unpack_from('>H', FONT, 3 * i)[0]: FONT[3 * i + 2] for i in range(len(FONT) // 3)}; NOGLYPH = FONT[3 * 0x276 + 2]
SAFE, RIGHT = (48.0, 20.0), 911.0       # where the game's windows begin on a wide screen, and the right panel's left side (both measured on the user's picture)
bad = []


def check(what, ok, more=''):
    print('ok  ' if ok else 'FAIL', what, '' if ok else more)
    if not ok: bad.append(what)


def f32(v): return struct.pack('>f', v)


class Game:
    def __init__(s, patched):
        E = s.E = ppc_emu.Emu(None); s.patched = patched
        for p in range(0x82000, 0x82980): b = IMAGE[(p - 0x82000) << 12:(p - 0x82000 << 12) + 4096]; E.pg[p] = bytearray(b + bytes(4096 - len(b)))
        rows = counter_patch.rows(load('counter_menu.json')) + (counter_text_patch.rows(SHEET) if patched else [])
        for r in rows: E.wr(int(r['address'], 16), bytes.fromhex(r['value']) if r['type'] == 'bytes' else int(r['value'], 16).to_bytes(4, 'big'))
        E.w(0x8238E48C, 0x2F1C0001)                    # counter-names-always, as every player has it
        E.g[1] = 0x70010000; s.top = HEAP; s.windows = {}; s.letters = []; s.texts = []; 
        t = s.new(len(FONT), FONT); E.w(0x828F7F04, t); E.w(0x828F7F00, len(FONT) // 3 - 1); E.w(0x828F7F08, t)
        d = s.new(0x5000); E.w(0x828F7E50, d); E.w(d + 0x1A0, 0x80); E.w(d + 0x1EEC, 16)
        h = E.hook
        s.wide = {}
        for c in sorted({ord(x) for x in ''.join(chr(i) for i in range(32, 127)) + '\u221e\u2019\u00e9'}):       # the game's own search, once a letter, then remembered
            s.wide[c] = E.call(0x821BCB08, c, 0); assert (s.wide[c] >> 24 & 0xFF) == WIDTH.get(c, NOGLYPH), hex(c)
        def letter(e):
            c = e.g[3] & 0xFFFF
            if c not in s.wide: return False
            for i in list(range(4, 13)): e.g[i] = 0xDEAD0000DEAD0000 + i
            return s.wide[c]
        h[0x821BCB08] = letter
        h[0x821BA7C0] = lambda e: 0
        h[0x821B9030] = lambda e: s.letters.append((e.g[4] & 0xFFFF, e.fr[1], e.fr[2], e.fr[3], len(s.texts) - 1, e.fr[5])) or 0
        h[0x825E96B8] = lambda e: s.new(e.g[3] & 0xFFFFFFFF); h[0x825E97C8] = lambda e: 0
        h[0x8227CB50] = lambda e: 1
        def text(e):
            q = e.g[3]; clip = e.u(q + 0x3C, 1); x, y = e.flt(q), e.flt(q + 4)
            s.texts.append({'text': e.text(e.u(q + 8), 600), 'x': x, 'y': y, 'wide': e.u(q + 0x28), 'clip': [x + e.flt(q + 0x2C), y + e.flt(q + 0x30), e.flt(q + 0x34), e.flt(q + 0x38)] if clip else None}); return False
        h[0x8227F428] = text
        h[0x82615770] = lambda e: 0xFF
        def pair(e, a, b): e.wr(e.g[3], f32(a) + f32(b)); return e.g[3]
        h[0x82615828] = lambda e: pair(e, 4.0, 10.0)                                        # how far the text stands inside the frame (the game's own 82020404, 82020408)
        h[0x82615718] = lambda e: pair(e, s.now['x'] + 4.0, s.now['y'] + 10.0)
        h[0x8227D148] = lambda e: pair(e, *SAFE)
        h[0x82611610] = lambda e: e.w(e.g[3], 0) or e.g[3]; h[0x82191388] = lambda e: 0                     # the frame's pictures: none here
        h[0x8227BF78] = lambda e: 1; h[0x8228C240] = h[0x8228CB20] = h[0x8228CCA0] = h[0x8228C280] = lambda e: 0
        h[0x8226BBB0] = lambda e: s.windows.get(e.g[3] & 0xFFFFFFFF, 0) if e.g[3] >> 32 != 0xFFFFFFFF else 0
        h[0x8227B7F0] = h[0x8228AAC8] = lambda e: s.windows.get(e.u(e.g[3], 8), 0)
        h[0x822968A8] = lambda e: s.window(0x820213B4, 100, 1); h[0x822933C0] = lambda e: s.window(0x82020BBC, 100, 0, e.g[7])
        h[0x82140A08] = lambda e: 1
        # the counter's own list, made up: names and the ranks of one
        h[0x82309EF8] = lambda e: len(s.names); h[0x8230A8B0] = lambda e: s.word(s.names[e.g[4]])
        h[0x8230A960] = lambda e: len(s.ranks); h[0x8230A9C8] = lambda e: s.blank; h[0x8230AA20] = lambda e: e.g[5]
        h[0x82309890] = lambda e: s.word(s.ranks[e.g[4]]); h[0x82309FA0] = lambda e: 1; h[0x8230A000] = lambda e: 0
        h[0x821408F8] = lambda e: 0; h[0x823927F0] = lambda e: 0
        a = s.new(0xB8); E.call(0x8228E6E8, a); s.line = E.rd(a, 0xB8)              # an empty line of a window, by the game's own constructor
        s.blank = s.new(0x100); s.list = s.new(0x100); s.words = {}
        for o in (8, 0x10, 0x18, 0x28, 0x50, 0x60, 0x78, 0x90, 0x98): E.w(s.list + o, -1, 8)
        E.w(s.list + 0x34, s.blank); E.w(s.list + 0x40, 0x77, 8); s.mark = s.top
    def new(s, n, data=b''): a = s.top; s.top = a + n + 31 & ~31; s.E.wr_all(a, data or bytes(n)); return a
    def word(s, t):
        if t not in s.words: s.words[t] = s.new(2 * len(t) + 2, (t + '\0').encode('utf-16-be'))
        return s.words[t]
    def window(s, vt, most, middle, page=0):
        """A window as its constructor leaves it (82296048, 82292C30), without its pictures."""
        E, a = s.E, s.new(0x130); items = s.new(most * 0xB8); node = s.new(16); E.w(node + 4, node)
        E.wr_all(items, s.line * most)
        for o, v, n in ((0, vt, 4), (0xA4, 0x18 if middle else 0, 4), (0xA8, node, 4), (0xF4, items, 4), (0x100, most, 4), (0xF9, middle, 1), (0x1C, 0x400000, 4), (0x20, 2, 1), (0xAC, 1, 4), (0x112, 8, 1), (0x114, page, 4), (0x120, 1, 1)): E.w(a + o, v, n)
        k = 0x1000 + len(s.windows); s.windows[k] = a; s.last = a; E.w(a + 0x28, k, 8); return k
    def fresh(s): s.windows.clear(); s.letters.clear(); s.texts.clear(); s.words.clear(); s.top = s.mark; [s.E.w(s.list + o, -1, 8) for o in (0x50, 0x90)]
    def drawn(s, a):
        E = s.E; s.letters.clear(); s.texts.clear()
        s.now = {'x': E.flt(a + 0x38), 'y': E.flt(a + 0x3C), 'w': E.flt(a + 0x40), 'h': E.flt(a + 0x44)}
        E.call(E.u(E.u(a) + 0xFC), a); s.now.update(w=E.flt(a + 0x40), h=E.flt(a + 0x44))        # its own step after a change of lines or size (82296678): the height
        E.call(0x82296268, a); return dict(s.now, texts=list(s.texts), letters=list(s.letters))
    def name_list(s, names): s.fresh(); s.names = names; assert s.E.call(0x8238E400, s.list, s.blank, 1); return s.drawn(s.windows[s.E.u(s.list + 0x50, 8)])
    def rank_list(s, name, ranks):
        """The list a picked name opens (8238E668's own two steps: 8238E040, then the place 36 below the names')."""
        s.fresh(); s.ranks = ranks; a = s.E.call(0x8238E040, s.list, 0, s.blank); assert a == s.windows[s.E.u(s.list + 0x90, 8)]
        s.E.wr(a + 0x38, f32(144.0) + f32(184.0)); return s.drawn(a)
    def page(s, *t, second=False):
        """The mission panel with a mission's four texts, as the counter hands them over (8238DB88: +E8 text 0, +EC text 3, +F0 text 1, +F4 text 2)."""
        s.fresh(); E = s.E; a = s.new(0x140); E.wr(a + 0xCC, f32(915.0) + f32(284.0)); E.w(a + 0xD4, 0xFF); E.w(a + 0xE4, 1, 1); E.w(a + 0xBC, int(second))
        for o, i in ((0xE8, 0), (0xEC, 3), (0xF0, 1), (0xF4, 2)): E.w(a + o, s.word(t[i]))
        E.wr(a + 0x128, '1-6\0'.encode('utf-16-be'))
        E.hook[0x8226CDA0] = lambda e: s.word({(1, 11): 'Party', (11, 0x5B): 'Mid-mission OK', (11, 0x5A): 'Mid-mission OK', (11, 0x68): 'Mid-mission OK'}[(e.g[4], e.g[5])]); E.hook[0x821BD450] = lambda e: 1
        E.call(0x822CC248, a); return dict(x=911.0, y=274.0, w=223.0, h=200.0, texts=list(s.texts), letters=list(s.letters))
    def about(s, name, text):
        s.fresh(); E = s.E; a = s.new(0x100); E.wr(a + 0xBC, f32(915.0) + f32(278.0)); E.w(a + 0xC4, 0xFF); E.w(a + 0xC8, s.word(name)); E.w(a + 0xCC, s.word(text))
        E.call(ABOUT, a); return dict(x=911.0, y=268.0, w=223.0, h=200.0, texts=list(s.texts), letters=list(s.letters))


def wr_all(E, a, b):
    for i in range(0, len(b), 256): E.wr(a + i, b[i:i + 256])
ppc_emu.Emu.wr_all = wr_all
ABOUT = 0x822C4398


def cut(d):
    """The lines of a drawn list that lose a letter at the box's edge, or a letter altogether."""
    out = []
    for i, t in enumerate(d['texts']):
        L = [l for l in d['letters'] if l[4] == i]; x, y, w, h = t['clip']
        if ''.join(chr(l[0]) for l in L).replace(' ', '') != t['text'].replace(' ', '') or any(l[1] < x - .01 or l[1] + l[3] > x + w + .01 for l in L if l[0] != 32) or len({l[2] for l in L}) != 1: out.append(t['text'])
    return out


def lines_of(d):
    """{row: the letters on it, by text}: what stands on each row of a panel."""
    rows = collections.defaultdict(lambda: collections.defaultdict(str))
    for c, x, y, w, i, h in d['letters']: rows[round(y, 2)][i] += chr(c)
    return rows


def faults(d, bottom):
    """Rows with two texts on them, words broken in two, letters outside the panel."""
    out = []; rows = lines_of(d)
    party = {i for i, t in enumerate(d['texts']) if t['text'] in ('Party', '1-6') or t['text'] == '\uff1a' or len(t['text']) == 1}
    for y, r in rows.items():
        if len(set(r) - party) + bool(set(r) & party) > 1: out.append('two on a row: ' + ' / '.join(r.values()))
    for i, t in enumerate(d['texts']):
        words = [w for y in sorted(rows) if i in rows[y] for w in rows[y][i].split(' ') if w]
        if words != ''.join(c for c in t['text'] if not '\uf600' <= c <= '\uf8ff').split(): out.append('broken: ' + t['text'].replace('\n', '|'))
    if any(x + w > d['x'] + d['w'] or y + h > d['y'] + bottom for c, x, y, w, i, h in d['letters'] if c != 32): out.append('outside: ' + d['texts'][-1]['text'][:60])
    return out


def missions():
    """[(counter, group, [titles], place, needs, orders, more)] and every name there can be: the disc's rank sign and (Code) names too."""
    out = []
    if len(sys.argv) > 3:
        d = json.load(open(sys.argv[3], encoding='utf-8'))
        for r in d['imported']:
            if r.get('enabled') is False: continue
            for x in r['ranks']: out.append((r.get('counter') or 0, r['_id'], [r['_id'] + ' ' + x['rank']] + ([r['_id'] + ' \u221e'] if x['rank'] == 'S2' and '(Infinity)' in r['_id'] else []), r.get('location') or '', x['requiredLevel'], x['enemyLevel'], r.get('orders') or ''))
        have = {t for o in out for t in o[2]}
        for c in d:
            if c != 'imported': out += [(r['counter'], r['mission'], [r['title']], r.get('location') or '', r.get('requiredLevel') or 0, r.get('enemyLevel') or 0, r.get('orders') or '') for r in d[c] if r['title'] not in have]
    for r in load('missions.json')['rows']: out.append((r['counter'], r['group'], [r['title']], r['location'], r['required_level'], r['enemy_level'], r['orders']))
    return out


def main():
    part = os.environ.get('PART', 'lists panel').split()       # the two halves can run side by side
    old, new = Game(False), Game(True); M = missions(); ranks = collections.OrderedDict(); names = collections.defaultdict(list)
    for c, g, titles, *_ in M:
        ranks.setdefault(g, []).extend(t for t in titles if t not in ranks.get(g, [])); g in names[c] or names[c].append(g)
    menus = load('counter_menu.json')['rows']; D = load('infinity_discs.json')
    bosses = list(dict.fromkeys(b['name'] for b in D['rows']))
    for b in bosses: ranks.setdefault('%s (Code)' % b, ['%s (Code) %s' % (b, r) for r in 'CBAS\u221e'])
    lists = [('counter %s' % c, n[i:i + 100]) for c, n in sorted(names.items()) for i in range(0, len(n), 100)] + [('menus', [m['name'] for m in menus])] + [('mission by itself', [g]) for g in ranks] + ([('discs', ['%s (Code)' % b for b in bosses])] if bosses else [])
    print('%d names with %d titles, %d counters, %d disc bosses' % (len(ranks), sum(map(len, ranks.values())), len(names), len(bosses)))
    if 'lists' in part:
        A = [(w, l, old.name_list(l), new.name_list(l)) for w, l in lists] + [(g, t, old.rank_list(g, t), new.rank_list(g, t)) for g, t in ranks.items()]
        was = [w for w, l, o, n in A if cut(o)]; now = [w for w, l, o, n in A if cut(n)]
        print('     before: %d of %d lists cut a name (%d lines); widest now %g' % (len(was), len(A), sum(len(cut(o)) for w, l, o, n in A), max(n['w'] for *_, n in A)))
        check('the test sees the fault without the patch', len(was) > 100)
        check('every line of all %d lists (%d lines) stands whole in its box' % (len(A), sum(len(l) for w, l, o, n in A)), not now, now[:5])
        same = [(o, n) for w, l, o, n in A if not cut(o)]; key = lambda d: (d['w'], d['h'], d['x'], d['y'], d['letters'])
        check('a list whose names fit with the game\'s own room is as it was, letter for letter', all(key(o) == key(n) for o, n in same if n['w'] == 270) and all(n['w'] >= 270 for w, l, o, n in A), sum(key(o) != key(n) for o, n in same))
        print('     %d lists keep 270, %d are wider' % (sum(n['w'] == 270 for *_, n in A), sum(n['w'] > 270 for *_, n in A)))
        check('no list reaches the right panel', all(n['x'] + n['w'] < RIGHT for *_, n in A), max(n['x'] + n['w'] for *_, n in A))
    if 'panel' in part:
        # the panel: the texts as CounterFiles.MissionFile orders them, before (name, orders, needs, place) and now (name, place, needs, orders)
        seen = {}; needs = lambda l, e: 'Creatures: LV%d+\n' % e + ('Required: LV%d+' % l if l > 0 else 'No level requirement')
        for c, g, titles, place, level, enemy, orders in M:
            for t in titles: seen.setdefault((t, place, needs(level, enemy), orders))
        for r in load('guardians_counter.json')['rows']: seen.setdefault((r['title'], 'Lesson', r['more'], r['text']))
        for b in bosses:
            seen.setdefault(('Disc: ' + b, 'Code Counter', 'You have one like it already.', 'Hands this disc in. It opens a mission with ' + b + ' for you and your party.'))
            seen.setdefault((b + ' (Code) \u221e', 'Underground Plant', needs(180, 180), ''))
        F = collections.Counter(); wrong = []; lines = collections.Counter(); keep = {}
        for i, (t, p, n, o) in enumerate(seen):
            if i % 23 == 0: F['before'] += bool(faults(old.page(t, o, n, p), 190)); F['of'] += 1
            one, two = new.page(t, p, n, o), new.page(t, p, n, o, second=True)
            f = faults(one, 190) + faults(two, 190); lines[len(lines_of(two))] += 1
            if f: wrong.append((t, f))
        print('     before: %d of %d looked at run over each other or break a word' % (F['before'], F['of']))
        check('the test sees the panel\'s fault without the patch', F['before'] > F['of'] // 2)
        check('both pages of %d missions, ranks and lessons: nothing over anything, no word broken, all inside' % len(seen), not wrong, '%d: %s' % (len(wrong), wrong[:6]))
        print('     lines of orders:', dict(sorted(lines.items())))
        ab = {(g, next(c['text'] for c in load('counters.json')['rows'] if c['counter'] == 360)) for g in ranks} | {(m['name'], m['text']) for m in menus} | {(g, c['text']) for c in load('counters.json')['rows'] for g in (names[c['counter']] or ['Unsafe Passage'])[:3]} | {(c['name'].split('\n')[0], c['text']) for c in load('counters.json')['rows']}
        wrong = [(g, f) for g, x in sorted(ab) for f in [faults(new.about(g, x), 190)] if f]
        check('the counter\'s own panel with %d names and texts' % len(ab), not wrong, '%d: %s' % (len(wrong), wrong[:6]))
    if len(sys.argv) > 4 and 'panel' in part:
        pick = 'Hurricane Subversion (Infinity)'; parum = next(m['missions'] for m in menus if pick in m['missions'])
        m = next(x for x in M if x[1] == pick and x[2][0].endswith(' C')); t = ranks[pick][:4] + ranks[pick][-1:]
        out = {}
        for k, G in (('before', old), ('after', new)):
            args = (m[2][0], m[3], needs(m[4], m[5]), m[6]) if k == 'after' else (m[2][0], m[6], needs(m[4], m[5]), m[3])
            out[k] = {'names': G.name_list(parum), 'ranks': G.rank_list(pick, t), 'page1': G.page(*args), 'page2': G.page(*args, second=True), 'about': G.about(pick, next(c['text'] for c in load('counters.json')['rows'] if c['counter'] == 360))}
            long = max(ranks, key=lambda g: max(sum(WIDTH.get(ord(c), NOGLYPH) + 2 for c in x) for x in ranks[g])); out[k]['longest'] = G.rank_list(long, ranks[long])
        json.dump(out, open(os.path.join(sys.argv[4], 'drawn.json'), 'w', encoding='utf-8'))
    print('%d wrong' % len(bad)); sys.exit(bool(bad))


if __name__ == '__main__': main()
