using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Universal Render Pipeline (URP): materials made in code, the built-in "Standard" materials of
// lan's city and the car model converted to URP Lit, and the camera's look - HDR rendering with
// filmic tone mapping, a little bloom and colour grading, a procedural sky, a reflection probe
// that follows the car (reflections of the sky and the surroundings), HDR display output on
// screens that support it, and a frame-rate guard that lowers the render scale if frames drop.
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

    // metallic base coat under a glossy clear coat (PeakRoad/CarPaint)
    public static Material CarPaint(Color c, string name = "paint") =>
        new Material(Template("CarPaint", "PeakRoad/CarPaint")) { color = c, name = name };

    // road surfaces with a CC0 PBR texture set from Resources/PeakRoad/pbr (<set>_color,
    // <set>_normal, <set>_mask); tiling in metres per texture tile; falls back to URP Lit
    public static Material PbrSurface(string set, Color tint, float tiling, float smoothMin, float smoothMax, float normalScale = 1f) {
        var col = Resources.Load<Texture2D>($"PeakRoad/pbr/{set}_color");
        var nrm = Resources.Load<Texture2D>($"PeakRoad/pbr/{set}_normal");
        var mask = Resources.Load<Texture2D>($"PeakRoad/pbr/{set}_mask");
        var t = Template("PBRSurface", "PeakRoad/PBRSurface");
        if (col == null || nrm == null || mask == null || t == null) {
            Debug.LogWarning($"URP: PBR set {set} incomplete, plain material");
            return Lit(tint, 0f, (smoothMin + smoothMax) * 0.5f);
        }
        var m = new Material(t) { color = tint, name = set };
        m.SetTexture("_BaseMap", col); m.SetTexture("_NormalMap", nrm); m.SetTexture("_MaskMap", mask);
        m.SetFloat("_Tiling", tiling); m.SetFloat("_SmoothMin", smoothMin); m.SetFloat("_SmoothMax", smoothMax);
        m.SetFloat("_NormalScale", normalScale);
        return m;
    }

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
    public const int CarLayer = 8;   // the player's car: left out of the reflection probe

    // HDR with ACES tone mapping, bloom on bright highlights (sun glints, lamps), gentle grading;
    // procedural sky with the sun disc
    public static void SetupCamera(Camera cam, Light sun, Color horizon) {
        cam.allowHDR = true;
        cam.allowMSAA = true;                                   // 4x MSAA from the URP asset
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.None;              // MSAA instead of FXAA (sharper)
        data.renderShadows = true;

        Profile = ScriptableObject.CreateInstance<VolumeProfile>();
        var tm = Profile.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.ACES);
        tm.detectPaperWhite.Override(true);                     // HDR output: the screen's own white
        var bloom = Profile.Add<Bloom>(true);
        bloom.threshold.Override(1.0f); bloom.intensity.Override(0.35f); bloom.scatter.Override(0.6f);
        var ca = Profile.Add<ColorAdjustments>(true);
        ca.postExposure.Override(0.5f); ca.contrast.Override(8f); ca.saturation.Override(8f);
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
        ApplyHdr();
        Debug.Log($"URP: HDR output available={HdrAvailable} active={HdrActive} flags={SystemInfo.hdrDisplaySupportFlags}");
    }

    // Reflections of the sky and the surroundings (roads, buildings, trees, traffic) in a cube
    // map around the car, which every lit material samples. Updated about once a second, one
    // cube face per frame (no shadows, nothing beyond 1.5 km), so it costs little per frame.
    public static ReflectionProbe FollowReflections(Transform car) {
        foreach (var t in car.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = CarLayer;
        var probe = new GameObject("CarReflections").AddComponent<ReflectionProbe>();
        probe.mode = ReflectionProbeMode.Realtime;
        probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
        probe.clearFlags = ReflectionProbeClearFlags.Skybox;
        probe.cullingMask = ~(1 << CarLayer);
        probe.resolution = 128;
        probe.hdr = true;
        probe.shadowDistance = 0f;
        probe.nearClipPlane = 0.5f;
        probe.farClipPlane = 1500f;
        probe.size = new Vector3(200000f, 200000f, 200000f);
        probe.gameObject.AddComponent<ReflectionFollow>().Init(probe, car);
        return probe;
    }

    class ReflectionFollow : MonoBehaviour {
        ReflectionProbe probe; Transform car; int id = -1; float next;
        public void Init(ReflectionProbe p, Transform c) { probe = p; car = c; }
        void LateUpdate() {
            if (car == null) return;
            if (id >= 0 && !probe.IsFinishedRendering(id)) return;     // keep the position while rendering
            probe.transform.position = car.position + Vector3.up * 1.2f;
            if (Time.unscaledTime >= next) { id = probe.RenderProbe(); next = Time.unscaledTime + 1f; }
        }
    }

    // ------------------------------------------------------------ HDR display output
    // iOS 16+ on HDR screens (iPhone 13: XDR). The player setting turns it on at start; the HUD
    // button switches it where the platform allows switching while running.
    public static bool HdrAvailable { get { try { return HDROutputSettings.main.available; } catch { return false; } } }
    public static bool HdrActive { get { try { return HDROutputSettings.main.available && HDROutputSettings.main.active; } catch { return false; } } }
    public static bool HdrSwitchable => HdrAvailable && (SystemInfo.hdrDisplaySupportFlags & HDRDisplaySupportFlags.RuntimeSwitchable) != 0;
    public static bool HdrWanted {
        get => PlayerPrefs.GetInt("hdr.output", 1) == 1;
        set { PlayerPrefs.SetInt("hdr.output", value ? 1 : 0); PlayerPrefs.Save(); ApplyHdr(); }
    }
    public static void ApplyHdr() {
        if (!HdrSwitchable) return;
        try {
            var h = HDROutputSettings.main;
            if (h.active != HdrWanted && !h.HDRModeChangeRequested) h.RequestHDRModeChange(HdrWanted);
        } catch (System.Exception e) { Debug.LogWarning("HDR output: " + e.Message); }
    }

    // ------------------------------------------------------------ frame-rate guard
    // The game runs at 60 fps. If more than 1 frame in 10 takes over 20 ms for 2 s, lower the
    // render scale by 0.05 (down to 0.6); after 30 s without dropped frames, raise it again (up to
    // the asset's 0.8).
    static float scaleMax = -1, windowStart, lastDrop;
    static int frames, slow;
    public static float RenderScale => GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset a ? a.renderScale : 1f;

    public static void UpdateFrameGuard() {
        if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset a)) return;
        if (scaleMax < 0) { scaleMax = a.renderScale; windowStart = lastDrop = Time.unscaledTime; }
        float ft = Time.unscaledDeltaTime;
        if (ft > 0.25f) return;                                 // a hitch (teleport, loading), not the GPU
        frames++; if (ft > 0.020f) slow++;
        float now = Time.unscaledTime;
        if (now - windowStart < 2f) return;
        if (slow * 10 > frames && a.renderScale > 0.61f) { a.renderScale = Mathf.Max(0.6f, a.renderScale - 0.05f); lastDrop = now; }
        else if (slow > 0) lastDrop = now;
        else if (now - lastDrop > 30f && a.renderScale < scaleMax - 0.01f) { a.renderScale = Mathf.Min(scaleMax, a.renderScale + 0.05f); lastDrop = now; }
        frames = slow = 0; windowStart = now;
    }

    // for the HUD: " · HDR · 80%"
    public static string QualityTag => (HdrActive ? " · HDR" : "") + $" · {Mathf.RoundToInt(RenderScale * 100)}%";
}
