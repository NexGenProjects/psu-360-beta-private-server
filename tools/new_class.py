"""Braver, the type of sheets/new_class.json (job 15; added 2026-12-26): what its other sheets and the game's own files need. Dev tool, never shipped.

usage: python -X utf8 tools/new_class.py sheets                                    its rows in class_stats.json and class_levels.json (then tools/gen.py)
       python -X utf8 tools/new_class.py check [--data <DATA folder>]              reads the files back; exit 1 when something is missing
       python -X utf8 tools/new_class.py go    [--data <DATA folder>] [--dry]      writes FILES; again changes nothing
       python -X utf8 tools/new_class.py undo  [--data <DATA folder>] [--dry]      takes out only what go put in

The game files (all changed as they are found, so what other tools put in stays):
 - ga_Text_AE/F/G.nbl PlayerText group 0: line 52 ('no data' in the beta) = its name, line 84 (one past the end; AOTI's five types have 79 to 83)
   = its description. The game reads 37 + job for the name everywhere and, by game_patch classes-aoti-desc-code, 69 + job for the description.
 - ga_ItemParam.nbl itemShieldParam: a line shield all 15 types can wear (class mask 7FFF, row +0x16) gets bit 15 too (FFFF), or the game refuses it
   (823E24E0 for a type 2 item, 823D8968 without the item's own row: 823E2E40 reads this table). Weapon masks (row +0x10) are left alone.
 - ga_PlyCommon.nbl and ga_tbl.nbl PlyLevelParamData: class table 15, all 100 in every file of Sega's, gets rates() (tools/aoti_levels.py write).

Its numbers: Portable 2 Infinity's own Braver against its own Hunter (tools/braver_infinity.json), laid over our Hunter: at each of our 30 type levels
rate = our Hunter's rate x Infinity's Braver / Infinity's Hunter, both at the same place between the first and the last of Infinity's 50 type levels.
Infinity has no stamina and no luck: the Hunter's stay. Race rates: the Hunter's."""
import json, os, shutil, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
SHEETS = os.path.join(ROOT, 'sheets')
if '--data' in sys.argv and __name__ == '__main__':
    os.environ['PSU_DATA'] = os.path.abspath(sys.argv[sys.argv.index('--data') + 1])      # pc_items and aoti_levels follow it
sys.path.insert(0, HERE)
JOB, HUNTER, LEVELS, INFINITY_LEVELS = 15, 0, 30, 50
NAME_LINE, TEXT_LINE = 37 + JOB, 69 + JOB
NOTHING, FOR_ALL, WITH_IT = 'no data', 0x7FFF, 0xFFFF
STAT_FROM = ('atp', 'dfp', 'ata', 'evp', None, None, 'tp', 'mst')      # our stat order: ATP, DFP, ATA, EVP, STA, luck, TP, MST
load = lambda name: json.load(open(os.path.join(SHEETS, name), encoding='utf-8'))


def setting(name):
    return next(r['value'] for r in load('new_class.json')['rows'] if r['id'] == name)


def rates(hunter):
    """Class table 15's 30 rows from our Hunter's 30 ({points, hp_rate, stat_rates, race_rates})."""
    d = json.load(open(os.path.join(HERE, 'braver_infinity.json'), encoding='utf-8'))

    def at(who, column, level):      # Infinity's rate at our type level's place among its 50
        i, x = d['columns'].index(column), (level - 1) * (INFINITY_LEVELS - 1) / (LEVELS - 1)
        low = min(int(x), INFINITY_LEVELS - 2)
        a, b = d[who][low][i], d[who][low + 1][i]
        return a + (b - a) * (x - low)
    rows = []
    for level, h in enumerate(hunter, 1):
        of = lambda column, rate: rate if column is None else int(rate * at('braver', column, level) / at('hunter', column, level) + 0.5)
        rows.append({'class_level': level, 'hp_rate': of('hp', h['hp_rate']), 'stat_rates': [of(c, r) for c, r in zip(STAT_FROM, h['stat_rates'])], 'race_rates': list(h['race_rates'])})
    return rows


def type_rates(jobs):
    """aoti_levels.type_rates' entry for job 15, or nothing with undo under way."""
    return {} if UNDO else {JOB: rates(jobs[HUNTER])}


UNDO = False


# ---- sheets

def sheets():
    import aoti_levels
    aoti_levels.sheets()
    stats, classes = load('class_stats.json'), load('class_levels.json')['rows']
    first = {(r['race'], r['sex']): r for r in load('levels.json')['rows'] if r['level'] == 1}
    row = next(r for r in classes if r['job'] == JOB and r['class_level'] == 1)
    races, sexes = ('human', 'newman', 'cast', 'beast'), ('male', 'female')
    rows = [r for r in stats['rows'] if r['job'] != JOB]
    for race in range(4):
        for sex in range(2):
            like, base, rr = next(r for r in rows if (r['race'], r['sex'], r['job']) == (race, sex, HUNTER)), first[race, sex], row['race_rates'][race]
            rows.append({'id': '%s-%s-%s' % (races[race], sexes[sex], setting('name').lower()), 'race': race, 'sex': sex, 'job': JOB, 'variant': like['variant'],
                         'hp': base['hp'] * row['hp_rate'] * rr // 10000, 'stats': [v * r * rr // 10000 for v, r in zip(base['stats'], row['stat_rates'])],
                         'source': 'PlyLevelParamData.ynr level 1 x class level 1 of class_levels.json (job 15), worked out as 823DE670 does; the server takes class_levels\' row at every type level '
                                   '(BagFile.NumbersOf). The rates: tools/new_class.py. Added 2026-12-26',
                         'hp_rate': row['hp_rate'], 'stat_rates': row['stat_rates'], 'race_rate': rr})
    stats['rows'] = rows
    text = json.dumps(stats, indent=2, ensure_ascii=False)
    with open(os.path.join(SHEETS, 'class_stats.json'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(text + '\n')
    print('class_stats.json: 8 rows of job %d' % JOB)


# ---- the game's files

def texts():
    """{lang: {line: text}}"""
    says = setting('description')
    return {l: {NAME_LINE: setting('name'), TEXT_LINE: says[l]} for l in ('AE', 'F', 'G')}


def shields(files, was, to):
    """The line shield masks that are `was` in ga_ItemParam: set to `to`. Returns how many."""
    f, n = next(x for x in files if x.name.startswith('itemShieldParam_')), 0
    r = f.root()
    for i in range(f.u32(r)):
        at = f.u32(r + 4) + i * 0x18 + 0x16
        if f.u16(at) == was:
            f.set16(at, to); n += 1
    return n


def changes(P):
    """{file name: new bytes} of the text files and ga_ItemParam, and what was done in words."""
    out, said = {}, []
    for lang, lines in texts().items():
        pack = P.lang_text(lang)
        files = P.read_nbl(os.path.join(P.DATA, pack))
        f = next(x for x in files if x.name == 'PlayerText_%s.bin' % lang)
        g = P.text_groups(bytes(f.d))
        if len(g[0]) < TEXT_LINE:
            raise SystemExit("%s: PlayerText has %d lines; AOTI's five types' come first (tools/pc_items.py apply)" % (pack, len(g[0])))
        want = list(g[0])
        if UNDO:
            want[NAME_LINE] = NOTHING
            if len(want) == TEXT_LINE + 1:
                want.pop()
        else:
            want[NAME_LINE] = lines[NAME_LINE]
            want[TEXT_LINE:TEXT_LINE + 1] = [lines[TEXT_LINE]]
        if want != g[0]:
            g[0] = want
            f.d = P.text_write(bytes(f.d), g)
            f.d[0:4] = struct.pack('<I', len(f.d))      # the file's +0 is its size (pc_items.text_lines_apply)
            out[pack] = P.pack_nbl(files)
            said.append('%s: lines %d and %d' % (pack, NAME_LINE, TEXT_LINE))
    files = P.read_nbl(os.path.join(P.DATA, P.PARAM))
    n = shields(files, WITH_IT, FOR_ALL) if UNDO or not setting('line_shields') else shields(files, FOR_ALL, WITH_IT)
    if n:
        out[P.PARAM] = P.pack_nbl(files)
        said.append('%s: %d line shields' % (P.PARAM, n))
    return out, said


def write(dry):
    import aoti_levels, pack_check, pc_items as P, room_ticket as T
    real = T.real(P.DATA)
    if real and not dry and P.game_running():
        raise SystemExit('close the game first (it reads these files when it starts)')
    with T.Lock(real and not dry):
        out, said = changes(P)
        bad = [m for n in out for m in pack_check.problems(out[n])]
        if bad:
            raise SystemExit('a pack the game could not load would come out; nothing written:\n  ' + '\n  '.join(bad))
        if not dry:
            for n, b in out.items():
                P.backup(n)
                T.write(P.DATA, n, b, open(os.path.join(P.DATA, n), 'rb').read())
    print(('(dry run) ' if dry else '') + ('; '.join(said) or 'texts and line shields: as wanted already'))
    if dry:
        print('(dry run) ' + ('; '.join(aoti_levels.problems()) or 'both level packs as wanted already'))
    else:
        aoti_levels.write()


def check():
    import aoti_levels, pc_items as P
    bad = ['%s wants writing' % n for n in changes(P)[0]] + aoti_levels.problems()
    print('\n'.join(bad) or 'the game files hold %s (PlayerText lines %d and %d, line shields, class table %d)' % (setting('name'), NAME_LINE, TEXT_LINE, JOB))
    return 1 if bad else 0


if __name__ == '__main__':
    sys.modules['new_class'] = sys.modules['__main__']      # aoti_levels imports this very module: one UNDO
    cmd = sys.argv[1] if len(sys.argv) > 1 else ''
    if cmd == 'sheets':
        sheets()
    elif cmd == 'check':
        sys.exit(check())
    elif cmd in ('go', 'undo'):
        UNDO = cmd == 'undo'
        write('--dry' in sys.argv)
    else:
        print(__doc__)
