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
        int lake = BuildChunsunLake(parent, height, open, groundLift);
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
    // Sunken lake at the marked spot (centre 680,-1120, same outline): water
    // 1.1 m below the surrounding ground, basin floor under it, sloped bank and
    // stone promenade at ground level. TerrainBlend discards the flat ground
    // inside the outline so the basin shows. Water/bank triangles that fall on
    // a road are dropped (OpenRoads.OnRoad + 3 m margin) so no road is blocked
    // or covered; the basin floor stays whole under the asphalt.
    static bool NearRoad(OpenRoads open, float x, float z) =>
        open != null && (open.OnRoad(new Vector2(x, z)) || open.OnRoad(new Vector2(x + 3f, z)) ||
                         open.OnRoad(new Vector2(x - 3f, z)) || open.OnRoad(new Vector2(x, z + 3f)) ||
                         open.OnRoad(new Vector2(x, z - 3f)));
    static float LakeF(float x, float z) {
        float dx = (x - 680f) / 430f, dz = (z + 1120f) / 155f;
        float a = Mathf.Atan2(dz, dx);
        return Mathf.Sqrt(dx * dx + dz * dz) / LakeRadius(a);
    }
    static int BuildChunsunLake(Transform parent, Func<float, float, float> height, OpenRoads open, float lift) {
        float groundY = (height != null ? height(680f, -1120f) : 0f) + lift;
        float waterY = groundY - 1.1f;
        int tris = 0, dropped = 0;
        // water + basin floor on a 10 m grid, clipped to the blob outline
        foreach (var (y, col, name, clipRoad) in new[] {
                     (waterY, Color.clear, "ChunsunLake", true),
                     (groundY - 1.8f, new Color(0.16f, 0.20f, 0.16f), "LakeBasin", false) }) {
            var mk = new MeshKit();
            const float step = 10f;
            int nx = 104, nz = 40;
            var idx = new int[nx + 1, nz + 1];
            for (int j = 0; j <= nz; j++) for (int i = 0; i <= nx; i++)
                idx[i, j] = mk.Vertex(new Vector3(680f - 520f + i * step, y, -1120f - 200f + j * step));
            for (int j = 0; j < nz; j++) for (int i = 0; i < nx; i++) {
                float cx = 680f - 520f + (i + 0.5f) * step, cz = -1120f - 200f + (j + 0.5f) * step;
                if (LakeF(cx, cz) > 1f) continue;
                if (clipRoad && NearRoad(open, cx, cz)) { dropped++; continue; }
                mk.Quad(idx[i, j], idx[i, j + 1], idx[i + 1, j], idx[i + 1, j + 1]);   // +y winding
                if (name == "ChunsunLake") tris += 2;
            }
            Material mat;
            if (name == "ChunsunLake") {
                mat = Urp.Water(new Color(0.10f, 0.42f, 0.45f));
                mat.SetColor("_Deep", new Color(0.008f, 0.11f, 0.17f));
                mat.SetColor("_Shallow", new Color(0.02f, 0.38f, 0.36f));
                mat.SetFloat("_Strength", 0.32f); mat.SetFloat("_Tile", 30f); mat.SetFloat("_Speed", 0.22f);
                mat.SetFloat("_Smooth", 0.97f); mat.SetFloat("_FresnelMax", 0.68f);
            } else mat = Urp.Lit(col, 0f, 0.1f);
            var go = MeshKit.Object(name, mk.Build(name), mat, parent);
            go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        // sloped bank (water edge up to ground) + stone promenade, road-clipped
        Rim(parent, open, 0.995f, 1.05f, waterY - 0.25f, groundY + 0.10f, new Color(0.72f, 0.68f, 0.54f), "LakeBank");
        Rim(parent, open, 1.05f, 1.13f, groundY + 0.10f, groundY + 0.16f, new Color(0.74f, 0.73f, 0.69f), "LakeStonePromenade");
        Debug.Log($"GroundZones lake sunken: ground {groundY:0.0} water {waterY:0.0}, road cells dropped {dropped}");
        return tris;
    }
    static void Rim(Transform parent, OpenRoads open, float f0, float f1, float y0, float y1, Color col, string name) {
        const int seg = 160;
        var mk = new MeshKit();
        var inner = new int[seg]; var outer = new int[seg];
        for (int i = 0; i < seg; i++) {
            float a = i * 6.283185f / seg;
            inner[i] = mk.Vertex(LakePoint(a, f0, y0));
            outer[i] = mk.Vertex(LakePoint(a, f1, y1));
        }
        for (int i = 0; i < seg; i++) {
            int i2 = (i + 1) % seg;
            var c = LakePoint((i + 0.5f) * 6.283185f / seg, (f0 + f1) * 0.5f, 0f);
            if (NearRoad(open, c.x, c.z)) continue;   // never cover a road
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
