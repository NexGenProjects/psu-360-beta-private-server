"""The Mission Disc (0B021C00, sheets/infinity_discs.json) in the game's own files (added 2026-12-25). Dev tool, never shipped. It takes Sega's next empty place among the 0B02 tickets
("Dummy29", ItemGeneralText group 23 line 28) the way tools/room_ticket.py took "Dummy28" for the Room Upgrade Ticket, with that tool's own readers, writers, checks and backups, so it needs
it (and its small change of pc_items.py) in this checkout. It adds to the files as it finds them, with the room tickets in or not; taking either out leaves the other.
usage: python -X utf8 tools/disc_item.py check | go | undo [--data <DATA folder, the game's by default>] [--dry] [--locked]
check: exit 1 while the disc is not (or not wholly) in the files. go: closes nothing and asks nothing; the game must be closed. undo: Sega's empty place again.
After go, "on": true in sheets/infinity_discs.json, tools/gen.py and a server build bring the discs; before undo switch them off."""
import json, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
try:
    import room_ticket as T
except ImportError:
    raise SystemExit('tools/room_ticket.py is not here: merge the My Room tickets (branch room-upgrade) first')
D = json.load(open(os.path.join(HERE, '..', 'sheets', 'infinity_discs.json'), encoding='utf-8'))
DISC = T.Ticket(D['item'], D['item_name'], D['price'], 'a new item in Sega\'s empty place 28 of the remodeling tickets',
    {'AE': D['item_name'], 'F': 'Disque de mission', 'G': 'Missionsdisk'},
    {'AE': "A disc with the code\nof a mission. Hand it\nin at the Code Counter\nin Clad 6's control\nroom.",
     'F': "Un disque avec le code\nd'une mission. À rendre\nau comptoir des codes\ndans la salle de\ncontrôle de Clad 6.",
     'G': 'Eine Disk mit einem\nMissionscode. Gib sie\nam Code-Schalter im\nKontrollraum von\nClad 6 ab.'})
T.TICKETS, T.CODES, T.NUMBERS, T.DUMMY = [DISC], [DISC.code], [T.number(DISC.code)], 'Dummy29'
T.KEPT, T.TAG = 'Mission disc backup', 'tools/disc_item.py'
T.prices = lambda: {DISC.code: DISC.price}


def main():
    a = sys.argv[1:]
    if not a or a[0] not in ('check', 'go', 'undo'): raise SystemExit(__doc__)
    data = a[a.index('--data') + 1] if '--data' in a else T.GAME_DATA
    if a[0] == 'go': T.install(data, '--dry' in a, '--locked' in a)
    elif a[0] == 'undo': T.undo(data, '--dry' in a, '--locked' in a)
    else:
        T.P.DATA = data
        g = T.Game(data)
        for l in T.LANGS: print(l, repr(g.name(l, DISC.code)), repr(g.explanation(l, g.entry(DISC.code))))
        lack = T.add(g)
        print('the disc is in the files' if not lack else 'the disc is not in:\n  ' + '\n  '.join(lack))
        sys.exit(bool(lack))


if __name__ == '__main__': main()
