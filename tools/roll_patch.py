"""Builds the player's roll from sheets/roll.json (added 2026-12-19). Used by gen.py.

rows(sheet): the main game patch's rows: the roll check (on the pad dispatch), the motion choice (on state 10's enter), the forward push
(on the state 4/10 update), the tuning words and the roll button in both default pad tables.
pspi_rows(sheet): the rows of '534507E9 - PSPI Roll.patch.toml', which the DLC Importer writes once it has put PSPI's roll into the game's
common packs: the common motion loader reads a longer name list (the game's 82 names + the two rolls) and use_pspi = 1, so the choice
plays PSPI's roll (common set slot 18) instead of the beta's own forward step (slot 3 of the weapon's set).
Worked out in ~/psu-work/roll (plan.md, tools/build_patch.py, its disassembly checked with capstone); nothing here is run by gen.py.
"""
import struct

import roll_anim
import roll_iframes
import roll_side
import roll_ppbar
import roll_stamina

ROLL_ACTION = 0x2E          # an unused key-config action slot (-1 in both default pad tables)
ROLL_KIND = 10              # 0102 kind = player state 10 (enter 822305B0, update 82230658: back to standing when the motion ends)
ROLL_TAG = 0x524F4C4C       # 'ROLL' in the 0102 step word (+0x38), kept at player +0x230
NAME_M, NAME_W = b'pm00M_pl_nm_00_mv_roll_f.ynm', b'pm00W_pl_nm_00_mv_roll_f.ynm'
PSPI_SLOT, STEP_SLOT = 18, 3
DIAG_FN, DIAG_DATA = 0x8270CB00, 0x82974D80    # diagnostics (roll.json diagnostics 1): counters u32 x 8 at DIAG_DATA (.data, never beside the code), the last state byte at +0x20


def diag_fn():
    """diag(r11 = 4 x counter): DIAG_DATA[r11] += 1; uses r0 and r12 only."""
    dh, dl = (DIAG_DATA + 0x8000) >> 16, DIAG_DATA & 0xFFFF
    return [0x3D800000 | dh, 0x398C0000 | dl, 0x7C0C582E, 0x30000001, 0x7C0C592E, 0x4E800020]      # addic r0,r0,1 (addi with r0 would read 0)


def part(v, key):
    """One of the roll's pieces on (roll.json with_stamina / with_iframes / with_pspi_bar, 1 when the row is missing): switched on one at a
    time after 0.6.322 hung on entering a lobby (added 2026-12-19)."""
    return int(v.get(key, 1)) != 0


def layout(sheet):
    v = {r['id']: r['value'] for r in sheet['rows']}
    cave = int(v['cave'], 16)
    return v, dict(check=cave, sel=cave + 0x3C0, move=cave + 0x140, names=cave + 0x200, str_m=cave + 0x360, str_w=cave + 0x380,
                   tune=cave + 0x3A0, flag=cave + 0x3A8, one=cave + 0x3AC, end=cave + 0x440)


def bl(frm, to):
    assert -0x2000000 <= to - frm < 0x2000000
    return 0x48000001 | (to - frm) & 0x03FFFFFC


def b(frm, to):
    return bl(frm, to) & ~1


def bc(frm, to, bo, bi):
    assert -0x8000 <= to - frm < 0x8000
    return 0x40000000 | bo << 21 | bi << 16 | (to - frm) & 0xFFFC


BEQ, BNE, BEQ6, BNE6, BGE6 = (12, 2), (4, 2), (12, 26), (4, 26), (4, 24)


def assemble(base, prog):
    labels, at = {}, base
    for x in prog:
        if isinstance(x, str): labels[x] = at
        else: at += 4
    words, at = [], base
    for x in prog:
        if isinstance(x, str): continue
        words.append(x(at, labels) if callable(x) else x)
        at += 4
    return words


def code(sheet):
    v, a = layout(sheet)
    side_on = part(v, 'with_side') if 'with_side' in v else False      # side rolls (roll_side.py, roll.json with_side)
    hi, lo = ROLL_TAG >> 16, ROLL_TAG & 0xFFFF
    diag = part(v, 'diagnostics') if 'diagnostics' in v else False

    def D(n):                                                    # diagnostics: count that the check got this far (roll.json diagnostics)
        return [0x39600000 | 4 * n, lambda p, L: bl(p, DIAG_FN)] if diag else []

    def held_probe():                                            # diagnostics: is the roll button held at all (any frame)?
        return [0x807F06D4, 0x38800000 | ROLL_ACTION, 0x38A00002, lambda p, L: bl(p, 0x8224E6D8),
                0x546B063F, lambda p, L: bc(p, L['noheld'], *BEQ)] + D(7) + ['noheld'] if diag else []

    dh, dl = (DIAG_DATA + 0x8000) >> 16, DIAG_DATA & 0xFFFF
    check = [
        0x7D8802A6, 0x9181FFF8, 0xFBE1FFF0, 0x9421FF90,          # mflr r12; stw r12,-8(r1); std r31,-0x10(r1); stwu r1,-0x70(r1)
        0x7C7F1B78,                                              # mr r31,r3 (TPlayerPad)
    ] + D(0) + [
        0x897F0214,                                              # lbz r11,0x214(r31): the player's state (= 0102 kind)
    ] + ([0x3D800000 | dh, 0x996C0000 | (dl + 0x20) & 0xFFFF] if diag else []) + [     # diagnostics: the last state seen (stb r11)
        0x2B0B0001, lambda p, L: bc(p, L['ok'], *BEQ6),          # 1 standing
        0x2B0B0008, lambda p, L: bc(p, L['ok'], *BEQ6),          # 8 moving
        0x2B0B0009, lambda p, L: bc(p, L['no'], *BNE6),          # 9 moving
        'ok',
    ] + D(1) + [
        0x807F06D4, 0x2B030000, lambda p, L: bc(p, L['no'], *BEQ6),   # TPlyPadInput (+0x6D4), none -> no roll
    ] + D(2) + held_probe() + [
        0x807F06D4,                                              # r3 = TPlyPadInput again (the probe used it)
        lambda p, L: bl(p, 0x8224E508),                          # free play? (no menu, talk or event)
        0x546B063F, lambda p, L: bc(p, L['no'], *BEQ),
    ] + D(3) + [
        0x807F06D4, 0x3880002C, 0x38A00002,                      # action 0x2C (B: the action palette) held -> RT stays the palette's
        lambda p, L: bl(p, 0x8224E6D8),
        0x546B063F, lambda p, L: bc(p, L['no'], *BNE),
    ] + D(4) + [
        0x807F06D4, 0x38800000 | ROLL_ACTION, 0x38A00002, 0x38C00000,  # the roll action pressed this frame (group 2: field play)
        lambda p, L: bl(p, 0x8224E678),
        0x546B063F, lambda p, L: bc(p, L['no'], *BEQ),
    ] + D(5) + ([
        0x7FE3FB78, lambda p, L: bl(p, roll_stamina.TRY),       # enough stamina? (spends it; else the game's can't sound, roll_stamina.py)
        0x546B063F, lambda p, L: bc(p, L['no'], *BEQ),
    ] if part(v, 'with_stamina') else []) + [
    ] + D(6) + ([
        0x7FE3FB78, lambda p, L: bl(p, roll_side.SIDE),          # the direction (roll_side.direction): LB + right stick right/left -> ROLE/ROLW,
        0x7C651B78,                                              # else ROLL; mr r5,r3 (2026-12-19: RT starts every roll)
        0x7FE3FB78, 0x38800000 | ROLL_KIND,                      # r3 = player pad, r4 = 10
    ] if side_on else [
        0x7FE3FB78, 0x38800000 | ROLL_KIND,                      # r3 = player pad, r4 = 10
        0x3CA00000 | hi, 0x60A50000 | lo,                        # r5 = 'ROLL'
    ]) + [
        0x80DF0124, 0x38FF0114, 0x39000001,                      # r6 = heading (+0x124), r7 = &position (+0x114), r8 = 1 (here and sent)
        lambda p, L: bl(p, 0x82245B48),                          # the game's own 0102 builder and sender
        0x38600001, lambda p, L: b(p, L['out']),                 # handled
        'no',
        0x7FE3FB78, lambda p, L: bl(p, 0x8223FE90),              # the call the hook replaced
        'out',
        0x38210070, 0x8181FFF8, 0x7D8803A6, 0xEBE1FFF0, 0x4E800020,
    ]
    fh, fl = (a['flag'] + 0x8000) >> 16, a['flag'] & 0xFFFF
    sel = [
        0x3880000D,                                              # li r4,0xD (the original: down_wake)
        0x801F0230,                                              # lwz r0,0x230(r31): the action's step word
        0x3D800000 | hi, 0x618C0000 | lo, 0x7F006000, 0x4C9A0020,  # not 'ROLL' -> back as it was (bnelr cr6)
        0x3D800000 | fh, 0x800C0000 | fl,                        # lwz r0,use_pspi
        0x2F000000,                                              # cmpwi cr6,r0,0
        0x38800000 | STEP_SLOT, 0x419A0008,                      # no PSPI roll: slot 3, the common set's forward step (the gun sets have no steps,
                                                                 # 2026-12-19: twin guns slid with no motion); beq cr6,+8 past the next
        0x38800000 | PSPI_SLOT,                                  # PSPI's roll: common set slot 18
        0x881F04F1, 0x2B000001, 0x4D990020,                      # lbz r0,0x4F1(r31) (0 male, 1 female); bgtlr cr6 (others keep r7)
        0x7C070378, 0x4E800020,                                  # mr r7,r0 (common set M or W); blr
    ]
    if side_on:                                                  # side rolls: W -> slot 5, E -> 6, L -> 3 (PSPI's rolls replace the common steps)
        own = int(v.get('pspi_roll_motion', 0)) == 3
        sel = roll_side.sel_words(slots=(18, 19, 15) if own else (3, 5, 6), more=(('S', 39 if own else 4), ('F', 38 if own else 3)))   # own slots (DLC Importer mode 3) or the steps
    th, tl = (a['tune'] + 0x8000) >> 16, a['tune'] & 0xFFFF
    keep_run = part(v, 'keep_run_speed') if 'keep_run_speed' in v else False
    oh, ol = (a['one'] + 0x8000) >> 16, a['one'] & 0xFFFF
    move = [
        0x7C7F1B78,                                              # mr r31,r3 (the instruction the hook replaced)
        0x7D8802A6, 0x9181FFF8, 0xFBC1FFE8, 0xDBE1FFE0, 0x9421FF80 if side_on else 0x9421FF90,
        0x7C9E2378,                                              # mr r30,r4: this frame's new position (collision applies after)
        0x801F0230, 0x3D80524F, 0x618C4C00, 0x7D8C0278, 0x2B0C00FF,   # 'ROL?' (forward, left or right): xor with 'ROL\0', at most 0xFF
        lambda p, L: bc(p, L['done'], 12, 25),                    # not a roll (state 4 shares this update)
    ] + ([
        0x7D2C42E6, 0x3D608297, 0x912B4C00,                      # keep_run_speed: mftb r9; the run's last-order time (82974C00) = now, so the
    ] if keep_run else []) + [                                   # run speed-up doesn't reset over the roll (run_patch.py: a gap > 0.15 s resets it)
        0x3D600000 | th, 0x816B0000 | (tl + 4) & 0xFFFF,         # frames that move
        0xA01F0226, 0x7F005840,                                  # lhz r0,0x226(r31) (frames in this state); cmplw cr6,r0,r11
        lambda p, L: bc(p, L['done'], *BGE6),
    ] + ([0x807F0124, 0x881F0233, 0x2B000057, 0x409A0008, 0x38634000, 0x2B000045, 0x409A0008, 0x3863C000,
          0x2B000053, 0x409A0008, 0x38638000, 0x90610050,   # back 'S': the heading turned round (added 2026-12-24); heading, +0x4000 left 'W', -0x4000 right 'E'
          lambda p, L: bl(p, 0x825B32C0), 0xFFE00890, 0x80610050, lambda p, L: bl(p, 0x825B3338)]                          # sin -> f31, cos -> f1
         if side_on else [
        0x807F0124, lambda p, L: bl(p, 0x825B32C0), 0xFFE00890,  # sin(heading) -> f31
        0x807F0124, lambda p, L: bl(p, 0x825B3338),              # cos(heading) -> f1
    ]) + [
        0x3D600000 | th, 0xC00B0000 | tl,                        # lfs f0,units a frame
    ] + ([
        0x3D608297, 0xC18B4C0C,                                  # keep_run_speed: f12 = the run's multiplier (82974C0C, 1.0 .. 1.5)
        0x3D800000 | oh, 0xC16C0000 | ol,                        # f11 = 1.0
        0xFF0C5800, 0x40980008, 0xFD805890,                      # at least 1.0 (0 before the first run order)
        0xEC000332,                                              # step x= multiplier: the roll moves at the run's speed
    ] if keep_run else []) + [
        0xC1BE0000, 0xEDBF683A, 0xD1BE0000,                      # x += sin * step
        0xC1BE0008, 0xEDA1683A, 0xD1BE0008,                      # z += cos * step
        'done',
        0x7FE3FB78, 0x38210080 if side_on else 0x38210070, 0x8181FFF8, 0x7D8803A6, 0xEBC1FFE8, 0xCBE1FFE0, 0x4E800020,
    ]
    cw, sw, mw = assemble(a['check'], check), assemble(a['sel'], sel), assemble(a['move'], move)
    # move may run past +0x200 (the PSPI loader's name list, used only with pspi_roll_motion 1) up to the roll names at +0x360
    assert len(cw) * 4 <= 0x140 and len(sw) * 4 <= 0x80 and len(mw) * 4 <= (0xC0 if int(v.get('pspi_roll_motion', 0)) == 1 else 0x220)
    return v, a, cw, sw, mw


def words(ws):
    return b''.join(struct.pack('>I', w) for w in ws).hex().upper()


def rows(sheet):
    if not int({r['id']: r['value'] for r in sheet['rows']}.get('enabled', 1)):      # the roll off (roll.json enabled 0)
        return []
    v, a, cw, sw, mw = code(sheet)
    button = int(v['button']) & 0xFFFFFFFF
    tune = struct.pack('>fI', float(v['step_units']), int(v['move_frames'])).hex().upper()
    dg = [{'id': 'roll-diagnostics', 'type': 'bytes', 'address': '0x%08X' % DIAG_FN, 'value': words(diag_fn()), 'max_len': 24,
           'purpose': 'Roll diagnostics (roll.json diagnostics): counts how far each roll check gets, at %08X (read with the Memory Profiler)' % DIAG_DATA}]         if 'diagnostics' in v and part(v, 'diagnostics') else []
    return dg + [
        {'id': 'roll-check', 'type': 'bytes', 'address': '0x%08X' % a['check'], 'value': words(cw), 'max_len': len(cw) * 4,
         'purpose': 'The roll (roll.json): on the roll button in free play, sends the game\'s own action packet 0102 as kind 10 with the step word ROLL'},
        {'id': 'roll-choice', 'type': 'bytes', 'address': '0x%08X' % a['sel'], 'value': words(sw), 'max_len': len(sw) * 4,
         'purpose': 'The roll\'s motion: PSPI\'s roll (common slot 18) when the PSPI roll patch set use_pspi, else the weapon\'s forward step (slot 3)'},
        {'id': 'roll-move', 'type': 'bytes', 'address': '0x%08X' % a['move'], 'value': words(mw), 'max_len': len(mw) * 4,
         'purpose': 'The roll pushes the player forward step_units a frame for move_frames frames (the game\'s collision applies)'},
        {'id': 'roll-tuning', 'type': 'bytes', 'address': '0x%08X' % a['tune'], 'value': tune, 'max_len': 8,
         'purpose': 'Roll tuning: units a frame (f32), frames that move (u32)'},
        {'id': 'roll-one', 'type': 'be32', 'address': '0x%08X' % a['one'], 'value': '0x3F800000', 'max_len': 4,
         'purpose': 'Roll: 1.0, the least the run multiplier counts as (keep_run_speed)'},
        {'id': 'roll-pad-hook', 'type': 'be32', 'address': v['pad_hook'], 'value': '0x%08X' % bl(int(v['pad_hook'], 16), a['check']), 'max_len': 4,
         'purpose': 'TPlayerPad\'s pad dispatch asks the roll check first (was bl 8223FE90, which the check calls when there is no roll)'},
        {'id': 'roll-enter-hook', 'type': 'be32', 'address': v['enter_hook'], 'value': '0x%08X' % bl(int(v['enter_hook'], 16), a['sel']), 'max_len': 4,
         'purpose': 'State 10\'s enter asks the roll\'s motion choice (was li r4,0xD)'},
        {'id': 'roll-move-hook', 'type': 'be32', 'address': v['move_hook'], 'value': '0x%08X' % bl(int(v['move_hook'], 16), a['move']), 'max_len': 4,
         'purpose': 'The state 4/10 update runs the roll\'s forward push (was mr r31,r3)'},
        {'id': 'roll-button', 'type': 'be32', 'address': '0x82014638', 'value': '0x%08X' % button, 'max_len': 4,
         'purpose': 'The roll button: key-config action 0x2E in the default pad table (8 = RT)'},
        {'id': 'roll-button-2', 'type': 'be32', 'address': '0x82014480', 'value': '0x%08X' % button, 'max_len': 4,
         'purpose': 'The roll button in the other default pad table'},
    ] + ([
        {'id': 'chat-key-off', 'type': 'be32', 'address': '0x82014690', 'value': '0xFFFFFFFF', 'max_len': 4,
         'purpose': 'Key config: action 0x44 (the chat log Public / Party switch, RT in the game) set to no button (was 8 = RT); RT is now the roll button'},
        {'id': 'chat-key-off-2', 'type': 'be32', 'address': '0x820144D8', 'value': '0xFFFFFFFF', 'max_len': 4,
         'purpose': 'Key config: action 0x44 set to no button in the other default pad table too (was 8 = RT)'},
        {'id': 'ui-rt-key-off', 'type': 'be32', 'address': '0x82014674', 'value': '0xFFFFFFFF', 'max_len': 4,
         'purpose': 'Key config: action 0x3D (RT handed to the on-screen windows as key 0x84 by 822BA408, group 0x180: what opened the quick chat on RT) set to no button (was 8 = RT)'},
        {'id': 'ui-rt-key-off-2', 'type': 'be32', 'address': '0x820144BC', 'value': '0xFFFFFFFF', 'max_len': 4,
         'purpose': 'Key config: action 0x3D set to no button in the other default pad table too (was 8 = RT)'},
        {'id': 'quickchat-rt-key-off', 'type': 'be32', 'address': '0x820146D0', 'value': '0xFFFFFFFF', 'max_len': 4,
         'purpose': 'Key config: action 0x54 (the quick chat on RT: 821C10F4 reads it in group 0x1100, then the chat shortcut code 822B4368) set to no button (was 8 = RT)'},
        {'id': 'quickchat-rt-key-off-2', 'type': 'be32', 'address': '0x82014518', 'value': '0xFFFFFFFF', 'max_len': 4,
         'purpose': 'Key config: action 0x54 set to no button in the other default pad table too (was 8 = RT)'},
        {'id': 'shoulder-rt-key-off', 'type': 'be32', 'address': '0x820146DC', 'value': '0xFFFFFFFF', 'max_len': 4,
         'purpose': 'Key config: action 0x57 (RT in the 822837C0 shoulder check 0x56 RB / 0x57 RT / 0x58 LB / 0x59 LT, group 2) set to no button (was 8 = RT); RB, LB and LT keep it'},
        {'id': 'shoulder-rt-key-off-2', 'type': 'be32', 'address': '0x82014524', 'value': '0xFFFFFFFF', 'max_len': 4,
         'purpose': 'Key config: action 0x57 set to no button in the other default pad table too (was 8 = RT)'},
    ] if part(v, 'chat_key_off') else []) + [
    ] + (roll_side.rows(sheet, roll_stamina.TRY)[0] if 'with_side' in v and part(v, 'with_side') else []) + (roll_stamina.rows(stamina_values(v))[0] if part(v, 'with_stamina') else []) + (roll_iframes.rows(sheet) if part(v, 'with_iframes') else []) + roll_anim.rows(sheet)


def stamina_values(v):
    """roll.json's stamina_ rows as roll_stamina.rows() takes them."""
    return {k[len('stamina_'):]: val for k, val in v.items() if k.startswith('stamina_')}


def pspi_rows(sheet):
    v, a = layout(sheet)
    if not int(v.get('enabled', 1)):
        return []
    names = bytes.fromhex(v['common_names'])
    assert len(names) == 82 * 4
    names += struct.pack('>II', a['str_m'], a['str_w'])
    span = 0x82710000 - a['names']
    bar = roll_ppbar.pspi_bar_rows(sheet) if part(v, 'with_stamina') and part(v, 'with_pspi_bar') else []
    if int(v.get('pspi_roll_motion', 0)) != 1:       # 0 off / 2 PSPI's roll in place of the step (DLC Importer): no loader list; only the PP bar
        return bar
    return [
        ('0x82257FAC', 'be32', '0x3D608271', 'The common motion loader (82257EA8) reads its name list from the cave (was lis r11,0x8274)'),
        ('0x82257FB0', 'be32', '0x%08X' % (0x3B8B0000 | (0x10000 - span) & 0xFFFF), 'addi r28,r11,-0x%X: the list at %08X (was addi r28,r11,0x63D0)' % (span, a['names'])),
        ('0x82257FE0', 'be32', '0x397C0150', 'Two names more: the rolls M and W (was addi r11,r28,0x148)'),
        ('0x%08X' % a['names'], 'array', '0x' + names.hex().upper(), 'The game\'s 82 common .ynm names and the two rolls'),
        ('0x%08X' % a['str_m'], 'array', '0x' + (NAME_M + b'\0').hex().upper(), NAME_M.decode()),
        ('0x%08X' % a['str_w'], 'array', '0x' + (NAME_W + b'\0').hex().upper(), NAME_W.decode()),
        ('0x%08X' % a['flag'], 'be32', '0x00000001', 'use_pspi: the roll plays PSPI\'s roll'),
    ] + bar


def pspi_block(sheet):
    """The [[patch]] block of the PSPI roll patch file (the DLC Importer adds the header from the main patch)."""
    lines = ['[[patch]]', '    name = "PSPI Roll"', '    desc = "Phantasy Star Portable 2 Infinity\'s PP bar as the roll stamina bar, and its roll animation when pspi_roll_motion is 1 (DLC Importer --roll)"',
             '    author = "PSU 360 Beta Private Server"', '    is_enabled = true']
    for addr, kind, val, why in pspi_rows(sheet):
        lines += ['', '    # ' + why, '    [[patch.%s]]' % kind, '        address = %s' % addr, '        value = %s' % (('"%s"' % val) if kind == 'array' else val)]
    return '\n'.join(lines) + '\n'
