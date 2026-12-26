"""Boxes that give nothing get what Sega's box table has for them (PSU team, added 2026-12-25): every mission, every rank, but the "(Infinity)" ones (tools/infinity_drops.py did those).
usage: fill_box_drops.py check | go | undo <file> [database base name, PSU] [--patch <the PC patch's DATA>] [--dev <game folder's dev>]   (Mongo: PSU_MONGO or --mongo mongodb://host:port, else 127.0.0.1:27017)
Only a table/type pair some box of the mission (or a trap of its "Set" list, so run this after mission_sets.py) has and the rank's own list ("<mission> - C" ...) has no row for is added; no row that is there is changed. Table 255 is Sega's "nothing" and stays.
Sega's: itemObjectDrop's entry for the pair at the rank's enemy level, its rest from su_ItemAreaDrop's list of the block's area, worked out by tools/mission_drops.py as for all other boxes (the PC patch's file,
number for number the AOTI 360's). OURS, not Sega's: a type past the end of that table (0/9, 1/16, 2/65-69, 3/27, 3/35, 4/60-104: the online server had a longer one that no file we have holds; the game itself
gives nothing there). It gets the area's own entry of the same table, the part every known type of that table shares, as often as the table's first type gives anything (tables 0-3: 40 in 100, table 4: always).
A list with no rows at all plays the server's sheets, so it is left. Rows also go into the Missions row's "drops", or the Level Editor would drop them at its next save. Restart the server after.
The rows carry mission_drops.py's mark, as infinity_drops.py's do, so a later run of that tool does not double them; run this one again after it (its own boxes past the table's end give nothing)."""
import sys,json,time,collections,os,re
HERE=os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0,os.path.dirname(HERE)); import mission_drops as D
A=sys.argv[1:] or ['check']; opt=lambda k,d:(lambda i:(A.pop(i),A.pop(i))[1])(A.index(k)) if k in A else d
url=opt('--mongo',os.environ.get('PSU_MONGO') or 'mongodb://127.0.0.1:27017'); PATCH=opt('--patch','E:/Phantasy Star Universe/PSU Clementine/PSU Game Works Here/DATA'); DEV=opt('--dev','E:/Emulators/Xbox 360/Xenia PSU Private EMU/dev')
host,_,port=url.split('//')[-1].strip('/').partition(':'); mg=D.Mongo('127.0.0.1' if host in('','localhost') else host,int(port or 27017))
what=A.pop(0); assert what in('check','go','undo'),__doc__; undo=json.load(open(A.pop(0),encoding='utf-8')) if what=='undo' else None
base=undo['database'] if undo else (A[0] if A else 'PSU'); J=lambda v:json.loads(json.dumps(v,default=str))
OURS_HOW="A broken box rolls once: percent is this item's chance, and what's left of 100 drops nothing. This box type is past the end of the table in every file we have, so these are its area's own items of the same table (our rule, not Sega's)."

def items():
    names,aoti={},{}
    for f in('All Items.json','Imported Items.json'):
        j=json.load(open(os.path.join(DEV,f),encoding='utf-8'))
        for x in(j if isinstance(j,list) else j.get('items',[])):
            names.setdefault(x['item'].lower(),x['name'])
            if x.get('aoti'): aoti.setdefault(x['aoti'].lower(),x['item'].lower())
    return names,{k:v for k,v in aoti.items() if k not in names}
def areas(name):
    """{block: its area's list}; a boss arena keeps the last area's, a first block without one takes the next's (as tools/infinity_drops.py)"""
    got,last={},None; maps={b['block']:b['map'] for b in mg.find(base+'-Missions',name+' - Blocks')}
    for b in sorted(maps):
        m=re.match(r'([a-z]{2})(\d{4})',D.PM.OM.own_code(maps[b])); af=D.area_file(D.Q.AREAS.index(m[1]),int(m[2])) if m and m[1] in D.Q.AREAS else None; last=got[b]=af if af is not None else last
    first=next((got[b] for b in sorted(got) if got[b] is not None),None); return {b:first if v is None else v for b,v in got.items()}
def gives(T,tab,typ,level,af):
    if typ<len(T.boxes[tab]): return D.box_drop(T,tab,typ,level,af),False
    out=collections.Counter()
    if af in T.areas:
        codes,cuts=T.areas[af]['yok'][tab]; often=min(T.boxes[tab][0]['chance'],50000)/50000
        for c,p in D.pick(cuts,codes).items(): out[c]+=p*often
    out.pop('00000000',None); return out,True

if undo: todo=undo['missions']
else:
    T=D.Tables(PATCH); names,aoti=items(); todo=[]; n=collections.Counter(); left=[]; unsure=collections.Counter(); have=mg.collections(base+'-Drops'); lack=collections.Counter(); pairs=collections.Counter()
    for m in sorted(mg.find(base+'-Missions','Missions'),key=lambda m:m['_id']):
        N=m['_id']
        if N.endswith('(Infinity)') or not m.get('ranks'): continue
        boxes=collections.defaultdict(collections.Counter); where=None
        for b in mg.find(base+'-Boxes',N): boxes[(int(b.get('dropTable') or 0),int(b.get('dropType') or 0))][b.get('block')]+=1
        for s in mg.find(base+'-Missions',N+' - Set'):      # Sega's traps that drop something when broken (mission_sets.py; settings +0x1E, +0x1F)
            for o in s['objects']:
                if o[1]==44 and int(o[8][0x3C:0x3E],16)<128: boxes[(int(o[8][0x3C:0x3E],16),int(o[8][0x3E:0x40],16))][s['block']]+=1
                at={54:4,52:16}.get(o[1])      # SEED cores (+2, +3) and flowers (+8, +9) (added 2026-12-25)
                if at and int(o[8][at:at+2],16)<128: boxes[(int(o[8][at:at+2],16),int(o[8][at+2:at+4],16))][s['block']]+=1
        boxes={k:v for k,v in boxes.items() if 0<=k[0]<5}; add={}; ed=[]; on=str(m.get('enabled',True)).lower()!='false'; hit=set()
        for r in m['ranks']:
            lst=D.drop_list(N,r['rank']); live=mg.find(base+'-Drops',lst) if lst in have else []; level=int(r.get('enemyLevel') or 1); mid=D.slug(N)+'-'+r['rank'].lower(); rows=[]
            miss=sorted(set(boxes)-{(int(x['table']),int(x['boxType'])) for x in live if x.get('kind')=='box'})
            if miss and not live: left.append((N,r['rank'],'its list is empty: the server\'s sheets play (enemies and boxes)')); continue
            for tab,typ in miss:
                if where is None: where=areas(N)
                mix=collections.Counter(); all_=sum(boxes[(tab,typ)].values())
                for blk,k in boxes[(tab,typ)].items():
                    got,ours=gives(T,tab,typ,level,where.get(blk))
                    for c,p in got.items(): mix[aoti.get(c,c)]+=p*k/all_
                new=0
                for c,p in sorted(mix.items(),key=lambda x:-x[1]):
                    if c not in names: lack[c]+=1; continue
                    if p<0.000005: continue
                    new+=1; rows.append(collections.OrderedDict([('_id','%s:type-%d:%d:%s'%(mid,typ,tab,c)),('name',names[c]),('percent',round(p*100,4)),('amount',1),('kind','box'),('boxType',typ),('table',tab),('item',c),('tier','Common'),
                        ('mission',mid),('missionTitle',N+' '+r['rank']),('howItWorks',OURS_HOW if ours else D.BOX_HOW),('dropsBy',D.MARK),('source',('our rule: the area\'s own items of table %d (su_ItemAreaDrop)'%tab if ours else 'PC patch itemObjectDrop + su_ItemAreaDrop')+', level %d'%level)]))
                if not new: left.append((N,r['rank'],'%d/%d: nothing the beta has'%(tab,typ))); continue
                n['pairs of a rank, '+('OURS' if ours else "Sega's")]+=1; hit.add((tab,typ,ours))
            if rows:
                same={x['_id'] for x in live}&{x['_id'] for x in rows}; assert not same,(N,same)
                add[lst]=rows
                ed+=[collections.OrderedDict([('kind','box'),('from',str(x['boxType'])),('item',x['item']),('name',x['name']),('percent',x['percent']),('amount',1),('amountMax',0),('rank',r['rank']),('roll',x['table']),('table',x['table']),('by',D.MARK)]) for x in rows]
        if add:
            k=sum(sum(boxes[p[:2]].values()) for p in hit); w='enabled' if on else 'switched off'
            n['missions, '+w]+=1; n['boxes, '+w]+=k; n['lists']+=len(add); n['rows']+=sum(map(len,add.values()))
            for p in hit: pairs[('%d/%d'%p[:2])+(' ours' if p[2] else '')]+=sum(boxes[p[:2]].values())
            todo.append({'mission':N,'lists':add,'was':{l:sorted(x['_id'] for x in mg.find(base+'-Drops',l)) for l in add},'editor':m.get('drops') or [],'new_editor':(m.get('drops') or [])+ed})
    print(dict(n)); print('boxes by table/type:',dict(sorted(pairs.items()))); print('items the beta lacks, left out (rows):',dict(lack)); print(len(left),'left:'); [print('  ',x) for x in left]
if what=='check' or not todo: sys.exit()
docs={m['_id']:m for m in mg.find(base+'-Missions','Missions')}; ids=lambda l:sorted(x['_id'] for x in mg.find(base+'-Drops',l)); bad=[]
key=lambda rows:sorted(json.dumps(J(x),sort_keys=True) for x in rows)
for t in todo:      # the same as when it was looked at, or nothing at all is written
    for l,rows in t['lists'].items():
        if undo:
            live={x['_id']:J(x) for x in mg.find(base+'-Drops',l)}
            if any(live.get(x['_id'])!=J(x) for x in rows): bad.append(l)
        elif ids(l)!=t['was'][l]: bad.append(l)
    d=docs.get(t['mission'])
    if not d or key(d.get('drops') or [])!=key(t['new_editor'] if undo else t['editor']): bad.append(t['mission'])
if bad: sys.exit('STOPPED, nothing written: changed since: %s'%bad[:8])
if what=='go':
    f='E:/PSU backups/box-drops-%s-%s.json'%(base,time.strftime('%Y%m%d-%H%M%S')); json.dump({'database':base,'missions':todo},open(f,'w',encoding='utf-8'),ensure_ascii=False,default=str); print('the way back:',f)
wrong=[]
for t in todo:
    for l,rows in t['lists'].items():
        before={x['_id']:J(x) for x in mg.find(base+'-Drops',l)}
        if undo: mg.delete(base+'-Drops',l,[x['_id'] for x in rows]); want={k:v for k,v in before.items() if k not in {x['_id'] for x in rows}}
        else: mg.insert(base+'-Drops',l,rows); want={**before,**{x['_id']:J(x) for x in rows}}
        if {x['_id']:J(x) for x in mg.find(base+'-Drops',l)}!=want: wrong.append(l)
    mg.set(base+'-Missions','Missions',t['mission'],{'drops':t['editor'] if undo else t['new_editor']})
now={m['_id']:J(m) for m in mg.find(base+'-Missions','Missions')}; T_={t['mission']:J(t['editor'] if undo else t['new_editor']) for t in todo}
wrong+=[i for i,m in docs.items() if now.get(i)!=({**J(m),'drops':T_[i]} if i in T_ else J(m))]
print(len(todo),'missions written; read back wrong:',wrong)
