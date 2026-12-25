"""The three room tickets, all code group 0B02, used in the partner machine's Redecorate (which lists every 0B02 item of the bag) and sold at every counter
with room goods (added 2026-12-25). Dev tool, never shipped.
  0B021B00 "Room Upgrade Ticket"  new, in one of Sega's empty places ("Dummy28"): the larger room for good ('have to make a new object from scratch to
                                  upgrade the room', 'the price starting at 250k')
  0B021900 "Open Shop"            Sega's own, never obtainable in the beta: opens the shop in the larger room ('the open shop ticket is used to open a shop
                                  with your mag after the room is aoti')
  0B021A00 "Close Shop"           Sega's own, the same: closes it

usage: python -I -X utf8 tools/room_ticket.py install [--data <DATA folder>] [--dry] [--locked]    the eight game files (FILES)
       python -I -X utf8 tools/room_ticket.py check   [--data <DATA folder>]                       reads the files and the sheets back; exit 1 on a problem
       python -I -X utf8 tools/room_ticket.py undo    [--data <DATA folder>] [--dry] [--locked]    takes out of the game files only what install put in
       python -I -X utf8 tools/room_ticket.py sheets  [--dry]                                      the tickets' rows in this checkout's sheets (then tools/gen.py)
       --data    another DATA folder (a test copy). Default: the game's DATA (tools/pc_items.py)
       --locked  the caller already holds ~/psu-work/items/APPLY.lock (only the game's own DATA is locked)
To change a price: the ticket's price in sheets/item_values.json, then sheets, tools/gen.py, a server build, and install (a host with a database changes
its own shop lists there).

What Sega left in the beta for 0B0219 and 0B021A: the names (ItemGeneralText group 23 lines 25 and 26, in the AE, F and G files), the explanations
(itemExplaneIndex list 2 group 23, entry + 25 and + 26), the code that uses them. Group 23 has 32 lines and 32 entries; 27 to 31 are "Dummy28" to
"Dummy32" with an empty explanation. What was missing, and all this adds:
 - ga_ItemParam.nbl itemCommonInfo.ynr: type 0B has 1 group, so 823E0CC8 refuses 0B02.. and 823E17D8 can't build the item. Group 2 is added, 28
   numbers long; the tickets' own bytes are RARITY, the other 25 (the looks, which nothing sells) 0xC0, the beta's byte for a number that is no item.
 - xf_ItemShopData.afs item00ValueData.ynr: a price row each. Online the game shows the prices the server sends (821D1940, 821D1750); this row is
   what its own table says (823E1218), so both agree.
 - ga_Text_AE/F/G.nbl ItemGeneralText group 23 line 27: the new ticket's name in place of "Dummy28".
 - xf_ItemExplaneTex_AE/F/G.afs, group 23's entry + 27: its explanation in place of the empty one. No entry is added or moved. install stops if that
   line or entry holds anything but Sega's dummy or this tool's own text.
All are changed as they are found, with tools/pc_items.py's readers and writers, so whatever other tools put in stays, before or after. install
again changes nothing. undo puts Sega's dummy back and cuts out its own rows; when nobody has written ga_ItemParam.nbl or xf_ItemShopData.afs since,
those two get their exact bytes from before."""
import collections, hashlib, json, os, shutil, struct, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import item_explain as X
import pack_check
import pc_items as P

Ticket = collections.namedtuple('Ticket', 'code name price why names explain')      # price: where it starts (sheets/item_values.json has the one that counts)
LANGS = ('AE',) + P.NAME_LANGS
DUMMY = 'Dummy28'           # Sega's text in the new ticket's line, the same in all three languages
TICKETS = [
    Ticket('0b021b00', 'Room Upgrade Ticket', 250000,
           "a new item in Sega's empty place 27 of the remodeling tickets, the room upgrade (request 2026-12-25: 'let's have the price starting at 250k')",
           {'AE': 'Room Upgrade Ticket', 'F': 'Agrandir chambre', 'G': 'Zimmer ausbauen'},      # F, G: in the way of Sega's 'Ouvrir magasin', 'Laden öffnen'
           {'AE': 'Redecorate with this\nticket to make your\nroom larger for good.\nAfter that, Open Shop\ntickets will work.',
            'F': 'Avec "Redécorer", ce\nticket agrandit votre\nchambre pour de bon.\nPuis "Ouvrir magasin"\ndevient utilisable.',
            'G': "Deko-Karte für 'Neu\nausstatten': Dein\nZimmer wird dauerhaft\ngrößer. Danach geht\n'Laden öffnen'."}),
    Ticket('0b021900', 'Open Shop', 1000, "Sega's unused remodeling ticket, opens the shop in the larger room (request 2026-12-25); the price is set (2026-12-25)", None, None),
    Ticket('0b021a00', 'Close Shop', 1000, "Sega's unused remodeling ticket, closes the shop again (request 2026-12-25); the price is set (2026-12-25)", None, None)]
CODES = [t.code for t in TICKETS]
RARITY = 1                  # the low 5 bits are the item's rarity (823DF1A0); 1 is the beta's byte for its plain room goods
RATE = 5000                 # what a shop pays, of 10000: item00ValueData's own number for type 0B
LOOK = '0b0100'             # room goods: the counters that sell any of these sell the tickets
LAST = 1000                 # the first ticket's order in a counter's list: after everything, whatever a host or a later tool adds
BEFORE = 200                # check reads the letters Sega's own texts use from this many explanations before the tickets' (consumables to room goods)
WIDEST, LINES = 23, 5       # the beta's own explanations of groups 16 to 23: at most 5 lines, at most 23 letters wide
MAX_PRICE = 0x7FFFFFFF // RATE      # 429,496: 823E16C8 multiplies price and rate as a signed 32-bit number
TAG = 'tools/room_ticket.py'
KEPT = 'Room ticket backup'      # in DATA: ga_ItemParam.nbl and xf_ItemShopData.afs as they were before install, and what install made of them
TEXTS = {l: P.lang_text(l) for l in LANGS}
EXPLAINS = {l: P.EXPLAIN.replace('_AE.', '_%s.' % l) for l in LANGS}
FILES = (P.PARAM, P.SHOP) + tuple(TEXTS.values()) + tuple(EXPLAINS.values())
WHOLE = (P.PARAM, P.SHOP)        # the files undo can put back byte for byte from KEPT (the others come out the same by themselves)
GROUP = 23                       # ItemGeneralText's group of the 0B02 tickets
GAME_DATA = P.GAME + '/content/0000000000000000/534507E9/00080000/273E47091D5AA1211C9D63C11D5BC4FCC0DE7D7553/DATA'      # P.DATA follows PSU_DATA


def number(code): return bytes.fromhex(code)[2]
NUMBERS = [number(c) for c in CODES]


def pays(rate, price):
    """What a shop pays for one, as 823E16C8 works it out: the product is rounded to single precision (fmuls) before the cut to a whole number.
    (P.sell_of leaves that rounding out and comes 1 Meseta short for most prices, 124,999 here; the sheets' other rows are made with it.)"""
    f32 = lambda x: struct.unpack('f', struct.pack('f', x))[0]
    v = (rate * price) & 0xFFFFFFFF
    return max(abs(int(f32(f32(float(v - (1 << 32) if v >> 31 else v)) * f32(0.0001)))), 1)


def cut(f, at, n):
    """n bytes taken out at `at`: P.File.insert the other way round."""
    if any(at <= p < at + n for p in f.ptrs):
        raise SystemExit(f.name + ': a pointer sits in the bytes to take out; nothing changed')
    del f.d[at:at + n]
    moved = []
    for p in f.ptrs:
        q = p - n if p >= at + n else p
        v = f.u32(q)
        if v >= at + n:
            f.set32(q, v - n)
        moved.append(q)
    f.ptrs = sorted(moved)
    if f.u32(8) >= at + n:
        f.set32(8, f.u32(8) - n)
    f.d[4:8] = struct.pack('<I', struct.unpack('<I', f.d[4:8])[0] - n)


class Game:
    """The files, read as they are now."""
    def __init__(self, data):
        self.data = data
        self.raw = {n: open(os.path.join(data, n), 'rb').read() for n in FILES}
        self.param = P.read_nbl(os.path.join(data, P.PARAM))
        self.common = P.Common(P.by_name(self.param, 'itemCommonInfo'))
        self.at, self.values = P.value_file(self.raw[P.SHOP])
        self.texts = {l: P.read_nbl(os.path.join(data, n)) for l, n in TEXTS.items()}
        self.entries = {}      # {lang: {explanation entry: new bytes}}

    # -- names
    def general(self, lang): return P.by_name(self.texts[lang], P.lang_file('ItemGeneralText_AE.bin', lang)[:-4])

    def name(self, lang, code):
        g = P.text_groups(bytes(self.general(lang).d))
        return g[GROUP][number(code)] if GROUP < len(g) and number(code) < len(g[GROUP]) else None

    def set_name(self, lang, code, name):
        f = self.general(lang)
        g = P.text_groups(bytes(f.d))
        g[GROUP][number(code)] = name
        f.d = bytearray(P.text_write(bytes(f.d), g))

    # -- explanations
    def entry(self, code):
        """The explanation entry the game asks for (821DA4D8: list 2, group 0x16 + code[1] - 1)."""
        xi = P.by_name(self.param, 'itemExplaneIndex')
        return xi.u16(xi.u32(xi.root() + P.EXPLAIN_LISTS.index('ItemGeneralText_AE.bin') * 4) + GROUP * 2) + number(code)

    def users(self, entry):
        """Every (list, group) of itemExplaneIndex whose entries reach this one."""
        xi, n = X.Index(P.by_name(self.param, 'itemExplaneIndex'), X.beta_orig()), len(P.read_afs(self.raw[EXPLAINS['AE']])[0])
        return [(k, g) for k in range(8) for g in range(xi.n[k]) if xi.first(k, g) <= entry < xi.first(k, g) + xi.size(k, g, n)]

    def entry_bytes(self, lang, entry):
        d = self.raw[EXPLAINS[lang]]
        o, s = P.read_afs(d)[0][entry]
        return self.entries.get(lang, {}).get(entry) or d[o:o + s]

    def explanation(self, lang, entry): return X.entry_text(self.entry_bytes(lang, entry))
    def set_entry(self, lang, entry, b): self.entries.setdefault(lang, {})[entry] = b

    def price(self, code): return P.value_get(self.values, code)

    def others(self):
        """Everything these files say about every other item: (group bytes, prices, text lines, explanations)."""
        f, c, v = self.common.f, self.common, self.values
        bytes_, prices, keys = {}, {}, {int(x, 16) for x in CODES}
        for t, var, e in c.all_entries():
            bp, cnt, ng, starts, counts, _, _ = c.groups(e)
            for g in range(ng):
                for i in range(counts[g]):
                    if (t, g) != (0x0B, 1):
                        at = bp + starts[g] + i
                        bytes_[t, var, g + 1, i] = (f.d[at] if at < len(f.d) else None, starts[g] + i < cnt)
        r = v.root()
        for t in range(1, 0x10):
            count, table = v.u32(r + (t - 1) * 8), v.u32(r + (t - 1) * 8 + 4)
            for var in range(count):
                n, rate, at = v.u16(table + var * 8), v.u16(table + var * 8 + 2), v.u32(table + var * 8 + 4)
                for i in range(n):
                    key = v.u32(at + i * 8)
                    if key not in keys:
                        prices[t, var, key] = (v.u32(at + i * 8 + 4), rate)
        lines, own = {}, {(P.lang_file('ItemGeneralText_AE.bin', l), GROUP, number(t.code)) for t in TICKETS if t.names for l in LANGS}
        for l, files in self.texts.items():
            for x in files:
                gen = x is self.general(l)
                lines[l, x.name] = [s for g, ls in enumerate(P.text_groups(bytes(x.d))) for i, s in enumerate(ls) if (x.name, g, i) not in own] if gen else sha(bytes(x.d))
        mine, texts = {self.entry(t.code) for t in TICKETS if t.explain}, {}
        for l, n in EXPLAINS.items():
            d = self.raw[n]
            texts[l] = [sha(self.entries.get(l, {}).get(i) or d[o:o + s]) for i, (o, s) in enumerate(P.read_afs(d)[0]) if i not in mine]
        rest = {x.name: (sha(bytes(x.d)), tuple(x.ptrs)) for x in self.param if x is not self.common.f}
        return bytes_, prices, lines, texts, rest

    def packed(self):
        """The files' bytes, a file nobody changed exactly as it was."""
        out, was = dict(self.raw), Game(self.data)
        for name, now, then in [(P.PARAM, self.param, was.param)] + [(TEXTS[l], self.texts[l], was.texts[l]) for l in LANGS]:
            if P.pack_nbl(now) != P.pack_nbl(then):
                out[name] = P.pack_nbl(now)
        if bytes(self.values.d) != bytes(was.values.d):
            o, s = P.read_afs(self.raw[P.SHOP])[0][self.at]
            files = P.nbl.part(self.raw[P.SHOP][o:o + s])['files']
            if len(files) != 1:
                raise SystemExit('item00ValueData.nbl holds %d files, not 1; nothing changed' % len(files))
            out[P.SHOP] = P.write_afs(self.raw[P.SHOP], {self.at: P.pack_nbl([P.File(files[0]['name'], self.values.d, self.values.ptrs)])})
        for l, new in self.entries.items():
            if any(was.entry_bytes(l, i) != b for i, b in new.items()):
                out[EXPLAINS[l]] = P.write_afs(self.raw[EXPLAINS[l]], new)
        return out


def prices():
    """{code: price}: the sheet's (item_values), or the starting price where it has no row yet."""
    rows = {r['item'].lower(): r['price'] for r in load('item_values.json')['rows']}
    return {t.code: rows.get(t.code, t.price) for t in TICKETS}


def add(g):
    report, c, cost = [], g.common, prices()
    if c.entry(CODES[0]) is None:
        raise SystemExit('itemCommonInfo has no entry for type 0B: not the beta\'s ga_ItemParam.nbl; nothing changed')
    if c.add_groups(CODES[0]):
        report.append('itemCommonInfo: type 0B has group 2 now')
    if c.extend('0b02%02x00' % max(NUMBERS), {n: RARITY for n in NUMBERS}):
        report.append('itemCommonInfo: group 2 reaches the tickets (byte %d)' % RARITY)
    for t in TICKETS:
        if c.get(t.code) == 0xC0:
            c.set(t.code, RARITY)
            report.append('itemCommonInfo: %s byte %d' % (t.name, RARITY))
    v = g.values
    for t in TICKETS:
        if P.value_put(v, t.code, cost[t.code]):
            report.append('item00ValueData: %s %d' % (t.name, cost[t.code]))
        elif g.price(t.code)[0] != cost[t.code]:
            slot, key = P.value_slot(v, t.code)
            at = v.u32(slot + 4)
            i = next(i for i in range(v.u16(slot)) if v.u32(at + i * 8) == key)
            report.append('item00ValueData: %s %d -> %d' % (t.name, v.u32(at + i * 8 + 4), cost[t.code]))
            v.set32(at + i * 8 + 4, cost[t.code])
    for t in TICKETS:
        if not t.names:
            continue
        entry = g.entry(t.code)
        if g.users(entry) != [(P.EXPLAIN_LISTS.index('ItemGeneralText_AE.bin'), GROUP)]:
            raise SystemExit('explanation entry %d is not the tickets\' alone: %s; nothing changed' % (entry, g.users(entry)))
        for l in LANGS:
            have, text = g.name(l, t.code), g.explanation(l, entry)
            if have not in (DUMMY, t.names[l]) and not ours(g, 'names', l, have):
                raise SystemExit('%s group %d line %d is %r, not Sega\'s %r: another tool took it; nothing changed' % (TEXTS[l], GROUP, number(t.code), have, DUMMY))
            if text and text != t.explain[l] and not ours(g, 'explain', l, text):
                raise SystemExit('%s entry %d holds %r: another tool took it; nothing changed' % (EXPLAINS[l], entry, text))
            if have != t.names[l]:
                g.set_name(l, t.code, t.names[l])
                report.append('%s: %r, was %r' % (TEXTS[l], t.names[l], have))
            if text != t.explain[l]:
                g.set_entry(l, entry, X.entry_bytes(t.explain[l]))
                report.append('%s: entry %d written' % (EXPLAINS[l], entry))
    return report


def ours(g, what, lang, text):
    """Whether an earlier version of this tool wrote that name or explanation (made.json keeps the last ones)."""
    return state(g.data).get('texts', {}).get(what, {}).get(lang) == text


def take_out(g):
    """add's rows out of files others have written since; what others put in stays."""
    report, c, f = [], g.common, g.common.f
    e = c.entry(CODES[0])
    bp, cnt, ng, starts, counts, gs, gc = c.groups(e)
    if ng >= 2 and counts[1]:
        own = [f.d[bp + starts[1] + i] for i in range(counts[1])]
        if counts[1] <= max(NUMBERS) + 1 and all(b == 0xC0 for i, b in enumerate(own) if i not in NUMBERS):
            n = P.up(counts[1], 4)
            f.set16(e + 4, cnt - counts[1])
            f.d[gc + 1] = 0
            for i in range(ng):
                if i != 1 and starts[i] >= starts[1] + counts[1]:
                    f.set16(gs + i * 2, starts[i] - n)
            cut(f, bp + starts[1], n)
            e = c.entry(CODES[0])
            if ng == 2:      # the group itself: the entry's two arrays as they were before add_groups
                f.set16(e + 6, 1)
                f.set16(f.u32(e + 8) + 2, 0)
                for field, size, one in ((12, 4, 1), (8, 4, 2)):
                    at = f.u32(e + field)
                    if any(f.u32(x + field) == at + size + 4 and f.d[at + size + 4:at + size + 4 + one] == f.d[at:at + one] for _, _, x in c.all_entries() if x != e):
                        cut(f, at, size + 4)      # its own copy: back to the array it shared, which comes right after
                    else:
                        cut(f, at + one, 4)
                    e = c.entry(CODES[0])
            f.set16(e + 4, c.span(e) if ng == 2 else max(f.s16(e + 4), c.span(e)))
            report.append('itemCommonInfo: group 2 of type 0B taken out')
        else:      # someone put other tickets in that group: it stays, the three numbers are no items again
            for t in TICKETS:
                if c.get(t.code) not in (None, 0xC0):
                    c.set(t.code, 0xC0)
                    report.append('itemCommonInfo: %s byte back to C0 (group 2 stays: other tickets are in it)' % t.name)
    v = g.values
    for t in TICKETS:
        slot, key = P.value_slot(v, t.code)
        n, at = v.u16(slot), v.u32(slot + 4)
        keys = [v.u32(at + i * 8) for i in range(n)]
        if key in keys:
            cut(v, at + keys.index(key) * 8, 8)
            slot, _ = P.value_slot(v, t.code)
            v.set16(slot, n - 1)
            report.append('item00ValueData: %s price row taken out' % t.name)
    for t in TICKETS:
        if not t.names:
            continue
        entry = g.entry(t.code)
        for l in LANGS:
            have, text = g.name(l, t.code), g.explanation(l, entry)
            if have == t.names[l] or ours(g, 'names', l, have):
                g.set_name(l, t.code, DUMMY)
                report.append('%s: %r again' % (TEXTS[l], DUMMY))
            if text and (text == t.explain[l] or ours(g, 'explain', l, text)):
                g.set_entry(l, entry, empty_entry(g, l, entry))
                report.append('%s: entry %d empty again' % (EXPLAINS[l], entry))
    return report


def empty_entry(g, lang, entry):
    """Sega's own empty explanation: the bytes of the beta's first copy at that place, or of the empty entry after it (they are the same)."""
    if entry < X.OLD_COUNT and os.path.exists(P.original(EXPLAINS[lang])):
        d = open(P.original(EXPLAINS[lang]), 'rb').read()
        ents = P.read_afs(d)[0]
        if entry < len(ents):
            o, s = ents[entry]
            if X.entry_text(d[o:o + s]) == '':
                return d[o:o + s]
    b = g.entry_bytes(lang, entry + 1)
    return b if X.entry_text(b) == '' else X.entry_bytes('')


# ---- the lock, the backups, the writing

def real(data): return os.path.normcase(os.path.abspath(data)) == os.path.normcase(os.path.abspath(GAME_DATA))


class Lock:
    """~/psu-work/items/APPLY.lock (BRIEF.md: one writer of the item files at a time), for the game's own DATA."""
    def __init__(self, needed): self.path = os.path.join(P.STAGE, 'APPLY.lock') if needed else None

    def __enter__(self):
        for i in range(20 if self.path else 0):
            try:
                os.mkdir(self.path)
                break
            except FileExistsError:
                print('waiting for', self.path, flush=True)
                time.sleep(15)
        else:
            if self.path:
                self.path = None
                raise SystemExit('APPLY.lock is still held; try again later; nothing changed')
        if self.path:
            with open(os.path.join(self.path, 'who'), 'w') as f:
                f.write(TAG + '\n')

    def __exit__(self, *a):
        if self.path:
            shutil.rmtree(self.path, ignore_errors=True)


def sha(b): return hashlib.sha256(b).hexdigest()


def write(data, name, new, was):
    path = os.path.join(data, name)
    with open(path + '.new', 'wb') as f:
        f.write(new)
    if open(path, 'rb').read() != was:
        os.remove(path + '.new')
        raise SystemExit(name + ' changed while this ran; run it again')
    os.replace(path + '.new', path)


def state(data): return P.read_json(os.path.join(data, KEPT, 'made.json'), {})


def save_state(data, s):
    folder = os.path.join(data, KEPT)
    if not s:
        shutil.rmtree(folder, ignore_errors=True)
        return
    os.makedirs(folder, exist_ok=True)
    with open(os.path.join(folder, 'made.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(s, f, indent=1)


def install(data, dry=False, locked=False):
    P.DATA = data
    if real(data) and not dry and P.game_running():
        raise SystemExit('close the game first (it reads these files when it starts)')
    with Lock(real(data) and not locked and not dry):
        g = Game(data)
        old = g.others()
        had = {P.PARAM: any(g.common.get(x) not in (None, 0xC0) for x in CODES), P.SHOP: any(g.price(x)[0] for x in CODES)}
        report = add(g)
        if g.others() != old:
            raise SystemExit('another item would change; nothing written')
        new = g.packed()
        changed = [n for n in FILES if new[n] != g.raw[n]]
        print('\n'.join(report) or 'the tickets are in already')
        if dry or not changed:
            print('(dry run) would write:' if dry else 'written:', ', '.join(changed) or 'nothing')
            return changed
        bad = [m for n in changed if n.endswith('.nbl') for m in pack_check.problems(new[n])]
        if bad:
            raise SystemExit('a pack the game could not load would come out; nothing written:\n  ' + '\n  '.join(bad))
        s = state(data)
        for n in changed:
            P.backup(n)      # the Item Manager's first copy
            if n not in WHOLE:
                continue
            if s.get(n, {}).get('after') == sha(g.raw[n]):      # only this tool wrote it since the kept copy was made: that copy still is what was there before
                s[n]['after'] = sha(new[n])
                continue
            s.pop(n, None)
            if had[n]:      # tickets are in it already and others wrote it since: no copy without them, undo cuts them out
                continue
            os.makedirs(os.path.join(data, KEPT), exist_ok=True)
            with open(os.path.join(data, KEPT, n), 'wb') as f:
                f.write(g.raw[n])
            s[n] = {'before': sha(g.raw[n]), 'after': sha(new[n])}
        s['texts'] = {'names': TICKETS[0].names, 'explain': TICKETS[0].explain}
        save_state(data, s)
        for n in changed:
            write(data, n, new[n], g.raw[n])
        back = Game(data)
        if back.others() != old or add(back):
            raise SystemExit('read back wrong: run undo')
        print('written:', ', '.join(changed))
        return changed


def undo(data, dry=False, locked=False):
    P.DATA = data
    if real(data) and not dry and P.game_running():
        raise SystemExit('close the game first (it reads these files when it starts)')
    with Lock(real(data) and not locked and not dry):
        g = Game(data)
        old, s = g.others(), state(data)
        report = take_out(g)
        if g.others() != old:
            raise SystemExit('another item would change; nothing written')
        new = g.packed()
        for n in WHOLE:      # nobody wrote the file since install: the very bytes from before
            kept = os.path.join(data, KEPT, n)
            if n in s and new[n] != g.raw[n] and s[n]['after'] == sha(g.raw[n]) and os.path.exists(kept):
                b = open(kept, 'rb').read()
                if sha(b) == s[n]['before']:
                    new[n] = b
                    report.append(n + ': as it was before install')
        changed = [n for n in FILES if new[n] != g.raw[n]]
        print('\n'.join(report) or 'the tickets are not in the files')
        if not dry:
            for n in changed:
                write(data, n, new[n], g.raw[n])
            save_state(data, {})
            if Game(data).others() != old:
                raise SystemExit('read back wrong')
        print('(dry run) would write:' if dry else 'written:', ', '.join(changed) or 'nothing')
        return changed


# ---- the sheets

def load(name): return json.load(open(os.path.join(P.SHEETS, name), encoding='utf-8'))


def save(name, d):
    path = os.path.join(P.SHEETS, name)
    old = open(path, encoding='utf-8', newline='').read()
    new = json.dumps(d, indent=1, ensure_ascii=False) + ('\n' if old.endswith('\n') else '')
    if '\r\n' in old:
        new = new.replace('\n', '\r\n')
    if new != old:
        with open(path, 'w', encoding='utf-8', newline='') as f:
            f.write(new)
    return new != old


def room_counters(rows):
    """The counters that sell room goods, in the sheet's order."""
    return list(dict.fromkeys(r['counter'] for r in rows if r['item'].lower().startswith(LOOK[:4])))


def sheets(dry=False):
    """The tickets' rows, made again each time: the price is item_values' (the starting price where there is no row yet), the order in a counter's list
    LAST and up, so they come last after another tool added rows."""
    catalog, details, values, shop = load('item_catalog.json'), load('item_details.json'), load('item_values.json'), load('shop_items.json')
    cost, n = prices(), 0

    def put(sheet, row):
        nonlocal n
        at = next((i for i, r in enumerate(sheet['rows']) if r['id'] == row['id']), None)
        if at is None:
            sheet['rows'].append(row)
        elif sheet['rows'][at] != row:
            sheet['rows'][at] = row
        else:
            return
        n += 1
    for i, t in enumerate(TICKETS):
        price, why = cost[t.code], t.why + '; ' + TAG
        sell = pays(RATE, price)
        put(catalog, {'id': 'item-' + t.code, 'item': t.code, 'name': t.name, 'folder': 'Room Goods - Remodeling Tickets', 'price': price, 'sell': sell, 'source': why})
        put(details, {'id': 'item-' + t.code, 'item': t.code, 'detail': '0' * 48, 'tail': '63' + '0' * 38, 'equip': '0' * 32, 'pp_seconds': 0, 'grind_pp': '0' * 20,
                      'grind_atp': '0' * 20, 'source': 'the numbers every room good has; ' + why})
        put(values, {'id': 'value-' + t.code, 'item': t.code, 'price': price, 'sell': sell, 'source': 'sell rate %d/10000, the game\'s for type 0B; ' % RATE + why})
        for counter in room_counters(shop['rows']):
            put(shop, {'id': '%s-%s' % (counter, t.code), 'counter': counter, 'order': LAST + i, 'item': t.code, 'name': t.name, 'price': price, 'source': why})
    if not dry:
        for name, d in (('item_catalog.json', catalog), ('item_details.json', details), ('item_values.json', values), ('shop_items.json', shop)):
            save(name, d)
    print('%d sheet row(s) %s; counters: %s' % (n, 'would be written' if dry else 'written', ', '.join(room_counters(shop['rows']))))
    return n


# ---- check

def check(data):
    P.DATA = data
    bad = []
    g = Game(data)
    c = g.common
    for t, v, e in c.all_entries():
        if c.span(e) > c.f.s16(e + 4):
            bad.append('itemCommonInfo type %02x variant %d: its groups reach past its count' % (t, v))
    general = P.EXPLAIN_LISTS.index('ItemGeneralText_AE.bin')
    sheet = {n: load(n)['rows'] for n in ('item_catalog.json', 'item_details.json', 'item_values.json', 'shop_items.json')}
    for t in TICKETS:
        price, rate = g.price(t.code)
        entry = g.entry(t.code)
        print('%s %s: game table %d Meseta, rate %d/10000, rarity byte %s, explanation entry %d' % (t.code, t.name, price, rate, c.get(t.code), entry))
        if c.get(t.code) in (None, 0xC0):
            bad.append('%s: itemCommonInfo does not cover it (823E0CC8 refuses it)' % t.name)
        if not price:
            bad.append('%s: item00ValueData has no price' % t.name)
        if g.users(entry) != [(general, GROUP)]:
            bad.append('%s: explanation entry %d belongs to %s' % (t.name, entry, g.users(entry)))
        for l in LANGS:
            name, text = g.name(l, t.code), g.explanation(l, entry)
            print('  %s: %r, %r' % (l, name, text))
            if not name or name.startswith('Dummy') or name != (t.names[l] if t.names else t.name if l == 'AE' else name):
                bad.append('%s %s: its name is %r' % (t.name, l, name))
            if not text or t.explain and text != t.explain[l]:
                bad.append('%s %s: its explanation is %r' % (t.name, l, text))
            if t.explain:
                first, lines = g.entry('0b020000'), t.explain[l].split('\n')
                letters = set(''.join(s for ls in P.text_groups(bytes(g.general(l).d)) for s in ls if s not in t.names.values())) | set(
                    ''.join(g.explanation(l, i) for i in range(first - BEFORE, first + min(NUMBERS))))
                if len(lines) > LINES or max(map(len, lines)) > WIDEST:
                    bad.append('%s %s: its explanation is larger than any of the beta\'s room goods' % (t.name, l))
                if set(t.names[l] + t.explain[l]) - letters:
                    bad.append('%s %s: letters Sega\'s own item texts never use: %s' % (t.name, l, sorted(set(t.names[l] + t.explain[l]) - letters)))
        rows = {n: [r for r in rs if r['item'].lower() == t.code] for n, rs in sheet.items()}
        for n in ('item_catalog.json', 'item_details.json', 'item_values.json'):
            if len(rows[n]) != 1:
                bad.append('%s: %d rows for %s, not 1' % (n, len(rows[n]), t.name))
        worth = rows['item_values.json'][0] if rows['item_values.json'] else {'price': 0, 'sell': 0}
        if price and price != worth['price']:
            bad.append('%s: %d in the game\'s table, %d in item_values (run install)' % (t.name, price, worth['price']))
        if any(r['price'] != worth['price'] or r['sell'] != worth['sell'] for r in rows['item_catalog.json']):
            bad.append('%s: item_catalog and item_values differ (run sheets)' % t.name)
        if worth['price'] and pays(RATE, worth['price']) != worth['sell'] or price and rate != RATE:
            bad.append('%s: the game pays %d back, item_values says %d (run sheets)' % (t.name, pays(rate, worth['price']), worth['sell']))
        if not 0 < worth['price'] <= MAX_PRICE:
            bad.append('%s: a price of %d; past %d the game works out a wrong price to sell it for' % (t.name, worth['price'], MAX_PRICE))
        for counter in room_counters(sheet['shop_items.json']):
            here = [r for r in sheet['shop_items.json'] if r['counter'] == counter]
            mine = [r for r in here if r['item'].lower() == t.code]
            if len(mine) != 1:
                bad.append('%s sells room goods but has %d rows of %s' % (counter, len(mine), t.name))
                continue
            print('  %s: %d Meseta, place %d of %d, sold back for %d' % (counter, mine[0]['price'], sum(r['order'] <= mine[0]['order'] for r in here), len(here), worth['sell']))
            if any(r['order'] >= mine[0]['order'] for r in here if r['item'].lower() not in CODES):
                bad.append('%s: %s is not after the goods' % (counter, t.name))
            if mine[0]['price'] != worth['price']:
                bad.append('%s: %s costs %d, item_values says %d (run sheets)' % (counter, t.name, mine[0]['price'], worth['price']))
            if not 0 < worth['sell'] < mine[0]['price']:
                bad.append('%s: %s %d Meseta to buy, %d back' % (counter, t.name, mine[0]['price'], worth['sell']))
    for n in FILES:
        bad += pack_check.check(os.path.join(data, n))[1]
    counts = {l: len(P.read_afs(g.raw[n])[0]) for l, n in EXPLAINS.items()}
    if len(set(counts.values())) != 1:
        bad.append('the explanation archives differ in entry count: %s' % counts)
    print('room tickets:', 'all good' if not bad else '%d problem(s)\n  ' % len(bad) + '\n  '.join(bad))
    return not bad


def main():
    args = sys.argv[1:]
    data = args[args.index('--data') + 1] if '--data' in args else P.DATA
    data = os.path.abspath(data).replace('\\', '/')
    dry, locked = '--dry' in args, '--locked' in args
    do = args[0] if args else ''
    if do == 'sheets':
        sheets(dry)
    elif do in ('install', 'check', 'undo'):
        if not all(os.path.exists(os.path.join(data, n)) for n in FILES):
            raise SystemExit('no %s in %s' % (' and '.join(FILES), data))
        if do == 'check':
            sys.exit(0 if check(data) else 1)
        (install if do == 'install' else undo)(data, dry, locked)
    else:
        raise SystemExit(__doc__)


if __name__ == '__main__':
    main()
