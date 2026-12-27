"""Throws on the game's own maps (added 2026-12-26): from many places a creature may stand on, 8 ways, one to three throws of 140 units, by the rule of the game's mover (mover.py runs the code itself: 8233AC28): the next place
needs floor marked 2, no steeper than 45 degrees, from 18 above to 300 below; without it the creature stays. Counts throws that end where no walk leads back to where it stood. usage: python maps.py <how many maps> [seed]"""
import os, random, sys
import numpy as np
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(HERE, '..')); import set_geometry as G
from scipy.spatial import cKDTree
import struct
def floors(P):
    c = next((x for x in P['files'] if x['name'] == 'collision.ynr'), None)
    if not c: return None
    b = P['body']; root = struct.unpack_from('>I', b, c['pos'] + 8)[0] + c['pos']; nv, pv, nt, pt = struct.unpack_from('>4I', b, root)
    V = np.frombuffer(b, '>f4', nv * 3, pv).reshape(nv, 3).astype(float); T = np.frombuffer(b, '>u2', nt * 8, pt).reshape(nt, 8).astype(np.int64); A, B, C = V[T[:, 0]], V[T[:, 1]], V[T[:, 2]]
    N = np.cross(B - A, C - A); L = np.linalg.norm(N, axis=1); mark = (T[:, 4] << 16) | T[:, 5]; ok = (L > 1e-6) & (N[:, 1] / np.maximum(L, 1e-9) > .7071) & (mark & 2 > 0) & (np.abs(A) < 20000).all(1); return A[ok], B[ok], C[ok]
class Floor:
    CELL = 60.0
    def __init__(s, t):
        s.A, s.B, s.C = t; s.g = {}; lo = np.minimum(np.minimum(s.A, s.B), s.C); hi = np.maximum(np.maximum(s.A, s.B), s.C)
        for i in range(len(s.A)):
            for x in range(int(lo[i, 0] // s.CELL), int(hi[i, 0] // s.CELL) + 1):
                for z in range(int(lo[i, 2] // s.CELL), int(hi[i, 2] // s.CELL) + 1): s.g.setdefault((x, z), []).append(i)
        s.g = {k: np.array(v) for k, v in s.g.items()}
    def under(s, x, y, z, up=18.0, down=300.0):
        i = s.g.get((int(x // s.CELL), int(z // s.CELL)))
        if i is None: return None
        a, b, c = s.A[i], s.B[i], s.C[i]; d = (b[:, 2] - c[:, 2]) * (a[:, 0] - c[:, 0]) + (c[:, 0] - b[:, 0]) * (a[:, 2] - c[:, 2]); d = np.where(np.abs(d) < 1e-9, 1e-9, d)
        p = ((b[:, 2] - c[:, 2]) * (x - c[:, 0]) + (c[:, 0] - b[:, 0]) * (z - c[:, 2])) / d; q = ((c[:, 2] - a[:, 2]) * (x - c[:, 0]) + (a[:, 0] - c[:, 0]) * (z - c[:, 2])) / d; m = (p >= -1e-6) & (q >= -1e-6) & (p + q <= 1 + 1e-6)
        h = (p * a[:, 1] + q * b[:, 1] + (1 - p - q) * c[:, 1])[m]; h = h[(h <= y + up) & (h >= y - down)]; return h.max() if len(h) else None
def throw(F, p, way, far=float(os.environ.get("FAR", 140)), step=float(os.environ.get("STEP", 6.6))):
    x, y, z = p; sx, sz = np.cos(way) * step, np.sin(way) * step; low = 0
    for _ in range(int(far / step)):
        h = F.under(x + sx, y, z + sz)
        if h is None: break
        low = max(low, y - h); x, z, y = x + sx, z + sz, h
    return (x, y, z), low
if __name__ == '__main__':
    n = int(sys.argv[1]); rnd = random.Random(int(sys.argv[2]) if len(sys.argv) > 2 else 1); fs = [f[:-4] for f in os.listdir(G.DATA + 'Scene') if f.endswith('.nbl')]; rnd.shuffle(fs); done = total = lost = off = drops = 0; bad = []
    for f in fs:
        if done >= n: break
        try: P = G.part(f); t = floors(P); g = G.Ground(P) if t is not None and len(t[0]) > 60 else None
        except Exception: continue
        if g is None or g.N < 800: continue
        done += 1; F = Floor(t); r = g.reach([]); tree = cKDTree(np.c_[g.px, g.py, g.pz]); sizes = np.bincount(r.lab); main = np.nonzero(sizes[r.lab] > 400)[0]; mine = 0
        if not len(main): continue
        for _ in range(40):
            k = main[rnd.randrange(len(main))]; p = (float(g.px[k]), float(g.py[k]), float(g.pz[k]))
            if F.under(*p, up=6, down=6) is None: continue
            for w in range(8):
                q = p; low = 0
                for again in range(1 + _ % 3): q, l = throw(F, q, w * np.pi / 4 + again * .6); low = max(low, l)
                total += 1; drops += low > 14; near = tree.query_ball_point(q, 9.0)
                if F.under(*q, up=1, down=1) is None: off += 1
                if near and not (r.lab[near] == r.lab[k]).any(): lost += 1; mine += 1
        if mine: bad.append((mine, f))
    print('maps %d, throws %d: off the floor %d, over an edge of more than a step %d, ended where no walk leads back %d' % (done, total, off, drops, lost)); print(sorted(bad)[::-1][:12])
