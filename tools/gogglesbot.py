"""A fake player tries to lose the goggles (added 2026-12-23, user: they can never be removed from the palette and never be sold). A new character has one pair
on their palette row; a palette saved without them, a sale (both ways), a drop and a use leave them there; an old character with another item on that row keeps
it on a free row; a full bag gets the goggles once a place is free.
usage: python -I tools/gogglesbot.py <account json holding a character> [host]   (json storage only)"""
import base64, json, os, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'palettebot.py'), encoding='utf-8').read()
exec(src[:src.index('def rows_of')])
F = json.load(open(os.path.join(os.path.dirname(HERE), 'sheets', 'bag_palette.json'), encoding='utf-8'))
F = {r['id']: r['value'] for r in F['rows']}
CODE, ROW = int(F['fixed_item'], 16), F['fixed_row'] - 1
PAIR = bytes.fromhex(F['fixed_item'])


def goggles(bag):
    return [(i, x[1]) for i, x in enumerate(bag_items(bag)) if bag[ITEMS_AT + i * 0x24 + 8:ITEMS_AT + i * 0x24 + 12] in (PAIR, PAIR[::-1])]


def rows(a):
    p = base64.b64decode(a['Characters'][0]['Palette'])
    return [p[48 + r * 4:52 + r * 4].hex() for r in range(6)]


def check(where, a, others=None):
    n = [i for i in a['Characters'][0]['Items'] if i['Code'] == CODE]
    if len(n) != 1 or n[0]['Count'] != 1:
        raise SystemExit('%s: %d pairs of goggles saved' % (where, len(n)))
    if rows(a)[ROW] != PAIR.hex() or rows(a).count(PAIR.hex()) != 1:
        raise SystemExit('%s: item rows %s' % (where, rows(a)))
    if others is not None and [r for i, r in enumerate(rows(a)) if i != ROW][:len(others)] != others:
        raise SystemExit('%s: the other rows are %s' % (where, rows(a)))
    print(where + ': one pair, on row %d' % (ROW + 1))


def shop(kind, param, count):
    q = packet(1, 0x0A, 0x3C)
    q[0x34], q[0x36], q[0x37] = kind, count, 0
    q[0x38:0x3C] = struct.pack('<I', param)
    return q


def leave(g):
    g.sendall(packet(3, 4, 80))
    g.close()
    time.sleep(4)
    return saved()


def write(a):
    open(path, 'w', encoding='utf-8').write(json.dumps(a).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'GOGBOT'.encode('utf-16-le').ljust(0x40, b'\0')
g, bag = login(block)
until(g, '0236')
path = os.path.join(os.environ['MELTY_NET_DIR'], 'accounts', XUID + '.json')
if len(goggles(bag)) != 1:
    raise SystemExit('a new character has %d pairs' % len(goggles(bag)))
slot, item = goggles(bag)[0]
acc = saved(lambda a: a['Characters'] and a['Characters'][0]['Palette'])
check('new character', acc)
start = rows(acc)

q = packet(1, 9, 124)                                        # the palette saved with nothing on it
q[0x34:0x64] = b'\xff' * 48
g.sendall(q)
for kind in (2, 3):                                         # both ways of selling
    g.sendall(shop(kind, item, 1))
    until(g, '010A')
q = action(slot, 5, item, 0, 0) + bytes(16)                   # dropped
q[0:4] = struct.pack('<I', len(q))
q[0x3C:0x40] = struct.pack('<I', 1)
g.sendall(q)
g.sendall(action(slot, 7, item, 0, 0))                       # used
g.sendall(action(slot, 1, item, 0, 0))                       # put on and off
g.sendall(action(slot, 2, item, 0, 0))
time.sleep(1)
check('saved empty, sold, dropped, used', leave(g))

g, bag = login(None)
until(g, '0236')
if len(goggles(bag)) != 1:
    raise SystemExit('next login: %d pairs' % len(goggles(bag)))
acc = leave(g)
check('next login', acc)

ch = acc['Characters'][0]                                    # an old character: no goggles, something else on that row
ch['Items'] = [i for i in ch['Items'] if i['Code'] != CODE]
food = next(i for i in ch['Items'] if i['Code'] >> 24 == 3)
mine = struct.pack('>I', food['Code'])
pal = bytearray(b'\xff' * 48 + bytes(24))
pal[48 + ROW * 4:52 + ROW * 4] = mine
ch['Palette'] = base64.b64encode(bytes(pal)).decode()
write(acc)
g, bag = login(None)
until(g, '0236')
acc = leave(g)
check('old character', acc)
if mine.hex() not in rows(acc):
    raise SystemExit('the item that stood on the row left the palette: %s' % rows(acc))

ch = acc['Characters'][0]                                    # a full bag
ch['Items'] = [i for i in ch['Items'] if i['Code'] != CODE]
n = 0
while len(ch['Items']) < 60:
    n += 1
    ch['Items'].append({'Id': 0x7200 + n, 'Code': 0x01170300, 'Count': 1, 'Type': 1, 'Equipped': 0, 'PpUsed': 0, 'Name': 'Repeater', 'Technics': []})
write(acc)
g, bag = login(None)
until(g, '0236')
if bag[0x2C] != 60 or goggles(bag):
    raise SystemExit('full bag: %d items, %d pairs' % (bag[0x2C], len(goggles(bag))))
acc = leave(g)
if len(acc['Characters'][0]['Items']) != 60:
    raise SystemExit('full bag: %d items kept' % len(acc['Characters'][0]['Items']))
acc['Characters'][0]['Items'].pop()
write(acc)
g, bag = login(None)
until(g, '0236')
check('a full bag with a place free again', leave(g))
print('goggles ok')
