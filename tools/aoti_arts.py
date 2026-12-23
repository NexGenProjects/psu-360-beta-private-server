"""The Ambition of the Illuminus add-on's six new skill photon arts in the beta (added 2026-12-22: 'Please setup the new AOTI photon arts').
Dev tool, never shipped. Everything comes from the AOTI 360 package (tools/stfs.py extract, ~/psu-work/full360/research/aoti/files and
~/psu-work/aoti360); nothing from the PC patch. Added 2026-12-22 ('Work on additional things to import'): AOTI's four whip and slicer arts
(WHIP_ARTS: the disks, tech-list rows 140-151 in a table grown to 160 rows, effects wh00/wh04/sl00/sl01, part names; their skill files, moves
and MotTbl rows are weapons/py/whips.py's and whip_moves.py's).

usage: python -I tools/aoti_arts.py stage     writes ~/psu-work/items/arts.json (the disks, their art rows, for tools/pc_items.py)
       python -I tools/aoti_arts.py write     writes this tool's own archives: xf_ItemTechAll.afs (the six effects), xf_PlyMotActDat.afs (the
                                              moves) and the weapons' MotTbl rows in ga_tbl.nbl and ga_PlyCommon.nbl (first copies kept)
       python -I tools/aoti_arts.py patch     prints the sheets/game_patch.json rows (arts-*) for the larger effect part-name table
       python -I tools/aoti_arts.py check     reads every file back

What a beta client needs for a skill art (found 2026-12-22, psu_demo.pe):
 - itemSkillParam_<family>.ynr (ga_ItemParam): root {u32 tiers, ptr pair table, ptr kind[7]}; 823E01B0 / 823DFF68 read the kind's 3 tier rows
   (0x24 bytes) from its pointer; a kind with pointer 0 is no art. The AOTI file keeps the rows in one list with a 7-byte kind map instead.
 - itemSkillEffect_<family>.ynr: root {u32 value[7], ptr events[7], u8 count[7]}; 821CED00 gives the file, 821D3038 a kind's events (0x1E
   bytes each: byte 0 = part << 5 | flags, then three level tiers of four (frame, attach) pairs at +6), 821E2F60 the kind's value (+0x60 of
   the attack). The AOTI file packs each event (the PC/AOTI layout: a head byte with the part, the flags, an optional block, then each
   tier's pairs ending with bit 0x80); decode() undoes it. Parts 0-3 are the effect's own (.dat files in the effect archive, in order), 4-7
   the four common ones (82016E2C); the beta has room for four own parts an art (821D9550, 821D88B8), so an event on a fifth or sixth part
   (Ikk Hikk, Absolute Dance) is left out. Added 2026-12-22: an art in OWN_PARTS_OF (Chikki Kyoren-jin) has six, read by the game patch rows
   arts-parts6-* (heads 4-5 its own parts, 6-7 common parts 2-3); those rows also keep the event state of arts with 5-16 events outside the
   effect player (it has room for 4; a 6th event's state lands on its first spawned-effect slot). See parts6_code.
 - itemTechList.ynr: root {ptr technics, ptr skills}; skills row (family + 2) x 10 + kind = {u16 entry of xf_ItemTechAll.afs, u16 first part
   name} (821DA438, 821D9550); 821D88B8 names part p "<names[first + p]>.dat" from the 230-name table at 827477D0 (index <= 0xE5): the new
   names go into a longer copy of that table (game patch rows arts-*).
 - the moves: MotTbl_<weapon>_M/W.ynr (ga_tbl.nbl and ga_PlyCommon.nbl) slot 23 + 3 x kind (start, loop, end): a 0x40 row {hash, floats,
   flags, name, ptr to 0x3C bytes of attack timing}, and the .ynm files in xf_PlyMotActDat.afs's weapon archives.
"""
import json, os, struct, sys, shutil, time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, HERE)
import nbl
import pc_items as P

HOME = os.path.expanduser('~').replace('\\', '/')
AOTI = HOME + '/psu-work/full360/research/aoti/files'      # the AOTI 360 package's files (tools/stfs.py extract)
AOTI_IP = HOME + '/psu-work/aoti360'                          # its ga_ItemParam.nbl, ga_Text_AE.nbl, xf_ItemShopData.afs
STAGE = HOME + '/psu-work/items/arts.json'
PARTS_LOCK = HOME + '/psu-work/items/parts.lock'               # held by whoever writes ga_tbl.nbl (shared with the clothes / CAST parts work)
sys.path.insert(0, HOME + '/psu-work/items/clothes')
DATA = P.DATA
TECH, MOVES, TBL, COMMON = 'xf_ItemTechAll.afs', 'xf_PlyMotActDat.afs', 'ga_tbl.nbl', 'ga_PlyCommon.nbl'
SHEETS = os.path.join(ROOT, 'sheets')

# code, family, kind, effect archive, weapon (MotTbl / move archive), the moves (start, loop[, end])
ARTS = [('04020100', 2, 1, 'eff_skill__kn01.nbl', '02_DK_KNUCKLE', ['kn_sui_b', 'kn_sui_c', 'kn_sui_d']),
        ('04040100', 4, 1, 'eff_skill__ds01.nbl', '04_DK_DOUBLESABER', ['ds_nun_b', 'ds_nun_c', 'ds_nun_d']),
        ('04060200', 6, 2, 'eff_skill_2sa02.nbl', '06_DK_2SABER', ['2sa_tuki_b', '2sa_tuki_c', '2sa_tuki_d']),
        ('04070100', 7, 1, 'eff_skill_2da01.nbl', '07_DK_2DAGGER', ['2da_air_b', '2da_air_c', '2da_air_d']),
        ('04080200', 8, 2, 'eff_skill_2cl02.nbl', '08_DK_2CLAW', ['2cl_hop_b', '2cl_hop_c', '2cl_hop_d']),
        ('040b0400', 11, 4, 'eff_skill__cl04.nbl', '11_MK_CLAW', ['cl_nob_b', 'cl_nob_c']),
        # the whip and slicer arts (added 2026-12-22, 'Work on additional things to import'): their skill files (itemSkillParam/Effect_12Whip,
        # _13Slicer), moves and MotTbl rows come from weapons/py/whips.py and whip_moves.py (WHIP_ARTS: this tool only checks those); here the
        # disks, the tech-list rows, the effects and the part names. moves: the MotTbl row names' ends (pm12M_pl_nm_wh_randa_b, ...)
        ('040c0000', 12, 0, 'eff_skill__wh00.nbl', '12_MK_WHIP', ['wh_randa_b', 'wh_randa_c']),
        ('040c0400', 12, 4, 'eff_skill__wh04.nbl', '12_MK_WHIP', ['wh_rbn_b', 'wh_rbn_c']),
        ('040d0000', 13, 0, 'eff_skill__sl00.nbl', '13_MK_SLICER', ['sl_qik_b', 'sl_qik_c']),
        ('040d0100', 13, 1, 'eff_skill__sl01.nbl', '13_MK_SLICER', ['sl_str_b', 'sl_str_c'])]
WHIP_ARTS = {'040c0000', '040c0400', '040d0000', '040d0100'}
FAMILY = {1: '01Sword', 2: '02Knuckle', 3: '03Spear', 4: '04DSaber', 5: '05Axe', 6: '06TSaber', 7: '07TDagger', 8: '08TClaw', 9: '09Saver',
          10: '10Dagger', 11: '11Claw'}
FAMILIES = {**FAMILY, 12: '12Whip', 13: '13Slicer'}      # 12 and 13: files the beta lacked (whips.json adds them)
TECH_ROWS = 160      # itemTechList's skill rows: the beta's 140 (families up to 11) grown to 160 for families 12 and 13 (added 2026-12-22)
NAMES_AT, NAMES_N = 0x827477D0, 0xE6       # the beta's part-name table and its size (821D8904 subfic 0xE5)
CAVE = 0x8270D200                          # CAVES.md: 8270D200-8270D9FF arts-
CAVE_END = 0x8270DA00
CAVE2, CAVE2_END = 0x8270F100, 0x8270F400  # CAVES.md: 8270F100-8270F3FF arts-: the part-name strings that don't fit the first cave (added 2026-12-22)
TECH_COUNT = 0x100                       # xf_ItemTechAll.afs entries the game may read (was 0x99), game patch arts-tech-count*
PE = HOME + '/psu-work/xex/psu_demo.pe'
OWN_PARTS = 4
# added 2026-12-22: arts with more own effect parts than the beta's four (game patch rows arts-parts6-*, cave 82709C00): the effect's part count
OWN_PARTS_OF = {'eff_skill__sl01.nbl': 6}      # Chikki Kyoren-jin: its events on a 5th and 6th part (eff_skill2_sl_str_c_sinku, _c_tame)
PARTS6, PARTS6_END = 0x82709C00, 0x8270A000     # CAVES.md: 82709C00-82709FFF arts-parts6-
NODE_SIDE, EV_SIDE = 0x82975400, 0x82975800     # CAVES.md: .data 82975400-829759FF arts-parts6- (changing values, zero at start)
EVENTS_MAX = 16                                 # an art's events the patched effect player keeps state for (the beta's own room: 4)
ROW, EVENT, MOT_ROW, MOT_DATA = 0x24, 0x1E, 0x40, 0x3C
u32 = lambda d, a: struct.unpack('>I', d[a:a + 4])[0]
u16 = lambda d, a: struct.unpack('>H', d[a:a + 2])[0]


# ---- archives (AOTI side read only)

def afs(path_or_bytes):
    d = open(path_or_bytes, 'rb').read() if isinstance(path_or_bytes, str) else path_or_bytes
    ents, names = P.read_afs(d)
    return d, P.afs_names(names, len(ents)), ents, names


def afs_entry(path, name):
    d, nm, ents, _ = afs(path)
    o, s = ents[nm.index(name)]
    return d[o:o + s]


def nbl_files(d):
    """{name: (bytes, pointer offsets)} of an NMLB (file-relative pointers)."""
    a = nbl.part(d)
    out = {}
    for f in a['files']:
        b = bytearray(a['body'][f['pos']:f['pos'] + f['size']])
        ps = []
        for p in a['ptrs']:
            if f['pos'] <= p and p + 4 <= f['pos'] + f['size']:
                at = p - f['pos']
                b[at:at + 4] = struct.pack('>I', (u32(b, at) - f['pos']) & 0xFFFFFFFF)
                ps.append(at)
        out[f['name']] = (bytes(b), ps)
    return out


def param_files(path):
    return {f.name: f for f in P.read_nbl(path)}


# ---- the AOTI tables

def aoti_skill(d, kind):
    """(tier rows, pair table values) of an AOTI/PC itemSkillParam kind (rows in one list, a 7-byte kind map)."""
    r = u32(d, 8)
    tiers, table = u32(d, r), u32(d, r + 4)
    pos = table - 0x1C
    rows = u32(d, r + 8) - pos
    m = d[r + 12:r + 19][kind]
    if m == 0xFF:
        return None, None
    pairs = [d[0x1C + i * 4:0x20 + i * 4] for i in range((rows - 0x1C) // 4)]
    return [d[rows + (m + t) * ROW:rows + (m + t + 1) * ROW] for t in range(tiers)], pairs


def aoti_effect(d, kind):
    """(value, [packed events]) of an AOTI/PC itemSkillEffect kind: root {ptr events, ptr entries, u8 map[7]}, entries 0x18 {value, u16 offsets[8], u8 count}."""
    r = u32(d, 8)
    a, b = u32(d, r), u32(d, r + 4)
    m = d[r + 8:r + 15]
    base = a - 0x1C
    tb = b - base
    n = max(x for x in m if x != 0xFF) + 1
    ents = [(u32(d, tb + e * 0x18), struct.unpack('>8H', d[tb + e * 0x18 + 4:tb + e * 0x18 + 20]), d[tb + e * 0x18 + 20]) for e in range(n)]
    starts = sorted({0x1C + o for _, offs, _ in ents for o in offs if o != 0xFFFF})
    if m[kind] == 0xFF:
        return None, []
    value, offs, c = ents[m[kind]]
    evs = []
    for i in range(c):
        s = 0x1C + offs[i]
        later = [x for x in starts if x > s]
        evs.append(d[s:later[0] if later else tb])
    return value, evs


def decode(ev):
    """An AOTI/PC skill-effect event: head byte (bits 0-2 the effect's own part, bit 3 a common part, bit 6 a 5-byte block, bit 5 a 2-byte one),
    the flags byte, the block, then three tiers of pairs {attach | 0x80 on the tier's last, frame[, end frame when flags & 0x10]} (0x80 alone:
    an empty tier). Returns (head, flags, block, tiers)."""
    i = 0
    h, flags = ev[0], ev[1]
    i = 2
    block = None
    if h & 0x40:
        n = 2 if h & 0x20 else 5
        block = ev[i:i + n]
        i += n
    tiers = []
    for t in range(3):
        pairs = []
        while True:
            c = ev[i]
            i += 1
            if c == 0x80:
                break
            frame = ev[i]
            i += 1
            end = None
            if flags & 0x10:
                end = ev[i]
                i += 1
            pairs.append((c & 0x7F, frame, end))
            if c & 0x80:
                break
        tiers.append(pairs)
    if any(ev[i:]):
        raise ValueError('event not read to its end: ' + ev.hex())
    return h, flags, block, tiers


def attach(c):
    """AOTI attach code -> the beta's (checked on the old arts both have, tools/aoti_arts.py notes): below 0x20 a bone (the AOTI skeleton has one
    more from 0x14 on), 0x21-0x24 node 0x40-0x43, 0x41-0x44 0x44-0x47, 0x61-0x64 the pair 0x48-0x4B."""
    if c < 0x20:
        return c - 1 if c >= 0x14 else c
    return 0x40 + ((c >> 5) - 1) * 4 + (c & 0x1F) - 1


def beta_event(ev, own=OWN_PARTS):
    """One beta 0x1E-byte event from an AOTI one, or None for an event on an own part past the beta's four (own: the art's own part count,
    added 2026-12-22: 6 for an art in OWN_PARTS_OF, whose parts 4-5 the game patch rows arts-parts6-* read; the head's 3-bit part then
    names own parts 0-5 and common parts 2-3 as 6-7)."""
    h, flags, block, tiers = decode(ev)
    if h & 8:
        part = 4 + (h & 3)
    else:
        part = h & 7
        if part >= own:
            return None
    out = bytearray(EVENT)
    out[0] = part << 5 | flags & 0x1F
    if block is not None:
        out[1:6] = bytes.fromhex('000b0c0d0f')      # what every beta event with a block holds there
    for t, pairs in enumerate(tiers):
        slots = []
        for c, frame, end in pairs:
            slots.append((frame, attach(c)))
            if end:      # a timed attach's stop frame is a pair of its own in the beta (none when it is 0)
                slots.append((end, 0))
        for k, (frame, a) in enumerate(slots[:4]):
            out[6 + t * 8 + k * 2] = frame
            out[7 + t * 8 + k * 2] = a
    return bytes(out)


# ---- stage

def stage():
    beta_ip = param_files(os.path.join(DATA, 'Item Manager backup', P.PARAM) if os.path.exists(os.path.join(DATA, 'Item Manager backup', P.PARAM)) else os.path.join(DATA, P.PARAM))
    now_ip = param_files(os.path.join(DATA, P.PARAM))
    aoti_ip = param_files(os.path.join(AOTI_IP, P.PARAM))
    texts = {f.name: P.text_groups(bytes(f.d)) for f in P.read_nbl(os.path.join(DATA, P.TEXT))}
    aoti_texts = {f.name: P.text_groups(bytes(f.d)) for f in P.read_nbl(os.path.join(AOTI_IP, P.TEXT))}
    beta_common = P.Common(P.by_name(P.read_nbl(P.original(P.PARAM)), 'itemCommonInfo'))
    aoti_common = P.Common(P.by_name(P.read_nbl(os.path.join(AOTI_IP, P.PARAM)), 'itemCommonInfo'), 2)
    _, aoti_values = P.value_file(open(os.path.join(AOTI_IP, P.SHOP), 'rb').read())
    tech_d, tech_names, _, _ = afs(os.path.join(DATA, TECH))
    names = part_names()
    items, missing = [], 0
    for code, fam, kind, eff, weapon, moves in ARTS:
        sk = 'itemSkillParam_%s.ynr' % FAMILIES[fam]
        ef = 'itemSkillEffect_%s.ynr' % FAMILIES[fam]
        rows, pairs = aoti_skill(bytes(aoti_ip[sk].d), kind)
        beta_rows = []
        pair_values = []
        for r in rows:
            r = bytearray(r)
            r[11] = 4 if kind == 6 else 5      # the beta's rows: 5 (4 for kind 6); the AOTI's 0
            pair_values.append([pairs[r[0x18 + i]].hex() for i in range(3)])
            beta_rows.append(bytes(r))
        value, evs = aoti_effect(bytes(aoti_ip[ef].d), kind)
        bf = now_ip[ef]
        br = bf.root()
        mot = [bf.u32(br + k * 4) for k in range(7)]
        family_value = next(v for v in mot if v != 0xFFFFFFFF)      # the family's own value (every beta art of a family has the same)
        events, dropped = [], 0
        for e in evs:
            b = beta_event(e, OWN_PARTS_OF.get(eff, OWN_PARTS))
            if b is None:
                dropped += 1
            else:
                events.append(b)
        was = [x for x in (beta_event(e) for e in evs) if x is not None]      # added 2026-12-22: the four-part events the file may hold already
        if eff in tech_names:
            entry = tech_names.index(eff)
        else:
            entry = len(tech_names) + missing
            missing += 1
        first = names['first'][eff]
        place = P.text_place(code)
        g = texts.get(place[0], [])
        name = g[place[1]][place[2]] if place[1] < len(g) and place[2] < len(g[place[1]]) else ''
        ag = aoti_texts[place[0]]
        aoti_name = ag[place[1]][place[2]]
        price = P.value_get(aoti_values, code)[0]
        # itemCommonInfo byte: the AOTI gives these arts 9, the top of its skill-disk scale (0, 2, 6, 9); the beta's skill disks use 0-2 and no
        # fit of the two holds across the families, so a new art takes the beta's top, 2
        a = aoti_common.get(code)
        top = max(x for f in range(1, 12) for x in beta_common.group_bytes('04%02x0000' % f) if x != 0xC0)
        common = top if a == max(x for f in range(1, 12) for x in aoti_common.group_bytes('04%02x0000' % f) if x != 0xFF) else 0
        tiers = []
        for r, pv in zip(beta_rows, pair_values):
            s16 = lambda a: struct.unpack('>h', r[a:a + 2])[0]
            tiers.append({'head': r[:12].hex(), 'exp': u32(r, 0xC), 'exp_step': u16(r, 0x10), 'attack': s16(0x12), 'attack_growth': r[0x16],
                          'accuracy': s16(0x14), 'accuracy_growth': r[0x17], 'pairs': ''.join(pv)})
        art = {'id': 'art-%02x%02x' % (fam, kind), 'code': code, 'disk': code, 'category': 'skill', 'name': name or aoti_name, 'family': fam, 'kind': kind,
               'starter': False, 'max_level': len(tiers) * 10, 'attack_percent': tiers[0]['attack'], 'accuracy_percent': tiers[0]['accuracy'],
               'pp_cost': int(tiers[0]['head'][8:10], 16), 'exp': tiers[0]['exp'], 'tiers': tiers, 'wiki': "none: the AOTI add-on's own numbers (its itemSkillParam rows)",
               'source': 'AOTI 360 %s kind %d, %d tiers of 10 levels; ItemAbilityText group %d line %d' % (sk, kind, len(tiers), place[1], place[2])}
        tech = {'file': 'itemTechList.ynr', 'layout': 'techlist', 'group': (fam + 2) * 10 + kind, 'index': 0,
                'row': struct.pack('>HH', entry, first).hex(), 'afs': {'file': TECH, 'index': entry, 'name': eff},
                'note': 'skill effect row (family + 2) x 10 + kind: xf_ItemTechAll.afs entry %d (%s), part names from %d (game patch arts-*)' % (entry, eff, first)}
        if tech['group'] >= 140:      # added 2026-12-22: past the beta's 140 rows; the table grows to TECH_ROWS (game patch arts-tech-families)
            tech['table_rows'] = TECH_ROWS
        items.append({
            'code': code, 'name': name or aoti_name, 'explain': '', 'price': price, 'category': 'Disks', 'type': 'Skills', 'common': common,
            'common_over_empty': True,
            'text': {'file': place[0], 'group': place[1], 'line': place[2]},
            'source': 'AOTI 360 add-on: item00ValueData price, %s kind %d rows, %s kind %d events, %s, %s moves' % (sk, kind, ef, kind, eff, weapon),
            'param': [
                {'file': sk, 'layout': 'skillkind', 'group': kind, 'index': 0, 'row': b''.join(beta_rows).hex(), 'pairs': pair_values,
                 'note': '3 tier rows for the kind (pointer 0 in the beta); byte 0x0B set to the beta\'s 5; bytes 0x18-0x1A name pairs by value (pairs), '
                         'found in or added to the file\'s pair table'},
                {'file': ef, 'layout': 'skilleffect', 'group': kind, 'index': 0, 'row': b''.join(events).hex(), 'value': '%08x' % family_value,
                 'count': len(events), 'aoti_value': '%08x' % value, 'dropped': dropped,
                 **({'was': b''.join(was).hex(), 'was_count': len(was)} if len(was) != len(events) else {}),
                 'note': 'events converted from the AOTI packing (tools/aoti_arts.py decode); value = the family\'s own (the AOTI one is %08x); '
                         '%d event(s) on a fifth/sixth own part left out' % (value, dropped)},
                tech],
            'photon_arts_row': art,
            'moves': {'weapon': weapon, 'slots': [23 + 3 * kind + j for j in range(len(moves))], 'files': moves},
        })
        if code in WHIP_ARTS:      # added 2026-12-22: type 04 has 11 groups in the beta's itemCommonInfo (AOTI 360's has 12 and 13)
            items[-1]['common_new_group'] = True
            items[-1]['moves']['by'] = 'weapons/py/whip_moves.py'
            items[-1]['param'][0]['note'] += '; the kind is in whips.json\'s new file already (the same rows), so this row only ties the disk to it'
            items[-1]['param'][1]['note'] += '; the kind is in whips.json\'s new file already (the same events)'
    left = [{'code': c, 'name': n, 'why': why} for c, n, why in BULLETS_LEFT]
    out = {'type': 'arts',
           'notes': 'AOTI 360 skill arts the beta lacks (tools/aoti_arts.py). Custom layouts for tools/pc_items.py: skillkind (3 tier rows + pointer at '
                    'root + 8 + kind x 4, pairs by value), skilleffect (events before the root; root + kind x 4 = value, root + 0x1C + kind x 4 = pointer, '
                    'root + 0x38 + kind = count), techlist (4 bytes at the skills table + group x 4, only while 0xFFFFFFFF and only when '
                    'xf_ItemTechAll.afs entry afs.index is afs.name; table_rows: a row past the skills table grows it to that many rows first, added 2026-12-22). The effects, moves and MotTbl rows are written by tools/aoti_arts.py write; '
                    'the part names by the game patch rows arts-* (tools/aoti_arts.py patch). moves: informational.',
           'items': items, 'extra_rows': [], 'left_out': left}
    with open(STAGE, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(out, f, indent=1, ensure_ascii=False)
    for it in items:
        e = it['param'][1]
        print(it['code'], it['name'], it['price'], 'common', it['common'], 'events', e['count'], 'dropped', e['dropped'], 'techlist', it['param'][2]['row'])
    print('written', STAGE)


BULLETS_LEFT = []      # filled in below (the Mayalee bullets)


# ---- part names (the exe's table and the new names)

def pe():
    return open(PE, 'rb').read()


def part_names():
    """The beta's 230 names and the new ones: the first four .dat files of each new effect, in archive order (as the AOTI's own names)."""
    d = pe()
    def s(a):
        o = a - 0x82000000
        return d[o:d.index(b'\0', o)].decode('ascii')
    ptrs = [u32(d, NAMES_AT - 0x82000000 + i * 4) for i in range(NAMES_N)]
    old = [s(p) for p in ptrs]
    new, first = [], {}
    for code, fam, kind, eff, weapon, moves in ARTS:
        dats = [n[:-4] for n in nbl_files(afs_entry(os.path.join(AOTI, TECH), eff)) if n.endswith('.dat')]
        first[eff] = NAMES_N + len(new)
        new += dats[:OWN_PARTS_OF.get(eff, OWN_PARTS)]      # added 2026-12-22: six for an art in OWN_PARTS_OF
    return {'ptrs': ptrs, 'old': old, 'new': new, 'first': first}


def patch_rows():
    names = part_names()
    n = NAMES_N + len(names['new'])
    table = CAVE
    strings = table + n * 4
    blob = bytearray(n * 4)
    for i, p in enumerate(names['ptrs']):
        blob[i * 4:i * 4 + 4] = struct.pack('>I', p)
    text, more = bytearray(), bytearray()      # more: the strings past the first cave, in the second (added 2026-12-22)
    for i, s in enumerate(names['new']):
        b = s.encode('ascii') + b'\0'
        b += bytes(-len(b) % 4)
        if not more and strings + len(text) + len(b) <= CAVE_END:
            blob[(NAMES_N + i) * 4:(NAMES_N + i + 1) * 4] = struct.pack('>I', strings + len(text))
            text += b
        else:
            blob[(NAMES_N + i) * 4:(NAMES_N + i + 1) * 4] = struct.pack('>I', CAVE2 + len(more))
            more += b
    blob += text
    if CAVE + len(blob) > CAVE_END or CAVE2 + len(more) > CAVE2_END:
        raise SystemExit('the names need %d + %d bytes, more than the caves' % (len(blob), len(more)))
    d = pe()
    for at, b in ((CAVE, blob), (CAVE2, more)):
        o = at - 0x82000000
        if any(d[o:o + len(b)]):
            raise SystemExit('the cave at %08X is not zero in psu_demo.pe' % at)
    def ins(a):
        return u32(d, a - 0x82000000)
    lis = 0x3D600000 | ((table + 0x8000) >> 16 & 0xFFFF)      # lis r11, hi
    addi = 0x396B0000 | (table & 0xFFFF)                      # addi r11, r11, lo
    limit = (ins(0x821D8904) & 0xFFFF0000) | (n - 1)
    src = ('821D88B8 (an effect part by number: refuses numbers past 0xE5, then "%s.dat" from the 230-name table at 827477D0); 821D9550 / '
           '821D95C8 give it the itemTechList row\'s first name + part; table names checked against psu_demo.pe')
    rows = [
        {'id': 'arts-part-names', 'type': 'bytes', 'address': '0x%08X' % CAVE, 'value': blob.hex().upper(), 'max_len': len(blob),
         'original': '00' * len(blob),
         'purpose': 'Skill effect part names, a longer copy of the table at 827477D0 (cave %08X-%08X, CAVES.md): the beta\'s %d names (the same pointers), '
                    'then %d names of the AOTI add-on\'s new skill art effects (their .dat files, xf_ItemTechAll.afs entries from tools/aoti_arts.py); '
                    'itemTechList rows of those arts name them from %d on' % (CAVE, CAVE_END - 1, NAMES_N, len(names['new']), NAMES_N),
         'source': 'request 2026-12-22 \'Please setup the new AOTI photon arts\'; ' + src},
    ]
    if more:
        rows.append({'id': 'arts-part-names-more', 'type': 'bytes', 'address': '0x%08X' % CAVE2, 'value': more.hex().upper(), 'max_len': len(more),
                     'original': '00' * len(more),
                     'purpose': 'The rest of the skill effect part names (added 2026-12-22: the whip and slicer arts\' names did not fit cave %08X-%08X): '
                                'strings only, named by the table arts-part-names (cave %08X-%08X, CAVES.md)' % (CAVE, CAVE_END - 1, CAVE2, CAVE2_END - 1),
                     'source': 'request 2026-12-22 \'Work on additional things to import\'; ' + src})
    rows += [
        {'id': 'arts-part-names-hi', 'type': 'be32', 'address': '0x821D8914', 'value': '0x%08X' % lis, 'max_len': 4, 'original': '%08X' % ins(0x821D8914),
         'purpose': 'lis r11 of the new part-name table (was lis r11,0x8274 for 827477D0)', 'source': src},
        {'id': 'arts-part-names-lo', 'type': 'be32', 'address': '0x821D891C', 'value': '0x%08X' % addi, 'max_len': 4, 'original': '%08X' % ins(0x821D891C),
         'purpose': 'addi r11,r11 of the new part-name table (was 0x77D0)', 'source': src},
        {'id': 'arts-part-names-count', 'type': 'be32', 'address': '0x821D8904', 'value': '0x%08X' % limit, 'max_len': 4, 'original': '%08X' % ins(0x821D8904),
         'purpose': 'subfic r11,r30,0x%X: part names up to %d (was 0xE5, the beta\'s 230 names)' % (n - 1, n - 1), 'source': src},
    ]
    # the archive's entry count (added 2026-12-22): this tool adds the effects at the end of xf_ItemTechAll.afs, past the 0x99 (153) entries the game
    # registers for it, as tools/item_explain.py does for the explanations (items-explain-count-*); 0x100 leaves room
    tsrc = ('psu_demo.pe: the archive table at 827185F8 (12 bytes a row: id, entry count, name), row id 0x2D xf_ItemTechAll.afs (82016F88) at 82718628; '
            '821D9C08 loads an effect by entry: refuses entries past 0x98 (821D9C2C), then 825EC7B0(name, entry, count 0x99) (821D9CD0), and gives it id 0x2D')
    old_count = u32(d, 0x8271862C - 0x82000000)
    rows += [
        {'id': 'arts-tech-count', 'type': 'be32', 'address': '0x8271862C', 'value': '0x%08X' % TECH_COUNT, 'max_len': 4, 'original': '%08X' % old_count,
         'purpose': 'The entry count the game registers for xf_ItemTechAll.afs (id 0x2D): 0x%X (was 0x%X = %d). tools/aoti_arts.py adds the AOTI add-on\'s new skill '
                    'art effects at the end of the archive (entries 153 on); room up to 0x%X' % (TECH_COUNT, old_count, old_count, TECH_COUNT), 'source': tsrc},
        {'id': 'arts-tech-count-check', 'type': 'be32', 'address': '0x821D9C2C', 'value': '0x%08X' % ((ins(0x821D9C2C) & 0xFFFF0000) | TECH_COUNT), 'max_len': 4,
         'original': '%08X' % ins(0x821D9C2C), 'purpose': 'cmpwi cr6,r31,0x%X (was 0x99): the effect loader takes xf_ItemTechAll.afs entries up to 0x%X' % (TECH_COUNT, TECH_COUNT - 1),
         'source': tsrc},
        {'id': 'arts-tech-count-reader', 'type': 'be32', 'address': '0x821D9CD0', 'value': '0x%08X' % ((ins(0x821D9CD0) & 0xFFFF0000) | TECH_COUNT), 'max_len': 4,
         'original': '%08X' % ins(0x821D9CD0), 'purpose': 'li r6,0x%X (was li r6,0x99): the entry count the effect loader passes on with the archive name (the same 0x%X as arts-tech-count)' % (TECH_COUNT, TECH_COUNT),
         'source': tsrc},
    ]
    # the tech list's families (added 2026-12-22, 'Work on additional things to import'): 821DA438 (an art's effect by family + 2 and kind, before
    # the effect loader 821DA380) refuses a row group past 0xD (family 11); whips (12) and slicers (13) need 0xF. The table grows to TECH_ROWS
    # rows (pc_items techlist table_rows); 821D9550 (the part names, the same table) has no limit; its callers pass family + 2 or a row / 10
    fsrc = ('psu_demo.pe 821DA438: cmpwi cr6,r3,0xE; bge (return 0); cmpwi r4,0xA; then row r3 x 10 + r4 of itemTechList\'s skills table (root +4), '
            'called by 821D3598 / 821D3608 (family + 2), 821DD354, 821DE2F0, 821DFA48')
    rows.append({'id': 'arts-tech-families', 'type': 'be32', 'address': '0x821DA438', 'value': '0x%08X' % ((ins(0x821DA438) & 0xFFFF0000) | TECH_ROWS // 10),
                 'max_len': 4, 'original': '%08X' % ins(0x821DA438),
                 'purpose': 'cmpwi cr6,r3,0x%X (was 0xE): an art\'s effect row for families up to %d, the whips\' (12) and slicers\' (13) too; '
                            'itemTechList\'s skills table has %d rows (tools/aoti_arts.py, pc_items techlist table_rows)' % (TECH_ROWS // 10, TECH_ROWS // 10 - 3, TECH_ROWS),
                 'source': 'request 2026-12-22 \'Work on additional things to import\'; ' + fsrc})
    rows += parts6_rows()      # added 2026-12-22
    return rows, names


# ---- six own parts and the events past four (added 2026-12-22: Chikki Kyoren-jin's full effect; game patch rows arts-parts6-*)
# Found in psu_demo.pe: an art event's head byte holds a 3-bit part (821D3910: < 4 an own part by 821D9550, else common part - 4 from 82016E2C);
# 821D9550 refuses parts past 3; an effect's cache node is 0x28 bytes (pool of 128 at manager +0xC, 821D8E20) with the own parts' models at
# +0x18..+0x27 (821D88B8 slot (part + 6) x 4, released by 821D8A80's loop of 4); an effect player (6 of 0xB0 bytes, 821D31D0) keeps one u32
# state an event at +0x1C..+0x2B (821D3168 sets 4), +0x30 on are its 8 spawned-effect slots, so a 6th event's state lands on slot 0.
# The rows below: parts 4-5 of the arts in OWN_PARTS_OF (the 160-byte table, techlist row (family + 2) x 10 + kind = 6) and their models in
# NODE_SIDE (u32 x 2 a node: (node address / 0x28) & 127 is one number for each of the 128 consecutive nodes); arts with 5-16 events keep their
# event state in EV_SIDE (16 x u32 a player). Arts with four parts or fewer and four events or fewer run the original instructions.

def _ha(a):
    return (a + 0x8000) >> 16 & 0xFFFF


def _lo(a):
    return a & 0xFFFF


class _Asm:
    """A few PowerPC instructions (big-endian words), enough for the parts6 caves."""
    def __init__(self, at):
        self.at, self.w, self.labels, self.fix = at, [], {}, []

    def pc(self):
        return self.at + 4 * len(self.w)

    def d(self, op, rt, ra, imm):
        self.w.append(op << 26 | rt << 21 | ra << 16 | imm & 0xFFFF)

    def x(self, rt, ra, rb, xo, rc=0):
        self.w.append(31 << 26 | rt << 21 | ra << 16 | rb << 11 | xo << 1 | rc)

    def label(self, n):
        self.labels[n] = self.pc()

    def b(self, target, link=0):
        self.fix.append((len(self.w), 'b', target, link))
        self.w.append(0)

    def bc(self, bo, bi, target):
        self.fix.append((len(self.w), 'bc', target, bo << 21 | bi << 16))
        self.w.append(0)

    def done(self):
        for i, kind, t, extra in self.fix:
            t = self.labels.get(t, t)
            off = t - (self.at + 4 * i)
            if kind == 'b':
                assert -0x2000000 <= off < 0x2000000
                self.w[i] = 18 << 26 | off & 0x3FFFFFC | extra
            else:
                assert -0x8000 <= off < 0x8000
                self.w[i] = 16 << 26 | extra | off & 0xFFFC
        return b''.join(struct.pack('>I', v) for v in self.w)

    # mnemonics
    def addi(self, rt, ra, i): self.d(14, rt, ra, i)
    def li(self, rt, i): self.d(14, rt, 0, i)
    def lis(self, rt, i): self.d(15, rt, 0, i)
    def lwz(self, rt, o, ra): self.d(32, rt, ra, o)
    def stw(self, rt, o, ra): self.d(36, rt, ra, o)
    def stwu(self, rt, o, ra): self.d(37, rt, ra, o)
    def lbz(self, rt, o, ra): self.d(34, rt, ra, o)
    def sth(self, rt, o, ra): self.d(44, rt, ra, o)
    def mulli(self, rt, ra, i): self.d(7, rt, ra, i)
    def addic_(self, rt, ra, i): self.d(13, rt, ra, i)
    def cmplwi6(self, ra, i): self.d(10, 6 << 2, ra, i)
    def cmplwi0(self, ra, i): self.d(10, 0, ra, i)
    def cmpwi6(self, ra, i): self.d(11, 6 << 2, ra, i)
    def add(self, rt, ra, rb): self.x(rt, ra, rb, 266)
    def subf(self, rt, ra, rb): self.x(rt, ra, rb, 40)
    def divwu(self, rt, ra, rb): self.x(rt, ra, rb, 459)
    def lbzx(self, rt, ra, rb): self.x(rt, ra, rb, 87)
    def extsb(self, ra, rs): self.x(rs, ra, 0, 954)
    def mr(self, ra, rs): self.x(rs, ra, rs, 444)
    def mflr(self, rt): self.w.append(0x7C0802A6 | rt << 21)
    def rlwinm(self, ra, rs, sh, mb, me): self.w.append(21 << 26 | rs << 21 | ra << 16 | sh << 11 | mb << 6 | me << 1)
    def slwi(self, ra, rs, n): self.rlwinm(ra, rs, n, 0, 31 - n)
    def srwi(self, ra, rs, n): self.rlwinm(ra, rs, 32 - n, n, 31)
    def clrlwi(self, ra, rs, n): self.rlwinm(ra, rs, 0, n, 31)
    # branches on cr6 (bi 24 lt, 25 gt, 26 eq) / cr0 (bi 2 eq)
    def blt6(self, t): self.bc(12, 24, t)
    def bge6(self, t): self.bc(4, 24, t)
    def bgt6(self, t): self.bc(12, 25, t)
    def ble6(self, t): self.bc(4, 25, t)
    def bne6(self, t): self.bc(4, 26, t)
    def beq0(self, t): self.bc(12, 2, t)
    def bne0(self, t): self.bc(4, 2, t)


def parts6_code():
    """(table + code bytes at PARTS6, {name: address}, the call sites {site: (new word, purpose)})."""
    table = bytearray(TECH_ROWS)
    for code, fam, kind, eff, weapon, moves in ARTS:
        if OWN_PARTS_OF.get(eff, OWN_PARTS) > OWN_PARTS:
            table[(fam + 2) * 10 + kind] = OWN_PARTS_OF[eff]
    a = _Asm(PARTS6 + len(table))
    at = {}
    # 1. the event's part (from 821D3914, was li r10,4; r11 = the head byte, r29 = the player: +0xC family, +0xD kind): r5 = part, r10 = own parts
    at['split'] = a.pc()
    a.srwi(5, 11, 5)                 # the replaced 821D3918
    a.li(10, 4)                      # the replaced 821D3914
    a.lbz(11, 0xC, 29); a.extsb(11, 11)
    a.lbz(9, 0xD, 29); a.extsb(9, 9)
    a.addi(11, 11, 2); a.mulli(11, 11, 10); a.add(11, 11, 9)
    a.cmplwi6(11, TECH_ROWS); a.bge6('split_back')
    a.lis(9, _ha(PARTS6)); a.addi(9, 9, _lo(PARTS6))
    a.lbzx(9, 9, 11)
    a.cmplwi6(9, 6); a.bne6('split_back')
    a.li(10, 6)
    a.label('split_back')
    a.b(0x821D391C)
    # 2. 821D9550 with parts up to 5 (called from 821D3940): the same frame, then its own code from 821D9568
    at['get'] = a.pc()
    a.mflr(12); a.stw(12, -8, 1); a.stwu(1, -0x60, 1)
    a.mr(7, 5)
    a.cmpwi6(7, 6); a.bge6('get_none')
    a.b(0x821D9568)
    a.label('get_none')
    a.b(0x821D95B4)      # li r3,0, its epilogue
    # 3. the part's slot (from 821D88F0, was addi r11,r29,6; r29 = part, r31 = node): parts 4-5 in NODE_SIDE, as an offset from r31
    at['slot'] = a.pc()
    a.cmplwi6(29, 4); a.bge6('slot_side')
    a.addi(11, 29, 6); a.slwi(29, 11, 2)
    a.b(0x821D88F8)
    a.label('slot_side')
    a.cmplwi6(29, 6); a.bge6('slot_none')      # no part past 5 (returns 0)
    a.li(11, 0x28); a.divwu(11, 31, 11); a.clrlwi(11, 11, 25); a.slwi(11, 11, 3)
    a.addi(29, 29, -4); a.slwi(29, 29, 2); a.add(29, 29, 11)
    a.lis(11, _ha(NODE_SIDE)); a.addi(11, 11, _lo(NODE_SIDE)); a.add(29, 29, 11)
    a.subf(29, 31, 29)
    a.b(0x821D88F8)
    a.label('slot_none')
    a.b(0x821D88DC)      # li r3,0, its epilogue
    # 4. their release (from 821D8ABC, was sth r29,0xc(r28); r28 = node, r29 = 0, r30/r31 saved by 821D8A80)
    at['release'] = a.pc()
    a.li(11, 0x28); a.divwu(11, 28, 11); a.clrlwi(11, 11, 25); a.slwi(11, 11, 3)
    a.lis(31, _ha(NODE_SIDE)); a.addi(31, 31, _lo(NODE_SIDE)); a.add(31, 31, 11)
    a.li(30, 2)
    a.label('rel_loop')
    a.lwz(3, 0, 31); a.cmplwi0(3, 0); a.beq0('rel_skip')
    a.b(0x821A5590, 1)
    a.stw(29, 0, 31)
    a.label('rel_skip')
    a.addic_(30, 30, -1); a.addi(31, 31, 4); a.bne0('rel_loop')
    a.sth(29, 0xC, 28)
    a.b(0x821D8AC0)

    # 5./6. the event state (from 821D3674 / 821D3B40): r = player + 0x1C, or EV_SIDE + player x 0x40 for 5-16 events
    def state(name, rd, player, s1, s2, back):
        at[name] = a.pc()
        a.addi(rd, player, 0x1C)
        a.lwz(s1, 0x10, player)
        a.cmpwi6(s1, 4); a.ble6(name + '_back')
        a.cmpwi6(s1, EVENTS_MAX); a.bgt6(name + '_back')
        a.lis(s1, 0x8290); a.lwz(s1, -0x789C, s1)      # the players (828F8764)
        a.subf(s1, s1, player)
        a.li(s2, 0xB0); a.divwu(s1, s1, s2)
        a.cmplwi6(s1, 6); a.bge6(name + '_back')
        a.slwi(s1, s1, 6)
        a.lis(rd, _ha(EV_SIDE)); a.addi(rd, rd, _lo(EV_SIDE)); a.add(rd, rd, s1)
        a.label(name + '_back')
        a.b(back)
    state('tier', 10, 31, 8, 4, 0x821D3678)
    state('update', 28, 29, 3, 4, 0x821D3B44)
    code = a.done()
    blob = bytes(table) + code
    if PARTS6 + len(blob) > PARTS6_END:
        raise SystemExit('the parts6 code needs %d bytes' % len(blob))

    def br(site, target, link=0):
        return 18 << 26 | (target - site) & 0x3FFFFFC | link
    sites = {0x821D3914: (br(0x821D3914, at['split']), 'b %08X (was li r10,4): an event\'s head part below the art\'s own-part count (4, or 6 for an art '
                                                         'in the table at %08X) is an own part' % (at['split'], PARTS6)),
             0x821D3940: (br(0x821D3940, at['get'], 1), 'bl %08X (was bl 821D9550): the event\'s own part model, parts up to 5 (821D9550 refuses past 3)' % at['get']),
             0x821D88F0: (br(0x821D88F0, at['slot']), 'b %08X (was addi r11,r29,6): own parts 4-5 keep their model in %08X (the cache node has room for 4)' % (at['slot'], NODE_SIDE)),
             0x821D8ABC: (br(0x821D8ABC, at['release']), 'b %08X (was sth r29,0xc(r28)): a cache node\'s parts 4-5 released with its four' % at['release']),
             0x821D3674: (br(0x821D3674, at['tier']), 'b %08X (was addi r10,r31,0x1c): at a tier\'s start an art with 5-%d events keeps their state in %08X '
                                                      '(the player has room for 4; a 6th lands on spawn slot 0)' % (at['tier'], EVENTS_MAX, EV_SIDE)),
             0x821D3B40: (br(0x821D3B40, at['update']), 'b %08X (was addi r28,r29,0x1c): the same state each frame' % at['update'])}
    return blob, at, sites


def parts6_rows():
    blob, at, sites = parts6_code()
    d = pe()
    o = PARTS6 - 0x82000000
    if any(d[o:o + len(blob)]):
        raise SystemExit('the cave at %08X is not zero in psu_demo.pe' % PARTS6)
    for a in (NODE_SIDE, EV_SIDE):
        if any(d[a - 0x82000000:a - 0x82000000 + 0x400 if a == NODE_SIDE else a - 0x82000000 + 6 * 0x40]):
            raise SystemExit('the data at %08X is not zero in psu_demo.pe' % a)
    src = ('psu_demo.pe: 821D38B8 (an art event: 821D3910 part = head >> 5, own if < 4 via 821D9550, else common 82016E2C), 821D9550 / 821D88B8 '
           '(a part\'s model in the cache node, slot +0x18 + part x 4, 0x28-byte nodes, pool 0x1400 at manager +0xC by 821D8E20), 821D8A80 (release, 4 slots), '
           '821D3168 / 821D35A8 / 821D3A60 (the effect player\'s event state at +0x1C, 4 x u32, spawn slots from +0x30); effect display code only')
    rows = [{'id': 'arts-parts6-code', 'type': 'bytes', 'address': '0x%08X' % PARTS6, 'value': blob.hex().upper(), 'max_len': len(blob),
             'original': '00' * len(blob),
             'purpose': 'Arts with six own effect parts and arts with 5-%d events (cave %08X-%08X, CAVES.md): the own-part count of each itemTechList '
                        'skill row ((family + 2) x 10 + kind; 6 for Chikki Kyoren-jin, else 0 = the beta\'s 4), then the code the arts-parts6-* calls '
                        'jump to; parts 4-5 models in .data %08X, event state in .data %08X (zero at start)' % (EVENTS_MAX, PARTS6, PARTS6_END - 1, NODE_SIDE, EV_SIDE),
             'source': 'request 2026-12-22 (Chikki Kyoren-jin\'s full effect); ' + src}]
    names = {0x821D3914: 'split', 0x821D3940: 'get', 0x821D88F0: 'slot', 0x821D8ABC: 'release', 0x821D3674: 'tier', 0x821D3B40: 'update'}
    for site, (word, purpose) in sites.items():
        rows.append({'id': 'arts-parts6-' + names[site], 'type': 'be32', 'address': '0x%08X' % site, 'value': '0x%08X' % word, 'max_len': 4,
                     'original': '%08X' % u32(d, site - 0x82000000), 'purpose': purpose, 'source': src})
    return rows


# ---- write (this tool's own archives)

def afs_append(d, add):
    """An AFS with entries added at the end ({name: bytes}, in order): the name table rows copied from `rows` ({name: 0x30 bytes})."""
    ents, names = P.read_afs(d)
    datas = [d[o:o + s] for o, s in ents]
    names = bytearray(names[:len(ents) * 0x30])
    for nm, (b, row) in add.items():
        datas.append(b)
        r = bytearray(row)
        r[0x2C:0x30] = struct.pack('<I', len(b))
        names += r
    n = len(datas)
    at = P.up(8 + n * 8 + 8, 0x800)
    at = max(at, ents[0][0])
    table = []
    for b in datas:
        table.append((at, len(b)))
        at = P.up(at + len(b), 0x800)
    out = bytearray(P.up(at + len(names), 0x800))
    out[:4] = d[:4]
    out[4:8] = struct.pack('<I', n)
    for i, (o, s) in enumerate(table):
        out[8 + i * 8:16 + i * 8] = struct.pack('<II', o, s)
        out[o:o + s] = datas[i]
    out[8 + n * 8:16 + n * 8] = struct.pack('<II', at, len(names))
    out[at:at + len(names)] = names
    return bytes(out)


def add_files(d, add):
    """An NMLB archive (the game's own: keyed, PRS) with files added ({name: (bytes, offsets, lead, sub)}), the others as they were."""
    import nblio
    p = nblio.read(d)
    have = nblio.files(p)
    body, ptrs = bytearray(), []
    ents = list(p['entries'])
    items = [(e, n, b, o) for e, (n, b, o) in zip(ents, have)]
    for nm, (b, offs, lead, sub) in add.items():
        e = {'lead': lead, 'name': nm.encode('ascii').ljust(0x20, b'\0'), 'nums': [0, 0, 0, 0], 'sub': bytearray(sub)}
        items.append((e, nm, b, offs))
    for e, nm, b, offs in items:
        pos = len(body)
        b = bytearray(b)
        for at in offs:
            nblio.pbe(b, at, nblio.Be(b, at) + pos)
        ps = len(ptrs) * 4
        ptrs += [pos + at for at in offs]
        body += b
        body += bytes(nblio.Up(len(body), 0x20) - len(body))
        e['nums'] = [pos, len(b), ps, len(offs) * 4]
        if e['sub'][:4] == b'NYIF':
            nblio.pbe(e['sub'], 16, len(b)); nblio.pbe(e['sub'], 20, len(b) + 0x20); nblio.pbe(e['sub'], 24, nblio.Up(len(offs) * 4 + 0x10, 0x10))
    p['entries'] = [x[0] for x in items]
    p['body'] = bytes(body)
    p['ptrs'] = ptrs
    head = bytearray(p['head'])
    head[6:8] = struct.pack('>H', sum(len(x[1]) + 1 for x in items))
    p['head'] = bytes(head)
    comp = nblio.prs_pack_many([p['body']])[0]
    w = nblio.write_keyed(p, comp, p['key'], [nblio.Be(d, 0x20 + 4 * i) for i in range(4)])
    return w + d[p['end']:]


def entries_of(d):
    import nblio
    p = nblio.read(d)
    return {nblio.name(e): (b, o, e['lead'], e['sub']) for e, (n, b, o) in zip(p['entries'], nblio.files(p))}


def change_files(d, newfiles):
    """A game pack with some files replaced ({name: (bytes, offsets)}), keyed and PRS as before, its pictures (TMLB) kept."""
    import nblio
    p = nblio.read(d)
    nblio.relayout(p, newfiles)
    comp = nblio.prs_pack_many([p['body']])[0]
    w = nblio.write_keyed(p, comp, p['key'], [nblio.Be(d, 0x20 + 4 * i) for i in range(4)])
    return w + d[p['end']:]


def mot_rows(b):
    """(root, rows, first row) of a MotTbl: root {ptr rows, u8 count}."""
    root = u32(b, 8)
    return root, b[root + 4], u32(b, root)


def mottbl_with(beta, aoti, slots):
    """The beta's MotTbl file with AOTI's rows at slots (only where the beta's row has no move), each with its 0x3C bytes of timing."""
    b, offs = beta
    f = P.File('MotTbl', b, offs)
    a, _ = aoti
    _, an, afirst = mot_rows(a)
    done = []
    for s in slots:
        root, n, first = mot_rows(bytes(f.d))
        o = first + s * MOT_ROW
        if f.d[o + 24] != 0:
            continue      # the beta has a move there
        ar = a[afirst + s * MOT_ROW:afirst + (s + 1) * MOT_ROW]
        ap = u32(ar, 0x38)
        data = a[ap:ap + MOT_DATA] if ap else b''
        if ap:
            f.insert(first, data)
            o += len(data)
            f.d[o:o + MOT_ROW] = ar
            f.set32(o + 0x38, first)
            f.add_ptr(o + 0x38)
        else:
            f.d[o:o + MOT_ROW] = ar
        done.append(s)
    return (bytes(f.d), f.ptrs), done


def move_entry(names, weapon, g):
    """The weapon's M or W archive in xf_PlyMotActDat.afs (names cut at 32 characters: the two of a weapon in M, W order)."""
    ks = [k for k, n in enumerate(names) if n.startswith(('xf_PlyMotActDat_' + weapon + '_')[:32])]
    return ks['MW'.index(g)]


def write():
    if P.game_running():
        raise SystemExit('close the game first')
    report = []
    # 1. the effects, at the end of xf_ItemTechAll.afs
    path = os.path.join(DATA, TECH)
    d, names, ents, _ = afs(path)
    ad, an, ae, anames = afs(os.path.join(AOTI, TECH))
    add = {}
    for code, fam, kind, eff, weapon, moves in ARTS:
        if eff not in names:
            i = an.index(eff)
            o, s = ae[i]
            add[eff] = (ad[o:o + s], anames[i * 0x30:(i + 1) * 0x30])
    if add:
        P.backup(TECH)
        new = afs_append(d, add)
        open(path, 'wb').write(new)
        report.append('%s: %d effects added (%s), %d -> %d entries' % (TECH, len(add), ', '.join(add), len(names), len(names) + len(add)))
    # 2. the moves, into the weapons' archives of xf_PlyMotActDat.afs
    path = os.path.join(DATA, MOVES)
    d, names, ents, _ = afs(path)
    ad, an, ae, _ = afs(os.path.join(AOTI, MOVES))
    replace = {}
    for code, fam, kind, eff, weapon, moves in ARTS:
        if code in WHIP_ARTS:
            continue      # weapons/py/whip_moves.py writes these (added 2026-12-22)
        for g in 'MW':
            i = move_entry(names, weapon, g)
            j = move_entry(an, weapon, g)
            o, s = ents[i]
            mine = replace.get(i, d[o:o + s])
            have = entries_of(mine)
            o2, s2 = ae[j]
            theirs = entries_of(ad[o2:o2 + s2])
            want = {}
            for m in moves:
                nm = 'pm%s%s_pl_nm_%s.ynm' % (weapon[:2], g, m)
                if nm not in theirs:
                    raise SystemExit(nm + ' is not in the AOTI archive ' + an[j])
                if nm not in have:
                    want[nm] = theirs[nm]
            if want:
                replace[i] = add_files(mine, want)
                report.append('%s: %s added' % (names[i], ', '.join(want)))
    if replace:
        P.backup(MOVES)
        open(path, 'wb').write(P.write_afs(d, replace))
    # 3. the MotTbl rows, in ga_tbl.nbl and ga_PlyCommon.nbl
    for pack in (TBL, COMMON):
        lock = pack == TBL
        if lock:
            while True:
                try:
                    os.mkdir(PARTS_LOCK)
                    open(os.path.join(PARTS_LOCK, 'who'), 'w').write('aoti photon arts (tools/aoti_arts.py)')
                    break
                except FileExistsError:
                    print('waiting for', PARTS_LOCK, flush=True)
                    time.sleep(20)
        try:
            path = os.path.join(DATA, pack)
            d = open(path, 'rb').read()
            mine = nbl_files(d)
            theirs = nbl_files(open(os.path.join(AOTI, pack), 'rb').read())
            newfiles = {}
            for code, fam, kind, eff, weapon, moves in ARTS:
                if code in WHIP_ARTS:
                    continue
                for g in 'MW':
                    tn = 'MotTbl_%s_%s.ynr' % (weapon, g)
                    slots = [23 + 3 * kind + j for j in range(len(moves))]
                    got, done = mottbl_with(newfiles.get(tn, mine[tn]), theirs[tn], slots)
                    if done:
                        newfiles[tn] = got
                        report.append('%s %s: rows %s from the AOTI' % (pack, tn, done))
            if newfiles:
                P.backup(pack)
                open(path, 'wb').write(change_files(d, newfiles))
        finally:
            if lock:
                shutil.rmtree(PARTS_LOCK, ignore_errors=True)
    print('\n'.join(report) or 'nothing to write (all in)')


# ---- check

def check():
    bad = []
    s = json.load(open(STAGE, encoding='utf-8'))
    d, names, ents, _ = afs(os.path.join(DATA, TECH))
    ad, an, ae, _ = afs(os.path.join(AOTI, TECH))
    first = os.path.join(DATA, 'Item Manager backup', TECH)
    if os.path.exists(first):
        fd, fn, fe, _ = afs(first)
        for i, (o, s2) in enumerate(fe):
            if d[ents[i][0]:ents[i][0] + ents[i][1]] != fd[o:o + s2] or names[i] != fn[i]:
                bad.append('%s entry %d changed' % (TECH, i))
    ip = param_files(os.path.join(DATA, P.PARAM))
    was = param_files(P.original(P.PARAM))
    mine = {(a[1], a[2]) for a in ARTS}
    for fam, nm in FAMILY.items():      # the beta's own arts read as before
        for stem, ptr_at in (('itemSkillParam_', 8), ('itemSkillEffect_', 0x1C)):
            f, g = ip[stem + nm + '.ynr'], was[stem + nm + '.ynr']
            for k in range(7):
                p, q = f.u32(f.root() + ptr_at + k * 4), g.u32(g.root() + ptr_at + k * 4)
                if (fam, k) in mine and not q:
                    continue
                if stem == 'itemSkillEffect_':
                    n, m = f.d[f.root() + 0x38 + k], g.d[g.root() + 0x38 + k]
                    same = n == m and f.u32(f.root() + k * 4) == g.u32(g.root() + k * 4) and (not q or f.d[p:p + n * EVENT] == g.d[q:q + m * EVENT])
                else:
                    pairs = lambda h, at, r: [bytes(h.d[h.u32(h.root() + 4) + h.d[at + t * ROW + 0x18 + i] * 4:][:4]) for t in range(3) for i in range(3)]
                    same = bool(p) == bool(q) and (not q or (f.d[p:p + 3 * ROW] == g.d[q:q + 3 * ROW] or
                           (pairs(f, p, 0) == pairs(g, q, 0) and all(f.d[p + t * ROW:p + t * ROW + 0x18] == g.d[q + t * ROW:q + t * ROW + 0x18] for t in range(3)))))
                if not same:
                    bad.append('%s%s kind %d: the beta\'s art changed' % (stem, nm, k))
    f, g = ip['itemTechList.ynr'], was['itemTechList.ynr']
    rows_now = (f.root() - f.u32(f.root() + 4)) // 4
    for i in range(rows_now):
        old = bytes(g.d[g.u32(g.root() + 4) + i * 4:][:4]) if i < 140 else b'\xff' * 4      # rows 140 on: added empty (added 2026-12-22)
        if (i // 10 - 2, i % 10) not in mine and f.d[f.u32(f.root() + 4) + i * 4:][:4] != old:
            bad.append('itemTechList row %d changed' % i)
    if bytes(f.d[f.u32(f.root()):f.u32(f.root() + 4)]) != bytes(g.d[g.u32(g.root()):g.u32(g.root() + 4)]):
        bad.append('itemTechList technics table changed')
    for n, h in ip.items():      # added 2026-12-22: the patched effect player keeps state for up to EVENTS_MAX events (arts-parts6-tier/-update)
        if n.startswith('itemSkillEffect_'):
            for k in range(7):
                if h.d[h.root() + 0x38 + k] > EVENTS_MAX:
                    bad.append('%s kind %d: %d events, more than the %d the game patch keeps state for' % (n, k, h.d[h.root() + 0x38 + k], EVENTS_MAX))
    for it in s['items']:
        sk, ef, tl = it['param']
        code, fam, kind, eff = next(a for a in ARTS if a[0] == it['code'])[:4]
        i = names.index(eff) if eff in names else -1
        if i < 0 or i != tl['afs']['index']:
            bad.append('%s: %s at entry %d, the staging file says %d' % (code, eff, i, tl['afs']['index']))
        elif d[ents[i][0]:ents[i][0] + ents[i][1]] != ad[ae[an.index(eff)][0]:][:ae[an.index(eff)][1]]:
            bad.append('%s: %s differs from the AOTI\'s' % (code, eff))
        f = ip[sk['file']]
        r = f.root()
        p = f.u32(r + 8 + kind * 4)
        rows = bytes.fromhex(sk['row'])
        if not p:
            bad.append('%s: %s kind %d has no rows (run tools/pc_items.py apply)' % (code, sk['file'], kind))
        else:
            got = bytearray(f.d[p:p + len(rows)])
            table = f.u32(r + 4)
            for t in range(3):
                for k in range(3):
                    if f.d[table + got[t * ROW + 0x18 + k] * 4:][:4].hex() != sk['pairs'][t][k]:
                        bad.append('%s: tier %d pair %d is not %s' % (code, t, k, sk['pairs'][t][k]))
                    got[t * ROW + 0x18 + k] = rows[t * ROW + 0x18 + k]
            if bytes(got) != rows:
                bad.append('%s: %s kind %d rows differ' % (code, sk['file'], kind))
        f = ip[ef['file']]
        r = f.root()
        p, n, v = f.u32(r + 0x1C + kind * 4), f.d[r + 0x38 + kind], f.u32(r + kind * 4)
        if not p or n != ef['count'] or v != int(ef['value'], 16) or bytes(f.d[p:p + n * EVENT]).hex() != ef['row']:
            bad.append('%s: %s kind %d events differ (pointer %x, count %d)' % (code, ef['file'], kind, p, n))
        f = ip['itemTechList.ynr']
        at = f.u32(f.root() + 4) + tl['group'] * 4
        if bytes(f.d[at:at + 4]).hex() != tl['row']:
            bad.append('%s: itemTechList row %d is %s, not %s' % (code, tl['group'], bytes(f.d[at:at + 4]).hex(), tl['row']))
    # the moves and MotTbl rows
    d, names, ents, _ = afs(os.path.join(DATA, MOVES))
    for code, fam, kind, eff, weapon, moves in ARTS:
        for g in 'MW':
            i = move_entry(names, weapon, g)
            o, s2 = ents[i]
            have = nbl_files(d[o:o + s2])
            if code in WHIP_ARTS:      # added 2026-12-22: whip_moves.py's rows; their names say nm or nw, so by the MotTbl rows' own names
                for pack in (TBL, COMMON):
                    tn = 'MotTbl_%s_%s.ynr' % (weapon, g)
                    b, _ = nbl_files(open(os.path.join(DATA, pack), 'rb').read())[tn]
                    _, _, first = mot_rows(b)
                    for j, m in enumerate(moves):
                        o = first + (23 + 3 * kind + j) * MOT_ROW
                        nm = b[o + 0x18:o + 0x38].split(b'\0')[0].decode('ascii')
                        if not nm.endswith('_' + m) or nm + '.ynm' not in have:
                            bad.append('%s: %s %s slot %d is %r, its move %s (weapons/py/whip_moves.py write)' % (
                                code, pack, tn, 23 + 3 * kind + j, nm, 'missing' if nm + '.ynm' not in have else 'not ' + m))
                continue
            for m in moves:
                if 'pm%s%s_pl_nm_%s.ynm' % (weapon[:2], g, m) not in have:
                    bad.append('%s: %s lacks %s' % (code, names[i], m))
            for pack in (TBL, COMMON):
                tn = 'MotTbl_%s_%s.ynr' % (weapon, g)
                b, offs = nbl_files(open(os.path.join(DATA, pack), 'rb').read())[tn]
                a, _ = nbl_files(open(os.path.join(AOTI, pack), 'rb').read())[tn]
                root, n, first = mot_rows(b)
                _, _, afirst = mot_rows(a)
                for j in range(len(moves)):
                    slot = 23 + 3 * kind + j
                    o = first + slot * MOT_ROW
                    ar = a[afirst + slot * MOT_ROW:afirst + (slot + 1) * MOT_ROW]
                    if b[o:o + 0x38] != ar[:0x38]:
                        bad.append('%s: %s %s slot %d is not the AOTI row' % (code, pack, tn, slot))
                    q, aq = u32(b, o + 0x38), u32(ar, 0x38)
                    if bool(q) != bool(aq) or (q and (b[q:q + MOT_DATA] != a[aq:aq + MOT_DATA] or o + 0x38 not in offs)):
                        bad.append('%s: %s %s slot %d timing differs' % (code, pack, tn, slot))
    # the beta's own moves and MotTbl rows read as before (against the first copies)
    od, on, oe, _ = afs(P.original(MOVES))
    for i, (o, s2) in enumerate(oe):
        old = nbl_files(od[o:o + s2])
        now = nbl_files(d[ents[i][0]:ents[i][0] + ents[i][1]]) if d[ents[i][0]:ents[i][0] + ents[i][1]] != od[o:o + s2] else old
        if any(on[i].startswith(('xf_PlyMotActDat_' + x[4] + '_')[:32]) for x in ARTS) and any(now.get(k) != v for k, v in old.items()):
            bad.append('%s %s: an old move changed' % (MOVES, on[i]))
    for pack in (TBL, COMMON):
        old, now = nbl_files(open(P.original(pack), 'rb').read()), nbl_files(open(os.path.join(DATA, pack), 'rb').read())
        for tn, (b, _) in old.items():
            if not any(tn.startswith('MotTbl_' + x[4] + '_') for x in ARTS if x[0] not in WHIP_ARTS):      # only the weapons of these arts (other work fills other weapons' rows; whip_moves.py check the whips' and slicers')
                continue
            a = now[tn][0]
            _, n, first = mot_rows(b)
            _, n2, first2 = mot_rows(a)
            slots = {23 + 3 * x[2] + j for x in ARTS if tn.startswith('MotTbl_' + x[4] + '_') for j in range(len(x[5]))}
            for k in range(n):
                if k in slots and not b[first + k * MOT_ROW + 24]:
                    continue
                r, r2 = b[first + k * MOT_ROW:first + (k + 1) * MOT_ROW], a[first2 + k * MOT_ROW:first2 + (k + 1) * MOT_ROW]
                q, q2 = u32(r, 0x38), u32(r2, 0x38)
                if n2 != n or r[:0x38] != r2[:0x38] or bool(q) != bool(q2) or (q and b[q:q + MOT_DATA] != a[q2:q2 + MOT_DATA]):
                    bad.append('%s %s row %d changed' % (pack, tn, k))
    # the game patch rows
    rows, _ = patch_rows()
    sheet = {r['id']: r for r in json.load(open(os.path.join(SHEETS, 'game_patch.json'), encoding='utf-8'))['rows']}
    for r in rows:
        have = sheet.get(r['id'])
        if not have or have.get('value') != r['value'] or have.get('address') != r['address']:
            bad.append('sheets/game_patch.json %s: missing or different' % r['id'])
    print('\n'.join(bad) if bad else 'all checked: %d arts (effects, rows, events, tech list, moves, MotTbl rows, patch rows)' % len(s['items']))
    return not bad


if __name__ == '__main__':
    cmd = sys.argv[1] if len(sys.argv) > 1 else ''
    if cmd == 'stage':
        stage()
    elif cmd == 'write':
        write()
    elif cmd == 'patch':
        rows, names = patch_rows()
        print(json.dumps(rows, indent=1))
        print(len(names['new']), 'new names:', names['new'], 'firsts', names['first'])
    elif cmd == 'check':
        sys.exit(0 if check() else 1)
    else:
        print(__doc__)
