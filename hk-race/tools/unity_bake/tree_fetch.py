"""Download the CC0 Poly Haven tree models used by the HD tree pipeline.

For each asset: the 1k .blend and every texture of its 'include' map (kept at the include
path, e.g. textures/<name>.png) into <src>/<asset>/. Files whose size already matches are
skipped. Writes <src>/SHA256SUMS (sha256sum -c format) and <src>/sources.json (asset, url,
bytes, sha256, authors, licence).
Run: python tree_fetch.py <src_dir>
"""
import hashlib, json, os, sys, urllib.request

ASSETS = ['island_tree_01', 'island_tree_02', 'island_tree_03', 'jacaranda_tree']
UA = {'User-Agent': 'Mozilla/5.0'}


def get_json(url):
    with urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=60) as r:
        return json.load(r)


def download(url, path, size):
    if os.path.exists(path) and os.path.getsize(path) == size:
        return False
    os.makedirs(os.path.dirname(path), exist_ok=True)
    tmp = path + '.part'
    with urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=120) as r, open(tmp, 'wb') as f:
        while True:
            b = r.read(1 << 20)
            if not b: break
            f.write(b)
    if os.path.getsize(tmp) != size:
        raise RuntimeError(f'{url}: got {os.path.getsize(tmp)} bytes, expected {size}')
    os.replace(tmp, path)
    return True


def sha256(path):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for b in iter(lambda: f.read(1 << 20), b''): h.update(b)
    return h.hexdigest()


def main():
    src = os.path.abspath(sys.argv[1])
    sums, sources = [], []
    for asset in ASSETS:
        files = get_json(f'https://api.polyhaven.com/files/{asset}')
        info = get_json(f'https://api.polyhaven.com/info/{asset}')
        blend = files['blend']['1k']['blend']
        entries = [(os.path.basename(blend['url']), blend['url'], blend['size'])]
        entries += [(rel, e['url'], e['size']) for rel, e in sorted(blend.get('include', {}).items())]
        rec = {'asset': asset, 'page': f'https://polyhaven.com/a/{asset}', 'licence': 'CC0',
               'authors': sorted(info.get('authors', {}).keys()), 'files': []}
        for rel, url, size in entries:
            path = os.path.join(src, asset, rel)
            got = download(url, path, size)
            digest = sha256(path)
            print(('downloaded ' if got else 'kept       ') + f'{asset}/{rel} {size} bytes')
            sums.append(f'{digest}  {asset}/{rel}')
            rec['files'].append({'path': f'{asset}/{rel}', 'url': url, 'bytes': size, 'sha256': digest})
        sources.append(rec)
    with open(os.path.join(src, 'SHA256SUMS'), 'w') as f:
        f.write('\n'.join(sums) + '\n')
    with open(os.path.join(src, 'sources.json'), 'w') as f:
        json.dump(sources, f, indent=1)
    print(f'{len(sums)} files, {sum(x["bytes"] for s in sources for x in s["files"]) / 1e6:.1f} MB')


if __name__ == '__main__':
    main()
