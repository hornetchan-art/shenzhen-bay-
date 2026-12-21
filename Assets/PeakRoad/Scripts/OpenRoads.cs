using System.Collections.Generic;
using UnityEngine;

// Free driving on the whole Shenzhen OSM road network (lan's game_data): spatial grids over
// road segments (for "on road" tests) and building footprints (solid obstacles).
// Unity frame: x = east, z = north (same as game_data / CityBuilder).
public class OpenRoads {
    const float Cell = 32f;
    struct Seg { public Vector2 a, b; public float half; }
    readonly Dictionary<long, List<int>> roadGrid = new Dictionary<long, List<int>>();
    readonly Dictionary<long, List<int>> bldGrid = new Dictionary<long, List<int>>();
    readonly List<Seg> segs = new List<Seg>();
    readonly List<Vector2[]> blds = new List<Vector2[]>();
    readonly CityBuilder city;
    public readonly Rect Bounds;
    public int Roads => segs.Count;
    public int Buildings => blds.Count;

    static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;

    public OpenRoads(CityBuilder city) {
        this.city = city;
        var d = city.data;
        Bounds = Rect.MinMaxRect(d.bbox[0] + 50, d.bbox[1] + 50, d.bbox[2] - 50, d.bbox[3] - 50);
        foreach (var r in d.roads) {
            if (r.p == null || r.p.Count < 4) continue;
            float half = Mathf.Max(r.w, 6f) / 2f;   // same width rule as CityBuilder.BuildRoads
            for (int i = 0; i + 3 < r.p.Count; i += 2) {
                var s = new Seg { a = new Vector2(r.p[i], r.p[i + 1]), b = new Vector2(r.p[i + 2], r.p[i + 3]), half = half };
                int id = segs.Count; segs.Add(s);
                AddToGrid(roadGrid, id, Vector2.Min(s.a, s.b) - Vector2.one * half, Vector2.Max(s.a, s.b) + Vector2.one * half);
            }
        }
        foreach (var b in d.buildings) {
            if (b.p == null || b.p.Count < 6) continue;
            if (SeaCircuitArea.BuildingSuppressed(b.p)) continue;   // 1:1 circuit (lan)
            var pts = new Vector2[b.p.Count / 2];
            Vector2 mn = new Vector2(float.MaxValue, float.MaxValue), mx = -mn;
            for (int i = 0; i < pts.Length; i++) { pts[i] = new Vector2(b.p[2 * i], b.p[2 * i + 1]); mn = Vector2.Min(mn, pts[i]); mx = Vector2.Max(mx, pts[i]); }
            int id = blds.Count; blds.Add(pts);
            AddToGrid(bldGrid, id, mn, mx);
        }
    }

    void AddToGrid(Dictionary<long, List<int>> g, int id, Vector2 mn, Vector2 mx) {
        for (int x = Mathf.FloorToInt(mn.x / Cell); x <= Mathf.FloorToInt(mx.x / Cell); x++)
            for (int y = Mathf.FloorToInt(mn.y / Cell); y <= Mathf.FloorToInt(mx.y / Cell); y++) {
                long k = Key(x, y);
                if (!g.TryGetValue(k, out var l)) g[k] = l = new List<int>();
                l.Add(id);
            }
    }

    // ground height at a point (roads are laid on the DEM + 0.15 m by CityBuilder)
    public float Height(float x, float z) => city.HeightAt(x, z) + 0.15f;

    public bool OnRoad(Vector2 p) {
        if (!roadGrid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return false;
        foreach (var i in l) {
            var s = segs[i];
            var ab = s.b - s.a; float t = Mathf.Clamp01(Vector2.Dot(p - s.a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            if ((s.a + ab * t - p).sqrMagnitude < s.half * s.half) return true;
        }
        return false;
    }

    // Water: the DEM is 0 over the bay; roads (bridges, sea walls) stay drivable.
    public bool IsWater(Vector2 p) => city.HeightAt(p.x, p.y) <= 0.05f && !OnRoad(p);

    // Push a circle (car) out of building footprints. Returns the outward normal of the
    // deepest contact, or zero if there is none.
    public Vector2 Collide(ref Vector2 p, float radius) {
        Vector2 hitN = Vector2.zero;
        if (!bldGrid.TryGetValue(Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell)), out var l)) return hitN;
        foreach (var i in l) {
            var poly = blds[i];
            bool inside = Inside(poly, p);
            float best = float.MaxValue; Vector2 bestQ = p;
            for (int k = 0, j = poly.Length - 1; k < poly.Length; j = k++) {
                var a = poly[j]; var b = poly[k]; var ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                var q = a + ab * t; float dd = (p - q).sqrMagnitude;
                if (dd < best) { best = dd; bestQ = q; }
            }
            float dist = Mathf.Sqrt(best);
            if (!inside && dist >= radius) continue;
            var n = inside ? (bestQ - p) : (p - bestQ);
            n = n.sqrMagnitude > 1e-8f ? n.normalized : Vector2.up;
            p = bestQ + n * (radius + 0.01f);
            hitN = n;
        }
        return hitN;
    }

    // p inside a building footprint or within r of its edges (street furniture placement); every
    // grid cell within r of p, so a footprint just across a cell border counts too
    public bool InBuilding(Vector2 p, float r) {
        for (int x = Mathf.FloorToInt((p.x - r) / Cell); x <= Mathf.FloorToInt((p.x + r) / Cell); x++)
            for (int y = Mathf.FloorToInt((p.y - r) / Cell); y <= Mathf.FloorToInt((p.y + r) / Cell); y++) {
                if (!bldGrid.TryGetValue(Key(x, y), out var l)) continue;
                foreach (var i in l) {
                    var poly = blds[i];
                    if (Inside(poly, p)) return true;
                    for (int k = 0, j = poly.Length - 1; k < poly.Length; j = k++) {
                        var a = poly[j]; var ab = poly[k] - a;
                        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                        if ((a + ab * t - p).sqrMagnitude < r * r) return true;
                    }
                }
            }
        return false;
    }

    static bool Inside(Vector2[] poly, Vector2 p) {
        bool c = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            if ((poly[i].y > p.y) != (poly[j].y > p.y) &&
                p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x) c = !c;
        return c;
    }
}
