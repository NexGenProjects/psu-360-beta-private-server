"""The flow chart's small local server (dev tool, never shipped). It only answers on this PC.
chart.json holds the boxes and links, and the live tables are the server's own sheets, so the creator and Claude edit the same files.
Every change made from the page is added to changes.log.  usage: python -I flowchart/serve.py"""
import json, os, time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
CHART = os.path.join(HERE, 'chart.json')
PAGE = os.path.join(HERE, 'index.html')
LOG = os.path.join(HERE, 'changes.log')
SHEETS = {n: os.path.join(ROOT, 'sheets', n + '.json') for n in ('enemy_drops', 'box_drops', 'mission_rewards', 'rank_times', 'enemies', 'damage_rules', 'consumables', 'run_speed', 'bullets', 'photon_arts', 'block_doors')}
PORT = 8765
HOSTS = ('localhost:%d' % PORT, '127.0.0.1:%d' % PORT)
MAX_BODY = 2 * 1024 * 1024


def read(path):
    with open(path, encoding='utf-8') as f:
        return json.load(f)


def write(path, data):
    tmp = path + '.tmp'
    with open(tmp, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(data, f, indent=1, ensure_ascii=False)
        f.write('\n')
    os.replace(tmp, path)


def stamp():
    return max(os.stat(p).st_mtime_ns for p in [CHART, *SHEETS.values()])


def note(lines):
    if lines:
        with open(LOG, 'a', encoding='utf-8') as f:
            for ln in lines:
                f.write(time.strftime('%Y-%m-%d %H:%M:%S ') + ln + '\n')


def state():
    return {'stamp': str(stamp()), 'chart': read(CHART),
            'sheets': {n: {'columns': read(p)['columns'], 'rows': read(p)['rows']} for n, p in SHEETS.items()}}


def chart_changes(old, new):
    was = {n['id']: n for n in old['nodes']}
    now = {n['id']: n for n in new['nodes']}
    out = ['added box %s: %s' % (i, now[i].get('text', '')) for i in now if i not in was]
    out += ['removed box %s: %s' % (i, was[i].get('text', '')) for i in was if i not in now]
    for i in now:
        if i in was:
            for field in ('text', 'status'):
                if was[i].get(field) != now[i].get(field):
                    out.append('box %s %s: %r -> %r' % (i, field, was[i].get(field), now[i].get(field)))
    links = lambda c: {(k['from'], k['to']) for k in c['links']}
    out += ['linked %s -> %s' % k for k in links(new) - links(old)]
    out += ['unlinked %s -> %s' % k for k in links(old) - links(new)]
    return out


def good_chart(c):
    ids = {n.get('id') for n in c.get('nodes', [])}
    return len(ids) == len(c.get('nodes', [])) and all(isinstance(i, str) and i for i in ids) \
        and all(k.get('from') in ids and k.get('to') in ids for k in c.get('links', []))


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def send(self, code, body, kind='application/json'):
        if not isinstance(body, bytes):
            body = json.dumps(body, ensure_ascii=False).encode('utf-8')
        self.send_response(code)
        self.send_header('Content-Type', kind)
        self.send_header('Content-Length', str(len(body)))
        self.send_header('Cache-Control', 'no-store')
        self.end_headers()
        self.wfile.write(body)

    def allowed(self):
        origin = self.headers.get('Origin')
        return self.headers.get('Host') in HOSTS and (origin is None or origin in ['http://' + h for h in HOSTS])

    def do_GET(self):
        if not self.allowed():
            return self.send(403, {'error': 'this PC only'})
        if self.path == '/':
            with open(PAGE, 'rb') as f:
                return self.send(200, f.read(), 'text/html; charset=utf-8')
        if self.path == '/api/state':
            return self.send(200, state())
        if self.path == '/api/stamp':
            return self.send(200, {'stamp': str(stamp())})
        self.send(404, {'error': 'nothing here'})

    def do_POST(self):
        size = int(self.headers.get('Content-Length') or 0)
        if not self.allowed() or self.headers.get('Content-Type') != 'application/json' or size > MAX_BODY:
            return self.send(403, {'error': 'refused'})
        body = json.loads(self.rfile.read(size))
        if body.get('base') != str(stamp()):
            return self.send(409, {'error': 'changed elsewhere'})
        if self.path == '/api/chart':
            chart = body.get('chart', {})
            if not good_chart(chart):
                return self.send(400, {'error': 'bad chart'})
            note(chart_changes(read(CHART), chart))
            write(CHART, chart)
        elif self.path == '/api/sheet' and body.get('sheet') in SHEETS:
            path = SHEETS[body['sheet']]
            sheet = read(path)
            rows = body.get('rows', [])
            if not all(isinstance(r, dict) and set(r) <= set(sheet['columns']) and r.get('id') for r in rows):
                return self.send(400, {'error': 'bad rows'})
            sheet['rows'] = rows
            note(['sheet %s now has %d rows' % (body['sheet'], len(rows))])
            write(path, sheet)
        else:
            return self.send(404, {'error': 'nothing here'})
        self.send(200, {'stamp': str(stamp())})


if __name__ == '__main__':
    try:
        ThreadingHTTPServer(('127.0.0.1', PORT), Handler).serve_forever()
    except OSError:
        pass        # already running
