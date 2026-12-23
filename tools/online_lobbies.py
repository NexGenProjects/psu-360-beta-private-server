"""The online game's lobbies, from a 2010 fan PC server's captures, as the server's places, warps, counters, shops, lifts and lobby objects
(added 2026-12-22: 'Import the online data', 'This old fan servers online lobbies is the full game basically').

usage: python -I tools/online_lobbies.py <fan server data folder> [write]

The fan server (GameServer-R, 2010) kept what Sega's PC servers sent: data/areadefinitions/<quest>.nbl, the four cities' lobby quests
(1100000 Colony, 1101000 Parum, 1102000 Neudaiz, 1103000 Moatoob: quest.xnr zones and warps), and data/scenes/<name>.nbl, one zone of a
lobby each (set_r0.rel with every map's objects, script.bin, text.bin), named by data/scenes/junk/<name>-scene.xml. They are the PC's
little-endian files (NMLL); ~/psu-work/pspi/quests.py reads them (its File is little-endian, the same layouts as the 360's).
This writes, the way tools/extra_mode.py does for Extra Mode:
  zones.json          a lobby row per online map the server has no place for (spawn = its entrance 0), in lobby quest 1150000
  exits.json          the lobby quests' warps that touch a new place, where the server has no warp there yet
  doors.json, counters.json
                      each new place's mission counter (block doors of kind 1, one counter per place), listing its planet's Extra Mode missions
  shops.json          each new place's shop counter and clerk (type 45 and the nearest type 18); online shop numbers name the online
                      server's own lists, which no file holds, so they sell their planet's Items list
  shop_items.json     their items: the rows tools/shop_items.py wrote for a counter with the same list, copied
  lifts.json          a lift stop for each new place on its city's network, its button where the online game has its cube (type 60)
  zones.json names    the full game's places (full-*) named as the online game names them, where a scene names that exact map
  lobby_objects.json  people, name boards, benches, PP refills, save points and scenery in places that have none, their settings bytes
                      turned to the 360's order (LAYOUT, learned from objects that stand in both these captures and the full game)
Only rows whose id is not in a sheet yet are added; run it again and it adds nothing twice.
"""
import collections, json, math, os, re, struct, sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, HERE)
import quests360 as Q3      # noqa: E402  (also puts ~/psu-work/pspi on the path)
import quests as Q          # noqa: E402  (little-endian File, read_set, decode_params)
import extra_mode as EM     # noqa: E402  (load, save, r1, AREAS, KEEP)

QUESTS = {1100000: 'cg', 1101000: 'cx', 1102000: 'cy', 1103000: 'cz'}
CITY = {'cg': ('Clyez City', 0, 320, 'guardians-city'), 'cx': ('Parum', 2, 322, 'parum-city'),
        'cy': ('Neudaiz', 3, 324, 'neudaiz-city'), 'cz': ('Neudaiz', 3, 325, 'moatoob-city')}
SHOP_GROUP = {'cg': 3, 'cx': 0, 'cy': 1, 'cz': 2}           # itemShopList groups (0 Parum, 1 Neudaiz, 2 Moatoob, 3 Colony)
FIRST_COUNTER = 330
LOBBY_QUEST = 1150000
# a type's settings as 4-byte words, PC (little-endian) to 360 (big-endian): L = one 32-bit value, H = two 16-bit values,
# h = 16-bit + two bytes, b = two bytes + 16-bit, B = four bytes. Learned 2026-12-22 by pairing objects at the same place in
# both copies of a map (scenery 199 pairs, benches 297, name boards 71, people 11, PP refills 5, save points 5, shop counters 20).
# Checked by turning every paired PC object and comparing it with the 360's copy (2026-12-22): name boards and PP refills come out
# identical; the words that still differ are the online game's own values (a bench's +8 byte, a person's second word, shop numbers).
LAYOUT = {4: 'HLBHLLLLLLL', 18: 'HLBLBLLLL', 40: 'BHHL', 45: 'LLLLLLLLLLLLLbBH', 53: 'LLLLBHLLLLLLL', 56: 'LLBLLLLLLL', 62: 'LHL'}
# scenery models: the PC's map files carry models from 500 up that the 360's lack; where both copies of a map have the object, the 360
# shows 575 as 53, 520 as 80 and every other 5xx as 51. Only models the 360's own lobbies use are kept (the rest are left out).
SCENERY_360 = {1, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 80, 81, 82, 84, 85}
SCENERY_PC = {575: 53, 520: 80}
KEEP = EM.KEEP
SRC = "request 2026-12-22: 'Import the online data'; the 2010 fan server's captures (data/scenes/%s); tools/online_lobbies.py"


def be(typ, raw, own=()):
    """A PC object's settings bytes in the 360's order. own: the scenery models the map's own file carries (added 2026-12-23), kept as they are."""
    lay = LAYOUT[typ]
    out = bytearray(raw)
    if typ == 4:
        m = struct.unpack('<h', raw[0:2])[0]
        if m not in own:
            m = SCENERY_PC.get(m, 51 if 500 <= m < 600 else m)
        if m not in SCENERY_360 and m not in own:
            return None
        raw = struct.pack('<h', m) + raw[2:]
        out = bytearray(raw)
    for i in range(0, len(raw) - len(raw) % 4, 4):
        w = raw[i:i + 4]
        k = lay[i // 4] if i // 4 < len(lay) else 'L'
        out[i:i + 4] = {'L': w[::-1], 'H': w[1::-1] + w[:1:-1], 'h': w[1::-1] + w[2:], 'b': w[:2] + w[:1:-1], 'B': w}[k]
    return bytes(out)


NPC_MODELS = {r['model'] for r in json.load(open(os.path.join(ROOT, 'sheets', 'npc_models.json'), encoding='utf-8'))['rows']}


def package(d):
    a = Q3.nbl_module().part(d[d.find(b'NML'):])
    ptrs = sorted(a['ptrs'])
    out = {}
    for f in a['files']:
        s, e = f['pos'], f['pos'] + f['size']
        out[f['name']] = Q.File(f['name'], a['body'][s:e], s, [x - s for x in ptrs if s <= x < e])
    return out


def captures(data):
    """Every map of the scenes: {file: block}, the lobby quests' warps as (code, quest, warp), every map's objects, and the
    names the scenes give to exact maps."""
    names, area_of = {}, {}
    for fn in os.listdir(os.path.join(data, 'scenes', 'junk')):
        if fn.endswith('-scene.xml'):
            x = ET.parse(os.path.join(data, 'scenes', 'junk', fn)).getroot()
            area_of[x.findtext('file')] = int(x.findtext('areaid'))
            for c in x.iter('configuration'):
                names.setdefault((x.findtext('file'), int(c.get('id'))), x.findtext('name'))
            names.setdefault((x.findtext('file'), None), x.findtext('name'))
    exact = {}
    for (fl, mp), nm in names.items():
        if mp is not None and area_of.get(fl) in QUESTS:
            exact.setdefault('xf_sn_%s%04d_00' % (QUESTS[area_of[fl]], mp), nm)
    blocks, raw_objects = {}, {}
    for fn in sorted(os.listdir(os.path.join(data, 'scenes'))):
        if not fn.endswith('.nbl'):
            continue
        for k, F in package(open(os.path.join(data, 'scenes', fn), 'rb').read()).items():
            if not k.startswith('set_r0'):
                continue
            area, maps = Q.read_set(F)
            code = Q.AREAS[area]
            for mp, mm in maps.items():
                f = 'xf_sn_%s%04d_00' % (code, mp)
                if f in blocks:
                    continue
                raw_objects[f] = mm['objects']
                b = {'map': mp, 'code': code, 'file': f, 'scene': fn, 'name': names.get((fn, mp)) or names.get((fn, None)),
                     'entrances': {}, 'doors': [], 'shops': [], 'npcs': [], 'objects': []}
                for ob in mm['objects']:
                    prm = ob.get('params') or {}
                    raw = bytes.fromhex(ob['raw']) if ob.get('raw') else None
                    if ob['type'] in KEEP and raw is not None:
                        conv = be(ob['type'], raw)
                        if conv is not None and (ob['type'] != 18 or struct.unpack('<h', raw[0:2])[0] in NPC_MODELS):
                            b['objects'].append(dict(ob, be=conv.hex()))
                    if ob['type'] == 26 and 'entry' in prm:
                        b['entrances'][prm['entry']] = (ob['pos'], ob['rot'][1])
                    elif ob['type'] == 27 and 'door' in prm:
                        b['doors'].append(dict(prm, pos=ob['pos'], ry=ob['rot'][1]))
                    elif ob['type'] == 45 and raw:
                        b['shops'].append({'pos': ob['pos'], 'raw': raw})
                    elif ob['type'] == 18 and raw:
                        b['npcs'].append({'pos': ob['pos'], 'ry': ob['rot'][1], 'model': struct.unpack('<h', raw[0:2])[0]})
                blocks[f] = b
    warps = []
    for fn in sorted(os.listdir(os.path.join(data, 'areadefinitions'))):
        quest = int(fn[:-4])
        if quest not in QUESTS:
            continue
        q = Q3.read_quest(package(open(os.path.join(data, 'areadefinitions', fn), 'rb').read())['quest.xnr'])
        warps += [(QUESTS[quest], quest, w) for w in q['warps']]
    return blocks, warps, raw_objects, exact


def slug(s):
    return re.sub(r'[^a-z0-9]+', '-', s.lower()).strip('-')


def main():
    data = sys.argv[1]
    write = 'write' in sys.argv[2:]
    blocks, warps, raw_objects, exact = captures(data)
    zp, zt, zs = EM.load('zones.json')
    ep, et, es = EM.load('exits.json')
    dp, dt, ds = EM.load('doors.json')
    cp, ct, cs = EM.load('counters.json')
    sp, st, ss = EM.load('shops.json')
    op, ot, os_ = EM.load('lobby_objects.json')
    lp, lt, ls = EM.load('lifts.json')
    places = [r for r in zs['rows'] if r.get('kind') == 'lobby']
    by_file = collections.defaultdict(list)
    for r in places:
        by_file[r['file']].append(r)
    template = next(r for r in zs['rows'] if r['id'] == 'neudaiz-yohmei')
    # their own lobby quest, as tools/full360_places.py's 1130000 / 1140000: no quest holds more zones than the full game's own lobbies
    next_zone = max([-1] + [r['zone'] for r in zs['rows'] if r.get('quest') == LOBBY_QUEST]) + 1
    added = collections.Counter()
    new = {r['id'] for r in zs['rows'] if r['id'].startswith('online-')}
    # 1. places
    for f, b in sorted(blocks.items()):
        if by_file.get(f) or not b['entrances']:
            continue
        name = exact.get(f) or ('%s (%s%04d)' % (b['name'], b['code'], b['map']) if b['name'] else f)
        pid = 'online-' + slug(name)
        if any(r['id'] == pid for r in zs['rows']):
            continue
        pos, facing = b['entrances'].get(0) or next(iter(b['entrances'].values()))
        city = CITY[b['code']]
        row = collections.OrderedDict()
        row['id'] = pid; row['quest'] = LOBBY_QUEST; row['zone'] = next_zone; row['area'] = EM.AREAS[b['code']]; row['map'] = b['map']; row['entry'] = 0
        row['file'] = f; row['name'] = name; row['spawn'] = [EM.r1(c) for c in pos]; row['dir'] = EM.r1(facing % 360); row['kind'] = 'lobby'
        row['init'] = list(template['init']); row['menu'] = re.sub(r'\s*\(.*\)$', '', name)[:15]; row['title'] = name; row['music'] = city[3]
        row['purpose'] = "The online game's %s (%s), from Sega's PC servers as a fan server kept it: its entrance 0 as the spawn" % (name, f)
        row['source'] = SRC % b['scene']
        zs['rows'].append(row); places.append(row); by_file[f].append(row); new.add(pid)
        next_zone += 1
        added['places'] += 1

    def place_at(f, x, z):
        cands = by_file.get(f, [])
        return min(cands, key=lambda r: (r['spawn'][0] - x) ** 2 + (r['spawn'][2] - z) ** 2) if cands else None
    # 2. warps (the lobby quests' own; only those touching a new place, so the cities the server already joins stay as they are)
    have = {r['id'] for r in es['rows']}
    for code, quest, w in warps:
        fr, to = w['from'], w['to']
        if fr['quest'] != 'this' or to['quest'] != 'this':
            continue
        a, b = blocks.get('xf_sn_%s%04d_00' % (code, fr['map'])), blocks.get('xf_sn_%s%04d_00' % (code, to['map']))
        if not a or not b:
            continue
        door = next((d for d in a['doors'] if d['door'] == fr['n'] and d['kind'] == 0), None)
        arrive = b['entrances'].get(to['n']) or b['entrances'].get(0)
        if not door or not arrive:
            continue
        src, dst = place_at(a['file'], door['pos'][0], door['pos'][2]), place_at(b['file'], arrive[0][0], arrive[0][2])
        if not src or not dst or src['id'] == dst['id'] or (src['id'] not in new and dst['id'] not in new):
            continue
        if any(r['place'] == src['id'] and math.hypot(r['at'][0] - door['pos'][0], r['at'][2] - door['pos'][2]) < 80 for r in es['rows']):
            continue
        wid = 'online-%s-to-%s-%d' % (src['id'].replace('online-', ''), dst['id'].replace('online-', ''), fr['n'])
        if wid in have:
            continue
        row = collections.OrderedDict()
        row['id'] = wid; row['place'] = src['id']; row['at'] = [EM.r1(c) for c in door['pos']]; row['radius'] = 25.0; row['low'] = EM.r1(door['pos'][1] - 15)
        row['to'] = dst['id']; row['arrive'] = [EM.r1(c) for c in arrive[0]]; row['dir'] = EM.r1(arrive[1] % 360)
        row['purpose'] = "The online lobby's door %d in %s to %s, arriving at its entrance %d" % (fr['n'], src['name'], dst['name'], to['n'])
        row['source'] = "request 2026-12-22 (online lobbies); quest %d warp (map %d door %d) -> (map %d entry %d); tools/online_lobbies.py" % (quest, fr['map'], fr['n'], to['map'], to['n'])
        es['rows'].append(row); have.add(wid)
        added['warps'] += 1
    # 3. mission counters in the new places, one per place: their planet's Extra Mode missions
    have_d, have_c = {r['id'] for r in ds['rows']}, {r['id'] for r in cs['rows']}
    num = max([FIRST_COUNTER - 1] + [r['counter'] for r in cs['rows'] if r['counter'] >= FIRST_COUNTER]) + 1
    counter_of = {r['id'][:-len('-counter')]: r['counter'] for r in cs['rows'] if r['id'].startswith('online-') and r['id'].endswith('-counter')}
    for f, b in sorted(blocks.items()):
        for d in b['doors']:
            if d['kind'] != 1:
                continue
            pl = place_at(f, d['pos'][0], d['pos'][2])
            if not pl or pl['id'] not in new:
                continue
            cid = pl['id'] + '-counter'
            city, bg, missions, _ = CITY[b['code']]
            if pl['id'] not in counter_of:
                counter_of[pl['id']] = num
                num += 1
            back = b['entrances'].get(d['entry']) or b['entrances'].get(0)
            row = collections.OrderedDict()
            row['id'] = 'door-%s-%d' % (cid, d['door']); row['place'] = pl['id']; row['pos'] = [EM.r1(c) for c in d['pos']]; row['rot'] = [0.0, EM.r1(d['ry'] % 360), 0.0]
            row['counter'] = counter_of[pl['id']]; row['entry'] = d['entry']; row['anim'] = d['anim']
            bx, cam = [EM.r1(v or 0) for v in d['box']], [EM.r1(v or 0) for v in d['camera']]
            row['box'] = bx[:4]; row['move'] = bx[4:7]; row['camera_box'] = cam[:4]; row['camera_move'] = cam[4:7]
            row['back'] = [EM.r1(c) for c in back[0]]; row['back_dir'] = EM.r1(back[1] % 360); row['only'] = 'always'
            row['purpose'] = "The online %s's mission counter (block door %d kind 1) with its trigger and camera boxes; players come back at its entrance %d" % (pl['name'], d['door'], d['entry'])
            row['source'] = SRC % b['scene']
            if row['id'] not in have_d:
                ds['rows'].append(row); have_d.add(row['id']); added['counter doors'] += 1
            if cid in have_c:
                continue
            row = collections.OrderedDict()
            row['id'] = cid; row['counter'] = counter_of[pl['id']]; row['city'] = city; row['missions_from'] = missions; row['open'] = False; row['list'] = 'missions'
            row['name'] = pl['name'].split(' (')[0].replace(' - ', '\n', 1)[:40]; row['text'] = 'Missions from\n' + pl['menu'] + '.'
            row['background'] = bg; row['cursor'] = [640, 425]
            row['purpose'] = "The online %s's mission counter: the online lists came from Sega's server and were not kept, so it lists counter %d's missions (its planet's Extra Mode list)" % (pl['name'], missions)
            row['source'] = SRC % b['scene']
            cs['rows'].append(row); have_c.add(cid)
            added['counters'] += 1
    # 4. shops in the new places: the counter and its clerk where the online game has them, selling the planet's Items list
    have_s = {r['id'] for r in ss['rows']}
    camera = next((r['camera'] for r in ss['rows'] if r['id'] == 'grm-weapons'), None) or ss['rows'][0]['camera']
    for f, b in sorted(blocks.items()):
        for sh in b['shops']:
            raw = sh['raw']
            pl = place_at(f, sh['pos'][0], sh['pos'][2])
            if not pl or pl['id'] not in new or not b['npcs']:
                continue
            online_shop, kind = struct.unpack('<h', raw[0x36:0x38])[0], raw[0x38]
            if kind == 14:
                continue
            clerk = min(b['npcs'], key=lambda n: math.hypot(n['pos'][0] - sh['pos'][0], n['pos'][2] - sh['pos'][2]))
            if not 0 <= clerk['model'] <= 127:
                continue
            sid = '%s-shop-%d' % (pl['id'], online_shop)
            if sid in have_s:
                continue
            group = SHOP_GROUP[b['code']]
            row = collections.OrderedDict()
            row['id'] = sid; row['place'] = pl['id']; row['city'] = CITY[b['code']][0]; row['shop'] = 2
            row['name'] = ('Grinding' if kind == 5 else 'Items') + ' (' + pl['name'] + ')'
            row['stage'] = 12; row['group'] = group if kind != 5 else 3; row['category'] = 2 if kind != 5 else 0; row['menu'] = 5 if kind == 5 else 0
            row['clerk'] = raw[0x35] % 10; row['model'] = clerk['model']
            row['pos'] = [EM.r1(c) for c in clerk['pos']]; row['ry'] = EM.r1(clerk['ry'] % 360); row['at'] = [EM.r1(c) for c in sh['pos']]
            row['radius'] = EM.r1(struct.unpack('<f', raw[0:4])[0] or 9.0); row['camera'] = list(camera)
            row['purpose'] = "The online %s's shop counter and its clerk (model %d, greeting %d) where the online game has them. Its online shop %d was a list Sega's server sent, kept nowhere, so it sells the planet's Items list (itemShopList group %d, category 2)" % (
                pl['name'], clerk['model'], raw[0x35], online_shop, group)
            row['source'] = SRC % b['scene']
            ss['rows'].append(row); have_s.add(sid)
            added['shops'] += 1
    # 4b. their items: the rows tools/shop_items.py writes for a counter with the same list (stage, category, group), copied
    ip, it, is_ = EM.load('shop_items.json')
    have_i = {r['id'] for r in is_['rows']}
    for r in ss['rows']:
        if not r['id'].startswith('online-') or r.get('menu', 0) != 0 or any(i['counter'] == r['id'] for i in is_['rows']):
            continue
        twin = next((x for x in ss['rows'] if not x['id'].startswith('online-') and x.get('menu', 0) == 0 and
                     (x['stage'], x['category'], x['group']) == (r['stage'], r['category'], r['group']) and
                     any(i['counter'] == x['id'] for i in is_['rows'])), None)
        if twin is None:
            continue
        for i in [i for i in is_['rows'] if i['counter'] == twin['id']]:
            row = collections.OrderedDict(i)
            row['id'] = '%s-%s' % (r['id'], i['item']); row['counter'] = r['id']
            if row['id'] not in have_i:
                is_['rows'].append(row); have_i.add(row['id'])
                added['shop items'] += 1
    # 5. people and fittings in every place with none yet (new places, the full game's), not the beta's own places
    beta = {r['id'] for r in zs['rows'] if not r['id'].startswith(('full-', 'online-'))}
    with_objects = {r['place'] for r in os_['rows'] if not r['id'].startswith('online-')}
    have_o = {r['id'] for r in os_['rows']}
    clerks = collections.defaultdict(list)
    for r in ss['rows']:
        clerks[r['place']].append(r['pos'])
    talkers = json.load(open(os.path.join(ROOT, 'sheets', 'talk_npcs.json'), encoding='utf-8'))['rows']
    for f, b in sorted(blocks.items()):
        for k, ob in enumerate(b['objects']):
            pl = place_at(f, ob['pos'][0], ob['pos'][2])
            if not pl or pl['id'] in with_objects or pl['id'] in beta:
                continue
            if ob['type'] == 18 and any(math.hypot(c[0] - ob['pos'][0], c[2] - ob['pos'][2]) < 6 for c in clerks[pl['id']]):
                continue        # a shop's clerk: shops.json places them
            if ob['type'] == 18 and any(t['place'] == pl['id'] and math.hypot(t['pos'][0] - ob['pos'][0], t['pos'][2] - ob['pos'][2]) < 15 for t in talkers):
                continue        # where one of the server's talking clerks stands (talk_npcs.json)
            oid = 'online-%s-%s-%d' % (pl['id'].replace('online-', ''), KEEP[ob['type']].replace(' ', '-'), k)
            if oid in have_o:
                continue
            row = collections.OrderedDict()
            row['id'] = oid; row['place'] = pl['id']; row['class'] = ob['class']; row['type'] = ob['type']
            row['pos'] = [EM.r1(c) for c in ob['pos']]; row['rot'] = [EM.r1(c or 0) for c in ob['rot']]; row['params'] = ob['be']
            row['purpose'] = "The online game's %s in %s, as Sega's PC servers sent it (settings bytes turned to the 360's order)" % (KEEP[ob['type']], pl['name'])
            row['source'] = SRC % b['scene']
            os_['rows'].append(row); have_o.add(oid)
            added['lobby objects'] += 1
    # 6. a lift stop for every new place on its city's network, its button where the online game has its own (type 60, the
    # 'where do you want to go' cube); players arrive 25 units from it toward the entrance
    have_l = {r['id'] for r in ls['rows']}
    taken = {r['uni'] for r in ls['rows']}
    for r in zs['rows']:
        if r['id'] not in new or 'lift-' + r['id'] in have_l:
            continue
        b = blocks[r['file']]
        cubes = [o for o in raw_objects[r['file']] if o['type'] == 60]
        if not cubes:
            continue
        cube = min(cubes, key=lambda o: math.hypot(o['pos'][0] - r['spawn'][0], o['pos'][2] - r['spawn'][2]))['pos']
        dx, dz = r['spawn'][0] - cube[0], r['spawn'][2] - cube[2]
        n = math.hypot(dx, dz) or 1.0
        at = [EM.r1(cube[0] + 25 * dx / n), EM.r1(cube[1]), EM.r1(cube[2] + 25 * dz / n)]
        uni = next(u for u in range(65, 255) if u not in taken and u not in (0x1A, 0x1B))
        taken.add(uni)
        row = collections.OrderedDict([('id', 'lift-' + r['id']), ('place', r['id']), ('menu', r['menu']), ('uni', uni), ('network', b['code']),
            ('cube', [EM.r1(c) for c in cube]), ('arrive', at), ('arrive_dir', EM.r1(math.degrees(math.atan2(-dx, -dz)) % 360)),
            ('purpose', "%s's button (where the online game has its own cube): back to the city and its other rooms" % r['name']),
            ('source', SRC % b['scene'])])
        ls['rows'].append(row); have_l.add(row['id'])
        added['lift stops'] += 1
    # 7. the full game's places named as the online game names them (only where a scene names that exact map)
    for r in zs['rows']:
        name = exact.get(r['file'])
        if not r['id'].startswith('full-') or not name or r['name'] == name:
            continue
        r['name'] = r['title'] = name; r['menu'] = name[:15]
        r['purpose'] = r.get('purpose', '') + "; named as the online game names it (2026-12-22, tools/online_lobbies.py)"
        for l in ls['rows']:
            if l['place'] == r['id']:
                l['menu'] = name[:15]
        added['places named'] += 1
    print(dict(added))
    for r in zs['rows']:
        if r['id'] in new or (r['id'].startswith('full-') and 'online_lobbies' in r.get('purpose', '')):
            print('  ', r['id'], r['file'], r['name'], 'zone', r['zone'])
    if write:
        for p, t, s in ((zp, zt, zs), (ep, et, es), (dp, dt, ds), (cp, ct, cs), (sp, st, ss), (op, ot, os_), (lp, lt, ls), (ip, it, is_)):
            EM.save(p, t, s)
        print('written')


if __name__ == '__main__':
    main()
