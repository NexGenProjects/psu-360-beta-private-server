"""The PC Clementine patch's Mission Packs (the online game's Ambition of the Illuminus missions, whole) as Level Editor missions
(added 2026-12-22: 'keep working', 'extend the 360 table, push it furthur').

usage: python -I tools/patch_missions.py <patch DATA folder> <out.json> [--free | --story | --fan <fan server data>] [--taken <names.txt>] [--layouts sb0111=3,sb0802=3]
--fan (added 2026-12-22): the fan server's Parum counter routes with no layout elsewhere, laid out from the patch's packs of the same maps (fan_routes);
      a map no pack has takes the full game's layout of it or of its twin map (TWINS, added 2026-12-22: Mad Creatures' second route).
--story (added 2026-12-22): Ambition of the Illuminus's story chapters (quest ids 213100-222199: two parts a chapter, three packs a part, taken as
ranks C, B, A) on the GUARDIANS counter's Story missions list (counter 20, category story, ending on GUARDIANS HQ's floor 5, as
tools/full360_missions.py puts the full game's story), and the event mission SEED-Form Purge (200110-200113) on its Event missions list.
The story's cutscenes and script scenes are not brought over: each part plays as its dungeon.
--free (added 2026-12-22, 'keep importing pc missions shops and so on but do not import models'): the online free missions instead of the Mission
Packs table: every pack with a quest id 300000-339999 (route = id // 10, rank = its last digit, as the packs), named by its own text; --taken: a
file of mission names already saved (one a line); a route whose name is one of them gets ' (Network)' after it.
then:  "Level Editor.exe" --import-missions <dev> PSU <out.json> transfer-terminal --first-counter 500 --per-counter 12 --tag Packs
       --label "Mission Packs" --about "The online game's|Mission Packs"

The patch (E:/Phantasy Star Universe/PSU Clementine/PSU Game Works Here: PSUEx.dll, DATA of 2025-11-28) carries the online missions whole, one
AFS pack per rank of each route (file names md5 of their names, like all the PC's DATA): quest_<lang>.nbl (quest.xnr: zones, warps, start;
text.bin: name, place, requirements, orders; text_result.bin: the clear text) and zone<NN>_<lang>.nbl (set_r0-r3.rel, enemy00_<map>_r0-r3.xnr).
They are the PC's little-endian files. Two table packs list them on the Club Commune's "Mission Packs" counters (Mission Pack 1, 2, the
Vehicle Pack; 4, 5). This makes one mission per route, the English (_ae) files:
  layout  the rank C pack's own r0 sets and enemies (starts, block doors, boxes, enemy groups), its warps, its start; maps a zone does not
          list (a boss arena) come from that zone's set file
  ranks   each rank's pack: required level (its requirements text), enemy level (its zone), reward; C to S2, the beta's ranks (S3, S4 left out)
  enemies their EnemyLVTable rows by the 360's table (rows 0-84) and tools/pc_enemy_rows.json (rows 85-128, from PSPI's table and AOTI 360's);
          the Illuminus' enemies can't spawn in the beta (AOTI 360's package has their models, no 360 program their code: added 2026-12-22),
          so each is played by the server's enemy its pc_enemy_rows.json stand_in (or names entry) names, else
          by sheets/full360_enemies.json and pspi_enemies.json as the other imports pick
Left out: a route whose map is not in the game's DATA (Ohtori Castle's st8100-8504 and st9650, Granigs Peak's sv8000 and sv9752, Virtual
Space's sl9000-9001, Paracabana's sn8010-8020: the PC's own map files, which the DLC Importer's clementine source brings over), the Vehicle Pack (vehicles), and every
pack that no Mission Pack table lists.
"""
import collections, json, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import afs as A                 # noqa: E402
import quests360 as Q3          # noqa: E402
import quests as Q              # noqa: E402
import online_lobbies as OL     # noqa: E402
import online_missions as OM    # noqa: E402  (record, capture_variant, mission, stand-ins, GAME_DATA, LEAVE)
import full360_missions as FM   # noqa: E402
import pspi_missions as P       # noqa: E402

TABLES = {'a4d382d5bd4033a1264755bc1801a1c3': 'Mission Packs 1, 2', '83cf9ee8c2d5b579a3ee320cd6334733': 'Mission Packs 4, 5'}
# where the patch lists them (added 2026-12-22, 'you should see it in the offline pc patch where these all go'): the Mission Packs on Club Commune's
# two counters (Clyez City 3F Lounge), the free missions on Extra Mode's six (its fa_qe_table0000-0005.afs, names md5 with '.' as 'a')
PACK_COUNTER = {'Mission Packs 1, 2': (326, 'colony-3-lounge'), 'Mission Packs 4, 5': (327, 'colony-3-lounge')}
FREE_TABLES = {'a736d04bd9ed056e513c4ef2f1475693': (320, 'colony-4'), '3e9f2c73d1ddec43f243eab595ad0857': (321, 'colony-4'),
               'a4362329cfaa12271298fef02d726832': (322, 'parum-3'), 'a61c9f161f8e1f8414a33310e14f4565': (323, 'parum-2'),
               '0ff362f1701098dafc1efe5c40745575': (324, 'neudaiz-1'), 'f08026991f684747413daafab7a4b232': (325, 'dagora-1')}
VEHICLES = {'Floader Rush', 'Lunga Rodeo', 'Striking Out'}
# A story fight whose script moves the player first (added 2026-12-23): Illuminus Ambition 1's zone 5 puts the entrance and Lucaim Nave's spawn on the one
# spot (0, 0, 575), and its script starts the fight (by the event area at z 243, it seems). With no script he stands where the script's talk is (its marker 0x69,
# 10, 0, 250) facing the entrance, and the way on is the block's own lift door (-25, 30, -290), not the spot the player arrives on.
STORY_SPOTS = {('Illuminus Ambition 1', 5, 5): {'fight': {'x': 10.0, 'y': 0.0, 'z': 250.0, 'facing': 0.0},
                                               'next': {'x': -25.0, 'y': 31.0, 'z': -275.0, 'facing': 0.0, 'made': "the block's own lift door"}}}

RANKS = ['C', 'B', 'A', 'S', 'S2']
LOCATION = {'sb': 'Rykros', 'sc': 'Military Metro Linear', 'sn': 'Paracabana Coast', 'sr': 'West Kugu Desert', 'sp': 'Il Cabo Base',
            'sk': 'Mizuraki', 'st': 'Kokuran Temple', 'sd': 'West Kugu Desert'}


# each block's music (added 2026-12-22, so a re-import keeps the AOTI music set in MongoDB PSU-Missions by ~/psu-work/items/music/mset):
# tools/full360_missions.py's map rule (FM.music_of: Habirao F.D. mc 126, the arenas bs1100 133, bs1400 132, bs1500 137), and Paracabana
# Coast's AOTI maps (sn80xx) xa_AREA_SEA (99), which music_of leaves at the area's 62 (no other import uses those maps with music_of)
SEA_MAPS, SEA_MUSIC = 'sn80', 99


def music_of(code):
    return SEA_MUSIC if code.startswith(SEA_MAPS) else FM.music_of(code)


def set_music(made):
    for m in made:
        for b in m['blocks']:
            b['music'] = music_of(OM.own_code(b['map']))


def entry(path, name):
    fh = open(path, 'rb')
    for nm, o, s in A.afs(path):
        if nm == name:
            fh.seek(o)
            return fh.read(s)
    return None


def lvtable():
    """The 360's enemy level table (rows 0-84) and pc_enemy_rows.json past it."""
    t = Q3.load_lvtable(OM.GAME_DATA)
    ext = json.load(open(os.path.join(HERE, 'pc_enemy_rows.json'), encoding='utf-8'))['rows']
    for r in ext:
        if r['row'] not in t and r['name']:
            t[r['row']] = [{'name': r['name'], 'name_index': None, 'levels': r['levels']}]
    d = json.load(open(os.path.join(HERE, 'pc_enemy_rows.json'), encoding='utf-8'))
    kin = {r['name']: r['stand_in'] for r in ext if r.get('stand_in')}
    kin.update({n: v['stand_in'] for n, v in d.get('names', {}).items()})      # enemies with no row of their own (added 2026-12-22)
    return t, kin


def table_quests(data):
    """The quest ids the Mission Pack tables list, in their order: id -> (table, the mission's name there)."""
    out = collections.OrderedDict()
    for f, label in TABLES.items():
        p = OL.package(entry(os.path.join(data, f), 'table_ae.nbl'))
        for n in sorted(k for k in p if k.endswith('.nbl')):
            sub = OL.package(p[n].d)
            name = Q.text_lines(sub['text.bin'].d)[0].replace('\n', ' ') if 'text.bin' in sub else ''
            out.setdefault(Q3.read_quest(sub['quest.xnr'])['quest_id'], (label, name))
    return out


def free_counters(data):
    """route (quest id // 10) -> (counter, the lobby it stands in), as the patch's Extra Mode tables list the free missions."""
    out = {}
    for f, at in FREE_TABLES.items():
        nm = next(n for n, _, _ in A.afs(os.path.join(data, f)) if n.endswith('_ae.nbl'))
        p = OL.package(entry(os.path.join(data, f), nm))
        for n in (k for k in p if re.match(r'\d{4}\.nbl$', k)):
            out[Q3.read_quest(OL.package(p[n].d)['quest.xnr'])['quest_id'] // 10] = at
    return out


def read_pack(path, lv, pick=None):
    """One rank of a route: its quest, text and every map's layout: r0, or the one pick names, {(area code, map): layout number}
    (added 2026-12-23: the packs have four layouts, r0-r3, a block; Darbelan stands only in r3)."""
    qp = OL.package(entry(path, 'quest_ae.nbl'))
    q = Q3.read_quest(qp['quest.xnr'])
    text = [l.replace('\n', ' ') for l in Q.text_lines(qp['text.bin'].d)] if 'text.bin' in qp else []
    result = [l.replace('\n', ' ') for l in Q.text_lines(qp['text_result.bin'].d)] if 'text_result.bin' in qp else []
    layouts = {}
    for nm, _, _ in A.afs(path):
        m = re.match(r'zone(\d+)_ae\.nbl$', nm)
        if not m:
            continue
        z = int(m.group(1))
        zp = OL.package(entry(path, nm))
        if 'set_r0.rel' not in zp:
            continue
        area, maps = Q.read_set(zp['set_r0.rel'])
        zone = next((x for x in q['zones'] if x['zone'] == z), None)
        if zone is not None and not zone['maps']:
            zone['maps'] = list(maps)        # a zone the quest lists without maps (a boss arena): its set file's
        for mp, mm in maps.items():
            r = (pick or {}).get((Q.AREAS[area], mp), 0)
            if r:
                if 'set_r%d.rel' % r not in zp:
                    raise SystemExit('%s zone %d has no layout r%d' % (os.path.basename(path), z, r))
                mm = Q.read_set(zp['set_r%d.rel' % r])[1][mp]
            en = zp.get('enemy%02d_%04d_r%d.xnr' % (0, mp, r)) or zp.get('enemy%02d_%04d_r%d.xnr' % (z, mp, r))
            layouts[(Q.AREAS[area], mp)] = OM.capture_variant(mm['objects'], Q.read_enemies(en, lv) if en else [])
            layouts[(z, Q.AREAS[area], mp)] = layouts[(Q.AREAS[area], mp)]      # and by zone (added 2026-12-23: zones 5 and 6 of Illuminus Ambition 1 share ss0005;
            # by map alone the last zone's layout took the other's place, and its fight, Lucaim Nave, was lost)
    return q, text, result, layouts


# --fan (added 2026-12-22, 'Keep looking to see if there is more missions to setup'): the 2010 fan server's online Parum Flyer Base counter
# routes tools/online_missions.py could not lay out (no layout in the full game or PSPI), laid out from this patch's own pack of the same
# route (the online free missions carry the same maps, ranks A and S only); the counter's own ranks (C to S2: levels, requirements, rewards).
FAN = [(1010010, 'Mad Creatures', 'Mad Creatures Route 2 (Online)'), (1015000, 'Scarred Planet', 'Scarred Planet Route 1 (Online)'),
       (1015020, 'Scarred Planet', 'Scarred Planet Route 3 (Online)')]
# A map no patch pack lays out (added 2026-12-22, 'swarm', 'Keep looking to see if there is more missions to setup'): the full game's own layout
# of it (quests360.json, tools/online_missions.py's pick: every door and entry the online warps use), else the full game's layout of its twin,
# the same block under another number with other lighting. Mad Creatures' second route (sf0110, sf0120, sf0121) has no layout in any file
# (full game, PSU Offline PC, the patch, the 2020 Clementine, AOTI 360, the fan server); sf0120 and sf0121 are the full game's sf1120 and
# sf1121 (Burning Plains, Meadow Purify 2): the same collision.ynr bar 16-17 bytes and the same LndRoute.rel, which twin() checks before use.
FULL_Q360 = os.path.join(os.path.expanduser('~'), 'psu-work', 'full360', 'quests360.json')
PSPI_Q = os.path.join(os.path.expanduser('~'), 'psu-work', 'pspi', 'quests.json')
TWINS = {('sf', 120): ('sf', 1120), ('sf', 121): ('sf', 1121)}


def twin(code, a, b):
    """True when map b is map a's block: the same LndRoute.rel and a collision.ynr of the same size within 64 bytes (added 2026-12-22)."""
    def pkg(mp):
        f = 'xf_sn_%s%04d_00.nbl' % (code, mp)
        p = next((os.path.join(OM.GAME_DATA, s, f) for s in ('Scene', 'Scene2') if os.path.exists(os.path.join(OM.GAME_DATA, s, f))), None)
        return Q3.package(open(p, 'rb').read()) if p else {}
    x, y = pkg(a), pkg(b)
    if not all(k in x and k in y for k in ('collision.ynr', 'LndRoute.rel')):
        return False
    cx, cy = x['collision.ynr'].d, y['collision.ynr'].d
    return x['LndRoute.rel'].d == y['LndRoute.rel'].d and len(cx) == len(cy) and sum(1 for i in range(len(cx)) if cx[i] != cy[i]) < 64


def fan_routes(data, dst, fan):
    lv, kin = lvtable()
    full_rule, pspi_rule = FM.load_rules(), P.load_rules()
    stand_in = lambda n: kin.get(n) or (lambda a: a if a != 'pannon' or (n or '').lower() == 'pannon' else pspi_rule(n))(full_rule(n))
    quests, text = OM.counter_quests(fan)
    want = {(z['area_code'], mp) for first, _, _ in FAN for z in quests[first]['zones'] for mp in z['maps']}
    cands = collections.defaultdict(list)       # (area code, map) -> [(same route, quest id, pack)]
    for f in sorted(os.listdir(data)):
        p = os.path.join(data, f)
        if f in TABLES or os.path.getsize(p) < 64 or open(p, 'rb').read(4) != b'AFS\x00' or not any(n == 'quest_ae.nbl' for n, _, _ in A.afs(p)):
            continue
        q = Q3.read_quest(OL.package(entry(p, 'quest_ae.nbl'))['quest.xnr'])
        maps = [(z['area_code'], mp) for z in q['zones'] for mp in z['maps']]
        for k in set(maps) & want:
            cands[k].append((maps, q['quest_id'], p))
    notes, made, not_made, read = collections.Counter(), [], [], {}
    full_lays = OM.layouts(FULL_Q360, PSPI_Q)       # (added 2026-12-22) the full game's and PSPI's layouts, for maps no pack has
    twins_ok = {}

    def layout(p):
        if p not in read:
            read[p] = read_pack(p, lv)[3]
        return read[p]
    for first, base, title in FAN:
        fq = quests[first]
        route = [(z['area_code'], mp) for z in fq['zones'] for mp in z['maps']]

        def layout_of(code, mp, doors, entries, leaving):
            # the pack of the same route (its maps in the same order) first, its lowest rank; else any pack with the map
            for maps, qid, p in sorted(cands.get((code, mp), []), key=lambda c: (c[0] != route, c[1])):
                v = layout(p).get((code, mp))
                if v is not None:
                    return 'patch', v, os.path.basename(p)
            # else the full game's layout of the map, then of its twin (added 2026-12-22); the block keeps the online map's file
            for k in [(code, mp)] + ([TWINS[(code, mp)]] if (code, mp) in TWINS else []):
                c = OM.pick(full_lays.get(k, []), doors, entries, leaving)
                if c is None:
                    continue
                if k != (code, mp):
                    if k not in twins_ok:
                        twins_ok[k] = twin(code, mp, k[1])
                    if not twins_ok[k]:
                        continue
                return c[0], OM.variant(c[2]), '%s %s%04d' % (c[1], k[0], k[1])
            return None
        rec, missing, sources = OM.record(first, title, fq, layout_of)
        if rec is None:
            not_made.append((title, 'no layout of ' + ', '.join(missing) + ' in the PC patch, the full game, PSPI or a twin map')); continue
        for b, s in zip(rec['blocks'], sources):
            b['_src'] = s[2]
        rec['sources'] = ['%s%04d: %s %s' % s for s in sources]
        rec['location'] = {'sf': 'Raffon Meadow', 'sl': 'Old Rozenom City'}.get(fq['zones'][0]['area_code'], base)
        qids = [first + k for k in range(5) if first + k in quests]
        t = text.get(first, {}).get('text', [])
        m = OM.mission(rec, OM.rank_rows(qids, quests, text), title, ' '.join((t[3] if len(t) > 3 else '').split()), 'Mission cleared!', notes, stand_in, {})
        if m is None:
            not_made.append((title, 'builder: no playable blocks')); continue
        m['online']['pack'] = 'the fan server\'s Parum Flyer Base counter, laid out from ' + (
            'the PC patch' if all(s[2] == 'patch' for s in sources) else 'the full game' if all(s[2] != 'patch' for s in sources) else 'the PC patch and the full game')
        made.append(m)
    set_music(made)      # (added 2026-12-22) the AOTI music, as MongoDB has it
    for m in made:
        for b in m['blocks']:
            notes['blocks'] += 1; notes['enemy groups'] += len(b['enemies']); notes['boxes'] += len(b['boxes']); notes['map objects'] += len(b['things'])
    out = {'made': 'tools/patch_missions.py --fan from ' + data + ' and ' + fan, 'missions': made,
           'summary': {'missions': [(m['name'], [r['rank'] for r in m['ranks']], len(m['blocks'])) for m in made], 'not_made': not_made, 'notes': dict(notes)}}
    json.dump(out, open(dst, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    print(json.dumps(out['summary'], ensure_ascii=False))


def main():
    data, dst = sys.argv[1:3]
    if '--fan' in sys.argv:
        return fan_routes(data, dst, sys.argv[sys.argv.index('--fan') + 1])
    free = '--free' in sys.argv
    story = '--story' in sys.argv
    kind_of = lambda qid: 'free' if 300000 <= qid < 340000 else 'story' if 213100 <= qid < 222200 and qid % 1000 >= 100 else 'event' if 200110 <= qid < 200120 else None
    want = 'free' if free else 'story' if story else None
    # --layouts sb0111=3,sb0802=3 (added 2026-12-23): these blocks take the pack's layout r<n> instead of r0
    chosen = {}
    if '--layouts' in sys.argv:
        for one in sys.argv[sys.argv.index('--layouts') + 1].split(','):
            m = re.match(r'([a-z]{2})(\d{4})=([0-3])$', one)
            if not m:
                raise SystemExit('--layouts takes <area code><map>=<0-3>, as sb0111=3: ' + one)
            chosen[(m.group(1), int(m.group(2)))] = int(m.group(3))
    taken = set()
    if '--taken' in sys.argv:
        taken = {l.strip().lower() for l in open(sys.argv[sys.argv.index('--taken') + 1], encoding='utf-8') if l.strip()}
    lv, kin = lvtable()
    unknown = collections.Counter()
    full_rule, pspi_rule = FM.load_rules(), P.load_rules()

    def stand_in(name):
        if name in kin:
            return kin[name]
        if name is None:
            unknown['row with no name'] += 1
        a = full_rule(name)
        b = a if a != 'pannon' or (name or '').lower() == 'pannon' else pspi_rule(name)
        if b == 'pannon' and (name or '').lower() != 'pannon':
            unknown[name or 'row with no name'] += 1
        return b
    listed = table_quests(data) if not want else {}
    free_at = free_counters(data) if want == 'free' else {}
    have = set()
    for s in ('Scene', 'Scene2'):
        have |= set(os.listdir(os.path.join(OM.GAME_DATA, s)))
    have -= {n + '.nbl' for n in OM.psp_maps()}      # a PSP game's map under the same number isn't this one (added 2026-12-24; OM.NUMBERS has the PC map's own)
    packs = {}
    for f in sorted(os.listdir(data)):
        p = os.path.join(data, f)
        if f in TABLES or os.path.getsize(p) < 64 or open(p, 'rb').read(4) != b'AFS\x00':
            continue
        if not any(n == 'quest_ae.nbl' for n, _, _ in A.afs(p)):
            continue
        q = Q3.read_quest(OL.package(entry(p, 'quest_ae.nbl'))['quest.xnr'])
        if want and kind_of(q['quest_id']) in ((want,) if want == 'free' else ('story', 'event')):
            qp = OL.package(entry(p, 'quest_ae.nbl'))
            own = Q.text_lines(qp['text.bin'].d)[0].replace('\n', ' ') if 'text.bin' in qp else ''
            if own:
                listed[q['quest_id']] = ({'free': 'Online free missions', 'story': 'Story', 'event': 'Event'}[kind_of(q['quest_id'])], re.sub(r'\s+(C|B|A|S|S2|S3|S4)$', '', own))
                packs[q['quest_id']] = p
            continue
        if q['quest_id'] in listed:
            qp = OL.package(entry(p, 'quest_ae.nbl'))
            own = Q.text_lines(qp['text.bin'].d)[0].replace('\n', ' ') if 'text.bin' in qp else ''
            bare = lambda n: re.sub(r'\s+(C|B|A|S|S2|S3|S4)$', '', n)
            if bare(own) == bare(listed[q['quest_id']][1]):      # the table's own mission (the story's 114000-114200 share the Vehicle Pack's numbers)
                packs[q['quest_id']] = p
    routes = collections.OrderedDict()
    for qid in (sorted(listed) if want else listed):
        if qid in packs:
            routes.setdefault(qid // 10, []).append(qid)
    notes, made, not_made, names = collections.Counter(), [], [], collections.Counter()
    for route, qids in routes.items():
        ranks, first = [], None
        # a story zone whose level is the same in every rank's pack while others follow the rank is a scripted fight (added 2026-12-23: The Mask 2's
        # zone 4, Ethan Waber and Liina Sukaya at level 60 for C, B and A, ended by the script after 60 seconds): it must not set the ranks' level
        fixed = set()
        if want == 'story' and len(qids) > 1:
            lvs = collections.defaultdict(set)
            for x in qids:
                for z in Q3.read_quest(OL.package(entry(packs[x], 'quest_ae.nbl'))['quest.xnr'])['zones']:
                    if z['maps']:
                        lvs[z['zone']].add(z['enemy_level'])
            if any(len(v) > 1 for v in lvs.values()):
                fixed = {z for z, v in lvs.items() if len(v) == 1}
        for qid in sorted(qids):
            q, text, result, layouts = read_pack(packs[qid], lv, chosen)
            m = re.match(r'(.*?)\s+(C|B|A|S|S2|S3|S4)$', text[0] if text else '')
            # a name without its rank (Frozen Woods, Temple of Ice, Absolute Zero): the quest id's last digit, 0 = C
            base, rank = (m.group(1), m.group(2)) if m else (text[0] if text else str(qid), (RANKS + ['S3', 'S4'])[qid % 10])
            if first is None:
                first = (qid, q, text, result, layouts, base)
            req = text[2] if len(text) > 2 else ''
            mm = re.search(r'LV\s*(\d+)\+?\s*Creatures', req) or re.search(r'must be LV\s*(\d+)', req) or re.search(r'(?:LV|level)\s*(\d+)', req, re.I)
            lvl = P.clamp(max(z['enemy_level'] for z in q['zones'] if z['area_code'] != 'bs' and z['zone'] not in fixed) if any(z['area_code'] != 'bs' and z['zone'] not in fixed for z in q['zones'])
                          else q['zones'][0]['enemy_level'], 1, 200)
            ranks.append({'rank': rank, 'requiredLevel': int(mm.group(1)) if mm and 'No prerequisites' not in req[:20] else 0, 'enemyLevel': lvl,
                          'reward': q['reward'] or int(round((100 + 12 * lvl) / 10.0)) * 10})
        qid, q, text, result, layouts, base = first
        if base in VEHICLES:
            not_made.append((base, 'a vehicle mission')); continue
        absent = ['%s%04d' % (z['area_code'], mp) for z in q['zones'] for mp in z['maps'] if OM.game_file('%s%04d' % (z['area_code'], mp)) + '.nbl' not in have]
        if absent:
            not_made.append((base + ' (route %d)' % (route % 10 + 1), 'maps not in the game: ' + ', '.join(absent))); continue
        ALL = RANKS + ['S3', 'S4']
        ranks.sort(key=lambda r: ALL.index(r['rank']))
        # S3/S4 (added 2026-12-22, 'Yes, shifted ranks'): the beta's ranks end at S2, so a route with S3/S4 packs is also a mission of its own,
        # '<name> (Ultimate)', its ranks moved down two letters: C = A, B = S, A = S2, S = S3, S2 = S4 (levels and rewards as the packs have them)
        high = [r for r in ranks if r['rank'] in ('A', 'S', 'S2', 'S3', 'S4')]
        ultimate = [dict(r, rank=RANKS[i]) for i, r in enumerate(high)] if any(r['rank'] in ('S3', 'S4') for r in ranks) and high and high[0]['rank'] == 'A' else None
        notes['ranks above S2 as Ultimate missions'] += sum(r['rank'] in ('S3', 'S4') for r in ranks) if ultimate else 0
        notes['ranks above S2 left out'] += sum(r['rank'] in ('S3', 'S4') for r in ranks) if not ultimate else 0
        ranks = [r for r in ranks if r['rank'] in RANKS]
        if ranks and ranks[0]['rank'] != 'C' and not ultimate:
            # a route the online game ran from A up (SEED Awakened, Electronic Brain, Scarred Planet: A and S only; added 2026-12-22): its ranks moved
            # down to start at C, as the Ultimate missions, since the beta's counter fills a missing lower rank at level 0
            ranks = [dict(r, rank=RANKS[i]) for i, r in enumerate(ranks)]
            notes['routes with no C pack, ranks moved down'] += 1
        if not ranks or ranks[0]['rank'] != 'C':
            not_made.append((base, 'no rank C pack')); continue
        by_zone = {(k[0], k[2]): v for k, v in layouts.items() if len(k) == 3}
        rec, missing, sources = OM.record(qid, base, q, lambda c, mp, d, e, l: ('patch', layouts[(c, mp)], os.path.basename(packs[qid])) if (c, mp) in layouts else None,
                                          lambda z, mp: ('patch', by_zone[(z, mp)], os.path.basename(packs[qid])) if (z, mp) in by_zone else None)
        if rec is None:
            not_made.append((base, 'no layout of ' + ', '.join(missing))); continue
        for b, s in zip(rec['blocks'], sources):
            b['_src'] = s[2]
        if want == 'story' and kind_of(qid) == 'story':
            # a story part's blocks are joined by its script, not warps (added 2026-12-22): the full game's story steps (tools/full360_missions.py)
            # chain them, and with no start warp into a block they go in the order the part lists them
            # the blocks with a fight, in the order the part lists them (its town scenes, talks and cutscene rooms, which the script drives, left out)
            rec['role'] = 'story'
            fights = [b for b in rec['blocks'] if b.get('installed_as') and OM.FM.r0(b).get('starts') and OM.FM.r0(b).get('enemies')]
            if fights:
                for b in rec['blocks']:
                    b['reached_by_warps'] = b in fights
                rec['blocks'] = fights + [b for b in rec['blocks'] if b not in fights]
                first = fights[0]
                arrived = {x['entry'] for x in first.get('arrivals', [])}
                starts = [s['entry'] for s in OM.FM.r0(first)['starts']]
                rec['start'] = {'quest': 'this', 'zone': first['zone'], 'map': first['map'], 'n': next((n for n in starts if n not in arrived), starts[0])}
                notes['story blocks with a fight, in listed order'] += len(fights)
        rec['sources'] = ['%s%04d: %s %s' % s for s in sources]
        rec['location'] = (text[1] if len(text) > 1 else '') or LOCATION.get(q['zones'][0]['area_code'], base)
        names[base] += 1
        title = base if names[base] == 1 else '%s %d' % (base, names[base])
        if title.lower() in taken:
            title += ' (Network)'
        orders = ' '.join((text[3] if len(text) > 3 else '').split())
        clear = ' '.join((result[0] if result else 'Mission cleared!').split()) or 'Mission cleared!'
        m = OM.mission(rec, ranks, title, orders, clear, notes, stand_in, {})
        if m is None:
            not_made.append((title, 'builder: no playable blocks')); continue
        m['counter'], m['endAt'] = free_at[route] if want == 'free' else PACK_COUNTER.get(listed[qid][0], (326, 'colony-3-lounge'))
        for (mission, zone, mp), spot in STORY_SPOTS.items():
            for b in m['blocks'] if want == 'story' and base == mission else []:
                if (b['pspi']['zone'], b['pspi']['map']) == (zone, mp):
                    b['doors'] = [dict(d, **spot['next']) if d['kind'] == 'next' else d for d in b['doors']]
                    b['enemies'] = [dict(e, **spot['fight']) for e in b['enemies']]
        if want == 'story':      # the GUARDIANS counter's Story / Event missions lists (counters.json guardians-counter)
            m['counter'], m['endAt'], m['category'] = 20, 'colony-5', kind_of(qid)
        m['online']['pack'] = listed[qid][0]
        m['online']['route'] = route
        made.append(m)
        if ultimate:
            u = OM.mission(rec, ultimate, title + ' (Ultimate)', orders, clear, collections.Counter(), stand_in, {})
            if u is not None:
                u['counter'], u['endAt'] = m['counter'], m['endAt']
                u['online']['pack'] = listed[qid][0]
                u['online']['route'] = route
                u['online']['ranks'] = 'C-S2 here are the online A, S, S2, S3, S4'
                made.append(u)
    set_music(made)      # (added 2026-12-22) the AOTI music, as MongoDB has it
    for m in made:
        for b in m['blocks']:
            notes['blocks'] += 1; notes['enemy groups'] += len(b['enemies']); notes['boxes'] += len(b['boxes']); notes['map objects'] += len(b['things'])
    out = {'made': 'tools/patch_missions.py from ' + data, 'missions': made,
           'summary': {'missions': [(m['name'], [r['rank'] for r in m['ranks']], len(m['blocks'])) for m in made], 'not_made': not_made, 'notes': dict(notes),
                       'played_by_pannon': dict(unknown)}}
    json.dump(out, open(dst, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    print(json.dumps(out['summary'], ensure_ascii=False))


if __name__ == '__main__':
    main()
