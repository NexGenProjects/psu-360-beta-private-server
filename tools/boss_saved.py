"""The saved missions' boss arenas: which turn real, their sheet rows, and the change to the saved blocks (added 2026-12-23).

The importers' lists (tools/full360_missions.py, patch_missions.py, online_missions.py, pspi_missions.py) name every boss gate of a mission
("gates"); this finds each mission in MongoDB <db>-Missions and, by today's templates (tools/boss_gates.py):
  list    prints every gate and what becomes of it; reads only
  rows    writes sheets/bosses.json's rows for the real ones (every row this tool or full360_bosses.py wrote before goes first), and sheets/gyaos_forms.json's
          rows for a map with arena points of its own; then tools/gen.py and a build. A new boss template: this again, no new import
  A mission whose blocks changed in the list (IMPORT AGAIN) needs the Level Editor's import again, which does the rest for it too; its rows are
  written all the same, by its new blocks.
  copy    writes a throwaway database, PSUCopy..., with the changed missions (and the ones whose counters they stand on), changed (--all: every
          mission, unchanged, to rehearse an import on); --drop takes it out
  apply   changes <db> itself: only with --backup <file>, which first gets every document it touches; restore <file> puts them back
A real boss's arena keeps no enemy groups (the boss takes their numbers) and its ways on wait for "boss" (server/Data/ImportedMissions.cs BossDoors).

Names: a saved mission is the list's name or the name with an import's tag ("(PSU)", "(Network)", "(Free)" ...). Two missions of one name are told
apart by their blocks' maps and start spots, then by the counter; a place id comes from the SAVED name, so each has its own rows. A route's
" (Ultimate)" copy is a mission of the list with gates of its own and gets its own row the same way.

usage: python -I tools/boss_saved.py list|rows|copy|apply <db> <missions.json>... [--to PSUCopyName [--all]] [--backup file] [--out report.json]
       python -I tools/boss_saved.py --drop PSUCopyName          python -I tools/boss_saved.py restore <db> <backup file>"""
import base64, collections, json, math, os, re, socket, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import boss_gates as G      # noqa: E402

SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
TAG = r'(?: \((?:PSU|PSPI|P2I|Packs|Network|Online|Free|Story|Fan|Infinity)\))?$'
HOST, PORT = os.environ.get('MONGO_HOST', '127.0.0.1'), int(os.environ.get('MONGO_PORT', '27017'))


# ---- BSON and MongoDB's wire, with no driver
class Raw(bytes):
    """A document as stored."""


def enc(d, array=False):
    out = b''
    for k, v in (((str(i), x) for i, x in enumerate(d)) if array else d.items()):
        k = k.encode() + b'\0'
        if isinstance(v, Raw): out += b'\x03' + k + v
        elif isinstance(v, bool): out += b'\x08' + k + bytes([v])
        elif isinstance(v, float): out += b'\x01' + k + struct.pack('<d', v)
        elif isinstance(v, int): out += b'\x10' + k + struct.pack('<i', v) if -2 ** 31 <= v < 2 ** 31 else b'\x12' + k + struct.pack('<q', v)
        elif isinstance(v, str): out += b'\x02' + k + struct.pack('<i', len(v.encode()) + 1) + v.encode() + b'\0'
        elif isinstance(v, dict): out += b'\x03' + k + enc(v)
        elif isinstance(v, list): out += b'\x04' + k + enc(v, True)
        else: raise ValueError(type(v))
    return struct.pack('<i', len(out) + 5) + out + b'\0'


FIXED = {1: 8, 7: 12, 8: 1, 9: 8, 10: 0, 16: 4, 17: 8, 18: 8}


def dec(b, at=0, array=False, raw_docs=False):
    """A document; raw_docs: the documents inside its arrays stay bytes (a find's batch)."""
    end, at, out = at + struct.unpack_from('<i', b, at)[0] - 1, at + 4, collections.OrderedDict()
    while at < end:
        t = b[at]; z = b.index(b'\0', at + 1); k = b[at + 1:z].decode(); at = z + 1
        if t in (3, 4):
            n = struct.unpack_from('<i', b, at)[0]
            v = Raw(b[at:at + n]) if t == 3 and array and raw_docs else dec(b, at, t == 4, raw_docs)
        elif t == 2:
            n = struct.unpack_from('<i', b, at)[0] + 4; v = b[at + 4:at + n - 1].decode()
        elif t == 5:
            n = struct.unpack_from('<i', b, at)[0] + 5; v = None
        elif t in FIXED:
            n = FIXED[t]; c = b[at:at + n]
            v = struct.unpack('<d', c)[0] if t == 1 else c == b'\1' if t == 8 else struct.unpack('<i', c)[0] if t == 16 else struct.unpack('<q', c)[0] if t in (9, 18) else None if t == 10 else c.hex()
        else: raise ValueError('BSON type %d' % t)
        out[k] = v; at += n
    return list(out.values()) if array else out


class Mongo:
    def __init__(self):
        self.s = socket.create_connection((HOST, PORT), 5); self.s.settimeout(60)

    def recv(self, n):
        b = bytearray()
        while len(b) < n:
            c = self.s.recv(n - len(b))
            if not c: raise SystemExit('MongoDB closed the connection')
            b += c
        return bytes(b)

    def cmd(self, db, doc, raw_docs=False):
        doc = collections.OrderedDict(doc); doc['$db'] = db
        m = struct.pack('<I', 0) + b'\0' + enc(doc)
        self.s.sendall(struct.pack('<iiii', 16 + len(m), 1, 0, 2013) + m)
        n = struct.unpack('<i', self.recv(16)[:4])[0]
        r = dec(self.recv(n - 16), 5, raw_docs=raw_docs)
        if r.get('ok') != 1 or r.get('writeErrors'):
            raise SystemExit('MongoDB: %s %s' % (r.get('errmsg'), r.get('writeErrors')))
        return r

    def raw(self, db, coll):
        r = self.cmd(db, [('find', coll), ('filter', {}), ('batchSize', 1000)], True)['cursor']
        out = list(r['firstBatch'])
        while r['id']:
            m = [('getMore', Long(r['id'])), ('collection', coll)]
            r = self.cmd(db, m, True)['cursor']; out += r['nextBatch']
        return out

    def docs(self, db, coll):
        return [dec(x) for x in self.raw(db, coll)]

    def insert(self, db, coll, raws):
        for i in range(0, len(raws), 500):
            self.cmd(db, [('insert', coll), ('documents', raws[i:i + 500])])


class Long(int):
    pass


_enc = enc


def enc(d, array=False):      # noqa: F811  a cursor's id is always 64 bits
    if not array and any(isinstance(v, Long) for v in d.values()):
        parts = b''
        for k, v in d.items():
            parts += b'\x12' + k.encode() + b'\0' + struct.pack('<q', v) if isinstance(v, Long) else _enc({k: v})[4:-1]
        return struct.pack('<i', len(parts) + 5) + parts + b'\0'
    return _enc(d, array)


# ---- the missions
def find(records, saved, blocks_of):
    """[(saved mission, record)]: each list mission's saved document; prints the ones not found or not told apart."""
    out, taken = [], set()
    for rec in records:
        c = [s for s in saved if re.match(re.escape(rec['name']) + TAG, s['_id'], re.I) and s['_id'] not in taken]
        maps = [b['map'] for b in rec['blocks']]
        spots = [(round(b['spawn']['x']), round(b['spawn']['z'])) for b in rec['blocks']]
        good = []
        for s in c:
            bl = blocks_of(s['_id'])
            if [b['map'] for b in bl] == maps:
                good.append((sum((round(b['x']), round(b['z'])) == p for b, p in zip(bl, spots)), rec.get('counter') == s.get('counter'), s['_id'] != rec['name'], s))
        if not good:      # the list's blocks changed since it was saved (a shop after the arena left out): the import has to run again
            less = lambda s: sum((collections.Counter(maps) - collections.Counter(b['map'] for b in blocks_of(s['_id']))).values())      # maps it lacks
            more = sorted(((less(s), s['_id'] != rec['name'], s) for s in c if less(s) <= max(1, len(maps) // 4)), key=lambda x: x[:2])
            if more and (len(more) == 1 or more[0][0] < more[1][0]):
                taken.add(more[0][2]['_id']); out.append((more[0][2], rec, False)); continue
            print('NOT SAVED%s: %s' % (' (other maps: %s)' % ', '.join(s['_id'] for s in c) if c else '', rec['name'])); continue
        good.sort(key=lambda g: g[:3], reverse=True)
        if len(good) > 1 and good[0][:2] == good[1][:2]:
            print('NOT TOLD APART:', rec['name'], '->', [g[3]['_id'] for g in good]); continue
        taken.add(good[0][3]['_id'])
        out.append((good[0][3], rec, True))
    return out


def doors_of(rec, gate, own, ways, fight):
    """The changes to an arena's saved ways on: where the list's door of the same kind stands (G.way_out), waiting for the fight."""
    blk, out = rec['blocks'][gate['block'] - 1], []
    for d in ways:
        new = next((dict(x) for x in blk['doors'] if x['kind'] == d['kind']), None)
        if new is None:
            continue
        G.way_out([new], gate, own, blk['spawn'], fight)
        ch = {k: round(float(new[k]), 3) for k in 'xyz' if abs(d[k] - new[k]) > .01}
        if (d.get('afterFight') or '') != fight:
            ch['afterFight'] = fight
        if ch:
            out.append((' - Doors', d['_id'], ch))
    return out


def plan(db, files, mongo):
    """Every gate of the lists' missions as saved, with what changes: {mission, block, gate, template, number, what, delete, set}."""
    records = [m for f in files for m in json.load(open(f, encoding='utf-8'))['missions'] if m.get('gates')]
    missions = [dec(r) for r in mongo.raw(db + '-Missions', 'Missions')]
    kept = {}

    def blocks_of(name):
        if name not in kept:
            kept[name] = sorted(mongo.docs(db + '-Missions', name + ' - Blocks'), key=lambda b: b['block'])
        return kept[name]
    have, rows, out = G.templates(), G.arena_rows(), []
    known = {r['boss'] for f in ('boss_moves.json', 'gyaos_moves.json') for r in json.load(open(os.path.join(SHEETS, f), encoding='utf-8'))['rows']} | set(have)
    for saved, rec, same in find(records, missions, blocks_of):
        name = saved['_id']
        enemies, doors = mongo.docs(db + '-Missions', name + ' - Enemies'), mongo.docs(db + '-Missions', name + ' - Doors')
        for g in rec['gates']:
            g = dict(g, mission=rec['name'], story=rec.get('category') == 'story')
            tid, number, own = G.choose(g, rec['name'], have, rows)
            here = [e for e in enemies if e['block'] == g['block']]
            ways = [d for d in doors if d['block'] == g['block'] and d['kind'] in ('end', 'next')]
            if not same:
                here, ways = [], []
            p = collections.OrderedDict(mission=name, block=g['block'], map=g['map'], game=g['game'], number=g['number'], template=tid, gate=g, delete=[], set=[], notes=[])
            stand = 'b%d-boss' % g['block']
            if tid:
                p['row'] = G.boss_row(name, g, have, rows, known)
                p['own'] = own
                st = rec['blocks'][g['block'] - 1]['spawn']
                off = G.off_start(dict(g, start=[st['x'], st['z']]), p['row']['pos'], p['row']['ry']) or 0
                if abs(off) > 60:
                    p['notes'].append('it faces away from where players come in (%d degrees)' % off)
                if own and own.get('moves') and own['moves'] != p['row']['moves']:
                    p['notes'].append('its moves "%s" are in no sheet yet' % own['moves'])
                if p['row']['pos'] != [float(g[k]) for k in 'xyz'] or p['row']['ry'] != g['facing']:
                    p['notes'].append("not at its gate's own spot (%s facing %s)" % ([g[k] for k in 'xyz'], g['facing']))
                p['delete'] = [e['_id'] for e in here]
                if [e['_id'] for e in here] not in ([], [stand]):
                    p['notes'].append('the arena had groups of its own: ' + ', '.join('%s %s' % (e['_id'], '+'.join('%s x%s' % (x['enemy'], x['count']) for x in e['enemies'])) for e in here))
                for k in saved.get('keys') or []:
                    if k.get('block') == g['block'] and k.get('fight') in p['delete']:
                        p['notes'].append('KEY %s waits on a group that goes' % k.get('id'))
                p['set'] += doors_of(rec, g, own, ways, 'boss')
            else:
                group = G.stand_in_group(own)
                e = here[0] if [x['_id'] for x in here] == [stand] else None
                if group and e:
                    ch = {}
                    if group['rows'] and [[x['enemy'], x['count']] for x in e['enemies']] != group['rows']:
                        many = [collections.OrderedDict(enemy=k, count=int(c)) for k, c in group['rows']]
                        ch.update(enemies=many, waves=[{'enemies': many}], waveSequencing=False, sequencing=False, wake=float(group['wake']), walk=float(group['walk']))
                    if group['spot'] and [round(e[k], 1) for k in 'xyz'] != [round(v, 1) for v in group['spot']]:
                        ch.update(dict(zip('xyz', map(float, group['spot']))))
                    if ch:
                        p['set'].append((' - Enemies', e['_id'], ch))
                if e:
                    p['set'] += doors_of(rec, g, own, ways, stand)
                p['notes'].append('waits for %s; plays %s' % ((own or {}).get('boss_template') or G.TEMPLATES.get(G.psu_number(g['game'], g['number'])) or 'a template (%s)' % G.psu_number(g['game'], g['number']),
                                                              '+'.join('%s x%s' % (x[0], x[1]) for x in (group['rows'] if group and group['rows'] and e else [(x['enemy'], x['count']) for e2 in here for x in e2['enemies']])) or 'nothing'))
            if not same:
                p['notes'].append('IMPORT AGAIN: its blocks changed (%s saved, %s now)' % (len(blocks_of(name)), len(rec['blocks'])))
                p['again'] = True
            out.append(p)
    return out, missions


def show(changes, out=None):
    n = collections.Counter()
    for p in changes:
        r = p.get('row')
        state = 'real' if r else 'stand-in'
        n[state] += 1
        n['import again' if p.get('again') else 'to change' if p['delete'] or p['set'] else 'as saved'] += 1
        print('%-9s %-44s %s %s no. %s%s%s' % (state, p['mission'] + ' block %d' % p['block'], p['map'], p['game'], p['number'],
              ' -> %s (boss %d) at %s facing %s, cutscene %s' % (p['template'], r['boss'], r['pos'], r['ry'], r['cutscene']) if r else '',
              ''.join('; ' + x for x in (['takes out ' + ', '.join(p['delete'])] if p['delete'] else []) + ['sets %s %s' % (i, json.dumps(c)) for _, i, c in p['set']] + p['notes'])))
    print(dict(n))
    if out:
        json.dump([{k: v for k, v in p.items() if k not in ('own',)} for p in changes], open(out, 'w', encoding='utf-8'), indent=1, ensure_ascii=False)


def sheet(name, d=None):
    p = os.path.join(SHEETS, name)
    t = open(p, encoding='utf-8').read()
    if d is None:
        return json.loads(t, object_pairs_hook=collections.OrderedDict)
    line = t.split('\n')[1]
    open(p, 'w', encoding='utf-8', newline='\n').write(json.dumps(d, indent=len(line) - len(line.lstrip(' ')), ensure_ascii=False) + '\n')


def row_dragon(d, moves, tag, area):
    """A dragon_forms row with a boss's arena points laid over another map's floor (added 2026-12-23); its id, or None for a boss with no think of its own."""
    t = next((r for r in d['rows'] if r['boss'] == moves and '@' not in r['id']), None)
    if t is None:
        return None
    fid = '%s@%s' % (t['id'], tag)
    if not any(r['id'] == fid for r in d['rows']):
        cx, cz, sx, sz = t['arena']
        k = min(1.0, area[2] / max(sx, sz))
        at = lambda x, z: [round(area[0] + (x - cx) * k, 2), round(area[1] + (z - cz) * k, 2)]
        d['rows'].append(collections.OrderedDict(t, id=fid, arena=[area[0], area[1], round(sx * k, 1), round(sz * k, 1)], ground_points=[at(*q) for q in t['ground_points']],
                                                 air_points=[[at(q[0], q[2])[0], q[1], at(q[0], q[2])[1]] for q in t['air_points']]))
    return fid


def write_rows(changes, mine=None):
    """mine (added 2026-12-25, tools/pspi_room.py): only the made rows it says yes to are written anew, every other row and arena stays."""
    b, f, d = sheet('bosses.json'), sheet('gyaos_forms.json'), sheet('dragon_forms.json')
    if mine is None: d['rows'] = [r for r in d['rows'] if '@' not in r['id']]
    b['rows'] = [r for r in b['rows'] if not (G.is_made(r) and (mine is None or mine(r)))]
    if 'arena' not in b['columns']:
        b['columns'].append('arena')
        b['about'] += " arena (added 2026-12-23): a gyaos_forms row whose arena points the fight uses, where the map is not the one its moves were made for; empty: its form's own."
    for r in b['rows']:
        r.setdefault('arena', '')
    if mine is None: f['rows'] = [r for r in f['rows'] if '@' not in r['id']]
    for p in changes:
        row, own = p.get('row'), p.get('own') or {}
        if not row:
            continue
        form = next((x for x in f['rows'] if x['boss'] == row['moves'] and x['form'] == row['form']), None)
        if own.get('points') and form and row['style'] == 'gyaos' and own['points'] != form['points']:
            fid = '%s@%s' % (form['id'], p['map'][6:12])
            if not any(x['id'] == fid for x in f['rows']):
                q = own['points']
                cx, cz = (round(sum(v[i] for v in q) / len(q), 2) for i in (0, 2))
                new = collections.OrderedDict(form, id=fid, points=q)
                new['arena_data'] = [cx, cz, round(max(((v[0] - cx) ** 2 + (v[2] - cz) ** 2) ** .5 for v in q), 1), q[0][1]] + list(form['arena_data'][4:])
                f['rows'].append(new)
            row['arena'] = fid
        if own.get('area') and row['style'] == 'dragon':      # a dragon away from the arena its think was made for: its points moved and drawn in to this map's floor [centre x, z, radius]
            fid = row_dragon(d, row['moves'], p['map'][6:12], own['area'])
            if fid:
                row['arena'] = fid
        row = collections.OrderedDict([(c, row.get(c, '')) for c in b['columns']] + [(c, row[c]) for c in ('param', 'variant', 'defeat_scene') if row.get(c) is not None])
        if any(x['place'] == row['place'] and not G.is_made(x) for x in b['rows']):      # a template's own place
            t = next(x for x in b['rows'] if x['place'] == row['place'])
            if any(t.get(c) != row.get(c) for c in ('pos', 'ry', 'boss', 'arena', 'moves')):
                raise SystemExit('the template %s names %s, which is another arena: give the template another place' % (t['id'], row['place']))
            print('kept as its template has it:', row['place']); continue
        if any(x['place'] == row['place'] for x in b['rows']):
            raise SystemExit('two bosses for the place ' + row['place'])
        b['rows'].append(row)
    sheet('bosses.json', b); sheet('gyaos_forms.json', f); sheet('dragon_forms.json', d)
    print('boss rows', sum(G.is_made(r) for r in b['rows']), 'of', len(b['rows']), '; arenas with points of their own', sum('@' in r['id'] for r in f['rows'] + d['rows']))


def write_changes(mongo, db, changes):
    n = 0
    for p in changes:
        if p['delete']:
            mongo.cmd(db + '-Missions', [('delete', p['mission'] + ' - Enemies'), ('deletes', [collections.OrderedDict(q={'_id': i}, limit=1) for i in p['delete']])]); n += len(p['delete'])
        for coll, i, ch in p['set']:
            r = mongo.cmd(db + '-Missions', [('update', p['mission'] + coll), ('updates', [collections.OrderedDict(q={'_id': i}, u={'$set': ch})])])
            if r.get('n') != 1:
                raise SystemExit('not found: %s%s %s' % (p['mission'], coll, i))
            n += 1
    print('documents changed in %s-Missions: %d' % (db, n))


def copy(mongo, db, to, changes, missions, all_of=False):
    if not re.fullmatch(r'PSUCopy\w+', to):
        sys.exit('--to: a throwaway name, PSUCopy...')
    if any(d['name'].startswith(to) for d in mongo.cmd('admin', [('listDatabases', 1), ('nameOnly', True)])['databases']):
        sys.exit(to + ' is there already: --drop ' + to)
    changed = {p['mission'] for p in changes if p.get('row') or p['delete'] or p['set'] or p.get('again')}
    by = {m['_id']: m for m in missions}
    counters = {by[n].get('counter') for n in changed}
    names = changed | {m['_id'] for m in missions if isinstance(m.get('newCounter'), dict) and m.get('counter') in counters}
    if all_of:      # --all: every mission, to rehearse an import and `apply` on
        names = set(by)
    raws = [r for r in mongo.raw(db + '-Missions', 'Missions') if dec(r)['_id'] in names]
    mongo.insert(to + '-Missions', 'Missions', raws)
    for n in sorted(names):
        for part in (' - Blocks', ' - Enemies', ' - Doors', ' - Rewards'):
            d = mongo.raw(db + '-Missions', n + part)
            if d: mongo.insert(to + '-Missions', n + part, d)
        d = mongo.raw(db + '-Boxes', n)
        if d: mongo.insert(to + '-Boxes', n, d)
    print('copied %d missions into %s-Missions (%d with a boss arena that changes or is real)' % (len(names), to, len(changed)))
    if not all_of:
        write_changes(mongo, to, changes)


def main():
    a = sys.argv[1:]
    opt = lambda n: a[a.index(n) + 1] if n in a else None
    mongo = None
    if not a:
        sys.exit(__doc__)
    if a[0] == '--drop':
        if not re.fullmatch(r'PSUCopy\w+', a[1]):
            sys.exit('only a PSUCopy... database')
        mongo = Mongo()
        for s in ('-Missions', '-Boxes', ''):
            mongo.cmd(a[1] + s, [('dropDatabase', 1)])
        print('dropped', a[1]); return
    if a[0] == 'restore':
        mongo = Mongo()
        for r in json.load(open(a[2], encoding='utf-8')):
            raw = Raw(base64.b64decode(r['bson']))
            mongo.cmd(a[1] + '-Missions', [('update', r['collection']), ('updates', [collections.OrderedDict(q={'_id': dec(raw)['_id']}, u=raw, upsert=True)])])
        print('restored', a[2]); return
    db, files = a[1], [x for x in a[2:] if x.endswith('.json') and x not in (opt('--out'), opt('--backup'))]
    if a[0] not in ('list', 'rows', 'copy', 'apply') or not files:
        sys.exit(__doc__)
    if a[0] == 'apply' and (not opt('--backup') or os.path.exists(opt('--backup'))):
        sys.exit('apply needs --backup <a file that is not there yet>')
    mongo = Mongo()
    changes, missions = plan(db, files, mongo)
    show(changes, opt('--out'))
    if a[0] == 'rows':
        write_rows(changes)
    elif a[0] == 'copy':
        copy(mongo, db, opt('--to') or '', changes, missions, '--all' in a)
    elif a[0] == 'apply':
        old = []
        for c in sorted({p['mission'] + s for p in changes for s in ([' - Enemies'] if p['delete'] else []) + [x[0] for x in p['set']]}):
            ids = {i for p in changes for i in (p['delete'] if p['mission'] + ' - Enemies' == c else [])} | {i for p in changes for s, i, _ in p['set'] if p['mission'] + s == c}
            old += [{'collection': c, 'bson': base64.b64encode(r).decode()} for r in mongo.raw(db + '-Missions', c) if dec(r)['_id'] in ids]
        json.dump(old, open(opt('--backup'), 'w', encoding='utf-8'))
        print('backup of %d documents: %s' % (len(old), opt('--backup')))
        write_changes(mongo, db, changes)


if __name__ == '__main__':
    main()
