"""Makes the mission counter's names and texts fit, from sheets/counter_text.json (added 2026-12-26). Used by gen.py and preflight.py.

The lists. The counter gives its two lists (names 8238E400, a name's ranks 8238E040) a width of 270 and cuts whatever is wider: centred names on both sides,
the ranks at the end, where C, B, A, S and S2 stand. The window class can size itself to its lines, but the counter turns that off (its flags 8238E510,
82292CD8). `fit` sets the width once the lines are in: the widest line and `room`, never less than the game's own 270, so a list whose names fit is as it was.
The panel. Its first page (822CB9E8) has fixed rows of 18: the title on the first, the place on the second, what the mission asks for from the third on, the
party on the ninth; its second page (822CBC00) is the orders. The game breaks a line at the letter that no longer fits, wherever that is, and a title of two
lines runs into the place. `draw` breaks at words, `next` starts below the lines before it. The counter's own panel (822C43B0: a name and its text) gets the words too.
  draw        r3 = the text to draw as 8227F428 takes it (+4 where down, +8 the words, +0x18 how high a line is); gives back how many lines it made. One with more than
              fit is drawn in smaller letters (15 instead of 18): 12 lines instead of 10. about: the same where 7 fit, 9 when small
  first, next the same for a page's rows; where the next row may begin is kept in a word of the page's own stack that it doesn't use (+keep_at)"""
import struct
import coin_patch
from slot_patch import Asm, EQ, NE, LT, GE, GT, LE

FRAME = 0x480            # room for 460 letters: a line holds 36 at most (a letter takes 6 or more of 216), and at most 12 are taken
SMALL = 15               # how high a line of small letters is; the letters are 2 less, as the game's are 16 of 18


def page(a, n):
    keep = n['keep_at']; fp = a.o.d
    a.label('first'); a.lwz(11, 3, 4); a.stw(11, 3, keep)
    a.label('next'); a.w(0x7D8802A6); a.b(n['save_30'], 1); fp(37, 1, 1, -0x70); a.mr(31, 3)
    fp(48, 0, 31, 4); fp(48, 13, 31, keep); a.w(0xED806828); a.w(0xFC0C682E); fp(52, 0, 31, 4)        # fsubs f12,f0,f13; fsel f0,f12,f0,f13: the lower one
    a.b(n['draw'], 1); a.mulli(3, 3, n['row']); a.std(3, 1, 0x50); fp(50, 13, 1, 0x50); a.w(0xFDA06E9C); a.w(0xFDA06818)       # fcfid f13,f13; frsp f13,f13
    fp(48, 0, 31, 4); a.w(0xEC00682A); fp(52, 0, 31, keep); a.addi(1, 1, 0x70); a.b(n['load_30'])                            # fadds f0,f0,f13


def panel(a, n):
    fp = a.o.d
    # r31 the text's struct, r30 the words, r29 where they go, r28 how far the line is (in 16ths), r27 its last space, r26 the lines, r25 the letter, r24 how wide letters are drawn
    # (16 or, small, 13), r23 how far the last space was, r22 how many lines there is room for
    a.label('about'); a.li(4, n['about_lines']); a.b('draw-most')
    a.label('draw'); a.li(4, n['lines'])
    a.label('draw-most'); a.w(0x7D8802A6); a.b(n['save_22'], 1); fp(37, 1, 1, -FRAME); a.mr(31, 3); a.mr(22, 4); a.li(24, 16)
    a.label('draw-start'); a.li(26, 1); a.lwz(30, 31, 8); a.cmplwi(30, 0); a.bc(*EQ, 'draw-out'); a.addi(29, 1, 0x60); a.li(28, 16); a.li(27, 0)
    a.label('draw-next'); a.lhz(25, 30, 0); a.addi(30, 30, 2); a.cmpwi(25, 0); a.bc(*EQ, 'draw-end'); a.cmpw(26, 22); a.bc(*GT, 'draw-long')
    a.cmpwi(25, 10); a.bc(*EQ, 'draw-line'); a.mr(3, 25); a.b(n['letter'], 1); a.rlwinm(3, 3, 8, 24, 31); a.mullw(3, 3, 24)
    a.label('draw-check'); a.add(11, 28, 3); a.cmpwi(11, 16 * (n['wide'] - 1)); a.bc(*LE, 'draw-put')                     # the game's own rule (821BA998): a line breaks when it and one more are over
    a.cmpwi(25, 32); a.bc(*NE, 'draw-word'); a.li(25, 10); a.lhz(11, 30, 0); a.cmpwi(11, 10); a.bc(*EQ, 'draw-next')          # a space too many: the line ends there
    a.label('draw-line'); a.li(28, -16); a.li(3, 0); a.li(27, 0); a.addi(26, 26, 1); a.b('draw-put')
    a.label('draw-word'); a.addi(26, 26, 1); a.cmplwi(27, 0); a.bc(*EQ, 'draw-hard')
    a.li(11, 10); a.sth(11, 27, 0); a.sub(28, 28, 23); a.addi(28, 28, 16); a.li(27, 0); a.b('draw-check')
    a.label('draw-hard'); a.li(28, 16)                                       # one word wider than the line: the game breaks it here itself
    a.label('draw-put'); a.sth(25, 29, 0); a.addi(29, 29, 2); a.add(28, 28, 3); a.addi(28, 28, 32); a.cmpwi(25, 32); a.bc(*NE, 'draw-next')
    a.addi(27, 29, -2); a.mr(23, 28); a.b('draw-next')
    a.label('draw-long'); a.cmpwi(24, 16); a.bc(*NE, 'draw-end'); a.li(24, SMALL - 2); a.lis(11, struct.unpack('>I', struct.pack('>f', SMALL))[0] >> 16); a.stw(11, 31, 0x18); a.addi(22, 22, 2); a.b('draw-start')      # once more in small letters
    a.label('draw-end'); a.li(11, 0); a.sth(11, 29, 0); a.addi(11, 1, 0x60); a.stw(11, 31, 8); a.mr(3, 31); a.b(n['text'], 1)
    a.label('draw-out'); a.mr(3, 26); a.addi(1, 1, FRAME); a.b(n['load_22'])


def lists(a, n):
    fp = a.o.d
    # both run in the counter's own frame, at the end of its function: its return address is saved, +0x50 of its stack is free again
    a.label('names'); a.mr(3, 30); a.b('fit', 1); a.b(n['names_end'])
    a.label('ranks'); a.mr(3, 31); a.cmplwi(3, 0); a.bc(*EQ, 'ranks-none'); a.b('fit', 1); a.label('ranks-none'); a.mr(3, 31); a.b(n['ranks'] + 4)
    # fit: r3 the window; its lines are a chain (+0x84), each with its width (+0x8C, measured by the game as the line was put in)
    a.label('fit'); a.lwz(10, 3, 0xF4); a.lis(9, (n['least'] + 0x8000) >> 16); fp(48, 0, 9, n['least']); fp(48, 12, 9, n['room'])
    a.label('fit-line'); fp(48, 13, 10, 0x8C); a.w(0xEDAD602A); a.w(0xFF0D0000); a.w(0x40990008); a.w(0xFC006890)                  # fadds f13,f13,f12; fcmpu cr6,f13,f0; ble cr6,+8; fmr f0,f13
    a.lwz(10, 10, 0x84); a.cmplwi(10, 0); a.bc(*NE, 'fit-line')
    a.lwz(11, 3, 0x44); fp(52, 0, 1, 0x50); a.stw(11, 1, 0x54); a.addi(4, 1, 0x50); a.b(n['size'])


PARTS = (('panel', panel), ('page', page), ('lists', lists))
HOOKS = (('title', 'first', 1, "The mission panel's title: broken at words"), ('place', 'next', 1, "The mission panel's place: below the title"), ('needs', 'next', 1, 'What the mission asks for: below the place'),
         ('orders', 'draw', 1, "The mission's orders: broken at words"), ('name', 'draw', 1, "The counter panel's name: broken at words"), ('about', 'about', 1, "The counter panel's text: broken at words"),
         ('names', 'names', 0, "The counter's list of names: as wide as its longest"), ('ranks', 'ranks', 0, "The list of a mission's ranks: as wide as its longest"))


def build(sheet):
    n = coin_patch.numbers(sheet['code']); at = {}; code = {}
    if n['least'] + 0x8000 >> 16 != n['room'] + 0x8000 >> 16: raise SystemExit('counter_text: least and room must lie in one 64K')
    for p, f in PARTS:
        def body(o, f=f): f(Asm(o), dict(n, draw=at.get('draw', 0))); at.update({k: v for k, v in o.labels.items() if '-' not in k})
        code[p] = coin_patch.assemble(n[p + '_address'], body)
        if len(code[p]) > n[p + '_size']: raise SystemExit('counter_text: %s is %d of %d bytes' % (p, len(code[p]), n[p + '_size']))
    return code, at, n


def rows(sheet):
    if not sheet['on']: return []
    code, at, n = build(sheet)
    out = [{'id': 'counter-text-' + p, 'type': 'bytes', 'address': '0x%08X' % n[p + '_address'], 'value': code[p].hex().upper(), 'max_len': len(code[p]), 'original': '00' * len(code[p]),
            'purpose': "The mission counter's names and texts fit: %s (tools/counter_text_patch.py)" % p} for p, _ in PARTS]
    for hook, label, link, why in HOOKS:
        a = n[hook]; v = 18 << 26 | (at[label] - a) & 0x03FFFFFC | link
        out.append({'id': 'counter-text-hook-' + hook, 'type': 'be32', 'address': '0x%08X' % a, 'value': '0x%08X' % v, 'max_len': 4, 'original': '%08x' % n[hook + '_was'], 'purpose': why})
    return out
