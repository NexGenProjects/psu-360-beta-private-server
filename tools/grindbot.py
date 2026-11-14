"""A fake player for weapon grinding (creator 2026-11-14: the grinder counters must see a weapon as grindable, up to 10 grinds).
A new character takes off its Saber and Handgun, walks from 2F into the Colony Grinder Room, talks to a grind counter, asks the chance
(0A09 kind 1: a bad pair gets 0xFFFF, the Saber with the Handgun as material 10000 at +0) and grinds (0105 action 8). The answer
(0105 action 0xD) must carry the Saber's own bytes, big-endian, at +1; the Handgun is used up and the Saber's +1 is saved, and after a
new login the bag shows it (tail +6 high half) and the Saber's limit (detail +0x15) is 10.
usage: python -I tools/grindbot.py <account json holding a character> [host]"""
import json, os, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'shopbot.py'), encoding='utf-8').read()
exec(src[:src.index('g = login()')])            # shopbot's helpers: login, enter, trip, where, until, packet
SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
sheet = lambda n: json.load(open(os.path.join(SHEETS, n + '.json'), encoding='utf-8'))['rows']
ZONE = next(z for z in sheet('zones') if z['id'] == 'colony-grinder')
COUNTER = next(s for s in sheet('shops') if s['place'] == 'colony-grinder')
DOOR = next(e for e in sheet('exits') if e['id'] == 'colony-grinder-door')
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


def ask(material, target):
    q = packet(0x0A, 9, 0x30)
    q[0x2C], q[0x2D] = 1, material
    q[0x2E:0x30] = struct.pack('<H', target)
    g.sendall(q)
    p, _ = until(g, '0A09')
    return p[0x2C], struct.unpack('<H', p[0x2E:0x30])[0]


g = login()
items = bag()
saber = next(i for i in items if i['Code'] == 0x01090000)
handgun = next(i for i in items if i['Code'] == 0x01140000)
for it in (saber, handgun):
    if it['Equipped']:
        g.sendall(item_packet(0xFF, 2, it['Id']))
        until(g, '0105')
items = bag()
if any(i['Equipped'] for i in items if i['Id'] in (saber['Id'], handgun['Id'])):
    raise SystemExit('Saber or Handgun still equipped')
q = packet(3, 4, 0x60)
q[0x3F] = len('/colony')
q[0x44:0x44 + 14] = '/colony'.encode('utf-16-le')
g.sendall(q)
until(g, '021B')
print('start   ', where(enter(g)))
print('to 2F   ', trip(g, 192, 34.7, -520))
print('doorway ', trip(g, *DOOR['at']))
t = packet(0x1A, 1, 0x40)
t[0x30:0x34] = struct.pack('<I', COUNTER['shop'])
g.sendall(t)
until(g, '1A02')

ids = [i['Id'] for i in bag()]
s_slot, h_slot = ids.index(saber['Id']), ids.index(handgun['Id'])
kind, chance = ask(s_slot, s_slot)
if (kind, chance) != (1, 0xFFFF):
    raise SystemExit('the Saber as its own material should get 0xFFFF, got kind %d chance %d' % (kind, chance))
print('Saber with itself: no chance (0xFFFF): ok')
kind, chance = ask(h_slot, s_slot)
if (kind, chance) != (1, 10000):
    raise SystemExit('Saber +0 with a Handgun should be 10000, got kind %d chance %d' % (kind, chance))
print('Saber +0 with the Handgun: chance %d of 10000: ok' % chance)

g.sendall(item_packet(h_slot, 8, handgun['Id'], s_slot))
p, _ = until(g, '0105')
if p[0x35] != 0xD or len(p) < 0x5C:
    raise SystemExit('grind answer is action %d, %d bytes' % (p[0x35], len(p)))
block = p[0x3C:0x5C]
got_id, got_code = struct.unpack('>II', block[:8])
if p[0x36] != 1 or struct.unpack('<I', p[0x38:0x3C])[0] != handgun['Id'] or got_id != saber['Id'] or got_code != 0x01090000 or block[0x12] >> 4 != 1:
    raise SystemExit('grind answer: success %d, material %x, weapon %x code %08x grind %d' % (p[0x36], struct.unpack('<I', p[0x38:0x3C])[0], got_id, got_code, block[0x12] >> 4))
pp_now, pp_full = struct.unpack('>HH', block[0xC:0x10])
print('ground: success, the answer carries Saber %x +%d (rank %d, PP %d/%d, big-endian): ok' % (got_id, block[0x12] >> 4, block[0x12] & 0xF, pp_now, pp_full))
items = bag()
s = next((i for i in items if i['Id'] == saber['Id']), None)
if any(i['Id'] == handgun['Id'] for i in items) or s is None or s.get('Grind') != 1:
    raise SystemExit('saved bag: Handgun %s, Saber %s' % ('still there' if any(i['Id'] == handgun['Id'] for i in items) else 'gone', s))
print('saved: Handgun used up, Saber +1: ok')
g.close()

g = login(create=False)
p = zones[-1].get('0A0A')
if p is None:
    raise SystemExit('no bag at the new login')
n = p[0x2C]
for k in range(n):
    at = ITEMS_AT + k * ITEM_SIZE
    if struct.unpack('<I', p[at + 4:at + 8])[0] == saber['Id']:
        tail6, limit = p[at + 4 + 0xC + 6], p[DETAILS_AT + k * DETAIL_SIZE + 0x30 + 0x15]
        if tail6 >> 4 != 1 or limit != 10:
            raise SystemExit('after a new login the Saber shows +%d, limit %d' % (tail6 >> 4, limit))
        print('new login: the bag shows the Saber +%d, limit %d: ok' % (tail6 >> 4, limit))
        break
else:
    raise SystemExit('no Saber in the bag after a new login')
g.close()
print('grinding ok')
