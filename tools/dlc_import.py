"""The DLC importer (creator 2026-11-14): reads another Phantasy Star game's files and writes them, in the 360 beta's package form, into their
own folder under the game's DATA (DATA/DLC-PSP for Phantasy Star Portable). It never writes anywhere else, so the game's own data is never
overwritten. What it reads and does is in sheets/dlc_import.json (sources: the games; formats: each kind of file and what happens to it).

usage: python -I tools/dlc_import.py <source id> <game content folder (the one holding DATA and "DLC Importer")> [--only <text>] [--dry]
       python -I tools/dlc_import.py list
  --only <text>: only files whose name holds <text> (a quick try); --dry: map and count, write nothing.

Phantasy Star Portable's file.fpb (read 2026-11-14) is a row of groups on 0x800-byte sectors:
  AFS group : 'AFS\\0', count, count x (offset, size), (name table offset, size); the files; the name table (0x30 a file: name[32], 6 x u16 date, u32 size)
  AF50 group: AF 50, u16 count, u32 check (the game's 8C1F8BC), count x u16 start sector from the group (wrapping at 0x10000); the files; the name
              table right after the last file.
  Between groups sit files no table names (the PSP finds them through a list it keeps encrypted at the start of file.fpb): packages and RIFF
  sounds. They get names from what is inside them, under _unlisted.
Packages: the PSP's NMLL (little-endian; Sega's Blowfish on little-endian words; PRS) become the 360's NMLB (big-endian header, entry numbers and
pointer table; Blowfish on big-endian words with the package's own key; body stored uncompressed, which the 360 reads too: 113 of its own 508 are).
The texture part TMLL becomes TMLB (its entries use the package's key, its body is not encrypted). The files inside are kept as they are: the
formats rows say which ones the 360 can use already and which need a converter of their own."""
import hashlib, json, mmap, os, re, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nbl  # noqa: E402  (Sega's Blowfish tables and PRS, tools/nbl.py)

SHEET = os.path.join(os.path.dirname(HERE), 'sheets', 'dlc_import.json')
SEC = 0x800
A = lambda x: (x + SEC - 1) & ~(SEC - 1)
YEARS = range(2004, 2011)


class Cipher(nbl.Blew):
    """Sega's Blowfish both ways (nbl.Blew decrypts only)."""

    def encrypt(self, b, size=None):
        size = len(b) if size is None else size
        out = bytearray(b)
        o = '<II' if self.le else '>II'
        for i in range(0, size - 7, 8):
            l, r = struct.unpack(o, b[i:i + 8])
            l, r = self.enc(l, r)
            out[i:i + 8] = struct.pack(o, l, r)
        return bytes(out)


# ---------------------------------------------------------------- packages

def read_part(d, at, entry_key=None):
    """One NMLL/TMLL part at d[at:], PSP (little-endian). Returns its fields, entries and plain body, and where it ends."""
    magic = bytes(d[at:at + 4])
    tex = magic[0:1] == b'T'
    head = 0x20 if tex else 0x30
    b5, b6 = d[at + 4:at + 6], d[at + 6:at + 8]
    hdr, n, unc, comp = struct.unpack_from('<4I', d, at + 8)
    rest = struct.unpack_from('<%dI' % ((head - 0x18) // 4), d, at + 0x18)
    ptrlen, key = (rest[0], rest[1]) if not tex else (0, 0)
    use = entry_key if tex else key
    bf = Cipher(use, True) if use else None
    entries = []
    for i in range(n):
        e = at + head + 0x60 * i
        raw = bytes(d[e:e + 0x60])
        mid = bf.block(raw[16:0x40]) if bf else raw[16:0x40]
        entries.append(dict(lead=raw[:16], name=mid[:0x20], nums=struct.unpack('<4I', mid[0x20:0x30]), sub=raw[0x40:0x60]))
    data_at = at + A(hdr)
    size = comp or unc
    body = bytes(d[data_at:data_at + size])
    if bf and not tex:
        body = bf.block(body, len(body) & ~7)
    if comp:
        body = nbl.prs(body, unc)
    end = A(data_at + size)
    ptrs = ()
    if ptrlen:
        ptrs = struct.unpack_from('<%dI' % (ptrlen // 4), d, end)
        end = A(end + ptrlen)
    return dict(magic=magic, tex=tex, b5=bytes(b5), b6=struct.unpack('<H', bytes(b6))[0], hdr=hdr, rest=rest, key=key, entries=entries,
                body=body, ptrs=ptrs, end=end)


def write_part(p, key):
    """A part in the 360's form (NMLB/TMLB): big-endian numbers, Blowfish on big-endian words, body uncompressed."""
    tex = p['tex']
    head = 0x20 if tex else 0x30
    n = len(p['entries'])
    hdr = head + 0x60 * n
    bf = Cipher(key, False) if key else None
    out = bytearray(A(hdr))
    out[0:4] = b'TMLB' if tex else b'NMLB'
    out[4] = p['b5'][0]
    out[5] = 1                                    # the 360's own packages have 1 here (the PSP's and PC's 0)
    struct.pack_into('>H', out, 6, p['b6'])
    body = p['body']
    struct.pack_into('>4I', out, 8, hdr, n, len(body), 0)
    if tex:
        struct.pack_into('>2I', out, 0x18, *p['rest'][:2])
    else:
        struct.pack_into('>2I', out, 0x18, len(p['ptrs']) * 4, key)
        struct.pack_into('>4I', out, 0x20, *p['tex_numbers'])
    for i, e in enumerate(p['entries']):
        at = head + 0x60 * i
        mid = e['name'] + struct.pack('>4I', *e['nums'])
        out[at:at + 16] = e['lead']
        out[at + 16:at + 0x40] = bf.encrypt(mid) if bf else mid
        out[at + 0x40:at + 0x60] = e['sub']
    b = body if tex or not bf else bf.encrypt(body, len(body) & ~7)
    out += b + bytes(A(len(b)) - len(b))
    if p['ptrs']:
        t = struct.pack('>%dI' % len(p['ptrs']), *p['ptrs'])
        out += t + bytes(A(len(t)) - len(t))
    return bytes(out)


def convert_package(d, at):
    """A PSP package at d[at:] -> (the 360 package bytes, names inside, where it ends in the source)."""
    m = read_part(d, at)
    parts = [m]
    end = m['end']
    t = None
    if bytes(d[end:end + 4]) == b'TMLL':
        t = read_part(d, end, m['key'])
        end = t['end']
    out_t = write_part(t, m['key']) if t else b''
    # the NMLB header's texture numbers (+0x20..+0x30)
    # (header size, body size, compressed size: 0 as it is written uncompressed, entry count)
    m['tex_numbers'] = (A(0x20 + 0x60 * len(t['entries'])) if t else 0, len(t['body']) if t else 0, 0, len(t['entries']) if t else 0)
    out = write_part(m, m['key']) + out_t
    names = [e['name'].split(b'\0')[0].decode('ascii', 'replace') for p in parts + ([t] if t else []) for e in p['entries']]
    return out, names, end, m['body']


def check_package(data, want_names, want_body):
    """Read a written 360 package back with tools/nbl.py's reader (the one every other tool here uses): its names must match."""
    tmp = os.path.join(os.environ.get('TEMP', '.'), 'dlc_import_check.nbl')
    open(tmp, 'wb').write(data)
    r = nbl.read(tmp)
    got = [f['name'] for f in r['files']]
    return r is not None and r['be'] and got == want_names[:len(got)] and r['body'] == want_body


# ---------------------------------------------------------------- file.fpb

def names_at(d, s, cnt):
    out = []
    for k in range(cnt):
        e = d[s + 0x30 * k:s + 0x30 * k + 0x30]
        if len(e) < 0x30 or struct.unpack_from('<H', e, 0x20)[0] not in YEARS:
            return None
        out.append(bytes(e[:32]).split(b'\0')[0].decode('ascii', 'replace'))
    return out


def package_end(d, a):
    try:
        hdr, n, unc, comp, ptrlen, key = struct.unpack_from('<6I', d, a + 8)
        e = A(a + A(hdr) + (comp or unc))
        e = A(e + ptrlen) if ptrlen else e
        if bytes(d[e:e + 4]) == b'TMLL':
            hdr, n, unc, comp = struct.unpack_from('<4I', d, e + 8)
            e = A(e + A(hdr) + (comp or unc))
        return e
    except struct.error:
        return A(a + 1)


def map_fpb(d):
    """Every file in file.fpb: {name, at, size, group}. Groups as the module notes say; files between groups under _unlisted."""
    N = len(d)
    files, groups, s = [], [], 0
    while s < N:
        m = bytes(d[s:s + 4])
        if m == b'AFS\0':
            n = struct.unpack_from('<I', d, s + 4)[0]
            ent = [struct.unpack_from('<II', d, s + 8 + 8 * k) for k in range(n)]
            nto, nts = struct.unpack_from('<II', d, s + 8 + 8 * n)
            nm = names_at(d, s + nto, n) if nto else None
            g = len(groups)
            for k, (o, z) in enumerate(ent):
                files.append(dict(name=nm[k] if nm else '', at=s + o, size=z, group=g))
            end = max([s + o + z for o, z in ent] + ([s + nto + nts] if nto else []))
            groups.append(dict(kind='afs', at=s, end=end))
            s = A(end)
            continue
        if bytes(d[s:s + 2]) == b'\xafP':
            cnt = struct.unpack_from('<H', d, s + 2)[0]
            if cnt:
                secs = struct.unpack_from('<%dH' % cnt, d, s + 8)
                hi, prev, starts = 0, -1, []
                for v in secs:
                    if v < prev:
                        hi += 0x10000
                    prev = v
                    starts.append(s + (hi + v) * SEC)
                if starts[0] > s and all(a < N for a in starts):
                    last = starts[-1]
                    le = package_end(d, last) if bytes(d[last:last + 4]) == b'NMLL' else A(last + 1)
                    t = next((le + k for k in range(0, SEC * 64, SEC) if names_at(d, le + k, cnt) is not None), None)
                    if t is None:
                        t = next((last + k for k in range(SEC, SEC * 4096, SEC) if last + k < N and names_at(d, last + k, cnt) is not None), None)
                    nm = names_at(d, t, cnt) if t else None
                    ends = starts[1:] + [t if t else le]
                    g = len(groups)
                    for k, (a, e) in enumerate(zip(starts, ends)):
                        files.append(dict(name=nm[k] if nm else '', at=a, size=e - a, group=g))
                    end = (t + cnt * 0x30) if t else le
                    groups.append(dict(kind='af50', at=s, end=end))
                    s = A(end)
                    continue
        if m == b'NMLL':
            e = package_end(d, s)
            files.append(dict(name='', at=s, size=e - s, group=-1))
            s = e
            continue
        if m == b'RIFF':
            z = struct.unpack_from('<I', d, s + 4)[0] + 8
            files.append(dict(name='', at=s, size=z, group=-1))
            s = A(s + z)
            continue
        s += SEC
    return files, groups


def kind_of(d, f):
    m = bytes(d[f['at']:f['at'] + 4])
    if m == b'NMLL':
        return 'package'
    if m == b'RIFF':
        return 'riff'
    if m[:2] == b'\x80\x00':
        return 'adx'
    if m == b'AFS\0':
        return 'afs'
    return 'data'


def safe(name):
    return re.sub(r'[^A-Za-z0-9_.\-]', '_', name)[:80] or 'unnamed'


# ---------------------------------------------------------------- the import

def run_psp(src, game, only, dry):
    base = os.path.join(game, src['input'])
    umd = os.path.join(base, 'UMD_DATA.BIN')
    disc = open(umd, 'rb').read(10).decode('ascii', 'replace') if os.path.exists(umd) else ''
    if src['disc_id'] != 'any' and disc != src['disc_id']:
        raise SystemExit('this folder holds disc %r, the sheet expects %s' % (disc, src['disc_id']))
    data = os.path.join(game, 'DATA')
    out = os.path.join(data, src['out'])
    if os.path.normcase(os.path.abspath(out)) == os.path.normcase(os.path.abspath(data)) or not os.path.isdir(data):
        raise SystemExit('the out folder must be a folder of its own inside DATA')
    fh = open(os.path.join(base, src['archive']), 'rb')
    d = mmap.mmap(fh.fileno(), 0, access=mmap.ACCESS_READ)
    files, groups = map_fpb(d)
    # a folder a group, named after its first file (the PSP keeps languages and sets in groups: quest_j.nbl ... in one)
    folder = {}
    for i, g in enumerate(groups):
        first = next((f['name'] for f in files if f['group'] == i and f['name']), 'group')
        folder[i] = '%03d_%s' % (i, safe(first.rsplit('.', 1)[0]))
    catalog, counts, seen = [], {}, set()
    for f in files:
        if only and f['name'] and only.lower() not in f['name'].lower():
            continue
        k = kind_of(d, f)
        name = f['name']
        inner = []
        try:
            if k == 'package':
                data_out, inner, _, plain = convert_package(d, f['at'])
            else:
                data_out = bytes(d[f['at']:f['at'] + f['size']])
        except Exception as e:  # a part this reader does not know: kept as it is, and said in the catalog
            data_out, k = bytes(d[f['at']:f['at'] + f['size']]), 'unread'
            inner = ['error: %s' % e]
        if not name:
            stem = safe(inner[0].rsplit('.', 1)[0]) if inner and not inner[0].startswith('error') else '%08x' % f['at']
            name = '%08x_%s%s' % (f['at'], stem, {'package': '.nbl', 'riff': '.wav', 'adx': '.adx', 'afs': '.afs'}.get(k, '.bin'))
        elif k == 'riff' and not name.lower().endswith('.wav'):
            name = safe(name) + '.wav'
        sub = folder[f['group']] if f['group'] >= 0 else '_unlisted'
        rel = sub + '/' + safe(name)
        while rel.lower() in seen:
            rel = rel.rsplit('.', 1)[0] + '_' + ('%08x' % f['at']) + '.' + rel.rsplit('.', 1)[-1]
        seen.add(rel.lower())
        if only and only.lower() not in rel.lower():
            continue
        status = {'package': 'repacked for the 360 (files inside kept as they are)', 'adx': 'copied (ADX plays on the 360 as it is)',
                  'riff': 'copied (sound in its own codec)', 'afs': 'copied (a bundle inside a bundle)', 'data': 'copied', 'unread': 'copied as it is (not read)'}[k]
        if k == 'package' and not check_package(data_out, inner, plain):
            status = 'repacked, but it did not read back the same: kept the PSP original'
            data_out = bytes(d[f['at']:f['at'] + f['size']])
            k = 'unread'
        counts[k] = counts.get(k, 0) + 1
        catalog.append(dict(path=rel, name=f['name'] or None, source='file.fpb', at=f['at'], size=len(data_out), kind=k, inside=inner[:400],
                            status=status, sha1=hashlib.sha1(data_out).hexdigest()))
        if not dry:
            p = os.path.join(out, *rel.split('/'))
            os.makedirs(os.path.dirname(p), exist_ok=True)
            open(p, 'wb').write(data_out)
    # the movies
    mv = os.path.join(base, src['movies'])
    if src['movies'] != 'none' and os.path.isdir(mv):
        for m in sorted(os.listdir(mv)):
            rel = 'Movie/' + m
            if only and only.lower() not in rel.lower():
                continue
            b = open(os.path.join(mv, m), 'rb').read()
            counts['movie'] = counts.get('movie', 0) + 1
            catalog.append(dict(path=rel, name=m, source='Movie', at=0, size=len(b), kind='movie', inside=[], status='copied (PSP movie)',
                                sha1=hashlib.sha1(b).hexdigest()))
            if not dry:
                os.makedirs(os.path.join(out, 'Movie'), exist_ok=True)
                open(os.path.join(out, 'Movie', m), 'wb').write(b)
    summary = dict(source=src['id'], name=src['name'], disc=disc, files=len(catalog), kinds=counts, groups=len(groups),
                   named=sum(1 for c in catalog if c['name']), formats=json.load(open(SHEET, encoding='utf-8'))['formats'])
    if not dry:
        json.dump(dict(summary=summary, files=catalog), open(os.path.join(out, 'catalog.json'), 'w', encoding='utf-8'), indent=1)
    return summary


def main():
    sheet = json.load(open(SHEET, encoding='utf-8'))
    if len(sys.argv) < 2 or sys.argv[1] == 'list':
        for s in sheet['sources']:
            print('%-14s %-50s %-8s -> DATA/%s' % (s['id'], s['name'], s['status'], s['out']))
        return
    src = next((s for s in sheet['sources'] if s['id'] == sys.argv[1]), None)
    if not src:
        raise SystemExit('no source ' + sys.argv[1] + ' in sheets/dlc_import.json')
    if src['status'] != 'imports':
        raise SystemExit(src['name'] + ' is not imported yet (its row says "' + src['status'] + '")')
    args = sys.argv[3:]
    only = args[args.index('--only') + 1] if '--only' in args else None
    s = {'psp': run_psp}[src['platform']](src, sys.argv[2], only, '--dry' in args)
    print(json.dumps({k: v for k, v in s.items() if k != 'formats'}, indent=1))


if __name__ == '__main__':
    main()
