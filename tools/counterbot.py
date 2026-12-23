"""A fake player at the mission counter against a running server: walks in as the game does after a counter door, reads the background, the pack and the
options exactly the way TQuestBroker does (8230A628), prints the list, and leaves.
With 'play' after the counter number it starts the counter's C rank instead of leaving, walks through each block of its quest and out of the last door.
usage: python -I tools/counterbot.py <account json holding a character> [host] [counter number, 0 by default] [play [rank, C by default]]"""
import base64, json, os, socket, struct, sys

SRC = sys.argv[1]
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
COUNTER = int(sys.argv[3]) if len(sys.argv) > 3 else 0
PLAY = len(sys.argv) > 4 and sys.argv[4] == 'play'
RANK = sys.argv[5] if len(sys.argv) > 5 else 'C'
SHEETS = os.environ.get('COUNTERBOT_SHEETS') or os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets') + os.sep    # importbot.py: the sheets plus the imported missions

MOVED = {c['counter']: c.get('moved_to') for c in json.load(open(SHEETS + 'counters.json', encoding='utf-8'))['rows']}
home = lambda n: n if MOVED.get(n) is None else MOVED[n]      # counters.json moved_to: where a counter's missions list now (added 2026-12-22)
COUNTER = home(COUNTER)
DOOR = next(d for d in json.load(open(SHEETS + 'doors.json', encoding='utf-8'))['rows'] if d['counter'] == COUNTER)
PLACE = next(z for z in json.load(open(SHEETS + 'zones.json', encoding='utf-8'))['rows'] if z['id'] == DOOR['place'])
XUID = 'feedfacecafe0005'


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


def until(s, want):
    seen = []
    while True:
        p = recv_packet(s)
        seen.append(cmd(p))
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return p, seen


class Nbl:
    def __init__(self, b):
        self.b = b
        if b[:4] != b'NMLB':
            raise SystemExit('not an NMLB archive: %r' % b[:8])
        head, count, body = struct.unpack('>III', b[8:20])
        ptr_size = struct.unpack('>I', b[24:28])[0]
        body_at = (head + 0x7FF) & ~0x7FF
        ptr_at = (body_at + body + 0x7FF) & ~0x7FF
        self.files = {}
        for i in range(count):
            e = 0x30 + i * 0x60
            name = b[e + 0x10:e + 0x30].split(b'\0')[0].decode()
            pos, size, pstart, pbytes = struct.unpack('>IIII', b[e + 0x30:e + 0x40])
            data = bytearray(b[body_at + pos:body_at + pos + size])
            self.files[name] = (data, pos)
        self.pointers = [struct.unpack('>I', b[ptr_at + i:ptr_at + i + 4])[0] for i in range(0, ptr_size, 4)]

    def rel(self, name):
        """A rel's fields with pointers read back as offsets from its own start."""
        d, pos = self.files[name]
        if d[:4] != b'NYR\0':
            raise SystemExit(name + ' has no NYR header')
        root = struct.unpack('>I', d[8:12])[0]
        return d, pos, root


def text(b):
    size, groups = struct.unpack('<II', b[:8])
    if size != len(b):
        raise SystemExit('text.bin size %d in a %d-byte file' % (size, len(b)))
    list_at = struct.unpack('<I', b[groups:groups + 4])[0]
    first = struct.unpack('<I', b[list_at:list_at + 4])[0]
    out = []
    for i in range((first - list_at) // 4):
        o = struct.unpack('<I', b[list_at + i * 4:list_at + i * 4 + 4])[0]
        e = o
        while b[e:e + 2] != b'\0\0':
            e += 2
        out.append(bytes(b[o:e]).decode('utf-16-le'))
    return out


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'COUNTERBOT'.encode('utf-16-le').ljust(0x40, b'\0')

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
g.sendall(packet(2, 0x1C, 44))
_, seen = until(g, '0236')
print('lobby loaded:', seen)

q = packet(8, 0x11, 60)
q[0x2C] = 1
q[0x2E:0x38] = struct.pack('<HHHI', PLACE['zone'], PLACE['map'], DOOR['entry'], COUNTER)      # the door's place, its entry and the counter, as the game sends after the door
g.sendall(q)
_, seen = until(g, '0236')
print('counter place loaded:', seen)

q = packet(0x17, 0x10, 48)
g.sendall(q)
p, _ = until(g, '1711')
print('background', p[0x2C])

def read_list():
    """0C05 then 0C0F, as TQuestBroker does: prints the list and returns its rows (title, group name) and the group names."""
    rows, names = [], []
    q = packet(0xC, 5, 48)
    g.sendall(q)
    p, _ = until(g, '0C06')
    ok, n, size = p[0x2C], struct.unpack('<H', p[0x2E:0x30])[0], struct.unpack('<I', p[0x30:0x34])[0]
    options = p[0x34:0x34 + n]
    pack = Nbl(p[0x34 + ((n + 3) & ~3):0x34 + ((n + 3) & ~3) + size])
    print('pack ok', ok, 'options', options.hex(), 'pack bytes', size, 'files', list(pack.files))
    d, pos, root = pack.rel('table.rel')
    groups_ptr, quests_ptr = struct.unpack('>II', d[root + 8:root + 16])
    n_groups, n_quests, t_name, t_desc, cx, cy = struct.unpack('>HHHHHH', d[root + 16:root + 28])
    print('table: %d group(s), %d mission(s), cursor (%d,%d)' % (n_groups, n_quests, cx, cy))
    words = text(pack.files['text.bin'][0])
    print('counter:', repr(words[t_name]), repr(words[t_desc]))
    if n != n_groups + n_quests:
        raise SystemExit('options count %d for %d groups and %d missions' % (n, n_groups, n_quests))
    quests = struct.unpack('>%dI' % n_quests, d[quests_ptr:quests_ptr + 4 * n_quests])
    for g_i in range(n_groups):
        first, count, name, desc = struct.unpack('>HHHH', d[groups_ptr + g_i * 0x20:groups_ptr + g_i * 0x20 + 8])
        print('group', repr(words[name]), 'option', options[g_i])
        names.append(words[name])
        for i in range(first, first + count):
            sub = Nbl(bytes(pack.files['%04d.nbl' % i][0]))
            y, _, r = sub.rel('quest.ynr')
            qid = struct.unpack('>I', y[r + 8:r + 12])[0]
            if qid != quests[i]:
                raise SystemExit('mission %d: table says %d, its file says %d' % (i, quests[i], qid))
            t = text(sub.files['text.bin'][0])
            reward = struct.unpack('>I', y[r + 0x58:r + 0x5C])[0]
            print('  %d option %d %r reward %d rank %d party %d-%d' % (qid, options[n_groups + i], t, reward, y[r + 0x5E], y[r + 0x60], y[r + 0x61]))
            rows.append((t[0], words[name]))

    q = packet(0xC, 0xF, 48)
    g.sendall(q)
    p, _ = until(g, '0C10')
    print('options again', p[0x2C], struct.unpack('<H', p[0x2E:0x30])[0], p[0x30:0x30 + n].hex())
    if p[0x30:0x30 + n] != options:
        raise SystemExit('0C10 differs from 0C06')
    return rows, names



COUNTER_ROW = next(c for c in json.load(open(SHEETS + 'counters.json', encoding='utf-8'))['rows'] if c['counter'] == COUNTER)
ALL = [r for r in json.load(open(SHEETS + 'missions.json', encoding='utf-8'))['rows'] if home(r['counter']) == home(COUNTER_ROW['missions_from']) and r['city'] == COUNTER_ROW['city']]
NAMES = list(dict.fromkeys(r['group'] for r in ALL))
listed, groups = read_list()
if COUNTER_ROW['list'] == 'missions':
    # the game lists the groups by name first (8238E400, game_patch counter-names-always), then a group's ranks; missions made with the
    # Mission Importer (MongoDB) may add groups of their own (2026-11-14: Fight For Food on the Transfer Terminal's counter 3)
    if [x for x in groups if x in NAMES] != NAMES or not groups:
        raise SystemExit('groups %s, wanted the mission names %s' % (groups, NAMES))
    if groups != NAMES: print('from the Mission Importer:', [x for x in groups if x not in NAMES])
    for name in NAMES:
        want = [r['title'] for r in ALL if r['group'] == name]
        got = [t for t, gname in listed if gname == name]
        if got != want:
            raise SystemExit('%s lists %s, wanted %s' % (name, got, want))
    print('names first:', groups, '- each with its ranks')

if not PLAY:
    g.sendall(packet(8, 0x12, 44))
    zone, seen = until(g, '0236')
    print('left the counter:', seen)
    print('PASS')
    raise SystemExit(0)

rows = [r for r in json.load(open(SHEETS + 'missions.json', encoding='utf-8'))['rows'] if home(r['counter']) == COUNTER]
missions = [r for r in rows if r['rank'] == RANK and r['group'] == os.environ.get('COUNTERBOT_GROUP', r['group'])]

QUEST = missions[0]['quest']
zones = json.load(open(SHEETS + 'zones.json', encoding='utf-8'))['rows']
played = next(r['quest'] for r in rows if r['group'] == missions[0]['group'] and any(z['quest'] == r['quest'] for z in zones))
blocks = [z for z in zones if z['quest'] == played]      # every rank plays the blocks of the one that has them
spawns = json.load(open(SHEETS + 'spawns.json', encoding='utf-8'))['rows']
q = packet(0xC, 1, 48)
q[0x2C:0x30] = struct.pack('<I', QUEST)
g.sendall(q)
p, seen = until(g, '0C02')
if p[0x2C] != 0 or '1015' not in seen:
    raise SystemExit('could not start %s: reply %d, %s' % (missions[0]['title'], p[0x2C], seen))
print('started', missions[0]['title'])


def go(zone, map_id, entry):
    q = packet(8, 7, 60)
    q[0x2C:0x30] = struct.pack('<I', QUEST)
    q[0x30:0x36] = struct.pack('<HHH', zone, map_id, entry)
    g.sendall(q)
    _, seen = until_packets(g, '0236')
    g.sendall(packet(8, 0x14, 44))
    until(g, '1202')
    return seen


def until_packets(s, want):
    got = []
    while True:
        p = recv_packet(s)
        got.append(p)
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return p, got


for i, b in enumerate(blocks):
    seen = go(0xFFFF, 0xFFFF, 0xFFFF) if i == 0 else go(b['zone'], b['map'], 0)
    load = next(p for p in seen if cmd(p) == '0205')
    zone_file = next(p for p in seen if cmd(p) == '020F')
    if os.environ.get('COUNTERBOT_DUMP'):
        open(os.path.join(os.environ['COUNTERBOT_DUMP'], 'zone%d.bin' % i), 'wb').write(zone_file)
        open(os.path.join(os.environ['COUNTERBOT_DUMP'], 'quest%d.bin' % i), 'wb').write(next((p for p in seen if cmd(p) == '020E'), b''))
    if struct.unpack('<II', load[0x30:0x38]) != (b['zone'], b['map']):
        raise SystemExit('block %d loaded zone/map %s' % (i + 1, struct.unpack('<II', load[0x30:0x38])))
    name = b'enemy%02d_%04d_r0.ynr' % (b['zone'], b['map'])
    if name not in zone_file and any(s['place'] == b['id'] for s in spawns):
        raise SystemExit('block %d has no %s' % (i + 1, name.decode()))
    for sp in (sp for sp in spawns if sp['place'] == b['id']):
        tail = bytes([255]) * 4 + bytes(1) + bytes([sp['group']])     # the first switch is the flag of the box a group waits on (fromBox), FFFF for none
        if not any(struct.pack('>f', sp['roam']) + bytes(4) + struct.pack('>H', f) + tail in zone_file for f in [0xFFFF] + list(range(96, 128))):
            raise SystemExit('block %d: spawn %s has no roam %s in its parameters' % (i + 1, sp['id'], sp['roam']))
    print('block %d: zone %d map %d (%s)%s' % (i + 1, b['zone'], b['map'], b['file'], ', its enemy file there' if name in zone_file else ''))
    step = packet(5, 3, 100)                              # a step in the block: the server checks its keys and exits on every step (2026-11-13: a key without its door dropped players)
    step[0x2C:0x30] = struct.pack('<I', gid)              # a step names its mover at +0x2C; any other id is the partner's step (0.6.234), added 2026-12-22
    step[0x44:0x50] = struct.pack('<3f', *b.get('spawn', [0.0, 0.0, 0.0]))
    g.sendall(step)
    # a finish pad (an end door's afterFight, '<door>-pad') stays shut until its fight is down: keybot.py tests it
    for t in (t for t in json.load(open(SHEETS + 'teleporters.json', encoding='utf-8'))['rows'] if t['place'] == b['id'] and t['warp'] and not t['id'].endswith('-pad')):
        if bytes([255, 255, 0, 14]) not in zone_file:           # its record: id FFFF, type 14
            raise SystemExit('block %d has no warp pad object' % (i + 1))
        m = packet(5, 3, 100)                             # stand on the pad, then step on it: the game sends 0F0A type 14 action 0
        m[0x2C:0x30] = struct.pack('<I', gid)             # the mover's own id, added 2026-12-22
        m[0x44:0x50] = struct.pack('<3f', *t['pos'])
        g.sendall(m)
        e = packet(0xF, 0xA, 112)
        e[0x68:0x6A] = struct.pack('<H', 14)
        g.sendall(e)
        got = until_packets(g, '0503')[0]
        if any(abs(a - b) > 0.06 for a, b in zip(struct.unpack('<3f', got[0x44:0x50]), t['to'])) or got[0x34] != 0x10 or got[0x60] != 1:
            raise SystemExit('pad %s sent the player to %s' % (t['id'], struct.unpack('<3f', got[0x44:0x50])))
        if struct.unpack('<III', got[0x50:0x5C]) != (QUEST, b['zone'], b['map']):
            raise SystemExit('pad %s: the move names quest/zone/map %s' % (t['id'], struct.unpack('<III', got[0x50:0x5C])))
        until_packets(g, '1211')
        print('  warp pad %s: moved to %s in the same block, no load' % (t['id'], t['to']))
door = next(d for d in json.load(open(SHEETS + 'block_doors.json', encoding='utf-8'))['rows'] if d['place'] == blocks[-1]['id'] and d['ends'] == 'finish')
home = next(z for z in zones if z['id'] == door['to'])
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', home['quest'])
q[0x30:0x36] = struct.pack('<HHH', home['zone'], home['map'], door['entry'])
g.sendall(q)
_, seen = until(g, '0236')
print('through the last door, back in', home['name'])
print('PASS')
