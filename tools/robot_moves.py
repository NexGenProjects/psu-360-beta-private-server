"""The move tables of the two robot bosses' offline server classes (added 2026-12-23), read out of the beta's program into sheets/robot_moves.json:
TBossAdahnaDegahnaServer (823BF958, tables 827439F0) and TBossMagasMaggahnaServer (tables 827446F8). For each of 3 phases (0x20 bytes) four row
pointers, then four counts: bands 0-2 by how far the target is, 3 the special rows (robot_forms.json says when each is used). A row is 0x34 bytes:
step, weight, seconds, 5 whole numbers, 5 floats; the last ten go to the game as they are (110F / 1110 +0x48).
Read only; the game's program is not changed.
usage: python -I tools/robot_moves.py <the beta's program, unpacked (psu_demo.pe)>"""
import json, os, struct, sys

BASE = 0x82000000
TABLES = [('adahna-degahna', 0x827439F0), ('magas-maggahna', 0x827446F8)]
d = open(sys.argv[1], 'rb').read()
u = lambda a, f: struct.unpack('>' + f, d[a - BASE:a - BASE + struct.calcsize('>' + f)])
rows = []
for boss, table in TABLES:
    seen = {}
    for phase in range(3):
        at = u(table + phase * 0x20, '4I4I')
        for band in range(4):
            if band == 3 and seen.setdefault(boss, at[3]) != at[3]:
                raise SystemExit('%s: phase %d has special rows of its own' % (boss, phase))
            if band == 3 and phase > 0:
                continue        # one list for all phases, kept as phase 0's
            for n in range(at[4 + band]):
                r = u(at[band] + n * 0x34, '3I5i5f')
                rows.append({'id': '%s-p%d-b%d-%d' % (boss, phase, band, n), 'boss': boss, 'phase': phase, 'band': band, 'order': n,
                             'step': r[0], 'weight': r[1], 'seconds': r[2], 'ints': list(r[3:8]), 'floats': [round(x, 4) for x in r[8:13]]})
out = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets', 'robot_moves.json')
sheet = {'sheet': 'robot_moves',
         'about': "The moves of the robot-style bosses (Adahna Degahna, Magas Maggahna), as the beta's own offline server classes hold them. phase: 0 from the start, one more at each of robot_forms' "
                  "phases (health percent). band: 0 near, 1 middle, 2 far (robot_forms bands: the target from the boss's last goal), 3 the special rows, one list for all phases. weight: its share of the roll. "
                  "seconds: when the next move is picked. ints and floats: the ten numbers the game gets with the step, sent as they are (their meaning is not worked out). Written by tools/robot_moves.py.",
         'columns': ['id', 'boss', 'phase', 'band', 'order', 'step', 'weight', 'seconds', 'ints', 'floats'],
         'source': "request 2026-12-23: 'I noticed that enemys are not all in the game and bosses'; the beta's program, 827439F0 and 827446F8 (tools/robot_moves.py)",
         'rows': rows}
# one row a line
text = json.dumps({**sheet, 'rows': []}, indent=1, ensure_ascii=False)
text = text[:text.rindex('[]')] + '[\n' + ',\n'.join('  ' + json.dumps(r) for r in rows) + '\n ]\n}\n'
open(out, 'w', encoding='utf-8', newline='\n').write(text)
print(len(rows), 'moves:', {b: sum(r['boss'] == b for r in rows) for b, _ in TABLES})
