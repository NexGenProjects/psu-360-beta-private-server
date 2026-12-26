"""Shared by the PSU team's tools: Sega's quests from the cache, their objects' flags, our missions, the maps' models (added 2026-12-25)."""
import sys,json,gzip,struct,re,collections,functools,os
B='E:/psu-work/psuteam/'; C='E:/PSU backups/psuteam-scratch/cache/'; sys.path[:0]=[B,B+'repo/tools']
from live import L,BOX,DROP
MAP=json.load(open(os.environ.get('PSUTEAM_MAP') or B+'out/map.json',encoding='utf-8')); T=json.load(open(B+'types/types.json',encoding='utf-8')); ROWS={**json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)),'maprows_more.json'))),**json.load(open(B+'out/maprows.json'))}; MISS={m['_id']:m for m in L['Missions']}
SCRIPT=json.load(open(B+'scripts/scripts.json',encoding='utf-8'))
load=functools.lru_cache(400)(lambda s: json.loads(gzip.open(C+s+'.json.gz','rt',encoding='utf-8').read()))
Z={'f':4,'L':4,'H':2,'x':1}
def be(t,raw,src):
    """the object's settings in the 360's order"""
    b=bytes.fromhex(raw)
    if src[:4]=='full': return b
    if t in(23,24,25): lay='f24 H8'; lay='f'+str((len(b)-0x5C)//4*0+23)+' H4 x4'      # +0x5C clear flag, +0x5E wait, +0x60 end, +0x62 x, +0x63 group
    else: lay=T.get(str(t),{}).get('layout') or ({18:'H1 x2 f2 x24'}.get(t) and 'H1 x2 '+'f2 x%d'%(len(b)-12) if t==18 else None)
    if not lay: return None
    o=b'';i=0
    for p in lay.split():
        for _ in range(int(p[1:])): o+=b[i:i+Z[p[0]]][::-1]; i+=Z[p[0]]
    if t in(23,24,25): o=o[:0x5C]+b''.join(b[k:k+2][::-1] for k in(0x5C,0x5E,0x60))+b[0x62:]; return o
    assert i==len(b),(t,i,len(b)); return o
def flags(t,p,key):
    a=T.get(str(t),{}).get(key)
    if not a or p is None: return []
    return [x for x in struct.unpack_from('>%dH'%a[1],p,a[0]) if x!=0xFFFF]
def objs(src,k,r='0'):
    """[(type, class, pos, rot, settings turned, raw object)] of a Sega block"""
    lay=load(src)['blocks'][k]['layouts']; lay=lay.get(r) or next(iter(lay.values()))
    return [(o['type'],o['class'],o['pos'],o['rot'],be(o['type'],o['raw'],src) if o['type']!=26 else None,o) for o in lay['objects']]
def groups(src,k,r='0'):
    """Sega's fights: {group number: {pos, clear, wait, end, waves}}"""
    lay=load(src)['blocks'][k]['layouts']; lay=lay.get(r) or next(iter(lay.values())); out={}
    for o in lay['objects']:
        if o['type'] in(23,24,25):
            p=be(o['type'],o['raw'],src); c,w,e=struct.unpack_from('>3H',p,0x5C); g=p[0x63]; n=[x for x in lay['enemies'] if x['group']==g]
            f=lambda x:None if x==0xFFFF else x
            out[g]={'pos':o['pos'],'facing':o['rot'][1],'clear':f(c),'wait':f(w),'end':f(e),'waves':n[0]['waves'] if n else [],'mode':n[0].get('mode') if n else None}
    return out
def near(a,x,z,r=.7): return abs(a[0]-x)<r and abs(a[2]-z)<r
def ours(n,b):
    """what our mission has in block b"""
    m=MISS[n]; f=lambda l:[x for x in l if x.get('block')==b]; q=lambda s:f(L.get(n+' - '+s,[]))
    return {'enemies':q('Enemies'),'doors':q('Doors'),'boxes':f(BOX.get(n,[])),'keys':f(m.get('keys') or []),'fences':f(m.get('fences') or []),'objects':f(m.get('objects') or [])}
def scope(): return [n for n in MAP if not n.endswith(' Story')]
