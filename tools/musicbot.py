"""A fake player at each mission counter (Unsafe Passage, Mad Creatures, Plains Overlord at rank C): starts the mission and reads block 1's
zone archive (020F) the way the game does (82308A7C, 825FB768, 825A4128): script.bin must play the track its zones row names (sheets/music.json)
on EVENT.entr_zone, EVENT.entr_unit and EVENT.entr_unit<map>, and text.bin must be there too. The other blocks' archives are made the same way.
usage: python -I tools/musicbot.py <account json holding a character> [host] [counter=track ...: a track MongoDB was changed to for that counter's rank C block 1]"""
import base64, json, os, struct, sys, tempfile, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nbl
src = open(os.path.join(HERE, 'lootbot.py'), encoding='utf-8').read()
exec(src[:src.index('account = json.load')])          # lootbot's helpers: login, until, packet
SHEETS = os.path.join(os.path.dirname(HERE), 'sheets') + os.sep
sheet = lambda n: json.load(open(SHEETS + n + '.json', encoding='utf-8'))['rows']
MISSIONS, ZONES, DOORS, MUSIC = sheet('missions'), sheet('zones'), sheet('doors'), {r['id']: r for r in sheet('music')}
MOVED = {c['counter']: c.get('moved_to') for c in sheet('counters')}      # where a counter's missions list now (added 2026-12-22)
home = lambda n: n if MOVED.get(n) is None else MOVED[n]
PLAY_BGM = 253
CHANGED = {int(a.split('=')[0]): int(a.split('=')[1]) for a in sys.argv[3:] if '=' in a}


def script_tracks(archive):
    i = archive.find(b'NMLB')
    path = os.path.join(tempfile.gettempdir(), 'musicbot_zone.nbl')
    open(path, 'wb').write(archive[i:])
    a = nbl.read(path)
    files = {f['name']: f for f in a['files']}
    if 'script.bin' not in files and 'text.bin' not in files:
        return {}
    if 'script.bin' not in files or 'text.bin' not in files:
        raise SystemExit('the zone has no script.bin and text.bin: %s' % sorted(files))
    f = files['script.bin']
    sb = a['body'][f['pos']:f['pos'] + f['size']]
    size, packed = struct.unpack('>II', sb[:8])
    tsb = nbl.prs(sb[0x1C:0x1C + packed], size)
    if len(tsb) != size or tsb[:4] != b'TSB2':
        raise SystemExit('script.bin does not unpack to TSB2')
    out, r = {}, 0
    while True:
        at = 0xC + r
        nxt = struct.unpack('>I', tsb[at:at + 4])[0]
        name = tsb[at + 4:at + 0x24].split(b'\0')[0].decode()
        n, = struct.unpack('>I', tsb[at + 0x24:at + 0x28])
        code = struct.unpack('>%dI' % (n // 4), tsb[at + 0x30:at + 0x30 + n])
        k = code.index(PLAY_BGM)
        out[name] = code[k - 4] * 1000 + code[k - 2] if code[k - 1] == 0x61 else None      # push 0, push track, syscall: track = 2nd pop x 1000 + 1st pop
        if nxt == 0:
            return out
        r = nxt


account = json.load(open(SRC, encoding='utf-8'))
base_block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
for counter_no, title in ((0, 'Unsafe Passage'), (2, 'Mad Creatures'), (30, 'Plains Overlord')):
    XUID = 'feedfacec0de%04x' % ((int(time.time() * 7) + counter_no) & 0xFFFF)
    m = next(r for r in MISSIONS if r['counter'] == counter_no and r['rank'] == 'C')
    group = [r for r in MISSIONS if r['counter'] == counter_no and r['group'] == m['group']]
    played = next(r['quest'] for r in group if any(z['quest'] == r['quest'] for z in ZONES))
    first = next(z for z in ZONES if z['quest'] == played and z['zone'] == 0)
    want = CHANGED.get(counter_no, MUSIC[first['music']]['track'])
    block = bytearray(base_block)
    block[:0x40] = 'MUSICBOT'.encode('utf-16-le').ljust(0x40, b'\0')
    g, bag = login(block)
    until(g, '0236')
    g.sendall(packet(8, 0x15, 44))
    door = next(d for d in DOORS if d['counter'] == home(counter_no))
    place = next(z for z in ZONES if z['id'] == door['place'])
    q = packet(8, 0x11, 60)
    q[0x2C] = 1
    q[0x2E:0x38] = struct.pack('<HHHI', place['zone'], place['map'], door['entry'], door['counter'])
    g.sendall(q)
    until(g, '0236')
    g.sendall(packet(8, 0x15, 44))
    g.sendall(packet(0xC, 5, 48))
    until(g, '0C06')
    q = packet(0xC, 1, 48)
    q[0x2C:0x30] = struct.pack('<I', m['quest'])
    g.sendall(q)
    p = until(g, '0C02')
    if p[0x2C] != 0:
        raise SystemExit('%s would not start' % m['title'])
    q = packet(8, 7, 60)
    q[0x2C:0x30] = struct.pack('<I', m['quest'])
    q[0x30:0x38] = bytes([0xFF] * 8)
    g.sendall(q)
    tracks = script_tracks(until(g, '020F'))
    print('%s block 1 (%s): %s; want %d' % (title, first['id'], tracks, want))
    wanted = {'EVENT.entr_zone', 'EVENT.entr_unit', 'EVENT.entr_unit%04d' % first['map']}
    if want == 0 and tracks:
        raise SystemExit('%s was set to no music, yet plays %s' % (title, tracks))
    if want != 0 and (set(tracks) != wanted or any(t != want for t in tracks.values())):
        raise SystemExit('%s should play track %d on %s' % (title, want, sorted(wanted)))
    until(g, '0236')
    g.sendall(packet(3, 4, 80))
    g.close()
    time.sleep(0.5)
print('music ok')
