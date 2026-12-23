"""What the full game's name boards say (dev tool, never shipped; added 2026-12-21). A name board (TObjNameBoard, type 53) shows nothing until the
zone script sets its caption: Extra Mode's cwLobbyNameBoardSet (every xf_qe_off_extra_lobby01 zone script) tests the map's universal number
(area x 10000 + map: 20001 = cg0001) and calls obj.set_caption(text, slot) by name (opcode 0x60, its link naming the routine) for each slot;
a board's slot is its params' byte +0x10. Writes caption into sheets/lobby_objects.json's boards; the server sets it in the map's entr_unit
(ZoneFiles.ZoneScript). Slots the script leaves at -1, or never names, get none.
usage: python -I tools/full360_boards.py <the full game's DATA>"""
import json, os, re, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.expanduser('~/psu-work/pspi'))
import quests360 as Q3, afs as AFS
from full360_talk import routines

SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
AREA_DIGIT = {'cg': 2, 'cx': 3, 'cy': 4, 'cz': 5}
TAG = 'tools/full360_boards.py'


def captions(words, calls, texts):
    """{(universal number, slot): text} from cwLobbyNameBoardSet's words."""
    out, at = {}, None
    links = {k for k, n in calls.items() if n == 'obj.set_caption'}
    for i in range(len(words) - 3):
        if words[i] == 0x02 and words[i + 2] == 0x1D and words[i + 3] == 0x12 and words[i + 1] >= 10000:
            at = words[i + 1]
        if i in links and at is not None and words[i - 1] == 0x60 and words[i - 3] == 0x02 and words[i - 5] == 0x02:
            text, slot = words[i - 4], words[i - 2]
            if text < len(texts) and texts[text].strip():
                out[(at, slot)] = texts[text]
    return out


def main():
    pack = os.path.join(sys.argv[1], 'Quest', 'xf_qe_off_extra_lobby01.afs')
    said = {}
    with open(pack, 'rb') as fh:
        for nm, o, s in AFS.afs(pack):
            if not re.match(r'zone\d+_ae\.nbl$', nm):
                continue
            fh.seek(o)
            zf = Q3.package(fh.read(s))
            if 'script.bin' not in zf or 'text.bin' not in zf:
                continue
            r = routines(zf['script.bin'].d).get('cwLobbyNameBoardSet')
            if r:
                for k, v in captions(r[0], r[1], Q3.text_lines(zf['text.bin'].d)).items():
                    said.setdefault(k, v)
    zones = {r['id']: r for r in json.load(open(os.path.join(SHEETS, 'zones.json'), encoding='utf-8'))['rows']}
    path = os.path.join(SHEETS, 'lobby_objects.json')
    d = json.load(open(path, encoding='utf-8'))
    if 'caption (boards' not in d['about']:
        d['about'] += " caption (boards, by tools/full360_boards.py): the words the full game's script puts on a name board (obj.set_caption with the board's slot, params +0x10); the server sets it when a player arrives."
    n = 0
    for r in d['rows']:
        r.pop('caption', None)
        if r['type'] != 53 or r['place'] not in zones:
            continue
        f = zones[r['place']]['file']          # xf_sn_cg0001_00
        code, mp = f[6:8], int(f[8:12])
        text = said.get((AREA_DIGIT.get(code, 0) * 10000 + mp, bytes.fromhex(r['params'])[0x10]))
        if text:
            keys = [k for k in r if k in ('purpose', 'source')]
            r['caption'] = text
            r.update({k: r.pop(k) for k in keys})
            n += 1
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(d, f, indent=1, ensure_ascii=False)
        f.write('\n')
    print(len(said), 'captions in the script;', n, 'of', sum(1 for r in d['rows'] if r['type'] == 53), 'boards given theirs')


if __name__ == '__main__':
    main()
