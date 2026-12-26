"""Warp pads inside a block with the look Sega's own quest gives them (PSU team, added 2026-12-25). The import gave every pad look 0; a map holds only its own looks (obj_param row 1500 + look), and
a pad without its row in the map is made without picture, touch or action (types/TYPES.md, chapter 1): nobody can use it. Only pads whose look their map lacks are changed.
usage: set_pad_looks.py check | go [--stories] | undo <file> [--base PSU]   (Mongo: PSU_MONGO or --mongo mongodb://host:port, else 127.0.0.1:27017)
--stories: the "... Story" missions too. Old values go to "E:/PSU backups/" first; nothing is written if a row changed since; all is read back. Before or after block_order.py and mission_sets.py: they touch other fields.
Level Editor closed; the server reads missions at its start."""
import sys,os,json,time,collections
sys.dont_write_bytecode=True; HERE=os.path.dirname(os.path.abspath(__file__)); sys.path[:0]=[HERE,os.path.dirname(HERE)]
from mission_drops import Mongo
A=sys.argv[1:]
def opt(k):
    if k in A: i=A.index(k); v=A[i+1]; del A[i:i+2]; return v
url=opt('--mongo') or os.environ.get('PSU_MONGO') or 'mongodb://127.0.0.1:27017'; base=opt('--base') or 'PSU'; what=A.pop(0) if A else ''; assert what in('check','go','undo'),__doc__
host,_,port=url.split('//')[-1].strip('/').partition(':'); mg=Mongo('127.0.0.1' if host in('','localhost') else host,int(port or 27017))
if what=='undo': u=json.load(open(A[0],encoding='utf-8')); base=u['base']; todo=[(c,i,new,old) for c,i,old,new in u['changes']]
else:
    from segalib import MAP,ROWS,objs,near
    todo=[]; left=[]; n_=collections.Counter(); DM=base+'-Missions'
    for m in mg.find(DM,'Missions'):
        n=m['_id']; story=n.endswith(' Story')
        if not m.get('enabled') or n not in MAP or not MAP[n]['source'] or story and '--stories' not in A: continue
        maps={b['block']:b['map'] for b in mg.find(DM,n+' - Blocks')}
        for d in mg.find(DM,n+' - Doors'):
            if d['kind']!='warp': continue
            h=ROWS.get(maps.get(d['block'])); mo=int(d.get('model') or 0)
            if h is None or mo>9 or str(1500+mo) in h: n_['fine']+=1; continue
            v=MAP[n]['blocks'].get(str(d['block'])); k=v and v['map']==maps[d['block']] and v['sega']
            look=next((x[4][0] for x in objs(MAP[n]['source'],k) if x[0]==14 and near(x[2],d['x'],d['z'],2)),None) if k else None
            if look is None or str(1500+look) not in h: left.append((n,d['_id'],mo,look)); continue
            n_['to change']+=1; todo.append((n+' - Doors',d['_id'],{'model':d.get('model')},{'model':look}))
    print(dict(n_),'in',len({c for c,*_ in todo}),'missions; left:',left)
if what=='check' or not todo: sys.exit()
DM=base+'-Missions'; J=lambda v:json.loads(json.dumps(v,default=str)); names=sorted({c for c,*_ in todo}); read=lambda:J({c:{r['_id']:r for r in mg.find(DM,c)} for c in names}); want=read()
bad=[(c,i) for c,i,a,_ in todo if i not in want[c] or want[c][i].get('model')!=a['model']]
if bad: sys.exit('STOPPED, nothing written: changed since: %s'%bad[:5])
if what=='go':
    f='E:/PSU backups/pad-looks-%s-%s.json'%(base,time.strftime('%Y%m%d-%H%M%S')); json.dump({'base':base,'changes':todo},open(f,'w',encoding='utf-8'),ensure_ascii=False); print('old values:',f)
for c,i,_,b in todo: mg.set(DM,c,i,b); want[c][i].update(b)
print(len(todo),'pads written; read back right, nothing else changed:',read()==want)
