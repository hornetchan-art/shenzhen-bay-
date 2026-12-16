using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Near 3D trees for the HD TreeImpostors (PeakRoad/TreeModel; data from hk-race/tools/unity_bake/
// tree_models.py, tree_impostors.py, tree_pack.py): 24 mobile variants of four CC0 Poly Haven trees
// (TRM1 in Resources/PeakRoad/trees/tree_models.bytes) and the two texture arrays, loaded once per
// process (the statics survive the scene reloads, like Facades). Within E = 60 m x Urp.DetailScale
// of the camera every tree is drawn as its 3D model with one instanced draw per variant; between
// E - 10 m x DetailScale and E the model and the impostor (PeakRoad/TreeImpostorHD) cross-fade with
// complementary dithers. Above SpeedFrom..SpeedTo km/h the radius shrinks smoothly to 0, so at
// high speed every tree is an impostor (the user accepts the loss of sharpness as motion blur).
public class TreeModels : MonoBehaviour {
    public struct Variant { public int slot, index; public float frame, height, radius; public Mesh mesh; public int tris; }
    public static Variant[] Variants { get; private set; }
    public static Texture2DArray Parts { get; private set; }
    public static Texture2DArray Impostors { get; private set; }
    public static Material ImpostorMat { get; private set; }
    public static Material ModelMat { get; private set; }
    static readonly int[] first = new int[4], count = new int[4];
    static readonly float[] linearTint = new float[256];
    static bool tried, ok;

    public const float NearRadius = 60f, NearBand = 10f;   // m, times Urp.DetailScale
    public const float SpeedFrom = 180f, SpeedTo = 220f;   // km/h: near models give way to impostors
    public static float SpeedForTest = -1f;                // >= 0: use this speed (km/h), autoshot only

    // TRM1, the two arrays and the material templates; false (and a warning) if anything is missing
    public static bool Load() {
        if (tried) return ok;
        tried = true;
        var asset = Resources.Load<TextAsset>("PeakRoad/trees/tree_models");
        var parts = Resources.Load<Texture2DArray>("PeakRoad/trees/tree_parts_4x5");
        var imp = Resources.Load<Texture2DArray>("PeakRoad/trees/tree_impostors_8x24");
        var impT = Resources.Load<Material>("PeakRoad/materials/TreeImpostorHD");
        var modT = Resources.Load<Material>("PeakRoad/materials/TreeModel");
        if (asset == null || parts == null || imp == null || impT == null || modT == null) {
            Debug.LogWarning($"TreeModels: missing{(asset == null ? " tree_models.bytes" : "")}{(parts == null ? " tree_parts_4x5" : "")}{(imp == null ? " tree_impostors_8x24" : "")}{(impT == null ? " TreeImpostorHD.mat" : "")}{(modT == null ? " TreeModel.mat" : "")}; trees use the legacy impostors");
            return false;
        }
        int slices, views;
        try {
            Variants = Parse(CorridorWorld.Gunzip(asset.bytes), out slices, out views);
            for (int s = 0; s < 4; s++) if (count[s] == 0) throw new FormatException($"no variant for slot {s}");
            if (imp.depth < Variants.Length * views) throw new FormatException($"impostor array has {imp.depth} slices, needs {Variants.Length * views}");
            if (parts.depth < slices) throw new FormatException($"parts array has {parts.depth} slices, needs {slices}");
        } catch (Exception e) {
            Debug.LogWarning($"TreeModels: bad tree data ({e.Message}); trees use the legacy impostors");
            Variants = null;
            return false;
        } finally { Resources.UnloadAsset(asset); }
        Parts = parts; Impostors = imp;
        ImpostorMat = new Material(impT) { name = "tree impostors (HD)" };
        ImpostorMat.SetTexture("_Atlas", imp);
        ImpostorMat.SetFloat("_Views", views);
        ModelMat = new Material(modT) { enableInstancing = true, name = "tree models" };
        ModelMat.SetTexture("_Parts", parts);
        foreach (var m in new[] { ImpostorMat, ModelMat }) { m.SetFloat("_Cutoff", 0.45f); m.SetFloat("_Bright", 1f); }
        for (int i = 0; i < 256; i++) linearTint[i] = Mathf.GammaToLinearSpace(i / 255f);
        long tris = 0;
        foreach (var v in Variants) tris += v.tris;
        ok = true;
        Debug.Log($"TreeModels: {Variants.Length} variants ({count[0]}/{count[1]}/{count[2]}/{count[3]}), {tris} tris, parts {parts.depth} slices, impostors {imp.depth} slices {imp.width} px");
        return true;
    }

    // TRM1 (little endian, read as tree_pack.py's reference reader): "TRM1", u32 variants,
    // partSlices, views, tile; per variant u8 slot, u8 index, u16 0, f32 frame, height, radius,
    // u32 nv, ni, f32 pos[3 nv], f32 uvs[3 nv] (u, v, slice), u8 light[4 nv] (linear), u16 idx[ni]
    static Variant[] Parse(byte[] b, out int slices, out int views) {
        if (b.Length < 20 || b[0] != 'T' || b[1] != 'R' || b[2] != 'M' || b[3] != '1') throw new FormatException("not TRM1");
        int n = (int)BitConverter.ToUInt32(b, 4);
        slices = (int)BitConverter.ToUInt32(b, 8);
        views = (int)BitConverter.ToUInt32(b, 12);
        int o = 20;   // + u32 tile at 16
        var vs = new Variant[n];
        Array.Clear(count, 0, 4);
        int lastSlot = 0;
        for (int i = 0; i < n; i++) {
            int slot = b[o], index = b[o + 1];
            float frame = BitConverter.ToSingle(b, o + 4), height = BitConverter.ToSingle(b, o + 8), radius = BitConverter.ToSingle(b, o + 12);
            int nv = (int)BitConverter.ToUInt32(b, o + 16), ni = (int)BitConverter.ToUInt32(b, o + 20);
            o += 24;
            if (slot > 3 || slot < lastSlot) throw new FormatException($"variant {i}: slot {slot} out of order");
            if (nv > 65535 || ni % 3 != 0 || o + nv * 28 + ni * 2 > b.Length) throw new FormatException($"variant {i}: nv {nv} ni {ni}");
            var pos = new Vector3[nv];
            for (int j = 0; j < nv; j++, o += 12) pos[j] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            var uv = new Vector3[nv];
            for (int j = 0; j < nv; j++, o += 12) {
                uv[j] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
                if (uv[j].z < 0 || uv[j].z >= slices) throw new FormatException($"variant {i}: slice {uv[j].z}");
            }
            var col = new Color32[nv];
            for (int j = 0; j < nv; j++, o += 4) col[j] = new Color32(b[o], b[o + 1], b[o + 2], b[o + 3]);
            var idx = new int[ni];
            for (int j = 0; j < ni; j++, o += 2) if ((idx[j] = BitConverter.ToUInt16(b, o)) >= nv) throw new FormatException($"variant {i}: index {idx[j]}");
            var m = new Mesh { name = $"tree {slot}.{index}", indexFormat = IndexFormat.UInt16 };
            m.SetVertices(pos); m.SetUVs(0, uv); m.colors32 = col; m.SetTriangles(idx, 0);
            m.RecalculateBounds();
            m.UploadMeshData(true);   // static: drop the CPU copy
            if (count[slot] == 0) first[slot] = i;
            count[slot]++; lastSlot = slot;
            vs[i] = new Variant { slot = slot, index = index, frame = frame, height = height, radius = radius, mesh = m, tris = ni / 3 };
        }
        if (o != b.Length) throw new FormatException($"{b.Length - o} trailing bytes");
        return vs;
    }

    // the variant of a tree of this species slot: from its position, not from a random generator,
    // so the placement code's System.Random sequences stay as they are. Model and impostor row agree.
    public static int VariantFor(int slot, float x, float z) {
        int ix = Mathf.RoundToInt(x * 4f), iz = Mathf.RoundToInt(z * 4f);
        uint h = unchecked((uint)(ix * 73856093) ^ (uint)(iz * 19349663));
        h ^= h >> 13; h = unchecked(h * 0x5bd1e995u); h ^= h >> 15;
        return first[slot] + (int)(h % (uint)count[slot]);
    }

    public static float LinearTint(byte t) => linearTint[t];

    // ------------------------------------------------------------ sources and per-frame selection
    static readonly List<TreeImpostors> sources = new List<TreeImpostors>();
    static TreeModels instance;
    public static void Register(TreeImpostors t) {
        if (!sources.Contains(t)) sources.Add(t);
        if (instance == null) instance = new GameObject("TreeModels").AddComponent<TreeModels>();
    }
    public static void Unregister(TreeImpostors t) => sources.Remove(t);

    const int Cap = 2048;                     // selected trees per frame (measured max within 60 m: 72)
    static readonly Matrix4x4[] selM = new Matrix4x4[Cap];
    static readonly float[] selTint = new float[Cap], selKey = new float[Cap];
    static readonly int[] selIdx = new int[Cap];
    static readonly byte[] selVar = new byte[Cap];
    static int selN;

    // called by TreeImpostors.CollectNear for each near tree that passed the frustum test
    public static void Append(int variant, Matrix4x4 m, float tint, float dist) {
        if (selN == Cap) return;
        selM[selN] = m; selTint[selN] = tint; selVar[selN] = (byte)variant;
        selKey[selN] = variant * 1024f + Mathf.Min(dist, 1000f);   // by variant, then front to back
        selIdx[selN] = selN;
        selN++;
    }

    static readonly int NearFadeId = Shader.PropertyToID("_NearFade"), TintId = Shader.PropertyToID("_TreeTint");
    static Vector4 fade = new Vector4(-1, -1, 0, 0);
    static int statN, statVariants, statDraws; static long statTris; static float statKmh;
    readonly Matrix4x4[] drawM = new Matrix4x4[1023];
    readonly float[] drawTint = new float[1023];
    readonly Plane[] planes = new Plane[6];
    MaterialPropertyBlock mpb;
    bool draw, noInstancing;
    PeakRoadGame game; float nextFind, kmh;

    // autoshot: "near models <n> (<v> variants, <draws> draws, <k>k tris, fade <start>-<end> m, <speed> km/h)"
    public static int LastDraws => statDraws;      // near-model batches of the last frame (autoshot)
    public static long LastTris => statTris;
    public static string Stats => ok
        ? $"near models {statN} ({statVariants} variants, {statDraws} draws, {statTris / 1000}k tris, fade {fade.x:0.#}-{fade.y:0.#} m, {statKmh:0} km/h)"
        : "near models off";

    void Awake() {
        mpb = new MaterialPropertyBlock();
        // the Null device (smoke) selects but draws nothing; a device without instancing keeps the impostors
        bool nullDevice = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null;
        noInstancing = !nullDevice && !SystemInfo.supportsInstancing;
        draw = !nullDevice && !noInstancing;
    }

    float SpeedKmh() {
        if (SpeedForTest >= 0) return kmh = SpeedForTest;
        if (game == null && Time.unscaledTime >= nextFind) { game = FindAnyObjectByType<PeakRoadGame>(); nextFind = Time.unscaledTime + 1f; }
        float k = game != null ? Mathf.Abs(game.Speed) * 3.6f : 0f;
        kmh += (k - kmh) * (1f - Mathf.Exp(-Time.deltaTime / 0.5f));   // a crash does not snap the radius back
        return kmh;
    }

    void LateUpdate() {
        if (!ok) return;
        float t = Mathf.Clamp01((SpeedKmh() - SpeedFrom) / (SpeedTo - SpeedFrom));
        float k = noInstancing ? 0f : Urp.DetailScale * (1f - t * t * (3f - 2f * t));
        float e = NearRadius * k;
        var f = new Vector4(e - NearBand * k, e, 0, 0);   // (0, 0): impostors everywhere
        if (f != fade) { fade = f; ImpostorMat.SetVector(NearFadeId, f); ModelMat.SetVector(NearFadeId, f); }

        selN = 0;
        var cam = Camera.main;
        if (cam != null && e > 0) {
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            var cp = cam.transform.position;
            foreach (var s in sources) if (s != null && s.isActiveAndEnabled) s.CollectNear(cp, e + 3f, planes);
        }
        Array.Sort(selKey, selIdx, 0, selN);
        int draws = 0, variants = 0; long tris = 0;
        for (int i = 0; i < selN;) {
            int v = selVar[selIdx[i]], n = 0;
            variants++;
            for (; i < selN && selVar[selIdx[i]] == v; i++) {
                int j = selIdx[i];
                drawM[n] = selM[j]; drawTint[n] = selTint[j];
                tris += Variants[v].tris;
                if (++n == drawM.Length) { Flush(v, n); draws++; n = 0; }
            }
            if (n > 0) { Flush(v, n); draws++; }
        }
        statN = selN; statVariants = variants; statDraws = draws; statTris = tris; statKmh = kmh;
    }

    void Flush(int v, int n) {
        if (!draw) return;
        mpb.SetFloatArray(TintId, drawTint);
        Graphics.DrawMeshInstanced(Variants[v].mesh, 0, ModelMat, drawM, n, mpb, ShadowCastingMode.Off, false, Urp.NoReflectLayer);
    }
}
