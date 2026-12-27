"""Character levels past 200 in the game's own program, from sheets/levels.json (added 2026-12-26). Used by gen.py and preflight.py.

rows(sheet) gives no rows while the cap in use is 200 or less, so the program is then as it was. Every row changes words in place;
no free memory is used, and tools/patch_check.py compares each original with the game.

Where a player's level is (psu_demo.pe):
 - the character block, +0xA4 (user +0x554): 16 bits, and so are the party list's copy (row +0x50), the party windows (S2C 170E) and the
   level limit (S2C 0222). Only the clamps to 200 stood in the way of 201 and up.
 - the stat table (0x110 bytes, 823AA968), +0xC: 8 bits, set in one place (823A9C20, at most 200). Enemies use the same table, and their
   hits look their level up by this byte (823AD110, 823AD9A4). So the byte stays exactly as it was, at most 200, and the whole level goes
   beside it, 16 bits at +0xE: free bytes, zeroed with the table (823AA97C/823AA980) and passed as they are by its byte swap (82170A90).
 - what cut a level to 8 bits on its way to the screen: the player bar (82233590, 822A9100, 822A9108), the name over a player
   (822B0B74, through 821704C0) and the character list (a row's byte +4; now 16 bits at its free +6)."""
import json
import os

LIMIT = 300                 # the most levels the rows below allow; levels.json has as many rows
OLD = 200                   # the program's own limit
EXP_TOP = 999999999         # the most XP the program takes with these rows (99999999 before); one more stands for "no next level"

SOURCE = 'psu_demo.pe; tools/level_patch.py (2026-12-26)'


def cap(sheet):
    """The highest level in use under level_rules 'aoti'; 100 under 'beta'."""
    return sheet.get('aoti_level_cap', OLD) if sheet.get('level_rules', 'beta') == 'aoti' else 100


def _table():
    """(id, address, words before, words after, what for)."""
    n = LIMIT
    return [
        ('store', 0x823A9C20, [0x548B063E, 0x2B0B00C8, 0x40990008, 0x388000C8, 0x9883000C, 0x4E800020],
         [0xB083000E, 0x2B0400C8, 0x40990008, 0x388000C8, 0x9883000C, 0x4E800020],
         'the stat table\'s level: sth r4,0xE(r3) keeps the whole level beside the byte at +0xC, which stays at most 200 as before (enemies and their hits read the byte)'),
        ('store-player', 0x823D53D4, [0x5564063E], [0x5564043E], 'a player\'s level goes to 823A9C20 as 16 bits (clrlwi r4,r11,16; was 24)'),
        ('read', 0x821704D8, [0x38600001, 0x48000008, 0x8863000C, 0x38210060, 0x8181FFF8, 0x7D8803A6, 0x4E800020, 0],
         [0x38600101, 0x4800000C, 0x8063000C, 0x5463403E, 0x38210060, 0x8181FFF8, 0x7D8803A6, 0x4E800020],
         'the level of anyone\'s stat table: the low byte is the byte of before (all callers but one read only that), the 16 bits above it are the whole level'),
        ('name-plate', 0x822B0B88, [0x57C7063E], [0x57C7C43E], 'the "LV" over a player takes the whole level (bits 8-23 of 821704C0\'s answer)'),
        ('limit', 0x823D5608, [0x2B0B00C8], [0x2B0B0000 | n], 'the server\'s level limit (0222) is taken up to %d; past the clamp the game used level 1' % n),
        ('exp-top-hi', 0x823DC7E8, [0x3D6005F5], [0x3D600000 | EXP_TOP >> 16], 'the level that XP gives (823DC7D8): XP up to %d is taken (was 99999999)' % EXP_TOP),
        ('exp-top-lo', 0x823DC7F0, [0x616BE0FF], [0x616B0000 | EXP_TOP & 0xFFFF], 'the lower half of that number'),
        ('from-exp', 0x823DC818, [0x2B0B00C8], [0x2B0B0000 | n], 'the level that XP gives: a level up to %d may be asked' % n),
        ('from-exp-end', 0x823DC860, [0x2B1D00C8], [0x2B1D0000 | n], 'the level that XP gives: the search ends at level %d' % n),
        ('exp-of-level', 0x823DE364, [0x2B1F00C8], [0x2B1F0000 | n], 'the XP of a level (823DE340): rows up to %d' % n),
        ('exp-none-hi', 0x823DE398, [0x3C6005F5], [0x3C600000 | EXP_TOP + 1 >> 16], 'the XP of the level after the last: %d, no XP reaches it (was 100000000)' % (EXP_TOP + 1)),
        ('exp-none-lo', 0x823DE39C, [0x6063E100], [0x60630000 | EXP_TOP + 1 & 0xFFFF], 'the lower half of that number'),
        ('exp-after-last', 0x823DE3A4, [0x2B1F00C9], [0x2B1F0000 | n + 1], 'the level after the last is %d (was 201)' % (n + 1)),
        ('stats-of-level', 0x823DE3E8, [0x2B0B00C7], [0x2B0B0000 | n - 1], 'HP and stats of a level (823DE3C8): rows up to %d' % n),
        ('bar', 0x82233594, [0x5563063E], [0x5563043E], 'a player\'s level (user +0x554) is answered as 16 bits'),
        ('bar-party', 0x822A9100, [0x5463063E], [0x5463043E], 'the player bar\'s level, a party member\'s: 16 bits'),
        ('bar-draw', 0x822A9108, [0x5464063E], [0x5464043E], 'the player bar\'s level: 16 bits (822A80C8 draws three digits)'),
        ('partner-leader', 0x8231A534, [0x547D063E], [0x547D043E], 'a computer partner\'s level follows the leader\'s: 16 bits'),
        ('partner-top', 0x8231A574, [0x2F0B00C8], [0x2F0B0000 | n], 'a computer partner that follows the leader: at most level %d' % n),
        ('partner-top-li', 0x8231A57C, [0x386000C8], [0x38600000 | n], 'the same'),
        ('partner-given', 0x8231A598, [0x2B0B00C8], [0x2B0B0000 | n], 'a computer partner of a given level: at most level %d' % n),
        ('partner-given-li', 0x8231A5A0, [0x3BE000C8], [0x3BE00000 | n], 'the same'),
        ('partner-seat-leader', 0x8231AFFC, [0x546A063E], [0x546A043E], 'a computer partner\'s party seat: the leader\'s level as 16 bits'),
        ('partner-seat-top', 0x8231B034, [0x2F0B00C8], [0x2F0B0000 | n], 'a computer partner\'s party seat: at most level %d' % n),
        ('partner-seat-top-li', 0x8231B03C, [0x388000C8], [0x38800000 | n], 'the same'),
        ('partner-remark', 0x82313590, [0x546B063E], [0x546B043E], 'a computer partner\'s word on how strong a creature is beside the leader: 16 bits'),
        ('partner-average', 0x8231E4F8, [0x546B063E], [0x546B043E], 'the players\' average level, for computer partners: each level as 16 bits'),
        ('partner-average-keep', 0x8231E518, [0x57CB083E, 0x7D5EFBD6, 0x396BFFFF, 0x0CDF0000, 0x7FEB5878, 0x0CABFFFF],
         [0x60000000, 0x7D5EFBD6, 0x2F0A00C8, 0x0CDF0000, 0x40990008, 0x394000C8],
         'that average is kept in a byte beside the creatures\' (whose levels stop at 200): at most 200, where 256 would have become 0'),
        ('list-row-story', 0x821630EC, [0x99410064], [0xB1410066], 'the character list\'s row: the level as 16 bits at the row\'s free +6 (was a byte at +4)'),
        ('list-row-1', 0x8216DA7C, [0x99610064], [0xB1610066], 'the same for another list'),
        ('list-row-2', 0x8216DB04, [0x99610084], [0xB1610086], 'the same'),
        ('list-row-3', 0x8216EB98, [0x99610064], [0xB1610066], 'the same'),
        ('list-row-4', 0x8216EC28, [0x99610084], [0xB1610086], 'the same'),
        ('list-draw', 0x822D7DC0, [0x88DE00BC], [0xA0DE00BE], 'the character list writes "LV" from there'),
    ]


def rows(sheet):
    if cap(sheet) <= OLD:
        return []
    out = []
    for name, at, old, new, why in _table():
        assert len(old) == len(new)
        out.append({'id': 'levels-300-' + name, 'type': 'bytes', 'address': '0x%08X' % at, 'value': ''.join('%08X' % w for w in new), 'max_len': 4 * len(new),
                    'original': ''.join('%08X' % w for w in old), 'purpose': 'Levels past %d: %s. Only while sheets/levels.json aoti_level_cap is over %d.' % (OLD, why, OLD), 'source': SOURCE})
    return out


def problems(sheet, others=()):
    """The cap within what the rows allow, and no row on another patch row's bytes (a list of messages)."""
    out, mine = [], rows(sheet)
    if cap(sheet) > LIMIT:
        out.append('levels / aoti_level_cap: at most %d (tools/level_patch.py)' % LIMIT)
    for r in mine:
        a, b = int(r['address'], 16), int(r['address'], 16) + r['max_len']
        for o in others:
            if not str(o['id']).startswith('levels-300-') and a < int(o['address'], 16) + max(1, o.get('max_len') or 4) and int(o['address'], 16) < b:
                out.append('%s and %s write the same bytes' % (r['id'], o['id']))
    return out


if __name__ == '__main__':
    sheet = json.load(open(os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets', 'levels.json'), encoding='utf-8'))
    for r in rows(dict(sheet, aoti_level_cap=LIMIT)):
        print(r['id'], r['address'], r['original'], '->', r['value'])
