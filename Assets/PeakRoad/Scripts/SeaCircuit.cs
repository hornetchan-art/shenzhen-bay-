using System.Collections.Generic;
using UnityEngine;

// Sea circuit (lan 2026-12-20): Zhuhai International Circuit layout shape
// (long main straight, tight T1, esses, back straight, final corners -
// layout only, no ZIC name/branding) built on a platform on the sea in
// front of Chunsun, at the marked spot south of the tower. Drivable via
// the same surface hook as editor track pieces; not part of the OSM
// network (no traffic/navigation).
public partial class PeakRoadGame {
    // centreline in Shenzhen-local metres, ~1.5 km lap. Mirrored east-west
    // and moved to the marked spot on the sea in front of Chunsun
    // (lan 2026-12-21): x 810..2080, z -1900..-1500, north-west corner at the
    // marked shore spot south of Chunsun/stadium, tight T1 west end.
    // Elevated (local y=14) on pillars so shore terrain cannot bury it.
    static readonly Vector2[] SeaPts = {
        new Vector2(2010,-1500),
        new Vector2(1110,-1500),
        new Vector2(880,-1530),
        new Vector2(810,-1650),
        new Vector2(930,-1730),
        new Vector2(1110,-1700),
        new Vector2(1260,-1800),
        new Vector2(1440,-1750),
        new Vector2(1560,-1870),
        new Vector2(1780,-1900),
        new Vector2(1960,-1830),
        new Vector2(2080,-1700),
        new Vector2(2040,-1580),
    };
    Vector2[] seaWorld; float seaY; bool seaBuilt;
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
        for (int i = 0; i < pts.Count; i++) {
            // ShenzhenToWorld was captured at load (absolute world); frame.
            // TransformPoint would give render coords after a floating-
            // origin recentre and double-shift under WorldRoot.
            var w = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(pts[i].x, 14f, pts[i].y));
            seaWorld[i] = new Vector2(w.x, w.z);
            if (i == 0) seaY = w.y;
            local[i] = new Vector3(w.x, seaY, w.z);   // flat platform: frame tilt buried the ribbon
        }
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
            var mid = (a + b) * 0.5f; var d = b - a; d.y = 0f;
            float len = d.magnitude; if (len < 0.1f) continue;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            var seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            seg.name = "asphalt seg"; seg.transform.SetParent(root.transform, false);
            seg.transform.localPosition = new Vector3(mid.x, seaY + 0.02f, mid.z);
            seg.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            seg.transform.localScale = new Vector3(14f, 0.6f, len + 1.5f);
            seg.GetComponent<MeshRenderer>().sharedMaterial = asphaltMat;
            Object.Destroy(seg.GetComponent<Collider>());
            var apron = GameObject.CreatePrimitive(PrimitiveType.Cube);
            apron.name = "apron"; apron.transform.SetParent(root.transform, false);
            apron.transform.localPosition = new Vector3(mid.x, seaY - 0.35f, mid.z);
            apron.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            apron.transform.localScale = new Vector3(18f, 0.5f, len + 1.5f);
            apron.GetComponent<MeshRenderer>().sharedMaterial = apronMat;
            Object.Destroy(apron.GetComponent<Collider>());
            if (i % 8 == 0) {
                var pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                pillar.name = "pillar"; pillar.transform.SetParent(root.transform, false);
                pillar.transform.localPosition = new Vector3(mid.x, seaY - 4f, mid.z);
                pillar.transform.localScale = new Vector3(2.2f, 4f, 2.2f);
                pillar.GetComponent<MeshRenderer>().sharedMaterial = apronMat;
                Object.Destroy(pillar.GetComponent<Collider>());
            }
            var side = new Vector3(d.z, 0f, -d.x).normalized;
            for (int k = -1; k <= 1; k += 2) {
                var kerb = GameObject.CreatePrimitive(PrimitiveType.Cube);
                kerb.name = "kerb"; kerb.transform.SetParent(root.transform, false);
                var kp = mid + side * (7.6f * k);
                kerb.transform.localPosition = new Vector3(kp.x, seaY + 0.05f, kp.z);
                kerb.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                kerb.transform.localScale = new Vector3(1.2f, 0.65f, len + 0.5f);
                kerb.GetComponent<MeshRenderer>().sharedMaterial = (i % 2 == 0) ? kerbRed : kerbWhite;
                Object.Destroy(kerb.GetComponent<Collider>());
            }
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
            pts[i] = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(p.x, 14f, p.y));
        }
        return pts;
    }

    // drivable surface: within 7.6 m of the centreline (asphalt + kerb)
    bool SeaCircuitSurface(Vector2 p, float ys, out float h) {
        h = seaY + 0.32f;
        if (!seaBuilt || seaWorld == null) return false;
        if (ys < seaY - 3f || ys > seaY + 6f) return false;
        float best = 7.6f * 7.6f;
        for (int i = 0; i < seaWorld.Length; i++) {
            var a = seaWorld[i]; var b = seaWorld[(i + 1) % seaWorld.Length];
            var ab = b - a; float len2 = ab.sqrMagnitude;
            float t = len2 > 0 ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2) : 0f;
            float d2 = (p - (a + ab * t)).sqrMagnitude;
            if (d2 < best) return true;
        }
        return false;
    }
}
