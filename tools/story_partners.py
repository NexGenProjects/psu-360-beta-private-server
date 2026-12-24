"""Writes sheets/story_partners.json (added 2026-12-23): who fights beside the player in a story mission's blocks, as the original zone scripts put them in the team
(EVENT.entr_unit<map>: apc.create, apc.team_into), and each one's look and weapon from the beta's own partner files (ga_apc_chara.nbl Chara_aNN, ga_apc_itempack.nbl
Item_aNN). Reads the game folder, writes only the sheet. usage: python tools/story_partners.py"""
import json, os, re, struct
import nbl
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DATA = "E:/Emulators/Xbox 360/Xenia PSU Private EMU/content/0000000000000000/534507E9/00080000/273E47091D5AA1211C9D63C11D5BC4FCC0DE7D7553/DATA/"
DEV = 'E:/Emulators/Xbox 360/Xenia PSU Private EMU/dev/'
WHO = {1: 'Hyuga Ryght', 3: 'Leo Berafort', 4: 'Lucaim Nav', 5: 'Maya Shidow', 6: 'Tonnio Rhima', 7: 'Lou', 12: 'Liina Sukaya', 18: 'Lumia Waber', 21: 'Kanal', 25: 'Laia Martinez', 33: 'Ethan Waber'}
OWN, ZONE, SURE = 'read in this block\'s own script', 'the script puts them in the team in this zone on another map', 'our own stand-in, not from Sega\'s files'
# mission: [(block, who, how it is known)]
TEAMS = {
    'The Mask 1': [(1, [25], OWN), (2, [25], OWN)],
    'The Mask 2': [(1, [25], OWN), (2, [25], OWN), (3, [25], OWN)],
    "Desert's End 1": [(1, [25, 7], ZONE), (2, [25, 7], OWN)],
    "Desert's End 2": [(1, [25, 7], ZONE), (2, [25, 7], OWN), (3, [25, 7], ZONE), (4, [25, 7], OWN)],
    'HIVE Clean-up 1': [(1, [25, 1], OWN), (2, [25, 1], ZONE)],
    'HIVE Clean-up 2': [(1, [25], ZONE), (2, [25], OWN), (3, [25], ZONE)],
    'Shadow Conspiracy 1': [(1, [25, 5], OWN), (2, [25, 5], ZONE)],
    'Shadow Conspiracy 2': [(1, [25, 5], OWN)],
    'Valley of Suspicion 1': [(1, [25, 4], OWN), (2, [25, 4], ZONE)],
    'Valley of Suspicion 2': [(1, [25, 4], OWN), (2, [25, 4], ZONE)],
    'Rescuing Hyuga 1': [(1, [25], OWN)],
    'Rescuing Hyuga 2': [(1, [25, 5], OWN), (2, [25, 5], ZONE)],
    'Protect the Festa 1': [(2, [25, 3], OWN), (3, [25, 3], ZONE)],
    'Protect the Festa 2': [(1, [25, 3], OWN), (2, [25, 3], ZONE)],
    'Flash of Ruin 1': [(1, [25, 33], OWN), (2, [25, 33], ZONE)],
    'Flash of Ruin 2': [(1, [25, 21], OWN)],
    'Price of Genocide 1': [(1, [25, 6], OWN), (2, [25, 6], OWN), (3, [25, 6], OWN)],
    'Price of Genocide 2': [(1, [25, 6], OWN), (2, [25, 6], OWN), (3, [25, 6], OWN), (4, [25, 6], OWN)],
    'Illuminus Ambition 1': [(1, [25, 6], OWN), (4, [25, 3], OWN), (8, [25, 33], OWN)],
    'Illuminus Ambition 2': [(1, [25, 7], OWN), (2, [25, 7], OWN), (3, [25, 7], OWN), (5, [25, 7], OWN)],
    'Guardian Training': [(1, [12, 18], SURE), (2, [12, 18], SURE)],
}


def files(name):
    d = nbl.read(DATA + name)
    return {re.sub(r'(_a\d\d)\w*', r'\1', f['name']): d['body'][f['pos']:f['pos'] + f['size']] for f in d['files']}


def main():
    chara, kits = files('ga_apc_chara.nbl'), files('ga_apc_itempack.nbl')
    names = {x['item'].lower(): x['name'] for f in ('Imported Items', 'All Items') for x in json.load(open(DEV + f + '.json', encoding='utf-8'))}
    people = []
    for n, who in WHO.items():
        c, k = chara['Chara_a%02d.ynr' % n], kits['Item_a%02d.ynr' % n]
        row = k[0x18:0x3C]      # the first row of the kit (-1, the item code, ...): the weapon in hand
        code = row[4:8].hex()
        assert code in names, (n, code)
        people.append({'npc': n, 'name': who, 'body': c[0x50:0x54].hex(), 'parts': ['0x%X' % x for x in struct.unpack('>6I', c[0x58:0x70])], 'face': c[0x70:0x7C].hex(),
                       'weapon': code, 'weapon_name': names[code], 'links': row[0x18:0x20].hex() if code[2:4] in ('18', '19') else ''})
    rows = [{'id': '%s-%d' % (re.sub(r'[^a-z0-9]+', '-', m.lower()).strip('-'), b), 'mission': m, 'block': b, 'npcs': w, 'purpose': 'fight beside the player: ' + ' and '.join(WHO[x] for x in w),
             'source': h + '; tools/story_partners.py, added 2026-12-23'} for m, l in TEAMS.items() for b, w, h in l]
    sheet = {'sheet': 'story_partners', 'about': "Story partners (added 2026-12-23): the game's own computer partners beside a player who plays a mission of category story alone (the originals are party 1-1). "
             "The block's script calls them (apc.create, apc.team_into) as it calls the mag, the server answers with their look and weapon. on: false = nobody comes. They do no damage on the server and enemies' hits on them count for nothing.",
             'on': True, 'seats': [4, 3], 'beside': 5.0, 'people': people, 'columns': ['id', 'mission', 'block', 'npcs', 'purpose', 'source'], 'rows': rows}
    with open(os.path.join(ROOT, 'sheets', 'story_partners.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(sheet, f, ensure_ascii=False, indent=1)
        f.write('\n')
    for p in people: print(p)
    print(len(rows), 'blocks')


if __name__ == '__main__':
    main()
