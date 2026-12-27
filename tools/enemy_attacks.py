"""sheets/enemy_attacks.json: every attack of every creature type, as Sega's own server reads it (added 2026-12-26: "Yes, all attacks").

usage: python -X utf8 tools/enemy_attacks.py <DATA folder of the patched game> <folder of the beta's Param files with found.json> <types.json of our own types>

Read only on the game's files. A hit (C2S 0E00, +0x14) names the attack by its number in the creature's Param file; 823AD088 takes that attack's row:
  Param root +8 -> {.., .., rows of 0x14, rows of 0x38}: rows of 0x14 = {u32 flags, u32 ailments, u8 level, ..}; rows of 0x38 = 14 multipliers, of which
  +0x04 ATP, +0x0C ATA, +0x1C TP. The first list of the root holds the creature's own rates (+0x04 ATP, +0x1C TP) as in tools/enemy_stats.py.
A number from 0x80000000 up is a technic: bits 16-23 its place in the 60 (ten a file, itemTechParam_01 to _06, from 1), bits 25-30 the level the creature casts
it at; 823E1340 and 823E0B00 make the attack from that file's row (823ABAC8 its reaction, 823ABB20 and 8203B280 its ailment).
One row of the sheet = one creature type (kind, the number the game knows it by: enemy_forms.json). server/Data/EnemyHits.cs plays by it."""
import collections, importlib.util, json, os, re, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
OWN = {}      # Portable 2 Infinity's types, from 136 on: tools/pspi_rows.py


def attacks(d, pos, end=None):
    """[(flags, ailments, level, ATP, ATA, TP)] and the creature's own ATP and TP rates, of one Param file at its place in its archive"""
    u = lambda o: struct.unpack_from('>I', d, o)[0]
    root = u(8)
    rates = u(u(8)) - pos
    c = u(root + 8) - pos
    g, m = u(c + 8) - pos, u(c + 12) - pos
    count = (m - g) // 0x14
    assert 0 < count < 64 and m > g and m + 0x38 * count <= len(d), 'attack rows'
    out = []
    for i in range(count):
        flags, ail = u(g + 0x14 * i), u(g + 0x14 * i + 4)
        x = struct.unpack_from('>14f', d, m + 0x38 * i)
        assert all(0 <= v <= 20 for v in x), (i, x)
        out.append((flags, ail, d[g + 0x14 * i + 8], x[1], x[3], x[7]))
    return out, struct.unpack_from('>f', d, rates + 4)[0], struct.unpack_from('>f', d, rates + 0x1C)[0], struct.unpack_from('>f', d, rates + 0x14)[0], u(rates + 0x38)


REACTIONS = {1: 0x10, 3: 0x20, 4: 0x30, 5: 0x40}      # 823ABAC8
AILMENTS = [0, 1, 2, 4, 8, 0x10, 0x20, 0x40, 0x80, 0x100, 0x200, 0x400, 0x1000000, 0x2000000, 0x4000000, 0x2000, 0x1000, 0x80000, 0x4000, 0x100000, 0x8000, 0x200000, 0x10000, 0x400000,
            0x20000, 0x2000000, 0x802000, 0x8000000, 0x10000000]      # 8203B280


def technics(N, path):
    """One row a technic: its number, element and three tiers "flags ailments level percent growth" """
    a, out = N.read(path), []
    for f in a['files']:
        m = re.match(r'itemTechParam_0([1-6])', f['name'])
        if not m:
            continue
        d, pos, group = a['body'][f['pos']:f['pos'] + f['size']], f['pos'], int(m[1])
        u = lambda o: struct.unpack_from('>I', d, o)[0]
        tiers, kinds, head, rows = (u(u(8) + 4 * k) for k in range(4))
        for k in range(kinds):
            sort, lines = d[head - pos + 0x14 * k + 1] & 15, []
            for t in range(tiers):
                x = d[rows - pos + (tiers * k + t) * 0x20:][:0x20]
                heal = group == 5 and sort == 1
                flags, ail, level = 0x120C | REACTIONS.get(x[0x1A], 0) if sort == 0 else 0x140C if heal and struct.unpack_from('>h', x, 0xC)[0] > 0 else 0xC, 0, 0
                if 1 <= x[0x19] <= 5:
                    flags |= 0x2000; ail = AILMENTS[x[0x18]] if x[0x18] < len(AILMENTS) else 0; level = x[0x19] - 1
                    if ail & 0xF80000: flags |= 0x400
                    elif ail & 0x1807C3FF: flags |= 0x200
                flags |= 0x4000 | (0x10000 if x[0xF] & 2 else 0) | (0x8000 if x[0xF] & 1 else 0)
                lines.append('%05X %X %d %d %d' % (flags, ail, level, struct.unpack_from('>h', x, 0xC)[0] if sort < 2 else 0, x[0xE] if sort < 2 else 0))
            out.append(collections.OrderedDict([('technic', (group - 1) * 10 + k + 1), ('element', group), ('tiers', lines)]))
    return out


def main():
    data, params, types = sys.argv[1:4]
    spec = importlib.util.spec_from_file_location('nbl', os.path.join(HERE, 'nbl.py'))
    N = importlib.util.module_from_spec(spec); spec.loader.exec_module(N)
    found = json.load(open(os.path.join(params, 'found.json')))
    levels = open(os.path.join(params, 'EnemyLevelBaseParam.ynr'), 'rb').read()
    names = {}
    for r in json.load(open(os.path.join(ROOT, 'sheets', 'enemy_forms.json'), encoding='utf-8'))['rows']:
        names.setdefault(r['kind'], r['name'])
    packs = {t['kind']: (t['pack'], t['name']) for t in json.load(open(types, encoding='utf-8')).values()}
    packs.update(OWN)
    rows, none = [], []
    ours = [r for r in json.load(open(os.path.join(ROOT, 'sheets', 'enemy_attacks.json'), encoding='utf-8'))['rows'] if r['kind'] >= 136]      # Infinity's: tools/pspi_rows.py writes them
    for kind in sorted(k for k in names if k < 136):
        name = names[kind]
        if kind in packs:
            pack = packs[kind][0]
            a = N.read(os.path.join(data, pack))
            e = [x for x in a['files'] if re.match(r'(Param.+|p)\.ynr$', x['name'])]      # p.ynr: enemies/out/own-types names them so
            assert len(e) == 1, (kind, [x['name'] for x in e])
            d, pos, file = a['body'][e[0]['pos']:e[0]['pos'] + e[0]['size']], e[0]['pos'], pack + ' ' + e[0]['name']
        else:
            d, pos, file = open(os.path.join(params, 'Param%s.ynr' % name), 'rb').read(), found[name]['pos'], found[name]['archive'] + ' Param%s.ynr' % name
        try:
            list_, atp, tp, sta, immune = attacks(d, pos)
        except (AssertionError, struct.error) as x:
            none.append((kind, name, str(x))); continue
        rows.append(collections.OrderedDict([('kind', kind), ('name', name), ('tp_per_atp', round(tp / atp, 4) if atp else 0), ('sta', int(10 * sta)), ('immune', '%X' % immune),
            ('attacks', ['%05X %X %d %s %s %s' % (f, w, l, *('%g' % round(v, 4) for v in (a, b, c))) for f, w, l, a, b, c in list_]), ('source', file)]))
    rows += ours
    sheet = collections.OrderedDict([('sheet', 'enemy_attacks'), ('about', __doc__.split('usage:')[0].strip() + ' attacks: in the order of their numbers, "flags ailments level ATP ATA TP": '
        'flags 0x0C the kind (4 blow, 8 shot, C technic: TP against MST), 0x70 the reaction, 0x180 its strength, 0x4000 cannot be evaded, 0x8000 the ailment always takes, 0x10000 no defence, '
        '0x40000 a share of full health, 0x100000 no critical; ailments: the bits of the ailments it may give, level: how strong, counted from 0 as the levels of ailments.json are (823AD57C copies it as it is). tp_per_atp: its TP rate over its ATP rate. sta: what it has against ailments (10 at every level x its rate, +0x14); immune: the ailments that never take on it (+0x38, 823AC828). Written by tools/enemy_attacks.py.'),
        ('columns', ['kind', 'name', 'tp_per_atp', 'sta', 'immune', 'attacks', 'source']),
        ('technics_about', 'The technics creatures cast: technic = bits 16-23 of the number, element 1 fire 2 ice 3 lightning 4 ground 5 light 6 dark, tiers = levels 0-9, 10-19, 20 and up: '
            '"flags ailments level percent growth", percent of its TP + growth x level in the tier. itemTechParam_01-06.ynr (ga_ItemParam.nbl).'),
        ('technics', technics(N, os.path.join(data, 'ga_ItemParam.nbl'))),
        ('tp_about', 'What a creature type with a TP rate of 1 has at each level from 1 (EnemyLevelBaseParam.ynr +0x10).'),
        ('tp', [struct.unpack_from('>h', levels, 0x10 + l * 0x18 + 0x10)[0] for l in range(1, 201)]), ('rows', rows)])
    with open(os.path.join(ROOT, 'sheets', 'enemy_attacks.json'), 'w', encoding='utf-8', newline='\n') as out:
        out.write('{\n' + ',\n'.join(' %s: %s' % (json.dumps(k), '[\n' + ',\n'.join('  ' + json.dumps(x, ensure_ascii=False) for x in v) + '\n ]' if k == 'technics' else json.dumps(v, ensure_ascii=False))
                  for k, v in sheet.items() if k != 'rows') + ',\n "rows": [\n'
                  + ',\n'.join('  ' + json.dumps(r, ensure_ascii=False) for r in rows) + '\n ]\n}\n')
    print(len(rows), 'types,', sum(len(r['attacks']) for r in rows), 'attacks; none:', none)


if __name__ == '__main__':
    main()
