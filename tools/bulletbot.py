"""A fake player whose handgun carries a bullet: a new character is given Frozen Hit (written into the test server's account file between
logins, as a used disk would), equips the Handgun, links the bullet to it (0105 action 3, added 2026-12-22), starts Unsafe Passage and shoots
block 1's enemies. A linked bullet works on every shot, so each damaging shot has to bring 0A0B with the bullet's experience up, and a level's
end a level up there and then (0.6.243) with a chat line. Frozen Hit is given 24 of its level's 28 experience, so the sheet's art_exp_per_hit
works (added 2026-12-22).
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
path = os.path.join(os.environ['MELTY_NET_DIR'], 'accounts', XUID + '.json')
for _ in range(40):                 # saves are written in the background every SaveWriteSeconds (3), so 1 s was too soon: wait as lootbot does. Added 2026-12-22.
    time.sleep(0.25)
    if os.path.exists(path):
        break
time.sleep(0.5)
if not os.path.exists(path):
    raise SystemExit('no account file ' + path + ': run against a test server with json storage (mongo_uri empty)')
saved = open(path, encoding='utf-8-sig').read()
given = '{"Code":%d,"Name":"Frozen Hit","Level":1,"Exp":24}' % int(BULLET, 16)    # 4 short of its 28: a few shots level it at the sheet's art_exp_per_hit 1, added 2026-12-22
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
g.sendall(action(items.index(gun), 3, gun[1], at, 0))   # link Frozen Hit by its place in the art list (0105 action 3): no weapon takes an art
until(g, '0105')                                        # by itself since 2026-12-04, so the shots gained nothing. Added 2026-12-22.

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
# level byte, a chat line comes and no bag goes again. 0.6.110's full bar that waited for the city is gone. Added 2026-12-22.
exp, shots, said = 0, 0, None
for e in ENEMIES:
    while said is None:
        status, left = hit(g, e, 0, gun[1])            # a plain shot: no art bit, the linked bullet works anyway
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
            print('level 2 in the mission after %d shots (%d experience); chat: %s' % (shots, exp, said))
        if status & 0x20000:
            break
    if said:
        break
if not said or 'Frozen Hit reached level 2' not in said:
    raise SystemExit('no Frozen Hit level up in %d shots, experience %d, chat %r (is art_exp_per_hit raised on this test server?)' % (shots, exp, said))

# the starting door out (back to the counter door, lootbot's check): the city's bag must still put Frozen Hit level 2 on the Handgun
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', 1100000)
q[0x30:0x36] = struct.pack('<HHH', 3, 4, 0)
g.sendall(q)
until(g, '0236')
g.sendall(packet(2, 0x0B, 52))          # the city asks for its bag, as the game does
fresh = until(g, '0A0A')
entry = ITEMS_AT + next(i for i, x in enumerate(bag_items(fresh)) if x[1] == gun[1]) * 0x24
tail = fresh[entry + 0x1C:entry + 0x1F].hex()
print('back in the city: Handgun +0x1C %s' % tail)
if tail != '140201':
    raise SystemExit('the city bag should put Frozen Hit level 2 on the Handgun (14 02 01): ' + tail)
print('bullets ok')
g.close()
