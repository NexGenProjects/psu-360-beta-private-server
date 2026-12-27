"""The hardest attacks at each rank against a character of the creatures' level, before and after (added 2026-12-26). usage: danger.py [how many]. The sums of Combat.EnemyHit / EnemyHits.Strike:
the creature's highest throw, no critical, no miss; crit: the same with a critical."""
import json,os,sys,struct; H=os.path.dirname(os.path.abspath(__file__))+'/../../../sheets/'; J=lambda n: json.load(open(H+n+'.json',encoding='utf-8'))
E=J('enemies')['rows']; F=J('enemy_forms')['rows']; A=J('enemy_attacks'); T={r['kind']:r for r in A['rows']}; L={r['level']:r for r in J('enemy_levels')['rows']}; P={(r['race'],r['sex'],r['level']):r for r in J('levels')['rows']}
C={(r['job'],r['class_level']):r for r in J('class_levels')['rows']}; LINES=sorted({(struct.unpack_from('<H',bytes.fromhex(r['detail']),6)[0],struct.unpack_from('<H',bytes.fromhex(r['detail']),8)[0]) for r in J('item_details')['rows'] if r['item'][:2]=='02'})
RANKS=[('C',1,100),('C',15,100),('B',25,125),('A',35,150),('S',50,200),('S2',100,250)]; top=int(sys.argv[1]) if len(sys.argv)>1 else 20
def player(level,job=0,cl=None):
    p,c=P[(0,0,level)],C[(job,min(20,1+level//6))]; s=[v*r//100 for v,r in zip(p['stats'],c['stat_rates'])]; line=LINES[min(len(LINES)-1,int(len(LINES)*level/110))]; return p['hp']*c['hp_rate']//100,s[1]+line[0],s[7]+line[1]
def form(row,level): return next((f for f in F if f['row']==row and f['from']<=level<=f['to']),None)
def blows(level,percent):
    hp,dfp,mst=player(level); out=[]
    for e in E:
        f=form(e['row'],level)
        if not f or f['kind'] not in T: continue
        atp=int(L[level]['atp']*e['atp_rate']) if level>1 else e['atp']; tp=int(A['tp'][level-1]*e['atp_rate']*T[f['kind']]['tp_per_atp'])
        for n,a in enumerate(T[f['kind']]['attacks']):
            fl,_,_,x,y,z=a.split(); fl=int(fl,16)
            old=max(0,int((atp-dfp)*.2*percent/100))
            if fl&0x400 or fl&0x1200!=0x1200: new=0
            else:
                tech=fl&12==12; raw=(int(float(z)*tp) if tech else int(float(x)*atp))-(0 if fl&0x10000 else mst if tech else dfp); new=max(0,int(raw*.2*percent/100))
            out.append((new,old,int(new*1.5),e['name'],f['kind'],n,'%05X'%fl,x if not fl&12==12 else 'TP '+z))
    return hp,dfp,mst,out
if __name__=='__main__':
    for r,l,p in RANKS:
        hp,dfp,mst,o=blows(l,p); print('\n%s, creatures and player level %d (HP %d, DFP %d, MST %d), rank damage %d%%'%(r,l,hp,dfp,mst,p)); kill=[b for b in o if b[0]>=hp]; crit=[b for b in o if b[2]>=hp>b[0]]
        n=len([b for b in o if b[0]]); print('  mean of all blows: %.1f%% of health, before %.1f%%; kill from full: %d of %d (with a critical %d more); before %d'%(100*sum(b[0] for b in o if b[0])/max(1,n)/hp,100*sum(b[1] for b in o if b[0])/max(1,n)/hp,len(kill),n,len(crit),len([b for b in o if b[1]>=hp])))
        seen=set()
        for b in sorted(o,reverse=True):
            if (b[4],b[5]) in seen: continue
            seen.add((b[4],b[5])); print('  %4d (%3d%%) before %4d (%3d%%)  %s #%d  %s x%s'%(b[0],100*b[0]//hp,b[1],100*b[1]//hp,b[3],b[5],b[6],b[7]))
            if len(seen)>=top: break
