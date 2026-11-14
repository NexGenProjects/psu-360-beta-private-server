"""Work out sheets/item_details.json from the game's own item tables (dev tool, never shipped).
Reads the files of DATA/ga_ItemParam.nbl the way 823E1E28 (details), 823E14F0, 823E0DF8, 823E1618 (item fields) and 823E2398 (equip bytes) do.
usage: python -I tools/item_details.py <folder holding the unpacked ga_ItemParam files>"""
import glob, json, os, struct, sys

SRC = sys.argv[1]
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEETS = os.path.join(ROOT, 'sheets')
FIRST_TABLE = 0x1C      # a file's first table sits here, so its first pointer gives the file's place in the archive
LINE_EQUIP = bytes.fromhex('000a000a000a0000000000000000' + '0000')     # 8203EFD8, the shape 823A7910 fills


def load(name):
    with open(os.path.join(SHEETS, name + '.json'), encoding='utf-8') as f:
        return json.load(f)


def game(pattern):
    with open(glob.glob(os.path.join(SRC, pattern))[0], 'rb') as f:
        d = f.read()
    root = struct.unpack('>I', d[8:12])[0]
    return d, root


def u32(d, a): return struct.unpack('>I', d[a:a + 4])[0]
def u16(d, a): return struct.unpack('>H', d[a:a + 2])[0]
def le16(v): return struct.pack('<H', v)


def base(d, root):
    """Where the file sits in the archive: its lowest table is at FIRST_TABLE. A sword's file starts with the combo rows (root +0); a rod's or
    wand's has none (root +0 points past its end) and starts with a stats table, which the old reading missed: every Force weapon came out
    as nonsense (PP 4883, no class bits, 'Cannot equip: Type', creator 2026-11-11)."""
    tables = [u32(d, root + 8 + v * 4) for v in range(4)] + [u32(d, root)]
    return min(t for t in tables if t) - FIRST_TABLE


def pp_seconds(code):
    """How long a weapon takes to fill from empty, the word after its PP (823DA4F0: PP x 5 / this, every 5 seconds)."""
    if code[0] != 1:
        return 0
    d, root = game('itemWeaponParam_%02d*.ynr' % code[1])
    pos = base(d, root)
    variant = code[3] & 0x3F
    index = struct.unpack('b', d[root + 0x18 + code[2] + variant * 0xE:][:1])[0]
    table = u32(d, root + 8 + variant * 4)
    return u16(d[table - pos + index * 0x40:][:0x40], 0x1A)


def grinds(row):
    """How many times a weapon can be ground (823E2DD8): its row's two 10-byte grind lists at +0x2C and +0x36 are counted up to the
    first level where both are 0, at most 10. The grind menu (82359E00) lets a weapon be ground while its grind is below this."""
    n = 0
    while n < 10 and (row[0x2C + n] or row[0x36 + n]):
        n += 1
    return n


def weapon(code):
    d, root = game('itemWeaponParam_%02d*.ynr' % code[1])
    pos = base(d, root)
    variant = code[3] & 0x3F
    index = struct.unpack('b', d[root + 0x18 + code[2] + variant * 0xE:][:1])[0]
    table = u32(d, root + 8 + variant * 4)
    if index < 0 or index > 14 or table == 0:
        return None
    row = d[table - pos + index * 0x40:][:0x40]
    x51, x52 = d[root + 0x51], d[root + 0x52]
    pp = struct.unpack('>h', row[0x18:0x1A])[0]
    detail = bytearray(0x18)
    detail[4:6] = le16(pp)
    detail[6:8] = le16(u16(row, 8))
    detail[8:0xA] = le16(u16(row, 0xA))
    detail[0xA:0xC] = le16(u16(row, 0xE))
    detail[0xC:0xE] = le16(u16(row, 0x10))
    detail[0xE], detail[0xF], detail[0x10] = row[0x12], row[0x13], row[0x14]
    detail[0x11], detail[0x12], detail[0x13] = x51, x52, row[0x16] & 0xF
    detail[0x15] = grinds(row)
    detail[0x16] = row[0]
    tail = bytearray(0x14)
    tail[0:2] = le16(pp)
    tail[2:4] = le16(pp)
    tail[6] = row[0x16] & 0xF
    tail[8], tail[9] = min(row[0x13], 6), row[0x14]
    tail[0xA], tail[0xB] = x52 if x52 < 4 else 0, x51 if x51 < 3 else 0
    rows = u32(d, root) - pos + row[3] * 8
    equip = bytearray(0x10)
    equip[0:4] = struct.pack('<I', row[0x15] - 1 if row[0x15] else u32(d, root + 4))
    for i in range(4):
        if rows + i * 2 + 2 <= len(d):          # a rod or wand file has no combo rows
            equip[4 + i * 2:6 + i * 2] = le16(u16(d, rows + i * 2))
    equip[0xC] = row[4] | (0x80 if row[0x15] else 0)
    equip[0xD], equip[0xE], equip[0xF] = row[0], row[1], row[2]
    return bytes(detail), bytes(tail), bytes(equip), row[0x2C:0x36], row[0x36:0x40]


def line(code):
    variant = code[3] & 0x3F
    d, root = game('itemShieldParam_%02d*.ynr' % (variant + 1))
    pos = u32(d, root + 4) - FIRST_TABLE
    if code[2] >= u32(d, root):
        return None
    row = d[u32(d, root + 4) - pos + code[2] * 0x18:][:0x18]
    detail = bytearray(0x18)
    detail[4:6] = le16(u16(row, 0x14))
    detail[6:8] = le16(u16(row, 8))
    detail[8:0xA] = le16(u16(row, 0xA))
    detail[0xA:0xC] = le16(u16(row, 0xE))
    detail[0xC:0xE] = le16(u16(row, 0x10))
    detail[0xE:0x10] = le16(u16(row, 0x16))
    detail[0x10], detail[0x11], detail[0x12] = row[1], row[2], row[0x12]
    tail = bytearray(0x14)
    tail[6] = row[1] >> 4
    tail[8], tail[9] = row[1] & 0xF, row[2]
    tail[0xA] = row[0x12] & 0xF
    return bytes(detail), bytes(tail), LINE_EQUIP


def consumable(code):
    d, root = game('itemConsumeParam.ynr')
    pos = u32(d, root + 4) - FIRST_TABLE
    count, table = u32(d, root + (code[1] - 1) * 8), u32(d, root + (code[1] - 1) * 8 + 4)
    if code[2] >= count:
        return None
    row = d[table - pos + code[2] * 8:][:8]
    detail = bytearray(0x18)
    detail[4:0xC] = row
    detail[8:0xA] = row[5:3:-1]
    tail = bytearray(0x14)
    tail[0:2] = le16(max(min(row[1], 99), 1))
    kind = row[0]
    if kind == 0:
        kind = 3 if row[6] else 5 if row[7] & 0x80 else row[7] >> 4 & 4
    tail[8] = kind
    return bytes(detail), bytes(tail), bytes(0x10)


def stackable():
    tail = bytearray(0x14)
    tail[0:2] = le16(99)
    return bytes(0x18), bytes(tail), bytes(0x10)


def grinder(code):
    """A grinder (type 0x0F; 823E10A0 reads itemRefineParam row code[2], 2 bytes): stack limit, then rank (low 3 bits: 1 C, 2 B, 3 A, 4 S;
    item +0x12 low half, 823DF220) and strength (the rest, below 21: item +0x14, each point 5% less failure in 823D82B8). The grind menu
    takes a grinder of the weapon's rank or higher (823595E0)."""
    d, root = game('itemRefineParam*.ynr')
    count, table = u32(d, root), u32(d, root + 4)
    if code[2] >= count:
        return None
    stack, packed = d[table - (table - FIRST_TABLE) + code[2] * 2:][:2]
    tail = bytearray(0x14)
    tail[0:2] = le16(stack)
    tail[6] = packed & 7
    tail[8] = packed >> 3 if packed >> 3 < 0x15 else 0
    return bytes(0x18), bytes(tail), bytes(0x10)


READERS = {1: weapon, 2: line, 3: consumable, 0x0F: grinder}
codes = {r['item'] for name in ('starter_gear', 'enemy_drops', 'box_drops', 'mission_rewards', 'shop_items', 'item_catalog') for r in load(name)['rows']}      # item_catalog: every item, so one copied from the unused items' database into a counter works
variants = sorted({r['variant'] for r in load('class_stats')['rows']})
for r in load('starter_gear')['rows']:
    if r['type'] <= 2:
        codes |= {'%08x' % (int(r['item'], 16) | v) for v in variants}
rows = []
for text in sorted(codes):
    code = bytes.fromhex(text)
    if code[0] == 0x12:
        continue
    got = READERS[code[0]](code) if code[0] in READERS else stackable()
    grind_pp, grind_atp = (got[3], got[4]) if got is not None and len(got) > 3 else (bytes(10), bytes(10))
    if got is None:
        print('no row for', text)
        continue
    rows.append({'id': 'item-' + text, 'item': text, 'detail': got[0].hex(), 'tail': got[1].hex(), 'equip': got[2].hex(), 'pp_seconds': pp_seconds(bytes.fromhex(text)), 'grind_pp': grind_pp.hex(), 'grind_atp': grind_atp.hex(), 'source': 'ga_ItemParam.nbl, by tools/item_details.py'})
with open(os.path.join(SHEETS, 'item_details.json'), 'w', encoding='utf-8', newline='\n') as f:
    json.dump({'sheet': 'item_details',
               'about': "What the game needs to know about each item, worked out from the player's own item tables by tools/item_details.py. One row = one item code, generated into Zones.ItemDetails. detail: the 0x18 bytes after an item's name in 0A0A, 0A02 and 0106; its classes (+0xC), race and sex (+0xE) and rank (+0x13) decide what may equip it (823E24E0), and it holds the numbers the menu shows. tail: the item's own bytes from +0xC: PP or stack limit first; a stack limit of 0 makes the game reject the item (823DF680). equip: the 0x10 bytes of the 0105 equip reply. pp_seconds: how long a weapon takes to recover from empty. grind_pp, grind_atp: a weapon's 10 grind steps (its row +0x2C and +0x36): a successful grind from +n adds byte n of each to its full PP (item +0xE, tail +2) and its attack (item +0x10, tail +4), as the offline server does (823D9FA8); 00s for anything else.",
               'columns': ['id', 'item', 'detail', 'tail', 'equip', 'pp_seconds', 'grind_pp', 'grind_atp', 'source'], 'rows': rows}, f, indent=1)
    f.write('\n')
print(len(rows), 'rows')
for r in rows:
    print(r['item'], r['detail'], r['tail'], r['equip'])
