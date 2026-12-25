"""A fake player at Your Room's Vision phone (added 2026-12-24): checks the phone stands in the room's zone file, asks all the phone's windows ask, and
checks the answers. usage: python -I tools/phonebot.py <account json holding a character> [host] ; PSU_LOGIN_PORT, PSU_GAME_PORT as roombot.py;
PSU_PHONE_OUT=<folder> keeps the answers and the zone file as the game got them."""
import base64, json, os, socket, struct, sys

XUID = 'feedfacecafe0003'
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
OUT = os.environ.get('PSU_PHONE_OUT')
SHEETS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets')
load = lambda n: json.load(open(os.path.join(SHEETS, n), encoding='utf-8'))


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
    return head + recv_exact(s, struct.unpack('<I', head[:4])[0] - 8)


def cmd(p):
    return '%02X%02X' % (p[4], p[5])


def packet(cat, sub, size, chan=2):
    p = bytearray(size)
    p[0:4] = struct.pack('<I', size)
    p[4], p[5], p[6] = cat, sub, chan
    return p


def until(s, want):
    while True:
        p = recv_packet(s)
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            if OUT:
                open(os.path.join(OUT, want + '.bin'), 'wb').write(p)
            return p


def text(b):
    return b.decode('utf-16-le').split('\0')[0]


account = json.load(open(sys.argv[1], encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'PHONEBOT'.encode('utf-16-le').ljust(0x40, b'\0')
s = socket.create_connection((HOST, int(os.environ.get('PSU_LOGIN_PORT', 12020))), 5)
recv_packet(s)
q = packet(2, 0x19, 100)
q[0x2C:0x2C + 17] = ('X' + XUID).encode()
s.sendall(q)
gid, key = struct.unpack('<II', recv_packet(s)[0x2C:0x34])
s.close()
g = socket.create_connection((HOST, int(os.environ.get('PSU_GAME_PORT', 12061))), 5)
g.settimeout(10)
recv_packet(g)
q = packet(2, 0x0D, 60)
q[0x2C:0x34] = struct.pack('<II', gid, key)
g.sendall(q)
recv_packet(g)
q = packet(0x0D, 2, 324)
q[0x30:0x144] = block
g.sendall(q)
g.sendall(packet(2, 0x0B, 52))      # into Your Room
until(g, '021B')
g.sendall(packet(2, 0x1C, 44))
zone = until(g, '020F')
until(g, '0236')
row = [r for r in load('lobby_objects.json')['rows'] if r['id'] == 'my-room-vision-phone'][0]
at = zone.find(bytes.fromhex(row['params']))
place = struct.pack('>6f', *(row['pos'] + row['rot']))
assert at > 0 and place in zone, 'the phone is not in the zone file'
print('the Vision phone stands at', struct.unpack('>3f', zone[zone.find(place):][:12]))


def room_act(kind, what=0):
    q = packet(0x13, 0x0D, 68)
    q[0x2C:0x3C] = struct.pack('<IIII', gid, kind, 0, what)
    g.sendall(q)


sheet = load('vision_phone.json')['rows']
room_act(19)
p = until(g, '1316')
n = struct.unpack('<H', p[0x32:0x34])[0]
assert len(p) == 0xC94 and n == len(sheet), (len(p), n)
for i, r in enumerate(sheet):
    b = p[0x34 + 0x84 * i:][:0x84]
    got = (text(b[:0x20]), text(b[0x20:0x60]), '%04d-%02d-%02d' % struct.unpack('<HBB', b[0x60:0x64]))
    assert got == (r['title'], r['sender'], r['date']), got
    room_act(20, i)
    t = until(g, '1317')
    assert len(t) == 0x740 and text(t[0x30:0x73A]) == r['text'], text(t[0x30:0x73A])
print('news', n, 'listed and read')
room_act(20, 200)
assert text(until(g, '1317')[0x30:0x73A]) == ''
room_act(20, 1)      # again, so the kept answer has words
until(g, '1317')
room_act(19)
until(g, '1316')
room_act(13, 4)
p = until(g, '1320')
assert len(p) == 0x674 and p[0x30:0x34] == bytes(4)
room_act(13, 3)
p = until(g, '1321')
assert len(p) == 0x19D4 and p[0x30:0x34] == bytes(4)
print('visitor log and visited rooms answered, empty')
for kind in (0, 1, 4, 5):
    q = packet(0x13, 0x13, 120)
    q[0x2C:0x38] = struct.pack('<IHHI', gid, kind, 0, 1)
    q[0x38:0x40] = 'Test'.encode('utf-16-le')
    g.sendall(q)
    p = until(g, '1314')
    assert len(p) == 0x26A8 and struct.unpack('<HI', p[0x32:0x38]) == (kind, 0), p[0x30:0x38].hex()
print('shop searches answered, none found')
g.sendall(packet(0x15, 6, 44))
q = packet(2, 0x34, 48)
q[0x2C:0x30] = struct.pack('<I', 0x7D000000 | 1)
g.sendall(q)
p = until(g, '0235')
assert len(p) == 0x150 and p[0x2C:0x30] == q[0x2C:0x30]
print('whose room:', repr(text(p[0x30:0x70])))
q = packet(0x13, 4, 56)
q[0x2C:0x30] = struct.pack('<I', 0x7D000000 | 1)
g.sendall(q)
p = until(g, '1326')
assert p[0x30] not in (0, 4)
print('going there refused, status', p[0x30])
g.close()
print('vision phone ok')
