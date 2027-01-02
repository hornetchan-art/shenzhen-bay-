using System.Collections.Generic;
using UnityEngine;

// Time trial on a real road (Hong Kong Peak Road or Shenzhen Binhai Ave), Unity port of hk-race:
//   1. a clean, freshly laid road mesh (drivable surface + collision reference)
//   2. the LandsD photomesh on both sides (PhotoTiles), road strip carved out offline
//   3. guardrails as hard walls
//   4. detail: markings, kerbs, posts, street lamps, gates, a stylised hypercar
// Driving uses hk-race's arcade model relative to the track centreline, so it behaves
// the same as the web version and never falls through the photomesh.
// Shenzhen drives freely on lan's road network (OpenRoads); the corridor map (Shenzhen Bay ->
// The Peak, CorridorWorld) drives freely on the whole OSM network of the merged world.
// The HUD (drawing, touch areas, pause sheet, minimap) is in PeakRoadHud.cs.
public partial class PeakRoadGame : MonoBehaviour {
    const float StartS = 24f;
    const float CarHalfW = 1.02f;
    const float VMax = 138.9f, VRev = 7f;   // 500 km/h
    // Electric hypercar: traction-limited 12 m/s^2 up to ~195 km/h, then constant power; aero drag
    // sized so 500 km/h is reached (and capped) on a long straight, ~35 s from standstill.
    static float Propulsion(float v, float vTop) => v >= vTop ? 0f : Mathf.Min(12f, 650f / Mathf.Max(1f, v));
    static float Drag(float v) => 0.3f + 1.99e-4f * v * v;
    // Yaw rate from the steering, limited to ~1.8 g of grip: before, full lock at 130 km/h turned
    // at 2 rad/s (7.6 g), so tapping the arrow buttons made the car dart from side to side.
    static float YawRate(float v, float steer) {
        float maxSteer = 0.55f / (1 + Mathf.Abs(v) / 14f);
        float rate = v * Mathf.Tan(steer * maxSteer) / 2.7f, cap = 18f / Mathf.Max(1f, Mathf.Abs(v));
        return Mathf.Clamp(rate, -cap, cap);
    }

    public MapConfig map = MapConfig.PeakRoad;
    PeakTrack track;
    PhotoTiles tiles;
    NearScenery near;
    OpenRoads open;          // Shenzhen: free driving on the whole road network
    CityBuilder city;
    CorridorWorld world;     // corridor map: roads, terrain and the frames of the other maps
    OpenRoads szCity;        // corridor map: lan's buildings as obstacles (Shenzhen frame)
    bool onStruct;           // on a bridge or in a tunnel (its edges are walls)
    float routeOff, routeNextSearch;
    int routeNearest;        // nearest route point when off the route (direction arrow)
    readonly List<(float s, string name)> routeNames = new List<(float, string)>();
    Transform car;
    readonly List<Transform> wheels = new List<Transform>();
    Camera cam;
    float finishS;
    float[] checkpoints;

    // physics state (hk-race step())
    float x, z, yaw, v, steer, y, grade, shake;
    float slip;   // low-speed drift slip angle: heading yaw, travel direction yaw - slip
    float flyAlt, flyRate;   // Roadster lift above the surface (m) and its rate (m/s)
    bool floatingNow; float waterYNow; WakeFx wakeFx;
    int idx;
    float s, d;

    // race
    enum State { Ready, Run, Done, Free }
    State state = State.Ready;
    float raceTime, best, flashT;
    int cp;
    string msg = "踩油门出发";

    // input
    bool inGas, inBrake, inLeft, inRight;
    public bool autoGas, autoSteer;   // used by the automated screenshot run
    public float steerOverride = float.NaN;   // automated runs: analog steering -1..1 instead of the buttons
    // for the smoke test's smoothness probe
    public float Speed => v;
    public float RouteOffset => d;
    public float HeadingError { get { var t = track.Tan[Mathf.Clamp(idx, 0, track.Count - 1)]; float ty = Mathf.Atan2(t.x, t.z); return Mathf.Atan2(Mathf.Sin(yaw - ty), Mathf.Cos(yaw - ty)); } }
    public Transform CarTransform => car;
    public Camera Cam => cam;
    float fps = 60f;
    float SteerInput() => float.IsNaN(steerOverride) ? steer : steerOverride;

    // Low-speed drift setting (pause sheet, default on): below ~68 km/h,
    // steering key + throttle breaks the rear loose - the nose turns into
    // the corner while the travel direction lags by the slip angle (up to
    // ~34 degrees), with extra yaw so it can donut from near standstill.
    // Releasing the throttle or straightening up lets the slip decay and
    // the car grips again. Above the speed window handling is unchanged.
    static bool driftLoaded, driftOn = true;
    public static bool LowSpeedDrift {
        get { if (!driftLoaded) { driftOn = PlayerPrefs.GetInt("drift.low", 1) == 1; driftLoaded = true; } return driftOn; }
        set { driftOn = value; driftLoaded = true; PlayerPrefs.SetInt("drift.low", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public float SlipAngle => slip;
    // advances yaw (with drift) and returns the travel-direction yaw to move along
    float DriftStep(float dt) {
        float st = SteerInput();
        bool active = LowSpeedDrift && inGas && !inBrake && !Airborne && !inGarage
                      && Mathf.Abs(st) > 0.55f && v > -0.5f && v < 19f;
        float target = active ? st * 0.60f * Mathf.Clamp01((v + 2f) / 8f) : 0f;
        slip += (target - slip) * Mathf.Min(1f, dt * (active ? 4.5f : 3.5f));
        if (!active && Mathf.Abs(slip) < 0.001f) slip = 0f;
        float rate = YawRate(v, st);
        if (active) {
            rate += st * Mathf.Lerp(1.15f, 0.35f, Mathf.Clamp01(v / 19f));   // power oversteer
            v -= v * 0.35f * dt * Mathf.Abs(slip) / 0.60f;                    // tyre scrub
            if (v > 11f) v -= (v - 11f) * 1.5f * dt;   // slide holds ~40 km/h instead of rocketing out of the window
        }
        yaw += rate * dt;
        return yaw - slip;
    }
    public float fixedStep;            // > 0: advance exactly this much per frame (automated run)
    public bool hud = true;

    // Loading runs over several frames behind a loading screen; each stage is guarded so one
    // failure is reported on screen (ErrorOverlay) instead of leaving a black screen.
    bool ready;
    public bool Ready => ready;
    string loadingStep = "准备";
    int loadingIndex, loadingTotal = 9;

    public string loadError;
    bool Stage(string name, System.Action action) {
        loadingStep = name; loadingIndex++;
        try { action(); return true; }
        catch (System.Exception e) {
            Debug.LogException(e); Debug.LogError($"PeakRoad: stage '{name}' failed");
            loadError = name + ": " + e.GetType().Name + " " + e.Message;   // night21: shown on the loading screen, not a silent stuck screen
            return false;
        }
    }

    System.Collections.IEnumerator Start() {
        Application.targetFrameRate = 60;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Shader.SetGlobalVector("_WorldOrigin", Vector3.zero);
        SetupWorld();                                  // camera first, so the loading screen renders
        yield return null;
        if (map.MergedWorld) {
            loadingTotal = 24;
            if (!Stage("世界和高度", () => {
                // floating origin: everything of the world hangs under WorldRoot, which is shifted
                // so the car stays within ~1 km of Unity's origin (coordinates here reach 24 km,
                // where float32 rendering made the car jitter by up to 0.65 px per frame)
                worldRoot = new GameObject("WorldRoot").transform;
                world = new GameObject("CorridorWorld").AddComponent<CorridorWorld>();
                world.transform.SetParent(worldRoot, false);
                world.LoadFrames(); world.LoadHeights();
                world.PeakRoot.SetParent(worldRoot, true); world.ShenzhenRoot.SetParent(worldRoot, true);
            })) yield break;
            yield return null;
            // night24 (lan: 建筑只看到春笋, 内存不够加载?): landmarks were built
            // LAST, after roads/city/surface/buildings/trees/signs/car, at the
            // loading memory peak - a Resources.Load failure there was a silent
            // warning and every tower vanished while Chunsun (built early with
            // the Shenzhen city) survived. Build them FIRST, right after the
            // frames/heights they need, while memory is lowest.
            if (map.Photomesh) Stage("香港地标", BuildHongKongLandmarks);
            yield return null;
        }
        if (!Stage("赛道", LoadTrack)) yield break;
        yield return null;
        if (map.MergedWorld) {
            if (!Stage("路网", world.LoadRoads)) yield break;
            yield return null;
            if (map.TrackFrame != null) Stage("赛道高度", FitTrackToRoads);
            Stage("深圳城市", BuildCorridorCity); yield return null;
            // no satellite/aerial texture (lan, 2026-12-19): the corridor ground
            // is procedural TerrainBlend everywhere, Shenzhen included
            var satRect = new Rect();
            Texture2D satTex = null;
            if (world.HasSurface) {   // baked ground + road surface, markings, guardrails
                Stage("地面和路面", () => world.LoadSurface(world.ShenzhenRoot, satRect, satTex));
                yield return null;
            } else {
                Stage("地形", () => world.BuildTerrain(world.ShenzhenRoot, satRect, satTex));
                yield return null;
                Stage("路肩", () => world.BuildVerges(world.ShenzhenRoot, satRect, satTex));
                yield return null;
            }
            Stage("海面", world.BuildSea);
            // ground by zone (lan, 2026-12-19): sea in front of Chunsun, stone paving
            // under buildings, golf-course grass beside Shahe West Road
            Stage("分区地面", () => GroundZones.Build(world.ShenzhenRoot, city,
                (x, z) => world.LocalGround(world.ShenzhenRoot, x, z), szCity)); yield return null;
            Stage("地下车库", world.BuildGarage); yield return null;
            Stage("山顶道", BuildCorridorPeakRoad); yield return null;
            Stage("香港楼宇", world.LoadBuildings); System.GC.Collect(); yield return null;   // night21: kits/gunzip garbage out before trees/signs allocate
            Stage("行道树", PlantCorridorTrees); yield return null;
            Stage("山林", () => forestTrees = world.LoadForest(p => InSign(p, 1), p => {
                var l3 = world.WorldToShenzhen.MultiplyPoint3x4(new Vector3(p.x, 0, p.y));
                if (!SeaCircuitArea.MovedAside(new Vector2(l3.x, l3.z), 17f, out var aside)) return p;
                seaTreesMoved++;
                var w3 = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(aside.x, 0, aside.y));
                return new Vector2(w3.x, w3.z);
            })); yield return null;
            Stage("路灯", () => world.BuildLamps(p => LampBlocked(p) || InSign(p, 2))); yield return null;
            Stage("护栏", () => world.Rails.LoadWBeams()); yield return null;
            Stage("路牌", BuildSigns); System.GC.Collect(); yield return null;
            Stage("牌坊凉亭", BuildChineseLandmarks); yield return null;
            Stage("红绿灯", BuildTrafficLights); yield return null;
        } else if (map.ShenzhenCity) { Stage("深圳城市", BuildShenzhenScenery); yield return null; }
        if (map.MergedWorld) { /* roads, terrain and trees were built above */ }
        else if (!map.OpenNetwork) {
            Stage("路面", () => BuildRoad(track, map, transform)); yield return null;
            Stage("护栏", () => BuildRails(track, transform, null, null)); Stage("路灯", () => BuildLamps(track, transform, null, null));
        } else {
            Stage("路网", () => { open = new OpenRoads(city); Debug.Log($"OpenRoads: {open.Roads} road segments, {open.Buildings} buildings"); });
            yield return null;
            Stage("行道树", PlantStreetTrees);
        }
        Stage("拱门", BuildGates); yield return null;
        if (!Stage("赛车", () => { car = BuildHypercar().transform; Urp.FollowReflections(car); ApplyLighting(); }))   // headlights on the built car yield break;
        if (map.Photomesh && world == null) Stage("香港地标", BuildHongKongLandmarks);   // standalone Peak Road (no corridor world to build them early in)
        // lan's city (and anything else) still on the built-in Standard shader: URP Lit
        int urpConverted = 0;
        foreach (var go in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()) urpConverted += Urp.ConvertStandard(go);
        Debug.Log($"URP: {urpConverted} Standard materials converted to URP Lit");
        yield return null;
        Debug.Log($"PeakRoad: track {track.Count} pts {track.Length:0} m, scene built in {sw.ElapsedMilliseconds} ms");

        if (map.Photomesh) {   // near-road terrain, trees and buildings rebuilt from models
            Stage("路边地形和树", () => {
                near = new GameObject("NearScenery").AddComponent<NearScenery>(); near.follow = car;
                if (world != null) near.transform.SetParent(world.PeakRoot, false);   // HK frame inside the corridor
            });
            yield return null;
        }
        Stage("实景瓦片", () => {
            tiles = new GameObject("Photomesh").AddComponent<PhotoTiles>();
            if (world != null) { tiles.transform.SetParent(world.PeakRoot, false); tiles.MaxBand = 1; }
            tiles.enabled = map.Photomesh;
            if (world == null) {   // standalone Peak Road: cut the photomesh BOC tower out (landmark model there)
                tiles.ClipTemplate = Resources.Load<Material>("PeakRoad/materials/PhotoClip");
                tiles.ClipCentre = new Vector2(161.6f, 1303.2f);
                tiles.ClipAxisU = new Vector2(0.962f, -0.274f);
                tiles.ClipAxisV = new Vector2(0.274f, 0.962f);
                tiles.ClipHalf = 29f;
            }
            // Hong Kong aerial/photomesh ground removed (lan 2026-12-23, like
            // Shenzhen): procedural surface/terrain + roads + buildings stay,
            // the photo ground tiles do not stream
            tiles.follow = null; tiles.enabled = false;
        });
        if (world != null) Stage("实景楼宇", () => {     // Hong Kong buildings from the LandsD photomesh
            photoBld = new GameObject("PhotomeshBuildings").AddComponent<PhotoTiles>();
            photoBld.Folder = "Corridor/photo"; photoBld.MaxBand = 1;
            photoBld.Template = Resources.Load<Material>("PeakRoad/materials/BuildingFar");   // 190 m .. 1 km, boxes nearer
            photoBld.LoadRadius = 1100f; photoBld.UnloadRadius = 1350f;
            photoBld.FollowDetail = true;       // nearer when the frame-rate guard lowers the detail
            photoBld.transform.SetParent(world.PeakRoot, false);
            // photomesh buildings also removed (lan confirmed 2026-12-23):
            // OSM procedural buildings/roads + Henderson + procedural ground stay
            photoBld.follow = null; photoBld.enabled = false;
            // cut the photomesh original out where our Henderson stands
            photoBld.ClipTemplate = Resources.Load<Material>("PeakRoad/materials/PhotoClip");
            photoBld.ClipCentre = new Vector2(230f, 1390f);
            photoBld.ClipAxisU = new Vector2(1f, 0f);
            photoBld.ClipAxisV = new Vector2(0f, 1f);
            photoBld.ClipHalf = 42f;
        });
        ResetRace(8f);
        Recentre(true);
        PlaceCar(0, true);                 // so the preloads below see the car where it starts
        sw.Restart();
        if (tiles != null && tiles.follow != null) {
            // spread the first load over frames so the loading screen keeps updating
            yield return tiles.PreloadAsync(car.position, 700f, 24, n => loadingStep = $"实景瓦片 {n}");
        }
        if (near != null) { loadingStep = "树木"; yield return null; Stage("树木", () => near.Prewarm(car.position, 180f)); }
        Debug.Log($"PeakRoad: preloaded {(tiles != null ? tiles.Loaded : 0)} photomesh tiles in {sw.ElapsedMilliseconds} ms");
        if (streetTrees != null) streetTrees.follow = car;
        if (forestTrees != null) forestTrees.follow = car;
        if (world != null) {
            world.follow = car;
            Stage("流式预载", () => { world.PreloadSurface(car.position); world.PreloadBuildings(car.position); });   // night21: spawn-area chunks only, rest stream in
            if (signs != null) signs.follow = car;
            if (world.Rails != null) {                       // guardrails: drawn near the car, broken by it
                world.Rails.follow = car;
                world.Rails.Ground = world.Ground;
                world.Rails.OnBreak = k => { shake = Mathf.Max(shake, 0.25f + 0.35f * k); if (engine != null) engine.Impact(0.5f + 0.5f * k, true); RailsBroken++; };
            }
        }
        Resources.UnloadUnusedAssets();   // garage browsing loaded every browsed car's model/textures; free the unused ones
        if (map.Photomesh) Stage("地标核验", VerifyLandmarks);   // night24: after the unload, prove every landmark still stands; rebuild once if not
        System.GC.Collect();   // night18: loading-stage garbage (gunzip buffers, bake lists) out before driving, not mid-frame
        engine = car.gameObject.AddComponent<CarAudio>();
        PlaceCar(0, true);
        Stage("车流", () => {
            if (world != null) traffic = Traffic.ForWorld(world, car, 110);
            else if (open == null) traffic = Traffic.ForTrack(track, car, 14);
            if (traffic != null) {
                if (worldRoot != null) traffic.transform.SetParent(worldRoot, false);
                PlaceCar(0, true);
                traffic.Populate();
            }
        });
        BuildMiniMap();                    // the HUD's minimap (the first raster is made on a worker thread)
        Stage("建造城市", LoadEditor);   // the player's own buildings / ground tiles / track pieces
        ready = true;
        if (CarChoice.UseImported && car != null)
            StartCoroutine(LoadImportedLater(car.gameObject));
    }

    // swap the fallback own car for the imported one once driving can start;
    // a garage-loaded import is reused from cache instantly, a cold parse
    // at worst hitches gameplay briefly instead of freezing the loader
    System.Collections.IEnumerator LoadImportedLater(GameObject root) {
        yield return null; yield return null;
        if (root != null) ImportedCar.LoadInto(root, CarChoice.ImportedPath);
    }

    // ------------------------------------------------------------ world
    void SetupWorld() {
        var sky = new Color(0.74f, 0.82f, 0.89f);
        cam = Camera.main;
        if (cam == null) {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            cam = go.AddComponent<Camera>();
            go.AddComponent<AudioListener>();
        }
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = sky;
        cam.nearClipPlane = 0.2f; cam.farClipPlane = map.FogEnd + 500f;
        cam.fieldOfView = 60f;

        var sun = new GameObject("Sun").AddComponent<Light>();
        sunLight = sun;
        sun.type = LightType.Directional;
        sun.intensity = 1.6f;                  // linear lighting + tone mapping (was 1.1 in gamma)
        sun.color = new Color(1f, 0.96f, 0.88f);
        sun.transform.rotation = Quaternion.Euler(48f, 135f, 0f);
        sun.shadows = LightShadows.Soft;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.78f, 0.84f, 0.92f);
        RenderSettings.ambientEquatorColor = new Color(0.62f, 0.66f, 0.66f);
        RenderSettings.ambientGroundColor = new Color(0.36f, 0.4f, 0.32f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = sky;
        RenderSettings.fogStartDistance = map.FogStart;
        RenderSettings.fogEndDistance = map.FogEnd;
        QualitySettings.shadowDistance = 60f;
        Urp.SetupCamera(cam, sun, sky);        // HDR, tone mapping, bloom, procedural sky, sky reflections
        ApplyLighting();                       // day / dusk (pause-sheet switch)
    }

    // ------------------------------------------------------------ Shenzhen scenery
    // lan's OSM city (buildings, landmarks, streets, props) without its own car/race, plus
    // the DEM ground in procedural terrain (no satellite image). x east, z north.
    void BuildShenzhenScenery() {
        CityBuilder.SceneryOnly = true;
        city = new GameObject("ShenzhenCity").AddComponent<CityBuilder>();
        var data = city.data;
        int nx = data.dem.nx, ny = data.dem.ny;
        var mk = new MeshKit();
        var ids = new int[nx, ny];
        for (int j = 0; j < ny; j++) for (int i = 0; i < nx; i++) {
            float x = Mathf.Lerp(data.bbox[0], data.bbox[2], i / (nx - 1f));
            float y = Mathf.Lerp(data.bbox[1], data.bbox[3], j / (ny - 1f));   // DEM rows run south -> north
            float h = data.dem.h[j * nx + i];
            float gy = h <= 0.05f ? -1.6f : h - 0.4f;   // sea bed under the water, never grass above it
            ids[i, j] = mk.Vertex(new Vector3(x, gy, y), new Vector2(i / (nx - 1f), j / (ny - 1f)), GroundTint(h, x, y));
        }
        for (int j = 0; j < ny - 1; j++) for (int i = 0; i < nx - 1; i++)
            mk.Quad(ids[i, j], ids[i, j + 1], ids[i + 1, j], ids[i + 1, j + 1]); // Cross(north, east) = up
        MeshKit.Object("Ground", mk.Build("ground", false), Urp.Terrain(), transform);
        var sea = new MeshKit(); float big = 30000f;
        sea.Face(new Vector3(-big, -0.6f, -big), new Vector3(-big, -0.6f, big), new Vector3(big, -0.6f, -big), new Vector3(big, -0.6f, big));
        MeshKit.Object("Sea", sea.Build("sea", false), Urp.Water(new Color(0.16f, 0.36f, 0.4f)), transform);
        // ground by zone: sea in front of Chunsun, stone paving under buildings,
        // golf-course grass beside Shahe West Road (DEM ground sits at h - 0.4)
        GroundZones.Build(transform, city, (x, z) => city.HeightAt(x, z), null, -0.4f);
    }

    // procedural ground tint by height (TerrainBlend vertex colour: rgb tint,
    // a = rock amount): urban grey-green lowland -> grass -> forest hills,
    // with a deterministic mottle so large flat areas are not one flat colour
    static Color32 GroundTint(float h, float x, float z) {
        Color c = h <= 0.05f ? new Color(0.10f, 0.28f, 0.30f)          // sea bed (under water)
                : h < 3f ? new Color(0.72f, 0.74f, 0.70f)              // urban stone/concrete lowland
                : h < 18f ? new Color(0.62f, 0.82f, 0.58f)             // city grass
                : h < 60f ? new Color(0.66f, 0.74f, 0.56f)             // green slopes
                : new Color(0.60f, 0.68f, 0.52f);                      // forest hills
        float n = 0.92f + 0.08f * Mathf.Sin(x * 0.011f + z * 0.017f) * Mathf.Sin(x * 0.0031f - z * 0.0053f);
        return new Color32((byte)(c.r * n * 255f), (byte)(c.g * n * 255f), (byte)(c.b * n * 255f), 0);
    }

    // Street trees on both sides of every road at least 12 m wide, every ~16 m, kept off
    // buildings, water and other carriageways.
    void PlantStreetTrees() {
        var trees = new GameObject("StreetTrees").AddComponent<TreeImpostors>();
        trees.DrawRadius = 1800f;
        var rnd = new System.Random(5);
        foreach (var r in city.data.roads) {
            if (r.p == null || r.p.Count < 4 || r.w < 12) continue;
            float carry = (float)rnd.NextDouble() * 16f;
            for (int i = 0; i + 3 < r.p.Count; i += 2) {
                var a = new Vector2(r.p[i], r.p[i + 1]); var b = new Vector2(r.p[i + 2], r.p[i + 3]);
                float len = Vector2.Distance(a, b); if (len < 1f) continue;
                var dir = (b - a) / len; var nrm = new Vector2(-dir.y, dir.x);
                for (float t = carry; t < len; t += 16f) {
                    foreach (var side in new[] { -1f, 1f }) {
                        var p = a + dir * t + nrm * side * (r.w / 2f + 3.5f + (float)rnd.NextDouble());
                        if (open.OnRoad(p) || open.IsWater(p)) continue;
                        var q = p; if (open.Collide(ref q, 2.5f) != Vector2.zero) continue;
                        float h = 6f + (float)rnd.NextDouble() * 6f;
                        int seed = rnd.Next();
                        trees.Add(new Vector3(p.x, open.Height(p.x, p.y) - 0.3f, p.y), h, TreeImpostors.ForHeight(h, seed),
                                  (float)rnd.NextDouble() * 6.283f, 0.85f + 0.25f * (float)rnd.NextDouble());
                    }
                }
                carry = (carry + len) % 16f;
            }
        }
        // trees on the golf course beside Shahe West Road (grass + trees, lan 2026-12-19)
        trees.Build();
        trees.follow = car != null ? car : null;
        streetTrees = trees;
    }
    TreeImpostors streetTrees;

    // ------------------------------------------------------------ 1. road
    static Texture2D RoadTexture(PeakTrack track, MapConfig map) {
        int W = map.Lanes > 2 ? 512 : 256; const int H = 512;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, anisoLevel = 8 };
        var px = new Color32[W * H];
        var rng = new System.Random(7);
        float half = track.RoadHalf, k = track.Kerb, total = 2 * (half + k);
        float metresPerPx = total / W;
        int X(float m) => Mathf.RoundToInt((m + half + k) / total * W);
        for (int yy = 0; yy < H; yy++)
            for (int xx = 0; xx < W; xx++) {
                int n = (int)((rng.NextDouble() - 0.5) * 34) + (rng.NextDouble() < 0.02 ? 25 : 0);
                byte g = (byte)Mathf.Clamp(74 + n, 0, 255);
                px[yy * W + xx] = new Color32(g, g, (byte)Mathf.Clamp(g + 2, 0, 255), 255);
            }
        void Fill(int x0, int x1, Color32 c, int y0 = 0, int y1 = H) {
            for (int yy = y0; yy < y1; yy++) for (int xx = Mathf.Max(0, x0); xx < Mathf.Min(W, x1); xx++) px[yy * W + xx] = c;
        }
        void Dark(int x0, int x1) { // tyre tracks
            for (int yy = 0; yy < H; yy++) for (int xx = x0; xx < x1; xx++) {
                var c = px[yy * W + xx]; px[yy * W + xx] = new Color32((byte)(c.r * 0.85f), (byte)(c.g * 0.85f), (byte)(c.b * 0.85f), 255);
            }
        }
        for (int ln = 0; ln < map.Lanes; ln++) foreach (var off in new[] { 0.28f, 0.72f }) { // tyre tracks in each lane
            float xm = -half + 2 * half * (ln + off) / map.Lanes; int c0 = X(xm);
            Dark(Mathf.Max(0, c0 - 10 * W / 256), Mathf.Min(W, c0 + 10 * W / 256));
        }
        var kerb = new Color32(154, 152, 144, 255);
        Fill(0, X(-half) - 5, kerb); Fill(X(half) + 5, W, kerb);
        for (int yy = 0; yy < H; yy += 32) { var seam = new Color32(125, 123, 116, 255); Fill(0, X(-half) - 5, seam, yy, yy + 2); Fill(X(half) + 5, W, seam, yy, yy + 2); }
        var yellow = new Color32(216, 178, 58, 255); var white = new Color32(233, 233, 230, 255);
        Fill(X(-half) - 4, X(-half) - 1, yellow); Fill(X(half) + 1, X(half) + 4, yellow);   // no-stopping kerb lines
        Fill(X(-half) + 2, X(-half) + 6, white); Fill(X(half) - 6, X(half) - 2, white);     // edge lines
        int lw = Mathf.Max(2, Mathf.RoundToInt(0.15f / metresPerPx)); // 15 cm lines
        if (map.CentreDoubleLine) { Fill(X(0) - lw - 2, X(0) - 2, white); Fill(X(0) + 2, X(0) + lw + 2, white); } // double white centre line
        else for (int ln = 1; ln < map.Lanes; ln++) {   // dashed lane dividers: 6 m line, 9 m gap (texture repeats every 9 m, so draw 2/5 of it)
            float xm = -half + 2 * half * ln / map.Lanes;
            Fill(X(xm) - lw / 2, X(xm) + lw / 2 + 1, white, 0, H * 2 / 3);
        }
        tex.SetPixels32(px); tex.Apply(true);
        return tex;
    }

    // ribbon along the track: offsets/dys across, normal up (or outward for vertical strips)
    static Mesh Ribbon(PeakTrack track, float[] offs, float[] dys, float vScale, bool uvByOffset) {
        var mk = new MeshKit();
        int cols = offs.Length;
        float total = offs[cols - 1] - offs[0];
        var ids = new int[track.Count, cols];
        for (int i = 0; i < track.Count; i++)
            for (int k = 0; k < cols; k++) {
                float u = uvByOffset ? (offs[k] - offs[0]) / Mathf.Max(1e-3f, total) : k / (float)(cols - 1);
                ids[i, k] = mk.Vertex(track.Edge(i, offs[k], dys[k]), new Vector2(u, track.S[i] / vScale));
            }
        for (int i = 0; i < track.Count - 1; i++)
            for (int k = 0; k < cols - 1; k++)
                mk.Quad(ids[i, k], ids[i + 1, k], ids[i, k + 1], ids[i + 1, k + 1]); // Cross(forward, right) = up
        return mk.Build("ribbon");
    }

    // the track's road (Peak Road map, and Peak Road inside the corridor map), under parent
    static void BuildRoad(PeakTrack track, MapConfig map, Transform parent) {
        float h = track.RoadHalf, k = track.Kerb, L = PeakTrack.RoadLift;
        var roadMat = MeshKit.Lit(new Color(0.85f, 0.85f, 0.85f), 0f, 0.15f);
        roadMat.mainTexture = RoadTexture(track, map);
        float crown = map.CentreDoubleLine ? 0.06f : 0.02f;
        MeshKit.Object("Road", Ribbon(track, new[] { -(h + k), -h, 0, h, h + k }, new[] { L + 0.12f, L, L + crown, L, L + 0.12f }, map.CentreDoubleLine ? 9f : 15f, true), roadMat, parent);
        // skirts hide gaps between the new road and the photomesh below
        var skirtMat = MeshKit.Lit(new Color(0.44f, 0.43f, 0.4f));
        var skirts = new MeshKit();
        foreach (var side in new[] { -1f, 1f }) Wall(track, skirts, side * (h + k), -4f, L + 0.12f, side);
        MeshKit.Object("Skirts", skirts.Build("skirts"), skirtMat, parent);
    }

    // vertical strip along the track at a lateral offset, facing `facing` (+1 right, -1 left);
    // no strip next to points marked in `gaps` (junctions)
    static void Wall(PeakTrack track, MeshKit mk, float off, float y0, float y1, float facing, bool[] gaps = null) {
        int n = track.Count;
        var lo = new int[n]; var hi = new int[n];
        for (int i = 0; i < n; i++) {
            lo[i] = mk.Vertex(track.Edge(i, off, y0), new Vector2(0, track.S[i] / 4f));
            hi[i] = mk.Vertex(track.Edge(i, off, y1), new Vector2(1, track.S[i] / 4f));
        }
        // Cross(up, forward) points right, Cross(forward, up) points left
        for (int i = 0; i < n - 1; i++) {
            if (gaps != null && (gaps[i] || gaps[i + 1])) continue;
            if (facing > 0) mk.Quad(lo[i], hi[i], lo[i + 1], hi[i + 1]);
            else mk.Quad(lo[i], lo[i + 1], hi[i], hi[i + 1]);
        }
    }

    // ------------------------------------------------------------ 3. guardrails (+ posts)
    // openL / openR (may be null): track points where a side road joins (no rail there)
    static void BuildRails(PeakTrack track, Transform parent, bool[] openL, bool[] openR) {
        var railMat = MeshKit.Lit(new Color(0.79f, 0.8f, 0.82f), 0.6f, 0.45f);
        var mk = new MeshKit();
        int n = track.Count;
        foreach (var side in new[] { -1f, 1f }) {
            float o = side * track.RailOff;
            var gaps = side < 0 ? openL : openR;
            Wall(track, mk, o, 0.45f, 0.85f, 1f, gaps);   // both faces: rails are seen from the road and from outside
            Wall(track, mk, o, 0.45f, 0.85f, -1f, gaps);
        }
        MeshKit.Object("Guardrails", mk.Build("rails"), railMat, parent);

        var posts = new MeshKit();
        for (int i = 0; i < n; i += 2)
            foreach (var side in new[] { -1f, 1f }) {
                var gaps = side < 0 ? openL : openR;
                if (gaps != null && gaps[i]) continue;
                var p = track.Edge(i, side * (track.RailOff + 0.08f), 0.47f);
                posts.Box(p, new Vector3(0.12f, 0.95f, 0.12f), Quaternion.LookRotation(track.Tan[i]));
            }
        MeshKit.Object("RailPosts", posts.Build("posts"), MeshKit.Lit(new Color(0.55f, 0.56f, 0.58f), 0.5f, 0.4f), parent);
    }

    // ------------------------------------------------------------ 4. lamps, gates
    static void BuildLamps(PeakTrack track, Transform parent, bool[] openL, bool[] openR) {
        var pole = new MeshKit(); var head = new MeshKit(); var pool = new MeshKit();
        for (int i = 9, k = 0; i < track.Count - 9; i += 18, k++) {
            float side = k % 2 == 1 ? 1f : -1f;
            var gaps = side < 0 ? openL : openR;
            if (gaps != null) { bool atJunction = false; for (int j = i - 4; j <= i + 4; j++) atJunction |= gaps[j]; if (atJunction) continue; }
            var p = track.Edge(i, side * (track.RailOff + 0.6f));
            var toRoad = -track.Right[i] * side;
            var rot = Quaternion.LookRotation(toRoad);
            pole.Box(p + Vector3.up * 3.75f, new Vector3(0.18f, 7.5f, 0.18f), rot);
            pole.Box(p + Vector3.up * 7.4f + toRoad * 0.8f, new Vector3(0.1f, 0.1f, 1.6f), rot);
            head.Box(p + Vector3.up * 7.3f + toRoad * 1.55f, new Vector3(0.35f, 0.16f, 0.6f), rot);
            // light pool under the head (night only via _PR_Night in the shader)
            var pc0 = p + Vector3.up * 0.06f + toRoad * 1.55f;
            int pc = pool.Vertex(pc0, new Vector2(0.5f, 0.5f));
            for (int j = 0; j <= 24; j++) {
                float a = Mathf.PI * 2 * j / 24;
                pool.Vertex(pc0 + track.Tan[i] * (Mathf.Cos(a) * 15f) + toRoad * (Mathf.Sin(a) * 10.5f),
                            new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
                if (j > 0) pool.Tri(pc, pc + j, pc + j + 1);
            }
        }
        MeshKit.Object("LampPoles", pole.Build("poles"), MeshKit.Lit(new Color(0.43f, 0.45f, 0.47f), 0.4f, 0.4f), parent);
        var heads = MeshKit.Object("LampHeads", head.Build("heads"), MeshKit.Glow(new Color(1f, 0.95f, 0.75f)), parent);
        lampHeadRenderers.Add(heads.GetComponent<MeshRenderer>());   // lit at night only (ApplyLighting)
        MeshKit.Object("LampPools", pool.Build("pools", false),
            new Material(Resources.Load<Material>("PeakRoad/materials/LampPool")), parent);
    }

    void BuildGates() {
        // 3D labels use the built-in Latin font: sharing the dynamic CJK system font between
        // TextMesh and IMGUI stalled the first frame on Linux, and the HUD carries the Chinese.
        if (map.FreeDrive) return;   // Journey free drive: no start/checkpoint/finish gates, only initial navigation
        Gate(StartS, map.StartLabel, new Color(0.11f, 0.31f, 0.48f));
        for (int i = 0; i < checkpoints.Length; i++) Gate(checkpoints[i], $"CHECKPOINT {i + 1}", new Color(0.06f, 0.54f, 0.45f));
        Gate(finishS, map.FinishLabel, new Color(0.7f, 0.15f, 0.17f));
    }

    void Gate(float atS, string text, Color color) {
        int i = track.IndexAt(atS);
        var root = new GameObject("Gate " + text).transform;
        root.SetParent(worldRoot != null ? worldRoot : transform, false);
        root.localPosition = track.P[i] + Vector3.up * PeakTrack.RoadLift;
        if (open != null) root.localPosition = new Vector3(track.P[i].x, open.Height(track.P[i].x, track.P[i].z), track.P[i].z);
        root.rotation = Quaternion.LookRotation(track.Tan[i]);
        float w = 2 * track.RailOff + 0.6f, h = 5.2f;
        if (world != null) {   // corridor: on the road at the route's level, as wide as that road
            var hit = world.Query(new Vector2(track.P[i].x, track.P[i].z), track.P[i].y, false, 4f);
            if (hit.ok) { root.localPosition = new Vector3(track.P[i].x, hit.h, track.P[i].z); w = 2 * hit.half + 0.8f; }
        }
        var mk = new MeshKit();
        foreach (var side in new[] { -1f, 1f }) mk.Box(new Vector3(side * w / 2, h / 2, 0), new Vector3(0.4f, h, 0.4f), Quaternion.identity);
        mk.Box(new Vector3(0, h - 0.3f, 0), new Vector3(w + 0.4f, 1.1f, 0.25f), Quaternion.identity);
        MeshKit.Object("frame", mk.Build("gate"), MeshKit.Lit(color, 0.1f, 0.4f), root);
        // one label, on the side facing approaching cars (the text shader draws through the
        // banner, so a second, mirrored label on the far side showed up overlapping)
        foreach (var dir in new[] { 1f }) {
            var label = new GameObject("label").AddComponent<TextMesh>();
            label.transform.SetParent(root, false);
            label.transform.localPosition = new Vector3(0, h - 0.3f, 0.14f * -dir);
            label.transform.localRotation = Quaternion.Euler(0, dir > 0 ? 0 : 180, 0);
            label.text = text; label.anchor = TextAnchor.MiddleCenter; label.alignment = TextAlignment.Center;
            label.characterSize = 0.06f; label.fontSize = 64; label.color = Color.white;
            var f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f != null) { label.font = f; label.GetComponent<MeshRenderer>().sharedMaterial = f.material; }
        }
    }

    // ------------------------------------------------------------ car (stylised U9 Xtreme-like hypercar)
    // Built from public dimensions (L 4966 / W 2029 / H 1295 mm, wheelbase 2900 mm, 20" wheels);
    // no manufacturer meshes or logos.
    // Hong Kong landmark towers, our own procedural models replacing the blurry LandsD
    // photomesh towers at their real sites. Peak frame: x = east, z = north, metres from
    // 22.2675 N, 114.1600 E (east = dLon * 103067, north = dLat * 110734). Model local axes
    // are x east / y north / z up, i.e. design yaw 0 in this frame; the FBX axis conversion
    // on import is not device-verified yet, so check orientations on device.
    void BuildHongKongLandmarks() {
        // Bank of China Tower: 52 x 52 m plan, roof 315 m, mast tips 367.4 m, four
        // triangular shafts N63/W126/E189/S315, site 22.27917 N, 114.16139 E.
        try { BuildLandmarkTower("boc_tower", "BankOfChinaTower", 143.3f, 1292.3f, 367.4f, 15f, sink: 12f); } catch (System.Exception e) { Debug.LogError($"landmark failed: {e.Message}"); loadError = "地标 " + e.Message; }
        // Two IFC: 415.4 m incl. open fin crown, site 22.28500 N, 114.15917 E
        // (verified; waterfront Central, ground fallback ~5 m in this frame).
        // Hunyuan 500k multi-view model (lan 2026-12-27, white crown in the
        // texture), welded-decimated like Henderson: 119,999 faces near,
        // 24,999 far beyond 1 km, real 57 x 57 m footprint / 415.4 m tip
        // baked into the FBX, base texture 4K -> 2K file (import cap 2048).
        try { BuildIfc(-85.5f, 1937.8f, 415.4f, 5f, "ifc_tower", "ifc_tower_far", "TwoIFC"); } catch (System.Exception e) { Debug.LogError($"landmark failed: {e.Message}"); loadError = "地标 " + e.Message; }
        // One IFC: 210 m, same design family (lan 2026-12-28: the shorter
        // one can be cut and placed too). Cut from the Two IFC Hunyuan
        // source: shaft 0-168 m + crown 373.4-415.4 m dropped to 168-210 m,
        // capped step under the crown; 60k near / 15k far, same texture and
        // glass shell. OSM footprint centre corridor 12052,-12718 (57x57 m,
        // h210) = Peak E-315.6/N1949.9, about 234 m west of Two IFC. The
        // two strange white lines (lan same day) were near-white UV islands
        // on the +/-x face strips: remapped onto a blue-glass atlas patch
        // in build_ifc_v2.py, crown/base white kept.
        try { BuildIfc(-315.6f, 1949.9f, 210f, 5f, "ifc_one", "ifc_one_far", "OneIFC"); } catch (System.Exception e) { Debug.LogError($"landmark failed: {e.Message}"); loadError = "地标 " + e.Message; }
        // ICC: 484 m, site 22.30339 N, 114.16017 E (verified; West Kowloon across the
        // harbour, ground fallback ~10 m in this frame). Sculta-rough
        // Blender-refined glass model (lan 2026-12-28, 3,620 tris) replaces
        // the procedural tower at the same site.
        try { BuildGlassLandmark("icc_tower", "ICC", 17.5f, 3974.2f, 484f, 10f, 0f, tall: true, cullDist: 9000f, hidePodium: true); } catch (System.Exception e) { Debug.LogError($"landmark failed: {e.Message}"); loadError = "地标 " + e.Message; }
        // Elements mall (圆方, lan 2026-12-29): the ICC podium, Sculta
        // rough + Blender refined, 3,880 tris, 320 x 200 m, roof garden
        // ~19 m (25 m to the tree tops the height scale keys on). Centre
        // 105 m east / 45 m north of the tower axis, so the ICC stands
        // on its southwest roof as built; entrance/sign face south.
        // The OSM Union Square podium footprint is already suppressed
        // (CorridorWorld: any footprint containing the ICC site point),
        // so nothing overlaps it.
        // fix150 (lan device: icc圆方 会展都压到路了): the Z-up FBX stands
        // up rotated 180 in plan, so yaw 180 puts the entrance/sign south
        // and the ICC plinth back on the southwest roof; centre moved
        // 20 m east and the footprint scaled to 238 x 180 m (was
        // 330 x 219) so the west wall clears the elevated Nga Cheung /
        // Austin Road West carriageways (road-overlap probe on
        // roads.bytes: 530 m of road under the footprint -> 5 m).
        try { BuildGlassLandmark("elements", "Elements", 142.5f, 4019.2f, 25f, 10f, 180f, tall: false, cullDist: 7000f, scaleX: 0.72f, scaleZ: 0.82f); } catch (System.Exception e) { Debug.LogError($"landmark failed: {e.Message}"); loadError = "地标 " + e.Message; }
        // Hong Kong Convention and Exhibition Centre: Wan Chai waterfront,
        // 1 Expo Drive. Position re-checked 2026-12-29 (lan: 会议中心位置
        // 再确认一下): published coordinates cluster 22.2835-22.2840 N,
        // 114.1728-114.1734 E (Wikipedia 22.28366/114.17285, gov attraction
        // point 22.28404/114.17335), centre ~22.2837/114.1731 = Peak
        // E1350/N1800. The old E1517/N1815 (114.1747 E) sat ~167 m too
        // far east, out in the harbour. 304 m wide x ~50 m high wave
        // roof, glass face to the harbour (north). Sculta rough +
        // Blender glass (lan 2026-12-28, 6,674 tris). Yaw turns the long
        // axis along the shore and the entrance canopy south.
        // fix150: yaw 168 -> 180 (long axis east-west, entrance canopy
        // south after the Z-up plan flip; lan: 会展是不是方向问题),
        // centre 40 m west / 50 m north toward the harbour and footprint
        // scaled to 290 x 100 m (was 304 x 125) so the south wall clears
        // Expo Drive / Harbour Road (road-overlap probe: 700 m -> 195 m,
        // major-road overlap 90 m -> 0).
        try { BuildGlassLandmark("hkcec", "HKCEC", 1310f, 1850f, 50f, 5f, 180f, tall: false, cullDist: 7000f, scaleX: 0.95f, scaleZ: 0.80f); } catch (System.Exception e) { Debug.LogError($"landmark failed: {e.Message}"); loadError = "地标 " + e.Message; }
        // The Henderson: 190 m, 2 Murray Road, site 22.28005 N, 114.16223 E.
        // Hunyuan model/texture, inner tower compressed 497,932 -> 120,000
        // faces welded decimate + texture file 4K -> 2K (lan 2026-12-27:
        // henderson还可以压缩吗 / 也弄一下; import already capped the
        // texture at 2048, so runtime texture is unchanged, package
        // FBX 20 MB -> 4.4 MB, silhouette/UV verified by readback render):
        // FBX geometry + the GLB's own base-colour JPG as a Unity asset,
        // plain URP Lit template material assigned in code. The glTFast
        // route rendered solid magenta on device in fix48 AND fix49
        // (runtime shader-graph / normal-map variant stripping), and the
        // processed FBX + Unlit tint + glass shell rendered white (fix44).
        try { BuildHenderson(230.0f, 1390.0f, 190f, 15f); } catch (System.Exception e) { Debug.LogError($"landmark failed: {e.Message}"); loadError = "地标 " + e.Message; }
        // Ping An Finance Centre, Futian Shenzhen: 599 m. Position set by
        // lan in the editor 2026-12-26: x=-6492 z=15041 y=-10.956 r=0
        // (corridor world metres, explicit base height, no yaw). STL
        // (29,412 faces, miniworld3d) converted to FBX, opaque glass
        // material in BuildLandmarkTower.
        if (world != null) BuildLandmarkTower("pingan_tower", "PingAnFinanceCentre", -6492f, 15041f, 599f, -10.956f, worldFrame: true, fixedY: -10.956f, yaw: 0f);
        // Shenzhen Bay Super Headquarters Tower C (深超总C塔, lan 2027-01-02):
        // Hunyuan 2M -> low topology 28,715 quad faces / 17,345 verts, smart UV,
        // texture 4K -> 2K file (8K not needed: 2K ASTC like Henderson/IFC, the
        // facade detail is in the geometry). Twin towers, east 399.8 m / west
        // 336 m, terraced podium; scaled to 400 m (footprint ~174 x 141 m).
        // Site approx 22.5245 N 113.9685 E (district centre, west of the central
        // green axis) = corridor x -7360, z 13790 - placement approximate,
        // device/editor verdict pending. Original model direct, texture only.
        if (world != null) { try { BuildLandmarkTower("c_tower", "CTower", -7360f, 13790f, 400f, 0f, worldFrame: true, texResource: "c_tower_tex"); } catch (System.Exception e) { Debug.LogError($"landmark failed: {e.Message}"); loadError = "地标 " + e.Message; } }
        // lan 2027-01-02: ICC/Henderson/中银全没了. Landmarks must never be
        // distance-disabled or left inactive: frustum culling alone decides.
        foreach (var nm in new[] { "BankOfChinaTower", "TwoIFC", "OneIFC", "ICC", "Elements", "HKCEC", "TheHenderson", "PingAnFinanceCentre", "CTower" }) {
            var go = GameObject.Find(nm);
            if (go == null) { if (world != null) Debug.LogError($"landmark {nm} NOT BUILT"); continue; }
            go.SetActive(true);
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                if (r.name.IndexOf("podium", System.StringComparison.OrdinalIgnoreCase) < 0) r.enabled = true;
            Debug.Log($"landmark {nm}: active, renderers on");
        }
        // drop CPU copies of landmark meshes (GPU resident only): the near
        // IFC/Henderson towers are 120k faces each and never read back
        foreach (var nm in new[] { "BankOfChinaTower", "TwoIFC", "OneIFC", "ICC", "Elements", "HKCEC", "TheHenderson", "PingAnFinanceCentre", "CTower" }) {
            var go = GameObject.Find(nm); if (go == null) continue;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null) mf.sharedMesh.UploadMeshData(true);
        }
    }

    // night24: prove the landmarks survived loading (memory peak +
    // UnloadUnusedAssets). Missing/inactive/flat -> destroy partials and
    // rebuild once, and say so on the loading screen instead of silently
    // shipping a skyline with only Chunsun.
    void VerifyLandmarks() {
        string[] names = { "BankOfChinaTower", "TwoIFC", "OneIFC", "ICC", "Elements", "HKCEC", "TheHenderson", "PingAnFinanceCentre", "CTower" };
        var bad = new System.Collections.Generic.List<string>();
        foreach (var nm in names) {
            var go = GameObject.Find(nm);
            if (go == null || !go.activeInHierarchy) { bad.Add(nm); continue; }
            var rs = go.GetComponentsInChildren<Renderer>(true);
            int en = 0; Bounds bb = default; bool have = false;
            foreach (var r in rs) { if (r.enabled) en++; if (!have) { bb = r.bounds; have = true; } else bb.Encapsulate(r.bounds); }
            Debug.Log($"landmark verify {nm}: renderers {rs.Length} enabled {en} size {(have ? bb.size.ToString() : "none")}");
            if (en == 0 || !have || bb.size.y < 10f) bad.Add(nm);
        }
        if (bad.Count == 0) return;
        Debug.LogError($"landmarks missing after loading: {string.Join(",", bad)} - rebuilding once");
        loadError = "地标重建 " + string.Join(",", bad);
        foreach (var nm in names) { var go = GameObject.Find(nm); if (go != null) Destroy(go); }
        BuildHongKongLandmarks();
    }

    // FBX material colour (fix151, lan device: ICC/HKCEC everything but
    // the glass white, unlike the Blender renders). Unity imports FBX
    // materials as URP Lit, whose colour property is _BaseColor - there
    // is no _Color, so reading _Color fell back to white for every
    // frame/roof/stone slot. Read _BaseColor first, then _Color, then
    // Material.color; if that still comes back white for a known
    // ICC/HKCEC/Elements part, use the colour read back from the FBX
    // itself (Blender principled base colour, 2026-12-29).
    static Color FbxMaterialColor(Material src, string nm) {
        Color col = Color.white;
        if (src != null) {
            if (src.HasProperty("_BaseColor")) col = src.GetColor("_BaseColor");
            else if (src.HasProperty("_Color")) col = src.GetColor("_Color");
            else col = src.color;
        }
        bool white = col.r > 0.98f && col.g > 0.98f && col.b > 0.98f;
        if (white && nm.Length > 0) {
            string n = nm.ToLowerInvariant();
            Color C(float r, float g, float b) => new Color(r, g, b, 1f);
            if (n.Contains("icc_band")) col = C(0.147f, 0.253f, 0.367f);
            else if (n.Contains("icc_crown")) col = C(0.214f, 0.342f, 0.477f);
            else if (n.Contains("icc_groove")) col = C(0.022f, 0.055f, 0.107f);
            else if (n.Contains("icc_mullion")) col = C(0.064f, 0.133f, 0.214f);
            else if (n.Contains("icc_podium")) col = C(0.263f, 0.296f, 0.319f);
            else if (n.Contains("hkcec_band")) col = C(0.263f, 0.380f, 0.448f);
            else if (n.Contains("hkcec_canopy")) col = C(0.604f, 0.621f, 0.638f);
            else if (n.Contains("hkcec_col")) col = C(0.380f, 0.406f, 0.434f);
            else if (n.Contains("hkcec_mullion")) col = C(0.100f, 0.171f, 0.233f);
            else if (n.Contains("hkcec_rib")) col = C(0.296f, 0.342f, 0.393f);
            else if (n.Contains("hkcec_roof")) col = C(0.477f, 0.523f, 0.570f);
            else if (n.Contains("hkcec_stone2")) col = C(0.448f, 0.420f, 0.367f);
            else if (n.Contains("hkcec_stone")) col = C(0.538f, 0.507f, 0.448f);
            else if (n.Contains("hkcec_wall")) col = C(0.570f, 0.538f, 0.477f);
            else if (n.StartsWith("band")) col = C(0.450f, 0.500f, 0.540f);
            else if (n.StartsWith("dark")) col = C(0.060f, 0.090f, 0.120f);
            else if (n.StartsWith("garden")) col = C(0.320f, 0.520f, 0.300f);
            else if (n.StartsWith("gold")) col = C(0.850f, 0.680f, 0.300f);
            else if (n.StartsWith("metal")) col = C(0.350f, 0.400f, 0.450f);
            else if (n.StartsWith("stone")) col = C(0.740f, 0.720f, 0.680f);
            else if (n.StartsWith("tree")) col = C(0.200f, 0.420f, 0.220f);
            else if (n.StartsWith("trunk")) col = C(0.350f, 0.250f, 0.180f);
            else if (n.StartsWith("wall")) col = C(0.800f, 0.770f, 0.720f);
        }
        return col;   // alpha preserved; callers force opaque
    }

    // Force a URP Lit material fully opaque and double-sided: alpha 1,
    // surface type opaque, no blending, depth write, cull off, opaque queue.
    static void ForceOpaque(Material m) {
        var c = m.color; c.a = 1f; m.color = c;
        if (m.HasProperty("_BaseColor")) { var b = m.GetColor("_BaseColor"); b.a = 1f; m.SetColor("_BaseColor", b); }
        if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 0f);
        if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
        if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f);
        if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", 1f);
        if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", 0f);
        if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", 1f);
        if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", 0f);
        if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 1f);
        if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
        m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.DisableKeyword("_ALPHATEST_ON");
        m.SetOverrideTag("RenderType", "Opaque");
        m.renderQueue = 2000;
    }

    // Two IFC Hunyuan tower: FBX geometry (near 120k / far 25k) + the
    // GLB's own base-colour texture as a Unity asset on the plain URP Lit
    // template, the Henderson route (glTFast magenta fix48/fix49, no
    // normal/MR maps). Far LOD beyond 1 km via HendersonLod with the same
    // material; near adds a Henderson-style glass shell (lan 2026-12-28):
    // the 25k far geometry scaled x1.018/x1.003 wearing HendersonGlass,
    // beyond 1 km it alone stays wearing the tower texture.
    void BuildIfc(float East, float North, float Height, float fallbackGroundY,
                  string nearName, string farName, string holderName) {
        var asset = Resources.Load<GameObject>(nearName);
        var farAsset = Resources.Load<GameObject>(farName);
        var tex = Resources.Load<Texture2D>("ifc_tex");
        if (asset == null || tex == null) { Debug.LogError(holderName + " FBX/texture missing"); loadError = "地标缺失 " + holderName; return; }
        float groundY = world != null ? world.LocalGround(world.PeakRoot, East, North) : fallbackGroundY;
        if (float.IsNaN(groundY) || float.IsInfinity(groundY) || Mathf.Abs(groundY) > 500f) groundY = fallbackGroundY;
        var holder = new GameObject(holderName).transform;
        holder.SetParent(world != null ? world.PeakRoot : transform, false);
        holder.localPosition = new Vector3(East, groundY, North);
        var mat = Urp.LandmarkLit(Color.white, 0f, 0.5f, 1f);  // night: lit panes, not whole-texture emission
        mat.name = "IFC";
        ForceOpaque(mat);
        mat.SetTexture("_BaseMap", tex);
        mat.mainTexture = tex;
        Renderer[] Place(GameObject src, bool castShadow, Material material) {
            var inst = Instantiate(src);
            inst.transform.SetParent(holder, false);
            var rends = inst.GetComponentsInChildren<Renderer>();
            if (rends.Length == 0) { Destroy(inst); return rends; }
            Bounds Measure() { var bb = rends[0].bounds; for (int i = 1; i < rends.Length; i++) bb.Encapsulate(rends[i].bounds); return bb; }
            Quaternion bestRot = Quaternion.identity; float bestRatio = 0f;
            foreach (var r in new[] { Quaternion.identity, Quaternion.Euler(-90, 0, 0), Quaternion.Euler(0, 0, 90) }) {
                inst.transform.localRotation = r;
                var bb = Measure();
                float ratio = bb.size.y / Mathf.Max(1e-6f, Mathf.Max(bb.size.x, bb.size.z));
                if (ratio > bestRatio) { bestRatio = ratio; bestRot = r; }
            }
            inst.transform.localRotation = bestRot;
            var b0 = Measure();
            float sc = b0.size.y > 1e-6f ? Height / b0.size.y : 0f;
            if (bestRatio < 2f || sc <= 0f || float.IsInfinity(sc)) {
                Debug.LogWarning($"{holderName} FBX rejected (size {b0.size})"); Destroy(inst); return new Renderer[0];
            }
            // multiply, never assign (FBX root unit scale, Henderson pitfall)
            inst.transform.localScale = inst.transform.localScale * sc;
            var b1 = Measure();
            var cLocal = holder.InverseTransformPoint(b1.center);
            var minLocal = holder.InverseTransformPoint(b1.min);
            inst.transform.localPosition = new Vector3(-cLocal.x, -minLocal.y, -cLocal.z);
            foreach (var col in inst.GetComponentsInChildren<Collider>()) Destroy(col);
            foreach (var r in rends) {
                var ms = r.sharedMaterials;
                for (int i = 0; i < ms.Length; i++) ms[i] = material;
                r.sharedMaterials = ms;
                r.enabled = true;
                r.shadowCastingMode = castShadow
                    ? UnityEngine.Rendering.ShadowCastingMode.On
                    : UnityEngine.Rendering.ShadowCastingMode.Off;
                r.gameObject.layer = Urp.NoReflectLayer;
                r.receiveShadows = false;
                if (r is MeshRenderer mr) mr.allowOcclusionWhenDynamic = false;
            }
            var bf = Measure();
            Debug.Log($"{holderName} {(castShadow ? "far" : "near")}: raw {b0.size} scale {sc:0.###} worldSize {bf.size} renderers {rends.Length}");
            return rends;
        }
        var near = Place(asset, castShadow: false, mat);   // 120k must not enter shadow/reflection every frame
        if (near.Length == 0) { Destroy(holder.gameObject); return; }
        if (farAsset != null) {
            var glassMat = Urp.HendersonGlass();
            glassMat.name = "IFCGlass";
            var far = Place(farAsset, castShadow: true, glassMat);   // 25k shell casts the tower shadow
            if (far.Length > 0) {
                // clearance about the tower axis (holder origin is ground centre)
                var root = far[0].transform;
                while (root.parent != null && root.parent != holder) root = root.parent;
                var shellHolder = new GameObject(holderName + "GlassShell").transform;
                shellHolder.SetParent(holder, false);
                root.SetParent(shellHolder, true);
                shellHolder.localScale = new Vector3(1.018f, 1.003f, 1.018f);
                var lod = shellHolder.gameObject.AddComponent<HendersonLod>();
                lod.inner = near; lod.shell = far;
                lod.glassMat = glassMat; lod.texMat = mat;
            }
        }
    }

    void BuildHenderson(float East, float North, float Height, float fallbackGroundY) {
        var asset = Resources.Load<GameObject>("henderson_tower");
        var tex = Resources.Load<Texture2D>("henderson_tex");
        if (asset == null || tex == null) { Debug.LogError("TheHenderson FBX/texture missing"); loadError = "地标缺失 TheHenderson"; return; }
        float groundY = world != null ? world.LocalGround(world.PeakRoot, East, North) : fallbackGroundY;
        if (float.IsNaN(groundY) || float.IsInfinity(groundY) || Mathf.Abs(groundY) > 500f) groundY = fallbackGroundY;
        var holder = new GameObject("TheHenderson").transform;
        holder.SetParent(world != null ? world.PeakRoot : transform, false);
        holder.localPosition = new Vector3(East, groundY, North);
        var inst = Instantiate(asset);
        inst.transform.SetParent(holder, false);
        var rends = inst.GetComponentsInChildren<Renderer>();
        if (rends.Length == 0) { Debug.LogWarning("TheHenderson FBX has no renderers"); Destroy(holder.gameObject); return; }
        Bounds Measure() { var bb = rends[0].bounds; for (int i = 1; i < rends.Length; i++) bb.Encapsulate(rends[i].bounds); return bb; }
        // FBX may import Y-up or Z-up: keep the orientation where the tower is tallest
        Quaternion bestRot = Quaternion.identity; float bestRatio = 0f;
        foreach (var r in new[] { Quaternion.identity, Quaternion.Euler(-90, 0, 0), Quaternion.Euler(0, 0, 90) }) {
            inst.transform.localRotation = r;
            var bb = Measure();
            float ratio = bb.size.y / Mathf.Max(1e-6f, Mathf.Max(bb.size.x, bb.size.z));
            if (ratio > bestRatio) { bestRatio = ratio; bestRot = r; }
        }
        inst.transform.localRotation = bestRot;
        var b0 = Measure();
        float sc = b0.size.y > 1e-6f ? Height / b0.size.y : 0f;
        if (bestRatio < 2f || sc <= 0f || float.IsInfinity(sc)) {
            Debug.LogWarning($"TheHenderson FBX rejected (size {b0.size})"); Destroy(holder.gameObject); return;
        }
        // Multiply, never assign: FBX roots can carry a unit scale (100 for
        // cm exports - Henderson/Ping An). b0 was measured WITH that scale,
        // so assigning sc alone shrank both towers to 1/100 height
        // (1.9 m / 6.0 m, invisible on device; autoshot log 2026-12-23).
        inst.transform.localScale = inst.transform.localScale * sc;
        var b1 = Measure();
        var cLocal = holder.InverseTransformPoint(b1.center);
        var minLocal = holder.InverseTransformPoint(b1.min);
        inst.transform.localPosition = new Vector3(-cLocal.x, -minLocal.y, -cLocal.z);
        foreach (var col in inst.GetComponentsInChildren<Collider>()) Destroy(col);
        // Original base-colour texture on PeakRoad/LandmarkLit (template
        // in Resources, lit-pane grid at night). No normal/metallic-
        // roughness maps: those runtime Lit variants are what stripped
        // to magenta. Matte glass: metallic 0, smoothness 0.5.
        var mat = Urp.LandmarkLit(Color.white, 0f, 0.5f, 1f);  // night: lit panes, not whole-texture emission
        mat.name = "Henderson";
        ForceOpaque(mat);
        mat.SetTexture("_BaseMap", tex);
        mat.mainTexture = tex;
        foreach (var r in rends) {
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++) ms[i] = mat;
            r.sharedMaterials = ms;
            r.enabled = true;
            // the 120,000-face inner tower must not go into the shadow map or the
            // reflection probe every frame (lan device 2026-12-25: 2.95M tris /
            // 1560 MB at the tower, memory and tris not dropping): the 25k shell
            // casts the tower's shadow instead, same silhouette
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.gameObject.layer = Urp.NoReflectLayer;
            if (r is MeshRenderer mr) mr.allowOcclusionWhenDynamic = false;
        }
        // No distance LOD: frustum culling already skips the draw when the
        // tower is off-screen. The old HendersonLod hid renderers when
        // Camera.main was >30 km away - the car starts in Shenzhen (~34 km
        // from Central), so the tower stayed hidden in the city editor's
        // Hong Kong aerial view while the BOC next door showed (lan
        // 2026-12-23: 中银修好了 其他看不到).
        // Transparent glass shell (lan 2026-12-24: tower seen on device,
        // add the shell): scaled XY x1.018 / height x1.003 about the tower
        // centre axis, HendersonGlass dark smoked shell alpha 0.38 face-on
        // with fresnel to 0.88 at grazing, depth write off, front faces
        // only, no shadows; beyond 1 km the shell geometry alone stays,
        // wearing the tower texture (HendersonLod). The shell is a
        // decimated copy of the tower geometry (henderson_shell.fbx,
        // 25,000 faces, welded then decimated in Blender, lan confirmed
        // the render 2026-12-25): duplicating the inner mesh cost another
        // +497,932 tris and made the Hong Kong hills submit ~3M tris.
        // The inner original model is untouched.
        var shellAsset = Resources.Load<GameObject>("henderson_shell");
        if (shellAsset == null) {
            Debug.LogWarning("TheHenderson shell FBX missing (Resources/henderson_shell); no glass shell");
            return;
        }
        var shellHolder = new GameObject("TheHendersonGlassShell").transform;
        shellHolder.SetParent(holder, false);
        shellHolder.localScale = new Vector3(1.018f, 1.003f, 1.018f);
        var shell = Instantiate(shellAsset);
        shell.transform.SetParent(shellHolder, false);
        shell.transform.localRotation = inst.transform.localRotation;
        shell.transform.localScale = inst.transform.localScale;
        shell.transform.localPosition = inst.transform.localPosition;
        foreach (var col in shell.GetComponentsInChildren<Collider>()) Destroy(col);
        // Align by measured bounds, not by trusting the FBX root scale:
        // the shell export may carry a different unit scale than the tower
        // FBX (the 1/100-height pitfall above). Scale uniformly so the
        // shell height matches the inner tower, then centre it on the
        // tower axis with bases level; shellHolder then applies the
        // x1.018 / x1.003 clearance.
        var shellRends0 = shell.GetComponentsInChildren<Renderer>();
        Bounds MeasureOf(Renderer[] rs) { var bb = rs[0].bounds; for (int i = 1; i < rs.Length; i++) bb.Encapsulate(rs[i].bounds); return bb; }
        var innerB = Measure();
        var shellB0 = MeasureOf(shellRends0);
        if (shellB0.size.y > 1e-6f) {
            float fix = innerB.size.y / shellB0.size.y;
            shell.transform.localScale = shell.transform.localScale * fix;
            var shellB1 = MeasureOf(shellRends0);
            var delta = new Vector3(innerB.center.x - shellB1.center.x,
                                    innerB.min.y - shellB1.min.y,
                                    innerB.center.z - shellB1.center.z);
            shell.transform.localPosition += shellHolder.InverseTransformVector(delta);
            var shellBf = MeasureOf(shellRends0);
            int shellTris = 0;
            foreach (var mf in shell.GetComponentsInChildren<MeshFilter>())
                if (mf.sharedMesh != null) shellTris += (int)mf.sharedMesh.GetIndexCount(0) / 3;   // triangles[] throws: FBX mesh isReadable=false
            Debug.Log($"TheHenderson shell: {shellTris} tris innerSize {innerB.size} shellSize {shellBf.size} ratio {shellBf.size.x / innerB.size.x:0.000}/{shellBf.size.y / innerB.size.y:0.000}/{shellBf.size.z / innerB.size.z:0.000}");
        }
        var shellMat = Urp.HendersonGlass();
        shellMat.name = "HendersonGlass";
        var shellRends = shell.GetComponentsInChildren<Renderer>();
        foreach (var r in shellRends) {
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++) ms[i] = shellMat;
            r.sharedMaterials = ms;
            r.enabled = true;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;   // casts for the inner tower (above)
            r.gameObject.layer = Urp.NoReflectLayer;
            r.receiveShadows = false;
            if (r is MeshRenderer mr) mr.allowOcclusionWhenDynamic = false;
        }
        var lod = shellHolder.gameObject.AddComponent<HendersonLod>();
        lod.inner = rends; lod.shell = shellRends;
        lod.glassMat = shellMat; lod.texMat = mat;
        var bf = Measure();
        Debug.Log($"TheHenderson: FBX at E{East} N{North} ground {groundY:0.0} m raw {b0.size} scale {sc:0.###} renderers {rends.Length} tex {tex.width}x{tex.height} worldCentre {bf.center} worldSize {bf.size} parent {(holder.parent != null ? holder.parent.name : "none")}");
    }

    // sink: bury the model's base this far below ground (the BOC model's white stone
    // podium, 74 m square and 10 m tall, clipped through the LandsD photomesh podium and
    // the terrain; sunk 12 m it reads as an underground garage/podium and the shafts
    // emerge from the ground, hiding the overlap. The model is scaled so the mast tip
    // stays Height above ground.)
    void BuildLandmarkTower(string resource, string holderName, float East, float North,
                            float Height, float fallbackGroundY, float sink = 0f, bool worldFrame = false, float? fixedY = null, float yaw = 0f, string texResource = null) {
        var asset = Resources.Load<GameObject>(resource);
        if (asset == null) { Debug.LogError($"{holderName} model missing (Resources/{resource})"); loadError = "地标缺失 " + holderName; return; }
        // merged world: ground from the corridor height grid, in Peak-frame coordinates;
        // Peak Road alone has no height grid, so use the same ground height in this frame
        float groundY = fixedY ?? (worldFrame && world != null ? world.Ground(new Vector2(East, North))
            : world != null ? world.LocalGround(world.PeakRoot, East, North) : fallbackGroundY);
        var holder = new GameObject(holderName).transform;
        // worldFrame coords are corridor-world metres: the holder MUST hang
        // under WorldRoot like everything else placed in world coordinates,
        // or the floating-origin recentre (worldRoot.position = -origin)
        // leaves it displaced by the origin (Ping An invisible on device
        // fix53: unparented at (1843,14776) while the rendered city sat
        // near Unity's origin, ~15 km away from its site).
        if (worldFrame) { if (worldRoot != null) holder.SetParent(worldRoot, false); }
        else holder.SetParent(world != null ? world.PeakRoot : transform, false);
        holder.localPosition = new Vector3(East, groundY - sink, North);
        holder.localRotation = Quaternion.Euler(0f, yaw, 0f);
        var inst = Instantiate(asset);
        inst.transform.SetParent(holder, false);
        var rends = inst.GetComponentsInChildren<Renderer>();
        if (rends.Length == 0) { Debug.LogWarning($"{holderName} model has no renderers"); Destroy(holder.gameObject); return; }
        Bounds Measure() { var bb = rends[0].bounds; for (int i = 1; i < rends.Length; i++) bb.Encapsulate(rends[i].bounds); return bb; }
        // FBX may import Y-up or Z-up: keep the orientation where the tower is tallest (as Chunsun)
        Quaternion bestRot = Quaternion.identity; float bestRatio = 0f;
        foreach (var r in new[] { Quaternion.identity, Quaternion.Euler(-90, 0, 0), Quaternion.Euler(0, 0, 90) }) {
            inst.transform.localRotation = r;
            var bb = Measure();
            float ratio = bb.size.y / Mathf.Max(1e-6f, Mathf.Max(bb.size.x, bb.size.z));
            if (ratio > bestRatio) { bestRatio = ratio; bestRot = r; }
        }
        inst.transform.localRotation = bestRot;
        var b0 = Measure();
        float sc = b0.size.y > 1e-6f ? (Height + sink) / b0.size.y : 0f;
        if (bestRatio < 2f || sc <= 0f || float.IsInfinity(sc)) {
            Debug.LogWarning($"{holderName} model rejected (size {b0.size})"); Destroy(holder.gameObject); return;
        }
        // Multiply, never assign: FBX roots can carry a unit scale (100 for
        // cm exports - Henderson/Ping An). b0 was measured WITH that scale,
        // so assigning sc alone shrank both towers to 1/100 height
        // (1.9 m / 6.0 m, invisible on device; autoshot log 2026-12-23).
        inst.transform.localScale = inst.transform.localScale * sc;
        var b1 = Measure();
        // centre the footprint on the site and stand the base on the ground, in holder space
        var cLocal = holder.InverseTransformPoint(b1.center);
        var minLocal = holder.InverseTransformPoint(b1.min);
        inst.transform.localPosition = new Vector3(-cLocal.x, -minLocal.y, -cLocal.z);
        foreach (var col in inst.GetComponentsInChildren<Collider>()) Destroy(col);
        // glass curtain-wall grid texture from Resources (FBX-embedded textures are unreliable;
        // boc_facade is the same facade_grid.png the IFC/ICC models were built with)
        // Opaque, double-sided landmark materials (lan device photo
        // 2026-12-23: BOC glass panels looked transparent, truss showing
        // through). The BOC glass is 8 single-sided sheet polygons, so
        // back-face culling made whole triangular panels vanish from some
        // angles; FBX-imported materials can also arrive transparent.
        // Rebuild every slot on the plain URP Lit template: alpha 1,
        // surface opaque, depth write on, cull off. Colour preserved,
        // glass/roof slots get the facade grid texture.
        var tex = Resources.Load<Texture2D>("boc_facade");
        var ownTex = texResource != null ? Resources.Load<Texture2D>(texResource) : null;
        if (texResource != null && ownTex == null) { Debug.LogError($"{holderName} texture missing (Resources/{texResource})"); loadError = "地标缺失 " + holderName; }
        foreach (var r in rends) {
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++) {
                var src = ms[i];
                var nm = src != null ? src.name : "";
                bool glass = nm.IndexOf("Glass", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                             nm.IndexOf("Roof", System.StringComparison.OrdinalIgnoreCase) >= 0;
                var col = FbxMaterialColor(src, nm);
                if (glass && col.a < 0.99f) col = new Color(0.54f, 0.64f, 0.70f, 1f);
                // Ping An silver-grey-white (lan 2026-12-26): its FBX glass
                // colour is blue (0.45,0.62,0.72); override, grid texture stays
                bool silverTower = holderName == "PingAnFinanceCentre";
                if (silverTower) col = new Color(0.84f, 0.87f, 0.90f, 1f);
                col.a = 1f;
                var m = Urp.LandmarkLit(col, silverTower ? 0.35f : glass ? 0.1f : 0f, glass ? 0.85f : 0.4f,
                                        glass || ownTex != null ? 1f : 0f);   // panes on glass/textured slots only
                m.name = nm;
                ForceOpaque(m);
                if (ownTex != null) { m.SetTexture("_BaseMap", ownTex); m.mainTexture = ownTex; }
                else if (glass && tex != null) { m.SetTexture("_BaseMap", tex); m.mainTexture = tex; }
                else if (src != null && src.mainTexture != null) { m.SetTexture("_BaseMap", src.mainTexture); m.mainTexture = src.mainTexture; }
                ms[i] = m;
            }
            r.sharedMaterials = ms;
            r.enabled = true;
            if (r is MeshRenderer mr) mr.allowOcclusionWhenDynamic = false;
        }
        var bf = Measure();
        Debug.Log($"{holderName}: at E{East} N{North} ground {groundY:0.0} m sink {sink:0} m, up={bestRot.eulerAngles} raw {b0.size} scale {sc:0.###} worldCentre {bf.center} worldSize {bf.size} parent {(holder.parent != null ? holder.parent.name : "none")} renderers {rends.Length}");
    }


    // Sculta-rough Blender-refined glass landmarks (ICC / HKCEC, lan
    // 2026-12-28, glass reworked 2026-12-29): FBX parts already split -
    // glass slots (material name contains glass, liner excluded) wear
    // the E6Glass fresnel transparent glass: alpha 0.5 face-on, fresnel
    // to 1.0 grazing, Cull Off. HendersonGlass is Cull Back, and an
    // FBX-imported shell whose winding flips on axis conversion loses
    // its whole glass face from outside, leaving only the dark liner -
    // the e6 taxi glass shader is the same fresnel with Cull Off for
    // exactly that reason. Liner stays opaque dark behind the glass,
    // frames/roof/stone opaque Lit with their FBX colours.
    // Distance-culled whole (frustum alone leaves a 484 m tower
    // submitting from Shenzhen).
    void BuildGlassLandmark(string resource, string holderName, float East, float North,
                            float Height, float fallbackGroundY, float yaw, bool tall, float cullDist,
                            float scaleX = 1f, float scaleZ = 1f, bool hidePodium = false) {
        var asset = Resources.Load<GameObject>(resource);
        if (asset == null) { Debug.LogError($"{holderName} model missing (Resources/{resource})"); loadError = "地标缺失 " + holderName; return; }
        float groundY = world != null ? world.LocalGround(world.PeakRoot, East, North) : fallbackGroundY;
        if (float.IsNaN(groundY) || float.IsInfinity(groundY) || Mathf.Abs(groundY) > 500f) groundY = fallbackGroundY;
        var holder = new GameObject(holderName).transform;
        holder.SetParent(world != null ? world.PeakRoot : transform, false);
        holder.localPosition = new Vector3(East, groundY, North);
        holder.localRotation = Quaternion.Euler(0f, yaw, 0f);
        holder.localScale = new Vector3(scaleX, 1f, scaleZ);   // footprint fit (fix150 road clearance)
        var inst = Instantiate(asset);
        inst.transform.SetParent(holder, false);
        var rends = inst.GetComponentsInChildren<Renderer>();
        if (rends.Length == 0) { Debug.LogWarning($"{holderName} model has no renderers"); Destroy(holder.gameObject); return; }
        Bounds Measure() { var bb = rends[0].bounds; for (int i = 1; i < rends.Length; i++) bb.Encapsulate(rends[i].bounds); return bb; }
        // FBX may import Y-up or Z-up: ICC keeps the tallest orientation,
        // HKCEC (304 wide x 50 high) keeps the flattest.
        Quaternion bestRot = Quaternion.identity; float bestScore = -1f;
        foreach (var r in new[] { Quaternion.identity, Quaternion.Euler(-90, 0, 0), Quaternion.Euler(0, 0, 90) }) {
            inst.transform.localRotation = r;
            var bb = Measure();
            float score = tall ? bb.size.y : 1f / Mathf.Max(1e-6f, bb.size.y);
            if (score > bestScore) { bestScore = score; bestRot = r; }
        }
        inst.transform.localRotation = bestRot;
        var b0 = Measure();
        float sc = b0.size.y > 1e-6f ? Height / b0.size.y : 0f;
        if (sc <= 0f || float.IsInfinity(sc)) {
            Debug.LogWarning($"{holderName} model rejected (size {b0.size})"); Destroy(holder.gameObject); return;
        }
        inst.transform.localScale = inst.transform.localScale * sc;   // multiply, never assign (FBX unit scale)
        var b1 = Measure();
        var cLocal = holder.InverseTransformPoint(b1.center);
        var minLocal = holder.InverseTransformPoint(b1.min);
        inst.transform.localPosition = new Vector3(-cLocal.x, -minLocal.y, -cLocal.z);
        foreach (var col in inst.GetComponentsInChildren<Collider>()) Destroy(col);
        // Henderson route (lan 2026-12-29: 看 Henderson 怎么做): colour
        // comes from the inner model, the glass shell only adds fresnel.
        // Henderson's inner model carries a texture; ICC/HKCEC/Elements
        // have no texture, only a plain liner - that is why they read
        // white when the shell was asked to supply the colour from sky
        // reflection. So the liner wears the silver-blue curtain
        // (GlassFacade: procedural mullions/spandrels, silver-blue
        // interior, no UVs needed) and the shell drops to alpha 0.06
        // face-on, fresnel to 0.88 grazing, like Henderson's.
        var glassMat = Urp.E6Glass();   // Cull Off fresnel shell (see above)
        glassMat.name = holderName + "Glass";
        if (glassMat.HasProperty("_BaseColor"))
            glassMat.SetColor("_BaseColor", new Color(0.10f, 0.16f, 0.24f, 0.06f));
        if (glassMat.HasProperty("_FresnelMax")) glassMat.SetFloat("_FresnelMax", 0.88f);
        if (glassMat.HasProperty("_ReflTint"))
            glassMat.SetColor("_ReflTint", new Color(0.55f, 0.68f, 0.85f, 1f));
        if (glassMat.HasProperty("_ReflScale")) glassMat.SetFloat("_ReflScale", 0.55f);
        if (glassMat.HasProperty("_Smoothness")) glassMat.SetFloat("_Smoothness", 0.96f);
        var linerMat = Urp.GlassFacade(false, twoSided: true);
        linerMat.name = holderName + "Curtain";
        bool pale = holderName == "Elements";   // 圆方下部淡蓝色 (lan)
        linerMat.SetColor("_GlassTint", pale ? new Color(0.42f, 0.63f, 0.80f) : new Color(0.40f, 0.55f, 0.72f));
        linerMat.SetColor("_Interior", pale ? new Color(0.30f, 0.47f, 0.62f) : new Color(0.20f, 0.32f, 0.46f));
        linerMat.SetColor("_Frame", new Color(0.62f, 0.66f, 0.70f));
        linerMat.SetFloat("_TintFromColour", 0f);
        linerMat.SetFloat("_Reflectance", 0.22f);
        linerMat.SetFloat("_Panel", pale ? 2.5f : 1.5f);
        linerMat.SetFloat("_Floor", pale ? 4.5f : 3.8f);
        linerMat.SetFloat("_ZUp", 1f);   // FBX local space is Z-up (fix149)
        var matCache = new System.Collections.Generic.Dictionary<string, Material>();
        foreach (var r in rends) {
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++) {
                var src = ms[i];
                var nm = src != null ? src.name : "";
                bool isLiner = nm.IndexOf("liner", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (isLiner) { ms[i] = linerMat; continue; }
                if (nm.IndexOf("glass", System.StringComparison.OrdinalIgnoreCase) >= 0) { ms[i] = glassMat; continue; }
                if (!matCache.TryGetValue(nm, out var m)) {
                    var col = FbxMaterialColor(src, nm);
                    col.a = 1f;
                    m = Urp.LandmarkLit(col, 0.1f, 0.55f, 0f);   // frame/stone: wash only, liner carries the panes
                    m.name = nm;
                    ForceOpaque(m);
                    matCache[nm] = m;
                }
                ms[i] = m;
            }
            r.sharedMaterials = ms;
            r.enabled = true;
            r.receiveShadows = false;
            if (r is MeshRenderer mr) mr.allowOcclusionWhenDynamic = false;
        }
        // ICC's own 86 m podium slab sat over the roads west/south of the
        // tower (fix150); Elements is the podium now, so hide that part
        // (tower footprint 65 m has no road overlap) and keep it out of
        // the cull list so distance culling cannot switch it back on
        var shownRends = new System.Collections.Generic.List<Renderer>();
        foreach (var r in rends) {
            if (hidePodium && r.name.IndexOf("podium", System.StringComparison.OrdinalIgnoreCase) >= 0) { r.enabled = false; continue; }
            shownRends.Add(r);
        }
        // no distance cull: a few thousand tris, frustum culling alone
        // (lan 2027-01-02: ICC全没了 -- never distance-disable a landmark)
        _ = shownRends; _ = cullDist;
        var bf = Measure();
        Debug.Log($"{holderName}: at E{East} N{North} yaw {yaw} ground {groundY:0.0} m raw {b0.size} scale {sc:0.###} worldSize {bf.size} renderers {rends.Length}");
    }

    GameObject BuildHypercar() {
        var root = new GameObject("PlayerHypercar");
        // The BaySpeed car picked in the menu first (acid-green hypercar 4.68 m or
        // deep-blue GT 4.85 m; both original Hunyuan3D multi-view 50k models from our own
        // three-views, converted to FBX at 2.03 m wide, texture 4K; wheels are fused into
        // the body, so no wheel spin/steer animation). Falls back to the other own car,
        // then the U9X below, then the procedural car.
        int ci = CarChoice.Index;
        if (ci == CarChoice.ValkyrieIndex && !CarChoice.UseImported) {
            // 女武神: bundled original GLB loaded async (lan: 不转 FBX), blob
            // shadow shows until it lands; paint material arrives by callback
            AddBlobShadow(root);
            ImportedCar.LoadBundledValkyrie(root, mat => paintMats = new List<Material> { mat });
            Debug.Log($"PeakRoad: using Valkyrie bundled GLB, colour {CarPaint.Name}");
            return root;
        }
        var bsCar = Resources.Load<GameObject>(CarChoice.Models[ci]);
        for (int k = 1; bsCar == null && k < CarChoice.Models.Length; k++) {
            ci = (CarChoice.Index + k) % CarChoice.Models.Length;
            bsCar = Resources.Load<GameObject>(CarChoice.Models[ci]);
        }
        if (bsCar != null) {
            var inst = Instantiate(bsCar);
            CityBuilder.NormalizeCarModel(inst, CarChoice.Lengths[ci]);
            inst.transform.SetParent(root.transform, false);
            foreach (var col in inst.GetComponentsInChildren<Collider>()) Destroy(col);
            // One paint-mask material for the whole car: 4K base-colour map + paint mask
            // from Resources (FBX-embedded textures are unreliable on import, as the U9X
            // showed). 车色 swatches recolour inside the mask only (swatch 0 = original).
            var mat = CarChoice.ApplyMaterials(inst, ci);
            paintMats = new List<Material> { mat };
            wheelMats = CarChoice.WheelMaterials(inst);   // rolling wheels (shader)
            wheelHub = CarChoice.WheelAxles[ci].hub; wheelAngle = 0;
            Debug.Log($"PeakRoad: wheel-spin materials {wheelMats.Count} hub {wheelHub:0.###}");
            // RR motorcycle carries its rider in the model (fix159,
            // replaces the RR bike + procedural RiderFx)
            AddBlobShadow(root);
            Debug.Log($"PeakRoad: using BaySpeed car {CarChoice.Names[ci]}, colour {CarPaint.Name}");
            // imported car loads after the loading screen (Start, ready):
            // parsing it here blocked the main thread inside the 赛车 stage
            // and froze the loading screen on 15/24 拱门
            return root;
        }
        // Prefer the U9X model (Assets/Resources/u9x.fbx: "2024 BYD Yangwang U9" by Ddiaz Design,
        // Sketchfab, CC BY-NC-SA 4.0 - personal, non-commercial use with attribution).
        var u9x = Resources.Load<GameObject>("u9x");
        if (u9x != null) {
            var inst = Instantiate(u9x);
            CityBuilder.NormalizeCarModel(inst, 4.97f);
            // After NormalizeCarModel the model sat upside down with its nose the right way round
            // (seen on device). Turning it 180 degrees about the side axis (X) fixed the roof but
            // swapped nose and tail, so roll it 180 degrees about the forward axis (Z) instead,
            // then stand it on the road again (wheels at y = 0, centred on the car root).
            inst.transform.SetParent(root.transform, false);
            foreach (var col in inst.GetComponentsInChildren<Collider>()) Destroy(col);
            // URP: the model's built-in Standard materials become URP Lit; the windows get the
            // car-glass shader (tinted, with the sky's reflection)
            Material glassMat = null;
            foreach (var r in inst.GetComponentsInChildren<Renderer>()) {
                var ms = r.sharedMaterials; bool changed = false;
                for (int i = 0; i < ms.Length; i++) {
                    if (ms[i] == null) continue;
                    if (ms[i].name.IndexOf("glass", System.StringComparison.OrdinalIgnoreCase) >= 0) {
                        ms[i] = glassMat = glassMat != null ? glassMat : Urp.CarGlass(); changed = true;
                    } else if (ms[i].name.IndexOf("paint", System.StringComparison.OrdinalIgnoreCase) >= 0) {
                        ms[i] = Urp.CarPaint(CarPaint.Color, ms[i].name); changed = true;   // clear coat
                    } else if (Urp.IsStandard(ms[i])) { ms[i] = Urp.FromStandard(ms[i]); changed = true; }
                }
                if (changed) r.sharedMaterials = ms;
            }
            paintMats = CarPaint.Find(inst);
            CarPaint.Apply(paintMats);
            // The model's carbon and detail materials lose their textures on import and showed as
            // 80 % grey (white on screen): everything except paint, glass and lights is gloss black.
            int black = 0;
            foreach (var r in inst.GetComponentsInChildren<Renderer>()) {
                var ms = r.materials; bool changed = false;
                for (int i = 0; i < ms.Length; i++) {
                    if (ms[i] == null) continue;
                    var nm = ms[i].name.ToLowerInvariant();
                    if (nm.Contains("paint") || nm.Contains("glass")) continue;
                    if (nm.Contains("light")) { Urp.SetSurface(ms[i], 0f, 0.9f); changed = true; continue; }   // lenses
                    ms[i].color = new Color(0.03f, 0.03f, 0.035f);
                    Urp.SetSurface(ms[i], 0.1f, nm.Contains("carbon") ? 0.6f : 0.4f);
                    black++; changed = true;
                }
                if (changed) r.materials = ms;
            }
            AddBlobShadow(root);
            Debug.Log($"PeakRoad: using U9X model, {paintMats.Count} paint materials, colour {CarPaint.Name}, {black} parts black");
            return root;
        }
        const float W = 2.029f;
        var paint = Urp.CarPaint(new Color(0.05f, 0.06f, 0.07f));
        paintMats = new List<Material> { paint };
        CarPaint.Apply(paintMats);
        var accent = MeshKit.Lit(new Color(1f, 0.42f, 0.07f), 0.3f, 0.6f);
        var carbon = MeshKit.Lit(new Color(0.11f, 0.12f, 0.13f), 0.2f, 0.45f);
        var glass = MeshKit.Lit(new Color(0.04f, 0.07f, 0.09f), 0.9f, 0.95f);

        // side silhouette (x = along the car, front at -2.5; y = height); forward is +z, so z = -x
        Vector2 Pt(float px, float py) => new Vector2(-px, py);
        var body = new List<Vector2> {
            Pt(-2.48f, 0.16f), Pt(-2.50f, 0.36f), Pt(-2.42f, 0.47f), Pt(-1.95f, 0.60f), Pt(-1.30f, 0.74f), Pt(-0.95f, 0.80f),
            Pt(-0.15f, 1.10f), Pt(0.55f, 1.12f), Pt(1.35f, 1.00f), Pt(2.05f, 0.93f), Pt(2.48f, 0.90f), Pt(2.50f, 0.55f),
            Pt(2.40f, 0.30f), Pt(2.05f, 0.16f) };
        var mk = new MeshKit(); mk.Extrude(body, W - 0.04f);
        MeshKit.Object("body", mk.Build("body"), paint, root.transform);
        var cano = new List<Vector2> { Pt(-0.98f, 0.79f), Pt(-0.15f, 1.15f), Pt(0.55f, 1.17f), Pt(1.30f, 1.01f), Pt(1.30f, 0.92f), Pt(-0.98f, 0.76f) };
        mk = new MeshKit(); mk.Extrude(cano, 1.48f);
        MeshKit.Object("canopy", mk.Build("canopy"), glass, root.transform);

        var c = new MeshKit(); var a = new MeshKit();
        var id = Quaternion.identity;
        foreach (var sd in new[] { -1f, 1f }) {
            c.Box(new Vector3(sd * (W / 2 + 0.005f), 0.52f, -0.55f), new Vector3(0.06f, 0.28f, 0.9f), Quaternion.Euler(-10f, 0, 0)); // side intake
            a.Box(new Vector3(sd * (W / 2 + 0.01f), 0.34f, -0.1f), new Vector3(0.02f, 0.04f, 3.4f), id);                        // accent stripe
            a.Box(new Vector3(sd * (W / 2 + 0.05f), 1.38f, -2.18f), new Vector3(0.03f, 0.26f, 0.5f), id);                       // wing end plates
            c.Box(new Vector3(sd * 0.45f, 1.16f, -2.05f), new Vector3(0.05f, 0.5f, 0.08f), Quaternion.Euler(-20f, 0, 0));        // wing struts
        }
        c.Box(new Vector3(0, 0.14f, 2.42f), new Vector3(W + 0.04f, 0.04f, 0.35f), id);        // splitter
        c.Box(new Vector3(0, 0.2f, -2.42f), new Vector3(W - 0.3f, 0.12f, 0.5f), id);          // diffuser
        for (int k = -3; k <= 3; k++) c.Box(new Vector3(k * 0.24f, 0.24f, -2.5f), new Vector3(0.025f, 0.16f, 0.4f), id);
        c.Box(new Vector3(0, 1.42f, -2.18f), new Vector3(W + 0.08f, 0.05f, 0.42f), Quaternion.Euler(-7f, 0, 0)); // rear wing
        MeshKit.Object("carbon", c.Build("carbon"), carbon, root.transform);
        MeshKit.Object("accent", a.Build("accent"), accent, root.transform);

        var lights = new MeshKit(); var tail = new MeshKit();
        foreach (var sd in new[] { -1f, 1f }) foreach (var ang in new[] { 26f, -26f })
            lights.Box(new Vector3(sd * 0.68f, 0.5f, 2.38f), new Vector3(0.42f, 0.03f, 0.03f), Quaternion.Euler(0, 0, ang)); // X-shaped DRLs
        tail.Box(new Vector3(0, 0.78f, -2.62f), new Vector3(W - 0.1f, 0.07f, 0.03f), id);
        MeshKit.Object("drl", lights.Build("drl"), MeshKit.Glow(new Color(0.92f, 0.96f, 1f)), root.transform);
        MeshKit.Object("tail", tail.Build("tail"), MeshKit.Glow(new Color(1f, 0.16f, 0.16f)), root.transform);
        var plate = new MeshKit(); plate.Box(new Vector3(0, 0.45f, -2.62f), new Vector3(0.44f, 0.12f, 0.02f), id); // HK rear plates are yellow
        MeshKit.Object("plate", plate.Build("plate"), MeshKit.Glow(new Color(1f, 0.83f, 0f)), root.transform);

        var tyre = MeshKit.Lit(new Color(0.07f, 0.07f, 0.07f), 0f, 0.1f);
        var rim = MeshKit.Lit(new Color(0.6f, 0.63f, 0.65f), 0.85f, 0.7f);
        foreach (var wz in new[] { 1.45f, -1.45f }) foreach (var sd in new[] { -1f, 1f }) {
            var wgo = new GameObject("wheel"); wgo.transform.SetParent(root.transform, false);
            wgo.transform.localPosition = new Vector3(sd * (W / 2 - 0.17f), 0.355f, wz);
            var t = new MeshKit(); t.Cylinder(Vector3.zero, 0.355f, 0.32f, id, 20);
            MeshKit.Object("tyre", t.Build("tyre"), tyre, wgo.transform);
            var r = new MeshKit(); r.Cylinder(Vector3.zero, 0.26f, 0.33f, id, 10);
            for (int k = 0; k < 5; k++) r.Box(Vector3.zero, new Vector3(0.34f, 0.06f, 0.5f), Quaternion.Euler(k * 36f, 0, 0)); // spokes show rotation
            MeshKit.Object("rim", r.Build("rim"), rim, wgo.transform);
            var cal = new MeshKit(); cal.Box(new Vector3(-sd * 0.05f, 0.08f, 0.12f), new Vector3(0.06f, 0.2f, 0.16f), id);
            MeshKit.Object("caliper", cal.Build("cal"), accent, wgo.transform);
            wheels.Add(wgo.transform);
        }
        AddBlobShadow(root);
        return root;
    }

    // soft blob shadow keeps the car visually on the road
    static void AddBlobShadow(GameObject root) {
        var shadowTex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
        for (int yy = 0; yy < 64; yy++) for (int xx = 0; xx < 64; xx++) {
            float r = Mathf.Clamp01(Vector2.Distance(new Vector2(xx, yy), new Vector2(31.5f, 31.5f)) / 32f);
            shadowTex.SetPixel(xx, yy, new Color(0, 0, 0, 0.55f * (1 - r) * (1 - r)));
        }
        shadowTex.Apply();
        var sm = new Material(Shader.Find("Unlit/Transparent")) { mainTexture = shadowTex };
        // Face normal = Cross(br - bl, tl - bl) = Cross(+z, +x) = up
        var q = new MeshKit(); q.Face(new Vector3(-1.3f, 0.03f, -2.8f), new Vector3(-1.3f, 0.03f, 2.8f), new Vector3(1.3f, 0.03f, -2.8f), new Vector3(1.3f, 0.03f, 2.8f));
        MeshKit.Object("blobShadow", q.Build("shadow", false), sm, root.transform);
    }

    // ------------------------------------------------------------ physics (arcade, as hk-race)
    public void ResetRace(float atS) {
        if (SpawnSeaCircuit && atS <= 8.01f && world != null) { SpawnOnSeaCircuit(); return; }
        int i = track.IndexAt(atS);
        x = track.P[i].x; z = track.P[i].z; idx = i; v = 0; steer = 0; slip = 0;
        yaw = Mathf.Atan2(track.Tan[i].x, track.Tan[i].z);
        state = map.FreeDrive ? State.Free : State.Ready; raceTime = 0; cp = 0; msg = map.FreeDrive ? null : "踩油门出发"; initialNavDone = false; ClearNav();
        var q = track.Find(x, z, idx); s = q.s; d = q.d; y = q.y; grade = 0; inGarage = false; flyAlt = 0; flyRate = 0;
        if (open != null) y = open.Height(x, z) - PeakTrack.RoadLift;
        if (world != null) {
            var hit = world.Query(new Vector2(x, z), track.P[i].y, false, 4f);
            y = (hit.ok ? hit.h : track.P[i].y) - PeakTrack.RoadLift;
            onStruct = hit.ok && hit.structure; curRoad = hit.ok ? hit.road : -1; curLead = hit.ok ? hit.lead : -1; routeOff = 0; routeNearest = i;
        }
    }

    public void Teleport(float atS) {
        if (!ready) return;
        ResetRace(atS); state = State.Free; msg = null;
        Recentre(true);
        PlaceCar(0, true);
        if (world != null) { world.PreloadSurface(car.position); world.PreloadBuildings(car.position); }   // night21 streaming: fill the teleport target at once
        if (tiles.follow != null) tiles.Preload(car.position, tiles.LoadRadius);              // render coordinates
        if (photoBld != null && photoBld.follow != null) photoBld.Preload(car.position, 600f);
        if (traffic != null) traffic.Populate();
    }

    // Ground physics always runs at surface height (y without lift); the Roadster's
    // flight altitude is added on top afterwards, so road queries, grades and the
    // garage never see a car 100 m up. Past 100 km/h it gradually lifts towards a
    // speed-proportional altitude capped at 100 m; below that it settles back down.
    void Step(float dt) {
        y -= flyAlt;
        if (world != null) StepCorridor(dt);
        else if (open != null) StepOpen(dt);
        else StepTrack(dt);
        float target = CarChoice.FlyingSelected && !inGarage && v > 27.78f
            ? Mathf.Min(100f, (v - 27.78f) * 2.2f) : 0f;
        float rate = target > flyAlt ? 6f : 8f;   // climb / descend, m/s
        float next = Mathf.MoveTowards(flyAlt, target, rate * dt);
        flyRate = dt > 0 ? (next - flyAlt) / dt : 0f;
        flyAlt = next;
        y += flyAlt;
    }
    bool Airborne => flyAlt > 2.5f;   // clear of rails, walls and traffic

    void StepTrack(float dt) {
        float target = (inRight ? 1 : 0) - (inLeft ? 1 : 0);   // + = right
        steer += (target - steer) * Mathf.Min(1, dt * (target != 0 ? 5 : 8));
        var fwd = new Vector3(Mathf.Sin(yaw), 0, Mathf.Cos(yaw));
        var q0 = track.Find(x, z, idx);
        float slope = q0.grade * Vector3.Dot(fwd, q0.tan);

        float acc = 0;
        if (inGas) acc += v < 0 ? 16 : Propulsion(v, VMax);
        if (inBrake) acc -= v > 0.5f ? 19 : (v > -VRev ? 4 : 0);
        acc -= Mathf.Sign(v) * Drag(v);
        acc -= 9.81f * slope * 0.55f;
        v += acc * dt;
        if (!inGas && !inBrake && Mathf.Abs(v) < 0.25f) v = 0;

        v = Mathf.Min(v, VMax);
        float moveYaw = DriftStep(dt);
        x += Mathf.Sin(moveYaw) * v * dt;
        z += Mathf.Cos(moveYaw) * v * dt;

        var q = track.Find(x, z, idx);
        float lim = track.RailOff - CarHalfW - 0.05f;
        if (Mathf.Abs(q.d) > lim && !Airborne) {
            var r = track.Right[q.idx]; float sgn = Mathf.Sign(q.d), over = Mathf.Abs(q.d) - lim;
            x -= r.x * sgn * over; z -= r.z * sgn * over;
            float tanYaw = Mathf.Atan2(q.tan.x, q.tan.z);
            float rel = Mathf.Atan2(Mathf.Sin(yaw - tanYaw), Mathf.Cos(yaw - tanYaw));
            float into = Mathf.Sin(rel) * Mathf.Sign(v) * sgn; // > 0 when heading into this rail
            if (into > 0) {
                float impact = Mathf.Abs(Mathf.Sin(rel));
                v *= 1 - Mathf.Min(0.65f, impact * 1.4f);
                rel *= 0.3f; yaw = tanYaw + rel;
                if (impact * Mathf.Abs(v) > 3f) shake = Mathf.Max(shake, Mathf.Min(0.6f, impact * Mathf.Abs(v) * 0.04f));
            }
            v *= 1 - 0.6f * dt; // scraping
            q = track.Find(x, z, idx);
        }
        if (!Airborne) {                                         // editor buildings are solid
            var npE = new Vector2(x, z); var fwdE = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
            var nE = EditorCollide(ref npE, q.y + PeakTrack.RoadLift, CarHalfW + 0.2f);
            if (nE != Vector2.zero) { x = npE.x; z = npE.y; SolidHit(nE, fwdE, Mathf.Abs(v)); q = track.Find(x, z, idx); }
        }
        if (traffic != null) {                                   // traffic on Peak Road
            var np = new Vector2(x, z); var fwd2 = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
            var nt = traffic.CollidePlayer(ref np, q.y + PeakTrack.RoadLift, fwd2, v, out float impact);
            if (nt != Vector2.zero) { x = np.x; z = np.y; SolidHit(nt, fwd2, impact); q = track.Find(x, z, idx); }
        }
        if (q.s <= 0.5f && v < 0) v = 0;
        if (q.s >= track.Length - 1 && v > 0) v = Mathf.Min(v, 2);
        idx = q.idx; s = q.s; d = q.d; y = q.y; grade = slope;

        // race
        float ty = Mathf.Atan2(q.tan.x, q.tan.z);
        bool wrongWay = Mathf.Cos(yaw - ty) < -0.3f && v > 3;
        if (state == State.Ready && s > StartS && s < StartS + 60) { state = State.Run; raceTime = 0; msg = null; }
        if (state == State.Run) {
            raceTime += dt;
            if (cp < checkpoints.Length && s > checkpoints[cp]) { cp++; Flash($"检查点 {cp} · {Fmt(raceTime)}"); }
            if (s > finishS && cp == checkpoints.Length) {
                state = State.Done;
                bool pb = best <= 0 || raceTime < best;
                if (pb) { best = raceTime; PlayerPrefs.SetFloat(map.BestKey, best); PlayerPrefs.Save(); }
                msg = (map.Photomesh ? "到达山顶！ " : "完赛！ ") + Fmt(raceTime) + (pb ? "  新纪录" : "") + "\n点「重来」再跑一次";
            }
        }
        if (state != State.Done && flashT <= 0) {
            if (wrongWay) msg = "逆行！掉头";
            else if (msg == "逆行！掉头") msg = state == State.Ready ? "踩油门出发" : null;
        }
    }

    // Free driving: same engine/brake/steering model, height from the ground, buildings and
    // water are walls, off-road is slower. Race progress = projection on the Binhai track,
    // checkpoints count only when passed near the track (within 25 m).
    void StepOpen(float dt) {
        float target = (inRight ? 1 : 0) - (inLeft ? 1 : 0);
        steer += (target - steer) * Mathf.Min(1, dt * (target != 0 ? 5 : 8));
        var p = new Vector2(x, z);
        bool onRoad = open.OnRoad(p) || Mathf.Abs(d) < map.RoadHalf + 1f
                      || (EditorSurface(p, y + PeakTrack.RoadLift, out _, out bool edFast) && edFast);
        bool inWater = CarChoice.AmphibiousSelected && !onRoad && open.IsWater(p);
        float vmax = inWater ? 27.8f : onRoad || Airborne ? VMax : 17f;   // floating: 100 km/h; grass ~60
        float acc = 0;
        if (inGas) acc += v < 0 ? 16 : Propulsion(v, vmax);
        if (inBrake) acc -= v > 0.5f ? 19 : (v > -VRev ? 4 : 0);
        acc -= Mathf.Sign(v) * (Drag(v) + (inWater ? 2.5f : onRoad ? 0 : 1.5f));
        v += acc * dt;
        if (!inGas && !inBrake && Mathf.Abs(v) < 0.25f) v = 0;
        v = Mathf.Min(v, VMax);
        float moveYaw = DriftStep(dt);
        var fwd2 = new Vector2(Mathf.Sin(moveYaw), Mathf.Cos(moveYaw));   // travel dir (drift slip)
        var np = p + fwd2 * v * dt;
        // water and map edge: stop at the shore
        // (the Binhai track corridor always counts as road: its OSM snapshot may sit a few
        // metres off lan's road ribbons near the bridge interchange, which is reclaimed land)
        bool nearTrack = Mathf.Abs(d) < PeakTrack.RoadLift + map.RoadHalf + 6f;
        if ((!nearTrack && open.IsWater(np) && !CarChoice.AmphibiousSelected && !Airborne) || !open.Bounds.Contains(np)) { np = p; v *= 0.3f; shake = Mathf.Max(shake, 0.4f); }
        var n = Airborne ? Vector2.zero : open.Collide(ref np, CarHalfW + 0.2f);
        if (!Airborne) { var nE = EditorCollide(ref np, y + PeakTrack.RoadLift, CarHalfW + 0.2f); if (nE != Vector2.zero) n = nE; }
        if (n != Vector2.zero) {
            float into = -Vector2.Dot(fwd2 * Mathf.Sign(v), n);   // > 0 when driving into the wall
            if (into > 0) {
                v *= 1 - Mathf.Min(0.7f, into * 1.2f);
                var slide = fwd2 - n * Vector2.Dot(fwd2, n);          // turn along the wall
                if (slide.sqrMagnitude > 1e-4f) yaw = Mathf.Atan2(slide.x, slide.y);
                if (into > 0.15f) shake = Mathf.Min(1, 0.2f + into);
            }
        }
        float h0 = open.Height(x, z);
        x = np.x; z = np.y;
        float h1 = open.Height(x, z);
        if (EditorSurface(new Vector2(x, z), h1, out float edH, out _)) h1 = edH;
        bool floating = CarChoice.AmphibiousSelected && !open.OnRoad(new Vector2(x, z)) && open.IsWater(new Vector2(x, z));
        floatingNow = floating; waterYNow = 0f;
        if (floating) h1 = -0.395f + Mathf.Sin(Time.time * 1.7f) * 0.05f;   // half the wheel submerged + bob (hub 0.394 at 2.20 m width)
        y = Mathf.Lerp(y, h1 - PeakTrack.RoadLift, 1 - Mathf.Exp(-dt * (floating ? 3f : 20f)));
        grade = Mathf.Abs(v * dt) > 1e-3f ? (h1 - h0) / (v * dt) : 0;

        // race progress along the Binhai track
        var q = track.Find(x, z, idx, 60);
        if (Mathf.Abs(q.d) < 25f) { idx = q.idx; s = q.s; d = q.d; }
        else { var g = track.Find(x, z, track.Count / 2, track.Count); if (Mathf.Abs(g.d) < 25f) { idx = g.idx; s = g.s; d = g.d; } }
        if (state == State.Ready && s > StartS && s < StartS + 60 && Mathf.Abs(d) < 25f) { state = State.Run; raceTime = 0; msg = null; }
        if (state == State.Run) {
            raceTime += dt;
            if (cp < checkpoints.Length && s > checkpoints[cp] && Mathf.Abs(d) < 25f) { cp++; Flash($"检查点 {cp} · {Fmt(raceTime)}"); }
            if (s > finishS && cp == checkpoints.Length && Mathf.Abs(d) < 25f) {
                state = State.Done;
                bool pb = best <= 0 || raceTime < best;
                if (pb) { best = raceTime; PlayerPrefs.SetFloat(map.BestKey, best); PlayerPrefs.Save(); }
                msg = "完赛！ " + Fmt(raceTime) + (pb ? "  新纪录" : "") + "\n可以继续自由驾驶，点「重来」再跑一次";
            }
        }
    }

    // Leaving a ground road, the rise to the ground beside it is measured over at least this run
    // (m), so kerbs and road edges up to 0.75 m can be driven over at any speed (the user's request
    // "路沿可以直接开过去"); before, one frame's travel (speed / 60) made a 0.15 m kerb a wall below
    // about 55 km/h. Off the road the per-frame slope test is unchanged.
    const float EdgeRun = 1.0f;

    // Corridor map: free driving on the merged world's road network. Roads give the height
    // (the one at the car's level where roads are stacked); bridge and tunnel edges are walls,
    // and so are road edges around The Peak (the photomesh there has no ground to drive on);
    // elsewhere the car can leave the road onto the terrain (slower), but not into the sea
    // or up cliffs; lan's Shenzhen buildings are solid.
    void StepCorridor(float dt) {
        float target = (inRight ? 1 : 0) - (inLeft ? 1 : 0);
        steer += (target - steer) * Mathf.Min(1, dt * (target != 0 ? 5 : 8));
        var p = new Vector2(x, z);
        float ys = y + PeakTrack.RoadLift;                       // tyre contact height
        var here = world.Query(p, ys, onStruct, 2.5f, curRoad);
        // BOC underground garage: engage driving east into the ramp mouth from Garden Road,
        // or already underground; disengage back out on the road west of the ramp
        bool garageHere = world.GarageHeight(p, ys, out _);
        if (!inGarage && !Airborne && world.GarageMouth(p, new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw)) * Mathf.Sign(v))) inGarage = true;   // mouth only: a tunnel passing under the tower must not be captured
        else if (inGarage && !garageHere && ys > -17f) inGarage = false;
        onRoadNow = here.ok || (inGarage && garageHere);
        // Off the road the car slows to ~60 km/h. offF eases between road and off-road over
        // ~0.25 s, and above that speed the engine only stops pulling: before, the car centre
        // crossing the road edge switched between full power and ~3 g of braking every few
        // centimetres, which shook the car along every road edge.
        bool edFastHere = EditorSurface(p, ys, out _, out bool edFast0) && edFast0;
        offF = Mathf.MoveTowards(offF, here.ok || edFastHere || (inGarage && garageHere) ? 0f : 1f, dt * 4f);
        bool inWater = CarChoice.AmphibiousSelected && !here.ok && world.IsWater(p);
        float vTop = inWater ? 27.8f : Airborne ? VMax : Mathf.Lerp(VMax, 17f, offF);   // floating 100 km/h
        if (inGarage) vTop = Mathf.Min(vTop, CorridorWorld.GarageSpeedCap);
        float acc = 0;
        if (inGas) acc += v < 0 ? 16 : Propulsion(v, vTop);
        if (inBrake) acc -= v > 0.5f ? 19 : (v > -VRev ? 4 : 0);
        acc -= Mathf.Sign(v) * (Drag(v) + offF * (1.5f + 0.12f * Mathf.Abs(v)));
        acc -= 9.81f * Mathf.Clamp(grade, -0.3f, 0.3f) * 0.55f;
        if (inGarage && v > CorridorWorld.GarageSpeedCap) acc -= (v - CorridorWorld.GarageSpeedCap) * 1.2f;   // ease down to the cap
        v += acc * dt;
        if (!inGas && !inBrake && Mathf.Abs(v) < 0.25f) v = 0;
        v = Mathf.Min(v, VMax);
        float moveYaw = DriftStep(dt);
        var fwd2 = new Vector2(Mathf.Sin(moveYaw), Mathf.Cos(moveYaw));   // travel dir (drift slip)
        var np = p + fwd2 * v * dt;
        // W-beam guardrails: scrape along them, or crash through at speed (they break off).
        // The sea-circuit bridge edge is a road-bridge parapet (solid wall,
        // lan 2026-12-22: 边缘会掉落 跟桥一样的建造标准): SeaContain is
        // that wall. It must run whenever the car is at deck height near
        // the deck - gating it on the drivable surface switched it off
        // exactly in the band between kerb and parapet, and the car fell.
        bool onSeaDeck = seaBuilt && SeaOnDeck(p, ys, 2f);
        if (world.Rails != null && (!onStruct || onSeaDeck) && !inGarage && !Airborne) {
            var rn = world.Rails.Collide(p, ref np, ys, fwd2, v, CarHalfW + 0.12f, out bool broke, out float across);
            if (broke) v *= 1f - Mathf.Clamp(0.1f + 0.012f * across, 0.1f, 0.4f);
            else if (rn != Vector2.zero) { SolidHit(rn, fwd2, Mathf.Abs(v)); if (across > 3f && engine != null) engine.Impact(Mathf.Clamp01(across / 12f) * 0.6f, true); }
        }
        if (seaBuilt &&
            SeaContain(p, ref np, ys, CarHalfW + 0.12f, out var seaIn, out var seaDir))
            WallHit(seaIn, seaDir, dt);

        var hit = default(CorridorWorld.RoadHit);
        float garageH = 0f;
        bool garageStep = inGarage && world.GarageHeight(np, ys, out garageH);
        if (garageStep) {
            var ng = world.CollideGarage(ref np, ys, CarHalfW + 0.2f);   // walls, core, columns, ramp sides
            if (ng != Vector2.zero) SolidHit(ng, fwd2, Mathf.Abs(v));
            world.GarageHeight(np, ys, out garageH);
        } else {
        hit = world.Query(np, ys, onStruct, 2.5f, curRoad, curLead);
        // OSM junctions where a structure ends a few metres off the level of the road it meets
        if (!hit.ok && onStruct && here.ok && world.BeyondSegmentEnd(here.seg, np)) hit = world.Query(np, ys, true, 6.5f, curRoad, curLead);
        bool barrier = world.BarrierBlocks(here, hit, p, np); if (barrier) hit = default;
        if (!hit.ok) {
            // the road edge is a wall on bridges, in tunnels and around The Peak, and wherever
            // the ground beside it is water, a steep cut slope (> 37 degrees, a rise of more than
            // 0.75 m per metre; leaving a ground road measured over EdgeRun, so kerbs and road
            // edges are driven over) or the map edge (expressways: their guardrails are solid
            // where they stand, Rails.Collide above)
            // drawn parapets and tunnel walls are solid; where another carriageway at the same level holds them they are not drawn
            bool edSurfNp = EditorSurface(np, ys, out _, out _);
            bool walled = !edSurfNp && !Airborne && here.ok && (here.structure || barrier || world.IsPhoto(p));
            if (!walled) {
                float stepLen = Vector2.Distance(p, np);
                float s0 = here.ok ? ys : world.OffSurface(p, ys), s1 = world.OffSurface(np, ys);
                float run = here.ok ? Mathf.Max(stepLen, EdgeRun) : stepLen;
                bool cliff = stepLen > 0.01f && (s1 - s0) / run > 0.75f;
                walled = !edSurfNp && (!Airborne && ((world.IsWater(np) && !CarChoice.AmphibiousSelected) || world.IsPhoto(np) || cliff) || !world.InBounds(np));
            }
            if (walled && here.ok) {
                np = world.ClampToSegment(here.seg, np, CarHalfW + 0.05f, out var inward);
                WallHit(inward, world.SegmentDir(here.seg), dt);
                hit = world.Query(np, ys, onStruct, 2.5f, curRoad, curLead);
            } else if (walled) {
                if (Mathf.Abs(v) > 4f) shake = Mathf.Max(shake, 0.3f);
                np = p; v *= 0.3f; hit = here;
            }
        }
        if (szCity != null && !Airborne && !(hit.ok && hit.structure)) {                 // lan's buildings (not in tunnels/on bridges)
            var l3 = world.WorldToShenzhen.MultiplyPoint3x4(new Vector3(np.x, ys, np.y));
            var lp = new Vector2(l3.x, l3.z);
            var n = szCity.Collide(ref lp, CarHalfW + 0.2f);
            if (n != Vector2.zero) {
                var w3 = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(lp.x, l3.y, lp.y)); np = new Vector2(w3.x, w3.z);
                var nw = world.ShenzhenToWorld.MultiplyVector(new Vector3(n.x, 0, n.y));
                SolidHit(new Vector2(nw.x, nw.z).normalized, fwd2, Mathf.Abs(v));
                hit = world.Query(np, ys, onStruct, 2.5f, curRoad, curLead);
            }
        }
        var nb = Airborne || (hit.ok && hit.structure) ? Vector2.zero
               : world.CollideBuildings(ref np, ys, CarHalfW + 0.2f);        // Hong Kong buildings (not in tunnels/on bridges)
        if (nb != Vector2.zero) { SolidHit(nb, fwd2, Mathf.Abs(v)); hit = world.Query(np, ys, onStruct, 2.5f, curRoad, curLead); }
        var no = Airborne ? Vector2.zero : CollideObstacles(ref np, ys, fwd2);                           // bridge piers, tree trunks
        if (!Airborne) { var nl = CollideLandmarks(ref np, ys, fwd2); if (nl != Vector2.zero) no = nl; } // paifang/pavilion
        if (no != Vector2.zero) { SolidHit(no, fwd2, Mathf.Abs(v)); hit = world.Query(np, ys, onStruct, 2.5f, curRoad, curLead); }
        if (traffic != null && !Airborne) {                                 // traffic
            var nt = traffic.CollidePlayer(ref np, ys, fwd2, v, out float impact);
            if (nt != Vector2.zero) { SolidHit(nt, fwd2, impact); hit = world.Query(np, ys, onStruct, 2.5f, curRoad, curLead); }
        }
        var ne = Airborne ? Vector2.zero : EditorCollide(ref np, ys, CarHalfW + 0.2f);   // editor buildings/trees/lamps
        if (ne != Vector2.zero) { SolidHit(ne, fwd2, Mathf.Abs(v)); hit = world.Query(np, ys, onStruct, 2.5f, curRoad, curLead); }
        var ngs = Airborne || ys <= -17f ? Vector2.zero : world.CollideGarage(ref np, ys, CarHalfW + 0.2f);   // trench sides at plaza level
        if (ngs != Vector2.zero) { SolidHit(ngs, fwd2, Mathf.Abs(v)); hit = world.Query(np, ys, onStruct, 2.5f, curRoad, curLead); }
        }
        x = np.x; z = np.y;
        float ty = garageStep ? garageH : hit.ok ? hit.h : world.OffSurface(np, ys);
        // editor track pieces / ground tiles: a flat surface of their own, independent
        // of the road network (they win over terrain, and over a road at the same level)
        if (!garageStep && EditorSurface(np, ys, out float edSurfH, out _) &&
            (!hit.ok || Mathf.Abs(edSurfH - hit.h) < 2.5f)) ty = edSurfH;
        floatingNow = !garageStep && CarChoice.AmphibiousSelected && !hit.ok && world.IsWater(np);
        waterYNow = floatingNow ? world.SeaLevel(np) : 0f;
        if (floatingNow)
            ty = world.SeaLevel(np) - 0.395f + Mathf.Sin(Time.time * 1.7f) * 0.05f;   // half the wheel submerged (hub 0.394 at 2.20 m width)
        // another road, or another road leading the at-grade blend (a road joins it at full weight
        // where the car crosses the end of its last segment: 2 cm in one frame beside Mosque
        // Street on Robinson Road, s 48,857, which made the smoke probe at 0.90 2.8 mm)
        bool switched = (hit.ok ? hit.road : -1) != curRoad || (hit.ok ? hit.lead : -1) != curLead;
        onStruct = hit.ok && hit.structure;
        curRoad = hit.ok ? hit.road : -1;
        curLead = hit.ok ? hit.lead : -1;
        // follow the surface exactly; big steps (junction data) are eased, and when the car moves
        // onto another road the body eases over the small step between their levels (stepOff).
        // Only the step: the body keeps the vertical speed it had on the surface (surfaceVy, the
        // last step without a switch). Before, it stood still for one step at every switch on a
        // slope; the slope from the axles (grade) is no measure here, the front axle sees the step first
        float ny = Mathf.Abs(ty - ys) < 0.6f ? ty : Mathf.Lerp(ys, ty, 1 - Mathf.Exp(-dt * 12));
        if (switched) stepOff = Mathf.Clamp(stepOff + ys + surfaceVy * dt - ny, -0.8f, 0.8f);
        else surfaceVy = (ny - ys) / dt;
        y = ny - PeakTrack.RoadLift;
        RouteProgress();
    }

    // Bridge piers and tree trunks are solid, like walls (user: "树和桥墩跟墙一样"). The car is three
    // circles along its length, as against traffic, so its nose stops at a trunk instead of a
    // metre into it. Pushes p (the car centre) out; returns the normal of the deepest push, or zero.
    static readonly float[] ObstacleCircles = { -1.5f, 0f, 1.5f };
    const float ObstacleR = 1.05f;
    Vector2 CollideObstacles(ref Vector2 p, float ys, Vector2 fwd2) {
        Vector2 best = Vector2.zero; float bestPush = 0f;
        foreach (float off in ObstacleCircles) {
            var c0 = p + fwd2 * off; var c = c0;
            var n = world.CollidePiers(ref c, ys, ObstacleR);
            if (streetTrees != null) { var t = streetTrees.Collide(ref c, ys, ObstacleR); if (t != Vector2.zero) n = t; }
            if (forestTrees != null) { var t = forestTrees.Collide(ref c, ys, ObstacleR); if (t != Vector2.zero) n = t; }
            if (n == Vector2.zero) continue;
            var push = c - c0; p += push;
            if (push.sqrMagnitude >= bestPush) { bestPush = push.sqrMagnitude; best = n; }
        }
        return best;
    }

    // scrape along a wall whose road runs along dir; inward points from the wall into the road
    void WallHit(Vector2 inward, Vector2 dir, float dt) {
        var fwd2 = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
        float into = -Vector2.Dot(fwd2 * Mathf.Sign(v), inward);      // > 0 when heading into the wall
        if (into > 0) {
            if (Vector2.Dot(dir, fwd2) < 0) dir = -dir;
            float tanYaw = Mathf.Atan2(dir.x, dir.y);
            float rel = Mathf.Atan2(Mathf.Sin(yaw - tanYaw), Mathf.Cos(yaw - tanYaw));
            float hitSpeed = Mathf.Abs(v) * into;
            v *= 1 - Mathf.Min(0.65f, into * 1.4f);
            yaw = tanYaw + rel * 0.3f;
            if (hitSpeed > 3f) shake = Mathf.Max(shake, Mathf.Min(0.6f, hitSpeed * 0.04f));   // impacts only, not scraping
        }
        v *= 1 - 0.6f * dt;
    }

    // a solid obstacle (building, traffic car) with outward normal n: lose the speed into it and
    // slide along it; impact = closing speed (m/s)
    public int RailsBroken { get; private set; }
    void SolidHit(Vector2 n, Vector2 fwd2, float impact) {
        float into = -Vector2.Dot(fwd2 * Mathf.Sign(v), n);
        if (into <= 0) return;
        if (impact * into > 4f && engine != null) engine.Impact(Mathf.Clamp01(impact * into / 20f), false);
        v *= 1 - Mathf.Min(0.75f, into * 1.2f);
        var slide = fwd2 - n * Vector2.Dot(fwd2, n);
        if (slide.sqrMagnitude > 1e-4f) yaw = Mathf.Atan2(slide.x, slide.y);
        if (impact * into > 3f) shake = Mathf.Max(shake, Mathf.Min(0.6f, impact * into * 0.04f));
    }

    // progress along the route (counts only within 25 m of it), checkpoints, finish
    void RouteProgress() {
        var q = track.Find(x, z, idx, 60);
        if (Mathf.Abs(q.d) >= 25f && Time.time >= routeNextSearch) {      // lost it: search the whole route
            routeNextSearch = Time.time + 0.3f;
            var g = track.Find(x, z, track.Count / 2, track.Count);
            if (Mathf.Abs(g.d) < Mathf.Abs(q.d)) q = g;
            routeNearest = q.idx; routeOff = Mathf.Abs(q.d);
        }
        bool near = Mathf.Abs(q.d) < 25f;
        if (near) { idx = q.idx; s = q.s; d = q.d; routeNearest = q.idx; routeOff = Mathf.Abs(q.d); }
        if (map.FreeDrive) return;   // free drive: progress only, no timer/segments/finish
        if (state == State.Ready && near && s > StartS && s < StartS + 60) { state = State.Run; raceTime = 0; msg = null; }
        if (state == State.Run) {
            raceTime += lastDt;
            if (cp < checkpoints.Length && near && s > checkpoints[cp]) { cp++; Flash($"检查点 {cp} · {Fmt(raceTime)}"); }
            if (near && s > finishS && cp == checkpoints.Length) {
                state = State.Done;
                bool pb = best <= 0 || raceTime < best;
                if (pb) { best = raceTime; PlayerPrefs.SetFloat(map.BestKey, best); PlayerPrefs.Save(); }
                msg = (map.Id == "corridor" ? "到达山顶！ " : "完赛！ ") + Fmt(raceTime) + (pb ? "  新纪录" : "") + "\n可以继续自由驾驶，点「重来」再跑一次";
            }
        }
    }
    float lastDt;
    bool onRoadNow = true;
    bool inGarage;             // in the BOC underground garage / on its ramp (StepCorridor)
    float offF;                // 0 on the road .. 1 off it, eased
    float stepOff;             // body offset easing out a step between road levels
    float surfaceVy;           // vertical speed of the surface under the car (m/s, StepCorridor)
    float pitch1, pitch2, roll1;   // body pitch/roll filters (suspension feel)
    float flipT;                   // time spent upside down (auto-right)
    Traffic traffic;
    List<Material> paintMats;
    List<Material> wheelMats; float wheelAngle, wheelHub = 0.36f;   // rolling wheels
    Vector2 wheelPrev; bool wheelPrevOk;   // last car xz, for distance-based wheel angle
    int curRoad = -1;          // the road the car is on (level lookups prefer it)
    int curLead = -1;          // the road leading the at-grade blend there (CorridorWorld.RoadHit.lead)

    TreeImpostors forestTrees;
    Transform worldRoot;       // merged world: parent of everything placed in world coordinates
    Vector3 origin;            // world coordinates of Unity's origin (floating origin)

    // move the world so the car stays within ~1 km of Unity's origin (in 1024 m steps)
    void Recentre(bool force) {
        if (worldRoot == null) return;
        float dx = x - origin.x, dz = z - origin.z;
        if (!force && dx * dx + dz * dz < 1024f * 1024f) return;
        origin = new Vector3(Mathf.Round(x / 1024f) * 1024f, 0, Mathf.Round(z / 1024f) * 1024f);
        worldRoot.position = -origin;
        Shader.SetGlobalVector("_WorldOrigin", origin);   // world-space texture coordinates (TerrainBlend)
    }
    PhotoTiles photoBld;       // corridor: real Hong Kong buildings (photomesh), HK frame
    CarAudio engine;

    void LoadTrack() {
        var json = Resources.Load<TextAsset>(map.TrackResource).text;
        if (world != null && map.TrackFrame == "shenzhen") {   // lan's city frame -> world
            var pts = PeakTrack.ParsePoints(json, out float step);
            for (int i = 0; i < pts.Length; i++) pts[i] = world.ShenzhenRoot.TransformPoint(pts[i]);
            track = new PeakTrack(pts, step, map.RoadHalf, map.Kerb);
        } else track = new PeakTrack(json, map.RoadHalf, map.Kerb);
        if (world != null) ParseRouteNames(json);
        finishS = track.Length - 24f;
        var cps = new List<float>();
        foreach (var f in map.CheckpointFractions) cps.Add(f * track.Length);
        checkpoints = cps.ToArray();
        best = PlayerPrefs.GetFloat(map.BestKey, 0f);
    }

    // a track from lan's city carries lan's DEM heights: take the heights of the corridor road it
    // runs on (following the level through interchanges)
    void FitTrackToRoads() {
        float yy = track.P[0].y; bool st = false; int fit = 0, road = -1;
        var first = world.Query(new Vector2(track.P[0].x, track.P[0].z), yy, false, 8f);
        if (first.ok) { yy = first.h; road = first.road; }
        for (int i = 0; i < track.Count; i++) {
            var p = track.P[i]; var xz = new Vector2(p.x, p.z);
            var hq = world.Query(xz, yy, st, 2.5f, road);
            if (!hq.ok) hq = world.Query(xz, yy, true, 8f, road);      // a gap or step in the data: take the nearest level
            if (hq.ok) { yy = hq.h; st = hq.structure; road = hq.road; fit++; }
            track.P[i] = new Vector3(p.x, yy, p.z);
        }
        Debug.Log($"Track fitted to the corridor roads: {fit}/{track.Count} points on a road");
    }

    // to the next checkpoint (free driving, no timing) - 54 km is a long way to test a section
    void JumpNext() {
        int k = 0;
        while (k < checkpoints.Length && checkpoints[k] <= s + 60f) k++;
        Teleport(k < checkpoints.Length ? checkpoints[k] - 50f : 8f);
        Flash(k < checkpoints.Length ? (map.FreeDrive ? $"到路段 {k + 1} 前 · 自由驾驶" : $"到检查点 {k + 1} 前 · 自由驾驶不计时") : "回到起点 · 自由驾驶");
    }

    string RoadNameAt(float at) {
        string n = "";
        foreach (var e in routeNames) { if (e.s <= at) n = e.name; else break; }
        return n;
    }

    // route_track.json "steps": [[s, "name"], ...] (JsonUtility cannot read nested arrays)
    void ParseRouteNames(string json) {
        int i = json.IndexOf("\"steps\":[", System.StringComparison.Ordinal);
        if (i < 0) return;
        i += 9;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        while (i < json.Length && json[i] == '[') {
            int comma = json.IndexOf(',', i);
            int q0 = json.IndexOf('"', comma) + 1;
            var sb = new System.Text.StringBuilder();
            int j = q0;
            for (; j < json.Length && json[j] != '"'; j++) {
                if (json[j] == '\\' && j + 1 < json.Length) { j++; sb.Append(json[j] == 'n' ? ' ' : json[j]); }
                else sb.Append(json[j]);
            }
            string nm = sb.ToString();
            if (nm.Length > 0 && nm.Length <= 2 && char.IsDigit(nm[0])) nm = $"{nm}号干线 Route {nm}";   // only a route number
            if (float.TryParse(json.Substring(i + 1, comma - i - 1), System.Globalization.NumberStyles.Float, ci, out float at))
                routeNames.Add((at, nm));
            i = json.IndexOf(']', j) + 1;
            if (i < json.Length && json[i] == ',') i++;
        }
    }

    // ------------------------------------------------------------ corridor map scenery
    // lan's OSM city in its own frame, standing on the corridor terrain; lan's road ribbons and
    // street props are replaced by the corridor roads and impostor street trees
    void BuildCorridorCity() {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        var before = new HashSet<GameObject>(scene.GetRootGameObjects());
        var frame = world.ShenzhenRoot;
        CityBuilder.SceneryOnly = true;
        CityBuilder.HeightOverride = (lx, lz) => world.LocalGround(frame, lx, lz);
        CityBuilder.SkipBuildingMeshes = Facades.Available;      // drawn below with the facade array
        try { city = new GameObject("ShenzhenCity").AddComponent<CityBuilder>(); }
        finally { CityBuilder.HeightOverride = null; CityBuilder.SkipBuildingMeshes = false; }
        int moved = 0;
        foreach (var go in scene.GetRootGameObjects()) {
            if (before.Contains(go)) continue;
            if (go.name == "Roads" || go.name == "Props") {
                var mf = go.GetComponent<MeshFilter>(); if (mf != null) Destroy(mf.sharedMesh);
                Destroy(go); continue;
            }
            go.transform.SetParent(frame, false);
            moved++;
        }
        int built = Facades.Available && city != null && city.data != null ? BuildShenzhenBuildings(frame) : 0;
        szCity = new OpenRoads(city);
        Debug.Log($"Corridor: lan's city placed ({moved} objects, {szCity.Buildings} buildings, {built} with facades)");
    }

    // street lamps (CorridorWorld.BuildLamps): no pole within 0.3 m of one of lan's buildings
    // (world xz -> lan's frame, as the building collision in StepCorridor)
    bool LampBlocked(Vector2 p) {
        if (szCity == null) return false;
        var l3 = world.WorldToShenzhen.MultiplyPoint3x4(new Vector3(p.x, 0, p.y));
        return world.InGarageArea(p, 1f) || szCity.InBuilding(new Vector2(l3.x, l3.z), 0.3f)
            || SeaCircuitArea.Dist(new Vector2(l3.x, l3.z)) < 18f;
    }

    // lan's Shenzhen buildings (game_data footprints, heights and satellite roof colours) with
    // facades of Shenzhen streets (Facades): towers of glass or residential towers, mid-rises,
    // 1990s tiled blocks, urban-village blocks, low offices and factories (blue roofs), shop fronts
    // on the ground floor of many blocks. One mesh per 1 km chunk, in lan's frame.
    int BuildShenzhenBuildings(Transform frame) {
        var kits = new Dictionary<Vector2Int, MeshKit>[2, 3];   // [full/50% facade][height tier] (night13 Kowloon perf, same as HK)
        for (int a = 0; a < 2; a++) for (int t = 0; t < 3; t++) kits[a, t] = new Dictionary<Vector2Int, MeshKit>();
        int n = 0, suppressed = 0, nonRoadside = 0; var counts = new Dictionary<string, int>();
        foreach (var b in city.data.buildings) {
            if (b.p == null || b.p.Count < 6) continue;
            if (SeaCircuitArea.BuildingSuppressed(b.p)) { suppressed++; continue; }   // 1:1 circuit (lan)
            var pts = new List<Vector2>();
            for (int i = 0; i + 1 < b.p.Count; i += 2) {
                var q = new Vector2(b.p[i], b.p[i + 1]);
                if (pts.Count == 0 || (q - pts[pts.Count - 1]).sqrMagnitude > 1e-4f) pts.Add(q);
            }
            if (pts.Count > 1 && (pts[0] - pts[pts.Count - 1]).sqrMagnitude < 1e-4f) pts.RemoveAt(pts.Count - 1);
            if (pts.Count < 3) continue;
            float area = 0; for (int i = 0; i < pts.Count; i++) { var a0 = pts[i]; var c0 = pts[(i + 1) % pts.Count]; area += a0.x * c0.y - c0.x * a0.y; }
            if (area < 0) { pts.Reverse(); area = -area; }
            area *= 0.5f;
            var centre = Vector2.zero; foreach (var q in pts) centre += q; centre /= pts.Count;
            float g = float.MaxValue; foreach (var q in pts) g = Mathf.Min(g, world.LocalGround(frame, q.x, q.y));
            if (centre.y < -4422f && g < 0.5f) g = 0.5f;   // Shekou quay buildings: DEM water, not flooded
            float h = Mathf.Max(3f, b.h), top = g + h - 0.5f, baseY = g - 1.5f;
            uint hh = Facades.Hash(centre.x, centre.y);
            float pick = (hh % 1000) / 1000f;
            Color roof = b.c != null && b.c.Count >= 3 ? new Color(b.c[0], b.c[1], b.c[2]) : new Color(0.55f, 0.55f, 0.55f);
            bool blueRoof = roof.b > roof.r + 0.06f && roof.b > roof.g;   // blue steel roofs: factories and warehouses
            string kind =
                h >= 75f ? (pick < 0.55f ? "office" : "tower_res")
              : h >= 36f ? (pick < 0.3f ? "office" : pick < 0.75f ? "tower_res" : "res")
              : h >= 15f ? (blueRoof && area > 800f ? "low_office" : pick < 0.55f ? "res" : pick < 0.75f ? (area < 450f ? "village" : "res") : pick < 0.9f ? "low_office" : "tower_res")
              : (blueRoof || area > 1500f) ? "low_office" : pick < 0.45f && area < 400f ? "village" : pick < 0.85f ? "res" : "low_office";
            int slice = Facades.Pick(kind, hh >> 10);
            counts[kind] = counts.TryGetValue(kind, out int c) ? c + 1 : 1;
            bool shop = h >= 9f && h < 75f && area < 4000f && kind != "low_office" && ((hh >> 20) % 100) < 45;
            var key = new Vector2Int(Mathf.FloorToInt(centre.x / 512f), Mathf.FloorToInt(centre.y / 512f));
            var wpts = new List<Vector2>(pts.Count);
            if (world != null) foreach (var q in pts) { var w3 = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(q.x, 0, q.y)); wpts.Add(new Vector2(w3.x, w3.z)); }
            bool half = world == null || !world.Roadside(wpts, 30f); if (half) nonRoadside++;
            var kd = kits[half ? 1 : 0, h < 30f ? 0 : h < 75f ? 1 : 2];
            if (!kd.TryGetValue(key, out var k)) kd[key] = k = new MeshKit();
            Facades.Building(k, pts, baseY, g, top, slice, shop, Facades.Vary(hh), Facades.TintTo(Facades.Find("roof"), roof, 0.85f), centre, hh);
            n++;
        }
        for (int hh2 = 0; hh2 < 2; hh2++) for (int t = 0; t < 3; t++) {
            var mat = Facades.Material(false, hh2 == 1);
            foreach (var kv in kits[hh2, t]) {
                if (kv.Value.VertexCount == 0) continue;
                var mesh = kv.Value.Build("Shenzhen buildings");
                var go = MeshKit.Object($"Buildings {kv.Key.x},{kv.Key.y}" + (hh2 == 1 ? " half" : "") + " t" + t, mesh, mat, frame);
                go.GetComponent<MeshRenderer>().receiveShadows = true;
                if (world != null) {   // 512 m chunk, height-tier cull (low 1.9 km / mid 3.2 km / towers 6 km (night18: Tuen Mun density, flicker/memory))
                    var wc = world.ShenzhenToWorld.MultiplyPoint3x4(new Vector3(kv.Key.x * 512f + 256f, 0f, kv.Key.y * 512f + 256f));
                    world.CullChunk(new Vector2(wc.x, wc.z), t == 0 ? 1900f : t == 1 ? 3200f : 6000f, go, 362f);
                }
                mesh.UploadMeshData(true);
            }
        }
        var sb = new System.Text.StringBuilder(); foreach (var kv in counts) sb.Append($" {kv.Key} {kv.Value}");
        Debug.Log($"Corridor: {n} Shenzhen buildings in {kits[0, 0].Count + kits[0, 1].Count + kits[0, 2].Count + kits[1, 0].Count + kits[1, 1].Count + kits[1, 2].Count} chunks ({nonRoadside} half-size facade) ({suppressed} suppressed for the 1:1 circuit), facades:{sb}");
        return n;
    }

    // Peak Road as in the Peak Road map (road, guardrails, lamps) in the HK frame, with the
    // guardrails opened where other roads join (Magazine Gap Road is where the route arrives)
    void BuildCorridorPeakRoad() {
        var pm = MapConfig.PeakRoad;
        var pk = new PeakTrack(Resources.Load<TextAsset>(pm.TrackResource).text, pm.RoadHalf, pm.Kerb);
        var root = new GameObject("PeakRoad").transform;
        root.SetParent(world.PeakRoot, false);
        int n = pk.Count, gaps = 0;
        var openL = new bool[n]; var openR = new bool[n];
        for (int i = 0; i < n; i++)
            foreach (var side in new[] { -1f, 1f }) {
                var w = world.PeakRoot.TransformPoint(pk.Edge(i, side * pk.RailOff));
                if (world.OnOtherRoad(new Vector2(w.x, w.z), w.y, world.PeakRoadIndex, 0.8f)) (side < 0 ? openL : openR)[i] = true;
            }
        foreach (var o in new[] { openL, openR }) {   // widen each opening by 2 points (4 m) both ways
            var c = (bool[])o.Clone();
            for (int i = 0; i < n; i++) if (c[i]) for (int j = Mathf.Max(0, i - 2); j <= Mathf.Min(n - 1, i + 2); j++) o[j] = true;
            for (int i = 0; i < n; i++) if (o[i] && (i == 0 || !o[i - 1])) gaps++;
        }
        BuildRoad(pk, pm, root);
        if (world.Rails != null) {                    // W-beams as everywhere (drawn; the road edges stay walls)
            var line = new List<Vector3>();
            foreach (var side in new[] { -1f, 1f }) {
                var open = side < 0 ? openL : openR;
                for (int i = 0; i <= n; i++) {
                    if (i < n && !open[i]) {
                        var w = world.PeakRoot.TransformPoint(pk.Edge(i, side * (pk.RailOff - 0.05f), PeakTrack.RoadLift));
                        line.Add(world.transform.InverseTransformPoint(w));
                        continue;
                    }
                    if (line.Count >= 2) { if (side > 0) line.Reverse(); world.Rails.AddLine(line, Rails.WBeamFixed, 0f); }
                    line.Clear();
                }
            }
        } else BuildRails(pk, root, openL, openR);
        BuildLamps(pk, root, openL, openR);
        Debug.Log($"Corridor: Peak Road built, {gaps} guardrail openings at junctions");
    }

    // impostor trees along streets of two lanes or more (primary to tertiary; in lan's city also the
    // smaller streets), off roads, water and buildings
    int seaTreesMoved;
    void PlantCorridorTrees() {
        var trees = new GameObject("StreetTrees").AddComponent<TreeImpostors>();
        if (worldRoot != null) trees.transform.SetParent(worldRoot, false);
        trees.DrawRadius = 2400f;
        var rnd = new System.Random(5);
        Rect cityRect = new Rect();
        if (city != null && city.data != null && city.data.bbox != null && city.data.bbox.Count >= 4)
            cityRect = Rect.MinMaxRect(city.data.bbox[0], city.data.bbox[1], city.data.bbox[2], city.data.bbox[3]);
        foreach (var r in world.Roads) {
            if (r.cls < 2 || r.cls > 5 || (r.flags & (CorridorWorld.BridgeFlag | CorridorWorld.TunnelFlag | CorridorWorld.LinkFlag | CorridorWorld.PeakRoadFlag)) != 0 || r.width < 7f) continue;
            var pts = r.pts;
            if (r.cls == 5) {   // small streets: only inside lan's city
                var l0 = world.ShenzhenRoot.InverseTransformPoint(pts[0]);
                if (!cityRect.Contains(new Vector2(l0.x, l0.z))) continue;
            }
            float run = 0, next = (float)rnd.NextDouble() * 18f;
            for (int i = 0; i + 1 < pts.Length; i++) {
                var a = new Vector2(pts[i].x, pts[i].z); var b = new Vector2(pts[i + 1].x, pts[i + 1].z);
                float len = Vector2.Distance(a, b);
                if (len < 0.01f) continue;
                var dir = (b - a) / len; var nrm = new Vector2(-dir.y, dir.x);
                for (; next < run + len; ) {
                    var c = a + dir * (next - run);
                    var lc = world.ShenzhenRoot.InverseTransformPoint(new Vector3(c.x, 0, c.y));
                    bool inCity = cityRect.Contains(new Vector2(lc.x, lc.z));
                    next += inCity ? 18f : 26f;
                    foreach (var side in new[] { -1f, 1f }) {
                        var tp = c + nrm * side * (r.width / 2f + 3.5f + (float)rnd.NextDouble());
                        // a tree on the sea circuit moves aside, not deleted
                        // (lan: 赛道有树就移到旁边)
                        {
                            var l3 = world.ShenzhenRoot.InverseTransformPoint(new Vector3(tp.x, 0, tp.y));
                            var lp = new Vector2(l3.x, l3.z);
                            if (SeaCircuitArea.MovedAside(lp, 17f, out var aside)) {
                                var w3 = world.ShenzhenRoot.TransformPoint(new Vector3(aside.x, 0, aside.y));
                                tp = new Vector2(w3.x, w3.z); seaTreesMoved++;
                            }
                        }
                        if (world.NearAnyRoad(tp, 1.5f) || world.IsWater(tp) || world.IsPhoto(tp) || !world.InBounds(tp) || world.NearBuilding(tp, 2.5f) || world.InGarageArea(tp, 1f)) continue;
                        if (inCity && szCity != null) {
                            var l3 = world.ShenzhenRoot.InverseTransformPoint(new Vector3(tp.x, 0, tp.y));
                            var lp = new Vector2(l3.x, l3.z);
                            if (szCity.Collide(ref lp, 2.5f) != Vector2.zero) continue;
                        }
                        float h = 6f + (float)rnd.NextDouble() * 6f;
                        int seed = rnd.Next();
                        float rot = (float)rnd.NextDouble() * 6.283f, tint = 0.85f + 0.25f * (float)rnd.NextDouble();
                        // a road sign stands here: skip only the tree (its numbers are drawn as before,
                        // so every other tree keeps its position and shape)
                        if (InSign(tp, 0)) continue;
                        trees.Add(new Vector3(tp.x, world.Ground(tp) - 0.3f, tp.y), h, TreeImpostors.ForHeight(h, seed), rot, tint);
                    }
                }
                run += len;
            }
        }
        // trees on the golf course beside Shahe West Road (grass + trees, lan 2026-12-19)
        trees.Build();
        if (seaTreesMoved > 0) Debug.Log($"SeaCircuit: {seaTreesMoved} street trees moved aside off the track");
        streetTrees = trees;
    }

    // smoke-test checks of the corridor data: is there a road at the route's level along the route,
    // and can a car follow it with the game's road-level rules?
    public string ProbeRoute(int n) {
        if (world == null) return "no corridor";
        int hits = 0, structs = 0; float maxDy = 0;
        for (int k = 0; k < n; k++) {
            int i = Mathf.RoundToInt((track.Count - 1) * (k + 0.5f) / n);
            var hq = world.Query(new Vector2(track.P[i].x, track.P[i].z), track.P[i].y, false, 4f);
            if (!hq.ok) continue;
            hits++; if (hq.structure) structs++;
            maxDy = Mathf.Max(maxDy, Mathf.Abs(hq.h - track.P[i].y));
        }
        int miss = 0, lost = 0, road = -1, worstIdx = 0; bool st = false; float yy = track.P[0].y, worst = 0;
        for (int i = 0; i < track.Count; i++) {
            var pp = new Vector2(track.P[i].x, track.P[i].z);
            var hq = world.Query(pp, yy, st, 2.5f, road);
            if (!hq.ok && st) hq = world.Query(pp, yy, true, 6.5f, road);
            if (!hq.ok) { miss++; if (++lost > 25) { yy = track.P[i].y; lost = 0; } continue; }
            lost = 0;
            if (Mathf.Abs(hq.h - yy) > worst) { worst = Mathf.Abs(hq.h - yy); worstIdx = i; }
            yy = hq.h; st = hq.structure; road = hq.road;
        }
        return $"probe {n} route points: on a road {hits}, on structures {structs}, max |road - route| {maxDy:0.0} m; " +
               $"drive along {track.Count} points: no road at the car's level {miss}, largest step {worst:0.00} m at s={track.S[worstIdx]:0} m";
    }

    // smoke: can a car follow the route without touching a pier or a tree trunk? The car's body
    // circles at every route point (2 m apart), at the road's level there, heading along the route
    public string ProbeObstacles(out int blocked) {
        blocked = 0;
        if (world == null) return "no corridor";
        int nPier = 0, nTree = 0, shown = 0, road = -1, lost = 0; bool st = false; float yy = track.P[0].y;
        var first = new System.Text.StringBuilder();
        for (int i = 0; i < track.Count; i++) {
            var pp = new Vector2(track.P[i].x, track.P[i].z);
            var hq = world.Query(pp, yy, st, 2.5f, road);
            if (!hq.ok && st) hq = world.Query(pp, yy, true, 6.5f, road);
            if (!hq.ok) { if (++lost > 25) { yy = track.P[i].y; lost = 0; } continue; }
            lost = 0; yy = hq.h; st = hq.structure; road = hq.road;
            var tn = track.Tan[i]; var f = new Vector2(tn.x, tn.z);
            f = f.sqrMagnitude > 1e-8f ? f.normalized : Vector2.up;
            bool pier = false, tree = false;
            foreach (float off in ObstacleCircles) {
                var c = pp + f * off;
                if (world.CollidePiers(ref c, yy, ObstacleR) != Vector2.zero) pier = true;
                c = pp + f * off;
                if (streetTrees != null && streetTrees.Collide(ref c, yy, ObstacleR) != Vector2.zero) tree = true;
                c = pp + f * off;
                if (forestTrees != null && forestTrees.Collide(ref c, yy, ObstacleR) != Vector2.zero) tree = true;
            }
            if (pier) nPier++;
            if (tree) nTree++;
            if ((pier || tree) && shown < 8) { first.Append($" s={track.S[i]:0}{(pier ? " pier" : "")}{(tree ? " tree" : "")}"); shown++; }
        }
        blocked = nPier + nTree;
        int trunks = (streetTrees != null ? streetTrees.Trunks : 0) + (forestTrees != null ? forestTrees.Trunks : 0);
        return $"obstacles: {world.PierCount} piers, {trunks} tree trunks solid; route points of {track.Count} where the car " +
               $"touches a pier {nPier}, a trunk {nTree}" + (first.Length > 0 ? ";" + first : "");
    }

    void Flash(string t) { msg = t; flashT = 1.8f; }
    static string Fmt(float t) => $"{(int)(t / 60)}:{t % 60:00.00}";

    // ------------------------------------------------------------ camera + loop
    Vector3 camPos, camLook;
    float camYaw, camY, lookY;
    // swipe on empty screen: orbit the camera around the car (yaw offset +
    // height), release and it eases back behind the car. Cockpit: look around.
    float orbitYaw, orbitPitch, orbitYawT, orbitPitchT, orbitIdle;
    int orbitFinger = -2; Vector2 orbitLast;
    int view;                                   // 0 near chase, 1 far chase, 2 cockpit interior
    CockpitFx cockpitFx;
    RiderFx riderFx;
    // surface height under q near the car's level (front/rear wheels, camera)
    float SurfaceAt(Vector2 q, float yref) {
        if (EditorSurface(q, yref, out float edH, out _) && Mathf.Abs(edH - yref) < 3f) return edH;
        if (world != null) {
            if (inGarage) return world.GarageHeight(q, yref, out float gh) ? gh : yref;   // axles/camera underground
            var hq = world.Query(q, yref, onStruct, 2.5f, curRoad);
            if (hq.ok) return hq.h;
            return onStruct ? yref : world.OffSurface(q, yref);
        }
        if (open != null) return open.Height(q.x, q.y);
        return track.Find(q.x, q.y, idx).y + PeakTrack.RoadLift;
    }

    void PlaceCar(float dt, bool snap) {
        // Body like a car on springs: pitch from the surface under the front and rear axles
        // (2.9 m apart) through a critically damped filter, a little roll in turns, and steps
        // between road levels eased out (stepOff). The slope also drives the hill force.
        var fwd = new Vector3(Mathf.Sin(yaw), 0, Mathf.Cos(yaw));
        float yc = y + PeakTrack.RoadLift;
        float hF = SurfaceAt(new Vector2(x + fwd.x * 1.45f, z + fwd.z * 1.45f), yc);
        float hR = SurfaceAt(new Vector2(x - fwd.x * 1.45f, z - fwd.z * 1.45f), yc);
        float slope = Mathf.Clamp((hF - hR) / 2.9f, -0.6f, 0.6f);
        if (world != null) grade = slope;
        float pitchT = flyAlt > 0.5f ? Mathf.Clamp(-flyRate * 1.2f, -7f, 5f)   // nose up climbing, down descending
                                     : -Mathf.Atan(slope) * Mathf.Rad2Deg;
        float rollT = steer * Mathf.Min(1, Mathf.Abs(v) / 25f) * 2f;
        if (CarChoice.MotorcycleSelected)
            // rider lean: bike rolls INTO the turn, up to ~42 degrees at
            // speed. Positive steer turns right (+yaw); positive Euler roll
            // tilts the up vector left, so the lean sign is negative (a car
            // body rolls outward, a bike leans in - it was reversed)
            rollT = -steer * Mathf.Clamp01(Mathf.Abs(v) / 30f) * 42f;
        if (floatingNow) {   // boat bob: pitch/roll on the swell, bow up with speed
            pitchT = Mathf.Sin(Time.time * 1.7f) * 1.6f - Mathf.Clamp01(Mathf.Abs(v) / 27.8f) * 2.5f;
            rollT += Mathf.Sin(Time.time * 1.3f + 1.1f) * 2.2f;
        }
        // body attitude is presentation only and must never flip the car
        // (lan 2026-12-31 车反了轮乱转): clamp pitch/roll targets and the
        // filters themselves, and if the rendered up vector still ends up
        // pointing down for a moment, auto-right in place.
        pitchT = Mathf.Clamp(pitchT, -32f, 32f);
        rollT = Mathf.Clamp(rollT, CarChoice.MotorcycleSelected ? -45f : -8f,
                                     CarChoice.MotorcycleSelected ? 45f : 8f);
        if (snap) { pitch1 = pitch2 = pitchT; roll1 = rollT; stepOff = 0; surfaceVy = 0; flipT = 0; }
        else {
            float k = 1 - Mathf.Exp(-dt * 12f);
            pitch1 = Mathf.Clamp(pitch1 + (pitchT - pitch1) * k, -35f, 35f);
            pitch2 = Mathf.Clamp(pitch2 + (pitch1 - pitch2) * k, -35f, 35f);
            roll1 = Mathf.Clamp(roll1 + (rollT - roll1) * (1 - Mathf.Exp(-dt * 6f)), -48f, 48f);
            stepOff *= Mathf.Exp(-dt * 7f);
        }
        var carAbs = new Vector3(x, yc + 0.02f + stepOff, z);   // world coordinates; rendered at carAbs - origin
        car.position = carAbs - origin;
        car.rotation = Quaternion.Euler(pitch2, yaw * Mathf.Rad2Deg, roll1);
        if (!snap && car.up.y < 0.25f) {
            flipT += dt;
            if (flipT > 0.6f) {   // upside down: right it here, stop, wheels stop
                pitch1 = pitch2 = roll1 = 0; v = 0; flipT = 0;
                car.rotation = Quaternion.Euler(0, yaw * Mathf.Rad2Deg, 0);
                Debug.Log("PeakRoad: car was upside down, auto-righted");
            }
        } else flipT = 0;
        // wheels turn only with the tyres on the ground (not airborne/flying)
        bool wheelsGrounded = flyAlt <= 0.1f && !floatingNow && car.up.y > 0.5f;   // SUV in water / flipped: wheels stop (lan 2027-01-01)
        if (wheelsGrounded)
            foreach (var w in wheels) w.GetChild(1).Rotate(Vector3.right, v * dt / 0.355f * Mathf.Rad2Deg, Space.Self);
        if (wheelMats != null && wheelMats.Count > 0) {
            // angle from the distance the car actually travelled this frame
            // (signed along its heading), not v*dt: Step substeps, collisions
            // and recentring make v*dt disagree with the rendered motion and
            // the wheels jittered against the road (lan 2026-12-27
            // "我的轮子正常就是有点抖"). Wrap at 2pi, not 100 turns, so the
            // float angle never loses the small low-speed increments.
            var xz = new Vector2(x, z);
            if (wheelPrevOk && !snap && wheelsGrounded) {
                float dist = Vector2.Dot(xz - wheelPrev, new Vector2(fwd.x, fwd.z));
                if (Mathf.Abs(dist) < 5f)   // teleport/recentre: no spin
                    wheelAngle += Mathf.Clamp(dist / Mathf.Max(0.1f, wheelHub), -0.5f, 0.5f);   // max 29 deg a frame: no strobing
                wheelAngle %= 6.283185f;
            }
            wheelPrev = xz; wheelPrevOk = true;
            foreach (var m in wheelMats) if (m != null) m.SetFloat("_WheelAngle", wheelAngle);
        }
        if (engine != null) {
            engine.Speed = Mathf.Abs(v) / VMax; engine.Throttle = inGas ? 1f : 0f;
            engine.OffRoad = world != null && offF > 0.5f;
            engine.Water = floatingNow ? 0.35f + 0.65f * Mathf.Clamp01(Mathf.Abs(v) / 27.8f) : 0f;
            // city ambience: present in town, ducked by speed/wind and on open water
            engine.City = (floatingNow ? 0.25f : 1f) * (1f - 0.75f * Mathf.Clamp01(Mathf.Abs(v) / 60f));
        }
        if (wakeFx == null) wakeFx = new GameObject("WakeFx").AddComponent<WakeFx>();
        wakeFx.Tick(dt, floatingNow, carAbs, fwd, Mathf.Abs(v), waterYNow, origin);
        if (traffic != null) { traffic.PlayerVel = new Vector2(fwd.x, fwd.z) * v; traffic.PlayerPos = carAbs; traffic.PlayerFwd = new Vector2(fwd.x, fwd.z); }
        UpdateHeadlightPool();   // segmented strip re-laid on the road ahead (DuskLighting)

        // The camera is placed relative to the car every frame; only its heading is smoothed.
        // (Smoothing the world position made the camera trail further behind the faster the
        // car went: about v / 6 metres, ~12 m at 250 km/h.)
        if (snap) { camYaw = yaw; orbitYaw = orbitYawT = orbitPitch = orbitPitchT = 0f; }
        else camYaw = Mathf.LerpAngle(camYaw * Mathf.Rad2Deg, yaw * Mathf.Rad2Deg, 1 - Mathf.Exp(-dt * 5f)) * Mathf.Deg2Rad;
        float camHead = camYaw + orbitYaw;
        var cfwd = new Vector3(Mathf.Sin(camHead), 0, Mathf.Cos(camHead));
        float sp = Mathf.Max(0, v);
        Vector3 want, look; float fov;
        if (cockpitFx == null) {
            var cg = new GameObject("CockpitFx");
            cg.transform.SetParent(car, false);
            cockpitFx = cg.AddComponent<CockpitFx>();
        }
        cockpitFx.Ensure(CarChoice.CockpitPropNeeded);   // rebuilds if an import loads
        cockpitFx.gameObject.SetActive(view == 2);
        if (riderFx != null) {   // hang off further than the bike; hidden inside the helmet view
            riderFx.SetVisible(view != 2);
            riderFx.SetLean(steer, Mathf.Abs(v) / 30f, Mathf.Max(dt, 0.001f));
        }
        if (view == 2) {                         // cockpit interior, driver head
            cockpitFx.SetSteer(steer);
            var right = new Vector3(fwd.z, 0, -fwd.x);
            bool moto = CarChoice.MotorcycleSelected;
            want = carAbs + (moto ? Vector3.zero : -right * 0.40f)
                 + fwd * (moto ? -0.15f : -0.25f)
                 + Vector3.up * (moto ? 1.32f : 1.18f);   // helmet height, 1.56m model (fix161)
            float lookYaw = yaw + Mathf.Clamp(orbitYaw, -2.1f, 2.1f);
            var lfwd = new Vector3(Mathf.Sin(lookYaw), 0, Mathf.Cos(lookYaw));
            look = want + lfwd * 25f + Vector3.up * ((moto ? -1.6f : -1.1f) + orbitPitch * 18f)
                 + right * steer * 2.0f;         // look into the turn a little
            fov = 68f + Mathf.Min(12f, sp * 0.1f);
        } else if (view == 1) {                  // far chase
            want = carAbs - cfwd * 7.5f + Vector3.up * (2.8f + orbitPitch * 4f);
            look = carAbs + cfwd * 6f * Mathf.Cos(orbitYaw) + Vector3.up * 1.1f;
            fov = 60f + Mathf.Min(18f, sp * 0.15f);
        } else {                                 // near chase (default): fixed distance at any speed
            want = carAbs - cfwd * 5.2f + Vector3.up * (1.65f + orbitPitch * 3f);
            look = carAbs + cfwd * 7f * Mathf.Cos(orbitYaw) + Vector3.up * 0.9f;
            fov = 58f + Mathf.Min(18f, sp * 0.13f); // wider view conveys speed instead of distance
        }
        // Keep the camera above the ground under it (road at the car's level, verge, terrain; in
        // tunnels and on bridges the car's level), then ease its height: the ground clamp used to
        // be applied after the easing, so the camera jumped whenever it swung over a verge.
        float groundY = SurfaceAt(new Vector2(want.x, want.z), yc) - PeakTrack.RoadLift;
        want.y = Mathf.Max(want.y, groundY + (view == 2 ? 0.9f : 1.3f));
        if (snap) { camY = want.y; lookY = look.y; }
        else { float k = 1 - Mathf.Exp(-dt * 10f); camY = Mathf.Lerp(camY, want.y, k); lookY = Mathf.Lerp(lookY, look.y, k); }
        want.y = Mathf.Max(camY, groundY + 0.4f); look.y = lookY;
        camPos = want;
        camLook = look; // also rigid: a lagging aim point drifts behind the car at speed
        var p = camPos;
        if (shake > 0) {   // smooth noise, impacts only (scraping a wall no longer shakes the view)
            float t = Time.time * 22f;
            p += new Vector3(Mathf.PerlinNoise(t, 0.37f) - 0.5f, Mathf.PerlinNoise(0.71f, t) - 0.5f, 0) * shake * 0.16f;
            shake = Mathf.Max(0, shake - dt * 3f);
        }
        cam.transform.position = p - origin;
        cam.transform.LookAt(camLook - origin);
        cam.fieldOfView = fov;
    }

    void Update() {
        if (!ready) return;
        if (Time.unscaledDeltaTime > 0) fps = Mathf.Lerp(fps, 1f / Time.unscaledDeltaTime, 0.05f);
        if (fixedStep <= 0) Urp.UpdateFrameGuard();        // lower the render scale if frames drop
        AutoShot.phase = "update";
        if (building) EditorInput(); else ReadInput();
        float dt = paused || mapOpen ? 0f : fixedStep > 0 ? fixedStep : Mathf.Min(0.1f, Time.deltaTime);   // (time scale 0 while paused)
        int sub = Mathf.CeilToInt(dt / 0.012f);
        if (sub > 0) {
            lastDt = dt / sub;
            for (int i = 0; i < sub; i++) Step(dt / sub);
        }
        Recentre(false);
        if (flashT > 0 && (flashT -= dt) <= 0) {
            if (state == State.Run || state == State.Free) msg = null;
            else if (state == State.Ready) msg = "踩油门出发";
        }
        PlaceCar(dt, false);
        if (building) EditorCamera();
        UpdateMiniMap();
        AutoShot.phase = "update done";
    }

    void LateUpdate() { AutoShot.phase = "render"; }

    // ------------------------------------------------------------ input (multi-touch; the touch areas are laid out by the HUD)
    string diag1, diag2; float diagNext;   // HUD diagnostics lines, updated 4 times a second
    void ReadInput() {
        if (mapOpen) { MapInput(); return; }
        bool g = false, br = false, l = false, r = false;
        var points = new List<Vector2>();
        for (int i = 0; i < Input.touchCount; i++) {
            var t = Input.GetTouch(i);
            var p = new Vector2(t.position.x, Screen.height - t.position.y);
            if (t.phase == TouchPhase.Began) Tap(p);
            if (t.phase != TouchPhase.Ended && t.phase != TouchPhase.Canceled) points.Add(p);
        }
        if (Input.touchCount == 0 && Input.GetMouseButton(0)) {
            var p = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            if (Input.GetMouseButtonDown(0)) Tap(p);
            points.Add(p);
        }
        // swipe-drag on empty screen orbits the camera (not on pedals/steering/toolbar)
        bool OverControl(Vector2 p) => Hud.Contains(bGas, p) || Hud.Contains(bBrake, p) ||
            Hud.Contains(bLeft, p) || Hud.Contains(bRight, p) || Hud.Contains(bReset, p) ||
            Hud.Contains(bView, p) || Hud.Contains(bJump, p) || Hud.Contains(bPause, p);
        if (!paused && !building) {
            bool anyDrag = false;
            for (int i = 0; i < Input.touchCount; i++) {
                var t = Input.GetTouch(i);
                var p = new Vector2(t.position.x, Screen.height - t.position.y);
                if (t.phase == TouchPhase.Began && orbitFinger == -2 && !OverControl(p)) {
                    orbitFinger = t.fingerId; orbitLast = p;
                } else if (t.fingerId == orbitFinger) {
                    if (t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary) {
                        var d = p - orbitLast; orbitLast = p; anyDrag = true;
                        float k = 160f / Mathf.Max(1f, Screen.width) * Mathf.Deg2Rad;  // ~160 deg per full-width swipe, garage sign
                        orbitYawT -= d.x * k;
                        orbitPitchT = Mathf.Clamp(orbitPitchT - d.y * k * 0.45f, -0.35f, 1.1f);  // drag up = higher camera
                        orbitIdle = 0f;
                    } else if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled) orbitFinger = -2;
                }
            }
            if (Input.touchCount == 0 && Input.GetMouseButton(0)) {
                var p = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                if (Input.GetMouseButtonDown(0) && !OverControl(p)) { orbitFinger = -1; orbitLast = p; }
                else if (orbitFinger == -1) {
                    var d = p - orbitLast; orbitLast = p; anyDrag = true;
                    float k = 160f / Mathf.Max(1f, Screen.width) * Mathf.Deg2Rad;
                    orbitYawT -= d.x * k;
                    orbitPitchT = Mathf.Clamp(orbitPitchT - d.y * k * 0.45f, -0.35f, 1.1f);  // drag up = higher camera
                    orbitIdle = 0f;
                }
            } else if (orbitFinger == -1) orbitFinger = -2;
            if (!anyDrag && orbitFinger == -2) {   // released: hold a moment, then ease back behind the car
                orbitIdle += Time.unscaledDeltaTime;
                if (orbitIdle > 0.6f) { orbitYawT = Mathf.Atan2(Mathf.Sin(orbitYawT), Mathf.Cos(orbitYawT)); orbitYaw = orbitYawT; orbitYawT = 0f; orbitPitchT = 0f; }
            }
            float ok = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 14f);
            orbitYaw += (orbitYawT - orbitYaw) * ok;
            orbitPitch += (orbitPitchT - orbitPitch) * ok;
        }
        if (Input.GetKeyDown(KeyCode.Escape)) SetPaused(!paused);
        if (paused) { inGas = inBrake = inLeft = inRight = false; return; }
        foreach (var p in points) {
            g |= Hud.Contains(bGas, p); br |= Hud.Contains(bBrake, p); l |= Hud.Contains(bLeft, p); r |= Hud.Contains(bRight, p);
        }
        inGas = g || autoGas || Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow);
        inBrake = br || Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.Space);
        inLeft = l || Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow);
        inRight = r || Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow);
        if (autoSteer) { inLeft = d > 0.8f; inRight = d < -0.8f; }
        if (Input.GetKeyDown(KeyCode.R)) { ResetRace(8f); Recentre(true); PlaceCar(0, true); }
        if (Input.GetKeyDown(KeyCode.C)) { view = (view + 1) % 3; PlaceCar(0, true); }
        if (Input.GetKeyDown(KeyCode.N) && world != null) JumpNext();
        if (Input.GetKeyDown(KeyCode.P)) { CarPaint.Next(); CarPaint.Apply(paintMats); if (car != null) ImportedCar.RefreshPaint(car.transform); Flash("车身颜色：" + CarPaint.Name); }
    }

    // debug info for automated runs
    public string Status() => !ready ? "loading " + loadingStep : $"s={s:0.0} v={v:0.0} d={d:0.00} y={y:0.0} state={state} cp={cp} tiles={tiles.Loaded}/{tiles.Total} pending={tiles.Pending} trees={(near != null ? near.TreesShown : 0)}"
        + (world != null ? $" onStruct={onStruct} routeOff={routeOff:0} road={RoadNameAt(s)}" : "")
        + (traffic != null ? $" traffic={traffic.Live} crashes={traffic.Crashes}" : "")
        + (photoBld != null ? $" buildings={photoBld.Loaded}/{photoBld.Total}" : "")
        + (world != null && world.Rails != null ? $" rails={world.Rails.WBeams}/{world.Rails.Count} broken={world.Rails.Broken}" : "");

    // smoke test: jump to a point of the route and report where the car is
    public void TeleportForTest(float atS) => Teleport(atS);
    public void SetSpeedForTest(float mps) { v = mps; }
    public CorridorWorld World => world;
    public int WorldApproachAprons => world != null ? world.ApproachAprons : 0;
    public int WorldBridgeEndCaps => world != null ? world.BridgeEndCaps : 0;
    public int WorldBridgeEnds => world != null ? world.BridgeEnds : 0;
    public Vector2 CarXZ => new Vector2(x, z);
    public float Yaw => yaw;
    public float RouteLength => track != null ? track.Length : 0f;
}

// (HendersonLod removed 2026-12-23: it hid the tower whenever Camera.main
// was >30 km away, which is the normal state with the car in Shenzhen -
// frustum culling alone is the right visibility test for a landmark.)

// Henderson LOD (lan 2026-12-26: 1km外25k带贴图): within 1 km the
// 120,000-face textured inner tower (compressed from 497,932,
// lan 2026-12-27) plus the 25,000-face dark glass shell; beyond
// 1 km only the 25k shell geometry, wearing the tower texture
// (its UVs survived decimation). Hysteresis
// 950/1050 m against flicker at the boundary. No camera (editor
// aerial) uses the far LOD, which is still fully visible.
public class HendersonLod : MonoBehaviour {
    public Renderer[] inner, shell;
    public Material glassMat, texMat;
    float nextCheck;
    bool far = true, applied;
    void Update() {
        if (Time.time < nextCheck) return;
        nextCheck = Time.time + 0.5f;
        var cam = Camera.main;
        float d = cam == null ? float.MaxValue
            : Vector3.Distance(cam.transform.position, transform.position);
        bool wantFar = far ? d > 950f : d > 1050f;
        if (wantFar == far && applied) return;
        far = wantFar; applied = true;
        if (inner != null)
            foreach (var r in inner) if (r != null) r.enabled = !far;
        if (shell != null)
            foreach (var r in shell) if (r != null) {
                r.enabled = true;
                var ms = r.sharedMaterials;
                for (int i = 0; i < ms.Length; i++) ms[i] = far ? texMat : glassMat;
                r.sharedMaterials = ms;
            }
    }
}

// Whole-landmark distance cull (ICC/HKCEC): beyond dist from the camera
// the renderers switch off; no camera (editor aerial) stays visible.
public class LandmarkCull : MonoBehaviour {
    public Renderer[] rends;
    public float dist = 8000f;
    float nextCheck;
    bool shown = true;
    void Update() {
        if (Time.time < nextCheck) return;
        nextCheck = Time.time + 0.5f;
        var cam = Camera.main;
        bool want = cam == null || Vector3.Distance(cam.transform.position, transform.position) < dist;
        if (want == shown) return;
        shown = want;
        if (rends != null) foreach (var r in rends) if (r != null) r.enabled = want;
    }
}
