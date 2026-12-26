# allwaves.sh <servers> <layout or -> : every mission of ours that is switched on and has fights, spread over some servers
cd /e/psu-work/psuteam/data; . /e/psu-work/env.sh; K=$1; LAY=$2
python -B -X utf8 - $K $LAY <<'P' | tr -d '\r' > lists-$LAY.txt
import sys,json; k=int(sys.argv[1]); d=json.load(open('E:/PSU backups/psuteam-scratch/data/after.json',encoding='utf-8'))['lists']
M=[m['_id'] for m in d['Missions'] if m.get('enabled') and not m['_id'].endswith(' Story') and d.get(m['_id']+' - Enemies') and (sys.argv[2]=='-') != bool(d.get(m['_id']+' - Layouts'))]
for i in range(k): print(';'.join(M[i::k]))
P
i=0; while read -r L; do i=$((i+1)); T=2400 N=25 bash waves.sh all$LAY-$i $((52100+i*4)) $LAY "$L" > res-$LAY-$i.txt 2>&1 & done < lists-$LAY.txt; wait; cat res-$LAY-*.txt
