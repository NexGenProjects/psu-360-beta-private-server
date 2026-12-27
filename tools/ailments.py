"""sheets/ailments.json: the game's own table of ailments, ga_statuschange_table.nbl StatusChangeControlData.ynr (added 2026-12-26).
usage: python -X utf8 tools/ailments.py <DATA folder of the game>
root: {rows by ailment and level, what keeps each out, stat rows by stat, up or down and level, u16 14, u16 4}; read by 823A9898, 823A9850 and 823A98F0."""
import collections, importlib.util, json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); ROOT = os.path.dirname(HERE)
NAMES = ['burn', 'poison', 'infection', 'shock', 'silence', 'freeze', 'sleep', 'stun', 'confusion', 'charm', 'incapacitation', 'invincible', 'recovery', 'draining']
STATS = ['ATP', 'DFP', 'TP', 'ATA and EVP']
spec = importlib.util.spec_from_file_location('nbl', os.path.join(HERE, 'nbl.py')); N = importlib.util.module_from_spec(spec); spec.loader.exec_module(N)
a = N.read(os.path.join(sys.argv[1], 'ga_statuschange_table.nbl')); f = a['files'][0]; d, p = a['body'][f['pos']:f['pos'] + f['size']], f['pos']
u = lambda o: struct.unpack_from('>I', d, o)[0]; h = lambda o: struct.unpack_from('>H', d, o)[0]
r = u(8) - p if u(8) >= p + 0x10 else u(8); rows, masks, stats = u(r) - p, u(r + 4) - p, u(r + 8) - p
out = [collections.OrderedDict([('id', NAMES[i]), ('bit', '%X' % (1 << i)), ('kept_out_by', '%X' % u(masks + 4 * i)), ('levels', [list(struct.unpack_from('>iiihhh', d, u(rows + 8 * i) - p + 0x14 * k)) for k in range(h(rows + 8 * i + 4))])]) for i in range(h(r + 12))]
for i in range(h(r + 14)):
    q = u(stats + 8 * i) - p
    for j, way in enumerate(('up', 'down')):
        z = u(q + 8 * j) - p; rowz = [struct.unpack_from('>ifhh', d, z + 12 * k) for k in range(h(q + 8 * j + 4))]
        out.append(collections.OrderedDict([('id', STATS[i] + ' ' + way), ('bit', '%X' % (1 << (i + (0x13 if j == 0 else 0xE)))), ('kept_out_by', '0'), ('levels', [[s, round(m, 4), c] for s, m, c, _ in rowz])]))
sheet = collections.OrderedDict([('sheet', 'ailments'), ('about', "The game's ailments, its own table (ga_statuschange_table.nbl; tools/ailments.py writes this). bit: the ailment in a creature's or player's ailment word, in an attack's "
    "row (enemy_attacks) and in 0E07 / 0E09. kept_out_by: those that, while they run, keep it out. levels, counted from 0 in an attack's row: [seconds, a tick every so many seconds, how much, base chance, how many blows end it (0: none), "
    "1: how much is percent of full health]; for the stats: [seconds, times, base chance]. Chance in percent = (base chance - the target's STA) x the attacker's luck / 100 (823AA860). server/Data/Ailments.cs plays by it."),
    ('columns', ['id', 'bit', 'kept_out_by', 'levels']), ('cures_about', 'What takes every ailment and lowered stat away: itemConsumeParam flag 0x40 (823A8A08), itemTechParam flag 0x20 (823E1340).'),
    ('cures', {'items': ['03010600', '03010800', '03010900', '03031900'], 'technics': ['06050200']}), ('rows', out)])
with open(os.path.join(ROOT, 'sheets', 'ailments.json'), 'w', encoding='utf-8', newline='\n') as o:
    o.write(json.dumps({k: v for k, v in sheet.items() if k != 'rows'}, indent=1, ensure_ascii=False)[:-2] + ',\n "rows": [\n' + ',\n'.join('  ' + json.dumps(x, ensure_ascii=False) for x in out) + '\n ]\n}\n')
print(len(out), 'ailments')
