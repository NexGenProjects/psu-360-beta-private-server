"""A fake player through a mission's keys (2026-11-14, Fight For Food: four keys to one door): starts the mission, defeats each fight of a block,
checks its key comes out, takes it, and that the door opens only once every piece of its key is taken. Reads the mission from the dev/Missions.json
the server wrote as it started. Dev tool, never shipped.
usage: python -I tools/keybot.py <account json holding a character> <dev folder> <mission name> [host]"""
import base64, json, os, socket, struct, sys, time

SRC, DEV, NAME = sys.argv[1], sys.argv[2], sys.argv[3]
HOST = sys.argv[4] if len(sys.argv) > 4 else '127.0.0.1'
XUID = 'feedfacecafe%04x' % (int(time.time()) & 0xFFFF)
mission = next(m for m in json.load(open(os.path.join(DEV, 'Missions.json'), encoding='utf-8'))['missions'] if m['name'] == NAME)
QUEST = mission['quest']


def recv_exact(s, n):
    b = b''
    while len(b) < n:
        c = s.recv(n - len(b))
        if not c:
            raise SystemExit('connection closed')
        b += c
    return b


def recv_packet(s):
    built, have = None, 0
    while True:
        head = recv_exact(s, 8)
        p = head + recv_exact(s, struct.unpack('<I', head[:4])[0] - 8)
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


seen = []


def until(s, want):
    while True:
        p = recv_packet(s)
        seen.append(p)
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return p


def quiet(wait=0.4):
    g.settimeout(wait)
    try:
        while True:
            p = recv_packet(g)
            seen.append(p)
            if cmd(p) == '022D':
                g.sendall(packet(2, 0x2E, 60))
    except socket.timeout:
        pass
    finally:
        g.settimeout(5)


def login(block):
    s = socket.create_connection((HOST, int(os.environ.get('PSU_LOGIN_PORT', 12020))), 5)
    recv_packet(s)
    q = packet(2, 0x19, 100)
    q[0x2C:0x2C + 17] = ('X' + XUID).encode()
    s.sendall(q)
    p = recv_packet(s)
    gid, key = struct.unpack('<II', p[0x2C:0x34])
    global GID
    GID = gid           # walk() names this player's steps by it, added 2026-12-22
    s.close()
    g = socket.create_connection((HOST, int(os.environ.get('PSU_GAME_PORT', 12061))), 5)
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
    until(g, '0A0A')
    g.sendall(packet(2, 0x1C, 44))
    return g


def hit(target):
    q = packet(0xE, 0, 136)
    q[0x2C:0x30] = struct.pack('<I', 1)
    q[0x38 + 0xC:0x38 + 0x18] = struct.pack('<III', 0, target, 0)
    q[0x38 + 0x2C:0x38 + 0x38] = struct.pack('<fff', 160, 0, 1000)
    g.sendall(q)
    p = until(g, '0E07')
    return struct.unpack('<I', p[0x30 + 0x34:0x30 + 0x38])[0]


def flag_set(flag, since=0):
    return any(cmd(p) == '1205' and struct.unpack('<II', p[0x2C:0x34]) == (flag, 0) for p in seen[since:])


def walk(x, z):
    q = packet(5, 3, 0x70)
    q[0x2C:0x30] = struct.pack('<I', GID)         # a step names its mover at +0x2C; any other id is the partner's step (0.6.234), added 2026-12-22
    q[0x44:0x50] = struct.pack('<fff', x, 0, z)
    g.sendall(q)
    quiet(0.2)


def enter(zone, map_id, entry):
    q = packet(8, 7, 60)
    q[0x2C:0x30] = struct.pack('<I', QUEST)
    q[0x30:0x36] = struct.pack('<HHH', zone, map_id, entry)
    g.sendall(q)
    until(g, '0236')
    zone_file = next(p for p in reversed(seen) if cmd(p) == '020F')
    g.sendall(packet(8, 0x14, 44))
    until(g, '1202')
    return zone_file


# the game's key table (8203C250): kind -> pieces, icon flag, piece flags, door flag
def pieces_of(kind): return 1 if kind < 5 else 2 if kind < 9 else 4
def piece_flag(kind, piece): return 0xD6 + kind if kind < 5 else 0xDB + (kind - 5) * 2 + piece if kind < 9 else 0xE3 + (kind - 9) * 4 + piece
def kind_for(number, count): return number if count == 1 else 5 + number if count == 2 else 9 + number


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'KEYBOT'.encode('utf-16-le').ljust(0x40, b'\0')
g = login(block)
until(g, '0236')
g.sendall(packet(8, 0x15, 44))
quiet()
SHEETS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets')
door = next(d for d in json.load(open(os.path.join(SHEETS, 'doors.json'), encoding='utf-8'))['rows'] if d['counter'] == next((c['moved_to'] for c in json.load(open(os.path.join(SHEETS, 'counters.json'), encoding='utf-8'))['rows'] if c['counter'] == mission['counter'] and c.get('moved_to') is not None), mission['counter']))
lobby = next(z for z in json.load(open(os.path.join(SHEETS, 'zones.json'), encoding='utf-8'))['rows'] if z['id'] == door['place'])
q = packet(8, 0x11, 60)                     # the mission's counter door (4F's for counter 0, the Transfer Terminal's for 3)
q[0x2C] = 1
q[0x2E:0x38] = struct.pack('<HHHI', lobby['zone'], lobby['map'], door['entry'], door['counter'])
g.sendall(q)
until(g, '0236')
g.sendall(packet(8, 0x15, 44))
g.sendall(packet(0xC, 5, 48))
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
until(g, '0236')
first_zone = next(p for p in reversed(seen) if cmd(p) == '020F')
g.sendall(packet(8, 0x14, 44))
until(g, '1202')
print('in', mission['blocks'][0]['title'])

keyed_blocks = [b for b in mission['blocks'] if any(k['place'] == b['place'] for k in mission['keys'])]
for bi, b in enumerate(mission['blocks']):
    if b not in keyed_blocks:
        continue
    zone_file = first_zone if bi == 0 else enter(b['zone'], b['mapId'], 0)
    groups = [e for e in mission['enemies'] if e['place'] == b['place']]
    keys = [k for k in mission['keys'] if k['place'] == b['place']]
    doors = [d for d in mission['doors'] if d['place'] == b['place'] and d['kind'] == 'door']
    by_number = {}
    for k in keys:
        by_number.setdefault(k['kind'], []).append(k)
    print('block %d: %d fights, keys %s' % (bi + 1, len(groups), {n: [k['id'] for k in ks] for n, ks in by_number.items()}))
    for number, ks in by_number.items():
        kind = ks[0]['gameKind'] if 'gameKind' in ks[0] else kind_for(number, len(ks))
        ks.sort(key=lambda k: k.get('piece', 0))
        door = next(d for d in doors if d['key'] == number)
        door_flag = 0xF3 + kind
        for piece, k in enumerate(ks):
            body = bytes([kind, piece, 0, 0])
            if body not in zone_file:
                raise SystemExit('%s: no key object of kind %d piece %d in the zone' % (k['id'], kind, piece))
        for piece, k in enumerate(ks):
            gi = next(i for i, e in enumerate(groups) if e['id'] == k['after'])
            count = sum(x['count'] for w in groups[gi]['waves'] for x in w['enemies'])
            for n in range(count):
                for _ in range(200):
                    if hit(0x400 + 10 * gi + n + 1) & 0x20000:
                        break
                else:
                    raise SystemExit('%s: enemy %d of %s would not go down' % (k['id'], n, k['after']))
            quiet()
            show = k['showFlag'] if 'showFlag' in k else (64 + number if len(ks) == 1 else 67 + number * 4 + piece)
            if not flag_set(show):
                raise SystemExit('%s did not come out when %s ended (flag %d)' % (k['id'], k['after'], show))
            if piece == len(ks) - 1 and len(ks) > 1:
                # the last piece by the game's own pickup report, standing a little off it: only that piece goes
                walk(k['at'][0] + 20, k['at'][2])
                before = len(seen)
                e = packet(0xF, 0xA, 112)
                e[0x68:0x6A] = struct.pack('<H', 31)
                e[0x6A] = 20
                g.sendall(e)
                quiet()
                got = [f for f in (piece_flag(kind, p) for p in range(pieces_of(kind))) if flag_set(f, before)]
                if got != [piece_flag(kind, piece)]:
                    raise SystemExit('the pickup report took pieces %s, not just %d' % (got, piece_flag(kind, piece)))
            else:
                walk(*k['at'][0::2])
            if not flag_set(piece_flag(kind, piece)):
                raise SystemExit('taking %s did not set its piece flag %d' % (k['id'], piece_flag(kind, piece)))
            walk(*door['at'][0::2])
            if piece < len(ks) - 1 and flag_set(door_flag):
                raise SystemExit('door %s opened with %d of %d pieces' % (door['id'], piece + 1, len(ks)))
            print('  %s (piece %d of %d) came out after %s and was taken' % (k['id'], piece + 1, len(ks), k['after']))
        if not flag_set(door_flag):
            raise SystemExit('door %s did not open with every piece taken' % door['id'])
        print('  door %s opened (key %d, game kind %d)' % (door['id'], number, kind))
# the last block: every fight down clears the mission (Fight For Food's block 4: one SEED-Vance, 2026-11-14)
last = [b for b in mission['blocks'] if any(e['place'] == b['place'] for e in mission['enemies'])][-1]
enter(last['zone'], last['mapId'], 0)
groups = [e for e in mission['enemies'] if e['place'] == last['place']]
FINISH_PAD_FLAG = 80
pads = [d for d in mission['doors'] if d['place'] == last['place'] and d['kind'] == 'warp' and d['id'].endswith('-pad')]
before_fight = len(seen)
for gi, grp in enumerate(groups):
    if pads and flag_set(FINISH_PAD_FLAG, before_fight):
        raise SystemExit('the finish pad came out before its fight was down')
    n = -1                                  # numbered through the whole group, every wave and kind (a mixed wave hit its first ones twice). Added 2026-12-22.
    for w in grp['waves']:
        for x in w['enemies']:
            for _ in range(x['count']):
                n += 1
                hits = 0
                while not hit(0x400 + 10 * gi + n + 1) & 0x20000:
                    hits += 1
                    if hits > 2000:
                        raise SystemExit('%s would not go down' % x['enemy'])
                print('%s: %s down after %d hits' % (last['title'], x['enemy'], hits + 1))
quiet(1.0)
if not any(cmd(p) == '0C09' for p in seen):
    raise SystemExit('the last block fights are down but the mission did not clear')
print('mission cleared')
if pads:
    # an end door that comes out after a fight (2026-11-14): its pad shows once the fight is down and sends the player into the finish
    pad = pads[0]
    if not flag_set(FINISH_PAD_FLAG, before_fight):
        raise SystemExit('the finish pad did not come out when its fight was down')
    walk(*pad['at'][0::2])
    e = packet(0xF, 0xA, 112)
    e[0x68:0x6A] = struct.pack('<H', 14)
    g.sendall(e)
    got = until(g, '0503')
    to = struct.unpack('<3f', got[0x44:0x50])
    if any(abs(a - b) > 0.5 for a, b in zip(to, pad['arrive'])):
        raise SystemExit('the finish pad sent the player to %s, not %s' % (to, pad['arrive']))
    end = next(d for d in mission['doors'] if d['place'] == last['place'] and d['kind'] == 'end')
    if abs(end['at'][1] - pad['arrive'][1]) > 0.5 or abs(end['at'][0] - pad['arrive'][0]) > 0.5:
        raise SystemExit('the finish pad does not lead into the end door %s' % end['id'])
    print('finish pad %s came out at %s and sent the player into the end door at %s' % (pad['id'], pad['at'], pad['arrive']))
    home = next(z for z in mission['blocks'] if z['place'] == last['place'])
    q = packet(8, 7, 60)                    # what the game sends inside the end door: the finish lobby (counterbot.py does the same)
    q[0x2C:0x30] = struct.pack('<I', 1100000)
    q[0x30:0x36] = struct.pack('<HHH', 3, 4, 0)
    g.sendall(q)
    until(g, '0236')
    print('through the end door: mission finished')
print('PASS')
