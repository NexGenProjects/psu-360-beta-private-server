"""A fake player with the AOTI add-on's six new skill arts (tools/aoti_arts.py, added 2026-12-22): a new character gets the six disks and a weapon
of each art's type (written into the test server's account file between two logins, as artbot does: json storage only, mongo_uri empty), uses
each disk (0105 action 8: learned at level 1, 0A0B), finds the six in the next login's bag with their own code, attack and accuracy, then in
Unsafe Passage puts each weapon on, links its art (0105 action 3), swings the art (its PP cost from the weapon) and hits block 1's enemies with
it until the art gains experience. Added 2026-12-22: one whip art (Vivi Danga, 040c0000) and one slicer art (Choutou Kantsu-jin, 040d0000)
too, on a Vish (010c0602) and a Hiken (010d0601) from whips.json.
usage: python -I tools/newartbot.py <account json holding a character> [host]"""
import base64, json, os, socket, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'lootbot.py'), encoding='utf-8').read()
exec(src[:src.index('account = json.load')])          # lootbot's helpers: login, until, hit, action, bag_items
XUID = 'feedfacecafe%04x' % (int(time.time() * 11) & 0xFFFF)
ART_HIT = 0x20000000
LIST, ROWS = 0x2C + 0x24, 0x2C + 0x1A94
SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
STAGE = json.load(open(os.path.expanduser('~/psu-work/items/arts.json'), encoding='utf-8'))
SKIP = {'040c0400', '040d0100'}      # added 2026-12-22: one whip art and one slicer art are enough
ARTS = [it['photon_arts_row'] for it in STAGE['items'] if it['code'] not in SKIP]
WEAPONS = {2: '01020000', 4: '01040600', 6: '01060000', 7: '01070000', 8: '01080601', 11: '010b0601', 12: '010c0602', 13: '010d0601'}
DETAILS = {r['item']: r for r in json.load(open(os.path.join(SHEETS, 'item_details.json'), encoding='utf-8'))['rows']}
CATALOG = {r['item']: r.get('name', '') for r in json.load(open(os.path.join(SHEETS, 'item_catalog.json'), encoding='utf-8'))['rows']}
CATALOG.update({x['code']: x['name'] for x in json.load(open(os.path.expanduser('~/psu-work/items/whips.json'), encoding='utf-8'))['items']})      # imported: not in item_catalog


def art_of(entry_or_bag, i=0, bag=False):
    if bag:
        e, r = entry_or_bag[LIST + i * 8:LIST + i * 8 + 8], entry_or_bag[ROWS + i * 0x30:ROWS + i * 0x30 + 0x30]
    else:
        e = entry_or_bag[0x30 + i * 0x38:0x38 + i * 0x38]
        r = entry_or_bag[0x38 + i * 0x38:0x68 + i * 0x38]
    return struct.unpack('<I', e[:4])[0], e[4:8].hex(), *struct.unpack('<HHI', r[:8])


def attack(kind, step):
    q = packet(1, 2, 92)
    q[0x34] = kind
    q[0x38:0x3C] = struct.pack('<I', step)
    g.sendall(q)


def pp_after(weapon):
    p = until(g, '0105')
    while p[0x35] != 0xA or struct.unpack('<I', p[0x38:0x3C])[0] != weapon:
        p = until(g, '0105')
    return struct.unpack('<I', p[0x3C:0x40])[0]


def full_pp(code):
    t = DETAILS[code]['tail']
    return int(t[2:4] + t[:2], 16)


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'NEWARTS'.encode('utf-16-le').ljust(0x40, b'\0')
g, bag = login(block)
until(g, '0236')
g.sendall(packet(3, 4, 80))
g.close()
path = os.path.join(os.environ.get('MELTY_NET_DIR') or os.path.join(os.environ['LOCALAPPDATA'], 'PSUPrivateServer'), 'accounts', XUID + '.json')
for _ in range(40):
    time.sleep(0.25)
    if os.path.exists(path):
        break
time.sleep(0.5)
if not os.path.exists(path):
    raise SystemExit('no account file ' + path + ': run against a test server with json storage (mongo_uri empty)')
saved = json.loads(open(path, encoding='utf-8-sig').read())
items = saved['Characters'][0]['Items']
temp = dict(items[0])
next_id = max(int(i['Id']) for i in items) + 1
for a in ARTS:
    for code, name, count in ((WEAPONS[a['family']], CATALOG.get(WEAPONS[a['family']], 'weapon'), 1), (a['disk'], a['name'], 1)):
        items.append(dict(temp, Id=next_id, Code=int(code, 16), Count=count, Type=int(code[:2], 16), Equipped=0, PpUsed=0, Name=name, Technics=[]))
        next_id += 1
saved['Characters'][0]['Arts'] = []
open(path, 'w', encoding='utf-8').write(json.dumps(saved).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))

g, bag = login(None)
until(g, '0236')
have = bag_items(bag)
print('bag:', [(x[2], x[3]) for x in have])
for a in ARTS:
    slot = next(i for i, x in enumerate(bag_items(bag)) if x[2] == a['disk'])
    did = bag_items(bag)[slot][1]
    g.sendall(action(slot, 8, did, 0))
    p = until(g, '0105')
    print('used the %s disk: 0105 action %d, arg %d' % (a['name'], p[0x35], p[0x36]))
    time.sleep(0.3)
    g.sendall(packet(3, 4, 80))      # the next login's bag, so the slots stay right
    g.close()
    time.sleep(0.5)
    g, bag = login(None)
    until(g, '0236')
n = bag[0x2D]
got = [art_of(bag, i, bag=True) for i in range(n)]
print('arts in the bag:', got)
for i, a in enumerate(ARTS):
    want = (0, a['code'][:6] + '00', a['tiers'][0]['attack'], a['tiers'][0]['accuracy'])
    if i >= n or got[i][:4] != want:
        raise SystemExit('art %d should be %s at level 1 %s, the bag has %s' % (i, a['name'], want, got[i] if i < n else None))
print('the %d arts learned from their disks, level 1, their own attack and accuracy' % len(ARTS))

q = packet(8, 0x11, 60)                 # the mission counter, then Unsafe Passage (artbot's way)
q[0x2C] = 1
q[0x2E:0x38] = struct.pack('<HHHI', 3, 4, 6, 0)
g.sendall(q)
until(g, '0236')
g.sendall(packet(0xC, 5, 48))
until(g, '0C06')
q = packet(0xC, 1, 48)
q[0x2C:0x30] = struct.pack('<I', QUEST)
g.sendall(q)
until(g, '0C02')
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', QUEST)
q[0x30:0x38] = bytes([0xFF] * 8)
g.sendall(q)
until(g, '0236')
g.sendall(packet(8, 0x14, 44))
until(g, '1202')
items = bag_items(bag)
enemies = list(ENEMIES)
for place, a in enumerate(ARTS):
    code = WEAPONS[a['family']]
    slot = next(i for i, x in enumerate(items) if x[2] == code)
    wid = items[slot][1]
    g.sendall(action(0, 1, wid, 0, 0))
    until(g, '0105')
    g.sendall(action(0, 3, wid, place, 0))
    until(g, '0105')
    attack(2, 0x11)
    attack(3, 0x21)
    left = pp_after(wid)
    cost = full_pp(code) - left
    print('%s on %s: the swing took %d PP (sheet %d)' % (a['name'], CATALOG.get(code, code), cost, a['pp_cost']))
    if cost != a['pp_cost']:
        raise SystemExit('%s should take %d PP' % (a['name'], a['pp_cost']))
    gained = None
    for _ in range(12):
        if not enemies:
            break
        status, _ = hit(g, enemies[0], 0, wid | ART_HIT)
        if status & 0x20000:
            enemies.pop(0)
        if status & 0x1:
            p = until(g, '0A0B')
            now = art_of(p, place)
            gained = now[0]
            break
    if gained is None:
        print('  (no enemy left to hit with it)')
    elif gained <= 0:
        raise SystemExit('a damaging %s hit gained no experience' % a['name'])
    else:
        print('  a hit with it: experience %d' % gained)
g.sendall(packet(3, 4, 80))
g.close()
print('new arts ok')
