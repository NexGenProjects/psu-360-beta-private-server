"""Fake players fight Dulk Fakis's second form against a running test server (added 2026-12-23). The login, party and way into the nest are bossbot.py's; the
nest's row in bosses.json must be a fakis2 one, in a test copy of the sheets and a server built from it. Each fake game answers a new step as the real one does,
with where its boss stands (1101). Checks the message (110E, 72 bytes, big-endian body), every step's seconds, that the body's steps wait for each other, that
the fight starts when all have said their scene is over (1106), that every mode comes, that all games get the same steps, that no other boss message is sent,
and that the killing hit's answer carries the dead flag (the boss's death) and clears the mission.
usage: python -I tools/fakis2bot.py <account json holding a character> [host] [players] [rank] [most seconds of watching each part, 150 by default]
FAKIS2_SILENT=1: nobody sends 1106, as games without the scene's file: the fight must start by itself."""
import os
HERE = os.path.dirname(os.path.abspath(__file__))
code = open(os.path.join(HERE, 'bossbot.py'), encoding='utf-8').read().split("\npos = struct.pack('<3f', *")[0]
__file__ = os.path.join(HERE, 'bossbot.py')
exec(compile(code, 'bossbot.py', 'exec'))
import math, random, select
WATCH = int(sys.argv[5]) if len(sys.argv) > 5 else 150
SILENT = bool(os.environ.get('FAKIS2_SILENT'))
assert BOSS['style'] == 'fakis2', BOSS['id']
SECS = [0] + [2] * 11 + [4, 2, 2, 4, 4, 19, 3, 0, 6, 3, 2] + [0] * 7 + [5, 5] + [3] * 9 + [0, 0, 6, 6, 5, 6, 7, 5, 5, 9, 5]      # ThinkDulkFakis2.ynr +0x10
SECS[0x2B] += 2                                     # 823C31A0 adds two
BODY = {0xC, 0xD, 0xF, 0x10, 0x11, 0x12, 0x17, 0x18, 0x29, 0x2A, 0x2B, 0x2C, 0x2F, 0x30, 0x31, 0x32, 0x33}
VARIES = {0x17, 0x18, 0x19, 0x29, 0x2A, 0x3E}       # as long as their turn or dash
target = BOSS['hit_ids'][0] + 2
got = {i: [] for i in range(PLAYERS)}              # (time, step, target, seconds, cooldown, extra) each game was sent
dead = set()
spots = {}
stands = [BOSS['pos'][0], BOSS['pos'][2], 0]        # where the fake games' boss is: x, z, facing (1/65536 turns)
HOME = math.hypot(stands[0], stands[1])


def turned(deg):
    stands[2] = int(stands[2] + deg * 182.0444) & 0xFFFF


def follow(step, extra):
    """What the step does to the boss, once it is over."""
    if step == 0x17: turned(-extra)
    elif step == 0x18: turned(extra)
    elif step == 0x19:
        a = stands[2] * 2 * math.pi / 65536
        stands[0] += math.sin(a) * extra; stands[1] += math.cos(a) * extra
    elif step == 0x2F:
        a = extra * math.pi / 180
        stands[:] = [math.sin(a) * HOME, -math.cos(a) * HOME, int(-extra * 182.0444) & 0xFFFF]


pending = [None]


def take(i, p):
    c = cmd(p)
    if c == '022D':
        bots[i][0].sendall(packet(2, 0x2E, 60))
    if c in ('1109', '1104', '110A', '110C', '110F', '1110', '1114'):
        raise SystemExit('%s was sent %s, which this boss does not know' % (names[i], c))
    if c == '110E':
        z, kind, step, who, secs, rest, extra = struct.unpack('>IHHiBBH', p[0x38:0x48])
        if len(p) != 72 or z or kind != 5 or step > 0x3E or p[0x2C:0x38] != NAME:
            raise SystemExit('a bad 110E: ' + bytes(p).hex())
        if step not in VARIES and secs != SECS[step]:
            raise SystemExit('step %X says %d s, the game has %d' % (step, secs, SECS[step]))
        if who != -1 and who not in lids.values():
            raise SystemExit('step %X at player %d, there are %s' % (step, who, sorted(lids.values())))
        if i == 0:                                  # the last step's effect is in place now
            if pending[0]:
                follow(*pending[0])
            pending[0] = (step, extra)
        bots[i][0].sendall(boss_msg(1, 0x48, struct.pack('<Ifff', stands[2], stands[0], BOSS['pos'][1], stands[1])))
        got[i].append((time.time(), step, who, secs, rest, extra))
    if c == '0E07':
        for k in range(struct.unpack('<I', p[0x2C:0x30])[0]):
            r = p[0x30 + 0x68 * k:0x98 + 0x68 * k]
            if struct.unpack('<I', r[0x18:0x1C])[0] == target and struct.unpack('<I', r[0x34:0x38])[0] & 0x20000:
                dead.add(i)


def watch(seconds, stop=lambda: False):
    end = time.time() + seconds
    while time.time() < end and not stop():
        ready = select.select([g for g, _ in bots], [], [], max(0, min(.1, end - time.time())))[0]
        for i, (g, _) in enumerate(bots):
            if g in ready:
                take(i, recv_packet(g))


def stand():
    """Everyone somewhere about the boss, some near and some far, some before and some behind."""
    for i, (g, gid) in enumerate(bots):
        a, d = random.uniform(0, 2 * math.pi), random.choice((60, 130, 250, 350))
        m = packet(5, 3, 100)
        m[0x2C:0x30] = struct.pack('<I', gid)
        m[0x44:0x50] = struct.pack('<3f', stands[0] + math.sin(a) * d, 0, stands[1] + math.cos(a) * d)
        g.sendall(m)


def hit(i):
    q = packet(0xE, 0, 136)
    q[0x2C:0x30] = struct.pack('<I', 1)
    q[0x38 + 0xC:0x38 + 0x14] = struct.pack('<II', lids[names[i]], target)
    bots[i][0].sendall(q)


steps = lambda i=0: [x[1] for x in got[i]]
show = lambda xs: ' '.join('%X' % s for s in xs)
for g, _ in bots:
    g.sendall(boss_msg(5, 0x44, struct.pack('<3f', *BOSS['pos'])))
for g, _ in bots:
    g.sendall(boss_msg(0x12, 0x38))
for i, (g, _) in enumerate(bots):
    until_seen(g, '1113')
asked = time.time()
for g, _ in bots:                                   # Dulk Fakis never sends this: it must not wake De Ragan's entrance
    g.sendall(boss_msg(2, 0x40, struct.pack('<IHH', 0, 1, 0)))
stand()
watch(7)
if got[0]:
    raise SystemExit('it moved before anyone said its scene was over')
if not SILENT:
    for g, _ in bots:
        g.sendall(boss_msg(6, 0x38))
watch(20, lambda: all(got.values()))
if not all(got.values()):
    raise SystemExit('it never moved')
print('its first step, %X, came %.1f s after the boss stood ready%s' % (steps()[0], got[0][0][0] - asked, ', nobody having said so' if SILENT else ' (all said so at 7)'))
hp = int(log_since(mark).split(', HP ')[1].split()[0])
left = lambda: int(([l for l in log_since(mark).splitlines() if 'hit:' in l and ' on %X' % target in l] or [', %d ' % hp])[-1].rsplit(', ', 1)[1].split()[0])


def seen_all(want, what):
    n, end = len(got[0]), time.time() + WATCH
    while time.time() < end and not want <= set(steps()[n:]):
        stand()
        watch(3, lambda: want <= set(steps()[n:]))
    if not want <= set(steps()[n:]):
        raise SystemExit('%s: no %s in %d s: %s' % (what, show(want - set(steps()[n:])), WATCH, show(steps()[n:])))
    print('%s: %s' % (what, show(steps()[n:])))


def beat(share):
    for _ in range(4000):
        if left() <= hp * share or len(dead) == PLAYERS:
            return
        for i in range(PLAYERS):
            hit(i)
        watch(.05)
    raise SystemExit('%d of %d HP left after 4000 rounds' % (left(), hp))


seen_all({0xC, 0xD}, 'whole, on the ground')
beat(.9)
seen_all({0x31, 0x30, 0x33, 0x2F}, 'at %d%%, outside, the chase, gone and back' % (100 * left() // hp))
beat(.6)
seen_all({0x11, 0x32, 0x33, 0x2F}, 'at %d%%, with the round of fire' % (100 * left() // hp))
body = [(t, s, secs, rest) for t, s, _, secs, rest, _ in got[0] if s in BODY]
for (t0, a, secs, _), (t1, b, _, _) in zip(body, body[1:]):
    if t1 - t0 < secs - 1.1:
        raise SystemExit('body step %X came %.1f s after %X, which takes %d' % (b, t1 - t0, a, secs))
chosen = {x[2] for x in got[0]} - {-1}
if len(chosen) != PLAYERS:
    raise SystemExit('of %d players it only ever went for %s' % (PLAYERS, sorted(chosen)))
print('%d body steps, none before the last was over; %d steps in all, %d kinds' % (len(body), len(got[0]), len(set(steps()))))
beat(0)
watch(1)
if len(dead) != PLAYERS:
    raise SystemExit('the dead flag reached %d of %d games' % (len(dead), PLAYERS))
if any([x[1:] for x in got[0]] != [x[1:] for x in got[i]] for i in range(1, PLAYERS)):
    raise SystemExit('the games were sent different steps')
watch(6, lambda: ' cleared in ' in log_since(mark))
if ' cleared in ' not in log_since(mark):
    raise SystemExit('the kill did not clear the mission')
n = len(got[0])
watch(4)
if len(got[0]) != n:
    raise SystemExit('it still moves after its death')
print('the killing hit carried the dead flag to all %d games and cleared the mission; no step after it' % PLAYERS)
print('PASS')
