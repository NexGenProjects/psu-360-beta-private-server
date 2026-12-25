"""Portable 2 Infinity's missions for Clad 6's control room (added 2026-12-25), as PSPI has them: tools/pspi_missions.py laid them out more freely.

usage: python -I tools/pspi_room.py <quests.json> <pspi_mission_tables.json> <out.json> [--all] [--only name,name]
       python -I tools/pspi_room.py --bosses <out.json>      writes sheets/bosses.json's rows for its arenas (the missions' names end in "(Infinity)"), no other row

A mission is one group of the room's multiplayer lists (ServerData/Quest/QuestTable: Clad 6, Parum, Neudaiz, Moatoob; open, tactical, urgent), its C / B / A / S /
infinity quests its ranks C / B / A / S / S2, laid out from the lowest. What is kept of the PSP game, all of it in the beta's own terms (the object types and
their settings are the beta's, little-endian):
  - the enemy groups wave by wave ("sega": delay, formation, how many at once, each line's start settings), the flag a group raises when it is down (+0x5C),
    the flag it waits on (+0x5E) and the one that ends it (+0x60); a flag nothing here raises isn't waited for
  - boxes with their model, their hits, the flag they wait on and the ones they raise as they break
  - block doors with the flags they wait for, sliding doors, laser fences, terminals and keys (tools/full360_keys.py's rules), pads, healing pads, checkpoints
The "?????" arena (bs2100, boss 27) is left out: it hangs on a teleporter of its own (type 48, door 9) that only a flag brings out, next to the door that ends the
mission; tools/pspi_missions.py made it every such mission's last block, with De Ragan in it.
Without --all only missions that need no guess: every block on one way, every exit PSPI's own, no boss gate, no stand-in enemy, at most 4 kinds a block."""
import collections, json, os, re, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import full360_keys as K                                                # noqa: E402
import pspi_missions as P                                               # noqa: E402
import boss_gates as G                                                  # noqa: E402

NONE, SECRET = 0xFFFF, ('bs', 2100)
LISTS = {1: ('Clad 6', 'Free'), 2: ('Clad 6', 'Extra'), 4: ('Clad 6', 'Urgent'), 101: ('Parum', 'Free'), 102: ('Parum', 'Extra'), 104: ('Parum', 'Urgent'),
         201: ('Neudaiz', 'Free'), 202: ('Neudaiz', 'Extra'), 204: ('Neudaiz', 'Urgent'), 301: ('Moatoob', 'Free'), 302: ('Moatoob', 'Extra'), 304: ('Moatoob', 'Urgent')}
THINGS = {49: 'checkpoint', 50: 'heal', 62: 'pp'}
FREE = (128, 198)
FENCE_FLAG, DOOR_FLAG = 48, 243          # ImportedMissions.cs: a laser fence's switch, a key door's
STARTS = (0xA, 0xC, 0xE, 0x1A, 0x1C, 0x1E)


def u16s(raw):
    b = bytes.fromhex(raw or '')
    return [int.from_bytes(b[i:i + 2], 'little') for i in range(0, len(b) - 1, 2)]


K.u16s = u16s       # PSPI's settings are the full game's with the bytes the other way round


def flags(xs):
    return [x for x in xs if x != NONE]


def layout(b):
    v = b['variants'].get('r0') or {}
    return b['variants'][v['same_as']] if 'same_as' in v else v


def per_wave(rows):
    out = []
    for r in rows: out[-1].append(r[1]) if r[2].get('with') and out else out.append([r[1]])
    return out


def cut_waves(rows, waves, starts):
    """Waves of at most 10 (the game's spawner takes no more): a bigger one's enemies in PSPI's order, 10 at a time; each part comes as the one before is down."""
    R2, W2, S2, k = [], [], [], 0
    for w, n in zip(waves, per_wave(rows)):
        room = 0
        for (e, c, x), s in zip(rows[k:k + len(n)], starts[k:k + len(n)]):
            while c:
                x = {a: b for a, b in x.items() if a != 'with'}
                if not room: room = 10; W2.append(dict(w)); first = True
                m = min(c, room)
                R2.append([e, m, x if first else dict(x, **{'with': True})]); S2.append(s); first = False; c -= m; room -= m
        k += len(n)
    return R2, W2, S2


def groups_of(b, stand_in, left, stands, notes):
    """The block's enemy groups as the mission's rows, each with PSPI's own waves; every spawn object is one group (its number at +0x63)."""
    out = []
    spawns = [o for o in layout(b).get('objects', []) if o['type'] in (23, 24, 25)]
    for g in layout(b).get('enemies', []):
        s = g.get('spawn')
        if not s:
            raise SystemExit('a group with no spot is left')
        o = next((o for o in spawns if o['pos'] == s['pos'] and o['params'].get('group') == g['group']), None) or next((o for o in spawns if o['pos'] == s['pos']), None)
        w5 = u16s(o['raw'])[0x5C // 2:0x62 // 2] if o else [NONE] * 3
        rows, waves, starts, total = [], [], [], 0
        for w in g['waves']:
            n = 0
            for i, e in enumerate(w['enemies']):
                raw = bytes.fromhex(e['raw'])
                k = stand_in(e['enemy'])
                if P.OWN and not P.OWN.search(e['enemy'] or '') and k != 'seed-vance':
                    stands[(e['enemy'], k)] += e['count']
                x = dict(P.entry_fields(e))
                if n:
                    x['with'] = True
                n += e['count']
                rows.append([k, e['count'], x])
                starts.append({'at%02X' % at: struct.unpack_from('<h', raw, at)[0] for at in STARTS})
            total += n
            if n:
                waves.append({'delay': w['delay'], 'formation': w['formation'], 'atOnce': w['max_out']})
        if any(sum(k) > 10 for k in per_wave(rows)): rows, waves, starts = cut_waves(rows, waves, starts); notes['waves over 10 cut in PSPI\'s order'] += 1
        if total > 30:
            left.append('a group of %d' % total)
        if rows:
            out.append(dict(P.xyz(s['pos']), facing=round(s.get('facing', 0.0), 1), wake=round(P.clamp(s.get('trigger_radius') or 200, 30, 900)), walk=round(P.clamp(s.get('roam') or 200, 50, 900)),
                            rows=rows, waves=len(waves) > 1, sega={'waves': waves, 'starts': starts}, flags=w5))
    return out


def own_flags(blk, unsure, n):
    """PSPI's flag numbers (50 to 100) moved to FREE: the server gives out 16-31 (fight doors), 48-63 (fences), 64-95 (keys), 80 and 199 (ways out) and
    96-127 (boxes) itself, and a fight that raised one of those would open or show the wrong thing."""
    have = []
    def to(f):
        if f not in have: have.append(f)
        return FREE[0] + have.index(f)
    for x in blk['enemies'] + blk['boxes'] + blk['doors']:
        for k in ('raisesFlag', 'waitsFlag', 'endsFlag'):
            if k in x: x[k] = to(x[k])
        if 'afterFlags' in x: x['afterFlags'] = [to(f) for f in x['afterFlags']]
    if len(have) > FREE[1] - FREE[0]: unsure.append('%d flags in block %d' % (len(have), n))


def where_of(blocks, to):
    """The block a door leads to, 'out' of the mission, or None: nowhere we have."""
    if to.get('quest') != 'this': return 'out'
    return next((i for i, b in enumerate(blocks) if (b['zone'], b['map']) == (to.get('zone'), to.get('map'))), None)


def raised_in(objs):
    """The flags a block's fights, boxes and terminals raise."""
    out = set()
    for o in objs:
        if o['type'] in (23, 24, 25): out.update(u16s(o['raw'])[0x5C // 2:0x5E // 2])
        elif o['type'] == 12: out.update(o['params'].get('set_when_broken', []))
        elif o['type'] == 22: out.update(u16s(o['raw'])[14:22])
    return {f for f in out if f < 0x100}


def way(blocks, q):
    """(the blocks in the order they are played, each one's door on, each one's way in, what was left aside).
    PSPI's own rule for a door: it is open once every flag it names is on (0x1000 + n: until flag n is on). A door that names a flag nothing in the block raises
    is shut here too: the bonus rooms behind door 8 wait for 2E, which PSPI sets itself. A way must end at a boss or a door out; of several the longest is taken.
    A door to map 0 or 1 is a draw between the arenas no other door names (Ancient Invader): the first one."""
    notes, doors = collections.Counter(), {}
    named = {where_of(blocks, ex['to']) for b in blocks for ex in b.get('exits', [])}
    drawn = next((i for i, b in enumerate(blocks) if G.gates_of(b) and i not in named), None)
    for i, b in enumerate(blocks):
        objs, up = layout(b).get('objects', []), None
        up = raised_in(objs)
        for ex in b.get('exits', []):
            o = next((o for o in objs if o['type'] == 27 and o['params'].get('door') == ex['door']), None)
            w = next((o for o in objs if o['type'] == 48 and bytes.fromhex(o['raw'])[6] == ex['door']), None)
            need = u16s(o['raw'])[0x5C // 2:0x6C // 2] if o else u16s(w['raw'])[4:12] if w else []
            shut = [f for f in need if 0 < f < 0x100 and f not in up]
            to = where_of(blocks, ex['to'])
            if to is None and ex['to'].get('map') in (0, 1) and drawn is not None:
                to = drawn; notes['an arena PSPI draws: the first of them'] += 1
            if shut and to != 'out':
                if to is not None and to != i: notes['a door PSPI opens by a flag nothing here raises: shut'] += 1
                continue
            if to is not None: doors.setdefault(i, []).append((ex['door'], to, ex['to'].get('n')))
    at = next((i for i, b in enumerate(blocks) if (b['zone'], b['map']) == (q['start'].get('zone'), q['start'].get('map'))), None)
    if at is None: return None, None, None, notes
    best = []

    def ends(i, first): return bool(G.gates_of(blocks[i])) or any(to == 'out' and (d != 0 or not first) for d, to, _ in doors.get(i, []))

    def walk(i, path, via):
        on = {}
        for d, to, n in doors.get(i, []):
            if isinstance(to, int) and to not in path: on.setdefault(to, (d, n))
        if G.gates_of(blocks[i]) and any(to == 'out' for _, to, _ in doors.get(i, [])) or not on:
            if ends(i, i == at): best.append((path, via))
        elif any(to == 'out' and d != 0 for d, to, _ in doors.get(i, [])): best.append((path, via))
        for to, (d, n) in on.items(): walk(to, path + [to], dict(via, **{str(to): (d, n)}))
    walk(at, [at], {})
    if not best: return [at], {}, {at: q['start'].get('n', 0)}, collections.Counter({'no way to an end': 1})
    arena = lambda p: bool(G.gates_of(blocks[p[-1]]))
    path, via = max(best, key=lambda x: (arena(x[0]), len(x[0])))
    if len({tuple(sorted(p)) for p, _ in best}) > 1:
        notes['ways through: %d, the longest taken' % len({tuple(p) for p, _ in best})] = 1
    aside = [b['map'] for i, b in enumerate(blocks) if i not in path]
    if aside: notes['blocks beside the way, left out: %s' % ', '.join(str(m) for m in aside)] = 1
    return path, {path[k]: via[str(path[k + 1])][0] for k in range(len(path) - 1)}, {at: q['start'].get('n', 0), **{int(k): v[1] for k, v in via.items()}}, notes


def build(q, stand_in, name):
    """(blocks, why it isn't sure: a list, stand-ins, notes)"""
    unsure, stands, notes = [], collections.Counter(), collections.Counter()
    blocks = [b for b in q['blocks'] if b.get('reached_by_warps') and (b.get('area_code'), b['map']) != SECRET]
    if not blocks or any(not b.get('installed_as') for b in blocks):
        return None, ['a block with no map'], stands, notes
    for b in blocks:                                  # a group no spawn point names never comes out in PSPI: gone before anything is numbered (K.convert counts them too)
        v = layout(b)
        gone = [g for g in v.get('enemies', []) if not g.get('spawn')]
        if gone:
            v['enemies'] = [g for g in v['enemies'] if g.get('spawn')]
            notes['groups no spawn point of PSPI names: never out there, left out'] += len(gone)
        for o in v.get('objects', []):                # one group at two spawn points comes out at both (Sakura Blast, block 2)
            if o['type'] in (23, 24, 25) and not any(g['spawn']['pos'] == o['pos'] for g in v['enemies']):
                g = next((g for g in v['enemies'] if g['group'] == o['params'].get('group')), None)
                if g:
                    p = o['params']
                    v['enemies'].append(dict(g, spawn=dict(g['spawn'], pos=o['pos'], facing=o['rot'][1], **{k: p[k] for k in ('trigger_radius', 'roam') if k in p})))
                    notes['a second spawn point of one group: a fight of its own'] += 1
    order, door, arrive, said = way(blocks, q)
    if order is None:
        return None, ['no start block'], stands, notes
    notes.update(said)
    exits = {i: [(ex['door'], where_of(blocks, ex['to']), ex['to'].get('n')) for ex in blocks[i].get('exits', [])] for i in order}
    out = []
    for i, bi in enumerate(order):
        b = blocks[bi]
        v = layout(b)
        objs = v.get('objects', [])
        starts = {s['entry']: s for s in v.get('starts', [])}
        s = starts.get(arrive.get(bi))
        if s is None:
            unsure.append('no entrance %s in block %d' % (arrive.get(bi), i + 1))
            s = next(iter(starts.values()), None)
            if s is None:
                return None, unsure, stands, notes
        blk = {'map': b['installed_as'], 'title': (b.get('title') or '').strip() or 'Sector %d' % (i + 1), 'spawn': dict(P.xyz(s['pos']), facing=round(s.get('facing', 0.0), 1)),
               'doors': [], 'enemies': [], 'boxes': [], 'things': [], 'pspi': {'zone': b['zone'], 'map': b['map'], 'area': b['area_code'], 'psp': b.get('psp')}}
        gate = next(iter(G.gates_of(b)), None)
        groups = groups_of(b, stand_in, unsure, stands, notes)
        raised = {f for g in groups for f in g['flags'][:1] if f != NONE}
        for o in objs:
            if o['type'] == 12:
                raised.update(f for f in o['params'].get('set_when_broken', []) if f != NONE)
        terminals = {f: o for o in objs if o['type'] == 22 for f in flags(u16s(o['raw'])[14:22])}
        raised = {f for f in raised if f < 0x100}
        waited = {g['flags'][1] for g in groups} | {f for o in objs for f in ((o['params'].get('appear_when') or []) if o['type'] == 12 else u16s(o['raw'])[0x5C // 2:0x6C // 2] if o['type'] == 27 else u16s(o['raw'])[14:18] if o['type'] == 14 else [])}
        for n, g in enumerate(groups, 1):
            up, wait, end = g.pop('flags')
            g['id'] = 'b%d-fight-%d' % (i + 1, n)
            if up < 0x100: g['raisesFlag'] = up
            if wait in raised: g['waitsFlag'] = wait
            elif wait in terminals: g['terminal'] = terminals[wait]       # out once a key is used: which flag says so is known after K.convert
            elif wait != NONE: notes['fights that waited on something we lack: out at once'] += 1
            if end in raised: g['endsFlag'] = end
            blk['enemies'].append(g)
        kinds = {r[0] for g in groups for r in g['rows']}
        if len(kinds) > 4:
            unsure.append('%d kinds in block %d' % (len(kinds), i + 1))
        # block doors
        for d, j, n in exits[bi]:
            o = next((o for o in objs if o['type'] == 27 and o['params'].get('door') == d), None)
            t = next((o for o in objs if o['type'] == 48 and bytes.fromhex(o['raw'])[6] == d), None)
            if j == 'out':
                kind = 'end' if i == len(order) - 1 and (d != 0 or i) else 'start' if i == 0 else None
            elif d == door.get(bi):
                kind = 'next'
            else:
                kind = 'back' if i and j == order[i - 1] else None
            if kind is None or any(x['kind'] == kind for x in blk['doors']):
                continue
            o = o or t
            if o is None:
                continue
            x = dict(P.xyz(o['pos']), facing=round(o['rot'][1], 1), kind=kind)
            if o['type'] == 27 and kind in ('next', 'end'):
                f = flags(u16s(o['raw'])[0x5C // 2:0x6C // 2])
                f = [y for y in f if y < 0x1000]                  # 0x1000 + n: there until flag n is on (0886A110)
                if any(y not in raised for y in f): notes['ways on that waited on something we lack: open'] += 1
                f = [y for y in f if y in raised]
                if f: x['afterFlags'] = f
            if kind == 'back':
                ts = {t['entry']: t for t in layout(blocks[j]).get('starts', [])}.get(n)
                if ts: x['arrive'] = dict(P.xyz(ts['pos']), facing=round(ts.get('facing', 0.0), 1))
            blk['doors'].append(x)
        want = 'end' if i == len(order) - 1 else 'next'
        if gate:                                                  # an arena: the way on comes out where the boss was, or the fight in its place (boss_gates.way_out)
            if not any(x['kind'] == want for x in blk['doors']):
                blk['doors'].append(dict(P.xyz(s['pos']), facing=0.0, kind=want, made='after the boss'))
            for x in blk['doors']:
                if x['kind'] == want: x.pop('afterFlags', None)
            if blk['enemies']: notes['enemies beside a boss, left out: the boss takes their numbers'] += len(blk['enemies'])
            blk['enemies'] = [dict(P.xyz(gate['pos']), facing=0.0, id='b%d-boss' % (i + 1), wake=300, walk=400, waves=False, rows=[[stand_in('boss:big'), 1, {}], [stand_in('boss:guards'), 4, {}]])]
            blk['boxes'] = []
        if not any(x['kind'] == want for x in blk['doors']):
            unsure.append('no %s door in block %d' % (want, i + 1))
        for o in objs:
            p = o.get('params') or {}
            if o['type'] == 14:
                off = p.get('to_offset') or [0, 0, 0]
                if any(abs(c) > 1 for c in off):
                    x = dict(P.xyz(o['pos']), facing=0.0, kind='warp', model=p.get('model') or 0, radius=P.clamp(p.get('radius', 20) or 20, 10, 60),
                             arrive=dict(P.xyz([a + c for a, c in zip(o['pos'], off)]), facing=0.0))
                    r = u16s(o['raw'])
                    f = flags(r[14:18])
                    if f and f[0] in raised: x['waitsFlag'] = f[0]
                    blk['doors'].append(x)
            elif o['type'] == 12 and len(blk['boxes']) < 256:
                x = dict(P.xyz(o['pos']), facing=round(o['rot'][1], 1), model=p.get('model', 10), hits=P.clamp(p.get('hits', 1) or 1, 1, 9), dropType=(p.get('box_type') or 0) % 2)
                up, wait = [f for f in p.get('set_when_broken', []) if f < 0x100], [f for f in p.get('appear_when', []) if f != NONE]
                if up: x['raisesFlag'] = next((f for f in up if f in waited), up[0])      # of several the one something waits for
                if len([f for f in up if f in waited]) > 1: notes['boxes that raise two flags something waits for: one kept'] += 1
                if wait and wait[0] in raised: x['waitsFlag'] = wait[0]
                elif wait: continue                                  # comes out on a flag nothing raises: not there
                blk['boxes'].append(x)
            elif o['type'] in THINGS and o.get('raw'):
                blk['things'].append({'id': 'b%d-%s-%d' % (i + 1, THINGS[o['type']], len(blk['things']) + 1), 'kind': THINGS[o['type']], 'model': bytes.fromhex(o['raw'])[0],
                                      'x': round(o['pos'][0], 2), 'y': round(o['pos'][1], 2), 'z': round(o['pos'][2], 2), 'facing': round(o['rot'][1], 1), 'scale': 1.0})
        own_flags(blk, unsure, i + 1)
        out.append(blk)
    # keys, terminals, laser fences and sliding doors
    for b in q['blocks']:
        for o in layout(b).get('objects', []):
            if o['type'] == 20:
                raw = bytes.fromhex(o['raw'])
                o['params'] = dict(o['params'], key=raw[0xA], switches=flags(u16s(o['raw'])[8:16]))      # the PSP's list starts 4 bytes later than the 360's
    gates = G.real_bosses([blocks[i] for i in order], out, 'pspi', notes, name)
    for x in gates:
        x['mission'] = name
        own = G.arena_of(G.arena_rows(), 'pspi', x['number'], x['map'], name) or {}
        if x['boss'] and own.get('pos') and own.get('group_pos') and not own.get('exit'):      # the boss stands off the floor: the way out on the arena's own spot
            for d in out[x['block'] - 1]['doors']:
                if d.get('afterFight') == 'boss' and [d['x'], d['y'], d['z']] == own['pos']: d['x'], d['y'], d['z'] = own['group_pos']
    notes['gates'] = gates
    got, cnt = K.convert(q, {'name': q['name'], 'blocks': out})
    for i, blk in enumerate(out):
        bn = i + 1
        blk['keys'] = [k for k in got['keys'] if k['block'] == bn]
        blk['fences'] = [f for f in got['fences'] if f['block'] == bn and (f['x'] - f['x2']) ** 2 + (f['z'] - f['z2']) ** 2 > 25]      # a pair on one spot is no fence
        blk['doors'] += [d for d in got['doors'] if d['block'] == bn and (d['made'].startswith('key door') or d['made'] == 'fight door')]
        # PSPI's terminal raises one flag for its fence, its door and the fight behind them. Here the fence's own switch does (48 + its number in the block) or
        # the key door's (243 + the key's kind); a terminal that opens neither isn't there, and its fight is out at once
        for g in blk['enemies']:
            t = g.pop('terminal', None)
            if not t: continue
            kind = t['params'].get('key_kind')
            f = next((n for n, x in enumerate(blk['fences']) if not x.get('afterFight') and abs(x['terminal']['x'] - t['pos'][0]) + abs(x['terminal']['z'] - t['pos'][2]) < 1), None)
            if f is not None: g['waitsFlag'] = FENCE_FLAG + f
            elif any(x['kind'] == 'door' and x.get('key') == kind for x in blk['doors']): g['waitsFlag'] = DOOR_FLAG + kind
            else: notes['fights that waited on a terminal we lack: out at once'] += 1
            if 'waitsFlag' in g: notes['fights that a key brings out'] += 1
    for k, n in cnt.items(): notes[k] += n
    notes['left out'] = [x for x in got['left_out'] if x.get('what')]
    return out, unsure, stands, notes


def bosses(path):
    import boss_saved
    have, rows = G.templates(), G.arena_rows()
    load = lambda n: json.load(open(os.path.join(HERE, '..', 'sheets', n), encoding='utf-8'))['rows']
    known = {r['boss'] for n in ('boss_moves.json', 'gyaos_moves.json', 'robot_moves.json') for r in load(n)} | set(have)
    out = []
    for m in json.load(open(path, encoding='utf-8'))['missions']:
        for g in m['gates']:
            row = G.boss_row(m['name'], g, have, rows, known)
            if row:
                row['source'] = row['source'].replace('added 2026-12-23', 'added 2026-12-25')
                out.append({'row': row, 'own': G.arena_of(rows, g['game'], g['number'], g['map'], g['mission']), 'map': g['map']})
    boss_saved.write_rows(out, lambda r: re.search(r'-infinity-\d+$', r['place']))
    print(len(out), 'arenas with a boss')


def main():
    if sys.argv[1] == '--bosses': return bosses(sys.argv[2])
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    every = '--all' in sys.argv
    only = set(next((a[7:] for a in sys.argv if a.startswith('--only=')), '').split(',')) - {''}
    q = {}
    for m in json.load(open(args[0], encoding='utf-8'))['quests']: q.setdefault(m['quest_id'], m)
    sheet = json.load(open(os.path.join(HERE, '..', 'sheets', 'pspi_enemies.json'), encoding='utf-8'))
    P.OWN = re.compile(next(r['pattern'] for r in sheet['rows'] if r['enemy'] == 'same'), re.I)
    stand_in = P.load_rules()
    missions, skipped = [], []
    for t in json.load(open(args[1], encoding='utf-8')):
        if t['table'] not in LISTS: continue
        for order, g in enumerate(t['groups']):
            ids = [i for i in g['quests'] if i in q and i]
            if not ids or only and g['name'] not in only: continue
            ms = [q[i] for i in ids]
            blocks, unsure, stands, notes = build(ms[0], stand_in, g['name'])
            ranks = []
            for m in ms:
                r = P.TO_RANK.get(m.get('rank'))
                if r is None or any(x['rank'] == r for x in ranks): continue
                lv = P.clamp(m.get('enemy_level') or 1, 1, 200)
                ranks.append({'rank': r, 'requiredLevel': m.get('player_level_min') or 0, 'enemyLevel': lv, 'reward': int(round((100 + 12 * lv) / 10.0)) * 10})
            ranks.sort(key=lambda x: ['C', 'B', 'A', 'S', 'S2'].index(x['rank']))
            if not ranks: unsure.append('no ranks')
            elif ranks[0]['rank'] != 'C': unsure.append('starts at rank ' + ranks[0]['rank'])
            if stands: unsure.append('stand-ins ' + ', '.join('%s as %s' % k for k in stands))
            if notes.pop('no way to an end', 0): unsure.append('no way through to a boss or a door out')
            if blocks is None or unsure and not every:
                skipped.append((LISTS[t['table']], g['name'], unsure)); continue
            lay, gates = ms[0], notes.pop('gates', [])
            name = re.sub(r'[$.\x00]', '', g['name']).strip()[:42] + ' (Infinity)'      # beside the older imports and the full game's missions of the same names
            missions.append({'name': name, 'location': (lay.get('subtitle') or name).strip()[:40], 'orders': ' '.join((lay.get('description') or '').split())[:200] or 'Clear the area.',
                             'clearText': (lay.get('clear_text') or 'Mission cleared!').strip()[:60], 'maxRank': ranks[-1]['rank'], 'ranks': ranks, 'counter': 360, 'endAt': 'clad-6',
                             'pspi': {'quest_ids': ids, 'list': ' '.join(LISTS[t['table']]), 'order': order, 'unsure': unsure, 'notes': notes}, 'blocks': blocks, 'gates': gates})
    json.dump({'made': 'tools/pspi_room.py', 'missions': missions, 'skipped': skipped}, open(args[2], 'w', encoding='utf-8'), ensure_ascii=False)
    print(len(missions), 'missions,', sum(len(m['ranks']) for m in missions), 'ranks,', sum(len(m['blocks']) for m in missions), 'blocks,', sum(len(b['enemies']) for m in missions for b in m['blocks']), 'enemy groups,',
          sum(len(b['boxes']) for m in missions for b in m['blocks']), 'boxes;', len(skipped), 'not taken')
    for m in missions: print('  +', m['pspi']['list'], '|', m['name'], '|', len(m['blocks']), 'blocks', {k: v if k != 'left out' else len(v) for k, v in m['pspi']['notes'].items() if k != 'left out' or v})
    for l, n, why in skipped: print('  -', ' '.join(l), '|', n, '|', '; '.join(sorted(set(why))))


if __name__ == '__main__':
    main()
