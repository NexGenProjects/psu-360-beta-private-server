"""Who owns which free place of the game (added 2026-12-24, after the slot machine's memory was put into the enemies' tutor table). One list for every part
of the game patch, its other patch files (cel shading, PSPI's roll) and the tables tools of ours write on the player's PC: a part that needs room takes it from here first.
Two kinds of room: the unused end of the game's .data (82974B7C-8297FFFF, changing values and tables) and of its code (82700224-8270FFFF, code and constants).
Checked by preflight: no two ranges overlap; every patch row in that room lies in a range of its own part; and every address our code builds (lis with an
addi, load or store) in the .data room lies in a range its part may use. usage: python -X utf8 tools/patch_memory.py [saved memory folder ...]"""
import json, os, re, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__))
DATA, CODE = (0x82974B7C, 0x82980000), (0x82700224, 0x82710000)
# start, end, owner, the patch rows' ids that belong to it, who else may read or write it (by owner), what
RANGES = [
    (0x82974C00, 0x82974C10, 'run_speed', 'run-', 'roll', 'run speed-up state'),
    (0x82974C10, 0x82974C14, 'type_window', 'type-window', '', 'type change window flag'),
    (0x82974C40, 0x82974CC0, 'mag_auto', 'mag-auto', '', 'mag state'),
    (0x82974CC0, 0x82974D00, 'coin_box_text', '', 'coin_box', 'the casino display: the amount box\'s words'),
    (0x82974D00, 0x82974D80, 'roll_stamina', 'roll-', 'roll', 'stamina state and tuning'),
    (0x82974D80, 0x82974DA8, 'roll_diag', '', 'roll', 'roll.json diagnostics'),
    (0x82974DA8, 0x82974E80, 'roll_anim', '', 'roll', 'roll_anim.py DIAG_A, DIAG_B'),
    (0x82974E80, 0x82974E84, 'roll_side', '', 'roll', 'roll_side.py PREV'),
    (0x82974F00, 0x82974F60, 'slot_state', '', 'slot_view', 'the slot machine close-up\'s state'),
    (0x82974F80, 0x82974FC0, 'box_handles', '', 'coin_box slot_view', 'the casino display\'s and the close-up\'s boxes, 8 at most'),
    (0x82974FC0, 0x82975000, 'counter_menu_state', '', 'counter_menu counter_menu_steps counter_menu_picture counter_menu_end', 'the counter\'s open menu and its picture'),
    (0x82975000, 0x82975300, 'room_goods', '', 'room_code', 'Your Room\'s loaded-entry cache past 0x7F'),
    (0x82975300, 0x82975310, 'cel', '', '', 'cel shading values (tools/celshade_code.py, a patch file of its own)'),
    (0x82975310, 0x82975400, 'pspi_enemies', 'pspi-', '', 'where the types file is kept'),
    (0x82975400, 0x82975A00, 'arts_parts6', '', 'arts_code', 'arts with more parts and events'),
    (0x82975A00, 0x8297B700, 'own_types', 'enemy-', '', 'the enemy types\' longer tables (own_types_patch.json: 224 types, 384 packages, 768 effects, to 8297B6BF)'),
    (0x8297B700, 0x8297B900, 'pspi_stand_ins', 'pspi-', 'pspi_enemies', 'by kind, the beta type that stands in without the types file'),
    (0x8297B900, 0x82980000, 'free_enemy_data', 'enemy-', '', 'free since AOTI\'s descriptions stand in the types file (17 KB)'),
    (0x82700240, 0x82700400, 'run_code', 'run-', '', ''),
    (0x82706100, 0x82706180, 'type_window_code', 'type-window', '', ''),
    (0x82706180, 0x82706800, 'slot_view', 'slot-view', '', 'end, call and look'),
    (0x82706800, 0x82706880, 'bag_palette', 'bag-palette', '', ''),
    (0x82706880, 0x82706C00, 'slot_view_frame', 'slot-view', '', 'frame'),
    (0x82706C00, 0x82707000, 'coin_box', 'coin-box', '', ''),
    (0x82707000, 0x82707800, 'room_goods2_tables', 'room-goods', '', ''),
    (0x82707800, 0x82708000, 'own_types_code', 'enemy-', '', ''),
    (0x82708000, 0x82709000, 'jukebox', 'jukebox', '', 'the whole of jukebox.json size, as songs are added'),
    (0x82709000, 0x82709800, 'music_table', 'music-', '', ''),
    (0x82709800, 0x82709A60, 'screens', 'screens-', '', ''),
    (0x82709A60, 0x82709C00, 'counter_menu', 'counter-menu-groups', '', 'the counter\'s menu levels: groups (tools/counter_patch.py)'),
    (0x82709C00, 0x8270A000, 'arts_code', 'arts-', '', ''),
    (0x8270A000, 0x8270ADE0, 'mag_auto_code', 'mag-auto', '', ''),
    (0x8270ADE0, 0x8270B000, 'counter_menu_steps', 'counter-menu-steps', '', 'choose and back'),
    (0x8270B000, 0x8270B650, 'mag_table', '', '', 'written by the Item Manager (MagImport.cs): 200 mags at most, to 8270B644'),
    (0x8270B650, 0x8270B800, 'pspi_enemies_code', 'pspi-', '', 'tools/pspi_enemies.py: keeps the types file, rows of 1000 and more'),
    (0x8270B800, 0x8270BA80, 'mags', 'mags-', '', ''),
    (0x8270BA80, 0x8270BCC0, 'own_types_code2', 'enemy-', '', ''),
    (0x8270BCC0, 0x8270C000, 'cel_code', '', '', 'tools/celshade_code.py'),
    (0x8270C000, 0x8270D110, 'roll', 'roll-', '', ''),
    (0x8270D110, 0x8270D1B0, 'looks', 'looks-', '', ''),
    (0x8270D1B0, 0x8270D1E0, 'own_types_code3', 'enemy-', '', ''),
    (0x8270D1E0, 0x8270D200, 'classes', 'classes-', '', ''),
    (0x8270D200, 0x8270DA00, 'arts_names', 'arts-', '', ''),
    (0x8270DA00, 0x8270DC00, 'boards', 'boards-', '', ''),
    (0x8270DC00, 0x8270DE00, 'weapons', 'weapons-', '', ''),
    (0x8270DE00, 0x8270EE00, 'room_tables', 'room-goods', '', ''),
    (0x8270EE00, 0x8270EE40, 'palette_skip', 'palette-', '', ''),
    (0x8270EE40, 0x8270F000, 'boards_names', 'boards-', '', ''),
    (0x8270F000, 0x8270F100, 'counter_menu_end', 'counter-menu-end', '', 'the pictures put away'),
    (0x8270F100, 0x8270F1A0, 'arts_names2', 'arts-', '', ''),
    (0x8270F1A0, 0x8270F3A0, 'counter_menu_picture', 'counter-menu-picture', '', 'the planet pictures'),
    (0x8270F3A0, 0x8270F400, 'counter_text_page', 'counter-text-page', '', 'the mission panel\'s rows below each other (tools/counter_text_patch.py)'),
    (0x8270F400, 0x8270FE20, 'room_code', 'room-goods', '', ''),
    (0x8270FE20, 0x8270FF80, 'counter_text_panel', 'counter-text-panel', '', 'the counter\'s texts broken at words'),
    (0x8270FF80, 0x8270FF98, 'parts_shop', 'parts-shop-', '', 'closes the CAST part\'s own question'),
    (0x8270FF98, 0x82710000, 'counter_text_lists', 'counter-text-lists', '', 'the counter\'s lists as wide as their names'),
]

# built but never used itself: room-goods2-code adds 4 x an entry of 0x80 or more to it, so it reaches 82975000 on
BASES = {('room-goods2-code', 0x82974E00)}


def moved_tables(rows):
    """The enemy types' tables and where they end: 'x table (was A, now B)' in own_types_patch.json, up to the next one."""
    at = sorted({int(b, 16) for r in rows for b in re.findall(r'\(was [0-9A-F]{8}, now ([0-9A-F]{8})\)', r.get('purpose', ''))})
    return at


def problems(rows, own_rows, jukebox=None):
    out, R = [], sorted(RANGES)
    for a, b in zip(R, R[1:]):
        if b[0] < a[1]: out.append('patch_memory: %s and %s overlap at %08X' % (a[2], b[2], b[0]))
    owner = lambda a: next((r for r in R if r[0] <= a < r[1]), None)
    mem = {}
    for r in rows:
        at = int(r['address'], 16)
        n = {'be8': 1, 'be16': 2, 'be32': 4, 'be64': 8, 'f32': 4, 'f64': 8}.get(r['type']) or (len(r['value']) // 2 if r['type'] == 'bytes' else r['max_len'] + 1)
        for lo, hi in (DATA, CODE):
            if at < hi and at + n > lo:
                q = owner(at)
                if not q or at + n > q[1] or not q[3] or not r['id'].startswith(q[3]):
                    out.append('%s: %08X-%08X is %s in tools/patch_memory.py' % (r['id'], at, at + n, 'not listed' if not q else q[2] + "'s"))
        if r['type'] in ('be32', 'bytes') and at % 4 == 0:
            b = bytes.fromhex(r['value']) if r['type'] == 'bytes' else (int(str(r['value']), 0) & 0xFFFFFFFF).to_bytes(4, 'big')
            for i in range(0, len(b) - 3, 4): mem[at + i] = (struct.unpack('>I', b[i:i + 4])[0], r['id'])
    sx = lambda v: (v & 0xFFFF) - ((v & 0x8000) << 1)
    for a in sorted(mem):
        w, rid = mem[a]
        if w >> 26 != 15 or w >> 16 & 31 or not CODE[0] <= a < CODE[1]: continue
        d, hi = w >> 21 & 31, (w & 0xFFFF) << 16
        for k in range(1, 40):
            if a + 4 * k not in mem or mem[a + 4 * k][1] != rid: break
            x = mem[a + 4 * k][0]; op = x >> 26
            if op == 15 and x >> 21 & 31 == d: break
            if x >> 16 & 31 == d and (op == 14 or 32 <= op <= 55 or op in (58, 62)):
                to = hi + sx(x & (0xFFFC if op in (58, 62) else 0xFFFF)) & 0xFFFFFFFF
                if DATA[0] <= to < DATA[1] and (rid, to) not in BASES:
                    q = owner(to)
                    mine = {r[2] for r in R if r[3] and rid.startswith(r[3])}
                    if not q or not ({q[2]} | set(q[4].split())) & mine: out.append('%s: its code at %08X uses %08X, %s in tools/patch_memory.py' % (rid, a + 4 * k, to, 'not listed' if not q else q[2] + "'s"))
            if op == 14 and x >> 21 & 31 == d or 32 <= op <= 35 and x >> 21 & 31 == d: break
    here = next(r for r in R if r[2] == 'own_types')
    for t in moved_tables(own_rows):
        if not here[0] <= t < here[1]: out.append('patch_memory: an enemy table at %08X is outside own_types' % t)
    if jukebox:
        q = next(r for r in R if r[2] == 'jukebox')
        if (int(jukebox['code_address'], 16), int(jukebox['size'], 16)) != (q[0], q[1] - q[0]): out.append('patch_memory: jukebox.json has another place or size')
    return out


def settings(load):
    """Places the sheets name themselves: each must be its own part's range."""
    out = []; v = lambda s: {r['id']: r['value'] for r in load(s)['rows']}
    size = lambda x: int(x, 0) if isinstance(x, str) else x
    sv, cb, rs, ma, tw = v('slot_view.json'), v('coin_box.json'), v('run_speed.json'), v('mag_auto.json'), v('type_window.json')
    for what, at, n, who in (('slot_view / state_address', sv['state_address'], 92, 'slot_state'), ('slot_view / code_address', sv['code_address'], size(sv['code_size']), 'slot_view'), ('slot_view / screen_address', sv['screen_address'], size(sv['screen_size']), 'slot_view_frame'),
                             ('coin_box / state_address', cb['state_address'], 8 * cb['boxes'], 'box_handles'), ('coin_box / text_address', cb['text_address'], 64, 'coin_box_text'), ('coin_box / code_address', cb['code_address'], 0x400, 'coin_box'),
                             ('run_speed / state_address', rs['state_address'], 16, 'run_speed'), ('mag_auto / globals_address', ma['globals_address'], 0x80, 'mag_auto'), ('type_window / flag_address', tw['flag_address'], 1, 'type_window')):
        q = next(r for r in RANGES if r[2] == who); a = int(at, 16)
        if a < q[0] or a + n > q[1]: out.append('%s: %08X-%08X is outside %s (tools/patch_memory.py)' % (what, a, a + n, who))
    return out


if __name__ == '__main__':
    sys.path.insert(0, HERE); import gen
    load = lambda n: json.load(open(os.path.join(HERE, '..', 'sheets', n), encoding='utf-8'))
    b = problems(gen.patch_rows(), load('own_types_patch.json')['rows'], load('jukebox.json')) + settings(load)
    print('\n'.join(b) or 'patch memory ok: %d ranges' % len(RANGES))
    for f in sys.argv[1:]:       # a saved memory (idx.json, mem.bin): is what nobody owns, and what was given to the newest parts, really unused
        ix = json.load(open(os.path.join(f, 'idx.json'))); s, n, o = next(x for x in ix if x[0] <= DATA[0] < x[0] + x[1])
        m = open(os.path.join(f, 'mem.bin'), 'rb'); m.seek(o + DATA[0] - s); d = m.read(DATA[1] - DATA[0])
        free = [x for x in range(DATA[0], DATA[1]) if d[x - DATA[0]] and not any(r[0] <= x < r[1] for r in RANGES)]
        print(f, 'bytes in use that nobody owns:', [hex(x) for x in free[:8]], '; slot_state and box_handles empty:', all(not any(d[r[0] - DATA[0]:r[1] - DATA[0]]) for r in RANGES if r[2] in ('slot_state', 'box_handles')))
    sys.exit(bool(b))
