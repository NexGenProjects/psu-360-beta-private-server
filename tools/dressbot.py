"""The dressing room, as the game uses it (added 2026-12-24): 0811 Kind 2 opens it, Put on / Take off are 1A01 events 6 / 7 with the bag item, 0812 leaves and the
server sends the character again. A CAST's parts (0A), a set of all three, taking it off, and an item of the wrong kind for the body; a human's clothes as before.
usage: python tools/dressbot.py <account json holding a character> [host]     (a test server with json storage: mongo_uri empty)"""
import os
_s = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'partybot.py'), encoding='utf-8').read()
exec(_s[:_s.index('\na, a_gid')])
bad = 0
ROOT = os.path.join(os.environ.get('MELTY_NET_DIR') or os.path.join(os.environ['LOCALAPPDATA'], 'PSUPrivateServer'), 'accounts')
SUITS = {r['code']: r for r in json.load(open(os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'sheets', 'clothes_suits.json'), encoding='utf-8'))['rows']}


def check(what, ok):
    global bad
    print('ok  ' if ok else 'BAD ', what)
    bad += not ok


def enter_as(xuid, block=None):
    """Logs in: with a block a new character, without one the saved character."""
    s = socket.create_connection((HOST, int(os.environ.get('PSU_LOGIN_PORT', 12020))), 5)
    recv_packet(s)
    q = packet(2, 0x19, 100)
    q[0x2C:0x2C + 17] = ('X' + xuid).encode()
    s.sendall(q)
    gid, key = struct.unpack('<II', recv_packet(s)[0x2C:0x34])
    s.close()
    g = socket.create_connection((HOST, int(os.environ.get('PSU_GAME_PORT', 12061))), 5)
    g.settimeout(5)
    recv_packet(g)
    q = packet(2, 0x0D, 60)
    q[0x2C:0x34] = struct.pack('<II', gid, key)
    g.sendall(q)
    recv_packet(g)
    if block:
        q = packet(0x0D, 2, 324)
        q[0x30:0x144] = block
        g.sendall(q)
    g.sendall(packet(2, 0x0B, 52))
    until(g, '0A0A')
    enter(g)
    return g


def come(number, race, sex, codes):
    """A character of this race and sex with these items in the bag: made, saved, given the items in the file, and logged in again."""
    b = bytearray(base64.b64decode(json.load(open(SRC, encoding='utf-8'))['Characters'][0]['Block']))
    b[:0x40] = ('DRESSER%d' % number).encode('utf-16-le').ljust(0x40, b'\0')
    b[0x40], b[0x41] = race, sex
    xuid = 'feedfacecafe60%02x' % number
    g = enter_as(xuid, bytes(b))
    path = os.path.join(ROOT, xuid + '.json')
    for _ in range(60):
        time.sleep(.25)
        if os.path.exists(path):
            break
    g.close()
    time.sleep(4)                   # saves are written every 3 seconds
    d = json.loads(open(path, encoding='utf-8-sig').read())
    like = d['Characters'][0]['Items'][0]
    for i, c in enumerate(codes):
        d['Characters'][0]['Items'].append(dict(like, Id=0x7000 + i, Code=int(c, 16), Count=1, Equipped=0, Type=9, Name=c))
    open(path, 'w', encoding='utf-8').write(json.dumps(d).replace('"/Date(', '"\\/Date(').replace(')/"', ')\\/"'))
    g = enter_as(xuid)
    q = packet(8, 0x11, 60)
    q[0x2C] = 2
    struct.pack_into('<I', q, 0x34, 0xFFFFFFFF)
    g.sendall(q)
    drain(g, 1)
    return g, path


def act(g, event, item):
    q = packet(0x1A, 1, 64)
    struct.pack_into('<IIII', q, 0x30, 0, event, 0, item)
    g.sendall(q)


def leave(g, path):
    """Back to the room: the block the game is sent, and the saved one."""
    g.sendall(packet(8, 0x12, 44))
    sent, end = None, time.time() + 2
    g.settimeout(2)
    try:
        while time.time() < end:
            p = recv_packet(g)
            for at in range(0x2C, min(len(p) - 0x114, 0x60), 4):
                if p[at:at + 14] == 'DRESSER'.encode('utf-16-le') and sent is None:
                    sent = p[at:at + 0x114]
    except socket.timeout:
        pass
    time.sleep(4)
    c = json.loads(open(path, encoding='utf-8-sig').read())['Characters'][0]
    return sent, base64.b64decode(c['Block']), {i['Id']: i['Equipped'] for i in c['Items']}


def pieces(block):
    return ['%07X' % v for v in struct.unpack_from('<3I', block, 0x48)]


def want(code, slot, sex):
    return '%07X' % (SUITS[code]['number'] << 8 | slot << 24 | (0x100000 if sex else 0))


torso, legs = (next(c for c in sorted(SUITS) if c.startswith(t) and SUITS[c]['sex'] == 1 and SUITS[c]['number'] == n) for t, n in (('0A01', 505), ('0A02', 507)))
whole = next(c for c in sorted(SUITS) if c.startswith('0A06') and SUITS[c]['sex'] == 1)
coat = next(c for c in sorted(SUITS) if c.startswith('0901') and SUITS[c]['sex'] == 1)

g, path = come(1, 2, 1, [torso, legs, whole, coat])
act(g, 6, 0x7000); act(g, 6, 0x7001); act(g, 6, 0x7003)
sent, saved, worn = leave(g, path)
check('a CAST puts on a torso and legs: %s' % pieces(saved), pieces(saved)[:2] == [want(torso, 0, 1), want(legs, 1, 1)])
check('and the game is sent them on the way out', sent is not None and pieces(sent) == pieces(saved))
check('both are worn, the human coat is not', (worn[0x7000], worn[0x7001], worn[0x7003]) == (1, 1, 0))
g.close()

g, path = come(2, 2, 1, [whole])
act(g, 6, 0x7000)
sent, saved, worn = leave(g, path)
check('a whole-body set: %s' % pieces(saved), pieces(saved) == [want(whole, i, 1) for i in range(3)] and worn[0x7000] == 1)
g.close()

g, path = come(3, 2, 1, [whole])
act(g, 6, 0x7000); act(g, 7, 0x7000)
sent, saved, worn = leave(g, path)
check('taken off again: the plain CAST body %s' % pieces(saved), pieces(saved) == ['011F400', '111F400', '211F400'] and worn[0x7000] == 0)
g.close()

man = next(c for c in sorted(SUITS) if c.startswith('0901') and SUITS[c]['sex'] == 0 and SUITS[c]['number'] == 5)
part = next(c for c in sorted(SUITS) if c.startswith('0A01') and SUITS[c]['sex'] == 0)
g, path = come(4, 0, 0, [man, part])
act(g, 6, 0x7000); act(g, 6, 0x7001)
sent, saved, worn = leave(g, path)
check('a human\'s top as before, a CAST part refused: %s' % pieces(saved), pieces(saved)[0] == want(man, 0, 0) and (worn[0x7000], worn[0x7001]) == (1, 0))
g.close()

g, path = come(5, 0, 0, [man])
act(g, 6, 0x7000); act(g, 7, 0x7000)
sent, saved, worn = leave(g, path)
check('a human\'s top off: number 0 as before: %s' % pieces(saved), pieces(saved)[0] == '0000000' and worn[0x7000] == 0)
g.close()
print('all good' if not bad else '%d BAD' % bad)
sys.exit(bool(bad))
