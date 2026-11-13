"""Work out sheets/item_catalog.json: every item the game has a value for (item00ValueData.ynr, the 731 rows of sheets/item_values.json),
with its name and the folder it belongs in (dev tool, never shipped). The server puts the ones no shop, drop, reward or starting bag uses
into the unused items' database, one collection per folder.
usage: python -I tools/item_catalog.py <folder of unpacked xf_ItemShopData files> <folder of unpacked ga_Text_AE files>"""
import json, os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from item_names import Items

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEETS = os.path.join(ROOT, 'sheets')
UNNAMED = 'Un-named item'      # the creator's words for an item the game's text files have no name for

# weapon code byte 2 = family, named as the game's itemSkillParam_NN / itemBulletParam_NN files are (01Sword .. 23MGun), then the technic weapons
WEAPONS = {1: 'Swords', 2: 'Knuckles', 3: 'Spears', 4: 'Double Sabers', 5: 'Axes', 6: 'Twin Sabers', 7: 'Twin Daggers', 8: 'Twin Claws',
           9: 'Sabers', 10: 'Daggers', 11: 'Claws', 12: 'Whips', 13: 'Slicers', 14: 'Rifles', 15: 'Shotguns', 16: 'Longbows',
           17: 'Grenade Launchers', 18: 'Laser Cannons', 19: 'Twin Handguns', 20: 'Handguns', 21: 'Crossbows', 22: 'Cards',
           23: 'Machineguns', 24: 'Rods', 25: 'Wands'}
UNITS = {1: 'Rear', 2: 'Arm', 3: 'Leg', 4: 'Extra'}                     # ItemShieldText groups 3-6: / Force, / Power, / Guard, Stamina and the rest
MATERIALS = {1: 'Photons', 2: 'Ores', 3: 'Refined Ores', 4: 'Metals', 5: 'Gamotite Family', 6: 'Soural Family', 7: 'Monster Parts',
             8: 'Chemicals', 9: 'Nano Materials', 10: 'Food', 11: 'Acids and Gels', 12: 'Grinder Bases', 13: 'Machinery',
             14: 'Precious Metals', 15: 'Brahde Family', 16: 'Wood'}   # ItemGeneralText groups 0-15, named by what they hold
BOARDS = {1: 'Melee Weapons', 2: 'Guns', 3: 'Rods and Wands', 4: 'Line Shields', 5: 'Medicine', 6: 'Materials', 7: 'Rare Weapons',
          8: 'PM Devices', 9: 'Figures'}                               # ItemGeneralText groups 24-32, the [B] boards
CLOTHES = {1: 'Tops', 2: 'Bottoms', 3: 'Shoes', 4: 'Sets', 5: 'Bottom Sets', 6: 'Swimwear'}
PARTS = {1: 'Torso', 2: 'Legs', 3: 'Arms'}
CONSUMABLES = {0x0301: 'Medicine', 0x0302: 'Photon Charges', 0x0303: 'Other', 0x0C01: 'Traps', 0x0C02: 'Traps G', 0x0F01: 'Drinks'}


def folder(code):
    c = bytes.fromhex(code)
    k = c[0] << 8 | c[1]
    if c[0] == 1:
        return 'Weapons - ' + WEAPONS.get(c[1], 'Type %d' % c[1])
    if c[0] == 2:
        return 'Line Shields - Lines'
    if k in CONSUMABLES:
        return 'Consumables - ' + CONSUMABLES[k]
    if c[0] == 4:
        return 'Disks - Skills'
    if c[0] == 5:
        return 'Disks - Bullets'
    if c[0] == 6:
        return 'Disks - Technics'
    if c[0] == 7:
        return 'Materials - ' + MATERIALS.get(c[1], 'Kind %d' % c[1])
    if c[0] == 8:
        return 'Units - ' + UNITS.get(c[1], 'Kind %d' % c[1])
    if c[0] == 9:
        return 'Clothes - ' + CLOTHES.get(c[1], 'Kind %d' % c[1])
    if c[0] == 0x0A:
        return 'CAST Parts - ' + PARTS.get(c[1], 'Kind %d' % c[1])
    if c[0] == 0x0B:
        return 'Room Goods - Decorations'
    if c[0] == 0x0D:
        return 'Synthesis Boards - ' + BOARDS.get(c[1], 'Kind %d' % c[1])
    return 'Other - Kind %02X%02X' % (c[0], c[1])


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    items = Items(sys.argv[1], sys.argv[2])
    with open(os.path.join(SHEETS, 'item_values.json'), encoding='utf-8') as f:
        values = json.load(f)['rows']
    rows = []
    for v in values:
        code = v['item']
        rows.append({'id': 'item-' + code, 'item': code, 'name': items.name(code) or UNNAMED, 'folder': folder(code),
                     'price': v['price'], 'sell': v['sell'],
                     'source': 'item00ValueData.ynr, the text files (tools/item_names.py), tools/item_catalog.py'})
    with open(os.path.join(SHEETS, 'item_catalog.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump({'sheet': 'item_catalog',
                   'about': "Every item the game has a value for, one row each, generated into Shops.Catalog by tools/item_catalog.py. folder: '<kind> - <sub-kind>', the collection it goes in, in the unused items' database (<mongo_db>-Unused), when no shop counter, enemy or box drop, mission reward or starting bag has it (the server works that out at every start from the database's own shops and drops). name: the game's own, or 'Un-named item' (the creator's words) where its text files have none. price and sell as in item_values. Since 0.6.89 every row is also written, at each start, to the game folder's dev folder (0.6.90; 0.6.89 used the server data folder, which the creator could not find) (creator 2026-11-10; 0.6.87-0.6.88 put it in the MongoDB database <mongo_db>-All-Items-In-Game, which got in the way): a folder per category (the folder's part before ' - '), a json file per type in it (the part after), and 'All Items.json' with every row; each item {name, item = the item id, category, type, order, orderInGame, price, sell, usedIn (starting bag, class starts, shops, drop lists, rewards)}. A reference only: rewritten each start.",
                   'columns': ['id', 'item', 'name', 'folder', 'price', 'sell', 'source'], 'rows': rows}, f, indent=1, ensure_ascii=False)
        f.write('\n')
    by = {}
    for r in rows:
        by.setdefault(r['folder'], []).append(r)
    for k in sorted(by):
        named = sum(1 for r in by[k] if r['name'] != UNNAMED)
        print('%-36s %3d items, %3d named  e.g. %s' % (k, len(by[k]), named, ', '.join(r['name'] for r in by[k][:3])))
    print(len(rows), 'items')


if __name__ == '__main__':
    main()
