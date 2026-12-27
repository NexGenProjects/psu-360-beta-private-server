"""Ailments on a practice server (added 2026-12-26): each one given by a creature's own attack, seen the same by a second player, burning by the table, over by itself in its time, cured by a Sol Atomizer and
Reverser, ended by blows, by buttons, by a knockout, by leaving; a player who comes in late sees it. run.sh starts it. usage: ailbot.py <account> <host> <rows file> on | off     off: built with
ailments_from_enemies 0, where nothing may come."""
import os, sys, json
HOW = sys.argv.pop(); ROWSF = sys.argv.pop(); HERE = os.path.dirname(os.path.abspath(__file__)).replace(os.sep, '/') + '/../..'; sys.path.insert(0, HERE); TT = {}
def part(f, a, b): t = TT.setdefault(f, open(HERE + '/' + f, encoding='utf-8').read()); i = t.index(a) if a else 0; return t[i:t.index(b, i)]
run = lambda s, n: exec(compile(s, n, 'exec'), globals())
run(part('sixbot.py', '', '# ---------- login: six').replace('os.path.abspath(__file__)', "'%s/x'" % HERE), 'sixbot'); run(part('sixbot.py', 'def place_of(', 'def heal_round'), 'sixbot'); run(part('sixbot.py', 'def item_action(', 'def maybe_reload'), 'sixbot')
checks = []; run(part('padbot.py', 'def ok(', 'def blow('), 'padbot'); Player.rd.__defaults__ = (30,); Player.until.__defaults__ = (30,)
R = json.load(open(ROWSF, encoding='utf-8'))['lists']; M = R['Missions'][0]; NAME = M['_id']; B = sorted(R[NAME + ' - Blocks'], key=lambda b: b['block']); QUEST = M['quest']; run(part('padbot.py', 'def enter(', 'def clock('), 'padbot')
AT = {r['id']: r['levels'] for r in sheet('ailments')}; BIT = {r['id']: int(r['bit'], 16) for r in sheet('ailments')}; KIND = {r['id']: r['kind'] for r in sheet('enemies')}; ATT = {r['kind']: r['attacks'] for r in sheet('enemy_attacks')}
FOE = {e['enemy']: 0x401 + i for i, e in enumerate(next(x for x in R[NAME + ' - Enemies'] if x['block'] == 1)['enemies'])}; U = lambda p, a: struct.unpack('<I', p[a:a + 4])[0]
ART = {r['name']: int(r['code'], 16) for r in sheet('photon_arts')}
def make(n):
    P = Player(n); path = None; P.staff = 0x7200 + n; P.sol = 0x7100 + n; P.unit = 0x7400 + n
    extra = ['{"Id":%d,"Code":%d,"Count":9,"Type":3,"Equipped":0,"PpUsed":0,"Name":"Sol Atomizer"}' % (P.sol, 0x03010600), '{"Id":%d,"Code":%d,"Count":1,"Type":1,"Equipped":0,"PpUsed":0,"Name":"Staff","Technics":[]}' % (P.staff, 0x01190100), '{"Id":%d,"Code":%d,"Count":1,"Type":8,"Equipped":0,"PpUsed":0,"Name":"Cati / Maintenance"}' % (P.unit, 0x08030C00)]
    for turn in range(6):      # the server may still write the file after ours
        login(P, turn == 0)
        if turn:
            P.say('/colony'); P.until('021B'); P.arrive(); time.sleep(.5)      # the server has written what it really holds
            if any(x['Id'] == P.staff for x in P.account()['Items']): break
        P.g.close(); time.sleep(3 + turn); path = os.path.join(DATA, 'accounts', P.xuid + '.json'); s = open(path, encoding='utf-8-sig').read()
        s = re.sub(r'"SaveNumber":(\d+)', lambda m: '"SaveNumber":%d' % (int(m[1]) + 100), s)      # the server keeps the copy with the higher number
        s = re.sub(r'"Level":\d+,"Exp":\d+,"NextItem"', '"Level":70,"Exp":%d,"NextItem"' % LEVEL70_EXP, s); s = s.replace('"Items":[', '"Items":[' + ','.join(extra) + ',', 1)
        s = re.sub(r'"Arts":\[(\]?)', lambda m: '"Arts":[{"Code":%d,"Name":"Reverser","Level":1,"Exp":0}' % ART['Reverser'] + (']' if m[1] else ','), s, count=1); open(path, 'w', encoding='utf-8').write(s); time.sleep(.5)
    else: fail('the staff did not reach the character')
    P.full = P.hp = None; return P
def note(P, who, wait):
    """what P hears of one player: (time, kind, ailment word, health, damage, attack flags, attack ailments)"""
    out = []; end = time.time() + wait
    while time.time() < end:
        try: p = P.rd(max(.01, end - time.time()))
        except (socket.timeout, TimeoutError): break
        if cmd(p) == '0E07' and U(p, 0x48) == who: out.append((time.time(), 'nobody' if U(p, 0x44) == 0xFFFFFFFF else 'hit', U(p, 0x68), U(p, 0x6C), U(p, 0x34), U(p, 0x84), U(p, 0x88), U(p, 0x64)))
        if cmd(p) == '0E09' and U(p, 0x2C) == who: out.append((time.time(), 'told', U(p, 0x34), U(p, 0x38), 0, 0, 0, U(p, 0x30)))
    return out
def blow(P, on, by, number, wait=1.5):
    q = packet(0xE, 0, 136); q[0x2C:0x30] = struct.pack('<I', 1); q[0x44:0x50] = struct.pack('<III', by, on, number); q[0x54:0x64] = bytes([1, 1, 0, 0]) + struct.pack('<3f', 0, 0, 30); q[0x64:0x74] = bytes([1, 1, 0, 0]) + struct.pack('<3f', 0, 0, 0); P.send(q)
    while True:
        p, _ = P.until('0E07', wait)
        if U(p, 0x44) == by and U(p, 0x48) == on: return U(p, 0x34), U(p, 0x64), U(p, 0x68), U(p, 0x6C)
def fresh(P): enter(P, B[0], 0, False, P is not A); P.drain(.3); P.id = P.lid(); [o.drain(.05) for o in ALL if o is not P]
def give(P, name, foe):
    """blows of that creature's attack with the ailment until it takes: (blows, level)"""
    n = next(i for i, a in enumerate(ATT[KIND[foe]]) if int(a.split()[0], 16) & 0x2000 and int(a.split()[1], 16) == BIT[name]); level = int(ATT[KIND[foe]][n].split()[2])
    for k in range(1, 900):
        d, st, word, left = blow(P, P.id, FOE[foe], n)
        if word & BIT[name]: P.hp = left; P.start = time.time(); return k, level
        if left == 0 or left < 300: fresh(P)
        if k % 40 == 0: [o.drain(.01) for o in ALL if o is not P]
    return None, level
ALL = []; A, C, G = make(1), make(2), make(3); ALL += [A, C]; invite_all(A, [C]); [to_counter(P, M['counter']) for P in ALL]
q = packet(0xC, 1, 48); q[0x2C:0x30] = struct.pack('<I', QUEST); A.send(q)
if A.until('0C02')[0][0x2C]: fail('the mission could not start')
C.until('1015'); warp(A, QUEST, 0xFFFF, 0xFFFF, 0xFFFF); A.loaded(mission=True); C.until('0236'); C.loaded(mission=True, member=True); time.sleep(.5)
for P in ALL: P.id = P.lid(); P.drain(.3)
CASES = [('burn', 'ageeta'), ('poison', 'ageeta'), ('infection', 'ageeta'), ('sleep', 'ageeta'), ('freeze', 'olgohmon'), ('shock', 'hiru-vol'), ('silence', 'hiru-vol'), ('stun', 'seedmagashi'), ('confusion', 'seedardite'), ('ATP down', 'seedmagashi'), ('DFP down', 'seedmagashi'), ('ATA and EVP down', 'seedmagashi')]
if HOW == 'off':
    seen_ = 0; tries = 0
    for foe, row in ((f, ATT[KIND[f]]) for f in FOE):
        for n, a in enumerate(row):
            for k in range(30):
                d, st, word, left = blow(A, A.id, FOE[foe], n); tries += 1; seen_ |= word | st & 0x800000
                if left < 300: fresh(A)
    ok('switched off: %d blows, no ailment' % tries, seen_ == 0); ok('and nothing told', not [x for x in note(C, A.id, 1.5) if x[1] != 'hit'])
else:
    full = None
    for name, foe in CASES if not os.environ.get('PSU_AIL_SHORT') else []:
        [o.drain(.05) for o in ALL]; fresh(A); k, level = give(A, name, foe)
        if k is None: ok('%s from %s takes' % (name, foe), False); continue
        row = AT[name][level]; secs = row[0]; got = note(A, A.id, secs + 2.2); other = note(C, A.id, .6); bit = BIT[name]
        end = next((x for x in got if x[1] == 'nobody' and x[6] & bit), None); took = end[0] - A.start if end else None
        ok('%s row %d from %s after %d blows: over by itself in %d s' % (name, level, foe, k, secs), end is not None and abs(took - secs) < .6 and not end[2] & bit, took and '%.1f' % took)
        ticks = [x for x in got if x[5] == 0x115210]; full = 1523; want = max(1, int(full * row[2] * .01)) if name in ('burn', 'poison', 'infection') else 0
        if want: ok('   burns %d each %d s' % (want, row[1]), len(ticks) in (secs // row[1], secs // row[1] - 1, (secs - 1) // row[1]) and {x[4] for x in ticks} == {want}, (len(ticks), sorted({x[4] for x in ticks})))
        else: ok('   burns nothing', not ticks)
        ok('   told each second', len([x for x in got if x[1] == 'told' and x[2] & bit]) >= secs - 1); same = lambda l: [(x[1], x[2], x[3], x[4]) for x in l if x[1] == 'nobody']
        ok('   the other player hears the same', same(other)[-1:] == same(got)[-1:] and same(got)[-1:] != [], len(same(other)))
    slot = lambda P, i: next(k for k, x in enumerate(P.account()['Items']) if x['Id'] == i)
    # a unit that keeps them off its wearer
    fresh(A); item_action(A, slot(A, A.unit), 1, A.unit); A.drain(.4); hits = 0
    for name, foe in (('burn', 'ageeta'), ('poison', 'ageeta'), ('sleep', 'ageeta'), ('freeze', 'olgohmon'), ('stun', 'seedmagashi')):
        n = next(i for i, a in enumerate(ATT[KIND[foe]]) if int(a.split()[0], 16) & 0x2000 and int(a.split()[1], 16) == BIT[name])
        for k in range(120):
            d, st, word, left = blow(A, A.id, FOE[foe], n); hits += bool(word)
            if left < 300: fresh(A)
    ok('Cati / Maintenance in the line shield: 600 blows, no status', hits == 0, hits); item_action(A, slot(A, A.unit), 2, A.unit); A.drain(.4); k, level = give(A, 'burn', 'ageeta'); ok('   taken out: they take again', k is not None, k)
    # cures
    def land(P, on, weapon):
        q = packet(0xE, 0, 136); q[0x2C:0x30] = struct.pack('<I', 1); q[0x44:0x50] = struct.pack('<III', P.id, on.id, weapon); P.send(q)
    fresh(A); give(A, 'infection', 'ageeta'); hp = A.hp; item_action(A, slot(A, A.sol), 8, A.sol, 0x3C); A.drain(.3); land(A, A, 0xFFFFFFFF); r = [x for x in note(A, A.id, 2.5)]
    hit = next((x for x in r if x[1] == 'hit'), None); ok('Sol Atomizer: cured, at once and for good', hit and hit[2] == 0 and not [x for x in r[r.index(hit):] if x[2]], hit and hit[2:5]); ok('   the other player hears it', [x for x in note(C, A.id, .3) if x[1] == 'hit'][-1][2] == 0)
    item_action(C, slot(C, C.staff), 1, C.staff); C.drain(.3); item_action(C, slot(C, C.staff), 3, C.staff, 0, 0); C.drain(.3); give(A, 'burn', 'ageeta'); C.drain(.1)
    q = packet(1, 2, 92); q[0x2C:0x30] = struct.pack('<I', C.gid); q[0x34] = 2; q[0x38:0x3C] = struct.pack('<I', 0x11); C.send(q); C.drain(.2); land(C, A, C.staff); r = note(A, A.id, 2.5); hit = next((x for x in r if x[1] == 'hit'), None)
    ok('Reverser from the other player: cured', hit and hit[2] == 0 and not [x for x in r[r.index(hit):] if x[2]], hit and hit[2:5])
    # blows end a freeze; buttons shorten it
    fresh(A); give(A, 'freeze', 'olgohmon'); n = next(i for i, a in enumerate(ATT[KIND['ageeta']]) if a.split()[0] == '01204'); hurts = 0; misses = 0
    while hurts < 12:
        d, st, word, left = blow(A, A.id, FOE['ageeta'], n); hurts += d > 0; misses += d == 0
        if not word & 0x20: break
    ok('frozen: awake after %d blows, none evaded' % AT['freeze'][1][4], hurts == AT['freeze'][1][4] and misses == 0, (hurts, misses))
    fresh(A); give(A, 'freeze', 'olgohmon'); q = packet(1, 0x10, 60); q[0x2C:0x30] = struct.pack('<I', A.gid); q[0x34] = 9; q[0x38:0x3C] = struct.pack('<I', 1); [A.send(q) for _ in range(20)]; r = note(A, A.id, 5); end = next((x for x in r if x[1] == 'nobody' and x[6] & 0x20), None)
    ok('frozen, 20 buttons: loose with 2 s left', end and AT['freeze'][1][0] - 2.2 < end[0] - A.start < AT['freeze'][1][0] - 1.5, end and '%.1f' % (end[0] - A.start))
    # knocked out while it burns
    fresh(A); give(A, 'poison', 'ageeta'); left = 1; k = 0
    while left and k < 900: d, st, word, left = blow(A, A.id, FOE['seedmagashi'], 6 if k % 2 else 0); k += 1
    ok('knocked out: the ailment is gone', left == 0 and word == 0 and st & 0x20000, '%X' % word); ok('   nothing burns after', not [x for x in note(A, A.id, 6) if x[1] == 'nobody' or x[2]])
    # leaving, and coming in late
    fresh(A); give(A, 'infection', 'ageeta'); enter(A, B[1], 0, False, False); r = note(A, A.lid(), 6); ok('in the next block: told once that nothing is left, nothing burns', [x[2] for x in r if x[1] == 'told'] == [0] and not [x for x in r if x[1] == 'nobody'], [x[1:4] for x in r])
    ok('   nor in the block left', not [x for x in note(C, A.id, .5) if x[1] == 'nobody']); enter(A, B[0], 0, False, False); A.drain(.5); A.id = A.lid(); give(A, 'infection', 'ageeta')
    enter(C, B[1], 0, False, False); C.drain(.3); enter(C, B[0], 0, False); r = note(C, A.id, 1.8); ok('who comes in while it burns sees it', any(x[1] == 'told' and x[2] & 4 for x in r), len(r))
    # a kill at once has a base chance below any player's STA
    row = ATT[KIND['seedguardian-sh']][0]; got = 0
    for k in range(120):
        d, st, word, left = blow(A, A.id, FOE['seedguardian-sh'], 0); got += left == 0 and d == 0
        if left < 300: fresh(A)
    ok('SEED-Guardian\'s deadly blow (level %s, base %d): 120 blows, never deadly at once' % (row.split()[2], AT['incapacitation'][int(row.split()[2])][3]), got == 0)
    give(A, 'burn', 'ageeta'); A.g.close(); C.drain(2); C.say('still here'); ok('gone with an ailment: the block goes on', not [x for x in note(C, A.id, 2.5) if x[1] != 'hit'])
print('PASS' if all(checks) else 'FAIL', len([x for x in checks if x]), 'of', len(checks))
