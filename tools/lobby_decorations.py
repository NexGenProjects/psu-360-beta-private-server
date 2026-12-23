"""The lobby decorations (xf_ob_<name>.nbl): AOTI 360's newer copies of five of them in the beta's DATA (added 2026-12-22). Dev tool, never shipped.

The beta draws one of 16 decorations in a lobby (82223C48 loads DATA/Object/xf_ob_<name>.nbl from the name table at 82719BD8); which one is
byte +0xB of the zone's row in the quest file (8216D464, sign-extended, -1 = none), which sheets/lobby_decorations.json sets (ZoneFiles.PlacesYnr).

AOTI 360 (~/psu-work/items/extras/a/Object, from the package's DATA) has all 16 with the same files in the same order, every shape already
in the beta's NYOB layout (+0xC = 0). AOTI wrote two fields its own way:
 - a shape's (.ynj NYOB) mesh set: 0x28-byte rows (subobject list at root +0x3C, {type, count, rows}); +0x24 (a small number, 0..n-1) is
   little-endian in some AOTI shapes (01000000 for 1); the beta's are big-endian.
 - a material motion (.ynv NYMA): submotion rows (0x28 bytes, root +0x10, count root +0xC) of type 0x01000001 and 0x00800001 give their id
   as (material << 16 | texture) in the beta and with the halves swapped in AOTI.
Undoing those two turns AOTI's copies of eleven of them into the beta's exact bytes (check), so five change: fireworks (lighter launch
stands, three fewer pictures), moatoobfestival (a lighter campfire), party (a lighter floor, the fountain's material motion), redleaves (a
lighter large maple, the same file size as the beta's), snow (tidied node matrices and mesh lists, a smaller crystal picture). Those five are converted (the two fields, the NBL repacked with the picture
section as it was, as room_goods/r2/nyob.py convert_archive does) and written into DATA/Object, the beta's copies kept first in
DATA/Item Manager backup/Object. sheets/content_share.json shares them with joiners.

usage: python -I tools/lobby_decorations.py check     compare beta and AOTI, convert all 16, show what would change (writes nothing)
       python -I tools/lobby_decorations.py write     write the five converted files (first copies kept)
       python -I tools/lobby_decorations.py verify    read the game's files back
"""
import os, shutil, struct, sys

HOME = os.path.expanduser('~').replace('\\', '/')
sys.path.insert(0, HOME + '/psu-work/items/room_goods/r2')
import nyob         # noqa: E402  (room goods: to_beta, check_shape, tex_part, decipher_tex; files_of/pack from cast_parts/build_pieces)
import nbl          # noqa: E402
from nyob import Be, files_of, pack, to_beta, check_shape, tex_part, decipher_tex      # noqa: E402

DATA = 'E:/Emulators/Xbox 360/Xenia PSU Private EMU/content/0000000000000000/534507E9/00080000/273E47091D5AA1211C9D63C11D5BC4FCC0DE7D7553/DATA'
AOTI = HOME + '/psu-work/items/extras/a/Object'
BACKUP = 'Item Manager backup'
NAMES = ['party', 'newyear', 'valentine', 'whiteday', 'cherryblossoms', 'easter', 'parumfestival', 'sonic', 'neudaizfestival', 'fireworks',
         'redleaves', 'halloween', 'moatoobfestival', 'christmas', 'snow', 'wedding']       # 82719BD8, index 0-15
NEWER = ['fireworks', 'moatoobfestival', 'party', 'redleaves', 'snow']
SWAPPED_MOTIONS = (0x01000001, 0x00800001)


def file_of(name):
    return 'xf_ob_%s.nbl' % name


def original(name):
    b = os.path.join(DATA, BACKUP, 'Object', file_of(name))
    return b if os.path.exists(b) else os.path.join(DATA, 'Object', file_of(name))


def meshset_fields(y):
    root = Be(y, 8)
    out = []
    for s in range(Be(y, root + 0x38)):
        so = Be(y, root + 0x3C) + 0x14 * s
        out += [Be(y, so + 8) + 0x28 * k + 0x24 for k in range(Be(y, so + 4))]
    return out


def motion_ids(y):
    root = Be(y, 8)
    return [(Be(y, Be(y, root + 0x10) + 0x28 * k), Be(y, root + 0x10) + 0x28 * k + 8) for k in range(Be(y, root + 0xC))]


def fix_file(f):
    """One AOTI file in the beta's way (the two fields; a layout-3 shape relaid). Returns how many fields changed."""
    d, n = bytearray(f['data']), 0
    if f['name'].endswith('.ynj') and d[:4] == b'NYOB':
        if Be(d, 0xC) == 3:
            y, f['ptrs'], _ = to_beta(bytes(d), f['ptrs'])
            d = bytearray(y)
        for q in meshset_fields(d):
            v = Be(d, q)
            if v and not v & 0xFFFFFF:
                d[q:q + 4] = d[q:q + 4][::-1]; n += 1
    elif f['name'].endswith('.ynv') and d[:4] == b'NYMA':
        for t, q in motion_ids(d):
            v = Be(d, q)
            if t in SWAPPED_MOTIONS and v:
                d[q:q + 4] = struct.pack('>I', ((v & 0xFFFF) << 16) | (v >> 16)); n += 1
    f['data'] = bytes(d)
    return n


def convert(raw):
    """An AOTI decoration NBL -> (the beta-ready NBL, its files, fields changed)."""
    q = nbl.part(raw)
    fs = files_of(q)
    n = sum(fix_file(f) for f in fs)
    packed = bytearray(pack(fs, q['ver']))
    t = tex_part(raw)
    assert t > 0
    packed[0x20:0x30] = raw[0x20:0x30]          # the picture section's header size, sizes and count, as they were
    return bytes(packed) + decipher_tex(raw, t, q['key']), fs, n


def pictures(raw):
    q = nbl.part(raw)
    t = tex_part(raw)
    tp = nbl.part(raw, t, q['key'], False)
    return [(f['name'], tp['body'][f['pos']:f['pos'] + f['size']]) for f in tp['files']]


def check_one(out, fs, beta_raw, name):
    """The converted NBL reads back: the beta's file names and order, every shape in the beta's layout with big-endian mesh set numbers,
    motion ids in the beta's halves, no picture missing that the beta's own copy has."""
    back = files_of(nbl.part(out))
    beta = files_of(nbl.part(beta_raw))
    assert [f['name'] for f in back] == [f['name'] for f in beta], name
    assert [(f['name'], f['data'], f['ptrs']) for f in back] == [(f['name'], f['data'], f['ptrs']) for f in fs], name
    for f in back:
        if f['name'].endswith('.ynj') and f['data'][:4] == b'NYOB':
            check_shape(f['data'], f['ptrs'], name + '/' + f['name'])
            assert all(Be(f['data'], q) < 0x10000 for q in meshset_fields(f['data'])), (name, f['name'])
        if f['name'].endswith('.ynv') and f['data'][:4] == b'NYMA':
            assert all(Be(f['data'], q) & 0xFFFF == 0 for t, q in motion_ids(f['data']) if t in SWAPPED_MOTIONS), (name, f['name'])
    assert unnamed(out) <= unnamed(beta_raw), (name, sorted(unnamed(out) - unnamed(beta_raw)))


def unnamed(raw):
    """Pictures a shape's list names that the NBL lacks (the game's common ones, eff_bokashi_light, eff_cross: the beta's own copies lack them too)."""
    import re
    named = set()
    for f in files_of(nbl.part(raw)):
        if f['name'].endswith('.ynt'):
            named |= {m.decode() for m in re.findall(rb'([A-Za-z0-9_]+\.xvr)', f['data'])}
    return named - {p for p, _ in pictures(raw)}


def survey():
    rows = []
    for name in NAMES:
        beta_raw = open(original(name), 'rb').read()
        raw = open(os.path.join(AOTI, file_of(name)), 'rb').read()
        out, fs, n = convert(raw)
        check_one(out, fs, beta_raw, name)
        beta = files_of(nbl.part(beta_raw))
        changed = [b['name'] for b, a in zip(beta, fs) if b['data'] != a['data'] or b['ptrs'] != a['ptrs']]
        pics_b, pics_a = dict(pictures(beta_raw)), dict(pictures(out))
        pic_changed = sorted(k for k in set(pics_b) | set(pics_a) if pics_b.get(k) != pics_a.get(k))
        rows.append((name, n, changed, pic_changed, out))
    return rows


def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else 'check'
    if cmd in ('check', 'write'):
        rows = survey()
        for name, n, changed, pics, out in rows:
            print('%-16s fields set the beta\'s way %3d   files that differ from the beta\'s %2d   pictures %d   %s' % (
                name, n, len(changed), len(pics), 'NEWER' if changed or pics else 'same as the beta once converted'))
            for c in changed + ['TEX ' + p for p in pics]:
                print('     ', c)
        newer = [r for r in rows if r[2] or r[3]]
        assert sorted(r[0] for r in newer) == sorted(NEWER), [r[0] for r in newer]
        if cmd == 'write':
            os.makedirs(os.path.join(DATA, BACKUP, 'Object'), exist_ok=True)
            for name, n, changed, pics, out in newer:
                dest = os.path.join(DATA, 'Object', file_of(name))
                keep = os.path.join(DATA, BACKUP, 'Object', file_of(name))
                if not os.path.exists(keep):
                    shutil.copy2(dest, keep)
                with open(dest, 'wb') as f:
                    f.write(out)
                print('wrote', dest, len(out), 'bytes (the beta\'s copy in', keep + ')')
    elif cmd == 'verify':
        bad = 0
        for name in NAMES:
            now = open(os.path.join(DATA, 'Object', file_of(name)), 'rb').read()
            beta_raw = open(original(name), 'rb').read()
            if name in NEWER:
                out, fs, _ = convert(open(os.path.join(AOTI, file_of(name)), 'rb').read())
                ok = now == out
                check_one(now, fs, beta_raw, name)
            else:
                ok = now == beta_raw
            bad += not ok
            print('%-16s %s' % (name, ('AOTI, converted' if name in NEWER else 'the beta\'s') if ok else 'DIFFERS from what this tool writes'))
        print('problems:', bad)
        return 1 if bad else 0
    return 0


if __name__ == '__main__':
    sys.exit(main())
