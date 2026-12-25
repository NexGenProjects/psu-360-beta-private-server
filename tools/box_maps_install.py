"""Gives the older Portable 2 Infinity missions boxes that can be seen, or takes that back (added 2026-12-25: "yes fix it all"): their maps came without PSPI's own
objects, so no box on them had a model, and their boxes asked for the beta's container and capsule whatever the map. Uses tools/pspi_room_install.py's file work.
usage: python -X utf8 tools/box_maps_install.py check | go | undo <folder> --data <the game's DATA folder> [--host 127.0.0.1] [--port 27017] [--db PSU] [--only db|maps]
<folder> holds maps/ with maps.json (each map with its objects, its sum before and after) and boxes.json.gz: [mission, box, map, x, y, z, old model, its name, PSPI's model there, its name],
and also the sums of the maps other scripts bring. Made by hand from the disc, not in the repo: the maps are Sega's.
  check  says what go would do, writes nothing
  go     the maps first (each one there is kept in <folder>/maps-before), then the boxes: only one that still has the old model, at the same spot, on a map that is there
         with its objects; whatever else is said and left
  undo   the boxes that still have what go gave them get their old model again, then the maps from maps-before go back"""
import collections, gzip, json, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from mission_drops import Mongo                                         # noqa: E402
import pspi_room_install as P                                           # noqa: E402


def main():
    if len(sys.argv) < 3 or sys.argv[1] not in ('check', 'go', 'undo') or P.opt('--only') not in (None, 'db', 'maps') or not P.opt('--data'): raise SystemExit(__doc__)
    what, folder, data, only, db = sys.argv[1], sys.argv[2], P.opt('--data'), P.opt('--only'), P.opt('--db', 'PSU')
    mp, before = P.maps(folder, data), os.path.join(folder, 'maps-before')
    plain = [x for x in mp if x[2] == x[0]['before']]
    odd = [x[0]['path'] + (' is missing' if x[2] is None else ' is another file') for x in mp if x[2] not in (x[0]['before'], x[0]['after'])]
    print('maps: %d of %d have their objects, %d would get them (%.1f MB in place of %.1f MB)' % (sum(x[2] == x[0]['after'] for x in mp), len(mp), len(plain), sum(x[0]['size'] for x in plain) / 1e6,
                                                                                                 sum(os.path.getsize(x[1]) for x in plain) / 1e6))
    if odd: print('maps that are neither, left alone: ' + ', '.join(odd))
    M = None if only == 'maps' else Mongo(P.opt('--host', '127.0.0.1'), int(P.opt('--port', '27017')))
    d = json.loads(gzip.decompress(P.read(os.path.join(folder, 'boxes.json.gz'))).decode('utf-8'))

    def boxes(ready):
        """(what go or undo changes: {mission: [(box, fields)]}, how many of each kind)"""
        by, todo, n = collections.defaultdict(list), collections.defaultdict(list), collections.Counter()
        for r in d['boxes']: by[r[0]].append(r)
        lists, have = M.collections(db + '-Missions'), M.collections(db + '-Boxes')
        for name, rs in by.items():
            if name not in have or name + ' - Blocks' not in lists: n['of missions that are not there'] += len(rs); continue
            on = {b['block']: b['map'] for b in M.find(db + '-Missions', name + ' - Blocks')}
            row = {b['_id']: b for b in M.find(db + '-Boxes', name)}
            for _, i, f, x, y, z, old, oldname, new, newname in rs:
                b = row.get(i)
                frm, to, called = (new, old, oldname) if what == 'undo' else (old, new, newname)
                if b is None or on.get(b['block']) != f or max(abs(b['x'] - x), abs(b['y'] - y), abs(b['z'] - z)) > .1: n['moved or gone, left alone'] += 1
                elif old == new: n['right as they are'] += 1
                elif b.get('model') == to: n['done already'] += 1
                elif b.get('model') != frm: n['changed by hand, left alone'] += 1
                elif what != 'undo' and f not in ready: n['on a map that has no objects yet, left alone'] += 1
                else: n['to change'] += 1; todo[name].append((i, {'model': to, 'modelName': called}))
        return todo, n

    def ready_maps(after_go):
        have = {f for f, r in d['others'].items() if os.path.exists(os.path.join(data, *r['path'].split('/'))) and P.total(P.read(os.path.join(data, *r['path'].split('/')))) == r['after']}
        return have | {os.path.splitext(x[0]['file'])[0] for x in mp if x[2] == x[0]['after'] or after_go and x[2] == x[0]['before']}

    def change(todo):
        for name, l in todo.items():
            for k in range(0, len(l), 400):
                M.cmd(db + '-Boxes', [('update', name), ('updates', [{'q': {'_id': i}, 'u': {'$set': f}} for i, f in l[k:k + 400]])])
            now = {b['_id']: b for b in M.find(db + '-Boxes', name)}
            if any(now[i].get(k) != v for i, f in l for k, v in f.items()): raise SystemExit(name + ': a box did not take its model')
        print('%d boxes of %d missions changed, read back right' % (sum(len(l) for l in todo.values()), len(todo)))

    if M:
        todo, n = boxes(ready_maps(what == 'check' and only != 'db' or what == 'go' and only != 'db'))
        print('boxes: ' + ', '.join('%d %s' % (v, k) for k, v in sorted(n.items())))
    if what == 'check': sys.exit(bool(odd))
    if what == 'go':
        if only != 'db' and plain:
            os.makedirs(before, exist_ok=True)
            for r, p, _ in plain:
                k = os.path.join(before, r['file'])
                if not os.path.exists(k): P.put(k, P.read(p))
                if P.total(P.read(k)) != r['before']: raise SystemExit(k + ' is not the map that is in the game; nothing was done')
            for r, _, _ in plain:
                if P.total(P.read(os.path.join(folder, 'maps', r['file']))) != r['after']: raise SystemExit(r['file'] + ' in the folder is damaged; nothing was done')
            put(plain, lambda r: os.path.join(folder, 'maps', r['file']))
            if any(x[2] != x[0]['after'] for x in P.maps(folder, data) if x[0]['path'] not in {o.split(' ')[0] for o in odd}): raise SystemExit('a map is not as it should be')
            print('%d maps have their objects now' % len(plain))
        if M and todo: change(todo)
    if what == 'undo':
        if M and todo: change(todo)
        if only != 'db':
            back = [(r, p, s) for r, p, s in mp if s == r['after'] and os.path.exists(os.path.join(before, r['file']))]
            for r, _, _ in back:
                if P.total(P.read(os.path.join(before, r['file']))) != r['before']: raise SystemExit(r['file'] + ' in maps-before is damaged; the maps stay')
            put(back, lambda r: os.path.join(before, r['file']))
            print('%d maps are as before' % len(back))


def put(rows, source):
    """All of them or none, a few hundred MB: one file in memory at a time. What was there is in maps-before or the folder."""
    done = []
    try:
        for r, p, was in rows:
            P.put(p, P.read(source(r))); done.append((r, p))
    except OSError as x:
        if os.path.exists(p + '.new'): os.remove(p + '.new')
        other = (lambda r: os.path.join(sys.argv[2], 'maps-before', r['file'])) if 'go' == sys.argv[1] else (lambda r: os.path.join(sys.argv[2], 'maps', r['file']))
        for r, q in done: P.put(q, P.read(other(r)))
        raise SystemExit('%s could not be replaced (%s): is the game running? The maps are as they were.' % (os.path.basename(p), x))


if __name__ == '__main__': main()
