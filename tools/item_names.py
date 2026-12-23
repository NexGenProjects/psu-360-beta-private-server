"""Item names and prices from the game's own files, for tools/shop_items.py and tools/item_catalog.py (dev tool, never shipped).
Names: the text files' groups (UTF-16, little-endian like every _AE file). Prices: item00ValueData.ynr (823E1218, 823E1148).
Which group names a kind of item was matched by count: every kind's codes fit its group, e.g. 0701's 9 codes are the 9 Photons and
070C's 4 the 4 Grinder Bases, so a material is group (second byte - 1); boards (0D) are the [B] groups from 24, clothes (09) and
CAST parts (0A) are ItemCostumeText groups from 0 and 6."""
import os, struct

MAKERS = ['ItemWeapon01GRM', 'ItemWeapon02CON', 'ItemWeapon03TNR', 'WItemWeapon04KBR']   # weapon code byte 3
# group of ItemGeneralText or ItemAbilityText by the first two bytes of the code (0303 the drinks, group 18: added 2026-12-22, they were 'Un-named item')
GENERAL = {0x0301: 16, 0x0302: 17, 0x0303: 18, 0x0C01: 20, 0x0C02: 21, 0x0F01: 34, 0x0B01: 22}      # 0F01 grinders: group 34 by code[2] (Grinder C+1 ... S+5; +6-+10 named there too, no items) - 18 was the drinks (creator 2026-12-05)
ART_FIRST = {4: 0, 5: 13, 6: 23}      # skills (by weapon family), bullets (by gun family from 14), technics (fire, ice, lightning, ground, light, dark)


def u32(d, a): return struct.unpack('>I', d[a:a + 4])[0]
def u16(d, a): return struct.unpack('>H', d[a:a + 2])[0]


class Items:
    def __init__(self, shops_dir, text_dir):
        self.text_dir = text_dir
        self.weapons = {m: self.text(m) for m in MAKERS}
        self.shields = self.text('ItemShieldText')
        self.general = self.text('ItemGeneralText')
        self.arts = self.text('ItemAbilityText')
        self.costume = self.text('ItemCostumeText')
        self.values = open(os.path.join(shops_dir, 'item00ValueData.ynr'), 'rb').read()

    def text(self, name):
        """A text file: groups of UTF-16 lines."""
        d = open(os.path.join(self.text_dir, name + '_Text_AE.bin' if 'Weapon' in name else name + '_AE.bin'), 'rb').read()
        le = lambda o: struct.unpack('<I', d[o:o + 4])[0]
        at = le(4)
        first = le(le(at))
        n = (le(at) - at) // 4
        groups = []
        for g in range(n):
            a = le(at + g * 4)
            b = le(at + (g + 1) * 4) if g + 1 < n else first
            lines = []
            for i in range((b - a) // 4):
                o = e = le(a + i * 4)
                while e + 1 < len(d) and d[e:e + 2] != b'\0\0':
                    e += 2
                lines.append(d[o:e].decode('utf-16-le'))
            groups.append(lines)
        return groups

    @staticmethod
    def line(groups, g, i):
        return groups[g][i].strip() if 0 <= g < len(groups) and i < len(groups[g]) else ''

    def name(self, code):
        c = bytes.fromhex(code)
        if c[0] == 1:
            return self.line(self.weapons[MAKERS[c[3] & 3]], c[1] - 1, c[2])
        if c[0] == 2:
            return self.line(self.shields, c[3] & 0x3F, c[2])
        if c[0] == 8:
            return self.line(self.shields, 2 + c[1], c[2])
        if c[0] in ART_FIRST:
            return self.line(self.arts, ART_FIRST[c[0]] + c[1] - 1, c[2])     # the bag shows a disk's icon by its category, so the art's own name is the item's
        if c[0] == 7:
            return self.line(self.general, c[1] - 1, c[2])
        if c[0] == 0x0D:
            return self.line(self.general, 23 + c[1], c[2])
        if c[0] == 9:
            return self.line(self.costume, c[1] - 1, c[2])
        if c[0] == 0x0A:
            return self.line(self.costume, 5 + c[1], c[2])
        g = GENERAL.get(c[0] << 8 | c[1])
        return self.line(self.general, g, c[2]) if g is not None else ''

    def price(self, code):
        """823E1218: the category's row by the code's last byte, then a sorted list of {code without that byte, variant; price}."""
        c, values = bytes.fromhex(code), self.values
        root = u32(values, 8)
        count, table = u32(values, root + (c[0] - 1) * 8), u32(values, root + (c[0] - 1) * 8 + 4)
        variant = c[3] & 0x3F
        if variant >= count:
            return 0
        n, at = u16(values, table + variant * 8), u32(values, table + variant * 8 + 4)
        key = int(code[:6], 16) << 8 | variant
        for i in range(n):
            if u32(values, at + i * 8) == key:
                return u32(values, at + i * 8 + 4)
        return 0
