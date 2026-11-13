"""Add every technic to sheets/photon_arts.json from the game's own itemTechParam_0N*.ynr (N = element 1 Fire .. 6 Dark), the way the offline
server reads them (823E07B8: tier t of kind k is row (tiers x k + t), 0x20 bytes; 823E1CA8: power row +0xC with growth +0xE a level, +2 is
row +0x19; 823DFE38: exp +0x10, exp_step +0x14; 823E08A8: the row's 0x28 bytes of data = the kind's 0x14-byte entry, row +0x1C..0x1F, +0xF,
+0x18, +0, +1, +2..+0xB, +0x16). pp_cost: the first tier's PP, row +0x16 (the data's last u16, 823DA838). The data goes in head (first 0xC bytes) and pairs (the other 0x1C), both as the file has them; gen.py swaps
them as 82211C18 does. A technic's code and its disk's are the same: 06, element, kind, 00. Names from item_catalog's technic disks; a kind
with no disk there is left out. Skill and bullet rows are kept. Dev tool, never shipped.
usage: python -I tools/technic_arts.py <folder holding the unpacked ga_ItemParam files>"""
import glob, json, os, struct, sys

SRC = sys.argv[1]
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEET = os.path.join(ROOT, 'sheets', 'photon_arts.json')
FIRST_TABLE, ROW, KIND_ENTRY, HEAD = 0x1C, 0x20, 0x14, 0xC
s16 = lambda d, a: struct.unpack('>h', d[a:a + 2])[0]
u16 = lambda d, a: struct.unpack('>H', d[a:a + 2])[0]
u32 = lambda d, a: struct.unpack('>I', d[a:a + 4])[0]

sheet = json.load(open(SHEET, encoding='utf-8'))
disks = {r['item']: r['name'] for r in json.load(open(os.path.join(ROOT, 'sheets', 'item_catalog.json'), encoding='utf-8'))['rows'] if r['item'][:2] == '06'}
rows = [r for r in sheet['rows'] if r['category'] != 'technic']
for path in sorted(glob.glob(os.path.join(SRC, 'itemTechParam_0*.ynr'))):
    element = int(os.path.basename(path)[len('itemTechParam_'):][:2])
    d = open(path, 'rb').read()
    root = u32(d, 8)
    tiers, kinds, entries, table = u32(d, root), u32(d, root + 4), u32(d, root + 8), u32(d, root + 0xC)
    pos = entries - FIRST_TABLE
    for kind in range(kinds):
        code = '06%02x%02x00' % (element, kind)
        if code not in disks:
            continue
        entry = d[entries - pos + kind * KIND_ENTRY:][:KIND_ENTRY]
        out = []
        for t in range(tiers):
            r = d[table - pos + (tiers * kind + t) * ROW:][:ROW]
            data = entry + r[0x1C:0x20] + bytes([r[0xF], r[0x18], r[0], r[1]]) + r[2:0xC] + r[0x16:0x18]
            out.append({'head': data[:HEAD].hex(), 'pairs': data[HEAD:].hex(), 'exp': u32(r, 0x10), 'exp_step': u16(r, 0x14),
                        'attack': s16(r, 0xC), 'attack_growth': r[0xE], 'accuracy': max(0, struct.unpack('b', r[0x19:0x1A])[0]), 'accuracy_growth': 0})
        rows.append({'id': 'technic-%02x%02x' % (element, kind), 'code': code, 'category': 'technic', 'disk': code, 'name': disks[code],
                     'family': element, 'kind': kind, 'starter': False, 'max_level': tiers * 10,
                     'attack_percent': out[0]['attack'], 'accuracy_percent': out[0]['accuracy'], 'pp_cost': int(out[0]['pairs'][-4:], 16), 'exp': out[0]['exp'],
                     'tiers': out, 'source': os.path.basename(path) + ' kind %d, %d tiers of 10 levels; name from the disk %s' % (kind, tiers, code),
                     'wiki': 'none: technics use the game\'s own numbers'})
sheet['rows'] = rows
json.dump(sheet, open(SHEET, 'w', encoding='utf-8', newline='\n'), indent=1, ensure_ascii=False)
for r in rows:
    if r['category'] == 'technic':
        t = r['tiers'][0]
        print(r['code'], r['name'], 'power %d (+%d a level), +2 %d, %d exp' % (t['attack'], t['attack_growth'], t['accuracy'], t['exp']), t['head'], t['pairs'])
