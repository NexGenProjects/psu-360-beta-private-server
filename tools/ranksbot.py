"""Clad 6's (Infinity) missions with the PSP's own ranks (sheets/infinity_ranks.json; added 2026-12-25). Dev tool, never shipped.
list: at the control room's counter it opens every menu as the game does and reads each rank's own file (NNNN.nbl text.bin): an (Infinity) mission is C, B, A, S and the infinity
sign from the top, every other mission keeps S2 and the order it had; levels as on the disc.
play: plays one mission through (tools/roomplaybot.py, whose settings it needs), falling down once on the way when <falls> is 1, and reads the end the game is told (0C09): the disc's lines,
rating, type points and Meseta, the labels in the mission's file, and the Meseta in the bag.
usage: python tools/ranksbot.py <account json> <host> list | play "<mission>" [rank] [falls]"""
import json, math, os, re, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
read = lambda f: open(os.path.join(HERE, f), encoding='utf-8').read()
RANKS = json.load(open(os.path.join(HERE, '..', 'sheets', 'infinity_ranks.json'), encoding='utf-8'))
WANT = {r['mission']: r for r in RANKS['rows']}
LETTERS, LETTER = ['C', 'B', 'A', 'S', 'S2'], RANKS['letter']
what, args = sys.argv[3], sys.argv[4:]


def files(b):
    head, count, body = struct.unpack('>III', b[8:20])
    at, out = (head + 0x7FF) & ~0x7FF, {}
    for i in range(count):
        e = 0x30 + i * 0x60
        a, z = struct.unpack('>II', b[e + 0x30:e + 0x38])
        out[b[e + 0x10:e + 0x30].split(b'\0')[0].decode()] = b[at + a:at + a + z]
    return out


def lines(t):
    at, n = 12, (struct.unpack('<I', t[12:16])[0] - 12) // 4
    return [t[struct.unpack('<I', t[at + 4 * i:at + 4 * i + 4])[0]:].decode('utf-16-le', 'ignore').split('\0')[0] for i in range(n)]


if what == 'list':
    sys.argv = [sys.argv[0], sys.argv[1], sys.argv[2]]
    part = read('controlroombot.py').split("back = struct.pack('<3f', *DOOR['back'])")[0].replace('os.path.abspath(__file__)', repr(os.path.join(HERE, 'x')))
    exec(part)
    press_pad(next(r for r in PADS if r['id'] == 'clad-6-pad-control-room'))
    step(DOOR['pos'][0] - 10, 0.1, DOOR['pos'][2] - 15)
    seen, packs = {}, [open_counter()]
    groups_of(packs[0][1])
    packs += [ask_list(h) for h in [h for h in menus if more[h]]]
    for options, pack in packs:
        got, f, n = groups_of(pack), files(pack), 0
        for name, quests in got:
            rows_ = []
            for q in quests:
                x = files(f['%04d.nbl' % n]); n += 1
                t = lines(x['text.bin']); root = struct.unpack('>I', x['quest.ynr'][8:12])[0]
                rows_.append((q, t[0], t[2], struct.unpack('>I', x['quest.ynr'][root + 0x58:root + 0x5C])[0]))
            seen[name] = rows_
    mine = [m for m in seen if m in WANT]
    print('  ', len(seen), 'missions in the counter,', len(mine), 'of them (Infinity)')
    check('every (Infinity) mission of the sheet is there', set(mine) == set(WANT), sorted(set(WANT) - set(mine)))
    signs = ['C', 'B', 'A', 'S', LETTER] if RANKS['on'] else LETTERS
    order = signs if RANKS['on'] and RANKS['c_first'] else signs[::-1]
    for m in mine:
        r = WANT[m]
        check(m + ': ' + ' '.join(order) + ' from the top', [t for _, t, _, _ in seen[m]] == [m + ' ' + s for s in order], [t for _, t, _, _ in seen[m]])
        for q, t, needs, reward in seen[m]:
            i = signs.index(t.rsplit(' ', 1)[1])
            check('%s: quest, levels and Meseta as on the disc' % t, q == seen[m][order.index(signs[0])][0] + i and needs == 'Creatures: LV%d+\n' % min(200, r['enemy_levels'][i]) + ('Required: LV%d+' % r['levels'][i] if r['levels'][i] else 'No level requirement')
                  and (reward == r['meseta'][i][3] or not (RANKS['on'] and RANKS['rating'])), (q, needs, reward))
    for m in seen:
        if m not in WANT:
            have = [t.rsplit(' ', 1)[1] for _, t, _, _ in seen[m]]
            check(m + ' keeps its own ranks, the hardest on top', have == [s for s in LETTERS[::-1] if s in have], have)
            print('  ', m, have)
    print('  ', next((t for _, t, _, _ in seen['Undersea Ruins (Infinity)']), None), '...', [t for _, t, _, _ in seen['Undersea Ruins (Infinity)']][-1])
    print('PASS' if not bad else 'FAIL', bad[:8], len(bad))
    sys.exit(bool(bad))

NAME, RANK, FALLS = args[0], args[1] if len(args) > 1 else 'C', int(args[2]) if len(args) > 2 else 0
sys.argv = [sys.argv[0], sys.argv[1], sys.argv[2], NAME]
part = read('roomplaybot.py').replace('os.path.abspath(__file__)', repr(os.path.join(HERE, 'x')))
part = part[part.index('import json, os'):]
part = part.replace("QUEST = M['quest']", "QUEST = M['quest'] + %d" % LETTERS.index(RANK)).replace('sys.exit(bool(bad))', '')
part = part.replace("    quiet(0.3)\n    for turn in range(60):", "    if bi == 0 and FALLS: fall(0x400 + at[0] + 1)\n    quiet(0.3)\n    for turn in range(60):")


def fall(enemy):
    """The first creature hits the player until they are down (hit() of layoutbot.py the other way round)."""
    q = packet(0xE, 0, 136)
    q[0x2C:0x30] = struct.pack('<I', 1)
    q[0x38 + 0xC:0x38 + 0x18] = struct.pack('<III', enemy, 0, 0)
    q[0x38 + 0x2C:0x38 + 0x38] = struct.pack('<fff', 160, 0, 1000)
    for n in range(4000):
        g.sendall(q)
        if struct.unpack('<I', until(g, '0E07')[0x64:0x68])[0] & 0x20000:
            print('  down after', n + 1, 'hits')
            return
    raise SystemExit('the player would not go down')


exec(part)
end = [p for p in seen if cmd(p) == '0C09']
check('one end', len(end) == 1, len(end))
b = end[-1][0x34:]
rating, share, count, party, own = b[0], b[1], b[2], *struct.unpack('<II', b[4:12])
rows_ = [(b[0xC + i * 16],) + struct.unpack('<III', b[0x10 + i * 16:0x1C + i * 16]) for i in range(count)]
flags, meseta, points = struct.unpack('<I', b[0x624:0x628])[0], struct.unpack('<I', b[0x8C:0x90])[0], struct.unpack('<H', b[0x5F6:0x5F8])[0]
label = next(lines(f['text_result.bin']) for f in (files(p[p.find(b'NMLB'):]) for p in seen if cmd(p) == '020E') if 'text_result.bin' in f)
print('  the end:', 'CBAS'[rating], own, 'of', party, 'x %d%%' % share, 'lines', rows_, 'type points', points, 'Meseta', meseta, 'flags', hex(flags))
print('  labels:', label)
w = WANT.get(NAME)
if w and RANKS['on'] and RANKS['rating']:
    k = LETTERS.index(RANK)
    check('the labels are the disc\'s', label[2:] == [l['label'] for l in w['lines']], label)
    for l, (mode, of, done, got) in zip(w['lines'], rows_):
        check('%s %d points' % (l['label'], got), got == max(l['least'], min(l['most'], l['most'] - (of - done) * l['each'])) and mode == {'time': 0, 'defeated': 2, 'incapacitated': 3}[l['kind']], (mode, of, done, got))
    r = next((j for j in range(3) if own <= w['bands'][j]), 3)
    check('rated %s' % 'CBAS'[r], rating == r and own == party * share // 100, (rating, own, party))
    check('%d type points and %d Meseta' % (w['points'][k][r], w['meseta'][k][r]), points == w['points'][k][r] and meseta == w['meseta'][k][r] and flags == (0x15 if meseta else 0x11))
else:
    check('an ordinary end: no Meseta, the server\'s own labels', meseta == 0 and flags == 0x11 and label[2] == 'Number of defeated creatures', (meseta, hex(flags), label))
print('PASS' if not bad else 'FAIL', bad)
sys.exit(bool(bad))
