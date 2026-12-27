"""The weapons Sega left unused, played (added 2026-12-26). run.sh starts it. usage: unusedbot.py <account> <host> <rows file> fight | low | city | off
fight: two players in a mission. Every weapon in the bag with its numbers, put on and seen by the other player, an art linked, blows that hurt and give their status, creatures that drop them, picked
up, still there at the next login. city: bought at the maker's counter, sold, a board bought and made, ground. low: the same creatures at level 40, where no A and no S comes. off: sheets/unused_weapons.json on 0: nothing sold or dropped, a bag keeps them."""
import os, sys
MODE = sys.argv.pop(); HERE_ = os.path.dirname(os.path.abspath(__file__)).replace(os.sep, '/') + '/../testailments/ailbot.py'; s_ = open(HERE_, encoding='utf-8').read(); sys.argv.append('on')
s_ = s_.replace('os.path.abspath(__file__)', repr(HERE_), 1); exec(compile(s_[:s_.index('def make(n):')], 'ailbot', 'exec')); run(s_[s_.index('def note('):s_.index('def fresh(')], 'ailbot')
UNUSED = json.load(open(HERE + '/../sheets/unused_weapons.json', encoding='utf-8')); WEAPONS = [r for r in UNUSED['rows'] if r['install']]; BY = {r['name']: r for r in WEAPONS}
DETAIL = {r['item']: r for r in sheet('item_details')}; WORTH = {r['item']: r for r in sheet('item_values')}; RECIPE = {r['board']: r for r in sheet('synthesis')}; SHOP = sheet('shop_items'); SHOPS = {r['id']: r for r in sheet('shops')}
ITEMS_AT, ITEM_SIZE, DETAILS_AT, DETAIL_SIZE = 0x2C + 0x144, 0x24, 0x2C + 0x9B4, 0x48; TYPE = lambda c: int(c[2:4], 16)
item_line = lambda i, code, count, name, more='': '{"Id":%d,"Code":%d,"Count":%d,"Type":%d,"Equipped":0,"PpUsed":0,"Name":"%s","Technics":[]%s}' % (i, code, count, code >> 24, name, more)
def make(n, bag, arts=(), level=70, meseta=None, mag=''):
    P = Player(n); mark = bag[0][0]
    for turn in range(6):      # the server may still write the file after ours
        login(P, turn == 0)
        if turn:
            P.say('/colony'); P.until('021B'); P.arrive(); time.sleep(.5)
            if any(x['Id'] == mark for x in P.account()['Items']): break
        P.g.close(); time.sleep(3 + turn); path = os.path.join(DATA, 'accounts', P.xuid + '.json'); s = open(path, encoding='utf-8-sig').read(); s = re.sub(r'"SaveNumber":(\d+)', lambda m: '"SaveNumber":%d' % (int(m[1]) + 100), s)
        s = re.sub(r'"Level":\d+,"Exp":\d+,"NextItem"', '"Level":%d,"Exp":%d,"NextItem"' % (level, LEVEL70_EXP), s); s = re.sub(r'"Items":\[', lambda m: '"Items":[' + ','.join(item_line(*b) for b in bag) + ',', s, count=1)
        if arts: s = re.sub(r'"Arts":\[(\]?)', lambda m: '"Arts":[' + ','.join('{"Code":%d,"Name":"%s","Level":1,"Exp":0}' % (ART[a], a) for a in arts) + (']' if m[1] else ','), s, count=1)
        if meseta: s = re.sub(r'"Meseta":\d+', '"Meseta":%d' % meseta, s, count=1)
        if mag: s = re.sub(r'"MagStored":\[(\]?)', lambda m: '"MagStored":[' + mag + (']' if m[1] else ','), s, count=1)
        open(path, 'w', encoding='utf-8').write(s); time.sleep(.5)
    else: fail('the bag did not reach the character')
    P.full = P.hp = None; return P
slot = lambda P, i: next(k for k, x in enumerate(P.account()['Items']) if x['Id'] == i)
have = lambda P, code: [x for x in P.account()['Items'] if '%08x' % (x['Code'] & 0xFFFFFFFF) == code]
def again(P):
    """The same player logs in anew: (the 0A0A with the bag, his items)"""
    P.g.close(); time.sleep(3.5); login(P, False); P.say('/colony'); P.until('021B'); P.send(packet(2, 0x1C, 44)); P.held = False; p, got = P.until('0236'); P.send(packet(8, 0x15, 44)); more, got2 = P.until('0A06')
    return next(p for p in got + got2 if cmd(p) == '0A0A'), P.account()['Items']
def bag_of(p, k): return p[ITEMS_AT + k * ITEM_SIZE:ITEMS_AT + (k + 1) * ITEM_SIZE], p[DETAILS_AT + k * DETAIL_SIZE:DETAILS_AT + (k + 1) * DETAIL_SIZE]

if MODE in ('fight', 'off', 'low'):
    first = {}
    for r in sheet('photon_arts'):      # an art for each kind of weapon
        if r['category'] == 'skill' and r['family'] < 26 and r['family'] not in first: first[r['family']] = r['name']
        if r['category'] == 'bullet' and r['family'] not in first: first[r['family']] = r['name']
    first[24] = first[25] = 'Foie'; first = {k: v for k, v in first.items() if v in ART and k in {TYPE(r['code']) for r in WEAPONS}}
    bag = [(0x7000 + i, int(r['code'], 16), 1, r['name']) for i, r in enumerate(WEAPONS)]; A = make(1, bag, sorted(set(first.values()))); C = make(2, [(0x7900, 0x01090000, 1, 'Saber')]); ALL = [A, C]
    p, items = again(A); held = {x['Id']: k for k, x in enumerate(items)}; bad = []
    for (i, code, _, name), r in zip(bag, WEAPONS):
        if i not in held: bad.append(name + ' is gone'); continue
        e, d = bag_of(p, held[i]); want = DETAIL[r['code']]; n = r['numbers']
        if e[8:0xC].hex() != r['code'] or e[0x10:0x12] != bytes.fromhex(want['tail'])[:2] or name.encode('utf-16-le') not in bytes(d) + bytes(p): bad.append('%s: %s' % (name, e.hex()))
        if struct.pack('<4H', n['pp'], n['atp'], n['ata'], n['need']) not in bytes(d): bad.append('%s: numbers %s' % (name, d.hex()))
    ok('a login: all %d in the bag, each with its name, PP, ATP and ATA' % len(WEAPONS), not bad, bad[:3])
    invite_all(A, [C]); [to_counter(P, M['counter']) for P in ALL]; q = packet(0xC, 1, 48); q[0x2C:0x30] = struct.pack('<I', QUEST); A.send(q)
    if A.until('0C02')[0][0x2C]: fail('the mission could not start')
    C.until('1015'); warp(A, QUEST, 0xFFFF, 0xFFFF, 0xFFFF); A.loaded(mission=True); C.until('0236'); C.loaded(mission=True, member=True); time.sleep(.5)
    for P in ALL: P.id = P.lid(); P.drain(.3)
    index = [a['Name'] for a in A.account()['Arts']]; seen = []; linked = []; hurt = {}; status = {}; target = FOE['vahra' if MODE == 'off' else 'polty']
    for (i, code, _, name), r in zip(bag, WEAPONS):
        C.drain(.01); item_action(A, slot(A, i), 1, i); p, _ = C.until('0105'); want = bytes.fromhex(DETAIL[r['code']]['equip'])
        while not (U(p, 0x38) == i and p[0x35] == 1): p, _ = C.until('0105')
        seen.append(want in bytes(p) or (name, p.hex())); A.drain(.02); t = TYPE(r['code'])
        if t in first:
            item_action(A, slot(A, i), 3, i, index.index(first[t]), 0); A.drain(.12); C.drain(.02)
            x = next(x for x in A.account()['Items'] if x['Id'] == i)
            for _ in range(60):
                if x['Technics']: break
                time.sleep(.1); x = next(x for x in A.account()['Items'] if x['Id'] == i)
            linked.append(bool(x['Technics']) or name)
    ok('put on one after the other: the second player gets each weapon\'s model, combo and sound', all(x is True for x in seen), [x for x in seen if x is not True]); ok('an art of its kind on each of %d (%d kinds)' % (len(linked), len(first)), linked and all(x is True for x in linked), [x for x in linked if x is not True])
    if MODE == 'fight':
        big = FOE['drua-gohra']
        for name in ('Fists', 'Huge Cutter', 'Killer Elite', 'Magga Rit', 'Gaozoran Rod'):
            i = next(b[0] for b in bag if b[3] == name); item_action(A, slot(A, i), 1, i); A.drain(.1); hits = []
            for k in range(12):
                d, st, word, left = blow(A, big, A.id, i)
                if left == 0: break
                hits.append(d)
            hurt[name] = max(hits)
        ok('blows: a Huge Cutter hurts more than Fists, a Killer Elite more than a Magga Rit', hurt['Huge Cutter'] > hurt['Fists'] and hurt['Killer Elite'] > hurt['Magga Rit'], hurt)
        for name, bit in (('Frying Pan', 1), ('Hand Spear', 0x10)):
            i = next(b[0] for b in bag if b[3] == name); item_action(A, slot(A, i), 1, i); A.drain(.1); got = None
            for foe in ('koltova', 'vahra', 'delsaban', 'shagreece', 'sendillan', 'gaozoran'):
                left = 1; k = 0
                while left and got is None and k < 60: d, st, word, left = blow(A, FOE[foe], A.id, i); k += 1; got = (foe, k, left) if word & bit else None
                if got: break
            status[name] = got
        ok('statuses: the Frying Pan burns, the Hand Spear silences', all(status.values()), status)
    i = next(b[0] for b in bag if b[3] == 'Apocalypse'); item_action(A, slot(A, i), 1, i); A.drain(.2); drops = []
    for foe, number in FOE.items():
        left = 1; k = 0
        while left and k < 400: d, st, word, left = blow(A, number, A.id, i); k += 1
        for p in A.drain(.35):
            if cmd(p) == '0A02': drops.append((foe, p[0x78:0x7C].hex(), p[0x2E:0x5C].decode('utf-16-le').split('\0')[0], bytes(p[0x74:0x94])))
    mine = {r['item'] for r in UNUSED['drops']}; ours = [d for d in drops if d[1] in mine]
    if MODE == 'low': ok('level 40: %d creatures down, no weapon and no board of ours, their parts do come' % len(FOE), ours and {d[1][:2] for d in ours} == {'07'}, [d[:3] for d in ours])
    elif MODE == 'off': ok('switched off: %d creatures down, none of them dropped' % len(FOE), not [d for d in drops if d[1] in mine and d[1][:2] in ('01', '0d')] and not ours, [d[:3] for d in ours]); ok('   what the bag has stays', len([x for x in A.account()['Items'] if 0x7000 <= x['Id'] < 0x7100]) == len(WEAPONS))
    else:
        want = {(d['from'], d['item']) for d in UNUSED['drops']}; ok('drops: only from their own creature', ours and all((d[0], d[1]) in want for d in ours), [d[:3] for d in ours]); ok('   both a weapon and a board among them', {'01', '0d'} <= {d[1][:2] for d in ours})
        w = next(d for d in ours if d[1][:2] == '01'); b = next(d for d in ours if d[1][:2] == '0d'); n0 = [len(have(A, w[1])), len(have(A, b[1]))]
        for d in (w, b):
            pick = packet(1, 6, 92); pick[0x35] = 6; pick[0x3C:0x5C] = d[3]; A.send(pick); p, _ = A.until('0106')
        time.sleep(3.6); ok('picked up: %s and %s are in the bag' % (w[2], b[2]), [len(have(A, w[1])), len(have(A, b[1]))] == [n0[0] + 1, n0[1] + 1]); p, items = again(A); ok('   and at the next login', len(have(A, w[1])) == n0[0] + 1 and len(have(A, b[1])) == n0[1] + 1)
elif MODE == 'shops':      # only what the counters list; with a database the lists are the host's own, so this shows that they got the new items (or, switched off, that nobody sees them)
    def trip(P, x, y, z): walk(P, x, y, z); P.until('021B'); P.arrive(); P.drain(.1)
    P = Player(1); login(P, True); P.say('/colony'); P.until('021B'); P.arrive(); [trip(P, *at) for at in ((192, 34.7, -520), (4.4, 116.9, -891.5), (-2.8, 226.4, -1289.9), (-482, 280, -1052), (-487, 5.5, 2), (-572, 0, -245))]
    t = packet(0x1A, 1, 0x40); t[0x30:0x34] = struct.pack('<I', 500); P.send(t); P.until('1A02'); q = packet(1, 0x0A, 0x3C); q[0x34] = 1; q[0x38:0x3C] = struct.pack('<I', 500); P.send(q); p = P.until('010A')[0]
    L = [p[0x3C + k * 0x4C + 0x30:0x3C + k * 0x4C + 0x34].hex() for k in range(p[0x36])]; print('GRM\'s weapon counter: %d weapons, ours:' % len(L), [r['name'] for r in WEAPONS if r['code'] in L]); checks.append(len(L) > 50)
else:
    SELL = {c: sorted((r for r in SHOP if r['counter'] == c), key=lambda r: r['order']) for c in {r['counter'] for r in SHOP}}
    def trip(P, x, y, z): walk(P, x, y, z); P.until('021B'); P.arrive(); P.drain(.1)
    def talk(P, c): t = packet(0x1A, 1, 0x40); t[0x30:0x34] = struct.pack('<I', SHOPS[c]['shop']); P.send(t); P.until('1A02')
    def shop(P, kind, param, count=0): q = packet(1, 0x0A, 0x3C); q[0x34], q[0x36], q[0x37] = kind, count, count if kind != 4 else 0; q[0x38:0x3C] = struct.pack('<I', param); P.send(q); return P.until('010A')[0]
    def close(P, c): q = packet(1, 0x0A, 0x3C); q[0x34] = 5; q[0x38:0x3C] = struct.pack('<I', SHOPS[c]['shop']); P.send(q)
    def listed(P, c): p = shop(P, 1, SHOPS[c]['shop']); at = lambda k: 0x3C + k * 0x4C; return [(p[at(k) + 0x30:at(k) + 0x34].hex(), p[at(k):at(k) + 0x2E].decode('utf-16-le').split('\0')[0], U(p, at(k) + 0x34)) for k in range(p[0x36])]
    fists, pan = BY['Fists'], BY['Frying Pan']; mats = [(m['item'], m['count'], m['name']) for m in RECIPE[pan['board']['code']]['materials'][1:]] + [('07010300', pan['board']['photons'], 'Ban-photon')]
    bag = [(0x7000, 0x0f010000, 9, 'Grinder C +1'), (0x7001, int(pan['board']['code'], 16), 1, '[B] Frying Pan')] + [(0x7010 + i, int(c, 16), n, nm) for i, (c, n, nm) in enumerate(mats)]
    A = make(1, bag, meseta=9000000); M0 = A.account()['Meseta']
    [trip(A, *at) for at in ((192, 34.7, -520), (4.4, 116.9, -891.5), (-2.8, 226.4, -1289.9), (-482, 280, -1052), (-487, 5.5, 2), (-572, 0, -245))]
    c = 'fan-parum-grm-500'; talk(A, c); L = listed(A, c); k = next((k for k, x in enumerate(L) if x[0] == fists['code']), None); ok('GRM\'s counter sells Fists, Halbert too, for the sheet\'s price, no S and no A of ours', k is not None and L[k][1:] == ('Fists', fists['price']) and [x[0] for x in L if x[0] in {r['code'] for r in WEAPONS}] == [r['code'] for r in WEAPONS if c in r['shops']], [x for x in L if x[0] in {r['code'] for r in WEAPONS}])
    p = shop(A, 2, k, 1); A.until('0115'); ok('bought', not p[0x35] & 1 and p[0x40:0x44].hex() == fists['code'] and A.meseta == M0 - fists['price'], (A.meseta, M0)); time.sleep(3.6); it = have(A, fists['code'])[0]; m = A.meseta
    shop(A, 2, k, 1); A.until('0115'); time.sleep(3.6); two = [x for x in have(A, fists['code']) if x['Id'] != it['Id']][0]; p = shop(A, 4, two['Id'] & 0xFFFFFFFF, 1); A.until('0115'); ok('a second one sold for the sheet\'s price', A.meseta == m - fists['price'] + WORTH[fists['code']]['sell'], (A.meseta, m, WORTH[fists['code']]['sell'])); close(A, c)
    # ground at the Colony's grinder counter
    A.say('/colony'); A.until('021B'); A.arrive(); door = next(e for e in sheet('exits') if e['id'] == 'colony-grinder-door'); trip(A, 192, 34.7, -520); trip(A, *door['at']); g = next(s for s in SHOPS.values() if s['place'] == 'colony-grinder'); talk(A, g['id'])
    gi = 0x7000; q = packet(0x0A, 9, 0x30); q[0x2C], q[0x2D] = 1, slot(A, gi); q[0x2E:0x30] = struct.pack('<H', slot(A, it['Id'])); A.send(q); p, _ = A.until('0A09'); chance = struct.unpack('<H', p[0x2E:0x30])[0]
    item_action(A, slot(A, gi), 8, gi, 0, slot(A, it['Id'])); A.until('0106'); time.sleep(3.8); x = next(x for x in A.account()['Items'] if x['Id'] == it['Id']); ok('ground: Fists +1 (chance %d of 10000)' % chance, x.get('Grind') == 1, x)
    # a board made in the mag
    A.say('/colony'); A.until('021B'); A.arrive()
    def mag(kind, code=0, item_id=0, n=1, many=0): q = packet(0x13, 0x0F, 104); q[0x2C:0x34] = struct.pack('<IHH', A.gid, kind, n & 0xFFFF); q[0x38:0x3C] = struct.pack('<I', many); q[0x44:0x48] = struct.pack('<I', item_id); q[0x48:0x54] = struct.pack('<I', item_id) + struct.pack('>I', code) + struct.pack('<I', 1); A.send(q); A.drain(.4)
    A.g.close(); time.sleep(4); login(A, False)      # a login starts in the own room, with the mag
    for i, code, n, nm in bag[2:]: mag(0, code, i, n=n)
    mag(2, bag[1][1], bag[1][0], n=0xFFFF); mag(6, many=0, n=0); mag(3, 0x07010300, 0, n=0); mag(11, n=0, many=1); time.sleep(3.8); a = A.account(); job = next((j for j in a['MagBoardJobs'] if j), None); stored = {x['Code'] & 0xFFFFFFFF: x['Count'] for x in a['MagStored']}
    ok('[B] Frying Pan with its Chef\'s Oil and the rest: under way, every material gone', job and job.split()[0] == pan['code'] and not stored, (job, stored))
    if job:
        A.g.close(); time.sleep(4); path = os.path.join(DATA, 'accounts', A.xuid + '.json'); s = open(path, encoding='utf-8-sig').read(); s = re.sub(r'"SaveNumber":(\d+)', lambda m: '"SaveNumber":%d' % (int(m[1]) + 100), s); f = job.split(); s = s.replace(job, ' '.join(f[:2] + ['638000000000000000'] + f[3:])); open(path, 'w', encoding='utf-8').write(s)
        login(A, False); A.drain(.4); mag(7, many=0, n=0); mag(13, int(pan['code'], 16), n=0, many=1); time.sleep(3.8); x = have(A, pan['code']); ok('   done: a Frying Pan of the photon\'s element (fire) in the bag', x and x[0].get('Element') == 1 and x[0].get('ElementPercent', 0) >= 20, x)
        if x: item_action(A, slot(A, x[0]['Id']), 1, x[0]['Id']); p, _ = A.until('0105'); ok('   and it can be held', p[0x35] == 1 and bytes.fromhex(DETAIL[pan['code']]['equip']) in bytes(p))
print('PASS' if all(checks) else 'FAIL', len([x for x in checks if x]), 'of', len(checks))
