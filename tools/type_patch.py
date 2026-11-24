"""Builds the type change window's game patch from sheets/type_window.json. Used by gen.py and preflight.py.

The talk (TalkScript 'type-window') calls the script call in `syscall`, now pointing at `open` below, then gives its hold on the
controls back as any talk does. `open` makes the game's own type change window (823878F0, mode 1, as the menu callback 82279F98
does), takes a hold of its own (pad_off) and marks the flag byte; if the window can't be made it changes nothing. A game without this
patch runs a bare blr for the call, so nothing opens and nothing stays held (creator 2026-11-24: a friend's game without it hung). The window's
destructor is redirected through `close`, which gives the controls back only when the flag says the talk opened it."""
import struct

SIZE = 0xF00                    # bytes free at code_address (827060C4 .. 82707000, rounded down)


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
    bl(int(vals['opener'], 16))                                 # the window, or -1
    d(11, 0, 3, -1)                                             # cmpwi r3,-1
    bc(4, 2, 'opened')                                          # bne opened
    bc(20, 0, 'out')                                            # no window: nothing held, nothing to do
    labels['opened'] = at()
    d(14, 3, 0, -1)                                             # li r3,-1
    bl(int(vals['pad_off'], 16))                                # the window holds the controls while it is up (the talk gives its own hold back)
    flag_hi()
    d(14, 10, 0, 1)                                             # li r10,1
    d(38, 10, 11, flag)                                         # stb r10,flag@l(r11)
    labels['out'] = at()
    d(14, 3, 0, 1)                                              # li r3,1 (as pad_off and pad_on return)
    d(14, 1, 1, 0x60)                                           # addi r1,r1,0x60
    d(32, 12, 1, -8)                                            # lwz r12,-8(r1)
    w.append(0x7D8803A6)                                        # mtlr r12
    w.append(0x4E800020)                                        # blr

    labels['close'] = at()                                      # r31 = the window, LR already saved by the destructor
    flag_hi()
    d(34, 10, 11, flag)                                         # lbz r10,flag@l(r11)
    d(11, 0, 10, 0)                                             # cmpwi r10,0
    bc(12, 2, 'keep')                                           # beq keep
    d(14, 10, 0, 0)                                             # li r10,0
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
