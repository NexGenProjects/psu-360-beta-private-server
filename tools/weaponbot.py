"""A fake player for a Colony shop room: the weapon shop by default, or another room with ROOMBOT_ZONE=<zones id>
(creator 2026-11-13: the Grinder Room, colony-grinder). For the Guardians weapon shop (creator 2026-11-11): from 2F's west doorway into cg0101's weapons room, where the zone
archive (020F) must hold its clerks and counters as sheets/shops.json places them; each counter opens (1A01 -> 1A02) and lists what
sheets/shop_items.json sells there (010A kind 1); then the corridor's south end takes the player back to the 2F passage.
usage: python -I tools/weaponbot.py <account json holding a character> [host]"""
import json, os, struct, sys, tempfile
ZONE_ID = os.environ.get('ROOMBOT_ZONE', 'colony-weapons')

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nbl
src = open(os.path.join(HERE, 'shopbot.py'), encoding='utf-8').read()
exec(src[:src.index('g = login()')])            # shopbot's helpers: login, enter, trip, where
SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
sheet = lambda n: json.load(open(os.path.join(SHEETS, n + '.json'), encoding='utf-8'))['rows']
ZONE = next(z for z in sheet('zones') if z['id'] == ZONE_ID)
SHOPS = [s for s in sheet('shops') if s['place'] == ZONE['id']]
ITEMS = sheet('shop_items')
EXITS = {e['id']: e for e in sheet('exits')}
archives = []
_recv = recv_packet


def recv_packet(s):
    p = _recv(s)
    if cmd(p) == '020F':
        archives.append(bytes(p))
    return p


def objects(archive):
    i = archive.find(b'NMLB')
    path = os.path.join(tempfile.gettempdir(), 'weaponbot_zone.nbl')
    open(path, 'wb').write(archive[i:])
    a = nbl.read(path)
    f = next((f for f in a['files'] if f['name'] == 'set_r0.rel'), None)
    if f is None:
        return None
    rel = a['body'][f['pos']:f['pos'] + f['size']]
    out = []
    for cls, typ in ((2, 18), (1, 45)):
        head = b'\xff\xff\xff\xff' + struct.pack('>I', cls)
        at = rel.find(head)
        while at >= 0:
            if struct.unpack('>H', rel[at + 14:at + 16])[0] == typ:
                x, y, z = struct.unpack('>3f', rel[at + 20:at + 32])
                ptr = struct.unpack('>I', rel[at + 48:at + 52])[0]
                prm = rel[ptr:ptr + 0x3C]
                out.append({'cls': cls, 'pos': (x, y, z), 'npc': struct.unpack('>H', prm[:2])[0] if cls == 2 else None,
                            'link': prm[0x34] if cls == 1 else None, 'shop': struct.unpack('>H', prm[0x36:0x38])[0] if cls == 1 else None,
                            'menu': prm[0x38] if cls == 1 else None})
            at = rel.find(head, at + 1)
    return out


def shop_packet(kind, param, count=0):          # as shopbot's: 1 list, 2 buy, 4 sell, 5 leave
    q = packet(1, 0x0A, 0x3C)
    q[0x34], q[0x36], q[0x37] = kind, count, count if kind != 4 else 0
    q[0x38:0x3C] = struct.pack('<I', param)
    return q


def near(a, b):
    return max(abs(p - q) for p, q in zip(a, b)) < 0.6


g = login()
q = packet(3, 4, 0x60)
q[0x3F] = len('/colony')
q[0x44:0x44 + 14] = '/colony'.encode('utf-16-le')
g.sendall(q)
until(g, '021B')
print('start  ', where(enter(g)))
print('to 2F   ', trip(g, 192, 34.7, -520))
door = EXITS[ZONE_ID + '-door']
archives.clear()
got = trip(g, *door['at'])
print('doorway ', got)
want = 'zone %d map %d entry 0 at (%.0f, %.0f, %.0f)' % (ZONE['zone'], ZONE['map'], *ZONE['spawn'])
if got != want:
    raise SystemExit('the 2F doorway should lead to %s, got %s' % (want, got))
objs = next((o for o in (objects(a) for a in reversed(archives)) if o is not None), None)
if objs is None and SHOPS:
    raise SystemExit('no set_r0.rel in the weapon shop')
for s in SHOPS:
    c = next((o for o in objs if o['cls'] == 2 and o['npc'] == s['model'] and near(o['pos'], s['pos'])), None)
    k = next((o for o in objs if o['cls'] == 1 and o['shop'] == s['shop'] and near(o['pos'], s['at'])), None)
    if c is None or k is None or k['link'] not in (s['model'], None, -1, 255) or k['menu'] != (s['menu'] or s['heading'][0]):      # heading: the window's title (added 2026-12-23); a model worn twice links no clerk
        raise SystemExit('%s: clerk %s, counter %s' % (s['id'], c, k))
    t = packet(0x1A, 1, 0x40)
    t[0x30:0x34] = struct.pack('<I', s['shop'])
    g.sendall(t)
    until(g, '1A02')
    if s['menu'] != 0:          # a menu the server can't serve yet (grinding): an unknown request is answered with a refusal, never silence
        g.sendall(shop_packet(6, 0x1001))
        p, _ = until(g, '010A')
        if not p[0x35] & 1:
            raise SystemExit('%s: request kind 6 not refused (flags %d)' % (s['name'], p[0x35]))
        g.sendall(shop_packet(5, s['shop']))
        print('%-8s clerk model %d at %s, counter in front, menu %d opens, unknown request refused: ok' % (s['name'], s['model'], s['pos'], s['menu']))
        continue
    g.sendall(shop_packet(1, s['shop']))
    p, _ = until(g, '010A')
    n = len([i for i in ITEMS if i['counter'] == s['id']])
    if p[0x35] & 1 or p[0x36] != n:
        raise SystemExit('%s lists %d items (flags %d), the sheet has %d' % (s['name'], p[0x36], p[0x35], n))
    g.sendall(shop_packet(5, s['shop']))
    print('%-8s clerk model %d at %s, counter in front, lists %d items: ok' % (s['name'], s['model'], s['pos'], n))
back = EXITS[ZONE_ID + '-back']
got = trip(g, *back['at'])
want = 'zone 1 map 2 entry 0 at (%.0f, %.0f, %.0f)' % tuple(back['arrive'])
print('back    ', got)
if got != want:
    raise SystemExit('the corridor should lead back to %s, got %s' % (want, got))
g.close()
print(ZONE['name'] + ' ok')
