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


def note(p):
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
        if cmd(a) == '0D04':
            assert len(a) == 72 and a[0x3C:0x44] == p[0x3C:0x44] and a[0x2C:0x3C] == p[0x2C:0x3C], a.hex()
            return struct.unpack('<i', a[0x44:0x48])[0]


def run(s, name, picks, quiet=False):
    """The game's own reading of a routine. picks: what the player chooses, by label (None = B). Returns the windows shown."""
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
            assert not picks, '%s: ended with choices left %s' % (name, picks)
            return shown
        if x == 2: st.append(sg(code[i])); i += 1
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
                shown.append(t)
                if not quiet: print('   |' + t.replace('\n', '\n   |'))
            elif k in (343, 347): assert st.pop() == int(name[-3:]), name
            else: raise SystemExit('%s: syscall %d' % (name, k))
        else: raise SystemExit('%s: word %x' % (name, x))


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
long = [t for t in TEXTS if any(len(l) > 36 for l in t.split('\n')) or t.count('\n') > 8]
check('no window text is too wide or too tall', not long, long)
E = 'EVENT.coli_unit9300_'
RECEPTION, LEFT, RIGHT, FLOOR = E + 'npc002', E + 'npc000', E + 'npc001', E + 'obje920'
M = {m['area']: m for m in of('machine') if m['area']}
coins = lambda: ask(g, 1, 43)

# the attendants
go(g, 0, 700)
check('too far from the attendant', 'too far' in run(g, LEFT, ["Today's free coins"], True)[-1])
go(g, -112, -380)
s = run(g, LEFT, ["Today's free coins", 'See my Vol Coins', 'Leave'])
check('the free coins', coins() == SET['daily-coins'])
check('once a day', 'tomorrow' in run(g, LEFT, ["Today's free coins"])[-1] and coins() == SET['daily-coins'])
# every machine
have = coins()
go(g, 0, 700)
check('a machine is out of reach', 'too far' in run(g, E + 'obje901', ['1 coin'], True)[-1] and coins() == have)
for area, m in sorted(M.items()):
    go(g, m['pos'][0], m['pos'][2])
    before = coins()
    if 1 < m['coin'] <= before:
        run(g, E + 'obje%d' % area, ['Stop playing'], True)      # the coins are needed further on
        continue
    s = run(g, E + 'obje%d' % area, ['1 coin'] + (['Stop playing'] if m['coin'] <= before else []), area != 901)
    if m['coin'] <= before:
        won = int(re.search(r'Won: (\d+)', '\n'.join(s)).group(1))
        check('machine %d takes 1 and pays %d' % (area, won), coins() == before - m['coin'] + won)
    else:
        check('machine %d wants more coins' % area, "don't have enough" in s[-1] and coins() == before)
go(g, *[M[901]['pos'][i] for i in (0, 2)])
before = coins()
run(g, E + 'obje901', ['What pays?', '2 coins', '3 coins', 'Stop playing'])
run(g, E + 'obje901', [None], True)       # B leaves
check('bad numbers are refused', ask(g, 2, 1, 4) < 0 and ask(g, 2, 1, -5) < 0 and ask(g, 1, 200) == -1 and ask(g, 2, 65, 9) >= -2)
# the prizes
go(g, 112, -380)
cheap = min(of('prize'), key=lambda r: r['price'])
before = coins()
s = run(g, RIGHT, [cheap['group'], cheap['label'], 'No', cheap['group'], cheap['label'], 'Yes', 'Leave'])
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
red, black, before = [r for r in of('square') if r['number'] in (40, 41)][0], None, coins()
go(g, red['spots'][0][0], red['spots'][0][2])
CHAT.clear()
print(run(g, FLOOR, ['1 bronze'], True)[-1])
go(g, 0, 380)
run(g, RECEPTION, ['Play roulette', 'Black (even)', '1 bronze', 'Back', 'Leave'], True)
check('bets are promised, not yet taken', coins() == before)
last, end = None, time.time() + 70
while time.time() < end and not any('win' in c for c in CHAT):
    ask(g, 1, 62)
    time.sleep(0.5)
print(CHAT)
check('the number was told', any('win' in c for c in CHAT))
n = ask(g, 1, 63)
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
print('casino ok')
