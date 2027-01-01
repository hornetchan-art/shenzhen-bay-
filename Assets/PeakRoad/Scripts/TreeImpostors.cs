using System.Collections.Generic;
using UnityEngine;

// Realistic trees for both maps: CC0 Poly Haven trees rendered from 8 directions in Blender, drawn
// as camera-facing quads. One quad per tree (4 vertices), so tens of thousands of trees cost
// little; if a follow target is set, chunks beyond DrawRadius are hidden (75 / 55 % of it when the
// frame-rate guard lowers the detail).
// HD (default): 24 variants (TreeModels: variant from the tree's position), 512 px views in a
// texture array (PeakRoad/TreeImpostorHD), 512 m chunks, and a 64 m grid from which TreeModels
// draws the 3D models near the camera. Legacy (NearScenery's Peak Road trees, or if the HD data is
// missing): the 4-species tree_atlas (PeakRoad/TreeImpostor) in 256 m chunks.
public class TreeImpostors : MonoBehaviour {
    // species rows in Resources/PeakRoad/trees/tree_atlas.png (from tree_atlas.json)
    public enum Species { IslandTree01 = 0, IslandTree02 = 1, SmallTree02 = 2, Jacaranda = 3 }
    // square frame side and tree height (m) of each rendered view; the quad is frame wide/high
    static readonly float[] Frame = { 5.229f, 4.376f, 4.739f, 25.394f };
    static readonly float[] TreeH = { 5.027f, 3.407f, 4.557f, 19.469f };

    public Transform follow;
    public float DrawRadius = 2500f;
    public bool Legacy;            // set before Build(): the old atlas and look
    const float Cell = 256f, HdCell = 512f, NearCell = 64f;
    float cell = Cell;             // chunk size of what Build() made
    bool hd;
    readonly Dictionary<Vector2Int, List<(Vector3 p, float h, int sp, float rot, Color32 tint)>> cells =
        new Dictionary<Vector2Int, List<(Vector3, float, int, float, Color32)>>();
    readonly List<(Vector2 c, GameObject go, int n)> chunks = new List<(Vector2, GameObject, int)>();
    Material mat;
    public int Count { get; private set; }

    // test hooks (smoke, autoshot -autoshot-trees): every instance, an FNV-1a 64-bit fingerprint of
    // the trees in Add() order, what Update() shows, and (autoshot only) the tree positions
    public static readonly List<TreeImpostors> All = new List<TreeImpostors>();
    public ulong Fingerprint { get; private set; } = 14695981039346656037UL;
    public int ShownChunks { get; private set; }
    public int ShownTrees { get; private set; }
    static int keepTest = -1;
    List<Vector4> testTrees;   // local base xyz + height
    void Awake() => All.Add(this);
    void OnDestroy() { All.Remove(this); TreeModels.Unregister(this); }

    // pick a species that suits the tree's height (tall crowns use the jacaranda)
    public static Species ForHeight(float h, int seed) {
        if (h > 11f) return Species.Jacaranda;
        if (h > 6f) return (seed & 1) == 0 ? Species.IslandTree01 : Species.Jacaranda;
        switch (seed % 3) { case 0: return Species.IslandTree01; case 1: return Species.IslandTree02; default: return Species.SmallTree02; }
    }

    public void Add(Vector3 basePos, float height, Species sp, float rotRadians, float tint = 1f) {
        var key = new Vector2Int(Mathf.FloorToInt(basePos.x / Cell), Mathf.FloorToInt(basePos.z / Cell));
        if (!cells.TryGetValue(key, out var l)) cells[key] = l = new List<(Vector3, float, int, float, Color32)>();
        byte t = (byte)Mathf.Clamp(Mathf.RoundToInt(255 * tint), 0, 255);
        l.Add((basePos, height, (int)sp, rotRadians, new Color32(t, t, t, 255)));
        Count++;
        // fingerprint: round(v * 100) of x, y, z, height in that order, each int hashed as its
        // 4 little-endian bytes
        Hash(Mathf.RoundToInt(basePos.x * 100f)); Hash(Mathf.RoundToInt(basePos.y * 100f));
        Hash(Mathf.RoundToInt(basePos.z * 100f)); Hash(Mathf.RoundToInt(height * 100f));
        if (keepTest < 0) keepTest = LaunchArgs.Has("-autoshot-trees") ? 1 : 0;
        if (keepTest == 1) (testTrees ??= new List<Vector4>()).Add(new Vector4(basePos.x, basePos.y, basePos.z, height));
    }

    void Hash(int v) {
        ulong h = Fingerprint;
        for (int i = 0; i < 4; i++) { h ^= (byte)(v >> (8 * i)); h *= 1099511628211UL; }
        Fingerprint = h;
    }

    public void Build() {
        if (Legacy || !TreeModels.Load()) BuildLegacy(); else BuildHD();
    }

    void BuildLegacy() {
        mat = new Material(Resources.Load<Material>("PeakRoad/materials/TreeImpostor"));
        mat.mainTexture = Resources.Load<Texture2D>("PeakRoad/trees/tree_atlas");
        mat.SetFloat("_Cutoff", 0.45f);
        foreach (var kv in cells) {
            var v = new List<Vector3>(); var uv0 = new List<Vector4>(); var uv1 = new List<Vector2>(); var col = new List<Color32>(); var tri = new List<int>();
            float maxH = 0;
            foreach (var t in kv.Value) {
                float s = t.h / TreeH[t.sp];                 // scale the rendered tree to this height
                float w = Frame[t.sp] * s, hq = Frame[t.sp] * s;
                maxH = Mathf.Max(maxH, hq);
                int b = v.Count;
                foreach (var c in new[] { new Vector2(-0.5f, 0), new Vector2(0.5f, 0), new Vector2(-0.5f, 1), new Vector2(0.5f, 1) }) {
                    v.Add(t.p); uv0.Add(new Vector4(c.x, c.y, w, hq)); uv1.Add(new Vector2(t.sp, t.rot)); col.Add(t.tint);
                }
                tri.Add(b); tri.Add(b + 2); tri.Add(b + 1); tri.Add(b + 1); tri.Add(b + 2); tri.Add(b + 3);
            }
            var m = new Mesh { name = "trees", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.SetVertices(v); m.SetUVs(0, uv0); m.SetUVs(1, uv1); m.SetColors(col); m.SetTriangles(tri, 0);
            // vertices sit at the tree bases; the shader expands them, so widen the bounds
            m.RecalculateBounds();
            var bb = m.bounds; bb.Expand(new Vector3(maxH, maxH * 2, maxH)); bb.center += Vector3.up * maxH * 0.5f; m.bounds = bb;
            var go = MeshKit.Object($"Trees {kv.Key.x},{kv.Key.y}", m, mat, transform);
            m.UploadMeshData(true);   // static: drop the CPU copy
            var r = go.GetComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            go.layer = Urp.NoReflectLayer;            // not in the car's reflections
            chunks.Add((new Vector2((kv.Key.x + 0.5f) * Cell, (kv.Key.y + 0.5f) * Cell), go, kv.Value.Count));
        }
        cells.Clear();
        Debug.Log($"TreeImpostors: {Count} trees in {chunks.Count} chunks");
    }

    // near grid (HD): the trees sorted by 64 m cell, ~22 bytes each; span = (start, count)
    Dictionary<Vector2Int, Vector2Int> nearCells;
    Vector3[] nearPos; float[] nearScale, nearRot; byte[] nearVar, nearTint;
    static Vector2Int NearKey(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / NearCell), Mathf.FloorToInt(p.z / NearCell));

    void BuildHD() {
        hd = true; cell = HdCell;
        mat = TreeModels.ImpostorMat;
        var vars = TreeModels.Variants;
        var big = new Dictionary<Vector2Int, List<(Vector3 p, float h, int sp, float rot, Color32 tint)>>();
        var nearCount = new Dictionary<Vector2Int, int>();
        int total = 0;
        foreach (var kv in cells)
            foreach (var t in kv.Value) {
                var key = new Vector2Int(Mathf.FloorToInt(t.p.x / HdCell), Mathf.FloorToInt(t.p.z / HdCell));
                if (!big.TryGetValue(key, out var l)) big[key] = l = new List<(Vector3, float, int, float, Color32)>();
                l.Add(t);
                var nk = NearKey(t.p); nearCount.TryGetValue(nk, out int c); nearCount[nk] = c + 1;
                total++;
            }
        nearCells = new Dictionary<Vector2Int, Vector2Int>(nearCount.Count);
        int o = 0;
        foreach (var kv in nearCount) { nearCells[kv.Key] = new Vector2Int(o, 0); o += kv.Value; }
        nearPos = new Vector3[total]; nearScale = new float[total]; nearRot = new float[total]; nearVar = new byte[total]; nearTint = new byte[total];

        foreach (var kv in big) {
            var v = new List<Vector3>(); var uv0 = new List<Vector4>(); var uv1 = new List<Vector2>(); var col = new List<Color32>(); var tri = new List<int>();
            float maxH = 0;
            foreach (var t in kv.Value) {
                int vi = TreeModels.VariantFor(t.sp, t.p.x, t.p.z);
                float s = t.h / vars[vi].height;            // scale the variant to this tree's height
                float w = vars[vi].frame * s, hq = w;
                maxH = Mathf.Max(maxH, hq);
                int b = v.Count;
                foreach (var c in new[] { new Vector2(-0.5f, 0), new Vector2(0.5f, 0), new Vector2(-0.5f, 1), new Vector2(0.5f, 1) }) {
                    v.Add(t.p); uv0.Add(new Vector4(c.x, c.y, w, hq)); uv1.Add(new Vector2(vi, t.rot)); col.Add(t.tint);
                }
                tri.Add(b); tri.Add(b + 2); tri.Add(b + 1); tri.Add(b + 1); tri.Add(b + 2); tri.Add(b + 3);
                var nk = NearKey(t.p); var span = nearCells[nk]; int i = span.x + span.y; nearCells[nk] = new Vector2Int(span.x, span.y + 1);
                nearPos[i] = t.p; nearScale[i] = s; nearRot[i] = t.rot; nearVar[i] = (byte)vi; nearTint[i] = t.tint.r;
            }
            var m = new Mesh { name = "trees", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.SetVertices(v); m.SetUVs(0, uv0); m.SetUVs(1, uv1); m.SetColors(col); m.SetTriangles(tri, 0);
            // vertices sit at the tree bases; the shader expands them, so widen the bounds
            m.RecalculateBounds();
            var bb = m.bounds; bb.Expand(new Vector3(maxH, maxH * 2, maxH)); bb.center += Vector3.up * maxH * 0.5f; m.bounds = bb;
            var go = MeshKit.Object($"Trees {kv.Key.x},{kv.Key.y}", m, mat, transform);
            m.UploadMeshData(true);   // static: drop the CPU copy
            var r = go.GetComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            go.layer = Urp.NoReflectLayer;            // not in the car's reflections
            chunks.Add((new Vector2((kv.Key.x + 0.5f) * HdCell, (kv.Key.y + 0.5f) * HdCell), go, kv.Value.Count));
        }
        cells.Clear();
        TreeModels.Register(this);
        Debug.Log($"TreeImpostors: {Count} trees in {chunks.Count} chunks (HD, 512 m, near grid {nearCells.Count} cells)");
    }

    // TreeModels: append the trees within radius (horizontal, from camWorld) that are in the frustum
    public void CollectNear(Vector3 camWorld, float radius, Plane[] planes) {
        if (nearCells == null) return;
        var lp = transform.InverseTransformPoint(camWorld);
        var toWorld = transform.localToWorldMatrix;
        var vars = TreeModels.Variants;
        int x0 = Mathf.FloorToInt((lp.x - radius) / NearCell), x1 = Mathf.FloorToInt((lp.x + radius) / NearCell);
        int z0 = Mathf.FloorToInt((lp.z - radius) / NearCell), z1 = Mathf.FloorToInt((lp.z + radius) / NearCell);
        float r2 = radius * radius;
        for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++) {
                if (!nearCells.TryGetValue(new Vector2Int(cx, cz), out var span)) continue;
                for (int i = span.x, end = span.x + span.y; i < end; i++) {
                    var p = nearPos[i];
                    float dx = p.x - lp.x, dz = p.z - lp.z, d2 = dx * dx + dz * dz;
                    if (d2 > r2) continue;
                    int vi = nearVar[i]; float s = nearScale[i];
                    float w = vars[vi].frame * s, h = vars[vi].height * s;
                    var wb = toWorld.MultiplyPoint3x4(p);
                    if (!GeometryUtility.TestPlanesAABB(planes, new Bounds(wb + Vector3.up * (h * 0.5f), new Vector3(w, h, w)))) continue;
                    var m = toWorld * Matrix4x4.TRS(p, Quaternion.Euler(0, nearRot[i] * Mathf.Rad2Deg, 0), new Vector3(s, s, s));
                    TreeModels.Append(vi, m, TreeModels.LinearTint(nearTint[i]), Mathf.Sqrt(d2));
                }
            }
    }

    // Trunks are solid for the car, like walls (user: "树和桥墩跟墙一样"). Push a circle (p, y in this
    // object's frame: the world frame for Forest and StreetTrees, which hang under WorldRoot with no
    // offset) out of the trunks; returns the outward normal of the last contact, or zero. A trunk
    // is a circle of 3 % of the tree's height (0.15 .. 0.45 m) from 0.5 m under its base up to 35 %
    // of its height (1.5 .. 4 m), so a car on a bridge above a tree or in a tunnel under one never
    // touches it. HD only (the near grid); the legacy look has no trunks to hit.
    public int Trunks => nearPos != null ? nearPos.Length : 0;
    public Vector2 Collide(ref Vector2 p, float y, float radius) {
        if (nearCells == null) return Vector2.zero;
        var vars = TreeModels.Variants;
        Vector2 hitN = Vector2.zero;
        float reach = radius + 0.5f;
        int x0 = Mathf.FloorToInt((p.x - reach) / NearCell), x1 = Mathf.FloorToInt((p.x + reach) / NearCell);
        int z0 = Mathf.FloorToInt((p.y - reach) / NearCell), z1 = Mathf.FloorToInt((p.y + reach) / NearCell);
        for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++) {
                if (!nearCells.TryGetValue(new Vector2Int(cx, cz), out var span)) continue;
                for (int i = span.x, end = span.x + span.y; i < end; i++) {
                    var t = nearPos[i];
                    float dx = p.x - t.x, dz = p.y - t.z;
                    if (dx * dx + dz * dz > reach * reach) continue;
                    float h = vars[nearVar[i]].height * nearScale[i];
                    if (y < t.y - 0.5f || y > t.y + Mathf.Clamp(0.35f * h, 1.5f, 4f)) continue;
                    float rr = radius + Mathf.Clamp(0.03f * h, 0.15f, 0.45f), d2 = dx * dx + dz * dz;
                    if (d2 >= rr * rr) continue;
                    float d = Mathf.Sqrt(d2);
                    var n = d > 1e-4f ? new Vector2(dx, dz) / d : Vector2.up;
                    p = new Vector2(t.x, t.z) + n * (rr + 0.01f);
                    hitN = n;
                }
            }
        return hitN;
    }

    float next;
    void Update() {
        if (follow == null || Time.time < next) return;
        next = Time.time + 0.5f;
        var lp = transform.InverseTransformPoint(follow.position);   // chunks are in this object's frame
        var p = new Vector2(lp.x, lp.z);
        float r = DrawRadius * Urp.DetailScale + cell * 0.71f;   // nearer on the frame guard's lower rungs
        int sc = 0, st = 0;
        foreach (var c in chunks) {
            // night20 flicker: 90 m hysteresis like the buildings - a chunk sitting on the
            // radius boundary (or DetailScale stepping with the guard) toggled every 0.5 s
            float rr = c.go.activeSelf ? r + 90f : r;
            bool on = (c.c - p).sqrMagnitude < rr * rr; if (c.go.activeSelf != on) c.go.SetActive(on);
            if (on) { sc++; st += c.n; }
        }
        ShownChunks = sc; ShownTrees = st;
    }

    // run the visibility pass now (after Urp.SetDetailForTest)
    public void RefreshForTest() { next = 0; Update(); }

    // the tree nearest to worldPos within maxDist (horizontal, in this object's frame); -autoshot-trees only
    public bool NearestForTest(Vector3 worldPos, float maxDist, out Vector3 worldBase, out float h) {
        worldBase = default; h = 0;
        if (testTrees == null) return false;
        var lp = transform.InverseTransformPoint(worldPos);
        float best = maxDist * maxDist; int bi = -1;
        for (int i = 0; i < testTrees.Count; i++) {
            float dx = testTrees[i].x - lp.x, dz = testTrees[i].z - lp.z, d = dx * dx + dz * dz;
            if (d <= best) { best = d; bi = i; }
        }
        if (bi < 0) return false;
        var t = testTrees[bi];
        worldBase = transform.TransformPoint(new Vector3(t.x, t.y, t.z)); h = t.w;
        return true;
    }

    // trees within r (horizontal, in this object's frame); -autoshot-trees only
    public int CountWithinForTest(Vector3 worldPos, float r) {
        if (testTrees == null) return 0;
        var lp = transform.InverseTransformPoint(worldPos);
        int n = 0;
        foreach (var t in testTrees) { float dx = t.x - lp.x, dz = t.z - lp.z; if (dx * dx + dz * dz <= r * r) n++; }
        return n;
    }

    // shown chunk meshes inside the frustum (one draw each) and their triangles (2 per tree); autoshot
    public void FrustumForTest(Plane[] planes, out int draws, out long tris) {
        draws = 0; tris = 0;
        foreach (var c in chunks) {
            if (!c.go.activeSelf) continue;
            var r = c.go.GetComponent<MeshRenderer>();
            if (r == null || !GeometryUtility.TestPlanesAABB(planes, r.bounds)) continue;
            draws++; tris += 2L * c.n;
        }
    }

    static List<TreeImpostors> Sorted() {
        var l = new List<TreeImpostors>();
        foreach (var t in All) if (t != null) l.Add(t);
        l.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        return l;
    }

    // smoke: "<name> <Count> trees fp=<16 hex> chunks <n> atlas <w>x<h>; ..." (HD instances:
    // "... chunks <n> impostors <w> px x <slices> slices")
    public static string Summary() {
        var parts = new List<string>();
        foreach (var t in Sorted()) {
            if (t.hd) {
                var arr = TreeModels.Impostors;
                string imp = arr != null ? $"{arr.width} px x {arr.depth} slices" : "-";
                parts.Add($"{t.name} {t.Count} trees fp={t.Fingerprint:x16} chunks {t.chunks.Count} impostors {imp}");
                continue;
            }
            var tex = t.mat != null ? t.mat.mainTexture : null;
            string atlas = tex != null ? $"{tex.width}x{tex.height}" : "-";
            parts.Add($"{t.name} {t.Count} trees fp={t.Fingerprint:x16} chunks {t.chunks.Count} atlas {atlas}");
        }
        return string.Join("; ", parts);
    }

    // autoshot: "<name> chunks <shown>/<total> trees <shownTrees>; ...[; <TreeModels.Stats>]"
    public static string StatsLine() {
        var parts = new List<string>();
        bool anyHd = false;
        foreach (var t in Sorted()) { parts.Add($"{t.name} chunks {t.ShownChunks}/{t.chunks.Count} trees {t.ShownTrees}"); anyHd |= t.hd; }
        if (anyHd) parts.Add(TreeModels.Stats);
        return string.Join("; ", parts);
    }
}
