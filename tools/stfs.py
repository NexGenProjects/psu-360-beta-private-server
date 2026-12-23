"""Xbox 360 STFS (LIVE / PIRS / CON) package reader: list and extract its files (2026-12-21, for the AOTI add-on). Read only on the package.
Block maths as Velocity's StfsPackage (ComputeBackingDataBlockNumber, ComputeLevel0BackingHashBlockNumber); file table entries 0x40 bytes.
usage: python -I stfs.py <package> list
       python -I stfs.py <package> extract <out folder> [name filter]"""
import os, struct, sys


class Stfs:
    def __init__(self, path):
        self.f = open(path, 'rb')
        h = self.f.read(0x1000)
        self.magic = h[:4]
        hs = struct.unpack('>I', h[0x340:0x344])[0]
        self.first = (hs + 0xFFF) & 0xF000
        vd = h[0x379:0x379 + 0x24]
        sep = vd[2]
        self.sex = (~sep) & 1
        self.ft_blocks = struct.unpack('<H', vd[3:5])[0]
        self.ft_start = vd[5] | vd[6] << 8 | vd[7] << 16
        self.step0 = 0xAB if self.sex == 0 else 0xAC
        self.entries = self._table()

    def data_block(self, b):
        r = (((b + 0xAA) // 0xAA) << self.sex) + b
        if b < 0xAA:
            return r
        if b < 0x70E4:
            return r + (((b + 0x70E4) // 0x70E4) << self.sex)
        return (1 << self.sex) + r + (((b + 0x70E4) // 0x70E4) << self.sex)

    def hash_block(self, b):
        if b < 0xAA:
            return 0
        n = (b // 0xAA) * self.step0
        n += ((b // 0x70E4) + 1) << self.sex
        if b // 0x70E4 == 0:
            return n
        return n + (1 << self.sex)

    def read_block(self, b):
        self.f.seek(self.first + (self.data_block(b) << 12))
        return self.f.read(0x1000)

    def next_block(self, b):
        self.f.seek(self.first + (self.hash_block(b) << 12) + (b % 0xAA) * 0x18 + 0x15)
        x = self.f.read(3)
        return x[0] << 16 | x[1] << 8 | x[2]

    def _table(self):
        out = []
        b = self.ft_start
        for _ in range(self.ft_blocks):
            d = self.read_block(b)
            for i in range(0x40):
                e = d[i * 0x40:(i + 1) * 0x40]
                flags = e[0x28]
                ln = flags & 0x3F
                if ln == 0:
                    continue
                name = e[:ln].decode('latin1')
                blocks = e[0x29] | e[0x2A] << 8 | e[0x2B] << 16
                start = e[0x2F] | e[0x30] << 8 | e[0x31] << 16
                parent = struct.unpack('>h', e[0x32:0x34])[0]
                size = struct.unpack('>I', e[0x34:0x38])[0]
                out.append({'name': name, 'dir': bool(flags & 0x80), 'consecutive': bool(flags & 0x40), 'blocks': blocks, 'start': start, 'parent': parent, 'size': size})
            b = self.next_block(b)
        for e in out:
            p, parts = e['parent'], [e['name']]
            seen = 0
            while p != -1 and 0 <= p < len(out) and seen < 32:
                parts.insert(0, out[p]['name']); p = out[p]['parent']; seen += 1
            e['path'] = '/'.join(parts)
        return out

    def read(self, e):
        left, b, chunks = e['size'], e['start'], []
        for i in range(e['blocks']):
            d = self.read_block(b)
            chunks.append(d[:min(left, 0x1000)])
            left -= 0x1000
            if left <= 0:
                break
            b = b + 1 if e['consecutive'] else self.next_block(b)
        return b''.join(chunks)


if __name__ == '__main__':
    s = Stfs(sys.argv[1])
    if sys.argv[2] == 'list':
        print(s.magic, 'first', hex(s.first), 'sex', s.sex, 'table', s.ft_start, s.ft_blocks, 'entries', len(s.entries))
        for e in s.entries[:60]:
            print(('D ' if e['dir'] else '  ') + e['path'], e['size'])
    else:
        out = sys.argv[3]
        filt = sys.argv[4] if len(sys.argv) > 4 else ''
        n = 0
        for e in s.entries:
            if e['dir'] or filt not in e['path']:
                continue
            p = os.path.join(out, *e['path'].split('/'))
            os.makedirs(os.path.dirname(p), exist_ok=True)
            if os.path.exists(p) and os.path.getsize(p) == e['size']:
                continue
            open(p, 'wb').write(s.read(e))
            n += 1
        print('extracted', n)
