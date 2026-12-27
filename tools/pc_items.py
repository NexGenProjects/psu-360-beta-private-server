"""PC-only items as real items of the beta, with no models (added 2026-12-22: 'keep importing pc missions shops and so on but do not import
models', 'setup it all'). Dev tool, never shipped.

usage: python -I tools/pc_items.py stage            writes ~/psu-work/items/materials_units_boards.json from the AOTI 360 add-on's tables
       python -I tools/pc_items.py apply [--dry]    applies every ~/psu-work/items/*.json to the beta's game files, the dev lists and the sheets
       python -I tools/pc_items.py check            reads the game files back and checks every staged item (and every beta item) against the backups
       python -I tools/pc_items.py undo-sheets <game folder> [--sheets <dir>] [--no-gen]
                                                    takes the item tools' rows out of the sheets and runs gen (the Item Manager's Undo all imports)

The staging files' shape is in ~/psu-work/items/SCHEMA.md. What a beta client needs for an item to exist (found 2026-12-22):
 - 823DEE10: the code's group must be in the type's range (0D boards: group 1-9 only).
 - 823E0CC8 (from 823E17D8, every item the bag or a shop builds): itemCommonInfo.ynr must cover the number: root {entries, type table};
   type table: 2 bytes a type (first entry, variants); an entry (0x10): {bytes, s16 count, s16 groups, s16 starts[groups], u8 counts[groups]};
   the item's byte is bytes[starts[group - 1] + number] (its low 5 bits: rarity). The AOTI/PC table has 2 bytes an item (that byte first).
 - the type's own table: units itemLineUnitParam (823E2ED8: {count, rows} a group, 0xC-byte rows, 0x10 for group 2), traps itemTrapParam
   (823E30F8, 0x16), boards itemBoardParam (823E3180, 2 bytes), clothes/parts itemSuitParam/itemPartsParam (823E3030, 10 bytes).
 - the name (ga_Text_AE.nbl, the Item Manager's TextPlace; added 2026-12-22: also ga_Text_F/G.nbl at the same line, see FgNames) and the explanation (xf_ItemExplaneTex_AE.afs: itemExplaneIndex holds, for each
   text file, the first entry of each text group; entry = first + line; each entry an NMLB holding atk.k, UTF-16 text from +0x10).
 - the price: item00ValueData.ynr in xf_ItemShopData.afs (823E1218 / 823E1148: a sorted list a type and variant, binary search).
 - a board's recipe: xf_BoardParam.nbl <Kind>Param (u16 count at +0x10, 5-byte rows from +0x14: the board code and a byte; 823EB8A0 finds
   the row by the code's third byte and gives up past 0x80 rows), Output (0xA4 a row), Material1-4 (0x44 a row), all fixed at 128 rows. The
   beta's rows with byte 0x63 and no product are empty places for boards it doesn't have.
Every write starts with the Item Manager's first-copy backup (DATA/Item Manager backup); every step checks what is already there, so a second
run adds nothing."""
import glob, json, os, re, shutil, struct, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, HERE)
import nbl

GAME = 'E:/Emulators/Xbox 360/Xenia PSU Private EMU'
DATA = GAME + '/content/0000000000000000/534507E9/00080000/273E47091D5AA1211C9D63C11D5BC4FCC0DE7D7553/DATA'
DATA = os.environ.get('PSU_DATA') or DATA      # added 2026-12-22: another DATA folder (a test copy; tools/reapply_after_roll.py --data sets it)
DEV = GAME + '/dev'
STAGE = os.path.expanduser('~/psu-work/items').replace('\\', '/')
AOTI = os.path.expanduser('~/psu-work/aoti360').replace('\\', '/')      # the AOTI 360 add-on's files (tools/stfs.py extract): the PC's tables, big-endian
PC_SHOPS = 'E:/Phantasy Star Universe/PSU Clementine/PSU Game Works Here/DATA/96d3bd8eaff07aa281e0f46548fd0c85'
PC_ONLY = os.path.expanduser('~/psu-work/online/pc_only_items.txt')
SHEETS = os.path.join(ROOT, 'sheets')
BACKUP = 'Item Manager backup'
PARAM, TEXT, BOARD, SHOP, EXPLAIN = 'ga_ItemParam.nbl', 'ga_Text_AE.nbl', 'xf_BoardParam.nbl', 'xf_ItemShopData.afs', 'xf_ItemExplaneTex_AE.afs'
TAG = 'tools/pc_items.py'
USED = 'Imported from the PC patch'
KINDS = ['WpnKnock', 'WpnShoot', 'WpnTech', 'Shield', 'Consume', 'Material', 'Disk', 'EvoParts', 'Goods']      # board kind = code[1] - 1
MAKERS = ['ItemWeapon01GRM_Text_AE.bin', 'ItemWeapon02CON_Text_AE.bin', 'ItemWeapon03TNR_Text_AE.bin', 'WItemWeapon04KBR_Text_AE.bin']
GENERAL = {0x0301: 16, 0x0302: 17, 0x0303: 18, 0x0C01: 20, 0x0C02: 21, 0x0F01: 34, 0x0B01: 22}      # 0303 (drinks, gums): group 18, added 2026-12-22
ART_FIRST = {4: 0, 5: 13, 6: 23}
EXPLAIN_LISTS = ['ItemAbilityText_AE.bin', 'ItemCostumeText_AE.bin', 'ItemGeneralText_AE.bin', 'ItemShieldText_AE.bin'] + MAKERS      # itemExplaneIndex's 8 lists


def up(v, a): return (v + a - 1) & ~(a - 1)


# ---- archives

class File:
    """One file of an NMLB, its pointers made its own (as the Item Manager's ReadNbl), big-endian."""
    def __init__(self, name, data, ptrs):
        self.name, self.d, self.ptrs = name, bytearray(data), sorted(ptrs)

    def u32(self, a): return struct.unpack('>I', self.d[a:a + 4])[0]
    def u16(self, a): return struct.unpack('>H', self.d[a:a + 2])[0]
    def s16(self, a): return struct.unpack('>h', self.d[a:a + 2])[0]
    def set32(self, a, v): self.d[a:a + 4] = struct.pack('>I', v)
    def set16(self, a, v): self.d[a:a + 2] = struct.pack('>H', v & 0xFFFF)
    def root(self): return self.u32(8)

    def insert(self, at, data, keep=()):
        """data put in at `at`; every pointer to `at` or past it moves (but those at the field offsets in keep, which point at the new bytes)."""
        n = len(data)
        self.d[at:at] = data
        moved = []
        for p in self.ptrs:
            q = p + n if p >= at else p
            v = self.u32(q)
            if v >= at and not (v == at and p in keep):
                self.set32(q, v + n)
            moved.append(q)
        self.ptrs = sorted(moved)
        if self.u32(8) >= at:
            self.set32(8, self.u32(8) + n)
        self.d[4:8] = struct.pack('<I', struct.unpack('<I', self.d[4:8])[0] + n)      # the one little-endian field, kept as far from the end as it was

    def add_ptr(self, at):
        if at not in self.ptrs:
            self.ptrs = sorted(self.ptrs + [at])


def read_nbl(path):
    a = nbl.part(open(path, 'rb').read())
    if not a['be']:
        raise SystemExit(path + ': not big-endian')
    files = []
    for f in a['files']:
        d = bytearray(a['body'][f['pos']:f['pos'] + f['size']])
        ps = []
        for p in a['ptrs']:
            if f['pos'] <= p and p + 4 <= f['pos'] + f['size']:
                at = p - f['pos']
                d[at:at + 4] = struct.pack('>I', (struct.unpack('>I', d[at:at + 4])[0] - f['pos']) & 0xFFFFFFFF)
                ps.append(at)
        files.append(File(f['name'], d, ps))
    return files


def pack_nbl(files):
    """An uncompressed, unencrypted NMLB, as the server's Nbl.Pack writes it (server/Data/Nbl.cs)."""
    head_len = 0x30 + 0x60 * len(files)
    pos, body_size, names = [], 0, 0
    for f in files:
        pos.append(body_size)
        body_size = up(body_size + len(f.d), 0x20)
        names += len(f.name) + 1
    body, header, ptrs = bytearray(body_size), bytearray(head_len), []
    for i, f in enumerate(files):
        body[pos[i]:pos[i] + len(f.d)] = f.d
        start = len(ptrs) * 4
        for at in f.ptrs:
            v = struct.unpack('>I', body[pos[i] + at:pos[i] + at + 4])[0] + pos[i]
            body[pos[i] + at:pos[i] + at + 4] = struct.pack('>I', v)
            ptrs.append(pos[i] + at)
        e = 0x30 + 0x60 * i
        ext = os.path.splitext(f.name)[1].lower()
        ident = b'REL\0' if ext == '.rel' else b'YNR\0' if ext == '.ynr' else b'STD\0'
        header[e:e + 4] = ident
        if i + 1 < len(files):
            header[e + 4] = 0x60
        header[e + 0x10:e + 0x10 + len(f.name)] = f.name.encode('ascii')
        header[e + 0x30:e + 0x40] = struct.pack('>IIII', pos[i], len(f.d), start, len(f.ptrs) * 4)
        if ident != b'STD\0':
            s = e + 0x40
            header[s:s + 4] = b'NYIF'
            header[s + 4] = 0x18
            header[s + 8:s + 0x20] = struct.pack('>IIIIII', 1, 0x20, len(f.d), len(f.d) + 0x20, up(len(f.ptrs) * 4 + 0x10, 0x10), 1)
    header[0:4] = b'NMLB'
    header[4], header[5] = 2, 1
    header[6:8] = struct.pack('>H', names)
    header[8:0x1C] = struct.pack('>IIIII', head_len, len(files), body_size, 0, len(ptrs) * 4)
    body_at = up(head_len, 0x800)
    ptr_at = up(body_at + body_size, 0x800)
    out = bytearray(up(ptr_at + len(ptrs) * 4, 0x800))
    out[:head_len] = header
    out[body_at:body_at + body_size] = body
    for i, p in enumerate(ptrs):
        out[ptr_at + i * 4:ptr_at + i * 4 + 4] = struct.pack('>I', p)
    return bytes(out)


def read_afs(d):
    n = struct.unpack('<I', d[4:8])[0]
    ents = [struct.unpack('<II', d[8 + i * 8:16 + i * 8]) for i in range(n)]
    noff, nsize = struct.unpack('<II', d[8 + n * 8:16 + n * 8])
    return ents, d[noff:noff + nsize]


def write_afs(d, replace):
    """An AFS with entries replaced ({index: bytes}): entries on 0x800, the name table after them with each size field set (Item Manager's ReplaceAfs)."""
    ents, names = read_afs(d)
    names = bytearray(names)
    datas = [replace.get(i, d[o:o + s]) for i, (o, s) in enumerate(ents)]
    for i in replace:
        if i * 0x30 + 0x30 <= len(names):
            names[i * 0x30 + 0x2C:i * 0x30 + 0x30] = struct.pack('<I', len(datas[i]))
    at = ents[0][0]
    out = bytearray(d[:8])
    table = []
    for b in datas:
        table.append((at, len(b)))
        at = up(at + len(b), 0x800)
    names_at = at
    out = bytearray(up(names_at + len(names), 0x800))
    out[:8] = d[:8]
    for i, (o, s) in enumerate(table):
        out[8 + i * 8:16 + i * 8] = struct.pack('<II', o, s)
        out[o:o + s] = datas[i]
    n = len(table)
    out[8 + n * 8:16 + n * 8] = struct.pack('<II', names_at, len(names))
    out[names_at:names_at + len(names)] = names
    return bytes(out)


def afs_names(names, n): return [names[i * 0x30:i * 0x30 + 0x20].split(b'\0')[0].decode() for i in range(n)]


def by_name(files, stem):
    for f in files:
        if f.name.rsplit('.', 1)[0] == stem:
            return f
    return None


# ---- text (UTF-16 little-endian groups of lines, the Item Manager's Items.Groups / SetLine)

def text_groups(d):
    le = lambda o: struct.unpack('<I', d[o:o + 4])[0] if 0 <= o and o + 4 <= len(d) else 0
    at = le(4)
    first, n = le(le(at)), (le(at) - at) // 4
    groups = []
    for g in range(n):
        a, b = le(at + g * 4), le(at + (g + 1) * 4) if g + 1 < n else first
        lines = []
        for i in range((b - a) // 4):
            o = e = le(a + i * 4)
            while e + 1 < len(d) and d[e:e + 2] != b'\0\0':
                e += 2
            lines.append(d[o:e].decode('utf-16-le') if 0 < o < len(d) else '')
        groups.append(lines)
    return groups


def text_write(d, groups):
    at = struct.unpack('<I', d[4:8])[0]
    out = bytearray(d[:at])
    tables = at + len(groups) * 4
    strings = tables + sum(len(g) for g in groups) * 4
    heads, offs, text16, t = [], [], bytearray(), tables
    for g in groups:
        heads.append(t)
        t += len(g) * 4
        for s in g:
            offs.append(strings + len(text16))
            text16 += s.encode('utf-16-le') + b'\0\0'
    for h in heads:
        out += struct.pack('<I', h)
    for o in offs:
        out += struct.pack('<I', o)
    out += text16
    while len(out) % 4:
        out.append(0)
    return out


def text_place(code):
    """The text file, group and line of an item's name (the Item Manager's TextPlace)."""
    c = bytes.fromhex(code)
    if c[0] == 1: return MAKERS[c[3] & 3], c[1] - 1, c[2]
    if c[0] == 2: return 'ItemShieldText_AE.bin', c[3] & 0x3F, c[2]
    if c[0] == 8: return 'ItemShieldText_AE.bin', 2 + c[1], c[2]
    if c[0] in ART_FIRST: return 'ItemAbilityText_AE.bin', ART_FIRST[c[0]] + c[1] - 1, c[2]
    if c[0] == 7: return 'ItemGeneralText_AE.bin', c[1] - 1, c[2]
    if c[0] == 0x0D: return 'ItemGeneralText_AE.bin', 23 + c[1] if c[1] <= 9 else BOARD_NAME_GROUP + c[1] - 10, c[2]
    if c[0] == 9: return 'ItemCostumeText_AE.bin', c[1] - 1, c[2]
    if c[0] == 0x0A: return 'ItemCostumeText_AE.bin', 5 + c[1], c[2]
    g = GENERAL.get(c[0] << 8 | c[1])
    return ('ItemGeneralText_AE.bin', g, c[2]) if g is not None else None


def aoti_text_place(code):
    """The same in the AOTI/PC text, whose ItemGeneralText groups from 23 on are numbered differently (boards from 25 + kind, grinders 45)."""
    c = bytes.fromhex(code)
    if c[0] == 0x0D: return 'ItemGeneralText_AE.bin', 25 + c[1], c[2]
    if c[0] == 0x0B: return 'ItemGeneralText_AE.bin', 21 + c[1], c[2]
    if c[0] == 0x0F: return 'ItemGeneralText_AE.bin', 45, c[2]
    return text_place(code)


# ---- French and German names (added 2026-12-22)
# How the beta picks a language's text (found 2026-12-22): 8226D198 (language 0-9) loads file id 0x24 + language from the name table at
# 82716600 (82716690: ga_Text_J, _AE, _BE, _F, _G, _S, _I, _K, _CS, _CT.nbl) and keeps the language at 828F960C; 8226CF58 (text file 0-15)
# takes that file's inner name from 8274C468 + language x 0x40 (16 names a language: ItemGeneralText_AE.bin, ItemGeneralText_F.bin ...) and
# finds it in the loaded archive. The group and line come from the caller and are the same for every language, so an item's French and
# German names sit at its AE place (text_place, or the staged 'text') in ItemXxx_F.bin / ItemXxx_G.bin. The beta's own F and G files have
# the AE files' groups and line counts (checked on the first copies).
NAME_LANGS = ('F', 'G')
GENERAL_TEXT = 'ItemGeneralText_AE.bin'
AOTI_TEXT = os.path.join(STAGE, 'aoti')      # AOTI 360's ga_Text_F.nbl and ga_Text_G.nbl, unpacked from package.stfs (AE: AOTI/ga_Text_AE.nbl)
PC_DATA = 'E:/Phantasy Star Universe/PSU Clementine/PSU Game Works Here/DATA'
PC_TEXT = {'AE': '87e19534e724ac860eb9b0421c65bae0', 'F': 'decbf5f58389044d6480b717097785a7', 'G': 'b97149a272d0eaa774441d1e36f30aad'}      # md5 of ga_Text_<lang>anbl


def lang_text(lang): return TEXT.replace('_AE.', '_%s.' % lang)
def lang_file(name, lang): return name.replace('_AE.', '_%s.' % lang)


def text_lines(path):
    """{inner file: groups} of a text archive, big-endian or the PC patch's little-endian NMLL (the text inside is little-endian in both)."""
    a = nbl.part(open(path, 'rb').read())
    return {f['name']: text_groups(bytes(a['body'][f['pos']:f['pos'] + f['size']])) for f in a['files']}


def text_at(texts, place, lang='AE'):
    """The line at an AE place (file, group, line) in that language's groups, None past the group's end."""
    g = texts.get(lang_file(place[0], lang), []) if place else []
    return g[place[1]][place[2]] if place and place[1] < len(g) and place[2] < len(g[place[1]]) else None


class FgNames:
    """The French and German names of staged items (added 2026-12-22). In this order: the beta's own F and G lines when its own AE line
    already is the item's name (nothing to write); AOTI 360's, then the PC patch's ga_Text_F/G at the item's AOTI place (aoti_code, else
    the code, through aoti_text_place) when the AE line there is the item's name; the same source's only F/G pair for that exact English
    name in the same text file; else the AE name (counted as a fallback). AOTI 360's item text is the PC patch's, line for line."""
    def __init__(self):
        self.beta = {l: text_lines(original(lang_text(l))) for l in ('AE',) + NAME_LANGS}
        self.src = []
        for label, paths in (('AOTI 360', {'AE': os.path.join(AOTI, TEXT), 'F': os.path.join(AOTI_TEXT, lang_text('F')), 'G': os.path.join(AOTI_TEXT, lang_text('G'))}),
                             ('the PC patch', {l: os.path.join(PC_DATA, h) for l, h in PC_TEXT.items()})):
            if all(os.path.exists(p) for p in paths.values()):
                t = {l: text_lines(p) for l, p in paths.items()}
                index = {}
                for n, gs in t['AE'].items():
                    for g, ls in enumerate(gs):
                        for i, s in enumerate(ls):
                            if s.strip():
                                index.setdefault((n, s.strip()), []).append((n, g, i))
                self.src.append((label, t, index))

    def names(self, it, place):
        """({lang: name}, how) for an item whose AE name goes at place."""
        want = it['name'].strip()
        ok = lambda fg: all(x and x.strip() for x in fg.values())
        if (text_at(self.beta['AE'], place) or '').strip() == want:
            fg = {l: text_at(self.beta[l], place, l) for l in NAME_LANGS}
            if ok(fg):
                return fg, "the beta's own"
        for label, t, index in self.src:
            for code in [c for c in (it.get('aoti_code'), it['code']) if c]:
                ap = aoti_text_place(code)
                if ap and (text_at(t['AE'], ap) or '').strip() == want:
                    fg = {l: text_at(t[l], ap, l) for l in NAME_LANGS}
                    if ok(fg):
                        return fg, label
            pairs = {tuple(text_at(t[l], c, l) for l in NAME_LANGS) for c in index.get((place[0], want), [])}
            if len(pairs) == 1:
                fg = dict(zip(NAME_LANGS, pairs.pop()))
                if ok(fg):
                    return fg, label + ' (by its English name)'
        return {l: it['name'] for l in NAME_LANGS}, 'AE fallback'


# ---- itemCommonInfo

class Common:
    def __init__(self, f, width=1):
        self.f, self.w = f, width

    def entry(self, code):
        f, c = self.f, bytes.fromhex(code)
        r = f.root()
        typ = f.u32(r + 4)
        first, nv = struct.unpack('bb', f.d[typ + (c[0] - 1) * 2:typ + (c[0] - 1) * 2 + 2])
        v = c[3] & 0x3F
        if first < 0 or v >= nv:
            return None
        return f.u32(r) + (first + v) * 0x10

    def groups(self, e):
        f = self.f
        bp, cnt, ng, gs, gc = f.u32(e), f.s16(e + 4), f.s16(e + 6), f.u32(e + 8), f.u32(e + 12)
        return bp, cnt, ng, [f.s16(gs + i * 2) for i in range(ng)], [f.d[gc + i] for i in range(ng)], gs, gc

    def get(self, code):
        """The item's byte, or None when the table doesn't cover it."""
        c = bytes.fromhex(code)
        e = self.entry(code)
        if e is None:
            return None
        bp, cnt, ng, starts, counts, _, _ = self.groups(e)
        g = c[1] - 1
        if g >= ng or c[2] >= counts[g]:
            return None
        if self.w == 1 and starts[g] + c[2] >= cnt:      # added 2026-12-22: 823E0CC8 also refuses starts[group] + number at or past the entry's count (+4)
            return None
        at = bp + (starts[g] + c[2]) * self.w
        return self.f.d[at] if at < len(self.f.d) else None

    def group_bytes(self, code):
        c = bytes.fromhex(code)
        e = self.entry(code)
        if e is None:
            return []
        bp, cnt, ng, starts, counts, _, _ = self.groups(e)
        g = c[1] - 1
        if g >= ng:
            return []
        return [self.f.d[bp + (starts[g] + i) * self.w] for i in range(counts[g])]

    def span(self, e):
        """How far the entry's groups reach into its bytes (added 2026-12-22): 823E0CC8 needs the count (+4) to be at least this."""
        bp, cnt, ng, starts, counts, _, _ = self.groups(e)
        return max([s + n for s, n in zip(starts, counts)] + [0])

    def all_entries(self):
        """(type, variant, entry) for every entry of the type table (added 2026-12-22)."""
        f = self.f
        r = f.root()
        typ = f.u32(r + 4)
        out = []
        for t in range(1, 0x10):
            if typ + t * 2 > len(f.d):
                break
            first, nv = struct.unpack('bb', f.d[typ + (t - 1) * 2:typ + t * 2])
            if first >= 0:
                out += [(t, v, f.u32(r) + (first + v) * 0x10) for v in range(nv)]
        return out

    def repair(self):
        """Every entry's count made to reach its groups (added 2026-12-22). Until then extend padded each group to 4 bytes but grew the count only
        by the numbers it added, so a later group could start past the count and 823E0CC8 refused all its items (e.g. 0A02/0A03, 0804)."""
        fixed = []
        for t, v, e in self.all_entries():
            cnt, sp = self.f.s16(e + 4), self.span(e)
            if sp > cnt:
                self.f.set16(e + 4, sp)
                fixed.append((t, v, cnt, sp))
        return fixed

    def add_groups(self, code):
        """Empty groups up to the code's group (added 2026-12-22; 823E0CC8 checks the group against the entry's group count, +6): the starts (s16)
        and counts (u8) arrays grow by whole words, the new groups start where the entry's bytes end, with count 0; extend then fills one."""
        f, c = self.f, bytes.fromhex(code)
        e = self.entry(code)
        if e is None:
            raise ValueError(code + ': itemCommonInfo has no entry for this type and variant')
        bp, cnt, ng, starts, counts, gs, gc = self.groups(e)
        need = c[1]
        if need <= ng:
            return False
        add = need - ng
        sp = self.span(e)
        for field, size in ((8, up(ng * 2, 4)), (12, up(ng, 4))):      # added 2026-12-25: Sega's file keeps one array for entries whose starts (or counts)
            at = f.u32(e + field)      # are the same ({0} for 0B, 0E and 0F): an entry that grows gets its own copy, in front of the shared one
            if any(f.u32(x + field) == at for _, _, x in self.all_entries() if x != e):
                f.insert(at, bytes(f.d[at:at + size]), keep=(e + field,))
                e = self.entry(code)
        gs, gc = f.u32(e + 8), f.u32(e + 12)
        f.insert(gs + ng * 2, bytes(up(add * 2, 4)))
        e = self.entry(code)
        gs = f.u32(e + 8)
        for i in range(ng, need):
            f.set16(gs + i * 2, sp)
        gc = f.u32(e + 12)
        f.insert(gc + ng, bytes(up(add, 4)))
        e = self.entry(code)
        f.set16(e + 6, need)
        f.set16(e + 4, max(f.s16(e + 4), sp))
        return True

    def set(self, code, value):
        """The item's byte in a group that already covers it (added 2026-12-22)."""
        c = bytes.fromhex(code)
        bp, cnt, ng, starts, counts, _, _ = self.groups(self.entry(code))
        self.f.d[bp + (starts[c[1] - 1] + c[2]) * self.w] = value

    def extend(self, code, values):
        """The group of `code` made long enough for its number; values: {number: byte} for the numbers this adds (others 0xC0, none)."""
        f, c = self.f, bytes.fromhex(code)
        e = self.entry(code)
        if e is None:
            raise ValueError(code + ': itemCommonInfo has no entry for this type and variant')
        bp, cnt, ng, starts, counts, gs, gc = self.groups(e)
        g = c[1] - 1
        if g >= ng:
            raise ValueError(code + ': itemCommonInfo has %d groups for this type; adding a group is not supported' % ng)
        need = c[2] + 1
        if need <= counts[g]:
            return False
        if need > 255:
            raise ValueError(code + ': a group holds at most 255')
        add = need - counts[g]
        pad = up(add, 4) - add
        at = bp + starts[g] + counts[g]
        f.insert(at, bytes(values.get(counts[g] + i, 0xC0) for i in range(add)) + bytes([0xC0] * pad), keep=(e,))
        e = self.entry(code)      # the entries and their arrays sit after the bytes, so they moved
        gs, gc = f.u32(e + 8), f.u32(e + 12)
        f.set16(e + 4, cnt + add)      # the count is the sum of the groups' counts; the padding (to keep what follows on 4) belongs to none
        for i in range(ng):
            if i != g and starts[i] >= starts[g] + counts[g]:
                f.set16(gs + i * 2, starts[i] + add + pad)
        f.d[gc + g] = need
        f.set16(e + 4, max(f.s16(e + 4), self.span(e)))      # added 2026-12-22: the count covers the padding too (823E0CC8 compares start + number with it)
        return True


# ---- param tables

def groups_table(f, group):
    r = f.root()
    return r + (group - 1) * 8


def groups_rows(f, group):
    at = groups_table(f, group)
    return f.u32(at), f.u32(at + 4)


def groups_add(f, group, rows, width):
    """Rows added at the end of a {count, pointer} group (rows: {index: bytes}); every index from the count up to the highest must be there."""
    at = groups_table(f, group)
    n, p = f.u32(at), f.u32(at + 4)
    top = max(rows) + 1
    if top <= n:
        return 0
    missing = [i for i in range(n, top) if i not in rows]
    if missing:
        raise ValueError('%s group %d: rows %s are missing (count is %d)' % (f.name, group, missing, n))
    data = b''.join(rows[i] for i in range(n, top))
    data += bytes(up(len(data), 4) - len(data))
    if p == 0:
        where = f.root()
        f.insert(where, data)
        at = groups_table(f, group)
        f.set32(at + 4, where)
        f.add_ptr(at + 4)
    else:
        f.insert(p + n * width, data, keep=(at + 4,) if n == 0 else ())
        at = groups_table(f, group)
    f.set32(at, top)
    return top - n


def weapon_add(f, maker, idx, row):
    """The Item Manager's AddRow: the row at the end of the maker's group, its byte in the type's map (14 a maker from root + 0x18)."""
    r = f.root()
    if f.u32(r + 8 + maker * 4) and f.d[r + 0x18 + maker * 0xE + idx] != 0xFF:
        return False
    tables = [f.u32(r + 8 + m * 4) for m in range(4)]
    new_group = tables[maker] == 0
    insert_at = r if new_group else min([t for t in tables if t > tables[maker]] + [r])
    count = 0 if new_group else (insert_at - tables[maker]) // 0x40
    if count >= 0xE:
        raise ValueError('%s maker %d: the group is full' % (f.name, maker))
    f.insert(insert_at, row)
    r = f.root()
    f.d[r + 0x18 + maker * 0xE + idx] = count
    if new_group:
        f.set32(r + 8 + maker * 4, insert_at)
        f.add_ptr(r + 8 + maker * 4)
    return True


def weapon_replace(f, maker, idx, was, row):
    """added 2026-12-22 (mags/stage.py class masks): a weapon row already in (the number's byte in the type's map) set to `row`, only while it
    still holds `was` (an earlier apply's row); any other row stays."""
    r = f.root()
    table, k = f.u32(r + 8 + maker * 4), f.d[r + 0x18 + maker * 0xE + idx]
    if not table or k == 0xFF or len(row) != 0x40 or bytes(f.d[table + k * 0x40:table + (k + 1) * 0x40]) != was or was == row:
        return False
    f.d[table + k * 0x40:table + (k + 1) * 0x40] = row
    return True


# ---- class bits and type text for AOTI's classes (added 2026-12-22, 'converting everything to aoti': jobs 10-14, Acrofighter .. Masterforce)
# The beta's 823E24E0 refuses an item whose class mask lacks bit (1 << job): a weapon's row +0x10 / detail +0xC, a line shield's row +0x16 /
# detail +0xE, all read as 16 bits (lhz; 823E2C20 / 823E2E40 copy the whole row). Nearly every beta weapon and shield has 0x03FF (jobs 0-9 = every
# beta class); AOTI's own data has 16-bit masks (the PC patch's shields: 0xFFFF for every class), so a staging file's "class_bits" {"from": "03ff",
# "to": "7fff"} sets every weapon and shield mask that is exactly "from" to "to" in ga_ItemParam.nbl, sheets/item_details.json and
# dev/Imported Items.json. Masks naming fewer classes stay as they are.
def load_class_bits():
    """The staging files' class_bits rules: [(from, to)]."""
    out = []
    for path in sorted(glob.glob(os.path.join(STAGE, '*.json'))):
        try:
            s = json.load(open(path, encoding='utf-8'))
        except ValueError:
            continue
        cb = s.get('class_bits') if isinstance(s, dict) else None
        if cb:
            out.append((int(cb['from'], 16), int(cb['to'], 16)))
    return out


def class_bits_param(param, rules):
    """Weapon rows (+0x10) and line shield rows (+0x16) of ga_ItemParam whose mask is a rule's 'from': set to its 'to'. Returns the count."""
    n = 0
    for f in param:
        if f.name.startswith('itemWeaponParam_'):
            r = f.root()
            for m in range(4):
                table = f.u32(r + 8 + m * 4)
                ks = {f.d[r + 0x18 + m * 0xE + i] for i in range(0xE)} - {0xFF}
                for k in sorted(ks) if table else []:
                    at = table + k * 0x40 + 0x10
                    for a, b in rules:
                        if f.u16(at) == a:
                            f.set16(at, b); n += 1
        elif f.name.startswith('itemShieldParam_'):
            r = f.root()
            count, table = f.u32(r), f.u32(r + 4)
            for i in range(count):
                at = table + i * 0x18 + 0x16
                for a, b in rules:
                    if at + 2 <= len(f.d) and f.u16(at) == a:
                        f.set16(at, b); n += 1
    return n


def class_bits_detail(code, detail, rules):
    """An item's 0A0A detail hex with its class mask (weapon +0xC, line shield +0xE, little-endian) set by the rules."""
    at = {'01': 0xC, '02': 0xE}.get(code[:2].lower())
    if at is None or not detail or len(detail) < (at + 2) * 2:
        return detail
    d = bytearray.fromhex(detail)
    for a, b in rules:
        if struct.unpack('<H', d[at:at + 2])[0] == a:
            d[at:at + 2] = struct.pack('<H', b)
    return d.hex()


def class_bits_sheets(rules):
    """sheets/item_details.json and dev/Imported Items.json: the same rules on every row's detail. Returns the rows changed."""
    n = 0
    path = os.path.join(SHEETS, 'item_details.json')
    s = json.load(open(path, encoding='utf-8'))
    for r in s['rows']:
        d = class_bits_detail(r['item'], r.get('detail'), rules)
        if d != r.get('detail'):
            r['detail'] = d; n += 1
    if n:
        with open(path, 'w', encoding='utf-8', newline='\n') as f:
            json.dump(s, f, indent=1, ensure_ascii=False)
            f.write('\n')
    path = os.path.join(DEV, 'Imported Items.json')
    rows, m = read_json(path, []), 0
    for r in rows:
        d = class_bits_detail(r['item'], r.get('detail'), rules)
        if d != r.get('detail'):
            r['detail'] = d; m += 1
    if m:
        with open(path, 'w', encoding='utf-8', newline='\n') as f:
            f.write('[\n' + ',\n'.join('  ' + json.dumps(r, ensure_ascii=False, separators=(',', ':')) for r in rows) + '\n]\n')
    return n + m


def load_text_lines():
    """The staging files' text_lines: lines of a text archive's inner files that are no item's name (the type names and descriptions in
    PlayerText_AE/F/G.bin). Each {"lang": AE/F/G, "file", "group", "line", "was", "text"}: written while the line is "was" (null: one past the
    group's end, so the group grows by it), kept when it already is "text"."""
    out = []
    for path in sorted(glob.glob(os.path.join(STAGE, '*.json'))):
        try:
            s = json.load(open(path, encoding='utf-8'))
        except ValueError:
            continue
        out += [dict(t, _file=os.path.basename(path)) for t in (s.get('text_lines', []) if isinstance(s, dict) else [])]
    return out


def text_lines_apply(files_by_lang, lines, report, skipped):
    """files_by_lang {AE/F/G: [File]}: writes the staged lines in order. Returns nothing; the files' bytes change in place."""
    for lang in sorted({t['lang'] for t in lines}):
        fs = {f.name: f for f in files_by_lang.get(lang, [])}
        for name in sorted({t['file'] for t in lines if t['lang'] == lang}):
            f = fs.get(name)
            if f is None:
                skipped.append('text_lines: no %s in ga_Text_%s.nbl' % (name, lang)); continue
            g, wrote = text_groups(bytes(f.d)), 0
            for t in sorted((t for t in lines if t['lang'] == lang and t['file'] == name), key=lambda t: (t['group'], t['line'])):
                grp = g[t['group']] if t['group'] < len(g) else None
                have = grp[t['line']] if grp is not None and t['line'] < len(grp) else None
                if have == t['text']:
                    continue
                if grp is not None and ((t['was'] is None and t['line'] == len(grp)) or (t['was'] is not None and have == t['was'])):
                    if t['was'] is None:
                        grp.append(t['text'])
                    else:
                        grp[t['line']] = t['text']
                    wrote += 1
                else:
                    skipped.append('text_lines: %s %s group %d line %d is %r, not %r (kept)' % (lang, name, t['group'], t['line'], have, t['was']))
            if wrote:
                f.d = text_write(bytes(f.d), g)
                f.d[0:4] = struct.pack('<I', len(f.d))      # the file's +0 is its size (PlayerText_AE.bin's first copy: 0x19EE, its length)
                report.append('text_lines: %s %s, %d line(s) written' % (lang, name, wrote))


# ---- AOTI's values on the beta's own items (added 2026-12-22, 'converting everything to aoti': ~/psu-work/items/aoti_values.json, made by
# ~/psu-work/items/aoti_values/stage.py). A staging file's "beta_values" entries each change one value of an item the beta already has, and
# only while it still holds the entry's "was" (the first copy's value; a turned-round file, stage.py --undo, puts the first copies back):
#   {"what": "row", "file", "layout": "weapon"|"groups", "group", "index", "row", "was", "mask_at"}  a ga_ItemParam row (mask_at: its class
#       mask, compared and written through the class_bits rules, which may have set it 03ff -> 7fff)
#   {"what": "common", "code", "value", "was"}   itemCommonInfo byte     {"what": "price", "code", "price", "was"}   item00ValueData price
#   {"what": "sheet", "code", "sheet", "id", "set": {..}, "was": {..}}   the server's copy: a row of sheets/<sheet> by id (detail through class_bits)
#   {"what": "recipe", "code", "kind", "output", "materials": [4], "was": {"output", "materials"}}   a board's Output and Material1-4 rows of
#       xf_BoardParam.nbl (added 2026-12-22; its Param row stays), then tools/synthesis.py makes sheets/synthesis.json from the file again
def load_beta_values():
    """The staging files' beta_values entries."""
    out = []
    for path in sorted(glob.glob(os.path.join(STAGE, '*.json'))):
        try:
            s = json.load(open(path, encoding='utf-8'))
        except ValueError:
            continue
        out += [dict(e, _file=os.path.basename(path)) for e in (s.get('beta_values', []) if isinstance(s, dict) else [])]
    return materials_mended(out)


def class_bits_row(row, at, rules):
    """A row with its class mask (big-endian u16 at `at`) set by the class_bits rules."""
    if at is None:
        return row
    r = bytearray(row)
    for a, b in rules:
        if struct.unpack('>H', bytes(r[at:at + 2]))[0] == a:
            r[at:at + 2] = struct.pack('>H', b)
    return bytes(r)


def beta_row_at(f, e):
    """Where a beta_values row sits in its file (None: no such row)."""
    if e['layout'] == 'weapon':
        r = f.root()
        table, k = f.u32(r + 8 + e['group'] * 4), f.d[r + 0x18 + e['group'] * 0xE + e['index']]
        return None if not table or k == 0xFF else table + k * 0x40
    n, p = groups_rows(f, e['group'])
    return p + e['index'] * (len(e['row']) // 2) if e['index'] < n else None


def value_at(f, code):
    """Where the item's price sits in item00ValueData (None: no row)."""
    slot, key = value_slot(f, code)
    n, at = f.u16(slot), f.u32(slot + 4)
    return next((at + i * 8 + 4 for i in range(n) if f.u32(at + i * 8) == key), None)


def beta_value_now(param, common, values, e):
    """A beta_values entry's value as the files hold it now, in the entry's own form (row hex, byte, price); None when absent."""
    if e['what'] == 'row':
        f = by_name(param, e['file'].rsplit('.', 1)[0])
        at = beta_row_at(f, e) if f is not None else None
        return None if at is None else bytes(f.d[at:at + len(e['row']) // 2]).hex()
    if e['what'] == 'common':
        return common.get(e['code'])
    if e['what'] == 'price':
        at = value_at(values, e['code'])
        return None if at is None else values.u32(at)
    return None


def beta_value_state(e, now, rules):
    """'in' (the staged value), 'was' (still the old one) or 'other'."""
    if e['what'] == 'row':
        m = e.get('mask_at')
        if now in (e['row'], class_bits_row(bytes.fromhex(e['row']), m, rules).hex()):
            return 'in'
        return 'was' if now in (e['was'], class_bits_row(bytes.fromhex(e['was']), m, rules).hex()) else 'other'
    want = e['value'] if e['what'] == 'common' else e['price']
    return 'in' if now == want else 'was' if now == e['was'] else 'other'


def beta_values_apply(param, common, values, entries, rules, report, skipped):
    """The row, common and price entries, each written only while the file holds its 'was'."""
    n = 0
    for e in entries:
        if e['what'] not in ('row', 'common', 'price'):
            continue
        now = beta_value_now(param, common, values, e)
        state = beta_value_state(e, now, rules)
        if state == 'in':
            continue
        if state == 'other':
            skipped.append('beta_values %s %s %s: holds %s, not its staged was (kept)' % (e['code'], e.get('name', ''), e['what'], now))
            continue
        if e['what'] == 'row':
            f = by_name(param, e['file'].rsplit('.', 1)[0])
            at, row = beta_row_at(f, e), bytes.fromhex(e['row'])
            if now != e['was']:      # the mask already set by class_bits: the new row the same way
                row = class_bits_row(row, e.get('mask_at'), rules)
            f.d[at:at + len(row)] = row
        elif e['what'] == 'common':
            common.set(e['code'], e['value'])
        else:
            values.set32(value_at(values, e['code']), e['price'])
        n += 1
    if n:
        report.append('beta_values: %d value(s) of the beta\'s own items written (rows, itemCommonInfo, prices)' % n)


def beta_recipe_now(boards, e):
    """added 2026-12-22: a beta_values recipe's board as xf_BoardParam.nbl holds it now ({output, materials}); None when it has no row."""
    if by_name(boards, e['kind'] + 'Param') is None:
        return None
    i = board_rows(boards, e['kind']).get(e['code'])
    if i is None:
        return None
    o, m = board_recipe(boards, e['kind'], i)
    return {'output': o.hex(), 'materials': [x.hex() for x in m]}


def beta_recipe_state(e, now):
    """added 2026-12-22: 'in', 'was', 'first' (2026-12-26: AOTI's first material with the beta's other three, as written before board_write was mended) or 'other'."""
    if now == {'output': e['output'], 'materials': e['materials']}:
        return 'in'
    if now and now['output'] == e['output'] and now['materials'] == e['materials'][:1] + e['was']['materials'][1:]:
        return 'first'
    return 'was' if now == e['was'] else 'other'


def beta_values_recipes(boards, entries, report, skipped):
    """added 2026-12-22: the recipe entries, each written only while the board's Output and Material rows are its 'was'."""
    n = 0
    for e in entries:
        if e['what'] != 'recipe':
            continue
        now = beta_recipe_now(boards, e)
        state = beta_recipe_state(e, now)
        if state in ('in', 'first'):      # 'first' stays: tools/aoti_boards.py --own gives those the other three
            continue
        if state == 'other':
            skipped.append('beta_values %s %s recipe: %s (kept)' % (e['code'], e.get('name', ''), 'no row' if now is None else 'not its staged was'))
            continue
        i = board_rows(boards, e['kind'])[e['code']]
        param = bytes(by_name(boards, e['kind'] + 'Param').d[0x14 + i * 5:0x19 + i * 5])
        board_write(boards, e['kind'], i, param, bytes.fromhex(e['output']), [bytes.fromhex(x) for x in e['materials']])
        n += 1
    if n:
        report.append('beta_values: %d board recipe(s) of the beta\'s own boards written' % n)


def synthesis_sheet():
    """added 2026-12-22: sheets/synthesis.json made again from xf_BoardParam.nbl (tools/synthesis.py), after the file changed."""
    r = subprocess.run([sys.executable, '-I', '-X', 'utf8', os.path.join(HERE, 'synthesis.py'), os.path.join(DATA, BOARD),
                        os.path.join(DEV, 'Imported Items.json')], cwd=ROOT, capture_output=True, text=True)
    print('synthesis.json: ' + (r.stdout.strip().splitlines() or ['?'])[-1] if r.returncode == 0 else
          'synthesis.json NOT made again (tools/synthesis.py failed: %s)' % ((r.stdout + r.stderr).strip().splitlines() or ['?'])[-1])


def beta_values_sheets(entries, rules, sheets=SHEETS, write=True):
    """The sheet entries: each row (by id) set while its fields hold 'was' (the detail through class_bits). Returns (written, [not written])."""
    by, n, skip = {}, 0, []
    for e in entries:
        if e['what'] == 'sheet':
            by.setdefault(e['sheet'], []).append(e)
    for name, es in sorted(by.items()):
        path = os.path.join(sheets, name)
        s = json.load(open(path, encoding='utf-8'))
        rows, dirty = {r.get('id'): r for r in s['rows']}, False
        for e in es:
            norm = lambda d: {k: (class_bits_detail(e['code'], v, rules) if k == 'detail' else v) for k, v in d.items()}
            r = rows.get(e['id'])
            have = norm({k: r.get(k) for k in e['set']}) if r is not None else None
            if have == norm(e['set']):
                continue
            if have != norm(e['was']):
                skip.append('beta_values %s / %s: %s, not its staged was (kept)' % (name, e['id'], 'no such row' if r is None else have))
                continue
            r.update(norm(e['set']))
            n, dirty = n + 1, True
        if dirty and write:
            with open(path, 'w', encoding='utf-8', newline='\n') as f:
                json.dump(s, f, indent=1, ensure_ascii=False)
                f.write('\n')
    return n, skip


def skill_kind_add(f, kind, rows, pairs):
    """added 2026-12-22 (tools/aoti_arts.py): an itemSkillParam kind the beta has no rows for (root {tiers, ptr pairs, ptr kind[7]}, 823E01B0): its tier
    rows before the root and the kind's pointer; bytes 0x18-0x1A of each row name the pairs (pairs: per tier three 4-byte hex values) by value,
    found in the file's pair table or added at its end."""
    r = f.root()
    if f.u32(r + 8 + kind * 4):
        return False
    rows = bytearray(rows)
    table = f.u32(r + 4)
    for t, vals in enumerate(pairs):
        for k, v in enumerate(vals):
            r = f.root()
            kinds = [f.u32(r + 8 + i * 4) for i in range(7)]
            end = min([x for x in kinds if x > table] + [r])
            have = [bytes(f.d[table + i * 4:table + i * 4 + 4]).hex() for i in range((end - table) // 4)]
            if v not in have:
                f.insert(end, bytes.fromhex(v))
                have.append(v)
            rows[t * 0x24 + 0x18 + k] = have.index(v)
    at = f.root()
    f.insert(at, bytes(rows) + bytes(up(len(rows), 4) - len(rows)))
    r = f.root()
    f.set32(r + 8 + kind * 4, at)
    f.add_ptr(r + 8 + kind * 4)
    return True


def skill_effect_add(f, kind, events, value, count, was=None, was_count=None):
    """added 2026-12-22 (tools/aoti_arts.py): an itemSkillEffect kind the beta has no events for (root {value[7], ptr events[7], u8 count[7]}, 821D3038):
    the 0x1E-byte events before the root, the kind's value, pointer and count.
    was / was_count (added 2026-12-22, game patch arts-parts6-*): a kind that holds exactly these was_count events with this value gets the
    staged events instead (the file grows by the difference, after the kind's old events)."""
    r = f.root()
    p = f.u32(r + 0x1C + kind * 4)
    if p and was is not None and count > was_count and f.d[r + 0x38 + kind] == was_count and f.u32(r + kind * 4) == value \
            and bytes(f.d[p:p + len(was)]) == was and len(events) == count * 0x1E and (len(events) - len(was)) % 4 == 0:
        f.insert(p + len(was), bytes(len(events) - len(was)))
        r = f.root()
        p = f.u32(r + 0x1C + kind * 4)
        f.d[p:p + len(events)] = events
        f.d[r + 0x38 + kind] = count
        return True
    if p:
        return False
    at = r
    f.insert(at, events + bytes(up(len(events), 4) - len(events)))
    r = f.root()
    f.set32(r + kind * 4, value)
    f.set32(r + 0x1C + kind * 4, at)
    f.add_ptr(r + 0x1C + kind * 4)
    f.d[r + 0x38 + kind] = count
    return True


def tech_list_set(f, index, row, table_rows=None):
    """added 2026-12-22 (tools/aoti_arts.py): itemTechList's skill row (family + 2) x 10 + kind (root {ptr technics, ptr skills}, 821DA438), only while empty.
    table_rows (added 2026-12-22, the whip and slicer arts): a row past the skills table (the beta's 140, just before the root) grows it to that many
    rows of 0xFFFFFFFF first (game patch arts-tech-families lets the client read them)."""
    r = f.root()
    n = (r - f.u32(r + 4)) // 4 if f.u32(r) < f.u32(r + 4) < r else None
    if n is not None and index >= n:
        if not table_rows or index >= table_rows:
            raise ValueError('%s row %d: past the skills table\'s %d rows' % (f.name, index, n))
        f.insert(r, b'\xff' * 4 * (table_rows - n))
    at = f.u32(f.root() + 4) + index * 4
    now = bytes(f.d[at:at + 4])
    if now == row:
        return False
    if now != b'\xff' * 4:
        raise ValueError('%s row %d holds %s (kept)' % (f.name, index, now.hex()))
    f.d[at:at + 4] = row
    return True


def aoti_groups_row(f, group, number, width):
    """A row of an AOTI/PC {rows, map, u16 numbers, u16 rows} table (12 bytes a group; map 0 = row = number; map byte 0xFF = no row)."""
    at = f.root() + (group - 1) * 0xC
    rows, mp, a, b = f.u32(at), f.u32(at + 4), f.u16(at + 8), f.u16(at + 10)
    if mp:
        if number >= a or f.d[mp + number] == 0xFF:
            return None
        number = f.d[mp + number]
    elif number >= b:
        return None
    return bytes(f.d[rows + number * width:rows + (number + 1) * width])


# ---- item00ValueData

def value_file(afs_bytes):
    ents, names = read_afs(afs_bytes)
    nm = afs_names(names, len(ents))
    i = nm.index('item00ValueData.nbl')
    o, s = ents[i]
    a = nbl.part(afs_bytes[o:o + s])
    f = a['files'][0]
    d = bytearray(a['body'][f['pos']:f['pos'] + f['size']])
    e = '>' if a['be'] else '<'
    ps = []
    for p in a['ptrs']:
        if f['pos'] <= p < f['pos'] + f['size']:
            at = p - f['pos']
            v = struct.unpack(e + 'I', d[at:at + 4])[0] - f['pos']
            d[at:at + 4] = struct.pack('>I', v & 0xFFFFFFFF) if a['be'] else struct.pack('<I', v & 0xFFFFFFFF)
            ps.append(at)
    return i, File(f['name'], d, ps) if a['be'] else None


def value_slot(f, code):
    c = bytes.fromhex(code)
    r = f.root()
    count, table = f.u32(r + (c[0] - 1) * 8), f.u32(r + (c[0] - 1) * 8 + 4)
    v = c[3] & 0x3F
    if v >= count:
        v = 0
    return table + v * 8, int(code[:6], 16) << 8 | v


def value_get(f, code):
    """(price, sell rate) as 823E1218 / 823E1148 find them; price 0 when there is no row."""
    slot, key = value_slot(f, code)
    n, rate, at = f.u16(slot), f.u16(slot + 2), f.u32(slot + 4)
    for i in range(n):
        if f.u32(at + i * 8) == key:
            return f.u32(at + i * 8 + 4), rate
    return 0, rate


def value_put(f, code, price):
    slot, key = value_slot(f, code)
    n, at = f.u16(slot), f.u32(slot + 4)
    keys = [f.u32(at + i * 8) for i in range(n)]
    if key in keys:
        return False
    i = sum(1 for k in keys if k < key)
    f.insert(at + i * 8, struct.pack('>II', key, price), keep=(slot + 4,) if i == 0 else ())
    slot, _ = value_slot(f, code)      # the variant tables sit after the lists, so they moved
    f.set16(slot, n + 1)
    return True


def sell_of(rate, price):
    """What a shop pays (823E16C8, as tools/aoti_shop_items.py works it out)."""
    v = (rate * price) & 0xFFFFFFFF
    v = v - (1 << 32) if v >= 1 << 31 else v
    s = int(struct.unpack('f', struct.pack('f', float(v)))[0] * struct.unpack('f', struct.pack('f', 0.0001))[0])
    return max(abs(s), 1)


# ---- explanations

def explain_slot(xi, n_entries, code):
    """(entry, entries in the text group) of an item's explanation in xf_ItemExplaneTex_AE.afs, by itemExplaneIndex.ynr (root: 8 lists of
    u16 firsts, one a text file, EXPLAIN_LISTS); None when the index has no such group."""
    place = text_place(code)
    if not place:
        return None
    r = xi.root()
    lists = [xi.u32(r + i * 4) for i in range(8)]
    k = EXPLAIN_LISTS.index(place[0])
    end = min([x for x in lists if x > lists[k]] + [r])
    firsts = [xi.u16(lists[k] + j * 2) for j in range((end - lists[k]) // 2)]
    firsts = [x for x in firsts if x or k == 0]
    if place[1] >= len(firsts):
        return None
    return firsts[place[1]] + place[2], explain_size(xi, lists, n_entries, firsts[place[1]])


def explain_size(xi, lists, n_entries, first):
    """A group's entries: up to the next higher first of any list (tools/item_explain.py moves groups to the end of the archive, added
    2026-12-22), or the archive's end."""
    r = xi.root()
    ends = sorted(lists) + [r]
    allf = set()
    for k in range(8):
        e = min(x for x in ends if x > lists[k])
        allf |= {xi.u16(lists[k] + j * 2) for j in range((e - lists[k]) // 2)}
    end = min([x for x in allf if x > first] + [n_entries])
    o, n0 = explain_orig()      # added 2026-12-22: a group still at its original first ends where the beta's own index ends it (the
    if first < n0 and first in o:      # group before a moved one used to take in the moved group's old place: 01050C00 read GRM group 5's text)
        oe = min([x for x in o if x > first] + [n0])
        if oe < n0:      # the original last block grows in place
            end = min(end, oe)
    return end - first


_EXPLAIN_ORIG = []


def explain_orig():
    """(every first of the beta's own itemExplaneIndex, its entry count): the first-copy backups (added 2026-12-22), for explain_size."""
    if not _EXPLAIN_ORIG:
        xi = by_name(read_nbl(original(PARAM)), 'itemExplaneIndex')
        r = xi.root()
        lists = [xi.u32(r + i * 4) for i in range(8)]
        ends = sorted(lists) + [r]
        allf = set()
        for k in range(8):
            e = min(x for x in ends if x > lists[k])
            allf |= {xi.u16(lists[k] + j * 2) for j in range((e - lists[k]) // 2)}
        _EXPLAIN_ORIG.append((allf, len(read_afs(open(original(EXPLAIN), 'rb').read())[0])))
    return _EXPLAIN_ORIG[0]


def utf16_until_nul(b):
    """UTF-16LE text up to its first aligned 00 00 (added 2026-12-22: split(b'\\0\\0') cut an ASCII text's last letter, so apply
    rewrote every staged explanation each run)."""
    e = 0
    while e + 1 < len(b) and b[e:e + 2] != b'\0\0':
        e += 2
    return bytes(b[:e])


def explain_of(it, lang):
    """The staged explanation for one language (added 2026-12-22): 'explain' is either a string (English: xf_ItemExplaneTex_AE.afs only;
    F and G keep their text, the PC patch's that tools/item_explain.py puts in) or {"AE": ..., "F": ..., "G": ...} (each one given goes into
    its own archive)."""
    x = it.get('explain')
    if isinstance(x, dict):
        return x.get(lang) or ''
    return (x or '') if lang == 'AE' else ''


def explain_text(afs_bytes, entry):
    ents, _ = read_afs(afs_bytes)
    if entry >= len(ents):
        return None
    o, s = ents[entry]
    a = nbl.part(afs_bytes[o:o + s])
    f = a['files'][0]
    body = a['body'][f['pos']:f['pos'] + f['size']]
    t = bytes(body[0x10:])
    e = 0
    while e + 1 < len(t) and t[e:e + 2] != b'\0\0':
        e += 2
    return t[:e].decode('utf-16-le', 'replace')


# ---- boards

BOARD_CAP = 128      # every <Kind>Param / Output / MaterialN file is made for 128 rows; 823EB8A0 gives up past 0x80
# added 2026-12-22: board kinds 10-12 (AOTI 360's second weapon tables), read by the client through the boards- rows of sheets/game_patch.json
# (the synthesis table object made 0x130 bytes for 12 kinds; their names in ItemGeneralText groups 38-40, no explanation)
NEW_KINDS = {10: 'WpnKnock2', 11: 'WpnShoot2', 12: 'WpnTech2'}
BOARD_NAME_GROUP = 38
BOARD_PARTS = (('Param', 5), ('Output', 0xA4), ('Material1', 0x44), ('Material2', 0x44), ('Material3', 0x44), ('Material4', 0x44))


def board_tables_add(files, kind):
    """A new kind's six tables with no rows (added 2026-12-22): each a copy of the beta's WpnKnock table of that part (same header and size),
    its rows zero, Param's count 0 and its kind (+0x12) the new kind. False when the kind's tables are there already."""
    if by_name(files, kind + 'Param') is not None:
        return False
    k = [n for n, v in NEW_KINDS.items() if v == kind][0]
    for part, w in BOARD_PARTS:
        src = by_name(files, 'WpnKnock' + part)
        d = bytearray(src.d[:0x14]) + bytes(len(src.d) - 0x14)
        if part == 'Param':
            d[0x10:0x14] = struct.pack('>HH', 0, k)
        files.append(File(kind + part + '.ynr', d, []))
    return True


def board_room(files, kind):
    """How many rows the kind's tables hold (added 2026-12-22), at most BOARD_CAP."""
    return min([BOARD_CAP] + [(len(by_name(files, kind + part).d) - 0x14) // w for part, w in BOARD_PARTS])


def board_param_room(f, groups=12):
    """itemBoardParam's root made to hold `groups` {count, pointer} entries (added 2026-12-22): 823E3180 reads root + (kind - 1) * 8 with
    no check, and the beta's file ends 0x5C past its root (room for 11)."""
    need = f.root() + groups * 8
    if len(f.d) >= need:
        return 0
    add = need - len(f.d)
    f.d += bytes(add)
    return add


def board_rows(files, kind):
    f = by_name(files, kind + 'Param')
    n = f.u16(0x10)
    return {bytes(f.d[0x14 + i * 5:0x18 + i * 5]).hex(): i for i in range(n)}


def board_recipe(files, kind, i):
    """A board's Output row and its four Material rows. Every <Kind>MaterialN.ynr holds the tables of all four materials; its root says which is its
    own (mended 2026-12-26: until then the first table was read, and written, in each of the four files)."""
    f = by_name(files, kind + 'Output')
    at = f.root() + 4 + i * 0xA4
    o, m = bytes(f.d[at:at + 0xA4]), []
    for k in range(1, 5):
        f = by_name(files, kind + 'Material%d' % k)
        at = f.root() + 4 + i * 0x44
        m.append(bytes(f.d[at:at + 0x44]))
    return o, m


def board_empty(files, kind, i):
    p = by_name(files, kind + 'Param').d[0x14 + i * 5 + 4]
    o, m = board_recipe(files, kind, i)
    return p == 0x63 and all(o[4 + k * 0x14:8 + k * 0x14] == b'\0\0\0\0' for k in range(8))


def board_write(files, kind, i, param, output, materials):
    if i >= BOARD_CAP:
        raise ValueError('%s: row %d is past the table' % (kind, i))
    for stem, w, data in [('Param', 5, param), ('Output', 0xA4, output)] + [('Material%d' % (k + 1), 0x44, m) for k, m in enumerate(materials)]:
        f = by_name(files, kind + stem)
        at = f.root() + 4 + i * w
        if len(data) != w or at + w > len(f.d):
            raise ValueError('%s%s: row %d is past the table' % (kind, stem, i))
        f.d[at:at + w] = data
        if stem != 'Param' and f.u32(f.root()) <= i:      # how many rows the table has (Param has its own count, 16 bits)
            f.set32(f.root(), i + 1)
    f = by_name(files, kind + 'Param')
    if i >= f.u16(0x10):
        f.set16(0x10, i + 1)


def materials_mended(entries):
    """added 2026-12-26: the staging files written before today hold a board's first material four times (board_recipe above). Those get the real four, read
    again from the file they came from: AOTI's, and for a beta_values recipe's `was` the beta's own."""
    files = {}

    def real(name, kind, code):
        if name not in files:
            files[name] = read_nbl(name)
        i = board_rows(files[name], kind).get(code)
        return None if i is None else [m.hex() for m in board_recipe(files[name], kind, i)[1]]
    for e in entries:
        b, code = e.get('board') or (e if e.get('what') == 'recipe' else None), e['code'] if 'code' in e else ''
        if not b:
            continue
        for d, name in [(b, os.path.join(AOTI, BOARD))] + ([(b['was'], original(BOARD))] if b.get('was') else []):
            if len(set(d['materials'])) == 1:
                d['materials'] = real(name, b['kind'], code) or d['materials']
    return entries


def output_entries(output):
    """An Output row's 8 products: (code, rate, ElementTbl row (823EC410 -> 823EBF70), FailureTbl row), each 0x14 from +4."""
    return [(output[4 + k * 0x14:8 + k * 0x14].hex(), output[0xC + k * 0x14], struct.unpack('>I', output[0x10 + k * 0x14:0x14 + k * 0x14])[0],
             struct.unpack('>I', output[0x14 + k * 0x14:0x18 + k * 0x14])[0]) for k in range(8)]


def table_count(files, stem):
    f = by_name(files, stem)
    return struct.unpack('>I', f.d[0x10:0x14])[0] if f else 0


def failure_map(beta, aoti):
    """AOTI FailureTbl rows -> the beta's. Rows 0-12 are the same in both (the AOTI's give a few more items); the AOTI added rows 13 up
    (materials back on a failure), which the beta's table (13 rows) doesn't have: those take the row the beta's own boards use where the
    AOTI's same boards use that row (most often), else the row the beta's boards of that kind use most."""
    joint, kind_mode = {}, {}
    n = table_count(beta, 'FailureTbl')
    for k in KINDS:
        br = board_rows(beta, k)
        try:
            ar = board_rows(aoti, k)
        except (AttributeError, TypeError):
            ar = {}
        for c, i in br.items():
            if board_empty(beta, k, i):
                continue
            eb = output_entries(board_recipe(beta, k, i)[0])
            for e in eb:
                if e[0] != '00000000':
                    kind_mode.setdefault(k, {}).setdefault(e[3], 0)
                    kind_mode[k][e[3]] += 1
            if c in ar:
                for x, y in zip(eb, output_entries(board_recipe(aoti, k, ar[c])[0])):
                    if x[0] != '00000000':
                        joint.setdefault(y[3], {}).setdefault(x[3], 0)
                        joint[y[3]][x[3]] += 1

    def to_beta(kind, v):
        if v < n:
            return v, None
        if v in joint:
            return max(joint[v], key=lambda b: joint[v][b]), 'the beta row its other boards use for AOTI row %d' % v
        m = kind_mode.get(kind, {1: 1})
        return max(m, key=lambda b: m[b]), 'the row the beta\'s %s boards use most (AOTI row %d is not in the beta)' % (kind, v)
    return to_beta, n


def recipe_items(output, materials):
    prods = [output[4 + k * 0x14:8 + k * 0x14].hex() for k in range(8)]
    mats = [m[4 + j * 8:8 + j * 8].hex() for m in materials for j in range(8)]
    return [c for c in prods + mats if c != '00000000']


# ---- staging: materials (07), units (08) and boards (0D) from the AOTI 360 add-on

def pc_only():
    out = []
    for line in open(PC_ONLY, encoding='utf-8'):
        cat, n, *items = line.split()
        for it in items:
            c, p = it.split(':')
            out.append((cat, c, int(p)))
    return out


def fitted(beta_bytes, aoti_bytes):
    """A byte map from the AOTI's commonInfo scale to the beta's, fitted on the numbers both have (the same in most groups; the AOTI moved a
    few, e.g. 0709: beta 0 2 4, AOTI 1 4 7). None: no numbers in common."""
    pairs = [(a, b) for a, b in zip(aoti_bytes, beta_bytes) if a != 0xFF and b != 0xC0]
    if not pairs:
        return None
    if all(a == b for a, b in pairs):
        return lambda a: a
    n = len(pairs)
    ma, mb = sum(a for a, _ in pairs) / n, sum(b for _, b in pairs) / n
    va = sum((a - ma) ** 2 for a, _ in pairs)
    k = sum((a - ma) * (b - mb) for a, b in pairs) / va if va else 0
    return lambda a: int(round(mb + k * (a - ma)))


def original(name):
    """The beta's own copy of a game file (the first-copy backup once this tool or the Item Manager has written it)."""
    b = os.path.join(DATA, BACKUP, name)
    return b if os.path.exists(b) else os.path.join(DATA, name)


def stage():
    bparam, aparam = read_nbl(original(PARAM)), read_nbl(os.path.join(AOTI, PARAM))
    btext = {f.name: text_groups(bytes(f.d)) for f in read_nbl(original(TEXT))}
    atext = {f.name: text_groups(bytes(f.d)) for f in read_nbl(os.path.join(AOTI, TEXT))}
    bcommon, acommon = Common(by_name(bparam, 'itemCommonInfo')), Common(by_name(aparam, 'itemCommonInfo'), 2)
    _, avalues = value_file(open(os.path.join(AOTI, SHOP), 'rb').read())
    bboard, aboard = read_nbl(original(BOARD)), read_nbl(os.path.join(AOTI, BOARD))
    aunits, abparam = by_name(aparam, 'itemLineUnitParam'), by_name(aparam, 'itemBoardParam')
    bunits, bbparam = by_name(bparam, 'itemLineUnitParam'), by_name(bparam, 'itemBoardParam')
    items, extra, left = [], [], []
    to_beta, _ = failure_map(bboard, aboard)
    # itemBoardParam (823E3180: byte 0 -> the item's +0x14, byte 1 -> +0x15): the AOTI's weapon boards have byte 1 = 4 where the beta's
    # have 5 for every one, so a new board takes the beta's byte 1 for its group; numbers that are no item take the beta's filler row
    board_b1, board_fill = {}, {}
    for g in range(1, 10):
        n, ptr = groups_rows(bbparam, g)
        real, fill = {}, {}
        for i in range(n):
            r = bytes(bbparam.d[ptr + i * 2:ptr + i * 2 + 2])
            d = real if bcommon.get('0d%02x%02x00' % (g, i)) not in (None, 0xC0) else fill
            d[r] = d.get(r, 0) + 1
        if real:
            b1 = {}
            for r, k in real.items():
                b1[r[1]] = b1.get(r[1], 0) + k
            board_b1[g] = max(b1, key=lambda x: b1[x])
        if fill:
            board_fill[g] = max(fill, key=lambda x: fill[x])

    def unit_row(g, r):
        """An AOTI unit row the beta's way: the AOTI repeats the u16 at +4 at +6 where every beta row of the group has 0 there."""
        n, ptr = groups_rows(bunits, g)
        wd = 0x10 if g == 2 else 0xC
        r = bytearray(r)
        if all(bunits.d[ptr + i * wd + 6:ptr + i * wd + 8] == b'\0\0' for i in range(n)) and r[6:8] == r[4:6]:
            r[6:8] = b'\0\0'
        return bytes(r)

    def board_row(g, i, own):
        r = aoti_groups_row(abparam, g, i, 2)
        if not own or r is None:
            return board_fill.get(g, bytes(2))
        return bytes([r[0], board_b1.get(g, r[1])])

    def line(texts, place):
        if not place:
            return ''
        g = texts.get(place[0], [])
        return g[place[1]][place[2]] if place[1] < len(g) and place[2] < len(g[place[1]]) else ''

    def common_of(code):
        a = acommon.get(code)
        fit = fitted(bcommon.group_bytes(code), acommon.group_bytes(code))
        if a is None or a == 0xFF:
            return 0xC0
        return max(0, min(10, fit(a) if fit else a))

    folders = {}
    for r in json.load(open(os.path.join(SHEETS, 'item_catalog.json'), encoding='utf-8'))['rows']:
        folders.setdefault(r['item'][:4], r['folder'])

    def base_item(code, price, category, kind):
        name = line(btext, text_place(code)) or line(atext, aoti_text_place(code))
        if code[:4] in folders and ' - ' in folders[code[:4]]:      # the dev lists' folder of the beta's own items of that group
            category, kind = folders[code[:4]].split(' - ', 1)
        return {'code': code, 'name': name.strip(), 'price': price, 'category': category, 'type': kind, 'common': common_of(code),
                'source': 'AOTI 360 add-on (package.stfs): itemCommonInfo, item00ValueData' + ('' if line(btext, text_place(code)) else ', its name')}

    xi = by_name(bparam, 'itemExplaneIndex')
    explain_afs = open(original(EXPLAIN), 'rb').read()
    n_explain = len(read_afs(explain_afs)[0])

    def has_explain(code):
        sl = explain_slot(xi, n_explain, code)
        if not sl or text_place(code)[2] >= sl[1]:
            return False
        t = explain_text(explain_afs, sl[0])
        return bool(t and t.strip() and t.strip() != 'UNKNOWN')

    # unit rows (823E2ED8): bytes 0-3 single values (no higher than the beta's), u16s at +4 and +6 (amounts: any), then single bytes from +8
    # that pick an effect (a value the beta's rows of that group have there; the AOTI's new effect kinds would be new code)
    unit_max, unit_seen = {}, {}
    for g in range(1, 5):
        n, ptr = groups_rows(bunits, g)
        wd = 0x10 if g == 2 else 0xC
        unit_max[g] = [max(bunits.d[ptr + i * wd + b] for i in range(n)) for b in range(wd)]
        unit_seen[g] = [{bunits.d[ptr + i * wd + b] for i in range(n)} for b in range(wd)]
    pc = pc_only()
    pc_codes = {c for _, c, _ in pc}
    # the AOTI's other items of these types the beta lacks (sold or dropped there, not in the PC shops' lists)
    more = []
    for t, groups in ((7, range(1, 17)), (8, range(1, 5)), (0x0D, range(1, 10))):
        for g in groups:
            for i in range(256):
                code = '%02x%02x%02x00' % (t, g, i)
                a = acommon.get(code)
                if a is None:
                    break
                if a == 0xFF or bcommon.get(code) not in (None, 0xC0) or code in pc_codes:
                    continue
                more.append(('aoti', code, 0))
    for cat, code, pc_price in pc + more:
        c = bytes.fromhex(code)
        price = value_get(avalues, code)[0] or pc_price
        if c[0] == 0x0D and c[1] > 9:
            left.append({'code': code, 'why': 'board kind %d: the beta takes boards of kinds 1-9 only (823DEE10, 823EB8A0); AOTI\'s second tables (WpnKnock2...) are new code' % c[1]})
            continue
        if not price:
            left.append({'code': code, 'why': 'the AOTI has no price for it (not a shop or drop item there)'})
            continue
        if not line(btext, text_place(code)).strip() and not line(atext, aoti_text_place(code)).strip():
            left.append({'code': code, 'why': 'no name in the beta or the AOTI'})
            continue
        if not has_explain(code):
            left.append({'code': code, 'why': "the beta's xf_ItemExplaneTex_AE.afs has no explanation for it (adding entries moves every later one: not done)"})
            continue
        origin = 'the PC patch\'s shops' if cat != 'aoti' else 'the AOTI 360 add-on only'
        if c[0] == 7:
            it = base_item(code, price, 'Materials', 'Materials (PC)')
            it['from'] = origin
            items.append(it)
        elif c[0] == 8:
            wd = 0x10 if c[1] == 2 else 0xC
            row = aoti_groups_row(aunits, c[1], c[2], wd)
            row = unit_row(c[1], row) if row else None
            past = [b for b in range(wd) if row and ((b < 4 and row[b] > unit_max[c[1]][b]) or (b >= 8 and row[b] not in unit_seen[c[1]][b]))]
            if row is None or past:
                left.append({'code': code, 'why': "its unit row picks effects no beta unit of that group has (bytes %s of %s; e.g. byte 10 is the enemy kind a Buster boosts against: the beta's are %s)"
                             % (past, row.hex() if row else None, sorted(unit_seen[c[1]][10]))})
                continue
            it = base_item(code, price, 'Units', 'Units (PC)')
            it['from'] = origin
            it['param'] = {'file': 'itemLineUnitParam.ynr', 'layout': 'groups', 'group': c[1], 'index': c[2], 'row': row.hex()}
            items.append(it)
        elif c[0] == 0x0D:
            if c[1] > 9:
                left.append({'code': code, 'why': 'board kind %d: the beta takes boards of kinds 1-9 only (823DEE10, 823EB8A0); AOTI\'s second tables (WpnKnock2...) are new code' % c[1]})
                continue
            kind = KINDS[c[1] - 1]
            if line(btext, text_place(code)).strip() != line(atext, aoti_text_place(code)).strip():
                left.append({'code': code, 'why': "the beta's own text names this number '%s', the PC's board is '%s'" % (line(btext, text_place(code)), line(atext, aoti_text_place(code)))})
                continue
            arows = board_rows(aboard, kind)
            if code not in arows:
                left.append({'code': code, 'why': 'no recipe in the AOTI tables'})
                continue
            o, m = board_recipe(aboard, kind, arows[code])
            o, notes = bytearray(o), set()
            for k2, e in enumerate(output_entries(bytes(o))):      # FailureTbl rows the beta doesn't have, moved to the beta's
                if e[0] != '00000000':
                    v, why = to_beta(kind, e[3])
                    if why:
                        o[0x14 + k2 * 0x14:0x18 + k2 * 0x14] = struct.pack('>I', v)
                        notes.add('FailureTbl row %d -> %d (%s)' % (e[3], v, why))
            o = bytes(o)
            p = bytes(by_name(aboard, kind + 'Param').d[0x14 + arows[code] * 5:0x19 + arows[code] * 5])
            it = base_item(code, price, 'Synthesis Boards', 'Boards (PC)')
            it['from'] = origin
            it['board'] = {'kind': kind, 'param': p.hex(), 'output': o.hex(), 'materials': [x.hex() for x in m]}
            if notes:
                it['board']['note'] = '; '.join(sorted(notes))
            n, _ = groups_rows(bbparam, c[1])
            if c[2] >= n:
                it['param'] = {'file': 'itemBoardParam.ynr', 'layout': 'groups', 'group': c[1], 'index': c[2], 'row': board_row(c[1], c[2], True).hex()}
                for i in range(n, c[2]):
                    if any(e['file'] == 'itemBoardParam.ynr' and e['group'] == c[1] and e['index'] == i for e in extra):
                        continue
                    extra.append({'file': 'itemBoardParam.ynr', 'layout': 'groups', 'group': c[1], 'index': i, 'row': board_row(c[1], i, False).hex(),
                                  'note': "the beta's row for a board number that is no item (number %d)" % i})
            items.append(it)
    for g in range(1, 5):      # units: rows from the group's count up to its highest new number (the AOTI's rows, made the beta's way)
        tops = [it['param']['index'] for it in items if it.get('param', {}).get('file') == 'itemLineUnitParam.ynr' and it['param']['group'] == g]
        n, _ = groups_rows(bunits, g)
        for i in range(n, max(tops) if tops else 0):
            r = aoti_groups_row(aunits, g, i, 0x10 if g == 2 else 0xC)
            extra.append({'file': 'itemLineUnitParam.ynr', 'layout': 'groups', 'group': g, 'index': i,
                          'row': unit_row(g, r).hex() if r else bytes(0x10 if g == 2 else 0xC).hex(), 'note': 'AOTI row of number %d (no item of its own here)' % i})
    # a board's own param row is also a filler row for the boards past it (apply takes the item's own row when both go in)
    own = {(it['param']['group'], it['param']['index']) for it in items if it.get('param', {}).get('file') == 'itemBoardParam.ynr'}
    for it in items:
        q = it.get('param')
        if q and q['file'] == 'itemBoardParam.ynr' and not any(e['file'] == q['file'] and e['group'] == q['group'] and e['index'] == q['index'] for e in extra):
            extra.append(dict(q, row=board_fill.get(q['group'], bytes(2)).hex(), note="the beta's row for a board number that is no item (number %d), used when that board stays out" % q['index']))
    out = {'about': 'Materials (07), units (08) and boards (0D) from the PC Clementine patch\'s shops, rows from the AOTI 360 add-on (tools/pc_items.py stage, 2026-12-22)',
           'items': items, 'extra_rows': extra, 'left_out': left}
    os.makedirs(STAGE, exist_ok=True)
    with open(os.path.join(STAGE, 'materials_units_boards.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(out, f, indent=1, ensure_ascii=False)
        f.write('\n')
    print(len(items), 'items staged,', len(extra), 'filler rows,', len(left), 'left out')


# ---- apply

def backup(name):
    d = os.path.join(DATA, BACKUP)
    os.makedirs(d, exist_ok=True)
    to = os.path.join(d, name)
    if not os.path.exists(to):
        shutil.copy2(os.path.join(DATA, name), to)


def game_running():
    try:
        out = subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower()
    except OSError:
        return False
    return 'xenia_canary' in out


def load_stages():
    items, extra, left, used = [], [], [], []
    for path in sorted(glob.glob(os.path.join(STAGE, '*.json'))):
        try:
            s = json.load(open(path, encoding='utf-8'))
        except ValueError as e:
            print('skipped', os.path.basename(path), '(not JSON:', e, ')')
            continue
        if not isinstance(s, dict) or 'items' not in s:
            continue
        for it in s['items']:
            it['_file'] = os.path.basename(path)
            items.append(it)
        extra += s.get('extra_rows', [])
        left += [dict(x, _file=os.path.basename(path)) for x in s.get('left_out', [])]
        used.append(os.path.basename(path))
    return materials_mended(items), extra, left, used


def read_json(path, default):
    return json.load(open(path, encoding='utf-8')) if os.path.exists(path) else default


def js(v):
    """As .NET's JavaScriptSerializer writes a value (no spaces; < > & ' as \\u escapes)."""
    t = json.dumps(v, ensure_ascii=False, separators=(',', ':'))
    for c, e in (('<', '\\u003c'), ('>', '\\u003e'), ('&', '\\u0026'), ("'", '\\u0027')):
        t = t.replace(c, e)
    return t


def write_list(path, rows):
    """As the server and the Item Manager write the dev lists: one item a block, its keys a line each."""
    os.makedirs(os.path.dirname(path), exist_ok=True)
    out = ['[']
    for i, r in enumerate(rows):
        out.append('  {')
        out.append(',\n'.join('    %s: %s' % (js(k), js(v)) for k, v in r.items()))
        out.append('  }' + (',' if i + 1 < len(rows) else ''))
    out.append(']')
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(out) + '\n')


def safe(s): return re.sub(r'[<>:"/\\|?*]', '_', s)


def apply(dry):
    if game_running():
        raise SystemExit('close the game first (it reads these files when it starts)')
    items, extra, left, used = load_stages()
    seen, dup = set(), []
    for it in items:
        if it['code'] in seen:
            dup.append(it['code'])
        seen.add(it['code'])
    if dup:
        raise SystemExit('codes staged twice: ' + ', '.join(sorted(set(dup))))
    param = read_nbl(os.path.join(DATA, PARAM))
    texts = read_nbl(os.path.join(DATA, TEXT))
    boards = read_nbl(os.path.join(DATA, BOARD))
    shop_bytes = open(os.path.join(DATA, SHOP), 'rb').read()
    value_index, values = value_file(shop_bytes)
    explain_bytes = open(os.path.join(DATA, EXPLAIN), 'rb').read()
    before = {PARAM: pack_nbl(param), TEXT: pack_nbl(texts), BOARD: pack_nbl(boards), SHOP: bytes(values.d)}
    lang_texts = {l: read_nbl(os.path.join(DATA, lang_text(l))) for l in NAME_LANGS if os.path.exists(os.path.join(DATA, lang_text(l)))}      # added 2026-12-22
    before.update({lang_text(l): pack_nbl(fs) for l, fs in lang_texts.items()})
    common = Common(by_name(param, 'itemCommonInfo'))
    text_by = {f.name: f for f in texts}
    for f in texts:
        if f.ptrs:
            raise SystemExit(f.name + ' has archive pointers: the text writer would break them')
    groups_cache = {n: text_groups(bytes(f.d)) for n, f in text_by.items()}
    all_items = read_json(os.path.join(DEV, 'All Items.json'), [])
    known = {r['item'] for r in all_items} | {r['item'] for r in json.load(open(os.path.join(SHEETS, 'item_catalog.json'), encoding='utf-8'))['rows']} | seen
    report, skipped = [], []
    done = []
    aoti_common = Common(by_name(read_nbl(os.path.join(AOTI, PARAM)), 'itemCommonInfo'), 2) if os.path.exists(os.path.join(AOTI, PARAM)) else None
    bad_items = set()
    pieces = set()
    if os.path.exists(os.path.join(DATA, 'xf_PlyDrawResParts.afs')):
        d = open(os.path.join(DATA, 'xf_PlyDrawResParts.afs'), 'rb').read()
        e, nm = read_afs(d)
        pieces = {x.rsplit('.', 1)[0] for x in afs_names(nm, len(e))}
    for it in items:      # an item that draws a model piece the beta's archive lacks waits for that piece (no models are made here)
        lack = [x for x in it.get('new_pieces', []) if x not in pieces]
        if lack:
            skipped.append('%s %s: its model piece is not in xf_PlyDrawResParts.afs yet: %s' % (it['code'], it['name'], ', '.join(lack)))
            bad_items.add(it['code'])
            continue
        e = common.entry(it['code'])      # an item whose group itemCommonInfo can't hold stays out before any of its rows go in
        g_new = it.get('common_new_group') and aoti_common is not None and aoti_common.entry(it['code']) is not None and \
            bytes.fromhex(it['code'])[1] <= aoti_common.groups(aoti_common.entry(it['code']))[2]      # added 2026-12-22: a group AOTI 360's table has too, when asked
        if e is None or (bytes.fromhex(it['code'])[1] - 1 >= common.groups(e)[2] and not g_new) or bytes.fromhex(it['code'])[2] > 254:
            skipped.append('%s %s: itemCommonInfo has no group for it (a new group would be new client data layout)' % (it['code'], it['name']))
            bad_items.add(it['code'])
    archives = {}
    for it in items:      # added 2026-12-22: a row naming an archive entry (param 'afs': file, index, name) waits until that entry is that file
        for q in (it['param'] if isinstance(it.get('param'), list) else []):
            a = q.get('afs')
            if not a or it['code'] in bad_items:
                continue
            if a['file'] not in archives:
                p = os.path.join(DATA, a['file'])
                b = open(p, 'rb').read() if os.path.exists(p) else b''
                e, nm = read_afs(b) if b else ([], b'')
                archives[a['file']] = afs_names(nm, len(e))
            have = archives[a['file']]
            if a['index'] >= len(have) or have[a['index']] != a['name'][:32]:
                skipped.append('%s %s: %s entry %d is not %s yet' % (it['code'], it['name'], a['file'], a['index'], a['name']))
                bad_items.add(it['code'])
    weapon_afs = os.path.join(DATA, 'xf_ItemWeaponAll.afs')
    weapon_models = weapon_first = None
    for it in items:      # a weapon whose model its staging file says it wrote waits until that slot of xf_ItemWeaponAll.afs holds it
        m = it.get('model')
        if it['code'] in bad_items or not isinstance(m, dict) or m.get('slot') is None or not m.get('model'):
            continue
        if weapon_models is None:
            weapon_models = open(weapon_afs, 'rb').read() if os.path.exists(weapon_afs) else b''
            weapon_ents = read_afs(weapon_models)[0] if weapon_models else []
        slot = m['slot']
        held = set()
        if slot < len(weapon_ents):
            o, sz = weapon_ents[slot]
            try:
                held = {f['name'].rsplit('.', 1)[0] for f in nbl.part(weapon_models[o:o + sz])['files']}
            except Exception:
                held = set()
        lack = [x for x in m['model'] if x not in held]
        if lack and 'written' in m:      # a model its staging file wrote carries the names of the beta piece it stands in for (ItemImport.RenameParts):
            # it is there when the file says so and that slot is no longer the beta's first copy
            first = os.path.join(DATA, BACKUP, 'xf_ItemWeaponAll.afs')
            if m['written'] and slot < len(weapon_ents) and os.path.exists(first):
                if weapon_first is None:
                    weapon_first = open(first, 'rb').read()
                    weapon_first_ents = read_afs(weapon_first)[0]
                o, sz = weapon_ents[slot]
                fo, fs = weapon_first_ents[slot] if slot < len(weapon_first_ents) else (0, 0)
                if weapon_models[o:o + sz] != weapon_first[fo:fo + fs]:
                    lack = []
        if lack:
            skipped.append('%s %s: its model is not in xf_ItemWeaponAll.afs slot %d yet (%s)' % (it['code'], it['name'], slot, ', '.join(lack)))
            bad_items.add(it['code'])
    while True:      # a board whose recipe names an item neither the beta nor an item going in has stays out, rows and all
        have = known - bad_items
        more = []
        for it in items:
            b = it.get('board')
            if b and it['code'] not in bad_items:
                unknown = sorted({c for c in recipe_items(bytes.fromhex(b['output']), [bytes.fromhex(x) for x in b['materials']]) if c not in have})
                if unknown:
                    skipped.append('%s %s: its recipe needs items the beta does not have: %s' % (it['code'], it['name'], ', '.join(unknown)))
                    more.append(it['code'])
        if not more:
            break
        bad_items |= set(more)
    known = known - bad_items
    # itemWeaponList entries (layout weaponlist: 4 bytes at root + index x 4, set from 'was' to 'row'): only those whose slots no waiting weapon uses
    waiting_slots = {it['model']['slot'] for it in items if it['code'] in bad_items and isinstance(it.get('model'), dict) and it['model'].get('slot') is not None}
    lists = [e for e in extra if e.get('layout') == 'weaponlist']
    extra = [e for e in extra if e.get('layout') != 'weaponlist']
    for e in lists:
        f = by_name(param, e['file'].rsplit('.', 1)[0])
        at = f.root() + e['index'] * 4 if f else None
        if f is None or at + 4 > len(f.d):
            skipped.append('%s entry %d: not in the file' % (e['file'], e['index']))
            continue
        now = bytes(f.d[at:at + 4]).hex()
        slots = {int(x[:4], 16) for x in (e['row'], e['was'])} - {0xFFFF}
        if now == e['row']:
            continue
        if slots & waiting_slots:
            skipped.append('%s entry %d (%s): waits for its weapon model (slot %s)' % (e['file'], e['index'], e.get('entry', ''), sorted(slots & waiting_slots)))
            continue
        if now != e['was']:
            skipped.append('%s entry %d (%s): it holds %s, not %s as its staging file expects (kept)' % (e['file'], e['index'], e.get('entry', ''), now, e['was']))
            continue
        f.d[at:at + 4] = bytes.fromhex(e['row'])
        report.append('%s entry %d (%s): %s -> %s' % (e['file'], e['index'], e.get('entry', ''), e['was'], e['row']))
    # whole inner files (layout file, added 2026-12-22: weapons/py/whips.py): a new file (was ''), or one replaced while its md5 is still 'was';
    # in already when its bytes 0x1C .. 0x1C + stable are the staged ones; an item whose param file could not go in stays out
    import hashlib
    for e in [e for e in extra if e.get('layout') == 'file']:
        f = by_name(param, e['file'].rsplit('.', 1)[0])
        new = bytes.fromhex(e['row'])
        n = 0x1C + int(e.get('stable', len(new) - 0x1C))
        md5 = hashlib.md5(bytes(f.d)).hexdigest() if f is not None else None
        if f is not None and bytes(f.d[0x1C:n]) == new[0x1C:n] and md5 != e['was']:
            continue
        if f is None and not e['was']:
            param.append(File(e['file'], new, e['ptrs']))
            report.append('%s: new file, %d bytes' % (e['file'], len(new)))
        elif f is not None and e['was'] and md5 == e['was']:
            f.d, f.ptrs = bytearray(new), sorted(e['ptrs'])
            report.append('%s: replaced (%s)' % (e['file'], e.get('note', '')[:90]))
        else:
            skipped.append('%s: %s (kept)' % (e['file'], 'not in ga_ItemParam.nbl' if f is None else 'not the file its staging file expects'))
            for it in items:
                if any(p.get('file') == e['file'] for p in (it['param'] if isinstance(it.get('param'), list) else [it['param']] if it.get('param') else [])):
                    bad_items.add(it['code'])
    extra = [e for e in extra if e.get('layout') != 'file']

    def place_boards(boards, report, skipped):
        """Step 2 (added 2026-12-22 as a function): first run on a copy of xf_BoardParam.nbl before step 1, so a board it refuses (an
        ElementTbl row above 6, a FailureTbl row the beta lacks, a full 128-row table) is out before its param rows go in; then for real."""
        for kind in sorted({it['board']['kind'] for it in items if it.get('board') and it['code'] not in bad_items} & set(NEW_KINDS.values())):
            if board_tables_add(boards, kind):      # added 2026-12-22
                report.append('%s: its six tables added to %s (no rows yet)' % (kind, BOARD))
        for it in items:
            b = it.get('board')
            if not b or it['code'] in bad_items:
                continue
            o, m = bytes.fromhex(b['output']), [bytes.fromhex(x) for x in b['materials']]
            past = [e for e in output_entries(o) if e[0] != '00000000' and (e[3] >= table_count(boards, 'FailureTbl') or e[2] > 6)]
            if past:
                skipped.append('%s %s: its recipe names FailureTbl / ElementTbl rows the beta lacks: %s' % (it['code'], it['name'], past))
                bad_items.add(it['code'])
                continue
            kind, rows = b['kind'], board_rows(boards, b['kind'])
            code = it['code']
            if code in rows:
                i = rows[code]
                if board_recipe(boards, kind, i) == (o, m):
                    continue
                if not board_empty(boards, kind, i):
                    report.append('%s: the beta has its own recipe (kept)' % code)
                    continue
                board_write(boards, kind, i, bytes.fromhex(b['param']), o, m)
                report.append('%s: recipe written into the beta\'s empty row %d of %s' % (code, i, kind))
                continue
            f = by_name(boards, kind + 'Param')
            n = f.u16(0x10)
            if n < board_room(boards, kind):
                board_write(boards, kind, n, bytes.fromhex(b['param']), o, m)
                report.append('%s: recipe added as row %d of %s' % (code, n, kind))
                continue
            # the table is full: an empty row (byte 0x63, no product) for a number that is no item and that no staged board uses takes it
            staged = {x['code'][4:6] for x in items if x.get('board', {}).get('kind') == kind}
            free = None
            for c2, i in rows.items():
                num = c2[4:6]
                if c2[:4] != code[:4] or num in staged or not board_empty(boards, kind, i):
                    continue
                if common.get(c2) not in (None, 0xC0) or c2 in known or (aoti_common and aoti_common.get(c2) not in (None, 0xFF)):      # nor a board the AOTI has
                    continue
                free = (c2, i)
                break
            if free is None:
                skipped.append('%s %s: the %s recipe table is full (128 rows) and has no empty row to give' % (code, it['name'], kind))
                bad_items.add(code)
                continue
            board_write(boards, kind, free[1], bytes.fromhex(b['param']), o, m)
            report.append('%s: recipe written into %s row %d (an empty row the beta kept for %s, a number that is no item)' % (code, kind, free[1], free[0]))

    place_boards([File(f.name, bytes(f.d), list(f.ptrs)) for f in boards], [], skipped)      # added 2026-12-22: refusals first, on a copy

    # 1. param rows (an item's own and the filler rows), grouped by file and group
    if any(it.get('board', {}).get('kind') in NEW_KINDS.values() for it in items):      # added 2026-12-22: room for kinds 10-12's groups
        grown = board_param_room(by_name(param, 'itemBoardParam'))
        if grown:
            report.append('itemBoardParam.ynr: %d bytes after its root (12 groups)' % grown)
    pending, top = {}, {}
    own = [dict(q, _item=it['code']) for it in items if it['code'] not in bad_items
           for q in (it['param'] if isinstance(it.get('param'), list) else [it['param']] if it.get('param') else [])]
    for p in own:
        k = (p['file'], p.get('layout', 'groups'), p['group'])
        top[k] = max(top.get(k, -1), p['index'])
    for p in [e for e in extra if e['index'] < top.get((e['file'], e.get('layout', 'groups'), e['group']), -1)] + own:      # filler rows only up to the last item that goes in
        pending.setdefault((p['file'], p.get('layout', 'groups'), p['group']), {})[p['index']] = p
    for (fname, layout, group), rows in sorted(pending.items()):
        f = by_name(param, fname.rsplit('.', 1)[0])
        if f is None:
            for p in rows.values():
                bad_items.add(p.get('_item'))
            skipped.append('%s: no such file in ga_ItemParam.nbl' % fname)
            continue
        try:
            if layout == 'groups':
                n, ptr = groups_rows(f, group)
                width = len(bytes.fromhex(next(iter(rows.values()))['row']))
                for i, p in rows.items():
                    now = bytes(f.d[ptr + i * width:ptr + (i + 1) * width]).hex() if i < n else None
                    was = p.get('was') or []      # added 2026-12-22: 'was' (one row or a list) = what an earlier apply wrote: replaced by 'row'
                    if now is not None and now != p['row'] and now in (was if isinstance(was, list) else [was]):
                        f.d[ptr + i * width:ptr + (i + 1) * width] = bytes.fromhex(p['row'])
                        report.append('%s group %d row %d: row replaced (it was the staged "was")' % (fname, group, i))
                    elif now is not None and now != p['row'] and p.get('_item'):
                        report.append('%s group %d row %d: the beta has its own row (kept): %s' % (fname, group, i, p.get('_item')))
                added = groups_add(f, group, {i: bytes.fromhex(p['row']) for i, p in rows.items() if i >= n}, width) if any(i >= n for i in rows) else 0
                if added:
                    report.append('%s group %d: %d rows added' % (fname, group, added))
            elif layout == 'weapon':
                for i, p in rows.items():
                    if weapon_add(f, group, i, bytes.fromhex(p['row'])):
                        report.append('%s maker %d number %d: row added' % (fname, group, i))
                    elif p.get('was') and any(weapon_replace(f, group, i, bytes.fromhex(w), bytes.fromhex(p['row']))      # 'was' may list several (added 2026-12-22)
                                              for w in (p['was'] if isinstance(p['was'], list) else [p['was']])):
                        report.append('%s maker %d number %d: row replaced (it was the staged "was")' % (fname, group, i))
            elif layout == 'skillkind':      # added 2026-12-22: tools/aoti_arts.py
                for p in rows.values():
                    if skill_kind_add(f, group, bytes.fromhex(p['row']), p['pairs']):
                        report.append('%s kind %d: tier rows added' % (fname, group))
            elif layout == 'skilleffect':
                for p in rows.values():
                    if skill_effect_add(f, group, bytes.fromhex(p['row']), int(p['value'], 16), p['count'],
                                        bytes.fromhex(p['was']) if p.get('was') else None, p.get('was_count')):
                        report.append('%s kind %d: %d events added' % (fname, group, p['count']))
            elif layout == 'techlist':
                for p in rows.values():
                    if tech_list_set(f, group, bytes.fromhex(p['row']), p.get('table_rows')):
                        report.append('%s row %d: %s' % (fname, group, p['row']))
            else:
                raise ValueError('layout %s is not known' % layout)
        except ValueError as e:
            skipped.append(str(e))
            for p in rows.values():
                bad_items.add(p.get('_item'))

    # 2. boards (before the items, so a board whose recipe can't go in is left out; validated before step 1, added 2026-12-22)
    place_boards(boards, report, skipped)

    # 3. every item: itemCommonInfo, name, price
    beta_common = Common(by_name(read_nbl(original(PARAM)), 'itemCommonInfo'))

    def staged_common(it):
        """The item's itemCommonInfo byte (added 2026-12-22, SCHEMA.md): the staged 'common'; when it is missing, AOTI 360's first byte for
        the code, fitted to the beta's scale where the group has beta items (as stage), capped at 10; 0xC0 when AOTI 360 has none. Before,
        a missing 'common' was written as 0xC0 (346 items). The client keeps only the low 5 bits (823E0CC8's callers 823E184C, 821D204C:
        rarity), so 0xC0 showed as rarity 0, the item neither hidden nor refused; the beta itself has 0xC0 for many of its own items."""
        if 'common' in it:
            return it['common']
        a = aoti_common.get(it['code']) if aoti_common is not None else None
        if a is None or a == 0xFF:
            return 0xC0
        fit = fitted(beta_common.group_bytes(it['code']), aoti_common.group_bytes(it['code']))
        return max(0, min(10, fit(a) if fit else a))

    def beta_has(code):
        """Whether the beta's own table has a byte for the code (its group covers the number; the count not asked): that byte never changes."""
        return bytes.fromhex(code)[2] < len(beta_common.group_bytes(code))

    for t, v, was, now in common.repair():      # added 2026-12-22
        report.append('itemCommonInfo type %02x variant %d: count %d -> %d (its groups reach that far; 823E0CC8 refused the items past %d)' % (t, v, was, now, was))
    for it in items:
        code = it['code']
        if code in bad_items:
            continue
        try:
            if it.get('common_new_group') and common.add_groups(code):      # added 2026-12-22
                report.append('%s: itemCommonInfo groups up to %d for type %s' % (code, bytes.fromhex(code)[1], code[:2]))
            want = staged_common(it)
            if common.get(code) is None:
                common.extend(code, {bytes.fromhex(code)[2]: want})
                report.append('%s: itemCommonInfo covers it' % code)
            elif common.get(code) == 0xC0 and want != 0xC0 and (not beta_has(code) or it.get('common_over_empty')):
                # added 2026-12-22: a number an earlier extend filled with 0xC0 (no item yet) gets the staged byte; never a beta byte
                # (but the beta's own 0xC0, no item, for a staging file that says common_over_empty: tools/aoti_arts.py's new arts)
                common.set(code, want)
                report.append('%s: itemCommonInfo byte %d' % (code, want))
        except ValueError as e:
            skipped.append(str(e))
            bad_items.add(code)
            continue
        place = it.get('text')
        place = (place['file'], place['group'], place['line']) if place else text_place(code)
        if place and it.get('name'):
            g = groups_cache[place[0]]
            have = g[place[1]][place[2]] if place[1] < len(g) and place[2] < len(g[place[1]]) else None
            if (have or '').strip() != it['name'].strip():
                while len(g) <= place[1]:
                    g.append([])
                while len(g[place[1]]) <= place[2]:
                    g[place[1]].append('')
                g[place[1]][place[2]] = it['name']
                text_by[place[0]].d = text_write(bytes(text_by[place[0]].d), g)
                report.append('%s: name written (%s)' % (code, it['name']))
        if it.get('price') and value_put(values, code, int(it['price'])):
            report.append('%s: price %d' % (code, it['price']))
        done.append(it)

    # 3b. the French and German names (added 2026-12-22): each item's name at its AE place in ga_Text_F/G.nbl (FgNames), written the way the
    # AE name is (only when the line differs; a group grows with empty lines up to it); every other line and inner file stays as it is
    if lang_texts:
        fgn, hows, fallback = FgNames(), {}, []
        lt_by = {l: {f.name: f for f in fs} for l, fs in lang_texts.items()}
        for l, fs in lang_texts.items():
            for f in fs:
                if f.ptrs:
                    raise SystemExit(f.name + ' has archive pointers: the text writer would break them')
        lt_groups = {l: {n: text_groups(bytes(f.d)) for n, f in by.items()} for l, by in lt_by.items()}
        dirty, wrote = {l: set() for l in lang_texts}, {l: 0 for l in lang_texts}
        for it in done:
            place = it.get('text')
            place = (place['file'], place['group'], place['line']) if place else text_place(it['code'])
            if not place or not it.get('name'):
                continue
            fg, how = fgn.names(it, place)
            hows[how] = hows.get(how, 0) + 1
            if how == 'AE fallback':
                fallback.append('%s %s' % (it['code'], it['name']))
            for l in lang_texts:
                n = lang_file(place[0], l)
                g = lt_groups[l].get(n)
                if g is None:
                    skipped.append('%s: %s has no %s' % (it['code'], lang_text(l), n))
                    continue
                if (text_at(lt_groups[l], place, l) or '').strip() != fg[l].strip():
                    while len(g) <= place[1]:
                        g.append([])
                    while len(g[place[1]]) <= place[2]:
                        g[place[1]].append('')
                    g[place[1]][place[2]] = fg[l]
                    dirty[l].add(n)
                    wrote[l] += 1
        for l in lang_texts:
            for n in dirty[l]:
                lt_by[l][n].d = text_write(bytes(lt_by[l][n].d), lt_groups[l][n])
        report.append('French and German names: %s; %s' % (', '.join('%d %s' % (k, h) for h, k in sorted(hows.items(), key=lambda x: -x[1])),
                                                          ', '.join('%s %d line(s) written' % (lang_text(l), wrote[l]) for l in lang_texts)))
        if fallback:
            report.append('  the AE name in F and G (no French or German name found): ' + '; '.join(fallback))

    # 4. explanations given in the staging files (only within the beta's own entries)
    explain_changes = {}      # {lang: {entry: bytes}} (added 2026-12-22: F and G too, when the staging gives their text; see explain_of)
    explain_raw = {'AE': explain_bytes}
    for lang in ('F', 'G'):
        p = os.path.join(DATA, EXPLAIN.replace('_AE.', '_%s.' % lang))
        if any(explain_of(it, lang) for it in done) and os.path.exists(p):
            explain_raw[lang] = open(p, 'rb').read()
    if any(it.get('explain') for it in done):
        xi = by_name(param, 'itemExplaneIndex')
        r = xi.root()
        lists = [xi.u32(r + i * 4) for i in range(8)]
        ents, names = read_afs(explain_bytes)
        for it in done:
            if not it.get('explain'):
                continue
            place = text_place(it['code'])
            k = EXPLAIN_LISTS.index(place[0])
            ends = sorted(lists) + [r]
            L = [xi.u16(lists[k] + j * 2) for j in range((min(x for x in ends if x > lists[k]) - lists[k]) // 2)]
            L = [x for x in L if x or k == 0]
            if place[1] >= len(L):
                skipped.append('%s: no explanation group %d' % (it['code'], place[1]))
                continue
            first = L[place[1]]
            size = explain_size(xi, lists, len(ents), first)
            if place[2] >= size:
                skipped.append('%s: its explanation needs a new entry in xf_ItemExplaneTex_AE.afs: run tools/item_explain.py apply (the group has %d)' % (it['code'], size))
                continue
            e = first + place[2]
            for lang, raw in explain_raw.items():
                text = explain_of(it, lang)
                if not text:
                    continue
                le = read_afs(raw)[0] if lang != 'AE' else ents
                if e >= len(le):
                    skipped.append('%s: xf_ItemExplaneTex_%s.afs has no entry %d' % (it['code'], lang, e))
                    continue
                o, sz = le[e]
                a = nbl.part(raw[o:o + sz])
                body = a['body'][a['files'][0]['pos']:a['files'][0]['pos'] + a['files'][0]['size']]
                new = text.encode('utf-16-le') + b'\0\0'
                atk = bytearray(struct.pack('<IIII', 0x10 + len(new), 8, 0xC, 0x10)) + new
                if utf16_until_nul(body[0x10:]) == new[:-2]:
                    continue
                explain_changes.setdefault(lang, {})[e] = pack_nbl([File(a['files'][0]['name'], atk, [])])
                report.append('%s: explanation written (%s entry %d)' % (it['code'], lang, e))

    # 4a. AOTI's values on the beta's own items (added 2026-12-22): beta_values rows, itemCommonInfo bytes and prices, each only over its 'was'
    bv = load_beta_values()
    if bv:
        beta_values_apply(param, common, values, bv, load_class_bits(), report, skipped)
        beta_values_recipes(boards, bv, report, skipped)      # added 2026-12-22

    # 4b. AOTI's classes (added 2026-12-22): staged text_lines (type names and descriptions) and class_bits (weapon and shield masks)
    tl = load_text_lines()
    if tl:
        text_lines_apply(dict({'AE': texts}, **lang_texts), tl, report, skipped)
    cb = load_class_bits()
    if cb:
        n = class_bits_param(param, cb)
        if n:
            report.append('class_bits: %d weapon/shield class masks %s' % (n, ', '.join('%04x -> %04x' % r for r in cb)))

    # 5. the files
    after = {PARAM: pack_nbl(param), TEXT: pack_nbl(texts), BOARD: pack_nbl(boards), SHOP: bytes(values.d)}
    after.update({lang_text(l): pack_nbl(fs) for l, fs in lang_texts.items()})      # added 2026-12-22
    changed = [n for n in after if after[n] != before[n]] + [EXPLAIN.replace('_AE.', '_%s.' % lang) for lang in explain_changes]
    print('\n'.join(report))
    if skipped:
        print('\nnot added:\n  ' + '\n  '.join(skipped))
    if dry:
        if bv:      # added 2026-12-22
            k, sk = beta_values_sheets(bv, load_class_bits(), write=False)
            print('beta_values: %d sheet row(s) would be set%s' % (k, ''.join('\n  ' + x for x in sk)))
        print('\n(dry run) would write:', changed or 'nothing')
        return
    for n in changed:
        backup(n)
    for n in (PARAM, TEXT, BOARD) + tuple(lang_text(l) for l in lang_texts):      # F and G names: added 2026-12-22
        if n in changed:
            open(os.path.join(DATA, n), 'wb').write(after[n])
    if SHOP in changed:
        o = read_afs(shop_bytes)[0][value_index]
        a = nbl.part(shop_bytes[o[0]:o[0] + o[1]])
        open(os.path.join(DATA, SHOP), 'wb').write(write_afs(shop_bytes, {value_index: pack_nbl([File(a['files'][0]['name'], values.d, values.ptrs)])}))
    for lang, ch in explain_changes.items():
        open(os.path.join(DATA, EXPLAIN.replace('_AE.', '_%s.' % lang)), 'wb').write(write_afs(explain_raw[lang], ch))

    # 6. the server: dev/Imported Items.json, the dev lists, the sheets
    rate = {}
    for it in done:
        rate[it['code']] = value_get(values, it['code'])[1]
    imported_path = os.path.join(DEV, 'Imported Items.json')
    imported = [r for r in read_json(imported_path, []) if r.get('from', '').find(USED) < 0 and r['item'] not in {x['code'] for x in done}]
    for it in done:
        s = it.get('server') or {}
        price = int(it.get('price') or 0)
        imported.append({'item': it['code'], 'name': it['name'], 'category': it.get('category', 'Other'), 'type': it.get('type', 'PC items'), 'price': price,
                         'sell': int(it.get('sell') or sell_of(rate[it['code']], price)), 'from': USED + ' (' + it.get('source', '') + ')',
                         'detail': s.get('detail', '0' * 0x30), 'tail': s.get('tail', '63' + '0' * 0x26), 'equip': s.get('equip', '0' * 0x20),
                         'grindPp': s.get('grindPp', '0' * 20), 'grindAtp': s.get('grindAtp', '0' * 20)})
        if it.get('aoti_code'):      # added 2026-12-22: the item's own AOTI/PC number when it went in at another (room goods 0B04xx -> 0B01xx), for aoti_shop_items.py
            imported[-1]['aoti'] = it['aoti_code']
        if isinstance(it.get('imported_extra'), dict):      # added 2026-12-22: more fields for the row (an R-Mag's magWait/magGap/magShots/magKind, as
            # the Item Manager's MagImport.RMags.Add keeps them: the server's BagFile.IsRMag and the mag table read them); the row's own fields win
            imported[-1].update({k: v for k, v in it['imported_extra'].items() if k not in imported[-1]})
    with open(imported_path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('[\n' + ',\n'.join('  ' + json.dumps(r, ensure_ascii=False, separators=(',', ':')) for r in imported) + '\n]\n')
    mine = {r['item']: r for r in imported if r['from'].startswith(USED)}
    lists = {}
    for r in mine.values():
        lists.setdefault(os.path.join(DEV, safe(r['category']), safe(r['type']) + '.json'), []).append(r)
    stale = [x for x in glob.glob(os.path.join(DEV, '*', '*.json')) if USED in open(x, encoding='utf-8').read()]
    for path in [os.path.join(DEV, 'All Items.json')] + sorted(set(lists) | {os.path.normpath(x) for x in stale} - {os.path.normpath(x) for x in lists}):
        rows = [x for x in read_json(path, []) if USED not in x.get('usedIn', []) or x['item'] in mine]
        rows = [x for x in rows if x['item'] not in mine]
        for r in (mine.values() if path.endswith('All Items.json') else lists.get(path, [])):
            order = sum(1 for x in rows if x.get('type') == r['type']) + 1
            in_game = max([x.get('orderInGame', 0) for x in rows] + [0]) + 1
            rows.append({'name': r['name'], 'item': r['item'], 'category': r['category'], 'type': r['type'], 'order': order, 'orderInGame': in_game,
                         'price': r['price'], 'sell': r['sell'], 'usedIn': [USED]})
        write_list(path, rows)
    for sheet, make in (('item_values.json', lambda r: {'id': 'value-' + r['item'][:6] + '%02x' % (int(r['item'][6:], 16) & 0x3F), 'item': r['item'][:6] + '%02x' % (int(r['item'][6:], 16) & 0x3F),
                                                        'price': r['price'], 'sell': r['sell'], 'source': 'the PC patch\'s price, written into item00ValueData; ' + TAG}),
                        ('item_details.json', lambda r: {'id': 'item-' + r['item'], 'item': r['item'], 'detail': r['detail'], 'tail': r['tail'], 'equip': r['equip'],
                                                         'pp_seconds': 0, 'grind_pp': r['grindPp'], 'grind_atp': r['grindAtp'], 'source': USED + '; ' + TAG})):
        path = os.path.join(SHEETS, sheet)
        s = json.load(open(path, encoding='utf-8'))
        s['rows'] = [x for x in s['rows'] if TAG not in x.get('source', '')]
        have = {x['item'] for x in s['rows']}
        for r in mine.values():
            row = make(r)
            if row['item'] not in have:
                s['rows'].append(row)
                have.add(row['item'])
        with open(path, 'w', encoding='utf-8', newline='\n') as f:
            json.dump(s, f, indent=1, ensure_ascii=False)
            f.write('\n')
    # disks' rows for sheets/photon_arts.json (what the server teaches), for the disks that went in
    path = os.path.join(SHEETS, 'photon_arts.json')
    arts = json.load(open(path, encoding='utf-8'))
    arts['rows'] = [x for x in arts['rows'] if TAG not in x.get('source', '')]
    have = {x['id'] for x in arts['rows']}
    for it in done:
        r = it.get('photon_arts_row')
        if r and r['id'] not in have:
            arts['rows'].append(dict(r, source=r.get('source', '') + '; ' + TAG))
            have.add(r['id'])
    ends = open(path, encoding='utf-8', newline='').read().endswith('\n')
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(arts, f, indent=1, ensure_ascii=False)
        if ends:
            f.write('\n')
    if bv:      # added 2026-12-22: the server's copy of the beta_values (item_details, item_values, item_catalog, shop_items rows), before class_bits
        k, sk = beta_values_sheets(bv, load_class_bits())
        print('beta_values: %d sheet row(s) set%s' % (k, ''.join('\n  ' + x for x in sk)))
    if cb:      # added 2026-12-22: the server's copy of the masks (item_details.json, dev/Imported Items.json), after their rows are written
        n = class_bits_sheets(cb)
        if n:
            print('class_bits: %d detail rows (item_details.json, Imported Items.json)' % n)
    if BOARD in changed:      # added 2026-12-22: the server's recipes follow the file
        synthesis_sheet()
    print('\nwritten:', changed or 'no game file (already in)', '| applied:', ', '.join(used), '|', len(done), 'items known to the server (dev/Imported Items.json)')
    if left:
        print(len(left), 'left out by the staging files')


# ---- undo-sheets: the Item Manager's Undo all imports (added 2026-12-22)

UNDO_TAGS = (TAG, 'tools/aoti_shop_items.py', 'aoti_shop_items --pc')      # the item tools' tags in the sheets' source column


def undo_sheets(game, sheets=SHEETS, gen=True):
    """The item tools' rows taken out of the sheets (the Item Manager's Undo all imports runs this after it puts the game files back from
    the first copies, before it forgets dev/Imported Items.json): every row tagged tools/pc_items.py (item_values, item_details,
    photon_arts: tools/aoti_arts.py's arts come in through this tool's tag), and the rows tools/aoti_shop_items.py (either source) added
    for an imported item (shop_items, item_values, item_details); its rows for the beta's own items stay. Then tools/gen.py, so the server's
    tables follow once it is rebuilt. Only for the game folder these sheets serve (GAME). There are no sheet backups to go back to."""
    if os.path.normcase(os.path.abspath(game)) != os.path.normcase(os.path.abspath(GAME)):
        raise SystemExit('undo-sheets: %s is not the game folder these sheets are for (%s); nothing changed' % (game, GAME))
    lock = os.path.join(STAGE, 'APPLY.lock') if os.path.abspath(sheets) == os.path.abspath(SHEETS) else None
    if lock:
        try:
            os.mkdir(lock)
        except FileExistsError:
            raise SystemExit('undo-sheets: %s is held (an item tool is applying); try again in a minute; nothing changed' % lock)
        open(os.path.join(lock, 'who'), 'w').write('tools/pc_items.py undo-sheets (Undo all imports)\n')
    try:
        load = lambda n: json.load(open(os.path.join(sheets, n), encoding='utf-8'))
        values, details, arts, shop = load('item_values.json'), load('item_details.json'), load('photon_arts.json'), load('shop_items.json')
        key = lambda c: c[:6].lower() + '%02x' % (int(c[6:8], 16) & 0x3F)
        codes = {r['item'].lower() for r in read_json(os.path.join(game, 'dev', 'Imported Items.json'), []) if r.get('item')}
        codes |= {r['item'].lower() for r in details['rows'] if TAG in r.get('source', '')}
        keys = {key(c) for c in codes} | {r['item'].lower() for r in values['rows'] if TAG in r.get('source', '')}
        mine = lambda r: TAG in r.get('source', '') or (any(t in r.get('source', '') for t in UNDO_TAGS)
                                                         and (str(r.get('item', '')).lower() in codes or key(str(r.get('item', '0' * 8))) in keys))
        out = {}
        for name, sheet in (('item_values.json', values), ('item_details.json', details), ('photon_arts.json', arts), ('shop_items.json', shop)):
            keep = [r for r in sheet['rows'] if not mine(r)]
            out[name] = len(sheet['rows']) - len(keep)
            if out[name]:
                path = os.path.join(sheets, name)
                ends = open(path, encoding='utf-8', newline='').read().endswith('\n')
                sheet['rows'] = keep
                with open(path, 'w', encoding='utf-8', newline='\n') as f:
                    json.dump(sheet, f, indent=1, ensure_ascii=False)
                    if ends:
                        f.write('\n')
        # added 2026-12-22: the beta_values sheet rows (AOTI's values on the beta's own items) back to their 'was', where they still hold 'set'
        back = [dict(e, set=e['was'], was=e['set']) for e in load_beta_values() if e['what'] == 'sheet']
        out['beta_values.json'] = beta_values_sheets(back, load_class_bits(), sheets)[0] if back else 0
        ran = ''
        if gen and any(out.values()):
            r = subprocess.run([sys.executable, '-I', '-X', 'utf8', os.path.join(HERE, 'gen.py')], cwd=ROOT, capture_output=True, text=True)
            if r.returncode:
                raise SystemExit('undo-sheets: the rows are out, but tools/gen.py failed: ' + ((r.stdout + r.stderr).strip().splitlines() or ['?'])[-1])
            ran = '; tools/gen.py run'
        if lock and any('tools/room_ticket.py' in r.get('source', '') for r in shop['rows']):      # added 2026-12-25: the shops go on selling the room
            # tickets (their rows aren't an import's), so they go back into the game files, which are the first copies again now
            r = subprocess.run([sys.executable, '-I', '-X', 'utf8', os.path.join(HERE, 'room_ticket.py'), 'install', '--data', DATA, '--locked'], capture_output=True, text=True)
            ran += '; the room ticket is back in the game files' if r.returncode == 0 else '; run tools/room_ticket.py install: ' + ((r.stdout + r.stderr).strip().splitlines() or ['?'])[-1]
        print('%d rows taken out of the sheets (%s)%s.' % (sum(out.values()), ', '.join('%s %d' % (n[:-5], k) for n, k in out.items()), ran))
    finally:
        if lock:
            shutil.rmtree(lock, ignore_errors=True)


# ---- check: read everything back

def check():
    items, extra, left, used = load_stages()
    data = {n: os.path.join(DATA, n) for n in (PARAM, TEXT, BOARD, SHOP)}
    back = {n: os.path.join(DATA, BACKUP, n) for n in data}
    p_now, p_was = read_nbl(data[PARAM]), read_nbl(back[PARAM] if os.path.exists(back[PARAM]) else data[PARAM])
    t_now = {f.name: text_groups(bytes(f.d)) for f in read_nbl(data[TEXT])}
    t_was = {f.name: text_groups(bytes(f.d)) for f in read_nbl(back[TEXT] if os.path.exists(back[TEXT]) else data[TEXT])}
    _, v_now = value_file(open(data[SHOP], 'rb').read())
    _, v_was = value_file(open(back[SHOP] if os.path.exists(back[SHOP]) else data[SHOP], 'rb').read())
    b_now, b_was = read_nbl(data[BOARD]), read_nbl(back[BOARD] if os.path.exists(back[BOARD]) else data[BOARD])
    c_now, c_was = Common(by_name(p_now, 'itemCommonInfo')), Common(by_name(p_was, 'itemCommonInfo'))
    imported = {r['item']: r for r in read_json(os.path.join(DEV, 'Imported Items.json'), [])}
    bad = 0
    # every old item reads as before
    catalog = [r['item'] for r in json.load(open(os.path.join(SHEETS, 'item_catalog.json'), encoding='utf-8'))['rows']
               if 'tools/room_ticket.py' not in r.get('source', '')      # added 2026-12-25: the room ticket is no old item (room_ticket.py checks it)
               and 'tools/unused_weapons.py' not in r.get('source', '')]      # added 2026-12-26: nor are the weapons Sega left unused (unused_weapons.py check)
    bv = load_beta_values()      # added 2026-12-22: the beta's own values a staging file changes (beta_values) are checked against those
    bv_common = {e['code']: e['value'] for e in bv if e['what'] == 'common'}
    bv_price = {e['code']: e['price'] for e in bv if e['what'] == 'price'}
    bv_rows = {(e['file'], e['group'], e['index']): e for e in bv if e['what'] == 'row'}
    for code in catalog:
        place = text_place(code)
        name = lambda t: (t[place[0]][place[1]][place[2]] if place and place[1] < len(t[place[0]]) and place[2] < len(t[place[0]][place[1]]) else None)
        c_want = bv_common.get(code, c_was.get(code))
        v_want = (bv_price[code], value_get(v_was, code)[1]) if code in bv_price else value_get(v_was, code)
        if c_now.get(code) != c_want or value_get(v_now, code) != v_want or name(t_now) != name(t_was):
            print('CHANGED old item', code)
            bad += 1
    for t, v, e in c_now.all_entries():      # added 2026-12-22: 823E0CC8 refuses a number whose start + number reaches the entry's count
        if c_now.span(e) > c_now.f.s16(e + 4):
            print('BAD itemCommonInfo type %02x variant %d: count %d, its groups reach %d' % (t, v, c_now.f.s16(e + 4), c_now.span(e))); bad += 1
    for f in p_was:
        g = by_name(p_now, f.name.rsplit('.', 1)[0])
        if g is None:
            print('MISSING file', f.name); bad += 1
    bv_recipes = {(e['kind'], e['code']) for e in bv if e['what'] == 'recipe'}      # added 2026-12-22: checked in check_beta_values
    for k in KINDS:
        rows_was, rows_now = board_rows(b_was, k), board_rows(b_now, k)
        for c, i in rows_was.items():
            if not board_empty(b_was, k, i) and (c not in rows_now or board_recipe(b_was, k, i) != board_recipe(b_now, k, rows_now[c])) and (k, c) not in bv_recipes:
                print('CHANGED old recipe', c); bad += 1
    # the old tables' rows are the same: {count, rows} tables by their known widths, weapon rows by their maps
    widths = {'itemLineUnitParam': {1: 0xC, 2: 0x10, 3: 0xC, 4: 0xC}, 'itemBoardParam': {g: 2 for g in range(1, 10)},
              'itemTrapParam': {1: 0x16, 2: 0x16}, 'itemSuitParam': {g: 10 for g in range(1, 7)}, 'itemPartsParam': {g: 10 for g in range(1, 7)}}
    for name, ws in widths.items():
        fw, fn = by_name(p_was, name), by_name(p_now, name)
        for g, w in ws.items():
            if groups_table(fw, g) + 8 > len(fw.d):
                continue
            (n, p), (n2, p2) = groups_rows(fw, g), groups_rows(fn, g)
            if n2 < n or fw.d[p:p + n * w] != fn.d[p2:p2 + n * w]:
                staged = lambda i: bv_rows.get((name + '.ynr', g, i)) or (      # added 2026-12-22: a beta_values row (checked below) may differ
                    name == 'itemBoardParam' and c_was.get('0d%02x%02x00' % (g, i)) in (None, 0xC0))      # added 2026-12-26: so may the filler of a number that was no board
                if n2 < n or any(fw.d[p + i * w:p + (i + 1) * w] != fn.d[p2 + i * w:p2 + (i + 1) * w] and not staged(i) for i in range(n)):
                    print('CHANGED rows', name, g); bad += 1
    cb = load_class_bits()      # added 2026-12-22: a class mask the staged class_bits set (+0x10, 'from' -> 'to') is the only change allowed

    def same_row(a, b):
        if a == b:
            return True
        return any(a[:0x10] + a[0x12:] == b[:0x10] + b[0x12:] and a[0x10:0x12] == struct.pack('>H', x) and b[0x10:0x12] == struct.pack('>H', y) for x, y in cb)
    for fw in p_was:
        if not fw.name.startswith('itemWeaponParam_'):
            continue
        fn = by_name(p_now, fw.name.rsplit('.', 1)[0])
        rw, rn = fw.root(), fn.root()
        for m in range(4):
            tw, tn = fw.u32(rw + 8 + m * 4), fn.u32(rn + 8 + m * 4)
            for i in range(0xE):
                k = fw.d[rw + 0x18 + m * 0xE + i]
                if tw and k != 0xFF and (fn.d[rn + 0x18 + m * 0xE + i] != k or not same_row(bytes(fw.d[tw + k * 0x40:tw + k * 0x40 + 0x40]), bytes(fn.d[tn + k * 0x40:tn + k * 0x40 + 0x40]))) \
                        and (fw.name, m, i) not in bv_rows:      # added 2026-12-22: a beta_values row is checked below
                    print('CHANGED weapon row', fw.name, m, i); bad += 1
    # every staged item that went in
    short = []
    for it in items:
        code = it['code']
        if code not in imported:
            continue
        place = text_place(code)
        nm = t_now[place[0]][place[1]][place[2]] if place and place[1] < len(t_now[place[0]]) and place[2] < len(t_now[place[0]][place[1]]) else ''
        price = value_get(v_now, code)[0]
        ok = c_now.get(code) is not None and nm.strip() == it['name'].strip() and price == int(it['price'])
        if it.get('board'):
            rows = board_rows(b_now, it['board']['kind'])
            now = board_recipe(b_now, it['board']['kind'], rows[code]) if code in rows else (b'', [])
            ok = ok and now[0].hex() == it['board']['output']
            if [m.hex() for m in now[1]] != it['board']['materials']:      # added 2026-12-26
                short.append(code)
        print(('ok  ' if ok else 'BAD ') + code, it['name'], price, 'common', c_now.get(code))
        bad += not ok
    if short:
        print('%d board(s) without AOTI\'s four materials (tools/aoti_boards.py go): %s' % (len(short), ' '.join(short[:6]) + (' ...' if len(short) > 6 else '')))
        bad += len(short)
    bad += check_fg_names(items, imported, catalog)      # added 2026-12-22
    bad += check_text_lines(cb)      # added 2026-12-22
    bad += check_beta_values(bv, cb, p_now, c_now, v_now, b_now)      # added 2026-12-22
    print('check:', 'all good' if bad == 0 else '%d problem(s)' % bad)


def check_beta_values(bv, cb, param, common, values, boards=None):
    """added 2026-12-22: every staged beta_values entry reads as staged (rows through the class_bits rules; sheet rows by id)."""
    if not bv:
        return 0
    bad, counts = 0, {}
    for e in bv:
        if e['what'] == 'sheet':
            continue
        if e['what'] == 'recipe':      # added 2026-12-22
            state = 'other' if boards is None else beta_recipe_state(e, beta_recipe_now(boards, e))
            if state == 'first':
                counts['recipe with AOTI\'s first material only (tools/aoti_boards.py --own)'] = counts.get('recipe with AOTI\'s first material only (tools/aoti_boards.py --own)', 0) + 1
                continue
            if state != 'in':
                print('BAD beta_values %s %s recipe: not as staged' % (e['code'], e.get('name', '')))
                bad += 1
            counts['recipe'] = counts.get('recipe', 0) + 1
            continue
        now = beta_value_now(param, common, values, e)
        if beta_value_state(e, now, cb) != 'in':
            print('BAD beta_values %s %s %s: %s, staged %s' % (e['code'], e.get('name', ''), e['what'], now, e.get('row', e.get('value', e.get('price')))))
            bad += 1
        counts[e['what']] = counts.get(e['what'], 0) + 1
    left, skip = beta_values_sheets(bv, cb, write=False)
    for x in skip:
        print('BAD ' + x)
    bad += left + len(skip)
    if left:
        print('BAD beta_values: %d sheet row(s) still to set' % left)
    counts['sheet'] = sum(1 for e in bv if e['what'] == 'sheet')
    print('beta_values: %s%s' % (', '.join('%d %s' % (k, w) for w, k in sorted(counts.items())), '' if bad else ', all as staged'))
    return bad


def check_text_lines(cb):
    """added 2026-12-22: every staged text_lines line reads as staged, and (with class_bits) no weapon or shield mask is still a rule's 'from'."""
    bad, lines = 0, load_text_lines()
    for lang in sorted({t['lang'] for t in lines}):
        path = os.path.join(DATA, TEXT if lang == 'AE' else lang_text(lang))
        now = {f.name: text_groups(bytes(f.d)) for f in read_nbl(path)}
        for t in lines:
            if t['lang'] != lang:
                continue
            g = now.get(t['file'], [])
            have = g[t['group']][t['line']] if t['group'] < len(g) and t['line'] < len(g[t['group']]) else None
            if have != t['text']:
                print('BAD text_lines %s %s group %d line %d: %r, not %r' % (lang, t['file'], t['group'], t['line'], have, t['text'])); bad += 1
    left = 0
    if cb:
        p = read_nbl(os.path.join(DATA, PARAM))
        probe = [File(f.name, bytearray(f.d), list(f.ptrs)) for f in p]
        left = class_bits_param(probe, cb)
        details = sum(class_bits_detail(r['item'], r.get('detail'), cb) != r.get('detail') for r in json.load(open(os.path.join(SHEETS, 'item_details.json'), encoding='utf-8'))['rows'])
        if left or details:
            print('BAD class_bits: %d ga_ItemParam masks and %d item_details rows still to set' % (left, details)); bad += 1
    print('text_lines: %d line(s) as staged | class_bits: %s' % (len(lines) - bad, ', '.join('%04x -> %04x' % r for r in cb) or 'none') + ('' if bad else ', all set'))
    return bad


def check_fg_names(items, imported, catalog):
    """The French and German names (added 2026-12-22): every imported item's F and G line is the one FgNames gives; every other line of
    ga_Text_F/G.nbl, and every inner file no item names, reads as in the first copy; the beta's own items keep their names."""
    bad, fgn, hows = 0, FgNames(), {}
    for l in NAME_LANGS:
        path = os.path.join(DATA, lang_text(l))
        if not os.path.exists(path):
            continue
        b = os.path.join(DATA, BACKUP, lang_text(l))
        f_now, f_was = read_nbl(path), read_nbl(b if os.path.exists(b) else path)
        now = {f.name: text_groups(bytes(f.d)) for f in f_now}
        was = {f.name: text_groups(bytes(f.d)) for f in f_was}
        placed = {}
        for it in items:
            if it['code'] not in imported or not it.get('name'):
                continue
            place = it.get('text')
            place = (place['file'], place['group'], place['line']) if place else text_place(it['code'])
            if not place:
                continue
            fg, how = fgn.names(it, place)
            if l == NAME_LANGS[0]:
                hows[how] = hows.get(how, 0) + 1
            placed[(lang_file(place[0], l), place[1], place[2])] = it['code']
            if (text_at(now, place, l) or '').strip() != fg[l].strip():
                print('BAD %s name %s %s: %r, not %r (%s)' % (l, it['code'], it['name'], text_at(now, place, l), fg[l], how)); bad += 1
        for code in catalog:
            place = text_place(code)
            if place and (lang_file(place[0], l), place[1], place[2]) not in placed and text_at(now, place, l) != text_at(was, place, l):
                print('CHANGED old item %s name in %s' % (code, lang_text(l))); bad += 1
        if [f.name for f in f_now] != [f.name for f in f_was]:
            print('CHANGED %s: its inner files' % lang_text(l)); bad += 1
        own = {f.name: bytes(f.d) for f in f_was}
        staged = {(t['file'], t['group'], t['line']) for t in load_text_lines() if t['lang'] == l}      # added 2026-12-22: checked in check_text_lines
        for t in staged:
            placed.setdefault(t, 'text_lines')
        import room_ticket      # added 2026-12-25: its new ticket's name in Sega's empty line, in or not (room_ticket.py check reads it)
        for x in room_ticket.TICKETS:
            place = (GENERAL_TEXT, room_ticket.GROUP, room_ticket.number(x.code))
            if x.names and text_at(now, place, l) == x.names[l]:
                placed.setdefault((lang_file(GENERAL_TEXT, l),) + place[1:], x.code)
        import new_class      # added 2026-12-26: Braver's name and description, in or not (new_class.py check reads them)
        for line, text in new_class.texts()[l].items():
            if text_at(now, ('PlayerText_AE.bin', 0, line), l) == text:
                placed.setdefault((lang_file('PlayerText_AE.bin', l), 0, line), 'new_class')
        for f, group in (('pspi_clothes', 5), ('pspi_cast', 11)):      # added 2026-12-25: Portable 2 Infinity's outfits and CAST sets, checked by tools/pspi_clothes.py and pspi_cast.py
            for r in read_json(os.path.join(SHEETS, f + '.json'), {'rows': []})['rows']:
                k = ('ItemCostumeText_%s.bin' % l, group, r['position'])
                if r['install'] and text_at(now, ('ItemCostumeText_AE.bin',) + k[1:], l) == r['name']: placed.setdefault(k, f)
        for f in f_now:
            if f.name not in own:
                continue
            if not any(k[0] == f.name for k in placed):
                if bytes(f.d) != own[f.name]:
                    print('CHANGED %s %s (no item names in it)' % (lang_text(l), f.name)); bad += 1
                continue
            gw, gn = was[f.name], now[f.name]
            for g in range(max(len(gw), len(gn))):
                for i in range(max(len(gw[g]) if g < len(gw) else 0, len(gn[g]) if g < len(gn) else 0)):
                    if (f.name, g, i) in placed:
                        continue
                    a = gw[g][i] if g < len(gw) and i < len(gw[g]) else ''
                    c = gn[g][i] if g < len(gn) and i < len(gn[g]) else None
                    if c != a:
                        print('CHANGED %s %s group %d line %d: %r -> %r' % (lang_text(l), f.name, g, i, a, c)); bad += 1
    print('French and German names:', ', '.join('%d %s' % (k, h) for h, k in sorted(hows.items(), key=lambda x: -x[1])) or 'none', '|',
          'all as expected' if bad == 0 else '%d problem(s)' % bad)
    return bad


if __name__ == '__main__':
    cmd = sys.argv[1] if len(sys.argv) > 1 else ''
    if cmd == 'stage':
        stage()
    elif cmd == 'apply':
        apply('--dry' in sys.argv)
    elif cmd == 'check':
        check()
    elif cmd == 'undo-sheets' and len(sys.argv) > 2:      # added 2026-12-22: [--sheets <a copy of sheets/>] [--no-gen] for a dry test
        a = sys.argv[3:]
        undo_sheets(sys.argv[2], a[a.index('--sheets') + 1] if '--sheets' in a else SHEETS, '--no-gen' not in a)
    else:
        print(__doc__)
