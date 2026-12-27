"""The game's own code on the used items and on every item's text (added 2026-12-26): run in tools/ppc_emu.py on the files of a DATA folder. Every used item is one, with the stars, price, row and kind of use the
server's sheets say; every item's explanation is the one its own place holds, and a board's names what sheets/synthesis.json asks for. usage: python -X utf8 tools/used_items_test.py <DATA folder> [<program>]"""
import json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import unused_weapons_test as T, used_items as I, pc_items as P, consumables as F      # noqa: E401, E402

E, g, wrong, texts, none = T.E, T.g, 0, 0, []; load = lambda n: json.load(open(os.path.join(P.SHEETS, n + '.json'), encoding='utf-8'))['rows']
names = {r['item'].lower(): r['name'] for r in load('item_catalog')}; names.update({r['item'].lower(): r['name'] for r in P.read_json(os.path.join(P.DEV, 'Imported Items.json'), [])}); E.w(T.ITEMS + 0x114, T.item['itemConsumeParam'])
for r in load('consumables'):
    c, bad = r['item'], []; E.wr(T.OUT, bytes(0x100)); E.wr(T.OUT + 4, bytes.fromhex(c))
    if not E.call(0x823DEE10, T.code(c)) & 0xFF: bad.append('no item code')
    if not E.call(0x823E0CC8, T.ITEMS, T.OUT + 0x80, T.code(c)) & 0xFF: bad.append('no stars')
    if not E.call(0x823E17D8, T.ITEMS, T.OUT) & 0xFF: bad.append('the bag cannot build it')
    kind, tail = E.u(T.OUT + 0x14, 1), T.details[c]['tail']
    if kind != int(tail[16:18], 16): bad.append('its kind of use is %d, the server says %s' % (kind, tail[16:18]))
    slot = E.call(0x823E1218, T.ITEMS, T.code(c), 0) & 0xFFFFFFFF; price = E.call(0x823E1148, T.ITEMS, T.code(c), slot) & 0xFFFFFFFF
    if price != T.values[c]['price']: bad.append('price %d, the server says %d' % (price, T.values[c]['price']))
    wrong += bool(bad); print('ok ' if not bad else 'BAD', c, r['name'], kind, price, '; '.join(bad))
for c, n in sorted(names.items()):
    e = E.call(0x821DA4D8, 0, T.code(c)) & 0xFFFF
    if e >= 0x8000: none.append(c); continue
    k = P.text_place(c); mine = g.entry(c) if k else None
    if k and c[:2] not in ('0b', '0e') and e != mine or mine and not (g.explain('AE', c) or '').strip(): wrong += 1; print('BAD', c, n, 'text', e, mine, repr(g.explain('AE', c) if mine else None))
    else: texts += 1
boards = 0
for r in load('synthesis'):
    if int(r['board'][2:4], 16) in (1, 2, 3, 4, 7, 10, 11, 12):
        want = I.lines(g, 'AE', r); t = g.explain('AE', r['board']); boards += 1
        if want is not None and not I.fits(t, want): wrong += 1; print('BAD', r['board'], r['board_name'], repr(t), want)
print('%d items have their own text, %d have none: %s; %d boards say their recipe' % (texts, len(none), ' '.join(none[:4]), boards)); print('all as they should be' if not wrong else '%d wrong' % wrong); sys.exit(bool(wrong))
