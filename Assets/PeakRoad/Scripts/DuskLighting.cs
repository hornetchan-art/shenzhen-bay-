using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Time of day (lan 2026-12-31: 黄昏不加灯 夜晚加; 黄昏别过橙): three modes
// cycled from the pause sheet -- 0 day, 1 dusk (warm low sun only, NO window
// lights), 2 night (dark blue, facade window/shop emissive via _PR_Night).
// Saved in PlayerPrefs; the old dusk.on bool migrates to mode 1.
public partial class PeakRoadGame {
    Light sunLight;
    static bool lightLoaded; static int lightMode;
    public static int LightMode {
        get {
            if (!lightLoaded) {
                lightMode = PlayerPrefs.GetInt("light.mode", PlayerPrefs.GetInt("dusk.on", 0) == 1 ? 1 : 0);
                lightLoaded = true;
            }
            return Mathf.Clamp(lightMode, 0, 2);
        }
        set { lightMode = Mathf.Clamp(value, 0, 2); lightLoaded = true; PlayerPrefs.SetInt("light.mode", lightMode); PlayerPrefs.Save(); }
    }
    public static string LightModeName => LightMode == 1 ? "黄昏" : LightMode == 2 ? "晚间" : "白天";

    Light[] headlights;
    MeshRenderer headlightPool;
    Mesh headlightPoolMesh;
    Vector3[] headlightPoolVerts;
    bool headlightNight;
    const int HeadlightPoolSegs = 12;   // 12 x 3 m strip ahead of the nose
    static readonly System.Collections.Generic.List<MeshRenderer> lampHeadRenderers = new System.Collections.Generic.List<MeshRenderer>();
    static Material lampHeadOnMat, lampHeadOffMat;
    // Night headlights (lan 2027-01-01: 晚上前车灯向前照光): two real
    // spotlights on the player car nose, forward and slightly down, no
    // shadows (perf). Road PBR shader compiles _ADDITIONAL_LIGHTS and the
    // URP asset allows 2 additional lights per object for these.
    void UpdateHeadlights(bool night) {
        if (car == null) return;
        if (headlights == null) {
            headlights = new Light[2];
            for (int i = 0; i < 2; i++) {
                var go = new GameObject(i == 0 ? "HeadlightL" : "HeadlightR");
                go.transform.SetParent(car, false);
                go.transform.localPosition = new Vector3(i == 0 ? -0.65f : 0.65f, 0.68f, 2.15f);
                // shallower tilt + longer throw (lan 2027-01-02: 前车灯要
                // 打到前方可视范围): beam centre lands ~35 m ahead, the
                // cone still covers the near road
                go.transform.localRotation = Quaternion.Euler(4.5f, i == 0 ? -2f : 2f, 0f);
                var l = go.AddComponent<Light>();
                l.type = LightType.Spot;
                l.color = new Color(1f, 0.93f, 0.80f);
                l.intensity = 1800f;
                l.range = 120f;
                l.spotAngle = 54f;
                l.innerSpotAngle = 26f;
                l.shadows = LightShadows.None;
                headlights[i] = l;
            }
            // Ground pool ahead of the nose (same fake as the traffic
            // pools): guarantees the lit patch on the asphalt reads at
            // speed even where the PBR road's additional-light response
            // is weak. NOT a flat ellipse hung on the car any more
            // (lan 2027-01-03: 车灯光斑不会贴着路面 -- on an 8% grade
            // the far end buried itself / floated 2 m+): a 36 m strip
            // in 3 m segments, re-laid every frame on the sampled road
            // surface ahead, bending with the steering (see
            // UpdateHeadlightPool). World-space mesh (render coords =
            // world - origin), night only, one draw.
            headlightPoolVerts = new Vector3[(HeadlightPoolSegs + 1) * 2];
            var poolUv = new Vector2[headlightPoolVerts.Length];
            var poolTris = new int[HeadlightPoolSegs * 6];
            for (int j = 0; j <= HeadlightPoolSegs; j++) {
                float t = (float)j / HeadlightPoolSegs;
                poolUv[j * 2] = new Vector2(0f, t);
                poolUv[j * 2 + 1] = new Vector2(1f, t);
                if (j < HeadlightPoolSegs) {
                    int a = j * 2, o = j * 6;
                    poolTris[o] = a; poolTris[o + 1] = a + 2; poolTris[o + 2] = a + 1;
                    poolTris[o + 3] = a + 1; poolTris[o + 4] = a + 2; poolTris[o + 5] = a + 3;
                }
            }
            headlightPoolMesh = new Mesh { name = "headlight pool strip" };
            headlightPoolMesh.MarkDynamic();
            headlightPoolMesh.vertices = headlightPoolVerts;
            headlightPoolMesh.uv = poolUv;
            headlightPoolMesh.triangles = poolTris;
            headlightPoolMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 80f);
            var tpl = Resources.Load<Material>("PeakRoad/materials/LampPool");
            var mat = new Material(tpl) { name = "player headlight pool" };
            mat.SetColor("_PoolColor", new Color(1f, 0.92f, 0.78f));
            mat.SetFloat("_PoolStrength", 0.45f);
            mat.SetFloat("_Strip", 1f);
            var poolGo = new GameObject("HeadlightPool");
            poolGo.AddComponent<MeshFilter>().sharedMesh = headlightPoolMesh;
            headlightPool = poolGo.AddComponent<MeshRenderer>();
            headlightPool.sharedMaterial = mat;
            headlightPool.shadowCastingMode = ShadowCastingMode.Off;
            headlightPool.receiveShadows = false;
            headlightPool.gameObject.layer = Urp.NoReflectLayer;
        }
        headlightNight = night;
        foreach (var l in headlights) if (l != null) l.enabled = night;
        if (headlightPool != null) headlightPool.enabled = night;
    }

    // Re-lay the headlight ground strip on the road ahead (called from
    // PlaceCar every frame): walk 3 m segments from the nose along the
    // heading, curving with the steering at speed, sample the surface
    // height at the centre and both edges of each cross-section
    // (SurfaceAt: road query at the previous segment's level, so
    // bridges/tunnels keep their deck), and clamp each step to a
    // plausible grade so a sample that lands off the carriageway
    // (junction, verge, the drop beside a bridge) cannot tear the
    // strip down a cliff. Edge heights are clamped near the centre so
    // a guardrail/verge sample cannot spike one side. 13 x 3 samples
    // a frame, no allocations.
    void UpdateHeadlightPool() {
        if (headlightPool == null || headlightPoolMesh == null) return;
        bool show = headlightNight && flyAlt <= 3f && !floatingNow;
        headlightPool.enabled = show;
        if (!show) return;
        float speed = Mathf.Abs(v);
        // path curvature from the steering: geometric at crawl, the
        // grip-capped yaw rate at speed; still at a standstill (the
        // beam points where the nose points until the car moves)
        float curve = speed > 3f ? YawRate(v, SteerInput()) / v
                                 : Mathf.Tan(SteerInput() * 0.55f) / 2.7f * Mathf.Clamp01(speed / 3f);
        curve = Mathf.Clamp(curve, -0.06f, 0.06f);
        const float segLen = 3f;
        float px = x, pz = z, pyaw = yaw;
        float py = y + PeakTrack.RoadLift;   // tyre contact height
        for (int j = 0; j <= HeadlightPoolSegs; j++) {
            float t = (float)j / HeadlightPoolSegs;
            float ahead = 1.6f + j * segLen;               // start at the nose
            if (j > 0) {
                pyaw += curve * segLen;
                px += Mathf.Sin(pyaw) * segLen;
                pz += Mathf.Cos(pyaw) * segLen;
            } else {
                px += Mathf.Sin(pyaw) * ahead;
                pz += Mathf.Cos(pyaw) * ahead;
            }
            float halfW = Mathf.Lerp(1.7f, 4.3f, t);
            var fwd = new Vector2(Mathf.Sin(pyaw), Mathf.Cos(pyaw));
            var right = new Vector2(fwd.y, -fwd.x);
            var centre = new Vector2(px, pz);
            float step = j == 0 ? ahead : segLen;
            float cy = Mathf.Clamp(SurfaceAt(centre, py), py - 0.45f * step, py + 0.45f * step);
            var lp = centre - right * halfW;
            var rp = centre + right * halfW;
            float ly = Mathf.Clamp(SurfaceAt(lp, cy), cy - 0.6f, cy + 0.6f);
            float ry = Mathf.Clamp(SurfaceAt(rp, cy), cy - 0.6f, cy + 0.6f);
            headlightPoolVerts[j * 2] = new Vector3(lp.x, ly + 0.06f, lp.y) - origin;
            headlightPoolVerts[j * 2 + 1] = new Vector3(rp.x, ry + 0.06f, rp.y) - origin;
            py = cy;
        }
        headlightPoolMesh.vertices = headlightPoolVerts;
        // bounds follow the strip (frustum culling must not drop it
        // when the car turns); 26 verts, cheap
        headlightPoolMesh.RecalculateBounds();
    }

    // Landmark towers glow at night (lan 2027-01-02 地标建筑夜间发光,
    // 2027-01-03 窗格发光): the panes are in the shaders now --
    // PeakRoad/LandmarkLit (textured/plain landmark slots) and
    // PeakRoad/GlassFacade (ICC/HKCEC/Elements curtain liner) draw a
    // world-space lit-pane grid off _PR_Night, frame/stone only a faint
    // wash. night28 set URP Lit emission to the whole facade texture,
    // which lit frame and glass together as one yellow sheet; make
    // sure no stray Lit slot under a landmark still does that.
    void UpdateLandmarkGlow(bool night) {
        var seen = new System.Collections.Generic.HashSet<Material>();
        foreach (var nm in new[] { "BankOfChinaTower", "TwoIFC", "OneIFC", "ICC", "Elements",
                                   "HKCEC", "TheHenderson", "PingAnFinanceCentre", "CTower" }) {
            var go = GameObject.Find(nm);
            if (go == null) continue;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials) {
                    if (m == null || !seen.Add(m)) continue;
                    if (!m.HasProperty("_EmissionColor")) continue;
                    m.SetColor("_EmissionColor", Color.black);
                    m.DisableKeyword("_EMISSION");
                }
        }
    }

    void ApplyLighting() {
        int mode = LightMode;
        bool dusk = mode == 1, night = mode == 2;
        if (sunLight != null) {
            sunLight.intensity = night ? 0.95f : dusk ? 1.45f : 1.6f;   // night: moonlight (lan 2027-01-02: 月光再亮)
            sunLight.color = night ? new Color(0.55f, 0.65f, 0.95f)
                           : dusk ? new Color(1f, 0.74f, 0.52f) : new Color(1f, 0.96f, 0.88f);
            sunLight.transform.rotation = Quaternion.Euler(night ? 38f : dusk ? 16f : 48f, 135f, 0f);
        }
        var horizon = night ? new Color(0.05f, 0.08f, 0.16f)
                    : dusk ? new Color(0.86f, 0.68f, 0.58f) : new Color(0.74f, 0.82f, 0.89f);
        if (cam != null) cam.backgroundColor = horizon;
        RenderSettings.ambientSkyColor = night ? new Color(0.22f, 0.27f, 0.40f)
            : dusk ? new Color(0.56f, 0.55f, 0.66f) : new Color(0.78f, 0.84f, 0.92f);
        RenderSettings.ambientEquatorColor = night ? new Color(0.14f, 0.17f, 0.24f)
            : dusk ? new Color(0.60f, 0.54f, 0.48f) : new Color(0.62f, 0.66f, 0.66f);
        RenderSettings.ambientGroundColor = night ? new Color(0.04f, 0.04f, 0.06f)
            : dusk ? new Color(0.34f, 0.30f, 0.27f) : new Color(0.36f, 0.4f, 0.32f);
        RenderSettings.fogColor = horizon;
        var sky = RenderSettings.skybox;
        if (sky != null && sky.HasProperty("_SkyTint")) {
            sky.SetColor("_SkyTint", night ? new Color(0.08f, 0.10f, 0.20f)
                : dusk ? new Color(0.58f, 0.50f, 0.58f) : new Color(0.52f, 0.56f, 0.62f));
            sky.SetColor("_GroundColor", night ? new Color(0.03f, 0.03f, 0.05f)
                : dusk ? new Color(0.42f, 0.36f, 0.33f) : new Color(0.42f, 0.44f, 0.44f));
            sky.SetFloat("_AtmosphereThickness", night ? 0.4f : dusk ? 1.25f : 0.85f);
            sky.SetFloat("_Exposure", night ? 0.55f : dusk ? 1.1f : 1.15f);
            sky.SetFloat("_SunSize", dusk ? 0.05f : 0.035f);
        }
        var profile = Urp.Profile;
        if (profile != null) {
            if (profile.TryGet<Bloom>(out var bloom)) {
                bloom.intensity.Override(night ? 0.8f : dusk ? 0.45f : 0.35f);
                bloom.threshold.Override(night ? 0.6f : dusk ? 0.9f : 1.0f);
            }
            if (profile.TryGet<ColorAdjustments>(out var ca)) {
                ca.postExposure.Override(night ? 0.45f : dusk ? 0.55f : 0.5f);
                ca.saturation.Override(night ? 4f : dusk ? 8f : 8f);
                ca.colorFilter.Override(night ? new Color(0.85f, 0.90f, 1f)
                    : dusk ? new Color(1f, 0.94f, 0.90f) : Color.white);
            }
        }
        // window/shop lights at night only -- dusk is just warm sunlight
        Shader.SetGlobalFloat("_PR_Night", night ? 1f : 0f);
        // street lamp heads lit at night only (lan 2027-01-02: 白天不开路灯)
        if (lampHeadOnMat == null) {
            lampHeadOnMat = MeshKit.Glow(new Color(1f, 0.95f, 0.75f));
            lampHeadOffMat = MeshKit.Lit(new Color(0.55f, 0.56f, 0.58f), 0.4f, 0.4f);
        }
        lampHeadRenderers.RemoveAll(r => r == null);
        foreach (var r in lampHeadRenderers) r.sharedMaterial = night ? lampHeadOnMat : lampHeadOffMat;
        UpdateLandmarkGlow(night);
        UpdateHeadlights(night);
        Debug.Log($"Lighting: mode={mode}");
    }
}
