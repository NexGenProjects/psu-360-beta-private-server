"""A fake player that walks to Parum's GRM shop against a running server, then at each counter talks to the clerk,
opens the list, buys the cheapest item and sells it back, checking every answer and the Meseta. Then sells part of a
stack, and keeps a bought weapon over a new login (the bag check once threw shop items away). With Dimates: sells some of a stack the
other way (kind 3), drops some and Meseta and checks each drop's answer, picks the drop back up, and sells the rest.
usage: python -I tools/shopbot.py <account json holding a character> [host]"""
import base64, json, os, re, time, socket, struct, sys

SRC = sys.argv[1]
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
XUID = 'feedfacecafe0005'
BLOCK_POS = 0x2C + 0x2C     # the 0201 tail starts at +0x2C, the position sits +0x2C into the block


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
    seen = []
    while True:
        p = recv_packet(s)
        seen.append(cmd(p))
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return p, seen


def enter(s):
    s.sendall(packet(2, 0x1C, 44))
    zone = {}
    while True:
        p = recv_packet(s)
        zone[cmd(p)] = p
        if cmd(p) == '0236':
            s.sendall(packet(8, 0x15, 44))      # the game says the place loaded (0815), and its new player takes the bag
            while cmd(p) != '0A06':
                p = recv_packet(s)
                zone[cmd(p)] = p
            return zone


def where(zone):
    z, m, e = struct.unpack('<III', zone['0205'][0x30:0x3C])
    x, y, z2 = struct.unpack('<fff', zone['0201'][BLOCK_POS:BLOCK_POS + 12])
    return 'zone %d map %d entry %d at (%.0f, %.0f, %.0f)' % (z, m, e, x, y, z2)


def walk(s, x, y, z):
    p = packet(5, 3, 0x70)
    p[0x2C:0x30] = struct.pack('<I', GID)         # a step names its mover at +0x2C; any other id is the partner's step (0.6.234), added 2026-12-22
    p[0x44:0x50] = struct.pack('<fff', x, y, z)
    s.sendall(p)


def trip(s, x, y, z):
    walk(s, x, y, z)
    _, seen = until(s, '021B')
    return where(enter(s))


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'SHOPBOT'.encode('utf-16-le').ljust(0x40, b'\0')



def login(create=True):
    s = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_LOGIN_PORT', 12020))), 5)
    recv_packet(s)
    q = packet(2, 0x19, 100)
    q[0x2C:0x2C + 17] = ('X' + XUID).encode()
    s.sendall(q)
    p = recv_packet(s)
    gid, key = struct.unpack('<II', p[0x2C:0x34])
    global GID
    GID = gid           # walk() names this player's steps by it, added 2026-12-22
    s.close()
    g = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_GAME_PORT', 12061))), 5)
    g.settimeout(5)
    recv_packet(g)
    q = packet(2, 0x0D, 60)
    q[0x2C:0x34] = struct.pack('<II', gid, key)
    g.sendall(q)
    recv_packet(g)
    if create:
        q = packet(0x0D, 2, 324)
        q[0x30:0x144] = block
        g.sendall(q)
    g.sendall(packet(2, 0x0B, 52))
    recv_packet(g)
    recv_packet(g)
    enter(g)
    return g


ACCOUNTS = os.environ.get('PSU_TEST_ACCOUNTS', os.path.expanduser('~/psu-work/countertest/accounts'))


def bag_ids(g):
    # 0.6.93: the server no longer sends the bag again to a game that holds it (each resend added a copy), so the bag is read where the
    # server keeps it, the test server's account file, written at every change
    # saves are written in the background every SaveWriteSeconds (3) since 0.6.3xx, so 0.3 s read the bag before the change: wait for the
    # file's next write, up to 3.5 s. Added 2026-12-22.
    path = os.path.join(ACCOUNTS, XUID + '.json')
    was = os.path.getmtime(path) if os.path.exists(path) else 0
    end = time.time() + 3.5
    while time.time() < end and (not os.path.exists(path) or os.path.getmtime(path) == was):
        time.sleep(0.1)
    time.sleep(0.2)
    for _ in range(20):
        try:
            acct = json.load(open(path, encoding='utf-8'))
            break
        except (ValueError, OSError):       # caught mid-write, or while the server swaps the file in
            time.sleep(0.1)
    c = next(c for c in acct['Characters'] if c['Name'] == 'SHOPBOT')
    return [i['Id'] for i in c['Items']]


def settle(g, check=False):
    """0.6.129: after a disk in a city the reload waits for the player's first step 2.5 s after the last disk (so a row of disks reloads
    once). check: nothing may come before that step."""
    if check:
        g.settimeout(1.5)
        seen = []
        try:
            while True:
                seen.append(cmd(recv_packet(g)))
        except socket.timeout:
            pass
        g.settimeout(5)
        if '021B' in seen or '0A0A' in seen:
            raise SystemExit('a disk reloaded at once: %s' % seen)
    time.sleep(2.7)
    walk(g, 0.0, 0.0, 0.0)


def reloaded(g):
    """0.6.93: a bag change in a city reloads the same place (021B, then the bag, as any trip): answer it as the game does and load."""
    enter(g)


def to_grm(g):
    """From wherever the login lands: /colony, then the stairs up to 4F, Parum, the shopping district and the GRM shop."""
    q = packet(3, 4, 0x60)
    q[0x3F] = len('/colony')
    q[0x44:0x44 + 14] = '/colony'.encode('utf-16-le')
    g.sendall(q)
    until(g, '021B')
    zone = enter(g)
    print('start   ', where(zone))
    for step, at in (('2F', (192, 34.7, -520)), ('3F', (4.4, 116.9, -891.5)), ('4F', (-2.8, 226.4, -1289.9)),
                     ('Parum', (-482, 280, -1052)), ('shops', (-487, 5.5, 2)), ('GRM', (-572, 0, -245))):
        print('to', step.ljust(6), trip(g, *at))


g = login()
to_grm(g)

SHOPS = [r for r in json.load(open('sheets/shops.json', encoding='utf-8'))['rows'] if r['place'] == 'parum-grm']     # this player shops in Parum's GRM shop
ITEMS = json.load(open('sheets/shop_items.json', encoding='utf-8'))['rows']
WORTH = {r['item']: r for r in json.load(open('sheets/item_values.json', encoding='utf-8'))['rows']}


def meseta(p):
    return struct.unpack('<I', p[0x38 + 0x14:0x38 + 0x18])[0]


BUY, SELL_SOME, SELL = 2, 3, 4      # the game's own numbers: a sale is 4 (0.6.36) or 3 for some of a stack (0.6.44)


def shop_packet(kind, param, count=0):
    q = packet(1, 0x0A, 0x3C)
    q[0x34], q[0x36], q[0x37] = kind, count, count if kind != SELL else 0
    q[0x38:0x3C] = struct.pack('<I', param)
    return q


# a new character has no Meseta: sell what of the starter bag the shop takes first
ids = bag_ids(g)
t = packet(0x1A, 1, 0x40)
t[0x30:0x34] = struct.pack('<I', SHOPS[0]['shop'])
g.sendall(t)
until(g, '1A02')
for i in ids:
    g.sendall(shop_packet(SELL, i, 9))
    p, _ = until(g, '010A')
    if not p[0x35] & 1:
        m, _ = until(g, '0115')
        print('sold starter item %x: Meseta %d' % (i, meseta(m)))
GRM_SHOP = {'weapons': 500, 'armor': 1, 'discs': 2, 'items': 3, 'units': 42}     # counters by the game's shop number: the rows are extra-parum-grm-<number> since 0.6.3xx (tools/extra_mode.py), added 2026-12-22


def counter(kind_word):
    row = next(r for r in SHOPS if r['shop'] == GRM_SHOP[kind_word])
    t = packet(0x1A, 1, 0x40)
    t[0x30:0x34] = struct.pack('<I', row['shop'])
    g.sendall(t)
    until(g, '1A02')
    g.sendall(shop_packet(1, row['shop']))
    until(g, '010A')
    return row, [i for i in ITEMS if i['counter'] == row['id']]


# part of a stack: sell 1 of 3, the other 2 come back as one stack under a new id
row, want = counter('items')
k = min(range(len(want)), key=lambda k: want[k]['price'])
g.sendall(shop_packet(BUY, k, 3))
p, _ = until(g, '010A')
if p[0x34] != BUY or p[0x35] & 1:
    raise SystemExit('buying 3 %s refused' % want[k]['name'])
stack = struct.unpack('<I', p[0x3C:0x40])[0]
m, _ = until(g, '0115')
before = meseta(m)
g.sendall(shop_packet(SELL, stack, 1))
p, _ = until(g, '010A')
if p[0x34] != SELL or p[0x35] & 3 or p[0x36] != 1:
    raise SystemExit('selling 1 of 3: kind %d flags %d count %d' % (p[0x34], p[0x35], p[0x36]))
back, _ = until(g, '0106')
rest_id, rest_count = struct.unpack('<I', back[0x3C:0x40])[0], struct.unpack('<I', back[0x3C + 8:0x3C + 0xC])[0]
m, _ = until(g, '0115')
key = want[k]['item'][:6] + '%02x' % (int(want[k]['item'][6:], 16) & 0x3F)
if meseta(m) - before != WORTH[key]['sell'] or rest_count != 2 or rest_id == stack:
    raise SystemExit('selling 1 of 3 gave %d Meseta, %d left as id %x' % (meseta(m) - before, rest_count, rest_id))
g.sendall(shop_packet(SELL, rest_id, 2))
p, _ = until(g, '010A')
m, _ = until(g, '0115')
if p[0x35] & 3 or meseta(m) - before != 3 * WORTH[key]['sell'] or rest_id in bag_ids(g):
    raise SystemExit('selling the other 2 went wrong')
g.sendall(shop_packet(5, row['shop']))
print('sold 1 of 3 %s, then the other 2: Meseta %d' % (want[k]['name'], meseta(m)))

# a bought weapon that isn't starter gear stays in the bag over a new login
STARTER = {r['item'][:6] for r in json.load(open('sheets/starter_gear.json', encoding='utf-8'))['rows']}
row, want = counter('weapons')
k = min((k for k in range(len(want)) if want[k]['item'][:6] not in STARTER), key=lambda k: want[k]['price'])
g.sendall(shop_packet(BUY, k, 1))
p, _ = until(g, '010A')
if p[0x34] != BUY or p[0x35] & 1:
    raise SystemExit('buying %s to keep refused' % want[k]['name'])
kept, kept_name = struct.unpack('<I', p[0x3C:0x40])[0], want[k]['name']
until(g, '0115')
g.sendall(shop_packet(5, row['shop']))
print('bought %s to keep' % want[k]['name'])

for row in SHOPS:
    if row['menu'] != 0:            # the GRM grinding counter (menu 5, extra-parum-grm-90) lists nothing: grindbot talks to grinders. Added 2026-12-22.
        continue
    t = packet(0x1A, 1, 0x40)
    t[0x30:0x34] = struct.pack('<I', row['shop'])
    g.sendall(t)
    until(g, '1A02')
    g.sendall(shop_packet(1, row['shop']))
    p, _ = until(g, '010A')
    n = p[0x36]
    want = [i for i in ITEMS if i['counter'] == row['id']]
    if p[0x34] != 1 or p[0x35] & 1 or n != len(want) or p[0x37] != row['category'] or len(p) < 0x3C + n * 0x4C:
        raise SystemExit('%s: bad list (kind %d flags %d count %d of %d)' % (row['id'], p[0x34], p[0x35], n, len(want)))
    first = p[0x3C:0x3C + 0x4C]
    name = first[:0x2E].decode('utf-16-le').rstrip(chr(0))
    code = first[0x30:0x34].hex()
    price = struct.unpack('<I', first[0x34:0x38])[0]
    if (name, code, price) != (want[0]['name'], want[0]['item'], want[0]['price']):
        raise SystemExit('%s: first row %s %s %s' % (row['id'], name, code, price))
    cheapest = min(range(n), key=lambda k: want[k]['price'])
    name, price = want[cheapest]['name'], want[cheapest]['price']
    code = p[0x3C + cheapest * 0x4C + 0x30:0x3C + cheapest * 0x4C + 0x34].hex()
    g.sendall(shop_packet(BUY, cheapest, 1))
    p, _ = until(g, '010A')
    if p[0x34] != 2 or p[0x35] & 1:
        print('%-12s list %3d, cheapest %s for %d; buying refused (flags %d)' % (row['id'], n, name, price, p[0x35]))
        g.sendall(shop_packet(5, row['shop']))
        continue
    item_id = struct.unpack('<I', p[0x3C:0x40])[0]
    key = code[:6] + '%02x' % (int(code[6:], 16) & 0x3F)
    shown = struct.unpack('<I', p[0x3C + 0x20 + 0x30:0x3C + 0x20 + 0x34])[0]
    if shown != WORTH[key]['sell']:
        raise SystemExit('%s: the bought item says it sells for %d, want %d (the game reads this to allow selling)' % (row['id'], shown, WORTH[key]['sell']))
    m, _ = until(g, '0115')
    after_buy = meseta(m)
    g.sendall(shop_packet(SELL, item_id, 1))
    p, _ = until(g, '010A')
    m, _ = until(g, '0115')
    sold = meseta(m) - after_buy
    key = code[:6] + '%02x' % (int(code[6:], 16) & 0x3F)
    if p[0x34] != SELL or p[0x35] & 3 or sold != WORTH[key]['sell']:
        raise SystemExit('%s: selling gave %d, want %d (flags %d)' % (row['id'], sold, WORTH[key]['sell'], p[0x35]))
    g.sendall(shop_packet(5, row['shop']))
    print('%-12s list %3d, bought %s for %d, sold back for %d, Meseta now %d' % (row['id'], n, name, price, sold, meseta(m)))

g.close()
g = login(create=False)
if kept not in bag_ids(g):
    raise SystemExit('%s bought at the shop was gone after logging in again' % kept_name)
print('%s bought at the shop is still in the bag after logging in again' % kept_name)
# more money, written into the test server's own account file between logins (its data folder is MELTY_NET_DIR, as runbot.sh sets it)
g.close()
path = os.path.join(os.environ['MELTY_NET_DIR'], 'accounts', XUID + '.json')
time.sleep(4)                       # the logout save comes in the background within SaveWriteSeconds (3) and wrote over an edit made after 1 s. Added 2026-12-22.
saved = open(path, encoding='utf-8-sig').read()       # edited as text: the server's dates don't survive a round trip through json
open(path, 'w', encoding='utf-8').write(re.sub(r'"Meseta":\d+', '"Meseta":20000', saved))
g = login(create=False)
to_grm(g)
print('topped up to 20000 Meseta for the stack and disk checks')

# stacks: Dimates hold 30 a slot (stack_limits) and a medicine never starts a second stack: 25 then 5 make one stack of 30, then 1 more is refused
row, want = counter('items')
k = next(k for k in range(len(want)) if want[k]['item'][:6] == '030101')
ids = []
for n in (25, 5):
    g.sendall(shop_packet(BUY, k, n))
    p, _ = until(g, '010A')
    if p[0x34] != BUY or p[0x35] & 1:
        raise SystemExit('buying %d Dimates refused' % n)
    ids.append((struct.unpack('<I', p[0x3C:0x40])[0], struct.unpack('<I', p[0x44:0x48])[0], struct.unpack('<H', p[0x3C + 0xC:0x3C + 0xE])[0]))
    until(g, '0115')
if ids[0][0] != ids[1][0] or ids[0][2] != 30:
    raise SystemExit('Dimate stack: %s (id, count, the limit the game is told)' % ids)
g.sendall(shop_packet(BUY, k, 1))
p, _ = until(g, '010A')
if not p[0x35] & 1:
    raise SystemExit('a 31st Dimate was sold: a medicine should stop at its limit')
print('Dimates: 25 then 5 share a stack of 30, a 31st is refused; the game is told 30 a stack')

# selling some of a stack the way the creator's game did in 0.6.44 (kind 3, +0x37 0): the answer names the id and how many, and nothing else comes
dimate = ids[0][0]
q = shop_packet(SELL_SOME, dimate, 10)
q[0x37] = 0
g.sendall(q)
p, _ = until(g, '010A')
m, _ = until(g, '0115')
if p[0x34] != SELL_SOME or p[0x35] & 1 or p[0x36] != 10 or struct.unpack('<I', p[0x38:0x3C])[0] != dimate:
    raise SystemExit('selling 10 of 30 Dimates: kind %d flags %d count %d id %x' % (p[0x34], p[0x35], p[0x36], struct.unpack('<I', p[0x38:0x3C])[0]))
money = meseta(m)
g.sendall(shop_packet(5, row['shop']))
print('sold 10 of 30 Dimates (kind 3): answered with the id and 10, Meseta %d' % money)


def drop(slot, category, item_id, count, answer='0105'):
    """0105 action 5 as the game sends it: +0x37 the item's category (0x12 Meseta), +0x3C how many, +0x40 where."""
    q = packet(1, 5, 76)
    q[0x34], q[0x35], q[0x37] = slot, 5, category
    q[0x38:0x3C] = struct.pack('<I', item_id)
    q[0x3C:0x4C] = struct.pack('<Ifff', count, -480.0, 0.0, -240.0)
    g.sendall(q)
    p, seen = until(g, answer)
    return p, seen


# dropping: the answer is action 0x10 with the item as it lies (0xB0 bytes), and the bag isn't sent again
p, seen = drop(0x1B, 3, dimate, 5)
lying = p[0x84:0xA4]
if len(p) != 0xB0 or p[0x35] != 0x10 or struct.unpack('<I', p[0x38:0x3C])[0] != dimate or struct.unpack('<I', lying[8:12])[0] & 0x7FFFFFFF != 5         or p[0x3E:0x6C].decode('utf-16-le').rstrip(chr(0)) != 'Dimate' or struct.unpack('<fff', p[0xA4:0xB0]) != (-480.0, 0.0, -240.0):
    raise SystemExit('dropping 5 Dimates: answer %d bytes, action %x, id %x, %s' % (len(p), p[0x35], struct.unpack('<I', p[0x38:0x3C])[0], lying.hex()))
p, seen = drop(0, 0x12, 0xFFFFFFFF, 100)
m, _ = until(g, '0115')
if p[0x35] != 0x10 or lying[:4] == p[0x84:0x88] or struct.unpack('<I', p[0x8C:0x90])[0] != 100 or money - meseta(m) != 100:
    raise SystemExit('dropping 100 Meseta: action %x, %s, Meseta %d' % (p[0x35], p[0x84:0xA4].hex(), meseta(m)))
if '0A0A' in seen:
    raise SystemExit('a drop sent the whole bag again: %s' % seen)
p, seen = drop(0x1B, 3, dimate, 99, answer='0A0A')
reloaded(g)
if '0105' in seen:
    raise SystemExit('dropping 99 of 15 Dimates went through')
print('dropped 5 Dimates and 100 Meseta: each answered with the item lying there; dropping more than held sends the bag back instead')

# the floor item is a real one: picking it up puts the 5 back
q = packet(1, 6, 0x5C)
q[0x35], q[0x36] = 6, 5
q[0x3C:0x5C] = lying
g.sendall(q)
p, _ = until(g, '0106')
if p[0x35] not in (6, 0xB) or bag_ids(g).count(dimate) != 1:
    raise SystemExit('picking the dropped Dimates up again: action %x' % p[0x35])
row, want = counter('items')
q = shop_packet(SELL_SOME, dimate, 20)
q[0x37] = 0
g.sendall(q)
p, _ = until(g, '010A')
until(g, '0115')
g.sendall(shop_packet(5, row['shop']))
if p[0x35] & 1 or dimate in bag_ids(g):
    raise SystemExit('selling the last 20 Dimates: flags %d, still in the bag: %s' % (p[0x35], dimate in bag_ids(g)))
print('picked the 5 back up into the stack of 20 and sold all 20: the Dimates are gone from the bag')

# a disk teaches its art: the bag comes again with the art in its list
row, want = counter('discs')
known = '040906'
k = min((k for k in range(len(want)) if want[k]['item'][:2] == '04' and want[k]['item'][:6] != known), key=lambda k: want[k]['price'])
g.sendall(shop_packet(BUY, k, 1))
p, _ = until(g, '010A')
if p[0x34] != BUY or p[0x35] & 1:
    raise SystemExit('buying the %s disk refused' % want[k]['name'])
disk = struct.unpack('<I', p[0x3C:0x40])[0]
until(g, '0115')
g.sendall(shop_packet(5, row['shop']))
q = packet(1, 5, 60)
q[0x34], q[0x35] = 0xFF, 8
q[0x38:0x3C] = struct.pack('<I', disk)
g.sendall(q)
p, _ = until(g, '0105')
settle(g, check=True)
bag, _ = until(g, '0A0A')
reloaded(g)
arts = [(struct.unpack('<I', bag[0x2C + 0x24 + i * 8:0x2C + 0x28 + i * 8])[0], bag[0x2C + 0x28 + i * 8:0x2C + 0x2C + i * 8].hex()) for i in range(bag[0x2D])]
# a new Hunter knows no art now (class_picks gives it none), so the disk's art is the list's only one, not a second after Rising Strike. Added 2026-12-22.
if bag[0x2D] != 1 or arts[0][1] != want[k]['item'][:6] + '00':
    raise SystemExit('after the %s disk the bag lists %s' % (want[k]['name'], arts))
row_at = 0x2C + 0x1A94
print('used the %s disk: the bag lists %s; level 1 row %d%% attack, %d%% accuracy, %d experience to level 2' % (
    want[k]['name'], arts, *struct.unpack('<HH', bag[row_at:row_at + 4]), struct.unpack('<I', bag[row_at + 4:row_at + 8])[0]))
learned_name = want[k]['name']

# a bullet disk teaches its bullet (0.6.49 used them up and taught nothing): Frozen Hit, a handgun's (disk 05070100, art 05 family 20 kind 2)
row, want = counter('discs')
k = next(k for k in range(len(want)) if want[k]['item'][:6] == '050701')
g.sendall(shop_packet(BUY, k, 1))
p, _ = until(g, '010A')
if p[0x34] != BUY or p[0x35] & 1:
    raise SystemExit('buying the Frozen Hit disk refused')
disk = struct.unpack('<I', p[0x3C:0x40])[0]
until(g, '0115')
g.sendall(shop_packet(5, row['shop']))
q = packet(1, 5, 60)
q[0x34], q[0x35], q[0x36] = 5, 7, 0x24
q[0x38:0x3C] = struct.pack('<I', disk)
g.sendall(q)
# since 0.6.242 a disk used the game's own way (action 7) that teaches a new art is learned with no reload: the answer names the art's place
# (+0x36) and kind (+0x37, 5 a bullet), and 0A0B lays every art's row over the game's list; no bag goes again. Added 2026-12-22.
p, _ = until(g, '0105')
arts_p, seen = until(g, '0A0B')
if '0A0A' in seen or '021B' in seen:
    raise SystemExit('the Frozen Hit disk reloaded the place: %s' % seen)
n = struct.unpack('<I', arts_p[0x2C:0x30])[0]
codes = [arts_p[0x34 + i * 0x38:0x38 + i * 0x38].hex() for i in range(n)]
if '05140200' not in codes:
    raise SystemExit('after the Frozen Hit disk the arts are %s' % codes)
at = codes.index('05140200')
if p[0x36] != at or p[0x37] != 5:
    raise SystemExit('the Frozen Hit answer should name place %d, kind 5: %d, %d' % (at, p[0x36], p[0x37]))
row_at = 0x38 + at * 0x38
print('used the Frozen Hit disk: no reload, answer place %d kind 5, arts %s; level 1 row %d%% attack, %d%% accuracy, %d experience to level 2' % (
    at, codes, *struct.unpack('<HH', arts_p[row_at:row_at + 4]), struct.unpack('<I', arts_p[row_at + 4:row_at + 8])[0]))

# the game's second use with no item id (as Akari's did after a disk): nothing in that bag slot may be used up
before = bag_ids(g)
for slot in range(len(before)):
    q = packet(1, 5, 60)
    q[0x34], q[0x35], q[0x36] = slot, 7, 0x24
    q[0x38:0x3C] = struct.pack('<I', 0xFFFFFFFF)
    g.sendall(q)
time.sleep(0.5)
after = bag_ids(g)
if after != before:
    raise SystemExit('a use with no item id took something: %s -> %s' % ([hex(i) for i in before], [hex(i) for i in after]))
print('a use with no item id, for every bag slot, took nothing (%d items still there)' % len(after))

# a technic disk can't be learned by any class here yet: it stays in the bag
k = next((k for k in range(len(want)) if want[k]['item'][:2] == '06'), None)
if k is not None:
    row, want = counter('discs')
    g.sendall(shop_packet(BUY, k, 1))
    p, _ = until(g, '010A')
    tech = struct.unpack('<I', p[0x3C:0x40])[0]
    until(g, '0115')
    g.sendall(shop_packet(5, row['shop']))
    q = packet(1, 5, 60)
    q[0x34], q[0x35], q[0x36] = 5, 7, 0x24
    q[0x38:0x3C] = struct.pack('<I', tech)
    g.sendall(q)
    until(g, '0105')
    # a technic it teaches is learned with no reload since 0.6.242 (0A0B comes); one it can't teach stays and the bag goes again. Added 2026-12-22.
    g.settimeout(1.5)
    try:
        until(g, '0A0B')
        g.settimeout(5)
    except socket.timeout:
        g.settimeout(5)
        settle(g)
        until(g, '0A0A')
        reloaded(g)
    # since 0.6.82 technics are learned (Force's Foie): the disk goes and the art is known
    held = bag_ids(g)                   # waits for the save after the disk (added 2026-12-22), so the file read next is the new one
    acct = json.load(open(os.path.join(ACCOUNTS, XUID + '.json'), encoding='utf-8'))
    known = [a.get('Name') for a in next(c for c in acct['Characters'] if c['Name'] == 'SHOPBOT')['Arts']]
    if tech in held or want[k]['name'] not in known:
        raise SystemExit('the %s technic disk: still in the bag %s, known %s' % (want[k]['name'], tech in held, known))
    print('the %s technic disk teaches %s' % (want[k]['name'], want[k]['name']))

print('shops ok')
g.close()
