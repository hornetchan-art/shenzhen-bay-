"""Compare two autoshot mode-trees runs (before / after).

    python tree_compare.py <before_dir> <after_dir> <out_dir>
    python tree_compare.py --selftest

Reads <dir>/status.txt of both runs (lines "<spot> detail <d>: <n> draw calls, <t>M triangles,
<mb> MB; trees within 60 m <n>; [tree draws <d>, <t>k tree triangles; ]<stats>" and shot lines "<name>: ..."), writes <out_dir>/table.md
(one row per spot and detail) and, for every <name>.jpg present in both dirs, a side-by-side
<out_dir>/<name>.jpg (before left, after right).
"""
import os
import re
import sys

from PIL import Image, ImageDraw

STAT = re.compile(r"^(\S+) detail (\d): (\d+) draw calls, ([\d.]+)M triangles, (\d+) MB; "
                  r"trees within 60 m (\d+); ?(.*)$")
TREE = re.compile(r"^tree draws (\d+), ([\d.]+)k tree triangles;? ?")
SHOT = re.compile(r"^(\S+): ")


def parse(path):
    stats, shots = {}, {}
    if not os.path.exists(path):
        return stats, shots
    with open(path, encoding="utf-8", errors="replace") as f:
        for line in f:
            line = line.rstrip("\n")
            m = STAT.match(line)
            if m:
                spot, d = m.group(1), int(m.group(2))
                tail = m.group(7).strip()
                t = TREE.match(tail)   # CPU-counted tree draws (since the third CI round)
                stats[(spot, d)] = dict(draws=int(m.group(3)), tris=float(m.group(4)), mb=int(m.group(5)),
                                        near=int(m.group(6)), tail=tail[t.end():] if t else tail,
                                        tdraws=int(t.group(1)) if t else None, ttris=float(t.group(2)) if t else None)
                continue
            m = SHOT.match(line)
            if m:
                shots[m.group(1)] = line[len(m.group(0)):]
    return stats, shots


def arrow(a, b, key, fmt):
    if a is None and b is None:
        return "-"
    if a is None or a.get(key) is None:
        return "- → " + (fmt.format(b[key]) if b and b.get(key) is not None else "-")
    if b is None or b.get(key) is None:
        return fmt.format(a[key]) + " → -"
    d = b[key] - a[key]
    return f"{fmt.format(a[key])} → {fmt.format(b[key])} ({'+' if d >= 0 else ''}{fmt.format(d)})"


def table(before, after):
    keys = sorted(set(before) | set(after))
    rows = ["| spot | detail | tree draws | tree triangles (k) | draw calls | triangles (M) | MB | trees within 60 m | tree stats before | tree stats after |",
            "|---|---|---|---|---|---|---|---|---|---|"]
    for k in keys:
        a, b = before.get(k), after.get(k)
        rows.append("| {} | {} | {} | {} | {} | {} | {} | {} | {} | {} |".format(
            k[0], k[1], arrow(a, b, "tdraws", "{}"), arrow(a, b, "ttris", "{:.1f}"), arrow(a, b, "draws", "{}"), arrow(a, b, "tris", "{:.2f}"), arrow(a, b, "mb", "{}"),
            arrow(a, b, "near", "{}"), a["tail"] if a else "-", b["tail"] if b else "-"))
    return "\n".join(rows) + "\n"


def side_by_side(pa, pb, out):
    a, b = Image.open(pa).convert("RGB"), Image.open(pb).convert("RGB")
    gap = 4
    w, h = a.width + gap + b.width, max(a.height, b.height)
    img = Image.new("RGB", (w, h), (255, 255, 255))
    img.paste(a, (0, 0))
    img.paste(b, (a.width + gap, 0))
    dr = ImageDraw.Draw(img)
    for x, label in ((0, "before"), (a.width + gap, "after")):
        dr.rectangle([x + 4, 4, x + 52, 18], fill=(0, 0, 0))
        dr.text((x + 8, 5), label, fill=(255, 255, 255))
    img.save(out, quality=88)


def compare(before_dir, after_dir, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    sb, shb = parse(os.path.join(before_dir, "status.txt"))
    sa, sha = parse(os.path.join(after_dir, "status.txt"))
    md = ["# Trees before / after", "", f"before: `{before_dir}`  ", f"after: `{after_dir}`", "",
          table(sb, sa)]
    names = sorted(n[:-4] for n in os.listdir(before_dir)
                   if n.endswith(".jpg") and os.path.exists(os.path.join(after_dir, n)))
    for n in names:
        side_by_side(os.path.join(before_dir, n + ".jpg"), os.path.join(after_dir, n + ".jpg"),
                     os.path.join(out_dir, n + ".jpg"))
    missing = sorted((set(shb) | set(sha)) - set(names))
    md += ["## Shots", "", f"side by side: {len(names)}" + (f"; not in both: {', '.join(missing)}" if missing else ""), ""]
    for n in names:
        md.append(f"- `{n}.jpg`")
    with open(os.path.join(out_dir, "table.md"), "w", encoding="utf-8") as f:
        f.write("\n".join(md) + "\n")
    return names


def selftest():
    root = "/projects/sandbox/work/trees/tmp/compare_selftest"
    dirs = {k: os.path.join(root, k) for k in ("before", "after", "out")}
    for d in dirs.values():
        os.makedirs(d, exist_ok=True)
    for k, draws, col in (("before", 410, (90, 120, 80)), ("after", 455, (60, 140, 70))):
        lines = []
        for d in range(3):
            lines.append(f"trees_01_dongbin detail {d}: {draws - 20 * d} draw calls, {1.5 - 0.2 * d:.2f}M triangles, "
                         f"{900 + d} MB; trees within 60 m 37; tree draws {draws // 10}, 12.5k tree triangles; Forest chunks {30 - d}/120 trees {4000 - 100 * d}")
        lines.append("trees_01_dongbin_chase: s=3100 frame=100 wall=10s")
        lines.append("trees_01_dongbin close: no tree within 40 m")
        with open(os.path.join(dirs[k], "status.txt"), "w") as f:
            f.write("\n".join(lines) + "\n")
        Image.new("RGB", (320, 180), col).save(os.path.join(dirs[k], "trees_01_dongbin_chase.jpg"))
    names = compare(dirs["before"], dirs["after"], dirs["out"])
    md = open(os.path.join(dirs["out"], "table.md"), encoding="utf-8").read()
    assert "| trees_01_dongbin | 0 | 41 → 45 (+4) | 12.5 → 12.5 (+0.0) | 410 → 455 (+45) |" in md, md
    assert "| Forest chunks 30/120" in md, md
    assert "| trees_01_dongbin | 2 |" in md, md
    assert names == ["trees_01_dongbin_chase"], names
    comp = Image.open(os.path.join(dirs["out"], "trees_01_dongbin_chase.jpg"))
    assert comp.size == (644, 180), comp.size
    print("selftest ok:", dirs["out"])


def main():
    if sys.argv[1:] == ["--selftest"]:
        selftest()
        return 0
    if len(sys.argv) != 4:
        print(__doc__)
        return 2
    names = compare(*sys.argv[1:])
    print(f"wrote {os.path.join(sys.argv[3], 'table.md')} and {len(names)} composites")
    return 0


if __name__ == "__main__":
    sys.exit(main())
