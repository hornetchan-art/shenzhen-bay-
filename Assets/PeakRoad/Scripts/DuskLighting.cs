using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Dusk mode (lan 2026-12-29: 游戏里可以黄昏吗; 2026-12-30: 黄昏可以亮一点吗
// — brighter exposure/ambient/sky than fix163, still warm): low warm sun, orange fog and
// sky tint, dimmer blue ambient, stronger bloom so lamps / signs / traffic
// lights glow. Pause-sheet switch, saved in PlayerPrefs. Day values are the
// originals from SetupWorld / Urp.SetupCamera, restored exactly when off.
public partial class PeakRoadGame {
    Light sunLight;
    static bool duskLoaded, duskOn;
    public static bool DuskMode {
        get { if (!duskLoaded) { duskOn = PlayerPrefs.GetInt("dusk.on", 0) == 1; duskLoaded = true; } return duskOn; }
        set { duskOn = value; duskLoaded = true; PlayerPrefs.SetInt("dusk.on", value ? 1 : 0); PlayerPrefs.Save(); }
    }

    void ApplyLighting() {
        bool dusk = DuskMode;
        if (sunLight != null) {
            sunLight.intensity = dusk ? 1.8f : 1.6f;
            sunLight.color = dusk ? new Color(1f, 0.55f, 0.28f) : new Color(1f, 0.96f, 0.88f);
            sunLight.transform.rotation = Quaternion.Euler(dusk ? 14f : 48f, 135f, 0f);
        }
        var horizon = dusk ? new Color(0.95f, 0.62f, 0.42f) : new Color(0.74f, 0.82f, 0.89f);
        if (cam != null) cam.backgroundColor = horizon;
        RenderSettings.ambientSkyColor = dusk ? new Color(0.58f, 0.54f, 0.70f) : new Color(0.78f, 0.84f, 0.92f);
        RenderSettings.ambientEquatorColor = dusk ? new Color(0.66f, 0.52f, 0.44f) : new Color(0.62f, 0.66f, 0.66f);
        RenderSettings.ambientGroundColor = dusk ? new Color(0.34f, 0.27f, 0.23f) : new Color(0.36f, 0.4f, 0.32f);
        RenderSettings.fogColor = horizon;
        var sky = RenderSettings.skybox;
        if (sky != null && sky.HasProperty("_SkyTint")) {
            sky.SetColor("_SkyTint", dusk ? new Color(0.62f, 0.44f, 0.56f) : new Color(0.52f, 0.56f, 0.62f));
            sky.SetColor("_GroundColor", dusk ? new Color(0.44f, 0.32f, 0.29f) : new Color(0.42f, 0.44f, 0.44f));
            sky.SetFloat("_AtmosphereThickness", dusk ? 1.6f : 0.85f);
            sky.SetFloat("_Exposure", dusk ? 1.25f : 1.15f);
            sky.SetFloat("_SunSize", dusk ? 0.06f : 0.035f);
        }
        var profile = Urp.Profile;
        if (profile != null) {
            if (profile.TryGet<Bloom>(out var bloom)) {
                bloom.intensity.Override(dusk ? 0.65f : 0.35f);
                bloom.threshold.Override(dusk ? 0.75f : 1.0f);
            }
            if (profile.TryGet<ColorAdjustments>(out var ca)) {
                ca.postExposure.Override(dusk ? 0.65f : 0.5f);
                ca.saturation.Override(dusk ? 16f : 8f);
                ca.colorFilter.Override(dusk ? new Color(1f, 0.88f, 0.78f) : Color.white);
            }
        }
        Shader.SetGlobalFloat("_PR_Night", dusk ? 1f : 0f);   // facade window/shop emissive (no extra draws)
        Debug.Log($"Lighting: dusk={dusk}");
    }
}
