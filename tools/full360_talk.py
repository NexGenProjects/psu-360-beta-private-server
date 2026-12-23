"""What the full game's townspeople say (dev tool, never shipped; added 2026-12-21): Extra Mode's zone scripts (DATA/Quest/xf_qe_off_extra_lobby01.afs,
zone<NN>_ae.nbl script.bin + text.bin) name each person's talk EVENT.coli_unit<map>_npc<talk>; its bubbles are calls of mes.fukidasi_npc after
push 0, 0, 0, text, float, float, talk. TSB2 here (the full game's compiler): {'TSB2', u32 routines size, u32 names size}, routines {u32 next, name[32],
u32 code size, 'L' 000, u32 links, code words, links x {u32 name, u32 word}} where a call is 4C FFFFFFFF and the link names the routine (from the names
table after the routines, 32 bytes each). Writes lines (and talk) into sheets/lobby_objects.json's people: the server gives each its talk event
(ZoneFiles.ZoneScript). A talk number another person of the place already uses (talk_npcs.json) moves to a free one from 900.
usage: python -I tools/full360_talk.py <the full game's DATA>"""
import json, os, re, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.expanduser('~/psu-work/pspi'))
import quests360 as Q3, afs as AFS, nbl

ROOT = os.path.dirname(HERE)
SHEETS = os.path.join(ROOT, 'sheets')
CALL, PUSH = 0x4C, 0x02


def routines(b):
    size, packed = struct.unpack('>II', b[:8])
    t = nbl.prs(b[28:28 + packed], size) if packed and packed != size else b[28:]
    if t[:4] != b'TSB2':
        return {}
    rlen = struct.unpack('>I', t[4:8])[0]
    tail = t[12 + rlen:]
    names = [tail[i:i + 32].split(b'\0')[0].decode('latin1') for i in range(0, len(tail), 32)]
    out, at = {}, 12
    while True:
        nxt = struct.unpack('>I', t[at:at + 4])[0]
        name = t[at + 4:at + 36].split(b'\0')[0].decode('latin1')
        clen, links = struct.unpack('>I', t[at + 36:at + 40])[0], struct.unpack('>I', t[at + 44:at + 48])[0]
        words = struct.unpack('>%dI' % (clen // 4), t[at + 48:at + 48 + clen])
        rel = [struct.unpack('>II', t[at + 48 + clen + i * 8:at + 56 + clen + i * 8]) for i in range(links)]
        out[name] = (words, {w: names[n] if n < len(names) else '?' for n, w in rel})
        if nxt == 0:
            break
        at = 12 + nxt
    return out


def bubbles(words, calls, texts):
    lines = []
    for k, callee in sorted(calls.items()):
        if callee != 'mes.fukidasi_npc' or k < 9 or words[k - 1] != CALL or words[k - 9] != PUSH:
            continue
        i = words[k - 8]
        if i < len(texts) and texts[i].strip():
            lines.append(texts[i])
    return lines


def main():
    full = sys.argv[1]
    pack = os.path.join(full, 'Quest', 'xf_qe_off_extra_lobby01.afs')
    ents = AFS.afs(pack)
    said = {}          # (file, talk) -> lines
    with open(pack, 'rb') as fh:
        def read(n):
            for nm, o, s in ents:
                if nm == n:
                    fh.seek(o)
                    return fh.read(s)
        q = Q3.read_quest(Q3.package(read('quest_ae.nbl'))['quest.ynr'])
        zone_area = {z['zone']: z['area_code'] for z in q['zones']}
        for nm, o, s in ents:
            m = re.match(r'zone(\d+)_ae\.nbl$', nm)
            if not m:
                continue
            fh.seek(o)
            zf = Q3.package(fh.read(s))
            if 'script.bin' not in zf or 'text.bin' not in zf:
                continue
            code = zone_area.get(int(m.group(1)))
            texts = Q3.text_lines(zf['text.bin'].d)
            for name, (words, calls) in routines(zf['script.bin'].d).items():
                e = re.match(r'EVENT\.coli_unit(\d{4})_npc(\d{3})$', name)
                if not e or not code:
                    continue
                lines = bubbles(words, calls, texts)
                if lines:
                    said.setdefault(('xf_sn_%s%s_00' % (code, e.group(1)), int(e.group(2))), lines)
    zones = {r['id']: r for r in json.load(open(os.path.join(SHEETS, 'zones.json'), encoding='utf-8'))['rows']}
    talkers = json.load(open(os.path.join(SHEETS, 'talk_npcs.json'), encoding='utf-8'))['rows']
    path = os.path.join(SHEETS, 'lobby_objects.json')
    d = json.load(open(path, encoding='utf-8'))
    d['columns'] = [c for c in d['columns'] if c not in ('talk', 'lines')]      # only people who talk have them
    if 'lines (people' not in d['about']:
        d['about'] += " talk / lines (people, by tools/full360_talk.py): the talk number the game names the person's talk event by (the params' +2, moved from 900 when a talk_npcs person of the place has it) and what they say, one bubble a line, from Extra Mode's own script; none = they don't talk."
    used = {}
    for t in talkers:
        used.setdefault(t['place'], set()).add(t['talk'])
    found = 0
    for r in d['rows']:
        r.pop('talk', None)
        r.pop('lines', None)
        if r['type'] != 18:
            continue
        p = bytearray.fromhex(r['params'])
        talk = struct.unpack('>H', p[2:4])[0]
        lines = said.get((zones[r['place']]['file'], talk)) if r['place'] in zones else None
        if not lines or len(p) <= 0x10 or not p[0x10]:
            continue
        mine = used.setdefault(r['place'], set())
        if talk in mine:
            talk = next(n for n in range(900, 1000) if n not in mine)
            p[2:4] = struct.pack('>H', talk)
            r['params'] = p.hex()
        mine.add(talk)
        keys = list(r.keys())
        r['talk'], r['lines'] = talk, lines
        r.update({k: r.pop(k) for k in keys if k in ('purpose', 'source')})
        found += 1
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(d, f, indent=1, ensure_ascii=False)
        f.write('\n')
    print(len(said), 'talk events with bubbles;', found, 'people given their lines')


if __name__ == '__main__':
    main()
