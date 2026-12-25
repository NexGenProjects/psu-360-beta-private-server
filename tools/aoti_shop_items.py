"""The Ambition of the Illuminus add-on's shop stock, added to sheets/shop_items.json (dev tool, never shipped; added 2026-12-21).
AOTI's xf_ItemShopData.afs keeps one NMLB a category (_<category>.nbl) holding 01.ynr-12.ynr (one a stage) in the full game's row layout
({u32 count, ptr} a planet group, u32 item codes), but the list pointers count from the NMLB's start, not the file's. Each buy counter of
sheets/shops.json (stage, category, group) gets the items AOTI's list adds after its own, if the beta knows the item (dev/All Items.json names it)
and it has a price (AOTI's item00ValueData.ynr, the same layout tools/shop_items.py reads). New items also get their item_values row (price and
sell from that table) and their item_details row when the item's base (colour 00) has one. Rows already on the counter are left as they are.
usage: python -I tools/aoti_shop_items.py <AOTI xf_ItemShopData.afs, taken out of its package> <dev/All Items.json> [--pc]
--pc (added 2026-12-22, 'keep importing pc missions shops and so on but do not import models'): the PC Clementine patch's xf_ItemShopData.afs
(DATA/96d3bd8eaff07aa281e0f46548fd0c85, the online game's last stock): the same lists little-endian (NMLL, NN.xnr, item00ValueData.xnr); its rows
are tagged on their own, after the AOTI ones, so either run leaves the other's rows. Items only: no model or texture is brought over."""
import json, os, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nbl

SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
CATEGORIES = ['00Weapon', '01Shield', '02Medicine', '03Disk', '04ButickM', '05ButickF', '06PartsM', '07PartsF',
              '08Material', '09Board', '10Misc', '11Unit', '12Dungeon']
PC = '--pc' in sys.argv
TAG = 'PC Clementine shop stock (aoti_shop_items --pc)' if PC else 'tools/aoti_shop_items.py'
WHO, EXT = ('PC Clementine', 'xnr') if PC else ('AOTI', 'ynr')
u32 = lambda d, a: struct.unpack('<I' if PC else '>I', d[a:a + 4])[0]
u16 = lambda d, a: struct.unpack('<H' if PC else '>H', d[a:a + 2])[0]


def afs_files(path):
    """Every file of every NMLB in an AFS: {'<nbl>/<file>': (bytes, its place in the NMLB's body)}."""
    d = open(path, 'rb').read()
    n = struct.unpack('<I', d[4:8])[0]
    ents = [struct.unpack('<II', d[8 + i * 8:16 + i * 8]) for i in range(n)]
    noff = struct.unpack('<I', d[8 + n * 8:12 + n * 8])[0]
    names = [d[noff + i * 48:noff + i * 48 + 32].split(b'\0')[0].decode() for i in range(n)]
    out = {}
    for nm, (o, s) in zip(names, ents):
        a = nbl.part(d[o:o + s])
        if a:
            for f in a['files']:
                out[nm + '/' + f['name']] = (a['body'][f['pos']:f['pos'] + f['size']], f['pos'])
    return out


def group_list(x, group):
    d, base = x
    j = u32(d, 8) + group * 8
    if j + 8 > len(d):
        return []
    n, p = u32(d, j), u32(d, j + 4) - base
    if n > 500 or p < 0 or p + 4 * n > len(d):
        return []
    return [d[p + k * 4:p + k * 4 + 4].hex() for k in range(n)]      # an item code is its 4 bytes in order on both (the PC keeps them unswapped)


def value(values, code):
    """(price, sell rate) from an item00ValueData.ynr (823E1218's lookup; a colour past the variants at variant 0)."""
    c = bytes.fromhex(code)
    root = u32(values, 8)
    if root + c[0] * 8 > len(values):
        return 0, 0
    count, table = u32(values, root + (c[0] - 1) * 8), u32(values, root + (c[0] - 1) * 8 + 4)
    variant = c[3] & 0x3F
    if variant >= count:
        variant = 0
    n, rate, at = u16(values, table + variant * 8), u16(values, table + variant * 8 + 2), u32(values, table + variant * 8 + 4)
    key = int(code[:6], 16) << 8 | variant
    for i in range(n):
        if u32(values, at + i * 8) == key:
            return u32(values, at + i * 8 + 4), rate
    return 0, 0


def sell(rate, p):
    v = (rate * p) & 0xFFFFFFFF
    v = v - (1 << 32) if v >= 1 << 31 else v
    s = int(struct.unpack('f', struct.pack('f', float(v)))[0] * struct.unpack('f', struct.pack('f', 0.0001))[0])
    return max(abs(s), 1)


def load(name):
    return json.load(open(os.path.join(SHEETS, name), encoding='utf-8'))


def save(name, d):
    with open(os.path.join(SHEETS, name), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(d, f, indent=1, ensure_ascii=False)
        f.write('\n')


def main():
    files = afs_files(sys.argv[1])
    names = {x['item']: x['name'] for x in json.load(open(sys.argv[2], encoding='utf-8')) if x.get('name')}
    # added 2026-12-22: items that went in at another number (dev/Imported Items.json "aoti", e.g. AOTI room goods 0B04xx as 0B01xx) are sold
    # under their beta number, priced from the AOTI number's row
    imported = os.path.join(os.path.dirname(os.path.abspath(sys.argv[2])), 'Imported Items.json')
    alias = {r['aoti']: r['item'] for r in (json.load(open(imported, encoding='utf-8')) if os.path.exists(imported) else []) if r.get('aoti')}
    values = files['item00ValueData.nbl/item00ValueData.%s' % EXT][0]
    shops, items, worth, details = load('shops.json')['rows'], load('shop_items.json'), load('item_values.json'), load('item_details.json')
    items['rows'] = [r for r in items['rows'] if TAG not in r.get('source', '')]
    worth['rows'] = [r for r in worth['rows'] if TAG not in r.get('source', '')]
    details['rows'] = [r for r in details['rows'] if TAG not in r.get('source', '')]
    have_value = {w['item'] for w in worth['rows']}
    have_detail = {d['item']: d for d in details['rows']}
    added, left = 0, []
    for s in shops:
        if s.get('menu', 0) != 0:
            continue
        x = files.get('_%s.nbl/%02d.%s' % (CATEGORIES[s['category']], s['stage'], EXT))
        if not x:
            continue
        mine = [r for r in items['rows'] if r['counter'] == s['id']]
        on = {r['item'] for r in mine}
        order = max([r['order'] for r in mine if 'tools/room_ticket.py' not in r.get('source', '')], default=-1) + 1      # the room ticket stays last (added 2026-12-25)
        for listed in group_list(x, s['group']):
            code = alias.get(listed, listed)
            if code in on:
                continue
            base = code[:6] + '00'
            name = names.get(code) or names.get(base)
            price, rate = value(values, listed)
            detail = have_detail.get(code) or have_detail.get(base)
            if not name or price <= 0 or not detail:
                left.append((s['id'], code, name, price, bool(detail)))
                continue
            src = "%s xf_ItemShopData.afs _%s.nbl %02d.%s group %d, %s item00ValueData.%s; %s" % (WHO, CATEGORIES[s['category']], s['stage'], EXT, s['group'], WHO, EXT, TAG)
            items['rows'].append({'id': '%s-%s' % (s['id'], code), 'counter': s['id'], 'order': order, 'item': code, 'name': name, 'price': price, 'source': src})
            order += 1
            on.add(code)
            added += 1
            if code not in have_value:
                worth['rows'].append({'id': 'value-' + code, 'item': code, 'price': price, 'sell': sell(rate, price), 'source': '%s item00ValueData.%s (sell rate %d/10000); %s' % (WHO, EXT, rate, TAG)})
                have_value.add(code)
            if code not in have_detail:
                d = dict(detail, id='item-' + code, item=code, source=('as %s; %s' % (detail['id'], TAG)) if PC else detail['source'] + '; %s' % TAG)
                details['rows'].append(d)
                have_detail[code] = d
    save('shop_items.json', items)
    save('item_values.json', worth)
    save('item_details.json', details)
    print(added, WHO, 'items added to the counters;', len(left), 'left out (unknown to the beta, no price, or no item details)')
    unknown = sorted({c for _, c, n, _, _ in left if not n})
    print(len(unknown), 'codes the beta does not know')


main()
