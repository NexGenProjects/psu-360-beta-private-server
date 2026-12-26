"""The numbers, mark words and hit numbers our zone files give their objects, by Sega's table (8203F5E0), against those the real game named in the user's own logs (0F0A identities). A block counts as the same file
when every object the game named in it is there by number and type. usage: handles.py <database base> <mission;...>     (server: server.sh; added 2026-12-25)"""
import os,sys,re,glob,struct,collections
sys.argv=[sys.argv[0],'plain']+sys.argv[1:]; NAMES=sys.argv[3].split(';')
F=glob.glob('E:/PSU backups/old-logs-PSUPrivateServer/server-202612*.log')+[os.environ['LOCALAPPDATA']+'/PSUPrivateServer/server.log']+glob.glob(os.environ['LOCALAPPDATA']+'/PSUPrivateServer/logs/server-*.log'); S=collections.defaultdict(set)
for f in sorted(F):
    for l in open(f,encoding='utf-8',errors='replace'):
        m=re.search(r'object event: type (\d+) action (\d+) id ([0-9A-F]{48})',l)
        if m: z,g,n,mp,w,_,h,t=struct.unpack('<HHHHHHIH',bytes.fromhex(m[3])[:18]); S[mp,re.sub(r'.*server','server',f)].add((n,int(m[1]),w,h))
SRC=open('E:/psu-work/psuteam/repo/tools/psuteam/testtraps/player.py',encoding='utf-8').read(); same=0
for NAME in NAMES:
    G=dict(NAME_ARG=NAME); sys.argv[3]=NAME; exec(compile(SRC,'player','exec'),G)
    s=G['Player']('HANDLES',G['X']); s.to_counter(); s.start()
    for n,b in enumerate(G['BLOCKS'],1):
        s.arrive(n,None if n==1 else 0); O={o['i']:o for o in s.O}; mp=int(re.search(r'(\d+)_\d+$',b['map'])[1])
        for (m,f),l in S.items():
            if m!=mp or not all(i in O and O[i]['t']==t for i,t,w,h in l): continue
            bad=[(i,t,'game word %X hits %X'%(w,h),'ours %s %X'%(O[i]['word'],O[i]['h'])) for i,t,w,h in l if (0xFFFF if O[i]['word'] is None else O[i]['word'])!=w or O[i]['h']!=h]
            same+=not bad; print('%s block %d (%s), %s: %d objects %s'%(NAME,n,b['map'],f,len(l),bad or 'as the game names them: types %s'%dict(collections.Counter(x[1] for x in l))))
    s.N['g'].close()
print('PASS' if same else 'FAIL',same,'visits agree')
