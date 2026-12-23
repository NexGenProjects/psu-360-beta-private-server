"""A party of fake players fights a boss against a running server: they party up, start the boss's mission at its counter, go into its nest and talk to
the server as the beta's boss gate and boss do (1105 made, 1112 may start, 1102 ready, 1103 finished a move, 0E00 hits), then leave through the exit.
Checks that every game gets the same entrance and moves, from the right groups of boss_moves, an aim before each, and the death at 0 HP.
First run with BOSSBOT_PREP=1 and the test server stopped (after one normal run has made the bots) to give them a level (BOSSBOT_LEVEL, 25) and a weapon.
A Gyaos-style boss (added 2026-12-23) is played too when the nest's row in bosses.json is one, in a test copy of the sheets: its own message numbers
(Onmagoug's or Dimmagolus's), sizes and groups of gyaos_moves are checked, and the players and the boss move about between its moves.
usage: python -I tools/bossbot.py <account json holding a character> [host] [players, 5 by default] [rank, C by default] [moves, 8 by default]"""
import os, time, base64, json, random, socket, struct, sys

SRC = sys.argv[1]
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
PLAYERS = int(sys.argv[3]) if len(sys.argv) > 3 else 5
RANK = sys.argv[4] if len(sys.argv) > 4 else 'C'
MOVES = int(sys.argv[5]) if len(sys.argv) > 5 else 8
SLOT, NAME_AT, LEVEL_AT, KIND_AT, NUMBER_AT = 0xC0, 0x10, 0x50, 0x54, 0x56


def recv_exact(s, n):
    b = b''
    while len(b) < n:
        c = s.recv(n - len(b))
        if not c:
            raise SystemExit('connection closed')
        b += c
    return b


def recv_frame(s):
    head = recv_exact(s, 8)
    size = struct.unpack('<I', head[:4])[0]
    return head + recv_exact(s, size - 8)


def recv_packet(s):
    """One message, put back together when it came in 0B pieces (the counter's 0C06 does)."""
    built, have = None, 0
    while True:
        p = recv_frame(s)
        if p[4] != 0x0B:
            return p
        total, at = struct.unpack('<II', p[8:16])
        if at == 0:
            built, have = bytearray(total), 0
        built[at:at + len(p) - 16] = p[16:]
        have += len(p) - 16
        if have >= total:
            return bytes(built)


def cmd(p):
    return '%02X%02X' % (p[4], p[5])


def packet(cat, sub, size, chan=2):
    p = bytearray(size)
    p[0:4] = struct.pack('<I', size)
    p[4], p[5], p[6] = cat, sub, chan
    return p


def until(s, want):
    while True:
        p = recv_packet(s)
        if cmd(p) == '022D':
            s.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want:
            return p


def enter(s):
    s.sendall(packet(2, 0x1C, 44))
    until(s, '0236')


def login(xuid, name):
    account = json.load(open(SRC, encoding='utf-8'))
    block = bytearray(base64.b64decode(account['Characters'][0]['Block']))
    block[:0x40] = name.encode('utf-16-le').ljust(0x40, b'\0')
    s = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_LOGIN_PORT', 12020))), 5)
    recv_packet(s)
    q = packet(2, 0x19, 100)
    q[0x2C:0x2C + 17] = ('X' + xuid).encode()
    s.sendall(q)
    p = recv_packet(s)
    gid, key = struct.unpack('<II', p[0x2C:0x34])
    s.close()
    g = socket.create_connection((HOST, int(__import__('os').environ.get('PSU_GAME_PORT', 12061))), 5)
    g.settimeout(5)
    hello = recv_packet(g)
    my_gid = struct.unpack('<I', hello[0x2C:0x30])[0]
    q = packet(2, 0x0D, 60)
    q[0x2C:0x34] = struct.pack('<II', gid, key)
    g.sendall(q)
    recv_packet(g)
    acc = os.path.join(os.environ['MELTY_NET_DIR'], 'accounts', xuid + '.json')
    made = not os.path.exists(acc) or '"Slot"' not in open(acc, encoding='utf-8').read()
    if made:     # the character is made once; later runs keep it (its level, its weapon)
        q = packet(0x0D, 2, 324)
        q[0x30:0x144] = block
        g.sendall(q)
    g.sendall(packet(2, 0x0B, 52))
    recv_packet(g)
    if made:
        recv_packet(g)
    enter(g)
    q = packet(3, 4, 0x60)
    q[0x3F] = len('/colony')
    q[0x44:0x44 + 14] = '/colony'.encode('utf-16-le')
    g.sendall(q)
    until(g, '021B')
    enter(g)
    return g, gid


def party(p):
    """(own slot, leader slot, [(name, slot number)] of the filled slots) from a 1005."""
    t = p[0x3C:]
    members = []
    for i in range(6):
        at = i * SLOT
        if t[at + KIND_AT] == 1:
            members.append((t[at + NAME_AT:at + NAME_AT + 0x40].decode('utf-16-le').split('\0')[0], t[at + NUMBER_AT]))
    return p[0x2C], p[0x2D], members


def invite(g, target):
    q = packet(0x10, 0x0A, 0x70)
    q[0x2C:0x30] = struct.pack('<I', target)
    g.sendall(q)


def answer(g, invite_packet, yes):
    q = packet(0x10, 0x0C, 0x80)
    q[0x2C:0x3C] = invite_packet[0x2C:0x3C]           # both copy the inviter's id back (8220A4A8)
    q[0x3C] = 1 if yes else 2                         # Yes 82279190 writes 1, No 82279248 2
    q[0x40:0x80] = invite_packet[0x3C:0x7C]
    g.sendall(q)



# ---- the boss fight ----
LOG = os.path.join(os.environ['MELTY_NET_DIR'], 'server.log')
SHEETS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets') + os.sep
sheet = lambda n: json.load(open(SHEETS + n, encoding='utf-8'))['rows']
COUNTER = 30
DOOR = next(d for d in sheet('doors.json') if d['counter'] == COUNTER)
PLACE = next(z for z in sheet('zones.json') if z['id'] == DOOR['place'])
MISSION = next(r for r in sheet('missions.json') if r['counter'] == COUNTER and r['rank'] == RANK)
QUEST = MISSION['quest']
BOSS = sheet('bosses.json')[0]
NEST = next(z for z in sheet('zones.json') if z['id'] == BOSS['place'])
FORM = next((f for f in sheet('dragon_forms.json') if f['boss'] == BOSS['moves']), {'command': '1109', 'first_group': 0})     # a boss with its own think: its packet, its first group (added 2026-12-23)
MOVE, FIRST = FORM['command'], FORM['first_group']
GROUPS = {}
for m in sheet('boss_moves.json'):
    if m['boss'] == BOSS['moves']:
        GROUPS.setdefault(m['group'], set()).add(m['type'])
OWN = [m for m in sheet('boss_moves.json') if m['boss'] == BOSS['moves']]


def motions_of(m):
    """A De Ragnus move's motions as they go out: (second, part, motion)."""
    lists = {(x['part'], x['index']): x['steps'] for x in sheet('boss_motions.json') if x['boss'] == BOSS['moves']}
    if m['type'] == 15:
        return [(t, 1, k) for t, k in lists[3, m['body']]]
    return [(t, p, k) for p, c in enumerate(('head', 'body', 'tail')) for t, k in lists.get((p, m[c]), [])] if m['type'] in (0, 4) else []


GYAOS = BOSS['style'] == 'gyaos'
if GYAOS:                                           # added 2026-12-23
    GROUPS = {}
    for m in sheet('gyaos_moves.json'):
        if m['boss'] == BOSS['moves'] and m['form'] == BOSS['form']:
            GROUPS.setdefault(m['group'], set()).add(m['type'])
    FORM = next(f for f in sheet('gyaos_forms.json') if f['boss'] == BOSS['moves'] and f['form'] == BOSS['form'])
    FIRST = FORM['first_group']
# the message each step comes in: Dimmagolus (row 3) has its own numbers
STEP_CMDS = {11: '111B', 12: '111C', 13: '111D', 18: '111E'} if BOSS['boss'] == 3 else {11: '1116', 12: '1117', 18: '1118'}
ENTRANCE_CMD, PLAIN_CMD = (MOVE, MOVE) if not GYAOS else ('110B', '1119') if BOSS['boss'] == 3 else ('110A', '1114')
MOVE_CMDS = {MOVE} if not GYAOS else {PLAIN_CMD} | set(STEP_CMDS.values())
WHO = {0: 'De Ragnus', 1: 'De Ragan', 2: 'Onmagoug', 3: 'Dimmagolus', 10: 'Zoal Goug'}.get(BOSS['boss'], 'boss %d' % BOSS['boss'])
NAME = bytes.fromhex('02040000640001FFFFFF0000')     # the 12-byte name the beta's gate gave De Ragan in the creator's 0.6.71 run


def log_since(mark):
    with open(LOG, encoding='utf-8', errors='replace') as f:
        f.seek(mark)
        return f.read()


def until_seen(g, want):
    seen = []
    while True:
        p = recv_packet(g)
        seen.append(p)
        if cmd(p) == '022D':
            g.sendall(packet(2, 0x2E, 60))
        if cmd(p) == want or (isinstance(want, set) and cmd(p) in want):
            return p, seen


def boss_msg(sub, size, tail=b''):
    q = packet(0x11, sub, size)
    q[0x2C:0x38] = NAME
    q[0x38:0x38 + len(tail)] = tail
    return q


def action(p):
    if GYAOS:                                       # f32 a distance, seconds, a second time, then seq, kind, step; the message and its size by the step (added 2026-12-23)
        f1, secs, c, seq, kind, step = struct.unpack('<fffIHH', p[0x38:0x4C])
        if kind == 5:
            size = {11: 0x5C + 12 * PLAYERS, 12: 0x60 + 12 * p[0x5C] if len(p) > 0x5C else 0, 13: 0x68, 18: 0x5C}.get(step, 0x4C)
            if cmd(p) != STEP_CMDS.get(step, PLAIN_CMD) or len(p) != size:
                raise SystemExit('step %d came in %s, %d bytes (%s, %d expected)' % (step, cmd(p), len(p), STEP_CMDS.get(step, PLAIN_CMD), size))
            if step == 13:
                want = struct.pack('<4f2i', *FORM['step13'][0], *FORM['step13'][1]) + bytes(FORM['step13'][2])
                if p[0x4C:0x68] != want:
                    raise SystemExit('the tornado carries %s, the form says %s' % (p[0x4C:0x68].hex(), want.hex()))
        return seq, kind, step, f1, secs, []
    count, f1, secs, seq, kind, step = struct.unpack('<IffIHH', p[0x38:0x4C])
    steps = [struct.unpack('<fBB', p[0x4C + 8 * i:0x52 + 8 * i]) for i in range(count)]
    return seq, kind, step, f1, secs, steps


names = ['BOSS%d' % (i + 1) for i in range(PLAYERS)]
LEVEL = int(os.environ.get('BOSSBOT_LEVEL', '25'))     # a party at the level the mission's rank asks for: a level 1 bot can't scratch De Ragan
if os.environ.get('BOSSBOT_PREP'):                  # run once with the test server stopped (it reads the accounts as it starts): the bots' saved
    for i in range(PLAYERS):                        # characters (made at their first login) at that level, holding their first weapon
        acc = os.path.join(os.environ['MELTY_NET_DIR'], 'accounts', 'feedfacecafe0b%02d.json' % (i + 1))
        if os.path.exists(acc):
            a = json.load(open(acc, encoding='utf-8'))
            for c in a['Characters']:
                c['Level'] = LEVEL
                weapon = next((it for it in c['Items'] if it['Type'] == 1), None)
                if weapon:
                    weapon['Equipped'] = 1
            text = json.dumps(a).replace('"/Date(', '"\/Date(').replace(')/"', ')\/"')     # the server's reader wants dates as \/Date(n)\/
            open(acc, 'w', encoding='utf-8').write(text)
    raise SystemExit('bots ready at level %d' % LEVEL)
bots = [login('feedfacecafe0b%02d' % (i + 1), n) for i, n in enumerate(names)]
leader = bots[0][0]
for g, gid in bots[1:]:                             # the leader invites each in turn and waits to see them join
    invite(leader, gid)
    answer(g, until(g, '100A'), True)
    p = until(leader, '1005')
    while len(party(p)[2]) < bots.index((g, gid)) + 1:
        p = until(leader, '1005')
    print('  ', len(party(p)[2]), 'in the party')
print('party of %d: %s' % (PLAYERS, [m[0] for m in party(p)[2]] if PLAYERS > 1 else names))

for g, _ in bots:
    q = packet(8, 0x11, 60)
    q[0x2C] = 1
    q[0x2E:0x38] = struct.pack('<HHHI', PLACE['zone'], PLACE['map'], DOOR['entry'], COUNTER)
    g.sendall(q)
    until(g, '0236')
    g.sendall(packet(0xC, 5, 48))
    until(g, '0C06')
q = packet(0xC, 1, 48)
q[0x2C:0x30] = struct.pack('<I', QUEST)
leader.sendall(q)
if until(leader, '0C02')[0x2C] != 0:
    raise SystemExit('the leader could not start ' + MISSION['title'])
for g, _ in bots[1:]:
    until(g, '1015')
q = packet(8, 7, 60)
q[0x2C:0x30] = struct.pack('<I', QUEST)
q[0x30:0x38] = bytes([0xFF] * 8)
leader.sendall(q)
for g, _ in bots:
    until(g, '0236')
print('%s %s started; all %d in block 1' % (MISSION['title'], RANK, PLAYERS))

mark = os.path.getsize(LOG)
for g, _ in bots:                                   # into De Ragan's nest, as the way in at block 3's end takes them
    q = packet(8, 7, 60)
    q[0x2C:0x30] = struct.pack('<I', QUEST)
    q[0x30:0x36] = struct.pack('<HHH', NEST['zone'], NEST['map'], 0)
    g.sendall(q)
    until(g, '0236')
for i, (g, _) in enumerate(bots):
    g.sendall(packet(8, 0x14, 44) if i == 0 else packet(8, 8, 48))
time.sleep(1)
lids = {}
ports = {'127.0.0.1:%d ' % g.getsockname()[1]: n for (g, _), n in zip(bots, names)}
for line in log_since(mark).splitlines():
    for port, n in ports.items():
        if port + 'entered' in line and 'as player' in line:
            lids[n] = int(line.split('as player ')[1].split()[0])
if len(lids) != PLAYERS:
    print('\n'.join(l for l in log_since(mark).splitlines() if 'entered' in l))
    raise SystemExit('not all %d are in the nest: %s' % (PLAYERS, lids))
print('all in the nest, as players', sorted(lids.values()))

pos = struct.pack('<3f', *[float(v) for v in os.environ['BOSSBOT_POS'].split(',')] if os.environ.get('BOSSBOT_POS') else BOSS['pos'])      # BOSSBOT_POS=x,y,z: the boss made there, to try its close or far moves (added 2026-12-23)
for g, _ in bots:                                   # every game's gate makes the boss and asks to start it
    g.sendall(boss_msg(5, 0x44, pos))
for g, _ in bots:
    g.sendall(boss_msg(0x12, 0x38))
for i, (g, _) in enumerate(bots):
    p, _ = until_seen(g, '1113')
    if p[0x2C:0x38] != NAME:
        raise SystemExit('%s got 1113 naming %s' % (names[i], p[0x2C:0x38].hex()))
print('each game asked to start the fight (1112) and was answered (1113) with the boss named as it asked')
for g, _ in bots:                                   # the gate starts the boss: 1102 kind 1
    g.sendall(boss_msg(2, 0x40, struct.pack('<IHH', 0, 1, 0)))
for i, (g, _) in enumerate(bots):
    p, _ = until_seen(g, ENTRANCE_CMD)
    seq, kind, step, *_ = action(p)
    if kind != 1 or p[0x2C:0x38] != NAME:
        raise SystemExit('%s: the first move was kind %d' % (names[i], kind))
time.sleep(0.5)
sent = len([l for l in log_since(mark).splitlines() if l.endswith('entrance sent')])      # a Gyaos-style boss logs a line of its own too (2026-12-23)
if sent != 1:
    raise SystemExit('the entrance went out %d times' % sent)
print('the entrance (kind 1) reached all %d games, once' % PLAYERS)

last = (1, 0, seq)
for _ in range(int(os.environ.get('BOSSBOT_HURT', '0'))):      # hits before its moves, for those that wait on lost HP (added 2026-12-23)
    q = packet(0xE, 0, 136)
    q[0x2C:0x30] = struct.pack('<I', 1)
    q[0x38 + 0xC:0x38 + 0x14] = struct.pack('<II', lids[names[0]], BOSS['hit_ids'][0] + 2)
    leader.sendall(q)
    until(leader, '0E07')
moves = []
kinds = {}
rand = random.Random(4)
for n in range(MOVES):                              # each game says the boss finished; the next move follows
    if GYAOS and n % 3 == 0:                        # the players run about and the boss turns, so its distance and angle tests come out differently (added 2026-12-23)
        x, z = rand.uniform(-60, 60), rand.uniform(-60, 60)
        for g, gid in bots:
            g.sendall(boss_msg(1, 0x48, struct.pack('<Ifff', rand.randrange(65536), x, 0, z)))
            m = packet(5, 3, 100)
            m[0x2C:0x30] = struct.pack('<I', gid)
            m[0x44:0x50] = struct.pack('<3f', x + rand.uniform(-240, 240), 0, z + rand.uniform(-240, 240))
            g.sendall(m)
    for g, _ in bots:
        g.sendall(boss_msg(3, 0x40, struct.pack('<IHH', last[2], last[0], last[1])))
    got = []
    for i, (g, _) in enumerate(bots):
        p, seen = until_seen(g, MOVE_CMDS)
        if not any(cmd(x) == '1104' for x in seen):
            raise SystemExit('%s got a move without an aim (1104) first' % names[i])
        got.append(action(p))
    if len({a[:3] for a in got}) != 1:
        raise SystemExit('the games got different moves: %s' % got)
    seq, kind, step, f1, secs, steps = got[0]
    group = FIRST if last[0] == 1 else last[1]
    if kind != 5 or step not in GROUPS.get(group, GROUPS[0]) and not (GYAOS and step in (0, 1) and secs == 5) and not (not GYAOS and 'id' in FORM and step in (0, 15) and secs == 5):      # nothing of the group fits: a wait of 5 s
        raise SystemExit('move %d: kind %d type %d is not in group %d' % (n + 1, kind, step, group))
    if BOSS['part_mode'] == 2:                      # De Ragnus: the two heads' and the tail's lists all play, only in steps 0 and 4; step 15 has an air list (added 2026-12-23)
        fits = [m for m in OWN if m['group'] == (group if group in GROUPS else 0) and m['type'] == step and abs(m['seconds'] - secs) < .01 and sorted(steps) == sorted(motions_of(m))]
        if not fits and not (step in (0, 15) and secs == 5 and not steps):
            raise SystemExit('move %d: type %d in group %d has the wrong motions: %s' % (n + 1, step, group, steps))
    moves.append('type %d (%.0f s, %d motions)' % (step, secs, len(steps)))
    kinds[step] = kinds.get(step, 0) + 1
    last = (kind, step, seq)
if GYAOS:
    print('steps played: ' + ', '.join('%d x%d' % k for k in sorted(kinds.items())))
late, _ = bots[-1]                                 # a game that makes the boss after the entrance went out (a late joiner) gets an entrance of its own (added 2026-12-23)
late.sendall(boss_msg(5, 0x44, pos))
late.sendall(boss_msg(0x12, 0x38))
until_seen(late, '1113')
late.sendall(boss_msg(2, 0x40, struct.pack('<IHH', 0, 1, 0)))
while action(until_seen(late, ENTRANCE_CMD)[0])[1] != 1:
    pass
time.sleep(0.5)
if len([l for l in log_since(mark).splitlines() if l.endswith('entrance sent')]) != 1 or log_since(mark).count('entrance for a late player') != 1:
    raise SystemExit('the late game should get one entrance, the others none')
print('a game that made the boss late got its own entrance, once')
print('%d moves, each after all %d reported the last, each from the right group: %s' % (MOVES, PLAYERS, ', '.join(moves)))

hp = int(log_since(mark).split(', HP ')[1].split()[0])
print('%s has %d HP at %s' % (WHO, hp, RANK))
target = BOSS['hit_ids'][0] + 2                     # 0x402, the number in its name
if GYAOS:                                          # hurt it to about a third and play on: the steps it keeps for then (Dimmagolus's tornado) (added 2026-12-23)
    left, tries = hp, 0
    while left > hp * 0.35 and tries < 400:
        tries += 1
        q = packet(0xE, 0, 136)
        q[0x2C:0x30] = struct.pack('<I', 1)
        q[0x38 + 0xC:0x38 + 0x14] = struct.pack('<II', lids[names[0]], target)
        leader.sendall(q)
        for i, (g, _) in enumerate(bots):
            _, seen = until_seen(g, '0E07')
        lines = [l for l in log_since(mark).splitlines() if 'hit:' in l and ' on %X' % target in l and ' left' in l]
        left = int(lines[-1].split(' left')[0].split()[-1]) if lines else hp
    time.sleep(0.5)
    staggers = [l for l in log_since(mark).splitlines() if ' staggered: step ' in l]
    print('hurt to %d HP; staggered %d times: %s' % (left, len(staggers), sorted({int(l.split('staggered: step ')[1]) for l in staggers})))
    kinds = {}
    step = last[1]
    if staggers:                                    # the last thing it was told to do, if the hits staggered it
        step = int(staggers[-1].split('staggered: step ')[1])
    for n in range(MOVES):
        for g, _ in bots:
            g.sendall(boss_msg(3, 0x40, struct.pack('<IHH', 0, 5, step)))
        for i, (g, _) in enumerate(bots):
            while True:                             # past any left from the hits
                p, _ = until_seen(g, MOVE_CMDS)
                got = action(p)
                if got[0] >= seq + 1 + len(staggers) + n:
                    break
        step = got[2]
        kinds[step] = kinds.get(step, 0) + 1
    print('steps played hurt: ' + ', '.join('%d x%d' % k for k in sorted(kinds.items())))
rounds, died = 0, set()
kept = {i: [] for i in range(PLAYERS)}             # everything read while hitting: the clear's flags can come before the last round's 0E07s (added 2026-12-22)
while rounds < 3000 and 'defeated, death sent' not in log_since(mark):
    rounds += 1
    for i, (g, _) in enumerate(bots):
        q = packet(0xE, 0, 136)
        q[0x2C:0x30] = struct.pack('<I', 1)
        q[0x38 + 0xC:0x38 + 0x14] = struct.pack('<II', lids[names[i]], target)
        g.sendall(q)
    for i, (g, _) in enumerate(bots):
        for _ in range(PLAYERS):
            _, seen = until_seen(g, '0E07')
            kept[i] += seen
            if any(cmd(x) in MOVE_CMDS and action(x)[1] == 3 for x in seen):
                died.add(i)
hits = [l for l in log_since(mark).splitlines() if 'hit:' in l and ' on %X' % target in l]
if 'defeated, death sent' not in log_since(mark):
    raise SystemExit(WHO + ' never fell: ' + (hits[-1] if hits else 'no hits logged'))
for i, (g, _) in enumerate(bots):
    while i not in died:
        p, seen = until_seen(g, MOVE_CMDS)
        kept[i] += seen
        if action(p)[1] == 3:
            died.add(i)
if os.environ.get('BOSSBOT_EARLY'):       # the first leaves through the last door while the defeat scene still plays: everyone must have the result already (added 2026-12-23)
    door = next(d for d in sheet('block_doors.json') if d['place'] == NEST['id'] and d['ends'] == 'finish')
    home = next(z for z in sheet('zones.json') if z['id'] == door['to'])
    if ' cleared in ' in log_since(mark):
        raise SystemExit('cleared before the defeat scene could play')
    q = packet(8, 7, 60)
    q[0x2C:0x30] = struct.pack('<I', home['quest'])
    q[0x30:0x36] = struct.pack('<HHH', home['zone'], home['map'], door['entry'])
    leader.sendall(q)
    until(leader, '0236')
    time.sleep(0.5)
    text = log_since(mark)
    n = len([l for l in text.splitlines() if 'mission points, class' in l])
    if n != PLAYERS or text.index(' cleared in ') > text.index('through its last door') + 400:
        raise SystemExit('leaving early: %d of %d results' % (n, PLAYERS))
    print('one left during the defeat scene: all %d had their result first' % n)
    raise SystemExit(0)
for _ in range(320):                       # the clear line comes after the defeat scene (12 s, when the game folder holds it), every player's results and save
    text = log_since(mark)
    if ' cleared in ' in text:
        break
    time.sleep(0.05)
cleared = [l for l in text.splitlines() if ' cleared in ' in l]
got = text.count('Mission clear!') if False else len([l for l in text.splitlines() if 'mission points, class' in l])
if len(cleared) != 1 or got != PLAYERS:
    raise SystemExit('the kill should clear the mission once for all %d: %d clears, %d results' % (PLAYERS, len(cleared), got))
if text.index('defeated, death sent') > text.index(cleared[0]):
    raise SystemExit('the mission cleared before ' + WHO + ' fell')
print('the kill cleared the mission: results for all %d (%s)' % (PLAYERS, cleared[0].split('INFO ')[1][:90]))
print(WHO + ' fell after %d hits (last: %s); its death (kind 3) reached all %d games' % (len(hits), hits[-1].split('hit: ')[1], PLAYERS))

pad = next(t for t in sheet('teleporters.json') if t['place'] == NEST['id'] and t['warp'])
def shows_pad(xs):
    return any(cmd(x) == '1205' and struct.unpack('<I', x[0x2C:0x30])[0] == pad['show_flag'] for x in xs)


# the flag may have come already, read with the last hits' answers (the door opens with the clear, at once). Added 2026-12-22.
if not shows_pad(kept[0]) and not shows_pad(until_seen(leader, '1205')[1]):
    raise SystemExit('the clear did not set flag %d, which shows the way-out pad' % pad['show_flag'])
for i, (g, gid) in enumerate(bots):                 # each steps on the pad that appeared where De Ragan stood
    m = packet(5, 3, 100)
    m[0x2C:0x30] = struct.pack('<I', gid)          # a step names its mover at +0x2C; any other id is the partner's step (0.6.234), added 2026-12-22
    m[0x44:0x50] = struct.pack('<3f', *pad['pos'])
    g.sendall(m)
    e = packet(0xF, 0xA, 112)
    e[0x68:0x6A] = struct.pack('<H', 14)
    g.sendall(e)
    got = until(g, '0503')
    while struct.unpack('<I', got[0x2C:0x30])[0] != struct.unpack('<I', got[0x20:0x24])[0]:
        got = until(g, '0503')                     # others' moves are relayed too; the warp names the player itself
    if any(abs(a - b) > 0.01 for a, b in zip(struct.unpack('<3f', got[0x44:0x50]), pad['to'])):
        raise SystemExit('%s: the way-out pad sent them to %s' % (names[i], struct.unpack('<3f', got[0x44:0x50])))
    if struct.unpack('<I', got[0x30:0x34])[0] != lids[names[i]]:      # 822366B0 finds the player by gid and seat: seat 0 moved only the first in (to 0.6.102)
        raise SystemExit('%s: the warp names seat %d, they are player %d' % (names[i], struct.unpack('<I', got[0x30:0x34])[0], lids[names[i]]))
print('flag %d set for all; the way-out pad took each to the exit at %s, naming each by their seat %s' % (pad['show_flag'], pad['to'], sorted(lids.values())))
boxes = [b for b in sheet('boxes.json') if b['place'] == NEST['id']]
if boxes:                                           # the boxes that appear with the kill break and drop like any box
    mark2 = os.path.getsize(LOG)
    nest_spawns = sum(s['size'] for s in sheet('spawns.json') if s['place'] == NEST['id'])
    for k, b in enumerate(boxes):                   # the game numbers a box 0x400 + the block's spawn sizes + its place (0.6.121: the nest's too, once De Ragan falls)
        q = packet(0xE, 0, 136)
        q[0x2C:0x30] = struct.pack('<I', 1)
        q[0x38 + 0xC:0x38 + 0x14] = struct.pack('<II', lids[names[0]], 0x400 + nest_spawns + k)
        q[0x38 + 0x30:0x38 + 0x3C] = struct.pack('<3f', *b['pos'])
        leader.sendall(q)
        until(leader, '0E07')
    time.sleep(0.5)
    # since the fight began: the last round's hits on 0x402 after De Ragan fell can break the box that takes its number (0x400 + 0 spawns + 2)
    # before this loop does. Added 2026-12-22.
    words = sorted(int(l.rsplit('mark ', 1)[1], 16) for l in log_since(mark).splitlines() if 'boxes: nest-' in l and ' broken, mark ' in l)
    if words != list(range(len(boxes))):
        raise SystemExit('the nest boxes should be marked broken in words 0-%d, got %s' % (len(boxes) - 1, words))
    broke = [l for l in log_since(mark2).splitlines() if 'loot: nest-' in l or ('hit:' in l and ' on %X' % (0x400 + nest_spawns) in l)]
    if not any('loot: ' + b['id'] in log_since(mark2) for b in boxes):
        raise SystemExit('none of the %d nest boxes dropped anything:\n%s' % (len(boxes), '\n'.join(broke)))
    print('%d boxes appeared with the kill; broken, they dropped: %s' % (len(boxes), ', '.join(sorted({l.split('dropped ')[1] for l in log_since(mark2).splitlines() if 'loot: nest-' in l}))))

door = next(d for d in sheet('block_doors.json') if d['place'] == NEST['id'] and d['ends'] == 'finish')
home = next(z for z in sheet('zones.json') if z['id'] == door['to'])
mark = os.path.getsize(LOG)
for g, _ in bots:
    q = packet(8, 7, 60)
    q[0x2C:0x30] = struct.pack('<I', home['quest'])
    q[0x30:0x36] = struct.pack('<HHH', home['zone'], home['map'], door['entry'])
    g.sendall(q)
    until(g, '0236')
time.sleep(0.5)
n = log_since(mark).count('through its last door')
if n != PLAYERS:
    raise SystemExit('%d of %d finished through the nest exit' % (n, PLAYERS))
print('all %d left through the nest exit, back in %s' % (PLAYERS, home['name']))
for g, _ in bots:
    g.close()
print('PASS')
