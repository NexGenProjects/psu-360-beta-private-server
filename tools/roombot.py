"""A fake player that walks the room flow against a running server: chat with the game's exact packet, use a cube, go to Your Room, use the room's cube, come back.
usage: python -I tools/roombot.py <account json holding a character> [host]"""
import base64, json, socket, struct, sys

SRC = sys.argv[1]
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
XUID = 'feedfacecafe0003'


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


def objects_in(zone_packet):
    """Counts the objects in the set_r0.rel of a 020F."""
    data = zone_packet[0x34:]
    assert data[:4] == b'NMLB'
    at = data.find(b'NYR\0')
    rel = data[at:]
    root = struct.unpack('>I', rel[8:12])[0]
    area, maps, ptr = struct.unpack('>HHI', rel[root:root + 8])
    first_map = ptr
    map_id, groups, group = struct.unpack('>HHI', rel[first_map:first_map + 8])
    count = struct.unpack('>H', rel[group + 0x2E + 0:group + 0x30])[0]
    return area, map_id, count


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'ROOMBOT'.encode('utf-16-le').ljust(0x40, b'\0')

s = socket.create_connection((HOST, 12020), 5)
recv_packet(s)
q = packet(2, 0x19, 100)
q[0x2C:0x2C + 17] = ('X' + XUID).encode()
s.sendall(q)
p = recv_packet(s)
gid, key = struct.unpack('<II', p[0x2C:0x34])
s.close()

g = socket.create_connection((HOST, 12061), 5)
g.settimeout(10)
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
zone = enter(g)
print('colony objects', objects_in(zone['020F']))

# the game's own chat packet that used to end the connection
chat = packet(3, 4, 80)
chat[0x3F] = 6
chat[0x44:0x50] = 'Hello\0'.encode('utf-16-le')
g.sendall(chat)
p, _ = until(g, '0304')
print('chat echoed', len(p))

g.sendall(packet(2, 0x1D, 48))
p, _ = until(g, '021E')
n = struct.unpack('<I', p[0x2C:0x30])[0]
uni = struct.unpack('<I', p[0x30:0x34])[0]
print('list', n, hex(uni), p[0x38:0x58].decode('utf-16-le').rstrip('\0'))
q = packet(2, 0x1F, 52)
q[0x2C:0x34] = struct.pack('<II', uni, 12)
g.sendall(q)
_, seen = until(g, '021B')
print('change', seen)
zone = enter(g)
print('room objects', objects_in(zone['020F']), 'init', zone['0200'][0x38:0x54].hex())
print('room data', len(zone['1327']))
ready = packet(0x13, 0x28, 48)
g.sendall(ready)
p, _ = until(g, '130A')
print('storage', len(p), struct.unpack('<H', p[0xC42:0xC44])[0])
name = packet(0x13, 0x1A, 112)
name[0x30:0x40] = 'LIL MAM'.encode('utf-16-le').ljust(16, b'\0')
g.sendall(name)

g.sendall(packet(2, 0x1D, 48))
p, _ = until(g, '021E')
uni = struct.unpack('<I', p[0x30:0x34])[0]
print('list', hex(uni), p[0x38:0x58].decode('utf-16-le').rstrip('\0'), repr(p[0x58:0x64].decode('utf-16-le')))
q = packet(2, 0x1F, 52)
q[0x2C:0x34] = struct.pack('<II', uni, 0)
g.sendall(q)
_, seen = until(g, '021B')
zone = enter(g)
print('back in colony objects', objects_in(zone['020F']))
# the chat way there and back
text = '/room\0'.encode('utf-16-le')
c = packet(3, 4, (0x44 + len(text) + 3) & ~3)
c[0x3F] = len(text) // 2
c[0x44:0x44 + len(text)] = text
g.sendall(c)
_, seen = until(g, '021B')
zone = enter(g)
print('room by chat, name in 1327:', zone['1327'][0x934:0x944].decode('utf-16-le').rstrip('\0'), 'flag', zone['1327'][0x932])
g.close()
print('room flow ok')
