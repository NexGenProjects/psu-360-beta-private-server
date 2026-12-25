"""AOTI's weapon sets for the computer partners (story_partners.json people, mag_evolution.json party forms), from AOTI's ga_apc_itempack.nbl (Item_aNN.ynr / Item_pNN.ynr).
Added 2026-12-24. The game's partner brain picks a blade, a gun or a technic weapon out of the partner's own bag (82315E98, 82315FF0, 82316520); the demo gave them one weapon each.
Kept: weapons this build has (item_catalog.json), one technic weapon at most (its links are the partner's technics), and the healing items the form had. The first weapon starts in hand.
usage: python -X utf8 tools/aoti_partners.py <folder with AOTI's ga_apc_itempack.nbl> [--write]"""
import json, os, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import nbl
S = lambda n: os.path.join(HERE, '..', 'sheets', n)
load = lambda n: json.load(open(S(n), encoding='utf-8'))
ROW, HEAD, WEAPON, TECHNIC = 0x24, 8, 1, (0x18, 0x19)

def names():
    out = {}
    def walk(x):
        if isinstance(x, dict):
            if 'name' in x and ('code' in x or 'item' in x): out[str(x.get('code', x.get('item'))).upper().replace('0X', '').zfill(8)] = x['name']
            for v in x.values(): walk(v)
        elif isinstance(x, list):
            for v in x: walk(v)
    walk(load('item_catalog.json')); return out

def kits(folder):
    pack = nbl.part(open(os.path.join(folder, 'ga_apc_itempack.nbl'), 'rb').read()); out = {}
    for f in pack['files']:
        b = pack['body'][f['pos'] + 0x10:f['pos'] + f['size']]; rows = []
        for i in range(b[0]):
            e = b[HEAD + ROW * i:HEAD + ROW * (i + 1)]
            if len(e) == ROW and e[4] == WEAPON: rows.append((e[4:8].hex().upper(), e[0x18:0x20].hex()))
        out[f['name'].split('.')[0][5:8]] = rows      # a25, p01
    return out

def hurts(links):
    """A technic weapon with an attacking technic on a button: number = (element - 1) x 10 + kind + 1, element 5 heals and kinds from 5 on support."""
    return any(n and (n - 1) // 10 != 4 and (n - 1) % 10 < 5 for n in bytes.fromhex(links)[::2])

def kit(rows, known, skipped, who, heals=True):
    """heals False: a technic weapon that only heals is left out (not used since story partners' heals count, 0.6.405)."""
    out = []; technic = False
    for code, links in rows:
        if code not in known: skipped.append(who + ' ' + code); continue
        t = int(code[2:4], 16) in TECHNIC
        if t and not heals and not hurts(links): skipped.append(who + ' ' + known[code] + ' (only heals)'); continue
        if t and technic or any(k['item'] == code for k in out): continue
        technic |= t; out.append({'item': code, 'name': known[code], 'count': 1, 'worn': not out, **({'links': links} if t else {})})
    return out

if __name__ == '__main__':
    K, known, skipped = kits(sys.argv[1]), names(), []
    sp, me = load('story_partners.json'), load('mag_evolution.json')
    for p in sp['people']:
        k = kit(K.get('a%02d' % p['npc'], []), known, skipped, p['name'])
        if k: p['kit'] = k; p['weapon'], p['weapon_name'] = k[0]['item'], k[0]['name']; p['links'] = next((x['links'] for x in k if 'links' in x), '')
        print('%-16s %s' % (p['name'], ', '.join(x['name'] for x in p.get('kit', []))))
    for f in me['party']['forms']:
        k = kit(K.get(f['chara'][6:9], []), known, skipped, f['chara'])
        if k: f['kit'] = k + [x for x in f['kit'] if not x['item'].startswith('01')]
        print('%-16s %s' % (f['chara'], ', '.join(x['name'] for x in f['kit'])))
    first = next(f for f in me['party']['forms'] if f['npc'] == me['party']['npc_id'])      # a mag without a form of its own comes as partner 42: her kit, but the technic weapon (no links go with it)
    me['party']['kit'] = [{k: v for k, v in x.items()} for x in first['kit'] if 'links' not in x]
    print('not in this build, left out:', skipped)
    if '--write' in sys.argv:
        for n, d in (('story_partners.json', sp), ('mag_evolution.json', me)):
            old = open(S(n), encoding='utf-8', newline='').read(); nl = '\r\n' if '\r\n' in old else '\n'
            open(S(n), 'w', encoding='utf-8', newline='').write(json.dumps(d, ensure_ascii=False, indent=1).replace('\n', nl) + (nl if old.endswith('\n') else ''))
