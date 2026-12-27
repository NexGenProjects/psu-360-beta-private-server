"""A fake player through the fight: bag bytes, equipping, switches, every enemy and a box down, drops, pickups, money, using a Monomate, the mission clear and
its rewards, the instance gone, and the bag still right at the next login.
LOOTBOT_LEVEL=n (added 2026-12-22): start at level n one XP short of n + 1 and check the level-up and a class level-up at the clear (see below).
LOOTBOT_LEVEL_TO=m (added 2026-12-26): one XP short of m instead, so the first kill takes it over every level between.
usage: python -I tools/lootbot.py <account json holding a character> [host]"""
import base64, json, os, socket, struct, sys, time

SRC = sys.argv[1]
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
XUID = 'feedfacecafe%04x' % (int(time.time()) & 0xFFFF)
QUEST = 1000000
ENEMIES = [0x401, 0x402, 0x403, 0x404, 0x405, 0x40B, 0x40C, 0x40D]
BOX = 0x414         # walkway-2, the first box of block 1: the game numbers boxes after the enemies (0x400 + 20 spawn slots), 0.6.117
ITEMS_AT = 0x2C + 0x144
SEEN = {}


def recv_exact(s, n):
    b = b''
    while len(b) < n:
        c = s.recv(n - len(b))
        if not c:
            raise SystemExit('connection closed')
        b += c
    return b


def recv_frame(s):
    head = recv_exact(s, 8)
    size = struct.unpack('<I', head[:4])[0]
    return head + recv_exact(s, size - 8)


def recv_packet(s):
    built, have = None, 0
    while True:
        p = recv_frame(s)
        if p[4] != 0x0B:
            SEEN['%02X%02X' % (p[4], p[5])] = p
            return p
        total, at = struct.unpack('<II', p[8:16])
        if at == 0:
            built, have = bytearray(total), 0
        built[at:at + len(p) - 16] = p[16:]
        have += len(p) - 16
        if have >= total:
            SEEN['%02X%02X' % (built[4], built[5])] = bytes(built)
            return bytes(built)


def cmd(p):
    return '%02X%02X' % (p[4], p[5])


def packet(cat, sub, size, chan=2):
    p = bytearray(size)
    p[0:4] = struct.pack('<I', size)
    p[4], p[5], p[6] = cat, sub, chan
    return p


seen = []


def until(s, want):
    while True:
        p = recv_packet(s)
        seen.append(p)
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return p


def no_bag_since(start, where):
    # 0.6.93: a game that already holds the bag must not get it again (each 0A0A+0A06 adds a whole copy, 8224B360)
    got = [cmd(p) for p in seen[start:]]
    if '0A0A' in got or '0A06' in got:
        raise SystemExit(where + ': the bag went again to a game that holds it: ' + ' '.join(got))


def bag_items(bag):
    out = []
    for i in range(bag[0x2C]):
        at = ITEMS_AT + i * 0x24
        out.append((bag[at], struct.unpack('<I', bag[at + 4:at + 8])[0], bag[at + 8:at + 12].hex(), struct.unpack('<I', bag[at + 12:at + 16])[0], struct.unpack('<H', bag[at + 16:at + 18])[0]))
    return out


def login(block):
    s = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_LOGIN_PORT', 12020))), 5)
    recv_packet(s)
    q = packet(2, 0x19, 100)
    q[0x2C:0x2C + 17] = ('X' + XUID).encode()
    s.sendall(q)
    p = recv_packet(s)
    gid, key = struct.unpack('<II', p[0x2C:0x34])
    global GID
    GID = gid           # a step names its mover at +0x2C; any other id is the partner's step (0.6.234), added 2026-12-22
    s.close()
    g = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_GAME_PORT', 12061))), 5)
    g.settimeout(5)
    recv_packet(g)
    q = packet(2, 0x0D, 60)
    q[0x2C:0x34] = struct.pack('<II', gid, key)
    g.sendall(q)
    recv_packet(g)
    if block:
        q = packet(0x0D, 2, 324)
        q[0x30:0x144] = block
        g.sendall(q)
    g.sendall(packet(2, 0x0B, 52))
    bag = until(g, '0A0A')
    g.sendall(packet(2, 0x1C, 44))
    return g, bag


def hit(g, target, attacker=0, weapon=0):
    q = packet(0xE, 0, 136)
    q[0x2C:0x30] = struct.pack('<I', 1)
    q[0x38 + 0xC:0x38 + 0x18] = struct.pack('<III', attacker, target, weapon)
    q[0x38 + 0x2C:0x38 + 0x38] = struct.pack('<fff', 160, 0, 1000)
    g.sendall(q)
    p = until(g, '0E07')
    global last_hit
    last_hit = p
    return struct.unpack('<I', p[0x30 + 0x34:0x30 + 0x38])[0], struct.unpack('<I', p[0x30 + 0x3C:0x30 + 0x40])[0]


def action(slot, act, item=0xFFFFFFFF, arg=0, arg2=0):
    q = packet(1, 5, 60)
    q[0x34], q[0x35], q[0x36], q[0x37] = slot, act, arg, arg2
    q[0x38:0x3C] = struct.pack('<I', item)
    return q


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'LOOTBOT'.encode('utf-16-le').ljust(0x40, b'\0')

g, bag = login(block)
until(g, '0236')
# A new Hunter knows no art (class_picks gives it none) and no weapon takes one by itself (2026-12-04), so the art swing below spent no PP.
# The bot learns Rising Strike as a used disk would: written into the test server's account file between two logins, as linkbot does
# (json storage only: mongo_uri empty). Added 2026-12-22.
g.sendall(packet(3, 4, 80))
g.close()
_path = os.path.join(os.environ.get('MELTY_NET_DIR') or os.path.join(os.environ['LOCALAPPDATA'], 'PSUPrivateServer'), 'accounts', XUID + '.json')
for _ in range(40):                 # saves are written in the background, every SaveWriteSeconds (3)
    time.sleep(0.25)
    if os.path.exists(_path):
        break
time.sleep(0.5)
if not os.path.exists(_path):
    raise SystemExit('no account file ' + _path + ': run against a test server with json storage (mongo_uri empty)')
_saved = json.loads(open(_path, encoding='utf-8-sig').read())
_art = next(r for r in json.load(open(os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets', 'photon_arts.json'),
                                    encoding='utf-8'))['rows'] if r['name'] == 'Rising Strike')
_saved['Characters'][0]['Arts'] = [{'Code': int(_art['code'], 16), 'Name': 'Rising Strike', 'Level': 1, 'Exp': 0}]
# LOOTBOT_LEVEL (added 2026-12-22): the character starts at that level, one XP short of the next, and Hunter one mission point short of the next
# class level, both in the set sheets/levels.json level_rules picks; at the top of the set (the beta's 100, its 10 class levels) it starts with
# XP and points past the top instead, which must be kept and never cut down. LOOTBOT_LEVEL=100 is a level-up past the beta's old cap under 'aoti'.
_sheet = lambda n: json.load(open(os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets', n), encoding='utf-8'))


def _level_set(rows, key):
    if os.environ.get('LOOTBOT_LEVEL_RULES', _sheet('levels.json').get('level_rules')) == 'aoti':      # LOOTBOT_LEVEL_RULES: a server built with the other set
        return sorted((r for r in rows if r[key] <= _sheet('levels.json').get('aoti_level_cap', 200)), key=lambda r: r[key])
    return sorted((dict(r, **r.get('beta', {})) for r in rows if r['in_beta']), key=lambda r: r[key])


EXP = [r['exp'] for r in _level_set([r for r in _sheet('levels.json')['rows'] if r['race'] == 0 and r['sex'] == 0], 'level')]
POINTS = [r['points'] for r in _level_set([r for r in _sheet('class_levels.json')['rows'] if r['job'] == 0], 'class_level')]
LEVEL = int(os.environ.get('LOOTBOT_LEVEL', '0'))
REACH = int(os.environ.get('LOOTBOT_LEVEL_TO', '0')) or LEVEL + 1
if LEVEL:
    START_EXP = EXP[REACH - 1] - 1 if LEVEL < len(EXP) else EXP[-1] + 5000
    START_POINTS = POINTS[-1] + 249 if len(POINTS) == 10 else POINTS[10] - 1       # beta: 249 past its top; AOTI: one short of class level 11
    _saved['Characters'][0].update({'Level': LEVEL, 'Exp': START_EXP, 'ClassPoints': [START_POINTS]})
    print('starts at level %d with %d XP (next level at %s), Hunter %d mission points, %d levels and %d class levels in use' % (
        LEVEL, START_EXP, EXP[REACH - 1] if LEVEL < len(EXP) else 'none', START_POINTS, len(EXP), len(POINTS)))
open(_path, 'w', encoding='utf-8').write(json.dumps(_saved).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))
g, bag = login(None)
until(g, '0236')
FULL_HP = struct.unpack('<I', SEEN['0201'][0x2C + 0x180 + 0x24:0x2C + 0x180 + 0x28])[0]      # the stat table's HP max (added 2026-12-22: 112 at level 1)
if not LEVEL and FULL_HP != 112:
    raise SystemExit('a level 1 Human Hunter should have 112 HP, not %d' % FULL_HP)
items = bag_items(bag)
g.sendall(packet(8, 0x15, 44))
ids = until(g, '0A06')
if len(ids) != 284 or struct.unpack('<%dI' % len(items), ids[0x2C:0x2C + 4 * len(items)]) != tuple(x[1] for x in items) or struct.unpack('<I', ids[0x10:0x14])[0] == 0:
    raise SystemExit('0A06 is wrong: ' + ids[:0x40].hex())
print('bag ids sent')
print('bag', items)
if items[0][2] != '01090000' or items[0][1] in (0, 0xFFFFFFFF):
    raise SystemExit('the first item is not a Saber with an id of its own')
mono = next(i for i, x in enumerate(items) if x[2] == '03010000')
if items[mono][3] != 5 or len({x[1] for x in items}) != len(items):
    raise SystemExit('Monomate count or ids are wrong')
if items[mono][4] < items[mono][3] or items[0][4] == 0:
    raise SystemExit('stack limit or PP missing: %s' % items)
_wr = _sheet('weapon_ranks.json')      # added 2026-12-22: the ranks of the set class_rules picks (the beta's 4 and 2, AOTI's 2 and 2)
_hu = next(r for r in _wr['rows'] if r['job'] == 0)['aoti_ranks' if _wr.get('class_rules') == 'aoti' else 'ranks']
if bag[0x22F8 + 8] & 0xF != _hu[8] or bag[0x22F8 + 19] & 0xF != _hu[19]:
    raise SystemExit('a Hunter should reach rank %d sabers and rank %d handguns' % (_hu[8], _hu[19]))
saber = 0x2C + 0x9B4 + 0x30
if struct.unpack('<H', bag[saber + 0xC:saber + 0xE])[0] == 0 or bag[saber + 0xE] == 0:
    raise SystemExit('the Saber has no class or race mask')

g.sendall(action(0, 1, items[0][1], 0, 0))
p = until(g, '0105')
if p[0x35] != 1 or p[0x36] != 1 or struct.unpack('<I', p[0x38:0x3C])[0] != items[0][1] or len(p) != 76:
    raise SystemExit('the equip reply is wrong: ' + p.hex())
if p[0x3C:0x4C] == bytes(16):
    raise SystemExit('no equip bytes')
print('equipped the Saber')

g.sendall(action(1, 1, items[1][1], 0, 0))
until(g, '0105')
q = packet(1, 9, 124)
q[0x34:0x64] = struct.pack('<6I', items[0][1], *[0xFFFFFFFF] * 5) + struct.pack('<6I', items[1][1], *[0xFFFFFFFF] * 5)
q[0x64:0x68] = bytes.fromhex('03010000')
g.sendall(q)
# the game in a city, after a palette save, takes a weapon off and puts nothing on (TTT 2026-11-10): the server holds the palette row again
g.sendall(action(0, 2, items[0][1], 0, 0))
until(g, '0105')
g.sendall(action(1, 2, items[1][1], 0, 0))
until(g, '0105')

q = packet(8, 0x11, 60)
q[0x2C] = 1
q[0x2E:0x38] = struct.pack('<HHHI', 3, 4, 6, 0)
g.sendall(q)
until(g, '0236')
start_counter = len(seen)
g.sendall(packet(8, 0x15, 44))          # the counter loads as the game says (0815); its game keeps the bag it holds (0.6.95: no second copy)
g.sendall(packet(0xC, 5, 48))
until(g, '0C06')
q = packet(0xC, 1, 48)
q[0x2C:0x30] = struct.pack('<I', QUEST)
g.sendall(q)
p = until(g, '0C02')
print('mission reply', p[0x2C])
first_reply = p[0x2C]
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', QUEST)
q[0x30:0x38] = b'\xff' * 8
g.sendall(q)
until(g, '0236')
start = len(seen)
g.sendall(packet(8, 0x14, 44))
until(g, '1202')
no_bag_since(start_counter, 'the counter and block 1')
print('block 1 from the counter: no second bag')

for sub, back in ((3, '1203'), (4, '1205')):
    q = packet(4, sub, 52)
    q[0x2C:0x34] = struct.pack('<II', 21, 1)
    g.sendall(q)
    p = until(g, back)
    if struct.unpack('<II', p[0x2C:0x34]) != (21, 1):
        raise SystemExit(back + ' did not echo')
print('switches echo')

first = len(seen)
status, left = hit(g, BOX)
print('box status', hex(status), 'left', left)
if not status & 0x20000:
    raise SystemExit('one hit should break a box')
p = until(g, '0A02')
print('box dropped', p[0x2E:0x5C].decode('utf-16-le').rstrip('\0'), 'code', p[0x74 + 4:0x74 + 8].hex(), 'at', struct.unpack('<fff', p[0x94:0xA0]))
if len(p) != 160:
    raise SystemExit('0A02 size')
box_item = p
p = until(g, '1213')
word, value = struct.unpack('<HxxI', p[0x2C:0x34])
print('box marked broken: word', hex(word), 'value', value)
if word != 2 or not value & 1:
    raise SystemExit('the broken box should be marked in word 2 (block 1: 2 spawns, then the first box), bit 0')

drops, kills = [], 0
kills_from = len(seen)      # added 2026-12-22: a first hit that kills (LOOTBOT_LEVEL) sends its drops before the next hit's reply
for i in range(12):
    status, left = hit(g, 0, ENEMIES[0])
    print('a Pannon on the player: status 0x%x, %d left' % (status, left))
    if left < FULL_HP:
        break
else:
    if not LEVEL:       # at a high level (LOOTBOT_LEVEL) a Pannon may only scratch 0
        raise SystemExit('the Pannon never hurt the player')
if not LEVEL and not FULL_HP - left in range(1, 8):
    raise SystemExit('a Pannon took %d HP' % (FULL_HP - left))
for e in ENEMIES[:-1]:
    status, left = hit(g, e)
    if not status & 1 and status != 0x10:
        raise SystemExit('a first hit should hurt or miss: 0x%x' % status)
    if status & 1 and (struct.unpack('<I', last_hit[0x30 + 4:0x30 + 8])[0] == 0 or struct.unpack('<I', last_hit[0x30 + 0x54:0x30 + 0x58])[0] & 0x1200 != 0x1200):
        raise SystemExit('no damage number: ' + last_hit[0x30:0x90].hex())
    while True:
        status, left = hit(g, e)
        if status & 0x20000:
            break
    kills += 1
    while True:
        g.settimeout(0.3)
        try:
            p = recv_packet(g)
        except socket.timeout:
            break
        finally:
            g.settimeout(5)
        seen.append(p)
        if cmd(p) == '0A02':
            drops.append(p)
drops = [p for p in seen[kills_from:] if cmd(p) == '0A02']
print('kills', kills, 'drops', [(d[0x2E:0x5C].decode('utf-16-le').rstrip('\0'), struct.unpack('<I', d[0x74 + 8:0x74 + 12])[0]) for d in drops])
# AOTI's drops (sheets/enemy_drops.json, 2026-12-23) give an item in about 4 kills of 10, a consumable in about 1 of 13: any item that stacks does (03, 07)
if not any(d[0x78] == 0x12 for d in drops) or not any(d[0x78] in (3, 7) for d in drops):
    raise SystemExit('expected a meseta drop and an item drop: chance can leave one out (about 1 run in 20), run it again')

pick = packet(1, 6, 92)
pick[0x35] = 6
money = next(d for d in drops if d[0x78] == 0x12)
pick[0x3C:0x5C] = money[0x74:0x94]
g.sendall(pick)
p = until(g, '0106')
print('money pick reply', p[0x35], p[0x36], len(p))
p = until(g, '0115')
print('meseta now', struct.unpack('<I', p[0x38 + 0x14:0x38 + 0x18])[0], len(p))
if struct.unpack('<I', p[0x38 + 0x14:0x38 + 0x18])[0] == 0:
    raise SystemExit('meseta did not land')

thing = next((d for d in drops if d[0x78] == 3), None) or next(d for d in drops if d[0x78] == 7)
pick[0x3C:0x5C] = thing[0x74:0x94]
g.sendall(pick)
p = until(g, '0106')
if len(p) != 164 or p[0x3C:0x40] != thing[0x74:0x78] or p[0x36] == 3:
    raise SystemExit('item pick reply wrong')
g.sendall(pick)     # the same item again: it's gone, so nothing comes back
print('picked up', thing[0x2E:0x5C].decode('utf-16-le').rstrip('\0'))

g.sendall(action(mono, 8, items[mono][1], 0x3C))
p = until(g, '0105')
if p[0x35] != 8:
    raise SystemExit('use reply')
print('used a Monomate')
status, healed_to = hit(g, 0, 0, 0xFFFFFFFF)      # the real game's report of an item names no weapon (0.6.87 logs)
print('healed: status 0x%x, %d HP' % (status, healed_to))
if (status != 0x80000 or healed_to != FULL_HP) if not LEVEL else (status not in (0, 0x80000) or healed_to < FULL_HP):      # LOOTBOT_LEVEL: maybe never hurt, and a level up fills HP
    raise SystemExit('the Monomate did not heal')

while True:
    status, left = hit(g, ENEMIES[-1])
    if status & 0x20000:
        break


def quiet(want, wait=0.5):
    g.settimeout(wait)
    try:
        while True:
            p = recv_packet(g)
            seen.append(p)
            if cmd(p) == want:
                return p
    except socket.timeout:
        return None
    finally:
        g.settimeout(5)


def block(zone, map_id, entry):
    # What the game sends once its door has faded: the same quest, so no quest file, but the whole zone.
    start = len(seen)
    q = packet(8, 7, 60)
    q[0x2C:0x30] = struct.pack('<I', QUEST)
    q[0x30:0x36] = struct.pack('<HHH', zone, map_id, entry)
    g.sendall(q)
    until(g, '0236')
    got = [cmd(p) for p in seen[start:]]
    if '020E' in got or '0200' not in got or '020F' not in got:
        raise SystemExit('a block change sent ' + ' '.join(got))
    p = next(p for p in seen[start:] if cmd(p) == '0205')
    if struct.unpack('<III', p[0x30:0x3C]) != (zone, map_id, entry):
        raise SystemExit('0205 is for the wrong place: ' + p[0x30:0x3C].hex())
    zone_file = next(p for p in seen[start:] if cmd(p) == '020F')
    # The block left behind writes its spawns out as finished before the game says the new one has loaded.
    q = packet(4, 2, 68)
    q[0x2C:0x30] = struct.pack('<I', 0)
    q[0x38:0x3C] = struct.pack('<I', 7)
    g.sendall(q)
    start = len(seen)
    g.sendall(packet(8, 0x14, 44))
    p = until(g, '1202')
    no_bag_since(start, 'a new block')
    if p[0x34:0x44] != bytes(16):
        raise SystemExit('the block left behind wrote over the new one: ' + p[0x34:0x44].hex())
    return zone_file


if quiet('0C09'):
    raise SystemExit('block 1 cleared the whole mission')
quest = next(p for p in reversed(seen) if cmd(p) == '020E')
if not all(n in quest for n in (b'unit_title_00.bin', b'unit_title_01.bin', b'unit_title_table.rel')) or 'Block 2'.encode('utf-16-le') not in quest:
    raise SystemExit('the quest file has no block titles')
first_zone = next(p for p in reversed(seen) if cmd(p) == '020F')
if b'enemy00_1200_r0.ynr' not in first_zone:
    raise SystemExit('block 1 lost its enemy file')
if bytes([1, 0, 0, 0]) + struct.pack('>f', 10.0) not in first_zone:
    raise SystemExit('entrance 1 has to be the first byte of its parameters, the game reads no more')
left_behind = sum(1 for p in seen if cmd(p) == '0A02')

zone_two = block(1, 1201, 0)
if b'enemy01_1201_r0.ynr' not in zone_two:
    raise SystemExit('block 2 has no enemy file')
if struct.pack('>H', 64) * 1 + bytes(2) + struct.pack('>H', 64) + b'\xff' * 14 not in zone_two:
    raise SystemExit('the key is not in block 2')
print('through the door to block 2:', len(zone_two), 'bytes of zone')

before = len(seen)
back = block(0, 1200, 1)
if b'enemy00_1200_r0.ynr' not in back or len(back) >= len(first_zone) + 200:
    raise SystemExit('block 1 came back wrong')
g_back = sum(1 for p in seen[before:] if cmd(p) == '0A02')
quiet('never')
print('back to block 1 by its end door, items still on its floor:', sum(1 for p in seen[before:] if cmd(p) == '0A02'))
for e in ENEMIES:
    status, left = hit(g, e)
    if not status & 0x20000:
        raise SystemExit('an enemy of a finished fight came back: 0x%x' % status)

block(1, 1201, 0)
BLOCK2 = [0x401 + a + b for a, n in ((0, 5), (10, 5), (20, 4), (30, 5)) for b in range(n)]
for e in BLOCK2:
    while True:
        status, left = hit(g, e)
        if status & 0x20000:
            break
if quiet('0C09'):
    raise SystemExit('block 2 cleared the whole mission')
print('block 2: %d down' % len(BLOCK2))


def flag_set(flag):
    return any(cmd(p) == '1205' and struct.unpack('<II', p[0x2C:0x34]) == (flag, 0) for p in seen)


if not flag_set(64):
    raise SystemExit('the key did not come out when its fight ended')
if not flag_set(201):
    raise SystemExit('the key has no icon')


def walk(x, z):
    q = packet(5, 3, 0x70)
    q[0x2C:0x30] = struct.pack('<I', GID)
    q[0x44:0x50] = struct.pack('<fff', x, 0, z)
    g.sendall(q)
    quiet('never', 0.2)


walk(-160, -600)
if flag_set(243):
    raise SystemExit('the door opened with the key still lying there')
# beside key-b2-red (-200, 560): outside its reach 15, so walking doesn't take it, inside the 45 the game's report may take it from (0.6.311);
# the report from the door was refused as 811 away. Added 2026-12-22.
walk(-200, 590)
if flag_set(214):
    raise SystemExit('walking beside the key took it')
q = packet(0xF, 0xA, 112)
q[0x68:0x6A] = struct.pack('<H', 31)
q[0x6A] = 20
g.sendall(q)
quiet('never')
if not flag_set(214):
    raise SystemExit('taking the key did not turn its icon green')
if flag_set(243):
    raise SystemExit('the door opened from across the map')
walk(-160, -600)
if not flag_set(243):
    raise SystemExit('the door did not open for the key')
print('key out, taken and used')

block(2, 1131, 0)
back = block(1, 1201, 1)
block(2, 1131, 0)
for slot in (0x428, 0x42C):          # block 3 west-room-east and ring-room: 0x400 + 40 spawn slots + their place
    status, left = hit(g, slot)
    if not status & 0x20000:
        raise SystemExit('block 3 box %d did not break' % slot)
print('block 3 boxes break')
BLOCK3 = [0x401 + a + b for a, n in ((0, 5), (10, 5), (20, 5), (30, 5)) for b in range(n)]
for e in BLOCK3[:-1]:
    while True:
        status, left = hit(g, e)
        if status & 0x20000:
            break
if quiet('0C09'):
    raise SystemExit('cleared before the last enemy of block 3')
if flag_set(245):
    raise SystemExit('the door to the terminal opened before the clear')
print('block 3: %d down' % (len(BLOCK3) - 1))
while True:
    status, left = hit(g, BLOCK3[-1])
    if status & 0x20000:
        break
p = until(g, '0C09')
print('mission cleared, phase', p[0x2C], 'time', struct.unpack('<I', p[0x30:0x34])[0])
if p[0x2C] != 1:
    raise SystemExit('0C09 phase')
r = p[0x34:]
if LEVEL:      # the class part (added 2026-12-22): +0x5F8 before / +0x60E after {u8 class level, u16 points, u16 next, ...}
    cl_before, cl_after = r[0x5F8], r[0x60E]
    pts_after, nxt_after = struct.unpack('<HH', r[0x60E + 2:0x60E + 6])
    print('class level', cl_before, '->', cl_after, 'points', pts_after, 'next', nxt_after)
    want = (10, 11) if len(POINTS) > 10 else (10, 10)
    if (cl_before, cl_after) != want or pts_after <= START_POINTS:
        raise SystemExit('the class level should go %d -> %d with the points added' % want)
lines = r[2]
party, individual = struct.unpack('<II', r[4:12])
print('score: rank byte', r[0], 'time', r[1], '%%, %d lines' % lines, [struct.unpack('<III', r[0x10 + i * 16:0x1C + i * 16]) for i in range(lines)], 'party', party, 'individual', individual)
if lines != 2 or party != sum(struct.unpack('<I', r[0x18 + i * 16:0x1C + i * 16])[0] for i in range(lines)):
    raise SystemExit('the result window has no score lines')
if b'text_result.bin' not in quest or 'Number of defeated creatures'.encode('utf-16-le') not in quest:
    raise SystemExit('the quest file has no result labels')
got = 0
while got < 3:
    p = until(g, '0106')
    if p[0x35] == 0xB:
        got += 1
        print('reward', p[0x40:0x44].hex(), 'id', hex(struct.unpack('<I', p[0x3C:0x40])[0]))
p = until(g, '0304')
text = p[0x44:].decode('utf-16-le', 'ignore').split('\0')[0]
print('chat:', text)
while 'Mission clear' not in text:
    p = until(g, '0304')
    text = p[0x44:].decode('utf-16-le', 'ignore').split('\0')[0]
    print('chat:', text)
quiet('never')
if not flag_set(245):
    raise SystemExit('the clear did not open the door to the terminal')


def attack(kind, step):
    q = packet(1, 2, 92)
    q[0x34] = kind
    q[0x38:0x3C] = struct.pack('<I', step)
    g.sendall(q)


def stance(flags):
    q = packet(1, 4, 56)
    q[0x34:0x38] = struct.pack('<I', flags)
    g.sendall(q)


def pp_after(weapon):
    p = until(g, '0105')
    while p[0x35] != 0xA or struct.unpack('<I', p[0x38:0x3C])[0] != weapon:
        p = until(g, '0105')
    return struct.unpack('<I', p[0x38:0x3C])[0], struct.unpack('<I', p[0x3C:0x40])[0], p[0x37]


# link the art learned at the start (place 0 of the art list, Rising Strike) to the Saber as the game does, 0105 action 3: a weapon never takes an art
# by itself since 2026-12-04, so the art swing spent nothing and no PP message came. Added 2026-12-22.
# The server no longer puts the palette row back on after the take-offs above (palette_watch server-holds off, 2026-11-27: what is in
# hand is the player's choice), so the Saber and Handgun are put on again first, as a player would. Added 2026-12-22.
for _slot in (0, 1):
    g.sendall(action(_slot, 1, items[_slot][1], 0, 0))
    until(g, '0105')
g.sendall(action(0, 3, items[0][1], 0, 0))
attack(2, 0x11)                     # a plain swing is free, so the first PP message is the art's
attack(3, 0x21)
art = pp_after(items[0][1])
print('art', art)
if art != (items[0][1], 79, 8):
    raise SystemExit('the art should take 6 PP from the Saber')
stance(2)
for moving in (1, 8, 9, 1, 8):     # running with the gun out is free (0.6.107 took a shot's PP for each)
    attack(moving, 0)
attack(3, 0x21)
shot = pp_after(items[1][1])
print('shot', shot)
if shot != (items[1][1], 92, 8):
    raise SystemExit('a shot should take 3 PP from the Handgun')
stance(0)
back = pp_after(items[1][1])        # one tick: the Handgun 95 x 5 / 90 = 5, so full again
print('recovered', back)
if back[1] != 95:
    raise SystemExit('the Handgun should recover 5 PP a tick')
# the red door leaves the mission's quest for the Transfer Terminal, a city lobby (zone 9): the mission ends there (a lobby inside the mission froze party games)
start = len(seen)
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', 1100000)
q[0x30:0x36] = struct.pack('<HHH', 9, 9001, 0)
g.sendall(q)
until(g, '0236')
got = [cmd(p) for p in seen[start:]]
p = next(p for p in seen[start:] if cmd(p) == '0205')
if '020E' not in got or struct.unpack('<III', p[0x30:0x3C]) != (9, 9001, 0):
    raise SystemExit('the red door did not load the Transfer Terminal as a lobby: ' + ' '.join(got))
print('through the red door: mission over, in the Transfer Terminal')
start = len(seen)
walk(0, -560)                       # the north corridor's walk-in exit: a cube-style trip (021B, the game answers 021C)
if '021B' not in [cmd(p) for p in seen[start:]]:      # walk() reads what comes back for a moment, so the trip may be in already
    until(g, '021B')
g.sendall(packet(2, 0x1C, 44))
until(g, '0236')
got = [cmd(p) for p in seen[start:]]
p = next(p for p in seen[start:] if cmd(p) == '0205')
if struct.unpack('<III', p[0x30:0x3C])[:2] != (0, 1):
    raise SystemExit('the terminal exit went somewhere else: ' + p[0x30:0x3C].hex())
quest = next(p for p in reversed(seen) if cmd(p) == '020E')
print('out of the terminal and back to the Colony')

# the mission again: the counter tells the game about its party again, and takes the mission a second time
start = len(seen)
q = packet(8, 0x11, 60)
q[0x2C] = 1
q[0x2E:0x38] = struct.pack('<HHHI', 3, 4, 6, 0)
g.sendall(q)
until(g, '0236')
if '1005' not in [cmd(p) for p in seen[start:]]:
    raise SystemExit('back at the counter the party was not sent again')
g.sendall(packet(0xC, 5, 48))
until(g, '0C06')
q = packet(0xC, 1, 48)
q[0x2C:0x30] = struct.pack('<I', QUEST)
g.sendall(q)
p = until(g, '0C02')
if p[0x2C] != first_reply:
    raise SystemExit('the second start answered %d, the first %d' % (p[0x2C], first_reply))
print('back at the counter, the mission starts again')

# block 1's starting door (block_doors block-1-start): back to 4F at the counter door, the mission cancelled
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', QUEST)
q[0x30:0x38] = bytes([0xFF] * 8)
g.sendall(q)
until(g, '0236')
g.sendall(packet(8, 0x14, 44))
until(g, '1202')
start = len(seen)
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', 1100000)
q[0x30:0x36] = struct.pack('<HHH', 3, 4, 0)
g.sendall(q)
until(g, '0236')
got = seen[start:]
if not any(cmd(p) == '1006' and p[0x2C] == 11 for p in got):
    raise SystemExit('the starting door did not cancel the mission: ' + ' '.join(cmd(p) for p in got))
p = next(p for p in got if cmd(p) == '0205')
# counter 0 lists at Extra Mode's Linear Line counter on 4F (counters.json moved_to; zone 3, map 4): the cancel goes back to the counter door the
# mission was taken by (CancelMission). Added 2026-12-22.
if struct.unpack('<II', p[0x30:0x38]) != (3, 4):
    raise SystemExit('the starting door went somewhere else: ' + p[0x30:0x3C].hex())
print('out through the starting door: mission cancelled, back at the counter door on 4F')
g.sendall(packet(3, 4, 80))
g.close()
time.sleep(0.5)

g, bag = login(None)
items = bag_items(bag)
print('next login', items)
until(g, '0236')
limit = struct.unpack('<H', SEEN['0222'][0x60:0x62])[0]
block = SEEN['0201'][0x2C:]
nxt, here = struct.unpack('<II', block[0x164:0x16C])
print('level limit', limit, 'this level from', here, 'next at', nxt)
if not LEVEL and (limit != len(EXP) or (here, nxt) not in ((50, 200), (200, 450), (450, 800))):      # the limit is the set's top (added 2026-12-22)
    raise SystemExit('the XP bar numbers are wrong')
if LEVEL:      # added 2026-12-22: past the old top under AOTI's set; kept at the top, XP and points uncut, under the beta's
    shown = struct.unpack('<H', block[0x50 + 0xA4:0x50 + 0xA6])[0]      # the character block at +0x50 (Lobby CharOff), its level at +0xA4
    saved = json.loads(open(_path, encoding='utf-8-sig').read())['Characters'][0]
    print('level shown', shown, 'saved', saved['Level'], 'XP', saved['Exp'], 'points', saved['ClassPoints'], 'stat table level', block[0x180 + 0xC], 'whole', struct.unpack('>H', block[0x180 + 0xE:0x180 + 0x10])[0],
          'HP', struct.unpack('<I', block[0x180 + 0x24:0x180 + 0x28])[0])
    if '1005' in SEEN:      # the party list's own row (added 2026-12-26): its level is 16 bits at +0x50
        listed = struct.unpack('<H', SEEN['1005'][0x3C + 0x50:0x3C + 0x52])[0]
        print('party list level', listed)
        if listed != shown:
            raise SystemExit('the party list says level %d' % listed)
    else:
        print('no party list came')
    if limit != len(EXP):
        raise SystemExit('the level limit should be %d' % len(EXP))
    if LEVEL < len(EXP):
        # the table's byte stays at most 200, the whole level is beside it (tools/level_patch.py, 2026-12-26)
        if (shown, saved['Level'], struct.unpack('>H', block[0x180 + 0xE:0x180 + 0x10])[0]) != (REACH,) * 3 or block[0x180 + 0xC] != min(REACH, 200) or (here, nxt) != (EXP[REACH - 1], EXP[min(REACH, len(EXP) - 1)]):
            raise SystemExit('the level-up from %d to %d is wrong' % (LEVEL, REACH))
    elif (shown, saved['Level']) != (min(LEVEL, len(EXP)), LEVEL) or saved['Exp'] < START_EXP or (here, nxt) != (EXP[-1], EXP[-1]) or saved['ClassPoints'][0] <= START_POINTS:
        raise SystemExit('at the top: the level, XP or points were not kept')
if items[0][0] != 1 or items[1][0] != 1:
    raise SystemExit('the Saber and the Handgun did not both stay equipped (palette row 1 back in hand)')
if not 79 <= items[0][4] < 85 or items[1][4] != 95:
    raise SystemExit('spent PP did not stay spent: %s' % items[:2])
if bag[0x2C + 1] != 1 or bag[0x2C + 0x28:0x2C + 0x2C] != bytes.fromhex('04090600') or bag[ITEMS_AT + 0x1C:ITEMS_AT + 0x1F] != bytes.fromhex('090600'):
    raise SystemExit('the Saber lost its art')
if bag[ITEMS_AT + 1] != 1 or bag[ITEMS_AT + 0x24 + 1] != 1 or bag[0x2C + 0xC:0x2C + 0x10] != bytes.fromhex('03010000'):
    raise SystemExit('the palette did not come back: ' + bag[0x2C:0x2C + 0x24].hex())
g.close()
print('all good')
