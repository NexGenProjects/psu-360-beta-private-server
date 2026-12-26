"""live.json with both tools' changes made in memory, as files for a practice server without a database (PSU_TEST_MISSIONS): before.json, after.json; and live-after.json in live.json's own form"""
import sys,json,copy,runpy,glob,os
exec(open('E:/psu-work/psuteam/data/dry.py',encoding='utf-8').read().split("D.Mongo=M")[0]); D.Mongo=M; O='E:/PSU backups/psuteam-scratch/data/'; os.makedirs(O,exist_ok=True)
keep=lambda c:'(Infinity)' not in c
def out(f): json.dump({'lists':{c:([m for m in r if keep(m['_id'])] if c=='Missions' else r) for c,r in S['PSU-Missions'].items() if r and keep(c)},'boxes':{c:r for c,r in S['PSU-Boxes'].items() if r}},open(O+f,'w',encoding='utf-8'),ensure_ascii=False)
out('before.json')
for t in('set_waves_all','fill_box_drops'):
    sys.argv=[t,'go','PSUCopyDry']; runpy.run_path('E:/psu-work/psuteam/repo-data/tools/psuteam/%s.py'%t,run_name='__main__')
[os.remove(f) for f in glob.glob('E:/PSU backups/*PSUCopyDry*.json')]
json.dump(S,open(O+'live-after.json','w',encoding='utf-8'),ensure_ascii=False)
for m in S['PSU-Missions']['Missions']:
    for r in m.get('ranks') or []: r.update(requiredLevel=0,enemyLevel=1,hpPercent=1)      # for the test player only
out('after.json')
