"""sheets/player_reactions.json: what a player's shot, technic or trap does to the creature it hurts (added 2026-12-26: "Yes, like Sega").
usage: python -X utf8 tools/player_reactions.py <DATA folder of the game> <folder with AOTI 360's ga_ItemParam.nbl>
The number of the row, read by the game's own code 823ABAC8 (the PC game's 006FF240 reads it the same way): 1 a twitch, 2 nothing more than a flinch, 3 falls, 4 launched up, 5 thrown back. It stands in
a bullet's row at +9 (823A83A8), a technic's at +0x1A (823E1340), a trap's at +0xC (823A8BF8; AOTI's +0x10). Blows and skill arts have none in their rows: the player's own game knows it from the move's
timing (82230FA8) and sends it with the hit (0E00 +0x3C), and Sega's server takes it from there (823D5034)."""
import collections, json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
src = open(os.path.join(HERE, 'player_ailments.py'), encoding='utf-8').read().split('BETA, AOTI =')[0]; exec(compile(src[src.index('import collections'):], 'player_ailments.py', 'exec'))
BETA, AOTI = files(sys.argv[1]), files(sys.argv[2]); names = {r['item']: r['name'] for r in load('item_catalog')}; rows = []


def bullets(F, family, kind):
    d = one(F, 'itemBulletParam_%02d' % family)
    if d is None: return None
    r = u(d, 8); tiers, t = u(d, r), u(d, r + 0xC)
    if kind == 0: return [d[t + 9]] * 3      # the plain shot
    return None if kind >= struct.unpack_from('>h', d, r + 4)[0] else [d[t + ((kind - 1) * tiers + j + 1) * 0x24 + 9] for j in range(3)]


def technics(F, family, kind, aoti):
    d = one(F, 'itemTechParam_%02d' % family); r = u(d, 8); tiers, t = u(d, r), u(d, r + (0x10 if aoti else 0xC)); b = one(BETA, 'itemTechParam_%02d' % family)
    empty = next((k for k in range(u(b, u(b, 8) + 4)) if beta_empty(family, k)), 99); k = kind - (1 if aoti and kind > empty else 0)
    return [d[t + (k * tiers + j) * 0x20 + 0x1A] for j in range(3)]


def traps(F, code, aoti):
    d = F['itemTrapParam.ynr']
    return [d[0x1C + (0x14 * 11 if code[1] == 2 else 0) + code[2] * 0x14 + 0x10] if aoti else d[u(d, u(d, 8) + 8 * (code[1] - 1) + 4) + code[2] * 0x16 + 0xC]] * 3


def add(kind, code, name, now, was): rows.append(collections.OrderedDict([('kind', kind), ('code', code), ('name', name), ('does', now or was), ('beta_does', was or now)]))


for r in load('bullets'):
    was = bullets(BETA, r['family'], 0); assert was[0] == int(r['data'][18:20], 16), r['name']
    add('shot', '01%02x0000' % r['family'], r['name'] + ', a plain shot', bullets(AOTI, r['family'], 0), was)
for r in load('photon_arts'):
    if r['category'] == 'bullet':
        was = bullets(BETA, r['family'], r['kind']); now = bullets(AOTI, r['family'], r['kind']); own = [int(t['head'][18:20], 16) for t in r['tiers']]
        assert own == (was or now), (r['name'], own, was, now)
        add('bullet', r['code'], r['name'], now, was)
    if r['category'] == 'technic': add('technic', r['code'], r['name'], technics(AOTI, r['family'], r['kind'], 1), technics(BETA, r['family'], r['kind'], 0))
IMPORTED = os.path.join('E:/Emulators/Xbox 360/Xenia PSU Private EMU/dev', 'Imported Items.json')      # the items tools/pc_items.py brought in are items too (added 2026-12-26: until then their traps had no row here)
in_catalog = {r['item'] for r in load('item_catalog')}; imported = [r for r in json.load(open(IMPORTED, encoding='utf-8')) if r['item'] not in in_catalog]; names.update({r['item']: r['name'] for r in imported})
for r in load('item_catalog') + imported:
    c = bytes.fromhex(r['item'])
    if c[0] == 0xC: b = traps(BETA, c, 0); add('trap', r['item'], r['name'], traps(AOTI, c, 1) if any(traps(AOTI, c, 1)) else b, b)      # AOTI's rows of De Ragan's Breath and Fireworks are empty
sheet = collections.OrderedDict([('sheet', 'player_reactions'), ('about', __doc__.split('usage:')[0].split(': ', 1)[1].strip() + ' ' + ' '.join(__doc__.split('gnbl>')[-1].split('ga_ItemParam.nbl>')[-1].split()) +
    ' does: for the art\'s levels 1-10, 11-20, 21 and up, in AOTI; beta_does: in the beta (damage_rules reactions_from_players 1: AOTI\'s, 2: the beta\'s). Whether a creature then falls, and how far it flies, is '
    'the creature\'s own table (DamageData), which every player\'s game reads. Written by tools/player_reactions.py.'), ('columns', ['kind', 'code', 'name', 'does', 'beta_does']), ('rows', rows)])
with open(os.path.join(SHEETS, 'player_reactions.json'), 'w', encoding='utf-8', newline='\n') as o:
    o.write(json.dumps({k: v for k, v in sheet.items() if k != 'rows'}, indent=1, ensure_ascii=False)[:-2] + ',\n "rows": [\n' + ',\n'.join('  ' + json.dumps(x, ensure_ascii=False) for x in rows) + '\n ]\n}\n')
print(collections.Counter(r['kind'] for r in rows), 'other than the beta\'s:', sum(r['does'] != r['beta_does'] for r in rows))
