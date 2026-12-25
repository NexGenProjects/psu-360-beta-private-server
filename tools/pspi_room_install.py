"""Puts Portable 2 Infinity's missions for Clad 6's control room (tools/pspi_room.py) into a server's database and their maps' own objects into its game, or takes
both out again (added 2026-12-25).
usage: python -X utf8 tools/pspi_room_install.py check | go | undo <folder> [--data <the game's DATA folder>] [--host 127.0.0.1] [--port 27017] [--db PSU] [--only db|maps]
       python -X utf8 tools/pspi_room_install.py pack <folder> --port <port> --db <db> --data <DATA with the plain maps> --made <DATA with the maps with objects> [--others <folder>,<folder>]
<folder> holds missions.json.gz (the rows) and maps/ with maps.json (each map's sum before and after): made by pack, not in the repo, they are Sega's.
others.json (--others: the folders of the installs before this one): the sums of the maps the missions need that those brought; check says when one isn't in the game.
  check  says what go would do, writes nothing
  go     the maps first (each one there is kept in <folder>/maps-before), then the missions; a quest number that is taken gets the next free one; nothing that is
         there already is written over, a second go does nothing
  undo   the missions as they are now are kept in <folder>/taken-out-<time>.json.gz and taken out, then the maps from maps-before go back"""
import gzip, hashlib, json, os, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from mission_drops import Mongo                                         # noqa: E402

MARK = ' (Infinity)'
COUNTER = 360


def opt(name, default=None): return sys.argv[sys.argv.index(name) + 1] if name in sys.argv else default
def total(b): return hashlib.sha256(b).hexdigest()
def read(p):
    with open(p, 'rb') as f: return f.read()


def lists_of(M, db, name):
    """Every list of a mission: (database, list)."""
    out = [(db + '-Missions', c) for c in M.collections(db + '-Missions') if c.startswith(name + ' - ')]
    out += [(db + '-Boxes', c) for c in M.collections(db + '-Boxes') if c == name]
    return out + [(db + '-Drops', c) for c in M.collections(db + '-Drops') if c.startswith(name + ' - ')]


def rows_of(M, db, names):
    have = {m['_id']: m for m in M.find(db + '-Missions', 'Missions')}
    out = []
    for n in names:
        if n in have or lists_of(M, db, n):
            out.append({'mission': have.get(n), 'name': n, 'lists': [[d[len(db):], c, M.find(d, c)] for d, c in sorted(lists_of(M, db, n))]})
    return out


def keep(path, rows):
    s = json.dumps(rows, ensure_ascii=False)
    if '"$oid"' in s or '"$date"' in s: raise SystemExit('a row holds a value this file cannot keep as it is; nothing was done')
    with gzip.open(path, 'wb') as f: f.write(s.encode('utf-8'))


def maps(folder, data):
    """[(name, its file in the game, sum before, sum after, the sum there)]"""
    out = []
    for r in json.loads(read(os.path.join(folder, 'maps', 'maps.json')).decode('utf-8')):
        p = os.path.join(data, *r['path'].split('/'))
        out.append((r, p, total(read(p)) if os.path.exists(p) else None))
    return out


def put(p, b):
    with open(p + '.new', 'wb') as f: f.write(b)
    os.replace(p + '.new', p)


def put_all(todo):
    """[(path, bytes)]: all or none (a game that has one open lets nobody replace it)."""
    done = []
    try:
        for p, b in todo:
            old = read(p); put(p, b); done.append((p, old))
    except OSError as x:
        for p, old in done: put(p, old)
        if os.path.exists(p + '.new'): os.remove(p + '.new')
        raise SystemExit('%s could not be replaced (%s): is the game running? The maps are as they were.' % (os.path.basename(p), x))


def main():
    what, folder = sys.argv[1], sys.argv[2]
    db, data, only = opt('--db', 'PSU'), opt('--data'), opt('--only')
    if what not in ('check', 'go', 'undo', 'pack') or only not in (None, 'db', 'maps'): raise SystemExit(__doc__)
    if only != 'db' and not data: raise SystemExit('--data <the game\'s DATA folder>, or --only db')
    M = None if only == 'maps' else Mongo(opt('--host', '127.0.0.1'), int(opt('--port', '27017')))
    if what == 'pack':
        names = [m['_id'] for m in M.find(db + '-Missions', 'Missions') if m['_id'].endswith(MARK) and m['counter'] == COUNTER]
        rows = rows_of(M, db, names)
        os.makedirs(os.path.join(folder, 'maps'), exist_ok=True)
        keep(os.path.join(folder, 'missions.json.gz'), rows)
        out, made = [], opt('--made')
        want = {n for p in json.load(open(os.path.join(HERE, '..', 'sheets', 'dlc_import.json'), encoding='utf-8'))['map_objects']['packs'] for n in p['maps']}
        for r, _, fs in os.walk(made):
            for f in fs:
                if os.path.splitext(f)[0] in want and 'DLC-PSPI' not in r:
                    path = os.path.relpath(os.path.join(r, f), made).replace(os.sep, '/')
                    b = read(os.path.join(r, f)); shutil.copyfile(os.path.join(r, f), os.path.join(folder, 'maps', f))
                    out.append({'file': f, 'path': path, 'before': total(read(os.path.join(data, *path.split('/')))), 'after': total(b), 'size': len(b)})
        needs = {b['map'] for r in rows for _, c, xs in r['lists'] if c.endswith(' - Blocks') for b in xs}
        before = {os.path.splitext(x['file'])[0]: {'path': x['path'], 'after': x['after']} for o in (opt('--others') or '').split(',') if o for x in json.loads(read(os.path.join(o, 'maps', 'maps.json')).decode('utf-8'))}
        lack = sorted(m for m in needs & want if m not in before and m not in {os.path.splitext(r['file'])[0] for r in out})
        if lack: raise SystemExit('maps of these missions with no file here and in no other folder: ' + ', '.join(lack))
        with open(os.path.join(folder, 'others.json'), 'w', encoding='utf-8') as f: json.dump({m: before[m] for m in sorted(needs) if m in before}, f, indent=1)
        with open(os.path.join(folder, 'maps', 'maps.json'), 'w', encoding='utf-8') as f: json.dump(sorted(out, key=lambda r: r['path']), f, indent=1)
        print('%d missions, %d lists, %d rows; %d maps, %.1f MB' % (len(rows), sum(len(r['lists']) for r in rows), sum(len(l[2]) for r in rows for l in r['lists']), len(out), sum(r['size'] for r in out) / 1e6))
        return

    say, bad = [], []
    if only != 'db':
        mp = maps(folder, data); before = os.path.join(folder, 'maps-before')
        plain, there = [x for x in mp if x[2] == x[0]['before']], [x for x in mp if x[2] == x[0]['after']]
        odd = [x[0]['path'] + (' is missing' if x[2] is None else ' is another file') for x in mp if x[2] not in (x[0]['before'], x[0]['after'])]
        say.append('maps: %d of %d have their objects, %d would get them (%.1f MB)' % (len(there), len(mp), len(plain), sum(x[0]['size'] for x in plain) / 1e6))
        if odd: bad.append('maps left alone: ' + ', '.join(odd))
        o = os.path.join(folder, 'others.json')
        if os.path.exists(o):
            others = json.loads(read(o).decode('utf-8'))
            lack = [m for m, x in others.items() if not os.path.exists(os.path.join(data, *x['path'].split('/'))) or total(read(os.path.join(data, *x['path'].split('/')))) != x['after']]
            say.append('maps of these missions that an earlier install brought: %d of %d there' % (len(others) - len(lack), len(others)))
            if lack and what != 'undo': bad.append('without their objects (tools/box_maps_install.py go comes first): ' + ', '.join(lack))
    if M:
        rows = json.loads(gzip.decompress(read(os.path.join(folder, 'missions.json.gz'))).decode('utf-8'))
        have = {m['_id']: m for m in M.find(db + '-Missions', 'Missions')}
        half = [r for r in rows if r['name'] not in have and lists_of(M, db, r['name'])]
        new = [r for r in rows if r['name'] not in have and r not in half]
        taken = {m['quest'] for m in have.values()} | {r['mission']['quest'] for r in rows}
        moved = []
        for r in new:
            if any(m['quest'] == r['mission']['quest'] for m in have.values()):
                q = max(taken) + 10000; taken.add(q); moved.append((r['name'], r['mission']['quest'], q)); r['mission']['quest'] = q
        say.append('missions: %d in the database, %d of these %d there, %d would come' % (len(have), sum(r['name'] in have for r in rows), len(rows), len(new)))
        if moved: say.append('other quest numbers, theirs are taken: ' + ', '.join('%s %d -> %d' % x for x in moved))
        if half: bad.append('lists without their mission: ' + ', '.join(r['name'] for r in half))
    print('\n'.join(say + bad))
    if what == 'check': sys.exit(bool(bad))
    if what == 'go':
        if bad: raise SystemExit('nothing was done')
        if only != 'db' and plain:
            os.makedirs(before, exist_ok=True)
            for r, p, _ in plain:
                k = os.path.join(before, r['file'])
                if not os.path.exists(k): put(k, read(p))
                if total(read(k)) != r['before']: raise SystemExit(k + ' is not the map that is in the game; nothing was done')
            put_all([(p, read(os.path.join(folder, 'maps', r['file']))) for r, p, _ in plain])
            if any(x[2] != x[0]['after'] for x in maps(folder, data)): raise SystemExit('a map is not as it should be')
            print('%d maps have their objects now' % len(plain))
        if M and new:
            for r in new:                                               # the mission's own row last: the server lists nothing half there
                for d, c, xs in r['lists']:
                    if xs: M.insert(db + d, c, xs)
                M.insert(db + '-Missions', 'Missions', [r['mission']])
            now = {r['name']: r for r in rows_of(M, db, [r['name'] for r in new])}
            wrong = [r['name'] for r in new if json.dumps([now[r['name']]['mission'], [l for l in now[r['name']]['lists'] if l[2]]]) != json.dumps([r['mission'], [l for l in r['lists'] if l[2]]])]
            if wrong: raise SystemExit('not as sent: ' + ', '.join(wrong))
            print('%d missions are in the database, read back and the same' % len(new))
    if what == 'undo':
        if M:
            old = rows_of(M, db, [r['name'] for r in rows])
            if old:
                k = os.path.join(folder, 'taken-out-%s.json.gz' % time.strftime('%Y%m%d-%H%M%S')); keep(k, old)
                M.delete(db + '-Missions', 'Missions', [r['name'] for r in old if r['mission']])
                for r in old:
                    for d, c, _ in r['lists']: M.cmd(db + d, [('drop', c)])
                print('%d missions taken out, kept in %s' % (len(old), k))
        if only != 'db':
            back = [(r, p) for r, p, s in mp if s == r['after'] and os.path.exists(os.path.join(before, r['file']))]
            for r, _ in back:
                if total(read(os.path.join(before, r['file']))) != r['before']: raise SystemExit(r['file'] + ' in maps-before is damaged; the maps stay')
            put_all([(p, read(os.path.join(before, r['file']))) for r, p in back])
            print('%d maps are as before' % len(back))


if __name__ == '__main__': main()
