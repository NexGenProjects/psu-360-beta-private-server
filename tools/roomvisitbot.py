"""Fake players who visit each other's rooms from the Vision phone (added 2026-12-25): shop search by name, ad, item and recommended, going in with the
owner in the game and not, both seeing each other, the way home, the visitor log and visited rooms, the room lock, refusals, an owner who comes into the
game while a visitor stands in their room, and a server restart.
usage: python -I tools/roomvisitbot.py <account json holding a character> [host] ; PSU_LOGIN_PORT, PSU_GAME_PORT as roombot.py; PSU_TEST_ACCOUNTS=<the
server's data/accounts folder>, where it writes its players before the first of them connects (a fresh test server only).
PSU_VISIT_PART=2: the second run, after the server was started again on the same folder. PSU_PHONE_OUT=<folder> keeps the answers as the game got them."""
import base64, json, os, re, socket, struct, sys, time

SRC = sys.argv[1]
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
FOLDER = os.environ['PSU_TEST_ACCOUNTS']
OUT = os.environ.get('PSU_PHONE_OUT')
PART = os.environ.get('PSU_VISIT_PART', '1')
ANNA, BEN, CARA, DORA = ('feedfacecafe01%02d' % i for i in range(1, 5))
SHOP, PLAIN, TICKET = 8400, 8300, 0x0B021900
DOOR = {SHOP: (-203.0, 92.0), PLAIN: (-116.0, 20.0)}      # where a visitor comes in (Lobby.ArriveInRoom)


def recv_exact(s, n):
    b = b''
    while len(b) < n:
        c = s.recv(n - len(b))
        if not c:
            raise SystemExit('connection closed')
        b += c
    return b


def packet(cat, sub, size, chan=2):
    p = bytearray(size)
    p[0:4] = struct.pack('<I', size)
    p[4], p[5], p[6] = cat, sub, chan
    return p


cmd = lambda p: '%02X%02X' % (p[4], p[5])
u32 = lambda b, at: struct.unpack('<I', b[at:at + 4])[0]
text = lambda b: b.decode('utf-16-le').split('\0')[0]
wide = lambda t, n: t.encode('utf-16-le').ljust(n, b'\0')


def make(xuid, name, **more):
    """An account file with one character."""
    a = json.load(open(SRC, encoding='utf-8'))
    c = a['Characters'][0]
    block = bytearray(base64.b64decode(c['Block']))
    block[:0x40] = wide(name, 0x40)
    if 'looks' in more:
        block[0x40], block[0x41] = more.pop('looks')
    a.update(Xuid=xuid, Gamertag='', Characters=[c])
    if 'ad' in more:
        more['MagText'] = base64.b64encode(wide(more.pop('ad'), 0xF8)).decode()
    c.update(Slot=0, Name=name, Block=base64.b64encode(block).decode(), **more)
    keep(xuid, a)


def keep(xuid, a):
    """The account file, its dates the way the server's serializer reads them."""
    body = re.sub(r'/Date\((-?\d+)\)/', r'\\/Date(\1)\\/', json.dumps(a))
    open(os.path.join(FOLDER, xuid + '.json'), 'w', encoding='utf-8').write(body)


def shop(xuid, *goods):
    """A room's shop as the account file keeps it (RoomShops.cs)."""
    out = [dict(No=i + 1, Price=price, Item=dict(Id=0, Code=code, Count=1, Type=code >> 24, Name=name, Technics=[])) for i, (code, name, price) in enumerate(goods)]
    return dict(Id=xuid + '-shop', Home=xuid, Room=0, Version=1, Out=out + [None] * (32 - len(out)), Till=0, Sales=[])


class Player:
    def __init__(self, xuid, field=False):
        self.xuid = xuid
        s = socket.create_connection((HOST, int(os.environ.get('PSU_LOGIN_PORT', 12020))), 5)
        self.g = s
        self.recv()
        q = packet(2, 0x19, 100)
        q[0x2C:0x3D] = ('X' + xuid).encode()
        s.sendall(q)
        self.gid, key = struct.unpack('<II', self.recv()[0x2C:0x34])
        s.close()
        self.g = socket.create_connection((HOST, int(os.environ.get('PSU_GAME_PORT', 12061))), 5)
        self.g.settimeout(8)
        self.recv()
        q = packet(2, 0x0D, 60)
        q[0x2C:0x34] = struct.pack('<II', self.gid, key)
        self.g.sendall(q)
        self.recv()
        sel = packet(2, 0x0B, 52)
        sel[49] = field
        self.g.sendall(sel)
        self.recv(), self.recv()
        self.enter()

    def frame(self):
        head = recv_exact(self.g, 8)
        return head + recv_exact(self.g, struct.unpack('<I', head[:4])[0] - 8)

    def recv(self):
        built, have = None, 0
        while True:
            p = self.frame()
            if p[4] == 0x0B:
                total, at = struct.unpack('<II', p[8:16])
                if at == 0:
                    built, have = bytearray(total), 0
                built[at:at + len(p) - 16] = p[16:]
                have += len(p) - 16
                if have < total:
                    continue
                p = bytes(built)
            if cmd(p) == '022D':
                self.g.sendall(packet(2, 0x2E, 60))
            return p

    def until(self, *want):
        self.seen = {}
        while True:
            try:
                p = self.recv()
            except socket.timeout:
                raise AssertionError('no %s; got %s' % ('/'.join(want), list(self.seen)))
            self.seen.setdefault(cmd(p), []).append(p)
            if cmd(p) in want:
                return p

    def quiet(self, wait=0.6):
        """Whatever comes in the next moment, by command."""
        got = {}
        self.g.settimeout(wait)
        try:
            while True:
                p = self.recv()
                got.setdefault(cmd(p), []).append(p)
        except socket.timeout:
            pass
        self.g.settimeout(8)
        return got

    def act(self, kind, what=0, count=0):
        q = packet(0x13, 0x0D, 68)
        q[0x2C:0x3C] = struct.pack('<IIII', self.gid, kind, count, what)
        self.g.sendall(q)

    def enter(self):
        """The game is ready to go there: the place loads; a room asks its three questions, gets the room, and says it is done."""
        self.g.sendall(packet(2, 0x1C, 44))
        self.until('0236')
        got = self.seen
        self.map = u32(got['0205'][0], 0x34)
        mine = [p for p in got['0201'] if u32(p, 0x10) == self.gid][0][0x2C:]
        self.pos = struct.unpack('<3f', mine[0x2C:0x38])
        self.turn = struct.unpack('<H', mine[0x2A:0x2C])[0] / 182.0416
        self.others = [text(got['0233'][0][0x30 + i * 0x2CC + 0x50:][:0x40]) for i in range(u32(got['0233'][0], 0x2C))] if '0233' in got else []
        self.room = got.get('1327', [None])[0]
        self.early = '1327' in got
        if self.map not in (SHOP, PLAIN):
            return self
        self.shop = None
        self.act(0x1A)
        self.act(0x19)
        assert self.early or '1327' not in self.quiet(0.15), 'the room came before it was asked for'
        self.act(0x1E)
        if not self.early:
            self.room = self.until('1327')
            self.shop = self.seen.get('1323', [None])[0]
            assert self.map != SHOP or self.shop, 'no shop before the shop room'
        self.g.sendall(packet(0x13, 0x28, 48))
        self.store = self.until('130A', '1323')
        return self

    owner = property(lambda self: text(self.room[0x34:0x74]))
    room_gid = property(lambda self: u32(self.room, 0x2C))

    def ask(self, gid, slot=0, number=None):
        q = packet(0x13, 4, 56)
        q[0x2C:0x31] = struct.pack('<IB', gid, slot)
        q[0x34:0x36] = struct.pack('<H', 0 if number is None else number + 1)
        self.g.sendall(q)

    def go(self, gid, slot=0, number=None):
        was = self.map
        self.ask(gid, slot, number)
        p = self.until('021B', '1326')
        assert cmd(p) == '021B', ('refused', p[0x30])
        self.enter()
        if was in (SHOP, PLAIN):
            assert not self.early, 'a room entered from a room got its 1327 before the game asked'
        return self

    def refused(self, gid, slot=0, number=None):
        self.ask(gid, slot, number)
        p = self.until('021B', '1326')
        assert cmd(p) == '1326', 'let in'
        return p[0x30]

    def home(self):
        return self.go(self.gid)

    def say(self, words):
        t = (words + '\0').encode('utf-16-le')
        q = packet(3, 4, (0x44 + len(t) + 3) & ~3)
        q[0x3F] = len(t) // 2
        q[0x44:0x44 + len(t)] = t
        self.g.sendall(q)

    def walk(self, x, z):
        q = packet(5, 0x14, 0x60)
        q[0x2C:0x30] = struct.pack('<I', self.gid)
        q[0x38:0x44] = struct.pack('<3f', x, 0, z)
        self.g.sendall(q)

    def search(self, kind, words=''):
        q = packet(0x13, 0x13, 120)
        q[0x2C:0x38] = struct.pack('<IHHI', self.gid, kind, 0, 1)
        q[0x38:0x78] = wide(words, 0x40)[:0x40]
        self.g.sendall(q)
        p = self.until('1314')
        assert len(p) == 0x26A8 and struct.unpack('<H', p[0x32:0x34])[0] == kind
        rows = [p[0x38 + i * 0x148:][:0x148] for i in range(u32(p, 0x34))]
        self.kept('1314-%d' % kind, p)
        return {text(r[:0x40]): dict(race=r[0x40], sex=r[0x41], gid=u32(r, 0x48), slot=u32(r, 0x4C), ad=text(r[0x50:0x148])) for r in rows}

    def visitors(self):
        self.act(0x0D, 4)
        p = self.until('1320')
        assert len(p) == 0x674
        self.kept('1320', p)
        rows = [p[0x34 + i * 0x50:][:0x50] for i in range(u32(p, 0x30))]
        return [(text(r[0x10:0x50]), u32(r, 8), (struct.unpack('<H', r[:2])[0], r[2] + 1, r[3], r[4], r[5])) for r in rows]

    def visited(self):
        self.act(0x0D, 3)
        p = self.until('1321')
        assert len(p) == 0x19D4
        self.kept('1321', p)
        rows = [p[0x34 + i * 0x148:][:0x148] for i in range(u32(p, 0x30))]
        return [(text(r[0x10:0x50]), u32(r, 8), (r[0xD], r[0xE]), text(r[0x50:0x148])) for r in rows]

    def lock(self, what, number=0):
        q = packet(2, 0x37, 52)
        q[0x2C] = what
        q[0x30:0x32] = struct.pack('<H', number + 1 if what == 1 else 0)
        self.g.sendall(q)
        while True:      # a 'ready' answer of the room may still be on its way (130E kind 0x12)
            p = self.until('130E')
            if u32(p, 0x30) == 0x17:
                break
        flag = u32(p, 0x38)
        return flag, struct.unpack('<h', self.until('0238')[0x2C:0x2E])[0] - 1 if what == 0 else None

    def kept(self, name, p):
        if OUT:
            open(os.path.join(OUT, name + '.bin'), 'wb').write(p)

    def bye(self):
        self.g.close()
        time.sleep(0.5)


def saved(xuid, wait=9):
    """The account as the server wrote it, once every waiting save is written (save_rules.json write seconds)."""
    time.sleep(wait)
    return json.load(open(os.path.join(FOLDER, xuid + '.json'), encoding='utf-8'))['Characters'][0]


def near(p, spot):
    return abs(p.pos[0] - spot[0]) < 0.1 and abs(p.pos[2] - spot[1]) < 0.1


def first():
    make(ANNA, 'ANNA', RoomAoti=True, RoomShop=True, ad='Fresh Monomates, open all day', looks=(1, 1), Shop=shop(ANNA, (0x01090000, 'Saber', 900), (0x03010000, 'Monomate', 25)))
    make(BEN, 'BEN', RoomAoti=True, RoomShop=True, ad='Swords and more', looks=(0, 0))
    make(CARA, 'Cara the Great', RoomAoti=True, RoomShop=True, looks=(2, 1), Shop=shop(CARA, (0x03010000, 'Monomate', 20)))
    make(DORA, 'DORA', RoomAoti=True, looks=(3, 1), Items=[dict(Id=0x1101, Code=TICKET, Count=1, Type=0x0B, Name='Open Shop', Technics=[])])

    ben = Player(BEN)
    assert ben.map == SHOP and ben.owner == 'BEN' and ben.room_gid == ben.gid, (ben.map, ben.owner)
    print('BEN is in his own shop room, ANNA, CARA and DORA have never been in the game')
    found = ben.search(0, 'ann')
    assert list(found) == ['ANNA'], found
    anna = found['ANNA']
    assert (anna['race'], anna['sex'], anna['slot'], anna['ad']) == (1, 1, 0, 'Fresh Monomates, open all day'), anna
    assert list(ben.search(0, 'E GRE')) == ['Cara the Great'] and ben.search(0, 'dora') == {} and ben.search(0, 'zz') == {} and ben.search(0) == {}
    assert ben.search(0, 'ben')['BEN']['gid'] == ben.gid, 'his own shop goes by his own number'
    assert list(ben.search(1, 'MONOMATE')) == ['ANNA'] and ben.search(1, 'spear') == {}
    assert list(ben.search(4, 'sab')) == ['ANNA'] and sorted(ben.search(4, 'MONO')) == ['ANNA', 'Cara the Great'] and ben.search(4, 'swords') == {}
    assert sorted(ben.search(5, 'left over')) == ['ANNA', 'Cara the Great'], "BEN's own empty shop isn't recommended"
    assert ben.search(2, 'ann') == {} and ben.search(14, 'ann') == {}
    print('searches by name, ad, item and recommended answered; DORA, without a shop room, is never found')

    # into an absent owner's room
    ben.walk(10, 20)
    assert ben.refused(0x12345678) not in (0, 4) and ben.refused(0x7D000005) not in (0, 4) and ben.refused(ben.gid + 1) not in (0, 4)
    ben.go(anna['gid'])
    assert (ben.map, ben.owner, ben.room_gid) == (SHOP, 'ANNA', anna['gid']) and ben.others == [], (ben.map, ben.owner)
    assert near(ben, DOOR[SHOP]) and round(ben.turn) == 180, (ben.pos, ben.turn)
    assert cmd(ben.store) == '1323', "a visitor never gets the owner's storage"
    assert u32(ben.room, 0x80) == 0, "nor sees the owner's Meseta"
    assert text(ben.shop[0x2C + 0x48:][:0xF8]) in ('', 'Fresh Monomates, open all day') and u32(ben.shop, 0x2C + 0x5C4) == 1
    print("BEN is in ANNA's room while she is away, inside the street door; the refusals before that said so")

    # what is the owner's stays the owner's
    before = open(os.path.join(FOLDER, ANNA + '.json'), encoding='utf-8').read()
    ben.walk(-200, 50)
    for kind in (0, 4, 7, 9, 10, 11, 0x18):
        ben.act(kind, 1, 1)
    q = packet(0x13, 0x0B, 56)
    q[0x30:0x38] = struct.pack('<HHI', 0, 0xFFFF, 0xFFFFFFFF)
    ben.g.sendall(q)
    for kind in (0, 4, 0x11, 0x13):
        q = packet(0x13, 0x0F, 104)
        q[0x30:0x34] = struct.pack('<HH', kind, 1)
        ben.g.sendall(q)
    q = packet(2, 0x37, 52)
    q[0x2C], q[0x30] = 1, 5
    ben.g.sendall(q)
    got = ben.quiet()
    assert not {'130C', '0106', '1312', '0238', '130A'} & set(got), list(got)
    print("the owner's packets from a visitor did nothing:", sorted(got))

    # she comes into the game: the same room, the same data
    anna_ = Player(ANNA)
    assert anna_.map == SHOP and anna_.others == ['BEN'] and anna_.room_gid == anna_.gid, (anna_.map, anna_.others)
    came = ben.until('0201')
    assert text(came[0x2C + 0x50:][:0x40]) == 'ANNA'
    print('ANNA comes home while BEN stands there: one room, both see each other')
    log = anna_.visitors()
    assert len(log) == 1 and log[0][0] == 'BEN', log
    now = time.localtime()
    assert log[0][2][:3] == (now.tm_year, now.tm_mon, now.tm_mday), log
    ben_room = log[0][1]
    ad = packet(0x13, 0x19, 300)
    ad[0x30:0x128] = wide('Half price today', 0xF8)
    anna_.g.sendall(ad)
    anna_.quiet(0.3)
    assert ben.search(1, 'half price')['ANNA']['ad'] == 'Half price today'
    print("her log has BEN's visit, and her new ad is found at once")

    # home again, to where he stood; and back: the same visit
    ben.home()
    assert (ben.map, ben.owner, ben.room_gid) == (SHOP, 'BEN', ben.gid) and near(ben, (10, 20)), (ben.map, ben.pos)
    gone = anna_.until('0204')
    assert u32(gone, 0x2C) == ben.gid
    assert ben.visited() == [('ANNA', anna['gid'], (1, 1), 'Half price today')], ben.visited()
    assert ben.visitors() == [], 'his own visits are not in his log'
    ben.go(anna['gid'])
    assert ben.others == ['ANNA'] and near(ben, DOOR[SHOP]) and len(anna_.visitors()) == 1
    print('BEN went home to his own spot; a second visit soon after is the same row')
    anna_.go(ben_room)
    assert (anna_.owner, anna_.map, anna_.others) == ('BEN', SHOP, []) and near(anna_, DOOR[SHOP])
    print("from the log ANNA goes to BEN's room while he is in hers")
    ben.until('0204')
    ben.home()
    assert ben.others == ['ANNA'] and near(ben, (10, 20)), (ben.others, ben.pos)
    assert [v[0] for v in ben.visitors()] == ['ANNA']

    # the room lock
    assert ben.lock(0) == (0, -1)
    assert ben.lock(1, 42)[0] == 1 and ben.lock(0) == (1, 42)
    anna_.home()
    assert anna_.refused(ben_room) == 4 and anna_.refused(ben_room, number=41) == 4
    anna_.go(ben_room, number=42)
    assert anna_.owner == 'BEN'
    anna_.home()
    assert ben.lock(2)[0] == 0 and ben.lock(0) == (0, -1)
    anna_.go(ben_room)
    print("the room lock: asked for, a wrong number refused, the right one let in, taken off again")

    # a plain room: its owner is found in no search, but a visitor's row leads there
    dora = Player(DORA)
    assert dora.map == PLAIN
    dora.go(anna['gid'])
    assert dora.owner == 'ANNA' and dora.others == []
    dora.walk(-190, 40)
    dora.home()
    assert dora.map == PLAIN and dora.owner == 'DORA' and not near(dora, (-190, 40)), dora.pos
    ben.lock(1, 7)
    for n in range(100, 105):
        assert dora.refused(ben_room, number=n) == 4
    assert dora.refused(ben_room, number=7) not in (0, 4), 'a sixth number was tried'
    ben.lock(2)
    dora.go(ben_room)
    dora.home()
    print('five wrong numbers: her sixth is not even looked at; an open room lets her in')
    anna_.home()
    log = anna_.visitors()
    assert [v[0] for v in log] == ['DORA', 'BEN'], log
    anna_.go(log[0][1])
    assert (anna_.map, anna_.owner, anna_.others) == (PLAIN, 'DORA', ['DORA']) and near(anna_, DOOR[PLAIN]) and round(anna_.turn) == 90, (anna_.map, anna_.pos)
    print("ANNA visits DORA's plain room: in at its door")
    # the owner uses the ticket while a visitor is inside: every game there asks for the room again (130E kind 0x10)
    q = packet(0x13, 0x0F, 104)
    q[0x30:0x32] = struct.pack('<H', 0x13)
    q[0x44:0x48] = struct.pack('<I', 0x1101)
    dora.g.sendall(q)
    for who in (dora, anna_):
        while True:
            p = who.until('130E')
            if u32(p, 0x30) == 0x10:
                assert u32(p, 0x38) == 25
                break
    anna_.walk(-100, 10)
    anna_.go(log[0][1])
    dora.home()
    assert (anna_.map, anna_.owner, dora.map, dora.owner, dora.others) == (SHOP, 'DORA', SHOP, 'DORA', ['ANNA']) and near(anna_, (-100, 10)), (anna_.map, anna_.pos, dora.others)
    print('DORA upgrades the room with ANNA inside: both are in the new one, ANNA where she stood')
    assert 'DORA' in ben.search(0, 'dor')
    dora.bye()
    anna_.until('0204')
    assert anna_.search(0, 'dora')['DORA']['gid'] == log[0][1]
    dora = Player(DORA)
    assert dora.others == ['ANNA'], dora.others
    dora.bye()
    print('the owner leaves and comes back; the visitor stays, in the same room')

    ben.say('/colony')
    ben.until('021B')
    ben.enter()
    assert ben.map not in (SHOP, PLAIN)
    ben.bye()
    anna_.say('/room')
    anna_.until('021B')
    anna_.enter()
    assert (anna_.map, anna_.owner) == (SHOP, 'ANNA') and anna_.room_gid == anna_.gid
    anna_.bye()
    a, b = saved(ANNA), saved(BEN, 0)
    number = lambda: json.load(open(os.path.join(FOLDER, ANNA + '.json'), encoding='utf-8'))['SaveNumber']
    kept_number = number()
    assert [v['Name'] for v in a['RoomVisitors']] == ['DORA', 'BEN'] and a['RoomVisitorCount'] == 2 and [v['Name'] for v in a['RoomsVisited']] == ['DORA', 'BEN'], a['RoomVisitors']
    assert [v['Name'] for v in b['RoomVisitors']] == ['DORA', 'ANNA'] and b['RoomLock'] == -1
    print('saved: ANNA had', a['RoomVisitorCount'], 'visits, by', [v['Name'] for v in a['RoomVisitors']])
    # an absent owner's save after a visit: everything else in it is as it was
    dora = Player(DORA)
    dora.go(anna['gid'])
    dora.bye()
    c = saved(ANNA)
    assert {k: v for k, v in c.items() if not k.startswith('RoomVisitor')} == {k: v for k, v in a.items() if not k.startswith('RoomVisitor')}
    assert [v['Name'] for v in c['RoomVisitors']] == ['DORA', 'BEN'] and c['RoomVisitorCount'] == 2
    assert number() == kept_number, "a visit made the save look newer than the copy on the owner's own PC"
    print("a visit to an absent owner changes nothing of theirs but the log, nor their save's number")


def second():
    ben = Player(BEN)
    assert ben.map == SHOP and [v[0] for v in ben.visitors()] == ['DORA', 'ANNA'], ben.visitors()
    rooms = ben.visited()
    assert [(r[0], r[3]) for r in rooms] == [('ANNA', 'Half price today')], rooms
    assert ben.search(0, 'anna')['ANNA']['gid'] == rooms[0][1]
    ben.go(rooms[0][1])
    assert ben.owner == 'ANNA'
    anna = Player(ANNA)
    assert anna.others == ['BEN'] and [v[0] for v in anna.visitors()] == ['BEN', 'DORA'], anna.visitors()
    print('after a restart the lists are still there, and the same number leads to the same room')


os.makedirs(FOLDER, exist_ok=True)
if OUT:
    os.makedirs(OUT, exist_ok=True)
(second if PART == '2' else first)()
print('room visits ok, part', PART)
