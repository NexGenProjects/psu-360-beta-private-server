"""PSU AOTI's character levels and class levels for the beta (added 2026-12-22: 'converting everything to aoti'). Dev tool, never shipped.

Both games keep their levels in PlyLevelParamData.ynr (the same file in ga_PlyCommon.nbl and ga_tbl.nbl). Root {u16 16 classes, class levels,
8 race/sex, 200 levels, 4, 48; ptr class tables, ptr level tables, p2..p6}. Level tables: race * 2 + sex, row level - 1 of 0x18 {u32 total exp,
u16 hp, 0, 8 u16 stats}. Class tables: row class level - 1 of 0x10 {u16 total mission points, u8 hp rate, 0, 8 stat rates, 4 race rates}.
 - the beta: 10 class levels; level rows 101-200 are zero, so 823DE340 answers 100000000 for level 101 and nobody passes 100 (the program's own
   clamps, 823D55D0, 823DC818, 823DE364, 8231A598, are all 200).
 - AOTI (its 360 package; the PC patch's .xnr has the same numbers): 30 class levels (points 0 ... 10000), 200 levels (level 200 at 83227800
   exp); levels 1-100 as the beta's but Newman level 100 MST (234 -> 233); Force class levels 1-10 luck rate 100 -> 120, Protranser 44 -> 200.
The program reads class levels past 10 only through three clamps to 10 (823E482C, 823D668C, 823D78C4): game_patch.json rows levels-aoti-*.
 - AOTI's five new types (jobs 10-14, Acrofighter .. Masterforce; added 2026-12-22): every file (beta, AOTI 360, PC patch) has all-100 rates
   for them, the game's 'no data' rows (the types were online only: the servers gave their numbers). Their rates come from TYPE_RATES
   (~/psu-work/items/classes/aoti_type_rates.json, made by classes/finish/make_rates.py from re-psupedia's type pages): hp, stat and race
   rates of their class rows, points kept, under 'aoti' only ('beta' writes the beta's own file).

What it does:
  sheets  levels.json and class_levels.json from the two files: AOTI's rows with in_beta (and beta when the beta's numbers differ).
          Keeps level_rules and aoti_level_cap; levels.json level_rules ('aoti' / 'beta') picks the set for the server, gen and this tool.
  write   PlyLevelParamData.ynr in both packs as level_rules says: 'aoti' = AOTI's file with the beta's p3-p6 kept (not level data: p3 4
          rows of 21 bytes; p4/p5 the ratio tables of 823D69A8/823D6930, which move a 0-10000 gauge at character +0xA8; p6 48 rows the beta
          reads as 3 bytes (8224CD40), AOTI's are 4), 'beta' = the beta's own file. First copies in
          DATA/Item Manager backup, and a copy of what it replaces in ~/psu-work/items/levels/backup/<time>/. Idempotent.
  check   both packs hold the file level_rules asks for.

usage: python -I tools/aoti_levels.py sheets|write|check"""
import json, os, shutil, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, HERE)
import nbl
import pc_items as P

HOME = os.path.expanduser('~').replace('\\', '/')
AOTI = HOME + '/psu-work/full360/research/aoti/files'      # the AOTI 360 package's files (tools/stfs.py extract)
sys.path.insert(0, HOME + '/psu-work/items/clothes')        # nblio: keyed NMLB writes (as tools/aoti_arts.py)
PARTS_LOCK = HOME + '/psu-work/items/parts.lock'             # held by whoever writes ga_tbl.nbl
MY_BACKUP = HOME + '/psu-work/items/levels/backup'
SHEETS = os.path.join(ROOT, 'sheets')
NAME = 'PlyLevelParamData.ynr'
PACKS = ('ga_PlyCommon.nbl', 'ga_tbl.nbl')
JOBS, TABLES, LEVELS = 16, 8, 200
LEVEL_ROW, CLASS_ROW = 0x18, 0x10
KEEP_BETA = (3, 4, 5, 6)          # root pointers whose data stay the beta's
TYPE_RATES = HOME + '/psu-work/items/classes/aoti_type_rates.json'      # added 2026-12-22: jobs 10-14's rates (see the header)
u32 = lambda b, o: struct.unpack('>I', b[o:o + 4])[0]


def pack_files(d):
    """{name: (bytes with file-relative pointers, pointer offsets)} of a pack."""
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


def change_files(d, newfiles):
    """The pack with some files replaced, keyed and PRS as before, its pictures kept (tools/aoti_arts.py change_files)."""
    import nblio
    p = nblio.read(d)
    nblio.relayout(p, newfiles)
    comp = nblio.prs_pack_many([p['body']])[0]
    w = nblio.write_keyed(p, comp, p['key'], [nblio.Be(d, 0x20 + 4 * i) for i in range(4)])
    return w + d[p['end']:]


def decode(b):
    """{'head': 6 numbers, 'ptrs': 7 offsets, 'jobs': [16 x [rows]], 'tables': [8 x [200 rows]], 'parts': {k: (start, end)}}"""
    root = u32(b, 8)
    head = struct.unpack('>6H', b[root:root + 12])
    ptrs = [u32(b, root + 12 + 4 * k) for k in range(7)]
    jobs_at = [u32(b, ptrs[0] + 4 * j) for j in range(JOBS)]
    tabs_at = [u32(b, ptrs[1] + 4 * t) for t in range(TABLES)]
    jobs = []
    for at in jobs_at:
        rows = []
        for lv in range(head[1]):
            r = b[at + lv * CLASS_ROW:at + (lv + 1) * CLASS_ROW]
            rows.append({'points': struct.unpack('>H', r[0:2])[0], 'hp_rate': r[2], 'stat_rates': list(r[4:12]), 'race_rates': list(r[12:16])})
        jobs.append(rows)
    tables = []
    for at in tabs_at:
        rows = []
        for lv in range(LEVELS):
            r = b[at + lv * LEVEL_ROW:at + (lv + 1) * LEVEL_ROW]
            exp, hp = struct.unpack('>IH', r[0:6])
            rows.append({'exp': exp, 'hp': hp, 'stats': list(struct.unpack('>8H', r[8:24]))})
        tables.append(rows)
    marks = sorted(set(ptrs + jobs_at + tabs_at + [root]))
    parts = {k: (ptrs[k], next(m for m in marks if m > ptrs[k])) for k in range(2, 7)}
    return {'head': head, 'ptrs': ptrs, 'jobs': jobs, 'tables': tables, 'parts': parts}


def beta_file():
    """The beta's own PlyLevelParamData.ynr: from the first copy of ga_PlyCommon.nbl (DATA/Item Manager backup), else the pack itself."""
    return pack_files(open(P.original(PACKS[0]), 'rb').read())[NAME]


def aoti_file():
    return pack_files(open(os.path.join(AOTI, PACKS[0]), 'rb').read())[NAME]


def hybrid():
    """AOTI's file with the beta's p3-p6 in its places (zero after the beta's bytes)."""
    (ab, aps), (bb, bps) = aoti_file(), beta_file()
    a, b = decode(ab), decode(bb)
    if b['head'][1] != 10 or a['head'][1] != 30 or len(aps) != len(bps):
        raise SystemExit('PlyLevelParamData: not the beta / AOTI layout expected (class levels %d / %d)' % (b['head'][1], a['head'][1]))
    out = bytearray(ab)
    for k in KEEP_BETA:
        (s, e), (bs, be) = a['parts'][k], b['parts'][k]
        if be - bs > e - s:
            raise SystemExit('PlyLevelParamData p%d: the beta\'s %d bytes do not fit AOTI\'s %d' % (k, be - bs, e - s))
        out[s:e] = bb[bs:be] + bytes((e - s) - (be - bs))
    for job, rows in type_rates().items():      # added 2026-12-22: AOTI's five new types' rates over the file's all-100 rows
        at = u32(out, a['ptrs'][0] + 4 * job)
        for r in rows:
            o = at + (r['class_level'] - 1) * CLASS_ROW
            out[o + 2] = r['hp_rate']
            out[o + 4:o + 12] = bytes(r['stat_rates'])
            out[o + 12:o + 16] = bytes(r['race_rates'])
    return bytes(out), aps


def typed_source(job, level):
    """Where a TYPE_RATES row's numbers came from (added 2026-12-22)."""
    j = json.load(open(TYPE_RATES, encoding='utf-8'))['jobs'][str(job)]
    if level > 20:
        return "re-psupedia %s type level 20's (its tables stop at 20)" % j['name']
    guessed = sorted(k for k, v in j.get('interpolated', {}).items() if level in v)
    return 're-psupedia %s type level %d' % (j['name'], level) + (' (%s: "--" there, linear between its known levels)' % ', '.join(guessed) if guessed else '')


def type_rates():
    """{job: [rows]} from TYPE_RATES (added 2026-12-22); only jobs whose AOTI rows are still all 100, so the file's own numbers always win."""
    if not os.path.exists(TYPE_RATES):
        return {}
    a = decode(aoti_file()[0])
    out = {}
    for job, j in json.load(open(TYPE_RATES, encoding='utf-8'))['jobs'].items():
        job = int(job)
        rows = a['jobs'][job]
        if any(r['hp_rate'] != 100 or set(r['stat_rates']) != {100} or set(r['race_rates']) != {100} for r in rows):
            continue
        if [r['class_level'] for r in j['rows']] != list(range(1, len(rows) + 1)) or not all(
                0 < v < 256 for r in j['rows'] for v in [r['hp_rate']] + r['stat_rates'] + r['race_rates']):
            raise SystemExit('%s: job %d needs class levels 1-%d, every rate a byte' % (TYPE_RATES, job, len(rows)))
        out[job] = j['rows']
    return out


def rules():
    sheet = json.load(open(os.path.join(SHEETS, 'levels.json'), encoding='utf-8'))
    r = sheet.get('level_rules', 'beta')
    if r not in ('aoti', 'beta'):
        raise SystemExit('levels.json level_rules: aoti or beta, not %r' % r)
    return r


def wanted():
    return hybrid() if rules() == 'aoti' else beta_file()


# ---- sheets

LEVELS_ABOUT = ("The game's level table, one row per race, sex and level. exp: the total XP that reaches this level. hp and stats before class and "
                "race rates (class_levels.json). Rows are PSU AOTI's 200 levels (PlyLevelParamData.ynr of the AOTI 360 package; the PC patch's has "
                "the same numbers). in_beta: the beta's table has the level (1-100; its rows 101-200 are zero); beta: the beta's numbers where they "
                "differ (Newman level 100). level_rules (added 2026-12-22) picks the set for the server (gen: Zones.Levels, Zones.ClassLevels, "
                "LevelCap, ClassLevelCap), for tools/aoti_levels.py write (the client's PlyLevelParamData.ynr in ga_PlyCommon.nbl and ga_tbl.nbl) and "
                "for gen's game patch (rows levels-aoti-* only under 'aoti'): 'aoti' = AOTI's levels up to aoti_level_cap (200 at most: the "
                "program clamps levels to 200) and 30 class levels; 'beta' = the beta's 100 levels and 10 class levels. After a change: "
                "tools/aoti_levels.py write, preflight, gen, build. A saved character keeps its level and XP under either set: past the cap it "
                "plays, shows and gains as the cap (its own numbers stay saved and come back under a higher cap); XP past its level's next "
                "level gives that level at the next XP; a level is never lowered.")
CLASS_ABOUT = ("The game's class levels: one row per class and class level. points: the class's total mission points that reach this level. hp_rate, "
               "stat_rates (ATP, DFP, ATA, EVP, STA, luck, TP, MST) and race_rates (human, newman, cast, beast) replace class level 1's in class_stats "
               "as the class levels up. Rows are PSU AOTI's 30 class levels for all 16 job numbers (PlyLevelParamData.ynr of the AOTI 360 "
               "package; jobs 10-15 have all rates 100 there: jobs 10-14's are re-psupedia's type tables instead, ~/psu-work/items/classes/"
               "aoti_type_rates.json, added 2026-12-22; job 15 keeps the 100s). in_beta: the beta has the class level (1-10); beta: the beta's numbers where they "
               "differ (Force and Protranser luck rates). levels.json level_rules picks AOTI's 30 or the beta's 10 (added 2026-12-22). Mission "
               "points are never taken away: under the beta's set a class past 2250 points stays at class level 10 and keeps them. "
               "Generated into Zones.ClassLevels.")


def sheets():
    (ab, _), (bb, _) = hybrid(), beta_file()      # hybrid (added 2026-12-22): AOTI's rows with jobs 10-14's TYPE_RATES; its levels are AOTI's file's
    a, b = decode(ab), decode(bb)
    typed = type_rates()
    path = os.path.join(SHEETS, 'levels.json')
    old = json.load(open(path, encoding='utf-8'))
    level_rules, cap = old.get('level_rules', 'aoti'), old.get('aoti_level_cap', LEVELS)
    rows = []
    for key in range(TABLES):
        for lv in range(LEVELS):
            r, br = a['tables'][key][lv], b['tables'][key][lv]
            in_beta = br['exp'] > 0 or lv == 0
            row = {'id': 'r%d-s%d-l%d' % (key // 2, key % 2, lv + 1), 'race': key // 2, 'sex': key % 2, 'level': lv + 1,
                   'exp': r['exp'], 'hp': r['hp'], 'stats': r['stats'], 'in_beta': in_beta}
            if in_beta and br != r:
                row['beta'] = br
            rows.append(row)
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump({'sheet': 'levels', 'about': LEVELS_ABOUT, 'level_rules': level_rules, 'aoti_level_cap': cap,
                   'columns': ['id', 'race', 'sex', 'level', 'exp', 'hp', 'stats', 'in_beta'], 'rows': rows}, f, indent=0, ensure_ascii=False)
        f.write('\n')
    crows = []
    for job in range(JOBS):
        for lv in range(a['head'][1]):
            r = a['jobs'][job][lv]
            row = {'id': 'job%d-cl%d' % (job, lv + 1), 'job': job, 'class_level': lv + 1, 'points': r['points'], 'hp_rate': r['hp_rate'],
                   'stat_rates': r['stat_rates'], 'race_rates': r['race_rates'], 'in_beta': lv < b['head'][1]}
            if lv < b['head'][1] and b['jobs'][job][lv] != r:
                row['beta'] = b['jobs'][job][lv]
            row['source'] = ('AOTI PlyLevelParamData.ynr class table %d row %d' % (job, lv) if job not in typed else      # added 2026-12-22
                             'points: AOTI PlyLevelParamData.ynr class table %d row %d; rates: %s (aoti_type_rates.json)' % (job, lv, typed_source(job, lv + 1))) + (
                ' (beta: its own row %d)' % lv if 'beta' in row else '')
            crows.append(row)
    with open(os.path.join(SHEETS, 'class_levels.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump({'sheet': 'class_levels', 'about': CLASS_ABOUT,
                   'columns': ['id', 'job', 'class_level', 'points', 'hp_rate', 'stat_rates', 'race_rates', 'in_beta', 'source'], 'rows': crows},
                  f, indent=0, ensure_ascii=False)
        f.write('\n')
    print('%d level rows (%d in the beta, %d with the beta\'s own numbers), %d class level rows (%d in the beta, %d with the beta\'s own numbers)' % (
        len(rows), sum(r['in_beta'] for r in rows), sum('beta' in r for r in rows), len(crows), sum(r['in_beta'] for r in crows),
        sum('beta' in r for r in crows)))


# ---- the packs

def write():
    if P.game_running():
        raise SystemExit('close the game first')
    want, ptrs = wanted()
    stamp = time.strftime('%Y%m%d-%H%M%S')
    report = []
    while True:
        try:
            os.mkdir(PARTS_LOCK)       # one lock for both packs: ga_PlyCommon.nbl's other writers (aoti_arts, whip_moves) also write ga_tbl.nbl
            open(os.path.join(PARTS_LOCK, 'who'), 'w').write('aoti levels (tools/aoti_levels.py)')
            break
        except FileExistsError:
            print('waiting for', PARTS_LOCK, flush=True)
            time.sleep(20)
    try:
        for pack in PACKS:
            path = os.path.join(P.DATA, pack)
            d = open(path, 'rb').read()
            have = pack_files(d).get(NAME)
            if have is None:
                raise SystemExit('%s has no %s' % (pack, NAME))
            if have[0] == want and sorted(have[1]) == sorted(ptrs):
                report.append('%s: already %s' % (pack, rules()))
                continue
            P.backup(pack)
            os.makedirs(os.path.join(MY_BACKUP, stamp), exist_ok=True)
            shutil.copy2(path, os.path.join(MY_BACKUP, stamp, pack))
            new = change_files(d, {NAME: (want, ptrs)})
            back = pack_files(new)
            old = pack_files(d)
            if back[NAME][0] != want or any(back[n] != old[n] for n in old if n != NAME) or set(back) != set(old):
                raise SystemExit('%s: the rebuilt pack does not read back as wanted; nothing written' % pack)
            if open(path, 'rb').read() != d:
                raise SystemExit('%s changed while it was being rebuilt; nothing written, run write again' % pack)
            open(path + '.new', 'wb').write(new)
            os.replace(path + '.new', path)
            if open(path, 'rb').read() != new:
                raise SystemExit('%s: read back differs' % pack)
            report.append('%s: %s written (%d -> %d bytes), the other %d files unchanged' % (pack, rules(), len(have[0]), len(want), len(old) - 1))
    finally:
        shutil.rmtree(PARTS_LOCK, ignore_errors=True)
    print('\n'.join(report))


def problems(data=None):
    """What differs between the packs and level_rules (a list of messages; empty when they agree)."""
    data = data or P.DATA
    want, _ = wanted()
    out = []
    for pack in PACKS:
        path = os.path.join(data, pack)
        if not os.path.exists(path):
            out.append('%s: missing' % pack)
            continue
        have = pack_files(open(path, 'rb').read()).get(NAME)
        if not have or have[0] != want:
            h = decode(have[0])['head'][1] if have else 0
            out.append('%s: %s holds %d class levels, not the %s set (tools/aoti_levels.py write)' % (pack, NAME, h, rules()))
    return out


if __name__ == '__main__':
    cmd = sys.argv[1] if len(sys.argv) > 1 else ''
    if cmd == 'sheets':
        sheets()
    elif cmd == 'write':
        write()
    elif cmd == 'check':
        bad = problems()
        print('\n'.join(bad) or 'both packs hold the %s levels' % rules())
        sys.exit(1 if bad else 0)
    else:
        print(__doc__)
