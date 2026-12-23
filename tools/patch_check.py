"""Original-bytes check for game patch rows (added 2026-12-22).

A patch row (sheets/game_patch.json or a tools/*_patch.py row) may carry "original": the hex of the bytes the game has at the
row's address before the patch, exactly as many bytes as the row writes. Xenia's patch file can't check them, so preflight and
gen do it against the beta program image ~/psu-work/xex/psu_demo.pe (file offset = address - 0x82000000): a row whose original
doesn't match the game (or whose length differs from what it writes) is refused. A code cave row's original is its zeros.
"""
import os
import re

PE = os.path.join(os.path.expanduser('~'), 'psu-work', 'xex', 'psu_demo.pe')
BASE = 0x82000000
SIZES = {'be8': 1, 'be16': 2, 'be32': 4, 'be64': 8, 'f32': 4, 'f64': 8}


def written(r):
    """How many bytes the row writes, or None when it can't be told (string types)."""
    t = r['type']
    if t in SIZES:
        return SIZES[t]
    if t == 'bytes':
        return len(r['value']) // 2
    if t == 'array':
        return r['max_len'] + 1        # gen.py pads the text with NULs to max_len + 1
    return None


def image():
    return open(PE, 'rb').read() if os.path.exists(PE) else None


def problems(rows, img, where='game_patch'):
    """Every row with "original": the length matches what it writes and the game has those bytes. Returns a list of messages."""
    out = []
    if img is None and any('original' in r for r in rows):      # added 2026-12-22: no program image means no row was checked; say so (gen refuses)
        out.append('%s: %s is missing, so the "original" bytes of %d row(s) could not be checked against the game'
                   % (where, PE, sum('original' in r for r in rows)))
    for r in rows:
        if 'original' not in r:
            continue
        o = r['original']
        name = '%s / %s / original' % (where, r.get('id', '?'))
        if not isinstance(o, str) or not re.fullmatch(r'(?:[0-9A-Fa-f]{2})+', o):
            out.append('%s: hex bytes, an even number of digits' % name)
            continue
        n = written(r)
        if n is not None and len(o) // 2 != n:
            out.append('%s: %d bytes, but the row writes %d' % (name, len(o) // 2, n))
            continue
        if img is None:
            continue
        at = int(r['address'], 16) - BASE
        if at < 0 or at + len(o) // 2 > len(img):
            out.append('%s: %s is outside the program' % (name, r['address']))
            continue
        have = img[at:at + len(o) // 2].hex().upper()
        if have != o.upper():
            out.append('%s: the game has %s there, not %s' % (name, have, o.upper()))
    return out
