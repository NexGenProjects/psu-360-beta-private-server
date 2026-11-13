"""A fake Force whose Staff casts Foie (creator 2026-11-12: technics should level up like skills and bullets). A new character is given Foie
and a Staff (written into the test server's account file between logins), sets Foie on the Staff's button 1, starts Unsafe Passage and casts
at block 1's enemies (0102 kind 2, then the hit naming the Staff). Each damaging cast must raise Foie's experience; at its level's end the bar
waits full in the mission and Foie reaches level 2 back in the city, with the Staff's bag entry naming level 2. Needs art_exp_per_hit raised.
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
g, bag = login(block)
until(g, '0236')
g.sendall(packet(3, 4, 80))
g.close()
time.sleep(1)
path = os.path.join(os.environ['MELTY_NET_DIR'], 'accounts', XUID + '.json')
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

exp, shots, ready = 0, 0, None
for e in ENEMIES:
    while ready is None:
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
        if int(now[1][-2:], 16) != 0:
            raise SystemExit('Foie levelled up in the mission: the gun in the game hands still has level 1 (0.6.110 waits for the city)')
        if any(cmd(x) in ('0A0A', '0A06') for x in seen[mark:]):
            raise SystemExit('the bag went again in a mission: the game would hold a second copy')
        if now[0] <= exp and now[0] < now[4] and exp > 0:
            raise SystemExit('a damaging shot gained nothing: %s' % (now,))
        exp = now[0]
        if exp >= now[4]:
            say = until(g, '0304')
            ready = say[0x44:].decode('utf-16-le', 'replace').split(chr(0))[0]
            print('full bar after %d shots (%d experience); chat: %s' % (shots, exp, ready))
        if status & 0x20000:
            break
    if ready:
        break
if not ready or 'ready for level 2' not in ready:
    raise SystemExit('no Foie bar filled in %d shots, experience %d' % (shots, exp))

# the starting door back to Clyez City 4F: the mission ends, the city's bag goes, and the level with it
mark = len(seen)
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', 1100000)
q[0x30:0x36] = struct.pack('<HHH', 3, 4, 0)
g.sendall(q)
until(g, '0236')
g.sendall(packet(2, 0x0B, 52))          # the city asks for its bag, as the game does
fresh = until(g, '0A0A')
said = []
end = time.time() + 3
while time.time() < end and not any('reached level 2' in x for x in said):
    try:
        x = until(g, '0304')
        said.append(x[0x44:].decode('utf-16-le', 'replace').split(chr(0))[0])
    except Exception:
        break
codes = arts_in(fresh)
entry = ITEMS_AT + next(i for i, x in enumerate(bag_items(fresh)) if x[1] == gun[1]) * 0x24
tail = fresh[entry + 0x1C:entry + 0x1F].hex()
print('back in the city: chat %s; Staff +0x1C %s' % (said, tail))
if not any('Foie reached level 2' in x for x in said):
    raise SystemExit('back in the city, Foie should reach level 2')
if tail[2:4] != '01':
    raise SystemExit('the city bag should put Foie level 2 on the Staff button 1 (place, level - 1 = 01): ' + tail)
print('technic levels ok')
g.close()
