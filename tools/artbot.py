"""A fake player who learns by using an art: a new character equips the Saber, starts Unsafe Passage and hits block 1's enemies with Rising
Strike. Every damaging art hit has to bring 0A0B with the art's experience up by the rule's amount, and each level's end a level up: the art's
code, its attack and accuracy grown, a whole bag and a chat line. A raised art_exp_per_hit (13 makes Rising Strike level up every second hit, its
26 a level) makes it quick; at the sheet's 1 it goes on through blocks 2 and 3 until the first level up (26 hits), added 2026-12-22.
A new Hunter knows no art, so it learns Rising Strike by an edit of its account file between two logins, as lootbot does (json storage only:
mongo_uri empty), and links it to the Saber with 0105 action 3 (a weapon takes no art by itself since 2026-12-04). Added 2026-12-22.
usage: python -I tools/artbot.py <account json holding a character> [host]"""
import base64, json, os, socket, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'lootbot.py'), encoding='utf-8').read()
exec(src[:src.index('account = json.load')])          # lootbot's helpers: login, until, hit, action, bag_items
XUID = 'feedfacecafe%04x' % (int(time.time() * 7) & 0xFFFF)
ART_HIT = 0x20000000
LIST, ROWS = 0x2C + 0x24, 0x2C + 0x1A94


def art(entry_or_bag, i=0, bag=False):
    """(experience, code, attack %, accuracy %, experience that ends the level) of art i, from a bag or a 0A0B."""
    if bag:
        e, r = entry_or_bag[LIST + i * 8:LIST + i * 8 + 8], entry_or_bag[ROWS + i * 0x30:ROWS + i * 0x30 + 0x30]
    else:
        e = entry_or_bag[0x30 + i * 0x38:0x38 + i * 0x38]
        r = entry_or_bag[0x38 + i * 0x38:0x68 + i * 0x38]
    return struct.unpack('<I', e[:4])[0], e[4:8].hex(), *struct.unpack('<HHI', r[:8])


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'ARTBOT'.encode('utf-16-le').ljust(0x40, b'\0')
g, bag = login(block)
until(g, '0236')
# learn Rising Strike as a used disk would: written into the test server's account file between two logins (lootbot's way). Added 2026-12-22.
g.sendall(packet(3, 4, 80))
g.close()
path = os.path.join(os.environ.get('MELTY_NET_DIR') or os.path.join(os.environ['LOCALAPPDATA'], 'PSUPrivateServer'), 'accounts', XUID + '.json')
for _ in range(40):                 # saves are written in the background, every SaveWriteSeconds (3)
    time.sleep(0.25)
    if os.path.exists(path):
        break
time.sleep(0.5)
if not os.path.exists(path):
    raise SystemExit('no account file ' + path + ': run against a test server with json storage (mongo_uri empty)')
saved = json.loads(open(path, encoding='utf-8-sig').read())
rising = next(r for r in json.load(open(os.path.join(os.path.dirname(HERE), 'sheets', 'photon_arts.json'), encoding='utf-8'))['rows'] if r['name'] == 'Rising Strike')
saved['Characters'][0]['Arts'] = [{'Code': int(rising['code'], 16), 'Name': 'Rising Strike', 'Level': 1, 'Exp': 0}]
open(path, 'w', encoding='utf-8').write(json.dumps(saved).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))
g, bag = login(None)
until(g, '0236')
first = art(bag, 0, bag=True)
if bag[0x2D] != 1 or first != (0, '04090600', 191, 52, 26):
    raise SystemExit('the learned Rising Strike should be the only art, at level 1: %d arts, %s' % (bag[0x2D], first))
print('Rising Strike learned, level 1:', first)
items = bag_items(bag)
saber = items[0][1]
g.sendall(packet(8, 0x15, 44))
until(g, '0A06')
g.sendall(action(0, 1, saber, 0, 0))
until(g, '0105')
g.sendall(action(0, 3, saber, 0, 0))   # link place 0 of the art list (Rising Strike) to the Saber, as the game does. Added 2026-12-22.
until(g, '0105')

q = packet(8, 0x11, 60)                 # the mission counter, then Unsafe Passage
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
until(g, '1202')                        # the game holds its bag from the city: none goes again in the mission (0.6.95)



def enter_block(zone, map_id):
    """Through a door to the next block of the same quest, as lootbot's block() does. Added 2026-12-22."""
    q = packet(8, 7, 60)
    q[0x2C:0x30] = struct.pack('<I', QUEST)
    q[0x30:0x36] = struct.pack('<HHH', zone, map_id, 0)
    g.sendall(q)
    until(g, '0236')
    g.sendall(packet(8, 0x14, 44))
    until(g, '1202')


# block 1, then blocks 2 and 3 while no level up has come (at art_exp_per_hit 1 a level is 26 hits). Added 2026-12-22.
BLOCKS = [(None, ENEMIES),
          ((1, 1201), [0x401 + a + b for a, n in ((0, 5), (10, 5), (20, 4), (30, 5)) for b in range(n)]),
          ((2, 1131), [0x401 + a + b for a, n in ((0, 5), (10, 5), (20, 5), (30, 5)) for b in range(n)])]
FIGHT = []
for door, enemies in BLOCKS:
    FIGHT.append(door)
    FIGHT.extend(enemies)
exp, level, levels_seen, hits = 0, 0, [], 0
for e in FIGHT:
    if isinstance(e, tuple):
        if levels_seen:
            break
        enter_block(*e)
        print('no level up yet after %d hits (experience %d): on to zone %d, map %d' % (hits, exp, e[0], e[1]))
        continue
    if e is None:
        continue
    while True:
        start = len(seen)
        status, left = hit(g, e, 0, saber | ART_HIT)
        hits += 1
        if not status & 0x1:                                 # a miss, or nothing landed: no experience
            if status & 0x20000:
                break
            continue
        p = until(g, '0A0B')
        now = art(p)
        gained = now[0] - exp
        if gained <= 0:
            raise SystemExit('a damaging art hit gained %d: %s' % (gained, now))
        exp = now[0]
        if int(now[1][-2:], 16) != level:
            level = int(now[1][-2:], 16)
            g.settimeout(2)
            try:
                mark = len(seen)
                say = until(g, '0304')          # the chat line; the bag waits for the next new player (0.6.93: a second one would be a second copy)
                if any(cmd(x) in ('0A0A', '0A06') for x in seen[mark:]):
                    raise SystemExit('a level up in a mission sent the bag again: the game would hold a second copy')
            except socket.timeout:
                raise SystemExit('a level up should send a chat line')
            g.settimeout(5)
            text = say[0x44:].decode('utf-16-le', 'replace').split('\0')[0]
            levels_seen.append((level + 1, now[2], now[3], now[4], text))
            print('level %d after %d hits: %d%% attack, %d%% accuracy, %d experience ends it; chat: %s' % (level + 1, hits, now[2], now[3], now[4], text))
        if status & 0x20000:
            break
if not levels_seen:
    raise SystemExit('no level up in %d art hits, experience %d (is art_exp_per_hit raised on this test server?)' % (hits, exp))
lv, attack, accuracy, ends, text = levels_seen[0]
if (lv, attack, accuracy, ends) != (2, 192, 54, 52) or 'Rising Strike reached level 2' not in text:
    raise SystemExit('level 2 should be 192%% / 54%% (re-psupedia 191-200 and 52-70 over levels 1-10), ending at 52 experience, with a chat line: %s' % (levels_seen[0],))
print('art experience and level ups ok')
g.sendall(packet(3, 4, 80))
g.close()
time.sleep(0.5)

g, bag = login(None)
again = art(bag, 0, bag=True)
if again[0] != exp or int(again[1][-2:], 16) != level:
    raise SystemExit('the art came back as %s, want experience %d level byte %d' % (again, exp, level))
print('next login: Rising Strike still level %d with %d experience' % (level + 1, exp))
g.close()
print('arts ok')
