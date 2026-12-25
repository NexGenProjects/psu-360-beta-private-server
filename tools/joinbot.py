"""Which address the server sends a player to (added 2026-12-25): the one their request named, as a friend behind the internet needs it, in both places:
the web service's server list and the login's "go to the game server" (0216). usage: python tools/joinbot.py <ignored> [host]; PSU_API_PORT, PSU_LOGIN_PORT"""
import json, os, socket, struct, sys
HOST = sys.argv[2] if len(sys.argv) > 2 else '127.0.0.1'
API, LOGIN = int(os.environ.get('PSU_API_PORT', 36000)), int(os.environ.get('PSU_LOGIN_PORT', 12020))


def exact(s, n):
    b = b''
    while len(b) < n:
        c = s.recv(n - len(b))
        if not c: raise SystemExit('the server hung up')
        b += c
    return b


def listed(named):
    with socket.create_connection((HOST, API), 5) as s:
        s.sendall(('GET /title/534507E9/servers HTTP/1.1\r\n%sConnection: close\r\n\r\n' % ('Host: %s\r\n' % named if named else '')).encode())
        b = b''
        while True:
            c = s.recv(4096)
            if not c: break
            b += c
    return json.loads(b.split(b'\r\n\r\n', 1)[1])[0]['address']


def message(s):
    h = exact(s, 8); return h + exact(s, struct.unpack('<I', h[:4])[0] - 8)


def sent_to():
    with socket.create_connection((HOST, LOGIN), 5) as s:
        s.settimeout(10); message(s)
        q = bytearray(100); struct.pack_into('<IBBBB', q, 0, 100, 2, 0x19, 2, 0); q[0x2C:0x3D] = b'Xfeedfacecafe0c01'; s.sendall(q); message(s)
        q = bytearray(44); struct.pack_into('<IBBBB', q, 0, 44, 2, 0x17, 2, 0); s.sendall(q)
        while True:
            p = message(s)
            if p[4:6] == b'\x02\x16': return '.'.join(map(str, p[0x2C:0x30])), struct.unpack_from('<H', p, 0x30)[0]


bad = 0
for named, want in ((None, HOST), ('203.0.113.7:%d' % API, '203.0.113.7'), ('198.51.100.20', '198.51.100.20'), ('some.name.example:%d' % API, HOST), ('0.0.0.0', HOST), ('1.2.3', HOST), ('%s:%d' % (HOST, API), HOST)):
    a, (b, port) = listed(named), sent_to()
    # after a request that names no usable address the login keeps the last one that did
    last = want if want != HOST or named and named.startswith(HOST) else globals().get('last', HOST)
    ok = a == want and b == last; bad += not ok
    print('%-24s server list: %-15s login sends to: %-15s port %d  %s' % (named, a, b, port, 'ok' if ok else 'WRONG, wanted %s and %s' % (want, last)))
print('join FAILED' if bad else 'join ok')
sys.exit(bool(bad))
