"""Puts this PC's imports back into the game files after the DLC Importer's roll (added 2026-12-22). Dev tool, never shipped.

The roll (DLC Importer.exe pspi <game folder> --roll, and the end of a full pspi import; dlcimporter/Roll.cs) starts from the game's own
packs in DATA/DLC-PSPI/backup: with sheets/roll.json pspi_roll_motion 2 or 3 it writes ga_PlyCommon.nbl and ga_tbl.nbl again from those
copies with PSPI's rolls; with with_pspi_bar 0 it copies ga_window.nbl and ga_window_w.nbl back; with enabled 0 (or pspi_roll_motion 0)
it copies all four back. Whatever later tools added to those four packs is gone then. This runs those tools again, in order:

  1. partsinfo  ga_tbl.nbl's partsinfo.ynr from ga_PlyMakeCommon.nbl (the roll never touches that one; both copies must be the same, and
                clothes/add_pieces.py refuses to run while they differ). Only when ga_tbl's records are all in ga_PlyMakeCommon's.
  2. clothes    ~/psu-work/items/clothes/add_pieces.py clothes/plan.json --write: the clothes and CAST pieces (adds only what is missing).
  3. looks      ~/psu-work/items/looks/looks.py all: the AOTI faces and CAST heads; puts AOTI's selectable.ynr and features_male_2.ynf/.yng
                back into ga_tbl.nbl (ga_PlyMakeCommon.nbl, fa_PlyDrawResMaking.afs and xf_PlyDrawResParts.afs keep theirs), then checks.
  4. arts       tools/aoti_arts.py write: the AOTI skill arts' MotTbl rows in ga_tbl.nbl and ga_PlyCommon.nbl (their effects in
                xf_ItemTechAll.afs and moves in xf_PlyMotActDat.afs are not the roll's and stay).
  5. whips      ~/psu-work/items/weapons/py/whip_moves.py write: the whip and slicer MotTbl rows (12, 13) in both packs; then
                whip_moves.py check and aoti_arts.py check (which reads the whip arts' rows too, so it waits for this step).
  6. mag icons  ~/psu-work/items/mags/icons/icons.py write: AOTI's T-Mag / R-Mag icons in ga_window.nbl and ga_window_w.nbl.
  7. palette    ~/psu-work/items/mags/icons/palette_icons.py write (after icons.py): the same icons for the action palette HUD
               (ad_actionpallet002.xvr and interface.yncp in both packs).
  8. levels     tools/aoti_levels.py write (added 2026-12-22): PlyLevelParamData.ynr in ga_PlyCommon.nbl and ga_tbl.nbl as
               sheets/levels.json level_rules says (AOTI's 200 levels and 30 class levels, or the beta's own file).

Every step adds only what is missing. Before anything is written, every file a step may write is copied to
DATA/Roll reapply backup/<date-time>/. Then all eight steps run a second time and must change nothing (each one idempotent).
The scripts under ~/psu-work are scratch tools of this PC: the DLC Importer finds this file through dev.ini's sheets_dir and runs it
after every roll that is not --dry (dlcimporter/AfterRoll.cs); without them it only warns.

usage: python -I tools/reapply_after_roll.py [--data <DATA folder>] [--once]
       --data   another DATA folder (a test copy); the steps get it as PSU_DATA. Default: the game's DATA (tools/pc_items.py)
       --once   skip the second run
Exit code 1 when a step fails or the second run changed a file.
"""
import hashlib, os, shutil, subprocess, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
ITEMS = os.path.expanduser('~/psu-work/items').replace('\\', '/')
CLOTHES, CAST = ITEMS + '/clothes', ITEMS + '/cast_parts'
LOCK = ITEMS + '/parts.lock'      # held by whoever writes ga_tbl.nbl (clothes/NOTES.md)
TBL, MAKE, COMMON, WINDOW, WINDOW_W = 'ga_tbl.nbl', 'ga_PlyMakeCommon.nbl', 'ga_PlyCommon.nbl', 'ga_window.nbl', 'ga_window_w.nbl'
PARTS, MAKING, TECH, MOVES = 'xf_PlyDrawResParts.afs', 'fa_PlyDrawResMaking.afs', 'xf_ItemTechAll.afs', 'xf_PlyMotActDat.afs'
ROLLED = (COMMON, TBL, WINDOW, WINDOW_W)      # what the roll can put back (Roll.Install)
PY = [sys.executable, '-I', '-X', 'utf8']

# (name, files it may write, commands); a command None is the partsinfo step (in this process)
STEPS = [
    ('partsinfo', [TBL], [None]),
    ('clothes', [PARTS, TBL, MAKE], [PY + [CLOTHES + '/add_pieces.py', CLOTHES + '/plan.json', '--write']]),
    ('looks', [PARTS, TBL, MAKE, MAKING], [PY + [ITEMS + '/looks/looks.py', 'all']]),
    ('arts', [TECH, MOVES, TBL, COMMON], [PY + [HERE + '/aoti_arts.py', 'write']]),
    # aoti_arts.py check also reads the whip and slicer arts' rows, so both checks come after whip_moves.py write
    ('whips', [MOVES, TBL, COMMON], [PY + [ITEMS + '/weapons/py/whip_moves.py', 'write'], PY + [ITEMS + '/weapons/py/whip_moves.py', 'check'],
                                     PY + [HERE + '/aoti_arts.py', 'check']]),
    ('mag icons', [WINDOW, WINDOW_W], [PY + [ITEMS + '/mags/icons/icons.py', 'write']]),
    ('palette icons', [WINDOW, WINDOW_W], [PY + [ITEMS + '/mags/icons/palette_icons.py', 'write']]),
    ('levels', [COMMON, TBL], [PY + [HERE + '/aoti_levels.py', 'write'], PY + [HERE + '/aoti_levels.py', 'check']]),      # added 2026-12-22
]


def sha(path):
    if not os.path.exists(path):
        return None
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for block in iter(lambda: f.read(1 << 20), b''):
            h.update(block)
    return h.hexdigest()


def game_running():
    try:
        out = subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower()
    except OSError:
        return False
    return 'xenia_canary' in out      # as tools/pc_items.py game_running


def lock():
    while True:
        try:
            os.mkdir(LOCK)
            break
        except FileExistsError:
            print('waiting for', LOCK, flush=True)
            time.sleep(20)
    open(os.path.join(LOCK, 'who'), 'w').write('tools/reapply_after_roll.py (partsinfo.ynr of ga_tbl.nbl from ga_PlyMakeCommon.nbl)\n')


def partsinfo(data):
    """ga_tbl.nbl's partsinfo.ynr made the same as ga_PlyMakeCommon.nbl's, laid out by clothes/add_pieces.py's own pack writer."""
    sys.path.insert(0, CLOTHES)
    sys.path.insert(0, CAST)
    import add_pieces as AP
    from nblio import read, files, prs_pack_many
    rd = lambda n: open(os.path.join(data, n), 'rb').read()
    lock()
    try:
        tbl, make = rd(TBL), rd(MAKE)
        pt = {n: (b, o) for n, b, o in files(read(tbl))}['partsinfo.ynr']
        pm = {n: (b, o) for n, b, o in files(read(make))}['partsinfo.ynr']
        if pt[0] == pm[0] and sorted(pt[1]) == sorted(pm[1]):
            print('partsinfo: ga_tbl.nbl and ga_PlyMakeCommon.nbl already agree (%d records)' % len(AP.pi_records(pt[0])[2]))
            return
        rt = {r[:4] for r in AP.pi_records(pt[0])[2]}
        rm = {r[:4] for r in AP.pi_records(pm[0])[2]}
        if not rt <= rm:
            raise SystemExit('partsinfo: ga_tbl.nbl has %d records ga_PlyMakeCommon.nbl lacks: left alone' % len(rt - rm))
        new = AP.pack_changed(tbl, {'partsinfo.ynr': pm}, lambda body: prs_pack_many([body])[0])
        got = AP.check_pack(tbl, new, {'partsinfo.ynr'})['partsinfo.ynr']      # every other file and the pictures as they were
        assert got[0] == pm[0] and sorted(got[1]) == sorted(pm[1]), 'partsinfo read back differs'
        assert rd(TBL) == tbl, 'ga_tbl.nbl changed while building'
        tmp = os.path.join(data, TBL + '.new')
        open(tmp, 'wb').write(new)
        os.replace(tmp, os.path.join(data, TBL))
        assert rd(TBL) == new, 'ga_tbl.nbl read back differs'
        print('partsinfo: ga_tbl.nbl %d -> %d records (from ga_PlyMakeCommon.nbl), %d -> %d bytes' % (len(rt), len(rm), len(tbl), len(new)))
    finally:
        shutil.rmtree(LOCK, ignore_errors=True)


def run(data, label):
    """Every step once; returns {step: [files it changed]}, or raises on a failed step."""
    env = dict(os.environ, PSU_DATA=data)
    changed = {}
    for name, outs, cmds in STEPS:
        before = {f: sha(os.path.join(data, f)) for f in outs}
        print('--- %s: %s' % (label, name), flush=True)
        for cmd in cmds:
            if cmd is None:
                partsinfo(data)
                continue
            r = subprocess.run(cmd, env=env, cwd=os.path.dirname(cmd[len(PY)]))
            if r.returncode != 0:
                raise SystemExit('%s: %s failed (exit %d)' % (name, ' '.join(os.path.basename(c) for c in cmd[len(PY):]), r.returncode))
        changed[name] = [f for f in outs if sha(os.path.join(data, f)) != before[f]]
        print('%s: %s' % (name, ', '.join(changed[name]) if changed[name] else 'nothing changed'), flush=True)
    return changed


def main():
    args = sys.argv[1:]
    data = None
    if '--data' in args:
        data = args[args.index('--data') + 1]
    else:
        sys.path.insert(0, HERE)
        import pc_items
        data = pc_items.DATA
    data = os.path.abspath(data).replace('\\', '/')
    if not os.path.exists(os.path.join(data, TBL)):
        raise SystemExit('no ' + TBL + ' in ' + data)
    if game_running():
        raise SystemExit('close the game first')
    rolled = [f for f in ROLLED if os.path.exists(os.path.join(data, 'DLC-PSPI', 'backup', f))
              and sha(os.path.join(data, f)) == sha(os.path.join(data, 'DLC-PSPI', 'backup', f))]
    print('DATA:', data)
    print('packs as the roll left them (the same as DLC-PSPI/backup):', ', '.join(rolled) or 'none')
    # first: every file a step may write, copied aside
    keep = os.path.join(data, 'Roll reapply backup', time.strftime('%Y%m%d-%H%M%S'))
    os.makedirs(keep, exist_ok=True)
    for f in sorted({f for _, outs, _ in STEPS for f in outs}):
        shutil.copy2(os.path.join(data, f), os.path.join(keep, f))
        assert sha(os.path.join(keep, f)) == sha(os.path.join(data, f)), 'backup of ' + f + ' differs'
    print('backup:', keep, flush=True)
    first = run(data, 'run 1')
    again = {} if '--once' in args else run(data, 'run 2 (must change nothing)')
    print('=== changed by run 1:', {k: v for k, v in first.items() if v} or 'nothing')
    bad = {k: v for k, v in again.items() if v}
    if bad:
        print('=== NOT idempotent, run 2 changed:', bad)
        sys.exit(1)
    if again:
        print('=== run 2 changed nothing: every step idempotent')
    # last: the game must be able to walk every pack written (an entry step of 0 before the last one froze character select, 2026-12-22)
    outs = sorted({os.path.join(data, f) for _, o, _ in STEPS for f in o})
    sys.exit(subprocess.call([sys.executable, '-I', os.path.join(os.path.dirname(os.path.abspath(__file__)), 'pack_check.py')] + outs))


if __name__ == '__main__':
    main()
