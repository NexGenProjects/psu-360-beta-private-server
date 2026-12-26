import sys,json,copy,runpy,glob,os; sys.path.insert(0,'E:/psu-work/psuteam/repo-data/tools'); sys.dont_write_bytecode=True
exec(open('E:/psu-work/psuteam/data/dry.py',encoding='utf-8').read().split("D.Mongo=M")[0]); D.Mongo=M; J0=copy.deepcopy(S); T=sys.argv[1]
full=lambda S:{d:{c:r for c,r in x.items() if r} for d,x in S.items()}
def run(*a):
    sys.argv=[T,*a]
    try: runpy.run_path(T,run_name='__main__')
    except SystemExit as e: print('exit',e)
run('go','PSUCopyDry'); f=max(glob.glob('E:/PSU backups/*PSUCopyDry*.json'),key=os.path.getmtime); one=copy.deepcopy(S); run('go','PSUCopyDry'); print('second go changes nothing:',full(S)==full(one)); run('undo',f); print('undo gives back everything:',full(S)==full(J0)); os.remove(f)
