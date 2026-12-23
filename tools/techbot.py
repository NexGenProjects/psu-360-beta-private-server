"""A fake Force whose Staff casts Foie (creator 2026-11-12: technics should level up like skills and bullets). A new character is given Foie
and a Staff (written into the test server's account file between logins), sets Foie on the Staff's button 1, starts Unsafe Passage and casts
at block 1's enemies (0102 kind 2, then the hit naming the Staff). Each damaging cast must raise Foie's experience; at its level's end
Foie reaches level 2 there and then (since 0.6.243, added 2026-12-22), and the city's bag names level 2 on the Staff.
usage: python -I tools/techbot.py <account json holding a character> [host]"""
import base64, json, os, re, socket, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'lootbot.py'), encoding='utf-8').read()
exec(src[:src.index('account = json.load')])          # lootbot's helpers: login, until, hit, action, bag_items
XUID = 'feedfacecafe%04x' % (int(time.time() * 7) & 0xFFFF)
BULLET, STAFF, STAFF_ID = '06010000', 0x01190100, 0x7201
LIST, ROWS = 0x2C + 0x24, 0x2C + 0x1A94


def arts_in(bag):
    return [bag[LIST + i * 8 + 4:LIST + i * 8 + 8].hex() for i in range(bag[0x2D])]


def art(p, i):
    e = p[0x30 + i * 0x38:0x38 + i * 0x38]
    r = p[0x38 + i * 0x38:0x68 + i * 0x38]
    return struct.unpack('<I', e[:4])[0], e[4:8].hex(), *struct.unpack('<HHI', r[:8])


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'TECHBOT'.encode('utf-16-le').ljust(0x40, b'\0')
block[0x42] = 2         # a Force (job 2): under AOTI's class rules a Hunter has no technics, so Foie would stay at level 1 (added 2026-12-22)
g, bag = login(block)
until(g, '0236')
g.sendall(packet(3, 4, 80))
g.close()
path = os.path.join(os.environ['MELTY_NET_DIR'], 'accounts', XUID + '.json')
for _ in range(40):                 # saves are written in the background every SaveWriteSeconds (3), so 1 s was too soon: wait as lootbot does. Added 2026-12-22.
    time.sleep(0.25)
    if os.path.exists(path):
        break
time.sleep(0.5)
if not os.path.exists(path):
    raise SystemExit('no account file ' + path + ': run against a test server with json storage (mongo_uri empty)')
saved = open(path, encoding='utf-8-sig').read()
given = '{"Code":%d,"Name":"Foie","Level":1,"Exp":18}' % int(BULLET, 16)
saved = saved.replace('"Items":[', '"Items":[{"Id":%d,"Code":%d,"Count":1,"Type":1,"Equipped":0,"PpUsed":0,"Name":"Staff","Technics":[]},' % (STAFF_ID, STAFF), 1)
saved = re.sub(r'"Arts":\[(\]?)', lambda m: '"Arts":[' + given + (']' if m.group(1) else ','), saved, count=1)
open(path, 'w', encoding='utf-8').write(saved)

g, bag = login(None)
until(g, '0236')
codes = arts_in(bag)
if BULLET not in codes:
    raise SystemExit('the bag should list Foie: %s' % codes)
at = codes.index(BULLET)
items = bag_items(bag)
gun = next(x for x in items if x[1] == STAFF_ID)
print('the bag lists %s; the Staff is %x' % (codes, gun[1]))
g.sendall(packet(8, 0x15, 44))
until(g, '0A06')
g.sendall(action(items.index(gun), 1, gun[1], 0, 0))
until(g, '0105')
g.sendall(action(items.index(gun), 3, gun[1], at, 0))   # Foie on button 1, by its place in the art list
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

# Since 0.6.243 (art_level_reload 0) an art levels up at once where it is used, in a mission too: the 0A0B that ends the bar carries the new
# level byte (the game writes it over every item carrying the art, 8224C640), a chat line comes and no bag goes again. 0.6.110's full bar that
# waited for the city is gone. Added 2026-12-22.
exp, shots, said = 0, 0, None
for e in ENEMIES:
    while said is None:
        q = packet(1, 2, 92); q[0x34] = 2; q[0x38:0x3C] = struct.pack('<I', 0x11); g.sendall(q)     # the cast
        status, left = hit(g, e, 0, gun[1])
        shots += 1
        if not status & 0x1:
            if status & 0x20000:
                break
            continue
        mark = len(seen)
        p = until(g, '0A0B')
        now = art(p, at)
        if now[0] <= exp and exp > 0:
            raise SystemExit('a damaging shot gained nothing: %s' % (now,))
        exp = now[0]
        if int(now[1][-2:], 16) != 0:
            g.settimeout(2)
            try:
                say = until(g, '0304')
            except socket.timeout:
                raise SystemExit('a level up should send a chat line')
            g.settimeout(5)
            if any(cmd(x) in ('0A0A', '0A06') for x in seen[mark:]):
                raise SystemExit('the bag went again in a mission: the game would hold a second copy')
            said = say[0x44:].decode('utf-16-le', 'replace').split(chr(0))[0]
            print('level 2 in the mission after %d shots (%d experience, level byte %s); chat: %s' % (shots, exp, now[1][-2:], said))
        if status & 0x20000:
            break
    if said:
        break
if not said or 'Foie reached level 2' not in said:
    raise SystemExit('no Foie level up in %d shots, experience %d, chat %r' % (shots, exp, said))

# the starting door out (back to the counter door, lootbot's check): the city's bag must still put Foie level 2 on the Staff
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', 1100000)
q[0x30:0x36] = struct.pack('<HHH', 3, 4, 0)
g.sendall(q)
until(g, '0236')
g.sendall(packet(2, 0x0B, 52))          # the city asks for its bag, as the game does
fresh = until(g, '0A0A')
entry = ITEMS_AT + next(i for i, x in enumerate(bag_items(fresh)) if x[1] == gun[1]) * 0x24
tail = fresh[entry + 0x1C:entry + 0x1F].hex()
print('back in the city: Staff +0x1C %s' % tail)
if tail[2:4] != '01':
    raise SystemExit('the city bag should put Foie level 2 on the Staff button 1 (place, level - 1 = 01): ' + tail)
print('technic levels ok')
g.close()
