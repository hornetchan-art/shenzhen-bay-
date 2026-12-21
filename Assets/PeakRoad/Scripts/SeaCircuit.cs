using System.Collections.Generic;
using UnityEngine;

// Sea circuit (lan 2026-12-20/21): Zhuhai International Circuit layout
// shape at 1:1 scale (lan 2026-12-21 "1:1把建筑去掉放不下？弯道修圆滑
// 一点 设置过弯大路肩") - code-generated, not Blender. Measured from the
// centreline below (Catmull-Rom, 16 subdivisions): lap 4.286 km (real
// 4.319 km, 99.2%), main straight 900 m on the east side, footprint
// x 395..1102, z -1916..-589 (707 x 1327 m) in Shenzhen-local metres,
// rotated 90 degrees clockwise on the marked green land south of Chunsun.
// Buildings within 25 m of the centreline are suppressed at runtime
// (SeaCircuitArea.BuildingSuppressed, reversible, data untouched).
// Road crossings: at grade over the stadium road (T1), the Chunsun access
// roads (esses/infield entry) with kerbs interrupted and deck blended to
// road height; the south final section bridges over Binhai Ave on pillars
// (+5.4 m). Access ramp from the coast road joins the main straight.
// Layout only, no ZIC name/branding. Not part of the OSM network.
public static class SeaCircuitArea {
    // control points, Shenzhen-local metres (x east, z north)
    public static readonly Vector2[] ControlPts = {
        new Vector2(1100,-1640), new Vector2(1100,-1340),
        new Vector2(1100,-1040), new Vector2(1100,-740),   // main straight 900 m
        new Vector2(1070,-625), new Vector2(955,-590),
        new Vector2(815,-610), new Vector2(695,-700),     // T1/T2 south of stadium
        new Vector2(745,-865), new Vector2(800,-905),
        new Vector2(830,-950), new Vector2(765,-995),
        new Vector2(650,-1005),
        new Vector2(735,-1135),                            // esses
        new Vector2(945,-1245), new Vector2(980,-1430),
        new Vector2(800,-1580),                            // infield loop
        new Vector2(545,-1510), new Vector2(415,-1675),
        new Vector2(405,-1815),                            // back straight + SW hairpin
        new Vector2(505,-1895), new Vector2(715,-1912),
        new Vector2(910,-1905), new Vector2(1025,-1800),
        new Vector2(1075,-1720),                           // final corners over Binhai
    };
    static Vector2[] centreline;
    // smoothed closed centreline (Catmull-Rom, 16 subdivisions, ~12 m samples,
    // min corner radius ~20 m: no polygonal kinks)
    public static Vector2[] Centreline {
        get {
            if (centreline != null) return centreline;
            var pts = new List<Vector2>();
            int n = ControlPts.Length;
            for (int i = 0; i < n; i++) {
                var p0 = ControlPts[(i + n - 1) % n]; var p1 = ControlPts[i];
                var p2 = ControlPts[(i + 1) % n]; var p3 = ControlPts[(i + 2) % n];
                for (int k = 0; k < 16; k++) {
                    float t = k / 16f, t2 = t * t, t3 = t2 * t;
                    pts.Add(0.5f * ((2f * p1) + (-p0 + p2) * t +
                            (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                            (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
                }
            }
            centreline = pts.ToArray();
            return centreline;
        }
    }
    public static float LapLength {
        get {
            var c = Centreline; float L = 0f;
            for (int i = 0; i < c.Length; i++) L += Vector2.Distance(c[i], c[(i + 1) % c.Length]);
            return L;
        }
    }
    // distance from a Shenzhen-local point to the centreline
    public static float Dist(Vector2 p) {
        if (p.x < 300f || p.x > 1250f || p.y < -2050f || p.y > -400f) return 9999f;
        var c = Centreline; float best = float.MaxValue;
        for (int i = 0; i < c.Length; i++) {
            var a = c[i]; var ab = c[(i + 1) % c.Length] - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float d = (a + ab * t - p).sqrMagnitude;
            if (d < best) best = d;
        }
        return Mathf.Sqrt(best);
    }
    public const float BuildingMargin = 25f;
    // building footprint (flat [x,z,...]) within BuildingMargin of the
    // centreline: suppressed so the 1:1 circuit fits (lan: 把建筑去掉)
    public static bool BuildingSuppressed(IList<float> p) {
        if (p == null || p.Count < 6) return false;
        float mnx = float.MaxValue, mnz = float.MaxValue, mxx = -mnx, mxz = -mnz;
        for (int i = 0; i + 1 < p.Count; i += 2) {
            mnx = Mathf.Min(mnx, p[i]); mxx = Mathf.Max(mxx, p[i]);
            mnz = Mathf.Min(mnz, p[i + 1]); mxz = Mathf.Max(mxz, p[i + 1]);
        }
        if (mxx < 380f || mnx > 1150f || mxz < -1980f || mnz > -480f) return false;
        for (int i = 0; i + 1 < p.Count; i += 2) {
            var v = new Vector2(p[i], p[i + 1]);
            var w = new Vector2(p[(i + 2) % p.Count], p[(i + 3) % p.Count]);
            if (Dist(v) < BuildingMargin || Dist((v + w) * 0.5f) < BuildingMargin) return true;
        }
        return false;
    }
}

public partial class PeakRoadGame {
    // access ramp: main straight south end east to the coast road
    // (which joins Binhai Ave); Shenzhen-local
    static readonly Vector2[] SeaRampPts = {
        new Vector2(1100,-1640), new Vector2(1148,-1698), new Vector2(1192,-1762),
    };
    Vector2[] seaWorld; float seaY; float[] seaH; float[] seaKerb; float[] seaHalf;
    Vector2[] rampWorld; float[] rampH;
    public bool SeaCircuitBuilt => seaBuilt;
    bool seaBuilt;

    void BuildSeaCircuit() {
        if (seaBuilt || world == null || world.ShenzhenRoot == null) return;
        seaBuilt = true;
        var pts = SeaCircuitArea.Centreline;
        int n = pts.Length;
        seaWorld = new Vector2[n];
        var groundYs = new List<float>();
        for (int i = 0; i < n; i++) {
            // ShenzhenToWorld was captured at load (absolute world);
            // TransformPoint would double-shift under WorldRoot after a
            // floating-origin recentre
            var w = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(pts[i].x, 0f, pts[i].y));
            seaWorld[i] = new Vector2(w.x, w.z);
            groundYs.Add(world.Ground(seaWorld[i]));
        }
        // road crossings (at grade): a baked road surface under the sample,
        // outside the Binhai bridge zone (local z < -1760)
        var cross = new bool[n]; var roadH = new float[n];
        for (int i = 0; i < n; i++) {
            if (pts[i].y < -1760f) continue;
            var hit = world.Query(seaWorld[i], groundYs[i] + 1f, false, 4f);
            if (hit.ok && !hit.structure) { cross[i] = true; roadH[i] = hit.h; }
        }
        // deck height: smoothed ground + 0.55, blended to road height at
        // crossings, +5.4 m bridge lift over Binhai Ave (south section)
        seaH = new float[n];
        for (int i = 0; i < n; i++) {
            float sum = 0f;
            for (int k = -6; k <= 6; k++) sum += groundYs[(i + k + n) % n];
            float h = sum / 13f + 0.55f;
            float lift = 5.4f * SeaSmooth((-1760f - pts[i].y) / 110f);
            h += lift;
            if (cross[i]) {
                // blend over +-4 samples so the deck meets the road flat
                float wgt = 0f, acc = 0f;
                for (int k = -4; k <= 4; k++) {
                    int j = (i + k + n) % n;
                    if (!cross[j]) continue;
                    float w = 1f - Mathf.Abs(k) / 5f;
                    acc += w * (roadH[j] + 0.05f); wgt += w;
                }
                if (wgt > 0f) h = Mathf.Lerp(h, acc / wgt, 0.85f);
            }
            seaH[i] = h;
        }
        // smooth the height profile (bridge ramps, crossing blends)
        for (int pass = 0; pass < 2; pass++) {
            var src = (float[])seaH.Clone();
            for (int i = 0; i < n; i++) {
                float sum = 0f;
                for (int k = -3; k <= 3; k++) sum += src[(i + k + n) % n];
                seaH[i] = sum / 7f;
            }
        }
        seaY = seaH[0];
        // curvature -> large corner kerbs: 1.2 m on straights, up to 4.0 m
        // in corners, interrupted at road crossings; asphalt 13 m, 14 m on
        // the main straight
        seaKerb = new float[n]; seaHalf = new float[n];
        var curv = new float[n];
        for (int i = 0; i < n; i++) {
            var d0 = (pts[i] - pts[(i + n - 1) % n]).normalized;
            var d1 = (pts[(i + 1) % n] - pts[i]).normalized;
            curv[i] = Vector2.Angle(d0, d1);   // degrees per ~12 m sample
        }
        for (int i = 0; i < n; i++) {
            float c = 0f;
            for (int k = -4; k <= 4; k++) c = Mathf.Max(c, curv[(i + k + n) % n]);
            float corner = SeaSmooth((c - 2.5f) / 7f);
            seaKerb[i] = Mathf.Lerp(1.2f, 4.0f, corner);
            seaHalf[i] = Mathf.Lerp(6.5f, 7.0f, 1f - corner);
            for (int k = -3; k <= 3; k++)
                if (cross[(i + k + n) % n]) seaKerb[i] = Mathf.Min(seaKerb[i], 0.15f);
        }
        // access ramp heights: circuit deck at the top, coast road at bottom
        rampWorld = new Vector2[SeaRampPts.Length];
        rampH = new float[SeaRampPts.Length];
        for (int i = 0; i < SeaRampPts.Length; i++) {
            var w = world.ShenzhenToWorld.MultiplyPoint3x4(
                new Vector3(SeaRampPts[i].x, 0f, SeaRampPts[i].y));
            rampWorld[i] = new Vector2(w.x, w.z);
        }
        float rampRoadY = world.Ground(rampWorld[rampWorld.Length - 1]);
        var rampHit = world.Query(rampWorld[rampWorld.Length - 1], rampRoadY + 3f, false, 6f);
        if (rampHit.ok) rampRoadY = rampHit.h;
        for (int i = 0; i < rampH.Length; i++)
            rampH[i] = Mathf.Max(Mathf.Lerp(seaH[0], rampRoadY, (float)i / (rampH.Length - 1)),
                                 world.Ground(rampWorld[i]) + 0.4f);

        var root = new GameObject("SeaCircuit").transform;
        // MUST hang under WorldRoot (children use localPosition = absolute
        // world coords): unparented, the floating-origin recentre left the
        // circuit behind (minimap yes, approach no - lan 2026-12-21)
        if (worldRoot != null) root.SetParent(worldRoot, false);

        var centre = new Vector3[n]; var side = new Vector3[n];
        for (int i = 0; i < n; i++) {
            centre[i] = new Vector3(seaWorld[i].x, seaH[i] + 0.32f, seaWorld[i].y);
            var d = seaWorld[(i + 1) % n] - seaWorld[(i + n - 1) % n];
            side[i] = new Vector3(d.y, 0f, -d.x).normalized;
        }
        Material Flat(Color c, float smooth) {
            var m = Urp.Lit(c, 0f, smooth);
            m.SetFloat("_Cull", 0f);   // ribbons seen from both sides
            return m;
        }
        // concrete runoff apron under/around the ribbon (no outer platform)
        Ribbon(root, "apron", centre, side,
               i => -(seaHalf[i] + seaKerb[i] + 3f), i => seaHalf[i] + seaKerb[i] + 3f,
               -0.18f, Flat(new Color(0.42f, 0.43f, 0.44f), 0.2f));
        // asphalt
        Ribbon(root, "asphalt", centre, side, i => -seaHalf[i], i => seaHalf[i],
               0f, Flat(new Color(0.16f, 0.16f, 0.17f), 0.15f));
        // large red/white corner kerbs, alternating every ~12 m
        var kerbRed = Flat(new Color(0.75f, 0.12f, 0.10f), 0.2f);
        var kerbWhite = Flat(Color.white, 0.2f);
        foreach (var sgn in new[] { -1f, 1f }) {
            var redV = new List<Vector3>(); var redT = new List<int>();
            var whiteV = new List<Vector3>(); var whiteT = new List<int>();
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                var v = i % 2 == 0 ? redV : whiteV;
                var t = i % 2 == 0 ? redT : whiteT;
                int b = v.Count;
                v.Add(centre[i] + side[i] * (sgn * seaHalf[i]) + Vector3.up * 0.04f);
                v.Add(centre[i] + side[i] * (sgn * (seaHalf[i] + seaKerb[i])) + Vector3.up * 0.04f);
                v.Add(centre[j] + side[j] * (sgn * seaHalf[j]) + Vector3.up * 0.04f);
                v.Add(centre[j] + side[j] * (sgn * (seaHalf[j] + seaKerb[j])) + Vector3.up * 0.04f);
                t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            MakeMesh(root, sgn < 0 ? "kerb L red" : "kerb R red", redV, redT, null, kerbRed);
            MakeMesh(root, sgn < 0 ? "kerb L white" : "kerb R white", whiteV, whiteT, null, kerbWhite);
        }
        // barriers at the runoff edge (gaps at crossings) + bridge skirt/pillars
        var barrierMat = Flat(new Color(0.72f, 0.74f, 0.76f), 0.35f);
        foreach (var sgn in new[] { -1f, 1f }) {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                if (cross[i] || cross[j]) continue;
                if (sgn > 0 && (i < 5 || i > n - 6)) continue;   // access ramp mouth
                float oi = sgn * (seaHalf[i] + seaKerb[i] + 2.8f);
                float oj = sgn * (seaHalf[j] + seaKerb[j] + 2.8f);
                int b = v.Count;
                v.Add(centre[i] + side[i] * oi - Vector3.up * 0.15f);
                v.Add(centre[i] + side[i] * oi + Vector3.up * 0.85f);
                v.Add(centre[j] + side[j] * oj - Vector3.up * 0.15f);
                v.Add(centre[j] + side[j] * oj + Vector3.up * 0.85f);
                t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            MakeMesh(root, sgn < 0 ? "barrier L" : "barrier R", v, t, null, barrierMat);
        }
        foreach (var sgn in new[] { -1f, 1f }) {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                if (pts[i].y > -1740f && pts[j].y > -1740f) continue;   // bridge section only
                float oi = sgn * (seaHalf[i] + seaKerb[i] + 3f);
                float oj = sgn * (seaHalf[j] + seaKerb[j] + 3f);
                int b = v.Count;
                v.Add(centre[i] + side[i] * oi - Vector3.up * 0.18f);
                v.Add(centre[i] + side[i] * oi - Vector3.up * 1.7f);
                v.Add(centre[j] + side[j] * oj - Vector3.up * 0.18f);
                v.Add(centre[j] + side[j] * oj - Vector3.up * 1.7f);
                t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            MakeMesh(root, sgn < 0 ? "bridge skirt L" : "bridge skirt R", v, t, null, barrierMat);
        }
        int pillars = 0;
        for (int i = 0; i < n; i += 3) {
            float deck = seaH[i] + 0.32f, g = groundYs[i];
            if (deck - g < 2.2f) continue;
            var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
            post.name = "bridge pillar"; post.transform.SetParent(root, false);
            post.transform.localPosition = new Vector3(seaWorld[i].x, (deck + g) * 0.5f - 0.4f, seaWorld[i].y);
            post.transform.localScale = new Vector3(1.6f, deck - g, 1.6f);
            post.GetComponent<MeshRenderer>().sharedMaterial = barrierMat;
            Object.Destroy(post.GetComponent<Collider>());
            pillars++;
        }
        // access ramp: pitched asphalt boxes, 9 m wide
        var asphaltMat = Flat(new Color(0.16f, 0.16f, 0.17f), 0.15f);
        for (int i = 0; i + 1 < rampWorld.Length; i++) {
            var a = new Vector3(rampWorld[i].x, rampH[i] + 0.32f, rampWorld[i].y);
            var b = new Vector3(rampWorld[i + 1].x, rampH[i + 1] + 0.32f, rampWorld[i + 1].y);
            var mid = (a + b) * 0.5f; var d = b - a;
            var seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            seg.name = "access ramp"; seg.transform.SetParent(root, false);
            seg.transform.localPosition = mid - Vector3.up * 0.3f;
            seg.transform.rotation = Quaternion.LookRotation(d.normalized);
            seg.transform.localScale = new Vector3(9f, 0.6f, d.magnitude + 2f);
            seg.GetComponent<MeshRenderer>().sharedMaterial = asphaltMat;
            Object.Destroy(seg.GetComponent<Collider>());
        }
        // start gantry on the main straight (local 1100,-1250)
        var gw = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(1100f, 0f, -1250f));
        var gBase = new Vector3(gw.x, seaH[37] + 0.32f, gw.z);
        var gSide = side[37];
        foreach (var sgn in new[] { -1f, 1f }) {
            var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
            post.transform.SetParent(root, false);
            post.transform.localPosition = gBase + gSide * (sgn * 9.5f) + Vector3.up * 4f;
            post.transform.localScale = new Vector3(0.6f, 8f, 0.6f);
            post.GetComponent<MeshRenderer>().sharedMaterial = barrierMat;
            Object.Destroy(post.GetComponent<Collider>());
        }
        var beam = GameObject.CreatePrimitive(PrimitiveType.Cube);
        beam.transform.SetParent(root, false);
        beam.transform.localPosition = gBase + Vector3.up * 8f;
        beam.transform.rotation = Quaternion.LookRotation(new Vector3(gSide.z, 0f, -gSide.x));
        beam.transform.localScale = new Vector3(20f, 1.2f, 0.6f);
        beam.GetComponent<MeshRenderer>().sharedMaterial = Flat(new Color(0.1f, 0.55f, 0.3f), 0.4f);
        Object.Destroy(beam.GetComponent<Collider>());
        int crossN = 0; foreach (var c in cross) if (c) crossN++;
        Debug.Log($"SeaCircuit 1:1: lap {SeaCircuitArea.LapLength:0} m, {n} samples, " +
                  $"crossing samples {crossN}, bridge pillars {pillars}, deck y {seaY:0.0}");
    }

    static float SeaSmooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

    // flat ribbon mesh between two lateral offsets (merged, one draw call)
    static void Ribbon(Transform parent, string name, Vector3[] centre, Vector3[] side,
                       System.Func<int, float> offL, System.Func<int, float> offR,
                       float yOff, Material mat) {
        int n = centre.Length;
        var v = new List<Vector3>(n * 2); var t = new List<int>(n * 6);
        for (int i = 0; i < n; i++) {
            v.Add(centre[i] + side[i] * offL(i) + Vector3.up * yOff);
            v.Add(centre[i] + side[i] * offR(i) + Vector3.up * yOff);
        }
        for (int i = 0; i < n; i++) {
            int j = (i + 1) % n, b = i * 2, c = j * 2;
            t.AddRange(new[] { b, c, b + 1, b + 1, c, c + 1 });
        }
        MakeMesh(parent, name, v, t, null, mat);
    }

    static void MakeMesh(Transform parent, string name, List<Vector3> v, List<int> t,
                         List<Color> cols, Material mat) {
        if (v.Count == 0 || t.Count == 0) return;
        var go = new GameObject(name); go.transform.SetParent(parent, false);
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(v); mesh.SetTriangles(t, 0);
        if (cols != null) mesh.SetColors(cols);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().mesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
    }

    // closed centreline in world coords for the minimap road list
    Vector3[] SeaMinimapPts() {
        if (world == null) return null;
        var c = SeaCircuitArea.Centreline;
        var pts = new Vector3[c.Length / 4 + 1];
        for (int i = 0; i < pts.Length; i++) {
            var p = c[(i * 4) % c.Length];
            pts[i] = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(p.x, 0f, p.y));
        }
        return pts;
    }

    // drivable surface: asphalt + large corner kerbs at full speed
    bool SeaCircuitSurface(Vector2 p, float ys, out float h) {
        h = seaY + 0.32f;
        if (!seaBuilt || seaWorld == null) return false;
        if (rampWorld != null) {
            for (int i = 0; i + 1 < rampWorld.Length; i++) {
                var a = rampWorld[i]; var ab = rampWorld[i + 1] - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                if ((p - (a + ab * t)).sqrMagnitude < 4.8f * 4.8f) {
                    float rh = Mathf.Lerp(rampH[i], rampH[i + 1], t) + 0.32f;
                    if (ys > rh - 3f && ys < rh + 6f) { h = rh; return true; }
                }
            }
        }
        float bestD = float.MaxValue, bestH = 0f, bestLim = 0f;
        for (int i = 0; i < seaWorld.Length; i++) {
            var a = seaWorld[i]; var b = seaWorld[(i + 1) % seaWorld.Length];
            var ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float d = (p - (a + ab * t)).magnitude;
            if (d < bestD) {
                bestD = d;
                bestH = Mathf.Lerp(seaH[i], seaH[(i + 1) % seaWorld.Length], t) + 0.32f;
                bestLim = Mathf.Lerp(seaHalf[i] + seaKerb[i],
                                     seaHalf[(i + 1) % seaWorld.Length] + seaKerb[(i + 1) % seaWorld.Length], t);
            }
        }
        if (bestD > bestLim || ys < bestH - 3f || ys > bestH + 6f) return false;
        h = bestH;
        return true;
    }
}
