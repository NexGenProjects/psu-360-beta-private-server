"""The full game's town rooms the beta lacks, as lobbies reached by a lift button in each city (dev tool, never shipped; added 2026-12-21).
The story chapters' own lobby quests (xf_qe_off_storyNN_lobby01) use ten town maps Extra Mode does not (cg0300/0400/0500/0510, cx0300, cy0004/0300/0301,
cz0003/0300), and the Ambition of the Illuminus add-on brings 35 more (cg1000-1002 meeting rooms, cg9200-9202, cx9200-9210, cy9300-9308, cz9300-9308; cz9300
is the casino, cg9202 the flower garden). Each becomes a zones.json lobby (quests 1130000 and 1140000, so no quest holds more zones than the full game's own
lobbies do) and a lifts.json stop on its city's network; the network's hub button stands in the Transfer Terminal, Parum, Neudaiz or Dagora. The server lists a
stop only once its map is in the game's DATA (the DLC Importer copies the add-on's).
Spots: the biggest floor piece of the map's collision.ynr nearest its floors' middle, the button on a floor piece about 40 away at the same height
(~/psu-work/full360/s/spots.py and aoti_spawns.py wrote story_spots.json and aoti_spawns.json).
usage: python -I tools/full360_places.py"""
import json, math, os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEETS = os.path.join(ROOT, 'sheets')
WORK = os.path.expanduser('~/psu-work/full360')
TAG = 'tools/full360_places.py'
AREA = {'cg': 2, 'cx': 3, 'cy': 4, 'cz': 5}
MUSIC = {'cg': 'guardians-city', 'cx': 'parum-city', 'cy': 'neudaiz-city', 'cz': 'moatoob-city'}
# network: hub place (an existing lobby), its button (story_spots.json hub-<map>), the hub's menu name, quest
NETWORKS = {
    'cg': ('transfer-terminal', 'hub-cg9001', 'Transfer Term.', 1130000),
    'cx': ('parum-1', 'hub-cx0001', 'Parum City', 1130000),
    'cy': ('neudaiz-1', 'hub-cy0001', 'Neudaiz City', 1140000),
    'cz': ('dagora-1', 'hub-cz0001', 'Dagora City', 1140000),
}
STORY = [('cg0300', 'Story Room 1'), ('cg0400', 'Story Room 2'), ('cg0500', 'Story Room 3'), ('cg0510', 'Story Room 4'),
         ('cx0300', 'Parum Story Rm'), ('cy0004', 'Neudaiz Story 1'), ('cy0300', 'Neudaiz Story 2'), ('cy0301', 'Neudaiz Story 3'),
         ('cz0003', 'Dagora Story 1'), ('cz0300', 'Dagora Story 2')]
AOTI_NAMES = {'cg1000': 'Meeting Room 1', 'cg1001': 'Meeting Room 2', 'cg1002': 'Meeting Room 3', 'cg9202': 'Flower Garden', 'cz9300': 'Casino'}
FIRST_UNI = 0x50


def load(name):
    with open(os.path.join(SHEETS, name), encoding='utf-8') as f:
        return json.load(f)


def save(name, d):
    with open(os.path.join(SHEETS, name), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(d, f, indent=1, ensure_ascii=False)
        f.write('\n')


story = json.load(open(os.path.join(WORK, 'story_spots.json')))
aoti = json.load(open(os.path.join(WORK, 'aoti_spawns.json')))
places = [(m, n, story[m], 'the story chapters\' lobby quests (xf_qe_off_storyNN_lobby01)') for m, n in STORY]
count = {}
for path, v in sorted(aoti.items()):
    m = path.split('xf_sn_')[1][:6]
    if 'spawn' not in v or m[:2] not in AREA:
        continue
    count[m[:2]] = count.get(m[:2], 0) + 1
    name = AOTI_NAMES.get(m) or {'cg': 'AOTI Colony', 'cx': 'AOTI Parum', 'cy': 'AOTI Neudaiz', 'cz': 'AOTI Moatoob'}[m[:2]] + ' %d' % count[m[:2]]
    places.append((m, name, v, 'the Ambition of the Illuminus add-on (its STFS package, DATA/' + v['folder'] + ')'))

zones, lifts = load('zones.json'), load('lifts.json')
zones['rows'] = [r for r in zones['rows'] if TAG not in r.get('source', '')]
lifts['rows'] = [r for r in lifts['rows'] if TAG not in r.get('source', '')]
if 'network' not in lifts['columns']:
    lifts['columns'].insert(lifts['columns'].index('cube'), 'network')
    lifts['about'] += " network: the stops a button lists (its own network's, the others' not): colony = the Colony's floors; cg/cx/cy/cz = the full game's town rooms of that city, with the city's hub (tools/full360_places.py, added 2026-12-21)."
for r in lifts['rows']:
    r.setdefault('network', 'colony')
    r.update({k: r.pop(k) for k in ['cube', 'arrive', 'arrive_dir', 'purpose', 'source']})
taken = {r['uni'] for r in lifts['rows']}
zone_at = {}
uni = FIRST_UNI


def next_uni():
    global uni
    while uni in taken:
        uni += 1
    taken.add(uni)
    return uni


def arrive_by(cube, spot, gap=25):
    """A spot gap units from the button toward where the player would stand, facing the button."""
    dx, dz = spot[0] - cube[0], spot[2] - cube[2]
    d = math.hypot(dx, dz) or 1
    at = [round(cube[0] + dx / d * gap, 1), cube[1], round(cube[2] + dz / d * gap, 1)]
    face = round(math.degrees(math.atan2(cube[0] - at[0], cube[2] - at[2])) % 360, 1)
    return at, face


hubs = {r['id']: r for r in zones['rows']}
for net, (hub, spot_key, menu, quest) in NETWORKS.items():
    h = hubs[hub]
    cube = story[spot_key]['cube']
    at, face = arrive_by(cube, h['spawn'])
    lifts['rows'].append({'id': 'lift-hub-' + net, 'place': hub, 'menu': menu, 'uni': next_uni(), 'network': net, 'cube': cube, 'arrive': at, 'arrive_dir': face,
                          'purpose': "the hub of the full game's %s town rooms: its button lists them; a first spot on the lobby's floor about 60 from its arrival point, to be moved in the Level Editor" % h['name'],
                          'source': "request 2026-12-21 'keep going you have more to do', 'remember we are converting the demo to the full game'; " + TAG})
for m, name, v, whence in places:
    area = m[:2]
    hub, _, _, quest = NETWORKS[area]
    zone = zone_at.get(quest, 0)
    zone_at[quest] = zone + 1
    pid = 'full-' + m
    at, face = arrive_by(v['cube'], v['spawn'])
    zones['rows'].append({'id': pid, 'quest': quest, 'zone': zone, 'area': AREA[area], 'map': int(m[2:]), 'entry': 0, 'file': 'xf_sn_%s_00' % m, 'name': name,
                          'spawn': v['spawn'], 'dir': face, 'kind': 'lobby', 'init': [1024, 0, 0, 0, 5120], 'menu': name[:15], 'title': name, 'music': MUSIC[area],
                          'purpose': "the full game's %s (xf_sn_%s_00), from %s; reached by %s's lift button" % (name, m, whence, hubs[hub]['name']),
                          'source': "request 2026-12-21 'keep going you have more to do', 'remember we are converting the demo to the full game'; collision floor spot; " + TAG})
    lifts['rows'].append({'id': 'lift-' + pid, 'place': pid, 'menu': name[:15], 'uni': next_uni(), 'network': area, 'cube': v['cube'], 'arrive': at, 'arrive_dir': face,
                          'purpose': "%s's button: back to %s and the city's other full-game rooms" % (name, hubs[hub]['name']),
                          'source': "request 2026-12-21; " + TAG})
save('zones.json', zones)
save('lifts.json', lifts)
print(len(places), 'places,', sum(1 for r in lifts['rows'] if TAG in r['source']), 'lift stops; zones per quest', zone_at)
