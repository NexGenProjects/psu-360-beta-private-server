# look.sh <port> <whole|traps> <file with names> <from> <to>: every block of these missions entered once: the list whole in its file, the file under 61 KB
cd $(dirname $0); L=$(sed -n "$4,$5p" $3 | tr -d '\r' | paste -sd';'); T=2400 N=80 W=160 bash traps.sh $1 look $2 "$L" > /e/psu-work/psuteam/traps/res/look-$2-$4.txt 2>&1
