"""Every object of the story plays in server/Data/StoryScripts.gz beside the same object in Sega's own quest file, turned to the 360's order by types.json (added 2026-12-25).
usage: check_story_plays.py [file.gz] | go     go: puts the bytes a converter once swapped back (listed in SWAPPED). KEPT = changed on purpose, with the reason; anything else is an error (exit 1)."""
import sys,json,gzip,collections; sys.path.insert(0,'E:/psu-work/psuteam')
from segalib import *
import os; GZ=os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)),'../../server/Data/StoryScripts.gz'))
SWAPPED={('valley1-801',10):'e:00>01 f:01>00'}
KEPT={('hive2-trial',9):'flags 31-35 are 131-135 here (ours shows the boxes on 32); the fifth way back closes on flag 10',('hive2-trial',10):'goes when flag 10 is on: the server has no step number of the mission',
      ('festa1-4803',31):"waits for flag 54, which nothing in this block raises: the key is out from the start",('desert2-lab',20):"opens on 20, the end of the terminal scene's talk (0.6.416), not on 51"}
def twins(q,mp,t):
    out=[]
    for k,b in load('pc%d'%q)['blocks'].items():
        if int(k.split(',')[1])==mp: out+=[(o['pos'],be(t,o['raw'],'pc')) for l in b['layouts'].values() for o in l['objects'] if o['type']==t]
    return out
def main():
    a=sys.argv[1:]; go='go' in a; gz=next((x for x in a if x.endswith('.gz')),GZ); D=json.loads(gzip.open(gz,'rb').read()); memo={}; C=collections.Counter(); bad=0; fixed=0
    for s in D['scenes']:
        for o in s['objects']:
            t=o[1]
            if t not in(4,5,6,9,10,12,17,20,22,31,33,43,51,64): continue
            q=bytes.fromhex(o[8]); k=(s['quest'],s['map'],t)
            if k not in memo: memo[k]=twins(*k)
            c=[x[1][:len(q)] for x in memo[k] if all(abs(u-v)<.06 for u,v in zip(x[0],o[2:5]))]
            if not c: C['not in the file']+=1; print('!! not in the file',s['id'],t,o[2:5]); bad+=1; continue
            if q in c: C["Sega's own"]+=1; continue
            b=min(c,key=lambda b:sum(u!=v for u,v in zip(q,b))); d=' '.join('%x:%02x>%02x'%(i,b[i],q[i]) for i in range(len(q)) if q[i]!=b[i])
            if SWAPPED.get((s['id'],t))==d: C['swapped']+=1; print('swapped',s['id'],t,o[2:5],d); o[8]=b.hex(); fixed+=1; bad+=not go
            elif (s['id'],t) in KEPT: C['changed on purpose']+=1
            else: bad+=1; print('!!',s['id'],t,o[2:5],d)
    print(dict(C))
    if go and fixed: open(gz,'wb').write(gzip.compress(json.dumps(D,ensure_ascii=False,separators=(',',':')).encode(),9,mtime=0)); print(fixed,'put right, written',gz)
    sys.exit(1 if bad else 0)
if __name__=='__main__': main()
