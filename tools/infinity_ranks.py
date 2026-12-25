"""Portable 2 Infinity's own ranks for Clad 6's "(Infinity)" missions, read off the player's own disc into sheets/infinity_ranks.json (added 2026-12-25; dev tool,
never shipped, reads only). Every mission file (quest.rel) of the PSP game holds its rating table and what each rating gives; program 088091C8 works it out:
  quest root +0x6C -> {ptr, count} of 16 bytes: +0 number, +1 item code (FFFFFFFF: Meseta when +0xA bit 2 is set), +9 how many, +0xC the Meseta
  quest root +0x7C -> +0 {ptr, count} the lines, 0x40 each: +0 kind, +1 how it is shown, +4 most points, +8 fewest, +0xC of how many, +0x10 points for each one missed
                      +8 {ptr, count} {number of the reward, -> {ptr, count} its condition}: 147, 100, r, 2 = "the rating is r" (0 C, 1 B, 2 A, 3 S)
                      +0x10 four scores: a rating is the first whose score is not passed; +0x20 the type points of each rating
  a line's points (08809014): most - (of - done) x each, never under the fewest or over the most; kind 0 seconds since the start, 2 enemies defeated, 3 knockouts,
  5 and 6 things gathered (chips, purified spots). Our maps have nothing to gather: the ordinary missions'
  knockout line stands for such a line (both ordinary lines where nothing else is counted; stand_in: true), the rest of the mission's numbers stay its own.
usage: python -X utf8 tools/infinity_ranks.py <folder with quests.py> <PSPI .iso (English)> <quests.json> [mission names' json.gz of pspi_room.py ...]"""
import gzip, json, os, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
SHEET = os.path.join(HERE, '..', 'sheets', 'infinity_ranks.json')
RANKS = ['C', 'B', 'A', 'S', '∞']
KIND = {0: 'time', 2: 'defeated', 3: 'incapacitated'}
ITEMS = {'03040f00': 'PA Fragment', '03042800': 'Extend Fragment', '03040b00': 'Photon Crystal', '03040d00': 'Photon Booster', '03040e00': 'Photon Code', '03040000': 'Weap. Badge: Iron',
         '03040100': 'Weap. Badge: Bronze', '03040200': 'Weap. Badge: Silver', '03040300': 'Weap. Badge: Gold', '03040500': 'Heart Key Spellstone', '03041000': 'Yellow Ticket',
         '03041100': 'Red Ticket', '03041400': 'Blue Ticket', '03042100': 'Guardians Badge', '03042200': 'Little Wing Badge', '03042400': 'Special Badge'}      # ga_TextDic.nbl Other.bin group 33


def table(F):
    r = F.root(); s32 = lambda o: struct.unpack_from('<i', F.d, o)[0]; items = {}
    t = F.p(r + 0x6C)
    for i in range(F.u32(t + 4)):
        a = F.p(t) + 16 * i
        items[F.u8(a)] = {'code': F.d[a + 1:a + 5].hex(), 'count': F.u8(a + 9), 'meseta': F.u32(a + 0xC) if F.u8(a + 0xA) & 4 else 0}
    t = F.p(r + 0x7C); lines = []; meseta = [0] * 4; other = []
    for i in range(F.u32(t + 4)):
        a = F.p(t) + 0x40 * i
        lines.append({'kind': F.u8(a), 'most': F.u32(a + 4), 'least': s32(a + 8), 'of': s32(a + 0xC), 'each': s32(a + 0x10)})
    for i in range(F.u32(t + 0xC)):
        c = F.p(t + 8) + 8 * i; q = F.p(c + 4); code = [F.u32(F.p(q) + 4 * k) for k in range(F.u32(q + 4))]; it = items.get(F.u32(c))
        if it is None: continue           # the program passes over it too (0880B610)
        if it['code'] == 'ffffffff' and len(code) == 4 and code[:2] == [147, 100] and code[3] == 2: meseta[code[2]] += it['meseta']
        else: other.append((ITEMS.get(it['code'], it['code']) + ' x%d' % it['count'], 'rating S' if code == [147, 100, 3, 2] else 'condition ' + ' '.join(map(str, code))))
    return {'lines': lines, 'meseta': meseta, 'other': other, 'bands': [F.u32(t + 0x10 + 4 * i) for i in range(4)], 'points': [F.u32(t + 0x20 + 4 * i) for i in range(4)]}


def main():
    sys.path.insert(0, sys.argv[1]); import quests as Q
    D = Q.Disc(sys.argv[2]); have = []
    for f in sys.argv[4:]: have += [r['mission']['_id'] for r in json.load(gzip.open(f, 'rt', encoding='utf-8'))]
    disc = {}
    for q in json.load(open(sys.argv[3], encoding='utf-8'))['quests']:
        if q.get('rank') in RANKS and q['name'][:-2] + ' (Infinity)' in have: disc.setdefault(q['name'][:-2], {})[q['rank']] = q
    rows = []
    for name in sorted(have):
        m = disc[name[:-len(' (Infinity)')]]; T = []
        for r in RANKS:
            p = m[r]['zone_package']; fs = D.pkg(p['source'], p['at']); T.append(table(next(F for n, F in fs.items() if n.startswith('quest.'))))
        shape = [(l['kind'], l['most'], l['least'], l['each']) for l in T[0]['lines']]
        if any([(l['kind'], l['most'], l['least'], l['each']) for l in t['lines']] != shape or (t['bands'] != T[0]['bands'] and [l['kind'] for l in t['lines']] != [5]) for t in T):      # one odd band of Max Attack Cross II A, whose only line is not used
            raise SystemExit(name + ': its ranks are rated in different ways')
        labels = [x.strip() for x in m['C']['result_text'][2:8]]
        lines = [{'label': labels[i], 'kind': KIND.get(k, 'gathered'), 'most': most, 'least': least, 'each': each, 'of': [t['lines'][i]['of'] for t in T]} for i, (k, most, least, each) in enumerate(shape) if most]
        stand = any(l['kind'] == 'gathered' for l in lines); bands = T[0]['bands']
        falls = {'label': 'Party member incapacitated:', 'kind': 'incapacitated', 'most': 300, 'least': -600, 'each': -300, 'of': [0] * 5}
        if stand and len(lines) == 1:       # nothing else is counted: the ordinary missions' two lines (68 of the 78 have just these)
            lines = [{'label': 'Enemies defeated:', 'kind': 'defeated', 'most': 700, 'least': 0, 'each': 10, 'of': [0] * 5}, falls]; bands = [399, 699, 999, 1000]
        elif stand: lines = [l for l in lines if l['kind'] != 'gathered'] + [dict(falls, most=l['most']) for l in lines if l['kind'] == 'gathered']      # the knockouts stand for what was to gather
        rows.append({'id': name[:-len(' (Infinity)')].lower().replace(' ', '-').replace("'", ''), 'mission': name, 'quest': m['C']['quest_id'], 'levels': [m[r]['player_level_min'] or 0 for r in RANKS],
                     'enemy_levels': [m[r]['enemy_level'] for r in RANKS], 'bands': bands, 'points': [t['points'] for t in T], 'meseta': [t['meseta'] for t in T], 'lines': lines, 'stand_in': stand,
                     'not_here': '; '.join('%s: %s' % (r, ', '.join('%s (%s)' % o for o in t['other'])) for r, t in zip(RANKS, T) if t['other']),
                     'source': 'PSP disc, quest.rel %d-%d +0x6C, +0x7C, text_result.bin' % (m['C']['quest_id'], m['∞']['quest_id'])})
    old = json.load(open(SHEET, encoding='utf-8')) if os.path.exists(SHEET) else {}
    out = {'sheet': 'infinity_ranks', 'about': ABOUT, 'on': old.get('on', True), 'letter': old.get('letter', '∞'), 'c_first': old.get('c_first', True), 'rating': old.get('rating', True), 'late_seconds': old.get('late_seconds', 60),
           'columns': list(rows[0]), 'rows': rows}
    with open(SHEET, 'w', encoding='utf-8', newline='\n') as f:
        head = json.dumps({k: v for k, v in out.items() if k != 'rows'}, ensure_ascii=False, indent=1)
        f.write(head[:-2] + ',\n "rows": [\n' + ',\n'.join('  ' + json.dumps(r, ensure_ascii=False) for r in rows) + '\n ]\n}\n')
    print(len(rows), 'missions,', sum(r['stand_in'] for r in rows), 'with the ordinary lines in place of their own')


ABOUT = ("Portable 2 Infinity's own ranks for the missions named \"(Infinity)\" of Clad 6's control room, and only for them (user, 2026-12-25: 'You may have to overhaul the way on how the infinity counter does "
         "there ranking system for the C-S2. Infinity has it's own ranking system that is way different'). Written by tools/infinity_ranks.py from the user's own PSP disc; the switches at the top are kept. on: false = "
         "everything as before. letter: what stands for our S2 in these missions' names (the game's font has the sign, de_font.nbl U+221E); inside the server and in the database the rank stays S2. c_first: true = C on top as "
         "on the PSP, false = the hardest on top as at every other counter. rating: false = the end of the mission as in every other mission (mission_score, rank_times). late_seconds: a player who comes in later than this after the "
         "first one gets the share of the time they were there, as on the PSP; the seconds themselves are ours (a party's games load one after the other). One row = one mission; lists of 5 = its ranks C, B, A, S and the infinity "
         "sign. levels and enemy_levels: as on the disc (our database has the same, but enemies stop at 200: the beta knows no level above, 823D2FE0). bands: a score up to the first is a C, up to the second a B, up to the third an "
         "A, above it an S. points: type points for a clear rated C, B, A, S. meseta: the same for Meseta. lines: what is counted; points = most - (of - done) x each, never under least or over most; of: how many there are on the "
         "disc, 0 = as many as the mission has here (the smaller of the two is used). stand_in: true = the disc counts things to gather there, which our maps don't have: the ordinary missions' knockout line stands for them, and where nothing else is counted both of the ordinary lines. not_here: what the "
         "disc gives besides and our game has no item for.")
if __name__ == '__main__': main()
