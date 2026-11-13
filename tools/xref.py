"""Find code that builds a given address with lis/addi (or lis + load/store offset).
usage: python -I xref.py basefile.pe 0xADDR [0xADDR...]"""
import struct, sys
b = open(sys.argv[1], 'rb').read()
BASE = 0x82000000
targets = [int(x, 16) for x in sys.argv[2:]]
TEXT = (0x110000, 0x710000)
words = struct.unpack('>%dI' % ((TEXT[1] - TEXT[0]) // 4), b[TEXT[0]:TEXT[1]])
for t in targets:
    hi = ((t + 0x8000) >> 16) & 0xFFFF
    lo = t & 0xFFFF
    for i, w in enumerate(words):
        op = w >> 26
        if op in (14, 32, 34, 36, 38, 40, 44, 48, 52, 50, 54) and (w & 0xFFFF) == lo:
            ra = (w >> 16) & 31
            for j in range(max(0, i - 24), i):
                p = words[j]
                if p >> 26 == 15 and ((p >> 16) & 31) == 0 and ((p >> 21) & 31) == ra and (p & 0xFFFF) == hi:
                    print('%08X -> %08X  (op %d)' % (BASE + TEXT[0] + i * 4, t, op))
                    break
