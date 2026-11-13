"""Fake client: walks the login -> character list -> create -> list path against a running --server.
usage: python -I tools/selftest.py [xuid-hex]"""
import socket, struct, sys

XUID = sys.argv[1] if len(sys.argv) > 1 else 'feedfacecafe0001'


def recv_exact(s, n):
    b = b''
    while len(b) < n:
        c = s.recv(n - len(b))
        if not c:
            raise SystemExit('connection closed')
        b += c
    return b


def recv_packet(s):
    head = recv_exact(s, 8)
    size = struct.unpack('<I', head[:4])[0]
    return head + recv_exact(s, size - 8)


def cmd(p):
    return '%02X%02X' % (p[4], p[5])


def packet(cat, sub, size, chan=2):
    p = bytearray(size)
    p[0:4] = struct.pack('<I', size)
    p[4], p[5], p[6] = cat, sub, chan
    return p


s = socket.create_connection(('127.0.0.1', 12020), 5)
p = recv_packet(s)
assert cmd(p) == '0202', cmd(p)
print('login hello, session', hex(struct.unpack('<I', p[0x2C:0x30])[0]))
q = packet(2, 0x19, 100)
q[0x2C:0x2C + 17] = ('X' + XUID).encode()
s.sendall(q)
p = recv_packet(s)
assert cmd(p) == '0223', cmd(p)
gid, key, status = struct.unpack('<III', p[0x2C:0x38])
print('auth', hex(gid), hex(key), 'status', status)
s.sendall(packet(2, 0x26, 48))
p = recv_packet(s)
assert cmd(p) == '0225', cmd(p)
n = struct.unpack('<H', p[0x2E:0x30])[0]
print('motd:', repr(bytes(p[0x30:0x30 + (n - 1) * 2]).decode('utf-16-le')))
s.sendall(packet(2, 0x17, 44))
p = recv_packet(s)
assert cmd(p) == '0216', cmd(p)
port = struct.unpack('<H', p[0x30:0x32])[0]
print('forward to', list(p[0x2C:0x30]), port)
assert port == 12061
s.close()

g = socket.create_connection(('127.0.0.1', port), 5)
p = recv_packet(g)
assert cmd(p) == '0202', cmd(p)
q = packet(2, 0x0D, 60)
q[0x2C:0x34] = struct.pack('<II', gid, key)
g.sendall(q)
p = recv_packet(g)
assert cmd(p) == '0D05' and len(p) == 0x4E88, (cmd(p), len(p))
print('flags ok')
g.sendall(packet(0x0D, 6, 44))
p = recv_packet(g)
assert cmd(p) == '0D03' and len(p) == 0x5A0, (cmd(p), len(p))
exists = [p[0x30 + i * 0x15C + 1] for i in range(4)]
print('slots', exists)
q = packet(0x0D, 2, 324)
q[0x2C:0x30] = struct.pack('<I', 1)
q[0x30:0x30 + 10] = 'Mams'.encode('utf-16-le') + b'\0\0'
g.sendall(q)
g.sendall(packet(0x0D, 6, 44))
p = recv_packet(g)
assert cmd(p) == '0D03', cmd(p)
exists = [p[0x30 + i * 0x15C + 1] for i in range(4)]
name = bytes(p[0x30 + 0x15C + 8:0x30 + 0x15C + 8 + 8]).decode('utf-16-le')
print('slots after create', exists, repr(name))
assert exists[1] == 1 and name == 'Mams'
q = packet(2, 0x0B, 52)
q[0x2C:0x30] = struct.pack('<I', 1)
g.sendall(q)
p = recv_packet(g)
assert cmd(p) == '0D01' and len(p) == 0x550, (cmd(p), len(p))
p = recv_packet(g)
assert cmd(p) == '021B', cmd(p)
print('selected, 0D01 + 021B ok')
g.close()
print('SELFTEST OK')
