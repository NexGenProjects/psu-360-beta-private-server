# handles.sh: handles.py on the blocks the user's own game has been in
. $(dirname $0)/server.sh; DB=PSUCopyPsutDh; L=("Annihilation" "Fight for Food (Network)" "The Mask 2 Story" "Rescuing Hyuga 1 Story" "Valley of Suspicion 1 Story" "Desert's End 1 Story" "Desert's End 2 Story" "The Mask 1 Story"); python -X utf8 $HERE/copydb.py $DB "${L[@]}"
up 52104 $DB; N=$(IFS=';'; echo "${L[*]}"); timeout 500 python -B -X utf8 $HERE/handles.py $DB "$N" 2>&1 | cut -c1-600; down; python -X utf8 $HERE/copydb.py $DB drop
