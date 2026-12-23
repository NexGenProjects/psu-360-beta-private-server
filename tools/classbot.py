"""A fake new player at the Type Counter against a running server: makes a fresh character, checks Your Room has the counter's door, walks in,
reads the class list, picks one (class_picks), checks a second pick is refused, leaves and checks the character and bag are sent again with
the class's job and items. Reads the result back from the server's saved account.
By default the character arrives with the class already set, as the patched creation menu sends it (game_patch class-*), and must have its
class's items at once. With 'door' it arrives with no known class (job 9) and picks at the Type Counter instead.
Also checks the bag's class table is weapon_ranks.json's class_rules set (added 2026-12-22).
With 'window' (added 2026-12-22, for AOTI's classes 10-14) it arrives as a Hunter, opens the type change window (0110 kind 2), checks every
class_picks type is listed with its numbers (0113, 1A07), and changes to the class there (0110 kind 3) instead of at the Type Counter.
A class_picks row with needs (added 2026-12-22, AOTI's types' requirements): the window must mark it not pickable and refuse it unless the saved
Hunter has the needed type levels; MELTY_CLASSBOT_NEEDS=met gives it the mission points for them (class_levels.json, levels.json level_rules),
and then the change must go through.
usage: python -I tools/classbot.py <account json holding a character> [server data folder, else MELTY_NET_DIR] [class id, ranger by default] [door | window]
(MELTY_CLASSBOT_PICK and MELTY_CLASSBOT_WAY give the class id and the way when the runner passes only the account)"""
import base64, json, os, socket, struct, sys, time

SRC = sys.argv[1]
DATA = sys.argv[2] if len(sys.argv) > 2 else os.environ.get('MELTY_NET_DIR', '')     # the runbot scripts give the data folder as MELTY_NET_DIR (added 2026-12-22)
PICK = sys.argv[3] if len(sys.argv) > 3 else os.environ.get('MELTY_CLASSBOT_PICK', 'ranger')
WAY = sys.argv[4] if len(sys.argv) > 4 else os.environ.get('MELTY_CLASSBOT_WAY', '')      # 'window': added 2026-12-22
DOOR_WAY = WAY == 'door'
WINDOW_WAY = WAY == 'window'
HOST = '127.0.0.1'
SHEETS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets') + os.sep
load = lambda n: json.load(open(SHEETS + n, encoding='utf-8'))['rows']
COUNTER = next(c for c in load('counters.json') if c.get('list') == 'classes')['counter']
DOOR = next(d for d in load('doors.json') if d['counter'] == COUNTER)
PLACE = next(z for z in load('zones.json') if z['id'] == DOOR['place'])
CLASS = next(r for r in load('class_picks.json') if r['id'] == PICK)
NEEDS_MET = os.environ.get('MELTY_CLASSBOT_NEEDS', '') == 'met'      # added 2026-12-22
RULES = json.load(open(SHEETS + 'levels.json', encoding='utf-8')).get('level_rules', 'beta')
CLASS_LEVELS = [r for r in load('class_levels.json') if RULES == 'aoti' or r['in_beta']]


def points_for(job, level):
    """The mission points that reach a type level (added 2026-12-22)."""
    return next(dict(r, **(r.get('beta', {}) if RULES != 'aoti' else {}))['points'] for r in CLASS_LEVELS if r['job'] == job and r['class_level'] == level)


POINTS = [0] * 16
if NEEDS_MET:
    for n in CLASS.get('needs', []):
        POINTS[n['job']] = max(POINTS[n['job']], points_for(n['job'], n['level']))


def level_of(job):
    return max(r['class_level'] for r in CLASS_LEVELS if r['job'] == job and dict(r, **(r.get('beta', {}) if RULES != 'aoti' else {}))['points'] <= POINTS[job])


def needs_met(row):
    return all(level_of(n['job']) >= n['level'] for n in row.get('needs', []))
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
block[0x42] = 9 if DOOR_WAY else 0 if WINDOW_WAY else CLASS['job']
saved = os.path.join(DATA, 'accounts', XUID + '.json')
if os.path.exists(saved):
    os.remove(saved)
if WINDOW_WAY:      # added 2026-12-22: a saved Hunter with the change price in hand (a new character has no meseta), loaded at login (json storage)
    me = dict(account['Characters'][0], Name='CLASSBOT', Block=base64.b64encode(bytes(block)).decode(), Meseta=5000, Map=account['Characters'][0].get('Map'),
              ClassPoints=POINTS)      # ClassPoints: the needs' type levels when MELTY_CLASSBOT_NEEDS=met (added 2026-12-22)
    os.makedirs(os.path.dirname(saved), exist_ok=True)
    open(saved, 'w', encoding='utf-8').write(json.dumps(dict(account, Xuid=XUID, Characters=[me])).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))      # the server's dates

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
if not WINDOW_WAY:      # the window way keeps its saved character (added 2026-12-22)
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


acct = read_saved(first=not WINDOW_WAY)
c = acct['Characters'][0]


def check_saved():
    c = read_saved()['Characters'][0]
    job = base64.b64decode(c['Block'])[0x42]
    items = [(i['Name'], i['Count']) for i in c['Items']]
    arts = [a['Name'] for a in c.get('Arts', [])]
    print('saved: job', job, 'items', items, 'arts', arts, 'map', c.get('Map'))
    if job != CLASS['job'] or c.get('ClassPending'):
        raise SystemExit('job %d, pending %s' % (job, c.get('ClassPending')))
    for it in [] if WINDOW_WAY else CLASS['items']:      # a type change gives no starter gear (added 2026-12-23)
        if not any(n == it['name'] and k >= it['count'] for n, k in items):
            raise SystemExit('missing ' + it['name'])
    for a in [] if WINDOW_WAY else CLASS['arts']:
        if not any(k['Code'] == int(a, 16) for k in c.get('Arts', [])):
            raise SystemExit('art %s not learned' % a)
    starter = {r['name'] for r in load('starter_gear.json') if r['type'] == 1} - {it['name'] for it in CLASS['items']}
    if not WINDOW_WAY and any(n in starter for n, _ in items):      # a type change keeps the bag (added 2026-12-22: not for the window way)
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


def window_way():
    """added 2026-12-22: the type change window. Opened (kind 2): 0113's row of every class_picks job holds its numbers (pickable, HP, level),
    1A07 lists them; picked (kind 3, arg the job): the chat says so and the saved job is the class's."""
    picks = load('class_picks.json')
    q = packet(1, 0x10, 60)
    q[0x2C:0x30] = struct.pack('<I', gid)
    q[0x34] = 2
    g.sendall(q)
    t, _ = until(g, '0113')
    i, _ = until(g, '1A07')
    table, listed = t[0x34:0x34 + 16 * 0x30], i[0x38:0x38 + 16]
    price, refused = struct.unpack('<II', i[0x30:0x38])
    for r in sorted(picks, key=lambda r: r['job']):
        row = table[r['job'] * 0x30:(r['job'] + 1) * 0x30]
        pickable, hp, level = struct.unpack('<I', row[:4])[0], struct.unpack('<H', row[0x18:0x1A])[0], struct.unpack('<H', row[0x2C:0x2E])[0]
        stats = struct.unpack('<8H', row[0x1C:0x2C])
        print('  window job %2d %-12s listed %d pickable %d HP %d level %d stats %s' % (r['job'], r['name'], listed[r['job']], pickable, hp, level, list(stats)))
        if not listed[r['job']] or not hp or not level:
            raise SystemExit('the window does not list %s with its numbers' % r['name'])
        if bool(pickable) != needs_met(r):      # added 2026-12-22: a type whose needs aren't met is listed but not pickable
            raise SystemExit('%s: pickable %d, but its needs %s are %s' % (r['name'], pickable, r.get('needs'), 'met' if needs_met(r) else 'not met'))
    print('type window: %d types listed, %d meseta, refused %d' % (sum(1 for x in listed if x), price, refused))
    chats(g)
    q = packet(1, 0x10, 60)
    q[0x2C:0x30] = struct.pack('<I', gid)
    q[0x34] = 3
    q[0x38:0x3C] = struct.pack('<I', CLASS['job'])
    g.sendall(q)
    said = chats(g, 2.0)
    print('picked %s in the window, chat %s' % (CLASS['name'], said))
    if not needs_met(CLASS):      # added 2026-12-22: refused, and the character stays a Hunter
        if not any(CLASS['name'] + ' needs ' in x for x in said) or any('You are now a ' in x for x in said):
            raise SystemExit('the window pick should have been refused for its needs: %s' % said)
        return False
    if not any('You are now a ' + CLASS['name'] in x for x in said):
        raise SystemExit('the window pick was not taken: %s' % said)
    return True


if WINDOW_WAY:
    if window_way():
        check_saved()
    else:      # refused for its needs (added 2026-12-22): still the Hunter it came as
        job = base64.b64decode(read_saved()['Characters'][0]['Block'])[0x42]
        print('refused as expected; saved job', job)
        if job != 0:
            raise SystemExit('the refused change still changed the job to %d' % job)
    print('PASS')
    raise SystemExit(0)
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
