"""The PC Clementine patch's missions (the Mission Packs on counters 500-503, the online free missions on 600-605, the Ambition of the Illuminus
story parts and SEED-Form Purge on counter 20, the fan server's Parum routes laid out from the patch on counter 2) drop what they dropped in
the online game (added 2026-12-22: 'you also need to setup item drops from the missions too, do that too').

usage: python -I tools/mission_drops.py <patch DATA folder> <dev folder> <out.json> [--write] [--db PSU] [--backup <dir>] [--lists a.json,b.json,c.json]
           [--host 127.0.0.1] [--port 27017] [--force] [--saved [name,name]]
  <dev folder>  the game folder's dev (All Items.json, Imported Items.json): an item the beta has neither in can't drop, so a later run after more
                items are imported picks them up
  <out.json>    every mission's rows, and what was left out and why (always written)
  --write       into MongoDB (database base name --db, default PSU): each mission's drop lists in "<db>-Drops" ("<name> - C" ... "- S1", "- S2"),
                its Missions row (ownDrops true, its "drops" rows for the Level Editor, dropsBy), and its boxes' dropTable / dropType in "<db>-Boxes";
                each collection touched is first saved as JSON under --backup (default ~/psu-work/items/drops/backup/<time>)
  --force       also a mission whose drops were set by hand in the Level Editor (ownDrops true without this tool's dropsBy)
  --saved       (added 2026-12-23) instead of the lists: every mission in MongoDB still rolling the sheet's copies (ownDrops false; or only the
                names given): the full game's, Portable 2 Infinity's and the server's own. Each enemy drops its own PC / AOTI row, by the enemy
                that plays there, at each rank's level (so Bel Pannon, Go Vahra, Vanda Merha and Orga, Deljaban, SEED-Vitace and Zamvapas drop
                their own from their levels on) and in its map's area. Its box rows stay as they are. A mission with a rate changed by hand in
                its lists is kept (--force to replace it). A mission this tool already did is done again only when named.
A rerun replaces only what this tool wrote: its rows (dropsBy) in the lists and in the Missions row; any row added by hand stays. The first run
replaces the lists the server filled from sheets/enemy_drops.json and box_drops.json (they are the server's copies, made while ownDrops was false).
The beta's own missions and the sheets are never changed. Run it again after the Level Editor's --import-missions saves these missions anew.

How the online game drops (PSUC.exe 0x4CEAF0, 0x4CECB0, 0x4CED30, 0x4CEE10; the beta's 821CEEE8 / 821CF388 / 821CF0F8 / 821CF478 are the same
code with the older tables). Every roll is 0-49999 against rising thresholds; "first threshold at or above the roll" picks.
  ga_ItemParam itemEnemyDrop.xnr: root {u16 rows, u16 kinds, ptr rows, ptr kinds}; row 0x10 {3 item codes, u16 t1, t2} (a 0 threshold is
    skipped); kind 0x2C {u16 kind (the enemy's name index, the LV table's), u16 row, u16 nothing, meseta, area, u16 rare[5], u16 meseta min,
    max, u32 rare item[5]}. A kill gives one thing: nothing (below the first), meseta, the area's list, or an item: the rare item of the level
    slot if a second roll is at or below rare[slot], else the row's items. Meseta: min up to max, then times (1 + level / 5).
  itemObjectDrop.xnr: root {u16 level bands[10], then 5 lists {u32 count, ptr}}; a box's list is its params' +2 (255: no drop), its entry its +3;
    entry 0x64 = 5 level slots of 0x14 {3 item codes, u16 t[3], u16}; the box gives anything when a roll is at or below the entry's +0x12;
    then the slot's three items, or past the third threshold the area's yok entry of the list.
  su_ItemAreaDrop.afs areaDropNN.nbl: kae.xnr {u32 count, ptr} of 0x18 {item code, u16 threshold per level band[10]}; yok.xnr 5 x 0x10
    {3 item codes, u16 t1, t2}. Area file: area - 6 (areas 6-21 only; a boss arena (bs, 23) keeps the last area's), or the AOTI maps' own
    by (area, map number // 1000): the table at 0x8CAB6C.
  Level band: the first of bands[0..8] at or above the level, else 10 (the game reads past the band list there: taken as 9 here); slot = band // 2.
The level is each rank's enemy level. An enemy is its source enemy (the LV table row's name for that level); a PC-only enemy the beta plays with
a stand-in drops its own row under its stand-in's id (mixed by count when two share one id); an enemy the PC table has no row for (its bosses)
drops as its stand-in does. Clear rewards: the online quests (quest.xnr, text_result.bin) carry no reward items, only the meseta the import
already set; the end-of-mission reward boxes are box drops above.
"""
import collections, datetime, json, os, re, socket, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import afs as A                 # noqa: E402
import nbl                      # noqa: E402
import patch_missions as PM     # noqa: E402  (read_pack, lvtable, the pack reader the import used)
import quests as Q              # noqa: E402  (NAMES: the enemy name list, AREAS)
import full360_missions as FM   # noqa: E402
import pspi_missions as P       # noqa: E402
import mission_layouts as ML     # noqa: E402  (a mission's other layouts, added 2026-12-23)

MARK = 'tools/mission_drops.py'
ITEM_PARAM, AREA_DROP = 'aa243ddcea3dab2a7246ceb74dd12da0', '89bcb1feaa8e1fdc19fea5e454cd556b'
MESETA = '12000000'
RANKS = ['C', 'B', 'A', 'S', 'S2']
LISTS = ['patch_missions.json', 'free_missions.json', 'story_missions.json', 'fan_missions.json']
# fan_missions.json (added 2026-12-22): tools/patch_missions.py --fan, the fan server's Parum counter routes laid out from the patch (counter 2)
# the counters they were imported on, and where those stand since 2026-12-22 (counters.json moved_to; the saved missions name these)
COUNTERS = {'patch_missions.json': [*range(500, 600), 326, 327], 'free_missions.json': [*range(600, 700), *range(320, 326)], 'story_missions.json': [20], 'fan_missions.json': [2, 322]}
# the AOTI maps' area files (PSUC.exe 0x8CAB6C: area, map number // 1000 % 10, file index)
AOTI_AREA = {(6, 5): 0x10, (7, 5): 0x11, (9, 5): 0x12, (9, 6): 0x13, (12, 5): 0x14, (12, 6): 0x15, (12, 7): 0x16, (12, 8): 0x17,
             (15, 5): 0x18, (17, 5): 0x19, (18, 5): 0x1A, (21, 3): 0x1B}
TRUSTED_NAMES = 121         # Q.NAMES (PSPI's list) matches the PC's drop table kinds up to here; past it PSPI has enemies of its own
ENEMY_HOW = ("Each defeated enemy rolls once, as the online game did (PC patch itemEnemyDrop): percent is this item's chance a kill, and what's "
             "left of 100 drops nothing. amount: how many land (for Meseta, how much); amountMax: a random amount from amount up to it.")
# an enemy the PC's drop table has no row for, nor its stand-in's kind (added 2026-12-22): it drops as the enemy that played it before, so its
# spots keep their drops. SEED-Venas (pc_enemy_rows.json row 113) is played by the beta's SEED-Orachio (kind 78, no PC row) since 2026-12-22,
# by seed-vance (kind 48) before; Jaggo Amure (the beta's own, kind 64, no PC row) by bul-buna before 0.6.370 (pc_enemy_rows.json names
# JaggoAmure 'was bul-buna'; added 2026-12-22)
# an enemy whose row looks like its stand-in drops by its own kind in the PC's table (sheets/stand_ins.json pc_kind); one the PC lacks, as its
# stand-in (added 2026-12-23)
def own_kinds():
    p = os.path.join(HERE, '..', 'sheets', 'stand_ins.json')
    rows = json.load(open(p, encoding='utf-8'))['rows'] if os.path.exists(p) else []
    slug = lambda n: re.sub(r'(?<=[a-z0-9])(?=[A-Z])', '-', n).lower()
    return {slug(r['name']): r['pc_kind'] for r in rows if r['pc_kind']}, {slug(r['name']): r['stand_in'] for r in rows if not r['pc_kind']}


OWN_KIND, LIKE = own_kinds()
DROPS_AS = {**LIKE, 'seedorachio': 'seed-vance', 'jaggo-amure': 'bul-buna',
            'jaggo-sonichi': 'jaggo', 'jaggo-acte': 'jaggo', 'rappy-amure': 'rappy', 'rappy-noel': 'rappy', 'rappy-paska': 'rappy', 'rappy-latan': 'rappy'}      # the season Rappies, no PC row (added 2026-12-23)
BOX_HOW = "A broken box rolls its list's entry once, as the online game did (PC patch itemObjectDrop): percent is this item's chance, and what's left of 100 drops nothing."


# ---------------- the PC's tables ----------------
def u16s(d, o, n):
    return struct.unpack_from('<%dH' % n, d, o)


def code_at(d, o):
    return d[o:o + 4].hex()         # the PC keeps an item code as its 4 bytes in order


def inner(path, name):
    a = nbl.read(path)
    f = next(x for x in a['files'] if x['name'] == name)
    return a['body'][f['pos']:f['pos'] + f['size']]


class Tables:
    def __init__(self, data):
        d = inner(os.path.join(data, ITEM_PARAM), 'itemEnemyDrop.xnr')
        root = struct.unpack_from('<I', d, 8)[0]
        nrows, nkinds = u16s(d, root, 2)
        p1, p2 = struct.unpack_from('<II', d, root + 4)
        base = p1 - 0x1C                # the pointers count from the archive body; the rows start at +0x1C
        self.rows = []
        for i in range(nrows):
            o = p1 - base + 16 * i
            self.rows.append(([code_at(d, o + 4 * k) for k in range(3)], u16s(d, o + 12, 2)))
        self.kinds = {}
        for i in range(nkinds):
            o = p2 - base + 0x2C * i
            h = u16s(d, o, 12)
            self.kinds[h[0]] = {'row': h[1], 't': h[2:5], 'rare_t': h[5:10], 'meseta': h[10:12], 'rare': [code_at(d, o + 0x18 + 4 * k) for k in range(5)]}
        d = inner(os.path.join(data, ITEM_PARAM), 'itemObjectDrop.xnr')
        root = struct.unpack_from('<I', d, 8)[0]
        self.bands = u16s(d, root, 10)
        first = min(struct.unpack_from('<I', d, root + 0x18 + 8 * k)[0] for k in range(5))
        base = first - 0x1C
        self.boxes = []
        for k in range(5):
            n, ptr = struct.unpack_from('<II', d, root + 0x14 + 8 * k)
            ents = []
            for e in range(n):
                o = ptr - base + 0x64 * e
                ents.append({'chance': u16s(d, o + 0x12, 1)[0],
                             'slots': [([code_at(d, o + 0x14 * s + 4 * j) for j in range(3)], u16s(d, o + 0x14 * s + 0xC, 3)) for s in range(5)]})
            self.boxes.append(ents)
        p = os.path.join(data, AREA_DROP)
        self.areas = {}
        fh = open(p, 'rb')
        for nm, off, size in A.afs(p):
            fh.seek(off)
            a = nbl.part(fh.read(size))
            fs = {f['name']: a['body'][f['pos']:f['pos'] + f['size']] for f in a['files']}
            k = fs['kae.xnr']
            kr = struct.unpack_from('<I', k, 8)[0]
            n, ptr = struct.unpack_from('<II', k, kr)
            kae = [(code_at(k, ptr + 0x18 * i), u16s(k, ptr + 0x18 * i + 4, 10)) for i in range(n)]
            y = fs['yok.xnr']
            yr = struct.unpack_from('<I', y, 8)[0]
            yok = [([code_at(y, yr + 16 * i + 4 * j) for j in range(3)], u16s(y, yr + 16 * i + 12, 2)) for i in range(5)]
            self.areas[int(re.match(r'areaDrop(\d+)', nm).group(1)) - 6] = {'kae': kae, 'yok': yok}

    def band(self, level):
        for i in range(9):
            if level <= self.bands[i]:
                return i
        return 9            # the game's 10 reads one past its lists


def pick(cuts, codes, skip_zero=False):
    """'The first threshold at or above the roll' over a roll of 0-49999: each code's share of 1 (the last code takes the rest)."""
    out, lo = collections.Counter(), 0
    for c, t in zip(codes, cuts):
        if skip_zero and t == 0:
            continue
        t = min(t, 50000)
        if t > lo:
            out[c] += (t - lo) / 50000.0
            lo = t
    if lo < 50000:
        out[codes[len(cuts)] if len(codes) > len(cuts) else codes[-1]] += (50000 - lo) / 50000.0
    return out


def area_file(area, mapnum):
    if not 6 <= area <= 21:
        return None
    return AOTI_AREA.get((area, mapnum // 1000 % 10), area - 6)


def enemy_drop(T, kind, level, afile):
    """One kill of an enemy of this kind at this level in this area: {code: chance}, meseta [(chance, low, high)]; None = no row."""
    k = T.kinds.get(kind)
    if k is None:
        return None
    if k['row'] >= len(T.rows):
        return collections.Counter(), []
    t1, t2, t3 = k['t']
    nothing, meseta, area = t1 / 50000.0, max(0, t2 - t1) / 50000.0, max(0, t3 - max(t1, t2)) / 50000.0
    item = max(0, 50000 - max(t1, t2, t3)) / 50000.0
    b = T.band(level)
    s = min(b // 2, 4)
    got = collections.Counter()
    if area > 0 and afile in T.areas:
        kae = T.areas[afile]['kae']
        if len(kae) == 1:
            got[kae[0][0]] += area
        else:
            for c, p in pick([e[1][b] for e in kae[:-1]], [e[0] for e in kae]).items():
                got[c] += area * p
    if item > 0:
        rare = min(k['rare_t'][s], 50000) / 50000.0
        got[k['rare'][s]] += item * rare
        codes, cuts = T.rows[k['row']]
        for c, p in pick(cuts, codes, skip_zero=True).items():
            got[c] += item * (1 - rare) * p
    m = []
    lo, hi = k['meseta']
    if meseta > 0 and hi > 0:
        f = lambda v: v + level * v // 5
        m.append((meseta, f(max(1, lo)), f(max(lo, hi - 1, 1))))
    got.pop('00000000', None)
    return got, m


def box_drop(T, table, typ, level, afile):
    if table >= 5 or typ >= len(T.boxes[table]):
        return collections.Counter()
    e = T.boxes[table][typ]
    chance = min(e['chance'], 50000) / 50000.0
    codes, cuts = e['slots'][min(T.band(level) // 2, 4)]
    got = collections.Counter()
    for c, p in pick(cuts, codes + ['yok']).items():
        if c == 'yok':
            if afile in T.areas:
                yc, yt = T.areas[afile]['yok'][table]
                for c2, p2 in pick(yt, yc).items():
                    got[c2] += chance * p * p2
        else:
            got[c] += chance * p
    got.pop('00000000', None)
    return got


# ---------------- MongoDB, with no driver (OP_MSG, as tools/mongo_peek.py) ----------------
def bson(doc):
    out = b''
    for k, v in doc.items():
        name = k.encode() + b'\0'
        if v is None:
            out += b'\x0A' + name
        elif isinstance(v, bool):
            out += b'\x08' + name + bytes([v])
        elif isinstance(v, int):
            out += (b'\x10' + name + struct.pack('<i', v)) if -2 ** 31 <= v < 2 ** 31 else (b'\x12' + name + struct.pack('<q', v))
        elif isinstance(v, float):
            out += b'\x01' + name + struct.pack('<d', v)
        elif isinstance(v, str):
            s = v.encode() + b'\0'
            out += b'\x02' + name + struct.pack('<i', len(s)) + s
        elif isinstance(v, dict):
            out += b'\x03' + name + bson(v)
        elif isinstance(v, (list, tuple)):
            out += b'\x04' + name + bson({str(i): x for i, x in enumerate(v)})
        else:
            raise TypeError(type(v))
    return struct.pack('<i', len(out) + 5) + out + b'\0'


def unbson(b, at=0, array=False):
    size = struct.unpack_from('<i', b, at)[0]
    end, at, out = at + size - 1, at + 4, collections.OrderedDict()
    while at < end:
        t = b[at]
        z = b.index(b'\0', at + 1)
        name, at = b[at + 1:z].decode(), z + 1
        if t == 0x01: v = struct.unpack_from('<d', b, at)[0]; at += 8
        elif t == 0x02:
            n = struct.unpack_from('<i', b, at)[0]; v = b[at + 4:at + 3 + n].decode(); at += 4 + n
        elif t in (0x03, 0x04): v = unbson(b, at, t == 0x04); at += struct.unpack_from('<i', b, at)[0]
        elif t == 0x07: v = {'$oid': b[at:at + 12].hex()}; at += 12
        elif t == 0x08: v = b[at] == 1; at += 1
        elif t == 0x09: v = {'$date': struct.unpack_from('<q', b, at)[0]}; at += 8
        elif t == 0x0A: v = None
        elif t == 0x10: v = struct.unpack_from('<i', b, at)[0]; at += 4
        elif t == 0x12: v = struct.unpack_from('<q', b, at)[0]; at += 8
        else: raise ValueError('BSON type %d' % t)
        out[name] = v
    return list(out.values()) if array else out


class Mongo:
    def __init__(self, host, port):
        self.s = socket.create_connection((host, port), 30)
        self.s.settimeout(120)
        self.n = 0

    def cmd(self, db, doc):
        doc = collections.OrderedDict(doc)
        doc['$db'] = db
        msg = struct.pack('<I', 0) + b'\0' + bson(doc)
        self.n += 1
        self.s.sendall(struct.pack('<iiii', 16 + len(msg), self.n, 0, 2013) + msg)
        head = self.recv(16)
        reply = unbson(self.recv(struct.unpack('<i', head[:4])[0] - 16), 5)
        if reply.get('ok') != 1 and reply.get('ok') != 1.0:
            raise IOError('MongoDB %s: %s' % (list(doc)[0], reply.get('errmsg', reply)))
        if reply.get('writeErrors'):
            raise IOError('MongoDB %s: %s' % (list(doc)[0], reply['writeErrors'][:2]))
        return reply

    def recv(self, n):
        b = b''
        while len(b) < n:
            c = self.s.recv(n - len(b))
            if not c:
                raise IOError('MongoDB closed the connection')
            b += c
        return b

    def find(self, db, coll, filt=None):
        r = self.cmd(db, [('find', coll), ('filter', filt or {}), ('batchSize', 5000)])
        out = list(r['cursor']['firstBatch'])
        cid = r['cursor']['id']
        while cid:
            r = self.cmd(db, [('getMore', cid), ('collection', coll), ('batchSize', 5000)])
            out += r['cursor']['nextBatch']
            cid = r['cursor']['id']
        return out

    def collections(self, db):
        r = self.cmd(db, [('listCollections', 1), ('nameOnly', True)])
        return {c['name'] for c in r['cursor']['firstBatch']}

    def insert(self, db, coll, docs):
        for i in range(0, len(docs), 500):
            self.cmd(db, [('insert', coll), ('documents', docs[i:i + 500]), ('ordered', True)])

    def delete(self, db, coll, ids):
        ids = list(ids)
        for i in range(0, len(ids), 500):
            self.cmd(db, [('delete', coll), ('deletes', [{'q': {'_id': {'$in': ids[i:i + 500]}}, 'limit': 0}])])

    def set(self, db, coll, _id, fields):
        self.cmd(db, [('update', coll), ('updates', [{'q': {'_id': _id}, 'u': {'$set': fields}}])])


# ---------------- the missions ----------------
def slug(name):
    s = ''.join(c if c.isalnum() else '-' for c in name.lower())
    while '--' in s:
        s = s.replace('--', '-')
    return s.strip('-')


def drop_list(name, rank):
    return name + ' - ' + ('S1' if rank == 'S' else rank)


def stand_ins():
    lv, kin = PM.lvtable()
    full_rule, pspi_rule = FM.load_rules(), P.load_rules()

    def stand_in(name):         # tools/patch_missions.py's choice
        if name in kin:
            return kin[name]
        a = full_rule(name)
        return a if a != 'pannon' or (name or '').lower() == 'pannon' else pspi_rule(name)
    return lv, stand_in


def kind_of(row, level, lv):
    """The enemy an LV table row is at this level: its name index (the drop table's kind) and name."""
    names = lv.get(row) or []
    pickn = next((n for n in names if n['levels'][0] <= level <= n['levels'][1]), None) or (names[-1] if names and level > names[-1]['levels'][1] else names[0] if names else None)
    if pickn is None or not pickn['name']:
        return None, None
    i = pickn.get('name_index')
    if i is None:
        i = Q.NAMES.index(pickn['name']) if pickn['name'] in Q.NAMES else None
        if i is not None and i >= TRUSTED_NAMES:
            i = None
    return i, pickn['name']


def saved_missions(T, mg, db, saved, only, names, aoti, enemies, lv, notes, left_items, force):
    """--saved (added 2026-12-23): the missions with the sheet's copies, as main()'s results, enemy rows only."""
    sheet = json.load(open(os.path.join(HERE, '..', 'sheets', 'enemy_drops.json'), encoding='utf-8'))
    known = {(r['enemy'], int(r['roll']), r['item'], round(float(r['percent']), 2), int(r['amount'])) for k in ('rows', 'beta_rows') for r in sheet.get(k, [])}
    known |= {(e, int(roll), c, round(float(p), 2), int(n)) for e, roll, c, p, n in (r.split('|') for r in sheet.get('former', []))}
    have = mg.collections(db + '-Drops')
    out = []
    for name, doc in sorted(saved.items()):
        if (doc.get('ownDrops') and not (name in only and doc.get('dropsBy') == MARK)) or (only and name not in only) or not doc.get('ranks'):
            continue
        maps = {b['block']: b['map'] for b in mg.find(db + '-Missions', name + ' - Blocks')}
        order = sorted(maps)
        afiles, last = {}, None
        for bn in order:
            m = re.match(r'([a-z]{2})(\d{4})', PM.OM.own_code(maps[bn]))
            af = area_file(Q.AREAS.index(m.group(1)), int(m.group(2))) if m and m.group(1) in Q.AREAS else None
            last = afiles[bn] = af if af is not None else last          # a boss arena keeps the last area's list
        first = next((afiles[bn] for bn in order if afiles[bn] is not None), None)
        by_id = collections.defaultdict(collections.Counter)            # enemy id -> {area file: count}
        for g in mg.find(db + '-Missions', name + ' - Enemies'):
            for w in (g.get('waves') or [{'enemies': g.get('enemies', [])}]):
                for e in w.get('enemies', []):
                    af = afiles.get(g.get('block'))
                    by_id[e['enemy']][first if af is None else af] += int(e.get('count', 1))
        rows, ed_rows, edited = {}, [], 0
        for r in doc['ranks']:
            rank, level = r['rank'], int(r.get('enemyLevel') or 1)
            mid, docs = slug(name) + '-' + rank.lower(), []
            old = mg.find(db + '-Drops', drop_list(name, rank)) if drop_list(name, rank) in have else []
            edited += sum(1 for d in old if d.get('kind') == 'enemy' and d.get('dropsBy') != MARK and (d['enemy'], int(d['roll']), d['item'], round(float(d['percent']), 2), int(d['amount'])) not in known)
            for eid in sorted(by_id):
                e = enemies.get(eid)
                kind = OWN_KIND.get(eid) or (kind_of(e['row'], level, lv)[0] if e else None)
                if kind not in T.kinds and eid in DROPS_AS:
                    kind = kind_of(enemies[DROPS_AS[eid]]['row'], level, lv)[0]
                if kind not in T.kinds:
                    notes['%s: no PC drop row, left out' % eid] += 1
                    continue
                if e and kind != e['kind'] and eid not in DROPS_AS and eid not in OWN_KIND:
                    notes['ranks where %s drops as its form, kind %d' % (eid, kind)] += 1
                mix, mes, n = collections.Counter(), [], sum(by_id[eid].values())
                for af, cnt in by_id[eid].items():
                    items, mes = enemy_drop(T, kind, level, af)
                    for c, p in items.items():
                        mix[aoti.get(c, c)] += p * cnt / n
                lst = [(MESETA, 'Meseta', p, lo, hi, ':%d' % (i + 1)) for i, (p, lo, hi) in enumerate(mes)]
                for c, p in sorted(mix.items(), key=lambda x: -x[1]):
                    if c in names:
                        lst.append((c, names[c], p, 1, 0, ''))
                    else:
                        left_items[c][eid] += 1
                for c, nm, p, lo, hi, tail in lst:
                    if p < 0.000005:
                        continue
                    d = collections.OrderedDict([('_id', '%s:%s:1:%s%s' % (mid, eid, c, tail)), ('name', nm), ('percent', round(p * 100, 4)), ('amount', lo)])
                    if hi > lo:
                        d['amountMax'] = hi
                    d.update([('kind', 'enemy'), ('enemy', eid), ('roll', 1), ('item', c), ('tier', 'Common'), ('mission', mid), ('missionTitle', name + ' ' + rank),
                              ('howItWorks', ENEMY_HOW), ('dropsBy', MARK), ('source', 'PC patch itemEnemyDrop + su_ItemAreaDrop, kind %d, level %d' % (kind, level))])
                    docs.append(d)
            for d in docs + [d for d in old if d.get('kind') == 'box']:
                box = d['kind'] == 'box'
                ed = collections.OrderedDict([('kind', d['kind']), ('from', str(d['boxType']) if box else d['enemy']), ('item', d['item']), ('name', d['name']),
                                              ('percent', d['percent']), ('amount', d.get('amount', 1)), ('amountMax', d.get('amountMax', 0)), ('rank', rank),
                                              ('roll', int(d['table']) if box else 1), ('table', int(d['table']) if box else 0), ('by', MARK)])
                ed_rows.append(ed)
            rows[rank] = docs
        if edited and not force:
            print('kept %s: %d rows changed by hand (--force to replace them)' % (name, edited))
            notes['missions kept for their hand-made rows'] += 1
            continue
        if not any(rows.values()):
            notes['missions with no enemy the PC table has'] += 1
            continue
        out.append({'name': name, 'file': 'saved', 'ranks': [(r['rank'], int(r.get('enemyLevel') or 1)) for r in doc['ranks']], 'rows': rows,
                    'editor': ed_rows, 'boxes': [], 'doc': doc, 'enemy_only': True})
        notes['missions'] += 1
    return out


FULL = {}


def full_layout(qid, code):
    """The full game's layout of map code ('sf1120') in quest qid (quests360.json), shaped as read_pack's layouts (added 2026-12-22)."""
    if not FULL:
        d = json.load(open(PM.FULL_Q360, encoding='utf-8'))
        FULL.update({q['id']: q for q in (d['quests'] if isinstance(d, dict) else d)})
    for b in FULL.get(qid, {}).get('blocks', []):
        if '%s%04d' % (b.get('area_code'), b.get('map')) == code:
            v = b['variants'].get('r0') or {}
            return b['variants'][v['same_as']] if 'same_as' in v else v
    return None


def main():
    a = sys.argv
    data, dev, out = a[1:4]
    opt = lambda k, d=None: a[a.index(k) + 1] if k in a else d
    write, force = '--write' in a, '--force' in a
    db = opt('--db', 'PSU')
    lists = (opt('--lists') or ','.join(os.path.join(os.path.expanduser('~'), 'psu-work', 'online', x) for x in LISTS)).split(',')
    T = Tables(data)
    names, aoti = {}, {}
    for f in ('All Items.json', 'Imported Items.json'):
        p = os.path.join(dev, f)
        if os.path.exists(p):
            j = json.load(open(p, encoding='utf-8'))
            for x in (j if isinstance(j, list) else j.get('items', [])):
                names.setdefault(x['item'].lower(), x['name'])
                if x.get('aoti'):       # (added 2026-12-22) an imported AOTI item (room goods 0B04 as 0B01 0x57-0xA5, T-/R-Mags): its AOTI code, which the PC tables drop, is this item
                    aoti.setdefault(x['aoti'].lower(), x['item'].lower())
    aoti = {k: v for k, v in aoti.items() if k not in names}        # a code the beta has as an item of its own stays that item
    names[MESETA] = 'Meseta'
    enemies = {r['id']: r for r in json.load(open(os.path.join(HERE, '..', 'sheets', 'enemies.json'), encoding='utf-8'))['rows']}
    lv, stand_in = stand_ins()
    mg = Mongo(opt('--host', '127.0.0.1'), int(opt('--port', '27017')))
    saved = {m['_id']: m for m in mg.find(db + '-Missions', 'Missions')}
    left = collections.Counter()
    left_items = collections.defaultdict(lambda: collections.Counter())
    notes = collections.Counter()
    packs = {}
    result = []
    json_names = set()
    if '--saved' in a:          # (added 2026-12-23)
        at = a.index('--saved') + 1
        only = a[at] if at < len(a) else '--'
        result = saved_missions(T, mg, db, saved, set() if only.startswith('--') else set(only.split(',')), names, aoti, enemies, lv, notes, left_items, force)
        lists = []
    for path in lists:
        for m in json.load(open(path, encoding='utf-8'))['missions']:
            json_names.add(m['name'])
    for path in lists:
        base = os.path.basename(path)
        counters = COUNTERS.get(base, range(0, 100000))
        for src in json.load(open(path, encoding='utf-8'))['missions']:
            n = src['name']
            maps = [b['map'] for b in src['blocks']]
            cands = [k for k, v in saved.items() if (k == n or (k.startswith(n + ' (') and k not in json_names))
                     and ((v.get('newCounter') or {}).get('number', v.get('counter')) in counters or v.get('counter') in counters)]
            cands = [k for k in cands if [b['map'] for b in sorted(mg.find(db + '-Missions', k + ' - Blocks'), key=lambda b: b['block'])] == maps]
            if len(cands) != 1:
                left['mission not found once in MongoDB (%d found): %s' % (len(cands), n)] += 1
                continue
            name = cands[0]
            doc = saved[name]
            ranks = [(r['rank'], int(r.get('enemyLevel', 1))) for r in doc['ranks']]
            sources = dict(s.split(': patch ') for s in src['online']['sources'] if ': patch ' in s)
            # a block laid out from the full game (added 2026-12-22: patch_missions.py --fan's Mad Creatures Route 2, 'sf0120: full
            # xf_qe_off_fm_101_0 sf1120'): its source enemies and boxes are that quest's block in quests360.json
            full_src = {s.split(': ')[0]: s.split(': full ')[1].split() for s in src['online']['sources'] if ': full ' in s}
            # each block's area file, enemies (source rows by count) and boxes (source params)
            ids_saved = collections.Counter()
            for g in mg.find(db + '-Missions', name + ' - Enemies') + ML.groups_of(mg.find(db + '-Missions', name + ML.LIST)):      # and of its other layouts (added 2026-12-23)
                for w in (g.get('waves') or [{'enemies': g.get('enemies', [])}]):
                    for e in w.get('enemies', []):
                        ids_saved[e['enemy']] += int(e.get('count', 1))
            by_id = collections.defaultdict(list)         # mission enemy id -> [(row, count, area file)]
            box_src = {}                                  # (block, index) -> (table, type)
            last_area = None
            afiles = []
            for bn, b in enumerate(src['blocks'], 1):
                code = PM.OM.own_code(b['map'])      # the online game's number, whatever its file's here (2026-12-24)
                area, mapnum = Q.AREAS.index(code[:2]), int(code[2:])
                af = area_file(area, mapnum)
                afiles.append(af)
            for i, af in enumerate(afiles):         # a boss arena keeps the last area's list (the first block's: the next one's)
                if af is None:
                    afiles[i] = last_area if last_area is not None else next((x for x in afiles[i:] if x is not None), None)
                last_area = afiles[i]
            for bn, b in enumerate(src['blocks'], 1):
                code = PM.OM.own_code(b['map'])
                md5 = sources.get(code)
                if md5 not in packs:
                    packs[md5] = PM.read_pack(os.path.join(data, md5), lv)[3] if md5 else {}
                lay = packs[md5].get((code[:2], int(code[2:])))
                if not lay and code in full_src:        # (added 2026-12-22)
                    lay = full_layout(*full_src[code])
                if not lay:
                    notes['blocks with no source layout'] += 1
                    continue
                for g in lay['enemies']:
                    for w in g['waves']:
                        for e in w['enemies']:
                            by_id[stand_in(e['enemy'])].append((e['row'], e['count'], afiles[bn - 1]))
                bx = [o for o in lay['objects'] if o['kind'] == 'box']
                for k, (o, jb) in enumerate(zip(bx, b['boxes'])):
                    if abs(o['pos'][0] - jb['x']) > 1 or abs(o['pos'][2] - jb['z']) > 1:
                        notes['boxes not at their source spot (kept as imported)'] += 1
                        continue
                    box_src[(bn, k + 1)] = (o['params'].get('table', 0), o['params'].get('box_type', 0))
            for e in by_id:
                if e not in ids_saved:
                    notes['source enemies whose stand-in the mission no longer has'] += 1
            # the mission's boxes, as saved
            boxes = mg.find(db + '-Boxes', name)
            box_set = []
            for bx in boxes:
                m2 = re.match(r'b(\d+)-box-(\d+)$', bx['_id'])
                st = box_src.get((int(m2.group(1)), int(m2.group(2)))) if m2 else None
                tt = st if st is not None else (int(bx.get('dropTable', 0)), int(bx.get('dropType', 0)))
                box_set.append((bx, tt, afiles[int(bx.get('block', 1)) - 1] if 1 <= int(bx.get('block', 1)) <= len(afiles) else afiles[0]))
            rows, ed_rows = {}, []
            for rank, level in ranks:
                mid = slug(name) + '-' + rank.lower()
                lst = []
                for eid in sorted(ids_saved):
                    srcs = by_id.get(eid) or []
                    mix, mes, wsum = collections.Counter(), [], 0
                    for row, cnt, af in (srcs or [(None, 1, afiles[0])]):
                        kind, ename = kind_of(row, level, lv) if row is not None else (enemies.get(eid, {}).get('kind'), eid)
                        got = enemy_drop(T, kind, level, af) if kind is not None else None
                        if got is None:         # no row of its own (a boss, an enemy past the PC's list): as its stand-in
                            got = enemy_drop(T, enemies.get(eid, {}).get('kind'), level, af)
                            notes['enemy sources dropping as their stand-in'] += 1 if rank == 'C' else 0
                        if got is None and eid in DROPS_AS:         # (added 2026-12-22) as the enemy that played it before
                            got = enemy_drop(T, enemies.get(DROPS_AS[eid], {}).get('kind'), level, af)
                            notes['enemy sources dropping as %s (DROPS_AS)' % DROPS_AS.get(eid)] += 1 if rank == 'C' and got is not None else 0
                        if got is None:
                            left['%s: no drop row for it or its stand-in' % eid] += 1 if rank == 'C' else 0
                            continue
                        wsum += cnt
                        for c, p in got[0].items():
                            mix[aoti.get(c, c)] += cnt * p          # (added 2026-12-22) an AOTI code as its beta item
                        mes += [(cnt * p, lo, hi) for p, lo, hi in got[1]]
                    if wsum == 0:
                        continue
                    k, same = 0, collections.Counter()
                    for p, lo, hi in mes:
                        same[(lo, hi)] += p
                    for (lo, hi), p in sorted(same.items()):
                        k += 1
                        lst.append(dict(kind='enemy', enemy=eid, item=MESETA, name='Meseta', percent=p / wsum * 100, amount=lo, amountMax=hi, n=k))
                    for c, p in sorted(mix.items(), key=lambda x: -x[1]):
                        if c not in names:
                            left_items[c][eid] += 1
                            continue
                        lst.append(dict(kind='enemy', enemy=eid, item=c, name=names[c], percent=p / wsum * 100, amount=1, amountMax=0, n=0))
                for (tab, typ), grp in sorted(_group_boxes(box_set).items()):
                    mix = collections.Counter()
                    for af, cnt in grp.items():
                        for c, p in box_drop(T, tab, typ, level, af).items():
                            mix[aoti.get(c, c)] += p * cnt          # (added 2026-12-22) an AOTI code as its beta item
                    tot = sum(grp.values())
                    for c, p in sorted(mix.items(), key=lambda x: -x[1]):
                        if c not in names:
                            left_items[c]['box %d/%d' % (tab, typ)] += 1
                            continue
                        lst.append(dict(kind='box', boxType=typ, table=tab, item=c, name=names[c], percent=p / tot * 100, amount=1, amountMax=0, n=0))
                docs = []
                for r in lst:
                    if r['percent'] < 0.0005:
                        notes['rows under 0.0005% left out'] += 1
                        continue
                    who = r['enemy'] if r['kind'] == 'enemy' else 'type-%d' % r['boxType']
                    roll = 1 if r['kind'] == 'enemy' else r['table']
                    d = collections.OrderedDict([('_id', '%s:%s:%d:%s%s' % (mid, who, roll, r['item'], ':%d' % r['n'] if r['n'] else '')),
                                                 ('name', r['name']), ('percent', round(r['percent'], 4)), ('amount', r['amount'])])
                    if r['amountMax'] > r['amount']:
                        d['amountMax'] = r['amountMax']
                    d['kind'] = r['kind']
                    if r['kind'] == 'enemy':
                        d['enemy'], d['roll'] = r['enemy'], 1
                    else:
                        d['boxType'], d['table'] = r['boxType'], r['table']
                    d.update([('item', r['item']), ('tier', 'Common'), ('mission', mid), ('missionTitle', name + ' ' + rank),
                              ('howItWorks', ENEMY_HOW if r['kind'] == 'enemy' else BOX_HOW), ('dropsBy', MARK),
                              ('source', 'PC patch %s, level %d' % ('itemEnemyDrop + su_ItemAreaDrop' if r['kind'] == 'enemy' else 'itemObjectDrop + su_ItemAreaDrop', level))])
                    docs.append(d)
                    ed = collections.OrderedDict([('kind', r['kind']), ('from', r['enemy'] if r['kind'] == 'enemy' else str(r['boxType'])), ('item', r['item']),
                                                  ('name', r['name']), ('percent', d['percent']), ('amount', r['amount']), ('amountMax', d.get('amountMax', 0)),
                                                  ('rank', rank), ('roll', roll), ('table', r.get('table', 0)), ('by', MARK)])
                    ed_rows.append(ed)
                rows[rank] = docs
            boxes_new = [(bx['_id'], tt) for bx, tt, _ in box_set if (int(bx.get('dropTable', 0)), int(bx.get('dropType', 0))) != tt]
            result.append({'name': name, 'file': base, 'ranks': ranks, 'rows': rows, 'editor': ed_rows, 'boxes': boxes_new, 'doc': doc})
            notes['missions'] += 1
    # ---------------- out.json ----------------
    summary = collections.OrderedDict()
    for r in result:
        s = summary.setdefault(r['file'], collections.Counter())
        s['missions'] += 1
        for rank, docs in r['rows'].items():
            s['enemy rows'] += sum(d['kind'] == 'enemy' for d in docs)
            s['box rows'] += sum(d['kind'] == 'box' for d in docs)
        s['boxes given their source list/entry'] += len(r['boxes'])
    report = {'made': MARK + ' ' + datetime.datetime.now().isoformat(timespec='seconds'), 'summary': summary, 'notes': notes,
              'left_out': {'missions': dict(left), 'items the beta lacks (code: who would drop it, rank rows)': {c: dict(v) for c, v in sorted(left_items.items())}},
              'missions': [{'name': r['name'], 'ranks': r['ranks'], 'rows': r['rows'], 'boxes': r['boxes']} for r in result]}
    json.dump(report, open(out, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    print(json.dumps({'summary': summary, 'notes': notes, 'left_missions': left, 'left_items': len(left_items)}, ensure_ascii=False))
    if not write:
        return
    # ---------------- MongoDB ----------------
    bdir = opt('--backup') or os.path.join(os.path.expanduser('~'), 'psu-work', 'items', 'drops', 'backup', datetime.datetime.now().strftime('%Y%m%d-%H%M%S'))
    os.makedirs(bdir, exist_ok=True)
    json.dump(list(saved.values()), open(os.path.join(bdir, 'Missions.json'), 'w', encoding='utf-8'), ensure_ascii=False)      # the whole Missions collection as it was
    have = mg.collections(db + '-Drops')
    done = skipped = 0
    for r in result:
        name, doc = r['name'], r['doc']
        mine = doc.get('dropsBy') == MARK
        if doc.get('ownDrops') and not mine and not force:
            skipped += 1
            print('kept ' + name + ': its drops were set in the Level Editor (--force to replace them)')
            continue
        back = {'mission': doc, 'drops': {}, 'boxes': mg.find(db + '-Boxes', name)}
        for rank, _ in r['ranks']:
            lst = drop_list(name, rank)
            back['drops'][lst] = mg.find(db + '-Drops', lst) if lst in have else []
        json.dump(back, open(os.path.join(bdir, slug(name) + '.json'), 'w', encoding='utf-8'), ensure_ascii=False)
        for rank, _ in r['ranks']:
            lst = drop_list(name, rank)
            old = back['drops'][lst]
            # the server's copies of the sheets (made while ownDrops was false) and this tool's rows go; a row added by hand stays
            gone = [d['_id'] for d in old if (d.get('dropsBy') == MARK or not doc.get('ownDrops')) and not (r.get('enemy_only') and d.get('kind') != 'enemy')]
            if gone:
                mg.delete(db + '-Drops', lst, gone)
            keep = {d['_id'] for d in old} - set(gone)
            add = [d for d in r['rows'][rank] if d['_id'] not in keep]
            if add:
                mg.insert(db + '-Drops', lst, add)
        for bid, (tab, typ) in r['boxes']:
            mg.set(db + '-Boxes', name, bid, {'dropTable': tab, 'dropType': typ})
        eds = [d for d in (doc.get('drops') or []) if d.get('by') != MARK] + r['editor']
        mg.set(db + '-Missions', 'Missions', name, {'ownDrops': True, 'drops': eds, 'dropsBy': MARK})
        done += 1
    print('wrote the drops of %d missions into %s-Drops (%d kept as set by hand), backups in %s' % (done, db, skipped, bdir))


def _group_boxes(box_set):
    g = collections.defaultdict(collections.Counter)
    for bx, tt, af in box_set:
        if tt[0] < 5:
            g[tt][af] += 1
    return g


if __name__ == '__main__':
    main()
