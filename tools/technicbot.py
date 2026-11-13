"""A fake Force whose Staff casts Foie: a new character is given a Staff and Foie (written into the test server's account file between logins,
as a shop and a used disk would), holds the Staff, sets Foie on its first button the way the game does (0105 action 3: +0x36 the technic,
+0x37 the button), casts, and must hear the Staff's PP drop by Foie's 8. An empty button takes nothing. Foie on the second button too; at the
next login the bag must carry both links on the Staff (item +0x1C: technic, level - 1 per button) and the saved Staff must keep them.
usage: python -I tools/technicbot.py <account json holding a character> [host]"""
import base64, json, os, socket, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'lootbot.py'), encoding='utf-8').read()
exec(src[:src.index('account = json.load')])          # lootbot's helpers: login, until, action, bag_items
XUID = 'feedfacecafe%04x' % (int(time.time() * 13) & 0xFFFF)
STAFF, FOIE, FOIE_ID, STAFF_ID = 0x01190100, 0x06010000, 1, 0x7001
SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
STAFF_PP = next(int(r['tail'][:4][2:] + r['tail'][:2], 16) for r in json.load(open(os.path.join(SHEETS, 'item_details.json')))['rows'] if r['item'] == '%08x' % STAFF)
FOIE_PP = next(r['pp_cost'] for r in json.load(open(os.path.join(SHEETS, 'photon_arts.json'), encoding='utf-8'))['rows'] if r['code'] == '%08x' % FOIE)


def attack(kind, step):
    q = packet(1, 2, 92)
    q[0x34] = kind
    q[0x38:0x3C] = struct.pack('<I', step)
    g.sendall(q)


def pp_message(weapon, wait):
    """The next PP message (0105 action 0xA) for this weapon, or None if none comes in time."""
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
block[:0x40] = 'TECHBOT'.encode('utf-16-le').ljust(0x40, b'\0')
g, bag = login(block)
until(g, '0236')
g.sendall(packet(3, 4, 80))
g.close()
time.sleep(1)
path = os.path.join(os.environ['MELTY_NET_DIR'], 'accounts', XUID + '.json')
saved = json.loads(open(path, encoding='utf-8-sig').read())
ch = saved['Characters'][0]
ch['Items'].append({'Id': STAFF_ID, 'Code': STAFF, 'Count': 1, 'Type': 1, 'Equipped': 0, 'PpUsed': 0, 'Name': 'Staff', 'Technics': []})
ch['Arts'].append({'Code': FOIE, 'Name': 'Foie', 'Level': 1, 'Exp': 0})
open(path, 'w', encoding='utf-8').write(json.dumps(saved).replace('"/Date(', '"\/Date(').replace(')/"', ')\/"'))     # the server's dates are \/Date(ms)\/

g, bag = login(None)
until(g, '0236')
items = bag_items(bag)
slot = next(i for i, x in enumerate(items) if x[1] == STAFF_ID)
g.sendall(action(slot, 1, STAFF_ID))
until(g, '0105')
g.sendall(action(slot, 3, STAFF_ID, FOIE_ID, 0))
until(g, '0105')
attack(2, 0x11)
left = pp_message(STAFF_ID, 3)
print('Foie from button 1: Staff PP %s of %d' % (left, STAFF_PP))
if left != STAFF_PP - FOIE_PP:
    raise SystemExit('Foie should take %d PP from the Staff' % FOIE_PP)
attack(3, 0x21)
nothing = pp_message(STAFF_ID, 1.5)
if nothing is not None:
    raise SystemExit('button 2 holds no technic, yet %d PP is left' % nothing)
print('button 2 empty: nothing taken')
g.sendall(action(slot, 3, STAFF_ID, FOIE_ID, 1))
until(g, '0105')
attack(3, 0x21)
left2 = pp_message(STAFF_ID, 3)
print('Foie from button 2: Staff PP %s' % left2)
if left2 != STAFF_PP - 2 * FOIE_PP:
    raise SystemExit('the second cast should leave %d' % (STAFF_PP - 2 * FOIE_PP))
g.sendall(packet(3, 4, 80))
g.close()
time.sleep(1)

staff = next(i for i in json.loads(open(path, encoding='utf-8-sig').read())['Characters'][0]['Items'] if i['Id'] == STAFF_ID)
if staff.get('Technics') != [FOIE_ID, FOIE_ID] or staff.get('PpUsed') != 2 * FOIE_PP:
    raise SystemExit('the saved Staff should keep Foie on both buttons and %d PP used: %s' % (2 * FOIE_PP, staff))
g, bag = login(None)
until(g, '0236')
at = ITEMS_AT + next(i for i, x in enumerate(bag_items(bag)) if x[1] == STAFF_ID) * 0x24
links = bag[at + 0x1C:at + 0x20].hex()
print('bag at the next login: Staff item +0x1C', links)
if links != '01000100':
    raise SystemExit('the bag should carry Foie (01, level 1) on both buttons')
g.close()
print('technics ok')
