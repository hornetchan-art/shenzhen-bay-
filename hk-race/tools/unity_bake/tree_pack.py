"""Pack, validate and report the HD tree assets (venv python: PIL + numpy).

Reads the bake output of tree_models.py and tree_impostors.py in <out> and writes:
  tree_parts_4x5.png       2048 x 2560, 4 x 5 tiles of 512 (leaf sprites, bark; slice = row * 4 + col)
  tree_impostors_8x24.png  4096 x 12288, 8 views x 24 variants of 512 (slice = row * 8 + view)
  tree_models.bytes        gzip -n of tree_models.trm (TRM1)
  report.md / report.json  before/after numbers and the checks
Images are downsampled 2x with premultiplied alpha in linear light; transparent RGB = 0.
This file holds the reference TRM1 reader (read_trm); the C# reader must follow it.
Exit 1 if any check fails. --install <dir> copies the three asset files there.
Run: python tree_pack.py <out> [--install <Assets/PeakRoad/Resources/PeakRoad/trees>]
"""
import gzip, io, json, math, os, shutil, struct, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
OLD_ATLAS = os.path.join(HERE, '..', '..', '..', 'Assets', 'PeakRoad', 'Resources', 'PeakRoad', 'trees', 'tree_atlas.png')
TILE = 512
PARTS = (4, 5, 20)
COUNTS = [10, 2, 2, 10]
BUDGET = {0: 3000, 1: 3000, 2: 3000, 3: 5500}
MEAN_BUDGET = 4000
CUTOFF = 0.45
OLD_NAMES = ['island_tree_01', 'island_tree_02', 'tree_small_02', 'jacaranda_tree']


def to_lin(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def to_srgb(c):
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(np.maximum(c, 0), 1 / 2.4) - 0.055)


def down(img, size):
    """RGBA uint8 -> size x size, premultiplied box filter in linear light."""
    a = np.asarray(img.convert('RGBA'), np.float32) / 255
    f = a.shape[0] // size
    if a.shape[0] != size * f or a.shape[1] != size * f:
        img = img.convert('RGBA').resize((size * 2, size * 2), Image.LANCZOS)
        a = np.asarray(img, np.float32) / 255; f = 2
    al = a[..., 3:4]
    p = np.concatenate([to_lin(a[..., :3]) * al, al], axis=2)
    p = p.reshape(size, f, size, f, 4).mean(axis=(1, 3))
    al = p[..., 3:4]
    rgb = np.where(al > 0, p[..., :3] / np.maximum(al, 1e-8), 0)
    out = np.concatenate([to_srgb(np.clip(rgb, 0, 1)), al], axis=2)
    out = np.round(out * 255).astype(np.uint8)
    out[out[..., 3] == 0, :3] = 0
    return out


def read_trm(data):
    """Reference TRM1 reader (little endian)."""
    o = 0
    def take(fmt):
        nonlocal o
        v = struct.unpack_from(fmt, data, o); o += struct.calcsize(fmt)
        return v
    magic = data[:4]; o = 4
    if magic != b'TRM1': raise ValueError('bad magic')
    variants, slices, views, tile = take('<4I')
    out = []
    for _ in range(variants):
        slot, index, pad, frame, height, radius, nv, ni = take('<BBH3f2I')
        pos = np.frombuffer(data, '<f4', nv * 3, o).reshape(nv, 3); o += nv * 12
        uvs = np.frombuffer(data, '<f4', nv * 3, o).reshape(nv, 3); o += nv * 12
        light = np.frombuffer(data, 'u1', nv * 4, o).reshape(nv, 4); o += nv * 4
        idx = np.frombuffer(data, '<u2', ni, o); o += ni * 2
        out.append(dict(slot=slot, index=index, pad=pad, frame=frame, height=height, radius=radius,
                        nv=nv, ni=ni, pos=pos, uvs=uvs, light=light, idx=idx))
    if o != len(data): raise ValueError(f'{len(data) - o} trailing bytes')
    return dict(variants=variants, slices=slices, views=views, tile=tile, models=out)


def tile_stats(t, height_px):
    """Mean linear RGB of opaque pixels and silhouette area / height^2 of one view tile."""
    a = t[..., 3] / 255 >= CUTOFF
    rgb = to_lin(t[..., :3][a].astype(np.float64) / 255)
    return rgb.sum(axis=0), int(a.sum()), a.sum() / max(height_px, 1) ** 2


def astc(w, h, b, slices=1):
    return math.ceil(w / b) * math.ceil(h / b) * 16 * slices * 4 / 3


def main():
    args = sys.argv[1:]
    out = os.path.abspath(args[0])
    install = args[args.index('--install') + 1] if '--install' in args else None
    fails = []
    check = lambda ok, msg: ok or fails.append(msg)
    models = json.load(open(os.path.join(out, 'models.json')))
    imp = json.load(open(os.path.join(out, 'impostors.json')))
    parts = {int(k): v for k, v in json.load(open(os.path.join(out, 'parts.json'))).items()}

    # parts
    cols, rws, n = PARTS
    sheet = np.zeros((rws * TILE, cols * TILE, 4), np.uint8)
    for s in range(n):
        if s not in parts:
            check(s >= 17, f'part slice {s} missing'); continue
        r, c = divmod(s, cols)
        sheet[r * TILE:(r + 1) * TILE, c * TILE:(c + 1) * TILE] = down(Image.open(parts[s]), TILE)
    parts_png = os.path.join(out, 'tree_parts_4x5.png')
    Image.fromarray(sheet, 'RGBA').save(parts_png, compress_level=9)

    # impostors
    rows = imp['rows']; views = imp['views']
    check(len(rows) == len(models), f'impostors.json has {len(rows)} rows, models.json {len(models)}')
    big = np.zeros((len(rows) * TILE, views * TILE, 4), np.uint8)
    new_rgb = {s: np.zeros(3) for s in range(4)}; new_n = {s: 0 for s in range(4)}; new_cov = {s: [] for s in range(4)}
    for r in rows:
        f = r['frame']; hpx = r['height'] / f * TILE
        for k in range(views):
            path = os.path.join(out, 'views', f'{r["row"]}_{k}.png')
            im = Image.open(path)
            check(im.size == (1024, 1024), f'{path} is {im.size}')
            t = down(im, TILE)
            big[r['row'] * TILE:(r['row'] + 1) * TILE, k * TILE:(k + 1) * TILE] = t
            sm, cnt, cov = tile_stats(t, hpx)
            new_rgb[r['slot']] += sm; new_n[r['slot']] += cnt; new_cov[r['slot']].append(cov)
    imp_png = os.path.join(out, 'tree_impostors_8x24.png')
    Image.fromarray(big, 'RGBA').save(imp_png, compress_level=9)

    # old atlas: 4 rows (slots) x 8 views of 512 px at native size
    old = np.asarray(Image.open(OLD_ATLAS).convert('RGBA'))
    old_meta = json.load(open(os.path.join(os.path.dirname(OLD_ATLAS), 'tree_atlas.json')))
    colour = []
    for s in range(4):
        sp = old_meta['species'][s]; hpx = sp['height'] / sp['frame'] * 512
        rgb, cnt, covs = np.zeros(3), 0, []
        for k in range(8):
            sm, c, cov = tile_stats(old[s * 512:(s + 1) * 512, k * 512:(k + 1) * 512], hpx)
            rgb += sm; cnt += c; covs.append(cov)
        o_rgb, n_rgb = rgb / max(cnt, 1), new_rgb[s] / max(new_n[s], 1)
        o_cov, n_cov = float(np.mean(covs)), float(np.mean(new_cov[s])) if new_cov[s] else 0.0
        ratio = (n_rgb / np.maximum(o_rgb, 1e-9)).tolist()
        cr = n_cov / max(o_cov, 1e-9)
        colour.append(dict(slot=s, old=OLD_NAMES[s], old_rgb=o_rgb.tolist(), new_rgb=n_rgb.tolist(), rgb_ratio=ratio,
                           old_coverage=o_cov, new_coverage=n_cov, coverage_ratio=cr))
        for c, v in zip('rgb', ratio): check(0.9 <= v <= 1.1, f'slot {s} {c} ratio {v:.3f}')
        check(0.9 <= cr <= 1.1, f'slot {s} coverage ratio {cr:.3f}')

    # TRM1
    raw = open(os.path.join(out, 'tree_models.trm'), 'rb').read()
    trm = read_trm(raw)
    check(trm['variants'] == sum(COUNTS) == len(models), f'variants {trm["variants"]}')
    check((trm['slices'], trm['views'], trm['tile']) == (20, 8, 512), f'header {trm["slices"]} {trm["views"]} {trm["tile"]}')
    expect = [(s, i) for s in range(4) for i in range(COUNTS[s])]
    tris = []
    for i, m in enumerate(trm['models']):
        tag = f'variant {i}'
        check(i < len(expect) and (m['slot'], m['index']) == expect[i], f'{tag}: slot/index {m["slot"]}/{m["index"]}')
        check(m['pad'] == 0, f'{tag}: pad')
        check(m['nv'] <= 65535, f'{tag}: nv {m["nv"]}')
        check(m['ni'] % 3 == 0 and m['idx'].max() < m['nv'], f'{tag}: indices')
        sl = m['uvs'][:, 2]
        check(np.all(sl == np.round(sl)) and sl.min() >= 0 and sl.max() < 20, f'{tag}: slices')
        check(all(int(v) in parts for v in np.unique(sl)), f'{tag}: slice without texture')
        check(np.all(m['light'][:, 3] == 255), f'{tag}: light alpha')
        check(abs(m['pos'][:, 1].min()) < 1e-3, f'{tag}: base not at y = 0')
        check(abs(m['pos'][:, 1].max() - m['height']) < 1e-3, f'{tag}: height')
        t = m['ni'] // 3; tris.append(t)
        check(t <= BUDGET[m['slot']], f'{tag}: {t} tris over budget')
        if i < len(rows):
            check(abs(rows[i]['frame'] - m['frame']) < 1e-3 and abs(rows[i]['height'] - m['height']) < 1e-3,
                  f'{tag}: frame/height differ from impostors.json')
    mean_tris = float(np.mean(tris)) if tris else 0.0
    check(mean_tris <= MEAN_BUDGET, f'mean tris {mean_tris:.0f}')
    bytes_path = os.path.join(out, 'tree_models.bytes')
    with open(bytes_path, 'wb') as f:
        with gzip.GzipFile(filename='', mode='wb', fileobj=f, mtime=0, compresslevel=9) as g: g.write(raw)
    check(gzip.decompress(open(bytes_path, 'rb').read()) == raw, 'gzip round trip')

    sizes = {os.path.basename(p): os.path.getsize(p) for p in (parts_png, imp_png, bytes_path)}
    check(sizes['tree_impostors_8x24.png'] < 100e6, 'impostor PNG over 100 MB')
    mem = dict(old_atlas_astc6=astc(2048, 1024, 6), impostors_astc6=astc(TILE, TILE, 6, len(rows) * views),
               parts_astc4=astc(TILE, TILE, 4, 20))
    rep = dict(variants=len(models), counts=COUNTS, px_per_view_old=256, px_per_view_new=TILE,
               old_atlas='4096x2048 imported at 2048x1024 (Unity default max size 2048)',
               png_bytes=sizes, ios_memory_bytes=mem, colour=colour,
               tris=[dict(name=m['name'], tris=t) for m, t in zip(models, tris)], tris_mean=mean_tris,
               tris_max_island=max([t for m, t in zip(trm['models'], tris) if m['slot'] < 3], default=0),
               tris_max_jacaranda=max([t for m, t in zip(trm['models'], tris) if m['slot'] == 3], default=0),
               fails=fails)
    json.dump(rep, open(os.path.join(out, 'report.json'), 'w'), indent=1)
    md = ['# HD trees bake report', '',
          f'- Variants: {len(models)} ({"/".join(map(str, COUNTS))}), impostor views {views}',
          f'- Impostor pixels per view in game: 256 (old atlas 4096x2048 imported at 2048x1024) -> {TILE}',
          f'- PNG sizes: ' + ', '.join(f'{k} {v / 1e6:.1f} MB' for k, v in sizes.items()),
          f'- iOS memory estimate (incl. 4/3 for mips): old atlas ASTC 6x6 {mem["old_atlas_astc6"] / 1e6:.1f} MB; '
          f'impostors {len(rows) * views} x {TILE}^2 ASTC 6x6 {mem["impostors_astc6"] / 1e6:.1f} MB; '
          f'parts 20 x {TILE}^2 ASTC 4x4 {mem["parts_astc4"] / 1e6:.1f} MB',
          f'- Triangles: mean {mean_tris:.0f} (budget {MEAN_BUDGET}), max island {rep["tris_max_island"]} (3000), '
          f'max jacaranda {rep["tris_max_jacaranda"]} (5500)', '',
          '| slot | old | old linear RGB | new linear RGB | ratio r/g/b | coverage old -> new (area / h^2) | ratio |',
          '|---|---|---|---|---|---|---|']
    for c in colour:
        f3 = lambda v: '/'.join(f'{x:.3f}' for x in v)
        md.append(f'| {c["slot"]} | {c["old"]} | {f3(c["old_rgb"])} | {f3(c["new_rgb"])} | {f3(c["rgb_ratio"])} | '
                  f'{c["old_coverage"]:.3f} -> {c["new_coverage"]:.3f} | {c["coverage_ratio"]:.3f} |')
    md += ['', '| variant | tris |', '|---|---|'] + [f'| {t["name"]} | {t["tris"]} |' for t in rep['tris']]
    md += ['', 'Checks: ' + ('all passed' if not fails else 'FAILED'), ''] + [f'- {f}' for f in fails]
    open(os.path.join(out, 'report.md'), 'w').write('\n'.join(md) + '\n')
    print('\n'.join(md))
    if fails:
        sys.exit(1)
    if install:
        os.makedirs(install, exist_ok=True)
        for p in (bytes_path, parts_png, imp_png):
            shutil.copyfile(p, os.path.join(install, os.path.basename(p)))
        print('installed into', install)


if __name__ == '__main__':
    main()
