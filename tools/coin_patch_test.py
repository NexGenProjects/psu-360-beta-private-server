"""Runs the casino display's patch code (coin_patch.py) in Python with made-up windows (added 2026-12-24).
usage: python -X utf8 tools/coin_patch_test.py"""
import json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import coin_patch, ppc_emu
sheet = json.load(open(os.path.join(HERE, '..', 'sheets', 'coin_box.json'), encoding='utf-8'))
V = coin_patch.numbers({r['id']: r['value'] for r in sheet['rows']}); E = ppc_emu.Emu(None)
for r in coin_patch.rows(sheet):
    E.wr(int(r['address'], 16), bytes.fromhex(r['value']) if r['type'] == 'bytes' else int(r['value'], 16).to_bytes(4, 'big'))
windows, made, log = {}, [], []
PIECES = {V['name_center']: 'center', V['name_original']: 'original'}
MOVE, SIZE = 0x82500000, 0x82500010


def make(vtable, kind):
    h, o = 0x1234500 + len(made), 0x50000000 + 0x400 * len(made); made.append(kind); windows[h] = o
    E.w(o, vtable); E.w(o + 0x94, 0x51000000); E.w(0x51000004, 0x51000100); E.w(o + 0xB0, 0x52000000); E.w(vtable + 0x54, MOVE); E.w(vtable + 0x58, SIZE); return h
def spoil(e, r=None):
    for i in [0] + list(range(4, 13)): e.g[i] = 0xDEAD0000DEAD0000 + i          # a call may change these
    return r
pair = lambda a: (E.flt(a), E.flt(a + 4))
def part(e): out, n = e.g[3] & 0xFFFFFFFF, e.g[5] & 0xFFFFFFFF; e.w(out, 0x53000000 + n % 0x1000 * 16); e.w(0x53000004 + n % 0x1000 * 16, n); return spoil(e, out)
E.hook.update({
    V['find']: lambda e: spoil(e, windows.get(e.g[3], 0)),
    V['open']: lambda e: spoil(e, make(V['box_vtable'], 'coins')) if (e.g[3], e.g[4]) == (0x40284740, 1) else sys.exit('open'),
    V['open_frame']: lambda e: spoil(e, make(V['frame_vtable'], 'frame')) if e.g[3:6] == [0x40284740, 0, 0] and e.rd(V['no_focus'], 1) == b'\1' and not e.w(V['no_focus'], 0, 1) else sys.exit('FAIL a frame that takes the buttons'),
    V['release']: lambda e: spoil(e, log.append(('release', e.g[3])) or 0),
    V['part']: part,
    V['set_wide']: lambda e: spoil(e, log.append(('wide', PIECES[e.g[3]], e.fr[1])) or 0),
    V['set_place']: lambda e: spoil(e, log.append(('place', PIECES[e.g[3]], e.fr[1], e.fr[2])) or 0),
    MOVE: lambda e: spoil(e, log.append(('move', e.g[3], pair(e.g[4]))) or 0),
    SIZE: lambda e: spoil(e, log.append(('size', e.g[3], pair(e.g[4]))) or 0),
    V['set_text']: lambda e: spoil(e, log.append(('text', windows[e.g[3]], e.text(e.g[4]), e.g[5] & 0xFFFFFFFF)) or 0)})
went = []
E.hook[V['hook'] + 4] = lambda e: went.append(e.g[12]) or 0
E.hook[V['note'] + 4] = lambda e: went.append(('note', e.g[4], e.g[5])) or 1


def send(kind, box=0, show=1, x=0, y=0, w=0, h=0, t=''):
    P = 0x41000000; E.wr(P, bytes(0x400)); E.wr(P + 0x3C, bytes([kind, box, show])); E.wr(P + 0x48, struct.pack('>4f', x, y, w, h) + t.encode('utf-16-be') + b'\0\0')
    log.clear(); went.clear(); E.g[1] = 0x70000000
    for i in range(13, 32): E.g[i] = 0x1111111100000000 + i
    keep = list(E.g); seen = []
    run = E.run
    def watch(pc, limit): run(pc, limit); seen.append(list(E.g))
    E.run = watch; E.call(V['hook'], P); E.run = run
    assert seen[-1][1] == 0x70000000 and seen[-1][13:] == keep[13:], 'registers'
    return list(log)
def ok(what, good): print(('ok   ' if good else 'FAIL ') + what); sys.exit(1) if not good else None
K = V['kind']
ok("a script's own number goes on to the game", send(3) == [] and went and not made)
ok('hiding before there is a box makes none', send(K, 1, 0) == [] and not made and not went)
ok('no parent yet: nothing happens', send(K, 1, 1) == [] and not made)
ok('a box that does not exist: nothing happens', send(K, 3, 1) == [] and not made)
E.w(V['parent'], 0x40284740)
a = send(K, 0, 1, 998, 86, 171, 0, ' coins')
o = windows[0x1234500]
ok('the coins: made, its own number taken out, width and place set', made == ['coins'] and E.u(o + 0xB0) == 0 and ('release', 0x52000000) in a and ('wide', 'center', 171.0) in a and ('place', 'original', 998.0, 86.0) in a)
ok('the coins: words copied, shown', E.text(E.u(o + 0xAC)) == ' coins' and E.u(o + 0xAC) == V['text_address'] and E.rd(o + 0xB8, 1) == b'\1')
ok('the holds on the layout are given back', sum(x[0] == 'release' for x in a) == 3)
send(K, 0, 1, t='x' * 60)
ok('longer words are cut at 31 letters', E.text(V['text_address']) == 'x' * 31 and E.rd(V['text_address'] + 64, 8) == bytes(8))
ok('the coins hidden', send(K, 0, 0) == [] and E.rd(o + 0xB8, 1) == b'\0')
a = send(K, 1, 1, 860, 103, 277, 38, '13 9'); w1 = windows[0x1234501]
ok('a frame: made, put, sized, filled', made == ['coins', 'frame'] and a == [('move', w1, (860.0, 103.0)), ('size', w1, (277.0, 38.0)), ('text', w1, '13 9', 0xFFFFFFFF)])
send(K, 2, 1, 860, 145, 277, 92, 'bets')
ok('the third is another frame', made == ['coins', 'frame', 'frame'])
ok('a frame hidden: far outside', send(K, 1, 0) == [('move', w1, (-2000.0, -2000.0))])
ok('and back', send(K, 1, 1, 860, 103, 277, 38, '9')[0] == ('move', w1, (860.0, 103.0)) and len(made) == 3)
windows.clear()
ok('the place changed: new boxes', send(K, 0, 1, t='a') and send(K, 1, 1, t='b') and made[3:] == ['coins', 'frame'])
E.w(windows[0x1234504], 0x82000000)
ok('the handle belongs to something else now: a new box', send(K, 1, 1, t='b') and len(made) == 6)
went.clear()
ok('a flag of the casino is not noted for scripts', E.call(V['note'], 1, V['quiet_map'], 0x20, 1) == 0 and not went)
ok('a flag of any other map is', E.call(V['note'], 1, 100, 0x20, 1) == 1 and went == [('note', 100, 0x20)])
print('coin patch ok')
