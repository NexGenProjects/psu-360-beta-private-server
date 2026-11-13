"""Work out sheets/bullets.json from the game's own itemBulletParam_*.ynr, the way 823E1BA8 and 823E04A8 read them (dev tool, never shipped).
usage: python -I tools/bullets.py <folder holding the unpacked ga_ItemParam files>"""
import glob, json, os, struct, sys

SRC = sys.argv[1]
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEET = os.path.join(ROOT, 'sheets', 'bullets.json')
FIRST_TABLE = 0x1C      # a file's first table sits here, so its first pointer gives the file's place in the archive
HEAD = 0x14             # the row's first bytes, copied as they are
s16 = lambda d, a: struct.unpack('>h', d[a:a + 2])[0]
u16 = lambda d, a: struct.unpack('>H', d[a:a + 2])[0]
u32 = lambda d, a: struct.unpack('>I', d[a:a + 4])[0]

common = open(os.path.join(SRC, 'itemBulletCommon.ynr'), 'rb').read()
shapes = {1: 'normal', 2: 'grenade', 3: 'arrow', 4: 'card', 5: 'machine gun'}
rows = []
for path in sorted(glob.glob(os.path.join(SRC, 'itemBulletParam_*.ynr'))):
    name = os.path.basename(path)[len('itemBulletParam_'):-len('.ynr')]
    family, label = int(name[:2]), name[2:]
    d = open(path, 'rb').read()
    root = u32(d, 8)
    ranges, table = u32(d, root + 8), u32(d, root + 0xC)
    pos = ranges - FIRST_TABLE
    row = d[table - pos:table - pos + 0x24]         # bullet kind 0, the one a weapon has with no bullet chosen
    shape = u16(common, 0x1C + (family - 14) * 8)
    reach = d[ranges - pos + row[0x20] * 4:][:4]
    rows.append({'id': label.lower(), 'family': family, 'name': label, 'shape': shapes[shape],
                 'attack_percent': s16(row, 0x1A), 'accuracy_percent': s16(row, 0x1C), 'pp_cost': row[4],
                 'speed': s16(row, 0x10), 'data': row[:HEAD].hex() + reach.hex(),
                 'source': os.path.basename(path) + ' kind 0, level 0; itemBulletCommon.ynr'})
json.dump({'sheet': 'bullets',
           'about': "What a gun's plain shot is, one row per kind of gun, from the game's own bullet tables. Generated into Zones.Bullets and sent in the bag at 0A0A +0x2180: online the game takes a plain shot from there (821CCF50), and a blank row makes a bullet with no speed. attack_percent and accuracy_percent scale the player's numbers on a hit (823A83A8). pp_cost and speed are written over data, which holds the row's other bytes (the first 0x14, then 4 from the file's second table).",
           'columns': ['id', 'family', 'name', 'shape', 'attack_percent', 'accuracy_percent', 'pp_cost', 'speed', 'data', 'source'],
           'rows': rows}, open(SHEET, 'w', encoding='utf-8', newline='\n'), indent=1)
for r in rows:
    print(r['family'], r['name'], r['shape'], r['attack_percent'], r['accuracy_percent'], r['pp_cost'], r['speed'], r['data'])
