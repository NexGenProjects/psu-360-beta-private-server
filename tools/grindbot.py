"""A fake player for weapon grinding (creator 2026-11-14: grinder counters see a weapon as grindable, up to 10 grinds; a grind takes a grinder
of the weapon's class, e.g. Grinder C +3 for C weapons; each grind adds attack).
A new character takes off its gear, sells the Saber and Line Shield at Parum's GRM Items and buys a Grinder C +1, walks from 2F into the
Colony Grinder Room, talks to a grind counter, asks the chance (0A09 kind 1, after about 3 s for the menu's progress bar: the Handgun as
its own grinder gets 0xFFFF, the Grinder C +1 on the Handgun 10000 at +0) and grinds (0105 action 8, the grinder used on the Handgun).
Slots are the game's numbers (the creator's 2026-11-14 run): a trip sends a fresh bag, numbered in order; an item that goes keeps the
others' numbers, so after dropping the Monomates in the room the grinder is the game's 2 but the server's second item.
The answer (0106 action 0xD) must carry the Handgun's own bytes as a bag entry does (id, count, PP little-endian), at +1 with its first grind step added to its full PP and
attack; the grinder is used up and the Handgun's +1 is saved, and after a new login the bag shows it, the attack, and its limit of 10.
PSU_TEST_GRIND_FAIL=1 on the server: the Handgun breaks and is gone. PSU_TEST_GRIND_CRITICAL=1: a critical success, on a Dagger (melee, element
20%) bought at GRM Weapons with the Handgun and four Monomates sold: double the attack step, limit 15, element 22%, still so at a new login.
usage: python -I tools/grindbot.py <account json holding a character> [host]"""
import json, os, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, 'shopbot.py'), encoding='utf-8').read()
exec(src[:src.index('g = login()')])            # shopbot's helpers: login, enter, trip, where, until, packet, to_grm
SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
sheet = lambda n: json.load(open(os.path.join(SHEETS, n + '.json'), encoding='utf-8'))['rows']
COUNTER = next(s for s in sheet('shops') if s['place'] == 'colony-grinder')
GRM_ITEMS = next(s for s in sheet('shops') if s['place'] == 'parum-grm' and s['shop'] == 3)     # by shop number: the rows are extra-parum-grm-<number> since 0.6.3xx, added 2026-12-22
DOOR = next(e for e in sheet('exits') if e['id'] == 'colony-grinder-door')
DETAIL = {r['item']: r for r in sheet('item_details')}
SABER, HANDGUN, SHIELD, MONOMATE, GRINDER, DAGGER = 0x01090000, 0x01140000, 0x02010000, 0x03010000, 0x0F010000, 0x010A0000
GRM_WEAPONS = next(s for s in sheet('shops') if s['place'] == 'parum-grm' and s['shop'] == 500)     # added 2026-12-22 (500 since 2026-12-23)
CRITICAL = os.environ.get('PSU_TEST_GRIND_CRITICAL') == '1'       # the server set to make every grind a critical success
RATES = json.load(open(os.path.join(SHEETS, 'grind_rates.json'), encoding='utf-8'))
WEAPON = DAGGER if CRITICAL else HANDGUN
WNAME = 'Dagger' if CRITICAL else 'Handgun'
ITEMS_AT, ITEM_SIZE, DETAILS_AT, DETAIL_SIZE = 0x2C + 0x144, 0x24, 0x2C + 0x9B4, 0x48
_enter = enter
zones = []


def enter(s):           # keeps what each load brought, the bag (0A0A) with it
    zones.append(_enter(s))
    return zones[-1]


def bag():
    time.sleep(0.3)
    path = os.path.join(ACCOUNTS, XUID + '.json')
    # saves are written in the background every SaveWriteSeconds (3): 0.3 s read the bag before the change (or before a new character's
    # file was there), so wait for the file's next write, up to 3.5 s (10 s for a first file), as shopbot's bag_ids does. Added 2026-12-22.
    was = os.path.getmtime(path) if os.path.exists(path) else 0
    end = time.time() + (3.5 if was else 10)
    while time.time() < end and (not os.path.exists(path) or os.path.getmtime(path) == was):
        time.sleep(0.1)
    time.sleep(0.2)
    for _ in range(20):
        try:
            acct = json.load(open(path, encoding='utf-8'))
            break
        except (ValueError, OSError):       # caught mid-write, or while the server swaps the file in
            time.sleep(0.1)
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
for it in items:
    if it['Equipped']:
        g.sendall(item_packet(0xFF, 2, it['Id']))
        until(g, '0105')
to_grm(g)
talk(GRM_ITEMS)
rows = [r for r in sheet('shop_items') if r['counter'] == GRM_ITEMS['id']]
shop(1, GRM_ITEMS['shop'])
for it in bag():
    if it['Code'] in (SABER, SHIELD) or CRITICAL and it['Code'] in (HANDGUN, MONOMATE):
        p = shop(4, it['Id'], it['Count'] - 1 if it['Code'] == MONOMATE else it['Count'])
        if p[0x35] & 1:
            raise SystemExit('selling %s refused' % it['Name'])
        until(g, '0115')
k = next(k for k, r in enumerate(sorted(rows, key=lambda r: r['order'])) if r['item'] == '%08x' % GRINDER)
p = shop(2, k, 1)
if p[0x35] & 1:
    raise SystemExit('buying a Grinder C +1 refused')
until(g, '0115')
grinder = next((i for i in bag() if i['Code'] == GRINDER), None)
print('sold the Saber and Line Shield, bought', grinder['Name'] if grinder else None)
if grinder is None:
    raise SystemExit('no grinder in the bag')
q = packet(1, 0x0A, 0x3C)                 # leave the counter (kind 5, no answer)
q[0x34] = 5
q[0x38:0x3C] = struct.pack('<I', GRM_ITEMS['shop'])
g.sendall(q)
if CRITICAL:
    talk(GRM_WEAPONS)
    wrows = sorted([r for r in sheet('shop_items') if r['counter'] == GRM_WEAPONS['id']], key=lambda r: r['order'])
    shop(1, GRM_WEAPONS['shop'])
    p = shop(2, next(k for k, r in enumerate(wrows) if r['item'] == '%08x' % DAGGER), 1)
    if p[0x35] & 1:
        raise SystemExit('buying a Dagger refused')
    until(g, '0115')
    q = packet(1, 0x0A, 0x3C)
    q[0x34] = 5
    q[0x38:0x3C] = struct.pack('<I', GRM_WEAPONS['shop'])
    g.sendall(q)
    print('sold the Handgun and four Monomates, bought a Dagger')
handgun = next(i for i in bag() if i['Code'] == WEAPON)     # the weapon ground (the Dagger in a critical run)
q = packet(3, 4, 0x60)
q[0x3F] = len('/colony')
q[0x44:0x44 + 14] = '/colony'.encode('utf-16-le')
g.sendall(q)
until(g, '021B')
print('start   ', where(enter(g)))
print('to 2F   ', trip(g, 192, 34.7, -520))
print('doorway ', trip(g, *DOOR['at']))
talk(COUNTER)

# the trip here sent a fresh bag, so the game numbers it in order: Handgun 0, Monomates 1, the grinder 2. Dropping the Monomates
# closes the gap in the game as in the server's list (creator's 2026-11-14 17:53 grinds: each item used moved the ones after it down one)
ids = [i['Id'] for i in bag()]
mono = next(i for i in bag() if i['Code'] == MONOMATE)
before = ids.index(grinder['Id'])
q = packet(1, 5, 76)
q[0x34], q[0x35], q[0x37] = ids.index(mono['Id']), 5, 3
q[0x38:0x3C] = struct.pack('<I', mono['Id'])
q[0x3C:0x4C] = struct.pack('<Ifff', mono['Count'], -2000.0, 0.0, 0.0)
g.sendall(q)
until(g, '0105')
ids = [i['Id'] for i in bag()]
s_slot, g_slot = ids.index(handgun['Id']), ids.index(grinder['Id'])
if g_slot != before - 1:
    raise SystemExit('after dropping the Monomates the grinder should move from %d to %d, it is %d' % (before, before - 1, g_slot))
print('dropped the Monomates: the grinder moved from %d to %d, as in the game' % (before, g_slot))
kind, chance = ask(s_slot, s_slot)
if (kind, chance) != (1, 0xFFFF):
    raise SystemExit('the Handgun as its own grinder should get 0xFFFF, got kind %d chance %d' % (kind, chance))
print('the Handgun as a grinder: no chance (0xFFFF): ok')
t0 = time.time()
kind, chance = ask(g_slot, s_slot)
waited = time.time() - t0
if (kind, chance) != (1, 10000) or waited > 1.0:
    raise SystemExit('Handgun +0 with a Grinder C +1 should be 10000 at once, got kind %d chance %d after %.1f s' % (kind, chance, waited))
print('Handgun +0 with the Grinder C +1: chance %d of 10000, after %.1f s: ok' % (chance, waited))

g.sendall(item_packet(g_slot, 8, grinder['Id'], s_slot))
p, _ = until(g, '0106')         # 0106, not 0105: the game's 0105 handler has no grind case and dropped it (the menu hung, no bar)
if p[0x35] != 0xD or len(p) < 0x5C:
    raise SystemExit('grind answer is action %d, %d bytes' % (p[0x35], len(p)))
block = p[0x3C:0x5C]
if os.environ.get('PSU_TEST_GRIND_FAIL') == '1':
    # the server set to fail every grind: the beta's rule, the weapon breaks and is deleted (the game deletes it too, 82359978)
    if p[0x36] != 0 or struct.unpack('<I', p[0x38:0x3C])[0] != grinder['Id']:
        raise SystemExit('a failed grind answered success %d, grinder %x' % (p[0x36], struct.unpack('<I', p[0x38:0x3C])[0]))
    items = bag()
    if any(i['Id'] in (handgun['Id'], grinder['Id']) for i in items):
        raise SystemExit('after a failed grind the bag still has the %s' % ' and '.join(n for n, x in (('Handgun', handgun), ('grinder', grinder)) if any(i['Id'] == x['Id'] for i in items)))
    print('failed: the Handgun broke and is gone, the grinder used up: ok')
    g.close()
    g = login(create=False)
    p = zones[-1].get('0A0A')
    if any(struct.unpack('<I', p[ITEMS_AT + k * ITEM_SIZE + 4:ITEMS_AT + k * ITEM_SIZE + 8])[0] == handgun['Id'] for k in range(p[0x2C])):
        raise SystemExit('the broken Handgun came back at a new login')
    print('new login: no Handgun: ok')
    g.close()
    print('grinding ok')
    sys.exit(0)
# the game unpacks 0106 with 82217EA8: 822057E0 on +0x3C swaps the id, the count and the tail's first three u16s, as for a bag entry
got_id, = struct.unpack('<I', block[:4])
got_code, = struct.unpack('>I', block[4:8])
pp_now, pp_full, atp = struct.unpack('<HHH', block[0xC:0x12])
own = bytes.fromhex(DETAIL['%08x' % WEAPON]['tail'])
base_pp = struct.unpack('<H', own[2:4])[0]
want_pp, want_atp = base_pp + steps(WEAPON, 'grind_pp')[0], steps(WEAPON, 'grind_atp')[0] * (RATES['critical_atp_times'] if CRITICAL else 1)
want_limit = RATES['critical_limit'] if CRITICAL else 10
want_element = (own[9] + (RATES['critical_element_percent'] if CRITICAL and own[0xA] == 0 else 0)) if own[8] else 0
if p[0x36] != 1 or struct.unpack('<I', p[0x38:0x3C])[0] != grinder['Id'] or got_id != handgun['Id'] or got_code != WEAPON or block[0x12] >> 4 != 1 \
        or pp_full != want_pp or pp_now != want_pp or atp != want_atp or (own[8] and block[0xC + 9] != want_element):
    raise SystemExit('grind answer: success %d, grinder %x, weapon %x code %08x grind %d, PP %d/%d (want %d), attack +%d (want %d), element %d%% (want %d)' % (
        p[0x36], struct.unpack('<I', p[0x38:0x3C])[0], got_id, got_code, block[0x12] >> 4, pp_now, pp_full, want_pp, atp, want_atp, block[0xC + 9], want_element))
print('ground: success, the answer carries %s %x +%d (rank %d, PP %d/%d, attack +%d, element %d%%, as a bag entry): ok' % (
    WNAME, got_id, block[0x12] >> 4, block[0x12] & 0xF, pp_now, pp_full, atp, block[0xC + 9] if own[8] else 0))
items = bag()
s = next((i for i in items if i['Id'] == handgun['Id']), None)
if any(i['Id'] == grinder['Id'] for i in items) or s is None or s.get('Grind') != 1:
    raise SystemExit('saved bag: grinder %s, Handgun %s' % ('still there' if any(i['Id'] == grinder['Id'] for i in items) else 'gone', s))
print('saved: the grinder used up, Handgun +1: ok')
if CRITICAL:
    if s.get('GrindLimit') != want_limit and s.get('grindLimit') != want_limit:
        raise SystemExit('a critical success should lift the saved limit to %d: %s' % (want_limit, s))
    if s.get('CritElement') != want_element - own[9]:
        raise SystemExit('a critical success on a melee weapon should save +%d element: %s' % (want_element - own[9], s))
    print('critical success: attack +%d (twice the step), limit %d, element %d%% saved: ok' % (want_atp, want_limit, want_element))
g.close()

g = login(create=False)
p = zones[-1].get('0A0A')
if p is None:
    raise SystemExit('no bag at the new login')
for k in range(p[0x2C]):
    at = ITEMS_AT + k * ITEM_SIZE
    if struct.unpack('<I', p[at + 4:at + 8])[0] == handgun['Id']:
        tail = p[at + 4 + 0xC:at + 4 + 0x20]
        limit = p[DETAILS_AT + k * DETAIL_SIZE + 0x30 + 0x15]
        full, bonus = struct.unpack('<HH', tail[2:6])
        shown = p[DETAILS_AT + k * DETAIL_SIZE + 0x30 + 0x10]
        if tail[6] >> 4 != 1 or limit != want_limit or full != want_pp or bonus != want_atp or own[8] and (tail[9] != want_element or shown != want_element):
            raise SystemExit('after a new login the %s shows +%d, limit %d, full PP %d, attack +%d, element %d%% (menu %d%%)' % (WNAME, tail[6] >> 4, limit, full, bonus, tail[9], shown))
        print('new login: the bag shows the %s +%d, full PP %d, attack +%d, limit %d, element %d%%: ok' % (WNAME, tail[6] >> 4, full, bonus, limit, tail[9] if own[8] else 0))
        break
else:
    raise SystemExit('no Handgun in the bag after a new login')
g.close()
print('grinding ok')
