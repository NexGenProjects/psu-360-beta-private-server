# traps.sh <port> <solo|duo> <whole|traps> <mission;mission> [rank]: trapset.py on a copy with the lists in it
. $(dirname $0)/server.sh; DB=PSUCopyPsutD$1; IFS=';' read -ra L <<< "$4"; python -X utf8 $HERE/copydb.py $DB "${L[@]}" >/dev/null
python -X utf8 $HERE/../mission_sets.py go "${L[@]}" --base $DB $([ $3 = traps ] && echo --only traps) | grep -a "written\|wants\|not ready" | cut -c1-200; python -X utf8 $HERE/../fill_box_drops.py go $DB >/dev/null 2>&1
up $1 $DB; timeout ${T:-560} python -B -X utf8 $HERE/trapset.py $2 $DB "$4" ${5:-C} > $H/res/bot-$1.txt 2>&1; echo "== $1 $2 $3: exit $?"; grep -a "^PASS\|^FAIL\|!!\|left\|Error\|Bad\|FAIL" $H/res/bot-$1.txt | cut -c1-${W:-700} | tail -${N:-14}; down; python -X utf8 $HERE/copydb.py $DB drop
