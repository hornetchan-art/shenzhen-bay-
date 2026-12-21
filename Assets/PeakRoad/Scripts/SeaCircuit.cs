using System.Collections.Generic;
using UnityEngine;

// Sea circuit (lan 2026-12-20/21): Zhuhai International Circuit layout
// shape at 1:1 scale, code-generated, not Blender. Measured from the
// centreline below (Catmull-Rom, 16 subdivisions): lap 4.286 km (real
// 4.319 km, 99.2%), main straight 900 m on the east side, footprint
// x 595..1302, z -1716..-389 (707 x 1327 m) in Shenzhen-local metres,
// rotated 90 degrees clockwise, shifted up/right of the marked green land.
// Redesign (lan 2026-12-21, corrected on his device screenshot the same
// evening: "不要动我这栋楼 整个赛道向上向右移不就很少碰到路了吗
// 赛道的底座就是桥 护栏也是路那种护栏 不要那个草坪 赛道是赛道
// 湖是那块草地里的湖 还有我的白色沙滩贴图呢"): the whole circuit is
// shifted +200 m east / +200 m north so it barely touches existing roads
// (offline count vs game_data roads: crossing samples 64 -> 17, clusters
// 9 -> 3), raised +5 m on a BRIDGE deck (concrete slab + piers, like the
// game's elevated roads - no grass embankment), road-style W-beam
// guardrails both edges (no catch fencing), infield stays grassland with
// a lake inside that grassland (not a full lagoon), and the curved white
// beach on the sea/inlet edge uses a real white-sand texture
// (Resources/white_sand_tex). The 246 m tower immediately east of
// Chunsun (footprint x 748..794, z -780..-734) is explicitly protected:
// never suppressed, ~70 m clear of the shifted centreline, ~21 m clear
// of the access ramp. Buildings within 25 m of the centreline or in the
// lake are suppressed at runtime (reversible, data untouched).
// Layout only, no ZIC name/branding. Not part of the OSM network.
public static class SeaCircuitArea {
    // control points, Shenzhen-local metres (x east, z north)
    // shifted +200 E / +200 N from the fix25/27 position (lan: 向上向右移)
    public static readonly Vector2[] ControlPts = {
        new Vector2(1300,-1440), new Vector2(1300,-1140),
        new Vector2(1300,-840), new Vector2(1300,-540),   // main straight 900 m
        new Vector2(1270,-425), new Vector2(1155,-390),
        new Vector2(1015,-410), new Vector2(895,-500),    // T1/T2 south of stadium
        new Vector2(945,-665), new Vector2(1000,-705),
        new Vector2(1030,-750), new Vector2(965,-795),
        new Vector2(850,-805),
        new Vector2(935,-935),                             // esses
        new Vector2(1145,-1045), new Vector2(1180,-1230),
        new Vector2(1000,-1380),                           // infield loop
        new Vector2(745,-1310), new Vector2(615,-1475),
        new Vector2(605,-1615),                            // back straight + SW hairpin
        new Vector2(705,-1695), new Vector2(915,-1712),
        new Vector2(1110,-1705), new Vector2(1225,-1600),
        new Vector2(1275,-1520),                           // final corners over Binhai
    };
    // the lake inside the infield grassland (lan: 湖是那块草地里的湖):
    // ellipse in the east infield, >=54 m clear of the centreline
    public static readonly Vector2 LakeCentre = new Vector2(1150f, -780f);
    public const float LakeRx = 65f, LakeRz = 120f;
    public static bool InLake(Vector2 p, float grow = 0f) {
        float dx = (p.x - LakeCentre.x) / (LakeRx + grow);
        float dz = (p.y - LakeCentre.y) / (LakeRz + grow);
        return dx * dx + dz * dz < 1f;
    }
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
        if (p.x < 500f || p.x > 1450f || p.y < -1850f || p.y > -250f) return 9999f;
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
        if (p.x < 580f || p.x > 1350f || p.y < -1780f || p.y > -280f) return false;
        var c = Centreline; bool inside = false;
        for (int i = 0; i < c.Length; i++) {
            var a = c[i]; var b = c[(i + 1) % c.Length];
            if ((a.y > p.y) != (b.y > p.y) &&
                p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
        }
        return inside;
    }
    // in the infield lake water itself
    public static bool InLagoon(Vector2 p) => InLake(p);
    public const float BuildingMargin = 25f;
    // building footprint (flat [x,z,...]) within BuildingMargin of the
    // centreline or inside the infield lake: suppressed so the raised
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
        if (mxx < 500f || mnx > 1450f || mxz < -1850f || mnz > -250f) return false;
        if (cnt > 0) {
            var c0 = centroid / cnt;
            // protected: the 246 m tower immediately east of Chunsun
            if (c0.x > 735f && c0.x < 810f && c0.y > -795f && c0.y < -720f) return false;
            if (InLake(c0, 12f)) return true;   // standing in the infield lake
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
    // control point (1155,-390) = centreline sample 80.
    static readonly Vector2[] SeaRampCtrl = {
        new Vector2(806,-777), new Vector2(900,-720), new Vector2(1010,-620),
        new Vector2(1100,-500), new Vector2(1155,-390),
    };
    const int SeaRampMerge = 80;      // centreline sample the ramp merges at
    const int SeaSpawnSample = 37;    // main straight start gantry (1300,-1050)
    Vector2[] seaWorld; float seaY; float[] seaH; float[] seaKerb; float[] seaHalf;
    Vector2[] rampWorld; float[] rampH; float lakeY;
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
        // infield lake level: cover the lake-bed terrain, below deck level
        var lakeGround = new List<float>();
        for (float lx = 1070f; lx <= 1230f; lx += 16f)
            for (float lz = -920f; lz <= -640f; lz += 16f) {
                var lp = new Vector2(lx, lz);
                if (!SeaCircuitArea.InLake(lp)) continue;
                var w = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(lx, 0f, lz));
                lakeGround.Add(world.Ground(new Vector2(w.x, w.z)));
            }
        lakeGround.Sort();
        lakeY = lakeGround.Count > 0
            ? lakeGround[Mathf.Min(lakeGround.Count - 1, (int)(lakeGround.Count * 0.85f))] + 0.2f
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
            // stay a bridge over the grassland, never buried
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
        var grassTex = Resources.Load<Texture2D>("PeakRoad/textures/ground_grass");
        if (grassTex != null) { grassTex.wrapMode = TextureWrapMode.Repeat; }
        var grassMat = Flat(new Color(0.75f, 0.85f, 0.65f), 0.1f);
        if (grassTex != null) { grassMat.SetTexture("_BaseMap", grassTex); grassMat.mainTexture = grassTex; }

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

        // infield GRASSLAND with a LAKE inside it (lan: 赛道是赛道
        // 湖是那块草地里的湖): grass-textured ground inside the loop,
        // an elliptical lake in the east infield with a white-sand shore.
        {
            var v = new List<Vector3>(); var t = new List<int>(); var uv = new List<Vector2>();
            const float step = 8f;
            for (float lx = 600f; lx < 1300f; lx += step)
                for (float lz = -1712f; lz < -392f; lz += step) {
                    var c = new Vector2(lx + step / 2f, lz + step / 2f);
                    if (!SeaCircuitArea.Inside(c) || SeaCircuitArea.Dist(c) < 15f) continue;
                    if (SeaCircuitArea.InLake(c, 10f)) continue;
                    int b = v.Count;
                    foreach (var q in new[] {
                            new Vector2(lx, lz), new Vector2(lx, lz + step),
                            new Vector2(lx + step, lz), new Vector2(lx + step, lz + step) }) {
                        var w = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(q.x, 0f, q.y));
                        v.Add(new Vector3(w.x, world.Ground(new Vector2(w.x, w.z)) + 0.18f, w.z));
                        uv.Add(new Vector2(q.x / 14f, q.y / 14f));
                    }
                    t.AddRange(new[] { b, b + 1, b + 2, b + 2, b + 1, b + 3 });
                }
            MakeMeshUV(root, "infield grassland", v, t, uv, grassMat);
        }
        {
            // lake water (ellipse fan) + white-sand shore ring, textured
            var v = new List<Vector3>(); var t = new List<int>();
            var cw = world.ShenzhenToWorld.MultiplyPoint3x4(
                new Vector3(SeaCircuitArea.LakeCentre.x, 0f, SeaCircuitArea.LakeCentre.y));
            v.Add(new Vector3(cw.x, lakeY, cw.z));
            const int seg = 72;
            for (int i = 0; i <= seg; i++) {
                float a = i / (float)seg * Mathf.PI * 2f;
                var lp = SeaCircuitArea.LakeCentre + new Vector2(
                    Mathf.Cos(a) * SeaCircuitArea.LakeRx, Mathf.Sin(a) * SeaCircuitArea.LakeRz);
                var w = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(lp.x, 0f, lp.y));
                v.Add(new Vector3(w.x, lakeY, w.z));
                if (i > 0) t.AddRange(new[] { 0, i, i + 1 });
            }
            MakeMesh(root, "infield lake", v, t, null,
                     Urp.Water(new Color(0.17f, 0.34f, 0.4f)));
            var sv = new List<Vector3>(); var st = new List<int>(); var suv = new List<Vector2>();
            for (int i = 0; i < seg; i++) {
                float a0 = i / (float)seg * Mathf.PI * 2f;
                float a1 = (i + 1) / (float)seg * Mathf.PI * 2f;
                int b = sv.Count;
                foreach (var a in new[] { a0, a1 }) {
                    foreach (var grow in new[] { -2f, 9f }) {
                        var lp = SeaCircuitArea.LakeCentre + new Vector2(
                            Mathf.Cos(a) * (SeaCircuitArea.LakeRx + grow),
                            Mathf.Sin(a) * (SeaCircuitArea.LakeRz + grow));
                        var w = world.ShenzhenToWorld.MultiplyPoint3x4(
                            new Vector3(lp.x, 0f, lp.y));
                        float y = grow < 0 ? lakeY - 0.25f
                            : Mathf.Max(lakeY + 0.35f, world.Ground(new Vector2(w.x, w.z)) + 0.22f);
                        sv.Add(new Vector3(w.x, y, w.z));
                        suv.Add(new Vector2(lp.x / 6f, lp.y / 6f));
                    }
                }
                st.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            MakeMeshUV(root, "lake white sand shore", sv, st, suv, sandMat);
        }
        BuildInletBeach(root, sandMat, wetSandMat);

        // road-style W-BEAM GUARDRAILS both edges (lan: 护栏也是路那种
        // 护栏): corrugated galvanised beam (same profile/colours as
        // Rails.cs) on posts, continuous over the bridge, opening only
        // at the ramp merge with flared tapered ends.
        var railMat = Flat(new Color(0.66f, 0.67f, 0.69f), 0.6f, 0.9f);
        var postMat = Flat(new Color(0.49f, 0.51f, 0.52f), 0.4f, 0.8f);
        foreach (var sgn in new[] { -1f, 1f })
            BuildGuardrail(root, centre, side,
                i => sgn * (seaHalf[i] + seaKerb[i] + 2.6f),
                i => sgn < 0 && RampMouth(i), railMat, postMat,
                sgn < 0 ? "guardrail L" : "guardrail R");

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
                BuildGuardrail(root, rc, rs, i => sgn * (RampHalf(i) + 0.35f),
                               i => i >= m - 3, railMat, postMat,
                               sgn < 0 ? "ramp guardrail L" : "ramp guardrail R", open: true);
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

        // start gantry on the main straight (local 1300,-1050)
        var gw = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(1300f, 0f, -1050f));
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
                  $"shift +200E/+200N, deck +5.55 m, crossing samples {crossN}, " +
                  $"bridge piers {pillars}, lake y {lakeY:0.0}, deck y {seaY:0.0}");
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

    // road-style W-beam guardrail along a centreline (same profile and
    // galvanised colours as Rails.cs): corrugated beam 0.44..0.76 m on
    // posts with spacer blocks, merged, two draw calls per side. Gap
    // ends flare outward (tapered transition, road standard).
    void BuildGuardrail(Transform root, Vector3[] centre, Vector3[] side,
                        System.Func<int, float> offset, System.Func<int, bool> gap,
                        Material beamMat, Material postMat, string name,
                        bool open = false) {
        int n = centre.Length;
        var v = new List<Vector3>(); var t = new List<int>();
        var pv = new List<Vector3>(); var pt = new List<int>();
        int segs = open ? n - 1 : n;
        // flare: samples next to a gap push the rail outward
        float Flare(int i) {
            if (gap(i)) return 0f;
            for (int k = 1; k <= 3; k++) {
                int a = open ? i - k : (i - k + n) % n;
                int b = open ? i + k : (i + k) % n;
                if ((a >= 0 && a < n && gap(a)) || (b >= 0 && b < n && gap(b)))
                    return (4 - k) * 0.55f;
            }
            return 0f;
        }
        Vector3 At(int i, float y, float extra) {
            float o = offset(i);
            float f = Flare(i) * Mathf.Sign(o == 0f ? 1f : o);
            return centre[i] + side[i] * (o + f + extra * Mathf.Sign(o == 0f ? 1f : o))
                   + Vector3.up * y;
        }
        // W-beam profile (outward offset, height), Rails.cs corrugations
        var prof = new[] {
            new Vector2(0.0f, 0.76f), new Vector2(0.03f, 0.745f),
            new Vector2(0.075f, 0.705f), new Vector2(0.083f, 0.675f),
            new Vector2(0.05f, 0.63f), new Vector2(0.04f, 0.6f),
            new Vector2(0.05f, 0.57f), new Vector2(0.083f, 0.525f),
            new Vector2(0.075f, 0.495f), new Vector2(0.03f, 0.455f),
            new Vector2(0.0f, 0.44f),
        };
        for (int i = 0; i < segs; i++) {
            int j = (i + 1) % n;
            if (gap(i) || gap(j)) continue;
            for (int k = 0; k + 1 < prof.Length; k++) {
                int b = v.Count;
                v.Add(At(i, prof[k].y, prof[k].x));
                v.Add(At(i, prof[k + 1].y, prof[k + 1].x));
                v.Add(At(j, prof[k].y, prof[k].x));
                v.Add(At(j, prof[k + 1].y, prof[k + 1].x));
                t.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            // post + spacer block every sample (~12 m circuit, ~7 m ramp)
            var tan = centre[j] - centre[i]; tan.y = 0f;
            if (tan.sqrMagnitude < 0.01f) continue;
            tan.Normalize();
            var baseP = At(i, 0f, 0.16f);
            int pb = pv.Count;
            foreach (var e in new[] { -1f, 1f }) {
                pv.Add(baseP + tan * (e * 0.075f) - Vector3.up * 0.35f);
                pv.Add(baseP + tan * (e * 0.075f) + Vector3.up * 0.72f);
            }
            pt.AddRange(new[] { pb, pb + 2, pb + 1, pb + 1, pb + 2, pb + 3 });
        }
        MakeMesh(root, name, v, t, null, beamMat);
        MakeMesh(root, name + " posts", pv, pt, null, postMat);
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

    // drivable surface: asphalt + large corner kerbs at full speed, plus
    // the Chunsun access ramp. Beach/grassland/lake are not surfaces:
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
