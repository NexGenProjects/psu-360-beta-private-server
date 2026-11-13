"""A fake player whose handgun carries a bullet: a new character is given Frozen Hit (written into the test server's account file between
logins, as a used disk would), equips the Handgun, starts Unsafe Passage and shoots block 1's enemies. A bullet works on every shot, so each
damaging shot has to bring 0A0B with the bullet's experience up, and a level's end a level up with a chat line. Run it against a test server
whose sheets_dir raises art_exp_per_hit (13 makes Frozen Hit level up every third shot, its 28 a level).
usage: python -I tools/bulletbot.py <account json holding a character> [host]"""
import base64, json, os, re, socket, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'lootbot.py'), encoding='utf-8').read()
exec(src[:src.index('account = json.load')])          # lootbot's helpers: login, until, hit, action, bag_items
XUID = 'feedfacecafe%04x' % (int(time.time() * 11) & 0xFFFF)
BULLET, HANDGUN = '05140200', '01140000'
LIST, ROWS = 0x2C + 0x24, 0x2C + 0x1A94


def arts_in(bag):
    return [bag[LIST + i * 8 + 4:LIST + i * 8 + 8].hex() for i in range(bag[0x2D])]


def art(p, i):
    e = p[0x30 + i * 0x38:0x38 + i * 0x38]
    r = p[0x38 + i * 0x38:0x68 + i * 0x38]
    return struct.unpack('<I', e[:4])[0], e[4:8].hex(), *struct.unpack('<HHI', r[:8])


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'BULLETBOT'.encode('utf-16-le').ljust(0x40, b'\0')
g, bag = login(block)
until(g, '0236')
g.sendall(packet(3, 4, 80))
g.close()
time.sleep(1)
path = os.path.join(os.environ['MELTY_NET_DIR'], 'accounts', XUID + '.json')
saved = open(path, encoding='utf-8-sig').read()
given = '{"Code":%d,"Name":"Frozen Hit","Level":1,"Exp":0}' % int(BULLET, 16)
saved = re.sub(r'"Arts":\[(\]?)', lambda m: '"Arts":[' + given + (']' if m.group(1) else ','), saved, count=1)
open(path, 'w', encoding='utf-8').write(saved)

g, bag = login(None)
until(g, '0236')
codes = arts_in(bag)
if BULLET not in codes:
    raise SystemExit('the bag should list Frozen Hit: %s' % codes)
at = codes.index(BULLET)
items = bag_items(bag)
gun = next(x for x in items if x[2] == HANDGUN)
print('the bag lists %s; the Handgun is %x' % (codes, gun[1]))
g.sendall(packet(8, 0x15, 44))
until(g, '0A06')
g.sendall(action(items.index(gun), 1, gun[1], 0, 0))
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
        status, left = hit(g, e, 0, gun[1])            # a plain shot: no art bit, the bullet works anyway
        shots += 1
        if not status & 0x1:
            if status & 0x20000:
                break
            continue
        mark = len(seen)
        p = until(g, '0A0B')
        now = art(p, at)
        if int(now[1][-2:], 16) != 0:
            raise SystemExit('Frozen Hit levelled up in the mission: the gun in the game hands still has level 1 (0.6.110 waits for the city)')
        if any(cmd(x) in ('0A0A', '0A06') for x in seen[mark:]):
            raise SystemExit('the bag went again in a mission: the game would hold a second copy')
        if now[0] <= exp and now[0] < now[4]:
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
    raise SystemExit('no Frozen Hit bar filled in %d shots, experience %d' % (shots, exp))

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
print('back in the city: chat %s; Handgun +0x1C %s' % (said, tail))
if not any('Frozen Hit reached level 2' in x for x in said):
    raise SystemExit('back in the city, Frozen Hit should reach level 2')
if tail != '140201':
    raise SystemExit('the city bag should put Frozen Hit level 2 on the Handgun (14 02 01): ' + tail)
print('bullets ok')
g.close()
