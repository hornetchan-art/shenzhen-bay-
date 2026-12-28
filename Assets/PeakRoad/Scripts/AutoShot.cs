using System.Collections;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Debug = UnityEngine.Debug;

// Automated visual check for CI (no device needed):
//   ShenzhenBay -autoshot <dir>
// Visits a few points on Peak Road, drives a short stretch, writes JPG screenshots and a
// status log into <dir>, then quits. CI renders in software (llvmpipe), where a frame can
// take seconds, so waits count frames and the simulation runs at a fixed step.
public partial class AutoShot : MonoBehaviour {
    // watchdog: a background thread reports progress even if the main thread stalls
    public static volatile int frames;
    public static volatile string phase = "init";
    // IMGUI (loading screen, HUD) stalled the first frame forever under Xvfb with both software
    // renderers (llvmpipe GL and lavapipe Vulkan), so automated runs draw no GUI
    // (-autoshot-gui draws it anyway, to test that).
    public static bool NoGui;
    System.Threading.Timer watchdog;
    void Update() { frames++; }
    void OnDestroy() {
        watchdog?.Dispose();
        Camera.onPreCull -= PreCull; Camera.onPostRender -= PostRender;
        UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= BeginCamera;
        UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= EndCamera;
    }
    static void PreCull(Camera c) => phase = "render camera " + c.name;
    static void PostRender(Camera c) => phase = "rendered camera " + c.name;
    static void BeginCamera(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera c) => phase = "render camera " + c.name;
    static void EndCamera(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera c) => phase = "rendered camera " + c.name;

    IEnumerator Start() {
        watchdog = new System.Threading.Timer(_ => Debug.Log($"AUTOSHOT watchdog frames={frames} phase={phase}"), null, 15000, 30000);
        Camera.onPreCull += PreCull; Camera.onPostRender += PostRender;   // where a stalled frame stops
        UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += BeginCamera;
        UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += EndCamera;
        var args = LaunchArgs.Get();
        string dir = "autoshot";
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-autoshot") dir = args[i + 1];
        Directory.CreateDirectory(dir);
        QualitySettings.shadows = ShadowQuality.Disable;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        var game = GetComponent<PeakRoadGame>();
        game.fixedStep = 1f / 30f; // deterministic: every frame advances 1/30 s
        // -autoshot-hud (with -autoshot-gui): screenshots of the HUD instead of the route stops
        bool hudShots = System.Array.IndexOf(args, "-autoshot-hud") >= 0;
        game.hud = hudShots;       // route stops: first shot without the HUD (diagnoses GUI stalls), then on
        var log = new StringWriter();
        var clock = Stopwatch.StartNew();
        Debug.Log("AUTOSHOT start");
        yield return Frames(3);
        phase = "loading";
        if (hudShots) {            // the loading screen, a few stages in
            float t0 = Time.realtimeSinceStartup;
            while (!game.Ready && game.LoadingIndex < 4 && Time.realtimeSinceStartup - t0 < 300f) yield return null;
            if (!game.Ready) yield return Shot(dir, "hud_00_loading", game, log, clock);
        }
        float waitFrom = Time.realtimeSinceStartup;      // the first shot showed the loading scene
        while (!game.Ready && Time.realtimeSinceStartup - waitFrom < 600f) yield return null;
        Debug.Log($"AUTOSHOT ready after {clock.Elapsed.TotalSeconds:0} s, frame {Time.frameCount}");

        // Peak Road: metres along the track; merged world: points along the route (Binhai start,
        // Shenzhen Bay Bridge, Tsing Long Hwy, Ting Kau, West Kowloon, Sai Ying Pun, Mid-Levels, Peak Road)
        bool merged = game.map != null && game.map.MergedWorld;
        float[] stops = merged ? new[] { 0.011f, 0.12f, 0.39f, 0.56f, 0.74f, 0.87f, 0.91f, 0.97f } : new[] { 8f, 620f, 1650f, 2700f, 3600f };
        if (merged && game.Cam != null) game.Cam.farClipPlane = 3500f;   // software rendering: less to draw
        // -autoshot-road (autoshot.yml mode road): only the road-bug spots, before/after the road fixes
        if (merged && System.Array.IndexOf(args, "-autoshot-road") >= 0) {
            yield return RoadSpots(dir, game, log, clock);
            File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
            Debug.Log("AUTOSHOT DONE\n" + log);
            Application.Quit(0);
            yield break;
        }
        // -autoshot-signs (autoshot.yml mode sign): the road signs at 11 real places (AutoShotSigns.cs)
        if (merged && System.Array.IndexOf(args, "-autoshot-signs") >= 0) {
            yield return SignSpots(dir, game, log, clock);
            File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
            Debug.Log("AUTOSHOT DONE\n" + log);
            Application.Quit(0);
            yield break;
        }
        // -autoshot-trees (autoshot.yml mode trees): the tree spots, before/after the HD trees
        if (merged && System.Array.IndexOf(args, "-autoshot-trees") >= 0) {
            yield return TreeSpots(dir, game, log, clock);
            File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
            Debug.Log("AUTOSHOT DONE\n" + log);
            Application.Quit(0);
            yield break;
        }
        if (merged && System.Array.IndexOf(args, "-autoshot-editor") >= 0) {
            yield return EditorSpots(dir, game, log, clock);
            File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
            Debug.Log("AUTOSHOT DONE\n" + log);
            Application.Quit(0);
            yield break;
        }
        if (merged && System.Array.IndexOf(args, "-autoshot-cars") >= 0) {
            yield return CarSpots(dir, game, log, clock);
            File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
            Debug.Log("AUTOSHOT DONE\n" + log);
            Application.Quit(0);
            yield break;
        }
        if (merged && System.Array.IndexOf(args, "-autoshot-ground") >= 0) {
            yield return GroundSpots(dir, game, log, clock);
            File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
            Debug.Log("AUTOSHOT DONE\n" + log);
            Application.Quit(0);
            yield break;
        }
        if (hudShots) {
            if (merged) yield return HudShots(dir, game, log, clock);
            File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
            Debug.Log("AUTOSHOT DONE\n" + log);
            Application.Quit(0);
            yield break;
        }
        // the newest checks first (a guardrail crash, the tunnels, the traffic models), so they are
        // taken even when the run reaches CI's time limit during the route stops
        if (merged) yield return RailCrash(dir, game, log, clock);
        if (merged) yield return Tunnel(dir, game, log, clock);
        if (merged) yield return Showroom(dir, game, log, clock);
        for (int k = 0; k < stops.Length; k++) {
            phase = "teleport " + k;
            float at = merged ? stops[k] * game.RouteLength : stops[k];
            game.Teleport(at);
            yield return Frames(2);
            // the scene as the phone draws it (its whole view distance): draw calls and triangles
            // of a frame, to compare builds (the reflection probe's faces included)
            if (merged && game.Cam != null) {
                float keep = game.Cam.farClipPlane;
                game.Cam.farClipPlane = game.map.FogEnd + 500f;
                yield return Frames(2);
                string full = $"{k:00} full view: {Urp.DrawCalls} draw calls, {Urp.Triangles / 1e6f:0.00}M triangles, {Urp.MemoryMB} MB";
                log.WriteLine(full); Debug.Log("AUTOSHOT " + full);
                game.Cam.farClipPlane = keep;
            }
            yield return Shot(dir, $"{k:00}_{(merged ? stops[k] * 100 : stops[k]):000}_parked", game, log, clock);
            game.hud = true;
            game.autoGas = true;
            for (int i = 0; i < 12; i++) {           // 0.4 s of driving with smooth steering along the route
                game.steerOverride = Mathf.Clamp(-0.08f * game.RouteOffset - 2.0f * game.HeadingError, -1f, 1f);
                yield return Frames(1);
            }
            game.autoGas = false; game.steerOverride = float.NaN;
            yield return Frames(1);
            yield return Shot(dir, $"{k:00}_{(merged ? stops[k] * 100 : stops[k]):000}_driving", game, log, clock);
        }
        File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
        Debug.Log("AUTOSHOT DONE\n" + log);
        Application.Quit(0);
    }

    // A W-beam guardrail beside the expressway near Shenzhen Bay: drive into it at 100 km/h and
    // photograph the sections breaking off.
    IEnumerator RailCrash(string dir, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        phase = "rail crash";
        var rails = game.World != null ? game.World.Rails : null;
        if (rails == null) yield break;
        bool found = false;
        foreach (float f in new[] { 0.0775f, 0.0812f, 0.0849f, 0.0018f, 0.0148f, 0.0664f }) {
            game.Teleport(f * game.RouteLength);
            yield return Frames(2);
            if (rails.Nearest(game.CarXZ, 12f, out _, out _)) { found = true; break; }
        }
        if (!found) { log.WriteLine("rail crash: no W-beam found near the route"); yield break; }
        int before = rails.Broken;
        game.autoGas = true;
        game.SetSpeedForTest(28f);
        int k = 0;
        for (; k < 60 && rails.Broken == before; k++) {
            if (rails.Nearest(game.CarXZ, 20f, out var q, out var d)) {
                var fwd = new Vector2(Mathf.Sin(game.Yaw), Mathf.Cos(game.Yaw));
                if (Vector2.Dot(d, fwd) < 0) d = -d;
                var target = q + d * 10f - game.CarXZ;                         // a point on the rail 10 m ahead
                float err = Mathf.Atan2(fwd.x * target.y - fwd.y * target.x, Vector2.Dot(fwd, target));
                game.steerOverride = Mathf.Clamp(-err * 3f, -1f, 1f);
            }
            yield return Frames(1);
        }
        string line = $"rail crash: {(rails.Broken > before ? "broke " + (rails.Broken - before) + " sections" : "no break")} after {k} frames";
        log.WriteLine(line); Debug.Log("AUTOSHOT " + line);
        game.steerOverride = 0f;
        yield return Frames(3);
        yield return Shot(dir, "93_rail_crash", game, log, clock);
        game.autoGas = false;
        yield return Frames(8);
        yield return Shot(dir, "94_rail_debris", game, log, clock);
        game.steerOverride = float.NaN;
    }

    // inside Tai Lam Tunnel (3.7 km): the tunnel's own lighting
    IEnumerator Tunnel(string dir, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        phase = "tunnel";
        game.Teleport(0.495f * game.RouteLength);
        yield return Frames(3);
        yield return Shot(dir, "95_tunnel", game, log, clock);
        game.Teleport(0.836f * game.RouteLength);                          // Western Harbour Crossing
        yield return Frames(3);
        yield return Shot(dir, "96_tunnel_whc", game, log, clock);
    }

    // The traffic models up close (VehicleModels): a row of vehicles on the Shenzhen Bay Bridge,
    // seen from the front and from behind, with the sea and the city behind them.
    IEnumerator Showroom(string dir, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        phase = "showroom";
        game.Teleport(0.12f * game.RouteLength);
        yield return Frames(2);
        var car = game.CarTransform; var cam = game.Cam;
        if (car == null || cam == null) yield break;
        game.enabled = false;                       // the camera stays where it is put
        Color32 C(int r, int g, int b) => new Color32((byte)r, (byte)g, (byte)b, 255);
        var row = new (int kind, Color32 paint, Color32 accent, bool hk, float len)[] {
            (VehicleModels.Sedan, C(236, 236, 232), C(236, 236, 232), true, 4.7f),
            (VehicleModels.Taxi, C(190, 25, 25), C(190, 192, 196), true, 4.7f),
            (VehicleModels.Suv, C(22, 22, 24), C(236, 236, 232), true, 4.8f),
            (VehicleModels.Taxi, C(30, 140, 70), C(236, 236, 232), true, 4.7f),
            (VehicleModels.Van, C(176, 180, 184), C(236, 236, 232), true, 5.0f),
            (VehicleModels.Minibus, C(20, 120, 60), C(236, 228, 200), true, 7.0f),
            (VehicleModels.DoubleDecker, C(196, 30, 34), C(236, 228, 200), true, 12f),
            (VehicleModels.Bus, C(30, 90, 170), C(236, 236, 232), false, 12f),
            (VehicleModels.Truck, C(30, 70, 150), C(220, 220, 216), false, 8.5f),
            (VehicleModels.Sedan, C(150, 20, 22), C(236, 236, 232), false, 4.7f),
            (VehicleModels.E6Taxi, C(25, 110, 190), C(236, 236, 232), false, 4.56f),   // Shenzhen BYD e6 MPV taxi
        };
        var root = new GameObject("Showroom").transform;
        var mat = Urp.Vehicle();
        var f = car.forward; f.y = 0; f.Normalize();
        var r = Vector3.Cross(Vector3.up, f);
        float at = 8f; Vector3 first = Vector3.zero, last = Vector3.zero;
        for (int i = 0; i < row.Length; i++) {
            var v = row[i];
            var go = new GameObject("vehicle " + v.kind);
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = VehicleModels.Detailed(v.kind, v.paint, v.accent, v.hk);
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            at += v.len / 2;
            go.transform.position = car.position + f * at + r * 3.6f;
            go.transform.rotation = Quaternion.LookRotation(-f);   // oncoming: fronts towards the camera
            if (i == 0) first = go.transform.position;
            last = go.transform.position;
            at += v.len / 2 + 2.5f;
        }
        cam.transform.position = car.position + f * 1.5f + r * 0.6f + Vector3.up * 1.7f;
        cam.transform.LookAt(first + f * 9f + Vector3.up * 0.9f);
        yield return Frames(3);
        yield return Shot(dir, "90_showroom_front", game, log, clock);
        cam.transform.position = last - f * 7f - r * 3.2f + Vector3.up * 2.2f;
        cam.transform.LookAt(last + f * 14f + Vector3.up * 0.6f);
        yield return Frames(3);
        yield return Shot(dir, "91_showroom_rear", game, log, clock);
        cam.transform.position = first + f * 3f - r * 4.5f + Vector3.up * 1.4f;
        cam.transform.LookAt(first + f * 2.5f + Vector3.up * 0.7f);
        yield return Frames(3);
        yield return Shot(dir, "92_showroom_close", game, log, clock);
        Destroy(root.gameObject);
        game.enabled = true;
    }

    // The spots of the road bugs (.agents/tasks/road-fix/bugs.md: steps, ridges, wedge gaps, levels),
    // and road_19-24 the interchange bugs of road-fix-2 (.agents/tasks/road-fix-2/bugs.md, J kinds: parapets
    // in another deck's lanes at merges and diverges, width notches, twin tubes overlapping),
    // photographed the same way before and after the fixes (-autoshot-road). Route spots by metres along
    // the route, world spots by position and heading; cameras: the game's own chase camera, or low
    // (beside the car, at the road), high (above and behind) and side (far to the right).
    IEnumerator RoadSpots(string dir, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        game.hud = false;
        var spots = new (string name, float s, float x, float z, float heading, string[] cams)[] {
            ("road_01_bay_bridge_ridge", 6900f, 0, 0, 0, new[] { "chase", "side" }),
            ("road_02_bridge_start", 5175f, 0, 0, 0, new[] { "low" }),
            ("road_03_tlh_crest", 24690f, 0, 0, 0, new[] { "low" }),
            ("road_04_tlh_sag", 23680f, 0, 0, 0, new[] { "low" }),
            ("road_05_cheung_tsing_crest", 33575f, 0, 0, 0, new[] { "low" }),
            ("road_06_wkh_ridge", 41150f, 0, 0, 0, new[] { "side" }),
            ("road_07_crw_whc", 47010f, 0, 0, 0, new[] { "high" }),
            ("road_08_eastern_qrw", 47318f, 0, 0, 0, new[] { "chase", "high" }),
            ("road_09_magazine_gap_edge", 50755f, 0, 0, 0, new[] { "low" }),
            ("road_10_peak_junction", 51232f, 0, 0, 0, new[] { "chase" }),
            ("road_11_iec_deck_gap", -1f, 15774.4f, -12044.1f, -152f, new[] { "high" }),
            ("road_12_garden_road", -1f, 11925.2f, -13667.8f, 75.5f, new[] { "high" }),
            ("road_13_eastern_st_n_pier", 47090f, 0, 0, 0, new[] { "chase" }),
            ("road_14_bay_bridge_width", 5770f, 0, 0, 0, new[] { "chase", "high" }),
            ("road_15_tai_lam_toll", 23570f, 0, 0, 0, new[] { "high" }),
            ("road_16_bay_bridge_lamps", 5600f, 0, 0, 0, new[] { "side" }),
            ("road_17_tsing_kwai_deck", 36480f, 0, 0, 0, new[] { "chase" }),
            ("road_18_kwai_chung", 37700f, 0, 0, 0, new[] { "side" }),
            ("road_19_yuen_long_merge", 20850f, 0, 0, 0, new[] { "chase", "high" }),
            ("road_20_wkh_diverge", 39540f, 0, 0, 0, new[] { "chase", "high" }),
            ("road_21_tsing_kwai_merge", 38410f, 0, 0, 0, new[] { "chase" }),
            ("road_22_whc_tubes", 44390f, 0, 0, 0, new[] { "chase" }),
            ("road_23_ting_kau_notch", 30260f, 0, 0, 0, new[] { "high" }),
            ("road_24_glenealy_robinson", 49000f, 0, 0, 0, new[] { "high" }),
            ("road_25_keyuan_bridge_joint", 2800f, 0, 0, 0, new[] { "chase", "low", "high" }),
        };
        foreach (var sp in spots) {
            phase = "road " + sp.name;
            if (sp.s >= 0) game.TeleportForTest(sp.s);
            else {
                // world spot: the car 20 m before the point, heading towards it
                float hr = sp.heading * Mathf.Deg2Rad;
                game.PlaceAtForTest(new Vector2(sp.x, sp.z) - new Vector2(Mathf.Sin(hr), Mathf.Cos(hr)) * 20f, sp.heading);
            }
            yield return Frames(3);
            var car = game.CarTransform; var cam = game.Cam;
            foreach (var c in sp.cams) {
                if (c == "chase" || car == null || cam == null) { yield return Shot(dir, $"{sp.name}_{c}", game, log, clock); continue; }
                game.enabled = false;                   // the camera stays where it is put
                var p = car.position;
                var f = car.forward; f.y = 0; f.Normalize();
                var r = Vector3.Cross(Vector3.up, f); var u = Vector3.up;
                if (c == "low") { cam.transform.position = p + r * 2.6f + u * 0.45f - f * 3.0f; cam.transform.LookAt(p + f * 8f + u * 0.2f); }
                else if (c == "high") { cam.transform.position = p + u * 14f - f * 18f + r * 6f; cam.transform.LookAt(p + f * 25f); }
                else { cam.transform.position = p + r * 45f + u * 10f; cam.transform.LookAt(p + f * 40f); }
                yield return Frames(3);
                yield return Shot(dir, $"{sp.name}_{c}", game, log, clock);
                game.enabled = true;
                yield return Frames(1);
            }
        }
    }

    // The HUD in the situations it has to show (-autoshot-hud): the start, a timed run on the
    // Shenzhen Bay Bridge, a checkpoint, Hong Kong Island, off the route, the pause sheet, Peak Road.
    // Run with the phone's aspect and safe area (autoshot.yml mode hud: 1266 x 585, -safe-insets).
    IEnumerator HudShots(string dir, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        float L = game.RouteLength;
        phase = "hud start";
        game.ResetForTest();
        yield return Frames(4);
        yield return Shot(dir, "hud_01_start", game, log, clock);

        phase = "hud bridge";
        game.TeleportForTest(0.12f * L); yield return Frames(2);
        game.RunForTest(201.37f, 0); game.SetSpeedForTest(50f); game.autoGas = true;
        yield return Drive(game, 10);
        yield return Shot(dir, "hud_02_bridge", game, log, clock);

        phase = "hud checkpoint";
        game.TeleportForTest(game.CheckpointS(0) - 10f); yield return Frames(2);
        game.RunForTest(612.4f, 0); game.SetSpeedForTest(25f); game.autoGas = true;
        for (int i = 0; i < 24 && !game.FlashActiveForTest; i++) yield return Drive(game, 1);
        yield return Drive(game, 3);
        yield return Shot(dir, "hud_03_checkpoint", game, log, clock);

        phase = "hud hong kong";
        game.TeleportForTest(0.87f * L); yield return Frames(2);
        game.RunForTest(1854.9f, 5); game.SetSpeedForTest(14f); game.autoGas = true;
        yield return Drive(game, 10);
        yield return Shot(dir, "hud_04_hongkong", game, log, clock);
        game.autoGas = false;

        phase = "hud off route";
        game.PlaceForTest(game.CarXZ + game.RouteRightForTest * 45f); game.SetSpeedForTest(0f);
        yield return Frames(8);
        yield return Shot(dir, "hud_05_off_route", game, log, clock);

        phase = "hud pause";
        game.TeleportForTest(0.56f * L); yield return Frames(2);
        game.SetPausedForTest(true); yield return Frames(5);
        yield return Shot(dir, "hud_06_pause", game, log, clock);
        game.SetPausedForTest(false);

        phase = "hud peak";
        game.TeleportForTest(0.97f * L); yield return Frames(2);
        game.RunForTest(2721.05f, 6); game.SetSpeedForTest(16f); game.autoGas = true;
        yield return Drive(game, 10);
        yield return Shot(dir, "hud_07_peak", game, log, clock);
        game.autoGas = false;
        log.WriteLine("minimap: " + game.MiniMapStats);
    }

    // drive n frames with smooth steering along the route
    static IEnumerator Drive(PeakRoadGame game, int n) {
        for (int i = 0; i < n; i++) {
            game.steerOverride = Mathf.Clamp(-0.08f * game.RouteOffset - 2.0f * game.HeadingError, -1f, 1f);
            yield return Frames(1);
        }
        game.steerOverride = float.NaN;
    }

    static float lastFrameLog;
    // plan-image ground zones: Chunsun lake/plaza, curved coast, golf course, stone city
    IEnumerator GroundSpots(string dir, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        game.hud = false;
        game.Teleport(0.011f * game.RouteLength);
        yield return Frames(3);
        var cam = game.Cam;
        var frame = game.World != null ? game.World.ShenzhenRoot : null;
        if (cam == null || frame == null) { log.WriteLine("ground: no camera/frame"); yield break; }
        game.enabled = false;
        cam.farClipPlane = 7000f;
        var spots = new (string name, Vector3 at, Vector3 look)[] {
            ("ground_01_lake_aerial", new Vector3(680f, 620f, -2050f), new Vector3(680f, 0f, -980f)),
            ("ground_02_coast_chunsun", new Vector3(-900f, 520f, -2100f), new Vector3(1100f, 60f, -850f)),
            ("ground_03_golf_aerial", new Vector3(3500f, 750f, -650f), new Vector3(3500f, 0f, 1150f)),
            ("ground_04_lake_ground", new Vector3(120f, 14f, -1330f), new Vector3(760f, 18f, -1030f)),
            ("ground_05_stone_city", new Vector3(300f, 420f, -350f), new Vector3(300f, 0f, 650f)),
            ("ground_06_sea_circuit_aerial", new Vector3(890f, 1550f, -2750f), new Vector3(890f, 0f, -1040f)),
            ("ground_07_sea_circuit_corner", new Vector3(1150f, 25f, -950f), new Vector3(1257f, 6f, -834f)),
            ("ground_08_sea_circuit_bridge", new Vector3(1380f, 60f, -1950f), new Vector3(960f, 10f, -1680f)),
            ("ground_09_sea_circuit_westramp", new Vector3(760f, 120f, -950f), new Vector3(920f, 5f, -790f)),
            ("ground_10_sea_circuit_infield", new Vector3(1400f, 220f, -900f), new Vector3(1000f, 0f, -1100f)),
            ("ground_11_sea_circuit_beach", new Vector3(1080f, 35f, -1150f), new Vector3(1230f, 2f, -1250f)),
            ("ground_12_sea_circuit_tower", new Vector3(480f, 180f, -1080f), new Vector3(770f, 60f, -756f)),
            // under the circuit bridge looking south, road bridge behind
            // (lan 2026-12-22 device screenshot angle: 两个桥一样吗)
            ("ground_13_sea_circuit_underbridge", new Vector3(1020f, 2.5f, -1660f), new Vector3(1040f, 5f, -1900f)),
            ("ground_14_sea_circuit_parapet", new Vector3(1195f, 12f, -905f), new Vector3(1257f, 6f, -834f)),
            // fix35: all-west access/parking/pit (lan 从这边接入路网
            // 全部都在这边) - west pit wall, pit lane + building,
            // parking aerial at the ground_17 angle shifted west
            ("ground_15_sea_circuit_westpitwall", new Vector3(1010f, 22f, -900f), new Vector3(900f, 8f, -855f)),
            ("ground_16_sea_circuit_westpitlane", new Vector3(790f, 40f, -760f), new Vector3(920f, 8f, -855f)),
            ("ground_17_sea_circuit_westparking", new Vector3(820f, 300f, -1140f), new Vector3(820f, 0f, -820f)),
            // west access ramp aerial + ground view up the ramp,
            // ground pit/parking view, T1 east facilities gone
            ("ground_18_sea_circuit_westall_aerial", new Vector3(860f, 340f, -1160f), new Vector3(860f, 0f, -800f)),
            ("ground_19_sea_circuit_westramp_ground", new Vector3(832f, 8f, -722f), new Vector3(968f, 7f, -806f)),
            ("ground_20_sea_circuit_westpit_ground", new Vector3(700f, 10f, -800f), new Vector3(910f, 8f, -855f)),
            ("ground_21_sea_circuit_t1east_clean", new Vector3(1218f, 15f, -508f), new Vector3(1060f, 12f, -492f)),
            // fix37: parking east of the west road - entrance
            // T-junction ground view from the road looking east
            // into the apron (ground_17/18 keep the fix35 angle)
            ("ground_22_sea_circuit_westparking_entry", new Vector3(772f, 9f, -814f), new Vector3(880f, 2f, -814f)),
        };
        foreach (var sp in spots) {
            phase = sp.name;
            cam.transform.position = frame.TransformPoint(sp.at);
            cam.transform.LookAt(frame.TransformPoint(sp.look));
            yield return Frames(4);
            yield return Shot(dir, sp.name, game, log, clock);
        }
        // The Henderson ground view (Peak frame E230/N1390, 190 m): blue glass,
        // no photomesh original, no photo ground (lan 2026-12-23)
        var peak = game.World != null ? game.World.PeakRoot : null;
        if (peak != null) {
            phase = "ground_23_henderson_ground";
            // from the harbour (north): the south-west camera sat behind
            // the Bank of China Tower and the south-east one behind a
            // teal OSM tower; both filled the frame and hid Henderson
            // (autoshot 2026-12-23)
            cam.transform.position = peak.TransformPoint(new Vector3(430f, 180f, 1600f));
            cam.transform.LookAt(peak.TransformPoint(new Vector3(230f, 95f, 1390f)));
            yield return Frames(6);
            yield return Shot(dir, "ground_23_henderson_ground", game, log, clock);
        }
        // Ping An Finance Centre ground view (corridor world -6492/15041,
        // 599 m): world coords go through the CorridorWorld transform,
        // which hangs under WorldRoot (floating origin). Invisible on
        // device in fix53 because its holder was unparented.
        if (game.World != null) {
            phase = "ground_24_pingan_ground";
            var wt = game.World.transform;
            cam.transform.position = wt.TransformPoint(new Vector3(-6885f, 90f, 14515f));
            cam.transform.LookAt(wt.TransformPoint(new Vector3(-6492f, 280f, 15041f)));
            yield return Frames(6);
            yield return Shot(dir, "ground_24_pingan_ground", game, log, clock);
        }
        // landmark visibility evidence in the log (parent chain, world
        // bounds, renderer enabled) for the invisible-tower reports
        foreach (var nm in new[] { "TheHenderson", "PingAnFinanceCentre", "BankOfChinaTower", "TwoIFC", "OneIFC" }) {
            var go = GameObject.Find(nm);
            if (go == null) { log.WriteLine($"landmark {nm}: NOT FOUND"); continue; }
            var rs = go.GetComponentsInChildren<Renderer>(true);
            string b = "no-renderers"; int en = 0;
            if (rs.Length > 0) {
                var bb = rs[0].bounds;
                foreach (var r in rs) { bb.Encapsulate(r.bounds); if (r.enabled) en++; }
                b = $"centre={bb.center} size={bb.size}";
            }
            string chain = go.name; var p = go.transform.parent;
            while (p != null) { chain += " < " + p.name; p = p.parent; }
            log.WriteLine($"landmark {nm}: {b} renderers={rs.Length} enabled={en} chain={chain}");
        }
        game.enabled = true;
    }

    // city editor v1: pause sheet entry, editor overlay with a hand-built
    // circuit on empty grass, then driving on that circuit
    IEnumerator EditorSpots(string dir, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        game.hud = true;
        game.Teleport(0.011f * game.RouteLength);
        yield return Frames(3);
        game.SetPausedForTest(true);
        yield return Frames(12);   // sheet slide-in
        yield return Shot(dir, "editor_00_pause", game, log, clock);
        game.SetPausedForTest(false);
        string report = game.EditorTestScene();
        log.WriteLine(report);
        Debug.Log("AUTOSHOT " + report);
        yield return Frames(6);
        yield return Shot(dir, "editor_01_build", game, log, clock);
        game.EditorTestExit();
        game.EditorTestDrive();
        game.autoGas = true;
        yield return Frames(90);   // 3 s at fixed step: down the start straight
        game.autoGas = false;
        yield return Shot(dir, "editor_02_driving", game, log, clock);
    }

    static IEnumerator Frames(int n) {
        for (int i = 0; i < n; i++) {
            yield return null;
            if (Time.realtimeSinceStartup - lastFrameLog > 20f) {
                lastFrameLog = Time.realtimeSinceStartup;
                Debug.Log($"AUTOSHOT frame {Time.frameCount} t={Time.realtimeSinceStartup:0}s dt={Time.unscaledDeltaTime:0.00}s");
            }
        }
    }

    IEnumerator Shot(string dir, string name, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        phase = "shot wait " + name;
        yield return new WaitForEndOfFrame();
        phase = "shot read " + name;
        // read the back buffer (the ScreenCapture module is not in this project's packages)
        try {
            var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(dir, name + ".jpg"), tex.EncodeToJPG(82));
            Destroy(tex);
        } catch (System.Exception e) { Debug.LogWarning($"AUTOSHOT {name}: no back buffer read ({e.Message})"); }
        string line = $"{name}: {game.Status()} frame={Time.frameCount} wall={clock.Elapsed.TotalSeconds:0}s{Urp.Stats}";
        log.WriteLine(line);
        Debug.Log("AUTOSHOT " + line);
        File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());   // kept if the run is stopped later
        // -autoshot-wait (iOS Simulator, autoshot.yml mode sim): the runner takes a screenshot of the
        // simulator's screen (the whole screen as iOS shows it); hold this frame until it says it has
        if (LaunchArgs.Has("-autoshot-wait")) {
            phase = "shot handshake " + name;
            string pending = Path.Combine(dir, "pending.txt"), taken = Path.Combine(dir, "taken.txt");
            // the game stands still meanwhile (it drove on into a hillside during one 12 s wait)
            float keepStep = game.fixedStep, keepScale = Time.timeScale;
            game.fixedStep = 0f; Time.timeScale = 0f;
            File.WriteAllText(pending, name);
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 90f) {
                if (File.Exists(taken) && File.ReadAllText(taken).Trim() == name) break;
                yield return null;
            }
            game.fixedStep = keepStep; Time.timeScale = keepScale;
            Debug.Log($"AUTOSHOT {name}: screen taken after {Time.realtimeSinceStartup - t0:0.0} s");
        }
    }
}
