"""Builds the slot machine's close-up into the game patch from sheets/slot_view.json (added 2026-12-24). Used by gen.py and preflight.py.

The close-up itself is scenery: 30 objects of type 4 (TObjUnbreak) in the casino, far above the room, one for every part that is shown, hidden or turned on
its own (obj_param rows first_row on, in our copy of the casino's map file). Three pieces of code work them, on the player's own game only:
  the call   script call 293 took a number and gave 0 back; now it is 'do': the number's top byte says what, the rest is its value (OPS). A game without
             this patch still gives 0, so the casino's script can tell and keeps to its windows.
  the look   the object class's own 'is it in sight' step (vtable +0xC, 8211C678) hides the parts that are off, turns the reels, shows the rest at once
  the frame  drawn once a frame from the list just before the game's windows (82269D00, list 2E): reads A, B and Y, turns the reels (the online game's
             speeds, PSUC.exe 6D9250, 6D9320, 6D9360), keeps the game's own display off (TWindowCtrl +0x26) and draws only the slot's frames
             (coin_box.json's boxes from first_box on)
Nothing stays behind: every call of the script winds a clock of hold_frames; when it runs out, the display comes back and the parts are gone."""
import struct
import coin_patch

PARTS = ['body', 'reel1', 'reel2', 'reel3', 'gadget'] + ['beam%d' % i for i in range(5)] + ['lamp%d' % i for i in range(5)] + ['prize%d' % i for i in range(8)] + \
        ['neon', 'fever', 'coin0', 'coin1', 'coin2', 'rates', 'rates2']
BIT = {p: i for i, p in enumerate(PARTS)}
OPS = {'open': 0, 'close': 1, 'pad': 2, 'lines': 3, 'win': 4, 'spin': 5, 'stops': 6, 'moving': 7, 'fever': 8}
BASE = sum(1 << BIT[p] for p in ('body', 'reel1', 'reel2', 'reel3', 'gadget', 'neon', 'rates'))
TIMER, MASK, NODE, FRAME, PAD, WIN, HELD, DEAF, REELS = 0, 4, 8, 12, 16, 20, 24, 28, 32      # the state; a reel: state, angle, speed, target, count
# The game's draw list takes the state for one of its objects and leaves it out while (u16 at +8) & 0x223 is set (822699CC): what lies at +8 has to stay under 0x10000. Until 0.6.430 WIN
# lay there, and a win of three red 7s, blue 7s or frogs (prize1, prize2, prize6) stopped the machine for good (the user, 2026-12-25). The draw list's own number is always small.
STATE_SIZE = REELS + 3 * 20
EQ, NE, LT, GE, GT, LE = (12, 2), (4, 2), (12, 0), (4, 0), (12, 1), (4, 1)


def stop_angle(s): return 0x79E7 + (21 - s) * 65535 // 21 & 0xFFFF


class Asm:
    """A few instructions by name over coin_patch.assemble."""
    def __init__(s, o): s.o = o; s.label, s.b, s.bc, s.la, s.w = o.label, o.b, o.bc, o.la, o.w
    def lwz(s, t, a, i): s.o.d(32, t, a, i)
    def lbz(s, t, a, i): s.o.d(34, t, a, i)
    def lhz(s, t, a, i): s.o.d(40, t, a, i)
    def ld(s, t, a, i): s.o.d(58, t, a, i)
    def std(s, t, a, i): s.o.d(62, t, a, i)
    def stw(s, t, a, i): s.o.d(36, t, a, i)
    def stb(s, t, a, i): s.o.d(38, t, a, i)
    def sth(s, t, a, i): s.o.d(44, t, a, i)
    def li(s, t, v): s.o.d(14, t, 0, v)
    def lis(s, t, v): s.o.d(15, t, 0, v)
    def addi(s, t, a, v): s.o.d(14, t, a, v)
    def mulli(s, t, a, v): s.o.d(7, t, a, v)
    def ori(s, t, a, v): s.o.d(24, a, t, v)
    def cmpwi(s, a, v): s.o.d(11, 0, a, v)
    def cmplwi(s, a, v): s.o.d(10, 0, a, v)
    def cmpw(s, a, b): s.w(31 << 26 | a << 16 | b << 11)
    def cmplw(s, a, b): s.w(31 << 26 | a << 16 | b << 11 | 32 << 1)
    def x(s, op, t, a, b): s.w(31 << 26 | t << 21 | a << 16 | b << 11 | op << 1)
    def add(s, t, a, b): s.x(266, t, a, b)
    def sub(s, t, a, b): s.x(40, t, b, a)
    def mullw(s, t, a, b): s.x(235, t, a, b)
    def divw(s, t, a, b): s.x(491, t, a, b)
    def or_(s, a, t, b): s.x(444, t, a, b)
    def and_(s, a, t, b): s.x(28, t, a, b)
    def andc(s, a, t, b): s.x(60, t, a, b)
    def slw(s, a, t, b): s.x(24, t, a, b)
    def extsh(s, a, t): s.x(922, t, a, 0)
    def mr(s, a, t): s.or_(a, t, t)
    def rlwinm(s, a, t, sh, mb, me): s.w(21 << 26 | t << 21 | a << 16 | sh << 11 | mb << 6 | me << 1)
    def bctrl(s, r): s.w(0x7C0003A6 | r << 21 | 9 << 16); s.w(0x4E800421)
    def enter(s, keep, size=0xA0):
        s.w(0x7D8802A6); s.stw(12, 1, -8)
        for i in range(keep): s.std(31 - i, 1, -0x10 - 8 * i)
        s.o.d(37, 1, 1, -size)
    def leave(s, keep, size=0xA0):
        s.addi(1, 1, size); s.lwz(12, 1, -8); s.w(0x7D8803A6)
        for i in range(keep): s.ld(31 - i, 1, -0x10 - 8 * i)
        s.w(0x4E800020)
    def const(s, r, v):
        if v < 0x8000: s.li(r, v)
        else: s.lis(r, v >> 16); s.ori(r, r, v & 0xFFFF)


def call(o, n):
    a = Asm(o); S = n['state_address']; reel = lambda i, f: REELS + 20 * i + 4 * f
    b0 = BIT['beam0']; lines = 0x3FF << b0; alight = 0x3FFFF << b0
    # ---- the end, first so that its place is known: parts gone, the display back, the buttons given back to who had them
    a.label('end'); a.enter(2); a.la(31, S)
    a.li(11, 0); a.stw(11, 31, MASK); a.stw(11, 31, TIMER)
    a.lis(10, (n['parent'] + 0x8000) >> 16); a.lwz(10, 10, n['parent']); a.cmplwi(10, 0); a.bc(*EQ, 'no-windows'); a.li(11, 1); a.stb(11, 10, 0x26); a.label('no-windows')
    a.lwz(30, 31, HELD)
    a.li(11, 0); a.stw(11, 31, HELD); a.cmpwi(30, 0); a.bc(*EQ, 'not-held')
    a.lis(10, (n['focus'] + 0x8000) >> 16); a.lwz(10, 10, n['focus']); a.cmpwi(10, 0); a.bc(*NE, 'uncount')                     # a window has them now and gives them back itself
    a.lis(10, (n['mode'] + 0x8000) >> 16); a.lwz(10, 10, n['mode']); a.cmpwi(10, 7); a.bc(*NE, 'uncount')
    a.li(3, 7); a.b(n['mode_off'], 1); a.b('counted')
    a.label('uncount'); a.li(3, -1); a.b(n['count'], 1)                    # what mode_on counted up and no mode_off of ours counts down
    a.label('counted'); a.addi(30, 30, -1); a.cmpwi(30, 0); a.bc(*GT, 'uncount')
    a.label('not-held'); a.leave(2)
    # ---- the script's call: r31 state, r30 what, r29 value, r28 answer
    a.label('call'); a.enter(4)
    a.la(31, S); a.b(n['pop'], 1)
    a.rlwinm(30, 3, 8, 24, 31); a.rlwinm(29, 3, 0, 8, 31); a.li(28, 1)
    a.cmplwi(30, OPS['open']); a.bc(*NE, 'on?')
    a.const(11, BASE); a.li(10, 1); a.addi(9, 29, BIT['coin0']); a.slw(10, 10, 9); a.or_(11, 11, 10); a.stw(11, 31, MASK)
    a.li(11, 0)
    for f in (WIN, FRAME, PAD, DEAF): a.stw(11, 31, f)
    a.const(10, stop_angle(0))
    for i in range(3): a.stw(11, 31, reel(i, 0)); a.stw(10, 31, reel(i, 1))
    # the buttons belong to the windows' kind while the close-up is up, as when the game opens a window (82278520): A, B and Y are read by that kind only
    a.lwz(11, 31, HELD); a.cmpwi(11, 0); a.bc(*NE, 'held'); a.li(11, 1); a.stw(11, 31, HELD); a.li(3, 7); a.b(n['mode_on'], 1); a.label('held')
    # the frame's place in the game's draw list, once: still ours?
    a.lwz(11, 31, NODE); a.cmpwi(11, 0); a.bc(*EQ, 'enlist')
    a.addi(11, 11, -1); a.mulli(11, 11, 0x1C); a.lis(10, (n['nodes'] + 0x8000) >> 16); a.lwz(10, 10, n['nodes']); a.add(11, 11, 10)
    a.lwz(10, 11, 0xC); a.cmplw(10, 31); a.bc(*NE, 'enlist')
    a.la(9, n['frame']); a.lwz(10, 11, 0x10); a.cmplw(10, 9); a.bc(*EQ, 'wind')
    a.label('enlist')
    a.mr(3, 31); a.la(4, n['frame']); a.li(5, n['list']); a.li(6, 0); a.b(n['enlist'], 1)
    a.rlwinm(3, 3, 0, 16, 31); a.cmplwi(3, 0xFFFF); a.bc(*EQ, 'no')
    a.addi(3, 3, 1); a.stw(3, 31, NODE); a.b('wind')
    a.label('no'); a.li(28, 0); a.b('end', 1); a.b('answer')
    a.label('on?')
    a.lwz(11, 31, TIMER); a.cmpwi(11, 0); a.bc(*NE, 'which'); a.li(28, 0); a.b('answer')
    a.label('which')
    for name in ('close', 'pad', 'lines', 'win', 'spin', 'stops', 'moving', 'fever'): a.cmplwi(30, OPS[name]); a.bc(*EQ, 'do-' + name)
    a.li(28, 0); a.b('wind')
    a.label('do-close')
    a.b('end', 1); a.b('answer')
    a.label('do-pad'); a.lwz(28, 31, PAD); a.li(11, 0); a.stw(11, 31, PAD); a.ori(28, 28, 0x100); a.b('wind')
    a.label('do-lines')
    a.lwz(11, 31, MASK); a.const(10, alight); a.andc(11, 11, 10); a.rlwinm(10, 29, b0, 0, 31); a.or_(11, 11, 10); a.stw(11, 31, MASK)
    a.li(11, 0); a.stw(11, 31, WIN); a.b('wind')
    a.label('do-win')
    a.rlwinm(10, 29, b0, 0, 31); a.stw(10, 31, WIN); a.lwz(11, 31, MASK); a.or_(11, 11, 10); a.stw(11, 31, MASK); a.li(11, 0); a.stw(11, 31, FRAME); a.stw(11, 31, PAD); a.b('wind')
    a.label('do-spin')
    a.lwz(11, 31, MASK); a.const(10, 0x1F << b0 | 0xFF << BIT['prize0']); a.andc(11, 11, 10); a.stw(11, 31, MASK)
    a.li(11, 0); a.stw(11, 31, WIN); a.li(10, 1)
    for i in range(3): a.stw(10, 31, reel(i, 0)); a.stw(11, 31, reel(i, 2)); a.li(9, 4 * i); a.stw(9, 31, reel(i, 4))
    a.b('wind')
    a.label('do-stops')
    a.li(8, 3)
    for i in range(3):
        a.rlwinm(10, 29, 32 - 5 * i & 31, 27, 31); a.addi(9, 10, 0); a.li(10, 21); a.sub(10, 10, 9)     # (21 - stop) x 65535 / 21 + 79E7
        a.lis(9, 1); a.addi(9, 9, -1); a.x(235, 10, 10, 9); a.li(9, 21); a.divw(10, 10, 9); a.addi(10, 10, 0x79E7); a.rlwinm(10, 10, 0, 16, 31)
        a.stw(10, 31, reel(i, 3)); a.stw(8, 31, reel(i, 0))
        a.li(9, n['first_stop'] if i == 0 else n['next_stop']); a.stw(9, 31, reel(i, 4))
    a.rlwinm(10, 29, 0, 16, 16); a.cmpwi(10, 0); a.bc(*EQ, 'wind'); a.li(9, n['long_stop']); a.stw(9, 31, reel(2, 4)); a.b('wind')
    a.label('do-moving')
    a.li(11, 0); a.stw(11, 31, PAD)                                         # what is pressed while the reels turn is for nothing
    a.lwz(11, 31, reel(0, 0)); a.lwz(10, 31, reel(1, 0)); a.or_(11, 11, 10); a.lwz(10, 31, reel(2, 0)); a.or_(11, 11, 10); a.cmpwi(11, 0); a.bc(*EQ, 'wind'); a.li(28, 2); a.b('wind')
    a.label('do-fever')
    a.lwz(11, 31, MASK); a.const(10, sum(1 << BIT[p] for p in ('neon', 'fever', 'rates', 'rates2'))); a.andc(11, 11, 10)
    a.const(10, 1 << BIT['neon'] | 1 << BIT['rates']); a.cmpwi(29, 0); a.bc(*EQ, 'calm'); a.const(10, 1 << BIT['fever'] | 1 << BIT['rates2'])
    a.label('calm'); a.or_(11, 11, 10); a.stw(11, 31, MASK)
    a.label('wind'); a.li(11, n['hold_frames']); a.stw(11, 31, TIMER)
    a.label('answer'); a.mr(3, 28); a.b(n['push'], 1); a.leave(4)


    # ---- the look: r3 the object
    a.label('look')
    a.lwz(11, 3, 0x1B4); a.addi(11, 11, -n['first_row']); a.cmplwi(11, len(PARTS)); a.bc(*GE, 'other')
    a.lwz(10, 3, 0x118); a.lis(9, n['height'] >> 16); a.ori(9, 9, n['height'] & 0xFFFF); a.cmplw(10, 9); a.bc(*EQ, 'part')      # the same rows are other models on other maps
    a.label('other'); a.b(n['look'])
    a.label('part'); a.enter(3)
    a.mr(31, 3); a.mr(30, 11); a.la(29, S)
    a.lwz(10, 29, TIMER); a.cmpwi(10, 0); a.bc(*EQ, 'hidden')
    a.li(9, 1); a.slw(9, 9, 30); a.lwz(10, 29, MASK); a.and_(10, 10, 9); a.cmpwi(10, 0); a.bc(*EQ, 'hidden')
    a.lwz(10, 29, WIN); a.and_(10, 10, 9); a.cmpwi(10, 0); a.bc(*EQ, 'shown')
    a.lwz(10, 29, FRAME); a.rlwinm(10, 10, 0, 28, 28); a.cmpwi(10, 0); a.bc(*EQ, 'shown')                # what won blinks, 8 frames on, 8 off
    a.label('hidden'); a.lhz(11, 31, 8); a.ori(11, 11, 0x400); a.sth(11, 31, 8); a.leave(3)
    a.label('shown')
    a.addi(11, 30, -BIT['reel1']); a.cmplwi(11, 3); a.bc(*GE, 'still')
    a.mulli(11, 11, 20); a.add(11, 11, 29); a.lwz(11, 11, REELS + 4); a.stw(11, 31, 0x120); a.lbz(11, 31, 0x138); a.ori(11, 11, 4); a.stb(11, 31, 0x138)
    a.label('still')
    a.mr(3, 31); a.b(n['look'], 1)
    a.lwz(11, 31, 0x1A4); a.cmpwi(11, 0); a.bc(*EQ, 'hidden')
    a.li(10, 0); a.stb(10, 31, 0x1DE); a.stw(10, 11, 0xC4); a.stw(10, 11, 0xCC); a.lis(9, 0x3F80); a.stw(9, 11, 0xC8)      # in full at once, no fading in
    a.lwz(11, 31, 0x1C4); a.rlwinm(11, 11, 0, 15, 12); a.stw(11, 31, 0x1C4)
    a.lhz(11, 31, 8); a.rlwinm(11, 11, 0, 22, 20); a.sth(11, 31, 8)
    a.lhz(3, 31, 0x1CA); a.mulli(4, 30, -8); a.addi(4, 4, 1000); a.b(n['order'], 1)                       # the see-through ones in this order
    a.leave(3)


def screen(o, n):
    a = Asm(o); S = n['state_address']
    # ---- the frame: r31 state, r30 the windows' master, r29 r28 r27
    a.label('frame'); a.enter(5)
    a.la(31, S); a.lwz(11, 31, TIMER); a.cmpwi(11, 0); a.bc(*EQ, 'gone')
    a.addi(11, 11, -1); a.stw(11, 31, TIMER)
    a.lis(30, (n['parent'] + 0x8000) >> 16); a.lwz(30, 30, n['parent']); a.cmpwi(11, 0); a.bc(*NE, 'live')
    a.b(n['code_address'], 1); a.b('gone')              # nobody called for so long: the end
    a.label('live')
    a.lwz(11, 31, FRAME); a.addi(11, 11, 1); a.stw(11, 31, FRAME)
    # whoever closed a window meanwhile gave the buttons away (822785C8): take them back; and if they cannot be had for deaf_frames, that is the end
    a.lis(29, (n['mode'] + 0x8000) >> 16); a.lwz(11, 29, n['mode']); a.cmpwi(11, 7); a.bc(*EQ, 'ours')
    a.li(3, 7); a.b(n['mode_on'], 1); a.lwz(11, 31, HELD); a.addi(11, 11, 1); a.stw(11, 31, HELD)
    a.lwz(11, 29, n['mode']); a.cmpwi(11, 7); a.bc(*EQ, 'ours')
    a.lwz(11, 31, HELD); a.addi(11, 11, -1); a.stw(11, 31, HELD)
    a.lwz(11, 31, DEAF); a.addi(11, 11, 1); a.stw(11, 31, DEAF); a.cmpwi(11, n['deaf_frames']); a.bc(*LT, 'asked'); a.b(n['code_address'], 1); a.b('gone')
    a.label('ours'); a.li(11, 0); a.stw(11, 31, DEAF); a.label('asked')
    for f, bit in (('confirm', 1), ('cancel', 2), ('key', 4)):
        a.li(3, 0)
        if f == 'key': a.li(4, n['y_action']); a.li(5, 0x400); a.li(6, -1); a.li(7, 0)
        else: a.li(4, 0x400); a.li(5, -1)
        a.b(n[f], 1); a.rlwinm(3, 3, 0, 24, 31); a.cmpwi(3, 0); a.bc(*EQ, 'not-' + f)
        a.lwz(11, 31, PAD); a.ori(11, 11, bit); a.stw(11, 31, PAD); a.label('not-' + f)
    # the reels
    a.addi(5, 31, REELS); a.li(6, 0); a.li(7, 3); a.li(8, 60)
    a.label('reel')
    a.lwz(11, 5, 0); a.cmpwi(11, 0); a.bc(*EQ, 'next')
    a.cmpwi(11, 1); a.bc(*NE, 'turning')
    a.lwz(10, 5, 16); a.addi(10, 10, -1); a.stw(10, 5, 16); a.cmpwi(10, 0); a.bc(*GE, 'next'); a.li(10, 2); a.stw(10, 5, 0); a.b('next')
    a.label('turning'); a.cmpwi(11, 4); a.bc(*EQ, 'landing')
    a.lwz(10, 5, 8); a.divw(9, 10, 8); a.lwz(4, 5, 4); a.add(4, 4, 9); a.rlwinm(4, 4, 0, 16, 31); a.stw(4, 5, 4)
    a.addi(10, 10, 1092); a.lis(9, 1); a.addi(9, 9, -1); a.cmplw(10, 9); a.bc(*LE, 'slower'); a.mr(10, 9); a.label('slower'); a.stw(10, 5, 8)
    a.cmpwi(11, 3); a.bc(*NE, 'next'); a.cmpwi(6, 0); a.bc(*NE, 'next')                                    # each waits for the one before it
    a.lwz(10, 5, 16); a.addi(10, 10, -1); a.stw(10, 5, 16); a.cmpwi(10, 0); a.bc(*GE, 'next'); a.li(10, 4); a.stw(10, 5, 0); a.b('next')
    a.label('landing')
    a.lwz(10, 5, 4); a.lwz(9, 5, 12); a.sub(4, 9, 10); a.extsh(4, 4); a.addi(10, 10, 1092); a.rlwinm(10, 10, 0, 16, 31); a.stw(10, 5, 4)
    a.cmpwi(4, 0); a.bc(*LT, 'next'); a.cmpwi(4, 1092); a.bc(*GE, 'next')
    a.stw(9, 5, 4); a.li(10, 0); a.stw(10, 5, 0)
    a.label('next')
    a.lwz(6, 5, 0); a.addi(5, 5, 20); a.addi(7, 7, -1); a.cmpwi(7, 0); a.bc(*NE, 'reel')
    # only our frames, then their words
    a.cmplwi(30, 0); a.bc(*EQ, 'gone')
    a.li(11, 1); a.stb(11, 30, 0x26)
    a.mr(3, 30); a.lwz(11, 30, 0); a.lwz(11, 11, 0x10); a.bctrl(11)                                         # as the windows' master does before them
    a.la(29, n['boxes_address'] + 8 * n['first_box']); a.li(28, n['our_boxes'])
    a.label('box')
    a.ld(3, 29, 0); a.w(0x2C230000); a.bc(*EQ, 'no-box'); a.b(n['find'], 1); a.cmplwi(3, 0); a.bc(*EQ, 'no-box')
    a.mr(27, 3); a.lwz(11, 27, 0); a.la(10, n['frame_vtable']); a.cmplw(11, 10); a.bc(*NE, 'no-box')
    a.lwz(11, 11, 0x10); a.bctrl(11); a.mr(3, 27); a.lwz(11, 27, 0); a.lwz(11, 11, 8); a.bctrl(11)
    a.label('no-box'); a.addi(29, 29, 8); a.addi(28, 28, -1); a.cmpwi(28, 0); a.bc(*NE, 'box')
    a.li(11, 0); a.stb(11, 30, 0x26)
    a.lis(10, (n['lists'] + 0x8000) >> 16); a.lwz(10, 10, n['lists']); a.stb(11, 10, 8 * n['text_list'] + 6)
    a.label('gone'); a.leave(5)


def numbers(sheet): return coin_patch.numbers({r['id']: r['value'] for r in sheet['rows']})


def build(sheet, boxes):
    n = numbers(sheet); b = coin_patch.numbers({r['id']: r['value'] for r in boxes['rows']})
    n.update(boxes_address=b['state_address'], find=b['find'], parent=b['parent'], frame_vtable=b['frame_vtable'], our_boxes=b['boxes'] - n['first_box'])
    at = {}
    def of(f): return lambda o: (f(o, n), at.update(o.labels))
    second = coin_patch.assemble(n['screen_address'], of(screen)); n['frame'] = at['frame']
    first = coin_patch.assemble(n['code_address'], of(call))
    for c, size in ((first, n['code_size']), (second, n['screen_size'])):
        if len(c) > size: raise SystemExit('slot_view: the code (%d of %d bytes) is too long' % (len(c), size))
    return first, second, at, n


def rows(sheet, boxes):
    c, c2, at, n = build(sheet, boxes)
    word = lambda i, a, v, was, why: {'id': i, 'type': 'be32', 'address': '0x%08X' % a, 'value': '0x%08X' % v, 'max_len': 4, 'original': '%08x' % was, 'purpose': why}
    return [{'id': 'slot-view-code', 'type': 'bytes', 'address': '0x%08X' % n['code_address'], 'value': c.hex().upper(), 'max_len': len(c), 'original': '00' * len(c),
             'purpose': "The slot machine's close-up: its end, its script call and its parts' look (tools/slot_patch.py)"},
            {'id': 'slot-view-screen', 'type': 'bytes', 'address': '0x%08X' % n['screen_address'], 'value': c2.hex().upper(), 'max_len': len(c2), 'original': '00' * len(c2),
             'purpose': "The slot machine's close-up: its frame (tools/slot_patch.py)"},
            word('slot-view-call', n['call_entry'], at['call'], n['call_was'], "Script call 293 works the slot machine's close-up (it gave 0 back for any number)"),
            word('slot-view-look', n['look_entry'], at['look'], n['look'], "Scenery's 'is it in sight' step asks the slot machine's close-up about its own parts first")]
