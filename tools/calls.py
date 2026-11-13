"""Find every bl/b to the given addresses. usage: python -I calls.py 0xADDR..."""
import struct, sys
d = open('C:/Users/12175/psu-work/xex/psu_demo.pe', 'rb').read()
BASE, TEXT, END = 0x82000000, 0x82110000, 0x82700000
ins = struct.unpack('>%dI' % ((END - TEXT) // 4), d[TEXT - BASE:END - BASE])
targets = set(int(x, 16) for x in sys.argv[1:])
for i, w in enumerate(ins):
    if w >> 26 == 18:
        off = w & 0x03FFFFFC
        if off & 0x02000000:
            off -= 0x04000000
        pc = TEXT + i * 4
        t = off if w & 2 else pc + off
        if t in targets:
            print('%08X -> %08X' % (pc, t))
