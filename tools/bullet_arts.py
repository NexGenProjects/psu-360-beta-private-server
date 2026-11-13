"""Add every bullet photon art to sheets/photon_arts.json from the game's own itemBulletParam_*.ynr, the way the offline server reads them
(823E1BA8: attack +0x1A and accuracy +0x1C with growth +0x1E/+0x1F a level; 823DFD60: exp +0x14, exp_step +0x18; 823E04A8: the row's first
0x14 bytes and 4 from the file's second table; 823DFD08: kind k, tier t is row (k - 1) x tiers + t + 1, row 0 the plain shot). Skill rows are
kept; bullet rows are replaced. A disk 05 TT KK LL teaches family 13 + TT, kind KK + 1 (the shop's Burning/Frozen/Plasma/Grav/Rising/Dark
are the file's kinds 1 to 6, elements 1, 6, 4, 5, 9, 3 at row +8). Names come from the shop's disks. Dev tool, never shipped.
usage: python -I tools/bullet_arts.py <folder holding the unpacked ga_ItemParam files>"""
import glob, json, os, struct, sys

SRC = sys.argv[1]
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEET = os.path.join(ROOT, 'sheets', 'photon_arts.json')
FIRST_TABLE, ROW, HEAD, FIRST_GUN = 0x1C, 0x24, 0xC, 13
s16 = lambda d, a: struct.unpack('>h', d[a:a + 2])[0]
u16 = lambda d, a: struct.unpack('>H', d[a:a + 2])[0]
u32 = lambda d, a: struct.unpack('>I', d[a:a + 4])[0]

sheet = json.load(open(SHEET, encoding='utf-8'))
shop = {r['item'][:6]: r['name'] for r in json.load(open(os.path.join(ROOT, 'sheets', 'shop_items.json'), encoding='utf-8'))['rows']}
rows = [r for r in sheet['rows'] if r['code'][:2] == '04']
for r in rows:
    r['category'], r['disk'] = 'skill', r['code']
for path in sorted(glob.glob(os.path.join(SRC, 'itemBulletParam_*.ynr'))):
    family = int(os.path.basename(path)[len('itemBulletParam_'):][:2])
    d = open(path, 'rb').read()
    root = u32(d, 8)
    tiers, kinds, ranges, table = u32(d, root), s16(d, root + 4), u32(d, root + 8), u32(d, root + 0xC)
    pos = ranges - FIRST_TABLE
    for kind in range(1, kinds):
        out = []
        for t in range(tiers):
            r = d[table - pos + ((kind - 1) * tiers + t + 1) * ROW:][:ROW]
            data = r[:0x14] + d[ranges - pos + r[0x20] * 4:][:4]
            out.append({'head': data[:HEAD].hex(), 'pairs': data[HEAD:].hex(), 'exp': u32(r, 0x14), 'exp_step': u16(r, 0x18),
                        'attack': s16(r, 0x1A), 'attack_growth': r[0x1E], 'accuracy': s16(r, 0x1C), 'accuracy_growth': r[0x1F]})
        disk = '05%02x%02x00' % (family - FIRST_GUN, kind - 1)
        if disk[:6] not in shop:
            continue            # no shop sells a disk for it, so no one can learn it
        rows.append({'id': 'bullet-%02x%02x' % (family, kind), 'code': '05%02x%02x00' % (family, kind), 'name': shop[disk[:6]],
                     'family': family, 'kind': kind, 'starter': False, 'max_level': tiers * 10,
                     'attack_percent': out[0]['attack'], 'accuracy_percent': out[0]['accuracy'], 'pp_cost': int(out[0]['head'][8:10], 16), 'exp': out[0]['exp'],
                     'tiers': out, 'category': 'bullet', 'disk': disk,
                     'source': os.path.basename(path) + ' kind %d, %d tiers of 10 levels; name from the shop disk %s' % (kind, tiers, disk),
                     'wiki': 'none: bullets use the game\'s own numbers'})
sheet['rows'] = rows
cols = sheet['columns']
for c in ('category', 'disk'):
    if c not in cols:
        cols.insert(cols.index('code') + 1, c)
json.dump(sheet, open(SHEET, 'w', encoding='utf-8', newline='\n'), indent=1, ensure_ascii=False)
for r in rows:
    if r['category'] == 'bullet':
        print(r['code'], r['disk'], r['name'], 'Lv1 %d%% / %d%%, %d PP, %d exp a level' % (r['attack_percent'], r['accuracy_percent'], r['pp_cost'], r['exp']))
