"""Side rolls (added 2026-12-19, request: 'LB held + right stick right: roll right; LB held + right stick left: roll left'). Built into the main
patch by tools/roll_patch.py (roll.json with_side); checked with capstone (~/psu-work/roll/side: notes.md, side_disasm.txt).

Input (all found in psu_demo.pe):
  LB: a dedicated key-config action, 0x5A (90): -1 in both default pad tables (82014580 / 820143C8 + 0x168), never queried by any code
      (every immediate action id at all 17 query sites checked; the register-driven sites cover 0x12-0x15, 0x1C-0x23 (keyboard only, 8224EB78),
      0x46-0x4C (soft keyboard, loops at 822A6388/822A71D0, r31 < 7) and the script query 822F0AD4). 0x14 is NOT free: 8224FAF0 asks it
      (keyboard move keys, 8224EB78(.., 0x12, 0x15, 0x13, 0x14)). Binding 0x5A to logical 5 (LB) leaves the user's LB/RB swap (0x10/0x16/0x18,
      82240930) alone, like 0x2E for RT. Held = 8224E6D8(TPlyPadInput, 0x5A, 2).
  Right stick: key-config stick slot 3 (default table 82014738: slots 2/3 = the right stick), read with 821BE270(&x, &y, pad, 3, 4) (x, y
      -1..1 after the dead zone, 825EEB18 <- 825EEBE8); the same slot/group the camera reads through TPlayerPad vtable +0x1FC (8223EB08 ->
      82250280 -> 8224FC60 -> 8224FBA8: 821BE190(.., 3, 4)) and +0x1F8 (8223FC60 'right stick moved'). Holding LB does not change what the right
      stick does: LB (0x10/0x11, 8224F628) only switches the weapon hand (8223FD48 -> 82243B10(p, 2, ..)); lock-on is RB (0x16/0x18).
      So the camera turns during the flick unless stopped: CAM replaces vtable +0x1FC (8201CC00: 8223EB08 -> CAM) and gives the camera 0, 0
      while 0x5A is held (side_lock_camera 1; set 0 to keep the camera live).
Trigger (SIDE, called by the roll check when RT was not pressed; the check's state / free-play / B tests have passed): 0x5A held and the right
  stick's x past +-side_threshold, on the edge only (last direction in .data 82974E80, 0 / 1 / -1; written every pass, 0 while LB is up),
  then stamina (roll_stamina.TRY) when with_stamina, then 82245B48(p, 10, 'ROLE' right / 'ROLW' left, heading, &position, 1).
Every roll hook then accepts 'ROL?' (xor with 'ROL\\0', < 0x100): sel picks slot 6 ('E') / 5 ('W') / 3 or 18 ('L'), the push goes along heading
  - 0x4000 ('E') / + 0x4000 ('W') (facing kept; a turn is 65536; forward = (sin h, cos h): with h = 0 facing +z, the right hand is -x in the
  game's right-handed frame, so right = h - 0x4000: if the user sees it mirrored, swap side_angle's sign), PLAY / FRAME / i-frames as for 'ROLL'.
"""
import struct

from roll_stamina import A

CONST, SIDE, CAM, END = 0x8270CE28, 0x8270CE40, 0x8270CF60, 0x8270CFE0
PREV = 0x82974E80                      # .data: last side direction (s32)
VT_CAM = 0x8201CC00                    # TPlayerPad vtable +0x1FC (was 8223EB08)
MOD = 0x5A
TAG = 0x524F4C00                       # 'ROL' + 'L' forward / 'W' left / 'E' right
HELD, PRESS, STICK, SENDER, CAM_FN = 0x8224E6D8, 0x8224E678, 0x821BE270, 0x82245B48, 0x82250280
TABLES = (0x82014580 + 4 * MOD, 0x820143C8 + 4 * MOD)    # 820146E8, 82014530


def hi(a): return (a + 0x8000) >> 16


def side(try_fn=None):
    a = A(SIDE)
    a.mflr(12); a.stw(12, -8, 1); a.std(31, -0x10, 1); a.std(30, -0x18, 1); a.stwu(1, -0x80, 1)
    a.mr(31, 3); a.li(30, 0)
    a.lwz(3, 0x6D4, 31); a.li(4, MOD); a.li(5, 2); a.bl(HELD)        # the side-roll modifier (0x5A = LB) held?
    a.clrlwi(11, 3, 24, rc=1); a.beq0('edge')
    a.li(0, 0); a.stw(0, 0x50, 1); a.stw(0, 0x54, 1)
    a.addi(3, 1, 0x50); a.addi(4, 1, 0x54); a.lwz(5, 0x6D4, 31); a.lwz(5, 4, 5); a.li(6, 3); a.li(7, 4)
    a.bl(STICK)                                                      # right stick x, y (key-config stick slot 3, group 4)
    a.lfs(0, 0x50, 1); a.lis(11, hi(CONST)); a.lfs(13, CONST, 11)    # f13 = side_threshold
    a.fcmpu6(0, 13); a.ble6('notr'); a.li(30, 1); a.b('edge')
    a.lab('notr')
    a.f(63, 13, 0, 13, 0, 40)                                        # fneg f13,f13
    a.fcmpu6(0, 13)
    a.bc(4, 24, 'edge')                                              # bge cr6 -> edge (not past -threshold)
    a.li(30, -1)
    a.lab('edge')
    a.lis(11, hi(PREV)); a.addi(11, 11, PREV)
    a.lwz(10, 0, 11); a.stw(30, 0, 11)                               # last = this frame's direction
    a.raw(0x2F1E0000); a.beq6('none')                                # cmpwi cr6,r30,0
    a.raw(0x2F0A0000); a.bne6('none')                                # cmpwi cr6,r10,0: only when it just crossed
    if try_fn:
        a.mr(3, 31); a.bl(try_fn); a.clrlwi(11, 3, 24, rc=1); a.beq0('none')   # stamina (roll_stamina.TRY)
    a.raw(0x2F1E0000)                                                # cmpwi cr6,r30,0
    a.lis(5, TAG >> 16); a.ori(5, 5, (TAG & 0xFFFF) | ord('W'))      # 'ROLW' (left)
    a.blt6('send'); a.raw(0x68A50000 | (ord('W') ^ ord('E')))        # xori r5,r5,0x12 -> 'ROLE' (right)
    a.lab('send')
    a.mr(3, 31); a.li(4, 10); a.lwz(6, 0x124, 31); a.addi(7, 31, 0x114); a.li(8, 1)
    a.bl(SENDER)                                                     # the game's own 0102 (applied here and sent)
    a.li(3, 1); a.b('out')
    a.lab('none')
    a.li(3, 0)
    a.lab('out')
    a.addi(1, 1, 0x80); a.lwz(12, -8, 1); a.mtlr(12); a.ld(30, -0x18, 1); a.ld(31, -0x10, 1); a.blr()
    return a.done()


def direction(rogue=0):
    """DIR (at SIDE; added 2026-12-19, request: the side rolls go 'after they're held and RT is pressed'): called by the roll check once RT was
    pressed, returns the step word in r3: 'ROLE' when the modifier (0x5A = LB) is held and the right stick's x is past +side_threshold, 'ROLW'
    past -side_threshold, else 'ROLL' (forward). It only picks the direction: the check does the stamina and sends the roll."""
    a = A(SIDE)
    a.mflr(12); a.stw(12, -8, 1); a.std(31, -0x10, 1); a.std(30, -0x18, 1); a.stwu(1, -0x80, 1)
    a.mr(31, 3)
    a.lis(30, TAG >> 16); a.ori(30, 30, (TAG & 0xFFFF) | ord('L'))      # 'ROLL' (forward)
    a.lwz(3, 0x6D4, 31); a.li(4, MOD); a.li(5, 2); a.bl(HELD)        # the side-roll modifier (0x5A = LB) held?
    a.clrlwi(11, 3, 24, rc=1); a.beq0('out')
    a.li(0, 0); a.stw(0, 0x50, 1); a.stw(0, 0x54, 1)
    a.addi(3, 1, 0x50); a.addi(4, 1, 0x54); a.lwz(5, 0x6D4, 31); a.lwz(5, 4, 5); a.li(6, 3); a.li(7, 4)
    a.bl(STICK)                                                      # right stick x, y (key-config stick slot 3, group 4)
    a.lfs(0, 0x50, 1); a.lis(11, hi(CONST)); a.lfs(13, CONST, 11)    # f13 = side_threshold
    a.fcmpu6(0, 13); a.ble6('notr')
    a.lis(30, TAG >> 16); a.ori(30, 30, (TAG & 0xFFFF) | ord('E')); a.b('out')
    a.lab('notr')
    a.f(63, 13, 0, 13, 0, 40)                                        # fneg f13,f13
    a.fcmpu6(0, 13)
    a.bc(4, 24, 'notl')                                              # bge cr6 -> not left (not past -threshold)
    a.lis(30, TAG >> 16); a.ori(30, 30, (TAG & 0xFFFF) | ord('W')); a.b('out')   # 'ROLW': left
    a.lab('notl')                                                    # back (added 2026-12-24): the stick's y, up is + (watched in the running game)
    a.lfs(0, 0x54, 1); a.fcmpu6(0, 13)
    a.bc(4, 24, 'out')                                               # bge cr6 -> out (not pulled down): forward
    a.lis(30, TAG >> 16); a.ori(30, 30, (TAG & 0xFFFF) | ord('S'))   # 'ROLS': back
    a.lab('out')
    if rogue:                                                        # rogue_forward_percent (added 2026-12-24): that often a forward roll is the Rogues' own ('ROLF')
        a.clrlwi(11, 30, 24); a.raw(0x2F0B0000 | ord('L')); a.bne6('keep')
        a.mftb(11); a.clrlwi(0, 11, 25)                               # the clock's last 7 bits, 0..127
        a.raw(0x2F000000 | rogue * 128 // 100); a.bc(4, 24, 'keep')  # cmpwi cr6,r0,share; bge cr6 -> the player's own
        a.lis(30, TAG >> 16); a.ori(30, 30, (TAG & 0xFFFF) | ord('F'))
        a.lab('keep')
    a.mr(3, 30)
    a.addi(1, 1, 0x80); a.lwz(12, -8, 1); a.mtlr(12); a.ld(30, -0x18, 1); a.ld(31, -0x10, 1); a.blr()
    return a.done()


def cam():
    a = A(CAM)                                                       # TPlayerPad vtable +0x1FC (r3 player, r4 &x, r5 &y)
    a.mflr(12); a.stw(12, -8, 1); a.std(31, -0x10, 1); a.std(30, -0x18, 1); a.std(29, -0x20, 1); a.stwu(1, -0x80, 1)
    a.mr(31, 3); a.mr(30, 4); a.mr(29, 5)
    a.lwz(3, 0x6D4, 31); a.mr(4, 30); a.mr(5, 29); a.bl(CAM_FN)      # what 8223EB08 does
    a.lwz(3, 0x6D4, 31); a.cmplwi6(3, 0); a.beq6('out')
    a.li(4, MOD); a.li(5, 2); a.bl(HELD)
    a.clrlwi(11, 3, 24, rc=1); a.beq0('out')
    a.li(0, 0); a.stw(0, 0, 30); a.stw(0, 0, 29)                     # modifier held: the camera keeps still
    a.lab('out')
    a.li(3, 1)
    a.addi(1, 1, 0x80); a.lwz(12, -8, 1); a.mtlr(12); a.ld(29, -0x20, 1); a.ld(30, -0x18, 1); a.ld(31, -0x10, 1); a.blr()
    return a.done()


# ---- words for the existing lists (roll_patch.code(), roll_anim, roll_iframes)
# 'ROL?' test on r0 (step word already in r0), scratch r12; cr6 'gt' = not a roll:
ROL_TEST_R0 = [0x3D80524F, 0x618C4C00, 0x7D8C0278, 0x2B0C00FF]     # lis r12,'RO'; ori r12,r12,'L\0'; xor r12,r12,r0; cmplwi cr6,r12,0xFF
#   then 'bgt cr6,not_roll' (0x41990000 | disp) where the code had 'bne cr6' (cmpw r0,'ROLL').


def sel_words(flag=None, slots=(3, 5, 6), more=()):
    """roll_patch's sel (8270C3C0, replaces it; 19 words <= 0x80): r4 = 0xD unless 'ROL?': W -> 5, E -> 6, L -> 3 (PSPI's rolls replace the
    common set's steps 3/5/6 since 0.6.333, so use_pspi is no longer needed here); r7 = the common set M/W. Uses only r0, r4, r7, r12
    (r11 is live in 822305B0)."""
    pick = [('W', slots[1]), ('E', slots[2])] + list(more)      # more: ('S', back slot), ('F', the Rogues' forward slot), added 2026-12-24
    test = []
    for i, (letter, slot) in enumerate(pick):                    # cmplwi cr6,r12,letter; li r4,its slot; beq cr6,gender
        test += [0x2B0C0000 | ord(letter), 0x38800000 | slot, 0x419A0000 | 4 * (3 * (len(pick) - 1 - i) + 2)]
    return [
        0x3880000D,                         # li r4,0xD (the original: down_wake)
        0x801F0230,                         # lwz r0,0x230(r31)
    ] + ROL_TEST_R0 + [
        0x4D990020,                         # bgtlr cr6 (not a roll)
    ] + test + [
        0x38800000 | slots[0],                          # li r4,forward slot
        0x881F04F1, 0x2B000001, 0x4D990020, # gender: lbz r0,0x4F1(r31); cmplwi cr6,r0,1; bgtlr cr6
        0x7C070378, 0x4E800020,             # mr r7,r0; blr
    ]


# move (roll_patch): the 'ROLL' test   0x801F0230, lis r12, ori r12, 0x7F006000, bc(done, BNE6)
#   becomes                            0x801F0230, *ROL_TEST_R0, bc(done, BGT6)          (BGT6 = (12, 25))
# and the two heading loads            0x807F0124, bl sin, 0xFFE00890, 0x807F0124, bl cos
#   become (side angle)
MOVE_HEADING = ['0x807F0124 lwz r3,0x124(r31)', '0x881F0233 lbz r0,0x233(r31) (the step word\'s last letter)',
                '0x2B000057 cmplwi cr6,r0,W', '0x409A0008 bne cr6,+8', '0x38634000 addi r3,r3,0x4000 (left)',
                '0x2B000045 cmplwi cr6,r0,E', '0x409A0008 bne cr6,+8', '0x3863C000 addi r3,r3,-0x4000 (right)',
                '0x90610050 stw r3,0x50(r1)', 'bl sin', '0xFFE00890 fmr f31,f1', '0x80610050 lwz r3,0x50(r1)', 'bl cos']
#   and the move frame grows by 0x10 so 0x50(r1) is free (f31 is saved at -0x20, r30 at -0x18 of the caller's r1):
#   0x9421FF90 stwu r1,-0x70(r1) -> 0x9421FF80 stwu r1,-0x80(r1); 0x38210070 addi r1,r1,0x70 -> 0x38210080 addi r1,r1,0x80
MOVE_WORDS_HEADING = [0x807F0124, 0x881F0233, 0x2B000057, 0x409A0008, 0x38634000, 0x2B000045, 0x409A0008, 0x3863C000, 0x90610050,
                      'bl 825B32C0', 0xFFE00890, 0x80610050, 'bl 825B3338']
# anim PLAY / FRAME (roll_anim): roll_test() becomes  lwz r0,0x230(rX); *ROL_TEST_R0; bgt cr6,fail
# i-frames (roll_iframes, r11 holds the step word there):
IFRAME_TEST = [0x81630230, 0x3D80524F, 0x618C4C00, 0x7D8C5A78, 0x2B0C00FF, 'bgt cr6,go']   # lwz r11; lis; ori; xor r12,r12,r11; cmplwi


def rows(sheet, try_fn=None):
    v = {r['id']: r['value'] for r in sheet['rows']}
    s, c = direction(int(v.get('rogue_forward_percent', 0))), cam()                     # RT starts every roll; LB + the right stick only pick the side (2026-12-19)
    assert SIDE + 4 * len(s) <= CAM and CAM + 4 * len(c) <= END
    mod = int(v.get('side_modifier_action', MOD))
    assert mod == MOD, 'the code is built for 0x5A'
    w = lambda ws: b''.join(struct.pack('>I', x) for x in ws).hex().upper()
    out = [
        {'id': 'roll-side-const', 'type': 'bytes', 'address': '0x%08X' % CONST, 'value': struct.pack('>f', float(v.get('side_threshold', 0.7))).hex().upper(),
         'max_len': 4, 'purpose': 'Side rolls: right stick x past +-side_threshold (read only)'},
        {'id': 'roll-side', 'type': 'bytes', 'address': '0x%08X' % SIDE, 'value': w(s), 'max_len': len(s) * 4,
         'purpose': 'Roll direction: with LB (key-config action 0x5A) held and the right stick right/left, RT rolls ROLE/ROLW; else ROLL (forward)'},
        {'id': 'roll-side-button', 'type': 'be32', 'address': '0x%08X' % TABLES[0], 'value': '0x%08X' % int(v.get('side_modifier_button', 5)),
         'max_len': 4, 'purpose': 'Side-roll modifier: key-config action 0x5A in the default pad table (5 = LB)'},
        {'id': 'roll-side-button-2', 'type': 'be32', 'address': '0x%08X' % TABLES[1], 'value': '0x%08X' % int(v.get('side_modifier_button', 5)),
         'max_len': 4, 'purpose': 'The side-roll modifier in the other default pad table'},
    ]
    if int(v.get('side_lock_camera', 1)):
        out += [{'id': 'roll-side-camera', 'type': 'bytes', 'address': '0x%08X' % CAM, 'value': w(c), 'max_len': len(c) * 4,
                 'purpose': 'While the side-roll modifier is held the camera gets 0,0 from the right stick (TPlayerPad vtable +0x1FC)'},
                {'id': 'roll-side-camera-hook', 'type': 'be32', 'address': '0x%08X' % VT_CAM, 'value': '0x%08X' % CAM, 'max_len': 4,
                 'purpose': 'TPlayerPad vtable +0x1FC (the camera\'s right stick, was 8223EB08) goes through the side-roll camera hold'}]
    return out, s, c


# check (roll_patch.code()): the RT test's   lambda p, L: bc(p, L['no'], *BEQ)   becomes   bc(p, L['side'], *BEQ), and before 'no':
#   'side', 0x7FE3FB78, lambda p, L: bl(p, side_patch.SIDE), 0x546B063F, lambda p, L: bc(p, L['no'], *BEQ),
#           0x38600001, lambda p, L: b(p, L['out']),
CHECK_SIDE = ["'side'", 'mr r3,r31', 'bl SIDE', 'clrlwi. r11,r3,24', 'beq no', 'li r3,1', 'b out']

