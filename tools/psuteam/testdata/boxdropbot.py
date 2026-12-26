"""A fake player breaks every box of a mission on a server that reads a database copy: which boxes give something, and is it in the rank's own list for the box's table and type. (PSU team, added 2026-12-25)
usage: boxdropbot.py <account> <database base name> <mission[;mission]> [rank]"""
import sys,subprocess,collections
if ';' in sys.argv[3]: sys.exit(max([subprocess.call([sys.executable,'-X','utf8','-B',__file__]+sys.argv[1:3]+[n]+sys.argv[4:]) for n in sys.argv[3].split(';')]))
T='E:/psu-work/psuteam/repo-data/tools/'; sys.path.insert(0,T); from mission_drops import Mongo,drop_list
mg=Mongo('127.0.0.1',49709); DB,NAME=sys.argv[2:4]; RANK=sys.argv[4] if len(sys.argv)>4 else 'C'
import json as _j; F='E:/PSU backups/psuteam-scratch/data/one-%s.json'%''.join(c for c in NAME if c.isalnum())
_j.dump({'lists':{'Missions':[m for m in mg.find(DB+'-Missions','Missions') if m['_id']==NAME],**{NAME+' - '+p:mg.find(DB+'-Missions',NAME+' - '+p) for p in('Blocks','Enemies','Layouts','Doors')}},'boxes':{}},open(F,'w'),default=str)
BX=mg.find(DB+'-Boxes',NAME); LIST=collections.defaultdict(dict)
for r in mg.find(DB+'-Drops',drop_list(NAME,RANK)):
    if r.get('kind')=='box': LIST[(r['table'],r['boxType'])][r['item'].lower()]=(r['name'],r['percent'])
s=open(T+'layoutbot.py',encoding='utf-8').read(); s=s[s.index("sys.path.insert(0,"):].replace('os.path.abspath(__file__)',"T+'x'"); a,b=s.index('SRC, FILE'),s.index('\nHOST = '); s=s[:a]+"SRC, FILE, NAME = sys.argv[1], F, NAME; RANK = RANK"+s[b:].replace("HOST = sys.argv[5] if len(sys.argv) > 5 else '127.0.0.1'","HOST='127.0.0.1'")
s=s[:s.index('last = max(e[')].replace("    return struct.unpack('<I', until(g, '0E07')[0x64:0x68])[0]","    return struct.unpack('<I', until(g, '0E07')[0x64:0x68])[0]")
exec(compile('import base64, json, os, socket, struct, subprocess, sys, time\n'+s,'bot','exec'))
R=collections.defaultdict(lambda:[0,0,collections.Counter()]); bad=[]; broken=0
for n in range(1,len(blocks)+1):
    got=enter(n,None if n==1 else 0); at=0; here=[x for x in BX if x['block']==n]
    for w in got:
        c=sum(k for v in w for _,k in v); m=max(sum(k for _,k in v) for v in w); at+=30 if (c if len(w)>1 else m)>9 else 10
    quiet(.3)
    for x in here: R[(x['dropTable'],x['dropType'])][0]+=1
    for i in range(len(here)):
        del seen[:]
        for _ in range(12):
            if hit(0x400+at+i)&0x20000: broken+=1; break
        else: continue
        quiet(.12)
        for p in seen:
            if cmd(p)!='0A02': continue
            code=p[0x74+4:0x74+8].hex(); X=struct.unpack('<fff',p[0x94:0xA0]); y=min(here,key=lambda y:(y['x']-X[0])**2+(y['z']-X[2])**2); k=(y['dropTable'],y['dropType'])
            R[k][1]+=1; nm=LIST[k].get(code); R[k][2][nm[0] if nm else '? '+code]+=1
            if not nm: bad.append((k,code,round(((y['x']-X[0])**2+(y['z']-X[2])**2)**.5)))
print(('FAIL ' if bad else 'PASS ')+NAME,RANK,len(BX),'boxes,',broken,'broken'); [print('   %d/%d: %d boxes, %d gave: %s'%(*k,v[0],v[1],dict(v[2]))) for k,v in sorted(R.items())]; print('   not in the list:',bad[:5]) if bad else None
