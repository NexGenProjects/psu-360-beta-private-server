"""The full game's keys, terminals, laser fences and key doors for the free missions (dev tool, never shipped; added 2026-12-21, from the research
prototype ~/psu-work/full360/research/keys/keys360.py; tools/full360_missions.py calls convert()): the full game's keys (type 31), key terminals (22), laser fences (17) and locked map doors (20)
of its free missions, turned into the Level Editor / server mission format (MongoDB PSU-Missions: the Missions row's "keys" and "fences",
the "<name> - Doors" rows of kind "door" with "key").

Run: python -I keys360.py  ->  keys360_out.json (per mission: keys, fences, doors, left_out with reasons) and a count on stdout.

What the full game's params mean (big-endian, from quests360.json raw; cross-checked over the 23 free quests):
  key 31 (0x18):   +0 kind (row of the key table 8203C250, the beta's own: piece flags match ImportedMissions.PieceFlag), +1 piece,
                   +2 u16 1 (or 0x0101/0), +4 u16 FFFF, +6 u16 piece flag (= PieceFlag(kind, piece)), +8 u16 the flag it appears on
                   (FFFF from the start; else an enemy group's clear flag), +0xA 7 u16 more waits (FFFF).
  terminal 22:     +0 model, +2 key kind, +3 1, +6 1-5, +8 f32 reach 15, +0xC 8 u16 piece flags of the kind, +0x1C 8 u16 flags it turns on.
  fence 17 (0x3C): +0 model, +1 wall, +4 u16 pair, +6 u16 second pair (FFFF none): two posts sharing a pair number get a wall;
                   +0xC 24 u16 flags that open it (on one post of the wall).
  door 20 (0x1C):  +0 u16 model, +4 locked (1 stays shut), +6 key kind (FF none), +0xC 8 u16 flags it waits on (all of them).
  enemy spawn 23/24/25: +0x5C u16 flag set when the group is beaten, +0x5E u16 flag it waits on, +0x63 group (quests.py names +0x5E
                   'wait_flag' correctly but +0x60 'end_flag' is not the clear flag: that is +0x5C).
  box 12:          +0x20 flags set when broken.
"""
import json, math, collections

Q = r'C:/Users/12175/psu-work/full360/quests360.json'
M = r'C:/Users/12175/psu-work/full360/full360_missions.json'
OUT = r'C:/Users/12175/psu-work/full360/research/keys/keys360_out.json'
NONE = 0xFFFF
KINDS = 13


def u16s(raw):
    b = bytes.fromhex(raw or '')
    return [int.from_bytes(b[i:i + 2], 'big') for i in range(0, len(b) - 1, 2)]


def flags(xs):
    return [x for x in xs if x != NONE]


def r0(b):
    v = b['variants'].get('r0') or {}
    return b['variants'][v['same_as']] if 'same_as' in v else v


def xyz(p):
    return {'x': round(p[0], 3), 'y': round(p[1], 3), 'z': round(p[2], 3)}


def dist(a, b):
    return math.hypot(a[0] - b[0], a[2] - b[2])


def pieces_of(kind):
    return 1 if kind < 5 else 2 if kind < 9 else 4


def convert(quest, mission):
    """One free quest and its full360_missions.json mission -> keys / fences / doors in the mission's format, and what was left out."""
    out = {'name': mission['name'], 'pack': quest['id'], 'keys': [], 'fences': [], 'doors': [], 'left_out': [], 'notes': []}
    cnt = collections.Counter()
    used_blocks = set()
    for qb in quest['blocks']:
        bn = next((i + 1 for i, blk in enumerate(mission['blocks']) if blk['pspi']['zone'] == qb['zone'] and blk['pspi']['map'] == qb['map']
                   and i + 1 not in used_blocks), None)
        objs = r0(qb).get('objects', [])
        mine = [o for o in objs if o['type'] in (31, 22, 17, 20)]
        if bn is None:
            if mine:
                for o in mine: cnt['lost: block not in the mission ' + o['kind']] += 1
                out['left_out'].append({'zone': qb['zone'], 'map': qb['map'], 'why': 'block not in the mission', 'objects': len(mine)})
            continue
        used_blocks.add(bn)
        blk = mission['blocks'][bn - 1]
        tag = 'b%d' % bn

        # enemy groups: clear flag (+0x5C) of each spawn object, matched to the mission's group by position
        clear = {}
        for o in objs:
            if o['type'] in (23, 24, 25):
                f = u16s(o['raw'])[0x5C // 2]
                if f == NONE: continue
                g = min(blk.get('enemies', []), key=lambda e: math.hypot(e['x'] - o['pos'][0], e['z'] - o['pos'][2]), default=None)
                if g is not None and math.hypot(g['x'] - o['pos'][0], g['z'] - o['pos'][2]) < 1.0:
                    clear.setdefault(f, g['id'])
                else:
                    clear.setdefault(f, None)            # a group the mission doesn't have (no enemies, boss block)
        # boxes: the mission's box ids by order (PspiMissions: b<n>-box-<k>), the flags each sets as it breaks
        boxflag = {}
        k = 0
        for o in objs:
            if o['kind'] == 'box':
                k += 1
                for f in (o.get('params') or {}).get('set_when_broken', []):
                    if k <= len(blk.get('boxes', [])): boxflag.setdefault(f, '%s-box-%d' % (tag, k))
        terms = [o for o in objs if o['type'] == 22]
        term_on = collections.defaultdict(list)          # flag -> terminals turning it on
        for t in terms:
            for f in flags(u16s(t['raw'])[14:22]): term_on[f].append(t)

        # keys: one number per key (a one-piece kind twice in a block is two keys), pieces of a 2/4-piece kind share one
        keys = [o for o in objs if o['type'] == 31]
        number_of = {}                                   # id(key obj) -> editor number
        taken = set()
        sets = []                                        # (kind, [key objs]) one per editor number
        for kind, ks in sorted(collections.defaultdict(list, {}).items()): pass
        bykind = collections.defaultdict(list)
        for o in keys: bykind[o['params']['key_kind']].append(o)
        for kind, ks in sorted(bykind.items()):
            if pieces_of(kind) == 1:
                for o in ks: sets.append((kind, [o]))
            else:
                cur = []
                for o in ks:
                    if any(x['params']['piece'] == o['params']['piece'] for x in cur) or len(cur) >= pieces_of(kind):
                        sets.append((kind, cur)); cur = []
                    cur.append(o)
                if cur: sets.append((kind, cur))
                if len(cur) != pieces_of(kind): cnt['key set with fewer pieces than its kind'] += 1
        for kind, ks in sets:
            n = kind if kind < KINDS and kind not in taken else next((i for i in range(KINDS) if i not in taken), None)
            if n is None:
                for o in ks: cnt['lost: key, no free number'] += 1
                continue
            taken.add(n)
            for o in ks: number_of[id(o)] = n
        # each terminal -> the number of its kind's key (the nearest set when there are several)
        term_number = {}
        for t in terms:
            kk = t['params'].get('key_kind')
            cands = [(kind, ks) for kind, ks in sets if kind == kk and id(ks[0]) in number_of]
            if not cands: continue
            kind, ks = min(cands, key=lambda c: min(dist(o['pos'], t['pos']) for o in c[1]))
            term_number[id(t)] = number_of[id(ks[0])]

        def opener(fs):
            """What turns these flags on: ('key', number, terminal), ('fight', group), ('box', box), ('unknown', flag)."""
            res = []
            for f in fs:
                if f in term_on and any(id(t) in term_number for t in term_on[f]):
                    t = next(t for t in term_on[f] if id(t) in term_number)
                    res.append(('key', term_number[id(t)], t))
                elif f in term_on: res.append(('terminal without key', f, None))
                elif f in clear: res.append(('fight', clear[f], None))
                elif f in boxflag: res.append(('box', boxflag[f], None))
                else: res.append(('unknown', f, None))
            return res

        # laser fences: walls between posts that share a pair number
        posts = [o for o in objs if o['type'] == 17]
        bypair = collections.defaultdict(list)
        for p in posts:
            r = u16s(p['raw'])
            for pr in (r[2], r[3]):
                if pr != NONE: bypair[pr].append(p)
        fence_keys = set()
        fn = 0
        for pr, ps in sorted(bypair.items()):
            if len(ps) == 1: continue
            if len(ps) > 2: cnt['fence pair with more than 2 posts'] += 1
            a, b = ps[0], ps[1]
            fs = sorted(set(flags(u16s(a['raw'])[6:30]) + flags(u16s(b['raw'])[6:30])))
            if not fs:
                cnt['lost: fence wall that never opens'] += 1
                out['left_out'].append({'block': bn, 'what': 'laser fence', 'at': xyz(a['pos']), 'why': 'no flag opens it'})
                continue
            op = opener(fs)
            ks = [o for o in op if o[0] == 'key']
            if op and all(o[0] == 'fight' for o in op) and len(set(o[1] for o in op)) == 1:
                # a fight fence: no terminal, it opens once that group is down (the server sets its switch then; added 2026-12-21)
                fn += 1
                pa = a['params']
                f = dict(id='%s-fence-%d' % (tag, fn), block=bn, locked=True, model=pa['model'], wall=pa['wall'], key=0, reach=30.0, afterFight=op[0][1],
                         terminal=dict(xyz(a['pos']), facing=0.0, model=0, locked=True), made='fight fence pair %d' % pr)
                f.update(xyz(a['pos'])); f.update({'x2': round(b['pos'][0], 3), 'y2': round(b['pos'][1], 3), 'z2': round(b['pos'][2], 3)})
                out['fences'].append(f)
                cnt['fight fence'] += 1
                continue
            if not ks:
                why = ', '.join('%s %s' % (o[0], o[1]) for o in op)
                cnt['lost: fence opened by ' + op[0][0]] += 1
                out['left_out'].append({'block': bn, 'what': 'laser fence', 'at': xyz(a['pos']), 'why': 'opens on ' + why + ' (the server opens fences only with a key at a terminal)'})
                continue
            _, number, t = ks[0]
            fn += 1
            pa, pb = a['params'], b['params']
            f = dict(id='%s-fence-%d' % (tag, fn), block=bn, locked=True, model=pa['model'], wall=pa['wall'], key=number, reach=30.0,
                     terminal=dict(xyz(t['pos']), facing=round(t['rot'][1], 1), model=t['params']['model'], locked=True), made='full game fence pair %d' % pr)
            f.update(xyz(a['pos'])); f.update({'x2': round(b['pos'][0], 3), 'y2': round(b['pos'][1], 3), 'z2': round(b['pos'][2], 3)})
            if math.hypot(f['x2'] - f['x'], f['z2'] - f['z']) < 10: out['notes'].append(f['id'] + ': shorter than 10 (the editor refuses it)')
            if pa['model'] > 49 or pa['wall'] > 49 or t['params']['model'] > 9: out['notes'].append(f['id'] + ': model out of the editor range')
            out['fences'].append(f)
            fence_keys.add(number)
            cnt['fence'] += 1

        # doors: a key door (its key byte, or flags its terminals turn on), a shut door (locked, nothing opens it); fight doors stay open
        door_keys = {}
        dn = 0
        for o in objs:
            if o['type'] != 20: continue
            p = o['params']
            sw = p['switches']
            number = None
            if p['key'] != 255:
                number = next((number_of[id(x)] for x in keys if x['params']['key_kind'] == p['key'] and id(x) in number_of), None)
                kind = 'key door (key byte)'
                if number is None: kind = 'key door with no key: shut'; number = 'shut'
            elif sw:
                op = opener(sw)
                ks = [x for x in op if x[0] == 'key']
                if ks and len(ks) == len(op):
                    number = ks[0][1]; kind = 'key door (terminal)'
                    if len(set(x[1] for x in ks)) > 1: out['notes'].append('%s door at %s needs keys %s; only %s kept' % (tag, xyz(o['pos']), [x[1] for x in ks], number))
                    door_keys[number] = max(door_keys.get(number, 0), dist(ks[0][2]['pos'], o['pos']))
                elif op and all(x[0] == 'fight' for x in op) and len(set(x[1] for x in op)) == 1:
                    # a fight door: shut until that group is down (the server sets the door's flag then; added 2026-12-21)
                    dn += 1
                    out['doors'].append(dict(_id='%s-door-%d' % (tag, dn), block=bn, kind='door', facing=round(o['rot'][1], 1), model=p['model'], locked=True,
                                             key=255, afterFight=op[0][1], made='fight door', **xyz(o['pos'])))
                    cnt['fight door'] += 1
                    continue
                else:
                    why = ', '.join('%s %s' % (x[0], x[1]) for x in op)
                    cnt['lost: door opened by ' + ('+'.join(sorted(set(x[0] for x in op))))] += 1
                    out['left_out'].append({'block': bn, 'what': 'door', 'at': xyz(o['pos']), 'why': 'opens on ' + why + ' (no fight/box switch on mission doors), left open'})
                    continue
            elif p['locked']:
                number = 'shut'; kind = 'shut door'
            else:
                cnt['plain door (not converted, opens for anyone)'] += 1
                continue
            dn += 1
            out['doors'].append(dict(_id='%s-door-%d' % (tag, dn), block=bn, kind='door', facing=round(o['rot'][1], 1), model=p['model'], locked=True,
                                     key=number, made=kind, **xyz(o['pos'])))
            cnt[kind] += 1
        # a shut door takes a number no key of the block has (the server keeps it locked with an unused game kind)
        for d in out['doors']:
            if d['block'] == bn and d['key'] == 'shut':
                d['key'] = next((i for i in range(KINDS) if i not in taken), 12)
                taken.add(d['key'])

        # keys out, now that the numbers' doors and fences are known
        for kind, ks in sets:
            if id(ks[0]) not in number_of: continue
            n = number_of[id(ks[0])]
            if n not in fence_keys and not any(d['block'] == bn and d['key'] == n for d in out['doors']):
                for o in ks:
                    cnt['lost: key opens nothing kept'] += 1
                out['left_out'].append({'block': bn, 'what': 'key %d (%d pieces)' % (n, len(ks)), 'at': xyz(ks[0]['pos']), 'why': 'its terminal opens nothing the server keeps (fight/unknown) or there is no terminal'})
                continue
            for o in ks:
                r = u16s(o['raw'])
                show = r[4]
                k = dict(id='%s-key-%d' % (tag, len([x for x in out['keys'] if x['block'] == bn]) + 1), block=bn, facing=round(o['rot'][1], 1), locked=True, kind=n,
                         appears='start', fight='', box='', reach=15.0, openReach=round(max(70.0, door_keys.get(n, 0) + 20), 1), **xyz(o['pos']))
                if show != NONE:
                    if show in clear and clear[show]:
                        k['appears'] = 'fight'; k['fight'] = clear[show]
                    elif show in boxflag:
                        k['appears'] = 'box'; k['box'] = boxflag[show]
                    else:
                        out['notes'].append('%s: appears on flag %d nothing in the mission sets; lies there from the start' % (k['id'], show))
                        cnt['key appear flag unresolved -> start'] += 1
                if flags(r[5:12]): out['notes'].append('%s: also waits on %s (left out)' % (k['id'], flags(r[5:12])))
                out['keys'].append(k)
                cnt['key (' + k['appears'] + ')'] += 1
        for t in terms:
            if id(t) not in term_number:
                cnt['terminal without a key of its kind'] += 1
    # the Level Editor's checks that bite (missionimporter/Data.cs Check)
    for bn in set(k['block'] for k in out['keys']):
        g = collections.Counter(k['kind'] for k in out['keys'] if k['block'] == bn)
        if sum(1 for v in g.values() if v >= 3) > 4 or sum(1 for v in g.values() if v >= 2) > 8 or max(g.values()) > 4:
            out['notes'].append('block %d: too many multi-piece keys for the editor' % bn)
        if sum(1 for k in out['keys'] if k['block'] == bn and k['appears'] != 'box') > 31:
            out['notes'].append('block %d: more than 31 start/fight pickups' % bn)
    for bn in set(f['block'] for f in out['fences']):
        if sum(1 for f in out['fences'] if f['block'] == bn) > 16: out['notes'].append('block %d: more than 16 fences' % bn)
    return out, cnt


def main():
    q = json.load(open(Q, encoding='utf-8'))
    m = json.load(open(M, encoding='utf-8'))
    free = [x for x in q['quests'] if x['role'] == 'free']
    total = collections.Counter(); res = []
    raw = collections.Counter()
    for quest in free:
        for b in quest['blocks']:
            for o in r0(b).get('objects', []):
                if o['type'] in (31, 22, 17, 20): raw[o['kind']] += 1
        mission = next((x for x in m['missions'] if (x.get('full360') or {}).get('pack') == quest['id']), None)
        if mission is None:
            res.append({'pack': quest['id'], 'why': 'no mission in full360_missions.json'}); total['quest with no mission'] += 1
            continue
        out, cnt = convert(quest, mission)
        out['count'] = dict(cnt); res.append(out); total.update(cnt)
    json.dump({'made': '2026-12-21 by research/keys/keys360.py (prototype, read only)', 'in_the_quests': dict(raw), 'total': dict(total), 'missions': res},
              open(OUT, 'w', encoding='utf-8'), indent=1)
    print('in the free quests:', dict(raw))
    for k, v in sorted(total.items()): print('%5d  %s' % (v, k))
    print('missions:', len(res), 'with keys:', sum(1 for r in res if r.get('keys')), 'with fences:', sum(1 for r in res if r.get('fences')),
          'with key doors:', sum(1 for r in res if any(d['made'].startswith('key door (') for d in r.get('doors', []))))


if __name__ == '__main__':
    main()
