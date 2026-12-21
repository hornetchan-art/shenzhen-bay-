using System.Collections.Generic;
using UnityEngine;

// Sea circuit (lan 2026-12-20): Zhuhai International Circuit layout shape
// (long main straight, tight T1, esses, back straight, final corners -
// layout only, no ZIC name/branding). Drivable via the same surface hook
// as editor track pieces; not part of the OSM network (no traffic /
// navigation), with one access ramp joining Binhai Ave.
public partial class PeakRoadGame {
    // centreline in Shenzhen-local metres. Rotated 90 degrees clockwise
    // (map view) and scaled 0.6 onto the marked green land south of
    // Chunsun (lan 2026-12-21): x 730..970, z -1731..-969, ~0.9 km lap.
    // Checked against game_data: >=122 m clear of every road centreline
    // (minus half width) and >=20 m clear of buildings - the ribbon
    // itself touches no road; only the access ramp joins Binhai Ave.
    // Ground-hugging (median terrain height + 0.45 m), no pillars:
    // lan asked how a circuit built in the sky is reached.
    static readonly Vector2[] SeaPts = {
        new Vector2(970,-1689),
        new Vector2(970,-1149),
        new Vector2(952,-1011),
        new Vector2(880,-969),
        new Vector2(832,-1041),
        new Vector2(850,-1149),
        new Vector2(790,-1239),
        new Vector2(820,-1347),
        new Vector2(748,-1419),
        new Vector2(730,-1551),
        new Vector2(772,-1659),
        new Vector2(850,-1731),
        new Vector2(922,-1707),
    };
    // access ramp centreline (Shenzhen-local): south tip of the circuit
    // bending west around the small building at (845..855, -1757..-1747)
    // down to Binhai Ave at z ~ -1865.
    static readonly Vector2[] SeaRampPts = {
        new Vector2(850,-1725), new Vector2(838,-1795), new Vector2(822,-1868),
    };
    Vector2[] seaWorld; float seaY; float[] seaH; bool seaBuilt;
    Vector2[] rampWorld; float[] rampH;
    public bool SeaCircuitBuilt => seaBuilt;

    void BuildSeaCircuit() {
        if (seaBuilt || world == null || world.ShenzhenRoot == null) return;
        seaBuilt = true;
        // smooth closed centreline (Catmull-Rom, 8 subdivisions)
        var pts = new List<Vector2>();
        int n = SeaPts.Length;
        for (int i = 0; i < n; i++) {
            var p0 = SeaPts[(i + n - 1) % n]; var p1 = SeaPts[i];
            var p2 = SeaPts[(i + 1) % n]; var p3 = SeaPts[(i + 2) % n];
            for (int k = 0; k < 8; k++) {
                float t = k / 8f, t2 = t * t, t3 = t2 * t;
                pts.Add(0.5f * ((2f * p1) + (-p0 + p2) * t +
                        (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                        (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
            }
        }
        seaWorld = new Vector2[pts.Count];
        var local = new Vector3[pts.Count];
        var groundYs = new List<float>();
        for (int i = 0; i < pts.Count; i++) {
            // ShenzhenToWorld was captured at load (absolute world); frame.
            // TransformPoint would give render coords after a floating-
            // origin recentre and double-shift under WorldRoot.
            var w = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(pts[i].x, 0f, pts[i].y));
            seaWorld[i] = new Vector2(w.x, w.z);
            groundYs.Add(world.Ground(seaWorld[i]));
        }
        // per-point ground-hugging height, smoothed over +-4 samples:
        // a single flat level at the median buried the south end under
        // ~1.7 m of higher terrain in autoshot ground_06 (fix21 first try)
        seaH = new float[pts.Count];
        for (int i = 0; i < pts.Count; i++) {
            float sum = 0f;
            for (int k = -4; k <= 4; k++)
                sum += groundYs[(i + k + pts.Count) % pts.Count];
            seaH[i] = sum / 9f + 1.0f;   // drawn terrain sits above the raster at the SE corner
            // SE corner segment (samples ~92..104) still buried in autoshot
            // ground_06 fix23: local lift, tapered over +-8 samples
            int dSe = Mathf.Min(Mathf.Abs(i - 100), pts.Count - Mathf.Abs(i - 100));
            if (dSe < 8) seaH[i] += 1.4f * (1f - dSe / 8f);
            local[i] = new Vector3(seaWorld[i].x, seaH[i], seaWorld[i].y);
        }
        seaY = seaH[88];   // south tip, where the access ramp joins
        // access ramp: world polyline + height at each end (circuit height
        // at the top, Binhai Ave surface height at the bottom)
        rampWorld = new Vector2[SeaRampPts.Length];
        rampH = new float[SeaRampPts.Length];
        for (int i = 0; i < SeaRampPts.Length; i++) {
            var w = world.ShenzhenToWorld.MultiplyPoint3x4(
                new Vector3(SeaRampPts[i].x, 0f, SeaRampPts[i].y));
            rampWorld[i] = new Vector2(w.x, w.z);
        }
        float roadY = world.Ground(rampWorld[rampWorld.Length - 1]);
        var roadHit = world.Query(rampWorld[rampWorld.Length - 1], roadY + 3f, false, 6f);
        if (roadHit.ok) roadY = roadHit.h;
        for (int i = 0; i < rampH.Length; i++)
            rampH[i] = Mathf.Max(Mathf.Lerp(seaY, roadY, (float)i / (rampH.Length - 1)),
                                 world.Ground(rampWorld[i]) + 0.8f);
        var root = new GameObject("SeaCircuit").transform;
        // MUST hang under WorldRoot (children use localPosition =
        // absolute world coords; .position would double-shift): unparented, the floating-origin
        // recentre left the circuit behind (seen on the minimap, gone
        // when approached - lan 2026-12-21). WorldRoot only translates.
        if (worldRoot != null) root.SetParent(worldRoot, false);
        // no outer green platform (lan 2026-12-21): only a narrow
        // concrete apron under the ribbon itself, on pillars over the sea
        var apronMat = Urp.Lit(new Color(0.42f, 0.43f, 0.44f), 0f, 0.2f);
        // asphalt ribbon + red/white kerbs + barriers, one mesh each
        // asphalt ribbon as segment boxes (mesh ribbon did not render in autoshot)
        var asphaltMat = Urp.Lit(new Color(0.16f, 0.16f, 0.17f), 0f, 0.15f);
        var kerbRed = Urp.Lit(new Color(0.75f, 0.12f, 0.10f), 0f, 0.2f);
        var kerbWhite = Urp.Lit(Color.white, 0f, 0.2f);
        for (int i = 0; i < local.Length; i++) {
            var a = local[i]; var b = local[(i + 1) % local.Length];
            var mid = (a + b) * 0.5f; var d = b - a;
            float len = d.magnitude; if (len < 0.1f) continue;
            var rot = Quaternion.LookRotation(d.normalized);
            var seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            seg.name = "asphalt seg"; seg.transform.SetParent(root.transform, false);
            seg.transform.localPosition = mid + Vector3.up * 0.02f;
            seg.transform.rotation = rot;
            seg.transform.localScale = new Vector3(14f, 0.6f, len + 1.5f);
            seg.GetComponent<MeshRenderer>().sharedMaterial = asphaltMat;
            Object.Destroy(seg.GetComponent<Collider>());
            var apron = GameObject.CreatePrimitive(PrimitiveType.Cube);
            apron.name = "apron"; apron.transform.SetParent(root.transform, false);
            apron.transform.localPosition = mid + Vector3.down * 0.9f;
            apron.transform.rotation = rot;
            apron.transform.localScale = new Vector3(18f, 1.8f, len + 1.5f);
            apron.GetComponent<MeshRenderer>().sharedMaterial = apronMat;
            Object.Destroy(apron.GetComponent<Collider>());
            var side = new Vector3(d.z, 0f, -d.x).normalized;
            for (int k = -1; k <= 1; k += 2) {
                var kerb = GameObject.CreatePrimitive(PrimitiveType.Cube);
                kerb.name = "kerb"; kerb.transform.SetParent(root.transform, false);
                var kp = mid + side * (7.6f * k);
                kerb.transform.localPosition = kp + Vector3.up * 0.05f;
                kerb.transform.rotation = rot;
                kerb.transform.localScale = new Vector3(1.2f, 0.65f, len + 0.5f);
                kerb.GetComponent<MeshRenderer>().sharedMaterial = (i % 2 == 0) ? kerbRed : kerbWhite;
                Object.Destroy(kerb.GetComponent<Collider>());
            }
        }
        // access ramp down to Binhai Ave: pitched asphalt boxes, 9 m wide
        for (int i = 0; i + 1 < rampWorld.Length; i++) {
            var a = new Vector3(rampWorld[i].x, rampH[i], rampWorld[i].y);
            var b = new Vector3(rampWorld[i + 1].x, rampH[i + 1], rampWorld[i + 1].y);
            var mid = (a + b) * 0.5f; var d = b - a;
            float len = d.magnitude;
            var seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            seg.name = "access ramp"; seg.transform.SetParent(root, false);
            seg.transform.localPosition = mid + Vector3.down * 0.28f;
            seg.transform.rotation = Quaternion.LookRotation(d.normalized);
            seg.transform.localScale = new Vector3(9f, 0.6f, len + 1.5f);
            seg.GetComponent<MeshRenderer>().sharedMaterial = asphaltMat;
            Object.Destroy(seg.GetComponent<Collider>());
            var skirt = GameObject.CreatePrimitive(PrimitiveType.Cube);
            skirt.name = "ramp apron"; skirt.transform.SetParent(root, false);
            skirt.transform.localPosition = mid + Vector3.down * 0.9f;
            skirt.transform.rotation = Quaternion.LookRotation(d.normalized);
            skirt.transform.localScale = new Vector3(12f, 1.2f, len + 1.5f);
            skirt.GetComponent<MeshRenderer>().sharedMaterial = apronMat;
            Object.Destroy(skirt.GetComponent<Collider>());
        }
        // start gantry on the main straight
        var s0 = local[8]; var s1 = local[16];
        var sd = (s1 - s0); sd.y = 0; sd.Normalize();
        var sr = new Vector3(sd.z, 0, -sd.x);
        foreach (var side in new[] { -1f, 1f }) {
            var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
            post.transform.SetParent(root, false);
            post.transform.localPosition = s0 + sr * (side * 9f) + Vector3.up * 4f;
            post.transform.localScale = new Vector3(0.6f, 8f, 0.6f);
            post.GetComponent<MeshRenderer>().material = Urp.Lit(new Color(0.75f, 0.78f, 0.8f), 0.4f, 0.5f);
            Destroy(post.GetComponent<Collider>());
        }
        var beam = GameObject.CreatePrimitive(PrimitiveType.Cube);
        beam.transform.SetParent(root, false);
        beam.transform.localPosition = s0 + Vector3.up * 8f;
        beam.transform.rotation = Quaternion.LookRotation(sd);
        beam.transform.localScale = new Vector3(19f, 1.2f, 0.6f);
        beam.GetComponent<MeshRenderer>().material = Urp.Lit(new Color(0.1f, 0.55f, 0.3f), 0f, 0.4f);
        Destroy(beam.GetComponent<Collider>());
        Debug.Log($"SeaCircuit: apron + {n}-point Zhuhai-layout ribbon at y={seaY:0.0}, centre {seaWorld[0]}");
    }

    static void MakeMesh(Transform parent, string name, List<Vector3> v, List<int> t,
                         List<Color> cols, Material mat) {
        var go = new GameObject(name); go.transform.SetParent(parent, false);
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(v); mesh.SetTriangles(t, 0);
        if (cols != null) mesh.SetColors(cols);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().mesh = mesh;
        go.AddComponent<MeshRenderer>().material = mat;
    }

    // closed centreline in world coords for the minimap road list
    Vector3[] SeaMinimapPts() {
        if (world == null) return null;
        var pts = new Vector3[SeaPts.Length + 1];
        for (int i = 0; i <= SeaPts.Length; i++) {
            var p = SeaPts[i % SeaPts.Length];
            pts[i] = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(p.x, 0f, p.y));
        }
        return pts;
    }

    // drivable surface: within 7.6 m of the centreline (asphalt + kerb)
    bool SeaCircuitSurface(Vector2 p, float ys, out float h) {
        h = seaY + 0.32f;
        if (!seaBuilt || seaWorld == null) return false;
        // access ramp: within 4.8 m of its centreline, height interpolated
        if (rampWorld != null) {
            for (int i = 0; i + 1 < rampWorld.Length; i++) {
                var a = rampWorld[i]; var ab = rampWorld[i + 1] - a;
                float len2 = ab.sqrMagnitude;
                float t = len2 > 0 ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2) : 0f;
                if ((p - (a + ab * t)).sqrMagnitude < 4.8f * 4.8f) {
                    float rh = Mathf.Lerp(rampH[i], rampH[i + 1], t) + 0.32f;
                    if (ys > rh - 3f && ys < rh + 6f) { h = rh; return true; }
                }
            }
        }
        float best = 7.6f * 7.6f; float bestH = 0f; bool found = false;
        for (int i = 0; i < seaWorld.Length; i++) {
            var a = seaWorld[i]; var b = seaWorld[(i + 1) % seaWorld.Length];
            var ab = b - a; float len2 = ab.sqrMagnitude;
            float t = len2 > 0 ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2) : 0f;
            float d2 = (p - (a + ab * t)).sqrMagnitude;
            if (d2 < best) {
                best = d2; found = true;
                bestH = Mathf.Lerp(seaH[i], seaH[(i + 1) % seaWorld.Length], t) + 0.32f;
            }
        }
        if (!found || ys < bestH - 3f || ys > bestH + 6f) return false;
        h = bestH;
        return true;
    }
}
