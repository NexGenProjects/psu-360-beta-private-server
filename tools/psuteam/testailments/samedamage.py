"""Every damage number a player's weapons do to six creatures (added 2026-12-26), to compare two servers' prints. usage: samedamage.py <account> <host> <rows file> any. Hits on a creature whose stats are
lowered are left out; the only dice in a hit are missed or not and critical or not, so each weapon has one plain and one critical number for each creature."""
import os, sys
s_ = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'playerailbot.py'), encoding='utf-8').read(); s_ = s_.replace('os.path.abspath(__file__)', repr(os.path.abspath(__file__)))
s_ = s_.replace("21 if a in ('Rafoie', 'Megid') else 1", '30')      # at their top level: none gets better on the way
exec(compile(s_[:s_.index("if MODE == 'noplayers':")], 'playerailbot', 'exec'))
for what, art in (('staff', 'Foie'), ('saber', None), ('sleep', None), ('gun', None), ('gun', 'Burning Hit'), ('staff', 'Megid')):
    hold(A, what, art)
    for foe in FOE:
        plain, crit = set(), set()
        for k in range(120 if art != 'Megid' else 40):
            if what == 'staff' and k % 25 == 0: cast(A)
            d, st, word, left = blow(A, FOE[foe], A.id, A.ids[what])
            if d and left and not word & 0x7C000: (crit if st & 0x400000 else plain).add(d)
        C.drain(.02); print(what, art, foe, 'plain', sorted(plain), 'critical', sorted(crit))
print('done')
