using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

// Peak Road near-road scenery rebuilt from models instead of the photomesh
// (data from hk-race/tools/unity_bake/hk_scene.py, photomesh carved within 62 m):
//   terrain  ground mesh from the photomesh with tree crowns removed; grass/forest
//            floor textures, rock on steep slopes (PeakRoad/TerrainBlend)
//   trees    one realistic tree (CC0 Poly Haven model, pre-rendered impostor) per detected
//            crown, scaled to the measured height (TreeImpostors)
//   buildings OSM footprints extruded to heights measured from the photomesh
public class NearScenery : MonoBehaviour {
    public Transform follow;
    public int Trees { get; private set; }
    public int TreesShown { get; private set; }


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
        GroundZones.Apply(mat);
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
            m.UploadMeshData(true);   // static terrain: drop the CPU copy (night18 memory)
            go.GetComponent<MeshRenderer>().receiveShadows = true;
        }
    }

    // ------------------------------------------------------------ trees
    // trees: one realistic impostor per detected crown (TreeImpostors), sized to its height
    TreeImpostors impostors;
    void LoadTrees() {
        var asset = Resources.Load<TextAsset>("PeakRoad/scene/trees");
        if (asset == null) return;
        var b = Gunzip(asset.bytes); Resources.UnloadAsset(asset);
        impostors = new GameObject("Trees").AddComponent<TreeImpostors>();
        impostors.Legacy = true;   // Peak Road's trees keep the old atlas and look
        impostors.transform.SetParent(transform, false);
        impostors.DrawRadius = 900f;
        int n = BitConverter.ToInt32(b, 4), o = 8;
        var rnd = new System.Random(11);
        for (int i = 0; i < n; i++, o += 28) {
            var p = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            float h = Mathf.Clamp(BitConverter.ToSingle(b, o + 12), 3f, 24f);
            float rot = BitConverter.ToSingle(b, o + 20) * Mathf.Deg2Rad;
            int seed = rnd.Next();
            impostors.Add(p - Vector3.up * 0.3f, h, TreeImpostors.ForHeight(h, seed), rot, 0.85f + 0.25f * (float)rnd.NextDouble());
        }
        impostors.Build();
        Trees = n;
    }

    void Update() {
        if (impostors != null && impostors.follow == null) impostors.follow = follow;
        TreesShown = Trees;
    }

    public void Prewarm(Vector3 at, float radius) { }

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
