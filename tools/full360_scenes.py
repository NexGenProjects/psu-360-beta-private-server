"""The full game's story movies and entry chats for the story missions (dev tool, never shipped; added 2026-12-21).
A story part's pre-rendered movies are in its zone 0 (area 99, nothing warps there): EVENT.entr_unit0000 calls cwPrm_Movie_Subtitle(text, from s,
to s) for each subtitle, movie.play_prm(id, fade), then player.change_unit(my id, zone, map, entry) into the block the story goes on in; the movie
plays when the player arrives in that block (else the mission's first). Chats said on arriving in a map (mes.cut_in_chat, the player speaking)
come from ~/psu-work/full360/research/cutscenes/story_scenes.json (when enter_map). Real-time scenes (movie.play_rtm) are left out: the
beta's scene table (82726130, 54 ids) has almost none of the story's. Chats where another character speaks, and chats on trigger boxes, too.
Writes sheets/story_scenes.json; the server plays them in the block's EVENT.entr_unit<map> (ZoneFiles.ZoneScript).
Story mode stays out of online play (2026-12-21: 'The story lines stuff for the story mode is under the menu story mode. Do not import that
stuff in the multiplayer'): without --story-mode the sheet is written with no rows.
usage: python -I tools/full360_scenes.py <the full game's DATA> <full360_missions.json> <saved_names.txt> [--story-mode]"""
import json, os, re, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.expanduser('~/psu-work/pspi'))
import quests360 as Q3, afs as AFS
from full360_talk import routines

SHEETS = os.path.join(os.path.dirname(HERE), 'sheets')
SCENES = os.path.expanduser('~/psu-work/full360/research/cutscenes/story_scenes.json')
TAG = 'tools/full360_scenes.py'
fl = lambda w: round(struct.unpack('>f', struct.pack('>I', w))[0], 2)


def slug(name):
    s = ''.join(c if c.isalnum() else '-' for c in name.lower())
    while '--' in s:
        s = s.replace('--', '-')
    return s.strip('-')


def movies(pack):
    """[(movie id, fade, [(text, from, to)], (zone, map) it leads into or None)] from a story part's zone 0."""
    out = []
    with open(pack, 'rb') as fh:
        for nm, o, s in AFS.afs(pack):
            if nm != 'zone00_ae.nbl':
                continue
            fh.seek(o)
            zf = Q3.package(fh.read(s))
            if 'script.bin' not in zf:
                return out
            texts = Q3.text_lines(zf['text.bin'].d) if 'text.bin' in zf else []
            r = routines(zf['script.bin'].d).get('EVENT.entr_unit0000')
            if not r:
                return out
            w, calls = r
            subs, cur = [], None
            for k in sorted(calls):
                n = calls[k]
                if n == 'cwPrm_Movie_Subtitle' and w[k - 7] == 0x02 and w[k - 5] == 0x03 and w[k - 3] == 0x03:      # push text, float, float, call
                    t = w[k - 6]
                    if t < len(texts):
                        subs.append((texts[t], fl(w[k - 4]), fl(w[k - 2])))
                elif n == 'movie.play_prm' and w[k - 5] == 0x02 and w[k - 3] == 0x02:
                    cur = [w[k - 4], w[k - 2], subs, None]
                    out.append(cur)
                    subs = []
                elif n == 'player.change_unit' and cur is not None and cur[3] is None and w[k - 7] == 0x02:      # get my id, push zone, map, entry, call
                    cur[3] = (w[k - 6], w[k - 4])
    return out


def main():
    data, mpath, names_path = sys.argv[1:4]
    missions = json.load(open(mpath, encoding='utf-8'))['missions']
    saved = {l.strip() for l in open(names_path, encoding='utf-8', errors='replace') if l.strip()}
    research = json.load(open(SCENES, encoding='utf-8')) if os.path.exists(SCENES) else {}
    told, prm_ids = research.get('parts', {}), set(research.get('beta_prm_table', {}))
    rows = []
    for m in (missions if '--story-mode' in sys.argv else []):
        if m['full360']['kind'] != 'story':
            continue
        pack_id = m['full360']['pack']
        sid = m['name'] + ' (PSU)' if m['name'] + ' (PSU)' in saved else m['name']      # the tagged one first: the bare name may be another import's
        if sid not in saved:
            continue
        def place(zone, mp):
            for i, b in enumerate(m['blocks']):
                if b['pspi']['zone'] == zone and b['pspi']['map'] == mp:
                    return '%s-%d' % (slug(sid), i + 1)
            return None
        first = '%s-1' % slug(sid)
        for n, (mid, fade, subs, to) in enumerate(movies(os.path.join(data, 'Quest', pack_id + '.afs'))):
            if prm_ids and str(mid) not in prm_ids:
                continue        # not in the beta's movie table (82726388): it would not play
            at = (place(*to) if to else None) or first
            rows.append({'id': '%s-movie-%d' % (slug(sid), n + 1), 'place': at, 'kind': 'movie', 'movie': mid, 'fade': fade,
                         'lines': [s[0] for s in subs], 'from': [s[1] for s in subs], 'to': [s[2] for s in subs], 'b': 0, 'c': 0,
                         'purpose': "%s's story movie %d (gm_*.sfd in CDPSU0/1.AFS) with its %d subtitles, as the player arrives where the story goes on" % (m['name'], mid, len(subs)),
                         'source': "request 2026-12-21 'You might need to make a new tool to handle cutscenes'; %s zone 0 EVENT.entr_unit0000; %s" % (pack_id, TAG)})
        seen = 0
        for s in (told.get(pack_id) or {}).get('scenes', []):
            if s['kind'] != 'cut_in' or s['when'] != 'enter_map' or s.get('speaker') != '$gnPlayerId' or not s.get('line'):
                continue
            at = place(s['zone'], s['map'])
            if not at:
                continue
            seen += 1
            rows.append({'id': '%s-chat-%d' % (slug(sid), seen), 'place': at, 'kind': 'chat', 'movie': 0, 'fade': 0,
                         'lines': [s['line']], 'from': [], 'to': [], 'b': s['b'], 'c': s['c'],
                         'purpose': "what the player says arriving in %s's block (mes.cut_in_chat)" % m['name'],
                         'source': "request 2026-12-21; %s %s (research/cutscenes/story_scenes.json); %s" % (pack_id, s['event'], TAG)})
    sheet = {'sheet': 'story_scenes',
             'about': "The full game's story scenes the server can play in the story missions (tools/full360_scenes.py, added 2026-12-21). Empty: story mode's scenes stay out of online play (2026-12-21); tools/full360_scenes.py --story-mode fills it. One row = one scene in one mission place (a block, <mission slug>-<block>), played in row order when a player arrives there. kind movie: movie.play_prm(movie, fade) (a gm_*.sfd the beta's movie table at 82726388 lists; the full game's movies are in CDPSU0/1.AFS after the DLC Importer) with lines shown from..to seconds (movie.text_prm_delay); the controls are off and the screen fades back after. kind chat: mes.cut_in_chat, the player saying the line (b, c: the full game's two numbers).",
             'columns': ['id', 'place', 'kind', 'purpose', 'source'], 'rows': rows}
    with open(os.path.join(SHEETS, 'story_scenes.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(sheet, f, indent=1, ensure_ascii=False)
        f.write('\n')
    print(sum(1 for r in rows if r['kind'] == 'movie'), 'movies,', sum(1 for r in rows if r['kind'] == 'chat'), 'chats')


if __name__ == '__main__':
    main()
