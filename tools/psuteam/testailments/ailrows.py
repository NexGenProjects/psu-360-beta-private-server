"""The practice mission of ailbot.py: Card Check with six creatures whose attacks carry the ailments, enemy level 70 and a tenth of the damage, for six (added 2026-12-26). usage: ailrows.py <rows file to write> [players]
players: for playerailbot.py, six creatures of known STA and immunity with much health"""
PL = ['players'] == __import__('sys').argv[2:3]
import sys, json
r = json.load(open('E:/psu-work/lumia/scenes/work/card_rows.json', encoding='utf-8')); K = 'Card Check'; r['lists'] = {k: v for k, v in r['lists'].items() if k == 'Missions' or k.rsplit(' - ', 1)[0] == K}
r['lists']['Missions'] = [m for m in r['lists']['Missions'] if m['_id'] == K]
for q in r['lists']['Missions'][0]['ranks']: q.update(requiredLevel=0, enemyLevel=70, damagePercent=10, hpPercent=4000 if PL else 100, partyMin=1, partyMax=6)
r['lists']['Missions'][0]['objects'] = [{'id': 'b1-heal-1', 'block': 1, 'kind': 'heal', 'model': 3, 'x': 627.3, 'y': -88.65, 'z': 98.5, 'facing': 0.0, 'locked': True, 'scale': 1.0}]      # padailbot.py's pad
v = r['lists'][K + ' - Enemies']; first = sorted((x for x in v if x['block'] == 1), key=lambda x: x['_id'])[0]
first['enemies'] = [{'enemy': e, 'count': 1, 'level': 70} for e in (('vahra', 'bug', 'polty', 'koltova', 'delsaban', 'gohma-dilla') if PL else ('ageeta', 'olgohmon', 'hiru-vol', 'seedmagashi', 'seedardite', 'seedguardian-sh'))]; first['waves'] = [{'enemies': first['enemies']}]
r['lists'][K + ' - Enemies'] = [first] + [x for x in v if x['block'] != 1]; json.dump(r, open(sys.argv[1], 'w', encoding='utf-8'))
