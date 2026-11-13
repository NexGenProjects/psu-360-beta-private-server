"""List the client's packet builders: li rA,cat / li rB,sub stored at +4/+5 of the same buffer. Writes psu-work/xex/senders.tsv."""
import struct
PE = 'C:/Users/12175/psu-work/xex/psu_demo.pe'
OUT = 'C:/Users/12175/psu-work/xex/senders.tsv'
BASE, TEXT, END = 0x82000000, 0x82110000, 0x82700000
d = open(PE, 'rb').read()
ins = struct.unpack('>%dI' % ((END - TEXT) // 4), d[TEXT - BASE:END - BASE])
rows = []
for i, v in enumerate(ins):
    if v >> 26 != 38:                       # stb
        continue
    rs, ra, off = (v >> 21) & 31, (v >> 16) & 31, v & 0xFFFF
    if off not in (4, 5):
        continue
    regs = {}
    for j in range(i - 12, i + 12):
        if j < 0 or j >= len(ins):
            continue
        w = ins[j]
        if w >> 26 == 14 and ((w >> 16) & 31) == 0:      # li
            regs.setdefault((w >> 21) & 31, []).append((j, w & 0xFFFF))
    def val(r, at):
        c = [x for x in regs.get(r, []) if x[0] <= at]
        return c[-1][1] if c else None
    sib = None
    for j in range(i + 1, min(i + 10, len(ins))):
        w = ins[j]
        if w >> 26 == 38 and ((w >> 16) & 31) == ra and (w & 0xFFFF) == (9 - off):
            sib = (w >> 21) & 31, j
            break
    if sib is None:
        continue
    a, b = val(rs, i), val(sib[0], sib[1])
    if a is None or b is None:
        continue
    cat, sub = (a, b) if off == 4 else (b, a)
    rows.append((cat & 0xFF, sub & 0xFF, TEXT + i * 4))
rows = sorted(set(rows))
with open(OUT, 'w') as f:
    for c, s, a in rows:
        f.write('%02X%02X\t%08X\n' % (c, s, a))
print(len(rows))
