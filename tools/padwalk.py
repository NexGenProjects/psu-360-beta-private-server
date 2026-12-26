"""One fake player of level 100 through every healing pad of the missions named: the block's own set file (020F) holds the pad, with Sega's spot, facing and settings, and it heals there (added 2026-12-25).
usage: python -B -X utf8 tools/padwalk.py <account json holding a character> <host> <mission[;mission] | file of names> (environment as padbot.py)"""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__)); a_ = sys.argv[:]; NAMES = [x.strip() for x in (open(a_[3], encoding='utf-8').read().splitlines() if os.path.exists(a_[3]) else a_[3].split(';')) if x.strip()]
t_ = open(os.path.join(HERE, 'padbot.py'), encoding='utf-8').read(); sys.argv = a_[:3] + ['Evacuation']; exec(compile(t_[t_.index('HERE = '):t_.index('players = [Player(n)')].replace('os.path.abspath(__file__)', "os.path.join(HERE,'x')"), 'padbot', 'exec'))
import nbl
sys.path.insert(0, 'E:/psu-work/psuteam'); from segalib import MAP, objs


def pads_in(zone_file):
    """[(x, y, z, facing, settings)] of the type 50 objects of a 020F's set file"""
    a = nbl.part(bytes(zone_file[52:])); f = next(x for x in a['files'] if x['name'] == 'set_r0.rel'); d = bytes(a['body'][f['pos']:f['pos'] + f['size']]); out = []
    for i in range(0, len(d) - 0x34, 4):      # an object of the list is 0x34 bytes: type +4 ... position +0x14, rotation +0x20, settings' size +0x2C, their place +0x30 (823C74E0)
        if struct.unpack_from('>I', d, i + 0x2C)[0] == 0x24 and struct.unpack_from('>H', d, i + 6)[0] == 50 or struct.unpack_from('>I', d, i + 0x2C)[0] == 0x24 and 50 in struct.unpack_from('>10H', d, i)[:10]:
            p = struct.unpack_from('>I', d, i + 0x30)[0] - f['pos']; x = struct.unpack_from('>6f', d, i + 0x14)
            if 0 < p < len(d) - 0x23: out.append((x[0], x[1], x[2], x[4], d[p:p + 0x24].hex()))
    return out


P = Player(7); login(P, True); P.g.close(); time.sleep(4)
doc = next(d for d in mg.find(DB, 'PSU') if d['_id'] == P.xuid); ch = doc['characters']; ch[0]['level'] = 100; ch[0]['exp'] = 99999999; mg.set(DB, 'PSU', P.xuid, {'characters': ch}); j = os.path.join(DATA, 'accounts', P.xuid + '.json')
if os.path.exists(j): os.remove(j)
login(P, False); P.full = P.hp = None; seen = []; all_ = 0
rd = P.rd
def keep(timeout=30):
    p = rd(timeout)
    if cmd(p) == '020F': seen.append(p)
    return p
P.rd = keep
for NAME in NAMES:
    M = next(m for m in mg.find(DB + '-Missions', 'Missions') if m['_id'] == NAME); B = sorted(mg.find(DB + '-Missions', NAME + ' - Blocks'), key=lambda b: b['block']); QUEST = M['quest']; FI = {e['block'] for e in mg.find(DB + '-Missions', NAME + ' - Enemies')}
    if not any(o['kind'] == 'heal' for o in M.get('objects') or []): print('     ' + NAME + ': no pad'); continue
    to_counter(P, M['counter']); q = packet(0xC, 1, 48); q[0x2C:0x30] = struct.pack('<I', QUEST); P.send(q)
    if P.until('0C02')[0][0x2C]: ok(NAME + ': could not start', False); continue
    for X in [o for o in M['objects'] if o['kind'] == 'heal']:
        b = X['block']; seen.clear(); warp(P, QUEST, b - 1, int(B[b - 1]['map'][8:12]), 0) if b > 1 else warp(P, QUEST, 0xFFFF, 0xFFFF, 0xFFFF); P.loaded(mission=True); P.id = P.lid(); P.drain(.3); all_ += 1
        sega = next(x for x in objs(MAP[NAME]['source'], MAP[NAME]['blocks'][str(b)]['sega']) if x[0] == 50 and abs(x[2][0] - X['x']) < 1 and abs(x[2][2] - X['z']) < 1); got = pads_in(seen[-1])
        # +3 of the settings isn't read by the game (it is 0 in Sega's, FF in the server's)
        there = any(max(abs(g[0] - sega[2][0]), abs(g[1] - sega[2][1]), abs(g[2] - sega[2][2])) < .01 and abs((g[3] - sega[3][1] + 180) % 360 - 180) < .1 and g[4][:6] + g[4][8:] == sega[4].hex()[:6] + sega[4].hex()[8:] for g in got)
        walk(P, X['x'], X['y'], X['z']); more = 'no enemy in the block to be hurt by'; good = there; mark = os.path.getsize(LOG); P.full = None
        if b in FI:
            r = None
            for e in range(0x401, 0x406):
                r = blow(P, e)
                if r and r[2] & 1: break
            if r and r[2] & 1 and r[1]: P.full = r[0] + r[1]; clock(P); g, w, m = beat(P, []); good = good and g and w > 0; more = 'hit for %d of %d, healed %d' % (r[0], P.full, w)
            else: more = 'too strong to be hurt here'
        if P.full is None: clock(P); pad(P); good = good and heard(P) == [] and 'none is there' not in log_since(mark)
        ok('%s, block %d: Sega\'s pad in the set file%s' % (NAME, b, '' if there else ' NOT'), good, more if there else (sega[2:5], got))
    P.say('/colony'); P.until('021B'); P.arrive(); P.drain(.3)
print('PASS' if all(checks) else 'FAIL', sum(checks), 'of', all_, 'pads')
