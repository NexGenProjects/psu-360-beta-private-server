"""Six practice players at once, the creator's stability run (2026-11-10): max Meseta each; a party of six formed, members and the leader leaving,
the rest leaving one by one (the party abandoned) and the party shown the same to everyone after every change; trips place to place; at the GRM
shop every weapon, Line Shield and unit bought, equipped, taken off and sold back, every disk bought and used; every healing item used after an
enemy hit and checked to heal; then Unsafe Passage, Mad Creatures and Plains Overlord (De Ragan) at every rank as a party of six: equips and heals
inside, a member leaving the party (sent back to the counter door), a member going back out of the starting door alone, the rest going through
every block and out of the last door. Duplicates: the bag never goes twice to a game that holds it (each time would be a second copy in the game),
item ids stay unique, Meseta matches what the server said, and the bag after the shop is what it was before.
usage: python -I tools/sixbot.py <account json holding a character> [host]  (run by runbot1.sh against the test server; MELTY_NET_DIR its data)"""
import base64, json, os, re, socket, struct, sys, time

SRC = sys.argv[1]
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
DATA = os.environ['MELTY_NET_DIR']
LOG = os.path.join(DATA, 'server.log')
SHEETS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'sheets') + os.sep
SLOT, NAME_AT, KIND_AT, NUMBER_AT = 0xC0, 0x10, 0x54, 0x56
MAX_MESETA = 99999999
BUY, SELL = 2, 4
ENEMIES = list(range(0x401, 0x410))
RUN = '%04x' % (int(time.time()) & 0xFFFF)


def sheet(name):
    return json.load(open(SHEETS + name + '.json', encoding='utf-8'))['rows']


SHOPS, ITEMS, MISSIONS, ZONES = sheet('shops'), sheet('shop_items'), sheet('missions'), sheet('zones')
DOORS, BLOCK_DOORS, HEALS = sheet('doors'), sheet('block_doors'), [r for r in sheet('consumables') if r['heals_hp']]
MOVED = {c['counter']: c.get('moved_to') for c in sheet('counters')}      # where a counter's missions list now (added 2026-12-22)
home = lambda n: n if MOVED.get(n) is None else MOVED[n]
problems = []
LEVEL70_EXP = next(r['exp'] for r in sheet('levels') if r['level'] == 70 and r['race'] == 0 and r['sex'] == 0)


def fail(why):
    raise SystemExit('FAIL: ' + why)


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


def log_since(mark):
    with open(LOG, encoding='utf-8', errors='replace') as f:
        f.seek(mark)
        return f.read()


class Player:
    def __init__(self, n):
        self.n, self.name, self.xuid = n, 'SIX%d' % n, 'feedfacecaf%s%d' % (RUN, n)
        self.g, self.gid, self.held, self.party, self.meseta, self.port = None, 0, False, None, None, 0

    def __repr__(self):
        return self.name

    # every message read goes through here: party lists, Meseta, and the bag rule
    def rd(self, timeout=8):
        self.g.settimeout(timeout)
        p = recv_packet(self.g)
        c = cmd(p)
        if c == '022D':
            self.g.sendall(packet(2, 0x2E, 60))
        elif c == '1005':
            self.party = parse_party(p)
        elif c == '0115':
            self.meseta = struct.unpack('<I', p[0x38 + 0x14:0x38 + 0x18])[0]
        elif c == '0230':                       # a trip: the game makes a new player, with an empty bag
            self.held = False
        elif c == '0A06':
            if self.held:
                fail('%s: the bag went again to a game that already holds it (that is a second copy of every item in the game)' % self)
            self.held = True
        return p

    def until(self, want, timeout=8):
        got = []
        while True:
            p = self.rd(timeout)
            got.append(p)
            if cmd(p) == want:
                return p, got

    def drain(self, wait=0.25):
        got = []
        try:
            while True:
                got.append(self.rd(wait))
        except (socket.timeout, TimeoutError):
            pass
        return got

    def send(self, q):
        self.g.sendall(q)

    def say(self, text):
        q = packet(3, 4, 0x60 + 2 * len(text))
        q[0x3F] = len(text)
        q[0x44:0x44 + 2 * len(text)] = text.encode('utf-16-le')
        self.send(q)

    def arrive(self, mission=False):
        """The rest of a trip after 021B: 021C, the place, then 0815 (0814 in a mission) as the game says it loaded; a new player takes the bag."""
        self.send(packet(2, 0x1C, 44))
        self.until('0236')
        self.loaded(mission)

    def loaded(self, mission=False, member=False):
        before = self.held
        self.send(packet(8, 8, 48) if member else packet(8, 0x14 if mission else 0x15, 44))
        if not before:
            self.until('0A06')
        if mission:
            self.until('1202')

    def account(self):
        for _ in range(200):                        # the server may be swapping the file in at that moment: up to 5 s (1 s ran out once), added 2026-12-22
            try:
                with open(os.path.join(DATA, 'accounts', self.xuid + '.json'), encoding='utf-8-sig') as f:
                    a = json.load(f)
                return next(c for c in a['Characters'] if c['Name'] == self.name)
            except (OSError, ValueError):
                time.sleep(0.025)
        fail('%s: the account file could not be read' % self)

    def lid(self):
        lines = re.findall(r':%d entered (.+?) as player (\d+) of' % self.port, log_since(0))
        return int(lines[-1][1])


def parse_party(p):
    t = p[0x3C:]
    members = []
    for i in range(6):
        at = i * SLOT
        if t[at + KIND_AT] == 1:
            members.append((t[at + NAME_AT:at + NAME_AT + 0x40].decode('utf-16-le').split('\0')[0], t[at + NUMBER_AT]))
    return p[0x2D], members


def login(P, create):
    account = json.load(open(SRC, encoding='utf-8'))
    block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
    block[:0x40] = P.name.encode('utf-16-le').ljust(0x40, b'\0')
    s = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_LOGIN_PORT', 12020))), 5)
    recv_packet(s)
    q = packet(2, 0x19, 100)
    q[0x2C:0x2C + 17] = ('X' + P.xuid).encode()
    s.sendall(q)
    p = recv_packet(s)
    gid, key = struct.unpack('<II', p[0x2C:0x34])
    s.close()
    P.g = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_GAME_PORT', 12061))), 5)
    P.port = P.g.getsockname()[1]
    P.held = False
    recv_packet(P.g)
    P.gid = gid                                     # the id the login server handed out is the one invites name
    q = packet(2, 0x0D, 60)
    q[0x2C:0x34] = struct.pack('<II', gid, key)
    P.send(q)
    recv_packet(P.g)
    if create:
        q = packet(0x0D, 2, 324)
        q[0x30:0x144] = block
        P.send(q)
    P.send(packet(2, 0x0B, 52))
    P.until('0A0A')
    P.arrive()


def settle(players):
    for P in players:
        P.drain()


def check_party(players, groups):
    """groups: lists of players, leader first. Everyone's own latest party list must match its group; anyone else is a party of one."""
    time.sleep(0.3)
    settle(players)
    inside = {P for grp in groups for P in grp}
    for grp in groups:
        for P in grp:
            if P.party is None or sorted(n for n, _ in P.party[1]) != sorted(x.name for x in grp):
                fail('%s sees party %s, should be %s' % (P, P.party, [x.name for x in grp]))
            leader = next((n for n, number in P.party[1] if number == P.party[0]), None)
            if leader != grp[0].name:
                fail('%s sees %s leading, should be %s (%s)' % (P, leader, grp[0], P.party))
    for P in players:
        if P not in inside and P.party is not None and [n for n, _ in P.party[1]] not in ([P.name], []):
            fail('%s should be alone but sees %s' % (P, P.party))


def invite_all(leader, members):
    for M in members:
        q = packet(0x10, 0x0A, 0x70)
        q[0x2C:0x30] = struct.pack('<I', M.gid)
        leader.send(q)
        inv, _ = M.until('100A')
        a = packet(0x10, 0x0C, 0x80)
        a[0x2C:0x3C] = inv[0x2C:0x3C]
        a[0x3C] = 1
        a[0x40:0x80] = inv[0x3C:0x7C]
        M.send(a)
        time.sleep(0.15)


def leave(P):
    P.send(packet(0x10, 0x02, 0x2C))


def bag_check(P, where):
    for _ in range(100):                            # the server writes the file in the background within SaveWriteSeconds (3): up to 5 s, added 2026-12-22
        c = P.account()
        if P.meseta is None or c['Meseta'] == P.meseta:
            break
        time.sleep(0.05)
    ids = [i['Id'] for i in c['Items']]
    if len(ids) != len(set(ids)):
        fail('%s %s: an item id appears twice in the bag %s' % (P, where, ids))
    if len(ids) > 60:
        fail('%s %s: %d items, more than the bag holds' % (P, where, len(ids)))
    if any(i['Count'] < 1 for i in c['Items']):
        fail('%s %s: an item with count < 1' % (P, where))
    if P.meseta is not None and c['Meseta'] != P.meseta:
        fail('%s %s: Meseta saved %d, the game was told %d' % (P, where, c['Meseta'], P.meseta))
    if c['Meseta'] > MAX_MESETA:
        fail('%s %s: Meseta %d over the limit' % (P, where, c['Meseta']))
    return c


def saved(P, item_id, key, want=None):
    x = None
    for _ in range(100):                # up to 5 s: saves are written in the background every SaveWriteSeconds (3), so 1.5 s was too short. Added 2026-12-22.
        x = next((x for x in P.account()['Items'] if x['Id'] == item_id), None)
        if x is not None and (want is None or x[key] == want):
            return x
        time.sleep(0.05)
    if x is None:
        fail('%s: item %x not in the saved bag' % (P, item_id))
    return x


def codes(P):
    out = {}
    for i in P.account()['Items']:
        out[i['Code']] = out.get(i['Code'], 0) + i['Count']
    return out


# ---------- login: six new characters, then max Meseta written into their files between logins ----------
players = [Player(n) for n in range(1, 7)]
for P in players:
    login(P, True)
for P in players:
    P.g.close()
# the logout saves are written in the background within SaveWriteSeconds (3): an edit made after 1.5 s was written over by them. Added 2026-12-22.
time.sleep(4)
for P in players:
    path = os.path.join(DATA, 'accounts', P.xuid + '.json')
    text = open(path, encoding='utf-8-sig').read()
    text = re.sub(r'"Meseta":\d+', '"Meseta":%d' % MAX_MESETA, text)
    # every rank up to S2 asks for at most level 70; only the character's own level (its arts have Level and Exp too)
    text = re.sub(r'"Level":\d+,"Exp":\d+,"NextItem"', '"Level":70,"Exp":%d,"NextItem"' % LEVEL70_EXP, text)
    # the healing items no shop sells (Star Atomizer, Moon Atomizer X), three of each, so every one is tried
    extra = ','.join('{"Id":%d,"Code":%d,"Count":3,"Type":3,"Equipped":0,"PpUsed":0,"Name":"%s"}' % (0x7E000000 + P.n * 16 + k, int(h['item'], 16), h['name'])
                     for k, h in enumerate(HEALS) if h['id'] in ('star-atomizer', 'moon-atomizer-x'))
    text = text.replace('"Items":[', '"Items":[' + extra + ',', 1)
    open(path, 'w', encoding='utf-8').write(text)
for P in players:
    login(P, False)
    P.say('/colony')
    P.until('021B')
    P.arrive()
for P in players:
    if P.account()['Meseta'] != MAX_MESETA or P.account()['Level'] != 70:
        fail('%s does not have max Meseta and level 70' % P)
print('six players in the Colony, each with %d Meseta, level 70' % MAX_MESETA)

# ---------- parties in the city ----------
A, B, C, D, E, F = players
invite_all(A, players[1:])
check_party(players, [players])
print('party of six formed by %s: everyone sees the same six, %s leading' % (A, A))
leave(F)
check_party(players, [players[:5]])
print('%s left: five left, %s alone' % (F, F))
leave(A)
check_party(players, [[B, C, D, E]])
print('the leader %s left: %s leads %s' % (A, B, [B, C, D, E]))
for P in (C, D, E):
    leave(P)
check_party(players, [])
print('the rest left one by one: the party is gone, everyone alone')
invite_all(B, [A, C])
invite_all(D, [E, F])
check_party(players, [[B, A, C], [D, E, F]])
for P in (A, C, E, F):
    leave(P)
check_party(players, [])
print('two parties of three at once, then all left: everyone alone')


# ---------- place to place ----------
def walk(P, x, y, z):
    q = packet(5, 3, 0x70)
    q[0x2C:0x30] = struct.pack('<I', P.gid)        # a step names its mover at +0x2C; any other id is the partner's step (0.6.234), added 2026-12-22
    q[0x44:0x50] = struct.pack('<fff', x, y, z)
    P.send(q)


ROUTE = [('2F', (192, 34.7, -520)), ('3F', (4.4, 116.9, -891.5)), ('4F', (-2.8, 226.4, -1289.9)),
         ('Parum', (-482, 280, -1052)), ('shops', (-487, 5.5, 2)), ('GRM', (-572, 0, -245))]
for P in players:
    for cmdtext in ('/room', '/colony'):
        P.say(cmdtext)
        P.until('021B')
        P.arrive()
    for step, at in ROUTE:
        walk(P, *at)
        P.until('021B')
        P.arrive()
    bag_check(P, 'after the trips')
print('each went room, Colony, 2F, 3F, 4F, Parum, the shopping district and the GRM shop; bags unchanged')


# ---------- the GRM shop ----------
GRM_SHOP = {'weapons': 500, 'armor': 1, 'discs': 2, 'items': 3, 'units': 42}     # Parum's GRM counters by the game's shop number: the rows are extra-parum-grm-<number> since 0.6.3xx (tools/extra_mode.py), added 2026-12-22


def counter(P, word):
    row = next(r for r in SHOPS if r['place'] == 'parum-grm' and r['shop'] == GRM_SHOP[word])
    t = packet(0x1A, 1, 0x40)
    t[0x30:0x34] = struct.pack('<I', row['shop'])
    P.send(t)
    P.until('1A02')
    q = packet(1, 0x0A, 0x3C)
    q[0x34], q[0x38:0x3C] = 1, struct.pack('<I', row['shop'])
    P.send(q)
    P.until('010A')
    return [i for i in ITEMS if i['counter'] == row['id']]


def shop(P, kind, param, count=1):
    q = packet(1, 0x0A, 0x3C)
    q[0x34], q[0x36], q[0x37] = kind, count, count if kind != SELL else 0
    q[0x38:0x3C] = struct.pack('<I', param)
    P.send(q)
    p, _ = P.until('010A')
    if p[0x35] & 1:
        return None
    P.until('0115')
    return p


def item_action(P, slot, act, item, arg=0, arg2=0):
    q = packet(1, 5, 60)
    q[0x34], q[0x35], q[0x36], q[0x37] = slot, act, arg, arg2
    q[0x38:0x3C] = struct.pack('<I', item)
    P.send(q)


def maybe_reload(P, wait=1.0):
    """A bag change in a city reloads the same spot (0.6.93): if the trip comes, take it."""
    try:
        while True:
            p = P.rd(wait)
            if cmd(p) == '021B':
                P.arrive()
                return True
    except (socket.timeout, TimeoutError):
        return False


for P in players:
    settle([P])
    before = codes(P)
    worn = [x['Id'] for x in P.account()['Items'] if x['Equipped']]
    bought = 0
    for word in ('weapons', 'armor', 'units'):
        want = counter(P, word)
        for k in range(P.n - 1, len(want), 6):          # the six share the list: every item in the shop is tried by one of them
            p = shop(P, BUY, k, 1)
            if p is None:
                fail('%s could not buy %s' % (P, want[k]['name']))
            new = struct.unpack('<I', p[0x3C:0x40])[0]
            saved(P, new, 'Id')
            items = P.account()['Items']
            slot = next(i for i, x in enumerate(items) if x['Id'] == new)
            item_action(P, slot, 1, new)
            P.until('0105')
            time.sleep(0.05)
            if saved(P, new, 'Equipped', 1)['Equipped'] != 1:
                fail('%s: %s not worn after equipping' % (P, want[k]['name']))
            item_action(P, slot, 2, new)
            P.until('0105')
            time.sleep(0.05)
            if saved(P, new, 'Equipped', 0)['Equipped'] != 0:
                fail('%s: %s still worn after taking it off' % (P, want[k]['name']))
            if shop(P, SELL, new, 1) is None:
                fail('%s could not sell %s back' % (P, want[k]['name']))
            bought += 1
            bag_check(P, 'after ' + want[k]['name'])
    # the starting weapons go back on, as before the shop
    for i, x in enumerate(P.account()['Items']):
        if x['Id'] in worn and not x['Equipped']:
            item_action(P, i, 1, x['Id'])
            P.until('0105')
    if codes(P) != before:
        fail('%s: the bag after buying, wearing and selling back is not what it was: %s -> %s' % (P, before, codes(P)))
    print('%s bought, wore, took off and sold back %d weapons, Line Shields and units; bag as before, Meseta %d' % (P, bought, P.meseta))

learned_total = 0
for P in players:
    want = counter(P, 'discs')
    for k in range(P.n - 1, len(want), 6):
        p = shop(P, BUY, k, 1)
        if p is None:
            fail('%s could not buy the %s disk' % (P, want[k]['name']))
        disk = struct.unpack('<I', p[0x3C:0x40])[0]
        saved(P, disk, 'Id')
        mark = os.path.getsize(LOG)
        item_action(P, 5, 7, disk, 0x24)
        P.until('0105')
        maybe_reload(P)
        said = log_since(mark)
        learned = ' learned ' + want[k]['name'] in said
        for _ in range(100):                # the file is written in the background within SaveWriteSeconds (3): wait up to 5 s for it, added 2026-12-22
            still = any(x['Id'] == disk for x in P.account()['Items'])
            if learned != still:
                break
            time.sleep(0.05)
        if learned == still:
            fail('%s: the %s disk %s and is %s the bag' % (P, want[k]['name'], 'taught' if learned else 'taught nothing', 'still in' if still else 'gone from'))
        learned_total += learned
        bag_check(P, 'after the %s disk' % want[k]['name'])
        if 'reloads' in said:
            counter(P, 'discs')                    # the reload left the shop counter: talk to it again
print('every disk in the GRM disc shop bought and used once across the six: %d taught an art, the rest stayed in the bag; no copies' % learned_total)

# healing items for everyone, bought here, used in the mission
heal_codes = [h for h in HEALS]
for P in players:
    want = counter(P, 'items')
    for h in heal_codes:
        k = next((k for k, i in enumerate(want) if i['item'] == h['item']), None)
        if k is not None and shop(P, BUY, k, 3) is None:
            fail('%s could not buy %s' % (P, h['name']))
    bag_check(P, 'after the healing items')
print('everyone bought the healing items the shop sells')


# ---------- missions as a party of six ----------
def place_of(door):
    z = next(z for z in ZONES if z['id'] == door['place'])
    return z['zone'], z['map']


def to_counter(P, number):
    door = next(d for d in DOORS if d['counter'] == home(number))
    zone, mp = place_of(door)
    q = packet(8, 0x11, 60)
    q[0x2C] = 1
    q[0x2E:0x38] = struct.pack('<HHHI', zone, mp, door['entry'], door['counter'])
    P.send(q)
    P.until('0236')
    P.loaded()
    P.send(packet(0xC, 5, 48))
    P.until('0C06')


def warp(P, quest, zone, mp, entry):
    q = packet(8, 7, 60)
    q[0x2C:0x30] = struct.pack('<I', quest)
    q[0x30:0x36] = struct.pack('<HHH', zone, mp, entry)
    P.send(q)
    P.until('0236')


def heal_round(P, quest_title):
    """An enemy hits the player, then each healing item it holds is used and must heal (status 0x80000, HP up)."""
    lid = P.lid()
    me = P.account()
    items = me['Items']
    where = struct.pack('<fff', me['X'], me['Y'], me['Z'])        # where the blow lands: on the player
    for h in HEALS:
        held = next(((i, x) for i, x in enumerate(items) if '%08x' % x['Code'] == h['item']), None)
        if held is None:
            continue
        hp, full = None, None
        for e in ENEMIES * 3:
            q = packet(0xE, 0, 136)
            q[0x2C:0x30] = struct.pack('<I', 1)
            q[0x38 + 0xC:0x38 + 0x18] = struct.pack('<III', e, lid, 0)
            q[0x38 + 0x2C:0x38 + 0x38] = where
            P.send(q)
            try:
                p, _ = P.until('0E07', 1.5)
            except (socket.timeout, TimeoutError):
                continue
            status, left = struct.unpack('<I', p[0x30 + 0x34:0x30 + 0x38])[0], struct.unpack('<I', p[0x30 + 0x3C:0x30 + 0x40])[0]
            if not status & 1:
                continue
            if full is None or left > full:
                full = left
            if 0 < left < full:                     # a blow that really hurt, and the player still up
                hp = left
                break
        if hp is None:
            problems.append('%s in %s: no enemy landed a hit, %s not tried' % (P, quest_title, h['name']))
            continue
        global heals_done
        item_action(P, held[0], 8, held[1]['Id'], 0x3C)
        P.until('0105')
        q = packet(0xE, 0, 136)
        q[0x2C:0x30] = struct.pack('<I', 1)
        q[0x38 + 0xC:0x38 + 0x18] = struct.pack('<III', lid, lid, 0xFFFFFFFF)      # the game's report of an item names no weapon
        q[0x38 + 0x2C:0x38 + 0x38] = where
        P.send(q)
        p, _ = P.until('0E07')
        status, after = struct.unpack('<I', p[0x30 + 0x34:0x30 + 0x38])[0], struct.unpack('<I', p[0x30 + 0x3C:0x30 + 0x40])[0]
        if status != 0x80000 or after <= hp:
            fail('%s: %s did not heal in %s (status 0x%x, %d -> %d HP)' % (P, h['name'], quest_title, status, hp, after))
        heals_done.append((P.name, quest_title, h['name'], hp, after))
        items = P.account()['Items']
    bag_check(P, 'after healing in ' + quest_title)


def equip_round(P):
    items = P.account()['Items']
    for i, x in enumerate(items):
        if x['Type'] == 1:
            item_action(P, i, 2, x['Id'])
            P.until('0105')
            item_action(P, i, 1, x['Id'])
            P.until('0105')


def blocks_of(m):
    group = [r for r in MISSIONS if r['counter'] == m['counter'] and r['group'] == m['group']]
    played = next(r['quest'] for r in group if any(z['quest'] == r['quest'] for z in ZONES))
    return [z for z in ZONES if z['quest'] == played]


heals_done = []
order = ['C', 'B', 'A', 'S', 'S2']
for counter_no, title in ((0, 'Unsafe Passage'), (2, 'Mad Creatures'), (30, 'Plains Overlord')):
    for rank in order:
        m = next(r for r in MISSIONS if r['counter'] == counter_no and r['rank'] == rank)
        blocks = blocks_of(m)
        leader, members = players[0], players[1:]
        invite_all(leader, members)
        check_party(players, [players])
        for P in players:
            to_counter(P, counter_no)
        q = packet(0xC, 1, 48)
        q[0x2C:0x30] = struct.pack('<I', m['quest'])
        leader.send(q)
        p, _ = leader.until('0C02')
        if p[0x2C] != 0:
            fail('%s could not start %s' % (leader, m['title']))
        for M in members:
            M.until('1015')
        mark = os.path.getsize(LOG)
        warp(leader, m['quest'], 0xFFFF, 0xFFFF, 0xFFFF)
        leader.loaded(mission=True)
        for M in members:
            M.until('0236')
            M.loaded(mission=True, member=True)
        took = log_since(mark)
        if took.count('taken into ' + m['title']) != 5:
            fail('%s: %d of 5 members were taken in' % (m['title'], took.count('taken into ' + m['title'])))
        check_party(players, [players])
        # inside block 1: everyone equips, heals; the last member leaves the party and goes back to the counter door
        for P in players:
            equip_round(P)
            if rank == 'S2':                         # at C a level-70 character takes no damage, so the heals are checked where enemies hurt
                n = len(heals_done)
                heal_round(P, m['title'])
                if len(heals_done) == n:
                    fail('%s: no healing item could be tried in %s' % (P, m['title']))
        leaver = players[5]
        mark = os.path.getsize(LOG)
        leave(leaver)
        leaver.until('021B')
        leaver.arrive()
        said = log_since(mark)
        if 'left the party inside ' + m['title'] not in said:
            fail('%s left the party in %s and was not sent back to the counter: %s' % (leaver, m['title'], [l for l in said.splitlines() if 'INFO' in l]))
        check_party(players, [players[:5]])
        # the fifth member walks back out of the starting door: alone back at the counter door, the other four carry on
        quitter = players[4]
        start = next(d for d in BLOCK_DOORS if d['place'] == blocks[0]['id'] and d['ends'] == 'cancel')
        lobby = next(z for z in ZONES if z['id'] == start['to'])
        mark = os.path.getsize(LOG)
        warp(quitter, lobby['quest'], lobby['zone'], lobby['map'], start['entry'])
        quitter.loaded()
        said = log_since(mark)
        if 'went back through the starting door alone' not in said or 'cancelled for' in said:
            fail('%s went out of the starting door of %s: %s' % (quitter, m['title'], [l for l in said.splitlines() if 'INFO' in l]))
        inside = players[:4]
        # the four go through every block and out of the last door
        for b in blocks[1:]:
            for i, P in enumerate(inside):
                warp(P, m['quest'], b['zone'], b['map'], 0)
                P.loaded(mission=True, member=i > 0)
            for P in inside:
                equip_round(P)
        end = next(d for d in BLOCK_DOORS if d['place'] == blocks[-1]['id'] and d['ends'] == 'finish')
        lobby = next(z for z in ZONES if z['id'] == end['to'])
        mark = os.path.getsize(LOG)
        for i, P in enumerate(inside):
            warp(P, lobby['quest'], lobby['zone'], lobby['map'], end['entry'])
            P.loaded(member=i > 0)
        said = log_since(mark)
        if said.count('finished ' + m['title']) != 4:
            fail('%s: %d of 4 finished through the last door' % (m['title'], said.count('finished ' + m['title'])))
        for P in players:
            bag_check(P, 'after ' + m['title'])
        for P in players[1:5]:
            leave(P)
        check_party(players, [])
        for P in players:                            # everyone back to the Colony for the next mission
            P.say('/colony')
            P.until('021B')
            P.arrive()
        print('%s: six went in as a party; %s left the party inside and was sent to the counter door; %s walked out of the start alone; '
              'four went through %d blocks and out; %s no copies' % (m['title'], leaver, quitter, len(blocks),
              '%d heals checked; ' % sum(1 for h in heals_done if h[1] == m['title']) if rank == 'S2' else ''))

warn = [l for l in log_since(0).splitlines() if ' WARN ' in l or 'ERROR' in l]
for P in players:
    bag_check(P, 'at the end')
    P.g.close()
print('heals: ' + ', '.join(sorted({'%s %d->%d' % (h[2], h[3], h[4]) for h in heals_done if h[0] == 'SIX1'})))
if problems:
    print('not tried:', *problems, sep='\n  ')
if warn:
    print('server warnings:', *warn[:20], sep='\n  ')
print('six ok')
