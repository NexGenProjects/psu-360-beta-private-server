"""sheets/enemy_drops.json for every sheets/enemies.json enemy, from the games' own itemEnemyDrop tables (rewritten 2026-12-23: the 2026-12-21 version
read "two rows a kind", which is not how the file is laid out, and gave Lapucha, Badira, Naval, Golmoro, Vanda, Gaozoran, Volfu, Jishagara other kinds' rows).

  rows        PSU AOTI's drops (the PC patch's tables, value for value the same as AOTI 360's), read and worked out by tools/mission_drops.py
  beta_rows   the beta's own (itemEnemyDrop.ynr, below)
  drop_rules  aoti or beta: the set the server uses (tools/gen.py, server/Data/Loot.cs, tools/preflight.py). Run tools/gen.py after changing it.
  former      rows this sheet had before, "enemy|roll|item|percent|amount": tools/mission_drops.py --saved tells a host's edit from an old copy by them

The beta's file: root {u16 item rows (50), u16 kinds (94), ptr, ptr}; item row 0x10 {u32 item[3], u16 cut[2]}; kind 0x18 {u16 kind, u16 item row,
u16 nothing, u16 meseta, u16 area, u16 rare, u32 meseta low, high, u32 rare item}. A kill gives one thing (821CEEE8): a roll of 0-50000 up to
'nothing' nothing, up to 'meseta' low-high Meseta, up to 'area' the area's list, above it an item: a second roll above 'rare' the rare item, else
the item row's.
A sheet has one level and no area, and each roll must total 100 (tools/preflight.py). So: AOTI's at LEVEL, with the area list of the area the
enemy is met in most (HOME); the share that gives nothing is joined to the Meseta share, with the amount cut so a kill's average stays the same
(1 Meseta where the table gives none). The beta's area share counts as nothing. Every item's own chance is exact. A mission's own lists
(tools/mission_drops.py) have the real level, area and empty kills. An enemy AOTI has no row for drops as DROPS_AS says there, else as the beta's own.

usage: python -I tools/enemy_drops_add.py <beta itemEnemyDrop.ynr> <PC patch DATA folder> <dev/All Items.json> [rules=aoti|beta] [forms=<out.json>] [write]
  forms   also writes the high-level forms' rows (FORMS), which have no sheets/enemies.json row"""
import collections, json, os, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import mission_drops as MD      # noqa: E402

SHEET = os.path.join(HERE, '..', 'sheets', 'enemy_drops.json')
LEVEL = 20          # about the middle of the missions' C ranks
# the area most of each enemy's spawns are in, counted over the missions that roll this sheet (2026-12-23); any other: sb
HOME = {k: a for a, ids in {
    'sf': 'koltova vahra distova shagreece gol-dolva', 'mf': 'polty', 'mc': 'rappy', 'st': 'sendillan ageeta armed-taguba armed-ozuna bysha-type-koh21 bysha-type-otsu32 dilnazen',
    'sr': 'seed-vance seedorachio olgohmon golmoro badira polavohra svaltus galvapas volfu orgdus jarba', 'sk': 'ollaka goshin tengohg', 'sn': 'gohmon',
    'sc': 'gohma-dilla dg rogues-male rogues-female hiru-vol no-vol do-vol', 'sp': 'gsm05-seeker amfsolda amfassault gsm05b-bomalta',
    'si': 'grinna-bete-c kamatoze kagajibari bugges gsm05m-tirentos seedmagashi', 'sv': 'lapucha kog-nadd',
    'sd': 'vanda jishagara naval bul-buna bil-de-vear drua-gohra amfkanohne', 'sm': 'zoona gohma-methna bug bugge'}.items() for k in ids.split()}
FORMS = [('bel-pannon', 'pannon', 5, 50, 200), ('go-vahra', 'vahra', 10, 50, 200), ('vanda-merha', 'vanda', 15, 50, 150), ('vanda-orga', 'vanda', 1, 151, 200),
         ('deljaban', 'delsaban', 17, 50, 200), ('seed-vitace', 'seed-vance', 49, 50, 200), ('zamvapas', 'galvapas', 77, 50, 200)]


def beta_table(path):
    d = open(path, 'rb').read()
    root = struct.unpack('>I', d[8:12])[0]
    n, k, p1, p2 = struct.unpack('>HHII', d[root:root + 12])
    items = [(['%08x' % c for c in struct.unpack('>3I', d[0x1C + 16 * i:0x28 + 16 * i])], struct.unpack('>2H', d[0x28 + 16 * i:0x2C + 16 * i])) for i in range(n)]
    kinds = {}
    for i in range(k):
        o = 0x1C + p2 - p1 + 0x18 * i
        kind, row, nothing, meseta, area, rare, lo, hi, code = struct.unpack('>6H3I', d[o:o + 24])
        kinds[kind] = (row, nothing, meseta, area, rare, lo, hi, '%08x' % code)
    return items, kinds


def beta_drop(table, kind):
    """One kill: {code: chance}, [(chance, low, high Meseta)]."""
    items, kinds = table
    row, nothing, meseta, area, rare, lo, hi, code = kinds[kind]
    item, got = (50000 - max(nothing, meseta, area)) / 50000.0, collections.Counter()
    if item > 0:
        got[code] += item * (50000 - rare) / 50000.0
        for c, p in MD.pick(items[row][1], items[row][0]).items():
            got[c] += item * rare / 50000.0 * p
    got.pop('00000000', None)
    return got, [((meseta - nothing) / 50000.0, lo, max(lo, hi - 1))] if meseta > nothing else []


def sheet_rows(eid, drop, names, details, source):
    items, meseta = drop
    out, total = [], 0.0
    for c, p in sorted(items.items(), key=lambda x: (-x[1], x[0])):
        pct = round(p * 100, 2)
        if c not in details or c not in names or pct <= 0:
            continue
        out.append((c, names[c], pct, 1))
        total += pct
    left = round(100 - total, 2)
    if left > 0:
        each = sum(p * (lo + hi) / 2.0 for p, lo, hi in meseta)         # a kill's average Meseta
        out.append((MD.MESETA, 'Meseta', left, max(1, int(round(each / left * 100)))))
    return [collections.OrderedDict([('id', '%s-%d' % (eid, i + 1)), ('enemy', eid), ('roll', 1), ('item', c), ('name', n), ('percent', p), ('amount', a),
                                     ('tier', 'Common'), ('source', source)]) for i, (c, n, p, a) in enumerate(out)]


def main():
    a = sys.argv
    opt = {x.split('=', 1)[0]: x.split('=', 1)[1] for x in a[4:] if '=' in x}
    beta, T = beta_table(a[1]), MD.Tables(a[2])
    names = {x['item'].lower(): x['name'] for x in json.load(open(a[3], encoding='utf-8'))}
    load = lambda n: json.load(open(os.path.join(HERE, '..', 'sheets', n), encoding='utf-8'), object_pairs_hook=collections.OrderedDict)
    details = {x['item'] for x in load('item_details.json')['rows']}
    enemies = load('enemies.json')['rows']
    kind_of = {e['id']: e['kind'] for e in enemies}
    text = open(SHEET, encoding='utf-8').read()
    s = json.loads(text, object_pairs_hook=collections.OrderedDict)
    rules = opt.get('rules', s.get('drop_rules', 'aoti'))
    if rules not in ('aoti', 'beta'):
        raise SystemExit('rules: aoti or beta')

    def aoti(eid, kind, level, home):
        kind = MD.OWN_KIND.get(eid, kind)
        use, note = kind, ''
        if kind not in T.kinds and eid in MD.DROPS_AS:
            use, note = kind_of[MD.DROPS_AS[eid]], ' (as %s: AOTI has no row for kind %d)' % (MD.DROPS_AS[eid], kind)
        if use not in T.kinds and eid in kind_of:
            return sheet_rows(eid, beta_drop(beta, kind_of[eid]), names, details, 'beta itemEnemyDrop.ynr kind %d (AOTI has no row for it)' % kind_of[eid])
        area = HOME.get(home, 'sb')
        return sheet_rows(eid, MD.enemy_drop(T, use, level, MD.Q.AREAS.index(area) - 6), names, details,
                          'AOTI itemEnemyDrop kind %d%s + su_ItemAreaDrop %s, level %d' % (use, note, area, level))

    def betas(eid, kind):
        return sheet_rows(eid, beta_drop(beta, kind), names, details, 'beta itemEnemyDrop.ynr kind %d' % kind)

    sets = [[r for e in enemies for r in f(e)] for f in (lambda e: aoti(e['id'], e['kind'], LEVEL, e['id']), lambda e: betas(e['id'], e['kind']))]
    now = {json.dumps(r, sort_keys=True) for part in sets for r in part}
    former = list(s.get('former', []))
    for r in s['rows'] + s.get('beta_rows', []):
        line = '|'.join(str(r[k]) for k in ('enemy', 'roll', 'item', 'percent', 'amount'))
        if json.dumps(r, sort_keys=True) not in now and line not in former:
            former.append(line)
    out = collections.OrderedDict()
    for k, v in s.items():
        if k in ('drop_rules', 'beta_rows', 'former'):
            continue
        if k == 'about':
            v = ("What each enemy can drop. rows: PSU AOTI's drops (the PC patch's itemEnemyDrop and area lists) at level %d; beta_rows: the beta's own itemEnemyDrop.ynr; "
                 "drop_rules: aoti or beta, the set the server uses (run tools/gen.py after changing it). Both are written by tools/enemy_drops_add.py, which says how the files are read. "
                 "One roll a kill: percent is each item's chance in it; a kill that gives nothing in the game is part of the Meseta row here, with the amount cut so the average stays the same. "
                 "amount: how many land, for meseta the sum. tier: which loot table on the flow chart it sits in; the game's files have none, so every row is Common. "
                 "A mission with drops of its own (MongoDB, '<base>-Drops', ownDrops) uses those, not this sheet: tools/mission_drops.py writes them with the real level and area. "
                 "Any other mission's list there is a copy of this sheet, made when missing and never overwritten. former: rows this sheet had before (enemy|roll|item|percent|amount)." % LEVEL)
        if k == 'rows':
            out['drop_rules'], out['rows'], out['beta_rows'], out['former'] = rules, sets[0], sets[1], former
        else:
            out[k] = v
    print('%s: %d AOTI rows, %d beta rows for %d enemies; %d former' % (rules, len(sets[0]), len(sets[1]), len(enemies), len(former)))
    if 'forms' in opt:
        f = [collections.OrderedDict([('id', i), ('form_of', base), ('kind', k), ('from_level', lo), ('to_level', hi), ('rows', aoti(i, k, lo, base)), ('beta_rows', betas(i, k))])
             for i, base, k, lo, hi in FORMS]
        open(opt['forms'], 'w', encoding='utf-8', newline='\n').write(json.dumps(f, indent=1, ensure_ascii=False) + '\n')
    if 'write' in a[4:]:
        line = text.split('\n')[1]
        open(SHEET, 'w', encoding='utf-8', newline='\n').write(json.dumps(out, indent=len(line) - len(line.lstrip(' ')), ensure_ascii=False) + '\n')
        print('written')


if __name__ == '__main__':
    main()
