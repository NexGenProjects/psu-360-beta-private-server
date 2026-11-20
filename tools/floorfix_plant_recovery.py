"""Put Plant Recovery's saved spots that stand on the cave's roof onto the floor below (what the Mission Importer's 'Put them on the floor' does:
the up-facing floor nearest the saved height, only when it is more than 30 away). usage: python -I floorfix.py <DATA/Scene folder> [--write]"""
import sys, struct, json, socket
sys.path.insert(0, 'C:/Users/12175/psu-work/scratch_tex')
from tm import part

def U(b, o): return struct.unpack('>I', b[o:o+4])[0]
def H(b, o): return struct.unpack('>H', b[o:o+2])[0]

def tris(path):
    d = open(path, 'rb').read(); m = part(d, 0); body = m['body']
    f = next(x for x in m['files'] if x[0] == 'collision.ynr'); pos = f[1]
    root = U(body, pos+8) + pos; nv, pv, nt, pt = U(body, root), U(body, root+4), U(body, root+8), U(body, root+12)
    V = [struct.unpack('>fff', body[pv+12*i:pv+12*i+12]) for i in range(nv)]; out = []
    for i in range(nt):
        o = pt + 16*i; A, B, C = V[H(body, o)], V[H(body, o+2)], V[H(body, o+4)]
        u = [B[k]-A[k] for k in range(3)]; w = [C[k]-A[k] for k in range(3)]
        nx, ny, nz = u[1]*w[2]-u[2]*w[1], u[2]*w[0]-u[0]*w[2], u[0]*w[1]-u[1]*w[0]; L = (nx*nx+ny*ny+nz*nz)**.5 or 1
        if ny / L > 0.5: out.append((A, B, C))
    return out

def floor(T, x, z, near):
    ys = []
    for A, B, C in T:
        d0 = (B[2]-C[2])*(A[0]-C[0])+(C[0]-B[0])*(A[2]-C[2])
        if abs(d0) < 1e-6: continue
        l1 = ((B[2]-C[2])*(x-C[0])+(C[0]-B[0])*(z-C[2]))/d0; l2 = ((C[2]-A[2])*(x-C[0])+(A[0]-C[0])*(z-C[2]))/d0; l3 = 1-l1-l2
        if min(l1, l2, l3) >= -1e-4: ys.append(l1*A[1]+l2*B[1]+l3*C[1])
    return min(ys, key=lambda y: abs(y-near)) if ys else None

# ---- MongoDB (OP_MSG), with doubles and arrays
def cstr(s): return s.encode() + b'\0'
def enc(doc):
    out = b''
    for k, v in (doc.items() if isinstance(doc, dict) else enumerate(doc)):
        k = str(k)
        if isinstance(v, bool): out += b'\x08' + cstr(k) + bytes([v])
        elif isinstance(v, str): b = v.encode() + b'\0'; out += b'\x02' + cstr(k) + struct.pack('<i', len(b)) + b
        elif isinstance(v, int): out += b'\x10' + cstr(k) + struct.pack('<i', v)
        elif isinstance(v, float): out += b'\x01' + cstr(k) + struct.pack('<d', v)
        elif isinstance(v, dict): out += b'\x03' + cstr(k) + enc(v)
        elif isinstance(v, list): out += b'\x04' + cstr(k) + enc(v)
    return struct.pack('<i', len(out) + 5) + out + b'\0'

import importlib.util
spec = importlib.util.spec_from_file_location('mp', 'C:/Users/12175/Melty/xenia-psu-private-emu/tools/mongo_peek.py')
src = open('C:/Users/12175/Melty/xenia-psu-private-emu/tools/mongo_peek.py', encoding='utf-8').read()
dec_src = src[src.index('def dec('):src.index('def recv(') if 'def recv(' in src[:src.index('body = enc(')] else src.index('body = enc(')]
ns = {'struct': struct, 'datetime': __import__('datetime')}; exec(dec_src, ns); dec = ns['dec']

def cmd(doc):
    msg = struct.pack('<I', 0) + b'\0' + enc(doc)
    s = socket.create_connection(('127.0.0.1', 27017), 3)
    s.sendall(struct.pack('<iiii', 16 + len(msg), 1, 0, 2013) + msg)
    def rv(n):
        b = b''
        while len(b) < n: b += s.recv(n - len(b))
        return b
    head = rv(16); data = rv(struct.unpack('<i', head[:4])[0] - 16); s.close()
    return dec(data, 5)

def find(db, coll): return cmd({'find': coll, 'filter': {}, 'batchSize': 1000, 'singleBatch': True, '$db': db})['cursor']['firstBatch']
def setf(db, coll, _id, fields):
    r = cmd({'update': coll, 'updates': [{'q': {'_id': _id}, 'u': {'$set': fields}}], '$db': db})
    return r.get('nModified', r)

scene, write = sys.argv[1], '--write' in sys.argv
blocks = {b['block']: b for b in find('PSU-Missions', 'Plant Recovery - Blocks')}
T = {n: tris(scene + '/' + b['map'] + '.nbl') for n, b in blocks.items()}
changes = []          # (db, coll, id, field path, old, new)
def check(db, coll, _id, block, x, z, y, path):
    f = floor(T[block], x, z, y)
    if f is not None and abs(f - y) > 30: changes.append((db, coll, _id, path, y, round(f, 3)))
for n, b in blocks.items(): check('PSU-Missions', 'Plant Recovery - Blocks', b['_id'], n, b['x'], b['z'], b['y'], 'y')
for coll in ('Plant Recovery - Doors', 'Plant Recovery - Enemies'):
    for s in find('PSU-Missions', coll): check('PSU-Missions', coll, s['_id'], s['block'], s['x'], s['z'], s['y'], 'y')
for s in find('PSU-Boxes', 'Plant Recovery'): check('PSU-Boxes', 'Plant Recovery', s['_id'], s['block'], s['x'], s['z'], s['y'], 'y')
m = next(x for x in find('PSU-Missions', 'Missions') if x['_id'] == 'Plant Recovery')
for i, k in enumerate(m.get('keys', [])): check('PSU-Missions', 'Missions', 'Plant Recovery', k['block'], k['x'], k['z'], k['y'], 'keys.%d.y' % i)
for i, fe in enumerate(m.get('fences', [])):
    check('PSU-Missions', 'Missions', 'Plant Recovery', fe['block'], fe['x'], fe['z'], fe['y'], 'fences.%d.y' % i)
    check('PSU-Missions', 'Missions', 'Plant Recovery', fe['block'], fe['x2'], fe['z2'], fe['y2'], 'fences.%d.y2' % i)
    t = fe.get('terminal')
    if t: check('PSU-Missions', 'Missions', 'Plant Recovery', fe['block'], t['x'], t['z'], t['y'], 'fences.%d.terminal.y' % i)
for c in changes: print('%s / %s / %s %s: %.1f -> %.1f' % c)
if write:
    for db, coll, _id, path, old, new in changes: print(_id, path, setf(db, coll, _id, {path: float(new)}))
