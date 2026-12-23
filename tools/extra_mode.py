"""The Xbox 360 full game's Extra Mode as the server's places, warps and mission counters (added 2026-12-21: 'in the full game you should notice
something called extra mode ... a list of free missions and counter data and warps for the map. Set those all up').

usage: python -I tools/extra_mode.py <full game DATA folder> [write]

Extra Mode is the full game's offline hub, quest 13001 (DATA/Quest/xf_qe_off_extra_lobby01.afs): 29 maps (Your Room, Clyez City's five floors
and shops, Holtes City, Ohtoku City, Dagora City), their entrances and block doors (set_r0.rel types 26 / 27) and 75 warps (quest.ynr) between
them. Its mission counters are the block doors of kind 1; door N lists table N (DATA/Quest/fa_qe_table000N.afs: table.rel, the counter's name
and words in text.bin, and each mission's quest file). This writes:
  zones.json     a lobby row per Extra Mode map the server has no place for (spawn = its entrance 0)
  exits.json     a warp zone per Extra Mode warp whose ends are both places, where no warp of the server's stands within 80 of the door
                 (arrival = the target map's entrance the warp names); the spaceport's Moatoob gate (Dagora City) as the Parum / Neudaiz ones
  doors.json     the six counters where Extra Mode has them (counter 320 + table), their trigger and camera boxes and the spot players return to
  counters.json  their names and words from the tables
  music.json     Moatoob city (xa_MOTWOB_CITY.adx, which the DLC Importer copies from the full game)
Only rows whose id is not in a sheet yet are added; run it again after a change and it adds nothing twice.
"""
import collections, json, math, os, re, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, HERE)
import quests360 as Q3      # noqa: E402
import afs as AFS           # noqa: E402

FIRST_COUNTER = 320
# Extra Mode's lobby objects the server writes as they are (lobby_objects.json): 18 TObjNpc (townspeople; shop clerks come from shops.json),
# 53 TObjNameBoard, 56 TObjColliChair, 62 TObjCureMachinePP, 40 save point, 4 scenery. Left out: 26/27 (the server's entrances and counters),
# 45 (shops.json), 9/10/61 (trigger and block boxes for Extra Mode's own scripts), 42/47/14/60 (room setter, job counter, pads, cubes).
KEEP = {18: 'person', 53: 'name board', 56: 'bench', 62: 'PP refill', 40: 'save point', 4: 'scenery'}
SKIP_FILES = {'xf_sn_cm0001_00', 'xf_sn_cg0900_00'}      # Extra Mode's own room (the server has Your Room) and the planet-travel screen
NEW = {     # file -> (id, name, menu, music): Extra Mode maps the server has no place for
    'xf_sn_cg0102_00': ('colony-3-east', 'Clyez City 3F East Shopping Area', 'Clyez 3F East', 'guardians-city'),
    'xf_sn_cg0103_00': ('colony-3-lounge', 'Clyez City 3F Lounge', 'Clyez 3F Lounge', 'guardians-city'),
    'xf_sn_cg0301_00': ('colony-president', "GUARDIANS President's Office", "President's Office", 'guardians-city'),
    'xf_sn_cx0004_00': ('parum-guardians', 'GUARDIANS Holtes Branch', 'Holtes Branch', 'parum-city'),
    'xf_sn_cx0400_00': ('parum-amf', 'AMF Headquarters: Meeting Room', 'AMF HQ', 'parum-city'),
    'xf_sn_cy0003_00': ('neudaiz-guardians', 'GUARDIANS Ohtoku Branch', 'Ohtoku Branch', 'neudaiz-city'),
    'xf_sn_cy0100_00': ('neudaiz-shops', 'Ohtoku City: Shopping District', 'Ohtoku Shops', 'neudaiz-city'),
    'xf_sn_cz0001_00': ('dagora-1', 'Dagora City', 'Dagora City', 'moatoob-city'),
    'xf_sn_cz0002_00': ('dagora-guardians', 'GUARDIANS Dagora Branch', 'Dagora Branch', 'moatoob-city'),
    'xf_sn_cz0100_00': ('dagora-shops', 'Dagora City: Shopping District', 'Dagora Shops', 'moatoob-city'),
    'xf_sn_cz0101_00': ('dagora-pub', "Gawik's Pub", "Gawik's Pub", 'moatoob-city'),
    'xf_sn_cz0102_00': ('dagora-pub-2', "Gawik's Pub (upstairs)", "Gawik's Pub 2", 'moatoob-city'),
    'xf_sn_cz0200_00': ('dagora-tenora', 'TENORA WORKS Shop', 'Tenora Works', 'moatoob-city'),
}
AREAS = {'cg': 2, 'cx': 3, 'cy': 4, 'cz': 5}
CITY = {'cg': ('Clyez City', 0), 'cx': ('Parum', 2), 'cy': ('Neudaiz', 3), 'cz': ('Neudaiz', 3)}      # the server's three counter cities (Dagora's missions list under Neudaiz's)


def load(name):
    p = os.path.join(ROOT, 'sheets', name)
    t = open(p, encoding='utf-8').read()
    return p, t, json.loads(t, object_pairs_hook=collections.OrderedDict)


def save(p, t, s):
    line = t.split('\n')[1]
    ind = len(line) - len(line.lstrip(' '))
    open(p, 'w', encoding='utf-8', newline='\n').write(json.dumps(s, indent=ind, ensure_ascii=False) + '\n')


def r1(v):
    return round(float(v), 1)


def extra(full):
    """Extra Mode's maps: entrances {entry: (pos, facing)}, block doors, and its warps."""
    pack = os.path.join(full, 'Quest', 'xf_qe_off_extra_lobby01.afs')
    ents = AFS.afs(pack)
    fh = open(pack, 'rb')

    def read(n):
        for nm, o, s in ents:
            if nm == n:
                fh.seek(o); return fh.read(s)
    qf = Q3.package(read('quest_ae.nbl'))
    q = Q3.read_quest(qf['quest.ynr'])
    zone_area = {z['zone']: z['area_code'] for z in q['zones']}
    blocks = {}
    for nm, o, s in ents:
        m = re.match(r'zone(\d+)_ae\.nbl$', nm)
        if not m:
            continue
        z = int(m.group(1))
        fh.seek(o)
        zf = Q3.package(fh.read(s))
        for n, F in zf.items():
            if re.match(r'set(\d*)_r0\.rel$', n):
                area, maps = Q3.Q.read_set(F)
                for mp, mm in maps.items():
                    code = zone_area.get(z) or Q3.Q.AREAS[area]
                    b = {'zone': z, 'map': mp, 'file': 'xf_sn_%s%04d_00' % (code, mp), 'entrances': {}, 'doors': [], 'shops': [], 'npcs': [], 'objects': []}
                    for ob in mm['objects']:
                        prm = ob.get('params') or {}
                        if ob['type'] in KEEP and ob.get('raw') is not None:
                            b['objects'].append(ob)
                        if ob['type'] == 26 and 'entry' in prm:
                            b['entrances'][prm['entry']] = (ob['pos'], ob['rot'][1])
                        elif ob['type'] == 27 and 'door' in prm:
                            b['doors'].append(dict(prm, pos=ob['pos'], ry=ob['rot'][1]))
                        elif ob['type'] == 45 and ob.get('raw'):
                            b['shops'].append({'pos': ob['pos'], 'raw': bytes.fromhex(ob['raw'])})
                        elif ob['type'] == 18 and ob.get('raw'):
                            b['npcs'].append({'pos': ob['pos'], 'ry': ob['rot'][1], 'model': struct.unpack('>h', bytes.fromhex(ob['raw'])[0:2])[0]})
                    blocks[(z, mp)] = b
    return blocks, q['warps']


def item_shop_list(full):
    """itemShopList.ynr (ga_tbl.nbl): 46 rows of 16 bytes {u8 group (0 Parum, 1 Neudaiz, 2 Moatoob, 3 Colony), u8 category}."""
    p = Q3.package(open(os.path.join(full, 'ga_tbl.nbl'), 'rb').read())['itemShopList.ynr']
    r = p.root()
    n, at = p.u32(r), p.p(r + 4)
    return [(p.d[at + 16 * i], p.d[at + 16 * i + 1]) for i in range(n)]


def tables(full):
    out = []
    for i in range(6):
        pack = os.path.join(full, 'Quest', 'fa_qe_table%04d.afs' % i)
        fh = open(pack, 'rb')
        for nm, o, s in AFS.afs(pack):
            if nm == 'table%04d_ae.nbl' % i:
                fh.seek(o)
                p = Q3.package(fh.read(s))
                lines = Q3.text_lines(p['text.bin'].d)
                T = p['table.rel'].d
                r = struct.unpack_from('>I', T, 8)[0]
                quests = []
                for n in sorted(k for k in p if k.endswith('.nbl')):
                    sub = Q3.package(p[n].d)
                    quests.append(Q3.read_quest(sub['quest.ynr'])['quest_id'])
                out.append({'table': i, 'name': lines[0], 'text': lines[1] if len(lines) > 1 else '', 'quests': quests})
    return out


def main():
    full = sys.argv[1]
    write = 'write' in sys.argv[2:]
    convert = 'convert' in sys.argv[2:]     # the full conversion (2026-12-21): Extra Mode's shops replace every shop the server had
    blocks, warps = extra(full)
    tabs = tables(full)
    zp, zt, zs = load('zones.json')
    ep, et, es = load('exits.json')
    dp, dt, ds = load('doors.json')
    cp, ct, cs = load('counters.json')
    mp, mt, ms = load('music.json')
    places = [r for r in zs['rows'] if r.get('kind') == 'lobby']
    by_file = collections.defaultdict(list)
    for r in places:
        by_file[r['file']].append(r)
    template = next(r for r in zs['rows'] if r['id'] == 'neudaiz-yohmei')
    next_zone = max(r['zone'] for r in zs['rows'] if r.get('quest') == 1100000) + 1
    added = collections.Counter()
    # 1. places
    for (z, mapno), b in sorted(blocks.items(), key=lambda kv: kv[1]['file']):
        f = b['file']
        if f in SKIP_FILES or by_file.get(f) or f not in NEW:
            continue
        pid, name, menu, music = NEW[f]
        if any(r['id'] == pid for r in zs['rows']):
            continue
        pos, facing = b['entrances'].get(0) or next(iter(b['entrances'].values()))
        row = collections.OrderedDict()
        row['id'] = pid; row['quest'] = 1100000; row['zone'] = next_zone; row['area'] = AREAS[f[6:8]]; row['map'] = int(f[8:12]); row['entry'] = 0
        row['file'] = f; row['name'] = name; row['spawn'] = [r1(pos[0]), r1(pos[1]), r1(pos[2])]; row['dir'] = r1(facing % 360); row['kind'] = 'lobby'
        row['init'] = list(template['init']); row['menu'] = menu[:15]; row['title'] = name; row['music'] = music
        row['purpose'] = "Extra Mode's %s (the Xbox 360 full game's offline hub, quest 13001 zone %d map %d): its entrance 0 as the spawn" % (name, z, mapno)
        row['source'] = "request 2026-12-21: 'in the full game you should notice something called extra mode ... Set those all up'; tools/extra_mode.py"
        zs['rows'].append(row); places.append(row); by_file[f].append(row)
        next_zone += 1
        added['places'] += 1

    def place_at(f, x, z):
        cands = by_file.get(f, [])
        if not cands:
            return None
        return min(cands, key=lambda r: (r['spawn'][0] - x) ** 2 + (r['spawn'][2] - z) ** 2)
    # 2. warps
    have = {r['id'] for r in es['rows']}
    for w in warps:
        fr, to = w['from'], w['to']
        if fr['quest'] != 'this' or to['quest'] != 'this':
            continue
        a, b = blocks.get((fr['zone'], fr['map'])), blocks.get((to['zone'], to['map']))
        if not a or not b or a['file'] in SKIP_FILES or b['file'] in SKIP_FILES:
            continue
        door = next((d for d in a['doors'] if d['door'] == fr['n'] and d['kind'] == 0), None)
        arrive = b['entrances'].get(to['n']) or b['entrances'].get(0)
        if not door or not arrive:
            continue
        src = place_at(a['file'], door['pos'][0], door['pos'][2])
        dst = place_at(b['file'], arrive[0][0], arrive[0][2])
        if not src or not dst or src['id'] == dst['id']:
            continue
        if any(r['place'] == src['id'] and math.hypot(r['at'][0] - door['pos'][0], r['at'][2] - door['pos'][2]) < 80 for r in es['rows']):
            continue
        if any(r['place'] == src['id'] and r['to'] == dst['id'] for r in es['rows']):
            continue        # the server already links these two places
        if any(r['to'] == src['id'] and math.hypot(r['arrive'][0] - door['pos'][0], r['arrive'][2] - door['pos'][2]) < 60 for r in es['rows']):
            continue        # players arriving here would walk straight into it
        wid = 'extra-%s-to-%s-%d' % (src['id'], dst['id'], fr['n'])
        if wid in have:
            continue
        row = collections.OrderedDict()
        row['id'] = wid; row['place'] = src['id']; row['at'] = [r1(c) for c in door['pos']]; row['radius'] = 25.0; row['low'] = r1(door['pos'][1] - 15)
        row['to'] = dst['id']; row['arrive'] = [r1(c) for c in arrive[0]]; row['dir'] = r1(arrive[1] % 360)
        row['purpose'] = "Extra Mode's door %d in %s (%s) to %s, arriving at its entrance %d" % (fr['n'], src['name'], a['file'], dst['name'], to['n'])
        row['source'] = "request 2026-12-21 (Extra Mode); quest 13001 warp (%d, %d, door %d) -> (%d, %d, entry %d); tools/extra_mode.py" % (fr['zone'], fr['map'], fr['n'], to['zone'], to['map'], to['n'])
        es['rows'].append(row); have.add(wid)
        added['warps'] += 1
    # the spaceport's Moatoob gate: Extra Mode reaches every planet through its travel screen (cg0900); the server's Parum and Neudaiz gates
    # stand on the 4th floor's west side, at z -1050 and -1923, so Moatoob's is the one between them (z -1490, its own gate post in cg0004)
    dagora = next((r for r in zs['rows'] if r['id'] == 'dagora-1'), None)
    cz = blocks.get((5, 1))
    if dagora and cz and 'moatoob-door' not in have:
        gate = next(d for d in cz['doors'] if d['door'] == 0 and d['kind'] == 0)
        g0, gf = cz['entrances'].get(0)
        es['rows'].append(collections.OrderedDict([('id', 'moatoob-door'), ('place', 'colony-4'), ('at', [-480.0, 280.0, -1490.0]), ('radius', 50.0), ('low', 260.0),
            ('to', 'dagora-1'), ('arrive', [r1(c) for c in g0]), ('dir', r1(gf % 360)),
            ('purpose', "The spaceport's Moatoob gate (4th floor west, between the Parum and Neudaiz gates) to Dagora City, at its entrance 0"),
            ('source', "request 2026-12-21 (Extra Mode); cg0004's gate posts at x -374, z -1050 / -1490 / -1930; tools/extra_mode.py")]))
        es['rows'].append(collections.OrderedDict([('id', 'moatoob-back'), ('place', 'dagora-1'), ('at', [r1(c) for c in gate['pos']]), ('radius', 40.0), ('low', r1(gate['pos'][1] - 15)),
            ('to', 'colony-4'), ('arrive', [-320.0, 280.0, -1490.0]), ('dir', 90.0),
            ('purpose', "Dagora City's spaceport door (Extra Mode's door 0, to the travel screen) back to the Colony's 4th floor, by the Moatoob gate"),
            ('source', "request 2026-12-21 (Extra Mode); quest 13001 warp (5, 1, door 0) -> travel screen; tools/extra_mode.py")]))
        added['warps'] += 2
    # 3. counters
    have_d = {r['id'] for r in ds['rows']}
    have_c = {r['id'] for r in cs['rows']}
    for (z, mapno), b in blocks.items():
        for d in b['doors']:
            if d['kind'] != 1 or d['door'] >= len(tabs):
                continue
            t = tabs[d['door']]
            num = FIRST_COUNTER + d['door']
            pl = place_at(b['file'], d['pos'][0], d['pos'][2])
            if not pl:
                continue
            city, bg = CITY[b['file'][6:8]]
            cid = 'extra-counter-%d' % d['door']
            back = b['entrances'].get(d['entry']) or b['entrances'].get(0)
            if 'door-' + cid not in have_d:
                row = collections.OrderedDict()
                row['id'] = 'door-' + cid; row['place'] = pl['id']; row['pos'] = [r1(c) for c in d['pos']]; row['rot'] = [0.0, r1(d['ry'] % 360), 0.0]
                row['counter'] = num; row['entry'] = d['entry']; row['anim'] = d['anim']
                bx = [r1(v or 0) for v in d['box']]; cam = [r1(v or 0) for v in d['camera']]
                row['box'] = bx[:4]; row['move'] = bx[4:7]; row['camera_box'] = cam[:4]; row['camera_move'] = cam[4:7]
                row['back'] = [r1(c) for c in back[0]]; row['back_dir'] = r1(back[1] % 360); row['only'] = 'always'
                row['purpose'] = "Extra Mode's counter %d (%s) in %s, as the full game has it: its trigger and camera boxes, and players come back at its entrance %d" % (d['door'], t['name'].replace('\n', ' '), pl['name'], d['entry'])
                row['source'] = "request 2026-12-21 (Extra Mode); quest 13001 %s block door %d kind 1 -> fa_qe_table%04d.afs; tools/extra_mode.py" % (b['file'], d['door'], d['door'])
                ds['rows'].append(row); added['counter doors'] += 1
            if cid not in have_c:
                row = collections.OrderedDict()
                row['id'] = cid; row['counter'] = num; row['city'] = city; row['missions_from'] = num; row['open'] = False; row['list'] = 'missions'
                row['name'] = t['name']; row['text'] = t['text']; row['background'] = bg; row['cursor'] = [640, 425]
                row['purpose'] = "Extra Mode's %s counter (table %d): the full game's missions it lists (%d) are the Level Editor import's (tools/full360_missions.py)" % (t['name'].replace('\n', ' '), d['door'], len(t['quests']))
                row['source'] = "request 2026-12-21 (Extra Mode); DATA/Quest/fa_qe_table%04d.afs text.bin; quests %s; tools/extra_mode.py" % (d['door'], ', '.join(str(x) for x in t['quests']))
                cs['rows'].append(row); added['counters'] += 1
    # 4. Extra Mode's shops in places the server has none: TObjColliShopCounter (type 45, params: f32 radius, camera, +0x34 npc, +0x35 greeting,
    # +0x36 s16 shop = itemShopList.ynr row {group, category}, +0x38 kind) and its clerk, the nearest TObjNpc (type 18, s16 model). Every buy counter
    # opens the server's buy and sell window (menu 0) with its category's list; grinders keep menu 5; Lumilass (kind 14) is left out.
    sp, st, ss = load('shops.json')
    shop_list = item_shop_list(full)
    have_s = {r['id'] for r in ss['rows']}
    camera = next((r['camera'] for r in ss['rows'] if r['id'] == 'grm-weapons'), [0.0, 16.0, 45.0, 0.0, 13.0, 0.0, -10.0, 15.0, 35.0, 0.0, 12.0, 0.0])
    if convert:
        gone = [r for r in ss['rows'] if not r['id'].startswith('extra-')]
        if gone:
            bp = os.path.join(ROOT, 'tools', 'full_conversion_removed.json')
            bk = json.load(open(bp, encoding='utf-8'), object_pairs_hook=collections.OrderedDict) if os.path.exists(bp) else collections.OrderedDict()
            bk['shops'] = bk.get('shops', []) + gone
            json.dump(bk, open(bp, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
        ss['rows'] = [r for r in ss['rows'] if r['id'].startswith('extra-')]
        have_s = {r['id'] for r in ss['rows']}
        added['shops removed'] += len(gone)
    used = {(r['place'], r['shop']) for r in ss['rows']}
    with_shops = set() if convert else {r['place'] for r in ss['rows']}
    cities = {0: 'Parum', 1: 'Neudaiz', 2: 'Neudaiz', 3: 'Clyez City'}
    names = ['Weapons', 'Line Shields', 'Items', 'Disks', "Men's Clothes", "Women's Clothes", "Men's Parts", "Women's Parts", 'Materials', 'Boards', 'Misc', 'Units', 'Dungeon']
    for (z, mapno), b in sorted(blocks.items(), key=lambda kv: kv[1]['file']):
        for sh in b['shops']:
            raw = sh['raw']
            kind, shop = raw[0x38], struct.unpack('>h', raw[0x36:0x38])[0]
            if kind == 14:
                continue
            pl = place_at(b['file'], sh['pos'][0], sh['pos'][2])
            if not pl or pl['id'] in with_shops or (pl['id'], shop) in used:
                continue
            clerk = min(b['npcs'], key=lambda n: math.hypot(n['pos'][0] - sh['pos'][0], n['pos'][2] - sh['pos'][2])) if b['npcs'] else None
            if clerk is None or not 0 <= clerk['model'] <= 127:
                continue
            group, cat = shop_list[shop] if 0 <= shop < len(shop_list) else (3, 0)
            sid = 'extra-%s-%d' % (pl['id'], shop)
            if sid in have_s:
                continue
            row = collections.OrderedDict()
            row['id'] = sid; row['place'] = pl['id']; row['city'] = cities.get(group, 'Clyez City'); row['shop'] = shop
            row['name'] = ('Grinding' if kind == 5 else names[cat] if cat < len(names) else 'Shop') + ' (' + pl['name'] + ')'
            row['stage'] = 12; row['group'] = group if kind != 5 else 3; row['category'] = cat if kind != 5 else 0; row['menu'] = 5 if kind == 5 else 0
            row['clerk'] = raw[0x35] % 10; row['model'] = clerk['model']
            row['pos'] = [r1(c) for c in clerk['pos']]; row['ry'] = r1(clerk['ry'] % 360); row['at'] = [r1(c) for c in sh['pos']]
            row['radius'] = r1(struct.unpack('>f', raw[0:4])[0] or 9.0); row['camera'] = list(camera)
            row['purpose'] = "Extra Mode's shop counter %d (%s) in %s: its clerk (model %d, greeting %d) where the full game has them; %s" % (
                shop, row['name'], pl['name'], clerk['model'], raw[0x35], 'grinding' if kind == 5 else 'itemShopList row: group %d, category %d' % (group, cat))
            row['source'] = "request 2026-12-21: 'Setup everything'; quest 13001 %s type 45 / 18; tools/extra_mode.py" % b['file']
            ss['rows'].append(row); used.add((pl['id'], shop)); have_s.add(sid)
            added['shops'] += 1
    # 5. Extra Mode's people and fittings in every place it shares with the server (lobby_objects.json), a clerk the shops place left out
    op = os.path.join(ROOT, 'sheets', 'lobby_objects.json')
    if not os.path.exists(op):
        open(op, 'w', encoding='utf-8', newline=chr(10)).write(json.dumps(collections.OrderedDict([
            ('sheet', 'lobby_objects'),
            ('about', "The full game's own objects in the lobbies (added 2026-12-21, the full conversion to the Xbox 360 full game): townspeople (TObjNpc, type 18), name boards (53), benches (56), PP refill machines (62), save points (40) and scenery (4), from Extra Mode (quest 13001) by tools/extra_mode.py. One row = one object, written into its place's set_r0.rel after everything else (ZoneFiles), with the full game's own settings bytes (params, hex). place: a zones row; class and type: the object's; pos, rot: where it stands and its turn (degrees)."),
            ('columns', ['id', 'place', 'class', 'type', 'pos', 'rot', 'params', 'purpose', 'source']), ('rows', [])]), indent=1, ensure_ascii=False) + chr(10))
    op_, ot, os_ = load('lobby_objects.json')
    have_o = {r['id'] for r in os_['rows']}
    talkers = json.load(open(os.path.join(ROOT, 'sheets', 'talk_npcs.json'), encoding='utf-8'))['rows']
    clerks = collections.defaultdict(list)
    for r in ss['rows']:
        clerks[r['place']].append(r['pos'])
    for (z, mapno), b in sorted(blocks.items(), key=lambda kv: kv[1]['file']):
        if b['file'] in SKIP_FILES:
            continue
        for k, ob in enumerate(b['objects']):
            pl = place_at(b['file'], ob['pos'][0], ob['pos'][2])
            if not pl:
                continue
            if ob['type'] == 18 and any(math.hypot(c[0] - ob['pos'][0], c[2] - ob['pos'][2]) < 6 for c in clerks[pl['id']]):
                continue        # a shop's clerk: shops.json places them
            if ob['type'] == 18 and any(t['place'] == pl['id'] and math.hypot(t['pos'][0] - ob['pos'][0], t['pos'][2] - ob['pos'][2]) < 15 for t in talkers):
                continue        # where one of the server's talking clerks stands (talk_npcs.json), added 2026-12-21
            oid = 'extra-%s-%s-%d' % (pl['id'], KEEP[ob['type']].replace(' ', '-'), k)
            if oid in have_o:
                continue
            row = collections.OrderedDict()
            row['id'] = oid; row['place'] = pl['id']; row['class'] = ob['class']; row['type'] = ob['type']
            row['pos'] = [r1(c) for c in ob['pos']]; row['rot'] = [r1(c or 0) for c in ob['rot']]; row['params'] = ob['raw']
            row['purpose'] = "Extra Mode's %s in %s, as the full game has it" % (KEEP[ob['type']], pl['name'])
            row['source'] = "request 2026-12-21: 'Setup everything in the lobbys EVERYTHING'; quest 13001 %s set_r0.rel; tools/extra_mode.py" % b['file']
            os_['rows'].append(row); have_o.add(oid)
            added['lobby objects'] += 1
    # 6. Moatoob's music
    if not any(r['id'] == 'moatoob-city' for r in ms['rows']):
        ms['rows'].append(collections.OrderedDict([('id', 'moatoob-city'), ('name', 'Moatoob city'), ('track', 43), ('file', 'xa_MOTWOB_CITY.adx')]))
        added['music'] += 1
    print(dict(added))
    print(json.dumps({'tables': [{'table': t['table'], 'counter': FIRST_COUNTER + t['table'], 'name': t['name'].replace('\n', ' '), 'quests': t['quests']} for t in tabs]}))
    if write:
        for p, t, s in ((zp, zt, zs), (ep, et, es), (dp, dt, ds), (cp, ct, cs), (mp, mt, ms), (sp, st, ss), (op_, ot, os_)):
            save(p, t, s)
        json.dump({'first_counter': FIRST_COUNTER, 'tables': tabs}, open(os.path.join(ROOT, 'tools', 'extra_mode_tables.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
        print('written')


if __name__ == '__main__':
    main()
