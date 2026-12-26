"""The boss and partner rows of the 22 missions whose blocks tools/psuteam/block_order.py puts in Sega's order (PSU team, added 2026-12-25). usage: order_sheets.py, then tools/preflight.py and tools/gen.py
A boss row names its place (mission-block). Both orders have theirs: such a row says on which map it counts (column map), so the server plays the bosses right before and after the missions are changed. Can be run again."""
import json,os,re
H=os.path.dirname(os.path.abspath(__file__)); S=os.path.join(H,'..','..','sheets'); D=json.load(open(os.path.join(H,'block_order.json'),encoding='utf-8')); slug=lambda n:re.sub('-+','-',''.join(c if c.isalnum() else '-' for c in n.lower())).strip('-')
def edit(name,f):
    p=os.path.join(S,name); raw=open(p,'rb').read(); d=json.loads(raw); f(d); t=(json.dumps(d,ensure_ascii=False,indent=1)+'\n').encode(); open(p,'wb').write(t.replace(b'\n',b'\r\n') if b'\r\n' in raw else t)
VARIANT={'Desert\'s End 2':1,'HIVE Clean-up 2':4,'Protect the Festa 2':4}      # +0xA of Sega's own gates
SPOT={'The Mask 1':([160.0,0.0,120.0],90.0)}
def bosses(d):
    R=d['rows']; by={(r['place'],r.get('map')):r for r in R}
    def put(like,place,mp,**k):
        if (place,mp) in by: return
        r=dict(like,id='gate-'+place+('' if not any(x['id']=='gate-'+place for x in R) else '-'+mp[6:12]),place=place,map=mp,**k); r.pop('stats_source',None) if 'stats_source' not in like else None; R.append(r); by[(place,mp)]=r
    for n,m in D.items():
        sl=slug(n); was={b[0]:b[1] for b in m['was']['blocks']}
        for r in [r for r in R if re.fullmatch(re.escape(sl)+r'-\d+',r['place']) and 'map' not in r]: b=int(r['place'].rsplit('-',1)[1]); r['map']=was[b]; by[(r['place'],r['map'])]=r
        for i,b in enumerate(m['blocks']):
            pl='%s-%d'%(sl,i+1)
            if b['old'] and ('%s-%d'%(sl,b['old']),b['map']) in by:
                o=by[('%s-%d'%(sl,b['old']),b['map'])]; put(o,pl,b['map'],purpose=re.sub(r'\(block \d+\)','(block %d)'%(i+1),o['purpose']) if '(block' in o['purpose'] else o['purpose'],source="the row of %s, where the boss stood before the mission's blocks were put in the order of Sega's quest (tools/psuteam/block_order.py), added 2026-12-25"%o['id'])
            if str(i+1) in m['bosses']:
                t=next(r for r in R if r['id']==m['bosses'][str(i+1)]); pos,ry=SPOT.get(n,(t['pos'],t['ry']))
                put(t,pl,b['map'],pos=pos,ry=ry,variant=VARIANT.get(n,65535),purpose='the boss Sega\'s quest ends with, in %s (block %d)'%(n,i+1),source="quest %s zone %s map %s's own boss gate; template %s; tools/psuteam/order_sheets.py, added 2026-12-25"%(m['sega'],*b['sega'].split(','),t['id']))
    if 'map (as of' not in d['about']: d['about']+=" map (as of 2026-12-25, not every row has it): the map file the place must be on for the row to count; two rows can share a place then."
WHO={"Desert's End 2":(5,[25,7],"they are in the team from zone 0 on (EVENT.entr_unit0140) and the boss's own routine EVENT.entr_unit0501 goes on with them"),'HIVE Clean-up 2':(3,[25],'EVENT.entr_unit0701 puts her in the team (Curtz too, whose partner file we have not)'),'Protect the Festa 2':(3,[25,3],'EVENT.entr_unit0300 puts both beside the player'),'The Mask 1':(3,[25],'EVENT.entr_unit0110 puts her in the team')}
NAMES={25:'Laia Martinez',7:'Lou',3:'Leo Berafort'}
def partners(d):
    if any('block_order' in r['source'] for r in d['rows']): return
    out=[]
    for r in d['rows']:
        m=D.get(r['mission'])
        if not m: out.append(r); continue
        i=next((i for i,b in enumerate(m['blocks']) if b['old']==r['block']),None)
        if i is not None: out.append(dict(r,id='%s-%d'%(slug(r['mission']),i+1),block=i+1,source=r['source']+('' if i+1==r['block'] else "; block %d before the mission was put in Sega's order (tools/psuteam/block_order.py)"%r['block'])))
    for n,(b,w,h) in WHO.items(): out.append({'id':'%s-%d'%(slug(n),b),'mission':n,'block':b,'npcs':w,'purpose':'fight the boss beside the player: '+' and '.join(NAMES[x] for x in w),'source':'quest %s zone %s: %s; tools/psuteam/block_order.py, added 2026-12-25'%(D[n]['sega'],D[n]['blocks'][b-1]['sega'].split(',')[0],h)})
    d['rows']=out
edit('bosses.json',bosses); edit('story_partners.json',partners)
