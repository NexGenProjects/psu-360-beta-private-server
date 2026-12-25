"""The market when something goes wrong around it (added 2026-12-25), on MongoDB through a small proxy: the server killed right after an item was stored, put out and
sold; a purchase and a putting out MongoDB took without ever answering; a visitor reading the room while its owner begins a synthesis; a login packet alone while
the owner plays; a run without the database; MongoDB silent as the first player comes in; a visit between a crash and the owner's return with a newer copy on their PC.
Everything is counted before and after, as roomshopbot.py does, whose players and counting it uses.
usage: python roomfaultbot.py <PSUPrivateServer.exe> <account json holding a character> <first of 5 free ports> <work folder> <database that starts with PSUCopy>"""
import os, sys, threading, time, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
sys.argv = sys.argv[:5] + ['--mongo', sys.argv[5]]
exec(compile(open(os.path.join(HERE, 'roomshopbot.py'), encoding='utf-8').read().split('\ndef play():')[0], 'roomshopbot.py', 'exec'))
PROXY, REAL = PORT + 4, MONGO
silent, trap, sprung = threading.Event(), [None], []
BOARD, BASE = 0x0D050F00, 0x070C0000


def pump(a, b, asks, state):
    try:
        while True:
            d = a.recv(1 << 20)
            if not d: break
            while silent.is_set(): time.sleep(0.02)
            if asks and trap[0] and all(w in d for w in trap[0]): trap[0] = None; sprung.append(time.time()); state['mute'] = True      # MongoDB gets it, its answer never comes
            if not asks and state.get('mute'): continue
            b.sendall(d)
    except OSError: pass
    for s in (a, b):
        try: s.close()
        except OSError: pass


def proxy():
    l = socket.socket(); l.bind(('127.0.0.1', PROXY)); l.listen(64)
    while True:
        c, _ = l.accept(); m = socket.create_connection(('127.0.0.1', REAL)); state = {}
        for x in ((c, m, True, state), (m, c, False, state)): threading.Thread(target=pump, args=x, daemon=True).start()


threading.Thread(target=proxy, daemon=True).start()


def start(port=PROXY):
    global MONGO
    MONGO = port
    try: server.start()
    finally: MONGO = REAL
    time.sleep(1)
    if port == PROXY and 'player data: json files' in log(): raise SystemExit('the server gave up on the test database')


def log(): return open(WORK + '/server.log', encoding='utf-8', errors='replace').read()
def shut(): server.kill(); os.replace(WORK + '/server.log', WORK + '/server.%d.log' % time.time())
def same(what): got = totals(); check(what, got == before, got, before)


try:
    seed(); warm()
    a = load(OWNER); c = a['Characters'][0]
    c['Items'] += [dict(Id=0x1201, Code=BOARD, Count=1, Type=0x0D, Name='[B] Grinder C', Technics=[]), dict(Id=0x1202, Code=BASE, Count=9, Type=7, Name='Grinder Base C', Technics=[])]
    store(OWNER, a)
    start()
    for x in NAMES: Player(x).close()
    before = totals()
    o = Player(OWNER); o.go(OWNER); b = Player(BERT); b.go(OWNER)
    keep = lambda i, code, n: o.item(0, n, item_id=i, block=struct.pack('<I', i) + struct.pack('>I', code) + struct.pack('<I', n) + bytes(20))

    # ---- killed at once
    keep(0x1106, MATE, 10); m = put(o, MATE, 10, 100); at = b.ask(m, 4); check('stored, put out, sold', b.answer(at) == 1)
    server.kill(); os.remove(WORK + '/server.log')
    k = saved(); check('the server killed at that moment: the item is out of the bag', not any(i[0] == MATE for i in k[OWNER][0]), k[OWNER])
    start(); [Player(x).close() for x in NAMES]; same('and nothing is there twice, or gone')

    # ---- a purchase MongoDB took without an answer
    o = Player(OWNER); o.go(OWNER); b = Player(BERT); b.go(OWNER)
    trap[0] = (b'update', b'sales', b'buyerName'); at = b.ask(m, 2); t = time.time()
    check('the game is told it is sold out while nobody knows', b.answer(at) == 0 and sprung, sprung)
    p, _ = b.wait('0106', at, 40)
    check('it comes %.0f s later, once MongoDB can be asked again' % (time.time() - t), p)
    check('and the shop shows it gone', slots(b.look())[m] == (MATE, 4, 100), slots(b.seen))
    same('paid once, handed over once')
    b.ask(m, 1); time.sleep(1); same('the next purchase is an ordinary one')

    # ---- putting out, taken without an answer; the owner goes on at once
    keep(0x1104, PHOTON, 50); stock, _ = o.lists()
    trap[0] = (b'update', b'shop', b'storage'); o.item(0x11, [k for k, _ in stock].index(PHOTON), 10, 20); keep(0x1105, PHOTON, 99)
    end = time.time() + 60
    while len(sprung) < 2 and time.time() < end: time.sleep(0.2)
    time.sleep(12)
    stock, shop = o.lists(); check('the storage and the shop say the same afterwards', (PHOTON, 20, 10) in slots(shop).values(), stock, slots(shop)); same('nothing doubled by what the owner did meanwhile')
    trap[0] = (b'update', b'shop', b'storage'); spot = next(k for k, v in slots(shop).items() if v[0] == PHOTON); o.act(0x11, spot); time.sleep(14)
    stock, shop = o.lists(); check('the same with taking back', len(sprung) == 3 and spot not in slots(shop), sprung, slots(shop)); same('whole')

    # ---- a login alone
    l = socket.create_connection(('127.0.0.1', PORT + 2), 5); message(l); q = packet(2, 0x19, 100); q[0x2C:0x3D] = ('X' + OWNER).encode(); l.sendall(q); message(l)
    n = put(o, PHOTON, 5, 10); l.close(); check('somebody sends a login for the owner: they still sell', n is not None); same('whole')

    # ---- a visitor reads while a synthesis begins
    keep(0x1202, BASE, 9); o.item(2, 0xFFFF, item_id=0x1201, block=struct.pack('<I', 0x1201) + struct.pack('>I', BOARD) + struct.pack('<I', 1) + bytes(20)); time.sleep(1)
    def mag(): return mongo({'find': NAMES[OWNER], 'filter': {}, '$db': DB + '-Mags'})['cursor']['firstBatch'][0]
    going = [True]
    def reads():
        while going[0]: b.act(7); b.act(0x0C, 0, 0); time.sleep(0.004)
    t = threading.Thread(target=reads); t.start()
    try:
        for i in range(40):
            o.item(6, 0); o.item(11, 0, many=1); o.act(7); time.sleep(0.12)
            d = mag(); have = sum(x['count'] for x in d['storage'] if int(x['item'], 16) == BASE)
            if have != 8 or not d['boards'][0].get('job'): raise SystemExit('round %d: begun, but %d left and the job is %r' % (i, have, d['boards'][0].get('job')))
            o.item(12, 0); time.sleep(0.12)
            d = mag(); have = sum(x['count'] for x in d['storage'] if int(x['item'], 16) == BASE)
            if have != 9 or d['boards'][0].get('job'): raise SystemExit('round %d: called off, but %d there and the job is %r' % (i, have, d['boards'][0].get('job')))
    finally: going[0] = False; t.join()
    check('40 syntheses begun and called off while a visitor read the boards and the room without a pause', True)
    before = totals()

    # ---- a run without the database
    shut(); start(1)
    check('MongoDB is away', 'player data: json files' in log())
    o = Player(OWNER); o.go(OWNER); b = Player(BERT); b.go(OWNER)
    check('the shop is shut and empty for that run', not slots(b.look()) and b.buy(m, 1, price=100, look=False) == 0)
    o.item(0x11, 0, 5, 1); time.sleep(1); check('and nothing goes into a second one', not slots(o.lists()[1]))
    shut(); start(); [Player(x).close() for x in NAMES]; same('with the database again, all is there')

    # ---- MongoDB silent as the first player comes in
    shut(); start(); silent.set(); t = time.time()
    try:
        g = []
        th = threading.Thread(target=lambda: g.append(Player(ANNA)), daemon=True); th.start(); th.join(170)
    finally: silent.clear()
    check('MongoDB silent from before the first player on: they get in (%.0f s)' % (time.time() - t), g and not th.is_alive())
    time.sleep(6); b = Player(BERT); b.go(OWNER); check('and once it answers every room is known', slots(b.look()), slots(b.seen)); same('whole')

    # ---- the server lost the owner's last save, their PC has it, and somebody visits first
    b.close(); shut(); start()
    # copies are for the host's own address: the launcher asks the API as here
    api = lambda body=None: urllib.request.urlopen(urllib.request.Request('http://127.0.0.1:%d/psu/save-copy' % PORT, data=body), timeout=20).read()
    early = {x: open(path(x), encoding='utf-8').read() for x in NAMES}; old = json.loads(early[OWNER])
    o = Player(OWNER); o.go(OWNER); o.act(0x0A, 0, 0); q = packet(2, 0x37, 52); q[0x2C] = 1; q[0x30:0x32] = struct.pack('<H', 1235); o.g.sendall(q); time.sleep(settle)
    copies = api(); check('the PC has a copy', OWNER.encode() in copies)
    o.close(); time.sleep(settle)
    shut()
    newest = load(OWNER); check('the room is locked with 1234 in it', newest['Characters'][0]['RoomLock'] == 1234)
    lost = json.loads(early[OWNER]); store(OWNER, lost)
    doc = {'findAndModify': 'PSU', 'query': {'_id': OWNER}, 'update': {'$set': {'saveNumber': 5, 'characters.0.roomLock': -1}}, '$db': DB}; mongo(doc)
    lost['SaveNumber'] = 6; store(OWNER, lost)
    start(); b = Player(BERT); b.go(OWNER); time.sleep(settle)
    check('visited while the server has only the old save: its number stays', load(OWNER)['SaveNumber'] == 6 and load(OWNER)['Characters'][0]['RoomVisitors'], load(OWNER)['SaveNumber'])
    api(copies); o = Player(OWNER); time.sleep(settle)
    check('the owner comes back with the copy of their PC: that is the one that counts', load(OWNER)['Characters'][0]['RoomLock'] == 1234)
    same('whole')
    print('roomfaultbot: all %d checks passed' % checks)
finally:
    silent.clear(); server.kill(); drop()
