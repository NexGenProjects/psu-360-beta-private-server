"""A fake player for weapon grinding (creator 2026-11-14: grinder counters see a weapon as grindable, up to 10 grinds; a grind takes a grinder
of the weapon's class, e.g. Grinder C +3 for C weapons; each grind adds attack).
A new character takes off its gear, sells the Handgun, Line Shield and Monomates at Parum's GRM Items and buys a Grinder C +1, walks from
2F into the Colony Grinder Room, talks to a grind counter, asks the chance (0A09 kind 1: the Handgun's slot as the grinder gets 0xFFFF,
the Grinder C +1 on the Saber 10000 at +0) and grinds (0105 action 8, the grinder used on the Saber). The answer (0105 action 0xD) must
carry the Saber's own bytes, big-endian, at +1 with its first grind step added to its full PP and attack; the grinder is used up and the
Saber's +1 is saved, and after a new login the bag shows it, the attack, and the Saber's limit (detail +0x15) of 10.
usage: python -I tools/grindbot.py <account json holding a character> [host]"""
import json, os, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'shopbot.py'), encoding='utf-8').read()
exec(src[:src.index('g = login()')])            # shopbot's helpers: login, enter, trip, where, until, packet, to_grm
SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
sheet = lambda n: json.load(open(os.path.join(SHEETS, n + '.json'), encoding='utf-8'))['rows']
COUNTER = next(s for s in sheet('shops') if s['place'] == 'colony-grinder')
GRM_ITEMS = next(s for s in sheet('shops') if s['id'] == 'grm-items')
DOOR = next(e for e in sheet('exits') if e['id'] == 'colony-grinder-door')
DETAIL = {r['item']: r for r in sheet('item_details')}
SABER, HANDGUN, SHIELD, MONOMATE, GRINDER = 0x01090000, 0x01140000, 0x02010000, 0x03010000, 0x0F010000
ITEMS_AT, ITEM_SIZE, DETAILS_AT, DETAIL_SIZE = 0x2C + 0x144, 0x24, 0x2C + 0x9B4, 0x48
_enter = enter
zones = []


def enter(s):           # keeps what each load brought, the bag (0A0A) with it
    zones.append(_enter(s))
    return zones[-1]


def bag():
    time.sleep(0.3)
    acct = json.load(open(os.path.join(ACCOUNTS, XUID + '.json'), encoding='utf-8'))
    return next(c for c in acct['Characters'] if c['Name'] == 'SHOPBOT')['Items']


def item_packet(slot, action, item_id, arg2=0):
    q = packet(1, 5, 60)
    q[0x34], q[0x35], q[0x37] = slot, action, arg2
    q[0x38:0x3C] = struct.pack('<I', item_id)
    return q


def shop(kind, param, count=0):
    q = packet(1, 0x0A, 0x3C)
    q[0x34], q[0x36], q[0x37] = kind, count, count if kind != 4 else 0
    q[0x38:0x3C] = struct.pack('<I', param)
    g.sendall(q)
    return until(g, '010A')[0]


def talk(counter):
    t = packet(0x1A, 1, 0x40)
    t[0x30:0x34] = struct.pack('<I', counter['shop'])
    g.sendall(t)
    until(g, '1A02')


def ask(material, target):
    q = packet(0x0A, 9, 0x30)
    q[0x2C], q[0x2D] = 1, material
    q[0x2E:0x30] = struct.pack('<H', target)
    g.sendall(q)
    p, _ = until(g, '0A09')
    return p[0x2C], struct.unpack('<H', p[0x2E:0x30])[0]


def steps(code, column):
    return list(bytes.fromhex(DETAIL['%08x' % code][column]))


g = login()
items = bag()
saber = next(i for i in items if i['Code'] == SABER)
for it in items:
    if it['Equipped']:
        g.sendall(item_packet(0xFF, 2, it['Id']))
        until(g, '0105')
to_grm(g)
talk(GRM_ITEMS)
rows = [r for r in sheet('shop_items') if r['counter'] == 'grm-items']
shop(1, GRM_ITEMS['shop'])
for it in bag():
    if it['Code'] in (HANDGUN, SHIELD, MONOMATE):
        p = shop(4, it['Id'], it['Count'])
        if p[0x35] & 1:
            raise SystemExit('selling %s refused' % it['Name'])
        until(g, '0115')
k = next(k for k, r in enumerate(sorted(rows, key=lambda r: r['order'])) if r['item'] == '%08x' % GRINDER)
p = shop(2, k, 1)
if p[0x35] & 1:
    raise SystemExit('buying a Grinder C +1 refused')
until(g, '0115')
grinder = next((i for i in bag() if i['Code'] == GRINDER), None)
print('sold the Handgun, Line Shield and Monomates, bought', grinder['Name'] if grinder else None)
if grinder is None:
    raise SystemExit('no grinder in the bag')
q = packet(1, 0x0A, 0x3C)                 # leave the counter (kind 5, no answer)
q[0x34] = 5
q[0x38:0x3C] = struct.pack('<I', GRM_ITEMS['shop'])
g.sendall(q)
q = packet(3, 4, 0x60)
q[0x3F] = len('/colony')
q[0x44:0x44 + 14] = '/colony'.encode('utf-16-le')
g.sendall(q)
until(g, '021B')
print('start   ', where(enter(g)))
print('to 2F   ', trip(g, 192, 34.7, -520))
print('doorway ', trip(g, *DOOR['at']))
talk(COUNTER)

items = bag()
ids = [i['Id'] for i in items]
s_slot, g_slot = ids.index(saber['Id']), ids.index(grinder['Id'])
kind, chance = ask(s_slot, s_slot)
if (kind, chance) != (1, 0xFFFF):
    raise SystemExit('the Saber as its own grinder should get 0xFFFF, got kind %d chance %d' % (kind, chance))
print('the Saber as a grinder: no chance (0xFFFF): ok')
kind, chance = ask(g_slot, s_slot)
if (kind, chance) != (1, 10000):
    raise SystemExit('Saber +0 with a Grinder C +1 should be 10000, got kind %d chance %d' % (kind, chance))
print('Saber +0 with the Grinder C +1: chance %d of 10000: ok' % chance)

g.sendall(item_packet(g_slot, 8, grinder['Id'], s_slot))
p, _ = until(g, '0105')
if p[0x35] != 0xD or len(p) < 0x5C:
    raise SystemExit('grind answer is action %d, %d bytes' % (p[0x35], len(p)))
block = p[0x3C:0x5C]
got_id, got_code = struct.unpack('>II', block[:8])
pp_now, pp_full, atp = struct.unpack('>HHH', block[0xC:0x12])
base_pp = struct.unpack('<H', bytes.fromhex(DETAIL['%08x' % SABER]['tail'])[2:4])[0]
want_pp, want_atp = base_pp + steps(SABER, 'grind_pp')[0], steps(SABER, 'grind_atp')[0]
if p[0x36] != 1 or struct.unpack('<I', p[0x38:0x3C])[0] != grinder['Id'] or got_id != saber['Id'] or got_code != SABER or block[0x12] >> 4 != 1 \
        or pp_full != want_pp or pp_now != want_pp or atp != want_atp:
    raise SystemExit('grind answer: success %d, grinder %x, weapon %x code %08x grind %d, PP %d/%d (want %d), attack +%d (want %d)' % (
        p[0x36], struct.unpack('<I', p[0x38:0x3C])[0], got_id, got_code, block[0x12] >> 4, pp_now, pp_full, want_pp, atp, want_atp))
print('ground: success, the answer carries Saber %x +%d (rank %d, PP %d/%d, attack +%d, big-endian): ok' % (got_id, block[0x12] >> 4, block[0x12] & 0xF, pp_now, pp_full, atp))
items = bag()
s = next((i for i in items if i['Id'] == saber['Id']), None)
if any(i['Id'] == grinder['Id'] for i in items) or s is None or s.get('Grind') != 1:
    raise SystemExit('saved bag: grinder %s, Saber %s' % ('still there' if any(i['Id'] == grinder['Id'] for i in items) else 'gone', s))
print('saved: the grinder used up, Saber +1: ok')
g.close()

g = login(create=False)
p = zones[-1].get('0A0A')
if p is None:
    raise SystemExit('no bag at the new login')
for k in range(p[0x2C]):
    at = ITEMS_AT + k * ITEM_SIZE
    if struct.unpack('<I', p[at + 4:at + 8])[0] == saber['Id']:
        tail = p[at + 4 + 0xC:at + 4 + 0x20]
        limit = p[DETAILS_AT + k * DETAIL_SIZE + 0x30 + 0x15]
        full, bonus = struct.unpack('<HH', tail[2:6])
        if tail[6] >> 4 != 1 or limit != 10 or full != want_pp or bonus != want_atp:
            raise SystemExit('after a new login the Saber shows +%d, limit %d, full PP %d, attack +%d' % (tail[6] >> 4, limit, full, bonus))
        print('new login: the bag shows the Saber +%d, full PP %d, attack +%d, limit %d: ok' % (tail[6] >> 4, full, bonus, limit))
        break
else:
    raise SystemExit('no Saber in the bag after a new login')
g.close()
print('grinding ok')
