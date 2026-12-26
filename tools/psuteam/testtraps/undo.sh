# undo.sh: traps alone, the whole list over them, drops; all undone again: every row as before (added 2026-12-25)
. $(dirname $0)/server.sh; DB=PSUCopyPsutDu; L=("Hill of Spores 2" "Valley of Suspicion 2" "HIVE Clean-up 1" "Desert Goliath 2" "White Beast 2"); python -X utf8 $HERE/copydb.py $DB "${L[@]}"; cd $HERE/..
S(){ python -X utf8 - $DB <<'P'
import sys,json,hashlib; sys.path[:0]=['E:/psu-work/psuteam/repo/tools']
from mission_drops import Mongo
mg=Mongo('127.0.0.1',49709); D=sys.argv[1]; o={}
for d in('-Missions','-Boxes','-Drops'):
    for c in sorted(mg.collections(D+d)):
        r=sorted(json.dumps(x,sort_keys=True,default=str) for x in mg.find(D+d,c))
        if r: o[d+c]=r
print(hashlib.md5(json.dumps(o,sort_keys=True).encode()).hexdigest(),sum(map(len,o.values())),'rows')
P
}
f(){ grep -a "old values" | sed 's/old values: //' | tr -d '\r'; }
S; A=$(python -X utf8 mission_sets.py go "${L[@]}" --only traps --base $DB | f); S; B=$(python -X utf8 mission_sets.py go "${L[@]}" --base $DB | f); S; C=$(python -X utf8 fill_box_drops.py go $DB | grep -ao "E:/PSU backups/[^\"' ]*json" | tail -1); S
echo "undo $C"; python -X utf8 fill_box_drops.py undo "$C" $DB | tail -1 | cut -c1-200; S; python -X utf8 mission_sets.py undo "$B" | tail -1; S; python -X utf8 mission_sets.py undo "$A" | tail -1; S; rm -f "$A" "$B" "$C"; python -X utf8 testtraps/copydb.py $DB drop
