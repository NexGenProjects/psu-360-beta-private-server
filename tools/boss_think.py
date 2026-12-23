"""Write a boss's think table into sheets/boss_moves.json and its motion lists into sheets/boss_motions.json (dev tool, never shipped).
The beta's offline server (TBossParmDragonServer, 823B6060 / 823B5630) reads the same file: a form record (+0/+4/+8 motion lists of the head, body and
tail, +0x10 the move groups, +0x14.. their counts, +0x18 the group count), each group a list of 0x14-byte moves: +4 f1, +8 f2 (the move's length in
seconds), +0xC condition count, +0xD type (the action's step), +0xE target rule, +0x10..+0x12 motion list per part (1-based, 255 none), conditions
8 bytes {f32 value, u8 kind, u8 sense}. The server picks from group n after a move of type n (kind 5 report), group 0 after the entrance.
Added 2026-12-23 (Zoal Goug): each move's +0xF (point, the arena point of target rule 16), the air motion lists (form +0xC, counted at +0x17; step 15's
"body" number picks one, 823B4CA0) as boss_motions part 3, and a sheets/dragon_forms.json row: the group after the entrance (form +0x1C), the arena
(root +0: centre x z, two sizes, ground points {x, z}, air points {x, y, z}, their counts at +0x18 / +0x19) and step 10's wait and count (form +0x19 /
+0x1A). A boss with a dragon_forms row is run as TBossDragonServerBase runs it (server/Servers/BossFight.Dragon.cs); one without keeps a random move.
usage: python -I tools/boss_think.py <boss id> <Think*.ynr> <its position in the archive, hex> [the boss's S2C move command, 1109 when left out]"""
import json, os, struct, sys

BOSS, SRC, BASE = sys.argv[1], sys.argv[2], int(sys.argv[3], 16)
COMMAND = sys.argv[4] if len(sys.argv) > 4 else '1109'
SHEETS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets')
d = open(SRC, 'rb').read()
E = '<' if SRC.endswith('.unr') else '>'       # a .unr is Portable 2 Infinity's own table: the same layout, little-endian (added 2026-12-23)
u32 = lambda o: struct.unpack(E + 'I', d[o:o + 4])[0]
f32 = lambda o: round(struct.unpack(E + 'f', d[o:o + 4])[0], 3)
P = lambda p: p - BASE
root = u32(8)
form = P(u32(root + 4))     # root: +0 the arena points, +4 the form record
parts = [P(u32(form + 4 * i)) for i in range(3)]
counts = list(d[form + 0x14:form + 0x17])
motions = []
parts.append(P(u32(form + 0xC)))       # the air lists (added 2026-12-23)
counts.append(d[form + 0x17])
for pi, name in enumerate(('head', 'body', 'tail', 'air')):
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
        moves.append({'id': '%s-g%d-%d' % (BOSS, g, k + 1), 'boss': BOSS, 'group': g, 'order': k + 1, 'type': d[e + 0xD], 'target': d[e + 0xE], 'point': d[e + 0xF],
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
write('boss_motions.json', "Each boss's motion lists per part (0 head, 1 body, 2 tail, 3 the air attacks of step 15, sent as part 1: added 2026-12-23), from its Think*.ynr: steps [start second, motion number]. A move names one list per part; the offline server (823B5630) merges them by time into the action's 10 slots {time, part, motion}.",
      ['id', 'boss', 'part', 'index', 'steps'], motions)
arena = P(u32(root))
ground, air = P(u32(arena + 0x10)), P(u32(arena + 0x14))
write('dragon_forms.json', "How a dragon boss's server runs it (TBossDragonServerBase and its classes), from its Think*.ynr (tools/boss_think.py, added 2026-12-23): command = the S2C packet of its moves (823B5A08 De Ragan 1109, 823B64D8 Zoal Goug 110D, the same body), first_group = the boss_moves group after the entrance (form +0x1C), arena = [centre x, centre z, size x, size z], ground_points [x, z] and air_points [x, y, z] = the places target rules 7-17 choose from (ground for the steps on the ground, air for steps 11, 12, 13 and 15; both count from 0), enrage_wait and enrage_count = step 10's (form +0x19, +0x1A). A boss with a row here gets the first move of its group whose conditions pass and whose target rule finds one; a boss without one gets a random move of the group (BossFight.Next).",
      ['id', 'boss', 'command', 'first_group', 'arena', 'ground_points', 'air_points', 'enrage_wait', 'enrage_count', 'source'],
      [{'id': BOSS + '-form', 'boss': BOSS, 'command': COMMAND, 'first_group': d[form + 0x1C], 'arena': [f32(arena + 4 * i) for i in range(4)],
        'ground_points': [[f32(ground + 8 * i), f32(ground + 8 * i + 4)] for i in range(d[arena + 0x18])],
        'air_points': [[f32(air + 12 * i + 4 * k) for k in range(3)] for i in range(d[arena + 0x19])],
        'enrage_wait': d[form + 0x19], 'enrage_count': d[form + 0x1A], 'source': os.path.basename(SRC)}])
print(len(moves), 'moves,', len(motions), 'motion lists')
