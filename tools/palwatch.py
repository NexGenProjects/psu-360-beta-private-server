"""Records the game's own palette from its memory while the creator plays (read only, dev tool, never shipped).
Waits for the emulator, then every quarter second reads the local player (828F93C0), its item container (player +0x25C: +4, +8 -> list of
{id, item} at +4, count at +0x1E4, as 8224C478 walks it), each item's palette bytes (+0x22 bag number, +0x23 palette rows) and the bag image
([828F8744] +0x90: +0xC the six palette item codes, +0x144 items of 0x24 with +1 palette rows). A line goes to palwatch.log each time any of
it changes, with the same clock as server.log, so the moment the palette empties lines up with what the server sent.
usage: python -I tools/palwatch.py [log path] [minutes]"""
import ctypes, datetime, os, struct, sys, time
from ctypes import wintypes as w

PROCESS = 'xenia_canary_netplay.exe'
BASE = 0x100000000
READ = 0x0010 | 0x0400
LOCAL_PLAYER, BAG_HOLDER = 0x828F93C0, 0x828F8744
k = ctypes.WinDLL('kernel32', use_last_error=True)
k.OpenProcess.restype = w.HANDLE
k.OpenProcess.argtypes = [w.DWORD, w.BOOL, w.DWORD]
k.ReadProcessMemory.argtypes = [w.HANDLE, ctypes.c_uint64, ctypes.c_void_p, ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
k.GetExitCodeProcess.argtypes = [w.HANDLE, ctypes.POINTER(w.DWORD)]
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.environ['LOCALAPPDATA'], 'PSUPrivateServer', 'palwatch.log')
MINUTES = float(sys.argv[2]) if len(sys.argv) > 2 else 115


def find_pid():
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
    return None


H = None


def read(addr, n):
    if not addr or addr >= 0x100000000 - n:
        return None
    b = ctypes.create_string_buffer(n)
    got = ctypes.c_size_t()
    if not k.ReadProcessMemory(H, BASE + addr, b, n, ctypes.byref(got)) or got.value != n:
        return None
    return b.raw


def u32(a):
    b = read(a, 4)
    return struct.unpack('>I', b)[0] if b else 0


def alive():
    code = w.DWORD()
    return k.GetExitCodeProcess(H, ctypes.byref(code)) and code.value == 259


def snapshot():
    """(short text that changes when the palette does, raw detail for decoding later)"""
    player = u32(LOCAL_PLAYER)
    if not player:
        return 'no player', ''
    box = u32(player + 0x25C)
    c4, c8 = (u32(box + 4), u32(box + 8)) if box else (0, 0)
    count = u32(c8 + 0x1E4) if c8 else 0
    items, raw = [], []
    if c8 and count <= 60:
        pairs = read(c8 + 4, count * 8) or b''
        for n in range(len(pairs) // 8):
            iid, obj = struct.unpack_from('>II', pairs, n * 8)
            body = read(obj, 0x30) if 0x30000000 <= obj < 0xA0000000 else None
            if body:
                items.append('%x:%02x/%02x' % (iid, body[0x22], body[0x23]))
                raw.append('%x@%08x %s' % (iid, obj, body.hex()))
            else:
                items.append('%x:%08x' % (iid, obj))
    holder = u32(BAG_HOLDER)
    bag = u32(holder + 0x90) if holder else 0
    codes, marks = '-', '-'
    if bag:
        head = read(bag, 0x24) or b''
        if head:
            codes = ' '.join('%08x' % struct.unpack_from('>I', head, 0xC + r * 4)[0] for r in range(6))
            n = min(head[0], 60)
            body = read(bag + 0x144, n * 0x24) or b''
            marks = ' '.join('%x:%02x' % (struct.unpack_from('<I', body, i * 0x24 + 4)[0], body[i * 0x24 + 1])
                             for i in range(len(body) // 0x24) if body[i * 0x24 + 1])
    hands = read(player + 0x5C4, 0x40)
    text = ('player %08x box %08x/%08x/%08x items %d [%s] | bag %08x palette items [%s] rows [%s]'
            % (player, box, c4, c8, count, ' '.join(items), bag, codes, marks))
    return text, 'hands ' + (hands.hex() if hands else '-') + '\n    ' + '\n    '.join(raw)


def main():
    global H
    log = open(OUT, 'a', encoding='utf-8', buffering=1)
    stamp = lambda: datetime.datetime.now().strftime('%H:%M:%S.%f')[:-3]
    log.write('%s palwatch waiting for the game\n' % stamp())
    end = time.time() + MINUTES * 60
    while time.time() < end:
        pid = find_pid()
        if not pid:
            time.sleep(2)
            continue
        H = k.OpenProcess(READ, False, pid)
        log.write('%s game found (pid %d)\n' % (stamp(), pid))
        last = None
        while alive() and time.time() < end:
            try:
                text, raw = snapshot()
            except Exception as e:      # memory moving under us during a load
                text, raw = 'read failed: %s' % e, ''
            if text != last:
                log.write('%s %s\n    %s\n' % (stamp(), text, raw))
                last = text
            time.sleep(0.25)
        k.CloseHandle(H)
        log.write('%s game closed\n' % stamp())
        return


main()
