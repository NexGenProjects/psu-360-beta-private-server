"""Runs the game's own mission counter list (8238E400 on, 82309EF8 on) in Python with the menus of tools/counter_patch.py laid over it, made-up windows and the
list a server sent (added 2026-12-25): every menu is opened and left again, a mission's ranks too, an empty menu says so, another counter's list is as it was, and
the planet pictures are loaded, exchanged and put away. A kind's missions come when it is picked: the game's own request (8230A4D0) goes out with
the menu's number, the old list is let go, and its own waiting (8238EC78) builds the window. usage: python -X utf8 tools/counter_patch_test.py <psu_demo.pe> <folder>
(the folder tools/controlroombot.py filled with PSU_CR_OUT=<folder>: pack-<menu>.nbl, options-<menu>.bin)"""
import json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import counter_patch, coin_patch, nbl, ppc_emu
sheet = json.load(open(os.path.join(HERE, '..', 'sheets', 'counter_menu.json'), encoding='utf-8'))
C = coin_patch.numbers(sheet['code']); S = C['state_address']
image = open(sys.argv[1], 'rb').read()
bad = []


def check(what, ok, more=''):
    print('ok  ' if ok else 'FAIL', what, more if not ok else '')
    if not ok: bad.append(what)


class Only(dict):
    """Every call outside the game's list code and ours is a made-up one: known in calls, else it gives 0 and spoils what a call may change."""
    RUN = [(0x8238E040, 0x8238ED00), (0x8238DE08, 0x8238DF88), (0x8238D9D8, 0x8238DA80), (0x82309EF8, 0x82309F40), (0x8230A178, 0x8230A348), (0x8230A8B0, 0x8230AA58), (0x82309E30, 0x82309FA0), (0x82309928, 0x823099E0), (0x82309B70, 0x82309C30), (0x8230A4D0, 0x8230A628), (0x825A88F0, 0x825A8908), (0x8263A500, 0x8263A600),
           (0x82709A60, 0x82709C00), (0x8270ADE0, 0x8270B000), (0x8270F000, 0x8270F400), (C['close'], C['close'] + 4)]
    def __contains__(s, pc): return dict.__contains__(s, pc) or not any(a <= pc < b for a, b in s.RUN)
    def __getitem__(s, pc): return s.get(pc) or (lambda e: spoil(e, 0))


def spoil(e, r=None):
    for i in [0] + list(range(4, 13)): e.g[i] = 0xDEAD0000DEAD0000 + i
    return r


def make(patched=True):
    E = ppc_emu.Emu(None); E.wr(0x82110000, image[0x110000:0x700400]); E.wr(0x82000000, image[0:0x3B000] + bytes(0x100)); E.wr(0x82740E00, image[0x740E00:0x741200])
    if patched:
        for r in counter_patch.rows(sheet):
            E.wr(int(r['address'], 16), bytes.fromhex(r['value']) if r['type'] == 'bytes' else int(r['value'], 16).to_bytes(4, 'big'))
        E.w(0x8238E48C, 0x2F1C0001)                    # counter-names-always, as every player has it
    E.hook = Only(); E.g[1] = 0x70010000
    return E


class Pack:
    def __init__(s, menu):
        a = nbl.part(open(os.path.join(sys.argv[2], 'pack-%d.nbl' % menu), 'rb').read()); s.options = open(os.path.join(sys.argv[2], 'options-%d.bin' % menu), 'rb').read()
        f = {x['name']: bytes(a['body'][x['pos']:x['pos'] + x['size']]) for x in a['files'] if x['name'] in ('table.rel', 'text.bin')}
        T = s.table = f['table.rel']; s.root = struct.unpack('>I', T[8:12])[0]; s.gp, s.qp, s.ng, s.nq = struct.unpack('>IIHH', T[s.root + 8:s.root + 20]); s.tb = f['text.bin']
        s.quests = struct.unpack('>%dI' % s.nq, T[s.qp:s.qp + 4 * s.nq])
        s.rows = [struct.unpack('>16H', T[s.gp + 0x20 * i:s.gp + 0x20 * i + 0x20]) for i in range(s.ng)]
        s.ranks = {s.word(r[2]): r[1] for r in s.rows if not r[15]}
    def word(s, i): l = struct.unpack('<I', s.tb[8:12])[0]; o = struct.unpack('<I', s.tb[l + 4 * i:l + 4 * i + 4])[0]; return s.tb[o:].decode('utf-16-le', 'ignore').split('\0')[0]


PACKS = {int(n[5:-4]): Pack(int(n[5:-4])) for n in os.listdir(sys.argv[2]) if n.startswith('pack-')}
TABLE, OPT, BROKER, LIST, SEQ = 0x54000000, 0x50100000, 0x50200000, 0x50300000, 0x50400000


class Screen:
    """The counter's list on made-up windows."""
    def __init__(s, pack=None, patched=True):
        E = s.E = make(patched); s.windows, s.log, s.closed, s.asked = {}, [], False, []
        s.packs = {0: pack} if pack else PACKS; s.at = 0; s.sent = None; s.bring(0); s.rest()
    def bring(s, menu):
        """What 82309C30 and 8230A628 leave behind once a list is there; every list at a place of its own, the one before it overwritten."""
        E, k = s.E, s.packs[menu]; s.pack = k
        if s.at: E.wr(TABLE + 0x100000 * s.at, bytes([0xEE]) * 0x4000)
        s.at = s.at % 8 + 1; T_AT, Q_AT = TABLE + 0x100000 * s.at, 0x50220000 + 0x4000 * s.at
        E.wr(T_AT, k.table); E.w(T_AT + k.root + 8, T_AT + k.gp); E.w(T_AT + k.root + 12, T_AT + k.qp); E.wr(OPT, k.options)
        E.w(BROKER + 0x38, T_AT + k.root); E.w(BROKER + 0x3C, 0x50210000); E.w(BROKER + 0x34, Q_AT if k.nq else 0); E.w(BROKER + 0x4C, OPT); E.w(BROKER + 0x48, OPT + k.ng); E.w(BROKER + 0x2C, 360)
        for i in range(k.nq): E.w(Q_AT + 4 * i, 0x51000000 + 0x100 * i)
        E.w(BROKER + 0x20, 0); E.w(C['pending'], 0)
    def frames(s):
        """The counter's own waiting: nothing while the server is asked, then the window."""
        E = s.E; assert E.u(LIST + 0x80) == 1 and E.u(BROKER + 0x20)
        if s.sent and s.sent[1] == 0x0C05: assert E.call(0x82309F40, BROKER, s.pack.quests[0] if s.pack.nq else 1) == 0      # nobody finds anything in the list that was let go
        n = len(s.log); E.call(0x8238EC78, LIST, -1, -1, -1); assert E.u(LIST + 0x80) == 1 and len(s.log) == n
        if s.sent and s.sent[1] == 0x0C05: s.asked.append(s.sent[0]); s.bring(s.sent[0] >> 16)
        else: E.w(BROKER + 0x20, 0); E.w(C['pending'], 0)
        s.sent = None; E.call(0x8238EC78, LIST, -1, -1, -1)
    def rest(s):
        E = s.E
        for o in (8, 0x10, 0x18, 0x28, 0x50, 0x60, 0x78, 0x90, 0x98): E.w(LIST + o, -1, 8)
        E.w(LIST, 0x50310000); E.w(LIST + 0x34, BROKER); E.w(LIST + 0x84, 1, 1); E.w(LIST + 0x40, 0x77, 8); E.w(0x50310024, 0x8F000100); E.w(C['windows'], SEQ)
        E.w(0x50320000 + 0xE4, 0x8F000200)
        for o in range(0, 0x120, 4):
            if o != 0xE4: E.w(0x50320000 + o, 0x8F000300)
        h = E.hook
        h[0x822968A8] = lambda e: spoil(e, s.window('names')); h[0x822933C0] = lambda e: spoil(e, s.window('ranks'))
        h[0x8226BBB0] = lambda e: spoil(e, s.windows.get(e.g[3], {}).get('object', 0))
        h[0x8228AAC8] = lambda e: spoil(e, s.windows.get(e.u(e.g[3], 8), {}).get('object', 0))
        def close(e): s.windows.pop(e.u(e.g[3], 8), None); return spoil(e, 1)
        h[C['close_window']] = close; h[0x8227BAD0] = close
        h[0x823E7828] = lambda e: spoil(e, 0x60000000 + (e.g[5] & 0xFFFF)); h[C['text']] = lambda e: spoil(e, 0x61000000 | e.g[3] << 16 & 0xFF0000 | e.g[4] << 8 | e.g[5])
        h[0x82160100] = lambda e: s.item(e); h[0x8F000200] = lambda e: s.add(e)
        h[0x8228AF28] = lambda e: spoil(e, s.line); h[C['say']] = lambda e: spoil(e, (s.log.append(('says', hex(e.g[4]), e.g[3] == SEQ, e.g[5], e.g[6])), s.windows.__setitem__(0x7777, {'kind': 'message', 'object': 0x50D00000, 'lines': 0}), E.w(0x50D00000, 0x50D10000), E.w(0x50D10088, 0x8F000400), 0x7777)[-1])
        h[0x8F000400] = lambda e: spoil(e, (s.log.append(('up', hex(e.g[3]))), s.windows.pop(0x7777), 0)[-1])
        h[0x8F000100] = lambda e: spoil(e, setattr(s, 'closed', True) or 0); h[0x8F000300] = lambda e: spoil(e, 0)
        h[0x82309890] = lambda e: spoil(e, 0x62000000 + (e.g[4] & 0xFFFFFF)); h[0x82308130] = lambda e: spoil(e, 0x51000000)
        h[0x821BD450] = lambda e: spoil(e, 1); h[0x8228D9C0] = lambda e: spoil(e, s.window('wait'))
        def send(e):
            k = {0x05: 0x0C05, 0x0F: 0x0C0F}.get(e.u(e.g[3] + 5, 1), 0); s.sent = (e.u(e.g[3] + 0x2C) if k == 0x0C05 else 0, k); return spoil(e, 0)
        for a in (0x8220C148, 0x8220c1f8, 0x823097B0, 0x82309758): h[a] = send if a in (0x8220C148, 0x8220c1f8) else (lambda sub: lambda e: spoil(e, (e.w(e.g[3] + 5, sub, 1), 0)[1]))(0x05 if a == 0x82309758 else 0x0F)
        h[0x825EAB98] = lambda e: spoil(e, 0)
    def window(s, kind): n = 0x1000 + len(s.log); s.log.append(kind); s.windows[n] = {'kind': kind, 'object': 0x50400000 + 0x1000 * n, 'lines': 0}; s.E.w(s.windows[n]['object'], 0x50320000); return n
    def item(s, e): return spoil(e, e.g[3])
    def add(s, e): next(w for w in s.windows.values() if w['object'] == e.g[3] & 0xFFFFFFFF)['lines'] += 1; return spoil(e, 0)
    def open(s): s.closed = False; s.E.call(0x8238EB68, LIST); assert s.sent[1] == 0x0C0F; s.frames()
    def names(s):
        n = s.E.call(C['count'], BROKER); r = [s.E.call(C['row'], BROKER, i) for i in range(n)]
        assert s.E.call(C['row'], BROKER, n) == 0
        return [s.pack.word(s.E.u(x + 4, 2)) for x in r]
    def handle(s, kind): return next((h for h, w in s.windows.items() if w['kind'] == kind), None)
    def shown(s): return [(w['kind'], w['lines']) for w in s.windows.values()]
    def choose(s, name): s.line = s.names().index(name); s.E.call(0x8238E668, LIST, s.handle('names'), s.line); s.sent and s.frames()
    def b(s): s.line = 0; s.E.call(0x8238E970, LIST, s.handle('ranks') or s.handle('names'), 0)
    want = property(lambda s: s.E.u(S + 4))


rows = {r['id']: r for r in sheet['rows'] if r['counter'] == 360}
present = {m for k in PACKS.values() for m in k.ranks}
def held(r): return r['keep_empty'] or any(m in present for m in r['missions']) or any(held(x) for x in rows.values() if x['in'] == r['id'])
kids = lambda i: [r for r in sorted(rows.values(), key=lambda r: r['order']) if r['in'] == i and held(r)]
s = Screen(); s.E.w(S + 8, 3); s.open()                    # the counter's own picture: number 2
top = [r['name'] for r in kids('')]
check('the first window: ' + ', '.join(top), s.names() == top and s.shown() == [('names', len(top))], (s.names(), s.shown()))
seen = []


def walk(i, picture):
    for r in kids(i):
        before, count = s.names(), len(s.log)
        s.choose(r['name'])
        inside = [x['name'] for x in kids(r['id'])] + [m for m in r['missions'] if m in present]
        if not inside:
            check('%s is empty: the game says so, the window stays' % r['name'], s.names() == before and s.log[count:] == [('says', '0x610d0b37', True, 0, 0x38), ('up', '0x50d00000')] and s.handle('names'), s.log[count:]); continue
        art = r['background'] + 1 if r['background'] is not None else picture
        check('%s: %s' % (r['name'], ', '.join(inside)), s.names() == inside and s.shown() == [('names', len(inside))] and s.want == art, (s.names(), s.shown(), s.want, art))
        walk(r['id'], art)
        for m in r['missions']:
            if m not in present: continue
            s.choose(m); n = s.pack.ranks[m]
            check('  %s opens its %d ranks, B goes back to the names' % (m, n), s.shown() == [('names', len(inside)), ('ranks', n)], s.shown()); s.b(); seen.append(m)
            if s.shown() != [('names', len(inside))] or s.names() != inside: check('  back from ' + m, False, (s.shown(), s.names()))
        s.b(); check('B in %s goes one back' % r['name'], s.names() == before and s.want == picture and not s.closed and len(s.windows) == 1, (s.names(), s.want, picture, s.shown()))


walk('', 3)
check('every mission was reached once', sorted(seen) == sorted(present), len(seen))
number = {r['id']: i + 1 for i, r in enumerate(sheet['rows'])}
check('the server was asked for each kind once, by its number: %s' % ', '.join('%X' % a for a in s.asked), sorted(s.asked) == sorted(number[r['id']] << 16 | 360 for r in rows.values() if any(m in present for m in r['missions'])) if sheet['own_lists'] else not s.asked)
s.b(); check('B in the first window closes the list', s.closed and not s.windows, s.shown())
def shut(): s.windows.clear(); s.E.w(LIST + 0x50, -1, 8)
s.open(); s.choose(top[0]); shut(); s.open(); check('the list opens at the first window again', s.names() == top)
s.choose(top[0]); s.choose(s.names()[0]); shut(); s.open(); check('also after a mission was taken from a kind and given back', s.names() == top)
k = max((x for x in PACKS.values() if x.nq), key=lambda x: x.nq); f = next(r for r in rows.values() if any(m in k.ranks for m in r['missions'])); q = Screen(); q.E.w(S + 8, 3); q.open(); q.choose(rows[f['in']]['name'])
before = q.names(); q.E.w(C['pending'], 1); q.choose(f['name']) if k is not PACKS[0] else None; check('while the server is asked for something else a pick does nothing', q.names() == before and not q.asked); q.E.w(C['pending'], 0)
q.choose(f['name']); check('and works after it', q.asked[-1:] == [number[f['id']] << 16 | 360] and len(q.names()) == len(k.ranks))
# another counter: the same table with our words zero, with the patch and without it
import copy
z = copy.copy(k); ng = z.ng; plain = bytearray(z.table)
for i in range(ng): plain[z.gp + 0x20 * i + 0x18:z.gp + 0x20 * i + 0x20] = bytes(8)
z.table = bytes(plain); p, o = Screen(z), Screen(z, patched=False)
for x in (p, o): x.open()
check('a list without menus is as before', p.names() == o.names() and len(p.names()) == ng and p.shown() == o.shown(), (len(p.names()), len(o.names())))
p.choose(p.names()[ng - 1]); o.choose(o.names()[ng - 1]); check('and its ranks', p.shown() == o.shown() and len(p.shown()) == 2, (p.shown(), o.shown())); p.b(); p.b(); check('and its B', p.closed)

# the pictures: r3 the counter, its loader's calls made up
E = make(); CO = 0x52000000; log = []; ready = [0]
E.w(CO + 0x20, 6); E.w(CO + 0x40, 0); E.w(CO + 0x24, 0x52010000); E.w(CO + 0x34, 0x111); E.w(CO + 0x30, 0x222); E.w(0x52010024, 0x111); E.w(0x52020000, 0x333); E.w(0x52020000, 20)
def made(name, r): return lambda e: spoil(e, (log.append((name, e.g[3] & 0xFFFFFFFF, e.g[4] & 0xFFFFFFFF)), r(e) if callable(r) else r)[1])
for k, r in (('alloc_archive', 0x444), ('archive', lambda e: 0x555), ('archive_load', 0), ('archive_state', lambda e: ready[0]), ('archive_file', 0x52020000), ('textures_size', 0x788), ('alloc', 0x666), ('textures_in', 0), ('textures_out', 0), ('free', 0), ('archive_out', 0), ('step', 0)):
    E.hook[C[k]] = made(k, r)
E.hook[C['textures_list']] = lambda e: (log.append(('textures_list', e.g[4], e.g[5])), e.w(e.g[3], e.g[5]), spoil(e, 0))[2]
frame = lambda: E.call(int(next(r for r in counter_patch.rows(sheet) if r['id'] == 'counter-menu-hook-step-call')['value'], 16) & 0x03FFFFFC | 0 and 0 or counter_patch.build(sheet)[1]['frame'], CO)
names = lambda: [x[0] for x in log if x[0] != 'step']
frame(); check('the counter\'s own picture is remembered', E.u(S + 8) == 1 and not names() and log == [('step', CO, log[0][2])], log)
E.w(S + 4, 2); log.clear(); frame(); pic = struct.unpack('>I', image[C['pictures'] - 0x82000000 + 8:][:4])[0]
check('Parum\'s picture starts to load beside it: ' + image[pic - 0x82000000:][:24].split(b'\0')[0].decode(), names() == ['alloc_archive', 'archive', 'archive_load'] and log[1][2] == pic and E.u(S + 12) == 0x555 and E.u(0x52010024) == 0x111, log)
log.clear(); frame(); check('it waits', names() == ['archive_state'])
ready[0] = 1; log.clear(); frame()
check('there: the map shows it', names()[:7] == ['archive_state', 'archive_file', 'textures_size', 'alloc', 'textures_list', 'textures_in'] and E.u(0x52010024) == 0x666 and (E.u(CO + 0x34), E.u(CO + 0x30), E.u(CO + 0x40), E.u(CO + 0x38)) == (0x666, 0x555, 1, 0x52020000), log)
log.clear()
for _ in range(29): frame()
check('the old one is kept 29 frames', not names()); frame()
check('and goes in the next', [(x[0], x[1]) for x in log if x[0] != 'step'] == [('textures_out', 0x111), ('free', 0x111), ('archive_out', 0x222)] and not E.u(S + 20) and not E.u(S + 24), log)
log.clear(); frame(); check('nothing more to do', not names())
E.w(S + 4, 3); frame(); log.clear(); ended = []
E.hook[C['close'] + 4] = lambda e: ended.append((e.g[3], e.lr)) or 0
E.lr = 0; E.call(C['close'], CO)
check('the counter ends while one loads: it is put away, the end goes on', ('archive_out', 0x555) in [(x[0], x[1]) for x in log] and ended and ended[0][0] == CO and not any(E.u(S + o) for o in (0, 4, 8, 12, 20, 24, 28)), (log, ended, E.rd(S, 32).hex()))
print('counter menus ok' if not bad else 'FAIL %d' % len(bad)); sys.exit(bool(bad))
