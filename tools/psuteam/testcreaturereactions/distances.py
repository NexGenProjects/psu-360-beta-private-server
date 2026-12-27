"""How far and how high each creature flies, from its own motions, and the fastest step of its own moves (added 2026-12-26). usage: python distances.py creatures.json out.json"""
import json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE); import creatures as C
import nbl
SIZE = 0x829768E0; _p = {}
def pack(p):
    if p not in _p: k = nbl.part(open(C.DATA + p, 'rb').read()); _p[p] = {f['name']: f for f in k['files']}, k['body'], {}
    return _p[p]
def path(p, name):
    """the root's way over the motion, a frame each: [(x, y, z)]"""
    F, b, done = pack(p); short = next((n for n in F if n.endswith('.ynm') and n[:-4] in (name, 'en_xxx_' + name, 'en_' + name)), None)
    if not short: return None
    if short in done: return done[short]
    u = lambda a: struct.unpack('>I', b[a:a + 4])[0]; f = lambda a: struct.unpack('>f', b[a:a + 4])[0]; a, z = F[short]['pos'], F[short]['pos'] + F[short]['size']; ch = {}
    for x in range(a + 0x10, z - 0x28, 4):
        t, ip, node = u(x), u(x + 4), u(x + 8)
        if 0 < ip >> 16 < 8 and 0 < ip & 0xFFFF < 8 and node == 0 and t & 0x700 and t < 0x100000:
            n, s, q = u(x + 0x1C), u(x + 0x20), u(x + 0x24)
            if a <= q < z and 0 < n < 400 and s == 8: ch[t & 0x700] = [(f(q + 8 * i), f(q + 8 * i + 4)) for i in range(n)]
            if a <= q < z and 0 < n < 400 and s == 16 and t & 0x700 == 0x700:      # AOTI's: all three in one key
                for c in range(3): ch[0x100 << c] = [(f(q + 16 * i), f(q + 16 * i + 4 + 4 * c)) for i in range(n)]
    end = int(max([k[-1][0] for k in ch.values()] or [0]))
    def at(k, i):
        if not k: return 0.0
        for (f0, v0), (f1, v1) in zip(k, k[1:]):
            if f0 <= i <= f1: return v0 + (v1 - v0) * (i - f0) / max(f1 - f0, 1e-6)
        return k[-1][1] if i > k[0][0] else k[0][1]
    done[short] = [(at(ch.get(0x100), i), at(ch.get(0x200), i), at(ch.get(0x400), i)) for i in range(end + 1)]
    return done[short]
def moved(packs, names):
    """over a chain of motions: (how far along the ground, the highest above the start, the fastest step a frame, frames)"""
    far = [0.0, 0.0]; high = fast = 0.0; n = 0
    for m in names:
        w = next((w for w in (path(p, m) for p in packs) if w), None)
        if not w: continue
        for a, b in zip(w, w[1:]): fast = max(fast, ((b[0] - a[0]) ** 2 + (b[2] - a[2]) ** 2) ** .5)
        far[0] += w[-1][0] - w[0][0]; far[1] += w[-1][2] - w[0][2]; high = max(high, max(q[1] for q in w) - w[0][1] if m == names[0] else high); n += len(w)
    return round((far[0] ** 2 + far[1] ** 2) ** .5, 1), round(high, 1), round(fast, 1), n
if __name__ == '__main__':
    o = json.load(open(sys.argv[1])); out = {}
    for k, v in o.items():
        r = {}
        for q in (2, 3, 4):
            best = None
            for a, b, l in v['reactions'].get('0.%d' % q, []):
                x = moved(v['packages'], [m[0] for act, ms in l for m in ms if m[0]]); lies = any(m[1] for act, ms in l for m in ms)
                if best is None or x[0] > best[0]: best = x + (lies,)
            r[q] = best
        own = [moved(v['packages'], [m[0]])[2] for c, l in v['moves'].items() if int(c) < 0x10 or int(c) > 0x1D for m in l if m[0]]
        out[k] = {'name': v['packages'][-1][6:-4], 'fall': r[2], 'thrown': r[3], 'launched': r[4], 'own_fastest': max(own or [0])}
    json.dump(out, open(sys.argv[2], 'w')); T = [(v['thrown'][0], v['thrown'][2], v['own_fastest'], v['name']) for v in out.values() if v['thrown']]
    print('thrown the farthest', sorted(T)[::-1][:12]); print('fastest step', sorted(T, key=lambda x: -x[1])[:8]); print('launched the farthest', sorted([(v['launched'][0], v['launched'][1], v['name']) for v in out.values() if v['launched']])[::-1][:5])
    print('without a way:', [v['name'] for v in out.values() if v['thrown'] and v['thrown'][3] < 6]); print('faster than its own moves', len([1 for x in T if x[1] > x[2]]), 'of', len(T)); print({n: out[n] for n in list(out)[:3]})
