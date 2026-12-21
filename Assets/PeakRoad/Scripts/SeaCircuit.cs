using System.Collections.Generic;
using UnityEngine;

// Sea circuit (lan 2026-12-20/21): Zhuhai International Circuit layout
// shape at 1:1 scale, code-generated, not Blender. Fine-tuned to lan's
// yellow sketch on his device screenshot (2026-12-21 22:48, "大概这样
// 可以吗 你懂不懂什么叫微调"): small adjustments only - from the fix29
// position shifted 60 m west / 80 m south and rotated 3 degrees, so the
// top tucks south of the stadium dome, the east main straight sits
// inside the coast road, the S-section runs through the middle and the
// bottom loop reaches west, all in the open land between the west road,
// Binhai Ave and the coast road. Measured from the centreline below
// (Catmull-Rom, 16 subdivisions): lap 4.285 km (real 4.319 km, 99.2%),
// main straight 900 m, footprint x 510..1267, z -1795..-475 in
// Shenzhen-local metres. Offline vs game_data: road-crossing samples
// 4 (fix29: 17, fix25: 64), buildings suppressed 3, the 246 m tower
// east of Chunsun (footprint x 748..794, z -780..-734) explicitly
// protected, ~90 m clear of the centreline.
// Raised +5 m on a BRIDGE deck built to the ROAD BRIDGE standard
// (lan 2026-12-22, device screenshot under the circuit with a road
// bridge behind: "两个桥一样吗 边缘会掉落 柱子也能过 跟桥一样的
// 建造标准 当然柱子可以少一点"): concrete parapet with the road
// bridges' exact profile (sloped foot, 0.85 m face, outer face down
// to the -1.1 m soffit), steel railing on top (Rails.Railing), CC0
// concrete PBR material, twin 1.6 m square piers at longer spans
// registered in CorridorWorld's pier collision (solid, like road
// piers). The parapet is a solid wall (SeaContain): the car cannot
// fall off the edge. NO infield landscaping (lan: 内场没有草地
// 赛道就是赛道), white-sand texture beach on the sea/inlet edge.
// Trees on the track are moved aside, not deleted. Layout only, no
// ZIC name/branding. Not part of OSM network.
public static class SeaCircuitArea {
    // control points, Shenzhen-local metres (x east, z north): fine-tuned
    // to lan's yellow sketch (-60 W / -80 S / -3 deg from fix29)
    public static readonly Vector2[] ControlPts = {
        new Vector2(1220,-1534), new Vector2(1236,-1234), new Vector2(1251,-934), new Vector2(1267,-635),   // main straight 900 m
        new Vector2(1243,-518), new Vector2(1130,-477), new Vector2(989,-490), new Vector2(865,-574),    // T1/T2 south of stadium
        new Vector2(906,-741), new Vector2(959,-784), new Vector2(986,-830), new Vector2(919,-872),
        new Vector2(804,-876), new Vector2(882,-1010), new Vector2(1086,-1131), new Vector2(1111,-1318), // esses + infield
        new Vector2(924,-1458), new Vector2(673,-1375), new Vector2(534,-1533), new Vector2(517,-1672),  // back straight + SW hairpin
        new Vector2(612,-1757), new Vector2(821,-1785), new Vector2(1016,-1788), new Vector2(1137,-1689),
        new Vector2(1191,-1612),   // final corners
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
        if (p.x < 380f || p.x > 1400f || p.y < -1950f || p.y > -330f) return 9999f;
        var c = Centreline; float best = float.MaxValue;
        for (int i = 0; i < c.Length; i++) {
            var a = c[i]; var ab = c[(i + 1) % c.Length] - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float d = (a + ab * t - p).sqrMagnitude;
            if (d < best) best = d;
        }
        return Mathf.Sqrt(best);
    }
    // nearest centreline point + the right-hand side direction there
    public static float Nearest(Vector2 p, out Vector2 closest, out Vector2 side) {
        closest = p; side = Vector2.right;
        if (p.x < 380f || p.x > 1400f || p.y < -1950f || p.y > -330f) return 9999f;
        var c = Centreline; float best = float.MaxValue;
        for (int i = 0; i < c.Length; i++) {
            var a = c[i]; var ab = c[(i + 1) % c.Length] - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            var q = a + ab * t; float d = (q - p).sqrMagnitude;
            if (d < best) {
                best = d; closest = q;
                var dir = ab.normalized; side = new Vector2(dir.y, -dir.x);   // right of travel
            }
        }
        return Mathf.Sqrt(best);
    }
    // a tree on the track moves aside (lan: 赛道有树就移到旁边), never
    // deleted: pushed perpendicular to just outside the guardrail
    // (deck edge ~13 m from the centreline at the widest kerb)
    public static bool MovedAside(Vector2 p, float clearance, out Vector2 moved) {
        moved = p;
        float d = Nearest(p, out var q, out var side);
        if (d >= clearance) return false;
        float sgn = Vector2.Dot(p - q, side) >= 0f ? 1f : -1f;
        moved = q + side * (sgn * (clearance + 3f));
        return true;
    }
    // inside the circuit loop
    public static bool Inside(Vector2 p) {
        if (p.x < 470f || p.x > 1330f || p.y < -1860f || p.y > -400f) return false;
        var c = Centreline; bool inside = false;
        for (int i = 0; i < c.Length; i++) {
            var a = c[i]; var b = c[(i + 1) % c.Length];
            if ((a.y > p.y) != (b.y > p.y) &&
                p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
        }
        return inside;
    }
    public const float BuildingMargin = 25f;
    // building footprint (flat [x,z,...]) within BuildingMargin of the
    // centreline: suppressed so the raised
    // bridge circuit fits (lan: 把建筑去掉). The tower east of Chunsun
    // is explicitly protected (lan: 不要动我这栋楼).
    public static bool BuildingSuppressed(IList<float> p) {
        if (p == null || p.Count < 6) return false;
        float mnx = float.MaxValue, mnz = float.MaxValue, mxx = -mnx, mxz = -mnz;
        var centroid = Vector2.zero; int cnt = 0;
        for (int i = 0; i + 1 < p.Count; i += 2) {
            mnx = Mathf.Min(mnx, p[i]); mxx = Mathf.Max(mxx, p[i]);
            mnz = Mathf.Min(mnz, p[i + 1]); mxz = Mathf.Max(mxz, p[i + 1]);
            centroid += new Vector2(p[i], p[i + 1]); cnt++;
        }
        if (mxx < 380f || mnx > 1400f || mxz < -1950f || mnz > -330f) return false;
        if (cnt > 0) {
            var c0 = centroid / cnt;
            // protected: the 246 m tower immediately east of Chunsun
            if (c0.x > 735f && c0.x < 810f && c0.y > -795f && c0.y < -720f) return false;
        }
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
    // road east of Chunsun tower (680,-798) at (806,-777), clear east of
    // the protected 246 m tower (748..794, -780..-734; ~21 m clearance),
    // sweeps north-east and merges westbound into the T1 section at
    // control point (1130,-477) = centreline sample 80.
    static readonly Vector2[] SeaRampCtrl = {
        new Vector2(806,-777), new Vector2(880,-690), new Vector2(990,-585),
        new Vector2(1075,-510), new Vector2(1130,-477),
    };
    const int SeaRampMerge = 80;      // centreline sample the ramp merges at
    const int SeaSpawnSample = 37;    // main straight start gantry (1257,-834)
    Vector2[] seaWorld; float seaY; float[] seaH; float[] seaKerb; float[] seaHalf;
    Vector2[] rampWorld; float[] rampH;
    // placed circuit/ramp piers (centre, half size, foot, top) for the probe
    readonly List<(Vector2 c, float hs, float foot, float top)> seaPiers =
        new List<(Vector2, float, float, float)>();
    int seaRailSections;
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
        // road crossings: a baked road surface under the sample. The bridge
        // deck spans over them; piers are shifted off the carriageway
        // below (finished ends, no step, no wall across the road)
        var cross = new bool[n];
        for (int i = 0; i < n; i++) {
            var hit = world.Query(seaWorld[i], groundYs[i] + 1f, false, 4f);
            if (hit.ok && !hit.structure) cross[i] = true;
        }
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
            // stay a bridge over the original ground, never buried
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
        var railMat = Flat(new Color(0.66f, 0.67f, 0.69f), 0.6f, 0.9f);   // gantry steel
        // same concrete as the road bridges (CorridorWorld.LoadRoads):
        // CC0 concrete PBR, textured upright on vertical faces
        var concreteMat = Urp.PbrSurface("concrete", new Color(1.25f, 1.25f, 1.2f),
                                         2.5f, 0.05f, 0.35f, 1f, false);
        if (concreteMat.HasProperty("_Walls")) concreteMat.SetFloat("_Walls", 1f);
        if (concreteMat.HasProperty("_Cull")) concreteMat.SetFloat("_Cull", 0f);
        // white beach TEXTURE (lan: 我的白色沙滩贴图呢): procedural white
        // sand, Resources/white_sand_tex, tiled by world-metre UVs
        var sandTex = Resources.Load<Texture2D>("white_sand_tex");
        if (sandTex != null) { sandTex.wrapMode = TextureWrapMode.Repeat; }
        var sandMat = Flat(Color.white, 0.12f);
        if (sandTex != null) { sandMat.SetTexture("_BaseMap", sandTex); sandMat.mainTexture = sandTex; }
        var wetSandMat = Flat(new Color(0.86f, 0.82f, 0.72f), 0.25f);
        if (sandTex != null) { wetSandMat.SetTexture("_BaseMap", sandTex); wetSandMat.mainTexture = sandTex; }

        // asphalt (carriageway = asphalt + kerbs; the parapet stands at
        // its edge, exactly as on a road bridge)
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

        // BRIDGE to the road-bridge standard (lan 2026-12-22: 两个桥
        // 一样吗 跟桥一样的建造标准): concrete parapet with the exact
        // CorridorWorld profile - foot +0.02 m, slope to +0.17 at 0.25 m,
        // face +0.22 at the 0.85 m top, outer +0.47, outer face down to
        // the soffit at deck -1.1 m - steel railing on top, twin square
        // piers. What differed before: a 3 m concrete apron with the
        // W-beam set 2.6 m beyond the kerb (a band the car could enter
        // and then fall from), flat grey fascia 1.07 m deep, crossbeams
        // road bridges do not have, piers every ~48 m with no collision.
        bool RampMouth(int i) {
            int d = Mathf.Min(Mathf.Abs(i - SeaRampMerge), n - Mathf.Abs(i - SeaRampMerge));
            return d <= 3;
        }
        float Edge(int i) => seaHalf[i] + seaKerb[i];   // carriageway edge
        // parapet profile strips (offset beyond edge, height above deck)
        var prof = new[] {
            (0f, 0.01f, 0.02f, 0.01f), (0.02f, 0f, 0.17f, 0.25f),
            (0.17f, 0.25f, 0.22f, 0.85f), (0.22f, 0.85f, 0.47f, 0.85f),
            (0.47f, -1.1f, 0.47f, 0.85f),
        };
        foreach (var sgn in new[] { -1f, 1f }) {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                if (sgn < 0 && (RampMouth(i) || RampMouth(j))) continue;   // merge opening
                foreach (var (o0, y0, o1, y1) in prof) {
                    int b0 = v.Count;
                    v.Add(centre[i] + side[i] * (sgn * (Edge(i) + o0)) + Vector3.up * y0);
                    v.Add(centre[i] + side[i] * (sgn * (Edge(i) + o1)) + Vector3.up * y1);
                    v.Add(centre[j] + side[j] * (sgn * (Edge(j) + o0)) + Vector3.up * y0);
                    v.Add(centre[j] + side[j] * (sgn * (Edge(j) + o1)) + Vector3.up * y1);
                    t.AddRange(new[] { b0, b0 + 2, b0 + 1, b0 + 1, b0 + 2, b0 + 3 });
                }
            }
            MakeMesh(root, sgn < 0 ? "bridge parapet L" : "bridge parapet R", v, t, null, concreteMat);
        }
        Ribbon(root, "bridge soffit", centre, side,
               i => -(Edge(i) + 0.47f), i => Edge(i) + 0.47f, -1.1f, concreteMat);
        // steel railing on the parapet top, as on road bridges
        // (Rails.Railing at edge +0.345 m, deck +0.85 m; line with the
        // carriageway on its right)
        seaRailSections = 0;
        if (world.Rails != null) {
            foreach (var sgn in new[] { -1f, 1f }) {
                var line = new List<Vector3>();
                void FlushLine() {
                    if (line.Count >= 2) {
                        if (sgn > 0) line.Reverse();
                        seaRailSections += world.Rails.AddLine(line, Rails.Railing, 0f);
                    }
                    line.Clear();
                }
                for (int i = 0; i <= n; i++) {
                    int k = i % n;
                    if (sgn < 0 && RampMouth(k)) { FlushLine(); continue; }
                    var pt = centre[k] + side[k] * (sgn * (Edge(k) + 0.345f)) + Vector3.up * 0.85f;
                    line.Add(world.transform.InverseTransformPoint(pt));
                }
                FlushLine();
            }
        }
        // piers: road bridges put twin 1.6 m square piers every ~40 m at
        // +/- half*0.5 (single 1.8 m centre pier on narrow decks), top at
        // deck -1.1 m, foot 1 m into the ground, shifted off carriageways
        // below. Lan: 柱子可以少一点 - spans here ~64 m (every 6 samples).
        // Every pier is registered in CorridorWorld.AddPier, the same
        // collision as road piers: solid, cannot be driven through.
        int pillars = 0;
        for (int i = 0; i < n; i += 6) {
            int at = -1;
            for (int shift = 0; shift <= 3 && at < 0; shift++)
                foreach (int cand0 in new[] { i + shift, i - shift }) {
                    int cand = ((cand0 % n) + n) % n;
                    bool clear = true;
                    foreach (var sgn in new[] { -1f, 1f }) {
                        var pp = centre[cand] + side[cand] * (sgn * Edge(cand) * 0.5f);
                        var hit = world.Query(new Vector2(pp.x, pp.z),
                                              world.Ground(new Vector2(pp.x, pp.z)) + 1f, false, 4f);
                        if (hit.ok && !hit.structure) clear = false;
                    }
                    if (clear) { at = cand; break; }
                }
            if (at < 0) continue;
            float top = centre[at].y - 1.1f, foot = groundYs[at] - 1f;
            if (top - groundYs[at] + 1f < 3f) continue;   // road rule: only well above ground
            var tang = (seaWorld[(at + 1) % n] - seaWorld[(at + n - 1) % n]).normalized;
            float yawDeg = Mathf.Atan2(tang.x, tang.y) * Mathf.Rad2Deg;
            foreach (var sgn in new[] { -1f, 1f }) {
                var pp = centre[at] + side[at] * (sgn * Edge(at) * 0.5f);
                var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
                post.name = "bridge pier"; post.transform.SetParent(root, false);
                post.transform.localPosition = new Vector3(pp.x, (top + foot) * 0.5f, pp.z);
                post.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
                post.transform.localScale = new Vector3(1.6f, top - foot, 1.6f);
                post.GetComponent<MeshRenderer>().sharedMaterial = concreteMat;
                Object.Destroy(post.GetComponent<Collider>());
                world.AddPier(new Vector2(pp.x, pp.z), 0.8f, tang, foot, top);
                seaPiers.Add((new Vector2(pp.x, pp.z), 0.8f, foot, top));
                pillars++;
            }
        }

        BuildInletBeach(root, sandMat, wetSandMat);

        // access ramp: same road-bridge construction - parapet profile
        // at the carriageway edge, railing on top at half +0.345 m,
        // soffit at deck -1.1 m, square piers (twin 1.6 m where the
        // deck half exceeds 6 m, else single 1.8 m centre pier, as
        // CorridorWorld places them), solid pier collision, longer
        // ~64 m spans (lan: 柱子可以少一点)
        {
            int m = rampWorld.Length;
            var rc = new Vector3[m]; var rs = new Vector3[m];
            for (int i = 0; i < m; i++) {
                rc[i] = new Vector3(rampWorld[i].x, rampH[i] + 0.32f, rampWorld[i].y);
                var d = rampWorld[Mathf.Min(m - 1, i + 1)] - rampWorld[Mathf.Max(0, i - 1)];
                rs[i] = new Vector3(d.y, 0f, -d.x).normalized;
            }
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i + 1 < m; i++) {
                int b0 = v.Count;
                v.Add(rc[i] - rs[i] * SeaRampHalf(i, m)); v.Add(rc[i] + rs[i] * SeaRampHalf(i, m));
                v.Add(rc[i + 1] - rs[i + 1] * SeaRampHalf(i + 1, m));
                v.Add(rc[i + 1] + rs[i + 1] * SeaRampHalf(i + 1, m));
                t.AddRange(new[] { b0, b0 + 2, b0 + 1, b0 + 1, b0 + 2, b0 + 3 });
            }
            MakeMesh(root, "access ramp", v, t, null, asphaltMat);
            // soffit
            var sv = new List<Vector3>(); var st = new List<int>();
            for (int i = 0; i + 1 < m; i++) {
                int b0 = sv.Count;
                sv.Add(rc[i] - rs[i] * (SeaRampHalf(i, m) + 0.47f) - Vector3.up * 1.1f);
                sv.Add(rc[i] + rs[i] * (SeaRampHalf(i, m) + 0.47f) - Vector3.up * 1.1f);
                sv.Add(rc[i + 1] - rs[i + 1] * (SeaRampHalf(i + 1, m) + 0.47f) - Vector3.up * 1.1f);
                sv.Add(rc[i + 1] + rs[i + 1] * (SeaRampHalf(i + 1, m) + 0.47f) - Vector3.up * 1.1f);
                st.AddRange(new[] { b0, b0 + 2, b0 + 1, b0 + 1, b0 + 2, b0 + 3 });
            }
            MakeMesh(root, "ramp bridge soffit", sv, st, null, concreteMat);
            foreach (var sgn in new[] { -1f, 1f }) {
                var ev = new List<Vector3>(); var et = new List<int>();
                for (int i = 0; i + 1 < m; i++) {
                    foreach (var (o0, y0, o1, y1) in prof) {
                        int b0 = ev.Count;
                        ev.Add(rc[i] + rs[i] * (sgn * (SeaRampHalf(i, m) + o0)) + Vector3.up * y0);
                        ev.Add(rc[i] + rs[i] * (sgn * (SeaRampHalf(i, m) + o1)) + Vector3.up * y1);
                        ev.Add(rc[i + 1] + rs[i + 1] * (sgn * (SeaRampHalf(i + 1, m) + o0)) + Vector3.up * y0);
                        ev.Add(rc[i + 1] + rs[i + 1] * (sgn * (SeaRampHalf(i + 1, m) + o1)) + Vector3.up * y1);
                        et.AddRange(new[] { b0, b0 + 2, b0 + 1, b0 + 1, b0 + 2, b0 + 3 });
                    }
                }
                MakeMesh(root, sgn < 0 ? "ramp bridge parapet L" : "ramp bridge parapet R",
                         ev, et, null, concreteMat);
                if (world.Rails != null) {
                    var line = new List<Vector3>();
                    for (int i = 0; i < m; i++) {
                        var pt = rc[i] + rs[i] * (sgn * (SeaRampHalf(i, m) + 0.345f)) + Vector3.up * 0.85f;
                        line.Add(world.transform.InverseTransformPoint(pt));
                    }
                    if (sgn > 0) line.Reverse();   // carriageway on the right
                    seaRailSections += world.Rails.AddLine(line, Rails.Railing, 0f);
                }
            }
            for (int i = 6; i < m - 4; i += 7) {
                int at = -1;
                for (int shift = 0; shift <= 2 && at < 0; shift++)
                    foreach (int cand in new[] { i + shift, i - shift }) {
                        if (cand < 2 || cand >= m - 2) continue;
                        var hit = world.Query(rampWorld[cand],
                                              world.Ground(rampWorld[cand]) + 1f, false, 4f);
                        if (!hit.ok || hit.structure) { at = cand; break; }
                    }
                if (at < 0) continue;
                float top = rc[at].y - 1.1f;
                float g = world.Ground(rampWorld[at]);
                if (top - g + 1f < 3f) continue;
                float foot = g - 1f, hp = SeaRampHalf(at, m);
                var tang = (rampWorld[Mathf.Min(m - 1, at + 1)] -
                            rampWorld[Mathf.Max(0, at - 1)]).normalized;
                float yawDeg = Mathf.Atan2(tang.x, tang.y) * Mathf.Rad2Deg;
                var lats = hp > 6f ? new[] { -hp * 0.5f, hp * 0.5f } : new[] { 0f };
                float size = hp > 6f ? 1.6f : 1.8f;
                foreach (float lat in lats) {
                    var pp = rc[at] + rs[at] * lat;
                    var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    post.name = "ramp pier"; post.transform.SetParent(root, false);
                    post.transform.localPosition = new Vector3(pp.x, (top + foot) * 0.5f, pp.z);
                    post.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
                    post.transform.localScale = new Vector3(size, top - foot, size);
                    post.GetComponent<MeshRenderer>().sharedMaterial = concreteMat;
                    Object.Destroy(post.GetComponent<Collider>());
                    world.AddPier(new Vector2(pp.x, pp.z), size * 0.5f, tang, foot, top);
                    seaPiers.Add((new Vector2(pp.x, pp.z), size * 0.5f, foot, top));
                    pillars++;
                }
            }
        }

        // circuit surface markings (lan: 标线路面是赛道): white edge
        // lines, checkered start/finish line and starting grid slots -
        // racetrack markings, no ordinary road lane markings. Structure,
        // bridge and guardrails are the road system; surface is circuit.
        var lineMat = Flat(new Color(0.92f, 0.92f, 0.92f), 0.3f);
        foreach (var sgn in new[] { -1f, 1f })
            Ribbon(root, sgn < 0 ? "edge line L" : "edge line R", centre, side,
                   i => sgn * (seaHalf[i] - 0.45f), i => sgn * (seaHalf[i] - 0.15f),
                   0.02f, lineMat);
        {
            int i0 = SeaSpawnSample;
            var tang = (centre[(i0 + 1) % n] - centre[(i0 + n - 1) % n]).normalized;
            // checkered start/finish band across the asphalt
            var bv = new List<Vector3>(); var bt = new List<int>();
            var wv = new List<Vector3>(); var wt = new List<int>();
            int cols = 14, rows = 2;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++) {
                    var v = (r + c) % 2 == 0 ? wv : bv;
                    var t = (r + c) % 2 == 0 ? wt : bt;
                    float lat0 = -seaHalf[i0] + 2f * seaHalf[i0] * c / cols;
                    float lat1 = -seaHalf[i0] + 2f * seaHalf[i0] * (c + 1) / cols;
                    int b = v.Count;
                    v.Add(centre[i0] + side[i0] * lat0 + tang * (r * 0.9f) + Vector3.up * 0.03f);
                    v.Add(centre[i0] + side[i0] * lat1 + tang * (r * 0.9f) + Vector3.up * 0.03f);
                    v.Add(centre[i0] + side[i0] * lat0 + tang * ((r + 1) * 0.9f) + Vector3.up * 0.03f);
                    v.Add(centre[i0] + side[i0] * lat1 + tang * ((r + 1) * 0.9f) + Vector3.up * 0.03f);
                    t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
                }
            MakeMesh(root, "start finish white", wv, wt, null, lineMat);
            MakeMesh(root, "start finish black", bv, bt, null,
                     Flat(new Color(0.05f, 0.05f, 0.05f), 0.3f));
            // starting grid slots behind the line, staggered two columns
            var gv = new List<Vector3>(); var gt = new List<int>();
            void GridBar(Vector3 c, Vector3 along, Vector3 across, float len, float wid) {
                int b = gv.Count;
                gv.Add(c - along * len * 0.5f - across * wid * 0.5f);
                gv.Add(c - along * len * 0.5f + across * wid * 0.5f);
                gv.Add(c + along * len * 0.5f - across * wid * 0.5f);
                gv.Add(c + along * len * 0.5f + across * wid * 0.5f);
                gt.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            for (int slot = 0; slot < 10; slot++) {
                int row = slot / 2;
                float lat = (slot % 2 == 0 ? -1f : 1f) * 3.2f;
                float back = 12f + row * 11f + (slot % 2) * 5.5f;
                int si = ((i0 - Mathf.RoundToInt(back / 10.7f)) % n + n) % n;
                var c = centre[si] + side[si] * lat + Vector3.up * 0.03f;
                var tg = (centre[(si + 1) % n] - centre[(si + n - 1) % n]).normalized;
                GridBar(c + tg * 2.6f, side[si], tg, 3.4f, 0.35f);          // front bar
                GridBar(c - side[si] * 1.7f, tg, side[si], 5.6f, 0.3f);     // side bars
                GridBar(c + side[si] * 1.7f, tg, side[si], 5.6f, 0.3f);
            }
            MakeMesh(root, "starting grid", gv, gt, null, lineMat);
        }

        // start gantry on the main straight (local 1257,-834)
        var gw = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(1257f, 0f, -834f));
        var gBase = new Vector3(gw.x, seaH[SeaSpawnSample] + 0.32f, gw.z);
        var gSide = side[SeaSpawnSample];
        foreach (var sgn in new[] { -1f, 1f }) {
            var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
            post.transform.SetParent(root, false);
            post.transform.localPosition = gBase + gSide * (sgn * (seaHalf[SeaSpawnSample] + seaKerb[SeaSpawnSample] + 0.25f)) + Vector3.up * 4f;
            post.transform.localScale = new Vector3(0.6f, 8f, 0.6f);
            post.GetComponent<MeshRenderer>().sharedMaterial = railMat;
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
        Debug.Log($"SeaCircuit road-bridge standard: lap {SeaCircuitArea.LapLength:0} m, {n} samples, " +
                  $"deck +5.55 m, parapet 0.85 m + railing at edge+0.345, crossing samples {crossN}, " +
                  $"solid piers {pillars} at ~64 m spans, railing sections {seaRailSections}, deck y {seaY:0.0}");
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
        var v = new List<Vector3>(); var tri = new List<int>(); var uv = new List<Vector2>();
        var vw = new List<Vector3>(); var tw = new List<int>(); var uvw = new List<Vector2>();
        for (int i = 0; i + 1 < shore.Count; i++) {
            for (int s = 0; s + 1 < off.Length; s++) {
                var vv = s < 2 ? v : vw; var tt = s < 2 ? tri : tw;
                var uu = s < 2 ? uv : uvw;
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
                        uu.Add(new Vector2(lp.x / 6f, lp.y / 6f));   // sand texture tiling
                    }
                }
                tt.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
        }
        MakeMeshUV(root, "inlet white beach", v, tri, uv, sandMat);
        MakeMeshUV(root, "inlet wet sand", vw, tw, uvw, wetSandMat);
    }

    // smoke probe: lap, parapet railing sections, containment clamp
    // (straight, corner, ramp merge: one fast step beyond the parapet
    // must clamp back inside), solid pier collision underneath
    public string ProbeSeaCircuit(out bool ok) {
        BuildSeaCircuit();
        ok = seaBuilt && seaWorld != null && seaPiers.Count > 0;
        int contained = 0, tries = 0;
        foreach (int i in new[] { SeaSpawnSample, 100, 200, 300, SeaRampMerge - 12, SeaRampMerge + 12 }) {
            int j = (i + 1) % seaWorld.Length;
            var tang = (seaWorld[j] - seaWorld[i]).normalized;
            var side = new Vector2(tang.y, -tang.x);
            float ys = seaH[i] + 0.32f;
            foreach (float sgn in new[] { -1f, 1f }) {
                tries++;
                var p0 = seaWorld[i];
                var np = p0 + side * (sgn * (seaHalf[i] + seaKerb[i] + 12f));
                SeaContain(p0, ref np, ys, 1.14f, out _, out _);
                if (!SeaOutside(np, ys, 1.14f, out _, out _, out _)) contained++;
            }
        }
        // ramp deck containment, mid-ramp both sides
        if (rampWorld != null && rampWorld.Length > 20) {
            int i = rampWorld.Length / 2;
            var tang = (rampWorld[i + 1] - rampWorld[i]).normalized;
            var side = new Vector2(tang.y, -tang.x);
            foreach (float sgn in new[] { -1f, 1f }) {
                tries++;
                var p0 = rampWorld[i];
                var np = p0 + side * (sgn * 16f);
                SeaContain(p0, ref np, rampH[i] + 0.32f, 1.14f, out _, out _);
                if (!SeaOutside(np, rampH[i] + 0.32f, 1.14f, out _, out _, out _)) contained++;
            }
        }
        // solid pier: a car centre placed inside a pier footprint at
        // ground height must be pushed out by CollidePiers
        bool pierSolid = false;
        if (seaPiers.Count > 0) {
            var pr = seaPiers[seaPiers.Count / 2];
            var c = pr.c;
            float y = Mathf.Min(pr.top - 1f, pr.foot + 2f);
            var n = world.CollidePiers(ref c, y, 1.05f);
            pierSolid = n != Vector2.zero && Vector2.Distance(c, pr.c) > pr.hs;
        }
        ok &= contained == tries && pierSolid && seaRailSections > 0;
        return $"sea circuit lap {SeaCircuitArea.LapLength:0} m contained {contained}/{tries} " +
               $"parapetRailingSections={seaRailSections} solidPiers={seaPiers.Count} pierSolid={pierSolid} " +
               $"treesMovedAside={seaTreesMoved}";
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

    static void MakeMeshUV(Transform parent, string name, List<Vector3> v,
                           List<int> t, List<Vector2> uv, Material mat) {
        if (v.Count == 0 || t.Count == 0) return;
        var go = new GameObject(name); go.transform.SetParent(parent, false);
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.SetUVs(0, uv);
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

    static float SeaRampHalf(int i, int m) => Mathf.Lerp(4.5f, 6.5f,
        SeaSmooth(((float)i / (m - 1) - 0.8f) / 0.2f));

    // Signed distance outside the bridge decks (circuit + access ramp
    // as one union) at car height ys: > 0 means beyond the parapet
    // line (carriageway edge +0.1 m slope allowance - radius). The
    // ramp mouth/entry are inside the union, so they stay open.
    // Height-gated: under the bridge or well above the deck is not
    // "outside", it is not on the bridge at all.
    bool SeaOutside(Vector2 q, float ys, float radius,
                    out float deckH, out Vector2 inward, out Vector2 dir) {
        deckH = 0f; inward = Vector2.zero; dir = Vector2.zero;
        if (!seaBuilt || seaWorld == null) return false;
        float best = float.MaxValue; bool anyDeck = false;
        // circuit deck
        {
            float bestD = float.MaxValue; int bi = -1; float bt = 0f;
            for (int i = 0; i < seaWorld.Length; i++) {
                var a = seaWorld[i]; var ab = seaWorld[(i + 1) % seaWorld.Length] - a;
                float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                float d = (q - (a + ab * t)).sqrMagnitude;
                if (d < bestD) { bestD = d; bi = i; bt = t; }
            }
            int bj = (bi + 1) % seaWorld.Length;
            var qa = seaWorld[bi]; var qab = seaWorld[bj] - qa;
            var qq = qa + qab * bt;
            float dh = Mathf.Lerp(seaH[bi], seaH[bj], bt) + 0.32f;
            if (Mathf.Abs(ys - dh) < 3f) {
                anyDeck = true;
                var tang = qab.normalized;
                var side = new Vector2(tang.y, -tang.x);
                float lat = Vector2.Dot(q - qq, side);
                float lim = Mathf.Lerp(seaHalf[bi] + seaKerb[bi],
                                       seaHalf[bj] + seaKerb[bj], bt) + 0.1f - radius;
                float outD = Mathf.Abs(lat) - lim;
                if (outD < best) {
                    best = outD; deckH = dh;
                    inward = side * -Mathf.Sign(lat == 0f ? 1f : lat); dir = tang;
                }
            }
        }
        // access ramp deck (open at the road entry end)
        if (rampWorld != null && rampWorld.Length > 8) {
            float bestD = float.MaxValue; int bi = -1; float bt = 0f;
            for (int i = 0; i + 1 < rampWorld.Length; i++) {
                var a = rampWorld[i]; var ab = rampWorld[i + 1] - a;
                float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                float d = (q - (a + ab * t)).sqrMagnitude;
                if (d < bestD) { bestD = d; bi = i; bt = t; }
            }
            var qa = rampWorld[bi]; var qab = rampWorld[bi + 1] - qa;
            var qq = qa + qab * bt;
            float dh = Mathf.Lerp(rampH[bi], rampH[bi + 1], bt) + 0.32f;
            if (Mathf.Abs(ys - dh) < 3f) {
                anyDeck = true;
                var tang = qab.normalized;
                var side = new Vector2(tang.y, -tang.x);
                float lat = Vector2.Dot(q - qq, side);
                float lim = Mathf.Lerp(SeaRampHalf(bi, rampWorld.Length),
                                       SeaRampHalf(bi + 1, rampWorld.Length), bt) + 0.1f - radius;
                float outD = Mathf.Abs(lat) - lim;
                // before the entry end the ramp is open to the road
                if (bi == 0 && Vector2.Dot(q - qa, tang) < 0f) outD = Mathf.Min(outD, -1f);
                if (outD < best) {
                    best = outD; deckH = dh;
                    inward = side * -Mathf.Sign(lat == 0f ? 1f : lat); dir = tang;
                }
            }
        }
        return anyDeck && best > 0f;
    }

    // at deck height on/near the bridge (for the guardrail gate)
    public bool SeaOnDeck(Vector2 p, float ys, float margin) =>
        seaBuilt && seaWorld != null &&
        (SeaCircuitSurface(p, ys, out _) || SeaNearDeckHeight(p, ys, margin));

    bool SeaNearDeckHeight(Vector2 p, float ys, float margin) {
        float bestD = float.MaxValue, bestH = 0f, bestLim = 0f;
        for (int i = 0; i < seaWorld.Length; i++) {
            var a = seaWorld[i]; var ab = seaWorld[(i + 1) % seaWorld.Length] - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float d = (p - (a + ab * t)).magnitude;
            if (d < bestD) {
                bestD = d;
                bestH = Mathf.Lerp(seaH[i], seaH[(i + 1) % seaWorld.Length], t) + 0.32f;
                bestLim = Mathf.Lerp(seaHalf[i] + seaKerb[i],
                    seaHalf[(i + 1) % seaWorld.Length] + seaKerb[(i + 1) % seaWorld.Length], t);
            }
        }
        return bestD < bestLim + margin && Mathf.Abs(ys - bestH) < 3f;
    }

    // Bridge parapet containment (read/DEVELOPMENT.md: 桥上的护墙
    // 不能撞开（防止掉下桥）): the parapet is a solid wall like a road
    // bridge's, never breakable like an expressway W-beam. A car that
    // was on the deck cannot cross the parapet line at any speed or
    // frame step - the step is clamped back to the wall. Only the
    // ramp merge/entry (inside the deck union) stay open.
    public bool SeaContain(Vector2 p, ref Vector2 np, float ys, float radius,
                           out Vector2 inward, out Vector2 dir) {
        inward = Vector2.zero; dir = Vector2.zero;
        if (!seaBuilt || seaWorld == null) return false;
        if (!SeaOutside(np, ys, radius, out _, out inward, out dir)) return false;
        // only contain a car that was on the deck (not one at ground
        // level beside/under the bridge): p inside, or just at the wall
        if (SeaOutside(p, ys, radius, out _, out _, out _) &&
            !SeaNearDeckHeight(p, ys, radius + 1.5f)) return false;
        // clamp the step to the parapet line (binary search on the
        // outside measure along p -> np)
        float lo = 0f, hi = 1f;
        for (int k = 0; k < 14; k++) {
            float mid = (lo + hi) * 0.5f;
            if (SeaOutside(Vector2.Lerp(p, np, mid), ys, radius, out _, out _, out _)) hi = mid;
            else lo = mid;
        }
        np = Vector2.Lerp(p, np, lo);
        SeaOutside(np + (np - p).normalized * 0.05f, ys, radius,
                   out _, out inward, out dir);
        return true;
    }

    // drivable surface: asphalt + large corner kerbs at full speed, plus
    // the Chunsun access ramp. Beach/original infield ground are not surfaces:
    // the car falls to ground/water level there (no falling through world,
    // world ground + sea handling takes over below the bridge).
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
