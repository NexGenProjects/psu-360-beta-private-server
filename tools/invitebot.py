"""Three fake players invite each other from different places against a running server: an invite reaches a player in another place (their
room), and a third who has just logged in; the card list (1501) is the player's own and isn't refreshed by others coming and going (added
2026-12-22: it no longer lists everyone online); the counter's join-a-party list (1701) gets an answer.
usage: python -I tools/invitebot.py <account json holding a character> [host]"""
import os, time, base64, json, socket, struct, sys

SRC = sys.argv[1]
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
SLOT, NAME_AT, LEVEL_AT, KIND_AT, NUMBER_AT = 0xC0, 0x10, 0x50, 0x54, 0x56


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
    """One message, put back together when it came in 0B pieces (the counter's 0C06 does)."""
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


def until(s, want):
    while True:
        p = recv_packet(s)
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return p


def enter(s):
    s.sendall(packet(2, 0x1C, 44))
    until(s, '0236')


def login(xuid, name):
    account = json.load(open(SRC, encoding='utf-8'))
    block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
    block[:0x40] = name.encode('utf-16-le').ljust(0x40, b'\0')
    s = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_LOGIN_PORT', 12020))), 5)
    recv_packet(s)
    q = packet(2, 0x19, 100)
    q[0x2C:0x2C + 17] = ('X' + xuid).encode()
    s.sendall(q)
    p = recv_packet(s)
    gid, key = struct.unpack('<II', p[0x2C:0x34])
    s.close()
    g = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_GAME_PORT', 12061))), 5)
    g.settimeout(5)
    hello = recv_packet(g)
    my_gid = struct.unpack('<I', hello[0x2C:0x30])[0]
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
    enter(g)
    return g, gid


def party(p):
    """(own slot, leader slot, [(name, slot number)] of the filled slots) from a 1005."""
    t = p[0x3C:]
    members = []
    for i in range(6):
        at = i * SLOT
        if t[at + KIND_AT] == 1:
            members.append((t[at + NAME_AT:at + NAME_AT + 0x40].decode('utf-16-le').split('\0')[0], t[at + NUMBER_AT]))
    return p[0x2C], p[0x2D], members


def invite(g, target):
    q = packet(0x10, 0x0A, 0x70)
    q[0x2C:0x30] = struct.pack('<I', target)
    g.sendall(q)


def answer(g, invite_packet, yes):
    q = packet(0x10, 0x0C, 0x80)
    q[0x2C:0x3C] = invite_packet[0x2C:0x3C]           # both copy the inviter's id back (8220A4A8)
    q[0x3C] = 1 if yes else 2                         # Yes 82279190 writes 1, No 82279248 2
    q[0x40:0x80] = invite_packet[0x3C:0x7C]
    g.sendall(q)




def cards(g):
    """The names and ids on the latest invite list (1501) this game was sent."""
    p = until(g, '1501')
    n = struct.unpack('<I', p[0x2C:0x30])[0]
    out = {}
    for i in range(n):
        row = p[0x30 + i * 0x1D8:0x30 + (i + 1) * 0x1D8]
        out[row[:0x40].decode('utf-16-le').split('\0')[0]] = struct.unpack('<I', row[0x48:0x4C])[0]
    return out


def latest_cards(g, want):
    """Reads invite lists until one holds everyone in want (lists are sent again as people come and go)."""
    for _ in range(20):
        c = cards(g)
        if all(w in c for w in want):
            return c
    raise SystemExit('the invite list never held %s: last %s' % (want, c))


def drain(g, wait):
    """The commands that come in the next wait seconds (partybot's), added 2026-12-22."""
    got = []
    g.settimeout(wait)
    try:
        while True:
            p = recv_packet(g)
            got.append(cmd(p))
            if cmd(p) == '022D':
                g.sendall(packet(2, 0x2E, 60))
    except socket.timeout:
        return got
    finally:
        g.settimeout(5)


def say(g, text):
    q = packet(3, 4, 0x60)
    q[0x3F] = len(text)
    q[0x44:0x44 + len(text) * 2] = text.encode('utf-16-le')
    g.sendall(q)


y, y_gid = login('feedfacecafe0c01', 'YUKKI')
h, h_gid = login('feedfacecafe0c02', 'HEXEN')
say(h, '/room')                                     # Hexen goes home to their room: no longer in the same place as Yukki
until(h, '021B')
enter(h)
print('YUKKI is in the Colony, HEXEN in their own room')
# The Partner Card list (1501) holds only the player's own partner cards now, not everyone online (0.6.230), and goes to the entering player
# alone: no one else's coming refreshes it (0.6.274/0.6.276), and 1506 (asking again) is left unanswered. So the invites below name the player by
# the id the login server handed out, as partybot's do (100A, 101B); HEXEN's going home must send YUKKI no list. Added 2026-12-22.
got = drain(y, 1.5)
if '1501' in got or '1507' in got:
    raise SystemExit("HEXEN's going home sent YUKKI a card list (1501/1507): %s" % got)
print("HEXEN's going home sent YUKKI no card list")
q = packet(0x10, 0x1B, 0x70)                        # YUKKI picks HEXEN from the list (101B), as Hexen's game did for MATTHEW
q[0x28:0x2C] = bytes([0xFF] * 4)
q[0x2C:0x30] = struct.pack('<I', h_gid)
q[0x30:0x70] = 'HEXEN'.encode('utf-16-le').ljust(0x40, bytes(1))
y.sendall(q)
inv = until(h, '100A')
if inv[0x3C:0x7C].decode('utf-16-le').split('\0')[0] != 'YUKKI':
    raise SystemExit('HEXEN got an invite from someone else')
answer(h, inv, True)
py, ph = until(y, '1005'), until(h, '1005')
if [m[0] for m in party(py)[2]] != ['YUKKI', 'HEXEN'] or [m[0] for m in party(ph)[2]] != ['YUKKI', 'HEXEN']:
    raise SystemExit('after the yes: YUKKI sees %s, HEXEN %s' % (party(py)[2], party(ph)[2]))
print('YUKKI invited HEXEN across places; HEXEN said yes; both see the party YUKKI + HEXEN')

s3, s3_gid = login('feedfacecafe0c03', 'SHIRA')
print('SHIRA logged in; the leader YUKKI invites them at once by their id')
invite(y, s3_gid)
answer(s3, until(s3, '100A'), True)
p = until(y, '1005')
while len(party(p)[2]) < 3:
    p = until(y, '1005')
print('YUKKI invited SHIRA too: party of', [m[0] for m in party(p)[2]])

q = packet(0x17, 1, 52)                             # the counter's join-a-party list gets an answer now
q[0x30:0x34] = bytes([0xFF] * 4)
h.sendall(q)
until(h, '1701')
print("the counter's join-a-party list is answered (1701)")
for g in (y, h, s3):
    g.close()
print('PASS')
