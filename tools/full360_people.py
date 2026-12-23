"""The full game's townspeople and what they say, from the story chapters' lobbies (dev tool, never shipped; added 2026-12-21). Applies
~/psu-work/full360/research/people/full360_people_proposal.json (written by that folder's a8.py from Extra Mode's and the story lobbies' scripts:
each person's bubbles, following the routines their talk calls and only their own map's branch) to sheets/lobby_objects.json:
existing_lobby_people_lines sets talk and lines of Extra Mode's people (the spaceport attendants, the information desk, the named
townspeople's last-chapter talk, and corrections where tools/full360_talk.py merged other shops' branches); new_people adds the last chapter's
people Extra Mode lacks (the named townspeople among them); lobby_rows_on_shop_clerks are dropped (a second person standing in a shops.json clerk).
Story mode stays out (2026-12-21: 'The story lines stuff for the story mode is under the menu story mode. Do not import that stuff in the
multiplayer'): only lines Extra Mode itself gives are used (source extra); the story chapters' lines and people (new_people) are not, and a
person whose only line was another map's branch (Gawik upstairs in the pub) is left silent.
Run after tools/full360_talk.py. usage: python -I tools/full360_people.py [proposal json]"""
import json, os, sys

SHEETS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets')
TAG = 'tools/full360_people.py'
SOURCE = "request 2026-12-21 'Keep going deeper into the files'; the story lobbies' and Extra Mode's scripts (xf_qe_off_story12_lobby01, xf_qe_off_extra_lobby01); "


def main():
    prop = sys.argv[1] if len(sys.argv) > 1 else os.path.expanduser('~/psu-work/full360/research/people/full360_people_proposal.json')
    p = json.load(open(prop, encoding='utf-8'))
    path = os.path.join(SHEETS, 'lobby_objects.json')
    d = json.load(open(path, encoding='utf-8'))
    places = {r['id'] for r in json.load(open(os.path.join(SHEETS, 'zones.json'), encoding='utf-8'))['rows']}
    drop = {r['id'] for r in p['lobby_rows_on_shop_clerks']}
    d['rows'] = [r for r in d['rows'] if not (r['id'].startswith('full-') and TAG in r.get('source', '')) and r['id'] not in drop]      # only the people this tool added
    for r in d['rows']:
        if '; lines: ' in r.get('source', '') and TAG in r['source']:
            r['source'] = r['source'].split('; lines: ')[0]
    by_id = {r['id']: r for r in d['rows']}
    set_lines = 0
    for e in p['existing_lobby_people_lines']:
        r = by_id.get(e['id'])
        if not r or not e.get('lines'):
            continue
        if e.get('source') != 'extra':
            if e.get('note') and r.get('lines') == e.get('current_lines'):
                r.pop('talk', None)
                r.pop('lines', None)       # its line was another map's (the note says whose): silent rather than wrong
            continue                        # the story chapters' lines: story mode only
        keys = [k for k in r if k in ('purpose', 'source')]
        r['talk'], r['lines'] = e['talk'], e['lines']
        r.update({k: r.pop(k) for k in keys})
        r['source'] = r['source'].split('; lines: ')[0] + '; lines: %s (%s)' % (e.get('source') or 'proposal', TAG)
        set_lines += 1
    used = {}
    for r in d['rows']:
        if r.get('talk') is not None:
            used.setdefault(r['place'], set()).add(r['talk'])
    added = 0
    for e in []:      # p['new_people']: the story chapters' people, story mode only (left out 2026-12-21)
        if e['place'] not in places or not e.get('lines'):
            continue
        talk = e['talk']
        if talk in used.setdefault(e['place'], set()):
            continue        # the proposal found no clash; a later sheet change might make one
        used[e['place']].add(talk)
        who = e.get('name') or e.get('look') or 'person'
        d['rows'].append({'id': e['id'], 'place': e['place'], 'class': e['class'], 'type': e['type'], 'pos': e['pos'], 'rot': e['rot'], 'params': e['params'],
                          'talk': talk, 'lines': e['lines'],
                          'purpose': "the full game's %s (model %d) as the last chapter has them in this place" % (who, e['model']),
                          'source': SOURCE + (e.get('from') or '') + '; ' + TAG})
        added += 1
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(d, f, indent=1, ensure_ascii=False)
        f.write('\n')
    print(set_lines, 'people given their lines;', added, 'people added;', len(drop), 'doubles on shop clerks dropped')


if __name__ == '__main__':
    main()
