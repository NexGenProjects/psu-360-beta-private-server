"""Work out sheets/shop_items.json from the game's own shop tables (dev tool, never shipped).
Each counter of sheets/shops.json names one of the game's lists (itemShopData<stage>_<category>.ynr, group = planet;
loaded the way 821D2E18 and 821D24D8 do offline), its prices come from item00ValueData.ynr (823E1218, 823E1148) and
its names from the game's text files.
usage: python -I tools/shop_items.py <folder of unpacked xf_ItemShopData files> <folder of unpacked ga_Text_AE files> [dev/All Items.json]"""
import glob, json, os, struct, sys

SHOPS, TEXT = sys.argv[1], sys.argv[2]
# optional: the game folder's dev/All Items.json (the server writes it): names for items the text files above don't cover (materials, boards,
# parts, room goods), added 2026-12-21 for the full conversion's shops
NAMES = {}
if len(sys.argv) > 3 and os.path.exists(sys.argv[3]):
    NAMES = {x['item']: x['name'] for x in json.load(open(sys.argv[3], encoding='utf-8')) if x.get('name')}
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEETS = os.path.join(ROOT, 'sheets')
CATEGORIES = ['00Weapon', '01Shield', '02Medicine', '03Disk', '04ButickM', '05ButickF', '06PartsM', '07PartsF',
              '08Material', '09Board', '10Misc', '11Unit', '12Dungeon']      # 8274763C, in category order
MAKERS = ['ItemWeapon01GRM', 'ItemWeapon02CON', 'ItemWeapon03TNR', 'WItemWeapon04KBR']   # weapon code byte 3


def u32(d, a): return struct.unpack('>I', d[a:a + 4])[0]
def u16(d, a): return struct.unpack('>H', d[a:a + 2])[0]


def text(name):
    """A text file: groups of UTF-16 lines (little-endian, like every _AE text file)."""
    d = open(os.path.join(TEXT, name + '_Text_AE.bin' if 'Weapon' in name else name + '_AE.bin'), 'rb').read()
    le = lambda o: struct.unpack('<I', d[o:o + 4])[0]
    at = le(4)
    first = le(le(at))
    n = (le(at) - at) // 4
    groups = []
    for g in range(n):
        a = le(at + g * 4)
        b = le(at + (g + 1) * 4) if g + 1 < n else first
        lines = []
        for i in range((b - a) // 4):
            o = e = le(a + i * 4)
            while e + 1 < len(d) and d[e:e + 2] != b'\0\0':
                e += 2
            lines.append(d[o:e].decode('utf-16-le'))
        groups.append(lines)
    return groups


def line(groups, g, i):
    return groups[g][i] if g < len(groups) and i < len(groups[g]) else ''


weapons = {m: text(m) for m in MAKERS}
shields = text('ItemShieldText')
general = text('ItemGeneralText')
arts = text('ItemAbilityText')
# group of ItemGeneralText or ItemAbilityText by the first two bytes of the code
GENERAL = {0x0301: 16, 0x0302: 17, 0x0C01: 20, 0x0C02: 21, 0x0F01: 18}
ART_FIRST = {4: 0, 5: 13, 6: 23}      # skills (by weapon family), bullets (by gun family from 14), technics (fire, ice, lightning, ground, light, dark)


def name(code):
    c = bytes.fromhex(code)
    if c[0] == 1:
        return line(weapons[MAKERS[c[3] & 3]], c[1] - 1, c[2])
    if c[0] == 2:
        return line(shields, c[3] & 0x3F, c[2])
    if c[0] == 8:
        return line(shields, 2 + c[1], c[2])
    if c[0] in ART_FIRST:
        art = line(arts, ART_FIRST[c[0]] + c[1] - 1, c[2])
        return art                     # the bag shows a disk's icon by its category, so the art's own name is the item's
    g = GENERAL.get(c[0] << 8 | c[1])
    return line(general, g, c[2]) if g is not None else ''


values = open(os.path.join(SHOPS, 'item00ValueData.ynr'), 'rb').read()


def price(code):
    """823E1218: the category's row by the code's last byte, then a sorted list of {code without that byte, variant; price}."""
    c = bytes.fromhex(code)
    root = u32(values, 8)
    count, table = u32(values, root + (c[0] - 1) * 8), u32(values, root + (c[0] - 1) * 8 + 4)
    variant = c[3] & 0x3F
    if variant >= count:
        variant = 0         # clothes and parts: the last byte is the colour, every colour at the one price (added 2026-12-21)
    n, at = u16(values, table + variant * 8), u32(values, table + variant * 8 + 4)
    key = int(code[:6], 16) << 8 | variant
    for i in range(n):
        if u32(values, at + i * 8) == key:
            return u32(values, at + i * 8 + 4)
    return 0


def items(stage, category, group):
    d = open(os.path.join(SHOPS, 'itemShopData%02d_%s.ynr' % (stage, CATEGORIES[category])), 'rb').read()
    j = u32(d, 8) + group * 8
    n, p = u32(d, j), u32(d, j + 4)
    return ['%08x' % u32(d, p + k * 4) for k in range(n)]


with open(os.path.join(SHEETS, 'shops.json'), encoding='utf-8') as f:
    shops = json.load(f)['rows']
rows, missing = [], []
for s in shops:
    if s.get('menu', 0) != 0:       # only a buy and sell counter has a list (grinders, clothes, Lumilass do not), added 2026-12-21
        continue
    for order, code in enumerate(items(s['stage'], s['category'], s['group'])):
        n, p = name(code) or NAMES.get(code, '') or NAMES.get(code[:6] + '00', ''), price(code)
        if not n or p <= 0:
            missing.append((s['id'], code, n, p))
            continue
        rows.append({'id': '%s-%s' % (s['id'], code), 'counter': s['id'], 'order': order, 'item': code, 'name': n, 'price': p,
                     'source': 'itemShopData%02d_%s.ynr group %d, item00ValueData.ynr, text files; by tools/shop_items.py' % (s['stage'], CATEGORIES[s['category']], s['group'])})
with open(os.path.join(SHEETS, 'shop_items.json'), 'w', encoding='utf-8', newline='\n') as f:
    json.dump({'sheet': 'shop_items',
               'about': "What each counter of sheets/shops.json sells, in the game's own order, from the game's own shop lists by tools/shop_items.py. One row = one item on one counter, generated into Shops.Items and copied into MongoDB (<city>.ShopItems) the first time a host runs the server; after that the database is theirs to change. price: Meseta, from item00ValueData.ynr. Every item also needs its row in sheets/item_details.json.",
               'columns': ['id', 'counter', 'order', 'item', 'name', 'price', 'source'], 'rows': rows}, f, indent=1, ensure_ascii=False)
    f.write('\n')
print(len(rows), 'rows')


def sell(rate, p):
    """823E16C8: (float)(int)(rate * price) * 0.0001 as an int, made positive, at least 1."""
    v = (rate * p) & 0xFFFFFFFF
    v = v - (1 << 32) if v >= 1 << 31 else v
    s = int(struct.unpack('f', struct.pack('f', float(v)))[0] * struct.unpack('f', struct.pack('f', 0.0001))[0])
    return max(abs(s), 1)


worth = []
root = u32(values, 8)
for cat in range(1, 0x20):
    if root + cat * 8 > len(values):
        break
    count, table = u32(values, root + (cat - 1) * 8), u32(values, root + (cat - 1) * 8 + 4)
    for variant in range(count):
        n, rate, at = u16(values, table + variant * 8), u16(values, table + variant * 8 + 2), u32(values, table + variant * 8 + 4)
        for i in range(n):
            code, p = '%08x' % u32(values, at + i * 8), u32(values, at + i * 8 + 4)
            worth.append({'id': 'value-' + code, 'item': code, 'price': p, 'sell': sell(rate, p), 'source': 'item00ValueData.ynr category %d variant %d (sell rate %d/10000); by tools/shop_items.py' % (cat, variant, rate)})
# clothes and parts sold in a colour (the code's last byte) the value table lists only under colour 0: each colour a shop sells gets
# that row's price and sell, and its item_details row is the base item's (added 2026-12-21, the full conversion's clothes counters)
have_value = {w['item']: w for w in worth}
details_path = os.path.join(SHEETS, 'item_details.json')
details = json.load(open(details_path, encoding='utf-8'))
have_detail = {d['item']: d for d in details['rows']}
added_details = 0
for r in rows:
    code, base = r['item'], r['item'][:6] + '00'
    if code not in have_value and base in have_value:
        w = dict(have_value[base], id='value-' + code, item=code, source=have_value[base]['source'] + '; colour %s of %s' % (code[6:], base))
        worth.append(w)
        have_value[code] = w
    if code not in have_detail and base in have_detail:
        d = dict(have_detail[base], id='item-' + code, item=code, source=have_detail[base]['source'] + '; colour %s of %s (tools/shop_items.py)' % (code[6:], base))
        details['rows'].append(d)
        have_detail[code] = d
        added_details += 1
if added_details:
    with open(details_path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(details, f, indent=1, ensure_ascii=False)
        f.write('\n')
    print(added_details, 'item_details rows added for colours')
with open(os.path.join(SHEETS, 'item_values.json'), 'w', encoding='utf-8', newline='\n') as f:
    json.dump({'sheet': 'item_values',
               'about': "What the game says every item is worth, from item00ValueData.ynr by tools/shop_items.py. One row = one item code (its last byte without the top two bits), generated into Shops.Values. sell: what a shop pays for one, worked out the way the game shows it (823E16C8: price x the row's rate / 10000), so the server pays the same.",
               'columns': ['id', 'item', 'price', 'sell', 'source'], 'rows': worth}, f, indent=1)
    f.write('\n')
print(len(worth), 'item values')
for m in missing:
    print('left out (no name or price):', m)
