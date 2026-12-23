"""A fake player through a mission's random layouts (added 2026-12-23): on a practice server started with PSU_TEST_MISSIONS (tools/mission_layouts.py test)
and PSU_TEST_LAYOUT=<k>, plays the mission from its counter to its way out, block by block: the enemy file the game gets must hold exactly the enemies of
layout k where the block has one and the mission's own elsewhere, every one of them goes down, block 1 is the same when walked back into, and the last
fight clears the mission. Without PSU_TEST_LAYOUT it only prints which layout each block got. Dev tool, never shipped.
usage: python -I tools/layoutbot.py <account json holding a character> <PSU_TEST_MISSIONS file> <mission[;mission ...]> [rank, C by default] [host]"""
import base64, json, os, socket, struct, subprocess, sys, time

if ';' in sys.argv[3]:           # several missions on one server, one after another
    sys.exit(max([subprocess.call([sys.executable, '-I', '-X', 'utf8', __file__] + sys.argv[1:3] + [n] + sys.argv[4:]) for n in sys.argv[3].split(';')]))

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import nbl                      # noqa: E402

SRC, FILE, NAME = sys.argv[1:4]
RANK = sys.argv[4] if len(sys.argv) > 4 else 'C'
HOST = sys.argv[5] if len(sys.argv) > 5 else '127.0.0.1'
FORCED = os.environ.get('PSU_TEST_LAYOUT', '')
XUID = 'feedfacecafe%04x' % (int(time.time() * 10) & 0xFFFF)
SHEETS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets')
rows_of = lambda f: json.load(open(os.path.join(SHEETS, f + '.json'), encoding='utf-8'))['rows']
doc = json.load(open(FILE, encoding='utf-8'))
mission = next(m for m in doc['lists']['Missions'] if m['_id'] == NAME)
part = lambda p: doc['lists'][NAME + ' - ' + p]
QUEST = mission['quest'] + ['C', 'B', 'A', 'S', 'S2'].index(RANK)
row_of = {r['id']: r['row'] for r in rows_of('enemies')}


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


cmd = lambda p: '%02X%02X' % (p[4], p[5])
seen = []


def packet(cat, sub, size, chan=2):
    p = bytearray(size)
    p[0:4] = struct.pack('<I', size)
    p[4], p[5], p[6] = cat, sub, chan
    return p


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
            until(g, '')
    except socket.timeout:
        pass
    finally:
        g.settimeout(8)


def login():
    global GID
    block = bytearray(base64.b64decode(json.load(open(SRC, encoding='utf-8'))['Characters'][0]['Block']))
    block[:0x40] = 'LAYOUTBOT'.encode('utf-16-le').ljust(0x40, b'\0')
    s = socket.create_connection((HOST, int(os.environ.get('PSU_LOGIN_PORT', 12020))), 5)
    recv_packet(s)
    q = packet(2, 0x19, 100)
    q[0x2C:0x2C + 17] = ('X' + XUID).encode()
    s.sendall(q)
    GID, key = struct.unpack('<II', recv_packet(s)[0x2C:0x34])
    s.close()
    g = socket.create_connection((HOST, int(os.environ.get('PSU_GAME_PORT', 12061))), 5)
    g.settimeout(8)
    recv_packet(g)
    q = packet(2, 0x0D, 60)
    q[0x2C:0x34] = struct.pack('<II', GID, key)
    g.sendall(q)
    recv_packet(g)
    q = packet(0x0D, 2, 324)
    q[0x30:0x144] = block
    g.sendall(q)
    g.sendall(packet(2, 0x0B, 52))
    until(g, '0A0A')
    g.sendall(packet(2, 0x1C, 44))
    until(g, '0236')
    g.sendall(packet(8, 0x15, 44))
    return g


def enemies_in(zone_file):
    """The groups of the 020F's enemy file: [(gateway size, [[(row, count) ...] a wave])], and its name."""
    a = nbl.part(bytes(zone_file[52:]))
    f = next((x for x in a['files'] if x['name'].startswith('enemy')), None)
    if f is None:
        return None, []
    d = bytes(a['body'][f['pos']:f['pos'] + f['size']])
    p = lambda o: struct.unpack('>I', d[o:o + 4])[0] - f['pos'] if any(x == f['pos'] + o for x in a['ptrs']) else None
    root = struct.unpack('>I', d[8:12])[0]
    base = 0 if p(root) is not None else 0
    gp, n = p(root) + base, struct.unpack('>I', d[root + 4:root + 8])[0]
    out = []
    for i in range(n):
        lists, count = p(gp + 0x18 * i + 0x10), struct.unpack('>H', d[gp + 0x18 * i + 0x14:gp + 0x18 * i + 0x16])[0]
        waves = []
        for w in range(count):
            at, m = p(lists + 8 * w), struct.unpack('>H', d[lists + 8 * w + 4:lists + 8 * w + 6])[0]
            waves.append([(struct.unpack('>H', d[at + 0x24 * e:at + 0x24 * e + 2])[0], struct.unpack('>H', d[at + 0x24 * e + 0x10:at + 0x24 * e + 0x12])[0]) for e in range(m)])
        out.append(waves)
    return f['name'], out


def wanted(n, k):
    """Block n's groups in layout k, as the saved lists have them."""
    held = {}
    for row in part('Layouts'):
        if row['layout'] == k:
            for b in row['blocks']:
                if b['block'] == n:
                    held = {x['id']: x for x in b['groups']}
    out = []
    for e in sorted((e for e in part('Enemies') if e['block'] == n), key=lambda e: e['_id']):
        e = dict(e, **held.get(e['_id'], {}))
        out.append([[(row_of[x['enemy']], x['count']) for x in w['enemies']] for w in e['waves']])
    return out


def names(groups):
    by = {}
    for r in row_of:
        by.setdefault(row_of[r], r)
    return ', '.join('+'.join('%s x%d' % (by.get(r, r), c) for w in g for r, c in w) for g in groups)


def hit(target):
    q = packet(0xE, 0, 136)
    q[0x2C:0x30] = struct.pack('<I', 1)
    q[0x38 + 0xC:0x38 + 0x18] = struct.pack('<III', 0, target, 0)
    q[0x38 + 0x2C:0x38 + 0x38] = struct.pack('<fff', 160, 0, 1000)
    g.sendall(q)
    return struct.unpack('<I', until(g, '0E07')[0x64:0x68])[0]


def enter(n, entry=0):
    b = blocks[n - 1]
    q = packet(8, 7, 60)
    q[0x2C:0x30] = struct.pack('<I', QUEST)
    q[0x30:0x36] = struct.pack('<HHH', *((0xFFFF,) * 3 if entry is None else (n - 1, int(b['map'][8:12]), entry)))
    g.sendall(q)
    until(g, '0236')
    zone_file = next(p for p in reversed(seen) if cmd(p) == '020F')
    if '--dump' in sys.argv:
        open('zone%d.bin' % n, 'wb').write(zone_file)
    g.sendall(packet(8, 0x14, 44))
    until(g, '1202')
    name, got = enemies_in(zone_file)
    layouts = sorted({r['layout'] for r in part('Layouts') for x in r['blocks'] if x['block'] == n})
    fits = [k for k in [0] + layouts if wanted(n, k) == got]
    want = int(FORCED) if FORCED and int(FORCED) in layouts else 0
    if not fits or (FORCED and want not in fits):
        raise SystemExit('block %d: %s holds\n  %s\nwanted r%d\n  %s' % (n, name, names(got), want, names(wanted(n, want))))
    print('block %d (%s) plays layout r%d: %s' % (n, b['map'], want if FORCED else fits[0], names(got)))
    return got


blocks = sorted(part('Blocks'), key=lambda b: b['block'])
moved = {c['counter']: c.get('moved_to') for c in rows_of('counters')}
number = mission['counter'] if moved.get(mission['counter']) is None else moved[mission['counter']]
door = next(d for d in rows_of('doors') if d['counter'] == number)
lobby = next(z for z in rows_of('zones') if z['id'] == door['place'])
g = login()
quiet()
q = packet(8, 0x11, 60)
q[0x2C] = 1
q[0x2E:0x38] = struct.pack('<HHHI', lobby['zone'], lobby['map'], door['entry'], number)
g.sendall(q)
until(g, '0236')
g.sendall(packet(8, 0x15, 44))
g.sendall(packet(0xC, 5, 48))
until(g, '0C06')
q = packet(0xC, 1, 48)
q[0x2C:0x30] = struct.pack('<I', QUEST)
g.sendall(q)
if until(g, '0C02')[0x2C]:
    raise SystemExit('the counter refused the mission')
last = max(e['block'] for e in part('Enemies'))
first = None
for n in range(1, len(blocks) + 1):
    got = enter(n, None if n == 1 else 0)
    first = first or got
    if n == 2:
        if enter(1, 1) != first:
            raise SystemExit('block 1 changed its layout when walked back into')
        enter(2)
    at, down = 0, 0
    for i, waves in enumerate(got):
        count = sum(c for w in waves for _, c in w)
        most = max(sum(c for _, c in w) for w in waves)
        for e in range(count):
            for _ in range(6000):
                if hit(0x400 + at + e + 1) & 0x20000:
                    down += 1
                    break
            else:
                raise SystemExit('block %d: enemy %d of group %d would not go down' % (n, e + 1, i + 1))
        at += 30 if (count if len(waves) > 1 else most) > 9 else 10
    quiet()
    clear = any(cmd(p) == '0C09' for p in seen)
    print('  %d enemies down%s' % (down, ', mission cleared' if clear else ''))
    if clear != (n >= last):
        raise SystemExit('the mission %s in block %d' % ('cleared too early' if clear else 'did not clear', n))
home = next(z for z in rows_of('zones') if z['id'] == mission['finishTo'])
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', home['quest'])
q[0x30:0x36] = struct.pack('<HHH', home['zone'], home['map'], 0)
g.sendall(q)
until(g, '0236')
print('out to', home['name'])
print('PASS', NAME, RANK, 'layout', FORCED or 'as rolled')
