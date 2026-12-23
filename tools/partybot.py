"""Two fake players against a running server, both in the Colony: A invites B, B says no; A invites again, B says yes,
and both get the party list with both names, each in their own slot; then B leaves and both are a party of one again.
usage: python -I tools/partybot.py <account json holding a character> [host]"""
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


def drain(g, wait):
    """The commands that come in the next wait seconds."""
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


a, a_gid = login('feedfacecafe0a01', 'PARTYA')
drain(a, 1)                         # A's own card list from its own entries
b, b_gid = login('feedfacecafe0a02', 'PARTYB')
print('A is %x, B is %x, both in the Colony' % (a_gid, b_gid))
# The Partner Card list (1501) holds only the player's own partner cards (their mag's, the saved ones), not the players about (0.6.230,
# 2026-11-28: 'Remove the list players in the lobby in the partner card menu'), and it goes to the entering player alone: someone else coming no
# longer refreshes the others' lists (0.6.274/0.6.276: a 1501 wipes the game's card table and was in every frozen stairs batch). So A's list is
# not checked for PARTYB; A, already here, must get no 1501 when B comes. Invites name the player by id (100A, 101B below). Added 2026-12-22.
got = drain(a, 1.5)
if '1501' in got or '1507' in got:
    raise SystemExit("B's coming sent A a card list (1501/1507): %s" % got)
print("B's coming sent A no card list (each gets their own on entering)")

invite(a, b_gid)
inv = until(b, '100A')
inviter = inv[0x3C:0x7C].decode('utf-16-le').split('\0')[0]
if inviter != 'PARTYA' or struct.unpack('<I', inv[0x30:0x34])[0] != a_gid:
    raise SystemExit('B got an invite from %r, gid %x' % (inviter, struct.unpack('<I', inv[0x30:0x34])[0]))
print('B was invited by', inviter)
answer(b, inv, False)
no = until(a, '100C')
if no[0x3C] in (1,) or no[0x40:0x80].decode('utf-16-le').split('\0')[0] != 'PARTYB':
    raise SystemExit('A heard back code %d' % no[0x3C])
print('B said no; A is told so (message code %d, name PARTYB)' % no[0x3C])

invite(a, b_gid)
inv = until(b, '100A')
q = packet(0x10, 0x0C, 0x80)        # an automatic answer, as the 0.6.39 game sent: the id back, stack leftovers at +0x3C
q[0x2C:0x3C] = inv[0x2C:0x3C]
q[0x3C:0x40] = bytes([2, 0, 2, 0x88])
q[0x40:0x80] = 'PARTYB'.encode('utf-16-le').ljust(0x40, bytes(1))
b.sendall(q)
busy = until(a, '100C')
if busy[0x3C] == 1:
    raise SystemExit('an automatic answer came back to A as code %d' % busy[0x3C])
print('B answered by itself; that is not a yes, and A is told (message code %d)' % busy[0x3C])

q = packet(0x10, 0x1B, 0x70)        # A picks PARTYB from the invite list, as the creator's game did (101B)
q[0x28:0x2C] = bytes([0xFF] * 4)
q[0x2C:0x30] = struct.pack('<I', b_gid)
q[0x30:0x70] = 'PARTYB'.encode('utf-16-le').ljust(0x40, bytes(1))
a.sendall(q)
inv = until(b, '100A')
if struct.unpack('<I', inv[0x30:0x34])[0] != a_gid:
    raise SystemExit('the invite from the list reached B from %x' % struct.unpack('<I', inv[0x30:0x34])[0])
print('A invited B from the invite list; B got it')
answer(b, inv, True)
pa, pb = until(a, '1005'), until(b, '1005')
for who, p, own in (('A', pa, 0), ('B', pb, 1)):
    mine, leader, members = party(p)
    if (mine, leader, members) != (own, 0, [('PARTYA', 0), ('PARTYB', 1)]):
        raise SystemExit('%s got own slot %d, leader %d, %s' % (who, mine, leader, members))
print('B said yes; both have PARTYA (leader, slot 0) and PARTYB (slot 1)')
for who, g in (('A', a), ('B', b)):
    places = {}
    while len(places) < 2:
        p = until(g, '100E')
        places[p[0x2D]] = p[0x38:0x78].decode('utf-16-le').split('\0')[0]
    if sorted(places) != [0, 1]:
        raise SystemExit('%s was told places for slots %s' % (who, places))
print('each is told where both members are, in their own slots:', places)

invite(b, a_gid)
p = until(b, '100C')
print('B, not the leader, can\'t invite (message code %d)' % p[0x3C])

b.sendall(packet(0x10, 0x02, 0x2C))
pa, pb = until(a, '1005'), until(b, '1005')
if party(pa)[2] != [('PARTYA', 0)] or party(pb)[2] != [('PARTYB', 0)]:
    raise SystemExit('after leaving: A %s, B %s' % (party(pa)[2], party(pb)[2]))
print('B left; each is a party of one again')

invite(a, b_gid)
inv = until(b, '100A')
answer(b, inv, True)
until(a, '1005')

# going on a mission together: both at the counter, the leader starts, and the member's game gets the mission too (1020, 1015 with Start), as the
# counter sends a member out unless the leader is at it or the member's game holds a mission; both walk in and share one copy
QUEST = 1000000
LOG = os.path.join(os.environ['MELTY_NET_DIR'], 'server.log')


def to_counter(g):
    q = packet(8, 0x11, 60)
    q[0x2C] = 1
    q[0x2E:0x38] = struct.pack('<HHHI', 3, 4, 6, 0)
    g.sendall(q)
    until(g, '0236')
    g.sendall(packet(0xC, 5, 48))
    return until(g, '0C06')


def walk_in(g):
    q = packet(8, 7, 60)
    q[0x2C:0x30] = struct.pack('<I', QUEST)
    q[0x30:0x38] = bytes([0xFF] * 8)
    g.sendall(q)
    until(g, '0236')


def until_seen(g, want):
    seen = []
    while True:
        p = recv_packet(g)
        seen.append(cmd(p))
        if cmd(p) == '022D':
            g.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return seen


def log_since(mark):
    with open(LOG, encoding='utf-8', errors='replace') as f:
        f.seek(mark)
        return f.read()


to_counter(a)
to_counter(b)
mark = os.path.getsize(LOG)
q = packet(0xC, 1, 48)
q[0x2C:0x30] = struct.pack('<I', QUEST)
a.sendall(q)
if until(a, '0C02')[0x2C] != 0:
    raise SystemExit('the leader could not start the mission')
seen = until_seen(b, '1015')
if '1020' not in seen:
    raise SystemExit('B got the mission without 1020 first: %s' % seen)
print('A started Unsafe Passage at the counter; B, at the same counter, was given the mission too')
walk_in(a)
until(b, '0236')                             # B presses nothing: the server takes B in with the leader, as B's counter only waits (8238BDA8)
time.sleep(0.5)
text = log_since(mark)
if 'player 1 of 2' not in text or 'goes with PARTYA' not in text or 'was taken into' not in text:
    raise SystemExit('both should share one copy of the mission:\n' + '\n'.join(l for l in text.splitlines() if 'INFO' in l))
print('A walked in and B, at the counter, was taken in with A: one copy, B is player 1 of 2')
mark = os.path.getsize(LOG)
a.sendall(packet(8, 0x14, 44))               # the leader's game says its block loaded (0814) and then 0808; a member's game sends 0808 alone (822079B8)
until(a, '1202')
a.sendall(packet(8, 8, 48))
b.sendall(packet(8, 8, 48))
seen = until_seen(b, '1202')
if '0A06' not in seen:
    raise SystemExit("B got the block's object states but not its bag ids: %s" % seen)
time.sleep(0.5)
if log_since(mark).count('<- 1202') != 2:
    raise SystemExit('each player should get the object states once: %d' % log_since(mark).count('<- 1202'))
print("B's load, ended with 0808 alone, got the block's object states (1202) and bag ids, so B's enemies wake; A got them once")
mark = os.path.getsize(LOG)
q = packet(8, 7, 60)                         # B's game asking to go in as well changes nothing
q[0x2C:0x30] = struct.pack('<I', QUEST)
q[0x30:0x38] = bytes([0xFF] * 8)
b.sendall(q)
time.sleep(0.5)
if 'entered Unsafe Passage' in log_since(mark):
    raise SystemExit('B asking to go in after being taken in loaded the block again')
print("B's own request to go in, once inside, is ignored")

b.sendall(packet(0xC, 0x0E, 44))             # B abandons, goes back to the counter while A is still inside, and is taken in again
until(b, '0236')
to_counter(b)
until_seen(b, '1015')
mark = os.path.getsize(LOG)
until(b, '0236')
time.sleep(0.3)
if 'player 1 of 2' not in log_since(mark):
    raise SystemExit('B, back at the counter, did not rejoin A in the mission')

b.sendall(packet(0xC, 0x0E, 44))             # and once more, B leaves the counter before being taken in: nothing of the mission is kept
until(b, '0236')
to_counter(b)
until_seen(b, '1015')
print('B left the mission, came back to the counter while A was inside, was given the mission and rejoined A')
until(b, '0236')                             # taken in again; then both go through the last door into the Transfer Terminal together


def warp(g, quest, zone, mp, entry):
    q = packet(8, 7, 60)
    q[0x2C:0x30] = struct.pack('<I', quest)
    q[0x30:0x36] = struct.pack('<HHH', zone, mp, entry)
    g.sendall(q)
    return until_seen(g, '0236')


mark = os.path.getsize(LOG)
warp(a, 1100000, 9, 9001, 0)                 # block 3's red door leaves the mission for the Transfer Terminal, a city lobby: each finishes there
warp(b, 1100000, 9, 9001, 0)
a.sendall(packet(8, 0x15, 44))
a.sendall(packet(8, 8, 48))
b.sendall(packet(8, 8, 48))
time.sleep(0.8)
seen_log = log_since(mark)
a_port = ':%d <- 0A0' % a.getsockname()[1]      # A loaded block 1 with its bag; B came back by the counter and never said a block loaded, so B's first bag comes here
if a_port + '6' in seen_log or a_port + 'A' in seen_log:
    raise SystemExit('the mission end sent A the bag again although its game holds it (a second copy, 0.6.93)')
if seen_log.count('through its last door') != 2:
    raise SystemExit('both should finish through the red door:' + chr(10) + chr(10).join(l for l in seen_log.splitlines() if 'INFO' in l))
if '<- 1202' in seen_log:
    raise SystemExit('a game in the Transfer Terminal was sent the object states (1202)')
if 'entered Transfer Terminal as player 1 of 2' not in seen_log:
    raise SystemExit('the two should share the Transfer Terminal lobby')
print('both through the red door: mission finished, together in the Transfer Terminal lobby')
mark = os.path.getsize(LOG)
for g, gid in ((a, a_gid), (b, b_gid)):
    q = packet(5, 3, 0x70)
    q[0x2C:0x30] = struct.pack('<I', gid)        # a step names its mover at +0x2C; any other id is the partner mag's step (0.6.234), added 2026-12-22
    q[0x44:0x50] = struct.pack('<fff', 0, 0, -560)
    g.sendall(q)
    until_seen(g, '021B')                    # the exit's trip: the game answers 021C
    g.sendall(packet(2, 0x1C, 44))
    until_seen(g, '0236')
time.sleep(0.3)
if log_since(mark).count('entered Guardians Colony') != 2:
    raise SystemExit('both should walk out of the terminal to the Colony')
print('both walked out of the Terminal to the Colony, still a party')
b.close()
pa = until(a, '1005')
if party(pa)[2] != [('PARTYA', 0)]:
    raise SystemExit('after B logged off A has %s' % party(pa)[2])
print('B joined again and logged off; A is a party of one')
a.close()
print('party ok')
