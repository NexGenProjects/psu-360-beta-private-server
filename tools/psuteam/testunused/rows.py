"""The practice mission of unusedbot.py: Card Check with ten creatures of level 80 that drop unused weapons, four times their health (added 2026-12-26). usage: rows.py <rows file to write> [level]"""
import json, sys
LEVEL = int(sys.argv[2]) if len(sys.argv) > 2 else 80
r = json.load(open('E:/psu-work/lumia/scenes/work/card_rows.json', encoding='utf-8')); K = 'Card Check'; r['lists'] = {k: v for k, v in r['lists'].items() if k == 'Missions' or k.rsplit(' - ', 1)[0] == K}
r['lists']['Missions'] = [m for m in r['lists']['Missions'] if m['_id'] == K]
for q in r['lists']['Missions'][0]['ranks']: q.update(requiredLevel=0, enemyLevel=LEVEL, damagePercent=10, hpPercent=400, partyMin=1, partyMax=6)
v = r['lists'][K + ' - Enemies']; first = sorted((x for x in v if x['block'] == 1), key=lambda x: x['_id'])[0]
first['enemies'] = [{'enemy': e, 'count': 1} for e in ('svaltus', 'shagreece', 'gaozoran', 'delsaban', 'sendillan', 'drua-gohra', 'vahra', 'polty', 'koltova', 'pannon')]; first['waves'] = [{'enemies': first['enemies']}]
r['lists'][K + ' - Enemies'] = [first] + [x for x in v if x['block'] != 1]; json.dump(r, open(sys.argv[1], 'w', encoding='utf-8'))
