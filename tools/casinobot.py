"""A fake player in Casino Voloyal (added 2026-12-23): takes the lift there, unpacks the place's own script.bin and text.bin as the game does
and RUNS the casino's routines word by word (casino.json, CasinoScript.cs), its work numbers asked of the server over 0D04 as the game asks them.
Checks every coin that moves, the reels against the win, refusals, prizes, a roulette round, and that no routine leaves the player stuck.
usage: python -I tools/casinobot.py <account json holding a character> [host]   (a test server with json storage only)"""
import base64, json, os, re, socket, struct, sys, tempfile, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nbl
src = open(os.path.join(HERE, 'shopbot.py'), encoding='utf-8').read()
exec(src[:src.index('def settle(')].replace('feedfacecafe0005', 'feedfacecafe0c51'))
R = json.load(open(os.path.join(HERE, '..', 'sheets', 'casino.json'), encoding='utf-8'))['rows']
of = lambda k: [r for r in R if r['kind'] == k]
SET = {r['id']: r['value'] for r in of('setting')}
SYM = {r['number']: r for r in of('symbol')}
recv_frame = recv_packet


def recv_packet(s):
    """Puts 0B03 pieces of a large packet back together, as the game does (825B2550)."""
    built, have = None, 0
    while True:
        p = recv_frame(s)
        if p[4] != 0x0B or p[5] != 3:
            return p
        total, at = struct.unpack('<II', p[8:16])
        if at == 0:
            built, have = bytearray(total), 0
        built[at:at + len(p) - 16] = p[16:]
        have += len(p) - 16
        if have >= total:
            return bytes(built)


ZONE = None
CHAT = []
LIT, WALK, COUNTER = set(), [], []         # the lights that are on, every change of them with its time, the coins the display was told (added 2026-12-24)
BOXES = 7                                  # coin_box.json: three of the corner display, four of the slot machine's close-up
SHOWN = [None] * BOXES                     # the display's boxes: (x, y, width, height, text), None while hidden
BOX = 0xC5                                 # coin_box.json


def note(p):
    if cmd(p) == '1205':
        flag, off = struct.unpack('<II', p[0x2C:0x34])
        if 0x20 <= flag < 0x20 + 42:
            (LIT.discard if off else LIT.add)(flag - 0x20)
            WALK.append((time.time(), flag - 0x20, not off, len(LIT)))
    if cmd(p) == '0D04' and p[0x3C] == BOX:
        assert struct.unpack('<I', p[:4])[0] == len(p) and p[0x3D] < BOXES, p[:0x48].hex()
        t = bytes(p[0x58:]).decode('utf-16-be').split('\0')[0]
        SHOWN[p[0x3D]] = struct.unpack('>4f', p[0x48:0x58]) + (t,) if p[0x3E] else None
        if p[0x3D] == 0:
            c = [int(x) for x in re.findall('\u25CF\uF800(\\d\\d+)', t)]
            COUNTER.append(c[0] * 10000 + c[1] * 100 + c[2] if p[0x3E] else None)
    if cmd(p)[:2] == '03':
        t = bytes(p[0x2C:]).decode('utf-16-le', 'ignore')
        m = re.search(r'Roulette[^\0]*', t)
        if m:
            CHAT.append(m.group(0))


def load(s):
    """As enter(), keeping the zone's archive."""
    global ZONE
    s.sendall(packet(2, 0x1C, 44))
    zone = {}
    while True:
        p = recv_packet(s)
        note(p)
        zone.setdefault(cmd(p), p)
        if cmd(p) == '0236':
            s.sendall(packet(8, 0x15, 44))
            while cmd(p) != '0A06':
                p = recv_packet(s)
                zone[cmd(p)] = p
            ZONE = zone['020F']
            return zone


def files(p):
    path = os.path.join(tempfile.gettempdir(), 'casinobot_%d.nbl' % os.getpid())
    open(path, 'wb').write(p[p.find(b'NMLB'):])
    a = nbl.read(path)
    os.remove(path)
    return {f['name']: a['body'][f['pos']:f['pos'] + f['size']] for f in a['files']}


def script(sb):
    size, packed = struct.unpack('>II', sb[:8])
    t = nbl.prs(sb[0x1C:0x1C + packed], size)
    rs, ns = struct.unpack('>II', t[4:12])
    names = [t[0xC + rs + 32 * i:0xC + rs + 32 * i + 32].split(b'\0')[0].decode() for i in range(ns // 32)]
    out, r = {}, 0
    while True:
        at = 0xC + r
        nxt, = struct.unpack('>I', t[at:at + 4])
        n, _, links = struct.unpack('>III', t[at + 0x24:at + 0x30])
        code = list(struct.unpack('>%dI' % (n // 4), t[at + 0x30:at + 0x30 + n]))
        k = struct.unpack('>%dI' % (links * 2), t[at + 0x30 + n:at + 0x30 + n + links * 8])
        out[t[at + 4:at + 0x24].split(b'\0')[0].decode()] = (code, {k[i + 1]: names[k[i]] for i in range(0, len(k), 2)})
        if not nxt:
            return out
        r = nxt


def texts(b):
    """text.bin: found by its own strings, UTF-16 big-endian with zero ends, in order (CounterFiles.Text)."""
    return TEXT_READER(b)


def ask(s, op, number, value=0):
    p = packet(0x0D, 4, 72)
    p[0x2C:0x3C] = b'work'.ljust(16, b'\0')
    p[0x3C], p[0x3D] = 3, op
    p[0x40:0x42] = struct.pack('<H', number)
    p[0x44:0x48] = struct.pack('<i', value)
    s.sendall(p)
    while True:
        a = recv_packet(s)
        note(a)
        if cmd(a) == '0D04' and a[0x3C] != BOX:
            assert len(a) == 72 and a[0x3C:0x44] == p[0x3C:0x44] and a[0x2C:0x3C] == p[0x2C:0x3C], a.hex()
            return struct.unpack('<i', a[0x44:0x48])[0]


# how wide the game's font draws ' ' to '~' (its table at 828F7F04: 3 bytes a letter, the third is the width; 821BC548 adds 2)
WIDE = bytes.fromhex('0607080b0b090c060707080b0608060'
                     '70b0b0b0b0b0b0b0b0b0b07070b0b0b0b0e0b0b0c0d0b0a0d0d05070b0a0f0c0d0b0d0c0b0a0c0b0f0b0a0b0707070b0807'
                     '0a0a090a0a050a0a05050905''0e0a0a0a0a0609060a090d08090907060708')
WINDOW, LINES = 324, 3      # mes.system_win's window (822F1BB0): 324 by 54, lines of 18 (8200A864), and it never grows (its flags are 0: 82293AC0)


def lines_of(text):
    """The lines the game makes of a window's text (821BC548): a new one at every line end and where a line gets wider than the window."""
    out = []
    for line in text.split('\n'):
        now, wide = '', 0
        for ch in line:
            w = (WIDE[ord(ch) - 32] if 32 <= ord(ch) < 127 else 16) + 2
            if wide + w > WINDOW:
                out.append(now)
                now, wide = '', 0
            now, wide = now + ch, wide + w
        out.append(now)
    return out


LEFT_ON = []        # what each routine left on its stack
HIDDEN = {}         # windows with more text than the player sees


class CloseUp:
    """The slot machine's close-up as the game patch works it (tools/slot_patch.py), for a player who presses buttons in this order; 'lost' = it went away."""
    def __init__(self, buttons): self.buttons, self.on, self.camera, self.log, self.turn, self.flags, self.kinds = list(buttons), False, 0, [], 0, 0, 0
    def call(self, v):
        op, v = v >> 24, v & 0xFFFFFF
        if op == 0: self.on, self.turn = True, 0; self.log.append(('open', v)); return 1
        if not self.on: return 0
        if op == 1: self.on = False; return 1
        if op == 2:
            b = self.buttons.pop(0) if self.buttons else 'B'
            if b == 'lost': self.on = False; return 0
            return 0x100 | {'A': 1, 'B': 2, 'Y': 4, '-': 0}[b]
        if op == 5: self.turn = -1
        if op == 6: assert self.turn == -1; self.turn = 3; self.stops = [v & 31, v >> 5 & 31, v >> 10 & 31, v >> 15]
        if op == 7: assert self.turn >= 0; self.turn = max(0, self.turn - 1); return 2 if self.turn else 1
        if op != 2 and op != 7: self.log.append((('', '', '', 'lines', 'win', 'spin', 'stops', '', 'fever')[op], v)); return 1


VIEW = None         # None: a game without the patch (script call 293 takes a number and gives 0 back)


def run(s, name, picks, quiet=False):
    """The game's own reading of a routine. picks: what the player chooses, by label (None = B). Returns what the player SEES of the windows: the first
    three lines; the rest stands below, behind the scroll bar (added 2026-12-24: the coins stood there, 'the coins are not registering and not showing')."""
    code, links = SCRIPT[name]
    st, i, shown, picks, pad, steps = [], 0, [], list(picks), 0, 0
    sg = lambda v: v - (1 << 32) if v >> 31 else v
    while True:
        steps += 1
        assert steps < 200000, name + ': runs for ever'
        assert len(st) < 200, name + ': its stack keeps growing'
        x = code[i]
        i += 1
        if x == 0:
            assert pad == 0, name + ': the controls stay off'
            assert VIEW is None or (not VIEW.on and VIEW.camera == 0), name + ': the close-up or its camera stays'
            LEFT_ON.append(len(st))
            assert not picks, '%s: ended with choices left %s' % (name, picks)
            return shown
        if x == 2: st.append(sg(code[i])); i += 1
        elif x == 3: st.append(struct.unpack('>f', struct.pack('>I', code[i]))[0]); i += 1
        elif x == 0x55: note_waiting(s)
        elif x == 0x1A: st.append(st[-1])
        elif x == 0x1B: st.pop()
        elif x == 0x1C: st[-1], st[-2] = st[-2], st[-1]
        elif x == 0x1D: st.append(st[-2])
        elif x in (4, 0xA, 0xB, 0x12, 0x14):
            b, a = st.pop(), st.pop()
            st.append(a + b if x == 4 else a >> b if x == 0xA else a & b if x == 0xB else int(a == b) if x == 0x12 else int(a >= b))
        elif x == 0x56: pass
        elif x == 0x2C: i = i + 1 + sg(code[i])
        elif x == 0x2D: i = i + 1 + (sg(code[i]) if st.pop() == 0 else 0)
        elif x == 0x60:
            f = links[i]
            i += 1
            v = st.pop() if f.endswith('_set') else 0
            st.append(ask(s, 2 if f.endswith('_set') else 1, st.pop(), v))
        elif x == 0x61:
            k = code[i]
            i += 1
            if k == 158: pad += 1
            elif k == 159: pad -= 1
            elif k == 293: st.append(0 * st.pop() if VIEW is None else VIEW.call(st.pop()))
            elif k == 219: at = [st.pop() for _ in range(6)][::-1]; VIEW.camera += 1; assert at == [0, 3000, 200, 0, 3000, 0], at
            elif k == 221: VIEW.camera = 0
            elif k == 121:
                assert st.pop() == 0
                n, q = st.pop(), TEXTS[st.pop()]
                assert 1 <= n <= 8
                c = [TEXTS[st.pop()] for _ in range(n)]
                want = picks.pop(0) if picks else None
                assert want is None or want in c, '%s: %r is not in %s' % (name, want, c)
                shown.append('? ' + q)
                st.append(-1 if want is None else c.index(want))
            elif k == 111:
                t, ns, nf, ni = TEXTS[st.pop()], st.pop(), st.pop(), st.pop()
                ss, ii = [TEXTS[st.pop()] for _ in range(ns)], [st.pop() for _ in range(ni)]
                t = re.sub('[\uF600-\uF60F]', lambda m: str(ii[ord(m.group(0)) - 0xF600]), t)
                t = re.sub('[\uF620-\uF62F]', lambda m: ss[ord(m.group(0)) - 0xF620], t)
                if len(lines_of(t)) > LINES: HIDDEN[t] = name
                t = '\n'.join(lines_of(t)[:LINES])
                shown.append(t)
                if not quiet: print('   |' + t.replace('\n', '\n   |'))
            elif k in (343, 347): assert st.pop() == int(name[-3:]), name
            else: raise SystemExit('%s: syscall %d' % (name, k))
        else: raise SystemExit('%s: word %x' % (name, x))


def note_waiting(s):
    """What the server sent meanwhile, without waiting for it."""
    import select
    while select.select([s], [], [], 0)[0]: note(recv_packet(s))


def check(what, ok, more=''):
    print(('ok   ' if ok else 'BAD  ') + what, more)
    if not ok:
        raise SystemExit('casino bot failed: ' + what)


def go(s, x, z, y=0.0):
    walk(s, x, y, z)
    time.sleep(0.05)


g = login()
g.close()
bag_ids(None)                    # waits for the save
path = os.path.join(ACCOUNTS, XUID + '.json')
time.sleep(1)
a = json.load(open(path, encoding='utf-8'))
check('a new account has no coins', a['VolCoins'] == 0 and not a['CoinsDay'])
g = login(create=False)
q = packet(2, 0x1F, 52)
q[0x2C:0x34] = struct.pack('<II', 120, 0)     # lifts.json's floor: Casino Voloyal
g.sendall(q)
until(g, '021B')
zone = load(g)
print('at', where(zone))
F = files(ZONE)
print('zone', len(ZONE), {n: len(b) for n, b in F.items()}, 'script unpacked', struct.unpack('>I', F['script.bin'][:4])[0])
SCRIPT, TEXTS = script(F['script.bin']), None
b = F['text.bin']
n = (struct.unpack_from('<I', b, 12)[0] - 12) // 4
TEXTS = [b[o:].decode('utf-16-le', 'ignore').split('\0')[0] for o in struct.unpack_from('<%dI' % n, b, 12)]
areas = [n for n in SCRIPT if '_obje' in n]
check('12 machines and the floor have a routine', len(areas) == 13, len(TEXTS))
E = 'EVENT.coli_unit9300_'
# the areas as the game reads them (8211F408): with 0 s at +0x10 only the frame of stepping in counts, so an area that also wants the button (+0x1A) never
# runs (2026-12-24: 'slot machine no workie'; the game marked machines 7 and 8 as pressed and left them alone)
for num in list(range(901, 913)) + [920]:
    seen = [(n, m.start()) for n, b in F.items() for m in re.finditer(re.escape(struct.pack('>HB', num, 1)), b) if m.start() >= 24 and struct.unpack('>f', b[m.start() - 24:m.start() - 20])[0] in (26.0, 228.0)]
    check('the area %d is in the zone and its button can be pressed while standing there' % num, len(seen) == 1 and struct.unpack('>f', F[seen[0][0]][seen[0][1] - 8:seen[0][1] - 4])[0] > 1e-5, seen)
RECEPTION, LEFT, RIGHT, FLOOR = E + 'npc002', E + 'npc000', E + 'npc001', E + 'obje920'
M = {m['area']: m for m in of('machine') if m['area']}
coins = lambda: ask(g, 1, 43)

# the attendants
go(g, 0, 700)
check('too far from the attendant', 'too far' in run(g, LEFT, ["Today's free coins"], True)[-1])
go(g, -112, -380)
s = run(g, LEFT, ["Today's free coins", 'See my Vol Coins', 'Leave'])
check('the free coins', coins() == SET['daily-coins'])
time.sleep(2.5)
coins()
check('the counter at the top right started at 0 and shows them', COUNTER[0] == 0 and COUNTER[-1] == SET['daily-coins'], COUNTER)
given = str(SET['daily-coins'])
check('the player sees the free coins come', given in s[2], repr(s[2]))
check('the player sees all their coins at the attendant', given in s[4], repr(s[4]))
check('once a day', 'tomorrow' in run(g, LEFT, ["Today's free coins"])[-1] and coins() == SET['daily-coins'])
# every machine
have = coins()
go(g, 0, 700)
check('a machine is out of reach', 'too far' in run(g, E + 'obje901', ['1 coin'], True)[-1] and coins() == have)
for area, m in sorted(M.items()):
    go(g, m['pos'][0], m['pos'][2])
    before = coins()
    s = run(g, E + 'obje%d' % area, ['Stop playing'], True)
    check('machine %d shows the coins you have' % area, 'You have: %d bronze' % before in s[0], repr(s[0]))
    if 1 < m['coin'] <= before:
        run(g, E + 'obje%d' % area, ['Stop playing'], True)      # the coins are needed further on
        continue
    s = run(g, E + 'obje%d' % area, ['1 coin'] + (['Stop playing'] if m['coin'] <= before else []), area != 901)
    if m['coin'] <= before:
        won = int(re.search(r'Won: (\d+)', '\n'.join(s)).group(1))
        check('machine %d takes 1 and pays %d' % (area, won), coins() == before - m['coin'] + won)
        check('machine %d shows what is left' % area, 'You have: %d bronze' % coins() in '\n'.join(s[2:]))
    else:
        check('machine %d wants more coins' % area, "don't have enough" in s[-1] and coins() == before)
go(g, *[M[901]['pos'][i] for i in (0, 2)])
before = coins()
run(g, E + 'obje901', ['What pays?', '2 coins', '3 coins', 'Stop playing'])
run(g, E + 'obje901', [None], True)       # B leaves
check('bad numbers are refused', ask(g, 2, 1, 4) < 0 and ask(g, 2, 1, -5) < 0 and ask(g, 1, 200) == -1 and ask(g, 2, 65, 9) >= -2)
# the close-up (added 2026-12-24): the same machine for a game with the patch
def look(area, buttons):
    global VIEW
    VIEW = CloseUp(buttons)
    s = run(g, E + 'obje%d' % area, [], True)
    v, VIEW = VIEW, None
    return v, s


tidy = lambda t: re.sub(' +', ' ', re.sub('[\uF800-\uF80F]', '', t).replace('\u2002', ' ').replace('\u2003', ' '))
R3 = [r['stops'] if 'stops' in r else r['value'] for r in of('reel')]
before = coins()
v, s = look(901, ['-', 'A', 'B'])
check('close-up: a coin in, then B: nothing is taken', coins() == before and v.log[1:] == [('fever', 0), ('lines', 0x21)] and not s, v.log)
check('close-up: its frames are gone afterwards', SHOWN[3:] == [None] * 4, SHOWN)
for k in range(12):
    n, before, held = 1 + k % 3, coins(), []
    v, s = look(901, ['A'] * n + ['Y', '-', '-', 'B'])
    st = v.stops; grid = [[R3[c][(st[c] + row) % 21] for c in range(3)] for row in (-1, 0, 1)]; L = [(0, 0, 0), (-1, -1, -1), (1, 1, 1), (-1, 0, 1), (1, 0, -1)]
    hit = [i for i, l in enumerate(L[:(0, 1, 3, 5)[n]]) if len({grid[l[c] + 1][c] for c in range(3)}) == 1]
    win = dict(v.log)['win']; won = coins() - before + n
    check('close-up: game %d with %d coins pays %d, reels, lines and coins agree' % (k + 1, n, won), (won > 0) == bool(hit) and win == sum(1 << i | 1 << 5 + i | 1 << 10 + grid[1 + L[i][0]][0] for i in hit), (st, bin(win)))
for name, b in (('lost at once', ['lost']), ('lost with a coin in', ['A', 'lost'])):
    v, s = look(901, b); check('close-up: %s: the camera, the display and the controls come back' % name, coins() >= 0 and SHOWN[3:] == [None] * 4)
go(g, 0, 700); v, s = look(901, ['A']); check('close-up: out of reach, said in words, camera back', 'too far' in s[-1], s)
go(g, *[M[901]['pos'][i] for i in (0, 2)])
ask(g, 2, 80, 1); check('close-up: its words', tidy(SHOWN[3][4]) == 'Slots' and tidy(SHOWN[4][4]).startswith('Slots01\nPlay count (24 hours): ') and 'A Insert coin' in tidy(SHOWN[5][4]) and 'jackpot is' in SHOWN[6][4], SHOWN[3:]); print(SHOWN[3:]); ask(g, 2, 80, 0)
dearest = next(a for a, m in M.items() if m['coin'] == 10000); go(g, *[M[dearest]['pos'][i] for i in (0, 2)]); before = coins(); v, s = look(dearest, ['A', '-', 'B'])
check('close-up: a coin you do not have is not taken', coins() == before and ('lines', 0x21) not in v.log, v.log)
print('left on the stack by each routine', sorted(set(LEFT_ON)), 'the close-up sends no map flags at all')
# the prizes
go(g, 112, -380)
cheap = min(of('prize'), key=lambda r: r['price'])
before = coins()
s = run(g, RIGHT, [cheap['group'], cheap['label'], 'No', cheap['group'], cheap['label'], 'Yes', 'See my Vol Coins', 'Leave'])
check('the player sees the coins left after a prize', sum('You have: %d bronze' % coins() in x for x in s) == 2)
check('a prize costs its price once', coins() == before - cheap['price'], cheap['name'])
time.sleep(4)
a = json.load(open(path, encoding='utf-8'))
c = next(c for c in a['Characters'] if c['Name'] == 'SHOPBOT')
check('the prize is in the saved bag, the coins are saved', any(('%08x' % i['Code']) == cheap['item'].lower() for i in c['Items']) and a['VolCoins'] == coins())
dear = max(of('prize'), key=lambda r: r['price'])
groups = [r for r in of('prize') if r['group'] == dear['group']]
more = ['More'] * (groups.index(dear) // 6)
check('a dear prize is refused', "don't have enough" in run(g, RIGHT, [dear['group']] + more + [dear['label'], 'Yes'], True)[-1])
for r in of('prize'):            # every prize can be reached and chosen
    k = [x for x in of('prize') if x['group'] == r['group']].index(r)
    run(g, RIGHT, [r['group']] + ['More'] * (k // 6) + [r['label'], 'No', 'Leave'], True)
check('all %d prizes are on the lists' % len(of('prize')), True)
# the receptionist and the roulette
go(g, 0, 380)
run(g, RECEPTION, ['How it works', 'Vol Coins', 'Roulette', 'Slots', 'Back', 'See my Vol Coins', 'Play the slots', 'Bronze coins', '1 coin', 'Stop playing', 'Back', 'Leave'])
go(g, 0, 700)
check('no square under you', 'Stand on one' in run(g, FLOOR, [], True)[-1])
for r in of('square'):
    for spot in r['spots']:
        go(g, spot[0], spot[2])
        v = ask(g, 1, 60)
        assert v == r['number'], ('square', r['number'], v)
check('all 42 squares are found under the player', True)


def open_round(least):
    end = time.time() + 90
    while time.time() < end:
        v = ask(g, 1, 62)
        if v >= least: return
        time.sleep(0.5)
    raise SystemExit('no round opened')


open_round(20)
WALK.clear()
red, black, before = [r for r in of('square') if r['number'] in (40, 41)][0], None, coins()
go(g, red['spots'][0][0], red['spots'][0][2])
CHAT.clear()
s = run(g, FLOOR, ['1 bronze'], True)
check('the roulette floor shows the coins you have', 'You have: %d bronze' % before in s[0], repr(s[0]))
print(s[-1])
go(g, 0, 380)
run(g, RECEPTION, ['Play roulette', 'Black (even)', '1 bronze', 'Back', 'Leave'], True)
check('bets are promised, not yet taken', coins() == before)
time.sleep(1.5)
coins()
plain = lambda t: re.sub('[\uF800-\uF80F]', '', t)
rows = [re.sub(' +', ' ', plain(l).replace('\u2002', ' ').replace('\u2003', ' ')) for l in SHOWN[2][4].split('\n')]
check('the bets show at the top right', rows == ['Red \u25CF00\u25CF00\u25CF01', 'Black \u25CF00\u25CF00\u25CF01'] and SHOWN[2][3] == 56, SHOWN[2])
check('the coins there are less by the bets', COUNTER[-1] == before - 2, (COUNTER[-1], before))
last, end = None, time.time() + 70
while time.time() < end and not any('win' in c for c in CHAT):
    ask(g, 1, 62)
    time.sleep(0.5)
print(CHAT)
check('the number was told', any('win' in c for c in CHAT))
n = ask(g, 1, 63)
told = time.time()
walked = [(at, f) for at, f, on, _ in WALK if on and f < 37]
runs = [f for at, f in walked if at < told - SET['roulette-spin'] - 1]
check('the light walks the numbers in order while bets are taken', len(runs) > 5 and all((b - a) % 37 == 1 for a, b in zip(runs, runs[1:])), runs)
fast = [f for at, f in walked if told - SET['roulette-spin'] - 1 < at <= told]
check('then it runs, ever slower, to the number', len(fast) > 90 and all(any(f == (n - k) % 37 for at, f in walked if at > told - 3) for k in range(1, 6)), (n, fast[-12:]))
wins = {r['number'] for r in of('square') if n in r['wins']}
time.sleep(1.2)
coins()
check('the last number stands at the end of the strip, in its colour, and the bets are gone', SHOWN[1] and SHOWN[1][4].endswith((chr(0xF802 if n == 0 else 0xF801 if n % 2 else 0xF80F)) + str(n)) and SHOWN[2] is None, SHOWN)
blink, end = [], time.time() + 2.5
while time.time() < end:
    ask(g, 1, 62)
    blink.append(frozenset(LIT))
    time.sleep(0.1)
check('the number and what it pays blink', frozenset(wins) in blink and frozenset() in blink and set(blink) <= {frozenset(wins), frozenset()}, (n, sorted(map(sorted, set(blink)))))
check('red and black: one of them pays double, 0 takes both', coins() == before - (2 if n == 0 else 0), n)
# the reels against the wins, for as long as the coins last
go(g, *[M[901]['pos'][i] for i in (0, 2)])
lines = [(0, 0, 0), (-1, -1, -1), (1, 1, 1), (-1, 0, 1), (1, 0, -1)]
have, played, news_seen, left = coins(), 0, [0] * 5, 0
while played < 2500 and have >= 3:
    bet = 1 + played % 3
    won, r, news = ask(g, 2, 1, bet), ask(g, 1, 30), ask(g, 1, 31)
    grid = [[r >> 3 * (row * 3 + c) & 7 for c in range(3)] for row in range(3)]
    w = [grid[l[0] + 1][0] for l in lines[:(0, 1, 3, 5)[bet]] if grid[l[0] + 1][0] == grid[l[1] + 1][1] == grid[l[2] + 1][2]]
    fever, left = left > 0, ask(g, 1, 32)
    assert len(w) == (won > 0), (grid, won)
    if won and news != 4: assert won == SYM[w[0]]['pays_fever' if fever else 'pays'], (grid, won, fever)
    assert (news == 1) == bool(w and SYM[w[0]]['fever'] and news != 4) and (news in (2, 3)) == (fever and news not in (1, 4)), (news, fever, w)
    have += won - bet
    played += 1
    news_seen[news] += 1
check('%d games: the reels, wins, fevers and coins all agree' % played, have == coins(), 'news %s, %d coins' % (news_seen, have))
# nothing below the window's third line, in what was shown and in every other text of the casino with its numbers and names at their longest
# (only the texts those windows hold: speech and lists are drawn elsewhere)
check('no window hides a line', not HIDDEN, HIDDEN)
own = set()
for n, (code, links) in SCRIPT.items():
    if n in areas or n in (RECEPTION, LEFT, RIGHT):
        for i in range(len(code) - 1):
            if code[i] == 0x61 and code[i + 1] == 111 and code[i - 2] == 2: own.add(TEXTS[code[i - 1]])
first = [i for i, t in enumerate(TEXTS) if "machines don't answer" in t][0]
own |= set(TEXTS[first:first + 10])
own |= {t for t in TEXTS if t.startswith(('FEVER!', 'Fever:', 'The fever', 'JACKPOT'))}
assert len(own) > 30, len(own)
names = sorted((r['label'] for r in of('symbol')), key=lambda t: -len(t))[0], sorted((r['label'] for r in of('square')), key=lambda t: -len(t))[0]
MOST = [('(You have|Won): $', '99999999'), ('(same as|Jackpot:) $', '9999'), ('', '99')]        # coins, a jackpot or gold, and all the rest (silver, seconds, games)
fill = lambda t: re.sub('[\uF620-\uF62F]', names['pays' in t], re.sub('[\uF600-\uF60F]', lambda m: next(n for k, n in MOST if re.search(k, t[:m.start()])), t))
long = [fill(t) for t in own if len(lines_of(fill(t))) > min(LINES, fill(t).count('\n') + 1)]
check('all %d texts of the casino fit their window and no line breaks, whatever their numbers' % len(own), not long, long)
# out of the casino: the counter goes
COUNTER.clear()
q = packet(2, 0x1F, 52)
q[0x2C:0x34] = struct.pack('<II', 1, 0)
g.sendall(q)
until(g, '021B')
load(g)
end = time.time() + 4
g.settimeout(1)
while time.time() < end and not COUNTER:
    try: note(recv_packet(g))
    except socket.timeout: pass
check('the display is hidden on the way out', COUNTER and COUNTER[0] is None and SHOWN == [None] * BOXES, (COUNTER, SHOWN))
print('casino ok')
