"""Seats, as the game uses them (added 2026-12-24): the game reports 0F0A type 56 with 25 (sit) or 26 (stand) and its player can't move until the server answers 1211 {seat, player, 8, result}:
0 sits down, 1 the seat is taken, 2 stands up. Players on one seat: sit, stand, a taken seat, a seat left by going elsewhere or by a lost connection, and someone who comes in later.
usage: python tools/sitbot.py <account json holding a character> [host]"""
import os
_s = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'partybot.py'), encoding='utf-8').read()
exec(_s[:_s.index('\na, a_gid')])
_recv, heard, bad, gids = recv_packet, [], 0, {}
ON_CHAIR = 0x15       # the state the game's 0107 really names (server logs of 2026-12-24)


def recv_packet(s):
    p = _recv(s)
    heard.append((s, bytes(p)))
    return p


def check(what, ok):
    global bad
    print('ok  ' if ok else 'BAD ', what)
    bad += not ok


def got(s, command):
    return [p for t, p in heard if t is s and cmd(p) == command]


def come(number, wait=.5):
    """A player in the Colony, and their number there."""
    del heard[:]
    g, gid = login('feedfacecafe5e%02x' % number, 'SITTER%d' % number)
    gids[g] = gid
    drain(g, wait)
    return g, struct.unpack_from('<H', got(g, '0236')[-1], 8)[0]


def seat(s, lid, action, handle=0x41A, word=0x19, value=0):
    """The player's game asks; the answers it gets, as (seat, player, code, result)."""
    q = packet(0x0F, 0x0A, 112)
    q[0x2C:0x44] = struct.pack('<4H4I', 0, 0, word + 6, 0x2454, word, handle, 56, 0xAC180000 | word + 1)       # the bench of the frozen game
    q[0x44:0x5C] = struct.pack('<I', lid) + b'\xff' * 20
    struct.pack_into('<HBBI', q, 0x68, 56, action, 1, value)
    del heard[:]
    s.sendall(q)
    drain(s, .5)
    return [struct.unpack_from('<4I', p, 0x2C) for p in got(s, '1211')]


def pose(s, lid, handle=0x41A):
    """What the player's game sends once it is told 0: its figure goes on the seat (82246C78)."""
    q = packet(1, 7, 92, 1)
    q[0x2C:0x3C] = struct.pack('<IIBBHI', gids[s], lid, ON_CHAIR, 0, 1, handle)
    s.sendall(q)


def seated(s):
    """Who this player's game is shown sitting: {number: seat}."""
    return {struct.unpack_from('<I', p, 0x30)[0]: struct.unpack_from('<I', p, 0x38)[0] for p in got(s, '0107') if p[0x34] == ON_CHAIR}


def say(s, text):
    q = packet(3, 4, 0x60)
    q[0x3F] = len(text)
    q[0x44:0x44 + 2 * len(text)] = text.encode('utf-16-le')
    s.sendall(q)


SIT, STAND, S = 25, 26, 0x41A
a, al = come(1)
b, bl = come(2)
check('two players, numbers %d and %d' % (al, bl), al != bl)
r = seat(a, al, SIT); check('A sits down: %s' % r, r == [(S, al, 8, 0)])
pose(a, al); drain(b, .5); check('B gets no answer meant for A, and sees A sit: %s' % seated(b), not got(b, '1211') and seated(b) == {al: S})
r = seat(b, bl, SIT); check('B is told the seat is taken: %s' % r, r == [(S, bl, 8, 1)])
r = seat(b, bl, SIT, 0x41B, 0x1A); check('B sits on the next one: %s' % r, r == [(0x41B, bl, 8, 0)])
pose(b, bl, 0x41B)
r = seat(b, bl, STAND, 0x41B, 0x1A); check('B stands up: %s' % r, r == [(0x41B, bl, 8, 2)])
c, cl = come(3, 4)
check('C comes in later and sees A sitting, not B, who stood up: %s' % seated(c), seated(c) == {al: S})
r = seat(c, cl, SIT); check('C is told it is taken: %s' % r, r == [(S, cl, 8, 1)])
r = seat(a, al, STAND); check('A stands up: %s' % r, r == [(S, al, 8, 2)])
r = seat(a, al, STAND); check('standing up without a seat is never refused (the game would hang): %s' % r, r == [(S, al, 8, 2)])
r = seat(c, cl, SIT); check('C sits on the free seat: %s' % r, r == [(S, cl, 8, 0)])
say(c, '/room'); until(c, '021B')
r = seat(b, bl, SIT); check('C goes to their room and the seat is free: %s' % r, r == [(S, bl, 8, 0)])
import json as _json
BED = [r for r in _json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'sheets', 'lobby_objects.json'), encoding='utf-8'))['rows'] if r['id'].startswith('my-room-bed-')]
del heard[:]; enter(c); drain(c, .5)      # Your Room's bed (added 2026-12-24): Sega's two seats on its edge
check("C's room has the bed's two seats", len(BED) == 2 and all(any(bytes.fromhex(x['params']) in p for p in got(c, '020F')) for x in BED))
rl = struct.unpack_from('<H', got(c, '0236')[-1], 8)[0]
for number, mark in ((0x40A, 0x0C), (0x40B, 0x0D)):
    r = seat(c, rl, SIT, number, mark); check('C sits on its edge: %s' % r, r == [(number, rl, 8, 0)])
    r = seat(c, rl, STAND, number, mark); check('and gets up: %s' % r, r == [(number, rl, 8, 2)])
b.close(); time.sleep(1)
d, dl = come(4, 4)
check("B's connection is lost; D comes in and sees nobody sitting: %s" % seated(d), seated(d) == {})
r = seat(a, al, SIT); check('A sits there: %s' % r, r == [(S, al, 8, 0)])
r = seat(a, al, SIT, 0x41B, 0x1A); check('A sits elsewhere without standing up first: %s' % r, r == [(0x41B, al, 8, 0)])
r = seat(d, dl, SIT); check('and the first seat is free: %s' % r, r == [(S, dl, 8, 0)])
r = seat(a, al, SIT, 0x600, 0x1FF); check('a seat past the table of marks answers too: %s' % r, r == [(0x600, al, 8, 0)])
r = seat(a, al, STAND, 0x600, 0x1FF, 1); check('a report that asks for no answer gets none: %s' % r, r == [])
r = seat(d, dl, SIT, 0x600, 0x1FF); check('but it is done: %s' % r, r == [(0x600, dl, 8, 0)])
print('PASS' if not bad else 'FAIL', 'seats')
sys.exit(bad > 0)
