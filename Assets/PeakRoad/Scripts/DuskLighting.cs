using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Dusk mode (lan 2026-12-29: 游戏里可以黄昏吗): low warm sun, orange fog and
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
            sunLight.intensity = dusk ? 1.35f : 1.6f;
            sunLight.color = dusk ? new Color(1f, 0.55f, 0.28f) : new Color(1f, 0.96f, 0.88f);
            sunLight.transform.rotation = Quaternion.Euler(dusk ? 9f : 48f, 135f, 0f);
        }
        var horizon = dusk ? new Color(0.85f, 0.48f, 0.30f) : new Color(0.74f, 0.82f, 0.89f);
        if (cam != null) cam.backgroundColor = horizon;
        RenderSettings.ambientSkyColor = dusk ? new Color(0.38f, 0.36f, 0.52f) : new Color(0.78f, 0.84f, 0.92f);
        RenderSettings.ambientEquatorColor = dusk ? new Color(0.45f, 0.34f, 0.30f) : new Color(0.62f, 0.66f, 0.66f);
        RenderSettings.ambientGroundColor = dusk ? new Color(0.20f, 0.16f, 0.14f) : new Color(0.36f, 0.4f, 0.32f);
        RenderSettings.fogColor = horizon;
        var sky = RenderSettings.skybox;
        if (sky != null && sky.HasProperty("_SkyTint")) {
            sky.SetColor("_SkyTint", dusk ? new Color(0.45f, 0.30f, 0.42f) : new Color(0.52f, 0.56f, 0.62f));
            sky.SetColor("_GroundColor", dusk ? new Color(0.30f, 0.20f, 0.18f) : new Color(0.42f, 0.44f, 0.44f));
            sky.SetFloat("_AtmosphereThickness", dusk ? 1.6f : 0.85f);
            sky.SetFloat("_Exposure", dusk ? 0.95f : 1.15f);
            sky.SetFloat("_SunSize", dusk ? 0.06f : 0.035f);
        }
        var profile = Urp.Profile;
        if (profile != null) {
            if (profile.TryGet<Bloom>(out var bloom)) {
                bloom.intensity.Override(dusk ? 0.65f : 0.35f);
                bloom.threshold.Override(dusk ? 0.75f : 1.0f);
            }
            if (profile.TryGet<ColorAdjustments>(out var ca)) {
                ca.postExposure.Override(dusk ? 0.35f : 0.5f);
                ca.saturation.Override(dusk ? 16f : 8f);
                ca.colorFilter.Override(dusk ? new Color(1f, 0.88f, 0.78f) : Color.white);
            }
        }
        Debug.Log($"Lighting: dusk={dusk}");
    }
}
