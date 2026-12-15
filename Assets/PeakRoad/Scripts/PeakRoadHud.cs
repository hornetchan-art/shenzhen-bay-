using UnityEngine;

// The driving HUD, laid out after the reference racing HUD the user picked and drawn in Apple's
// iOS style (Hud.cs): top left the run (checkpoints, progress, time, best), top right the speed
// with a power bar, top centre an "island" with the road name and the route arrow that grows to
// show messages (checkpoints, wrong way, finish), under it the diagnostics; left the heading-up
// minimap (MiniMap.cs), right a toolbar (restart, view, next section, pause); the steering
// buttons and pedals as round glass buttons; bottom centre the drive mode and the car; a pause
// sheet with sound, traffic, HDR, the body colour and the way back to the map menu.
// Points throughout (Hud.S pixels each); touch areas are kept in pixels for ReadInput and Tap.
public partial class PeakRoadGame {
    // touch areas, pixels (GUI space: origin top left), set while drawing
    Rect bLeft, bRight, bBrake, bGas, bReset, bView, bJump, bPause;
    Rect bSheet, bSound, bTraffic, bHdr, bNative, bExit, bResume;
    readonly Rect[] bSwatch = new Rect[CarPaint.Names.Length];
    bool paused;
    MiniMap miniMap;
    float islandW, islandH, power, pressL, pressR, pressB, pressG, sheetT;
    float diagW;
    string tilesLine;
    static readonly string[] speedText = new string[1001], pctText = new string[101];
    string distText; int distKey = int.MinValue;
    string cpText; int cpKey = -1;
    string carText; int carKey = -1;
    string roadFor, roadMain, roadLatin;
    string msgFor, msgL1, msgL2; Tone msgTone; float msgW1, msgW2;
    string offText; int offKey = -1;
    bool pressedLooks; float preparedFor;

    const float CardW = 190f, CardH = 112f, CardR = 20f, MapH = 124f;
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
        if (on) { inGas = inBrake = inLeft = inRight = false; }
    }

    // the roads (major: expressways, trunk and primary roads) and the route for the minimap
    void BuildMiniMap() {
        try {
            Vector3[][] rs = null; bool[] major = null;
            System.Func<Vector2, bool> sea = null;
            if (world != null) {
                int n = world.Roads.Count;
                rs = new Vector3[n][]; major = new bool[n];
                for (int i = 0; i < n; i++) {
                    var ri = world.Roads[i];
                    rs[i] = ri.pts; major[i] = ri.cls <= 2 || (ri.flags & CorridorWorld.ExpresswayFlag) != 0;
                }
                var w = world;
                sea = p => w.IsWater(p);
            }
            miniMap = new MiniMap(rs, major, track.P, sea);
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
    public Vector2 RouteRightForTest => new Vector2(track.Right[Mathf.Clamp(idx, 0, track.Count - 1)].x, track.Right[Mathf.Clamp(idx, 0, track.Count - 1)].z);
    public float CheckpointS(int k) => checkpoints[Mathf.Clamp(k, 0, checkpoints.Length - 1)];

    // minimap: metres across (zooms out with speed) and how far from the car the view reaches
    float MapViewM => Mathf.Lerp(650f, 1050f, Mathf.Clamp01((Mathf.Abs(v) - 15f) / 55f));
    float MapReachM { get { float w = MapViewM, h = w * MapH / CardW; return Mathf.Sqrt(0.25f * w * w + 0.3844f * h * h) + 40f; } }

    void UpdateMiniMap() {
        if (miniMap != null && hud) miniMap.Update(new Vector2(x, z), yaw, MapReachM);
    }

    // ------------------------------------------------------------ taps (toolbar, pause sheet)
    void Tap(Vector2 p) {
        if (paused) {
            if (Hud.Contains(bResume, p) || !Hud.Contains(bSheet, p)) SetPaused(false);
            else if (Hud.Contains(bExit, p)) { SetPaused(false); GameMenu.BackToMenu(); }
            else if (Hud.Contains(bSound, p)) CarAudio.Muted = !CarAudio.Muted;
            else if (traffic != null && Hud.Contains(bTraffic, p)) { Traffic.On = !Traffic.On; traffic.SetVisible(Traffic.On); }
            else if (Urp.HdrSwitchable && Hud.Contains(bHdr, p)) Urp.HdrWanted = !Urp.HdrWanted;
            else if (NativeHud.Available && Hud.Contains(bNative, p)) NativeHud.Wanted = !NativeHud.Wanted;
            else for (int i = 0; i < bSwatch.Length; i++)
                if (Hud.Contains(bSwatch[i], p)) { CarPaint.Index = i; CarPaint.Apply(paintMats); break; }
            return;
        }
        if (Hud.Contains(bReset, p)) { ResetRace(8f); Recentre(true); PlaceCar(0, true); tiles.Preload(car.position, 500f); if (traffic != null) traffic.Populate(); }
        else if (Hud.Contains(bView, p)) { view = (view + 1) % 3; PlaceCar(0, true); }
        else if (world != null && Hud.Contains(bJump, p)) JumpNext();
        else if (Hud.Contains(bPause, p)) SetPaused(true);
    }

    // ------------------------------------------------------------ drawing
    void OnGUI() {
        if (AutoShot.NoGui) return;
        if (Event.current.type != EventType.Repaint) return;   // taps are read in Update (ReadInput)
        UiFont.Apply();
        Hud.BeginFrame();                                     // iOS views on the phone, IMGUI elsewhere
        if (!ready) LoadingScreen();
        else if (hud) DrawHud();
        Hud.EndFrame();
    }

    void DrawHud() {
        AutoShot.phase = "gui";
        float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
        float eL = Hud.SafeL + 14f, eR = Hud.W - Hud.SafeR - 14f, top = Hud.SafeT + 10f, bottom = Hud.H - Hud.SafeB - 12f;

        if (diag1 == null || Time.unscaledTime >= diagNext) {   // the diagnostics change 4 times a second
            diagNext = Time.unscaledTime + 0.25f;
            diag1 = $"{fps:0} fps{Urp.QualityTag}"; diag2 = Urp.DiagLine;
            tilesLine = tiles != null && tiles.Pending > 30 ? $"加载实景 {tiles.Loaded}/{tiles.Total}" : null;
            diagW = Mathf.Max(Hud.Width(diag1, Hud.Cjk, 10f, false), Hud.Width(diag2, Hud.Cjk, 10f, false));
            if (tilesLine != null) diagW = Mathf.Max(diagW, Hud.Width(tilesLine, Hud.Cjk, 10f, false));
        }

        RaceCard(eL, top);
        SpeedCard(eR - CardW, top);
        float islandBottom = Island(top, eL + CardW + 10f, eR - CardW - 10f, dt);
        Diagnostics(islandBottom + 6f);
        Toolbar(eR, top + CardH + 10f);
        MapPanel(eL, top + CardH + 10f);
        Controls(eL, eR, bottom, dt);
        BottomChips(bottom);
        Hud.Text(Hud.W / 2f, bottom + 10f, Credits, Hud.Cjk, 7.5f, Hud.Alpha(Color.white, 0.5f), 0);
        Sheet(dt);
    }

    void RaceCard(float x, float y) {
        Hud.Glass(x, y, CardW, CardH, CardR);
        float l = x + 16f, r = x + CardW - 16f;
        float lw = Hud.Width("检查点", Hud.Cjk, 12f);
        Hud.Text(l, y + 30f, "检查点", Hud.Cjk, 12f, Hud.Secondary);
        int ck = cp * 100 + checkpoints.Length;
        if (ck != cpKey) { cpKey = ck; cpText = $"{cp}/{checkpoints.Length}"; }
        Hud.Text(l + lw + 6f, y + 31f, cpText, Hud.Num, 20f, Hud.Cyan);
        int dk = Mathf.RoundToInt(s / 100f);
        if (dk != distKey) { distKey = dk; distText = $"{s / 1000f:0.0}/{track.Length / 1000f:0.0} km"; }
        Hud.Text(r, y + 30f, distText, Hud.Num, 12f, Hud.Secondary, 1);
        float bw = CardW - 32f, f = Mathf.Clamp01(s / Mathf.Max(1f, track.Length));
        Hud.Capsule(l, y + 40f, bw, 4f, Hud.Alpha(Color.white, 0.18f));
        if (f > 0.005f) Hud.Capsule(l, y + 40f, Mathf.Max(4f, bw * f), 4f, Hud.Cyan);
        bool running = state == State.Run, done = state == State.Done;
        var tc = running ? Hud.Label : done ? Hud.Green : Hud.Tertiary;
        Hud.Text(l, y + 78f, state == State.Ready ? "0:00.00" : Fmt(raceTime), Hud.Num, 31f, tc);
        float bwid = Hud.Width("最佳", Hud.Cjk, 12f);
        Hud.Text(l, y + 99f, "最佳", Hud.Cjk, 12f, Hud.Secondary);
        Hud.Text(l + bwid + 6f, y + 99f, best > 0 ? Fmt(best) : "—", Hud.Num, 13f, best > 0 ? Hud.Yellow : Hud.Tertiary);
        if (state == State.Free) Hud.Text(r, y + 99f, "自由驾驶 · 不计时", Hud.Cjk, 11f, Hud.Tertiary, 1);
    }

    void SpeedCard(float x, float y) {
        Hud.Glass(x, y, CardW, CardH, CardR);
        float r = x + CardW - 16f;
        int kmh = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(v) * 3.6f), 0, speedText.Length - 1);
        var st = speedText[kmh] ?? (speedText[kmh] = kmh.ToString());
        float uw = Hud.Width("km/h", Hud.Num, 14f);
        Hud.Text(r, y + 58f, "km/h", Hud.Num, 14f, Hud.Secondary, 1);
        Hud.Text(r - uw - 5f, y + 58f, st, Hud.Num, 54f, Hud.Label, 1);
        // power: share of the motors' full power (traction-limited below ~195 km/h, then constant)
        float av = Mathf.Abs(v);
        float target = inGas && !paused ? Mathf.Clamp01(Propulsion(av, VMax) * av / 650f) : 0f;
        power = Mathf.Lerp(power, target, 1f - Mathf.Exp(-Mathf.Min(0.1f, Time.unscaledDeltaTime) * 8f));
        Hud.Segments(x + 16f, y + 70f, CardW - 32f, 7f, 24, power);
        int pc = Mathf.Clamp(Mathf.RoundToInt(power * 100f), 0, 100);
        var ps = pctText[pc] ?? (pctText[pc] = pc + "%");
        float pw = Hud.Width(ps, Hud.Num, 13f);
        Hud.Text(r, y + 98f, ps, Hud.Num, 13f, Hud.Label, 1);
        Hud.Text(r - pw - 5f, y + 98f, inBrake && av > 0.5f ? "制动" : "功率", Hud.Cjk, 12f, inBrake && av > 0.5f ? Hud.Red : Hud.Secondary, 1);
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
        float maxW = Mathf.Max(200f, maxX - minX);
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
                msgW1 = Hud.Width(msgL1, Hud.Cjk, 16f, false); msgW2 = msgL2 != null ? Hud.Width(msgL2, Hud.Cjk, 13f, false) : 0f;
            }
            l1 = msgL1; l2 = msgL2; tone = msgTone;
            wt = Mathf.Max(msgW1, msgW2) + 40f + (tone != Tone.Plain ? 16f : 0f);
            ht = l2 != null ? 60f : 40f;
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
            float w = (arrow ? 40f : 18f) + Hud.Width(main, Hud.Cjk, 15f, !off) + 16f;
            float wl = latin != null ? Hud.Width(latin, Hud.Num, 12f) + 7f : 0f;
            if (off) wl = Hud.Width("跟着箭头回到路线", Hud.Cjk, 12f) + 8f;
            if (w + wl > maxW) { latin = null; if (!off) wl = 0f; }
            wt = w + wl; ht = 36f;
        }
        wt = Mathf.Min(wt, maxW);
        if (islandW <= 0f) { islandW = wt; islandH = ht; }
        float k = 1f - Mathf.Exp(-dt * 14f);
        islandW += (wt - islandW) * k; islandH += (ht - islandH) * k;
        float ix = Hud.W / 2f - islandW / 2f;
        Hud.Glass(ix, top, islandW, islandH, 18f);
        float settle = Mathf.Clamp01(1f - Mathf.Abs(wt - islandW) / 30f - Mathf.Abs(ht - islandH) / 12f);
        if (settle <= 0.05f) return top + islandH;
        var fade = new Color(1, 1, 1, settle);
        if (l1 != null) {
            float cx = Hud.W / 2f, y1 = top + (l2 != null ? 26f : 25.5f);
            Color dot = tone == Tone.Event ? Hud.Yellow : tone == Tone.Warn ? Hud.Red : Hud.Green;
            float x1 = cx - msgW1 / 2f + (tone != Tone.Plain ? 8f : 0f);
            if (tone != Tone.Plain) Hud.Disc(x1 - 12f, y1 - 6f, 8f, dot * fade);
            Hud.Text(x1, y1, l1, Hud.Cjk, 16f, (tone == Tone.Warn ? Hud.Red : tone == Tone.Event ? Hud.Yellow : Hud.Label) * fade);
            if (l2 != null) Hud.Text(cx, top + 47f, l2, Hud.Cjk, 13f, Hud.Secondary * fade, 0);
            return top + islandH;
        }
        float tx = ix + 14f;
        if (arrow) {                                   // the route ~150 m ahead (or back to it when off it)
            Hud.Disc(ix + 18f, top + 18f, 26f, Hud.Alpha(off ? Hud.Orange : Hud.Cyan, 0.24f * settle));
            int kk = routeOff < 25f ? Mathf.Min(track.Count - 1, idx + 75) : routeNearest;
            var to = new Vector2(track.P[kk].x - x, track.P[kk].z - z);
            float rel = to.sqrMagnitude < 4f ? 0f : Mathf.DeltaAngle(0f, (Mathf.Atan2(to.x, to.y) - yaw) * Mathf.Rad2Deg);
            var keep = Hud.BeginRotate(ix + 18f, top + 18f, rel);
            Hud.Text(ix + 18f, top + 22.5f, "▲", Hud.Num, 13f, (off ? Hud.Orange : Hud.Cyan) * fade, 0);
            Hud.EndRotate(keep);
            tx = ix + 40f;
        }
        Hud.Text(tx, top + 23.5f, main, Hud.Cjk, 15f, mainCol * fade);
        float mw = Hud.Width(main, Hud.Cjk, 15f, !off);
        if (off) Hud.Text(tx + mw + 8f, top + 23f, "跟着箭头回到路线", Hud.Cjk, 12f, Hud.Secondary * fade);
        else if (latin != null) Hud.Text(tx + mw + 7f, top + 23f, latin, Hud.Num, 12f, Hud.Secondary * fade);
        return top + islandH;
    }

    void Diagnostics(float y) {
        int lines = tilesLine != null ? 3 : 2;
        float w = diagW + 20f, h = 8f + lines * 12.5f;
        Hud.Glass(Hud.W / 2f - w / 2f, y, w, h, 10f, Hud.Kind.Chip);
        Hud.Text(Hud.W / 2f, y + 16f, diag1, Hud.Cjk, 10f, Hud.Alpha(Hud.Secondary, 1.2f), 0);
        Hud.Text(Hud.W / 2f, y + 28.5f, diag2, Hud.Cjk, 10f, Hud.Alpha(Hud.Secondary, 1.2f), 0);
        if (tilesLine != null) Hud.Text(Hud.W / 2f, y + 41f, tilesLine, Hud.Cjk, 10f, Hud.Yellow, 0);
    }

    static readonly string[] ViewLabels = { "视角 近", "视角 远", "视角 车头" };
    void Toolbar(float right, float y) {
        const float h = 40f, pad = 11f;
        float wReset = pad * 2 + Hud.Width("↻", Hud.Num, 15f) + 5f + Hud.Width("重来", Hud.Cjk, 14f);
        float wView = pad * 2 + Hud.Width("视角 车头", Hud.Cjk, 14f);
        float wJump = world != null ? pad * 2 + Hud.Width("⇥", Hud.Num, 15f) + 5f + Hud.Width("下一段", Hud.Cjk, 14f) : 0f;
        float wPause = 42f;
        float total = wReset + wView + wJump + wPause, x = right - total;
        Hud.Glass(x, y, total, h, h / 2f);
        float cx = x, by = y + 25f;
        // restart
        bReset = Hud.Px(cx, y, wReset, h);
        float ix = cx + pad;
        Hud.Text(ix, by + 0.5f, "↻", Hud.Num, 15f, Hud.Label); ix += Hud.Width("↻", Hud.Num, 15f) + 5f;
        Hud.Text(ix, by, "重来", Hud.Cjk, 14f, Hud.Label);
        cx += wReset; Hud.Round(cx - 0.5f, y + 11f, 1f, 18f, 0.5f, Hud.Separator);
        // view
        bView = Hud.Px(cx, y, wView, h);
        Hud.Text(cx + wView / 2f, by, ViewLabels[view], Hud.Cjk, 14f, Hud.Label, 0);
        cx += wView; Hud.Round(cx - 0.5f, y + 11f, 1f, 18f, 0.5f, Hud.Separator);
        // next section (the corridor)
        if (world != null) {
            bJump = Hud.Px(cx, y, wJump, h);
            ix = cx + pad;
            Hud.Text(ix, by + 0.5f, "⇥", Hud.Num, 15f, Hud.Label); ix += Hud.Width("⇥", Hud.Num, 15f) + 5f;
            Hud.Text(ix, by, "下一段", Hud.Cjk, 14f, Hud.Label);
            cx += wJump; Hud.Round(cx - 0.5f, y + 11f, 1f, 18f, 0.5f, Hud.Separator);
        } else bJump = new Rect();
        // pause: two bars
        bPause = Hud.Px(cx, y, wPause, h);
        float px0 = cx + wPause / 2f - 7f;
        Hud.Round(px0, y + 13f, 4.5f, 14f, 2f, Hud.Label);
        Hud.Round(px0 + 9.5f, y + 13f, 4.5f, 14f, 2f, Hud.Label);
    }

    // the minimap panel at (px, py) points; the car at 38 % up from the bottom, heading up
    void MapPanel(float px, float py) {
        const float w = CardW, h = MapH, r = CardR;
        // shadow and glass under the map (IMGUI); iOS views would sit over Unity's map drawing
        if (!Hud.Native) Hud.Glass(px, py, w, h, r);
        var pivot = new Vector2(0.5f, 0.38f);
        float viewM = MapViewM;
        if (miniMap != null && miniMap.CanDraw) miniMap.Draw(Hud.Px(px, py, w, h), new Vector2(x, z), yaw, viewM, pivot, r * Hud.S, 0.97f);
        Hud.Glass(px, py, w, h, r, Hud.Kind.Rim);
        // the next checkpoint (or the finish), when it is on the map
        float atS = cp < checkpoints.Length ? checkpoints[cp] : finishS;
        var cpp = track.P[track.IndexAt(atS)];
        float dx = cpp.x - x, dz = cpp.z - z, c = Mathf.Cos(yaw), sn = Mathf.Sin(yaw);
        float lx = dx * c - dz * sn, ly = dx * sn + dz * c, ppm = w / viewM;
        float mx = px + w * pivot.x + lx * ppm, my = py + h * (1f - pivot.y) - ly * ppm;
        if (mx > px + 8f && mx < px + w - 8f && my > py + 8f && my < py + h - 8f) {
            Hud.Disc(mx, my, 11f, Color.white);
            Hud.Disc(mx, my, 7.5f, cp < checkpoints.Length ? Hud.Yellow : Hud.Red);
        }
        // the car
        float pcx = px + w * pivot.x, pcy = py + h * (1f - pivot.y);
        Hud.Disc(pcx, pcy + 1f, 22f, Hud.Alpha(Color.black, 0.25f));
        Hud.Disc(pcx, pcy, 20f, Color.white);
        Hud.Disc(pcx, pcy, 16f, Hud.Blue);
        Hud.Text(pcx, pcy + 4f, "▲", Hud.Num, 10f, Color.white, 0);
        // where: Shenzhen or Hong Kong
        string where = world == null || !CorridorWorld.InShenzhen(new Vector3(x, 0f, z)) ? "香港" : "深圳";
        float ww = Hud.Width(where, Hud.Cjk, 11f) + 27f;
        Hud.Glass(px + 8f, py + 8f, ww, 22f, 11f, Hud.Kind.Chip);
        Hud.Disc(px + 18f, py + 19f, 6f, Hud.Red);
        Hud.Text(px + 25f, py + 23f, where, Hud.Cjk, 11f, Hud.Label);
        // compass: N turns with the map
        float ccx = px + w - 19f, ccy = py + 19f;
        Hud.Glass(ccx - 11f, ccy - 11f, 22f, 22f, 11f, Hud.Kind.Chip);
        var keep = Hud.BeginRotate(ccx, ccy, -yaw * Mathf.Rad2Deg);
        Hud.Text(ccx, ccy + 4f, "N", Hud.Num, 11f, Hud.Red, 0);
        Hud.EndRotate(keep);
    }

    void Controls(float eL, float eR, float bottom, float dt) {
        float k = 1f - Mathf.Exp(-dt * 18f);
        pressL += ((inLeft ? 1f : 0f) - pressL) * k; pressR += ((inRight ? 1f : 0f) - pressR) * k;
        pressB += ((inBrake ? 1f : 0f) - pressB) * k; pressG += ((inGas ? 1f : 0f) - pressG) * k;
        const float d = 76f, dg = 88f, gap = 14f, grow = 4f;
        if (!pressedLooks || preparedFor != Hud.S) {                // before the first press, not during it
            pressedLooks = true; preparedFor = Hud.S;
            Hud.Prepare(d, d, d / 2f, Hud.Kind.ButtonOn); Hud.Prepare(dg, dg, dg / 2f, Hud.Kind.GreenOn); Hud.Prepare(d, d, d / 2f, Hud.Kind.RedOn);
        }
        bLeft = Round(eL, bottom - d, d, pressL, inLeft ? Hud.Kind.ButtonOn : Hud.Kind.Button, "◀", Hud.Num, 24f, grow);
        bRight = Round(eL + d + gap, bottom - d, d, pressR, inRight ? Hud.Kind.ButtonOn : Hud.Kind.Button, "▶", Hud.Num, 24f, grow);
        bGas = Round(eR - dg, bottom - dg, dg, pressG, inGas ? Hud.Kind.GreenOn : Hud.Kind.Green, "油门", Hud.Cjk, 18f, grow);
        bBrake = Round(eR - dg - gap - d, bottom - d, d, pressB, inBrake ? Hud.Kind.RedOn : Hud.Kind.Red, "刹车", Hud.Cjk, 17f, grow);
    }

    // a round glass button that swells a little while pressed (scaled as drawn, so no new glass
    // texture per size); returns its touch area (pixels)
    Rect Round(float x, float y, float d, float press, Hud.Kind kind, string label, Font f, float pt, float grow) {
        var keep = Hud.BeginScale(x + d / 2f, y + d / 2f, 1f + 0.06f * (press > 0.01f ? press : 0f));
        Hud.Glass(x, y, d, d, d / 2f, kind);
        Hud.Text(x + d / 2f, y + d / 2f + (f == Hud.Num ? 0.36f : 0.385f) * pt, label, f, pt, Hud.Label, 0);
        Hud.EndScale(keep);
        return Hud.Px(x - grow, y - grow, d + 2f * grow, d + 2f * grow);
    }

    void BottomChips(float bottom) {
        const float h = 28f, gw = 36f;
        if (carKey != CarPaint.Index) { carKey = CarPaint.Index; carText = "仰望 U9X · " + CarPaint.Name; }
        float cw = Hud.Width(carText, Hud.Cjk, 12f) + 34f, total = gw + 8f + cw;
        float x = Hud.W / 2f - total / 2f, y = bottom - h;
        bool rev = v < -0.3f;
        Hud.Glass(x, y, gw, h, h / 2f);
        Hud.Text(x + gw / 2f, y + 19.5f, rev ? "R" : "D", Hud.Num, 15f, rev ? Hud.Orange : Hud.Cyan, 0);
        float cx = x + gw + 8f;
        Hud.Glass(cx, y, cw, h, h / 2f);
        Hud.Disc(cx + 15f, y + h / 2f, 9f, Hud.Alpha(Color.white, 0.6f));
        Hud.Disc(cx + 15f, y + h / 2f, 7.5f, CarPaint.Color);
        Hud.Text(cx + 26f, y + 18.5f, carText, Hud.Cjk, 12f, Hud.Label);
    }

    // ------------------------------------------------------------ pause sheet
    void Sheet(float dt) {
        sheetT = Mathf.MoveTowards(sheetT, paused ? 1f : 0f, dt * 6f);
        if (sheetT <= 0f) { bSheet = new Rect(); return; }
        float e = 1f - (1f - sheetT) * (1f - sheetT);
        Hud.Dim(new Color(0f, 0f, 0f, 0.35f * e));
        bool hdrRow = Urp.HdrAvailable, trafficRow = traffic != null, nativeRow = NativeHud.Available;
        int rows = 1 + (trafficRow ? 1 : 0) + (hdrRow ? 1 : 0) + (nativeRow ? 1 : 0);
        const float w = 340f, rowH = 44f, sd = 26f;
        // title 48, rows, colour label 29, swatches 12 + sd, buttons 18 + 44, margin 16
        float h = 48f + rows * rowH + 29f + 12f + sd + 18f + 44f + 16f;
        float x = Hud.W / 2f - w / 2f, y = Hud.H / 2f - h / 2f + (1f - e) * 24f;
        bSheet = Hud.Px(x, y, w, h);
        Hud.Glass(x, y, w, h, 26f, Hud.Kind.Sheet);
        Hud.Text(Hud.W / 2f, y + 31f, "已暂停", Hud.Cjk, 17f, Hud.Label, 0);
        // toggles in a grouped list
        float gx = x + 16f, gy = y + 48f, gw = w - 32f;
        Hud.Round(gx, gy, gw, rows * rowH, 12f, Hud.Alpha(Color.white, 0.08f));
        float ry = gy;
        bSound = SwitchRow(gx, ry, gw, rowH, "声音", !CarAudio.Muted, true); ry += rowH;
        if (trafficRow) { Hud.Round(gx + 16f, ry - 0.5f, gw - 16f, 1f, 0.5f, Hud.Separator); bTraffic = SwitchRow(gx, ry, gw, rowH, "车流", Traffic.On, true); ry += rowH; } else bTraffic = new Rect();
        if (hdrRow) {
            Hud.Round(gx + 16f, ry - 0.5f, gw - 16f, 1f, 0.5f, Hud.Separator);
            bool sw = Urp.HdrSwitchable;
            bHdr = SwitchRow(gx, ry, gw, rowH, "HDR 显示", sw ? Urp.HdrWanted : Urp.HdrActive, sw); ry += rowH;
        } else bHdr = new Rect();
        if (nativeRow) {                               // iOS's own views (Liquid Glass) or the drawn ones
            Hud.Round(gx + 16f, ry - 0.5f, gw - 16f, 1f, 0.5f, Hud.Separator);
            bNative = SwitchRow(gx, ry, gw, rowH, NativeHud.LiquidGlass ? "iOS 原生界面（液态玻璃）" : "iOS 原生界面", NativeHud.Wanted, true); ry += rowH;
        } else bNative = new Rect();
        // body colour
        float py = ry + 14f + 15f;
        float lw = Hud.Width("车身颜色", Hud.Cjk, 13f);
        Hud.Text(gx + 4f, py, "车身颜色", Hud.Cjk, 13f, Hud.Secondary);
        Hud.Text(gx + 4f + lw + 6f, py, CarPaint.Name, Hud.Cjk, 13f, Hud.Label);
        int n = CarPaint.Colors.Length;
        float sgap = (gw - n * sd) / Mathf.Max(1, n - 1), sy = py + 12f;
        for (int i = 0; i < n; i++) {
            float sx = gx + i * (sd + sgap);
            if (i == CarPaint.Index) Hud.Disc(sx + sd / 2f, sy + sd / 2f, sd + 6f, Hud.Label);
            Hud.Disc(sx + sd / 2f, sy + sd / 2f, sd + (i == CarPaint.Index ? 1f : 0f), i == CarPaint.Index ? new Color(0.12f, 0.12f, 0.14f) : Hud.Alpha(Color.white, 0.25f));
            Hud.Disc(sx + sd / 2f, sy + sd / 2f, sd - 3f, CarPaint.Colors[i]);
            bSwatch[i] = Hud.Px(sx - sgap / 2f, sy - 4f, sd + sgap, sd + 8f);
        }
        // leave / resume
        float by = sy + sd + 18f, bw = (gw - 12f) / 2f;
        Hud.Capsule(gx, by, bw, 44f, Hud.Alpha(Color.white, 0.1f));
        Hud.Text(gx + bw / 2f, by + 27.5f, "返回地图选择", Hud.Cjk, 15f, Hud.Red, 0);
        bExit = Hud.Px(gx, by, bw, 44f);
        Hud.Capsule(gx + bw + 12f, by, bw, 44f, Hud.Blue);
        Hud.Text(gx + bw + 12f + bw / 2f, by + 27.5f, "继续", Hud.Cjk, 15f, Hud.Label, 0);
        bResume = Hud.Px(gx + bw + 12f, by, bw, 44f);
    }

    // a list row with a label and an iOS switch (or, if it cannot change here, the state as text)
    Rect SwitchRow(float x, float y, float w, float h, string label, bool on, bool canChange) {
        Hud.Text(x + 16f, y + h / 2f + 5.5f, label, Hud.Cjk, 15f, Hud.Label);
        if (canChange) Hud.Switch(x + w - 16f - 51f, y + (h - 31f) / 2f, on);
        else Hud.Text(x + w - 16f, y + h / 2f + 5f, on ? "开" : "关", Hud.Cjk, 15f, Hud.Secondary, 1);
        return Hud.Px(x, y, w, h);
    }

    // ------------------------------------------------------------ loading screen
    void LoadingScreen() {
        Hud.Dim(new Color(0.02f, 0.025f, 0.035f, 0.8f));
        float cx = Hud.W / 2f, y = Hud.H * 0.44f;
        Hud.Text(cx, y, map.Title, Hud.Cjk, 22f, Hud.Label, 0);
        float f = Mathf.Clamp01(Mathf.Min(loadingIndex, loadingTotal) / (float)Mathf.Max(1, loadingTotal));
        Hud.Capsule(cx - 130f, y + 18f, 260f, 5f, Hud.Alpha(Color.white, 0.16f));
        if (f > 0f) Hud.Capsule(cx - 130f, y + 18f, Mathf.Max(5f, 260f * f), 5f, Hud.Blue);
        Hud.Text(cx, y + 46f, loadingStep, Hud.Cjk, 13f, Hud.Secondary, 0);
        Hud.Text(cx, y + 64f, $"{Mathf.Min(loadingIndex, loadingTotal)}/{loadingTotal}", Hud.Num, 11f, Hud.Tertiary, 0);
    }
}
