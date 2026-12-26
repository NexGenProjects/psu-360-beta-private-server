"""both plans of every mission (the whole list, and the traps alone) on paper -> traps/all.pkl {mission: {'whole','traps'}}. added 2026-12-25"""
import sys,os,pickle,collections,concurrent.futures as cf; sys.dont_write_bytecode=True
HERE=os.path.dirname(os.path.dirname(os.path.abspath(__file__))); sys.path[:0]=[HERE,'E:/psu-work/psuteam']; OUT='E:/psu-work/psuteam/traps/'
import set_plan as PL
from live import L,BOX
def rows(n): return {'mission':PL.Q.MISS[n],'Blocks':L[n+' - Blocks'],'Enemies':L.get(n+' - Enemies',[]),'Doors':L.get(n+' - Doors',[]),'Boxes':BOX.get(n,[])}
def one(n):
    try:
        P=PL.plan(n,rows(n)); P['blocks']={b:{k:v for k,v in x.items() if k in('sega','open','start')} for b,x in P['blocks'].items()}; P['solved']={b:{'done':r['done'],'never':[t.name for t in r['never']],'shut':r['shut'],'ways':r['ways']} for b,r in P['solved'].items()}
        return n,{'whole':P,'traps':PL.traps(n,rows(n))}
    except Exception as e:
        import traceback; x={'status':'ERROR','why':[(0,traceback.format_exc()[-900:])],'open':[],'left':[],'notes':[],'hand':[],'set':[],'changes':[]}; return n,{'whole':x,'traps':x}
if __name__=='__main__':
    names=[n for n in PL.Q.scope() if PL.Q.MISS[n].get('enabled')]
    with cf.ProcessPoolExecutor(6) as ex: R=dict(ex.map(one,names,chunksize=3))
    pickle.dump(R,open(OUT+'all.pkl','wb'))
    for k in('whole','traps'): print(k,len(R),collections.Counter(P[k]['status'] for P in R.values()))
    for n,P in R.items():
        if P['whole']['status'] in('ERROR','not ready'): print(P['whole']['status'],n,P['whole']['why'][:3])
