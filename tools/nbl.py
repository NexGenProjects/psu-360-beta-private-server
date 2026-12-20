"""Read NMLB archives from the beta's disc (dev tool, never shipped).
usage: python -I tools/nbl.py list file.nbl
       python -I tools/nbl.py get file.nbl name out
       python -I tools/nbl.py dump file.nbl outdir   (textures go in outdir/textures)
       python -I tools/nbl.py find dir text        (names of files inside every .nbl under dir containing text)"""
import os, re, struct, sys

SRC = 'C:/Users/12175/psu-work/ref/pae/PSULib/Support/BlewFish.cs'
PBOX = SBOX = None


def tables():
    global PBOX, SBOX
    if PBOX:
        return
    s = open(SRC, encoding='utf-8').read()
    p = s[s.index('bf_pbox'):s.index('bf_sbox')]
    b = s[s.index('bf_sbox'):s.index('Storing the ctx')]
    PBOX = [int(x, 16) for x in re.findall(r'0x([0-9A-Fa-f]{8})', p)]
    SBOX = [int(x, 16) for x in re.findall(r'0x([0-9A-Fa-f]{8})', b)]


class Blew:
    """Blewfish with Sega's tweak; words are read big-endian on the 360, so we swap into the PC's order and keep its maths."""

    def __init__(self, key, le=False):
        tables()
        self.le = le                # a PC archive (NMLL): its key and its 8-byte blocks are little-endian words
        if le:
            key = struct.unpack('>I', struct.pack('<I', key))[0]
        self.S = list(SBOX)
        t = struct.unpack('<I', struct.pack('>I', key))[0]
        self.P = [p ^ t for p in PBOX[:18]]
        l = r = 0
        for i in range(0, 18, 2):
            l, r = self.enc(l, r)
            self.P[i], self.P[i + 1] = l, r
        for i in range(0, 1024, 2):
            l, r = self.enc(l, r)
            self.S[i], self.S[i + 1] = l, r

    def f(self, x):
        S = self.S
        return ((((S[x & 255] + S[256 + (x >> 8 & 255)]) & 0xFFFFFFFF) ^ S[512 + (x >> 16 & 255)]) + S[768 + (x >> 24)]) & 0xFFFFFFFF

    def enc(self, l, r):
        P = self.P
        for i in range(0, 16, 2):
            l ^= P[i]
            r ^= self.f(l)
            r ^= P[i + 1]
            l ^= self.f(r)
        l ^= P[16]
        r ^= P[17]
        return r, l

    def dec(self, l, r):
        P = self.P
        for i in range(17, 1, -2):
            l ^= P[i]
            r ^= self.f(l)
            r ^= P[i - 1]
            l ^= self.f(r)
        l ^= P[1]
        r ^= P[0]
        return r, l

    def block(self, b, size=None):
        size = len(b) if size is None else size
        out = bytearray(b)
        for i in range(0, size - 7, 8):
            o = '<II' if self.le else '>II'
            l, r = struct.unpack(o, b[i:i + 8])
            l, r = self.dec(l, r)
            out[i:i + 8] = struct.pack(o, l, r)
        return bytes(out)


def prs(src, n):
    out = bytearray()
    pos = 0
    ctrl = 0
    left = 0

    def bit():
        nonlocal ctrl, left, pos
        if left == 0:
            ctrl = src[pos]
            pos += 1
            left = 8
        r = ctrl & 1
        ctrl >>= 1
        left -= 1
        return r

    try:
        while len(out) < n:
            while bit():
                out.append(src[pos])
                pos += 1
            if bit():
                a, b = src[pos], src[pos + 1]
                pos += 2
                if a == 0 and b == 0:
                    break
                off = (b << 5) + (a >> 3) - 0x2000
                c = a & 7
                if c == 0:
                    c = src[pos] + 1
                    pos += 1
                else:
                    c += 2
            else:
                c = 2
                if bit():
                    c += 2
                if bit():
                    c += 1
                off = src[pos] - 0x100
                pos += 1
            at = len(out) + off
            for i in range(c):
                out.append(out[at + i])
    except IndexError:
        pass
    return bytes(out)


def read(path):
    return part(open(path, 'rb').read())


def textures(path):
    """The texture part (TMLB on the 360, TMLL on PC) after a model archive's pointers: its entries use the model archive's key, its body is not encrypted (added 2026-12-20)."""
    d = open(path, 'rb').read()
    main = part(d)
    for magic in (b'TMLB', b'TMLL'):
        t = d.find(magic, 0x30)
        if t >= 0:
            return part(d, t, main['key'], False)
    return None


def part(d, at=0, entry_key=None, decrypt_body=True):
    magic = d[at:at + 4]
    if magic not in (b'NMLB', b'NMLL', b'TMLB', b'TMLL'):
        return None
    be = magic in (b'NMLB', b'TMLB')
    e = '>' if be else '<'
    d = d[at:]
    ver, namelen = struct.unpack(e + 'HH', d[4:8])
    hdr, n, unc, comp, ptrlen, key = struct.unpack(e + 'IIIIII', d[8:32])
    pad = 0x7FF
    data_at = (hdr + pad) & ~pad
    size = comp or unc
    ptr_at = (data_at + size + pad) & ~pad
    use = key if entry_key is None else entry_key
    bf = Blew(use, not be) if use else None
    first = 0x20 if magic[:1] == b'T' else 0x30        # a texture part's header is 0x20 bytes
    files = []
    for i in range(n):
        h = d[first + 0x60 * i:first + 0x60 * (i + 1)]
        ident = h[:4]
        chunk = struct.unpack(e + 'I', h[4:8])[0]
        mid = h[16:0x40]
        if bf:
            mid = bf.block(mid)
        name = mid[:0x20].split(b'\0')[0].decode('ascii', 'replace')
        pos, fsize, ppos, psize = struct.unpack(e + 'IIII', mid[0x20:0x30])
        files.append(dict(ident=ident, chunk=chunk, name=name, pos=pos, size=fsize, ppos=ppos, psize=psize, sub=h[0x40:0x60]))
    raw = d[data_at:data_at + size]
    if bf and decrypt_body:
        raw = bf.block(raw, len(raw) & ~7)
    body = prs(raw, unc) if comp else raw
    ptrs = struct.unpack(e + 'I' * (ptrlen // 4), d[ptr_at:ptr_at + ptrlen]) if ptrlen else ()
    return dict(ver=ver, namelen=namelen, hdr=hdr, n=n, unc=unc, comp=comp, ptrlen=ptrlen, key=key, files=files, body=body, ptrs=ptrs, be=be)


def main():
    cmd = sys.argv[1]
    if cmd == 'list':
        a = read(sys.argv[2])
        print('ver %x n %d hdr %x unc %x comp %x ptr %x key %x' % (a['ver'], a['n'], a['hdr'], a['unc'], a['comp'], a['ptrlen'], a['key']))
        for f in a['files']:
            print('%-40s %-4s chunk %x pos %8x size %8x ptr %6x/%5x sub %s' % (
                f['name'], f['ident'].decode('ascii', 'replace').strip('\0'), f['chunk'], f['pos'], f['size'], f['ppos'], f['psize'], f['sub'][:24].hex()))
    elif cmd in ('get', 'dump'):
        a = read(sys.argv[2])
        if cmd == 'get':
            f = next(x for x in a['files'] if x['name'] == sys.argv[3])
            open(sys.argv[4], 'wb').write(a['body'][f['pos']:f['pos'] + f['size']])
        else:
            os.makedirs(sys.argv[3], exist_ok=True)
            for f in a['files']:
                open(os.path.join(sys.argv[3], f['name'] or 'unnamed'), 'wb').write(a['body'][f['pos']:f['pos'] + f['size']])
            import json
            open(os.path.join(sys.argv[3], '_ptrs.txt'), 'w').write(' '.join('%x' % p for p in a['ptrs']))
            t = textures(sys.argv[2])       # the textures too, into textures/ (added 2026-12-20)
            if t and t['files']:
                os.makedirs(os.path.join(sys.argv[3], 'textures'), exist_ok=True)
                for f in t['files']:
                    head = f['sub'] if f['sub'][:4] == b'GBIX' else b''      # the entry's GBIX+PVRT header lives in the header table: put it back in front
                    open(os.path.join(sys.argv[3], 'textures', f['name'] or 'unnamed'), 'wb').write(head + t['body'][f['pos']:f['pos'] + f['size']])
            print('%d files, %d textures' % (len(a['files']), len(t['files']) if t else 0))
    elif cmd == 'find':
        text = sys.argv[3].lower()
        for d, _, fs in os.walk(sys.argv[2]):
            for x in fs:
                if not x.lower().endswith('.nbl'):
                    continue
                try:
                    a = read(os.path.join(d, x))
                except Exception as e:
                    print('!', x, e)
                    continue
                if a:
                    for f in a['files']:
                        if text in f['name'].lower():
                            print(x, f['name'], hex(f['size']))


if __name__ == '__main__':
    main()
