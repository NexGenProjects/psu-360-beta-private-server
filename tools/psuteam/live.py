"""The live missions as they were when dumped (E:/PSU backups/psuteam-scratch/live.json). `python live.py dump` asks the live database once, reads only. In code: from live import L; L['Missions'], L['<mission> - Enemies'], BOX['<mission>'], DROP['<mission> - C'] (PSU team, added 2026-12-25)"""
import sys,json,os
P='E:/PSU backups/psuteam-scratch/live.json'
if __name__=='__main__' and 'dump' in sys.argv:
    sys.path.insert(0,'E:/psu-work/psuteam/repo/tools'); from mission_drops import Mongo; mg=Mongo('127.0.0.1',27017); o={}
    for db in('PSU-Missions','PSU-Boxes','PSU-Drops'): o[db]={c:mg.find(db,c) for c in mg.collections(db) if not c.startswith('system.') and '(Infinity)' not in c}
    json.dump(o,open(P+'.new','w',encoding='utf-8'),ensure_ascii=False,default=str); os.replace(P+'.new',P); print({k:len(v) for k,v in o.items()},os.path.getsize(P))
_=json.load(open(P,encoding='utf-8')); L,BOX,DROP=_['PSU-Missions'],_['PSU-Boxes'],_['PSU-Drops']
