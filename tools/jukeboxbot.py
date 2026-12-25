"""A fake player at the Jukebox of Your Room (added 2026-12-24): opens it, checks the 1325 flags against sheets/jukebox.json and the files the
server's game folder has, picks the last song, tries one that isn't there, leaves and comes back: the room must still play the pick.
usage: python -I tools/jukeboxbot.py <account json holding a character> <host> <the game's DATA folder>   (a test server with json storage only)"""
import json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import jukebox_patch
src = open(os.path.join(HERE, 'roombot.py'), encoding='utf-8').read()
exec(src[:src.index('# the game\'s own chat packet')].replace('feedfacecafe0003', 'feedfacecafe0a1b'))
exec(src[src.index('def say(text)'):src.index('g.sendall(packet(2, 0x1D, 48))')])
SHEET, DATA = json.load(open(os.path.join(HERE, '..', 'sheets', 'jukebox.json'), encoding='utf-8')), sys.argv[3]
ROWS, PLAY = SHEET['rows'], 0x14


def ask(kind, value=0):
    """C2S 130D as the room's windows send it (823611B8)."""
    q = packet(0x13, 0x0D, 0x44)
    q[0x30:0x34], q[0x38:0x3C] = struct.pack('<I', kind), struct.pack('<I', value)
    g.sendall(q)


def song():
    while True:
        p, _ = until(g, '130E')
        if struct.unpack('<I', p[0x30:0x34])[0] == PLAY:
            return struct.unpack('<I', p[0x38:0x3C])[0]


def room():
    say('/room'); until(g, '021B'); enter(g); g.sendall(packet(0x13, 0x28, 48)); until(g, '130A')


room()
ask(0x17)
p, _ = until(g, '1325')
want = bytes(jukebox_patch.shown(SHEET, r) and os.path.exists(os.path.join(DATA, r['file'])) for r in ROWS).ljust(SHEET['slots'], b'\0')
assert len(p) == struct.unpack('<I', p[:4])[0] == 0x30 + SHEET['slots'], len(p)
assert p[0x30:] == want, [i for i in range(len(want)) if p[0x30 + i] != want[i]]
print('1325: %d bytes, %d of %d songs offered' % (len(p), sum(want), len(ROWS)), 'missing in DATA:', [r['file'] for r in ROWS if not os.path.exists(os.path.join(DATA, r['file']))])
last = len(ROWS) - 1
ask(0x18, last)
assert song() == last
print('picked', last, ROWS[last]['title'])
for bad in (len(ROWS), SHEET['slots'], 0xFFFFFFFF):       # the server must stay silent: the next answer is the next good pick's
    ask(0x18, bad)
ask(0x18, 40); assert song() == 40
ask(0x18, last); assert song() == last
print('songs that are not there: no answer, not kept')
g.sendall(packet(2, 0x1D, 48))
p, _ = until(g, '021E')
q = packet(2, 0x1F, 52); q[0x2C:0x34] = struct.pack('<II', struct.unpack('<I', p[0x30:0x34])[0], 0)
g.sendall(q); until(g, '021B'); enter(g)
room()
assert song() == last
print('back in the room it plays', last, 'again')
g.close()
print('jukebox bot ok')
