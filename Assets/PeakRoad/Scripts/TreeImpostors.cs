using System.Collections.Generic;
using UnityEngine;

// Realistic trees for both maps (see PeakRoad/TreeImpostor shader): CC0 Poly Haven trees
// rendered from 8 directions in Blender, drawn as camera-facing quads. One quad per tree
// (4 vertices), so tens of thousands of trees cost little; trees are merged into 256 m
// chunk meshes and, if a follow target is set, chunks beyond DrawRadius are hidden (75 / 55 % of
// it when the frame-rate guard lowers the detail).
public class TreeImpostors : MonoBehaviour {
    // species rows in Resources/PeakRoad/trees/tree_atlas.png (from tree_atlas.json)
    public enum Species { IslandTree01 = 0, IslandTree02 = 1, SmallTree02 = 2, Jacaranda = 3 }
    // square frame side and tree height (m) of each rendered view; the quad is frame wide/high
    static readonly float[] Frame = { 5.229f, 4.376f, 4.739f, 25.394f };
    static readonly float[] TreeH = { 5.027f, 3.407f, 4.557f, 19.469f };

    public Transform follow;
    public float DrawRadius = 2500f;
    const float Cell = 256f;
    readonly Dictionary<Vector2Int, List<(Vector3 p, float h, int sp, float rot, Color32 tint)>> cells =
        new Dictionary<Vector2Int, List<(Vector3, float, int, float, Color32)>>();
    readonly List<(Vector2 c, GameObject go)> chunks = new List<(Vector2, GameObject)>();
    Material mat;
    public int Count { get; private set; }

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
    }

    public void Build() {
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
            chunks.Add((new Vector2((kv.Key.x + 0.5f) * Cell, (kv.Key.y + 0.5f) * Cell), go));
        }
        cells.Clear();
        Debug.Log($"TreeImpostors: {Count} trees in {chunks.Count} chunks");
    }

    float next;
    void Update() {
        if (follow == null || Time.time < next) return;
        next = Time.time + 0.5f;
        var lp = transform.InverseTransformPoint(follow.position);   // chunks are in this object's frame
        var p = new Vector2(lp.x, lp.z);
        float r = DrawRadius * Urp.DetailScale + Cell * 0.71f;   // nearer on the frame guard's lower rungs
        foreach (var c in chunks) { bool on = (c.c - p).sqrMagnitude < r * r; if (c.go.activeSelf != on) c.go.SetActive(on); }
    }
}
