"""Braver (job 15) through the game's own machine code (added 2026-12-26), in the small PowerPC interpreter (tools/psuteam/testtypewindow/ppc.py): the
equip check, the lines its name and description are read at, the numbers its level table gives. No server, no game.
usage: new_class_test.py [DATA folder with tools/new_class.py go done: its ga_ItemParam is read too]"""
import json, os, struct, sys
if len(sys.argv) > 1:
    os.environ['PSU_DATA'] = os.path.abspath(sys.argv[1])
HERE = os.path.dirname(os.path.abspath(__file__))
sys.argv = sys.argv[:1]
sys.path[:0] = [HERE, os.path.join(HERE, 'psuteam', 'testtypewindow')]
import gen, ppc
T = os.path.join(HERE, 'level_patch_test.py')      # its machine: the program, the levels rows, the level file with every type's rates (without its own tests)
source = open(T, encoding='utf-8').read()
L = {'__name__': 'machine', '__file__': T}
exec(compile(source[:source.index('def block(')], T, 'exec'), L)
sheet = lambda n: json.load(open(os.path.join(HERE, '..', 'sheets', n), encoding='utf-8'))
check, wrong = L['check'], L['bad']
plain = L['Cpu'].step


def step(s, i):      # what that machine lacks: the subtractions with a carry the equip check ends with
    op, x, D, A, B = i >> 26, i >> 1 & 1023, i >> 21 & 31, i >> 16 & 31, i >> 11 & 31
    if op == 31 and x in (8, 136):
        t = (~s.r[A] & ppc.M64) + s.r[B] + (1 if x == 8 else s.ca)
    elif op == 8:
        t = (~s.r[A] & ppc.M64) + (ppc.sx(i, 16) & ppc.M64) + 1
    else:
        return plain(s, i)
    s.r[D], s.ca = t & ppc.M64, t >> 64
    if i & 1 and op == 31:
        s.cmp(0, ppc.sx(s.r[D], 32), 0)
    s.pc += 4


L['Cpu'].step = step
JOB, HUNTER = 15, 0
c = L['machine']()
for r in gen.patch_rows():
    if r['id'].startswith('classes-'):
        b = bytes.fromhex(r['value']) if r['type'] == 'bytes' else struct.pack('>I', int(r['value'], 16))
        m, o = c.at(int(r['address'], 16)); m[o:o + len(b)] = b

# the name's line (8238F198, the party list) and the description's (the cave the window's pane calls with r31 = the type)
for job in range(17):
    check('8238F198 name line of type %d' % job, c.call(0x8238F198, 0, job) & 0xFFFFFFFF, 37 + job if job < 16 else 37)
for job in range(16):
    c.r[31] = job; c.call(0x8270D1E0)
    check('description line of type %d' % job, c.r[5] & 0xFFFFFFFF, (57 if job < 10 else 69) + job)

# may it be equipped? 823E24E0(master, {item code, character, stats, details, line, unit}): 0 yes, -3 'Cannot equip: Type'
ranks = c.alloc(16 * 25, 0)
wr = sheet('weapon_ranks.json')
rows = {r['job']: r['aoti_ranks' if wr['class_rules'] == 'aoti' else 'ranks'] for r in wr['rows']}
for job in range(16):
    for f in range(25):
        c.wr(ranks + job * 25 + f, rows[job][f], 1)
master = c.alloc(0x200, 0)
c.wr(master + 0x78, ranks, 4)
stats = c.alloc(0x18, 0)
for i in range(4, 12):
    c.wr(stats + i * 2, 9999, 2)

work = c.brk


def may(code, job, race=0, sex=0, mask=None):
    d = bytearray.fromhex(details[code])
    for o in range(4, 0x12, 2):      # the server's bytes are little-endian; the game turns the numbers round as they arrive (+0xE of a weapon: bytes)
        if not (code[:2] == '01' and o == 0xE):
            d[o:o + 2] = d[o:o + 2][::-1]
    if mask is not None:
        struct.pack_into('>H', d, 0xE if code[:2] == '02' else 0xC, mask)
    if code[:2] == '02':
        d[4:6] = b'\0\0'      # no stat needed: only the type counts here
    c.brk = work
    who, item, det, args = c.alloc(0x114, 0), c.alloc(4, 0), c.alloc(0x18, 0), c.alloc(0x20, 0)
    c.wr(who + 0x40, race, 1); c.wr(who + 0x41, sex, 1); c.wr(who + 0x42, job, 1)
    c.wr(item, int(code, 16), 4)
    for i, x in enumerate(d):
        c.wr(det + i, x, 1)
    for i, v in enumerate((item, who, stats, det, 0, 1)):
        c.wr(args + i * 4, v, 4)
    return ppc.sx(c.call(0x823E24E0, master, args), 32)


details = {r['item']: r['detail'] for r in sheet('item_details.json')['rows']}
taken, weapons = 0, [k for k in details if k.startswith('01')]
for code in weapons:
    for mask in (None, 0xFFFF):      # as they are, and even with the type's bit set
        got = {may(code, JOB, race, sex, mask) for race in range(4) for sex in range(2)}
        check('Braver may hold %s (mask %s)' % (code, mask), 0 in got, False)
    taken += any(may(code, j, race, sex) == 0 for j in range(15) for race in range(4) for sex in range(2))
check('the check itself lets other types hold weapons', taken > len(weapons) * 0.9, True)
lines = [k for k in details if k.startswith('02')]
for code in lines:
    mask = int.from_bytes(bytes.fromhex(details[code])[0xE:0x10], 'little')
    check('Braver wears line shield %s as every type can' % code, may(code, JOB, mask=0xFFFF if mask == 0x7FFF else None), 0 if mask == 0x7FFF else -3)

# the numbers: the game works them out from its level file as the sheets have them
stat = sheet('class_levels.json')['rows']
for job in (HUNTER, JOB):
    for cl in (1, 10, 11, 30):
        row = next(r for r in stat if r['job'] == job and r['class_level'] == cl)
        for race in range(4):
            base, out = c.alloc(0x18, 0), c.alloc(0x18, 0)
            for i, v in enumerate((0, 0, 1000, 0)):
                c.wr(base + i * 2, v, 2)
            for i in range(8):
                c.wr(base + 8 + i * 2, 100 * (i + 1), 2)
            c.call(0x823DE670, out, base, race, job, cl)
            check('hp of job %d type level %d race %d' % (job, cl, race), c.rd(out + 4, 2), 1000 * row['hp_rate'] * row['race_rates'][race] // 10000)
            check('stats of job %d type level %d race %d' % (job, cl, race), [c.rd(out + 8 + i * 2, 2) for i in range(8)], [100 * (i + 1) * row['stat_rates'][i] * row['race_rates'][race] // 10000 for i in range(8)])

if 'PSU_DATA' in os.environ:      # the game's own table, which it asks when a line shield is put on (823E2E40)
    import pc_items as P, new_class as N
    files = P.read_nbl(os.path.join(P.DATA, P.PARAM))
    check('no line shield all types can wear lacks the bit', N.shields(files, N.FOR_ALL, N.WITH_IT), 0)
    check('some have it', N.shields(files, N.WITH_IT, N.FOR_ALL) > 0, True)
print('\n'.join(wrong) or 'Braver: %d checks right (%d weapons refused, %d line shields)' % (L['checks'], len(weapons), len(lines)))
sys.exit(1 if wrong else 0)
