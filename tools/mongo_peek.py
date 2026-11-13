"""Print the documents of one MongoDB collection, with no driver installed (OP_MSG and a small BSON reader).
usage: python -I tools/mongo_peek.py <database> <collection> [host] [port]"""
import datetime, json, socket, struct, sys

DB, COLL = sys.argv[1], sys.argv[2]
HOST = sys.argv[3] if len(sys.argv) > 3 else '127.0.0.1'
PORT = int(sys.argv[4]) if len(sys.argv) > 4 else 27017


def cstr(s):
    return s.encode() + b'\0'


def enc(doc):
    out = b''
    for k, v in doc.items():
        if isinstance(v, bool):
            out += b'' + cstr(k) + bytes([v])
        elif isinstance(v, str):
            b = v.encode() + b'\0'
            out += b'\x02' + cstr(k) + struct.pack('<i', len(b)) + b
        elif isinstance(v, int):
            out += b'\x10' + cstr(k) + struct.pack('<i', v)
        elif isinstance(v, dict):
            out += b'\x03' + cstr(k) + enc(v)
    return struct.pack('<i', len(out) + 5) + out + b'\0'


def dec(b, at=0, array=False):
    size = struct.unpack_from('<i', b, at)[0]
    end, at, out = at + size - 1, at + 4, {}
    while at < end:
        t = b[at]
        z = b.index(b'\0', at + 1)
        name, at = b[at + 1:z].decode(), z + 1
        if t == 0x01: v = struct.unpack_from('<d', b, at)[0]; at += 8
        elif t == 0x02:
            n = struct.unpack_from('<i', b, at)[0]; v = b[at + 4:at + 3 + n].decode(); at += 4 + n
        elif t in (0x03, 0x04):
            v = dec(b, at, t == 0x04); at += struct.unpack_from('<i', b, at)[0]
        elif t == 0x07: v = b[at:at + 12].hex(); at += 12
        elif t == 0x08: v = b[at] == 1; at += 1
        elif t == 0x09: v = datetime.datetime.utcfromtimestamp(struct.unpack_from('<q', b, at)[0] / 1000).isoformat(); at += 8
        elif t == 0x0A: v = None
        elif t == 0x10: v = struct.unpack_from('<i', b, at)[0]; at += 4
        elif t == 0x12: v = struct.unpack_from('<q', b, at)[0]; at += 8
        else: raise ValueError('BSON type %d' % t)
        out[name] = v
    return list(out.values()) if array else out


body = enc({'find': COLL, 'filter': {}, 'batchSize': 1000, 'singleBatch': True, '$db': DB})
msg = struct.pack('<I', 0) + b'\0' + body
s = socket.create_connection((HOST, PORT), 3)
s.sendall(struct.pack('<iiii', 16 + len(msg), 1, 0, 2013) + msg)
def recv(n):
    b = b''
    while len(b) < n:
        b += s.recv(n - len(b))
    return b


head = recv(16)
data = recv(struct.unpack('<i', head[:4])[0] - 16)
reply = dec(data, 5)
print(json.dumps(reply.get('cursor', reply).get('firstBatch', reply), indent=1))
