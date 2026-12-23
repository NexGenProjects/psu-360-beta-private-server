"""Puts the enemies of a newer mission list into the missions already saved in MongoDB (added 2026-12-23), so a better stand-in, an enemy's own row, its
element and its level offset arrive without importing the mission again: only "enemies" and "waves" of a group change, and only where the group still
holds what the older list put there. A group somebody edited stays and is reported.

usage: python -I tools/enemies_saved.py <db> <old list.json> <new list.json> [--backup file] [--write [--live]]
  a database that isn't a PSUCopy... needs --live as well; --backup gets every changed group first (needed with --live)
  put back: python -I tools/enemies_saved.py <db> --restore <backup file> [--live]"""
import collections, json, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import re                                                               # noqa: E402
from spawn_fields_saved import FIELDS, bunches, merged                  # noqa: E402


def shape(rows, waves):
    """[[enemy, [[count, fields], ...]], ...] as saved rows, and as waves."""
    flat, per = [], []
    for k, parts in (bunches(rows) if waves else merged(rows)):
        one = collections.OrderedDict()
        for c, x in parts:
            key = tuple((f, x[f]) for f in FIELDS if f in x)
            one[key] = one.get(key, 0) + c
        part = [collections.OrderedDict([('enemy', k), ('count', c), *key]) for key, c in one.items()]
        per.append([dict(r) for r in part])
        for i, r in enumerate(part):
            if waves and i:
                r['with'] = True
            flat.append(dict(r))
    return flat, [{'enemies': r} for r in per] if waves else [{'enemies': [r for w in per for r in w]}]


def plain(rows):
    """Who and how many, whatever the fields say: neighbours of one enemy together."""
    out = []
    for r in rows:
        if out and out[-1][0] == r['enemy']:
            out[-1][1] += r['count']
        else:
            out.append([r['enemy'], r['count']])
    return out


def main():
    a = sys.argv[1:]
    opt = lambda n: a[a.index(n) + 1] if n in a else None
    db = a[0]
    write = '--write' in a or '--restore' in a
    if write and not db.startswith('PSUCopy') and '--live' not in a:
        sys.exit('the real database needs --live')
    from mission_drops import Mongo
    mg = Mongo('127.0.0.1', int(opt('--port') or 27017))
    base = db + '-Missions'
    if '--restore' in a:
        n = 0
        for coll, docs in json.load(open(opt('--restore'), encoding='utf-8')).items():
            for d in docs:
                mg.set(base, coll, d['_id'], {'enemies': d['enemies'], 'waves': d['waves']}); n += 1
        print('put back', n, 'groups'); return
    old, new = ({m['name']: {g['id']: g for b in m['blocks'] for g in b['enemies']} for m in json.load(open(p, encoding='utf-8'))['missions']} for p in a[1:3])
    names = [n[:-len(' - Enemies')] for n in mg.collections(base) if n.endswith(' - Enemies')]
    notes, back, todo, taken = collections.Counter(), {}, [], set()
    for name, groups in old.items():
        if name not in new:
            notes['missions not in the new list'] += 1; continue
        best = None
        for n in sorted((n for n in names if n not in taken and (n == name or re.fullmatch(re.escape(name) + r' \([^()]*\)', n))), key=len):
            docs = mg.find(base, n + ' - Enemies')
            hit = sum(1 for d in docs if d['_id'] in groups and abs(d['x'] - groups[d['_id']]['x']) < 1 and abs(d['z'] - groups[d['_id']]['z']) < 1 and
                      plain(d['enemies']) == plain(shape(groups[d['_id']]['rows'], bool(d.get('waveSequencing')))[0]))
            if hit and (best is None or hit > best[1]):
                best = (n, hit, docs)
        if best is None:
            notes['missions not saved, or all edited'] += 1; print('  not found:', name); continue
        taken.add(best[0]); coll = best[0] + ' - Enemies'
        for d in best[2]:
            o, w, seq = groups.get(d['_id']), new[name].get(d['_id']), bool(d.get('waveSequencing'))
            if o is None or w is None:
                notes['groups not in both lists (a boss arena\'s: tools/boss_saved.py)'] += 1; continue
            if seq != bool(o.get('waves')) or plain(d['enemies']) != plain(shape(o['rows'], seq)[0]):
                notes['groups edited, kept'] += 1; print('  kept:', best[0], d['_id'], plain(d['enemies'])); continue
            flat, waves = shape(w['rows'], seq)
            if d['enemies'] == flat and d.get('waves') == waves:
                notes['groups right already'] += 1; continue
            notes['groups to change'] += 1
            back.setdefault(coll, []).append(d); todo.append((coll, d['_id'], {'enemies': flat, 'waves': waves}))
    if write and todo:
        if opt('--backup'):
            if os.path.exists(opt('--backup')):
                sys.exit('the backup file is there already')
            json.dump(back, open(opt('--backup'), 'w', encoding='utf-8'), ensure_ascii=False, default=str)
        elif '--live' in a:
            sys.exit('--live needs --backup')
        for coll, i, x in todo:
            mg.set(base, coll, i, x)
        seen, ok = {}, 0
        for coll, i, x in todo:
            seen.setdefault(coll, {}) or seen[coll].update({d['_id']: d for d in mg.find(base, coll)})
            ok += seen[coll][i]['enemies'] == x['enemies'] and seen[coll][i]['waves'] == x['waves']
        notes['written and read back'] = ok
    print(json.dumps(notes, ensure_ascii=False))


if __name__ == '__main__':
    main()
