"""The server's rows of Portable 2 Infinity's creatures that are on (sheets/pspi_types.json, groups), added 2026-12-26.

usage: python -I tools/pspi_rows.py <scratch folder of tools/pspi_enemies.py build> [write]
Reads the archives build made and writes, only for types 136 and up: sheets/enemy_forms.json (name, element), enemy_parts.json (what it holds), enemy_attacks.json (its
attacks, from its own Param file) and content_share.json (the files a joiner needs), and
the row and kind in enemies.json (taking a group off again: tools/own_enemy_rows.py). Then: tools/gen.py, tools/preflight.py."""
import json, os, re, struct, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import enemy_attacks, nbl, pspi_enemies                                # noqa: E402

SHEETS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'sheets')
BYTES = {0: 'none', 1: 'fire', 9: 'ice', 2: 'lightning', 10: 'ground', 4: 'light', 12: 'dark'}          # tools/enemy_forms.py
SOURCE = "request 2026-12-25: Portable 2 Infinity's enemies as themselves (tools/pspi_enemies.py)"


def param(path):
    """(the attacks and rates, the element's byte) of the one Param file in a creature's archive"""
    a = nbl.part(open(path, 'rb').read()); e = [f for f in a['files'] if re.match(r'Param.+\.ynr$', f['name'])]
    if len(e) != 1: raise SystemExit('%s: %d Param files' % (path, len(e)))
    d, pos = a['body'][e[0]['pos']:e[0]['pos'] + e[0]['size']], e[0]['pos']; u = lambda o: struct.unpack_from('>I', d, o)[0]
    return enemy_attacks.attacks(d, pos), BYTES[d[u(u(8)) - pos + 0x5C]], e[0]['name']


def rewrite(name, keep, new, write, place=None):
    """The sheet's text with the lines (or blocks) of our rows changed and every other byte left alone."""
    p = os.path.join(SHEETS, name); t = open(p, encoding='utf-8', newline='').read(); nl = '\r\n' if '\r\n' in t else '\n'; d = json.loads(t)
    old = d['rows']; rows = [r for r in old if keep(r)]; at = len(rows) if place is None else place(old, rows)
    rows[at:at] = new; line = re.search(r'"rows": \[\r?\n(\s*)\{("|\r?\n)', t)
    i = re.search(r'"rows": \[\r?\n', t).end(); j = t.rindex(']'); flat = line.group(2) == '"'; pad = line.group(1)
    if flat: body = (',' + nl).join(pad + json.dumps(r, ensure_ascii=False) for r in rows)
    else:
        step = len(re.search(r'\{\r?\n(\s*)"', t[i:]).group(1)) - len(pad)
        body = ',\n'.join('\n'.join(pad + x for x in json.dumps(r, indent=step, ensure_ascii=False).split('\n')) for r in rows).replace('\n', nl)
    out = t[:i] + body + nl + re.search(r'[ \t]*$', t[:j]).group() + t[j:]
    if json.loads(out)['rows'] != rows or {k: v for k, v in json.loads(out).items() if k != 'rows'} != {k: v for k, v in d.items() if k != 'rows'}: raise SystemExit(name + ' came out wrong')
    same = sum(a == b for a, b in zip(old, rows)); print('%s: %d rows, %d ours' % (name, len(rows), len(new)))
    if write: open(p, 'w', encoding='utf-8', newline='').write(out)


def main():
    if len(sys.argv) < 2: raise SystemExit(__doc__)
    data, write = os.path.join(sys.argv[1], pspi_enemies.WORK, 'DATA'), 'write' in sys.argv[2:]; rows, packs, _ = pspi_enemies.lists()
    rows = sorted(rows, key=lambda r: r['type']); first = pspi_enemies.TYPES[0]; forms, parts, attacks, share, size = [], [], [], [], 0
    for r in rows:
        file = packs[r['pspi']]['file']; (list_, atp, tp, sta, immune), element, name = param(os.path.join(data, file))
        forms.append({'id': 'pspi-%d' % r['kind'], 'row': r['row'], 'kind': r['type'], 'name': r['name'], 'from': 1, 'to': 200, 'skins': ['none'], 'element': element, 'element_percent': 5})
        if r.get('parts'): parts.append({'id': r['enemy'], 'kind': r['type'], 'parts': r['parts'], 'source': r['parts_source']})
        attacks.append({'kind': r['type'], 'name': r['name'], 'tp_per_atp': round(tp / atp, 4) if atp else 0, 'sta': int(10 * sta), 'immune': '%X' % immune,
                        'attacks': ['%05X %X %d %s %s %s' % (f, w, l, *('%g' % round(v, 4) for v in (a, b, c))) for f, w, l, a, b, c in list_], 'source': file + ' ' + name})
    for n, p in packs.items():
        own = [r for r in rows if r['pspi'] == n]; users = own or [r for r in rows if n in r['share']]; size += os.path.getsize(os.path.join(data, p['file']))
        share.append({'id': p['file'][6:-4].replace('_', '-'), 'place': 'DATA', 'file': p['file'], 'value': 1, 'source': SOURCE, 'meaning':
                      '%s of Portable 2 Infinity: body, pictures, attacks, script, effects' % own[0]['name'] if own else 'motions or effects of ' + ', '.join(r['name'] for r in users)})
        share[-1] = {k: share[-1][k] for k in ('id', 'place', 'file', 'value', 'meaning', 'source')}
    ours = lambda r: r['kind'] >= first
    rewrite('enemy_forms.json', lambda r: not ours(r), forms, write); rewrite('enemy_parts.json', lambda r: not ours(r), parts, write); rewrite('enemy_attacks.json', lambda r: not ours(r), attacks, write)
    mine = lambda r: r.get('file', '').startswith('su_en_psp_'); spot = lambda old, left: next(i for i, r in enumerate(old) if mine(r))
    en, note = {r['enemy']: r for r in rows}, re.compile(r'; (looks like|a type of its own).*?\. element: none'); es = json.load(open(os.path.join(SHEETS, 'enemies.json'), encoding='utf-8'))['rows']; text = []
    for r in es:                                                        # what tools/own_enemy_rows.py writes for a type of its own; its numbers stay
        if r['id'] in en: r['row'], r['kind'] = en[r['id']]['row'], en[r['id']]['type']; r['source'] = note.sub('; a type of its own (sheets/pspi_types.json). element: none', r['source']); text.append(r['id'])
    if set(text) != set(en): raise SystemExit('not in enemies.json: %s' % (set(en) - set(text)))
    rewrite('enemies.json', lambda r: False, es, write)
    rewrite('content_share.json', lambda r: not mine(r), share, write, spot); print('%d creatures; a joiner loads %d files, %.1f MB' % (len(rows), len(packs), size / 1e6))


if __name__ == '__main__': main()
