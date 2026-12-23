"""Phantasy Star Universe (Xbox 360 full game) missions -> one JSON file, in the shape ~/psu-work/pspi/quests.py writes,
so tools/pspi_missions.py's block builder reads it unchanged (2026-12-21). Read-only on the game's files.

usage: python -I quests360.py <full game DATA folder> <beta DATA folder> [out.json]

A mission is one Quest/*.afs pack: quest_<lang>.nbl (quest.ynr, text.bin, text_result.bin, unit_title_*) and zone<NN>_<lang>.nbl
(set_r0.rel objects, enemy<NN>_<map>_r0.ynr enemy groups, text.bin, script.bin). The files are the beta's own big-endian layouts
(server/Data/ZoneFiles.cs writes the same): quest.ynr root = PSPI's quest.rel without its +8 kind word (so +8 is the quest id).
Enemy rows: su_EnemyLVTableZN.nbl (85 rows of 4 {u32 name index, u16 min, u16 max level}); its name indices follow the same list as
PSPI's program (pspi/quests.py NAMES; row 11 = Pannon/BelPannon, 19 Delsaban/Deljaban, 26 Sendillan, as the server's enemies.json).
Maps: xf_sn_<area code><map:04d>_00.nbl in DATA/Scene or DATA/Scene2 (the area table is the beta's, the same 24 codes).
"""
import collections, json, os, re, struct, sys, hashlib

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.append(os.path.join(os.path.dirname(HERE), 'pspi'))
sys.path.append(os.path.join(os.path.expanduser('~'), 'psu-work', 'pspi'))      # the PSPI reader (quests.py) this builds on
sys.path.append(os.path.join(os.path.dirname(HERE), '..', 'Melty', 'xenia-psu-private-emu', 'tools'))
import afs as AFS            # noqa: E402
import quests as Q           # noqa: E402  (PSPI reader: read_set, read_enemies, block_order, NAMES, AREAS, TYPES)
sys.path.insert(0, HERE)      # quests.py puts the live checkout's tools first: a copy of the repo would import that one's modules, not its own (2026-12-23)
NBL = None
LANG = 'ae'


def nbl_module():
    global NBL
    if NBL is None:
        import importlib.util
        p = os.path.join(os.path.expanduser('~'), 'Melty', 'xenia-psu-private-emu', 'tools', 'nbl.py')
        spec = importlib.util.spec_from_file_location('nbl', p)
        NBL = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(NBL)
    return NBL


class File(Q.File):
    """Big-endian: the 360's NMLB files. Pointer words are body offsets, rebased to the file like PSPI's."""
    def u16(self, o): return struct.unpack_from('>H', self.d, o)[0]
    def s16(self, o): return struct.unpack_from('>h', self.d, o)[0]
    def u32(self, o): return struct.unpack_from('>I', self.d, o)[0]
    def f32(self, o):
        v = struct.unpack_from('>f', self.d, o)[0]
        return round(v, 4) if v == v and abs(v) != float('inf') else None

    def key(self):
        b = bytearray(self.d)
        for o in self.ptrs:
            struct.pack_into('>I', b, o, (self.u32(o) - self.pos) & 0xFFFFFFFF)
        return hashlib.sha1(bytes(b)).hexdigest()


def package(data):
    """An NMLB package's files as File objects (pointers rebased)."""
    a = nbl_module().part(data)
    if a is None:
        return {}
    ptrs = sorted(a['ptrs'])
    out = {}
    for f in a['files']:
        s, e = f['pos'], f['pos'] + f['size']
        out[f['name']] = File(f['name'], a['body'][s:e], s, [x - s for x in ptrs if s <= x < e])
    return out


def text_lines(b):
    """text.bin: {u32 size, u32 8, u32 12, u32 offsets...} then UTF-16 lines; big-endian on the 360 (little on PSPI)."""
    if len(b) < 16:
        return []
    be = struct.unpack_from('>I', b, 4)[0] == 8
    e = '>' if be else '<'
    head = struct.unpack_from(e + 'I', b, 8)[0]
    first = struct.unpack_from(e + 'I', b, head)[0]
    out = []
    for i in range((first - head) // 4):
        o = struct.unpack_from(e + 'I', b, head + 4 * i)[0]
        k = o
        while k + 1 < len(b) and b[k:k + 2] != b'\0\0':
            k += 2
        out.append(b[o:k].decode('utf-16-be' if be else 'utf-16-le', 'replace'))
    return out


def read_enemies(F, lvtable):
    """enemy<zone>_<map>_r<v>.ynr (the beta's EnemyYnr): root {ptr groups, u32 count}; group 0x18 {ptr head, 0, ptr waves, u16 count, 0,
    ptr lists, u16 count, 0}; head {u16 group, u16 mode}; wave 0x10 {u16 n, delay, formation, most out}; list {ptr, u16 count};
    entry 0x24 {u16 row, u16 element bit, ..., +0x10 u16 count, +0x18 s16 level offset}. The counts are u16 (PSPI's reader takes u32)."""
    r = F.root()
    gp, gc = F.p(r), F.u32(r + 4)
    out = []
    for g in range(gc if gp is not None else 0):
        ga = gp + 0x18 * g
        hp, wp, wc, lp, lc = F.p(ga), F.p(ga + 8), F.u16(ga + 0xC), F.p(ga + 0x10), F.u16(ga + 0x14)
        grp = {'group': F.u16(hp) if hp is not None else None, 'mode': F.u16(hp + 2) if hp is not None else None, 'waves': []}
        for w in range(max(wc, lc)):
            wave = {}
            if wp is not None and w < wc:
                wa = wp + 0x10 * w
                wave.update({'wave': F.u16(wa), 'delay': F.u16(wa + 2), 'formation': F.u16(wa + 4), 'max_out': F.u16(wa + 6)})
            ents = []
            if lp is not None and w < lc:
                ep, ec = F.p(lp + 8 * w), F.u16(lp + 8 * w + 4)
                for e in range(ec if ep is not None else 0):
                    ea = ep + 0x24 * e
                    row = F.u16(ea)
                    lv = lvtable.get(row)
                    ents.append({'row': row, 'enemy': lv[0]['name'] if lv else None, 'by_level': lv, 'count': F.u16(ea + 0x10),
                                 'element_mask': F.u16(ea + 2), 'level_delta': F.s16(ea + 0x18)})      # element_mask: 1 its own, 2 fire, 4 ice, 8 lightning, 0x10 ground, 0x20 light, 0x40 dark (added 2026-12-23)
            wave['enemies'] = ents
            grp['waves'].append(wave)
        out.append(grp)
    return out


def read_quest(F):
    """quest.ynr root (the beta's QuestRoot): +0 version, +4 time, +8 quest id, +0xC zones ptr, +0x10 count, +0x14 warps ptr,
    +0x18 count, +0x1C start warp, +0x28 leave warp, +0x34 options, +0x58 reward, +0x5E difficulty, +0x60 party min/max, +0x6C fail warp."""
    r = F.root()
    q = {'version': hex(F.u32(r)), 'timestamp': F.u32(r + 4), 'kind': 0, 'quest_id': F.u32(r + 8),
         'options': hex(F.u32(r + 0x34)), 'start': Q.warp(F, r + 0x1C), 'leave': Q.warp(F, r + 0x28), 'fail': Q.warp(F, r + 0x6C),
         'reward': F.u32(r + 0x58), 'difficulty': F.u8(r + 0x5E), 'party': [F.u8(r + 0x60), F.u8(r + 0x61)],
         'root_raw': F.d[r:r + 0x100].hex()}
    zp, zc = F.p(r + 0xC), F.u32(r + 0x10)
    zones = []
    for i in range(zc if zp is not None else 0):
        za = zp + 0x40 * i
        area = F.u16(za + 2)
        z = {'zone': F.u16(za), 'area': area, 'area_code': Q.AREAS[area] if area < len(Q.AREAS) else None,
             'enemy_level': F.u8(za + 0xA), 'flags': hex(F.u32(za + 0xC)), 'raw': F.d[za:za + 0x40].hex()}
        sp = F.p(za + 0x10)
        if sp is not None:
            wp, wc = F.p(sp), F.u32(sp + 4)
            z['set_weights'] = [F.u32(wp + 4 * k) for k in range(wc)] if wp is not None and wc < 64 else []
        lp, lc = F.p(za + 0x14), F.u32(za + 0x18)
        z['maps'] = [F.u16(lp + 2 * k) for k in range(lc)] if lp is not None and lc < 256 else []
        zones.append(z)
    q['zones'] = zones
    wp, wc = F.p(r + 0x14), F.u32(r + 0x18)
    q['warps'] = [{'from': Q.warp(F, wp + 24 * i), 'to': Q.warp(F, wp + 24 * i + 12)} for i in range(wc if wp is not None else 0)]
    return q


def load_lvtable(beta_data):
    d = open(os.path.join(beta_data, 'su_EnemyLVTableZN.nbl'), 'rb').read()
    F = package(d)['EnemyLVTable.ynr']
    r = F.root()
    rp, rc = F.p(r), F.u32(r + 4)
    t = {}
    for i in range(rc):
        vs = []
        for k in range(4):
            ni, lo, hi = struct.unpack_from('>IHH', F.d, rp + 0x20 * i + 8 * k)
            if ni != 0xFFFFFFFF:
                vs.append({'name': Q.NAMES[ni] if ni < len(Q.NAMES) else None, 'name_index': ni, 'levels': [lo, hi]})
        t[i] = vs
    return t


def main():
    full, beta = sys.argv[1], sys.argv[2]
    out_path = sys.argv[3] if len(sys.argv) > 3 else os.path.join(HERE, 'quests360.json')
    lvtable = load_lvtable(beta)
    have_full = {f: set(os.listdir(os.path.join(full, f))) for f in ('Scene', 'Scene2')}
    have_beta = {f: set(os.listdir(os.path.join(beta, f))) for f in ('Scene', 'Scene2')}

    def map_link(area, mapno):
        code = Q.AREAS[area] if area is not None and area < len(Q.AREAS) else None
        if code is None or mapno == 0xFFFF:
            return {'map_file': None, 'why': 'no area code / no map'}
        name = 'xf_sn_%s%04d_00' % (code, mapno)
        res = {'map_file': name + '.nbl'}
        for f in ('Scene', 'Scene2'):
            if name + '.nbl' in have_beta[f]:
                res.update(installed_as=name, folder=f, in_beta=True); return res
            if name + '.nbl' in have_full[f]:
                res.update(installed_as=name, folder=f, in_beta=False); return res
        res['why'] = 'in neither game'
        return res

    qdir = os.path.join(full, 'Quest')
    quests, stats = [], collections.Counter()
    for pack in sorted(os.listdir(qdir)):
        if not pack.startswith('xf_qe_') or not pack.endswith('.afs'):
            continue
        ents = AFS.afs(os.path.join(qdir, pack))
        fh = open(os.path.join(qdir, pack), 'rb')

        def read(n):
            for nm, o, s in ents:
                if nm == n:
                    fh.seek(o); return fh.read(s)
            return None
        qd = read('quest_%s.nbl' % LANG)
        if qd is None:
            stats['no quest file'] += 1; continue
        qf = package(qd)
        if 'quest.ynr' not in qf:
            stats['no quest.ynr'] += 1; continue
        q = read_quest(qf['quest.ynr'])
        rec = collections.OrderedDict()
        rec['id'] = pack[:-4]
        rec['quest_id'] = q['quest_id']
        texts = text_lines(qf['text.bin'].d) if 'text.bin' in qf else []
        result = text_lines(qf['text_result.bin'].d) if 'text_result.bin' in qf else []
        rec['name'] = texts[0] if texts else None
        rec['subtitle'] = texts[1] if len(texts) > 1 else None
        rec['requirements'] = texts[2] if len(texts) > 2 else None
        rec['description'] = texts[3] if len(texts) > 3 else None
        rec['text'] = texts
        rec['clear_text'] = result[0] if result else None
        rec['result_text'] = result
        rec['rank'] = Q.rank_of(rec['name'])
        req = rec['requirements'] or ''
        m1, m2 = re.search(r'LV\s*(\d+)', req), re.search(r'Enemies?\s*LV\s*(\d+)', req)
        rec['player_level_min'] = int(m1.group(1)) if m1 else None
        rec['enemy_level'] = int(m2.group(1)) if m2 else None
        rec['header'] = {x: q[x] for x in ('version', 'timestamp', 'kind', 'options', 'reward', 'difficulty', 'party', 'root_raw')}
        rec['start'], rec['leave'], rec['fail'] = q['start'], q['leave'], q['fail']
        rec['zones'] = q['zones']
        rec['warps'] = q['warps']
        titles = {}
        if 'unit_title_table.rel' in qf:
            T = qf['unit_title_table.rel']
            r = T.root()
            tp, tc = T.p(r), T.u32(r + 4)
            for i in range(tc if tp is not None else 0):
                z, mp, line, _ = struct.unpack_from('>4H', T.d, tp + 8 * i)
                f = 'unit_title_%02d.bin' % z
                ls = text_lines(qf[f].d) if f in qf else []
                titles[(z, mp)] = ls[line] if line < len(ls) else None
        sets = collections.defaultdict(dict)
        enemies = collections.defaultdict(dict)
        scripts = {}
        for nm, o, s in ents:
            m = re.match(r'zone(\d+)_%s\.nbl$' % LANG, nm)
            if not m:
                continue
            z = int(m.group(1))
            fh.seek(o)
            zf = package(fh.read(s))
            for n, F in zf.items():
                ms = re.match(r'set(\d*)_r(\d+)\.rel$', n)
                if ms:
                    sets[z][int(ms.group(2))] = Q.read_set(F)
                me = re.match(r'enemy(\d+)_(\d+)_r(\d+)\.ynr$', n)
                if me:
                    enemies[(int(me.group(1)), int(me.group(2)))][int(me.group(3))] = read_enemies(F, lvtable)
            scripts[z] = sorted(zf)
        rec['zone_files'] = {str(k): v for k, v in scripts.items()}
        real = []
        for zz in q['zones']:
            real += [(zz['zone'], mp) for mp in zz['maps']]
        for z, vs in sorted(sets.items()):
            for v, (area, maps) in sorted(vs.items()):
                real += [(z, mp) for mp in maps]
        real += sorted(enemies)
        real = list(collections.OrderedDict.fromkeys(real))
        order, exits, branch = Q.block_order(q, set(real))
        zone_area = {zz['zone']: zz['area'] for zz in q['zones']}
        zone_w = {zz['zone']: zz.get('set_weights', []) for zz in q['zones']}
        extra = [b for b in real if b not in order]
        realset = set(real)
        blocks = []
        allb = order + extra
        for i, (z, mp) in enumerate(allb):
            area = zone_area.get(z)
            if area is None and z in sets:
                area = next(iter(sets[z].values()))[0]
            b = collections.OrderedDict()
            b['block'] = i + 1
            b['reached_by_warps'] = i < len(order)
            b['zone'], b['map'], b['area'] = z, mp, area
            b['area_code'] = Q.AREAS[area] if area is not None and area < len(Q.AREAS) else None
            b['title'] = titles.get((z, mp))
            b.update(map_link(area, mp))
            b['exits'] = []
            for n, t in sorted(exits.get((z, mp), []), key=lambda x: x[0]):
                e = {'door': n, 'to': t}
                if t['quest'] == 'this':
                    if (t['zone'], t['map']) in realset:
                        e['to_block'] = allb.index((t['zone'], t['map'])) + 1
                    else:
                        cands = branch.get(((z, mp), n), [])
                        e['branch'] = True
                        e['branch_candidates'] = [{'zone': c[0], 'map': c[1], 'block': allb.index(c) + 1} for c in cands]
                else:
                    e['note'] = 'leaves the quest'
                b['exits'].append(e)
            b['arrivals'] = [{'from': w['from'], 'entry': w['to']['n']} for w in q['warps']
                             if w['to']['quest'] == 'this' and (w['to']['zone'], w['to']['map']) == (z, mp)]
            variants = collections.OrderedDict()
            seen_v = {}
            for v in sorted(sets.get(z, {})):
                area_s, maps = sets[z][v]
                if mp not in maps:
                    continue
                vrec = collections.OrderedDict()
                ws = zone_w.get(z, [])
                vrec['weight'] = ws[v] if v < len(ws) else None
                objs = maps[mp]['objects']
                ens = enemies.get((z, mp), {}).get(v)
                sig = json.dumps([objs, ens], sort_keys=True)
                if sig in seen_v:
                    vrec['same_as'] = seen_v[sig]; variants['r%d' % v] = vrec; continue
                seen_v[sig] = 'r%d' % v
                vrec['starts'] = [{'entry': o.get('params', {}).get('entry'), 'pos': o['pos'], 'facing': o['rot'][1]} for o in objs if o['type'] == 26]
                vrec['objects'] = objs
                spawns = {o['params']['group']: o for o in objs if o['type'] in (23, 24, 25) and 'params' in o}
                egs = []
                for g in ens or []:
                    sp = spawns.get(g['group'])
                    g2 = collections.OrderedDict(g)
                    g2['spawn'] = {'pos': sp['pos'], 'facing': sp['rot'][1], 'type': sp['type'], 'trigger_radius': sp['params']['trigger_radius'],
                                   'roam': sp['params']['roam']} if sp else None
                    stats['enemy_groups'] += 1
                    stats['enemy_groups_with_spawn'] += sp is not None
                    egs.append(g2)
                vrec['enemies'] = egs
                stats['objects'] += len(objs)
                variants['r%d' % v] = vrec
            b['variants'] = variants
            blocks.append(b)
        rec['blocks'] = blocks
        rec['all_blocks_matched'] = bool(blocks) and all('installed_as' in b for b in blocks)
        kind = 'story-lobby' if 'lobby' in pack else 'story' if 'story' in pack else 'free' if '_fm_' in pack else 'other'
        rec['role'] = kind
        stats['quests'] += 1
        stats['blocks'] += len(blocks)
        stats['blocks_in_beta'] += sum(1 for b in blocks if b.get('in_beta'))
        stats['blocks_full_only'] += sum(1 for b in blocks if b.get('in_beta') is False)
        stats['blocks_unmatched'] += sum(1 for b in blocks if 'installed_as' not in b)
        quests.append(rec)
    summary = collections.OrderedDict(made='2026-12-21 by quests360.py (read only)', **{k: v for k, v in stats.items()})
    summary['roles'] = dict(collections.Counter(r['role'] for r in quests))
    summary['enemy_names'] = dict(collections.Counter(e['enemy'] for r in quests for b in r['blocks'] for v in b['variants'].values()
                                                       for g in v.get('enemies', []) for w in g['waves'] for e in w['enemies']))
    out = collections.OrderedDict([('summary', summary), ('enemy_rows', {str(k): v for k, v in lvtable.items()}), ('quests', quests)])
    with open(out_path, 'w', encoding='utf-8') as f:
        json.dump(out, f, ensure_ascii=False, separators=(',', ':'))
    print(json.dumps(summary, ensure_ascii=True)[:3000])


if __name__ == '__main__':
    main()
