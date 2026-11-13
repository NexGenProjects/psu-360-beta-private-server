"""Write sheets/npc_models.json: every NPC model in the game's Object/xf_obj_npc.afs (an AFS: count, {offset, size} pairs, then the name table's
place; 0x30-byte names). A model number n is ob_<n>_<kind>_0.nbl, which a TObjNpc's params +2 names (ZoneFiles.ClerkBody). Placeholders
(ob_<n>_dummy.nbl) are left out. kind: first letter m = male, w = female; second h = human, n = newman, c = CAST, m = beast; other kinds are
the game's own special models, kept with their letters. shop_moves: the model's archive has the shop clerk motions (lb078_shop_*), as the
game's own clerks do. cap, hair, outfit: the main colour of the model's protec/protecter/helm, hair and body textures (the archive's
TMLB part: PRS body, each texture a 0x20 D3D header then 32bpp pixels in B, G, R, A order; tiled, which colour counts don't mind; names from
the TMLB entries decrypted with the archive's key, only their ends readable), 'none' without that texture; a cap is a colour only when one
colour covers 90% of it, else 'mixed'. look: the textures' own model number (np_xxx_<look>_..), so models sharing a look are look-alikes. Dev tool, never shipped.
usage: python -I tools/npc_models.py <the game's DATA folder>"""
import colorsys, json, os, re, struct, sys, tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import nbl

DATA = sys.argv[1]
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SEX, RACE = {'m': 'male', 'w': 'female'}, {'h': 'human', 'n': 'newman', 'c': 'CAST', 'm': 'beast'}
d = open(os.path.join(DATA, 'Object', 'xf_obj_npc.afs'), 'rb').read()
if d[:4] != b'AFS\0':
    raise SystemExit('not an AFS')
n = struct.unpack('<I', d[4:8])[0]
sizes = [struct.unpack('<II', d[8 + i * 8:16 + i * 8])[1] for i in range(n)]
table = struct.unpack('<I', d[8 + n * 8:12 + n * 8])[0]
HUES = ['red', 'orange', 'yellow', 'green', 'cyan', 'blue', 'purple', 'pink']


def colour(r, g, b):
    h, l, s = colorsys.rgb_to_hls(r / 255, g / 255, b / 255)
    if l < 0.15:
        return 'black'
    if s < 0.2:
        return 'white' if l > 0.75 else 'grey'
    return HUES[int(((h * 360 + 22.5) % 360) // 45)]


def textures(b):
    """{'cap'|'hair'|'outfit': main colour} of one model archive."""
    t = b.find(b'TMLB')
    if t < 0:
        return {}
    tm = bytearray(b[t:])
    tm[0:4], tm[28:32] = b'NMLB', b[28:32]
    tmp = os.path.join(tempfile.gettempdir(), 'npc_models_tex.nbl')
    open(tmp, 'wb').write(bytes(tm))
    entries = nbl.read(tmp)['files']
    hdr, cnt, unc, comp = struct.unpack('>IIII', b[t + 8:t + 24])
    at0 = (hdr + 0x7FF) & ~0x7FF
    body = nbl.prs(b[t + at0:t + at0 + comp], unc) if comp else b[t + at0:t + at0 + unc]
    out, at = {}, 0
    for f in entries:
        sub = f['sub']
        g = sub.find(b'PVRT')
        w, h = struct.unpack('<HH', sub[g + 12:g + 16])
        at += 0x20
        px = body[at:at + w * h * 4]
        at += w * h * 4
        end = re.sub(r'[^a-z]', '', f['name'].replace('.xvr', ''))
        part = 'cap' if end.endswith(('otec', 'otecter', 'elm')) else 'hair' if end.endswith('ir') else 'outfit' if end.endswith('dy') else None
        if part is None or part in out:
            continue
        count = {}
        for k in range(0, len(px) - 3, 64):
            c = colour(px[k + 2], px[k + 1], px[k])
            count[c] = count.get(c, 0) + 1
        top, many = max(count.items(), key=lambda x: x[1])
        out[part] = top if part != 'cap' or many >= 0.9 * sum(count.values()) else 'mixed'
    return out


rows = []
for i in range(n):
    name = d[table + i * 0x30:table + i * 0x30 + 32].split(b'\0')[0].decode('ascii')
    m = re.fullmatch(r'ob_(\d+)_+([a-z]+)_\d+\.nbl', name)
    if not m or 'dummy' in name:
        continue
    kind = m.group(2)
    special = not (len(kind) == 2 and kind[0] in SEX and kind[1] in RACE)
    o = struct.unpack('<I', d[8 + i * 8:12 + i * 8])[0]
    tmp = os.path.join(tempfile.gettempdir(), 'npc_models_entry.nbl')
    open(tmp, 'wb').write(d[o:o + sizes[i]])
    a = nbl.read(tmp)
    moves = any('_shop_' in f['name'] for f in a['files'])
    ynt = next((f for f in a['files'] if f['name'].endswith('.ynt')), None)
    texnames = [t.decode() for t in re.findall(rb'[a-z0-9_]{5,}', a['body'][ynt['pos']:ynt['pos'] + ynt['size']])] if ynt else []
    look = next((int(x.group(1)) for x in (re.match(r'n[po]_xxx_(?:[a-z]{2}_)?(\d{3})', t) for t in texnames) if x), int(m.group(1)))
    colours = textures(d[o:o + sizes[i]])
    rows.append({'id': 'npc-%d' % int(m.group(1)), 'shop_moves': moves, 'look': look,
                 'cap': colours.get('cap', 'none'), 'hair': colours.get('hair', 'none'), 'outfit': colours.get('outfit', 'none'), 'model': int(m.group(1)), 'file': name,
                 'sex': 'special' if special else SEX[kind[0]], 'race': ('special (%s)' % kind) if special else RACE[kind[1]],
                 'size': sizes[i], 'source': 'Object/xf_obj_npc.afs entry %d' % i})
json.dump({'sheet': 'npc_models',
           'about': "Every NPC model the game has (Object/xf_obj_npc.afs, by tools/npc_models.py): one row = one model a clerk or other NPC can wear: a TObjNpc's npc number (params +0) is the model it loads (822218F8). shop_moves: it has the clerk motions (lb078_shop_*). cap, hair, outfit: main colours of those textures; look: the model whose textures it wears (look-alikes share it). The beta's text names none of them, so sex and race come from the file name. Written into the game folder's dev/NPCs.json at every start, and checked when a shop counter's model is changed in MongoDB.",
           'columns': ['id', 'model', 'file', 'sex', 'race', 'shop_moves', 'cap', 'hair', 'outfit', 'look', 'size', 'source'], 'rows': rows},
          open(os.path.join(ROOT, 'sheets', 'npc_models.json'), 'w', encoding='utf-8', newline='\n'), indent=1)
print(len(rows), 'models,', sum(r['shop_moves'] for r in rows), 'with shop motions')
