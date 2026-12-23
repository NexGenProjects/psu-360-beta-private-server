"""A stand-in second player: logs in with a fake Xbox ID, makes a character from a real player's block and walks circles in the lobby.
Lets one person test seeing another player without a second copy of the game.
usage: python -I tools/bot.py <account json holding a character> [host] [seconds]"""
import base64, json, math, socket, struct, sys, time

SRC = sys.argv[1]
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
SECONDS = int(sys.argv[3]) if len(sys.argv) > 3 else 240
XUID = 'feedfacecafe0002'
NAME = 'TESTBOT'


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


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = NAME.encode('utf-16-le').ljust(0x40, b'\0')

s = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_LOGIN_PORT', 12020))), 5)
recv_packet(s)
q = packet(2, 0x19, 100)
q[0x2C:0x2C + 17] = ('X' + XUID).encode()
s.sendall(q)
p = recv_packet(s)
gid, key = struct.unpack('<II', p[0x2C:0x34])
s.close()

g = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_GAME_PORT', 12061))), 5)
recv_packet(g)
q = packet(2, 0x0D, 60)
q[0x2C:0x34] = struct.pack('<II', gid, key)
g.sendall(q)
recv_packet(g)
q = packet(0x0D, 2, 324)
q[0x2C:0x30] = struct.pack('<I', 0)
q[0x30:0x144] = block
g.sendall(q)
q = packet(2, 0x0B, 52)
g.sendall(q)
recv_packet(g)
recv_packet(g)
g.sendall(packet(2, 0x1C, 44))
lid = None
while True:
    p = recv_packet(g)
    if cmd(p) == '0200':
        lid = struct.unpack('<H', p[0x2C:0x2E])[0]
    if cmd(p) == '0236':
        break
print('bot in the lobby as player', lid)


def chat(text):
    msg = text.encode('utf-16-le') + b'\0\0'
    q = packet(3, 4, (0x44 + len(msg) + 3) & ~3)
    q[0x3F] = len(msg) // 2
    q[0x44:0x44 + len(msg)] = msg
    g.sendall(q)


g.settimeout(0.05)
start = time.time()
prev = (0.0, 0.0, -325.0)
said = 0
while time.time() - start < SECONDS:
    t = time.time() - start
    x, z = 60 * math.cos(t / 2), -325 + 60 * math.sin(t / 2)
    q = packet(5, 3, 100, 1)
    q[8:10] = struct.pack('<H', lid)
    q[0x2C:0x30] = struct.pack('<I', gid)          # a step names its mover at +0x2C; any other id is the partner's step (0.6.234), added 2026-12-22
    q[0x34] = 8
    q[0x36:0x38] = struct.pack('<H', int(((-t / 2) % (2 * math.pi)) / (2 * math.pi) * 65536) & 0xFFFF)
    q[0x38:0x44] = struct.pack('<fff', *prev)
    q[0x44:0x50] = struct.pack('<fff', x, 0.0, z)
    q[0x50:0x60] = struct.pack('<IIII', 1100000, 0, 1, 0)
    g.sendall(q)
    prev = (x, 0.0, z)
    if t > said * 20 + 5:
        chat('Hello from the test bot %d' % said)
        said += 1
    try:
        while True:
            p = recv_packet(g)
            if cmd(p) == '022D':
                g.sendall(packet(2, 0x2E, 60))
    except socket.timeout:
        pass
    time.sleep(0.2)
g.close()
print('bot done')
