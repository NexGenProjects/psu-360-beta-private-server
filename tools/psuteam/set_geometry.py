"""Where a player can walk on a map: its floor and walls (collision.ynr) as a grid, cut by shut doors, laser fences and invisible walls. Reads the game's own map files only (PSU team, added 2026-12-25).
ground(map file) -> Ground or None; Ground.reach(starts, barriers) -> Reach, which says whether a spot is near ground that can be walked to. A grid, not the game: a gap under about 10 units is not seen."""
import sys,os,struct,functools,math
import numpy as np
from scipy.sparse import coo_matrix
from scipy.sparse.csgraph import connected_components
sys.path.insert(0,os.path.dirname(os.path.dirname(os.path.abspath(__file__)))); import nbl
DATA='E:/Emulators/Xbox 360/Xenia PSU Private EMU/content/0000000000000000/534507E9/00080000/273E47091D5AA1211C9D63C11D5BC4FCC0DE7D7553/DATA/'
KEPT='E:/PSU backups/psuteam-scratch/ground/'      # worked out once a map; throw the folder away after a change here
CELL,LAYERS,STEP=5.0,4,14.0      # cell size, floors above each other, the highest step between two cells
def part(f):
    p=next((DATA+s+'/'+f+'.nbl' for s in('Scene','Scene2') if os.path.exists(DATA+s+'/'+f+'.nbl')),None)
    return nbl.part(open(p,'rb').read()) if p else None
class Ground:
    def __init__(g,P):
        b=P['body']; c=next((x for x in P['files'] if x['name']=='collision.ynr'),None)
        if not c: raise ValueError('no floor')
        root=struct.unpack_from('>I',b,c['pos']+8)[0]+c['pos']; nv,pv,nt,pt=struct.unpack_from('>4I',b,root)
        V=np.frombuffer(b,'>f4',nv*3,pv).reshape(nv,3).astype(float); T=np.frombuffer(b,'>u2',nt*8,pt).reshape(nt,8)[:,:3].astype(int); T=T[(T<nv).all(1)]
        A,B,C=V[T[:,0]],V[T[:,1]],V[T[:,2]]; N=np.cross(B-A,C-A); L=np.linalg.norm(N,axis=1); ok=L>1e-6; A,B,C,N=A[ok],B[ok],C[ok],N[ok]/L[ok,None]
        up=N[:,1]>.5
        if not up.any(): up=N[:,1]<-.5
        near=(np.abs(np.stack([A,B,C]))[:,:,[0,2]]<20000).all((0,2)); fl=up&near; wall=(np.abs(N[:,1])<.5)&near
        F=np.stack([A[fl],B[fl],C[fl]],1); g.x0,g.z0=F[:,:,0].min()-20,F[:,:,2].min()-20; g.nx=int((F[:,:,0].max()+20-g.x0)/CELL)+1; g.nz=int((F[:,:,2].max()+20-g.z0)/CELL)+1
        H=np.full((LAYERS,g.nx,g.nz),np.nan)
        for t in F:
            i0,i1=int((t[:,0].min()-g.x0)/CELL),int((t[:,0].max()-g.x0)/CELL)+1; j0,j1=int((t[:,2].min()-g.z0)/CELL),int((t[:,2].max()-g.z0)/CELL)+1
            X,Z=np.meshgrid(g.x0+CELL*(np.arange(i0,i1+1)+.5),g.z0+CELL*(np.arange(j0,j1+1)+.5),indexing='ij'); (ax,ay,az),(bx,by,bz),(cx,cy,cz)=t
            d=(bz-cz)*(ax-cx)+(cx-bx)*(az-cz)
            if abs(d)<1e-6: continue
            l1=((bz-cz)*(X-cx)+(cx-bx)*(Z-cz))/d; l2=((cz-az)*(X-cx)+(ax-cx)*(Z-cz))/d; l3=1-l1-l2; m=(l1>=-.02)&(l2>=-.02)&(l3>=-.02)
            if not m.any(): continue
            I,J=np.nonzero(m); y=(l1*ay+l2*by+l3*cy)[m]; I=I+i0; J=J+j0; k=(I<g.nx)&(J<g.nz); I,J,y=I[k],J[k],y[k]; left=np.ones(len(I),bool)
            for q in range(LAYERS):
                h=H[q,I,J]; put=left&(np.isnan(h)|(np.abs(h-y)<6)); w=put&np.isnan(h); H[q,I[w],J[w]]=y[w]; left&=~put
        g.H=H; W=np.stack([A[wall],B[wall],C[wall]],1); shut=np.zeros(H.shape,bool)
        for t in W:      # a wall that stands in the way at knee to chest height
            lo,hi=t[:,1].min(),t[:,1].max(); q=max(((np.hypot(*(t[a]-t[b])[[0,2]]),a,b) for a,b in((0,1),(1,2),(0,2))))
            n=int(q[0]/(CELL/2))+1; s=np.linspace(0,1,n+1)[:,None]; p=t[q[1]]*(1-s)+t[q[2]]*s; i=((p[:,0]-g.x0)/CELL).astype(int); j=((p[:,2]-g.z0)/CELL).astype(int); k=(i>=0)&(j>=0)&(i<g.nx)&(j<g.nz); i,j=i[k],j[k]
            for q in range(LAYERS): h=H[q,i,j]; m=(hi>h+6)&(lo<h+14); shut[q,i[m],j[m]]=True
        g.open=~np.isnan(H)&~shut; q,i,j=np.nonzero(g.open); g.N=len(q); g.id=np.full(H.shape,-1,np.int32); g.id[q,i,j]=np.arange(g.N); g.px=g.x0+CELL*(i+.5); g.pz=g.z0+CELL*(j+.5); g.py=H[q,i,j]; R=[];C=[]
        for a in range(LAYERS):      # which cells touch: once for the map, a barrier only takes cells away
            for b_ in range(LAYERS):
                for s,t in(((slice(None,-1),slice(None)),(slice(1,None),slice(None))),((slice(None),slice(None,-1)),(slice(None),slice(1,None)))):
                    u,v=g.id[a][s],g.id[b_][t]; m=(u>=0)&(v>=0)&(np.abs(np.nan_to_num(H[a][s],nan=1e9)-np.nan_to_num(H[b_][t],nan=-1e9))<STEP); R.append(u[m]); C.append(v[m])
        g.R=np.concatenate(R); g.C=np.concatenate(C); g.px,g.pz,g.py=(x.astype(np.float32) for x in(g.px,g.pz,g.py)); del g.H,g.open,g.id
    def inside(g,box,y=None,high=40):
        """the ground inside a turned box (x, z, half width, half depth, facing in degrees)"""
        x,z,w,d,ry=box; r=math.hypot(w,d)+CELL; k=np.nonzero((np.abs(g.px-x)<=r)&(np.abs(g.pz-z)<=r))[0]; dx=g.px[k]-x; dz=g.pz[k]-z; a=math.radians(ry); m=(np.abs(dx*math.cos(a)-dz*math.sin(a))<=w)&(np.abs(dx*math.sin(a)+dz*math.cos(a))<=d)
        if y is not None: m&=np.abs(g.py[k]-y)<high
        return k[m]
    def reach(g,starts,barriers=()):
        """barriers: (box, y or None): what is shut now. starts: (x, y, z)"""
        op=np.ones(g.N,bool)
        for box,y in barriers: op[g.inside(box,y)]=False
        m=op[g.R]&op[g.C]; lab=connected_components(coo_matrix((np.ones(int(m.sum()),np.int8),(g.R[m],g.C[m])),shape=(g.N,g.N)),directed=False)[1]
        return Reach(g,op,lab,starts)
class Reach:
    def __init__(r,g,op,lab,starts):
        r.g,r.op,r.lab=g,op,lab; r.on=np.zeros(g.N,bool); r.lost=[]
        for s in starts:
            l=r.near(s,60)
            if l is None: r.lost.append(s)
            else: r.on|=(lab==l)&op
    def spread(r,seen):
        """also all ground that hangs together with ground already stood on"""
        r.on|=np.isin(r.lab,np.unique(r.lab[seen&r.op]))&r.op
    def near(r,p,far):
        """the piece of ground nearest to a spot"""
        g=r.g; d=np.hypot(g.px-p[0],g.pz-p[2]); k=np.nonzero(r.op&(d<=far))[0]
        return r.lab[k[(d[k]+np.abs(g.py[k]-p[1])*.5).argmin()]] if len(k) else None
    def far(r,p,limit=400):
        """how far from walkable, reachable ground a spot is (None: more than limit)"""
        g=r.g; d=np.hypot(g.px-p[0],g.pz-p[2])[r.on&(np.abs(g.py-p[1])<60)]; m=d.min() if len(d) else 1e9; return float(m) if m<=limit else None
@functools.lru_cache(60)
def ground(f):
    import pickle; c=KEPT+f+'.pkl'
    if os.path.exists(c): return pickle.load(open(c,'rb'))
    P=part(f)
    try: g=Ground(P) if P else None
    except (ValueError,struct.error) as e: g=None
    os.makedirs(KEPT,exist_ok=True); t='%s.%d'%(c,os.getpid()); pickle.dump(g,open(t,'wb'),4); os.replace(t,c); return g
if __name__=='__main__':
    import time
    for f in sys.argv[1:]:
        t=time.time(); g=ground(f); print(f,g and (g.nx,g.nz,g.N),round(time.time()-t,1),'s')
