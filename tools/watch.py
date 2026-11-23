"""Condensed timeline of the newest server.log: notable lines, packets other than movement, the last known position. usage: python -I tools/watch.py [lines]"""
import os, re, struct, sys

LOG = os.path.join(os.environ['LOCALAPPDATA'], 'PSUPrivateServer', 'server.log')
TAIL = int(sys.argv[1]) if len(sys.argv) > 1 else 30
QUIET = {'0503', '050F', '0102', '022E', '022D', '0514'}
lines = open(LOG, errors='replace').read().split('\n')
out, pos = [], None
i = 0
while i < len(lines):
    ln = lines[i]
    m = re.match(r'(\S+) DBG  game \S+ (->|<-) (\w{4}) \((\d+)', ln)
    if m:
        t, way, cmd, n = m.groups()
        raw = b''
        b = re.search(r' brief ([0-9A-F]*)$', ln)     # 0.6.199: frequent messages are one line, bytes +0x2C..+0x50
        if b:
            raw = bytes(0x2C) + bytes.fromhex(b.group(1))
        j = i + 1
        while j < len(lines) and re.match(r'    [0-9A-F]{4}  ', lines[j]):
            raw += bytes.fromhex(lines[j][10:57].replace(' ', ''))
            j += 1
        if cmd == '0503' and len(raw) >= 0x50:
            pos = struct.unpack('<fff', raw[0x44:0x50])
        if cmd not in QUIET:
            out.append('%s %s %s %s at %s  %s' % (t, way, cmd, n, tuple(round(v) for v in pos) if pos else '-', raw[0x2C:0x40].hex() if way == '->' else ''))
    elif re.match(r'\S+ (INFO|WARN)', ln) and 'HEAD /' not in ln:
        out.append(ln[:120])
    i += 1
print('\n'.join(out[-TAIL:]))
print('last position', pos)
