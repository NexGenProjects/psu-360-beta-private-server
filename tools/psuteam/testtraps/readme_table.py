"""the tables of traps/README.md out of all.pkl. added 2026-12-25"""
import pickle,struct,collections,sys; sys.path[:0]=['E:/psu-work/psuteam']; from live import L
N=pickle.load(open('E:/psu-work/psuteam/traps/all.pkl','rb')); C={m['_id']:m['counter'] for m in L['Missions']}; H=lambda p,a:struct.unpack_from('>H',p,a)[0]
KIND={0:'hidden bursts',1:'small mines',2:'big mines',3:'sticking bombs',4:'containers',5:'containers',6:'rockets',7:'rockets',8:'rockets',9:'rockets',10:'balls',11:'balls',12:'balls',13:'fangs',14:'fangs',15:'fangs',16:'hammers',17:'hammers',18:'other bursts (model 18)',19:'buoys (model 19)',20:'bursts of the arena (model 20)',21:'model 21'}
def kinds(P):
    c=collections.OrderedDict()
    for s in P['set']:
        for o in s['objects']:
            p=bytes.fromhex(o[8]); t=o[1]
            if t==43: k,v='turrets',H(p,0xA)
            elif t==44: k,v=KIND.get(H(p,0),'model %d'%H(p,0)),H(p,0x18)
            elif t==39: k,v='bad ground',p[2]
            elif t==49: k,v='checkpoint later',None
            else: continue
            c.setdefault(k,[]).append((v,s['block'],p[6] if t==44 else 0))
    f=lambda k,l:'%d %s'%(len(l),k)+(' (%s%%%s)'%((lambda a,b:str(a) if a==b else '%d-%d'%(a,b))(min(x[0] for x in l),max(x[0] for x in l)),', goggles' if all(x[2] for x in l) else ', some goggles' if any(x[2] for x in l) else '') if l[0][0] is not None else '')
    return ', '.join(f(k,l) for k,l in c.items()),sorted({x[1] for l in c.values() for x in l})
G=collections.defaultdict(list)
for n,Q in N.items():
    T,W=Q['traps'],Q['whole']; a=T['status']=='ready'; P=T if a else W
    k,b=kinds(P)
    if not k: continue
    G[C[n],k,','.join(map(str,b)),'alone' if a else 'whole list'].append(n)
def short(l):
    l=sorted(l); out=[]
    while l:
        x=l.pop(0); base=x.split(' (')[0]; r=[y for y in l if y.startswith(base)]; [l.remove(y) for y in r]; out.append(x+''.join(', '+y[len(base):].strip() for y in r))
    return '; '.join(out)
print('| counter | mission | what is new | blocks | comes |\n|---|---|---|---|---|')
for (c,k,b,m),l in sorted(G.items(),key=lambda x:(x[0][0],min(x[1]))): print('| %s | %s | %s | %s | %s |'%(c,short(l),k,b,m))
R=pickle.load(open('E:/psu-work/psuteam/traps/out.pkl','rb')); A=collections.Counter((r[1],r[0]) for r in R if r[5] in(70,71)); print('\n70/71:',sum(A.values()),'in',len(A),'missions:',', '.join('%s (%d)'%(n,v) for (c,n),v in sorted(A.items())))
