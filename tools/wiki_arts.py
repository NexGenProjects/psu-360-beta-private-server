"""Read each skill's attack and accuracy by level band from its re-psupedia page (Xbox 360 table) into sheets/photon_arts.json (dev tool, never shipped).
The pages are saved first (http://re-psupedia.info/<Name>, http only), one <Name>.html each, names as in the sheet with _ for spaces.
Where a skill's page is a stub, its section of the Skills page (saved there as Skills.html) is read instead.
usage: python -I tools/wiki_arts.py <folder of saved pages>"""
import html, json, os, re, sys
from html.parser import HTMLParser

PAGES = sys.argv[1]
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(sys.argv[0])))
SHEET = os.path.join(ROOT, 'sheets', 'photon_arts.json')
BANDS, BAND_COLUMNS = 5, 3      # LV1-10 .. LV41-50; each band spans 3 columns, as the PP row has Ba., FF and FM under it


class Tables(HTMLParser):
    """Every table as rows of (text, colspan) cells."""
    def __init__(self):
        super().__init__()
        self.tables, self.row, self.cell, self.span = [], None, None, 1

    def handle_starttag(self, tag, attrs):
        if tag == 'table':
            self.tables.append([])
        elif tag == 'tr' and self.tables:
            self.row = []
        elif tag in ('td', 'th') and self.row is not None:
            self.cell, self.span = '', int(dict(attrs).get('colspan', '1') or 1)

    def handle_endtag(self, tag):
        if tag in ('td', 'th') and self.cell is not None:
            self.row.append((html.unescape(self.cell).strip(), self.span))
            self.cell = None
        elif tag == 'tr' and self.row is not None:
            self.tables[-1].append(self.row)
            self.row = None

    def handle_data(self, data):
        if self.cell is not None:
            self.cell += data


def band(text):
    """'191-200%' -> (191, 200); '84%' -> (84, 84); '--' or '???' -> None."""
    nums = [int(x) for x in re.findall(r'\d+', text)]
    return None if not nums or '?' in text or '%' not in text else (nums[0], nums[-1])


def bands(row, count=BANDS):
    """A row's level bands, from the end: on a skill's page a cell of 3 columns is one band (a wider one several); on the Skills page each column is one.
    count is how many LV columns the table has (some arts stop at LV31-40); missing ones at the end are None."""
    for width in (BAND_COLUMNS, 1):
        out = []
        for text, span in reversed(row):
            if len(out) >= count or span % width:
                break
            out = [band(text)] * (span // width) + out
        if len(out) >= count:
            return out[-count:] + [None] * (BANDS - count)
    return None


def band_count(table):
    """How many LV1-10 .. LV41-50 columns the table's header row has."""
    for r in table:
        n = sum(1 for text, _ in r if re.match(r'LV\s*\d+\s*-\s*(LV)?\s*\d+', text))
        if n:
            return min(n, BANDS)
    return BANDS


def numbers(path, text=None):
    """Part 1's attack and the accuracy of the first (Xbox 360) table."""
    p = Tables()
    p.feed(text if text is not None else open(path, encoding='utf-8', errors='replace').read())
    table = next((t for t in p.tables if any(r and r[0][0].startswith('Att') for r in t)), None)
    if table is None:
        return None
    count = band_count(table)
    attack = next((bands(r, count) for r in table if r and r[0][0].startswith('Att')), None)
    accuracy = next((bands(r, count) for r in table if r and r[0][0].startswith('Acc')), None)
    return attack, accuracy


def from_skills_page(page):
    """A skill's own page can be a stub; the Skills page (saved as Skills.html) has a section for each, its table after the heading."""
    path = os.path.join(PAGES, 'Skills.html')
    if not os.path.exists(path):
        return None
    d = open(path, encoding='utf-8', errors='replace').read()
    at = d.find('id="%s"' % page)
    if at < 0:
        return None
    end = d.find('mw-headline', at + 10)
    return numbers(None, d[at:end if end > 0 else len(d)])


def usable(got):
    return got and got[0] and got[1] and any(got[0])


sheet = json.load(open(SHEET, encoding='utf-8'))
for r in sheet['rows']:
    page = r['name'].replace(' ', '_')
    path = os.path.join(PAGES, page + '.html')
    got = numbers(path) if os.path.exists(path) else None
    if not usable(got):
        fallback = from_skills_page(page)
        if usable(fallback):
            got, page = fallback, 'Skills#' + page
    for tier in r['tiers']:
        tier.pop('wiki_attack', None)
        tier.pop('wiki_accuracy', None)
    if not got or not got[0] or not got[1]:
        r['wiki'] = 'none: no Xbox 360 table at http://re-psupedia.info/' + page
        print('%-22s no Xbox 360 table, the game\'s numbers kept' % r['name'])
        continue
    attack, accuracy = got
    for i, tier in enumerate(r['tiers']):
        if attack[i]:
            tier['wiki_attack'] = list(attack[i])
        if accuracy[i]:
            tier['wiki_accuracy'] = list(accuracy[i])
    r['wiki'] = 'http://re-psupedia.info/' + page
    print('%-22s attack %s accuracy %s' % (r['name'], attack[:len(r['tiers'])], accuracy[:len(r['tiers'])]))
json.dump(sheet, open(SHEET, 'w', encoding='utf-8', newline='\n'), indent=1, ensure_ascii=False)
