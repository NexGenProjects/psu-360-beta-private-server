"""sheets/player_traps.json: how hard a trap a player lays hits a creature (added 2026-12-26: they did no damage at all). usage: python -X utf8 tools/player_traps.py <DATA folder of the game>
Sega's server works a trap's strength out from the one who laid it, 823A8BF8: (level + 100) x (LUCK / 100, whole, + 1) x the row's +0xE / 10; a Protranser's own LUCK counts as 250. Then it is a hit like
any other, 823AB410: less the creature's DFP (unless the row's +4 has bit 2), a fifth of it, half as much again when critical; it can't be evaded. What else it does stands in player_ailments and
player_reactions. AOTI's rows hold numbers of another size (80 where the beta has 9) for a sum we don't have, so the beta's are used."""
import json, os, sys
HERE = os.path.dirname(os.path.abspath(__file__)); SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
src = open(os.path.join(HERE, 'player_ailments.py'), encoding='utf-8').read().split('BETA, AOTI =')[0]; exec(compile(src[src.index('import collections'):], 'player_ailments.py', 'exec'))
d = files(sys.argv[1])['itemTrapParam.ynr']; IMPORTED = 'E:/Emulators/Xbox 360/Xenia PSU Private EMU/dev/Imported Items.json'; names = {r['item']: r['name'] for r in load('item_catalog') + json.load(open(IMPORTED, encoding='utf-8')) if r['item'][:2] == '0c'}; rows = []
for c, name in sorted(names.items()):
    b = bytes.fromhex(c); g = u(d, 8) + 8 * (b[1] - 1); x = u(d, g + 4) + b[2] * 0x16
    if b[1] < 3 and b[2] < u(d, g): rows.append({'code': c, 'name': name, 'power': int.from_bytes(d[x + 0xE:x + 0x10], 'big'), 'past_defence': d[x + 4] >> 1 & 1})
with open(os.path.join(SHEETS, 'player_traps.json'), 'w', encoding='utf-8', newline='\n') as f:
    json.dump({'sheet': 'player_traps', 'about': ' '.join(__doc__.split('usage:')[0].split(': ', 1)[1].split()) + ' ' + ' '.join(__doc__.split('of the game>')[1].split()) + ' Written by tools/player_traps.py; damage_rules used_items 0: they do nothing, as before.', 'columns': list(rows[0]), 'rows': rows}, f, indent=1, ensure_ascii=False); f.write('\n')
print([(r['code'], r['name'], r['power'], r['past_defence']) for r in rows])
