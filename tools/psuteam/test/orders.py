"""mission_sets.py and package B's two tools in either order, and back again: the copy must end as it began. added 2026-12-25"""
import sys,subprocess,json,re; sys.path[:0]=['E:/psu-work/psuteam/repo-sets/tools']
from mission_drops import Mongo
mg=Mongo('127.0.0.1',49709); F=['Annihilation','Evacuation','Fight for Food (Network)','Fight for Food 2','Fight for Food 3']; DB='PSUCopyPsutC4'
MS='E:/psu-work/psuteam/repo-sets/tools/psuteam/mission_sets.py'; W='E:/psu-work/psuteam/repo-data/tools/psuteam/set_waves_all.py'; X='E:/psu-work/psuteam/repo-data/tools/psuteam/fill_box_drops.py'
def run(*a):
    r=subprocess.run([sys.executable,'-B','-X','utf8',*a],capture_output=True,text=True,encoding='utf-8'); m=re.search(r'old values: (\S.*\.json)',r.stdout); print('  ',a[0].rsplit('/',1)[1],a[1],'|',(r.stdout.strip().splitlines() or [''])[-1][:170],r.stderr.strip()[-200:]); return m and m[1]
def state(): return {d+'/'+c:sorted((json.dumps(r,sort_keys=True,default=str) for r in mg.find(DB+d,c))) for d in('-Missions','-Boxes','-Drops') for c in sorted(mg.collections(DB+d)) if mg.find(DB+d,c)}
subprocess.run([sys.executable,'copydb.py',DB,*F]); a=state()
for order in((('S',),('W',),('X',)),(('X',),('W',),('S',))):
    print(order); u=[]
    for (t,) in order: u.append((t,run(MS,'go','--counter','320','--base',DB) if t=='S' else run(W if t=='W' else X,'go',DB)))
    mid=state(); run(MS,'check','--counter','320','--base',DB)
    for t,f in reversed(u):
        if f: run({'S':MS,'W':W,'X':X}[t],'undo',f)
    print('   as at the start:',state()==a); last=mid if order[0]==('S',) else last; 
    if order[0]!=('S',): print('   both orders give the same:',mid==last)
# undo of the first while the later ones stay
f=run(MS,'go','--counter','320','--base',DB); mg.set(DB+'-Missions','Annihilation - Enemies','b1-fight-1',{'waitsFlag':61}); run(MS,'undo',f); mg.set(DB+'-Missions','Annihilation - Enemies','b1-fight-1',{'waitsFlag':60}); run(MS,'undo',f); print('   as at the start:',state()==a)
subprocess.run([sys.executable,'copydb.py',DB,'drop'])
