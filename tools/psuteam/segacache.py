"""Every Sega mission file the imported missions come from, in one form, read once (PSU team, added 2026-12-25). read only on Sega's files.
Writes E:/PSU backups/psuteam-scratch/cache/<source>.json.gz: {quest, source, texts, zones[], warps[], start, leave, fail, blocks: {"zone,map": {area, layouts: {r: {objects, enemies}}}}, scripts: {zone: {routine: [words, links]}}, ztexts}
sources: pc<quest id> (Clementine patch, little-endian raws turned nowhere: 'end' says which), full<pack id> (360 full game). usage: segacache.py pc|full [n of m]"""
import sys,os,json,gzip,re,glob; A=sys.argv[1:]; sys.argv=['x']
R='E:/psu-work/psuteam/repo/tools'; sys.path.insert(0,R); os.chdir(R)
import patch_missions as PM, quests as Q, online_lobbies as OL, quests360 as Q3, afs as AFS
OUT='E:/PSU backups/psuteam-scratch/cache/'; os.makedirs(OUT,exist_ok=True)
sys.path.insert(0,'E:/psu-work/lumia/scenes/tools')
import pcscript as S
J=json.load(open('E:/psu-work/lumia/scenes/work/pcquests.json',encoding='utf-8'))
def raws(o): o=dict(o); o['raw']=o['raw'].replace(' ',''); return o
def one(path,src,ext,pkg,lv,read_en):
    ents={n:(o,s) for n,o,s in AFS.afs(path)}; fh=open(path,'rb')
    def rd(n): o,s=ents[n]; fh.seek(o); return pkg(fh.read(s))
    lang='ae'; qp=rd('quest_ae.nbl'); q=Q3.read_quest(qp['quest'+ext]); text=Q3.text_lines(qp['text.bin'].d) if 'text.bin' in qp else []
    res=Q3.text_lines(qp['text_result.bin'].d) if 'text_result.bin' in qp else []
    d={'source':src,'quest':q['quest_id'],'path':path,'texts':text,'result':res,'zones':q['zones'],'warps':q['warps'],'start':q['start'],'leave':q['leave'],'fail':q['fail'],'reward':q['reward'],'party':q['party'],'options':q['options'],'blocks':{},'scripts':{},'ztexts':{},'files':{}}
    for nm in sorted(ents):
        m=re.match(r'zone(\d+)_ae\.nbl$',nm)
        if not m: continue
        z=int(m[1]); zp=rd(nm); d['files'][z]=sorted(zp)
        for n in zp:
            m=re.match(r'set\d*_r(\d+)\.rel$',n)
            if not m: continue
            r=int(m[1]); area,maps=Q.read_set(zp[n])
            for mp,mm in maps.items():
                b=d['blocks'].setdefault('%d,%d'%(z,mp),{'area':Q.AREAS[area],'layouts':{}})
                en=zp.get('enemy%02d_%04d_r%d%s'%(0,mp,r,ext)) or zp.get('enemy%02d_%04d_r%d%s'%(z,mp,r,ext))
                b['layouts'][r]={'objects':[raws(o) for o in mm['objects']],'enemies':read_en(en,lv) if en else []}
        if 'script.bin' in zp:
            try: d['scripts'][z]={n:[list(w),{str(k):v for k,v in l.items()}] for n,(w,l) in S.routines(zp['script.bin'].d).items()}
            except Exception as e: d['scripts'][z]={'!':[[],{'0':repr(e)}]}
        if 'text.bin' in zp: d['ztexts'][z]=Q3.text_lines(zp['text.bin'].d)
    gzip.open(OUT+src+'.json.gz','wt',encoding='utf-8',compresslevel=4).write(json.dumps(d,ensure_ascii=False,default=str)); return len(d['blocks']),sum(len(x) for x in d['scripts'].values())
if __name__=='__main__':
    t=PM.lvtable()[0]; k,n=(int(A[1]),int(A[2])) if len(A)>1 else (0,1)
    if A[0]=='pc': L=[('pc'+q,S.PC+'/'+J[q][0]['file']) for q in sorted(J) if J[q]]
    else:
        D='E:/Emulators/Xbox 360/Import Into PSU Private EMU Later/Phantasy.Star.Universe.USA.X360-ZTM/DATA/Quest/'; L=[('full'+f[:-4],D+f) for f in sorted(os.listdir(D)) if f.startswith('xf_qe_') and f.endswith('.afs')]
    seen={}; bad=0
    for src,p in L[k::n]:
        if os.path.exists(OUT+src+'.json.gz'): continue
        try: one(p,src,'.xnr' if A[0]=='pc' else '.ynr',OL.package if A[0]=='pc' else Q3.package,t if A[0]=='pc' else Q3.load_lvtable(PM.OM.GAME_DATA),Q.read_enemies if A[0]=='pc' else Q3.read_enemies)
        except BaseException as e: bad+=1; print(src,repr(e)[:160])
    print(len(L[k::n]),'files',bad,'bad')
