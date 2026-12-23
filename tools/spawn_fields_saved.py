"""Puts each enemy row's element and level offset into the missions already saved in MongoDB, from the importers' lists (added 2026-12-23), so nothing has
to be imported again: only the "enemies" and "waves" of a group change, everything else of the mission stays as it is saved.

usage: python -I tools/spawn_fields_saved.py <mongo db, e.g. PSU> <missions.json>... [--report out.json] [--backup folder] [--no-levels] [--write [--live]] [--force]

The lists are what tools/full360_missions.py, patch_missions.py, online_missions.py and pspi_missions.py write now (rows [enemy, count, {element, level, with}]).
A saved mission is the list's by its name, with or without a tag in brackets after it ("Fight for Food (Network)"), and a group by its id. A group is
changed only when it still holds what the import put there: the same enemies and counts in the same rows, or the same counts row by row under other
enemies (a better stand-in chosen since: its own enemy is kept). Any other group was edited and stays (reported). A group that already names an element
or a level stays too, unless --force. Without --write nothing is written. --write alone works only on a throwaway copy (a database named PSUCopy...);
the real one needs --live as well. The groups as they were go to <backup>/<mission>.json first."""
import collections, json, os, re, sys, datetime

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
FIELDS = ('element', 'level')


def bunches(rows):
    """The list's rows as the rows the old import saved: [[enemy, [[count, fields], ...]], ...]. A row and the ones 'with' it were one row."""
    out = []
    for r in rows:
        x = dict(r[2]) if len(r) > 2 else {}
        joined = x.pop('with', False)
        if joined and out and out[-1][0] == r[0]:
            out[-1][1].append([r[1], x])
        else:
            out.append([r[0], [[r[1], x]]])
    return out


def merged(rows):
    """One group, all out at once: the old import saved one row an enemy."""
    out = collections.OrderedDict()
    for r in rows:
        out.setdefault(r[0], []).append([r[1], {k: v for k, v in (r[2] if len(r) > 2 else {}).items() if k != 'with'}])
    return [[k, v] for k, v in out.items()]


def fill(doc, group, levels=True, force=False):
    """(what it is, the group's new fields or None)."""
    saved = doc.get('enemies') or []
    waves = bool(doc.get('waveSequencing'))
    if waves != bool(group.get('waves')):
        return 'edited (its waves)', None
    want = bunches(group['rows']) if waves else merged(group['rows'])
    if any(e.get(f) for e in saved for f in FIELDS) and not force:
        return 'has fields already', None
    if any(f in x for _, parts in want for _, x in parts for f in FIELDS) is False:
        return 'nothing to add', None
    if force:       # as the import saved it: the parts of one enemy together again
        back = []
        for e in saved:
            if back and (e.get('with') if waves else back[-1]['enemy'] == e['enemy']): back[-1]['count'] += e['count']
            else: back.append({'enemy': e['enemy'], 'count': e['count']})
        saved = back
    if [e.get('count') for e in saved] != [sum(c for c, _ in parts) for _, parts in want]:
        return 'edited (its enemies)', None
    other = [e['enemy'] for e in saved] != [k for k, _ in want]
    flat, per = [], []
    for e, (_, parts) in zip(saved, want):
        one = collections.OrderedDict()          # the same enemy and fields once
        for c, x in parts:
            key = tuple((f, x[f]) for f in FIELDS if f in x and (levels or f != 'level'))
            one[key] = one.get(key, 0) + c
        rows = [collections.OrderedDict([('enemy', e['enemy']), ('count', c), *key]) for key, c in one.items()]
        per.append([dict(r) for r in rows])
        for i, r in enumerate(rows):
            if waves and i: r['with'] = True
            flat.append(dict(r))
    if not any(f in r for r in flat for f in FIELDS):
        return 'nothing to add', None
    return ('set, its enemies chosen since kept' if other else 'set'), {'enemies': flat, 'waves': [{'enemies': r} for r in per] if waves else [{'enemies': [r for w in per for r in w]}]}


def main():
    args = sys.argv[1:]
    opt = lambda n: args[args.index(n) + 1] if n in args else None
    db, write, live = args[0], '--write' in args, '--live' in args
    lists = [a for i, a in enumerate(args[1:], 1) if a.endswith('.json') and args[i - 1] not in ('--report', '--backup')]
    if write and not live and not db.startswith('PSUCopy'):
        sys.exit('--write works on a throwaway copy (PSUCopy...) only; the real database needs --live as well')
    from mission_drops import Mongo
    mg = Mongo(opt('--host') or '127.0.0.1', int(opt('--port') or 27017))
    base = db + '-Missions'
    names = [n[:-len(' - Enemies')] for n in mg.collections(base) if n.endswith(' - Enemies')]
    notes, by, report, taken = collections.Counter(), collections.Counter(), [], set()
    bdir = opt('--backup') or os.path.join(os.path.expanduser('~'), 'psu-work', 'spawn-fields-backup', datetime.datetime.now().strftime('%Y%m%d-%H%M%S'))
    for path in lists:
        for m in json.load(open(path, encoding='utf-8'))['missions']:
            groups = {g['id']: g for b in m['blocks'] for g in b['enemies']}
            cands = [n for n in names if n not in taken and (n == m['name'] or re.fullmatch(re.escape(m['name']) + r' \([^()]*\)', n))]
            best, docs = None, None
            for n in sorted(cands, key=len):
                ds = mg.find(base, n + ' - Enemies')
                # the one whose groups stand where the list's do and hold the same rows (two imports can have a mission of one name)
                there = [d for d in ds if d['_id'] in groups and abs(d['x'] - groups[d['_id']]['x']) < 1 and abs(d['z'] - groups[d['_id']]['z']) < 1]
                hit = len(there) + sum(1 for d in there if not fill(d, groups[d['_id']], True, True)[0].startswith('edited'))
                if best is None or hit > best[1]:
                    best, docs = (n, hit), ds
            if best is None or groups and best[1] == 0:
                notes['missions of the lists not saved' if best is None else 'missions saved with other groups'] += 1
                continue
            name = best[0]; taken.add(name)
            notes['missions read'] += 1
            done, was = [], []
            for d in docs:
                g = groups.get(d['_id'])
                what, new = fill(d, g, '--no-levels' not in args, '--force' in args) if g else ('not the import\'s', None)
                notes['groups: ' + what] += 1
                if what.startswith('edited'):
                    report.append({'mission': name, 'group': d['_id'], 'kept': what})
                if new:
                    done.append((d['_id'], new)); was.append(d)
                    for r in new['enemies']:
                        if 'element' in r: by[r['element']] += r['count']
                        if 'level' in r: by['level offset'] += r['count']
            if done:
                notes['missions with groups set'] += 1
                report.append({'mission': name, 'set': {i: n['enemies'] for i, n in done}})
            if done and write:
                os.makedirs(bdir, exist_ok=True)
                json.dump(was, open(os.path.join(bdir, re.sub(r'[^\w-]+', '_', name) + '.json'), 'w', encoding='utf-8'), ensure_ascii=False)
                for i, new in done:
                    mg.set(base, name + ' - Enemies', i, new)
    if opt('--report'):
        json.dump({'db': db, 'written': write, 'notes': notes, 'enemies': by, 'missions': report}, open(opt('--report'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    print(json.dumps({'written': write, 'notes': notes, 'enemies': by}, ensure_ascii=False))
    if write:
        print('the groups as they were:', bdir)


if __name__ == '__main__':
    main()
