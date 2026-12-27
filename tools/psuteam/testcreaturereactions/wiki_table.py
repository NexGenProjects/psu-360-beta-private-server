"""One json for the wiki: what each art, bullet, technic, trap and plain attack does to the creature it hurts, and how each creature takes it (added 2026-12-26).
usage: python -X utf8 wiki_table.py creatures.json distances.json blows.json file.json      blows.json: what a weapon's moves send, a step at a time (blows.py)"""
import json, os, re, sys
HERE = os.path.dirname(os.path.abspath(__file__)); J = lambda n: json.load(open(HERE + '/../../../sheets/%s.json' % n, encoding='utf-8'))
C, D, B = (json.load(open(x, encoding='utf-8')) for x in sys.argv[1:4]); SHORT = r'[0-9a-z]{2}'      # AOTI's motions carry two-letter names in our packages: there the length of the chain tells (down, lying, up, standing: a fall; hurt, standing: a flinch)
DOES = {1: 'twitches', 2: 'flinches', 3: 'falls', 4: 'launched up', 5: 'thrown back', 6: None}
DOWN = r'fall|down|ftt|ftb|fut?tobi|tumble|utiage|utag|upp?(er)?d|rakka|nkbk|dam_up|dam_ft|_ue|(^|_)(aom|utu)|rise|wake'; STRIKES = {'lariat': 'a lariat', 'kapoeira': 'a spinning kick'}
def takes(k):
    o = {}
    for q, w in ((2, 'falls'), (3, 'thrown back'), (4, 'launched up')):
        ways = [[m for act, x in l for m in x if m[0]] for a, b, l in C[k]['reactions'].get('0.%d' % q, [])]; ms = [m for w_ in ways for m in w_]; d = D[k][{2: 'fall', 3: 'thrown', 4: 'launched'}[q]]
        goes = any(re.search(DOWN, n) for n, s in ms) or any(len(dict.fromkeys(m[0] for m in w_)) > 2 and all(re.fullmatch(SHORT, m[0]) for m in w_[:2]) for w_ in ways); back = next((t for x, t in STRIKES.items() if any(x in n for n, s in ms)), None)
        o[w] = {'does': ('falls' if w == 'falls' else 'flies') if goes else 'only flinches' if ms else 'nothing', **({'units': d[0]} if goes and d and w == 'thrown back' else {}), **({'height': d[1]} if goes and d and w == 'launched up' else {}), **({'may strike back with': back} if back else {})}
    return o
forms, en = J('enemy_forms')['rows'], J('enemies')['rows']; own = {t['kind']: t['enemy'] for t in J('own_types')['rows']}; psp = {t['type']: t['name'] for t in J('pspi_types')['rows']}; by = {e['id']: e['name'] for e in en}; creatures = []
for k in sorted(C, key=int):
    n = int(k); names = [psp[n]] if n in psp else [by.get(own[n], own[n])] if n in own else sorted({f['name'] for f in forms if f['kind'] == n})
    if names: creatures.append({'type': n, 'names': names, **({'portable': True} if n in psp else {}), 'when it is hit so that it': takes(k)})
R = J('player_reactions')['rows']; arts = []
for r in R:
    if not DOES[r['does'][0]]: continue
    arts.append({'kind': r['kind'], 'name': r['name'], 'code': r['code'], 'does': DOES[r['does'][0]] if len(set(r['does'])) == 1 else dict(zip(('1-10', '11-20', '21 and up'), (DOES[x] for x in r['does'])))})
json.dump({'about': __doc__.split('usage:')[0].strip() + ' Units: ten are about a metre. A creature lying on the ground is not launched, only thrown further; a frozen one does not move; one in the middle of a move that can\'t be broken off only twitches. Bosses with a fight of their own never fall.',
           'skill arts and plain blows, step by step, blow by blow': B, 'bullets, technics, traps and plain shots': arts, 'creatures': creatures}, open(sys.argv[4], 'w', encoding='utf-8'), indent=1, ensure_ascii=False)
u = lambda w, x: sum(c['when it is hit so that it'][w]['does'] == x for c in creatures); print(len(creatures), 'creatures: thrown', u('thrown back', 'flies'), 'only flinch', u('thrown back', 'only flinches')); print(len(arts), 'rows;', len(B), 'weapons')
