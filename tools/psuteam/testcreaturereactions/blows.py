"""What each kind of weapon's plain blows and skill arts send with a hit, out of the game's motion tables (82230FA8: a move's timing holds up to four hits, each a frame and the flags of 0E00 +0x3C). usage: python -X utf8 blows.py file.json      (added 2026-12-26)"""
import json, os, struct, sys
OUT = os.path.abspath(sys.argv[1]); os.chdir('E:/psu-work/art-pics'); sys.path.insert(0, 'E:/psu-work/art-pics'); import moves as V
REPO = 'E:/psu-work/enemyattacks/repo/sheets/'; WORDS = {0: 'flinches', 0x10: 'twitches', 0x20: 'falls', 0x30: 'launched up', 0x40: 'thrown back'}
KIND = {1: 'Sword', 2: 'Knuckles', 3: 'Spear', 4: 'Double saber', 5: 'Axe', 6: 'Twin sabers', 7: 'Twin daggers', 8: 'Twin claws', 9: 'Saber', 10: 'Dagger', 11: 'Claw', 12: 'Whip', 13: 'Slicer'}
def hits(f, g, slot):
    F = V.T[V.tabs[f][g]]; r = F.i(8); p = F.p(r); n = F.d[r + 4]
    if slot >= n: return None
    q = F.p(p + 0x40 * slot + 0x38); name = F.d[p + 0x40 * slot + 24:p + 0x40 * slot + 0x38].split(b'\0')[0]
    if not q or not name: return None
    w = struct.unpack_from('>15I', F.d, q); t = struct.unpack_from('>15f', F.d, q); return [WORDS[w[i + 1] & 0x70] for i in (7, 9, 11, 13) if t[i] >= 0]
rows = json.load(open(REPO + 'photon_arts.json', encoding='utf-8'))['rows']; out = []
for f, name in KIND.items():
    if f not in V.tabs: continue
    say = lambda g, first: [h for h in (hits(f, g, first + j) for j in range(3)) if h]; g, *rest = sorted(V.tabs[f]); e = {'weapon': name, 'plain blows': say(g, 20)}
    if rest and say(rest[0], 20) != e['plain blows']: e['plain blows, women'] = say(rest[0], 20)
    e['arts'] = {}
    for r in rows:
        if r['category'] == 'skill' and r['family'] == f:
            at = lambda g: say(g, 23 + 3 * r['kind']) or (say(g, 39) if r['kind'] == 6 else None)      # number 6 stands at 39 (its motions are named act7_up)
            h = at(g); e['arts'][r['name']] = h or 'not read'; w = rest and at(rest[0]); w and w != h and e['arts'].__setitem__(r['name'] + ', women', w)
    out.append(e)
json.dump(out, open(OUT, 'w', encoding='utf-8'), indent=1, ensure_ascii=False); print(len(out), sum(len(e['arts']) for e in out)); [print(e['weapon'], e['plain blows'], {k: v for k, v in e['arts'].items() if 'women' in k or v == 'not read'}) for e in out]
