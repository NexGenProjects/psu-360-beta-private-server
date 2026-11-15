"""Work out each enemy's level 1 stats and its rates in sheets/enemies.json, and every level's row in sheets/enemy_levels.json, from the game's own
tables, the way 823AC828 and 823AD088 do (dev tool, never shipped). The server works out a mission's level the same way from the two.
Level row: EnemyLevelBaseParam.ynr, 0x18 bytes per level. Rates: the first table of Param<name>.ynr. Each stat is level row x rate, cut to a whole number.
usage: python -I tools/enemy_stats.py <folder with EnemyLevelBaseParam.ynr and the Param files>"""
import json, os, struct, sys

SRC = sys.argv[1]
SHEET = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets', 'enemies.json')
LEVEL = 1
MAX_LEVEL = 200
ROW_SIZE, FIRST_ROW = 0x18, 0x10
PARAM = {'pannon': ('ParamPannon.ynr', 0x5660), 'sendillan': ('ParamSendillan.ynr', 0x4880), 'delsaban': ('ParamDelsaban.ynr', 0x43E0),
         'distova': ('ParamDistova.ynr', 0x5780), 'koltova': ('ParamKoltova.ynr', 0x5580), 'polty': ('ParamPolty.ynr', 0x62A0),
         'shagreece': ('ParamShagreece.ynr', 0x43E0), 'vahra': ('ParamVahra.ynr', 0x5200), 'rappy': ('ParamRappy.ynr', 0x5760),
         'seed-vance': ('ParamSEEDVance.ynr', 0x39A0)}    # pointers in a file count from its place in the archive (the archive's body is 0x10 aligned)
HP, ATP, DFP, ATA, EVP, LUCK, EXP = 0, 1, 2, 3, 4, 6, 10     # rate order
ATP_AT, DFP_AT, ATA_AT, EVP_AT, LUCK_AT, EXP_AT = 4, 6, 8, 0xA, 0xE, 0x16      # level row
LOW_AT = 0x44       # the rate of the lowest roll of an enemy's attack


def single(v):
    return struct.unpack('<f', struct.pack('<f', v))[0]


def stat(row, at, rate):
    return int(single(struct.unpack('>h', row[at:at + 2])[0] * rate))


with open(os.path.join(SRC, 'EnemyLevelBaseParam.ynr'), 'rb') as f:
    base = f.read()
row = base[FIRST_ROW + LEVEL * ROW_SIZE:FIRST_ROW + (LEVEL + 1) * ROW_SIZE]
with open(SHEET, encoding='utf-8') as f:
    sheet = json.load(f)
for r in sheet['rows']:
    name, pos = PARAM[r['id']]
    with open(os.path.join(SRC, name), 'rb') as f:
        d = f.read()
    root = struct.unpack('>I', d[8:12])[0]
    at = struct.unpack('>I', d[root:root + 4])[0] - pos
    rates = struct.unpack('>11f', d[at:at + 44])
    r['hp'] = max(1, int(single(struct.unpack('>i', row[:4])[0] * rates[HP])))
    r['atp'] = stat(row, ATP_AT, rates[ATP])
    r['dfp'] = stat(row, DFP_AT, rates[DFP])
    r['ata'] = stat(row, ATA_AT, rates[ATA])
    r['evp'] = stat(row, EVP_AT, rates[EVP])
    r['luck'] = stat(row, LUCK_AT, rates[LUCK])
    r['exp'] = stat(row, EXP_AT, rates[EXP])
    r['atp_low'] = round(min(1.0, struct.unpack('>f', d[at + LOW_AT:at + LOW_AT + 4])[0]), 3)
    for col, i in (('hp_rate', HP), ('atp_rate', ATP), ('dfp_rate', DFP), ('ata_rate', ATA), ('evp_rate', EVP), ('luck_rate', LUCK), ('exp_rate', EXP)):
        r[col] = round(rates[i], 6)
    r['source'] = 'EnemyLevelBaseParam.ynr level %d x %s rates' % (LEVEL, name)
    print(r['id'], {k: r[k] for k in ('hp', 'atp', 'dfp', 'ata', 'evp', 'luck', 'exp', 'atp_low')})
sheet['columns'] = ['id', 'name', 'row', 'kind', 'hp', 'atp', 'dfp', 'ata', 'evp', 'luck', 'exp', 'atp_low', 'hp_rate', 'atp_rate', 'dfp_rate', 'ata_rate', 'evp_rate',
                    'luck_rate', 'exp_rate', 'element', 'element_percent', 'source']
with open(SHEET, 'w', encoding='utf-8', newline='\n') as f:
    json.dump(sheet, f, indent=2, ensure_ascii=False)
    f.write('\n')

LEVELS = os.path.join(os.path.dirname(SHEET), 'enemy_levels.json')
rows = []
for lv in range(1, MAX_LEVEL + 1):
    b = base[FIRST_ROW + lv * ROW_SIZE:FIRST_ROW + (lv + 1) * ROW_SIZE]
    rows.append({'id': 'lv-%d' % lv, 'level': lv, 'hp': struct.unpack('>i', b[:4])[0],
                 **{k: struct.unpack('>h', b[at:at + 2])[0] for k, at in (('atp', ATP_AT), ('dfp', DFP_AT), ('ata', ATA_AT), ('evp', EVP_AT), ('luck', LUCK_AT))},
                 'exp': struct.unpack('>H', b[EXP_AT:EXP_AT + 2])[0]})
with open(LEVELS, 'w', encoding='utf-8', newline='\n') as f:
    json.dump({'sheet': 'enemy_levels', 'about': "An enemy's stats at each level before its own rates (EnemyLevelBaseParam.ynr, 0x18 bytes a level, written by tools/enemy_stats.py). "
               "A mission's enemies are made at its enemy_level: each stat is this row times the enemy's rate in enemies.json, cut to a whole number (823AC828), "
               'generated into Zones.EnemyLevels.', 'columns': ['id', 'level', 'hp', 'atp', 'dfp', 'ata', 'evp', 'luck', 'exp'], 'rows': rows}, f, indent=2)
    f.write('\n')
print('levels 1 to', MAX_LEVEL)
