"""Check that every .nbl pack in DATA has a file list the game can walk (added 2026-12-22).

The game's loader (psu_demo.pe 825EBFB8) steps from one file entry to the next by the little-endian size at entry +4: 0x60, or 0 on the last entry only.
A 0 before the last entry makes it read that entry again, decrypt it twice and write garbage names past the name table it allocated from the
header's name-byte count (+6): the game then hangs while loading the pack (character select, 2026-12-22, ga_PlyMakeCommon.nbl after
features_male_2 was added behind looks.ynr). This reads the packs only (.nbl files and those inside .afs archives); it changes nothing unless told to repair.
usage: python -I tools/pack_check.py --repair file ...    (correct the numbers in place, back the file up first)
       python -I tools/pack_check.py [file ...]    (no files: every .nbl and .afs in the game's DATA but backups and DLC-* work folders)"""
import glob, os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import nbl

def problems(d, names=True):
    """What the game's loader would trip over in one pack's file list (a list of messages). names: also decrypt and count the names (slow)."""
    if d[:4] != b'NMLB': return []
    u32 = lambda o: struct.unpack('>I', d[o:o + 4])[0]
    n, key, room = u32(12), u32(0x1C), struct.unpack('>H', d[6:8])[0]
    out = []; used = 0
    steps = [struct.unpack('<I', d[0x34 + 0x60 * i:0x38 + 0x60 * i])[0] for i in range(n)] if len(d) >= 0x30 + 0x60 * n else []
    names = names or any(x != 0x60 for x in steps[:-1])
    bf = nbl.Blew(key) if key and names else None
    if 0x30 + 0x60 * n > u32(8): out.append('%d entries do not fit the header size %X' % (n, u32(8)))
    for i in range(n):
        at = 0x30 + 0x60 * i; step = struct.unpack('<I', d[at + 4:at + 8])[0]; mid = d[at + 16:at + 0x40]
        name = (bf.block(mid) if bf else mid)[:0x20].split(b'\0')[0] if names else b''
        used += len(name) + 1
        if step != 0x60 and not (step == 0 and i == n - 1):
            out.append('entry %d of %d (%s) steps %X to the next entry, not 60' % (i, n, name.decode('ascii', 'replace'), step))
    if used > room: out.append('names need %X bytes, the header gives %X' % (used, room))
    return out

def packs(path):
    """[(name, pack bytes up to the end of its file list)] of an .nbl, or of the packs in an .afs."""
    if not path.lower().endswith('.afs'):
        with open(path, 'rb') as f: return [(os.path.basename(path), f.read(0x200000))]
    out = []
    with open(path, 'rb') as f:
        head = f.read(8)
        if head[:3] != b'AFS': return []
        t = f.read(8 * struct.unpack('<I', head[4:8])[0])
        for i in range(len(t) // 8):
            at, size = struct.unpack('<II', t[8 * i:8 * i + 8]); f.seek(at); h = f.read(min(size, 0x30))
            if h[:4] == b'NMLB': f.seek(at); out.append(('%s #%d' % (os.path.basename(path), i), f.read(min(size, struct.unpack('>I', h[8:12])[0]))))
    return out

def check(path):
    """(packs looked at, messages) of one file; names are counted for .nbl files, the entry steps for every pack."""
    got = packs(path); top = not path.lower().endswith('.afs')
    return len(got), ['%s: %s' % (name, m) for name, d in got for m in problems(d, top)]

def repair(path):
    """Correct wrong entry steps (to 0x60) and too small name-byte counts in place; nothing else changes and no size does. Returns the count."""
    fixes = []
    with open(path, 'rb') as f: whole = f.read()
    ats = [0]
    if path.lower().endswith('.afs'):
        k = struct.unpack('<I', whole[4:8])[0]; ats = [struct.unpack('<I', whole[8 + 8 * i:12 + 8 * i])[0] for i in range(k)]
    for at in ats:
        if whole[at:at + 4] != b'NMLB': continue
        hdr, n = struct.unpack('>II', whole[at + 8:at + 16]); d = whole[at:at + hdr]; key = struct.unpack('>I', d[0x1C:0x20])[0]
        steps = [i for i in range(n - 1) if d[0x34 + 0x60 * i:0x38 + 0x60 * i] != b'\x60\0\0\0']
        fixes += [(at + 0x34 + 0x60 * i, b'\x60\0\0\0') for i in steps]
        if problems(d, not path.lower().endswith('.afs')):
            bf = nbl.Blew(key) if key else None
            mids = [d[0x40 + 0x60 * i:0x70 + 0x60 * i] for i in range(n)]
            need = sum(len((bf.block(m) if bf else m)[:0x20].split(b'\0')[0]) + 1 for m in mids)
            if need > struct.unpack('>H', d[6:8])[0]: fixes.append((at + 6, struct.pack('>H', need)))
    if fixes:
        with open(path, 'r+b') as f:
            for at, b in fixes: f.seek(at); f.write(b)
    return len(fixes)

def main():
    paths = sys.argv[1:]
    if paths[:1] == ['--repair']:
        for p in paths[1:]: print('%s: %d numbers corrected' % (os.path.basename(p), repair(p)))
        paths = paths[1:]
    if not paths:
        import pc_items
        paths = sorted((p for e in ('nbl', 'afs') for p in glob.glob(os.path.join(pc_items.DATA, '**', '*.' + e), recursive=True)
                        if not any(x in p.lower() for x in ('backup', os.sep + 'dlc-'))), key=os.path.getsize, reverse=True)
    if len(paths) > 8:
        from concurrent.futures import ProcessPoolExecutor
        with ProcessPoolExecutor(min(4, os.cpu_count() or 1)) as ex: res = list(ex.map(check, paths, chunksize=4))
    else: res = [check(p) for p in paths]
    n = sum(r[0] for r in res); msgs = [m for r in res for m in r[1]]
    for m in msgs: print(m)
    print('PACKS: %d checked, %s' % (n, '%d problems' % len(msgs) if msgs else 'all can be walked'))
    return 1 if msgs else 0

if __name__ == '__main__': sys.exit(main())
