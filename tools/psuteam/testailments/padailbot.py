"""Ailments on a healing pad (added 2026-12-26): burning, poisoned, frozen and stat-lowered, with health missing and with full health; two on one pad of whom one is well; a pad that is off; a second player
watching. run.sh starts it with BOT=padailbot. usage: padailbot.py <account> <host> <rows file> pads      The pad that is off (OFF) is there only on a test build: a pad waiting for flag 77."""
import os, sys
HAVE_OFF = sys.argv[-1] == 'padsoff'; sys.argv[-1] = 'on'; me_ = os.path.abspath(__file__); s_ = open(os.path.join(os.path.dirname(me_), 'ailbot.py'), encoding='utf-8').read().replace('os.path.abspath(__file__)', repr(me_), 1)
exec(compile(s_[:s_.index('def make(n):')], 'ailbot', 'exec'))
def make(n):
    P = Player(n); login(P, True); P.g.close(); P.tri = 0x7300 + n; P.full = P.hp = None
    for turn in range(6):
        time.sleep(3 + turn); path = os.path.join(DATA, 'accounts', P.xuid + '.json'); s = open(path, encoding='utf-8-sig').read(); s = re.sub(r'"SaveNumber":(\d+)', lambda m: '"SaveNumber":%d' % (int(m[1]) + 100), s)
        s = re.sub(r'"Level":\d+,"Exp":\d+,"NextItem"', '"Level":70,"Exp":%d,"NextItem"' % LEVEL70_EXP, s); s = s.replace('"Items":[', '"Items":[{"Id":%d,"Code":%d,"Count":99,"Type":3,"Equipped":0,"PpUsed":0,"Name":"Trimate"},' % (P.tri, 0x03010200), 1)
        open(path, 'w', encoding='utf-8').write(s); time.sleep(.5); login(P, False); P.say('/colony'); P.until('021B'); P.arrive(); time.sleep(.5)
        if any(x['Id'] == P.tri for x in P.account()['Items']): return P
        P.g.close()
    fail('the Trimates did not reach the character')
run(s_[s_.index('def note('):s_.index("CASES = [")], 'ailbot'); EVERY = 3.0; run(part('padbot.py', 'def walk(', 'def blow('), 'padbot'); run(part('padbot.py', 'def pad(', 'def heard('), 'padbot'); run(part('padbot.py', 'def clock(', 'players = ['), 'padbot')
ON, OFF = (627.3, -88.65, 98.5), (1227.3, -88.65, 98.5); FULL = 1523
def lights(ps): return sum(cmd(p) == '0111' and p[0x34] == 4 for p in ps)
def both(who, wait):
    """what everyone hears of one player in that time: {player: [...]}, and how often the healed one hears the light"""
    ps = {o: [] for o in ALL}; end = time.time() + wait; n = 0
    while time.time() < end:
        for o in ALL:
            for p in o.drain(.03):
                if cmd(p) == '0E07' and U(p, 0x48) == who.id: ps[o].append((time.time(), 'nobody' if U(p, 0x44) == 0xFFFFFFFF else 'hit', U(p, 0x68), U(p, 0x6C), U(p, 0x34)))
                if cmd(p) == '0E09' and U(p, 0x2C) == who.id: ps[o].append((time.time(), 'told', U(p, 0x34), U(p, 0x38), 0))
                n += o is who and cmd(p) == '0111' and p[0x34] == 4
    return ps, n
def fill(P):
    item_action(P, next(k for k, x in enumerate(P.account()['Items']) if x['Id'] == P.tri), 8, P.tri, 0x3C); P.drain(.1); q = packet(0xE, 0, 136); q[0x2C:0x30] = struct.pack('<I', 1); q[0x44:0x50] = struct.pack('<III', P.id, P.id, 0xFFFFFFFF); P.send(q)
    p, _ = P.until('0E07', 1.5); return U(p, 0x68), U(p, 0x6C)
for name, foe in (('burn', 'ageeta'), ('poison', 'ageeta'), ('freeze', 'olgohmon'), ('ATP down', 'seedmagashi')):
    for full in (False, True):
        fresh(A); walk(A, *ON); k, level = give(A, name, foe); w = BIT[name]; hp = A.hp
        if full: w, hp = fill(A)
        clock(A); [o.drain(.02) for o in ALL]; pad(A); t0 = time.time(); got, n = both(A, 2.4); mine = got[A]; first = next((x for x in mine if x[2] == 0), None)
        good = w & BIT[name] and first and first[0] - t0 < .5 and all(any(x[2] == 0 for x in l) and not any(x[2] for x in l[next(i for i, x in enumerate(l) if x[2] == 0):]) and not any(x[1] == 'nobody' and x[4] for x in l[next(i for i, x in enumerate(l) if x[2] == 0):]) for l in got.values())
        ok('%s, health %s: gone at once for everybody, and stays gone' % (name, 'full' if full else 'missing'), good, first and '%.2f s, %d messages' % (first[0] - t0, len(mine)))
        heal = [x for x in mine if x[1] == 'hit']
        if full and hp == FULL: ok('   no heal, no light', not heal and n == 0, (heal, n))
        elif not full: ok('   healed a tenth as ever, one light', len(heal) == 1 and heal[0][4] == min(FULL // 10, FULL - hp) and n == 1 or name in ('burn', 'poison') and len(heal) == 1 and heal[0][4] == FULL // 10 and n == 1, (heal[:2], n))
# two on it, one well
fresh(A); fresh(C); walk(A, *ON); walk(C, *ON); give(A, 'poison', 'ageeta'); clock(C); [o.drain(.02) for o in ALL]; pad(C); got, n = both(A, 1.6)
ok('the well one\'s beat leaves the other poisoned', all(any(x[2] & 2 for x in l) and not any(x[2] == 0 for x in l) for l in got.values())); clock(A); pad(A); got, n = both(A, 1.6); ok('   their own cures them, both hear it', all(any(x[2] == 0 for x in l) and not l[-1][2] for l in got.values()))
pad(C); got, n = both(C, .8); ok('   nothing is said about the well one', got == {A: [], C: []} and n == 0, got)
if HAVE_OFF:
    fresh(A); walk(A, *OFF); give(A, 'poison', 'ageeta'); clock(A); [o.drain(.02) for o in ALL]; pad(A); got, n = both(A, 2.2); ok('a pad that is off: neither cured nor healed', all(any(x[2] & 2 for x in l) and not any(x[2] == 0 or x[1] == 'hit' for x in l) for l in got.values()) and n == 0)
fresh(A); walk(A, ON[0] + 400, ON[1], ON[2]); give(A, 'poison', 'ageeta'); clock(A); [o.drain(.02) for o in ALL]; pad(A); got, n = both(A, 2.2); ok('too far from the pad: neither', all(not any(x[2] == 0 or x[1] == 'hit' for x in l) for l in got.values()) and n == 0)
print('PASS' if all(checks) else 'FAIL', len([x for x in checks if x]), 'of', len(checks))
