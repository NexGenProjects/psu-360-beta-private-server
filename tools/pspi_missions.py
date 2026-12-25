"""Phantasy Star Portable 2 Infinity's missions as Level Editor missions (added 2026-12-19).

usage: python -I tools/pspi_missions.py <quests.json> <out.json>

quests.json is what ~/psu-work/pspi/quests.py read from the PSPI disc (blocks, their maps as installed by the DLC Importer, doors and
warps, player starts, enemy groups, boxes). This writes one mission a PSPI mission name (its C/B/A/S/infinity versions become the ranks
C/B/A/S/S2), laid out from its lowest rank: each block's map, title and player start, its next/back/start/end doors where PSPI's block doors
stand, its warp pads, its enemy groups (PSPI's enemies as the beta's, sheets/pspi_enemies.json) and its boxes. The Level Editor's
--import-missions saves them into MongoDB. Left out: PSPI's versus and mini games (quest kind 2), its test lobbies, keys, laser fences
and locked doors (every door opens), and its bosses (a boss arena gets its boss as a stand-in enemy group; the way out comes after it).
"""
import json, math, os, re, struct, sys
from collections import Counter, OrderedDict

HERE = os.path.dirname(os.path.abspath(__file__))
RANKS = ['C', 'B', 'A', 'S', '∞']
TO_RANK = {'C': 'C', 'B': 'B', 'A': 'A', 'S': 'S', '∞': 'S2'}


def load_rules():
    sheet = json.load(open(os.path.join(HERE, '..', 'sheets', 'pspi_enemies.json'), encoding='utf-8'))
    beta = {r['name']: r['id'] for r in json.load(open(os.path.join(HERE, '..', 'sheets', 'enemies.json'), encoding='utf-8'))['rows']}
    rules = [(re.compile(r['pattern'], re.I), r['enemy']) for r in sheet['rows']]
    ids = set(beta.values())
    for _, e in rules:
        assert e == 'same' or e in ids, 'pspi_enemies.json: ' + e + ' is not one of sheets/enemies.json ids'
    def stand_in(name):
        for rx, e in rules:
            if rx.search(name or ''):
                return beta[name] if e == 'same' else e
        return 'pannon'
    return stand_in


def clamp(v, lo, hi):
    return max(lo, min(hi, v))


def xyz(p):
    return {'x': round(p[0], 3), 'y': round(p[1], 3), 'z': round(p[2], 3)}


OWN = None      # tools/pspi_room.py: the pattern of the enemies the server has itself
ELEMENTS = {2: 'fire', 4: 'ice', 8: 'lightning', 0x10: 'ground', 0x20: 'light', 0x40: 'dark'}       # an entry's +2 (823D0FC8); 1 or anything else = its own


def entry_fields(e):
    """What an enemy entry says beyond who and how many (added 2026-12-23): {'element': its colour, unless it is the enemy's own (1)} and
    {'level': its level offset, unless 0}, from the readers' element_mask / level_delta or the raw 0x24 bytes (PSPI and the PC patch, little-endian:
    u16 at +2, s16 at +0x18). As a tuple of pairs, so rows can be told apart by it."""
    raw = bytes.fromhex((e.get('raw') or '').replace(' ', ''))
    mask = e.get('element_mask', struct.unpack_from('<H', raw, 2)[0] if len(raw) >= 0x1A else 1)
    level = e.get('level_delta', struct.unpack_from('<h', raw, 0x18)[0] if len(raw) >= 0x1A else 0)
    out = []
    if ELEMENTS.get(mask & 0xFF):
        out.append(('element', ELEMENTS[mask & 0xFF]))
    if level and -200 <= level <= 200:
        out.append(('level', level))
    return tuple(out)


def mission_blocks(q, stand_in, notes, order=None):
    # order: Infinity's own missions pass boss_gates.arena_order; the full game's and the patch's scripts lead on from an arena with no door, so theirs stay (2026-12-23)
    import boss_gates as G
    # a last arena no warp leads to is one the disc's script sends the party on to when the boss before it falls: Dark Falz's second fight (2026-12-23)
    listed = [b for b in q['blocks'] if (b.get('reached_by_warps') or order and b is q['blocks'][-1] and G.gates_of(b)) and b.get('installed_as')]
    if not listed:
        return None
    blocks = order(listed, notes) if order else listed
    index = {(b['zone'], b['map']): i for i, b in enumerate(blocks)}
    out = []
    for i, b in enumerate(blocks):
        v = b['variants'].get('r0') or {}
        if 'same_as' in v:
            v = b['variants'][v['same_as']]
        objs = v.get('objects', [])
        starts = {s['entry']: s for s in v.get('starts', [])}
        # player start: block 1 where the quest starts, the others where the block before leads in
        entry = None
        if i == 0:
            entry = q['start'].get('n', 0)
        else:
            prev = blocks[i - 1]
            for a in b.get('arrivals', []):
                f = a['from']
                if f.get('quest') == 'this' and f.get('zone') == prev['zone'] and f.get('map') == prev['map']:
                    entry = a['entry']; break
        s = starts.get(entry) or (next(iter(starts.values())) if starts else None)
        if s is None:
            notes['no player start'] += 1
            return None
        blk = {'map': b['installed_as'], 'title': (b.get('title') or '').strip('?') or 'Block %d' % (i + 1), 'spawn': dict(xyz(s['pos']), facing=round(s.get('facing', 0.0), 1)),
               'doors': [], 'enemies': [], 'boxes': [], 'pspi': {'zone': b['zone'], 'map': b['map'], 'psp': b.get('psp')}}

        def door_at(n):
            for o in objs:
                if o['kind'] == 'block_door' and o['params'].get('door') == n:
                    return o['pos'], o['rot'][1]
            if n >= 9:
                for o in objs:
                    if o['kind'] == 'boss_transporter':
                        return o['pos'], o['rot'][1]
            if n in starts:
                return starts[n]['pos'], starts[n].get('facing', 0.0)
            return None, 0.0

        boss = any(o['kind'] == 'boss_gate' for o in objs)      # known before the doors (the end door may come after the boss), 2026-12-21
        kinds_here = set()
        for ex in b.get('exits', []):
            to = ex['to']
            tb = ex.get('to_block')
            j = None
            if to.get('quest') == 'this':
                j = index.get((to.get('zone'), to.get('map')))
                if j is None and isinstance(tb, int) and tb - 1 < len(listed):
                    j = next((k for k, x in enumerate(blocks) if x is listed[tb - 1]), None)
                for c in ex.get('branch_candidates') or []:      # a branch PSPI picks while playing: its first candidate that is a block here
                    if j is None: j = index.get((c.get('zone'), c.get('map')))
            if j is not None and j == i + 1: kind = 'next'
            elif j is not None and j == i - 1: kind = 'back'
            elif j is None and to.get('quest') != 'this': kind = 'start' if i == 0 else 'end' if i == len(blocks) - 1 else None
            elif j is not None and j > i + 1: kind = 'next'
            else: kind = None
            if kind is None or kind in kinds_here:
                continue
            pos, facing = door_at(ex['door'])
            if pos is None:
                continue
            d = dict(xyz(pos), facing=round(facing, 1), kind=kind)
            if kind == 'back':
                tgt = blocks[j]['variants'].get('r0') or {}
                if 'same_as' in tgt: tgt = blocks[j]['variants'][tgt['same_as']]
                ts = {t['entry']: t for t in tgt.get('starts', [])}.get(to.get('n'))
                if ts:
                    d['arrive'] = dict(xyz(ts['pos']), facing=round(ts.get('facing', 0.0), 1))
            kinds_here.add(kind)
            blk['doors'].append(d)
        # a block with no door on or out (PSPI picks some at run time): one at its farthest start from the player's
        want = 'end' if i == len(blocks) - 1 else 'next'
        if want not in kinds_here:
            # a branching PSPI mission (rooms off a hub) played in a line: the way on stands at one of the block's own doorways that no
            # other door of ours took; with none free, the last block's way out comes after its last fight, else at the start farthest away
            taken = [(d['x'], d['z']) for d in blk['doors']]
            free = []
            for ex in b.get('exits', []):
                pos, facing = door_at(ex['door'])
                if pos is not None and all((pos[0] - x) ** 2 + (pos[2] - z) ** 2 > 60 ** 2 for x, z in taken):
                    free.append((pos, facing))
            if free:
                pos, facing = free[-1]
                blk['doors'].append(dict(xyz(pos), facing=round(facing, 1), kind=want, made='a doorway of this block'))
                notes[want + ' door at a free doorway'] += 1
            elif want == 'end' and v.get('enemies'):
                blk['doors'].append(dict(xyz(s['pos']), facing=0.0, kind='end', made='after the last fight', afterLast=True))
                notes['end after the last fight'] += 1
            elif want == 'end' and boss:
                blk['doors'].append(dict(xyz(s['pos']), facing=0.0, kind='end', made='after the boss'))
                notes['end after the boss'] += 1
            else:
                # the farthest spot PSPI puts anything on (a start, an enemy group, a box): never on the player's own start
                spots = [t['pos'] for t in starts.values()] + [g['spawn']['pos'] for g in v.get('enemies', []) if g.get('spawn')] + [o['pos'] for o in objs if o['kind'] == 'box']
                far = max(spots, key=lambda t: (t[0] - s['pos'][0]) ** 2 + (t[2] - s['pos'][2]) ** 2)
                blk['doors'].append(dict(xyz(far), facing=0.0, kind=want, made='the farthest spot'))
                notes[want + ' door at the farthest spot'] += 1
                if (far[0] - s['pos'][0]) ** 2 + (far[2] - s['pos'][2]) ** 2 < 80 ** 2: notes[want + ' door near the start (nothing farther)'] += 1
        for o in objs:
            if o['kind'] == 'warp_pad':
                off = o['params'].get('to_offset') or [0, 0, 0]
                if any(abs(c) > 1 for c in off):
                    p = o['pos']
                    blk['doors'].append(dict(xyz(p), facing=0.0, kind='warp', radius=clamp(o['params'].get('radius', 20) or 20, 10, 60),
                                             arrive=dict(xyz([p[0] + off[0] or 0.01, p[1] + off[1], p[2] + off[2]]), facing=0.0)))      # 0, 0, 0 reads as unset
            elif o['kind'] == 'box' and len(blk['boxes']) < 256:
                prm = o['params']
                blk['boxes'].append(dict(xyz(o['pos']), facing=round(o['rot'][1], 1), hits=clamp(prm.get('hits', 1) or 1, 1, 9), dropType=(prm.get('box_type') or 0) % 2))
        # enemy groups: every wave's enemies as rows, at most 10 a row and 30 a group
        n = 0
        for g in v.get('enemies', []):
            sp = g.get('spawn')
            if not sp:
                notes['enemy group with no spot'] += 1
                continue
            rows = []
            for w in g.get('waves', []):
                c = OrderedDict()
                for e in w.get('enemies', []):
                    # an enemy's own coloured and level offset lines stay apart: {enemy: {fields: count}} (added 2026-12-23)
                    f = c.setdefault(stand_in(e.get('enemy')), OrderedDict())
                    x = entry_fields(e)
                    f[x] = f.get(x, 0) + max(1, e.get('count', 1))
                for k, f in c.items():
                    left = 10
                    for n2, (x, cnt) in enumerate(f.items()):
                        # 'with': in the same wave as the row above (they are one enemy of one wave), so waves come as they did without the fields
                        if left > 0: rows.append([k, min(cnt, left), dict(x, **({'with': True} if n2 else {}))])
                        left -= min(cnt, left)
            total = 0; kept = []
            for k, cnt, x in rows:
                if total >= 30: break
                cnt = min(cnt, 30 - total); kept.append([k, cnt, x]); total += cnt
            if not kept:
                continue
            n += 1
            blk['enemies'].append(dict(xyz(sp['pos']), facing=round(sp.get('facing', 0.0), 1), id='b%d-fight-%d' % (i + 1, n),
                                       wake=round(clamp(sp.get('trigger_radius') or 200, 80, 600)), walk=round(clamp(sp.get('roam') or 200, 50, 600)), rows=kept))
        # a boss arena: PSPI's boss is no enemy group, so a stand-in fight stands where its gate is (its kind: sheets/pspi_enemies.json "boss")
        if boss and not blk['enemies']:
            gate = next(o for o in objs if o['kind'] == 'boss_gate')
            blk['enemies'].append(dict(xyz(gate['pos']), facing=0.0, id='b%d-boss' % (i + 1), wake=300, walk=400, rows=[[stand_in('boss:big'), 1, {}], [stand_in('boss:guards'), 4, {}]]))
            notes['boss arena given a stand-in fight'] += 1
        # a map loads at most 4 kinds of enemies: the rest play as the most common of those 4
        count = Counter()
        for g in blk['enemies']:
            for k, c, _ in g['rows']: count[k] += c
        keep = [k for k, _ in count.most_common(4)]
        if len(count) > 4:
            notes['blocks with more than 4 kinds'] += 1
            for g in blk['enemies']:
                g['rows'] = [[k if k in keep else keep[0], c, x] for k, c, x in g['rows']]
        for g in blk['enemies']:
            # up to 10 in all: one group, all out at once; more: waves, one row a wave (the Level Editor's "In waves (row by row)")
            if sum(r[1] for r in g['rows']) <= 10:
                merged = OrderedDict()
                for k, c, x in g['rows']:
                    x.pop('with', None)
                    f = merged.setdefault(k, OrderedDict())
                    f[tuple(x.items())] = f.get(tuple(x.items()), 0) + c
                g['rows'] = [[k, c, dict(x)] for k, f in merged.items() for x, c in f.items()]
                g['waves'] = False
            else:
                g['waves'] = True
            for r in g['rows']:
                for f in ('element', 'level'):
                    if f in r[2]: notes['enemy rows with ' + ('an element' if f == 'element' else 'a level offset')] += 1
            g['rows'] = [r if r[2] else r[:2] for r in g['rows']]      # [enemy, count], and a third part only when it says something
        if blk['enemies']:
            big = max(blk['enemies'], key=lambda g: sum(r[1] for r in g['rows']))
            for d in blk['doors']:
                if d['kind'] == 'end' and (boss or d.pop('afterLast', False)):
                    last = big if boss else blk['enemies'][-1]
                    d['afterFight'] = last['id']; d['x'], d['y'], d['z'] = last['x'], last['y'], last['z']
        for d in blk['doors']: d.pop('afterLast', None)
        out.append(blk)
    return out


def main():
    src, dst = sys.argv[1], sys.argv[2]
    sys.path.insert(0, HERE)
    import boss_gates as G      # real bosses for its boss arenas, as the other imports (added 2026-12-23)
    stand_in = load_rules()
    q = json.load(open(src, encoding='utf-8'))
    groups = OrderedDict()
    skipped = Counter()
    for m in q['quests']:
        if m.get('role') != 'mission' or not m.get('name'):
            skipped['not a mission'] += 1; continue
        if m['header'].get('kind') == 2:
            skipped['versus / mini game'] += 1; continue
        name = m['name'].strip()
        if name.startswith('Lobby'):
            skipped['test lobby'] += 1; continue
        rank = m.get('rank')
        base = name.rsplit(' ', 1)[0].strip() if rank and name.endswith(rank) else name
        key = base if rank else base + '\0' + (m.get('subtitle') or '') + '\0' + str(m['quest_id'])
        groups.setdefault(key, []).append(m)
    notes = Counter()
    missions = []
    used = Counter()
    for key, ms in groups.items():
        ms.sort(key=lambda m: RANKS.index(m['rank']) if m.get('rank') in RANKS else 0)
        lay = ms[0]
        blocks = mission_blocks(lay, stand_in, notes, G.arena_order)
        if not blocks:
            skipped['no playable blocks'] += 1; continue
        base = key.split('\0')[0]
        name = base
        if '\0' in key:          # the story's parts share a name: told apart by their place
            sub = (lay.get('subtitle') or '').strip()
            name = (base + ': ' + sub) if sub and sub.lower() != base.lower() else base
        name = re.sub(r'[$.\x00]', '', name).strip()[:56]
        used[name] += 1
        if used[name] > 1:
            name = name[:52] + ' ' + str(used[name])
        gates = G.real_bosses(lay['blocks'], blocks, 'pspi', notes, name)
        ranks = []
        for m in ms:
            r = TO_RANK.get(m.get('rank'), 'C')
            if any(x['rank'] == r for x in ranks): continue
            lv = clamp(m.get('enemy_level') or 1, 1, 200)
            ranks.append({'rank': r, 'requiredLevel': m.get('player_level_min') or 0, 'enemyLevel': lv, 'reward': int(round((100 + 12 * lv) / 10.0)) * 10})
        ranks.sort(key=lambda x: ['C', 'B', 'A', 'S', 'S2'].index(x['rank']))
        desc = ' '.join((lay.get('description') or '').split())
        missions.append({'name': name, 'location': (lay.get('subtitle') or base).strip()[:40], 'orders': desc[:200] or 'Clear the area.',
                         'clearText': (lay.get('clear_text') or 'Mission cleared!').strip()[:60], 'maxRank': ranks[-1]['rank'], 'ranks': ranks,
                         'pspi': {'quest_ids': [m['quest_id'] for m in ms], 'layout_from': lay['name'], 'kind': lay['header'].get('kind')}, 'blocks': blocks})
        if gates:
            missions[-1]['gates'] = gates
    out = {'made': 'tools/pspi_missions.py from ' + os.path.basename(src), 'missions': missions,
           'summary': {'missions': len(missions), 'blocks': sum(len(m['blocks']) for m in missions),
                       'enemy_groups': sum(len(b['enemies']) for m in missions for b in m['blocks']),
                       'boxes': sum(len(b['boxes']) for m in missions for b in m['blocks']), 'skipped': dict(skipped), 'notes': dict(notes)}}
    json.dump(out, open(dst, 'w', encoding='utf-8'), ensure_ascii=False)
    print(json.dumps(out['summary'], ensure_ascii=False))


if __name__ == '__main__':
    main()
