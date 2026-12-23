"""A fake player that walks to Parum's GRM shop and reads the place's zone archive (020F) the way the game does: each shop clerk
(TObjNpc, class 2 type 18) in set_r0.rel must carry the model as its npc number (the game loads ob_<npc number>) and wear the model and stand where MongoDB's "Shop Counters" says (or the sheet, with no change),
and the counter in front (class 1 type 45) must keep its place in front of the clerk, turned with them.
usage: python -I tools/npcbot.py <account json holding a character> [host] [shop-id=model,x,y,z,facing ...: rows changed in MongoDB]"""
import json, math, os, struct, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nbl
src = open(os.path.join(HERE, 'shopbot.py'), encoding='utf-8').read()
exec(src[:src.index('g = login()')])            # shopbot's helpers: login, enter, trip, to_grm
SHOPS = [r for r in json.load(open(os.path.join(os.path.dirname(HERE), 'sheets', 'shops.json'), encoding='utf-8'))['rows'] if r['place'] == 'parum-grm']
PEOPLE = [int(o['params'][:4], 16) for o in json.load(open(os.path.join(os.path.dirname(HERE), 'sheets', 'lobby_objects.json'), encoding='utf-8'))['rows'] if o['place'] == 'parum-grm' and o['class'] == 2 and o['type'] == 18]
CHANGED = {a.split('=')[0]: [float(v) for v in a.split('=')[1].split(',')] for a in sys.argv[3:] if '=' in a}
archives = []
_recv = recv_packet


def recv_packet(s):
    p = _recv(s)
    if cmd(p) == '020F':
        archives.append(bytes(p))
    return p


def objects(archive):
    i = archive.find(b'NMLB')
    path = os.path.join(tempfile.gettempdir(), 'npcbot_zone.nbl')
    open(path, 'wb').write(archive[i:])
    a = nbl.read(path)
    files = {f['name']: f for f in a['files']}
    if 'set_r0.rel' not in files:
        return None
    f = files['set_r0.rel']
    rel = a['body'][f['pos']:f['pos'] + f['size']]
    out = []
    for cls, typ in ((2, 18), (1, 45)):
        head = b'\xff\xff\xff\xff' + struct.pack('>I', cls)
        at = rel.find(head)
        while at >= 0:
            if struct.unpack('>H', rel[at + 14:at + 16])[0] == typ:
                x, y, z, rx, ry, rz = struct.unpack('>6f', rel[at + 20:at + 44])
                ptr = struct.unpack('>I', rel[at + 48:at + 52])[0]
                params = rel[ptr:ptr + 0x38]     # a clerk's (TObjNpc) block can be shorter: the last object's ended the file 0x24 in; only +0..+4 are read for it, added 2026-12-22
                out.append({'cls': cls, 'x': x, 'y': y, 'z': z, 'ry': ry, 'npc': struct.unpack('>H', params[:2])[0] if cls == 2 else None,
                            'model': struct.unpack('>H', params[2:4])[0] if cls == 2 else None, 'link': params[0x34] if cls == 1 else None,
                            'camera': struct.unpack('>12f', params[4:0x34]) if cls == 1 else None})
            at = rel.find(head, at + 1)
    return out


g = login()
to_grm(g)
objs = None
for a in reversed(archives):
    objs = objects(a)
    if objs is not None:
        break
if objs is None:
    raise SystemExit('no set_r0.rel in the GRM shop')
clerks = [o for o in objs if o['cls'] == 2]
counters = [o for o in objs if o['cls'] == 1]
print('clerks', [(o['npc'], o['model'], round(o['x'], 1), round(o['y'], 1), round(o['z'], 1), o['ry']) for o in clerks])
print('counters', [(o['link'], round(o['x'], 1), round(o['y'], 1), round(o['z'], 1), o['ry']) for o in counters])
# the shop also holds people who aren't clerks (Extra Mode's people, sheets/lobby_objects.json extra-parum-grm-person-*, 2026-12-21): one clerk per counter is looked for below,
# and only the counters must match the shops. Added 2026-12-22.
if len(clerks) < len(SHOPS) or len(counters) != len(SHOPS):
    raise SystemExit('want %d clerks and counters' % len(SHOPS))
for k, r in enumerate(SHOPS):
    model, x, y, z, facing = CHANGED.get(r['id'], [r['model']] + r['pos'] + [r['ry']])
    shared = sum(1 for q in SHOPS if CHANGED.get(q['id'], [q['model']])[0] == model) > 1
    c = min((o for o in clerks if o['npc'] == int(model)), key=lambda o: abs(o['x'] - x) + abs(o['y'] - y) + abs(o['z'] - z), default=None)          # the npc number is the model the game loads (822218F8)
    if c is None or c['model'] != int(model) or max(abs(c['x'] - x), abs(c['y'] - y), abs(c['z'] - z), abs(c['ry'] - facing)) > 0.01:
        raise SystemExit('%s: clerk should be model %d at (%g, %g, %g) facing %g, is %s' % (r['id'], model, x, y, z, facing, c))
    t = math.radians(facing - r['ry'])
    dx, dz = r['at'][0] - r['pos'][0], r['at'][2] - r['pos'][2]
    want = (x + dx * math.cos(t) + dz * math.sin(t), y + r['at'][1] - r['pos'][1], z - dx * math.sin(t) + dz * math.cos(t))
    shared = shared or model in PEOPLE              # a townsperson in the same model answers to the number too (added 2026-12-23)
    linked = model <= 127 and not shared          # a signed byte (82121DF0); a shared number could find either clerk
    link = int(model) if linked else 0xFF
    lx, ly, lz = (0, 0, 0) if linked else (r['at'][0] - r['pos'][0], r['at'][1] - r['pos'][1], r['at'][2] - r['pos'][2])     # unlinked: the camera in the counter's space
    # the camera's points are turned by the clerk's facing into the world's axes, then less the counter's offset (ZoneFiles.ShopBody since
    # 2026-11-21: clerks turned +-90 were missed by an unturned camera). Added 2026-12-22.
    c, s_ = math.cos(math.radians(facing)), math.sin(math.radians(facing))
    cam = []
    for i in range(0, len(r['camera']) - 2, 3):
        cx, cy, cz = r['camera'][i:i + 3]
        cam += [cx * c + cz * s_ - lx, cy - ly, -cx * s_ + cz * c - lz]
    if not any(max(abs(o['x'] - want[0]), abs(o['y'] - want[1]), abs(o['z'] - want[2]), abs(o['ry'] - facing)) < 0.01 and o['link'] == link
               and max(abs(a - b) for a, b in zip(o['camera'], cam)) < 0.01 for o in counters):
        raise SystemExit('%s: no counter at (%.1f, %.1f, %.1f) facing %g naming clerk %d, camera %s' % ((r['id'],) + want + (facing, link, cam)))
    print('%-12s model %3d at (%g, %g, %g) facing %g, counter in front %s: ok' % (r['id'], model, x, y, z, facing, 'naming it' if linked else 'on its own, camera moved'))
g.close()
print('npcs ok')
