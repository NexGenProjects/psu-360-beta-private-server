"""A player's mag on MongoDB when the database is slow, silent or stopped, and a synthesis called off (added 2026-12-25). Starts its own server and a small proxy
between it and the test database: the proxy can hold one answer back longer than the server waits (5 s), or let nothing through at all.
usage: python tools/mongobot.py <PSUPrivateServer.exe> <account json holding a character> <first of 5 free ports> <work folder> <database that starts with PSUCopy>
PSU_MONGO: the test database's address (mongodb://127.0.0.1:49709 when not given); the live one on 27017 is refused."""
import base64, os, shutil, socket, struct, subprocess, sys, threading, time

EXE, SRC, PORT, WORK, DB = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4], sys.argv[5]
MONGO = int(os.environ.get('PSU_MONGO', 'mongodb://127.0.0.1:49709').rsplit(':', 1)[1].strip('/'))
if MONGO == 27017 or not DB.startswith('PSUCopy'): raise SystemExit('only a test database, PSUCopy..., on the test server')
os.environ.update(PSU_LOGIN_PORT=str(PORT + 2), PSU_GAME_PORT=str(PORT + 3), PSU_TEST_ACCOUNTS=WORK + '/accounts')
BOARD, BASE, MATE = 0x0D050F00, 0x070C0000, 0x03010000      # [B] Grinder C needs one Grinder Base C, 15 minutes

# ---- the proxy
hold, silent = threading.Event(), threading.Event()
held = []


def pump(a, b, answers):
    try:
        while True:
            d = a.recv(65536)
            if not d: break
            while silent.is_set(): time.sleep(0.05)
            if answers and hold.is_set():
                hold.clear(); held.append(time.time()); time.sleep(7)
            b.sendall(d)
    except OSError: pass
    for s in (a, b):
        try: s.close()
        except OSError: pass


def proxy():
    l = socket.socket(); l.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1); l.bind(('127.0.0.1', PORT + 4)); l.listen(64)
    while True:
        c, _ = l.accept(); m = socket.create_connection(('127.0.0.1', MONGO))
        for x in ((c, m, False), (m, c, True)): threading.Thread(target=pump, args=x, daemon=True).start()


threading.Thread(target=proxy, daemon=True).start()


# ---- the database, to look into and to drop
def benc(doc):
    out = b''
    for k, v in doc.items():
        n = k.encode() + b'\0'
        if isinstance(v, bool): out += b'\x08' + n + bytes([v])
        elif isinstance(v, str): b = v.encode() + b'\0'; out += b'\x02' + n + struct.pack('<i', len(b)) + b
        elif isinstance(v, int): out += b'\x10' + n + struct.pack('<i', v)
        else: out += b'\x03' + n + benc(v)
    return struct.pack('<i', len(out) + 5) + out + b'\0'


def bdec(b, at=0, array=False):
    end, out = at + struct.unpack_from('<i', b, at)[0] - 1, {}
    at += 4
    while at < end:
        t, z = b[at], b.index(b'\0', at + 1); k, at = b[at + 1:z].decode(), z + 1
        if t == 1: v = struct.unpack_from('<d', b, at)[0]; at += 8
        elif t == 2: n = struct.unpack_from('<i', b, at)[0]; v = b[at + 4:at + 3 + n].decode(); at += 4 + n
        elif t in (3, 4): v = bdec(b, at, t == 4); at += struct.unpack_from('<i', b, at)[0]
        elif t == 7: at += 12; v = None
        elif t == 8: v = bool(b[at]); at += 1
        elif t in (9, 0x11, 0x12): v = struct.unpack_from('<q', b, at)[0]; at += 8
        elif t == 10: v = None
        elif t == 16: v = struct.unpack_from('<i', b, at)[0]; at += 4
        else: raise SystemExit('bson type %d' % t)
        out[k] = v
    return list(out.values()) if array else out


def mongo(cmd):
    s = socket.create_connection(('127.0.0.1', MONGO), 5); s.settimeout(60)
    b = struct.pack('<i', 0) + b'\0' + benc(cmd)
    s.sendall(struct.pack('<iiii', len(b) + 16, 1, 0, 2013) + b)
    def exact(n):
        r = b''
        while len(r) < n: r += s.recv(n - len(r)) or sys.exit('mongod hung up')
        return r
    r = bdec(exact(struct.unpack('<i', exact(4))[0] - 4), 17); s.close()
    if not r.get('ok'): raise SystemExit('mongod: %s' % r.get('errmsg'))
    return r


def drop():
    for d in mongo({'listDatabases': 1, 'nameOnly': True, '$db': 'admin'})['databases']:
        if d['name'] == DB or d['name'].startswith(DB + '-'): mongo({'dropDatabase': 1, '$db': d['name']})


# ---- the server
proc = None
def start():
    global proc
    proc = subprocess.Popen([EXE, '--server'], env=dict(os.environ, MELTY_NET_DIR=os.path.abspath(WORK)), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    for _ in range(1200):
        try: socket.create_connection(('127.0.0.1', PORT + 3), 1).close(); return
        except OSError: time.sleep(0.1)
    raise SystemExit('the server never listened')
def stop(): proc.kill(); proc.wait(180)
def log(): return open(WORK + '/server.log', encoding='utf-8', errors='replace').read()


shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK + '/accounts'); os.makedirs(WORK + '/game'); drop()
open(WORK + '/server.ini', 'w').write('mongo_uri = mongodb://127.0.0.1:%d\nmongo_db = %s\ngame_dir = %s\napi_port = %d\npatch_port = %d\nlogin_port = %d\ngame_port = %d\n'
                                      % (PORT + 4, DB, os.path.abspath(WORK + '/game').replace('\\', '/'), PORT, PORT + 1, PORT + 2, PORT + 3))
sys.argv = [sys.argv[0], SRC]
text = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'twicebot.py'), encoding='utf-8').read()
exec(compile(text.split('\none = Player()')[0].replace("c.update(Slot=0,", "c.update(Slot=0, Items=[dict(Id=0x1101 + i, Code=k, Count=n, Type=k >> 24, Name=w, Technics=[]) for i, (k, n, w) in enumerate(((BOARD, 1, '[B] Grinder C'), (BASE, 3, 'Grinder Base C'), (MATE, 9, 'Monomate')))],"), 'twicebot.py', 'exec'))


def item(p, kind, code=0, item_id=0, n=1, many=0):
    q = packet(0x13, 0x0F, 104)
    q[0x2C:0x34] = struct.pack('<IHH', p.gid, kind, n & 0xFFFF); q[0x38:0x3C] = struct.pack('<I', many); q[0x44:0x48] = struct.pack('<I', item_id)
    q[0x48:0x54] = struct.pack('<I', item_id) + struct.pack('>I', code) + struct.pack('<I', 1)
    p.g.sendall(q)


def mag():
    """The mag document: (Meseta, {code: count}, [jobs])."""
    d = next(iter(mongo({'find': NAME, 'filter': {}, '$db': DB + '-Mags'})['cursor']['firstBatch']), {})
    goods = {}
    for i in d.get('storage', []): goods[int(i['item'], 16)] = goods.get(int(i['item'], 16), 0) + i['count']
    return int(d.get('meseta', 0)), goods, [(int(b['item'], 16), b.get('job') or '') for b in d.get('boards', [])]


def carried():
    d = mongo({'find': 'PSU', 'filter': {}, 'batchSize': 9, '$db': DB})['cursor']['firstBatch'][0]['characters'][0]
    return int(d['meseta']), {int(i['code']): i['count'] for i in d['items']}


NAME = c['Name']
try:
    for _ in range(15):      # a new database is filled at the first starts; on a slow disk the server gives up on it for that run
        start(); time.sleep(1); ok = 'player data: json files' not in log()
        if ok: break
        stop(); os.remove(WORK + '/server.log')
    assert ok, 'the test database is too slow'

    p = Player(); time.sleep(1)
    item(p, 0, BASE, 0x1102, n=3); item(p, 2, 0x0D010000, 0x1101, n=0xFFFF)      # the game says another board than the bag holds
    time.sleep(2)
    assert mag()[1:] == ({BASE: 3}, [(BOARD, '')]), mag()
    print('a board goes in as the bag has it, whatever the packet says')
    for k in range(4):
        item(p, 6, many=0, n=0); item(p, 11, n=0, many=1); time.sleep(1)
        m = mag(); assert m[1] == {BASE: 2} and m[2][0][1], ('started', m)
        item(p, 12, n=0); item(p, 12, n=0); time.sleep(1)
        m = mag(); assert m[1] == {BASE: 3} and not m[2][0][1], ('called off', m)
    print('a synthesis begun and called off four times, each time twice: 3 materials, no job left')

    assert p.put(1000) == 1000
    hold.set(); t = time.time(); p.put(100); late = time.time() - t
    assert held and late > 4.5, 'no answer was held back'
    time.sleep(3)
    assert p.put(10) == 1110 and p.put(1) == 1111, p.mag
    item(p, 0, MATE, 0x1103, n=9); time.sleep(6)      # the server asks again after a rest of 5 s
    assert p.put(0) == 1111; time.sleep(0.5)
    assert mag() == (1111, {BASE: 3, MATE: 9}, [(BOARD, '')]), mag()
    print('one answer 7 s late (the server waited %.1f s): every later answer is its own, 1111 Meseta and all goods' % late)

    silent.set(); p.g.settimeout(120); t = time.time(); got = p.put(200)
    assert got == 1311, got
    print('MongoDB silent: Meseta still goes in after %.0f s, out of the save' % (time.time() - t)); silent.clear()
    time.sleep(6)
    assert p.put(5) == 1316, p.mag
    assert mag()[0] == 1316 and mag()[1] == {BASE: 3, MATE: 9}, mag()
    print('it answers again: what went in meanwhile is in the mag document')

    silent.set(); assert p.put(50) == 1366; time.sleep(9); stop(); silent.clear()
    p.bye(); os.remove(WORK + '/server.log'); start(); time.sleep(1)
    assert 'player data: json files' not in log(), 'the restarted server gave up on the database'
    p = Player(); assert p.mag == 1366, p.mag; assert p.put(4) == 1370; p.bye(); time.sleep(6)
    assert mag()[0] == 1370 and carried()[0] == START - 1370 and mag()[1] == {BASE: 3, MATE: 9}, (mag(), carried())
    print('the server stopped while MongoDB was silent: nothing lost, %d carried and 1370 in the mag' % carried()[0])

    # ---- two characters of one name, and one made after another was deleted: each has a mag of its own (Storage.MagHome)
    first, second = XUID, 'feedfacecafe0202'
    def sign_in(xuid): globals()['XUID'] = xuid; return Player()
    def doc(folder): return next(iter(mongo({'find': folder, 'filter': {}, '$db': DB + '-Mags'})['cursor']['firstBatch']), None)
    a['Xuid'] = second; a['Characters'][0].update(Items=[dict(Id=0x1101, Code=MATE, Count=1, Type=3, Name='Monomate', Technics=[])], MagMeseta=0, Meseta=START)
    open(os.path.join(FOLDER, second + '.json'), 'w', encoding='utf-8').write(re.sub(r'/Date\((-?\d+)\)/', r'\\/Date(\1)\\/', json.dumps(a)))
    # as an older server left it: the document has no owner
    stop(); mongo({'findAndModify': NAME, 'query': {}, 'update': {'$unset': {'owner': ''}}, '$db': DB + '-Mags'}); assert 'owner' not in doc(NAME)
    os.remove(WORK + '/server.log'); start(); time.sleep(1)
    kept = [f for f in os.listdir(WORK + '/mag-backups') if 'before owners' in f]
    assert len(kept) == 1 and '"meseta":1370' in open(WORK + '/mag-backups/' + kept[0], encoding='utf-8').read(), kept
    p = sign_in(first); assert p.mag == 1370; time.sleep(0.5); assert doc(NAME)['owner'] == first + ':0', doc(NAME).get('owner')
    q2 = sign_in(second); assert q2.mag == 0, ('a namesake sees the other mag', q2.mag)
    assert q2.put(77) == 77 and p.put(3) == 1373
    item(q2, 0, MATE, 0x1101, n=1); time.sleep(1)
    assert doc(NAME)['meseta'] == 1373 and doc(NAME + '_2')['meseta'] == 77 and doc(NAME + '_2')['owner'] == second + ':0' and [i['count'] for i in doc(NAME + '_2')['storage']] == [1]
    p.bye(); q2.bye(); time.sleep(5); stop(); os.remove(WORK + '/server.log'); start(); time.sleep(1)
    assert not [f for f in os.listdir(WORK + '/mag-backups') if 'before owners' in f and f not in kept]
    q2 = sign_in(second); p = sign_in(first); assert (q2.mag, p.mag) == (77, 1373); q2.bye()
    print('two characters of one name: the old document stays with the first, the other has its own; the same after a restart; the documents from before are kept as a file, once')
    p.g.close(); time.sleep(1)
    old = Player.__init__
    def fresh(xuid):      # the character screen: a new character in the same slot, under the same name
        g = socket.create_connection((HOST, PORT + 2), 5); p = Player.__new__(Player); p.g = g; g.settimeout(20); p.recv()
        q = packet(2, 0x19, 100); q[0x2C:0x3D] = ('X' + xuid).encode(); g.sendall(q); p.gid, key = struct.unpack('<II', p.recv()[0x2C:0x34]); g.close()
        p.g = socket.create_connection((HOST, PORT + 3), 5); p.g.settimeout(20); p.recv()
        q = packet(2, 0x0D, 60); q[0x2C:0x34] = struct.pack('<II', p.gid, key); p.g.sendall(q); p.recv()
        q = packet(0x0D, 2, 324); q[0x30:0x144] = base64.b64decode(json.load(open(SRC, encoding='utf-8'))['Characters'][0]['Block']); p.g.sendall(q); time.sleep(1); p.g.close()
    fresh(first); time.sleep(1)
    p = sign_in(first); assert p.mag == 0, ('a new character got the deleted one\'s mag', p.mag); p.bye()
    assert doc(NAME)['meseta'] == 1373
    print('a new character of the same name in the same slot starts with an empty mag; the deleted one\'s stays in the database')

    # ---- a character made and played in a run without the database: with it, their mag goes in
    third = 'feedfacecafe0203'
    a['Xuid'] = third; a['Characters'][0].update(Name='NOBASE', MagKey=third + ':0:0000abcd', MagMeseta=31, MagStored=[dict(Id=0, Code=MATE, Count=2, Type=3, Name='Monomate', Technics=[])])
    open(os.path.join(FOLDER, third + '.json'), 'w', encoding='utf-8').write(re.sub(r'/Date\((-?\d+)\)/', r'\\/Date(\1)\\/', json.dumps(a)))
    p = sign_in(third); assert p.mag == 31, p.mag; assert p.put(1) == 32; time.sleep(1); p.bye()
    d = doc('NOBASE'); assert d['meseta'] == 32 and d['owner'] == third + ':0:0000abcd' and [i['count'] for i in d['storage']] == [2], d
    print('what a run without the database kept of a new mag goes into the database')
    print('mongo ok')
finally:
    silent.clear()
    if proc: stop()
    drop()
