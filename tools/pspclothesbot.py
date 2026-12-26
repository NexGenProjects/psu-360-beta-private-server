"""Portable 2 Infinity's outfits through a whole evening, as the game plays it (added 2026-12-25): dropped by an enemy, picked up, put on in the dressing room, saved,
still worn at the next login, seen by a second player; the other sex can't wear them.
usage: python tools/pspclothesbot.py <account json holding a character>     (a test server with json storage: mongo_uri empty, its dev.ini's sheets_dir a copy of sheets
whose enemy_drops.json gives every enemy the outfits of PSPCLOTHES (positions, default 38,60: the last man's and the last woman's are the ones worn at the end),
each on a roll of its own at 100 percent: tools/pspi_clothes.py's outfits must be in its game's dev lists).
PSPCAST=1: the CAST sets of sheets/pspi_cast.json (default 26,38) worn by a CAST man and woman; a human can't wear them, and the CAST man can't wear clothes"""
import os, struct, sys, time, json, base64, socket
HERE = os.path.dirname(os.path.abspath(__file__))
L, D = {'__name__': 'loot', '__file__': os.path.join(HERE, 'lootbot.py')}, {'__name__': 'dress', '__file__': os.path.join(HERE, 'dressbot.py')}
s = open(L['__file__'], encoding='utf-8').read()
exec(s[:s.index("\naccount = json.load(open(SRC")], L)
s = open(D['__file__'], encoding='utf-8').read()
exec(s[:s.index('\ntorso, legs = ')], D)
CAST = os.environ.get('PSPCAST') == '1'
ALL = {r['position']: r for r in json.load(open(os.path.join(HERE, '..', 'sheets', 'pspi_cast.json' if CAST else 'pspi_clothes.json'), encoding='utf-8'))['rows'] if r['install']}
TRY = [ALL[int(p)] for p in os.environ.get('PSPCLOTHES', '26,38' if CAST else '38,60').split(',')]
KIND = '0a' if CAST else '09'
code = lambda r: KIND + '06%02x00' % r['position']
look = lambda r: ['%07X' % (r['number'] << 8 | k << 24 | (0x100000 if r['sex'] == 'female' else 0)) for k in range(3)]
MEN, WOMEN = [r for r in TRY if r['sex'] == 'male'], [r for r in TRY if r['sex'] == 'female']
WANT = {'male': look(MEN[-1]), 'female': look(WOMEN[-1])}
check = D['check']
saved = lambda path: json.loads(open(path, encoding='utf-8-sig').read())['Characters'][0]

# 1. a man in a mission: one enemy down, both outfits on the ground, both into the bag
b = bytearray(base64.b64decode(json.load(open(sys.argv[1], encoding='utf-8'))['Characters'][0]['Block']))
b[:0x40] = 'DRESSER'.encode('utf-16-le').ljust(0x40, b'\0'); b[0x40], b[0x41] = 2 if CAST else 0, 0
g, bag = L['login'](b); until, seen, packet = L['until'], L['seen'], L['packet']
until(g, '0236')
g.sendall(packet(8, 0x15, 44)); until(g, '0A06')
q = packet(8, 0x11, 60); q[0x2C] = 1; q[0x2E:0x38] = struct.pack('<HHHI', 3, 4, 6, 0); g.sendall(q); until(g, '0236')
g.sendall(packet(8, 0x15, 44)); g.sendall(packet(0xC, 5, 48)); until(g, '0C06')
q = packet(0xC, 1, 48); q[0x2C:0x30] = struct.pack('<I', L['QUEST']); g.sendall(q); until(g, '0C02')
q = packet(8, 7, 60); q[0x2C:0x30] = struct.pack('<I', L['QUEST']); q[0x30:0x38] = b'\xff' * 8; g.sendall(q); until(g, '0236')
g.sendall(packet(8, 0x14, 44)); until(g, '1202')
at = len(seen)
while True:
    status, left = L['hit'](g, L['ENEMIES'][0])
    if status & 0x20000: break
g.settimeout(1)
try:
    while True: seen.append(L['recv_packet'](g))
except socket.timeout: pass
g.settimeout(5)
drops = {p[0x78:0x7C].hex(): p for p in seen[at:] if L['cmd'](p) == '0A02'}
print('on the ground:', sorted(drops))
for r in TRY:
    c = code(r); p = drops.get(c)
    check('an enemy drops %s: %s' % (c, p and p[0x2E:0x5C].decode('utf-16-le').split('\0')[0]), p is not None and p[0x2E:0x5C].decode('utf-16-le').split('\0')[0] == r['name'][:22])
    pick = packet(1, 6, 92); pick[0x35] = 6; pick[0x3C:0x5C] = p[0x74:0x94]; g.sendall(pick); until(g, '0106')
g.close(); time.sleep(4.5)
path = os.path.join(D['ROOT'], L['XUID'] + '.json')
items = {'%08x' % i['Code']: i for i in saved(path)['Items']}
check('all are in the saved bag, by name: %s' % [items[code(r)]['Name'] for r in TRY if code(r) in items], all(code(r) in items and items[code(r)]['Name'] == r['name'] for r in TRY))


# 2. the dressing room
def dresser(xuid):
    g = D['enter_as'](xuid)
    q = D['packet'](8, 0x11, 60); q[0x2C] = 2; struct.pack_into('<I', q, 0x34, 0xFFFFFFFF); g.sendall(q); D['drain'](g, 1)
    return g


g = dresser(L['XUID'])
ids = {'%08x' % i['Code']: i['Id'] for i in saved(path)['Items']}
for r in MEN:                                                        # one after the other, each time out of the dressing room and in again
    D['act'](g, 6, ids[code(r)]); D['act'](g, 6, ids[code(WOMEN[-1])])
    sent, block, worn = D['leave'](g, path)
    check('a man wears %s, top, bottom and shoes: %s; nothing else' % (r['name'], D['pieces'](block)), D['pieces'](block) == look(r) and [k for k in ids if worn[ids[k]] and k.startswith(KIND)] == [code(r)])
    check('  and his own game is sent it', sent is not None and D['pieces'](sent) == look(r))
    if r is not MEN[-1]: g.close(); time.sleep(4); g = dresser(L['XUID'])
g.close(); time.sleep(4)

g, wpath = D['come'](0x71, 2 if CAST else 0, 1, [code(r).upper() for r in WOMEN + MEN])
for i, r in enumerate(WOMEN):
    D['act'](g, 6, 0x7000 + len(WOMEN)); D['act'](g, 6, 0x7000 + i)
    sent, block, worn = D['leave'](g, wpath)
    check('a woman wears %s: %s, and nothing of his' % (r['name'], D['pieces'](block)), D['pieces'](block) == look(r) and [k - 0x7000 for k in worn if 0x7000 <= k < 0x7000 + len(TRY) and worn[k]] == [i])
    if r is not WOMEN[-1]: g.close(); time.sleep(4); g = dresser('feedfacecafe6071')
g.close(); time.sleep(4)

if CAST:
    for who, race, sex, things, why in ((0x72, 0, 0, [code(MEN[-1]).upper()], 'a human man'), (0x73, 0, 1, [code(WOMEN[-1]).upper()], 'a human woman'), (0x74, 2, 0, ['09062600', code(WOMEN[-1]).upper()], 'a CAST man, clothes and a woman\'s set,')):
        g, hpath = D['come'](who, race, sex, things)
        for i in range(len(things)): D['act'](g, 6, 0x7000 + i)
        sent, block, worn = D['leave'](g, hpath)
        check('%s cannot wear %s: %s' % (why, things, D['pieces'](block)), not any(worn.get(0x7000 + i) for i in range(len(things))) and D['pieces'](block) not in WANT.values())
        g.close(); time.sleep(4)


# 3. the next login, and the second player
def block_in(packets, who):
    """A player's pieces in what a game was sent: the 0x114-byte block behind their name."""
    key, out = who.encode('utf-16-le') + b'\0\0', []
    for p in packets:
        i = p.find(key)
        while i >= 0:
            if i + 0x54 <= len(p) and D['pieces'](p[i:i + 0x114]) in WANT.values(): out.append(D['pieces'](p[i:i + 0x114]))
            i = p.find(key, i + 2)
    return out


def colony(xuid):
    g = D['enter_as'](xuid)
    q = D['packet'](3, 4, 0x60); q[0x3F] = len('/colony'); q[0x44:0x44 + 14] = '/colony'.encode('utf-16-le'); g.sendall(q)
    got = listen(g, 2); g.sendall(D['packet'](2, 0x1C, 44)); g.sendall(D['packet'](8, 0x15, 44)); return g, got + listen(g, 2)


def listen(g, wait):
    got, end = [], time.time() + wait
    try:
        while time.time() < end:
            g.settimeout(max(.05, end - time.time())); p = D['recv_packet'](g); got.append(bytes(p))
            if D['cmd'](p) == '022D': g.sendall(D['packet'](2, 0x2E, 60))
    except socket.timeout: pass
    return got


man, a = colony(L['XUID'])
check('after logging out and in he still wears it (sent to his game)', WANT['male'] in block_in(a, 'DRESSER'))
she, c = colony('feedfacecafe6071')
seen_by_her = c + listen(she, 1.5); seen_by_him = listen(man, 1.5)
check('she sees his outfit', WANT['male'] in block_in(seen_by_her, 'DRESSER'))
check('he sees hers', WANT['female'] in block_in(seen_by_him, 'DRESSER%d' % 0x71))
man.close(); she.close()
print('PSPI CAST SETS:' if CAST else 'PSPI CLOTHES:', 'all good' if not D['bad'] else '%d BAD' % D['bad'])
sys.exit(D['bad'] > 0)
