"""What players' hits do to creatures, on a practice server (added 2026-12-26: "Yes, like Sega"). run.sh starts it. usage: reactbot.py <account> <host> <rows file> players | noplayers      noplayers: a server
with damage_rules reactions_from_players 0, where no hit may do more than a flinch."""
import os, sys, random
HERE_ = os.path.dirname(os.path.abspath(__file__)); AIL = os.path.join(HERE_, '..', 'testailments', 'playerailbot.py')
s_ = open(AIL, encoding='utf-8').read().replace('os.path.abspath(__file__)', repr(os.path.abspath(AIL))); REACT = sys.argv[-1] == 'players'; sys.argv[-1] = 'players'
s_ = s_.replace("GUN = 'Burning Hit', 'Frozen Hit', 'Dark Hit'", "GUN = 'Burning Hit', 'Boma Banga', 'Burning Shot', 'Yak Maga', 'Ensei-sou'").replace("21 if a in ('Rafoie', 'Megid') else 1", "LEVELS.get(a, 1)")
s_ = s_.replace("sol=b + 7)", "sol=b + 7, grenade=b + 8, rifle=b + 9, mgun=b + 10, bow=b + 11, blow=b + 12, xbow=b + 13)").replace("('saber', 0x01090000, 1, 1, 'Saber'),", "('saber', 0x01090000, 1, 1, 'Saber'), ('grenade', 0x01110600, 1, 1, 'Blanc Grenade'), ('rifle', 0x010e0000, 1, 1, 'Rifle'), ('mgun', 0x01170200, 1, 1, 'Greasegun'), ('bow', 0x01100201, 1, 1, 'Compadri'), ('xbow', 0x01150602, 1, 1, 'Crossbow'), ('blow', 0x0c010000, 9, 12, 'Damage Trap'),")
s_ = s_.replace("        s = s.replace('\"Items\":[',", "        s = guntecher(s); s = s.replace('\"Items\":[',", 1); assert 'guntecher(s)' in s_
def guntecher(s):
    """a class that may use technics and bullets of level 21"""
    import base64
    def job(m): b = bytearray(base64.b64decode(m[2])); b[0x42] = 4; return m[1] + base64.b64encode(bytes(b)).decode() + '"'
    return re.sub(r'("Block":")([^"]+)"', job, s, count=1)
if os.environ.get('FOUR'):      # four players in the party instead of two
    for a, b in (("A, C = make(1), make(2); ALL += [A, C]; invite_all(A, [C])", "A, C, C3, C4 = make(1), make(2), make(3), make(4); MORE = [C, C3, C4]; ALL += [A] + MORE; invite_all(A, MORE)"), ("C.until('1015');", "[x.until('1015') for x in MORE];"),
                 ("C.until('0236'); C.loaded(mission=True, member=True)", "[(x.until('0236'), x.loaded(mission=True, member=True)) for x in MORE]")): assert a in s_, a; s_ = s_.replace(a, b, 1)
LEVELS = {'Rafoie': 21, 'Radiga': 11, 'Razonde': 21, 'Rabarta': 21, 'Boma Banga': 21, 'Burning Shot': 21, 'Ensei-sou': 1}
exec(compile(s_[:s_.index("if MODE == 'noplayers':")], 'playerailbot', 'exec')); on = REACT
assert 'blow' in A.ids and 'Boma Banga' in index
KIND_ = {r['code']: r for r in sheet('player_reactions')}; NAME = {r['name']: r for r in sheet('player_reactions')}; BITS = {0: 0, 2: 0, 6: 0, 1: 0x80, 3: 0x100, 4: 0x400, 5: 0x200}; ANY = 0x80 | 0x100 | 0x200 | 0x400 | 0x2000000 | 0x18000 | 0x200000; SIDE = 0x7800
def hit(P, foe, weapon, flags=0, frm=(0, 0, 30), at=(0, 0, 0), facing=0, by=None, wait=1.5):
    """one blow with the flags the game would send: (damage, status word, ailment word, health left, the whole result)"""
    q = packet(0xE, 0, 136); q[0x2C:0x30] = struct.pack('<I', 1); q[0x44:0x50] = struct.pack('<III', by or P.id, FOE.get(foe, foe), weapon); q[0x54:0x64] = bytes([1, 1, 0, 0]) + struct.pack('<3f', *frm)
    q[0x64:0x74] = bytes([1, 1]) + struct.pack('<H', facing) + struct.pack('<3f', *at); q[0x74:0x78] = struct.pack('<I', flags); P.send(q); return heard(P, foe, by or P.id, wait)
def heard(P, foe, by, wait=1.5):
    while True:
        p, _ = P.until('0E07', wait)
        if U(p, 0x44) == by and U(p, 0x48) == FOE.get(foe, foe): return U(p, 0x34), U(p, 0x64), U(p, 0x68), U(p, 0x6C), bytes(p[0x30:])
def hurt(P, foe, weapon, flags=0, casting=False, n=40, **k):
    for i in range(n):
        if casting and i % 20 == 0: cast(P)
        r = hit(P, foe, weapon, flags, **k)
        if r[0]: return r
    fail('never hurt ' + str(foe))
def check(name, r, want): ok('%s: %s' % (name, {0: 'a flinch', 0x80: 'twitches', 0x100: 'falls', 0x200: 'thrown back', 0x400: 'launched'}.get(want, hex(want))), r[1] & ANY == (want if on else 0) and r[1] & 1, '%X' % r[1])
F_ = 0x400000
# blows and skill arts: what the player's own game sends
hold(A, 'saber')
for foe in ('polty', 'delsaban', 'gohma-dilla'):
    for flags, want in ((0, 0), (0x10, 0x80), (0x20, 0x100), (0x30, 0x400), (0x40, 0x200), (0xC0, 0x8200), (0x140, 0x10200)): check('%s, a blow sent with %X' % (foe, flags), hurt(A, foe, A.ids['saber'], flags), want)
for k, step in enumerate((0x20000000, 0x40000000, 0x60000000)): check('polty, an art, step %d' % (k + 1), hurt(A, 'polty', A.ids['saber'] | step, 0x40), 0x200)
r = hurt(A, 'polty', A.ids['saber'], 0xFFFFFF0F); ok('nothing else that a game sends reaches the creature', not r[1] & ~(1 | F_ | SIDE | (0x18000 if 0 else 0)) & 0xFFFFFFFF, '%X' % r[1])
# shots: the row's, whatever the game sends
for gun, art, row in (('gun', 'Burning Hit', None), ('grenade', 'Boma Banga', None), ('rifle', 'Burning Shot', None), ('xbow', 'Yak Maga', None), ('bow', 'Ensei-sou', None)):
    hold(A, gun, art); 
    r = hurt(A, 'polty', A.ids[gun], 0x40 if gun == 'gun' else 0); n = NAME[row or art]['does'][(LEVELS.get(art, 1) - 1) // 10]
    if art == 'Yak Maga' and not on: ok('Yak Maga: falls as before', r[1] & ANY == 0x100, '%X' % r[1])
    else: check('%s with %s' % (gun, art or 'a plain shot'), r, BITS[n])
for gun in ('grenade', 'rifle', 'mgun', 'gun', 'bow', 'xbow'):
    hold(C, gun); r = hurt(C, 'vahra', C.ids[gun], 0x40); check('%s, a plain shot' % gun, r, BITS[KIND_['01%02x0000' % {'grenade': 0x11, 'rifle': 0xE, 'mgun': 0x17, 'gun': 0x14, 'bow': 0x10, 'xbow': 0x15}[gun]]['does'][0]])
A.drain(.2)
# technics
for t in ('Foie', 'Barta', 'Rafoie', 'Rabarta', 'Razonde', 'Radiga', 'Noszonde', 'Nosdiga'):
    if t not in index: continue
    hold(A, 'staff', t); check(t + ' %d' % LEVELS.get(t, 1), hurt(A, 'delsaban', A.ids['staff'], 0, True), BITS[NAME[t]['does'][(LEVELS.get(t, 1) - 1) // 10]])
# the side it came from: front, back, and turned with the creature
hold(A, 'saber'); f = lambda **k: hurt(A, 'polty', A.ids['saber'], 0x40, **k)[1] & SIDE
a, b, c, d = f(frm=(0, 0, 30)), f(frm=(0, 0, -30)), f(frm=(0, 0, -30), facing=0x8000), f(frm=(30, 0, 0)); ok('the side: in front, behind, turned round, beside', (a != b and a == c and d not in (a, b)) if on else a == b == c == d == 0, ['%X' % x for x in (a, b, c, d)])
# everybody hears the same; two at once
C.drain(.3); r = hurt(A, 'polty', A.ids['saber'], 0x40); x = heard(C, 'polty', A.id); 
while x[4] != r[4]:
    x = heard(C, 'polty', A.id)
ok('the other player hears the same answer, byte for byte', x[4] == r[4]); C.drain(.3); A.drain(.3)
TIMES = 200 if len(ALL) == 2 else 100; [hold(P, 'saber') for P in ALL[1:]]; [P.drain(1) for P in ALL]; ear = [[] for P in ALL]; ids = {P.id for P in ALL}
for k in range(TIMES):
    for P, fl in zip(ALL, (0x40, 0x30, 0x20, 0)):
        q = packet(0xE, 0, 136); q[0x2C:0x30] = struct.pack('<I', 1); q[0x44:0x50] = struct.pack('<III', P.id, FOE['polty'], P.ids['saber']); q[0x54:0x64] = bytes([1, 1, 0, 0]) + struct.pack('<3f', 0, 0, 30); q[0x64:0x74] = bytes([1, 1, 0, 0]) + struct.pack('<3f', 0, 0, 0); q[0x74:0x78] = struct.pack('<I', fl); P.send(q)
for P, l in zip(ALL, ear):
    while len(l) < len(ALL) * TIMES: p, _ = P.until('0E07', 5); U(p, 0x44) in ids and l.append(bytes(p[0x44:0x70]))
ok('%d players, %d blows each at the same moment: all hear all of them in one order, with what each does' % (len(ALL), TIMES), all(l == ear[0] for l in ear) and len({x[:4] for x in ear[0]}) == len(ALL), [len([1 for x, y in zip(l, ear[0]) if x != y]) for l in ear])
print('PASS' if all(checks) else 'FAIL', len([x for x in checks if x]), 'of', len(checks))
if not all(checks): sys.exit(1)
# the last blow throws it: dead and thrown in one word, experience for both, a second blow on it does nothing
def exp(P): return P.account()['Exp']
for foe in ('polty', 'gohma-dilla'):
    e0 = [exp(P) for P in ALL]; left = 1; k = 0
    while left and k < 9000: k += 1; d, st, w, left, _ = hit(A, foe, A.ids['saber'], 0x40); (k % 50 == 0) and C.drain(.01)
    time.sleep(3.5); e1 = [exp(P) for P in ALL]; ok('%s: the blow that kills it throws it, experience for both' % foe, left == 0 and st & 0x20001 == 0x20001 and st & ANY == (0x200 if on else 0) and all(b > a for a, b in zip(e0, e1)), ('%X' % st, k, e0, e1))
# where it lands is the leader's word: the others hear that place, also when it says so in the middle of a throw, and whoever comes in later gets it
def lands(P, slot_, x, z, doing): q = packet(4, 2, 68); q[0x2C:0x30] = struct.pack('<I', slot_); row = struct.pack('<Hhhh', 0x8000, x, 0, z) + bytes([doing] * 1) + bytes(7); q[0x30:0x40] = row; P.send(q); return row
A.drain(.2); C.drain(.2); foe = 'vahra'; hit(A, foe, A.ids['saber'], 0x40); lands(A, 9, 100, 5, 0x10); hit(C, foe, C.ids['saber'], 0x40); row = lands(A, 9, 112, 5, 5); got = None
for k in range(40):
    p, _ = C.until('1201', 3)
    if bytes(p[0x30:0x40]) == row: got = True; break
ok('where it lands: the other player gets the leader\'s place', got)
print('PASS' if all(checks) else 'FAIL', len([x for x in checks if x]), 'of', len(checks))
