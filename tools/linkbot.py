"""A fake Force for technics and Photon Art links (creator 2026-11-12: technics set the wrong art or none, Resta and Giresta hurt).
The game names an art in 0105 action 3 by its place in the character's art list, from 0 (BagFile.ArtAt). A new character is given a Staff
and Foie, Resta, Megid and Gravity Strike after its starter Rising Strike (written into the test server's account file, as used disks would);
it sets Resta on the Staff's button 1 and Megid on button 2 by those places, and each cast must take that technic's PP. A player's hit on a
player after Resta must not hurt (it heals, here at full HP by nothing). Then it links Rising Strike (place 0) to its Saber, although Gravity
Strike was learned later: the saved Saber keeps the link and the next login's bag names Rising Strike on it (item +0x1C: family, kind, level - 1).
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
time.sleep(1)
path = os.path.join(os.environ['MELTY_NET_DIR'], 'accounts', XUID + '.json')
saved = json.loads(open(path, encoding='utf-8-sig').read())
ch = saved['Characters'][0]
ch['Items'].append({'Id': STAFF_ID, 'Code': STAFF, 'Count': 1, 'Type': 1, 'Equipped': 0, 'PpUsed': 0, 'Name': 'Staff', 'Technics': []})
if not ch['Arts']:
    ch['Arts'].append({'Code': int(ARTS['Rising Strike']['code'], 16), 'Name': 'Rising Strike', 'Level': 1, 'Exp': 0})
for name in ('Foie', 'Resta', 'Megid', 'Gravity Strike'):
    ch['Arts'].append({'Code': int(ARTS[name]['code'], 16), 'Name': name, 'Level': 1, 'Exp': 0})
place = {a['Name']: i for i, a in enumerate(ch['Arts'])}
print('art list', [a['Name'] for a in ch['Arts']])
open(path, 'w', encoding='utf-8').write(json.dumps(saved).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))

g, bag = login(None)
until(g, '0236')
items = bag_items(bag)
slot = next(i for i, x in enumerate(items) if x[1] == STAFF_ID)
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
time.sleep(1)
kept = next(i for i in json.loads(open(path, encoding='utf-8-sig').read())['Characters'][0]['Items'] if i['Id'] == sid)
print('saved Saber links', kept.get('Technics'))
if kept.get('Technics') != [int(ARTS['Rising Strike']['code'], 16)]:
    raise SystemExit('the Saber should keep Rising Strike linked')
g, bag = login(None)
until(g, '0236')
at = ITEMS_AT + next(i for i, x in enumerate(bag_items(bag)) if x[1] == sid) * 0x24
tail = bag[at + 0x1C:at + 0x1F].hex()
print('bag at the next login: Saber item +0x1C', tail)
if tail != '090600':
    raise SystemExit('the bag should name Rising Strike (09 06, level 1) on the Saber, not the later Gravity Strike')
g.close()
print('links ok')
