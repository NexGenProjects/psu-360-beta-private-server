"""what waits for a fight (doors, fences, ways on) in the played missions, beside what the servers' logs say came open. usage: doors.py <layout tag>"""
import json,glob,re,sys,subprocess,collections
d=json.load(open('E:/PSU backups/psuteam-scratch/data/after.json',encoding='utf-8'))['lists']; tag=sys.argv[1]; opened=set(); played=set(); warn=collections.Counter()
for f in glob.glob('E:/psu-work/psuteam/data/srv/all%s-*/server.log'%tag):
    for l in subprocess.run(['C:/Program Files/Git/usr/bin/grep.exe','-aE',r'INFO (the way on|laser fence|door) .*(opens|comes out): .* is down| WARN | ERR',f],capture_output=True,text=True,encoding='utf-8',errors='replace').stdout.splitlines():
        m=re.search(r'INFO (?:the way on|laser fence|door) (\S+) (?:opens|comes out)',l)
        if m: opened.add(m[1])
        else: warn[re.sub(r'^[\d:.]+ ','',l)[:190]]+=1
    played|={m for m in re.findall(r'^PASS .*? (?:fights without|without) (.*?) C layout',open(f.replace('server.log','bot.txt'),encoding='utf-8',errors='replace').read(),re.M)}
slug=lambda n:re.sub('-+','-',''.join(c if c.isalnum() else '-' for c in n.lower())).strip('-'); miss=[]; n=0; boss={r['place'] for r in json.load(open('E:/psu-work/psuteam/repo-data/sheets/bosses.json',encoding='utf-8'))['rows']}; away=0
for m in d['Missions']:
    if m['_id'] not in played: continue
    for x in d.get(m['_id']+' - Doors',[])+(m.get('fences') or []):
        if x.get('afterFight'):
            if slug(m['_id'])+'-%s'%x['block'] in boss: away+=1; continue      # a real boss, no fight of ours
            n+=1; i=slug(m['_id'])+'-'+str(x.get('_id') or x.get('id'))
            if i not in opened and not any(o.endswith('-'+str(x.get('_id') or x.get('id'))) and o.startswith(slug(m['_id'])) for o in opened): miss.append(i)
print(len(played),'missions played;',n,'doors, fences and ways on wait for a fight;',n-len(miss),'came open (',away,'more wait for a real boss: not played); not:',miss[:30]); print('warnings and errors:',dict(warn))
