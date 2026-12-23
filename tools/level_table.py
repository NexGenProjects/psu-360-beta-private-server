"""Work out sheets/levels.json and the rate columns of sheets/class_stats.json from the game's PlyLevelParamData.ynr, read the way 823DE670 does (dev tool, never shipped).
A value at a level = level row x class rate x race rate / 10000, cut to a whole number. Class level 1's rates only: class levels don't move yet.
Also sheets/class_levels.json: each class's 10 class levels, rows of 0x10 bytes {+0 u16 mission points that reach it, +2 hp rate, +4 8 stat rates, +0xC 4 race rates}.
usage: python -I tools/level_table.py <PlyLevelParamData.ynr>"""
import json, os, struct, sys

BASE = 0xA8040          # pointers in the file count from here
JOBS, TABLES = 0xA224, 0xA264
LEVELS, ROW = 100, 0x18
SHEETS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets')
if 'level_rules' in json.load(open(os.path.join(SHEETS, 'levels.json'), encoding='utf-8')):      # added 2026-12-22
    raise SystemExit('levels.json and class_levels.json now hold AOTI\'s and the beta\'s levels: tools/aoti_levels.py sheets writes them')
with open(sys.argv[1], 'rb') as f:
    d = f.read()


def row(table, level):
    at = table + (level - 1) * ROW
    exp, hp = struct.unpack('>IH', d[at:at + 6])
    return exp, hp, list(struct.unpack('>8H', d[at + 8:at + 24]))


rows = []
for key in range(8):
    table = struct.unpack('>I', d[TABLES + key * 4:TABLES + key * 4 + 4])[0] - BASE
    for level in range(1, LEVELS + 1):
        exp, hp, stats = row(table, level)
        rows.append({'id': 'r%d-s%d-l%d' % (key // 2, key % 2, level), 'race': key // 2, 'sex': key % 2, 'level': level, 'exp': exp, 'hp': hp, 'stats': stats})
with open(os.path.join(SHEETS, 'levels.json'), 'w', encoding='utf-8', newline='\n') as f:
    json.dump({'sheet': 'levels', 'about': "The game's level table, one row per race, sex and level. exp: the total XP that reaches this level. hp and stats before class and race rates (class_stats.json). Generated into Zones.Levels.",
               'columns': ['id', 'race', 'sex', 'level', 'exp', 'hp', 'stats'], 'rows': rows}, f, indent=0, ensure_ascii=False)
    f.write('\n')

path = os.path.join(SHEETS, 'class_stats.json')
with open(path, encoding='utf-8') as f:
    sheet = json.load(f)
for r in sheet['rows']:
    at = struct.unpack('>I', d[JOBS + r['job'] * 4:JOBS + r['job'] * 4 + 4])[0] - BASE
    r['hp_rate'], r['stat_rates'], r['race_rate'] = d[at + 2], list(d[at + 4:at + 12]), d[at + 12 + r['race']]
    _, hp, stats = row(struct.unpack('>I', d[TABLES + (r['race'] * 2 + r['sex']) * 4:TABLES + (r['race'] * 2 + r['sex']) * 4 + 4])[0] - BASE, 1)
    if [hp * r['hp_rate'] * r['race_rate'] // 10000] + [s * x * r['race_rate'] // 10000 for s, x in zip(stats, r['stat_rates'])] != [r['hp']] + r['stats']:
        print('does not match the sheet:', r['id'])
sheet['columns'] = ['id', 'race', 'sex', 'job', 'variant', 'hp', 'stats', 'hp_rate', 'stat_rates', 'race_rate', 'source']
with open(path, 'w', encoding='utf-8', newline='\n') as f:
    json.dump(sheet, f, indent=2, ensure_ascii=False)
    f.write('\n')
CLASSES, CLASS_LEVELS = 16, 10
levels_rows = []
for job in range(CLASSES):
    at = struct.unpack('>I', d[JOBS + job * 4:JOBS + job * 4 + 4])[0] - BASE
    for lv in range(CLASS_LEVELS):
        r = d[at + lv * 0x10:at + lv * 0x10 + 0x10]
        levels_rows.append({'id': 'job%d-cl%d' % (job, lv + 1), 'job': job, 'class_level': lv + 1, 'points': struct.unpack('>H', r[0:2])[0],
                            'hp_rate': r[2], 'stat_rates': list(r[4:12]), 'race_rates': list(r[12:16]), 'source': 'PlyLevelParamData.ynr class table %d row %d' % (job, lv)})
with open(os.path.join(SHEETS, 'class_levels.json'), 'w', encoding='utf-8', newline='\n') as f:
    json.dump({'sheet': 'class_levels', 'about': "The game's class levels: one row per class and class level. points: the class's total mission points that reach this level. hp_rate, stat_rates (ATP, DFP, ATA, EVP, STA, luck, TP, MST) and race_rates (human, newman, cast, beast) replace class level 1's in class_stats as the class levels up. Generated into Zones.ClassLevels.",
               'columns': ['id', 'job', 'class_level', 'points', 'hp_rate', 'stat_rates', 'race_rates', 'source'], 'rows': levels_rows}, f, indent=0, ensure_ascii=False)
    f.write('\n')
print(len(rows), 'level rows,', len(levels_rows), 'class level rows')
