"""the plan and the solver over every mission. added 2026-12-25"""
import sys,importlib.util,time,pickle,concurrent.futures as cf
sys.dont_write_bytecode=True
sp=importlib.util.spec_from_file_location('try_','E:/psu-work/psuteam/sets/try.py'); T=importlib.util.module_from_spec(sp); sp.loader.exec_module(T)
def one(n):
    try:
        P=T.plan(n,T.rows(n)); P['blocks']={b:{k:v for k,v in x.items() if k in('sega','open','start')} for b,x in P['blocks'].items()}; P['solved']={b:{'done':r['done'],'never':[t.name for t in r['never']],'shut':r['shut'],'ways':r['ways']} for b,r in P['solved'].items()}; return n,P
    except Exception as e:
        import traceback; return n,{'status':'ERROR','why':[(0,traceback.format_exc()[-600:])],'open':[],'notes':[],'hand':[],'set':[],'changes':[]}
if __name__=='__main__':
    with cf.ProcessPoolExecutor(6) as ex: R=dict(ex.map(one,T.Q.scope(),chunksize=3))
    pickle.dump(R,open('E:/psu-work/psuteam/sets/all.pkl','wb')); c=T.collections.Counter(P['status'] for P in R.values()); print(len(R),c)
    for n,P in R.items():
        if P['status'] in('ERROR','not ready'): print(P['status'],n,P['why'][:3])
