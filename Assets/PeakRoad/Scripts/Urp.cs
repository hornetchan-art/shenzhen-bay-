using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Universal Render Pipeline (URP): materials made in code, the built-in "Standard" materials of
// lan's city and the car model converted to URP Lit, and the camera's look - HDR rendering with
// filmic tone mapping, a little bloom and colour grading, a procedural sky, a reflection probe
// that follows the car (reflections of the sky and the surroundings), HDR display output on
// screens that support it, and a frame-rate guard that steps the quality down if frames drop.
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

    // URP Lit with a normal map. The _NORMALMAP variant must exist on a
    // template material in Resources or the player build strips it and the
    // mesh renders solid magenta (Henderson fix48: ConvertOriginalMaterials
    // enabled _NORMALMAP on a plain UrpLit copy, no included material used
    // that variant, whole tower pink on device). Same pattern as _EMISSION
    // surviving via the LampHead template.
    public static Material LitNormal(Color c, float metallic, float smooth, Texture normal) {
        var m = new Material(Template("UrpLitNormal", "Universal Render Pipeline/Lit")) { color = c };
        m.SetFloat("_Metallic", metallic); m.SetFloat("_Smoothness", smooth);
        if (normal != null && m.HasProperty("_BumpMap")) {
            m.SetTexture("_BumpMap", normal);
            m.EnableKeyword("_NORMALMAP");
        } else m.DisableKeyword("_NORMALMAP");
        return m;
    }

    // unlit colour, optionally textured (photos that already contain their light)
    public static Material Unlit(Color c, Texture tex = null) {
        var m = new Material(Template("UrpUnlit", "Universal Render Pipeline/Unlit")) { color = c };
        if (tex != null) m.mainTexture = tex;
        return m;
    }

    public static Material CarGlass() => new Material(Template("CarGlass", "PeakRoad/CarGlass"));

    // traffic-light lamps: cycle state from _Time.y + uv1 phase/kind
    public static Material TrafficLamp() => new Material(Template("TrafficLamp", "PeakRoad/TrafficLamp"));

    // The Henderson transparent glass shell: alpha 0.06 face-on, fresnel to 0.88
    public static Material HendersonGlass() => new Material(Template("HendersonGlass", "PeakRoad/HendersonGlass"));

    // Dark fresnel glass alpha 0.5 face-on (lan 2026-12-29): e6 taxi
    // rear glass, procedural traffic glass, ICC/HKCEC landmark glass.
    // Fresnel to 1.0, Cull Off single-sided shell
    public static Material E6Glass() => new Material(Template("E6Glass", "PeakRoad/E6Glass"));

    // inside tunnels: lit by the tunnel lamps only (PeakRoad/Tunnel); texture on mesh UVs (null: white)
    public static Material Tunnel(Texture tex, float gloss) {
        var m = new Material(Template("Tunnel", "PeakRoad/Tunnel")) { name = "tunnel" };
        if (tex != null) m.SetTexture("_BaseMap", tex);
        m.SetFloat("_Gloss", gloss);
        return m;
    }

    // traffic vehicles: colour and surface per vertex (PeakRoad/Vehicle, VehicleModels)
    public static Material Vehicle() => new Material(Template("Vehicle", "PeakRoad/Vehicle")) { name = "traffic" };

    // Shenzhen e6 taxi near model: livery texture, parts as material submeshes
    // (0 body, 1 front wheels, 2 rear wheels, 3 rear glass, 4 plates),
    // wheels rotated in the vertex shader by _WheelAngle (Traffic
    // property block). The FBX geometry is baked in Unity frame (front +z);
    // unitScale from the imported bounds matches mesh-local units.
    public static Material E6Taxi(Texture tex, int part, float unitScale) =>
        TaxiModel(tex, part, unitScale, 1.3826f, 1.3640f, 0.3402f, 0.3424f, "e6 taxi part ");

    // same shader for the Hong Kong taxi near model (3 submeshes:
    // body/wheelF/wheelR; its own measured axles/hub, lan 2026-12-28).
    // Solid-colour paint + paintmask (lan 2026-12-29): livery colour is
    // _PaintColor/_PaintAmount set per spawn in Traffic.Dress.
    public static Material HkTaxi(Texture tex, Texture paintMask, int part, float unitScale) =>
        TaxiModel(tex, part, unitScale, 1.4527f, 1.2447f, 0.2878f, 0.2878f, "hk taxi part ", paintMask);

    static Material TaxiModel(Texture tex, int part, float unitScale,
                              float axleF, float axleR, float hubF, float hubR, string name,
                              Texture paintMask = null) {
        var m = new Material(Template("E6Taxi", "PeakRoad/E6Taxi")) { name = name + part };
        if (tex != null) { m.SetTexture("_BaseMap", tex); m.mainTexture = tex; }
        if (paintMask != null) m.SetTexture("_PaintMask", paintMask);
        m.SetFloat("_Part", part); m.SetFloat("_UnitScale", unitScale);
        m.SetFloat("_AxleF", axleF); m.SetFloat("_AxleR", axleR);
        m.SetFloat("_HubF", hubF); m.SetFloat("_HubR", hubR);
        return m;
    }

    // metallic base coat under a glossy clear coat (PeakRoad/CarPaint)
    public static Material CarPaint(Color c, string name = "paint") =>
        new Material(Template("CarPaint", "PeakRoad/CarPaint")) { color = c, name = name };

    // BaySpeed own cars: 4K base-colour map + paint mask, recoloured only inside the
    // mask (PeakRoad/CarPaintMask); CarPaint.Apply sets colour/amount from the swatches
    public static Material CarPaintMask(Texture tex, Texture mask, float paintLum) {
        var m = new Material(Template("CarPaintMask", "PeakRoad/CarPaintMask")) { name = "paint" };
        if (tex != null) m.SetTexture("_BaseMap", tex);
        if (mask != null) m.SetTexture("_PaintMask", mask);
        m.SetFloat("_PaintLum", paintLum);
        return m;
    }

    // imported-car paint: same shader, mask derived from the texture itself
    // (no per-car mask exists for a file the player brought in)
    public static Material CarPaintAuto(Texture tex, string name) {
        var m = CarPaintMask(tex, null, 0.80f);
        m.name = name;
        m.SetFloat("_AutoMask", 1f);
        return m;
    }

    // procedural ground (PeakRoad/TerrainBlend): grass/forest blended into rock
    // on slopes, vertex colour = tint + rock amount; replaces the satellite image
    public static Material Terrain() {
        var m = new Material(Template("TerrainBlend", "PeakRoad/TerrainBlend")) { name = "ground" };
        m.SetTexture("_Ground", Resources.Load<Texture2D>("PeakRoad/textures/ground_forest"));
        m.SetTexture("_Ground2", Resources.Load<Texture2D>("PeakRoad/textures/ground_grass"));
        m.SetTexture("_Rock", Resources.Load<Texture2D>("PeakRoad/textures/rock"));
        m.SetFloat("_Scale", 14f);
        GroundZones.Apply(m);
        return m;
    }

    // sea water with wind waves (PeakRoad/Water, wave normal map Resources/PeakRoad/pbr/sea_normal);
    // falls back to a plain glossy colour
    public static Material Water(Color fallback) {
        var t = Template("Water", "PeakRoad/Water");
        var nrm = Resources.Load<Texture2D>("PeakRoad/pbr/sea_normal");
        if (t == null || nrm == null) { Debug.LogWarning("URP: water material or wave map missing"); return Lit(fallback, 0f, 0.9f); }
        var m = new Material(t) { name = "sea" };
        m.SetTexture("_NormalMap", nrm);
        // plan-image water: brighter turquoise body, strong sky reflection
        m.SetColor("_Deep", new Color(0.006f, 0.09f, 0.16f));
        m.SetColor("_Shallow", new Color(0.02f, 0.34f, 0.34f));
        m.SetFloat("_Smooth", 0.95f); m.SetFloat("_FresnelMax", 0.65f);
        GroundZones.Apply(m);
        return m;
    }

    // Blue glass curtain walls (PeakRoad/GlassFacade, procedural mullions and panels, no UVs needed:
    // vertex colour = tint, uv1 = building centre). Not used at the moment - the buildings use the
    // facade texture array (Facades) - and kept for later. fade: the building has a photomesh model
    // and dithers into it (PR_FADE); twoSided: for walls drawn from both sides
    public static Material GlassFacade(bool fade, bool twoSided = false) {
        var m = new Material(Template("GlassFacade", "PeakRoad/GlassFacade")) { name = "glass facade" };
        m.SetFloat("_Fade", fade ? 1f : 0f);
        if (fade) m.EnableKeyword("PR_FADE"); else m.DisableKeyword("PR_FADE");
        if (twoSided) m.SetFloat("_Cull", 0f);
        return m;
    }

    // road surfaces with a CC0 PBR texture set from Resources/PeakRoad/pbr (<set>_color,
    // <set>_normal, <set>_mask); tiling in metres per texture tile; falls back to URP Lit
    // Speed-triggered mip bias (lan rule: 100 km/h half, 200 half again, gradual):
    // asphalt+concrete sets register here, bias 0 at low speed, +1 by 120, +2 by 220.
    static readonly List<Texture2D> roadMipTex = new List<Texture2D>();
    static float roadMipKmh, roadMipBias = -1f;
    public static void UpdateRoadMipBias(float kmh) {
        roadMipKmh = Mathf.Lerp(roadMipKmh, kmh, 1f - Mathf.Exp(-Time.unscaledDeltaTime / 0.5f));
        float b = Mathf.Clamp01((roadMipKmh - 80f) / 40f) + Mathf.Clamp01((roadMipKmh - 180f) / 40f);
        if (Mathf.Abs(b - roadMipBias) < 0.01f) return;
        roadMipBias = b;
        foreach (var tx in roadMipTex) if (tx != null) tx.mipMapBias = b;
    }
    public static Material PbrSurface(string set, Color tint, float tiling, float smoothMin, float smoothMax, float normalScale = 1f, bool garageClipBox = true, float mipBias = 0f) {
        var col = Resources.Load<Texture2D>($"PeakRoad/pbr/{set}_color");
        var nrm = Resources.Load<Texture2D>($"PeakRoad/pbr/{set}_normal");
        var mask = Resources.Load<Texture2D>($"PeakRoad/pbr/{set}_mask");
        if (mipBias != 0f) foreach (var tx in new[] { col, nrm, mask }) if (tx != null && !roadMipTex.Contains(tx)) { tx.mipMapBias = 0f; roadMipTex.Add(tx); }
        var t = Template("PBRSurface", "PeakRoad/PBRSurface");
        if (col == null || nrm == null || mask == null || t == null) {
            Debug.LogWarning($"URP: PBR set {set} incomplete, plain material");
            return Lit(tint, 0f, (smoothMin + smoothMax) * 0.5f);
        }
        var m = new Material(t) { color = tint, name = set };
        m.SetTexture("_BaseMap", col); m.SetTexture("_NormalMap", nrm); m.SetTexture("_MaskMap", mask);
        m.SetFloat("_Tiling", tiling); m.SetFloat("_SmoothMin", smoothMin); m.SetFloat("_SmoothMax", smoothMax);
        m.SetFloat("_NormalScale", normalScale);
        m.SetFloat("_GarageClipBox", garageClipBox ? 1f : 0f);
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
    public const int CarLayer = 8;        // the player's car: left out of the reflection probe
    public const int NoReflectLayer = 9;  // small or many things (trees, traffic, lamps, markings, photomesh tiles): not in reflections
    public static void NoReflect(GameObject go) { if (go != null) foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = NoReflectLayer; }

    // HDR with ACES tone mapping, bloom on bright highlights (sun glints, lamps), gentle grading;
    // procedural sky with the sun disc
    public static void SetupCamera(Camera cam, Light sun, Color horizon) {
        cam.allowHDR = true;
        cam.allowMSAA = true;                                   // 4x MSAA from the URP asset
        FitMsaa();
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.None;              // MSAA instead of FXAA (sharper)
        data.renderShadows = true;

        Profile = ScriptableObject.CreateInstance<VolumeProfile>();
        var tm = Profile.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.ACES);
        tm.detectPaperWhite.Override(true);                     // HDR output: the screen's own white
        var bloom = Profile.Add<Bloom>(true);
        bloom.threshold.Override(1.0f); bloom.intensity.Override(0.35f); bloom.scatter.Override(0.6f);
        // from a quarter of the screen, 5 steps: a wide, soft glow at a quarter of the cost of
        // starting at half size (the bloom passes are memory traffic on the phone's GPU)
        bloom.downscale.Override(BloomDownscaleMode.Quarter); bloom.maxIterations.Override(5);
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
        ApplyDetail();
        Debug.Log($"URP: HDR output available={HdrAvailable} active={HdrActive} flags={SystemInfo.hdrDisplaySupportFlags}");
    }

    // No MSAA in the iOS Simulator: its GPU has no MSAA on float targets ("Has Float MSAA: 0"), and
    // with HDR and 4x every URP render pass failed there ("Attachment 0 was created with 1 samples
    // but 4 samples were requested"). SystemInfo.GetRenderTextureSupportedMSAASampleCount still said
    // 4x, so it goes by the GPU's name. Phones keep 4x. Before the first scene (the menu renders too).
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void FitMsaa() {
        if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset a) || a.msaaSampleCount <= 1) return;
        string gpu = SystemInfo.graphicsDeviceName ?? "";
        if (gpu.IndexOf("simulator", System.StringComparison.OrdinalIgnoreCase) < 0) return;
        Debug.Log($"URP: no MSAA on {gpu} (was {a.msaaSampleCount}x)");
        a.msaaSampleCount = 1;
    }

    // Reflections of the sky and the surroundings (ground, roads, buildings) in a cube map around
    // the car, which every lit material samples. One cube face per frame, no shadows, nothing beyond
    // 700 m and none of the small or many things (trees, traffic, lamps, markings, photomesh
    // tiles); a new cube map every 3 s, or 1 s after moving 120 m. On Hong Kong Island the probe
    // of every 1.5 s with everything up to 1 km cost the phone too much.
    public static bool ReflectionsLive = true;   // the frame guard stops the updates on its lower rungs
    public static ReflectionProbe FollowReflections(Transform car) {
        foreach (var t in car.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = CarLayer;
        var probe = new GameObject("CarReflections").AddComponent<ReflectionProbe>();
        probe.mode = ReflectionProbeMode.Realtime;
        probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
        probe.clearFlags = ReflectionProbeClearFlags.Skybox;
        probe.cullingMask = ~((1 << CarLayer) | (1 << NoReflectLayer));
        probe.resolution = 128;
        probe.hdr = true;
        probe.shadowDistance = 0f;
        probe.nearClipPlane = 0.5f;
        probe.farClipPlane = 700f;
        probe.size = new Vector3(200000f, 200000f, 200000f);
        probe.gameObject.AddComponent<ReflectionFollow>().Init(probe, car);
        return probe;
    }

    class ReflectionFollow : MonoBehaviour {
        ReflectionProbe probe; Transform car; int id = -1; float next; Vector3 last; bool first = true;
        public void Init(ReflectionProbe p, Transform c) { probe = p; car = c; }
        void LateUpdate() {
            if (car == null) return;
            if (id >= 0 && !probe.IsFinishedRendering(id)) return;     // keep the position while rendering
            float now = Time.unscaledTime;
            var at = car.position + Vector3.up * 1.2f;
            bool moved = (at - last).sqrMagnitude > 200f * 200f;
            if (first || (ReflectionsLive && now >= next - (moved ? 2f : 0f))) {
                probe.transform.position = at; last = at; first = false;
                id = probe.RenderProbe(); next = now + 6f;   // fix175: cubemap swap pop every 3 s read as flicker on glass
            }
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
    // Frame rate is never capped (fix177/fix188, lan: 不用限60帧，能跑多少跑多少):
    // targetFrameRate stays -1 at every thermal state, no 30 fps cap; the guard
    // only sheds GPU/CPU load (MSAA, detail, reflections, shadow distance),
    // never render scale below 80 % and never the frame rate itself.
    // fix188 root cause of the fix184 30 fps: vsync halves to 30, so the full
    // frame reads ~33 ms and GPU 17-23 ms looked "mostly idle" (<60 % of full),
    // SystemCapped stayed true and the guard never left rung 0 (80 %/4x/HDR,
    // shadows 90 m, reflections live, street props culled at 900 m). Idle now
    // needs real headroom on both sides (<12 ms); GPU over 15 ms is GPU-bound
    // whatever fraction of a vsync-stretched frame it is.
    // Detail 1 / 2: photomesh buildings to 750 / 550 m (the boxes beyond), forest, street trees,
    // lamps, lane markings and traffic cars at 75 / 55 % (Detail, DetailScale, PhotoFar).
    struct Rung { public float scale; public int msaa, detail; public bool reflections, cpu; public float shadows; }
    // scale pinned at 0.80 on every rung (never below 80 %); load is shed
    // through MSAA, detail distance, reflections and shadow distance instead
    static readonly Rung[] Ladder = {
        new Rung { scale = 0.80f, msaa = 4, detail = 0, reflections = true,  shadows = 90f },
        new Rung { scale = 0.80f, msaa = 2, detail = 0, reflections = true,  shadows = 75f },
        new Rung { scale = 0.80f, msaa = 2, detail = 1, reflections = true,  shadows = 60f, cpu = true },
        new Rung { scale = 0.80f, msaa = 2, detail = 1, reflections = false, shadows = 60f, cpu = true },
        new Rung { scale = 0.80f, msaa = 1, detail = 2, reflections = false, shadows = 50f, cpu = true },
        new Rung { scale = 0.80f, msaa = 1, detail = 2, reflections = false, shadows = 40f },
        new Rung { scale = 0.80f, msaa = 1, detail = 2, reflections = false, shadows = 40f },
    };
    public static int Level { get; private set; }
    public static int Detail { get; private set; }
    public static float DetailScale => Detail == 0 ? 1f : Detail == 1 ? 0.75f : 0.55f;
    // where the photomesh buildings end and the boxes take over again (PeakRoad/BuildingNear, BuildingFar)
    public static float PhotoFar => Detail == 0 ? 1000f : Detail == 1 ? 750f : 550f;
    static readonly int PhotoFarId = Shader.PropertyToID("_PR_PhotoFar");
    public static void ApplyDetail() => Shader.SetGlobalFloat(PhotoFarId, PhotoFar);
    public static void SetDetailForTest(int d) { Detail = Mathf.Clamp(d, 0, 2); ApplyDetail(); }

    static float windowStart, lastChange = -1;
    static int dropStreak;   // consecutive slow windows before a rung drop (fix170)
    static int frames, slow, timed;
    static float scaleMax = -1, shadowMax = 90f; static int msaaMax = 4;
    static double cpuSum, gpuSum, fullSum;
    static readonly FrameTiming[] timing = new FrameTiming[1];
    public static float CpuMs { get; private set; }     // averages over the last 2 s
    public static float GpuMs { get; private set; }
    public static string Bound { get; private set; } = "";
    public static bool SystemCapped { get; private set; }   // slow frames with CPU and GPU mostly idle
    public static float RenderScale => GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset a ? a.renderScale : 1f;
    public static int Msaa => GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset a ? a.msaaSampleCount : 1;

#if UNITY_IOS && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")] static extern int PR_ThermalState();
    [System.Runtime.InteropServices.DllImport("__Internal")] static extern int PR_LowPowerMode();
#else
    static int PR_ThermalState() => 0;
    static int PR_LowPowerMode() => 0;
#endif
    static float thermalNext; static int thermal; static bool lowPower;
    static void ReadDevice() {
        if (Time.unscaledTime < thermalNext) return;
        thermalNext = Time.unscaledTime + 2f;
        try { thermal = PR_ThermalState(); lowPower = PR_LowPowerMode() != 0; } catch { thermal = 0; lowPower = false; }
    }
    public static int Thermal { get { ReadDevice(); return thermal; } }
    public static bool LowPower { get { ReadDevice(); return lowPower; } }   // iOS Low Power Mode
    public static string ThermalName => Thermal switch { 0 => "正常", 1 => "温热", 2 => "很热", _ => "过热" };

    static void Apply(UniversalRenderPipelineAsset a, int level) {
        var r = Ladder[level];
        Level = level;
        a.renderScale = Mathf.Min(scaleMax, r.scale);
        a.msaaSampleCount = Mathf.Min(msaaMax, r.msaa);
        a.shadowDistance = Mathf.Min(shadowMax, r.shadows);
        ReflectionsLive = r.reflections;
        if (Detail != r.detail) { Detail = r.detail; ApplyDetail(); }
        Debug.Log($"URP: quality rung {level} (scale {a.renderScale:0.00}, MSAA {a.msaaSampleCount}x, detail {Detail}, reflections {ReflectionsLive}, shadows {a.shadowDistance:0} m; {Bound} {CpuMs:0.0}/{GpuMs:0.0} ms, thermal {Thermal})");
    }

    static int fpsWanted = -1;
    public static void UpdateFrameGuard() {
        if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset a)) return;
        float now = Time.unscaledTime;
        if (scaleMax < 0) { scaleMax = a.renderScale; msaaMax = a.msaaSampleCount; shadowMax = a.shadowDistance; windowStart = lastChange = now; fpsWanted = Application.targetFrameRate; }
        FrameTimingManager.CaptureFrameTimings();
        if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].cpuFrameTime > 0) {
            var t = timing[0];
            cpuSum += System.Math.Max(t.cpuMainThreadFrameTime, t.cpuRenderThreadFrameTime);
            gpuSum += t.gpuFrameTime; fullSum += t.cpuFrameTime; timed++;
        }
        float ft = Time.unscaledDeltaTime;
        if (ft > 0.25f) return;                                 // a hitch (teleport, loading)
        int target = Application.targetFrameRate > 0 ? Application.targetFrameRate : 60;
        frames++; if (ft > 1.2f / target) slow++;              // 60 fps: over 20 ms; 30 fps: over 40 ms
        if (now - windowStart < 2f) return;
        // the limit, as in Unity's FrameTiming example: within 20 % of the whole frame time
        bool cpuLimit = false, idle = false;
        if (timed > 0) {
            CpuMs = (float)(cpuSum / timed); GpuMs = (float)(gpuSum / timed);
            float full = (float)(fullSum / timed), near = full * 0.8f;
            bool gpuLimit = GpuMs <= 0 || GpuMs > 15f || (GpuMs > near && CpuMs < near);   // no GPU time: assume the GPU
            cpuLimit = GpuMs > 0 && GpuMs <= 15f && CpuMs > near && GpuMs < near;
            // fix188: fraction-of-full misreads a vsync-halved 30 fps frame
            // (full ~33 ms, GPU 17-23 ms) as idle; idle needs both sides
            // under 12 ms, i.e. real headroom against a 60 fps budget
            idle = GpuMs > 0 && CpuMs < 12f && GpuMs < 12f && full > 22f;
            Bound = cpuLimit ? "CPU" : gpuLimit ? "GPU" : "";
        }
        cpuSum = gpuSum = fullSum = 0; timed = 0;
        int heat = Thermal;
        int floor = heat >= 3 ? 5 : heat >= 2 ? 3 : 0;
        // never cap the frame rate (lan fix188: 能跑多少跑多少), not even
        // at critical thermal - the rung floor sheds the load instead
        if (Application.targetFrameRate != -1) Application.targetFrameRate = -1;
        bool dropping = slow * 10 > frames;
        SystemCapped = dropping && idle;
        // fix177 (lan: 不用锁画质和之前一样): the rung guard is back, as
        // before fix175's lock, but with stronger anti-flicker hysteresis
        // than fix170 - a drop needs 3 consecutive slow windows (6 s) and
        // at least 10 s since the last change, climbing back needs 30 s
        // clean plus real CPU/GPU headroom. Rung changes move scale/MSAA/
        // detail/shadows together, so they must be rare and one-way for a
        // while, never yoyo (that was the whole-scene flicker). Thermal
        // floors (serious rung 3, critical rung 5) still apply at once.
        int level = Level;
        dropStreak = dropping && !SystemCapped ? dropStreak + 1 : 0;
        if (dropping && !SystemCapped && dropStreak >= (GpuMs > 20f ? 2 : 3) && now - lastChange >= 10f) {
            int next = level + 1;
            if (cpuLimit) while (next < Ladder.Length && !Ladder[next].cpu) next++;   // pixels are not the problem
            if (next < Ladder.Length) level = next;
            lastChange = now; dropStreak = 0;
        } else if (slow > 0) lastChange = now;
        else if (now - lastChange > 30f && level > floor && CpuMs < 11f && GpuMs < 11f) { level--; lastChange = now; }
        level = Mathf.Max(level, floor);
        if (level != Level) Apply(a, level);
        frames = slow = 0; windowStart = now;
    }

    // ------------------------------------------------------------ render statistics (HUD, CI)
    // Unity's rendering counters, also available in release players: draw calls and triangles
    // of the last frame (every camera, the reflection probe's faces included), memory in use.
    static Unity.Profiling.ProfilerRecorder drawRec, triRec, memRec;
    static bool statsOn;
    static void StartStats() {
        if (statsOn) return;
        statsOn = true;
        drawRec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Draw Calls Count");
        triRec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Triangles Count");
        memRec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "System Used Memory");
    }
    public static long DrawCalls { get { StartStats(); return drawRec.Valid ? drawRec.LastValue : -1; } }
    public static long Triangles { get { StartStats(); return triRec.Valid ? triRec.LastValue : -1; } }
    public static long MemoryMB { get { StartStats(); return memRec.Valid ? memRec.LastValue >> 20 : -1; } }
    public static string Stats => (DrawCalls >= 0 ? $" · {DrawCalls} 绘制" : "") + (Triangles >= 0 ? $" · {Triangles / 1e6f:0.00}M 三角" : "") + (MemoryMB >= 0 ? $" · {MemoryMB} MB" : "");

    // for the HUD: " · HDR · 80% · 4x · 档 0 · 正常", then "CPU 9.1 GPU 12.4* · 812 绘制 · 1.42M 三角 · 1234 MB"
    // (* = the side that limits the frame rate; 系统限帧 = slow frames with CPU and GPU mostly idle)
    public static string QualityTag => (HdrActive ? " · HDR" : "") + $" · {Mathf.RoundToInt(RenderScale * 100)}% · {Msaa}x · 档 {Level} · {ThermalName}"
        + (LowPower ? " · 省电模式" : "") + (SystemCapped ? " · 系统限帧" : "");
    public static string DiagLine => (CpuMs > 0 ? $"CPU {CpuMs:0.0}{(Bound == "CPU" ? "*" : "")} GPU {GpuMs:0.0}{(Bound == "GPU" ? "*" : "")}" : "CPU/GPU -") + Stats;
}
