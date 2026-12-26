"""runs a tool on live.json held in memory, no database: dry.py <tool.py> args..."""
import sys,json,copy,runpy; sys.path.insert(0,'E:/psu-work/psuteam/repo-data/tools'); sys.dont_write_bytecode=True
import mission_drops as D
S=json.load(open('E:/PSU backups/psuteam-scratch/live.json',encoding='utf-8'))
class M:
    def __init__(s,*a): pass
    def c(s,db,c): return S.setdefault('PSU'+db[db.rindex('-'):],{}).setdefault(c,[])
    def find(s,db,c,f=None): return copy.deepcopy(s.c(db,c))
    def collections(s,db): return {k for k,v in S['PSU'+db[db.rindex('-'):]].items() if v}
    def insert(s,db,c,d): s.c(db,c).extend(copy.deepcopy(d))
    def delete(s,db,c,ids): x=s.c(db,c); ids=set(ids); x[:]=[r for r in x if r['_id'] not in ids]
    def set(s,db,c,i,f): next(r for r in s.c(db,c) if r['_id']==i).update(f)
    def cmd(s,db,d):
        d=dict(d); u=d['updates'][0]; r=next(r for r in s.c(db,d['update']) if r['_id']==u['q']['_id']); r.update(copy.deepcopy(u['u'].get('$set',{}))); [r.pop(k,None) for k in u['u'].get('$unset',{})]
D.Mongo=M; sys.argv=sys.argv[1:]; runpy.run_path(sys.argv[0],run_name='__main__')
