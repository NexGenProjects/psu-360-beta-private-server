"""The online game's missions a 2010 fan PC server kept, as Level Editor missions (added 2026-12-22: 'we want the online ones to be playable').

usage: python -I tools/online_missions.py <fan server data folder> <quests360.json> <pspi quests.json> <out.json>
then:  "Level Editor.exe" --import-missions <dev> PSU-Missions <out.json> transfer-terminal --first-counter 400 --tag Online
       --label "Online Missions" --about "The online game's|missions"

What the fan server kept, and what this makes of it:
  missions/Sleeping-Warrior-S.nbl   a whole online mission zone (Relics, area sr): set_r0-r3.rel and enemy00_<map>_r0-r3.xnr of maps 102, 103,
                                    121, 112 (four random layouts of one rank, as the game picks one), no quest.xnr. Its blocks, doors, boxes,
                                    enemies (rows by the 360's su_EnemyLVTableZN: Golmoro, Badira, Polavohra, the Svaltus in 112) are the
                                    capture's r0. Filled in: the map order (the set file's: 102, 103, 121, 112, the Svaltus last), the doors
                                    (door 1 to the next map's entry 0, door 0 back to entry 1, as the full game's sr missions), its orders text, its ranks (C to S of
                                    tools/full360_missions.py's ranks for What is in the Ruins, the full game's own Relics mission).
  scenes/Mission-Counter-Parum      the online Parum Flyer Base counter: 34 quest.xnr (one per rank: zones, maps, warps, rewards, enemy levels)
                                    and table.rel's text (names, requirements, orders). No set or enemy files: those came with each mission.
                                    A mission is made where every map it uses has a layout in another quest (the full game's quests360.json
                                    first, else PSPI's quests.json, the same maps): the online warps and ranks, that quest's doors, starts,
                                    boxes and enemy groups. Made: Illusionary Shaft (sc7000-7002, PSPI's; C B A S; its way out stands at
                                    PSPI's boss transporter), Mad Creatures 2 (the third route: sf0102/0110/0103, the full game's; C to S2; the
                                    first route is the beta's own Mad Creatures), Scarred Planet (the second route: sl0101/0112/0110, PSPI's; C to S2).
                                    Not made: Mad Creatures' second route (sf0120, sf0121), Scarred Planet's first (sl0100, sl0111) and third (sl0102, sl0113): no file
                                    has those maps' layouts; Illusionary Shaft S2, Fire purification and the second Scarred Planet group were not
                                    captured.
They go on the Holtes City Flyer Base counter (322, Extra Mode's), where the online game had them.
Keys, laser fences and locked doors: the full game's where its layout is used (tools/full360_keys.py); every door opens on the others.
"""
import collections, json, os, re, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quests360 as Q3          # noqa: E402
import quests as Q              # noqa: E402  (little-endian File, read_set, read_enemies, block_order)
import online_lobbies as OL     # noqa: E402  (package: the fan server's little-endian packages)
import full360_missions as FM   # noqa: E402  (load_rules, ranks_for, area_level, music_of, THING_KINDS)
import pspi_missions as P       # noqa: E402  (mission_blocks, clamp)
import boss_gates as G          # noqa: E402  (real_bosses)

GAME_DATA = 'E:/Emulators/Xbox 360/Xenia PSU Private EMU/content/0000000000000000/534507E9/00080000/273E47091D5AA1211C9D63C11D5BC4FCC0DE7D7553/DATA'
COUNTER, END_AT = 322, 'parum-3'      # counters.json extra-counter-2: Holtes City Flyer Base, where the online game and the PC patch have them (was 2, 'transfer-terminal' until 2026-12-22)
LEAVE = {'quest': 2147483646, 'zone': 2, 'map': 4, 'n': 6}        # back to the city, as the full game's free missions
# the counter's missions: a group of table.rel, its variant (the first quest id) and its name here
# (Mad Creatures' first route, 1010000-1010004 on sf0101-0103, is the beta's own: sheets/missions.json mad-creatures-*, counter 2)
ONLINE = [(1060200, 'Illusionary Shaft'), (1010010, 'Mad Creatures (2nd route)'), (1010020, 'Mad Creatures 2'),
          (1015000, 'Scarred Planet (1st route)'), (1015010, 'Scarred Planet'), (1015020, 'Scarred Planet (3rd route)')]
# A map of the online game's whose number a Portable or Portable 2 Infinity map already has in the game's folders is there under a number of its own:
# sheets/dlc_import.json "renumber" of its source (added 2026-12-24: Beach Bum Beast, Snowcap Screamer and Illusionary Shaft (Online) played on the
# PSP's maps of the same numbers). own_code goes back, for what is known by the online game's number (the music).
NUMBERS = {a: b for s in json.load(open(os.path.join(HERE, '..', 'sheets', 'dlc_import.json'), encoding='utf-8'))['sources'] for a, b in s.get('renumber', {}).items()}
OWN = {b: a for a, b in NUMBERS.items()}
RANKS = ['C', 'B', 'A', 'S', 'S2']
SW_MAPS = [102, 103, 121, 112]
SRC = "request 2026-12-22 'we want the online ones to be playable'; the 2010 fan server's %s; tools/online_missions.py"


def psp_maps():
    """The names of the maps in the game's folders that are a PSP game's (the DLC Importer's lists): never an online quest's map, whatever their number."""
    out = set()
    for d in ('DLC-PSP', 'DLC-PSPI'):
        p = os.path.join(GAME_DATA, d, 'maps.json')
        if os.path.exists(p):
            out |= {m['name'] for m in json.load(open(p, encoding='utf-8-sig'))['maps']}
    return out


def game_file(code):
    """The file name (no .nbl) an online quest's map has in the game's folders."""
    return 'xf_sn_%s_00' % NUMBERS.get(code, code)


def own_code(map_file):
    """The online game's own code of a block's map file: xf_sn_sn9010_00 -> sn8010."""
    return OWN.get(map_file[6:12], map_file[6:12])


def variant(b):
    v = b['variants'].get('r0') or {}
    return b['variants'][v['same_as']] if 'same_as' in v else v


def layouts(quests360, pspi):
    """(area code, map) -> [(source, block)], the full game's first; only blocks with player starts and block doors."""
    out = collections.defaultdict(list)
    for src, path in (('full', quests360), ('pspi', pspi)):
        d = json.load(open(path, encoding='utf-8'))
        for q in (d['quests'] if isinstance(d, dict) else d):
            for b in q.get('blocks', []):
                v = variant(b)
                if v.get('starts') and any(o['kind'] == 'block_door' for o in v.get('objects', [])):
                    out[(b.get('area_code'), b.get('map'))].append((src, q['id'], b, q))
    return out


def pick(cands, doors, entries, leaving=frozenset()):
    """The layout with every door and entry the online warps use, most enemy groups first. A door out of the mission may stand where the
    layout has its boss transporter instead (PSPI's sc7002 ends at one where the online map has its door 1 out)."""
    def has(c):
        v = variant(c[2])
        ds = {o['params'].get('door') for o in v['objects'] if o['kind'] == 'block_door'}
        if any(o['kind'] == 'boss_transporter' for o in v['objects']):
            ds |= set(leaving)
        es = {s['entry'] for s in v['starts']}
        return doors <= ds and entries <= es
    ok = [c for c in cands if has(c)]
    return max(ok, key=lambda c: (c[0] == 'full', len(variant(c[2]).get('enemies', [])))) if ok else None


def capture_variant(objs, enemies):
    """A captured map as quests360.py writes a variant: starts, objects, enemy groups with their spawn."""
    spawns = {o['params']['group']: o for o in objs if o['type'] in (23, 24, 25) and 'params' in o}
    egs = []
    for g in enemies:
        sp = spawns.get(g['group'])
        g2 = collections.OrderedDict(g)
        g2['spawn'] = {'pos': sp['pos'], 'facing': sp['rot'][1], 'type': sp['type'], 'trigger_radius': sp['params']['trigger_radius'],
                       'roam': sp['params']['roam']} if sp else None
        egs.append(g2)
    return {'starts': [{'entry': o.get('params', {}).get('entry'), 'pos': o['pos'], 'facing': o['rot'][1]} for o in objs if o['type'] == 26],
            'objects': objs, 'enemies': egs}


def record(qid, name, q, layout_of, zone_layout=None):
    """A quests360.json-shaped quest from an online quest (zones, warps) and a layout per map; None if a map has none."""
    # zone_layout(zone, map): that zone's own layout of the map, asked first (added 2026-12-23: a story part lays one map out in several zones)
    real = [(z['zone'], m) for z in q['zones'] for m in z['maps']]
    area = {z['zone']: z for z in q['zones']}
    order, exits, branch = Q.block_order(q, set(real))
    psp = psp_maps()
    allb = order + [b for b in real if b not in order]
    blocks, missing, sources = [], [], []
    for i, (z, mp) in enumerate(allb):
        code = area[z]['area_code']
        doors = {n for n, _ in exits.get((z, mp), [])}
        entries = {w['to']['n'] for w in q['warps'] if w['to']['quest'] == 'this' and (w['to']['zone'], w['to']['map']) == (z, mp)}
        if (z, mp) == (q['start']['zone'], q['start']['map']):
            entries.add(q['start']['n'])
        leaving = {n for n, t in exits.get((z, mp), []) if t['quest'] != 'this'}
        lay = (zone_layout(z, mp) if zone_layout else None) or layout_of(code, mp, doors, entries, leaving)
        if lay is None:
            missing.append('%s%04d' % (code, mp))
            continue
        src, v, donor = lay
        sources.append((code, mp, src, donor))
        b = collections.OrderedDict(block=i + 1, reached_by_warps=i < len(order), zone=z, map=mp, area=area[z]['area'], area_code=code, title=None)
        f = game_file('%s%04d' % (code, mp))
        folder = None if f in psp else next((s for s in ('Scene', 'Scene2') if os.path.exists(os.path.join(GAME_DATA, s, f + '.nbl'))), None)
        if folder:
            b.update(map_file=f + '.nbl', installed_as=f, folder=folder, in_beta=folder == 'Scene')
        b['exits'] = []
        have = {o['params'].get('door') for o in v.get('objects', []) if o['kind'] == 'block_door'}
        for n, t in sorted(exits.get((z, mp), []), key=lambda x: x[0]):
            e = {'door': n if n in have or t['quest'] == 'this' else 9, 'to': t}      # 9 and up: the builder's boss transporter spot
            if t['quest'] == 'this' and (t['zone'], t['map']) in allb:
                e['to_block'] = allb.index((t['zone'], t['map'])) + 1
            elif t['quest'] != 'this':
                e['note'] = 'leaves the quest'
            b['exits'].append(e)
        b['arrivals'] = [{'from': w['from'], 'entry': w['to']['n']} for w in q['warps'] if w['to']['quest'] == 'this' and (w['to']['zone'], w['to']['map']) == (z, mp)]
        b['variants'] = {'r0': v}
        blocks.append(b)
    if missing:
        return None, missing, sources
    rec = collections.OrderedDict(id='online_%d' % qid, quest_id=qid, name=name, zones=q['zones'], warps=q['warps'], start=q['start'],
                                  leave=q.get('leave', LEAVE), fail=q.get('fail', LEAVE), blocks=blocks, role='free')
    return rec, [], sources


def sleeping_warrior(data):
    """Sleeping Warrior S as an online quest record: the capture's maps in the set file's order, linked door 1 -> next entry 0."""
    p = OL.package(open(os.path.join(data, 'missions', 'Sleeping-Warrior-S.nbl'), 'rb').read())
    lv = Q3.load_lvtable(GAME_DATA)
    area, maps = Q.read_set(p['set_r0.rel'])
    code = Q.AREAS[area]
    caught = {mp: capture_variant(maps[mp]['objects'], Q.read_enemies(p['enemy00_%04d_r0.xnr' % mp], lv)) for mp in SW_MAPS}
    warps = []
    for a, b in zip(SW_MAPS, SW_MAPS[1:]):
        warps.append({'from': {'quest': 'this', 'zone': 0, 'map': a, 'n': 1}, 'to': {'quest': 'this', 'zone': 0, 'map': b, 'n': 0}})
        warps.append({'from': {'quest': 'this', 'zone': 0, 'map': b, 'n': 0}, 'to': {'quest': 'this', 'zone': 0, 'map': a, 'n': 1}})
    warps.append({'from': {'quest': 'this', 'zone': 0, 'map': SW_MAPS[0], 'n': 0}, 'to': dict(LEAVE)})
    warps.append({'from': {'quest': 'this', 'zone': 0, 'map': SW_MAPS[-1], 'n': 1}, 'to': dict(LEAVE)})
    q = {'zones': [{'zone': 0, 'area': area, 'area_code': code, 'enemy_level': 0, 'maps': SW_MAPS}], 'warps': warps,
         'start': {'quest': 'this', 'zone': 0, 'map': SW_MAPS[0], 'n': 0}, 'leave': LEAVE, 'fail': LEAVE}
    return record(1011013, 'Sleeping Warrior S', q, lambda c, mp, d, e, l: ('capture', caught[mp], 'Sleeping-Warrior-S.nbl') if mp in caught else None)


def counter_quests(data):
    """The online Parum Flyer Base counter's quests: id -> (quest record, its table.rel text)."""
    d = open(os.path.join(data, 'scenes', 'Mission-Counter-Parum'), 'rb').read()
    quests, text = {}, {}
    for m in re.finditer(b'NML[LB]', d):
        try:
            p = OL.package(d[m.start():])
        except Exception:
            continue
        if 'quest.xnr' in p:
            q = Q3.read_quest(p['quest.xnr'])
            quests.setdefault(q['quest_id'], q)
            if 'text.bin' in p:
                text.setdefault(q['quest_id'], {'text': [l.replace('\n', ' ') for l in Q.text_lines(p['text.bin'].d)]})
    return quests, text


def rank_rows(qids, quests, text):
    """Each rank as the online quest has it: required level (its requirements text), enemy level (its zone), reward."""
    out = []
    for k, qid in enumerate(qids):
        q, t = quests[qid], text.get(qid, {})
        req = ' '.join(t.get('text', ['', '', ''])[2:3])
        m = re.search(r'LV\s*(\d+)\+?\s*Creatures', req) or re.search(r'members must be LV\s*(\d+)', req)
        need = int(m.group(1)) if m else 0
        lv = P.clamp(max(z['enemy_level'] for z in q['zones']), 1, 200)
        reward = q['reward'] or int(round((100 + 12 * lv) / 10.0)) * 10
        out.append({'rank': RANKS[k], 'requiredLevel': need, 'enemyLevel': lv, 'reward': reward})
    return out


def own_scenery(map_file):
    """The scenery models (row less 3000) a map's own obj_param.ynr carries in the game's DATA (added 2026-12-23): bs1100's cave is six of them,
    ob_uxx_bso_mwlight_on ... mwcave04 = 220-225, which stand on it as objects and were left out as models the 360 lacks."""
    p = next((os.path.join(GAME_DATA, s, map_file + '.nbl') for s in ('Scene', 'Scene2') if os.path.exists(os.path.join(GAME_DATA, s, map_file + '.nbl'))), None)
    f = Q3.package(open(p, 'rb').read()).get('obj_param.ynr') if p else None
    if f is None:
        return set()
    n, at = f.u32(f.root()), f.p(f.root() + 4)
    return {r - 3000 for r in (f.u32(at + 8 * i) for i in range(n)) if 3000 <= r < 4000}


def mission(rec, ranks, title, orders, clear, notes, stand_in, by_pack):
    blocks = P.mission_blocks(rec, stand_in, notes)
    if not blocks:
        return None
    # its boss arenas (tools/boss_gates.py): the free, pack, story and fan missions had only stand-ins, and an (Ultimate) copy, built by its own
    # call, gets its own gates (added 2026-12-23)
    gates = G.real_bosses(rec['blocks'], blocks, 'psu', notes, title)
    for blk in blocks:
        blk['music'] = FM.music_of(own_code(blk['map']))
        blk.setdefault('keys', []); blk.setdefault('fences', [])
    m = collections.OrderedDict([('name', title), ('location', rec['location']), ('orders', orders[:200] or 'Clear the area.'), ('clearText', clear[:60]),
                                 ('maxRank', ranks[-1]['rank']), ('ranks', ranks),
                                 ('online', {'quest_id': rec['quest_id'], 'sources': rec['sources']}), ('blocks', blocks),
                                 ('counter', COUNTER), ('endAt', END_AT)])
    if gates:
        m['gates'] = gates
    # the map objects (scenery, healing pads, PP refills, checkpoints) of a layout in the 360's byte order (the full game's)
    for i, blk in enumerate(blocks):
        qb = next((b for b in rec['blocks'] if (b['zone'], b['map']) == (blk['pspi']['zone'], blk['pspi']['map'])), None)
        blk['things'] = []
        if not qb or qb.get('_src') not in ('full', 'capture', 'patch'):
            continue
        own = own_scenery(blk['map']) if blk['map'][6:8] == 'bs' and qb['_src'] == 'patch' else ()      # a boss arena's own scenery (added 2026-12-23)
        for o in variant(qb).get('objects', []):
            kind = FM.THING_KINDS.get(o['type'])
            if not kind or not o.get('raw'):
                continue
            raw = bytes.fromhex(o['raw'])
            if qb['_src'] != 'full' and o['type'] in OL.LAYOUT:      # the PC's little-endian bytes in the 360's order (added 2026-12-22)
                raw = OL.be(o['type'], raw, own)
                if raw is None:         # a scenery model the 360 does not have
                    continue
            model = int.from_bytes(raw[0:2], 'big') if o['type'] == 4 else raw[0]
            scale = round(struct.unpack('>f', raw[4:8])[0], 3) if o['type'] == 4 and len(raw) >= 8 else 1.0
            if model > FM.THING_LAST[kind] or not 0.05 < scale < 20:
                continue
            blk['things'].append({'id': 'b%d-%s-%d' % (i + 1, kind, len(blk['things']) + 1), 'kind': kind, 'model': model, 'x': round(o['pos'][0], 2),
                                  'y': round(o['pos'][1], 2), 'z': round(o['pos'][2], 2), 'facing': round(o['rot'][1], 1), 'scale': scale})
    return m


def main():
    data, q360, pspi, dst = sys.argv[1:5]
    full_rule, pspi_rule = FM.load_rules(), P.load_rules()

    def stand_in(name):
        """The server's enemy for one of these: the full game's rules (sheets/full360_enemies.json), else PSPI's (pspi_enemies.json), as their
        own imports pick; PSPI's layouts carry PSPI's enemies (SpeedFlyZero...), which only its rules know."""
        a = full_rule(name)
        return a if a != 'pannon' or (name or '').lower() == 'pannon' else pspi_rule(name)
    lays = layouts(q360, pspi)
    full = json.load(open(q360, encoding='utf-8'))
    by_pack = {x['id']: x for x in full['quests']}
    notes, made, not_made = collections.Counter(), [], []

    def layout_of(code, mp, doors, entries, leaving):
        c = pick(lays.get((code, mp), []), doors, entries, leaving)
        return (c[0], variant(c[2]), c[1]) if c else None

    quests, text = counter_quests(data)
    for first, name in ONLINE:
        qids = [first + k for k in range(5) if first + k in quests]
        if not qids:
            not_made.append((name, 'not captured')); continue
        rec, missing, sources = record(first, name, quests[first], layout_of)
        if rec is None:
            not_made.append((name, 'no layout of ' + ', '.join(missing))); continue
        for b, s in zip(rec['blocks'], sources):
            b['_src'] = s[2]
        rec['sources'] = ['%s%04d: %s %s' % s for s in sources]
        t = text.get(first, {}).get('text', [])
        rec['location'] = {'sc': 'Illusionary Shaft', 'sf': 'Raffon Meadow', 'sl': 'Old Rozenom City'}.get(quests[first]['zones'][0]['area_code'], name)
        orders = ' '.join((t[3] if len(t) > 3 else '').split())
        m = mission(rec, rank_rows(qids, quests, text), name, orders, 'Mission cleared!', notes, stand_in, by_pack)
        if m is None:
            not_made.append((name, 'builder: no playable blocks')); continue
        made.append(m)
    rec, missing, sources = sleeping_warrior(data)
    for b, s in zip(rec['blocks'], sources):
        b['_src'] = s[2]
    rec['sources'] = ['%s%04d: %s %s' % s for s in sources]
    rec['location'] = 'Rozenom Relics'
    ruins = by_pack['xf_qe_off_fm_110_0']
    need = int((re.search(r'level\s*(\d+)', ruins.get('requirements') or '', re.I) or [0, 0])[1] or 0)
    # the counter lists every rank up to the highest (C, B, A as level 0/1 when only S is given), so C to S as Extra Mode's ranks have them
    ranks = [r for r in FM.ranks_for('free', need, P.clamp(FM.area_level(ruins, need + 5), 1, 200)) if r['rank'] != 'S2']
    m = mission(rec, ranks, 'Sleeping Warrior S', 'Clear the way through the Relics.',
                'Mission cleared!', notes, stand_in, by_pack)
    made.append(m)
    for m in made:
        for b in m['blocks']:
            notes['blocks'] += 1; notes['enemy groups'] += len(b['enemies']); notes['boxes'] += len(b['boxes'])
    out = {'made': 'tools/online_missions.py, ' + SRC % 'captures', 'missions': made,
           'summary': {'missions': [(m['name'], [r['rank'] for r in m['ranks']], len(m['blocks'])) for m in made], 'not_made': not_made, 'notes': dict(notes)}}
    json.dump(out, open(dst, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    print(json.dumps(out['summary'], ensure_ascii=False, indent=1))


if __name__ == '__main__':
    main()
