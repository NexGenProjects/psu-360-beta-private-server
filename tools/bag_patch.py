"""Builds the 'no palette for mag take-outs and shop buys' game patch from sheets/bag_palette.json. Used by gen.py and preflight.py.

Two calls of the game's bag add (8224B360) go through code here instead. `shop` calls the bag add, then clears the new item's palette
mark (+0x23; the item is in the caller's r31, which the bag add keeps). `pickup` does the same only when the 0106 message (the caller's r29)
has no_palette_slot in its Slot byte, which the server sends with a mag take-out. Both keep the bag add's answer in r3.
`save` (added 2026-12-23) runs as the palette menu saves: the goggles' code goes into their row of the menu's six item codes (r6) before the
game stores and sends them, so the menu can't take them off."""
import struct

SIZE = 0x100                    # bytes checked free at code_address
SAVE_WORD = 0x7CDF3378          # or r31,r6,r6 at save_point


def build(vals, labels):
    at0 = int(vals['code_address'], 16)
    add = int(vals['bag_add'], 16)
    mark, slot, magic = vals['mark_offset'], vals['slot_offset'], vals['no_palette_slot']
    w = []

    def at():
        return at0 + len(w) * 4

    def d(op, rt, ra, imm):
        w.append(op << 26 | rt << 21 | ra << 16 | imm & 0xFFFF)

    def bl(t): w.append(18 << 26 | (t - at()) & 0x03FFFFFC | 1)
    def bc(bo, bi, lb): w.append(16 << 26 | bo << 21 | bi << 16 | (labels.get(lb, at()) - at()) & 0xFFFC)

    def enter():
        w.append(0x7D8802A6)                                    # mflr r12
        d(36, 12, 1, -8)                                        # stw r12,-8(r1)
        d(37, 1, 1, -0x60)                                      # stwu r1,-0x60(r1)
        bl(add)                                                 # the game's bag add, r3 = its answer

    def leave():
        d(14, 1, 1, 0x60)                                       # addi r1,r1,0x60
        d(32, 12, 1, -8)                                        # lwz r12,-8(r1)
        w.append(0x7D8803A6)                                    # mtlr r12
        w.append(0x4E800020)                                    # blr

    labels['shop'] = at()
    enter()
    d(14, 11, 0, 0)                                             # li r11,0
    d(38, 11, 31, mark)                                         # stb r11,mark(r31): off the palette
    leave()

    labels['pickup'] = at()
    enter()
    d(34, 11, 29, slot)                                         # lbz r11,slot(r29)
    d(11, 0, 11, magic)                                         # cmpwi r11,magic
    bc(4, 2, 'keep')                                            # bne keep
    d(14, 11, 0, 0)                                             # li r11,0
    d(38, 11, 31, mark)                                         # stb r11,mark(r31)
    labels['keep'] = at()
    leave()

    if vals.get('fixed_on'):
        item = int(vals['fixed_item'], 16)
        labels['save'] = at()
        w.append(SAVE_WORD)                                     # or r31,r6,r6 (the word this replaces)
        d(15, 11, 0, item >> 16)                                # lis r11,item@h
        d(24, 11, 11, item)                                     # ori r11,r11,item@l
        d(36, 11, 31, (vals['fixed_row'] - 1) * 4)              # stw r11,row(r31)
        w.append(18 << 26 | (int(vals['save_point'], 16) + 4 - at()) & 0x03FFFFFC)      # b back
    return w


def asm(vals):
    labels = {}
    build(vals, labels)
    w = build(vals, labels)
    code = b''.join(struct.pack('>I', i) for i in w)
    if len(code) > SIZE:
        raise SystemExit('bag_palette: the code is %d bytes, %d free' % (len(code), SIZE))
    return code, labels


def rows(sheet):
    """The three game patch rows: the code, and the two calls that now reach it."""
    vals = {r['id']: r['value'] for r in sheet['rows']}
    code, labels = asm(vals)

    def call(where, to):
        a = int(vals[where], 16)
        return '0x%08X' % (18 << 26 | (labels[to] - a) & 0x03FFFFFC | 1)

    out = [{'id': 'bag-palette-code', 'type': 'bytes', 'address': vals['code_address'], 'value': code.hex().upper(), 'max_len': len(code),
             'purpose': "Mag take-outs and shop buys stay off the palette (bag_palette.json): the bag add, then the item's palette mark cleared"},
            {'id': 'bag-palette-shop', 'type': 'be32', 'address': vals['shop_call'], 'value': call('shop_call', 'shop'), 'max_len': 4,
             'purpose': "A bought item goes into the bag through the code above (bl 8224B360 becomes bl to it)"},
            {'id': 'bag-palette-pickup', 'type': 'be32', 'address': vals['pickup_call'], 'value': call('pickup_call', 'pickup'), 'max_len': 4,
             'purpose': "A server-given item goes into the bag through the code above; off the palette only when the server says so (Slot no_palette_slot)"}]
    if vals.get('fixed_on'):
        a = int(vals['save_point'], 16)
        out.append({'id': 'bag-palette-fixed', 'type': 'be32', 'address': vals['save_point'], 'value': '0x%08X' % (18 << 26 | (labels['save'] - a) & 0x03FFFFFC), 'max_len': 4,
                    'purpose': 'The palette menu saves through the code above: the goggles stay on their row (bag_palette.json fixed_item)'})
    return out


def original_words(vals):
    """What the beta has at the two calls (each bl 8224B360), for the preflight."""
    add = int(vals['bag_add'], 16)
    out = {k: 18 << 26 | (add - int(vals[k], 16)) & 0x03FFFFFC | 1 for k in ('shop_call', 'pickup_call')}
    out['save_point'] = SAVE_WORD
    return out
