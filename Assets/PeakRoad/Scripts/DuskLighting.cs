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
            // ground pool ahead of the nose (same fake as the traffic
            // pools): guarantees the lit patch on the asphalt reads at
            // speed even where the PBR road's additional-light response
            // is weak; 30 m long, 8 m wide, night only
            var pool = new MeshKit();
            int pc = pool.Vertex(new Vector3(0, 0.08f, 16f), new Vector2(0.5f, 0.5f));
            for (int j = 0; j <= 24; j++) {
                float a = Mathf.PI * 2 * j / 24;
                pool.Vertex(new Vector3(Mathf.Cos(a) * 4f, 0.08f, 16f + Mathf.Sin(a) * 15f),
                            new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
                if (j > 0) pool.Tri(pc, pc + j, pc + j + 1);
            }
            var tpl = Resources.Load<Material>("PeakRoad/materials/LampPool");
            var mat = new Material(tpl) { name = "player headlight pool" };
            mat.SetColor("_PoolColor", new Color(1f, 0.92f, 0.78f));
            mat.SetFloat("_PoolStrength", 0.50f);
            headlightPool = MeshKit.Object("HeadlightPool", pool.Build("headlight pool", false), mat, car)
                .GetComponent<MeshRenderer>();
            headlightPool.shadowCastingMode = ShadowCastingMode.Off;
            headlightPool.receiveShadows = false;
            headlightPool.gameObject.layer = Urp.NoReflectLayer;
        }
        foreach (var l in headlights) if (l != null) l.enabled = night;
        if (headlightPool != null) headlightPool.enabled = night;
    }

    // Landmark towers glow at night (lan 2027-01-02: 地标建筑夜间发光):
    // their URP Lit materials (IFC/Henderson inner/BOC/Ping An/C tower
    // textured, ICC/HKCEC/Elements frame+stone plain) get emission --
    // textured slots emit their own facade texture warm (lit windows /
    // floodlight), plain slots emit their colour at half strength. The
    // curtain-wall liner and glass shells glow in their shaders via
    // _PR_Night. Collected fresh on every lighting change so a landmark
    // rebuild (VerifyLandmarks) is covered; _EMISSION variant survives
    // stripping via the LampHead template (see Urp.LitNormal note).
    void UpdateLandmarkGlow(bool night) {
        var seen = new System.Collections.Generic.HashSet<Material>();
        foreach (var nm in new[] { "BankOfChinaTower", "TwoIFC", "OneIFC", "ICC", "Elements",
                                   "HKCEC", "TheHenderson", "PingAnFinanceCentre", "CTower" }) {
            var go = GameObject.Find(nm);
            if (go == null) continue;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) {
                foreach (var m in r.sharedMaterials) {
                    if (m == null || !seen.Add(m)) continue;
                    if (!m.HasProperty("_EmissionColor")) continue;
                    if (!night) {
                        m.SetColor("_EmissionColor", Color.black);
                        m.DisableKeyword("_EMISSION");
                        continue;
                    }
                    var tex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
                    if (tex != null) {
                        m.SetTexture("_EmissionMap", tex);
                        m.SetColor("_EmissionColor", new Color(1f, 0.85f, 0.62f) * 0.55f);
                    } else {
                        m.SetTexture("_EmissionMap", null);
                        var c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.color;
                        m.SetColor("_EmissionColor",
                            new Color(c.r, c.g, c.b) * 0.45f + new Color(0.10f, 0.07f, 0.03f));
                    }
                    m.EnableKeyword("_EMISSION");
                }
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
