"""Dump the client's server-command handler tables (category, sub -> handler).
usage: python -I cmd_tables.py basefile.pe out.tsv"""
import struct, sys
b = open(sys.argv[1], 'rb').read()
B = 0x82000000
u16 = lambda a: struct.unpack('>H', b[a-B:a-B+2])[0]
u32 = lambda a: struct.unpack('>I', b[a-B:a-B+4])[0]
rows = []
for ti, t in enumerate((0x82019db0, 0x82019e48, 0x82019e88, 0x82019ed0)):
    a = t
    while u16(a) < 0x8000:
        cat, sub_tab = u16(a), u32(a+4)
        s = sub_tab
        while u16(s) < 0x8000:
            rows.append((ti, cat, u16(s), u32(s+4)))
            s += 8
        a += 8
with open(sys.argv[2], 'w') as f:
    for ti, cat, sub, h in rows:
        f.write('%d\t%02x%02x\t%08X\n' % (ti, cat, sub, h))
print(len(rows))
