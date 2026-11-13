"""Map the demo's import thunks (address -> xam/xboxkrnl function name).
usage: python -I xex_imports.py default.xex basefile.pe xex1tool_imports.txt out.tsv"""
import struct, sys, re
xex, base, names_txt, out = sys.argv[1:5]
h = open(xex, 'rb').read()
b = open(base, 'rb').read()
BASE = 0x82000000
names = {}
lib = None
for line in open(names_txt, encoding='latin1'):
    m = re.match(r'#\s*(\S+\.(?:xex|exe))\s+v', line)
    if m: lib = m.group(1); continue
    m = re.match(r'\s*(\d+)\)\s*(\S+)', line)
    if m and lib: names[(lib, int(m.group(1)))] = m.group(2)
cnt = struct.unpack('>I', h[0x14:0x18])[0]
off = None
for i in range(cnt):
    k, v = struct.unpack('>II', h[0x18 + i*8:0x20 + i*8])
    if k == 0x000103FF: off = v
size, strsz, nlib = struct.unpack('>III', h[off:off+12])
strs = h[off+12:off+12+strsz].split(b'\0')
strs = [s.decode() for s in strs if s]
p = off + 12 + strsz
rows = []
for li in range(nlib):
    lsize = struct.unpack('>I', h[p:p+4])[0]
    name_index, count = struct.unpack('>HH', h[p+36:p+40])
    libname = strs[name_index]
    recs = struct.unpack('>%dI' % count, h[p+40:p+40+4*count])
    for r in recs:
        val, ins2 = struct.unpack('>II', b[r-BASE:r-BASE+8])
        if val >> 16 == 0x3860:  # thunk already rewritten by xex1tool: li r3,lib; li r4,ordinal
            typ, ordn = 1, ins2 & 0xFFFF
        else:
            typ, ordn = 0, val & 0xFFFF
        nm = names.get((libname, ordn), 'ord_%d' % ordn)
        rows.append((r, libname, ordn, typ, nm))
    p += lsize
with open(out, 'w') as f:
    for r, l, o, t, n in rows:
        f.write('%08X\t%s\t%d\t%s\t%s\n' % (r, l, o, 'thunk' if t == 1 else 'var', n))
print(len(rows), 'records')
