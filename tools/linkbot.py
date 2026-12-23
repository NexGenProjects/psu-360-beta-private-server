"""A fake Force for technics and Photon Art links (creator 2026-11-12: technics set the wrong art or none, Resta and Giresta hurt).
The game names an art in 0105 action 3 by its place in the character's art list, from 0 (BagFile.ArtAt). A new character is given a Staff
and Foie, Resta, Megid and Gravity Strike after its starter Rising Strike (written into the test server's account file, as used disks would);
it sets Resta on the Staff's button 1 and Megid on button 2 by those places, and each cast must take that technic's PP. A player's hit on a
player after Resta must not hurt (it heals, here at full HP by nothing). Then it links Rising Strike (place 0) to its Saber, although Gravity
Strike was learned later: the saved Saber keeps the link and the next login's bag names Rising Strike on it (item +0x1C: family, kind, level - 1).
Added 2026-12-22: the Staff's technics survive a login. A rod's item +0x1C holds, per button, the game's own number for the technic ((element - 1)
x 10 + kind + 1, Resta 41, Megid 51; 823DD878 / 821E4238 write it, 821E4410 reads it) and its level - 1, not its art-list place, which came back
as another technic (Resta in place 2 as Gifoie). The Staff starts with Resta and Megid by place, as saves before 2026-12-22 kept them: the first
bag must show their numbers, and after the links and casts the saved Staff keeps them by art code and the next login's bag shows the numbers again.
Then a second player comes to the Colony where LINKBOT holds the Staff and must get S2C 0A01 with its technics (821E4410 reads another player's there).
Added 2026-12-22: then both go into Unsafe Passage as a party, Megid (saved one experience short of level 2) levels up on an enemy hit, and the
second player must get a new 0A01 with Megid at level 2.
usage: python -I tools/linkbot.py <account json holding a character> [host]"""
import base64, json, os, socket, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'lootbot.py'), encoding='utf-8').read()
exec(src[:src.index('account = json.load')])          # lootbot's helpers: login, until, action, bag_items, hit
XUID = 'feedfacecafe%04x' % (int(time.time() * 17) & 0xFFFF)
SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
ARTS = {r['name']: r for r in json.load(open(os.path.join(SHEETS, 'photon_arts.json'), encoding='utf-8'))['rows']}
STAFF, STAFF_ID, SABER = 0x01190100, 0x7001, 0x01090000
STAFF_PP = next(int(r['tail'][:4][2:] + r['tail'][:2], 16) for r in json.load(open(os.path.join(SHEETS, 'item_details.json')))['rows'] if r['item'] == '%08x' % STAFF)
HURT = 1


def attack(kind, step):
    q = packet(1, 2, 92)
    q[0x34] = kind
    q[0x38:0x3C] = struct.pack('<I', step)
    g.sendall(q)


def pp_message(weapon, wait):
    g.settimeout(wait)
    try:
        while True:
            p = until(g, '0105')
            if p[0x35] == 0xA and struct.unpack('<I', p[0x38:0x3C])[0] == weapon:
                return struct.unpack('<I', p[0x3C:0x40])[0]
    except (socket.timeout, SystemExit):
        return None
    finally:
        g.settimeout(5)


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'LINKBOT'.encode('utf-16-le').ljust(0x40, b'\0')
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
saved = json.loads(open(path, encoding='utf-8-sig').read())
ch = saved['Characters'][0]
ch['Items'].append({'Id': STAFF_ID, 'Code': STAFF, 'Count': 1, 'Type': 1, 'Equipped': 0, 'PpUsed': 0, 'Name': 'Staff', 'Technics': []})
if not ch['Arts']:
    ch['Arts'].append({'Code': int(ARTS['Rising Strike']['code'], 16), 'Name': 'Rising Strike', 'Level': 1, 'Exp': 0})
for name in ('Foie', 'Resta', 'Megid', 'Gravity Strike'):
    ch['Arts'].append({'Code': int(ARTS[name]['code'], 16), 'Name': name, 'Level': 1, 'Exp': 0})
place = {a['Name']: i for i, a in enumerate(ch['Arts'])}
next(i for i in ch['Items'] if i['Id'] == STAFF_ID)['Technics'] = [place['Resta'], place['Megid']]      # an old save's places (added 2026-12-22)
print('art list', [a['Name'] for a in ch['Arts']])
open(path, 'w', encoding='utf-8').write(json.dumps(saved).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))

g, bag = login(None)
until(g, '0236')
items = bag_items(bag)
slot = next(i for i, x in enumerate(items) if x[1] == STAFF_ID)


def number(name):
    """The game's number for a technic: (element - 1) x 10 + kind + 1 (added 2026-12-22)."""
    code = int(ARTS[name]['code'], 16)
    return ((code >> 16 & 0xFF) - 1) * 10 + (code >> 8 & 0xFF) + 1


WANT = bytes([number('Resta'), 0, number('Megid'), 0]).hex()
links = bag[ITEMS_AT + slot * 0x24 + 0x1C:ITEMS_AT + slot * 0x24 + 0x20].hex()
print('old save (Resta place %d, Megid place %d): Staff item +0x1C %s' % (place['Resta'], place['Megid'], links))
if links != WANT:
    raise SystemExit('the bag should name Resta and Megid by their numbers (%s), not their places' % WANT)
g.sendall(action(slot, 1, STAFF_ID))
until(g, '0105')
left = STAFF_PP
for button, name in ((0, 'Resta'), (1, 'Megid')):
    g.sendall(action(slot, 3, STAFF_ID, place[name], button))
    until(g, '0105')
    attack(2 + button, 0x11 + 0x10 * button)
    now = pp_message(STAFF_ID, 3)
    print('%s from button %d (place %d): Staff PP %s' % (name, button + 1, place[name], now))
    if now != left - ARTS[name]['pp_cost']:
        raise SystemExit('%s should take %d PP' % (name, ARTS[name]['pp_cost']))
    left = now
attack(2, 0x11)                                     # Resta again, then its hit lands on the caster
pp_message(STAFF_ID, 3)
flags, hp = hit(g, 0, 0, STAFF_ID)
print('Resta on a player: flags %x, HP %d' % (flags, hp))
if flags & HURT:
    raise SystemExit('Resta hurt the player it landed on')

items = bag_items(bag)
sslot, sid = next((i, x[1]) for i, x in enumerate(items) if x[2] in ('01090000', '00000901'))
g.sendall(action(sslot, 1, sid))
until(g, '0105')
g.sendall(action(sslot, 3, sid, place['Rising Strike'], 0))
time.sleep(0.5)
g.sendall(packet(3, 4, 80))
g.close()
for _ in range(40):                 # the file is there already: wait for the save after the link, up to 10 s (saves every 3 s). Added 2026-12-22.
    time.sleep(0.25)
    try:
        kept = next(i for i in json.loads(open(path, encoding='utf-8-sig').read())['Characters'][0]['Items'] if i['Id'] == sid)
    except ValueError:              # caught mid-write
        continue
    if kept.get('Technics'):
        break
print('saved Saber links', kept.get('Technics'))
if kept.get('Technics') != [int(ARTS['Rising Strike']['code'], 16)]:
    raise SystemExit('the Saber should keep Rising Strike linked')
# Megid one experience short of level 2 (its first tier's exp ends level 1), so one damaging Megid hit in the mission below levels it. Added 2026-12-22.
MEGID_SHORT = ARTS['Megid']['tiers'][0]['exp'] - 1
time.sleep(0.5)
saved = json.loads(open(path, encoding='utf-8-sig').read())
next(a for a in saved['Characters'][0]['Arts'] if a['Name'] == 'Megid')['Exp'] = MEGID_SHORT
# a Force from here on: the AOTI class rules (weapon_ranks.json class_rules) give a Hunter no attack technics, so Megid never rose. Added 2026-12-22.
force = bytearray(base64.b64decode(saved['Characters'][0]['Block']))
force[0x42] = 2
saved['Characters'][0]['Block'] = base64.b64encode(bytes(force)).decode()
open(path, 'w', encoding='utf-8').write(json.dumps(saved).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))
g, bag = login(None)
megid_exp = struct.unpack('<I', bag[0x2C + 0x24 + place['Megid'] * 8:0x2C + 0x24 + place['Megid'] * 8 + 4])[0]
if megid_exp != MEGID_SHORT:
    raise SystemExit('Megid should come back with %d experience, not %d' % (MEGID_SHORT, megid_exp))
until(g, '0236')
at = ITEMS_AT + next(i for i, x in enumerate(bag_items(bag)) if x[1] == sid) * 0x24
tail = bag[at + 0x1C:at + 0x1F].hex()
print('bag at the next login: Saber item +0x1C', tail)
if tail != '090600':
    raise SystemExit('the bag should name Rising Strike (09 06, level 1) on the Saber, not the later Gravity Strike')
staff = next(i for i in json.loads(open(path, encoding='utf-8-sig').read())['Characters'][0]['Items'] if i['Id'] == STAFF_ID)
print('saved Staff technics', ['%08x' % v for v in staff.get('Technics', [])])
if staff.get('Technics') != [int(ARTS['Resta']['code'], 16), int(ARTS['Megid']['code'], 16)]:
    raise SystemExit('the Staff should keep Resta and Megid by art code')
at = ITEMS_AT + next(i for i, x in enumerate(bag_items(bag)) if x[1] == STAFF_ID) * 0x24
links = bag[at + 0x1C:at + 0x20].hex()
print('bag at the next login: Staff item +0x1C', links)
if links != WANT:
    raise SystemExit('the Staff should still name Resta and Megid by their numbers (%s) after a login' % WANT)
# another player comes where LINKBOT stands, Staff in hand: their game must get its technics (S2C 0A01: LINKBOT's gid, the Staff's links and id, 2
# buttons), the only place another game finds what someone else's technic button casts (821E4410). Added 2026-12-22.
def to_colony(s):
    """/colony, as partybot goes there: out of the player's own room to where the other can see them."""
    q = packet(3, 4, 0x60)
    q[0x3F] = len('/colony')
    q[0x44:0x44 + 14] = '/colony'.encode('utf-16-le')
    s.sendall(q)
    until(s, '021B')
    s.sendall(packet(2, 0x1C, 44))


linkbot_gid = GID
g.sendall(action(next(i for i, x in enumerate(bag_items(bag)) if x[1] == STAFF_ID), 1, STAFF_ID))      # the Staff back in hand (the Saber took its place)
until(g, '0105')
to_colony(g)
until(g, '0236')
XUID = 'feedfacecafe%04x' % ((int(time.time() * 17) + 1) & 0xFFFF)
other = bytearray(block)
other[:0x40] = 'LINKSEEN'.encode('utf-16-le').ljust(0x40, b'\0')
h, _ = login(other)
until(h, '0236')
h.settimeout(8)
try:
    to_colony(h)
    t = until(h, '0A01')
except socket.timeout:
    raise SystemExit('the other player got no 0A01 for the Staff')
src, links, weapon, count = struct.unpack('<I', t[0x10:0x14])[0], t[0x2C:0x34].hex(), struct.unpack('<I', t[0x34:0x38])[0], t[0x38]
print('the other player: 0A01 for %x, weapon %x, %d technics, links %s' % (src, weapon, count, links))
if src != linkbot_gid or weapon != STAFF_ID or count != 2 or links != WANT + '0000' * 2:
    raise SystemExit('0A01 should name LINKBOT (%x), the Staff and Resta and Megid' % linkbot_gid)

# A technic level up must reach the others too (added 2026-12-22): their games cast and show LINKBOT's Megid from the row 0A01 gave them, at the level
# it came with. LINKBOT and LINKSEEN party up and go into Unsafe Passage together (partybot's way); one Megid hit on an enemy takes Megid to level 2,
# and LINKSEEN must get a new 0A01 naming Megid at level 2 (link byte 1).
seen_gid = GID
QUEST = 1000000


def to_counter(s):
    q = packet(8, 0x11, 60)
    q[0x2C] = 1
    q[0x2E:0x38] = struct.pack('<HHHI', 3, 4, 6, 0)
    s.sendall(q)
    until(s, '0236')
    s.sendall(packet(0xC, 5, 48))
    until(s, '0C06')


q = packet(0x10, 0x0A, 0x70)                 # LINKBOT invites LINKSEEN, who says yes
q[0x2C:0x30] = struct.pack('<I', seen_gid)
g.sendall(q)
inv = until(h, '100A')
q = packet(0x10, 0x0C, 0x80)
q[0x2C:0x3C] = inv[0x2C:0x3C]
q[0x3C] = 1
q[0x40:0x80] = inv[0x3C:0x7C]
h.sendall(q)
until(g, '1005')
until(h, '1005')
to_counter(g)
to_counter(h)
q = packet(0xC, 1, 48)
q[0x2C:0x30] = struct.pack('<I', QUEST)
g.sendall(q)
if until(g, '0C02')[0x2C] != 0:
    raise SystemExit('LINKBOT could not start the mission')
until(h, '1015')
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', QUEST)
q[0x30:0x38] = bytes([0xFF] * 8)
g.sendall(q)
until(g, '0236')
g.sendall(packet(8, 0x14, 44))               # the leader's block loaded (0814, then 0808); LINKSEEN is taken in once it has
until(g, '1202')
g.sendall(packet(8, 8, 48))
until(h, '0205')                             # LINKSEEN taken in with the leader: the mission's map, then its load ends
until(h, '0236')
h.sendall(packet(8, 8, 48))
until(h, '1202')
print('LINKBOT and LINKSEEN in Unsafe Passage together')
for enemy in ENEMIES:
    status = 0
    for _ in range(6):
        attack(3, 0x21)                      # Megid from button 2, then its hit on the enemy
        status, _left = hit(g, enemy, 0, STAFF_ID)
        if status & HURT or status & 0x20000:
            break
    if status & HURT:
        break
else:
    raise SystemExit('no Megid hit landed on an enemy')
print('Megid hit enemy %x (status %x)' % (enemy, status))
h.settimeout(5)
try:
    while True:
        t = until(h, '0A01')
        if struct.unpack('<I', t[0x10:0x14])[0] == linkbot_gid:
            break
except socket.timeout:
    raise SystemExit('LINKSEEN got no new 0A01 after Megid went up a level')
links = t[0x2C:0x34].hex()
print('LINKSEEN after the level up: 0A01 links %s' % links)
if links != bytes([number('Resta'), 0, number('Megid'), 1]).hex() + '0000' * 2:
    raise SystemExit('the new 0A01 should name Megid at level 2 (link byte 1) beside Resta at level 1')
h.close()
g.close()
print('links ok')
