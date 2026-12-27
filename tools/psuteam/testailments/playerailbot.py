"""What a player's weapon, bullet, technic and trap give a creature, on a practice server (added 2026-12-26). run.sh starts it. usage: playerailbot.py <account> <host> <rows file> players | noplayers
noplayers: built with damage_rules ailments_from_players 0, where nothing may come."""
import os, sys
MODE = sys.argv.pop(); s_ = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'ailbot.py'), encoding='utf-8').read(); sys.argv.append('on'); ROWS_ = sys.argv[3]
s_ = s_.replace("os.path.abspath(__file__)", repr(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'ailbot.py')), 1); exec(compile(s_[:s_.index('def make(n):')], 'ailbot', 'exec'))
PA = {r['name']: r for r in sheet('player_ailments')}; STA = {r['kind']: (r['sta'], int(r['immune'], 16)) for r in sheet('enemy_attacks')}
TEC = [n for n in PA if PA[n]['kind'] == 'technic']; GUN = 'Burning Hit', 'Frozen Hit', 'Dark Hit'; ARTS = TEC + list(GUN)
def make(n):
    P = Player(n); b = 0x7000 + n * 0x100; P.ids = dict(staff=b + 1, gun=b + 2, saber=b + 3, sleep=b + 4, freeze=b + 5, burn=b + 6, sol=b + 7)
    bag = [('staff', 0x01190100, 1, 1, 'Staff'), ('gun', 0x01140000, 1, 1, 'Handgun'), ('saber', 0x01090000, 1, 1, 'Saber'), ('sleep', 0x010a0201, 1, 1, 'Stina-zashi'), ('freeze', 0x0c010200, 9, 12, 'Freeze Trap'), ('burn', 0x0c010100, 9, 12, 'Burn Trap')]
    for turn in range(6):
        login(P, turn == 0)
        if turn:
            P.say('/colony'); P.until('021B'); P.arrive(); time.sleep(.5)
            if any(x['Id'] == P.ids['staff'] for x in P.account()['Items']): break
        P.g.close(); time.sleep(3 + turn); path = os.path.join(DATA, 'accounts', P.xuid + '.json'); s = open(path, encoding='utf-8-sig').read(); s = re.sub(r'"SaveNumber":(\d+)', lambda m: '"SaveNumber":%d' % (int(m[1]) + 100), s)
        s = re.sub(r'"Level":\d+,"Exp":\d+,"NextItem"', '"Level":70,"Exp":%d,"NextItem"' % LEVEL70_EXP, s)
        s = s.replace('"Items":[', '"Items":[' + ','.join('{"Id":%d,"Code":%d,"Count":%d,"Type":%d,"Equipped":0,"PpUsed":0,"Name":"%s","Technics":[]}' % (P.ids[k], c, q, t, nm) for k, c, q, t, nm in bag) + ',', 1)
        s = re.sub(r'"Arts":\[(\]?)', lambda m: '"Arts":[' + ','.join('{"Code":%d,"Name":"%s","Level":%d,"Exp":0}' % (ART[a], a, 21 if a in ('Rafoie', 'Megid') else 1) for a in ARTS) + (']' if m[1] else ','), s, count=1); open(path, 'w', encoding='utf-8').write(s); time.sleep(.5)
    else: fail('the staff did not reach the character')
    P.full = P.hp = None; return P
run(s_[s_.index('def note('):s_.index('def fresh(')], 'ailbot'); slot = lambda P, i: next(k for k, x in enumerate(P.account()['Items']) if x['Id'] == i)
ALL = []; A, C = make(1), make(2); ALL += [A, C]; invite_all(A, [C]); [to_counter(P, M['counter']) for P in ALL]
q = packet(0xC, 1, 48); q[0x2C:0x30] = struct.pack('<I', QUEST); A.send(q)
if A.until('0C02')[0][0x2C]: fail('the mission could not start')
C.until('1015'); warp(A, QUEST, 0xFFFF, 0xFFFF, 0xFFFF); A.loaded(mission=True); C.until('0236'); C.loaded(mission=True, member=True); time.sleep(.5)
for P in ALL: P.id = P.lid(); P.drain(.3)
index = [a['Name'] for a in A.account()['Arts']]; at = lambda n: index.index(n)
def hold(P, what, art=None):
    item_action(P, slot(P, P.ids[what]), 1, P.ids[what]); P.drain(.25)
    if art: item_action(P, slot(P, P.ids[what]), 3, P.ids[what], at(art), 0); P.drain(.25)
def cast(P): q = packet(1, 2, 92); q[0x2C:0x30] = struct.pack('<I', P.gid); q[0x34] = 2; q[0x38:0x3C] = struct.pack('<I', 0x11); P.send(q)
def tries(P, foe, weapon, bit, most=400, casting=False, count=None):
    """hits until the status is there: (hits, answer) or (None, how often in all)"""
    n = 0
    for k in range(1, most + 1):
        if casting and k % 25 == 1: cast(P)
        d, st, word, left = blow(P, FOE[foe], P.id, weapon)
        if k % 50 == 0: [o.drain(.01) for o in ALL if o is not P]
        if word & bit and count is None: return k, (d, st, word, left)
        n += bool(st & 0x800000)
    return None, n
full = {}
def over(P, foe, row, level, k, what):
    """from the moment it took: its time, its ticks, the same for the other player"""
    t0 = time.time(); r = AT[row][level - 1]; bit = BIT[row]; got = note(P, FOE[foe], r[0] + 1.5); other = note(C if P is A else A, FOE[foe], .4); end = next((x for x in got if x[1] == 'nobody' and x[6] & bit), None); t = [x for x in got if x[5] == 0x115210]
    ok('%s on %s: %s level %d after %d hits, over in %d s' % (what, foe, row, level, k, r[0]), end and abs(end[0] - t0 - r[0]) < .7, end and '%.1f' % (end[0] - t0))
    if row in ('burn', 'poison', 'infection'): ok('   burns %d%% of its health each time' % r[2], len(t) in (r[0] // r[1], r[0] // r[1] - 1) and len({x[4] for x in t}) == 1, (len(t), sorted({x[4] for x in t}))); full[foe] = t and t[0][4] * 100 // r[2]
    ok('   the other player hears the same', [x[2:5] for x in other if x[1] == 'nobody'][-1:] == [x[2:5] for x in got if x[1] == 'nobody'][-1:])
if MODE == 'noplayers':
    hold(A, 'staff', 'Foie'); a = tries(A, 'vahra', A.ids['staff'], 1, 200, True); hold(A, 'sleep'); b = tries(A, 'polty', A.ids['sleep'], 0x40, 200); hold(A, 'gun', 'Burning Hit'); c = tries(A, 'polty', A.ids['gun'], 1, 200)
    ok('switched off: 600 hits, no status', a == b == c == (None, 0), (a, b, c))
else:
    for name, foe in (('Foie', 'vahra'), ('Rafoie', 'koltova'), ('Rabarta', 'delsaban'), ('Zonde', 'polty'), ('Diga', 'vahra'), ('Damdiga', 'polty'), ('Nosdiga', 'delsaban'), ('Ramegid', 'koltova'), ('Dammegid', 'vahra'), ('Jellen', 'polty'), ('Zalure', 'koltova'), ('Zoldeel', 'delsaban')):
        row = PA[name]; hold(A, 'staff', name); k, x = tries(A, foe, A.ids['staff'], int(row['bit'], 16), casting=True)
        if k is None: ok(name + ' takes on ' + foe, False, x); continue
        over(A, foe, row['status'], row['levels'][2 if name == 'Rafoie' else 0], k, name)
    for name, foe in (('Burning Hit', 'polty'), ('Frozen Hit', 'vahra')):
        row = PA[name]; hold(A, 'gun', name); k, x = tries(A, foe, A.ids['gun'], int(row['bit'], 16)); over(A, foe, row['status'], row['levels'][0], k, name) if k else ok(name, False, x)
    hold(A, 'sleep'); k, x = tries(A, 'polty', A.ids['sleep'], 0x40); over(A, 'polty', 'sleep', 1, k, 'Stina-zashi') if k else ok('Stina-zashi', False, x)
    k, x = tries(A, 'polty', A.ids['sleep'], 0x40); n = 0; w = 0x40
    while w & 0x40 and n < 9: d, st, w, left = blow(A, FOE['polty'], A.id, A.ids['saber']); n += d > 0
    ok('asleep: awake after %d blows that hurt' % AT['sleep'][0][4], n == AT['sleep'][0][4], n)
    hold(A, 'saber'); k, x = tries(A, 'polty', A.ids['saber'], 0xFFFFFFFF, 200); ok('a plain Saber: 200 blows, no status', k is None and x == 0, x)
    k, x = tries(A, 'polty', A.ids['gun'], 0, 1); hold(A, 'staff', 'Nosdiga'); k, x = tries(A, 'bug', A.ids['staff'], 0x80, 300, True); ok('immune: Bug, 300 Nosdiga, never stunned', k is None, k)
    hold(A, 'staff', 'Foie'); k, x = tries(A, 'gohma-dilla', A.ids['staff'], 1, 300, True); ok('immune: Gohma Dilla, 300 Foie, never burns', k is None, k)
    # traps
    for t, foe, nm in (('freeze', 'koltova', 'Freeze Trap'), ('burn', 'delsaban', 'Burn Trap')):
        item_action(A, slot(A, A.ids[t]), 8, A.ids[t], 0x3C); A.drain(.3); d, st, word, left = blow(A, FOE[foe], A.id, A.ids[t]); row = PA[nm]; ok('%s: takes at once, always' % nm, word & int(row['bit'], 16), '%X, damage %d' % (word, d))
        if word: over(A, foe, row['status'], row['levels'][0], 1, nm)
    # the last point of health stays, and the kill is the player's
    def exp(P): return P.account()['Exp']
    hold(A, 'staff', 'Rafoie'); left = 9e9; n = 0; e0 = [exp(P) for P in ALL]
    while left > 40 and n < 8000: n += 1; (n % 25 == 1) and cast(A); d, st, word, left = blow(A, FOE['polty'], A.id, A.ids['staff']); (n % 50 == 0) and C.drain(.01)
    k, x = (1, None) if word & 1 else tries(A, 'polty', A.ids['staff'], 1, 300, True)
    if left:
        r = note(A, FOE['polty'], 12.5); low = [x[3] for x in r if x[2] & 1 or x[1] == 'nobody']; ok('burning at %d health: never below 1, not dead' % left, low and min(low) >= 1 and not any(x[7] & 0x20000 for x in r), min(low or [0]))
        k = 0
        while left and k < 40: k += 1; d, st, word, left = blow(A, FOE['polty'], A.id, A.ids['saber'])
        time.sleep(4); e1 = [exp(P) for P in ALL]; ok('   the blow that kills it counts: experience for both', left == 0 and st & 0x20000 and all(b > a for a, b in zip(e0, e1)), (e0, e1))
    # Megid
    hold(A, 'staff', 'Megid'); time.sleep(3.2); e0 = [exp(P) for P in ALL]; k = 0; left = 1; A.drain(.1)
    while left and k < 400: k += 1; (k % 25 == 1) and cast(A); d, st, word, left = blow(A, FOE['koltova'], A.id, A.ids['staff'])
    ok('Megid: down at once after %d hits' % k, left == 0 and st & 0x20000 and d < 2000, '%X, damage %d' % (st, d)); time.sleep(4); e1 = [exp(P) for P in ALL]; ok('   experience for both', all(b > a for a, b in zip(e0, e1)), (e0, e1))
    # whose zone it is does not matter: A, who came first, leaves while it is frozen
    hold(C, 'staff', 'Rabarta'); k, x = tries(C, 'delsaban', C.ids['staff'], 0x20, casting=True); t0 = time.time(); enter(A, B[1], 0, False, False); r = note(C, FOE['delsaban'], 6.5); end = next((x for x in r if x[1] == 'nobody' and x[6] & 0x20), None)
    ok('the first player leaves while it is frozen: still frozen for the other, over in its time', end and any(x[1] == 'told' and x[2] & 0x20 for x in r), end and '%.1f' % (end[0] - t0))
print('PASS' if all(checks) else 'FAIL', len([x for x in checks if x]), 'of', len(checks))
