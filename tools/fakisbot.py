"""Fake players fight Dulk Fakis's first form against a running test server (added 2026-12-23). The login, party and way into the nest are bossbot.py's; the
nest's row in bosses.json must be a fakis1 one, in a test copy of the sheets and a server built from it. Checks the messages (110C, 76 bytes, big-endian body),
that body and arm steps come at the pace of the game's own table, that a worn-down arm falls and lies, that a tentacle comes out below half HP, that hits make
it flinch, that no 1109 / 1104 is sent, and that the killing hit's answer carries the dead flag (the boss's death) and clears the mission.
usage: as bossbot.py: python -I tools/fakisbot.py <account json holding a character> [host] [players] [rank] [seconds of watching, 30 by default]"""
import os
HERE = os.path.dirname(os.path.abspath(__file__))
code = open(os.path.join(HERE, 'bossbot.py'), encoding='utf-8').read().split("\npos = struct.pack('<3f', *")[0]
__file__ = os.path.join(HERE, 'bossbot.py')
exec(compile(code, 'bossbot.py', 'exec'))
import select
WATCH = int(sys.argv[5]) if len(sys.argv) > 5 else 30
assert BOSS['style'] == 'fakis1', BOSS['id']
SECS = {1: 0, 2: 0, 3: 2, 4: 4, 5: 4, 6: 4, 7: 4, 8: 4, 9: 5, 0xA: 5, 0xB: 6, 0x1A: 17, 0x1B: 17, 0x1C: 15, 0x1D: 15, 0x1E: 6, 0x1F: 9}
SECS.update({k: 9 for k in list(range(0xD, 0x13)) + list(range(0x14, 0x1A))})
got = {i: [] for i in range(PLAYERS)}              # (time, step, target, wind-up, end, extra) each game was sent
dead = set()
target = BOSS['hit_ids'][0] + 2


def take(i, p):
    c = cmd(p)
    if c == '022D':
        bots[i][0].sendall(packet(2, 0x2E, 60))
    if c in ('1109', '1104', '110A', '1114'):
        raise SystemExit('%s was sent %s, which Dulk Fakis does not know' % (names[i], c))
    if c == '110C':
        z, kind, step, who, a, b, extra = struct.unpack('>IHHiHHI', p[0x38:0x4C])
        if len(p) != 76 or z or kind != 5 or not 0 < step < 0x2B or p[0x2C:0x38] != NAME:
            raise SystemExit('a bad 110C: ' + bytes(p).hex())
        if step < 0x20 and who not in lids.values():
            raise SystemExit('step %d at player %d, there are %s' % (step, who, sorted(lids.values())))
        got[i].append((time.time(), step, who, a, b, extra))
    if c == '0E07':
        for k in range(struct.unpack('<I', p[0x2C:0x30])[0]):
            r = p[0x30 + 0x68 * k:0x98 + 0x68 * k]
            if struct.unpack('<I', r[0x18:0x1C])[0] == target and struct.unpack('<I', r[0x34:0x38])[0] & 0x20000:
                dead.add(i)


def watch(seconds):
    end = time.time() + seconds
    while time.time() < end:
        ready = select.select([g for g, _ in bots], [], [], max(0, min(.1, end - time.time())))[0]
        for i, (g, _) in enumerate(bots):
            if g in ready:
                take(i, recv_packet(g))


def stand(spots):
    for i, (g, gid) in enumerate(bots):
        m = packet(5, 3, 100)
        m[0x2C:0x30] = struct.pack('<I', gid)
        m[0x44:0x50] = struct.pack('<3f', BOSS['pos'][0] + spots[i % len(spots)][0], 0, BOSS['pos'][2] + spots[i % len(spots)][1])
        g.sendall(m)


def hit(i, part, flags=0x1220):
    q = packet(0xE, 0, 136)
    q[0x2C:0x30] = struct.pack('<I', 1)
    q[0x38 + 0xC:0x38 + 0x14] = struct.pack('<II', lids[names[i]], target)
    q[0x38 + 0x18:0x38 + 0x1C] = struct.pack('<I', part)
    q[0x38 + 0x3C:0x38 + 0x40] = struct.pack('<I', flags)
    bots[i][0].sendall(q)


steps = lambda i=0: [s for _, s, *_ in got[i]]
for g, _ in bots:
    g.sendall(boss_msg(5, 0x44, struct.pack('<3f', *BOSS['pos'])))
for g, _ in bots:
    g.sendall(boss_msg(0x12, 0x38))
for i, (g, _) in enumerate(bots):
    until_seen(g, '1113')
for g, _ in bots:                                   # a Dulk Fakis never sends this: it must not wake the De Ragan entrance
    g.sendall(boss_msg(2, 0x40, struct.pack('<IHH', 0, 1, 0)))
stand([(50, 60), (-50, 180), (0, 60), (120, 200), (0, 300)])
watch(6)
if got[0]:
    raise SystemExit('it moved before its 8 seconds were up')
watch(WATCH)
for group, what in ((lambda s: s in SECS and (s < 0xC and s > 2 or s > 0x19), 'body'), (lambda s: 0xC <= s <= 0x12, 'arm 2'), (lambda s: 0x13 <= s <= 0x19, 'arm 1')):
    seq = [(t, s) for t, s, *_ in got[0] if group(s)]
    if not seq:
        raise SystemExit('no %s step in %d s: %s' % (what, WATCH, steps()))
    for (t0, a), (t1, b) in zip(seq, seq[1:]):
        if t1 - t0 < SECS[a] - .35:
            raise SystemExit('%s: step %d came %.1f s after step %d, which takes %d' % (what, b, t1 - t0, a, SECS[a]))
print('%d s watched: steps %s, each no sooner than the last of its limb was over' % (WATCH, ' '.join('%X' % s for s in steps())))
hp = int(log_since(mark).split(', HP ')[1].split()[0])
left = lambda: int([l for l in log_since(mark).splitlines() if 'hit:' in l and ' on %X' % target in l][-1].rsplit(', ', 1)[1].split()[0])


def beat(part, stop, most=6000, flags=0x1220):
    for n in range(most):
        for i in range(PLAYERS):
            hit(i, part, flags)
        watch(.05)
        if stop():
            return n + 1
    raise SystemExit('part %d: nothing after %d rounds, steps %s' % (part, most, ' '.join('%X' % s for s in steps())))


beat(1, lambda: 0x13 in steps())
if 0xC in steps():
    raise SystemExit('the other arm fell')
if 0x28 not in steps():
    raise SystemExit('no flinch (0x28) for a hit arm')
print('hit part 1 worn down: arm step 0x13 (down), %d of %d HP left' % (left(), hp))
n = len(got[0])
if left() > hp // 2:
    beat(0, lambda: left() <= hp // 2)
watch(2)
later = steps()[n:]
if any(0x13 < s < 0x1A for s in later):
    raise SystemExit('the fallen arm still casts')
if 0x23 not in later or 0x27 not in later:
    raise SystemExit('below half HP: no tentacle (0x23) or no body flinch (0x27) in ' + ' '.join('%X' % s for s in later))
print('below half HP a tentacle came out at place %d' % next(e for _, s, _, _, _, e in got[0] if s == 0x23))
beat(0, lambda: len(dead) == PLAYERS)
if any([x[1:] for x in got[0]] != [x[1:] for x in got[i]] for i in range(1, PLAYERS)):
    raise SystemExit('the games were sent different steps')
for _ in range(60):
    text = log_since(mark)
    if ' cleared in ' in text:
        break
    watch(.1)
else:
    raise SystemExit('the kill did not clear the mission')
n = len(got[0])
watch(3)
if len(got[0]) != n:
    raise SystemExit('it still moves after its death')
print('the killing hit carried the dead flag to all %d games and cleared the mission; no step after it' % PLAYERS)
print('PASS')
