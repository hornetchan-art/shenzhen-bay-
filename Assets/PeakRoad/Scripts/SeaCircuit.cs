using System.Collections.Generic;
using UnityEngine;

// Sea circuit (lan 2026-12-20/21): Zhuhai International Circuit layout
// shape at 1:1 scale, code-generated, not Blender. Measured from the
// centreline below (Catmull-Rom, 16 subdivisions): lap 4.286 km (real
// 4.319 km, 99.2%), main straight 900 m on the east side, footprint
// x 395..1102, z -1916..-589 (707 x 1327 m) in Shenzhen-local metres,
// rotated 90 degrees clockwise on the marked green land south of Chunsun.
// Redesign (lan 2026-12-21 "整体升高5米 角度位置可以略微调整 用围栏
// 和道路一个建造标准 引道在春笋 中间草地变成海 边缘和道路之间有
// 弧度的白色沙滩 欢迎页有一个海上春笋赛道", corrected same evening:
// "不是赛道边缘 是那个草地 也就是海的边缘 不是刚好有一个入海口吗"):
// the whole circuit is raised +5 m on a grass causeway island, the infield
// grass becomes a lagoon sea, and the curved white beach follows the SEA
// edge - the lagoon shoreline and the bay inlet mouth east of the circuit,
// between the water and the road - not a sand ring on the track edge.
// Catch fencing both track edges, road crossings are bridges with tapered
// fence/barrier continuity and finished ends (same construction standard
// as roads), access ramp from the Chunsun side merging into the T1
// section. Angle/position kept (fits cleanly at 1:1). Buildings within
// 25 m of the centreline or inside the lagoon are suppressed at runtime
// (reversible, data untouched); Chunsun tower and stadium dome stay.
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
    // inside the circuit loop (the lagoon infield)
    public static bool Inside(Vector2 p) {
        if (p.x < 380f || p.x > 1150f || p.y < -1980f || p.y > -480f) return false;
        var c = Centreline; bool inside = false;
        for (int i = 0; i < c.Length; i++) {
            var a = c[i]; var b = c[(i + 1) % c.Length];
            if ((a.y > p.y) != (b.y > p.y) &&
                p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
        }
        return inside;
    }
    // in the lagoon water itself (inside, clear of the causeway/beach)
    public static bool InLagoon(Vector2 p) => Inside(p) && Dist(p) > 30f;
    public const float BuildingMargin = 25f;
    // building footprint (flat [x,z,...]) within BuildingMargin of the
    // centreline or inside the lagoon: suppressed so the raised island
    // circuit fits (lan: 把建筑去掉 / 中间草地变成海)
    public static bool BuildingSuppressed(IList<float> p) {
        if (p == null || p.Count < 6) return false;
        float mnx = float.MaxValue, mnz = float.MaxValue, mxx = -mnx, mxz = -mnz;
        var centroid = Vector2.zero; int cnt = 0;
        for (int i = 0; i + 1 < p.Count; i += 2) {
            mnx = Mathf.Min(mnx, p[i]); mxx = Mathf.Max(mxx, p[i]);
            mnz = Mathf.Min(mnz, p[i + 1]); mxz = Mathf.Max(mxz, p[i + 1]);
            centroid += new Vector2(p[i], p[i + 1]); cnt++;
        }
        if (mxx < 380f || mnx > 1150f || mxz < -1980f || mnz > -480f) return false;
        if (cnt > 0 && Inside(centroid / cnt)) return true;   // standing in the lagoon
        for (int i = 0; i + 1 < p.Count; i += 2) {
            var v = new Vector2(p[i], p[i + 1]);
            var w = new Vector2(p[(i + 2) % p.Count], p[(i + 3) % p.Count]);
            if (Dist(v) < BuildingMargin || Dist((v + w) * 0.5f) < BuildingMargin) return true;
        }
        return false;
    }
}

public partial class PeakRoadGame {
    // access ramp from the Chunsun side (lan: 引道在春笋): starts on the
    // road east of Chunsun tower (680,-798) at (806,-777), sweeps north
    // over the lagoon's NE corner and merges westbound into the T1 section
    // at control point (955,-590) = centreline sample 80. The old
    // coast-road ramp is removed (redundant, wrong side).
    static readonly Vector2[] SeaRampCtrl = {
        new Vector2(806,-777), new Vector2(875,-725), new Vector2(940,-675),
        new Vector2(980,-625), new Vector2(955,-590),
    };
    const int SeaRampMerge = 80;      // centreline sample the ramp merges at
    const int SeaSpawnSample = 37;    // main straight start gantry (1100,-1250)
    Vector2[] seaWorld; float seaY; float[] seaH; float[] seaKerb; float[] seaHalf;
    Vector2[] rampWorld; float[] rampH; float lagoonY;
    public bool SeaCircuitBuilt => seaBuilt;
    bool seaBuilt;
    // welcome-page "海上春笋赛道" entry: GameMenu sets this, the game then
    // spawns on the circuit main straight instead of the Binhai start
    public static bool SpawnSeaCircuit;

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
        // road crossings: a baked road surface under the sample. The raised
        // deck bridges over them; embankment/beach pause there and bridge
        // fascia + pillars take over (finished ends, no step, no wall
        // across the road below)
        var cross = new bool[n];
        for (int i = 0; i < n; i++) {
            var hit = world.Query(seaWorld[i], groundYs[i] + 1f, false, 4f);
            if (hit.ok && !hit.structure) cross[i] = true;
        }
        var crossWide = new bool[n];   // crossings widened for embankment gaps
        for (int i = 0; i < n; i++)
            for (int k = -2; k <= 2; k++)
                if (cross[(i + k + n) % n]) crossWide[i] = true;
        // deck height: smoothed ground + 5.55 m (was +0.55, lan: 整体升高5米).
        // Uniform raise, no at-grade blends: every road crossing is a bridge
        // with ~5 m clearance under the deck structure.
        seaH = new float[n];
        for (int i = 0; i < n; i++) {
            float sum = 0f;
            for (int k = -6; k <= 6; k++) sum += groundYs[(i + k + n) % n];
            seaH[i] = sum / 13f + 5.55f;
        }
        for (int pass = 0; pass < 2; pass++) {
            var src = (float[])seaH.Clone();
            for (int i = 0; i < n; i++) {
                float sum = 0f;
                for (int k = -3; k <= 3; k++) sum += src[(i + k + n) % n];
                seaH[i] = sum / 7f;
            }
        }
        seaY = seaH[SeaSpawnSample];
        // curvature -> large corner kerbs: 1.2 m on straights, up to 4.0 m
        // in corners, continuous over bridges; asphalt 13 m, 14 m main straight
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
        }
        // lagoon water level: cover the infield terrain (85th percentile of
        // sampled infield ground + 0.2), below the beach toe and deck
        var lagoonGround = new List<float>();
        for (float lx = 420f; lx <= 1080f; lx += 24f)
            for (float lz = -1900f; lz <= -620f; lz += 24f) {
                var lp = new Vector2(lx, lz);
                if (!SeaCircuitArea.InLagoon(lp)) continue;
                var w = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(lx, 0f, lz));
                lagoonGround.Add(world.Ground(new Vector2(w.x, w.z)));
            }
        lagoonGround.Sort();
        lagoonY = lagoonGround.Count > 0
            ? lagoonGround[Mathf.Min(lagoonGround.Count - 1, (int)(lagoonGround.Count * 0.85f))] + 0.2f
            : seaY - 5f;

        // access ramp centreline (Catmull-Rom through the control points)
        var rampLocal = new List<Vector2>();
        for (int i = 0; i + 1 < SeaRampCtrl.Length; i++) {
            var p0 = SeaRampCtrl[Mathf.Max(0, i - 1)]; var p1 = SeaRampCtrl[i];
            var p2 = SeaRampCtrl[i + 1];
            var p3 = SeaRampCtrl[Mathf.Min(SeaRampCtrl.Length - 1, i + 2)];
            for (int k = 0; k < 12; k++) {
                float t = k / 12f, t2 = t * t, t3 = t2 * t;
                rampLocal.Add(0.5f * ((2f * p1) + (-p0 + p2) * t +
                        (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                        (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
            }
        }
        rampLocal.Add(SeaRampCtrl[SeaRampCtrl.Length - 1]);
        rampWorld = new Vector2[rampLocal.Count];
        rampH = new float[rampLocal.Count];
        for (int i = 0; i < rampLocal.Count; i++) {
            var w = world.ShenzhenToWorld.MultiplyPoint3x4(
                new Vector3(rampLocal[i].x, 0f, rampLocal[i].y));
            rampWorld[i] = new Vector2(w.x, w.z);
        }
        float rampRoadY = world.Ground(rampWorld[0]);
        var rampHit = world.Query(rampWorld[0], rampRoadY + 3f, false, 6f);
        if (rampHit.ok) rampRoadY = rampHit.h;
        for (int i = 0; i < rampLocal.Count; i++) {
            float t = (float)i / (rampLocal.Count - 1);
            float h = Mathf.Lerp(rampRoadY, seaH[SeaRampMerge], SeaSmooth(t));
            // stay a causeway over the lagoon/beach, never buried
            h = Mathf.Max(h, Mathf.Min(seaH[SeaRampMerge],
                                       world.Ground(rampWorld[i]) + 0.4f));
            rampH[i] = h;
        }
        rampH[rampH.Length - 1] = seaH[SeaRampMerge];

        var root = new GameObject("SeaCircuit").transform;
        // MUST hang under WorldRoot (children use localPosition = absolute
        // world coords): unparented, the floating-origin recentre left the
        // circuit behind (minimap yes, approach no - lan 2026-12-21)
        if (worldRoot != null) root.SetParent(worldRoot, false);

        var centre = new Vector3[n]; var side = new Vector3[n];
        for (int i = 0; i < n; i++) {
            centre[i] = new Vector3(seaWorld[i].x, seaH[i] + 0.32f, seaWorld[i].y);
            var d = seaWorld[(i + 1) % n] - seaWorld[(i + n - 1) % n];
            side[i] = new Vector3(d.y, 0f, -d.x).normalized;   // +side = outside
        }
        Material Flat(Color c, float smooth, float metal = 0f) {
            var m = Urp.Lit(c, metal, smooth);
            m.SetFloat("_Cull", 0f);   // ribbons seen from both sides
            return m;
        }
        var asphaltMat = Flat(new Color(0.16f, 0.16f, 0.17f), 0.15f);
        var concreteMat = Flat(new Color(0.42f, 0.43f, 0.44f), 0.2f);
        var grassMat = Flat(new Color(0.36f, 0.50f, 0.30f), 0.1f);
        var sandMat = Flat(new Color(0.94f, 0.91f, 0.83f), 0.12f);       // white beach
        var wetSandMat = Flat(new Color(0.82f, 0.78f, 0.68f), 0.25f);
        var fenceMat = Flat(new Color(0.62f, 0.65f, 0.68f), 0.4f, 0.6f);

        // concrete runoff apron under/around the ribbon
        Ribbon(root, "apron", centre, side,
               i => -(seaHalf[i] + seaKerb[i] + 3f), i => seaHalf[i] + seaKerb[i] + 3f,
               -0.18f, concreteMat);
        // asphalt
        Ribbon(root, "asphalt", centre, side, i => -seaHalf[i], i => seaHalf[i],
               0f, asphaltMat);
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

        // grass causeway embankment: sloped sides from the apron edge down
        // to the ground (outside) / lagoon shore (inside). Pauses at road
        // crossings (bridge there) and at the ramp merge (inside).
        bool RampMouth(int i) {
            int d = Mathf.Min(Mathf.Abs(i - SeaRampMerge), n - Mathf.Abs(i - SeaRampMerge));
            return d <= 5;
        }
        foreach (var sgn in new[] { -1f, 1f }) {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                if (crossWide[i] || crossWide[j]) continue;
                if (sgn < 0 && (RampMouth(i) || RampMouth(j))) continue;
                // profile: apron edge -> mid slope -> toe
                float[] off = { 0f, 7f, 15f, 22f };
                for (int s = 0; s + 1 < off.Length; s++) {
                    int b = v.Count;
                    foreach (var k in new[] { i, j }) {
                        float a = seaHalf[k] + seaKerb[k] + 3f;
                        float toeY = sgn < 0 ? lagoonY + 0.55f : groundYs[k] + 0.12f;
                        float deckY = seaH[k] + 0.14f;
                        float y0 = Mathf.Lerp(deckY, toeY, SeaSmooth(off[s] / 22f));
                        float y1 = Mathf.Lerp(deckY, toeY, SeaSmooth(off[s + 1] / 22f));
                        v.Add(new Vector3(centre[k].x, y0, centre[k].z) + side[k] * (sgn * (a + off[s])));
                        v.Add(new Vector3(centre[k].x, y1, centre[k].z) + side[k] * (sgn * (a + off[s + 1])));
                    }
                    // verts: i0 i1 j0 j1
                    t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
                }
            }
            MakeMesh(root, sgn < 0 ? "embankment in" : "embankment out", v, t, null, grassMat);
        }

        // lagoon sea (infield grass becomes water): grid cells inside the
        // loop clear of the causeway, same water material as Shenzhen Bay
        {
            var v = new List<Vector3>(); var t = new List<int>();
            const float step = 8f;
            for (float lx = 400f; lx < 1100f; lx += step)
                for (float lz = -1912f; lz < -592f; lz += step) {
                    var c = new Vector2(lx + step / 2f, lz + step / 2f);
                    if (!SeaCircuitArea.InLagoon(c)) continue;
                    int b = v.Count;
                    foreach (var q in new[] {
                            new Vector2(lx, lz), new Vector2(lx, lz + step),
                            new Vector2(lx + step, lz), new Vector2(lx + step, lz + step) }) {
                        var w = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(q.x, 0f, q.y));
                        v.Add(new Vector3(w.x, lagoonY, w.z));
                    }
                    t.AddRange(new[] { b, b + 1, b + 2, b + 2, b + 1, b + 3 });
                }
            MakeMesh(root, "lagoon sea", v, t, null,
                     Urp.Water(new Color(0.17f, 0.34f, 0.4f)));
        }

        // curved white beach along the SEA edge (lan correction: not the
        // track edge): (a) lagoon shoreline band sloping into the water,
        // between the lagoon and the grass causeway toe; (b) the bay inlet
        // mouth east of the circuit, between the sea and the coast road.
        {
            var v = new List<Vector3>(); var t = new List<int>();
            var vw = new List<Vector3>(); var tw = new List<int>();
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                if (RampMouth(i) || RampMouth(j)) continue;
                // shoreline profile (inside, sgn -1): dry sand at the toe,
                // wet sand at the waterline, under water at the inner edge
                float[] off = { 14f, 24f, 36f };
                float[] ys = { lagoonY + 0.55f, lagoonY + 0.12f, lagoonY - 0.35f };
                for (int s = 0; s + 1 < off.Length; s++) {
                    var vv = s == 0 ? v : vw; var tt = s == 0 ? t : tw;
                    int b = vv.Count;
                    foreach (var k in new[] { i, j }) {
                        float a = seaHalf[k] + seaKerb[k] + 3f;
                        vv.Add(new Vector3(centre[k].x, ys[s], centre[k].z) - side[k] * (a + off[s]));
                        vv.Add(new Vector3(centre[k].x, ys[s + 1], centre[k].z) - side[k] * (a + off[s + 1]));
                    }
                    tt.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
                }
            }
            MakeMesh(root, "lagoon beach", v, t, null, sandMat);
            MakeMesh(root, "lagoon wet sand", vw, tw, null, wetSandMat);
        }
        BuildInletBeach(root, sandMat, wetSandMat);

        // barriers at the runoff edge + catch fencing behind them (围栏):
        // continuous both sides, over bridges too; only opening is the
        // ramp merge on the inside. Fence = galvanised wire grid (posts,
        // vertical wires, horizontal rails) as merged opaque geometry.
        var barrierMat = Flat(new Color(0.72f, 0.74f, 0.76f), 0.35f);
        foreach (var sgn in new[] { -1f, 1f }) {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                if (sgn < 0 && (RampMouth(i) || RampMouth(j))) continue;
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
            BuildFence(root, centre, side, i => sgn * (seaHalf[i] + seaKerb[i] + 3.4f),
                       i => sgn < 0 && RampMouth(i), fenceMat,
                       sgn < 0 ? "fence L" : "fence R");
        }
        // bridge fascia + pillars at road crossings (embankment pauses there)
        foreach (var sgn in new[] { -1f, 1f }) {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                if (!crossWide[i] && !crossWide[j]) continue;
                float oi = sgn * (seaHalf[i] + seaKerb[i] + 3f);
                float oj = sgn * (seaHalf[j] + seaKerb[j] + 3f);
                int b = v.Count;
                v.Add(centre[i] + side[i] * oi - Vector3.up * 0.18f);
                v.Add(centre[i] + side[i] * oi - Vector3.up * 1.1f);
                v.Add(centre[j] + side[j] * oj - Vector3.up * 0.18f);
                v.Add(centre[j] + side[j] * oj - Vector3.up * 1.1f);
                t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            MakeMesh(root, sgn < 0 ? "bridge fascia L" : "bridge fascia R", v, t, null, concreteMat);
        }
        int pillars = 0;
        for (int i = 0; i < n; i += 2) {
            if (!crossWide[i]) continue;
            float deck = seaH[i] + 0.14f, g = groundYs[i];
            if (deck - g < 2.2f) continue;
            var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
            post.name = "bridge pillar"; post.transform.SetParent(root, false);
            post.transform.localPosition = new Vector3(seaWorld[i].x, (deck + g) * 0.5f, seaWorld[i].y);
            post.transform.localScale = new Vector3(1.6f, deck - g, 1.6f);
            post.GetComponent<MeshRenderer>().sharedMaterial = concreteMat;
            Object.Destroy(post.GetComponent<Collider>());
            pillars++;
        }

        // access ramp: asphalt ribbon flaring into the merge, grass
        // embankment sides, fencing both sides tapering into the circuit
        // fence (road standard: no step, finished ends)
        {
            int m = rampWorld.Length;
            var rc = new Vector3[m]; var rs = new Vector3[m];
            for (int i = 0; i < m; i++) {
                rc[i] = new Vector3(rampWorld[i].x, rampH[i] + 0.32f, rampWorld[i].y);
                var d = rampWorld[Mathf.Min(m - 1, i + 1)] - rampWorld[Mathf.Max(0, i - 1)];
                rs[i] = new Vector3(d.y, 0f, -d.x).normalized;
            }
            float RampHalf(int i) => Mathf.Lerp(4.5f, 6.5f,
                SeaSmooth(((float)i / (m - 1) - 0.8f) / 0.2f));
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i + 1 < m; i++) {
                int b = v.Count;
                v.Add(rc[i] - rs[i] * RampHalf(i)); v.Add(rc[i] + rs[i] * RampHalf(i));
                v.Add(rc[i + 1] - rs[i + 1] * RampHalf(i + 1));
                v.Add(rc[i + 1] + rs[i + 1] * RampHalf(i + 1));
                t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            MakeMesh(root, "access ramp", v, t, null, asphaltMat);
            foreach (var sgn in new[] { -1f, 1f }) {
                var ev = new List<Vector3>(); var et = new List<int>();
                for (int i = 0; i + 1 < m; i++) {
                    float[] off = { 0f, 6f, 12f };
                    for (int s = 0; s + 1 < off.Length; s++) {
                        int b = ev.Count;
                        foreach (var k in new[] { i, i + 1 }) {
                            float toeY = Mathf.Min(rc[k].y - 0.1f,
                                Mathf.Max(lagoonY + 0.3f, world.Ground(rampWorld[k]) + 0.1f));
                            float y0 = Mathf.Lerp(rc[k].y - 0.1f, toeY, SeaSmooth(off[s] / 12f));
                            float y1 = Mathf.Lerp(rc[k].y - 0.1f, toeY, SeaSmooth(off[s + 1] / 12f));
                            ev.Add(new Vector3(rc[k].x, y0, rc[k].z) + rs[k] * (sgn * (RampHalf(k) + off[s])));
                            ev.Add(new Vector3(rc[k].x, y1, rc[k].z) + rs[k] * (sgn * (RampHalf(k) + off[s + 1])));
                        }
                        et.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
                    }
                }
                MakeMesh(root, sgn < 0 ? "ramp embankment L" : "ramp embankment R",
                         ev, et, null, grassMat);
                BuildFence(root, rc, rs, i => sgn * (RampHalf(i) + 0.6f),
                           i => i >= m - 3, fenceMat,
                           sgn < 0 ? "ramp fence L" : "ramp fence R", open: true);
            }
        }

        // start gantry on the main straight (local 1100,-1250)
        var gw = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(1100f, 0f, -1250f));
        var gBase = new Vector3(gw.x, seaH[SeaSpawnSample] + 0.32f, gw.z);
        var gSide = side[SeaSpawnSample];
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
        Debug.Log($"SeaCircuit island: lap {SeaCircuitArea.LapLength:0} m, {n} samples, " +
                  $"deck +5.55 m, crossing samples {crossN}, bridge pillars {pillars}, " +
                  $"lagoon y {lagoonY:0.0}, deck y {seaY:0.0}");
    }

    // curved white beach around the bay inlet mouth east of the circuit:
    // a smooth arc of sand between the sea edge and the coast road,
    // sloping into the water (lan: 海的边缘 / 入海口 / 弧度的白色沙滩)
    void BuildInletBeach(Transform root, Material sandMat, Material wetSandMat) {
        // shoreline arc, Shenzhen-local: from the inlet's north shore,
        // around the mouth, down the coast road side to Binhai Ave
        var ctrl = new[] {
            new Vector2(1135,-880), new Vector2(1185,-960), new Vector2(1215,-1080),
            new Vector2(1225,-1230), new Vector2(1210,-1400), new Vector2(1180,-1580),
            new Vector2(1150,-1740),
        };
        var shore = new List<Vector2>();
        for (int i = 0; i + 1 < ctrl.Length; i++) {
            var p0 = ctrl[Mathf.Max(0, i - 1)]; var p1 = ctrl[i];
            var p2 = ctrl[i + 1]; var p3 = ctrl[Mathf.Min(ctrl.Length - 1, i + 2)];
            for (int k = 0; k < 10; k++) {
                float t = k / 10f, t2 = t * t, t3 = t2 * t;
                shore.Add(0.5f * ((2f * p1) + (-p0 + p2) * t +
                        (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                        (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
            }
        }
        shore.Add(ctrl[ctrl.Length - 1]);
        // profile across the beach, land side -> sea side (east = +side):
        // dry sand by the road, wet sand at the waterline, into the sea
        float[] off = { -16f, -6f, 2f, 12f };
        var v = new List<Vector3>(); var tri = new List<int>();
        var vw = new List<Vector3>(); var tw = new List<int>();
        for (int i = 0; i + 1 < shore.Count; i++) {
            for (int s = 0; s + 1 < off.Length; s++) {
                var vv = s < 2 ? v : vw; var tt = s < 2 ? tri : tw;
                int b = vv.Count;
                foreach (var k in new[] { i, i + 1 }) {
                    var d = shore[Mathf.Min(shore.Count - 1, k + 1)] -
                            shore[Mathf.Max(0, k - 1)];
                    var sd = new Vector2(d.y, -d.x).normalized;   // east, to sea
                    var w0 = world.ShenzhenToWorld.MultiplyPoint3x4(
                        new Vector3(shore[k].x, 0f, shore[k].y));
                    float sea = world.SeaLevel(new Vector2(w0.x, w0.z)) + 0.3f;
                    float[] ys = { sea + 1.1f, sea + 0.45f, sea + 0.05f, sea - 0.5f };
                    float taper = SeaSmooth(Mathf.Min(k, shore.Count - 1 - k) / 8f);
                    foreach (var e in new[] { s, s + 1 }) {
                        var lp = shore[k] + sd * (off[e] * Mathf.Lerp(0.25f, 1f, taper));
                        var w = world.ShenzhenToWorld.MultiplyPoint3x4(
                            new Vector3(lp.x, 0f, lp.y));
                        vv.Add(new Vector3(w.x, ys[e], w.z));
                    }
                }
                tt.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
        }
        MakeMesh(root, "inlet beach", v, tri, null, sandMat);
        MakeMesh(root, "inlet wet sand", vw, tw, null, wetSandMat);
    }

    // catch fencing along a centreline: posts every ~4 samples, vertical
    // wires between, horizontal rails; 2.6 m tall, merged, one draw call
    void BuildFence(Transform root, Vector3[] centre, Vector3[] side,
                    System.Func<int, float> offset, System.Func<int, bool> gap,
                    Material mat, string name, bool open = false) {
        int n = centre.Length;
        var v = new List<Vector3>(); var t = new List<int>();
        Vector3 At(int i, float y) =>
            centre[i] + side[i] * offset(i) + Vector3.up * y;
        int segs = open ? n - 1 : n;
        // horizontal rails
        foreach (float ry in new[] { 0.35f, 0.9f, 1.45f, 2.0f, 2.55f }) {
            for (int i = 0; i < segs; i++) {
                int j = (i + 1) % n;
                if (gap(i) || gap(j)) continue;
                int b = v.Count;
                v.Add(At(i, ry - 0.05f)); v.Add(At(i, ry + 0.05f));
                v.Add(At(j, ry - 0.05f)); v.Add(At(j, ry + 0.05f));
                t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
        }
        // vertical wires (3 per segment) and posts (every 4th sample)
        for (int i = 0; i < segs; i++) {
            int j = (i + 1) % n;
            if (gap(i) || gap(j)) continue;
            var tan = (centre[j] - centre[i]); tan.y = 0f;
            float len = tan.magnitude; if (len < 0.1f) continue;
            tan /= len;
            for (int k = 0; k < 3; k++) {
                float f = k / 3f;
                var baseP = Vector3.Lerp(At(i, 0f), At(j, 0f), f);
                float wdt = (i % 4 == 0 && k == 0) ? 0.12f : 0.035f;   // post / wire
                int b = v.Count;
                v.Add(baseP - tan * wdt + Vector3.up * 0.05f);
                v.Add(baseP + tan * wdt + Vector3.up * 0.05f);
                v.Add(baseP - tan * wdt + Vector3.up * 2.6f);
                v.Add(baseP + tan * wdt + Vector3.up * 2.6f);
                t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
        }
        MakeMesh(root, name, v, t, null, mat);
    }

    // spawn on the circuit main straight under the gantry, heading north
    // (welcome-page 海上春笋赛道 entry and reset while in that mode)
    void SpawnOnSeaCircuit() {
        BuildSeaCircuit();
        if (seaWorld == null) return;
        int i = SeaSpawnSample;
        x = seaWorld[i].x; z = seaWorld[i].y;
        var d = seaWorld[(i + 1) % seaWorld.Length] - seaWorld[(i + seaWorld.Length - 1) % seaWorld.Length];
        yaw = Mathf.Atan2(d.x, d.y);
        y = seaH[i] + 0.32f - PeakTrack.RoadLift;
        v = 0; steer = 0; grade = 0; flyAlt = 0; flyRate = 0; inGarage = false;
        state = State.Free; msg = "海上春笋赛道";
        Recentre(true);
        PlaceCar(0, true);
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

    // drivable surface: asphalt + large corner kerbs at full speed, plus
    // the Chunsun access ramp. Beach/embankment/lagoon are not surfaces:
    // the car falls to ground/water level there (no falling through world,
    // world ground + sea handling takes over below the causeway).
    bool SeaCircuitSurface(Vector2 p, float ys, out float h) {
        h = seaY + 0.32f;
        if (!seaBuilt || seaWorld == null) return false;
        if (rampWorld != null) {
            for (int i = 0; i + 1 < rampWorld.Length; i++) {
                var a = rampWorld[i]; var ab = rampWorld[i + 1] - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                if ((p - (a + ab * t)).sqrMagnitude < 5.2f * 5.2f) {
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
