"""Yak Maga on a practice server (added 2026-12-26): the disk used, the bullet linked to a crossbow, shot at level 1, 11 and 21, raised a level, logged in again, a second player watching. run.sh starts it
(BOT=yakbot). usage: yakbot.py <account> <host> <rows file> players | old | back     old: the same characters on a server without Yak Maga; back: on one with it again."""
import os, sys
me_ = os.path.abspath(__file__); MODE_ = sys.argv[-1]; sys.argv[-1] = 'players'; s_ = open(os.path.join(os.path.dirname(me_), 'playerailbot.py'), encoding='utf-8').read()
exec(compile(s_[:s_.index('\ndef make(n):')], 'playerailbot', 'exec'))
YAK = next(r for r in sheet('photon_arts') if r['name'] == 'Yak Maga') if MODE_ != 'old' else None; KEEP = os.path.join(os.path.dirname(os.path.abspath(ROWS_)), '..', 'yak-players.json')
BOW, BANGA, CODE, DISK = 0x01150602, 0x05150100, 0x05150800, 0x05080700
def edit(P, change):
    path = os.path.join(DATA, 'accounts', P.xuid + '.json'); a = json.load(open(path, encoding='utf-8-sig')); change(a['Characters'][0]); a['SaveNumber'] += 100; open(path, 'w', encoding='utf-8').write(json.dumps(a).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))      # the server's own way to write a date
def make(n, level):
    P = Player(n); b = 0x7000 + n * 0x100; P.ids = dict(bow=b + 1, disk=b + 2, bow2=b + 3, one=b + 4)
    def change(c):
        c['Level'], c['Exp'] = 70, LEVEL70_EXP; b_ = bytearray(base64.b64decode(c['Block'])); b_[0x42] = {1: 0, 11: 1, 21: 9}[level]; c['Block'] = base64.b64encode(bytes(b_)).decode()      # Hunter, Ranger (bullets to 20), Protranser (to 30)
        c['Items'][:0] = [dict(Id=P.ids['bow'], Code=BOW, Count=1, Type=1, Equipped=0, PpUsed=0, Name='Cubo Upinde', Technics=[]), dict(Id=P.ids['bow2'], Code=BOW, Count=1, Type=1, Equipped=0, PpUsed=0, Name='Cubo Upinde', Technics=[])]
        if level == 1: c['Meseta'] = 30000
        if level == 11: c['Items'][:0] = [dict(Id=P.ids['disk'], Code=0x05080600, Count=3, Type=5, Equipped=0, PpUsed=0, Name='Yak Zagenga', Technics=[])]      # a stack
        c['Arts'][:0] = ([dict(Code=CODE, Name='Yak Maga', Level=level, Exp=0)] if level > 1 else []) + [dict(Code=BANGA, Name='Yak Banga', Level=1, Exp=0)]
    for turn in range(6):
        login(P, turn == 0)
        if turn:
            P.say('/colony'); P.until('021B'); P.arrive(); time.sleep(.5)
            if any(x['Id'] == P.ids['bow'] for x in P.account()['Items']): P.full = P.hp = None; return P
        P.g.close(); time.sleep(3 + turn); edit(P, change); time.sleep(.5)
    fail('the crossbow did not reach the character')
run(s_[s_.index('def note('):s_.index('def fresh(')], 'ailbot'); slot = lambda P, i: next(k for k, x in enumerate(P.account()['Items']) if x['Id'] == i)
run(part('sixbot.py', 'def maybe_reload(', '\n\n\n'), 'sixbot')
run(part('sixbot.py', 'def walk(', '\n\n\n'), 'sixbot'); run(part('sixbot.py', 'ROUTE = [', 'for P in players'), 'sixbot'); run(part('sixbot.py', 'GRM_SHOP =', '\ndef item_action('), 'sixbot')
def step(P): q = packet(5, 3, 0x70); q[0x2C:0x30] = struct.pack('<I', P.gid); q[0x44:0x50] = struct.pack('<fff', 100, 0, 100); return q
arts = lambda P: {a['Code'] & 0xFFFFFFFF: a for a in P.account()['Arts']}
def stance(P): q = packet(1, 4, 56); q[0x2C:0x30] = struct.pack('<I', P.gid); q[0x34:0x38] = struct.pack('<I', 2); P.send(q); P.drain(.1)      # gun in hand
log = lambda: open(LOG, encoding='utf-8', errors='replace').read()
def row(level): t = YAK['tiers'][(level - 1) // 10]; return bytes.fromhex(t['head'] + t['pairs'])
SEEN = {}
rd_ = Player.rd
def rd(self, timeout=8): p = rd_(self, timeout); SEEN.setdefault(self.name, []).append(p); return p
rd.__defaults__ = rd_.__defaults__; Player.rd = rd
def carries(ps, level):
    """whether a message the game takes its arts from (0A0A the bag, 0A0B one art) holds the bullet's own row, as the game has it after turning the two last words round"""
    r = row(level)[:0xC]; return any(cmd(p) == '0A0A' and r in bytes(p) for p in ps)
if MODE_ == 'players':
    ALL = []; A, C, G = make(1, 1), make(2, 11), make(3, 21); ALL += [A, C, G]; [o.drain(.2) for o in ALL]
    has = lambda P, i: any(x['Id'] == P.ids[i] for x in P.account()['Items'])
    for name, at in ROUTE: walk(A, *at); A.until('021B'); A.arrive()
    want = counter(A, 'discs'); k = next(i for i, x in enumerate(want) if x['name'] == 'Yak Maga'); p = shop(A, BUY, k, 1); A.ids['disk'] = struct.unpack('<I', p[0x3C:0x40])[0] if p else 0; time.sleep(3.5)
    ok('bought at the GRM disk counter on Parum: right after Yak Zagenga, for 25,000 Meseta', p and want[k - 1]['name'] == 'Yak Zagenga' and any(x['Id'] == A.ids['disk'] and x['Code'] == DISK for x in A.account()['Items']) and A.account()['Meseta'] == 5000, A.account()['Meseta'])
    A.drain(.1); item_action(A, slot(A, A.ids['disk']), 7, A.ids['disk'], 0x24); ps = A.drain(4.5); a = arts(A); ok('the disk teaches it: level 1, the disk is used up', CODE in a and a[CODE]['Level'] == 1 and not has(A, 'disk'), a.get(CODE))
    ok('   the game gets AOTI\'s own row at once (0A0B)', any(cmd(p) == '0A0B' and row(1)[:0xC] in bytes(p) for p in ps), [cmd(p) for p in ps])
    C.drain(.1); item_action(C, slot(C, C.ids['disk']), 7, C.ids['disk'], 0x24); C.drain(3); [(C.send(w_), C.drain(.2)) for w_ in [step(C)] * 3]; maybe_reload(C, 3); ok('a disk from a stack (Yak Zagenga): learned too, the bag comes with the next load', 0x05150700 in arts(C) and any(cmd(p) == '0A0A' and bytes.fromhex('030001000501070a01010e01') in bytes(p) for p in SEEN['SIX2']))
    invite_all(A, [C, G]); [to_counter(P, M['counter']) for P in ALL]
    q = packet(0xC, 1, 48); q[0x2C:0x30] = struct.pack('<I', QUEST); A.send(q)
    if A.until('0C02')[0][0x2C]: fail('the mission could not start')
    for P in (C, G): P.until('1015')
    warp(A, QUEST, 0xFFFF, 0xFFFF, 0xFFFF); A.loaded(mission=True); [(P.until('0236'), P.loaded(mission=True, member=True)) for P in (C, G)]; time.sleep(.5)
    for P in ALL: P.id = P.lid(); P.drain(.3)
    ok('the bags at level 11 and 21 carry those rows', carries(SEEN['SIX2'], 11) and carries(SEEN['SIX3'], 21) and not carries(SEEN['SIX2'], 21))
    def link(P, bow, code):
        at = [x['Code'] & 0xFFFFFFFF for x in P.account()['Arts']].index(code); item_action(P, slot(P, P.ids[bow]), 1, P.ids[bow]); P.drain(.25); [o.drain(.05) for o in ALL if o is not P]; item_action(P, slot(P, P.ids[bow]), 3, P.ids[bow], at, 0); r = P.drain(.4)
        return r, [p for o in ALL if o is not P for p in o.drain(.3) if cmd(p) == '0105']
    for P, level, foe, secs in ((A, 1, 'koltova', 30), (C, 11, 'delsaban', 45), (G, 21, 'vahra', 60)):
        r, others = link(P, 'bow', CODE); ok('level %d: linked, the others hear it' % level, any(cmd(p) == '0105' for p in r) and len(others) == 2, len(others)); words = set(); n = 0; d0 = {}
        for k in range(40):
            d, st, word, left = blow(P, FOE[foe], P.id, P.ids['bow']); n += d > 0
            if d: words.add(st & ~(1 | 0x400000 | 0x800000)); d0[bool(st & 0x400000)] = d
            if word & 0x4000: break
        t0 = time.time(); ok('   %s falls (word 100), its ATP is lowered after %d shots' % (foe, k + 1), words == {0x100} and word & 0x4000, ([hex(x) for x in words], d0))
        if level == 1: got = note(P, FOE[foe], secs + 1.5); other = note(C, FOE[foe], .5); e = next((x for x in got if x[1] == 'nobody' and x[6] & 0x4000), None); ok('   for %d s, the other player hears the same' % secs, e and abs(e[0] - t0 - secs) < .7 and any(x[1] == 'nobody' and x[6] & 0x4000 for x in other), e and '%.1f' % (e[0] - t0))
    time.sleep(1); ok('levels of the lowered ATP by the bullet\'s level: 1, 2, 3', [('has 4000 level %d' % l) in log() for l in (1, 2, 3)] == [True] * 3, sorted(set(re.findall(r'ailment: (\w+ has \w+ level \d)', log()))))
    for P in ALL: stance(P)
    q = packet(1, 2, 92); q[0x2C:0x30] = struct.pack('<I', A.gid); q[0x34] = 2; q[0x38:0x3C] = struct.pack('<I', 0x11); A.send(q); A.drain(.5); [(q.__setitem__(slice(0x2C, 0x30), struct.pack('<I', P.gid)), P.send(q), P.drain(.4)) for P in (C, G)]; ok('a shot takes 5, 7 and 9 PP', all('SIX%d spent %d PP from Cubo Upinde' % x in log() for x in ((1, 5), (2, 7), (3, 9))), re.findall(r'SIX\d spent \d+ PP from [A-Za-z ]+', log()))
    link(A, 'bow2', BANGA); w = {blow(A, FOE['koltova'], A.id, A.ids['bow2'])[1] & ~(1 | 0x10 | 0x400000 | 0x800000) for _ in range(40)}; own = {1: 0x80, 3: 0x100, 4: 0x400, 5: 0x200}.get(next(r['does'][0] for r in sheet('player_reactions') if r['name'] == 'Yak Banga'), 0) if next(r['value'] for r in sheet('damage_rules') if r['id'] == 'reactions_from_players') else 0; ok('Yak Banga: only what its own row does to a creature (a twitch since 2026-12-26), no lowered ATP', own in w and w <= {0, own}, w)
    link(A, 'bow', CODE)
    for k in range(1500):
        blow(A, FOE['koltova'], A.id, A.ids['bow'])
        if k % 40 == 0: [o.drain(.01) for o in (C, G)]
        if k % 20 == 0 and "SIX1's Yak Maga reached level" in log(): break
    time.sleep(3.5); ok('it gains experience: level 2 after %d shots' % k, arts(A)[CODE]['Level'] >= 2, arts(A)[CODE])
    json.dump({'xuid': [P.xuid for P in ALL], 'run': RUN}, open(KEEP, 'w')); [P.g.close() for P in ALL]; time.sleep(4)
else:
    k = json.load(open(KEEP)); P = Player(1); P.xuid = k['xuid'][0]; b = 0x7100; P.ids = dict(bow=b + 1, disk=b + 2); was = json.load(open(os.path.join(DATA, 'accounts', P.xuid + '.json'), encoding='utf-8-sig'))['Characters'][0]; lv = next(a['Level'] for a in was['Arts'] if a['Code'] & 0xFFFFFFFF == CODE)
    login(P, False); ps = P.drain(.5); P.say('/colony'); q, got = P.until('021B'); P.arrive(); P.drain(1); ps = SEEN[P.name]; time.sleep(3.5); a = arts(P); c = P.account()
    ok('logged in, walks about (%s)' % MODE_, True); ok('   nothing lost: art level %d, linked to its crossbow' % lv, a.get(CODE, {}).get('Level') == lv and next(x for x in c['Items'] if x['Id'] == P.ids['bow'])['Technics'] == [CODE], (a.get(CODE), [x.get('Technics') for x in c['Items'] if x['Id'] == P.ids['bow']]))
    if MODE_ == 'back': ok('   the bag the game gets has the art again', carries(ps, lv))
print('PASS' if all(checks) else 'FAIL', len([x for x in checks if x]), 'of', len(checks))
