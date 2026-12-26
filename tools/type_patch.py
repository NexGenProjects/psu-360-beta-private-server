"""Builds the type change window's game patch from sheets/type_window.json. Used by gen.py and preflight.py.

The talk (TalkScript 'type-window') calls the script call in `syscall`, now pointing at `open` below, then gives its hold on the
controls back as any talk does. `open` makes the game's own type change window (82387868, mode 0, as the beta's own Type Counter
82120850 does; until 2026-12-25 mode 1, the main menu's, 823878F0), takes a hold of its own (pad_off) and marks the flag byte; if the
window can't be made it changes nothing, and if one is up already it does nothing at all: the opener hands that one back, and a second
hold would never be given back, for its end gives back one. Mode 0 loads the window's messages and marks the menus busy (8227FAD0);
mode 1 did neither, so a refused pick said nothing. Mode 0's first step refuses a player in a party (82387268, 82386FE8); `open` does
that step's other half itself (state 1 and the question, 82386F80), so a party member can still change type. A game without this
patch runs a bare blr for the call, so nothing opens and nothing stays held (creator 2026-11-24: a friend's game without it hung). The window's
destructor is redirected through `close`, which gives the controls back only when the flag says the talk opened it."""
import struct

SIZE = 0x80                     # bytes free at code_address (type_window_code in patch_memory.py; the slot machine's code comes after it)


def build(vals, labels):
    at0 = int(vals['code_address'], 16)
    flag = int(vals['flag_address'], 16)
    hook = int(vals['close_hook'], 16)
    w = []

    def at():
        return at0 + len(w) * 4

    def d(op, rt, ra, imm):
        w.append(op << 26 | rt << 21 | ra << 16 | imm & 0xFFFF)

    def bl(t): w.append(18 << 26 | (t - at()) & 0x03FFFFFC | 1)
    def b(t): w.append(18 << 26 | (t - at()) & 0x03FFFFFC)
    def bc(bo, bi, lb): w.append(16 << 26 | bo << 21 | bi << 16 | (labels.get(lb, at()) - at()) & 0xFFFC)
    def flag_hi(): d(15, 11, 0, (flag + 0x8000) >> 16)          # lis r11,flag@ha

    labels['open'] = at()
    w.append(0x7D8802A6)                                        # mflr r12
    d(36, 12, 1, -8)                                            # stw r12,-8(r1)
    d(37, 1, 1, -0x60)                                          # stwu r1,-0x60(r1)
    window = int(vals['window_address'], 16)
    d(15, 11, 0, (window + 0x8000) >> 16)                       # lis r11,window@ha
    d(32, 11, 11, window)                                       # lwz r11,window@l(r11)
    d(11, 0, 11, 0)                                             # cmpwi r11,0
    bc(4, 2, 'out')                                             # bne out: one is up (or on its way out), it has its hold
    bl(int(vals['opener'], 16))                                 # the window, or -1; r11 = the window itself (823878E0, kept by 8263A5DC)
    d(11, 0, 3, -1)                                             # cmpwi r3,-1
    bc(12, 2, 'out')                                            # beq out: no window, nothing held
    d(14, 10, 0, 1)                                             # li r10,1
    d(36, 10, 11, int(vals['state_at'], 16))                    # stw r10,0x28C(r11): asked, waiting for the lists
    d(15, 9, 0, (flag + 0x8000) >> 16)                          # lis r9,flag@ha
    d(38, 10, 9, flag)                                          # stb r10,flag@l(r9)
    w.append(0x7D635B78)                                        # mr r3,r11
    bl(int(vals['asker'], 16))                                  # 0110 kind 2
    d(14, 3, 0, -1)                                             # li r3,-1
    bl(int(vals['pad_off'], 16))                                # the window holds the controls while it is up (the talk gives its own hold back)
    labels['out'] = at()
    d(14, 3, 0, 1)                                              # li r3,1 (as pad_off and pad_on return)
    d(14, 1, 1, 0x60)                                           # addi r1,r1,0x60
    d(32, 12, 1, -8)                                            # lwz r12,-8(r1)
    w.append(0x7D8803A6)                                        # mtlr r12
    w.append(0x4E800020)                                        # blr

    labels['close'] = at()                                      # r31 = the window, LR already saved by the destructor
    flag_hi()
    d(34, 10, 11, flag)                                         # lbz r10,flag@l(r11)
    d(13, 10, 10, -1)                                           # addic. r10,r10,-1
    bc(12, 0, 'keep')                                           # blt keep: not a talk's window
    d(38, 10, 11, flag)                                         # stb r10,flag@l(r11)
    d(14, 3, 0, -1)                                             # li r3,-1
    bl(int(vals['pad_on'], 16))                                 # the talk's hold on the controls ends with the window
    labels['keep'] = at()
    w.append(int(vals['close_hook_word'], 16))                  # the instruction the hook replaced
    b(hook + 4)
    return w


def asm(vals):
    labels = {}
    build(vals, labels)
    w = build(vals, labels)
    code = b''.join(struct.pack('>I', i) for i in w)
    if len(code) > SIZE:
        raise SystemExit('type_window: the code is %d bytes, %d free' % (len(code), SIZE))
    return code, labels


def rows(sheet):
    """The three game patch rows: the code, the script call that reaches it, and the destructor's jump to it."""
    vals = {r['id']: r['value'] for r in sheet['rows']}
    code, labels = asm(vals)
    slot = int(vals['syscall_table'], 16) + (vals['syscall'] - 100) * 12
    hook = int(vals['close_hook'], 16)
    return [{'id': 'type-window-code', 'type': 'bytes', 'address': vals['code_address'], 'value': code.hex().upper(), 'max_len': len(code),
             'purpose': "The type change window from a talk (type_window.json): opens the game's own window, and gives the controls back when it closes"},
            {'id': 'type-window-call', 'type': 'be32', 'address': '0x%08X' % slot, 'value': '0x%08X' % labels['open'], 'max_len': 4,
             'purpose': 'Script call %d (unused by the beta) opens the type change window' % vals['syscall']},
            {'id': 'type-window-close', 'type': 'be32', 'address': vals['close_hook'],
             'value': '0x%08X' % (18 << 26 | (labels['close'] - hook) & 0x03FFFFFC), 'max_len': 4,
             'purpose': "The type change window's destructor passes through the close code (controls back for a talk's window)"}]
