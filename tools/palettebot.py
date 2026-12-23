"""A fake player for the palette (creator 2026-11-13: the machinegun keeps coming back after taking it off). A Repeater (a left-hand
machinegun) sits on palette row 1's left hand; the game takes it off the palette with 0105 action 4, +0x37 = the rows it is on now (0).
The saved palette must lose it, and the next login's bag must show it on no row (its palette mark 0). Then action 4 with row 2 puts it
back: saved on row 2's left hand, mark 2.
usage: python -I tools/palettebot.py <account json holding a character> [host]"""
import base64, json, os, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'lootbot.py'), encoding='utf-8').read()
exec(src[:src.index('account = json.load')])          # lootbot's helpers: login, until, action, bag_items
XUID = 'feedfacecafe%04x' % (int(time.time() * 17) & 0xFFFF)
REPEATER, REPEATER_ID = 0x01170300, 0x7102


def saved(ready=lambda a: True):
    """The account file once the server's background save (every SaveWriteSeconds, 3) has written it and ready(it) holds, up to 10 s;
    1 s was too soon. Added 2026-12-22."""
    acc = None
    for _ in range(40):
        time.sleep(0.25)
        try:
            acc = json.loads(open(path, encoding='utf-8-sig').read())
        except (OSError, ValueError):       # not written yet, or caught mid-write
            continue
        if ready(acc):
            break
    time.sleep(0.5)
    if acc is None:
        raise SystemExit('no account file ' + path + ': run against a test server with json storage (mongo_uri empty)')
    return json.loads(open(path, encoding='utf-8-sig').read())


def rows_of(palette, item):
    p = base64.b64decode(palette)
    return [(l, r) for l in range(2) for r in range(6) if struct.unpack('<I', p[l * 24 + r * 4:l * 24 + r * 4 + 4])[0] == item]


def mark_at_login():
    g, bag = login(None)
    until(g, '0236')
    item = next(x for x in bag_items(bag) if x[1] == REPEATER_ID)
    return g, bag, item[0], bag[ITEMS_AT + bag_items(bag).index(item) * 0x24 + 1]


account = json.load(open(SRC, encoding='utf-8'))
block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
block[:0x40] = 'PALBOT'.encode('utf-16-le').ljust(0x40, b'\0')
g, bag = login(block)
until(g, '0236')
g.sendall(packet(3, 4, 80))
g.close()
time.sleep(1)
path = os.path.join(os.environ['MELTY_NET_DIR'], 'accounts', XUID + '.json')
acc = saved()
ch = acc['Characters'][0]
ch['Items'].append({'Id': REPEATER_ID, 'Code': REPEATER, 'Count': 1, 'Type': 1, 'Equipped': 0, 'PpUsed': 0, 'Name': 'Repeater', 'Technics': []})
pal = bytearray(b'\xff' * 48 + bytes(24))
pal[24:28] = struct.pack('<I', REPEATER_ID)                 # row 1, left hand
ch['Palette'] = base64.b64encode(bytes(pal)).decode()
open(path, 'w', encoding='utf-8').write(json.dumps(acc).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))

g, bag, _, mark = mark_at_login()
print('Repeater on the palette at login: mark %d' % mark)
if mark != 1:
    raise SystemExit('the Repeater should start on row 1 (mark 1)')
slot = next(i for i, x in enumerate(bag_items(bag)) if x[1] == REPEATER_ID)
g.sendall(action(slot, 4, REPEATER_ID, 0, 0))               # taken off the palette
p = until(g, '0105')
g.sendall(packet(3, 4, 80))
g.close()
time.sleep(1)
left = rows_of(saved(lambda a: not rows_of(a['Characters'][0]['Palette'], REPEATER_ID))['Characters'][0]['Palette'], REPEATER_ID)
print('taken off: saved on', left or 'no row')
if left:
    raise SystemExit('the saved palette still holds the Repeater')
g, bag, _, mark = mark_at_login()
print('next login: mark %d' % mark)
if mark != 0:
    raise SystemExit('the next bag puts the Repeater back on the palette')
g.sendall(action(slot, 4, REPEATER_ID, 0, 2))               # put on row 2
until(g, '0105')
g.sendall(packet(3, 4, 80))
g.close()
time.sleep(1)
now = rows_of(saved(lambda a: rows_of(a['Characters'][0]['Palette'], REPEATER_ID))['Characters'][0]['Palette'], REPEATER_ID)
print('put on row 2: saved on', now)
if now != [(1, 1)]:
    raise SystemExit('the Repeater should be on row 2, left hand')
g, bag, _, mark = mark_at_login()
g.close()
print('next login: mark %d' % mark)
if mark != 2:
    raise SystemExit('the bag should show it on row 2')
print('palette ok')
