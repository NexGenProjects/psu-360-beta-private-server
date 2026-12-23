"""Write a Gyaos-style boss's think table into sheets/gyaos_moves.json and sheets/gyaos_forms.json (dev tool, never shipped; added 2026-12-23).
The beta's offline servers TBossDaiGyaosServer (823B8B28) and TBossSandGargoilServer (823BA3E8) read the same layout: root +0 the arenas (0x28 bytes:
8 floats, +0x20 the points, +0x24 their count), +4 the forms (0x54 bytes), +8 / +9 how many of each.
A form: +0 move groups, +4 summons, +8 the step-18 list, +0xC step 12, +0x20 step 13 (Dimmagolus's tornado), +0x3C step 11, +0x48 stagger seconds,
+0x4C stagger damage, +0x4E..+0x50 the counts of the three lists, +0x51 arena, +0x52 the group after the entrance. A move is 0x18 bytes.
usage: python -I tools/gyaos_think.py <boss id> <Think*.ynr out of su_boss_gyaos.afs> <its position in the archive, hex> [--check: write nothing, compare]
       onmagoug: ThinkDaiGyaos.ynr 52C80; dimmagolus: ThinkSandGargoil.ynr 6CB00"""
import json, os, struct, sys
from collections import OrderedDict as OD

SHEETS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets')


def decode(boss, d, base):
    u = lambda o: struct.unpack('>I', d[o:o + 4])[0]
    p = lambda o: u(o) - base
    f = lambda o, n=1: [round(x, 3) for x in struct.unpack('>%df' % n, d[o:o + 4 * n])]
    root = u(8)
    forms, moves = [], []
    for fi in range(d[root + 9]):
        o = p(root + 4) + 0x54 * fi
        a = p(root) + 0x28 * d[o + 0x51]
        for g in range(d[o + 0x4E]):
            at = p(o) + 8 * g
            for k in range(d[at + 4]):
                e = p(at) + 0x18 * k
                conds = [[f(c)[0], d[c + 4], d[c + 5]] for c in (p(e) + 8 * j for j in range(d[e + 0x10]))]
                moves.append(OD(id='%s-f%d-g%d-%d' % (boss, fi, g, k + 1), boss=boss, form=fi, group=g, order=k + 1, type=d[e + 0x11], a=f(e + 4)[0], seconds=f(e + 8)[0], c=f(e + 0xC)[0],
                                target=d[e + 0x12], point=d[e + 0x13], summon=d[e + 0x14], list18=d[e + 0x15], reset=d[e + 0x16], conditions=conds))
        forms.append(OD(id='%s-f%d' % (boss, fi), boss=boss, form=fi, first_group=d[o + 0x52], arena=d[o + 0x51], arena_data=f(a, 8), points=[f(p(a + 0x20) + 12 * k, 3) for k in range(d[a + 0x24])],
                        step11=f(o + 0x3C, 3), step12=f(o + 0xC, 4), step12_bytes=list(d[o + 0x1C:o + 0x20]),
                        list18=[[f(p(o + 8) + 8 * k)[0], list(d[p(o + 8) + 8 * k + 4:p(o + 8) + 8 * k + 8])] for k in range(d[o + 0x50])],
                        summons=[list(d[p(o + 4) + 4 * k:p(o + 4) + 4 * k + 4]) for k in range(d[o + 0x4F])],
                        stagger=struct.unpack('>H', d[o + 0x4C:o + 0x4E])[0], stagger_seconds=f(o + 0x48)[0],
                        step13=[f(o + 0x20, 4), list(struct.unpack('>2i', d[o + 0x30:o + 0x38])), list(d[o + 0x38:o + 0x3C])]))
    return {'gyaos_moves': moves, 'gyaos_forms': forms}


def main():
    boss, src, base = sys.argv[1], sys.argv[2], int(sys.argv[3], 16)
    for name, rows in decode(boss, open(src, 'rb').read(), base).items():
        path = os.path.join(SHEETS, name + '.json')
        s = json.load(open(path, encoding='utf-8'), object_pairs_hook=OD)
        same = [json.loads(json.dumps(r)) for r in rows] == [json.loads(json.dumps(r)) for r in s['rows'] if r['boss'] == boss]
        print(name, boss, len(rows), 'rows,', 'as in the sheet' if same else 'NOT as in the sheet')
        if '--check' not in sys.argv:
            s['rows'] = [r for r in s['rows'] if r['boss'] != boss] + rows
            open(path, 'w', encoding='utf-8', newline='\n').write(json.dumps(s, indent=2, ensure_ascii=False) + '\n')


if __name__ == '__main__':
    main()
