"""the team's check.py on live-after.json, its output into this folder"""
import sys,json; sys.path[:0]=['E:/psu-work/psuteam']; sys.dont_write_bytecode=True; sys.modules.pop('live',None)
import types; m=types.ModuleType('live'); D=json.load(open('E:/PSU backups/psuteam-scratch/data/live-after.json',encoding='utf-8')); m.L,m.BOX,m.DROP=D['PSU-Missions'],D['PSU-Boxes'],D['PSU-Drops']; sys.modules['live']=m
s=open('E:/psu-work/psuteam/check.py',encoding='utf-8').read().replace("B+'out/check.json'","'E:/PSU backups/psuteam-scratch/data/check-after.json'").replace("B+'CHECK.md'","'E:/PSU backups/psuteam-scratch/data/CHECK-after.md'"); exec(compile(s,'check','exec'))
import collections; F0=json.load(open('E:/psu-work/psuteam/out/check.json',encoding='utf-8'))['findings']; a,b=(collections.Counter(f['kind'] for f in x) for x in(F0,F))
for k in sorted(set(a)|set(b)):
    if a[k]!=b[k]: print(k,a[k],'->',b[k])
print([ (f['mission'],f['what']) for f in F if f['kind'] in('box drops nothing','waves come all at once')])
c=collections.Counter(f['mission'] for f in F if f['kind']=="Sega's own start settings missing"); print(c); print([(f['mission'],f['what']) for f in F if f['kind']=='other number of enemies'][:40])
