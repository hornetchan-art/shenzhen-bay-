using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// The garage as a true-3D showroom (Resources/garage_scene.fbx, procedural Blender
// scene: dark polished floor, gold-trimmed bays, glass wall onto a dusk skyline).
// The selected car stands on the centre bay; drag to orbit (yaw/pitch clamped so
// the camera stays inside the hall), idle for a few seconds and it slowly turns
// by itself. GameMenu draws the UI overlay on top and owns this object's life:
// created on entering the garage, destroyed on leaving, which takes the camera,
// lights, probe and models with it and restores the render settings it borrowed.
// If the FBX is missing Build() returns false and the menu keeps the old
// garage_bg.jpg backdrop instead.
public class GarageShowroom : MonoBehaviour {
    // bay centres in the FBX are x = -9.9, -3.3, +3.3, +9.9, z = 5.8 (plinth top
    // y ~ 0.09); shift the hall so one bay sits on the centre line under the car
    static readonly Vector3 HallOffset = new Vector3(3.3f, 0f, 0f);
    static readonly Vector3 CarPos = new Vector3(0f, 0.09f, 5.8f);
    static readonly Vector3 Target = new Vector3(0f, 0.75f, 5.8f);
    float radius = 4.2f;          // orbit distance; fit per vehicle, pinch to zoom
    float pinchDist;              // last two-finger distance, 0 = not pinching

    GameObject root;        // everything built here hangs off this
    GameObject carHolder;   // the selected car (own or imported), nose to camera
    Material paintMat;      // current car's paint-mask material (colour swatches)
    float yaw = -26f, pitch = 14f, idleFor;
    bool dragging; Vector2 lastPointer;

    // borrowed global state, restored in OnDestroy
    Color ambSky, ambEquator, ambGround; AmbientMode ambMode; float ambIntensity;
    bool fog; float reflectionIntensity; int addLightsLimit = -1;

    public bool Build() {
        var prefab = Resources.Load<GameObject>("garage_scene");
        if (prefab == null) { Debug.LogWarning("GarageShowroom: garage_scene missing, photo backdrop"); return false; }
        root = new GameObject("GarageShowroom3D");
        root.transform.SetParent(transform, false);

        var hall = Instantiate(prefab, root.transform);
        hall.transform.localPosition = HallOffset;
        AssignHallMaterials(hall);
        foreach (var c in hall.GetComponentsInChildren<Collider>()) Destroy(c);

        // lighting: the FBX carries none. Warm key over the bays, cool wash from
        // the glass wall, dim flat ambient; emissive strips/gold do the rest.
        ambSky = RenderSettings.ambientSkyColor; ambEquator = RenderSettings.ambientEquatorColor;
        ambGround = RenderSettings.ambientGroundColor; ambMode = RenderSettings.ambientMode;
        ambIntensity = RenderSettings.ambientIntensity; fog = RenderSettings.fog;
        reflectionIntensity = RenderSettings.reflectionIntensity;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.62f, 0.60f, 0.66f);
        RenderSettings.fog = false;
        RenderSettings.reflectionIntensity = 1.1f;
        // the game's URP asset allows 0 additional lights per object (the road
        // game runs on the sun alone); the showroom's point lights need a few
        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp) {
            addLightsLimit = urp.maxAdditionalLightsCount;
            if (addLightsLimit < 4) urp.maxAdditionalLightsCount = 4;
        }
        var sun = AddLight("ShowroomKey", LightType.Directional, new Color(1f, 0.90f, 0.76f), 2.0f,
                           new Vector3(0f, 8f, -2f));
        sun.transform.rotation = Quaternion.Euler(52f, -28f, 0f);
        sun.shadows = LightShadows.Soft;
        AddLight("BayGlow", LightType.Point, new Color(1f, 0.85f, 0.62f), 220f, new Vector3(0f, 6.4f, 5.8f), 20f);
        AddLight("GlassWash", LightType.Point, new Color(0.55f, 0.70f, 1f), 130f, new Vector3(0f, 4.5f, 13.5f), 24f);
        AddLight("FrontFill", LightType.Point, new Color(1f, 0.93f, 0.82f), 140f, new Vector3(-4f, 4f, -4f), 22f);

        // one static reflection capture so the polished floor and the car's paint
        // pick up the light strips (the car itself is left out of the capture)
        var probe = new GameObject("ShowroomProbe").AddComponent<ReflectionProbe>();
        probe.transform.SetParent(root.transform, false);
        probe.transform.position = new Vector3(0f, 2.2f, 5.8f);
        probe.mode = ReflectionProbeMode.Realtime;
        probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
        probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
        probe.backgroundColor = new Color(0.10f, 0.13f, 0.20f);
        probe.cullingMask = ~(1 << Urp.CarLayer);
        probe.resolution = 256;
        probe.hdr = true;
        probe.shadowDistance = 0f;
        probe.nearClipPlane = 0.3f;
        probe.farClipPlane = 90f;
        probe.size = new Vector3(60f, 24f, 60f);

        carHolder = new GameObject("ShowroomCar");
        carHolder.transform.SetParent(root.transform, false);
        carHolder.transform.localPosition = CarPos;
        carHolder.transform.localRotation = Quaternion.Euler(0f, 180f - 18f, 0f);   // nose toward the camera, angled
        if (CarChoice.UseImported) ShowImported(); else SetCar(CarChoice.Index);

        var camGo = new GameObject("GarageCamera") { tag = "MainCamera" };
        camGo.transform.SetParent(root.transform, false);
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.06f, 0.08f, 0.13f);
        cam.fieldOfView = 50f;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 140f;
        cam.allowHDR = true;
        cam.allowMSAA = true;
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderShadows = true;
        PlaceCamera();
        probe.RenderProbe();
        return true;
    }

    Light AddLight(string name, LightType type, Color color, float intensity, Vector3 pos, float range = 0f) {
        var l = new GameObject(name).AddComponent<Light>();
        l.transform.SetParent(root.transform, false);
        l.transform.localPosition = pos;
        l.type = type; l.color = color; l.intensity = intensity;
        if (range > 0f) l.range = range;
        return l;
    }

    // ------------------------------------------------------------ the car
    public void SetCar(int ci) {
        if (carHolder == null) return;
        ClearCar();
        if (ci == CarChoice.ValkyrieIndex) {
            // bundled original GLB, async (lan: 不转 FBX); hand-wired materials
            radius = Mathf.Clamp(CarChoice.Lengths[ci] * 0.88f, 3.9f, 4.7f);
            PlaceCamera();
            ImportedCar.LoadBundledValkyrie(carHolder, mat => {
                paintMat = mat;
                if (carHolder != null)
                    foreach (var t in carHolder.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Urp.CarLayer;
            });
            return;
        }
        var prefab = Resources.Load<GameObject>(CarChoice.Models[ci]);
        if (prefab == null) return;
        var inst = Instantiate(prefab);
        CityBuilder.NormalizeCarModel(inst, CarChoice.Lengths[ci]);
        inst.transform.SetParent(carHolder.transform, false);
        foreach (var c in inst.GetComponentsInChildren<Collider>()) Destroy(c);
        paintMat = CarChoice.ApplyMaterials(inst, ci);   // paint mask + glass + cockpit
        if (ci == CarChoice.MotoIndex) RiderFx.Attach(carHolder.transform);
        foreach (var t in carHolder.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Urp.CarLayer;
        // near-fullscreen fit: the bike is half a car's length, so it comes closer
        radius = ci == CarChoice.MotoIndex ? 2.9f : Mathf.Clamp(CarChoice.Lengths[ci] * 0.88f, 3.9f, 4.7f);
        PlaceCamera();
    }

    // an imported GLB/KN5 on the plinth instead (async; the own car shows until ready)
    public void ShowImported() {
        if (carHolder == null) return;
        ClearCar();
        SetCar(CarChoice.Index);   // fallback while the import loads
        radius = 4.3f; PlaceCamera();
        ImportedCar.LoadInto(carHolder, CarChoice.ImportedPath);
    }

    void ClearCar() {
        paintMat = null;
        // detach BOTH cached cars (imported + Valkyrie) before destroying
        // the holder's children: destroying the cached import here forced
        // a full re-parse (freeze) and leaked its assets on switch-back
        ImportedCar.DetachCache();
        for (int i = carHolder.transform.childCount - 1; i >= 0; i--)
            Destroy(carHolder.transform.GetChild(i).gameObject);
    }

    // colour swatch tapped in the garage overlay
    public void RefreshColour() {
        if (CarChoice.UseImported && ImportedCar.LoadedPath == CarChoice.ImportedPath)
            ImportedCar.RefreshPaint(carHolder.transform);
        else if (!CarChoice.UseImported && CarChoice.Index == CarChoice.ValkyrieIndex) {
            // bundled Valkyrie recolours through the imported-car paint
            // materials (misc + ext), not a single paintMat
            ImportedCar.RefreshPaint(carHolder.transform);
            if (paintMat != null) CarPaint.Apply(new List<Material> { paintMat });
        }
        else if (paintMat != null) CarPaint.Apply(new List<Material> { paintMat });
    }

    // ------------------------------------------------------------ orbit
    void Update() {
        if (root == null) return;
        // pinch zoom (two fingers) / mouse wheel: model near-fullscreen by
        // default, pinch out to inspect, in to see the whole hall
        if (Input.touchCount >= 2) {
            var t0 = Input.GetTouch(0); var t1 = Input.GetTouch(1);
            float d = Vector2.Distance(t0.position, t1.position);
            if (pinchDist > 0f && d > 0f) {
                radius = Mathf.Clamp(radius * pinchDist / d, 2.0f, 11f);
                idleFor = 0f;
                PlaceCamera();
            }
            pinchDist = d;
            dragging = false;
            return;
        }
        pinchDist = 0f;
        float wheel = Input.GetAxis("Mouse ScrollWheel");
        if (Mathf.Abs(wheel) > 0.001f) {
            radius = Mathf.Clamp(radius * (1f - wheel * 0.9f), 2.0f, 11f);
            idleFor = 0f;
            PlaceCamera();
        }
        bool down = false; Vector2 pointer = Vector2.zero;
        if (Input.touchCount > 0) {
            var t = Input.GetTouch(0);
            pointer = t.position;
            down = t.phase != TouchPhase.Ended && t.phase != TouchPhase.Canceled;
        } else if (Input.GetMouseButton(0)) {
            pointer = Input.mousePosition;
            down = true;
        }
        if (down && !dragging && !OverUi(pointer)) { dragging = true; lastPointer = pointer; }
        if (!down) dragging = false;
        if (dragging) {
            Vector2 d = pointer - lastPointer;
            lastPointer = pointer;
            if (d.sqrMagnitude > 0f) {
                float k = 140f / Mathf.Max(1f, Screen.width);   // ~140° per full-width swipe
                yaw = Mathf.Clamp(yaw - d.x * k, -78f, 78f);
                pitch = Mathf.Clamp(pitch + d.y * k * 0.7f, 4f, 36f);
                idleFor = 0f;
                PlaceCamera();
            }
        } else {
            idleFor += Time.unscaledDeltaTime;
            if (idleFor > 3f) {   // slow turntable until the next touch
                yaw += 7f * Time.unscaledDeltaTime;
                if (yaw > 78f) yaw = -78f;
                PlaceCamera();
            }
        }
    }

    // drags that start on the overlay (header, import panel, bottom cards) are
    // for the buttons, not the orbit; points are Hud points, origin top-left
    static bool OverUi(Vector2 px) {
        float x = px.x / Hud.S, y = Hud.H - px.y / Hud.S;
        if (y < Hud.SafeT + 58f) return true;                       // header + back
        if (y > Hud.H - Hud.SafeB - 132f) return true;              // colour row + car cards
        if (x > Hud.W - Hud.SafeR - 336f && y < Hud.SafeT + 300f) return true;   // import panel
        return false;
    }

    void PlaceCamera() {
        var cam = root != null ? root.GetComponentInChildren<Camera>() : null;
        if (cam == null) return;
        float y = yaw * Mathf.Deg2Rad, p = pitch * Mathf.Deg2Rad;
        var off = new Vector3(Mathf.Sin(y) * Mathf.Cos(p), Mathf.Sin(p), -Mathf.Cos(y) * Mathf.Cos(p)) * radius;
        cam.transform.position = Target + off;
        cam.transform.LookAt(Target);
    }

    // Destroy is deferred to end of frame; take the camera/lights out of play
    // now so a game launched in the same frame cannot adopt the garage camera
    public void Shutdown() {
        ImportedCar.DetachCache();   // keep the loaded import for the game (no re-parse)
        if (root == null) return;
        foreach (var cam in root.GetComponentsInChildren<Camera>()) { cam.enabled = false; cam.tag = "Untagged"; }
        foreach (var l in root.GetComponentsInChildren<Light>()) l.enabled = false;
        root.SetActive(false);
    }

    void OnDestroy() {
        if (root == null) return;
        RenderSettings.ambientSkyColor = ambSky; RenderSettings.ambientEquatorColor = ambEquator;
        RenderSettings.ambientGroundColor = ambGround; RenderSettings.ambientMode = ambMode;
        RenderSettings.ambientIntensity = ambIntensity; RenderSettings.fog = fog;
        RenderSettings.reflectionIntensity = reflectionIntensity;
        if (addLightsLimit >= 0 && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            urp.maxAdditionalLightsCount = addLightsLimit;
        Destroy(root);   // hall, car, camera, lights, probe
        root = null;
    }

    // ------------------------------------------------------------ hall materials
    // URP materials by the FBX's material names (see bayspeed-garage-blender
    // README_unity.md): emissive strips/gold, transparent glass wall, polished
    // floor; the procedural sky/window detail does not transfer, so the skyline
    // is a dark silhouette with a faint amber glow against an unlit dusk plane.
    static void AssignHallMaterials(GameObject hall) {
        var byName = new Dictionary<string, Material>();
        Material M(string name) {
            if (byName.TryGetValue(name, out var m)) return m;
            m = MakeHallMaterial(name);
            byName[name] = m;
            return m;
        }
        foreach (var r in hall.GetComponentsInChildren<Renderer>(true)) {
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++)
                if (ms[i] != null) ms[i] = M(ms[i].name);
            r.sharedMaterials = ms;
            r.shadowCastingMode = ShadowCastingMode.Off;   // the car casts, the hall receives
            r.receiveShadows = true;
        }
    }

    static Material Lit(string name, Color c, float metallic, float smooth, Color emission = default) {
        var m = Urp.Lit(c, metallic, smooth);
        m.name = name;
        if (emission.maxColorComponent > 0f) {
            m.SetColor("_EmissionColor", emission);
            m.EnableKeyword("_EMISSION");
        }
        return m;
    }

    static Material MakeHallMaterial(string name) {
        switch (name) {
            case "PolishedDarkStone": return Lit(name, new Color(0.055f, 0.058f, 0.070f), 0f, 0.92f);
            case "BayPlinth":         return Lit(name, new Color(0.085f, 0.090f, 0.105f), 0.1f, 0.85f);
            case "BrushedGold":       return Lit(name, new Color(0.72f, 0.46f, 0.13f), 1f, 0.72f);
            case "GoldGlow":          return Lit(name, new Color(0.50f, 0.32f, 0.08f), 0.6f, 0.5f,
                                                 new Color(1f, 0.55f, 0.16f) * 1.6f);
            case "LightStrip":        return Lit(name, Color.white, 0f, 0.4f, new Color(1f, 0.88f, 0.72f) * 3.5f);
            case "LightStripCool":    return Lit(name, Color.white, 0f, 0.4f, new Color(0.82f, 0.90f, 1f) * 2.2f);
            case "PillarStone":       return Lit(name, new Color(0.13f, 0.135f, 0.155f), 0.1f, 0.78f);
            case "CharcoalPanel":     return Lit(name, new Color(0.07f, 0.075f, 0.09f), 0.15f, 0.45f);
            case "CeilingDark":       return Lit(name, new Color(0.10f, 0.105f, 0.12f), 0f, 0.20f);
            case "BlackMetal":        return Lit(name, new Color(0.14f, 0.15f, 0.17f), 0.9f, 0.65f);
            case "TileSeam":          return Lit(name, new Color(0.008f, 0.008f, 0.010f), 0f, 0.25f);
            case "Harbor":            return Lit(name, new Color(0.012f, 0.030f, 0.060f), 0.2f, 0.92f);
            case "MountainRidge":     return Lit(name, new Color(0.045f, 0.070f, 0.125f), 0f, 0.1f);
            case "SkylineNear":       return Lit(name, new Color(0.016f, 0.026f, 0.052f), 0f, 0.2f,
                                                 new Color(1f, 0.62f, 0.28f) * 0.22f);
            case "SkylineFar":        return Lit(name, new Color(0.038f, 0.058f, 0.108f), 0f, 0.2f,
                                                 new Color(1f, 0.62f, 0.28f) * 0.16f);
            case "BeaconRed":         return Lit(name, new Color(0.3f, 0f, 0f), 0f, 0.4f,
                                                 new Color(1f, 0.05f, 0.02f) * 3f);
            case "DuskSky": {
                var m = Urp.Unlit(new Color(0.22f, 0.34f, 0.62f));
                m.name = name;
                m.SetFloat("_Cull", 0f);   // visible from either side while orbiting
                return m;
            }
            case "GlassWall": {
                var m = Lit(name, new Color(0.55f, 0.70f, 0.90f, 0.18f), 0f, 0.95f);
                m.SetFloat("_Surface", 1f);            // URP Lit transparent
                m.SetFloat("_Blend", 0f);
                m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.SetFloat("_Cull", 0f);
                m.renderQueue = (int)RenderQueue.Transparent;
                return m;
            }
            default: return Lit(name, new Color(0.14f, 0.14f, 0.16f), 0f, 0.5f);
        }
    }
}
