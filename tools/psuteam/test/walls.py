"""the plans of all.pkl with invisible walls twice as big: which would no longer work. added 2026-12-25"""
import sys,concurrent.futures as cf,importlib.util; sys.dont_write_bytecode=True
sp=importlib.util.spec_from_file_location('try_','E:/psu-work/psuteam/sets/try.py'); U=importlib.util.module_from_spec(sp); sp.loader.exec_module(U)
import set_plan as PL
def one(n):
    PL.SV.WALL=.5; P=PL.plan(n,U.rows(n)); out=[]
    for b,x in P['blocks'].items():
        PL.SV.WALL=.5; a=PL.SV.solve(x['block']); PL.SV.WALL=1.; q=PL.SV.solve(x['block'])
        k=lambda r:{i for i,(ok,w,f) in r['ways'].items() if not ok or not r['late'][i]}|{t.name for t in r['never']}
        if k(q)-k(a): out.append((b,sorted(k(q)-k(a))[:4]))
    return n,P['status'],out
if __name__=='__main__':
    N=[n for n in U.Q.scope() if n in PL.MAP]; 
    with cf.ProcessPoolExecutor(6) as ex: R=[r for r in ex.map(one,N,chunksize=3) if r[2]]
    print(len(R),'missions'); [print(r) for r in R]
