"""Fake players fight a robot-style boss (Adahna Degahna; added 2026-12-23) against a TEST server whose sheets put it in De Ragan's nest as the first
bosses.json row (bossbot.py's way in is used as it is). Each game talks as the beta's gate does: 1105 made, 1112 may start, 1106 when the start scene
is over, 0E00 hits. Checked: no move until every player's 1106, then the same 110F / 1110 for all, each from the right rows of robot_moves at the right time,
aimed at a player who is there, ending where its step may; the charge and its end; the stagger; the health phases and the special row at half health;
the death by the hit's result alone, one clear.
usage: python -I tools/robotbot.py <account json> [host] [players, 2] [rank, C]"""
import os, sys
if len(sys.argv) < 4:
    sys.argv = (sys.argv + ['127.0.0.1'])[:3] + ['2']
way_in = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'bossbot.py'), encoding='utf-8').read()
exec(compile(way_in[:way_in.index("\npos = struct.pack('<3f', *")], 'bossbot.py', 'exec'))

FORM = next(f for f in sheet('robot_forms.json') if f['boss'] == BOSS['moves'])
ROWS = [r for r in sheet('robot_moves.json') if r['boss'] == BOSS['moves']]
SPECIAL = {r['order']: r for r in ROWS if r['band'] == 3}
MOVE = '1110' if BOSS['boss'] == 5 else '110F'
NAME = bytes.fromhex('02040000640005FFFFFF0000')
TARGET = BOSS['hit_ids'][0]
SEATS = set(lids.values())
for g, _ in bots:
    g.settimeout(40)


def fail(why):
    raise SystemExit('FAILED: ' + why)


def walk(places):
    for (g, gid), (x, z) in zip(bots, places):
        m = packet(5, 3, 100)
        m[0x2C:0x30] = struct.pack('<I', gid)
        m[0x44:0x50] = struct.pack('<3f', x, 0, z)
        g.sendall(m)


def next_move():
    """The next move message, the same in every game: (when, step, target seat, two more, goal)."""
    got = []
    for i, (g, _) in enumerate(bots):
        p, _ = until_seen(g, MOVE)
        if len(p) != 0x94 or p[0x2C:0x38] != NAME or struct.unpack('<H', p[8:10])[0] != lids[names[i]]:
            fail('%s: a move of %d bytes for %s' % (names[i], len(p), p[0x2C:0x38].hex()))
        got.append(p[0x38:])
    if len(set(got)) != 1:
        fail('the games got different moves')
    b = got[0]
    step, seat, a, c = struct.unpack('<Iiii', b[:16])
    if seat not in SEATS or (step == FORM['pair_step'] and not {a, c} <= SEATS) or (step not in (FORM['pair_step'], FORM['charge_end_step']) and (a or c)):       # the charge's end comes in the running move's own body
        fail('step %d is aimed at seats %d, %d, %d' % (step, seat, a, c))
    goal = struct.unpack('<3f', b[0x38:0x44])
    if any(b[0x44:0x5C]) or any(abs(v) > 800 for v in goal):
        fail('step %d ends at %s' % (step, goal))
    if not any(r['step'] == step and struct.pack('<5i5f', *r['ints'], *r['floats']) == b[0x10:0x38] for r in ROWS) and step != FORM['charge_end_step']:
        fail('step %d carries %s' % (step, b[0x10:0x38].hex()))
    return time.time(), step, seat, goal


def hit(part=0, who=0):
    """One reported hit; True once the result says the boss is dead (status 0x20000)."""
    g = bots[who][0]
    q = packet(0xE, 0, 136)
    q[0x2C:0x30] = struct.pack('<I', 1)
    q[0x38 + 0xC:0x38 + 0x14] = struct.pack('<II', lids[names[who]], TARGET)
    q[0x38 + 0x18:0x38 + 0x1C] = struct.pack('<I', part)
    g.sendall(q)
    p = [until_seen(o, '0E07')[0] for o, _ in bots][0]
    return struct.unpack('<I', p[0x64:0x68])[0] & 0x20000 != 0


for g, _ in bots:
    g.sendall(boss_msg(5, 0x44, struct.pack('<3f', *BOSS['pos'])))
for g, _ in bots:
    g.sendall(boss_msg(0x12, 0x38))
for g, _ in bots:
    if until_seen(g, '1113')[0][0x2C:0x38] != NAME:
        fail('1113 names another boss')
time.sleep(1)
hp = int(log_since(mark).split(', HP ')[1].split()[0])
print('made and started; HP %d' % hp)
walk([(200, 0), (-60, 180)] * 3)
bots[0][0].sendall(boss_msg(6, 0x38))
time.sleep(5)
if 'boss %s move' % BOSS['id'] in log_since(mark):
    fail('a move went out before everyone had seen the start scene')
t = time.time()
for g, _ in bots[1:]:
    g.sendall(boss_msg(6, 0x38))
at, step, seat, goal = next_move()
if not 2.5 < at - t < 4.5:
    fail('the first move came %.1f s after the last 1106' % (at - t))
print('nothing after one 1106; the first move %.1f s after the last' % (at - t))

# unhurt: phase 0's rows, each for its own seconds, until a charge has run its course
charged = False
seen = [step]
row_at = lambda s: next(r['seconds'] for r in ROWS if r['step'] == s)
import random
rand = random.Random(7)
for n in range(70):
    walk([(rand.uniform(-300, 300), rand.uniform(-300, 300)) for _ in bots])
    last, last_at, last_goal = step, at, goal
    if last == SPECIAL[FORM['charge_row']]['step'] and not charged:
        charged = True
        t0 = at
        while True:
            at, step, seat, goal = next_move()
            if step == FORM['charge_step']:
                fail('it charged again while charged')
            if step == FORM['charge_end_step']:
                break
            seen.append(step)
        if not 15 < at - t0 < 17.5:
            fail('the charge ended after %.1f s' % (at - t0))
        print('the charge: step %d, then %d, ended by %d after %.1f s' % (FORM['charge_step'], last, step, at - t0))
        break
    at, step, seat, goal = next_move()
    seen.append(step)
    if not -0.6 < at - last_at - row_at(last) < 1.1:
        fail('step %d lasted %.1f s, its row says %d' % (last, at - last_at, row_at(last)))
    if last == FORM['charge_step'] and step != SPECIAL[FORM['charge_row']]['step'] or last == FORM['gone_step'] and step != SPECIAL[FORM['gone_row']]['step']:
        fail('step %d followed %d' % (step, last))
    if last not in (FORM['charge_step'], FORM['gone_step']) and not any(r['step'] == step and r['phase'] == 0 and r['band'] < 3 for r in ROWS):
        fail('step %d is not in phase 0' % step)
    if step in FORM['stay_steps'] and goal != last_goal:
        fail('step %d moved it' % step)
print('%d moves unhurt, by step: %s' % (len(seen), ', '.join('%d x%d' % (s, seen.count(s)) for s in sorted(set(seen)))))
if not charged:
    print('NOT SEEN: a charge')

# the weak place: enough hits there stagger it at once
t = time.time()
for _ in range(FORM['weak_hits']):
    hit(FORM['weak_part'], 1 % PLAYERS)
want = SPECIAL[FORM['stagger_row']]['step']
while True:
    at, step, seat, goal = next_move()
    if step == want:
        break
    if at - t > 3:
        fail('no stagger after %d hits on the weak place' % FORM['weak_hits'])
print('%d hits on the weak place: step %d after %.1f s' % (FORM['weak_hits'], want, at - t))
if seat != lids[names[1 % PLAYERS]]:
    fail('it goes for seat %d, not the one who hit it' % seat)

# down through its phases, then to the end
dead, hits, noted = False, 0, set()
while not dead and hits < 4000:
    text = log_since(mark)
    for k, percent in enumerate(FORM['phases']):
        if 'phase %d at' % (k + 1) in text and k not in noted:
            noted.add(k)
            print('phase %d: %s' % (k + 1, text.split('phase %d at ' % (k + 1))[1].split('\n')[0]))
            time.sleep(9)       # a move or two in it
    if FORM['final_row'] >= 0 and 'last' not in noted and 'move %s ' % SPECIAL[FORM['final_row']]['id'] in text:
        noted.add('last')
        print('the special step at half health came')
    dead = 'defeated, death sent' in log_since(mark) or hit(0, hits % PLAYERS) and 'defeated, death sent' in log_since(mark)
    hits += 1
    if hits % 4 == 0:
        time.sleep(0.05)
if not dead:
    fail('it never fell')
if not {0, 1} <= noted:
    fail('phases seen: %s' % noted)
time.sleep(1.5)
text = log_since(mark)
after = text[text.index('defeated, death sent'):]
if ' move ' in after or text.count(' cleared in ') != 1:
    fail('after its fall: %d clears, a move: %s' % (text.count(' cleared in '), ' move ' in after))
print('it fell after %d more hits, by the hit result alone; the mission cleared once, no move after' % hits)
print('PASS')
