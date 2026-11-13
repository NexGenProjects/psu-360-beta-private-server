"""A second player for the creator to party with, against the server of a running game: it waits for the server,
joins the Guardians Colony as PARTNER, keeps beside the first real player it sees, says yes to any party invite,
and takes chat orders: 'invite me' (it invites whoever said it) and 'leave' (it leaves the party). Every party
message it gets is printed. usage: python -I tools/partner.py <account json holding a character> [minutes] [host]"""
import base64, json, math, select, socket, struct, sys, time

SRC = sys.argv[1]
MINUTES = float(sys.argv[2]) if len(sys.argv) > 2 else 20
HOST = sys.argv[3] if len(sys.argv) > 3 else '127.0.0.1'
XUID, NAME = 'feedfacecafe0b01', 'PARTNER'
BESIDE, NEAR = 35.0, 60.0       # where it stands from the player, and how far they may go before it follows
FLOOR = 20.0                    # it stays on the Colony's floor: the stairs' exits start at height 30 (exits.json)


sys.stdout.reconfigure(encoding='utf-8', errors='replace')     # the game's chat has its own symbols


def log(*a):
    print(time.strftime('%H:%M:%S'), *a, flush=True)


def recv_exact(s, n):
    b = b''
    while len(b) < n:
        c = s.recv(n - len(b))
        if not c:
            raise SystemExit('the server closed the connection')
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
    while True:
        p = recv_packet(s)
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return p


def chat(s, text):
    q = packet(3, 4, (0x44 + len(text) * 2 + 2 + 3) & ~3)
    q[0x3F] = len(text)
    q[0x44:0x44 + len(text) * 2] = text.encode('utf-16-le')
    s.sendall(q)


def login():
    account = json.load(open(SRC, encoding='utf-8'))
    block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
    block[:0x40] = NAME.encode('utf-16-le').ljust(0x40, b'\0')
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
    g.sendall(packet(2, 0x1C, 44))
    until(g, '0236')
    chat(g, '/colony')
    until(g, '021B')
    g.sendall(packet(2, 0x1C, 44))
    until(g, '0236')
    return g, gid


def party_names(p):
    t = p[0x3C:]
    return [t[i * 0xC0 + 0x10:i * 0xC0 + 0x50].decode('utf-16-le').split('\0')[0] for i in range(6) if t[i * 0xC0 + 0x54] == 1]


while True:
    try:
        g, me = login()
        break
    except (OSError, SystemExit) as e:
        log('waiting for the server:', e)
        time.sleep(3)
log('%s is in the Guardians Colony (id %x)' % (NAME, me))

g.settimeout(10)
end = time.time() + MINUTES * 60
friend, at, spot, moved = None, None, None, 0
said_hello = False
while time.time() < end:
    ready, _, _ = select.select([g], [], [], 1.0)
    p = recv_packet(g) if ready else None       # a whole packet once one starts, so the stream never falls out of step
    if p is not None:
        c = cmd(p)
        if c == '022D':
            g.sendall(packet(2, 0x2E, 60))
        elif c == '021B':                       # moved somewhere by the server: go along, then back to the Colony
            g.sendall(packet(2, 0x1C, 44))
            until(g, '0236')
            chat(g, '/colony')
            until(g, '021B')
            g.sendall(packet(2, 0x1C, 44))
            until(g, '0236')
            spot = None
            log('was moved away, back in the Colony')
        elif c in ('0503', '0514') and len(p) >= 0x50:
            who = struct.unpack('<I', p[0x10:0x14])[0]
            if who != me and (friend is None or who == friend):
                friend = who
                pos_at = 0x44 if c == '0503' else 0x38
                at = struct.unpack('<fff', p[pos_at:pos_at + 12])
        elif c == '0304':
            who = struct.unpack('<I', p[0x30:0x34])[0]
            text = p[0x44:0x44 + p[0x3F] * 2].decode('utf-16-le', 'replace').strip().lower()
            if who != me:
                log('chat from %x: %s' % (who, text))
                if 'invite' in text:
                    q = packet(0x10, 0x0A, 0x70)
                    q[0x2C:0x30] = struct.pack('<I', who)
                    q[0x30:0x70] = NAME.encode('utf-16-le').ljust(0x40, b'\0')
                    g.sendall(q)
                    log('inviting %x to my party' % who)
                elif 'leave' in text:
                    g.sendall(packet(0x10, 0x02, 0x2C))
                    log('leaving the party')
        elif c == '100A':
            inviter = p[0x3C:0x7C].decode('utf-16-le').split('\0')[0]
            log('invited by %s: saying yes' % inviter)
            q = packet(0x10, 0x0C, 0x80)
            q[0x2C:0x3C] = p[0x2C:0x3C]
            q[0x3C] = 1                         # Yes (82279190)
            q[0x40:0x80] = p[0x3C:0x7C]
            g.sendall(q)
        elif c == '100C':
            log('invite answer: code %d from %s' % (p[0x3C], p[0x40:0x80].decode('utf-16-le').split('\0')[0]))
        elif c == '1005':
            names = party_names(p)
            log('party now:', ', '.join(names), '(I am slot %d, leader slot %d)' % (p[0x2C], p[0x2D]))
            if len(names) > 1:
                chat(g, 'Joined the party!')
        elif c.startswith('10') and c not in ('100E',):
            log('party message', c, p[0x2C:0x40].hex())
    if at is not None and time.time() - moved > 1.5 and at[1] < FLOOR:
        if spot is None or math.hypot(spot[0] - at[0], spot[2] - at[2]) > NEAR:
            spot = (at[0] + BESIDE, at[1], at[2])
            q = packet(5, 3, 0x70)
            q[0x44:0x50] = struct.pack('<fff', *spot)
            g.sendall(q)
            if not said_hello:
                chat(g, 'Hi! Invite me, or say invite me')
                said_hello = True
            log('standing beside the player at (%.0f, %.0f, %.0f)' % spot)
        moved = time.time()
log('time is up, logging off')
g.close()
