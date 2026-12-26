"""Healing pads (server/Servers/LobbyPads.cs, added 2026-12-25): six fake players on a practice server that reads a throwaway database copy. Full health, hurt over several beats, off the pad and at the
edge of its reach, messages too fast, naming others, two and six at once, knocked out, the same spot in another block, a block's return and a player who joins late, forged messages.
usage: python -B -X utf8 tools/padbot.py <account json holding a character> <host> <mission[;mission]> (PSU_PAD_DB = the database base name, PSU_MONGO its server, MELTY_NET_DIR the server's data)"""
import os, sys, subprocess
if ';' in sys.argv[3]: sys.exit(max([subprocess.call([sys.executable, '-B', '-X', 'utf8', __file__] + sys.argv[1:3] + [n]) for n in sys.argv[3].split(';')]))
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
from mission_drops import Mongo
s_ = open(os.path.join(HERE, 'sixbot.py'), encoding='utf-8').read(); s_ = s_[:s_.index('# ---------- login: six')]; exec(compile(s_, 'sixbot', 'exec'))
c_ = open(os.path.join(HERE, 'sixbot.py'), encoding='utf-8').read(); exec(compile(c_[c_.index('def place_of('):c_.index('def heal_round')], 'sixbot', 'exec'))
Player.rd.__defaults__ = (30,); Player.until.__defaults__ = (30,)
NAME = sys.argv[3]; DB = os.environ['PSU_PAD_DB']; host, _, port = os.environ['PSU_MONGO'].split('//')[-1].partition(':'); mg = Mongo('127.0.0.1', int(port))
M = next(m for m in mg.find(DB + '-Missions', 'Missions') if m['_id'] == NAME); B = sorted(mg.find(DB + '-Missions', NAME + ' - Blocks'), key=lambda b: b['block']); QUEST = M['quest']
EVERY = 3.0; checks = []
PADS = [dict(o) for o in M['objects'] if o['kind'] == 'heal']
WAIT = json.loads(os.environ.get('PSU_PAD_WAIT', 'null'))      # raw pads of a test build: {block, pads: [[x, y, z]], switches: [[x, y, z]], want: [[is it there]], say: [text]}


def ok(what, good, more=''):
    checks.append(good); print(('ok   ' if good else 'BAD  ') + what + (' (%s)' % (more,) if more != '' else ''))


def walk(P, x, y, z):
    q = packet(5, 3, 0x70); q[0x2C:0x30] = struct.pack('<I', P.gid); q[0x44:0x50] = struct.pack('<fff', x, y, z); P.send(q); P.at = (x, y, z)


def blow(P, by):
    """an enemy's hit on the player, as their game reports it: (damage, health left) or None"""
    q = packet(0xE, 0, 136); q[0x2C:0x30] = struct.pack('<I', 1); q[0x44:0x50] = struct.pack('<III', by, P.id, 0); q[0x64:0x70] = struct.pack('<fff', *P.at); P.send(q)
    while True:
        try: p, _ = P.until('0E07', 1.5)
        except (socket.timeout, TimeoutError): return None
        u = lambda a: struct.unpack('<I', p[0x30 + a:0x34 + a])[0]
        if (u(0x14), u(0x18)) == (by, P.id): break      # not another's hit or heal
    P.hp = u(0x3C); return u(4), P.hp, u(0x34)


def hurt(P, below, over=0):
    """hit until health is under that share of the full"""
    P.drain(.05)
    for _ in range(400):
        for e in ENEMIES:
            r = blow(P, e)
            if r and r[2] & 1 and P.full is None: P.full = r[0] + r[1] if r[1] else None
            if r and r[2] & 1 and P.hp < P.full * below: return P.hp > P.full * over
    fail('no enemy hurts ' + str(P))


def pad(P, who=None, count=None, action=9, size=0x70, kind=50):
    q = packet(0xF, 0xA, size); q[0x2C:0x38] = struct.pack('<hhhhI', 0, 0, 12, -1, 0xFFFFFFFF); q[0x38:0x44] = b'\xff' * 12
    ids = [P.id] if who is None else who; q[0x44:0x5C] = struct.pack('<6I', *(ids + [0xFFFFFFFF] * 6)[:6])
    q[0x68:0x6C] = struct.pack('<HBB', kind, action, len(ids) if count is None else count); P.send(q)


def heard(P, wait=0.5):
    """what came in the meantime: [('hp', who, given, left, status, attack flags)], [('light', who)] in order"""
    out = []
    for p in P.drain(wait):
        if cmd(p) == '0E07':
            u = lambda a: struct.unpack('<I', p[0x30 + a:0x34 + a])[0]; out.append(('hp', u(0x18), u(4), u(0x3C), u(0x34), u(0x54), u(0x14), u(0x2C)))
        if cmd(p) == '0111': out.append(('light', struct.unpack('<I', p[0x2C:0x30])[0], struct.unpack('<I', p[0x30:0x34])[0], p[0x34], struct.unpack('<I', p[0x38:0x3C])[0]))
    return out


def beat(P, everyone, others=()):
    """one message on the pad, and exactly what must come of it, by Sega's numbers"""
    want = min(P.full * 10 // 100, P.full - P.hp) if 0 < P.hp < P.full else 0; pad(P, [P.id] + list(others)); mine = heard(P); good = True
    if want:
        P.hp += want; line = ('hp', P.id, want, P.hp, 0, 0, P.id, P.hp); good = mine == [line, ('light', P.gid, P.id, 4, 0)]
        for o in everyone:
            if o is not P: good = heard(o, .1) == [line] and good
    else: good = mine == [] and all(heard(o, .1) == [] for o in everyone if o is not P)
    return good, want, mine


def enter(P, b, entry, first, member=True):
    if first: P.until('0236')
    else: warp(P, QUEST, b['block'] - 1, int(b['map'][8:12]), entry)
    P.loaded(mission=True, member=member); P.id = P.lid(); P.at = (0, 0, 0); P.hp = P.full


def clock(P): time.sleep(max(0, getattr(P, 'next', 0) - time.time())); P.next = time.time() + EVERY


players = [Player(n) for n in range(1, 7)]
for P in players: login(P, True); P.full = P.hp = None
A, C, D, E, F, G = players; five = players[:5]
invite_all(A, five[1:]); check_party(players, [five])
for P in five: to_counter(P, M['counter'])
q = packet(0xC, 1, 48); q[0x2C:0x30] = struct.pack('<I', QUEST); A.send(q)
if A.until('0C02')[0][0x2C]: fail('the mission could not start')
for P in five[1:]: P.until('1015')
BL = WAIT['block'] if WAIT else PADS[0]['block']; mark = os.path.getsize(LOG)
warp(A, QUEST, 0xFFFF, 0xFFFF, 0xFFFF); A.loaded(mission=True); A.id = A.lid()
for P in five[1:]: enter(P, None, 0, True)
for n in range(2, BL + 1):
    for i, P in enumerate(five): enter(P, B[n - 1], 0, False, i > 0)
for P in five: P.id = P.lid(); P.drain(.6)
print(NAME, 'block', BL, 'players', [P.id for P in five])
if WAIT:
    [walk(P, *WAIT['pads'][0]) for P in (A, C)]; hurt(A, .2, .02); hurt(C, .5, .02); [o.drain(.3) for o in five]; print('   full health', A.full, 'now', A.hp)
    for turn, want in enumerate(WAIT['want']):      # want[i]: is pad i there after that many switches
        if turn: walk(A, *WAIT['switches'][turn - 1]); pad(A, action=20, kind=5); A.drain(.6); [o.drain(.1) for o in five[1:]]
        for at, there in zip(WAIT['pads'], want):
            walk(A, *at); clock(A); h = A.hp
            if A.hp > .8 * A.full: hurt(A, .5, .02); [o.drain(.1) for o in five]; h = A.hp
            if there: g, w, m = beat(A, five); ok('%s, pad at %s: healed' % (WAIT['say'][turn], at[0]), g and w > 0, w)
            else: pad(A); m = heard(A); ok('%s, pad at %s: nothing' % (WAIT['say'][turn], at[0]), m == [] and all(heard(o, .05) == [] for o in five[1:]), m)
else:
    X = PADS[0]; at = (X['x'], X['y'], X['z']); print('   pad', X['id'], at)
    walk(A, *at); time.sleep(.2); pad(A); m = heard(A); ok('full health: nothing', m == [] and all(heard(o, .1) == [] for o in five[1:]), m)
    while not hurt(A, .45, .02): fail('knocked out too early: run again')
    [o.drain(.1) for o in five]; print('   full health', A.full, 'now', A.hp); A.next = time.time() + EVERY; n = 0; row = [A.hp]; good = True
    while A.hp < A.full: clock(A); g, w, m = beat(A, five); good = good and g and w > 0; row.append(A.hp); n += 1; (g and w) or print('   ', w, m)
    ok('hurt, on the pad: 10%% (%d) each 3 s, everyone hears it, the light only the healed' % (A.full * 10 // 100), good, row)
    clock(A); ok('full again: nothing', beat(A, five)[0])
    hurt(A, .7, .02); [o.drain(.1) for o in five]
    for far, says in ((150.5, False), (149.5, True)):
        walk(A, at[0] + far * .6, at[1], at[2] + far * .8); time.sleep(.1); clock(A)
        if says: g, w, m = beat(A, five); ok('%.1f away: healed' % far, g and w > 0, w)
        else: pad(A); m = heard(A); ok('%.1f away: nothing' % far, m == [], m)
    walk(A, at[0], at[1] + 160, at[2]); clock(A); pad(A); ok('160 above it: nothing', heard(A) == [])
    walk(A, *at); hurt(A, .5, .02); [o.drain(.1) for o in five]; clock(A); t = time.time(); got = 0
    for _ in range(90): pad(A); got += sum(x[0] == 'hp' for x in heard(A, .08))
    got += sum(x[0] == 'hp' for x in heard(A, .5)); el = time.time() - t; A.hp += got * (A.full * 10 // 100)
    ok('90 messages in %.1f s: %d heals' % (el, got), got <= 1 + (el + .75) / 3 and got >= 1 + int((el - .3) / 3 - .01)); [o.drain(.1) for o in five]; A.next = time.time() + 6
    # others named, forged
    walk(C, *at); hurt(C, .5, .02); hurt(A, .5, .02); [o.drain(.1) for o in five]; clock(A); clock(C)
    pad(A, [C.id]); ok("naming only another player: nobody healed", heard(A) == [] and heard(C, .1) == [])
    g, w, m = beat(A, five, [C.id, 0x2B]); ok('naming himself, another and a partner: he alone, once', g and w > 0, (w, m))
    clock(A); bad = [dict(count=0), dict(count=7), dict(action=8), dict(size=0x6C), dict(who=[0xFFFFFFFF] * 6)]
    for b in bad: pad(A, **b)
    ok('count 0, count 7, another action, too short, nobody named: nothing', heard(A) == [])
    # two at once
    clock(A); clock(C); h = (A.hp, C.hp); pad(A); pad(C); ma, mc = heard(A), heard(C, .1); wa, wc = [min(P.full // 10, P.full - P.hp) for P in (A, C)]; A.hp += wa; C.hp += wc
    ok('two at once: both healed, both hear both', sorted(x[1:4] for x in ma if x[0] == 'hp') == sorted([(A.id, wa, A.hp), (C.id, wc, C.hp)]) == sorted(x[1:4] for x in mc if x[0] == 'hp') and [x for x in ma if x[0] == 'light'] == [('light', A.gid, A.id, 4, 0)] and [x for x in mc if x[0] == 'light'] == [('light', C.gid, C.id, 4, 0)], (h, A.hp, C.hp))
    # knocked out
    walk(D, *at)
    while D.hp is None or D.hp > 0: hurt(D, .001) if D.full else hurt(D, 1)
    [o.drain(.1) for o in five]; clock(D); ok('knocked out: nothing', beat(D, five)[0] and D.hp == 0); D.next = time.time() + 3; clock(D); ok('  nor the next beat', beat(D, five)[0])
    # another block, the same spot
    if len(B) > 1:
        other = next(b for b in B if b['block'] != BL and not any(p['block'] == b['block'] and sum((p[k] - v) ** 2 for k, v in zip('xyz', at)) < 22500 for p in PADS))
        enter(E, other, 0, False); [o.drain(.3) for o in five]; E.full = None; walk(E, *at); hurt(E, .6, .02) if any(e['block'] == other['block'] for e in mg.find(DB + '-Missions', NAME + ' - Enemies')) else None
        [o.drain(.1) for o in five]; clock(E); pad(E); ok('the same spot in block %d, which has no pad there: nothing, there or here' % other['block'], heard(E) == [] and all(heard(o, .1) == [] for o in five if o is not E), E.hp)
        clock(A); hurt(A, .9, .02); [o.drain(.1) for o in five]; g = beat(A, [o for o in five if o is not E])[0]; ok('meanwhile a heal here is not heard there', g and heard(E, .3) == [])
        enter(E, B[BL - 1], 0, False); [o.drain(.4) for o in five]; E.full = None; walk(E, *at); hurt(E, .8, .02); [o.drain(.1) for o in five]; clock(E); g, w, m = beat(E, five); ok('back in the block: healed', g and w > 0, w)
    # someone who joins late
    invite_all(A, [G]); time.sleep(.3); to_counter(G, M['counter']); q = packet(0xC, 1, 48); q[0x2C:0x30] = struct.pack('<I', QUEST); G.send(q)
    try: G.until('0C02', 3)
    except (socket.timeout, TimeoutError): pass
    warp(G, QUEST, *((0xFFFF,) * 3)); G.loaded(mission=True, member=True); G.id = G.lid()
    for n in range(2, BL + 1): enter(G, B[n - 1], 0, False)
    G.drain(.6); [o.drain(.3) for o in five]; G.full = None; walk(G, *at); hurt(G, .8, .02); [o.drain(.1) for o in five]; clock(G); g, w, m = beat(G, players); ok('joined late (player %d): healed, all six hear it' % G.id, g and w > 0, w)
    # six at once (the one who is down stays down)
    six = [P for P in players if P is not D]
    for P in six:
        walk(P, *at)
        if P.hp is None or P.hp > P.full * .7: hurt(P, .7, .02)
    [o.drain(.1) for o in players]; time.sleep(3.2); want = {}
    for P in players: pad(P)
    for P in six: w = min(P.full // 10, P.full - P.hp); P.hp += w; want[P.id] = (w, P.hp)
    good = True
    for P in players:
        h = heard(P, .3); good = good and {x[1]: x[2:4] for x in h if x[0] == 'hp'} == want and [x[1] for x in h if x[0] == 'light'] == ([P.gid] if P in six else [])
    ok('all six on it at once: five healed once each, the one who is down not', good, want)
said = [l for l in log_since(0).splitlines() if ' WARN ' in l or 'ERROR' in l or 'xception' in l]
[print('   ', l[:200]) for l in said if "beta's disc" not in l][:8]
for P in players: P.g.close()
print('PASS' if all(checks) else 'FAIL', NAME, sum(checks), 'of', len(checks)); sys.exit(not all(checks))
