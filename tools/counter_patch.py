"""Builds the mission counter's menu levels into the game patch from sheets/counter_menu.json (added 2026-12-25). Used by gen.py and preflight.py.

The counter's list of the game (TMissionCounter, 8238E400) has two levels: the pack's groups by name, then a group's missions; B goes one back. It counts and
fetches its groups through two functions only, so a third thing in a group's row is enough to give it any number of levels, in the game's own windows:
  a group's row (table.rel, 0x20 bytes; the game reads +0 first, +2 how many, +4 name, +6 text)     our own words, zero in every other counter's list
    +0x1A u16 the planet picture it brings, 1 more than its number (counters.json background 0-3); 0 = none, the one before stays
    +0x1C u16 the menu it stands in (0 = the first one)
    +0x1E u16 its own number when it is a menu itself, 0 for a mission
    +0x18 u16 how many missions it has that this list doesn't bring: picking it asks the server for the list again, with its missions (added 2026-12-25)
  count, row   (82309EF8, 8230A1E8 whole) see only the groups of the menu that is open
  open         (8238EB68) a list opens at the first menu, over the counter's own picture
  choose       (8238E694) a menu picked: its groups instead, over its picture; one with nothing in it says so as the counter does (window text 0B:37)
  number       (8230A54C) the request for the list (0C05) names the menu picked in the upper half of the counter's number, 0 for the list a counter opens with
  back         (8238EA04) B in a menu: the one it stands in; in the first one the list closes as ever
  frame        (8238A1E4, once a frame) brings the picture: the archive is loaded beside the shown one as 82389C20 loads the first, then the map's texture list
               (TDungeonCounterMap +0x24) is exchanged; the old one goes a little later
  close        (82389F38) the counter's end: whatever is still loading or waiting goes too"""
import struct
import coin_patch
from slot_patch import Asm, EQ, NE, LT, GE, GT, LE

MENU, WANT, OWN, PEND, PENDART, OLDTEX, OLDARC, COUNT, TMP = range(0, 36, 4)      # the state, 0 in all of it while no counter is open
TOLD, ASK, STATE_SIZE = 40, 48, 52                                                        # the last message's window
HERE_AT, IN_AT, ART_AT, MORE_AT = 0x1E, 0x1C, 0x1A, 0x18
WAIT = 30                                                                        # frames an exchanged picture is kept, so that nothing still draws with it


def groups(a, n, S):
    def walk(name, hit):
        # r11 the table, r9 groups left, r8 their options, r7 their rows, r6 the open menu; r5 stays as it was: 8230A260 and 8230A960 go on with it
        a.lwz(11, 11, 0x38); a.cmplwi(11, 0); a.bc(*EQ, name + '-out')
        a.lhz(9, 11, 0x10); a.cmpwi(9, 0); a.bc(*EQ, name + '-out')
        a.lwz(7, 11, 8); a.lis(6, (S + 0x8000) >> 16); a.lwz(6, 6, S + MENU)
        a.label(name + '-next')
        a.lbz(10, 8, 0); a.rlwinm(10, 10, 0, 30, 30); a.cmpwi(10, 0); a.bc(*EQ, name + '-skip')
        a.lhz(10, 7, IN_AT); a.cmplw(10, 6); a.bc(*NE, name + '-skip')
        hit()
        a.label(name + '-skip'); a.addi(8, 8, 1); a.addi(7, 7, 0x20); a.addi(9, 9, -1); a.cmpwi(9, 0); a.bc(*NE, name + '-next')
        a.label(name + '-out'); a.w(0x4E800020)
    a.label('count'); a.mr(11, 3); a.lwz(8, 3, 0x4C); a.li(3, 0); walk('count', lambda: a.addi(3, 3, 1))
    def row_hit(): a.cmpwi(4, 0); a.bc(*NE, 'row-not'); a.mr(3, 7); a.w(0x4E800020); a.label('row-not'); a.addi(4, 4, -1)
    a.label('row'); a.mr(11, 3); a.lwz(8, 3, 0x4C); a.li(3, 0); walk('row', row_hit)
    # find: r3 the broker, r4 a menu's number -> r3 its row or 0
    a.label('find'); a.lwz(11, 3, 0x38); a.li(3, 0); a.cmplwi(11, 0); a.bc(*EQ, 'find-out'); a.lhz(9, 11, 0x10); a.lwz(7, 11, 8)
    a.label('find-next'); a.cmpwi(9, 0); a.bc(*EQ, 'find-out'); a.lhz(10, 7, HERE_AT); a.cmplw(10, 4); a.bc(*NE, 'find-not'); a.mr(3, 7); a.w(0x4E800020)
    a.label('find-not'); a.addi(7, 7, 0x20); a.addi(9, 9, -1); a.b('find-next')
    a.label('find-out'); a.w(0x4E800020)
    # open: a list begins
    a.label('open'); a.la(11, S); a.li(10, 0); a.stw(10, 11, MENU); a.lwz(10, 11, OWN); a.stw(10, 11, WANT)
    a.label('reopen'); a.w(0x7D8802A6); a.b(n['open'] + 4)
    # again: r3 the list; its names window closed and made anew
    a.label('again'); a.enter(1); a.mr(31, 3); a.addi(3, 31, 0x50); a.b(n['close_window'], 1); a.li(11, -1); a.std(11, 31, 0x50); a.mr(3, 31); a.b(n['build_list'], 1); a.leave(1)


def steps(a, n, S):
    # choose: r31 the list, r29 which line; r27, r28, r30 are the function's own and free here
    a.label('choose'); a.lwz(3, 31, 0x34); a.cmplwi(3, 0); a.bc(*EQ, 'choose-mission'); a.mr(4, 29); a.b(n['row'], 1)
    a.cmplwi(3, 0); a.bc(*EQ, 'choose-mission'); a.lhz(11, 3, HERE_AT); a.cmplwi(11, 0); a.bc(*EQ, 'choose-mission')
    a.mr(30, 3); a.la(28, S); a.lwz(27, 28, MENU); a.stw(11, 28, MENU); a.lwz(3, 31, 0x34); a.b(n['count'], 1); a.cmpwi(3, 0); a.bc(*NE, 'choose-in')
    # its missions are not in this list: the game's own request (8230A4D0, which lets the old list go) and its own waiting (8238EB68: the message, then the window anew)
    a.lhz(11, 30, MORE_AT); a.cmplwi(11, 0); a.bc(*EQ, 'choose-none')
    a.lis(11, (n['pending'] + 0x8000) >> 16); a.lwz(11, 11, n['pending']); a.cmpwi(11, 0); a.bc(*NE, 'choose-busy')
    a.lwz(3, 31, 0x34); a.lwz(11, 3, 0x20); a.cmpwi(11, 0); a.bc(*NE, 'choose-busy')
    a.lhz(11, 30, ART_AT); a.cmplwi(11, 0); a.bc(*EQ, 'choose-ask'); a.stw(11, 28, WANT); a.label('choose-ask')
    a.lwz(11, 28, MENU); a.stw(11, 28, ASK); a.lwz(27, 3, 0x2C); a.mr(4, 27); a.b(n['ask'], 1)
    a.li(11, 0); a.stw(11, 28, ASK); a.lwz(3, 31, 0x34); a.stw(27, 3, 0x2C)
    for f in (0x34, 0x38, 0x3C): a.stw(11, 3, f)                          # 82309B70 frees them and leaves the pointers
    a.addi(3, 31, 0x50); a.b(n['close_window'], 1); a.li(11, -1); a.std(11, 31, 0x50); a.mr(3, 31); a.b(n['reopen'], 1); a.b('choose-out')
    a.label('choose-busy'); a.stw(27, 28, MENU); a.b('choose-out')
    a.label('choose-none')
    a.stw(27, 28, MENU); a.li(3, 0xD); a.li(4, 0xB); a.li(5, 0x37); a.b(n['text'], 1); a.mr(4, 3)                        # nothing in it: the game's own words for that,
    a.lis(3, (n['windows'] + 0x8000) >> 16); a.lwz(3, 3, n['windows']); a.li(5, 0); a.li(6, 0x38); a.b(n['say'], 1)          # shown as 8238E400 shows them for a list with nothing
    a.std(3, 28, TOLD); a.addi(3, 28, TOLD); a.b(n['window'], 1); a.cmplwi(3, 0); a.bc(*EQ, 'choose-out'); a.lwz(11, 3, 0); a.lwz(11, 11, 0x88); a.bctrl(11); a.b('choose-out')
    a.label('choose-in'); a.lhz(11, 30, ART_AT); a.cmplwi(11, 0); a.bc(*EQ, 'choose-same'); a.stw(11, 28, WANT); a.label('choose-same')
    a.mr(3, 31); a.b(n['again'], 1); a.label('choose-out'); a.b(n['choose_end'])
    a.label('choose-mission'); a.mr(3, 31); a.b(n['choose'] + 4)
    # back: r31 the list; the window of names was left
    a.label('back'); a.la(28, S); a.lwz(4, 28, MENU); a.cmpwi(4, 0); a.bc(*EQ, 'back-close')
    a.lwz(3, 31, 0x34); a.b(n['find'], 1); a.li(27, 0); a.cmplwi(3, 0); a.bc(*EQ, 'back-to'); a.lhz(27, 3, IN_AT)
    a.label('back-to'); a.stw(27, 28, MENU); a.lwz(11, 28, OWN); a.cmpwi(27, 0); a.bc(*EQ, 'back-art')
    a.lwz(3, 31, 0x34); a.mr(4, 27); a.b(n['find'], 1); a.li(11, 0); a.cmplwi(3, 0); a.bc(*EQ, 'back-art'); a.lhz(11, 3, ART_AT)
    a.label('back-art'); a.cmpwi(11, 0); a.bc(*EQ, 'back-same'); a.stw(11, 28, WANT); a.label('back-same')
    a.mr(3, 31); a.b(n['again'], 1); a.b(n['back_end'])
    a.label('back-close'); a.li(27, 0); a.b(n['back'] + 4)
    # number: 8230A54C, r29 the counter's number, r3 the packet
    a.label('number'); a.lis(11, (S + 0x8000) >> 16); a.lwz(11, 11, S + ASK); a.rlwinm(11, 11, 16, 0, 15); a.or_(11, 11, 29); a.stw(11, 1, 0x9C); a.b(n['number'] + 4)


def picture(a, n, S):
    # frame: r3 the counter; called in place of its own step, which comes last
    a.label('frame'); a.enter(6); a.mr(31, 3); a.la(30, S)
    a.lwz(11, 31, 0x20); a.cmpwi(11, 6); a.bc(*NE, 'frame-out')
    a.lwz(28, 31, 0x40); a.lwz(11, 30, OWN); a.cmpwi(11, 0); a.bc(*NE, 'frame-known'); a.addi(11, 28, 1); a.stw(11, 30, OWN); a.label('frame-known')
    a.lwz(11, 30, COUNT); a.cmpwi(11, 0); a.bc(*EQ, 'frame-load'); a.addi(11, 11, -1); a.stw(11, 30, COUNT); a.cmpwi(11, 0); a.bc(*NE, 'frame-out'); a.b(n['drop'], 1); a.b('frame-out')
    a.label('frame-load'); a.lwz(29, 30, PEND); a.cmplwi(29, 0); a.bc(*NE, 'frame-loading')
    a.lwz(11, 30, WANT); a.cmpwi(11, 0); a.bc(*EQ, 'frame-out'); a.addi(11, 11, -1); a.cmplw(11, 28); a.bc(*EQ, 'frame-out')
    a.cmplwi(28, 4); a.bc(*GE, 'frame-out'); a.cmplwi(11, 4); a.bc(*GE, 'frame-out')                                    # a logo instead of a map: left as it is
    a.stw(11, 30, PENDART); a.li(3, 0xC4); a.b(n['alloc_archive'], 1); a.cmplwi(3, 0); a.bc(*EQ, 'frame-out')
    a.lwz(11, 30, PENDART); a.rlwinm(11, 11, 3, 0, 28); a.la(10, n['pictures']); a.add(10, 10, 11); a.lwz(4, 10, 0); a.b(n['archive'], 1); a.stw(3, 30, PEND); a.li(4, 0); a.b(n['archive_load'], 1); a.b('frame-out')
    a.label('frame-loading'); a.mr(3, 29); a.b(n['archive_state'], 1); a.cmpwi(3, 1); a.bc(*NE, 'frame-out')
    a.lwz(11, 30, PENDART); a.rlwinm(11, 11, 3, 0, 28); a.la(10, n['pictures']); a.add(10, 10, 11); a.lwz(4, 10, 4); a.mr(3, 29); a.li(5, 0); a.li(6, 0); a.b(n['archive_file'], 1)
    a.mr(27, 3); a.cmplwi(3, 0); a.bc(*EQ, 'frame-no'); a.lwz(3, 27, 0); a.b(n['textures_size'], 1); a.li(4, 0x20); a.b(n['alloc'], 1); a.cmplwi(3, 0); a.bc(*EQ, 'frame-no')
    a.mr(5, 3); a.lwz(4, 27, 0); a.addi(3, 30, TMP); a.b(n['textures_list'], 1); a.lwz(26, 30, TMP); a.mr(3, 26); a.mr(4, 27); a.li(5, 0); a.li(6, 0); a.b(n['textures_in'], 1)
    a.lwz(11, 31, 0x24); a.cmplwi(11, 0); a.bc(*EQ, 'frame-swap'); a.stw(26, 11, 0x24); a.label('frame-swap')
    a.lwz(11, 31, 0x34); a.stw(11, 30, OLDTEX); a.lwz(11, 31, 0x30); a.stw(11, 30, OLDARC); a.li(11, WAIT); a.stw(11, 30, COUNT)
    a.stw(26, 31, 0x34); a.stw(27, 31, 0x38); a.stw(29, 31, 0x30); a.lwz(11, 30, PENDART); a.stw(11, 31, 0x40); a.b('frame-done')
    a.label('frame-no'); a.mr(3, 29); a.li(4, 1); a.b(n['archive_out'], 1); a.li(11, 0); a.stw(11, 30, WANT)
    a.label('frame-done'); a.li(11, 0); a.stw(11, 30, PEND)
    a.label('frame-out'); a.mr(3, 31); a.b(n['step'], 1); a.leave(6)


def ending(a, n, S):
    # drop: the exchanged picture goes (r30 the state)
    a.label('drop'); a.enter(1); a.lwz(31, 30, OLDTEX); a.cmplwi(31, 0); a.bc(*EQ, 'drop-arc'); a.mr(3, 31); a.b(n['textures_out'], 1); a.mr(3, 31); a.b(n['free'], 1)
    a.label('drop-arc'); a.lwz(3, 30, OLDARC); a.li(4, 1); a.b(n['archive_out'], 1); a.li(11, 0); a.stw(11, 30, OLDTEX); a.stw(11, 30, OLDARC); a.stw(11, 30, COUNT); a.leave(1)
    # close: r3 the counter that ends
    a.label('close'); a.enter(2); a.mr(31, 3); a.la(30, S); a.b('drop', 1); a.lwz(3, 30, PEND); a.li(4, 1); a.b(n['archive_out'], 1)
    a.li(11, 0)
    for f in (MENU, WANT, OWN, PEND, ASK): a.stw(11, 30, f)
    a.mr(3, 31); a.leave(2); a.o.words.pop(); a.w(0x7D8802A6); a.b(n['close'] + 4)


PARTS = (('groups', groups), ('steps', steps), ('picture', picture), ('end', ending))
HOOKS = (('count', 'count', 0, 'How many names the counter\'s list has: only those of the open menu'), ('row', 'row', 0, 'A name of the counter\'s list: only those of the open menu'),
         ('open', 'open', 0, 'The counter\'s list opens at its first menu'), ('choose', 'choose', 0, 'Picking a menu in the counter\'s list opens it'),
         ('back', 'back', 0, 'B in a menu of the counter\'s list goes one back'), ('step_call', 'frame', 1, 'The counter brings the open menu\'s planet picture'),
         ('number', 'number', 0, 'The counter asks for the missions of the menu that was picked'), ('close', 'close', 0, 'The counter\'s end puts the menus\' pictures away'))


def numbers(sheet): return coin_patch.numbers(sheet['code'])


def build(sheet):
    n = numbers(sheet); S = n['state_address']
    at = {}; code = {}
    for _ in range(3):                                  # the parts name each other's places
        for p, f in PARTS:
            def body(o, f=f):
                m = dict(n); m.update({k: at.get(k, n['groups_address']) for k in ('count', 'row', 'find', 'again', 'drop', 'reopen')})
                f(Asm(o), m, S); at.update({k: v for k, v in o.labels.items() if '-' not in k})
            code[p] = coin_patch.assemble(n[p + '_address'], body)
    for p, _ in PARTS:
        if len(code[p]) > n[p + '_size']: raise SystemExit('counter_menu: %s is %d of %d bytes' % (p, len(code[p]), n[p + '_size']))
    return code, at, n


def rows(sheet):
    if not sheet['on']: return []
    code, at, n = build(sheet); out = []
    for p, _ in PARTS:
        out.append({'id': 'counter-menu-' + p, 'type': 'bytes', 'address': '0x%08X' % n[p + '_address'], 'value': code[p].hex().upper(), 'max_len': len(code[p]), 'original': '00' * len(code[p]),
                    'purpose': "The mission counter's menu levels: %s (tools/counter_patch.py)" % p})
    for hook, label, link, why in HOOKS:
        a = n[hook]; v = 18 << 26 | (at[label] - a) & 0x03FFFFFC | link
        out.append({'id': 'counter-menu-hook-' + hook.replace('_', '-'), 'type': 'be32', 'address': '0x%08X' % a, 'value': '0x%08X' % v, 'max_len': 4, 'original': '%08x' % n[hook + '_was'], 'purpose': why})
    return out
