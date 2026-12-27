"""Every used item and every trap, played by three players in a mission (added 2026-12-26). run.sh starts it. usage: usedbot.py <account> <host> <rows file> on | off
on: what sheets/consumables.json and player_traps.json say, seen the same by the others. off: built with damage_rules used_items 0: only the five medicines heal, as before."""
import os, sys
MODE = sys.argv.pop(); HERE_ = os.path.dirname(os.path.abspath(__file__)).replace(os.sep, '/') + '/../testunused/unusedbot.py'; s_ = open(HERE_, encoding='utf-8').read(); sys.argv.append('off')
s_ = s_.replace('os.path.abspath(__file__)', repr(HERE_), 1); exec(compile(s_[:s_.index("if MODE in ('fight'")].replace('MODE = sys.argv.pop(); ', 'sys.argv.pop(); ', 1), 'unusedbot', 'exec'))
EAT = {r['item']: r for r in sheet('consumables')}; TRAPS = {r['code']: r for r in sheet('player_traps')}; GIVES = {r['code']: r for r in sheet('player_ailments') if r['kind'] == 'trap'}; DOES = {r['code']: r for r in sheet('player_reactions') if r['kind'] == 'trap'}
OUT = {int(r['bit'], 16): int(r['kept_out_by'], 16) for r in sheet('ailments')}; AILS = {r['id']: r['levels'] for r in sheet('ailments')}; SHEETFOE = {r['id']: r for r in sheet('enemies')}; NATURE = {r['kind']: r for r in sheet('enemy_attacks')}; KEPT = {e: int(NATURE[r['kind']]['immune'], 16) for e, r in SHEETFOE.items() if r['kind'] in NATURE}
goods = [c for c in EAT] ; bag = [(0x7000 + i, int(c, 16), {'03010200': 20, '03032400': 60, '03031900': 40}.get(c, 9), EAT[c]['name']) for i, c in enumerate(goods)]; laid = [(0x7100 + i, int(c, 16), 9, r['name']) for i, (c, r) in enumerate(TRAPS.items())]; TID = {'%08x' % c: i for i, c, _, _ in laid}; ID = {'%08x' % c: i for i, c, _, _ in bag}
A = make(1, bag); C = make(2, [(0x7300 + i, int(c, 16), 5, EAT[c]['name']) for i, c in enumerate(('03010700', '03010800', '03010600', '03010300', '03032400', '03030200'))] + laid); G = make(3, [(0x7400, 0x03010900, 1, 'Scape Doll')]); ALL = [A, C, G]; CID = {c: 0x7300 + i for i, c in enumerate(('03010700', '03010800', '03010600', '03010300', '03032400', '03030200'))}
invite_all(A, [C, G]); [to_counter(P, M['counter']) for P in ALL]; q = packet(0xC, 1, 48); q[0x2C:0x30] = struct.pack('<I', QUEST); A.send(q)
if A.until('0C02')[0][0x2C]: fail('the mission could not start')
[P.until('1015') for P in (C, G)]; warp(A, QUEST, 0xFFFF, 0xFFFF, 0xFFFF); A.loaded(mission=True)
for P in (C, G): P.until('0236'); P.loaded(mission=True, member=True)
time.sleep(.5)
for P in ALL: P.id = P.lid(); P.drain(.3)

AT70 = next(r for r in sheet('enemy_levels') if r['level'] == 140)
def DFP(f): return int(AT70['dfp'] * SHEETFOE[f]['dfp_rate'])


def lands(P, on, item):
    """The game's report that the item landed on them; the answer as (amount, status, ailments, health, attack flags, attack ailments)"""
    for t in on:
        q = packet(0xE, 0, 136); q[0x2C:0x30] = struct.pack('<I', 1); q[0x44:0x50] = struct.pack('<III', P.id, t, item); P.send(q); p, _ = P.until('0E07')
        while U(p, 0x48) != t or U(p, 0x44) != P.id: p, _ = P.until('0E07')
        yield U(p, 0x34), U(p, 0x64), U(p, 0x68), U(p, 0x6C), U(p, 0x84), U(p, 0x88)


def use(P, code, on=None, ids=None):
    i = (ids or ID)[code]; item_action(P, PLACE_IN(P, i), 8, i, 0x3C); p, _ = P.until('0105')
    while not (U(p, 0x38) == i and p[0x35] == 8): p, _ = P.until('0105')
    return list(lands(P, on or [P.id], i))


BAGS = {}
def PLACE_IN(P, i):
    """The place in the bag; asked of the save once, then only when something ran out"""
    if P not in BAGS or i not in BAGS[P]: time.sleep(3.6); BAGS[P] = {x['Id']: k for k, x in enumerate(P.account()['Items'])}
    return BAGS[P].get(i, 0)


def again_(P): BAGS.pop(P, None)
def heard(P, who, wait=.25): return note(P, who, wait)
one = lambda P, code, **k: use(P, code, **k)[0]
FULL = one(A, '03010200')[3]; amount = lambda r: (FULL * abs(r['heal']) // 100 if r['percent'] else abs(r['heal'])); HURTS, HEALS_, DOWN, UP, RAISED, TOOK = 1, 0x80000, 0x20000, 0x40000, 0x1000000, 0x800000
bits = lambda r: 0xF80000 & ~0x800000 | 0x2000 if r['ailment'] == '802000' else int(r['ailment'], 16)
if MODE == 'off':
    r = one(A, '03032400'); ok('switched off: Miyage Mate hurts nobody', r[0] == 0 and r[3] == FULL, r); d = [blow(C, FOE[f], C.id, TID[t]) for f in ('vahra', 'polty') for t in ('0c010000', '0c020000') if not item_action(C, PLACE_IN(C, TID[t]), 7, TID[t])]; ok('   traps do no damage', not any(x[0] for x in d), d)
    raised = [use(A, c)[0] for c in ('03010a00', '03010e00', '03031a00', '03030200')]; ok('   no boost, no drink', not any(x[1] or x[2] for x in raised), raised)
else:
    def seen(who, r): h = [x for P in (C, G) for x in [x for x in heard(P, who) if x[1] == 'hit'][-1:]]; return len(h) == 2 and all((x[3], x[4]) == (r[3], r[0]) for x in h)
    clear = lambda: [P.drain(.05) for P in ALL]
    # what hurts: a share of the full health, whatever is left of it; the others see it
    bad = []; table = []
    for c in [c for c in goods if EAT[c]['heal'] < 0]:
        one(A, '03010200'); clear(); r = one(A, c); want = amount(EAT[c])
        if (r[0], r[3]) != (want, FULL - want) or r[1] & 0xFFFFF != HURTS or r[4] != 0x45200 or not seen(A.id, r): bad.append((EAT[c]['name'], r))
        table.append((EAT[c]['name'], r[0]))
    ok('seven that hurt, by their share of the full %d, seen by the two others' % FULL, len(table) == 7 and not bad, bad[:2] or table)
    r = list(use(A, '03031e00', [C.id])); ok('   not the others', r[0][0] == 0 and r[0][1] == 0, r)
    one(A, '03010200'); hp = one(A, '03032400')[3]; bad = []; table = []
    for c in sorted((c for c in goods if EAT[c]['heal'] > 0 and not EAT[c]['revive'] and EAT[c]['heal'] != 100), reverse=True):
        if c == '03010100': one(A, '03010200'); hp = one(A, '03032400')[3]
        clear(); r = one(A, c); want = amount(EAT[c]); hp += want
        if (r[0], r[3]) != (want, hp) or r[1] != HEALS_ or r[4] != 0x1400 or not seen(A.id, r): bad.append((EAT[c]['name'], r, hp))
        table.append((EAT[c]['name'], r[0]))
    ok('%d drinks, sweets and mates that heal, each by its amount, seen by the others' % len(table), len(table) == 27 and not bad, bad[:3] or sorted({x[1] for x in table}))
    one(A, '03010200'); one(A, '03032000'); r = one(A, '03030200'); one(A, '03010200'); r2 = one(A, '03030200'); ok('   at full health nothing is added', r[0] == 30 and r2[0] == 0 and r2[3] == FULL, (r, r2))
    # ailments: Sega's chance, the base less the player's STA, from one item landing again and again
    bad = []; took = []
    for c in [c for c in goods if 0 < bits(EAT[c]) < 0x400]:
        r = one(A, c); i = ID[c]; bit = bits(EAT[c]); word = r[2]; k = 1
        while not word & bit and k < 900:
            k += 1; r = next(lands(A, [A.id], i)); word = r[2]
            if k % 50 == 0: clear()
        clear(); time.sleep(1.2); told = [x for x in heard(C, A.id, .3) if x[1] == 'told' and x[2] & bit]
        if not word & bit or not r[1] & TOOK or r[4] != 0x2200 or r[5] != bit or not told: bad.append((EAT[c]['name'], k, r, len(told)))
        took.append((EAT[c]['name'], '%X' % bit, k)); clear(); r = one(A, '03031900')
        if r[2] or not r[1] & HEALS_: bad.append(("Bruce's Ointment after " + EAT[c]['name'], r))
    ok('nine that make ill: each its own ailment, not every time (it depends on STA), and Bruce\'s Ointment cures each', len(took) == 9 and not bad, bad[:3] or took)
    r = next(lands(C, [A.id], 0xFFFFFFFF)); ok('   nothing left', r[2] == 0, r)
    # boosts
    foe = FOE['koltova']; saber = 0x7F00; bad = []; plain = None
    for c in [c for c in goods if bits(EAT[c]) & 0x780000]:
        clear(); r = one(A, c); time.sleep(1.1); told = [x for P in (A, C, G) for x in [x for x in heard(P, A.id, .2) if x[1] == 'told'][-1:]]; b = bits(EAT[c])
        if r[2] & b != b or not r[1] & RAISED or r[1] & HURTS or r[4] != 0x2400 or len(told) < 3 or any(x[2] & b != b for x in told): bad.append((EAT[c]['name'], r, told))
    ok('nine that make stronger: always, told to all three', not bad, bad[:2]); r = one(A, '03031900'); ok('   a cure leaves them stronger', r[2] & 0x780000 == 0x780000, r)
    t0 = time.time(); [P.drain(.01) for P in ALL]; one(A, '03030200'); r = note(A, A.id, 9); drained = [x[4] for x in r if x[1] == 'nobody' and x[4]]; ok('   Megistaride also takes %d in a hundred of the health now and then (Sega\'s row: number 1A is every boost and draining)' % AILS['draining'][1][2], drained and set(drained) == {FULL * AILS['draining'][1][2] // 100}, drained)
    # the fallen: atomizers, then the doll
    def fall(P, ids=None):
        one(P, '03032400', ids=ids); r = one(P, '03032400', ids=ids); assert r[3] == 0 and r[1] & DOWN, r; return r
    r = fall(A); ok('Miyage Mate twice: down, and every ailment and boost gone', r[2] == 0, r); clear(); r = one(A, '03030200'); ok('   a drink does not raise', r[0] == 0 and r[3] == 0 and r[1] & DOWN, r)
    r = use(C, '03010700', [A.id, C.id, G.id], CID); ok('Moon Atomizer from another: up with a quarter, the living get nothing', r[0][0] == FULL // 4 == r[0][3] and r[0][1] == UP and r[0][4] == 0x1C00 and not any(x[0] for x in r[1:]), r)
    fall(A); r = use(C, '03010800', [A.id, G.id], CID); ok('Moon Atomizer X: up with all', r[0][0] == FULL == r[0][3] and r[0][1] == UP and r[0][4] == 0x21C00 and r[1][0] == 0, r)
    one(A, '03032400'); r = use(C, '03010300', [A.id, C.id, G.id], CID); ok('Star Atomizer: everyone near by full, as before', r[0][3] == FULL and r[0][1] == HEALS_ and r[0][4] == 0x1400, r)
    def down(P): q = packet(1, 0x10, 60); q[0x2C:0x30] = struct.pack('<I', P.gid); q[0x34] = 7; clear(); P.send(q)
    def told_doll(P, who, i):
        got = {'use': None, 'hp': None, 'asked': False}; end = time.time() + 1.5
        while time.time() < end:
            try: p = P.rd(max(.01, end - time.time()))
            except (socket.timeout, TimeoutError): break
            if cmd(p) == '0105' and U(p, 0x38) == i and p[0x35] == 8: got['use'] = p[0x36]
            if cmd(p) == '0E09' and U(p, 0x2C) == who and got['hp'] is None: got['hp'] = (U(p, 0x30), U(p, 0x34), U(p, 0x38))
            if cmd(p) == '0111': got['asked'] = p[0x34]
        return got
    item_action(A, PLACE_IN(A, ID['03010900']), 8, ID['03010900'], 2); A.drain(.4); again_(A); time.sleep(3.6); n0 = have(A, '03010900')[0]['Count']; ok('a Scape Doll used by hand: kept', n0 == 9, n0)
    fall(A); down(A); g = [told_doll(P, A.id, ID['03010900']) for P in (A, C, G)]; time.sleep(3.6); n1 = have(A, '03010900')[0]['Count']; ok('down with Scape Dolls: one is used, full health for all to see, no question', all(x['use'] == 2 and x['hp'] == (0, 0, FULL) for x in g) and not g[0]['asked'] and n1 == n0 - 1, (g, n1))
    r = one(A, '03031e00'); ok('   on their feet again', r[3] == FULL - amount(EAT['03031e00']), r)
    # traps
    bad = []; table = []; luck = 100
    for t, row in TRAPS.items():
        name = row['name']; foes = [f for f in FOE if not KEPT.get(f, 0) & int(GIVES[t]['bit'], 16)] if t in GIVES else list(FOE); f = foes[len(table) % len(foes)]; i = TID[t]; clear(); item_action(C, PLACE_IN(C, i), 7, i); C.drain(.2)
        strength = int((100 + 70) * (luck // 100 + 1) * row['power'] / 10); want = max(0, (strength - DFP(f)) * .2); hits = [blow(C, FOE[f], C.id, i) for _ in range(12)]; plain = {int(want), int(want * 1.5)}
        st = 0
        for x in hits: st |= x[1]
        does = {1: 0x80, 2: 0, 3: 0x100, 4: 0x400, 5: 0x200, 6: 0}.get((DOES[t]['does'][0]), 0); word = hits[-1][2] | hits[0][2]
        gives = int(GIVES[t]['bit'], 16) if t in GIVES and GIVES[t]['levels'][0] else 0
        if any(abs(x[0] - w) > 1 for x in hits for w in [min(plain, key=lambda w: abs(w - x[0]))]) or (int(want) and not st & 1) or int(want) and does and not st & does or gives and not any(x[2] & gives or x[2] & OUT[gives] for x in hits):      # one that is running keeps some others out (ailments.json kept_out_by)
            bad.append((name, f, DFP(f), want, [x[0] for x in hits], '%X' % st, '%X' % word, does))
        table.append((name, f, sorted({x[0] for x in hits}), '%X' % (st & 0x700), '%X' % gives))
    ok('%d traps of a level 70: damage by Sega\'s sum, what each does and gives' % len(table), len(table) == 23 and not bad, bad[:4]); [print('    ', x) for x in table]
    r = blow(C, A.id, C.id, TID['0c010000']); ok('   to another player: nothing', r[0] == 0 and r[3] > 0, r)
    use(C, '03030200', ids=CID); r = blow(C, FOE['vahra'], C.id, TID['0c010000']); ok('   it still counts when something else was used before it went off', r[0] > 0, r)
    # the last one of a stack, and the next login
    time.sleep(3.6); have0 = {x['Name']: x['Count'] for x in A.account()['Items'] if 0x7000 <= x['Id'] < 0x7200}; p, items = again(A); now = {x['Name']: x['Count'] for x in items if 0x7000 <= x['Id'] < 0x7200}; ok('at the next login the bag is the same, nothing taken away', now == have0 and len(now) > 50, (len(now), [k for k in have0 if have0[k] != now.get(k)][:5]))
print('PASS' if all(checks) else 'FAIL', len([x for x in checks if x]), 'of', len(checks))
