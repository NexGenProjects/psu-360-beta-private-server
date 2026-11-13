"""Work out sheets/photon_arts.json from the game's own skill tables (itemSkillParam_*.ynr), names (ItemAbilityText) and starter
pack (playerItemPack.ynr), the way the offline server reads them (823DFF68, 823E1AA8, 823DFC28, 823E0070). Dev tool, never shipped.
usage: python -I tools/photon_arts.py <folder of unpacked ga_ItemParam files> <folder of unpacked _AE text files> <playerItemPack.ynr>"""
import glob, json, os, struct, sys

SRC, TEXT, PACK = sys.argv[1], sys.argv[2], sys.argv[3]
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEET = os.path.join(ROOT, 'sheets', 'photon_arts.json')
FIRST_TABLE = 0x1C      # a file's first table sits here, so its first pointer gives the file's place in the archive
HEAD, ROW, KINDS, SKILL_CATEGORY = 0xC, 0x24, 7, 4
s16 = lambda d, a: struct.unpack('>h', d[a:a + 2])[0]
u16 = lambda d, a: struct.unpack('>H', d[a:a + 2])[0]
u32 = lambda d, a: struct.unpack('>I', d[a:a + 4])[0]


def text(name):
    """A text file: groups of UTF-16 lines (little-endian, like every _AE text file)."""
    d = open(os.path.join(TEXT, name + '_AE.bin'), 'rb').read()
    le = lambda o: struct.unpack('<I', d[o:o + 4])[0]
    at = le(4)
    first = le(le(at))
    n = (le(at) - at) // 4
    groups = []
    for g in range(n):
        a = le(at + g * 4)
        b = le(at + (g + 1) * 4) if g + 1 < n else first
        lines = []
        for i in range((b - a) // 4):
            o = e = le(a + i * 4)
            while e + 1 < len(d) and d[e:e + 2] != b'\0\0':
                e += 2
            lines.append(d[o:e].decode('utf-16-le'))
        groups.append(lines)
    return groups


names = text('ItemAbilityText')        # skills: group = weapon family - 1, line = kind
pack = open(PACK, 'rb').read()
starters = {pack[at:at + 3] for at in range(0x20, 0x20 + 0x110 * 8, 0x110)}    # the skill each of the 8 packs starts with
rows = []
for path in sorted(glob.glob(os.path.join(SRC, 'itemSkillParam_*.ynr'))):
    family = int(os.path.basename(path).split('_')[1][:2])
    d = open(path, 'rb').read()
    root = u32(d, 8)
    tiers, table = u32(d, root), u32(d, root + 4)
    pos = table - FIRST_TABLE
    for kind in range(KINDS):
        base = u32(d, root + 8 + kind * 4)
        if not base:
            continue
        out = []
        for t in range(tiers):
            r = d[base - pos + t * ROW:][:ROW]
            pairs = b''.join(d[table - pos + r[0x18 + i] * 4:][:4] for i in range(3))
            out.append({'head': r[:HEAD].hex(), 'exp': u32(r, 0xC), 'exp_step': u16(r, 0x10), 'attack': s16(r, 0x12), 'attack_growth': r[0x16],
                        'accuracy': s16(r, 0x14), 'accuracy_growth': r[0x17], 'pairs': pairs.hex()})
        code = bytes([SKILL_CATEGORY, family, kind])
        g = names[family - 1] if family - 1 < len(names) else []
        rows.append({'id': 'art-%02x%02x' % (family, kind), 'code': code.hex() + '00', 'name': g[kind] if kind < len(g) and g[kind] else 'Unnamed',
                     'family': family, 'kind': kind, 'starter': code in starters, 'max_level': tiers * 10,
                     'attack_percent': out[0]['attack'], 'accuracy_percent': out[0]['accuracy'], 'pp_cost': int(out[0]['head'][8:10], 16), 'exp': out[0]['exp'],
                     'tiers': out, 'source': os.path.basename(path) + ' kind %d, %d tiers of 10 levels; ItemAbilityText group %d line %d' % (kind, tiers, family - 1, kind)})
json.dump({'sheet': 'photon_arts',
           'about': "Every skill photon art in the game's own tables, one row per art; a player owns the ones in their character's Arts (starter ones from the first login, the rest from disks). "
                    "Generated into Zones.PhotonArts. Each tier is 10 levels (823DFF68): attack and accuracy are the tier's base plus growth per level past the tier's first (823E1AA8), "
                    "a level needs exp + exp_step x 10 x (level within the tier) more experience (823DFC28), head and pairs are the row's other bytes the bag carries (823E0070). "
                    "attack_percent, accuracy_percent, pp_cost and exp repeat level 1's numbers to read at a glance. A level-1 art is level byte 0 in the game.",
           'columns': ['id', 'code', 'name', 'family', 'kind', 'starter', 'max_level', 'attack_percent', 'accuracy_percent', 'pp_cost', 'exp', 'tiers', 'source'],
           'rows': rows}, open(SHEET, 'w', encoding='utf-8', newline='\n'), indent=1, ensure_ascii=False)
for r in rows:
    print(r['code'], r['name'], 'starter' if r['starter'] else '', 'Lv1 %d%% / %d%%, %d PP, %d exp a level' % (r['attack_percent'], r['accuracy_percent'], r['pp_cost'], r['exp']))
