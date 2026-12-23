"""A fake gunner with Yukki's arts (creator 2026-11-12: changing a gun's Photon Art keeps going back to another one). The art list is
Rising Strike, Frozen Fury, Frozen Shot, Burning Shot, Frozen Hit, Twin Freeze, as Yukki's; a Blaster (a rifle) is given. It links
Frozen Shot (place 2) although Burning Shot (place 3, also a rifle bullet) was learned later, shoots (Frozen Shot's 6 PP, not Burning
Shot's 5), switches to Burning Shot and back, and the next login's bag must still name Frozen Shot on the Blaster (+0x1C: 0E 02, level 1).
usage: python -I tools/gunlinkbot.py <account json holding a character> [host]"""
import base64, json, os, socket, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'lootbot.py'), encoding='utf-8').read()
exec(src[:src.index('account = json.load')])          # lootbot's helpers: login, until, action, bag_items
XUID = 'feedfacecafe%04x' % (int(time.time() * 13) & 0xFFFF)
SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
ARTS = {r['name']: r for r in json.load(open(os.path.join(SHEETS, 'photon_arts.json'), encoding='utf-8'))['rows']}
BLASTER, BLASTER_ID = 0x010E0200, 0x7101
ORDER = ('Rising Strike', 'Frozen Fury', 'Frozen Shot', 'Burning Shot', 'Frozen Hit', 'Twin Freeze')


def attack(kind, step):
    q = packet(1, 2, 92)
    q[0x34] = kind
    q[0x38:0x3C] = struct.pack('<I', step)
    g.sendall(q)


def pp_left(weapon, before=None):
    """The PP after the next shot; with before, a message that doesn't drop below it is PP coming back by itself (every 5 s, 0.6.14), not
    the shot, and is skipped. Added 2026-12-22."""
    while True:
        p = until(g, '0105')
        while p[0x35] != 0xA or struct.unpack('<I', p[0x38:0x3C])[0] != weapon:
            p = until(g, '0105')
        left = struct.unpack('<I', p[0x3C:0x40])[0]
        if before is None or left < before:
            return left
        before = left


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'GUNBOT'.encode('utf-16-le').ljust(0x40, b'\0')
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
ch['Items'].append({'Id': BLASTER_ID, 'Code': BLASTER, 'Count': 1, 'Type': 1, 'Equipped': 0, 'PpUsed': 0, 'Name': 'Blaster', 'Technics': []})
ch['Arts'] = [{'Code': int(ARTS[n]['code'], 16), 'Name': n, 'Level': 1, 'Exp': 0} for n in ORDER]
open(path, 'w', encoding='utf-8').write(json.dumps(saved).replace('"/Date(', '"\/Date(').replace(')/"', ')\/"'))

g, bag = login(None)
until(g, '0236')
slot = next(i for i, x in enumerate(bag_items(bag)) if x[1] == BLASTER_ID)
g.sendall(action(slot, 1, BLASTER_ID))
until(g, '0105')
g.sendall(action(slot, 3, BLASTER_ID, ORDER.index('Frozen Shot'), 0))
until(g, '0105')
attack(2, 0x11)
first = pp_left(BLASTER_ID, 1 << 30)
attack(2, 0x11)
second = pp_left(BLASTER_ID, first)
cost = first - second
print('a shot with Frozen Shot linked costs', cost)
if cost != ARTS['Frozen Shot']['pp_cost']:
    raise SystemExit('the shot should be Frozen Shot (%d PP), not Burning Shot' % ARTS['Frozen Shot']['pp_cost'])
for name in ('Burning Shot', 'Frozen Shot'):
    g.sendall(action(slot, 3, BLASTER_ID, ORDER.index(name), 0))
    until(g, '0105')
time.sleep(0.5)
g.sendall(packet(3, 4, 80))
g.close()
for _ in range(40):                 # wait for the save after the links, up to 10 s (saves every 3 s), as linkbot does. Added 2026-12-22.
    time.sleep(0.25)
    try:
        kept = next(i for i in json.loads(open(path, encoding='utf-8-sig').read())['Characters'][0]['Items'] if i['Id'] == BLASTER_ID)
    except (ValueError, OSError):   # caught mid-write, or while the server swaps the file in
        continue
    if kept.get('Technics') == [int(ARTS['Frozen Shot']['code'], 16)]:
        break
print('saved Blaster links', kept.get('Technics'))
if kept.get('Technics') != [int(ARTS['Frozen Shot']['code'], 16)]:
    raise SystemExit('the Blaster should keep Frozen Shot linked')
g, bag = login(None)
until(g, '0236')
at = ITEMS_AT + next(i for i, x in enumerate(bag_items(bag)) if x[1] == BLASTER_ID) * 0x24
tail = bag[at + 0x1C:at + 0x1F].hex()
print('bag at the next login: Blaster item +0x1C', tail)
if tail != '0e0200':
    raise SystemExit('the bag should name Frozen Shot (0E 02, level 1) on the Blaster')
g.close()
print('gun links ok')
