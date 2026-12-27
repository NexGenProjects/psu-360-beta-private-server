"""The game's own code reads the unused weapons (added 2026-12-26). Its functions run in tools/ppc_emu.py on the files of a DATA folder and are asked about every weapon and board of
sheets/unused_weapons.json: is it an item, its stars, numbers, combo and sound, price, model, explanation, recipe and product. As a control, the same for weapons the game always had.
usage: python -X utf8 tools/unused_weapons_test.py <DATA folder> [<program>]"""
import json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import ppc_emu, pc_items as P, item_explain as X, unused_weapons as U      # noqa: E401, E402

DATA, PE = sys.argv[1], os.path.expanduser(sys.argv[2] if len(sys.argv) > 2 else U.PROGRAM)
image = open(PE, 'rb').read(); E = ppc_emu.Emu(None); E.wr(0x82000000, image)
ITEMS, BOARDS, CODE, OUT, SINGLE, LISTS = 0x50000000, 0x50100000, 0x50200000, 0x50210000, 0x50300000, 0x50310000


def lay(files, at):
    """The files of a pack where the game would have them, their pointers made addresses; {name: its root's address}."""
    roots = {}
    for f in files:
        d = bytearray(f.d)
        for p in f.ptrs: struct.pack_into('>I', d, p, struct.unpack_from('>I', d, p)[0] + at)
        E.wr(at, bytes(d)); roots[f.name.rsplit('.', 1)[0]] = at + f.root(); at = P.up(at + len(d), 0x100)
    return roots


g = U.Game(DATA)
item, board, value = lay(g.param, 0x60000000), lay(g.boards, 0x61000000), lay([g.values], 0x62000000)
E.w(ITEMS + 0x10, item['itemCommonInfo'])                                                        # the item tables' object, as its readers index it
for t in range(1, 26): E.w(ITEMS + (t + 4) * 4, next(v for k, v in item.items() if k.startswith('itemWeaponParam_%02d' % t)))
E.w(ITEMS + 0x134, next(iter(value.values()))); E.w(ITEMS + 0x124, item['itemBoardParam'])
for i, k in enumerate(P.KINDS + list(P.NEW_KINDS.values())):                                     # the recipes' (823EB218), with the room the boards-* patch rows make for 12 kinds
    for off, part in ((8, 'Param'), (0x38, 'Output'), (0x68, 'Material1'), (0x98, 'Material2'), (0xC8, 'Material3'), (0xF8, 'Material4')): E.w(BOARDS + off + i * 4, board[k + part])
E.w(BOARDS + 0x12C, board['ElementTbl']); E.w(BOARDS + 0x128, board['FailureTbl'])
E.w(0x828F8754, SINGLE); E.w(SINGLE + 0x17C, item['itemWeaponList']); E.w(SINGLE + 0x184, item['itemExplaneIndex'])
rows = {r['id']: r for r in json.load(open(os.path.join(P.SHEETS, 'game_patch.json'), encoding='utf-8'))['rows']}; mine = [r for i, r in rows.items() if i.startswith('weapon-models-')]
for r in mine: E.w(int(r['address'], 16), int(r['value'], 16))
for i, r in rows.items():
    if i.startswith('boards-'): E.wr(int(r['address'], 16), bytes.fromhex(r['value'].replace('0x', '')))
details = {r['item']: r for r in json.load(open(os.path.join(P.SHEETS, 'item_details.json'), encoding='utf-8'))['rows']}
values = {r['item']: r for r in json.load(open(os.path.join(P.SHEETS, 'item_values.json'), encoding='utf-8'))['rows']}
synthesis = {r['board']: r for r in json.load(open(os.path.join(P.SHEETS, 'synthesis.json'), encoding='utf-8'))['rows']}


def code(c): E.wr(CODE, bytes.fromhex(c)); return CODE
def flag(v): return v & 0xFF


def weapon(c, bad):
    d = details[c]
    E.wr(OUT, bytes(0x100)); E.wr(OUT + 4, bytes.fromhex(c))
    if not flag(E.call(0x823DEE10, code(c))): bad.append('not an item code'); return
    if not flag(E.call(0x823E17D8, ITEMS, OUT)): bad.append('the bag cannot build it')
    if not flag(E.call(0x823E0CC8, ITEMS, OUT + 0x80, code(c))): bad.append('no stars')
    stars = E.u(OUT + 0x80, 1)
    E.wr(OUT, bytes(0x40)); E.call(0x823E1E28, ITEMS, OUT, code(c), 1); got, want = bytearray(E.rd(OUT, 0x18)), bytes.fromhex(d['detail'])
    for a in (4, 6, 8, 0xA, 0xC): got[a:a + 2] = got[a:a + 2][::-1]
    if bytes(got[4:]) != want[4:]: bad.append('numbers %s, the server says %s' % (got[4:].hex(), want[4:].hex()))
    E.wr(OUT, bytes(0x40)); ok = flag(E.call(0x823E2398, ITEMS, OUT, code(c)));
    if not ok: bad.append('it cannot be held (823E2398)')
    e, want = E.rd(OUT, 0x10), bytes.fromhex(d['equip']); e = e[3::-1] + b''.join(e[i:i + 2][::-1] for i in (4, 6, 8, 10)) + e[12:]
    if e != want: bad.append('combo and sound %s, the server says %s' % (e.hex(), want.hex()))
    slot = E.call(0x823E1218, ITEMS, code(c), 0) & 0xFFFFFFFF; price = E.call(0x823E1148, ITEMS, code(c), slot) & 0xFFFFFFFF
    if price != values[c[:6] + '%02x' % (int(c[6:], 16) & 0x3F)]['price']: bad.append('price %d' % price)
    E.wr(OUT, bytes(0x20)); ok = flag(E.call(0x821CB638, OUT, code(c))); slot, piece = struct.unpack('>hh', E.rd(OUT + 8, 4))
    if not ok: bad.append('no model (%d, %d)' % (slot, piece))
    pc = E.u(0x82746AB0 + piece * 4); name = E.rd(pc, 0x20).split(b'\0')[0].decode()[:-2]; files = [f['name'] for f in U.nbl.part(U.C.afs_read(g.raw[U.AFS])[0][slot])['files']] if 0 <= slot else []
    if name + '.ynj' not in files: bad.append('the model %d has no %s.ynj' % (slot, name))
    entry = E.call(0x821DA4D8, 0, code(c)) & 0xFFFF
    if entry != g.entry(c) or not g.explain('AE', c): bad.append('explanation %d, not %s' % (entry, g.entry(c)))
    return stars, slot, name, price


def recipe(c, bad):
    r = synthesis[c]
    if not flag(E.call(0x823E0CC8, ITEMS, OUT, code(c))): bad.append('the board is no item')
    E.wr(OUT, bytes(0x100)); E.wr(OUT + 4, bytes.fromhex(c))
    if not flag(E.call(0x823E17D8, ITEMS, OUT)): bad.append('the bag cannot build the board')
    v = int(c, 16)
    if (E.call(0x823EB8A0, BOARDS, v) & 0xFFFFFFFF) > 0x80: bad.append('no recipe row'); return
    for i, m in enumerate(r['materials']):
        for j, ch in enumerate(m['choices']):
            E.wr(OUT, bytes(0x40)); E.call(0x823EBC88, OUT, BOARDS, v, i, j); n = E.call(0x823EBD60, BOARDS, v, i, j) & 0xFFFF
            if (E.rd(OUT + 4, 4).hex(), n) != (ch['item'], ch['count']): bad.append('material %d/%d: %s x%d, not %s x%d' % (i, j, E.rd(OUT + 4, 4).hex(), n, ch['item'], ch['count']))
        how = E.call(0x823EBE08, BOARDS, v, i) & 0xFF
        if how != m['how']: bad.append('material %d is of kind %d, not %d' % (i, how, m['how']))
    many = sum(1 for m in r['materials'] if m['how'] == 1)
    for j, o in enumerate(r['outputs'] if many else r['outputs'][:1]):
        E.wr(OUT, bytes(0x40)); E.call(0x823EC410, OUT, BOARDS, v, j)
        if E.rd(OUT + 4, 4).hex() != o['product']: bad.append('product %d is %s' % (j, E.rd(OUT + 4, 4).hex()))


if __name__ == '__main__':
    sheet = [r for r in U.sheet()['rows'] if r['install']]; wrong = 0
    for r in [{'code': c, 'name': n, 'stars': None} for c, n in (('01090900', 'Crimson'), ('01010b00', 'De Ragan Slayer'), ('01140900', 'Viper'), ('01180b01', 'Okarod'))] + sheet:
        bad = []; got = weapon(r['code'], bad)
        if r['stars'] and got and got[0] != r['stars'] - 1: bad.append('stars %d' % got[0])
        if 'board' in r: recipe(r['board']['code'], bad)
        wrong += bool(bad); print('ok ' if not bad else 'BAD', r['code'], r['name'], got, '; '.join(bad[:6]))
    for c in ('0d010d00', '0d020e00', '0d011700'): bad = []; recipe(c, bad); wrong += bool(bad); print('ok ' if not bad else 'BAD', c, synthesis[c]['board_name'], '; '.join(bad[:6]))
    for r in mine: E.w(int(r['address'], 16), int(r['original'], 16))      # without the game patch: the models at the end are refused, the weapon stays an item
    E.wr(OUT, bytes(0x20)); print('without the patch rows Frying Pan has', 'a model' if flag(E.call(0x821CB638, OUT, code('01090103'))) else 'no model', 'and Caliburn', 'one' if flag(E.call(0x821CB638, OUT, code('01010800'))) else 'none')
    print('all as they should be' if not wrong else '%d wrong' % wrong); sys.exit(bool(wrong))
