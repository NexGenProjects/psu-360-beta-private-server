"""A fake player through a Level Editor mission as its own flags ask (added 2026-12-25; made for Portable 2 Infinity's missions in Clad 6's control room): from
its counter, block by block, it fights only the groups that are out (no waitsFlag, or that flag is on), breaks the boxes that raise flags, takes every key that has come out and
goes to the terminals, and checks that each group raises its flag, that every sliding door and laser fence that waits for something opens, that the way on comes
out, that nothing is out before its time, that the last fight clears the mission, and where it ends. A boss arena's boss (sheets/bosses.json) is started and beaten as its
game would. Dev tool, never shipped.
usage: python -I tools/roomplaybot.py <account json holding a character> <host> <mission[;mission ...]>; PSU_DEV = the server's dev folder (its Missions.json),
PSU_TEST_ROWS = a file with the missions' lists ({"<name> - Enemies": [...], ...}), PSU_LOGIN_PORT, PSU_GAME_PORT;
PSU_BOT_XUID and PSU_KEEP_CHARACTER=1 play with a character the server holds (a level 1 one can't scratch the harder bosses); PSU_BREAK_BOXES=1 breaks every box that is out from the start too"""
import json, os, socket, struct, subprocess, sys, time

if ';' in sys.argv[3]:
    sys.exit(max([subprocess.call([sys.executable, '-X', 'utf8', __file__] + sys.argv[1:3] + [n]) for n in sys.argv[3].split(';')]))
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
src = open(os.path.join(HERE, 'layoutbot.py'), encoding='utf-8').read()
part = src[src.index('def recv_exact'):src.index('def wanted')] + src[src.index('def hit('):src.index('def enter(')]      # its wire, login and hits
import base64, nbl                                                      # noqa: E401,E402
SRC, HOST, NAME = sys.argv[1:4]
XUID = os.environ.get('PSU_BOT_XUID') or 'feedfacecafe%04x' % (int(time.time() * 10) & 0xFFFF)
if os.environ.get('PSU_KEEP_CHARACTER'):          # the account is there already (its level, its weapon): no character is made
    part = part.replace("    g.sendall(q)\n    g.sendall(packet(2, 0x0B, 52))\n    until(g, '0A0A')\n", "    g.sendall(packet(2, 0x0B, 52))\n")
exec(part)
SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
rows_of = lambda f: json.load(open(os.path.join(SHEETS, f + '.json'), encoding='utf-8'))['rows']
M = next(m for m in json.load(open(os.path.join(os.environ['PSU_DEV'], 'Missions.json'), encoding='utf-8'))['missions'] if m['name'] == NAME)
ROWS = json.load(open(os.environ['PSU_TEST_ROWS'], encoding='utf-8'))
QUEST = M['quest']
bad = []


def check(what, ok, more=''):
    if not ok:
        bad.append(what)
        print('  BAD', what, more)


def on(flag):
    """The last word on a map flag in this block: 1205 {flag, 0 on / 1 off}, and the ones the block began with (1202's list isn't looked at)."""
    v = [struct.unpack('<I', p[0x30:0x34])[0] for p in seen[mark:] if cmd(p) == '1205' and struct.unpack('<I', p[0x2C:0x30])[0] == flag]
    return bool(v) and v[-1] == 0


def walk(x, y, z):
    q = packet(5, 3, 0x70)
    q[0x2C:0x30] = struct.pack('<I', GID)
    q[0x44:0x50] = struct.pack('<fff', x, y, z)
    g.sendall(q)
    quiet(0.12)


def go(quest, zone, map_id, entry):
    q = packet(8, 7, 60)
    q[0x2C:0x36] = struct.pack('<IHHH', quest, zone, map_id, entry)
    g.sendall(q)
    until(g, '0236')
    return next(p for p in reversed(seen) if cmd(p) == '020F')


BOSSES = {r['place']: r for r in rows_of('bosses')}


def fight_boss(r):
    """What the game's boss gate and boss say (bossbot.py): made (1105), may it start (1112, answered 1113), ready (1102), its first scene over (1106); then hits on it until one of them
    is its death. The number of hits, 0 when it would not fall."""
    name = bytes([2, 4, 0, 0, 0x64, 0, r['boss'], 0xFF, 0xFF, 0xFF, 0, 0])
    def say(sub, size, tail=b''):
        q = packet(0x11, sub, size)
        q[0x2C:0x38] = name
        q[0x38:0x38 + len(tail)] = tail
        g.sendall(q)
    say(5, 0x44, struct.pack('<3f', *r['pos']))
    say(0x12, 0x38)
    until(g, '1113')
    say(2, 0x40, struct.pack('<IHH', 0, 1, 0))
    say(6, 0x38)
    quiet(1.0)
    for n in range(1, 30001):
        at = len(seen)
        if hit(r['hit_ids'][0] + 2) & 0x20000 or any(cmd(p) in ('1109', '110A', '110B') and p[0x48] == 3 for p in seen[at:]):      # the others' death is a message of its own, kind 3
            return n
    return 0


door = next(d for d in rows_of('doors') if d['counter'] == M['counter'])
lobby = next(z for z in rows_of('zones') if z['id'] == door['place'])
g = login()
quiet()
q = packet(8, 0x11, 60)
q[0x2C] = 1
q[0x2E:0x38] = struct.pack('<HHHI', lobby['zone'], lobby['map'], door['entry'], M['counter'])
g.sendall(q)
until(g, '0236')
g.sendall(packet(8, 0x15, 44))
g.sendall(packet(0xC, 5, 48))
until(g, '0C06')
q = packet(0xC, 1, 48)
q[0x2C:0x30] = struct.pack('<I', QUEST)
g.sendall(q)
if until(g, '0C02')[0x2C]:
    raise SystemExit('%s: the counter refused the mission' % NAME)
total = 0
for bi, b in enumerate(M['blocks']):
    mark = len(seen)
    zone = go(QUEST, 0xFFFF, 0xFFFF, 0xFFFF) if bi == 0 else go(QUEST, b['zone'], b['mapId'], 0)
    g.sendall(packet(8, 0x14, 44))
    until(g, '1202')
    here = lambda k: [x for x in M[k] if x['place'] == b['place']]
    groups, slug = here('enemies'), b['place'].rsplit('-', 1)[0] + '-'
    row = {r['_id']: r for r in ROWS[NAME + ' - Enemies'] if r['block'] == bi + 1}
    ways = {r['_id']: r for r in ROWS[NAME + ' - Doors'] if r['block'] == bi + 1}
    name, got = enemies_in(zone)
    check('block %d: %d groups in its enemy file' % (bi + 1, len(groups)), len(got) == len(groups), len(got))
    at, base = [], 0
    for waves in got:
        at.append(base)
        n = sum(c for w in waves for _, c in w)
        base += 30 if (n if len(waves) > 1 else max(sum(c for _, c in w) for w in waves)) > 9 else 10
    left, keys = list(range(len(groups))), here('keys')
    waits = {r['_id']: r['waitsFlag'] for r in row.values() if r.get('waitsFlag')}
    waits.update({r['_id']: f for r in ways.values() for f in r.get('afterFlags') or []})
    check('block %d: nothing is out before its time' % (bi + 1), not any(on(f) for f in waits.values()), {i: f for i, f in waits.items() if on(f)})
    lifts = {r['_id']: r for r in ROWS.get('boxes ' + NAME, []) if r['block'] == bi + 1 and r.get('raisesFlag')}
    broke = asked = 0
    holds = {k['box'] for k in keys if k.get('box')}     # and one that has a key in it, which lies there then
    for k, x in enumerate(here('boxes')):                # a box that raises a flag is broken: 0x400 + the spawns' sizes + its place (Lobby.NumberBoxes)
        if x['id'] in lifts and not lifts[x['id']].get('waitsFlag') or x['id'] in holds:
            for _ in range(12):
                hit(0x400 + base + k)
        elif os.environ.get('PSU_BREAK_BOXES') and x.get('showFlag', 32) == 32:      # every box that is out from the start breaks
            broke += any(hit(0x400 + base + k) & 0x20000 for _ in range(12))
            asked += 1
    if asked:
        check('block %d: every box breaks' % (bi + 1), broke == asked, '%d of %d' % (broke, asked))
        print('  block %d: %d of %d boxes broke' % (bi + 1, broke, asked))
    quiet(0.3)
    for turn in range(60):
        did = False
        for i in list(left):
            r = row[groups[i]['id'].replace(slug, '', 1)]
            if r.get('waitsFlag') and not on(r['waitsFlag']):
                continue
            n = sum(c for w in got[i] for _, c in w)
            for e in range(n):
                for _ in range(6000):
                    if hit(0x400 + at[i] + e + 1) & 0x20000:
                        break
                else:
                    raise SystemExit('%s block %d: enemy %d of %s would not go down' % (NAME, bi + 1, e + 1, groups[i]['id']))
            total += n
            quiet(0.25)
            left.remove(i)
            did = True
            if r.get('raisesFlag'):
                check('block %d: %s raises its flag %d' % (bi + 1, r['_id'], r['raisesFlag']), on(r['raisesFlag']))
        for k in list(keys):
            if (k.get('after') or k.get('box')) and not on(k['showFlag']):
                continue
            walk(*k['at'])
            keys.remove(k)
            did = True
        for f in here('fences'):
            if f['key'] < 200:
                walk(*f['terminal'])
        for d in here('doors'):
            if d['kind'] == 'door':
                walk(*d['at'])
        if not did:
            break
    check('block %d: every fight came out' % (bi + 1), not left, [(groups[i]['id'], row[groups[i]['id'].replace(slug, '', 1)].get('waitsFlag')) for i in left])
    boss = BOSSES.get(b['place'])
    if boss:
        rounds = fight_boss(boss)
        check('block %d: the boss of %s falls' % (bi + 1, boss['id']), rounds > 0)
        print('  block %d: %s fell after %d hits' % (bi + 1, boss['purpose'].split(' in ')[0], rounds))
        t0 = time.time()
        while time.time() - t0 < 25 and not any(cmd(p) == '0C09' for p in seen):      # the clear comes after its last scene
            quiet(0.5)
    quiet(0.4)
    opened = {struct.unpack('<I', p[0x2C:0x30])[0] for p in seen[mark:] if cmd(p) == '1205' and struct.unpack('<I', p[0x30:0x34])[0] == 0}
    for i, r in ways.items():
        if r['kind'] in ('next', 'end') and r.get('afterFlags'):
            check('block %d: the way %s waits for %s, all on' % (bi + 1, i, r['afterFlags']), all(on(f) for f in r['afterFlags']))
    print('  block %d %s: %d fights, %d enemies in all so far, %d keys left, flags on %s' % (bi + 1, b['map'][6:12], len(groups), total, len(keys), sorted(opened)))
    clear = any(cmd(p) == '0C09' for p in seen)
    last = not any(e['place'] == x['place'] for x in M['blocks'][bi + 1:] for e in M['enemies']) and not any(x['place'] in BOSSES for x in M['blocks'][bi + 1:])
    check('block %d: mission cleared %s' % (bi + 1, last), clear == last, clear)
mark = len(seen)
go(lobby['quest'], lobby['zone'], lobby['map'], 0)
load = next(p for p in reversed(seen) if cmd(p) == '0205')
back = struct.pack('<3f', *door['back'])
check('it ends in the control room', struct.unpack('<II', load[0x30:0x38]) == (lobby['zone'], lobby['map']) and any(back in p for p in seen[mark:]))
print('PASS' if not bad else 'FAIL', NAME, total, 'enemies', bad)
sys.exit(bool(bad))
