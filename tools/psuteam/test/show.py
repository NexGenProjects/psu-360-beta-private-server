import sys,importlib.util
sp=importlib.util.spec_from_file_location('try_','E:/psu-work/psuteam/sets/try.py'); U=importlib.util.module_from_spec(sp); sp.loader.exec_module(U)
from set_plan import *
import set_solver as SV
for a in sys.argv[1:]:
    n,b=a.rsplit(':',1); b=int(b); P=plan(n,U.rows(n)); r=P['solved'].get(b); bl=P['blocks'][b]; v=MAP[n]
    print('=====',n,b,v['source'],v['blocks'][str(b)],P['status'],P['why'],'open',[x for x in P['open'] if x[0]==b])
    print('  start',[round(x) for x in bl['block']['start']],bl['start'],'never',[t.name for t in r['never']],'done',r['done'])
    for o in bl['objects']:
        if o[1] in(20,17,10,22,31,5,9): 
            f=[ ('%x'%x if x>999 else x) for at,k in LISTS[o[1]] for x in SV.lst(o[4],at,k)]
            print('    ',o[1],[round(x) for x in o[2]],round(o[3][1]),f,o[4][:12].hex())
    print('  fights',[(e['_id'],round(e['x']),round(e['z']),e.get('waitsFlag'),e.get('raisesFlag')) for e in bl['block']['enemies']])
    print('  ways',[(d['_id'],d['kind'],round(d['x']),round(d['z']),d.get('afterFlags'),d.get('_moved'),r['ways'].get(d['_id'])) for d in bl['block']['doors']])
    print('  notes',[x for x in P['notes'] if x[0]==b])
