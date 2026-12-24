"""A fake player checking where people appear: a second login lands at the room's own entrance however close to the door the last one stopped,
and a mission starts at the first map's entrance, on the floor of Linear Line.
usage: python -I tools/startbot.py <account json holding a character> [host]"""
import base64, json, socket, struct, sys

SRC = sys.argv[1]
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
XUID = 'feedfacecafe0006'
ROOM_MAP, FIRST_MAP = 100, 1200
USE_POS = 0x2C + 0x12       # the 0201 tail starts at +0x2C
QUEST = 1000000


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
    """Puts 0B03 fragments back together as the game does."""
    built, have = None, 0
    while True:
        p = recv_frame(s)
        if p[4] != 0x0B:
            return p
        total, at = struct.unpack('<II', p[8:16])
        if at == 0:
            built, have = bytearray(total), 0
        built[at:at + len(p) - 16] = p[16:]
        have += len(p) - 16
        if have >= total:
            return bytes(built)


def cmd(p):
    return '%02X%02X' % (p[4], p[5])


def packet(cat, sub, size, chan=2):
    p = bytearray(size)
    p[0:4] = struct.pack('<I', size)
    p[4], p[5], p[6] = cat, sub, chan
    return p


def zone(s):
    got = {}
    while True:
        p = recv_packet(s)
        got[cmd(p)] = p
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == '0236':
            return got


def until(s, want):
    while True:
        p = recv_packet(s)
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return p


def where(z):
    map_id = struct.unpack('<I', z['0205'][0x34:0x38])[0]
    return map_id, z['0201'][USE_POS]


def login(block):
    s = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_LOGIN_PORT', 12020))), 5)
    recv_packet(s)
    q = packet(2, 0x19, 100)
    q[0x2C:0x2C + 17] = ('X' + XUID).encode()
    s.sendall(q)
    p = recv_packet(s)
    gid, key = struct.unpack('<II', p[0x2C:0x34])
    global GID
    GID = gid           # the step below names this player by it, added 2026-12-22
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
    print('bag', len(bag), 'bytes,', bag[0x2C], 'items, first code', hex(struct.unpack('<I', bag[0x2C + 0x14C:0x2C + 0x150])[0]))
    g.sendall(packet(2, 0x1C, 44))
    return g


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'STARTBOT'.encode('utf-16-le').ljust(0x40, b'\0')

g = login(block)
z = zone(g)
print('first boot', where(z))
walk = packet(5, 0x14, 0x60)
walk[0x2C:0x30] = struct.pack('<I', GID)           # a step names its mover at +0x2C; any other id is the partner's step (0.6.234), added 2026-12-22
walk[0x38:0x44] = struct.pack('<fff', -131, 0, 18)      # the doorway
g.sendall(walk)
g.sendall(packet(3, 4, 80))
until(g, '0304')
g.close()

g = login(None)
z = zone(g)
print('next boot', where(z))
if where(z) != (ROOM_MAP, 0):
    raise SystemExit('the second boot did not land at the room entrance')

q = packet(8, 0x11, 60)
q[0x2C] = 1
q[0x2E:0x38] = struct.pack('<HHHI', 3, 4, 6, 0)
g.sendall(q)
until(g, '0236')
q = packet(0xC, 5, 48)
g.sendall(q)
until(g, '0C06')
q = packet(0xC, 1, 48)
q[0x2C:0x30] = struct.pack('<I', QUEST)
g.sendall(q)
p = until(g, '0C02')
print('mission reply', p[0x2C])
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', QUEST)
q[0x30:0x38] = b'\xff' * 8
g.sendall(q)
z = zone(g)
print('mission', where(z))
if where(z) != (FIRST_MAP, 0):
    raise SystemExit('the mission did not start at the first map entrance')
if b'enemy00_1200_r0.ynr' not in z['020F']:
    raise SystemExit('the mission zone has no enemy file')
print('zone archive', len(z['020F']), 'bytes, enemy file in it')
g.sendall(packet(8, 0x14, 44))
p = until(g, '1202')
print('world state', len(p), 'bytes')
q = packet(4, 2, 68)
q[0x2C:0x30] = struct.pack('<I', 17)
q[0x30:0x40] = bytes(range(16))
g.sendall(q)
p = until(g, '1201')
if p[0x2C] != 17 or p[0x30:0x40] != bytes(range(16)):
    raise SystemExit('1201 did not echo the slot')
q = packet(0xE, 0, 136)
q[0x2C:0x30] = struct.pack('<I', 1)
q[0x38 + 0xC:0x38 + 0x14] = struct.pack('<II', 0, 0x401)     # the player hits the first enemy
for _ in range(6):                                           # a hit can miss (the evade roll), which leaves its HP whole: swing again (added 2026-12-23)
    g.sendall(q)
    p = until(g, '0E07')
    left = struct.unpack('<I', p[0x30 + 0x3C:0x30 + 0x40])[0]
    if left < 45:
        break
print('hit result: hit', p[0x30], 'target', hex(struct.unpack('<I', p[0x30 + 0x18:0x30 + 0x1C])[0]), 'hp left', left)
if p[0x30] != 1 or left >= 45:
    raise SystemExit('0E07 did not take HP off the enemy')
for _ in range(4):                                           # kill it, the loot roll shows in the server log
    g.sendall(q)
    p = until(g, '0E07')
print('after more hits: hp left', struct.unpack('<I', p[0x30 + 0x3C:0x30 + 0x40])[0], 'status', hex(struct.unpack('<I', p[0x30 + 0x34:0x30 + 0x38])[0]))
q[0x38 + 0xC:0x38 + 0x14] = struct.pack('<II', 0x402, 0)     # another one hits back
g.sendall(q)
p = until(g, '0E07')
left = struct.unpack('<I', p[0x30 + 0x3C:0x30 + 0x40])[0]
print('hit back: hp left', left)
if not 0 < left < 112:
    raise SystemExit('0E07 did not take HP off the player')
print('PASS')
