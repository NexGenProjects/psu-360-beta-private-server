"""The game's own code reads every synthesis board (added 2026-12-26): is it an item, its rank, and does it find the materials, counts, choices and products sheets/synthesis.json has. Its functions
run in tools/ppc_emu.py on the files of a DATA folder. usage: python -X utf8 tools/aoti_boards_test.py <DATA folder> [<program>]"""
import collections, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import unused_weapons_test as T, aoti_boards as B, pc_items as P      # noqa: E401, E402

files, wrong, kinds = B.read(T.DATA), 0, collections.Counter()
for c, r in T.synthesis.items():
    bad = []; T.recipe(c, bad)
    T.E.wr(T.OUT, bytes(0x40)); T.E.wr(T.OUT + 4, bytes.fromhex(c)); T.E.call(0x823E17D8, T.ITEMS, T.OUT); got, want = T.E.rd(T.OUT + 0x14, 2).hex(), B.rank(files, c)      # as the bag builds it: 823E3180's row at +0x14
    if got != want: bad.append('rank %s, the file has %s' % (got, want))
    kinds[r['table']] += 1; wrong += bool(bad)
    if bad: print('BAD', c, r['board_name'], '; '.join(bad[:6]))
print('%d boards: %s' % (sum(kinds.values()), ', '.join('%d %s' % (n, k) for k, n in kinds.items())))
print('all as they should be' if not wrong else '%d wrong' % wrong); sys.exit(bool(wrong))
