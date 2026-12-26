"""SOLVER.md out of all.pkl. added 2026-12-25"""
import pickle,sys,collections,re; sys.path[:0]=['E:/psu-work/psuteam']; from live import L
R=pickle.load(open('all.pkl','rb')); C={m['_id']:m['counter'] for m in L['Missions']}; S=collections.defaultdict(list); [S[P['status']].append(n) for n,P in R.items()]; w=[]; out=w.append
N={4:'scenery',5:'floor switches',6:'fog/sound areas',9:'event spots',10:'walls',17:'fence posts',20:'doors',22:'terminals',31:'keys',51:'scan spots',53:'signs',64:'radar marks'}
def reason(x): return re.sub(r'EVENT\.','',x)
out('''# The solver over all missions (2026-12-25; made by sets/all.py and solver_md.py from the missions as dumped in live.json)

Each mission was planned with Sega's own objects and flags and played on paper, block by block, on the map's own floor and walls: what opens what, in Sega's order, alone, and once more for somebody who comes in late, falls and starts again at the entrance, or comes back from the next block.
**%d missions, %d with a quest file of Sega's. Ready: %d. Ready with locks left open or out: %d. Not ready: %d. Nothing to bring: %d. Changed by hand: %d. No original: %d.**

All %d planned lists were also loaded into the server at once: every mission loads, and the server's own check for locks nobody can open had nothing to say.
19 of them (the pilot's five, 14 others) were played through by the bot on a database copy; the rest are proved on paper only. Nothing was seen in the game.

What "on paper" leaves out: steps a player can't climb though the floor joins, gaps under about 10 units, boxes and scenery that stand in the way, how far an enemy can be hit. Doors are taken as 120 wide, invisible walls as wide as their number says: were the number only the half, Sega's own fights and boxes would be out of reach in 34 missions as Sega made them (walls.py); the pilot's five are fine either way.
A fight in an ordinary mission that lets something out must be beaten; the mission clears when all fights of its last block are down, so fights there that wait for a box or switch must be let out first.
'''%(len(R),len(R)-len(S['no original']),len(S['ready']),len(S['ready, open locks']),len(S['not ready']),len(S['nothing to bring']),len(S['changed by hand']),len(S['no original']),len(S['ready'])+len(S['ready, open locks'])))
K=collections.Counter(); ex=collections.defaultdict(set)
for n,P in R.items():
    for b,f,x in P['open']: k=re.sub(r'\((EVENT|cw|vw|lw).*?\)','',re.sub(r'b\d+-(fight|box|warp|boss)-?\d*|\(-?\d+, -?\d+\)','',x)).split(':')[0].strip(); K[k]+=1; ex[k].add(n)
    for b,x in P['left']: K['left out: door, wall or fence that would shut the players in or out']+=1; ex['left out: door, wall or fence that would shut the players in or out'].add(n)
out('## Why locks stay open or are left out\n\n| reason | locks | missions |\n|---|---|---|'); [out('| %s | %d | %d |'%(k,v,len(ex[k]))) for k,v in K.most_common()]
out('\n"can\'t be reached": Sega\'s way there leads over something our mission does not have yet (mostly a flower, core, trap, or a script that moves the player), or our blocks start elsewhere.\n')
out('## Ready with open locks\n\n| counter | mission | what is open or left out |\n|---|---|---|')
for n in sorted(S['ready, open locks'],key=lambda n:(C[n],n)): P=R[n]; q=['block %d: flag %d on from the start (%s)'%(b,f,reason(x)) for b,f,x in P['open']]+['block %d: left out %s'%x for x in P['left']]; out('| %s | %s | %s%s |'%(C[n],n,'; '.join(q[:6]),'; and %d more'%(len(q)-6) if len(q)>6 else ''))
for s,t in(('not ready','Not ready'),('changed by hand','Changed by hand: stays as it is'),('nothing to bring',"Nothing to bring (only bosses' rooms or no locks)"),('no original','No quest file of Sega\'s to go by')):
    out('\n## %s (%d)\n'%(t,len(S[s]))); [out('- %s (%s)%s'%(n,C[n],': '+'; '.join('block %s: %s'%x for x in (R[n]['why'] if s=='not ready' else R[n]['hand']))[:300] if s in('not ready','changed by hand') else '')) for n in sorted(S[s],key=lambda n:(C[n],n))]
out('\n## Ready (%d)\n\n| counter | missions |\n|---|---|'%len(S['ready'])); by=collections.defaultdict(list); [by[C[n]].append(n) for n in S['ready']]; [out('| %s | %s |'%(c,', '.join(sorted(l)))) for c,l in sorted(by.items())]
tot=collections.Counter(o[1] for P in R.values() if P['status'][:5]=='ready' for s in P['set'] for o in s['objects']); out('\nObjects in all lists: '+', '.join('%d %s'%(v,N[k]) for k,v in tot.most_common())+'.')
NT=collections.Counter(); NM=collections.defaultdict(set)
for n,P in R.items():
    for b,x in P['notes']: k=re.sub(r'b\d+-[a-z]+-?\d*|\(-?\d+, -?\d+\)|\[.*?\]|\d+','#',x); k=re.sub(r'\(.*?\)','',k)[:110]; NT[k]+=1; NM[k].add(n)
out('\n## Notes of the planner (what differs from Sega\'s, # = a number or name)\n\n| note | times | missions |\n|---|---|---|'); [out('| %s | %d | %d |'%(k,v,len(NM[k]))) for k,v in NT.most_common(32)]
open('SOLVER.md','w',encoding='utf-8').write('\n'.join(w)+'\n'); print(len(w),'lines')
