using UnityEngine;

// The driving HUD, laid out after the reference racing HUD the user picked and drawn in Apple's
// iOS style (Hud.cs, IMGUI), compact so the road stays in view on a phone: top left the run (time,
// checkpoints, progress, best, distance), top right the speed with a power bar, top centre an
// "island" with the road name and the route arrow that grows to show messages (checkpoints, wrong
// way, finish), under it the diagnostics; left the heading-up minimap (MiniMap.cs), right a small
// toolbar (restart, view, next section, pause); the steering buttons and pedals as round glass
// buttons; a pause sheet with sound, traffic, HDR, the body colour and the way back to the menu.
// (A version with iOS's own views and Liquid Glass was tried and dropped: the phone got hot fast.)
// Points throughout (Hud.S pixels each); touch areas are kept in pixels for ReadInput and Tap.
public partial class PeakRoadGame {
    // touch areas, pixels (GUI space: origin top left), set while drawing
    Rect bLeft, bRight, bBrake, bGas, bReset, bView, bJump, bPause;
    Rect bSheet, bSound, bHdr, bExit, bResume, bBuild, bMusicNext, bMusicToggle, bDrift, bDusk;
    Rect bMap, bMapClose, bMapGo, bMapCar, bMapNav, bMapNavCancel, bNavCancel, bMapZoomIn, bMapZoomOut;
    NavRoute nav; bool navOn, navPlanning; Vector2 navDest; Vector2[] navPath; float[] navCum;
    int navSeg, navGen; float navRemain, navOff, navCheckT, navRerouteCool, navOffT; string navText; int navTextKey = -1;
    bool mapOpen, mapSelOn; Vector2 mapCentre, mapSel; float mapView = 11000f;
    string mapHint; int mapFinger = -2; Vector2 mapDragLast, mapDragStart; float mapPinchD;
    readonly Rect[] bTraffic = new Rect[4];   // 车流: 关 / 低 / 中 / 高
    readonly Rect[] bSwatch = new Rect[CarPaint.Names.Length];
    bool paused;
    MiniMap miniMap;
    float islandW, islandH, power, pressL, pressR, pressB, pressG, sheetT;
    float diagW;
    string tilesLine;
    static readonly string[] speedText = new string[1001];
    string distText; int distKey = int.MinValue;
    string cpText; int cpKey = -1;
    string bestText; float bestFor = -1f;
    string roadFor, roadMain, roadLatin;
    string msgFor, msgL1, msgL2; Tone msgTone; float msgW1, msgW2;
    string offText; int offKey = -1;
    string rpmText = ""; int rpmTextKey = -1;
    bool pressedLooks; float preparedFor;

    // sizes (points): the run panel and the minimap share the left column, the speed panel and
    // the toolbar the right one
    const float CardW = 168f, CardH = 66f, CardR = 16f, MapH = 104f, SpeedW = 148f, BarH = 32f, Gap = 8f;
    // on the clear glass the game shows through, so the grey labels are brighter than iOS's
    // secondary (0.62) and tertiary (0.34) labels, and every text has a shadow (0.55)
    static readonly Color Sec = Hud.Alpha(Hud.Secondary, 1.3f), Ter = Hud.Alpha(Hud.Tertiary, 1.6f);
    const float TextShadow = 0.55f;
    const string Credits = "地形 Copernicus DEM © DLR/Airbus · 香港地形/实景三维 © 地政總署 (CSDI) · 道路/路线 © OpenStreetMap contributors, OSRM · 车模 Ddiaz Design (CC BY-NC-SA)";

    void Awake() { useGUILayout = false; }            // no GUILayout: OnGUI skips the Layout event

    void OnDestroy() {
        if (paused) { Time.timeScale = 1f; AudioListener.pause = false; }
        if (miniMap != null) miniMap.Dispose();
    }

    // pause sheet: the game stops (time scale 0), and so does the sound
    void SetPaused(bool on) {
        if (paused == on) return;
        paused = on;
        Time.timeScale = on ? 0f : 1f;
        AudioListener.pause = on;
        if (on) { inGas = inBrake = inLeft = inRight = false; SystemMusic.EnsureMix(); }
    }

    // the roads (major: expressways, trunk and primary roads) and the route for the minimap
    void BuildMiniMap() {
        try {
            Vector3[][] rs = null; bool[] major = null;
            System.Func<Vector2, bool> sea = null;
            if (world != null) {
                int n = world.Roads.Count;
                var pitLines = SeaPitMinimapPts();   // pit lane / ramp / parking
                int extra = 1 + (pitLines != null ? pitLines.Length : 0);
                rs = new Vector3[n + extra][]; major = new bool[n + extra];
                for (int i = 0; i < n; i++) {
                    var ri = world.Roads[i];
                    rs[i] = ri.pts; major[i] = ri.cls <= 2 || (ri.flags & CorridorWorld.ExpresswayFlag) != 0;
                }
                rs[n] = SeaMinimapPts(); major[n] = true;   // sea circuit loop
                if (pitLines != null)
                    for (int i = 0; i < pitLines.Length; i++) {
                        rs[n + 1 + i] = pitLines[i]; major[n + 1 + i] = i < 2;
                    }
                var w = world;
                sea = p => w.IsWater(p);
            }
            miniMap = new MiniMap(rs, major, track.P, sea);
            if (world != null) nav = new NavRoute(world.Roads);   // graph builds on a worker thread
        } catch (System.Exception e) { Debug.LogException(e); miniMap = null; }
    }
    public string MiniMapCheck() => miniMap == null ? "none" : (miniMap.CanDraw ? "material ok, " : "material MISSING, ") + miniMap.BuildNow(new Vector2(x, z));
    public void SetPausedForTest(bool on) => SetPaused(on);
    public bool FlashActiveForTest => flashT > 0;
    public int LoadingIndex => loadingIndex;
    public string MiniMapStats => miniMap == null ? "none" : $"{miniMap.Builds} builds, last: {miniMap.Stats}";
    public void RunForTest(float time, int passed) { state = State.Run; raceTime = time; cp = Mathf.Clamp(passed, 0, checkpoints.Length); msg = null; flashT = 0; }
    public void ResetForTest() { ResetRace(8f); Recentre(true); PlaceCar(0, true); }
    public void PlaceForTest(Vector2 xz) { x = xz.x; z = xz.y; PlaceCar(0, true); }
    // merged world: park the car anywhere (autoshot road spots off the route), on the highest road at
    // the point (or the ground beside it), heading yawDeg, with the tiles around it loaded as Teleport does
    public void PlaceAtForTest(Vector2 xz, float yawDeg) {
        if (world == null) return;
        x = xz.x; z = xz.y; yaw = yawDeg * Mathf.Deg2Rad; v = 0;
        var hit = world.Query(xz, 1000f, true, 2000f);
        y = (hit.ok ? hit.h : world.OffSurface(xz, 0)) - PeakTrack.RoadLift;
        onStruct = hit.ok && hit.structure; curRoad = hit.ok ? hit.road : -1; curLead = hit.ok ? hit.lead : -1;
        state = State.Free; msg = null;
        Recentre(true);
        PlaceCar(0, true);
        if (world != null) { world.PreloadSurface(car.position); world.PreloadBuildings(car.position); }   // night21 streaming: fill the teleport target at once
        if (tiles.follow != null) tiles.Preload(car.position, tiles.LoadRadius);              // render coordinates
        if (photoBld != null && photoBld.follow != null) photoBld.Preload(car.position, 600f);
        if (traffic != null) traffic.Populate();
    }
    public Vector2 RouteRightForTest => new Vector2(track.Right[Mathf.Clamp(idx, 0, track.Count - 1)].x, track.Right[Mathf.Clamp(idx, 0, track.Count - 1)].z);
    public float CheckpointS(int k) => checkpoints[Mathf.Clamp(k, 0, checkpoints.Length - 1)];

    // minimap: metres across (zooms out with speed) and how far from the car the view reaches
    // (the car sits 38 % up from the bottom)
    float MapViewM => Mathf.Lerp(600f, 950f, Mathf.Clamp01((Mathf.Abs(v) - 15f) / 55f));
    float MapReachM { get { float w = MapViewM, h = w * MapH / CardW; return Mathf.Sqrt(0.25f * w * w + 0.3844f * h * h) + 40f; } }

    void UpdateMiniMap() {
        if (nav != null) nav.Poll();
        NavTick();
        if (miniMap == null || !hud) return;
        if (mapOpen) miniMap.UpdateCentre(mapCentre, mapView * 0.58f, mapView);   // reach = half diagonal; 0.75 never fits the 16 km raster cap at the 11 km opening view and requeued forever
        else miniMap.Update(new Vector2(x, z), yaw, MapReachM);
    }

    // ------------------------------------------------------------ navigation (A* over the road network)
    void StartNav() {
        if (!mapSelOn || nav == null) return;
        // a new navigation kills the old route immediately (lan
        // 2026-12-27: 有新导航旧路线就消掉; 2026-12-29: 深港也可以重新
        // 计算路线 重新导航旧路线消失) - not when the plan lands, a
        // failed plan does not bring the old route back, and starting
        // again while a plan is still running supersedes it (the graph
        // is the merged Shenzhen+Hong Kong network, so a cross-border
        // destination replans the same way)
        navOn = false; navPath = null; navCum = null; bNavCancel = new Rect();
        if (miniMap != null) miniMap.SetNavRoute(null);
        navDest = mapSel; navPlanning = true; navOffT = 0f; mapHint = "规划中…"; int gen = ++navGen;
        nav.Plan(new Vector2(x, z), yaw, navDest, (path, length, err) => {
            if (gen != navGen) return;   // cancelled or superseded while planning
            navPlanning = false;
            if (path == null) { mapHint = err ?? "没有路线"; return; }
            navPath = path; navCum = NavRoute.Cumulative(path); navSeg = 0;
            navRemain = length; navOff = 0f; navOffT = 0f; navRerouteCool = 1.5f; navOn = true; autoNavOn = true; navTextKey = -1;
            if (miniMap != null) miniMap.SetNavRoute(path);
            SetMapOpen(false);
        });
    }

    void ClearNav() { autoNavOn = false;
        navGen++; navOn = false; navPlanning = false; navOffT = 0f; navPath = null; navCum = null; bNavCancel = new Rect();
        if (miniMap != null) miniMap.SetNavRoute(null);
    }

    // 重新计算路线 (lan 2026-12-29) means deviation-triggered replanning:
    // follow the route, and when the car has clearly left it (>22 m from
    // the line for ~0.5 s, so a wide carriageway or a lane change does
    // (fix159: 35 m/0.75 s never fired on parallel HK streets)
    // not trigger it), drop the old route at once and plan a new one
    // from here to the same destination - Shenzhen<->Hong Kong included,
    // the graph is the merged network. Checked 4x a second; a short
    // grace after a route lands stops snap jitter replanning in a loop,
    // and a failed replan retries instead of resurrecting the old route.
    // off the fixed route (free drive AND the Shenzhen-Hong Kong timed race,
    // lan 2027-01-01: 港深计时赛偏离也要重新计算导航): navigate to the next
    // checkpoint (the finish once every checkpoint is passed). Deviation
    // from that nav route replans in NavTick as usual. Cancelling it keeps
    // it off until the car is back on the route.
    bool autoNavBlocked; float autoNavOffT; bool autoNavOn;
    bool initialNavDone;
    // Journey initial navigation (lan 2027-01-02: 深港只是分段+初始导航):
    // plan the route to the finish once at the start, so guidance is on
    // from the first metre; deviation replans as usual, cancelling it
    // does not bring it back until the next restart.
    void InitialNavTick() {
        if (initialNavDone || !map.FreeDrive || world == null || nav == null || mapOpen || paused) return;
        if (state != State.Free && state != State.Ready && state != State.Run) return;
        if (navOn || navPlanning) { initialNavDone = true; return; }
        initialNavDone = true;
        var p = track.P[track.IndexAt(finishS)];
        navDest = new Vector2(p.x, p.z); navPlanning = true; int gen = ++navGen;
        nav.Plan(new Vector2(x, z), yaw, navDest, (path, length, err) => {
            if (gen != navGen) return;
            navPlanning = false;
            if (path == null) return;
            navPath = path; navCum = NavRoute.Cumulative(path); navSeg = 0;
            navRemain = length; navOff = 0f; navOffT = 0f; navRerouteCool = 1.5f; navOn = true; autoNavOn = true; navTextKey = -1;
            if (miniMap != null) miniMap.SetNavRoute(path);
        });
    }
    void AutoNavTick() {
        InitialNavTick();
        if (world == null || nav == null || checkpoints == null || mapOpen || paused) return;
        if (routeOff < 25f) { autoNavBlocked = false; autoNavOffT = 0f; return; }
        if (navOn || navPlanning || autoNavBlocked || Mathf.Abs(v) < 3f) return;
        autoNavOffT += Time.deltaTime;
        if (autoNavOffT < 1f) return;
        autoNavOffT = 0f;
        int k = state == State.Run ? cp : 0;   // timed race: the next unpassed checkpoint
        if (state != State.Run) while (k < checkpoints.Length && checkpoints[k] <= s) k++;
        float targetS = k < checkpoints.Length ? checkpoints[k] : finishS;
        var p = track.P[track.IndexAt(targetS)];
        navDest = new Vector2(p.x, p.z); navPlanning = true; int gen = ++navGen;
        nav.Plan(new Vector2(x, z), yaw, navDest, (path, length, err) => {
            if (gen != navGen) return;
            navPlanning = false;
            if (path == null) { autoNavBlocked = true; return; }
            navPath = path; navCum = NavRoute.Cumulative(path); navSeg = 0;
            navRemain = length; navOff = 0f; navOffT = 0f; navRerouteCool = 1.5f; navOn = true; autoNavOn = true; navTextKey = -1;
            if (miniMap != null) miniMap.SetNavRoute(path);
        });
    }

    void NavTick() {
        AutoNavTick();
        if (!navOn || mapOpen || paused) return;
        navRerouteCool -= Time.deltaTime;
        navCheckT -= Time.deltaTime;
        if (navCheckT > 0f) return;
        navCheckT = 0.25f;
        if (navPath != null) {
            navSeg = NavRoute.Track(navPath, navCum, navSeg, new Vector2(x, z), out navOff, out navRemain);
            if (navRemain < 40f && navOff < 22f) { bool wasAuto = autoNavOn; ClearNav(); if (!wasAuto) msg = "到达目的地"; return; }
            navOffT = navOff > 22f ? navOffT + 0.25f : 0f;
        }
        bool deviated = navPath != null && navOffT >= 0.5f && navRerouteCool <= 0f;
        if ((navPath == null || deviated) && !navPlanning && nav != null &&
            (navPath != null || navRerouteCool <= 0f)) {
            navPlanning = true; navOffT = 0f; int gen = ++navGen;
            navPath = null; navCum = null; navTextKey = -1;   // old route gone now
            if (miniMap != null) miniMap.SetNavRoute(null);
            nav.Plan(new Vector2(x, z), yaw, navDest, (path, length, err) => {
                if (gen != navGen || !navOn) return;   // superseded by a new navigation / cancel
                navPlanning = false;
                if (path == null) { navRerouteCool = 2f; return; }
                navPath = path; navCum = NavRoute.Cumulative(path); navSeg = 0; navRemain = length;
                navOff = 0f; navOffT = 0f; navRerouteCool = 1.5f; navTextKey = -1;
                if (miniMap != null) miniMap.SetNavRoute(path);
            });
        }
    }

    // ------------------------------------------------------------ fullscreen map + teleport (step 1)
    void SetMapOpen(bool on) {
        if (mapOpen == on) return;
        mapOpen = on;
        if (on) {
            // open at the maximum extent (11 km across), pinch in from there
            // (lan 2026-12-28: 地图从最大开始不是双指反向 - fix117 flipped the
            // pinch on a misread; the pinch itself was never reversed)
            mapCentre = new Vector2(x, z); mapView = 11000f; mapSelOn = false; mapHint = null; mapFinger = -2;
            inGas = inBrake = inLeft = inRight = false;
            Time.timeScale = 0f; AudioListener.pause = true;
        } else if (!paused) { Time.timeScale = 1f; AudioListener.pause = false; }
    }

    // screen pixels -> world x,z on the north-up fullscreen map
    Vector2 MapToWorld(Vector2 px) {
        float ppm = Screen.width / mapView;   // pixels per metre across
        return mapCentre + new Vector2((px.x - Screen.width / 2f) / ppm, -(px.y - Screen.height / 2f) / ppm);
    }
    Vector2 WorldToMapPt(Vector2 w) {   // world -> points
        float ppm = Hud.W / mapView;
        return new Vector2(Hud.W / 2f + (w.x - mapCentre.x) * ppm, Hud.H / 2f - (w.y - mapCentre.y) * ppm);
    }

    // tap near a paifang marker selects that group's road anchor, so the
    // existing 导航/传送 buttons go there (lan 2026-12-29)
    bool TrySelectLandmark(Vector2 px) {
        // nearest marker within a tight radius (fix149): first-match at
        // 26 pt picked the wrong group at maximum map extent, where
        // 26 pt is ~700 m and groups can sit 350 m apart; the marker
        // disc itself is 24 pt across, so 16 pt still covers it
        var pt = px / Hud.S;
        int best = -1; float bestD = 16f;
        for (int i = 0; i < landmarkGroups.Count; i++) {
            float d = Vector2.Distance(pt, WorldToMapPt(landmarkGroups[i].paifang));
            if (d < bestD) { bestD = d; best = i; }
        }
        if (best < 0) return false;
        mapSel = landmarkGroups[best].road; mapSelOn = true;
        mapHint = $"牌坊{best + 1} · 点导航或传送去这里";
        return true;
    }

    // drag to pan, pinch to zoom, tap to pick a point (buttons go through Tap)
    void MapInput() {
        if (Input.GetKeyDown(KeyCode.Escape)) { SetMapOpen(false); return; }
        if (Input.touchCount >= 2) {
            var a = Input.GetTouch(0); var b = Input.GetTouch(1);
            float d = Vector2.Distance(a.position, b.position);
            if (mapPinchD > 0f && d > 0f) mapView = Mathf.Clamp(mapView * mapPinchD / d, 250f, 11000f);   // spread = zoom in (standard); fix117 flipped this on a misread, lan 2026-12-28: 不是双指反向
            mapPinchD = d; mapFinger = -3;   // a pinch is not a tap
            return;
        }
        mapPinchD = 0f;
        for (int i = 0; i < Input.touchCount; i++) {
            var t = Input.GetTouch(i);
            var p = new Vector2(t.position.x, Screen.height - t.position.y);
            if (t.phase == TouchPhase.Began) {
                if (Hud.Contains(bMapClose, p) || Hud.Contains(bMapGo, p) || Hud.Contains(bMapCar, p) || Hud.Contains(bMapNav, p) || Hud.Contains(bMapNavCancel, p) || Hud.Contains(bMapZoomIn, p) || Hud.Contains(bMapZoomOut, p)) Tap(p);
                else { mapFinger = t.fingerId; mapDragLast = mapDragStart = p; }
            } else if (t.fingerId == mapFinger) {
                if (t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary) {
                    float ppm = Screen.width / mapView;
                    mapCentre -= new Vector2((p.x - mapDragLast.x) / ppm, -(p.y - mapDragLast.y) / ppm);
                    mapDragLast = p;
                } else if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled) {
                    if (Vector2.Distance(p, mapDragStart) < 24f && !TrySelectLandmark(p)) { mapSel = MapToWorld(p); mapSelOn = true; mapHint = null; }
                    mapFinger = -2;
                }
            }
        }
        if (Input.touchCount == 0) {
            float wheel = Input.GetAxis("Mouse ScrollWheel");
            if (wheel != 0f) mapView = Mathf.Clamp(mapView * (wheel > 0 ? 0.85f : 1.18f), 250f, 11000f);   // wheel up = zoom in, same standard direction as pinch
            var p = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            if (Input.GetMouseButtonDown(0)) {
                if (Hud.Contains(bMapClose, p) || Hud.Contains(bMapGo, p) || Hud.Contains(bMapCar, p) || Hud.Contains(bMapNav, p) || Hud.Contains(bMapNavCancel, p) || Hud.Contains(bMapZoomIn, p) || Hud.Contains(bMapZoomOut, p)) Tap(p);
                else { mapFinger = -1; mapDragLast = mapDragStart = p; }
            } else if (mapFinger == -1 && Input.GetMouseButton(0)) {
                float ppm = Screen.width / mapView;
                mapCentre -= new Vector2((p.x - mapDragLast.x) / ppm, -(p.y - mapDragLast.y) / ppm);
                mapDragLast = p;
            } else if (mapFinger == -1 && Input.GetMouseButtonUp(0)) {
                if (Vector2.Distance(p, mapDragStart) < 24f && !TrySelectLandmark(p)) { mapSel = MapToWorld(p); mapSelOn = true; mapHint = null; }
                mapFinger = -2;
            }
        }
        inGas = inBrake = inLeft = inRight = false;
    }

    // snap to the nearest road segment and put the car there, heading along it, stopped;
    // a timed run is void (free driving from here)
    void TeleportToMapSel() {
        if (!mapSelOn || world == null) return;
        float best = float.MaxValue; Vector2 bp = mapSel; float byaw = yaw;
        foreach (var ri in world.Roads) {
            var pts = ri.pts; if (pts == null || pts.Length < 2) continue;
            for (int i = 0; i + 1 < pts.Length; i++) {
                var a = new Vector2(pts[i].x, pts[i].z); var b = new Vector2(pts[i + 1].x, pts[i + 1].z);
                var e = b - a; float l2 = e.sqrMagnitude; if (l2 < 0.01f) continue;
                float t = Mathf.Clamp01(Vector2.Dot(mapSel - a, e) / l2);
                var q = a + e * t; float d2 = (mapSel - q).sqrMagnitude;
                if (d2 < best) { best = d2; bp = q; byaw = Mathf.Atan2(e.x, e.y); }
            }
        }
        if (best > 400f * 400f) { mapHint = "附近没有路，换个地点"; return; }
        x = bp.x; z = bp.y; yaw = byaw; v = 0; steer = 0; slip = 0; flyAlt = 0; flyRate = 0;
        var hit = world.Query(bp, 1000f, true, 2000f);
        y = (hit.ok ? hit.h : world.OffSurface(bp, 0)) - PeakTrack.RoadLift;
        onStruct = hit.ok && hit.structure; curRoad = hit.ok ? hit.road : -1; curLead = hit.ok ? hit.lead : -1;
        state = State.Free; msg = null; inGarage = false;
        SetMapOpen(false);
        Recentre(true); PlaceCar(0, true);
        world.PreloadSurface(car.position); world.PreloadBuildings(car.position);   // night21 streaming: fill the teleport target at once
        if (tiles.follow != null) tiles.Preload(car.position, tiles.LoadRadius);
        if (photoBld != null && photoBld.follow != null) photoBld.Preload(car.position, 600f);
        if (traffic != null) traffic.Populate();
    }

    void DrawFullMap() {
        Hud.Dim(new Color(0.05f, 0.06f, 0.08f, 1f));
        if (miniMap != null && miniMap.CanDraw)
            miniMap.Draw(Hud.Px(0, 0, Hud.W, Hud.H), mapCentre, 0f, mapView, new Vector2(0.5f, 0.5f), 0f, 1f, Hud.W);
        // the car
        var cp = WorldToMapPt(new Vector2(x, z));
        if (cp.x > -20 && cp.x < Hud.W + 20 && cp.y > -20 && cp.y < Hud.H + 20) {
            Hud.Disc(cp.x, cp.y, 20f, Color.white);
            Hud.Disc(cp.x, cp.y, 16f, Hud.Blue);
            var keep = Hud.BeginRotate(cp.x, cp.y, yaw * Mathf.Rad2Deg);
            Hud.Text(cp.x, cp.y + 4f, "▲", Hud.Num, 10f, Color.white, 0);
            Hud.EndRotate(keep);
        }
        if (navOn) {
            var dp = WorldToMapPt(navDest);
            Hud.Disc(dp.x, dp.y, 22f, Color.white);
            Hud.Disc(dp.x, dp.y, 17f, Hud.Red);
            Hud.Disc(dp.x, dp.y, 7f, Color.white);
        }
        // the 12 paifang/pavilion groups (lan 2026-12-29): gold 牌 markers,
        // pavilion a smaller dot behind; tap one to select its road anchor
        for (int i = 0; i < landmarkGroups.Count; i++) {
            var pp = WorldToMapPt(landmarkGroups[i].paifang);
            if (pp.x < -30 || pp.x > Hud.W + 30 || pp.y < -30 || pp.y > Hud.H + 30) continue;
            var pv = WorldToMapPt(landmarkGroups[i].pavilion);
            Hud.Disc(pv.x, pv.y, 9f, Color.white);
            Hud.Disc(pv.x, pv.y, 6f, Hud.Green);
            Hud.Disc(pp.x, pp.y, 24f, Color.white);
            Hud.Disc(pp.x, pp.y, 19f, Hud.Yellow);
            Hud.Text(pp.x, pp.y + 4.5f, "牌", Hud.Cjk, 11f, new Color(0.25f, 0.16f, 0.02f), 0);
        }
        if (mapSelOn) {
            var sp = WorldToMapPt(mapSel);
            Hud.Disc(sp.x, sp.y, 22f, Color.white);
            Hud.Disc(sp.x, sp.y, 17f, Hud.Red);
            Hud.Disc(sp.x, sp.y, 7f, Color.white);
        }
        float top = Hud.SafeT + 10f;
        Hud.Glass(Hud.W / 2f - 90f, top, 180f, 34f, 17f);
        Hud.Text(Hud.W / 2f, top + 22f, mapHint ?? (navPlanning ? "规划中…" : mapSelOn ? "点导航或传送去这里" : "拖动 · 双指缩放 · 点选地点"), Hud.Cjk, 12f, Hud.Label, 0);
        bMapClose = MapButton(Hud.SafeL + 12f, top, 64f, "关闭", true);
        bMapCar = MapButton(Hud.W - Hud.SafeR - 12f - 76f, top, 76f, "回到车", true);
        // explicit zoom buttons too (pinch direction confused on device)
        float zx = Hud.W - Hud.SafeR - 12f - 44f, zy = top + 56f;
        Hud.Glass(zx, zy, 44f, 44f, 22f, Hud.Kind.Button);
        Hud.Text(zx + 22f, zy + 30f, "+", Hud.Num, 20f, Hud.Label, 0);
        bMapZoomIn = Hud.Px(zx, zy, 44f, 44f);
        Hud.Glass(zx, zy + 52f, 44f, 44f, 22f, Hud.Kind.Button);
        Hud.Text(zx + 22f, zy + 52f + 29f, "-", Hud.Num, 20f, Hud.Label, 0);
        bMapZoomOut = Hud.Px(zx, zy + 52f, 44f, 44f);
        float bw = 140f, by = Hud.H - Hud.SafeB - 64f;
        int nb = navOn ? 3 : 2;
        float bx = Hud.W / 2f - (nb * bw + (nb - 1) * 12f) / 2f;
        bMapNav = MapButton(bx, by, bw, "导航", mapSelOn); bx += bw + 12f;   // re-navigating supersedes a running plan
        bMapGo = MapButton(bx, by, bw, "传送", mapSelOn); bx += bw + 12f;
        bMapNavCancel = navOn ? MapButton(bx, by, bw, "取消导航", true) : new Rect();
    }
    Rect MapButton(float px, float py, float w, string label, bool on) {
        Hud.Glass(px, py, w, 44f, 22f, on ? Hud.Kind.Green : Hud.Kind.Button);
        Hud.Text(px + w / 2f, py + 28f, label, Hud.Cjk, 15f, on ? Hud.Label : Ter, 0);
        return Hud.Px(px, py, w, 44f);
    }

    // ------------------------------------------------------------ taps (toolbar, pause sheet)
    void Tap(Vector2 p) {
        if (building) return;   // the editor reads its own touches
        if (mapOpen) {
            if (Hud.Contains(bMapClose, p)) SetMapOpen(false);
            else if (Hud.Contains(bMapCar, p)) mapCentre = new Vector2(x, z);
            else if (Hud.Contains(bMapNav, p)) StartNav();
            else if (Hud.Contains(bMapNavCancel, p)) { ClearNav(); mapHint = null; }
            else if (Hud.Contains(bMapGo, p)) TeleportToMapSel();
            else if (Hud.Contains(bMapZoomIn, p)) mapView = Mathf.Clamp(mapView * 0.6f, 250f, 11000f);
            else if (Hud.Contains(bMapZoomOut, p)) mapView = Mathf.Clamp(mapView * 1.67f, 250f, 11000f);
            return;
        }
        if (paused) {
            if (Hud.Contains(bBuild, p)) EnterEditor();
            else if (Hud.Contains(bResume, p) || !Hud.Contains(bSheet, p)) SetPaused(false);
            else if (Hud.Contains(bExit, p)) { SetPaused(false); GameMenu.BackToMenu(); }
            else if (Hud.Contains(bMusicToggle, p)) SystemMusic.Toggle();   // system music (Spotify in-game when installed), stay in pause sheet
            else if (Hud.Contains(bMusicNext, p)) SystemMusic.Next();   // next track, no app jump
            else if (Hud.Contains(bSound, p)) CarAudio.Muted = !CarAudio.Muted;
            else if (Hud.Contains(bDrift, p)) LowSpeedDrift = !LowSpeedDrift;   // low-speed steering+throttle drift
            else if (Hud.Contains(bDusk, p)) { LightMode = (LightMode + 1) % 3; ApplyLighting(); }
            else if (traffic != null && TrafficTap(p)) { }
            else if (Urp.HdrSwitchable && Hud.Contains(bHdr, p)) Urp.HdrWanted = !Urp.HdrWanted;
            else for (int i = 0; i < bSwatch.Length; i++)
                if (Hud.Contains(bSwatch[i], p)) { CarPaint.Index = i; CarPaint.Apply(paintMats); if (car != null) ImportedCar.RefreshPaint(car.transform); break; }
            return;
        }
        if (Hud.Contains(bReset, p)) { ResetRace(8f); Recentre(true); PlaceCar(0, true); tiles.Preload(car.position, 500f); if (traffic != null) traffic.Populate(); }
        else if (Hud.Contains(bView, p)) { view = (view + 1) % 3; PlaceCar(0, true); }
        else if (world != null && Hud.Contains(bJump, p)) JumpNext();
        else if (Hud.Contains(bPause, p)) SetPaused(true);
        else if (navOn && Hud.Contains(bNavCancel, p)) { ClearNav(); autoNavBlocked = true; }
        else if (world != null && Hud.Contains(bMap, p)) SetMapOpen(true);
    }

    // ------------------------------------------------------------ drawing
    void OnGUI() {
        if (AutoShot.NoGui) return;
        if (Event.current.type != EventType.Repaint) return;   // taps are read in Update (ReadInput)
        UiFont.Apply();
        Hud.Begin();
        if (!ready) LoadingScreen();
        else if (building) { try { DrawEditor(); } finally { Hud.TextShadow = 0f; } }
        else if (hud) { try { DrawHud(); } finally { Hud.TextShadow = 0f; } }
    }

    void DrawHud() {
        AutoShot.phase = "gui";
        float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
        float eL = Hud.SafeL + 12f, eR = Hud.W - Hud.SafeR - 12f, top = Hud.SafeT + 8f, bottom = Hud.H - Hud.SafeB - 10f;

        if (diag1 == null || Time.unscaledTime >= diagNext) {   // the diagnostics change 4 times a second
            diagNext = Time.unscaledTime + 0.25f;
            diag1 = $"{fps:0} fps{Urp.QualityTag}"; diag2 = Urp.DiagLine;
            tilesLine = tiles != null && tiles.Pending > 30 ? $"加载实景 {tiles.Loaded}/{tiles.Total}" : null;
            diagW = Mathf.Max(Hud.Width(diag1, Hud.Cjk, 9f, false), Hud.Width(diag2, Hud.Cjk, 9f, false));
            if (tilesLine != null) diagW = Mathf.Max(diagW, Hud.Width(tilesLine, Hud.Cjk, 9f, false));
        }

        if (mapOpen) { DrawFullMap(); return; }
        Hud.TextShadow = TextShadow;
        RaceCard(eL, top);
        SpeedCard(eR - SpeedW, top);
        float islandBottom = Island(top, eL + CardW + Gap, eR - SpeedW - Gap, dt);
        Diagnostics(islandBottom + 5f);
        Toolbar(eR, top + CardH + Gap);
        MapPanel(eL, top + CardH + Gap);
        NavChip(eL, top + CardH + Gap + MapH + 6f);
        Controls(eL, eR, bottom, dt);
        Hud.Text(Hud.W / 2f, bottom + 8f, Credits, Hud.Cjk, 7f, Hud.Alpha(Color.white, 0.6f), 0);
        Hud.TextShadow = 0f;                                    // the sheet is dense glass
        Sheet(dt);
    }

    // time and checkpoints, the route progress, the best time and the distance
    void RaceCard(float px, float py) {
        Hud.Glass(px, py, CardW, CardH, CardR);
        float l = px + 12f, r = px + CardW - 12f;
        bool running = state == State.Run, done = state == State.Done;
        var tc = running ? Hud.Label : done ? Hud.Green : Ter;
        Hud.Text(l, py + 31f, map.FreeDrive ? "自由驾驶" : state == State.Ready ? "0:00.00" : Fmt(raceTime), map.FreeDrive ? Hud.Cjk : Hud.Num, map.FreeDrive ? 20f : 26f, tc);
        int ck = cp * 100 + checkpoints.Length;
        if (ck != cpKey) { cpKey = ck; cpText = $"{cp}/{checkpoints.Length}"; }
        if (!map.FreeDrive) { Hud.Text(r, py + 14f, "检查点", Hud.Cjk, 8.5f, Sec, 1); Hud.Text(r, py + 31f, cpText, Hud.Num, 15f, Hud.Cyan, 1); }
        float bw = CardW - 24f, f = Mathf.Clamp01(s / Mathf.Max(1f, track.Length));
        Hud.Capsule(l, py + 38f, bw, 3f, Hud.Alpha(Color.white, 0.18f));
        if (f > 0.005f) Hud.Capsule(l, py + 38f, Mathf.Max(3f, bw * f), 3f, Hud.Cyan);
        if (map.FreeDrive) Hud.Text(l, py + 56f, "深港全程 · 初始导航", Hud.Cjk, 10.5f, Ter);
        else if (state == State.Free) Hud.Text(l, py + 56f, "自由驾驶", Hud.Cjk, 10.5f, Ter);
        else {
            if (best != bestFor) { bestFor = best; bestText = best > 0 ? "最佳 " + Fmt(best) : "最佳 —"; }
            Hud.Text(l, py + 56f, bestText, Hud.Cjk, 10.5f, best > 0 ? Hud.Yellow : Ter);
        }
        int dk = Mathf.RoundToInt(s / 100f);
        if (dk != distKey) { distKey = dk; distText = $"{s / 1000f:0.0}/{track.Length / 1000f:0.0} km"; }
        Hud.Text(r, py + 56f, distText, Hud.Num, 10.5f, Sec, 1);
    }

    // the speed and the power bar (share of the motors' full power: traction-limited below
    // ~195 km/h, then constant)
    void SpeedCard(float px, float py) {
        Hud.Glass(px, py, SpeedW, CardH, CardR);
        float r = px + SpeedW - 12f;
        int kmh = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(v) * 3.6f), 0, speedText.Length - 1);
        var st = speedText[kmh] ?? (speedText[kmh] = kmh.ToString());
        float uw = Hud.Width("km/h", Hud.Num, 11f);
        Hud.Text(r, py + 40f, "km/h", Hud.Num, 11f, Sec, 1);
        Hud.Text(r - uw - 4f, py + 40f, st, Hud.Num, 38f, Hud.Label, 1);
        float av = Mathf.Abs(v);
        // generic V12: gear + revs (same gearbox model as the synthesised engine sound)
        float rpm = CarAudio.ComputeRpm(av * 3.6f, inGas && !paused ? 1f : 0f, out int gear);
        int rpmKey = gear * 100 + Mathf.RoundToInt(rpm / 100f);
        if (rpmKey != rpmTextKey) { rpmTextKey = rpmKey; rpmText = $"V12 {gear}档 {rpm / 1000f:0.0}k"; }
        Hud.Text(px + 12f, py + 18f, rpmText, Hud.Cjk, 11f,
                 rpm > CarAudio.RedlineRpm - 600f ? Hud.Yellow : Sec, -1);
        float target = inGas && !paused ? Mathf.Clamp01(Propulsion(av, VMax) * av / 650f) : 0f;
        power = Mathf.Lerp(power, target, 1f - Mathf.Exp(-Mathf.Min(0.1f, Time.unscaledDeltaTime) * 8f));
        Hud.Segments(px + 12f, py + 50f, SpeedW - 24f, 5f, 20, power);
    }

    enum Tone { Plain, Event, Warn, Good }
    static Tone ToneOf(string m) =>
        m.StartsWith("检查点") ? Tone.Event : m.StartsWith("逆行") ? Tone.Warn : (m.Contains("完赛") || m.Contains("到达山顶")) ? Tone.Good : Tone.Plain;

    // road names come as "深圳灣公路大橋 Shenzhen Bay Bridge": Chinese, then the English name
    void SplitRoad(string n) {
        if (n == roadFor) return;
        roadFor = n; roadMain = n; roadLatin = null;
        if (string.IsNullOrEmpty(n)) return;
        for (int i = 1; i + 1 < n.Length; i++)
            if (n[i] == ' ' && n[i - 1] > 0x7f && n[i + 1] < 0x80 && char.IsLetter(n[i + 1])) { roadMain = n.Substring(0, i); roadLatin = n.Substring(i + 1); break; }
    }

    // the island at the top centre; returns its bottom edge (points)
    float Island(float top, float minX, float maxX, float dt) {
        float maxW = Mathf.Max(180f, maxX - minX);
        string m = msg;
        string l1 = null, l2 = null; Tone tone = Tone.Plain;
        float wt, ht;
        bool arrow = world != null, off = world != null && routeOff >= 25f;
        string main = null, latin = null; Color mainCol = Hud.Label;
        if (!string.IsNullOrEmpty(m)) {
            if (!ReferenceEquals(m, msgFor)) {        // a new message: split it once
                msgFor = m;
                int nl = m.IndexOf('\n');
                msgL1 = nl >= 0 ? m.Substring(0, nl) : m; msgL2 = nl >= 0 ? m.Substring(nl + 1) : null;
                msgTone = ToneOf(m);
                // (messages carry times, so their widths are not cached)
                msgW1 = Hud.Width(msgL1, Hud.Cjk, 14f, false); msgW2 = msgL2 != null ? Hud.Width(msgL2, Hud.Cjk, 11.5f, false) : 0f;
            }
            l1 = msgL1; l2 = msgL2; tone = msgTone;
            wt = Mathf.Max(msgW1, msgW2) + 32f + (tone != Tone.Plain ? 14f : 0f);
            ht = l2 != null ? 50f : 34f;
        } else {
            if (off) {
                int ok = Mathf.RoundToInt(routeOff);
                if (ok != offKey) { offKey = ok; offText = $"离开路线 {ok} m"; }
                main = offText; latin = null; mainCol = Hud.Orange;
            }
            else if (world != null) {
                SplitRoad(RoadNameAt(s));
                main = string.IsNullOrEmpty(roadMain) ? map.HudLabel : roadMain; latin = roadLatin;
            } else main = map.Title;
            float w = (arrow ? 34f : 14f) + Hud.Width(main, Hud.Cjk, 13f, !off) + 13f;
            float wl = latin != null ? Hud.Width(latin, Hud.Num, 10.5f) + 6f : 0f;
            if (off) wl = Hud.Width("跟着箭头回到路线", Hud.Cjk, 10.5f) + 6f;
            if (w + wl > maxW) { latin = null; wl = 0f; }
            wt = w + wl; ht = 30f;
        }
        wt = Mathf.Min(wt, maxW);
        if (islandW <= 0f) { islandW = wt; islandH = ht; }
        float k = 1f - Mathf.Exp(-dt * 14f);
        islandW += (wt - islandW) * k; islandH += (ht - islandH) * k;
        float ix = Hud.W / 2f - islandW / 2f;
        Hud.Glass(ix, top, islandW, islandH, 15f);
        float settle = Mathf.Clamp01(1f - Mathf.Abs(wt - islandW) / 30f - Mathf.Abs(ht - islandH) / 12f);
        if (settle <= 0.05f) return top + islandH;
        var fade = new Color(1, 1, 1, settle);
        if (l1 != null) {
            float cx = Hud.W / 2f, y1 = top + (l2 != null ? 22f : 22f);
            Color dot = tone == Tone.Event ? Hud.Yellow : tone == Tone.Warn ? Hud.Red : Hud.Green;
            float x1 = cx - msgW1 / 2f + (tone != Tone.Plain ? 7f : 0f);
            if (tone != Tone.Plain) Hud.Disc(x1 - 11f, y1 - 5f, 7f, dot * fade);
            Hud.Text(x1, y1, l1, Hud.Cjk, 14f, (tone == Tone.Warn ? Hud.Red : tone == Tone.Event ? Hud.Yellow : Hud.Label) * fade);
            if (l2 != null) Hud.Text(cx, top + 40f, l2, Hud.Cjk, 11.5f, Sec * fade, 0);
            return top + islandH;
        }
        float tx = ix + 12f;
        if (arrow) {                                   // the route ~150 m ahead (or back to it when off it)
            Hud.Disc(ix + 15f, top + 15f, 22f, Hud.Alpha(off ? Hud.Orange : Hud.Cyan, 0.24f * settle));
            int kk = routeOff < 25f ? Mathf.Min(track.Count - 1, idx + 75) : routeNearest;
            var to = new Vector2(track.P[kk].x - x, track.P[kk].z - z);
            float rel = to.sqrMagnitude < 4f ? 0f : Mathf.DeltaAngle(0f, (Mathf.Atan2(to.x, to.y) - yaw) * Mathf.Rad2Deg);
            var keep = Hud.BeginRotate(ix + 15f, top + 15f, rel);
            Hud.Text(ix + 15f, top + 19f, "▲", Hud.Num, 11f, (off ? Hud.Orange : Hud.Cyan) * fade, 0);
            Hud.EndRotate(keep);
            tx = ix + 34f;
        }
        Hud.Text(tx, top + 19.5f, main, Hud.Cjk, 13f, mainCol * fade);
        float mw = Hud.Width(main, Hud.Cjk, 13f, !off);
        if (off) Hud.Text(tx + mw + 6f, top + 19f, "跟着箭头回到路线", Hud.Cjk, 10.5f, Sec * fade);
        else if (latin != null) Hud.Text(tx + mw + 6f, top + 19f, latin, Hud.Num, 10.5f, Sec * fade);
        return top + islandH;
    }

    // frame rate and the frame-rate guard (two lines; a third while photomesh tiles load)
    void Diagnostics(float y) {
        int lines = tilesLine != null ? 3 : 2;
        float w = diagW + 16f, h = 6f + lines * 11f;
        Hud.Glass(Hud.W / 2f - w / 2f, y, w, h, 9f, Hud.Kind.Chip);
        Hud.Text(Hud.W / 2f, y + 13.5f, diag1, Hud.Cjk, 9f, Sec, 0);
        Hud.Text(Hud.W / 2f, y + 24.5f, diag2, Hud.Cjk, 9f, Sec, 0);
        if (tilesLine != null) Hud.Text(Hud.W / 2f, y + 35.5f, tilesLine, Hud.Cjk, 9f, Hud.Yellow, 0);
    }

    // restart, view, next section (the corridor), pause; as wide as the speed panel above it
    void Toolbar(float right, float y) {
        const float h = BarH, icon = 34f;
        float wView = Hud.Width("视角", Hud.Cjk, 12f) + 20f;
        float total = icon + wView + (world != null ? icon : 0f) + icon, x = right - total;
        Hud.Glass(x, y, total, h, h / 2f);
        float cx = x, by = y + 20.5f;
        bReset = Hud.Px(cx, y, icon, h);
        Hud.Text(cx + icon / 2f, by + 0.5f, "↻", Hud.Num, 14f, Hud.Label, 0);
        cx += icon; Hud.Round(cx - 0.5f, y + 9f, 1f, 14f, 0.5f, Hud.Separator);
        bView = Hud.Px(cx, y, wView, h);
        Hud.Text(cx + wView / 2f, by, "视角", Hud.Cjk, 12f, Hud.Label, 0);
        cx += wView; Hud.Round(cx - 0.5f, y + 9f, 1f, 14f, 0.5f, Hud.Separator);
        if (world != null) {
            bJump = Hud.Px(cx, y, icon, h);
            Hud.Text(cx + icon / 2f, by + 0.5f, "⇥", Hud.Num, 14f, Hud.Label, 0);
            cx += icon; Hud.Round(cx - 0.5f, y + 9f, 1f, 14f, 0.5f, Hud.Separator);
        } else bJump = new Rect();
        bPause = Hud.Px(cx, y, icon, h);
        float px0 = cx + icon / 2f - 5.5f;
        if (Hud.TextShadow > 0f) {                             // the pause bars get the text's shadow
            var shade = Hud.Alpha(Color.black, Hud.TextShadow);
            Hud.Round(px0, y + 10f + Hud.ShadowDy, 4f, 12f, 2f, shade);
            Hud.Round(px0 + 7f, y + 10f + Hud.ShadowDy, 4f, 12f, 2f, shade);
        }
        Hud.Round(px0, y + 10f, 4f, 12f, 2f, Hud.Label);
        Hud.Round(px0 + 7f, y + 10f, 4f, 12f, 2f, Hud.Label);
    }

    // the minimap panel at (px, py) points; the car at 38 % up from the bottom, heading up
    void MapPanel(float px, float py) {
        const float w = CardW, h = MapH, r = CardR;
        bMap = Hud.Px(px, py, w, h);
        Hud.Glass(px, py, w, h, r);                                 // shadow and glass under the map
        var pivot = new Vector2(0.5f, 0.38f);
        float viewM = MapViewM;
        if (miniMap != null && miniMap.CanDraw) miniMap.Draw(Hud.Px(px, py, w, h), new Vector2(x, z), yaw, viewM, pivot, r * Hud.S, 0.97f, w);
        Hud.Glass(px, py, w, h, r, Hud.Kind.Rim);
        // the next checkpoint (or the finish), when it is on the map
        float atS = cp < checkpoints.Length ? checkpoints[cp] : finishS;
        var cpp = track.P[track.IndexAt(atS)];
        float dx = cpp.x - x, dz = cpp.z - z, c = Mathf.Cos(yaw), sn = Mathf.Sin(yaw);
        float lx = dx * c - dz * sn, ly = dx * sn + dz * c, ppm = w / viewM;
        float mx = px + w * pivot.x + lx * ppm, my = py + h * (1f - pivot.y) - ly * ppm;
        if (mx > px + 7f && mx < px + w - 7f && my > py + 7f && my < py + h - 7f) {
            Hud.Disc(mx, my, 10f, Color.white);
            Hud.Disc(mx, my, 6.5f, cp < checkpoints.Length ? Hud.Yellow : Hud.Red);
        }
        // the navigation destination, when it is on the map
        if (navOn) {
            float ndx = navDest.x - x, ndz = navDest.y - z;
            float nlx = ndx * c - ndz * sn, nly = ndx * sn + ndz * c;
            float nmx = px + w * pivot.x + nlx * ppm, nmy = py + h * (1f - pivot.y) - nly * ppm;
            if (nmx > px + 7f && nmx < px + w - 7f && nmy > py + 7f && nmy < py + h - 7f) {
                Hud.Disc(nmx, nmy, 11f, Color.white);
                Hud.Disc(nmx, nmy, 7.5f, Hud.Red);
            }
        }
        // the car
        float pcx = px + w * pivot.x, pcy = py + h * (1f - pivot.y);
        Hud.Disc(pcx, pcy, 17f, Color.white);
        Hud.Disc(pcx, pcy, 13.5f, Hud.Blue);
        Hud.Text(pcx, pcy + 3.5f, "▲", Hud.Num, 8.5f, Color.white, 0);
        // where: Shenzhen or Hong Kong
        string where = world == null || !CorridorWorld.InShenzhen(new Vector3(x, 0f, z)) ? "香港" : "深圳";
        float ww = Hud.Width(where, Hud.Cjk, 10f) + 24f;
        Hud.Glass(px + 7f, py + 7f, ww, 19f, 9.5f, Hud.Kind.Chip);
        Hud.Disc(px + 16f, py + 16.5f, 5.5f, Hud.Red);
        Hud.Text(px + 22f, py + 20.5f, where, Hud.Cjk, 10f, Hud.Label);
        // compass: N turns with the map
        float ccx = px + w - 16.5f, ccy = py + 16.5f;
        Hud.Glass(ccx - 9.5f, ccy - 9.5f, 19f, 19f, 9.5f, Hud.Kind.Chip);
        var keep = Hud.BeginRotate(ccx, ccy, -yaw * Mathf.Rad2Deg);
        Hud.Text(ccx, ccy + 3.5f, "N", Hud.Num, 10f, Hud.Red, 0);
        Hud.EndRotate(keep);
    }

    // navigation state under the minimap; tap it to cancel
    void NavChip(float px, float py) {
        if (!navOn && !navPlanning) { bNavCancel = new Rect(); return; }
        int key = navPlanning ? -2 : Mathf.RoundToInt(navRemain / 100f);
        if (key != navTextKey) {
            navTextKey = key;
            navText = key == -2 ? (navOn ? "重新规划中…" : "规划中…") : navRemain >= 1000f ? $"导航 剩余 {navRemain / 1000f:0.0} km" : $"导航 剩余 {navRemain:0} m";
        }
        Hud.Glass(px, py, CardW, 24f, 12f, Hud.Kind.Chip);
        Hud.Disc(px + 14f, py + 12f, 7f, Hud.Red);
        Hud.Text(px + 24f, py + 16.5f, navText, Hud.Cjk, 11f, Hud.Label);
        Hud.Text(px + CardW - 10f, py + 16.5f, "取消", Hud.Cjk, 11f, Sec, 1);
        bNavCancel = Hud.Px(px, py, CardW, 24f);
    }

    void Controls(float eL, float eR, float bottom, float dt) {
        float k = 1f - Mathf.Exp(-dt * 18f);
        pressL += ((inLeft ? 1f : 0f) - pressL) * k; pressR += ((inRight ? 1f : 0f) - pressR) * k;
        pressB += ((inBrake ? 1f : 0f) - pressB) * k; pressG += ((inGas ? 1f : 0f) - pressG) * k;
        const float d = 70f, dg = 80f, gap = 12f, grow = 5f;
        if (!pressedLooks || preparedFor != Hud.S) {                // before the first press, not during it
            pressedLooks = true; preparedFor = Hud.S;
            Hud.Prepare(d, d, d / 2f, Hud.Kind.ButtonOn); Hud.Prepare(dg, dg, dg / 2f, Hud.Kind.GreenOn); Hud.Prepare(d, d, d / 2f, Hud.Kind.RedOn);
        }
        bLeft = Round(eL, bottom - d, d, pressL, inLeft ? Hud.Kind.ButtonOn : Hud.Kind.Button, "◀", Hud.Num, 22f, grow);
        bRight = Round(eL + d + gap, bottom - d, d, pressR, inRight ? Hud.Kind.ButtonOn : Hud.Kind.Button, "▶", Hud.Num, 22f, grow);
        bGas = Round(eR - dg, bottom - dg, dg, pressG, inGas ? Hud.Kind.GreenOn : Hud.Kind.Green, "油门", Hud.Cjk, 16f, grow);
        bBrake = Round(eR - dg - gap - d, bottom - d, d, pressB, inBrake ? Hud.Kind.RedOn : Hud.Kind.Red, "刹车", Hud.Cjk, 15f, grow);
    }

    // a round glass button that swells a little while pressed (scaled as drawn, so no new glass
    // texture per size); returns its touch area (pixels), a little larger than the button
    Rect Round(float x, float y, float d, float press, Hud.Kind kind, string label, Font f, float pt, float grow) {
        var keep = Hud.BeginScale(x + d / 2f, y + d / 2f, 1f + 0.06f * (press > 0.01f ? press : 0f));
        Hud.Glass(x, y, d, d, d / 2f, kind);
        Hud.Text(x + d / 2f, y + d / 2f + (f == Hud.Num ? 0.36f : 0.385f) * pt, label, f, pt, Hud.Label, 0);
        Hud.EndScale(keep);
        return Hud.Px(x - grow, y - grow, d + 2f * grow, d + 2f * grow);
    }

    // ------------------------------------------------------------ pause sheet
    void Sheet(float dt) {
        sheetT = Mathf.MoveTowards(sheetT, paused ? 1f : 0f, dt * 6f);
        if (sheetT <= 0f) { bSheet = new Rect(); return; }
        float e = 1f - (1f - sheetT) * (1f - sheetT);
        Hud.Dim(new Color(0f, 0f, 0f, 0.45f * e));
        bool hdrRow = Urp.HdrAvailable, trafficRow = traffic != null;
        int rows = 4 + (trafficRow ? 1 : 0) + (hdrRow ? 1 : 0);   // sound + system music + drift rows always
        const float w = 340f;
        // with every row shown the sheet must still fit the 390 pt canvas:
        // compact spacing then, roomy spacing otherwise
        bool compact = rows >= 5;   // roomy spacing at 5+ rows is taller than the canvas
        float titleH = compact ? 40f : 48f, rowH = compact ? 36f : 44f, sd = compact ? 24f : 26f;
        float colorH = compact ? 22f : 29f, swGap = compact ? 8f : 12f;
        float btnGap = compact ? 12f : 18f, btnH = compact ? 40f : 44f, margin = compact ? 10f : 16f;
        float h = titleH + rows * rowH + colorH + swGap + sd + btnGap + btnH + margin;
        float x = Hud.W / 2f - w / 2f, y = Hud.H / 2f - h / 2f + (1f - e) * 24f;
        bSheet = Hud.Px(x, y, w, h);
        Hud.Glass(x, y, w, h, 26f, Hud.Kind.Sheet);
        Hud.Text(Hud.W / 2f, y + titleH - 17f, "已暂停", Hud.Cjk, 17f, Hud.Label, 0);
        // toggles in a grouped list
        float gx = x + 16f, gy = y + titleH, gw = w - 32f;
        Hud.Round(gx, gy, gw, rows * rowH, 12f, Hud.Alpha(Color.white, 0.08f));
        float ry = gy;
        bSound = SwitchRow(gx, ry, gw, rowH, "声音", !CarAudio.Muted, true); ry += rowH;
        Hud.Round(gx + 16f, ry - 0.5f, gw - 16f, 1f, 0.5f, Hud.Separator);
        MusicRow(gx, ry, gw, rowH, "系统音乐", out bMusicToggle, out bMusicNext); ry += rowH;
        Hud.Round(gx + 16f, ry - 0.5f, gw - 16f, 1f, 0.5f, Hud.Separator);
        bDrift = SwitchRow(gx, ry, gw, rowH, "低速甩尾", LowSpeedDrift, true); ry += rowH;
        Hud.Round(gx + 16f, ry - 0.5f, gw - 16f, 1f, 0.5f, Hud.Separator);
        bDusk = CycleRow(gx, ry, gw, rowH, "时段", LightModeName); ry += rowH;
        if (trafficRow) { Hud.Round(gx + 16f, ry - 0.5f, gw - 16f, 1f, 0.5f, Hud.Separator); TrafficRow(gx, ry, gw, rowH); ry += rowH; }
        if (hdrRow) {
            Hud.Round(gx + 16f, ry - 0.5f, gw - 16f, 1f, 0.5f, Hud.Separator);
            bool sw = Urp.HdrSwitchable;
            bHdr = SwitchRow(gx, ry, gw, rowH, "HDR 显示", sw ? Urp.HdrWanted : Urp.HdrActive, sw); ry += rowH;
        } else bHdr = new Rect();
        // body colour
        float py = ry + colorH;
        float lw = Hud.Width("车身颜色", Hud.Cjk, 13f);
        Hud.Text(gx + 4f, py, "车身颜色", Hud.Cjk, 13f, Hud.Secondary);
        Hud.Text(gx + 4f + lw + 6f, py, CarPaint.DisplayName, Hud.Cjk, 13f, Hud.Label);
        int n = CarPaint.Colors.Length;
        float sgap = (gw - n * sd) / Mathf.Max(1, n - 1), sy = py + swGap;
        for (int i = 0; i < n; i++) {
            float sx = gx + i * (sd + sgap);
            if (i == CarPaint.Index) Hud.Disc(sx + sd / 2f, sy + sd / 2f, sd + 6f, Hud.Label);
            Hud.Disc(sx + sd / 2f, sy + sd / 2f, sd + (i == CarPaint.Index ? 1f : 0f), i == CarPaint.Index ? new Color(0.12f, 0.12f, 0.14f) : Hud.Alpha(Color.white, 0.25f));
            Hud.Disc(sx + sd / 2f, sy + sd / 2f, sd - 3f, CarPaint.Colors[i]);
            bSwatch[i] = Hud.Px(sx - sgap / 2f, sy - 4f, sd + sgap, sd + 8f);
        }
        // leave / city editor / resume (one row: the sheet is already tall)
        float by = sy + sd + btnGap, bw = (gw - 24f) / 3f, bty = by + btnH / 2f + 5.5f;
        Hud.Capsule(gx, by, bw, btnH, Hud.Alpha(Color.white, 0.1f));
        Hud.Text(gx + bw / 2f, bty, "返回地图", Hud.Cjk, 14f, Hud.Red, 0);
        bExit = Hud.Px(gx, by, bw, btnH);
        Hud.Capsule(gx + bw + 12f, by, bw, btnH, Hud.Alpha(Hud.Green, 0.85f));
        Hud.Text(gx + bw + 12f + bw / 2f, bty, "建造城市", Hud.Cjk, 14f, Hud.Label, 0);
        bBuild = Hud.Px(gx + bw + 12f, by, bw, btnH);
        Hud.Capsule(gx + 2f * (bw + 12f), by, bw, btnH, Hud.Blue);
        Hud.Text(gx + 2f * (bw + 12f) + bw / 2f, bty, "继续", Hud.Cjk, 15f, Hud.Label, 0);
        bResume = Hud.Px(gx + 2f * (bw + 12f), by, bw, btnH);
    }

    // the one system-music row (Spotify in-game when installed, Apple
    // Music queue otherwise): play/pause + next without leaving the sheet
    void MusicRow(float x, float y, float w, float h, string label, out Rect toggle, out Rect next) {
        bool narrow = label.Length > 4;
        Hud.Text(x + 16f, y + h / 2f + 5.5f, label, Hud.Cjk, narrow ? 13f : 15f, Hud.Label);
        // Spotify not connected: one explicit button, so play/next never jump away by surprise
        if (SystemMusic.NeedsConnect) {
            float cw = 130f, cx = x + w - 16f - cw;
            Hud.Capsule(cx, y + (h - 32f) / 2f, cw, 32f, Hud.Alpha(Color.white, 0.14f));
            Hud.Text(cx + cw / 2f, y + h / 2f + 5.5f, "连接 Spotify", Hud.Cjk, 14f, Hud.Label, 0);
            toggle = Hud.Px(cx, y, cw, h); next = new Rect();
            return;
        }
        float bw = narrow ? 76f : 92f, bx = x + w - 16f - bw;
        Hud.Capsule(bx, y + (h - 32f) / 2f, bw, 32f, Hud.Alpha(Color.white, 0.14f));
        Hud.Text(bx + bw / 2f, y + h / 2f + 5.5f, "下一首", Hud.Cjk, 14f, Hud.Label, 0);
        next = Hud.Px(bx, y, bw, h);
        float tw = narrow ? 84f : 104f, tx = bx - 10f - tw;
        Hud.Capsule(tx, y + (h - 32f) / 2f, tw, 32f, Hud.Alpha(Color.white, 0.14f));
        Hud.Text(tx + tw / 2f, y + h / 2f + 5.5f, "播放/暂停", Hud.Cjk, 14f, Hud.Label, 0);
        toggle = Hud.Px(tx, y, tw, h);
    }

    // 车流密度: 关 / 低 / 中 / 高 (高 = 深圳晚高峰) as a segmented control
    void TrafficRow(float x, float y, float w, float h) {
        Hud.Text(x + 16f, y + h / 2f + 5.5f, "车流", Hud.Cjk, 15f, Hud.Label);
        string[] names = { "关", "低", "中", "高" };
        int sel = Traffic.On ? Traffic.Density + 1 : 0;
        float sw = 44f, sx = x + w - 16f - names.Length * sw, sy = y + (h - 30f) / 2f;
        Hud.Round(sx, sy, names.Length * sw, 30f, 9f, Hud.Alpha(Color.white, 0.10f));
        for (int i = 0; i < names.Length; i++) {
            if (i == sel) Hud.Round(sx + i * sw + 2f, sy + 2f, sw - 4f, 26f, 7f, Hud.Alpha(Color.white, 0.92f));
            Hud.Text(sx + i * sw + sw / 2f, sy + 20f, names[i], Hud.Cjk, 13f,
                     i == sel ? new Color(0.08f, 0.09f, 0.11f) : Hud.Secondary, 0);
            bTraffic[i] = Hud.Px(sx + i * sw, sy - 4f, sw, 38f);
        }
    }

    bool TrafficTap(Vector2 p) {
        for (int i = 0; i < bTraffic.Length; i++) {
            if (!Hud.Contains(bTraffic[i], p)) continue;
            if (i == 0) { Traffic.On = false; traffic.SetVisible(false); }
            else {
                Traffic.On = true; Traffic.Density = i - 1;
                traffic.SetVisible(true); traffic.Populate();   // refill at the new density at once
            }
            return true;
        }
        return false;
    }

    // a list row whose value cycles on tap (time of day: 白天/黄昏/晚间)
    Rect CycleRow(float x, float y, float w, float h, string label, string value) {
        Hud.Text(x + 16f, y + h / 2f + 5.5f, label, Hud.Cjk, 15f, Hud.Label);
        Hud.Capsule(x + w - 16f - 76f, y + (h - 32f) / 2f, 76f, 32f, Hud.Alpha(Color.white, 0.14f));
        Hud.Text(x + w - 16f - 38f, y + h / 2f + 5.5f, value, Hud.Cjk, 14f, Hud.Label, 0);
        return Hud.Px(x, y, w, h);
    }

    // a list row with a label and an iOS-style switch (or, if it cannot change here, the state as text)
    Rect SwitchRow(float x, float y, float w, float h, string label, bool on, bool canChange) {
        Hud.Text(x + 16f, y + h / 2f + 5.5f, label, Hud.Cjk, 15f, Hud.Label);
        if (canChange) Hud.Switch(x + w - 16f - 51f, y + (h - 31f) / 2f, on);
        else Hud.Text(x + w - 16f, y + h / 2f + 5f, on ? "开" : "关", Hud.Cjk, 15f, Hud.Secondary, 1);
        return Hud.Px(x, y, w, h);
    }

    // ------------------------------------------------------------ loading screen
    void LoadingScreen() {
        Hud.Dim(new Color(0.02f, 0.025f, 0.035f, 1f));   // night20: opaque - the half-built scene (trees popping in at 22/24) flickered through the 0.8 dim
        float cx = Hud.W / 2f, y = Hud.H * 0.44f;
        Hud.Text(cx, y, map.Title, Hud.Cjk, 22f, Hud.Label, 0);
        float f = Mathf.Clamp01(Mathf.Min(loadingIndex, loadingTotal) / (float)Mathf.Max(1, loadingTotal));
        Hud.Capsule(cx - 130f, y + 18f, 260f, 5f, Hud.Alpha(Color.white, 0.16f));
        if (f > 0f) Hud.Capsule(cx - 130f, y + 18f, Mathf.Max(5f, 260f * f), 5f, Hud.Blue);
        Hud.Text(cx, y + 46f, loadingStep, Hud.Cjk, 13f, Hud.Secondary, 0);
        Hud.Text(cx, y + 64f, $"{Mathf.Min(loadingIndex, loadingTotal)}/{loadingTotal}", Hud.Num, 11f, Hud.Tertiary, 0);
        if (loadError != null) Hud.Text(cx, y + 92f, loadError, Hud.Cjk, 12f, Hud.Red, 0);
    }
}
