"""A fake new player at the Type Counter against a running server: makes a fresh character, checks Your Room has the counter's door, walks in,
reads the class list, picks one (class_picks), checks a second pick is refused, leaves and checks the character and bag are sent again with
the class's job and items. Reads the result back from the server's saved account.
By default the character arrives with the class already set, as the patched creation menu sends it (game_patch class-*), and must have its
class's items at once. With 'door' it arrives with no known class (job 9) and picks at the Type Counter instead.
Also checks the bag's class table is weapon_ranks.json's class_rules set (added 2026-12-22).
usage: python -I tools/classbot.py <account json holding a character> [server data folder, else MELTY_NET_DIR] [class id, ranger by default] [door]"""
import base64, json, os, socket, struct, sys, time

SRC = sys.argv[1]
DATA = sys.argv[2] if len(sys.argv) > 2 else os.environ.get('MELTY_NET_DIR', '')     # the runbot scripts give the data folder as MELTY_NET_DIR (added 2026-12-22)
PICK = sys.argv[3] if len(sys.argv) > 3 else 'ranger'
DOOR_WAY = len(sys.argv) > 4 and sys.argv[4] == 'door'
HOST = '127.0.0.1'
SHEETS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets') + os.sep
load = lambda n: json.load(open(SHEETS + n, encoding='utf-8'))['rows']
COUNTER = next(c for c in load('counters.json') if c.get('list') == 'classes')['counter']
DOOR = next(d for d in load('doors.json') if d['counter'] == COUNTER)
PLACE = next(z for z in load('zones.json') if z['id'] == DOOR['place'])
CLASS = next(r for r in load('class_picks.json') if r['id'] == PICK)
XUID = 'feedfacecafe0c01'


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


LAST = {}      # the last packet of each command (added 2026-12-22: the bag's class table is read from 0A0A)


def until(s, want):
    seen = []
    while True:
        p = recv_packet(s)
        seen.append(cmd(p))
        LAST[cmd(p)] = p
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return p, seen


def chats(s, quiet=1.0):
    """Every chat line that arrives until the server goes quiet."""
    out, s_to = [], s.gettimeout()
    s.settimeout(quiet)
    try:
        while True:
            p = recv_packet(s)
            if cmd(p) == '0304':
                out.append(p[0x44:].decode('utf-16-le', 'ignore').split('\0')[0])
    except socket.timeout:
        pass
    s.settimeout(s_to)
    return out


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'CLASSBOT'.encode('utf-16-le').ljust(0x40, b'\0')
block[0x42] = 9 if DOOR_WAY else CLASS['job']
saved = os.path.join(DATA, 'accounts', XUID + '.json')
if os.path.exists(saved):
    os.remove(saved)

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
print('first place loaded:', seen)


def read_saved(first=False):
    """The saved account after the server's next background write (every SaveWriteSeconds, 3): up to 10 s for the first file, 3.5 s for a
    change; 0.5 s read it before the change, or before the file was there. Added 2026-12-22."""
    was = os.path.getmtime(saved) if os.path.exists(saved) else 0
    end = time.time() + (10 if first or not was else 3.5)
    while time.time() < end and (not os.path.exists(saved) or (not first and os.path.getmtime(saved) == was)):
        time.sleep(0.1)
    time.sleep(0.2)
    for _ in range(20):
        try:
            return json.load(open(saved, encoding='utf-8'))
        except (ValueError, OSError):       # caught mid-write, or while the server swaps the file in
            time.sleep(0.1)
    return json.load(open(saved, encoding='utf-8'))


acct = read_saved(first=True)
c = acct['Characters'][0]


def check_saved():
    c = read_saved()['Characters'][0]
    job = base64.b64decode(c['Block'])[0x42]
    items = [(i['Name'], i['Count']) for i in c['Items']]
    arts = [a['Name'] for a in c.get('Arts', [])]
    print('saved: job', job, 'items', items, 'arts', arts, 'map', c.get('Map'))
    if job != CLASS['job'] or c.get('ClassPending'):
        raise SystemExit('job %d, pending %s' % (job, c.get('ClassPending')))
    for it in CLASS['items']:
        if not any(n == it['name'] and k >= it['count'] for n, k in items):
            raise SystemExit('missing ' + it['name'])
    for a in CLASS['arts']:
        if not any(k['Code'] == int(a, 16) for k in c.get('Arts', [])):
            raise SystemExit('art %s not learned' % a)
    starter = {r['name'] for r in load('starter_gear.json') if r['type'] == 1} - {it['name'] for it in CLASS['items']}
    if any(n in starter for n, _ in items):
        raise SystemExit('the pack weapons should have gone: %s' % items)


def check_class_table():
    """The bag's class table (0A0A +0x22F8, 8 rows of 25 bytes, two classes a byte) must be weapon_ranks.json's rules in use (class_rules), and
    one rule AOTI changed must read AOTI's way or the beta's, as the setting says (added 2026-12-22)."""
    p = LAST.get('0A0A')
    if p is None or p[4:6] != b'\x0a\x0a' or len(p) < 0x22F8 + 200:
        raise SystemExit('no whole 0A0A to read the class table from')
    sheet = json.load(open(SHEETS + 'weapon_ranks.json', encoding='utf-8'))
    key = 'aoti_ranks' if sheet['class_rules'] == 'aoti' else 'ranks'
    sent = {job: [p[0x22F8 + job // 2 * 25 + w] >> (job % 2 * 4) & 15 for w in range(25)] for job in range(16)}
    for r in sheet['rows']:
        if sent[r['job']] != r[key]:
            raise SystemExit('job %d: the bag sent %s, weapon_ranks %s is %s' % (r['job'], sent[r['job']], key, r[key]))
    hunter = next(r for r in sheet['rows'] if r['job'] == 0)
    saber = 9 - 1       # type 9, the Saber: the beta lets a Hunter hold an S-rank one (4), AOTI a B-rank one at most (2)
    print('class table: %s rules, %d classes as the sheet; Hunter Saber rank %d (AOTI %d, beta %d)' % (sheet['class_rules'], len(sheet['rows']), sent[0][saber], hunter['aoti_ranks'][saber], hunter['ranks'][saber]))
    if hunter['aoti_ranks'][saber] == hunter['ranks'][saber] or sent[0][saber] != hunter[key][saber]:
        raise SystemExit('the Hunter Saber rule is not the %s one' % sheet['class_rules'])


check_class_table()
if not DOOR_WAY:
    check_saved()
    print('PASS')
    raise SystemExit(0)
if not c.get('ClassPending'):
    raise SystemExit('a new character should have a class to pick: %s' % {k: c.get(k) for k in ('Name', 'ClassPending')})
if c.get('Map') != PLACE['id']:
    raise SystemExit('a new character should start in %s, not %s' % (PLACE['id'], c.get('Map')))
print('new character in %s, class pending' % c['Map'])

q = packet(8, 0x11, 60)
q[0x2C] = 1
q[0x2E:0x38] = struct.pack('<HHHI', PLACE['zone'], PLACE['map'], DOOR['entry'], COUNTER)
g.sendall(q)
_, seen = until(g, '0236')
print('Type Counter loaded')
g.sendall(packet(0xC, 5, 48))
p, _ = until(g, '0C06')
n = struct.unpack('<H', p[0x2E:0x30])[0]
print('class list options', p[0x34:0x34 + n].hex())
chats(g)

q = packet(0xC, 1, 48)
q[0x2C:0x30] = struct.pack('<I', CLASS['quest'])
g.sendall(q)
p, _ = until(g, '0C02')
said = chats(g)
print('picked %s, reply %d, chat %s' % (CLASS['name'], p[0x2C], said))
if not any(CLASS['name'] in t for t in said):
    raise SystemExit('no chat saying the class was picked')
q = packet(0xC, 1, 48)
q[0x2C:0x30] = struct.pack('<I', CLASS['quest'])
g.sendall(q)
until(g, '0C02')
said = chats(g)
if not any('already' in t for t in said):
    raise SystemExit('a second pick was not refused: %s' % said)
print('second pick refused')

g.sendall(packet(8, 0x12, 44))
_, seen = until(g, '0236')
print('left the counter:', seen)
if '0A0A' not in seen:
    raise SystemExit('the bag was not sent again on leaving')

check_saved()
print('PASS')
