"""Clad 6's own type, Braver (sheets/new_class.json, server/Data/NewClass.cs, added 2026-12-26), with two fake players on a practice server: nobody is offered it or
gets it outside Clad 6; its clerk stands there and talks; the window lists it alone, and for a Braver the others; the weapons come off and none goes back into the hands;
the control room's missions count as Clad 6; every way out (cube, My Room door, login, another party's mission) gives the earlier type and its weapons back.
usage: python -B -X utf8 tools/braverbot.py <account json holding a character> <host> [on | keep | off]: the switches the server was built with
(MELTY_NET_DIR the server's data, PSU_LOGIN_PORT, PSU_GAME_PORT as sixbot.py)"""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__)); WAY = sys.argv[3] if len(sys.argv) > 3 else 'on'
s_ = open(os.path.join(HERE, 'sixbot.py'), encoding='utf-8').read()
exec(compile(s_[:s_.index('# ---------- login: six')], 'sixbot', 'exec'))
exec(compile(s_[s_.index('def place_of('):s_.index('def heal_round')], 'sixbot', 'exec'))
Player.rd.__defaults__ = (30,); Player.until.__defaults__ = (30,)
NEW = {r['id']: r['value'] for r in sheet('new_class')}
JOB, NAME = NEW['job'], NEW['name']
CLAD = next(z for z in ZONES if z['id'] == 'clad-6'); ROOM = next(z for z in ZONES if z['id'] == 'my-room'); COLONY = next(z for z in ZONES if z['kind'] != 'room')
CLERK = next(n for n in sheet('talk_npcs') if n['id'] == NEW['npc'])
PICKS = {r['job']: r for r in sheet('class_picks')}
LEVELS_ = {(r['job'], r['class_level']): r for r in sheet('class_levels')}
BASE = {(r['race'], r['sex']): r for r in sheet('levels') if r['level'] == 1}
CONTROL = 360; GROUP = 'Plains Overlord'
checks = []


def ok(what, good, more=''):
    checks.append(bool(good)); print(('ok   ' if good else 'BAD  ') + what + (' (%s)' % (more,) if more != '' and not good else ''), flush=True)


def saved_is(P, test, seconds=8):
    """The saved character once `test` holds (saves are written in the background), or as it is after that time."""
    end = time.time() + seconds
    while True:
        c = P.account()
        if test(c) or time.time() > end:
            return c
        time.sleep(.1)


job_in = lambda c: base64.b64decode(c['Block'])[0x42]
held_in = lambda c: sorted(i['Name'] for i in c['Items'] if i['Equipped'] and i['Type'] == 1)
said_in = lambda ps: [p[0x44:].decode('utf-16-le', 'ignore').split('\0')[0] for p in ps if cmd(p) == '0304']


def sheet_of(p, who='SIX1'):
    """the type byte of that player's character block in a 010D or 0201 (the block begins with the name)"""
    at = p.find(who.encode('utf-16-le').ljust(0x40, b'\0'))
    return None if at < 0 else p[at + 0x42]


name_of = lambda P: P.name.encode('utf-16-le').ljust(0x40, b'\0')
MONGO = any(l.split('=', 1)[1].strip() for l in open(os.path.join(DATA, 'server.ini')) if l.startswith('mongo_uri'))


def ask_window(P):
    q = packet(1, 0x10, 60); q[0x2C:0x30] = struct.pack('<I', P.gid); q[0x34] = 2; P.send(q)
    t, _ = P.until('0113'); i, _ = P.until('1A07')
    table, listed = t[0x34:0x334], [j for j, x in enumerate(i[0x38:0x48]) if x]
    price, no = struct.unpack('<II', i[0x30:0x38])
    rows = {j: (struct.unpack_from('<I', table, j * 0x30)[0], struct.unpack_from('<H', table, j * 0x30 + 0x18)[0], list(struct.unpack_from('<8H', table, j * 0x30 + 0x1C)), struct.unpack_from('<H', table, j * 0x30 + 0x2C)[0]) for j in range(16)}
    return listed, price, no, rows


def pick(P, job):
    P.drain(.2); q = packet(1, 0x10, 60); q[0x2C:0x30] = struct.pack('<I', P.gid); q[0x34] = 3; q[0x38:0x3C] = struct.pack('<I', job); P.send(q)
    return P.drain(1.2)


def item_act(P, slot, action, item_id):
    q = packet(1, 5, 0x44); q[0x2C:0x30] = struct.pack('<I', P.gid)
    q[0x34], q[0x35] = slot, action; q[0x38:0x3C] = struct.pack('<I', item_id); P.send(q)
    return [p for p in P.drain(.8) if cmd(p) == '0105']


def cube(P, name):
    P.drain(.2); P.send(packet(2, 0x1D, 48)); p = P.until('021E')[0]; n = struct.unpack('<I', p[0x2C:0x30])[0]
    names = {p[0x38 + i * 0x34:0x58 + i * 0x34].decode('utf-16-le').split('\0')[0]: struct.unpack('<I', p[0x30 + i * 0x34:0x34 + i * 0x34])[0] for i in range(n)}
    q = packet(2, 0x1F, 52); q[0x2C:0x34] = struct.pack('<II', names[name], 0); P.send(q)
    got = P.until('021B')[1]; P.send(packet(2, 0x1C, 44)); got += P.until('0236')[1]; P.zone = [x for x in got if cmd(x) == '020F']
    P.loaded(); return got + P.drain(.8)


def door_home(P):
    """the lobby's own My Room door: the game walks there (0807) and keeps the bag it holds"""
    q = packet(8, 7, 60); q[0x2C:0x36] = struct.pack('<IHHH', ROOM['quest'], ROOM['zone'], ROOM['map'], 0); P.send(q)
    got = P.until('0236')[1]; P.loaded(); P.send(packet(0x13, 0x28, 48)); return got + P.drain(1)      # 1328: the room is there


def out(P):
    P.g.close(); time.sleep(1)


def back_in(P, field):
    """login again; field: 'back to the previous field' on the character screen"""
    s = socket.create_connection((HOST, int(os.environ['PSU_LOGIN_PORT'])), 5); recv_packet(s)
    q = packet(2, 0x19, 100); q[0x2C:0x2C + 17] = ('X' + P.xuid).encode(); s.sendall(q)
    P.gid, key = struct.unpack('<II', recv_packet(s)[0x2C:0x34]); s.close()
    P.g = socket.create_connection((HOST, int(os.environ['PSU_GAME_PORT'])), 5); P.port = P.g.getsockname()[1]; P.held = False; recv_packet(P.g)
    q = packet(2, 0x0D, 60); q[0x2C:0x34] = struct.pack('<II', P.gid, key); P.send(q); recv_packet(P.g)
    q = packet(2, 0x0B, 52); q[49] = 1 if field else 0; P.send(q)
    got = P.until('0A0A')[1]; P.send(packet(2, 0x1C, 44)); got += P.until('0236')[1]; P.loaded()
    if not field: P.send(packet(0x13, 0x28, 48))
    return got + P.drain(1.2)


def bag(got):
    return next(p for p in reversed(got) if cmd(p) == '0A0A')


def in_hand(p):
    """names of the weapons an 0A0A shows in the hands"""
    d = p[0x2C:]
    return sorted(d[0x9B4 + i * 0x48:0x9B4 + i * 0x48 + 0x2E].decode('utf-16-le', 'ignore').split('\0')[0] for i in range(d[0]) if d[0x144 + i * 0x24] and d[0x9B4 + i * 0x48 + 0x2F] == 1)


def blow(P, by):
    q = packet(0xE, 0, 136); q[0x2C:0x30] = struct.pack('<I', 1); q[0x44:0x50] = struct.pack('<III', by, P.id, 0); P.send(q)
    try: p, _ = P.until('0E07', 1.5)
    except (socket.timeout, TimeoutError): return None
    return struct.unpack('<I', p[0x34:0x38])[0], struct.unpack('<I', p[0x6C:0x70])[0]


# ---- a character made with the type byte of a changed game
bad_one = Player(9); src = json.load(open(SRC, encoding='utf-8')); keep_src = src['Characters'][0]['Block']
login_block = bytearray(base64.b64decode(keep_src)); login_block[0x42] = JOB; tmp = os.path.join(DATA, 'braver.json')
src['Characters'][0]['Block'] = base64.b64encode(bytes(login_block)).decode(); json.dump(src, open(tmp, 'w', encoding='utf-8')); SRC, plain = tmp, SRC
login(bad_one, True); c = saved_is(bad_one, lambda c: True); ok('made as a Braver by a changed game: a Hunter comes out', job_in(c) == 0, job_in(c)); out(bad_one)
login_block[0x42] = 0; src['Characters'][0]['Block'] = base64.b64encode(bytes(login_block)).decode(); json.dump(src, open(tmp, 'w', encoding='utf-8'))
A, C = Player(1), Player(2); login(A, True); login(C, True)
for P in (A, C): P.id = P.lid()
c = saved_is(A, lambda c: c['Items']); bag_was, start = [(i['Id'], i['Name'], i['Count']) for i in c['Items']], held_in(c)
ok('a new Hunter with weapons in hand', job_in(c) == 0 and start, start)
if not start: fail('nothing in hand to test with')

# ---- outside Clad 6
listed, price, no, rows = ask_window(A)
ok('the type window in %s: the 15 types, not %s' % (c['Map'], NAME), listed == sorted(PICKS) and JOB not in listed and rows[JOB][:2] == (0, 0), listed)
got = pick(A, JOB); ok('picked there all the same: refused', any("can't be picked" in t for t in said_in(got)) and job_in(A.account()) == 0, said_in(got))
cube(A, COLONY['menu']); listed = ask_window(A)[0]; ok('in the Colony: not listed', JOB not in listed); got = pick(A, JOB); ok('and refused', any("can't be picked" in t for t in said_in(got)))

# ---- Clad 6
got = cube(A, 'Clad 6'); cube(C, 'Clad 6'); A.id, C.id = A.lid(), C.lid(); A.drain(.3)
zone = [p for p in A.zone]; at = struct.pack('>3f', *CLERK['pos']); body = struct.pack('>HHfffB', CLERK['model'], CLERK['talk'], CLERK['radius'], 0, 0, 1)[:12]
there = any(at in p for p in zone)
if WAY == 'off':
    listed = ask_window(A)[0]; ok('switched off: no clerk in Clad 6', not there); ok('and not listed', JOB not in listed); pick(A, JOB); ok('nor given', job_in(A.account()) == 0)
    out(A); f = os.path.join(DATA, 'accounts', A.xuid + '.json')      # a character that was one when it was switched off
    time.sleep(3.5); a = json.load(open(f, encoding='utf-8-sig')); b = bytearray(base64.b64decode(a['Characters'][0]['Block'])); b[0x42] = JOB; a['Characters'][0]['Block'] = base64.b64encode(bytes(b)).decode(); a['Characters'][0]['TypeBefore'] = 1
    a['SaveNumber'] = a.get('SaveNumber', 0) + 1000
    open(f, 'w', encoding='utf-8').write(json.dumps(a).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))
    got = back_in(A, True); c = saved_is(A, lambda c: job_in(c) == 1); ok('one from before gets the earlier type back at login', job_in(c) == 1, job_in(c)); ok('and is told', any('not there any more' in t for t in said_in(got)), said_in(got))
    print('PASS' if all(checks) else 'FAIL', sum(checks), 'of', len(checks)); sys.exit(not all(checks))
ok('its clerk stands in Clad 6, model %d, talk %d' % (CLERK['model'], CLERK['talk']), there and any(body in p for p in zone))
ok('her words are in its text file, the last one with keep_outside 0 only', any(CLERK['greeting'].encode('utf-16-le') in p for p in zone) and any(NEW['away_line'].encode('utf-16-le') in p for p in zone) == (WAY == 'on'))
listed, price, no, rows = ask_window(A); lv = LEVELS_[JOB, 1]; bs = BASE[c['Block'] and base64.b64decode(c['Block'])[0x40], base64.b64decode(c['Block'])[0x41]]; rr = lv['race_rates'][bs['race']]
want = (1, bs['hp'] * lv['hp_rate'] * rr // 10000, [v * r * rr // 10000 for v, r in zip(bs['stats'], lv['stat_rates'])], 1)
ok('the window lists %s alone, for %d Meseta' % (NAME, NEW['price']), listed == [JOB] and price == NEW['price'] and no == 0, (listed, price, no))
ok('with its own numbers', rows[JOB] == want, (rows[JOB], want)); ok('and the Hunter to compare', rows[0][0] == 0 and rows[0][1] > 0, rows[0])
got = pick(A, 1); ok('another type there: refused', job_in(A.account()) == 0 and any("can't be picked" in t for t in said_in(got)), said_in(got))
C.drain(.2); money = c['Meseta']; got = pick(A, JOB); c = saved_is(A, lambda c: job_in(c) == JOB)
ok('picked: a Braver', job_in(c) == JOB and c['TypeBefore'] == 0 and c['Meseta'] == money - NEW['price'], (job_in(c), c.get('TypeBefore'), c['Meseta'], money)); print('    ', said_in(got))
offs = [p for p in got if cmd(p) == '0105']; ok('each weapon in hand comes off, one answer each', held_in(c) == [] and len(offs) == len(start), len(offs))
ok('nothing left the bag', [(i['Id'], i['Name'], i['Count']) for i in c['Items']] == bag_was)
ok('the own game gets the sheet with type 15', [sheet_of(p) for p in got if cmd(p) == '010D'] == [JOB]); seen = C.drain(.5)
ok('and the other player too', [sheet_of(p) for p in seen if cmd(p) == '010D'] == [JOB] and len([p for p in seen if cmd(p) == '0105']) == len(start), [cmd(p) for p in seen])
got = pick(A, JOB); ok('again: refused', any("can't be picked" in t or 'already' in t for t in said_in(got)), said_in(got))

# ---- no weapon goes back into the hands
for slot, i in enumerate(c['Items']):
    if i['Type'] != 1: continue
    r = item_act(A, slot, 1, i['Id']); ok('a changed game puts on %s: answered with taking it off' % i['Name'], len(r) == 1 and r[0][0x35] == 2 and not any(x['Equipped'] for x in saved_is(A, lambda c: False, .3)['Items'] if x['Type'] == 1), [p[0x2C:].hex() for p in r])
C.drain(.3); line = next(((s, i) for s, i in enumerate(c['Items']) if i['Type'] == 2), None)
if line: r = item_act(A, line[0], 1, line[1]['Id']); ok('its line shield goes on', len(r) == 1 and any(x['Equipped'] for x in saved_is(A, lambda c: any(x['Equipped'] for x in c['Items'] if x['Type'] == 2))['Items'] if x['Type'] == 2))

# ---- the control room's missions are Clad 6
door = next(d for d in DOORS if d['counter'] == CONTROL)
to_counter(A, CONTROL); w = next((s_, i) for s_, i in enumerate(c['Items']) if i['Type'] == 1); r = item_act(A, w[0], 1, w[1]['Id']); ok('nor at the counter', len(r) == 1 and r[0][0x35] == 2 and held_in(saved_is(A, lambda c: False, 3.5)) == [], [p[0x2C:].hex() for p in r]); A.send(packet(8, 0x12, 44)); A.until('0236'); A.loaded(); A.drain(.4); ok('at the counter and back: still a Braver', job_in(A.account()) == JOB)
to_counter(A, CONTROL); quests = sorted(m['quest'] for m in MISSIONS if m['group'] == GROUP); started = 0
for quest in quests:
    q = packet(0xC, 1, 48); q[0x2C:0x30] = struct.pack('<I', quest); A.send(q)
    if A.until('0C02')[0][0x2C] == 0: started = quest; break
ok('it starts a mission there', started); warp(A, started, 0xFFFF, 0xFFFF, 0xFFFF); A.loaded(mission=True); A.id = A.lid(); A.drain(.5)
ok('in the mission: still a Braver, nothing in hand', job_in(A.account()) == JOB and held_in(A.account()) == [])
hits = [r for r in (blow(A, e) for e in ENEMIES) if r]; ok("creatures' hits are worked out as for anyone", hits, hits[:3]); print('    ', hits[:5])
played = next(q for q in quests if any(z['quest'] == q for z in ZONES)); blocks = [z for z in ZONES if z['quest'] == played]
for z in blocks[1:]: warp(A, started, z['zone'], z['map'], 0); A.loaded(mission=True)
end = next(d for d in BLOCK_DOORS if d['place'] == blocks[-1]['id'] and d['ends'] == 'finish'); home_ = next(z for z in ZONES if z['id'] == end['to'])
A.drain(.3); warp(A, home_['quest'], home_['zone'], home_['map'], end['entry']); A.loaded(); A.drain(.5)
c = saved_is(A, lambda c: len(c['ClassPoints']) > JOB); ok('through its last door: in Clad 6 and still a Braver', job_in(c) == JOB and c['TypeBefore'] == 0, job_in(c)); print('     type points', c['ClassPoints'])

# ---- login
out(A); got = back_in(A, True); c = A.account(); ok('login back into Clad 6: still a Braver, nothing in hand', job_in(c) == JOB and held_in(c) == [] and in_hand(bag(got)) == [], (job_in(c), held_in(c)))
ranks = bag(got)[0x22F8:0x22F8 + 200]; ok('the bag says it can hold no weapon', all(ranks[7 * 25 + f] >> 4 == 0 for f in range(25)) and any(ranks[7 * 25 + f] & 15 for f in range(25)))
KEEP = WAY == 'keep'
out(A); got = back_in(A, False); c = saved_is(A, lambda c: job_in(c) == (JOB if KEEP else 0))
if KEEP:
    ok('keep_outside: login into the room, still a Braver', job_in(c) == JOB and held_in(c) == []); cube(A, COLONY['menu']); listed, price, no, rows = ask_window(A)
    ok('in the Colony too; the clerks there list the 15 others for %d' % PICKS[1]['change_price'], job_in(A.account()) == JOB and listed == sorted(PICKS) and price == PICKS[1]['change_price'], (listed, price))
    got = cube(A, 'Clad 6'); listed, price, no, rows = ask_window(A); ok('back in Clad 6: only the way back, for %d' % NEW['price_back'], listed == [0] and price == NEW['price_back'], (listed, price))
    got = pick(A, 0); c = saved_is(A, lambda c: job_in(c) == 0); ok('a Hunter again', job_in(c) == 0 and c['TypeBefore'] == -1, said_in(got))
    print('PASS' if all(checks) else 'FAIL', sum(checks), 'of', len(checks)); sys.exit(not all(checks))
ok('login into the room: a Hunter again, the weapons back in hand', job_in(c) == 0 and c['TypeBefore'] == -1 and held_in(c) == start and in_hand(bag(got)) == start, (job_in(c), held_in(c), in_hand(bag(got))))
ok('and is told in one line', said_in(got).count('Your type is Hunter again. %s is only for Clad 6.' % NAME) == 1, said_in(got))

# ---- out by the cube
become = lambda: (pick(A, JOB), saved_is(A, lambda c: job_in(c) == JOB))[1]
cube(A, 'Clad 6'); c = become(); ok('a Braver once more', job_in(c) == JOB and held_in(c) == []); got = cube(A, COLONY['menu']); c = saved_is(A, lambda c: job_in(c) == 0)
ok('by the cube to the Colony: a Hunter, the weapons in hand', job_in(c) == 0 and held_in(c) == start == in_hand(bag(got)), (job_in(c), held_in(c), in_hand(bag(got)))); ok('and is told in one line', len([t for t in said_in(got) if 'Your type is Hunter again' in t]) == 1, said_in(got)); print('    ', said_in(got))
# ---- the clerk's way back, and out by the My Room door
cube(A, 'Clad 6'); become(); listed, price, no, rows = ask_window(A); ok('a Braver at the clerk: only the way back to Hunter, for %d' % NEW['price_back'], listed == [0] and price == NEW['price_back'], (listed, price))
had = A.account()['Meseta']; got = pick(A, 1); time.sleep(.6); c = A.account(); ok('a type she does not list is refused (no free way to another type)', job_in(c) == JOB and c['Meseta'] == had, said_in(got))
ask_window(A); got = pick(A, 0); c = saved_is(A, lambda c: job_in(c) == 0); ok('back to Hunter for nothing', job_in(c) == 0 and c['TypeBefore'] == -1 and not c.get('HeldBefore') and c['Meseta'] == had, said_in(got))
cube(A, COLONY['menu']); listed, price, no, rows = ask_window(A); ok('the clerk in the Colony lists the 15 types for %d, those whose needs are not met greyed out' % PICKS[1]['change_price'], listed == sorted(PICKS) and price == PICKS[1]['change_price'] and all(bool(rows[j][0]) == (not PICKS[j]['needs']) for j in PICKS), (listed, price))
got = pick(A, 1); time.sleep(.6); c = A.account(); ok('and without the Meseta there is no Ranger', had < PICKS[1]['change_price'] and job_in(c) == 0 and c['Meseta'] == had, said_in(got)); cube(A, 'Clad 6'); ask_window(A)
c = become(); ok('Braver from a Hunter', job_in(c) == JOB and c['TypeBefore'] == 0); got = door_home(A); c = saved_is(A, lambda c: job_in(c) == 0)
ok('through the My Room door: a Hunter, by the sheet alone (the game keeps its bag)', job_in(c) == 0 and [sheet_of(p) for p in got if cmd(p) == '010D'] == [0] and '0A0A' not in [cmd(p) for p in got], (job_in(c), [cmd(p) for p in got])); ok('and is told, also where the weapons are', said_in(got) == ['Your type is Hunter again. %s is only for Clad 6.' % NAME, 'Your weapons are in your bag.'], said_in(got))

# ---- another party's mission, taken at another counter
cube(A, 'Clad 6'); become(); cube(C, COLONY['menu']); A.drain(.3); C.drain(.3); invite_all(C, [A]); time.sleep(.3)
other = next(m for m in MISSIONS if m['group'] == 'Unsafe Passage'); to_counter(C, other['counter']); q = packet(0xC, 1, 48)
for m in sorted((m for m in MISSIONS if m['group'] == 'Unsafe Passage'), key=lambda m: m['quest']):
    q[0x2C:0x30] = struct.pack('<I', m['quest']); C.send(q)
    if C.until('0C02')[0][0x2C] == 0: break
warp(C, m['quest'], 0xFFFF, 0xFFFF, 0xFFFF); C.loaded(mission=True); to_counter(A, CONTROL)
got = A.until('0236')[1]; A.send(packet(8, 0x14, 44)); got += A.drain(1.5); c = saved_is(A, lambda c: job_in(c) == 0)
ok("taken into a friend's mission from the Colony: the earlier type", job_in(c) == 0 and 0 in [sheet_of(p) for p in got if cmd(p) == '010D'], (job_in(c), [cmd(p) for p in got][-12:])); print('    ', said_in(got))
# ---- a Braver of type level 20: the block has room for the 16th type's level and points
if MONGO: print('     (type level 20 is tested without MongoDB, where the saved file can be changed)')
else:
    out(C); time.sleep(3.5); f = os.path.join(DATA, 'accounts', C.xuid + '.json'); a = json.load(open(f, encoding='utf-8-sig')); c = a['Characters'][0]; b = bytearray(base64.b64decode(c['Block'])); b[0x42] = JOB
    c.update(Block=base64.b64encode(bytes(b)).decode(), TypeBefore=0, ClassPoints=[0] * JOB + [LEVELS_[JOB, 20]['points']], Map='clad-6', LastFieldMap='clad-6'); a['SaveNumber'] = a.get('SaveNumber', 0) + 1000
    for i in c['Items']: i['Equipped'] = 0 if i['Type'] == 1 else i['Equipped']
    open(f, 'w', encoding='utf-8').write(json.dumps(a).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))
    got = back_in(C, True); b = next(p[p.find(name_of(C)):][:0x114] for p in got if cmd(p) == '0201' and name_of(C) in p); lv, pts = struct.unpack_from('<HH', b, 0xD4 + JOB * 4)
    ok('type level 20 in the character block, the last of its 16 places', b[0x42] == JOB and (lv, pts) == (20, LEVELS_[JOB, 20]['points']) and struct.unpack_from('<HH', b, 0xD4) == (1, 0), (b[0x42], lv, pts))
    r = LEVELS_[JOB, 20]; rows = ask_window(C)[3]; ok('and its numbers', rows[JOB][1:] == (bs['hp'] * r['hp_rate'] * r['race_rates'][bs['race']] // 10000, [v * x * r['race_rates'][bs['race']] // 10000 for v, x in zip(bs['stats'], r['stat_rates'])], 20), rows[JOB])
    # the other type clerks keep their own words
    out(C); time.sleep(3.5); a = json.load(open(f, encoding='utf-8-sig')); a['Characters'][0].update(Map='colony-5', LastFieldMap='colony-5'); a['SaveNumber'] += 1000
    open(f, 'w', encoding='utf-8').write(json.dumps(a).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))
    got = back_in(C, True); zone = b''.join(p for p in got if cmd(p) == '020F'); own = lambda n: next(r for r in sheet('talk_npcs') if r['id'] == n)['counter_lines'][0][1][0].encode('utf-16-le')
    ok('the type clerk of Guardians Colony 5 says her own words, not those of Clad 6', own('type-clerk') in zone and own(NEW['npc']) not in zone); ok('and a Braver who logs in there is the earlier type', job_in(saved_is(C, lambda c: job_in(c) == 0)) == 0)
c = A.account(); ok('at the end the bag is what it was', sorted(i['Name'] for i in c['Items'] if i['Type'] == 1) == sorted(n for _, n, _ in bag_was if any(i['Name'] == n and i['Type'] == 1 for i in c['Items'])) and len([i for i in c['Items'] if i['Type'] == 1]) == len([1 for i in saved_is(C, lambda c: True)['Items'] if i['Type'] == 1]))
wrong = [l for l in log_since(0).splitlines() if 'xception' in l or 'ERROR' in l]; ok('no error in the server log', not wrong, wrong[:3])
for P in (A, C): P.g.close()
print('PASS' if all(checks) else 'FAIL', sum(checks), 'of', len(checks)); sys.exit(not all(checks))
