"""The random layouts r1-r3 of the PC patch's missions, onto the saved missions (added 2026-12-23; server/Data/MissionLayouts.cs plays them).

An online quest zone holds up to four layouts of its maps (set_r0-r3.rel, enemy<NN>_<map>_r0-r3.xnr) and their weights a rank (quest.xnr zone row
+0x10; the game's own roll: 82308610). The importers read r0 only. This tool runs the same importer (tools/patch_missions.py, untouched) once a
layout, handing it each zone file's rK files under the r0 names, so every rule of the import (stand-ins, 4 kinds a map, elements) holds for them too,
and keeps, group by group, what differs from r0. In all the quests the imported missions come from (736 rK set files read) every spot, door, box and
key of an imported block is the same in all its layouts; only who is in the enemy groups differs. A block that differed in more is reported, not taken.

usage (python -I):
  list <patch DATA> <packs|free|story> <0-3> <out.json> [--taken <names.txt>]   the import list of one layout; 0 = the list the import itself makes
  make <patch DATA> <layouts.json> <folder of lists>       from <mode>_r0.json .. <mode>_r3.json there: every mission's layouts and weights
  plan <db> <layouts.json>                 which saved missions get what; reads only
  copy <db> <layouts.json> --to PSUCopyX   a throwaway database with the missions that get layouts, with them; --drop PSUCopyX takes it out
  apply <db> <layouts.json> --yes          writes "<mission> - Layouts" lists into <db>-Missions (nothing the mission already has is changed)
  remove <db> --yes                        takes all those lists out again
  test <db> <layouts.json> <out.json> <mission> [...]      those missions with their layouts as a file for a practice server (PSU_TEST_MISSIONS)
Order: after --import-missions (which writes the missions anew and drops their layouts), before tools/mission_drops.py --write (the layouts' enemies need
their drop rows)."""
import collections, json, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
for _p in ('full360', 'pspi'):
    sys.path.insert(0, os.path.join(os.path.expanduser('~'), 'psu-work', _p))
MODES, RANKS, LIST = ('packs', 'free', 'story'), ['C', 'B', 'A', 'S', 'S2'], ' - Layouts'
bare = lambda n: re.sub(r' \((?:PSU|Packs|Network|Online|Free|Story)\)', '', n)        # the import tags a name another mission has
SAME = ('map', 'spawn', 'doors', 'boxes', 'keys', 'fences', 'things')        # what a layout may not differ in


# ---- the lists
def as_r0(files, k):
    """A zone file's rK files under the r0 names; as it is when it has no such layout."""
    if 'set_r%d.rel' % k not in files:
        return files
    out = {n: f for n, f in files.items() if not re.search(r'_r\d+\.(rel|xnr)$', n)}
    out.update({re.sub(r'_r%d\.' % k, '_r0.', n): f for n, f in files.items() if re.search(r'_r%d\.(rel|xnr)$' % k, n)})
    return out


def make_list(data, mode, k, dst, taken=None):
    import patch_missions as PM
    package = PM.OL.package
    PM.OL.package = lambda b: as_r0(package(b), k)
    sys.argv = ['patch_missions.py', data, dst] + ([] if mode == 'packs' else ['--' + mode]) + (['--taken', taken] if taken else [])
    PM.main()


def weights(data):
    """quest id -> {zone: [weight of r0, r1 ...]}, only its zones with more than one layout."""
    import patch_missions as PM
    out = {}
    for f in sorted(os.listdir(data)):
        p = os.path.join(data, f)
        if os.path.getsize(p) < 64 or open(p, 'rb').read(4) != b'AFS\0' or not any(n == 'quest_ae.nbl' for n, _, _ in PM.A.afs(p)):
            continue
        q = PM.Q3.read_quest(PM.OL.package(PM.entry(p, 'quest_ae.nbl'))['quest.xnr'])
        out.setdefault(q['quest_id'], {x['zone']: x['set_weights'] for x in q['zones'] if len(x.get('set_weights') or []) > 1})
    return out


def rank_quests(m, ids):
    """The quest id behind each of a mission's ranks, as patch_missions.py gives them (an (Ultimate) starts at the online A; a route from A up at C)."""
    have = [i for i in ids if i // 10 == m['online']['route']]
    if m['name'].endswith(' (Ultimate)'):
        have = [i for i in have if i % 10 >= 2]
    return dict(zip([r['rank'] for r in m['ranks']], have))


def group_doc(g):
    """Who a group holds, as the Level Editor saves it (MissionData.Save); a row's third part is its extra fields (element, level, with)."""
    enemies, waves = [], []
    for row in g['rows']:
        extra = row[2] if len(row) > 2 else {}
        e = collections.OrderedDict(enemy=row[0], count=int(row[1]))
        e.update(extra)
        enemies.append(e)
        if not waves or (g.get('waves') and not extra.get('with')):
            waves.append(collections.OrderedDict(enemies=[]))
        waves[-1]['enemies'].append(e)
    return collections.OrderedDict(id=g['id'], enemies=enemies, waves=waves, waveSequencing=bool(g.get('waves')))


def make(data, dst, folder):
    w, out, n = weights(data), [], collections.Counter()
    ids = sorted(w)
    for mode in MODES:
        lists = []
        for k in range(4):
            lists.append({m['name']: m for m in json.load(open(os.path.join(folder, '%s_r%d.json' % (mode, k)), encoding='utf-8'))['missions']})
        for name, m in lists[0].items():
            quests, docs = rank_quests(m, ids), []
            zones = w.get(m['online']['quest_id'], {})
            n['missions'] += 1
            for zone, share in sorted(zones.items()):
                for k in range(1, len(share)):
                    blocks, bad = [], None
                    other = lists[k].get(name)
                    if other is None or [b['pspi'] for b in other['blocks']] != [b['pspi'] for b in m['blocks']]:
                        bad = 'its blocks are not the same'
                    for i, (a, b) in enumerate(zip(m['blocks'], other['blocks']) if not bad else []):
                        if a['pspi']['zone'] != zone:
                            continue
                        n['blocks with this layout'] += 1
                        moved = [p for p in SAME if a.get(p) != b.get(p)]
                        spots = [[{p: g[p] for p in g if p not in ('rows', 'waves')} for g in x['enemies']] for x in (a, b)]
                        if moved or spots[0] != spots[1]:
                            bad = 'block %d differs in %s' % (i + 1, ', '.join(moved) or 'its group spots'); break
                        groups = [group_doc(h) for g, h in zip(a['enemies'], b['enemies']) if (g['rows'], g.get('waves')) != (h['rows'], h.get('waves'))]
                        if groups:
                            blocks.append(collections.OrderedDict(block=i + 1, map=a['map'], groups=groups))
                            n['blocks that differ'] += 1; n['groups that differ'] += len(groups)
                            was, now = ({r[0] for g in x['enemies'] for r in g['rows']} for x in (a, b))
                            n['blocks with an enemy r0 has not'] += bool(now - was)
                        else:
                            n['blocks as r0'] += 1
                    if bad:
                        n['layouts not taken'] += 1
                        print('NOT TAKEN: %s zone %d r%d: %s' % (name, zone, k, bad)); continue
                    if blocks:
                        n['layouts'] += 1
                        docs.append(collections.OrderedDict(_id='z%d-r%d' % (zone, k), zone=zone, layout=k, blocks=blocks, weights=collections.OrderedDict(
                            (r, w[q][zone][k] if k < len(w[q].get(zone, [])) else 0) for r, q in quests.items())))
            if len(quests) != len(m['ranks']):
                print('RANKS: %s has %d, its quests %s' % (name, len(m['ranks']), quests))
            if docs:
                n['missions with layouts'] += 1
                out.append(collections.OrderedDict(name=name, counter=m.get('counter'), maps=[b['map'] for b in m['blocks']], layouts=docs,
                                                   own=[{g['id']: group_doc(g) for g in b['enemies']} for b in m['blocks']]))
    who = collections.Counter()
    for m in out:
        for e in {(d['_id'], e['enemy']) for d in m['layouts'] for b in d['blocks'] for g in b['groups'] for e in g['enemies']}:
            who[e[1]] += 1
    json.dump({'made': 'tools/mission_layouts.py from ' + data, 'summary': n, 'enemies': who, 'missions': out}, open(dst, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    print(json.dumps(n)); print('layouts each enemy is in:', dict(who.most_common()))


# ---- the saved missions
def mongo():
    import mission_drops as D
    return D.Mongo(os.environ.get('MONGO_HOST', '127.0.0.1'), int(os.environ.get('MONGO_PORT', '27017')))


def groups_of(layouts):
    """The enemy groups of a mission's " - Layouts" rows, for a tool that counts who a mission holds (tools/mission_drops.py)."""
    return [dict(g, block=b['block']) for d in layouts for b in d['blocks'] for g in b['groups']]


def plan(mg, db, src):
    """[(saved mission's name, its Layouts rows)], and what does not fit."""
    from mission_drops import slug
    bosses = {r['place'] for r in json.load(open(os.path.join(HERE, '..', 'sheets', 'bosses.json'), encoding='utf-8'))['rows']}
    saved = {m['_id']: m for m in mg.find(db + '-Missions', 'Missions')}
    rows = {r['id']: r['row'] for r in json.load(open(os.path.join(HERE, '..', 'sheets', 'enemies.json'), encoding='utf-8'))['rows']}
    out, n = [], collections.Counter()
    for m in src['missions']:
        fits = []
        for s in saved:
            if bare(s) == bare(m['name']) and saved[s].get('counter') == m['counter']:
                bl = sorted(mg.find(db + '-Missions', s + ' - Blocks'), key=lambda b: b['block'])
                if [b['map'] for b in bl] == m['maps']:
                    fits.append(s)
        if len(fits) != 1:
            n['missions not found'] += 1; print('NOT FOUND ONCE: %s %s' % (m['name'], fits)); continue
        name, docs = fits[0], []
        own = {(e['block'], e['_id']): e for e in mg.find(db + '-Missions', name + ' - Enemies')}
        for d in m['layouts']:
            why = None
            for b in d['blocks']:
                held = {g['id']: g['enemies'] for g in b['groups']}
                mine = {i: held.get(i, e['enemies']) for (bn, i), e in own.items() if bn == b['block']}
                kinds = {rows.get(x['enemy']) for g in mine.values() for x in g}
                gone = [i for i in held if i not in mine]
                n['groups the saved mission no longer has'] += len(gone)
                if '%s-%d' % (slug(name), b['block']) in bosses: why = 'block %d has a boss' % b['block']
                elif None in kinds: why = 'block %d: an enemy the sheet lacks' % b['block']
                elif len(kinds) > 4: why = 'block %d would have %d kinds of enemies' % (b['block'], len(kinds))
                elif len(gone) == len(held): why = 'block %d has none of the groups' % b['block']
                for i, g in m['own'][b['block'] - 1].items():
                    e = own.get((b['block'], i))
                    n['groups whose own (r0) enemies were changed since the import'] += e is not None and [(x['enemy'], x['count']) for x in e['enemies']] != [(x['enemy'], x['count']) for x in g['enemies']]
            if why:
                n['layouts left out'] += 1; print('LEFT OUT: %s %s: %s' % (name, d['_id'], why)); continue
            docs.append(d)
        if docs:
            out.append((name, docs)); n['missions'] += 1; n['layouts'] += len(docs)
    print(json.dumps(n))
    return out, saved


def write(mg, db, plans):
    have = mg.collections(db + '-Missions')
    for name, docs in plans:
        if name + LIST in have:
            mg.cmd(db + '-Missions', [('drop', name + LIST)])
        mg.insert(db + '-Missions', name + LIST, docs)
    print('wrote the layouts of %d missions into %s-Missions' % (len(plans), db))


def main():
    a = sys.argv[1:]
    opt = lambda x: a[a.index(x) + 1] if x in a else None
    throwaway = lambda x: x if re.fullmatch(r'PSUCopy\w+', x or '') else sys.exit('a throwaway database is named PSUCopy...')
    if not a:
        sys.exit(__doc__)
    if a[0] == 'list':
        return make_list(a[1], a[2], int(a[3]), a[4], opt('--taken'))
    if a[0] == 'make':
        return make(a[1], a[2], a[3])
    mg = mongo()
    if a[0] == '--drop':
        for s in ('', '-Missions', '-Boxes', '-Drops'):
            mg.cmd(throwaway(a[1]) + s, [('dropDatabase', 1)])
        return print('dropped', a[1])
    if a[0] == 'remove' and '--yes' in a:
        gone = [c for c in mg.collections(a[1] + '-Missions') if c.endswith(LIST)]
        for c in gone:
            mg.cmd(a[1] + '-Missions', [('drop', c)])
        return print('took out', len(gone), 'lists')
    if a[0] not in ('plan', 'copy', 'apply', 'test') or (a[0] == 'apply' and '--yes' not in a):
        sys.exit(__doc__)
    db = a[1]
    plans, saved = plan(mg, db, json.load(open(a[2], encoding='utf-8')))
    if a[0] == 'apply':
        write(mg, db, plans)
    elif a[0] == 'copy':
        to = throwaway(opt('--to'))
        if any(d['name'].startswith(to) for d in mg.cmd('admin', [('listDatabases', 1), ('nameOnly', True)])['databases']):
            sys.exit(to + ' is there already: --drop ' + to)
        mg.insert(to + '-Missions', 'Missions', [saved[n] for n, _ in plans])
        for n, _ in plans:
            for part in (' - Blocks', ' - Enemies', ' - Doors', ' - Rewards'):
                d = mg.find(db + '-Missions', n + part)
                if d: mg.insert(to + '-Missions', n + part, d)
            d = mg.find(db + '-Boxes', n)
            if d: mg.insert(to + '-Boxes', n, d)
        write(mg, to, plans)
    elif a[0] == 'test':
        want = dict(plans)
        doc = {'missions': [], 'lists': {}, 'boxes': {}}
        for n in a[4:]:
            doc['missions'].append(dict(saved[n], ranks=[dict(r, requiredLevel=0, enemyLevel=1) for r in saved[n]['ranks']]))      # a new character may take every rank and hurts every enemy
            for part in (' - Blocks', ' - Enemies', ' - Doors', ' - Rewards'):
                doc['lists'][n + part] = mg.find(db + '-Missions', n + part)
            doc['lists'][n + LIST] = want[n]
            doc['boxes'][n] = mg.find(db + '-Boxes', n)
        doc['lists']['Missions'] = doc.pop('missions')
        json.dump(doc, open(a[3], 'w', encoding='utf-8'), ensure_ascii=False)
        print('wrote', a[3])


if __name__ == '__main__':
    main()
