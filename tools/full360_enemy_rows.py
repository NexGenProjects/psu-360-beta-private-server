"""The enemies the Xbox 360 full game's missions use, as sheets/enemies.json rows (added 2026-12-21: 'import everything you are allowed to touch
enemy hits now'). The same maths as tools/enemy_stats.py: level 1 stats = EnemyLevelBaseParam.ynr's level row x the first rate table of the
enemy's Param<name>.ynr, cut to whole numbers. Only rows the sheet does not have yet (by EnemyLVTable row) are added; the others stay as they are.

usage: python -I tools/full360_enemy_rows.py <quests360.json> <params folder> [write] [also=<row>[,<row>...]]
  also: LV table rows to add though no full-game mission uses them (added 2026-12-22: the beta enemies the PC Clementine patch's Mission
        Packs use, such as row 6 Jaggo Amure, which pc_enemy_rows.json then names as their stand_in)
  params folder: Param*.ynr pulled from the beta's su_*.nbl archives with found.json {name: {archive, pos}} (~/psu-work/full360/findparams.py)
Kind = the name's index in the game's enemy name list (EnemyText_AE: the LV table's name index; Pannon 4, Delsaban 16, as the sheet's rows).
A row that names more than one enemy (by level) takes its first, as the sheet's Gohmon / Olgohmon do.
"""
import collections, json, os, re, struct, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEET = os.path.join(ROOT, 'sheets', 'enemies.json')
ROW_SIZE, FIRST_ROW, LEVEL = 0x18, 0x10, 1
HP, ATP, DFP, ATA, EVP, LUCK, EXP = 0, 1, 2, 3, 4, 6, 10
ATP_AT, DFP_AT, ATA_AT, EVP_AT, LUCK_AT, EXP_AT, LOW_AT = 4, 6, 8, 0xA, 0xE, 0x16, 0x44


def single(v):
    return struct.unpack('<f', struct.pack('<f', v))[0]


def slug(name):
    return re.sub(r'(?<=[a-z0-9])(?=[A-Z])', '-', name).lower()


def main():
    quests, params = sys.argv[1], sys.argv[2]
    write = 'write' in sys.argv[3:]
    also = {int(x) for a in sys.argv[3:] if a.startswith('also=') for x in a[5:].split(',') if x}
    found = json.load(open(os.path.join(params, 'found.json')))
    base = open(os.path.join(params, 'EnemyLevelBaseParam.ynr'), 'rb').read()
    row = base[FIRST_ROW + LEVEL * ROW_SIZE:FIRST_ROW + (LEVEL + 1) * ROW_SIZE]

    def stat(at, rate):
        return int(single(struct.unpack('>h', row[at:at + 2])[0] * rate))

    def make(name):
        f = found[name]
        d = open(os.path.join(params, 'Param%s.ynr' % name), 'rb').read()
        root = struct.unpack('>I', d[8:12])[0]
        at = struct.unpack('>I', d[root:root + 4])[0] - f['pos']
        r = struct.unpack('>11f', d[at:at + 44])
        out = collections.OrderedDict()
        out['hp'] = max(1, int(single(struct.unpack('>i', row[:4])[0] * r[HP])))
        for k, a, i in (('atp', ATP_AT, ATP), ('dfp', DFP_AT, DFP), ('ata', ATA_AT, ATA), ('evp', EVP_AT, EVP), ('luck', LUCK_AT, LUCK), ('exp', EXP_AT, EXP)):
            out[k] = stat(a, r[i])
        out['atp_low'] = round(min(1.0, struct.unpack('>f', d[at + LOW_AT:at + LOW_AT + 4])[0]), 3)
        for col, i in (('hp_rate', HP), ('atp_rate', ATP), ('dfp_rate', DFP), ('ata_rate', ATA), ('evp_rate', EVP), ('luck_rate', LUCK), ('exp_rate', EXP)):
            out[col] = round(r[i], 6)
        return out

    text = open(SHEET, encoding='utf-8').read()
    sheet = json.loads(text, object_pairs_hook=collections.OrderedDict)
    cols = sheet['columns']
    # the check: the maths gives the sheet's own numbers for an enemy it has
    for r in sheet['rows']:
        if r['name'] in found and r['id'] in ('pannon', 'vahra', 'goshin'):
            got = make(r['name'])
            assert (got['hp'], got['atp'], got['dfp']) == (r['hp'], r['atp'], r['dfp']), (r['id'], dict(got))
    q = json.load(open(quests, encoding='utf-8'))
    lv = {int(k): v for k, v in q['enemy_rows'].items()}
    used = collections.Counter()
    for m in q['quests']:
        for b in m['blocks']:
            for v in b['variants'].values():
                for g in v.get('enemies', []):
                    for w in g['waves']:
                        for e in w['enemies']:
                            used[e['row']] += 1
    have_rows = {r['row'] for r in sheet['rows']}
    have_ids = {r['id'] for r in sheet['rows']}
    added, missing = [], []
    for lvrow in sorted(set(used) | also):
        if lvrow in have_rows or not lv.get(lvrow):
            continue
        first = lv[lvrow][0]
        name = first['name']
        if name not in found:
            missing.append((lvrow, name)); continue
        r = collections.OrderedDict([('id', slug(name)), ('name', name), ('row', lvrow), ('kind', first['name_index'])])
        if r['id'] in have_ids:
            r['id'] = r['id'] + '-' + str(lvrow)
        r.update(make(name))
        r['element'] = 'none'
        r['element_percent'] = 0
        later = ', '.join('%s from level %d' % (x['name'], x['levels'][0]) for x in lv[lvrow][1:])
        r['source'] = ("request 2026-12-22: 'keep importing' (the PC Clementine patch's Mission Packs; the beta has this enemy, its files and its "
                       "LV table row; no full-game mission uses it). EnemyLevelBaseParam.ynr level 1 x Param%s.ynr rates (%s pos 0x%X); EnemyText_AE "
                       "kind %d; EnemyLVTable row %d%s. element: none (not in the game's files)"
                       % (name, found[name]['archive'], found[name]['pos'], r['kind'], lvrow, ' (' + later + ')' if later else '')) if lvrow not in used else ("request 2026-12-21: 'import everything you are allowed to touch enemy hits now' (the Xbox 360 full game's missions, %d uses). "
                       "EnemyLevelBaseParam.ynr level 1 x Param%s.ynr rates (%s pos 0x%X); EnemyText_AE kind %d; EnemyLVTable row %d%s. element: none (not in the game's files)"
                       % (used[lvrow], name, found[name]['archive'], found[name]['pos'], r['kind'], lvrow, ' (' + later + ')' if later else ''))
        added.append(r)
        have_ids.add(r['id'])
    for r in added:
        print(r['id'], r['row'], r['kind'], r['hp'], r['atp'], r['dfp'], r['exp'])
    print('added', len(added), 'missing', missing)
    if write:
        for r in added:
            sheet['rows'].append(collections.OrderedDict((c, r[c]) for c in cols))
        ind = len(text.split('\n')[1]) - len(text.split('\n')[1].lstrip(' '))
        open(SHEET, 'w', encoding='utf-8', newline='\n').write(json.dumps(sheet, indent=ind, ensure_ascii=False) + '\n')
        print('written')


if __name__ == '__main__':
    main()
