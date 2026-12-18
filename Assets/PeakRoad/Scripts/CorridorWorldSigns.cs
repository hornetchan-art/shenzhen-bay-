using UnityEngine;

// Road-surface queries for the road signs (RoadSigns.Load re-checks every baked sign with them).
// Same 32 m segment grid as OnOtherRoad; the grid cells cover each carriageway + VergeW + 0.5 m,
// so one cell lookup finds every segment within the sign rules' margins (<= 1.3 m).
public partial class CorridorWorld {
    // a segment's half width at t (0..1 along it): road-fix's per-point half widths (HWD1, tapers)
    static float SegHalf(in Seg s, float t) => HalfAt(s, t);

    // A carriageway surface within margin of q (distance to the clamped segment point <=
    // SegHalf + margin) whose surface height (polyline + lift) lies in [yLo, yHi]. Segments of
    // `road` are skipped (-1: none). Tunnel segments are reported in `tunnel` but never count as a
    // hit. hitRoad = the road of the nearest hit segment (-1 if none); bridge = any hit segment is a
    // bridge deck.
    public bool SurfaceHit(Vector2 q, float margin, float yLo, float yHi, int road, out int hitRoad, out bool bridge, out bool tunnel) {
        hitRoad = -1; bridge = false; tunnel = false;
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(q.x / Cell), Mathf.FloorToInt(q.y / Cell)), out var l)) return false;
        float best = float.MaxValue;
        foreach (var i in l) {
            var s = segs[i];
            if (s.road == road) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float d = (a + ab * t - q).magnitude;
            if (d > SegHalf(s, t) + margin) continue;
            float y = Mathf.Lerp(s.a.y, s.b.y, t) + s.lift;
            if (y < yLo || y > yHi) continue;
            if ((s.flags & TunnelFlag) != 0) { tunnel = true; continue; }
            if ((s.flags & BridgeFlag) != 0) bridge = true;
            if (d < best) { best = d; hitRoad = s.road; }
        }
        return hitRoad >= 0;
    }

    // The drawn ground at q for a sign leg (road_signs.py ground_support, signscan.py): the surface of
    // the nearest ground carriageway whose edge is within near (5 m) and whose level is within 4 m
    // of yHint (the baked surface blends to the road over 30 m), else the physics raster Ground.
    public float SignGround(Vector2 q, float yHint, float near) {
        float best = float.MaxValue, h = 0f;
        if (grid.TryGetValue(Key(Mathf.FloorToInt(q.x / Cell), Mathf.FloorToInt(q.y / Cell)), out var l))
            foreach (var i in l) {
                var s = segs[i];
                if ((s.flags & (BridgeFlag | TunnelFlag)) != 0 || (Roads[s.road].flags & PeakRoadFlag) != 0) continue;
                var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
                float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                float e = (a + ab * t - q).magnitude - SegHalf(s, t);
                if (e > near || e >= best) continue;
                float y = Mathf.Lerp(s.a.y, s.b.y, t) + s.lift;
                if (Mathf.Abs(y - yHint) > 4f) continue;
                best = e; h = y;
            }
        return best < float.MaxValue ? h : Ground(q);
    }

    // a bridge deck within reach of q (beyond its carriageway edge) whose surface is within tol of y
    public bool DeckAt(Vector2 q, float reach, float y, float tol) {
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(q.x / Cell), Mathf.FloorToInt(q.y / Cell)), out var l)) return false;
        foreach (var i in l) {
            var s = segs[i];
            if ((s.flags & BridgeFlag) == 0) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            if ((a + ab * t - q).magnitude > SegHalf(s, t) + reach) continue;
            if (Mathf.Abs(Mathf.Lerp(s.a.y, s.b.y, t) + s.lift - y) <= tol) return true;
        }
        return false;
    }

    // road-fix-2 x road-signs: a deck-mounted sign leg stands in its bridge's parapet line
    // (lateral offset half + 0.345, deck height = foot). Where road-fix-2 does not draw that
    // parapet sample (another same-level carriageway holds it: a merge/diverge gore), the pole
    // would stand alone in the gore, so RoadSigns drops the sign (rule "barrier"). The leg may
    // sit a few metres past the deck's first/last point (the gore), hence the longitudinal
    // overshoot allowance; the nearest parapet line wins. No candidate: keep the sign.
    // Offline replica + counts: read/tools/sign_rf2_check.py (231 deck signs, 1 dropped).
    public bool DeckBarrierDrawn(Vector2 q, float foot) {
        if (segBarrier == null) return true;
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(q.x / Cell), Mathf.FloorToInt(q.y / Cell)), out var l)) return true;
        float bestErr = 0.8f; int bestSeg = -1; float bestT = 0f;
        foreach (var i in l) {
            var s = segs[i];
            if ((s.flags & BridgeFlag) == 0 || (s.flags & TunnelFlag) != 0) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float len = ab.magnitude; if (len < 1e-4f) continue;
            float tRaw = Vector2.Dot(q - a, ab) / (len * len);
            float over = tRaw < 0f ? -tRaw * len : tRaw > 1f ? (tRaw - 1f) * len : 0f;
            if (over > 6f) continue;
            float t = Mathf.Clamp01(tRaw);
            var c = a + ab * t;
            var rr = roadRight[s.road];
            var rvec = Vector2.Lerp(new Vector2(rr[s.idx].x, rr[s.idx].z), new Vector2(rr[s.idx + 1].x, rr[s.idx + 1].z), t);
            if (rvec.sqrMagnitude < 1e-8f) continue;
            rvec.Normalize();
            float err = Mathf.Abs(Mathf.Abs(Vector2.Dot(q - c, rvec)) - (SegHalf(s, t) + BridgeBarrierOff));
            if (err > bestErr) continue;
            if (Mathf.Abs(Mathf.Lerp(s.a.y, s.b.y, t) + s.lift - foot) > 0.6f) continue;
            bestErr = err; bestSeg = i; bestT = t;
        }
        return bestSeg < 0 || BarrierBit(bestSeg, q, bestT);
    }

    // inside a tunnel tube: within side of a tunnel carriageway's edge, with [yLo, yHi] overlapping
    // [surface - 0.5, surface + top]
    public bool InTunnelTube(Vector2 q, float side, float top, float yLo, float yHi) {
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(q.x / Cell), Mathf.FloorToInt(q.y / Cell)), out var l)) return false;
        foreach (var i in l) {
            var s = segs[i];
            if ((s.flags & TunnelFlag) == 0) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            if ((a + ab * t - q).magnitude > SegHalf(s, t) + side) continue;
            float y = Mathf.Lerp(s.a.y, s.b.y, t) + s.lift;
            if (yHi >= y - 0.5f && yLo <= y + top) return true;
        }
        return false;
    }

    // a ground road (neither bridge nor tunnel)
    public bool RoadIsGround(int road) => road >= 0 && road < Roads.Count && (Roads[road].flags & (BridgeFlag | TunnelFlag)) == 0;

    // Clearance under an overhead sign panel at q (road_signs.py clearance_ok, signscan.py
    // overhead_block): no non-tunnel carriageway surface under q within [bottom - 5, top + 0.5];
    // carriageways a gantry spans (segment within span / 2 of q) must lie >= 5 m below the bottom.
    public bool OverheadClear(Vector2 q, float bottom, float top, float span) {
        if (!grid.TryGetValue(Key(Mathf.FloorToInt(q.x / Cell), Mathf.FloorToInt(q.y / Cell)), out var l)) return true;
        foreach (var i in l) {
            var s = segs[i];
            if ((s.flags & TunnelFlag) != 0) continue;
            var a = new Vector2(s.a.x, s.a.z); var ab = new Vector2(s.b.x, s.b.z) - a;
            float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float d = (a + ab * t - q).magnitude;
            if (d > SegHalf(s, t)) continue;
            float y = Mathf.Lerp(s.a.y, s.b.y, t) + s.lift;
            bool spanned = span > 0f && d <= span * 0.5f;
            if (spanned ? y > bottom - 5f : y >= bottom - 5f && y <= top + 0.5f) return false;
        }
        return true;
    }
}
