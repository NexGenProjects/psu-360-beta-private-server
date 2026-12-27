"""One json for the wiki: which creature's attack and which art, bullet, technic, weapon and trap gives which status, how likely, how long, how much a tick (added 2026-12-26). usage: wiki_table.py <file to write>
chance: the table's base less the target's STA at luck 100: a creature's attacks on STA 20 (Hunter, Force; Ranger 24, others up to 28), a player's on STA 10 (most small creatures), 20 (big ones, bosses)."""
import json, os, sys; J = lambda n: json.load(open(os.path.dirname(os.path.abspath(__file__)) + '/../../../sheets/%s.json' % n, encoding='utf-8'))
AL = {int(r['bit'], 16): r for r in J('ailments')['rows']}; T = {r['kind']: r for r in J('enemy_attacks')['rows']}; EN = J('enemies')['rows']; F = J('enemy_forms')['rows']; BAD = [b for b in AL if b & 0x7C7FF]
def of(bit, lv, always, *sta):
    """level lv from 0"""
    r = AL[bit]['levels'][lv]; stat = len(r) == 3; base = r[2 if stat else 3]; d = {'status': AL[bit]['id'], 'level': lv + 1, 'seconds': r[0]}
    for s in sta: d['chance_on_sta_%d' % s] = 100 if always else max(0, base - s)
    if stat: d['times'] = r[1]
    elif r[5] == 1: d['tick_every_seconds'], d['tick_percent_of_full_health'] = r[1], r[2]
    elif r[4] and r[4] < 100: d['blows_that_end_it'] = r[4]
    return d
creatures = []
for k, r in sorted(T.items()):
    en = [e for e in EN if any(f['row'] == e['row'] and f['kind'] == k for f in F)]; at = []
    for n, a in enumerate(r['attacks']):
        f, w, l = a.split()[:3]; f, w, l = int(f, 16), int(w, 16), int(l)
        if not f & 0x2000 or f & 0x400 or not w: continue
        for b in BAD:
            if w & b: at.append({'attack': n, 'how': {4: 'blow', 8: 'shot', 12: 'technic'}.get(f & 12, ''), **(of(b, l, f & 0x8000, 20) if l < 5 else {'status': AL[b]['id'], 'never': 'its level is not in the game\'s table'})})
    if at: creatures.append({'type': k, 'names': sorted({e['name'] for e in en}) or [r['name']], 'enemies': [e['id'] for e in en], 'sta': r['sta'], 'immune_to': [AL[b]['id'] for b in BAD if int(r['immune'], 16) & b], 'attacks': at})
players = []
for r in J('player_ailments')['rows']:
    b = int(r['bit'], 16); lv = r['levels']
    for i, l in enumerate(lv):
        if l: players.append({'kind': r['kind'], 'name': r['name'], 'code': r['code'], **({'art_levels': ('1-10', '11-20', '21 and up')[i]} if len(lv) > 1 else {}), **of(b, l - 1, r['always'], 10, 20)})
immune = [{'type': k, 'names': sorted({f['name'] for f in F if f['kind'] == k}) or [r['name']], 'sta': r['sta'], 'immune_to': [AL[b]['id'] for b in BAD if int(r['immune'], 16) & b]} for k, r in sorted(T.items())]
json.dump({'about': __doc__.split('usage:')[0].strip() + ' ' + __doc__.split('\n')[1], 'creatures': creatures, 'players': players, 'creature_sta_and_immunity': immune}, open(sys.argv[1], 'w', encoding='utf-8'), indent=1, ensure_ascii=False)
print(len(creatures), 'creatures,', sum(len(c['attacks']) for c in creatures), 'attacks;', len(players), 'rows for players;', len(immune), 'types')
