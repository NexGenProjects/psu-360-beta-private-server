"""Syntheses over the change of the imported boards' materials (added 2026-12-26). run.sh starts it. usage: boardsbot.py <account> <host> <rows file> before | after | back
before (the old server): two imported boards and one of the beta's own are begun, a fourth lies in the mag with its photons. after (the new one): the first is finished, the other two are cancelled,
the fourth wants AOTI's other materials, takes them, gives them back, is made. One more is left running for `back`: the old server again, which must still know it."""
import os, sys
MODE = sys.argv.pop(); HERE_ = os.path.dirname(os.path.abspath(__file__)).replace(os.sep, '/') + '/../testunused/unusedbot.py'; s_ = open(HERE_, encoding='utf-8').read(); sys.argv.append('off')
s_ = s_.replace('os.path.abspath(__file__)', repr(HERE_), 1); exec(compile(s_[:s_.index("if MODE in ('fight'")].replace('MODE = sys.argv.pop(); ', 'sys.argv.pop(); ', 1), 'unusedbot', 'exec'))
import json, re, struct, time
B_DB, B_KEEP = os.environ.get('BOARDS_DB', ''), os.environ['BOARDS_KEEP']; B_RUN, B_STOP, B_OWN, B_LIES, B_LAST = '0d0a0700', '0d0a0c00', '0d010000', '0d0a1200', '0d0a1f00'; B_PHOTON = 0x07010300
B_NEED = lambda b, only=4: {int(m['item'], 16): m['count'] for m in RECIPE[b]['materials'][:only] if m['how']}


def begin_here(first):
    global A
    A = Player(1); A.xuid = json.load(open(B_KEEP))['xuid']; login(A, first)


def mag(kind, code=0, item_id=0, n=1, many=0):
    q = packet(0x13, 0x0F, 104); q[0x2C:0x34] = struct.pack('<IHH', A.gid, kind, n & 0xFFFF); q[0x38:0x3C] = struct.pack('<I', many); q[0x44:0x48] = struct.pack('<I', item_id)
    q[0x48:0x54] = struct.pack('<I', item_id) + struct.pack('>I', code) + struct.pack('<I', 1); A.send(q); A.drain(.4)


def now():
    """(the jobs by slot, the boards by slot, what the mag's storage holds)"""
    time.sleep(3.8); a = A.account(); boards = [bytes(__import__('base64').b64decode(b))[4:8].hex() if b else None for b in a['MagBoards']]
    return a['MagBoardJobs'], boards, {x['Code'] & 0xFFFFFFFF: sum(y['Count'] for y in a['MagStored'] if y['Code'] == x['Code']) for x in a['MagStored']}


def begin(slot, code=B_PHOTON): mag(6, many=slot, n=slot); mag(3, code, 0, n=0); mag(11, n=0, many=1)
def cancel(slot): mag(6, many=slot, n=slot); mag(12, n=slot)
def total(*needs): return {k: sum(n.get(k, 0) for n in needs) for k in set().union(*needs)}


def finish(slot):
    """The time of a synthesis is over: its finish moved into the past where the server keeps it"""
    job = now()[0][slot]; f = job.split(); new = ' '.join(f[:2] + ['638000000000000000'] + f[3:]); A.g.close(); time.sleep(4)
    if B_DB:
        import mission_drops as D
        m = D.Mongo('127.0.0.1', 49709); done = 0
        for coll in m.collections(B_DB + '-Mags'):
            for d in m.find(B_DB + '-Mags', coll):
                bs = d.get('boards') or []
                if any(b.get('job') == job for b in bs):
                    for i, b in enumerate(bs):
                        if b.get('job') == job: m.cmd(B_DB + '-Mags', [('update', coll), ('updates', [{'q': {'_id': d['_id']}, 'u': {'$set': {'boards.%d.job' % i: new}}}])]); done += 1
        if done != 1: fail('the synthesis is not in the database (%d)' % done)
    path = os.path.join(DATA, 'accounts', A.xuid + '.json'); s = open(path, encoding='utf-8-sig').read(); s = re.sub(r'"SaveNumber":(\d+)', lambda m: '"SaveNumber":%d' % (int(m[1]) + 100), s); open(path, 'w', encoding='utf-8').write(s.replace(job, new)); login(A, False); A.drain(.4)


def take(slot, code): mag(7, many=slot, n=0); mag(13, code, n=0, many=1); time.sleep(3.8); return have(A, '%08x' % code)


B_PRODUCT = lambda b: int(RECIPE[b]['product'], 16)
if MODE == 'before':
    own = B_NEED(B_OWN); photons = {B_PHOTON: 7}; mats = total(photons, photons, photons, own); names = {int(m['item'], 16): m['name'] for r in RECIPE.values() for m in r['materials']}
    bag = [(0x7000 + i, int(b, 16), 1, RECIPE[b]['board_name']) for i, b in enumerate((B_RUN, B_STOP, B_OWN, B_LIES))] + [(0x7010 + i, c, n, names[c]) for i, (c, n) in enumerate(sorted(mats.items()))]
    A = make(1, bag); A.g.close(); time.sleep(4); login(A, False)      # a login starts in the own room, with the mag
    for i, code, n, nm in bag[4:]: mag(0, code, i, n=n)
    for i, code, n, nm in bag[:4]: mag(2, code, i, n=0xFFFF)
    for slot in (0, 1, 2): begin(slot)
    jobs, boards, held = now(); ok('begun with photons alone, one of the beta\'s own with its four; a fourth board lies there with 7 photons', all(jobs[:3]) and not jobs[3] and boards[:4] == [B_RUN, B_STOP, B_OWN, B_LIES] and held == photons, (jobs[:4], boards[:4], held))
    json.dump({'jobs': jobs[:4], 'xuid': A.xuid}, open(B_KEEP, 'w')); A.g.close()
elif MODE == 'after':
    begin_here(False); jobs, boards, held = now(); ok('the same three run on, nothing is lost', jobs[:4] == json.load(open(B_KEEP))['jobs'] and boards[:4] == [B_RUN, B_STOP, B_OWN, B_LIES] and (B_DB or held == {B_PHOTON: 7}), (jobs[:4], boards[:4], held))
    # with a database the save has the mag's goods only once the mag was opened: the next line counts them
    finish(0); x = take(0, B_PRODUCT(B_RUN)); jobs, boards, held = now(); ok('begun with photons alone, finished now: %s is in the bag, its board spent, nothing more taken' % RECIPE[B_RUN]['product_name'], len(x) == 1 and x[0].get('Element') == 1 and not jobs[0] and boards[0] is None and held == {B_PHOTON: 7}, (x, jobs[:4], boards[:4], held))
    cancel(1); jobs, boards, held = now(); ok('begun with photons alone, cancelled now: its 7 photons back and no more; the board stays', not jobs[1] and boards[1] == B_STOP and held == {B_PHOTON: 14}, held)
    cancel(1); held = now()[2]; ok('   once only', held == {B_PHOTON: 14}, held)
    cancel(2); jobs, boards, held = now(); ok('the beta\'s own board, cancelled: all it took', not jobs[2] and boards[2] == B_OWN and held == total({B_PHOTON: 14}, B_NEED(B_OWN)), held)
    begin(3); jobs, boards, again_ = now(); ok('the board that lay there does not begin with photons alone, and keeps', not jobs[3] and boards[3] == B_LIES and again_ == held, (jobs[3], again_))
    need = B_NEED(B_LIES); extra = total({k: v * 2 for k, v in need.items() if k != B_PHOTON}, {k: 1 for k in need if k != B_PHOTON}); names = {int(m['item'], 16): m['name'] for r in RECIPE.values() for m in r['materials']}
    A.g.close(); time.sleep(4); path = os.path.join(DATA, 'accounts', A.xuid + '.json'); s = open(path, encoding='utf-8-sig').read(); s = re.sub(r'"SaveNumber":(\d+)', lambda m: '"SaveNumber":%d' % (int(m[1]) + 100), s); goods = [(0x7100 + i, c, n, names[c]) for i, (c, n) in enumerate(sorted(extra.items()))] + [(0x7200, int(B_LAST, 16), 1, RECIPE[B_LAST]['board_name']), (0x7201, B_PHOTON, 7, 'Ban-photon')]
    open(path, 'w', encoding='utf-8').write(re.sub(r'"Items":\[', lambda m: '"Items":[' + ','.join(item_line(*b) for b in goods) + ',', s, count=1)); login(A, False)
    for i, code, n, nm in goods: mag(2 if code >> 24 == 0x0D else 0, code, i, n=0xFFFF if code >> 24 == 0x0D else n)
    start = now()[2]; begin(3); jobs, boards, held = now(); less = {k: start[k] - held.get(k, 0) for k in start if start[k] != held.get(k, 0)}; ok('with AOTI\'s four it begins, and takes those: ' + ', '.join('%d %s' % (v, names[k]) for k, v in need.items()), jobs[3] and less == need, (jobs[3], less, start))
    cancel(3); held = now()[2]; ok('   cancelled: all four back', held == start, (held, start)); begin(3); finish(3); x = take(3, B_PRODUCT(B_LIES)); jobs, boards, held = now(); ok('   begun again and finished: %s is in the bag' % RECIPE[B_LIES]['product_name'], len(x) == 1 and not jobs[3] and boards[3] is None and total(held, need) == start, (x, held))
    k = boards.index(B_LAST) if B_LAST in boards else -1; begin(k); jobs, boards, held = now(); ok('one more is left running', k >= 0 and jobs[k] and boards[k] == B_LAST, (k, jobs[:5], boards[:5])); json.dump({'slot': k, 'xuid': A.xuid}, open(B_KEEP, 'w')); A.g.close()
else:
    k = json.load(open(B_KEEP))['slot']; begin_here(False); finish(k); x = take(k, B_PRODUCT(B_LAST)); ok('begun on the new server, finished on the old one: %s is in the bag' % RECIPE[B_LAST]['product_name'], len(x) == 1, (x, now()[:2]))
print('PASS' if all(checks) else 'FAIL', len([x for x in checks if x]), 'of', len(checks))
