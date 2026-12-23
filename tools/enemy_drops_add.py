"""Drops for every sheets/enemies.json enemy that has none in sheets/enemy_drops.json, from the game's own itemEnemyDrop.ynr (added 2026-12-21,
the full conversion: the 48 full-game enemies). Rows from +0x1C, 0x10 bytes each, two per enemy at 2 x its kind (the EnemyText / LV table name
index: Pannon kind 4 = rows 8 and 9, the sheet's pannon drops): {u32 item, u32 item, u32 item, u16 threshold, u16 threshold}; the game rolls
0-50000 (821CEEE8): item 1 below the first threshold, item 2 below the second, item 3 up to 50000; an empty code is no drop. Names from the
game folder's dev/All Items.json. Existing rows are left as they are.

usage: python -I tools/enemy_drops_add.py <itemEnemyDrop.ynr> <dev/All Items.json> [write]"""
import collections, json, os, struct, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def main():
    d = open(sys.argv[1], 'rb').read()
    names = {x['item']: x['name'] for x in json.load(open(sys.argv[2], encoding='utf-8'))}
    write = len(sys.argv) > 3 and sys.argv[3] == 'write'
    root = struct.unpack('>I', d[8:12])[0]
    first = struct.unpack('>H', d[root:root + 2])[0]
    rows_n = first              # the root's first u16 (0x32 = 50 rows: enemy kinds 0-24); the rows after them are laid out differently (not decoded)
    details = {x['item'] for x in json.load(open(os.path.join(ROOT, 'sheets', 'item_details.json'), encoding='utf-8'))['rows']}
    ep = os.path.join(ROOT, 'sheets', 'enemy_drops.json')
    t = open(ep, encoding='utf-8').read()
    s = json.loads(t, object_pairs_hook=collections.OrderedDict)
    have = {r['enemy'] for r in s['rows']}
    enemies = json.load(open(os.path.join(ROOT, 'sheets', 'enemies.json'), encoding='utf-8'))['rows']
    check = [r for r in s['rows'] if r['enemy'] == 'pannon']
    added = 0
    for e in enemies:
        if e['id'] in have:
            continue
        n = 0
        for roll in (1, 2):
            i = 2 * e['kind'] + roll - 1
            if i >= rows_n:
                continue
            r = d[0x1C + 16 * i:0x1C + 16 * i + 16]
            items = struct.unpack('>3I', r[:12])
            t1, t2 = struct.unpack('>2H', r[12:16])
            cuts = [(items[0], t1), (items[1], t2 - t1), (items[2], 50000 - t2)]
            for code, share in cuts:
                c = '%08x' % code
                if code == 0 or share <= 0 or c not in details:
                    continue
                n += 1
                s['rows'].append(collections.OrderedDict([('id', '%s-%d' % (e['id'], n)), ('enemy', e['id']), ('roll', roll), ('item', c),
                    ('name', names.get(c, names.get(c[:6] + '00', c))), ('percent', round(share / 500.0, 2)), ('amount', 1), ('tier', 'Common'),
                    ('source', "itemEnemyDrop.ynr row %d (kind %d); tools/enemy_drops_add.py, 2026-12-21" % (i, e['kind']))]))
                added += 1
        print(e['id'], n)
    print('added', added)
    if write:
        line = t.split('\n')[1]
        ind = len(line) - len(line.lstrip(' '))
        open(ep, 'w', encoding='utf-8', newline='\n').write(json.dumps(s, indent=ind, ensure_ascii=False) + '\n')
        print('written')


if __name__ == '__main__':
    main()
