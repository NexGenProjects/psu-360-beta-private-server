"""Builds the casino's corner display from sheets/coin_box.json, and keeps the casino's lights out of the script queue (added 2026-12-24). Used by gen.py and preflight.py.

The display: S2C 0D04 (the script number answer) with a kind byte no script uses (+0x3C) names a box (+0x3D) and shows or hides it (+0x3E). From +0x48 on,
which the game's own swap (82216E98) leaves alone, big-endian: x, y, width, height as floats, then the text (UTF-16, ends with a zero; the game's colour marks
F801 red, F804 silver, F805 yellow, F806 orange, F80F black work in it). The server decides every place, size and word.
  box 0  the game's amount box (TWindowPossessionParam, window_money, the one shops show the Meseta in) with its number taken out and its width set
  box 1, 2  the game's plain message frame (TWindowMessage, 822937D8). Such a window joins the list of those that want the buttons (8271B2CC), and with
            the first one the pad belongs to the windows (mode 7) and nobody can walk, unless the byte at 828F967C is 1 as it starts: then it stays out
Boxes are found again by their handles (8226BBB0 gives 0 for one the game has closed since) and made anew when a place's change took them. Hidden: box 0 by
its own switch (+0xB8), the others put far outside the screen. A game without this patch finds no script waiting for that kind and does nothing.

The queue: every change of a map flag also puts a note for the place's scripts into a queue of 34 (82307400, pool 82306C68), which is only read while no
script runs; the roulette's lights filled it during a slot machine's script and the game stopped (2026-12-24, 'pressed b after I did 2 coins it froze').
Nothing in the casino's scripts waits for a flag, so notes of its map are not written."""
import struct

SIZE, NOTE = 0x3C0, 0x40        # bytes at code_address: the display, then the queue's gate


def assemble(at0, body):
    """body(o) writes the words with o.d, o.b, o.bc, o.w, o.label; run twice, the second time every label is known."""
    class O: pass
    o = O(); o.labels = {}
    for _ in range(2):
        o.words = []
        o.at = lambda: at0 + len(o.words) * 4
        o.w = o.words.append
        def d(op, rt, ra, imm): o.words.append(op << 26 | rt << 21 | ra << 16 | imm & 0xFFFF)
        def b(t, link=0): o.words.append(18 << 26 | ((o.labels.get(t, o.at()) if isinstance(t, str) else t) - o.at()) & 0x03FFFFFC | link)
        def bc(bo, bi, lb): o.words.append(16 << 26 | bo << 21 | bi << 16 | (o.labels.get(lb, o.at()) - o.at()) & 0xFFFC)
        def label(n): o.labels[n] = o.at()
        def la(r, a): d(15, r, 0, (a + 0x8000) >> 16); d(14, r, r, a)
        o.d, o.b, o.bc, o.label, o.la = d, b, bc, label, la
        body(o)
    return struct.pack('>%dI' % len(o.words), *[x & 0xFFFFFFFF for x in o.words])


def numbers(v): return {k: int(x, 16) if isinstance(x, str) and x.startswith('0x') else x for k, x in v.items()}


def display(o, n):
    d, b, bc, la, label = o.d, o.b, o.bc, o.la, o.label
    mr = lambda a, s: o.w(31 << 26 | s << 21 | a << 16 | s << 11 | 0x378)
    beq, bne = (12, 2), (4, 2)
    d(34, 11, 3, 0x3C); d(10, 0, 11, n['kind']); bc(*beq, 'ours')          # lbz r11,0x3C(r3); cmplwi; beq ours
    o.w(n['hook_word']); b(n['hook'] + 4)                                  # every other kind goes on as before
    label('ours')
    o.w(0x7D8802A6); d(36, 12, 1, -8)                                      # mflr r12; stw r12,-8(r1)
    for r, at in ((31, -0x10), (30, -0x18), (29, -0x20), (28, -0x28)): d(62, r, 1, at)
    d(37, 1, 1, -0xA0)
    mr(31, 3)
    d(34, 29, 31, 0x3D); d(10, 0, 29, n['boxes'] - 1); bc(12, 1, 'out')      # the box's number
    la(30, n['state_address'])
    o.w(29 << 21 | 21 << 26 | 11 << 16 | 3 << 11 | 0 << 6 | 28 << 1)       # rlwinm r11,r29,3,0,28
    o.w(0x7FDE5A14)                                                        # add r30,r30,r11: where its handle is kept
    # the box, if it is still there
    d(58, 3, 30, 0); o.w(0x2C230000); bc(*beq, 'none')                     # ld r3; cmpdi r3,0
    b(n['find'], 1); d(10, 0, 3, 0); bc(*beq, 'none')
    mr(28, 3); d(32, 11, 28, 0)
    d(10, 0, 29, 0); bc(*bne, 'frame-class')
    la(10, n['box_vtable']); b('compare')
    label('frame-class'); la(10, n['frame_vtable'])
    label('compare'); o.w(0x7C0B5040); bc(*beq, 'have')                    # cmplw r11,r10: still a box of that class
    label('none')
    d(34, 11, 31, 0x3E); d(10, 0, 11, 0); bc(*beq, 'out')                  # nothing to hide
    d(15, 11, 0, (n['parent'] + 0x8000) >> 16); d(32, 3, 11, n['parent']); d(10, 0, 3, 0); bc(*beq, 'out')
    d(10, 0, 29, 0); bc(*bne, 'new-frame')
    d(14, 4, 0, 1); b(n['open'], 1); b('made')                             # the amount box, kind 1
    label('new-frame')
    d(14, 10, 0, 1); d(15, 11, 0, (n['no_focus'] + 0x8000) >> 16); d(38, 10, 11, n['no_focus'])      # this one is only looked at (cleared by the window's own start)
    d(14, 4, 0, 0); d(14, 5, 0, 0); b(n['open_frame'], 1)
    label('made')
    o.w(0x2C23FFFF); bc(*beq, 'out')                                       # cmpdi r3,-1
    d(62, 3, 30, 0); b(n['find'], 1); d(10, 0, 3, 0); bc(*beq, 'out')
    mr(28, 3)
    d(10, 0, 29, 0); bc(*bne, 'have')
    d(32, 3, 28, 0xB0); d(10, 0, 3, 0); bc(*beq, 'have')                   # the amount's place on the layout: given back, so no number is drawn
    b(n['release'], 1); d(14, 11, 0, 0); d(36, 11, 28, 0xB0)
    label('have')
    d(34, 11, 31, 0x3E)
    d(10, 0, 29, 0); bc(*bne, 'frame')
    # the amount box
    d(38, 11, 28, 0xB8); d(10, 0, 11, 0); bc(*beq, 'out')                  # stb r11,0xB8: shown or not
    la(10, n['text_address']); d(36, 10, 28, 0xAC)                         # its label is our text, copied to a place of its own
    d(14, 11, 31, 0x58); d(14, 9, 0, 31)
    label('copy')
    d(40, 8, 11, 0); d(44, 8, 10, 0); d(14, 11, 11, 2); d(14, 10, 10, 2)
    d(14, 9, 9, -1); d(10, 0, 9, 0); bc(*beq, 'copied'); d(10, 0, 8, 0); bc(*bne, 'copy')
    label('copied'); d(14, 8, 0, 0); d(44, 8, 10, 0)
    d(32, 11, 28, 0x94); d(10, 0, 11, 0); bc(*beq, 'out'); d(32, 4, 11, 4); d(10, 0, 4, 0); bc(*beq, 'out')
    d(14, 3, 1, 0x50); la(5, n['name_center']); b(n['part'], 1)            # the layout's middle piece: as wide as asked
    d(32, 11, 1, 0x50); d(10, 0, 11, 0); bc(*beq, 'place'); d(32, 3, 11, 4); d(48, 1, 31, 0x50); b(n['set_wide'], 1)
    d(32, 3, 1, 0x50); b(n['release'], 1)
    label('place')
    d(32, 11, 28, 0x94); d(32, 4, 11, 4); d(14, 3, 1, 0x50); la(5, n['name_original']); b(n['part'], 1)
    d(32, 11, 1, 0x50); d(10, 0, 11, 0); bc(*beq, 'out'); d(32, 3, 11, 4); d(48, 1, 31, 0x48); d(48, 2, 31, 0x4C); b(n['set_place'], 1)
    d(32, 3, 1, 0x50); b(n['release'], 1); b('out')
    # a frame
    label('frame')
    d(10, 0, 11, 0); bc(*bne, 'show')
    d(15, 11, 0, 0xC4FA); d(36, 11, 1, 0x50); d(36, 11, 1, 0x54); b('move')     # -2000, -2000
    label('show')
    d(32, 11, 31, 0x48); d(36, 11, 1, 0x50); d(32, 11, 31, 0x4C); d(36, 11, 1, 0x54)
    label('move')
    mr(3, 28); d(14, 4, 1, 0x50); d(32, 11, 28, 0); d(32, 11, 11, 0x54); o.w(0x7D6903A6); o.w(0x4E800421)     # its own "move to"
    d(34, 11, 31, 0x3E); d(10, 0, 11, 0); bc(*beq, 'out')
    mr(3, 28); d(14, 4, 31, 0x50); d(32, 11, 28, 0); d(32, 11, 11, 0x58); o.w(0x7D6903A6); o.w(0x4E800421)    # its own "size"
    d(58, 3, 30, 0); d(14, 4, 31, 0x58); d(14, 5, 0, -1); b(n['set_text'], 1)
    label('out')
    d(14, 1, 1, 0xA0); d(32, 12, 1, -8); o.w(0x7D8803A6)
    for r, at in ((31, -0x10), (30, -0x18), (29, -0x20), (28, -0x28)): d(58, r, 1, at)
    o.w(0x4E800020)


def gate(o, n):
    o.d(10, 0, 4, n['quiet_map']); o.bc(12, 2, 'quiet')                    # cmplwi r4,9300: the map the flag is in
    o.w(n['note_word']); o.b(n['note'] + 4)
    o.label('quiet'); o.d(14, 3, 0, 0); o.w(0x4E800020)                    # li r3,0; blr: as when there is nothing to note


def rows(sheet):
    n = numbers({r['id']: r['value'] for r in sheet['rows']})
    at = n['code_address']
    a, g = assemble(at, lambda o: display(o, n)), assemble(at + SIZE, lambda o: gate(o, n))
    if len(a) > SIZE or len(g) > NOTE:
        raise SystemExit('coin_box: the code (%d, %d bytes) is too long' % (len(a), len(g)))
    code = a.ljust(SIZE, b'\0') + g.ljust(NOTE, b'\0')
    jump = lambda here, to: '0x%08X' % (18 << 26 | (to - here) & 0x03FFFFFC)
    return [{'id': 'coin-box-code', 'type': 'bytes', 'address': '0x%08X' % at, 'value': code.hex().upper(), 'max_len': len(code), 'original': '00' * len(code),
             'purpose': "The casino's corner display: the player's coins, the roulette's last numbers and the player's bets, as the server says (0D04 with kind %d)" % n['kind']},
            {'id': 'coin-box-hook', 'type': 'be32', 'address': '0x%08X' % n['hook'], 'value': jump(n['hook'], at), 'max_len': 4, 'original': '%08x' % n['hook_word'],
             'purpose': "The answer to a script number (0D04) looks for the casino's display first"},
            {'id': 'casino-flag-notes', 'type': 'be32', 'address': '0x%08X' % n['note'], 'value': jump(n['note'], at + SIZE), 'max_len': 4, 'original': '%08x' % n['note_word'],
             'purpose': "The casino's map flags (its lights) are no longer noted for its scripts: the queue of 34 overflowed and the game stopped"}]
