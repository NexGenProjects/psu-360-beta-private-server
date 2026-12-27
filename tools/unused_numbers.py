"""The finished game's online numbers for a weapon -> the beta's own scale (added 2026-12-26). Used by tools/unused_weapons.py add. Dev tool, never shipped.

usage: python -X utf8 tools/unused_numbers.py [<weapon's name> ...]     how well the rule fits, and the numbers of those weapons (default: the whole sheet)

Two tables are read, neither is changed: the weapon rows of the game's ga_ItemParam.nbl, and WeaponData.xml, the online PP, ATP, ATA, TECH, requirement and stars a
2010 fan server collected. Both turn out to be made by rule: a weapon's number = its type's x its maker's x its stars' (ATA in the beta: its rank's). So each table's
own norm is worked out (least squares on the logarithms, outliers weigh less), and
    a weapon's number here = the beta's norm for its type, maker and stars  x  its online number / the online norm for them.
Most of Sega's line weapons lie on both norms, their last factor is 1.00; a one-off weapon keeps what is its own. Kubara is measured against GRM online: online it is a
mix of weak copies ('-c') and one-offs, in the beta Kubara's numbers are GRM's. Weapons past 12 stars and the mags sold as weapons stay out of the norms.
The lower ATP, the time to refill PP, the combo, targets and grind steps are those the beta gives the type (and rank); no table names them."""
import collections, json, os, re, struct, sys
import xml.etree.ElementTree as ET
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import pc_items as P      # noqa: E402

XML = 'E:/Phantasy Star Universe/Server/data/GameData/WeaponData.xml'
FIELDS = ('pp', 'atp', 'ata', 'need')
NOT_WEAPONS = {'01170100', '01170700', '01170800', '01170a00', '01170b00', '01190200', '01190300', '01190400', '01190500',      # AOTI's mags and the PSP's, as weapons
               '01190c03', '01190d03', '01180203'}                                                                              # Psycho Wand has no stars in the game
SLIPS = {(7, 'tamagirizashi'): {'atp': None}}      # its ATP, 462, is its ATA typed twice: Togeha-zashi, a star below, has 231. The norm stands in
STAR_SLIPS = {126: 4, 194: 11}      # Septara, Twin Tornadoc
CARDS = 22      # the game's S card is AOTI's, on a flatter scale than the beta's rule: an S card is measured against that one
key = lambda n: ''.join(c for c in n.lower() if c.isalnum())
u16 = lambda b, a: b[a] << 8 | b[a + 1]
rank = lambda s: 1 if s < 4 else 2 if s < 7 else 3 if s < 10 else 4
group = lambda t: 0 if t < 14 else 1 if t < 24 else 2      # blades, guns, technic weapons


def rows(param):
    """{code: its 0x40 bytes} of every weapon in the game's tables."""
    out = {}
    for f in param:
        if not f.name.startswith('itemWeaponParam_'): continue
        t, r = int(f.name[16:18]), f.root()
        for m in range(4):
            at = f.u32(r + 8 + m * 4)
            for n in range(0xE):
                k = f.d[r + 0x18 + m * 0xE + n]
                if at and k != 0xFF: out['01%02x%02x%02x' % (t, n, m)] = bytes(f.d[at + k * 0x40:at + k * 0x40 + 0x40])
    return out


def online():
    """{(type, name): its numbers}: a name that is there twice counts as the first (the later one is a rebalance)."""
    t = open(XML, encoding='utf-8-sig').read()
    out = {}
    for k in ET.fromstring(re.sub(r'<\?xml.*?\?>', '', t, count=1)).iter('WeaponType'):
        for w in k.iter('Weapon'):
            v = {f: int(w.get(f) or 0) for f in ('pp', 'att', 'ata', 'tech', 'req', 'stars', 'mfr')}
            out.setdefault((int(k.get('type')), key(w.get('name'))), dict(name=w.get('name'), t=int(k.get('type')), m=v['mfr'], stars=STAR_SLIPS.get(v['stars'], v['stars']), pp=v['pp'], atp=v['att'] or v['tech'], ata=v['ata'], need=v['req']))
    return out


class Norm:
    def __init__(s, weapons, field, net):
        s.f, s.net = field, net
        W = [w for w in weapons if w[field] > 0]
        F = [s.parts(w) for w in W]
        s.at = {k: i for i, k in enumerate(sorted({k for x in F for k in x}, key=str))}
        A = np.zeros((len(W), len(s.at)))
        for i, x in enumerate(F):
            for k, v in x.items(): A[i, s.at[k]] = v
        y = np.log([w[field] for w in W]); s.mid = float(np.median(y))
        w0 = np.array([1. if net or w['own'] else .5 for w in W]); w = w0.copy()
        hold = np.diag([{'slope': .3, 'bend': .3, 'habit': .5, 'type-rank': .1}.get(k[0], 1e-2) for k in s.at])
        for _ in range(100):
            q = np.linalg.lstsq(np.vstack([A * w[:, None], hold]), np.concatenate([(y - s.mid) * w, np.zeros(len(s.at))]), rcond=None)[0]
            e = np.abs(y - s.mid - A @ q); c = max(np.median(e) * 1.5, .012)
            w = w0 / np.sqrt(np.maximum(e / c, 1)) / (1 + (e / (4 * c)) ** 2)
        s.q, s.off = q, np.abs(y - s.mid - A @ q)

    def parts(s, w):
        g, st = group(w['t']), min(w['stars'], 12); o = {('type', w['t']): 1.}
        if w['m']: o['maker', w['m'], g if s.net or s.f == 'ata' else 0] = 1.
        if s.f == 'ata' and not s.net: o['rank', rank(st), g] = 1.; o['type-rank', w['t'], rank(st)] = 1.
        else: o['star', st, g if s.net else 0] = 1.
        if s.net: z = (st - 6.5) / 4; o['slope', w['t']] = z; o['bend', w['t']] = z * z; o['habit', w['t'], w['m']] = 1.
        return o

    def __call__(s, w):
        v = s.mid
        for k, x in s.parts(w).items():
            if k in s.at: v += x * s.q[s.at[k]]
            elif k[0] == 'star':      # stars no weapon has: between its neighbours
                L = sorted(i[1] for i in s.at if i[0] == 'star' and i[2] == k[2]); a, b = max([i for i in L if i < k[1]], default=L[0]), min([i for i in L if i > k[1]], default=L[-1])
                p = 0 if a == b else (k[1] - a) / (b - a); v += (1 - p) * s.q[s.at['star', a, k[2]]] + p * s.q[s.at['star', b, k[2]]]
        return float(np.exp(v))


class Numbers:
    def __init__(s, data, leave_out=()):
        param = P.read_nbl(os.path.join(data, P.PARAM)); first = rows(P.read_nbl(os.path.join(data, P.BACKUP, P.PARAM))); c = P.Common(P.by_name(param, 'itemCommonInfo'))
        texts = {f.name: P.text_groups(bytes(f.d)) for f in P.read_nbl(os.path.join(data, P.TEXT))}
        s.net = online(); s.rows = {k: b for k, b in rows(param).items() if k not in leave_out}; s.have = []
        for code, b in s.rows.items():
            if code in NOT_WEAPONS: continue
            t, m = int(code[2:4], 16), int(code[6:], 16); n = P.text_at(texts, P.text_place(code)) or ''
            s.have.append(dict(code=code, name=n, t=t, m=m, stars=c.get(code) + 1, own=code in first, pp=u16(b, 0x18), atp=u16(b, 8), low=u16(b, 6), ata=u16(b, 0xA), need=u16(b, 0xE), seconds=u16(b, 0x1A), row=b))
        ref = [w for w in s.net.values() if w['t'] < 26 and 1 <= w['stars'] <= 12 and w['m'] != 3]
        s.norm = {f: (Norm(s.have, f, False), Norm(ref, f, True)) for f in FIELDS}
        s.time = Norm([dict(w, pp=w['seconds']) for w in s.have if w['t'] not in (20, 21, 22, 23)], 'pp', False)      # hand guns, crossbows, cards and machine guns fill in one time whatever their rank

    def like(s, t, r, m=None):
        """The beta's weapons a row's unnamed bytes are taken from: its type and rank, else its type."""
        L = [w for w in s.have if w['t'] == t]
        return [w for w in L if rank(w['stars']) == r and (m is None or w['m'] == m)] or [w for w in L if rank(w['stars']) == r] or L

    def of(s, t, m, stars, net):
        """{pp, atp, atp_low, ata, need, seconds}, and by how much the weapon is its own (1.0: just what its line gives)."""
        out, own, slip = {}, {}, SLIPS.get((t, key(net['name'])), {}) if net else {}
        for f in FIELDS:
            if t > 23 and f == 'ata': out[f] = 0; continue
            here = dict(t=t, m=m, stars=stars); q = 1.
            if net and net[f] > 0 and not (f in slip and slip[f] is None): q = net[f] / s.norm[f][1](dict(here, stars=net['stars'], m=0 if m == 3 else m))
            out[f], own[f] = round(s.norm[f][0](here) * q), round(q, 2)
        if t == CARDS and rank(stars) == 4 and net:
            top = max((w for w in s.have if w['t'] == t and rank(w['stars']) == 4), key=lambda w: w['stars']); o = s.net[t, key(top['name'])]
            for f in FIELDS: out[f] = round(top[f] * net[f] / o[f])
        L = [w for w in s.have if w['t'] == t]
        low = collections.Counter(round(w['low'] / w['atp'], 2) for w in ([w for w in L if w['m'] == m and w['own']] or [w for w in L if w['m'] == m] or L)).most_common(1)[0][0]
        if t == CARDS and rank(stars) == 4 and net: low = top['low'] / top['atp']
        out['atp_low'] = round(out['atp'] * low)
        same = {w['seconds'] for w in L}
        out['seconds'] = same.pop() if len(same) == 1 or t in (20, 21, 22, 23) else round(s.time(dict(t=t, m=0, stars=stars)))
        return out, own

    def stronger(s, t, r, n):
        """Where a weapon beats the best of its type and rank by more than 3%."""
        L = [w for w in s.have if w['t'] == t and rank(w['stars']) == r]
        out = []
        for f in ('pp', 'atp', 'ata'):
            b = max(L, key=lambda w: w[f], default=None)
            if b and b[f] and n[f] > b[f] * 1.03: out.append('%s %d, the best is %s with %d (+%d%%)' % (f.upper(), n[f], b['name'], b[f], n[f] * 100 / b[f] - 100))
        return out


def fit(n):
    """How near the rule comes on the weapons both tables have."""
    out = []
    for f in FIELDS:
        E = []
        for w in n.have:
            o = n.net.get((w['t'], key(w['name'])))
            if not o or o[f] <= 0 or w[f] <= 0 or not 1 <= o['stars'] <= 15: continue
            E.append((n.of(w['t'], w['m'], w['stars'], o)[0][f] / w[f] - 1, w, o))
        for what, L in (('every weapon both have', E), ("the beta's own", [e for e in E if e[1]['own']]), ("the beta's own, with the same stars in both", [e for e in E if e[1]['own'] and e[1]['stars'] == e[2]['stars']])):
            a = np.abs([e[0] for e in L]); out.append((f, what, len(L), np.median(a) * 100, (a < .1).mean() * 100, (a < .2).mean() * 100))
        out.append((f, 'far off: ' + ', '.join('%s %+d%%' % (w['name'], e * 100) for e, w, _ in sorted(E, key=lambda e: -abs(e[0])) if w['own'])[:150], 0, 0, 0, 0))
    return out


if __name__ == '__main__':
    sheet = json.load(open(os.path.join(P.SHEETS, 'unused_weapons.json'), encoding='utf-8'))['rows']
    n = Numbers(P.DATA, {r['code'] for r in sheet})
    for f, what, c, m, a, b in fit(n): print(f, what, '(%d): half within %.1f%%, %d%% within 10%%, %d%% within 20%%' % (c, m, a, b) if c else '')
    for r in sheet:
        if sys.argv[1:] and r['name'] not in sys.argv[1:]: continue
        t, m = int(r['code'][2:4], 16), int(r['code'][6:], 16); o, own = n.of(t, m, r['stars'], n.net.get((t, key(r['name']))))
        print(r['code'], r['name'], r['stars'], o, own, '; '.join(n.stronger(t, rank(r['stars']), o)), '' if all(o[k] == r['numbers'][k] for k in o) else '| the sheet has ' + str(r['numbers']))
