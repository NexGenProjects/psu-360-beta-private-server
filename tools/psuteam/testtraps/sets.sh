# sets.sh <port> <solo|duo|plain> <mission;mission> [rank]: test/setbot.py on a copy with the whole lists in it (plain: without)
. $(dirname $0)/server.sh; DB=PSUCopyPsutD$1; IFS=';' read -ra L <<< "$3"; python -X utf8 $HERE/copydb.py $DB "${L[@]}" >/dev/null
[ $2 = plain ] || python -X utf8 $HERE/../mission_sets.py go "${L[@]}" --base $DB | grep -a "written\|not ready\|played on" | cut -c1-240
up $1 $DB; timeout ${T:-560} python -B -X utf8 $HERE/../test/setbot.py $2 $DB "$3" ${4:-C} > $H/res/set-$1.txt 2>&1; echo "== $1 $2: exit $?, $(grep -ac ^PASS $H/res/set-$1.txt) passed"; grep -a "^PASS\|FAIL\|Error\|Bad" $H/res/set-$1.txt | cut -c1-300 | tail -${N:-14}; down; python -X utf8 $HERE/copydb.py $DB drop
