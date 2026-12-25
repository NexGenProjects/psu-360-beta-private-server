"""A fake player that buys the three room tickets (tools/room_ticket.py: Room Upgrade Ticket 0B021B00, Open Shop 0B021900, Close Shop 0B021A00) against a
running server (added 2026-12-25): walks to the Synthesis Room's decor side, finds the three last on every counter that sells room goods, in that order and
for the sheet's prices, is refused with 1 Meseta too little, buys all three at each counter, checks the item each answer brings and the Meseta left, sells
one of each back for what the sheet says, asks for three at once, logs in again and finds them in the bag, puts them in the mag's storage and takes them
out, and tries them as room decorations. Using them is the room's own test. It edits its own account file between logins, so it wants a test server with
json storage: MELTY_NET_DIR its data folder, PSU_LOGIN_PORT and PSU_GAME_PORT its ports.
usage: python -B -X utf8 tools/roomticketbot.py <account json holding a character> [host]"""
import base64, collections, json, os, re, socket, struct, sys, time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = sys.argv[1]
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
XUID, NAME = 'feedfacecafe0b19', 'TICKETBOT'
TICKETS = ['0b021b00', '0b021900', '0b021a00']      # in the counters' order
PATH = os.path.join(os.environ['MELTY_NET_DIR'], 'accounts', XUID + '.json')
GID = 0
rows = lambda n: json.load(open(os.path.join(ROOT, 'sheets', n), encoding='utf-8'))['rows']
ITEMS = rows('shop_items.json')
COUNTERS = {r['id']: r for r in rows('shops.json')}
SELLERS = [COUNTERS[c] for c in dict.fromkeys(r['counter'] for r in ITEMS if r['item'].lower().startswith('0b01'))]
WORTH = {r['item']: r for r in rows('item_values.json') if r['item'] in TICKETS}
NAMES = {r['item']: r['name'] for r in rows('item_catalog.json') if r['item'] in TICKETS}
PRICE = {c: WORTH[c]['price'] for c in TICKETS}
u32 = lambda p, a: struct.unpack('<I', p[a:a + 4])[0]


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
    return head + recv_exact(s, struct.unpack('<I', head[:4])[0] - 8)


def cmd(p): return '%02X%02X' % (p[4], p[5])


def packet(cat, sub, size, chan=2):
    p = bytearray(size)
    p[0:4] = struct.pack('<I', size)
    p[4], p[5], p[6] = cat, sub, chan
    return p


def until(s, want, never=()):
    while True:
        p = recv_packet(s)
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) in never:
            raise SystemExit('%s came before %s' % (cmd(p), want))
        if cmd(p) == want:
            return p


def quiet(s, seconds=0.7):
    """What comes in the next moment without asking for anything: [packets]."""
    s.settimeout(seconds)
    got = []
    try:
        while True:
            got.append(recv_packet(s))
    except socket.timeout:
        pass
    s.settimeout(10)
    return got


def enter(s, room=False):
    """Loads the place the server sends; a room stops at the loaded map (0236), so the caller sees what comes after."""
    s.sendall(packet(2, 0x1C, 44))
    zone = {}
    while '0236' not in zone:
        p = recv_packet(s)
        zone[cmd(p)] = p
    s.sendall(packet(8, 0x15, 44))
    while not room and '0A06' not in zone:
        p = recv_packet(s)
        zone[cmd(p)] = p
    return zone


def map_of(zone): return u32(zone['0205'], 0x34)


def walk(s, x, y, z):
    p = packet(5, 3, 0x70)
    p[0x2C:0x30] = struct.pack('<I', GID)
    p[0x44:0x50] = struct.pack('<fff', x, y, z)
    s.sendall(p)


def say(s, text):
    t = (text + '\0').encode('utf-16-le')
    c = packet(3, 4, (0x44 + len(t) + 3) & ~3)
    c[0x3F] = len(t) // 2
    c[0x44:0x44 + len(t)] = t
    s.sendall(c)


def login(create=False):
    global GID
    s = socket.create_connection((HOST, int(os.environ.get('PSU_LOGIN_PORT', 12020))), 5)
    recv_packet(s)
    q = packet(2, 0x19, 100)
    q[0x2C:0x2C + 17] = ('X' + XUID).encode()
    s.sendall(q)
    GID, key = struct.unpack('<II', recv_packet(s)[0x2C:0x34])
    s.close()
    g = socket.create_connection((HOST, int(os.environ.get('PSU_GAME_PORT', 12061))), 5)
    g.settimeout(10)
    recv_packet(g)
    q = packet(2, 0x0D, 60)
    q[0x2C:0x34] = struct.pack('<II', GID, key)
    g.sendall(q)
    recv_packet(g)
    if create:
        block = bytearray(base64.b64decode(json.load(open(SRC, encoding='utf-8-sig'))['Characters'][0]['Block']))
        block[:0x40] = NAME.encode('utf-16-le').ljust(0x40, b'\0')
        q = packet(0x0D, 2, 324)
        q[0x30:0x144] = block
        g.sendall(q)
    g.sendall(packet(2, 0x0B, 52))      # +49 0: starts in Your Room
    recv_packet(g)
    recv_packet(g)
    return g


def saved():
    """The character as the server's account file has it, once its next write (every 3 s) is through."""
    time.sleep(3.6)
    return next(c for c in json.loads(open(PATH, encoding='utf-8-sig').read())['Characters'] if c['Name'] == NAME)


def money(amount):
    """Meseta written into the account file while nobody is logged in (as text: the server's dates don't survive json)."""
    time.sleep(4)
    t = open(PATH, encoding='utf-8-sig').read()
    assert re.search(r'"Meseta":\d+', t)
    open(PATH, 'w', encoding='utf-8').write(re.sub(r'"Meseta":\d+', '"Meseta":%d' % amount, t))


def to_shops(g):
    """/colony, up the stairs to 2F, the full game's decor door of the Synthesis Room."""
    say(g, '/colony')
    until(g, '021B')
    enter(g)
    for x, y, z in ((192, 34.7, -520), (203, 80, -925)):
        walk(g, x, y, z)
        until(g, '021B')
        zone = enter(g)
    return zone


def shop(g, kind, param, count=0):
    q = packet(1, 0x0A, 0x3C)
    q[0x34], q[0x36], q[0x37] = kind, count, count if kind != 4 else 0
    q[0x38:0x3C] = struct.pack('<I', param)
    g.sendall(q)
    return until(g, '010A')


def open_shop(g, row):
    """The counter's list, its last three items checked against the sheets: {ticket: place in the list}."""
    t = packet(0x1A, 1, 0x40)
    t[0x30:0x34] = struct.pack('<I', row['shop'])
    g.sendall(t)
    until(g, '1A02')
    p = shop(g, 1, row['shop'])
    n = p[0x36]
    at = lambda k: 0x3C + k * 0x4C
    codes = [p[at(k) + 0x30:at(k) + 0x34].hex() for k in range(n)]
    assert codes[-3:] == TICKETS and not set(codes[:-3]) & set(TICKETS), ('the tickets are not the last three', row['id'], codes[-5:])
    for k, c in enumerate(TICKETS, n - 3):
        name, price = p[at(k):at(k) + 0x2E].decode('utf-16-le').split('\0')[0], u32(p, at(k) + 0x34)
        assert (name, price) == (NAMES[c], PRICE[c]), (row['id'], name, price)
    return {c: n - 3 + i for i, c in enumerate(TICKETS)}


def close(g, row):
    q = packet(1, 0x0A, 0x3C)
    q[0x34] = 5
    q[0x38:0x3C] = struct.pack('<I', row['shop'])
    g.sendall(q)


def meseta(g): return u32(until(g, '0115'), 0x38 + 0x14)


def ask(g, kind, count=0, stored=0):
    q = packet(0x13, 0x0D, 0x44)
    q[0x30:0x3C] = struct.pack('<III', kind, count, stored)
    g.sendall(q)


def store(g, item, code):
    """A bag item into the mag (C2S 130F kind 0, TMyRoomMenuItemStockLeave)."""
    q = packet(0x13, 0x0F, 0x68)
    q[0x30:0x34] = struct.pack('<HH', 0, 1)
    q[0x40:0x48] = struct.pack('<II', GID, item)
    q[0x48:0x54] = struct.pack('<I', item) + bytes.fromhex(code) + struct.pack('<I', 1)
    g.sendall(q)


def held(c, where='Items'): return sorted('%08x' % (i['Code'] & 0xFFFFFFFF) for i in c.get(where, []) if '%08x' % (i['Code'] & 0xFFFFFFFF) in TICKETS)
def bag_ids(c): return {i['Id'] & 0xFFFFFFFF: '%08x' % (i['Code'] & 0xFFFFFFFF) for i in c['Items'] if '%08x' % (i['Code'] & 0xFFFFFFFF) in TICKETS}


g = login(create=True)
enter(g)
g.close()

# 1 Meseta too little: for each ticket at each counter
for money_, refused in ((min(PRICE.values()) - 1, TICKETS), (max(PRICE.values()) - 1, TICKETS[:1])):
    money(money_)
    g = login()
    enter(g)
    to_shops(g)
    for row in SELLERS:
        at = open_shop(g, row)
        for c in refused:
            p = shop(g, 2, at[c], 1)
            assert p[0x34] == 2 and p[0x35] & 1, (c, 'bought with', money_)
        print('%s: with %d Meseta refused: %s' % (row['id'], money_, ', '.join(NAMES[c] for c in refused)))
        close(g, row)
    g.close()
assert not held(saved()), 'a refused ticket is in the bag'

have = (len(SELLERS) + 3) * sum(PRICE.values())
money(have)
g = login()
enter(g)
to_shops(g)
ids = []
for row in SELLERS:
    at = open_shop(g, row)
    for c in TICKETS:
        p = shop(g, 2, at[c], 1)
        assert p[0x34] == 2 and not p[0x35] & 1, ('buying refused', row['id'], c)
        assert p[0x40:0x44].hex() == c and u32(p, 0x3C + 0x20 + 0x30) == WORTH[c]['sell'], ('the bought item', p[0x3C:0x5C].hex(), u32(p, 0x3C + 0x20 + 0x30))
        ids.append((u32(p, 0x3C), c))
        have -= PRICE[c]
        now = meseta(g)
        assert now == have, (now, have)
        print('%s: %s, item %d of %d, bought for %d, Meseta %d' % (row['id'], NAMES[c], at[c] + 1, max(at.values()) + 1, PRICE[c], now))
    close(g, row)
assert len({i for i, _ in ids}) == len(ids), 'tickets in one slot'
for item, c in ids[:3]:
    p = shop(g, 4, item, 1)
    now = meseta(g)
    assert p[0x34] == 4 and not p[0x35] & 3 and now - have == WORTH[c]['sell'] < PRICE[c], (c, p[0x34], p[0x35], now - have)
    print('%s sold back for %d of %d, Meseta %d' % (NAMES[c], now - have, PRICE[c], now))
    have = now
row = SELLERS[0]
at = open_shop(g, row)
p = shop(g, 2, at[TICKETS[1]], 3)
three = not p[0x35] & 1
if three:
    now = meseta(g)
    assert have - now in (PRICE[TICKETS[1]], 3 * PRICE[TICKETS[1]]), (have, now)
    many = (have - now) // PRICE[TICKETS[1]]
    have = now
else:
    many = 0
close(g, row)
g.close()
c = saved()
assert held(c) == sorted(TICKETS * (len(SELLERS) - 1) + [TICKETS[1]] * many) and c['Meseta'] == have, (held(c), many, c['Meseta'], have)
assert all(i['Count'] == 1 for i in c['Items'] if (i['Code'] & 0xFFFFFFFF) >> 16 == 0x0B02), 'tickets stacked'
print('three %s at once: %s; saved bag: %s, one a slot, Meseta %d' % (NAMES[TICKETS[1]], 'refused' if not three else '%d came and were paid' % many, held(c), have))

# the mag's storage and the room, with one of each
g = login()
enter(g)
one = {}
for item, code in bag_ids(saved()).items():
    one.setdefault(code, item)
before = held(saved())
for code, item in one.items():
    store(g, item, code)
c = saved()
assert held(c, 'MagStored') == sorted(TICKETS) and held(c) == sorted((collections.Counter(before) - collections.Counter(TICKETS)).elements()), (held(c, 'MagStored'), held(c))
quiet(g)
for _ in TICKETS:
    ask(g, 0, 1, 0)
c = saved()
assert held(c) == before and not held(c, 'MagStored'), (held(c), held(c, 'MagStored'))
print('stored in the mag and taken out again: all three, codes kept')
quiet(g)
taken = []
for slot, (code, item) in enumerate({c_: i for i, c_ in bag_ids(c).items()}.items(), 3):
    q = packet(0x13, 0x0B, 56)
    q[0x30:0x38] = struct.pack('<HHI', slot, 0, item)
    g.sendall(q)
    p = until(g, '130C')
    if struct.unpack('<H', p[0x32:0x34])[0] != 0xFFFF:
        taken.append(NAMES[code])
print('as a decoration:', 'NOT REFUSED (Lobby.PlaceGood needs the 0B01 guard): ' + ', '.join(taken) if taken else 'all refused')
g.close()
print('room ticket ok')
