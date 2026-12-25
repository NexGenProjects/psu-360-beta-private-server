"""Builds the Jukebox's game patch from sheets/jukebox.json (its about says how the game does it). Used by gen.py and preflight.py; tested by
jukebox_patch_test.py. The 31-song limit went on 2026-12-24: the file table, the flags and the window's row handles are longer and elsewhere.

The title routine (called for each row and for the My Room row the list adds itself; r5 = the slot, r1 = 82371AE8's frame, the row being
filled at +0x60): the slot's entry in a table of u16 is either a line of MyRoomText group 26, asked of the game (823617E8), or where our title
is in the cave. Ours is widened to UTF-16 at +0xD0 (the frame is made 0x80 larger for it) and the row's +8 says 'keep your own copy'."""
import struct

SIZE = 0x1000                   # bytes free at code_address
TABLES = 0x80                   # the title table's place in the cave, behind the routine
FLAGS, HANDLES, OBJECT = 0x530, 0x5B0, 0x7C0        # the window's object: it ended at 0x530
FRAME, WIDE = 0x1B0, 0xD0       # 82371AE8's stack frame (it was 0x130) and the widened title in it: 0x80 bytes below the saved registers
MAX_TITLE = 40
TEXT = 0x823617E8               # MyRoomText: (room, group, line)
M = 0xFFFFFFFF


def d(op, rt, ra, imm): return op << 26 | rt << 21 | ra << 16 | imm & 0xFFFF
def b(at, to, link=0): return 18 << 26 | (to - at) & 0x03FFFFFC | link
def ha(a): return (a + 0x8000) >> 16 & 0xFFFF


def assemble(at0, lines):
    """lines: a word, a function of its address, a label ('name:') or (bo, bi, 'name') = a conditional branch there."""
    labels, at = {}, at0
    for x in lines:
        if isinstance(x, str): labels[x[:-1]] = at
        else: at += 4
    out, at = [], at0
    for x in lines:
        if isinstance(x, str): continue
        if isinstance(x, tuple): x = 16 << 26 | x[0] << 21 | x[1] << 16 | labels[x[2]] - at & 0xFFFC
        elif callable(x): x = x(at)
        out.append(x & M)
        at += 4
    return out


def build(sheet):
    """The cave (code, title table, file table, text) and the address of the file table."""
    at0, rows = int(sheet['code_address'], 16), sheet['rows']
    files_at = (at0 + TABLES + 2 * len(rows) + 3) & ~3
    text_at = files_at + 4 * (len(rows) + 1)            # one empty slot ends the list
    text, titles, files = bytearray(), [], []
    for r in rows:
        if r['name_at'] != 'none':
            files.append(int(r['name_at'], 16))
        else:
            files.append(text_at + len(text))
            text += r['file'].encode('ascii') + b'\0'
        if r['game_line'] != 'none':
            titles.append(r['game_line'])
        else:
            titles.append(text_at + len(text) - at0)    # never below 0x100: the tables come first
            text += r['title'].encode('ascii') + b'\0'
    t = at0 + TABLES
    code = assemble(at0, [
        d(14, 12, 0, 0),                                # li r12,0
        d(38, 12, 1, 0x68),                             # stb r12,0x68(r1)     the row shows the text where it is
        d(10, 0, 5, len(rows)),                         # cmplwi r5,rows
        (4, 0, 'game'),                                 # bge game             (never: the list stops before)
        d(15, 11, 0, ha(t)),
        d(14, 11, 11, t),                               # r11 = the title table
        0x54AC083C,                                     # slwi r12,r5,1
        0x7D8B622E,                                     # lhzx r12,r11,r12
        d(10, 0, 12, 0x100),                            # cmplwi r12,0x100
        (4, 0, 'ours'),                                 # bge ours
        0x7D856378,                                     # mr r5,r12            the line of the game's own title
        'game:',
        lambda a: b(a, TEXT),
        'ours:',
        d(15, 11, 0, ha(at0)),
        d(14, 11, 11, at0),
        0x7D8B6214,                                     # add r12,r11,r12
        d(14, 11, 0, 1),
        d(38, 11, 1, 0x68),                             # stb r11,0x68(r1)     the row keeps a copy of its own
        d(14, 3, 1, WIDE),                              # addi r3,r1,WIDE
        0x7C6A1B78,                                     # mr r10,r3
        'next:',
        d(34, 11, 12, 0),                               # lbz r11,0(r12)
        d(14, 12, 12, 1),
        d(44, 11, 10, 0),                               # sth r11,0(r10)
        d(14, 10, 10, 2),
        d(10, 0, 11, 0),                                # cmplwi r11,0
        (4, 2, 'next'),                                 # bne next
        0x4E800020])                                    # blr
    code = struct.pack('>%dI' % len(code), *code)
    if len(code) > TABLES:
        raise SystemExit('jukebox: the title routine is too long')
    cave = code.ljust(TABLES, b'\0') + struct.pack('>%dH' % len(titles), *titles)
    cave = cave.ljust(files_at - at0, b'\0') + struct.pack('>%dI' % (len(files) + 1), *files, 0) + bytes(text)
    return cave.ljust((len(cave) + 3) & ~3, b'\0'), files_at


def flags_code(sheet):
    """82371718 (window, flags): keeps the packet's flags, as many as it has (its length is 0x30 before them), and counts them. 28 words."""
    w = assemble(0x82371718, [
        d(32, 11, 4, -0x30),                            # lwz r11,-0x30(r4)    the packet's length
        d(14, 11, 11, -0x30),
        d(14, 10, 0, 0),                                # li r10,0             the slot
        d(14, 9, 0, 0),                                 # li r9,0              how many are set
        d(14, 8, 3, FLAGS),
        'next:',
        d(14, 7, 0, 0),
        0x7C0A5800,                                     # cmpw r10,r11
        (4, 0, 'keep'),                                 # bge keep             the packet ended: not shown
        0x7CE450AE,                                     # lbzx r7,r4,r10
        'keep:',
        0x7CE851AE,                                     # stbx r7,r8,r10
        d(10, 0, 7, 0),                                 # cmplwi r7,0
        (12, 2, 'none'),                                # beq none
        d(14, 9, 9, 1),
        'none:',
        d(14, 10, 10, 1),
        d(11, 0, 10, sheet['slots']),                   # cmpwi r10,slots
        (12, 0, 'next'),                                # blt next
        d(36, 9, 3, 0x52C),                             # stw r9,0x52C(r3)
        d(14, 3, 0, 1),
        0x4E800020])
    return struct.pack('>28I', *w + [0x60000000] * (28 - len(w)))


def rows(sheet):
    at0 = int(sheet['code_address'], 16)
    cave, files = build(sheet)
    n = len(sheet['rows'])
    out = [{'id': 'jukebox-cave', 'type': 'bytes', 'address': sheet['code_address'], 'value': cave.hex().upper(), 'max_len': len(cave), 'original': '00' * len(cave),
            'purpose': 'Jukebox (jukebox.json): the title routine, %d titles and music file names' % n},
           {'id': 'jukebox-flags', 'type': 'bytes', 'address': '0x82371718', 'value': flags_code(sheet).hex().upper(), 'max_len': 112,
            'original': '7D8802A69181FFF8FBC1FFE8FBE1FFF09421FF907C7F1B7838A000203BDF050C7FC3F378482C885539600000917F052C7D5E58AE280A0000'
                         '41820010815F052C394A0001915F052C396B00012F0B00204198FFE038600001382100708181FFF87D8803A6EBC1FFE8EBE1FFF04E800020',
            'purpose': 'Jukebox: the window keeps up to %d song flags, as many as the server sent' % sheet['slots']}]

    def word(i, at, old, new, why):
        out.append({'id': 'jukebox-' + i, 'type': 'be32', 'address': '0x%08X' % at, 'value': '0x%08X' % (new & M), 'max_len': 4, 'original': '%08x' % old, 'purpose': 'Jukebox: ' + why})
    word('title-call', 0x82371B7C, b(0x82371B7C, TEXT, 1), b(0x82371B7C, at0, 1), 'the list asks its titles through the routine above')
    word('title-call-last', 0x82371BE0, b(0x82371BE0, TEXT, 1), b(0x82371BE0, at0, 1), 'so does the My Room row it always adds')
    word('list-frame', 0x82371AF0, d(37, 1, 1, -0x130), d(37, 1, 1, -FRAME), 'room on the stack for a title')
    word('list-frame-end', 0x82371C54, d(14, 1, 1, 0x130), d(14, 1, 1, FRAME), 'room on the stack for a title')
    word('list-table-hi', 0x82371B3C, 0x3D608274, d(15, 11, 0, ha(files)), 'the list reads the longer file table')
    word('list-table-lo', 0x82371B44, 0x396BFEF8, d(14, 11, 11, files), 'the list reads the longer file table')
    word('list-handles', 0x82371B58, d(14, 28, 31, 0x480), d(14, 28, 31, HANDLES), "the rows' handles go behind the window's old end")
    word('list-handles-last', 0x82371C14, d(14, 10, 29, 0x120), d(14, 10, 29, HANDLES // 4), "the rows' handles go behind the window's old end")
    word('list-flags', 0x82371B60, d(14, 21, 31, 0x50C), d(14, 21, 31, FLAGS), "the flags go behind the window's old end")
    word('window-size', 0x82371A28, d(14, 3, 0, 0x530), d(14, 3, 0, OBJECT), 'the window has room for %d flags and handles' % sheet['slots'])
    word('window-handles', 0x823718EC, d(14, 11, 31, 0x480), d(14, 11, 31, HANDLES), 'the new handles start empty')
    word('window-handles-count', 0x823718F4, d(14, 10, 0, 0x20), d(14, 10, 0, sheet['slots'] + 1), 'the new handles start empty')
    word('play-limit', 0x82361B44, 0x2B03001F, 0x2B030000 | n, 'playing takes every slot of the table')
    word('play-table-hi', 0x82361B4C, 0x3D608274, d(15, 11, 0, ha(files)), 'playing reads the longer file table')
    word('play-table-lo', 0x82361B54, 0x396BFEF8, d(14, 11, 11, files), 'playing reads the longer file table')
    word('room-limit', 0x8236346C, 0x2F0B0020, 0x2F0B0000 | n, "a room's own song may be any slot of the table")
    if sheet['unlock_scrambled']:
        for i, (at, rt, off) in enumerate(((0x825E31EC, 10, -8), (0x825E31F4, 10, -4), (0x825E31FC, 11, 0))):
            word('unlock-%d' % i, at, d(40, rt, 11, off), d(14, rt, 0, int(sheet['scramble_key'][i], 16)), "the sound decoder knows the key of AOTI's scrambled music")
    return out


def shown(sheet, r):
    """Whether the list offers a row: a scrambled file only comes out as music with the key."""
    return r['shown'] and (sheet['unlock_scrambled'] or not r['scrambled'])
