"""Draws the Graphify map (graphify-out/graph.json) as a brain, seen from above: the focal point (the most connected part) in the
middle, every other part placed outward by how many links away from it it is, lobes by the graph's groups, and the dead ends (parts
with only one link) marked at the edges. Writes graphify-out/brain.png.  python tools/graph_brain.py"""
import json, math, os, random, collections
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
g = json.load(open(os.path.join(ROOT, 'graphify-out', 'graph.json'), encoding='utf-8'))
# the project's own parts only: library types the code names (List, Dictionary, struct ...) have no file and are left out
nodes = {n['id']: n for n in g['nodes'] if n.get('source_file')}
adj = collections.defaultdict(set)
for e in g['links']:
    a, b = e['source'], e['target']
    if a != b and a in nodes and b in nodes: adj[a].add(b); adj[b].add(a)
deg = {k: len(adj[k]) for k in nodes}
# focal point and hubs as GRAPH_REPORT's god nodes: the parts themselves (classes), not whole files or single functions
whole = lambda n: n['label'] == os.path.basename(n['source_file']) or n['label'].endswith(')')
cand = sorted((k for k in nodes if not whole(nodes[k])), key=lambda k: -deg[k])
focal, hubs = cand[0], cand[1:10]

dist = {focal: 0}; q = collections.deque([focal])
while q:
    k = q.popleft()
    for m in adj[k]:
        if m not in dist: dist[m] = dist[k] + 1; q.append(m)
far = max(dist.values())
apart = [k for k in nodes if k not in dist]
for k in apart: dist[k] = far + 1
ends = [k for k in nodes if deg[k] == 1]

# lobes: each group gets an arc sized by its parts, the big groups spread round the brain
groups = collections.defaultdict(list)
for k, n in nodes.items(): groups[n.get('community', -1)].append(k)
order = sorted(groups, key=lambda c: -len(groups[c]))
big, small = order[:12], order[12:]
seq = []
for i, c in enumerate(big):
    seq.append(c); seq.extend(small[i::len(big)])
total = len(nodes); at = 0.0; arc = {}

# ---- the brain, seen from the side (front to the left): the cerebrum holds every part linked to the focal point, rings outward by
# steps; the cerebellum holds the parts not linked to it at all
linked = [k for k in nodes if k not in apart]
W, H = 3000, 2350
SX, SY, OX, OY = 1250, 1250, 1500, 1120          # unit brain -> pixels
CEREBRUM = [(-0.92, 0.18), (-0.99, -0.05), (-0.93, -0.3), (-0.76, -0.52), (-0.5, -0.67), (-0.2, -0.74), (0.1, -0.74), (0.4, -0.66),
            (0.65, -0.5), (0.85, -0.28), (0.95, -0.02), (0.93, 0.2), (0.8, 0.33), (0.6, 0.36), (0.38, 0.3), (0.15, 0.38), (-0.1, 0.45),
            (-0.35, 0.42), (-0.56, 0.33), (-0.78, 0.3)]
C0 = (-0.02, -0.14)                               # the focal point
CB, CBR = (0.56, 0.52), (0.3, 0.16)               # cerebellum centre and radii
STEM = [(0.12, 0.36), (0.3, 0.34), (0.36, 0.62), (0.4, 0.9), (0.22, 0.9), (0.2, 0.62)]
px = lambda p: (OX + p[0] * SX, OY + p[1] * SY)

def reach(th):                                   # distance from C0 to the cerebrum's edge along th
    dx, dy = math.cos(th), math.sin(th); best = 0
    for (x1, y1), (x2, y2) in zip(CEREBRUM, CEREBRUM[1:] + CEREBRUM[:1]):
        ex, ey = x2 - x1, y2 - y1; den = dx * ey - dy * ex
        if abs(den) < 1e-9: continue
        t = ((x1 - C0[0]) * ey - (y1 - C0[1]) * ex) / den; u = ((x1 - C0[0]) * dy - (y1 - C0[1]) * dx) / den
        if t > 0 and 0 <= u <= 1: best = max(best, t)
    return best
REACH = [reach(i / 720 * 2 * math.pi) for i in range(720)]
fold = lambda th: 1 + 0.03 * math.sin(17 * th) + 0.015 * math.sin(41 * th)
edge = lambda th: REACH[int(th / (2 * math.pi) * 720) % 720] * fold(th)

ring = collections.Counter(dist[k] for k in linked); below = {}; s = 0
for d in sorted(ring): below[d] = s; s += ring[d]
rnd = random.Random(7); pos = {}
lseq = [(c, [k for k in groups[c] if k in dist and k not in apart]) for c in seq]
total = len(linked); at = 0.0
for c, members in lseq:
    w = len(members) / total * 2 * math.pi
    for i, k in enumerate(members):
        if k == focal: pos[k] = px(C0); continue
        frac = (below[dist[k]] + rnd.random() * ring[dist[k]]) / total     # area-even rings: farther = outer
        r = 0.17 + 0.79 * math.sqrt(frac)
        th = at + w * (i + rnd.random()) / max(1, len(members))
        e = edge(th); pos[k] = px((C0[0] + math.cos(th) * r * e, C0[1] + math.sin(th) * r * e))
    at += w
for i, k in enumerate(sorted(apart, key=lambda k: nodes[k].get('community', 0))):
    r = 0.95 * math.sqrt((i + rnd.random()) / len(apart)); th = 2 * math.pi * ((i * 0.618034) % 1)
    pos[k] = px((CB[0] + math.cos(th) * r * CBR[0], CB[1] + math.sin(th) * r * CBR[1]))

BG, SHAPE, INK, INK2 = (26, 26, 25), (36, 36, 34), (240, 239, 236), (195, 194, 183)
FOCAL, HUB, END, MID = (217, 89, 38), (57, 135, 229), (201, 133, 0), (128, 126, 118)
img = Image.new('RGB', (W, H), BG); d = ImageDraw.Draw(img)
outline = [px((C0[0] + math.cos(t) * edge(t) * 1.04, C0[1] + math.sin(t) * edge(t) * 1.04)) for t in (i / 720 * 2 * math.pi for i in range(720))]
d.polygon([px(p) for p in STEM], fill=SHAPE, outline=(70, 70, 66))
d.ellipse([px((CB[0] - CBR[0] * 1.08, CB[1] - CBR[1] * 1.12)), px((CB[0] + CBR[0] * 1.08, CB[1] + CBR[1] * 1.12))], fill=SHAPE, outline=(70, 70, 66), width=3)
d.polygon(outline, fill=SHAPE); d.line(outline + outline[:1], fill=(70, 70, 66), width=4)
lay = Image.new('RGBA', (W, H), (0, 0, 0, 0)); ld = ImageDraw.Draw(lay)
for e in g['links']:
    a, b = e['source'], e['target']
    if a in pos and b in pos and a != b and focal not in (a, b): ld.line([pos[a], pos[b]], fill=(170, 180, 195, 14), width=1)
for k in adj[focal]: ld.line([pos[focal], pos[k]], fill=FOCAL + (90,), width=2)
img.paste(lay, (0, 0), lay); d = ImageDraw.Draw(img)
def dot(p, r, col, ring=None):
    if ring: d.ellipse([p[0] - r - 3, p[1] - r - 3, p[0] + r + 3, p[1] + r + 3], fill=ring)
    d.ellipse([p[0] - r, p[1] - r, p[0] + r, p[1] + r], fill=col)
for k in nodes:
    if k != focal and k not in hubs and deg[k] != 1: dot(pos[k], 2.4 + min(5, deg[k] / 12), MID)
for k in ends: dot(pos[k], 3.4, END)
for k in hubs: dot(pos[k], 9 + deg[k] / 9, HUB, ring=BG)
for rr, al in ((80, 40), (58, 70), (42, 120)):
    glow = Image.new('RGBA', (W, H), (0, 0, 0, 0)); fx, fy = pos[focal]
    ImageDraw.Draw(glow).ellipse([fx - rr, fy - rr, fx + rr, fy + rr], fill=FOCAL + (al,)); img.paste(glow, (0, 0), glow)
d = ImageDraw.Draw(img); dot(pos[focal], 28, FOCAL, ring=BG)

def font(sz, bold=False):
    for f in (('segoeuib.ttf' if bold else 'segoeui.ttf'), 'arial.ttf'):
        try: return ImageFont.truetype(f, sz)
        except OSError: pass
    return ImageFont.load_default()
F1, F2, F3, F4 = font(66, True), font(40, True), font(32), font(28)
boxes = []
def label(p, text, f, col, tries=(-1, 1)):
    w = d.textlength(text, font=f); h = f.size + 6
    for side in tries:
        for nudge in (0, 1, 2, 3):
            y = p[1] + side * (22 + nudge * (h + 2)) - (h if side < 0 else 0)
            x = min(max(p[0] - w / 2, 20), W - w - 20); b = (x - 6, y - 2, x + w + 6, y + h)
            if all(b[2] < o[0] or b[0] > o[2] or b[3] < o[1] or b[1] > o[3] for o in boxes):
                boxes.append(b); d.text((x, y), text, font=f, fill=col, stroke_width=5, stroke_fill=BG); return
short = lambda t, n=38: t if len(t) <= n else t[:n - 1].rstrip() + '…'
name = lambda k: short(nodes[k]['label'])
label(pos[focal], 'FOCAL POINT: ' + name(focal) + ' (' + str(deg[focal]) + ' links)', F2, INK, tries=(1,))
for k in hubs: label(pos[k], name(k) + ' (' + str(deg[k]) + ')', F3, INK)
tips = sorted((k for k in ends if k not in apart), key=lambda k: -dist[k]); shown = []
for k in tips:
    if len(shown) == 6: break
    if all(math.dist(pos[k], pos[j]) > 300 for j in shown): shown.append(k)
for k in shown:
    dot(pos[k], 8, END, ring=INK); label(pos[k], 'END POINT: ' + name(k) + ' (' + str(dist[k]) + ' steps out)', F4, END)
cx, cy = px((CB[0], CB[1] + CBR[1] * 1.12))
label((cx, cy), 'Cerebellum: %d parts with no path to the focal point' % len(apart), F4, INK2, tries=(1,))

d.text((80, 50), 'PSU 360 Beta Private Server: the project map as a brain', font=F1, fill=INK)
d.text((80, 135), '%d parts and %d links from Graphify. The focal point is in the middle; each step outward is one more link away from it.' % (len(nodes), sum(deg.values()) // 2), font=F3, fill=INK2)
ly = H - 300
for col, r, text in ((FOCAL, 18, 'Focal point: the most connected part; orange lines are its %d direct links' % deg[focal]),
                     (HUB, 13, 'Hubs: the next 9 most connected parts'),
                     (END, 6, 'End points: %d dead ends, parts with only one link (the farthest are named, up to %d steps out)' % (len(ends), far)),
                     (MID, 4, 'Every other part; faint lines are links')):
    dot((110, ly + 22), r, col); d.text((150, ly), text, font=F3, fill=INK); ly += 58
out = os.path.join(ROOT, 'graphify-out', 'brain.png'); img.save(out)
print(out, 'focal', name(focal), deg[focal], 'hubs', [name(k) for k in hubs], 'ends', len(ends), 'far', far, 'apart', len(apart),
      'tips', [(name(k), dist[k]) for k in shown])
