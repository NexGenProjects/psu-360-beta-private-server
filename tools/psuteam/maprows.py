"""Which object models (obj_param rows) every map of our missions holds: out/maprows.json {map file: {row: name}}. reads the game's own files only (PSU team, added 2026-12-25)"""
import sys,json,struct,os,concurrent.futures as cf; sys.path[:0]=['E:/psu-work/psuteam/repo/tools','E:/psu-work/psuteam']
import nbl
D='E:/Emulators/Xbox 360/Xenia PSU Private EMU/content/0000000000000000/534507E9/00080000/273E47091D5AA1211C9D63C11D5BC4FCC0DE7D7553/DATA/'
def rows(f):
    p=next((D+s+'/'+f+'.nbl' for s in('Scene','Scene2') if os.path.exists(D+s+'/'+f+'.nbl')),None)
    if not p: return f,None
    P=nbl.part(open(p,'rb').read()); b=P['body']; o=next((x for x in P['files'] if x['name']=='obj_param.ynr'),None)
    if not o: return f,{}
    be=lambda a:struct.unpack_from('>I',b,a)[0]; r=be(o['pos']+8)+o['pos']; n=be(r); t=be(r+4); out={}
    def s(a):
        if not 0<a<len(b): return None
        e=b.find(b'\0',a); x=b[a:e]; return x.decode('latin1') if 2<len(x)<64 and all(32<=c<127 for c in x) else None
    for i in range(n):
        k,e=be(t+8*i),be(t+8*i+4); f0=be(e) if 0<e<len(b)-4 else 0; out[k]=s(be(f0+8)) if 0<f0<len(b)-12 else None
    return f,out
if __name__=='__main__':
    from live import L
    F=sorted({b['map'] for m in L['Missions'] if m.get('enabled') and m['_id']+' - Blocks' in L for b in L[m['_id']+' - Blocks']})
    with cf.ProcessPoolExecutor(8) as ex: R=dict(ex.map(rows,F,chunksize=4))
    json.dump(R,open('E:/psu-work/psuteam/out/maprows.json','w')); print(len(F),'maps, not there:',[f for f in F if R[f] is None])
