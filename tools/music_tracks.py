"""Write sheets/music_tracks.json: every track the game's sound.play_bgm can play (its {id, file} table at 8202DAD8, 0x68 rows, read from the
unpacked psu_demo.pe, file offset = VA - 0x82000000) and whether the beta's package holds the file (its .adx names, searched in the package's
bytes). Dev tool, never shipped. usage: python -I tools/music_tracks.py <psu_demo.pe> <the game's package file>"""
import json, os, re, struct, sys

PE, PKG = sys.argv[1], sys.argv[2]
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BASE, TABLE, ROWS = 0x82000000, 0x8202DAD8, 0x68
NAMES = {'AREA_GRASS': 'Raffon Meadow', 'AREA_LINEARLINE': 'Linear Line', 'AREA_RELICS1': 'Relics 1', 'AREA_RELICS2': 'Relics 2',
         'GUARDIANS_CITY': 'Guardians Colony', 'PALM_CITY': 'Parum city', 'NEWDAIZ_CITY': 'Neudaiz city', 'MOTWOB_CITY': 'Moatoob city', 'BOSS_DRAGON': 'De Ragan fight',
         'MYROOM': 'Your Room', 'AREA_TRAIN': 'Train', 'GUARDIANS': 'Guardians'}
pe = open(PE, 'rb').read()
on_disc = set()
with open(PKG, 'rb') as f:
    while True:
        b = f.read(1 << 24)
        if not b:
            break
        on_disc |= {m.group().decode() for m in re.finditer(rb'xa_[A-Za-z0-9_]+\.adx', b)}
rows = []
for i in range(ROWS):
    track, ptr = struct.unpack('>II', pe[TABLE - BASE + i * 8:TABLE - BASE + i * 8 + 8])
    if not BASE <= ptr < BASE + len(pe):
        continue
    file = pe[ptr - BASE:ptr - BASE + 64].split(b'\0')[0].decode('ascii')
    stem = file[3:-4]
    rows.append({'id': 'track-%d' % track, 'track': track, 'file': file, 'name': NAMES.get(stem, stem.replace('_', ' ').title()),
                 'on_disc': file in on_disc, 'source': 'psu_demo.pe 8202DAD8 row %d; on_disc from the package' % i})
extra = sorted(on_disc - {r['file'] for r in rows})
json.dump({'sheet': 'music_tracks',
           'about': "Every track the game's script command sound.play_bgm (syscall 253, 822F85B0) can play: one row = one id of its table at 8202DAD8. on_disc: the beta's package holds the file; a track whose file is missing plays nothing. Written into the game folder's dev/Music.json at every start, and checked when a mission's music in MongoDB is changed. Files on the disc that the table never names (jingles and others, which play_bgm can't start): " + ', '.join(extra) + '.',
           'columns': ['id', 'track', 'file', 'name', 'on_disc', 'source'], 'rows': rows}, open(os.path.join(ROOT, 'sheets', 'music_tracks.json'), 'w', encoding='utf-8', newline='\n'), indent=1)
print(len(rows), 'tracks,', sum(r['on_disc'] for r in rows), 'on the disc')
