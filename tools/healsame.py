"""what healing items and Resta give, on a server without a database: prints only numbers that don't depend on dice, so two servers' prints can be compared"""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__)).replace(os.sep, '/'); sys.path.insert(0, HERE)
def part(a, b): t = open(HERE + '/sixbot.py', encoding='utf-8').read(); return t[t.index(a) if a else 0:t.index(b)]
exec(compile(part('', '# ---------- login: six').replace('os.path.abspath(__file__)', "'%s/x'" % HERE), 'sixbot', 'exec')); exec(compile(part('def place_of(', 'def heal_round'), 'sixbot', 'exec')); exec(compile(part('def item_action(', 'def maybe_reload'), 'sixbot', 'exec'))
t = open(HERE + '/padbot.py', encoding='utf-8').read(); EVERY = 3; exec(compile(t[t.index('def blow('):t.index('def pad(')], 'padbot', 'exec')); exec(compile(t[t.index('def heard('):t.index('def beat(')], 'padbot', 'exec'))
def walk(P, x, y, z):
    q = packet(5, 3, 0x70); q[0x2C:0x30] = struct.pack('<I', P.gid); q[0x44:0x50] = struct.pack('<fff', x, y, z); P.send(q); P.at = (x, y, z)
ART = {r['name']: int(r['code'], 16) for r in sheet('photon_arts')}; STAFF = 0x7201
def make(n):
    P = Player(n); login(P, True); P.g.close(); time.sleep(4); path = os.path.join(DATA, 'accounts', P.xuid + '.json'); s = open(path, encoding='utf-8-sig').read()
    s = re.sub(r'"Level":\d+,"Exp":\d+,"NextItem"', '"Level":70,"Exp":%d,"NextItem"' % LEVEL70_EXP, s)
    extra = ['{"Id":%d,"Code":%d,"Count":9,"Type":3,"Equipped":0,"PpUsed":0,"Name":"%s"}' % (0x7100 + k, int(h['item'], 16), h['name']) for k, h in enumerate(HEALS)] + ['{"Id":%d,"Code":%d,"Count":1,"Type":1,"Equipped":0,"PpUsed":0,"Name":"Staff","Technics":[]}' % (STAFF, 0x01190100)]
    s = s.replace('"Items":[', '"Items":[' + ','.join(extra) + ',', 1); s = re.sub(r'"Arts":\[(\]?)', lambda m: '"Arts":[{"Code":%d,"Name":"Resta","Level":11,"Exp":0}' % ART['Resta'] + (']' if m[1] else ','), s, count=1); open(path, 'w', encoding='utf-8').write(s)
    login(P, False); P.say('/colony'); P.until('021B'); P.arrive(); P.full = P.hp = None; return P
A, C = make(1), make(2); invite_all(A, [C])
m = next(r for r in MISSIONS if r['counter'] == 0 and r['rank'] == 'S2')
for P in (A, C): to_counter(P, 0)
q = packet(0xC, 1, 48); q[0x2C:0x30] = struct.pack('<I', m['quest']); A.send(q); assert A.until('0C02')[0][0x2C] == 0; C.until('1015')
warp(A, m['quest'], 0xFFFF, 0xFFFF, 0xFFFF); A.loaded(mission=True); C.until('0236'); C.loaded(mission=True, member=True); time.sleep(.5); both = (A, C)
for P in both: P.id = P.lid(); P.drain(.3)
for P in both: walk(P, 100, 0, 100)
its = A.account()['Items']; at = lambda i: next(k for k, x in enumerate(its) if x['Id'] == i)
def land(P, on, weapon):
    q = packet(0xE, 0, 136); q[0x2C:0x30] = struct.pack('<I', 1); q[0x44:0x50] = struct.pack('<III', P.id, on.id, weapon); q[0x64:0x70] = struct.pack('<fff', *P.at); P.send(q); return [x for x in heard(P, .5) if x[0] == 'hp']
def tell(what, r, P):
    given, left, st, fl = r[0][2:6]; missing = P.full - P.hp; assert left == P.hp + given; P.hp = left; print(what, 'gives', 'all that is missing' if given == missing else given, 'status %x flags %x' % (st, fl), len(r), 'hit answer(s)')
print('full', end=' '); hurt(A, .9, 0); print(A.full)
for k, h in enumerate(HEALS):
    if h['revive']: continue
    A.drain(.1)
    while not hurt(A, .35, 0): fail('down')
    item_action(A, at(0x7100 + k), 8, 0x7100 + k, 0x3C); A.drain(.3); tell(h['name'], land(A, A, 0xFFFFFFFF), A); time.sleep(3.2)
item_action(A, at(STAFF), 1, STAFF); A.drain(.3); item_action(A, at(STAFF), 3, STAFF, 0, 0); A.drain(.3)
for on in both:
    C.drain(.1); A.drain(.1); hurt(on, .35, 0); [o.drain(.2) for o in both]
    q = packet(1, 2, 92); q[0x2C:0x30] = struct.pack('<I', A.gid); q[0x34] = 2; q[0x38:0x3C] = struct.pack('<I', 0x11); A.send(q); A.drain(.2); tell('Resta on ' + ('themselves' if on is A else 'another'), land(A, on, STAFF), on)
print('end', A.hp and 1)
