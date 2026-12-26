import sys; sys.dont_write_bytecode=True; sys.path[:0]=['E:/psu-work/psuteam/repo-sets/tools/psuteam']
from set_plan import *
from live import L,BOX
def rows(n): return {'mission':Q.MISS[n],'Blocks':L[n+' - Blocks'],'Enemies':L.get(n+' - Enemies',[]),'Doors':L.get(n+' - Doors',[]),'Boxes':BOX.get(n,[])}
if __name__=='__main__':
    for n in (sys.argv[1:] or [n for n in Q.scope() if Q.MISS[n]['counter']==320]):
        P=plan(n,rows(n)); print('=====',n,P['status'],P['why'],'hand',P['hand'],'open',P['open'])
        for b,x in P['notes']: print('   note',b,x)
        for b,r in P['solved'].items():
            print('  block',b,'start flags',P['blocks'][b]['start'],'objects',collections.Counter(o[1] for o in P['blocks'][b]['objects']))
            for i,x in enumerate(r['done']): print('     ',i+1,'; '.join(x))
            print('      never',[t.name for t in r['never']],'ways',r['ways'],'shut',r['shut'],'back',r['back'])
        for c in P['changes']: print('   ',c[0],c[1],{k:v for k,v in c[2].items()} if c[3] is not None and c[0]!='Missions' else '','->',c[3] if c[3] else 'OUT')
