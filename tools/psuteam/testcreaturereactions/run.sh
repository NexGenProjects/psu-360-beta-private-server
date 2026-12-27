# run.sh <server exe> players | noplayers [port] : reactbot.py on a practice server of its own (testailments/run.sh starts it); noplayers: an exe built with damage_rules reactions_from_players 0 (added 2026-12-26)
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); BOT=../testcreaturereactions/${BOT:-reactbot} bash $HERE/../testailments/run.sh "$1" $2 ${3:-47320}
