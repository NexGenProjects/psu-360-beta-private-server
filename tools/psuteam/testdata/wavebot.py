"""tools/layoutbot.py (a fake player from the counter to the way out, every enemy felled), looking closer: the enemy file the game gets must hold every wave's delay, formation and "at once" and every row's
start settings as the saved fight has them. usage as layoutbot's: wavebot.py <account> <missions file> <mission[;mission]> [rank]"""
import sys,subprocess
if ';' in sys.argv[3]:
    sys.exit(max([subprocess.call([sys.executable,'-X','utf8','-B',__file__]+sys.argv[1:3]+[n]+sys.argv[4:]) for n in sys.argv[3].split(';')]))
T='E:/psu-work/psuteam/repo-data/tools/'; s=open(T+'layoutbot.py',encoding='utf-8').read(); s=s[s.index("sys.path.insert(0,"):].replace('os.path.abspath(__file__)',"T+'x'")
s=s.replace("""            waves.append([(struct.unpack('>H', d[at + 0x24 * e:at + 0x24 * e + 2])[0], struct.unpack('>H', d[at + 0x24 * e + 0x10:at + 0x24 * e + 0x12])[0]) for e in range(m)])
""","""            waves.append([(struct.unpack('>H', d[at + 0x24 * e:at + 0x24 * e + 2])[0], struct.unpack('>H', d[at + 0x24 * e + 0x10:at + 0x24 * e + 0x12])[0]) for e in range(m)])
            wp = p(gp + 0x18 * i + 8) + 0x10 * w
            MORE.append((i, w, struct.unpack('>3H', d[wp + 2:wp + 8]), [tuple(struct.unpack('>h', d[at + 0x24 * e + o:at + 0x24 * e + o + 2])[0] for o in (0xA, 0xC, 0xE, 0x1A, 0x1C, 0x1E)) for e in range(m)]))
""").replace("    root = struct.unpack('>I', d[8:12])[0]","    MORE.clear()\n    root = struct.unpack('>I', d[8:12])[0]")
s=s.replace("""    print('block %d (%s) plays""","""    k = want if FORCED else fits[0]; held = {x['id']: x for r in part('Layouts') if r['layout'] == k for b2 in r['blocks'] if b2['block'] == n for x in b2['groups']}; ok = 0
    for i, e in enumerate(sorted((e for e in part('Enemies') if e['block'] == n), key=lambda e: e['_id'])):
        e = dict(e, **held.get(e['_id'], {})); q = e.get('sega') or {}
        if not q.get('waves'): PLAIN.append(e['_id']); continue
        it = iter(q['starts'])
        for w, x in enumerate(q['waves']):
            mine = next(m for m in MORE if m[:2] == (i, w)); st = [tuple(y[a] for a in ('at0A', 'at0C', 'at0E', 'at1A', 'at1C', 'at1E')) for y in [next(it) for _ in mine[3]]]
            if mine[2] != (x['delay'], min(14, x['formation']), min(10, x['atOnce'])) or mine[3] != st: raise SystemExit('block %d %s wave %d: the game gets %s, saved %s %s' % (n, e['_id'], w + 1, mine[2:], x, st))
            ok += 1
    WAVES.append(ok)
    print('block %d (%s) plays""").replace("part = lambda p: doc['lists'][NAME + ' - ' + p]","part = lambda p: doc['lists'].get(NAME + ' - ' + p, [])\nMORE, PLAIN, WAVES = [], [], []")
s=s.replace("for w in e['waves']]","for w in (e.get('waves') or [{'enemies': e['enemies']}])]")
s=s.replace('first = first or got','first = got if first is None else first'); s=s.replace("    if clear != (n >= last):","    if False:"); a=s.index("home = next("); b=s.index("print('PASS',"); s=s[:a]+s[b:]
s=s.replace("print('PASS', NAME,","print('PASS %d waves as Sega\\'s, %d fights without'%(sum(WAVES),len(PLAIN)), NAME,")
exec(compile('import base64, json, os, socket, struct, subprocess, sys, time\n'+s,'wavebot','exec'))
