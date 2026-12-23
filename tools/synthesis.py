"""Writes sheets/synthesis.json's rows from the game's own recipe tables, xf_BoardParam.nbl (dev tool, never shipped).
The game's synthesis table (823EC130 -> 823EB218) reads <Kind>Param / Output / Material1-4.ynr for the nine board kinds, by the board's
code[1] - 1 (0D01 WpnKnock ... 0D09 Goods). In each .ynr the rows start at 0x14: Param 5 bytes (board code, its byte 823EBBE8), Output
0xA4 (4 bytes, then 8 products of 0x14: code, +8 its rate byte 823EBB78, +0xC an element row, +0x10 its rank), MaterialN 0x44 (u32 kind 823EBE08: 2 = from this table,
1 = the player's choice; then 8 choices of 8: code, u16 count 823EBC88 / 823EBD60). Names from sheets/item_catalog.json (grinders from ItemGeneralText group 34 since 2026-12-05: Grinder C+5 ...); a product
the catalog doesn't name is named as its board without '[B] '.
usage: python -I tools/synthesis.py <xf_BoardParam.nbl> [<dev/Imported Items.json>]"""
import json, os, re, struct, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
KINDS = ['WpnKnock', 'WpnShoot', 'WpnTech', 'Shield', 'Consume', 'Material', 'Disk', 'EvoParts', 'Goods',
         'WpnKnock2', 'WpnShoot2', 'WpnTech2']      # added 2026-12-22: kinds 10-12 (0D0A-0D0C, AOTI 360's tables; game patch rows boards-*)


def main(nbl):
    out = tempfile.mkdtemp()
    subprocess.run([sys.executable, '-I', os.path.join(HERE, 'nbl.py'), 'dump', nbl, out], check=True, stdout=subprocess.DEVNULL)
    names = {}
    for m in re.finditer(r'"item": "([0-9a-f]{8})",\s*"name": "([^"]*)"', open(os.path.join(ROOT, 'sheets', 'item_catalog.json'), encoding='utf-8').read()):
        names[m.group(1)] = m.group(2)
    if len(sys.argv) > 2 and os.path.exists(sys.argv[2]):      # added 2026-12-22: items the game files gained by tools/pc_items.py (dev/Imported Items.json) count too
        for r in json.load(open(sys.argv[2], encoding='utf-8')):
            names.setdefault(r['item'], r['name'])
    rows = []
    for k, kind in enumerate(KINDS):
        if not os.path.exists(os.path.join(out, kind + 'Param.ynr')):      # added 2026-12-22: kinds 10-12 are there once tools/pc_items.py added them
            continue
        tab = lambda n: open(os.path.join(out, kind + n + '.ynr'), 'rb').read()
        par, outp, mats = tab('Param'), tab('Output'), [tab('Material%d' % i) for i in range(1, 5)]
        for i in range((len(par) - 0x14) // 5):
            prow = par[0x14 + i * 5:0x19 + i * 5]
            board = prow[:4].hex()
            if not board.startswith('0d') or board not in names:      # a board the item list doesn't have (0D07 / 0D08 rows 0) can't be had
                continue
            o = outp[0x14 + i * 0xA4:0x14 + (i + 1) * 0xA4]
            if len(o) < 0xA4:
                continue
            product, rate = o[4:8].hex(), o[12]
            rank = struct.unpack_from('>I', o, 0x14)[0]      # the product's rank, its entry +0x10 (Gigush 1, Durandal 5, Grinder C 9)
            kind_byte = int(board[2:4], 16)
            # how long it takes (the game's 'about %d hours'; the beta's offline server used 0, the times were the online server's): weapons,
            # shields and disks (board kinds 1-4, 7; 10-12 since 2026-12-22) an hour a rank; grinders (0F) 15 minutes a step from C (rank 9); anything else 15 minutes
            minutes = rank * 60 if kind_byte <= 4 or kind_byte == 7 or kind_byte >= 10 else (max(1, rank - 8) * 15 if product.startswith('0f') else 15)
            if product == '00000000':
                continue
            materials = []
            for m in mats:
                at = struct.unpack_from('>I', m, 8)[0] + 4 + i * 0x44      # each MaterialN.ynr holds all four tables; its header (+8) says which is its own (added 2026-12-23: 0x14 for all four read the first material four times)
                r = m[at:at + 0x44]
                how = struct.unpack_from('>I', r, 0)[0]
                code, count = r[4:8].hex(), struct.unpack_from('>H', r, 8)[0]
                choices = []      # the 8 choices (823EBC88): a [???] slot (how 1) is filled with the one the player picks; its place picks the product
                for j in range(8):
                    cc, cn = r[4 + j * 8:8 + j * 8].hex(), struct.unpack_from('>H', r, 8 + j * 8)[0]
                    if cc != '00000000':
                        choices.append({'item': cc, 'name': names.get(cc, ''), 'count': cn})
                if not choices:       # Crozara's and Staff's fourth slot says 2 with no item in it: unused
                    how = 0
                materials.append({'how': how, 'item': code, 'name': names.get(code, ''), 'count': count, 'choices': choices})
            outputs = []      # the product for each choice (823EC410: the Output row's entry at the picked place)
            for k in range(8):
                e = o[4 + k * 0x14:4 + (k + 1) * 0x14]
                oc = e[:4].hex()
                if oc == '00000000':
                    break
                ork = struct.unpack_from('>I', e, 0x10)[0]
                omin = ork * 60 if kind_byte <= 4 or kind_byte == 7 or kind_byte >= 10 else (max(1, ork - 8) * 15 if oc.startswith('0f') else 15)
                outputs.append({'product': oc, 'name': names.get(oc, '') or (names.get(board, '').replace('[B] ', '', 1) if oc == product else ''),
                                'rate': e[8], 'element': struct.unpack_from('>I', e, 0x0C)[0], 'rank': ork, 'minutes': max(1, omin)})
            rows.append({'id': 'synth-' + board, 'board': board, 'board_name': names.get(board, ''), 'table': kind, 'row': i,
                         'board_byte': prow[4], 'product': product, 'product_name': names.get(product, '') or names.get(board, '').replace('[B] ', '', 1), 'rate': rate, 'rank': rank, 'minutes': max(1, minutes),
                         'materials': materials, 'outputs': outputs})
    # ElementTbl.ynr (823EBF70): rows of 0xB from +0x10, numbered from 1 (an Output entry's +0xC names one): the element (1-6), then five
    # (percent, chance in 100) pairs the made item's element % is rolled from; a row of 00 00 'd' ends it
    et = open(os.path.join(out, 'ElementTbl.ynr'), 'rb').read()
    element_rows = []
    for r in range(1, 100):
        e = et[0x10 + r * 0xB:0x10 + (r + 1) * 0xB]
        if len(e) < 0xB or e[0] == 0:
            break
        element_rows.append({'row': r, 'element': e[0], 'chances': [{'percent': e[1 + k * 2], 'weight': e[2 + k * 2]} for k in range(5)]})
    path = os.path.join(ROOT, 'sheets', 'synthesis.json')
    sheet = json.load(open(path, encoding='utf-8'))
    sheet['rows'] = rows
    sheet['element_rows'] = element_rows
    json.dump(sheet, open(path, 'w', encoding='utf-8', newline='\n'), ensure_ascii=False, indent=1)
    print(len(rows), 'recipes')


if __name__ == '__main__':
    main(sys.argv[1])
