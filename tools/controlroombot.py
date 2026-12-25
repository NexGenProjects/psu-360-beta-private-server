"""A fake player on Clad 6's pad and in its control room (added 2026-12-24): goes to Clad 6 by the doors' list, checks the pads, the console's counter door and
the two chairs in the zone file the game gets, presses the pad (0F0A type 14 -> 0503), opens the counter at the console (0811), reads its list, leaves it
(back in the room), opens it again, plays a mission through all its blocks and its last door, and checks it ends in the control room; then takes the
room's own pad back to the lobby, and the lobby's My Room door into the player's room and back. usage: python -I tools/controlroombot.py <account json holding a character> [host] [mission group, 'Plains Overlord' by
default; its blocks are read from the sheets, or from <dev folder>/Missions.json with PSU_DEV]; PSU_LOGIN_PORT, PSU_GAME_PORT as roombot.py"""
import base64, json, math, os, socket, struct, sys

HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
GROUP = sys.argv[3] if len(sys.argv) > 3 else 'Plains Overlord'
SHEETS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets')
rows = lambda n: json.load(open(os.path.join(SHEETS, n + '.json'), encoding='utf-8'))['rows']
PLACE = next(z for z in rows('zones') if z['id'] == 'clad-6')
DOOR = next(d for d in rows('doors') if d['id'] == 'door-control-room')
COUNTER = next(c for c in rows('counters') if c['counter'] == DOOR['counter'])
PADS = [p for p in rows('teleporters') if p['place'] == 'clad-6']
bad = []


def check(what, ok, more=''):
    print('ok  ' if ok else 'BAD ', what, more if not ok else '')
    if not ok:
        bad.append(what)


def recv_exact(s, n):
    b = b''
    while len(b) < n:
        c = s.recv(n - len(b))
        if not c:
            raise SystemExit('connection closed')
        b += c
    return b


def recv_packet(s):
    built = None
    while True:
        head = recv_exact(s, 8)
        p = head + recv_exact(s, struct.unpack('<I', head[:4])[0] - 8)
        if p[4] != 0x0B:
            return p
        total, at = struct.unpack('<II', p[8:16])      # a long packet in parts (0B03)
        if at == 0:
            built, have = bytearray(total), 0
        built[at:at + len(p) - 16] = p[16:]
        have += len(p) - 16
        if have >= total:
            return bytes(built)


cmd = lambda p: '%02X%02X' % (p[4], p[5])


def packet(cat, sub, size, chan=2):
    p = bytearray(size)
    p[0:4] = struct.pack('<I', size)
    p[4], p[5], p[6] = cat, sub, chan
    return p


def until(s, want):
    """Everything that came, by its command, up to and with want."""
    got = {}
    while True:
        p = recv_packet(s)
        got[cmd(p)] = p
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return got


account = json.load(open(sys.argv[1], encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'CONTROLBOT'.encode('utf-16-le').ljust(0x40, b'\0')
s = socket.create_connection((HOST, int(os.environ.get('PSU_LOGIN_PORT', 12020))), 5)
recv_packet(s)
q = packet(2, 0x19, 100)
q[0x2C:0x2C + 17] = ('X' + 'feedfacecafe0360').encode()
s.sendall(q)
gid, key = struct.unpack('<II', recv_packet(s)[0x2C:0x34])
s.close()
g = socket.create_connection((HOST, int(os.environ.get('PSU_GAME_PORT', 12061))), 5)
g.settimeout(15)
recv_packet(g)
q = packet(2, 0x0D, 60)
q[0x2C:0x34] = struct.pack('<II', gid, key)
g.sendall(q)
recv_packet(g)
q = packet(0x0D, 2, 324)
q[0x30:0x144] = block
g.sendall(q)
g.sendall(packet(2, 0x0B, 52))
until(g, '021B')


def enter():
    g.sendall(packet(2, 0x1C, 44))
    return until(g, '0236')


def step(x, y, z):
    m = packet(5, 3, 100)
    m[0x2C:0x30] = struct.pack('<I', gid)
    m[0x44:0x50] = struct.pack('<3f', x, y, z)
    g.sendall(m)


def where(p):
    """The place a load names: 0205's quest file came before it; zone and map at +0x30."""
    return struct.unpack('<II', p['0205'][0x30:0x38])


def spot(p):
    """Where the player's own details (0201) put them: the block's place at the packet's own position fields is not needed, the exact floats are looked for."""
    return p['0201']


enter()
g.sendall(packet(2, 0x1D, 48))
p = until(g, '021E')['021E']
n = struct.unpack('<I', p[0x2C:0x30])[0]
names = {p[0x38 + i * 0x34:0x58 + i * 0x34].decode('utf-16-le').split('\0')[0]: struct.unpack('<I', p[0x30 + i * 0x34:0x34 + i * 0x34])[0] for i in range(n)}
q = packet(2, 0x1F, 52)
q[0x2C:0x34] = struct.pack('<II', names['Clad 6'], 0)
g.sendall(q)
until(g, '021B')
lobby = enter()
check('in Clad 6', where(lobby) == (PLACE['zone'], PLACE['map']), where(lobby))
zone = lobby['020F']
at = lambda pos, rot=(0, 0, 0): struct.pack('>3f', *pos)
for r in PADS:
    body = bytes([r['model'], 1, 0, 0]) + struct.pack('>f', r['radius']) + bytes(4) + struct.pack('>3f', *[a - b for a, b in zip(r['to'], r['pos'])])
    check('the pad ' + r['id'] + ' is in the zone file, model %d' % r['model'], at(r['pos']) in zone and body[:12] in zone)
body = struct.pack('>HBBHBBBHB', DOOR['counter'], 1, 1, 0, 0, 1, DOOR['entry'], 0, 0) + struct.pack('>4f', *DOOR['box'])
check("the console's counter door is there, by button, a ball of %g" % DOOR['box'][0], at(DOOR['pos']) in zone and body in zone)
for r in rows('lobby_objects'):
    if r['place'] == 'clad-6':
        check('the chair ' + r['id'] + ' is there', at(r['pos']) in zone and bytes.fromhex(r['params']) in zone)


def press_pad(r):
    step(*r['pos'])
    e = packet(0xF, 0xA, 112)
    e[0x68:0x6A] = struct.pack('<H', 14)
    g.sendall(e)
    p = until(g, '0503')['0503']
    ok = all(abs(a - b) < .06 for a, b in zip(struct.unpack('<3f', p[0x44:0x50]), r['to'])) and struct.unpack('<III', p[0x50:0x5C]) == (PLACE['quest'], PLACE['zone'], PLACE['map'])
    check('the pad %s moves the player to %s, dir %g, in the same map' % (r['id'], r['to'], r['to_dir']), ok and abs(struct.unpack('<H', p[0x36:0x38])[0] / 182.0416 - r['to_dir']) < .1, p.hex())
    d = until(g, '1211')['1211']
    check('and the pad is let go (1211)', struct.unpack('<I', d[0x2C:0x30])[0] == 0xFFFFFFFF, d.hex())


def ask_list(menu=0):
    q = packet(0xC, 5, 48)
    q[0x2C:0x30] = struct.pack('<I', menu << 16 | DOOR['counter'])      # as the game asks: 0 as the counter opens, a menu's number when it is picked
    g.sendall(q)
    p = until(g, '0C06')['0C06']
    n, size = struct.unpack('<H', p[0x2E:0x30])[0], struct.unpack('<I', p[0x30:0x34])[0]
    g.sendall(packet(0xC, 0xF, 44))
    again = until(g, '0C10')['0C10']
    check('the options asked for again are of one size with the list', struct.unpack('<H', again[0x2E:0x30])[0] == n, n)
    return p[0x34:0x34 + n], p[0x34 + ((n + 3) & ~3):0x34 + ((n + 3) & ~3) + size]


def open_counter():
    q = packet(8, 0x11, 60)
    q[0x2C] = 1
    q[0x2E:0x38] = struct.pack('<HHHI', PLACE['zone'], PLACE['map'], DOOR['entry'], DOOR['counter'])
    g.sendall(q)
    until(g, '0236')
    g.sendall(packet(0x17, 0x10, 48))
    until(g, '1711')
    return ask_list()


def keep(menu, options, pack):
    if os.environ.get('PSU_CR_OUT'):
        open(os.path.join(os.environ['PSU_CR_OUT'], 'pack-%d.nbl' % menu), 'wb').write(pack)
        open(os.path.join(os.environ['PSU_CR_OUT'], 'options-%d.bin' % menu), 'wb').write(options)


def whole_list():
    """[(mission, its quests)]: what the counter opens with, then every menu that says it has more, as the game asks for it."""
    options, pack = open_counter()
    out = groups_of(pack)
    keep(0, options, pack)
    check('an option for every line', len(options) == len(menus) + len(out) + sum(len(b) for _, b in out), len(options))
    for h in [h for h in menus if more[h]]:
        options, pack = ask_list(h)
        got = groups_of(pack)
        keep(h, options, pack)
        check('menu %s brings its %d missions and no other' % (menus[h][0], more[h] or len(got)), len(got) >= 1 and all(stands[a] == h for a, _ in got) and not set(dict(got)) & set(dict(out)), [a for a, _ in got])
        check('an option for every line', len(options) == len(menus) + len(got) + sum(len(b) for _, b in got), len(options))
        print('    list of menu %d: %d missions, %d ranks, %d bytes' % (h, len(got), sum(len(b) for _, b in got), len(pack)))
        out += got
    return out


def groups_of(pack):
    """The names of the table's groups, in order (table.rel and text.bin of the pack; as counterbot.py reads them)."""
    head, count, body = struct.unpack('>III', pack[8:20])
    body_at = (head + 0x7FF) & ~0x7FF
    f = {}
    for i in range(count):
        e = 0x30 + i * 0x60
        a, z = struct.unpack('>II', pack[e + 0x30:e + 0x38])
        f[pack[e + 0x10:e + 0x30].split(b'\0')[0].decode()] = pack[body_at + a:body_at + a + z]
    d, t = f['table.rel'], f['text.bin']
    root = struct.unpack('>I', d[8:12])[0]
    gp, qp, ng, nq = struct.unpack('>IIHH', d[root + 8:root + 20])
    lst = struct.unpack('<I', t[12 - 4:12])[0]
    out = []
    for i in range(ng):
        first, many, name = struct.unpack('>HHH', d[gp + i * 0x20:gp + i * 0x20 + 6])
        o = struct.unpack('<I', t[lst + 4 * name:lst + 4 * name + 4])[0]
        word = t[o:].decode('utf-16-le', 'ignore').split('\0')[0]
        art, within, here = struct.unpack('>HHH', d[gp + i * 0x20 + 0x1A:gp + i * 0x20 + 0x20])
        if here:
            more[here] = struct.unpack('>H', d[gp + i * 0x20 + 0x18:gp + i * 0x20 + 0x1A])[0]
            menus[here] = (word, within, art - 1)      # a menu (counter_menu.json): its name, the one it stands in, its picture
        else:
            stands[word] = within
            out.append((word, struct.unpack('>%dI' % many, d[qp + 4 * first:qp + 4 * (first + many)])))
    return out


menus, stands, more = {}, {}, {}


def path(menu):
    return path(menus[menu][1]) + [menus[menu][0]] if menu else []


back = struct.pack('<3f', *DOOR['back'])
press_pad(next(r for r in PADS if r['id'] == 'clad-6-pad-control-room'))
step(DOOR['pos'][0] - 10, 0.1, DOOR['pos'][2] - 15)
listed = whole_list()
listed.sort(key=lambda x: COUNTER['missions'].index(x[0]))
print('    the counter lists', len(listed), 'missions,', sum(len(b) for _, b in listed), 'ranks')
want = [m for m in COUNTER['missions'] if m in dict(listed)]
check('it lists only missions of its own row, in the row\'s order', [a for a, _ in listed] == want and want, [a for a, _ in listed])
tree = {r['id']: r for r in rows('counter_menu') if r['counter'] == DOOR['counter']}
way = lambda r: way(tree[r['in']]) + [r['name']] if r['in'] else [r['name']]
for h in menus:
    print('    menu', ' > '.join(path(h)), '| picture', menus[h][2], '|', [m for m in stands if stands[m] == h])
for r in tree.values():
    held = [m for m in r['missions'] if m in dict(listed)]
    check('the menu %s holds its missions' % ' > '.join(way(r)), not held and way(r) not in [path(h) for h in menus] or all(path(stands[m]) == way(r) for m in held) and way(r) in [path(h) for h in menus])
check('every mission stands in a menu', all(stands.values()), [m for m in stands if not stands[m]])
g.sendall(packet(8, 0x12, 44))
r = until(g, '0236')
check('B leaves the counter: back in Clad 6, in the control room', where(r) == (PLACE['zone'], PLACE['map']) and any(back in x for x in r.values()), [k for k in r])

dev = os.environ.get('PSU_DEV')
guide = next((m for m in json.load(open(os.path.join(dev, 'Missions.json'), encoding='utf-8'))['missions'] if m['name'] == GROUP), None) if dev else None
if guide:
    quests, blocks = [r['quest'] for r in guide['ranks']], [(b['zone'], b['mapId'], b['quest']) for b in guide['blocks']]
    end = next(d for d in guide['doors'] if d.get('ends') == 'finish')
    home = next(z for z in rows('zones') if z['id'] == end['to'])
    entry = end['entry']
else:
    quests = [m['quest'] for m in rows('missions') if m['group'] == GROUP]
    zones = rows('zones')
    played = next(q for q in quests if any(z['quest'] == q for z in zones))
    blocks = [(z['zone'], z['map'], z['quest']) for z in zones if z['quest'] == played]
    last = [z for z in zones if z['quest'] == played][-1]
    end = next(d for d in rows('block_doors') if d['place'] == last['id'] and d['ends'] == 'finish')
    home, entry = next(z for z in zones if z['id'] == end['to']), end['entry']
step(DOOR['pos'][0] - 10, 0.1, DOOR['pos'][2] - 15)
quest = next((x for x in sorted(dict(whole_list())[GROUP], reverse=True) if x in quests), None)      # the C rank stands last
q = packet(0xC, 1, 48)
low = sorted(quests)[0]
first = True
for quest in sorted(quests):
    q[0x2C:0x30] = struct.pack('<I', quest)
    g.sendall(q)
    p = until(g, '0C02')['0C02']
    if p[0x2C] == 0:
        break
check('the mission %s starts (quest %d)' % (GROUP, quest), p[0x2C] == 0)


def go(quest, zone, map_id, entry):
    q = packet(8, 7, 60)
    q[0x2C:0x36] = struct.pack('<IHHH', quest, zone, map_id, entry)
    g.sendall(q)
    return until(g, '0236')


for i, (z, m, _) in enumerate(blocks):
    r = go(quest, *((0xFFFF, 0xFFFF, 0xFFFF) if i == 0 else (z, m, 0)))
    check('block %d of %d: map %d' % (i + 1, len(blocks), m), where(r) == (z, m), where(r))
    g.sendall(packet(8, 0x14, 44))
    until(g, '1202')
r = go(home['quest'], home['zone'], home['map'], entry)
check('its last door names %s, the player comes back into the control room' % home['name'], where(r) == (PLACE['zone'], PLACE['map']) and any(back in x for x in r.values()), where(r))
press_pad(next(r for r in PADS if r['id'] == 'clad-6-pad-lobby'))
press_pad(next(r for r in PADS if r['id'] == 'clad-6-pad-control-room'))
# the lobby's green My Room door (block_doors.json clad-6-my-room, added 2026-12-25): a warp of the game's own, by button; the game sends 0807 with its place
ROOMDOOR = next(d for d in rows('block_doors') if d['id'] == 'clad-6-my-room')
ROOM = next(z for z in rows('zones') if z['id'] == ROOMDOOR['to'])
press_pad(next(r for r in PADS if r['id'] == 'clad-6-pad-lobby'))
body = struct.pack('>HBBHBBBHB', ROOMDOOR['number'], 0, 1, 0, 0, 0, 0, 0, 0) + struct.pack('>4f', *ROOMDOOR['box'])
check('the My Room door is in the zone file, by button, a ball of %g' % ROOMDOOR['box'][0], at(ROOMDOOR['pos']) in zone and body in zone)
quest_file = lobby['020E']
row = [i for i in range(0, len(quest_file) - 24) if quest_file[i + 12:i + 20] == struct.pack('>IHH', ROOM['quest'], ROOM['zone'], ROOM['map'])]
check('and its warp row in the quest file leads to the room', len(row) == 1 and struct.unpack('>HH', quest_file[row[0] + 4:row[0] + 8]) == (PLACE['zone'], PLACE['map']), row)
step(186, 0, -61)
r = go(ROOM['quest'], ROOM['zone'], ROOM['map'], ROOMDOOR['entry'])
check('through it the player is in their own room', where(r) == (ROOM['zone'], ROOM['map']) and '1327' in r, (where(r), sorted(r)))
g.sendall(packet(2, 0x1D, 48))
p = until(g, '021E')['021E']
n = struct.unpack('<I', p[0x2C:0x30])[0]
names = {p[0x38 + i * 0x34:0x58 + i * 0x34].decode('utf-16-le').split('\0')[0]: struct.unpack('<I', p[0x30 + i * 0x34:0x34 + i * 0x34])[0] for i in range(n)}
q = packet(2, 0x1F, 52)
q[0x2C:0x34] = struct.pack('<II', names['Clad 6'], 0)
g.sendall(q)
until(g, '021B')
r = enter()
check("and the room's cube leads back to Clad 6", where(r) == (PLACE['zone'], PLACE['map']), where(r))
press_pad(next(r for r in PADS if r['id'] == 'clad-6-pad-control-room'))
print('PASS' if not bad else 'FAIL', bad)
sys.exit(bool(bad))
