"""Sega's enemy groups on every map our missions use, from every quest file we have (PSU team, added 2026-12-25). reads only. Writes sega_groups.json:
{map code: [{source, zone, r: {layout: [[group, x, z, [[delay, formation, at once, [[row, name, element bits, level, count, [+0A +0C +0E +1A +1C +1E]]...]]...]]...]}}]}
The PC patch's from the cache (its entries' raw bytes, little-endian); the 360 full game's read again from its own files, because the cache keeps no raw bytes of them."""
import sys,json,gzip,glob,os,re,struct,collections,concurrent.futures as cf
B='E:/psu-work/psuteam/'; sys.path[:0]=[B,B+'repo-data/tools']; C='E:/PSU backups/psuteam-scratch/cache/'; D='E:/Emulators/Xbox 360/Import Into PSU Private EMU Later/Phantasy.Star.Universe.USA.X360-ZTM/DATA/Quest/'; S6=(0xA,0xC,0xE,0x1A,0x1C,0x1E)
def raws360(F):
    r=F.root(); gp,gc=F.p(r),F.u32(r+4); out=[]
    for g in range(gc if gp is not None else 0):
        ga=gp+0x18*g; lp,lc=F.p(ga+0x10),F.u16(ga+0x14)
        for w in range(lc if lp is not None else 0):
            ep,ec=F.p(lp+8*w),F.u16(lp+8*w+4)
            for e in range(ec if ep is not None else 0): out.append(F.d[ep+0x24*e:ep+0x24*e+0x24])
    return out
def one(f):
    s=os.path.basename(f)[:-8]; d=json.loads(gzip.open(f,'rt',encoding='utf-8').read()); out=[]; full=s.startswith('full'); zp={}
    if full:
        import quests360 as Q3, afs as AFS
        p=D+s[4:]+'.afs'; ents={n:(o,z) for n,o,z in AFS.afs(p)}; fh=open(p,'rb')
    for k,b in d['blocks'].items():
        z,mp=map(int,k.split(',')); L={}
        for r,lay in b['layouts'].items():
            G=[]; E=lay['enemies']; raw=None
            if full and E:
                if z not in zp:
                    n=next(x for x in ents if x.lower()=='zone%02d_ae.nbl'%z or re.match(r'zone0*%d_ae\.nbl$'%z,x)); o,q=ents[n]; fh.seek(o); zp[z]=Q3.package(fh.read(q))
                n=next(x for x in('enemy%02d_%04d_r%s.ynr'%(0,mp,r),'enemy%02d_%04d_r%s.ynr'%(z,mp,r)) if x in zp[z]); raw=iter(raws360(zp[z][n]))
            by=collections.defaultdict(list)
            for g in E:
                W=[]
                for w in g['waves']:
                    R=[]
                    for x in w['enemies']:
                        h=next(raw) if full else bytes.fromhex(x['raw'].replace(' ','')); e='>' if full else '<'; H=lambda o,t='h':struct.unpack_from(e+t,h,o)[0]
                        assert H(0,'H')==x['row'] and H(0x10,'H')==x['count'],(s,k,x); R.append([x['row'],x['enemy'],H(2,'H'),H(0x18),x['count'],[H(o) for o in S6[:5]]+[int.from_bytes(h[0x1E:0x20],'big')]])      # +1E is a byte (the full game has 1 there where the PC has it), and the game's loader (82348E10) leaves it out
                    if R: W.append([w.get('delay',0),w.get('formation',0),w.get('max_out',0),R])
                by[g['group']].append(W)
            for o in lay['objects']:
                if o['type'] not in(23,24,25): continue
                g=bytes.fromhex(o['raw'])[0x63]
                if by.get(g): G.append([g,round(o['pos'][0],3),round(o['pos'][2],3),by[g][0]])
            if G: L[r]=G
        if L: out.append((b['area']+'%04d'%mp,{'source':s,'zone':z,'r':L}))
    return out
if __name__=='__main__':
    live=json.load(open('E:/PSU backups/psuteam-scratch/live.json',encoding='utf-8'))['PSU-Missions']; use={b['map'][6:12] for n in live if n.endswith(' - Blocks') for b in live[n]}
    MAP=json.load(open(B+'out/map.json',encoding='utf-8'))
    out=collections.defaultdict(list); 
    with cf.ProcessPoolExecutor(8) as ex:
        for res in ex.map(one,sorted(glob.glob(C+'*.json.gz')),chunksize=4):
            for c,x in res: out[c].append(x)
    json.dump(out,open(B+'data/sega_groups.json','w'),separators=(',',':')); print(len(out),'maps',sum(map(len,out.values())),'blocks',os.path.getsize(B+'data/sega_groups.json'))
