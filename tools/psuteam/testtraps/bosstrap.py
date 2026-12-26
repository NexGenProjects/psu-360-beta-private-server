"""Turrets in a boss's arena, with the boss made: the boss answers to the numbers 400 to 41F (bosses.json hit_ids), the turrets have numbers of their own among them. A hit on a turret is the turret's, never the boss's;
a turret's shot takes its percent and one from too far away nothing; at the boss's fall they are gone. usage: bosstrap.py <database base> <mission> [rank]   (added 2026-12-25)"""
import sys; sys.argv=[sys.argv[0],'solo']+sys.argv[1:]; src=open('E:/psu-work/psuteam/repo/tools/psuteam/testtraps/trapset.py',encoding='utf-8').read(); exec(compile(src[:src.index("if MODE=='solo':\n    s=Player('TRAPSET'")],'trapset','exec'))
s=Player('BOSSTRAP',X); s.lid=0; s.full=(1,99999); s.beaten={}; s.to_counter(); s.start(); last=len(BLOCKS)
for n in range(1,last+1): s.arrive(n,None if n==1 else 0)
T_=[o for o in s.O if o['t']==43]; gate=next(o for o in s.O if o['t']==35); print('  block',last,'boss gate number %X'%gate['h'],'turrets',['%X'%o['h'] for o in T_]); right(s)
q=s.packet(0x11,5,0x60); struct.pack_into('<III',q,0x2C,0,gate['i'],gate['h']); s.send(q); s.look(.6)
free_=next(h for h in range(0x400,0x420) if h not in {o['h'] for o in T_}); b0=strike(s,s.lid,free_)[0]; ok(b0[0]==1 and b0[2]>100,'the boss has no health:',b0)
o=T_[0]; s.go(o['pos']); answers(s,o,'turret'); hurts(s,o,'turret %X'%o['h']); r=[strike(s,s.lid,o['h'],o['pos'])[0] for _ in range(3)]; ok([bool(x[3]&0x20000) for x in r]==[False,False,True] and [x[1] for x in r]==[1,1,1],'a turret among the boss\'s numbers:',r)
r=strike(s,s.lid,o['h'],o['pos'])[0]; b1=strike(s,s.lid,free_)[0]; ok(b1[2]==b0[2]-b1[1],'the boss lost what the turret took:',b0,b1,'last',r)
o=T_[1]; f=next(f for f in lst(o['p'],0x30)+lst(o['p'],0x60)); flag(s,f); s.go(o['pos']); ok(strike(s,o['h'],s.lid)[0][0]==0,'the boss is down, but a turret still shoots'); print('PASS' if not bad else 'FAIL',NAME,dict(COUNT_)); os.remove(FILE); sys.exit(bad>0)
