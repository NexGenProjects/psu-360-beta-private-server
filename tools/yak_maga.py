"""Yak Maga, AOTI's eighth crossbow bullet, in the beta (added 2026-12-26; the user: 'bring yak maga in').

usage: python -X utf8 tools/yak_maga.py check | go | undo --data <the game's DATA folder>     the two game files (close the game first for go and undo)
       python -X utf8 tools/yak_maga.py sheets <folder with AOTI 360's ga_ItemParam.nbl>       our sheets; then tools/player_ailments.py, tools/gen.py, tools/preflight.py

What the game needs: nothing to shoot it. Online it takes a bullet's row from the bag the server sends (821E32B0, 821E3428; the kind may be up to 15), not from its own itemBulletParam; the name (ItemAbilityText group 20,
line 7), the explanation and the disk's picture are Sega's own and there. The disk 05080700 as an item needs its number in itemCommonInfo (ga_ItemParam.nbl; 823E0CC8 turns an item away that the table doesn't
cover) and a price in item00ValueData (xf_ItemShopData.afs): rarity byte 9 and 25,000 Meseta, as in AOTI. Joiners get both files with the host's others (sheets/content_share.json: item-param, item-prices).
Where it is sold: AOTI's own disk list of shops at levels 11 and 12 (_03Disk.nbl 11.ynr, 12.ynr group 0) has it after Yak Zagenga; ours that follow that list get it in the same place."""
import hashlib, json, os, shutil, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import pack_check, pc_items as P                                          # noqa: E402

DISK, NUMBER, RARITY, NONE, PRICE = '05080700', 7, 9, 0xC0, 25000
CODE, BEFORE, KEEP = '05150800', '05080600', 'yak-maga-before'
SHEETS = os.path.join(HERE, '..', 'sheets')
sha = lambda b: hashlib.sha256(b).hexdigest()


def read(data): return [open(os.path.join(data, n), 'rb').read() for n in (P.PARAM, P.SHOP)]


def state(data):
    """(the number's byte in the item table or None, the price)"""
    a, b = os.path.join(data, P.PARAM), open(os.path.join(data, P.SHOP), 'rb').read()
    return P.Common(P.by_name(P.read_nbl(a), 'itemCommonInfo')).get(DISK), P.value_get(P.value_file(b)[1], DISK)[0]


def with_it(data):
    a, b = os.path.join(data, P.PARAM), open(os.path.join(data, P.SHOP), 'rb').read(); files = P.read_nbl(a)
    if P.pack_nbl(files) != open(a, 'rb').read(): raise SystemExit(P.PARAM + ' does not come out the same unchanged: not touched')
    c = P.Common(P.by_name(files, 'itemCommonInfo')); was = {k: c.get(k) for k in every()}
    if c.get(DISK) is None: c.extend(DISK, {NUMBER: RARITY})
    else: c.set(DISK, RARITY)
    now = {k: c.get(k) for k in every()}
    if now[DISK] != RARITY or any(now[k] != was[k] for k in was if k != DISK): raise SystemExit('the item table came out wrong')
    return P.pack_nbl(files), shop(b, lambda f: P.value_put(f, DISK, PRICE))


def shop(b, change):
    i, f = P.value_file(b); was = {k: P.value_get(f, k) for k in every()}; change(f)
    if any(P.value_get(f, k) != was[k] for k in was if k != DISK): raise SystemExit('the price list came out wrong')
    return P.write_afs(b, {i: P.pack_nbl([P.File(f.name, f.d, f.ptrs)])})


def every(): return ['%02x%02x%02x%02x' % (t, g, n, v) for t in range(1, 16) for g in range(1, 26) for n in range(0, 80) for v in (range(4) if t in (1, 2) else (0,))]


def install(what, data):
    keep = os.path.join(data, KEEP); note = os.path.join(keep, 'state.json'); byte, price = state(data); there = byte == RARITY and price == PRICE
    print('%s: disk %s %s; %s: %s' % (P.PARAM, DISK, 'known, rarity byte %d' % byte if byte not in (None, NONE) else 'not known', P.SHOP, '%d Meseta' % price if price else 'no price'))
    if what == 'check': print('Yak Maga is in' if there else 'Yak Maga is not in: go would change these two files'); return
    if P.game_running(): raise SystemExit('the game is running: close it first')
    names = (P.PARAM, P.SHOP)
    if what == 'go':
        if there: print('nothing to do'); return
        new = with_it(data)
        for n, b in zip(names, new):
            q = pack_check.problems(b) if n.endswith('.nbl') else None
            if q: raise SystemExit('%s: %s' % (n, q))
        old = read(data); os.makedirs(keep, exist_ok=True)
        for n, b in zip(names, old): open(os.path.join(keep, n), 'wb').write(b)
        json.dump({'before': [sha(b) for b in old], 'after': [sha(b) for b in new]}, open(note, 'w'))
        for n, b in zip(names, new):
            P.backup(n) if os.path.abspath(P.DATA) == os.path.abspath(data) else None
            open(os.path.join(data, n), 'wb').write(b)
        if state(data) != (RARITY, PRICE): raise SystemExit('it did not arrive: undo it')
        print('done'); return
    if not os.path.isfile(note): raise SystemExit('nothing of this tool is noted there')
    st = json.load(open(note)); now = read(data)
    for k, n in enumerate(names):
        p = os.path.join(data, n)
        if sha(now[k]) == st['after'][k]: shutil.copy2(os.path.join(keep, n), p); print(n + ' is the old one again, byte for byte'); continue
        if k == 0:                                                       # changed by others since: only our part goes
            files = P.read_nbl(p); P.Common(P.by_name(files, 'itemCommonInfo')).set(DISK, NONE); open(p, 'wb').write(P.pack_nbl(files))
        else:
            def out(f):
                slot, key = P.value_slot(f, DISK); m, at = f.u16(slot), f.u32(slot + 4); rows = [bytes(f.d[at + 8 * i:at + 8 * i + 8]) for i in range(m)]; left = [r for r in rows if struct.unpack('>I', r[:4])[0] != key]
                f.d[at:at + 8 * m] = b''.join(left) + bytes(8 * (m - len(left))); f.set16(slot, len(left))
            open(p, 'wb').write(shop(now[1], out))
        print(n + ' was changed since: only our part is out')
    shutil.rmtree(keep); print('undone')


def sheets(aoti):
    d = P.by_name(P.read_nbl(os.path.join(aoti, P.PARAM)), 'itemBulletParam_21CBow'); r = d.root(); tiers, table, far = d.u32(r), d.u32(r + 0xC), d.u32(r + 8); out = []
    if d.s16(r + 4) < 9 or tiers != 3: raise SystemExit('AOTI\'s crossbow bullets')
    for t in range(tiers):
        x = table + (7 * tiers + t + 1) * 0x24; row = bytes(d.d[x:x + 0x24]); s = struct.unpack_from('>IHhhBB', row, 0x14); data = row[:0x14] + bytes(d.d[far + row[0x20] * 4:][:4])
        out.append({'head': data[:0xC].hex(), 'pairs': data[0xC:].hex(), 'exp': s[0], 'exp_step': s[1], 'attack': s[2], 'attack_growth': s[4], 'accuracy': s[3], 'accuracy_growth': s[5]})
    note = "AOTI 360 ga_ItemParam.nbl itemBulletParam_21CBow.ynr kind 8, 3 tiers of 10 levels; name ItemAbilityText group 20 line 7 (added 2026-12-26: 'bring yak maga in'); tools/yak_maga.py"

    def write(name, change):
        p = os.path.join(SHEETS, name); t = open(p, encoding='utf-8', newline='').read(); doc = json.loads(t); js = lambda: json.dumps(doc, indent=1, ensure_ascii=False).replace('\n', '\r\n' if '\r\n' in t else '\n') + t[len(t.rstrip()):]
        if js() != t: raise SystemExit(name + ' is written another way than this tool would')
        change(doc['rows']); open(p, 'w', encoding='utf-8', newline='').write(js())
    def art(rows):
        rows[:] = [r for r in rows if r['code'] != CODE]; i = next(i for i, r in enumerate(rows) if r['code'] == '05150700'); w = rows[i]
        rows.insert(i + 1, {**w, 'id': 'bullet-1508', 'code': CODE, 'disk': DISK, 'name': 'Yak Maga', 'kind': 8, 'max_level': 30, 'attack_percent': out[0]['attack'], 'accuracy_percent': out[0]['accuracy'],
                            'pp_cost': int(out[0]['head'][8:10], 16), 'exp': out[0]['exp'], 'tiers': out, 'source': note})
    def item(kind, more):
        def change(rows):
            rows[:] = [r for r in rows if r['item'] != DISK]; i = next(i for i, r in enumerate(rows) if r['item'] == BEFORE); rows.insert(i + 1, {**rows[i], 'id': '%s-%s' % (kind, DISK), 'item': DISK, **more})
        return change
    def shops(rows):
        for c in [r['counter'] for r in rows if r['item'] == BEFORE]:
            if any(r['counter'] == c and r['item'] == DISK for r in rows): continue
            i = next(i for i, r in enumerate(rows) if r['counter'] == c and r['item'] == BEFORE); at = rows[i]['order']
            for r in rows:
                if r['counter'] == c and r['order'] > at: r['order'] += 1
            rows.insert(i + 1, {**rows[i], 'id': '%s-%s' % (c, DISK), 'order': at + 1, 'item': DISK, 'name': 'Yak Maga', 'price': PRICE})
    write('photon_arts.json', art); write('item_details.json', item('item', {'source': 'as its neighbours; tools/yak_maga.py'}))
    write('item_values.json', item('value', {'price': PRICE, 'sell': P.sell_of(1000, PRICE), 'source': "AOTI's price, written into item00ValueData; tools/yak_maga.py"})); write('shop_items.json', shops)
    print(json.dumps(out, indent=1))


if __name__ == '__main__':
    a = sys.argv[1:]
    if len(a) == 2 and a[0] == 'sheets': sheets(a[1])
    elif len(a) == 3 and a[0] in ('check', 'go', 'undo') and a[1] == '--data': install(a[0], a[2])
    else: raise SystemExit(__doc__)
