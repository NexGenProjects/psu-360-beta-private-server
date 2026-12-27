"""AOTI's class rules for the sheets (added 2026-12-22: 'converting everything to aoti'). Dev tool, never shipped.

What it writes:
 - weapon_ranks.json aoti_ranks: the highest rank (1 C, 2 B, 3 A, 4 S, 0 can't) of each of the beta's 25 weapon types a class may use, from an
   AOTI-era 0A0A the old community server (GameServer-R) kept as byte arrays: +0x22F8, 8 rows of 25 bytes, two classes a byte (low half job 2r,
   high half job 2r + 1), as the beta's 82213168 and the PC client (PSUC.exe 004CCE04, check 005C651D) read it. The PC packet adds +0x23C8,
   8 x 2 bytes for types 26-27 (T-Mag, R-Mag), which the beta's 0A0A (0x23C8 bytes) has no room for: left out.
   Every row of the sheet gets its job's numbers, so rows for jobs 10-15 get theirs too once they are added.
 - art_caps.json aoti: AOTI's PA level caps a class (skill, bullet, attack technic, support technic; 0 = '--', the type has no such arts), from
   re-psupedia's Photon arts page (saved copy ~/psu-work/wiki/pa_Photon_arts.html). They are not in 0A0A: the server holds arts to them.
 - weapon_ranks.json class_rules: 'aoti' when the sheet has none yet (a host's choice is kept).

The packet's other per-character parts are not class tables: +0x2180 10 plain-shot rows (bullets.json), +0x2298 12 rows of 8 bytes the item
master keeps at +0xA0 (821CCF90, read by 821DF940 for indexes 1-12; offline from the master's +0x130 table, 823E32F0), +0x23C0 three u16 and
+0x23C6 the common value (itemCommonParam).

usage: python -I tools/aoti_class_rules.py [--dry] [old server source folder]
       (default E:/Phantasy Star Universe/Server/Game Server/GameServer-R)"""
import collections, glob, html, json, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEETS = os.path.join(ROOT, 'sheets')
DRY = '--dry' in sys.argv
args = [a for a in sys.argv[1:] if a != '--dry']
SRC = args[0] if args else 'E:/Phantasy Star Universe/Server/Game Server/GameServer-R'
WIKI = os.path.expanduser('~/psu-work/wiki/pa_Photon_arts.html')
RANKS_AT, FAMILIES, JOBS, PACKET = 0x22F8, 25, 16, 0x23D8
CAP_TYPES = ['HU', 'RA', 'FO', 'FI', 'GT', 'WT', 'FF', 'FG', 'FT', 'PT', 'AF', 'AT', 'FM', 'GM', 'MF']      # the wiki's columns: jobs 0-14
OD = collections.OrderedDict


def captures():
    """Every 0A0A (size 0x23D8) in the source, commented out or not: (file, line, bytes)."""
    out = []
    for f in sorted(glob.glob(os.path.join(SRC, '*.cs'))):
        lines = open(f, encoding='latin-1').read().split('\n')
        for n, l in enumerate(lines):
            if not re.match(r'0xD8, 0x23, 0x00, 0x00, 0x0A, 0x0A', l.strip().lstrip('/'), re.I):
                continue
            bs, k = [], n
            while len(bs) < PACKET and k < len(lines):
                t = lines[k].strip()
                t = (t[2:] if t.startswith('//') else t).split('//', 1)[0]
                bs += [int(x, 16) for x in re.findall(r'0x([0-9A-Fa-f]{2})\b', t)]
                k += 1
            if len(bs) >= PACKET:
                out.append((os.path.basename(f), n + 1, bytes(bs[:PACKET])))
    return out


def ranks(b):
    t = b[RANKS_AT:RANKS_AT + JOBS // 2 * FAMILIES]
    return {job: [t[job // 2 * FAMILIES + w] >> (job % 2 * 4) & 15 for w in range(FAMILIES)] for job in range(JOBS)}


def wiki_caps():
    s = open(WIKI, encoding='utf-8', errors='replace').read()
    t = re.sub(r'\s+', ' ', html.unescape(re.sub(r'<[^>]+>', ' ', s)))
    head = t.find('Type ' + ' '.join(CAP_TYPES))
    if head < 0:
        raise SystemExit('the PA level caps table was not found in ' + WIKI)
    rows = {}
    for label, key in (('Skill cap', 'skill'), ('Bullet cap', 'bullet'), ('Attack TECHNICs', 'attack_technic'), ('Support TECHNICs', 'support_technic')):
        at = t.find(label, head)
        cells = t[at + len(label):].split()[:len(CAP_TYPES)]
        rows[key] = [0 if c == '--' else int(c) for c in cells]
    return {job: OD((k, rows[k][job]) for k in ('skill', 'bullet', 'attack_technic', 'support_technic')) for job in range(len(CAP_TYPES))}


def save(name, d):
    if DRY:
        print('(dry) not written:', name)
        return
    with open(os.path.join(SHEETS, name), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(d, f, indent=1, ensure_ascii=False)
        f.write('\n')
    print('written:', name)


caps = captures()
if not caps:
    raise SystemExit('no 0A0A capture in ' + SRC)
tables = collections.Counter()
for f, n, b in caps:
    key = json.dumps(ranks(b))
    tables[key] += 1
    print('%s:%d user %s: table %s' % (f, n, b[0x20:0x24].hex(), 'A' if key == json.dumps(ranks(caps[-1][2])) else 'other'))
# the table most captures hold (z_MyCharData.cs's four, two users; the one the old server sends from Inventory.GeneratePacket_0A0A)
best = json.loads(tables.most_common(1)[0][0])
best = {int(k): v for k, v in best.items()}
for key in tables:
    other = {int(k): v for k, v in json.loads(key).items()}
    for job in range(JOBS):
        for w in range(FAMILIES):
            if other[job][w] != best[job][w]:
                print('  a capture differs: job %d type %d: %d (most captures %d)' % (job, w + 1, other[job][w], best[job][w]))

wr = json.load(open(os.path.join(SHEETS, 'weapon_ranks.json'), encoding='utf-8'), object_pairs_hook=OD)
out = OD()
for k, v in wr.items():
    out[k] = v
    if k == 'about' and 'class_rules' not in wr:
        out['class_rules'] = 'aoti'
if 'aoti_ranks' not in out['columns']:
    out['columns'].insert(out['columns'].index('ranks') + 1, 'aoti_ranks')
SOURCE = ("aoti_ranks: AOTI-era 0A0A +0x22F8 kept by the old community server (GameServer-R z_MyCharData.cs ForcePacket0A0A03 and three more "
          "captures of two users, all the same; ServerParser.cs's capture of a third user differs only in Double Saber: Guntecher and Wartecher 0); tools/aoti_class_rules.py")
rows = []
for r in wr['rows']:
    if r['job'] not in range(len(CAP_TYPES)):      # job 15, Braver, is ours (sheets/new_class.json): the captures' zeros and the wiki say nothing of it (added 2026-12-26)
        rows.append(r)
        continue
    row = OD()
    for k, v in r.items():
        row[k] = v
        if k == 'ranks':
            row['aoti_ranks'] = best[r['job']] if r['job'] < JOBS else [0] * FAMILIES
    if 'aoti_ranks' not in row:
        row['aoti_ranks'] = best[r['job']]
    src = row.get('source', '')
    row['source'] = src.split(' | aoti_ranks:')[0] + ' | ' + SOURCE if src else SOURCE
    rows.append(row)
out['rows'] = rows
save('weapon_ranks.json', out)

wc = wiki_caps()
ac = json.load(open(os.path.join(SHEETS, 'art_caps.json'), encoding='utf-8'), object_pairs_hook=OD)
if 'aoti' not in ac['columns']:
    ac['columns'].insert(ac['columns'].index('technic_cap') + 1, 'aoti')
if 'support_technics' not in ac:
    # the support group of AOTI's caps: healing, revival and the status technics (the game's 500% rows); our reading, as the wiki lists no names.
    # Only jobs 11 (Acrotecher) and 14 (Masterforce) have two different technic caps.
    keep = OD()
    for k, v in ac.items():
        if k == 'rows':
            keep['support_technics'] = ['Resta', 'Giresta', 'Reverser', 'Shifta', 'Jellen', 'Deband', 'Zalure', 'Zodial', 'Zoldeel', 'Dizas', 'Rentis', 'Retier', 'Megiverse', 'Megistar']
        keep[k] = v
    ac = keep
rows = []
for r in ac['rows']:
    if r['job'] not in wc:      # job 15, as above
        rows.append(r)
        continue
    row = OD((k, v) for k, v in r.items() if k != 'aoti')
    if r['job'] in wc:
        row = OD()
        for k, v in r.items():
            if k == 'aoti':
                continue
            if k == 'source':
                row['aoti'] = wc[r['job']]
            row[k] = v
        if 'aoti' not in row:
            row['aoti'] = wc[r['job']]
        print('art caps job %d %s: aoti %s (beta rules: skill %d bullet %d technic %d)' % (r['job'], r['class'], dict(row['aoti']), r['skill_cap'], r['bullet_cap'], r['technic_cap']))
    rows.append(row)
ac['rows'] = rows
save('art_caps.json', ac)
