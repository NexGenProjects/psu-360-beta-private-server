"""Roll animation: fix + diagnostics (added 2026-12-19, after the roll slid with no motion on 0.6.327 and the step ended on its first frame on
0.6.329): built into the main patch by tools/roll_patch.py; checked with capstone (~/psu-work/roll/anim: notes.md, anim_disasm.txt).
Rules kept: code and read-only words in the cave (8270CB20+), every changing value in .data (82974DA8..82974FFF).

PLAY  (hook 822305EC: bl 8223DFC0 in state 10's enter 822305B0 -> bl PLAY)
  not a roll: the original call, unchanged (f1, r3, r4, r6 = 0, r7 as the motion choice left them; 8223DFC0 never reads r5).
  a roll: starts the motion with 822482B0 directly (f1 blend, r3 player, r4 slot, r5 set, r7 0: what 8223DFC0 itself passes), skipping
  8223DFC0's 82233668 -> 822394B0 swap, which turns slots 0/3/4/5/6 into 0x2A..0x2E while 82233668 is true (weapon-handler +0x2C8 states
  82249F50/82249FA0 together with the player's +0x634 bits 0x20/0x40, which the pad dispatch sets when X/Y attack: 82243B10(p,0x20/0x40,1)),
  i.e. after a shot the step became slot 43 (0x2B). Set: r7 from the motion choice; -1 becomes 8223D180(p) (the weapon's set or
  M/W), as 8223DFC0 does it.
  Then it writes diagnostics A at 82974DA8.
FRAME (hook 8223066C: bl 822381B0 in the state 4/10 update 82230658 -> bl FRAME)
  822381B0 (has the motion ended?) as before for every other state; a roll ends only by its own clock (+0x226 >= roll_end_frames_step, or _pspi when use_pspi), so state 10 always goes back to
  standing (8223B9A0(p, 1, 0), the update's own call). The beta's mv_step_* rows loop (MotTbl +0x14 = 0xFF), so with them the roll never
  ended by itself. Then it writes diagnostics B at 82974E00 (each roll frame).
SNAP  (leaf) copies, for the motion controller's three layers (+4 -> +0x80, +0x1C -> +0xA4, +0x20 -> +0xA4: 82259638), the playing
  motion instance's global id (+4 = set x 50 + slot), name hash (+8), time (+0x2C, f32) and flags (+0x30; 0x10000 = ended).

Diagnostics A (82974DA8, written once per roll start):
  +00 rolls started  +04 slot asked  +08 set asked (r7)  +0C set used  +10 player +0x17C (slot recorded)  +14 +0x140 (set recorded)
  +18 u16 player +8 (bit 0x400: 822482B0 starts with 8225A678, else blended 8225A6C8)  +1C motion controller (+0x168)
  +20..+4F SNAP (3 layers x {global id, hash, time, flags})  +50 82233668 (1 = the swap would have happened)  +54 state  +58 step word
Diagnostics B (82974E00, every roll frame): +00 roll frames seen  +04 822381B0's answer  +08 +0x226  +0C +0x17C  +10..+3F SNAP
Expected for the female twin-handgun player, beta step (use_pspi 0, r7 = 1): global id 53 = 1*50+3, hash F8A11935
(pm00W_pl_nw_00_mv_step_f); weapon set (r7 = -1): id = set*50+3, hash E89F8E36 (pm19C_pl_nm_2hg_mv_step_f).
"""
import struct

from roll_stamina import A

# SNAP and CONST moved 2026-12-19 past the side rolls (8270CE28..8270CFE0), so FRAME has room for the ROL? test
PLAY, FRAME, SNAP, CONST, END = 0x8270CB20, 0x8270CC60, 0x8270D000, 0x8270D100, 0x8270D108
DIAG_A, DIAG_B = 0x82974DA8, 0x82974E40      # A is 0x5C bytes (to 82974E04); B 0x40 (to 82974E80)
USE_PSPI = 0x8270C3A8                         # roll_patch's use_pspi word (cave, written only by the PSPI roll patch)
HOOK_PLAY, HOOK_FRAME = 0x822305EC, 0x8223066C
MOTION_FN, START_FN, SET_FN, SWAP_TEST, ENDED_FN = 0x8223DFC0, 0x822482B0, 0x8223D180, 0x82233668, 0x822381B0
ROLL_TAG = 0x524F4C4C


def hi(a): return (a + 0x8000) >> 16


def roll_test(a, reg, fail):
    a.lwz(0, 0x230, reg); a.lis(12, 0x524F); a.ori(12, 12, 0x4C00)   # 'ROL?' (L forward, W left, E right: tools/roll_side.py)
    a.raw(0x7D8C0278); a.raw(0x2B0C00FF); a.bc(12, 25, fail)          # xor r12,r12,r0; cmplwi cr6,r12,0xFF; bgt cr6 -> not a roll


def snap():
    a = A(SNAP)                                                       # r3 controller, r4 out (12 words)
    for k, off, o in ((4, 0x80, 0), (0x1C, 0xA4, 0x10), (0x20, 0xA4, 0x20)):
        a.li(5, 0); a.li(6, 0); a.li(7, 0); a.li(8, 0)
        a.lwz(9, k, 3); a.cmplwi6(9, 0); a.beq6('s%x' % o)
        a.lwz(9, off + 4, 9); a.cmplwi6(9, 0); a.beq6('s%x' % o)      # the layer's motion slot (player +0x80/+0xA4, its [1])
        a.lwz(9, 0, 9); a.cmplwi6(9, 0); a.beq6('s%x' % o)            # the playing instance
        a.lwz(5, 4, 9); a.lwz(6, 8, 9); a.lwz(7, 0x2C, 9); a.lwz(8, 0x30, 9)
        a.lab('s%x' % o)
        a.stw(5, o, 4); a.stw(6, o + 4, 4); a.stw(7, o + 8, 4); a.stw(8, o + 12, 4)
    a.blr()
    return a.done()


def play():
    a = A(PLAY)
    a.mflr(12); a.stw(12, -8, 1); a.std(31, -0x10, 1); a.std(30, -0x18, 1); a.std(29, -0x20, 1); a.std(28, -0x28, 1)
    a.stfd(31, -0x30, 1); a.stwu(1, -0x90, 1)
    a.mr(31, 3); a.mr(30, 4); a.mr(29, 7); a.fmr(31, 1)
    roll_test(a, 31, 'orig')
    a.mr(28, 29); a.raw(0x2F1CFFFF)                                   # cmpwi cr6,r28,-1
    a.bne6('haveset')
    a.mr(3, 31); a.bl(SET_FN); a.mr(28, 3)                            # -1: the weapon's set or M/W, as 8223DFC0 does
    a.lab('haveset')
    a.fmr(1, 31); a.mr(3, 31); a.mr(4, 30); a.mr(5, 28); a.li(7, 0)
    a.bl(START_FN)                                                    # 822482B0: no 0x2A..0x2E swap
    a.li(3, 1); a.b('diag')
    a.lab('orig')
    a.fmr(1, 31); a.mr(3, 31); a.mr(4, 30); a.li(6, 0); a.mr(7, 29)
    a.bl(MOTION_FN); a.b('out')                                       # not a roll: as before, no diagnostics
    a.lab('diag')
    a.lis(11, hi(DIAG_A)); a.addi(11, 11, DIAG_A)
    a.lwz(10, 0, 11); a.addi(10, 10, 1); a.stw(10, 0, 11)
    a.stw(30, 4, 11); a.stw(29, 8, 11); a.stw(28, 0xC, 11)
    a.lwz(10, 0x17C, 31); a.stw(10, 0x10, 11)
    a.lbz(10, 0x140, 31); a.stw(10, 0x14, 11)
    a.d(40, 10, 31, 8); a.stw(10, 0x18, 11)                            # lhz r10,8(r31)
    a.lwz(3, 0x168, 31); a.stw(3, 0x1C, 11)
    a.cmplwi6(3, 0); a.beq6('nosnap'); a.addi(4, 11, 0x20); a.bl(SNAP)
    a.lab('nosnap')
    a.mr(3, 31); a.bl(SWAP_TEST)
    a.lis(11, hi(DIAG_A)); a.addi(11, 11, DIAG_A)
    a.clrlwi(3, 3, 24); a.stw(3, 0x50, 11)
    a.lbz(10, 0x214, 31); a.stw(10, 0x54, 11); a.lwz(10, 0x230, 31); a.stw(10, 0x58, 11)
    a.lab('out')
    a.addi(1, 1, 0x90); a.lwz(12, -8, 1); a.mtlr(12)
    a.lfd(31, -0x30, 1); a.ld(28, -0x28, 1); a.ld(29, -0x20, 1); a.ld(30, -0x18, 1); a.ld(31, -0x10, 1); a.blr()
    return a.done()


def frame():
    a = A(FRAME)
    a.mflr(12); a.stw(12, -8, 1); a.std(31, -0x10, 1); a.std(30, -0x18, 1); a.stwu(1, -0x80, 1)
    a.mr(31, 3)
    a.bl(ENDED_FN); a.mr(30, 3)                                       # the game's own answer
    roll_test(a, 31, 'out')
    # a roll ends by its own clock only: 822381B0 also answers 1 for a looping motion (82247990 -> 82259820 -> 821FA018 -> 821FB890:
    # the playing instance's loop count +0x24 is -1), and the beta's mv_step rows loop, so it said 'ended' at frame 0
    a.lis(11, hi(USE_PSPI)); a.lwz(11, USE_PSPI, 11); a.cmplwi6(11, 0)
    a.lis(12, hi(CONST)); a.addi(12, 12, CONST)
    a.lwz(11, 0, 12); a.beq6('have'); a.lwz(11, 4, 12)                # end_frames_step, or end_frames_pspi with PSPI's roll
    a.lab('have')
    a.d(40, 10, 31, 0x226)                                            # lhz r10,0x226(r31): frames in state 10
    a.raw(0x7F0A5840)                                                 # cmplw cr6,r10,r11
    a.li(30, 0); a.blt6('diag'); a.li(30, 1)
    a.lab('diag')
    a.lis(11, hi(DIAG_B)); a.addi(11, 11, DIAG_B)
    a.lwz(10, 0, 11); a.addi(10, 10, 1); a.stw(10, 0, 11)
    a.stw(30, 4, 11); a.d(40, 10, 31, 0x226); a.stw(10, 8, 11); a.lwz(10, 0x17C, 31); a.stw(10, 0xC, 11)
    a.lwz(3, 0x168, 31); a.cmplwi6(3, 0); a.beq6('out'); a.addi(4, 11, 0x10); a.bl(SNAP)
    a.lab('out')
    a.mr(3, 30)
    a.addi(1, 1, 0x80); a.lwz(12, -8, 1); a.mtlr(12); a.ld(30, -0x18, 1); a.ld(31, -0x10, 1); a.blr()
    return a.done()


def rows(sheet):
    v = {r['id']: r['value'] for r in sheet['rows']}
    end_step, end_pspi = int(v.get('roll_end_frames_step', 45)), int(v.get('roll_end_frames_pspi', 60))
    p, f, s = play(), frame(), snap()
    assert PLAY + 4 * len(p) <= FRAME and FRAME + 4 * len(f) <= SNAP and SNAP + 4 * len(s) <= CONST
    w = lambda ws: b''.join(struct.pack('>I', x) for x in ws).hex().upper()
    bl = lambda frm, to: 0x48000001 | (to - frm) & 0x03FFFFFC
    return [
        {'id': 'roll-anim-play', 'type': 'bytes', 'address': '0x%08X' % PLAY, 'value': w(p), 'max_len': len(p) * 4,
         'purpose': 'The roll\'s motion starts with 822482B0 directly (no gun-stance 0x2A..0x2E swap); diagnostics A at %08X' % DIAG_A},
        {'id': 'roll-anim-frame', 'type': 'bytes', 'address': '0x%08X' % FRAME, 'value': w(f), 'max_len': len(f) * 4,
         'purpose': 'A roll ends after its own number of frames (a looping step motion counts as ended at once otherwise); diagnostics B at %08X' % DIAG_B},
        {'id': 'roll-anim-snap', 'type': 'bytes', 'address': '0x%08X' % SNAP, 'value': w(s), 'max_len': len(s) * 4,
         'purpose': 'Roll diagnostics: the motion layers\' playing instance (global id, hash, time, flags)'},
        {'id': 'roll-anim-const', 'type': 'bytes', 'address': '0x%08X' % CONST, 'value': struct.pack('>II', end_step, end_pspi).hex().upper(), 'max_len': 8,
         'purpose': 'roll_end_frames_step, roll_end_frames_pspi (read only)'},
        {'id': 'roll-anim-play-hook', 'type': 'be32', 'address': '0x%08X' % HOOK_PLAY, 'value': '0x%08X' % bl(HOOK_PLAY, PLAY), 'max_len': 4,
         'purpose': 'State 10\'s enter starts its motion through the roll\'s PLAY (was bl 8223DFC0)'},
        {'id': 'roll-anim-frame-hook', 'type': 'be32', 'address': '0x%08X' % HOOK_FRAME, 'value': '0x%08X' % bl(HOOK_FRAME, FRAME), 'max_len': 4,
         'purpose': 'The state 4/10 update asks the roll\'s FRAME whether the motion ended (was bl 822381B0)'},
    ]


