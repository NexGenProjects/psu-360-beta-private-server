"""sheets/enemy_forms.json: every form of every enemy level table row, the element skins it has and the element it carries (added 2026-12-23).

usage: python -I tools/enemy_forms.py <psu_demo.pe> <beta DATA folder> <params folder> [types.json of our own types]

Read only on the game's files. One row = one form of one EnemyLVTable row (su_EnemyLVTableZN.nbl, picked by the enemy's level in 823D2DA8):
- skins: the elements the form's type has a texture package for (type table 8273DBC8 by kind; its package entries {package, element 0-6, ...};
  823D1040 turns the element into the bit an enemy file's entry holds at +2, 82338860 loads the packages whose bit is asked for).
- element: what the form carries when its entry asks for neutral (bit 1): its Param file's byte +0x5C (823320A0). An entry with another element
  makes it carry that one instead (823D10A8: the same bytes as sheets/elements.json).
- element_percent: the level row's word at +0x14 (5 at every level) x the Param file's rate at +0x24, as 823AD920 and 823AD088 do.
- rows from 256 on are "this kind at any level" (row = 256 + kind, the game_patch rows enemy-kind-direct-*): one form each, 1-200, with that kind's
  skins. A kind of our own (types.json: kind, name, elements 0-6, element) gets its skins from there; without the file those rows stay as they are.
server/Data/SpawnFields.cs reads the sheet (Zones.EnemyForms)."""
import collections, importlib.util, json, os, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
BASE, TYPES, KINDS = 0x82000000, 0x8273DBC8, 94
SKINS = ['none', 'fire', 'ice', 'lightning', 'ground', 'light', 'dark']         # an element's number in the type table, bit = 1 << number
BYTES = {0: 'none', 1: 'fire', 9: 'ice', 2: 'lightning', 10: 'ground', 4: 'light', 12: 'dark'}


def main():
    exe, data, params = sys.argv[1:4]
    D = open(exe, 'rb').read()
    u = lambda a: struct.unpack('>I', D[a - BASE:a - BASE + 4])[0]
    text = lambda a: D[a - BASE:D.find(b'\0', a - BASE)].decode('ascii')
    spec = importlib.util.spec_from_file_location('nbl', os.path.join(HERE, 'nbl.py'))
    N = importlib.util.module_from_spec(spec); spec.loader.exec_module(N)
    a = N.part(open(os.path.join(data, 'su_EnemyLVTableZN.nbl'), 'rb').read())
    f = next(x for x in a['files'] if x['name'] == 'EnemyLVTable.ynr')
    lv, pos = a['body'][f['pos']:f['pos'] + f['size']], f['pos']
    root = struct.unpack('>I', lv[8:12])[0]
    rp, count = struct.unpack('>II', lv[root:root + 8]); rp -= pos
    found = json.load(open(os.path.join(params, 'found.json')))
    levels = open(os.path.join(params, 'EnemyLevelBaseParam.ynr'), 'rb').read()
    share = {struct.unpack('>h', levels[0x10 + l * 0x18 + 0x14:0x10 + l * 0x18 + 0x16])[0] for l in range(1, 201)}
    assert len(share) == 1, 'the element percent differs by level: give it a column of its own'
    share = share.pop()
    rows = []
    for r in range(count):
        for k in range(4):
            kind, lo, hi = struct.unpack('>IHH', lv[rp + 0x20 * r + 8 * k:rp + 0x20 * r + 8 * k + 8])
            if kind == 0xFFFFFFFF or kind >= KINDS or not u(TYPES + 4 * kind):
                continue
            p = u(TYPES + 4 * kind)
            packs = [struct.unpack('>i', struct.pack('>I', u(u(p) + 16 * i + 4)))[0] for i in range(u(p + 4))]
            skins = sorted({e for e in packs if e >= 0} | {0})
            name = text(u(u(p + 0x170) + 4 * u(p + 0x174)))                     # +0x16C: {package, list of names, which}
            assert name.startswith('Param') and name.endswith('.ynr'), name
            name = name[5:-4]
            d = open(os.path.join(params, 'Param' + name + '.ynr'), 'rb').read()
            at = struct.unpack('>I', d[8:12])[0]
            at = struct.unpack('>I', d[at:at + 4])[0] - found[name]['pos']
            rows.append(collections.OrderedDict([('id', 'row-%d-%d' % (r, k + 1)), ('row', r), ('kind', kind), ('name', name), ('from', lo), ('to', hi),
                ('skins', [SKINS[e] for e in skins]), ('element', BYTES[d[at + 0x5C]]), ('element_percent', int(share * struct.unpack('>f', d[at + 0x24:at + 0x28])[0]))]))
    form = lambda k, name, skins, el, pct: collections.OrderedDict([('id', 'kind-%d' % k), ('row', 256 + k), ('kind', k), ('name', name), ('from', 1), ('to', 200),
                                                                   ('skins', skins), ('element', el), ('element_percent', pct)])
    direct = {r['kind']: form(r['kind'], r['name'], r['skins'], r['element'], r['element_percent']) for r in reversed(rows)}
    if len(sys.argv) > 4:
        for t in json.load(open(sys.argv[4], encoding='utf-8')).values():
            if t['kind'] not in direct:
                direct[t['kind']] = form(t['kind'], t['name'], [SKINS[e] for e in sorted(set(t['elements']) | {0})], t.get('element') or 'none', share)
    else:
        for r in json.load(open(os.path.join(ROOT, 'sheets', 'enemy_forms.json'), encoding='utf-8'))['rows']:
            if r['row'] >= 256:
                direct.setdefault(r['kind'], r)
    rows += [direct[k] for k in sorted(direct)]
    sheet = collections.OrderedDict([('sheet', 'enemy_forms'), ('about', "Every form of every enemy level table row (one row = one form, picked by the enemy's level), written by "
        "tools/enemy_forms.py from the game's own files, generated into Zones.EnemyForms. skins: the elements it has textures for, which is what an enemy group's element can ask for "
        "(server/Data/SpawnFields.cs sends neutral for any other). Rows from 256 on: 256 + a kind, that kind at any level. element: what it carries as a neutral one (its Param file, +0x5C). element_percent: the level row x its Param rate."),
        ('columns', ['id', 'row', 'kind', 'name', 'from', 'to', 'skins', 'element', 'element_percent']), ('rows', rows)])
    with open(os.path.join(ROOT, 'sheets', 'enemy_forms.json'), 'w', encoding='utf-8', newline='\n') as out:
        out.write(json.dumps({k: v for k, v in sheet.items() if k != 'rows'}, indent=1, ensure_ascii=False)[:-2] + ',\n "rows": [\n'
                  + ',\n'.join('  ' + json.dumps(r, ensure_ascii=False) for r in rows) + '\n ]\n}\n')
    print(len(rows), 'forms;', sum(len(r['skins']) - 1 for r in rows), 'coloured skins')


if __name__ == '__main__':
    main()
