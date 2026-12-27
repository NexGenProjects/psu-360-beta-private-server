"""sheets/consumables.json from the game's own rows, itemConsumeParam.ynr in ga_ItemParam.nbl (823E2F88), as Sega's server uses them (823A8A08, 823ABB20). Dev tool, never shipped.
A row of 8 bytes: kind (2: the Scape Doll, never used by hand), how many to a stack, who it reaches (1: allies near by), s16 amount, ailment number, flags: 80 revives, 40 cures, 10 the amount is a percent, low four
bits the ailment's level. Flag 20 changes nothing: an amount above 0 heals, one below 0 hurts. All rows since 2026-12-26, before only those with flag 20 and a name on a loot table.
usage: python -X utf8 tools/consumables.py [<DATA folder of the game>]"""
import json, os, re, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pc_items as P      # noqa: E402

# 8203B280: what an ailment number in an item's, a technic's or a trap's row stands for
NUMBERS = [0, 1, 2, 4, 8, 0x10, 0x20, 0x40, 0x80, 0x100, 0x200, 0x400, 0x1000000, 0x2000000, 0x4000000, 0x2000, 0x1000, 0x80000, 0x4000, 0x100000, 0x8000, 0x200000, 0x10000, 0x400000, 0x20000, 0x2000000, 0x802000, 0x8000000, 0x10000000]
BEFORE = ('03010000', '03010100', '03010200', '03010300', '03010800')      # what healed before damage_rules used_items
NONE = ('03010400', '03010500')      # Star Atomizer X, Antimate: no item in any Sega file (no stars, no price)
SHEET = os.path.join(P.SHEETS, 'consumables.json')
ABOUT = ("What a used item does, by the game's own itemConsumeParam row (tools/consumables.py writes this). One row = one item, generated into Zones.Consumables and played by server/Data/UsedItems.cs. heal: HP given, below 0 taken "
         "(a percent of the full HP when percent is true); revive: works only on a player who is down; near: reaches allies near by, else only the one who uses it; cures: takes every ailment and lowered stat away; ailment and level: "
         "the bits of ailments.json it gives (a boost always takes, an ailment by its chance), level 1-5; heals_hp: healed already before damage_rules used_items. Using one, the game reports a hit that names the item "
         "(821DB520), or from the player on a player with no weapon (0xFFFFFFFF, seen in every 0.6.87 log), within 3 s of the item's use (0105 action 8), and waits for the server's answer (0E07).")


def table(param):
    """{code: its 8 bytes} of subs 1 and 3 (2 is the photon charges', 4 has no items)."""
    f, out = P.by_name(param, 'itemConsumeParam'), {}
    for s in (1, 3):
        n, at = f.u32(f.root() + (s - 1) * 8), f.u32(f.root() + (s - 1) * 8 + 4)
        out.update({'03%02x%02x00' % (s, i): bytes(f.d[at + i * 8:at + i * 8 + 8]) for i in range(n)})
    return out


def category(row):
    """The item's kind of use, its +0x14 (823E1618): 0 heals, 1 charges, 2 the doll, 3 an ailment or boost, 4 cures, 5 revives."""
    return row[0] or (3 if row[6] else 5 if row[7] & 0x80 else 4 if row[7] & 0x40 else 0)


def rows(data):
    out, names = [], {f.name: P.text_groups(bytes(f.d)) for f in P.read_nbl(os.path.join(data, P.TEXT))}
    for c, r in table(P.read_nbl(os.path.join(data, P.PARAM))).items():
        if c in NONE: continue
        name = P.text_at(names, P.text_place(c), 'AE'); i = re.sub(r"[^a-z0-9]+", '-', name.lower().replace("'", '')).strip('-'); amount = struct.unpack('>h', r[4:6])[0]; number = NUMBERS[r[6]] if r[7] & 15 else 0
        out.append({'id': i if i not in {x['id'] for x in out} else i + '-' + c[4:6], 'item': c, 'name': name, 'heal': amount, 'percent': bool(r[7] & 0x10), 'revive': bool(r[7] & 0x80), 'near': r[2] == 1, 'cures': bool(r[7] & 0x40),
                    'ailment': '%X' % number, 'level': r[7] & 15 if number else 0, 'heals_hp': c in BEFORE, 'source': 'itemConsumeParam.ynr %s row %d: %s' % (c[2:4], int(c[4:6], 16), r.hex())})
    return out


if __name__ == '__main__':
    out = rows(sys.argv[1] if len(sys.argv) > 1 else P.DATA)
    with open(SHEET, 'w', encoding='utf-8', newline='\n') as f:
        json.dump({'sheet': 'consumables', 'about': ABOUT, 'columns': list(out[0]), 'rows': out}, f, indent=1, ensure_ascii=False); f.write('\n')
    print(len(out), 'items')
