using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

// Peak Road near-road scenery rebuilt from models instead of the photomesh
// (data from hk-race/tools/unity_bake/hk_scene.py, photomesh carved within 62 m):
//   terrain  ground mesh from the photomesh with tree crowns removed; grass/forest
//            floor textures, rock on steep slopes (PeakRoad/TerrainBlend)
//   trees    one tree per detected crown: trunk, branches, leaf cards (PeakRoad/Foliage),
//            merged into 128 m chunks that are shown within TreeRadius of the car
//   buildings OSM footprints extruded to heights measured from the photomesh
public class NearScenery : MonoBehaviour {
    public Transform follow;
    public float TreeRadius = 330f;
    public int Trees { get; private set; }
    public int TreesShown { get; private set; }

    struct TreeData { public Vector3 p; public float h, crown, rot; public int variant; }
    readonly Dictionary<Vector2Int, List<TreeData>> treeCells = new Dictionary<Vector2Int, List<TreeData>>();
    readonly Dictionary<Vector2Int, GameObject> treeChunks = new Dictionary<Vector2Int, GameObject>();
    const float Cell = 128f;
    Material foliage;
    float nextScan;

    void Awake() {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try { BuildTerrain(); } catch (Exception e) { Debug.LogException(e); }
        try { LoadTrees(); } catch (Exception e) { Debug.LogException(e); }
        try { BuildBuildings(); } catch (Exception e) { Debug.LogException(e); }
        Debug.Log($"NearScenery: {Trees} trees, built in {sw.ElapsedMilliseconds} ms");
    }

    static byte[] Gunzip(byte[] gz) {
        using (var ms = new MemoryStream(gz))
        using (var z = new GZipStream(ms, CompressionMode.Decompress))
        using (var outMs = new MemoryStream()) { z.CopyTo(outMs); return outMs.ToArray(); }
    }

    // ------------------------------------------------------------ terrain
    void BuildTerrain() {
        // materials come from Resources assets (that is what puts the shaders in the build);
        // the shaders are not force-included, which loads every variant at app start
        var mat = new Material(Resources.Load<Material>("PeakRoad/materials/TerrainBlend"));
        mat.SetTexture("_Ground", Resources.Load<Texture2D>("PeakRoad/textures/ground_forest"));
        mat.SetTexture("_Ground2", Resources.Load<Texture2D>("PeakRoad/textures/ground_grass"));
        mat.SetTexture("_Rock", Resources.Load<Texture2D>("PeakRoad/textures/rock"));
        mat.SetFloat("_Scale", 5f);
        for (int k = 0; ; k++) {
            var asset = Resources.Load<TextAsset>($"PeakRoad/scene/terrain_{k:00}");
            if (asset == null) break;
            var b = Gunzip(asset.bytes); Resources.UnloadAsset(asset);
            // "TER1" | nv | ni | float3 pos * nv | rgba8 * nv | uint32 idx * ni
            int nv = BitConverter.ToInt32(b, 4), ni = BitConverter.ToInt32(b, 8), o = 12;
            var v = new Vector3[nv]; var c = new Color32[nv]; var t = new int[ni];
            for (int i = 0; i < nv; i++, o += 12) v[i] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            for (int i = 0; i < nv; i++, o += 4) c[i] = new Color32(b[o], b[o + 1], b[o + 2], b[o + 3]);
            for (int i = 0; i < ni; i++, o += 4) t[i] = BitConverter.ToInt32(b, o);
            var m = new Mesh { name = "terrain" + k, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.vertices = v; m.colors32 = c; m.triangles = t;
            m.RecalculateNormals(); m.RecalculateBounds();
            var go = MeshKit.Object("Terrain" + k, m, mat, transform);
            go.GetComponent<MeshRenderer>().receiveShadows = true;
        }
    }

    // ------------------------------------------------------------ trees
    void LoadTrees() {
        foliage = new Material(Resources.Load<Material>("PeakRoad/materials/Foliage")) { mainTexture = Resources.Load<Texture2D>("PeakRoad/textures/leaves") };
        foliage.SetFloat("_Cutoff", 0.45f);
        var asset = Resources.Load<TextAsset>("PeakRoad/scene/trees");
        if (asset == null) return;
        var b = Gunzip(asset.bytes); Resources.UnloadAsset(asset);
        int n = BitConverter.ToInt32(b, 4), o = 8;
        for (int i = 0; i < n; i++, o += 28) {
            var td = new TreeData {
                p = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8)),
                h = BitConverter.ToSingle(b, o + 12), crown = BitConverter.ToSingle(b, o + 16),
                rot = BitConverter.ToSingle(b, o + 20), variant = (int)BitConverter.ToUInt32(b, o + 24),
            };
            var key = new Vector2Int(Mathf.FloorToInt(td.p.x / Cell), Mathf.FloorToInt(td.p.z / Cell));
            if (!treeCells.TryGetValue(key, out var list)) treeCells[key] = list = new List<TreeData>();
            list.Add(td);
        }
        Trees = n;
    }

    void Update() {
        if (follow == null || Time.time < nextScan) return;
        nextScan = Time.time + 0.3f;
        var p = new Vector2(follow.position.x, follow.position.z);
        int built = 0, shown = 0;
        foreach (var kv in treeCells) {
            var centre = new Vector2((kv.Key.x + 0.5f) * Cell, (kv.Key.y + 0.5f) * Cell);
            bool want = Vector2.Distance(centre, p) < TreeRadius + Cell * 0.71f;
            treeChunks.TryGetValue(kv.Key, out var go);
            if (want && go == null && built < 2) { go = BuildTreeChunk(kv.Key, kv.Value); treeChunks[kv.Key] = go; built++; }
            if (go != null) { go.SetActive(want); if (want) shown += kv.Value.Count; }
        }
        TreesShown = shown;
    }

    // build the tree chunks within `radius` now (the rest stream in from Update)
    public void Prewarm(Vector3 at, float radius) {
        var p = new Vector2(at.x, at.z);
        foreach (var kv in treeCells) {
            var centre = new Vector2((kv.Key.x + 0.5f) * Cell, (kv.Key.y + 0.5f) * Cell);
            if (Vector2.Distance(centre, p) < radius + Cell * 0.71f && !treeChunks.ContainsKey(kv.Key))
                treeChunks[kv.Key] = BuildTreeChunk(kv.Key, kv.Value);
        }
    }

    GameObject BuildTreeChunk(Vector2Int key, List<TreeData> list) {
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color32>(); var tri = new List<int>();
        foreach (var t in list) AddTree(t, v, uv, col, tri);
        var m = new Mesh { name = "trees", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        m.SetVertices(v); m.SetUVs(0, uv); m.SetColors(col); m.SetTriangles(tri, 0);
        m.RecalculateNormals(); m.RecalculateBounds();
        var go = MeshKit.Object($"Trees {key.x},{key.y}", m, foliage, transform);
        return go;
    }

    // Bark uses the darkest corner of the leaf atlas tinted brown (one material for the whole tree).
    static readonly Vector2 BarkUV = new Vector2(0.5f, 0.5f);
    static void AddTree(TreeData t, List<Vector3> v, List<Vector2> uv, List<Color32> col, List<int> tri) {
        var rnd = new System.Random(t.p.GetHashCode());
        var rot = Quaternion.Euler(0, t.rot, 0);
        float h = Mathf.Max(2.5f, t.h), crown = Mathf.Clamp(t.crown, 1.6f, 3.6f);
        float trunkH = h * (t.variant == 2 ? 0.55f : 0.42f), r0 = Mathf.Clamp(h * 0.025f, 0.09f, 0.4f);
        var bark = new Color32(92, 72, 52, 255);
        // trunk: 5-sided tapered prism with a slight lean (bark: solid leaf pixel, so alpha passes)
        Vector3 lean = rot * new Vector3((float)rnd.NextDouble() - 0.5f, 0, (float)rnd.NextDouble() - 0.5f) * h * 0.05f;
        int seg = 5, b0 = v.Count;
        for (int k = 0; k <= 1; k++) {
            float y = k * trunkH, r = k == 0 ? r0 : r0 * 0.6f;
            for (int i = 0; i < seg; i++) {
                float a = i * Mathf.PI * 2 / seg;
                v.Add(t.p + new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r) + lean * k);
                uv.Add(BarkUV); col.Add(bark);
            }
        }
        for (int i = 0; i < seg; i++) {
            int a = b0 + i, b = b0 + (i + 1) % seg, c = a + seg, d = b + seg;
            tri.Add(a); tri.Add(c); tri.Add(b); tri.Add(b); tri.Add(c); tri.Add(d);
        }
        // crown: clusters of leaf cards around the top of the trunk
        Vector3 top = t.p + lean + Vector3.up * trunkH;
        float crownH = h - trunkH;
        int clusters = t.variant == 1 ? 5 : 4;
        byte gBase = (byte)(150 + rnd.Next(60)), rBase = (byte)(70 + rnd.Next(40));
        for (int c = 0; c < clusters; c++) {
            float ang = (float)(c * Math.PI * 2 / clusters + rnd.NextDouble() * 0.8);
            float rad = crown * (c == 0 ? 0.1f : 0.55f + 0.25f * (float)rnd.NextDouble());
            Vector3 cc = top + new Vector3(Mathf.Cos(ang) * rad, crownH * (0.35f + 0.5f * (float)rnd.NextDouble()), Mathf.Sin(ang) * rad);
            float size = crown * (0.55f + 0.25f * (float)rnd.NextDouble());
            // branch from the trunk top to the cluster (thin quad pair)
            AddBranch(top, cc, r0 * 0.45f, v, uv, col, tri, bark);
            for (int q = 0; q < 3; q++) {
                // three crossed cards per cluster, random orientation
                var o = Quaternion.Euler((float)rnd.NextDouble() * 60 - 30, (float)rnd.NextDouble() * 360, (float)rnd.NextDouble() * 60 - 30);
                Vector3 ax = o * Vector3.right * size, ay = o * Vector3.up * size;
                int quad = rnd.Next(4);
                Vector2 u0 = new Vector2((quad % 2) * 0.5f, (quad / 2) * 0.5f);
                byte shade = (byte)(c == 0 ? 170 : 215 + rnd.Next(40));
                var tint = new Color32((byte)(rBase * shade / 255), (byte)(gBase * shade / 255), (byte)(60 * shade / 255), 255);
                int s = v.Count;
                v.Add(cc - ax - ay); v.Add(cc + ax - ay); v.Add(cc - ax + ay); v.Add(cc + ax + ay);
                uv.Add(u0); uv.Add(u0 + new Vector2(0.5f, 0)); uv.Add(u0 + new Vector2(0, 0.5f)); uv.Add(u0 + new Vector2(0.5f, 0.5f));
                for (int k = 0; k < 4; k++) col.Add(tint);
                tri.Add(s); tri.Add(s + 2); tri.Add(s + 1); tri.Add(s + 1); tri.Add(s + 2); tri.Add(s + 3);
            }
        }
    }

    static void AddBranch(Vector3 a, Vector3 b, float r, List<Vector3> v, List<Vector2> uv, List<Color32> col, List<int> tri, Color32 bark) {
        var dir = (b - a).normalized;
        var side = Vector3.Cross(dir, Vector3.up).normalized * r;
        if (side.sqrMagnitude < 1e-6f) side = Vector3.right * r;
        var up = Vector3.Cross(side, dir).normalized * r;
        foreach (var off in new[] { side, up }) {
            int s = v.Count;
            v.Add(a - off); v.Add(a + off); v.Add(b - off * 0.5f); v.Add(b + off * 0.5f);
            for (int k = 0; k < 4; k++) { uv.Add(BarkUV); col.Add(bark); }
            tri.Add(s); tri.Add(s + 2); tri.Add(s + 1); tri.Add(s + 1); tri.Add(s + 2); tri.Add(s + 3);
        }
    }

    // ------------------------------------------------------------ buildings
    void BuildBuildings() {
        var asset = Resources.Load<TextAsset>("PeakRoad/scene/buildings");
        if (asset == null) return;
        var json = asset.text;
        var facadeShader = Shader.Find("ShenzhenBay/FacadeVertexColor");
        var walls = new[] { "residential", "facade_warm", "facade_grey" };
        var mats = new Material[walls.Length];
        for (int i = 0; i < walls.Length; i++) mats[i] = new Material(facadeShader) { mainTexture = Resources.Load<Texture2D>(walls[i]) };
        var roofMat = MeshKit.Lit(new Color(0.62f, 0.61f, 0.58f), 0f, 0.1f);
        var wallKits = new MeshKit[walls.Length]; for (int i = 0; i < walls.Length; i++) wallKits[i] = new MeshKit();
        var roofs = new MeshKit();
        int count = 0;
        foreach (var b in ParseBuildings(json)) {
            var pts = b.Item1; float baseY = b.Item2, top = b.Item2 + b.Item3;
            int pick = Mathf.Abs(Mathf.FloorToInt(pts[0].x * 0.37f + pts[0].y * 0.73f)) % walls.Length;
            var mk = wallKits[pick];
            float run = 0;
            for (int i = 0; i < pts.Count; i++) {
                var a = pts[i]; var c = pts[(i + 1) % pts.Count];
                float len = Vector2.Distance(a, c); if (len < 0.05f) continue;
                // outward wall for a counter-clockwise footprint: corners bl = a, br = c (seen from outside)
                int i0 = mk.Vertex(new Vector3(a.x, baseY - 1f, a.y), new Vector2(run / 36f, -1f / 36f));
                int i1 = mk.Vertex(new Vector3(c.x, baseY - 1f, c.y), new Vector2((run + len) / 36f, -1f / 36f));
                int i2 = mk.Vertex(new Vector3(a.x, top, a.y), new Vector2(run / 36f, (top - baseY) / 36f));
                int i3 = mk.Vertex(new Vector3(c.x, top, c.y), new Vector2((run + len) / 36f, (top - baseY) / 36f));
                mk.Quad(i1, i0, i3, i2);
                run += len;
            }
            roofs.Roof(pts, top);
            count++;
        }
        for (int i = 0; i < walls.Length; i++) MeshKit.Object("Buildings " + walls[i], wallKits[i].Build("walls"), mats[i], transform);
        MeshKit.Object("Roofs", roofs.Build("roofs"), roofMat, transform);
        Debug.Log($"NearScenery: {count} buildings");
    }

    // buildings.json: {"buildings":[{"p":[[x,z],...],"base":b,"h":h,...}]} -> CCW footprints
    static IEnumerable<(List<Vector2>, float, float)> ParseBuildings(string json) {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        int i = 0;
        while ((i = json.IndexOf("{\"p\":", i, StringComparison.Ordinal)) >= 0) {
            int ps = json.IndexOf('[', i) + 1, pe = json.IndexOf("]]", ps, StringComparison.Ordinal);
            var nums = json.Substring(ps, pe - ps).Replace("[", "").Replace("]", "").Split(',');
            var pts = new List<Vector2>();
            for (int k = 0; k + 1 < nums.Length; k += 2) pts.Add(new Vector2(float.Parse(nums[k], ci), float.Parse(nums[k + 1], ci)));
            if (pts.Count > 1 && pts[0] == pts[pts.Count - 1]) pts.RemoveAt(pts.Count - 1);
            float area = 0; for (int k = 0; k < pts.Count; k++) { var a = pts[k]; var c = pts[(k + 1) % pts.Count]; area += a.x * c.y - c.x * a.y; }
            if (area < 0) pts.Reverse();
            float baseY = Num(json, "\"base\":", pe, ci), h = Num(json, "\"h\":", pe, ci);
            i = pe;
            if (pts.Count >= 3) yield return (pts, baseY, h);
        }
    }
    static float Num(string s, string key, int from, System.Globalization.CultureInfo ci) {
        int a = s.IndexOf(key, from, StringComparison.Ordinal) + key.Length, b = a;
        while (b < s.Length && "0123456789.-".IndexOf(s[b]) >= 0) b++;
        return float.Parse(s.Substring(a, b - a), ci);
    }
}
