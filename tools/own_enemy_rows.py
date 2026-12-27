"""Rows of their own in sheets/enemies.json for the enemies the beta lacks (PC, AOTI, Portable 2 Infinity), added 2026-12-23.

Each gets its own id, name, HP, ATP, EXP ... from its own Param file; what it looks like is its stand-in's EnemyLVTable row and kind. An enemy
whose AOTI files are in the game as a type of its own only needs its row / kind changed (sheets/own_types.json, below): missions name the id.

  sheets/stand_ins.json   rows {name, stand_in (an enemies.json id), why, pc_kind}: the enemies and who they look like
  sheets/own_types.json   rows {enemy, row, kind}: types of their own in the program patch; when 'on' is true they win over the stand-in
  rates.json              {"aoti": {Name: [[11 rates, atp_low], file]}, "inf": ...}, read from the Param files

An enemy in AOTI has the beta's scale. Infinity's scale is its own, so an Infinity-only enemy's rate = its rate x (the stand-in's beta rate / the
stand-in's Infinity rate), stat by stat; plain when the stand-in is not in Infinity.

usage: python -I tools/own_enemy_rows.py <rates.json> <params folder with EnemyLevelBaseParam.ynr> [write]"""
import collections, json, os, re, struct, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
AT = {'atp': (4, 1), 'dfp': (6, 2), 'ata': (8, 3), 'evp': (0xA, 4), 'luck': (0xE, 6), 'exp': (0x16, 10)}
RATES = (('hp', 0), ('atp', 1), ('dfp', 2), ('ata', 3), ('evp', 4), ('luck', 6), ('exp', 10))
MARK = 'tools/own_enemy_rows.py'


def slug(name):
    return re.sub(r'(?<=[a-z0-9])(?=[A-Z])', '-', name).lower()


def single(v):
    return struct.unpack('<f', struct.pack('<f', v))[0]


def main():
    rates = json.load(open(sys.argv[1], encoding='utf-8'))
    base = open(os.path.join(sys.argv[2], 'EnemyLevelBaseParam.ynr'), 'rb').read()
    lv1 = base[0x10 + 0x18:0x10 + 0x30]
    load = lambda n: json.load(open(os.path.join(ROOT, 'sheets', n), encoding='utf-8'), object_pairs_hook=collections.OrderedDict)
    path = os.path.join(ROOT, 'sheets', 'enemies.json')
    text = open(path, encoding='utf-8').read()
    sheet = json.loads(text, object_pairs_hook=collections.OrderedDict)
    kept = [r for r in sheet['rows'] if MARK not in r.get('source', '')]
    by_id = {r['id']: r for r in kept}
    own = load('own_types.json')
    types = {r['enemy']: r for r in own['rows']} if own.get('on') else {}
    psp = load('pspi_types.json')                                       # Portable 2 Infinity's own bodies (tools/pspi_enemies.py, added 2026-12-25): row 1000 + its kind, kind = its type in the game
    types.update({r['enemy']: {'row': r['row'], 'kind': r['type'], 'sheet': 'pspi_types'} for r in psp['rows'] if r['group'] in psp['groups']} if psp['on'] else {})
    out = []
    for s in load('stand_ins.json')['rows']:
        name, like = s['name'], by_id[s['stand_in']]
        eid = s.get('id') or slug(name)
        assert eid not in by_id and eid not in {r['id'] for r in out}, eid
        if name in rates['aoti'] and rates['aoti'][name][0]:
            r, low, src = rates['aoti'][name][0][:11], rates['aoti'][name][0][11], "AOTI 360's Param%s.ynr" % name
        elif name in rates['inf'] and rates['inf'][name][0]:
            r, low, src = rates['inf'][name][0][:11], rates['inf'][name][0][11], "Portable 2 Infinity's Param%s.unr" % name
            ref = rates['inf'].get(like['name'])
            if ref and ref[0]:
                r = [v * like[k + '_rate'] / ref[0][i] if k and ref[0][i] else v
                     for i, (v, k) in enumerate(zip(r, [{b: a for a, b in RATES}.get(i) for i in range(11)]))]
                src += " put on the beta's scale by %s" % like['name']
        else:
            print('no Param, left out:', name); continue
        t = types.get(eid)
        row = collections.OrderedDict([('id', eid), ('name', name), ('row', t['row'] if t else like['row']), ('kind', t['kind'] if t else like['kind'])])
        row['source'] = "EnemyLevelBaseParam.ynr level 1 x %s; %s. element: none (its spawns choose it) (%s, 2026-12-23)" % (
            src, 'a type of its own (sheets/%s.json)' % t.get('sheet', 'own_types') if t else 'looks like %s: %s' % (like['name'], s['why']), MARK)
        row['hp'] = max(1, int(single(struct.unpack('>i', lv1[:4])[0] * single(r[0]))))
        for k, (a, i) in AT.items():
            row[k] = int(single(struct.unpack('>h', lv1[a:a + 2])[0] * single(r[i])))
        row['atp_low'] = round(min(1.0, low), 3) if 0.05 < low else like['atp_low']
        for k, i in RATES:
            row[k + '_rate'] = round(r[i], 4)
        row['element'], row['element_percent'] = 'none', 0
        out.append(row)
    sheet['rows'] = kept + out
    print('%d rows kept, %d of their own (%d as own types)' % (len(kept), len(out), sum(r['id'] in types for r in out)))
    if 'write' in sys.argv[3:]:
        line = text.split('\n')[1]
        open(path, 'w', encoding='utf-8', newline='\n').write(json.dumps(sheet, indent=len(line) - len(line.lstrip(' ')), ensure_ascii=False) + '\n')
        print('written')


if __name__ == '__main__':
    main()
