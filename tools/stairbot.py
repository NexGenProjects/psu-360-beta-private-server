"""A fake player that walks the stairs against a running server: 1F to 2F by both sides and back, on to 3F and 4F and back, and walks on the lower steps that must not trip an exit.
usage: python -I tools/stairbot.py <account json holding a character> [host]"""
import base64, json, socket, struct, sys

SRC = sys.argv[1]
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
XUID = 'feedfacecafe0004'
BLOCK_POS = 0x2C + 0x2C     # the 0201 tail starts at +0x2C, the position sits +0x2C into the block


def recv_exact(s, n):
    b = b''
    while len(b) < n:
        c = s.recv(n - len(b))
        if not c:
            raise SystemExit('connection closed')
        b += c
    return b


def recv_packet(s):
    head = recv_exact(s, 8)
    size = struct.unpack('<I', head[:4])[0]
    return head + recv_exact(s, size - 8)


def cmd(p):
    return '%02X%02X' % (p[4], p[5])


def packet(cat, sub, size, chan=2):
    p = bytearray(size)
    p[0:4] = struct.pack('<I', size)
    p[4], p[5], p[6] = cat, sub, chan
    return p


def until(s, want):
    seen = []
    while True:
        p = recv_packet(s)
        seen.append(cmd(p))
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return p, seen


def enter(s):
    s.sendall(packet(2, 0x1C, 44))
    zone = {}
    while True:
        p = recv_packet(s)
        zone[cmd(p)] = p
        if cmd(p) == '0236':
            return zone


def where(zone):
    z, m, e = struct.unpack('<III', zone['0205'][0x30:0x3C])
    x, y, z2 = struct.unpack('<fff', zone['0201'][BLOCK_POS:BLOCK_POS + 12])
    return 'zone %d map %d entry %d at (%.0f, %.0f, %.0f)' % (z, m, e, x, y, z2)


def walk(s, x, y, z):
    p = packet(5, 3, 0x70)
    p[0x2C:0x30] = struct.pack('<I', gid)         # a step names its mover at +0x2C; any other id is the partner's step (0.6.234), added 2026-12-22
    p[0x44:0x50] = struct.pack('<fff', x, y, z)
    s.sendall(p)


def trip(s, x, y, z):
    walk(s, x, y, z)
    _, seen = until(s, '021B')
    return where(enter(s))


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'STAIRBOT'.encode('utf-16-le').ljust(0x40, b'\0')

s = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_LOGIN_PORT', 12020))), 5)
recv_packet(s)
q = packet(2, 0x19, 100)
q[0x2C:0x2C + 17] = ('X' + XUID).encode()
s.sendall(q)
p = recv_packet(s)
gid, key = struct.unpack('<II', p[0x2C:0x34])
s.close()

g = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_GAME_PORT', 12061))), 5)
g.settimeout(5)
recv_packet(g)
q = packet(2, 0x0D, 60)
q[0x2C:0x34] = struct.pack('<II', gid, key)
g.sendall(q)
recv_packet(g)
q = packet(0x0D, 2, 324)
q[0x30:0x144] = block
g.sendall(q)
g.sendall(packet(2, 0x0B, 52))
recv_packet(g)
recv_packet(g)
enter(g)
q = packet(3, 4, 0x60)
q[0x3F] = len('/colony')
q[0x44:0x44 + 14] = '/colony'.encode('utf-16-le')
g.sendall(q)
until(g, '021B')
zone = enter(g)
print('start   ', where(zone))

# the lower steps stay on 1F: a pong comes back, a trip would answer 0230 first
walk(g, 184, 21.1, -488)
walk(g, 172, 7.3, -452)
g.sendall(packet(3, 4, 80))
p, seen = until(g, '0304')
print('lower steps', 'no trip' if '0230' not in seen else 'TRIPPED')

print('up east ', trip(g, 192, 34.7, -520))
print('down e  ', trip(g, 198, 80, -695))
print('up west ', trip(g, -192, 47.8, -552))
print('down w  ', trip(g, -198, 80, -695))
print('up east ', trip(g, 192, 34.7, -520))
walk(g, 3.8, 89.7, -838.6)
g.sendall(packet(3, 4, 80))
p, seen = until(g, '0304')
print('2F lower steps', 'no trip' if '0230' not in seen else 'TRIPPED')
print('up 3F   ', trip(g, 4.4, 116.9, -891.5))
print('down 2F ', trip(g, 0, 170, -1000))
print('up 3F   ', trip(g, 4.6, 123.8, -904.8))
walk(g, -3.8, 192.2, -1223.6)
g.sendall(packet(3, 4, 80))
p, seen = until(g, '0304')
print('3F lower steps', 'no trip' if '0230' not in seen else 'TRIPPED')
print('up 4F   ', trip(g, -2.8, 226.4, -1289.9))
print('down 3F ', trip(g, 5, 260, -1360))
print('up 4F   ', trip(g, -3.2, 231.6, -1299.9))
parum = trip(g, -482, 280, -1052)
print('to Parum', parum)
if not parum.startswith('zone 4 map 1 '):
    raise SystemExit('the blue-sign doorway did not lead to Parum Central')
shops = trip(g, -487, 5.5, 2)
print('to shops', shops)
if shops != 'zone 5 map 2 entry 0 at (480, 5, 0)':
    raise SystemExit('the orange-sign walkway did not lead to the shopping district')
grm = trip(g, -572, 0, -245)
print('to GRM  ', grm)
if grm != 'zone 6 map 200 entry 0 at (0, 0, 160)':
    raise SystemExit('the end of the shopping district did not lead into the GRM shop')
out = trip(g, 0, 0, 272)
print('back shops', out)
if out != 'zone 5 map 2 entry 0 at (-520, 0, -200)':
    raise SystemExit('the GRM shop did not lead back to the shopping district')
back = trip(g, 588, 5, 0)
print('back Parum', back)
if back != 'zone 4 map 1 entry 0 at (-400, 6, 0)':
    raise SystemExit('the shopping district did not lead back to Parum Central')
flyer = trip(g, 488, 5.5, 0)
print('to flyer', flyer)
if flyer != 'zone 7 map 3 entry 0 at (-400, 6, 0)':
    raise SystemExit("Parum Central's east walkway did not lead to the flyer base")
back = trip(g, -468, 5.5, 0)
print('back Parum', back)
if back != 'zone 4 map 1 entry 0 at (400, 6, 0)':
    raise SystemExit('the flyer base did not lead back to Parum Central')
home = trip(g, 0, 22, 405)
print('back 4F ', home)
if home != 'zone 3 map 4 entry 0 at (-320, 280, -1050)':
    raise SystemExit("Parum's south ramp did not lead back to 4F")
print('down 3F ', trip(g, 0, 235, -1320))
print('down 2F ', trip(g, 10, 150, -960))
print('down 1F ', trip(g, 198, 80, -695))
g.close()
