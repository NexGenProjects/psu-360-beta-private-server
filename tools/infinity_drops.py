"""The (Infinity) missions' drops: their boxes' own lists, and the bonus of sheets/infinity_drops.json (added 2026-12-25). Dev tool, never shipped.

usage: python -X utf8 tools/infinity_drops.py check|go|undo <base file> [--db PSU] [--patch <the PC patch's DATA>] [--dev <game folder's dev>]
  <base file>   the drops without the bonus, as they were found (JSON; made by the first go, kept after): every go counts from it, so a second one adds nothing
  check         changes nothing; says what go would do
  undo          puts the lists back exactly as they were found
Boxes: tools/mission_drops.py --saved keeps a mission's box rows, and these missions had none (their lists were made before the server had filled them), so a broken box
gave nothing. Their rows are worked out as that tool does for the online missions: itemObjectDrop's entry for the box's table and type, at the rank's enemy level, in the
area of the block the box stands in. A list that is neither the base nor the base with a bonus was changed by somebody: it is kept, and named."""
import collections, json, os, re, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import mission_drops as D      # noqa: E402

a = sys.argv; what, BASE = a[1:3]; opt = lambda k, d: a[a.index(k) + 1] if k in a else d
DB = opt('--db', 'PSU'); PATCH = opt('--patch', 'E:/Phantasy Star Universe/PSU Clementine/PSU Game Works Here/DATA'); DEV = opt('--dev', 'E:/Emulators/Xbox 360/Xenia PSU Private EMU/dev')
SHEET = json.load(open(os.path.join(HERE, '..', 'sheets', 'infinity_drops.json'), encoding='utf-8'))
MARK = 'tools/infinity_drops.py'
mg = D.Mongo('127.0.0.1', 27017)
plain = lambda x: json.loads(json.dumps(x))
key = lambda rows: sorted((r['_id'], round(float(r['percent']), 4)) for r in rows)


def items():
    names, aoti = {}, {}
    for f in ('All Items.json', 'Imported Items.json'):
        j = json.load(open(os.path.join(DEV, f), encoding='utf-8'))
        for x in (j if isinstance(j, list) else j.get('items', [])):
            names.setdefault(x['item'].lower(), x['name'])
            if x.get('aoti'): aoti.setdefault(x['aoti'].lower(), x['item'].lower())
    return names, {k: v for k, v in aoti.items() if k not in names}


def areas(name):
    """{block: its area's list}; a boss arena keeps the last area's, a first block without one takes the next's."""
    maps = {b['block']: b['map'] for b in mg.find(DB + '-Missions', name + ' - Blocks')}; got, last = {}, None
    for bn in sorted(maps):
        m = re.match(r'([a-z]{2})(\d{4})', D.PM.OM.own_code(maps[bn]))
        af = D.area_file(D.Q.AREAS.index(m.group(1)), int(m.group(2))) if m and m.group(1) in D.Q.AREAS else None
        last = got[bn] = af if af is not None else last
    first = next((got[b] for b in sorted(got) if got[b] is not None), None)
    return {b: first if v is None else v for b, v in got.items()}


def box_rows(T, names, aoti, name, rank, level):
    where, sets = areas(name), collections.defaultdict(collections.Counter)
    for b in mg.find(DB + '-Boxes', name): sets[(int(b.get('dropTable', 0)), int(b.get('dropType', 0)))][where.get(b['block'])] += 1
    out, mid = [], D.slug(name) + '-' + rank.lower()
    for (tab, typ), grp in sorted(sets.items()):
        mix = collections.Counter()
        for af, n in grp.items():
            for c, p in D.box_drop(T, tab, typ, level, af).items(): mix[aoti.get(c, c)] += p * n / sum(grp.values())
        for c, p in sorted(mix.items(), key=lambda x: -x[1]):
            if c not in names or p < 0.000005: continue
            out.append(collections.OrderedDict([('_id', '%s:type-%d:%d:%s' % (mid, typ, tab, c)), ('name', names[c]), ('percent', round(p * 100, 4)), ('amount', 1), ('kind', 'box'), ('boxType', typ), ('table', tab),
                       ('item', c), ('tier', 'Common'), ('mission', mid), ('missionTitle', name + ' ' + rank), ('howItWorks', D.BOX_HOW), ('dropsBy', D.MARK), ('source', 'PC patch itemObjectDrop + su_ItemAreaDrop, level %d' % level)]))
    return out


def better(rows, factor):
    """One list with the bonus: a roll's good things times factor, up to the cap; the rest makes room only past 100."""
    rolls = collections.defaultdict(list); out = [collections.OrderedDict(r) for r in rows]
    for r in out: rolls[(r['kind'], r.get('enemy'), r.get('boxType'), r.get('roll', r.get('table')))].append(r)
    for rs in rolls.values():
        good = [r for r in rs if r['item'][:2] in SHEET['good']]; rest = [r for r in rs if r['item'][:2] not in SHEET['good']]
        g, o = sum(float(r['percent']) for r in good), sum(float(r['percent']) for r in rest)
        if not g: continue
        f = max(1.0, min(factor, SHEET['cap'] / g)); room = 100 - g * f; h = min(1.0, room / o) if o else 1.0
        for r in good: r['percent'] = round(float(r['percent']) * f, 4)
        for r in rest: r['percent'] = round(float(r['percent']) * h, 4)
    return out


def editor(rows, rank):
    """The Missions row's copy of a list, for the Level Editor."""
    out = []
    for d in rows:
        box = d['kind'] == 'box'
        out.append(collections.OrderedDict([('kind', d['kind']), ('from', str(d['boxType']) if box else d['enemy']), ('item', d['item']), ('name', d['name']), ('percent', d['percent']), ('amount', d.get('amount', 1)),
                   ('amountMax', d.get('amountMax', 0)), ('rank', rank), ('roll', int(d['table']) if box else int(d.get('roll', 1))), ('table', int(d['table']) if box else 0), ('by', D.MARK)]))
    return out


def factor(name, rank):
    if not SHEET['on']: return 1.0
    return 1 + (SHEET['urgent']['percent'] if name in SHEET['urgent']['missions'] else SHEET['bonus'][rank]) / 100.0


def main():
    base = json.load(open(BASE, encoding='utf-8')) if os.path.exists(BASE) else {}
    docs = {m['_id']: m for m in mg.find(DB + '-Missions', 'Missions') if m['_id'].endswith('(Infinity)')}
    if what == 'undo':
        for n, b in base.items():
            if n not in docs: continue
            for lst, x in b['lists'].items(): put(lst, x['found'])
            mg.set(DB + '-Missions', 'Missions', n, {'drops': b['editor']})
        print('as found again:', sum(n in docs for n in base), 'missions'); return
    T = D.Tables(PATCH); names, aoti = items(); todo, same, kept, new_boxes = {}, 0, [], 0
    for n, doc in sorted(docs.items()):
        b = base.get(n) or {'editor': plain(doc['drops']), 'lists': {}}; want, ed, ok = {}, [], True
        for r in doc['ranks']:
            rank, level = r['rank'], int(r.get('enemyLevel') or 1); lst = D.drop_list(n, rank); live = plain(mg.find(DB + '-Drops', lst)); x = b['lists'].get(lst)
            if x is None:
                x = b['lists'][lst] = {'found': live, 'base': live + ([] if any(d['kind'] == 'box' for d in live) else plain(box_rows(T, names, aoti, n, rank, level)))}
                new_boxes += len(x['base']) - len(live)
            w = plain(better(x['base'], factor(n, rank))); known = [key(x['found']), key(x['base']), key(w)] + [key(v) for v in x.get('was', [])]
            if key(live) not in known: ok = False
            if key(live) != key(w): want[lst] = w
            ed += editor(w, rank)
        if not ok: kept.append(n); continue
        if not want: same += 1; base[n] = b; continue
        for lst, w in want.items(): b['lists'][lst].setdefault('was', []).append(w)
        base[n] = b; todo[n] = (want, ed)
    print(len(docs), 'missions:', same, 'as they should be,', len(todo), 'to change;', new_boxes, 'box rows to add; kept, changed by somebody:', kept)
    if what != 'go' or not todo: return
    tmp = BASE + '.new'; json.dump(base, open(tmp, 'w', encoding='utf-8'), ensure_ascii=False); os.replace(tmp, BASE)      # first the way back, then the change
    for n, (want, ed) in todo.items():
        for lst, w in want.items(): put(lst, w)
        mg.set(DB + '-Missions', 'Missions', n, {'drops': ed})
    bad = [l for n, (want, _) in todo.items() for l, w in want.items() if key(mg.find(DB + '-Drops', l)) != key(w)]
    print('written:', len(todo), 'missions; read back and not the same:', bad)


def put(lst, rows):
    old = [d['_id'] for d in mg.find(DB + '-Drops', lst)]
    if old: mg.delete(DB + '-Drops', lst, old)
    if rows: mg.insert(DB + '-Drops', lst, [collections.OrderedDict(r) for r in rows])


main()
