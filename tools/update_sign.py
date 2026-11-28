"""The Game Launcher's updates (sheets/launcher_update.json, creator 2026-11-27: 'have it to where the launcher downloads updates from server').
Dev tool, never shipped.

usage: python -I tools/update_sign.py keygen               make this PC's signing key (once) and put its public half in the sheet
       python -I tools/update_sign.py build <package.zip>   lay the package out as it installs into dist/update/<version>/ with manifest.json
                                                            and manifest.sig, and the same as dist/update/<version>.zip: send that zip to the
                                                            server and unpack it into the cleared update folder

The signing key stays on this PC (%LOCALAPPDATA%/PSUPrivateServer/update-signing-key.json), never in the repo or a package. A launcher only takes
files whose SHA-256 is in a manifest signed by it (RSA 2048, PKCS#1 v1.5, SHA-256), so nobody between the server and a player can slip in a file."""
import hashlib, json, os, random, shutil, sys, zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEET = os.path.join(ROOT, 'sheets', 'launcher_update.json')
KEY = os.path.join(os.environ.get('LOCALAPPDATA', os.path.expanduser('~')), 'PSUPrivateServer', 'update-signing-key.json')
SHA256_INFO = bytes.fromhex('3031300d060960864801650304020105000420')     # the DigestInfo prefix PKCS#1 v1.5 puts before a SHA-256 hash


def is_prime(n, rng):
    if n < 2:
        return False
    for p in (2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37):
        if n % p == 0:
            return n == p
    d, r = n - 1, 0
    while d % 2 == 0:
        d //= 2
        r += 1
    for _ in range(40):
        a = rng.randrange(2, n - 2)
        x = pow(a, d, n)
        if x in (1, n - 1):
            continue
        for _ in range(r - 1):
            x = pow(x, 2, n)
            if x == n - 1:
                break
        else:
            return False
    return True


def prime(bits, rng):
    while True:
        n = rng.getrandbits(bits) | (1 << (bits - 1)) | (1 << (bits - 2)) | 1
        if is_prime(n, rng):
            return n


def keygen():
    if os.path.exists(KEY):
        raise SystemExit('a signing key already exists at ' + KEY + ' (delete it only if you mean to replace every launcher)')
    rng = random.SystemRandom()
    e = 65537
    while True:
        p, q = prime(1024, rng), prime(1024, rng)
        phi = (p - 1) * (q - 1)
        if p != q and phi % e != 0:
            break
    n, d = p * q, pow(e, -1, (p - 1) * (q - 1))
    os.makedirs(os.path.dirname(KEY), exist_ok=True)
    with open(KEY, 'w') as f:
        json.dump({'n': '%x' % n, 'e': '%x' % e, 'd': '%x' % d}, f)
    sheet = load_sheet()
    for r in sheet['rows']:
        if r['id'] == 'public_key_n':
            r['value'] = '%x' % n
        if r['id'] == 'public_key_e':
            r['value'] = '%x' % e
    save_sheet(sheet)
    print('signing key written to', KEY, '; its public half is in sheets/launcher_update.json')


def load_sheet():
    with open(SHEET, encoding='utf-8') as f:
        return json.load(f)


def save_sheet(sheet):
    with open(SHEET, 'w', encoding='utf-8', newline='\r\n') as f:
        f.write(json.dumps(sheet, ensure_ascii=False, indent=1) + '\n')


def sign(data):
    with open(KEY) as f:
        k = json.load(f)
    n, d = int(k['n'], 16), int(k['d'], 16)
    size = (n.bit_length() + 7) // 8
    t = SHA256_INFO + hashlib.sha256(data).digest()
    em = b'\x00\x01' + b'\xff' * (size - len(t) - 3) + b'\x00' + t
    return pow(int.from_bytes(em, 'big'), d, n).to_bytes(size, 'big')


def installed_path(name):
    """Where a package file lands in the game folder (sheets/recipe.json mappings: patches/, dev/, gamelauncher/ -> the folder, the rest -> psu-private-server/)."""
    if name.startswith('patches/') or name.startswith('dev/'):
        return name
    if name.startswith('gamelauncher/'):
        return name[len('gamelauncher/'):]
    return 'psu-private-server/' + name


def build(package):
    if not os.path.exists(KEY):
        raise SystemExit('no signing key on this PC: run keygen first')
    version = os.path.basename(package).rsplit('-', 1)[-1].replace('.zip', '')
    out = os.path.join(ROOT, 'dist', 'update', version)
    shutil.rmtree(out, ignore_errors=True)
    files = []
    with zipfile.ZipFile(package) as z:
        for info in z.infolist():
            if info.is_dir():
                continue
            path = installed_path(info.filename)
            data = z.read(info)
            dest = os.path.join(out, *path.split('/'))
            os.makedirs(os.path.dirname(dest), exist_ok=True)
            with open(dest, 'wb') as f:
                f.write(data)
            files.append({'path': path, 'size': len(data), 'sha256': hashlib.sha256(data).hexdigest()})
    manifest = json.dumps({'version': version, 'files': sorted(files, key=lambda f: f['path'])}, indent=1).encode('utf-8')
    with open(os.path.join(out, 'manifest.json'), 'wb') as f:
        f.write(manifest)
    with open(os.path.join(out, 'manifest.sig'), 'w') as f:
        f.write(sign(manifest).hex())
    # the same folder as one zip, to send to the server in one go and unpack there into a cleared update folder
    zpath = out + '.zip'
    with zipfile.ZipFile(zpath, 'w', zipfile.ZIP_DEFLATED) as z:
        for d, _, fs in os.walk(out):
            for f in sorted(fs):
                full = os.path.join(d, f)
                z.write(full, os.path.relpath(full, out).replace(os.sep, '/'))
    print('update', version, ':', len(files), 'files in', out, 'and', zpath)


if __name__ == '__main__':
    if len(sys.argv) >= 2 and sys.argv[1] == 'keygen':
        keygen()
    elif len(sys.argv) == 3 and sys.argv[1] == 'build':
        build(sys.argv[2])
    else:
        print(__doc__)
