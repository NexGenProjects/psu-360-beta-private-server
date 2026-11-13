"""Dump the client's per-command byte-swap table (category, sub -> send swap, receive swap).
usage: python -I swap_tables.py basefile.pe out.tsv"""
import struct, sys
b = open(sys.argv[1], 'rb').read()
B = 0x82000000
u16 = lambda a: struct.unpack('>H', b[a-B:a-B+2])[0]
u32 = lambda a: struct.unpack('>I', b[a-B:a-B+4])[0]
is_code = lambda v: 0x82110000 <= v < 0x82700400
a = 0x82019ee0
cats = []
while u16(a) < 0x8000:
    cats.append((u16(a), u32(a+4)))
    a += 8
print(len(cats), 'categories', ['%02x@%08x' % c for c in cats])
ptrs = sorted(p for _, p in cats if p)
rows = []
for cat, p in cats:
    if not p: continue
    nxt = min([q for q in ptrs if q > p] + [p + 0x400])
    n = min((nxt - p) // 8, 0x60)
    for sub in range(n):
        s, r = u32(p + sub*8), u32(p + sub*8 + 4)
        if (s and not is_code(s)) or (r and not is_code(r)): break
        rows.append((cat, sub, s, r))
with open(sys.argv[2], 'w') as f:
    for cat, sub, s, r in rows:
        f.write('%02x%02x\t%08X\t%08X\n' % (cat, sub, s, r))
print(len(rows))
