"""Two fake players through the whole of Your Room's upgrade and the player market (added 2026-12-25): SELLER starts in the beta's room with the three
remodeling tickets; Open Shop is refused before the upgrade; the room upgrade makes it the AOTI room for good; Open Shop opens the shop, goods go out; BUYER,
who has the beta's room, finds the shop on the Vision phone, goes in and buys while SELLER is there and while they are not; the money reaches the mag; Close
Shop with BUYER inside; Clad 6's My Room door; a game that never finishes loading the AOTI room gets the beta's maps. Whatever goes over is counted.
usage: as roomvisitbot.py, whose player it uses (PSU_TEST_ACCOUNTS, PSU_LOGIN_PORT, PSU_GAME_PORT; a fresh test server only)"""
import os
exec(compile(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'roomvisitbot.py'), encoding='utf-8').read().split('\ndef first():')[0], 'roomvisitbot.py', 'exec'))

SELLER, BUYER = ANNA, BEN
BETA, BETASHOP = 100, 200
OPEN, CLOSE, UPGRADE = 0x0B021900, 0x0B021A00, 0x0B021B00
SABER, MATE = 0x01090000, 0x03010000
ROOMS = (BETA, BETASHOP, PLAIN, SHOP)
SHOP_FLAG = 0x5C4


def thing(n, code, name, count=1): return dict(Id=n, Code=code, Count=count, Type=code >> 24, Name=name, Technics=[])


class Guest(Player):
    """Player, in every room map, and one whose game may never finish a room."""
    def enter(self, finish=True):
        self.g.sendall(packet(2, 0x1C, 44))
        return self.loaded(finish)

    def loaded(self, finish=True):
        self.until('0236')
        got = self.seen
        self.map = u32(got['0205'][0], 0x34)
        mine = [p for p in got['0201'] if u32(p, 0x10) == self.gid][0][0x2C:]
        self.pos = struct.unpack('<3f', mine[0x2C:0x38])
        self.others = [text(got['0233'][0][0x30 + i * 0x2CC + 0x50:][:0x40]) for i in range(u32(got['0233'][0], 0x2C))] if '0233' in got else []
        self.room, self.shop, self.told = got.get('1327', [None])[0], None, ''
        self.early = self.room is not None
        if self.map not in ROOMS or not finish: return self
        for kind in (0x1A, 0x19, 0x1E): self.act(kind)
        if not self.early:
            self.room = self.until('1327')
            self.shop = self.seen.get('1323', [None])[0]
        assert self.map not in (SHOP, BETASHOP) or self.shop and u32(self.shop, 0x2C + SHOP_FLAG) == 1, 'the shop, open, comes before the shop room'
        assert u32(self.room, 0x7C) == (25 if self.map in (SHOP, BETASHOP) else 0), 'the look of the room (+0x7C)'
        self.g.sendall(packet(0x13, 0x28, 48))
        self.store = self.until('130A', '1323')
        for p in self.quiet(0.4).get('0304', []): self.told = (self.told + ' ' + p[0x44:].decode('utf-16-le', 'replace').split('\0')[0]).strip()
        return self

    def use(self, item, number):
        """A ticket from Redecorate (130F kind 0x13), its answer (130E kind 0x10), and the room again (1304)."""
        q = packet(0x13, 0x0F, 104)
        q[0x2C:0x32] = struct.pack('<IH', self.gid, 0x13)
        q[0x38:0x3C], q[0x44:0x48] = struct.pack('<I', number), struct.pack('<I', item)
        self.g.sendall(q)
        look = self.remodeled()
        self.go(self.gid)
        return look

    def remodeled(self):
        while True:
            p = self.until('130E')
            if u32(p, 0x30) == 0x10: return u32(p, 0x38)

    def deal(self, kind, n=0, price=0, many=0, block=bytes(32)):
        q = packet(0x13, 0x0F, 104)
        q[0x2C:0x3C] = struct.pack('<IHHII', self.gid, kind, n, price, many)
        q[0x48:0x68] = block
        self.g.sendall(q)

    def goods(self, own):
        """The goods as the owner's window (130A) or a visitor's (1323) gets them: {place: (code, count, price, the item's bytes)}."""
        self.act(0x0C, 2)
        p = self.until('130A' if own else '1323')
        b = p[0x34 if own else 0x2C:]
        return {i: (struct.unpack('>I', b[0x148 + i * 32:0x14C + i * 32])[0], u32(b, 0x14C + i * 32), u32(b, 0x544 + i * 4), bytes(b[0x144 + i * 32:0x164 + i * 32]))
                for i in range(32) if u32(b, 0x144 + i * 32) != 0xFFFFFFFF}

    def buy(self, place, many, price=None):
        g = self.goods(False)[place]
        self.deal(0x14, place, g[2] if price is None else price, many, g[3])
        while True:
            p = self.until('130E')
            if u32(p, 0x30) == 0x13: return u32(p, 0x38)


def count(c, code): return sum(i['Count'] for part in ('Items', 'MagStored') for i in c.get(part) or [] if i['Code'] & 0xFFFFFFFF == code)
def tickets(c): return sorted(i['Code'] & 0xFFFFFFFF for i in c['Items'] if (i['Code'] & 0xFFFFFFFF) >> 16 == 0x0B02)


os.makedirs(FOLDER, exist_ok=True)
make(SELLER, 'SELLER', Meseta=5000, MagMeseta=100, ad='Sabers here', Items=[thing(0x1101, UPGRADE, 'Room Upgrade Ticket'), thing(0x1102, UPGRADE, 'Room Upgrade Ticket'), thing(0x1103, OPEN, 'Open Shop'),
     thing(0x1104, OPEN, 'Open Shop'), thing(0x1105, CLOSE, 'Close Shop')], MagStored=[thing(0, SABER, 'Saber'), thing(0, MATE, 'Monomate', 10)])
make(BUYER, 'BUYER', Meseta=10000, MagMeseta=0, Items=[thing(0x1101, 0x07010000, 'Photon', 5)], MagStored=[])      # an empty bag would get the starter gear

s = Guest(SELLER)
assert s.map == BETA and s.early, s.map
assert s.use(0x1103, 0x19) == 0 and s.map == BETA and 'Room Upgrade Ticket first' in s.told, (s.map, s.told)
assert s.use(0x1105, 0x1A) == 0 and s.map == BETA and "isn't open" in s.told, s.told
print('in the beta\'s room Open Shop and Close Shop are refused, the player is told: "%s"' % s.told)
assert s.use(0x1101, 0x1B) == 0 and s.map == PLAIN and s.told == '', (s.map, s.told)
assert s.use(0x1102, 0x1B) == 0 and s.map == PLAIN and 'already' in s.told, s.told
print('the upgrade ticket: map', s.map, '; a second one is refused:', s.told)
s.say('/colony'); s.until('021B'); s.enter()
assert s.map not in ROOMS
s.say('/room'); s.until('021B'); s.enter()
assert s.map == PLAIN and s.early
s.bye()
c = saved(SELLER)
assert c['RoomAoti'] and not c['RoomShop'] and c['RoomLoads'] == 0 and tickets(c) == [OPEN, OPEN, CLOSE, UPGRADE], (c['RoomLoads'], tickets(c))
s = Guest(SELLER)
assert s.map == PLAIN
print('saved for good: out and in by the cube, and after a new login, the AOTI room; one upgrade ticket used up')

b = Guest(BUYER)
assert b.map == BETA and b.search(0, 'sel') == {}, 'a closed shop is found'
s.walk(40, -30)
assert s.use(0x1103, 0x19) == 25 and s.map == SHOP and s.told == '', (s.map, s.told)
assert u32(s.store, 0x34 + SHOP_FLAG) == 1
s.goods(True); s.deal(0x11, 1, 30, 10)      # each window asks for the lists first
s.goods(True); s.deal(0x11, 0, 900, 1)
g = s.goods(True)
assert sorted((v[0], v[1], v[2]) for v in g.values()) == [(SABER, 1, 900), (MATE, 10, 30)], g
at = {v[0]: k for k, v in g.items()}
print('Open Shop: map', s.map, '; out for sale:', {k: v[:3] for k, v in g.items()})

found = b.search(4, 'saber')
assert list(found) == ['SELLER'] and found['SELLER']['ad'] == 'Sabers here', found
b.go(found['SELLER']['gid'])
assert (b.map, b.owner, b.others) == (SHOP, 'SELLER', ['SELLER']) and near(b, (-203, 92)), (b.map, b.owner, b.pos)
assert b.buy(at[MATE], 4) == 1 and b.goods(False)[at[MATE]][1] == 6
assert b.buy(at[MATE], 1, price=1) == 0, 'bought at a price that is not the seller\'s'
print('BUYER, from the beta\'s room, finds the shop by an item, goes in and buys 4 of 10; a wrong price is refused')
s.bye()
assert b.buy(at[SABER], 1) == 1 and at[SABER] not in b.goods(False)
assert b.buy(at[MATE], 99) == 0 or b.goods(False)[at[MATE]][1] == 6
print('and the Saber while SELLER is away')
s = Guest(SELLER)
assert s.map == SHOP and s.others == ['BUYER'] and u32(s.room, 0x80) == 100 + 4 * 30 + 900, (s.map, s.others, u32(s.room, 0x80))
print('SELLER comes home to', u32(s.room, 0x80), 'Meseta in the mag')

b.walk(-200, 60)
assert b.quiet(0.3) is not None
q = packet(0x13, 0x0F, 104)
q[0x2C:0x32] = struct.pack('<IH', s.gid, 0x13)
q[0x38:0x3C], q[0x44:0x48] = struct.pack('<I', 0x1A), struct.pack('<I', 0x1105)
s.g.sendall(q)
assert s.remodeled() == 0 and b.remodeled() == 0
s.go(s.gid); b.go(found['SELLER']['gid'])
assert (s.map, b.map, b.owner) == (PLAIN, PLAIN, 'SELLER') and near(b, DOOR[PLAIN]), (s.map, b.map, b.pos)
assert b.search(0, 'sel') == {}
b.deal(0x14, at[MATE], 30, 1)
while True:
    p = b.until('130E')
    if u32(p, 0x30) == 0x13: break
assert u32(p, 0x38) == 0, 'bought from a closed shop'
print('Close Shop with BUYER in the shop: both are in the AOTI room, BUYER inside its door; not found, nothing sold')
assert s.use(0x1104, 0x19) == 25 and s.map == SHOP and {v[:3] for v in s.goods(True).values()} == {(MATE, 6, 30)}
print('opened again: the 6 left are still out')
s.bye(); b.bye()
c, d = saved(SELLER), saved(BUYER, 0)
left = sum(x['Item']['Count'] for x in c['Shop']['Out'] if x and x['Item']['Code'] & 0xFFFFFFFF == MATE)
assert (count(c, MATE) + left, count(d, MATE), count(c, SABER), count(d, SABER)) == (6, 4, 0, 1), (count(c, MATE), left, count(d, MATE), count(c, SABER), count(d, SABER))
assert c['Meseta'] + c['MagMeseta'] + c['Shop']['Till'] + d['Meseta'] + d['MagMeseta'] == 5000 + 100 + 10000, (c['Meseta'], c['MagMeseta'], c['Shop']['Till'], d['Meseta'])
assert d['Meseta'] == 10000 - 4 * 30 - 900 and tickets(c) == [UPGRADE]
print('counted: every item is somewhere once, and all the Meseta is there')

# Clad 6's green door (block_doors.json clad-6-my-room): the game asks for the beta's room (0807), the player's own room comes
a = json.load(open(os.path.join(FOLDER, SELLER + '.json'), encoding='utf-8'))
a['Characters'][0].update(LastFieldMap='clad-6', Map='clad-6')
keep(SELLER, a)
s = Guest(SELLER, field=True)
assert s.map == 8116, s.map
q = packet(8, 7, 60)
q[0x2C:0x36] = struct.pack('<IHHH', 1120000, 0, BETA, 0)
s.g.sendall(q)
s.loaded()
assert s.map == SHOP and s.owner == 'SELLER', s.map
print("Clad 6's My Room door leads into the upgraded room, map", s.map)
s.bye()


class Stuck(Guest):
    def enter(self): return Guest.enter(self, finish=False)


# a game without the add-on's maps: it never says the room has loaded
for k in range(2):
    s = Stuck(SELLER)
    assert s.map == SHOP, (k, s.map)
    s.bye()
s = Guest(SELLER)
assert s.map == BETASHOP and '/aotiroom' in s.told, (s.map, s.told)
b = Guest(BUYER)
b.go(b.search(0, 'sel')['SELLER']['gid'])
assert b.map == SHOP and b.goods(False)[at[MATE]][:3] == (MATE, 6, 30) and b.buy(at[MATE], 1) == 1, 'BUYER, whose game can, still gets the AOTI map and the same shop'
s.say('/aotiroom'); s.say('/room'); s.until('021B'); s.enter()
assert s.map == SHOP
print('a game that never finished the AOTI room twice gets the beta\'s own shop room (map 200) and is told; /aotiroom tries again')
s.bye(); b.bye()
print('room upgrade ok')
