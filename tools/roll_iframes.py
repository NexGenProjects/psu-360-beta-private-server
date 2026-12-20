"""Roll i-frames (added 2026-12-19, the choice 'A) you can't be hit for a moment while rolling': the one exception to the frozen enemy hits,
client side only): built into the main patch by tools/roll_patch.py from sheets/roll.json iframe_frames; checked with capstone (~/psu-work/roll/iframes).

While the local player is rolling (state 10 with the step word 'ROLL' at +0x230) and the state's frame counter (+0x226, zeroed on
entry by 82238910, +1 a frame at 8222E670) is below iframe_frames, an enemy's hit on the player is dropped before anything happens:
TPlayerPad's receive-hit (vtable +0x2C = 822422D8) calls the actor receive-hit 821705F8 at 8224235C. 821705F8 is what asks the
attacker for its attack (vfunc +0x5C), plays the hit spot (821703D8) and queues the 0E00 hit report (82171EC8 -> 821722D0, the
TActorDamageManager), from which the server's 0E07 result brings damage, knockback and the damage state. Skipping it = a miss:
no damage, no knockback, no damage state, no 0E00. Outside the window the call goes on unchanged (a tail branch, r3-r10 untouched).
"""
import struct

HOOK = 0x8224235C           # bl 821705F8 in 822422D8 (TPlayerPad receive-hit)
BASE_HIT = 0x821705F8
CODE = 0x8270C840           # free: 8270C840-8270EFFF (roll 8270C000-8270C840, launcher 8270F000-8270F0C4)
ROLL_TAG, ROLL_KIND = 0x524F4C4C, 10


def code(iframe_frames):
    assert 0 <= iframe_frames < 0x8000
    w = [
        0x89630214,                                  # lbz r11,0x214(r3)    the player's state
        0x2B0B0000 | ROLL_KIND,                      # cmplwi cr6,r11,10
        None,                                        # bne cr6,go
        0x81630230,                                  # lwz r11,0x230(r3)    the action's step word
        0x3D80524F,                                  # lis r12,'RO'
        0x618C4C00,                                  # ori r12,r12,'L(nul)'
        0x7D8C5A78,                                  # xor r12,r12,r11
        0x2B0C00FF,                                  # cmplwi cr6,r12,0xFF  'ROL?': forward, left or right (roll_side.py)
        None,                                        # bgt cr6,go
        0xA1630226,                                  # lhz r11,0x226(r3)    frames since the roll began
        0x2B0B0000 | iframe_frames,                  # cmplwi cr6,r11,iframe_frames
        0x4D980020,                                  # bltlr cr6            inside the window: the hit is dropped (a miss)
        None,                                        # go: b 821705F8       the game's own receive-hit, as before
    ]
    go = CODE + 4 * 12
    w[2] = 0x409A0000 | (go - (CODE + 4 * 2)) & 0xFFFC
    w[8] = 0x41990000 | (go - (CODE + 4 * 8)) & 0xFFFC
    w[12] = 0x48000000 | (BASE_HIT - go) & 0x03FFFFFC
    return w


def rows(sheet):
    v = {r['id']: r['value'] for r in sheet['rows']}
    n = int(v.get('iframe_frames', 20))
    w = code(n)
    hook = 0x48000001 | (CODE - HOOK) & 0x03FFFFFC
    return [
        {'id': 'roll-iframes', 'type': 'bytes', 'address': '0x%08X' % CODE, 'value': b''.join(struct.pack('>I', x) for x in w).hex().upper(),
         'max_len': len(w) * 4,
         'purpose': 'Roll i-frames (roll.json iframe_frames): an enemy hit on the local player in the first %d frames of a roll is dropped like a miss' % n},
        {'id': 'roll-iframes-hook', 'type': 'be32', 'address': '0x%08X' % HOOK, 'value': '0x%08X' % hook, 'max_len': 4,
         'purpose': 'TPlayerPad\'s receive-hit (822422D8) asks the roll i-frames before the actor receive-hit 821705F8 (was bl 821705F8)'},
    ]


