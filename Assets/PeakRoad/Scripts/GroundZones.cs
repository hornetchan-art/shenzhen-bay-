using System;
using System.Collections.Generic;
using UnityEngine;

// Ground by zone, following lan's plan image (2026-12-19): turquoise sea along a
// curved shoreline, an irregular lake in front of Chunsun with a stone promenade
// rim, stone paving under/around buildings, park grass, striped golf course with
// sand bunkers and trees beside Shahe West Road, dark forest hills. The zone
// look lives in PeakRoad/TerrainBlend + PeakRoad/Water (analytic zones in
// Shenzhen coordinates); this class supplies the building-proximity stone mask,
// the lake/rim geometry and the golf/lake/coast trees. No satellite texture.
public static class GroundZones {
    // zone uniforms are material properties (SRP batcher ignores SetGlobal for
    // these), applied to every terrain/water material whenever it is created
    static Texture2D maskTex; static Vector4 zoneRect, szOffset;
    static readonly List<Material> mats = new List<Material>();
    public static void Apply(Material m) {
        if (m == null) return;
        if (!mats.Contains(m)) mats.Add(m);
        if (maskTex != null && m.HasProperty("_ZoneMask")) m.SetTexture("_ZoneMask", maskTex);
        if (m.HasProperty("_ZoneRect")) m.SetVector("_ZoneRect", zoneRect);
        if (m.HasProperty("_ShenzhenOffset")) m.SetVector("_ShenzhenOffset", szOffset);
    }
    public static readonly Rect Golf = Rect.MinMaxRect(2950f, -50f, 4050f, 2050f);
    public static bool IsGolf(Vector2 p) => Golf.Contains(p);

    // Shenzhen Bay shoreline arc (classification; the water shader uses the same curve)
    static float CoastY(float x) {
        float t = Mathf.Clamp01((x - 400f) / 4743f), u = 1f - t;
        return u * u * -1280f + 2f * u * t * -1250f + t * t * -560f;
    }
    public static bool IsSea(Vector2 p) => p.x > 400f && p.y < CoastY(p.x);

    public static void Build(Transform parent, CityBuilder city, Func<float, float, float> height, OpenRoads open, float groundLift = 0f) {
        if (city == null || city.data == null) return;
        open ??= new OpenRoads(city);
        // Shenzhen local -> absolute world offset (corridor frame position; 0 on the
        // standalone Shenzhen map), so the shaders can recover Shenzhen coordinates
        Vector3 off = parent != null && parent.name == "ShenzhenFrame" ? parent.position : Vector3.zero;
        szOffset = new Vector4(off.x, off.z, 0f, 0f);
        Shader.SetGlobalVector("_ShenzhenOffset", szOffset);
        BuildZoneMask(city);
        int lake = BuildChunsunLake(parent, height, groundLift);
        int trees = PlantZoneTrees(parent, city, height, open, groundLift);
        Debug.Log($"GroundZones: plan-image zones, lake {lake} tris, zone trees {trees}, offset {off.x:0},{off.z:0}");
        foreach (var m in mats) if (m != null && m.HasProperty("_ZoneRect"))
            Debug.Log($"GroundZones mat {m.name} shader {m.shader.name} rect {m.GetVector("_ZoneRect")} off {m.GetVector("_ShenzhenOffset")} mask {(m.HasProperty("_ZoneMask") && m.GetTexture("_ZoneMask") != null)}");
    }

    // R = stone paving (building footprints dilated ~12 m), G = golf/park grass,
    // B = forest (high ground). Sampled by TerrainBlend over the city bbox.
    static void BuildZoneMask(CityBuilder city) {
        var d = city.data;
        float minX = d.bbox[0], minZ = d.bbox[1], sizeX = d.bbox[2] - minX, sizeZ = d.bbox[3] - minZ;
        const int W = 1024, H = 680;
        var px = new Color32[W * H];
        for (int j = 0; j < H; j++) for (int i = 0; i < W; i++) {
            float x = minX + (i + 0.5f) / W * sizeX, z = minZ + (j + 0.5f) / H * sizeZ;
            byte g = 0, b = 0;
            if (Golf.Contains(new Vector2(x, z))) g = 255;
            float pe = (x + 250f) * (x + 250f) / (750f * 750f) + (z + 850f) * (z + 850f) / (520f * 520f);
            if (pe < 1f) g = Math.Max(g, (byte)190);                    // park grass west of the lake
            if (city.HeightAt(x, z) > 45f) b = 255;                     // forest hills
            px[j * W + i] = new Color32(0, g, b, 255);
        }
        const float dilate = 12f;
        foreach (var bd in d.buildings) {
            if (bd.p == null || bd.p.Count < 6) continue;
            int n = bd.p.Count / 2;
            float mnx = float.MaxValue, mnz = float.MaxValue, mxx = -mnx, mxz = -mnz;
            for (int k = 0; k < n; k++) {
                mnx = Math.Min(mnx, bd.p[2 * k]); mxx = Math.Max(mxx, bd.p[2 * k]);
                mnz = Math.Min(mnz, bd.p[2 * k + 1]); mxz = Math.Max(mxz, bd.p[2 * k + 1]);
            }
            int i0 = Mathf.Clamp(Mathf.FloorToInt((mnx - dilate - minX) / sizeX * W), 0, W - 1);
            int i1 = Mathf.Clamp(Mathf.FloorToInt((mxx + dilate - minX) / sizeX * W), 0, W - 1);
            int j0 = Mathf.Clamp(Mathf.FloorToInt((mnz - dilate - minZ) / sizeZ * H), 0, H - 1);
            int j1 = Mathf.Clamp(Mathf.FloorToInt((mxz + dilate - minZ) / sizeZ * H), 0, H - 1);
            for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++) {
                float x = minX + (i + 0.5f) / W * sizeX, z = minZ + (j + 0.5f) / H * sizeZ;
                float best = float.MaxValue; bool inside = false;
                for (int k = 0, m = n - 1; k < n; m = k++) {
                    float ax = bd.p[2 * m], az = bd.p[2 * m + 1], bx = bd.p[2 * k], bz = bd.p[2 * k + 1];
                    if ((az > z) != (bz > z) && x < (bx - ax) * (z - az) / (bz - az) + ax) inside = !inside;
                    float abx = bx - ax, abz = bz - az;
                    float t = Mathf.Clamp01(((x - ax) * abx + (z - az) * abz) / Math.Max(1e-4f, abx * abx + abz * abz));
                    float dx = ax + abx * t - x, dz = az + abz * t - z;
                    best = Math.Min(best, dx * dx + dz * dz);
                }
                float dist = inside ? 0f : Mathf.Sqrt(best);
                if (dist >= dilate) continue;
                byte v = (byte)Mathf.RoundToInt(255f * (1f - dist / dilate));
                int idx = j * W + i;
                if (v > px[idx].r) px[idx].r = v;
            }
        }
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, true) {
            name = "zone mask", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, anisoLevel = 4
        };
        int rSum = 0, gSum = 0; foreach (var c in px) { rSum += c.r; gSum += c.g; }
        Debug.Log($"GroundZones mask mean R {rSum / px.Length} G {gSum / px.Length} golfPx {px[(int)((500f - minZ) / sizeZ * H) * W + (int)((3500f - minX) / sizeX * W)]}");
        tex.SetPixels32(px); tex.Apply(true, true);
        maskTex = tex;   // keep a managed reference or the texture is unloaded
        zoneRect = new Vector4(minX, minZ, sizeX, sizeZ);
        Shader.SetGlobalTexture("_ZoneMask", tex);
        Shader.SetGlobalVector("_ZoneRect", zoneRect);
        foreach (var m in mats) Apply(m);
    }

    // irregular lake in front of Chunsun (680,-798), as in the plan image: blob
    // outline, sand inner rim, stone promenade outer rim, turquoise reflective
    // water (same PeakRoad/Water shader as the sea, calmer and brighter)
    static float LakeRadius(float a) => 1f + 0.10f * Mathf.Sin(3f * a + 1.1f) + 0.06f * Mathf.Sin(5f * a + 0.4f) + 0.03f * Mathf.Sin(8f * a);
    static Vector3 LakePoint(float a, float f, float y) {
        float r = LakeRadius(a) * f;
        return new Vector3(680f + Mathf.Cos(a) * 430f * r, y, -1120f + Mathf.Sin(a) * 155f * r);
    }
    static int BuildChunsunLake(Transform parent, Func<float, float, float> height, float lift) {
        const int seg = 96;
        // water disc (centre fan + rings so the wave normals have vertices to vary over)
        var mk = new MeshKit();
        float wy = (height != null ? height(680f, -1120f) : 0f) + lift + 0.35f;   // sit on the terrain, not under it
        int centre = mk.Vertex(new Vector3(680f, wy, -1120f));
        var rings = new int[5][];
        for (int ring = 0; ring < rings.Length; ring++) {
            rings[ring] = new int[seg];
            float f = (ring + 1f) / rings.Length;
            for (int i = 0; i < seg; i++) rings[ring][i] = mk.Vertex(LakePoint(i * 6.283185f / seg, f, wy));
        }
        int tris = 0;
        for (int i = 0; i < seg; i++) { mk.Tri(centre, rings[0][(i + 1) % seg], rings[0][i]); tris++; }
        for (int ring = 0; ring < rings.Length - 1; ring++)
            for (int i = 0; i < seg; i++) {
                int i2 = (i + 1) % seg;
                mk.Quad(rings[ring][i], rings[ring][i2], rings[ring + 1][i], rings[ring + 1][i2]); tris += 2;
            }
        var water = Urp.Water(new Color(0.10f, 0.42f, 0.45f));
        water.SetColor("_Deep", new Color(0.008f, 0.11f, 0.17f));
        water.SetColor("_Shallow", new Color(0.02f, 0.38f, 0.36f));
        water.SetFloat("_Strength", 0.32f); water.SetFloat("_Tile", 30f); water.SetFloat("_Speed", 0.22f);
        water.SetFloat("_Smooth", 0.97f); water.SetFloat("_FresnelMax", 0.68f);
        var go = MeshKit.Object("ChunsunLake", mk.Build("chunsun lake"), water, parent);
        go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        // sand inner rim + stone promenade outer rim
        Rim(parent, height, lift + 0.24f, 0.985f, 1.035f, new Color(0.84f, 0.76f, 0.57f), "LakeSandRim");
        Rim(parent, height, lift + 0.18f, 1.03f, 1.22f, new Color(0.76f, 0.75f, 0.71f), "LakeStonePromenade");
        return tris;
    }
    static void Rim(Transform parent, Func<float, float, float> height, float lift, float f0, float f1, Color col, string name) {
        const int seg = 96;
        var mk = new MeshKit();
        var inner = new int[seg]; var outer = new int[seg];
        for (int i = 0; i < seg; i++) {
            float a = i * 6.283185f / seg;
            var ip = LakePoint(a, f0, 0f); var op = LakePoint(a, f1, 0f);
            ip.y = (height != null ? height(ip.x, ip.z) : 0f) + lift;
            op.y = (height != null ? height(op.x, op.z) : 0f) + lift;
            inner[i] = mk.Vertex(ip);
            outer[i] = mk.Vertex(op);
        }
        for (int i = 0; i < seg; i++) {
            int i2 = (i + 1) % seg;
            mk.Quad(inner[i], inner[i2], outer[i], outer[i2]);
        }
        var go = MeshKit.Object(name, mk.Build(name), Urp.Lit(col, 0f, 0.18f), parent);
        go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.GetComponent<MeshRenderer>().receiveShadows = true;
    }

    // trees: golf course (plan image), around the lake, along the curved coast
    static int PlantZoneTrees(Transform parent, CityBuilder city, Func<float, float, float> height, OpenRoads open, float lift) {
        var trees = new GameObject("ZoneTrees").AddComponent<TreeImpostors>();
        trees.transform.SetParent(parent, false);
        var rnd = new System.Random(19);
        void TryAdd(Vector2 p, float hMin, float hMax) {
            if (open.OnRoad(p) || open.InBuilding(p, 3f) || IsSea(p)) return;
            float h = hMin + (float)rnd.NextDouble() * (hMax - hMin);
            float y = height != null ? height(p.x, p.y) : city.HeightAt(p.x, p.y);
            trees.Add(new Vector3(p.x, y + lift - 0.3f, p.y), h,
                      TreeImpostors.ForHeight(h, rnd.Next()), (float)rnd.NextDouble() * 6.283f,
                      0.85f + 0.3f * (float)rnd.NextDouble());
        }
        for (float x = Golf.xMin + 30f; x < Golf.xMax; x += 48f)
            for (float z = Golf.yMin + 30f; z < Golf.yMax; z += 48f) {
                if (rnd.NextDouble() > 0.45) continue;
                TryAdd(new Vector2(x + (float)(rnd.NextDouble() - 0.5) * 30f,
                                   z + (float)(rnd.NextDouble() - 0.5) * 30f), 7f, 13f);
            }
        for (int i = 0; i < 72; i++) {                                  // lake ring
            float a = i * 6.283185f / 72f;
            var p = LakePoint(a, 1.30f + 0.08f * (float)rnd.NextDouble(), 0f);
            TryAdd(new Vector2(p.x, p.z), 6f, 10f);
        }
        for (float x = 500f; x < 4400f; x += 55f)                      // coast promenade
            TryAdd(new Vector2(x + (float)(rnd.NextDouble() - 0.5) * 20f, CoastY(x) + 30f), 6f, 11f);
        trees.Build();
        return trees.Count;
    }
}
