"""Work out sheets/consumables.json from the game's itemConsumeParam.ynr, the way 823E2F88 reads it (dev tool, never shipped).
First table row = item sub 1 ({count, pointer}), then 8 bytes per item, indexed by the code's third byte: +4 s16 amount, +6 u16 flags. 0x20 heals HP, 0x10 the amount is a percent, 0x80 revives.
usage: python -I tools/consumables.py <itemConsumeParam.ynr>"""
import glob, json, os, struct, sys

POS = 0x30C0        # where the file sits in ga_ItemParam.nbl: pointers count from there
HEALS_HP, PERCENT, REVIVES = 0x20, 0x10, 0x80
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEET = os.path.join(ROOT, 'sheets', 'consumables.json')

names = {}
for path in glob.glob(os.path.join(ROOT, 'sheets', '*.json')):
    with open(path, encoding='utf-8') as f:
        for r in json.load(f).get('rows', []):
            if isinstance(r, dict) and r.get('name') and isinstance(r.get('item'), str):
                names[r['item'][:6]] = r['name']
names.setdefault('030102', 'Trimate')     # on no loot table yet
with open(sys.argv[1], 'rb') as f:
    d = f.read()
root = struct.unpack('>I', d[8:12])[0]
count, table = struct.unpack('>II', d[root:root + 8])
rows = []
for i in range(count):
    at = table - POS + i * 8
    amount, flags = struct.unpack('>hH', d[at + 4:at + 8])
    code = '030%d%02X00' % (1, i)
    if flags & HEALS_HP and code[:6] in names:
        rows.append({'id': names[code[:6]].lower().replace(' ', '-'), 'item': code, 'name': names[code[:6]], 'heal': amount,
                     'percent': bool(flags & PERCENT), 'revive': bool(flags & REVIVES), 'source': 'itemConsumeParam.ynr row %d' % i})
print(rows)
with open(SHEET, 'w', encoding='utf-8', newline='\n') as f:
    json.dump({'sheet': 'consumables',
               'about': "Items that heal. One row = one item, generated into Zones.Consumables. heal: HP restored, or a percent of the player's HP when percent is true. revive: it works on a downed player (not yet seen in play). Using one, the game reports a hit on the player naming the item, and the server answers with this.",
               'columns': ['id', 'item', 'name', 'heal', 'percent', 'revive', 'source'], 'rows': rows}, f, indent=1, ensure_ascii=False)
    f.write('\n')
