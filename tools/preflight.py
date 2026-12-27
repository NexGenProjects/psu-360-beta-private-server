"""Preflight: lay every sheet's rows and columns over each other and list what would fail.

- every row has every column of its sheet filled (no "", null, "TODO", "?")
- packet rows: known server ids (systems.json), field types, offsets inside the packet, size multiple of 4,
  fixed values parse, no overlapping fields, unique (server, dir, cmd)
- game_patch rows: hex address, max_len set, value placeholders known to the launcher
- xenia_launch rows: placeholders known to the launcher
- music rows: a music_tracks row (the game's table) whose file is on the disc
- zones rows: referenced from nothing missing, spawn has 3 numbers, init has 5 numbers, kind known, music is none or a music row
- objects rows: place is a zones row, pos and rot have 3 numbers, kind known
Exit code 1 when anything is listed.  usage: python -I tools/preflight.py
"""
import json, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEETS = os.path.join(ROOT, 'sheets')
PLACEHOLDERS = {'{server}', '{patch_port}', '{login_port}', '{api_port}', '{title}', '{client_ip}', '{server_ip}', '{player}', '{in_lobby}', '{game_patch}', '{save_copies}', '{copies_taken}', '{palette_kept}', '{bag_put_back}', '{stopping}', '{account_deleted}', '{content_list}'}
TYPES = {'u8': 1, 'u16': 2, 'u32': 4, 'u16be': 2, 'u32be': 4, 'f32': 4}
problems = []


def load(name):
    with open(os.path.join(SHEETS, name), encoding='utf-8') as f:
        return json.load(f)


def empty(v):
    return v is None or (isinstance(v, str) and v.strip() in ('', 'TODO', '?', 'tbd'))


def check_columns(sheet, name):
    for i, row in enumerate(sheet['rows']):
        rid = row.get('id', '#%d' % i)
        for c in sheet['columns']:
            if name == 'bosses' and c == 'arena' and row.get(c) == '':
                continue        # '' is the fight's own arena points (added 2026-12-23)
            if name == 'mag_feeds' and c == 'prefix' and row.get(c) == '':
                continue        # '' is the row for everything else
            if c not in row or empty(row[c]):
                problems.append('%s / %s / %s: empty' % (name, rid, c))


def placeholders_ok(text, where):
    for ph in re.findall(r'\{[a-z_]+\}', text):
        if ph not in PLACEHOLDERS:
            problems.append('%s: unknown placeholder %s' % (where, ph))


systems = load('systems.json')
check_columns(systems, 'systems')
server_ids = {r['id'] for r in systems['rows']}

packets = load('packets.json')
check_columns(packets, 'packets')
seen = set()
for row in packets['rows']:
    rid = row['id']
    for s in row['server'].split(','):
        if s not in server_ids:
            problems.append('packets / %s / server: "%s" is not a systems row' % (rid, s))
    if row['dir'] not in ('S2C', 'C2S'):
        problems.append('packets / %s / dir: %s' % (rid, row['dir']))
    if not re.fullmatch(r'[0-9A-Fa-f]{4}', row['cmd']):
        problems.append('packets / %s / cmd: %s' % (rid, row['cmd']))
    if row['size'] % 4:
        problems.append('packets / %s / size %d not a multiple of 4' % (rid, row['size']))
    key = (row['server'], row['dir'], row['cmd'].upper())
    if key in seen and row['dir'] == 'C2S':        # a reply can come in more than one shape (0105 action 0x10 is 0xB0 bytes); a request routes by its command, so one row each
        problems.append('packets / %s: duplicate %s' % (rid, key))
    seen.add(key)
    used = []
    for f in row['fields']:
        for c in ('name', 'off', 'type', 'value'):
            if c not in f or empty(f[c]):
                problems.append('packets / %s / field %s / %s: empty' % (rid, f.get('name'), c))
        t = f.get('type')
        if t not in packets['field_types']:
            problems.append('packets / %s / field %s: unknown type %s' % (rid, f.get('name'), t))
            continue
        n = TYPES.get(t) or f.get('len')
        if not n:
            problems.append('packets / %s / field %s: needs len' % (rid, f['name']))
            continue
        lo, hi = f['off'], f['off'] + n
        if lo < 8 or hi > row['size']:
            problems.append('packets / %s / field %s: 0x%X..0x%X outside the %d-byte packet' % (rid, f['name'], lo, hi, row['size']))
        for (a, b, other) in used:
            if lo < b and a < hi:
                problems.append('packets / %s / field %s overlaps %s' % (rid, f['name'], other))
        used.append((lo, hi, f['name']))
        v = f['value']
        if row['dir'] == 'S2C' and v != 'arg':
            try:
                int(v, 0) if t != 'f32' else float(v)
            except ValueError:
                problems.append('packets / %s / field %s: fixed value %r is not a number' % (rid, f['name'], v))
        if row['dir'] == 'C2S' and v != 'read':
            problems.append('packets / %s / field %s: client fields must be "read"' % (rid, f['name']))

gp = load('game_patch.json')
check_columns(gp, 'game_patch')
owt = load('own_types.json')           # AOTI's enemies as types of their own (added 2026-12-23): checked with the others, on or off
if owt['on'] or os.path.exists(os.path.join(SHEETS, 'own_types_patch.json')):
    gp = dict(gp, rows=gp['rows'] + load('own_types_patch.json')['rows'])
# Portable 2 Infinity's enemies as themselves (added 2026-12-25): rows far from the others', a type each, the shared numbers once, and enemies.json says the same
pst = load('pspi_types.json')
gp = dict(gp, rows=gp['rows'] + load('pspi_types_patch.json')['rows'])
for k, lo, hi, rows in (('type', 136, 224, pst['rows']), ('kind', 0, 216, pst['rows']), ('package', 262, 384, pst['packages']), ('number', 181, 768, pst['effects'])):
    v = [r[k] for r in rows]
    if len(set(v)) != len(v) or any(not lo <= x < hi for x in v):
        problems.append('pspi_types / %s: twice, or outside %d-%d' % (k, lo, hi - 1))
_en = {r['id']: r for r in load('enemies.json')['rows']}
for r in pst['rows']:
    e = _en.get(r['enemy'])
    if r['row'] != 1000 + r['kind']:
        problems.append('pspi_types / %s: the row is not 1000 + its kind' % r['enemy'])
    on = pst['on'] and r['group'] in pst['groups']                      # a creature of a group that isn't on stays its stand-in
    if e is None or (e['row'] == r['row']) != on or (e['kind'] == r['type']) != on:
        problems.append('pspi_types / %s: enemies.json has another row or kind (tools/own_enemy_rows.py)' % r['enemy'])
_own = {r['type'] for r in pst['rows'] if r['group'] in pst['groups']}
for f, k in (('enemy_forms.json', 'kind'), ('enemy_attacks.json', 'kind')):      # tools/pspi_rows.py
    if {r[k] for r in load(f)['rows'] if r[k] >= 136} != (_own if pst['on'] else set()): problems.append('%s: its Infinity creatures are not the ones of pspi_types.json that are on' % f)
if len(pst['stand_in_types']) != 216 or len(pst['aoti_stand_in_types']) != 42 or any(not 0 <= t < 94 for t in pst['stand_in_types'] + pst['aoti_stand_in_types']):
    problems.append('pspi_types: 216 stand_in_types and 42 aoti_stand_in_types, all of them types of the beta itself (without the types file no other is there)')
if {t['type'] for t in load('own_types_data.json')['types']} != {r['kind'] for r in owt['rows']}:
    problems.append('own_types_data: its types are not those of own_types.json')
for k in ('title_id', 'module_hash'):
    if empty(gp.get(k)):
        problems.append('game_patch / %s: empty' % k)
for r in gp['rows']:
    if not re.fullmatch(r'0x[0-9A-Fa-f]{8}', r['address']):
        problems.append('game_patch / %s / address: %s' % (r['id'], r['address']))
    placeholders_ok(r['value'], 'game_patch / %s / value' % r['id'])
# a row's "original" (optional, hex) must be what the beta has at its address, as many bytes as it writes; no two rows write the same byte (added 2026-12-22)
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import patch_check
problems += patch_check.problems(gp['rows'], patch_check.image())
import level_patch      # levels past 200 (added 2026-12-26)
problems += patch_check.problems(level_patch.rows(load('levels.json')), patch_check.image(), 'level_patch')
import gen as _gen
problems += level_patch.problems(load('levels.json'), _gen.patch_rows())
_spans = sorted((int(r['address'], 16), int(r['address'], 16) + patch_check.written(r), r['id']) for r in gp['rows']
                if re.fullmatch(r'0x[0-9A-Fa-f]{8}', r['address']) and patch_check.written(r))
for (a0, a1, i0), (b0, b1, i1) in zip(_spans, _spans[1:]):
    if b0 < a1:
        problems.append('game_patch / %s: writes over %s (%08X)' % (i1, i0, b0))
if len({r['id'] for r in gp['rows']}) != len(gp['rows']):
    problems.append('game_patch: two rows share an id')

run = load('run_speed.json')
check_columns(run, 'run_speed')
run_vals = {r['id']: r['value'] for r in run['rows']}
for need, low, high in (('hold_seconds', 0, 30), ('ramp_seconds', 0.05, 30), ('percent_per_point', 0, 100), ('max_percent', 0, 100),
                        ('min_stick', 0, 1), ('turn_reset_degrees', 1, 180), ('stop_gap_seconds', 0.05, 2), ('speed_stat', 0, 7)):
    if not isinstance(run_vals.get(need), (int, float)) or not low <= run_vals[need] <= high:
        problems.append('run_speed / %s: a number from %s to %s' % (need, low, high))
for need in ('hook_call', 'code_address', 'state_address', 'speed_function', 'stat_function', 'pad_vtable'):
    if not re.fullmatch(r'0x[0-9A-Fa-f]{8}', str(run_vals.get(need))):
        problems.append('run_speed / %s: a game address' % need)

xl = load('xenia_launch.json')
check_columns(xl, 'xenia_launch')
for r in xl['rows']:
    placeholders_ok(r['value'], 'xenia_launch / %s / value' % r['id'])

xa = load('xenia_api.json')
check_columns(xa, 'xenia_api')
for r in xa['rows']:
    placeholders_ok(r['path'] + r['body'], 'xenia_api / %s' % r['id'])

if os.path.exists(os.path.join(SHEETS, 'zones.json')):
    z = load('zones.json')
    check_columns(z, 'zones')
    music = load('music.json')
    check_columns(music, 'music')
    music_ids = {r['id'] for r in music['rows']}
    for r in music['rows']:
        if not (isinstance(r.get('track'), int) and 0 < r['track'] < 1000) or not str(r.get('file', '')).endswith('.adx'):
            problems.append('music / %s: track a number of the game table, file an .adx' % r['id'])
    tracks = load('music_tracks.json')
    check_columns(tracks, 'music_tracks')
    table = {r['track']: r for r in tracks['rows']}
    songs = {s['target'] for s in load('dlc_import.json').get('songs', [])}      # made on the player's PC from his PSP disc (DLC Importer --songs), added 2026-12-24
    for r in music['rows']:
        t = table.get(r.get('track'))
        if t is None or t['file'] != r.get('file') or not (t['on_disc'] or r.get('imported_by') in ('xbox360-full', 'aoti-360') or r.get('imported_by') == 'pspi' and r.get('file') in songs):      # imported_by: a DLC Importer step copies the file (the server plays nothing until it has), 2026-12-21
            problems.append('music / %s: track %s must be a music_tracks row with the same file, on the disc' % (r['id'], r.get('track')))
    for r in z['rows']:
        if not (isinstance(r.get('spawn'), list) and len(r['spawn']) == 3):
            problems.append('zones / %s / spawn: needs [x, y, z]' % r['id'])
        if not (isinstance(r.get('init'), list) and len(r['init']) == 5):
            problems.append('zones / %s / init: needs the 5 values of 0200' % r['id'])
        if len(r.get('menu', '')) > 15:
            problems.append('zones / %s / menu: longer than the 15 characters a list shows' % r['id'])
        if r.get('kind') not in ('lobby', 'room', 'mission'):
            problems.append('zones / %s / kind: %s' % (r['id'], r.get('kind')))
        if r.get('music') != 'none' and r.get('music') not in music_ids:
            problems.append('zones / %s / music: "%s" is not a music row' % (r['id'], r.get('music')))
    if not any(r['id'] == 'my-room' and r.get('kind') == 'room' for r in z['rows']) or not any(r.get('kind') == 'lobby' for r in z['rows']):
        problems.append('zones: needs the room my-room and at least one lobby')      # more rooms since 2026-12-25: the shop room and the AOTI rooms
    merges = load('dlc_import.json').get('map_merges', [])
    for r in z['rows']:
        if r.get('kind') == 'room' and r.get('copy_of'):      # a copy of an add-on room (added 2026-12-25): its way out needs object row 1510, which the DLC Importer puts in
            m = [m for m in merges if m['target'].endswith('/' + r['file'] + '.nbl')]
            if len(m) != 1 or 1510 not in m[0].get('rows', []) or r['copy_of'] not in m[0]['base'] or r['file'] != 'xf_sn_cm%04d_00' % r['map']:
                problems.append('zones / %s: a room made from %s needs one dlc_import map_merges row that writes %s with object row 1510 (its exit)' % (r['id'], r['copy_of'], r['file']))
    objects = load('objects.json')
    check_columns(objects, 'objects')
    places = {r['id'] for r in z['rows']}
    for r in objects['rows']:
        if r['place'] not in places:
            problems.append('objects / %s / place: "%s" is not a zones row' % (r['id'], r['place']))
        if r['kind'] != 'uni-cube':
            problems.append('objects / %s / kind: %s' % (r['id'], r['kind']))
        for c in ('pos', 'rot'):
            if not (isinstance(r.get(c), list) and len(r[c]) == 3):
                problems.append('objects / %s / %s: needs 3 numbers' % (r['id'], c))
    lobj = load('lobby_objects.json')      # the full game's own lobby objects (added 2026-12-21)
    check_columns(lobj, 'lobby_objects')
    for r in lobj['rows']:
        if r['place'] not in places:
            problems.append('lobby_objects / %s / place: "%s" is not a zones row' % (r['id'], r['place']))
        if r['type'] not in (4, 9, 18, 40, 42, 53, 56, 62) or len(r['params']) % 2 or not re.fullmatch('[0-9a-f]*', r['params']):
            problems.append('lobby_objects / %s: type 4, 9 (the casino), 18, 40, 42 (the fixed things of a room), 53, 56 or 62 and params as hex' % r['id'])
        if r['type'] == 42:      # TMyRoomSetter (added 2026-12-24): slot, kind, model, radius; only the Vision phone's kind and Edit shop's (2026-12-25) are answered by the server
            import struct as _s
            b = bytes.fromhex(r['params'])
            if r['class'] != 6 or len(b) != 0x20 or _s.unpack('>I', b[:4])[0] > 31 or b[4:8] not in (bytes([0, 0, 0, 1]), bytes([0, 0, 0, 5])) or next(z['kind'] for z in load('zones.json')['rows'] if z['id'] == r['place']) != 'room':
                problems.append('lobby_objects / %s: a room setter is class 6 with 32 bytes: slot 0-31, kind 1 (the Vision phone) or 5 (Edit shop), and stands in a room' % r['id'])
        if r['type'] == 9:
            import struct as _s
            b = bytes.fromhex(r['params'])
            if b[0x1A] == 1 and _s.unpack('>f', b[0x10:0x14])[0] <= 1e-5:
                problems.append('lobby_objects / %s: an area that wants the button needs seconds at +0x10 (8211F408): with 0 only the frame of stepping in counts' % r['id'])
        if r['type'] == 56 and len(r['params']) != 80:
            problems.append('lobby_objects / %s: a seat has 40 bytes of settings' % r['id'])
    lifts = load('lifts.json')      # the Colony's floor lift (added 2026-12-21)
    check_columns(lifts, 'lifts')
    if not 0 <= lifts['entry'] <= 255 or any(o['entry'] == lifts['entry'] for o in objects['rows']):
        problems.append('lifts / entry: 0-255 and not a cube in objects.json')
    unis = [r['uni'] for r in lifts['rows']]
    for r in lifts['rows']:
        if r['place'] not in places:
            problems.append('lifts / %s / place: "%s" is not a zones row' % (r['id'], r['place']))
        if r['uni'] in (0, 0x1A, 0x1B, 0xFFFFFFFF) or unis.count(r['uni']) > 1:
            problems.append('lifts / %s / uni: taken' % r['id'])
        for c in ('cube', 'arrive'):
            if not (isinstance(r.get(c), list) and len(r[c]) == 3):
                problems.append('lifts / %s / %s: needs 3 numbers' % (r['id'], c))
        if not r.get('network') or sum(1 for q in lifts['rows'] if q.get('network') == r['network']) < 2:
            problems.append('lifts / %s / network: needs a name shared with another stop' % r['id'])      # added 2026-12-21
    if len({r['place'] for r in lifts['rows']}) != len(lifts['rows']):
        problems.append('lifts: one stop a place')
    exits = load('exits.json')
    check_columns(exits, 'exits')
    for r in exits['rows']:
        for c in ('place', 'to'):
            if r[c] not in places:
                problems.append('exits / %s / %s: "%s" is not a zones row' % (r['id'], c, r[c]))
        for c in ('at', 'arrive'):
            if not (isinstance(r.get(c), list) and len(r[c]) == 3):
                problems.append('exits / %s / %s: needs 3 numbers' % (r['id'], c))
        if r['radius'] <= 0:
            problems.append('exits / %s / radius: must be above 0' % r['id'])
        for o in exits['rows']:
            if o['place'] == r['to'] and r['arrive'][1] >= o['low'] and (r['arrive'][0] - o['at'][0]) ** 2 + (r['arrive'][2] - o['at'][2]) ** 2 < o['radius'] ** 2:
                problems.append('exits / %s / arrive: inside exit %s, the player would bounce straight back' % (r['id'], o['id']))

counters = load('counters.json')
check_columns(counters, 'counters')
missions = load('missions.json')
check_columns(missions, 'missions')
doors = load('doors.json')
check_columns(doors, 'doors')
numbers = {r['counter']: r for r in counters['rows']}
home = lambda n: n if n not in numbers or numbers[n].get('moved_to') is None else numbers[n]['moved_to']      # where a counter's missions list now (added 2026-12-22)
for r in counters['rows']:
    if r.get('moved_to') is not None and (r['moved_to'] not in numbers or numbers[r['moved_to']].get('moved_to') is not None or numbers[r['moved_to']]['city'] != r['city']):
        problems.append('counters / %s / moved_to: a counter of the same city that is not moved itself' % r['id'])
for r in counters['rows']:
    if not (isinstance(r.get('cursor'), list) and len(r['cursor']) == 2):
        problems.append('counters / %s / cursor: needs [x, y]' % r['id'])
    if r['list'] not in ('missions', 'classes', 'guardians', 'type-change'):
        problems.append('counters / %s / list: missions, classes, guardians or type-change' % r['id'])
    if not (isinstance(r['missions'], list) and all(isinstance(x, str) and x for x in r['missions'])) or r['missions'] and r['list'] != 'missions':
        problems.append('counters / %s / missions: a list of mission names, on a counter whose list is missions' % r['id'])
    has = any(home(m['counter']) == home(r['missions_from']) and m['city'] == r['city'] for m in missions['rows'])
    if r['list'] in ('classes', 'type-change'):
        has = has or bool(load('class_picks.json')['rows'])
        if any(m['counter'] == r['missions_from'] and m['city'] == r['city'] for m in missions['rows']):
            problems.append('counters / %s: a class counter lists no missions' % r['id'])
    if r['list'] == 'guardians':
        has = any(g['kind'] == 'section' for g in load('guardians_counter.json')['rows'])
    if r['open'] and not has:
        problems.append('counters / %s: no missions' % r['id'])
    if not r['open'] and has:
        problems.append('counters / %s / open: false, but it has missions' % r['id'])
    talked_to = any(c[1].startswith('list:%s:' % r['id']) for m in load('talk_menus.json')['rows'] for c in m['choices'])
    if not any(d['counter'] == r['counter'] for d in doors['rows']) and not talked_to and r.get('moved_to') is None:
        problems.append('counters / %s: no door leads to it, and no talk menu opens it' % r['id'])
counter_menu = load('counter_menu.json')      # the menus inside a counter's list (added 2026-12-25)
menu_ids = {r['id']: r for r in counter_menu['rows']}
listed_in = {}
for r in counter_menu['rows']:
    for c in counter_menu['columns']:
        if c not in r or empty(r[c]) and not (c == 'in' or c == 'background' or c == 'missions'):
            problems.append('counter_menu / %s / %s: empty' % (r['id'], c))
    if r['counter'] not in numbers:
        problems.append('counter_menu / %s / counter: %s is not a counters row' % (r['id'], r['counter']))
    elif [m for m in r['missions'] if m not in numbers[r['counter']]['missions']]:
        problems.append('counter_menu / %s / missions: not in the missions of counter %d: %s' % (r['id'], r['counter'], [m for m in r['missions'] if m not in numbers[r['counter']]['missions']]))
    up, seen_up = r['in'], {r['id']}
    while up:
        if up not in menu_ids or up in seen_up or menu_ids[up]['counter'] != r['counter']:
            problems.append('counter_menu / %s / in: "%s" is no menu of its counter above it' % (r['id'], up)); break
        seen_up.add(up); up = menu_ids[up]['in']
    if r['background'] is not None and r['background'] not in (0, 1, 2, 3):
        problems.append('counter_menu / %s / background: 0 to 3, or null' % r['id'])
    if any(len(line) > 22 for line in r['text'].split('\n')) or r['text'].count('\n') > 7:
        problems.append('counter_menu / %s / text: at most 8 lines of 22 characters' % r['id'])
    for m in r['missions']:
        if listed_in.setdefault((r['counter'], m), r['id']) != r['id']:
            problems.append('counter_menu / %s / missions: %s stands in %s too' % (r['id'], m, listed_in[(r['counter'], m)]))
if len(menu_ids) != len(counter_menu['rows']):
    problems.append('counter_menu: two menus of one id')
infinity_discs = load('infinity_discs.json')      # Mission Discs and the Code counter (added 2026-12-25)
if infinity_discs['counter'] in [r['counter'] for r in counters['rows']] or any(d['place'] == infinity_discs['door']['place'] and d['entry'] == infinity_discs['door']['entry'] for d in doors['rows']):
    problems.append('infinity_discs: its counter number or its door entry is another counter\'s')
if not any(r['id'] == infinity_discs['menu'] and r['counter'] == infinity_discs['at_counter'] for r in load('counter_menu.json')['rows']):
    problems.append('infinity_discs / menu: no counter_menu row of its counter')
if len(infinity_discs['chance']) != 5 or any(not 0 <= c <= 100 for c in infinity_discs['chance']):
    problems.append('infinity_discs / chance: five percent numbers')
# the weapons Sega left unused (added 2026-12-26)
unused_weapons = load('unused_weapons.json')
_uw = {r['code']: r for r in unused_weapons['rows'] if r['install']}; _uw_boards = {r['board']['code']: r for r in _uw.values() if 'board' in r}
_uw_has = {n: {r['item']: r for r in load(n + '.json')['rows']} for n in ('item_details', 'item_values', 'item_catalog')}; _uw_syn = {r['board']: r for r in load('synthesis.json')['rows']}
_uw_sold = {(r['counter'], r['item']): r for r in load('shop_items.json')['rows']}; _uw_foes = {r['id'] for r in load('enemies.json')['rows']}
if unused_weapons['on'] not in (0, 1): problems.append('unused_weapons / on: 0 or 1')
if len(_uw) + len(_uw_boards) != len(set(_uw) | set(_uw_boards)) or len({r['code'] for r in unused_weapons['rows']}) != len(unused_weapons['rows']): problems.append('unused_weapons: a code twice')
for c, r in _uw.items():
    n = r['numbers']; d = bytes.fromhex(_uw_has['item_details'].get(c, {'detail': '00' * 24})['detail']); w = 'unused_weapons / ' + r['name']
    if [d[i] | d[i + 1] << 8 for i in (4, 6, 8, 10)] != [n['pp'], n['atp'], n['ata'], n['need']] or any(c not in v for v in _uw_has.values()): problems.append(w + ': the other sheets have other numbers: run tools/unused_weapons.py sheets')
    if 'CBAS'.index(r['rank']) != (0 if r['stars'] < 4 else 1 if r['stars'] < 7 else 2 if r['stars'] < 10 else 3) or not 1 <= r['stars'] <= 12: problems.append(w + ': rank and stars do not belong together')
    if r['rank'] == 'S' and (r['shops'] or r.get('board', {}).get('shops')): problems.append(w + ': an S weapon is not sold in a shop')
    for code, price, shops in [(c, r['price'], r['shops'])] + ([(r['board']['code'], r['board']['price'], r['board']['shops'])] if 'board' in r else []):
        if any((s, code) not in _uw_sold or _uw_sold[s, code]['price'] != price for s in shops): problems.append(w + ': its shops: run tools/unused_weapons.py sheets')
    if 'board' in r and (r['board']['code'] not in _uw_syn or _uw_syn[r['board']['code']]['product'] != c or [(m['item'], m['count']) for m in _uw_syn[r['board']['code']]['materials'][1:]] != [tuple(m) for m in r['board']['materials']]): problems.append(w + ': its recipe: run tools/unused_weapons.py sheets')
for r in unused_weapons['drops']:
    if r['from'] not in _uw_foes or not 0 < r['percent'] <= 100 or not 1 <= r['level'] <= 200 or r['item'][:2] in ('01', '0d') and r['item'] not in {x['code'] for x in unused_weapons['rows']} | {x['board']['code'] for x in unused_weapons['rows'] if 'board' in x}: problems.append('unused_weapons / drops: %s from %s' % (r['name'], r['from']))
for r in infinity_discs['rows']:
    if r['mission'] is not None and r['mission'] not in [m for c in counters['rows'] if c['counter'] == infinity_discs['at_counter'] for m in c['missions']]:
        problems.append('infinity_discs / boss %d: %s is not on its counter' % (r['boss'], r['mission']))
infinity_ranks = load('infinity_ranks.json')      # Clad 6's (Infinity) missions as the PSP rates them (added 2026-12-25)
if {r['mission'] for r in infinity_ranks['rows']} != {m for r in counters['rows'] for m in r['missions'] if m.endswith('(Infinity)')}:
    problems.append('infinity_ranks: its missions are not the (Infinity) missions of the counters')
for r in infinity_ranks['rows']:
    if len(r['bands']) != 4 or sorted(r['bands']) != r['bands'] or any(len(r[c]) != 5 or any(len(x) != 4 for x in r[c]) for c in ('points', 'meseta')) or any(len(l['of']) != 5 or l['kind'] not in ('time', 'defeated', 'incapacitated') for l in r['lines']):
        problems.append('infinity_ranks / %s: 4 bands going up, 5 ranks of 4 points and Meseta, lines of time, defeated or incapacitated' % r['id'])
    if sum(l['most'] for l in r['lines']) <= r['bands'][2]:
        problems.append('infinity_ranks / %s: its lines never reach an S' % r['id'])
for d in doors['rows']:
    if d['only'] not in ('always', 'new-character'):
        problems.append('doors / %s / only: always or new-character' % d['id'])
guardians = load('guardians_counter.json')
check_columns(guardians, 'guardians_counter')
mission_quests = {m['quest'] for m in missions['rows']}
seen_quests = set()
for g in guardians['rows']:
    if g['kind'] not in ('section', 'lesson'):
        problems.append('guardians_counter / %s / kind: section or lesson' % g['id'])
    if g['quest'] in seen_quests or g['quest'] in mission_quests:
        problems.append('guardians_counter / %s / quest: %s is taken' % (g['id'], g['quest']))
    seen_quests.add(g['quest'])
    if any(len(line) > 22 for line in g['text'].split('\n')) or g['text'].count('\n') > 7:
        problems.append('guardians_counter / %s / text: at most 8 lines of 22 characters' % g['id'])
    if g['kind'] == 'lesson' and not g['chat']:
        problems.append('guardians_counter / %s / chat: a lesson says something when picked' % g['id'])
if not any(g['id'] == 'basics' and g['kind'] == 'section' for g in guardians['rows']):
    problems.append('guardians_counter: no basics section for the lessons')


def bubble_ok(text, where):
    # a speech bubble (mes.fukidasi_npc, pushed 0.6 x 0.3 of the screen): at most 3 lines of 34 characters
    if text.count('\n') > 2 or any(len(line) > 34 for line in text.split('\n')):
        problems.append('%s: at most 3 lines of 34 characters for a speech bubble' % where)


for g in guardians['rows']:
    if not isinstance(g.get('talk'), list) or not g['talk']:
        problems.append('guardians_counter / %s / talk: a list of speech bubbles' % g['id'])
        continue
    for i, page in enumerate(g['talk']):
        bubble_ok(page, 'guardians_counter / %s / talk %d' % (g['id'], i + 1))
talk_npcs = load('talk_npcs.json')
check_columns(talk_npcs, 'talk_npcs')
talk_menus = load('talk_menus.json')
check_columns(talk_menus, 'talk_menus')
lobby_places = {r['id'] for r in load('zones.json')['rows'] if r['kind'] == 'lobby'}
menu_ids = {m['id'] for m in talk_menus['rows']}
npc_ids = {n['id'] for n in talk_npcs['rows']}
sections = {g['id']: g for g in guardians['rows'] if g['kind'] == 'section'}
lessons = {g['id'] for g in guardians['rows'] if g['kind'] == 'lesson'}
talks = set()
for n in talk_npcs['rows']:
    if n['place'] not in lobby_places:
        problems.append('talk_npcs / %s / place: %s is not a lobby (zones.json)' % (n['id'], n['place']))
    if not 0 <= n['talk'] <= 999 or (n['place'], n['talk']) in talks:
        problems.append('talk_npcs / %s / talk: 0-999 and one NPC per number in a place' % n['id'])
    talks.add((n['place'], n['talk']))
    if n['menu'] not in menu_ids:
        problems.append('talk_npcs / %s / menu: no talk_menus row %s' % (n['id'], n['menu']))
    if not (isinstance(n['pos'], list) and len(n['pos']) == 3):
        problems.append('talk_npcs / %s / pos: needs [x, y, z]' % n['id'])
    bubble_ok(n['greeting'], 'talk_npcs / %s / greeting' % n['id'])
    if not isinstance(n.get('counter_lines'), list):
        problems.append('talk_npcs / %s / counter_lines: a list of [door, [bubbles]]' % n['id'])
        n['counter_lines'] = []
    for pair in n['counter_lines']:
        door = next((d for d in doors['rows'] if isinstance(pair, list) and len(pair) == 2 and d['id'] == pair[0]), None)
        if isinstance(pair, list) and len(pair) == 2 and pair[0] == 'type-window':      # what it says before the game's type change window opens
            for i, page in enumerate(pair[1]):
                bubble_ok(page, 'talk_npcs / %s / counter_lines type-window %d' % (n['id'], i + 1))
            continue
        if not door or door['place'] != n['place'] or not any(c['counter'] == door['counter'] for c in counters['rows']):
            problems.append('talk_npcs / %s / counter_lines: %s is not a counter door in %s' % (n['id'], pair[0] if isinstance(pair, list) and pair else pair, n['place']))
            continue
        for i, page in enumerate(pair[1]):
            bubble_ok(page, 'talk_npcs / %s / counter_lines %s %d' % (n['id'], pair[0], i + 1))
for r in load('lobby_objects.json')['rows']:      # the game keeps one person a talk number in a place, the last one made (added 2026-12-23)
    if r.get('talk') is not None and r.get('lines') and (r['place'], r['talk']) in talks:
        problems.append('lobby_objects / %s / talk: %s is taken by another person in %s, who could not be talked to' % (r['id'], r['talk'], r['place']))
    if r.get('talk') is not None and r.get('lines'):
        talks.add((r['place'], r['talk']))
for m in talk_menus['rows']:
    if m['npc'] not in npc_ids:
        problems.append('talk_menus / %s / npc: no talk_npcs row %s' % (m['id'], m['npc']))
    if not 1 <= len(m['choices']) <= 8:
        problems.append('talk_menus / %s / choices: 1 to 8' % m['id'])
    for label, does in m['choices'] + [['(B)', m['back']]]:
        where = 'talk_menus / %s / %s' % (m['id'], label)
        kind, _, rest = does.partition(':')
        if len(label) > 30:
            problems.append(where + ': a choice of at most 30 characters')
        if does == 'leave':
            continue
        if kind == 'menu' and rest in menu_ids:
            continue
        if kind == 'lesson' and rest in lessons:
            continue
        if kind == 'list':
            counter, _, section = rest.partition(':')
            row = next((c for c in counters['rows'] if c['id'] == counter), None)
            if row and row['list'] == 'guardians' and section in sections and section != 'basics':
                door = next((d for d in doors['rows'] if d['id'] == sections[section]['door']), None)
                npc = next((n for n in talk_npcs['rows'] if n['id'] == m['npc']), None)
                if not door or door['counter'] != row['counter'] or (npc and door['place'] != npc['place']):
                    problems.append(where + ': section %s needs its hidden counter door (guardians_counter door) for counter %s in %s' % (section, counter, npc and npc['place']))
                elif sum(1 for d in doors['rows'] if d['place'] == door['place'] and d['counter'] == door['counter'] and d['entry'] == door['entry']) > 1:
                    problems.append(where + ': door %s shares its entry with another door to the same counter' % door['id'])
                continue
        if does == 'type-window':
            continue
        if kind == 'counter':
            npc = next((n for n in talk_npcs['rows'] if n['id'] == m['npc']), None)
            door = next((d for d in doors['rows'] if d['id'] == rest), None)
            if door and npc and door['place'] == npc['place'] and any(c['counter'] == door['counter'] for c in counters['rows']):
                if sum(1 for d in doors['rows'] if d['place'] == door['place'] and d['counter'] == door['counter'] and d['entry'] == door['entry']) > 1:
                    problems.append(where + ': door %s shares its entry with another door to the same counter' % door['id'])
                continue
            problems.append(where + ': counter:%s needs a counter door in %s (doors.json)' % (rest, npc and npc['place']))
            continue
        problems.append(where + ': "%s" is not menu:<talk_menus id>, list:<guardians counter>:<section>, counter:<door>, type-window, lesson:<lesson id> or leave' % does)
picks = load('class_picks.json')
check_columns(picks, 'class_picks')
mo = load('map_objects.json')
check_columns(mo, 'map_objects')
spans = sorted((r['first_row'], r['last_row'], r['id']) for r in mo['rows'])
for r in mo['rows']:
    if r['first_row'] > r['last_row']:
        problems.append('map_objects / %s: first_row above last_row' % r['id'])
    if r['model_base'] != -1 and not r['first_row'] - 100 < r['model_base'] <= r['last_row']:
        problems.append('map_objects / %s / model_base: the row of model 0 (the game adds the first setting to it: 0x5FB checkpoint, 0x605 healing pad), near first_row, or -1' % r['id'])
for (a1, b1, i1), (a2, b2, i2) in zip(spans, spans[1:]):
    if a2 <= b1:
        problems.append('map_objects: %s and %s overlap' % (i1, i2))
for r in mo['rows']:
    if r['tool'] not in ('none', 'box', 'door', 'fence', 'object'):
        problems.append('map_objects / %s / tool: box, door, fence, object or none' % r['id'])
    if r['tool'] == 'object' and (r['model_base'] < 0 or r['obj_type'] not in (4, 49, 50, 62) or r['param_size'] <= 0):
        problems.append('map_objects / %s: the Map object tool places only kinds with a model_base, a settings size and a body the server writes (types 4, 49, 50, 62)' % r['id'])
for need in ('box', 'door', 'terminal', 'fence', 'wall'):
    if not any(r['id'] == need and r['model_base'] != -1 for r in mo['rows']):
        problems.append('map_objects: the Level Editor needs a placeable %s row' % need)
# the game's type change window (type_window.json): one price for every type, its patch fits and lands where the beta's code is as expected
if len({r.get('change_price') for r in picks['rows']}) > 1:
    problems.append('class_picks / change_price: the type change window shows one price for every type; make them all the same')
tw = load('type_window.json')
check_columns(tw, 'type_window')
twv = {r['id']: r['value'] for r in tw['rows']}
for k in ('server-fills', 'server-holds', 'starter-palette'):
    if {r['id']: r['value'] for r in load('palette_watch.json')['rows']}.get(k) not in (0, 1):
        problems.append('palette_watch / ' + k + ': 0 (only players put things on) or 1')
if twv.get('any_place') not in (0, 1):
    problems.append('type_window / any_place: 1 (every place the game opens the window) or 0 (only with a type-window talk)')
for key in ('syscall', 'syscall_table', 'opener', 'window_address', 'state_at', 'asker', 'pad_off', 'pad_on', 'close_hook', 'close_hook_word', 'code_address', 'flag_address', 'rows'):
    if key not in twv or twv[key] in ('', None):
        problems.append('type_window / %s: missing' % key)
if not any(r['job'] < twv.get('rows', 0) for r in picks['rows']) or any(r['job'] >= twv.get('rows', 0) for r in picks['rows']):
    problems.append('type_window / rows: every class_picks job must fit the %s rows of the window' % twv.get('rows'))
try:
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import type_patch
    type_patch.rows(tw)
except SystemExit as e:
    problems.append(str(e))
except Exception as e:
    problems.append('type_window: the patch does not build (%s)' % e)
# mag take-outs and shop buys stay off the palette (bag_palette.json): the patch builds, and the beta has what it replaces
bp = load('bag_palette.json')
check_columns(bp, 'bag_palette')
bpv = {r['id']: r['value'] for r in bp['rows']}
for key in ('code_address', 'bag_add', 'shop_call', 'pickup_call', 'mark_offset', 'slot_offset', 'no_palette_slot'):
    if key not in bpv or bpv[key] in ('', None):
        problems.append('bag_palette / %s: missing' % key)
if not 1 <= bpv.get('no_palette_slot', 0) <= 0x3B:
    problems.append('bag_palette / no_palette_slot: 1 to 0x3B (82236D90 drops a 0106 with Slot above 0x3B; 0 is every other item)')
try:
    import bag_patch
    bag_patch.rows(bp)
except SystemExit as e:
    problems.append(str(e))
except Exception as e:
    problems.append('bag_palette: the patch does not build (%s)' % e)
# the coin counter (coin_box.json, added 2026-12-24)
cb = load('coin_box.json')
check_columns(cb, 'coin_box')
try:
    import coin_patch
    coin_patch.rows(cb)
except SystemExit as e:
    problems.append(str(e))
except Exception as e:
    problems.append('coin_box: the patch does not build (%s)' % e)
# the slot machine's close-up (slot_view.json, added 2026-12-24)
sv = load('slot_view.json')
check_columns(sv, 'slot_view')
try:
    import slot_patch
    slot_patch.rows(sv, cb)
    sv_first = next(r['value'] for r in sv['rows'] if r['id'] == 'first_row')
    sv_here = {r['id']: int(r['params'][:4], 16) + 3000 for r in load('lobby_objects.json')['rows'] if r['id'].startswith('casino-slot-')}
    if sv_here != {'casino-slot-' + n: sv_first + i for i, n in enumerate(slot_patch.PARTS)}:
        problems.append('slot_view: lobby_objects.json has not one casino-slot-* row for each part, in the order of slot_patch.PARTS')
except SystemExit as e:
    problems.append(str(e))
except Exception as e:
    problems.append('slot_view: the patch does not build (%s)' % e)
# one list of who owns which free place of the game, for every part of the patch (added 2026-12-24)
try:
    import gen, patch_memory
    problems += patch_memory.problems(gen.patch_rows(), load('own_types_patch.json')['rows'], load('jukebox.json')) + patch_memory.settings(load)
except SystemExit as e:
    problems.append(str(e))
if {r['id']: r['value'] for r in cb['rows']}.get('kind') in (None, 0, 1, 2, 3, 4):
    problems.append("coin_box / kind: a byte no script's own numbers use")
pe = os.path.join(os.path.expanduser('~'), 'psu-work', 'xex', 'psu_demo.pe')
if os.path.exists(pe):
    import struct
    img = open(pe, 'rb').read()
    word = lambda a: struct.unpack('>I', img[a - 0x82000000:a - 0x82000000 + 4])[0]
    try:
        slot = int(twv['syscall_table'], 16) + (twv['syscall'] - 100) * 12
        if word(slot) != 0x821F29F8:
            problems.append('type_window / syscall: call %d is not the unused one (its slot holds %08X, not the bare blr 821F29F8)' % (twv['syscall'], word(slot)))
        if word(int(twv['close_hook'], 16)) != int(twv['close_hook_word'], 16):
            problems.append('type_window / close_hook_word: the game has %08X there' % word(int(twv['close_hook'], 16)))
        code = int(twv['code_address'], 16)
        if any(word(a) for a in range(code, code + 0x100, 4)) or word(int(twv['flag_address'], 16)):
            problems.append('type_window / code_address, flag_address: not free in the game')
    except (KeyError, ValueError, TypeError) as e:
        problems.append('type_window: bad value (%s)' % e)
    try:
        for k, want in bag_patch.original_words(bpv).items():
            if word(int(bpv[k], 16)) != want:
                problems.append('bag_palette / %s: the game has %08X there, not %08X' % (k, word(int(bpv[k], 16)), want))
        if bpv['fixed_on'] and (not 1 <= bpv['fixed_row'] <= 6 or int(bpv['fixed_item'], 16) >> 24 not in (3, 0x0C, 0x11)):
            problems.append('bag_palette / fixed_item, fixed_row: the item palette has rows 1-6 and takes item kinds 03, 0C and 11 only')
        code = int(bpv['code_address'], 16)
        if any(word(a) for a in range(code, code + bag_patch.SIZE, 4)):
            problems.append('bag_palette / code_address: not free in the game')
        if code < int(twv['code_address'], 16) + 0x100 and code + bag_patch.SIZE > int(twv['code_address'], 16):
            problems.append('bag_palette / code_address: overlaps the type change window code')
    except (KeyError, ValueError, TypeError, NameError) as e:
        problems.append('bag_palette: bad value (%s)' % e)
mav = {r['id']: r['value'] for r in load('mag_auto.json')['rows']}
check_columns(load('mag_auto.json'), 'mag_auto')
try:
    import mag_patch
    mag_patch.rows(load('mag_auto.json'))
except SystemExit as e:
    problems.append(str(e))
except Exception as e:
    problems.append('mag_auto: the patch does not build (%s)' % e)
if os.path.exists(pe):
    try:
        for k, want in mag_patch.original_words(mav).items():
            if word(int(mav[k], 16)) != want:
                problems.append('mag_auto / %s: the game has %08X there, not %08X' % (k, word(int(mav[k], 16)), want))
        spans = [(int(mav['code_address'], 16), mag_patch.SIZE), (int(mav['constants_address'], 16), 16), (int(mav['vtable_address'], 16), 4 * mag_patch.VT_SLOTS),
                 (int(mav['table_address'], 16), 4 + mag_patch.ENTRY * mag_patch.MAX_MAGS), (int(mav['icon_table_address'], 16), 28 * 4)]
        for at, n in spans:
            if any(word(a) for a in range(at, at + n, 4)):
                problems.append('mag_auto: %08X is not free in the game' % at)
        for name, at, n in (('jukebox', int(load('jukebox.json')['code_address'], 16), int(load('jukebox.json')['size'], 16)),
                            ('bag_palette', int(bpv['code_address'], 16), bag_patch.SIZE), ('type_window', int(twv['code_address'], 16), 0xF00)):
            for m_at, m_n in spans:
                if m_at < at + n and at < m_at + m_n:
                    problems.append('mag_auto: %08X overlaps the %s code' % (m_at, name))
        if int(mav['globals_address'], 16) in (0x82974C00, 0x82974C10):
            problems.append('mag_auto / globals_address: used by another patch')
    except (KeyError, ValueError, TypeError, NameError) as e:
        problems.append('mag_auto: bad value (%s)' % e)
class_jobs ={r['job'] for r in load('class_stats.json')['rows']}
cap_jobs = {r['job'] for r in load('art_caps.json')['rows']}
rank_jobs = {r['job'] for r in load('weapon_ranks.json')['rows']}
if any(r['first_pick'] for r in picks['rows']) and not any(r['list'] == 'classes' and r['open'] for r in counters['rows']):
    problems.append('class_picks: no open counter lists them (counters list classes)')
pick_quests = set()
for r in picks['rows']:
    if not isinstance(r.get('change_price'), int) or not 0 <= r['change_price'] <= 99999999:
        problems.append('class_picks / %s / change_price: meseta, 0-99999999' % r['id'])
    for name, jobs in (('class_stats', class_jobs), ('art_caps', cap_jobs), ('weapon_ranks', rank_jobs)):
        if r['job'] not in jobs:
            problems.append('class_picks / %s / job: %s has no %s row' % (r['id'], r['job'], name))
    if r['quest'] in pick_quests or any(m['quest'] == r['quest'] for m in missions['rows']):
        problems.append('class_picks / %s / quest: %s used twice' % (r['id'], r['quest']))
    pick_quests.add(r['quest'])
    for k in ('name', 'text', 'starts_with'):
        if not r[k]:
            problems.append('class_picks / %s / %s: empty' % (r['id'], k))
    if not isinstance(r.get('first_pick'), bool):
        problems.append('class_picks / %s / first_pick: true or false' % r['id'])
    elif r['first_pick'] and not r['items']:
        problems.append('class_picks / %s / items: a first pick starts with something' % r['id'])
    elif not r['first_pick'] and (r['items'] or r['arts']):
        problems.append('class_picks / %s: only first picks get items or arts (changing type keeps your gear)' % r['id'])
    if r['text'].count('\n') > 7 or any(len(line) > 22 for line in r['text'].split('\n')):
        problems.append('class_picks / %s / text: at most 8 lines of 22 characters (the counter window)' % r['id'])
    for i in r['items']:
        if not (isinstance(i.get('count'), int) and 1 <= i['count'] <= 99 and i.get('name') and len(i.get('item', '')) == 8):
            problems.append('class_picks / %s / items: {item 8 hex, name, count 1-99}' % r['id'])
    for a in r['arts']:
        if not any(x['code'] == a for x in load('photon_arts.json')['rows']):
            problems.append('class_picks / %s / arts: %s is not in photon_arts' % (r['id'], a))
    pick_jobs = {x['job'] for x in picks['rows']}      # needs (added 2026-12-22): other types' levels, each one both level_rules sets reach
    if not isinstance(r.get('needs'), list):
        problems.append('class_picks / %s / needs: a list of {job, level} ([] = none)' % r['id'])
    elif r['needs'] and r['first_pick']:
        problems.append('class_picks / %s / needs: a first pick has no type levels yet to need' % r['id'])
    else:
        for n in r['needs']:
            if not (isinstance(n.get('job'), int) and isinstance(n.get('level'), int)) or n['job'] == r['job'] or n['job'] not in pick_jobs:
                problems.append('class_picks / %s / needs: %s must name another class_picks job and a level' % (r['id'], n))
            elif not 2 <= n['level'] <= max((x['class_level'] for x in load('class_levels.json')['rows'] if x['job'] == n['job'] and x['in_beta']), default=0):
                problems.append('class_picks / %s / needs: job %d level %d: 2 up to the class levels both level_rules sets have' % (r['id'], n['job'], n['level']))
seen_quests = set()
for r in missions['rows']:
    if r['counter'] not in numbers or numbers[r['counter']]['city'] != r['city']:
        problems.append('missions / %s / counter: no counter %s in %s' % (r['id'], r['counter'], r['city']))
    if r['quest'] in seen_quests:
        problems.append('missions / %s / quest: %s used twice' % (r['id'], r['quest']))
    seen_quests.add(r['quest'])
    if r['party_min'] < 1 or r['party_max'] > 6 or r['party_min'] > r['party_max']:
        problems.append('missions / %s / party: %s-%s' % (r['id'], r['party_min'], r['party_max']))
for c, rows in {c: sorted((m for m in missions['rows'] if m['counter'] == c), key=lambda m: m['order']) for c in numbers}.items():
    if len({m['order'] for m in rows}) != len(rows):
        problems.append('missions / counter %s: two rows share an order' % c)
for r in doors['rows']:
    if r['place'] not in places:
        problems.append('doors / %s / place: "%s" is not a zones row' % (r['id'], r['place']))
    if r['counter'] not in numbers:
        problems.append('doors / %s / counter: no counter %s' % (r['id'], r['counter']))
    for c, n in (('pos', 3), ('rot', 3), ('box', 4), ('move', 3), ('camera_box', 4), ('camera_move', 3), ('back', 3)):
        if not (isinstance(r.get(c), list) and len(r[c]) == n):
            problems.append('doors / %s / %s: needs %d numbers' % (r['id'], c, n))

enemies = load('enemies.json')
elements = load('elements.json')
check_columns(elements, 'elements')
if sorted(r['number'] for r in elements['rows']) != list(range(1, 7)):
    problems.append('elements: one row for each item element number 1 to 6')
for r in elements['rows']:
    if r['pair'] not in (1, 2, 4) or r['side'] not in (0, 8) or r['byte'] != r['pair'] | r['side']:
        problems.append('elements / %s: pair 1, 2 or 4, side 0 or 8, byte = pair | side' % r['id'])
for r in enemies['rows']:
    if r.get('element', '') not in [e['id'] for e in elements['rows']] + ['', 'none']:
        problems.append('enemies / %s / element: "%s" is not an elements row (or "none")' % (r['id'], r.get('element')))
    if not 0 <= r.get('element_percent', -1) <= 100:
        problems.append('enemies / %s / element_percent: 0 to 100' % r['id'])
check_columns(enemies, 'enemies')
enemy_ids = {r['id']: r for r in enemies['rows']}
enemy_levels = load('enemy_levels.json')
check_columns(enemy_levels, 'enemy_levels')
have_levels = {r['level'] for r in enemy_levels['rows']}
# an enemy entry's element and level (added 2026-12-23): the switches, the forms each enemy row has, and any row of spawns.json that uses them
spawn_fields, enemy_forms = load('spawn_fields.json'), load('enemy_forms.json')
check_columns(spawn_fields, 'spawn_fields')
check_columns(enemy_forms, 'enemy_forms')
if [r['id'] for r in spawn_fields['rows']] != ['elements', 'level_offsets', 'own_element', 'sega_waves'] or any(r['on'] not in (0, 1) for r in spawn_fields['rows']):
    problems.append('spawn_fields: it holds the rows elements, level_offsets, own_element and sega_waves, each on 0 or 1')
element_names = {e['id'] for e in load('elements.json')['rows']}
for r in enemy_forms['rows']:
    if set(r['skins']) - element_names - {'none'} or r['element'] not in element_names | {'none'} or not 1 <= r['from'] <= r['to'] <= 200:
        problems.append('enemy_forms / %s: a skin, element or level that is not one' % r['id'])
enemy_parts = load('enemy_parts.json')
check_columns(enemy_parts, 'enemy_parts')
if len({r['kind'] for r in enemy_parts['rows']}) != len(enemy_parts['rows']):
    problems.append('enemy_parts: a kind twice')
for r in enemy_parts['rows']:
    if set(r['parts']) - {1, 2, 3, 4} or r['kind'] not in {f['kind'] for f in enemy_forms['rows']}:
        problems.append('enemy_parts / %s: parts are 1 to 4 (0 makes the entry a leader), its kind one of enemy_forms' % r['id'])
# the casino (sheets/casino.json, added 2026-12-23)
casino = load('casino.json')
check_columns(casino, 'casino')
cas = lambda k: [r for r in casino['rows'] if r['kind'] == k]
if casino.get('foods_on') not in (0, 1):
    problems.append('casino: foods_on 0 or 1')
_eaten = {r['item'] for r in load('consumables.json')['rows']}      # added 2026-12-26: a used item that is handed out does something
for r in cas('prize'):
    if r['item'][:2] == '03' and r['item'] not in _eaten:
        problems.append('casino / %s: consumables has no row for it' % r['id'])
if [r['number'] for r in cas('symbol')] != list(range(8)):
    problems.append('casino: 8 slot symbols, numbered 0 to 7 (the script packs each in 3 bits)')
if [len(r['stops']) for r in cas('reel')] != [21, 21, 21] or any(x not in range(8) for r in cas('reel') for x in r['stops']):
    problems.append('casino: 3 reels of 21 stops, each a symbol 0 to 7')
for odds in ('chance', 'chance_fever'):
    if 3 * sum(r[odds] for r in cas('symbol')) >= 100000:
        problems.append('casino / symbols / %s: three coins would win more often than always' % odds)
if [r['number'] for r in cas('square')] != list(range(42)) or any(not r['spots'] or set(r['wins']) - set(range(37)) for r in cas('square')):
    problems.append('casino: 42 roulette squares numbered 0 to 41, each with a spot and the numbers it wins on')
if [r['number'] for r in cas('prize')] != list(range(len(cas('prize')))) or any(len(r['label']) > 30 or r['price'] < 1 for r in cas('prize')):
    problems.append('casino: prizes numbered from 0, a price of 1 or more, a label of at most 30 characters')
if len({r['group'] for r in cas('prize')}) > 6:
    problems.append('casino: at most 6 kinds of prize (the window takes 8 choices)')
objects_by_id = {r['id']: r for r in load('lobby_objects.json')['rows']}
for r in cas('person'):
    if not objects_by_id.get(r['object'], {}).get('lines'):
        problems.append('casino / %s: no person who talks in lobby_objects.json' % r['id'])
for r in cas('machine'):
    o = objects_by_id.get('casino-machine-%d' % r['number'])
    if r['area'] and (not o or int(o['params'][0x30:0x34], 16) != r['area'] or o['type'] != 9):
        problems.append('casino / %s: no area %d in lobby_objects.json' % (r['id'], r['area']))
for r in enemies['rows']:
    forms = [f for f in enemy_forms['rows'] if f['row'] == r['row']]
    if not forms or r['kind'] not in {f['kind'] for f in forms}:
        problems.append('enemies / %s: enemy_forms has no form of row %s with kind %s (python -I tools/enemy_forms.py)' % (r['id'], r['row'], r['kind']))
for r in load('spawns.json')['rows']:
    for w in r['waves']:
        for e in w['enemies']:
            if e.get('element') and e['element'] not in element_names or not -200 <= e.get('level', 0) <= 200:
                problems.append('spawns / %s: %s has an element or level that is not one' % (r['id'], e['enemy']))
for r in load('missions.json')['rows']:
    if r['enemy_level'] not in have_levels:
        problems.append('missions / %s / enemy_level: no enemy_levels row for level %s' % (r['id'], r['enemy_level']))
levels = load('levels.json')
check_columns(levels, 'levels')
# added 2026-12-22: level_rules picks AOTI's rows (up to aoti_level_cap) or the in_beta ones with their beta numbers; both sets must hold
level_rules = levels.get('level_rules', 'beta')
if level_rules not in ('aoti', 'beta'):
    problems.append('levels / level_rules: aoti or beta, not %r' % level_rules)
cap = levels.get('aoti_level_cap', 200)
if not isinstance(cap, int) or not 2 <= cap <= level_patch.LIMIT:      # past 200 the program needs tools/level_patch.py's rows (added 2026-12-26)
    problems.append('levels / aoti_level_cap: 2 to %d (past 200 with tools/level_patch.py: the program itself clamps levels to 200: 823D55D0, 823DC818, 8231A598)' % level_patch.LIMIT)


def _level_sets(rows, key):
    """(name, rows) of both sets: AOTI's and the beta's (in_beta rows with their beta numbers), each in order."""
    return (('aoti', sorted(rows, key=lambda r: r[key])),
            ('beta', sorted((dict(r, **r.get('beta', {})) for r in rows if r.get('in_beta')), key=lambda r: r[key])))


for key in {r['race'] * 2 + r['sex'] for r in levels['rows']}:
    for which, rows in _level_sets([r for r in levels['rows'] if r['race'] * 2 + r['sex'] == key], 'level'):
        if [r['level'] for r in rows] != list(range(1, len(rows) + 1)) or any(a['exp'] >= b['exp'] for a, b in zip(rows, rows[1:])):
            problems.append('levels (%s): race and sex %d must run from level 1 with XP rising' % (which, key))
        if any(len(r['stats']) != 8 for r in rows):
            problems.append('levels (%s): 8 stats a row' % which)
        if any(r['exp'] > (level_patch.EXP_TOP if r['level'] > level_patch.OLD else 99999999) for r in rows):
            problems.append('levels (%s): race and sex %d: XP at most 99999999 (823DC800 takes no more), past level 200 at most %d (tools/level_patch.py)' % (which, key, level_patch.EXP_TOP))
    if len([r for r in levels['rows'] if r['race'] * 2 + r['sex'] == key and r['in_beta']]) != 100:
        problems.append('levels: race and sex %d: the beta has 100 levels (in_beta)' % key)
if level_rules == 'aoti' and not any(r['id'].startswith('levels-aoti-') for r in gp['rows']):
    problems.append('levels / level_rules aoti: game_patch.json has no levels-aoti-* rows (class levels past 10 need them)')
try:      # the client's PlyLevelParamData.ynr in ga_PlyCommon.nbl and ga_tbl.nbl (only where the game folder is)
    import aoti_levels
    if os.path.isdir(aoti_levels.P.DATA):
        problems += ['levels / %s: %s' % (level_rules, m) for m in aoti_levels.problems()]
except SystemExit as e:
    problems.append('levels: tools/aoti_levels.py: %s' % e)
consumables = load('consumables.json')
check_columns(consumables, 'consumables')
for r in consumables['rows']:
    if r['percent'] and abs(r['heal']) > 100 or r['revive'] and r['heal'] < 1 or not (r['heal'] or r['cures'] or r['level']):
        problems.append('consumables / %s: a percent of at most 100, a reviving item gives health, every item does something' % r['id'])
    if not 0 <= r['level'] <= 5 or bool(r['level']) != (r['ailment'] != '0'):
        problems.append('consumables / %s / level: 1-5 with an ailment, 0 without' % r['id'])
if {r['item'] for r in consumables['rows'] if r['cures']} != set(load('ailments.json')['cures']['items']):
    problems.append('ailments / cures / items: not the items consumables says cure')
grinds = load('grind_rates.json')
if load('grind_rates.json').get('bag_refresh_after_grind') not in (0, 1) or not load('grind_rates.json').get('bag_refresh_after_grind_about'):
    problems.append('grind_rates / bag_refresh_after_grind: 0 or 1, with bag_refresh_after_grind_about')
if load('grind_rates.json').get('art_level_reload') not in (0, 1) or not load('grind_rates.json').get('art_level_reload_about'):
    problems.append('grind_rates / art_level_reload: 0 or 1, with art_level_reload_about')
if load('grind_rates.json').get('learn_refresh_after') not in (0, 1) or not load('grind_rates.json').get('learn_refresh_after_about'):
    problems.append('grind_rates / learn_refresh_after: 0 or 1, with learn_refresh_after_about')
if load('grind_rates.json').get('shop_refresh_after') not in (0, 1) or not load('grind_rates.json').get('shop_refresh_after_about'):
    problems.append('grind_rates / shop_refresh_after: 0 or 1, with shop_refresh_after_about')
for _k in ('bag_refresh_seconds', 'shop_refresh_seconds'):
    if not isinstance(grinds.get(_k), (int, float)) or not 0.5 <= grinds[_k] <= 10:
        problems.append('grind_rates / %s: 0.5 to 10 seconds' % _k)
check_columns(grinds, 'grind_rates')
if not isinstance(grinds.get('chance_wait_seconds'), (int, float)) or not 0 <= grinds['chance_wait_seconds'] <= 20:
    problems.append('grind_rates / chance_wait_seconds: 0 to 20 seconds')
if not isinstance(grinds.get('critical_percent'), (int, float)) or not 0 <= grinds['critical_percent'] <= 100:
    problems.append('grind_rates / critical_percent: 0 to 100')
if not isinstance(grinds.get('critical_limit'), int) or not 10 <= grinds['critical_limit'] <= 15:
    problems.append('grind_rates / critical_limit: 10 to 15 (the grind level is 4 bits)')
if not isinstance(grinds.get('critical_element_percent'), int) or not 0 <= grinds['critical_element_percent'] <= 100:
    problems.append('grind_rates / critical_element_percent: 0 to 100')
if not isinstance(grinds.get('critical_atp_times'), int) or not 1 <= grinds['critical_atp_times'] <= 10:
    problems.append('grind_rates / critical_atp_times: 1 to 10')
grinder_strengths = sorted({int(r['tail'][16:18], 16) for r in load('item_details.json')['rows'] if str(r.get('code', r.get('item'))).lower().startswith('0f')})
if sorted(r['strength'] for r in grinds['rows']) != grinder_strengths:
    problems.append('grind_rates: one row for each grinder strength the game has %s (item_details tail byte 8)' % grinder_strengths)
for r in grinds['rows']:
    for col in ('first_percent', 'high_percent', 'low_percent'):
        if not 0 <= r[col] <= 100:
            problems.append('grind_rates / %s / %s: 0 to 100' % (r['id'], col))
    if not 0 <= r['high_below'] <= r['none_from'] <= 10:
        problems.append('grind_rates / %s / high_below, none_from: 0 <= high_below <= none_from <= 10' % r['id'])
stacks = load('stack_limits.json')
check_columns(stacks, 'stack_limits')
for r in stacks['rows']:
    if not isinstance(r['new_stack'], bool):
        problems.append('stack_limits / %s / new_stack: true or false' % r['id'])
    if not re.fullmatch(r'([0-9a-f]{2}){1,4}', str(r['item'])) or not 1 <= r['max'] <= 99:
        problems.append('stack_limits / %s: item is 1 to 4 bytes of hex, max 1 to 99' % r['id'])
if len({r['item'] for r in stacks['rows']}) != len(stacks['rows']):
    problems.append('stack_limits: an item has two rows')
rules = load('damage_rules.json')
check_columns(rules, 'damage_rules')
for need in ('damage_scale', 'evade_factor', 'crit_percent', 'crit_per_luck', 'crit_multiplier', 'enemy_hp_percent', 'enemy_atp_percent', 'art_exp_per_hit', 'sega_enemy_hits', 'ailments_from_enemies', 'ailments_from_players', 'reactions_from_players', 'used_items'):
    if need not in {r['id'] for r in rules['rows']}:
        problems.append('damage_rules: no row for ' + need)
# the ailments (ailments.json, added 2026-12-26)
al = load('ailments.json')
check_columns(al, 'ailments')
if len(al['rows']) != 22 or any(len(r['levels']) != 5 for r in al['rows']):
    problems.append('ailments: 14 ailments and 4 stats up and down, 5 levels each')
# what a player's hits may give (player_ailments.json, added 2026-12-26)
pa = load('player_ailments.json')
check_columns(pa, 'player_ailments')
for r in pa['rows']:
    if r['bit'] not in {x['bit'] for x in al['rows']} or any(not 0 <= l <= 5 for l in r['levels'] + r['beta_levels']):
        problems.append('player_ailments %s: a status or level the game does not have' % r['name'])
# what a player's shots, technics and traps do to a creature (player_reactions.json, added 2026-12-26)
pr = load('player_reactions.json')
check_columns(pr, 'player_reactions')
if any(len(r['does']) != 3 or len(r['beta_does']) != 3 or not set(r['does'] + r['beta_does']) <= {1, 2, 3, 4, 5, 6} for r in pr['rows']):
    problems.append('player_reactions: three numbers from 1 to 6')
for miss in {r['code'] for r in load('photon_arts.json')['rows'] if r['category'] != 'skill'} - {r['code'] for r in pr['rows']}:
    problems.append('player_reactions: no row for %s (run tools/player_reactions.py)' % miss)
# every creature's attacks (enemy_attacks.json, added 2026-12-26)
ea = load('enemy_attacks.json')
check_columns(ea, 'enemy_attacks')
for miss in sorted({r['kind'] for r in load('enemy_forms.json')['rows']} - {r['kind'] for r in ea['rows']}):
    problems.append('enemy_attacks: no row for kind %d (enemy_forms)' % miss)
for r in ea['rows']:
    for i, a in enumerate(r['attacks']):
        if not re.fullmatch(r'[0-9A-F]{5} [0-9A-F]+ \d+( [0-9.]+){3}', a) or not all(0 <= float(v) <= 10 for v in a.split()[3:]):
            problems.append('enemy_attacks / %s / %d: "flags ailments level ATP ATA TP", the shares 0 to 10' % (r['name'], i))
for r in rules['rows']:
    if not isinstance(r['value'], (int, float)) or r['value'] < 0:
        problems.append('damage_rules / %s / value: a number, 0 or more' % r['id'])
for r in enemies['rows']:
    if r['hp'] < 1 or not 0 < r['atp_low'] <= 1:
        problems.append('enemies / %s: hp from 1, atp_low above 0 and at most 1' % r['id'])
spawns = load('spawns.json')
check_columns(spawns, 'spawns')
kinds, groups = {}, set()
for r in spawns['rows']:
    if r['place'] not in places:
        problems.append('spawns / %s / place: "%s" is not a zones row' % (r['id'], r['place']))
    if r['size'] not in (10, 30, 50):
        problems.append('spawns / %s / size: %s' % (r['id'], r['size']))
    if (r['place'], r['group']) in groups or not 1 <= r['group'] <= 127:
        problems.append('spawns / %s / group: %s used twice or out of range' % (r['id'], r['group']))
    groups.add((r['place'], r['group']))
    if r['trigger'] <= 0:
        problems.append('spawns / %s / trigger: must be above 0' % r['id'])
    if r.get('roam', 0) < 50:
        problems.append('spawns / %s / roam: must be 50 or more (the game never goes under 50)' % r['id'])
    for c in ('pos', 'rot'):
        if not (isinstance(r.get(c), list) and len(r[c]) == 3):
            problems.append('spawns / %s / %s: needs 3 numbers' % (r['id'], c))
    if not r['waves']:
        problems.append('spawns / %s / waves: empty' % r['id'])
    for w in r['waves']:
        if not 0 <= w['formation'] <= 14:
            problems.append('spawns / %s / formation: %s' % (r['id'], w['formation']))
        for e in w['enemies']:
            if e['enemy'] not in enemy_ids:
                problems.append('spawns / %s: "%s" is not an enemies row' % (r['id'], e['enemy']))
                continue
            kinds.setdefault(r['place'], set()).add(e['enemy'])
            if not 1 <= e['count'] <= r['size']:
                problems.append('spawns / %s / %s: count %s does not fit size %s' % (r['id'], e['enemy'], e['count'], r['size']))
        if sum(e['count'] for e in w['enemies']) > r['size'] - 1:      # the gateway's own number is the first of its size: 9 fit in 10 (2026-11-21)
            problems.append('spawns / %s: a wave of %d enemies does not fit size %s (it holds %d; the last could not die)' % (r['id'], sum(e['count'] for e in w['enemies']), r['size'], r['size'] - 1))
used_slots = {}
for r in spawns['rows']:
    width = 1 + sum(e['count'] for w in r['waves'] for e in w['enemies'])
    taken = set(range(r['slot'], r['slot'] + width))
    if r['slot'] < 0 or r['slot'] + width > 0x400 or taken & used_slots.setdefault(r['place'], set()):
        problems.append('spawns / %s / slot: %s and its %d enemies run into another spawn or past 0x3FF' % (r['id'], r['slot'], width - 1))
    used_slots[r['place']] |= taken
for place, used in kinds.items():
    if len(used) > 4:
        problems.append('spawns / %s: %d kinds of enemy, the game loads 4 per map' % (place, len(used)))
block_doors = load('block_doors.json')
check_columns(block_doors, 'block_doors')
rows_by_id = {r['id']: r for r in z['rows']}
seen_doors, seen_entries = set(), set()
for r in block_doors['rows']:
    for c in ('place', 'to'):
        if r[c] not in places:
            problems.append('block_doors / %s / %s: "%s" is not a zones row' % (r['id'], c, r[c]))
    if r['place'] in places and r['to'] in places and rows_by_id[r['place']]['quest'] != rows_by_id[r['to']]['quest'] and (rows_by_id[r['to']]['kind'] != ('room' if r.get('ends') == 'trip' else 'lobby') or r['entry'] != 0):
        problems.append('block_doors / %s: leads out of its quest' % r['id'])
    leaves = r['place'] in places and r['to'] in places and rows_by_id[r['place']]['quest'] != rows_by_id[r['to']]['quest']
    if r.get('ends') == 'trip' and (not leaves or rows_by_id[r['place']]['kind'] != 'lobby' or not r.get('button') or r['anim'] != 0):      # added 2026-12-25
        problems.append('block_doors / %s / ends: a trip leads from a lobby into the room, with the button and anim 0' % r['id'])
    elif r.get('ends') != 'trip' and r.get('ends') not in (('finish', 'cancel') if leaves else ('none',)):
        problems.append('block_doors / %s / ends: "%s", wants %s' % (r['id'], r.get('ends'), 'finish or cancel' if leaves else 'none'))
    if (r['place'], r['number']) in seen_doors:
        problems.append('block_doors / %s / number: used twice in %s' % (r['id'], r['place']))
    seen_doors.add((r['place'], r['number']))
    if (r['to'], r['entry']) in seen_entries and not leaves:      # out to a lobby, every door arrives at its own entrance
        problems.append('block_doors / %s / entry: used twice in %s' % (r['id'], r['to']))
    seen_entries.add((r['to'], r['entry']))
    for c, n in (('pos', 3), ('arrive', 3), ('box', 4), ('move', 3), ('camera_box', 4), ('camera_move', 3)):
        if not (isinstance(r.get(c), list) and len(r[c]) == n):
            problems.append('block_doors / %s / %s: needs %d numbers' % (r['id'], c, n))
    if r['to'] in places:
        to = rows_by_id[r['to']]
        if r['entry'] == to['entry'] and (r['arrive'] != to['spawn'] or r['arrive_dir'] != to['dir']):
            problems.append('block_doors / %s / arrive: differs from the entrance of %s' % (r['id'], r['to']))
        for other in block_doors['rows']:
            if other['place'] == r['to'] and (other['pos'][0] - r['arrive'][0]) ** 2 + (other['pos'][2] - r['arrive'][2]) ** 2 < (other['box'][0] + other['box'][3] + 15) ** 2:
                problems.append('block_doors / %s / arrive: inside door %s, the player would walk straight back' % (r['id'], other['id']))
teleporters = load('teleporters.json')
check_columns(teleporters, 'teleporters')
for r in teleporters['rows']:
    if r['place'] not in places:
        problems.append('teleporters / %s / place: "%s" is not a zones row' % (r['id'], r['place']))
    if not 5 <= r['radius'] <= 100:
        problems.append('teleporters / %s / radius: %s' % (r['id'], r['radius']))
    for other in teleporters['rows']:
        if r['warp'] and other['warp'] and other['place'] == r['place'] and (other['pos'][0] - r['to'][0]) ** 2 + (other['pos'][2] - r['to'][2]) ** 2 < (other['radius'] + (15 if other.get('model') == 255 else 60)) ** 2:      # 255: pads as Portable 2 Infinity has them, 29 from the arrival point (they take the button; 2026-12-24)
            problems.append('teleporters / %s / to: on or next to pad %s, the player would be sent straight back' % (r['id'], other['id']))
bosses = load('bosses.json')
check_columns(bosses, 'bosses')
for r in load('teleporters.json')['rows']:
    if not (r['show_flag'] < 0x100 or r['show_flag'] == 65535):
        problems.append('teleporters / %s / show_flag: a map flag is under 0x100 (65535 for always there)' % r['id'])
moves, motions = load('boss_moves.json'), load('boss_motions.json')
check_columns(moves, 'boss_moves')
check_columns(motions, 'boss_motions')
boss_ids = {b['id'] for b in bosses['rows']} | {b.get('moves') for b in bosses['rows']}      # moves: a boss with another one's body (Bil De Golus, added 2026-12-23)
for r in moves['rows']:
    if r['boss'] not in boss_ids:
        problems.append('boss_moves / %s / boss: "%s" is not a bosses row' % (r['id'], r['boss']))
    for part, col in enumerate(('head', 'body', 'tail')):
        if r[col] != 255 and not any(m['boss'] == r['boss'] and m['part'] == part and m['index'] == r[col] for m in motions['rows']):
            problems.append('boss_moves / %s / %s: motion list %d is not in boss_motions' % (r['id'], col, r[col]))
dforms = load('dragon_forms.json')      # dragons with their own think (added 2026-12-23, Zoal Goug)
check_columns(dforms, 'dragon_forms')
for r in dforms['rows']:
    if not re.fullmatch('11(08|09|0D)', r['command']):
        problems.append('dragon_forms / %s / command: 1108, 1109 or 110D' % r['id'])
    if not any(m['boss'] == r['boss'] and m['group'] == r['first_group'] for m in moves['rows']):
        problems.append('dragon_forms / %s / first_group: no boss_moves in group %s' % (r['id'], r['first_group']))
    if any(len(x) != 2 for x in r['ground_points']) or any(len(x) != 3 for x in r['air_points']):
        problems.append('dragon_forms / %s: ground points are x, z and air points x, y, z' % r['id'])
    for m in moves['rows']:
        if m['boss'] == r['boss'] and m['type'] == 15 and m['body'] != 255 and not any(x['boss'] == r['boss'] and x['part'] == 3 and x['index'] == m['body'] for x in motions['rows']):
            problems.append('boss_moves / %s / body: air motion list %d is not in boss_motions part 3' % (m['id'], m['body']))
gmoves, gforms = load('gyaos_moves.json'), load('gyaos_forms.json')      # Gyaos-style bosses (added 2026-12-11, Onmagoug)
check_columns(gmoves, 'gyaos_moves')
check_columns(gforms, 'gyaos_forms')
rmoves, rforms = load('robot_moves.json'), load('robot_forms.json')      # robot-style bosses (added 2026-12-23, Adahna Degahna and Magas Maggahna)
check_columns(rmoves, 'robot_moves')
check_columns(rforms, 'robot_forms')
for f in rforms['rows']:
    mine = [m for m in rmoves['rows'] if m['boss'] == f['boss']]
    for phase in range(len(f['phases']) + 1):
        for band in range(3):
            if not any(m['phase'] == phase and m['band'] == band and m['step'] != f['charge_step'] and m['weight'] > 0 for m in mine):
                problems.append('robot_forms / %s: no robot_moves in phase %d band %d, so it would stop there' % (f['id'], phase, band))
    for c in ('charge_row', 'gone_row', 'stagger_row', 'final_row'):
        if not (c == 'final_row' and f[c] == -1) and not any(m['band'] == 3 and m['order'] == f[c] for m in mine):
            problems.append('robot_forms / %s / %s: no special row %s in robot_moves' % (f['id'], c, f[c]))
    if len(f['bands']) != 2 or len(f['phase_steps']) != len(f['phases']):
        problems.append('robot_forms / %s: two bands, and a phase step (or -1) for each phase' % f['id'])
    if any(m['step'] >= f['steps'] or len(m['ints']) != 5 or len(m['floats']) != 5 for m in mine):
        problems.append('robot_moves / %s: steps under %d (the game refuses others), 5 ints and 5 floats' % (f['boss'], f['steps']))
for b in bosses['rows']:
    if b['style'] not in ('dragon', 'gyaos', 'robot', 'fakis1', 'fakis2'):
        problems.append('bosses / %s / style: dragon, gyaos, robot, fakis1 or fakis2' % b['id'])
    elif b['style'] == 'robot' and (b['boss'] not in (4, 5) or not any(f['boss'] == b.get('moves', b['id']) for f in rforms['rows'])):
        problems.append('bosses / %s: the robot style is for bosses 4 and 5, with a robot_forms row of its moves' % b['id'])
    elif b['style'] == 'fakis1' and b['boss'] not in (6, 7):      # added 2026-12-23
        problems.append('bosses / %s: the fakis1 style is for bosses 6 and 7 (no other knows its message, 110C)' % b['id'])
    elif b['style'] == 'fakis2' and b['boss'] not in (8, 9):      # added 2026-12-23
        problems.append('bosses / %s: the fakis2 style is for bosses 8 and 9 (no other knows its message, 110E)' % b['id'])
    elif b['style'] == 'dragon' and not any(m['boss'] == b.get('moves', b['id']) and m['group'] == 0 for m in moves['rows']):      # moves: whose moves it fights with (2026-12-21)
        problems.append('bosses / %s: no boss_moves in group 0, so it would never attack' % b['id'])
    elif b['style'] == 'gyaos':
        form = next((f for f in gforms['rows'] if f['boss'] == b.get('moves', b['id']) and f['form'] == b['form']), None)
        if form is None:
            problems.append('bosses / %s / form: no gyaos_forms row for form %s' % (b['id'], b['form']))
        elif not any(m['boss'] == b.get('moves', b['id']) and m['form'] == b['form'] and m['group'] == form['first_group'] for m in gmoves['rows']):
            problems.append('bosses / %s: no gyaos_moves in its first group %s, so it would never attack' % (b['id'], form['first_group']))
        elif len(form['points']) == 0 or any(len(x) != 3 for x in form['points']) or len(form['arena_data']) != 8:
            problems.append('bosses / %s: its gyaos_forms arena needs 8 numbers and points of x, y, z' % b['id'])
    if b.get('arena') and not any(f['id'] == b['arena'] and f['boss'] == b.get('moves', b['id']) for f in gforms['rows'] + dforms['rows']):      # a map's own arena points (2026-12-23)
        problems.append('bosses / %s / arena: "%s" is not a gyaos_forms or dragon_forms row of its moves' % (b['id'], b['arena']))
    if 'param' in b and any(len(b['param'].get(k, [])) != 2 for k in ('hp', 'atp', 'dfp', 'ata', 'evp', 'luck', 'exp', 'element_percent')):      # added 2026-12-23
        problems.append('bosses / %s / param: each stat is [base, a level]' % b['id'])
    if not b['hit_ids'][0] <= b['hit_ids'][1]:
        problems.append('bosses / %s / hit_ids: [first, last]' % b['id'])
for r in bosses['rows']:
    if r['place'] not in places and not re.fullmatch(r'[a-z0-9]+(-[a-z0-9]+)*-[0-9]+', r['place']):      # or a Level Editor mission's block: "<mission slug>-<block>" (added 2026-12-11)
        problems.append('bosses / %s / place: "%s" is not a zones row' % (r['id'], r['place']))
    if not 0 <= r['boss'] <= 10:
        problems.append('bosses / %s / boss: %s is not a row of the boss table (0-10)' % (r['id'], r['boss']))
    scene = {0: 400, 1: 100, 2: 200, 3: 600, 4: 300, 5: 500, 6: 700, 7: 700, 8: 800, 9: 800, 10: 900}.get(r['boss'])      # each boss's start scene in the game's table 82726130; its death is one more (2026-12-23)
    if r['cutscene'] not in (-1, scene):
        problems.append('bosses / %s / cutscene: %s, the start scene of boss %s, or -1 for none' % (r['id'], scene, r['boss']))
    if 'defeat_scene' in r and r['defeat_scene'] not in (-1, scene and scene + 1):
        problems.append('bosses / %s / defeat_scene: %s, the death scene of boss %s, or -1 for none' % (r['id'], scene and scene + 1, r['boss']))
    if not (0 <= r['save_bit'] < 0x100 or r['save_bit'] == 65535):
        problems.append('bosses / %s / save_bit: under 0x100, 65535 for none' % r['id'])
    for c in ('flag_start', 'flag_defeat', 'flag_end'):
        if not (0 <= r[c] < 0x100 or r[c] == 65535):
            problems.append('bosses / %s / %s: a map flag is under 0x100 (65535 for none)' % (r['id'], c))
    if any(s['place'] == r['place'] and s['slot'] <= r['slot'] + 1 < s['slot'] + 48 for s in load('spawns.json')['rows']):
        problems.append('bosses / %s / slot: overlaps the numbers of a spawn' % r['id'])
trans = load('transporters.json')      # party teleporters (added 2026-12-12)
check_columns(trans, 'transporters')
for r in trans['rows']:
    if r['place'] not in places and not re.fullmatch(r'[a-z0-9]+(-[a-z0-9]+)*-[0-9]+', r['place']):
        problems.append('transporters / %s / place: "%s" is not a zones row or a mission block' % (r['id'], r['place']))
    if r['model'] not in (0, 1):
        problems.append('transporters / %s / model: 0 (Parum) or 1 (Neudaiz)' % r['id'])
    if r['place'] in places and not any(d['id'] == r['door'] and d['place'] == r['place'] for d in load('block_doors.json')['rows']):
        problems.append('transporters / %s / door: "%s" is not a block door of its place' % (r['id'], r['door']))
dressers = load('dressing_room.json')      # dressing rooms (added 2026-12-20)
check_columns(dressers, 'dressing_room')
for r in dressers['rows']:
    if r['place'] not in places:
        problems.append('dressing_room / %s / place: "%s" is not a zones row' % (r['id'], r['place']))
    if r['only'] not in ('always', 'after-class'):
        problems.append('dressing_room / %s / only: always or after-class' % r['id'])
    if not 0 <= r['entry'] < 256 or len(r['pos']) != 3 or len(r['back']) != 3:
        problems.append('dressing_room / %s: entry 0-255, pos and back three numbers' % r['id'])
suits = load('clothes_suits.json')
check_columns(suits, 'clothes_suits')
for r in suits['rows']:
    if not re.fullmatch(r'0[9A][0-9A-F]{4}00', r['code']) or r['sex'] not in (0, 1) or not 1 <= r['kind'] <= 6 or not 0 <= r.get('number', -1) <= 0xFFFF:
        problems.append('clothes_suits / %s %d: code 09TTNN00 or 0ATTNN00 (a CAST part), sex 0/1, kind 1-6, number 0-65535' % (r['code'], r['sex']))
# one code = one row (NN is the row's position in its type's list, 823E3030; added 2026-12-22)
_codes = [r['code'] for r in suits['rows']]
for c in sorted(set(x for x in _codes if _codes.count(x) > 1)):
    problems.append('clothes_suits / %s: two rows with one code (a code is one row, by position)' % c)
keys = load('keys.json')
check_columns(keys, 'keys')
# The client's key table has fixed kind ranges. Show flags must stay between the fence and box flags.
limits = keys.get('import_limits', {})
for field, expected in (('key_kinds', 13), ('first_two_piece_kind', 5), ('first_four_piece_kind', 9),
                        ('max_pieces_per_key', 4), ('finish_pad_flag', 80),
                        ('first_show_flag', 64), ('last_show_flag', 95)):
    if type(limits.get(field)) is not int or limits[field] != expected:
        problems.append('keys / import_limits / %s: must be %d' % (field, expected))
for r in keys['rows']:
    if r['place'] not in places:
        problems.append('keys / %s / place: "%s" is not a zones row' % (r['id'], r['place']))
    if not any(s['id'] == r['after'] and s['place'] == r['place'] for s in load('spawns.json')['rows']):
        problems.append('keys / %s / after: no spawn "%s" in its place' % (r['id'], r['after']))
    if not any(d['place'] == r['place'] and d['key'] == r['kind'] for d in load('map_doors.json')['rows']):
        problems.append('keys / %s / kind: no door in its place takes it' % r['id'])
    if not 0 <= r['show_flag'] < 0x100 or r['show_flag'] in (r['icon_flag'], r['piece_flag'], r['door_flag']):
        problems.append('keys / %s / show_flag: %s' % (r['id'], r['show_flag']))
    if not 0 <= r['kind'] <= 12:
        problems.append('keys / %s / kind: the game has 13' % r['id'])
    elif not 0 <= r['piece'] < (1 if r['kind'] < 5 else 2 if r['kind'] < 9 else 4):
        problems.append('keys / %s / piece: kind %d has no piece %s' % (r['id'], r['kind'], r['piece']))
for r in load('map_doors.json')['rows']:
    by_boss = any(b['place'] == r['place'] and 0xF3 + r['key'] in (b['flag_defeat'], b['flag_end']) for b in bosses['rows'])      # a boss gate sets its door flag
    if r['key'] != 255 and not r['clear_flag'] and not by_boss and not any(k['kind'] == r['key'] and k['place'] == r['place'] for k in keys['rows']):
        problems.append('map_doors / %s / key: no key of kind %s in its place' % (r['id'], r['key']))
    if r['clear_flag'] and (r['key'] == 255 or r['clear_flag'] != 0xF3 + r['key']):
        problems.append('map_doors / %s / clear_flag: %s is not the door flag of key kind %s' % (r['id'], r['clear_flag'], r['key']))
    if r['clear_flag'] and any(k['kind'] == r['key'] and k['place'] == r['place'] for k in keys['rows']):
        problems.append('map_doors / %s / clear_flag: a key of kind %s lies in its place too' % (r['id'], r['key']))
for name in ('map_doors', 'starter_gear', 'enemy_drops', 'box_drops', 'mission_rewards', 'rank_times', 'mission_score', 'class_stats', 'class_levels'):
    check_columns(load(name + '.json'), name)
for r in load('map_doors.json')['rows']:
    if r['place'] not in places:
        problems.append('map_doors / %s / place: "%s" is not a zones row' % (r['id'], r['place']))
    dfile = next((z['file'] for z in load('zones.json')['rows'] if z['id'] == r['place']), '')
    door_models = (0, 2, 13) + ((4,) if '_cy91' in dfile or '_sk0' in dfile else ())      # obj_param 600 + model; the red-leaf maps (cy9100, sk0101) have 604 ob_dxx_sk0_door01 (added 2026-12-11)
    if dfile and any(dfile in m['target'] and 'cg0001' in m['pack'] for m in load('dlc_import.json').get('map_merges', [])):
        door_models += (60,)        # a map the DLC Importer merges with the Colony's objects (xf_sn_cg0001_00): 660 ob_dxx_cg0_door01 (added 2026-12-21)
    if r['model'] not in door_models:
        problems.append('map_doors / %s / model: %s has no row in the map' % (r['id'], r['model']))
gear = load('starter_gear.json')['rows']
if len(gear) > 60:
    problems.append('starter_gear: the bag holds 60 items')
for r in gear:
    if len(r['item']) != 8:
        problems.append('starter_gear / %s / item: needs 8 hex digits' % r['id'])
_drops = load('enemy_drops.json')
if _drops.get('drop_rules', 'aoti') not in ('aoti', 'beta'):        # added 2026-12-23: rows are AOTI's, beta_rows the beta's; both sets must hold
    problems.append('enemy_drops / drop_rules: aoti or beta')
for r in _drops['rows'] + _drops.get('beta_rows', []):
    if r['enemy'] not in enemy_ids:
        problems.append('enemy_drops / %s: "%s" is not an enemies row' % (r['id'], r['enemy']))
for name, part, keys in (('enemy_drops', 'rows', ('enemy', 'roll')), ('enemy_drops', 'beta_rows', ('enemy', 'roll')), ('box_drops', 'rows', ('table', 'type'))):
    totals = {}
    for r in load(name + '.json').get(part, []):
        key = tuple(r[k] for k in keys)
        totals[key] = totals.get(key, 0) + float(r['percent'])
    for key, total in totals.items():
        if abs(total - 100) > 0.01:
            problems.append('%s / %s: adds up to %s percent, not 100' % (name, key, total))
# the Texture Dumper's sets: every cell filled, a known kind, a glyph cell the font layout can hold, a plain folder name, ids once each
td = load('texture_dump.json')
check_columns(td, 'texture_dump')
seen_td = set()
for r in td['rows']:
    if r['id'] in seen_td:
        problems.append('texture_dump / %s / id: used twice' % r['id'])
    seen_td.add(r['id'])
    if r['kind'] != 'font':
        problems.append('texture_dump / %s / kind: "%s" is not font' % (r['id'], r['kind']))
    if not isinstance(r['cell'], int) or not 4 <= r['cell'] <= 64 or not isinstance(r['bits'], int) or r['bits'] not in (1, 2, 4, 8) or (r['cell'] * r['bits']) % 8:
        problems.append('texture_dump / %s / cell, bits: cell 4-64 and bits 1, 2, 4 or 8, a whole number of bytes a row' % r['id'])
    if not isinstance(r['per_row'], int) or not 1 <= r['per_row'] <= 256:
        problems.append('texture_dump / %s / per_row: 1-256' % r['id'])
    if any(ch in str(r['folder']) for ch in '/\\:*?"<>|.'):
        problems.append('texture_dump / %s / folder: a plain folder name' % r['id'])
    for c in ('archive', 'glyphs', 'widths', 'map'):
        if any(ch in str(r[c]) for ch in '/\\'):
            problems.append('texture_dump / %s / %s: a file name, not a path' % (r['id'], c))
# the Game Launcher's settings: every cell filled, each target known, game option bytes inside the 24, keys and values matched up
ls = load('launcher_settings.json')
check_columns(ls, 'launcher_settings')
seen_ls = set()
for r in ls['rows']:
    if r['id'] in seen_ls:
        problems.append('launcher_settings / %s / id: used twice' % r['id'])
    seen_ls.add(r['id'])
    if r['target'] not in ('xenia', 'xconfig', 'game_option', 'game_code', 'game_code_late', 'remap', 'game_file'):
        problems.append('launcher_settings / %s / target: "%s" is not xenia, xconfig, game_option, game_code, game_code_late, remap or game_file' % (r['id'], r['target']))
    # game_file (added 2026-12-22): key = a folder of ready-made copies in the game's DATA (one name, no path), values on / off (gamelauncher/Apply.cs GameFiles)
    if r['target'] == 'game_file' and (not r['key'].strip() or any(c in r['key'] for c in '/\\:') or r['key'].strip('. ') == ''
                                       or r['key'].lower().endswith(' backup') or any(v[1] not in ('on', 'off') for v in r['values'])):
        problems.append('launcher_settings / %s: a game_file key is one folder name in DATA (not a backup folder), its values on / off' % r['id'])
    if r['target'] in ('game_code', 'game_code_late'):
        for v in r['values']:
            for w in str(v[1]).split(';'):
                a, _, b = w.partition('=')
                try:
                    ok = 0x82000000 <= int(a, 16) < 0x83000000 and len(b) == 10 and int(b, 16) >= 0
                except ValueError:
                    ok = False
                if not ok:
                    problems.append('launcher_settings / %s / values: "%s" is not address=word' % (r['id'], w))
    if r['kind'] not in ('choice', 'slider', 'button'):
        problems.append('launcher_settings / %s / kind: "%s"' % (r['id'], r['kind']))
    if not r['values'] or any(len(v) != 2 or not str(v[0]).strip() or str(v[1]) == '' for v in r['values']):
        problems.append('launcher_settings / %s / values: each needs a label and a value' % r['id'])
    if r['target'] == 'game_option' and not (r['key'].isdigit() and 0 <= int(r['key']) < 24):
        problems.append('launcher_settings / %s / key: a game option byte is 0-23' % r['id'])
    if r['target'] == 'game_option' and any(not (v[1].isdigit() and int(v[1]) < 256) for v in r['values']):
        problems.append('launcher_settings / %s / values: a game option is one byte' % r['id'])
    if r['target'] in ('xenia', 'xconfig'):
        nkeys = len(r['key'].split(','))
        if nkeys > 1 and any(len(v[1].split(',')) != nkeys for v in r['values']):
            problems.append('launcher_settings / %s / values: %d keys need %d comma separated values' % (r['id'], nkeys, nkeys))
buttons = {r['key'] for r in ls['rows'] if r['target'] == 'remap'}
for r in ls['rows']:
    if r['target'] == 'remap' and any(v[1] != 'none' and v[1] not in buttons for v in r['values']):
        problems.append('launcher_settings / %s / values: a target that is no button row' % r['id'])

boxes = load('boxes.json')
check_columns(boxes, 'boxes')
for r in boxes['rows']:
    if r['mongo_list'] != 'none' and not any(m['group'] == r['mongo_list'] for m in load('missions.json')['rows']):
        problems.append('boxes / %s / mongo_list: "%s" is no mission name' % (r['id'], r['mongo_list']))
    if r['place'] not in places:
        problems.append('boxes / %s / place: "%s" is not a zones row' % (r['id'], r['place']))
    zfile = next((z['file'] for z in load('zones.json')['rows'] if z['id'] == r['place']), '')
    models = (4, 5, 20, 30, 31, 32, 40) if '_sf0' in zfile else (10,) if '_bs0' in zfile else (0, 10, 20, 40)     # obj_param rows 100 + model: Raffon fields 104/105 hay, 120 capsule, 130-132 trees, 140; nest 110; corridors 100 rubble, 110, 120, 140
    if r['model'] not in models:
        problems.append('boxes / %s / model: %s has no row in the map' % (r['id'], r['model']))
    if not (isinstance(r.get('pos'), list) and len(r['pos']) == 3):
        problems.append('boxes / %s / pos: needs 3 numbers' % r['id'])
    if r['slot'] in used_slots.setdefault(r['place'], set()) or not 0 <= r['slot'] < 0x400:
        problems.append('boxes / %s / slot: %s is taken or past 0x3FF' % (r['id'], r['slot']))
    used_slots[r['place']].add(r['slot'])
    if r['hits'] < 1:
        problems.append('boxes / %s / hits: a box with no hits never breaks' % r['id'])
    if not any(d['table'] == r['table'] and d['type'] == r['type'] for d in load('box_drops.json')['rows']):
        problems.append('boxes / %s: table %s type %s has no rows in box_drops' % (r['id'], r['table'], r['type']))
bullets = load('bullets.json')
check_columns(bullets, 'bullets')
if sorted(r['family'] for r in bullets['rows']) != list(range(14, 24)):
    problems.append('bullets: one row for each gun family, 14 to 23')
for r in bullets['rows']:
    if len(r['data']) != 48 or not re.fullmatch('[0-9a-f]+', r['data']):
        problems.append('bullets / %s / data: 24 bytes of hex' % r['id'])
    for k, high in (('attack_percent', 1000), ('accuracy_percent', 1000), ('pp_cost', 255), ('speed', 2000)):
        if not isinstance(r[k], int) or not 0 < r[k] <= high:
            problems.append('bullets / %s / %s: from 1 to %d' % (r['id'], k, high))
arts = load('photon_arts.json')
check_columns(arts, 'photon_arts')
if any(r['starter'] for r in arts['rows']):        # creator 2026-11-29: arts come only from bought disks and the class kit (class_picks arts)
    problems.append('photon_arts: starter arts %s: a new character gets arts only from disks or its class kit' % [r['name'] for r in arts['rows'] if r['starter']])
if len({r['code'] for r in arts['rows']}) != len(arts['rows']) or len({r['disk'] for r in arts['rows']}) != len(arts['rows']):
    problems.append('photon_arts: a code or disk is used twice')
for r in arts['rows']:
    category = {'skill': '04', 'bullet': '05', 'technic': '06'}.get(r['category'])
    if category is None:
        problems.append('photon_arts / %s / category: skill, bullet or technic' % r['id'])
        continue
    if not re.fullmatch(category + '[0-9a-f]{4}00', r['code']) or int(r['code'][2:4], 16) != r['family'] or int(r['code'][4:6], 16) != r['kind']:
        problems.append('photon_arts / %s / code: %s, family, kind, 00' % (r['id'], category))
    if r['category'] == 'skill' and (not 1 <= r['family'] <= 13 or not 0 <= r['kind'] < 7 or r['disk'] != r['code']):
        problems.append('photon_arts / %s: a skill is family 1 to 13, kind 0 to 6, taught by the disk of its own code' % r['id'])
    if r['category'] == 'bullet' and (not 14 <= r['family'] <= 23 or not 1 <= r['kind'] < 16 or r['disk'] != '05%02x%02x00' % (r['family'] - 13, r['kind'] - 1)):
        problems.append('photon_arts / %s: a bullet is gun family 14 to 23, kind 1 to 15, taught by disk 05 (family - 13) (kind - 1) 00' % r['id'])
    if r['category'] == 'technic' and (not 1 <= r['family'] <= 6 or not 0 <= r['kind'] < 10 or r['disk'] != r['code']):
        problems.append('photon_arts / %s: a technic is element 1 to 6, kind 0 to 9, taught by the disk of its own code' % r['id'])
    if not r['tiers'] or r['max_level'] != len(r['tiers']) * 10:
        problems.append('photon_arts / %s / max_level: 10 a tier' % r['id'])
    for i, tier in enumerate(r['tiers']):
        if len(tier.get('head', '')) != 24 or len(tier.get('pairs', '')) != (56 if r['category'] == 'technic' else 24):
            problems.append('photon_arts / %s / tiers %d: head 12 bytes of hex, pairs 12 (28 for a technic)' % (r['id'], i))
        for k in ('wiki_attack', 'wiki_accuracy'):
            if k in tier and not (isinstance(tier[k], list) and len(tier[k]) == 2 and all(isinstance(v, int) for v in tier[k]) and 1 <= tier[k][0] <= tier[k][1] <= 2000):
                problems.append('photon_arts / %s / tiers %d / %s: [lowest, highest] percent' % (r['id'], i, k))
        if not all(isinstance(tier.get(k), int) and tier[k] >= 0 for k in ('exp', 'exp_step', 'attack', 'attack_growth', 'accuracy', 'accuracy_growth')) or tier['exp'] < 1:
            problems.append('photon_arts / %s / tiers %d: exp from 1, the rest whole numbers from 0' % (r['id'], i))
    first = r['tiers'][0] if r['tiers'] else {}
    if (r['attack_percent'], r['accuracy_percent'], r['exp']) != (first.get('attack'), first.get('accuracy'), first.get('exp')) or r['pp_cost'] != (int(first.get('pairs', '0000')[-4:], 16) if r['category'] == 'technic' else int(first.get('head', '00' * 12)[8:10], 16)):     # a technic's PP is its row +0x16, the data's last u16 (823DA838)
        problems.append('photon_arts / %s: the level-1 columns differ from the first tier' % r['id'])
restores = load('restores.json')
check_columns(restores, 'restores')
if len({r['id'] for r in restores['rows']}) != len(restores['rows']):
    problems.append('restores: an id is used twice')
disks = {r['disk'] for r in arts['rows']}
for r in restores['rows']:
    if r['give'] not in ('art', 'item') or not re.fullmatch('[0-9a-f]{8}', r['item']) or not isinstance(r['count'], int) or r['count'] < 1:
        problems.append('restores / %s: give art or item, item 8 hex digits, count from 1' % r['id'])
    elif r['give'] == 'art' and r['item'][:6] + '00' not in disks:
        problems.append('restores / %s / item: no photon_arts row is taught by disk %s' % (r['id'], r['item']))
    if not re.fullmatch('[0-9a-f]{16}', r['xuid']) or not r['character']:
        problems.append('restores / %s: xuid is 16 hex digits and character a name' % r['id'])
caps = load('art_caps.json')
check_columns(caps, 'art_caps')
jobs = {r['job'] for r in load('class_stats.json')['rows']}
for r in caps['rows']:
    if r['job'] not in jobs:
        problems.append('art_caps / %s / job: no class_stats row has job %s' % (r['id'], r['job']))
    if not isinstance(r.get('bullet_cap'), int) or not 1 <= r['bullet_cap'] <= max(x['max_level'] for x in arts['rows']):
        problems.append('art_caps / %s / bullet_cap: 1 to the highest max_level' % r['id'])
    if not 1 <= r['skill_cap'] <= max(x['max_level'] for x in arts['rows']):
        problems.append('art_caps / %s / skill_cap: from 1 to the highest level in the tables' % r['id'])
    a = r.get('aoti')      # AOTI's caps (added 2026-12-22): 0 = '--', a cap past an art's max_level works as max_level
    if not isinstance(a, dict) or sorted(a) != sorted(['skill', 'bullet', 'attack_technic', 'support_technic']) or not all(isinstance(v, int) and 0 <= v <= 50 for v in a.values()):
        problems.append('art_caps / %s / aoti: skill, bullet, attack_technic, support_technic, each 0 to 50' % r['id'])
    if not isinstance(r.get('technic_cap'), int) or not 1 <= r['technic_cap'] <= max(x['max_level'] for x in arts['rows']):
        problems.append('art_caps / %s / technic_cap: 1 to the highest max_level' % r['id'])
for job in jobs - {r['job'] for r in caps['rows']}:
    problems.append('art_caps: no row for job %d' % job)
if len({r['job'] for r in caps['rows']}) != len(caps['rows']):
    problems.append('art_caps: a job has two rows')
technic_names = {x['name'] for x in arts['rows'] if x['category'] == 'technic'}
for name in caps.get('support_technics', []):
    if name not in technic_names:
        problems.append('art_caps / support_technics: %s is no technic in photon_arts' % name)
wr = load('weapon_ranks.json')
check_columns(wr, 'weapon_ranks')
if len(wr['rows']) > 16:
    problems.append('weapon_ranks: the bag holds 16 classes')
for r in wr['rows']:
    for key in ('ranks', 'aoti_ranks'):
        if not isinstance(r.get(key), list) or len(r[key]) != 25 or not all(isinstance(v, int) and 0 <= v < 16 for v in r[key]):
            problems.append('weapon_ranks / %s / %s: 25 numbers from 0 to 15' % (r['id'], key))
    if not isinstance(r.get('job'), int) or not 0 <= r['job'] < 16:
        problems.append('weapon_ranks / %s / job: 0 to 15 (the bag holds 16 classes)' % r['id'])
# class_rules (added 2026-12-22): which set the server sends and checks; a class's own items must be ones it may hold in hand
if wr.get('class_rules') not in ('aoti', 'beta'):
    problems.append('weapon_ranks / class_rules: aoti or beta')
elif len({r['job'] for r in wr['rows']}) != len(wr['rows']):
    problems.append('weapon_ranks: a job has two rows')
else:
    in_use = {r['job']: r['aoti_ranks' if wr['class_rules'] == 'aoti' else 'ranks'] for r in wr['rows'] if isinstance(r.get('job'), int)}
    detail_of = {r['item'].lower(): r['detail'] for r in load('item_details.json')['rows']}

    def wields(code, job):      # BagFile.CanWield: the item's class bit (detail +0xC) and the job's rank for its type (detail +0x13)
        d = detail_of.get(code.lower())
        if d is None or job not in in_use:
            return d is None
        b, family = bytes.fromhex(d), int(code[2:4], 16)
        return 1 <= family <= 25 and (b[0xC] | b[0xD] << 8) >> job & 1 and in_use[job][family - 1] >= max(b[0x13], 1)
    for p in picks['rows']:
        for it in p['items']:
            if it['item'][:2] == '01' and not wields(it['item'], p['job']):
                problems.append('class_picks / %s / items: %s (%s) is a weapon %s can not hold under the %s class_rules (weapon_ranks)' % (p['id'], it['name'], it['item'], p['name'], wr['class_rules']))
details = load('item_details.json')
check_columns(details, 'item_details')
known = {r['item'] for r in details['rows']}
for r in details['rows']:
    if len(r['detail']) != 48 or len(r['tail']) != 40 or len(r['equip']) != 32:
        problems.append('item_details / %s: detail 24, tail 20, equip 16 bytes' % r['id'])
for name in ('starter_gear', 'enemy_drops', 'box_drops', 'mission_rewards'):
    for r in load(name + '.json')['rows'] + (load(name + '.json').get('beta_rows', []) if name == 'enemy_drops' else []):
        if r['item'] not in known and not r['item'].startswith('12'):
            problems.append('%s / %s / item: %s has no item_details row' % (name, r['id'], r['item']))
for r in load('class_picks.json')['rows']:
    for i in r['items']:
        if i['item'] not in known:
            problems.append('class_picks / %s / items: %s has no item_details row' % (r['id'], i['item']))
ranks = {r['rank'] for r in load('rank_times.json')['rows']}
rank_rows = load('rank_times.json')['rows']
if [r['min_score'] for r in rank_rows] != sorted((r['min_score'] for r in rank_rows), reverse=True) or rank_rows[-1]['min_score'] != 0:
    problems.append('rank_times / min_score: must fall row by row to 0, so every score has a rank')
for r in load('mission_score.json')['rows']:
    if r['kind'] not in ('share', 'penalty', 'time'):
        problems.append('mission_score / %s / kind: "%s" is not share, penalty or time' % (r['id'], r['kind']))
if [r['kind'] for r in load('mission_score.json')['rows']].count('time') != 1:
    problems.append('mission_score: needs exactly one time row')
key_rows = load('keys.json')['rows']
for r in load('boxes.json')['rows']:
    if not 0 <= r['show_flag'] < 0x100:
        problems.append('boxes / %s / show_flag: must be under 0x100' % r['id'])
    if any(k['place'] == r['place'] and r['show_flag'] in (k['show_flag'], k['icon_flag'], k['piece_flag'], k['door_flag']) for k in key_rows):
        problems.append('boxes / %s / show_flag: %s is a key flag of its map' % (r['id'], r['show_flag']))
# Braver, Clad 6's own type (new_class.json, added 2026-12-26)
nc = load('new_class.json')
check_columns(nc, 'new_class')
ncv = {r['id']: r['value'] for r in nc['rows']}
try:
    if any(ncv[k] not in (0, 1) for k in ('on', 'keep_outside', 'line_shields')):
        problems.append('new_class / on, keep_outside, line_shields: 0 or 1')
    if ncv['job'] != 15:
        problems.append('new_class / job: 15, the one place left of the 16 (game_patch classes-aoti-*, PlyLevelParamData, the bag)')
    if any(r['job'] == ncv['job'] for r in load('class_picks.json')['rows']):
        problems.append('new_class: job %d stands in class_picks too, so every type clerk would offer it' % ncv['job'])
    for name, need in (('class_stats', 8), ('art_caps', 1), ('weapon_ranks', 1)):
        if sum(r['job'] == ncv['job'] for r in load(name + '.json')['rows']) != need:
            problems.append('new_class: %s needs %d row(s) of job %d' % (name, need, ncv['job']))
    if not ncv['name'] or len(ncv['name']) > 14 or set(ncv['description']) != {'AE', 'F', 'G'}:
        problems.append('new_class / name: 1 to 14 letters; description: AE, F and G')
    for lang, text in ncv['description'].items():
        if not text or text.count('\n') > 7 or any(len(line) > 22 for line in text.split('\n')):
            problems.append('new_class / description / %s: 1 to 8 lines of 22 letters' % lang)
    if any(not isinstance(ncv[k], int) or not 0 <= ncv[k] <= 99999999 for k in ('price', 'price_back')):
        problems.append('new_class / price, price_back: Meseta, 0 to 99999999')
    if any(set(n) != {'job', 'level'} or not 0 <= n['job'] < 15 or not 2 <= n['level'] <= 30 for n in ncv['needs']):
        problems.append('new_class / needs: {job 0 to 14, level 2 to 30} each')
    clerk = next((r for r in load('talk_npcs.json')['rows'] if r['id'] == ncv['npc']), None)
    if clerk is None or clerk['place'] not in ncv['places'] or clerk['id'] == 'type-clerk' or not any(c[1] == 'type-window' for m in load('talk_menus.json')['rows'] if m['npc'] == ncv['npc'] for c in m['choices']):
        problems.append('new_class / npc: a talk_npcs row in one of its places, with a type-window choice')
    if any(p not in {r['id'] for r in load('zones.json')['rows'] if r['kind'] == 'lobby'} for p in ncv['places']):
        problems.append('new_class / places: lobbies of zones.json')
    if any(c not in {r['counter'] for r in load('counters.json')['rows']} for c in ncv['counters']):
        problems.append('new_class / counters: numbers of counters.json')
    bubble_ok(ncv['away_line'], 'new_class / away_line')
    by_patch = {r['id']: r['value'] for r in load('game_patch.json')['rows']}
    if by_patch.get('classes-aoti-name-bound') != '0x2B0B000F' or by_patch.get('classes-aoti-desc-code', '')[12:16] != '0005':
        problems.append('new_class: game_patch classes-aoti-name-bound and -desc-code must reach job 15 (its name and its description)')
except (KeyError, TypeError) as e:
    problems.append('new_class: bad or missing row (%r)' % e)
class_levels = load('class_levels.json')['rows']
for job in {r['job'] for r in load('class_stats.json')['rows']} | set(range(15)):      # added 2026-12-22: jobs 0-14 always (AOTI's 15 classes)
    for which, mine in _level_sets([r for r in class_levels if r['job'] == job], 'class_level'):      # both sets (levels.json level_rules)
        if [r['class_level'] for r in mine] != list(range(1, len(mine) + 1)) or not mine or mine[0]['points'] != 0:
            problems.append('class_levels (%s) / job %d: needs levels 1, 2, ... from 0 points' % (which, job))
        if any(b['points'] <= a['points'] for a, b in zip(mine, mine[1:])):
            problems.append('class_levels (%s) / job %d: points must rise level by level' % (which, job))
        if len(mine) > 30 or any(r['points'] > 0xFFFF for r in mine):
            problems.append('class_levels (%s) / job %d: at most 30 class levels (the levels-aoti-* clamps) and points under 65536 (a u16 in the character block)' % (which, job))
for r in class_levels:
    if len(r['stat_rates']) != 8 or len(r['race_rates']) != 4:
        problems.append('class_levels / %s: needs 8 stat rates and 4 race rates' % r['id'])
groups = {r['group'].lower().replace(' ', '-') for r in load('missions.json')['rows']}
for r in load('mission_rewards.json')['rows']:
    if r['rank'] not in ranks:
        problems.append('mission_rewards / %s / rank: "%s" is not a rank_times row' % (r['id'], r['rank']))
    if r['mission'] not in groups:
        problems.append('mission_rewards / %s / mission: "%s" is not a missions group' % (r['id'], r['mission']))
    if len(r['item']) != 8:
        problems.append('mission_rewards / %s / item: needs 8 hex digits' % r['id'])

shops = load('shops.json')
check_columns(shops, 'shops')
shop_items = load('shop_items.json')
check_columns(shop_items, 'shop_items')
shop_ids = {r['id'] for r in shops['rows']}
npc_models = load('npc_models.json')
check_columns(npc_models, 'npc_models')
npc_model_ids = {r['model'] for r in npc_models['rows']}
for r in npc_models['rows']:
    if not (isinstance(r.get('model'), int) and 0 <= r['model'] < 0x10000) or not str(r.get('file', '')).startswith('ob_%03d' % r.get('model', -1)):
        problems.append('npc_models / %s: model a u16 and file ob_<model>_..' % r['id'])
item_values = load('item_values.json')
check_columns(item_values, 'item_values')
worth = {r['item'] for r in item_values['rows']}
detail_codes = {r['item'] for r in load('item_details.json')['rows']}
zone_ids = {r['id'] for r in load('zones.json')['rows']}
catalog = load('item_catalog.json')
check_columns(catalog, 'item_catalog')
detail_codes = {r['item'] for r in load('item_details.json')['rows']}
for r in catalog['rows']:
    if r['item'] not in detail_codes:
        problems.append('item_catalog / %s: no item_details row, so it would not work if copied into a shop' % r['id'])
    if ' - ' not in r['folder'] or len(r['folder']) > 60:
        problems.append('item_catalog / %s / folder: "<kind> - <sub-kind>", at most 60 characters' % r['id'])
for r in shops['rows']:
    if r['place'] not in zone_ids:
        problems.append('shops / %s / place: "%s" is not a zones row' % (r['id'], r['place']))
    for c, n in (('pos', 3), ('at', 3), ('camera', 12)):
        if not (isinstance(r.get(c), list) and len(r[c]) == n):
            problems.append('shops / %s / %s: needs %d numbers' % (r['id'], c, n))
    if not 0 <= r['clerk'] <= 9:
        problems.append('shops / %s / clerk: the game has greetings 0-9' % r['id'])
    if r['model'] not in npc_model_ids:
        problems.append('shops / %s / model: %s is not an npc_models row' % (r['id'], r['model']))
    if r['radius'] <= 0:
        problems.append('shops / %s / radius: must be above 0' % r['id'])
    if r.get('menu') not in (0, 5, 6, 7, 8, 9, 14):
        problems.append('shops / %s / menu: 0 buy and sell, 5 grinding, 6-9 clothes and parts, 14 Lumilass' % r['id'])
    if not (isinstance(r['heading'], list) and len(r['heading']) == 2 and all(isinstance(x, int) for x in r['heading']) and 0 <= r['heading'][1] <= 18) or r.get('menu') == 0 and r['heading'][0] not in (0, 1, 2, 3, 4, 10, 11, 13):
        problems.append('shops / %s / heading: [window title 0-4, 10, 11 or 13, shop name 0-18]' % r['id'])
    items = [i for i in shop_items['rows'] if i['counter'] == r['id']]
    if r.get('menu') == 0 and (not items or len(items) > 255):
        problems.append('shops / %s: %d items (1 to 255 fit the list)' % (r['id'], len(items)))
    if r.get('menu') != 0 and items:
        problems.append('shops / %s: menu %s has no item list, but %d shop_items rows name it' % (r['id'], r.get('menu'), len(items)))
for r in shop_items['rows']:
    if r['counter'] not in shop_ids:
        problems.append('shop_items / %s / counter: "%s" is not a shops row' % (r['id'], r['counter']))
    if r['item'] not in detail_codes:
        problems.append('shop_items / %s / item: no item_details row (run tools/item_details.py)' % r['id'])
    if r['price'] <= 0:
        problems.append('shop_items / %s / price: must be above 0' % r['id'])
    if r['item'][:6] + '%02x' % (int(r['item'][6:], 16) & 0x3F) not in worth:
        problems.append('shop_items / %s / item: no item_values row, the game would not let it be sold back' % r['id'])
    if len(r['name']) > 23:
        problems.append('shop_items / %s / name: longer than the 23 characters the game holds' % r['id'])

rd = load('room_data.json')
check_columns(rd, 'room_data')
for r in rd['rows']:
    if r['fill'] not in ('owner-name', 'ff', 'zero', 'mag-name', 'mag-flag', 'mag-text', 'capacity', 'stored-count', 'stored-items', 'mag-meseta', 'mag-form', 'mag-level', 'mag-stats', 'mag-boards', 'room-goods'):
        problems.append('room_data / %s / fill: %s' % (r['id'], r['fill']))
    if r['packet'] not in ('1327', '130A'):
        problems.append('room_data / %s / packet: %s' % (r['id'], r['packet']))
    if r['fill'] == 'stored-items':
        if r['packet'] != '130A' or r['off'] != 0x1E78 or r['size'] != 0x20 + 0x48:
            problems.append('room_data / %s: the stored items start at 130A +0x1E78, 0x20 + 0x48 bytes each' % r['id'])
    elif r['off'] < 0x34 or r['off'] + r['size'] > {'1327': 0x980, '130A': 0x1E78}.get(r['packet'], 0):
        problems.append('room_data / %s / off: outside the tail of %s' % (r['id'], r['packet']))
if [r['fill'] for r in rd['rows']].count('stored-items') != 1 or [r['fill'] for r in rd['rows']].count('stored-count') != 1:
    problems.append('room_data: one stored-count row and one stored-items row')
# Your Room's goods (added 2026-12-22): 1327 +0x84, 32 slot bytes, and the place / take back packets (Lobby.RoomGood)
if [(r['packet'], r['off'], r['size']) for r in rd['rows'] if r['fill'] == 'room-goods'] != [('1327', 0x84, 32)]:
    problems.append('room_data: one room-goods row, 1327 +0x84, 32 bytes')
for need in ('130B', '130C'):
    if need not in {r['cmd'] for r in packets['rows']}:
        problems.append('room_data: packets.json has no %s row (room goods)' % need)

# The mag's Talk (0.6.213): Your Room's EVENT.p_robo, its topics and the windows they fit in
mtk = load('mag_talk.json')
check_columns(mtk, 'mag_talk')


def window_text_ok(text, where, lines=3, width=34):
    if not isinstance(text, str) or not text.strip():
        problems.append('%s: empty' % where)
        return
    parts = text.split('\n')
    if len(parts) > lines or any(len(p) > width for p in parts):
        problems.append('%s: at most %d lines of %d characters' % (where, lines, width))


if mtk.get('event') != 'EVENT.p_robo':
    problems.append('mag_talk: event must be EVENT.p_robo (the name 82307570 asks for)')
window_text_ok(mtk.get('greeting'), 'mag_talk: greeting')
window_text_ok(mtk.get('question'), 'mag_talk: question', 2)
window_text_ok(mtk.get('leave_label'), 'mag_talk: leave_label', 1, 24)
if not 1 <= len(mtk['rows']) <= 7:
    problems.append('mag_talk: 1 to 7 topics (the choice window takes 8 with leave_label)')
if len({r['id'] for r in mtk['rows']}) != len(mtk['rows']):
    problems.append('mag_talk: a topic id listed twice')
for r in mtk['rows']:
    window_text_ok(r.get('label'), 'mag_talk / %s / label' % r['id'], 1, 24)
    if not isinstance(r.get('pages'), list) or not r['pages']:
        problems.append('mag_talk / %s / pages: a list of at least one window' % r['id'])
    else:
        for i, p in enumerate(r['pages']):
            window_text_ok(p, 'mag_talk / %s / pages %d' % (r['id'], i + 1))

# The Vision phone of Your Room (added 2026-12-24): its news as the packets hold them, its Help windows, its answers and the object itself
vph = load('vision_phone.json')
check_columns(vph, 'vision_phone')
if vph.get('event') != 'EVENT.p_robo_talk':
    problems.append('vision_phone: event must be EVENT.p_robo_talk (the name 82307570 asks for when Help is picked)')
if not isinstance(vph.get('help'), list) or not vph['help']:
    problems.append('vision_phone / help: a list of at least one window')
else:
    for i, p in enumerate(vph['help']):
        window_text_ok(p, 'vision_phone / help %d' % (i + 1))
if not 1 <= len(vph['rows']) <= 24 or len({r['id'] for r in vph['rows']}) != len(vph['rows']):
    problems.append('vision_phone: 1 to 24 news, each id once')
for r in vph['rows']:
    window_text_ok(r.get('title'), 'vision_phone / %s / title' % r['id'], 1, 15)
    window_text_ok(r.get('sender'), 'vision_phone / %s / sender' % r['id'], 1, 31)
    window_text_ok(r.get('text'), 'vision_phone / %s / text' % r['id'], 11, 43)
    if not re.fullmatch('20[0-9][0-9]-(0[1-9]|1[0-2])-(0[1-9]|[12][0-9]|3[01])', str(r.get('date'))):
        problems.append('vision_phone / %s / date: YYYY-MM-DD' % r['id'])
for need in ('phone-log', 'phone-news', 'phone-news-read'):
    if [r['does'] for r in load('mag_storage.json')['rows']].count(need) != 1:
        problems.append('vision_phone: mag_storage.json has exactly one %s row' % need)
for need in ('0234', '0235', '1304', '1326', '1313', '1314', '1316', '1317', '1320', '1321'):
    if need not in {r['cmd'] for r in packets['rows']}:
        problems.append('vision_phone: packets.json has no %s row' % need)

# Your Room's mag storage (0.6.205): every 130D kind the server answers, the database and its size
import jukebox_patch
_jb = load('jukebox.json')
check_columns(_jb, 'jukebox')
if [r['slot'] for r in _jb['rows']] != list(range(len(_jb['rows']))) or not 32 <= len(_jb['rows']) < _jb['slots'] <= 128:
    problems.append('jukebox: one row for each slot from 0 up, in order and without gaps, fewer than slots (at most 128: the rows of the list window)')
if len({r['file'] for r in _jb['rows']}) != len(_jb['rows']):
    problems.append('jukebox: a file has two slots')
_songs = next(f for r in load('packets.json')['rows'] if r['id'] == 'jukebox-songs' for f in r['fields'] if f['name'] == 'Songs')
if not _jb['slots'] == _songs['len'] == load('mag_storage.json')['jukebox_songs']:
    problems.append('jukebox / slots: packets.json jukebox-songs and mag_storage.json jukebox_songs hold as many flags')
_moved = [(int(r['address'], 16), int(r['address'], 16) + patch_check.written(r)) for r in gp['rows'] if patch_check.written(r)]
for r in _jb['rows']:
    if not r['file'].endswith('.adx') or not r['file'].isascii() or len(r['file']) > 31:
        problems.append('jukebox / %s / file: an .adx file name (31 letters at most, as the player compares them)' % r['id'])
    if r['game_line'] == 'none' and (not r['title'] or len(r['title']) > jukebox_patch.MAX_TITLE or not r['title'].isascii()):
        problems.append('jukebox / %s / title: ASCII, %d at most' % (r['id'], jukebox_patch.MAX_TITLE))
    if r['game_line'] != 'none' and not 0 <= r['game_line'] <= 26:
        problems.append('jukebox / %s / game_line: 0-26 (MyRoomText group 26), or none for our title' % r['id'])
    if r['name_at'] != 'none':
        _at = int(r['name_at'], 16)
        if any(a < _at + len(r['file']) + 1 and _at < e for a, e in _moved):
            problems.append('jukebox / %s / name_at: another patch row writes there' % r['id'])
        if os.path.exists(pe):
            with open(pe, 'rb') as _f:
                _f.seek(_at - 0x82000000)
                if _f.read(len(r['file']) + 1) != r['file'].encode() + b'\0':
                    problems.append('jukebox / %s / name_at: the game has another text there' % r['id'])
try:
    for _on in (False, True):       # with and without the key for the scrambled songs
        _jr = jukebox_patch.rows(dict(_jb, unlock_scrambled=_on))
        problems += patch_check.problems(_jr, patch_check.image(), 'jukebox')
    if len(_jr[0]['value']) // 2 > int(_jb['size'], 16):
        problems.append('jukebox: the code, titles and names outgrow their room')
    for r in _jr:
        _a, _e = int(r['address'], 16), int(r['address'], 16) + patch_check.written(r)
        if any(a < _e and _a < e for a, e in _moved):
            problems.append('jukebox / %s: game_patch.json writes there too' % r['id'])
    import subprocess
    _t = subprocess.run([sys.executable, '-X', 'utf8', os.path.join(ROOT, 'tools', 'jukebox_patch_test.py')], capture_output=True, text=True, encoding='utf-8')
    if _t.returncode:
        problems.append('jukebox: jukebox_patch_test.py failed: ' + (_t.stdout + _t.stderr).strip()[-200:])
except (SystemExit, KeyError, ValueError, TypeError) as e:
    problems.append('jukebox: the patch does not build (%s)' % e)
if not (0 <= load('exits.json').get('leave_notice_ms', -1) <= 5000):
    problems.append('exits: leave_notice_ms 0-5000')
shx = load('shop_items.json')
_sy = load('synthesis.json')
_rows = {e['row'] for e in _sy.get('element_rows', [])}
if not _rows or any(not (1 <= e['element'] <= 6) or sum(c['weight'] for c in e['chances']) != 100 for e in _sy['element_rows']):
    problems.append('synthesis: element_rows, each an element 1-6 with chances adding up to 100')
for r in _sy['rows']:
    for o in r['outputs']:
        if o['element'] and o['element'] not in _rows:
            problems.append('synthesis / %s / outputs: element row %d is not in element_rows' % (r['id'], o['element']))
for i in shx.get('add_to_existing', []):
    if i not in {r['id'] for r in shx['rows']}:
        problems.append('shop_items: add_to_existing %s is no row' % i)
syx = load('synthesis.json')
check_columns(syx, 'synthesis')
for r in syx['rows']:
    if len(r['materials']) != 4 or any(m['how'] not in (0, 1, 2) or (m['how'] and (len(m['item']) != 8 or m['count'] < 1)) for m in r['materials']):
        problems.append('synthesis / %s / materials: four, each how 0-2 with an item and a count' % r['id'])
    if not r['board'].startswith('0d') or len(r['product']) != 8:
        problems.append('synthesis / %s / board or product' % r['id'])
for r in syx['rows']:
    if not r.get('outputs') or r['outputs'][0]['product'] != r['product'] or any(not o['name'] or not (1 <= o['minutes'] < 0x1734) for o in r['outputs']):
        problems.append('synthesis / %s / outputs: the first is the product; each named, minutes 1-5939' % r['id'])
    if any(m['how'] and not m.get('choices') for m in r['materials']):
        problems.append('synthesis / %s / materials: a used slot with no choices' % r['id'])
_boards_had = {r['item'] for n in ('shop_items', 'enemy_drops') for r in load(n + '.json')['rows']} | {o['product'] for r in syx['rows'] for o in r['outputs']}      # added 2026-12-26: a board must not ask for less than Sega's do, nor for what nobody can get
for r in syx['rows']:
    _uses = sum(m['how'] != 0 for m in r['materials']); _least = {1: 4, 2: 4, 3: 4, 4: 3, 10: 4, 11: 4, 12: 4}.get(int(r['board'][2:4], 16), 1)
    if _uses < _least:
        problems.append('synthesis / %s / materials: %d used, boards of this kind ask for %d (tools/aoti_boards.py sheets)' % (r['id'], _uses, _least))
    if r['board'] in syx.get('first_material_only_before', []) and any(c['item'] not in _boards_had for m in r['materials'] for c in m['choices']):
        problems.append('synthesis / %s / materials: one that no shop sells, no creature drops and no board makes' % r['id'])
if not set(syx.get('first_material_only_before', ['?'])) <= {r['board'] for r in syx['rows']}:
    problems.append('synthesis: first_material_only_before names a board that has no row')
if len({r['board'] for r in syx['rows']}) != len(syx['rows']):
    problems.append('synthesis: a board listed twice')
if not (0 <= syx.get('level_speed_percent', -1) <= 100 and 0 <= syx.get('level_speed_max_percent', -1) < 100):
    problems.append('synthesis: level_speed_percent 0-100 and level_speed_max_percent 0-99')
for r in syx['rows']:
    if not (1 <= r['minutes'] < 0x1734):
        problems.append('synthesis / %s / minutes: 1 to 5939 (the game keeps at most 99 hours)' % r['id'])
if not isinstance(syx.get('boards_kept'), bool) or not isinstance(syx.get('board_stack'), bool) or not isinstance(syx.get('make_at_once'), bool) or not (1 <= syx.get('board_stack_max', 0) <= 999):
    problems.append('synthesis: boards_kept, board_stack and make_at_once true or false, board_stack_max 1-999')
for k in ('select_kind', 'material_kind', 'make_kinds', 'select_reply_kinds', 'material_reply_kind', 'success_percent', 'start_kind', 'start_reply_kind', 'take_kind', 'take_reply_kind', 'cancel_kind', 'cancel_reply_kind', 'item_cmd_kind'):
    if k not in syx:
        problems.append('synthesis: %s' % k)
msx = load('mag_storage.json')
check_columns(msx, 'mag_storage')
for r in msx['rows']:
    if r['does'] not in ('ready', 'take', 'resend', 'meseta-in', 'meseta-out', 'feed-ready', 'synth-data', 'synth-take', 'jukebox-open', 'jukebox-play', 'phone-log', 'phone-news', 'phone-news-read', 'shop-visitors', 'shop-take', 'shop-open', 'none'):
        problems.append('mag_storage / %s / does: %s' % (r['id'], r['does']))
    if not isinstance(r['kind'], int) or not 0 <= r['kind'] < 0x100:
        problems.append('mag_storage / %s / kind: a whole number 0-255' % r['id'])
if len({r['kind'] for r in msx['rows']}) != len(msx['rows']):
    problems.append('mag_storage: a kind listed twice')
if not str(msx.get('database', '')).startswith('-') or not isinstance(msx.get('capacity'), int) or msx['capacity'] < 1 or not isinstance(msx.get('ready_kind'), int):
    problems.append('mag_storage: database (a "-Name" suffix), capacity and ready_kind')
for k in ('mag_doc', 'storage_field', 'meseta_field', 'old_database', 'old_feeds_database', 'old_shared_database'):
    if not str(msx.get(k, '')).strip() or '$' in str(msx.get(k, '')) or (k.endswith('_field') and '.' in str(msx.get(k, ''))):
        problems.append('mag_storage: %s' % k)
if msx.get('storage_field') == msx.get('meseta_field') or {msx.get('storage_field'), msx.get('meseta_field')} & {'_id', 'level', 'form'}:
    problems.append('mag_storage: storage_field and meseta_field, two different fields of the mag file (not _id, level, form)')
if not str(msx.get('feeds_collection', '')).startswith('_'):
    problems.append('mag_storage: feeds_collection starts with _ so no character name is the same')
if not isinstance(msx.get('ready_delay_ms'), int) or not 0 <= msx['ready_delay_ms'] <= 5000:
    problems.append('mag_storage: ready_delay_ms, a whole number of ms from 0 to 5000')
if not isinstance(msx.get('meseta_max'), int) or msx['meseta_max'] < 1:
    problems.append('mag_storage: meseta_max')
for need in ('meseta-in', 'meseta-out'):
    if [r['does'] for r in msx['rows']].count(need) != 1:
        problems.append('mag_storage: exactly one %s row' % need)
if [r['fill'] for r in rd['rows']].count('mag-meseta') != 1:
    problems.append('room_data: one mag-meseta row (1327 +0x80)')
for k in ('feed_kind', 'feed_ready_kind', 'level_max', 'stat_max'):
    if not isinstance(msx.get(k), int) or msx[k] < 0:
        problems.append('mag_storage: %s, a whole number' % k)
for k in ('feeds_collection',):
    if not str(msx.get(k, '')).strip():
        problems.append('mag_storage: %s' % k)
if not msx.get('boards_field') or msx.get('board_slots') != 32 or msx.get('material_slots') != 4 or not msx.get('insert_board_kinds') or not msx.get('boards_about') or [r['does'] for r in msx['rows']].count('synth-data') != 1:
    problems.append('mag_storage: boards_field, board_slots 32 (the game\'s), material_slots 4, insert_board_kinds, boards_about and one synth-data row')
if [r['does'] for r in msx['rows']].count('feed-ready') != 1:
    problems.append('mag_storage: exactly one feed-ready row')
for need in ('mag-form', 'mag-level', 'mag-stats'):
    if [r['fill'] for r in rd['rows']].count(need) != 1:
        problems.append('room_data: one %s row' % need)
if '1312' not in {r['cmd'] for r in packets['rows']}:
    problems.append('mag_storage: packets.json has no 1312 row (the feed result)')
if not msx.get('partner_cards_collection') or not msx.get('partner_cards_doc') or not msx.get('partner_cards_about') or any(c in msx.get('partner_cards_collection', '') for c in '$.'):
    problems.append('mag_storage / partner_cards_collection, partner_cards_doc: a collection name (no $ or .) and a document id, with partner_cards_about')
mf = load('mag_feeds.json')
check_columns(mf, 'mag_feeds')
for r in mf['rows']:
    if not all(c in '0123456789abcdef' for c in r['prefix']) or len(r['prefix']) > 8:
        problems.append('mag_feeds / %s / prefix: hex digits of an item code' % r['id'])
    for st in ('stat1', 'stat2', 'stat3', 'stat4', 'stat5'):
        if not isinstance(r[st], int) or not 0 <= r[st] <= 1000:
            problems.append('mag_feeds / %s / %s: a whole number 0-1000' % (r['id'], st))
if len({r['prefix'] for r in mf['rows']}) != len(mf['rows']):
    problems.append('mag_feeds: a prefix listed twice')
if '' not in {r['prefix'] for r in mf['rows']}:
    problems.append("mag_feeds: a row with prefix '' (everything else)")
for r in mf.get('old_seed', []):
    if not all(k in r for k in ('id', 'prefix', 'name', 'stat1', 'stat2', 'stat3', 'stat4', 'stat5')):
        problems.append('mag_feeds / old_seed / %s: needs id, prefix, name, stat1-5' % r.get('id'))
smt = load('speed_meter.json')
check_columns(smt, 'speed_meter')
smv = {r['id']: r['value'] for r in smt['rows']}
for k, lo_, hi_ in (('enabled', 0, 1), ('read_ms', 20, 2000), ('smooth_samples', 2, 50), ('left_px', 0, 2000), ('bottom_px', 0, 2000), ('font_size', 6, 72), ('units_per_meter', 0.01, 1000), ('max_mps', 1, 1000), ('opacity', 0.1, 1)):
    if not isinstance(smv.get(k), (int, float)) or not lo_ <= smv[k] <= hi_:
        problems.append('speed_meter / %s: a number %s to %s' % (k, lo_, hi_))
for k in ('back_color', 'text_color'):
    if not re.match(r'^#[0-9A-Fa-f]{6}$', str(smv.get(k, ''))):
        problems.append('speed_meter / %s: a colour like #5A5A5A' % k)
for k in ('player_address', 'position_offset'):
    if not re.match(r'^0x[0-9A-Fa-f]+$', str(smv.get(k, ''))):
        problems.append('speed_meter / %s: a hex address' % k)
if '{0' not in str(smv.get('text_format', '')):
    problems.append('speed_meter / text_format: needs {0} for the speed')
_xr = load('xenia_api.json')['rows']
_star = [k for k, r in enumerate(_xr) if r['path'] == '*']
if _star and any(r['path'] != '*' for r in _xr[_star[0]:]):
    problems.append('xenia_api: a route after a catch-all (*) route is never reached (the first match wins): %s' % [r['id'] for r in _xr[_star[0]:] if r['path'] != '*'])
lut = load('launcher_update.json')
check_columns(lut, 'launcher_update')
luv = {r['id']: r['value'] for r in lut['rows']}
if luv.get('enabled') not in (0, 1):
    problems.append('launcher_update / enabled: 0 or 1')
if not re.match(r'^https?://[^/ ]+/(.*/)?$', str(luv.get('base_url', ''))):
    problems.append('launcher_update / base_url: a web address ending in / (spaces written %20)')
if luv.get('enabled') and not re.match(r'^[0-9a-f]{500,}$', str(luv.get('public_key_n', ''))):
    problems.append('launcher_update / public_key_n: empty or short; run tools/update_sign.py keygen')
if not isinstance(luv.get('timeout_seconds'), int) or not 2 <= luv['timeout_seconds'] <= 300:
    problems.append('launcher_update / timeout_seconds: 2 to 300')
csh = load('content_share.json')
check_columns(csh, 'content_share')
for r in csh['rows']:
    if r['value'] not in (0, 1):
        problems.append('content_share / %s / value: 0 or 1' % r['id'])
    # a DATA file may sit in a sub-folder of DATA, written with / (Object/xf_obj_npc.afs, added 2026-12-22): no .., no absolute path, not in a backup folder
    _csparts = str(r['file']).split('/')
    if r['id'] != 'enabled' and (r['place'] not in ('DATA', 'patches') or any(c in r['file'] for c in '\\:') or '..' in r['file']
                                 or (len(_csparts) > 1 and r['place'] != 'DATA') or any(not p_.strip() or p_ in ('.', '..') for p_ in _csparts)
                                 or any(p_.lower().endswith(' backup') for p_ in _csparts[:-1])):
        problems.append('content_share / %s: place DATA or patches, file a bare file name (DATA: or a sub-folder path like Object/xf_obj_npc.afs, no .. and not in a backup folder)' % r['id'])
if len({r['file'].lower() for r in csh['rows']}) != len(csh['rows']):
    problems.append('content_share: a file listed twice')
mev = load('mag_evolution.json')
check_columns(mev, 'mag_evolution')
reach = {0}
for r in mev['rows']:
    if not isinstance(r['form'], int) or not 0 < r['form'] < 0x29:
        problems.append('mag_evolution / %s / form: 1 to 40 (the game draws forms below 0x29)' % r['id'])
    if not r['from'] or any(f not in reach for f in r['from']):
        problems.append('mag_evolution / %s / from: forms reached by an earlier row (or 0, the first form)' % r['id'])
    if r['lead'] not in ('any', 'weapon', 'striking', 'ranged', 'technic', 'armor'):
        problems.append('mag_evolution / %s / lead: any, weapon, striking, ranged, technic or armor' % r['id'])
    if r['armor'] not in ('any', 'lead'):
        problems.append('mag_evolution / %s / armor: any or lead' % r['id'])
    if not isinstance(r['level'], int) or not 1 <= r['level'] <= msx['level_max']:
        problems.append('mag_evolution / %s / level: 1 to level_max' % r['id'])
    if not isinstance(r['combat_at_least'], int) or not 0 <= r['combat_at_least'] <= msx['stat_max']:
        problems.append('mag_evolution / %s / combat_at_least: 0 to stat_max' % r['id'])
    if r['partner'] != (8 <= r['form'] <= 12 or 16 <= r['form'] <= 40):
        problems.append('mag_evolution / %s / partner: the game makes forms 8-12 and 16-40 combat models (82365BC8)' % r['id'])
    if not r.get('text'):
        problems.append('mag_evolution / %s / text: the game description (MyRoomText 24)' % r['id'])
    reach.add(r['form'])
_card = mev.get('card') or {}
if not re.match(r'^0x[0-9A-Fa-f]{8}$', str(_card.get('gid_base', ''))) or int(_card['gid_base'], 16) & 0xFFFFFF:
    problems.append('mag_evolution / card / gid_base: 0x and 8 hex digits, its low 24 bits 0')
if _card.get('race') not in (0, 1, 2, 3) or _card.get('sex') not in (0, 1) or not _card.get('comment') or not _card.get('about'):
    problems.append('mag_evolution / card: race 0-3, sex 0-1, a comment and about')
_mp = mev.get('party') or {}
if _mp.get('npc_id') != 0x2A or _mp.get('slot_kind') not in (2, 3) or _mp.get('online') not in (0, 1) or not re.match(r'^0x[0-9A-Fa-f]{8}$', str(_mp.get('slot_head', ''))) or not _mp.get('about'):
    problems.append('mag_evolution / party: npc_id 42 (the mag: ids below 42 take a story character name, 82208B40), slot_kind 2-3, online 0-1, slot_head 0x and 8 hex digits, about')
if _mp.get('create_syscall') != 183 or _mp.get('team_syscall') != 186 or _mp.get('team_slot') not in range(1, 6) or not isinstance(_mp.get('beside'), (int, float)) or _mp['beside'] < 0 or not _mp.get('beside_about') or not _mp.get('mission_about'):
    problems.append('mag_evolution / party: create_syscall 183 (apc.create), team_syscall 186 (apc.team_into), team_slot 1-5, beside 0 or more with beside_about, mission_about')
_codes = {str(r.get("item", "")).lower() for r in catalog["rows"]}
if not _mp.get("kit") or not _mp.get("kit_about") or len(_mp["kit"]) > 60 or sum(1 for k in _mp["kit"] if k.get("worn")) > 1 \
        or any(str(k.get("item", "")).lower() not in _codes or not k.get("name") or not isinstance(k.get("count"), int) or not 1 <= k["count"] <= 99
               or not isinstance(k.get("worn"), bool) or (k["worn"] and not str(k["item"]).startswith("01")) for k in _mp["kit"]):
    problems.append("mag_evolution / party / kit: rows {item (in item_catalog), name, count 1-99, worn (one weapon at most, an 01 code)}, at most 60, and kit_about")
if not isinstance(_mp.get('swing_reach'), (int, float)) or not 10 <= _mp['swing_reach'] <= 300 or not isinstance(_mp.get('swing_seen_seconds'), int) or not 1 <= _mp['swing_seen_seconds'] <= 120 or not isinstance(_mp.get('swing_min_ms'), int) or not 50 <= _mp['swing_min_ms'] <= 5000 or not _mp.get('swing_about') or not isinstance(_mp.get('swing_spawn_area'), bool):
    problems.append("mag_evolution / party / swing: swing_reach 10-300, swing_seen_seconds 1-120, swing_min_ms 50-5000, swing_spawn_area true or false, and swing_about")
# the mag in its own form (added 2026-12-22): one row per combat form, the beta's partner npc 42-71 (Chara/Param/Item_p01-p30) in order, a kit the server has numbers for
_combat_forms = list(range(8, 13)) + list(range(16, 41))
_detail_lower = {c.lower() for c in detail_codes}
_pf = _mp.get('forms') or []
if not _mp.get('forms_about') or not _mp.get('others_about') or [f.get('form') for f in _pf] != _combat_forms \
        or any(f.get('npc') != 42 + i or f.get('chara') != 'Chara_p%02d' % (i + 1) or not re.match(r'^0x13[0-9A-Fa-f]{2}$', str(f.get('part', ''))) or f.get('build') not in range(256)
               or not f.get('kit') or len(f['kit']) > 60 or sum(1 for k in f['kit'] if k.get('worn')) != 1
               or any(str(k.get('item', '')).lower() not in _detail_lower or not k.get('name') or not isinstance(k.get('count'), int) or not 1 <= k['count'] <= 99
                      or not isinstance(k.get('worn'), bool) or (k['worn'] and not str(k['item']).startswith('01')) for k in f['kit']) for i, f in enumerate(_pf)):
    problems.append("mag_evolution / party / forms: forms 8-12 and 16-40 in order, npc 42-71 and chara Chara_p01-p30 in order, part 0x13xx, build 0-255, a kit {item (in item_details), name, count 1-99, worn} with one worn 01 weapon; forms_about, others_about")
_ch = load('photon_chargers.json')      # added 2026-12-24
if len(_ch['star_prices']) != 12 or any(not isinstance(x, (int, float)) or not 0 <= x <= 1000 for x in _ch['star_prices']):
    problems.append('photon_chargers / star_prices: 12 numbers, 0 to 1000 (1A04 carries one for each number of stars)')
# the story partners' own weapons (added 2026-12-24): each in the game, the first in hand and the same as weapon, at most one with technics
for _p in load('story_partners.json')['people']:
    _k = _p.get('kit') or []
    if not _k or len(_k) > 6 or any(str(k.get('item', '')).lower() not in _detail_lower or not str(k['item']).startswith('01') or not k.get('name') for k in _k) \
       or [bool(k.get('worn')) for k in _k] != [True] + [False] * (len(_k) - 1) or _k[0]['item'].lower() != _p['weapon'].lower() or sum('links' in k for k in _k) > 1:
        problems.append('story_partners / people / %s / kit: 1 to 6 weapons (01......, in item_details) with names, the first worn and the same as weapon, one technic weapon at most' % _p['name'])
# a rod's or wand's technics (added 2026-12-22): links on one technic weapon of the kit, in hand or not (they change weapons since 2026-12-24), 8 hex bytes, each button's (number (element - 1) x 10 + kind + 1 of a technic row, level - 1 below 30) or (0, 0)
_tech_numbers = {(r['family'] - 1) * 10 + r['kind'] + 1 for r in load('photon_arts.json')['rows'] if r.get('category') == 'technic'}
def _links_ok(k):
    if 'links' not in k: return True
    if str(k.get('item', ''))[2:4] not in ('18', '19') or not re.match(r'^[0-9a-f]{16}$', str(k['links'])): return False
    b = bytes.fromhex(k['links'])
    return any(b) and all((b[i] == 0 and b[i + 1] == 0) or (b[i] in _tech_numbers and b[i + 1] < 30) for i in range(0, 8, 2))
if any(not _links_ok(k) for f in _pf for k in f.get('kit') or []) or any(sum('links' in k for k in f.get('kit') or []) > 1 for f in _pf) or (any('links' in k for f in _pf for k in f.get('kit') or []) and not _mp.get('links_about')):
    problems.append("mag_evolution / party / forms / kit: links on one rod or wand of the kit, 16 hex digits, each button a technic's number ((element - 1) x 10 + kind + 1, photon_arts) and its level - 1 (below 30), or 0000; and links_about")
if not isinstance(_mp.get('shot_reach'), (int, float)) or not 10 <= _mp['shot_reach'] <= 1000 or not _mp.get('shot_about'):
    problems.append("mag_evolution / party: shot_reach 10-1000 and shot_about")
import base64 as _b64
try:
    _look = _b64.b64decode(_mp.get('look', ''))
except Exception:
    _look = b''
if _mp.get('apc_flag_at') != 0x14 or _mp.get('apc_npc_at') != 0x16 or not _mp.get('object_ids') or any(not 1 <= x <= 5 for x in _mp['object_ids']) \
        or len(_look) != 0x114 or _look[0x40] != 2 or _look[0x41] != 1 or not _mp.get('look_about'):
    problems.append('mag_evolution / party: apc_flag_at 0x14 and apc_npc_at 0x16 (0201 +0x40/+0x42, 82165570), object_ids within 1-5 (8231A420), look = a 0x114-byte CAST female block (base64), look_about')
missing = set(range(1, 0x29)) - reach
if missing:
    problems.append('mag_evolution: forms no row reaches: %s' % sorted(missing))
if [r['does'] for r in msx['rows']].count('take') != 1:
    problems.append('mag_storage: exactly one take row')
for need in ('130D', '130E', '130F'):
    if need not in {r['cmd'] for r in packets['rows']}:
        problems.append('mag_storage: packets.json has no %s row' % need)

ps = load('player_stats.json')
check_columns(ps, 'player_stats')
for r in ps['rows']:
    if r['type'] not in TYPES:
        problems.append('player_stats / %s / type: %s' % (r['id'], r['type']))
    if r['off'] + TYPES.get(r['type'], 0) > 0x110:
        problems.append('player_stats / %s / off: outside the 0x110-byte stat table' % r['id'])

# laser fences: every cell filled, models the corridors have, a key the game's table knows, a free switch, one id a place
lf = load('laser_fences.json')
seen = set()
for r in lf['rows']:
    for c in lf['columns']:
        if r.get(c) in (None, ''):
            problems.append('laser_fences / %s / %s: empty' % (r.get('id'), c))
    if not (0 <= r.get('model', -1) <= 49 and 0 <= r.get('wall', -1) <= 49 and 0 <= r.get('terminal_model', -1) <= 9):
        problems.append('laser_fences / %s: model 0-49, wall 0-49, terminal_model 0-9' % r.get('id'))
    if not 0 <= r.get('key', -1) <= 12:
        problems.append('laser_fences / %s / key: a kind of the key table (0-12)' % r.get('id'))
    if not 48 <= r.get('flag', 0) <= 63:
        problems.append('laser_fences / %s / flag: 48-63' % r.get('id'))
    if (r.get('place'), r.get('flag')) in seen:
        problems.append('laser_fences / %s / flag: two fences of %s share it' % (r.get('id'), r.get('place')))
    seen.add((r.get('place'), r.get('flag')))
    if r.get('place') not in {z['id'] for z in load('zones.json')['rows']}:
        problems.append('laser_fences / %s / place: %s is no zone' % (r.get('id'), r.get('place')))

# the DLC importer (dlcimporter/, built in): every cell filled, a status it knows, one out folder a source, each inside DATA
dlc = load('dlc_import.json')
for part, key, cols in (('sources', 'id', ('id', 'name', 'platform', 'disc_id', 'input', 'archive', 'movies', 'out', 'status', 'source')),
                        ('formats', 'ext', ('ext', 'platform', 'kind', 'action', 'result', 'status'))):
    for r in dlc[part]:
        for c in cols:
            if r.get(c) in (None, ''):
                problems.append('dlc_import / %s / %s / %s: empty' % (part, r.get(key), c))
        if r.get('status') not in (('imports', 'later') if part == 'sources' else ('done', 'later')):
            problems.append('dlc_import / %s / %s / status: %s' % (part, r.get(key), r.get('status')))
outs = [r['out'] for r in dlc['sources']]
for o in set(outs):
    if outs.count(o) > 1 or '/' in o or chr(92) in o or '..' in o:
        problems.append('dlc_import / sources / out: %s (one folder of its own a source, inside DATA)' % o)
# renumbered maps (added 2026-12-24): <area><4 digits> to a free number of the same area, each number once, never one a source lists as it is
_plain = {c for r in dlc['sources'] for c in r.get('maps', []) if c not in r.get('renumber', {})}
_given = [b for r in dlc['sources'] for b in r.get('renumber', {}).values()]
for r in dlc['sources']:
    for a, b in r.get('renumber', {}).items():
        if not all(len(x) == 6 and x[:2].isalpha() and x[2:].isdigit() for x in (a, b)) or a[:2] != b[:2]:
            problems.append('dlc_import / sources / %s / renumber: %s -> %s (the same area, 4 digits)' % (r['id'], a, b))
        if _given.count(b) > 1 or b in _plain:
            problems.append('dlc_import / sources / %s / renumber: %s is given twice' % (r['id'], b))
        if r.get('maps') and a not in r['maps']:
            problems.append('dlc_import / sources / %s / renumber: %s is not one of its maps' % (r['id'], a))
# PSP map install: the game's area table (8271AC18) says which folder each code reads from; every PSP area a row, numbers 4 digits
_scene = {'99', '00', 'cg', 'cx', 'cy', 'cz', 'sn', 'sp', 'ss', 'sb', 'mf'}
_scene2 = {'sf', 'sc', 'mc', 'sl', 'sk', 'si', 'st', 'sm', 'sv', 'sd', 'sr', 'cm', 'bs'}
for r in dlc.get('map_install', []):
    for c in ('psp_area', 'label', 'game_area', 'folder', 'first_number', 'status'):
        if r.get(c) in (None, ''):
            problems.append('dlc_import / map_install / %s / %s: empty' % (r.get('psp_area'), c))
    want = 'Scene' if r.get('game_area') in _scene else 'Scene2' if r.get('game_area') in _scene2 else None
    if want is None or r.get('folder') != want:
        problems.append('dlc_import / map_install / %s: area %s reads from %s, not %s' % (r.get('psp_area'), r.get('game_area'), want, r.get('folder')))
    if not 1 <= r.get('first_number', 0) <= 9000:
        problems.append('dlc_import / map_install / %s / first_number: 1-9000' % r.get('psp_area'))
if dlc.get('map_install') and not any(r['psp_area'] == 'other' for r in dlc['map_install']):
    problems.append('dlc_import / map_install: no "other" row for maps with no area')
# map tables: every cell filled, and the converter (dlcimporter/Tables.cs) converts exactly these rows
import re as _re
_tables = open(os.path.join(ROOT, 'dlcimporter', 'Tables.cs'), encoding='utf-8').read() if 'ROOT' in globals() else ''
for r in dlc.get('map_tables', []):
    for c in ('psp', 'xbox360', 'holds', 'numbers_16bit', 'single_bytes', 'check', 'status'):
        if r.get(c) in (None, ''):
            problems.append('dlc_import / map_tables / %s / %s: empty' % (r.get('psp'), c))
    if _tables and '["%s"] = "%s"' % (r['psp'], r['xbox360']) not in _tables:
        problems.append('dlc_import / map_tables / %s: not in dlcimporter/Tables.cs Known' % r['psp'])
if _tables:
    for a, b in _re.findall(r'\["([^"]+)"\] = "([^"]+)"', _tables.split('Known')[1].split('};')[0]):
        if not any(r['psp'] == a for r in dlc.get('map_tables', [])):
            problems.append('dlc_import / map_tables: %s is converted but has no row' % a)
# added 2026-12-22: a source marked 'imports' needs a reader in dlcimporter/Program.cs for its platform (the second clause used to repeat the
# first, so it could never fire); the platforms the importer reads are the ones Program.cs branches on
_dlc_prog = open(os.path.join(ROOT, 'dlcimporter', 'Program.cs'), encoding='utf-8', errors='replace').read() if 'ROOT' in globals() else ''
_dlc_reads = set(_re.findall(r'\(string\)src\["platform"\] == "([a-z0-9]+)"', _dlc_prog))
for r in dlc['sources']:
    if r['platform'] not in ('psp', 'xbox360', 'pc'):
        problems.append('dlc_import / sources / %s / platform: %s (psp, xbox360 or pc)' % (r['id'], r['platform']))
    elif r['status'] == 'imports' and _dlc_prog and r['platform'] not in _dlc_reads:
        problems.append('dlc_import / sources / %s / status: imports, but dlcimporter/Program.cs reads no %s source (it reads %s)' % (r['id'], r['platform'], ', '.join(sorted(_dlc_reads)) or 'none'))      # xbox360: dlcimporter/Full360.cs, 2026-12-21; pc: dlcimporter/Pc.cs, 2026-12-22

# the Game Launcher's simulated players (creator 2026-11-16): every cell filled, each row's lookups resolve the way gen.py's sim_resolve makes them
sim = load('sim_players.json')
check_columns(sim, 'sim_players')
sim_set = {r['id']: r['value'] for r in sim['rows'] if r['kind'] == 'setting'}
for need in ('start-delay', 'most-players', 'between-players', 'names', 'classes', 'template', 'xuid', 'per-copy', 'linger', 'walk-area', 'walk-speed'):
    if need not in sim_set:
        problems.append('sim_players / %s: missing (a setting row)' % need)
for r in sim['rows']:
    if r['kind'] not in ('setting', 'mission', 'route', 'shop', 'grind'):
        problems.append('sim_players / %s / kind: "%s" is not setting, mission, route, shop or grind' % (r['id'], r['kind']))
if all(k in sim_set for k in ('most-players', 'names', 'template', 'xuid', 'classes')):
    import base64 as _b64
    if any(len(n.strip()) > 12 or not n.strip() for n in sim_set['names'].split(',')):
        problems.append('sim_players / names: each 1 to 12 letters (a number goes after them the second time round)')
    if len(_b64.b64decode(sim_set['template'])) != 0x114:
        problems.append('sim_players / template: not a 0x114-byte character block')
    if len(sim_set['xuid']) != 13 or any(c not in '0123456789abcdef' for c in sim_set['xuid']):
        problems.append('sim_players / xuid: 13 lowercase hex digits')
    picks_ids = [p['id'] for p in load('class_picks.json')['rows']]
    for c in sim_set['classes'].split(','):
        if c.strip() not in picks_ids:
            problems.append('sim_players / classes: "%s" is not a class_picks row' % c)
    if not 1 <= int(sim_set['most-players']) <= 4095:
        problems.append('sim_players / most-players: 1 to 4095 (the xuid has 3 hex digits for the number)')
    if not 1 <= int(sim_set.get('per-copy', '0')) <= 11:
        problems.append('sim_players / per-copy: 1 to 11, so a copy with real players stays near the 12 the beta has been seen with')
    try:
        lo, hi = [int(v) for v in sim_set['linger'].split(',')]
        if not 0 <= lo <= hi:
            raise ValueError
        if len([float(v) for v in sim_set['walk-area'].split(',')]) != 4 or float(sim_set['walk-speed']) <= 0 or float(sim_set['between-players']) < 0:
            raise ValueError
    except (ValueError, KeyError):
        problems.append('sim_players / linger, walk-area, walk-speed or between-players: not numbers of the right shape')
if not [r for r in sim['rows'] if r['kind'] == 'grind'] or not [r for r in sim['rows'] if r['kind'] == 'mission']:
    problems.append('sim_players: needs mission rows and a grind row')
try:
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import gen as _gen
    _s = _gen.sim_resolve()
    for _rid in ('to-shops', 'to-grinder'):
        if _rid not in _s['routes']:
            problems.append('sim_players / %s: missing (a route row)' % _rid)
    for _rid in ('buy-weapon', 'buy-grinder'):
        if _rid not in _s['buys']:
            problems.append('sim_players / %s: missing (a shop row)' % _rid)
except StopIteration:
    problems.append('sim_players: a mission, door, exit, shop or item a row names is not in its sheet')
except Exception as _e:
    problems.append('sim_players: %s' % _e)

# how players are saved (creator 2026-11-16, option 1): every rule filled, numbers where numbers go, the launcher's routes there
sr = load('save_rules.json')
check_columns(sr, 'save_rules')
srv = {r['id']: r['value'] for r in sr['rows']}
for need, num in (('write-every', True), ('check-every', True), ('copy-every', True), ('stop-wait', True), ('key-file', False), ('copy-folder', False), ('deleted-folder', False), ('deleted-margin', True)):
    if need not in srv:
        problems.append('save_rules / %s: missing' % need)
    elif num and not (isinstance(srv[need], int) and srv[need] > 0):
        problems.append('save_rules / %s: a whole number above 0' % need)
for need in ('save-copy-get', 'save-copy-put', 'stop', 'account-delete'):
    if need not in [r['id'] for r in xa['rows']]:
        problems.append('xenia_api / %s: missing (save_rules.json needs it)' % need)

# block-to-block loading (0.6.167): longer than the usual hold, with its reason
for r in packets['rows']:
    if 'arrive_gap_ms' in r and (not str(r['arrive_gap_ms']).isdigit() or not 0 <= int(r['arrive_gap_ms']) <= 10000 or not r.get('arrive_gap_source')):
        problems.append('packets / %s / arrive_gap_ms: 0 to 10000 ms, with arrive_gap_source' % r['id'])
    if 'blocks_at_start' in r and (str(r['blocks_at_start']) not in ('0', '1') or not r.get('blocks_at_start_source')):
        problems.append('packets / %s / blocks_at_start: 0 or 1, with blocks_at_start_source' % r['id'])
    if 'block_hold_ms' in r:
        if not (isinstance(r['block_hold_ms'], int) and isinstance(r.get('hold_ms'), int) and r['block_hold_ms'] >= r['hold_ms']):
            problems.append('packets / %s / block_hold_ms: a whole number of ms, at least hold_ms' % r['id'])
        if not r.get('block_hold_source'):
            problems.append('packets / %s / block_hold_source: empty' % r['id'])

# lobby decorations (added 2026-12-22): the client's 16 names in its order (82719BD8), picks naming one of them, the calendar's dates
ld = load('lobby_decorations.json')
check_columns(ld, 'lobby_decorations')
_ld_names = ['party', 'newyear', 'valentine', 'whiteday', 'cherryblossoms', 'easter', 'parumfestival', 'sonic', 'neudaizfestival', 'fireworks',
             'redleaves', 'halloween', 'moatoobfestival', 'christmas', 'snow', 'wedding']
if [d.get('name') for d in ld.get('decorations', [])] != _ld_names or [d.get('index') for d in ld['decorations']] != list(range(16)):
    problems.append('lobby_decorations / decorations: the client\'s 16 names in its order, index 0-15 (82719BD8)')
_ld_ok = {d['name'] for d in ld.get('decorations', []) if d.get('in_beta') is True}
for d in ld.get('decorations', []):
    if d.get('file') != 'Object/xf_ob_%s.nbl' % d.get('name') or not isinstance(d.get('in_beta'), bool) or not isinstance(d.get('aoti'), bool):
        problems.append('lobby_decorations / decorations / %s: file Object/xf_ob_<name>.nbl (82223C48 loads it), in_beta and aoti true or false' % d.get('name'))
_ld_data = 'E:/Emulators/Xbox 360/Xenia PSU Private EMU/content/0000000000000000/534507E9/00080000/273E47091D5AA1211C9D63C11D5BC4FCC0DE7D7553/DATA'
if os.path.isdir(_ld_data):         # this PC's game: a decoration marked in_beta must have its file
    for d in ld.get('decorations', []):
        if d.get('in_beta') and not os.path.exists(os.path.join(_ld_data, d['file'])):
            problems.append('lobby_decorations / decorations / %s: in_beta, but the game\'s DATA lacks %s' % (d['name'], d['file']))
_ld_ids = set()
for r in ld['rows']:
    if r['id'] != 'all' and r['id'] not in lobby_places:
        problems.append('lobby_decorations / %s: all or a zones.json lobby id' % r['id'])
    if r['id'] in _ld_ids:
        problems.append('lobby_decorations / %s: listed twice' % r['id'])
    _ld_ids.add(r['id'])
    if r['value'] not in ('none', 'date') and r['value'] not in _ld_ok:
        problems.append('lobby_decorations / %s / value: none, date or a decoration the beta has (%s)' % (r['id'], ', '.join(sorted(_ld_ok))))
if 'all' not in _ld_ids:
    problems.append('lobby_decorations: the all row is missing (none keeps the lobbies as they were)')
def _ld_day(s):
    m = re.match(r'^(\d\d)-(\d\d)$', str(s))
    return (int(m.group(1)), int(m.group(2))) if m and 1 <= int(m.group(1)) <= 12 and 1 <= int(m.group(2)) <= 31 else None
for c in ld.get('calendar', []):
    a, b = _ld_day(c.get('from')), _ld_day(c.get('to'))
    if a is None or b is None or a > b:
        problems.append('lobby_decorations / calendar %s..%s: MM-DD from and to in one year, from not after to' % (c.get('from'), c.get('to')))
    if c.get('decoration') not in _ld_ok:
        problems.append('lobby_decorations / calendar %s: decoration %s is not one the beta has' % (c.get('from'), c.get('decoration')))

# season enemies (added 2026-12-23): 1005 +0x508's number and the EnemyLVTable rows 823D2DA8 swaps for it, a pick naming one, the calendar's dates
se = load('season_enemies.json')
check_columns(se, 'season_enemies')
if [(s.get('number'), s.get('from_row'), s.get('to_row')) for s in se.get('seasons', [])] != [(1, 0, 1), (2, 5, 6), (3, 5, 8), (4, 0, 4), (5, 0, 2), (6, 5, 7), (7, 0, 3)]:
    problems.append('season_enemies / seasons: number, from_row and to_row as the program has them (823D2DA8)')
_se_ids = [s.get('id') for s in se.get('seasons', [])]
if [r['id'] for r in se['rows']] != ['season'] or se['rows'][0]['value'] not in ['none', 'date'] + _se_ids:
    problems.append('season_enemies / season / value: none, date or one of %s' % ', '.join(map(str, _se_ids)))
for c in se.get('calendar', []):
    a, b = _ld_day(c.get('from')), _ld_day(c.get('to'))
    if a is None or b is None or a > b or c.get('season') not in _se_ids:
        problems.append('season_enemies / calendar %s..%s: MM-DD from and to in one year, from not after to, and a season of the sheet' % (c.get('from'), c.get('to')))

# story partners (added 2026-12-23): people the game has a partner for (1-35), at most one a seat, every row's people described
sp = load('story_partners.json')
check_columns(sp, 'story_partners')
_sp_who = {w['npc'] for w in sp['people']}
if len(sp['seats']) != 2 or not set(sp['seats']) <= {1, 2, 3, 4} or len(set(sp['seats'])) != 2:
    problems.append('story_partners / seats: two different seats of 1-4 (0 is the player, 5 the mag)')
for w in sp['people']:
    if not 1 <= w['npc'] <= 35 or len(w['body']) != 8 or len(w['parts']) != 6 or len(w['face']) != 24 or len(w['weapon']) != 8 or len(w['links']) not in (0, 16):
        problems.append('story_partners / people %s: npc 1-35, body 8, parts 6, face 24, weapon 8, links 0 or 16 hex digits' % w.get('npc'))
for r in sp['rows']:
    if not 1 <= len(r['npcs']) <= 2 or len(set(r['npcs'])) != len(r['npcs']) or not set(r['npcs']) <= _sp_who or r['block'] < 1:
        problems.append('story_partners / %s: one or two different people of the sheet, block 1 up' % r['id'])
if len({(r['mission'], r['block']) for r in sp['rows']}) != len(sp['rows']):
    problems.append('story_partners: two rows for one block')

# how the server passes messages on (0.6.166): every rule filled with a whole number above 0
nr = load('net_rules.json')
check_columns(nr, 'net_rules')
nrv = {r['id']: r['value'] for r in nr['rows']}
for need in ('send-queue-limit', 'send-timeout', 'pool-threads', 'db-remember'):
    if not (isinstance(nrv.get(need), int) and nrv[need] > 0):
        problems.append('net_rules / %s: a whole number above 0' % need)

# a real console must be able to take the game patch (tools/console_check.py, added 2026-12-24)
import console_check
problems += ['game patch / ' + p for p in console_check.check()]

if problems:
    print('PREFLIGHT: %d problem(s)' % len(problems))
    for p in problems:
        print('  - ' + p)
    sys.exit(1)
print('PREFLIGHT: clean (%d packets, %d systems, %d patch rows, %d launch flags, %d api routes)' % (
    len(packets['rows']), len(systems['rows']), len(gp['rows']), len(xl['rows']), len(xa['rows'])))
