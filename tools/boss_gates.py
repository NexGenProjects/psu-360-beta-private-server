"""Real bosses for every imported mission's boss gates (added 2026-12-23), one step all the importers share: tools/full360_missions.py,
tools/online_missions.py's mission() (tools/patch_missions.py's free, packs, story and --fan) and tools/pspi_missions.py.

A boss arena holds a TBossGate (object type 35): its boss_row is the boss's number, its place and facing are where the boss is made (82175B50,
82176088; the 1105 names the gate's own spot). real_bosses() gives the arena the boss the server has a TEMPLATE for: a sheets/bosses.json row
with one of TEMPLATES' ids. No template: the stand-in group stays, and the arena turns real by itself once the template's row is in the sheet
(tools/boss_saved.py). Every gate is kept in the mission's "gates" list either way, so the saved missions never need a new import for that.

tools/boss_arenas.json: what a map needs of its own, one row a map (and boss numbers): a template for a boss the beta lacks, another spot or
facing, arena points, an enemy group while no template serves. join: puts agents' arena.json files into it.

usage: python -I tools/boss_gates.py join <boss_arenas.json> <arena.json>...      python tools/boss_gates.py floor <DATA folder> (needs numpy)"""
import collections, json, math, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
SHEET = os.path.join(os.path.dirname(HERE), 'sheets', 'bosses.json')
ARENAS = os.path.join(HERE, 'boss_arenas.json')
MADE = 'tools/boss_saved.py'      # in the source of every row boss_saved.py writes: such a row is no template
OLD_MADE = 'tools/full360_bosses.py'
# BossText_AE number -> the sheets/bosses.json row its fights are copied from (rows 6 / 7 and 8 / 9: the offline and online class of one boss)
TEMPLATES = {0: 'de-ragnus', 1: 'de-ragan', 2: 'onmagoug', 3: 'dimmagolus', 4: 'adahna-degahna', 5: 'magas-maggahna', 6: 'dulk-fakis-1', 7: 'dulk-fakis-1',
             8: 'dulk-fakis-2', 9: 'dulk-fakis-2', 10: 'zoal-goug'}
# until a boss's own template is there: its own model with a relative's moves (since 2026-12-21: De Ragnus, Dimmagolus), no cutscene
BORROW = {0: 'de-ragan', 3: 'onmagoug'}
FAMILY = {6: 7, 8: 9}      # the same boss under two numbers
NAMES = {0: 'De Ragnus', 1: 'De Ragan', 2: 'Onmagoug', 3: 'Dimmagolus', 4: 'Adahna Degahna', 5: 'Magas Maggahna', 6: 'Dulk Fakis', 7: 'Dulk Fakis',
         8: 'Dulk Fakis (second form)', 9: 'Dulk Fakis (second form)', 10: 'Zoal Goug', 11: 'Alterazgohg', 12: 'De Rol Le', 13: 'Mother Brain'}


def psu_number(game, row):
    """A gate's boss number as the 360 and the PC count (BossText). Infinity put a boss of its own at 13: its 14 is Mother Brain, PSU's 13; past
    that only Infinity has them ('pspi-<row>')."""
    if game != 'pspi' or row <= 12:
        return row
    return 13 if row == 14 else 'pspi-%d' % row


def is_made(row):
    return MADE in row.get('source', '') or OLD_MADE in row.get('source', '')


def templates(sheet=None):
    s = sheet or json.load(open(SHEET, encoding='utf-8'))
    return {r['id']: r for r in s['rows'] if not is_made(r)}


def arena_rows(path=None):
    p = path or ARENAS
    return json.load(open(p, encoding='utf-8'))['rows'] if os.path.exists(p) else []


def arena_of(rows, game, number, map_file, mission=None):
    """What boss_arenas.json says for a gate: its map's rows laid over each other, one naming the boss's number over one that doesn't, one naming the
    mission over both. None: nothing."""
    fits = [r for r in rows if r['map'] == map_file and (not r.get('game') or r['game'] == game) and (not r.get('numbers') or number in r['numbers'])
            and (not r.get('missions') or mission is None or mission in r['missions'])]
    out = {}
    for r in sorted(fits, key=lambda r: (bool(r.get('missions')) and mission is not None, bool(r.get('boss_template')), bool(r.get('numbers')))):
        out.update((k, v) for k, v in r.items() if v is not None)
    return out or None


def choose(gate, mission=None, have=None, rows=None):
    """(template id, the boss's number in the beta's table, the map's own row) for a gate; no template: (None, None, row)."""
    have = templates() if have is None else have
    row = arena_of(arena_rows() if rows is None else rows, gate['game'], gate['number'], gate['map'], mission)
    if row and row.get('boss_template') in have:
        return row['boss_template'], have[row['boss_template']]['boss'], row
    n = psu_number(gate['game'], gate['number'])
    for pick in (TEMPLATES, BORROW):
        if pick.get(n) in have:
            return pick[n], n, row
    return None, None, row


def gates_of(block):
    """A quest block's boss gates (its r0 layout), the first is the one the arena uses."""
    v = block['variants'].get('r0') or {}
    if 'same_as' in v:
        v = block['variants'][v['same_as']]
    return [o for o in v.get('objects', []) if o['kind'] == 'boss_gate' and isinstance((o.get('params') or {}).get('boss_row'), int)]


def arena_order(blocks, notes):
    """A mission's blocks in the order they are played (added 2026-12-23). The disc hangs shops and bonus rooms off a sector before the boss, and our
    missions run in one line, so such a room came after the arena and the boss was no longer the end. A room after the first arena that no arena leads
    to goes before it, or out when it has no enemies and no boxes; of two arenas on one map that both leave the mission (the disc picks one) the first stays."""
    def there(b, c):
        return any(e['to'].get('quest') == 'this' and (e['to'].get('zone'), e['to'].get('map')) == (c['zone'], c['map']) for e in b.get('exits', []))

    def filled(b):
        v = b['variants'].get('r0') or {}
        v = b['variants'][v['same_as']] if 'same_as' in v else v
        return bool(v.get('enemies')) or any(o['kind'] == 'box' for o in v.get('objects', []))
    first = next((i for i, b in enumerate(blocks) if gates_of(b)), None)
    if first is None:
        return blocks
    before, rooms, arenas = list(blocks[:first]), [], []
    for b in blocks[first:]:
        if gates_of(b):
            if any(a.get('installed_as') == b.get('installed_as') and not there(a, b) for a in arenas):
                notes['second arena of a choice left out'] += 1
            else:
                arenas.append(b)
        elif any(there(a, b) for a in arenas):      # the arena leads on to it: as the disc has it
            return blocks
        elif filled(b):
            rooms.append(b); notes['side room put before the arena'] += 1
        else:
            notes['empty side room after the arena left out'] += 1
    return before + rooms + arenas


def way_out(doors, gate, row, start, fight):
    """An arena's ways on (end, next) wait for its fight: `fight` is "boss" or the stand-in group's id. Each stands where the map's row says (exit),
    else at its own doorway on the disc, else (none, or one within 60 of where players arrive) at the boss's spot. Added 2026-12-23."""
    row = row or {}
    spot = row.get('exit') or (row.get('group_pos') if fight != 'boss' else None) or row.get('pos') or [gate[k] for k in 'xyz']
    for d in doors:
        if d['kind'] in ('end', 'next'):
            d['afterFight'] = fight
            near = start is not None and (d['x'] - start['x']) ** 2 + (d['z'] - start['z']) ** 2 < 60 ** 2
            if row.get('exit') or d['kind'] == 'end' or d.get('made') or near or abs(d['x'] - gate['x']) < 1 and abs(d['z'] - gate['z']) < 1:
                d['x'], d['y'], d['z'] = spot


def real_bosses(quest_blocks, blocks, game, notes, mission=None):
    """Marks the built blocks (pspi_missions.mission_blocks) that hold a boss gate. A gate whose boss has a template: the block's "boss", no enemy
    groups (the boss's hit numbers start where a group's do), no door waiting on one. Returns the mission's gates: block, number (the game's own),
    game, map, x y z facing (the gate's), boss (the template, None while there is none)."""
    out, have, rows = [], templates(), arena_rows()
    for b in quest_blocks:
        for o in gates_of(b)[:1]:
            i = next((i for i, blk in enumerate(blocks) if (blk['pspi']['zone'], blk['pspi']['map']) == (b['zone'], b['map']) and not blk.get('gate')), None)
            if i is None:
                continue
            blk = blocks[i]
            g = collections.OrderedDict([('block', i + 1), ('number', o['params']['boss_row']), ('game', 'pspi' if b.get('_src', game) == 'pspi' else 'psu'), ('map', blk['map']),
                                         ('x', round(o['pos'][0], 3)), ('y', round(o['pos'][1], 3)), ('z', round(o['pos'][2], 3)), ('facing', round(o['rot'][1], 1)),
                                         ('start', [blk['spawn']['x'], blk['spawn']['z']])])
            g['boss'], number, row = choose(g, mission, have, rows)
            blk['gate'] = True
            if g['boss']:
                blk['boss'] = g['boss']
                blk['enemies'] = []
                way_out(blk['doors'], g, row, blk['spawn'], 'boss')
                notes['real boss: ' + g['boss']] += 1
            else:
                group = stand_in_group(row)
                if group and [e['id'] for e in blk['enemies']] == ['b%d-boss' % (i + 1)]:
                    e = blk['enemies'][0]
                    if group['rows']:
                        e.update(rows=group['rows'], waves=False, wake=group['wake'], walk=group['walk'])
                    if group['spot']:      # the gate hangs off the floor: the group on it
                        e.update(zip('xyz', group['spot']))
                    notes['boss arena given its own stand-in group'] += 1
                if [e['id'] for e in blk['enemies']] == ['b%d-boss' % (i + 1)]:
                    way_out(blk['doors'], g, row, blk['spawn'], blk['enemies'][0]['id'])
                notes['boss with no template: %s' % psu_number(g['game'], g['number'])] += 1
            out.append(g)
    for blk in blocks:
        blk.pop('gate', None)
    return out


def stand_in_group(row):
    """The enemy group a map's row names for as long as no template serves it: {rows (None: the importer's own), wake, walk, spot}, None for no change."""
    if not row or not (row.get('enemy_group') or row.get('group_pos') or row.get('exit')):
        return None
    return {'rows': [list(r) for r in row.get('enemy_group') or []], 'wake': row.get('wake', 300), 'walk': row.get('walk', 400), 'spot': row.get('group_pos') or row.get('exit')}


# ---- the sheet's rows
def slug(name):
    """A mission's place name, as server/Data/ImportedMissions.cs Slug makes it (char.IsLetterOrDigit)."""
    return re.sub('-+', '-', ''.join(c if c.isalnum() else '-' for c in name.lower())).strip('-')


# what a boss_arenas.json row may set in a boss's row besides its spot (only columns the sheet has are taken)
OWN = ('cutscene', 'form', 'moves', 'style', 'slot', 'part_mode', 'level_bonus', 'hp_rate', 'atp_rate', 'dfp_rate', 'ata_rate', 'evp_rate', 'luck_rate', 'exp_rate', 'report_wait', 'move_wait')


def off_start(gate, pos, ry):
    """How far (degrees, -180 to 180) a facing looks past the spot where players come in; None without that spot in the gate's record."""
    s = gate.get('start')
    if not s or (s[0] - pos[0]) ** 2 + (s[1] - pos[2]) ** 2 < 1:
        return None
    return (math.degrees(math.atan2(s[0] - pos[0], s[1] - pos[2])) - ry + 180) % 360 - 180


def facing(gate, pos, own):
    """A boss's facing. The disc's gates count 0 as +z and 90 as +x and turn the boss to where players come in (De Ragnus, De Ragan, Onmagoug, Dimmagolus,
    Adahna, Magas, both Dulk Fakis: 0 to 17 degrees off in every mission of both games but one), so a boss in its own arena takes its gate's. One in an
    Infinity boss's place (own: the map's row) takes that row's or the gate's, whichever looks at the players, else the quarter turn nearest them."""
    if not own or not own.get('boss_template'):
        return float(gate['facing'])
    for ry in (own.get('ry'), gate['facing']):
        if ry is not None and abs(off_start(gate, pos, ry) or 0) <= 60:
            return float(ry)
    return float(round((off_start(gate, pos, 0) or 0) / 90.0) * 90)


def boss_row(saved, gate, have, rows, known_moves):
    """The sheets/bosses.json row of one gate of a saved mission: its template's, at the gate's own spot and facing, keyed on the saved name."""
    tid, number, own = choose(gate, gate.get('mission'), have, rows)
    if tid is None:
        return None
    t = have[tid]
    row = collections.OrderedDict(t)
    row['id'] = 'gate-%s-%d' % (slug(saved), gate['block'])
    row['place'] = '%s-%d' % (slug(saved), gate['block'])
    row['pos'] = [float(gate[k]) for k in 'xyz']
    row['ry'] = float(gate['facing'])
    row['boss'] = number
    row['moves'] = t.get('moves') or tid
    row['arena'] = t.get('arena') or ''
    same = FAMILY.get(number, number) == FAMILY.get(t['boss'], t['boss'])
    if not same:
        row['cutscene'] = -1
    if same and gate.get('story'):
        row['variant'] = 65535      # every story gate of the full game holds this in +0xA; Adahna Degahna and Magas Maggahna speak by it
    borrowed = bool(own and own.get('boss_template') == tid and TEMPLATES.get(psu_number(gate['game'], gate['number'])) != tid)
    if borrowed:
        row['cutscene'] = -1      # a stand-in for a boss the beta lacks: its scenes are another boss's, filmed in its own arena
    if own and own.get('boss_template') in (None, tid):
        if own.get('pos'):
            row['pos'] = [float(v) for v in own['pos']]
        for c in OWN:
            if own.get(c) is not None and c in t and (c != 'moves' or own[c] in known_moves):
                row[c] = own[c]
                if c.endswith('_rate') and row.get('param'):      # its own health for this place: the rates count, not the template's Param file
                    row['param'] = None
    row['ry'] = facing(gate, row['pos'], own if own and own.get('boss_template') == tid else None)
    who = NAMES.get(psu_number(gate['game'], gate['number']), "Infinity's boss %s" % gate['number'])
    if own and own.get('name'):
        who = own['name']
    row['purpose'] = '%s in %s (block %d): %s' % (who, saved, gate['block'], "its own fight" if same and not (own and own.get('boss_template')) else
                                                 'played by %s' % tid if own and own.get('boss_template') == tid else "its own model with %s's moves" % tid)
    row['source'] = "the mission's own boss gate (number %s, %s, map %s: %s facing %s); template %s; %s, added 2026-12-23" % (
        gate['number'], 'Portable 2 Infinity' if gate['game'] == 'pspi' else 'the 360 / PC game', gate['map'], [gate[k] for k in 'xyz'], gate['facing'], tid, MADE)
    return row


# ---- agents' arena.json files into boss_arenas.json
def rows_of(g, tag, alone):
    """An agent's arena record as boss_arenas.json rows: its own names for the fields are taken as they came (2026-12-23)."""
    clean = lambda m: re.sub(r' \((?:P2I|PSPI|block \d+|missing[^)]*)\)', '', m).strip()
    pts = g.get('points') or g.get('arena_points')
    pts = pts.get('points') if isinstance(pts, dict) else pts
    grp = g.get('enemy_group') or g.get('until_then_enemy_group') or g.get('fallback_enemy_group') or g.get('fallback_group') or g.get('enemy_group_fallback')
    if isinstance(grp, dict):
        g = dict({k: grp[k] for k in ('wake', 'walk') if k in grp}, until_then_pos=grp.get('pos'), **{k: v for k, v in g.items() if k != 'until_then_pos'})
        grp = grp.get('rows')
    tid = g.get('boss_template')
    if tid and not re.fullmatch(r'[a-z0-9-]+', tid):
        guess = {8: 'dulk-fakis-2', 9: 'dulk-fakis-2', 6: 'dulk-fakis-1', 7: 'dulk-fakis-1'}.get(int((re.findall(r'row (\d+)', tid) or ['0'])[0]))
        print('%s %s: boss_template "%s" read as %s' % (tag, g['map'], tid[:60], guess)); tid = guess
    row = collections.OrderedDict(map=re.sub(r'\.nbl$', '', g['map']), game=g.get('game') or ('psu' if '_bs' in g['map'] else 'pspi'))
    row['numbers'] = g.get('numbers') or ([g['number']] if isinstance(g.get('number'), int) else None)
    row['name'] = g.get('name') or (g['boss'] if isinstance(g.get('boss'), str) else None)
    row['boss_template'] = tid
    if tid:
        row['pos'], row['ry'] = g.get('pos'), g.get('ry')
    for k in OWN:
        if isinstance(g.get(k), (int, float)) or k in ('moves', 'style') and tid:
            row[k] = g.get(k)
    if isinstance(pts, list) and pts and all(isinstance(p, list) and len(p) == 3 for p in pts):
        row['points'] = pts
    elif pts:
        print('%s %s: arena points not a list of x, y, z, left out: %s' % (tag, row['map'], str(pts)[:80]))
    row['exit'] = next((v for v in (g.get('exit'), g.get('end_pad')) if isinstance(v, list)), None)
    if isinstance(grp, list) and grp and all(isinstance(x, list) and len(x) == 2 for x in grp):
        row['enemy_group'], row['wake'], row['walk'] = grp, g.get('wake'), g.get('walk')
    row['group_pos'] = g.get('until_then_pos') or g.get('group_pos') or g.get('pos')
    miss = g.get('missions') or ([g['mission']] if g.get('mission') else None)
    if miss and not alone:
        row['missions'] = [clean(m) for m in miss]
    row['why'] = ' '.join(str(g.get('why') or g.get('reason') or '').split())[:300]
    row['from'] = tag
    row = collections.OrderedDict((k, v) for k, v in row.items() if v is not None)
    out = [row]
    for m, at in (g.get('pos_by_mission') or {}).items():
        out.append(collections.OrderedDict(row, missions=[clean(m)], **{'pos' if tid else 'group_pos': at}))
    return out


def join(dst, files):
    d = json.load(open(dst, encoding='utf-8'), object_pairs_hook=collections.OrderedDict)
    for f in files:
        tag = os.path.basename(os.path.dirname(os.path.abspath(f)))
        got = json.load(open(f, encoding='utf-8'))
        got = got.get('rows') or got.get('arenas') or [got] if isinstance(got, dict) else got
        d['rows'] = [r for r in d['rows'] if r.get('from') != tag]      # a second join replaces what the file gave before
        for g in got:
            if not isinstance(g, dict) or not g.get('map'):
                print('left out (no map):', f); continue
            for row in rows_of(g, tag, sum(isinstance(x, dict) and x.get('map') == g['map'] for x in got) == 1):
                d['rows'].append(row)
                print('%s: %s %s%s -> %s%s' % (tag, row['map'], row.get('numbers', ''), row.get('missions', ''), row.get('boss_template'), ', group %s' % row['enemy_group'] if row.get('enemy_group') else ''))
    json.dump(d, open(dst, 'w', encoding='utf-8', newline='\n'), indent=1, ensure_ascii=False)
    open(dst, 'a', encoding='utf-8', newline='\n').write('\n')


# ---- the arenas' floors (needs numpy)
TWINS = [('bs0100', 'sf8001', 1), ('bs0110', 'sk8001', 10), ('bs0200', 'sk8002', 2), ('bs0210', 'si8001', 2), ('bs0400', 'sr8001', 0), ('bs0600', 'sd8003', 3), ('bs0300', 'sn8008', 4),
         ('bs0500', 'sd8002', 5), ('bs0501', 'sd8002', 5), ('bs0701', 'sn8009', 7), ('bs0800', 'sn8010', 9)]


def floor_of(path):
    """A map's floor triangles (collision.ynr, those facing up) as an n x 3 x 3 array, read as the Level Editor's MapData reads it."""
    import numpy as np, struct
    import quests360 as Q3
    f = Q3.package(open(path, 'rb').read())['collision.ynr']
    d, r = f.d, f.root()
    nv, nt = struct.unpack_from('>I', d, r)[0], struct.unpack_from('>I', d, r + 8)[0]
    v = np.frombuffer(d, '>f4', nv * 3, f.p(r + 4)).reshape(nv, 3).astype(float)
    i = np.frombuffer(d, '>u2', nt * 8, f.p(r + 12)).reshape(nt, 8)[:, :3].astype(int)
    t = v[i[(i < nv).all(axis=1)]]
    n = np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0])
    with np.errstate(all='ignore'):
        up = n[:, 1] / np.linalg.norm(n, axis=1)
    return t[up > .5] if (up > .5).any() else t[up < -.5]


def heights(t, x, z):
    import numpy as np
    A, B, C = t[:, 0], t[:, 1], t[:, 2]
    with np.errstate(all='ignore'):
        d = (B[:, 2] - C[:, 2]) * (A[:, 0] - C[:, 0]) + (C[:, 0] - B[:, 0]) * (A[:, 2] - C[:, 2])
        a = ((B[:, 2] - C[:, 2]) * (x - C[:, 0]) + (C[:, 0] - B[:, 0]) * (z - C[:, 2])) / d
        b = ((C[:, 2] - A[:, 2]) * (x - C[:, 0]) + (A[:, 0] - C[:, 0]) * (z - C[:, 2])) / d
        c = 1 - a - b
        k = (abs(d) > 1e-6) & (a >= -1e-4) & (b >= -1e-4) & (c >= -1e-4)
        return sorted(set(np.round((a * A[:, 1] + b * B[:, 1] + c * C[:, 1])[k], 1).tolist()), reverse=True)


def floor(data):
    """Each beta boss arena against Infinity's map of it: the floors' shared corners, the floor under the gate and under the moves' arena points."""
    import numpy as np
    sys.path.insert(0, HERE)
    path = lambda c: next((p for p in (os.path.join(data, s, 'xf_sn_%s_00.nbl' % c) for s in ('Scene', 'Scene2', '')) if os.path.exists(p)), None)
    spots = {'bs0100': (-256.305, 0, -322.949), 'bs0110': (-190, 0, 120), 'bs0600': (0, 0, 4.983), 'bs0800': (0, -10, -300)}
    forms = json.load(open(os.path.join(os.path.dirname(SHEET), 'gyaos_forms.json'), encoding='utf-8'))['rows']
    for a, b, n in TWINS:
        ta, tb = floor_of(path(a)), floor_of(path(b))
        ca, cb = (set(map(tuple, np.round(t.reshape(-1, 3), 0))) for t in (ta, tb))
        g = spots.get(a, (0, 0, 0))
        off = [f['id'] for f in forms if f['boss'] == TEMPLATES[n] or f['boss'] == BORROW.get(n) for p in f['points'] if not heights(tb, p[0], p[2])]
        print('%s / %s: floor corners %d / %d, shared %d; floor under the gate %s / %s%s' % (a, b, len(ca), len(cb), len(ca & cb), heights(ta, g[0], g[2]), heights(tb, g[0], g[2]),
                                                                                          '; ARENA POINTS OFF THE FLOOR: ' + ', '.join(sorted(set(off))) if off else ''), flush=True)


if __name__ == '__main__':
    if sys.argv[1] == 'join':
        join(sys.argv[2], sys.argv[3:])
    elif sys.argv[1] == 'floor':
        floor(sys.argv[2])
    else:
        sys.exit(__doc__)
