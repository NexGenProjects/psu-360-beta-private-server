"""Plays a mission made with the Mission Importer against a running server, with counterbot.py: the sheets plus that mission's rows, taken from the
dev/Missions.json the server wrote as it started (so the bot checks what the server really loaded from MongoDB). Dev tool, never shipped.
usage: python -I tools/importbot.py <account json> <dev folder> <mission name> [rank, C by default] [host]"""
import json, os, runpy, shutil, sys, tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
acct, dev, name = sys.argv[1], sys.argv[2], sys.argv[3]
rank = sys.argv[4] if len(sys.argv) > 4 else 'C'
host = sys.argv[5] if len(sys.argv) > 5 else '127.0.0.1'
guide = json.load(open(os.path.join(dev, 'Missions.json'), encoding='utf-8'))
m = next((x for x in guide['missions'] if x['name'] == name), None)
if m is None:
    raise SystemExit('the server did not load %r (imported: %s)' % (name, guide.get('imported')))
if not m.get('imported') and not m.get('changed'):
    raise SystemExit('%r is neither an imported mission nor a server mission saved over with the importer' % name)
places = set(b['place'] for b in m['blocks'])
tmp = tempfile.mkdtemp(prefix='importbot-')
for f in os.listdir(os.path.join(ROOT, 'sheets')):
    if f.endswith('.json'):
        shutil.copy(os.path.join(ROOT, 'sheets', f), tmp)


def add(sheet, rows):
    p = os.path.join(tmp, sheet + '.json')
    s = json.load(open(p, encoding='utf-8'))
    # a server mission saved over: its own rows make way for the saved version's
    s['rows'] = [r for r in s['rows'] if r.get('place', r.get('id')) not in places and r.get('group') != name]
    s['rows'] += rows
    json.dump(s, open(p, 'w', encoding='utf-8'))


add('missions', [{'id': r['title'], 'city': m['city'], 'counter': m['counter'], 'group': m['name'], 'rank': r['rank'], 'quest': r['quest'], 'title': r['title']} for r in reversed(m['ranks'])])
add('zones', [{'id': b['place'], 'quest': b['quest'], 'zone': b['zone'], 'area': b['area'], 'map': b['mapId'], 'file': b['map'], 'name': b['title'], 'kind': 'mission'} for b in m['blocks']])
add('spawns', [{'id': e['id'], 'place': e['place'], 'roam': e['walk'], 'group': e['group']} for e in m['enemies']])
add('block_doors', [{'id': d['id'], 'place': d['place'], 'to': d['to'], 'ends': d['ends'], 'entry': d['entry']} for d in m['doors'] if 'ends' in d])
add('teleporters', [{'id': d['id'], 'place': d['place'], 'pos': d['at'], 'to': d['arrive'], 'warp': True} for d in m['doors'] if d['kind'] == 'warp'])
print('%s: %d blocks, %d enemy groups, %d boxes, %d doors, ranks %s' % (name, len(m['blocks']), len(m['enemies']), len(m['boxes']), len(m['doors']), [r['rank'] for r in m['ranks']]))
os.environ['COUNTERBOT_SHEETS'] = tmp + os.sep
os.environ['COUNTERBOT_GROUP'] = name
sys.argv = ['counterbot.py', acct, host, str(m['counter']), 'play', rank]
try:
    runpy.run_path(os.path.join(ROOT, 'tools', 'counterbot.py'), run_name='__main__')
finally:
    shutil.rmtree(tmp, ignore_errors=True)
