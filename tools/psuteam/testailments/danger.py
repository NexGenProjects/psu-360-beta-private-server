"""What the ailments of creatures' attacks add for a player of the creatures' level at each rank (added 2026-12-26). usage: danger.py [how many]. blow: the creature's highest throw without a critical
(testenemyhits/danger.py); ticks: all of them until the ailment is over by itself, as share of full health; chance: the table's base less the type's STA (every creature has luck 100)."""
import os, sys, json; HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE + '/../testenemyhits'); top = int(sys.argv[1]) if len(sys.argv) > 1 else 8; sys.argv = sys.argv[:1]
import danger as D
AL = D.J('ailments')['rows']; ROW = {int(r['bit'], 16): r for r in AL}; TICK = (1, 2, 4); STOP = (0x20, 0x40, 0x80); JOBS = ('Hunter', 'Ranger', 'Force', 'Protranser')
def ticks(r): s, e, a = r[:3]; return max(0, -(-s // e) - 1) * a
def sta(level, job): p, c = D.P[(0, 0, level)], D.C[(job, min(20, 1 + level // 6))]; return p['stats'][4] * c['stat_rates'][4] // 100
if __name__ == '__main__':
    for bit in TICK + STOP: print('%-8s' % ROW[bit]['id'], '  '.join('row %d: %d s%s, base %d' % (i, r[0], ', %d ticks %d%%' % (ticks(r) // r[2], ticks(r)) if bit in TICK else ', awake after %d blows' % r[4], r[3]) for i, r in enumerate(ROW[bit]['levels'])))
    for name, level, percent in D.RANKS:
        for job in (0, 2):
            keep = D.player; D.player = lambda l, j=0, c=None: keep(l, job); hp, dfp, mst, blows = D.blows(level, percent); D.player = keep; out = []; seen = set()
            for new, old, crit, who, kind, n, flags, x in blows:
                f, w, lv = D.T[kind]['attacks'][n].split()[:3]; w = int(w, 16); lv = int(lv)
                if not int(f, 16) & 0x2000 or w not in TICK or lv > 4 or (kind, n) in seen or not new: continue
                seen.add((kind, n)); r = ROW[w]['levels'][lv]; out.append((100 * new // hp + ticks(r), 100 * new // hp, ticks(r), 100 if int(f, 16) & 0x8000 else max(0, r[3] - sta(level, job)), who, n, ROW[w]['id']))
            deadly = [o for o in out if o[0] >= 100]; new_ = [o for o in deadly if o[1] < 100]
            print('\n%s level %d %s, full health %d: %d attacks that burn, poison or infect; blow and ticks together 100%% or more: %d, of these the blow alone below 100%%: %d (ticks never take the last point)' % (name, level, JOBS[job], hp, len(out), len(deadly), len(new_)))
            for o in sorted(out, reverse=True)[:top]: print('   %3d%% = blow %3d%% + ticks %2d%%, chance %2d%%  %s #%d %s' % (o[0], o[1], o[2], o[3], o[4], o[5], o[6]))
    print('\nattacks that stop a player, by chance on a Hunter or Force (STA 20):')
    for bit in STOP:
        c = {}
        for r in D.A['rows']:
            for n, a in enumerate(r['attacks']):
                f, w, lv = a.split()[:3]
                if int(f, 16) & 0x2000 and int(w, 16) == bit and int(lv) < 5: q = ROW[bit]['levels'][int(lv)]; c.setdefault((q[0], 100 if int(f, 16) & 0x8000 else q[3] - 20), []).append('%s #%d' % (r['name'], n))
        for (s, ch), who in sorted(c.items(), key=lambda x: -x[0][0] * x[0][1]): print('   %-7s %2d s, %3d%%: %d attacks, %s' % (ROW[bit]['id'], s, ch, len(who), ', '.join(who[:6])))
