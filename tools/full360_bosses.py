"""Real bosses for the Xbox 360 full game's missions (added 2026-12-21): every mission tools/full360_missions.py marks with "bosses"
(its arena block and the server's boss row: De Ragan or Onmagoug) gets a sheets/bosses.json row copied from that boss, in the imported
mission's place (<ImportedMissions.Slug(name)>-<block>), fighting with that boss's moves (column moves). Rows it wrote before are replaced.

usage: python -I tools/full360_bosses.py <full360_missions.json> <saved names, one per line (MongoDB PSU-Missions Missions _id)>"""
import collections, json, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def slug(name):
    s = re.sub(r'[^0-9a-z]', '-', name.lower())
    while '--' in s:
        s = s.replace('--', '-')
    return s.strip('-')


def main():
    missions = json.load(open(sys.argv[1], encoding='utf-8'))['missions']
    saved = [l.strip() for l in open(sys.argv[2], encoding='utf-8') if l.strip()]
    p = os.path.join(ROOT, 'sheets', 'bosses.json')
    t = open(p, encoding='utf-8').read()
    s = json.loads(t, object_pairs_hook=collections.OrderedDict)
    s['rows'] = [r for r in s['rows'] if not r['id'].startswith('full-')]
    templates = {r['id']: r for r in s['rows']}
    n = 0
    for m in missions:
        for b in m.get('bosses', []):
            name = m['name'] + ' (PSU)' if m['name'] + ' (PSU)' in saved else m['name'] if m['name'] in saved else None      # the tagged one first: the bare name may be another import's (2026-12-21)
            if name is None:
                print('not saved:', m['name']); continue
            row = collections.OrderedDict(templates[b['boss']])
            row['id'] = 'full-%s-%d' % (slug(name), b['block'])
            row['place'] = '%s-%d' % (slug(name), b['block'])
            row['moves'] = b['boss']
            num = b.get('number', row['boss'])
            if num != templates[b['boss']]['boss']:         # another boss of the same family: its own model and the borrowed moves, no cutscene
                row['boss'] = num
                row['cutscene'] = -1
            who = {0: 'De Ragnus', 1: 'De Ragan', 2: 'Onmagoug', 3: 'Dimmagolus'}.get(num, 'Boss %d' % num)
            row['purpose'] = "%s in the full game's %s (block %d), with %s's moves%s" % (who, name, b['block'], b['boss'], '' if num == templates[b['boss']]['boss'] else ' (experimental: its own moves are not worked out)')
            row['source'] = "request 2026-12-21: 'keep going theere is more' (the full conversion); the full game's boss gate (BossText row) in quest %s; tools/full360_bosses.py" % m['full360']['quest_id']
            s['rows'].append(row)
            n += 1
    line = t.split('\n')[1]
    ind = len(line) - len(line.lstrip(' '))
    open(p, 'w', encoding='utf-8', newline='\n').write(json.dumps(s, indent=ind, ensure_ascii=False) + '\n')
    print('boss rows', n)


if __name__ == '__main__':
    main()
