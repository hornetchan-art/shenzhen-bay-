using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Universal Render Pipeline (URP): materials made in code, the built-in "Standard" materials of
// lan's city and the car model converted to URP Lit, and the camera's look - HDR rendering with
// filmic tone mapping, a little bloom and colour grading, a procedural sky and a reflection probe
// (sky reflections on the car paint and glass).
// Materials made in code start from templates in Resources/PeakRoad/materials, so their shaders
// (and the variants the templates use) are in the player build.
public static class Urp {
    static readonly Dictionary<string, Material> templates = new Dictionary<string, Material>();

    static Material Template(string name, string shader) {
        if (!templates.TryGetValue(name, out var t) || t == null) {
            t = Resources.Load<Material>("PeakRoad/materials/" + name);
            if (t == null) {
                var s = Shader.Find(shader);
                if (s != null) t = new Material(s);
                Debug.LogWarning($"URP: material template {name} missing" + (s == null ? ", shader " + shader + " missing too" : ""));
            }
            templates[name] = t;
        }
        return t;
    }

    // physically based (URP Lit): colour, metalness, smoothness
    public static Material Lit(Color c, float metallic = 0f, float smooth = 0.3f) {
        var m = new Material(Template("UrpLit", "Universal Render Pipeline/Lit")) { color = c };
        m.SetFloat("_Metallic", metallic); m.SetFloat("_Smoothness", smooth);
        return m;
    }

    // unlit colour, optionally textured (photos that already contain their light)
    public static Material Unlit(Color c, Texture tex = null) {
        var m = new Material(Template("UrpUnlit", "Universal Render Pipeline/Unlit")) { color = c };
        if (tex != null) m.mainTexture = tex;
        return m;
    }

    public static Material CarGlass() => new Material(Template("CarGlass", "PeakRoad/CarGlass"));

    // gloss on either pipeline's lit material (URP Lit _Smoothness, Standard _Glossiness)
    public static void SetSurface(Material m, float metallic, float smooth) {
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
    }

    // ------------------------------------------------------------ built-in Standard -> URP Lit
    static readonly Dictionary<Material, Material> converted = new Dictionary<Material, Material>();

    public static bool IsStandard(Material m) => m != null && m.shader != null && m.shader.name == "Standard";

    // the same colour, texture (with tiling), smoothness and metalness in URP Lit
    public static Material FromStandard(Material s) {
        if (converted.TryGetValue(s, out var u) && u != null) return u;
        u = new Material(Template("UrpLit", "Universal Render Pipeline/Lit")) { name = s.name };
        u.color = s.HasProperty("_Color") ? s.GetColor("_Color") : Color.white;
        if (s.HasProperty("_MainTex") && s.GetTexture("_MainTex") != null) {
            u.mainTexture = s.GetTexture("_MainTex");
            u.mainTextureScale = s.GetTextureScale("_MainTex");
            u.mainTextureOffset = s.GetTextureOffset("_MainTex");
        }
        SetSurface(u, s.HasProperty("_Metallic") ? s.GetFloat("_Metallic") : 0f, s.HasProperty("_Glossiness") ? s.GetFloat("_Glossiness") : 0.5f);
        converted[s] = u;
        return u;
    }

    // every Standard material under root -> URP Lit (shared: one URP material per original)
    public static int ConvertStandard(GameObject root) {
        if (root == null) return 0;
        int n = 0;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) {
            var ms = r.sharedMaterials; bool changed = false;
            for (int i = 0; i < ms.Length; i++) if (IsStandard(ms[i])) { ms[i] = FromStandard(ms[i]); changed = true; n++; }
            if (changed) r.sharedMaterials = ms;
        }
        return n;
    }

    // ------------------------------------------------------------ the camera's look
    public static VolumeProfile Profile { get; private set; }

    // HDR with ACES tone mapping, bloom on bright highlights (sun glints, lamps), gentle grading;
    // procedural sky with the sun disc; a reflection probe of the sky for every object
    public static void SetupCamera(Camera cam, Light sun, Color horizon) {
        cam.allowHDR = true;
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
        data.renderShadows = true;

        Profile = ScriptableObject.CreateInstance<VolumeProfile>();
        var tm = Profile.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.ACES);
        var bloom = Profile.Add<Bloom>(true);
        bloom.threshold.Override(1.0f); bloom.intensity.Override(0.35f); bloom.scatter.Override(0.6f);
        var ca = Profile.Add<ColorAdjustments>(true);
        ca.postExposure.Override(0.35f); ca.contrast.Override(8f); ca.saturation.Override(8f);
        var vol = new GameObject("PostProcessing").AddComponent<Volume>();
        vol.isGlobal = true; vol.priority = 1; vol.sharedProfile = Profile;

        var skyShader = Shader.Find("Skybox/Procedural");
        if (skyShader != null) {
            var sky = new Material(skyShader);
            sky.SetFloat("_SunDisk", 2f); sky.EnableKeyword("_SUNDISK_HIGH_QUALITY");   // sun disc with halo
            sky.SetFloat("_SunSize", 0.035f);
            sky.SetFloat("_SunSizeConvergence", 6f);
            sky.SetFloat("_AtmosphereThickness", 0.85f);
            sky.SetColor("_SkyTint", new Color(0.52f, 0.56f, 0.62f));
            sky.SetColor("_GroundColor", new Color(0.42f, 0.44f, 0.44f));
            sky.SetFloat("_Exposure", 1.15f);
            RenderSettings.skybox = sky;
            RenderSettings.sun = sun;
            cam.clearFlags = CameraClearFlags.Skybox;
        } else Debug.LogWarning("URP: Skybox/Procedural missing, solid sky colour");
        RenderSettings.fogColor = horizon;

        // reflections: the sky (and sun) in a cube map every lit material samples; sky only, so
        // rendering it costs almost nothing
        var probe = new GameObject("SkyReflection").AddComponent<ReflectionProbe>();
        probe.mode = ReflectionProbeMode.Realtime;
        probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
        probe.clearFlags = ReflectionProbeClearFlags.Skybox;
        probe.cullingMask = 0;
        probe.resolution = 128;
        probe.hdr = true;
        probe.size = new Vector3(200000f, 200000f, 200000f);
        probe.RenderProbe();
    }
}
