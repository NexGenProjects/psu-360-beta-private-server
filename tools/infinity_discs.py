"""Portable 2 Infinity's Mission Discs into sheets/infinity_discs.json (added 2026-12-25; dev tool, never shipped, reads only). On the PSP a disc is item 07 01 nn 00; its code's fixed part is
row nn of the item table's list 17 (ga_ItemParam.nbl 17.unr; 0881C5EC): u16, bits 0-3 the area, 5-10 the boss, 12-14 the creatures. The switches and the bosses' missions already in the sheet stay.
usage: python -X utf8 tools/infinity_discs.py <ga_ItemParam's 17.unr> <its place in the package, hex>"""
import json, os, struct, sys

SHEET = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'sheets', 'infinity_discs.json')
d, pos = open(sys.argv[1], 'rb').read(), int(sys.argv[2], 16)
n, at = struct.unpack_from('<2I', d, struct.unpack_from('<I', d, 8)[0])
sheet = json.load(open(SHEET, encoding='utf-8'))
sheet['discs'] = [[v & 15, v >> 5 & 63, v >> 12 & 7] for v in struct.unpack_from('<%dH' % n, d, at - pos)]
with open(SHEET, 'w', encoding='utf-8', newline='\n') as f:
    head = json.dumps({k: v for k, v in sheet.items() if k not in ('rows', 'discs')}, ensure_ascii=False, indent=1)
    f.write(head[:-2] + ',\n "rows": [\n' + ',\n'.join('  ' + json.dumps(r, ensure_ascii=False) for r in sheet['rows']) + '\n ],\n "discs": ' + json.dumps(sheet['discs']) + '\n}\n')
print(n, 'discs,', sum(any(r['boss'] == b and r['mission'] for r in sheet['rows']) for _, b, _ in sheet['discs']), 'of them with a mission')
