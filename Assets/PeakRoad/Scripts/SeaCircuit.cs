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
// Raised +5 m on a BRIDGE deck (concrete slab + piers, no grass
// embankment), NO infield landscaping (lan: 内场没有草地 赛道就是
// 赛道), white-sand texture beach on the sea/inlet edge. Guardrails
// are literally the road guardrails (lan: 就是路的护栏): the circuit
// edges are registered in the game's Rails system (WBeamSolid - same
// instanced W-beam geometry, posts, reflectors, material and scrape
// collision as road guardrails, solid because it is a bridge deck:
// the car cannot fall off). Trees on the track are moved aside, not
// deleted. Layout only, no ZIC name/branding. Not part of OSM network.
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
        var concreteMat = Flat(new Color(0.42f, 0.43f, 0.44f), 0.2f);
        // white beach TEXTURE (lan: 我的白色沙滩贴图呢): procedural white
        // sand, Resources/white_sand_tex, tiled by world-metre UVs
        var sandTex = Resources.Load<Texture2D>("white_sand_tex");
        if (sandTex != null) { sandTex.wrapMode = TextureWrapMode.Repeat; }
        var sandMat = Flat(Color.white, 0.12f);
        if (sandTex != null) { sandMat.SetTexture("_BaseMap", sandTex); sandMat.mainTexture = sandTex; }
        var wetSandMat = Flat(new Color(0.86f, 0.82f, 0.72f), 0.25f);
        if (sandTex != null) { wetSandMat.SetTexture("_BaseMap", sandTex); wetSandMat.mainTexture = sandTex; }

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

        // BRIDGE base (lan: 赛道的底座就是桥 不要那个草坪): concrete
        // deck slab fascia + soffit the whole lap, twin piers every ~48 m
        // shifted off any carriageway below, like the game's elevated
        // roads. No grass embankment anywhere.
        bool RampMouth(int i) {
            int d = Mathf.Min(Mathf.Abs(i - SeaRampMerge), n - Mathf.Abs(i - SeaRampMerge));
            return d <= 5;
        }
        foreach (var sgn in new[] { -1f, 1f }) {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                float oi = sgn * (seaHalf[i] + seaKerb[i] + 3f);
                float oj = sgn * (seaHalf[j] + seaKerb[j] + 3f);
                int b = v.Count;
                v.Add(centre[i] + side[i] * oi - Vector3.up * 0.18f);
                v.Add(centre[i] + side[i] * oi - Vector3.up * 1.25f);
                v.Add(centre[j] + side[j] * oj - Vector3.up * 0.18f);
                v.Add(centre[j] + side[j] * oj - Vector3.up * 1.25f);
                t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            MakeMesh(root, sgn < 0 ? "bridge fascia L" : "bridge fascia R", v, t, null, concreteMat);
        }
        Ribbon(root, "bridge soffit", centre, side,
               i => -(seaHalf[i] + seaKerb[i] + 3f), i => seaHalf[i] + seaKerb[i] + 3f,
               -1.25f, concreteMat);
        int pillars = 0;
        for (int i = 0; i < n; i += 4) {
            int at = i;
            // keep piers off the carriageway below: shift along the deck
            for (int shift = 0; shift <= 3; shift++) {
                int cand = (i + shift) % n;
                var hit = world.Query(seaWorld[cand], groundYs[cand] + 1f, false, 4f);
                if (!hit.ok || hit.structure) { at = cand; break; }
                at = -1;
            }
            if (at < 0) continue;
            float deck = seaH[at] - 0.9f, g = groundYs[at] - 0.5f;
            if (deck - g < 1.5f) continue;
            foreach (var sgn in new[] { -1f, 1f }) {
                var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
                post.name = "bridge pier"; post.transform.SetParent(root, false);
                var pp = centre[at] + side[at] * (sgn * (seaHalf[at] - 1.5f));
                post.transform.localPosition = new Vector3(pp.x, (deck + g) * 0.5f, pp.z);
                post.transform.localScale = new Vector3(1.5f, deck - g, 1.5f);
                post.GetComponent<MeshRenderer>().sharedMaterial = concreteMat;
                Object.Destroy(post.GetComponent<Collider>());
                pillars++;
            }
            // cross beam under the slab between the twin piers
            var beam2 = GameObject.CreatePrimitive(PrimitiveType.Cube);
            beam2.name = "bridge crossbeam"; beam2.transform.SetParent(root, false);
            beam2.transform.localPosition = new Vector3(centre[at].x, deck + 0.35f, centre[at].z);
            beam2.transform.rotation = Quaternion.LookRotation(
                new Vector3(side[at].z, 0f, -side[at].x));
            beam2.transform.localScale = new Vector3(seaHalf[at] * 2f + 2f, 0.7f, 1.4f);
            beam2.GetComponent<MeshRenderer>().sharedMaterial = concreteMat;
            Object.Destroy(beam2.GetComponent<Collider>());
        }

        BuildInletBeach(root, sandMat, wetSandMat);

        // road-style W-BEAM GUARDRAILS both edges (lan: 护栏也是路那种
        // 护栏): corrugated galvanised beam (same profile/colours as
        // Rails.cs) on posts, continuous over the bridge, opening only
        // at the ramp merge with flared tapered ends.
        var railMat = Flat(new Color(0.66f, 0.67f, 0.69f), 0.6f, 0.9f);
        // guardrails are literally the road guardrails (lan: 就是路的
        // 护栏): registered in the game's Rails system, same instanced
        // W-beam/posts/reflectors/material and scrape collision as the
        // road guardrails, solid on the bridge deck so the car cannot
        // fall off (Rails.WBeamSolid). Opening only at the ramp merge,
        // ends flared outward (road standard).
        int railSections = 0;
        if (world.Rails != null) {
            foreach (var sgn in new[] { -1f, 1f }) {
                var line = new List<Vector3>();
                void FlushLine() {
                    if (line.Count >= 2) {
                        if (sgn > 0) line.Reverse();   // Rails lines: road on the right
                        railSections += world.Rails.AddLine(line, Rails.WBeamSolid, 0f);
                    }
                    line.Clear();
                }
                for (int i = 0; i <= n; i++) {
                    int k = i % n;
                    if (sgn < 0 && RampMouth(k)) { FlushLine(); continue; }
                    float flare = 0f;
                    if (sgn < 0) {
                        int dM = Mathf.Min(Mathf.Abs(k - SeaRampMerge),
                                           n - Mathf.Abs(k - SeaRampMerge));
                        if (dM <= 9) flare = (10 - dM) * 0.4f;
                    }
                    var pt = centre[k] + side[k] * (sgn * (seaHalf[k] + seaKerb[k] + 2.6f + flare));
                    line.Add(world.transform.InverseTransformPoint(pt));
                }
                FlushLine();
            }
        }

        // access ramp: bridge deck flaring into the merge, concrete
        // fascia + piers, road guardrails both sides tapering into the
        // circuit guardrail (road standard: no step, finished ends)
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
                    int b = ev.Count;
                    ev.Add(rc[i] + rs[i] * (sgn * (RampHalf(i) + 0.4f)) - Vector3.up * 0.1f);
                    ev.Add(rc[i] + rs[i] * (sgn * (RampHalf(i) + 0.4f)) - Vector3.up * 1.1f);
                    ev.Add(rc[i + 1] + rs[i + 1] * (sgn * (RampHalf(i + 1) + 0.4f)) - Vector3.up * 0.1f);
                    ev.Add(rc[i + 1] + rs[i + 1] * (sgn * (RampHalf(i + 1) + 0.4f)) - Vector3.up * 1.1f);
                    et.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
                }
                MakeMesh(root, sgn < 0 ? "ramp bridge fascia L" : "ramp bridge fascia R",
                         ev, et, null, concreteMat);
                if (world.Rails != null) {
                    var line = new List<Vector3>();
                    for (int i = 0; i < m - 3; i++) {
                        float flare = i < 3 ? (3 - i) * 0.5f : 0f;   // flared entry
                        var pt = rc[i] + rs[i] * (sgn * (RampHalf(i) + 0.35f + flare));
                        line.Add(world.transform.InverseTransformPoint(pt));
                    }
                    if (sgn > 0) line.Reverse();   // road on the right
                    railSections += world.Rails.AddLine(line, Rails.WBeamSolid, 0f);
                }
            }
            for (int i = 4; i < m - 2; i += 4) {
                float deck = rc[i].y - 0.9f, g = world.Ground(rampWorld[i]) - 0.5f;
                if (deck - g < 1.5f) continue;
                var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
                post.name = "ramp pier"; post.transform.SetParent(root, false);
                post.transform.localPosition = new Vector3(rc[i].x, (deck + g) * 0.5f, rc[i].z);
                post.transform.localScale = new Vector3(1.5f, deck - g, 1.5f);
                post.GetComponent<MeshRenderer>().sharedMaterial = concreteMat;
                Object.Destroy(post.GetComponent<Collider>());
                pillars++;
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
            post.transform.localPosition = gBase + gSide * (sgn * 9.5f) + Vector3.up * 4f;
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
        Debug.Log($"SeaCircuit bridge: lap {SeaCircuitArea.LapLength:0} m, {n} samples, " +
                  $"fine-tuned -60W/-80S/-3deg from fix29, deck +5.55 m, crossing samples {crossN}, " +
                  $"bridge piers {pillars}, road guardrail sections {railSections}, deck y {seaY:0.0}");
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

    // smoke probe: lap, road-guardrail sections registered, containment
    // clamp at a simulated high-speed step on straight + corner, trees moved
    public string ProbeSeaCircuit(out bool ok) {
        BuildSeaCircuit();
        ok = seaBuilt && seaWorld != null;
        int contained = 0, tries = 0;
        foreach (int i in new[] { SeaSpawnSample, 100, 200, 300 }) {
            int j = (i + 1) % seaWorld.Length;
            var tang = (seaWorld[j] - seaWorld[i]).normalized;
            var side = new Vector2(tang.y, -tang.x);
            float ys = seaH[i] + 0.32f;
            foreach (float sgn in new[] { -1f, 1f }) {
                tries++;
                var p0 = seaWorld[i];
                var np = p0 + side * (sgn * (seaHalf[i] + seaKerb[i] + 12f));   // one fast frame beyond the rail
                if (SeaContain(p0, ref np, ys, 1.1f, out _, out _) &&
                    Vector2.Distance(np, seaWorld[i]) < seaHalf[i] + seaKerb[i] + 2.6f)
                    contained++;
            }
        }
        bool railNear = false;
        if (world.Rails != null) {
            int i = SeaSpawnSample;
            var tang = (seaWorld[(i + 1) % seaWorld.Length] - seaWorld[i]).normalized;
            var side = new Vector2(tang.y, -tang.x);
            var gp = seaWorld[i] + side * (seaHalf[i] + seaKerb[i] + 2.6f);
            var gl = world.transform.InverseTransformPoint(new Vector3(gp.x, seaH[i], gp.y));
            railNear = world.Rails.Nearest(new Vector2(gl.x, gl.z), 3f, out _, out _);
        }
        ok &= contained == tries && railNear;
        return $"sea circuit lap {SeaCircuitArea.LapLength:0} m contained {contained}/{tries} " +
               $"roadGuardrailNear={railNear} treesMovedAside={seaTreesMoved}";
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

    // guardrail containment backstop: the road guardrails themselves
    // (Rails.Collide, WBeamSolid) scrape the car along; this clamp is
    // the bridge-deck guarantee behind them - a car on the deck can
    // never cross the guardrail line and fall off, at any speed or
    // frame step. The ramp mouth (left side at the merge) and the ramp
    // entry stay open. Returns the inward normal when clamped.
    public bool SeaContain(Vector2 p, ref Vector2 np, float ys, float radius,
                           out Vector2 inward, out Vector2 dir) {
        inward = Vector2.zero; dir = Vector2.zero;
        if (!seaBuilt || seaWorld == null) return false;
        // access ramp: contained between its guardrails, open at the
        // road entry (first samples) and the merge (last samples)
        if (rampWorld != null && rampWorld.Length > 8) {
            float bestD = float.MaxValue; int bestI = -1; float bestT = 0f;
            for (int i = 0; i + 1 < rampWorld.Length; i++) {
                var a = rampWorld[i]; var ab = rampWorld[i + 1] - a;
                float t = Mathf.Clamp01(Vector2.Dot(np - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                float d = (np - (a + ab * t)).magnitude;
                if (d < bestD) { bestD = d; bestI = i; bestT = t; }
            }
            if (bestI >= 3 && bestI < rampWorld.Length - 5) {
                var a = rampWorld[bestI]; var ab = rampWorld[bestI + 1] - a;
                var q = a + ab * bestT;
                float rh = Mathf.Lerp(rampH[bestI], rampH[bestI + 1], bestT) + 0.32f;
                if (Mathf.Abs(ys - rh) < 3f) {
                    var tang = ab.normalized;
                    var side = new Vector2(tang.y, -tang.x);
                    float lat = Vector2.Dot(np - q, side);
                    float lim = 4.5f + 0.35f - radius;
                    if (Mathf.Abs(lat) > lim && bestD < lim + 6f) {
                        np = q + side * (Mathf.Sign(lat) * lim) +
                             tang * Vector2.Dot(np - q, tang);
                        inward = side * -Mathf.Sign(lat); dir = tang;
                        return true;
                    }
                    return false;
                }
            }
        }
        // circuit deck
        float bestD2 = float.MaxValue; int bi = -1; float bt = 0f;
        for (int i = 0; i < seaWorld.Length; i++) {
            var a = seaWorld[i]; var b = seaWorld[(i + 1) % seaWorld.Length];
            var ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(np - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float d = (np - (a + ab * t)).magnitude;
            if (d < bestD2) { bestD2 = d; bi = i; bt = t; }
        }
        if (bi < 0) return false;
        int bj = (bi + 1) % seaWorld.Length;
        var qa = seaWorld[bi]; var qab = seaWorld[bj] - qa;
        var qq = qa + qab * bt;
        float deckH = Mathf.Lerp(seaH[bi], seaH[bj], bt) + 0.32f;
        if (Mathf.Abs(ys - deckH) > 3f) return false;   // under the bridge / airborne
        var tang2 = qab.normalized;
        var side2 = new Vector2(tang2.y, -tang2.x);      // right of travel
        float lat2 = Vector2.Dot(np - qq, side2);
        float lim2 = Mathf.Lerp(seaHalf[bi] + seaKerb[bi], seaHalf[bj] + seaKerb[bj], bt)
                     + 2.6f - radius;
        if (Mathf.Abs(lat2) <= lim2 || bestD2 > lim2 + 8f) return false;
        // ramp mouth: the left guardrail opens at the merge
        int dM = Mathf.Min(Mathf.Abs(bi - SeaRampMerge),
                           seaWorld.Length - Mathf.Abs(bi - SeaRampMerge));
        if (lat2 < 0f && dM <= 6) return false;
        // only contain a car that was on the deck (not one approaching
        // from outside at ground level beside the bridge)
        if (Vector2.Distance(p, qq) > lim2 + 8f) return false;
        np = qq + side2 * (Mathf.Sign(lat2) * lim2) + tang2 * Vector2.Dot(np - qq, tang2);
        inward = side2 * -Mathf.Sign(lat2); dir = tang2;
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
