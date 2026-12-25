"""One account signed in twice (added 2026-12-25): the older connection still stands when the player comes back, as after a dropped line the server hasn't noticed.
The new one must get in at once with the newest state, the old one must end and never save again, whichever leaves first; Meseta put into the mag from both is counted.
usage: python -I tools/twicebot.py <account json holding a character> [host]; PSU_LOGIN_PORT, PSU_GAME_PORT; PSU_TEST_ACCOUNTS = the server's accounts folder"""
import base64, json, os, re, socket, struct, sys, threading, time

SRC, HOST = sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
FOLDER, XUID = os.environ['PSU_TEST_ACCOUNTS'], 'feedfacecafe0201'
START = 100000


def packet(cat, sub, size, chan=2):
    p = bytearray(size); p[0:4] = struct.pack('<I', size); p[4], p[5], p[6] = cat, sub, chan
    return p


u32 = lambda b, at: struct.unpack('<I', b[at:at + 4])[0]
cmd = lambda p: '%02X%02X' % (p[4], p[5])


class Player:
    def __init__(self):
        self.g = socket.create_connection((HOST, int(os.environ.get('PSU_LOGIN_PORT', 12020))), 5)
        self.g.settimeout(20)
        self.recv()
        q = packet(2, 0x19, 100); q[0x2C:0x3D] = ('X' + XUID).encode(); self.g.sendall(q)
        self.gid, key = struct.unpack('<II', self.recv()[0x2C:0x34])
        self.g.close()
        self.g = socket.create_connection((HOST, int(os.environ.get('PSU_GAME_PORT', 12061))), 5)
        self.g.settimeout(20)
        self.recv()
        q = packet(2, 0x0D, 60); q[0x2C:0x34] = struct.pack('<II', self.gid, key); self.g.sendall(q)
        self.recv()
        self.g.sendall(packet(2, 0x0B, 52))      # into Your Room
        self.recv(), self.recv()
        self.g.sendall(packet(2, 0x1C, 44))
        self.room = None
        while True:
            p = self.recv()
            if cmd(p) == '1327': self.room = p
            if cmd(p) == '0236': break
        self.g.sendall(packet(0x13, 0x28, 48))

    def exact(self, n):
        b = b''
        while len(b) < n:
            c = self.g.recv(n - len(b))
            if not c: raise EOFError
            b += c
        return b

    def recv(self):
        whole, have = None, 0
        while True:
            h = self.exact(8); p = h + self.exact(u32(h, 0) - 8)
            if p[4] == 0x0B:
                total, at = u32(p, 8), u32(p, 12)
                if at == 0: whole, have = bytearray(total), 0
                whole[at:at + len(p) - 16] = p[16:]; have += len(p) - 16
                if have < total: continue
                p = bytes(whole)
            if cmd(p) == '022D': self.g.sendall(packet(2, 0x2E, 60)); continue
            return p

    mag = property(lambda self: u32(self.room, 0x80))

    def put(self, meseta):
        """Meseta into the mag (130D kind 10), then the room again (kind 0x0C / 0) for what it holds."""
        for kind, n in ((10, meseta), (0x0C, 0)):
            q = packet(0x13, 0x0D, 68); q[0x2C:0x44] = struct.pack('<IIIIII', self.gid, kind, 0, n, 0, 0); self.g.sendall(q)
        while True:
            p = self.recv()
            if cmd(p) == '1327': self.room = p; return self.mag

    def ended(self):
        """The server closed this connection."""
        self.g.settimeout(5)
        try:
            while True: self.recv()
        except (EOFError, ConnectionError): return True
        except socket.timeout: return False

    def bye(self): self.g.close()


def character():
    return json.load(open(os.path.join(FOLDER, XUID + '.json'), encoding='utf-8'))['Characters'][0]


def saved(mag):
    time.sleep(5)
    c = character()
    assert (c['Meseta'], c['MagMeseta']) == (START - mag, mag), (c['Meseta'], c['MagMeseta'], 'should be', START - mag, mag)


a = json.load(open(SRC, encoding='utf-8'))
c = a['Characters'][0]
a.update(Xuid=XUID, Characters=[c]); c.update(Slot=0, Meseta=START, MagMeseta=0)
os.makedirs(FOLDER, exist_ok=True)
open(os.path.join(FOLDER, XUID + '.json'), 'w', encoding='utf-8').write(re.sub(r'/Date\((-?\d+)\)/', r'\\/Date(\1)\\/', json.dumps(a)))

one = Player()
assert one.put(1000) == 1000
two = Player()
assert two.mag == 1000, ('the new connection has an old state', two.mag)
try:
    q = packet(0x13, 0x0D, 68); q[0x2C:0x3C] = struct.pack('<IIII', one.gid, 10, 0, 7); one.g.sendall(q)
except OSError: pass
assert one.ended(), 'the older connection still stands'
assert two.put(500) == 1500
one.bye(); time.sleep(0.5)
assert two.put(1) == 1501
two.bye()
saved(1501)
print('signed in again while the first stood: in at once with its state, the first ended, its packet did nothing; the first left first: 1501 kept')

one = Player(); assert one.put(99) == 1600
two = Player(); assert two.put(400) == 2000
two.bye(); time.sleep(1); one.bye()
saved(2000)
three = Player(); assert three.mag == 2000; three.bye()
print('the new one left first: 2000 kept')

mag, line = 2000, []
for i in range(8):      # comes back again and again, each time putting something in, the last one never closed
    p = Player(); line.append(p)
    assert p.mag == mag, (i, p.mag, mag)
    mag = p.put(10)
for p in line: p.bye()
saved(2080)
print('eight times in a row, none closed: 2080 kept')

got, line = [], []
def come():
    try: p = Player(); line.append(p); got.append(p.mag)
    except (EOFError, ConnectionError): got.append(None)      # another one came right after it
t = [threading.Thread(target=come) for _ in range(6)]; [x.start() for x in t]; [x.join(60) for x in t]
assert not any(x.is_alive() for x in t) and len(got) == 6 and set(got) <= {2080, None}, got
p = Player(); assert p.put(20) == 2100
for x in line: x.bye()
p.bye()
saved(2100)
print('six at the same moment: nobody hangs, 2100 kept (%d of them were ended while still coming in)' % got.count(None))
print('twice ok')
