"""Reads the running emulator's guest memory, read only (dev tool, never shipped).
usage: python -I tools/peek.py dump <guest address> [bytes]      hex dump
       python -I tools/peek.py boxes                             each breakable box: scale, model, flags
       python -I tools/peek.py find <hex u32>                    every place in guest memory holding that big-endian word
       python -I tools/peek.py run [seconds]                       the run's timers while the game plays
       python -I tools/peek.py spawners                          each TEnemyGateway: where it is and what state it's in
       python -I tools/peek.py enemies                           each enemy object: its kind and every position-like field
       python -I tools/peek.py reward [seconds]                  the mission result's reward window and class window, as they change
       python -I tools/peek.py hits [seconds]                    who may report a hit online: the player's and partner's flags, the session ids, the damage queue
       python -I tools/peek.py partner [seconds]                 the game's own partner (the mag in a mission, class 82311730): target, think state, flags
       python -I tools/peek.py grind [seconds]                   the grind menu (TWeaponCustomShop 829047FC) as it changes: state, the bar, its result"""
import ctypes, struct, sys
from ctypes import wintypes as w

PROCESS = 'xenia_canary_netplay.exe'
BASE = 0x100000000          # Xenia's virtual_membase: guest address + this = address in the emulator
READ = 0x0010 | 0x0400      # PROCESS_VM_READ | PROCESS_QUERY_INFORMATION
GATEWAY_VTABLE = 0x820366D0
ENEMY_VTABLE = 0x8203361C
k = ctypes.WinDLL('kernel32', use_last_error=True)
k.OpenProcess.restype = w.HANDLE
k.OpenProcess.argtypes = [w.DWORD, w.BOOL, w.DWORD]
k.ReadProcessMemory.argtypes = [w.HANDLE, ctypes.c_uint64, ctypes.c_void_p, ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
k.VirtualQueryEx.argtypes = [w.HANDLE, ctypes.c_uint64, ctypes.c_void_p, ctypes.c_size_t]
k.VirtualQueryEx.restype = ctypes.c_size_t


class Region(ctypes.Structure):
    _fields_ = [('base', ctypes.c_uint64), ('alloc', ctypes.c_uint64), ('protect0', w.DWORD), ('pad', w.DWORD),
                ('size', ctypes.c_uint64), ('state', w.DWORD), ('protect', w.DWORD), ('type', w.DWORD), ('pad2', w.DWORD)]


def pid():
    p = ctypes.WinDLL('psapi')
    ids = (w.DWORD * 4096)()
    got = w.DWORD()
    p.EnumProcesses(ids, ctypes.sizeof(ids), ctypes.byref(got))
    for i in ids[:got.value // 4]:
        h = k.OpenProcess(READ, False, i)
        if not h:
            continue
        name = ctypes.create_unicode_buffer(512)
        size = w.DWORD(512)
        k.QueryFullProcessImageNameW.argtypes = [w.HANDLE, w.DWORD, ctypes.c_wchar_p, ctypes.POINTER(w.DWORD)]
        ok = k.QueryFullProcessImageNameW(h, 0, name, ctypes.byref(size))
        k.CloseHandle(h)
        if ok and name.value.lower().endswith(PROCESS):
            return i
    raise SystemExit('the emulator is not running')


HANDLE = k.OpenProcess(READ, False, pid())


def read(addr, n, host=False):
    b = ctypes.create_string_buffer(n)
    got = ctypes.c_size_t()
    if not k.ReadProcessMemory(HANDLE, addr if host else BASE + addr, b, n, ctypes.byref(got)) or got.value != n:
        return None
    return b.raw


def u32(a):
    b = read(a, 4)
    return struct.unpack('>I', b)[0] if b else None


def u16(a):
    b = read(a, 2)
    return struct.unpack('>H', b)[0] if b else None


def f32s(a, n):
    b = read(a, 4 * n)
    return [round(x, 1) for x in struct.unpack('>%df' % n, b)] if b else None


def find(word):
    pat = struct.pack('>I', word)
    at, hits, r = BASE, [], Region()
    while at < BASE + 0x100000000:
        if not k.VirtualQueryEx(HANDLE, at, ctypes.byref(r), ctypes.sizeof(r)):
            break
        size = r.size
        if r.state == 0x1000 and r.protect & 0xEE and size < 0x20000000:
            b = read(r.base, size, True)
            if b:
                o = b.find(pat)
                while o >= 0:
                    if o % 4 == 0:
                        hits.append(r.base + o - BASE)
                    o = b.find(pat, o + 1)
        at = r.base + size
    return hits


def spawners():
    mgr, ready = u32(0x828F7894), None
    if mgr:
        ready = read(mgr + 8, 1)
    print('state manager', hex(mgr or 0), 'ready byte', ready.hex() if ready else '-', 'mode', u32(0x82716BA0),
          'leader check', u32(0x82716BA0 + 0x10), u32(0x82716BA0 + 8), 'enemy file root', hex(u32(0x82901624) or 0))
    hits = [h for h in find(GATEWAY_VTABLE) if h < 0x80000000]
    print(len(hits), 'gateway(s)')
    for o in hits:
        sub = o + 0x80
        print(hex(o), 'pos', f32s(o + 0xC0 + 0x70, 3) and f32s(o + 0x30, 3), 'flags110', hex(u32(o + 0x110)), 'params', hex(u32(o + 0x210) or 0),
              '| wave', u16(sub), 'of', u16(sub + 2), 'slot', hex(u16(sub + 0x14)), 'state', u32(sub + 0x5C), 'prev', u32(sub + 0x60), 'flags90', hex(u32(sub + 0x90)),
              'triggers', read(sub + 0x8E, 1).hex(), f32s(sub + 0x18, 4), 'hdr', u32(sub + 100), u32(sub + 0x68), 'waves', hex(u32(sub + 0x58)), 'kinds', [hex(u32(sub + 0x48 + i * 4) or 0) for i in range(4)])


def enemies():
    hits = [h for h in find(ENEMY_VTABLE) if h < 0x80000000]
    print(len(hits), 'enemies')
    for o in hits:
        b = read(o, 0x400)
        words = struct.unpack('>256I', b)
        floats = struct.unpack('>256f', b)
        spots = [(hex(i * 4), round(floats[i]), round(floats[i + 1]), round(floats[i + 2])) for i in range(250)
                 if all(abs(floats[i + k]) < 3000 for k in range(3)) and abs(floats[i]) > 1 and abs(floats[i + 2]) > 1 and words[i] != words[i + 1]]
        print(hex(o), 'kind', words[0x14], 'flags', hex(words[0x18]), [hex(words[i]) for i in range(1, 8)], spots[:6])


def boxes():
    """Each TObjBreak (vtable 82000A94, ctor 82111CE0): where it is, its scale, model, row in obj_param, flags and state, to see why one isn't drawn."""
    hits = [h for h in find(0x82000A94) if h < 0x80000000]
    print(len(hits), 'box(es)')
    for o in hits:
        params = u32(o + 0x1E8) or 0
        print(hex(o), 'pos', f32s(o + 0x114, 3), 'scale', f32s(o + 0x12C, 3), 'model', hex(u32(o + 0x1A4) or 0), 'unit', hex(u32(o + 0x1AC) or 0),
              'row', u32(o + 0x1B4), 'flags', hex(u32(o + 0x1C4) or 0), 'state', u32(o + 0x1D4), 'flags8', hex(u16(o + 8) or 0),
              'params', read(params, 0x10).hex(' ') if params else '-', 'identity', (read(o + 0x184, 0x18) or b'').hex(' ', 2))


cmd = sys.argv[1]
if cmd == 'dump':
    a, n = int(sys.argv[2], 16), int(sys.argv[3], 0) if len(sys.argv) > 3 else 64
    b = read(a, n)
    if b is None:
        raise SystemExit('unreadable')
    for i in range(0, n, 16):
        print('%08X  %s' % (a + i, b[i:i + 16].hex(' ', 4)))
elif cmd == 'find':
    print([hex(x) for x in find(int(sys.argv[2], 16))][:40])
elif cmd == 'location':
    print(read(u32(0x828F9560) + 0x20, 16).hex(' ', 2))       # +8 is what a ground item's 0A02 +0x2C must equal (821CFF30)
elif cmd == 'run':          # the run's timers (run_speed.json state_address), printed when they change
    import time
    seen = None
    for _ in range(int(float(sys.argv[2]) * 10) if len(sys.argv) > 2 else 1):
        last, heading, held, mult = struct.unpack('>IIIf', read(0x82974C00, 16))
        now = (round(held / 50000000, 1), round(mult, 3))
        if now != seen:
            print('%s held %.1fs multiplier %.3f heading %04X clock %08X' % (time.strftime('%H:%M:%S'), now[0], mult, heading & 0xFFFF, last), flush=True)
            seen = now
        time.sleep(0.1)
elif cmd == 'bullets':      # the bullet rows the game holds from 0A0A +0x2180; family 20 is +0xA8
    print(read(u32(u32(0x828F8744) + 0x9C) + 0xA8, 0x1C).hex(' ', 4))
elif cmd == 'spawners':
    spawners()
elif cmd == 'enemies':
    enemies()
elif cmd == 'boxes':
    boxes()
elif cmd == 'reward':       # mission manager 828FA458: +0x2A4 window parts (1 main, 2 meseta, 8 class), +0x2A0 the class record; 828FA198 the class window (822CB538)
    import time
    seen = None
    for _ in range(int(float(sys.argv[2]) * 10) if len(sys.argv) > 2 else 1):
        m = u32(0x828FA458) or 0
        rec = u32(m + 0x2A0) if m else 0
        now = (hex(u32(m + 0x2A4) or 0) if m else '-', read(rec, 0x40).hex(' ', 2) if rec else '-', hex(u32(m + 0x30) or 0) if m else '-',
               hex(u32(m + 0x34) or 0) if m else '-', hex(u32(0x828FA198) or 0))
        if now != seen:
            print(time.strftime('%H:%M:%S'), 'parts', now[0], 'window', now[2], now[3], 'class window', now[4], flush=True)
            print('  record', now[1], flush=True)
            seen = now
        time.sleep(0.1)
elif cmd == 'grind':        # TWeaponCustomShop at 829047FC: +0x2E8 state (8 waits for the result, 9/10 the bar then success/failure, 0xC/0xE the chance), +0x2A0 the bar (822C2878, 828F96CC its maker), +0x2EC its clock, +0x2F0 sounds, +0x2E4 success
    import time
    seen = None
    for _ in range(int(float(sys.argv[2]) * 20) if len(sys.argv) > 2 else 1):
        m = u32(0x829047FC) or 0
        now = (hex(m), u32(m + 0x2E8) if m else '-', (read(m + 0x2A0, 8) or b'').hex() if m else '-', u32(m + 0x2E4) if m else '-',
               u32(m + 0x2F0) if m else '-', hex(u32(0x828F96CC) or 0), hex(u32(m + 0x2DC) or 0) if m else '-', hex(u32(m + 0x2E0) or 0) if m else '-')
        if now != seen:
            clock = f32s(m + 0x2EC, 1) if m else '-'
            print(time.strftime('%H:%M:%S'), 'menu', now[0], 'state', now[1], 'bar', now[2], 'success', now[3], 'sounds', now[4], 'clock', clock,
                  'bar maker', now[5], 'weapon', now[6], 'grinder', now[7], flush=True)
            seen = now
        time.sleep(0.05)
elif cmd == 'stock':        # Your Room's storage (0.6.206): the room 82904D70 (+0xC300 the server said ready, +0xBEE8 1327, +0xBEE9-BEEC 130A/1318, +0xC304 size), the Store window 82906A70 (TMyRoomMenuItemStockLeave: +0x480 state, +0x490 which storage, +0x494 picked) and Use storage 82906A6C; 82716BA0 0 = offline; 828F93C0 the player (+0x568 meseta, +0x5C4)
    import time
    seen = None
    for _ in range(int(float(sys.argv[2]) * 10) if len(sys.argv) > 2 else 1):
        room = u32(0x82904D70) or 0
        leave = u32(0x82906A70) or 0
        take = u32(0x82906A6C) or 0
        pl = u32(0x828F93C0) or 0
        now = (hex(room), (read(room + 0xC300, 8) or b'').hex(' ') if room else '-', (read(room + 0xBEE8, 5) or b'').hex(' ') if room else '-',
               hex(leave), (read(leave + 0x480, 0x18) or b'').hex(' ', 4) if leave else '-', hex(take), hex(u32(0x82716BA0) or 0),
               hex(pl), (u32(pl + 0x568) if pl else '-'), ((read(pl + 0x5C4, 4) or b'').hex() if pl else '-'), (read(room + 0x3AE4, 0x40) or b'').hex(' ', 4) if room else '-')
        if now != seen:
            print(time.strftime('%H:%M:%S'), 'room', now[0], 'C300', now[1], 'BEE8..BEEC', now[2], 'store window', now[3], 'state..', now[4],
                  'use-storage window', now[5], '82716BA0', now[6], 'player', now[7], 'meseta', now[8], '+5C4', now[9], flush=True)
            print('   storage slots', now[10], flush=True)
            seen = now
        time.sleep(0.1)
elif cmd == 'hits':         # who may report a hit online (0.6.246): 821705F8 asks the attacker object (+0x1C) for 0x100, then 82171CC8: 0x10000 a character,
    # 0x4000000 a partner, 82716BA0 +0 mode (1 online), +8 this game's id, +0x10 the leader's; DAT_828F767C the damage manager (TActorDamageManager, +0x20 its 0E00, +0x2C hits queued)
    import time
    seen = None
    for _ in range(int(float(sys.argv[2]) * 4) if len(sys.argv) > 2 else 1):
        pl = u32(0x828F93C0) or 0
        objs = [h for h in find(0x8202FD94) if h < 0x80000000]
        mgr = u32(0x828F767C) or 0
        buf = u32(mgr + 0x20) if mgr else 0
        bits = lambda f: ' '.join(n for b, n in ((0x100, 'reports'), (0x10000, 'character'), (0x4000000, 'partner'), (0x800000, '800000'), (0x200000, 'enemy')) if f & b)
        row = [('session', u32(0x82716BA0), hex(u32(0x82716BA8) or 0), hex(u32(0x82716BB0) or 0)), ('damage manager', hex(mgr), 'queued', u32(buf + 0x2C) if buf else '-', 'sent', u32(buf + 0x34) if buf else '-')]
        for name, o in [('player', pl)] + [('partner', o) for o in objs]:
            if o: f = u32(o + 0x1C) or 0; row.append((name, hex(o), 'id', hex(u32(o + 0x338) or 0), 'flags', hex(f), bits(f)))
        if row != seen:
            print(time.strftime('%H:%M:%S'), flush=True)
            for r in row: print('  ', *r, flush=True)
            seen = row
        time.sleep(0.25)
elif cmd == 'partner':      # the partner object (vtable 8202FD94, 82311730): +0x754 brain (82321488, think 823228C0), +0x760 target finder (823176C0, tick 82317C08 -> 82317720),
    # +0x770 the search sphere, +0x778 its target (an enemy's collision handle), +0x790 leader id, +0x840 order block (+0 order, +0xC character, +0x10 handle), +0x888 flags
    # (bit 3 free to think), partner records 828FF7A8[npc] (+9 think now), 828FFB98[npc] made; 828F9548 the map's route table (LndRoute, 0x94 rows), 82716BA0 1 = online
    import time
    seen = None
    for _ in range(int(float(sys.argv[2]) * 4) if len(sys.argv) > 2 else 1):
        objs = [h for h in find(0x8202FD94) if h < 0x80000000]
        rows = []
        for o in objs:
            npc = u16(o + 0x78E) or 0
            rec = u32(0x828FF7A8 + 4 * npc) if npc < 72 else 0
            brain, finder, order = u32(o + 0x754) or 0, u32(o + 0x760) or 0, u32(o + 0x840) or 0
            route = u32(0x828F9548) or 0
            rows.append((hex(o), npc, hex(u32(o + 0x790) or 0), hex(u32(o + 0x798) or 0), 'pos', tuple(f32s(o + 0x114, 3) or ()),
                         'sphere', hex(u32(o + 0x770) or 0), 'target', (read(o + 0x778, 8) or b'').hex(), 'flags', hex(u32(o + 0x888) or 0),
                         'radius', tuple(f32s(o + 0x7FC, 2) or ()), 'order', (read(order, 0x20) or b'').hex(' ', 4) if order else '-',
                         'brain', (read(brain, 0x30) or b'').hex(' ', 4) if brain else '-', 'finder', (read(finder, 0x1C) or b'').hex(' ', 4) if finder else '-',
                         'record', (read(rec, 0x10) or b'').hex(' ') if rec else '-', 'made', (read(0x828FFB98 + npc, 1) or b'').hex(),
                         'route', hex(route), (read(route, 8) or b'').hex(' ', 4) if route else '-', 'mode', u32(0x82716BA0), 'apc', hex(u32(0x828FFC30) or 0), hex(u32(0x828FFC4C) or 0)))
        if rows != seen:
            print(time.strftime('%H:%M:%S'), len(rows), 'partner(s)', flush=True)
            for r in rows:
                print('  ', *r, flush=True)
            seen = rows
        time.sleep(0.25)
