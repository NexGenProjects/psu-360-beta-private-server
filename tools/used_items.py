"""The game files' part of the used items (added 2026-12-26: "some of the items from the full game arent fully implemented such as the koltova juice", "description of those items in the current server are not
correct", "Yes, bring them in"). What the items do is the server's (server/Data/UsedItems.cs); the game's files get
 - foods: the 33 drinks and sweets AOTI dropped become items: stars and a price (Sega's row, name and texts are in the beta; Sonic Gum has both already).
 - texts: every synthesis board says what its recipe asks for, in AOTI's words, the 44 boards of kinds 10-12 too, which had none (three groups more in itemExplaneIndex; the game patch rows boards-explain-* look
   there); Sega's slips that AOTI mended.
 make <folder>                  works it all out (used_items.json; a release is such a folder, never changed afterwards)
 check|go|undo <folder>         [--data <DATA folder>] [--game <game folder>] [--locked] [--all]
 sheets                         the foods' rows in item_details, item_values, item_catalog and casino (consumables.json: tools/consumables.py)
undo takes only this tool's work out, whatever tools/unused_weapons.py, aoti_boards.py, yak_maga.py or new_class.py did before or after."""
import json, os, re, shutil, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import consumables as F        # noqa: E402
import item_explain as X       # noqa: E402
import pc_items as P           # noqa: E402
import pspi_clothes as C       # noqa: E402
import unused_weapons as U     # noqa: E402  (its Game: the files as they are and as they will be)

KEPT, TAG, LANGS = 'Used items backup', 'tools/used_items.py', U.LANGS
FOODS = ['0303%02x00' % i for i in [1, *range(3, 0xB), 0xE, *range(0x11, 0x16), 0x18, *range(0x1D, 0x2E)]]
STRANGE = {'0303%02x00' % i for i in range(0x1E, 0x2E)}      # the ones that hurt or make ill
IN_ALREADY = {'03031d00'}      # Sonic Gum: tools/pc_items.py brought it in
STARS, PRICES, COINS = {'03031800': 4}, {'03031800': 500}, {'03031800': 30, '03031d00': 30}      # Cosmo Drop, the better Star Drop; the rest as their like
MENDED = ('04070000', '05010500', '05080200', '050a0200', '09021300', '0a030d00', '01190c03', '01190d03')      # Sega's slips, and two wands with no text
NEW_KINDS, GROUP = (10, 11, 12), 38      # their names' groups in ItemGeneralText; their texts' in the index from now on
PICK = {'photon': {'AE': '??? photon', 'F': 'Photon ???', 'G': '??? Photon'}, 'ore': {'AE': '??? Ore', 'F': 'Minerai de ???', 'G': '??? Erz'}}
HEAD = {'AE': re.compile(r'^(.*?)\s*☆(\d+)\s*$'), 'F': re.compile(r'^(.*?)\s*(\d+)☆\s*$'), 'G': re.compile(r'^(.*?)\s*☆(\d+)\s*$')}
stars = lambda c: STARS.get(c, 1 if c in STRANGE else 2)
price = lambda c: PRICES.get(c, 100 if c in STRANGE else 200)
general = P.EXPLAIN_LISTS.index('ItemGeneralText_AE.bin')


def load(n): return json.load(open(os.path.join(P.SHEETS, n + '.json'), encoding='utf-8'))


# ---------------------------------------------------------------- what the texts should be

class Aoti:
    """AOTI's explanations of the same item (the PC game's archives through AOTI 360's index: tools/item_explain.py)."""
    def __init__(self): self.pc = X.Pc()

    def text(self, l, c):
        f, h, line = P.aoti_text_place(c); k = P.EXPLAIN_LISTS.index(f)
        if h >= self.pc.xi.n[k] or line >= self.pc.xi.size(k, h, self.pc.count): return ''
        d, e = self.pc.afs[l]; o, s = e[self.pc.xi.first(k, h) + line]; return X.entry_text(d[o:o + s]) or ''


def kinds_words(aoti, syn):
    """{the English name of a weapon's kind: {language: its name}}, from AOTI's own boards."""
    out = {}
    for r in syn:
        heads = {l: HEAD[l].match(aoti.text(l, r['board']).split('\n')[0]) for l in LANGS}
        if all(heads.values()): out.setdefault(heads['AE'][1], {l: m[1] for l, m in heads.items()})
    return out


def used(row): return [(m['how'], list(dict.fromkeys(c['item'] for c in m['choices']))) for m in row['materials'] if m['how']]


def lines(g, l, row):
    """A recipe's materials as a board's text names them."""
    out = []
    for how, items in used(row):
        kind = {'0701': 'photon', '0708': 'ore'}.get(items[0][:4]) if how == 1 and len(items) > 1 else None
        if how == 1 and len(items) > 1 and not kind: return None      # wood the player picks: Sega's own boards, whose texts are right
        out.append(PICK[kind][l] if kind else g.text(l, items[0]).strip())
    return out


def fits(text, want): return [x.strip() for x in (text or '').split('\n')][-len(want):] == want and len((text or '').split('\n')) == len(want) + 1


def board_texts(g, aoti):
    """{board: {language: text}} for every weapon and shield board whose text doesn't say its recipe, or not in AOTI's shape."""
    syn = [r for r in load('synthesis')['rows'] if int(r['board'][2:4], 16) in (1, 2, 3, 4, 7, *NEW_KINDS)]; words, out = kinds_words(aoti, syn), {}
    for r in syn:
        c = r['board']; new = int(c[2:4], 16) in NEW_KINDS; now = '' if new else g.explain('AE', c) or ''; want = lines(g, 'AE', r)
        if want is None: continue
        m = re.search(r'☆(\d+)', now); n = g.common.get(r['product']) + 1
        if fits(now, want) and m and int(m[1]) == n and 'brd' not in now: continue
        kind = (HEAD['AE'].match(aoti.text('AE', c).split('\n')[0]) or HEAD['AE'].match(' '.join(now.split('\n')[:2 if '☆' not in now.split('\n')[0] else 1])) or ['', ''])[1].replace(' brd', '')
        kind = 'Line shield board' if c[2:4] == '04' else kind
        if kind not in words: raise SystemExit('%s %s: no word for its kind (%r)' % (c, r['board_name'], kind))
        out[c] = {l: '\n'.join([('%s %d☆' if l == 'F' else '%s ☆%d') % (words[kind][l], n)] + lines(g, l, r)) for l in LANGS}
    return out


def make(folder):
    g, aoti = U.Game(P.DATA), Aoti(); texts = board_texts(g, aoti)
    for c in MENDED:
        t = {l: aoti.text(l, c) for l in LANGS}
        if g.explain('AE', c) != t['AE']: texts[c] = t if c[:4] == '0119' else {'AE': t['AE']}
    now = {c: {l: (g.explain(l, c) or '') if int(c[2:4], 16) not in NEW_KINDS or c[:2] != '0d' else '' for l in t} for c, t in texts.items()}
    groups = [1 + max(int(c[4:6], 16) for c in texts if c[:4] == '0d%02x' % k) for k in NEW_KINDS]
    os.makedirs(folder, exist_ok=True); path = os.path.join(folder, 'used_items.json')
    if os.path.exists(path): raise SystemExit(path + ' is there already: such a folder is never changed, take a new one')
    out = {'foods': [{'code': c, 'name': g.text('AE', c), 'stars': stars(c), 'price': price(c)} for c in FOODS if c not in IN_ALREADY], 'groups': groups, 'texts': {c: {l: [now[c][l], t[l]] for l in t} for c, t in sorted(texts.items())},
           'patch': {r['address'][2:]: r['value'].replace('0x', '') for r in load('game_patch')['rows'] if r['id'].startswith('boards-explain-')}}
    with open(path, 'w', encoding='utf-8', newline='\n') as f: json.dump(out, f, indent=1, ensure_ascii=False)
    print('%d foods, %d texts (%d of them of boards that had none)' % (len(out['foods']), len(texts), sum(c[:4] in ('0d0a', '0d0b', '0d0c') for c in texts)))


# ---------------------------------------------------------------- into the game's files

def state(data): return P.read_json(os.path.join(data, KEPT, 'made.json'), {})
def has_groups(g): return g.index.n[general] > GROUP


def index_grow(g, firsts):
    """Room for the three groups behind the list's last; one between, which nothing asks for, begins where they do."""
    f = P.by_name(g.param, 'itemExplaneIndex'); n = g.index.n[general]; grew = (GROUP + 3 - n) * 2
    if grew % 4: raise SystemExit('itemExplaneIndex has %d groups for ItemGeneralText, not 37; nothing changed' % n)
    f.insert(g.index.at[general] + n * 2, bytes(grew)); at = f.u32(f.root() + general * 4)
    for i in range(n, GROUP): f.set16(at + i * 2, firsts[0])
    for i, v in enumerate(firsts): f.set16(at + (GROUP + i) * 2, v)
    g.index = X.Index(f, g.orig(g.data)); return n


def put(g, want, st):
    rep, own = [], st.setdefault('own', {})
    for o in want['foods']:
        U.rarity(g, o['code'], o['stars'], own, rep); U.price(g, o['code'], o['price'], own, rep)
    if not has_groups(g):
        parts = {l: X.afs_parts(g.raw[U.EXPL[l]]) for l in LANGS}; n = len(parts['AE'][0])
        if any(len(p[0]) != n for p in parts.values()) or n + sum(want['groups']) > X.CAP: raise SystemExit('the explanation archives differ in length or have no room; nothing changed')
        firsts = [n + sum(want['groups'][:i]) for i in range(3)]; empty = X.entry_bytes('')
        for l in LANGS: g.raw[U.EXPL[l]] = X.afs_build(parts[l][0] + [empty] * sum(want['groups']), parts[l][1], l); g.grown = True
        own['groups'] = [n, sum(want['groups']), index_grow(g, firsts)]; rep.append('room for the texts of %d boards\' numbers, from entry %d' % (sum(want['groups']), n))
    for c, t in want['texts'].items():
        for l, (_, new) in t.items():      # whatever stood there: undo puts just that back
            have = g.explain(l, c) or ''
            if have == new: continue
            own.setdefault('text %s %s' % (l, c), [have, new])[1] = new; g.entries[l][g.entry(c)] = X.entry_bytes(new)
            if l == 'AE': rep.append('%s: %s' % (c, new.replace('\n', ' / ')))
    finish(g)
    return rep


def finish(g):
    raw = dict(g.raw); g.finish()
    if getattr(g, 'grown', False):
        for l in LANGS: g.new.setdefault(U.EXPL[l], raw[U.EXPL[l]])


def problems(g, want):
    bad = []
    for o in want['foods']:
        if g.common.get(o['code']) != o['stars'] or P.value_get(g.values, o['code'])[0] != o['price']: bad.append('%s %s: stars or price' % (o['code'], o['name']))
        if not g.text('AE', o['code']).strip() or not (g.explain('AE', o['code']) or '').strip(): bad.append('%s: no name or text' % o['code'])
    if not has_groups(g): return bad + ['the boards of kinds 10 to 12 have no texts'] + ['%s: its text' % c for c, t in want['texts'].items() if c[:4] not in ('0d0a', '0d0b', '0d0c') and any(g.explain(l, c) != v[1] for l, v in t.items())]
    return bad + ['%s: its text' % c for c, t in want['texts'].items() if any(g.explain(l, c) != v[1] for l, v in t.items())]


def take_out(g, st, want):
    rep, own = [], st.get('own', {})
    for k, v in own.items():
        w = k.split()
        if w[0] == 'stars' and g.common.get(w[1]) == v: g.common.set(w[1], 0xC0)
        elif w[0] == 'price' and P.value_get(g.values, w[1])[0] == v:
            slot, key = P.value_slot(g.values, w[1]); n, at = g.values.u16(slot), g.values.u32(slot + 4); ks = [g.values.u32(at + i * 8) for i in range(n)]
            C.cut(g.values, at + ks.index(key) * 8, 8); slot, _ = P.value_slot(g.values, w[1]); g.values.set16(slot, n - 1)
        elif w[0] == 'text' and w[2][:4] not in ('0d0a', '0d0b', '0d0c') and g.explain(w[1], w[2]) == v[1]: g.entries[w[1]][g.entry(w[2])] = X.entry_bytes(v[0]); rep.append('%s %s: its text from before' % (w[1], w[2]))
    if 'groups' in own and has_groups(g):
        first, n, was = own['groups']; parts = {l: X.afs_parts(g.raw[U.EXPL[l]]) for l in LANGS}
        if g.index.first(general, GROUP) == first and all(len(p[0]) == first + n for p in parts.values()):
            for l in LANGS: g.raw[U.EXPL[l]] = X.afs_build(parts[l][0][:first], parts[l][1], l); g.grown = True
            f = P.by_name(g.param, 'itemExplaneIndex'); C.cut(f, g.index.at[general] + was * 2, (GROUP + 3 - was) * 2); g.index = X.Index(f, g.orig(g.data)); rep.append('the %d entries for boards of kinds 10 to 12 out' % n)
        else: rep.append('something else stands behind the texts of kinds 10 to 12: they stay (without the game patch rows nobody reads them)')
    finish(g)
    return rep


def others(g, want):
    """Everything else in the files, to be the same afterwards."""
    mine = {o['code'] for o in want['foods']}; o = U.others(g, []); texts = {g.entry(c) for c in want['texts'] if g.entry(c) is not None}
    o['stars'] = {k: v for k, v in o['stars'].items() if '%02x%02x%02x%02x' % (k[0], k[2], k[3], k[1]) not in mine}; o['prices'] = {k: v for k, v in o['prices'].items() if '%08x' % k[2] not in mine}
    for l in LANGS: d = g.raw[U.EXPL[l]]; o['texts ' + l] = [C.sha(d[a:a + s]) if i not in texts else '' for i, (a, s) in enumerate(P.read_afs(d)[0])]
    return o


def lacks(want, game):
    out, patch = [], os.path.join(game, 'patches', '534507E9 - PSU Private Server.patch.toml'); t = open(patch, encoding='utf-8').read().lower() if os.path.exists(patch) else ''
    if any(v.lower() not in t for v in want['patch'].values()): out.append('the GAME PATCH installed does not look for the texts of the boards of kinds 10 to 12 (rows boards-explain-*)')
    exe = os.path.join(game, 'psu-private-server', 'PSUPrivateServer.exe'); b = open(exe, 'rb').read() if os.path.exists(exe) else b''
    if 'a Scape Doll raises them'.encode('utf-16-le') not in b: out.append('the SERVER installed does not know what these items do')
    return out


def main():
    a = sys.argv[1:]; what = a[0] if a else ''; opt = lambda k, d: os.path.abspath(a[a.index(k) + 1]).replace('\\', '/') if k in a else d
    if what == 'sheets': return sheets()
    if what not in ('make', 'check', 'go', 'undo') or len(a) < 2: raise SystemExit(__doc__)
    folder, data = os.path.abspath(a[1]), opt('--data', P.DATA); P.DATA = data
    if what == 'make': return make(folder)
    want = json.load(open(os.path.join(folder, 'used_items.json'), encoding='utf-8')); game = opt('--game', P.GAME if C.is_game(data) else ''); short = lacks(want, game) if game else []; brief = lambda L: C.brief(L, '--all' in a)
    for x in short: print('NOT READY:', x)
    if what == 'check':
        if game and not short: print('ready: the patch and the server installed are ones these files fit')
        bad = problems(U.Game(data), want)
        if not bad: print('all in: %d foods, %d texts' % (len(want['foods']), len(want['texts']))); return
        print('%d thing(s) not in:' % len(bad)); print('\n'.join('  ' + b for b in brief(bad))); return
    if P.game_running() and C.is_game(data): raise SystemExit('close the game first (it reads these files when it starts)')
    with U.Locks(data, '--locked' not in a):
        g, st, kept = U.Game(data), state(data), os.path.join(data, KEPT); raw = dict(g.raw)
        if what == 'go':
            if short: raise SystemExit('nothing changed')
            before = others(g, want); rep = put(g, want, st)
            g.new = {n: b for n, b in g.new.items() if b != raw[n]}
            if g.new:
                os.makedirs(kept, exist_ok=True); sums = st.setdefault('files', {})
                for n in g.new:
                    P.backup(n)
                    if n in sums: sums[n] = {'before': sums[n]['before'], 'after': C.sha(g.new[n])} if sums[n]['after'] == C.sha(raw[n]) else {'before': '', 'after': ''}; continue
                    with open(os.path.join(kept, n), 'wb') as f: f.write(raw[n])
                    sums[n] = {'before': C.sha(raw[n]), 'after': C.sha(g.new[n])}
                with open(os.path.join(kept, 'made.json'), 'w', encoding='utf-8') as f: json.dump(st, f, indent=1)
                C.write(data, g.new, raw)
            U.Game.first.clear(); back = U.Game(data); after = others(back, want); after['tables'] = {k: v for k, v in after['tables'].items()}; bad = problems(back, want) + U.same(before, after)
            if bad: raise SystemExit('read back wrong, run undo: ' + '; '.join(bad[:20]))
            print('\n'.join(brief(rep)) or 'everything is in already'); print('written:', ', '.join(g.new) or 'nothing'); print('read back: they are in, everything else is as it was')
        else:
            if not st: print('nothing of this tool is in the game files'); return
            rep = take_out(g, st, want)
            for n, s in st.get('files', {}).items():
                p = os.path.join(kept, n)
                if s['after'] and s['after'] == C.sha(raw[n]) and os.path.exists(p) and C.sha(open(p, 'rb').read()) == s['before']: g.new[n] = open(p, 'rb').read(); rep.append(n + ': the very bytes from before')
            g.new = {n: b for n, b in g.new.items() if b != raw[n]}; C.write(data, g.new, raw); shutil.rmtree(kept, ignore_errors=True); print('\n'.join(brief(rep))); print('written:', ', '.join(g.new) or 'nothing')


# ---------------------------------------------------------------- the server's sheets

def sheets():
    g = U.Game(P.DATA); table = F.table(g.param); empty = {'equip': '0' * 32, 'pp_seconds': 0, 'grind_pp': '0' * 20, 'grind_atp': '0' * 20}; src = 'itemConsumeParam.ynr, the beta\'s own row; stars and price ours, as Fruit Juice and its like; ' + TAG; det, val, cat = [], [], []
    for c in FOODS:
        if c in IN_ALREADY: continue
        r = table[c]; sell = P.sell_of(P.value_get(g.values, c)[1], price(c)); name = g.text('AE', c)
        det.append({'id': 'item-' + c, 'item': c, 'detail': (bytes(4) + r[:4] + r[5:3:-1] + r[6:] + bytes(12)).hex(), 'tail': (bytes([r[1], 0, 0, 0, 0, 0, 0, 0, F.category(r)]) + bytes(11)).hex(), **empty, 'source': src})
        val.append({'id': 'value-' + c, 'item': c, 'price': price(c), 'sell': sell, 'source': src}); cat.append({'id': 'item-' + c, 'item': c, 'name': name, 'folder': 'Consumables - Other', 'price': price(c), 'sell': sell, 'source': src})
    d = load('casino'); prizes = [r for r in d['rows'] if r['kind'] == 'prize' and TAG not in r['source']]; n = len(prizes)
    prize = [{'id': 'prize-' + c, 'kind': 'prize', 'number': n + i, 'group': 'Strange food' if c in STRANGE else 'Drinks and sweets', 'item': c, 'name': g.text('AE', c), 'label': '%s: %d' % (g.text('AE', c), COINS.get(c, 10 if c in STRANGE else 20)),
              'price': COINS.get(c, 10 if c in STRANGE else 20), 'purpose': g.text('AE', c), 'source': 'the item: consumables.json; the place and the price: our own choice, as the 13 others; request 2026-12-26: \'Yes, bring them in\'; ' + TAG} for i, c in enumerate(FOODS)]
    for f, new, key in (('item_details', det, 'item'), ('item_values', val, 'item'), ('item_catalog', cat, 'item'), ('casino', prize, 'id')):
        path = os.path.join(P.SHEETS, f + '.json'); text = open(path, encoding='utf-8', newline='').read(); s = json.loads(text)
        if f == 'casino': s = {**{k: v for k, v in s.items() if k != 'rows'}, 'foods_on': s.get('foods_on', 1), 'rows': s['rows']}
        keep = [r for r in s['rows'] if TAG not in r.get('source', '')]; nl = '\r\n' if '\r\n' in text else '\n'
        at = max(i for i, r in enumerate(keep) if r['kind'] == 'prize') + 1 if f == 'casino' else len(keep); s['rows'] = keep[:at] + new + keep[at:]; out = (json.dumps(s, indent=1, ensure_ascii=False) + ('\n' if text.endswith('\n') else '')).replace('\n', nl)
        if out != text:
            with open(path, 'w', encoding='utf-8', newline='') as h: h.write(out)
        print(f, len(new), 'rows')


if __name__ == '__main__':
    main()
