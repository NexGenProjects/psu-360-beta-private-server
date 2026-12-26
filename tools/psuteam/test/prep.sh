# prep.sh <database base> <install 0|1> <missions...>: a copy, the lists in it (tool), the server's own lists filled
. /e/psu-work/env.sh; export PYTHONIOENCODING=utf-8 PYTHONDONTWRITEBYTECODE=1; cd /e/psu-work/psuteam/sets; DB=$1; I=$2; shift 2; python copydb.py $DB "$@"
[ $I = 1 ] && python E:/psu-work/psuteam/repo-sets/tools/psuteam/mission_sets.py go "$@" --base $DB | tail -3 | cut -c1-250
exit 0
