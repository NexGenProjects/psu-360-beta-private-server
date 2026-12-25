"""Two fake players and a Mission Disc (sheets/infinity_discs.json, "on": true for the test; added 2026-12-25). Dev tool, never shipped. A holds a disc (tools/ranksbot.py play with
PSU_BOT_XUID=feedfacecafed15c and a chance of 100 in the sheet gives one); B is new. Both go to Clad 6 and party up; B's Infinity Missions are empty; A hands the disc in at the Code
counter; it is gone from the bag, both are told, and both find its mission, C to the infinity sign, under Infinity Missions; A starts it and B is given it; alone B has nothing, A still
has it; back together under B's lead both have it; after a new login A still has it. usage: python tools/discbot.py <account json> [host]"""
import base64, json, os, socket, struct, sys, time

SRC, HOST = sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
HERE = os.path.dirname(os.path.abspath(__file__))
sheet = lambda n: json.load(open(os.path.join(HERE, '..', 'sheets', n + '.json'), encoding='utf-8'))
D = sheet('infinity_discs')
PLACE = next(z for z in sheet('zones')['rows'] if z['id'] == D['door']['place'])
MAIN = next(d for d in sheet('doors')['rows'] if d['counter'] == D['at_counter'])
MENU = [r['id'] for r in sheet('counter_menu')['rows']].index(D['menu']) + 1
A_NAME = 'LAYOUTBOT'      # as ranksbot.py makes them
A_XUID, B_XUID = 'feedfacecafed15c', 'feedfacecafed15%d' % (int(time.time()) % 10)
bad = []


def check(what, ok, more=''):
    print('ok  ' if ok else 'BAD ', what, more if not ok else '')
    if not ok: bad.append(what)


def packet(cat, sub, size, chan=2):
    p = bytearray(size); p[0:4] = struct.pack('<I', size); p[4], p[5], p[6] = cat, sub, chan
    return p


def files(b):
    head, count, body = struct.unpack('>III', b[8:20]); at, out = (head + 0x7FF) & ~0x7FF, {}
    for i in range(count):
        e = 0x30 + i * 0x60; a, z = struct.unpack('>II', b[e + 0x30:e + 0x38])
        out[b[e + 0x10:e + 0x30].split(b'\0')[0].decode()] = b[at + a:at + a + z]
    return out


def lines(t):
    n = (struct.unpack('<I', t[12:16])[0] - 12) // 4
    return [t[struct.unpack('<I', t[12 + 4 * i:16 + 4 * i])[0]:].decode('utf-16-le', 'ignore').split('\0')[0] for i in range(n)]


class Player:
    def __init__(self, xuid, name, new):
        self.name, self.seen, self.more = name, [], {}
        block = bytearray(base64.b64decode(json.load(open(SRC, encoding='utf-8'))['Characters'][0]['Block']))
        block[:0x40] = name.encode('utf-16-le').ljust(0x40, b'\0')
        self.s = socket.create_connection((HOST, int(os.environ.get('PSU_LOGIN_PORT', 12020))), 5)
        self.read()
        q = packet(2, 0x19, 100); q[0x2C:0x2C + 17] = ('X' + xuid).encode(); self.s.sendall(q)
        self.gid, key = struct.unpack('<II', self.read()[0x2C:0x34]); self.s.close()
        self.s = socket.create_connection((HOST, int(os.environ.get('PSU_GAME_PORT', 12061))), 5); self.s.settimeout(15)
        self.read()
        q = packet(2, 0x0D, 60); q[0x2C:0x34] = struct.pack('<II', self.gid, key); self.s.sendall(q)
        self.read()
        if new:
            q = packet(0x0D, 2, 324); q[0x30:0x144] = block; self.s.sendall(q)
        self.s.sendall(packet(2, 0x0B, 52))
        self.until('021B'); self.enter()
        self.s.sendall(packet(2, 0x1D, 48)); p = self.until('021E')
        places = {p[0x38 + i * 0x34:0x58 + i * 0x34].decode('utf-16-le').split('\0')[0]: struct.unpack('<I', p[0x30 + i * 0x34:0x34 + i * 0x34])[0] for i in range(struct.unpack('<I', p[0x2C:0x30])[0])}
        q = packet(2, 0x1F, 52); q[0x2C:0x34] = struct.pack('<II', places['Clad 6'], 0); self.s.sendall(q)
        self.until('021B'); self.enter()

    def exact(self, n):
        b = b''
        while len(b) < n:
            c = self.s.recv(n - len(b))
            if not c: raise SystemExit(self.name + ': connection closed')
            b += c
        return b

    def read(self):
        built = None
        while True:
            h = self.exact(8); p = h + self.exact(struct.unpack('<I', h[:4])[0] - 8)
            if p[4] == 0x0B:
                total, at = struct.unpack('<II', p[8:16])
                if at == 0: built, have = bytearray(total), 0
                built[at:at + len(p) - 16] = p[16:]; have += len(p) - 16
                if have < total: continue
                p = bytes(built)
            c = '%02X%02X' % (p[4], p[5])
            if c == '022D': self.s.sendall(packet(2, 0x2E, 60))
            self.seen.append((c, p))
            return p

    def until(self, want):
        while True:
            p = self.read()
            if self.seen[-1][0] == want: return p

    def quiet(self, wait=0.6):
        """What comes in the next moment."""
        at = len(self.seen); self.s.settimeout(wait)
        try:
            while True: self.read()
        except socket.timeout: pass
        self.s.settimeout(15)
        return self.seen[at:]

    def enter(self): self.s.sendall(packet(2, 0x1C, 44)); self.until('0236')

    def counter(self, number, entry):
        """In by the door; {menu: [(mission, [(quest, title, words)], can pick)]}: what the counter opens with, and the Infinity Missions' own list."""
        q = packet(8, 0x11, 60); q[0x2C] = 1; q[0x2E:0x38] = struct.pack('<HHHI', PLACE['zone'], PLACE['map'], entry, number); self.s.sendall(q)
        self.until('0236')
        return self.asked(number)

    def asked(self, number, menu=0):
        q = packet(0xC, 5, 48); q[0x2C:0x30] = struct.pack('<I', menu << 16 | number); self.s.sendall(q)
        p = self.until('0C06'); n, size = struct.unpack('<H', p[0x2E:0x30])[0], struct.unpack('<I', p[0x30:0x34])[0]
        options, b = p[0x34:0x34 + n], p[0x34 + ((n + 3) & ~3):0x34 + ((n + 3) & ~3) + size]
        f = files(b); d, words = f['table.rel'], lines(f['text.bin']); root = struct.unpack('>I', d[8:12])[0]
        gp, qp, ng, nq = struct.unpack('>IIHH', d[root + 8:root + 20]); out, at = [], 0
        for i in range(ng):
            first, many, name = struct.unpack('>HHH', d[gp + i * 0x20:gp + i * 0x20 + 6]); more, art, within, here = struct.unpack('>4H', d[gp + i * 0x20 + 0x18:gp + i * 0x20 + 0x20])
            if here: self.more[here] = more; continue
            rows = []
            for k in range(first, first + many): t = lines(f['%04d.nbl' % at] and files(f['%04d.nbl' % at])['text.bin']); rows.append((struct.unpack('>I', d[qp + 4 * k:qp + 4 * k + 4])[0], t[0], t[1:3])); at += 1
            out.append((words[name], rows, within))
        if len(options) != ng + nq: bad.append('options')
        return out

    def opened(self):
        """The disc missions this player finds at the Mission Counter: {name: titles}."""
        first = self.counter(D['at_counter'], MAIN['entry']); more = self.more.get(MENU, 0)
        got = [g for g in self.asked(D['at_counter'], MENU) if g[2] == MENU] if more else []
        if len(got) != more or any(g[2] == MENU for g in first): bad.append('menu count'); print('BAD  the menu says %d missions, it brings %d' % (more, len(got)))
        return {n: r for n, r, _ in got}

    def out(self): self.s.sendall(packet(8, 0x12, 44)); self.until('0236')

    def pick(self, quest):
        q = packet(0xC, 1, 48); q[0x2C:0x30] = struct.pack('<I', quest); self.s.sendall(q)
        return self.until('0C02')[0x2C]


said = lambda got: ' / '.join(p[0x44:].decode('utf-16-le', 'ignore').split('\0')[0] for c, p in got if c == '0304')


def join(a, b):
    """a invites b, who says yes."""
    q = packet(0x10, 0x0A, 0x70); q[0x2C:0x30] = struct.pack('<I', b.gid); a.s.sendall(q)
    i = b.until('100A')
    q = packet(0x10, 0x0C, 0x80); q[0x2C:0x3C] = i[0x2C:0x3C]; q[0x3C] = 1; q[0x40:0x80] = i[0x3C:0x7C]; b.s.sendall(q)
    a.until('1005'); b.until('1005'); a.quiet(); b.quiet()


a, b = Player(A_XUID, A_NAME, False), Player(B_XUID, 'DISCB', True)
zone = [p for c, p in a.seen if c == '020F'][-1]
body = struct.pack('>HBBHBBBHB', D['counter'], 1, 1, 0, 0, 1, D['door']['entry'], 0, 0) + struct.pack('>4f', *D['door']['box'])
check("the Code counter's door is in Clad 6, by button", struct.pack('>3f', *D['door']['pos']) in zone and body in zone)
join(a, b)
have = a.opened(); a.out()
got = b.opened(); b.out()
check('before: B finds what A already has open, %s' % sorted(got), sorted(have) == sorted(got), sorted(have))
list_ = a.counter(D['counter'], D['door']['entry'])
print('    ', [(n, [t for _, t, _ in r]) for n, r, _ in list_])
discs = [r for n, rows, _ in list_ for r in rows if r[1].startswith('Disc: ')]
check('A has a disc to hand in', discs)
quest, title, words = discs[0]; boss = title[6:]; name = D['title'].replace('{0}', boss)
print('    ', title, words)
b.quiet(0.2)
check('the counter hears "not met", as at the Type Counter, and stays open', a.pick(quest) != 0)
mine, theirs = a.quiet(), b.quiet()
check('the disc goes out of the bag (010A)', any(c == '010A' for c, _ in mine), [c for c, _ in mine])
print('     A reads:', said(mine)); print('     B reads:', said(theirs))
check('both are told', name in said(mine) and A_NAME in said(theirs) and name in said(theirs))
again = a.asked(D['counter'])
check('A has one disc less, and its mission stands among the open ones', len([r for n, rows, _ in again for r in rows if r[1].startswith('Disc: ')]) == len(discs) - 1 and name in [r[1] for n, rows, _ in again for r in rows])
a.out()
got = b.opened()
check('B, who never had a disc, finds %s' % name, name in got, sorted(got))
check('from C to the infinity sign', [t for _, t, _ in got.get(name, [])] == [name + ' ' + x for x in ('C', 'B', 'A', 'S', sheet('infinity_ranks')['letter'])], got.get(name))
b.out()
rows = b.counter(D['counter'], D['door']['entry'])
check("the Code counter tells B whose disc it is", any(t == name and A_NAME in ' '.join(w) for n, r, _ in rows for _, t, w in r), rows)
b.out()
b.opened()
start = a.opened()[name][0]
check('A starts it', a.pick(start[0]) == 0)
sent = lambda pl, got: [lines(files(p[p.find(b'NMLB'):])['text.bin'])[0] for c, p in got if c == '1015']
check('A is given "%s C"' % name, sent(a, a.seen[-12:]) == [name + ' C'], sent(a, a.seen[-12:]))
check('and so is B, at the counter', name + ' C' in sent(b, [('1015', b.until('1015'))]))        # it comes when the server has built the mission's blocks
a.out(); b.quiet(); b.out()
b.s.sendall(packet(0x10, 2, 0x2C)); b.quiet(); a.quiet()
got = b.opened(); b.out()
check('B left the party: B has it no more', name not in got, sorted(got))
got = a.opened(); a.out()
check('A alone has it still', name in got, sorted(got))
join(b, a)
got = b.opened(); b.out()
check('together again, B in the lead: B has it', name in got, sorted(got))
a.s.close(); time.sleep(1); b.quiet()
got = b.opened(); b.out()
check("A's connection is gone: B has it no more", name not in got, sorted(got))
time.sleep(4)
a = Player(A_XUID, A_NAME, False)
got = a.opened(); a.out()
check('after a new login A has it still', name in got, sorted(got))
print('PASS' if not bad else 'FAIL', bad)
sys.exit(bool(bad))
