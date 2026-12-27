"""The synthesis boards imported from AOTI ask for what they ask for there (added 2026-12-26). tools/pc_items.py read a board's first material for all four until today and wrote only that one, so
99 of the 107 imported boards asked for nothing but it (photons, mostly). This puts AOTI's other materials into xf_BoardParam.nbl, and the rank a board has into itemBoardParam (ga_ItemParam.nbl) where
the beta's filler for a number that was no board still stood. Prices, products and chances were AOTI's already; AOTI's files hold no synthesis time.
 make <folder>                  the boards with their real materials, read from AOTI's own files (boards.json; a release is such a folder, never changed afterwards)
 check|go|undo <folder>         [--own] [--data <DATA folder>] [--game <game folder>] [--locked] [--all]
 sheets <folder> [--own]        the same materials into sheets/synthesis.json, by which the server asks for them; then tools/gen.py and a server build
--own: the beta's own 77 boards too, which have AOTI's first material with the beta's other three (the same fault). Without it they stay as they are.
Only these boards' rows change. undo takes only them out, whatever tools/unused_weapons.py, tools/yak_maga.py or tools/new_class.py did before or after."""
import json, os, shutil, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import pc_items as P            # noqa: E402
import pspi_clothes as C        # noqa: E402  (all files written at once)
import unused_weapons as U      # noqa: E402  (its locks)

KEPT, FILES = 'AOTI boards backup', (P.PARAM, P.BOARD)
SERVER = 'its board asked for less when it began'      # the server's own words when an old synthesis is cancelled: the build that knows what such a one was given (Lobby.cs)
SHEET = os.path.join(P.SHEETS, 'synthesis.json')
PARTS = ['Output'] + ['Material%d' % k for k in range(1, 5)]
kind_of = lambda c: int(c[2:4], 16)
number_of = lambda c: int(c[4:6], 16)


def read(data): return {n: P.read_nbl(os.path.join(data, n)) for n in FILES}
def state(data): return P.read_json(os.path.join(data, KEPT, 'made.json'), {})
def wanted(folder, own): return [b for b in json.load(open(os.path.join(folder, 'boards.json'), encoding='utf-8'))['boards'] if own or not b['own']]


def rank(files, c, new=None):
    """The two bytes a board has in itemBoardParam (823E3180): its rank (1 C, 2 B, 3 A, 4 S) and what kind of row it is."""
    f = P.by_name(files[P.PARAM], 'itemBoardParam'); n, at = P.groups_rows(f, kind_of(c)); at += number_of(c) * 2
    if number_of(c) >= n: return None
    if new: f.d[at:at + 2] = bytes.fromhex(new)
    return bytes(f.d[at:at + 2]).hex()


def place(files, b):
    if P.by_name(files[P.BOARD], b['kind'] + 'Param') is None: return None
    return P.board_rows(files[P.BOARD], b['kind']).get(b['code'])


def materials(files, b, i): return [m.hex() for m in P.board_recipe(files[P.BOARD], b['kind'], i)[1]]


def make(folder):
    items, _, _, _ = P.load_stages(); have = {r['item'] for r in P.read_json(os.path.join(P.DEV, 'Imported Items.json'), [])}
    apar, bpar = (P.by_name(P.read_nbl(p), 'itemBoardParam') for p in (os.path.join(P.AOTI, P.PARAM), P.original(P.PARAM))); sega, now, out = P.read_nbl(P.original(P.BOARD)), P.read_nbl(os.path.join(P.DATA, P.BOARD)), []
    for it in items:
        b, c = it.get('board'), it['code']
        if not b or c not in have: continue
        n, at = P.groups_rows(bpar, kind_of(c)) if kind_of(c) <= len(P.KINDS) else (0, 0); i = number_of(c)
        at_row = P.board_rows(now, b['kind'])[c]; first = b['materials'][:1] + ([m.hex() for m in P.board_recipe(sega, b['kind'], at_row)[1][1:]] if P.by_name(sega, b['kind'] + 'Param') else ['00' * 0x44] * 3)      # what the beta had in that row
        row = P.aoti_groups_row(apar, kind_of(c), i, 2); was = bytes(bpar.d[at + i * 2:at + i * 2 + 2]) if i < n else None
        out.append({'code': c, 'name': it['name'], 'kind': b['kind'], 'own': False, 'materials': b['materials'], 'was': first, 'output': b['output'],
                    'rank': [was.hex(), bytes([row[0], was[1]]).hex()] if was and row and row[0] != was[0] else None})
    for e in P.load_beta_values():
        if e['what'] != 'recipe' or e['materials'][1:] == e['was']['materials'][1:]: continue
        out.append({'code': e['code'], 'name': e.get('name', ''), 'kind': e['kind'], 'own': True, 'materials': e['materials'], 'was': e['materials'][:1] + e['was']['materials'][1:], 'output': e['output'], 'rank': None})
    os.makedirs(folder, exist_ok=True); path = os.path.join(folder, 'boards.json')
    if os.path.exists(path): raise SystemExit(path + ' is there already: such a folder is never changed, take a new one')
    with open(path, 'w', encoding='utf-8', newline='\n') as f: json.dump({'boards': out}, f, indent=1, ensure_ascii=False)
    print('%d boards, %d of them the beta\'s own; %d get another rank' % (len(out), sum(b['own'] for b in out), sum(bool(b['rank']) for b in out)))


def problems(files, want):
    bad = []
    for b in want:
        i = place(files, b)
        if i is None: bad.append('%s %s is not in the game' % (b['code'], b['name'])); continue
        if materials(files, b, i) != b['materials']: bad.append('%s %s: not AOTI\'s materials' % (b['code'], b['name']))
        if P.board_recipe(files[P.BOARD], b['kind'], i)[0].hex() != b['output']: bad.append('%s %s: not AOTI\'s products and chances' % (b['code'], b['name']))
        if b['rank'] and rank(files, b['code']) != b['rank'][1]: bad.append('%s %s: not its rank' % (b['code'], b['name']))
        short = [p for p in PARTS for f in [P.by_name(files[P.BOARD], b['kind'] + p)] if f.u32(f.root()) <= i]
        if short: bad.append('%s %s: row %d is past the count of %s' % (b['code'], b['name'], i, ', '.join(short)))
    return bad


def put(files, want, own):
    """AOTI's rows in; own: what was there, for undo. Stops before anything is written when a board holds something neither side knows."""
    rep = []
    for b in want:
        c, i = b['code'], place(files, b)
        if i is None: raise SystemExit('%s %s is not in the game files (tools/pc_items.py apply brings it); nothing changed' % (c, b['name']))
        now, out = materials(files, b, i), P.board_recipe(files[P.BOARD], b['kind'], i)[0]; old = rank(files, c)
        if now not in (b['materials'], b['was']) or out.hex() != b['output'] or b['rank'] and old not in b['rank']:
            raise SystemExit('%s %s has been changed by something else (%s); nothing changed' % (c, b['name'], 'its rank' if now in (b['materials'], b['was']) and out.hex() == b['output'] else 'its recipe'))
        for p in PARTS:                                                                    # how many rows a table has: 823EB218's files say it in front of the rows
            f = P.by_name(files[P.BOARD], b['kind'] + p)
            if f.u32(f.root()) <= i: own.setdefault('counts', {}).setdefault(b['kind'] + p, f.u32(f.root()))
        if now != b['materials']: own.setdefault('materials', {})[c] = now; rep.append('%s %s: AOTI\'s materials' % (c, b['name']))
        param = bytes(P.by_name(files[P.BOARD], b['kind'] + 'Param').d[0x14 + i * 5:0x19 + i * 5])
        P.board_write(files[P.BOARD], b['kind'], i, param, out, [bytes.fromhex(m) for m in b['materials']])
        if b['rank'] and old != b['rank'][1]: own.setdefault('rank', {})[c] = old; rank(files, c, b['rank'][1]); rep.append('%s %s: rank %s' % (c, b['name'], '-CBAS'[int(b['rank'][1][:2], 16)]))
    return rep


def take_out(files, every, own):
    """What put wrote, wherever it still stands."""
    rep, by = [], {b['code']: b for b in every}
    for c, old in own.get('materials', {}).items():
        b = by[c]; i = place(files, b)
        if i is None or materials(files, b, i) != b['materials']: rep.append('%s %s: something else has changed it since, left' % (c, b['name'])); continue
        param = bytes(P.by_name(files[P.BOARD], b['kind'] + 'Param').d[0x14 + i * 5:0x19 + i * 5])
        P.board_write(files[P.BOARD], b['kind'], i, param, P.board_recipe(files[P.BOARD], b['kind'], i)[0], [bytes.fromhex(m) for m in old]); rep.append('%s %s: as before' % (c, b['name']))
    for c, old in own.get('rank', {}).items():
        if rank(files, c) == by[c]['rank'][1]: rank(files, c, old)
    for name, n in own.get('counts', {}).items():
        f = P.by_name(files[P.BOARD], name); part = next(p for p in PARTS if name.endswith(p)); w = 0xA4 if part == 'Output' else 0x44; at, top = f.root() + 4, f.u32(f.root())
        ours = {place(files, b) for b in every if b['kind'] + part == name}
        if not any(any(f.d[at + i * w:at + (i + 1) * w]) for i in range(n, top) if i not in ours): f.set32(f.root(), n)      # rows another tool put behind ours keep the count
    return rep


def masked(files, every):
    """Everything in the two files but these boards' own bytes: must be the same afterwards, to the byte."""
    out = {}
    for n, fs in files.items():
        for f in fs:
            d = bytearray(f.d)
            for b in every:
                if n == P.PARAM and f.name.startswith('itemBoardParam'):
                    k, at = P.groups_rows(f, kind_of(b['code']))
                    if b['rank'] and number_of(b['code']) < k: d[at + number_of(b['code']) * 2] = 0
                elif n == P.BOARD and f.name.startswith(b['kind'] + 'Material') or f.name == b['kind'] + 'Output.ynr':
                    i = place(files, b); d[f.root():f.root() + 4] = bytes(4)
                    if i is not None and 'Material' in f.name[len(b['kind']):]: at = f.root() + 4 + i * 0x44; d[at:at + 0x44] = bytes(0x44)
            out[n, f.name] = (bytes(d), list(f.ptrs))
    return out


def lacks(game):
    exe = os.path.join(game, 'psu-private-server', 'PSUPrivateServer.exe'); b = open(exe, 'rb').read() if os.path.exists(exe) else b''
    return [] if SERVER.encode('utf-16-le') in b else ['the SERVER installed still asks for the first material only: install the build with these boards\' materials first']


def sheets(folder, own):
    """The materials of these boards in sheets/synthesis.json, in tools/synthesis.py's shape; and which imported boards asked for their first material only until now (first_material_only_before)."""
    text = open(SHEET, encoding='utf-8', newline='').read(); d = json.loads(text); rows = {r['board']: r for r in d['rows']}; n = 0
    names = {r['item']: r['name'] for r in json.load(open(os.path.join(P.SHEETS, 'item_catalog.json'), encoding='utf-8'))['rows']}
    for r in P.read_json(os.path.join(P.DEV, 'Imported Items.json'), []): names.setdefault(r['item'], r['name'])
    want = wanted(folder, own)
    for b in want:
        new = []
        for h in b['materials']:
            m = bytes.fromhex(h); ch = [(m[4 + j * 8:8 + j * 8].hex(), struct.unpack_from('>H', m, 8 + j * 8)[0]) for j in range(8)]; how = struct.unpack_from('>I', m, 0)[0]
            pick = [{'item': c, 'name': names.get(c, ''), 'count': k} for c, k in ch if c != '00000000']
            new.append({'how': how if pick else 0, 'item': ch[0][0], 'name': names.get(ch[0][0], ''), 'count': ch[0][1], 'choices': pick})
        n += rows[b['code']]['materials'] != new; rows[b['code']]['materials'] = new
    before = sorted(set(d.get('first_material_only_before', [])) | {b['code'] for b in want if not b['own'] and b['was'] != b['materials']}); d = {k: v for k, v in d.items() if k not in ('rows', 'element_rows', 'first_material_only_before')}
    whole = json.loads(text); d.update(first_material_only_before=before, rows=whole['rows'], element_rows=whole['element_rows'])
    for r in d['rows']: r['materials'] = rows[r['board']]['materials']
    nl = '\r\n' if '\r\n' in text else '\n'; out = (json.dumps(d, indent=1, ensure_ascii=False) + ('\n' if text.endswith('\n') else '')).replace('\n', nl)
    if out != text:
        with open(SHEET, 'w', encoding='utf-8', newline='') as f: f.write(out)
    print('synthesis.json: %d board(s) with new materials' % n)


def main():
    a = sys.argv[1:]; what = a[0] if a else ''; own = '--own' in a; opt = lambda k, d: os.path.abspath(a[a.index(k) + 1]).replace('\\', '/') if k in a else d
    if what not in ('make', 'check', 'go', 'undo', 'sheets') or len(a) < 2: raise SystemExit(__doc__)
    folder, data = os.path.abspath(a[1]), opt('--data', P.DATA)
    if what == 'make': return make(folder)
    if what == 'sheets': return sheets(folder, own)
    P.DATA = data; every, st = wanted(folder, True), state(data); own = own or bool(st.get('own_too')); want = wanted(folder, own); brief = lambda L: C.brief(L, '--all' in a)
    game = opt('--game', P.GAME if C.is_game(data) else ''); short = lacks(game) if game else []
    for x in short: print('NOT READY:', x)
    if what == 'check':
        if game and not short: print('ready: the server installed asks for the same materials')
        bad = problems(read(data), want)
        if not bad: print('all %d boards ask for what AOTI\'s do' % len(want)); return
        print('%d thing(s) not in:' % len(bad)); print('\n'.join('  ' + b for b in brief(bad))); print('go would:'); print('\n'.join('  ' + r for r in brief(put(read(data), want, {})))); return
    if P.game_running() and C.is_game(data): raise SystemExit('close the game first (it reads these files when it starts)')
    with U.Locks(data, '--locked' not in a):
        files, st, kept = read(data), state(data), os.path.join(data, KEPT); raw = {n: open(os.path.join(data, n), 'rb').read() for n in FILES}; before = masked(files, every); fresh = {n: P.pack_nbl(files[n]) for n in FILES}
        if what == 'go':
            if short: raise SystemExit('nothing changed')
            st['own_too'] = own; rep = put(files, want, st); new = {n: P.pack_nbl(files[n]) for n in FILES}; new = {n: b for n, b in new.items() if b != fresh[n]}
            if new:
                os.makedirs(kept, exist_ok=True); sums = st.setdefault('files', {})
                for n in new:
                    P.backup(n)                                                           # the Item Manager's first copy, when there is none yet
                    if n in sums:                                                         # more boards later: the first copy stays the way back while the file was only ours
                        sums[n] = {'before': sums[n]['before'], 'after': C.sha(new[n])} if sums[n]['after'] == C.sha(raw[n]) else {'before': '', 'after': ''}
                        continue
                    with open(os.path.join(kept, n), 'wb') as f: f.write(raw[n])
                    sums[n] = {'before': C.sha(raw[n]), 'after': C.sha(new[n])}
                with open(os.path.join(kept, 'made.json'), 'w') as f: json.dump(st, f, indent=1)
                C.write(data, new, raw)
            back = read(data); bad = problems(back, want) + ([] if masked(back, every) == before else ['something else changed'])
            if bad: raise SystemExit('read back wrong, run undo: ' + '; '.join(bad[:20]))
            print('\n'.join(brief(rep)) or 'everything is in already'); print('written:', ', '.join(new) or 'nothing'); print('read back: they are in, everything else is as it was')
        else:
            if not st: print('nothing of this tool is in the game files'); return
            rep = take_out(files, every, st); new = {n: P.pack_nbl(files[n]) for n in FILES}; new = {n: b for n, b in new.items() if b != fresh[n]}
            if masked(files, every) != before: raise SystemExit('undo would change something else; nothing changed')
            for n, s in st.get('files', {}).items():
                p = os.path.join(kept, n)
                if s['after'] and s['after'] == C.sha(raw[n]) and os.path.exists(p) and C.sha(open(p, 'rb').read()) == s['before']: new[n] = open(p, 'rb').read(); rep.append(n + ': the very bytes from before')
            C.write(data, new, raw); shutil.rmtree(kept, ignore_errors=True); print('\n'.join(brief(rep))); print('written:', ', '.join(new) or 'nothing')


if __name__ == '__main__':
    main()
