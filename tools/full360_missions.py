"""The Xbox 360 full game's offline missions as Level Editor missions (added 2026-12-21).

usage: python -I tools/full360_missions.py <quests360.json> <out.json>

quests360.json is what ~/psu-work/full360/quests360.py read from the full game's DATA/Quest (105 packs: 23 free missions, the story's
65 mission parts, its 14 story lobbies, tests). This writes one mission per free mission and per story part with playable blocks, built
block by block with tools/pspi_missions.py's builder (maps, titles, player starts, next/back/start/end doors at the game's block doors, warp
pads, enemy groups, boxes; boss arenas get a stand-in fight), the enemies as the server's 16 by sheets/full360_enemies.json. Left out:
the story lobbies (hubs the story script drives) and the test packs. Story parts with no name of their own are named by chapter and part.
"""
import json, struct, os, re, sys
from collections import Counter, OrderedDict

HERE = os.path.dirname(os.path.abspath(__file__))
# each block's music by its map's area (sheets/music_tracks.json track numbers; the full game's own area themes, which the DLC Importer's
# xbox360-full run copies into DATA; the server plays a track only when its file is there), added 2026-12-21: the missions were silent
AREA_MUSIC = {'sf': 55, 'mf': 55, 'sr': 63, 'sn': 62, 'sb': 61, 'sc': 54, 'sp': 53, 'sk': 58, 'st': 56, 'si': 57, 'sd': 60, 'sm': 59, 'sv': 59,
              'cy': 42, 'cx': 41, 'cg': 40, 'cz': 43, 'ss': 63, 'mc': 62, 'sl': 63, 'cm': 81}
# the full game's own choice (research/music, 2026-12-21: its shared music routine picks by area, and by map / 1000 for the infected variants;
# boss arenas by arena map in vw_Boss_Appear_End_Event, 66 when the arena is not listed)
INFECTED = {'sn': {1: 19}, 'sp': {1: 20, 2: 20}, 'mf': {1: 20, 2: 20}, 'sf': {1: 20, 2: 20}, 'sk': {1: 21, 2: 21}, 'si': {1: 20, 2: 20},
            'st': {1: 21}, 'sm': {1: 20, 2: 20}, 'sv': {1: 20, 2: 20}, 'sd': {1: 21, 2: 21}, 'sr': {1: 64}}
BOSS_MUSIC = {'bs0100': 67, 'bs0200': 69, 'bs0210': 69, 'bs0300': 71, 'bs0400': 68, 'bs0500': 72, 'bs0600': 70, 'bs0700': 73, 'bs0701': 73, 'bs0800': 74}
# the AOTI add-on's own maps and its music (added 2026-12-22: play_bgm tracks 122-141, game_patch.json music-table-*): Habirao F.D. (mc, its banks
# habirao/kinoko) xa_AREA_NEUDAIZ_FOREST; the worm cave arena bs1100 (ob_uxx_bso_mwcave) xa_BOSS_WARM; bs1400 (Electronic Brain) xa_BOSS_MOTHER;
# its other arenas its boss theme xa_ZACOBOSS2 (the beta's xa_BOSS_ZACO2 is 66). Paracabana Coast (sn80xx) takes xa_AREA_SEA (99) by hand in MongoDB.
AREA_MUSIC['mc'] = 126
BOSS_MUSIC.update({'bs1100': 133, 'bs1200': 137, 'bs1300': 137, 'bs1400': 132, 'bs1500': 137})


def music_of(code):
    """A block's track from its map code (e.g. sn1201): the arena's, the infected variant's, else the area's."""
    if code.startswith('bs'):
        return BOSS_MUSIC.get(code, 66)
    return INFECTED.get(code[:2], {}).get(int(code[2:]) // 1000) or AREA_MUSIC.get(code[:2], -1)
THING_KINDS = {4: 'scenery', 49: 'checkpoint', 50: 'heal', 62: 'pp'}      # sheets/map_objects.json kinds the Map object tool places
THING_LAST = {'scenery': 999, 'checkpoint': 8, 'heal': 8, 'pp': 19}      # its rows (first_row .. last_row) less the model base
STORY_COUNTER = 20      # counters.json guardians-counter: GUARDIANS HQ (colony-5), whose Story missions section lists category story
REAL_BOSSES = {0: 'de-ragan', 1: 'de-ragan', 2: 'onmagoug', 3: 'onmagoug'}     # BossText_AE row -> the sheets/bosses.json row whose fight it borrows (0 De Ragnus and 3 Dimmagolus: the beta's boss table has them, 8200E650 rows 0 and 3; their own moves are not worked out, so De Ragan's / Onmagoug's: experimental, 2026-12-21)
sys.path.insert(0, HERE)
import pspi_missions as P      # noqa: E402  (mission_blocks, clamp)


def pc_stand_ins():
    """tools/pc_enemy_rows.json's enemy -> server enemy (sheets/enemies.json id), as tools/patch_missions.py's lvtable() reads it: each row's
    stand_in, then its names entries (the beta's own enemies with rows of their own: Mizura, SEED-Venas, the SEED Guardians, Fullyen Curtz,
    AMF Heavy Infantry, Jaggo Amure). Added 2026-12-22, so a re-import of the full game's missions follows the same mapping."""
    d = json.load(open(os.path.join(HERE, 'pc_enemy_rows.json'), encoding='utf-8'))
    kin = {r['name']: r['stand_in'] for r in d['rows'] if r.get('stand_in')}
    kin.update({n: v['stand_in'] for n, v in d.get('names', {}).items()})
    return kin


def load_rules():
    sheet = json.load(open(os.path.join(HERE, '..', 'sheets', 'full360_enemies.json'), encoding='utf-8'))
    beta = {r['name']: r['id'] for r in json.load(open(os.path.join(HERE, '..', 'sheets', 'enemies.json'), encoding='utf-8'))['rows']}
    rules = [(re.compile(r['pattern'], re.I), r['enemy']) for r in sheet['rows']]
    ids = set(beta.values())
    for _, e in rules:
        assert e == 'same' or e in ids, 'full360_enemies.json: ' + e + ' is not one of sheets/enemies.json ids'

    def stand_in(name):
        if name in beta:            # an enemy the server has (since 2026-12-21 every one the full game's missions use: tools/full360_enemy_rows.py)
            return beta[name]
        for rx, e in rules:
            if rx.search(name or ''):
                return beta[name] if e == 'same' else e
        return 'pannon'
    return stand_in


def r0(b):
    v = b['variants'].get('r0') or {}
    return b['variants'][v['same_as']] if 'same_as' in v else v


def town(b):
    return (b.get('installed_as') or '')[6:8] in ('cg', 'cx', 'cy', 'cz')


def rescue_blocks(r, notes):
    """A story part whose dungeon sits behind a branch the story script picks (an exit to map 0/1 with no block of its own): the warps never
    reach it, so its blocks were left out (Rescue the Maiden kept only Ohtoku City). Its unreached blocks with a player start are chained from the
    one that leads out to the branch (else the first), following the exits' to_block, then any unreached boss gate block; town blocks with no
    enemies and no way on, which the script would have left, are dropped, and the part starts in the chain's first block at a start no warp
    arrives at. Added 2026-12-21 (the full-conversion missions check)."""
    by_no = {b['block']: b for b in r['blocks']}
    left = [b for b in r['blocks'] if not b.get('reached_by_warps') and b.get('installed_as') and r0(b).get('starts')]
    if not left:
        return
    branch = lambda b: any(e.get('to_block') is None and (e.get('to') or {}).get('map') in (0, 1) for e in b.get('exits', []))
    first = next((b for b in left if branch(b)), left[0])
    chain, todo = [], [first]
    while todo:
        b = todo.pop(0)
        if b in chain or b not in left:
            continue
        chain.append(b)
        todo = [by_no[e['to_block']] for e in b.get('exits', []) if e.get('to_block') in by_no] + todo
    gates = [b for b in left if b not in chain and any(o['type'] == 35 for o in r0(b).get('objects', []))]
    chain += gates
    reached = [b for b in r['blocks'] if b.get('reached_by_warps')]
    keep = [b for b in reached if not (town(b) and not r0(b).get('enemies') and not any(e.get('to_block') for e in b.get('exits', [])))]
    for b in chain:
        b['reached_by_warps'] = True
    if not keep:
        arrived = {a['entry'] for a in first.get('arrivals', [])}
        starts = [s['entry'] for s in r0(first)['starts']]
        r['start'] = {'quest': 'this', 'zone': first['zone'], 'map': first['map'], 'n': next((n for n in starts if n not in arrived), starts[0])}
    for b in reached:
        if b not in keep:
            b['reached_by_warps'] = False
    r['blocks'] = keep + chain + [b for b in r['blocks'] if b not in keep and b not in chain]
    notes['story dungeon blocks rescued from behind a branch'] += len(chain)


def area_level(r, fallback):
    """The full game's own enemy level for the mission: its first zone with a level above 1 that is not a lobby or boss arena (added 2026-12-21)."""
    for z in r.get('zones', []):
        lv = z.get('enemy_level')
        if isinstance(lv, int) and lv > 1 and z.get('area_code') not in ('99', 'bs') and not (z.get('area_code') or '').startswith('c'):
            return lv
    return fallback


def ranks_for(tag, need, enemy):
    """A free mission's ranks as the online game had them, C to S2 (added 2026-12-21; the offline packs only have C): each rank's enemies
    stronger (C, +15, +30, +50, +80 levels, at most 200), its required level 10 under its enemies' (never under the full game's own), the
    reward by the enemy level as before. Story parts keep the one rank."""
    steps = [('C', 0), ('B', 15), ('A', 30), ('S', 50), ('S2', 80)] if tag == 'free' else [('C', 0)]
    out = []
    for rank, up in steps:
        lv = P.clamp(enemy + up, 1, 200)
        out.append({'rank': rank, 'requiredLevel': need if up == 0 else max(need, lv - 10), 'enemyLevel': lv, 'reward': int(round((100 + 12 * lv) / 10.0)) * 10})
    return out


def main():
    src, dst = sys.argv[1], sys.argv[2]
    rule, kin = load_rules(), pc_stand_ins()
    ids = {r['id'] for r in json.load(open(os.path.join(HERE, '..', 'sheets', 'enemies.json'), encoding='utf-8'))['rows']}
    for n, e in kin.items():
        assert e in ids, 'pc_enemy_rows.json: ' + n + ' -> ' + e + ' is not one of sheets/enemies.json ids'
    # pc_enemy_rows.json first, then the rules, as tools/patch_missions.py picks for the PC patch's missions, so both imports play an enemy
    # alike (added 2026-12-22; load_rules itself is left as tools/online_missions.py uses it)
    stand_in = lambda name: kin[name] if name in kin else rule(name)
    q = json.load(open(src, encoding='utf-8'))
    # Extra Mode's counters (tools/extra_mode.py): a mission one of its tables lists goes on that counter and ends where it stands (added 2026-12-21)
    on_counter = {}
    tp = os.path.join(HERE, 'extra_mode_tables.json')
    if os.path.exists(tp):
        tabs = json.load(open(tp, encoding='utf-8'))
        doors = {r['counter']: r['place'] for r in json.load(open(os.path.join(HERE, '..', 'sheets', 'doors.json'), encoding='utf-8'))['rows'] if r.get('counter')}
        for t in tabs['tables']:
            num = tabs['first_counter'] + t['table']
            for qid in t['quests']:
                on_counter[qid] = (num, doors.get(num, ''))
    notes, skipped = Counter(), Counter()
    missions = []
    names = Counter()
    order = sorted(q['quests'], key=lambda r: (0 if r['role'] == 'free' else 1, r['id']))
    for r in order:
        if r['role'] not in ('free', 'story'):
            skipped[r['role']] += 1
            continue
        m = re.match(r'xf_qe_off_story(\d+)_dungeon(\d+)', r['id'])
        chapter, part = (int(m.group(1)), int(m.group(2))) if m else (None, None)
        # a block with no player start can't be entered (sp0001, sb0106 with no variants): left out, so the rest still builds (added 2026-12-21)
        dropped = [b for b in r['blocks'] if not r0(b).get('starts')]
        if dropped:
            r['blocks'] = [b for b in r['blocks'] if r0(b).get('starts')]
            notes['blocks with no player start, left out'] += len(dropped)
        if r['role'] == 'story':
            rescue_blocks(r, notes)
        # a story part that starts from its lobby (no start warp into a block of its own): its blocks in the order the game lists them
        if not any(b.get('reached_by_warps') for b in r['blocks']):
            for b in r['blocks']:
                b['reached_by_warps'] = True
            notes['blocks in listed order (no start warp into a block)'] += 1
        unmatched = [b for b in r['blocks'] if b.get('reached_by_warps') and not b.get('installed_as')]
        if unmatched:
            notes['blocks on a map in neither game, left out'] += len(unmatched)
        try:
            blocks = P.mission_blocks(r, stand_in, notes)
        except Exception as e:      # the builder's corner cases (pspi_missions.py): this part only
            skipped['builder: ' + type(e).__name__] += 1
            continue
        if not blocks:
            skipped['no playable blocks'] += 1
            continue
        # a boss the server can fight for real (De Ragan, Onmagoug: sheets/bosses.json): its arena gets no stand-in groups, its end door
        # opens as Demons Above's does, and the mission names the boss row to copy (tools/full360_bosses.py writes it), added 2026-12-21
        real = []
        for b in r['blocks']:
            v = b['variants'].get('r0') or {}
            if 'same_as' in v:
                v = b['variants'][v['same_as']]
            for o in v.get('objects', []):
                row = (o.get('params') or {}).get('boss_row') if o['type'] == 35 else None
                if row in REAL_BOSSES:
                    for i, blk in enumerate(blocks):
                        if blk['pspi']['zone'] == b['zone'] and blk['pspi']['map'] == b['map'] and not blk.get('boss'):      # the gate's own block, not another on the same map (2026-12-21)
                            blk['boss'] = REAL_BOSSES[row]
                            blk['enemies'] = []
                            for d in blk['doors']:
                                d.pop('afterFight', None)
                            real.append({'block': i + 1, 'boss': REAL_BOSSES[row], 'number': row})
                            notes['real boss: ' + REAL_BOSSES[row]] += 1
                            break
        if r['role'] == 'free':
            name = (r['name'] or r['id']).strip()
            req = r.get('requirements') or ''
            lm = re.search(r'level\s*(\d+)', req, re.I)
            need = int(lm.group(1)) if lm else 0
            enemy = P.clamp(area_level(r, need + 5 if need else 3), 1, 200)
            tag = 'free'
        else:
            name = (r['name'] or 'Story %d: part %d' % (chapter, part)).strip()
            need = 0
            enemy = P.clamp(area_level(r, 1 + (chapter - 1) * 5), 1, 200)
            tag = 'story'
        name = re.sub(r'[$.\x00]', '', ' '.join(name.split()))[:56]
        names[name] += 1
        if names[name] > 1:
            name = name[:52] + ' ' + str(names[name])
        location = ' '.join((r.get('subtitle') or blocks[0].get('title') or name).split())[:40]
        desc = ' '.join((r.get('description') or '').split())
        missions.append(OrderedDict([
            ('name', name), ('location', location), ('orders', desc[:200] or 'Clear the area.'),
            ('clearText', ' '.join((r.get('clear_text') or 'Mission cleared!').split())[:60]), ('maxRank', ranks_for(tag, need, enemy)[-1]['rank']),
            ('ranks', ranks_for(tag, need, enemy)),
            ('full360', {'pack': r['id'], 'quest_id': r['quest_id'], 'kind': tag, 'chapter': chapter, 'part': part}),
            ('blocks', blocks)]))
        if real:
            missions[-1]['bosses'] = real
        for blk in blocks:
            code = blk['map'][6:12]
            blk['music'] = music_of(code)
        if tag == 'story':
            # the story goes to GUARDIANS HQ (floor 5): its counter's Story missions list (category story), and ends there (added 2026-12-21:
            # 'remember story missions go on floor 5 at that counter that says story missions')
            missions[-1]['counter'], missions[-1]['endAt'], missions[-1]['category'] = STORY_COUNTER, 'colony-5', 'story'
        elif r['quest_id'] in on_counter:
            missions[-1]['counter'], missions[-1]['endAt'] = on_counter[r['quest_id']]
    # the free missions' keys, key terminals, laser fences and key doors (tools/full360_keys.py, added 2026-12-21): a door or fence the full game
    # opens after a fight, or never, is left out (the server has no door that waits on a fight; a shut door could wall off the way out)
    import full360_keys as K
    by_pack = {x['id']: x for x in q['quests']}
    for m in missions:
        if m['full360']['kind'] != 'free' or m['full360']['pack'] not in by_pack:
            continue
        got, _ = K.convert(by_pack[m['full360']['pack']], m)
        for i, blk in enumerate(m['blocks']):
            bn = i + 1
            blk['keys'] = [k for k in got['keys'] if k['block'] == bn]
            blk['fences'] = [f for f in got['fences'] if f['block'] == bn]
            blk['doors'] += [d for d in got['doors'] if d['block'] == bn and (d['made'].startswith('key door') or d['made'] == 'fight door')]
        # the full game's scenery, healing pads, PP refills and checkpoints of each block (the Level Editor's Map objects; added 2026-12-21)
        qb_of = {(x['zone'], x['map']): x for x in by_pack[m['full360']['pack']]['blocks']}
        for i, blk in enumerate(m['blocks']):
            qb = qb_of.get((blk['pspi']['zone'], blk['pspi']['map']))
            blk['things'] = []
            for o in (r0(qb).get('objects', []) if qb else []):
                kind = THING_KINDS.get(o['type'])
                if not kind or not o.get('raw'):
                    continue
                raw = bytes.fromhex(o['raw'])
                model = int.from_bytes(raw[0:2], 'big') if o['type'] == 4 else raw[0]
                scale = round(struct.unpack('>f', raw[4:8])[0], 3) if o['type'] == 4 and len(raw) >= 8 else 1.0
                if model > THING_LAST[kind] or not 0.05 < scale < 20:
                    continue
                blk['things'].append({'id': 'b%d-%s-%d' % (i + 1, kind, len(blk['things']) + 1), 'kind': kind, 'model': model, 'x': round(o['pos'][0], 2), 'y': round(o['pos'][1], 2),
                                      'z': round(o['pos'][2], 2), 'facing': round(o['rot'][1], 1), 'scale': scale})
            notes['map objects'] += len(blk['things'])
        notes['keys'] += len(got['keys'])
        notes['laser fences'] += len(got['fences'])
        notes['key doors'] += sum(1 for d in got['doors'] if d['made'].startswith('key door'))
        notes['fight doors'] += sum(1 for d in got['doors'] if d['made'] == 'fight door')
    out = {'made': 'tools/full360_missions.py from ' + os.path.basename(src), 'missions': missions,
           'summary': {'missions': len(missions), 'free': sum(1 for m in missions if m['full360']['kind'] == 'free'),
                       'story': sum(1 for m in missions if m['full360']['kind'] == 'story'),
                       'blocks': sum(len(m['blocks']) for m in missions),
                       'enemy_groups': sum(len(b['enemies']) for m in missions for b in m['blocks']),
                       'boxes': sum(len(b['boxes']) for m in missions for b in m['blocks']), 'on_extra_mode_counters': sum(1 for m in missions if 'counter' in m),
                       'skipped': dict(skipped), 'notes': dict(notes)}}
    json.dump(out, open(dst, 'w', encoding='utf-8'), ensure_ascii=False)
    print(json.dumps(out['summary'], ensure_ascii=False))


if __name__ == '__main__':
    main()
