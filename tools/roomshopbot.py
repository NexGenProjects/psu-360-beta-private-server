"""The room shop, played by fake players against a server of its own (added 2026-12-25): an owner with a shop room and three visitors.
It writes the accounts, starts and stops the server itself (only that one), and counts every item and all Meseta over the four accounts before and after.
Checks: putting out, new prices, putting back, what 130A and 1323 say, buying (all of it, part of a stack, a weapon with its grind and element), every refusal,
the same packet twice, two visitors at once, the owner taking it back at that moment, a visitor's other packets, an owner who is offline, a full mag, a buyer
who is cut off, and a server stopped in the middle of a sale (from the files such a stop leaves, and with --stops really stopped, which needs a build with
stop points: environment variable PSU_SHOP_STOP = before, owner, buyer, done).
usage: python roomshopbot.py <PSUPrivateServer.exe> <account json holding a character> <first of 4 free ports> <work folder> [--mongo <database that starts with PSUCopy>] [--stops]
    [--packets <folder>: keeps a full shop's 1323 and 130A there, to run the game's own code on]"""
import base64, collections, copy, json, os, random, shutil, socket, struct, subprocess, sys, threading, time

EXE, SRC, PORT, WORK = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4]
DB = sys.argv[sys.argv.index('--mongo') + 1] if '--mongo' in sys.argv else None
STOPS = '--stops' in sys.argv
KEEP = sys.argv[sys.argv.index('--packets') + 1] if '--packets' in sys.argv else None
MONGO = int(os.environ.get('PSU_MONGO', 'mongodb://127.0.0.1:49709').rsplit(':', 1)[1].strip('/'))      # the test database server, never the live one on 27017
if MONGO == 27017: raise SystemExit('27017 is the live database')
if DB and not DB.startswith('PSUCopy'): raise SystemExit('the database has to be a test one, PSUCopy...')
OWNER, ANNA, BERT, CARL = ('feedfacecafe0b0%d' % i for i in (1, 2, 3, 4))
NAMES = {OWNER: 'SHOPKEEP', ANNA: 'ANNA', BERT: 'BERT', CARL: 'CARL'}
SABER, SWORD, MATE, PHOTON, GOGGLES = 0x01090000, 0x01010000, 0x03010000, 0x07010000, 0x11010000
MAX = 99999999
checks = 0


def check(what, ok, *more):
    global checks
    if not ok: raise SystemExit('FAILED: %s %s' % (what, ' '.join(map(str, more))))
    checks += 1
    print('ok  ', what)


# ---- the database, no driver installed (as mongo_peek.py)
def benc(doc):
    out = b''
    for k, v in doc.items():
        n = k.encode() + b'\0'
        if isinstance(v, str): b = v.encode() + b'\0'; out += b'\x02' + n + struct.pack('<i', len(b)) + b
        elif isinstance(v, bool): out += b'\x08' + n + bytes([v])
        elif isinstance(v, int): out += b'\x10' + n + struct.pack('<i', v)
        elif isinstance(v, dict): out += b'\x03' + n + benc(v)
    return struct.pack('<i', len(out) + 5) + out + b'\0'


def bdec(b, at=0, array=False):
    end, out = at + struct.unpack_from('<i', b, at)[0] - 1, {}
    at += 4
    while at < end:
        t, z = b[at], b.index(b'\0', at + 1)
        k, at = b[at + 1:z].decode(), z + 1
        if t == 1: v = struct.unpack_from('<d', b, at)[0]; at += 8
        elif t == 2: n = struct.unpack_from('<i', b, at)[0]; v = b[at + 4:at + 3 + n].decode(); at += 4 + n
        elif t in (3, 4): v = bdec(b, at, t == 4); at += struct.unpack_from('<i', b, at)[0]
        elif t == 5: at += 5 + struct.unpack_from('<i', b, at)[0]; v = None
        elif t == 7: at += 12; v = None
        elif t == 8: v = bool(b[at]); at += 1
        elif t in (9, 0x11, 0x12): v = struct.unpack_from('<q', b, at)[0]; at += 8
        elif t == 10: v = None
        elif t == 16: v = struct.unpack_from('<i', b, at)[0]; at += 4
        else: raise SystemExit('bson type %d' % t)
        out[k] = v
    return list(out.values()) if array else out


def mongo(cmd):
    s = socket.create_connection(('127.0.0.1', MONGO), 5)
    b = struct.pack('<i', 0) + b'\0' + benc(cmd)
    s.sendall(struct.pack('<iiii', len(b) + 16, 1, 0, 2013) + b)
    def exact(n):
        r = b''
        while len(r) < n: r += s.recv(n - len(r)) or sys.exit('mongod hung up')
        return r
    n = struct.unpack('<i', exact(4))[0]
    r = bdec(exact(n - 4), 17)
    s.close()
    if not r.get('ok'): raise SystemExit('mongod: %s' % r.get('errmsg'))
    return r


def drop():
    if not DB: return
    for d in mongo({'listDatabases': 1, 'nameOnly': 1, '$db': 'admin'})['databases']:
        if d['name'] == DB or d['name'].startswith(DB + '-'): mongo({'dropDatabase': 1, '$db': d['name']})


# ---- the server
class Server:
    def __init__(s): s.p = None

    def start(s, stop=''):
        with open(WORK + '/server.ini', 'w') as f:
            f.write('mongo_uri =%s\nmongo_db = %s\ngame_dir = %s\napi_port = %d\npatch_port = %d\nlogin_port = %d\ngame_port = %d\n'
                    % (' mongodb://127.0.0.1:%d' % MONGO if DB else '', DB or '', os.path.abspath(WORK + '/game').replace('\\', '/'), PORT, PORT + 1, PORT + 2, PORT + 3))
        env = dict(os.environ, MELTY_NET_DIR=os.path.abspath(WORK), PSU_SHOP_STOP=stop)
        s.log = open(WORK + '/out.log', 'a')
        s.p = subprocess.Popen([EXE, '--server'], stdout=s.log, stderr=s.log, env=env)
        for _ in range(200):
            try: socket.create_connection(('127.0.0.1', PORT + 3), 1).close(); return
            except OSError: time.sleep(0.2)
            if s.p.poll() is not None: raise SystemExit('the server stopped; see ' + WORK + '/out.log')
        raise SystemExit('the server did not start')

    def kill(s):
        if s.p and s.p.poll() is None: s.p.kill()
        if s.p: s.p.wait(180); s.log.close()
        s.p = None


server = Server()


def path(x): return WORK + '/accounts/' + x + '.json'
def load(x): return json.load(open(path(x), encoding='utf-8'))
def store(x, a): open(path(x), 'w', encoding='utf-8').write(json.dumps(a, separators=(',', ':')).replace('/Date(', '\\/Date(').replace(')/', ')\\/'))      # as .NET writes dates


def saved():
    """What is kept, whatever holds it: {xuid: (bag, storage, shop, Meseta carried, in the mag, in the till, sales left open)}, items as (code, grind, element, count)."""
    out = {}
    if DB: docs = {d['_id']: d for d in mongo({'find': 'PSU', 'filter': {}, 'batchSize': 1000, '$db': DB})['cursor']['firstBatch']}
    for x in NAMES:
        if DB:
            c = docs[x]['characters'][0]
            m = next(iter(mongo({'find': NAMES[x], 'filter': {}, '$db': DB + '-Mags'})['cursor']['firstBatch']), {})
            shop = m.get('shop') or {}
            it = lambda i: (int(i['item'], 16), i.get('grind', 0), i.get('element', 0), i['count'])
            out[x] = ([(int(i['code']), i['grind'], i['element'], i['count']) for i in c['items']], [it(i) for i in m.get('storage', [])], [it(i) for i in shop.get('items', [])],
                      int(c['meseta']), int(m.get('meseta', 0)), int(shop.get('till', 0)), [(it(i['item']), int(i['price']), i['buyer']) for i in shop.get('sales', [])])
        else:
            c = load(x)['Characters'][0]
            shop = c.get('Shop') or {'Out': [], 'Till': 0, 'Sales': []}
            it = lambda i: (i['Code'], i.get('Grind', 0), i.get('Element', 0), i['Count'])
            out[x] = ([it(i) for i in c['Items']], [it(i) for i in c.get('MagStored', [])], [it(o['Item']) for o in shop['Out'] if o], c['Meseta'], c.get('MagMeseta', 0), shop['Till'],
                      [(it(i['Item']), i['Price'], i['Buyer']) for i in shop['Sales']])
    return out


def totals(wait=True):
    if wait: time.sleep(settle)
    k = saved()
    items, money = collections.Counter(), 0
    for x, (bag, stock, shop, carried, mag, till, sales) in k.items():
        for code, grind, element, n in bag + stock + shop: items[code, grind, element] += n
        money += carried + mag + till
    items[GOGGLES, 0, 0] = 0      # every bag gets a pair at the server's wish
    return +items, money


settle = 7      # the background writer's round (save_rules.json write_seconds) and a little


# ---- a player
def packet(cat, sub, size, chan=2):
    p = bytearray(size)
    p[0:4] = struct.pack('<I', size)
    p[4], p[5], p[6] = cat, sub, chan
    return p


def exact(s, n):
    b = b''
    while len(b) < n:
        c = s.recv(n - len(b))
        if not c: raise OSError('closed')
        b += c
    return b


def message(s):
    built = None
    while True:
        head = exact(s, 8)
        p = head + exact(s, struct.unpack('<I', head[:4])[0] - 8)
        if p[4] != 0x0B: return bytes(p)
        total, at = struct.unpack('<II', p[8:16])
        if at == 0: built, have = bytearray(total), 0
        built[at:at + len(p) - 16] = p[16:]
        have += len(p) - 16
        if have >= total: return bytes(built)


def cmd(p): return '%02X%02X' % (p[4], p[5])


def room_id(xuid):
    h = 2166136261
    for ch in xuid + ':0': h = (h ^ ord(ch)) * 16777619 & 0xFFFFFFFF
    return h


class Player:
    def __init__(s, xuid):
        s.xuid, s.name, s.got, s.c = xuid, NAMES[xuid], [], threading.Condition()
        l = socket.create_connection(('127.0.0.1', PORT + 2), 5); l.settimeout(20)
        message(l)
        q = packet(2, 0x19, 100); q[0x2C:0x3D] = ('X' + xuid).encode(); l.sendall(q)
        p = message(l)
        s.gid, key = struct.unpack('<II', p[0x2C:0x34]); l.close()
        s.g = socket.create_connection(('127.0.0.1', PORT + 3), 5); s.g.settimeout(None)
        threading.Thread(target=s.read, daemon=True).start()
        s.wait(None, 0)
        q = packet(2, 0x0D, 60); q[0x2C:0x34] = struct.pack('<II', s.gid, key); s.g.sendall(q)
        s.wait(None, 1)
        q = packet(2, 0x0B, 52); q[49] = 1      # to the Colony, not Your Room
        s.g.sendall(q)
        s.wait(None, 3)
        s.enter()

    def read(s):
        try:
            while True:
                p = message(s.g)
                if cmd(p) == '022D': s.g.sendall(packet(2, 0x2E, 60)); continue
                with s.c: s.got.append(p); s.c.notify_all()
        except OSError:
            with s.c: s.got.append(b'\0' * 8); s.c.notify_all()

    def wait(s, want, since, seconds=15):
        """The first packet of a kind (or any) from place 'since' on: (it, the place after it)."""
        end = time.time() + seconds
        with s.c:
            i = since
            while True:
                while i < len(s.got):
                    if s.got[i] == b'\0' * 8: raise OSError(s.name + "'s connection ended")
                    if want is None or cmd(s.got[i]) == want: return s.got[i], i + 1
                    i += 1
                if not s.c.wait(max(0.01, end - time.time())) and time.time() > end: raise SystemExit('%s never got %s (since then: %s)' % (s.name, want, [cmd(p) for p in s.got[since:]][-20:]))

    def none(s, want, since, seconds=0.6):
        time.sleep(seconds)
        return not any(cmd(p) == want for p in s.got[since:])

    def enter(s):
        at = len(s.got); s.g.sendall(packet(2, 0x1C, 44)); s.wait('0236', at)

    def act(s, kind, a=0, b=0, where=0):
        at = len(s.got)
        q = packet(0x13, 0x0D, 68); struct.pack_into('<IIII', q, 0x2C, s.gid, kind, a, b); struct.pack_into('<I', q, 0x40, where)
        s.g.sendall(q); return at

    def item(s, kind, n=0, price=0, many=0, where=0, item_id=0, block=bytes(32)):
        at = len(s.got)
        q = packet(0x13, 0x0F, 104); struct.pack_into('<IHHIII', q, 0x2C, s.gid, kind, n & 0xFFFF, price & 0xFFFFFFFF, many & 0xFFFFFFFF, where); struct.pack_into('<I', q, 0x44, item_id); q[0x48:0x68] = block
        s.g.sendall(q); return at

    def go(s, xuid):
        """To a room (C2S 1304), as the Vision phone and the way back do it."""
        at = len(s.got)
        q = packet(0x13, 4, 56); struct.pack_into('<I', q, 0x2C, s.gid if xuid == s.xuid else 0x40000000 | room_id(xuid) & 0x1FFFFFFF); s.g.sendall(q)
        s.wait('021B', at)
        at = len(s.got); s.enter()
        for k in (0x1A, 0x19, 0x1E): s.act(k)
        s.room = s.wait('1327', at)[0]
        s.g.sendall(packet(0x13, 0x28, 48))
        s.wait('130A' if xuid == s.xuid else '1323', at)
        s.quiet()

    def quiet(s, gap=0.25):
        n = -1
        while n != len(s.got): n = len(s.got); time.sleep(gap)

    def lists(s):
        """The owner's window opens (130D 0x0C/2 and /3): (storage, shop) as 130A has them."""
        at = s.act(0x0C, 0, 2); s.act(0x0C, 0, 3)
        _, at = s.wait('130A', at); p, _ = s.wait('130A', at)
        n = struct.unpack_from('<I', p, 0x1E74)[0]
        stock = []
        for i in range(n):
            e = p[0x1E78 + i * 0x68:]
            check_slot = struct.unpack_from('<I', e)[0]
            if check_slot != i: raise SystemExit('storage place %d says %d' % (i, check_slot))
            stock.append((struct.unpack_from('>I', e, 4)[0], struct.unpack_from('<I', e, 8)[0]))
        return stock, shop_in(p[0x34:])

    def look(s):
        """A visitor opens Shop items (130D 0x0C/2): the shop as 1323 has it."""
        at = s.act(0x0C, 0, 2)
        s.seen = shop_in(s.wait('1323', at)[0][0x2C:]); return s.seen

    def ask(s, slot, many, price=None, block=None, look=True):
        """Buy (130F kind 0x14) without waiting for the answer."""
        if look: s.look()
        e = s.seen.get(slot)
        return s.item(0x14, slot, e['price'] if price is None else price, many, block=block or (e['block'] if e else bytes(32)))

    def answer(s, at):
        while True:
            p, at = s.wait('130E', at)
            if struct.unpack_from('<I', p, 0x30)[0] == 0x13: return struct.unpack_from('<I', p, 0x38)[0]

    def buy(s, *a, **k): return s.answer(s.ask(*a, **k))
    def close(s): s.g.close()


def shop_in(b):
    """The room block's shop: {place: item}."""
    out = {'open': struct.unpack_from('<I', b, 0x5C4)[0], 'flags': struct.unpack_from('<I', b, 0xC10)[0], 'ad': b[0x48:0x140].decode('utf-16-le', 'replace').split('\0')[0]}
    for i in range(32):
        e = b[0x144 + i * 32:0x164 + i * 32]
        d = b[0x1540 + i * 0x48:0x1588 + i * 0x48]
        first = struct.unpack_from('<I', e)[0]
        if first == 0xFFFFFFFF:
            if any(e[4:]) or any(d) or any(b[0x544 + i * 4:0x548 + i * 4]): raise SystemExit('shop place %d is empty but not blank' % i)
            continue
        if first != i: raise SystemExit('shop place %d says %d' % (i, first))
        out[i] = {'code': struct.unpack_from('>I', e, 4)[0], 'count': struct.unpack_from('<I', e, 8)[0], 'price': struct.unpack_from('<I', b, 0x544 + i * 4)[0], 'block': bytes(e),
                  'name': d[:0x2E].decode('utf-16-le', 'replace').split('\0')[0], 'class': d[0x2F]}
    return out


def slots(shop): return {k: (v['code'], v['count'], v['price']) for k, v in shop.items() if isinstance(k, int)}


def seed():
    drop()
    shutil.rmtree(WORK, ignore_errors=True)
    os.makedirs(WORK + '/accounts'); os.makedirs(WORK + '/game')
    base = json.load(open(SRC, encoding='utf-8'))
    n = [0x1100]
    def thing(code, name, count=1, **k):
        n[0] += 1
        return dict({'Id': n[0], 'Code': code, 'Count': count, 'Type': code >> 24, 'Name': name, 'Technics': []}, **k)
    for x, items, meseta, shop in ((OWNER, [thing(SABER, 'Saber', Grind=5), thing(SABER, 'Saber', Element=1, ElementPercent=28), thing(SWORD, 'Sword'), thing(PHOTON, 'Photon', 50), thing(PHOTON, 'Photon', 99), thing(MATE, 'Monomate', 10)], 99995000, True),
                                   (ANNA, [thing(PHOTON, 'Photon', 5)], 50000000, False), (BERT, [thing(SWORD, 'Sword', Grind=2)], 50000000, False),
                                   (CARL, [thing(SWORD, 'Sword') for _ in range(59)], 50000000, False)):
        a = copy.deepcopy(base)
        a['Xuid'] = x; a['Characters'] = a['Characters'][:1]
        c = a['Characters'][0]
        b = bytearray(base64.b64decode(c['Block'])); b[:0x40] = NAMES[x].encode('utf-16-le').ljust(0x40, b'\0')
        c.update(Name=NAMES[x], Block=base64.b64encode(bytes(b)).decode(), Items=items, Meseta=meseta, RoomShop=shop, RoomAoti=shop, RoomId=room_id(x), Slot=0)
        store(x, a)


def put(o, code, many, price, count_before=None):
    """The owner puts out the first stored item of a code; the shop place it went to."""
    stock, shop = o.lists()
    i = next(i for i, e in enumerate(stock) if e[0] == code and e[1] >= many)
    o.item(0x11, i, price, many)
    after = o.lists()[1]
    new = [k for k in slots(after) if k not in slots(shop)]
    if len(new) != 1: raise SystemExit('putting out %08X x%d changed places %s' % (code, many, new))
    return new[0]


def warm():
    """A new database is filled at the server's first starts, and a slow disk makes it give up on MongoDB for that run: started again until it holds."""
    for _ in range(12):
        server.start(); time.sleep(1); server.kill()
        log = open(WORK + '/server.log', encoding='utf-8', errors='replace').read()
        os.remove(WORK + '/server.log')
        if 'player data: json files' not in log: return
    raise SystemExit('the test database is too slow')


def play():
    seed()
    if DB: warm()
    server.start()
    if DB:      # an account comes into the database with its first login
        for x in NAMES: Player(x).close()
        time.sleep(settle)
    o = Player(OWNER); o.go(OWNER)
    a, b = Player(ANNA), Player(BERT)
    before = totals()
    print('at the start: %d Meseta, %s' % (before[1], dict(before[0])))

    # ---- the owner
    ad = 'Cheap sabers!'
    q = packet(0x13, 0x19, 296); q[0x30:0x128] = ad.encode('utf-16-le').ljust(0xF8, b'\0'); o.g.sendall(q)
    for i in [i for i in load(OWNER)['Characters'][0]['Items'] if i['Code'] in (SABER, SWORD, PHOTON, MATE) and not i['Equipped']] if not DB else BAG:
        o.item(0, i['Count'], item_id=i['Id'], block=struct.pack('<I', i['Id']) + struct.pack('>I', i['Code']) + struct.pack('<I', i['Count']) + bytes(20))
    o.act(0x0A, 0, 99990000)
    stock, shop = o.lists()
    check('everything stored, nothing for sale', len(stock) == 6 and not slots(shop) and shop['open'] == 1 and shop['flags'] == 1 and shop['ad'] == ad, stock, shop)
    at = o.act(0x10)
    p, _ = o.wait('130E', at)
    check('the shop window hears how many visitors there were (130E kind 2)', struct.unpack_from('<I', p, 0x30)[0] == 2)
    codes = [c for c, _ in stock]
    five = codes.index(SABER)
    for what, args in (('price 0', (five, 0, 1)), ('a price of 100,000,000', (five, 100000000, 1)), ('none of it', (five, 5, 0)), ('-1 of it', (five, 5, -1)), ('two sabers in one', (five, 5, 2)),
                       ('more than there is', (codes.index(MATE), 5, 11)), ('a billion', (codes.index(MATE), 5, 10 ** 9)), ('an empty place', (6, 5, 1)), ('place 65535', (0xFFFF, 5, 1))):
        o.item(0x11, *args); s2, h2 = o.lists()
        check('refused: putting out ' + what, s2 == stock and not slots(h2))
    o.item(0x11, five, 1500, 1); o.item(0x11, five, 1500, 1)
    stock, shop = o.lists()
    check('a saber put out, the same packet twice puts out one', slots(shop) == {0: (SABER, 1, 1500)} and len(stock) == 5, slots(shop), stock)
    check('its grind is on it', shop[0]['block'][0x12] >> 4 == 5 or shop[0]['block'][0x12] & 0xF == 5 or 5 in shop[0]['block'][0xC:], shop[0]['block'].hex())
    check('its name and class are in the second list of details', shop[0]['name'] == 'Saber' and shop[0]['class'] == 1)
    m = put(o, MATE, 4, 100)
    stock, shop = o.lists()
    check('4 of 10 mates out, 6 stay', slots(shop)[m] == (MATE, 4, 100) and (MATE, 6) in stock)
    o.item(0x12, m, 250, -1); check('a new price', slots(o.lists()[1])[m] == (MATE, 4, 250))
    for bad in (0, 100000000): o.item(0x12, m, bad, -1); check('refused: a price of %d' % bad, slots(o.lists()[1])[m] == (MATE, 4, 250))
    o.item(0x12, m, -1, 1); o.item(0x12, m, -1, 1)
    stock, shop = o.lists(); check('one mate back into storage onto its stack, once', slots(shop)[m] == (MATE, 3, 250) and (MATE, 7) in stock, stock)
    for bad in (0, 4, 10 ** 9): o.item(0x12, m, -1, bad); check('refused: %d mates back' % bad, slots(o.lists()[1])[m] == (MATE, 3, 250))
    o.act(0x11, m, 0x12345678); o.act(0x11, m, 1)
    stock, shop = o.lists(); check('the rest back, all of it whatever +0x38 says, once', m not in shop and (MATE, 10) in stock, stock)
    o.act(0x11, 40); o.act(0x11, 5); o.act(0x12, 0)
    check('nothing from an empty place, and closing changes nothing', o.lists() == (stock, shop))
    check('nothing lost or doubled', totals() == before, totals(False))

    # ---- buying
    a.go(OWNER); b.go(OWNER)
    check("a visitor's room says it is somebody else's (1327 +0x2C)", struct.unpack_from('<I', a.room, 0x2C)[0] == (0x40000000 | room_id(OWNER) & 0x1FFFFFFF))
    check('no visitor ever gets the storage (130A)', not any(cmd(p) == '130A' for p in a.got + b.got))
    m = put(o, MATE, 10, 100)
    shop = a.look(); check('the visitor sees what the owner sees', slots(shop) == slots(o.lists()[1]) and shop['ad'] == ad and shop[0]['block'] == o.lists()[1][0]['block'])
    at = a.ask(m, 3)
    check('3 of 10 mates bought', a.answer(at) == 1 and a.wait('0106', at)[0] and slots(a.look())[m] == (MATE, 7, 100))
    at = a.ask(0, 1); check('the saber bought', a.answer(at) == 1)
    p = a.wait('0106', at)[0]
    check('it comes with its grind', shop[0]['block'][0xC:0x20] in p, p.hex())
    a.look(); a.ask(m, 1, look=False); at = a.ask(m, 1, look=False)
    a.wait('130E', at); time.sleep(0.5)
    check('the same purchase twice: once, then sold out', slots(a.look())[m] == (MATE, 6, 100) and [struct.unpack_from('<I', p, 0x38)[0] for p in a.got[at - 1:] if cmd(p) == '130E'] == [1, 0], slots(a.seen))
    w = put(o, SABER, 1, 7000)
    for what, args in (('nobody\'s place', dict(slot=9, many=1, price=5)), ('place 65535', dict(slot=65535, many=1, price=5)), ('none', dict(slot=m, many=0)), ('-1', dict(slot=m, many=-1)), ('a billion', dict(slot=m, many=10 ** 9)),
                       ('more than there is', dict(slot=m, many=7)), ('another price', dict(slot=m, many=1, price=1)), ('another item', dict(slot=m, many=1, block=shop[0]['block'])), ('two of one weapon', dict(slot=w, many=2)),
                       ('a count that overflows 32 bits', dict(slot=m, many=0x28F5C29))):
        check('sold out: ' + what, a.buy(**args) == 0)
    check('and the shop is as it was', slots(a.look())[m] == (MATE, 6, 100) and slots(a.seen)[w] == (SABER, 1, 7000))
    b.look(); o.lists(); o.item(0x12, m, 101, -1); check('sold out: the price went up meanwhile', b.buy(m, 1, look=False) == 0)
    b.look(); o.lists(); o.act(0x11, w); w2 = put(o, SWORD, 1, 7000); check('the place is used again', w2 == w)
    check('sold out: the item was swapped for another', b.buy(w, 1, look=False) == 0)
    o.lists(); o.act(0x11, w); w = put(o, SABER, 1, 7000)
    b.look(); o.lists(); o.act(0x11, w); w = put(o, SABER, 1, 7000); check('sold out: taken back and put out again, the same item at the same price', b.buy(w, 1, look=False) == 0)
    o.lists(); o.item(0x12, w, MAX, -1); o.lists()
    check('sold out: not enough Meseta', b.buy(w, 1) == 0)
    o.item(0x12, w, 7000, -1); o.lists()
    at = o.item(0x14, w, 7000, 1, block=shop[0]['block']); check('nobody buys from themselves', o.answer(at) == 0)
    check('nothing lost or doubled', totals() == before, totals(False), before)

    if KEEP:
        a.look(); at = o.act(0x0C, 0, 3); p = o.wait('130A', at)[0]
        open(KEEP + '/1323.bin', 'wb').write(next(p for p in reversed(a.got) if cmd(p) == '1323')); open(KEEP + '/130a.bin', 'wb').write(p)

    # ---- what a visitor may not do
    held = saved()
    theirs = held[BERT]
    for k in (0, 2, 3, 4, 5, 6, 7, 10, 11, 12, 13, 14, 15, 16, 0x11, 0x12, 0x13): b.item(k, 0, 5, 1, item_id=0x1107, block=struct.pack('<I', 0x1107) + bytes(28))
    for k in (0, 1, 2, 3, 4, 6, 8, 10, 11, 14, 15, 0x11, 0x12, 0x14, 0x18): b.act(k, 1, 1)
    time.sleep(1); at = b.act(0x15); check('the feeding window is told no (level 99)', struct.unpack_from('<III', b.wait('130E', at)[0], 0x30) == (0x11, 1, 99))
    q = packet(0x13, 0x0B, 56); struct.pack_into('<HHI', q, 0x30, 0, 0, 0x1107); b.g.sendall(q)
    at = b.act(7); time.sleep(1)
    kinds = collections.Counter(struct.unpack_from('<H', p, 0x30)[0] for p in b.got[at:] if cmd(p) == '131B')
    check('the synthesis window hears all 32 boards, 32 products and 128 materials', kinds == {0: 32, 2: 32, 1: 128}, kinds)
    at = b.act(0x16); check('the storage question is answered', b.wait('130E', at)[0])
    time.sleep(settle); now = saved()
    check("a visitor's other packets changed nothing of the owner's", now[OWNER][:3] == held[OWNER][:3] and now[OWNER][4:] == held[OWNER][4:], now[OWNER], held[OWNER])
    check('nor of their own', now[BERT] == theirs, now[BERT], theirs)

    # ---- at the same moment
    wins = []
    o.lists(); o.act(0x11, w); w = put(o, PHOTON, 1, 7000)
    for i in range(12):
        a.look(); b.look()
        go = threading.Barrier(2); res = {}
        def one(p):
            go.wait(); time.sleep(random.random() * 0.004); res[p.name] = p.buy(w, 1, look=False)
        t = [threading.Thread(target=one, args=(p,)) for p in (a, b)]; [x.start() for x in t]; [x.join() for x in t]
        if sorted(res.values()) != [0, 1]: raise SystemExit('two at once: %s' % res)
        wins.append(max(res, key=res.get))
        w = put(o, PHOTON, 1, 7000)
    check('two visitors after the last one, %d times: always one of them (%s)' % (len(wins), wins), len(wins) == 12)
    ph = put(o, PHOTON, max(c for k, c in o.lists()[0] if k == PHOTON), 10)
    back = 0
    for i in range(20):
        a.look(); b.look(); o.lists()
        go = threading.Barrier(3); res = {}
        n = slots(a.seen)[ph][1]
        def one(p):
            go.wait(); time.sleep(random.random() * 0.01); res[p.name] = p.buy(ph, 2, look=False)
        def off():
            go.wait(); time.sleep(random.random() * 0.01); o.act(0x11, ph)
        t = [threading.Thread(target=one, args=(p,)) for p in (a, b)] + [threading.Thread(target=off)]; [x.start() for x in t]; [x.join() for x in t]
        left = slots(o.lists()[1])
        if ph in left: raise SystemExit('taking it back did nothing: %s' % left)
        if sum(res.values()) < 2: back += 1
        ph = put(o, PHOTON, max(c for k, c in o.lists()[0] if k == PHOTON), 10)
        if slots(o.lists()[1])[ph][1] < 6: break
    check('the owner taking it back while two buy: in %d of %d rounds somebody came too late, nothing went wrong' % (back, i + 1), back > 0)
    check('nothing lost or doubled', totals() == before, totals(False), before)

    # ---- a full bag, a full mag, a room that isn't a shop
    c = Player(CARL); c.go(OWNER)
    sw = put(o, SWORD, 1, 5)
    check('sold out: the bag is full', c.buy(sw, 1) == 0 and c.buy(ph, 1) == 0 and slots(c.look())[sw] == (SWORD, 1, 5))
    c.close()
    a.go(ANNA); a.item(0, 1, item_id=0, block=bytes(32))
    a.item(0x11, 0, 5, 1); a.item(0x12, 0, 5, 1); a.act(0x11, 0); at = a.item(0x14, 0, 5, 1)
    check('a room that is no shop room sells nothing', a.answer(at) == 0 and not saved()[ANNA][2])
    a.go(OWNER)
    k = saved()[OWNER]
    check('what was sold is in the till (%d), the mag has %d' % (k[5], k[4]), k[5] > 9999 and k[4] == 99990000, k[4:6])
    at = o.act(0x0C, 0, 0); p = o.wait('1327', at)[0]; time.sleep(settle); k2 = saved()[OWNER]
    check('it fills the mag to %d once they look, the rest stays in the till (%d)' % (k2[4], k2[5]), k2[4] == MAX and k2[5] == k[5] - 9999 and struct.unpack_from('<I', p, 0x80)[0] == MAX, k2[4:6])
    o.act(0x0B, 0, 1000000); at = o.act(0x0C, 0, 0); p = o.wait('1327', at)[0]; time.sleep(settle); k3 = saved()[OWNER]
    check('and follows as soon as there is room', k3[5] == 0 and k3[4] == MAX - 1000000 + k2[5], k3[4:6])

    # ---- the owner is away; the buyer is cut off
    o.close(); time.sleep(0.5)
    was = slots(a.look())[ph][1]
    check('bought from an owner who is offline', a.buy(ph, 1) == 1 and slots(b.look())[ph][1] == was - 1)
    a.ask(ph, 1); a.close(); time.sleep(1)
    check('a buyer cut off right after asking', slots(b.look())[ph][1] in (was - 1, was - 2))
    o = Player(OWNER); o.go(OWNER)
    check('the owner comes back to the same shop', slots(o.lists()[1])[ph][1] == slots(b.look())[ph][1])
    at = len(o.got); check('and hears of the next sale', b.buy(ph, 1) == 1 and b'B\0E\0R\0T\0 \0b\0' in o.wait('0304', at)[0])
    check('nothing lost or doubled', totals() == before, totals(False), before)
    server.kill(); check('nor by stopping the server', totals(False) == before)
    return before, ph


def crash(before, ph):
    """A server stopped in the middle of a sale: from what the files say then, and really stopped."""
    if not DB:
        old = {x: open(path(x), encoding='utf-8').read() for x in NAMES}
        server.start(); b = Player(BERT); b.go(OWNER)
        check('one more sale', b.buy(ph, 1) == 1); time.sleep(settle); server.kill()
        new = {x: open(path(x), encoding='utf-8').read() for x in NAMES}
        own, buyer = json.loads(new[OWNER]), json.loads(new[BERT])
        shop = own['Characters'][0]['Shop']
        note = {'No': 77, 'Price': shop['Out'][ph]['Price'], 'Buyer': BERT, 'BuyerName': NAMES[BERT], 'BuyerSlot': 0, 'Item': dict(shop['Out'][ph]['Item'], Count=1)}
        shop['Sales'] = [note]
        for what, theirs in (("stopped before the buyer's save: the sale is finished at their login", json.loads(old[BERT])), ("stopped after it: only the note goes", buyer)):
            if theirs is buyer: theirs['Characters'][0]['ShopGot'] = [77]
            store(OWNER, own); store(BERT, theirs); store(ANNA, json.loads(new[ANNA]))
            server.start(); b = Player(BERT); time.sleep(settle); server.kill(); k = saved()
            check(what, totals(False) == before and not k[OWNER][6], totals(False), before, k[OWNER][6])
            server.start(); b = Player(BERT); time.sleep(settle); server.kill()
            check('and once only', totals(False) == before and load(BERT)['Characters'][0]['ShopGot'] == [])
    if not STOPS: return
    for stop, sold in (('before', 0), ('owner', 1), ('buyer', 1), ('done', 1)):
        for away in (False, True):
            k = saved()[OWNER]; n = sum(i[3] for i in k[2] if i[0] == PHOTON)
            server.start(stop)
            if not away: o = Player(OWNER); o.go(OWNER)
            b = Player(BERT); b.go(OWNER); b.ask(ph, 1)
            server.p.wait(180); server.kill()
            k = saved()[OWNER]; left = sum(i[3] for i in k[2] if i[0] == PHOTON)
            check('stopped dead at "%s", owner %s: %d sold, %d note' % (stop, 'away' if away else 'there', n - left, len(k[6])), n - left == sold and len(k[6]) == (1 if stop in ('owner', 'buyer') else 0))
            server.start(); b = Player(BERT); time.sleep(settle); server.kill()
            check('and whole again after their next login', totals(False) == before and not saved()[OWNER][6], totals(False), before)


BAG = [{'Id': 0x1101 + i, 'Code': c, 'Count': n} for i, (c, n) in enumerate(((SABER, 1), (SABER, 1), (SWORD, 1), (PHOTON, 50), (PHOTON, 99), (MATE, 10)))]
try:
    crash(*play())
    print('roomshopbot: all %d checks passed%s' % (checks, ' on MongoDB' if DB else ''))
finally:
    server.kill()
    drop()
