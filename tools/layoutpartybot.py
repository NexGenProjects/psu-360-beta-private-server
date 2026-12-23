"""The roll of a mission's random layouts (added 2026-12-23): two fake players of one party must get the same enemy file, then <n> new players start the
mission alone and the layouts they get are counted against the chances. Leave PSU_TEST_LAYOUT unset. Uses tools/partybot.py's party and packets, up to
where both are in the mission. Dev tool, never shipped.
usage: python -I tools/layoutpartybot.py <account json holding a character> <PSU_TEST_MISSIONS file> <mission> [n, 40 by default]"""
import base64, collections, json, os, socket, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nbl                      # noqa: E402
FILE, NAME, N = sys.argv[2], sys.argv[3], int(sys.argv[4]) if len(sys.argv) > 4 else 40
sys.argv = sys.argv[:4]          # layoutbot's fourth is a rank
text = lambda f: open(os.path.join(HERE, f), encoding='utf-8').read()
bot = text('layoutbot.py')
exec(bot[bot.index('SRC, FILE, NAME'):bot.index('def recv_exact')])      # the test file, the mission, QUEST
exec(bot[bot.index('def enemies_in'):bot.index('def hit(')])           # enemies_in, wanted
mission_quest = QUEST
moved = {c['counter']: c.get('moved_to') for c in rows_of('counters')}
number = mission['counter'] if moved.get(mission['counter']) is None else moved[mission['counter']]
door = next(d for d in rows_of('doors') if d['counter'] == number)
lobby = next(z for z in rows_of('zones') if z['id'] == door['place'])
party_bot = text('partybot.py')
party_bot = party_bot[:party_bot.index("print('A walked in and B")]
for a_, b_ in (('QUEST = 1000000', 'QUEST = mission_quest'), ("'<HHHI', 3, 4, 6, 0)", "'<HHHI', lobby['zone'], lobby['map'], door['entry'], number)")):
    assert a_ in party_bot, a_
    party_bot = party_bot.replace(a_, b_)
sys.argv = sys.argv[:2]
zones = collections.defaultdict(list)       # socket -> the 020Fs it got
source = party_bot.replace('def cmd(p):', 'def cmd(p):', 1)
at = source.index('def until(')
source = source[:at] + '''_plain = recv_packet


def recv_packet(s):
    p = _plain(s)
    if cmd(p) == '020F':
        zones[s].append(bytes(p))
    return p


''' + source[at:]
exec(source)
name = lambda p: next((k for k in [0] + sorted({r['layout'] for r in part_layouts}) if wanted(1, k) == enemies_in(p)[1]), None)
doc = json.load(open(FILE, encoding='utf-8'))
part = lambda p: doc['lists'][NAME + ' - ' + p]
part_layouts = part('Layouts')
got = [name(zones[g][-1]) for g in (a, b)]
print('the party: A plays layout r%s, B r%s' % tuple(got))
if got[0] is None or got[0] != got[1]:
    raise SystemExit('the party is split over two layouts')
count = collections.Counter()
for i in range(N):
    g, _ = login('feedfacecafe%04x' % (0x1000 + i), 'ROLL%d' % i)
    to_counter(g)
    q = packet(0xC, 1, 48)
    q[0x2C:0x30] = struct.pack('<I', QUEST)
    g.sendall(q)
    until(g, '0C02')
    walk_in(g)
    count[name(zones[g][-1])] += 1
    g.close()
print('%d runs alone: %s' % (N, ', '.join('r%s %d' % x for x in sorted(count.items(), key=str))))
print('chances of r1..: %s, the rest r0' % [r['weights'].get('C') for r in sorted(part_layouts, key=lambda r: r['layout'])])
if None in count or len(count) < 2:
    raise SystemExit('the layouts were not rolled')
print('PASS')
