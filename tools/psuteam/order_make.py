"""Works out block_order.json for tools/psuteam/block_order.py: the order Sega's quests have for our missions whose blocks stood in another one, and the places they lack (PSU team, added 2026-12-25).
usage: order_make.py <missions as they are now: {'PSU-Missions': {list: rows}, ...}> [<the same after set_waves_all, fill_box_drops and set_pads_all ran over the result> <and after mission_drops.py --saved for the four missions with new fights>]
Only what SPEC says is by hand, each with its reason; doors, starts, fights and boxes come from Sega's quest files (the cache) through the importers' own builder (pspi_missions.mission_blocks)."""
import sys,os,json,struct,re,collections,math
sys.dont_write_bytecode=True; HERE=os.path.dirname(os.path.abspath(__file__)); sys.path[:0]=[HERE,os.path.dirname(HERE)]
import segalib as Q, set_geometry as SG, pspi_missions as P, full360_missions as FM
OUT=os.path.join(HERE,'block_order.json')
# a block: our old number, or Sega's 'zone,map' for a new one, then what isn't plain from Sega's doors:
#   entry  the start's number in Sega's file ('keep': as it is); way: door <number of Sega's door>, or 'keep' (where it is today), or pos; after: the fight it comes out with ('boss'); flags: Sega's flags it waits for;
#   at: the place of one of Sega's entries, spot: (object type, which of them), beside: some steps from there;
#   pads: (spot, where to and which way one looks, look) where Sega's script carries the player over (the ceiling that falls in Story 1: part 1: EVENT.coli_unit1102_obje001, player.set_pos);
#   goesOn: frames until the game moves on by itself, as Sega's script does; back: (Sega's door, entry of the block before) where Sega's own way back runs through a place that is left out
N=lambda old,**k:dict(k,old=old)
SPEC={
"The Dark Satellite":[N(1,entry='keep'),N(3),N(4,way='keep'),N(2,entry=0,way='keep')],
"Story 1: part 1":[N(1,entry='keep'),N(2,way='keep'),N(7,entry=0),N(6,pads=[((-946,0,-159),(745,5,-160,-90),3)]),N(5),N(4),N(3),N(8,way=dict(door=1))],
"Rescue the Maiden 4":[N(1,entry='keep',way=dict(after='b1-fight-1',goesOn=210)),N(3,entry=0,way='keep')],
"Karen's Rescue 3":[N(1,entry='keep'),N(3,way=dict(door=1)),N(2,entry=0,way=dict(door=1))],
"Rescue Karen":[N(1,entry='keep'),N(2),N(3),N(4,way=dict(door=1),back=(0,1)),N(8,entry=0,way='keep')],
"In the Ruins 5":[N(1,entry='keep'),N(5,way='keep')],
"Divination Escort 3":[N(1,entry='keep'),N(3),N(4,way=dict(door=1))],
"Defend the Gates":[N(1,entry='keep'),N(3,way=dict(beside=(644,-1265),flags=[63]))],
"Defend the Gates 3":[N(1,entry='keep'),N(3,way=dict(door=1)),N(4,way=dict(door=1,flags=[66]))],
"Story 12: part 3":[N(1,entry='keep',way='keep'),N(4,entry=0,way='keep'),N(3,entry=0,way='keep')],
"Desert's End 1":[N(2,entry=0),N(1),N(3,way='keep')],
"Desert's End 2":[N(2,entry=0),N(1,way=dict(spot=(9,1))),N(3,entry=1,way=dict(door=0)),N(4,entry=1,way=dict(door=2,flags=[100])),N('4,501',entry=0,boss='gate-desert-goliath-free-3')],
"HIVE Clean-up 2":[N(2,entry=0,way=dict(door=0,flags=[102,103,104,105])),N(3,entry=0,way=dict(after='b3-fight-1',goesOn=115)),N('3,701',entry=0,boss='dulk-fakis-1')],
"Price of Genocide 1":[N(3,entry=0),N(1),N(2,way=dict(at=1,flags=[100]))],
"Illuminus Ambition 1":[N(1,entry='keep',way='keep'),N(2,entry='keep',way='keep'),N(3,entry='keep'),N(4,way='keep'),N(7,entry=0,way='keep'),N(6,entry=21,way=dict(door=0)),N(5,entry=1,way=dict(door=0,flags=[100])),N(8,entry='keep',way='keep')],
"Illuminus Ambition 2":[N(1,entry='keep',way=dict(door=1)),N(2,entry='keep',way='keep'),N(3,entry='keep'),N(4,way=dict(door=1,flags=[56]))],
"Meadow Purify":[N(1,entry=0),N('1,102'),N('1,103',way=dict(door=1))],
"In the Ruins":[N(1,entry='keep'),N('1,102',way=dict(door=1))],
"Search for Lou":[N(1,entry=0),N('1,104',way=dict(door=1,flags=[160]))],
"Guardian's Calling":[N(1,entry='keep'),N('1,103'),N('1,105',way=dict(door=1))],
"The Mask 1":[N(1,entry=0,way=dict(door=1)),N(2,entry='keep',way=dict(after='b2-fight-1',goesOn=200)),N('5,110',entry=0,boss='gate-moonlight-beast-2-4')],
"Protect the Festa 2":[N(1,entry='keep'),N(2,way=dict(door=1,flags=[100])),N('5,300',entry=0,boss='gate-grove-of-fanatics-2-4')],
}
RENUMBERED={0:160}      # Sega's flag 0 can't be named in our lists; set_plan.py gives it its first free number, this one
slug=lambda n:re.sub('-+','-',''.join(c if c.isalnum() else '-' for c in n.lower())).strip('-')
r4=lambda v:round(float(v),4); turn=lambda f:r4(((f+180)%360)-180)
def ends(s,k):
    """Sega's doors {number: (spot, facing)} and entries {number: (spot, facing)} of a block"""
    D,E={},{}
    for t,c,pos,rot,p,raw in Q.objs(s,k):
        if t==27: D[struct.unpack_from('>H',p)[0]]=(pos,rot[1])
        if t==26: b=bytes.fromhex(raw['raw']); E[b[0]]=(pos,rot[1])
    return D,E
def quest(s):
    """the quest as the importers read it"""
    if s.startswith('full'): return next(q for q in json.load(open('E:/psu-work/full360/quests360.json',encoding='utf-8'))['quests'] if q['id']==s[4:])
def make(S):
    M={m['_id']:m for m in S['PSU-Missions']['Missions']}; bosses={r['id']:r for r in json.load(open(os.path.join(HERE,'..','..','sheets','bosses.json'),encoding='utf-8'))['rows']}; out={}
    for n,spec in SPEC.items():
        v=Q.MAP[n]; s=v['source']; sl=slug(n); rows=lambda x:S['PSU-Missions'].get(n+' - '+x,[]); B={b['block']:b for b in rows('Blocks')}; O={x['_id']:x for x in rows('Doors')}; F={x['_id']:x for x in rows('Enemies')}; X=S['PSU-Boxes'].get(n,[]); warps=Q.load(s)['warps']
        key=[v['blocks'][str(b['old'])]['sega'] if isinstance(b['old'],int) else b['old'] for b in spec]; assert set(B)==set(map(int,v['blocks'])),n
        new={b['old']:i+1 for i,b in enumerate(spec) if isinstance(b['old'],int)}; blocks=[]; doors=[]; raises={}; fresh={'Enemies':[],'Boxes':[]}; why=[]
        fresh_keys=[b['old'] for b in spec if not isinstance(b['old'],int) and not b.get('boss')]; built={}
        if fresh_keys:
            q=quest(s); by={'%s,%s'%(b['zone'],b['map']):b for b in q['blocks']}; keep=[by[k] for k in key]
            for b in keep: b['reached_by_warps']=True
            st=FM.pc_stand_ins(); rule=FM.load_rules(); got=P.mission_blocks(dict(q,blocks=keep),lambda name:st[name] if name in st else rule(name),collections.Counter()); assert len(got)==len(key); built=dict(zip(key,got))
        for i,(b,k) in enumerate(zip(spec,key)):
            at=i+1; D,E=ends(s,k); old=B.get(b['old']); z,mp=map(int,k.split(',')); area=Q.load(s)['blocks'][k]['area']; row={}
            # where one arrives
            e=b.get('entry')
            if e is None: e=next((w['to']['n'] for w in warps if i and w['from']['quest']==w['to']['quest']=='this' and '%s,%s'%(w['from']['zone'],w['from']['map'])==key[i-1] and '%s,%s'%(w['to']['zone'],w['to']['map'])==k),None); assert e is not None,(n,k,'which entry?')
            if e!='keep':
                pos,f=E[e]; row=dict(x=r4(pos[0]),y=r4(pos[1]),z=r4(pos[2]),facing=turn(f),spawnLocked=True,spawnFrom="Sega's own start (entry %d of quest %s, zone %d map %04d)"%(e,s,z,mp))
                if old and Q.near(pos,old['x'],old['z']): row={}
            if old is None:
                fm='xf_sn_%s%04d_00'%(area,mp); code=fm[6:12]; row=dict(row,map=fm,title=(built[k]['title'] if k in built else 'Block %d'%at),music=72 if code=='bs0501' else FM.music_of(code))
            blocks.append({'old':b['old'] if old else None,'sega':k,'map':old['map'] if old else row['map'],'row':row}); pid=lambda kind:'b%d-%s-1'%(at,kind)
            def door(kind,pos,f,**k): return dict({'_id':pid(kind),'block':at,'kind':kind,'x':r4(pos[0]),'y':r4(pos[1]),'z':r4(pos[2]),'facing':turn(f),'locked':False,'model':0,'arriveX':0.0,'arriveY':0.0,'arriveZ':0.0,'arriveFacing':0.0,'radius':20.0,'key':255,'afterFight':''},**k)
            # the way back, where Sega has a door for it
            if i:
                w=b.get('back') or min(((w['from']['n'],w['to']['n']) for w in warps if w['from']['quest']==w['to']['quest']=='this' and '%s,%s'%(w['from']['zone'],w['from']['map'])==k and '%s,%s'%(w['to']['zone'],w['to']['map'])==key[i-1]),default=None)
                if w and w[0] in D:
                    pe=ends(s,key[i-1])[1]
                    if w[1] in pe: a,af=pe[w[1]]; doors.append(door('back',*D[w[0]],arriveX=r4(a[0]) or .01,arriveY=r4(a[1]),arriveZ=r4(a[2]),arriveFacing=turn(af)))
            # the way on or out
            kind='end' if at==len(spec) else 'next'; w=b.get('way'); more={}
            if w=='keep':
                d=next(d for d in O.values() if d['block']==b['old'] and d['kind'] in('next','end')); pos,f=(d['x'],d['y'],d['z']),d['facing']; more={'afterFight':d['afterFight']}
            elif b.get('boss'): g=bosses[b['boss']]; gate=next(o for o in Q.objs(s,k) if o[0]==35); pos,f=(gate[2] if area+'%04d'%mp!='bs0701' else (0,-22,0)),0; more={'afterFight':'boss'}
            elif w is None:
                num=next((x['from']['n'] for x in warps if x['from']['quest']==x['to']['quest']=='this' and '%s,%s'%(x['from']['zone'],x['from']['map'])==k and '%s,%s'%(x['to']['zone'],x['to']['map'])==key[i+1] and x['from']['n'] in D),None); assert num is not None,(n,k,'which door?'); pos,f=D[num]
            else:
                if 'door' in w: pos,f=D[w['door']]
                elif 'at' in w: pos,f=E[w['at']][0],0
                elif 'spot' in w: o=[o for o in Q.objs(s,k) if o[0]==w['spot'][0]][w['spot'][1]]; pos,f=o[2],0
                elif 'beside' in w:
                    a=B[b['old']]; st=dict(a,**row); R=SG.ground(blocks[-1]['map']).reach([(st['x'],st['y'],st['z'])]); g=R.g; import numpy as np
                    c=[j for j in np.nonzero(R.on)[0] if 100<math.hypot(g.px[j]-w['beside'][0],g.pz[j]-w['beside'][1])<140]; assert c,(n,k,'no ground there'); j=min(c,key=lambda j:math.hypot(g.px[j]-st['x'],g.pz[j]-st['z'])); pos,f=(g.px[j],g.py[j],g.pz[j]),0
                else: e_=F[w['after']]; pos,f=(e_['x'],e_['y'],e_['z']),0
                if w.get('after'): more['afterFight']=re.sub(r'^b\d+-','b%d-'%at,w['after'])
                if w.get('goesOn'): more['goesOn']=w['goesOn']
                if w.get('flags'):
                    more['afterFlags']=list(w['flags'])
                    for fl in w['flags']:      # who raises them, by Sega's file
                        sf=next((a for a,b_ in RENUMBERED.items() if b_==fl),fl); g=[g for g in Q.groups(s,k).values() if g['clear']==sf]; bx=[o for o in Q.objs(s,k) if o[0]==12 and sf in struct.unpack_from('>8H',o[4],0x20)]; assert len(g)+len(bx)==1,(n,k,fl,len(g),len(bx)); p=(g[0]['pos'] if g else bx[0][2]); raises[('box' if bx else 'fight',at,r4(p[0]),r4(p[2]))]=fl
            doors.append(door(kind,pos,f,**more))
            if old is None and k in built:
                for x in built[k]['enemies']:
                    R=[dict({'enemy':r[0],'count':r[1]},**{a:c for a,c in (r[2] if len(r)>2 else {}).items() if a!='with'}) for r in x['rows']]
                    fresh['Enemies'].append({'_id':x['id'],'block':at,'x':x['x'],'y':x['y'],'z':x['z'],'facing':x['facing'],'locked':False,'wake':float(x['wake']),'walk':float(x['walk']),'fromBox':'','sequencing':False,'waveSequencing':x['waves'],'enemies':R,'waves':[{'enemies':[r]} for r in R] if x['waves'] else [{'enemies':R}]})
                have=Q.ROWS.get(row['map']) or {}; NAMES={10:'container',20:'capsule',4:'hay (medium)',5:'hay (small)'}
                for j,o in enumerate(o for o in Q.objs(s,k) if o[0]==12):
                    m,=struct.unpack_from('>H',o[4])
                    if str(100+m) not in have: why.append((at,'box model %d is not in the map: %s'%(m,sorted(int(a)-100 for a in have if 100<=int(a)<200))))
                    fresh['Boxes'].append({'_id':'b%d-box-%d'%(at,j+1),'block':at,'place':'%s-%d'%(sl,at),'x':r4(o[2][0]),'y':r4(o[2][1]),'z':r4(o[2][2]),'facing':r4(o[3][1]),'locked':False,'model':m,'modelName':NAMES.get(m,'model %d'%m),'hits':max(1,o[4][4]),'dropTable':o[4][2],'dropType':o[4][3],'showFlag':32,'id':768+j})
        # the pads inside a block: Sega's own look, or the map can't make them (types.json, type 14); and the one a script of Sega's stood for
        pads={}
        for x in O.values():
            if x['kind']=='warp' and x['block'] in new:
                q_=next((o for o in Q.objs(s,key[new[x['block']]-1]) if o[0]==14 and Q.near(o[2],x['x'],x['z'])),None)
                if q_ and str(1500+q_[4][0]) in(Q.ROWS.get(B[x['block']]['map']) or {}): pads[re.sub(r'^b\d+-','b%d-'%new[x['block']],x['_id'])]=q_[4][0]
                else: print(n,x['_id'],'no such pad in the map')
        for i,b in enumerate(spec):
            for j,p in enumerate(b.get('pads',[])): doors.append({'_id':'b%d-warp-%d'%(i+1,90+j),'block':i+1,'kind':'warp','x':float(p[0][0]),'y':float(p[0][1]),'z':float(p[0][2]),'facing':0.0,'locked':False,'model':p[2],'arriveX':float(p[1][0]),'arriveY':float(p[1][1]),'arriveZ':float(p[1][2]),'arriveFacing':float(p[1][3]),'radius':20.0,'key':255,'afterFight':''})
        # a flag's fight or box: ours, by its place
        R={'fight':{},'box':{}}
        for (what,at,x,z),fl in raises.items():
            old=spec[at-1]['old']; L=[(e['_id'],e) for e in (F.values() if what=='fight' else X) if e['block']==old]+[(e['_id'],e) for e in fresh['Enemies' if what=='fight' else 'Boxes'] if e['block']==at]; i=next(i for i,e in L if abs(e['x']-x)<1.5 and abs(e['z']-z)<1.5); R[what][re.sub(r'^b\d+-','b%d-'%at,i)]=fl
        was={'blocks':[[b['block'],b['map'],b['x'],b['z']] for b in sorted(B.values(),key=lambda b:b['block'])],'doors':sorted([d['_id'],d['kind'],round(d['x'],2),round(d['z'],2),d['afterFight']] for d in O.values()),'fights':sorted([e['_id'],round(e['x'],2),round(e['z'],2)] for e in F.values()),'boxes':sorted([x['_id'],x['place'],round(x['x'],2),round(x['z'],2)] for x in X)}
        mj={}
        for i,b in enumerate(blocks):
            c=[1]+[1 for e in F.values() if e['block']==b['old']]+[1 for x in X if x['block']==b['old']]+[1 for a in('Enemies','Boxes') for e in fresh[a] if e['block']==i+1]; mj[str(i+1)]={'map':b['map'],'sega':b['sega'],'hit':len(c),'of':len(c)}
        out[n]={'sega':s,'was':was,'blocks':blocks,'doors':doors,'raises':R,'pads':pads,'new':fresh,'drops':{},'map':dict(v,score=[sum(b['of'] for b in mj.values())]*2,blocks=mj),'_boxes':sorted({(str(x['table']),str(x['boxType'])) for x in S['PSU-Drops'].get(n+' - C',[]) if x.get('kind')=='box'}),'bosses':{str(i+1):b['boss'] for i,b in enumerate(spec) if b.get('boss')}}
        for w in why: print(n,w)
    return out
def freeze(D,S,S2):
    """the new fights' waves, the new boxes' and enemies' drops and the healing pads as the other tools made them (S; S2: the enemies' drops, mission_drops.py --saved)"""
    M={m['_id']:m for m in S['PSU-Missions']['Missions']}; M2={m['_id']:m for m in S2['PSU-Missions']['Missions']}
    for n,d in D.items():
        E={e['_id']:e for e in S['PSU-Missions'].get(n+' - Enemies',[])}
        for e in d['new']['Enemies']: g=E[e['_id']]; e.update({k:g[k] for k in('enemies','waves','waveSequencing','sega')})
        fresh={i+1 for i,b in enumerate(d['blocks']) if b['old'] is None}; pads=[o for o in M[n].get('objects') or [] if o['block'] in fresh]
        if pads: d['new']['objects']=pads
        if not d['new']['Enemies']: continue
        ids=lambda e:{x['enemy'] for w in e['waves'] for x in w['enemies']}; new=set().union(*(ids(e) for e in d['new']['Enemies']))-set().union(*(ids(e) for i,e in E.items() if e['block'] not in fresh)); ed=[]; known={i[0]+'/'+i[1] for i in d.pop('_boxes')}
        for r in ('C','B','A','S','S2'):
            l='%s - %s'%(n,'S1' if r=='S' else r); a=[x for x in S2['PSU-Drops'].get(l,[]) if x.get('kind')=='enemy' and x.get('enemy') in new]; b=[x for x in S['PSU-Drops'].get(l,[]) if x.get('kind')=='box' and '%s/%s'%(x['table'],x['boxType']) not in known]
            if a+b: d['drops'][l]=a+b
        d['editorDrops']=[x for x in M2[n].get('drops') or [] if x['kind']=='enemy' and x['from'] in new]+[x for x in M[n].get('drops') or [] if x['kind']=='box' and '%s/%s'%(x['table'],x['from']) not in known]
        print(n,'new kinds',sorted(new),{l:len(r) for l,r in d['drops'].items()},len(d['editorDrops']),'pads',len(pads))
    return D
if __name__=='__main__':
    S=json.load(open(sys.argv[1],encoding='utf-8')); D=make(S)
    if len(sys.argv)>3: freeze(D,*(json.load(open(f,encoding='utf-8')) for f in sys.argv[2:4]))
    for d in D.values(): d.pop('_boxes',None)
    open(OUT,'w',encoding='utf-8',newline='\n').write('{\n'+',\n'.join(json.dumps(n,ensure_ascii=False)+':'+json.dumps(d,ensure_ascii=False,separators=(',',':')) for n,d in D.items())+'\n}\n'); print(len(D),'missions',os.path.getsize(OUT),'bytes')
    for n,d in D.items(): print(n,[(b['old'],b['sega'],len(b['row'])) for b in d['blocks']],[(x['_id'],round(x['x']),round(x['y']),round(x['z']),x['afterFight'],x.get('afterFlags'),x.get('goesOn')) for x in d['doors']],d['raises'],{k:len(v) for k,v in d['new'].items()})
