"""sheets/player_ailments.json: which status a player's weapon, bullet, technic or trap may give a creature (added 2026-12-26).
usage: python -X utf8 tools/player_ailments.py <DATA folder of the game> <folder with AOTI 360's ga_ItemParam.nbl>
Read by the game's own code: a blow or a skill art takes the weapon's own status (823A7FF0; the arts have none), a shot the bullet's (823A83A8, 823E05A0: row +0xA status, +0xB level), a technic its row's
(823E1340: +0x18, +0x19), a trap its row's (823A8BF8: +0x10, +0x11, +0x12 not 0: it always takes). The status number is a place in 8203B280, the level counts from 1 (823ABB20). AOTI's rows hold the same
numbers in the same order (its weapon rows are 0x26 bytes, +0xA and +0xB; its trap rows 0x14, +0xE and +0xF; its technics leave out the place the beta keeps empty)."""
import collections, importlib.util, json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
spec = importlib.util.spec_from_file_location('nbl', os.path.join(HERE, 'nbl.py')); N = importlib.util.module_from_spec(spec); spec.loader.exec_module(N)
BITS = [0, 1, 2, 4, 8, 0x10, 0x20, 0x40, 0x80, 0x100, 0x200, 0x400, 0x1000000, 0x2000000, 0x4000000, 0x2000, 0x1000, 0x80000, 0x4000, 0x100000, 0x8000, 0x200000, 0x10000, 0x400000,
        0x20000, 0x2000000, 0x802000, 0x8000000, 0x10000000]      # 8203B280
KNOCKS = {'05150800'}      # whose row's reaction (+9: 823ABAC8) goes to the creature too: only those asked for (Yak Maga, 2026-12-26); for all others it is as it was
GIVEN = 0x7C7FF      # what a creature can have: burning to instant death, a stat down; the rest is for the caster, not in yet
load = lambda n: json.load(open(os.path.join(SHEETS, n + '.json'), encoding='utf-8'))['rows']


def files(folder):
    """{name: its bytes, every pointer made a place in the file}"""
    a = N.read(os.path.join(folder, 'ga_ItemParam.nbl')); out = {}
    for f in a['files']:
        d = bytearray(a['body'][f['pos']:f['pos'] + f['size']])
        for p in a['ptrs']:
            if f['pos'] <= p <= f['pos'] + f['size'] - 4: q = p - f['pos']; d[q:q + 4] = struct.pack('>I', (struct.unpack_from('>I', d, q)[0] - f['pos']) & 0xFFFFFFFF)
        out[f['name']] = bytes(d)
    return out


u = lambda d, o: struct.unpack_from('>I', d, o)[0]
def one(F, start): return next((F[n] for n in F if n.startswith(start)), None)


def weapon(F, code, aoti):
    d = one(F, 'itemWeaponParam_%02d' % code[1]); size, at = (0x26, 0xA) if aoti else (0x40, 0xC)
    if d is None: return None
    r, m = u(d, 8), code[3] & 0x3F; t, k = u(d, r + 8 + 4 * m), d[r + 0x18 + 0xE * m + code[2]]
    return None if not t or k == 0xFF else (d[t + k * size + at], d[t + k * size + at + 1], 0)


def bullet(F, family, kind):
    d = one(F, 'itemBulletParam_%02d' % family); r = u(d, 8); tiers, t = u(d, r), u(d, r + 0xC)
    if kind >= struct.unpack_from('>h', d, r + 4)[0]: return [(0, 0, 0)] * 3      # AOTI's eighth kind: the beta's file ends before it
    return [(d[x + 0xA], d[x + 0xB], d[x + 3] & 4) for x in (t + ((kind - 1) * tiers + j + 1) * 0x24 for j in range(3))]


def technic(F, family, kind, aoti):
    d = one(F, 'itemTechParam_%02d' % family); r = u(d, 8); tiers, t = u(d, r), u(d, r + (0x10 if aoti else 0xC))
    empty = next((k for k in range(u(one(BETA, 'itemTechParam_%02d' % family), u(one(BETA, 'itemTechParam_%02d' % family), 8) + 4)) if beta_empty(family, k)), 99); k = kind - (1 if aoti and kind > empty else 0)
    return [(d[x + 0x18], d[x + 0x19], d[x + 0xF] & 1) for x in (t + (k * tiers + j) * 0x20 for j in range(3))]


def beta_empty(family, k): d = one(BETA, 'itemTechParam_%02d' % family); x = u(d, u(d, 8) + 0xC) + k * 3 * 0x20; return d[x + 0xC:x + 0xF] == b'\0\x64' + d[x + 0xE:x + 0xF] and d[x + 0x18] == 0 and d[x + 0x13] == (0xC if d[x + 0x13] == 0xC else 0x12)


def trap(F, code, aoti):
    d = F['itemTrapParam.ynr']; r = u(d, 8); g = r + 8 * (code[1] - 1)
    if not aoti: x = u(d, g + 4) + code[2] * 0x16; return d[x + 0x10], d[x + 0x11], int(d[x + 0x12:x + 0x14] != b'\0\0')
    x = 0x1C + (0x14 * 11 if code[1] == 2 else 0) + code[2] * 0x14; return d[x + 0xE], d[x + 0xF], 1


BETA, AOTI = files(sys.argv[1]), files(sys.argv[2]); names = {r['item']: r['name'] for r in load('item_catalog')}; ail = {int(r['bit'], 16): r['id'] for r in load('ailments')}; rows, other = [], []
def add(kind, code, name, was, now, reaction=0):
    now = now or was
    if not any(x[0] for x in was + now): return
    bits = {BITS[x[0]] for x in now if x[0]} or {BITS[x[0]] for x in was if x[0]}; assert len(bits) == 1 and all(x[0] in (0, y[0]) or not y[0] for x, y in zip(was, now)), (name, was, now); bit = bits.pop()
    if not bit & GIVEN: other.append(name); return
    rows.append(collections.OrderedDict([('kind', kind), ('code', code), ('name', name), ('status', ail[bit]), ('bit', '%X' % bit), ('levels', [x[1] for x in now]), ('beta_levels', [x[1] for x in was]), ('always', int(any(x[2] for x in now)))] + ([('reaction', reaction)] if reaction else [])))
IMPORTED = os.path.join('E:/Emulators/Xbox 360/Xenia PSU Private EMU/dev', 'Imported Items.json')      # the items tools/pc_items.py brought in are items too (added 2026-12-26: until then their traps had no row here)
in_catalog = {r['item'] for r in load('item_catalog')}; imported = [r for r in json.load(open(IMPORTED, encoding='utf-8')) if r['item'] not in in_catalog]; names.update({r['item']: r['name'] for r in imported})
for r in load('item_catalog') + imported:
    c = bytes.fromhex(r['item'])
    if c[0] == 1: b = weapon(BETA, c, 0); a = weapon(AOTI, c, 1); (b or a) and add('weapon', r['item'], r['name'], [b or (0, 0, 0)], [a] if a else None)
    if c[0] == 0xC: add('trap', r['item'], r['name'], [trap(BETA, c, 0)], [trap(AOTI, c, 1)])
for r in load('photon_arts'):
    c = bytes.fromhex(r['code'])
    if r['category'] == 'bullet': add('bullet', r['code'], r['name'], bullet(BETA, r['family'], r['kind']), bullet(AOTI, r['family'], r['kind']), int(r['tiers'][0]['head'][18:20], 16) if r['code'] in KNOCKS else 0)
    if r['category'] == 'technic': add('technic', r['code'], r['name'], technic(BETA, r['family'], r['kind'], 0), technic(AOTI, r['family'], r['kind'], 1))
d = BETA['itemLineUnitParam.ynr']; g = u(d, 8) + 0x10; units = []      # body units: +9, +0xA, +0xB pick what never takes on the wearer (823A7A30: 8203B22C, 8203B21C, 8203B210)
for i in range(u(d, g)):
    x = d[u(d, g + 4) + i * 0xC:][:0xC]; m = sum(b for at, bits in ((9, (1, 2, 4, 8, 0x10)), (10, (0x20, 0x40, 0x80, 0x100)), (11, (0x400, 0xF80000, 0x7C000))) for j, b in enumerate(bits) if x[at] >> j & 1); c = '0803%02x00' % i
    if m and c in names: units.append(collections.OrderedDict([('code', c), ('name', names[c]), ('keeps_out', '%X' % m)]))
sheet = collections.OrderedDict([('sheet', 'player_ailments'), ('about', __doc__.split('usage:')[0].split(': ', 1)[1].strip() + ' Written by tools/player_ailments.py from the game\'s own ga_ItemParam.nbl and AOTI 360\'s. levels: of the status '
    '(ailments.json, there counted from 0, here from 1; 0: none) for the art\'s levels 1-10, 11-20, 21 and up, or the one of a weapon or trap; AOTI\'s, the beta\'s in beta_levels (damage_rules ailments_from_players 1: AOTI\'s, 2: '
    'the beta\'s). always 1: it always takes. reaction, where a row has it: what a hit that hurts does to the creature, the number of the art\'s own row (3: it falls). Skill arts give what the weapon gives. Left out, as they do something for the caster: ' + ', '.join(sorted(other)) + '.'),
    ('units_about', 'Units of a line shield that keep statuses off their wearer: keeps_out, the bits of ailments.json (823A7A30).'), ('units', units),
    ('columns', ['kind', 'code', 'name', 'status', 'bit', 'levels', 'beta_levels', 'always']), ('rows', rows)])
with open(os.path.join(SHEETS, 'player_ailments.json'), 'w', encoding='utf-8', newline='\n') as o:
    o.write(json.dumps({k: v for k, v in sheet.items() if k != 'rows'}, indent=1, ensure_ascii=False)[:-2] + ',\n "rows": [\n' + ',\n'.join('  ' + json.dumps(x, ensure_ascii=False) for x in rows) + '\n ]\n}\n')
print(collections.Counter(r['kind'] for r in rows), 'left out:', other)
