"""Write a boss's think table into sheets/boss_moves.json and its motion lists into sheets/boss_motions.json (dev tool, never shipped).
The beta's offline server (TBossParmDragonServer, 823B6060 / 823B5630) reads the same file: a form record (+0/+4/+8 motion lists of the head, body and
tail, +0x10 the move groups, +0x14.. their counts, +0x18 the group count), each group a list of 0x14-byte moves: +4 f1, +8 f2 (the move's length in
seconds), +0xC condition count, +0xD type (the action's step), +0xE target rule, +0x10..+0x12 motion list per part (1-based, 255 none), conditions
8 bytes {f32 value, u8 kind, u8 sense}. The server picks from group n after a move of type n (kind 5 report), group 0 after the entrance.
usage: python -I tools/boss_think.py <boss id> <Think*.ynr> <its position in the archive, hex>"""
import json, os, struct, sys

BOSS, SRC, BASE = sys.argv[1], sys.argv[2], int(sys.argv[3], 16)
SHEETS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets')
d = open(SRC, 'rb').read()
u32 = lambda o: struct.unpack('>I', d[o:o + 4])[0]
f32 = lambda o: round(struct.unpack('>f', d[o:o + 4])[0], 3)
P = lambda p: p - BASE
root = u32(8)
form = P(u32(root + 4))     # root: +0 the arena points, +4 the form record
parts = [P(u32(form + 4 * i)) for i in range(3)]
counts = list(d[form + 0x14:form + 0x17])
motions = []
for pi, name in enumerate(('head', 'body', 'tail')):
    for k in range(counts[pi]):
        o = parts[pi] + 8 * k
        lp, n = P(u32(o)), d[o + 4]
        motions.append({'id': '%s-%s-%d' % (BOSS, name, k + 1), 'boss': BOSS, 'part': pi, 'index': k + 1,
                        'steps': [[f32(lp + 8 * j), d[lp + 8 * j + 4]] for j in range(n)]})
moves = []
rules, groups = P(u32(form + 0x10)), d[form + 0x18]
for g in range(groups):
    lp, n = P(u32(rules + 8 * g)), d[rules + 8 * g + 4]
    for k in range(n):
        e = lp + 0x14 * k
        cp, nc = P(u32(e)), d[e + 0xC]
        moves.append({'id': '%s-g%d-%d' % (BOSS, g, k + 1), 'boss': BOSS, 'group': g, 'order': k + 1, 'type': d[e + 0xD], 'target': d[e + 0xE],
                      'f1': f32(e + 4), 'seconds': f32(e + 8), 'head': d[e + 0x10], 'body': d[e + 0x11], 'tail': d[e + 0x12], 'flag': d[e + 0x13],
                      'conditions': [[f32(cp + 8 * j), d[cp + 8 * j + 4], d[cp + 8 * j + 5]] for j in range(nc)]})


def write(name, about, columns, rows):
    p = os.path.join(SHEETS, name)
    old = json.load(open(p, encoding='utf-8'))['rows'] if os.path.exists(p) else []
    rows = [r for r in old if r['boss'] != BOSS] + rows
    with open(p, 'w', encoding='utf-8', newline='\n') as f:
        json.dump({'sheet': name[:-5], 'about': about, 'columns': columns, 'rows': rows}, f, indent=1)
        f.write('\n')


write('boss_moves.json', "Each boss's moves, from its Think*.ynr in the player's game (tools/boss_think.py). The server picks the next move from group n after the boss reports finishing a move of type n (group 0 after its entrance) and sends it as a 1109 action of kind 5, step = type, +4 f1, +8 seconds, with the motions of its head/body/tail lists (boss_motions, 255 = none). conditions [value, kind, sense] are the offline server's tests (823B5DE0); the server checks only distance kinds 1-3 so far.",
      ['id', 'boss', 'group', 'order', 'type', 'target', 'f1', 'seconds', 'head', 'body', 'tail', 'flag', 'conditions'], moves)
write('boss_motions.json', "Each boss's motion lists per part (0 head, 1 body, 2 tail), from its Think*.ynr: steps [start second, motion number]. A move names one list per part; the offline server (823B5630) merges them by time into the action's 10 slots {time, part, motion}.",
      ['id', 'boss', 'part', 'index', 'steps'], motions)
print(len(moves), 'moves,', len(motions), 'motion lists')
